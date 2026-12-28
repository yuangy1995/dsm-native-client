using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.VirtualMachines;

/// <summary>VMM 隔离控制台静态资源载荷。</summary>
public sealed record VmmConsoleResourcePayload(
    byte[] Data,
    string ContentType,
    string ContentSecurityPolicy);

/// <summary>
/// VMM 隔离控制台原生 HTTP/WSS 桥接传输器（对齐 macOS DsmVirtualMachineConsoleTransport）：
/// - 网页侧绝不持有 Cookie / SID / SynoToken；所有静态资源与 WSS 均经由本传输器沿原会话与固定证书指纹发起；
/// - 强制执行 VmmConsoleSecurityRules 的路径白名单、MIME 校验、4 MiB / 8 MiB / 1 MiB 体积上限与严苛 CSP；
/// - 单一 WSS 会话，支持 256 KiB 有序分片交付与 RFB Type 4 快捷键帧发送；关闭后彻底释放且不再接受迟到结果。
/// </summary>
public sealed class VmmConsoleTransport : IDisposable
{
    private readonly NasProfile _profile;
    private readonly AuthSession _session;
    private readonly VmmConsoleSession _consoleSession;
    private readonly Func<NasProfile, DsmApiClient> _clientFactory;
    private readonly ICertificatePinStore? _certificatePinStore;
    private readonly bool _isRelayConnection;
    private readonly Uri _originUri;
    private readonly SemaphoreSlim _resourceGate = new(16, 16);
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly CancellationTokenSource _lifecycleCts = new();

    private ClientWebSocket? _socket;
    private AppErrorCategory? _lastTlsFailureCategory;
    private int _closed;
    private int _started;

    public VmmConsoleSession ConsoleSession => _consoleSession;

