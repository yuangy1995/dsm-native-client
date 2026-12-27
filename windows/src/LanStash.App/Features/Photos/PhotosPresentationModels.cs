using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;

namespace LanStash.App.Features.Photos;

/// <summary>
/// 照片网格单项模型：纯数据驱动选中态、媒体区分徽章与缩略图更新，样式配色完全交给 XAML DynamicResource，不冻结任何主题画刷。
/// </summary>
public sealed class PhotoTileItem : INotifyPropertyChanged
{
    private static readonly StreamGeometry PhotoPlaceholderGeometry = MacIcons.Parse(MacIcons.Photo);
    private static readonly StreamGeometry VideoPlaceholderGeometry = MacIcons.Parse(MacIcons.Video);

    private Bitmap? _thumbnail;
    private double _tileSize;
    private bool _isSelected;
    private PhotoItem _item;

    public PhotoItem Item
    {
        get => _item;
        set
        {
            _item = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Item)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsVideo)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLivePhoto)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DurationText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VideoBadgeText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VideoSpecBadgeText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasVideoSpecBadge)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PhotoFormatBadgeText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPhotoFormatBadge)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PlaceholderIconGeometry)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasRating)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RatingText)));
        }
    }

    public string DurationText => DisplayFormatters.FormatDuration(_item.VideoDurationSeconds);
    public bool IsVideo => _item.IsVideo;
    public bool IsLivePhoto => _item.IsLivePhoto;
    public bool ShowPlaceholder => _thumbnail is null;
    public StreamGeometry PlaceholderIconGeometry => _item.IsVideo ? VideoPlaceholderGeometry : PhotoPlaceholderGeometry;
    public bool HasRating => _item.Rating > 0;
    public string RatingText => _item.Rating > 0 ? new string('★', Math.Clamp(_item.Rating, 1, 5)) : string.Empty;

    /// <summary>
    /// 视频右下角胶囊文案：优先展示精准时长，时长未知时仍展示本地化“视频 / Video”以保证与照片一眼区分。
    /// </summary>
    public string VideoBadgeText
    {
        get
        {
            if (!_item.IsVideo)
            {
                return string.Empty;
            }

            var duration = DurationText;
            return !string.IsNullOrEmpty(duration)
                ? duration
                : LocalizationService.Current.GetString("PhotosVideoBadgeFallback");
        }
    }

    /// <summary>
    /// 视频左上角规格徽章（如 4K · HEVC · 60fps），仅在元数据满足条件时显示。
    /// </summary>
    public string VideoSpecBadgeText
    {
        get
        {
            if (!_item.IsVideo)
            {
                return string.Empty;
            }

            var l10n = LocalizationService.Current;
            var parts = new List<string>(3);
            if (_item.Is4K)
            {
                parts.Add(l10n.GetString("PhotosVideo4kBadge"));
            }

            if (_item.IsHevc)
            {
                parts.Add(l10n.GetString("PhotosVideoHevcBadge"));
            }

            if (_item.IsHighFrameRate && _item.VideoFrameRate is { } fps)
            {
                parts.Add(l10n.Format("PhotosVideoFpsBadge", (int)Math.Round(fps)));
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : string.Empty;
        }
    }

    public bool HasVideoSpecBadge => !string.IsNullOrEmpty(VideoSpecBadgeText);

    /// <summary>
    /// 非视频照片的左上角格式徽章（仅特殊格式显示：LIVE / RAW / HEIC / GIF / JFIF）。
    /// </summary>
    public string PhotoFormatBadgeText
    {
        get
        {
            var key = _item.SpecialPhotoFormatKey;
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            var l10n = LocalizationService.Current;
            return key switch
            {
                "LIVE" => l10n.GetString("PhotosLiveBadgeText.Text"),
                "RAW" => l10n.GetString("PhotosFormatRawBadge"),
                "HEIC" => l10n.GetString("PhotosFormatHeicBadge"),
                "GIF" => l10n.GetString("PhotosFormatGifBadge"),
                "JFIF" => l10n.GetString("PhotosFormatJfifBadge"),
                _ => string.Empty,
            };
        }
    }

    public bool HasPhotoFormatBadge => !string.IsNullOrEmpty(PhotoFormatBadgeText);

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

    public double TileSize
    {
        get => _tileSize;
        set
        {
            if (Math.Abs(_tileSize - value) < 0.5)
            {
                return;
            }

            _tileSize = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TileSize)));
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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowPlaceholder)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public PhotoTileItem(PhotoItem item, double tileSize)
    {
        _item = item;
        _tileSize = tileSize;
    }

    public void RefreshLocalizedProperties()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VideoBadgeText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VideoSpecBadgeText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasVideoSpecBadge)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PhotoFormatBadgeText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPhotoFormatBadge)));
    }
}

