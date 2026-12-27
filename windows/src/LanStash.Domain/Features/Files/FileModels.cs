namespace LanStash.Domain.Features.Files;

public enum FileViewMode
{
    List,
    Grid,
}

public enum FileGroupingMode
{
    None,
    Type,
    Date,
    Size,
}

public enum FileSortField
{
    Name,
    Size,
    ModifiedTime,
    Type,
    Owner,
}

public enum FileConflictResolution
{
    Cancel,
    Skip,
    Overwrite,
}

public sealed record FileOwnerInfo(string User, string Group, int Uid, int Gid);

public sealed record FileTimeInfo(long AccessTime, long ModifiedTime, long ChangeTime, long CreateTime)
{
    public DateTimeOffset? ModifiedDateTime =>
        ModifiedTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(ModifiedTime).ToLocalTime() : null;

    /// <summary>文件或文件夹创建时间（crtime）。</summary>
    public DateTimeOffset? CreatedDateTime =>
        CreateTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(CreateTime).ToLocalTime() : null;

    /// <summary>文件或文件夹最近访问时间（atime）。</summary>
    public DateTimeOffset? AccessedDateTime =>
        AccessTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(AccessTime).ToLocalTime() : null;
}

/// <summary>共享文件夹所在存储空间容量与只读状态（additional.volume_status）。</summary>
public sealed record FileVolumeStatus(
    long FreeSpaceBytes,
    long TotalSpaceBytes,
    bool IsReadOnly)
{
    /// <summary>已用空间（字节）。</summary>
    public long UsedSpaceBytes => Math.Max(0, TotalSpaceBytes - FreeSpaceBytes);

    /// <summary>已用空间占比（0–100）。</summary>
    public double UsedPercent => TotalSpaceBytes > 0
        ? Math.Clamp((double)UsedSpaceBytes / TotalSpaceBytes * 100.0, 0.0, 100.0)
        : 0.0;
}

public sealed record FileAclFlags(bool Append, bool Delete, bool Execute, bool Read, bool Write);

public sealed record FilePermissionSummary(
    int PosixMode,
    bool IsAclMode,
    FileAclFlags? Acl,
    bool DisableDownload,
    bool DisableList,
    bool DisableModify);

public sealed record FileItem(
    string Name,
    string Path,
    bool IsDirectory,
    string? RealPath = null,
    long Size = 0,
    string? FileType = null,
    string? MountPointType = null,
    FileOwnerInfo? Owner = null,
    FileTimeInfo? Time = null,
    FilePermissionSummary? Permission = null)
{
    /// <summary>共享文件夹存储空间容量与只读状态（仅根共享及支持该字段的挂载目录返回）。</summary>
    public FileVolumeStatus? VolumeStatus { get; init; }
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".heic", ".heif", ".hif", ".webp", ".tif", ".tiff", ".bmp" };
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".avi", ".mkv", ".webm", ".mpeg", ".mpg", ".flv", ".3gp", ".mts", ".m2ts", ".wmv" };
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".m4a", ".wav", ".flac", ".aac", ".ogg", ".opus", ".wma" };
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".md", ".markdown", ".json", ".geojson", ".xml", ".yaml", ".yml", ".csv", ".tsv", ".log", ".ini", ".conf", ".toml", ".cs", ".swift", ".kt", ".kts", ".java", ".ts", ".tsx", ".js", ".jsx", ".py", ".rb", ".go", ".rs", ".sh", ".zsh", ".ps1", ".html", ".css" };
    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx" };
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".xz", ".iso" };

    public string Extension => IsDirectory ? string.Empty : System.IO.Path.GetExtension(Name);
    public bool IsImage => !IsDirectory && ImageExtensions.Contains(Extension);
    public bool IsVideo => !IsDirectory && VideoExtensions.Contains(Extension);
    public bool IsAudio => !IsDirectory && AudioExtensions.Contains(Extension);
    public bool IsPdf => !IsDirectory && string.Equals(Extension, ".pdf", StringComparison.OrdinalIgnoreCase);
    public bool IsTextEditable => !IsDirectory && TextExtensions.Contains(Extension);
    public bool IsOfficeDocument => !IsDirectory && OfficeExtensions.Contains(Extension);
    public bool IsArchive => !IsDirectory && ArchiveExtensions.Contains(Extension);
    public bool SupportsThumbnail => IsImage || IsVideo;
}

