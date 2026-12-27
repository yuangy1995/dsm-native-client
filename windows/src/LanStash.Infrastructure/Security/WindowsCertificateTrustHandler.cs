using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LanStash.Domain.Auth;

namespace LanStash.Infrastructure.Security;

/// <summary>
/// TLS 证书校验与指纹钉扎策略：
/// 1. 已钉扎目标严格要求 SHA-256 指纹一致，变更立即阻断并返回 PinnedCertificateChanged。
/// 2. 未钉扎目标先验证系统证书链；失败则返回 UntrustedCertificate，由用户核对指纹后显式信任。
/// 3. 禁用自动重定向，防止跨源泄露会话凭据。
/// 4. 失败上下文采用线程安全锁表按端点键隔离存储，避免 SocketsHttpHandler 线程池切换丢失审核提示。
/// </summary>
public sealed class WindowsCertificateTrustHandler
{
    private readonly ICertificatePinStore _pinStore;
    private readonly object _failureGate = new();
    private readonly Dictionary<string, CertificateReviewPrompt> _failuresByEndpoint = new(StringComparer.OrdinalIgnoreCase);
    private CertificateReviewPrompt? _lastFailure;

    public ICertificatePinStore PinStore => _pinStore;

    public WindowsCertificateTrustHandler(ICertificatePinStore pinStore)
    {
        _pinStore = pinStore;
    }

    public SocketsHttpHandler CreateHandler(
        Guid profileId,
        int port = NasProfile.DefaultHttpsPort,
        string? explicitPinnedSha256 = null) =>
        CreateHandler(profileId, host: null, port, explicitPinnedSha256);

