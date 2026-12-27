namespace LanStash.Domain.Auth;

public enum CertificateTrustFailureKind
{
    UntrustedCertificate,
    PinnedCertificateChanged,
}

/// <summary>
/// 证书核对上下文，用于在自签名证书或指纹变更时向用户展示格式化 SHA-256 指纹。
/// </summary>
public sealed record CertificateReviewPrompt(
    Guid ProfileId,
    string Host,
    int Port,
    string Subject,
    string Issuer,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    string PresentedSha256,
    string? ExpectedPinnedSha256,
    CertificateTrustFailureKind FailureKind)
{
    public string FormattedPresentedFingerprint => FormatFingerprint(PresentedSha256);

    public string? FormattedExpectedFingerprint =>
        ExpectedPinnedSha256 is null ? null : FormatFingerprint(ExpectedPinnedSha256);

    public static string FormatFingerprint(string sha256)
    {
        var normalized = NasProfile.NormalizeFingerprint(sha256) ?? string.Empty;
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var pairs = new List<string>(normalized.Length / 2 + 1);
        for (var index = 0; index < normalized.Length; index += 2)
        {
            var length = Math.Min(2, normalized.Length - index);
            pairs.Add(normalized.Substring(index, length));
        }

        return string.Join(':', pairs);
    }
}

public sealed class CertificateTrustRequiredException(CertificateReviewPrompt prompt)
    : Exception(prompt.FailureKind.ToString())
{
    public CertificateReviewPrompt Prompt { get; } = prompt;
}

/// <summary>
/// 单条已钉扎的服务器证书指纹记录，用于设置页展示与吊销管理。
/// </summary>
public sealed record CertificatePinEntry(
    string HostPortKey,
    string Host,
    int Port,
    string FingerprintSha256)
{
    public string FormattedFingerprint => CertificateReviewPrompt.FormatFingerprint(FingerprintSha256);
}

public interface ICertificatePinStore
{
    string? GetPinnedFingerprint(string host, int port);
    void SetPinnedFingerprint(string host, int port, string sha256);
    void RemovePinnedFingerprint(string host, int port);

    /// <summary>
    /// 指纹库修订号：每次新增、更新或吊销钉扎时单调递增，供传输层失效旧连接池。
    /// </summary>
    long Revision => 0;

    /// <summary>
    /// 列出本机全部已信任并钉扎的证书指纹记录。
    /// </summary>
    Task<IReadOnlyList<CertificatePinEntry>> ListPinsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CertificatePinEntry>>([]);

    /// <summary>
    /// 按 host:port 键吊销指定证书钉扎；若存在并已删除返回 true。
    /// </summary>
    Task<bool> RemovePinAsync(string hostPortKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}
