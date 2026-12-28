using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Security;

namespace LanStash.Infrastructure.Transport;

/// <summary>
/// 托管 HTTP 响应流：在消费端释放时同步安全释放底层 Stream 与 HttpResponseMessage，防止连接与句柄泄漏。
/// </summary>
public sealed class OwnedHttpResponseStream : Stream
{
    private readonly Stream _innerStream;
    private readonly HttpResponseMessage _response;
    private readonly IDisposable? _extraOwner;
    private int _disposed;

    public HttpStatusCode StatusCode => _response.StatusCode;
    public long? ContentLength => _response.Content.Headers.ContentLength;
    public string? ContentType => _response.Content.Headers.ContentType?.MediaType;
    public ContentRangeHeaderValue? ContentRange => _response.Content.Headers.ContentRange;
    public bool SupportsRanges =>
        _response.StatusCode == HttpStatusCode.PartialContent ||
        _response.Headers.AcceptRanges.Any(static unit =>
            string.Equals(unit, "bytes", StringComparison.OrdinalIgnoreCase));

    public OwnedHttpResponseStream(Stream innerStream, HttpResponseMessage response, IDisposable? extraOwner = null)
    {
        _innerStream = innerStream ?? throw new ArgumentNullException(nameof(innerStream));
        _response = response ?? throw new ArgumentNullException(nameof(response));
        _extraOwner = extraOwner;
    }

    public override bool CanRead => _innerStream.CanRead;
    public override bool CanSeek => _innerStream.CanSeek;
    public override bool CanWrite => false;
    public override long Length => _innerStream.Length;

    public override long Position
    {
        get => _innerStream.Position;
        set => _innerStream.Position = value;
    }

    public override void Flush() => _innerStream.Flush();
    public override int Read(byte[] buffer, int offset, int count) => _innerStream.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _innerStream.ReadAsync(buffer, cancellationToken);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        _innerStream.ReadAsync(buffer, offset, count, cancellationToken);
    public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
        _innerStream.CopyToAsync(destination, bufferSize, cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => _innerStream.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && disposing)
        {
            _innerStream.Dispose();
            _response.Dispose();
            _extraOwner?.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await _innerStream.DisposeAsync().ConfigureAwait(false);
            _response.Dispose();
            _extraOwner?.Dispose();
        }

        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// 统一 DSM WebAPI 传输客户端：
/// - 强制 HTTPS 与安全相对路径校验；
/// - 按 (host, port, certPinRevision) 安全复用池化 HttpClient（PooledConnectionLifetime = 2min），避免高频缩略图 TLS 握手风暴；
/// - HttpClient.Timeout 设为 InfiniteTimeSpan，改为按调用类型使用链接 CancellationTokenSource 控制超时（JSON 默认 45s，流式/大文件上传采用 10 分钟空闲感知超时）；
/// - 支持 JSON / Form 编码（requestFormat=JSON 时严格保持字符串 ID 引号）；
/// - 会话凭据仅走 Cookie + X-SYNO-TOKEN（POST 附表单字段），绝不拼入 URL；
/// - 响应体限制默认 16 MiB 防内存耗尽，并兼容 SYNO.Core.Package.Installation 顶层响应字段合并。
/// </summary>
public sealed class DsmApiClient : IDisposable
{
    public const int DefaultMaxJsonBytes = 16 * 1024 * 1024;
    public const string PackageInstallationApiName = "SYNO.Core.Package.Installation";

    public static readonly TimeSpan DefaultJsonTimeout = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan DefaultStreamIdleTimeout = TimeSpan.FromMinutes(10);

    private static readonly ConditionalWeakTable<WindowsCertificateTrustHandler, PooledClientRegistry> PoolsByTrustHandler = new();
    private static readonly JsonSerializerOptions RelaxedJsonStringOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient? _dedicatedClient;
    private readonly WindowsCertificateTrustHandler? _trustHandler;
    private readonly Guid _profileId;
    private readonly int _defaultPort;
    private readonly string? _explicitPinnedSha256;
    private readonly bool _ownsDedicatedClient;

