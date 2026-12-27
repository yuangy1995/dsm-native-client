using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.NasAdmin;

/// <summary>NAS 外接或内置挂载设备摘要（来自 SYNO.Core.System.info 的 usb_dev/sata_dev）。</summary>
public sealed record NasAttachedDeviceSummary(
    string Id,
    string Name,
    string Vendor,
    string Class);

/// <summary>NAS 系统硬件与固件概览（保留原有 8 个位置参数并补充完整硬件/时间/设备元数据）。</summary>
public sealed record NasSystemOverview(
    string Model,
    string FirmwareVersion,
    int CpuCores,
    long RamSizeMb,
    int SystemTemperature,
    bool TemperatureWarning,
    string UptimeText,
    string TimeZone)
{
    /// <summary>设备序列号（仅按需展示，严禁写入日志或诊断材料）。</summary>
    public string SerialNumber { get; init; } = string.Empty;
    public string FirmwareDate { get; init; } = string.Empty;
    public string CpuVendor { get; init; } = string.Empty;
    public string CpuFamily { get; init; } = string.Empty;
    public string CpuSeries { get; init; } = string.Empty;
    public int CpuClockSpeedMhz { get; init; }
    public string SystemTime { get; init; } = string.Empty;
    public string TimeZoneDescription { get; init; } = string.Empty;
    public IReadOnlyList<NasAttachedDeviceSummary> UsbDevices { get; init; } = [];
    public IReadOnlyList<NasAttachedDeviceSummary> SataDevices { get; init; } = [];
}

/// <summary>单网卡实时吞吐快照（total / eth0 / ovs_eth0 等）。</summary>
public sealed record NasNetworkInterfaceThroughput(
    string Device,
    long RxBytesPerSec,
    long TxBytesPerSec);

/// <summary>单块磁盘或存储卷的实时 I/O 利用率条目。</summary>
public sealed record NasDiskUtilizationItem(
    string Device,
    string DisplayName,
    long ReadBytesPerSec,
    long WriteBytesPerSec,
    long ReadIops,
    long WriteIops,
    int UtilizationPercent);

/// <summary>NFS 实时操作速率条目。</summary>
public sealed record NasNfsUtilizationItem(
    string Device,
    long ReadOps,
    long WriteOps);

/// <summary>NAS 实时性能快照（保留原有 4 字段并补充 CPU 细分、Swap、逐网卡、磁盘利用率、存储卷与 NFS 指标）。</summary>
public sealed record NasUtilizationSnapshot(
    int CpuPercent,
    int MemoryPercent,
    long NetworkRxBytesPerSec,
    long NetworkTxBytesPerSec)
{
    public long DiskReadBytesPerSec { get; init; }
    public long DiskWriteBytesPerSec { get; init; }
    public int CpuUserPercent { get; init; }
    public int CpuSystemPercent { get; init; }
    public int CpuOtherPercent { get; init; }
    public double? LoadAverage1Min { get; init; }
    public double? LoadAverage5Min { get; init; }
    public double? LoadAverage15Min { get; init; }
    public int SwapUsagePercent { get; init; }
    public long? MemoryTotalRealKb { get; init; }
    public long? MemoryAvailableRealKb { get; init; }
    public long? MemoryCachedKb { get; init; }
    public long? MemoryBufferKb { get; init; }
    public long? MemoryTotalSwapKb { get; init; }
    public long? MemoryAvailableSwapKb { get; init; }
    public IReadOnlyList<NasNetworkInterfaceThroughput> NetworkInterfaces { get; init; } = [];
    public int DiskUtilizationPercent { get; init; }
    public long DiskReadIops { get; init; }
    public long DiskWriteIops { get; init; }
    public IReadOnlyList<NasDiskUtilizationItem> DiskDevices { get; init; } = [];
    public long SpaceReadBytesPerSec { get; init; }
    public long SpaceWriteBytesPerSec { get; init; }
    public long SpaceReadIops { get; init; }
    public long SpaceWriteIops { get; init; }
    public IReadOnlyList<NasDiskUtilizationItem> SpaceVolumes { get; init; } = [];
    public IReadOnlyList<NasNfsUtilizationItem> NfsStats { get; init; } = [];
}

