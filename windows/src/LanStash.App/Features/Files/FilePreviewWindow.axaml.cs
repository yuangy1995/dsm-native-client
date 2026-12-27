using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Storage;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LanStash.App.Features.Files;

/// <summary>
/// 独立悬浮文件预览与编辑窗：
/// - 图片（含 .jfif/.webp/.heic 回退）：滚轮/快捷键缩放、Fit/100% 切换、拖拽平移、90° 旋转、左右键切图；
/// - PDF：基于 Windows 原生 Windows.Data.Pdf 离线翻页与缩放渲染（零新增 NuGet 依赖）；
/// - Office 文档：纯只读安全预览卡片（支持只读方式在本地应用打开或另存副本，无回写）；
/// - 音视频：受控缓存至 AppPaths.PreviewCacheDirectory（自动容量清理，不泄漏 %TEMP%）；
/// - 文本与代码：支持 Ctrl+E 编辑、Ctrl+S 保存与回读校验提示、JSON/XML 格式化与语法错误提示条、未保存关闭确认。
/// </summary>
public sealed partial class FilePreviewWindow : Window
{
    private const int MaxPreviewTextBytes = 2 * 1024 * 1024;
    private const double MinZoom = 0.25;
    private const double MaxZoom = 6.0;

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly List<FileItem> _items;
    private readonly ScaleTransform _imageScaleTransform = new(1, 1);
    private readonly RotateTransform _imageRotateTransform = new(0);
    private readonly TranslateTransform _imageTranslateTransform = new(0, 0);
    private int _currentIndex;
    private CancellationTokenSource? _loadCts;

    private FilePreviewKind _currentKind = FilePreviewKind.Unsupported;
    private double _imageZoom = 1.0;
    private bool _imageIsActualSize;
    private int _imageRotationDegrees;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panOriginX;
    private double _panOriginY;

    private PdfDocument? _pdfDocument;
    private int _pdfPageIndex;
    private double _pdfZoom = 1.25;

    private string? _cachedLocalPath;
    private string _loadedTextBaseline = string.Empty;
    private bool _isTextDirty;
    private bool _isTextEditMode;
    private bool _isTextWordWrap;
    private bool _allowCloseWithoutPrompt;
    private bool _closingPromptInProgress;

    /// <summary>
    /// 供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。
    /// </summary>
    public FilePreviewWindow()
    {
        _workspace = null;
        _items = [];
        InitializeComponent();
        AttachImageTransformGroup();
    }

    public FilePreviewWindow(ConnectedWorkspaceContext workspace, FileItem item)
        : this(workspace, [item], 0)
    {
    }

    public FilePreviewWindow(ConnectedWorkspaceContext workspace, IReadOnlyList<FileItem> items, int startIndex)
    {
        _workspace = workspace;
        _items = items.Count > 0 ? items.ToList() : [];
        _currentIndex = Math.Clamp(startIndex, 0, Math.Max(0, _items.Count - 1));

        InitializeComponent();
        AttachImageTransformGroup();
        Closing += FilePreviewWindow_Closing;
        Closed += (_, _) =>
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _pdfDocument = null;
        };

