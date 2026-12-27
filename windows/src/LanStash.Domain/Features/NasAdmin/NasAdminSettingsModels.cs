namespace LanStash.Domain.Features.NasAdmin;

/// <summary>NAS 存储池条目（保留原有 7 个位置参数并补充名称、可写状态、数据清理状态与热备盘）。</summary>
public sealed record NasStoragePoolItem(
    string Id,
    string Status,
    string RaidType,
    long TotalBytes,
    long UsedBytes,
    IReadOnlyList<string> DiskIds,
    long NextScheduleTimeUnix)
{
    public string Name { get; init; } = string.Empty;
    public string SummaryStatus { get; init; } = string.Empty;
    public bool IsWritable { get; init; } = true;
    public bool? ReportedWritable { get; init; }
    public bool IsScrubbing { get; init; }
    public bool? ReportedScrubbing { get; init; }
    public IReadOnlyList<string> SpareDiskIds { get; init; } = [];
    public long? MaximalDiskSizeBytes { get; init; }
    public long? MinimalDiskSizeBytes { get; init; }
}

/// <summary>硬盘 SMART 当前检测状态。</summary>
public sealed record NasSmartTestStatus(
    string Device,
    long LatestTestTimeUnix,
    string LatestTestResult,
    string LatestTestType,
    int QuickTimeMinutes,
    int ExtendTimeMinutes,
    int RemainPercent,
    bool IsTesting);

/// <summary>硬盘 SMART 检测历史记录条目。</summary>
public sealed record NasSmartTestLogEntry(
    string Type,
    string TestType,
    string Result,
    int TestCode,
    long TimeUnix);

/// <summary>NAS 服务进程分组摘要（SYNO.Core.System.ProcessGroup）。</summary>
public sealed record NasProcessGroupItem(
    string Id,
    string Name,
    string Status,
    int ProcessCount);

/// <summary>文件服务结构化只读配置。</summary>
public sealed record NasFileServicesSettings(
    bool? SmbEnabled,
    string SmbWorkgroup,
    bool? AfpEnabled,
    bool? NfsEnabled,
    bool? FtpEnabled,
    bool? FtpsEnabled,
    int? FtpPort,
    bool? SftpEnabled,
    int? SftpPort,
    bool? SsdpEnabled,
    bool? BonjourEnabled,
    bool? TimeMachineEnabled,
    int? DsmHttpPort,
    int? DsmHttpsPort);

/// <summary>文件服务差量更新请求。</summary>
public sealed record NasFileServicesUpdate(
    bool? SmbEnabled = null,
    string? SmbWorkgroup = null,
    bool? NfsEnabled = null,
    bool? FtpEnabled = null,
    bool? FtpsEnabled = null,
    int? FtpPort = null,
    bool? SftpEnabled = null,
    int? SftpPort = null,
    bool? SsdpEnabled = null,
    bool? BonjourEnabled = null,
    bool? TimeMachineEnabled = null,
    int? DsmHttpPort = null,
    int? DsmHttpsPort = null);

/// <summary>终端（SSH/Telnet）结构化配置。</summary>
public sealed record NasTerminalSettings(
    bool SshEnabled,
    int SshPort,
    bool TelnetEnabled);

/// <summary>网络基础与代理结构化配置。</summary>
public sealed record NasNetworkSettings(
    string ServerName,
    string Gateway,
    string DnsPrimary,
    string DnsSecondary,
    bool ProxyEnabled,
    string HttpProxyHost,
    int? HttpProxyPort,
    string HttpsProxyHost,
    int? HttpsProxyPort,
    bool ProxyAuthEnabled,
    string ProxyUsername,
    bool BypassLocal);

/// <summary>网络代理保存请求（端口号按 DSM 规范以数字字符串编码）。</summary>
public sealed record NasProxyUpdate(
    bool ProxyEnabled,
    string HttpProxyHost,
    int? HttpProxyPort,
    string HttpsProxyHost,
    int? HttpsProxyPort,
    bool ProxyAuthEnabled = false,
    string? ProxyUsername = null,
    string? ProxyPassword = null,
    bool BypassLocal = true);

/// <summary>以太网接口结构化配置（兼容 eth* 与 ovs_eth*）。</summary>
public sealed record NasEthernetInterface(
    string Id,
    string? IpAddress,
    string? SubnetMask,
    string? Gateway,
    string MacAddress,
    long SpeedMbps,
    bool DhcpEnabled,
    bool? IsDefaultGateway,
    int? Mtu,
    bool? VlanEnabled,
    int? VlanId,
    string? Dns,
    string Status);