/// <summary>系统综合健康状态快照（聚合 SystemHealth、System.Status、NeedReboot 与 FanSpeed）。</summary>
public sealed record NasSystemHealthSnapshot(
    string Hostname,
    string HealthType,
    string HealthDescription,
    string Uptime,
    bool IsSystemCrashed,
    bool UpgradeReady,
    bool ExternalNicIncompatible,
    bool NeedsReboot,
    int? FanSpeedMode,
    IReadOnlyList<string> HealthInterfaces);

/// <summary>系统活动服务与监听端口条目（来自 SYNO.Core.Service.PortInfo.load）。</summary>
public sealed record NasServicePortItem(
    string ServiceName,
    string DisplayName,
    string Protocol,
    string Ports,
    string Direction);

/// <summary>NAS 存储卷条目（保留原有 5 个位置参数并补充挂载路径、所属池、可用容量、加密与只读属性）。</summary>
public sealed record NasVolumeItem(string Id, string Status, long TotalBytes, long UsedBytes, string? FileSystem)
{
    public string Name { get; init; } = string.Empty;
    public string MountPath { get; init; } = string.Empty;
    public string? PoolId { get; init; }
    public long AvailableBytes { get; init; } = Math.Max(0, TotalBytes - UsedBytes);
    public bool IsEncrypted { get; init; }
    public bool? ReportedEncrypted { get; init; }
    public bool IsWritable { get; init; } = true;
    public bool? ReportedWritable { get; init; }
    public long? MaxFsSizeBytes { get; init; }
}

/// <summary>NAS 硬盘条目（Device 字段保留原始路径用于 SMART 检测；补充厂商、序列号、盘位、SSD 寿命、坏道数等完整字段）。</summary>
public sealed record NasDiskItem(string Id, string Device, string Name, string Model, long SizeBytes, int Temperature, string Status, string SmartStatus)
{
    public string Vendor { get; init; } = string.Empty;
    public string SerialNumber { get; init; } = string.Empty;
    public string FirmwareVersion { get; init; } = string.Empty;
    public string DiskType { get; init; } = string.Empty;
    public bool IsSsd { get; init; }
    public int? BayNumber { get; init; }
    public string Location { get; init; } = string.Empty;
    public string UsedBy { get; init; } = string.Empty;
    public bool SupportsSmartTest { get; init; }
    public bool? Is4KNative { get; init; }
    public int? EstimatedLifePercent { get; init; }
    public int? BadSectorCount { get; init; }
    public bool ExceedBadSectorThreshold { get; init; }
    public bool IhmTesting { get; init; }
    public long? PowerOnHours { get; init; }
}

/// <summary>SSD 缓存条目（防御性解析 Storage.CGI.Storage.load_info 中的 ssdCaches/sharedCaches）。</summary>
public sealed record NasSsdCacheItem(
    string Id,
    string Status,
    string CacheType,
    long TotalBytes,
    long UsedBytes,
    string? VolumePath,
    IReadOnlyList<string> DiskIds);

/// <summary>NAS 存储总览（保留原有 2 字段并补充存储池、总体健康、盘位数、异常池与 SSD 缓存）。</summary>
public sealed record NasStorageOverview(IReadOnlyList<NasVolumeItem> Volumes, IReadOnlyList<NasDiskItem> Disks)
{
    public IReadOnlyList<NasStoragePoolItem> StoragePools { get; init; } = [];
    public string OverallStatus { get; init; } = string.Empty;
    public int? BayNumber { get; init; }
    public IReadOnlyList<string> DetectedPoolIds { get; init; } = [];
    public IReadOnlyList<string> MissingPoolIds { get; init; } = [];
    public IReadOnlyList<NasSsdCacheItem> SsdCaches { get; init; } = [];
}

/// <summary>系统日志条目。</summary>
public sealed record NasLogEntry(string Time, string Level, string User, string LogType, string Description);

