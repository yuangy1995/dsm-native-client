using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LanStash.Domain.Common;

namespace LanStash.Infrastructure.Transport;

/// <summary>
/// 仅绑定 127.0.0.1 随机端口的隔离本地流式媒体代理：
/// - 每次会话生成 256 位密码学随机路径令牌，恒定时间比对，拒绝一切非授权路径、Host 或方法；
/// - 将播放器（WebView2 HTML5 video 或 WinRT MediaPlayer）的 HTTP GET/HEAD 与 Range 字节区间请求
///   安全转发给受认证的 NAS 仓储流（复用固定 TLS 指纹与会话头），不向播放器暴露任何 Cookie / SID / SynoToken；
/// - 同时支持托管只读静态响应（如隔离视频播放器 HTML 页面与海报帧）及本地缓存文件随机访问。
/// </summary>
public sealed class LocalMediaStreamServer : IDisposable
{
    public delegate Task<Stream> RangeStreamOpener(long? rangeStart, long? rangeEnd, CancellationToken ct);

    private sealed record StaticAssetEntry(byte[] Data, string ContentType, string? ContentSecurityPolicy);

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _mediaToken;
    private readonly string? _localFilePath;
    private readonly RangeStreamOpener? _streamOpener;
    private readonly string _mediaContentType;
    private readonly long? _knownMediaLength;
    private readonly Dictionary<string, StaticAssetEntry> _staticAssets = new(StringComparer.Ordinal);
    private readonly Task _acceptLoopTask;
    private int _disposed;

    public int Port { get; }
    public Uri MediaUri { get; }

    private LocalMediaStreamServer(
        RangeStreamOpener? streamOpener,
        string? localFilePath,
        string mediaContentType,
        long? knownMediaLength)
    {
        _streamOpener = streamOpener;
        _localFilePath = localFilePath;
        _mediaContentType = ResolveEffectiveMediaType(null, mediaContentType);
        _knownMediaLength = knownMediaLength is > 0 ? knownMediaLength : null;
        _mediaToken = GenerateToken();

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        MediaUri = new Uri($"http://127.0.0.1:{Port}/{_mediaToken}");

        _acceptLoopTask = Task.Run(AcceptLoopAsync);
    }

    /// <summary>创建基于 NAS 远程流（支持 Range 按需流式拖拽）的本地代理。</summary>
    public static LocalMediaStreamServer StartForRemoteStream(
        RangeStreamOpener streamOpener,
        string contentType,
        long? knownLength = null)
    {
        ArgumentNullException.ThrowIfNull(streamOpener);
        return new LocalMediaStreamServer(streamOpener, localFilePath: null, contentType, knownLength);
    }

    /// <summary>创建基于本机只读文件的本地代理（提供 206 随机字节拖拽）。</summary>
    public static LocalMediaStreamServer StartForLocalFile(string filePath, string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var len = File.Exists(filePath) ? new FileInfo(filePath).Length : (long?)null;
        return new LocalMediaStreamServer(streamOpener: null, filePath, contentType, len);
    }

    /// <summary>注册一个受随机令牌保护的同源静态资源（如隔离播放器 HTML 或视频封面），返回完整 127.0.0.1 地址。</summary>
    public Uri RegisterStaticAsset(byte[] data, string contentType, string? contentSecurityPolicy = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (ContainsHeaderBreak(contentType) || ContainsHeaderBreak(contentSecurityPolicy))
        {
            throw new ArgumentException("Header values must not contain CR or LF characters.");
        }

        var token = GenerateToken();
        lock (_staticAssets)
        {
            _staticAssets[token] = new StaticAssetEntry(data, contentType, contentSecurityPolicy);
        }

        return new Uri($"http://127.0.0.1:{Port}/{token}");
    }

    private static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private async Task AcceptLoopAsync()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            if (Volatile.Read(ref _disposed) != 0 || ct.IsCancellationRequested)
            {
                client.Dispose();
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                await using var netStream = client.GetStream();

                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                headerCts.CancelAfter(TimeSpan.FromSeconds(10));
                var headerText = await ReadHttpRequestHeadersAsync(netStream, headerCts.Token).ConfigureAwait(false);
                if (string.IsNullOrEmpty(headerText))
                {
                    return;
                }

                var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0)
                {
                    return;
                }

                var requestParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (requestParts.Length < 2)
                {
                    await WriteSimpleStatusAsync(netStream, 400, "Bad Request", ct).ConfigureAwait(false);
                    return;
                }