/// <summary>硬件与电源结构化配置（深度休眠字段在写入时按 DSM 契约编码为 0/1 整型）。</summary>
public sealed record NasHardwarePowerSettings(
    bool? BeepOnFanFail,
    bool? BeepOnVolumeCrash,
    int? FanSpeedMode,
    int? InternalHdIdleMinutes,
    int? UsbIdleMinutes,
    bool? SataDeepSleep,
    bool? EunitDeepSleep,
    bool? EnableHibernationLog,
    bool? IgnoreNetbiosBroadcast,
    bool? AutoPoweroffEnabled,
    int? LedBrightness,
    bool? PowerRecoveryEnabled,
    bool? UpsEnabled,
    string? UpsMode,
    int? UpsDelaySeconds,
    int? UpsBatteryCharge,
    int? UpsRuntimeSeconds);

/// <summary>硬件与电源差量更新请求。</summary>
public sealed record NasHardwarePowerUpdate(
    bool? BeepOnFanFail = null,
    bool? BeepOnVolumeCrash = null,
    int? FanSpeedMode = null,
    int? InternalHdIdleMinutes = null,
    int? UsbIdleMinutes = null,
    bool? SataDeepSleep = null,
    bool? EunitDeepSleep = null,
    bool? EnableHibernationLog = null,
    bool? IgnoreNetbiosBroadcast = null,
    bool? AutoPoweroffEnabled = null,
    int? LedBrightness = null,
    bool? PowerRecoveryEnabled = null,
    bool? UpsEnabled = null,
    string? UpsMode = null,
    int? UpsDelaySeconds = null);

/// <summary>电源计划动作类型。</summary>
public enum NasPowerScheduleAction
{
    Startup,
    Shutdown,
}

/// <summary>单条电源计划规则。</summary>
public sealed record NasPowerScheduleEntry(
    string Id,
    NasPowerScheduleAction Action,
    bool Enabled,
    int Hour,
    int Minute,
    IReadOnlyList<DayOfWeek> Weekdays);

/// <summary>电源计划快照。</summary>
public sealed record NasPowerScheduleSnapshot(
    IReadOnlyList<NasPowerScheduleEntry> Entries,
    bool Editable);

/// <summary>ZRAM 压缩算法分类。</summary>
public enum NasZramAlgorithm
{
    Unknown,
    Lz4,
    Lzo,
    Zstd,
}

/// <summary>ZRAM 内存压缩结构化配置。</summary>
public sealed record NasZramSettings(
    bool? Enabled,
    long? ConfiguredBytes,
    NasZramAlgorithm Algorithm,
    bool? NeedsReboot);

/// <summary>远程访问（QuickConnect 与 UPnP）结构化配置。</summary>
public sealed record NasRemoteAccessSettings(
    bool? QuickConnectEnabled,
    string QuickConnectId,
    string ServerAlias,
    string Domain,
    bool? RelayEnabled,
    bool? UpnpEnabled,
    bool? UpnpForceEnabled);

/// <summary>远程访问差量更新请求。</summary>
public sealed record NasRemoteAccessUpdate(
    bool? QuickConnectEnabled = null,
    string? ServerAlias = null,
    bool? RelayEnabled = null,
    bool? UpnpEnabled = null);

/// <summary>单个网口 DoS 防护开关。</summary>
public sealed record NasDosAdapterSetting(string Adapter, bool Enabled);

/// <summary>安全防护（自动封锁、DoS 防护、防火墙）结构化配置。</summary>
public sealed record NasSecuritySettings(
    bool? AutoBlockEnabled,
    int? AutoBlockAttempts,
    int? AutoBlockWithinMinutes,
    bool? AutoBlockExpirationEnabled,
    int? AutoBlockExpireDays,
    IReadOnlyList<NasDosAdapterSetting> DosAdapters,
    bool? FirewallEnabled,
    string FirewallProfileName,
    bool? PortCheckEnabled);