        if (_items.Count > 0)
        {
            _ = LoadCurrentItemAsync();
        }
    }

    private FileItem? CurrentItem => _currentIndex >= 0 && _currentIndex < _items.Count ? _items[_currentIndex] : null;

    private async Task LoadCurrentItemAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        var item = CurrentItem;
        if (item is null || _workspace is null)
        {
            return;
        }

        ResetVisualStateForNewItem(item);

        try
        {
            var kind = await ClassifyItemWithSniffingAsync(item, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            _currentKind = kind;
            switch (kind)
            {
                case FilePreviewKind.Image:
                    await LoadImageAsync(item, ct);
                    break;
                case FilePreviewKind.Pdf:
                    await LoadPdfAsync(item, ct);
                    break;
                case FilePreviewKind.OfficeReadOnly:
                    ShowOfficeReadOnlyCard(item);
                    break;
                case FilePreviewKind.Video:
                case FilePreviewKind.Audio:
                    await PrepareMediaAsync(item, kind, ct);
                    break;
                case FilePreviewKind.TextCode:
                    await LoadTextAsync(item, ct);
                    break;
                default:
                    ShowFallbackCard(LocalizationService.Current.GetString("PreviewUnsupportedType"));
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowFallbackCard(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            LoadingPanel.IsVisible = false;
        }
    }

    private void ResetVisualStateForNewItem(FileItem item)
    {
        _pdfDocument = null;
        _pdfPageIndex = 0;
        _pdfZoom = 1.25;
        _cachedLocalPath = null;
        _imageZoom = 1.0;
        _imageIsActualSize = false;
        _imageRotationDegrees = 0;
        _isTextDirty = false;
        _isTextEditMode = false;
        _loadedTextBaseline = string.Empty;

        ApplyImageTransforms();
        UpdateWindowTitle(item);
        DirtyBadge.IsVisible = false;
        SavedStatusBadge.IsVisible = false;
        PreviewNoticeBanner.IsVisible = false;

        ImageToolbarPanel.IsVisible = false;
        PdfToolbarPanel.IsVisible = false;
        TextToolbarPanel.IsVisible = false;

        ImageViewport.IsVisible = false;
        PdfScrollViewer.IsVisible = false;
        OfficeReadOnlyPanel.IsVisible = false;
        MediaPlayerPanel.IsVisible = false;
        TextEditorBox.IsVisible = false;
        FallbackCardPanel.IsVisible = false;
        FallbackOpenExternalButton.IsVisible = false;

        LoadingBar.IsIndeterminate = true;
        LoadingHintText.Text = LocalizationService.Current.GetString("FilesLoadingText");
        LoadingPanel.IsVisible = true;

        PrevFileButton.IsVisible = _currentIndex > 0;
        NextFileButton.IsVisible = _currentIndex < _items.Count - 1;
        FooterSiblingIndexText.Text = _items.Count > 1 ? $"{_currentIndex + 1} / {_items.Count}" : string.Empty;
        FooterInfoText.Text = $"{FilePresentationItem.ResolveKindLabel(item)} · {DisplayFormatters.FormatBytes(item.Size)} · {DisplayFormatters.FormatUnixSeconds(item.Time?.ModifiedTime ?? 0)}";
    }

    private void UpdateWindowTitle(FileItem item)
    {
        var prefix = _isTextDirty ? "* " : string.Empty;
        Title = $"{prefix}{item.Name}";
        PreviewTitleText.Text = $"{prefix}{item.Name}";
    }

    private async Task<FilePreviewKind> ClassifyItemWithSniffingAsync(FileItem item, CancellationToken ct)
    {
        if (!FilePreviewClassifier.RequiresContentSniffing(item.Name) || _workspace is null)
        {
            return FilePreviewClassifier.Classify(item);
        }

        try
        {
            await using var stream = await AppRuntimeServices.Current.FileRepository.OpenDownloadStreamAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                [item.Path],
                "open",
                rangeStart: 0,
                rangeEnd: 1023,
                ct: ct);

            var buffer = new byte[1024];
            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            return FilePreviewClassifier.Classify(item, buffer.AsSpan(0, totalRead));
        }
        catch
        {
            return FilePreviewClassifier.Classify(item);
        }
    }

    // ==================== 图片预览（含 .jfif / 缩放 / 拖拽 / 旋转） ====================

    private async Task LoadImageAsync(FileItem item, CancellationToken ct)
    {
        if (_workspace is null)
        {
            return;
        }

        await using var stream = await AppRuntimeServices.Current.FileRepository.OpenDownloadStreamAsync(
            _workspace.ActiveConnectionProfile,
            _workspace.Capabilities,
            _workspace.Session,
            [item.Path],
            "open",
            ct: ct);

        using var mem = new MemoryStream();
        await stream.CopyToAsync(mem, ct);
        mem.Position = 0;

        Bitmap bitmap;
        try
        {
            bitmap = new Bitmap(mem);
        }
        catch
        {
            // HEIC / 特殊编码图片回退至 NAS 生成的高清缩略图。
            var thumbBytes = await AppRuntimeServices.Current.FileRepository.GetThumbnailAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Path,
                "large",
                ct);
            if (thumbBytes is not { Length: > 0 })
            {
                throw;
            }

            using var thumbMs = new MemoryStream(thumbBytes);
            bitmap = new Bitmap(thumbMs);
        }

        if (ct.IsCancellationRequested)
        {
            bitmap.Dispose();
            return;
        }

        PreviewImage.Source = bitmap;
        PreviewImage.Stretch = Stretch.Uniform;
        ImageViewport.IsVisible = true;
        ImageToolbarPanel.IsVisible = true;
        UpdateImageZoomUi();

        FooterInfoText.Text = $"{bitmap.PixelSize.Width} × {bitmap.PixelSize.Height} · {DisplayFormatters.FormatBytes(item.Size)} · {DisplayFormatters.FormatUnixSeconds(item.Time?.ModifiedTime ?? 0)}";
    }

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

    private void ApplyImageTransforms()
    {
        _imageScaleTransform.ScaleX = _imageZoom;
        _imageScaleTransform.ScaleY = _imageZoom;
        _imageRotateTransform.Angle = _imageRotationDegrees;
        if (_imageZoom <= 1.0 && !_imageIsActualSize)
        {
            _imageTranslateTransform.X = 0;
            _imageTranslateTransform.Y = 0;
        }
    }

    private void UpdateImageZoomUi()
    {
        ApplyImageTransforms();
        ZoomPercentText.Text = $"{Math.Round(_imageZoom * 100):0}%";
        ImageFitToggleButton.Content = LocalizationService.Current.GetString(
            _imageIsActualSize ? "PreviewFitWindowButton.Content" : "PreviewActualSizeButton.Content");
    }

    private void ZoomInButton_Click(object? sender, RoutedEventArgs e)
    {
        _imageZoom = Math.Clamp(_imageZoom * 1.25, MinZoom, MaxZoom);
        UpdateImageZoomUi();
    }

    private void ZoomOutButton_Click(object? sender, RoutedEventArgs e)
    {
        _imageZoom = Math.Clamp(_imageZoom / 1.25, MinZoom, MaxZoom);
        UpdateImageZoomUi();
    }

    private void ImageFitToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _imageIsActualSize = !_imageIsActualSize;
        PreviewImage.Stretch = _imageIsActualSize ? Stretch.None : Stretch.Uniform;
        _imageZoom = 1.0;
        _imageTranslateTransform.X = 0;
        _imageTranslateTransform.Y = 0;
        UpdateImageZoomUi();
    }

    private void RotateImageButton_Click(object? sender, RoutedEventArgs e)
    {
        _imageRotationDegrees = (_imageRotationDegrees + 90) % 360;
        ApplyImageTransforms();
    }

    private void ImageViewport_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!ImageViewport.IsVisible)
        {
            return;
        }

        var factor = e.Delta.Y > 0 ? 1.18 : 1.0 / 1.18;
        _imageZoom = Math.Clamp(_imageZoom * factor, MinZoom, MaxZoom);
        UpdateImageZoomUi();
        e.Handled = true;
    }

    private void ImageViewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ImageViewport.IsVisible || !e.GetCurrentPoint(ImageViewport).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (_imageZoom > 1.01 || _imageIsActualSize)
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

    // ==================== 原生 PDF 离线页面渲染（Windows.Data.Pdf） ====================

    private async Task LoadPdfAsync(FileItem item, CancellationToken ct)
    {
        var cachedPath = await DownloadToPreviewCacheAsync(item, ct);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        _cachedLocalPath = cachedPath;
        try
        {
            var storageFile = await StorageFile.GetFileFromPathAsync(cachedPath);
            _pdfDocument = await PdfDocument.LoadFromFileAsync(storageFile);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (_pdfDocument.PageCount == 0)
            {
                ShowFallbackCard(LocalizationService.Current.GetString("FilesPreviewPdfEmptyError"), allowExternal: true);
                return;
            }

            _pdfPageIndex = 0;
            PdfToolbarPanel.IsVisible = true;
            PdfScrollViewer.IsVisible = true;
            await RenderCurrentPdfPageAsync(ct);
        }
        catch
        {
            ShowFallbackCard(LocalizationService.Current.GetString("FilesPreviewPdfFallbackError"), allowExternal: true);
        }
    }

    private async Task RenderCurrentPdfPageAsync(CancellationToken ct)
    {
        if (_pdfDocument is null || _pdfDocument.PageCount == 0)
        {
            return;
        }

        var totalPages = (int)_pdfDocument.PageCount;
        _pdfPageIndex = Math.Clamp(_pdfPageIndex, 0, totalPages - 1);
        PdfPageIndicatorText.Text = $"{_pdfPageIndex + 1} / {totalPages}";
        PdfPrevPageButton.IsEnabled = _pdfPageIndex > 0;
        PdfNextPageButton.IsEnabled = _pdfPageIndex < totalPages - 1;
        PdfZoomText.Text = $"{Math.Round(_pdfZoom * 100):0}%";

        using var page = _pdfDocument.GetPage((uint)_pdfPageIndex);
        using var randomStream = new InMemoryRandomAccessStream();
        var destWidth = (uint)Math.Clamp(Math.Round(page.Size.Width * _pdfZoom * 1.5), 320, 4200);
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = destWidth,
            BackgroundColor = global::Windows.UI.Color.FromArgb(255, 255, 255, 255),
        };

        await page.RenderToStreamAsync(randomStream, options);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        var byteCount = checked((uint)randomStream.Size);
        using var reader = new DataReader(randomStream.GetInputStreamAt(0));
        await reader.LoadAsync(byteCount);
        var bytes = new byte[byteCount];
        reader.ReadBytes(bytes);

        using var ms = new MemoryStream(bytes);
        var bmp = new Bitmap(ms);
        PdfPageImage.Source = bmp;
        PdfScrollViewer.Offset = new Vector(0, 0);
    }

    private void PdfPrevPageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_pdfDocument is not null && _pdfPageIndex > 0)
        {
            _pdfPageIndex--;
            _ = RenderCurrentPdfPageAsync(_loadCts?.Token ?? CancellationToken.None);
        }
    }

    private void PdfNextPageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_pdfDocument is not null && _pdfPageIndex < (int)_pdfDocument.PageCount - 1)
        {
            _pdfPageIndex++;
            _ = RenderCurrentPdfPageAsync(_loadCts?.Token ?? CancellationToken.None);
        }
    }

    private void PdfZoomInButton_Click(object? sender, RoutedEventArgs e)
    {
        _pdfZoom = Math.Clamp(_pdfZoom + 0.25, 0.5, 3.0);
        _ = RenderCurrentPdfPageAsync(_loadCts?.Token ?? CancellationToken.None);
    }

    private void PdfZoomOutButton_Click(object? sender, RoutedEventArgs e)
    {
        _pdfZoom = Math.Clamp(_pdfZoom - 0.25, 0.5, 3.0);
        _ = RenderCurrentPdfPageAsync(_loadCts?.Token ?? CancellationToken.None);
    }

    // ==================== Office 只读预览卡片（无副本回写） ====================

    private void ShowOfficeReadOnlyCard(FileItem item)
    {
        OfficeFileNameText.Text = item.Name;
        OfficeMetaText.Text = $"{FilePresentationItem.ResolveKindLabel(item)} · {DisplayFormatters.FormatBytes(item.Size)} · {DisplayFormatters.FormatUnixSeconds(item.Time?.ModifiedTime ?? 0)}";
        OfficeReadOnlyPanel.IsVisible = true;
    }

    private async void OfficeOpenReadOnlyButton_Click(object? sender, RoutedEventArgs e)
    {
        var item = CurrentItem;
        if (item is null || _workspace is null)
        {
            return;
        }

        OfficeOpenLocalButton.IsEnabled = false;
        LoadingPanel.IsVisible = true;
        try
        {
            var localPath = await DownloadToPreviewCacheAsync(item, _loadCts?.Token ?? CancellationToken.None);
            _cachedLocalPath = localPath;
            try
            {
                File.SetAttributes(localPath, File.GetAttributes(localPath) | System.IO.FileAttributes.ReadOnly);
            }
            catch
            {
            }

            LaunchExternalFile(localPath);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowNoticeBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            LoadingPanel.IsVisible = false;
            OfficeOpenLocalButton.IsEnabled = true;
        }
    }

    // ==================== 音视频受控缓存与播放 ====================

    private async Task PrepareMediaAsync(FileItem item, FilePreviewKind kind, CancellationToken ct)
    {
        LoadingHintText.Text = LocalizationService.Current.GetString("PreviewCachingVideo");
        var localPath = await DownloadToPreviewCacheAsync(item, ct);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        _cachedLocalPath = localPath;
        MediaTypeIcon.Data = MacIcons.Parse(kind == FilePreviewKind.Audio ? MacIcons.Audio : MacIcons.Play);
        MediaFileNameText.Text = item.Name;
        MediaStatusText.Text = LocalizationService.Current.GetString(
            kind == FilePreviewKind.Audio ? "FilesPreviewAudioReadyHint" : "PreviewVideoReadyHint");
        MediaPlayerPanel.IsVisible = true;
    }

    private async Task<string> DownloadToPreviewCacheAsync(FileItem item, CancellationToken ct)
    {
        if (_workspace is null)
        {
            throw new InvalidOperationException();
        }

        var cacheDir = AppPaths.PreviewCacheDirectory;
        Directory.CreateDirectory(cacheDir);
        var targetPath = BuildDeterministicCachePath(cacheDir, _workspace.Owner.ProfileId, item.Path, item.Name);

        if (!File.Exists(targetPath) || (item.Size > 0 && new FileInfo(targetPath).Length != item.Size))
        {
            if (File.Exists(targetPath))
            {
                try
                {
                    File.SetAttributes(targetPath, System.IO.FileAttributes.Normal);
                }
                catch
                {
                }
            }

            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";
            LoadingBar.IsIndeterminate = item.Size <= 0;
            try
            {
                await using var remoteStream = await AppRuntimeServices.Current.FileRepository.OpenDownloadStreamAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    [item.Path],
                    "open",
                    ct: ct);

                await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[128 * 1024];
                    long copied = 0;
                    int read;
                    while ((read = await remoteStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                        copied += read;
                        if (item.Size > 0)
                        {
                            var pct = Math.Clamp((double)copied / item.Size * 100.0, 0, 100);
                            Dispatcher.UIThread.Post(() =>
                            {
                                LoadingBar.Value = pct;
                                LoadingHintText.Text = $"{DisplayFormatters.FormatBytes(copied)} / {DisplayFormatters.FormatBytes(item.Size)}";
                            });
                        }
                    }

                    await fs.FlushAsync(ct);
                }

                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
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

                throw;
            }
            finally
            {
                // 自动按容量上限清理最旧缓存，防止预览缓存无限增长。
                AppPaths.CleanupPreviewCache();
            }
        }

        return targetPath;
    }

    internal static string BuildDeterministicCachePath(string cacheDirectory, Guid profileId, string keyPath, string fileName)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{profileId:D}:{keyPath}"));
        var hashPrefix = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();
        var safeName = string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(cacheDirectory, $"{hashPrefix}_{safeName}");
    }

    private void PlayExternalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_cachedLocalPath) && File.Exists(_cachedLocalPath))
        {
            LaunchExternalFile(_cachedLocalPath);
        }
    }

    private void LaunchExternalFile(string filePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowNoticeBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
    }

    // ==================== 文本与代码查看 / 编辑器（Ctrl+E / Ctrl+S / 格式化 / 脏状态保护） ====================

    private async Task LoadTextAsync(FileItem item, CancellationToken ct)
    {
        if (_workspace is null)
        {
            return;
        }

        await using var stream = await AppRuntimeServices.Current.FileRepository.OpenDownloadStreamAsync(
            _workspace.ActiveConnectionProfile,
            _workspace.Capabilities,
            _workspace.Session,
            [item.Path],
            "open",
            rangeStart: 0,
            rangeEnd: MaxPreviewTextBytes - 1,
            ct: ct);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var content = await reader.ReadToEndAsync(ct);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        _loadedTextBaseline = content;
        _isTextDirty = false;
        _isTextEditMode = false;

        TextEditorBox.IsReadOnly = true;
        TextEditorBox.Text = content;
        TextEditorBox.IsVisible = true;
        TextToolbarPanel.IsVisible = true;
        FormatDocumentButton.IsVisible = TextDocumentFormatter.CanFormat(item.Name);
        UpdateTextEditorUi();

        if (item.Size > MaxPreviewTextBytes)
        {
            ShowNoticeBanner(LocalizationService.Current.GetString("FilesPreviewTextTruncatedNotice"));
        }
    }

    private void UpdateTextEditorUi()
    {
        var l10n = LocalizationService.Current;
        TextEditorBox.IsReadOnly = !_isTextEditMode;
        TextEditorBox.TextWrapping = _isTextWordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        ToggleEditTextButton.Content = l10n.GetString(
            _isTextEditMode ? "FilesPreviewReadOnlyModeButton" : "FilesPreviewEditTextButton");
        ToggleEditTextButton.Classes.Set("active", _isTextEditMode);
        WordWrapToggleButton.Classes.Set("active", _isTextWordWrap);
        SaveTextButton.IsVisible = _isTextEditMode;
        SaveTextButton.IsEnabled = _isTextDirty;
        DirtyBadge.IsVisible = _isTextDirty;
        if (CurrentItem is { } item)
        {
            UpdateWindowTitle(item);
        }
    }

    private void WordWrapToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _isTextWordWrap = !_isTextWordWrap;
        UpdateTextEditorUi();
    }

    private void ToggleEditTextButton_Click(object? sender, RoutedEventArgs e)
    {
        _isTextEditMode = !_isTextEditMode;
        UpdateTextEditorUi();
        if (_isTextEditMode)
        {
            TextEditorBox.Focus();
        }
    }

    private void TextEditorBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!TextEditorBox.IsVisible)
        {
            return;
        }

        var current = TextEditorBox.Text ?? string.Empty;
        _isTextDirty = !string.Equals(current, _loadedTextBaseline, StringComparison.Ordinal);
        SavedStatusBadge.IsVisible = false;
        DirtyBadge.IsVisible = _isTextDirty;
        SaveTextButton.IsEnabled = _isTextDirty;
        if (CurrentItem is { } item)
        {
            UpdateWindowTitle(item);
        }
    }

    private void FormatDocumentButton_Click(object? sender, RoutedEventArgs e)
    {
        if (CurrentItem is not { } item)
        {
            return;
        }

        var result = TextDocumentFormatter.TryFormatByFileName(item.Name, TextEditorBox.Text ?? string.Empty);
        if (!result.Success || result.FormattedText is null)
        {
            var reason = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? LocalizationService.Current.GetString("FilesPreviewFormatSyntaxError")
                : LocalizationService.Current.Format("FilesPreviewFormatErrorDetail", result.ErrorMessage);
            ShowNoticeBanner(reason);
            return;
        }

        PreviewNoticeBanner.IsVisible = false;
        if (!_isTextEditMode)
        {
            _isTextEditMode = true;
        }

        TextEditorBox.Text = result.FormattedText;
        UpdateTextEditorUi();
    }

    private async void SaveTextButton_Click(object? sender, RoutedEventArgs e) =>
        await SaveCurrentTextAsync();

    private async Task<bool> SaveCurrentTextAsync()
    {
        if (_workspace is null || CurrentItem is not { } item || !_isTextEditMode)
        {
            return false;
        }

        SaveTextButton.IsEnabled = false;
        PreviewNoticeBanner.IsVisible = false;
        try
        {
            var text = TextEditorBox.Text ?? string.Empty;
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
            var previousSize = item.Size;
            var previousModifiedTime = item.Time?.ModifiedTime ?? 0;

            using var ms = new MemoryStream(bytes);
            var parent = FileBrowserController.GetParentPath(item.Path);
            var uploadResult = await AppRuntimeServices.Current.FileRepository.UploadFileAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                parent,
                item.Name,
                ms,
                overwrite: "true");

            // 回读文件信息；非 ConfirmedSuccess 时必须核验大小与修改时间确实已更新，绝不因旧文件原本存在而误报已保存。
            FileItem? landed = null;
            try
            {
                var info = await AppRuntimeServices.Current.FileRepository.GetInfoAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    [item.Path]);
                landed = info.FirstOrDefault(i => string.Equals(i.Path, item.Path, StringComparison.Ordinal));
            }
            catch
            {
                landed = null;
            }

            var verifiedByReadback = landed is not null &&
                                     !landed.IsDirectory &&
                                     landed.Size == bytes.Length &&
                                     (bytes.Length != previousSize || (landed.Time?.ModifiedTime ?? 0) > previousModifiedTime);

            if (uploadResult.Status != MutationResultStatus.ConfirmedSuccess &&
                !(uploadResult.Status == MutationResultStatus.SubmittedButUnverified && verifiedByReadback))
            {
                var errorKey = uploadResult.Status switch
                {
                    MutationResultStatus.PermissionDenied => "ErrorPermissionDenied",
                    MutationResultStatus.SubmittedButUnverified => "FilesOperationPartialToast",
                    _ => "FilesPreviewSaveFailedError",
                };
                ShowNoticeBanner(LocalizationService.Current.GetString(errorKey));
                _isTextDirty = true;
                UpdateTextEditorUi();
                return false;
            }

            if (landed is not null && _currentIndex >= 0 && _currentIndex < _items.Count)
            {
                _items[_currentIndex] = landed;
            }

            _loadedTextBaseline = text;
            _isTextDirty = false;
            DirtyBadge.IsVisible = false;
            SavedStatusBadge.IsVisible = true;
            UpdateTextEditorUi();
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("FilesPreviewSavedToast"),
                ToastKind.Success);
            return true;
        }
        catch (Exception ex)
        {
            ShowNoticeBanner(LocalizationService.Current.GetErrorMessage(ex));
            SaveTextButton.IsEnabled = true;
            return false;
        }
    }

    // ==================== 另存副本、翻页、关闭保护与键盘快捷键 ====================

    private async void SaveCopyButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || CurrentItem is not { } item)
        {
            return;
        }

        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = item.Name,
        });
        var localPath = target?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            var controller = new FileBrowserController(
                AppRuntimeServices.Current.FileRepository,
                AppRuntimeServices.Current.TransferCenter,
                AppRuntimeServices.Current.RecentFiles);
            await controller.DownloadToFileAsync(_workspace, [item], localPath);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("ToastDownloadCompleted"),
                ToastKind.Success,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (Exception ex)
        {
            ShowNoticeBanner(LocalizationService.Current.GetErrorMessage(ex));
        }
    }

    private async void PrevFileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentIndex <= 0 || !await ConfirmDiscardDirtyTextIfNeededAsync())
        {
            return;
        }

        _currentIndex--;
        await LoadCurrentItemAsync();
    }

    private async void NextFileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentIndex >= _items.Count - 1 || !await ConfirmDiscardDirtyTextIfNeededAsync())
        {
            return;
        }

        _currentIndex++;
        await LoadCurrentItemAsync();
    }

    private async Task<bool> ConfirmDiscardDirtyTextIfNeededAsync()
    {
        if (!_isTextDirty)
        {
            return true;
        }

        var l10n = LocalizationService.Current;
        var choice = await DialogHelper.ShowThreeChoiceAsync(
            this,
            l10n.GetString("FilesPreviewUnsavedCloseTitle"),
            l10n.GetString("FilesPreviewUnsavedCloseMessage"),
            l10n.GetString("PreviewSaveButton.Content"),
            l10n.GetString("FilesPreviewDiscardChangesButton"),
            l10n.GetString("ActionCancel"));

        if (choice == ThreeChoiceResult.Cancel)
        {
            return false;
        }

        if (choice == ThreeChoiceResult.Primary)
        {
            return await SaveCurrentTextAsync();
        }

        _isTextDirty = false;
        return true;
    }

    private async void FilePreviewWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowCloseWithoutPrompt || !_isTextDirty)
        {
            return;
        }

        e.Cancel = true;
        if (_closingPromptInProgress)
        {
            return;
        }

        _closingPromptInProgress = true;
        try
        {
            if (await ConfirmDiscardDirtyTextIfNeededAsync())
            {
                _allowCloseWithoutPrompt = true;
                Close();
            }
        }
        finally
        {
            _closingPromptInProgress = false;
        }
    }

    private void PreviewWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var isTypingInText = TextEditorBox.IsVisible && _isTextEditMode && TextEditorBox.IsFocused;

        if (ctrl && e.Key == Key.S && TextEditorBox.IsVisible)
        {
            if (_isTextEditMode && _isTextDirty)
            {
                _ = SaveCurrentTextAsync();
            }

            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.E && TextEditorBox.IsVisible)
        {
            ToggleEditTextButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            if (_currentKind == FilePreviewKind.Image) ZoomInButton_Click(sender, new RoutedEventArgs());
            else if (_currentKind == FilePreviewKind.Pdf) PdfZoomInButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            if (_currentKind == FilePreviewKind.Image) ZoomOutButton_Click(sender, new RoutedEventArgs());
            else if (_currentKind == FilePreviewKind.Pdf) PdfZoomOutButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (!isTypingInText && e.Key == Key.Left && PrevFileButton.IsVisible)
        {
            PrevFileButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (!isTypingInText && e.Key == Key.Right && NextFileButton.IsVisible)
        {
            NextFileButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (!isTypingInText && _currentKind == FilePreviewKind.Pdf && e.Key == Key.PageUp)
        {
            PdfPrevPageButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (!isTypingInText && _currentKind == FilePreviewKind.Pdf && e.Key == Key.PageDown)
        {
            PdfNextPageButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void ShowFallbackCard(string message, bool allowExternal = false)
    {
        StatusMessageText.Text = message;
        FallbackOpenExternalButton.IsVisible = allowExternal && !string.IsNullOrWhiteSpace(_cachedLocalPath);
        FallbackCardPanel.IsVisible = true;
    }

    private void ShowNoticeBanner(string message)
    {
        PreviewNoticeText.Text = message;
        PreviewNoticeBanner.IsVisible = true;
    }

    private void DismissNoticeBanner_Click(object? sender, RoutedEventArgs e) =>
        PreviewNoticeBanner.IsVisible = false;
}
