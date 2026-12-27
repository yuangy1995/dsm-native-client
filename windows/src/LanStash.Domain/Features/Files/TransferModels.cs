using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Files;

public enum TransferTaskKind
{
    Download,
    Upload,
    Copy,
    Move,
    CrossNasCopy,
    CrossNasMove,
    Delete,
    Restore,
    Compress,
    Extract,
}

public enum TransferCategory
{
    Upload,
    Download,
    FileOperation,
}

public enum TransferTaskState
{
    Queued,
    Running,
    Paused,
    Succeeded,
    Failed,
    Cancelled,
    UnknownNeedsReview,
}

/// <summary>
/// 统一传输中心任务快照，保留原有构造参数顺序以保证向后兼容，同时提供速率、ETA、暂停/重试与界面摘要属性。
/// </summary>
public sealed record TransferTaskItem(
    Guid Id,
    WorkspaceOwner Owner,
    TransferTaskKind Kind,
    string DisplayName,
    string SourceSummary,
    string DestinationSummary,
    TransferTaskState State,
    double Progress,
    long CompletedBytes,
    long TotalBytes,
    string? ErrorMessage = null,
    DateTimeOffset? UpdatedAt = null,
    long BytesPerSecond = 0,
    double? EstimatedSecondsRemaining = null,
    string? LocalTargetPath = null,
    bool CanPause = false,
    bool CanRetry = false,
    bool CanCancel = false)
{
    /// <summary>已传输字节数（与 CompletedBytes 等价）。</summary>
    public long BytesTransferred => CompletedBytes;

    /// <summary>当前任务是否处于暂停状态。</summary>
    public bool IsPaused => State == TransferTaskState.Paused;

    /// <summary>当前任务是否允许恢复继续。</summary>
    public bool CanResume => State == TransferTaskState.Paused;

    /// <summary>当前任务是否处于未结束的活跃态（排队、运行或暂停）。</summary>
    public bool IsActive => State is TransferTaskState.Queued or TransferTaskState.Running or TransferTaskState.Paused;

    /// <summary>当前任务是否已到达终态。</summary>
    public bool IsTerminal => State is TransferTaskState.Succeeded or TransferTaskState.Failed or TransferTaskState.Cancelled or TransferTaskState.UnknownNeedsReview;

    /// <summary>任务分类：上传、下载或远端文件操作。</summary>
    public TransferCategory Category => Kind switch
    {
        TransferTaskKind.Upload => TransferCategory.Upload,
        TransferTaskKind.Download => TransferCategory.Download,
        _ => TransferCategory.FileOperation,
    };

    /// <summary>0 到 100 之间的百分比进度值，可直接绑定至 ProgressBar。</summary>
    public double ProgressPercent => Math.Clamp(Progress * 100.0, 0.0, 100.0);

    /// <summary>包含已传/总容量、瞬时速率与剩余时间的紧凑展示摘要。</summary>
    public string ProgressSummary
    {
        get
        {
            var bytesPart = TotalBytes > 0
                ? $"{DisplayFormatters.FormatBytes(CompletedBytes)} / {DisplayFormatters.FormatBytes(TotalBytes)}"
                : CompletedBytes > 0
                    ? DisplayFormatters.FormatBytes(CompletedBytes)
                    : string.Empty;

            var parts = new List<string>(3);
            if (!string.IsNullOrEmpty(bytesPart))
            {
                parts.Add(bytesPart);
            }

            if (State == TransferTaskState.Running && BytesPerSecond > 0)
            {
                parts.Add(DisplayFormatters.FormatSpeed(BytesPerSecond));
            }

            if (State == TransferTaskState.Running && EstimatedSecondsRemaining is > 0)
            {
                var duration = DisplayFormatters.FormatDuration(EstimatedSecondsRemaining);
                if (!string.IsNullOrEmpty(duration))
                {
                    parts.Add(duration);
                }
            }

            return string.Join(" · ", parts);
        }
    }
}

public enum OfficeEditSessionState
{
    OpenInEditor,
    ModifiedPendingUpload,
    Uploading,
    ConflictDetected,
    StoppedRetainedLocally,
    Uploaded,
}

public sealed record OfficeEditSession(
    Guid Id,
    WorkspaceOwner Owner,
    string RemotePath,
    string LocalCopyPath,
    long OriginalModifiedTime,
    long OriginalSize,
    OfficeEditSessionState State,
    string? DiagnosticMessage = null);

public sealed record CloudDriveMapping(
    Guid Id,
    Guid ProfileId,
    string Account,
    string RemoteFolderPath,
    string LocalSyncRootPath,
    bool IsEnabled,
    bool AllowEditing,
    bool AllowDeletion,
    bool IsPaused);
