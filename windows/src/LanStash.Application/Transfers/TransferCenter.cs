using System.Collections.Concurrent;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.Application.Transfers;

/// <summary>
/// 统一任务中心：
/// - 按 WorkspaceOwner 强隔离管理上传、下载、复制移动、跨 NAS 与压缩解压任务；
/// - 支持有界并发限流（默认 3 路并发）、暂停/恢复异步门控、失败/取消重试回调、立即取消；
/// - 实时指数移动平均（EMA）速率与剩余时间估算，并提供全局与分设备活跃任务计数（用于退出/关闭窗口防误断保护）。
/// </summary>
public sealed class TransferCenter : IDisposable
{
    public const int DefaultMaxConcurrentTransfers = 3;
    private const double SpeedSmoothingAlpha = 0.35;
    private const double MinSpeedSampleSeconds = 0.05;

    private readonly ConcurrentDictionary<Guid, TransferTaskItem> _tasks = new();
    private readonly ConcurrentDictionary<Guid, TaskRuntimeState> _runtimes = new();
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly TimeProvider _timeProvider;
    private int _disposed;

    public int MaxConcurrentTransfers { get; }

    /// <summary>所有 NAS 工作区当前处于活跃态（排队、运行或暂停）的任务总数。</summary>
    public int TotalActiveCount => _tasks.Values.Count(static t => t.IsActive);

    public event EventHandler<TransferTaskItem>? TaskUpdated;
    public event EventHandler<Guid>? TaskRemoved;