public sealed record FileServiceInfo(
    bool IsManager,
    string Hostname,
    bool SupportSharing,
    bool SupportVfs,
    bool SupportFileRequest,
    bool EnableIsoMount,
    bool EnableRemoteMount,
    string SystemCodepage,
    int Uid);

public sealed record FileListPage(
    int Offset,
    int Total,
    IReadOnlyList<FileItem> Items);

public sealed record FileFavoriteItem(string Path, string Name, string Status);

public sealed record FileBackgroundTaskItem(
    string TaskId,
    string Api,
    string Method,
    bool Finished,
    double Progress,
    string? Path = null,
    string? DestFolderPath = null);

/// <summary>
/// File Station 高级搜索条件（对应 SYNO.FileStation.Search v2 全部字段）。
/// </summary>
public sealed record FileSearchQuery(
    IReadOnlyList<string> FolderPaths,
    string Pattern,
    bool Recursive = true,
    string FileType = "all",
    bool SearchContent = false,
    string? Extension = null,
    long? SizeFrom = null,
    long? SizeTo = null,
    string? Owner = null,
    string? Group = null,
    long? ModifiedTimeFrom = null,
    long? ModifiedTimeTo = null,
    long? CreateTimeFrom = null,
    long? CreateTimeTo = null,
    long? AccessTimeFrom = null,
    long? AccessTimeTo = null);

public sealed record FileSearchPage(
    string TaskId,
    bool Finished,
    int Offset,
    int Total,
    bool HasUnindexedShare,
    IReadOnlyList<FileItem> Items)
{
    /// <summary>
    /// 与 DSM 字段 has_not_index_share 语义对齐的别名属性，指示存在未建索引的共享文件夹。
    /// </summary>
    public bool HasNotIndexShare => HasUnindexedShare;
}

/// <summary>
/// 完整 4 步异步搜索结果（start -> list -> stop/clean）。
/// </summary>
public sealed record FileSearchResult(
    IReadOnlyList<FileItem> Items,
    int Total,
    bool HasNotIndexShare,
    bool Truncated = false);

public sealed record DirectorySizeSnapshot(bool Finished, int DirectoryCount, int FileCount, long TotalSize);

public sealed record FileShareLinkItem(
    string Id,
    string Name,
    string Path,
    string Url,
    bool IsFolder,
    bool HasPassword,
    string? DateExpired,
    string? DateAvailable,
    int ExpireTimes,
    bool EnableUpload,
    string? LinkOwner,
    string? ProtectType = null,
    IReadOnlyList<string>? ProtectUsers = null,
    IReadOnlyList<string>? ProtectGroups = null,
    long UploadLimitBytes = 0,
    string? RequestName = null,
    string? RequestInfo = null,
    string? Status = null,
    bool IsFileRequest = false);

public sealed record ArchiveEntryItem(
    int ItemId,
    string Name,
    string Path,
    bool IsDirectory,
    long Size);

public sealed record VirtualMountItem(
    string MountPoint,
    string SourcePath,
    string ProtocolType,
    bool IsIso);

public sealed record VfsProtocolItem(
    string Protocol,
    string Name,
    int DefaultPort,
    bool HasServer);

public sealed record VfsProfileItem(
    string Id,
    string Protocol,
    string ProtocolName,
    string Hostname,
    int Port,
    string Alias,
    string Account,
    string Uri,
    int ConnectStatus);

public sealed record FileAclEntry(
    string OwnerName,
    string OwnerType,
    string PermissionType,
    bool CanRead,
    bool CanWrite,
    bool CanExecute,
    bool CanDelete,
    bool IsInherited);

public sealed record FileAclSnapshot(
    string RealPath,
    string OwnerName,
    bool IsAcl,
    bool IsInherited,
    bool AclEditable,
    bool CanChangePermission,
    IReadOnlyList<FileAclEntry> Entries);

public sealed record FileStationSettingsSnapshot(
    bool BandwidthEnable,
    bool SharingAllow,
    bool FileRequestAllow,
    bool TransferLogEnable,
    bool UseUnixDefaultPerm,
    string? BandwidthPolicy = null,
    string? SchedulePlan = null,
    string? SharingAllowMode = null,
    string? FileRequestAllowMode = null,
    string? RemoteMountAllowMode = null,
    string? VirtualDriveAllowMode = null,
    bool EnableListUserGroup = false,
    bool EnableSharingCustomSetting = false,
    int SharingDefaultLimit = 0);
