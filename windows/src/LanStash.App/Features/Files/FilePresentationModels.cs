using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Files;

/// <summary>
/// 文件网格缩略图尺寸档位。
/// </summary>
public enum FileGridSizeMode
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// 动态解析当前主题资源画刷，确保浅色（雾白）与深色（深墨）切换时列表与网格图标配色实时更新，绝不冻结旧主题画刷。
/// </summary>
internal static class FileThemeBrushHelper
{
    public static IBrush Resolve(string resourceKey)
    {
        var app = Avalonia.Application.Current;
        if (app is not null &&
            app.TryGetResource(resourceKey, app.ActualThemeVariant, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }

        return Brushes.Gray;
    }
}

/// <summary>
/// 文件浏览器单个条目展示模型，支持网格缩略图、列表多列元数据与动态主题配色刷新。
/// </summary>
public sealed class FilePresentationItem : INotifyPropertyChanged
{
    private Bitmap? _thumbnail;
    private double _gridTileWidth;
    private double _gridIconBoxSize;
    private bool _isSelected;
    private readonly string _iconBrushKey;

    public FileItem Item { get; }
    public string Name => Item.Name;
    public string Path => Item.Path;
    public bool IsDirectory => Item.IsDirectory;
    public string FormattedSize => Item.IsDirectory ? "—" : DisplayFormatters.FormatBytes(Item.Size);
    public string FormattedModified => DisplayFormatters.FormatUnixSeconds(Item.Time?.ModifiedTime ?? 0);
    public string FormattedCreated => DisplayFormatters.FormatUnixSeconds(Item.Time?.CreateTime ?? 0);
    public string FormattedAccessed => DisplayFormatters.FormatUnixSeconds(Item.Time?.AccessTime ?? 0);
    public string KindLabel => ResolveKindLabel(Item);
    public string OwnerLabel => string.IsNullOrWhiteSpace(Item.Owner?.User) ? "—" : Item.Owner.User;

    /// <summary>所有者与群组组合显示（例如 alice : users）。</summary>
    public string OwnerGroupLabel
    {
        get
        {
            var user = Item.Owner?.User?.Trim();
            var group = Item.Owner?.Group?.Trim();
            if (string.IsNullOrEmpty(user) && string.IsNullOrEmpty(group)) return "—";
            if (string.IsNullOrEmpty(group)) return user!;
            if (string.IsNullOrEmpty(user)) return group;
            return $"{user} : {group}";
        }
    }

    /// <summary>共享文件夹容量信息是否可用。</summary>
    public bool HasVolumeStatus => Item.VolumeStatus is { TotalSpaceBytes: > 0 };

    /// <summary>共享文件夹是否处于只读状态。</summary>
    public bool IsReadOnlyVolume => Item.VolumeStatus?.IsReadOnly == true;

    /// <summary>共享文件夹已用空间百分比（0–100）。</summary>
    public double VolumeUsedPercent => Item.VolumeStatus?.UsedPercent ?? 0.0;

    /// <summary>共享文件夹已用/总容量摘要。</summary>
    public string VolumeUsageSummary => Item.VolumeStatus is { TotalSpaceBytes: > 0 } vol
        ? LocalizationService.Current.Format(
            "FilesVolumeUsageSummary",
            DisplayFormatters.FormatBytes(vol.UsedSpaceBytes),
            DisplayFormatters.FormatBytes(vol.TotalSpaceBytes))
        : string.Empty;

    /// <summary>共享文件夹剩余可用空间摘要。</summary>
    public string VolumeFreeSummary => Item.VolumeStatus is { TotalSpaceBytes: > 0 } vol
        ? LocalizationService.Current.Format("FilesVolumeFreeSpace", DisplayFormatters.FormatBytes(vol.FreeSpaceBytes))
        : string.Empty;

    /// <summary>单行容量摘要（列表行副标题用）。</summary>
    public string VolumeInlineSummary => HasVolumeStatus
        ? $"{VolumeUsageSummary} · {VolumeFreeSummary}"
        : string.Empty;

    /// <summary>是否为远程挂载目录（SMB / NFS / ISO）。</summary>
    public bool HasMountPointType => !string.IsNullOrWhiteSpace(Item.MountPointType);