    public SocketsHttpHandler CreateHandler(
        Guid profileId,
        string? host,
        int port,
        string? explicitPinnedSha256 = null)
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (sender, certificate, _, sslPolicyErrors) =>
                    ValidateCertificate(profileId, host, port, sender, certificate, sslPolicyErrors, explicitPinnedSha256),
            },
        };
    }

    /// <summary>
    /// 消费最近一次任意端点的证书审核提示（向后兼容旧调用方）。
    /// </summary>
    public CertificateReviewPrompt? ConsumeLastFailure() => ConsumeLastFailure(host: null, port: null);

    /// <summary>
    /// 线程安全地消费指定 host:port 端点的证书审核提示，避免并发连接互相覆盖或跨连接池线程丢失。
    /// </summary>
    public CertificateReviewPrompt? ConsumeLastFailure(string? host, int? port)
    {
        lock (_failureGate)
        {
            if (!string.IsNullOrWhiteSpace(host) && port is > 0)
            {
                var key = BuildEndpointKey(host, port.Value);
                if (_failuresByEndpoint.Remove(key, out var endpointPrompt))
                {
                    if (Equals(_lastFailure, endpointPrompt))
                    {
                        _lastFailure = null;
                    }

                    return endpointPrompt;
                }

                // 若握手回调中 TargetHostName 为空，兜底检查同端口无主机键记录。
                var fallbackKey = BuildEndpointKey(string.Empty, port.Value);
                if (_failuresByEndpoint.Remove(fallbackKey, out var fallbackPrompt))
                {
                    if (Equals(_lastFailure, fallbackPrompt))
                    {
                        _lastFailure = null;
                    }

                    return fallbackPrompt;
                }

                return null;
            }

            var prompt = _lastFailure;
            _lastFailure = null;
            if (prompt is not null)
            {
                _failuresByEndpoint.Remove(BuildEndpointKey(prompt.Host, prompt.Port));
            }

            return prompt;
        }
    }

    /// <summary>
    /// 只读查看指定端点的最近一次证书审核提示（不消费）。
    /// </summary>
    public CertificateReviewPrompt? PeekLastFailure(string host, int port)
    {
        lock (_failureGate)
        {
            return _failuresByEndpoint.TryGetValue(BuildEndpointKey(host, port), out var prompt) ? prompt : null;
        }
    }

    /// <summary>
    /// 实例级证书校验入口，供 WebSocket（如 Synology Chat / VMM 控制台）复用并自动记录审核上下文。
    /// </summary>
    public bool ValidateServerCertificate(
        Guid profileId,
        string host,
        int port,
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? explicitPinnedSha256 = null)
    {
        var accepted = ValidateServerCertificate(
            _pinStore,
            profileId,
            host,
            port,
            certificate,
            sslPolicyErrors,
            explicitPinnedSha256,
            out var failurePrompt);

        RecordValidationOutcome(host, port, accepted, failurePrompt);
        return accepted;
    }

    /// <summary>
    /// 静态可复用证书 SHA-256 指纹校验逻辑，供 HTTP 传输、DsmChatRealtimeClient 与 VMM WSS 桥共享一致信任规则。
    /// </summary>
    public static bool ValidateServerCertificate(
        ICertificatePinStore pinStore,
        Guid profileId,
        string host,
        int port,
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? explicitPinnedSha256 = null) =>
        ValidateServerCertificate(
            pinStore,
            profileId,
            host,
            port,
            certificate,
            sslPolicyErrors,
            explicitPinnedSha256,
            out _);

    /// <summary>
    /// 静态可复用证书 SHA-256 指纹校验逻辑，失败时通过 out 参数输出结构化审核上下文。
    /// </summary>
    public static bool ValidateServerCertificate(
        ICertificatePinStore pinStore,
        Guid profileId,
        string host,
        int port,
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? explicitPinnedSha256,
        out CertificateReviewPrompt? failurePrompt)
    {
        ArgumentNullException.ThrowIfNull(pinStore);
        failurePrompt = null;
        if (certificate is null)
        {
            return false;
        }

        var normalizedHost = host?.Trim() ?? string.Empty;
        X509Certificate2? ownedCert = null;
        try
        {
            var cert2 = certificate as X509Certificate2;
            if (cert2 is null)
            {
                ownedCert = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                cert2 = ownedCert;
            }

            var presentedSha256 = Convert.ToHexString(cert2.GetCertHash(HashAlgorithmName.SHA256));
            var pinned = NasProfile.NormalizeFingerprint(explicitPinnedSha256)
                ?? (!string.IsNullOrEmpty(normalizedHost) ? pinStore.GetPinnedFingerprint(normalizedHost, port) : null);

            if (pinned is not null)
            {
                if (string.Equals(presentedSha256, pinned, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                failurePrompt = new CertificateReviewPrompt(
                    profileId,
                    normalizedHost,
                    port,
                    cert2.Subject,
                    cert2.Issuer,
                    new DateTimeOffset(cert2.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                    new DateTimeOffset(cert2.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                    presentedSha256,
                    pinned,
                    CertificateTrustFailureKind.PinnedCertificateChanged);
                return false;
            }

            if (sslPolicyErrors == SslPolicyErrors.None)
            {
                return true;
            }

            failurePrompt = new CertificateReviewPrompt(
                profileId,
                normalizedHost,
                port,
                cert2.Subject,
                cert2.Issuer,
                new DateTimeOffset(cert2.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                new DateTimeOffset(cert2.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                presentedSha256,
                null,
                CertificateTrustFailureKind.UntrustedCertificate);
            return false;
        }
        finally
        {
            ownedCert?.Dispose();
        }
    }

    internal bool ValidateCertificate(
        Guid profileId,
        int port,
        object sender,
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? explicitPinnedSha256) =>
        ValidateCertificate(profileId, fallbackHost: null, port, sender, certificate, sslPolicyErrors, explicitPinnedSha256);

    internal bool ValidateCertificate(
        Guid profileId,
        string? fallbackHost,
        int port,
        object sender,
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? explicitPinnedSha256)
    {
        var targetHost = (sender as SslStream)?.TargetHostName;
        var effectiveHost = !string.IsNullOrWhiteSpace(targetHost)
            ? targetHost
            : (fallbackHost?.Trim() ?? string.Empty);

        var accepted = ValidateServerCertificate(
            _pinStore,
            profileId,
            effectiveHost,
            port,
            certificate,
            sslPolicyErrors,
            explicitPinnedSha256,
            out var failurePrompt);

        RecordValidationOutcome(effectiveHost, port, accepted, failurePrompt);
        return accepted;
    }

    private void RecordValidationOutcome(
        string host,
        int port,
        bool accepted,
        CertificateReviewPrompt? failurePrompt)
    {
        var key = BuildEndpointKey(host, port);
        lock (_failureGate)
        {
            if (accepted)
            {
                if (_failuresByEndpoint.Remove(key, out var cleared) && Equals(_lastFailure, cleared))
                {
                    _lastFailure = null;
                }

                return;
            }

            if (failurePrompt is not null)
            {
                _failuresByEndpoint[key] = failurePrompt;
                _lastFailure = failurePrompt;
            }
        }
    }

    private static string BuildEndpointKey(string host, int port) =>
        $"{host.Trim().ToLowerInvariant()}:{port}";
}
