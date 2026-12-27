using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Files;

/// <summary>
/// 分享链接密码修改意图：保留原密码、替换为新密码或清除密码。
/// </summary>
public enum SharePasswordIntent
{
    Keep,
    Replace,
    Clear,
}

/// <summary>
/// 分享链接日期字段修改意图。
/// </summary>
public enum ShareDateIntent
{
    Keep,
    Set,
    Clear,
}

/// <summary>
/// 创建分享链接或文件收集请求的完整选项。
/// </summary>
public sealed record CreateShareLinkOptions(
    IReadOnlyList<string> Paths,
    string? Password = null,
    string? DateExpired = null,
    string? DateAvailable = null,
    int? ExpireTimes = null,
    bool EnableUpload = false,
    bool IsFileRequest = false,
    long? UploadLimitBytes = null,
    string? ProtectType = null,
    IReadOnlyList<string>? ProtectUsers = null,
    IReadOnlyList<string>? ProtectGroups = null,
    string? RequestName = null,
    string? RequestInfo = null);

/// <summary>
/// 编辑分享链接或文件收集请求参数（对应 SYNO.FileStation.Sharing edit v3）。
/// </summary>
public sealed record UpdateShareLinkRequest(
    string LinkId,
    SharePasswordIntent PasswordIntent = SharePasswordIntent.Keep,
    string? Password = null,
    ShareDateIntent DateExpiredIntent = ShareDateIntent.Keep,
    string? DateExpired = null,
    ShareDateIntent DateAvailableIntent = ShareDateIntent.Keep,
    string? DateAvailable = null,
    int? ExpireTimes = null,
    bool? EnableUpload = null,
    long? UploadLimitBytes = null,
    string? ProtectType = null,
    IReadOnlyList<string>? ProtectUsers = null,
    IReadOnlyList<string>? ProtectGroups = null,
    IReadOnlyList<string>? PreviousProtectUsers = null,
    IReadOnlyList<string>? PreviousProtectGroups = null,
    bool IsFileRequest = false,
    string? RequestName = null,
    string? RequestInfo = null);

/// <summary>
/// 归档压缩完整参数（对应 SYNO.FileStation.Compress v3）。
/// </summary>
public sealed record CompressOptions(
    IReadOnlyList<string> SourcePaths,
    string DestinationArchivePath,
    string Format = "zip",
    string Level = "moderate",
    string Mode = "add",
    string? Password = null);

/// <summary>
/// 归档解压完整参数（对应 SYNO.FileStation.Extract v2）。
/// </summary>
public sealed record ExtractArchiveOptions(
    string ArchivePath,
    string DestinationFolderPath,
    bool Overwrite = false,
    bool KeepDir = true,
    bool CreateSubfolder = true,
    IReadOnlyList<int>? ItemIds = null,
    string? Codepage = null,
    string? Password = null);

/// <summary>
/// DSM 13 项细粒度 ACL 权限开关（对应 SYNO.Core.ACL rules.permission）。
/// </summary>
public sealed record FileAclRights(
    bool ReadData = false,
    bool WriteData = false,
    bool ExecuteFile = false,
    bool AppendData = false,
    bool Delete = false,
    bool DeleteSub = false,
    bool ReadAttr = false,
    bool WriteAttr = false,
    bool ReadExtAttr = false,
    bool WriteExtAttr = false,
    bool ReadPerm = false,
    bool ChangePerm = false,
    bool TakeOwnership = false);

/// <summary>
/// DSM 4 项 ACL 继承范围开关（对应 SYNO.Core.ACL rules.inherit）。
/// </summary>
public sealed record FileAclInheritance(
    bool ChildFiles = true,
    bool ChildFolders = true,
    bool ThisFolder = true,
    bool AllDescendants = true);

/// <summary>
/// 单条显式 ACL 写入规则。
/// </summary>
public sealed record FileAclRuleEdit(
    string OwnerName,
    string OwnerType,
    string PermissionType,
    FileAclRights Rights,
    FileAclInheritance Inheritance);

/// <summary>
/// ACL / POSIX / 所有者权限写入请求（物理路径 RealPath 必填）。
/// </summary>
public sealed record FilePermissionWriteRequest(
    string RealPath,
    string? VirtualPath = null,
    bool IsDirectory = false,
    bool IsAclMode = true,
    bool IsInherited = true,
    string? OwnerName = null,
    string? OwnerType = "user",
    string? GroupName = null,
    string? PosixMode = null,
    IReadOnlyList<FileAclRuleEdit>? ExplicitRules = null,
    bool Recursive = false);

