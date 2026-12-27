using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LanStash.Domain.Features.Files;

/// <summary>
/// 文件预览类型分类，对齐 macOS FilePreviewView 与五端只读 Office 预览策略。
/// </summary>
public enum FilePreviewKind
{
    Image,
    Video,
    Audio,
    Pdf,
    OfficeReadOnly,
    TextCode,
    Archive,
    Unsupported,
}

/// <summary>
/// 统一文件预览分类器：支持 JFIF/HEIC/HEIF/WebP 图片、.ts 内容嗅探（区分 MPEG-TS 视频与 TypeScript 文本）、
/// 只读 Office 预览、代码与文本、归档及音视频。
/// </summary>
public static class FilePreviewClassifier
{
    public const int TextPreviewByteLimit = 512 * 1024;
    public const long DocumentPreviewByteLimit = 128L * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".heif", ".hif", ".webp",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".mkv", ".webm", ".mpeg", ".mpg", ".flv", ".3gp", ".mts", ".m2ts",
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma",
    };

    private static readonly HashSet<string> OfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".iso",
    };

    private static readonly HashSet<string> TextCodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".geojson", ".xml", ".yaml", ".yml", ".log", ".csv", ".tsv",
        ".swift", ".kt", ".kts", ".java", ".cs", ".js", ".tsx", ".jsx", ".html", ".css",
        ".py", ".rb", ".go", ".rs", ".sh", ".zsh", ".ps1", ".ini", ".conf", ".toml",
    };

    /// <summary>
    /// 按文件条目与可选文件头字节分类；对 .ts 扩展名执行 MPEG-TS 同步字节嗅探。
    /// </summary>
    public static FilePreviewKind Classify(FileItem item, ReadOnlySpan<byte> headerBytes = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Classify(item.Name, item.IsDirectory, headerBytes);
    }

    /// <summary>
    /// 按文件名、目录标记与可选文件头字节分类。
    /// </summary>
    public static FilePreviewKind Classify(string fileName, bool isDirectory = false, ReadOnlySpan<byte> headerBytes = default)
    {
        if (isDirectory || string.IsNullOrWhiteSpace(fileName))
        {
            return FilePreviewKind.Unsupported;
        }

        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(extension))
        {
            return FilePreviewKind.Unsupported;
        }

        if (string.Equals(extension, ".ts", StringComparison.OrdinalIgnoreCase))
        {
            return SniffTsContent(headerBytes);
        }

        if (ImageExtensions.Contains(extension))
        {
            return FilePreviewKind.Image;
        }

        if (VideoExtensions.Contains(extension))
        {
            return FilePreviewKind.Video;
        }

        if (AudioExtensions.Contains(extension))
        {
            return FilePreviewKind.Audio;
        }

        if (string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return FilePreviewKind.Pdf;
        }

        if (OfficeExtensions.Contains(extension))
        {
            return FilePreviewKind.OfficeReadOnly;
        }

        if (TextCodeExtensions.Contains(extension))
        {
            return FilePreviewKind.TextCode;
        }

        if (ArchiveExtensions.Contains(extension))
        {
            return FilePreviewKind.Archive;
        }

        return FilePreviewKind.Unsupported;
    }

    /// <summary>
    /// 判断文件扩展名是否为需要文件头内容嗅探的歧义扩展名（.ts）。
    /// </summary>
    public static bool RequiresContentSniffing(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        string.Equals(Path.GetExtension(fileName), ".ts", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 对齐 macOS FileContentSniffer：检查 0x47 MPEG-TS 同步字节是否按 188 / 192 / 204 字节步长连续重复至少 3 次。
    /// </summary>
    public static FilePreviewKind SniffTsContent(ReadOnlySpan<byte> headerBytes)
    {
        if (headerBytes.IsEmpty)
        {
            return FilePreviewKind.TextCode;
        }

        ReadOnlySpan<int> packetSizes = [188, 192, 204];
        foreach (var packetSize in packetSizes)
        {
            var maximumOffset = Math.Min(packetSize, 16);
            for (var offset = 0; offset < maximumOffset && offset < headerBytes.Length; offset++)
            {
                var matches = 0;
                var index = offset;
                while (index < headerBytes.Length && matches < 4)
                {
                    if (headerBytes[index] != 0x47)
                    {
                        break;
                    }

                    matches++;
                    index += packetSize;
                }

                if (matches >= 3)
                {
                    return FilePreviewKind.Video;
                }
            }
        }

        return FilePreviewKind.TextCode;
    }

    /// <summary>
    /// 获取媒体预览对应的标准 MIME 类型。
    /// </summary>
    public static string? GetMediaContentType(string fileName, FilePreviewKind kind)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return (kind, ext) switch
        {
            (FilePreviewKind.Image, ".jpg" or ".jpeg" or ".jfif") => "image/jpeg",
            (FilePreviewKind.Image, ".png") => "image/png",
            (FilePreviewKind.Image, ".gif") => "image/gif",
            (FilePreviewKind.Image, ".webp") => "image/webp",
            (FilePreviewKind.Image, ".heic" or ".heif" or ".hif") => "image/heic",
            (FilePreviewKind.Image, ".bmp") => "image/bmp",
            (FilePreviewKind.Image, ".tif" or ".tiff") => "image/tiff",
            (FilePreviewKind.Audio, ".mp3") => "audio/mpeg",
            (FilePreviewKind.Audio, ".wav") => "audio/wav",
            (FilePreviewKind.Audio, ".m4a") => "audio/mp4",
            (FilePreviewKind.Audio, ".aac") => "audio/aac",
            (FilePreviewKind.Audio, ".flac") => "audio/flac",
            (FilePreviewKind.Audio, ".ogg") => "audio/ogg",
            (FilePreviewKind.Audio, ".opus") => "audio/opus",
            (FilePreviewKind.Audio, ".wma") => "audio/x-ms-wma",
            (FilePreviewKind.Video, ".mp4" or ".m4v") => "video/mp4",
            (FilePreviewKind.Video, ".mov") => "video/quicktime",
            (FilePreviewKind.Video, ".avi") => "video/x-msvideo",
            (FilePreviewKind.Video, ".wmv") => "video/x-ms-wmv",
            (FilePreviewKind.Video, ".mkv") => "video/x-matroska",
            (FilePreviewKind.Video, ".webm") => "video/webm",
            (FilePreviewKind.Video, ".ts" or ".mts" or ".m2ts") => "video/mp2t",
            _ => null,
        };
    }
}