/// <summary>当前活跃连接条目（保留原有 4 字段并补充 Pid/Did/Description/IsCurrent/CanBeKicked 用于精确识别与防自踢）。</summary>
public sealed record NasConnectionItem(string Who, string From, string Type, string Time)
{
    public int? Pid { get; init; }
    public string? Did { get; init; }
    public string? Description { get; init; }
    public bool IsHttpConnection { get; init; }
    public bool IsCurrent { get; init; }
    public bool CanBeKicked { get; init; } = true;
}

/// <summary>NAS 用户条目（保留原有 4 字段并补充三态过期信息）。</summary>
public sealed record NasUserItem(string Name, string Description, string Email, bool IsExpired)
{
    public NasUserExpiryState ExpiryState { get; init; } = IsExpired ? NasUserExpiryState.Now : NasUserExpiryState.Normal;
    public string ExpiryRawValue { get; init; } = IsExpired ? "now" : "normal";
}

/// <summary>计划任务条目（保留原有 7 字段并补充类型与下次触发时间）。</summary>
public sealed record NasScheduledTaskItem(int Id, string Name, string Owner, string RealOwner, string Action, bool Enabled, bool CanRun)
{
    public string TaskType { get; init; } = string.Empty;
    public string NextTriggerTime { get; init; } = string.Empty;
    public bool CanEdit { get; init; }
    public bool CanDelete { get; init; }
}

/// <summary>已安装套件摘要条目。</summary>
public sealed record NasPackageItem(string Id, string Name, string Version, string Status, string Description, bool Startable);

/// <summary>兼容旧只读列表的语义键值条目（不包含硬编码英文展示文本）。</summary>
public sealed record NasKeyValueItem(string Title, string Value, string Detail = "");

/// <summary>共享文件夹条目。</summary>
public sealed record NasShareFolderItem(string Name, string VolPath, string Description, bool EnableRecycleBin);

/// <summary>系统进程条目（Command 为剥离参数后的可执行基名，保留原有 4 字段并补充 GroupId/Status）。</summary>
public sealed record NasProcessItem(int Pid, string Command, double CpuPercent, long MemoryKb)
{
    public string? GroupId { get; init; }
    public string? Status { get; init; }
}