    /// <summary>JSON 与普通元数据接口的单次请求超时（默认 45 秒）。</summary>
    public TimeSpan JsonTimeout { get; set; } = DefaultJsonTimeout;

    /// <summary>上传与流式下载的空闲/响应头超时（默认 10 分钟；设为 Timeout.InfiniteTimeSpan 可无限等待）。</summary>
    public TimeSpan StreamTimeout { get; set; } = DefaultStreamIdleTimeout;

    public DsmApiClient(
        WindowsCertificateTrustHandler trustHandler,
        Guid profileId,
        int port = NasProfile.DefaultHttpsPort,
        string? explicitPinnedSha256 = null)
    {
        _trustHandler = trustHandler ?? throw new ArgumentNullException(nameof(trustHandler));
        _profileId = profileId;
        _defaultPort = port;
        _explicitPinnedSha256 = NasProfile.NormalizeFingerprint(explicitPinnedSha256);
    }

    public DsmApiClient(HttpMessageHandler handler, bool disposeHandler = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _dedicatedClient = new HttpClient(handler, disposeHandler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _ownsDedicatedClient = true;
    }

    /// <summary>
    /// 显式将任意字符串（含纯数字 ID）序列化为带引号的 JSON 字符串值，避免 requestFormat=JSON 时被误判为数字。
    /// 使用 UnsafeRelaxedJsonEscaping 避免对 +、&amp; 与中文路径做不必要的 \uXXXX 转义。
    /// </summary>
    public static string QuoteJsonString(string value) => JsonSerializer.Serialize(value, RelaxedJsonStringOptions);

    /// <summary>
    /// 同源相对路径 GET 二进制读取（如 /synofoto/api/v2/p/Thumbnail/get），凭据仅通过 Header 发送。
    /// </summary>
    public async Task<byte[]?> GetRawBytesAsync(
        NasProfile profile,
        string absoluteRelativePathAndQuery,
        AuthSession session,
        int maxBytes = DefaultMaxJsonBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(absoluteRelativePathAndQuery) ||
            !absoluteRelativePathAndQuery.StartsWith('/') ||
            absoluteRelativePathAndQuery.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var requestId = Guid.NewGuid();
        var uri = new Uri(profile.BuildBaseUri(), absoluteRelativePathAndQuery);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        ApplySessionHeaders(request, session);

        using var timeoutScope = CreateTimeoutScope(JsonTimeout, cancellationToken);
        using var response = await SendCoreAsync(profile, request, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var bytes = await ReadBoundedBytesAsync(response.Content, maxBytes, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        return bytes.Length > 0 ? bytes : null;
    }

    /// <summary>
    /// VMM 隔离控制台专用同源 GET 读取：仅接受已通过安全策略校验的 HTTPS 地址，
    /// 沿原会话 Cookie / X-SYNO-TOKEN 与固定证书指纹校验发起请求，严禁重定向。
    /// </summary>
    public async Task<HttpResponseMessage> SendConsoleResourceGetAsync(
        NasProfile profile,
        Uri exactUri,
        AuthSession session,
        string acceptMediaType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(exactUri);

        // 纵深防御：附加会话凭据前再次独立核验目标为 HTTPS 且与目标 NAS 规范化主机（兼容 IPv6/IDN）和端口精确一致。
        var expectedHost = profile.BuildBaseUri().IdnHost;
        var targetPort = exactUri.IsDefaultPort ? 443 : exactUri.Port;
        if (!exactUri.IsAbsoluteUri ||
            !string.Equals(exactUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(exactUri.IdnHost, expectedHost, StringComparison.OrdinalIgnoreCase) ||
            targetPort != profile.EffectivePort)
        {
            throw new AppErrorException(AppErrorCategory.PermissionDenied, false, "ErrorPermissionDenied");
        }

        var requestId = Guid.NewGuid();
        using var request = new HttpRequestMessage(HttpMethod.Get, exactUri);
        ApplySessionHeaders(request, session);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        if (!string.IsNullOrWhiteSpace(acceptMediaType))
        {
            request.Headers.TryAddWithoutValidation("Accept", acceptMediaType);
        }

        using var timeoutScope = CreateTimeoutScope(JsonTimeout, cancellationToken);
        return await SendCoreAsync(profile, request, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<JsonElement> SendJsonAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        DsmRequestFormat requestFormat = DsmRequestFormat.Form,
        IReadOnlyDictionary<string, string>? parameters = null,
        AuthSession? session = null,
        HttpMethod? httpMethod = null,
        DsmErrorContext errorContext = DsmErrorContext.General,
        int maxResponseBytes = DefaultMaxJsonBytes,
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var effectiveMethod = httpMethod ?? HttpMethod.Post;
        using var request = BuildRequest(
            profile,
            relativeApiPath,
            api,
            method,
            version,
            requestFormat,
            parameters,
            session,
            effectiveMethod,
            requestId);

        using var timeoutScope = CreateTimeoutScope(JsonTimeout, cancellationToken);
        using var response = await SendCoreAsync(profile, request, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw DsmErrorMapper.MapHttpStatus(response.StatusCode, errorContext, requestId);
        }

        var bodyBytes = await ReadBoundedBytesAsync(response.Content, maxResponseBytes, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);

        return ParseDsmEnvelope(bodyBytes, errorContext, requestId, api);
    }

    public async Task<HttpResponseMessage> SendStreamAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        DsmRequestFormat requestFormat = DsmRequestFormat.Form,
        IReadOnlyDictionary<string, string>? parameters = null,
        AuthSession? session = null,
        HttpMethod? httpMethod = null,
        RangeHeaderValue? range = null,
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var effectiveMethod = httpMethod ?? HttpMethod.Get;
        using var request = BuildRequest(
            profile,
            relativeApiPath,
            api,
            method,
            version,
            requestFormat,
            parameters,
            session,
            effectiveMethod,
            requestId);

        if (range is not null)
        {
            request.Headers.Range = range;
        }

        using var headerTimeoutScope = CreateTimeoutScope(StreamTimeout, cancellationToken);
        var response = await SendCoreAsync(profile, request, requestId, headerTimeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.PartialContent)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw DsmErrorMapper.MapHttpStatus(status, errorContext, requestId);
        }

        return response;
    }

    /// <summary>
    /// 发起流式下载并返回托管响应流（OwnedHttpResponseStream），释放流时自动关闭底层 HttpResponseMessage。
    /// 若服务端返回无 Content-Disposition 的 DSM JSON 错误信封，会直接映射并抛出 AppErrorException，避免将报错正文落盘。
    /// </summary>
    public async Task<OwnedHttpResponseStream> SendStreamOwnedAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        DsmRequestFormat requestFormat = DsmRequestFormat.Form,
        IReadOnlyDictionary<string, string>? parameters = null,
        AuthSession? session = null,
        HttpMethod? httpMethod = null,
        RangeHeaderValue? range = null,
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default,
        IDisposable? extraOwner = null)
    {
        var requestId = Guid.NewGuid();
        var response = await SendStreamAsync(
            profile,
            relativeApiPath,
            api,
            method,
            version,
            requestFormat,
            parameters,
            session,
            httpMethod,
            range,
            errorContext,
            cancellationToken).ConfigureAwait(false);

        try
        {
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var isJsonWithoutAttachment =
                mediaType is not null &&
                mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                response.Content.Headers.ContentDisposition is null;

            if (isJsonWithoutAttachment)
            {
                var bodyBytes = await ReadBoundedBytesAsync(
                    response.Content,
                    DefaultMaxJsonBytes,
                    requestId,
                    cancellationToken,
                    cancellationToken).ConfigureAwait(false);

                ThrowIfDsmJsonErrorEnvelope(bodyBytes, errorContext, requestId);
                return new OwnedHttpResponseStream(new MemoryStream(bodyBytes, writable: false), response, extraOwner);
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new OwnedHttpResponseStream(stream, response, extraOwner);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 发起带 HTTP Range 头的媒体/分片流式读取（返回安全托管的 OwnedHttpResponseStream）。
    /// </summary>
    public Task<OwnedHttpResponseStream> SendRangeStreamAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        long start,
        long? end = null,
        DsmRequestFormat requestFormat = DsmRequestFormat.Form,
        IReadOnlyDictionary<string, string>? parameters = null,
        AuthSession? session = null,
        HttpMethod? httpMethod = null,
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default)
    {
        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "Range start must be non-negative.");
        }

        if (end.HasValue && end.Value < start)
        {
            throw new ArgumentOutOfRangeException(nameof(end), "Range end cannot be less than start.");
        }

        var range = new RangeHeaderValue(start, end);
        return SendStreamOwnedAsync(
            profile,
            relativeApiPath,
            api,
            method,
            version,
            requestFormat,
            parameters,
            session,
            httpMethod,
            range,
            errorContext,
            cancellationToken);
    }

    public Task<JsonElement> SendMultipartAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        IReadOnlyDictionary<string, string> fields,
        string fileFieldName,
        string fileName,
        Stream fileStream,
        AuthSession session,
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default) =>
        SendMultipartAsync(
            profile,
            relativeApiPath,
            api,
            method,
            version,
            fields,
            fileFieldName,
            fileName,
            fileStream,
            session,
            progress: null,
            errorContext: errorContext,
            cancellationToken: cancellationToken);

    /// <summary>
    /// 支持空闲感知超时与上传字节进度回调的 Multipart 流式上传；保证文件分片始终位于最后一个表单字段。
    /// </summary>
    public async Task<JsonElement> SendMultipartAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        IReadOnlyDictionary<string, string> fields,
        string fileFieldName,
        string fileName,
        Stream fileStream,
        AuthSession session,
        IProgress<long>? progress,
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var uri = BuildMultipartApiUri(profile, relativeApiPath, api, version, method, requestId);

        using var idleTimeoutScope = CreateTimeoutScope(StreamTimeout, cancellationToken);
        using var multipart = CreateMultipartPrefix(api, version, method, fields, fileFieldName, session);
        using var trackedStream = new ActivityTrackingReadStream(
            fileStream,
            () => idleTimeoutScope.Touch(),
            progress);

        var streamContent = new StreamContent(trackedStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        multipart.Add(streamContent, fileFieldName, fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = multipart,
        };
        ApplySessionHeaders(request, session);

        using var response = await SendCoreAsync(profile, request, requestId, idleTimeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw DsmErrorMapper.MapHttpStatus(response.StatusCode, errorContext, requestId);
        }

        var bodyBytes = await ReadBoundedBytesAsync(
            response.Content,
            DefaultMaxJsonBytes,
            requestId,
            idleTimeoutScope.Token,
            cancellationToken).ConfigureAwait(false);
        return ParseDsmEnvelope(bodyBytes, errorContext, requestId, api);
    }

    /// <summary>
    /// 内存字节数组 Multipart 上传（适用于 .torrent / .spk / 聊天附件等），保证文件分片始终位于最后一个表单字段。
    /// </summary>
    public async Task<JsonElement> SendMultipartBytesAsync(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        IReadOnlyDictionary<string, string> fields,
        string fileFieldName,
        string fileName,
        byte[] fileBytes,
        AuthSession session,
        string contentType = "application/octet-stream",
        DsmErrorContext errorContext = DsmErrorContext.General,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileBytes);
        var requestId = Guid.NewGuid();
        var uri = BuildMultipartApiUri(profile, relativeApiPath, api, version, method, requestId);

        using var timeoutScope = CreateTimeoutScope(StreamTimeout, cancellationToken);
        using var multipart = CreateMultipartPrefix(api, version, method, fields, fileFieldName, session);

        var byteContent = new ByteArrayContent(fileBytes);
        byteContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim());
        multipart.Add(byteContent, fileFieldName, fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = multipart,
        };
        ApplySessionHeaders(request, session);

