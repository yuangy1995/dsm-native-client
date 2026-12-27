using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Infrastructure.Discovery;

public sealed record QuickConnectCandidate(string Host, int Port, ConnectionRoute Route);

/// <summary>
/// QuickConnect 路由解析器，完整对齐 apple/Packages/DsmNetwork/Sources/DsmQuickConnectResolver.swift：
/// - 中国区优先 global.quickconnect.cn，自动追踪 sites 区域转介队列（上限 8）；
/// - 收集 smartdns.lan 与 smartdns.host 直连候选；
/// - 直连不可达时向 env.control_host 发送 request_tunnel，构造 &lt;id&gt;.&lt;region&gt;.quickconnect.&lt;cn|to&gt;:443 并调用 pingpong_path 核对 ezid 激活隧道；
/// - 绝不向 QuickConnect 服务器发送 NAS 账号、密码或 SID。
/// </summary>
public sealed class DsmQuickConnectResolver : IDisposable
{
    private static readonly string[] AllowedControlHostSuffixes = [".quickconnect.to", ".quickconnect.cn"];

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly IReadOnlyList<Uri> _initialControlUrls;

    public DsmQuickConnectResolver(HttpClient? httpClient = null)
    {
        _ownsClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(8),
        })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

        var isChina = string.Equals(RegionInfo.CurrentRegion.TwoLetterISORegionName, "CN", StringComparison.OrdinalIgnoreCase);
        _initialControlUrls = isChina
            ? [new Uri("https://global.quickconnect.cn/Serv.php"), new Uri("https://global.quickconnect.to/Serv.php")]
            : [new Uri("https://global.quickconnect.to/Serv.php"), new Uri("https://global.quickconnect.cn/Serv.php")];
    }

    public async Task<(IReadOnlyList<QuickConnectCandidate> Candidates, string? ControlHost)> ResolveServerInfoAsync(
        string quickConnectId,
        CancellationToken cancellationToken = default)
    {
        var serverId = NormalizeQuickConnectId(quickConnectId);
        var json = await QueryServerInfoWithReferralsAsync(serverId, cancellationToken).ConfigureAwait(false);
        return DecodeDirectCandidatesAndControlHost(json);
    }

    public async Task<IReadOnlyList<QuickConnectCandidate>> ResolveDirectCandidatesAsync(
        string quickConnectId,
        CancellationToken cancellationToken = default)
    {
        var (candidates, _) = await ResolveServerInfoAsync(quickConnectId, cancellationToken).ConfigureAwait(false);
        return candidates;
    }

    public async Task<QuickConnectCandidate?> RequestRelayAsync(
        string quickConnectId,
        string? knownControlHost = null,
        CancellationToken cancellationToken = default)
    {
        var serverId = NormalizeQuickConnectId(quickConnectId);
        var controlHost = knownControlHost;
        if (string.IsNullOrWhiteSpace(controlHost) || !IsAllowedControlHost(controlHost))
        {
            var (_, resolvedHost) = await ResolveServerInfoAsync(serverId, cancellationToken).ConfigureAwait(false);
            controlHost = resolvedHost;
        }

        if (string.IsNullOrWhiteSpace(controlHost) || !IsAllowedControlHost(controlHost))
        {
            return null;
        }

        var controlUrl = new Uri($"https://{controlHost.Trim().ToLowerInvariant()}/Serv.php");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var body = await SendCommandAsync(controlUrl, "request_tunnel", stopWhenSuccess: true, serverId, cancellationToken)
                    .ConfigureAwait(false);
                var descriptor = DecodeRelayDescriptor(body, serverId);
                if (descriptor is null)
                {
                    continue;
                }

                await VerifyRelayAsync(descriptor.Value.Host, descriptor.Value.ServerId, descriptor.Value.PingPongPath, cancellationToken)
                    .ConfigureAwait(false);
                return new QuickConnectCandidate(descriptor.Value.Host, 443, ConnectionRoute.QuickConnect);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                if (attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt + 1), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return null;
    }

    private async Task<string> QueryServerInfoWithReferralsAsync(string serverId, CancellationToken cancellationToken)
    {
        var pending = new Queue<Uri>(_initialControlUrls);
        var seen = new HashSet<string>(_initialControlUrls.Select(static u => u.AbsoluteUri), StringComparer.OrdinalIgnoreCase);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var url = pending.Dequeue();
            try
            {
                var body = await SendCommandAsync(url, "get_server_info", stopWhenSuccess: false, serverId, cancellationToken)
                    .ConfigureAwait(false);

                using var doc = JsonDocument.Parse(body);
                var items = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.EnumerateArray().ToArray()
                    : [doc.RootElement];

                if (items.Any(static r => r.TryGetProperty("errno", out var e) && e.TryGetInt32(out var code) && code == 0))
                {
                    return body;
                }

                foreach (var item in items)
                {
                    if (item.TryGetProperty("sites", out var sitesProp) && sitesProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var site in sitesProp.EnumerateArray())
                        {
                            var host = site.GetString()?.Trim().ToLowerInvariant();
                            if (!string.IsNullOrEmpty(host) && IsAllowedControlHost(host) && seen.Count < 8)
                            {
                                var siteUri = new Uri($"https://{host}/Serv.php");
                                if (seen.Add(siteUri.AbsoluteUri))
                                {
                                    pending.Enqueue(siteUri);
                                }
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 当前控制节点失败时继续尝试队列中的其他区域节点。
            }
        }

        throw new AppErrorException(AppErrorCategory.NetworkUnavailable, true, "ErrorNetworkUnavailable");
    }

    private async Task<string> SendCommandAsync(
        Uri endpoint,
        string command,
        bool stopWhenSuccess,
        string serverId,
        CancellationToken cancellationToken)
    {
        var payload = new[]
        {
            new
            {
                version = 1,
                command,
                stop_when_error = false,
                stop_when_success = stopWhenSuccess,
                id = "mainapp_https",
                serverID = serverId,
                is_gofile = false,
                path = string.Empty,
            },
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _httpClient.PostAsync(endpoint, content, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static (IReadOnlyList<QuickConnectCandidate> Candidates, string? ControlHost)
        DecodeDirectCandidatesAndControlHost(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToArray()
            : [doc.RootElement];

        var candidates = new List<QuickConnectCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? controlHost = null;

        foreach (var item in items)
        {
            if (!item.TryGetProperty("errno", out var errnoProp) || !errnoProp.TryGetInt32(out var errno) || errno != 0)
            {
                continue;
            }

            if (item.TryGetProperty("env", out var env) &&
                env.ValueKind == JsonValueKind.Object &&
                env.TryGetProperty("control_host", out var controlHostProp) &&
                controlHostProp.GetString() is { Length: > 0 } host &&
                IsAllowedControlHost(host))
            {
                controlHost ??= host.Trim().ToLowerInvariant();
            }

            var port = NasProfile.DefaultHttpsPort;
            if (item.TryGetProperty("service", out var service) &&
                service.ValueKind == JsonValueKind.Object &&
                service.TryGetProperty("port", out var portProp) &&
                portProp.TryGetInt32(out var parsedPort) &&
                parsedPort is >= 1 and <= 65535)
            {
                port = parsedPort;
            }

            if (item.TryGetProperty("smartdns", out var smartDns) && smartDns.ValueKind == JsonValueKind.Object)
            {
                if (smartDns.TryGetProperty("lan", out var lanArray) && lanArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var lanEntry in lanArray.EnumerateArray())
                    {
                        if (lanEntry.GetString() is { Length: > 0 } lanHost &&
                            seen.Add($"{lanHost}:{port}"))
                        {
                            candidates.Add(new QuickConnectCandidate(lanHost.Trim().ToLowerInvariant(), port, ConnectionRoute.Local));
                        }
                    }
                }

                if (smartDns.TryGetProperty("host", out var externalHostProp) &&
                    externalHostProp.GetString() is { Length: > 0 } externalHost &&
                    seen.Add($"{externalHost}:{port}"))
                {
                    candidates.Add(new QuickConnectCandidate(externalHost.Trim().ToLowerInvariant(), port, ConnectionRoute.External));
                }
            }
        }

        return (candidates, controlHost);
    }

    internal static (string Host, string ServerId, string PingPongPath)? DecodeRelayDescriptor(
        string body,
        string quickConnectId)
    {
        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToArray()
            : [doc.RootElement];

        foreach (var item in items)
        {
            if (!item.TryGetProperty("errno", out var errnoProp) || !errnoProp.TryGetInt32(out var errno) || errno != 0)
            {
                continue;
            }

            if (!item.TryGetProperty("service", out var service) || service.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var relayIp = service.TryGetProperty("relay_ip", out var rip) ? rip.GetString() : null;
            if (string.IsNullOrWhiteSpace(relayIp))
            {
                continue;
            }

            var serverId = item.TryGetProperty("server", out var srv) && srv.ValueKind == JsonValueKind.Object &&
                           srv.TryGetProperty("serverID", out var sidProp)
                ? sidProp.GetString()
                : null;
            var pingPongPath = srv.ValueKind == JsonValueKind.Object &&
                               srv.TryGetProperty("pingpong_path", out var ppProp) &&
                               ppProp.GetString() is { Length: > 0 } pp
                ? pp
                : "/webman/pingpong.cgi?action=cors&quickconnect=true";

            if (string.IsNullOrWhiteSpace(serverId) ||
                !item.TryGetProperty("env", out var env) || env.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var region = env.TryGetProperty("relay_region", out var regProp) ? regProp.GetString()?.Trim().ToLowerInvariant() : null;
            var controlHost = env.TryGetProperty("control_host", out var chProp) ? chProp.GetString()?.Trim().ToLowerInvariant() : null;
            if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(controlHost) || !IsAllowedControlHost(controlHost))
            {
                continue;
            }

            var topDomain = controlHost.EndsWith(".quickconnect.cn", StringComparison.OrdinalIgnoreCase) ? "cn" : "to";
            var relayHost = $"{quickConnectId.Trim().ToLowerInvariant()}.{region}.quickconnect.{topDomain}";
            return (relayHost, serverId, pingPongPath);
        }

        return null;
    }

    private async Task VerifyRelayAsync(string relayHost, string serverId, string pingPongPath, CancellationToken ct)
    {
        if (!pingPongPath.StartsWith('/') || pingPongPath.Contains("://", StringComparison.Ordinal))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        var expectedEzid = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(serverId))).ToLowerInvariant();
        var pingUri = new Uri($"https://{relayHost}{pingPongPath}");

        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                using var response = await _httpClient.GetAsync(pingUri, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.TryGetProperty("ezid", out var ezidProp) &&
                        string.Equals(ezidProp.GetString(), expectedEzid, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 中继隧道就绪前短暂重试
            }

            if (attempt < 5)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
        }

        throw new AppErrorException(AppErrorCategory.NetworkUnavailable, true, "ErrorNetworkUnavailable");
    }

    internal static bool IsAllowedControlHost(string host)
    {
        var trimmed = host.Trim();
        return AllowedControlHostSuffixes.Any(suffix =>
            trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeQuickConnectId(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest");
        }

        return trimmed;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