    /// <summary>挂载协议短徽章文案。</summary>
    public string MountPointBadge => ResolveMountPointBadge(Item.MountPointType);

    /// <summary>若条目位于共享文件夹回收站（/&lt;share&gt;/#recycle/...），提取其来源共享文件夹名称。</summary>
    public string RecycleSourceShare { get; }

    /// <summary>是否带有回收站来源共享文件夹信息。</summary>
    public bool HasRecycleSourceShare => !string.IsNullOrEmpty(RecycleSourceShare);

    /// <summary>回收站来源共享短标签（区分不同共享中同名的已删目录/文件）。</summary>
    public string RecycleSourceBadge => HasRecycleSourceShare
        ? LocalizationService.Current.Format("FilesRecycleSourceShareFormat", RecycleSourceShare)
        : string.Empty;

    /// <summary>权限列简短摘要（例如 0755 · ACL）。</summary>
    public string PermissionCompactLabel
    {
        get
        {
            if (Item.Permission is not { } perm)
            {
                return "—";
            }

            var octal = perm.PosixMode > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:D4}", perm.PosixMode)
                : string.Empty;
            if (perm.IsAclMode)
            {
                var aclLabel = LocalizationService.Current.GetString("FilesInspectorAclBadge");
                return string.IsNullOrEmpty(octal) ? aclLabel : $"{octal} · {aclLabel}";
            }

            return string.IsNullOrEmpty(octal) ? "—" : octal;
        }
    }
    public StreamGeometry IconGeometry { get; }
    public IBrush IconBrush => FileThemeBrushHelper.Resolve(_iconBrushKey);
    public bool HasThumbnail => _thumbnail is not null;
    public bool ShowFallbackIcon => _thumbnail is null;

    public double GridTileWidth
    {
        get => _gridTileWidth;
        set
        {
            if (Math.Abs(_gridTileWidth - value) < 0.5)
            {
                return;
            }

            _gridTileWidth = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GridTileWidth)));
        }
    }

    public double GridIconBoxSize
    {
        get => _gridIconBoxSize;
        set
        {
            if (Math.Abs(_gridIconBoxSize - value) < 0.5)
            {
                return;
            }

            _gridIconBoxSize = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GridIconBoxSize)));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value))
            {
                return;
            }

            _thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasThumbnail)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowFallbackIcon)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FilePresentationItem(FileItem item, FileGridSizeMode sizeMode = FileGridSizeMode.Medium)
    {
        Item = item;
        RecycleSourceShare = ExtractRecycleSourceShare(item.Path);
        (IconGeometry, _iconBrushKey) = ResolveIconAndBrushKey(item);
        ApplyGridSize(sizeMode);
    }

    public void ApplyGridSize(FileGridSizeMode sizeMode)
    {
        (GridTileWidth, GridIconBoxSize) = sizeMode switch
        {
            FileGridSizeMode.Small => (104.0, 48.0),
            FileGridSizeMode.Large => (156.0, 84.0),
            _ => (128.0, 64.0),
        };
    }

    public void NotifyThemeOrLanguageChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(KindLabel)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeUsageSummary)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeFreeSummary)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeInlineSummary)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MountPointBadge)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RecycleSourceBadge)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PermissionCompactLabel)));
    }

    /// <summary>从 /&lt;share&gt;/#recycle/... 路径中提取来源共享名称。</summary>
    public static string ExtractRecycleSourceShare(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < segments.Length; i++)
        {
            if (string.Equals(segments[i], "#recycle", StringComparison.OrdinalIgnoreCase))
            {
                return segments[0];
            }
        }

        return string.Empty;
    }

    public static string ResolveMountPointBadge(string? mountPointType)
    {
        if (string.IsNullOrWhiteSpace(mountPointType))
        {
            return string.Empty;
        }

        var l10n = LocalizationService.Current;
        return mountPointType.Trim().ToLowerInvariant() switch
        {
            "cifs" or "smb" => l10n.GetString("FilesMountBadgeSmb"),
            "nfs" => l10n.GetString("FilesMountBadgeNfs"),
            "iso" => l10n.GetString("FilesMountBadgeIso"),
            var other => other.ToUpperInvariant(),
        };
    }

    public static (StreamGeometry Geometry, string BrushKey) ResolveIconAndBrushKey(FileItem item)
    {
        if (item.IsDirectory)
        {
            return (MacIcons.Parse(MacIcons.Folder), "LanStashFolderIconBrush");
        }

        return FilePreviewClassifier.Classify(item) switch
        {
            FilePreviewKind.Pdf => (MacIcons.Parse(MacIcons.Pdf), "LanStashDangerBrush"),
            FilePreviewKind.Image => (MacIcons.Parse(MacIcons.Photo), "LanStashAccentTextBrush"),
            FilePreviewKind.Video => (MacIcons.Parse(MacIcons.Video), "LanStashAccentBrush"),
            FilePreviewKind.Audio => (MacIcons.Parse(MacIcons.Audio), "LanStashSuccessBrush"),
            FilePreviewKind.Archive => (MacIcons.Parse(MacIcons.Archive), "LanStashWarningBrush"),
            FilePreviewKind.OfficeReadOnly => (MacIcons.Parse(MacIcons.FileDoc), "LanStashAccentTextBrush"),
            FilePreviewKind.TextCode => (MacIcons.Parse(MacIcons.Code), "LanStashSecondaryTextBrush"),
            _ => (MacIcons.Parse(MacIcons.File), "LanStashSecondaryTextBrush"),
        };
    }

    public static string ResolveKindLabel(FileItem item)
    {
        var l10n = LocalizationService.Current;
        if (item.IsDirectory)
        {
            return l10n.GetString("FilesKindFolder");
        }

        return FilePreviewClassifier.Classify(item) switch
        {
            FilePreviewKind.Image => l10n.GetString("FilesKindImage"),
            FilePreviewKind.Video => l10n.GetString("FilesKindVideo"),
            FilePreviewKind.Audio => l10n.GetString("FilesKindAudio"),
            FilePreviewKind.Pdf => l10n.GetString("FilesKindPdf"),
            FilePreviewKind.OfficeReadOnly => l10n.GetString("FilesKindDocument"),
            FilePreviewKind.TextCode => l10n.GetString("FilesKindText"),
            FilePreviewKind.Archive => l10n.GetString("FilesKindArchive"),
            _ => string.IsNullOrWhiteSpace(item.Extension)
                ? l10n.GetString("FilesKindFile")
                : item.Extension.TrimStart('.').ToUpperInvariant(),
        };
    }
}