    public VmmConsoleTransport(
        NasProfile profile,
        AuthSession session,
        VmmConsoleSession consoleSession,
        Func<NasProfile, DsmApiClient> clientFactory,
        ICertificatePinStore? certificatePinStore,
        bool isRelayConnection = false)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _consoleSession = consoleSession ?? throw new ArgumentNullException(nameof(consoleSession));
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _certificatePinStore = certificatePinStore;
        _isRelayConnection = isRelayConnection;
        _originUri = new Uri(consoleSession.NavigationUri.GetLeftPart(UriPartial.Authority));
    }

    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>按白名单与体积上限通过原生安全通道读取控制台 HTML 或静态资源。</summary>
    public async Task<VmmConsoleResourcePayload> FetchResourceAsync(Uri candidateUri, CancellationToken ct = default)
    {
        ThrowIfClosed();
        ArgumentNullException.ThrowIfNull(candidateUri);

        var isMainDocument = VmmConsoleSecurityRules.AllowsNavigation(_consoleSession.NavigationUri, candidateUri);
        var expectedMime = isMainDocument
            ? "text/html"
            : VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(_originUri, candidateUri);

        if (expectedMime is null)
        {
            throw new AppErrorException(AppErrorCategory.PermissionDenied, false, "ErrorPermissionDenied");
        }

        var maxBytes = expectedMime switch
        {
            "text/html" => VmmConsoleSecurityRules.MaxHtmlBytes,
            "application/json" => VmmConsoleSecurityRules.MaxLocaleBytes,
            _ => VmmConsoleSecurityRules.MaxStaticAssetBytes,
        };

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifecycleCts.Token);
        var effectiveCt = linkedCts.Token;

        await _resourceGate.WaitAsync(effectiveCt).ConfigureAwait(false);
        try
        {
            ThrowIfClosed();
            using var client = _clientFactory(_profile);
            using var response = await client.SendConsoleResourceGetAsync(
                _profile, candidateUri, _session, expectedMime, effectiveCt).ConfigureAwait(false);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw DsmErrorMapper.MapHttpStatus(response.StatusCode, DsmErrorContext.General, Guid.NewGuid());
            }

            var actualMime = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
            if (!IsAcceptedMimeType(expectedMime, actualMime))
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            using var bodyTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(effectiveCt);
            bodyTimeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
            var data = await ReadBoundedBytesAsync(response.Content, maxBytes, bodyTimeoutCts.Token).ConfigureAwait(false);
            if (data.Length == 0)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            string? serverCsp = null;
            if (response.Headers.TryGetValues("Content-Security-Policy", out var cspValues))
            {
                var joined = string.Join(", ", cspValues);
                if (joined.IndexOfAny(['\r', '\n', '\0']) >= 0)
                {
                    throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
                }

                serverCsp = joined;
            }

            var strictPolicy =
                "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data:; font-src 'self'; media-src 'self'; " +
                VmmConsoleSecurityRules.ManagedContentSecurityPolicy;
            var combinedCsp = string.IsNullOrWhiteSpace(serverCsp)
                ? strictPolicy
                : $"{serverCsp}, {strictPolicy}";

            return new VmmConsoleResourcePayload(data, expectedMime, combinedCsp);
        }
        finally
        {
            _resourceGate.Release();
        }
    }

    /// <summary>建立单窗口受限二进制 WebSocket 连接（沿原会话 Cookie 与固定证书指纹校验）。</summary>
    public async Task ConnectSocketAsync(CancellationToken ct = default)
    {
        ThrowIfClosed();
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("Console socket already started.");
        }

        _lastTlsFailureCategory = null;
        var ws = CreateConfiguredSocket();
        _socket = ws;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifecycleCts.Token);
        try
        {
            await ws.ConnectAsync(_consoleSession.SocketUri, linkedCts.Token).ConfigureAwait(false);
            if (ws.SubProtocol is not (null or "" or "binary"))
            {
                await CloseAsync().ConfigureAwait(false);
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            ThrowIfClosed();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var tlsCategory = _lastTlsFailureCategory;
            await CloseAsync().ConfigureAwait(false);
            if (tlsCategory is { } category)
            {
                var safeKey = category == AppErrorCategory.TlsCertificateChanged
                    ? "ErrorTlsCertificateChanged"
                    : "ErrorTlsUntrusted";
                throw new AppErrorException(category, false, safeKey, innerException: ex);
            }

            throw;
        }
        catch
        {
            await CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>按完整二进制帧读取下一条 RFB 画面消息（上限 32 MiB）。</summary>
    public async Task<byte[]?> ReceiveBinaryMessageAsync(CancellationToken ct = default)
    {
        var ws = _socket;
        if (IsClosed || ws is null || ws.State != WebSocketState.Open)
        {
            return null;
        }

        var chunkBuffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (!IsClosed)
        {
            var result = await ws.ReceiveAsync(chunkBuffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            if (ms.Length + result.Count > VmmConsoleBridgeScript.MaxInboundMessageBytes)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            if (result.Count > 0)
            {
                ms.Write(chunkBuffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                return ms.ToArray();
            }
        }

        return null;
    }

    /// <summary>发送单条二进制输入帧（上限 1 MiB）。</summary>
    public async Task SendBinaryAsync(byte[] payload, CancellationToken ct = default)
    {
        ThrowIfClosed();
        if (payload is null || payload.Length == 0 || payload.Length > VmmConsoleBridgeScript.MaxOutboundFrameBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(payload));
        }

        var ws = _socket;
        if (ws is null || ws.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("Console socket is not connected.");
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifecycleCts.Token);
        var effectiveCt = linkedCts.Token;

        await _sendGate.WaitAsync(effectiveCt).ConfigureAwait(false);
        try
        {
            ThrowIfClosed();
            await ws.SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, effectiveCt).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <summary>通过标准 RFB Type 4 键鼠事件向运行中的虚拟机发送 Ctrl+Alt+Del。</summary>
    public Task SendCtrlAltDeleteAsync(CancellationToken ct = default) =>
        SendBinaryAsync(VmmConsoleBridgeScript.BuildRfbCtrlAltDeletePayload(), ct);

    public Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return Task.CompletedTask;
        }

        try
        {
            _lifecycleCts.Cancel();
        }
        catch
        {
        }

        var ws = Interlocked.Exchange(ref _socket, null);
        if (ws is not null)
        {
            try
            {
                // Abort 可安全与进行中的 ReceiveAsync / ConnectAsync 并发终止，不会触发并发 Receive 冲突。
                ws.Abort();
            }
            catch
            {
            }

            try
            {
                ws.Dispose();
            }
            catch
            {
            }
        }

        return Task.CompletedTask;
    }

    private ClientWebSocket CreateConfiguredSocket()
    {
        var ws = new ClientWebSocket();
        ws.Options.AddSubProtocol("binary");

        var cookies = new List<string> { $"id={_session.Sid}" };
        if (!string.IsNullOrEmpty(_session.Did))
        {
            cookies.Add($"did={_session.Did}");
        }

        ws.Options.SetRequestHeader("Cookie", string.Join("; ", cookies));
        ws.Options.SetRequestHeader("Origin", _originUri.GetLeftPart(UriPartial.Authority));
        if (!string.IsNullOrEmpty(_session.SynoToken))
        {
            ws.Options.SetRequestHeader("X-SYNO-TOKEN", _session.SynoToken);
        }

        ws.Options.RemoteCertificateValidationCallback = (_, certificate, _, sslPolicyErrors) =>
            ValidateServerCertificate(certificate, sslPolicyErrors);

        return ws;
    }

    private bool ValidateServerCertificate(X509Certificate? certificate, SslPolicyErrors sslPolicyErrors)
    {
        if (certificate is null)
        {
            _lastTlsFailureCategory = AppErrorCategory.TlsUntrusted;
            return false;
        }

        // QuickConnect 中继连接强制系统信任，绝不放行固定指纹或绕过 CA 链校验。
        if (_isRelayConnection)
        {
            if (sslPolicyErrors == SslPolicyErrors.None)
            {
                return true;
            }

            _lastTlsFailureCategory = AppErrorCategory.TlsUntrusted;
            return false;
        }

        var presentedSha256 = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
        var pinned = NasProfile.NormalizeFingerprint(_profile.PinnedCertificateSha256)
            ?? _certificatePinStore?.GetPinnedFingerprint(_profile.Host, _profile.EffectivePort);

        if (pinned is not null)
        {
            if (string.Equals(presentedSha256, pinned, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            _lastTlsFailureCategory = AppErrorCategory.TlsCertificateChanged;
            return false;
        }

        if (sslPolicyErrors == SslPolicyErrors.None)
        {
            return true;
        }

        _lastTlsFailureCategory = AppErrorCategory.TlsUntrusted;
        return false;
    }

    internal static bool IsAcceptedMimeType(string expectedMime, string? actualMime)
    {
        if (string.IsNullOrWhiteSpace(actualMime))
        {
            return false;
        }

        if (string.Equals(actualMime, expectedMime, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return expectedMime switch
        {
            "text/javascript" => actualMime is "application/javascript" or "application/x-javascript",
            "audio/ogg" => actualMime is "application/octet-stream",
            "audio/mpeg" => actualMime is "audio/mp3" or "application/octet-stream",
            "font/ttf" => actualMime is "application/octet-stream" or "application/x-font-ttf" or "font/sfnt",
            "font/woff" or "font/woff2" => actualMime is "application/font-woff" or "application/octet-stream",
            _ => false,
        };
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private void ThrowIfClosed()
    {
        if (IsClosed)
        {
            throw new OperationCanceledException("Console transport closed.");
        }
    }

    public void Dispose()
    {
        // 不在此处同步释放 _resourceGate / _sendGate，防止并发在途任务退出 finally 时抛出 ObjectDisposedException；
        // 关闭 _lifecycleCts 并中止底层套接字后由 GC 回收纯托管信号量。
        _ = CloseAsync();
    }
}