/// <summary>
/// SYNO.Core.ACL check_self_denied 自我拒绝预检结果。
/// </summary>
public sealed record AclSelfDeniedResult(
    bool IsDenied,
    string? DiagnosticMessage = null);

/// <summary>
/// CIFS / NFS 远程文件夹挂载请求（对应 SYNO.FileStation.Mount mount_remote v1）。
/// </summary>
public sealed record RemoteMountRequest(
    string Protocol,
    string Server,
    string RemotePath,
    string MountPoint,
    string? Account = null,
    string? Domain = null,
    string? Password = null,
    bool AutoMount = false,
    string NfsVersion = "3",
    string NfsTransport = "tcp");

/// <summary>
/// SYNO.FileStation.Mount.List get 返回的远程挂载或 ISO 挂载条目。
/// </summary>
public sealed record RemoteMountEntry(
    string MountPoint,
    string SourcePath,
    string ProtocolType,
    bool AutoMount,
    bool IsIso);

/// <summary>
/// SYNO.FileStation.Mount.List get 完整快照。
/// </summary>
public sealed record MountListSnapshot(
    bool EnableIsoMount,
    bool EnableRemoteMount,
    IReadOnlyList<RemoteMountEntry> RemoteMounts,
    IReadOnlyList<RemoteMountEntry> IsoMounts);

/// <summary>
/// 创建 VFS 远程连接配置请求（对应 SYNO.FileStation.VFS.Profile create v1）。
/// </summary>
public sealed record VfsProfileCreateRequest(
    string Protocol,
    string Hostname,
    int Port,
    string Alias,
    string Account,
    string? Password = null,
    string Codepage = "utf8",
    string UriPath = "/",
    bool UsesOneConnection = false);

/// <summary>
/// SYNO.Core.BandwidthControl 策略枚举：严格区分 NotExist（未配置/继承群组）与 Disabled（不限速），禁止将 NotExist 回写至 NAS。
/// </summary>
public enum BandwidthPolicyKind
{
    NotExist,
    Disabled,
    Enabled,
    Scheduled,
}

/// <summary>
/// File Station 传输限速规则（SYNO.Core.BandwidthControl list, protocol="FileStation"）。
/// </summary>
public sealed record BandwidthRuleItem(
    string Name,
    string OwnerType,
    string Protocol,
    BandwidthPolicyKind Policy,
    string SchedulePlan,
    long UploadLimit1,
    long DownloadLimit1,
    long UploadLimit2,
    long DownloadLimit2,
    long UploadResult,
    long DownloadResult);

/// <summary>
/// 更新单条 File Station 限速规则请求（拒绝 Policy == BandwidthPolicyKind.NotExist）。
/// </summary>
public sealed record BandwidthRuleUpdate(
    string Name,
    string OwnerType,
    BandwidthPolicyKind Policy,
    string SchedulePlan,
    long UploadLimit1,
    long DownloadLimit1,
    long UploadLimit2 = 0,
    long DownloadLimit2 = 0);

/// <summary>
/// File Station 差量设置更新请求（SYNO.FileStation.Settings set v1）。
/// </summary>
public sealed record FileStationSettingsUpdate(
    bool? TransferLogEnable = null,
    bool? UseUnixDefaultPerm = null,
    bool? EnableListUserGroup = null,
    string? SharingAllowMode = null,
    string? FileRequestAllowMode = null,
    string? RemoteMountAllowMode = null,
    string? VirtualDriveAllowMode = null,
    string? BandwidthPolicy = null,
    string? SchedulePlan = null,
    bool? EnableSharingCustomSetting = null,
    int? SharingDefaultLimit = null);

/// <summary>
/// 文件夹递归上传或下载统计结果。
/// </summary>
public sealed record FolderTransferResult(
    MutationResult Mutation,
    int SucceededFiles,
    int FailedFiles,
    int SkippedFiles,
    int CreatedFolders);

/// <summary>
/// 跨 NAS 复制或经核验后删源移动的结果。
/// </summary>
public sealed record CrossNasTransferResult(
    MutationResult Mutation,
    int TransferredFiles,
    int SkippedFiles,
    int FailedFiles,
    int SourceDeletedCount,
    IReadOnlyList<string> VerifiedSourcePathsReadyToDelete);

/// <summary>
/// 按分组模式（类型 / 日期 / 大小）聚合后的文件分组。
/// </summary>
public sealed record FileItemGroup(
    string GroupKey,
    IReadOnlyList<FileItem> Items);