/// <summary>
/// 按拍摄日期或月份分组的时间线区块（含照片/视频构成统计、地点摘要与分组全选操作）。
/// </summary>
public sealed class PhotoDateGroup : INotifyPropertyChanged
{
    public string MonthKey { get; }
    public string DateHeader { get; }
    public string MediaBreakdownText { get; }
    public bool HasMediaBreakdown => !string.IsNullOrWhiteSpace(MediaBreakdownText);
    public string LocationSummary { get; }
    public bool HasLocationSummary => !string.IsNullOrWhiteSpace(LocationSummary);
    public ObservableCollection<PhotoTileItem> Tiles { get; }

    public bool AllSelected => Tiles.Count > 0 && Tiles.All(static t => t.IsSelected);

    public string SelectGroupLabel => LocalizationService.Current.GetString(
        AllSelected ? "PhotosUnselectGroupButton" : "PhotosSelectGroupButton");

    public event PropertyChangedEventHandler? PropertyChanged;

    public PhotoDateGroup(
        string monthKey,
        string dateHeader,
        ObservableCollection<PhotoTileItem> tiles,
        string mediaBreakdownText = "",
        string locationSummary = "")
    {
        MonthKey = monthKey;
        DateHeader = dateHeader;
        Tiles = tiles;
        MediaBreakdownText = mediaBreakdownText;
        LocationSummary = locationSummary;
    }

    public void RefreshSelectionState()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AllSelected)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectGroupLabel)));
    }
}

/// <summary>
/// 时间线顶部月份快捷跳转胶囊。
/// </summary>
public sealed class PhotoMonthChip(string monthKey, string label, int count) : INotifyPropertyChanged
{
    private bool _isActive;

    public string MonthKey { get; } = monthKey;
    public string DisplayText => $"{label} ({count})";

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// 文件夹面包屑分段。
/// </summary>
public sealed record PhotoFolderBreadcrumb(long FolderId, string DisplayName, bool IsLast)
{
    public bool ShowSeparator => !IsLast;
}

/// <summary>
/// 照片集合卡片类别（文件夹、智能分类、用户相册、人物、地点、主题、标签、共享条目、照片收集请求）。
/// </summary>
public enum PhotoCollectionCardKind
{
    Folder,
    SmartCategory,
    Album,
    Person,
    Place,
    Concept,
    Tag,
    SharedItem,
    PhotoRequest,
}

/// <summary>
/// 通用可交互照片集合卡片模型（支持圆形人物头像、封面直读、条件/冻结/共享徽章与收集请求）。
/// </summary>
public sealed class PhotoCollectionCard : INotifyPropertyChanged
{
    private Bitmap? _coverThumbnail;

    public PhotoCollectionCardKind Kind { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string CountBadge { get; init; } = string.Empty;
    public string SecondaryBadge { get; init; } = string.Empty;
    public bool HasCountBadge => !string.IsNullOrWhiteSpace(CountBadge);
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    public bool HasSecondaryBadge => !string.IsNullOrWhiteSpace(SecondaryBadge);
    public StreamGeometry IconGeometry { get; init; } = MacIcons.Parse(MacIcons.Photo);
    public bool HasCover => _coverThumbnail is not null;
    public bool ShowIcon => _coverThumbnail is null;
    public bool IsPersonAvatar => Kind == PhotoCollectionCardKind.Person;
    public bool IsRectCover => Kind != PhotoCollectionCardKind.Person;
    public bool IsSharedBadge { get; init; }
    public bool CanCopyShareLink { get; init; }
    public bool CanDeleteShareLink { get; init; }
    public bool CanOpen { get; init; } = true;

    public string? SmartCategoryKey { get; init; }
    public PhotoFolder? Folder { get; init; }
    public PhotoAlbum? Album { get; init; }
    public PhotoPerson? Person { get; init; }
    public PhotoPlace? Place { get; init; }
    public PhotoConcept? Concept { get; init; }
    public PhotoTag? Tag { get; init; }
    public PhotoSharedItem? SharedItem { get; init; }
    public PhotoRequestItem? PhotoRequest { get; init; }

    public Bitmap? CoverThumbnail
    {
        get => _coverThumbnail;
        set
        {
            if (ReferenceEquals(_coverThumbnail, value))
            {
                return;
            }

            _coverThumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CoverThumbnail)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasCover)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowIcon)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static PhotoCollectionCard FromFolder(PhotoFolder folder) =>
        new()
        {
            Kind = PhotoCollectionCardKind.Folder,
            Title = folder.Name,
            Subtitle = folder.IsShared ? LocalizationService.Current.GetString("PhotosSharedBadge") : string.Empty,
            IsSharedBadge = folder.IsShared,
            IconGeometry = MacIcons.Parse(MacIcons.Folder),
            Folder = folder,
        };