/// <summary>
/// 文件分组网格展示块（按类型、日期或大小分组时使用）。
/// </summary>
public sealed class FileGroupSection(string header, ObservableCollection<FilePresentationItem> items)
{
    public string Header { get; } = header;
    public ObservableCollection<FilePresentationItem> Items { get; } = items;
}

/// <summary>
/// 可点击面包屑路径分段模型。
/// </summary>
public sealed record BreadcrumbSegment(string DisplayName, string FullPath, bool IsRoot, bool IsLast)
{
    public bool ShowSeparator => !IsLast;
}

/// <summary>
/// 分享链接管理专用行展示模型（与文件浏览模型严格分离，避免误把链接 URL 当 NAS 路径打开）。
/// </summary>
public sealed class FileShareLinkPresentation
{
    public FileShareLinkItem Link { get; }
    public string Id => Link.Id;
    public string Name => string.IsNullOrWhiteSpace(Link.Name) ? Link.Path : Link.Name;
    public string Path => Link.Path;
    public string Url => Link.Url;
    public bool HasUrl => !string.IsNullOrWhiteSpace(Link.Url);
    public bool HasPassword => Link.HasPassword;
    public bool IsFileRequest => Link.IsFileRequest || Link.EnableUpload;
    public string StatusSummary { get; }
    public string ExpiryLabel { get; }
    public StreamGeometry IconGeometry { get; }