        using var response = await SendCoreAsync(profile, request, requestId, timeoutScope.Token, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw DsmErrorMapper.MapHttpStatus(response.StatusCode, errorContext, requestId);
        }

        var bodyBytes = await ReadBoundedBytesAsync(
            response.Content,
            DefaultMaxJsonBytes,
            requestId,
            timeoutScope.Token,
            cancellationToken).ConfigureAwait(false);
        return ParseDsmEnvelope(bodyBytes, errorContext, requestId, api);
    }

    private static Uri BuildMultipartApiUri(
        NasProfile profile,
        string relativeApiPath,
        string api,
        int version,
        string method,
        Guid requestId)
    {
        var baseUri = BuildApiUri(profile, relativeApiPath, requestId);
        // DSM CGI multipart 接口要求在 URL 查询串附带 api/version/method 以便解析 body 前完成路由，凭据仍严禁入 URL。
        var query = $"api={Uri.EscapeDataString(api)}&version={version.ToString(CultureInfo.InvariantCulture)}&method={Uri.EscapeDataString(method)}";
        return new UriBuilder(baseUri) { Query = query }.Uri;
    }

    internal HttpClient ResolveHttpClient(NasProfile profile)
    {
        if (_dedicatedClient is not null)
        {
            return _dedicatedClient;
        }

        var effectivePort = profile.EffectivePort > 0 ? profile.EffectivePort : _defaultPort;
        var pinRevision = _trustHandler!.PinStore.Revision;
        var hostKey = profile.Host.Trim().ToLowerInvariant();
        var key = new PooledClientKey(hostKey, effectivePort, _profileId, _explicitPinnedSha256, pinRevision);

        var registry = PoolsByTrustHandler.GetOrCreateValue(_trustHandler);
        return registry.GetOrCreate(key, () =>
        {
            var handler = _trustHandler.CreateHandler(_profileId, profile.Host, effectivePort, _explicitPinnedSha256);
            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        });
    }