/// <summary>安全防护差量更新请求。</summary>
public sealed record NasSecurityUpdate(
    bool? AutoBlockEnabled = null,
    int? AutoBlockAttempts = null,
    int? AutoBlockWithinMinutes = null,
    bool? AutoBlockExpirationEnabled = null,
    int? AutoBlockExpireDays = null,
    IReadOnlyList<NasDosAdapterSetting>? DosAdapters = null,
    bool? FirewallEnabled = null,
    string? FirewallProfileName = null,
    bool? PortCheckEnabled = null);

/// <summary>时区可选项。</summary>
public sealed record NasTimezoneOption(string Value, string Display, string Offset);

/// <summary>区域与时间（NTP）结构化配置。</summary>
public sealed record NasRegionTimeSettings(
    bool NtpEnabled,
    string NtpServer,
    string Timezone,
    string DateFormat,
    string TimeFormat,
    string CurrentTimeText,
    long Timestamp);

/// <summary>区域与时间更新请求。</summary>
public sealed record NasRegionTimeUpdate(
    bool? NtpEnabled = null,
    string? NtpServer = null,
    string? Timezone = null,
    string? DateFormat = null,
    string? TimeFormat = null);

/// <summary>DDNS 服务商条目。</summary>
public sealed record NasDdnsProvider(string Id, string Name);

/// <summary>DDNS 记录结构化模型（携带 DdnsStatusKind 供 UI 本地化展示）。</summary>
public sealed record NasDdnsRecord(
    string ProviderId,
    string Hostname,
    string Username,
    string ExternalIp,
    string Ipv6,
    bool Enabled,
    bool Heartbeat,
    DdnsStatusKind StatusKind,
    string RawStatus,
    string LastUpdated,
    string? NetworkType = null,
    string? InterfaceV4 = null,
    string? InterfaceV6 = null);

/// <summary>DDNS 记录创建/更新/测试请求（密码仅内存传递，不回显）。</summary>
public sealed record NasDdnsUpsertRequest(
    string ProviderId,
    string Hostname,
    string Username,
    string? Password,
    bool Enabled = true,
    bool Heartbeat = false,
    string? ExistingRecordId = null,
    string? NetworkType = null,
    string? ExternalIp = null,
    string? Ipv6 = null,
    string? InterfaceV4 = null,
    string? InterfaceV6 = null);

/// <summary>外接存储总线类型。</summary>
public enum NasExternalStorageBus
{
    Usb,
    ESata,
}

/// <summary>外接存储设备结构化条目（只读）。</summary>
public sealed record NasExternalStorageDevice(
    string DeviceId,
    string Title,
    string Product,
    string Vendor,
    NasExternalStorageBus Bus,
    string Status,
    long TotalBytes,
    long UsedBytes);

/// <summary>共享文件夹访问权限矩阵条目。</summary>
public sealed record NasShareAccessEntry(
    string ShareName,
    string PrincipalName,
    string PrincipalType,
    string Permission);

/// <summary>套件中心分类标签页。</summary>
public enum NasPackageTab
{
    Installed,
    All,
    Updates,
    Beta,
    Community,
}

/// <summary>套件中心分类条目（来自 SYNO.Core.Package.Server.list 的 categories[]）。</summary>
public sealed record NasPackageCategory(string Id, string Name);

