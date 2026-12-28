using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;
using LanStash.Domain.Storage;

namespace LanStash.App.Features.Photos;

/// <summary>
/// Synology Photos 灯箱与幻灯片预览窗：
/// - 顶部显示媒体类型与规格胶囊（照片 / 视频 · 4K · HEVC / 实况照片）、分辨率像素数与文件大小；
/// - 支持鼠标滚轮/快捷键缩放、Fit/100% 切换、拖拽平移、本地旋转、持久化旋转至 NAS（Item.set v2 + Item.get v5 回读）；
/// - 支持加载原图（含 .jfif）与无泄漏下载原图，实况照片通过 Browse.Unit.get v1 解析真实视频单元播放；
/// - 可折叠右侧 DSM Photos 风格分段信息抽屉（快捷键 I）：基本信息（含目录路径与可复制文件名）、视频元数据、
///   相机/EXIF、完整地址与可复制 GPS、人物识别芯片（list_face v6）、标签行内增删、0-5 星评分与描述保存。
/// </summary>
public sealed partial class PhotoPreviewWindow : Window
{
    private const double MinZoom = 0.25;
    private const double MaxZoom = 6.0;
    private const double InfoDrawerWidth = 340.0;

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly long? _albumId;
    private readonly List<PhotoItem> _items;
    private readonly DispatcherTimer _slideshowTimer;
    private readonly ScaleTransform _imageScaleTransform = new(1, 1);
    private readonly RotateTransform _imageRotateTransform = new(0);
    private readonly TranslateTransform _imageTranslateTransform = new(0, 0);
    private AnimatedImagePlayer? _animatedImagePlayer;

    private int _currentIndex;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;
    private readonly CancellationTokenSource _windowCloseCts = new();
    private double _zoom = 1.0;
    private bool _isActualSize;
    private int _rotationDegrees;
    private bool _isOriginalLoaded;
    private bool _isInlineVideoActive;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panOriginX;
    private double _panOriginY;

    private bool _showsInfoDrawer;
    private int _pendingRating;
    private bool _isSlideshowPlaying;
    private bool _isRotateInFlight;
    private WindowState _stateBeforeSlideshow = WindowState.Normal;
    private IReadOnlyList<PhotoFace> _currentFaces = [];

    /// <summary>
    /// 删除照片或更新评分/描述/标签/旋转后通知主工作区同步刷新。
    /// </summary>
    public event EventHandler? LibraryChanged;

    /// <summary>单张照片已在灯箱内删除，供主工作区无闪烁就地移除。</summary>
    public event EventHandler<PhotoItem>? ItemDeleted;

    /// <summary>单张照片元数据或旋转已在灯箱内更新，供主工作区无闪烁就地同步。</summary>
    public event EventHandler<PhotoItem>? ItemUpdated;

    /// <summary>
    /// 供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。
    /// </summary>
    public PhotoPreviewWindow()
    {
        _workspace = null;
        _albumId = null;
        _items = [];
        _slideshowTimer = CreateSlideshowTimer();
        InitializeComponent();
        AttachImageTransformGroup();
    }

    public PhotoPreviewWindow(
        ConnectedWorkspaceContext workspace,
        IReadOnlyList<PhotoItem> items,
        int startIndex,
        long? albumId = null)
    {
        _workspace = workspace;
        _albumId = albumId;
        _items = items.ToList();
        _currentIndex = Math.Clamp(startIndex, 0, Math.Max(0, _items.Count - 1));
        _slideshowTimer = CreateSlideshowTimer();

        InitializeComponent();
        AttachImageTransformGroup();
        _animatedImagePlayer = new AnimatedImagePlayer(PreviewImage);
        _animatedImagePlayer.PlaybackStateChanged += (_, _) => UpdateAnimPlaybackUi();
        InlineVideoPlayer.EscapePressed += (_, _) => Close();
        InlineVideoPlayer.NavigatePrevRequested += (_, _) => PrevButton_Click(this, new RoutedEventArgs());
        InlineVideoPlayer.NavigateNextRequested += (_, _) => NextButton_Click(this, new RoutedEventArgs());
        InlineVideoPlayer.ToggleInfoRequested += (_, _) => ToggleInfoDrawerButton_Click(this, new RoutedEventArgs());
        Closed += (_, _) =>
        {
            StopSlideshow(restoreWindowState: false);
            _windowCloseCts.Cancel();
            _windowCloseCts.Dispose();
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _detailCts?.Cancel();
            _detailCts?.Dispose();
            _animatedImagePlayer?.Dispose();
            InlineVideoPlayer.Dispose();
        };

        if (_items.Count > 0)
        {
            _ = LoadCurrentAsync(loadOriginal: false);
        }
    }

    private DispatcherTimer CreateSlideshowTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            if (_items.Count <= 1)
            {
                StopSlideshow(restoreWindowState: false);
                return;
            }

