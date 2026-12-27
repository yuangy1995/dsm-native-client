using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Chat;

/// <summary>
/// 服务模块共用的 JSON 解码、参数编码与响应流托管辅助工具，避免跨模块耦合文件仓储内部实现。
/// </summary>
internal static class DsmServiceJson
{
    public static string? ReadString(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop))
            {
                continue;
            }

            switch (prop.ValueKind)
            {
                case JsonValueKind.String:
                    return prop.GetString();
                case JsonValueKind.Number:
                    return prop.GetRawText();
            }
        }

        return null;
    }

    public static long ReadLong(JsonElement obj, params string[] names) =>
        ReadNullableLong(obj, names) ?? 0;

    public static long? ReadNullableLong(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop))
            {
                continue;
            }

            switch (prop.ValueKind)
            {
                case JsonValueKind.Number when prop.TryGetInt64(out var i64):
                    return i64;
                case JsonValueKind.Number when prop.TryGetDouble(out var dbl) && double.IsFinite(dbl):
                    return (long)dbl;
                case JsonValueKind.String when long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                    return parsed;
                case JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDouble) && double.IsFinite(parsedDouble):
                    return (long)parsedDouble;
            }
        }

        return null;
    }

    public static int ReadInt(JsonElement obj, params string[] names) =>
        ReadNullableInt(obj, names) ?? 0;

    public static int? ReadNullableInt(JsonElement obj, params string[] names)
    {
        var value = ReadNullableLong(obj, names);
        if (value is null || value < int.MinValue || value > int.MaxValue)
        {
            return null;
        }

        return (int)value.Value;
    }

    public static double ReadDouble(JsonElement obj, params string[] names) =>
        ReadNullableDouble(obj, names) ?? 0;

    public static double? ReadNullableDouble(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop))
            {
                continue;
            }

            switch (prop.ValueKind)
            {
                case JsonValueKind.Number when prop.TryGetDouble(out var d) && double.IsFinite(d):
                    return d;
                case JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed):
                    return parsed;
            }
        }

        return null;
    }

    public static bool ReadBool(JsonElement obj, params string[] names) =>
        ReadNullableBool(obj, names) ?? false;

    public static bool? ReadNullableBool(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var prop))
            {
                continue;
            }

            switch (prop.ValueKind)
            {
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.Number when prop.TryGetInt32(out var num):
                    return num != 0;
                case JsonValueKind.String:
                {
                    var text = prop.GetString()?.Trim();
                    if (string.Equals(text, "1", StringComparison.Ordinal) ||
                        string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (string.Equals(text, "0", StringComparison.Ordinal) ||
                        string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    break;
                }
            }
        }

        return null;
    }

    public static bool TryGetArray(JsonElement obj, out JsonElement array, params string[] names)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in names)
            {
                if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Array)
                {
                    array = prop;
                    return true;
                }
            }
        }

        array = default;
        return false;
    }

    /// <summary>
    /// 在 requestFormat=JSON 时强制将文本参数编码为 JSON 字符串，防止全数字编号（如 post_id/channel_id/端口号）被误编码为 JSON 整型。
    /// </summary>
    public static string EncodeString(DsmRequestFormat format, string value) =>
        format == DsmRequestFormat.Json ? JsonSerializer.Serialize(value) : value;

    /// <summary>
    /// 读取受上限约束的 HTTP 响应字节，避免大响应耗尽内存。
    /// </summary>
    public static async Task<byte[]> ReadBoundedResponseBytesAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } expected && expected > maxBytes)
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    /// <summary>
    /// 托管响应流：关闭时按顺序释放内部流、HTTP 响应与 API 客户端，避免连接和句柄泄漏。
    /// </summary>
    public sealed class OwnedResponseStream(Stream inner, HttpResponseMessage response, DsmApiClient client) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
                client.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            response.Dispose();
            client.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