/// <summary>套件中心目录与详情条目（保留原有 18 个位置参数并补充完整 DSM 7.2.1 升级、图标、日志与依赖元数据）。</summary>
public sealed record NasPackageCatalogEntry(
    string Id,
    string Name,
    string Version,
    string? InstalledVersion,
    string Status,
    string Description,
    string Maintainer,
    string Distributor,
    bool Startable,
    bool CanUninstall,
    bool IsBeta,
    bool IsCommunity,
    bool HasUpgrade,
    bool SupportsQuickInstall,
    string? DownloadUrl = null,
    string? Checksum = null,
    long? FileSizeBytes = null,
    int? PackageType = null)
{
    /// <summary>复合目录键（"{Id}:{beta|stable}"），防止正式版与测试版条目相互覆盖。</summary>
    public string CatalogKey { get; init; } = $"{Id}:{(IsBeta ? "beta" : "stable")}";
    public string Changelog { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public bool IsOfficial { get; init; } = !IsCommunity;
    public IReadOnlyList<string> Categories { get; init; } = [];
    public IReadOnlyList<string> ThumbnailUrls { get; init; } = [];
    public string? InlineIconBase64 { get; init; }
    public IReadOnlyList<string> DsmApps { get; init; } = [];
    public string? InstallType { get; init; }
    public bool? InstallOnColdStorage { get; init; }
    public bool CanStart { get; init; }
    public bool CanStop { get; init; }
    public long? InstalledTimestampUnix { get; init; }
    public string? Price { get; init; }
    public bool IsPaidPackage => !string.IsNullOrWhiteSpace(Price) && (PackageType is null || PackageType != 0);
    public IReadOnlyList<string> DependencyPackageNames { get; init; } = [];
    public string? PackageUrl { get; init; }

    /// <summary>仅驻留内存的最小预检元数据 JSON（用于转发给 Installation.check v2，绝不写入日志或持久化）。</summary>
    public string? RawCheckMetadataJson { get; init; }
}

/// <summary>套件中心统一目录快照（一次性覆盖 5 个标签页、更新角标数量、分类与第三方来源可用性）。</summary>
public sealed record NasPackageCatalogSnapshot(
    IReadOnlyList<NasPackageCatalogEntry> Installed,
    IReadOnlyList<NasPackageCatalogEntry> All,
    IReadOnlyList<NasPackageCatalogEntry> Updates,
    IReadOnlyList<NasPackageCatalogEntry> Beta,
    IReadOnlyList<NasPackageCatalogEntry> Community,
    IReadOnlyList<NasPackageCategory> Categories,
    bool CommunityAvailable,
    bool ServerCatalogAvailable);

/// <summary>套件安装或升级请求（保留原有 10 个位置参数并补充目标版本、向导参数与预检元数据）。</summary>
public sealed record NasPackageInstallRequest(
    string PackageId,
    string VolumePath,
    bool QuickInstall = true,
    bool IsOfficial = true,
    bool IsBeta = false,
    bool StartAfterInstall = true,
    string? DownloadUrl = null,
    string? Checksum = null,
    long? FileSizeBytes = null,
    int? PackageType = null)
{
    public string? TargetVersion { get; init; }
    public string? ExtraValuesJson { get; init; }
    public string? UploadedOrCheckedTaskId { get; init; }
    public string? UploadedFilePath { get; init; }
    public bool ManualUpload { get; init; }
    public string? RawCheckMetadataJson { get; init; }
}

/// <summary>套件安装异步状态快照（兼容顶层 taskid/progress/finished 与 data 合并响应）。</summary>
public sealed record NasPackageInstallStatus(
    string? TaskId,
    double? Progress,
    bool Finished,
    bool QuickInstall,
    int? ErrorCode = null)
{
    public bool? Success { get; init; }
}

/// <summary>套件安装/升级预检计划中的单个有序执行项。</summary>
public sealed record NasPackageInstallPlanItem(
    NasPackageCatalogEntry Entry,
    IReadOnlyList<NasPackageVolumeInfo> Volumes,
    string DefaultVolumePath,
    bool IsSystemPackage,
    bool IsUpgrade);

/// <summary>DSM 7.2.1 套件安装/升级完整预检计划结果。</summary>
public sealed record NasPackageInstallPlan(
    IReadOnlyList<NasPackageInstallPlanItem> Items,
    IReadOnlyList<string> NonExistPackages,
    IReadOnlyList<string> ConflictedPackages,
    IReadOnlyList<string> BrokenPackages,
    IReadOnlyList<string> ReplacedPackages,
    IReadOnlyList<string> PausedPackages,
    bool IsBusy,
    bool BetaAgreementRequired,
    bool NeedsVolumeSelection);

/// <summary>套件安装/升级实时进度阶段。</summary>
public enum NasPackageInstallPhase
{
    Preflight,
    Downloading,
    VerifyingDownload,
    NeedsOptions,
    Installing,
    VerifyingResult,
    Completed,
    Cancelled,
    Failed,
    Unverified,
}

/// <summary>套件安装/升级实时进度汇报快照。</summary>
public sealed record NasPackageInstallProgress(
    string PackageId,
    string PackageName,
    int StepIndex,
    int TotalSteps,
    NasPackageInstallPhase Phase,
    double? ProgressFraction,
    bool CanCancelDownload,
    string? ActiveTaskId = null);

/// <summary>套件分步安装向导字段类型。</summary>
public enum NasPackageWizardFieldKind
{
    Description,
    Text,
    Password,
    Checkbox,
    Radio,
    Choice,
}

/// <summary>向导静态单选/下拉选项。</summary>
public sealed record NasPackageWizardOption(string Value, string Label);

/// <summary>套件分步安装向导字段定义。</summary>
public sealed record NasPackageWizardField(
    string Key,
    string Label,
    NasPackageWizardFieldKind Kind,
    string DefaultText,
    bool DefaultBool,
    bool Required,
    IReadOnlyList<NasPackageWizardOption> Options);

/// <summary>SYNO.Core.Package.Installation.Download.check v1 校验结果。</summary>
public sealed record NasPackageDownloadCheckResult(
    string PackageId,
    string? TaskId,
    string? Filename,
    int PackageType,
    bool Startable,
    bool InstallReboot,
    string? LicenseText,
    IReadOnlyList<NasPackageWizardField> Fields,
    bool HasUnsupportedWizardFields,
    string? CodesignError,
    string? RawCheckMetadataJson);

/// <summary>用户提交的分步安装许可与向导选项。</summary>
public sealed record NasPackageWizardAnswers(
    bool LicenseAccepted,
    string ExtraValuesJson,
    string? VolumePath = null,
    bool? StartAfterInstall = null);

/// <summary>套件安装目标卷信息。</summary>
public sealed record NasPackageVolumeInfo(
    string MountPoint,
    string DisplayName,
    long FreeBytes,
    long TotalBytes);

/// <summary>套件中心全局设置快照（无默认卷 4501 明确以 HasDefaultVolume=false 表示）。</summary>
public sealed record NasPackageCenterSettings(
    bool AutoUpdateEnabled,
    bool AutoUpdateAll,
    bool AutoUpdateImportant,
    bool BetaChannelEnabled,
    int TrustLevel,
    bool EmailNotificationEnabled,
    string? DefaultVolumePath,
    bool HasDefaultVolume,
    IReadOnlyList<NasPackageVolumeInfo> AvailableVolumes);

/// <summary>套件中心设置更新请求。</summary>
public sealed record NasPackageCenterSettingsUpdate(
    bool? AutoUpdateEnabled = null,
    bool? AutoUpdateAll = null,
    bool? AutoUpdateImportant = null,
    bool? BetaChannelEnabled = null,
    int? TrustLevel = null,
    bool? EmailNotificationEnabled = null,
    string? DefaultVolumePath = null);

/// <summary>第三方套件来源条目。</summary>
public sealed record NasPackageSourceItem(string Name, string FeedUrl);

/// <summary>计划任务 v2 写命令目标对象（严格携带 id 与 real_owner）。</summary>
public sealed record NasTaskTarget(int Id, string RealOwner);

/// <summary>计划任务 v2 启停命令目标对象（严格携带 id、real_owner、enable）。</summary>
public sealed record NasTaskEnableTarget(int Id, string RealOwner, bool Enable);

/// <summary>计划任务创建/编辑请求（Core.TaskScheduler v4）。</summary>
public sealed record NasScheduledTaskSaveRequest(
    int? Id,
    string Name,
    string Owner,
    string? RealOwner,
    bool Enabled,
    string Script,
    int DateType,
    string WeekDays,
    int Hour,
    int Minute,
    int RepeatDate = 0,
    int RepeatHour = 0,
    int RepeatMinute = 0,
    int LastWorkHour = 0,
    string? Date = null,
    IReadOnlyList<int>? MonthlyWeek = null,
    bool NotifyOnError = false,
    string NotificationEmails = "",
    bool IsRootTask = false);

/// <summary>计划任务执行历史记录条目。</summary>
public sealed record NasTaskHistoryEntry(
    string ResultId,
    string StartTime,
    string StopTime,
    string ExitType,
    int ExitCode,
    long Timestamp);

/// <summary>计划任务执行输出内容。</summary>
public sealed record NasTaskOutput(string Stdout, string Stderr);

/// <summary>NAS 用户过期三态枚举。</summary>
public enum NasUserExpiryState
{
    Normal,
    Now,
    ScheduledDate,
}

/// <summary>NAS 群组条目。</summary>
public sealed record NasGroupItem(string Name, string Description, int? Gid = null);

/// <summary>NAS 用户创建/更新请求（expired 支持 "normal"|"now"|日期三态）。</summary>
public sealed record NasUserUpsertRequest(
    string Name,
    string Description,
    string Email,
    NasUserExpiryState ExpiryState = NasUserExpiryState.Normal,
    string? ExpiryDate = null,
    string? Password = null,
    IReadOnlyList<string>? Groups = null);
