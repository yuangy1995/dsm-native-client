namespace LanStash.Application.Transfers;

/// <summary>
/// 事务性下载落盘写入器：
/// - 所有字节先写入同目录 *.lanstash.part 临时文件；
/// - CommitAsync 执行 FlushAsync + Flush(flushToDisk: true) 强制物理刷盘后，再原子 File.Move 替换目标路径；
/// - 发生取消、异常或未提交即释放时自动清理临时 .lanstash.part 文件，绝不留下半截损坏目标文件。
/// </summary>
public sealed class TransactionalDownloadWriter : IAsyncDisposable, IDisposable
{
    public const string TempFileSuffix = ".lanstash.part";
    private const int DefaultCopyBufferSize = 64 * 1024;

    private readonly bool _overwrite;
    private FileStream? _stream;
    private int _disposed;

    public string DestinationPath { get; }
    public string TempFilePath { get; }
    public long BytesWritten { get; private set; }
    public bool IsCommitted { get; private set; }

    private TransactionalDownloadWriter(string destinationPath, string tempFilePath, FileStream stream, bool overwrite)
    {
        DestinationPath = destinationPath;
        TempFilePath = tempFilePath;
        _stream = stream;
        _overwrite = overwrite;
    }

    /// <summary>
    /// 为目标路径创建事务性下载写入器，自动准备父目录并独占打开 .lanstash.part 临时文件。
    /// </summary>
    public static TransactionalDownloadWriter Create(string destinationPath, bool overwrite = true)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
        }

        var fullDestination = Path.GetFullPath(destinationPath.Trim());
        if (!overwrite && File.Exists(fullDestination))
        {
            throw new IOException($"Target file already exists: '{fullDestination}'.");
        }

        var directory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{fullDestination}.{Guid.NewGuid():N}{TempFileSuffix}";
        var stream = new FileStream(
            tempPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        return new TransactionalDownloadWriter(fullDestination, tempPath, stream, overwrite);
    }

    /// <summary>
    /// 将缓冲区写入临时文件并累加 BytesWritten。
    /// </summary>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var stream = EnsureWritableStream();
        await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        BytesWritten += buffer.Length;
    }

    /// <summary>
    /// 从远端源流分块拷贝至临时文件，支持异步暂停门控与实时累计写入字节回调。
    /// </summary>
    public async Task CopyFromAsync(
        Stream source,
        Action<long>? onBytesWritten = null,
        Func<CancellationToken, Task>? waitIfPausedAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var stream = EnsureWritableStream();
        var buffer = new byte[DefaultCopyBufferSize];

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (waitIfPausedAsync is not null)
            {
                await waitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            }

            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            BytesWritten += read;
            onBytesWritten?.Invoke(BytesWritten);
        }
    }

    /// <summary>
    /// 刷盘并原子移动到最终目标路径；提交失败时自动清理临时文件。
    /// </summary>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        var stream = EnsureWritableStream();
        try
        {
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
            await stream.DisposeAsync().ConfigureAwait(false);
            _stream = null;

            File.Move(TempFilePath, DestinationPath, overwrite: _overwrite);
            IsCommitted = true;
        }
        catch
        {
            Abort();
            throw;
        }
    }

    /// <summary>
    /// 显式中止下载并删除临时 .lanstash.part 文件。
    /// </summary>
    public void Abort()
    {
        if (IsCommitted)
        {
            return;
        }

        if (_stream is not null)
        {
            try
            {
                _stream.Dispose();
            }
            catch
            {
                // 忽略中止时的流关闭异常。
            }

            _stream = null;
        }

        TryDeleteTempFile(TempFilePath);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (!IsCommitted)
        {
            Abort();
        }
        else if (_stream is not null)
        {
            _stream.Dispose();
            _stream = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_stream is not null)
        {
            try
            {
                await _stream.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // 清理阶段不抛出次生异常。
            }

            _stream = null;
        }

        if (!IsCommitted)
        {
            TryDeleteTempFile(TempFilePath);
        }

        GC.SuppressFinalize(this);
    }

    private FileStream EnsureWritableStream()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (IsCommitted || _stream is null)
        {
            throw new InvalidOperationException("Download writer has already been committed or aborted.");
        }

        return _stream;
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不覆盖主异常。
        }
    }
}
