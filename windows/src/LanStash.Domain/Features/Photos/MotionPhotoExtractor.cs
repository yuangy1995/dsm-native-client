using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LanStash.Domain.Features.Photos;

/// <summary>
/// 单文件动态照片（Google / Pixel / 小米 / 三星 / 华为 / OPPO / vivo Motion Photo）内嵌 MP4 提取器：
/// - 支持 Google Motion Photo v2 XMP（Item:Semantic="MotionPhoto" + Item:Length）；
/// - 支持 Google Legacy MicroVideo XMP（GCamera:MicroVideoOffset）；
/// - 支持三星 MotionPhoto_Data 尾段标记；
/// - 兜底扫描 JPEG EOI（0xFF 0xD9）之后的标准 ISO BMFF ftyp 视频头。
/// </summary>
public static partial class MotionPhotoExtractor
{
    private const int MinVideoBytes = 1024;
    private const int MaxVideoBytes = 32 * 1024 * 1024;
    private static readonly byte[] SamsungMarker = Encoding.ASCII.GetBytes("MotionPhoto_Data");
    private static readonly byte[] FtypTag = "ftyp"u8.ToArray();

    /// <summary>尝试从单文件动态照片原件字节中提取内嵌 MP4 字节；若不含内嵌视频返回 null。</summary>
    public static byte[]? TryExtractEmbeddedMp4(ReadOnlySpan<byte> imageBytes)
    {
        if (imageBytes.Length < MinVideoBytes + 64)
        {
            return null;
        }

        // 1. 解析前 256 KiB 中的 XMP 元数据（Motion Photo v2 / MicroVideo v1）
        var xmpScanLen = Math.Min(imageBytes.Length, 256 * 1024);
        var xmpText = Encoding.Latin1.GetString(imageBytes[..xmpScanLen]);

        if (TryExtractFromXmpOffset(imageBytes, xmpText, out var xmpVideo))
        {
            return xmpVideo;
        }

        // 2. 三星 MotionPhoto_Data 标记
        var samsungIdx = imageBytes.IndexOf(SamsungMarker);
        if (samsungIdx > 0)
        {
            var start = samsungIdx + SamsungMarker.Length;
            if (TrySliceValidMp4(imageBytes, start, out var samsungVideo))
            {
                return samsungVideo;
            }
        }

        // 3. 兜底扫描 JPEG EOI (FF D9) 之后的 ISO BMFF ftyp 盒子
        if (imageBytes.Length >= 4 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8)
        {
            var searchStart = FindLastJpegEoiBeforeMp4(imageBytes);
            if (searchStart > 0 && TryFindFtypStart(imageBytes, searchStart, out var mp4Start) &&
                TrySliceValidMp4(imageBytes, mp4Start, out var scannedVideo))
            {
                return scannedVideo;
            }
        }

        return null;
    }

    private static bool TryExtractFromXmpOffset(ReadOnlySpan<byte> imageBytes, string xmpText, out byte[]? videoBytes)
    {
        videoBytes = null;

        // Google Legacy: GCamera:MicroVideoOffset="123456"
        var legacyMatch = MicroVideoOffsetRegex().Match(xmpText);
        if (legacyMatch.Success &&
            int.TryParse(legacyMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offsetFromEnd) &&
            offsetFromEnd >= MinVideoBytes && offsetFromEnd < imageBytes.Length)
        {
            var start = imageBytes.Length - offsetFromEnd;
            if (TrySliceValidMp4(imageBytes, start, out videoBytes))
            {
                return true;
            }
        }

        // Google Motion Photo v2: Container:Directory 中 Item:Semantic=MotionPhoto 对应的 Item:Length 数值
        var v2Match = MotionPhotoItemLengthRegex().Match(xmpText);
        if (!v2Match.Success)
        {
            v2Match = MotionPhotoItemLengthReversedRegex().Match(xmpText);
        }

        if (v2Match.Success &&
            int.TryParse(v2Match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) &&
            length >= MinVideoBytes && length < imageBytes.Length)
        {
            var start = imageBytes.Length - length;
            if (TrySliceValidMp4(imageBytes, start, out videoBytes))
            {
                return true;
            }
        }

        return false;
    }

    private static int FindLastJpegEoiBeforeMp4(ReadOnlySpan<byte> bytes)
    {
        // 从 JPEG SOI 之后查找每个 EOI (0xFF 0xD9)，选取其后紧邻合法 ISO BMFF ftyp 盒子的最后一个 EOI，
        // 既兼容小于 4 KiB 的测试小图，又避开 EXIF 内嵌缩略图中的 EOI 干扰。
        var lastMatch = 0;
        for (var i = 2; i < bytes.Length - 16; i++)
        {
            if (bytes[i] == 0xFF && bytes[i + 1] == 0xD9)
            {
                var afterEoi = i + 2;
                if (TryFindFtypStart(bytes, afterEoi, out var ftypStart) && ftypStart - afterEoi <= 128)
                {
                    lastMatch = afterEoi;
                }
            }
        }

        return lastMatch;
    }

    private static bool TryFindFtypStart(ReadOnlySpan<byte> bytes, int searchFrom, out int mp4Start)
    {
        mp4Start = -1;
        var pos = searchFrom;
        while (pos >= 0 && pos + 12 < bytes.Length)
        {
            var rel = bytes[pos..].IndexOf(FtypTag);
            if (rel < 0)
            {
                return false;
            }

            var ftypIdx = pos + rel;
            var boxStart = ftypIdx - 4;
            if (boxStart >= searchFrom && IsValidFtypBox(bytes[boxStart..]))
            {
                mp4Start = boxStart;
                return true;
            }

            pos = ftypIdx + 4;
        }

        return false;
    }

    private static bool TrySliceValidMp4(ReadOnlySpan<byte> imageBytes, int start, out byte[]? videoBytes)
    {
        videoBytes = null;
        if (start <= 0 || start >= imageBytes.Length)
        {
            return false;
        }

        var len = imageBytes.Length - start;
        if (len < MinVideoBytes || len > MaxVideoBytes)
        {
            return false;
        }

        var slice = imageBytes[start..];
        if (!IsValidFtypBox(slice))
        {
            return false;
        }

        videoBytes = slice.ToArray();
        return true;
    }

    private static bool IsValidFtypBox(ReadOnlySpan<byte> slice)
    {
        if (slice.Length < 12)
        {
            return false;
        }

        var boxSize = BinaryPrimitives.ReadUInt32BigEndian(slice[..4]);
        if (boxSize < 16 || boxSize > 256 || boxSize > (uint)slice.Length)
        {
            return false;
        }

        return slice[4] == (byte)'f' &&
               slice[5] == (byte)'t' &&
               slice[6] == (byte)'y' &&
               slice[7] == (byte)'p';
    }

    [GeneratedRegex(@"MicroVideoOffset\s*=\s*""(\d+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MicroVideoOffsetRegex();

    [GeneratedRegex(@"Semantic\s*=\s*""MotionPhoto""[^>]{0,200}?Length\s*=\s*""(\d+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MotionPhotoItemLengthRegex();

    [GeneratedRegex(@"Length\s*=\s*""(\d+)""[^>]{0,200}?Semantic\s*=\s*""MotionPhoto""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MotionPhotoItemLengthReversedRegex();
}