            _currentIndex = (_currentIndex + 1) % _items.Count;
            _ = LoadCurrentAsync(loadOriginal: false);
        };
        return timer;
    }

    private PhotoItem? CurrentItem =>
        _currentIndex >= 0 && _currentIndex < _items.Count ? _items[_currentIndex] : null;

    private async Task LoadCurrentAsync(bool loadOriginal)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = new CancellationTokenSource();
        var detailCt = _detailCts.Token;

        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        _zoom = 1.0;
        _isActualSize = false;
        _rotationDegrees = 0;
        _isOriginalLoaded = loadOriginal;
        _currentFaces = [];
        StopInlineVideo();
        _animatedImagePlayer?.StopAndDisposeAsset();
        AnimPlayPauseButton.IsVisible = false;
        ApplyTransforms();
        UpdateZoomUi();

        UpdateHeaderPresentation(item, loadOriginal);

        PrevButton.IsVisible = _currentIndex > 0;
        NextButton.IsVisible = _currentIndex < _items.Count - 1;
        PlayVideoButton.IsVisible = item.IsVideo || item.IsLivePhoto;
        PlayVideoButton.IsEnabled = true;
        CenterPlayButton.IsEnabled = true;
        UpdatePlayVideoButtonLabel(item);
        LoadOriginalButton.IsVisible = !item.IsVideo && !loadOriginal;
        SaveRotateNasButton.IsVisible = item.CanRotateOnNas;
        DrawerRotateNasButton.IsVisible = item.CanRotateOnNas;
        CenterPlayButton.IsVisible = false;
        ImageViewport.IsVisible = false;
        HideStatusBanner();
        LoadingBar.IsIndeterminate = true;
        LoadingBar.IsVisible = true;

        PopulateInfoDrawer(item);
        _ = LoadExtendedItemDetailsAsync(item, _currentIndex, detailCt);

        try
        {
            var repo = AppRuntimeServices.Current.PhotosRepository;
            var isAnimatedCandidate = !item.IsVideo &&
                                      item.FileSize is > 0 and <= 32L * 1024 * 1024 &&
                                      AnimatedImageDecoder.MightBeAnimated(item.Filename, default);

            if ((loadOriginal || isAnimatedCandidate) && !item.IsVideo)
            {
                await using var raw = await repo.OpenDownloadStreamAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    item.Space,
                    [item.Id],
                    ct);
                var rawBytes = await ReadBoundedImageBytesAsync(raw, 64L * 1024 * 1024, ct);
                if (ct.IsCancellationRequested)
                {
                    return;
                }
                try
                {
                    var decoded = await AnimatedImageDecoder.DecodeAsync(rawBytes, item.Filename, ct);
                    if (ct.IsCancellationRequested)
                    {
                        decoded.Dispose();
                        return;
                    }

                    _animatedImagePlayer?.SetAsset(decoded, autoPlay: true);
                    PreviewImage.Stretch = Stretch.Uniform;
                    ImageViewport.IsVisible = true;
                    _isOriginalLoaded = true;
                    LoadOriginalButton.IsVisible = false;
                    OriginalModeBadgeText.Text = LocalizationService.Current.GetString("PhotosPreviewShowingOriginal");
                    CenterPlayButton.IsVisible = item.IsLivePhoto;
                    UpdateAnimPlaybackUi();
                }
                catch (UnsupportedImageCodecException)
                {
                    // 本机缺少 HEIF / RAW 图像扩展时回退至 NAS 高清转换预览并提示用户。
                    var fallbackBitmap = await PhotoThumbnailLoader.LoadItemBitmapAsync(
                        repo,
                        _workspace.ActiveConnectionProfile,
                        _workspace.Session,
                        item,
                        preferredSize: "xl",
                        decodeWidth: 0,
                        albumId: _albumId,
                        allowSolidBlackFallback: true,
                        ct: ct);
                    if (ct.IsCancellationRequested)
                    {
                        fallbackBitmap?.Dispose();
                        return;
                    }

                    if (fallbackBitmap is not null)
                    {
                        _animatedImagePlayer?.SetAsset(
                            new DecodedImageAsset([fallbackBitmap], [TimeSpan.Zero], fallbackBitmap.PixelSize.Width, fallbackBitmap.PixelSize.Height),
                            autoPlay: false);
                        PreviewImage.Stretch = Stretch.Uniform;
                        ImageViewport.IsVisible = true;
                        CenterPlayButton.IsVisible = item.IsLivePhoto;
                        ShowStatusBanner(LocalizationService.Current.GetString("PreviewHeicFallbackNotice"));
                    }
                    else
                    {
                        ShowStatusBanner(LocalizationService.Current.GetString("PreviewHeicMissingCodecMessage"));
                    }
                }
            }
            else
            {
                var bitmap = await PhotoThumbnailLoader.LoadItemBitmapAsync(
                    repo,
                    _workspace.ActiveConnectionProfile,
                    _workspace.Session,
                    item,
                    preferredSize: "xl",
                    decodeWidth: 0,
                    albumId: _albumId,
                    allowSolidBlackFallback: true,
                    ct: ct);
                if (ct.IsCancellationRequested)
                {
                    bitmap?.Dispose();
                    return;
                }

                if (bitmap is null && !item.IsVideo)
                {
                    // 无缩略图时自动流式拉取原图（含 .jfif / HEIC 等格式）。
                    await using var raw = await repo.OpenDownloadStreamAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        item.Space,
                        [item.Id],
                        ct);
                    using var ms = new MemoryStream();
                    await raw.CopyToAsync(ms, ct);
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        var decoded = await AnimatedImageDecoder.DecodeAsync(ms.ToArray(), item.Filename, ct);
                        if (ct.IsCancellationRequested)
                        {
                            decoded.Dispose();
                            return;
                        }

                        _animatedImagePlayer?.SetAsset(decoded, autoPlay: true);
                        PreviewImage.Stretch = Stretch.Uniform;
                        ImageViewport.IsVisible = true;
                        _isOriginalLoaded = true;
                        LoadOriginalButton.IsVisible = false;
                        OriginalModeBadgeText.Text = LocalizationService.Current.GetString("PhotosPreviewShowingOriginal");
                        CenterPlayButton.IsVisible = item.IsLivePhoto;
                        UpdateAnimPlaybackUi();
                    }
                    catch (UnsupportedImageCodecException)
                    {
                        ShowStatusBanner(LocalizationService.Current.GetString("PreviewHeicMissingCodecMessage"));
                    }
                }
                else if (bitmap is not null)
                {
                    _animatedImagePlayer?.SetAsset(
                        new DecodedImageAsset([bitmap], [TimeSpan.Zero], bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                        autoPlay: false);
                    PreviewImage.Stretch = Stretch.Uniform;
                    ImageViewport.IsVisible = true;
                    CenterPlayButton.IsVisible = item.IsVideo || item.IsLivePhoto;
                }
                else if (item.IsVideo)
                {
                    CenterPlayButton.IsVisible = true;
                }
                else
                {
                    ShowStatusBanner(LocalizationService.Current.GetString("PreviewUnsupportedType"));
                }
            }

            // 视频项在非幻灯片模式下自动在灯箱内直接流式播放，免去二次点击与外部程序联动。
            if (item.IsVideo && !_isSlideshowPlaying && !ct.IsCancellationRequested)
            {
                await StartInlineVideoPlaybackAsync(item, ct);
            }
        }
        catch (Exception ex) when (IsCancellationError(ex, ct))
        {
        }
        catch (UnsupportedImageCodecException)
        {
            ShowStatusBanner(LocalizationService.Current.GetString("PreviewHeicMissingCodecMessage"));
        }
        catch (Exception ex)
        {
            ShowStatusBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                LoadingBar.IsVisible = false;
            }
        }
    }

    private static async Task<byte[]> ReadBoundedImageBytesAsync(Stream source, long maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[65536];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException("Image payload exceeds preview memory limit.");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static bool IsCancellationError(Exception ex, CancellationToken ct) =>
        ct.IsCancellationRequested ||
        ex is OperationCanceledException ||
        ex is AppErrorException { Category: AppErrorCategory.Cancelled };

    private int FindItemIndex(PhotoItem item) =>
        _items.FindIndex(x => x.Id == item.Id && x.Space == item.Space);

    private void UpdateHeaderPresentation(PhotoItem item, bool loadOriginal)
    {
        var l10n = LocalizationService.Current;
        Title = item.Filename;
        TitleText.Text = item.Filename;
        MediaTypeBadgeText.Text = BuildHeaderMediaTypeBadge(item);

        var dims = item.Width > 0 && item.Height > 0
            ? (item.Megapixels is { } mp
                ? $" · {l10n.Format("PhotosInfoMegapixelsFormat", item.Width, item.Height, mp)}"
                : $" · {item.Width}×{item.Height}")
            : string.Empty;

        var duration = item.IsVideo ? DisplayFormatters.FormatDuration(item.VideoDurationSeconds) : string.Empty;
        var leading = !string.IsNullOrEmpty(duration)
            ? duration
            : DisplayFormatters.FormatUnixSeconds(item.TimeUnixSeconds);
        MetaText.Text = $"{leading} · {DisplayFormatters.FormatBytes(item.FileSize)}{dims}";

        IndexText.Text = $"{_currentIndex + 1} / {_items.Count}";
        OriginalModeBadgeText.Text = l10n.GetString(
            loadOriginal ? "PhotosPreviewShowingOriginal" : "PhotosPreviewShowingPreview");
    }

    private static string BuildHeaderMediaTypeBadge(PhotoItem item)
    {
        var l10n = LocalizationService.Current;
        if (item.IsVideo)
        {
            var parts = new List<string>(4) { l10n.GetString("PhotosMediaTypeVideo") };
            if (item.Is4K) parts.Add(l10n.GetString("PhotosVideo4kBadge"));
            if (item.IsHevc) parts.Add(l10n.GetString("PhotosVideoHevcBadge"));
            if (item.IsHighFrameRate && item.VideoFrameRate is { } fps)
            {
                parts.Add(l10n.Format("PhotosVideoFpsBadge", (int)Math.Round(fps)));
            }

            return string.Join(" · ", parts);
        }

        if (item.IsLivePhoto)
        {
            return l10n.GetString("PhotosMediaTypeLive");
        }

        var special = item.SpecialPhotoFormatKey;
        return special switch
        {
            "RAW" => $"{l10n.GetString("PhotosMediaTypePhoto")} · {l10n.GetString("PhotosFormatRawBadge")}",
            "HEIC" => $"{l10n.GetString("PhotosMediaTypePhoto")} · {l10n.GetString("PhotosFormatHeicBadge")}",
            "GIF" => $"{l10n.GetString("PhotosMediaTypePhoto")} · {l10n.GetString("PhotosFormatGifBadge")}",
            "JFIF" => $"{l10n.GetString("PhotosMediaTypePhoto")} · {l10n.GetString("PhotosFormatJfifBadge")}",
            _ => l10n.GetString("PhotosMediaTypePhoto"),
        };
    }

    private async Task LoadExtendedItemDetailsAsync(PhotoItem item, int expectedIndex, CancellationToken ct)
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        var profile = _workspace.ActiveConnectionProfile;
        var caps = _workspace.Capabilities;
        var session = _workspace.Session;

        var detailTask = Task.Run(async () =>
        {
            try
            {
                return await repo.GetItemDetailsAsync(profile, caps, session, item.Space, item.Id, _albumId, ct).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }, ct);

        var facesTask = Task.Run(async () =>
        {
            try
            {
                return await repo.ListItemFacesAsync(profile, caps, session, item.Space, item.Id, _albumId, ct).ConfigureAwait(false);
            }
            catch
            {
                return (IReadOnlyList<PhotoFace>)[];
            }
        }, ct);

        try
        {
            await Task.WhenAll(detailTask, facesTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ct.IsCancellationRequested)
        {
            return;
        }

        var detailed = detailTask.Result;
        var faces = facesTask.Result;

        Dispatcher.UIThread.Post(() =>
        {
            if (ct.IsCancellationRequested || expectedIndex != _currentIndex || CurrentItem?.Id != item.Id)
            {
                return;
            }

            if (detailed is not null)
            {
                _items[_currentIndex] = detailed;
                UpdateHeaderPresentation(detailed, _isOriginalLoaded);
            }

            _currentFaces = faces;
            PopulateInfoDrawer(_items[_currentIndex]);
        });
    }

    // ==================== 缩放 / 拖拽平移 / 本地旋转 / 持久化旋转至 NAS ====================

    private void AttachImageTransformGroup()
    {
        PreviewImage.RenderTransform = new TransformGroup
        {
            Children =
            {
                _imageScaleTransform,
                _imageRotateTransform,
                _imageTranslateTransform,
            },
        };
    }

    private void ApplyTransforms()
    {
        _imageScaleTransform.ScaleX = _zoom;
        _imageScaleTransform.ScaleY = _zoom;
        _imageRotateTransform.Angle = _rotationDegrees;
        if (_zoom <= 1.0 && !_isActualSize)
        {
            _imageTranslateTransform.X = 0;
            _imageTranslateTransform.Y = 0;
        }
    }

    private void UpdateZoomUi()
    {
        ApplyTransforms();
        ZoomPercentText.Text = $"{Math.Round(_zoom * 100):0}%";
        FitToggleButton.Content = LocalizationService.Current.GetString(
            _isActualSize ? "PreviewFitWindowButton.Content" : "PreviewActualSizeButton.Content");
    }

    private void ZoomInButton_Click(object? sender, RoutedEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * 1.25, MinZoom, MaxZoom);
        UpdateZoomUi();
    }

    private void ZoomOutButton_Click(object? sender, RoutedEventArgs e)
    {
        _zoom = Math.Clamp(_zoom / 1.25, MinZoom, MaxZoom);
        UpdateZoomUi();
    }

    private void FitToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _isActualSize = !_isActualSize;
        PreviewImage.Stretch = _isActualSize ? Stretch.None : Stretch.Uniform;
        _zoom = 1.0;
        _imageTranslateTransform.X = 0;
        _imageTranslateTransform.Y = 0;
        UpdateZoomUi();
    }

    private void RotateButton_Click(object? sender, RoutedEventArgs e)
    {
        _rotationDegrees = (_rotationDegrees + 90) % 360;
        ApplyTransforms();
    }

    private async void SaveRotateNasButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isRotateInFlight || _workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        if (!item.CanRotateOnNas)
        {
            AppRuntimeServices.Current.ShowToast(l10n.GetString("PhotosRotateUnsupportedMessage"), ToastKind.Warning);
            return;
        }

        var confirmed = await DialogHelper.ShowConfirmAsync(
            this,
            l10n.GetString("PhotosRotateSaveConfirmTitle"),
            l10n.Format("PhotosRotateSaveConfirmMessage", item.Filename),
            l10n.GetString("ActionConfirm"),
            l10n.GetString("ActionCancel"));
        if (!confirmed)
        {
            return;
        }

        _isRotateInFlight = true;
        SaveRotateNasButton.IsEnabled = false;
        DrawerRotateNasButton.IsEnabled = false;
        try
        {
            var result = await AppRuntimeServices.Current.PhotosRepository.RotateItemAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item,
                _loadCts?.Token ?? CancellationToken.None);

            if (result.UpdatedItem is not null)
            {
                var idx = FindItemIndex(item);
                if (idx >= 0)
                {
                    _items[idx] = result.UpdatedItem;
                }
            }

            if (result.Mutation.Status == MutationResultStatus.ConfirmedSuccess)
            {
                if (result.UpdatedItem is not null)
                {
                    ItemUpdated?.Invoke(this, result.UpdatedItem);
                }

                LibraryChanged?.Invoke(this, EventArgs.Empty);
                AppRuntimeServices.Current.ShowToast(l10n.GetString("PhotosRotateSavedToast"), ToastKind.Success);
                if (CurrentItem is { } cur && cur.Id == item.Id && cur.Space == item.Space)
                {
                    await LoadCurrentAsync(loadOriginal: false);
                }
            }
            else
            {
                ShowMetadataStatus(l10n.GetString("FilesOperationPartialToast"), isError: true);
            }
        }
        catch (Exception ex)
        {
            ShowMetadataStatus(l10n.GetErrorMessage(ex), isError: true);
        }
        finally
        {
            _isRotateInFlight = false;
            SaveRotateNasButton.IsEnabled = true;
            DrawerRotateNasButton.IsEnabled = true;
        }
    }

    private void ImageViewport_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (!ImageViewport.IsVisible)
        {
            return;
        }

        FitToggleButton_Click(sender, new RoutedEventArgs());
        e.Handled = true;
    }

    private void ImageViewport_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!ImageViewport.IsVisible)
        {
            return;
        }

        var factor = e.Delta.Y > 0 ? 1.18 : 1.0 / 1.18;
        _zoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        UpdateZoomUi();
        e.Handled = true;
    }

    private void ImageViewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ImageViewport.IsVisible || !e.GetCurrentPoint(ImageViewport).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (_zoom > 1.01 || _isActualSize)
        {
            _isPanning = true;
            _panStartPoint = e.GetPosition(ImageViewport);
            _panOriginX = _imageTranslateTransform.X;
            _panOriginY = _imageTranslateTransform.Y;
            e.Pointer.Capture(ImageViewport);
        }
    }

    private void ImageViewport_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        var pos = e.GetPosition(ImageViewport);
        _imageTranslateTransform.X = _panOriginX + (pos.X - _panStartPoint.X);
        _imageTranslateTransform.Y = _panOriginY + (pos.Y - _panStartPoint.Y);
    }

    private void ImageViewport_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            e.Pointer.Capture(null);
        }
    }

    // ==================== 原图加载 / 原图下载 / 视频与实况受控缓存播放 / 删除 ====================

    private void LoadOriginalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!_isOriginalLoaded)
        {
            _ = LoadCurrentAsync(loadOriginal: true);
        }
    }

    private async void DownloadOriginalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = item.Filename,
        });
        var localPath = target?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        var tempPath = $"{localPath}.{Guid.NewGuid():N}.lanstash.part";
        var downloadCt = _windowCloseCts.Token;
        try
        {
            await using var stream = await AppRuntimeServices.Current.PhotosRepository.OpenDownloadStreamAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                [item.Id],
                downloadCt);

            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await stream.CopyToAsync(fs, downloadCt);
                await fs.FlushAsync(downloadCt);
            }

            File.Move(tempPath, localPath, overwrite: true);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("ToastDownloadCompleted"),
                ToastKind.Success,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }

            ShowStatusBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
    }

    private void UpdateAnimPlaybackUi()
    {
        var isAnimated = _animatedImagePlayer?.IsAnimated == true;
        AnimPlayPauseButton.IsVisible = isAnimated;
        if (!isAnimated || _animatedImagePlayer is null)
        {
            return;
        }

        AnimPlayPauseIcon.Data = MacIcons.Parse(_animatedImagePlayer.IsPlaying ? MacIcons.Pause : MacIcons.Play);
        AnimBadgeText.Text = LocalizationService.Current.GetString(
            _animatedImagePlayer.IsPlaying ? "MediaPlayerPauseAction" : "MediaPlayerPlayAction");
    }

    private void AnimPlayPauseButton_Click(object? sender, RoutedEventArgs e) =>
        _animatedImagePlayer?.TogglePlayPause();

    private void UpdatePlayVideoButtonLabel(PhotoItem item)
    {
        var l10n = LocalizationService.Current;
        if (_isInlineVideoActive)
        {
            PlayVideoButton.Content = l10n.GetString(
                item.IsLivePhoto ? "PhotosShowStillPhotoButton" : "MediaPlayerStopVideoButton");
        }
        else
        {
            PlayVideoButton.Content = l10n.GetString(
                item.IsLivePhoto ? "PhotosPlayLiveMotionButton" : "PreviewPlayVideoButton.Content");
        }
    }

    private void StopInlineVideo()
    {
        _isInlineVideoActive = false;
        InlineVideoPlayer.StopPlayback();
        InlineVideoPlayerFrame.IsVisible = false;
    }

    private async void PlayVideoButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item || (!item.IsVideo && !item.IsLivePhoto))
        {
            return;
        }

        if (_isInlineVideoActive)
        {
            StopInlineVideo();
            ImageViewport.IsVisible = PreviewImage.Source is not null;
            CenterPlayButton.IsVisible = true;
            UpdatePlayVideoButtonLabel(item);
            return;
        }

        await StartInlineVideoPlaybackAsync(item, _loadCts?.Token ?? CancellationToken.None);
    }

    private async Task StartInlineVideoPlaybackAsync(PhotoItem item, CancellationToken ct)
    {
        if (_workspace is null)
        {
            return;
        }

        PlayVideoButton.IsEnabled = false;
        CenterPlayButton.IsEnabled = false;
        HideStatusBanner();

        var repo = AppRuntimeServices.Current.PhotosRepository;
        var profile = _workspace.ActiveConnectionProfile;
        var caps = _workspace.Capabilities;
        var session = _workspace.Session;

        try
        {
            PhotoLiveVideoUnit? liveUnit = null;
            string? embeddedMotionPath = null;
            if (item.IsLivePhoto)
            {
                LoadingBar.IsIndeterminate = true;
                LoadingBar.IsVisible = true;
                // 优先通过 Browse.Unit.get v1 解析 Apple Live Photo 独立视频单元。
                liveUnit = await repo.GetLivePhotoVideoUnitAsync(profile, caps, session, item.Space, item.Id, _albumId, ct);
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (liveUnit is null)
                {
                    // 单文件动态照片（Google / 小米 / 三星 / 华为等内嵌尾部 MP4 的 .JPG/.HEIC）提取内嵌视频流就地播放。
                    embeddedMotionPath = await TryExtractEmbeddedMotionPhotoToCacheAsync(item, ct);
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    if (string.IsNullOrEmpty(embeddedMotionPath))
                    {
                        ShowStatusBanner(LocalizationService.Current.GetString("PhotosLiveMotionUnavailable"));
                        return;
                    }
                }
            }

            _isInlineVideoActive = true;
            CenterPlayButton.IsVisible = false;
            ImageViewport.IsVisible = false;
            InlineVideoPlayerFrame.IsVisible = true;
            UpdatePlayVideoButtonLabel(item);

            if (!string.IsNullOrEmpty(embeddedMotionPath))
            {
                var capturedPath = embeddedMotionPath;
                InlineVideoPlayer.LoadLocalFile(
                    title: item.Filename,
                    localFilePath: capturedPath,
                    contentType: "video/mp4",
                    isLivePhoto: true,
                    autoPlay: true,
                    externalFallback: () =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(capturedPath) { UseShellExecute = true });
                        }
                        catch (Exception openEx)
                        {
                            ShowStatusBanner(LocalizationService.Current.GetErrorMessage(openEx));
                        }
                    });
            }
            else
            {
                var contentType = liveUnit is not null
                    ? "video/mp4"
                    : (LanStash.Domain.Features.Files.FilePreviewClassifier.GetMediaContentType(
                           item.Filename, LanStash.Domain.Features.Files.FilePreviewKind.Video) ?? "video/mp4");

                Task<Stream> StreamOpener(long? rangeStart, long? rangeEnd, CancellationToken streamCt) =>
                    liveUnit is not null
                        ? repo.OpenLiveVideoUnitDownloadStreamAsync(profile, caps, session, item.Space, liveUnit, _albumId, rangeStart, rangeEnd, streamCt)
                        : repo.OpenVideoStreamOrDownloadAsync(profile, caps, session, item, albumId: _albumId, rangeStart: rangeStart, rangeEnd: rangeEnd, ct: streamCt);

                InlineVideoPlayer.LoadRemoteStream(
                    title: item.Filename,
                    contentType: contentType,
                    // SYNO.Foto.Streaming 可能返回转码流，其总字节数与原始 item.FileSize 不同，由上游 Content-Range/Content-Length 决定真实长度。
                    fileSizeBytes: null,
                    streamOpener: StreamOpener,
                    isLivePhoto: liveUnit is not null,
                    autoPlay: true,
                    externalFallback: () => _ = OpenVideoExternalFallbackAsync(item, liveUnit));
            }
        }
        catch (Exception ex) when (IsCancellationError(ex, ct))
        {
        }
        catch (Exception ex)
        {
            StopInlineVideo();
            ImageViewport.IsVisible = PreviewImage.Source is not null;
            CenterPlayButton.IsVisible = CurrentItem is { } cur && (cur.IsVideo || cur.IsLivePhoto);
            UpdatePlayVideoButtonLabel(item);
            ShowStatusBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                LoadingBar.IsVisible = false;
                PlayVideoButton.IsEnabled = true;
                CenterPlayButton.IsEnabled = true;
            }
        }
    }

    private async Task<string?> TryExtractEmbeddedMotionPhotoToCacheAsync(PhotoItem item, CancellationToken ct)
    {
        if (_workspace is null || item.FileSize > 48L * 1024 * 1024)
        {
            return null;
        }

        var cacheDir = AppPaths.PreviewCacheDirectory;
        Directory.CreateDirectory(cacheDir);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{_workspace.Owner.ProfileId:D}:{item.Space}:motion:{item.Id}"));
        var prefix = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();
        var targetPath = Path.Combine(cacheDir, $"motion_{prefix}.mp4");
        if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 1024)
        {
            return targetPath;
        }

        try
        {
            var repo = AppRuntimeServices.Current.PhotosRepository;
            await using var rawStream = await repo.OpenDownloadStreamAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                [item.Id],
                ct);

            using var ms = new MemoryStream();
            var buffer = new byte[65536];
            long total = 0;
            int read;
            while ((read = await rawStream.ReadAsync(buffer, ct)) > 0)
            {
                total += read;
                if (total > 48L * 1024 * 1024)
                {
                    return null;
                }

                ms.Write(buffer, 0, read);
            }

            if (ct.IsCancellationRequested)
            {
                return null;
            }

            var mp4Bytes = MotionPhotoExtractor.TryExtractEmbeddedMp4(ms.ToArray());
            if (mp4Bytes is not { Length: > 0 })
            {
                return null;
            }

            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";
            try
            {
                await File.WriteAllBytesAsync(tempPath, mp4Bytes, ct);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }

                throw;
            }
            finally
            {
                AppPaths.CleanupPreviewCache();
            }

            return targetPath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task OpenVideoExternalFallbackAsync(PhotoItem item, PhotoLiveVideoUnit? liveUnit)
    {
        if (_workspace is null)
        {
            return;
        }

        LoadingBar.IsVisible = true;
        LoadingBar.IsIndeterminate = liveUnit is not null || item.FileSize <= 0;
        var ct = _loadCts?.Token ?? CancellationToken.None;
        var repo = AppRuntimeServices.Current.PhotosRepository;
        try
        {
            var cacheDir = AppPaths.PreviewCacheDirectory;
            Directory.CreateDirectory(cacheDir);
            var cacheIdentity = liveUnit is not null
                ? $"{_workspace.Owner.ProfileId:D}:{item.Space}:live:{liveUnit.UnitId}"
                : $"{_workspace.Owner.ProfileId:D}:{item.Space}:{item.Id}";
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(cacheIdentity));
            var prefix = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();
            var rawName = liveUnit is not null
                ? $"{Path.GetFileNameWithoutExtension(item.Filename)}_live.mov"
                : item.Filename;
            var safeName = string.Join("_", rawName.Split(Path.GetInvalidFileNameChars()));
            var targetPath = Path.Combine(cacheDir, $"photo_{prefix}_{safeName}");

            var needsDownload = !File.Exists(targetPath) ||
                                (liveUnit is null && item.FileSize > 0 && new FileInfo(targetPath).Length == 0);
            if (needsDownload)
            {
                var tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";
                try
                {
                    await using var remoteStream = liveUnit is not null
                        ? await repo.OpenLiveVideoUnitDownloadStreamAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            item.Space,
                            liveUnit,
                            _albumId,
                            ct: ct)
                        : await repo.OpenVideoStreamOrDownloadAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            item,
                            albumId: _albumId,
                            ct: ct);

                    await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    {
                        await remoteStream.CopyToAsync(fs, ct);
                        await fs.FlushAsync(ct);
                    }

                    File.Move(tempPath, targetPath, overwrite: true);
                }
                catch
                {
                    try
                    {
                        if (File.Exists(tempPath)) File.Delete(tempPath);
                    }
                    catch
                    {
                    }

                    throw;
                }
                finally
                {
                    AppPaths.CleanupPreviewCache();
                }
            }

            Process.Start(new ProcessStartInfo(targetPath) { UseShellExecute = true });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowStatusBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            LoadingBar.IsVisible = false;
        }
    }

    private async void DeletePhotoButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            this,
            l10n.GetString("FilesDeleteConfirmTitle"),
            l10n.Format("FilesDeleteConfirmMessage", 1),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.DeleteItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                [item.Id]);

            var deletedIdx = FindItemIndex(item);
            var wasCurrent = deletedIdx == _currentIndex;
            if (deletedIdx >= 0)
            {
                _items.RemoveAt(deletedIdx);
                if (deletedIdx < _currentIndex)
                {
                    _currentIndex--;
                }
            }

            ItemDeleted?.Invoke(this, item);
            LibraryChanged?.Invoke(this, EventArgs.Empty);
            AppRuntimeServices.Current.ShowToast(l10n.GetString("FilesDeletedToast"), ToastKind.Success);

            if (_items.Count == 0)
            {
                Close();
                return;
            }

            _currentIndex = Math.Clamp(_currentIndex, 0, _items.Count - 1);
            if (wasCurrent)
            {
                await LoadCurrentAsync(loadOriginal: false);
            }
        }
        catch (Exception ex)
        {
            ShowStatusBanner(l10n.GetErrorMessage(ex));
        }
    }

    // ==================== 全屏幻灯片 ====================

    private void SlideshowButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isSlideshowPlaying)
        {
            StopSlideshow(restoreWindowState: true);
        }
        else
        {
            StartSlideshow();
        }
    }

    private void StartSlideshow()
    {
        if (_items.Count <= 1)
        {
            return;
        }

        if (_isInlineVideoActive)
        {
            StopInlineVideo();
            ImageViewport.IsVisible = PreviewImage.Source is not null;
            if (CurrentItem is { } activeItem)
            {
                CenterPlayButton.IsVisible = activeItem.IsVideo || activeItem.IsLivePhoto;
                UpdatePlayVideoButtonLabel(activeItem);
            }
        }

        _isSlideshowPlaying = true;
        _stateBeforeSlideshow = WindowState;
        WindowState = WindowState.FullScreen;
        _slideshowTimer.Start();
        SlideshowButton.Classes.Set("active", true);
        SlideshowIcon.Data = MacIcons.Parse(MacIcons.Pause);
        SlideshowStatusText.Text = LocalizationService.Current.GetString("PhotosPreviewSlideshowRunning");
    }

    private void StopSlideshow(bool restoreWindowState)
    {
        if (!_isSlideshowPlaying)
        {
            return;
        }

        _isSlideshowPlaying = false;
        _slideshowTimer.Stop();
        SlideshowButton.Classes.Set("active", false);
        SlideshowIcon.Data = MacIcons.Parse(MacIcons.Play);
        SlideshowStatusText.Text = string.Empty;
        if (restoreWindowState && WindowState == WindowState.FullScreen)
        {
            WindowState = _stateBeforeSlideshow == WindowState.FullScreen ? WindowState.Normal : _stateBeforeSlideshow;
        }
    }

    // ==================== 分段信息抽屉（快捷键 I） ====================

    private void ToggleInfoDrawerButton_Click(object? sender, RoutedEventArgs e)
    {
        _showsInfoDrawer = !_showsInfoDrawer;
        LightboxMainGrid.ColumnDefinitions[1].Width = _showsInfoDrawer ? new GridLength(InfoDrawerWidth) : new GridLength(0);
        InfoDrawerPanel.IsVisible = _showsInfoDrawer;
        ToggleInfoDrawerButton.Classes.Set("active", _showsInfoDrawer);
        if (_showsInfoDrawer)
        {
            MotionTransitions.AnimateDrawerReveal(InfoDrawerPanel);
        }
    }

    private void PopulateInfoDrawer(PhotoItem item)
    {
        var l10n = LocalizationService.Current;
        MetadataSaveStatusText.IsVisible = false;

        // 1. 基本信息
        BasicInfoRowsPanel.Children.Clear();
        AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosInfoFilenameLabel"), item.Filename, copyValue: item.Filename, copyIdSuffix: "Filename");
        AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosInfoSpaceLabel"), l10n.GetString(item.Space == PhotoSpace.Shared ? "PhotosSpaceSharedPhotos" : "PhotosSpaceMyPhotos"));
        if (!string.IsNullOrWhiteSpace(item.FolderPath))
        {
            AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosInfoFolderPathLabel"), item.FolderPath, copyValue: item.FolderPath, copyIdSuffix: "FolderPath");
        }

        AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosInfoMediaTypeLabel"), BuildHeaderMediaTypeBadge(item));
        AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosExifDateLabel"), DisplayFormatters.FormatUnixSeconds(item.TimeUnixSeconds));
        if (item.IndexedTimeUnixMilliseconds > 0)
        {
            AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosInfoIndexedDateLabel"), DisplayFormatters.FormatUnixSeconds(item.IndexedTimeUnixMilliseconds));
        }

        AddInfoRow(BasicInfoRowsPanel, l10n.GetString("FilesInspectorSizeLabel"), DisplayFormatters.FormatBytes(item.FileSize));
        if (item.Width > 0 && item.Height > 0)
        {
            var dimText = item.Megapixels is { } mp
                ? l10n.Format("PhotosInfoMegapixelsFormat", item.Width, item.Height, mp)
                : $"{item.Width} × {item.Height}";
            AddInfoRow(BasicInfoRowsPanel, l10n.GetString("PhotosExifDimensionsLabel"), dimText);
        }

        AddInfoRow(
            BasicInfoRowsPanel,
            l10n.GetString("PhotosInfoOrientationLabel"),
            l10n.GetString(PhotoItem.GetOrientationLocalizationKey(item.Orientation)));

        // 2. 视频信息（仅视频或实况显示）
        VideoInfoRowsPanel.Children.Clear();
        if (item.IsVideo || item.IsLivePhoto)
        {
            var dur = DisplayFormatters.FormatDuration(item.VideoDurationSeconds);
            if (!string.IsNullOrEmpty(dur))
            {
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoDurationLabel"), dur);
            }

            if (!string.IsNullOrWhiteSpace(item.VideoCodec))
            {
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoCodecLabel"), item.VideoCodec.ToUpperInvariant());
            }

            if (item.Width > 0 && item.Height > 0)
            {
                var maxDim = Math.Max(item.Width, item.Height);
                var tierKey = maxDim >= 3840
                    ? "PhotosResolutionTier4K"
                    : maxDim >= 1920
                        ? "PhotosResolutionTier1080p"
                        : maxDim >= 1280
                            ? "PhotosResolutionTier720p"
                            : "PhotosResolutionTierSd";
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoResolutionTierLabel"), l10n.GetString(tierKey));
            }

            if (item.VideoFrameRate is > 0)
            {
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoFrameRateLabel"), l10n.Format("PhotosVideoFpsBadge", (int)Math.Round(item.VideoFrameRate.Value)));
            }

            if (item.VideoBitrate is > 0)
            {
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoBitrateLabel"), FormatBitrate(item.VideoBitrate.Value));
            }

            if (item.VideoConvertQualities is { Count: > 0 })
            {
                var localizedQualities = item.VideoConvertQualities
                    .Select(FormatVideoStreamQuality)
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                AddInfoRow(VideoInfoRowsPanel, l10n.GetString("PhotosInfoStreamQualitiesLabel"), string.Join(" · ", localizedQualities));
            }
        }

        VideoInfoSection.IsVisible = VideoInfoRowsPanel.Children.Count > 0;

        // 3. 相机与 EXIF（仅非视频且存在 EXIF 字段时显示）
        ExifRowsPanel.Children.Clear();
        if (!item.IsVideo)
        {
            if (!string.IsNullOrWhiteSpace(item.Camera)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifCameraLabel"), item.Camera);
            if (!string.IsNullOrWhiteSpace(item.Lens)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifLensLabel"), item.Lens);
            if (!string.IsNullOrWhiteSpace(item.FocalLength)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifFocalLengthLabel"), item.FocalLength);
            if (!string.IsNullOrWhiteSpace(item.Aperture)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifApertureLabel"), item.Aperture);
            if (!string.IsNullOrWhiteSpace(item.ExposureTime)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifExposureLabel"), item.ExposureTime);
            if (!string.IsNullOrWhiteSpace(item.Iso)) AddInfoRow(ExifRowsPanel, l10n.GetString("PhotosExifIsoLabel"), item.Iso);
        }

        CameraExifSection.IsVisible = ExifRowsPanel.Children.Count > 0;

        // 4. 地点与 GPS 坐标（带一键复制按钮）
        LocationRowsPanel.Children.Clear();
        var addressText = !string.IsNullOrWhiteSpace(item.FullAddress)
            ? item.FullAddress
            : string.Join(" · ", new[] { item.Country, item.City }.Where(static s => !string.IsNullOrWhiteSpace(s)));
        if (!string.IsNullOrWhiteSpace(addressText))
        {
            AddInfoRow(LocationRowsPanel, l10n.GetString("PhotosExifLocationLabel"), addressText);
        }

        if (item.Latitude is { } lat && item.Longitude is { } lon)
        {
            var ns = lat >= 0 ? "N" : "S";
            var ew = lon >= 0 ? "E" : "W";
            var displayGps = string.Format(
                CultureInfo.InvariantCulture,
                "{0:F5}° {1}, {2:F5}° {3}",
                Math.Abs(lat), ns, Math.Abs(lon), ew);
            var rawGps = string.Format(CultureInfo.InvariantCulture, "{0:F6}, {1:F6}", lat, lon);
            AddInfoRow(LocationRowsPanel, l10n.GetString("PhotosInfoGpsLabel"), displayGps, copyValue: rawGps, copyIdSuffix: "Gps");
        }

        LocationSection.IsVisible = LocationRowsPanel.Children.Count > 0;

        // 5. 识别人物芯片（来自 Browse.Item.list_face v6）
        PeopleChipsPanel.Children.Clear();
        foreach (var face in _currentFaces)
        {
            var displayName = !string.IsNullOrWhiteSpace(face.Name)
                ? face.Name
                : l10n.Format("PhotosUnnamedPerson", face.PersonId > 0 ? face.PersonId : face.FaceId);
            var chip = new Border();
            chip.Classes.Add("info-chip");
            chip.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    new PathIcon { Width = 11, Height = 11, Data = MacIcons.Parse(MacIcons.Users) },
                    new TextBlock { Text = displayName, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center },
                },
            };
            PeopleChipsPanel.Children.Add(chip);
        }

        PeopleSection.IsVisible = PeopleChipsPanel.Children.Count > 0;

        // 6. 标签芯片（含行内移除按钮）
        RebuildTagsChips(item);

        // 7. 评分与描述
        _pendingRating = Math.Clamp(item.Rating, 0, 5);
        UpdateStarButtonsVisual();
        DescriptionEditorBox.Text = item.Description ?? string.Empty;
        SaveRotateNasButton.IsVisible = item.CanRotateOnNas;
        DrawerRotateNasButton.IsVisible = item.CanRotateOnNas;
    }

    private void RebuildTagsChips(PhotoItem item)
    {
        var l10n = LocalizationService.Current;
        TagsChipsPanel.Children.Clear();
        if (item.Tags is not { Count: > 0 })
        {
            return;
        }

        foreach (var tag in item.Tags)
        {
            var capturedTag = tag;
            var removeBtn = new Button
            {
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = new PathIcon { Width = 9, Height = 9, Data = MacIcons.Parse(MacIcons.Close) },
            };
            removeBtn.Classes.Add("mac-ghost");
            ToolTip.SetTip(removeBtn, l10n.GetString("PhotosInfoRemoveTagTooltip"));
            AutomationProperties.SetName(removeBtn, l10n.GetString("PhotosInfoRemoveTagTooltip"));
            AutomationProperties.SetAutomationId(removeBtn, $"PhotoPreviewRemoveTag_{capturedTag.Id}");
            removeBtn.Click += async (_, _) => await RemoveTagAsync(capturedTag);

            var chip = new Border();
            chip.Classes.Add("info-chip");
            chip.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = capturedTag.Name, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center },
                    removeBtn,
                },
            };
            TagsChipsPanel.Children.Add(chip);
        }
    }

    private void AddInfoRow(StackPanel container, string label, string value, string? copyValue = null, string? copyIdSuffix = null)
    {
        var grid = new Grid
        {
            ColumnDefinitions = copyValue is not null
                ? new ColumnDefinitions("84,*,Auto")
                : new ColumnDefinitions("84,*"),
            ColumnSpacing = 8,
        };

        var k = new TextBlock { Text = label };
        k.Classes.Add("info-key");
        var v = new SelectableTextBlock { Text = value };
        v.Classes.Add("info-val");

        Grid.SetColumn(k, 0);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);

        if (!string.IsNullOrWhiteSpace(copyValue))
        {
            var copyTooltip = LocalizationService.Current.GetString("PhotosInfoCopyTooltip");
            var copyBtn = new Button
            {
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = new PathIcon { Width = 11, Height = 11, Data = MacIcons.Parse(MacIcons.Copy) },
            };
            copyBtn.Classes.Add("mac-ghost");
            ToolTip.SetTip(copyBtn, copyTooltip);
            AutomationProperties.SetName(copyBtn, copyTooltip);
            AutomationProperties.SetAutomationId(copyBtn, $"PhotoPreviewCopy_{copyIdSuffix ?? "Value"}");
            copyBtn.Click += async (_, _) =>
            {
                if (Clipboard is { } cb)
                {
                    await cb.SetTextAsync(copyValue);
                    AppRuntimeServices.Current.ShowToast(
                        LocalizationService.Current.GetString("PhotosInfoCopiedToast"),
                        ToastKind.Success);
                }
            };
            Grid.SetColumn(copyBtn, 2);
            grid.Children.Add(copyBtn);
        }

        container.Children.Add(grid);
    }

    private static string FormatVideoStreamQuality(string quality)
    {
        var l10n = LocalizationService.Current;
        return quality.ToLowerInvariant() switch
        {
            "high" => l10n.GetString("DownloadPriorityHigh"),
            "medium" => l10n.GetString("FilesGridSizeMedium"),
            "low" or "mobile" => l10n.GetString("DownloadPriorityLow"),
            "orig_h264" => "H.264",
            "raw" => l10n.GetString("PhotosFormatRawBadge"),
            _ => quality,
        };
    }

    private static string FormatBitrate(long bitsPerSecond)
    {
        var culture = LocalizationService.Current.ResolvedLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("zh-CN")
            : CultureInfo.GetCultureInfo("en-US");
        if (bitsPerSecond >= 1_000_000)
        {
            return string.Format(culture, "{0:0.##} Mbps", bitsPerSecond / 1_000_000.0);
        }

        if (bitsPerSecond >= 1_000)
        {
            return string.Format(culture, "{0:0.#} Kbps", bitsPerSecond / 1_000.0);
        }

        return string.Format(culture, "{0} bps", bitsPerSecond);
    }

    // ==================== 行内标签新增与移除 ====================

    private void NewTagInputBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTagButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private async void AddTagButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        var tagName = (NewTagInputBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(tagName))
        {
            return;
        }

        AddTagButton.IsEnabled = false;
        try
        {
            var repo = AppRuntimeServices.Current.PhotosRepository;
            var existingTags = await repo.ListTagsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space);
            var targetTag = existingTags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.OrdinalIgnoreCase))
                ?? await repo.CreateTagAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    item.Space,
                    tagName);

            if (targetTag is null)
            {
                return;
            }

            await repo.AddTagToItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                [item.Id],
                [targetTag.Id]);

            var updatedTags = (item.Tags ?? []).ToList();
            if (!updatedTags.Any(t => t.Id == targetTag.Id))
            {
                updatedTags.Add(targetTag);
            }

            var updatedItem = item with { Tags = updatedTags };
            var idx = FindItemIndex(item);
            if (idx >= 0)
            {
                _items[idx] = updatedItem;
            }

            NewTagInputBox.Text = string.Empty;
            if (CurrentItem is { } cur && cur.Id == item.Id && cur.Space == item.Space)
            {
                RebuildTagsChips(updatedItem);
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
            ShowMetadataStatus(LocalizationService.Current.GetString("PhotosTagAppliedToast"), isError: false);
        }
        catch (Exception ex)
        {
            ShowMetadataStatus(LocalizationService.Current.GetErrorMessage(ex), isError: true);
        }
        finally
        {
            AddTagButton.IsEnabled = true;
        }
    }

    private async Task RemoveTagAsync(PhotoTag tag)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.RemoveTagFromItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                [item.Id],
                [tag.Id]);

            var updatedTags = (item.Tags ?? []).Where(t => t.Id != tag.Id).ToArray();
            var updatedItem = item with { Tags = updatedTags };
            var idx = FindItemIndex(item);
            if (idx >= 0)
            {
                _items[idx] = updatedItem;
            }

            if (CurrentItem is { } cur && cur.Id == item.Id && cur.Space == item.Space)
            {
                RebuildTagsChips(updatedItem);
            }

            LibraryChanged?.Invoke(this, EventArgs.Empty);
            ShowMetadataStatus(LocalizationService.Current.GetString("PhotosTagRemovedToast"), isError: false);
        }
        catch (Exception ex)
        {
            ShowMetadataStatus(LocalizationService.Current.GetErrorMessage(ex), isError: true);
        }
    }

    // ==================== 评分与描述保存 ====================

    private void RatingStar_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
        {
            _pendingRating = Math.Clamp(val, 0, 5);
            UpdateStarButtonsVisual();
        }
    }

    private void UpdateStarButtonsVisual()
    {
        Button[] stars = [StarBtn1, StarBtn2, StarBtn3, StarBtn4, StarBtn5];
        for (var i = 0; i < stars.Length; i++)
        {
            var filled = i < _pendingRating;
            stars[i].Content = filled ? "★" : "☆";
            stars[i].Classes.Set("filled", filled);
        }

        StarClearButton.IsVisible = _pendingRating > 0;
    }

    private async void SaveMetadataButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        SaveMetadataButton.IsEnabled = false;
        MetadataSaveStatusText.IsVisible = false;
        try
        {
            var nextDesc = DescriptionEditorBox.Text ?? string.Empty;
            await AppRuntimeServices.Current.PhotosRepository.UpdateItemMetadataAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Space,
                item.Id,
                description: nextDesc,
                rating: _pendingRating);

            var updatedItem = item with { Description = nextDesc, Rating = _pendingRating };
            var idx = FindItemIndex(item);
            if (idx >= 0)
            {
                _items[idx] = updatedItem;
            }

            ItemUpdated?.Invoke(this, updatedItem);
            LibraryChanged?.Invoke(this, EventArgs.Empty);
            ShowMetadataStatus(LocalizationService.Current.GetString("PhotosMetadataSavedToast"), isError: false);
        }
        catch (Exception ex)
        {
            ShowMetadataStatus(LocalizationService.Current.GetErrorMessage(ex), isError: true);
        }
        finally
        {
            SaveMetadataButton.IsEnabled = true;
        }
    }

    private void ShowMetadataStatus(string message, bool isError)
    {
        MetadataSaveStatusText.Text = message;
        MetadataSaveStatusText.Classes.Set("save-status-ok", !isError);
        MetadataSaveStatusText.Classes.Set("save-status-err", isError);
        MetadataSaveStatusText.IsVisible = true;
    }

    // ==================== 导航与键盘快捷键 ====================

    private void PrevButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0)
        {
            _currentIndex--;
            _ = LoadCurrentAsync(loadOriginal: false);
        }
    }

    private void NextButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentIndex < _items.Count - 1)
        {
            _currentIndex++;
            _ = LoadCurrentAsync(loadOriginal: false);
        }
    }

    private void ShowStatusBanner(string message)
    {
        StatusText.Text = message;
        StatusBannerBorder.IsVisible = true;
    }

    private void HideStatusBanner()
    {
        StatusBannerBorder.IsVisible = false;
        StatusText.Text = string.Empty;
    }

    private void DismissStatusBanner_Click(object? sender, RoutedEventArgs e) => HideStatusBanner();

    private void PhotoPreviewWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        var isEditingText = DescriptionEditorBox.IsFocused || NewTagInputBox.IsFocused;
        if (isEditingText && e.Key != Key.Escape)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.Left)
        {
            PrevButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            NextButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.F5 || (shift && e.Key == Key.Space))
        {
            SlideshowButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            if (_animatedImagePlayer?.IsAnimated == true)
            {
                _animatedImagePlayer.TogglePlayPause();
                e.Handled = true;
            }
            else if (CurrentItem is { } cur && (cur.IsVideo || cur.IsLivePhoto))
            {
                PlayVideoButton_Click(sender, new RoutedEventArgs());
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Delete)
        {
            DeletePhotoButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.I && !ctrl)
        {
            ToggleInfoDrawerButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            _isActualSize = false;
            PreviewImage.Stretch = Stretch.Uniform;
            _zoom = 1.0;
            _imageTranslateTransform.X = 0;
            _imageTranslateTransform.Y = 0;
            UpdateZoomUi();
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            ZoomInButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            ZoomOutButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (_isSlideshowPlaying)
            {
                StopSlideshow(restoreWindowState: true);
            }
            else
            {
                Close();
            }

            e.Handled = true;
        }
    }
}