    public TransferCenter(
        int maxConcurrentTransfers = DefaultMaxConcurrentTransfers,
        TimeProvider? timeProvider = null)
    {
        if (maxConcurrentTransfers < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentTransfers), "Max concurrent transfers must be at least 1.");
        }

        MaxConcurrentTransfers = maxConcurrentTransfers;
        _concurrencyGate = new SemaphoreSlim(maxConcurrentTransfers, maxConcurrentTransfers);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<TransferTaskItem> GetTasksForProfile(Guid profileId) =>
        _tasks.Values
            .Where(t => t.Owner.ProfileId == profileId)
            .OrderByDescending(t => t.UpdatedAt ?? DateTimeOffset.MinValue)
            .ToArray();

    public IReadOnlyList<TransferTaskItem> GetAllTasks() =>
        _tasks.Values
            .OrderByDescending(t => t.UpdatedAt ?? DateTimeOffset.MinValue)
            .ToArray();

    public TransferTaskItem? GetTask(Guid taskId) =>
        _tasks.TryGetValue(taskId, out var task) ? task : null;

    public int GetActiveCountForProfile(Guid profileId) =>
        _tasks.Values.Count(t => t.Owner.ProfileId == profileId && t.IsActive);

    public (TransferTaskItem Task, CancellationToken Token) Enqueue(
        WorkspaceOwner owner,
        TransferTaskKind kind,
        string displayName,
        string sourceSummary,
        string destinationSummary,
        long totalBytes = 0) =>
        Enqueue(
            owner,
            kind,
            displayName,
            sourceSummary,
            destinationSummary,
            totalBytes,
            localTargetPath: kind == TransferTaskKind.Download ? destinationSummary : null,
            supportsPause: true,
            startQueued: false,
            retryHandler: null);

    /// <summary>
    /// 创建并登记传输任务（支持指定本机目标路径、是否支持暂停、初始排队态与重试回调）。
    /// </summary>
    public (TransferTaskItem Task, CancellationToken Token) Enqueue(
        WorkspaceOwner owner,
        TransferTaskKind kind,
        string displayName,
        string sourceSummary,
        string destinationSummary,
        long totalBytes,
        string? localTargetPath,
        bool supportsPause = true,
        bool startQueued = false,
        Func<CancellationToken, Task>? retryHandler = null)
    {
        var id = Guid.NewGuid();
        var now = _timeProvider.GetUtcNow();
        var cts = new CancellationTokenSource();
        var initialState = startQueued ? TransferTaskState.Queued : TransferTaskState.Running;

        var item = new TransferTaskItem(
            id,
            owner,
            kind,
            displayName,
            sourceSummary,
            destinationSummary,
            initialState,
            Progress: 0,
            CompletedBytes: 0,
            TotalBytes: totalBytes,
            ErrorMessage: null,
            UpdatedAt: now,
            BytesPerSecond: 0,
            EstimatedSecondsRemaining: null,
            LocalTargetPath: localTargetPath,
            CanPause: supportsPause && initialState == TransferTaskState.Running,
            CanRetry: false,
            CanCancel: true);

        var runtime = new TaskRuntimeState(cts, supportsPause, retryHandler, now);
        _runtimes[id] = runtime;
        _tasks[id] = item;
        TaskUpdated?.Invoke(this, item);
        return (item, cts.Token);
    }

    /// <summary>
    /// 为任务注册失败/取消后的重试回调。
    /// </summary>
    public void RegisterRetryHandler(Guid taskId, Func<CancellationToken, Task> retryHandler)
    {
        ArgumentNullException.ThrowIfNull(retryHandler);
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return;
        }

        TransferTaskItem? updated = null;
        lock (runtime.SyncRoot)
        {
            runtime.RetryHandler = retryHandler;
            if (_tasks.TryGetValue(taskId, out var existing) &&
                existing.State is TransferTaskState.Failed or TransferTaskState.Cancelled &&
                !existing.CanRetry)
            {
                updated = existing with { CanRetry = true, UpdatedAt = _timeProvider.GetUtcNow() };
                _tasks[taskId] = updated;
            }
        }

        if (updated is not null)
        {
            TaskUpdated?.Invoke(this, updated);
        }
    }

    /// <summary>
    /// 获取有界并发执行槽位；排队期间任务自动标记为 Queued，拿到槽位后切换为 Running，释放返回对象即归还槽位。
    /// </summary>
    public async Task<IDisposable> AcquireExecutionSlotAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        CancellationToken taskToken = CancellationToken.None;
        TransferTaskItem? queuedItem = null;
        if (_runtimes.TryGetValue(taskId, out var runtime))
        {
            lock (runtime.SyncRoot)
            {
                if (runtime.Cts is not null)
                {
                    taskToken = runtime.Cts.Token;
                }

                if (_tasks.TryGetValue(taskId, out var existing) && existing.State == TransferTaskState.Running)
                {
                    queuedItem = existing with
                    {
                        State = TransferTaskState.Queued,
                        CanPause = false,
                        UpdatedAt = _timeProvider.GetUtcNow(),
                    };
                    _tasks[taskId] = queuedItem;
                }
            }
        }

        if (queuedItem is not null)
        {
            TaskUpdated?.Invoke(this, queuedItem);
        }

        using var linked = taskToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, taskToken)
            : null;
        var waitToken = linked?.Token ?? cancellationToken;

        await _concurrencyGate.WaitAsync(waitToken).ConfigureAwait(false);

        TransferTaskItem? runningItem = null;
        if (_runtimes.TryGetValue(taskId, out var activeRuntime))
        {
            lock (activeRuntime.SyncRoot)
            {
                var now = _timeProvider.GetUtcNow();
                if (_tasks.TryGetValue(taskId, out var existing) && existing.State == TransferTaskState.Queued)
                {
                    activeRuntime.LastSampleTime = now;
                    activeRuntime.LastSampleBytes = existing.CompletedBytes;
                    runningItem = existing with
                    {
                        State = TransferTaskState.Running,
                        CanPause = activeRuntime.SupportsPause,
                        CanCancel = true,
                        UpdatedAt = now,
                    };
                    _tasks[taskId] = runningItem;
                }
            }
        }

        if (runningItem is not null)
        {
            TaskUpdated?.Invoke(this, runningItem);
        }

        return new ExecutionSlotLease(_concurrencyGate);
    }

    /// <summary>
    /// 在并发信号量约束下执行传输任务，并在任务正常结束、取消或异常时自动收口状态。
    /// </summary>
    public async Task RunBoundedAsync(
        Guid taskId,
        Func<CancellationToken, Task> work,
        CancellationToken externalCancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        CancellationToken taskToken = CancellationToken.None;
        if (_runtimes.TryGetValue(taskId, out var runtime))
        {
            lock (runtime.SyncRoot)
            {
                if (runtime.Cts is not null)
                {
                    taskToken = runtime.Cts.Token;
                }
            }
        }

        using var linked = taskToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken, taskToken)
            : null;
        var effectiveToken = linked?.Token ?? externalCancellationToken;

        try
        {
            using var slot = await AcquireExecutionSlotAsync(taskId, effectiveToken).ConfigureAwait(false);
            await work(effectiveToken).ConfigureAwait(false);
            if (_tasks.TryGetValue(taskId, out var afterWork) && !afterWork.IsTerminal)
            {
                Complete(taskId, TransferTaskState.Succeeded);
            }
        }
        catch (OperationCanceledException)
        {
            if (_tasks.TryGetValue(taskId, out var current) && !current.IsTerminal)
            {
                Complete(taskId, TransferTaskState.Cancelled);
            }

            throw;
        }
        catch (Exception ex)
        {
            if (_tasks.TryGetValue(taskId, out var current) && !current.IsTerminal)
            {
                Complete(taskId, TransferTaskState.Failed, ex.Message);
            }

            throw;
        }
    }

    /// <summary>
    /// 暂停正在运行的任务；返回 true 表示状态已切换为 Paused。
    /// </summary>
    public bool Pause(Guid taskId)
    {
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return false;
        }

        TransferTaskItem? updated;
        lock (runtime.SyncRoot)
        {
            if (!_tasks.TryGetValue(taskId, out var existing) ||
                existing.State != TransferTaskState.Running ||
                !runtime.SupportsPause)
            {
                return false;
            }

            runtime.PauseGate.Pause();
            runtime.SmoothedBytesPerSecond = 0;
            updated = existing with
            {
                State = TransferTaskState.Paused,
                CanPause = false,
                CanCancel = true,
                BytesPerSecond = 0,
                EstimatedSecondsRemaining = null,
                UpdatedAt = _timeProvider.GetUtcNow(),
            };
            _tasks[taskId] = updated;
        }

        TaskUpdated?.Invoke(this, updated);
        return true;
    }

    /// <summary>
    /// 恢复已暂停的任务并放行异步暂停门控；返回 true 表示状态已恢复为 Running。
    /// </summary>
    public bool Resume(Guid taskId)
    {
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return false;
        }

        TransferTaskItem? updated;
        lock (runtime.SyncRoot)
        {
            if (!_tasks.TryGetValue(taskId, out var existing) ||
                existing.State != TransferTaskState.Paused)
            {
                return false;
            }

            var now = _timeProvider.GetUtcNow();
            runtime.LastSampleTime = now;
            runtime.LastSampleBytes = existing.CompletedBytes;
            runtime.PauseGate.Resume();
            updated = existing with
            {
                State = TransferTaskState.Running,
                CanPause = runtime.SupportsPause,
                CanCancel = true,
                UpdatedAt = now,
            };
            _tasks[taskId] = updated;
        }

        TaskUpdated?.Invoke(this, updated);
        return true;
    }

    /// <summary>
    /// 若任务处于暂停态，异步挂起直到恢复或取消（不占用线程池线程）。
    /// </summary>
    public Task WaitIfPausedAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return Task.CompletedTask;
        }

        return runtime.PauseGate.WaitIfPausedAsync(cancellationToken);
    }

    public void ReportProgress(Guid taskId, long completedBytes, long totalBytes)
    {
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return;
        }

        TransferTaskItem? updated;
        lock (runtime.SyncRoot)
        {
            if (!_tasks.TryGetValue(taskId, out var existing) || existing.IsTerminal)
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            var safeCompleted = Math.Max(0, completedBytes);
            var safeTotal = Math.Max(0, totalBytes);
            var progress = safeTotal > 0 ? Math.Clamp((double)safeCompleted / safeTotal, 0.0, 1.0) : existing.Progress;

            var elapsedSeconds = (now - runtime.LastSampleTime).TotalSeconds;
            var deltaBytes = safeCompleted - runtime.LastSampleBytes;
            if (elapsedSeconds >= MinSpeedSampleSeconds && deltaBytes >= 0)
            {
                var instantBps = deltaBytes / elapsedSeconds;
                runtime.SmoothedBytesPerSecond = runtime.SmoothedBytesPerSecond <= 0
                    ? instantBps
                    : SpeedSmoothingAlpha * instantBps + (1.0 - SpeedSmoothingAlpha) * runtime.SmoothedBytesPerSecond;
                runtime.LastSampleTime = now;
                runtime.LastSampleBytes = safeCompleted;
            }

            var roundedBps = (long)Math.Round(runtime.SmoothedBytesPerSecond);
            double? etaSeconds = null;
            if (safeTotal > safeCompleted && runtime.SmoothedBytesPerSecond >= 1.0)
            {
                etaSeconds = (safeTotal - safeCompleted) / runtime.SmoothedBytesPerSecond;
            }
            else if (safeTotal > 0 && safeCompleted >= safeTotal)
            {
                etaSeconds = 0.0;
            }

            updated = existing with
            {
                CompletedBytes = safeCompleted,
                TotalBytes = safeTotal,
                Progress = progress,
                BytesPerSecond = existing.State == TransferTaskState.Paused ? 0 : Math.Max(0, roundedBps),
                EstimatedSecondsRemaining = existing.State == TransferTaskState.Paused ? null : etaSeconds,
                UpdatedAt = now,
            };
            _tasks[taskId] = updated;
        }

        TaskUpdated?.Invoke(this, updated);
    }

    /// <summary>
    /// 重试已失败或已取消且注册了重试回调的任务；返回 true 表示已成功触发重试。
    /// </summary>
    public async Task<bool> RetryAsync(Guid taskId)
    {
        if (!_runtimes.TryGetValue(taskId, out var runtime))
        {
            return false;
        }

        Func<CancellationToken, Task>? retryHandler;
        CancellationToken newToken;
        long runGeneration;
        TransferTaskItem updated;

        lock (runtime.SyncRoot)
        {
            if (!_tasks.TryGetValue(taskId, out var existing) ||
                existing.State is not (TransferTaskState.Failed or TransferTaskState.Cancelled) ||
                runtime.RetryHandler is null)
            {
                return false;
            }

            runtime.RetireCts();
            runtime.Cts = new CancellationTokenSource();
            runtime.PauseGate.Resume();
            var now = _timeProvider.GetUtcNow();
            runtime.LastSampleTime = now;
            runtime.LastSampleBytes = 0;
            runtime.SmoothedBytesPerSecond = 0;
            runtime.RunGeneration++;

            retryHandler = runtime.RetryHandler;
            newToken = runtime.Cts.Token;
            runGeneration = runtime.RunGeneration;

            updated = existing with
            {
                State = TransferTaskState.Running,
                Progress = 0,
                CompletedBytes = 0,
                BytesPerSecond = 0,
                EstimatedSecondsRemaining = null,
                ErrorMessage = null,
                CanPause = runtime.SupportsPause,
                CanRetry = false,
                CanCancel = true,
                UpdatedAt = now,
            };
            _tasks[taskId] = updated;
        }

        TaskUpdated?.Invoke(this, updated);

        try
        {
            await retryHandler(newToken).ConfigureAwait(false);
            if (IsRunStillActive(taskId, runtime, runGeneration))
            {
                Complete(taskId, TransferTaskState.Succeeded);
            }
        }
        catch (OperationCanceledException)
        {
            if (IsRunStillActive(taskId, runtime, runGeneration))
            {
                Complete(taskId, TransferTaskState.Cancelled);
            }
        }
        catch (Exception ex)
        {
            if (IsRunStillActive(taskId, runtime, runGeneration))
            {
                Complete(taskId, TransferTaskState.Failed, ex.Message);
            }
        }

        return true;
    }

    public void Complete(Guid taskId, TransferTaskState finalState, string? errorMessage = null)
    {
        TransferTaskItem? updated = null;
        if (_runtimes.TryGetValue(taskId, out var runtime))
        {
            lock (runtime.SyncRoot)
            {
                runtime.RetireCts();
                runtime.PauseGate.Resume();
                runtime.SmoothedBytesPerSecond = 0;

                if (_tasks.TryGetValue(taskId, out var existing))
                {
                    var canRetry = runtime.RetryHandler is not null &&
                                   finalState is TransferTaskState.Failed or TransferTaskState.Cancelled;
                    updated = existing with
                    {
                        State = finalState,
                        Progress = finalState == TransferTaskState.Succeeded ? 1.0 : existing.Progress,
                        CompletedBytes = finalState == TransferTaskState.Succeeded && existing.TotalBytes > 0
                            ? existing.TotalBytes
                            : existing.CompletedBytes,
                        BytesPerSecond = 0,
                        EstimatedSecondsRemaining = null,
                        ErrorMessage = errorMessage,
                        CanPause = false,
                        CanCancel = false,
                        CanRetry = canRetry,
                        UpdatedAt = _timeProvider.GetUtcNow(),
                    };
                    _tasks[taskId] = updated;
                }
            }
        }
        else if (_tasks.TryGetValue(taskId, out var existing))
        {
            updated = existing with
            {
                State = finalState,
                Progress = finalState == TransferTaskState.Succeeded ? 1.0 : existing.Progress,
                BytesPerSecond = 0,
                EstimatedSecondsRemaining = null,
                ErrorMessage = errorMessage,
                CanPause = false,
                CanCancel = false,
                CanRetry = false,
                UpdatedAt = _timeProvider.GetUtcNow(),
            };
            _tasks[taskId] = updated;
        }

        if (updated is not null)
        {
            TaskUpdated?.Invoke(this, updated);
        }
    }

    public void Cancel(Guid taskId)
    {
        if (_runtimes.TryGetValue(taskId, out var runtime))
        {
            CancellationTokenSource? ctsToCancel;
            lock (runtime.SyncRoot)
            {
                ctsToCancel = runtime.Cts;
                runtime.PauseGate.Resume();
            }

            if (ctsToCancel is not null)
            {
                try
                {
                    ctsToCancel.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 已结束任务忽略重复取消。
                }
            }
        }

        Complete(taskId, TransferTaskState.Cancelled);
    }

    /// <summary>
    /// 移除单条任务记录；若任务仍在运行则先安全取消。
    /// </summary>
    public bool RemoveTask(Guid taskId)
    {
        if (_tasks.TryGetValue(taskId, out var existing) && existing.IsActive)
        {
            Cancel(taskId);
        }

        var removed = _tasks.TryRemove(taskId, out _);
        if (_runtimes.TryRemove(taskId, out var runtime))
        {
            runtime.Dispose();
        }

        if (removed)
        {
            TaskRemoved?.Invoke(this, taskId);
        }

        return removed;
    }

    /// <summary>
    /// 清理已结束任务（成功、失败或取消；保留 UnknownNeedsReview 供用户复核）。
    /// 传入 profileId 时仅清理该 NAS 的任务；传入 null 时清理全部 NAS 的已结束任务。
    /// </summary>
    public void ClearCompleted(Guid? profileId = null)
    {
        foreach (var pair in _tasks.ToArray())
        {
            if ((profileId is null || pair.Value.Owner.ProfileId == profileId.Value) &&
                pair.Value.State is TransferTaskState.Succeeded or TransferTaskState.Failed or TransferTaskState.Cancelled)
            {
                if (_tasks.TryRemove(pair.Key, out _))
                {
                    if (_runtimes.TryRemove(pair.Key, out var runtime))
                    {
                        runtime.Dispose();
                    }

                    TaskRemoved?.Invoke(this, pair.Key);
                }
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var pair in _runtimes.ToArray())
        {
            if (_runtimes.TryRemove(pair.Key, out var runtime))
            {
                runtime.Dispose();
            }
        }

        _concurrencyGate.Dispose();
    }

    private bool IsRunStillActive(Guid taskId, TaskRuntimeState runtime, long expectedGeneration)
    {
        lock (runtime.SyncRoot)
        {
            return runtime.RunGeneration == expectedGeneration &&
                   _tasks.TryGetValue(taskId, out var current) &&
                   !current.IsTerminal;
        }
    }

    private sealed class ExecutionSlotLease(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    private sealed class TaskRuntimeState(
        CancellationTokenSource? cts,
        bool supportsPause,
        Func<CancellationToken, Task>? retryHandler,
        DateTimeOffset startedAt) : IDisposable
    {
        private readonly List<CancellationTokenSource> _retiredCts = [];

        public object SyncRoot { get; } = new();
        public CancellationTokenSource? Cts { get; set; } = cts;
        public AsyncPauseGate PauseGate { get; } = new();
        public bool SupportsPause { get; } = supportsPause;
        public Func<CancellationToken, Task>? RetryHandler { get; set; } = retryHandler;
        public DateTimeOffset LastSampleTime { get; set; } = startedAt;
        public long LastSampleBytes { get; set; }
        public double SmoothedBytesPerSecond { get; set; }
        public long RunGeneration { get; set; } = 1;

        public void RetireCts()
        {
            if (Cts is not null)
            {
                _retiredCts.Add(Cts);
                Cts = null;
            }
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                Cts?.Dispose();
                Cts = null;
                foreach (var retired in _retiredCts)
                {
                    retired.Dispose();
                }

                _retiredCts.Clear();
                PauseGate.Dispose();
            }
        }
    }

    /// <summary>
    /// 异步与同步双模暂停门控：运行态零等待，暂停态通过 TaskCompletionSource 异步挂起且立即响应取消信号。
    /// </summary>
    private sealed class AsyncPauseGate : IDisposable
    {
        private readonly object _gate = new();
        private readonly ManualResetEventSlim _syncGate = new(initialState: true);
        private TaskCompletionSource<bool>? _resumeTcs;
        private bool _disposed;

        public void Pause()
        {
            lock (_gate)
            {
                if (_disposed || _resumeTcs is not null)
                {
                    return;
                }

                _resumeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _syncGate.Reset();
            }
        }

        public void Resume()
        {
            TaskCompletionSource<bool>? toRelease;
            lock (_gate)
            {
                toRelease = _resumeTcs;
                _resumeTcs = null;
                if (!_disposed)
                {
                    _syncGate.Set();
                }
            }

            toRelease?.TrySetResult(true);
        }

        public Task WaitIfPausedAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCompletionSource<bool>? tcs;
            lock (_gate)
            {
                tcs = _resumeTcs;
            }

            return tcs is null ? Task.CompletedTask : tcs.Task.WaitAsync(cancellationToken);
        }

        public void Dispose()
        {
            TaskCompletionSource<bool>? toRelease;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                toRelease = _resumeTcs;
                _resumeTcs = null;
                _syncGate.Set();
                _syncGate.Dispose();
            }

            toRelease?.TrySetResult(true);
        }
    }
}