    public static PhotoCollectionCard FromSmartCategory(string key, string title, string iconData, string? countBadge = null) =>
        new()
        {
            Kind = PhotoCollectionCardKind.SmartCategory,
            SmartCategoryKey = key,
            Title = title,
            CountBadge = countBadge ?? string.Empty,
            IconGeometry = MacIcons.Parse(iconData),
        };

    public static PhotoCollectionCard FromAlbum(PhotoAlbum album)
    {
        var l10n = LocalizationService.Current;
        var secondary = string.Equals(album.AlbumType, "condition", StringComparison.OrdinalIgnoreCase)
            ? l10n.GetString("PhotosAlbumConditionalBadge")
            : album.IsFrozen
                ? l10n.GetString("PhotosAlbumFrozenBadge")
                : string.Empty;

        return new PhotoCollectionCard
        {
            Kind = PhotoCollectionCardKind.Album,
            Title = album.Name,
            CountBadge = l10n.Format("FilesItemCount", album.ItemCount),
            Subtitle = album.IsShared ? l10n.GetString("PhotosSharedBadge") : string.Empty,
            SecondaryBadge = secondary,
            IsSharedBadge = album.IsShared,
            IconGeometry = MacIcons.Parse(MacIcons.Layers),
            Album = album,
        };
    }

    public static PhotoCollectionCard FromPerson(PhotoPerson person) =>
        new()
        {
            Kind = PhotoCollectionCardKind.Person,
            Title = string.IsNullOrWhiteSpace(person.Name)
                ? LocalizationService.Current.Format("PhotosUnnamedPerson", person.Id)
                : person.Name,
            CountBadge = LocalizationService.Current.Format("FilesItemCount", person.ItemCount),
            IconGeometry = MacIcons.Parse(MacIcons.Users),
            Person = person,
        };

    public static PhotoCollectionCard FromPlace(PhotoPlace place)
    {
        var regionParts = new[] { place.Country, place.FirstLevel }
            .OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, place.Name, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new PhotoCollectionCard
        {
            Kind = PhotoCollectionCardKind.Place,
            Title = place.Name,
            Subtitle = regionParts.Length > 0 ? string.Join(" · ", regionParts) : string.Empty,
            CountBadge = LocalizationService.Current.Format("FilesItemCount", place.ItemCount),
            IconGeometry = MacIcons.Parse(MacIcons.Globe),
            Place = place,
        };
    }

    public static PhotoCollectionCard FromConcept(PhotoConcept concept) =>
        new()
        {
            Kind = PhotoCollectionCardKind.Concept,
            Title = concept.Name,
            CountBadge = LocalizationService.Current.Format("FilesItemCount", concept.ItemCount),
            IconGeometry = MacIcons.Parse(MacIcons.Search),
            Concept = concept,
        };

    public static PhotoCollectionCard FromTag(PhotoTag tag) =>
        new()
        {
            Kind = PhotoCollectionCardKind.Tag,
            Title = tag.Name,
            CountBadge = tag.ItemCount > 0 ? LocalizationService.Current.Format("FilesItemCount", tag.ItemCount) : string.Empty,
            IconGeometry = MacIcons.Parse(MacIcons.Pin),
            Tag = tag,
        };

    public static PhotoCollectionCard FromSharedItem(PhotoSharedItem item, bool isOwnedByMe) =>
        new()
        {
            Kind = PhotoCollectionCardKind.SharedItem,
            Title = item.Name,
            CountBadge = item.ItemCount > 0 ? LocalizationService.Current.Format("FilesItemCount", item.ItemCount) : string.Empty,
            Subtitle = !string.IsNullOrWhiteSpace(item.SharingLink)
                ? item.SharingLink
                : LocalizationService.Current.GetString("PhotosSharedBadge"),
            IsSharedBadge = true,
            CanOpen = item.AlbumId.HasValue,
            CanCopyShareLink = !string.IsNullOrWhiteSpace(item.SharingLink),
            CanDeleteShareLink = isOwnedByMe && item.AlbumId.HasValue,
            IconGeometry = MacIcons.Parse(MacIcons.Share),
            SharedItem = item,
        };

