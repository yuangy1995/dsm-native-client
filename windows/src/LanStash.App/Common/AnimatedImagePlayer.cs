using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace LanStash.App.Common;

/// <summary>
/// 指示本机图像编解码器（如 Windows HEIF / RAW 图像扩展）缺失或不支持当前容器编码，
/// 供预览窗自动降级至 NAS 服务端转换预览或展示明确指引，而非报泛化的“未知错误”。
/// </summary>
public sealed class UnsupportedImageCodecException : Exception
{
    public string FileExtension { get; }

    public UnsupportedImageCodecException(string? fileExtension, Exception? innerException = null)
        : base($"Image codec unavailable for '{fileExtension ?? string.Empty}'.", innerException)
    {
        FileExtension = fileExtension ?? string.Empty;
    }
}

/// <summary>
/// 解码后的单帧或多帧图像载荷（支持动态 GIF / 动态 WebP 逐帧合成与 HEIC/HEIF/JFIF 原生 WIC 回退解码）。
/// </summary>
public sealed class DecodedImageAsset : IDisposable
{
    public IReadOnlyList<Bitmap> Frames { get; }
    public IReadOnlyList<TimeSpan> FrameDelays { get; }
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public bool IsAnimated => Frames.Count > 1;
    public Bitmap PrimaryFrame => Frames[0];

    public DecodedImageAsset(IReadOnlyList<Bitmap> frames, IReadOnlyList<TimeSpan> frameDelays, int pixelWidth, int pixelHeight)
    {
        Frames = frames;
        FrameDelays = frameDelays;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
    }

    public void Dispose()
    {
        foreach (var frame in Frames)
        {
            frame.Dispose();
        }
    }
}

/// <summary>
/// 基于 Windows 原生 WIC（Windows.Graphics.Imaging.BitmapDecoder）与 Avalonia Bitmap 的统一图像/动图解码器：
/// - 自动识别 GIF / 动态 WebP 多帧文件并按 GIF 规范执行画布 Alpha 合成与 Disposal（Keep / RestoreBackground / RestorePrevious）；
/// - 限制最大帧数与解码像素内存上限（防止超大图 OOM）；
/// - 普通静态图优先走 Avalonia 快速路径，HEIC / HEIF / 特殊编码自动走 WIC 硬件编解码回退。
/// </summary>
public static class AnimatedImageDecoder
{
    private const int MaxDecodedFrames = 200;
    private const int MaxImageDimension = 16384;
    private const long MaxSingleFrameBytes = 96L * 1024 * 1024;
    private const long MaxTotalDecodedBytes = 96L * 1024 * 1024;

