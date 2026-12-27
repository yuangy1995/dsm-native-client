namespace LanStash.Domain.Auth;

public sealed record ParsedNasAddress(string Host, int Port, int? PortOverride, bool IsQuickConnect);

/// <summary>
/// 对齐 macOS NasAddressParser：智能解析用户输入的主机地址、端口、HTTPS URL 或 QuickConnect ID/链接。
/// </summary>
public static class NasAddressParser
{
    public static ParsedNasAddress Parse(string rawInput, int? fallbackPort = null)
    {
        var trimmed = rawInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new NasProfileValidationException(NasProfileValidationError.InvalidHost);
        }

        // 支持粘贴 QuickConnect 链接（如 https://quickconnect.cn/myid 或 quickconnect.to/myid）
        if (TryExtractQuickConnectFromUrl(trimmed, out var qcId))
        {
            return new ParsedNasAddress(qcId, NasProfile.DefaultHttpsPort, null, IsQuickConnect: true);
        }

        // 支持带 https:// 或 http:// 的完整地址（内部统一强制 HTTPS）
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new NasProfileValidationException(NasProfileValidationError.InvalidHost);
            }

            var port = uri.IsDefaultPort ? (fallbackPort ?? NasProfile.DefaultHttpsPort) : uri.Port;
            var portOverride = port == NasProfile.DefaultHttpsPort ? null : (int?)port;
            return new ParsedNasAddress(uri.Host, port, portOverride, IsQuickConnect: false);
        }

        // 支持 host:port 形式（排除裸 IPv6）
        var lastColon = trimmed.LastIndexOf(':');
        if (lastColon > 0 && trimmed.IndexOf(':') == lastColon && int.TryParse(trimmed[(lastColon + 1)..], out var parsedPort))
        {
            var hostOnly = trimmed[..lastColon].Trim();
            if (parsedPort is < 1 or > 65535)
            {
                throw new NasProfileValidationException(NasProfileValidationError.InvalidPort);
            }

            var portOverride = parsedPort == NasProfile.DefaultHttpsPort ? null : (int?)parsedPort;
            return new ParsedNasAddress(hostOnly, parsedPort, portOverride, IsQuickConnect: false);
        }

        var isQc = !trimmed.Contains('.', StringComparison.Ordinal) &&
                   !trimmed.Contains(':', StringComparison.Ordinal) &&
                   !string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase);

        var finalPort = fallbackPort ?? NasProfile.DefaultHttpsPort;
        var finalOverride = finalPort == NasProfile.DefaultHttpsPort ? null : (int?)finalPort;
        return new ParsedNasAddress(trimmed, finalPort, finalOverride, isQc);
    }

    private static bool TryExtractQuickConnectFromUrl(string input, out string quickConnectId)
    {
        quickConnectId = string.Empty;
        var candidate = input.Contains("://", StringComparison.Ordinal) ? input : $"https://{input}";
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host is "quickconnect.to" or "quickconnect.cn")
        {
            var seg = uri.AbsolutePath.Trim('/');
            if (!string.IsNullOrEmpty(seg) && !seg.Contains('/'))
            {
                quickConnectId = seg;
                return true;
            }
        }

        return false;
    }
}