    public static PhotoCollectionCard FromPhotoRequest(PhotoRequestItem request)
    {
        var l10n = LocalizationService.Current;
        var limitText = request.FileSizeLimitBytes > 0
            ? l10n.Format("PhotosRequestMaxSize", DisplayFormatters.FormatBytes(request.FileSizeLimitBytes))
            : l10n.GetString("PhotosRequestNoLimit");
        var subtitle = !string.IsNullOrWhiteSpace(request.FolderHomePath)
            ? l10n.Format("PhotosRequestFolderPrefix", request.FolderHomePath)
            : (request.Description ?? string.Empty);

        return new PhotoCollectionCard
        {
            Kind = PhotoCollectionCardKind.PhotoRequest,
            Title = string.IsNullOrWhiteSpace(request.Subject) ? request.Passphrase : request.Subject,
            CountBadge = limitText,
            Subtitle = subtitle,
            SecondaryBadge = request.AlbumName ?? string.Empty,
            IsSharedBadge = !string.IsNullOrWhiteSpace(request.SharingLink),
            CanOpen = false,
            CanCopyShareLink = !string.IsNullOrWhiteSpace(request.SharingLink),
            CanDeleteShareLink = false,
            IconGeometry = MacIcons.Parse(MacIcons.Upload),
            PhotoRequest = request,
        };
    }
}

/// <summary>
/// 照片与视频缩略图智能加载器：
/// - 严格遵循服务端 sm/m/xl 就绪标记与偏好尺寸序列；
/// - 针对 HEVC 等视频偶发某一尺寸返回纯黑帧/损坏图的情况，自动检测纯黑像素并回退尝试其余可用尺寸。
/// </summary>
internal static class PhotoThumbnailLoader
{
    private const int VideoProbeWidth = 24;
    private const int SolidBlackChannelThreshold = 8;

    /// <summary>
    /// 统一经由仓储的 GetBestItemThumbnailBytesAsync 按偏好尺寸与就绪标记级联拉取并解码媒体项缩略图；
    /// 遇到损坏图片或视频纯黑帧时自动顺延尝试其余尺寸，并在任何退出路径安全释放未采用的位图。
    /// </summary>
    public static async Task<Bitmap?> LoadItemBitmapAsync(
        IPhotosRepository repository,
        NasProfile profile,
        AuthSession session,
        PhotoItem item,
        string preferredSize,
        int decodeWidth,
        long? albumId,
        bool allowSolidBlackFallback,
        CancellationToken ct)
    {
        Bitmap? bestBitmap = null;
        Bitmap? solidBlackFallback = null;

        try
        {
            var bytes = await repository.GetBestItemThumbnailBytesAsync(
                profile,
                session,
                item,
                preferredSize: preferredSize,
                albumId: albumId,
                isUnusableImage: rawBytes =>
                {
                    if (ct.IsCancellationRequested)
                    {
                        return true;
                    }

                    Bitmap decoded;
                    try
                    {
                        using var ms = new MemoryStream(rawBytes, writable: false);
                        decoded = decodeWidth > 0 ? Bitmap.DecodeToWidth(ms, decodeWidth) : new Bitmap(ms);
                    }
                    catch
                    {
                        return true;
                    }

                    if (item.IsVideo && IsEffectivelySolidBlack(rawBytes))
                    {
                        if (solidBlackFallback is null)
                        {
                            solidBlackFallback = decoded;
                        }
                        else
                        {
                            decoded.Dispose();
                        }

                        return true;
                    }

                    bestBitmap?.Dispose();
                    bestBitmap = decoded;
                    return false;
                },
                allowUnusableFallback: allowSolidBlackFallback,
                ct: ct).ConfigureAwait(false);

            if (ct.IsCancellationRequested)
            {
                return null;
            }

            if (bestBitmap is not null)
            {
                var result = bestBitmap;
                bestBitmap = null;
                return result;
            }

            if (allowSolidBlackFallback && bytes is { Length: > 0 } && solidBlackFallback is not null)
            {
                var fallback = solidBlackFallback;
                solidBlackFallback = null;
                return fallback;
            }

            return null;
        }
        finally
        {
            bestBitmap?.Dispose();
            solidBlackFallback?.Dispose();
        }
    }

    /// <summary>
    /// 使用 24px 极小缩略探针判断已解码视频缩略图是否为无内容的纯黑帧。
    /// </summary>
    private static bool IsEffectivelySolidBlack(byte[] imageBytes)
    {
        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            using var probe = WriteableBitmap.DecodeToWidth(ms, VideoProbeWidth);
            using var fb = probe.Lock();
            if (fb.Format != PixelFormats.Bgra8888 && fb.Format != PixelFormats.Rgba8888)
            {
                return false;
            }

            var width = fb.Size.Width;
            var height = fb.Size.Height;
            var rowBytes = fb.RowBytes;
            if (width <= 0 || height <= 0 || rowBytes < width * 4)
            {
                return false;
            }

            var totalBytes = rowBytes * height;
            if (totalBytes <= 0 || totalBytes > 64 * 1024)
            {
                return false;
            }

            var buffer = new byte[totalBytes];
            Marshal.Copy(fb.Address, buffer, 0, totalBytes);
            return PhotoItem.AreRgbaPixelsSolidBlack(buffer, width, height, rowBytes, SolidBlackChannelThreshold);
        }
        catch
        {
            return false;
        }
    }
}