    public static bool MightBeAnimated(string? fileName, ReadOnlySpan<byte> headerBytes)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty);
        if (string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".webp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (headerBytes.Length >= 6 &&
            headerBytes[0] == (byte)'G' && headerBytes[1] == (byte)'I' && headerBytes[2] == (byte)'F')
        {
            return true;
        }

        if (headerBytes.Length >= 12 &&
            headerBytes[0] == (byte)'R' && headerBytes[1] == (byte)'I' &&
            headerBytes[2] == (byte)'F' && headerBytes[3] == (byte)'F' &&
            headerBytes[8] == (byte)'W' && headerBytes[9] == (byte)'E' &&
            headerBytes[10] == (byte)'B' && headerBytes[11] == (byte)'P')
        {
            return true;
        }

        return false;
    }

    private static readonly HashSet<string> WicExtensionDependentFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        ".heic", ".heif", ".hif", ".avif", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef",
    };

    private static bool IsCodecUnavailableHResult(int hr) =>
        hr == unchecked((int)0x88982F50) || // WINCODEC_ERR_COMPONENTNOTFOUND
        hr == unchecked((int)0x88982F61) || // WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT
        hr == unchecked((int)0x88982F8B) || // WINCODEC_ERR_IMAGEFORMATNOTSUPPORTED
        hr == unchecked((int)0x88982F07);   // WINCODEC_ERR_WRONGSTATE

    public static bool MightRequireSystemCodec(string? fileName, ReadOnlySpan<byte> headerBytes)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty);
        if (!string.IsNullOrEmpty(ext) && WicExtensionDependentFormats.Contains(ext))
        {
            return true;
        }

        if (headerBytes.Length >= 12 &&
            headerBytes[4] == (byte)'f' && headerBytes[5] == (byte)'t' &&
            headerBytes[6] == (byte)'y' && headerBytes[7] == (byte)'p')
        {
            var brand = System.Text.Encoding.ASCII.GetString(headerBytes.Slice(8, 4));
            if (brand is "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1" or "avif" or "avis")
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<DecodedImageAsset> DecodeAsync(byte[] rawBytes, string? fileName = null, CancellationToken ct = default)
    {
        if (rawBytes is null || rawBytes.Length == 0)
        {
            throw new InvalidDataException("Empty image payload.");
        }

        var header = rawBytes.AsSpan(0, Math.Min(16, rawBytes.Length));
        var checkAnimated = MightBeAnimated(fileName, header);
        var requiresSystemCodec = MightRequireSystemCodec(fileName, header);
        if (checkAnimated)
        {
            try
            {
                var animated = await TryDecodeWithWicAsync(rawBytes, ct).ConfigureAwait(false);
                if (animated is not null)
                {
                    return animated;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // WIC 无法解析动态帧时回退单帧解码。
            }
        }

        try
        {
            using var ms = new MemoryStream(rawBytes, writable: false);
            var bmp = new Bitmap(ms);
            return new DecodedImageAsset([bmp], [TimeSpan.Zero], bmp.PixelSize.Width, bmp.PixelSize.Height);
        }
        catch (Exception primaryEx)
        {
            // HEIC / HEIF / 特殊色彩空间图片回退 Windows 原生 WIC 解码。
            try
            {
                var wic = await TryDecodeWithWicAsync(rawBytes, ct).ConfigureAwait(false);
                if (wic is not null)
                {
                    return wic;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (COMException comEx) when (IsCodecUnavailableHResult(comEx.HResult) || requiresSystemCodec)
            {
                throw new UnsupportedImageCodecException(Path.GetExtension(fileName ?? string.Empty), comEx);
            }
            catch (Exception wicEx) when (requiresSystemCodec)
            {
                throw new UnsupportedImageCodecException(Path.GetExtension(fileName ?? string.Empty), wicEx);
            }

            if (requiresSystemCodec)
            {
                throw new UnsupportedImageCodecException(Path.GetExtension(fileName ?? string.Empty), primaryEx);
            }

            throw;
        }
    }

    private static async Task<DecodedImageAsset?> TryDecodeWithWicAsync(byte[] rawBytes, CancellationToken ct)
    {
        using var randomStream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(randomStream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(rawBytes);
            await writer.StoreAsync().AsTask(ct).ConfigureAwait(false);
            writer.DetachStream();
        }

        randomStream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(randomStream).AsTask(ct).ConfigureAwait(false);
        var frameCount = (int)Math.Min(decoder.FrameCount, MaxDecodedFrames);
        if (frameCount <= 0)
        {
            return null;
        }

        var canvasWidth = (int)decoder.PixelWidth;
        var canvasHeight = (int)decoder.PixelHeight;
        var isGif = decoder.DecoderInformation?.CodecId == BitmapDecoder.GifDecoderId;

        if (isGif)
        {
            try
            {
                var props = await decoder.BitmapContainerProperties
                    .GetPropertiesAsync(["/logscrdesc/Width", "/logscrdesc/Height"])
                    .AsTask(ct).ConfigureAwait(false);
                if (props.TryGetValue("/logscrdesc/Width", out var wVal) && wVal.Value is ushort lw && lw > 0)
                {
                    canvasWidth = lw;
                }

                if (props.TryGetValue("/logscrdesc/Height", out var hVal) && hVal.Value is ushort lh && lh > 0)
                {
                    canvasHeight = lh;
                }
            }
            catch
            {
            }
        }

        if (canvasWidth <= 0 || canvasHeight <= 0 ||
            canvasWidth > MaxImageDimension || canvasHeight > MaxImageDimension)
        {
            return null;
        }

        if (frameCount == 1)
        {
            var w = (int)decoder.OrientedPixelWidth;
            var h = (int)decoder.OrientedPixelHeight;
            if (w <= 0 || h <= 0 || w > MaxImageDimension || h > MaxImageDimension ||
                (long)w * h * 4L > MaxSingleFrameBytes)
            {
                return null;
            }

            var pixelProvider = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);
            var pixels = pixelProvider.DetachPixelData();
            var singleBitmap = CreateWriteableBitmapFromBgra(pixels, w, h);
            return new DecodedImageAsset([singleBitmap], [TimeSpan.Zero], w, h);
        }

        var bytesPerFrame = (long)canvasWidth * canvasHeight * 4L;
        if (bytesPerFrame <= 0 || bytesPerFrame > MaxTotalDecodedBytes)
        {
            return null;
        }

        var allowedFrames = (int)Math.Min(frameCount, Math.Max(1L, MaxTotalDecodedBytes / bytesPerFrame));
        var canvas = new byte[checked((int)bytesPerFrame)];
        byte[]? previousCanvas = null;
        var frames = new List<Bitmap>(allowedFrames);
        var delays = new List<TimeSpan>(allowedFrames);

        try
        {
            for (var i = 0; i < allowedFrames; i++)
            {
                ct.ThrowIfCancellationRequested();
                var frame = await decoder.GetFrameAsync((uint)i).AsTask(ct).ConfigureAwait(false);
                var frameWidth = (int)frame.PixelWidth;
                var frameHeight = (int)frame.PixelHeight;
                var left = 0;
                var top = 0;
                var delayMs = 100;
                var disposal = 0;

                if (isGif)
                {
                    try
                    {
                        var meta = await frame.BitmapProperties
                            .GetPropertiesAsync(["/imgdesc/Left", "/imgdesc/Top", "/grctlext/Delay", "/grctlext/Disposal"])
                            .AsTask(ct).ConfigureAwait(false);
                        if (meta.TryGetValue("/imgdesc/Left", out var lObj) && lObj.Value is ushort l) left = l;
                        if (meta.TryGetValue("/imgdesc/Top", out var tObj) && tObj.Value is ushort t) top = t;
                        if (meta.TryGetValue("/grctlext/Delay", out var dObj) && dObj.Value is ushort ticks)
                        {
                            delayMs = ticks < 2 ? 100 : ticks * 10;
                        }

                        if (meta.TryGetValue("/grctlext/Disposal", out var dispObj) && dispObj.Value is byte disp)
                        {
                            disposal = disp;
                        }
                    }
                    catch
                    {
                    }
                }
                else
                {
                    // 非 GIF 多帧（如动态 WebP）尝试读取通用帧延迟元数据，缺失时按 100ms 播放。
                    delayMs = 100;
                }

                var dataProvider = await frame.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    new BitmapTransform(),
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);
                var framePixels = dataProvider.DetachPixelData();

                if (disposal == 3)
                {
                    previousCanvas ??= new byte[canvas.Length];
                    System.Buffer.BlockCopy(canvas, 0, previousCanvas, 0, canvas.Length);
                }

                if (i == 0 || !isGif)
                {
                    Array.Clear(canvas);
                }

                CompositePremultipliedBgra(canvas, canvasWidth, canvasHeight, framePixels, frameWidth, frameHeight, left, top);
                frames.Add(CreateWriteableBitmapFromBgra(canvas, canvasWidth, canvasHeight));
                delays.Add(TimeSpan.FromMilliseconds(Math.Clamp(delayMs, 20, 5000)));

                if (isGif)
                {
                    if (disposal == 2)
                    {
                        ClearRect(canvas, canvasWidth, canvasHeight, left, top, frameWidth, frameHeight);
                    }
                    else if (disposal == 3 && previousCanvas is not null)
                    {
                        System.Buffer.BlockCopy(previousCanvas, 0, canvas, 0, canvas.Length);
                    }
                }
            }

            return new DecodedImageAsset(frames, delays, canvasWidth, canvasHeight);
        }
        catch
        {
            foreach (var bmp in frames)
            {
                bmp.Dispose();
            }

            throw;
        }
    }

    private static void CompositePremultipliedBgra(
        byte[] dst,
        int dstW,
        int dstH,
        byte[] src,
        int srcW,
        int srcH,
        int offsetX,
        int offsetY)
    {
        var maxY = Math.Min(srcH, dstH - offsetY);
        var maxX = Math.Min(srcW, dstW - offsetX);
        for (var y = 0; y < maxY; y++)
        {
            var dy = offsetY + y;
            if (dy < 0) continue;
            var srcRow = y * srcW * 4;
            var dstRow = dy * dstW * 4;
            for (var x = 0; x < maxX; x++)
            {
                var dx = offsetX + x;
                if (dx < 0) continue;
                var si = srcRow + x * 4;
                var di = dstRow + dx * 4;
                var sa = src[si + 3];
                if (sa == 0)
                {
                    continue;
                }

                if (sa == 255)
                {
                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                    dst[di + 3] = 255;
                    continue;
                }

                var invA = 255 - sa;
                dst[di] = (byte)Math.Min(255, src[si] + ((dst[di] * invA + 127) / 255));
                dst[di + 1] = (byte)Math.Min(255, src[si + 1] + ((dst[di + 1] * invA + 127) / 255));
                dst[di + 2] = (byte)Math.Min(255, src[si + 2] + ((dst[di + 2] * invA + 127) / 255));
                dst[di + 3] = (byte)Math.Min(255, sa + ((dst[di + 3] * invA + 127) / 255));
            }
        }
    }

    private static void ClearRect(byte[] dst, int dstW, int dstH, int offsetX, int offsetY, int width, int height)
    {
        var startY = Math.Max(0, offsetY);
        var endY = Math.Min(dstH, offsetY + height);
        var startX = Math.Max(0, offsetX);
        var endX = Math.Min(dstW, offsetX + width);
        if (startX >= endX || startY >= endY)
        {
            return;
        }

        var rowBytes = (endX - startX) * 4;
        for (var y = startY; y < endY; y++)
        {
            Array.Clear(dst, (y * dstW + startX) * 4, rowBytes);
        }
    }

    private static WriteableBitmap CreateWriteableBitmapFromBgra(byte[] bgraPixels, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var srcStride = checked(width * 4);
        var requiredBytes = checked((long)srcStride * height);
        if (bgraPixels.Length < requiredBytes)
        {
            throw new InvalidOperationException("Decoded pixel buffer is smaller than expected dimensions.");
        }

        var bmp = new WriteableBitmap(
            new PixelSize(width, height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);
        try
        {
            using var locked = bmp.Lock();
            var copyRowBytes = Math.Min(srcStride, locked.RowBytes);
            if (copyRowBytes <= 0)
            {
                throw new InvalidOperationException("Invalid bitmap row stride.");
            }

            if (locked.RowBytes == srcStride)
            {
                Marshal.Copy(bgraPixels, 0, locked.Address, checked((int)requiredBytes));
            }
            else
            {
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(bgraPixels, y * srcStride, locked.Address + y * locked.RowBytes, copyRowBytes);
                }
            }

            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }
}

/// <summary>
/// 动图逐帧播放调度器：驱动 Avalonia Image 显示动态 GIF / WebP 并支持暂停、继续与安全释放。
/// </summary>
public sealed class AnimatedImagePlayer : IDisposable
{
    private readonly Avalonia.Controls.Image _targetImage;
    private readonly DispatcherTimer _timer;
    private DecodedImageAsset? _asset;
    private int _frameIndex;
    private bool _isPlaying;

    public bool IsAnimated => _asset?.IsAnimated == true;
    public bool IsPlaying => _isPlaying;
    public int FrameCount => _asset?.Frames.Count ?? 0;

    public event EventHandler? PlaybackStateChanged;

    public AnimatedImagePlayer(Avalonia.Controls.Image targetImage)
    {
        _targetImage = targetImage;
        _timer = new DispatcherTimer();
        _timer.Tick += Timer_Tick;
    }

    public void SetAsset(DecodedImageAsset? asset, bool autoPlay = true)
    {
        StopAndDisposeAsset();
        _asset = asset;
        _frameIndex = 0;

        if (asset is null)
        {
            _targetImage.Source = null;
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _targetImage.Source = asset.PrimaryFrame;
        if (asset.IsAnimated && autoPlay)
        {
            Play();
        }
        else
        {
            _isPlaying = false;
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Play()
    {
        if (_asset is null || !_asset.IsAnimated)
        {
            return;
        }

        _isPlaying = true;
        _timer.Interval = _asset.FrameDelays[_frameIndex];
        _timer.Start();
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        _timer.Stop();
        if (_isPlaying)
        {
            _isPlaying = false;
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void TogglePlayPause()
    {
        if (_isPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_asset is null || !_asset.IsAnimated || !_isPlaying)
        {
            _timer.Stop();
            return;
        }

        _frameIndex = (_frameIndex + 1) % _asset.Frames.Count;
        _targetImage.Source = _asset.Frames[_frameIndex];
        _timer.Interval = _asset.FrameDelays[_frameIndex];
    }

    public void StopAndDisposeAsset()
    {
        _timer.Stop();
        _isPlaying = false;
        _targetImage.Source = null;
        _asset?.Dispose();
        _asset = null;
        _frameIndex = 0;
    }

    public void Dispose()
    {
        _timer.Tick -= Timer_Tick;
        StopAndDisposeAsset();
    }
}
