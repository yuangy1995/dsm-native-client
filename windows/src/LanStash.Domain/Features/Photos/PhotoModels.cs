using System.Globalization;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Photos;

public enum PhotoSpace
{
    Personal,
    Shared,
}

/// <summary>
/// 照片实体缩略图类型（对应 Synology Photos REST 缩略图接口的 type 参数规范）。
/// </summary>
public enum PhotoEntityThumbnailKind
{
    Unit,
    Person,
    Face,
    Folder,
    Album,
}

/// <summary>
/// 照片身份三元组：(ProfileId, Space, UnitId)，禁止跨空间仅用整数 ID 碰撞。
/// </summary>
public readonly record struct PhotoIdentity(Guid ProfileId, PhotoSpace Space, long UnitId);

/// <summary>
/// Synology Photos 标签条目。
/// </summary>
public sealed record PhotoTag(long Id, PhotoSpace Space, string Name, int ItemCount = 0);

/// <summary>
/// Synology Photos 媒体项（严格遵循 docs/api/reference/photos.md：time=Unix秒，indexed_time=Unix毫秒，duration=毫秒换算为秒）。
/// </summary>
public sealed record PhotoItem(
    long Id,
    PhotoSpace Space,
    string Filename,
    long FileSize,
    long TimeUnixSeconds,
    long IndexedTimeUnixMilliseconds,
    int OwnerUserId,
    long FolderId,
    string MediaType,
    string? Description = null,
    int Orientation = 1,
    int Width = 0,
    int Height = 0,
    string? ThumbnailCacheKey = null,
    double? VideoDurationSeconds = null,
    string? Camera = null,
    string? Lens = null,
    string? Aperture = null,
    string? ExposureTime = null,
    string? Iso = null,
    string? FocalLength = null,
    int Rating = 0,
    IReadOnlyList<PhotoTag>? Tags = null,
    double? Latitude = null,
    double? Longitude = null,
    string? Country = null,
    string? City = null,
    long ThumbnailUnitId = 0,
    bool ThumbnailSmReady = false,
    bool ThumbnailMReady = false,
    bool ThumbnailXlReady = false,
    int OrientationOriginal = 1,
    string? VideoCodec = null,
    double? VideoFrameRate = null,
    long? VideoBitrate = null,
    IReadOnlyList<string>? VideoConvertQualities = null,
    int? ProviderUserId = null,
    string? FullAddress = null,
    string? FolderPath = null)
{
    private static readonly HashSet<string> SupportedPhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".jpe", ".png", ".gif", ".heic", ".heif", ".hif",
        ".webp", ".bmp", ".tif", ".tiff", ".raw", ".dng", ".arw", ".cr2", ".cr3", ".nef", ".orf", ".raf",
    };

    private static readonly HashSet<string> RawPhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".arw", ".cr2", ".cr3", ".nef", ".orf", ".raf", ".raw",
    };

    private static readonly HashSet<string> SupportedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".avi", ".mkv", ".webm", ".mpeg", ".mpg", ".3gp", ".mts", ".m2ts", ".flv", ".wmv",
    };

    /// <summary>
    /// 严格按 docs/api/reference/photos.md：time 为 Unix 秒，indexed_time 为 Unix 毫秒。
    /// </summary>
    public DateTimeOffset TakenAt => DateTimeOffset.FromUnixTimeSeconds(TimeUnixSeconds).ToLocalTime();
    public DateTimeOffset IndexedAt => DateTimeOffset.FromUnixTimeMilliseconds(IndexedTimeUnixMilliseconds).ToLocalTime();
    public bool IsVideo => string.Equals(MediaType, "video", StringComparison.OrdinalIgnoreCase);
    public bool IsLivePhoto => string.Equals(MediaType, "live", StringComparison.OrdinalIgnoreCase);
    public bool IsImage => !IsVideo;

    /// <summary>
    /// 有效缩略图单元编号（优先使用 additional.thumbnail.unit_id，缺失时回退至条目 id）。
    /// </summary>
    public long EffectiveThumbnailUnitId => ThumbnailUnitId > 0 ? ThumbnailUnitId : Id;

    /// <summary>
    /// 按 Synology Photos 服务端返回的缩略图就绪标记（sm / m / xl）计算优先请求的尺寸顺序：
    /// 优先选用服务端明确标记为 ready 的尺寸，跳过 broken / waiting 尺寸；
    /// 若服务端未返回就绪标记或全部未就绪，则按偏好顺序尝试全部标准尺寸。
    /// </summary>
    public IReadOnlyList<string> GetPreferredThumbnailSizes(string preferredSize = "m")
    {
        string[] baseOrder = preferredSize.ToLowerInvariant() switch
        {
            "xl" => ["xl", "m", "sm"],
            "sm" => ["sm", "m", "xl"],
            _ => ["m", "sm", "xl"],
        };

        var hasAnyReady = ThumbnailSmReady || ThumbnailMReady || ThumbnailXlReady;
        if (!hasAnyReady)
        {
            return baseOrder;
        }

        var ordered = new List<string>(3);
        foreach (var size in baseOrder)
        {
            if (IsThumbnailSizeReady(size))
            {
                ordered.Add(size);
            }
        }

        foreach (var size in baseOrder)
        {
            if (!IsThumbnailSizeReady(size))
            {
                ordered.Add(size);
            }
        }

        return ordered;
    }

    private bool IsThumbnailSizeReady(string size) =>
        size switch
        {
            "sm" => ThumbnailSmReady,
            "m" => ThumbnailMReady,
            "xl" => ThumbnailXlReady,
            _ => false,
        };

    /// <summary>
    /// 将原始 EXIF 方向整数（1..8）映射为可读本地化资源键，避免向用户直接展示数字。
    /// </summary>
    public static string GetOrientationLocalizationKey(int orientation) =>
        orientation switch
        {
            2 => "PhotosOrientationFlipHorizontal",
            3 => "PhotosOrientationRotate180",
            4 => "PhotosOrientationFlipVertical",
            5 => "PhotosOrientationMirrorRotate90Ccw",
            6 => "PhotosOrientationRotate90Cw",
            7 => "PhotosOrientationMirrorRotate90Cw",
            8 => "PhotosOrientationRotate90Ccw",
            _ => "PhotosOrientationNormal",
        };

    /// <summary>
    /// 检验 BGRA/RGBA 像素缓冲是否为无有效画面的纯黑帧，用于识别 HEVC 视频异常纯黑缩略图。
    /// 仅当至少 98.5% 像素的 RGB 三通道均不超过近黑阈值且全局最大通道值不超过 16（近零方差）时判定为纯黑，
    /// 防止真实暗光或夜景视频帧被误判。
    /// </summary>
    public static bool AreRgbaPixelsSolidBlack(
        ReadOnlySpan<byte> buffer,
        int width,
        int height,
        int rowBytes,
        int blackThreshold = 8,
        double minimumNearBlackRatio = 0.985,
        int maxAllowedChannel = 16)
    {
        if (width <= 0 || height <= 0 || rowBytes < width * 4 || buffer.Length < height * rowBytes)
        {
            return false;
        }

        var totalPixels = width * height;
        var nearBlackPixels = 0;
        var maxChannel = 0;

        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * rowBytes;
            for (var x = 0; x < width; x++)
            {
                var idx = rowOffset + (x * 4);
                var c0 = buffer[idx];
                var c1 = buffer[idx + 1];
                var c2 = buffer[idx + 2];

                var pixelMax = Math.Max(c0, Math.Max(c1, c2));
                if (pixelMax > maxChannel)
                {
                    maxChannel = pixelMax;
                    if (maxChannel > maxAllowedChannel)
                    {
                        return false;
                    }
                }

                if (pixelMax <= blackThreshold)
                {
                    nearBlackPixels++;
                }
            }
        }

        return (double)nearBlackPixels / totalPixels >= minimumNearBlackRatio;
    }

    /// <summary>
    /// 是否达到 4K 分辨率阈值（长边大于等于 3840）。
    /// </summary>
    public bool Is4K => Math.Max(Width, Height) >= 3840;

    /// <summary>
    /// 视频编码是否为 HEVC / H.265。
    /// </summary>
    public bool IsHevc =>
        string.Equals(VideoCodec, "hevc", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(VideoCodec, "h265", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 视频帧率是否达到高帧率（大于等于 50 fps）。
    /// </summary>
    public bool IsHighFrameRate => VideoFrameRate is >= 50.0;

    /// <summary>
    /// 像素数（百万像素），无有效分辨率时返回 null。
    /// </summary>
    public double? Megapixels => Width > 0 && Height > 0 ? Math.Round((double)Width * Height / 1_000_000.0, 1) : null;

    /// <summary>
    /// 判断是否为 RAW 原始格式照片。
    /// </summary>
    public bool IsRawFormat
    {
        get
        {
            var ext = Path.GetExtension(Filename);
            return !string.IsNullOrEmpty(ext) && RawPhotoExtensions.Contains(ext);
        }
    }

    /// <summary>
    /// 返回非视频照片的特殊格式分类键（LIVE / RAW / HEIC / GIF / JFIF），普通 JPEG 返回 null 以保持网格整洁。
    /// </summary>
    public string? SpecialPhotoFormatKey
    {
        get
        {
            if (IsVideo)
            {
                return null;
            }

            if (IsLivePhoto)
            {
                return "LIVE";
            }

            var ext = Path.GetExtension(Filename);
            if (string.IsNullOrEmpty(ext))
            {
                return null;
            }

            if (RawPhotoExtensions.Contains(ext))
            {
                return "RAW";
            }

            if (ext.Equals(".heic", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".heif", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".hif", StringComparison.OrdinalIgnoreCase))
            {
                return "HEIC";
            }

            if (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            {
                return "GIF";
            }

            if (ext.Equals(".jfif", StringComparison.OrdinalIgnoreCase))
            {
                return "JFIF";
            }

            return null;
        }
    }

    /// <summary>
    /// 是否允许通过 Browse.Item.set v2 持久化旋转至 NAS（按 photos-management.md 排除视频、360°、GIF 与 WebP）。
    /// </summary>
    public bool CanRotateOnNas
    {
        get
        {
            if (IsVideo ||
                string.Equals(MediaType, "video360", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(MediaType, "photo360", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var ext = Path.GetExtension(Filename);
            if (ext.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".webp", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// 计算逆时针旋转 90° 后的预期 EXIF 方向值（严格对齐 photos-management.md 1→8、2→5、3→6、4→7、5→4、6→1、7→2、8→3）。
    /// </summary>
    public static int ComputeCounterClockwiseOrientation(int currentOrientation) =>
        currentOrientation switch
        {
            1 => 8,
            2 => 5,
            3 => 6,
            4 => 7,
            5 => 4,
            6 => 1,
            7 => 2,
            8 => 3,
            _ => 8,
        };

    /// <summary>
    /// 判断本地文件名是否为 Synology Photos 支持上传的图片或视频格式（含 .jfif）。
    /// </summary>
    public static bool IsSupportedPhotoExtension(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var ext = Path.GetExtension(fileName);
        return SupportedPhotoExtensions.Contains(ext);
    }

    /// <summary>
    /// 判断本地文件名是否为 Synology Photos 支持上传的任意媒体格式（图片含 .jfif 与视频）。
    /// </summary>
    public static bool IsSupportedMediaExtension(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var ext = Path.GetExtension(fileName);
        return SupportedPhotoExtensions.Contains(ext) || SupportedVideoExtensions.Contains(ext);
    }
}

public sealed record PhotoFolder(
    long Id,
    PhotoSpace Space,
    string Name,
    long ParentId,
    int OwnerUserId,
    bool IsShared,
    long? CoverUnitId = null,
    string? CoverCacheKey = null,
    long? CoverFolderSeq = null,
    string? Path = null);

public sealed record PhotoAlbum(
    long Id,
    string Name,
    int ItemCount,
    bool IsShared,
    string? Passphrase,
    int OwnerUserId,
    string AlbumType,
    bool IsFrozen,
    long? CoverUnitId = null,
    string? CoverCacheKey = null);

public sealed record PhotoPerson(
    long Id,
    PhotoSpace Space,
    string Name,
    int ItemCount,
    bool IsVisible,
    long? ThumbnailUnitId = null,
    string? ThumbnailCacheKey = null);

public sealed record PhotoConcept(
    long Id,
    PhotoSpace Space,
    string Name,
    int ItemCount,
    long? ThumbnailUnitId = null,
    string? ThumbnailCacheKey = null);

/// <summary>
/// 地点/地理分类条目（来自 Browse.Geocoding.list v1）。
/// </summary>
public sealed record PhotoPlace(
    long Id,
    PhotoSpace Space,
    string Name,
    string? Country,
    string? FirstLevel,
    string? SecondLevel,
    int ItemCount,
    long? ThumbnailUnitId = null,
    string? ThumbnailCacheKey = null);

/// <summary>
/// 照片中识别出的人物与人脸条目（来自 Browse.Item.list_face v6）。
/// </summary>
public sealed record PhotoFace(
    long FaceId,
    long PersonId,
    string Name,
    string? ThumbnailCacheKey = null,
    long? ThumbnailUnitId = null);

/// <summary>
/// 时间线按日/月分组桶（来自 Browse.Timeline.get v5 / get_with_filter v3）。
/// </summary>
public sealed record PhotoTimelineBucket(int Year, int Month, int Day, int ItemCount)
{
    public string MonthKey => string.Format(CultureInfo.InvariantCulture, "{0:D4}-{1:D2}", Year, Month);
    public string DayKey => string.Format(CultureInfo.InvariantCulture, "{0:D4}-{1:D2}-{2:D2}", Year, Month, Math.Max(1, Day));
}

/// <summary>
/// 整库时间线汇总与分组索引，用于驱动顶部媒体类型计数与跨月跳转。
/// </summary>
public sealed record PhotoTimelineSummary(
    PhotoSpace Space,
    string GroupUnit,
    int TotalItemCount,
    IReadOnlyList<PhotoTimelineBucket> Buckets)
{
    /// <summary>
    /// 将全部分桶按月聚合，且保留整库完整总数（严禁在截断前 N 个月后再求和导致“全部月份”计数偏小）。
    /// </summary>
    public (int AllMonthsTotal, IReadOnlyList<(string MonthKey, int Count)> Months) AggregateByMonth()
    {
        var months = Buckets
            .Where(static b => b.Year > 0 && b.Month is >= 1 and <= 12 && b.ItemCount > 0)
            .GroupBy(static b => b.MonthKey)
            .Select(static g => (MonthKey: g.Key, Count: g.Sum(static x => x.ItemCount)))
            .OrderByDescending(static x => x.MonthKey, StringComparer.Ordinal)
            .ToArray();

        // 若库中存在无拍摄日期（year=0）的项目，TotalItemCount 仍计入它们，保证与顶部媒体总数完全一致。
        var allMonthsTotal = Math.Max(TotalItemCount, months.Sum(static m => m.Count));
        return (allMonthsTotal, months);
    }

    /// <summary>
    /// 将当前已加载条目实际观测到的本地月份计入按月聚合结果：
    /// 当部分月份（如实况照片在服务端照片桶已被计入导致差值为 0 的当月）实际分页存在可见条目时，
    /// 对每个观测月份取汇总数与已加载数的较大值，避免月份快捷跳转栏漏掉当月。
    /// </summary>
    public (int AllMonthsTotal, IReadOnlyList<(string MonthKey, int Count)> Months) AggregateByMonthWithObserved(
        IReadOnlyDictionary<string, int>? observedMonthCounts)
    {
        var (baseTotal, baseMonths) = AggregateByMonth();
        if (observedMonthCounts is null || observedMonthCounts.Count == 0)
        {
            return (baseTotal, baseMonths);
        }

        var merged = new Dictionary<string, int>(baseMonths.Count + observedMonthCounts.Count, StringComparer.Ordinal);
        foreach (var (monthKey, count) in baseMonths)
        {
            merged[monthKey] = count;
        }

        foreach (var (monthKey, observedCount) in observedMonthCounts)
        {
            if (string.IsNullOrWhiteSpace(monthKey) || observedCount <= 0)
            {
                continue;
            }

            merged[monthKey] = merged.TryGetValue(monthKey, out var existing)
                ? Math.Max(existing, observedCount)
                : observedCount;
        }

        var orderedMonths = merged
            .Select(static kv => (MonthKey: kv.Key, Count: kv.Value))
            .OrderByDescending(static x => x.MonthKey, StringComparer.Ordinal)
            .ToArray();

        var allMonthsTotal = Math.Max(baseTotal, orderedMonths.Sum(static m => m.Count));
        return (allMonthsTotal, orderedMonths);
    }

    /// <summary>
    /// 统一计算顶部媒体胶囊计数与月份跳转栏“全部月份”计数（合并实际已观测月份），
    /// 保证顶部实况照片计数与月份条“全部月份”始终来源于同一数值、绝不出现不一致。
    /// </summary>
    public static (int UnifiedTotal, IReadOnlyList<(string MonthKey, int Count)> Months) ResolveUnifiedMonthSummary(
        PhotoTimelineSummary? summary,
        IReadOnlyDictionary<string, int>? observedMonthCounts)
    {
        var baseSummary = summary ?? new PhotoTimelineSummary(PhotoSpace.Personal, "month", 0, []);
        return baseSummary.AggregateByMonthWithObserved(observedMonthCounts);
    }

    /// <summary>
    /// 依据全部媒体、静态照片（item_type=[0]）与视频（item_type=[1]）三条整库时间线汇总，
    /// 推导剩余媒体类型（主要为实况照片）的精准总数与按月分布，使 All == Photos + Videos + Live。
    /// </summary>
    public static PhotoTimelineSummary ComputeResidualSummary(
        PhotoTimelineSummary allSummary,
        PhotoTimelineSummary photoSummary,
        PhotoTimelineSummary videoSummary)
    {
        ArgumentNullException.ThrowIfNull(allSummary);
        ArgumentNullException.ThrowIfNull(photoSummary);
        ArgumentNullException.ThrowIfNull(videoSummary);

        var photoByMonth = photoSummary.Buckets
            .Where(static b => b.Year > 0 && b.Month is >= 1 and <= 12 && b.ItemCount > 0)
            .GroupBy(static b => (b.Year, b.Month))
            .ToDictionary(static g => g.Key, static g => g.Sum(static x => x.ItemCount));

        var videoByMonth = videoSummary.Buckets
            .Where(static b => b.Year > 0 && b.Month is >= 1 and <= 12 && b.ItemCount > 0)
            .GroupBy(static b => (b.Year, b.Month))
            .ToDictionary(static g => g.Key, static g => g.Sum(static x => x.ItemCount));

        var residualBuckets = new List<PhotoTimelineBucket>();
        foreach (var group in allSummary.Buckets
                     .Where(static b => b.Year > 0 && b.Month is >= 1 and <= 12 && b.ItemCount > 0)
                     .GroupBy(static b => (b.Year, b.Month))
                     .OrderByDescending(static g => g.Key.Year)
                     .ThenByDescending(static g => g.Key.Month))
        {
            var allCount = group.Sum(static x => x.ItemCount);
            photoByMonth.TryGetValue(group.Key, out var photoCount);
            videoByMonth.TryGetValue(group.Key, out var videoCount);
            var residual = Math.Max(0, allCount - photoCount - videoCount);
            if (residual > 0)
            {
                residualBuckets.Add(new PhotoTimelineBucket(group.Key.Year, group.Key.Month, 1, residual));
            }
        }

        // 同时兼顾无日期条目（year=0），保证总计数与按月聚合结果完全一致且下界为 0。
        var rawTotalDiff = Math.Max(0, allSummary.TotalItemCount - photoSummary.TotalItemCount - videoSummary.TotalItemCount);
        var bucketsSum = residualBuckets.Sum(static b => b.ItemCount);
        var residualTotal = Math.Max(rawTotalDiff, bucketsSum);
        return new PhotoTimelineSummary(allSummary.Space, allSummary.GroupUnit, residualTotal, residualBuckets);
    }
}

/// <summary>
/// 照片收集请求条目（来自 SYNO.Foto.PhotoRequest.list v1）。
/// </summary>
public sealed record PhotoRequestItem(
    string Passphrase,
    string Subject,
    string? Description,
    string Library,
    string? FolderHomePath,
    long? FolderId,
    long? AlbumId,
    string? AlbumName,
    long ExpirationUnixSeconds,
    long FileSizeLimitBytes,
    bool IsFolderValid,
    string? SharingLink);

/// <summary>
/// 动态筛选器候选值（来自 Search.Filter.list v3）。
/// </summary>
public sealed record PhotoFilterOption(int Id, string Name);

/// <summary>
/// 动态搜索与筛选器选项集合（来自 Search.Filter.list v3）。
/// </summary>
public sealed record PhotoSearchFilterOptions(
    IReadOnlyList<PhotoFilterOption> Cameras,
    IReadOnlyList<PhotoFilterOption> Lenses,
    IReadOnlyList<PhotoFilterOption> Apertures,
    IReadOnlyList<PhotoFilterOption> Isos,
    IReadOnlyList<PhotoFilterOption> Locations,
    IReadOnlyList<PhotoFilterOption> Tags,
    IReadOnlyList<int> ItemTypes)
{
    public static PhotoSearchFilterOptions Empty { get; } = new([], [], [], [], [], [], []);
}

/// <summary>
/// 实况照片对应的独立视频单元（来自 Browse.Unit.get v1 live_type == "video"）。
/// </summary>
public sealed record PhotoLiveVideoUnit(
    long ItemId,
    long UnitId,
    string LiveType,
    string? VideoCodec = null,
    double? DurationSeconds = null,
    IReadOnlyList<string>? VideoConvertQualities = null);

/// <summary>
/// 持久化旋转保存结果（含 Item.get v5 回读验证后的条目）。
/// </summary>
public sealed record PhotoRotateResult(
    PhotoItem? UpdatedItem,
    int? ExpectedOrientation,
    MutationResult Mutation);

public sealed record PhotoUserCapabilities(
    bool Enabled,
    int UserId,
    bool IsAdmin,
    bool SharedSpaceEnabled,
    string DisplayName);

/// <summary>
/// 照片空间可用性检测结果；仅当可用空间数大于 1 时前端才显示空间切换器。
/// </summary>
public sealed record PhotoSpaceAvailability(
    bool PersonalSpaceEnabled,
    bool SharedSpaceEnabled,
    bool SharedSpaceDisabledBy801,
    IReadOnlyList<PhotoSpace> AvailableSpaces)
{
    public bool ShouldShowSpaceSwitcher => AvailableSpaces.Count > 1;
}

/// <summary>
/// Synology Photos 多维度浏览与分页查询条件。
/// </summary>
public sealed record PhotoItemQuery(
    PhotoSpace Space = PhotoSpace.Personal,
    int Offset = 0,
    int Limit = 200,
    long? FolderId = null,
    long? AlbumId = null,
    long? PersonId = null,
    long? ConceptId = null,
    long? TagId = null,
    string? Type = null,
    int? Rating = null,
    long? StartTimeUnixSeconds = null,
    long? EndTimeUnixSeconds = null,
    string? SortBy = null,
    string? SortDirection = null,
    long? LocationId = null,
    int? CameraId = null,
    int? LensId = null,
    int? ApertureId = null,
    int? IsoId = null,
    bool RecentlyAdded = false,
    bool PreferSimpleList = false);

/// <summary>
/// 共享给我 / 我共享的相册或分享条目。
/// </summary>
public sealed record PhotoSharedItem(
    string Id,
    string Name,
    long? AlbumId,
    string? Passphrase,
    string? SharingLink,
    bool IsShared,
    int ItemCount = 0,
    string Scope = "shared_with_others",
    long? CoverUnitId = null,
    string? CoverCacheKey = null);

/// <summary>
/// 创建或更新相册分享链接结果。
/// </summary>
public sealed record PhotoShareLinkResult(
    long AlbumId,
    string? Passphrase,
    string? SharingLink,
    bool Enabled,
    MutationResult Mutation);

/// <summary>
/// Synology Photos 后台任务条目（来自 SYNO.Foto.BackgroundTask.Info list_user_task v1）。
/// </summary>
public sealed record PhotoBackgroundTask(
    long Id,
    string Operation,
    string Status,
    int Total,
    int Completion,
    int ErrorCount,
    int SkipCount,
    int OverwriteCount,
    long CreateTimeUnixSeconds,
    long? TargetFolderId = null,
    int? TargetOwnerUserId = null);

/// <summary>
/// 拆分式“上传并加入相册”结果：若第 2 步入册失败，明确保留 UploadedItemId，绝不重传原文件。
/// </summary>
public sealed record PhotoUploadToAlbumResult(
    long? UploadedItemId,
    bool UploadedToLibrary,
    bool AddedToAlbum,
    MutationResult Mutation);

/// <summary>
/// 照片工作区界面展示规则（纯函数，便于直接单元测试）。
/// </summary>
public static class PhotoWorkspaceUiRules
{
    /// <summary>
    /// 判断是否展示媒体类型胶囊与时间线排序/按日按月工具栏：
    /// 文件夹根目录无直接媒体项时始终隐藏全 0 媒体筛选条与时间线排序栏；
    /// 子目录若无直接媒体项且未启用筛选条件，同样隐藏以保持目录浏览整洁。
    /// </summary>
    public static bool ShouldShowMediaToolbar(
        bool isShowingGridView,
        bool isFoldersPage,
        int loadedMediaTileCount,
        bool hasActiveFilters,
        bool isFolderRoot = false)
    {
        if (!isShowingGridView)
        {
            return false;
        }

        if (isFoldersPage && loadedMediaTileCount <= 0 && (isFolderRoot || !hasActiveFilters))
        {
            return false;
        }

        return true;
    }
}

public interface IPhotosRepository
{
    Task<PhotoUserCapabilities> GetUserCapabilitiesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>
    /// 检测个人空间与共享空间可用性（精准识别 DSM 801 共享空间未启用）。
    /// </summary>
    Task<PhotoSpaceAvailability> CheckAvailableSpacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoItem>> ListItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, long? folderId = null, long? albumId = null, CancellationToken ct = default);

    /// <summary>
    /// 按完整筛选与排序条件分页列出照片和视频，同时解析完整 EXIF、视频编码与地址元数据。
    /// </summary>
    Task<IReadOnlyList<PhotoItem>> ListItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItemQuery query, CancellationToken ct = default);

    /// <summary>
    /// 读取整库或筛选后的时间线日/月索引及精准总数（Browse.Timeline.get v5 / get_with_filter v3）。
    /// </summary>
    Task<PhotoTimelineSummary> GetTimelineSummaryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string groupUnit = "month", PhotoItemQuery? filter = null, CancellationToken ct = default);

    /// <summary>
    /// 解析个人或共享空间的真实根目录（Browse.Folder.get v2 name="/"），禁止将根 ID 硬编码为 0 或 1。
    /// </summary>
    Task<PhotoFolder?> GetRootFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoFolder>> ListFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long parentFolderId = 0, int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<PhotoFolder?> CreateFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long parentFolderId, string name, CancellationToken ct = default);

    Task<MutationResult> RenameFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long folderId, string newName, CancellationToken ct = default);

    Task<MutationResult> MoveItemsToFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, long targetFolderId,
        string duplicateAction = "skip", IReadOnlyList<long>? folderIds = null, CancellationToken ct = default);

    Task<MutationResult> CopyItemsToFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, long targetFolderId,
        string duplicateAction = "skip", IReadOnlyList<long>? folderIds = null, CancellationToken ct = default);

    Task<MutationResult> DeleteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long folderId, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoAlbum>> ListAlbumsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoPerson>> ListPeopleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<MutationResult> RenamePersonAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long personId, string newName, CancellationToken ct = default);

    Task<MutationResult> MergePeopleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetPersonId, IReadOnlyList<long> mergedPersonIds, string name, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoConcept>> ListConceptsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default);

    /// <summary>
    /// 列出地点/地理分类（Browse.Geocoding.list v1）。
    /// </summary>
    Task<IReadOnlyList<PhotoPlace>> ListPlacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default);

    /// <summary>
    /// 读取单张照片中识别出的人物与人脸列表（Browse.Item.list_face v6）。
    /// </summary>
    Task<IReadOnlyList<PhotoFace>> ListItemFacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default);

    /// <summary>
    /// 读取单个媒体项的完整详情，含所在文件夹路径（Browse.Item.get v5）。
    /// </summary>
    Task<PhotoItem?> GetItemDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default);

    /// <summary>
    /// 获取已启用的智能分类标识（SYNO.Foto.Browse.Category.get v3）。
    /// </summary>
    Task<IReadOnlyList<string>> ListEnabledCategoriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>
    /// 读取动态搜索筛选器候选列表（Search.Filter.list v3）。
    /// </summary>
    Task<PhotoSearchFilterOptions> GetSearchFilterOptionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, CancellationToken ct = default);

    /// <summary>
    /// 查询实况照片对应的独立视频单元（Browse.Unit.get v1 live_type == "video"）。
    /// </summary>
    Task<PhotoLiveVideoUnit?> GetLivePhotoVideoUnitAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default);

    /// <summary>
    /// 逆时针旋转 90° 并持久化至 NAS，随后通过 Item.get v5 回读验证方向更新。
    /// </summary>
    Task<PhotoRotateResult> RotateItemAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItem item, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoTag>> ListTagsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<PhotoTag?> CreateTagAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string name, CancellationToken ct = default);

    Task<MutationResult> AddTagToItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, IReadOnlyList<long> tagIds, CancellationToken ct = default);

    Task<MutationResult> RemoveTagFromItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, IReadOnlyList<long> tagIds, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoItem>> SearchItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string keyword, int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<PhotoAlbum?> CreateNormalAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, IReadOnlyList<long>? initialItemIds = null, CancellationToken ct = default);

    Task<MutationResult> RenameAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, string newName, CancellationToken ct = default);

    Task<MutationResult> AddItemsToAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, IReadOnlyList<long> itemIds, CancellationToken ct = default);

    Task<MutationResult> RemoveItemsFromAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, IReadOnlyList<long> itemIds, CancellationToken ct = default);

    Task<MutationResult> SetAlbumCoverAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, long itemId, CancellationToken ct = default);

    Task<MutationResult> DeleteAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, CancellationToken ct = default);

    Task<MutationResult> SetItemRatingAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, int rating, CancellationToken ct = default);

    Task<MutationResult> UpdateItemMetadataAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, string? description = null, int? rating = null, long? absoluteUnixSeconds = null, int? orientation = null, CancellationToken ct = default);

    Task<MutationResult> DeleteItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoSharedItem>> ListSharedWithMeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<IReadOnlyList<PhotoSharedItem>> ListSharedWithOthersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default);

    /// <summary>
    /// 列出照片收集请求（SYNO.Foto.PhotoRequest.list v1）。
    /// </summary>
    Task<IReadOnlyList<PhotoRequestItem>> ListPhotoRequestsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default);

    Task<PhotoShareLinkResult> CreatePhotoShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, string? password = null, long? expirationUnixSeconds = null, CancellationToken ct = default);

    Task<MutationResult> DeletePhotoShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, CancellationToken ct = default);

    Task<MutationResult> UploadPhotoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetFolderId, string fileName, Stream content, CancellationToken ct = default);

    /// <summary>
    /// 拆分式上传至相册：先确认原件落盘拿到 itemId，再调用 NormalAlbum.add_item；入册失败时不重传文件。
    /// </summary>
    Task<PhotoUploadToAlbumResult> UploadPhotoToAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetFolderId, long albumId, string fileName, Stream content, CancellationToken ct = default);

    Task<Stream> OpenDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, CancellationToken ct = default);

    /// <summary>
    /// 打开实况照片动态视频单元或普通视频的流媒体/下载流（优先使用已转码清晰度走 Streaming v2，无转码时回退 Download v2；支持 HTTP Range 拖拽）。
    /// </summary>
    Task<Stream> OpenVideoStreamOrDownloadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItem item, long? unitIdOverride = null, long? albumId = null,
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default);

    /// <summary>
    /// 按实况视频单元编号直接打开视频流或下载流（Download v2 使用 unit_id，严禁拿主照片 id 代替；支持 HTTP Range 拖拽）。
    /// </summary>
    Task<Stream> OpenLiveVideoUnitDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, PhotoLiveVideoUnit liveUnit, long? albumId = null,
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default);

    Task<byte[]?> GetThumbnailAsync(
        NasProfile profile, AuthSession session,
        PhotoSpace space, long unitId, string? cacheKey, string size = "m", CancellationToken ct = default);

    /// <summary>
    /// 通用实体缩略图二进制读取（支持 unit/person/face/folder/album；person/face/folder 严格不传 size 参数）。
    /// </summary>
    Task<byte[]?> GetEntityThumbnailBytesAsync(
        NasProfile profile, AuthSession session,
        PhotoSpace space, PhotoEntityThumbnailKind kind, long entityId, string? cacheKey,
        string? size = "m", long? albumId = null, long? folderCoverSeq = null, CancellationToken ct = default);

    /// <summary>
    /// 按条目缩略图就绪标记与偏好顺序依次尝试 m / sm / xl 缩略图，
    /// 遇到 HTTP 失败、错误正文或调用方判定为不可用（如纯黑帧或损坏字节）时自动顺延至下一尺寸。
    /// </summary>
    Task<byte[]?> GetBestItemThumbnailBytesAsync(
        NasProfile profile, AuthSession session,
        PhotoItem item, string preferredSize = "m", long? albumId = null,
        Func<byte[], bool>? isUnusableImage = null, bool allowUnusableFallback = false,
        CancellationToken ct = default);

    Task<IReadOnlyList<PhotoBackgroundTask>> ListBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> AbortBackgroundTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long taskId, CancellationToken ct = default);

    Task<MutationResult> TriggerReindexAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string type = "basic", CancellationToken ct = default);
}