    public FileShareLinkPresentation(FileShareLinkItem link)
    {
        Link = link;
        IconGeometry = MacIcons.Parse(IsFileRequest ? MacIcons.Upload : (link.IsFolder ? MacIcons.Folder : MacIcons.Link));

        var l10n = LocalizationService.Current;
        var parts = new List<string>();
        if (link.HasPassword)
        {
            parts.Add(l10n.GetString("FilesShareBadgePassword"));
        }

        if (IsFileRequest)
        {
            parts.Add(l10n.GetString("FilesShareBadgeUpload"));
        }

        if (link.ExpireTimes > 0)
        {
            parts.Add(l10n.Format("FilesShareMaxViewsBadge", link.ExpireTimes));
        }

        StatusSummary = parts.Count == 0
            ? l10n.GetString("FilesShareBadgePublic")
            : string.Join(" · ", parts);

        ExpiryLabel = string.IsNullOrWhiteSpace(link.DateExpired) || link.DateExpired == "0"
            ? l10n.GetString("FilesShareNoExpiry")
            : l10n.Format("FilesShareExpiresOn", link.DateExpired);
    }
}

/// <summary>
/// 远程位置（SMB/CIFS、NFS、ISO、VFS 云盘与远程协议）专用展示模型。
/// </summary>
public sealed class RemoteLocationPresentation
{
    public string Category { get; }
    public string DisplayName { get; }
    public string SourceSummary { get; }
    public string MountPoint { get; }
    public string ProtocolBadge { get; }
    public string StatusBadge { get; }
    public bool IsVfs { get; }
    public bool IsIso { get; }
    public bool IsConnected { get; }
    public bool CanBrowse => !string.IsNullOrWhiteSpace(MountPoint) && MountPoint.StartsWith('/');
    public bool CanConnect => IsVfs && !IsConnected;
    public bool CanDisconnect => IsVfs && IsConnected;
    public bool CanUnmount => !IsVfs && !string.IsNullOrWhiteSpace(MountPoint);
    public bool CanDeleteProfile => IsVfs && !string.IsNullOrWhiteSpace(VfsProfileId);
    public string? VfsProfileId { get; }
    public StreamGeometry IconGeometry { get; }

    public RemoteLocationPresentation(RemoteMountEntry mount)
    {
        IsVfs = false;
        IsIso = mount.IsIso;
        IsConnected = true;
        Category = mount.IsIso
            ? "iso"
            : mount.ProtocolType.Contains("nfs", StringComparison.OrdinalIgnoreCase) ? "nfs" : "cifs";
        MountPoint = mount.MountPoint;
        DisplayName = System.IO.Path.GetFileName(mount.MountPoint.TrimEnd('/'));
        if (string.IsNullOrWhiteSpace(DisplayName))
        {
            DisplayName = mount.MountPoint;
        }

        SourceSummary = string.IsNullOrWhiteSpace(mount.SourcePath) ? mount.MountPoint : mount.SourcePath;
        ProtocolBadge = mount.IsIso ? "ISO" : mount.ProtocolType.ToUpperInvariant();
        StatusBadge = LocalizationService.Current.GetString("FilesRemoteStatusMounted");
        IconGeometry = MacIcons.Parse(mount.IsIso ? MacIcons.HardDrive : MacIcons.Globe);
    }

    public RemoteLocationPresentation(VfsProfileItem vfs)
    {
        IsVfs = true;
        IsIso = false;
        Category = "vfs";
        VfsProfileId = vfs.Id;
        IsConnected = vfs.ConnectStatus > 0;
        MountPoint = vfs.Uri.StartsWith('/') ? vfs.Uri : string.Empty;
        DisplayName = string.IsNullOrWhiteSpace(vfs.Alias) ? vfs.Hostname : vfs.Alias;
        SourceSummary = string.IsNullOrWhiteSpace(vfs.Hostname)
            ? vfs.Uri
            : $"{vfs.ProtocolName} · {vfs.Hostname}:{vfs.Port}";
        ProtocolBadge = string.IsNullOrWhiteSpace(vfs.ProtocolName) ? vfs.Protocol.ToUpperInvariant() : vfs.ProtocolName;
        StatusBadge = LocalizationService.Current.GetString(
            IsConnected ? "FilesRemoteStatusConnected" : "FilesRemoteStatusDisconnected");
        IconGeometry = MacIcons.Parse(MacIcons.Layers);
    }
}

/// <summary>
/// 最近一次拖拽移动的撤销记录（供 Ctrl+Z 与底部撤销 Toast 使用）。
/// </summary>
public sealed record DragMoveUndoRecord(
    IReadOnlyList<string> MovedItemNames,
    string OriginalFolderPath,
    string DestinationFolderPath);
