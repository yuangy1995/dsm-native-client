using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Downloads;

/// <summary>Download Station 任务摘要模型（保留原 11 个位置字段向后兼容，补充时间戳、优先级、做种统计、连接数与错误详情）。</summary>
public sealed record DownloadTaskItem(
    string Id,
    string Title,
    long SizeBytes,
    long DownloadedBytes,
    long UploadedBytes,
    long DownloadSpeedBytesPerSec,
    long UploadSpeedBytesPerSec,
    string Status,
    string TaskType,
    string Username,
    string? Destination = null)
{
    public double Progress => SizeBytes > 0 ? Math.Clamp((double)DownloadedBytes / SizeBytes, 0.0, 1.0) : 0.0;

    /// <summary>任务创建时间戳（detail.create_time，Unix 秒）。</summary>
    public long? CreateTimeUnix { get; init; }

    /// <summary>任务开始时间戳（detail.started_time，Unix 秒）。</summary>
    public long? StartedTimeUnix { get; init; }

    /// <summary>任务完成时间戳（detail.completed_time，Unix 秒）。</summary>
    public long? CompletedTimeUnix { get; init; }

    /// <summary>任务优先级（detail.priority）。</summary>
    public string? Priority { get; init; }

    /// <summary>累计做种时长（detail.seedelapsed，秒）。</summary>
    public long? SeedElapsedSeconds { get; init; }

    /// <summary>已连接做种者数量（detail.connected_seeders）。</summary>
    public int? ConnectedSeeders { get; init; }

    /// <summary>已连接下载者数量（detail.connected_leechers）。</summary>
    public int? ConnectedLeechers { get; init; }

    /// <summary>已连接节点数（detail.connected_peers）。</summary>
    public int? ConnectedPeers { get; init; }

    /// <summary>总节点数（detail.total_peers）。</summary>
    public int? TotalPeers { get; init; }

    /// <summary>总分块数（detail.total_pieces）。</summary>
    public int? TotalPieces { get; init; }

    /// <summary>等待倒计时（detail.waiting_seconds）。</summary>
    public long? WaitingSeconds { get; init; }

    /// <summary>DSM 返回的错误细项（status_extra.error_detail，如 broken_link / dest_not_exist / disk_full）。</summary>
    public string? ErrorDetail { get; init; }
}

/// <summary>全局下载/上传实时速率快照。</summary>
public sealed record DownloadStatisticSnapshot(
    long DownloadSpeedBytesPerSec,
    long UploadSpeedBytesPerSec);

/// <summary>RSS 订阅站点条目。</summary>
public sealed record DownloadRssSiteItem(int Id, string Title, string Url, bool IsUpdating);

/// <summary>RSS 订阅源条目。</summary>
public sealed record DownloadRssFeedItem(string Title, string DownloadUri, long SizeBytes, string? PublishedAt);

/// <summary>BT 搜索结果条目。</summary>
public sealed record DownloadBtSearchItem(string Title, string DownloadUri, long SizeBytes, int Seeds, int Leechs);

/// <summary>BT 搜索引擎模块信息。</summary>
public sealed record DownloadBtSearchModule(string Id, string Title, bool Enabled);

/// <summary>下载任务子文件信息。</summary>
public sealed record DownloadTaskFile(
    string FileName,
    long SizeBytes,
    long DownloadedBytes,
    string Priority,
    bool Wanted = true);

/// <summary>下载任务 Tracker 信息（仅保留源站地址，剥离查询串与凭据防泄露 passkey）。</summary>
public sealed record DownloadTaskTracker(
    string OriginUrl,
    string Status,
    int? Seeds,
    int? Peers,
    int? UpdateTimerSeconds);

/// <summary>下载任务 Peer 节点信息。</summary>
public sealed record DownloadTaskPeer(
    string Address,
    string Agent,
    double? Progress,
    long DownloadSpeedBytesPerSec,
    long UploadSpeedBytesPerSec);