/// <summary>NAS 管理与套件中心领域仓储接口。</summary>
public interface INasAdminRepository
{
    Task<NasSystemOverview> GetSystemOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>尽力读取系统健康、状态、重启需求与风扇模式（单接口缺失自动降级，不阻断概览）。</summary>
    Task<NasSystemHealthSnapshot> GetSystemHealthAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>尽力读取系统活动服务端口表（SYNO.Core.Service.PortInfo.load v1）。</summary>
    Task<IReadOnlyList<NasServicePortItem>> ListServicePortsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<NasUtilizationSnapshot> GetUtilizationAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<NasStorageOverview> GetStorageOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> RunSmartTestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, string testType, CancellationToken ct = default);

    /// <summary>读取指定硬盘当前 SMART 检测状态（须传原始 device）。</summary>
    Task<NasSmartTestStatus?> GetSmartTestStatusAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, CancellationToken ct = default);

    /// <summary>读取指定硬盘 SMART 检测历史记录。</summary>
    Task<IReadOnlyList<NasSmartTestLogEntry>> GetSmartTestHistoryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, int offset = 0, int limit = 50, CancellationToken ct = default);

    Task<IReadOnlyList<NasLogEntry>> ListLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 100, CancellationToken ct = default);

    Task<IReadOnlyList<NasConnectionItem>> ListConnectionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> KickConnectionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasConnectionItem connection, CancellationToken ct = default);

    // ---- 账号与群组 ----

    Task<IReadOnlyList<NasUserItem>> ListUsersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasGroupItem>> ListGroupsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> CreateUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasUserUpsertRequest request, CancellationToken ct = default);

    Task<MutationResult> UpdateUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasUserUpsertRequest request, CancellationToken ct = default);

    Task<MutationResult> DeleteUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string username, string? currentUsername = null, CancellationToken ct = default);

    Task<MutationResult> CreateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string description = "", CancellationToken ct = default);

    Task<MutationResult> UpdateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string description, CancellationToken ct = default);

    Task<MutationResult> DeleteGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, CancellationToken ct = default);

    // ---- 计划任务 ----

    Task<IReadOnlyList<NasScheduledTaskItem>> ListScheduledTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SetScheduledTaskEnabledAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, bool enabled, CancellationToken ct = default);

    Task<MutationResult> RunScheduledTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, CancellationToken ct = default);

    /// <summary>创建计划任务（Core.TaskScheduler v4）。</summary>
    Task<MutationResult> CreateTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasScheduledTaskSaveRequest request, CancellationToken ct = default);

    /// <summary>更新计划任务（Core.TaskScheduler v4）。</summary>
    Task<MutationResult> UpdateTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasScheduledTaskSaveRequest request, CancellationToken ct = default);

    /// <summary>批量删除计划任务（Core.TaskScheduler v2 对象数组 tasks: [{id, real_owner}]）。</summary>
    Task<MutationResult> DeleteTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskTarget> targets, CancellationToken ct = default);

    /// <summary>批量启用/停用计划任务（Core.TaskScheduler v2 对象数组 status: [{id, real_owner, enable}]）。</summary>
    Task<MutationResult> SetTaskEnabledAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskEnableTarget> targets, CancellationToken ct = default);

    /// <summary>批量运行计划任务（Core.TaskScheduler v2 对象数组 tasks: [{id, real_owner}]）。</summary>
    Task<MutationResult> RunTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskTarget> targets, CancellationToken ct = default);

    /// <summary>读取计划任务执行历史（兼容 Core.TaskScheduler.get_history_status_list 顶层数组）。</summary>
    Task<IReadOnlyList<NasTaskHistoryEntry>> GetTaskHistoryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, string? realOwner = null, string? taskName = null, CancellationToken ct = default);

    /// <summary>按需读取计划任务脚本输出（stdout/stderr）。</summary>
    Task<NasTaskOutput> GetTaskOutputAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskName, string resultId, CancellationToken ct = default);

    // ---- 套件中心 ----

    Task<IReadOnlyList<NasPackageItem>> ListPackagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>
    /// 统一加载已安装套件、官方/测试/第三方目录、分类与权威升级候选元数据（支持 blforcereload 刷新）。
    /// </summary>
    Task<NasPackageCatalogSnapshot> LoadPackageCatalogSnapshotAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool forceReload = false, CancellationToken ct = default);

    Task<IReadOnlyList<NasPackageCatalogEntry>> ListPackagesByTabAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageTab tab, CancellationToken ct = default);

    Task<NasPackageCatalogEntry?> GetPackageDetailAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, CancellationToken ct = default);

    /// <summary>
    /// 获取套件图标原始图像字节（顺序：已安装 Thumb v1 -> Thumb.Server v1(128/72) -> 内联 base64 -> 安全无凭据 HTTPS thumbnail）。
    /// </summary>
    Task<byte[]?> GetPackageIconBytesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, string? version, bool isInstalled,
        IReadOnlyList<string>? thumbnailUrls = null, string? inlineIconBase64 = null,
        int size = 128, CancellationToken ct = default);

    /// <summary>
    /// 执行 DSM 7.2.1 套件安装/升级预检计划（Beta 协议 -> feasibility_check v1 -> get_queue 固定 v1 -> check 固定 v2）。
    /// </summary>
    Task<NasPackageInstallPlan> PreparePackageInstallPlanAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasPackageCatalogEntry> requestedEntries, CancellationToken ct = default);

    /// <summary>
    /// 执行单个计划项的安装或升级（完整支持快速路径、分步下载、status(task_id)、Download.check 签名门禁、向导与权威列表回读验证）。
    /// </summary>
    Task<MutationResult> ExecutePackageInstallPlanStepAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallPlanItem planItem, string volumePath, bool startAfterInstall,
        int stepIndex = 0, int totalSteps = 1,
        IProgress<NasPackageInstallProgress>? progress = null,
        Func<NasPackageDownloadCheckResult, Task<NasPackageWizardAnswers?>>? onWizardPrompt = null,
        Action<string>? onDownloadTaskStarted = null,
        CancellationToken ct = default);

    /// <summary>取消进行中的套件 SPK 下载（调用 SYNO.Core.Package.Installation.cancel v1，使用 taskid 字段）。</summary>
    Task<MutationResult> CancelPackageDownloadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default);

    /// <summary>清理本次下载或上传产生的暂存套件（clean(task_id) 或 delete(path)）。</summary>
    Task<MutationResult> CleanPackageTempAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? taskId, string? uploadedFilePath, CancellationToken ct = default);

    Task<MutationResult> ControlPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, bool start, CancellationToken ct = default);

    Task<MutationResult> InstallPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallRequest request, CancellationToken ct = default);

    Task<MutationResult> UpgradePackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallRequest request, CancellationToken ct = default);

    Task<MutationResult> UninstallPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, CancellationToken ct = default);

    Task<(string? UploadedTaskOrPath, MutationResult Result)> UploadSpkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string fileName, Stream spkStream, CancellationToken ct = default);

    Task<NasPackageCenterSettings> GetPackageCenterSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> UpdatePackageCenterSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageCenterSettingsUpdate update, CancellationToken ct = default);

    Task<IReadOnlyList<NasPackageSourceItem>> ListPackageSourcesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> AddPackageSourceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string feedUrl, CancellationToken ct = default);

    Task<MutationResult> DeletePackageSourceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string feedUrl, CancellationToken ct = default);

    // ---- 电源控制 ----

    Task<MutationResult> TriggerPowerActionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool reboot, CancellationToken ct = default);

    // ---- 结构化系统配置（读写） ----

    Task<NasFileServicesSettings> GetFileServicesSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveFileServicesSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasFileServicesUpdate update, CancellationToken ct = default);

    Task<NasTerminalSettings> GetTerminalSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveTerminalSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasTerminalSettings desired, CancellationToken ct = default);

    Task<NasNetworkSettings> GetNetworkSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveNetworkProxySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasProxyUpdate desired, CancellationToken ct = default);

    Task<IReadOnlyList<NasEthernetInterface>> ListEthernetInterfacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveEthernetInterfaceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasEthernetInterface desired, CancellationToken ct = default);

    Task<NasHardwarePowerSettings> GetHardwarePowerSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveHardwarePowerSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasHardwarePowerUpdate update, CancellationToken ct = default);

    Task<NasPowerScheduleSnapshot> GetPowerScheduleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SavePowerScheduleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasPowerScheduleEntry> entries, CancellationToken ct = default);

    Task<NasZramSettings> GetZramSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveZramSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool enableZram, CancellationToken ct = default);

    Task<NasRemoteAccessSettings> GetRemoteAccessSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveRemoteAccessSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasRemoteAccessUpdate update, CancellationToken ct = default);

    Task<NasSecuritySettings> GetSecuritySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveSecuritySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasSecurityUpdate update, CancellationToken ct = default);

    Task<NasRegionTimeSettings> GetRegionTimeSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasTimezoneOption>> ListTimezonesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> SaveRegionTimeSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasRegionTimeUpdate update, CancellationToken ct = default);

    Task<MutationResult> SyncNtpNowAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? server = null, CancellationToken ct = default);

    Task<IReadOnlyList<NasDdnsProvider>> ListDdnsProvidersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasDdnsRecord>> ListDdnsRecordDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> CreateDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default);

    Task<MutationResult> UpdateDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default);

    Task<MutationResult> TestDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default);

    Task<MutationResult> UpdateDdnsIpNowAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> DeleteDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string providerId, CancellationToken ct = default);

    Task<IReadOnlyList<NasExternalStorageDevice>> ListExternalStorageDevicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasShareAccessEntry>> ListShareAccessMatrixAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? shareName = null, CancellationToken ct = default);

    Task<IReadOnlyList<NasProcessGroupItem>> ListProcessGroupsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    // ---- 保留向后兼容的旧读取入口（内部已移除所有硬编码英文展示文案，仅返回语义键与原始值） ----

    Task<IReadOnlyList<NasKeyValueItem>> ListFileServicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasKeyValueItem>> ListTerminalInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasKeyValueItem>> ListNetworkInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasKeyValueItem>> ListExternalDevicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasKeyValueItem>> ListDdnsRecordsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasShareFolderItem>> ListShareFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<NasProcessItem>> ListProcessesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);
}