/// <summary>
/// 文本格式化目标语言类型。
/// </summary>
public enum TextFormatKind
{
    Json,
    Xml,
}

/// <summary>
/// 文本格式化结构化结果，绝不因语法错误抛未捕获异常至 UI 层。
/// </summary>
public sealed record TextFormatResult(
    bool Success,
    string? FormattedText,
    string? ErrorMessage = null);

/// <summary>
/// JSON / XML 文本格式化工具（对应 macOS TextDocumentFormatter），返回清晰结果与错误提示。
/// </summary>
public static class TextDocumentFormatter
{
    private static readonly HashSet<string> JsonExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".geojson",
    };

    private static readonly HashSet<string> XmlExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml", ".xaml", ".axaml", ".csproj", ".props", ".targets", ".resw", ".svg", ".plist",
    };

    public static bool CanFormat(string fileName) => TryDetectKind(fileName) is not null;

    public static TextFormatKind? TryDetectKind(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var ext = Path.GetExtension(fileName);
        if (JsonExtensions.Contains(ext))
        {
            return TextFormatKind.Json;
        }

        if (XmlExtensions.Contains(ext))
        {
            return TextFormatKind.Xml;
        }

        return null;
    }

    public static TextFormatResult TryFormatByFileName(string fileName, string text)
    {
        var kind = TryDetectKind(fileName);
        return kind is null
            ? new TextFormatResult(false, null, "Unsupported format type.")
            : Format(text, kind.Value);
    }

    public static TextFormatResult Format(string text, TextFormatKind kind) =>
        kind switch
        {
            TextFormatKind.Json => FormatJson(text),
            TextFormatKind.Xml => FormatXml(text),
            _ => new TextFormatResult(false, null, "Unsupported format type."),
        };

    public static TextFormatResult FormatJson(string text)
    {
        if (text is null)
        {
            return new TextFormatResult(false, null, "Input text is null.");
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                document.WriteTo(writer);
            }

            return new TextFormatResult(true, Encoding.UTF8.GetString(stream.ToArray()));
        }
        catch (JsonException ex)
        {
            return new TextFormatResult(false, null, ex.Message);
        }
    }

    public static TextFormatResult FormatXml(string text)
    {
        if (text is null)
        {
            return new TextFormatResult(false, null, "Input text is null.");
        }

        try
        {
            var hasDeclaration = text.TrimStart().StartsWith("<?xml", StringComparison.OrdinalIgnoreCase);
            var document = XDocument.Parse(text, LoadOptions.None);
            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                OmitXmlDeclaration = !hasDeclaration,
            };

            var sb = new StringBuilder();
            using (var writer = XmlWriter.Create(sb, settings))
            {
                document.WriteTo(writer);
            }

            return new TextFormatResult(true, sb.ToString());
        }
        catch (XmlException ex)
        {
            return new TextFormatResult(false, null, ex.Message);
        }
    }
}