    internal static HttpRequestMessage BuildRequest(
        NasProfile profile,
        string relativeApiPath,
        string api,
        string method,
        int version,
        DsmRequestFormat requestFormat,
        IReadOnlyDictionary<string, string>? parameters,
        AuthSession? session,
        HttpMethod httpMethod,
        Guid requestId)
    {
        var baseUri = BuildApiUri(profile, relativeApiPath, requestId);
        var entries = new List<KeyValuePair<string, string>>
        {
            new("api", api),
            new("version", version.ToString(CultureInfo.InvariantCulture)),
            new("method", method),
        };

        if (parameters is not null)
        {
            foreach (var pair in parameters)
            {
                var value = requestFormat == DsmRequestFormat.Json
                    ? EncodeJsonFormatValue(pair.Value)
                    : pair.Value;
                entries.Add(new KeyValuePair<string, string>(pair.Key, value));
            }
        }

        HttpRequestMessage request;
        if (httpMethod == HttpMethod.Get)
        {
            var query = string.Join("&", entries.Select(static kv =>
                $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
            var builder = new UriBuilder(baseUri) { Query = query };
            request = new HttpRequestMessage(HttpMethod.Get, builder.Uri);
        }
        else
        {
            if (session is not null && !string.IsNullOrEmpty(session.SynoToken))
            {
                entries.Add(new KeyValuePair<string, string>("SynoToken", session.SynoToken));
            }

            request = new HttpRequestMessage(httpMethod, baseUri)
            {
                Content = new FormUrlEncodedContent(entries),
            };
        }

        if (session is not null)
        {
            ApplySessionHeaders(request, session);
        }

        return request;
    }

    internal static string EncodeJsonFormatValue(string raw)
    {
        if (raw.Length >= 2)
        {
            var first = raw[0];
            var last = raw[^1];
            if (((first == '[' && last == ']') ||
                 (first == '{' && last == '}') ||
                 (first == '"' && last == '"')) &&
                IsValidJsonToken(raw))
            {
                return raw;
            }
        }

        if (raw is "true" or "false" or "null" || IsStrictJsonInteger(raw))
        {
            return raw;
        }

        return JsonSerializer.Serialize(raw, RelaxedJsonStringOptions);
    }

    internal static Uri BuildApiUri(NasProfile profile, string relativeApiPath, Guid requestId)
    {
        if (string.IsNullOrWhiteSpace(relativeApiPath) ||
            relativeApiPath.StartsWith('/') ||
            relativeApiPath.Contains('\\', StringComparison.Ordinal))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest", requestId: requestId);
        }

        var segments = relativeApiPath.Split('/', StringSplitOptions.None);
        if (segments.Any(static s => string.IsNullOrEmpty(s) || s is "." or ".."))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest", requestId: requestId);
        }

        var baseUri = profile.BuildBaseUri();
        if (!string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest", requestId: requestId);
        }

        return new Uri(baseUri, $"webapi/{relativeApiPath}");
    }