                var method = requestParts[0];
                var rawTarget = requestParts[1];
                var isHead = string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);
                if (!isHead && !string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSimpleStatusAsync(netStream, 405, "Method Not Allowed", ct).ConfigureAwait(false);
                    return;
                }

                string? hostHeader = null;
                string? rangeHeader = null;
                for (var i = 1; i < lines.Length; i++)
                {
                    var sep = lines[i].IndexOf(':');
                    if (sep <= 0)
                    {
                        continue;
                    }

                    var key = lines[i][..sep].Trim();
                    var value = lines[i][(sep + 1)..].Trim();
                    if (string.Equals(key, "Host", StringComparison.OrdinalIgnoreCase))
                    {
                        hostHeader = value;
                    }
                    else if (string.Equals(key, "Range", StringComparison.OrdinalIgnoreCase))
                    {
                        rangeHeader = value;
                    }
                }

                if (!IsLoopbackHostHeader(hostHeader, Port))
                {
                    await WriteSimpleStatusAsync(netStream, 403, "Forbidden", ct).ConfigureAwait(false);
                    return;
                }

                var pathOnly = rawTarget.Split('?', 2)[0];
                var token = pathOnly.StartsWith('/') ? pathOnly[1..] : string.Empty;
                if (string.IsNullOrEmpty(token) || token.Contains('/'))
                {
                    await WriteSimpleStatusAsync(netStream, 404, "Not Found", ct).ConfigureAwait(false);
                    return;
                }

                if (TryGetStaticAsset(token, out var staticAsset))
                {
                    await WriteStaticAssetAsync(netStream, staticAsset, isHead, ct).ConfigureAwait(false);
                    return;
                }

                if (!FixedTimeTokenEquals(token, _mediaToken))
                {
                    await WriteSimpleStatusAsync(netStream, 403, "Forbidden", ct).ConfigureAwait(false);
                    return;
                }

                try
                {
                    if (!string.IsNullOrEmpty(_localFilePath))
                    {
                        await ServeLocalFileAsync(netStream, _localFilePath, rangeHeader, isHead, ct).ConfigureAwait(false);
                    }
                    else if (_streamOpener is not null)
                    {
                        await ServeRemoteStreamAsync(netStream, _streamOpener, rangeHeader, isHead, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await WriteSimpleStatusAsync(netStream, 404, "Not Found", ct).ConfigureAwait(false);
                    }
                }
                catch (AppErrorException ae) when (ae.HttpStatus == (int)HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    await WriteRangeNotSatisfiableAsync(netStream, _knownMediaLength, ct).ConfigureAwait(false);
                }
                catch (HttpRequestException hre) when (hre.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    await WriteRangeNotSatisfiableAsync(netStream, _knownMediaLength, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException)
                {
                    // 播放器拖拽进度或关闭时会主动断开当前连接，属正常流控行为。
                }
                catch (SocketException)
                {
                }
                catch
                {
                    try
                    {
                        await WriteSimpleStatusAsync(netStream, 502, "Bad Gateway", ct).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private bool TryGetStaticAsset(string token, out StaticAssetEntry entry)
    {
        lock (_staticAssets)
        {
            foreach (var kv in _staticAssets)
            {
                if (FixedTimeTokenEquals(token, kv.Key))
                {
                    entry = kv.Value;
                    return true;
                }
            }
        }

        entry = null!;
        return false;
    }

    private static async Task WriteStaticAssetAsync(
        NetworkStream netStream,
        StaticAssetEntry asset,
        bool isHead,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 200 OK\r\n");
        sb.Append("Content-Type: ").Append(asset.ContentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(asset.Data.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Referrer-Policy: no-referrer\r\n");
        if (!string.IsNullOrWhiteSpace(asset.ContentSecurityPolicy))
        {
            sb.Append("Content-Security-Policy: ").Append(asset.ContentSecurityPolicy).Append("\r\n");
        }

        sb.Append("Connection: close\r\n\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await netStream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        if (!isHead && asset.Data.Length > 0)
        {
            await netStream.WriteAsync(asset.Data, ct).ConfigureAwait(false);
        }

        await netStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task ServeLocalFileAsync(
        NetworkStream netStream,
        string filePath,
        string? rangeHeader,
        bool isHead,
        CancellationToken ct)
    {
        if (!File.Exists(filePath))
        {
            await WriteSimpleStatusAsync(netStream, 404, "Not Found", ct).ConfigureAwait(false);
            return;
        }

        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
        var totalLength = fs.Length;
        long start = 0;
        long end = Math.Max(0, totalLength - 1);
        var isPartial = false;

        if (!string.IsNullOrWhiteSpace(rangeHeader))
        {
            if (!TryParseSingleRange(rangeHeader, totalLength, out start, out end))
            {
                await WriteRangeNotSatisfiableAsync(netStream, totalLength, ct).ConfigureAwait(false);
                return;
            }

            isPartial = true;
        }

        var contentLength = totalLength == 0 ? 0 : (end - start + 1);
        var sb = new StringBuilder();
        sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        sb.Append("Content-Type: ").Append(_mediaContentType).Append("\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        sb.Append("Content-Length: ").Append(contentLength.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        if (isPartial)
        {
            sb.Append("Content-Range: bytes ")
              .Append(start.ToString(CultureInfo.InvariantCulture))
              .Append('-')
              .Append(end.ToString(CultureInfo.InvariantCulture))
              .Append('/')
              .Append(totalLength.ToString(CultureInfo.InvariantCulture))
              .Append("\r\n");
        }

        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Connection: close\r\n\r\n");
        await netStream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);

        if (!isHead && contentLength > 0)
        {
            fs.Seek(start, SeekOrigin.Begin);
            await CopyBoundedAsync(fs, netStream, contentLength, ct).ConfigureAwait(false);
        }

        await netStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task ServeRemoteStreamAsync(
        NetworkStream netStream,
        RangeStreamOpener opener,
        string? rangeHeader,
        bool isHead,
        CancellationToken ct)
    {
        long? reqStart = null;
        long? reqEnd = null;
        if (!string.IsNullOrWhiteSpace(rangeHeader))
        {
            if (TryParseRawRange(rangeHeader, _knownMediaLength, out var parsedStart, out var parsedEnd))
            {
                reqStart = parsedStart;
                reqEnd = parsedEnd;
            }
            else if (_knownMediaLength is > 0)
            {
                await WriteRangeNotSatisfiableAsync(netStream, _knownMediaLength.Value, ct).ConfigureAwait(false);
                return;
            }
        }

        // HEAD 探测只请求 1 字节 Range 即可快速获取总长度与 Content-Type，避免触发完整下载。
        if (isHead && reqStart is null)
        {
            reqStart = 0;
            reqEnd = 0;
        }

        await using var upstream = await opener(reqStart, reqEnd, ct).ConfigureAwait(false);
        var owned = upstream as OwnedHttpResponseStream;
        var upstreamStatus = owned?.StatusCode ?? HttpStatusCode.OK;
        var upstreamRange = owned?.ContentRange;
        var upstreamLength = owned?.ContentLength;
        var upstreamContentType = ResolveEffectiveMediaType(owned?.ContentType, _mediaContentType);

        var isUpstreamPartial = upstreamStatus == HttpStatusCode.PartialContent && upstreamRange is not null;
        var totalLength = upstreamRange?.Length
            ?? (upstreamStatus == HttpStatusCode.OK ? upstreamLength : null)
            ?? _knownMediaLength;

        if (isHead)
        {
            var headSb = new StringBuilder();
            headSb.Append("HTTP/1.1 200 OK\r\n");
            headSb.Append("Content-Type: ").Append(upstreamContentType).Append("\r\n");
            headSb.Append("Accept-Ranges: bytes\r\n");
            if (totalLength is >= 0)
            {
                headSb.Append("Content-Length: ").Append(totalLength.Value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            }

            headSb.Append("Cache-Control: no-store\r\n");
            headSb.Append("X-Content-Type-Options: nosniff\r\n");
            headSb.Append("Connection: close\r\n\r\n");
            await netStream.WriteAsync(Encoding.ASCII.GetBytes(headSb.ToString()), ct).ConfigureAwait(false);
            await netStream.FlushAsync(ct).ConfigureAwait(false);
            return;
        }

        if (isUpstreamPartial && upstreamRange is { From: not null, To: not null })
        {
            var from = upstreamRange.From.Value;
            var to = upstreamRange.To.Value;
            var len = upstreamLength ?? (to - from + 1);
            var totalStr = upstreamRange.Length?.ToString(CultureInfo.InvariantCulture) ?? "*";

            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 206 Partial Content\r\n");
            sb.Append("Content-Type: ").Append(upstreamContentType).Append("\r\n");
            sb.Append("Accept-Ranges: bytes\r\n");
            sb.Append("Content-Length: ").Append(len.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("Content-Range: bytes ")
              .Append(from.ToString(CultureInfo.InvariantCulture))
              .Append('-')
              .Append(to.ToString(CultureInfo.InvariantCulture))
              .Append('/')
              .Append(totalStr)
              .Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await netStream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
            await CopyStreamAsync(upstream, netStream, ct).ConfigureAwait(false);
            await netStream.FlushAsync(ct).ConfigureAwait(false);
            return;
        }

        // 上游忽略 Range 直接返回 200 OK 时：
        // - 若已知总长度且请求起点越界，立即返回 416；
        // - 若已知总长度且请求偏移 > 0，跳过前缀并返回完整合法的 206 Partial Content；
        // - 若总长度未知，不裁剪前缀，按 RFC 9110 直接从第 0 字节透传 200 OK，避免播放流损坏。
        if (reqStart is > 0 && totalLength is { } tl)
        {
            if (reqStart.Value >= tl)
            {
                await WriteRangeNotSatisfiableAsync(netStream, tl, ct).ConfigureAwait(false);
                return;
            }

            var skippedAll = await SkipBytesAsync(upstream, reqStart.Value, ct).ConfigureAwait(false);
            if (!skippedAll)
            {
                await WriteRangeNotSatisfiableAsync(netStream, tl, ct).ConfigureAwait(false);
                return;
            }

            var actualEnd = reqEnd is { } re && re >= reqStart.Value
                ? Math.Min(tl - 1, re)
                : tl - 1;
            var actualLen = actualEnd - reqStart.Value + 1;

            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 206 Partial Content\r\n");
            sb.Append("Content-Type: ").Append(upstreamContentType).Append("\r\n");
            sb.Append("Accept-Ranges: bytes\r\n");
            sb.Append("Content-Length: ").Append(actualLen.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("Content-Range: bytes ")
              .Append(reqStart.Value.ToString(CultureInfo.InvariantCulture))
              .Append('-')
              .Append(actualEnd.ToString(CultureInfo.InvariantCulture))
              .Append('/')
              .Append(tl.ToString(CultureInfo.InvariantCulture))
              .Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await netStream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
            await CopyBoundedAsync(upstream, netStream, actualLen, ct).ConfigureAwait(false);
            await netStream.FlushAsync(ct).ConfigureAwait(false);
            return;
        }

        var okSb = new StringBuilder();
        okSb.Append("HTTP/1.1 200 OK\r\n");
        okSb.Append("Content-Type: ").Append(upstreamContentType).Append("\r\n");
        okSb.Append("Accept-Ranges: bytes\r\n");
        if (upstreamLength is >= 0)
        {
            okSb.Append("Content-Length: ").Append(upstreamLength.Value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
        else if (_knownMediaLength is > 0)
        {
            okSb.Append("Content-Length: ").Append(_knownMediaLength.Value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }

        okSb.Append("Cache-Control: no-store\r\n");
        okSb.Append("X-Content-Type-Options: nosniff\r\n");
        okSb.Append("Connection: close\r\n\r\n");
        await netStream.WriteAsync(Encoding.ASCII.GetBytes(okSb.ToString()), ct).ConfigureAwait(false);
        await CopyStreamAsync(upstream, netStream, ct).ConfigureAwait(false);
        await netStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static bool ContainsHeaderBreak(string? value) =>
        !string.IsNullOrEmpty(value) && (value.Contains('\r') || value.Contains('\n'));

    private static bool IsSafeMediaMimeType(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime) || ContainsHeaderBreak(mime))
        {
            return false;
        }

        var bare = mime.Split(';', 2)[0].Trim();
        return bare.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
               bare.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);
    }

    internal static string ResolveEffectiveMediaType(string? upstreamType, string fallbackType)
    {
        // 安全白名单：仅允许安全音视频 MIME 类型在同源 127.0.0.1 代理输出，杜绝 text/html / image/svg+xml 透传。
        var normalizedFallback = IsSafeMediaMimeType(fallbackType)
            ? fallbackType.Split(';', 2)[0].Trim()
            : "application/octet-stream";

        var candidate = IsSafeMediaMimeType(upstreamType)
            ? upstreamType!.Split(';', 2)[0].Trim()
            : normalizedFallback;

        // Chromium / WebView2 HTML5 <video> 对 video/quicktime (.mov) 常触发格式不支持错误，
        // 无论来源是上游响应头还是调用方回退类型，均归一化为 video/mp4。
        if (string.Equals(candidate, "video/quicktime", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate, "video/x-m4v", StringComparison.OrdinalIgnoreCase))
        {
            return "video/mp4";
        }

        return candidate;
    }

    internal static bool TryParseRawRange(string rangeHeader, long? totalLength, out long start, out long? end)
    {
        start = 0;
        end = null;
        if (!rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var spec = rangeHeader[6..].Split(',', 2)[0].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0)
        {
            return false;
        }

        var startPart = spec[..dash].Trim();
        var endPart = spec[(dash + 1)..].Trim();

        if (string.IsNullOrEmpty(startPart))
        {
            if (totalLength is not > 0 ||
                !long.TryParse(endPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var suffix) ||
                suffix <= 0)
            {
                return false;
            }

            start = Math.Max(0, totalLength.Value - suffix);
            end = totalLength.Value - 1;
            return true;
        }

        if (!long.TryParse(startPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out start) || start < 0)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(endPart))
        {
            if (!long.TryParse(endPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedEnd) || parsedEnd < start)
            {
                return false;
            }

            end = totalLength is > 0 ? Math.Min(parsedEnd, totalLength.Value - 1) : parsedEnd;
        }

        if (totalLength is > 0 && start >= totalLength.Value)
        {
            return false;
        }

        return true;
    }

    private static bool TryParseSingleRange(string rangeHeader, long totalLength, out long start, out long end)
    {
        start = 0;
        end = Math.Max(0, totalLength - 1);
        if (totalLength <= 0 || !TryParseRawRange(rangeHeader, totalLength, out var s, out var e))
        {
            return false;
        }

        start = s;
        end = e ?? (totalLength - 1);
        return start <= end && end < totalLength;
    }

    private static async Task<string?> ReadHttpRequestHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        const int maxHeaderBytes = 16 * 1024;
        var buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (ms.Length < maxHeaderBytes)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
            var span = ms.GetBuffer().AsSpan(0, (int)ms.Length);
            var endIdx = span.IndexOf("\r\n\r\n"u8);
            if (endIdx >= 0)
            {
                return Encoding.ASCII.GetString(span[..endIdx]);
            }
        }

        return null;
    }

    private static bool IsLoopbackHostHeader(string? hostHeader, int expectedPort)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return false;
        }

        var expected = $"127.0.0.1:{expectedPort.ToString(CultureInfo.InvariantCulture)}";
        return string.Equals(hostHeader, expected, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(hostHeader, $"localhost:{expectedPort.ToString(CultureInfo.InvariantCulture)}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool FixedTimeTokenEquals(string actual, string expected)
    {
        var a = Encoding.UTF8.GetBytes(actual);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static async Task WriteSimpleStatusAsync(NetworkStream netStream, int code, string reason, CancellationToken ct)
    {
        var payload = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {code} {reason}\r\nContent-Length: 0\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await netStream.WriteAsync(payload, ct).ConfigureAwait(false);
        await netStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteRangeNotSatisfiableAsync(NetworkStream netStream, long? totalLength, CancellationToken ct)
    {
        var totalStr = totalLength is >= 0 ? totalLength.Value.ToString(CultureInfo.InvariantCulture) : "*";
        var payload = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{totalStr}\r\nContent-Length: 0\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await netStream.WriteAsync(payload, ct).ConfigureAwait(false);
        await netStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task CopyStreamAsync(Stream source, Stream destination, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }

    private static async Task CopyBoundedAsync(Stream source, Stream destination, long bytesToCopy, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var remaining = bytesToCopy;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = await source.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            remaining -= read;
        }
    }

    private static async Task<bool> SkipBytesAsync(Stream source, long bytesToSkip, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var remaining = bytesToSkip;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = await source.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            remaining -= read;
        }

        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch
        {
        }

        try
        {
            _listener.Stop();
        }
        catch
        {
        }

        // 不在 Dispose 同步销毁 _cts，避免并发中的 AcceptLoopAsync 抛出 ObjectDisposedException 泄漏套接字；
        // 在 AcceptLoopAsync 退出后自动收尾。
        _ = _acceptLoopTask.ContinueWith(_ =>
        {
            try
            {
                _cts.Dispose();
            }
            catch
            {
            }
        }, TaskScheduler.Default);
    }
}