/// <summary>下载任务完整详情（含 detail/transfer/file/tracker/peer）。</summary>
public sealed record DownloadTaskDetails(
    DownloadTaskItem Task,
    string? Destination,
    string? Priority,
    string? Uri,
    long? CreatedTimeUnix,
    long? StartedTimeUnix,
    long? CompletedTimeUnix,
    long? SeedElapsedSeconds,
    IReadOnlyList<DownloadTaskFile> Files,
    IReadOnlyList<DownloadTaskTracker> Trackers,
    IReadOnlyList<DownloadTaskPeer> Peers);

/// <summary>Download Station 全局设置快照。</summary>
public sealed record DownloadSettingsSnapshot(
    int BtMaxDownloadKb,
    int BtMaxUploadKb,
    string DefaultDestination,
    bool EmuleEnabled,
    bool UnzipServiceEnabled,
    bool ScheduleEnabled);

/// <summary>Download Station 全局与计划设置差量更新请求。</summary>
public sealed record DownloadSettingsUpdate(
    int? BtMaxDownloadKb = null,
    int? BtMaxUploadKb = null,
    int? HttpMaxDownloadKb = null,
    int? FtpMaxDownloadKb = null,
    int? NzbMaxDownloadKb = null,
    int? EmuleMaxDownloadKb = null,
    int? EmuleMaxUploadKb = null,
    string? DefaultDestination = null,
    bool? EmuleEnabled = null,
    bool? UnzipServiceEnabled = null,
    bool? ScheduleEnabled = null,
    bool? ScheduleEmuleEnabled = null);

/// <summary>Download Station 领域仓储接口。</summary>
public interface IDownloadStationRepository
{
    Task<IReadOnlyList<DownloadTaskItem>> ListTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<DownloadStatisticSnapshot> GetStatisticsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> CreateTaskByUriAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string uri, string? destination = null, CancellationToken ct = default);

    /// <summary>通过上传 .torrent / .nzb / .txt 文件创建下载任务。</summary>
    Task<MutationResult> CreateTaskFromFileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string fileName, byte[] fileBytes, string? destination = null,
        string? username = null, string? password = null, string? unzipPassword = null, CancellationToken ct = default);

    Task<MutationResult> PauseTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default);

    Task<MutationResult> ResumeTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default);

    /// <summary>
    /// 结束做种（SYNO.DownloadStation2.Task.Complete v1：start → status 轮询 → stop，前置校验 DownloadedBytes > 0 并回读验证 finished）。
    /// </summary>
    Task<MutationResult> FinishSeedingAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default);

    Task<MutationResult> EditDestinationAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, string destination, CancellationToken ct = default);

    Task<MutationResult> DeleteTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, bool moveIncompleteToDestination = false, CancellationToken ct = default);

    /// <summary>读取单项任务完整详情（detail/transfer/file/tracker/peer）。</summary>
    Task<DownloadTaskDetails> GetTaskDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default);

    /// <summary>读取 BT 搜索引擎模块列表。</summary>
    Task<IReadOnlyList<DownloadBtSearchModule>> ListBtSearchModulesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>执行 BT 搜索（start → 轮询 list → stop → clean）。</summary>
    Task<IReadOnlyList<DownloadBtSearchItem>> SearchBtAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string keyword, string module = "enabled", int offset = 0, int limit = 100,
        string sortBy = "seeds", string sortDirection = "desc",
        string? filterCategory = null, string? filterTitle = null, CancellationToken ct = default);

    Task<IReadOnlyList<DownloadRssSiteItem>> ListRssSitesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<DownloadRssFeedItem>> ListRssFeedsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int siteId, CancellationToken ct = default);

    /// <summary>手动刷新指定 RSS 订阅站点。</summary>
    Task<MutationResult> RefreshRssSiteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int siteId, CancellationToken ct = default);

    /// <summary>从 RSS 条目链接直接创建下载任务。</summary>
    Task<MutationResult> CreateTaskFromRssFeedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DownloadRssFeedItem feedItem, string? destination = null, CancellationToken ct = default);

    Task<DownloadSettingsSnapshot> ReadSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>保存 Download Station 全局与计划设置（Info.setserverconfig + Schedule.setconfig）。</summary>
    Task<MutationResult> UpdateSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DownloadSettingsUpdate update, CancellationToken ct = default);
}