    internal static JsonElement ParseDsmEnvelope(
        byte[] bodyBytes,
        DsmErrorContext errorContext,
        Guid requestId,
        string? api = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse", requestId: requestId);
            }

            if (root.TryGetProperty("success", out var successProp) && successProp.ValueKind == JsonValueKind.True)
            {
                if (string.Equals(api, PackageInstallationApiName, StringComparison.Ordinal))
                {
                    return MergePackageInstallationEnvelope(root);
                }

                if (root.TryGetProperty("data", out var dataProp))
                {
                    return dataProp.Clone();
                }

                using var emptyDoc = JsonDocument.Parse("{}");
                return emptyDoc.RootElement.Clone();
            }

            if (root.TryGetProperty("error", out var errorProp) &&
                errorProp.ValueKind == JsonValueKind.Object &&
                errorProp.TryGetProperty("code", out var codeProp) &&
                codeProp.TryGetInt32(out var dsmCode))
            {
                throw DsmErrorMapper.MapDsmCode(dsmCode, errorContext, requestId);
            }

            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse", requestId: requestId);
        }
        catch (AppErrorException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AppErrorException(
                AppErrorCategory.InvalidResponse,
                isRetryable: false,
                safeMessageKey: "ErrorInvalidResponse",
                requestId: requestId,
                innerException: ex);
        }
    }

    private static JsonElement MergePackageInstallationEnvelope(JsonElement root)
    {
        // 真实 DSM SYNO.Core.Package.Installation 可能在顶层直接返回 taskid/progress/finished 而无 data 包裹，或与 data 并存。
        var hasDataObject = root.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Object;
        if (!hasDataObject && root.TryGetProperty("data", out var nonObjectData) && nonObjectData.ValueKind != JsonValueKind.Null)
        {
            return nonObjectData.Clone();
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            var writtenKeys = new HashSet<string>(StringComparer.Ordinal);

            if (hasDataObject)
            {
                foreach (var prop in dataProp.EnumerateObject())
                {
                    prop.WriteTo(writer);
                    writtenKeys.Add(prop.Name);
                }
            }

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name is "data" or "success" || writtenKeys.Contains(prop.Name))
                {
                    continue;
                }

                prop.WriteTo(writer);
                writtenKeys.Add(prop.Name);
            }

            writer.WriteEndObject();
        }

        using var mergedDoc = JsonDocument.Parse(buffer.ToArray());
        return mergedDoc.RootElement.Clone();
    }

    private static void ThrowIfDsmJsonErrorEnvelope(
        byte[] bodyBytes,
        DsmErrorContext errorContext,
        Guid requestId)
    {
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("success", out var successProp) &&
                successProp.ValueKind == JsonValueKind.False &&
                root.TryGetProperty("error", out var errorProp) &&
                errorProp.ValueKind == JsonValueKind.Object &&
                errorProp.TryGetProperty("code", out var codeProp) &&
                codeProp.TryGetInt32(out var dsmCode))
            {
                throw DsmErrorMapper.MapDsmCode(dsmCode, errorContext, requestId);
            }
        }
        catch (AppErrorException)
        {
            throw;
        }
        catch
        {
            // 非标准 JSON 错误信封时按原始流返回，避免误杀合法 JSON 文件下载。
        }
    }

    private static MultipartFormDataContent CreateMultipartPrefix(
        string api,
        int version,
        string method,
        IReadOnlyDictionary<string, string> fields,
        string fileFieldName,
        AuthSession session)
    {
        var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent(api, Encoding.UTF8), "api");
        multipart.Add(new StringContent(version.ToString(CultureInfo.InvariantCulture), Encoding.UTF8), "version");
        multipart.Add(new StringContent(method, Encoding.UTF8), "method");

        foreach (var pair in fields)
        {
            if (pair.Key is "api" or "version" or "method" or "SynoToken" ||
                string.Equals(pair.Key, fileFieldName, StringComparison.Ordinal))
            {
                continue;
            }

            multipart.Add(new StringContent(pair.Value, Encoding.UTF8), pair.Key);
        }

        if (!string.IsNullOrEmpty(session.SynoToken))
        {
            multipart.Add(new StringContent(session.SynoToken, Encoding.UTF8), "SynoToken");
        }

        return multipart;
    }

    private static void ApplySessionHeaders(HttpRequestMessage request, AuthSession session)
    {
        if (ContainsHeaderControlChars(session.Sid) ||
            (!string.IsNullOrEmpty(session.Did) && ContainsHeaderControlChars(session.Did)) ||
            (!string.IsNullOrEmpty(session.SynoToken) && ContainsHeaderControlChars(session.SynoToken)))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest");
        }

        var cookies = new List<string> { $"id={session.Sid}" };
        if (!string.IsNullOrEmpty(session.Did))
        {
            cookies.Add($"did={session.Did}");
        }

        request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
        if (!string.IsNullOrEmpty(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }
    }

    private async Task<HttpResponseMessage> SendCoreAsync(
        NasProfile profile,
        HttpRequestMessage request,
        Guid requestId,
        CancellationToken effectiveToken,
        CancellationToken callerToken)
    {
        var client = ResolveHttpClient(profile);
        try
        {
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, effectiveToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException && _trustHandler is not null)
            {
                var targetHost = request.RequestUri?.Host ?? profile.Host;
                var targetPort = request.RequestUri?.Port ?? profile.EffectivePort;
                var certPrompt = _trustHandler.ConsumeLastFailure(targetHost, targetPort);
                if (certPrompt is not null)
                {
                    throw new CertificateTrustRequiredException(certPrompt);
                }
            }

            throw DsmErrorMapper.MapTransportException(ex, callerToken, requestId);
        }
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(
        HttpContent content,
        int maxBytes,
        Guid requestId,
        CancellationToken effectiveToken,
        CancellationToken callerToken)
    {
        if (content.Headers.ContentLength is { } expected && expected > maxBytes)
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse", requestId: requestId);
        }

        try
        {
            await using var stream = await content.ReadAsStreamAsync(effectiveToken).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            var total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, effectiveToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse", requestId: requestId);
                }

                memory.Write(buffer, 0, read);
            }

            return memory.ToArray();
        }
        catch (AppErrorException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw DsmErrorMapper.MapTransportException(ex, callerToken, requestId);
        }
    }

    private static TimeoutScope CreateTimeoutScope(TimeSpan timeout, CancellationToken callerToken) =>
        new(timeout, callerToken);

    private static bool IsValidJsonToken(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.String;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsStrictJsonInteger(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        var span = raw.AsSpan();
        var start = 0;
        if (span[0] == '-')
        {
            if (span.Length == 1)
            {
                return false;
            }

            start = 1;
        }

        // JSON 规范禁止前导零（如 "00123" 必须按字符串加引号保留，避免丢失前导零或生成非法 JSON 数字）。
        if (span[start] == '0' && span.Length - start > 1)
        {
            return false;
        }

        for (var i = start; i < span.Length; i++)
        {
            if (span[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
    }

    private static bool ContainsHeaderControlChars(string value)
    {
        foreach (var ch in value)
        {
            if (ch is '\r' or '\n' or '\0')
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_ownsDedicatedClient)
        {
            _dedicatedClient?.Dispose();
        }
    }

    private readonly record struct PooledClientKey(
        string Host,
        int Port,
        Guid ProfileId,
        string? ExplicitPinnedSha256,
        long PinRevision);

    private sealed class PooledClientRegistry
    {
        private const int MaxEntries = 64;
        private readonly object _gate = new();
        private readonly Dictionary<PooledClientKey, HttpClient> _clients = [];

        public HttpClient GetOrCreate(PooledClientKey key, Func<HttpClient> factory)
        {
            lock (_gate)
            {
                if (_clients.TryGetValue(key, out var existing))
                {
                    return existing;
                }

                // 证书钉扎版本升级后移除同端点的旧修订缓存项（不主动强制 Dispose，避免中断正在进行的流式下载）。
                var staleKeys = _clients.Keys
                    .Where(k =>
                        k.ProfileId == key.ProfileId &&
                        k.Port == key.Port &&
                        string.Equals(k.Host, key.Host, StringComparison.Ordinal) &&
                        k.PinRevision != key.PinRevision)
                    .ToArray();

                foreach (var stale in staleKeys)
                {
                    _clients.Remove(stale);
                }

                if (_clients.Count >= MaxEntries)
                {
                    _clients.Clear();
                }

                var created = factory();
                _clients[key] = created;
                return created;
            }
        }
    }

    private sealed class TimeoutScope : IDisposable
    {
        private readonly TimeSpan _timeout;
        private readonly CancellationTokenSource? _linkedCts;
        private readonly bool _hasTimeout;
        private int _disposed;

        public CancellationToken Token { get; }

        public TimeoutScope(TimeSpan timeout, CancellationToken callerToken)
        {
            _timeout = timeout;
            _hasTimeout = timeout != Timeout.InfiniteTimeSpan && timeout > TimeSpan.Zero;
            if (_hasTimeout)
            {
                _linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
                _linkedCts.CancelAfter(timeout);
                Token = _linkedCts.Token;
            }
            else
            {
                Token = callerToken;
            }
        }

        public void Touch()
        {
            if (!_hasTimeout || _linkedCts is null || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                _linkedCts.CancelAfter(_timeout);
            }
            catch (ObjectDisposedException)
            {
                // 超时域释放后忽略尾随活动通知。
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _linkedCts?.Dispose();
            }
        }
    }

    private sealed class ActivityTrackingReadStream(
        Stream inner,
        Action onActivity,
        IProgress<long>? progress) : Stream
    {
        private long _totalRead;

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

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _totalRead += read;
                onActivity();
                progress?.Report(_totalRead);
            }

            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read > 0)
            {
                _totalRead += read;
                onActivity();
                progress?.Report(_totalRead);
            }

            return read;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var read = await inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
            if (read > 0)
            {
                _totalRead += read;
                onActivity();
                progress?.Report(_totalRead);
            }

            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            // 不释放调用方传入的源流，由调用方统一管理源流生命周期。
            base.Dispose(disposing);
        }
    }
}
