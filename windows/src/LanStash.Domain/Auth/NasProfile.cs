namespace LanStash.Domain.Auth;

public enum ConnectionRoute
{
    Local,
    External,
    QuickConnect,
}

public enum NasProfileValidationError
{
    EmptyDisplayName,
    InvalidHost,
    InvalidPort,
    InvalidCertificateFingerprint,
}

public sealed class NasProfileValidationException(NasProfileValidationError reason)
    : Exception(reason.ToString())
{
    public NasProfileValidationError Reason { get; } = reason;
}

/// <summary>
/// NAS 连接配置模型，严格校验主机名、端口与 SHA-256 证书指纹格式，对齐 macOS NasProfile。
/// </summary>
public sealed record NasProfile
{
    public const int DefaultHttpsPort = 5001;

    public Guid Id { get; }
    public string DisplayName { get; }
    public string Host { get; }
    public int Port { get; }
    public int? PortOverride { get; }
    public string? UsernameHint { get; }
    public string? PinnedCertificateSha256 { get; }
    public string? LastDsmBuild { get; }
    public bool AutoLoginEnabled { get; }
    public bool RememberDeviceEnabled { get; }

    public NasProfile(
        Guid id,
        string displayName,
        string host,
        int port = DefaultHttpsPort,
        int? portOverride = null,
        string? usernameHint = null,
        string? pinnedCertificateSha256 = null,
        string? lastDsmBuild = null,
        bool autoLoginEnabled = false,
        bool rememberDeviceEnabled = false)
    {
        var normalizedName = displayName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedName))
        {
            throw new NasProfileValidationException(NasProfileValidationError.EmptyDisplayName);
        }

        var normalizedHost = host?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedHost) ||
            normalizedHost.Contains("://", StringComparison.Ordinal) ||
            normalizedHost.IndexOfAny(['/', '?', '#', '@', ' ', '\t', '\r', '\n']) >= 0)
        {
            throw new NasProfileValidationException(NasProfileValidationError.InvalidHost);
        }

        if (port is < 1 or > 65535)
        {
            throw new NasProfileValidationException(NasProfileValidationError.InvalidPort);
        }

        if (portOverride is < 1 or > 65535)
        {
            throw new NasProfileValidationException(NasProfileValidationError.InvalidPort);
        }

        var normalizedFingerprint = NormalizeFingerprint(pinnedCertificateSha256);
        if (normalizedFingerprint is not null && !IsValidSha256Hex(normalizedFingerprint))
        {
            throw new NasProfileValidationException(NasProfileValidationError.InvalidCertificateFingerprint);
        }

        Id = id == Guid.Empty ? Guid.NewGuid() : id;
        DisplayName = normalizedName;
        Host = normalizedHost;
        Port = port;
        PortOverride = portOverride;
        UsernameHint = string.IsNullOrWhiteSpace(usernameHint) ? null : usernameHint.Trim();
        PinnedCertificateSha256 = normalizedFingerprint;
        LastDsmBuild = string.IsNullOrWhiteSpace(lastDsmBuild) ? null : lastDsmBuild.Trim();
        AutoLoginEnabled = autoLoginEnabled;
        RememberDeviceEnabled = rememberDeviceEnabled;
    }

    public int EffectivePort => PortOverride ?? Port;

    public bool IsQuickConnectCandidate =>
        !Host.Contains('.', StringComparison.Ordinal) &&
        !Host.Contains(':', StringComparison.Ordinal) &&
        !string.Equals(Host, "localhost", StringComparison.OrdinalIgnoreCase);

    public Uri BuildBaseUri(int? overridePort = null)
    {
        var targetPort = overridePort ?? EffectivePort;
        var hostForUri = Host.Contains(':', StringComparison.Ordinal) && !Host.StartsWith('[')
            ? $"[{Host}]"
            : Host;
        return new Uri($"https://{hostForUri}:{targetPort}/", UriKind.Absolute);
    }

    public NasProfile WithPinnedCertificate(string? sha256) =>
        new(Id, DisplayName, Host, Port, PortOverride, UsernameHint, sha256, LastDsmBuild, AutoLoginEnabled, RememberDeviceEnabled);

    public NasProfile WithDisplayName(string displayName) =>
        new(Id, displayName, Host, Port, PortOverride, UsernameHint, PinnedCertificateSha256, LastDsmBuild, AutoLoginEnabled, RememberDeviceEnabled);

    public NasProfile WithAutoLogin(bool enabled) =>
        new(Id, DisplayName, Host, Port, PortOverride, UsernameHint, PinnedCertificateSha256, LastDsmBuild, enabled, RememberDeviceEnabled);

    public NasProfile WithRememberDevice(bool enabled) =>
        new(Id, DisplayName, Host, Port, PortOverride, UsernameHint, PinnedCertificateSha256, LastDsmBuild, AutoLoginEnabled, enabled);

    public static string? NormalizeFingerprint(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToUpperInvariant();
    }

    public static bool IsValidSha256Hex(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            var isHex = (ch is >= '0' and <= '9') || (ch is >= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
