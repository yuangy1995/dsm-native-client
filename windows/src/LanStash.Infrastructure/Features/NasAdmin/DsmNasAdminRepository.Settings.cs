using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Infrastructure.Features.Chat;

namespace LanStash.Infrastructure.Features.NasAdmin;

/// <summary>
/// NAS 系统设置读写模块：覆盖文件服务、终端、网络与代理、物理/OVS 网口、硬件与电源（0/1 深度休眠）、
/// 电源计划（双数组）、ZRAM、远程访问（QuickConnect/UPnP）、安全（自动封锁/DoS/防火墙）、区域与 NTP、DDNS。
/// </summary>
public sealed partial class DsmNasAdminRepository
{
    public async Task<NasFileServicesSettings> GetFileServicesSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        bool? smb = null, afp = null, nfs = null, ftp = null, ftps = null, sftp = null, ssdp = null, bonjour = null, timeMachine = null;
        int? ftpPort = null, sftpPort = null, httpPort = null, httpsPort = null;
        var workgroup = string.Empty;
        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.FileServ.SMB", out var smbCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, smbCap.Path, smbCap.Name, "get", Math.Min(3, smbCap.MaxVersion), smbCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                // 真实 DSM 7.2.1 主字段为 enable_samba，保留 enable_smb 历史兼容。
                smb = DsmServiceJson.ReadNullableBool(d, "enable_samba", "enable_smb");
                workgroup = DsmServiceJson.ReadString(d, "workgroup") ?? string.Empty;
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.FileServ.AFP", out var afpCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, afpCap.Path, afpCap.Name, "get", Math.Min(2, afpCap.MaxVersion), afpCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                afp = DsmServiceJson.ReadNullableBool(d, "enable_afp");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.FileServ.NFS", out var nfsCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, nfsCap.Path, nfsCap.Name, "get", Math.Min(3, nfsCap.MaxVersion), nfsCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                nfs = DsmServiceJson.ReadNullableBool(d, "enable_nfs");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.FileServ.FTP", out var ftpCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, ftpCap.Path, ftpCap.Name, "get", Math.Min(3, ftpCap.MaxVersion), ftpCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                ftp = DsmServiceJson.ReadNullableBool(d, "enable_ftp");
                ftps = DsmServiceJson.ReadNullableBool(d, "enable_ftps");
                ftpPort = DsmServiceJson.ReadNullableInt(d, "portnum");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.FileServ.FTP.SFTP", out var sftpCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, sftpCap.Path, sftpCap.Name, "get", 1, sftpCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                sftp = DsmServiceJson.ReadNullableBool(d, "enable");
                sftpPort = DsmServiceJson.ReadNullableInt(d, "portnum", "sftp_portnum");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.FileServ.ServiceDiscovery", out var sdCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, sdCap.Path, sdCap.Name, "get", 1, sdCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                ssdp = DsmServiceJson.ReadNullableBool(d, "enable_ssdp");
                bonjour = DsmServiceJson.ReadNullableBool(d, "enable_bonjour", "enable_avahi");
                timeMachine = DsmServiceJson.ReadNullableBool(d, "enable_smb_time_machine", "enable_bonjour_timemachine", "enable_timemachine");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Web.DSM", out var webCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, webCap.Path, webCap.Name, "get", Math.Min(2, webCap.MaxVersion), webCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                httpPort = DsmServiceJson.ReadNullableInt(d, "http_port");
                httpsPort = DsmServiceJson.ReadNullableInt(d, "https_port");
                ssdp ??= DsmServiceJson.ReadNullableBool(d, "enable_ssdp");
                bonjour ??= DsmServiceJson.ReadNullableBool(d, "enable_avahi", "enable_bonjour");
            }
            catch { }
        }

        return new NasFileServicesSettings(
            smb, workgroup, afp, nfs, ftp, ftps, ftpPort, sftp, sftpPort, ssdp, bonjour, timeMachine, httpPort, httpsPort);
    }

    public async Task<MutationResult> SaveFileServicesSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasFileServicesUpdate update, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        var succeeded = 0;

        if (update.SmbEnabled is not null || update.SmbWorkgroup is not null)
        {
            var cap = capabilities.Require("SYNO.Core.FileServ.SMB", 1, 3);
            var p = new Dictionary<string, string>();
            if (update.SmbEnabled is { } en) p["enable_samba"] = en ? "true" : "false";
            if (update.SmbWorkgroup is { } wg) p["workgroup"] = DsmServiceJson.EncodeString(cap.RequestFormat, wg.Trim());
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", cap.SelectedVersion!.Value, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.NfsEnabled is { } nfsEn)
        {
            var cap = capabilities.Require("SYNO.Core.FileServ.NFS", 1, 3);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", cap.SelectedVersion!.Value, cap.RequestFormat,
                new Dictionary<string, string> { ["enable_nfs"] = nfsEn ? "true" : "false" }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.FtpEnabled is not null || update.FtpsEnabled is not null || update.FtpPort is not null)
        {
            var cap = capabilities.Require("SYNO.Core.FileServ.FTP", 1, 3);
            var p = new Dictionary<string, string>();
            if (update.FtpEnabled is { } ftpEn) p["enable_ftp"] = ftpEn ? "true" : "false";
            if (update.FtpsEnabled is { } ftpsEn) p["enable_ftps"] = ftpsEn ? "true" : "false";
            if (update.FtpPort is { } port) p["portnum"] = port.ToString(CultureInfo.InvariantCulture);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.SftpEnabled is not null || update.SftpPort is not null)
        {
            var cap = capabilities.Require("SYNO.Core.FileServ.FTP.SFTP", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.SftpEnabled is { } sftpEn) p["enable"] = sftpEn ? "true" : "false";
            if (update.SftpPort is { } port) p["portnum"] = port.ToString(CultureInfo.InvariantCulture);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        var hasWebDsmCap = capabilities.TryFind("SYNO.Core.Web.DSM", out var webCapRaw);

        // DSM 7.2.1 实测：Time Machine 走 SYNO.Core.FileServ.ServiceDiscovery.set (enable_smb_time_machine)，
        // SSDP / Bonjour (Avahi) 与 HTTP/HTTPS 端口同属 SYNO.Core.Web.DSM.set v2。
        if (update.TimeMachineEnabled is not null ||
            (!hasWebDsmCap && (update.SsdpEnabled is not null || update.BonjourEnabled is not null)))
        {
            var cap = capabilities.Require("SYNO.Core.FileServ.ServiceDiscovery", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.TimeMachineEnabled is { } tm) p["enable_smb_time_machine"] = tm ? "true" : "false";
            if (!hasWebDsmCap)
            {
                if (update.SsdpEnabled is { } ssdp) p["enable_ssdp"] = ssdp ? "true" : "false";
                if (update.BonjourEnabled is { } bonjour) p["enable_bonjour"] = bonjour ? "true" : "false";
            }

            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.DsmHttpPort is not null || update.DsmHttpsPort is not null ||
            (hasWebDsmCap && (update.SsdpEnabled is not null || update.BonjourEnabled is not null)))
        {
            var cap = capabilities.Require("SYNO.Core.Web.DSM", 1, 2);
            var p = new Dictionary<string, string>();
            if (update.DsmHttpPort is { } hp) p["http_port"] = hp.ToString(CultureInfo.InvariantCulture);
            if (update.DsmHttpsPort is { } hsp) p["https_port"] = hsp.ToString(CultureInfo.InvariantCulture);
            if (update.SsdpEnabled is { } ssdp) p["enable_ssdp"] = ssdp ? "true" : "false";
            if (update.BonjourEnabled is { } bonjour) p["enable_avahi"] = bonjour ? "true" : "false";
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", cap.SelectedVersion!.Value, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (succeeded == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.file_services_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        _ = await GetFileServicesSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.file_services_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    public async Task<NasTerminalSettings> GetTerminalSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Terminal", 1, 3);
        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return new NasTerminalSettings(
            SshEnabled: DsmServiceJson.ReadBool(d, "enable_ssh"),
            SshPort: DsmServiceJson.ReadInt(d, "ssh_port"),
            TelnetEnabled: DsmServiceJson.ReadBool(d, "enable_telnet"));
    }

    public async Task<MutationResult> SaveTerminalSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasTerminalSettings desired, CancellationToken ct = default)
    {
        if (desired.SshPort is < 1 or > 65535)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.terminal_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.Terminal", 1, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", cap.SelectedVersion!.Value, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["enable_ssh"] = desired.SshEnabled ? "true" : "false",
                ["ssh_port"] = desired.SshPort.ToString(CultureInfo.InvariantCulture),
                ["enable_telnet"] = desired.TelnetEnabled ? "true" : "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var after = await GetTerminalSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return after == desired
            ? new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.terminal_save", true, true, new MutationResultCounts(1, 0, 0))
            : new MutationResult(MutationResultStatus.SubmittedButUnverified, "nas.terminal_save", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<NasNetworkSettings> GetNetworkSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        string serverName = string.Empty, gateway = string.Empty, dnsPrimary = string.Empty, dnsSecondary = string.Empty;
        bool proxyEnabled = false, proxyAuth = false, bypassLocal = true;
        string httpHost = string.Empty, httpsHost = string.Empty, proxyUser = string.Empty;
        int? httpPort = null, httpsPort = null;

        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.Network", out var netCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, netCap.Path, netCap.Name, "get", netCap.SelectedVersion ?? 1, netCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                serverName = DsmServiceJson.ReadString(d, "server_name") ?? string.Empty;
                gateway = DsmServiceJson.ReadString(d, "gateway") ?? string.Empty;
                dnsPrimary = DsmServiceJson.ReadString(d, "dns_primary") ?? string.Empty;
                dnsSecondary = DsmServiceJson.ReadString(d, "dns_secondary") ?? string.Empty;
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Network.Proxy", out var proxyCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, proxyCap.Path, proxyCap.Name, "get", 1, proxyCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                proxyEnabled = DsmServiceJson.ReadBool(d, "enable");
                httpHost = DsmServiceJson.ReadString(d, "http_host") ?? string.Empty;
                httpPort = DsmServiceJson.ReadNullableInt(d, "http_port");
                httpsHost = DsmServiceJson.ReadString(d, "https_host") ?? string.Empty;
                httpsPort = DsmServiceJson.ReadNullableInt(d, "https_port");
                proxyAuth = DsmServiceJson.ReadBool(d, "auth_enabled", "enable_auth");
                proxyUser = DsmServiceJson.ReadString(d, "proxy_user", "username") ?? string.Empty;
                bypassLocal = DsmServiceJson.ReadNullableBool(d, "bypass_local", "enable_bypass") ?? true;
            }
            catch { }
        }

        return new NasNetworkSettings(
            serverName, gateway, dnsPrimary, dnsSecondary,
            proxyEnabled, httpHost, httpPort, httpsHost, httpsPort, proxyAuth, proxyUser, bypassLocal);
    }

    public async Task<MutationResult> SaveNetworkProxySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasProxyUpdate desired, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Network.Proxy", 1, 1);
        var p = new Dictionary<string, string>
        {
            ["enable"] = desired.ProxyEnabled ? "true" : "false",
            ["http_host"] = DsmServiceJson.EncodeString(cap.RequestFormat, desired.HttpProxyHost ?? string.Empty),
            ["https_host"] = DsmServiceJson.EncodeString(cap.RequestFormat, desired.HttpsProxyHost ?? string.Empty),
            ["auth_enabled"] = desired.ProxyAuthEnabled ? "true" : "false",
            ["bypass_local"] = desired.BypassLocal ? "true" : "false",
        };
        if (desired.ProxyEnabled && desired.HttpProxyPort is > 0)
        {
            p["http_port"] = desired.HttpProxyPort.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (desired.ProxyEnabled && desired.HttpsProxyPort is > 0)
        {
            p["https_port"] = desired.HttpsProxyPort.Value.ToString(CultureInfo.InvariantCulture);
        }
        if (desired.ProxyAuthEnabled && !string.IsNullOrEmpty(desired.ProxyUsername))
        {
            p["proxy_user"] = DsmServiceJson.EncodeString(cap.RequestFormat, desired.ProxyUsername);
        }

        if (desired.ProxyAuthEnabled && !string.IsNullOrEmpty(desired.ProxyPassword))
        {
            p["proxy_pwd"] = DsmServiceJson.EncodeString(cap.RequestFormat, desired.ProxyPassword);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        _ = await GetNetworkSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.proxy_save", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<NasEthernetInterface>> ListEthernetInterfacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.Network.Ethernet", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", Math.Min(2, cap.MaxVersion), cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var list = ParseEthernetInterfaces(d).ToList();
        if (list.Count == 0 || list.All(static i => !string.IsNullOrWhiteSpace(i.MacAddress)))
        {
            return list;
        }

        // 当 Ethernet.list 省略 MAC 时（尤其 Open vSwitch 的 ovs_eth* 网卡），按能力依次通过
        // SYNO.Core.System.info(type=network) 的 nif[]、Ethernet.get v1（含剥离 ovs_ 前缀后的物理网口）、
        // SYNO.Core.Network.Interface.list 与 SystemHealth.interfaces 补全，任何单接口失败均不阻断主列表。
        var macByIfname = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (capabilities.TryFind("SYNO.Core.System", out var sysCap))
        {
            try
            {
                var netInfo = await client.SendJsonAsync(
                    profile, sysCap.Path, sysCap.Name, "info", sysCap.SelectedVersion ?? Math.Min(3, sysCap.MaxVersion), sysCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["type"] = DsmServiceJson.EncodeString(sysCap.RequestFormat, "network"),
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);
                CollectInterfaceMacs(netInfo, macByIfname, "nif", "interfaces");
            }
            catch
            {
                // System.info(type=network) 不可用时继续尝试其余网卡接口。
            }
        }

        ApplyMacAliasesToInterfaces(list, macByIfname);

        if (list.Any(static i => string.IsNullOrWhiteSpace(i.MacAddress)) && cap.SupportsVersion(1))
        {
            for (var idx = 0; idx < list.Count; idx++)
            {
                var iface = list[idx];
                if (!string.IsNullOrWhiteSpace(iface.MacAddress))
                {
                    continue;
                }

                var candidateIfnames = BuildEthernetQueryCandidates(iface.Id);
                foreach (var candidateIfname in candidateIfnames)
                {
                    try
                    {
                        var detail = await client.SendJsonAsync(
                            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
                            new Dictionary<string, string>
                            {
                                ["ifname"] = DsmServiceJson.EncodeString(cap.RequestFormat, candidateIfname),
                            },
                            session, cancellationToken: ct).ConfigureAwait(false);
                        var mac = ReadEthernetMac(detail);
                        if (!string.IsNullOrWhiteSpace(mac))
                        {
                            RegisterInterfaceMacAliases(macByIfname, iface.Id, mac);
                            list[idx] = iface with { MacAddress = mac };
                            break;
                        }
                    }
                    catch
                    {
                        // 单网口详情失败时继续尝试物理网卡别名或其余降级来源。
                    }
                }
            }
        }

        if (list.Any(static i => string.IsNullOrWhiteSpace(i.MacAddress)) &&
            capabilities.TryFind("SYNO.Core.Network.Interface", out var ifaceCap) &&
            ifaceCap.SupportsVersion(1))
        {
            try
            {
                var ifaceData = await client.SendJsonAsync(
                    profile, ifaceCap.Path, ifaceCap.Name, "list", 1, ifaceCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                CollectInterfaceMacs(ifaceData, macByIfname, "interfaces", "items", "nif");
            }
            catch
            {
                // Network.Interface 不可用时保持降级。
            }
        }

        if (list.Any(static i => string.IsNullOrWhiteSpace(i.MacAddress)) &&
            capabilities.TryFind("SYNO.Core.System.SystemHealth", out var healthCap) &&
            healthCap.SupportsVersion(1))
        {
            try
            {
                var healthData = await client.SendJsonAsync(
                    profile, healthCap.Path, healthCap.Name, "get", 1, healthCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                CollectInterfaceMacs(healthData, macByIfname, "interfaces", "nif");
            }
            catch
            {
                // SystemHealth 不可用时保持降级。
            }
        }

        ApplyMacAliasesToInterfaces(list, macByIfname);
        return list;
    }

    private static IReadOnlyList<string> BuildEthernetQueryCandidates(string ifname)
    {
        var trimmed = ifname.Trim();
        if (trimmed.StartsWith("ovs_", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4)
        {
            return [trimmed, trimmed[4..]];
        }

        return [trimmed];
    }

    private static void CollectInterfaceMacs(
        JsonElement container,
        Dictionary<string, string> target,
        params string[] arrayKeys)
    {
        JsonElement arr;
        if (container.ValueKind == JsonValueKind.Array)
        {
            arr = container;
        }
        else if (!DsmServiceJson.TryGetArray(container, out arr, arrayKeys))
        {
            return;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = DsmServiceJson.ReadString(item, "ifname", "id", "name");
            var mac = ReadEthernetMac(item);
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(mac))
            {
                RegisterInterfaceMacAliases(target, id, mac);
            }
        }
    }

    private static void RegisterInterfaceMacAliases(Dictionary<string, string> target, string rawIfname, string mac)
    {
        var id = rawIfname.Trim();
        if (string.IsNullOrEmpty(id)) return;

        target.TryAdd(id, mac);
        if (id.StartsWith("ovs_", StringComparison.OrdinalIgnoreCase) && id.Length > 4)
        {
            target.TryAdd(id[4..], mac);
        }
        else if (id.StartsWith("eth", StringComparison.OrdinalIgnoreCase) ||
                 id.StartsWith("bond", StringComparison.OrdinalIgnoreCase))
        {
            target.TryAdd("ovs_" + id, mac);
        }
    }

    private static void ApplyMacAliasesToInterfaces(List<NasEthernetInterface> list, Dictionary<string, string> macByIfname)
    {
        if (macByIfname.Count == 0) return;

        for (var idx = 0; idx < list.Count; idx++)
        {
            if (!string.IsNullOrWhiteSpace(list[idx].MacAddress)) continue;

            var id = list[idx].Id.Trim();
            if (macByIfname.TryGetValue(id, out var matched) ||
                (id.StartsWith("ovs_", StringComparison.OrdinalIgnoreCase) &&
                 id.Length > 4 &&
                 macByIfname.TryGetValue(id[4..], out matched)) ||
                macByIfname.TryGetValue("ovs_" + id, out matched))
            {
                list[idx] = list[idx] with { MacAddress = matched };
            }
        }
    }

    public async Task<MutationResult> SaveEthernetInterfaceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasEthernetInterface desired, CancellationToken ct = default)
    {
        if (!NasEthernetSettingsRules.IsValid(desired))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.ethernet_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // SYNO.Core.Network.Ethernet.set 仅支持 v1 且要求 configs JSON 数组包裹单网卡配置对象。
        var cap = capabilities.Require("SYNO.Core.Network.Ethernet", 1, 2);
        var cfg = new Dictionary<string, object>
        {
            ["ifname"] = desired.Id,
            ["use_dhcp"] = desired.DhcpEnabled,
            ["is_default_gateway"] = desired.IsDefaultGateway == true,
            ["mtu"] = desired.Mtu!.Value,
            ["enable_vlan"] = desired.VlanEnabled == true,
        };
        if (!desired.DhcpEnabled)
        {
            cfg["ip"] = desired.IpAddress!;
            cfg["mask"] = desired.SubnetMask!;
            cfg["gateway"] = desired.Gateway!;
            cfg["dns"] = desired.Dns!;
        }

        if (desired.VlanEnabled == true && desired.VlanId is { } vlan)
        {
            cfg["vlan_id"] = vlan;
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["configs"] = JsonSerializer.Serialize(new[] { cfg }) },
            session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.ethernet_save", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<NasHardwarePowerSettings> GetHardwarePowerSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        bool? beepFan = null, beepVol = null, sataDeep = null, eunitDeep = null, hibLog = null, ignoreNb = null, autoOff = null, powerRec = null, upsEn = null;
        int? fanMode = null, hdIdle = null, usbIdle = null, led = null, upsDelay = null, upsCharge = null, upsRuntime = null;
        string? upsMode = null;

        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.Hardware.BeepControl", out var beepCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, beepCap.Path, beepCap.Name, "get", 1, beepCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                beepFan = DsmServiceJson.ReadNullableBool(d, "fan_fail");
                beepVol = DsmServiceJson.ReadNullableBool(d, "volume_or_cache_crash", "volume_crash");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.FanSpeed", out var fanCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, fanCap.Path, fanCap.Name, "get", 1, fanCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                fanMode = ParseFanSpeedMode(d);
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.Hibernation", out var hibCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, hibCap.Path, hibCap.Name, "get", 1, hibCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                hdIdle = DsmServiceJson.ReadNullableInt(d, "internal_hd_idletime");
                usbIdle = DsmServiceJson.ReadNullableInt(d, "usb_idletime");
                // 深度休眠实测返回 0/1 整型，ReadNullableBool 精确解析 0/1。
                sataDeep = DsmServiceJson.ReadNullableBool(d, "sata_deep_sleep");
                eunitDeep = DsmServiceJson.ReadNullableBool(d, "eunit_deep_sleep");
                hibLog = DsmServiceJson.ReadNullableBool(d, "enable_log");
                ignoreNb = DsmServiceJson.ReadNullableBool(d, "ignore_netbios_broadcast");
                autoOff = DsmServiceJson.ReadNullableBool(d, "auto_poweroff_enable");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.Led.Brightness", out var ledCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, ledCap.Path, ledCap.Name, "get", 1, ledCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                led = DsmServiceJson.ReadNullableInt(d, "led_brightness", "brightness", "value");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.PowerRecovery", out var recCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, recCap.Path, recCap.Name, "get", 1, recCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                powerRec = DsmServiceJson.ReadNullableBool(d, "rc_power_config", "enable");
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.ExternalDevice.UPS", out var upsCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, upsCap.Path, upsCap.Name, "get", 1, upsCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                upsEn = DsmServiceJson.ReadNullableBool(d, "enable");
                upsMode = DsmServiceJson.ReadString(d, "mode");
                upsDelay = DsmServiceJson.ReadNullableInt(d, "delay_time");
                upsCharge = DsmServiceJson.ReadNullableInt(d, "charge");
                upsRuntime = DsmServiceJson.ReadNullableInt(d, "runtime");
            }
            catch { }
        }

        return new NasHardwarePowerSettings(
            beepFan, beepVol, fanMode, hdIdle, usbIdle, sataDeep, eunitDeep, hibLog, ignoreNb, autoOff,
            led, powerRec, upsEn, upsMode, upsDelay, upsCharge, upsRuntime);
    }

    public async Task<MutationResult> SaveHardwarePowerSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasHardwarePowerUpdate update, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        var succeeded = 0;

        if (update.BeepOnFanFail is not null || update.BeepOnVolumeCrash is not null)
        {
            var cap = capabilities.Require("SYNO.Core.Hardware.BeepControl", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.BeepOnFanFail is { } bf) p["fan_fail"] = bf ? "true" : "false";
            if (update.BeepOnVolumeCrash is { } bv) p["volume_or_cache_crash"] = bv ? "true" : "false";
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.FanSpeedMode is { } fanMode)
        {
            var cap = capabilities.Require("SYNO.Core.Hardware.FanSpeed", 1, 1);
            var modeToken = fanMode switch
            {
                1 => "fullfan",
                2 => "coolfan",
                _ => "quietfan",
            };
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["dual_fan_speed"] = DsmServiceJson.EncodeString(cap.RequestFormat, modeToken) }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.InternalHdIdleMinutes is not null || update.UsbIdleMinutes is not null ||
            update.SataDeepSleep is not null || update.EunitDeepSleep is not null ||
            update.EnableHibernationLog is not null || update.IgnoreNetbiosBroadcast is not null ||
            update.AutoPoweroffEnabled is not null)
        {
            var cap = capabilities.Require("SYNO.Core.Hardware.Hibernation", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.InternalHdIdleMinutes is { } hd) p["internal_hd_idletime"] = hd.ToString(CultureInfo.InvariantCulture);
            if (update.UsbIdleMinutes is { } usb) p["usb_idletime"] = usb.ToString(CultureInfo.InvariantCulture);
            // 严格遵守实测契约：深度休眠字段必须以整型 0/1 提交，而非布尔。
            if (update.SataDeepSleep is { } sata) p["sata_deep_sleep"] = sata ? "1" : "0";
            if (update.EunitDeepSleep is { } eunit) p["eunit_deep_sleep"] = eunit ? "1" : "0";
            if (update.EnableHibernationLog is { } log) p["enable_log"] = log ? "true" : "false";
            if (update.IgnoreNetbiosBroadcast is { } nb) p["ignore_netbios_broadcast"] = nb ? "true" : "false";
            if (update.AutoPoweroffEnabled is { } autoOff) p["auto_poweroff_enable"] = autoOff ? "true" : "false";
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.LedBrightness is { } led)
        {
            var cap = capabilities.Require("SYNO.Core.Hardware.Led.Brightness", 1, 1);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set_current_brightness", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["led_brightness"] = led.ToString(CultureInfo.InvariantCulture) }, session, cancellationToken: ct).ConfigureAwait(false);
            try
            {
                await client.SendJsonAsync(profile, cap.Path, cap.Name, "update", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
            }
            catch
            {
                // 部分机型在 set_current_brightness 后无需或不支持 update 提交。
            }

            succeeded++;
        }

        if (update.PowerRecoveryEnabled is { } rec)
        {
            var cap = capabilities.Require("SYNO.Core.Hardware.PowerRecovery", 1, 1);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["rc_power_config"] = rec ? "true" : "false" }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.UpsEnabled is not null || update.UpsMode is not null || update.UpsDelaySeconds is not null)
        {
            var cap = capabilities.Require("SYNO.Core.ExternalDevice.UPS", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.UpsEnabled is { } uEn) p["enable"] = uEn ? "true" : "false";
            if (update.UpsMode is { } uMode) p["mode"] = DsmServiceJson.EncodeString(cap.RequestFormat, uMode);
            if (update.UpsDelaySeconds is { } uDelay) p["delay_time"] = uDelay.ToString(CultureInfo.InvariantCulture);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (succeeded == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.hardware_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        _ = await GetHardwarePowerSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.hardware_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    public async Task<NasPowerScheduleSnapshot> GetPowerScheduleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Hardware.PowerSchedule", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(profile, cap.Path, cap.Name, "load", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
        return ParsePowerSchedule(data);
    }

    public async Task<MutationResult> SavePowerScheduleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasPowerScheduleEntry> entries, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Hardware.PowerSchedule", 1, 1);
        var poweron = entries.Where(static e => e.Action == NasPowerScheduleAction.Startup)
            .Select(static e => new
            {
                id = e.Id,
                enabled = e.Enabled,
                hour = Math.Clamp(e.Hour, 0, 23),
                min = Math.Clamp(e.Minute, 0, 59),
                weekdays = string.Join(',', e.Weekdays.Select(static d => ((int)d).ToString(CultureInfo.InvariantCulture)).Distinct()),
            }).ToArray();

        var poweroff = entries.Where(static e => e.Action == NasPowerScheduleAction.Shutdown)
            .Select(static e => new
            {
                id = e.Id,
                enabled = e.Enabled,
                hour = Math.Clamp(e.Hour, 0, 23),
                min = Math.Clamp(e.Minute, 0, 59),
                weekdays = string.Join(',', e.Weekdays.Select(static d => ((int)d).ToString(CultureInfo.InvariantCulture)).Distinct()),
            }).ToArray();

        // 遵循契约：PowerSchedule.save 提交完整双数组 poweron_tasks + poweroff_tasks。
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "save", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["poweron_tasks"] = JsonSerializer.Serialize(poweron),
                ["poweroff_tasks"] = JsonSerializer.Serialize(poweroff),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        _ = await GetPowerScheduleAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.power_schedule_save", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<NasZramSettings> GetZramSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Hardware.ZRAM", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);

        var enabled = DsmServiceJson.ReadNullableBool(data, "enable_zram", "enable", "enabled", "zram_enable");
        var bytes = DsmServiceJson.ReadNullableLong(data, "configured_bytes", "capacity_bytes", "size_bytes");
        var algorithm = (DsmServiceJson.ReadString(data, "algorithm", "compression_algorithm", "compressor") ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "lz4" or "lz4hc" => NasZramAlgorithm.Lz4,
            "lzo" or "lzo-rle" or "lzorle" => NasZramAlgorithm.Lzo,
            "zstd" => NasZramAlgorithm.Zstd,
            _ => NasZramAlgorithm.Unknown,
        };

        bool? needsReboot = null;
        if (capabilities.TryFind("SYNO.Core.Hardware.NeedReboot", out var rebootCap))
        {
            try
            {
                var rData = await client.SendJsonAsync(profile, rebootCap.Path, rebootCap.Name, "get", 1, rebootCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                needsReboot = DsmServiceJson.ReadNullableBool(rData, "need_reboot");
            }
            catch { }
        }

        return new NasZramSettings(enabled, bytes, algorithm, needsReboot);
    }

    public async Task<MutationResult> SaveZramSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool enableZram, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Hardware.ZRAM", 1, 1);
        using var client = clientFactory(profile);
        // 保存 ZRAM 不自动触发重启，保持安全可控。
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["enable_zram"] = enableZram ? "true" : "false" },
            session, cancellationToken: ct).ConfigureAwait(false);

        if (capabilities.TryFind("SYNO.Core.Hardware.NeedReboot", out var rebootCap))
        {
            try
            {
                await client.SendJsonAsync(
                    profile, rebootCap.Path, rebootCap.Name, "set", 1, rebootCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
            }
            catch
            {
                // 仅标记需重启提示，不阻断 ZRAM 保存结果。
            }
        }

        var after = await GetZramSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return after.Enabled == enableZram
            ? new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.zram_save", true, true, new MutationResultCounts(1, 0, 0))
            : new MutationResult(MutationResultStatus.SubmittedButUnverified, "nas.zram_save", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<NasRemoteAccessSettings> GetRemoteAccessSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        bool? qcEnabled = null, relayEnabled = null, upnpEnabled = null, upnpForce = null;
        string qcId = string.Empty, alias = string.Empty, domain = string.Empty;
        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.QuickConnect", out var qcCap))
        {
            try
            {
                // QuickConnect.get 仅支持 v1/v2（v3 返回 103）。
                var getVer = Math.Min(2, qcCap.MaxVersion);
                var d = await client.SendJsonAsync(profile, qcCap.Path, qcCap.Name, "get", getVer, qcCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                qcEnabled = DsmServiceJson.ReadNullableBool(d, "enabled");
                qcId = DsmServiceJson.ReadString(d, "server_id") ?? string.Empty;
                alias = DsmServiceJson.ReadString(d, "server_alias") ?? string.Empty;
                domain = DsmServiceJson.ReadString(d, "domain", "ddns_domain") ?? string.Empty;
            }
            catch { }

            if (qcCap.SupportsVersion(3))
            {
                try
                {
                    // get_misc_config 固定 v3。
                    var m = await client.SendJsonAsync(profile, qcCap.Path, qcCap.Name, "get_misc_config", 3, qcCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                    relayEnabled = DsmServiceJson.ReadNullableBool(m, "relay_enabled");
                }
                catch { }
            }
        }

        if (capabilities.TryFind("SYNO.Core.QuickConnect.Upnp", out var upnpCap))
        {
            try
            {
                var u = await client.SendJsonAsync(profile, upnpCap.Path, upnpCap.Name, "get", 1, upnpCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                upnpEnabled = DsmServiceJson.ReadNullableBool(u, "enabled");
                upnpForce = DsmServiceJson.ReadNullableBool(u, "force_enabled");
            }
            catch { }
        }

        return new NasRemoteAccessSettings(qcEnabled, qcId, alias, domain, relayEnabled, upnpEnabled, upnpForce);
    }

    public async Task<MutationResult> SaveRemoteAccessSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasRemoteAccessUpdate update, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        var succeeded = 0;

        if (update.QuickConnectEnabled is not null || update.ServerAlias is not null)
        {
            var cap = capabilities.Require("SYNO.Core.QuickConnect", 1, 3);
            var setVer = Math.Min(2, cap.MaxVersion);
            var p = new Dictionary<string, string>();
            if (update.QuickConnectEnabled is { } en) p["enabled"] = en ? "true" : "false";
            if (update.ServerAlias is { } alias) p["server_alias"] = DsmServiceJson.EncodeString(cap.RequestFormat, alias.Trim());
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", setVer, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.RelayEnabled is { } relay)
        {
            var cap = capabilities.Require("SYNO.Core.QuickConnect", 3, 3);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set_misc_config", 3, cap.RequestFormat,
                new Dictionary<string, string> { ["relay_enabled"] = relay ? "true" : "false" }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.UpnpEnabled is { } upnp)
        {
            var cap = capabilities.Require("SYNO.Core.QuickConnect.Upnp", 1, 1);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["enabled"] = upnp ? "true" : "false" }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (succeeded == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.remote_access_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        _ = await GetRemoteAccessSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.remote_access_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    public async Task<NasSecuritySettings> GetSecuritySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        bool? autoBlock = null, autoBlockExp = null, fwEnabled = null, portCheck = null;
        int? attempts = null, withinMin = null, expireDays = null;
        var fwProfile = string.Empty;
        var dosAdapters = new List<NasDosAdapterSetting>();
        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.Security.AutoBlock", out var abCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, abCap.Path, abCap.Name, "get", 1, abCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                autoBlock = DsmServiceJson.ReadNullableBool(d, "enable");
                attempts = DsmServiceJson.ReadNullableInt(d, "attempts");
                withinMin = DsmServiceJson.ReadNullableInt(d, "within_mins", "attempts_within_min", "within_min");
                expireDays = DsmServiceJson.ReadNullableInt(d, "expire_day");
                autoBlockExp = DsmServiceJson.ReadNullableBool(d, "enable_expire") ?? (expireDays is > 0);
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Security.DoS", out var dosCap))
        {
            try
            {
                var ifaces = await ListEthernetInterfacesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                var adapters = ifaces.Count > 0 ? ifaces.Select(static i => i.Id).ToArray() : ["eth0"];
                var configs = JsonSerializer.Serialize(adapters.Select(static a => new { adapter = a }).ToArray());
                // Core.Security.DoS.get 固定 v2 且返回顶层 JSON 数组。
                var d = await client.SendJsonAsync(profile, dosCap.Path, dosCap.Name, "get", 2, dosCap.RequestFormat,
                    new Dictionary<string, string> { ["configs"] = configs }, session, cancellationToken: ct).ConfigureAwait(false);
                if (d.ValueKind == JsonValueKind.Array)
                {
                    foreach (var row in d.EnumerateArray())
                    {
                        var adapter = DsmServiceJson.ReadString(row, "adapter");
                        if (!string.IsNullOrEmpty(adapter))
                        {
                            dosAdapters.Add(new NasDosAdapterSetting(adapter, DsmServiceJson.ReadBool(row, "dos_protect_enable")));
                        }
                    }
                }
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Security.Firewall", out var fwCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, fwCap.Path, fwCap.Name, "get", 1, fwCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                fwEnabled = DsmServiceJson.ReadNullableBool(d, "enable_firewall");
                fwProfile = DsmServiceJson.ReadString(d, "profile_name") ?? string.Empty;
            }
            catch { }
        }

        if (capabilities.TryFind("SYNO.Core.Security.Firewall.Conf", out var confCap))
        {
            try
            {
                var d = await client.SendJsonAsync(profile, confCap.Path, confCap.Name, "get", 1, confCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                portCheck = DsmServiceJson.ReadNullableBool(d, "enable_port_check");
            }
            catch { }
        }

        return new NasSecuritySettings(autoBlock, attempts, withinMin, autoBlockExp, expireDays, dosAdapters, fwEnabled, fwProfile, portCheck);
    }

    public async Task<MutationResult> SaveSecuritySettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasSecurityUpdate update, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        var succeeded = 0;

        if (update.AutoBlockEnabled is not null || update.AutoBlockAttempts is not null ||
            update.AutoBlockWithinMinutes is not null || update.AutoBlockExpirationEnabled is not null ||
            update.AutoBlockExpireDays is not null)
        {
            var cap = capabilities.Require("SYNO.Core.Security.AutoBlock", 1, 1);
            var p = new Dictionary<string, string>();
            if (update.AutoBlockEnabled is { } en) p["enable"] = en ? "true" : "false";
            if (update.AutoBlockAttempts is { } att) p["attempts"] = att.ToString(CultureInfo.InvariantCulture);
            if (update.AutoBlockWithinMinutes is { } min) p["within_mins"] = min.ToString(CultureInfo.InvariantCulture);
            if (update.AutoBlockExpirationEnabled == false)
            {
                p["expire_day"] = "0";
            }
            else if (update.AutoBlockExpireDays is { } days)
            {
                p["expire_day"] = days.ToString(CultureInfo.InvariantCulture);
            }

            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.DosAdapters is { Count: > 0 })
        {
            var cap = capabilities.Require("SYNO.Core.Security.DoS", 2, 2);
            var payload = JsonSerializer.Serialize(update.DosAdapters.Select(static a => new
            {
                adapter = a.Adapter,
                dos_protect_enable = a.Enabled,
            }).ToArray());
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 2, cap.RequestFormat,
                new Dictionary<string, string> { ["configs"] = payload }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.PortCheckEnabled is { } pc)
        {
            var cap = capabilities.Require("SYNO.Core.Security.Firewall.Conf", 1, 1);
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["enable_port_check"] = pc ? "true" : "false" }, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (update.FirewallEnabled is { } fwEn)
        {
            if (fwEn && !string.IsNullOrWhiteSpace(update.FirewallProfileName) &&
                capabilities.TryFind("SYNO.Core.Security.Firewall.Profile.Apply", out var applyCap))
            {
                var started = await client.SendJsonAsync(profile, applyCap.Path, applyCap.Name, "start", 1, applyCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["name"] = DsmServiceJson.EncodeString(applyCap.RequestFormat, update.FirewallProfileName),
                        ["profile_applying"] = "false",
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                var taskId = DsmServiceJson.ReadString(started, "task_id");
                if (!string.IsNullOrEmpty(taskId))
                {
                    try
                    {
                        for (var i = 0; i < 30; i++)
                        {
                            var st = await client.SendJsonAsync(profile, applyCap.Path, applyCap.Name, "status", 1, applyCap.RequestFormat,
                                new Dictionary<string, string> { ["task_id"] = DsmServiceJson.EncodeString(applyCap.RequestFormat, taskId) },
                                session, cancellationToken: ct).ConfigureAwait(false);
                            if (DsmServiceJson.ReadBool(st, "finished", "finish", "success"))
                            {
                                break;
                            }

                            await Task.Delay(250, ct).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        try
                        {
                            await client.SendJsonAsync(profile, applyCap.Path, applyCap.Name, "stop", 1, applyCap.RequestFormat,
                                parameters: null,
                                session: session, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                        }
                        catch { }
                    }
                }
            }
            else
            {
                var fwCap = capabilities.Require("SYNO.Core.Security.Firewall", 1, 1);
                var p = new Dictionary<string, string>
                {
                    ["set_type"] = DsmServiceJson.EncodeString(fwCap.RequestFormat, fwEn ? "enable" : "disable"),
                };
                if (!string.IsNullOrWhiteSpace(update.FirewallProfileName))
                {
                    p["profile_name"] = DsmServiceJson.EncodeString(fwCap.RequestFormat, update.FirewallProfileName);
                }

                await client.SendJsonAsync(profile, fwCap.Path, fwCap.Name, "set", 1, fwCap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
            }

            succeeded++;
        }

        if (succeeded == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.security_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.security_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    public async Task<NasRegionTimeSettings> GetRegionTimeSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Region.NTP", 2, 3);
        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, cap.Path, cap.Name, "get", cap.SelectedVersion!.Value, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);

        var mode = DsmServiceJson.ReadString(d, "enable_ntp") ?? "manual";
        return new NasRegionTimeSettings(
            NtpEnabled: string.Equals(mode, "ntp", StringComparison.OrdinalIgnoreCase) || DsmServiceJson.ReadBool(d, "enable_ntp"),
            NtpServer: DsmServiceJson.ReadString(d, "server") ?? string.Empty,
            Timezone: DsmServiceJson.ReadString(d, "timezone") ?? string.Empty,
            DateFormat: DsmServiceJson.ReadString(d, "date_format") ?? string.Empty,
            TimeFormat: DsmServiceJson.ReadString(d, "time_format") ?? string.Empty,
            CurrentTimeText: DsmServiceJson.ReadString(d, "now", "date") ?? string.Empty,
            Timestamp: DsmServiceJson.ReadLong(d, "timestamp"));
    }

    public async Task<IReadOnlyList<NasTimezoneOption>> ListTimezonesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Region.NTP", 1, 3);
        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, cap.Path, cap.Name, "listzone", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasTimezoneOption>();
        if (DsmServiceJson.TryGetArray(d, out var arr, "zonedata"))
        {
            foreach (var z in arr.EnumerateArray())
            {
                var value = DsmServiceJson.ReadString(z, "value");
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                list.Add(new NasTimezoneOption(
                    Value: value,
                    Display: DsmServiceJson.ReadString(z, "display") ?? value,
                    Offset: DsmServiceJson.ReadString(z, "offset") ?? string.Empty));
            }
        }

        return list;
    }

    public async Task<MutationResult> SaveRegionTimeSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasRegionTimeUpdate update, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Region.NTP", 2, 3);
        var p = new Dictionary<string, string>();
        if (update.NtpEnabled is { } ntp) p["enable_ntp"] = DsmServiceJson.EncodeString(cap.RequestFormat, ntp ? "ntp" : "manual");
        if (update.NtpServer is { } server) p["server"] = DsmServiceJson.EncodeString(cap.RequestFormat, server.Trim());
        if (update.Timezone is { } tz) p["timezone"] = DsmServiceJson.EncodeString(cap.RequestFormat, tz.Trim());
        if (update.DateFormat is { } df) p["date_format"] = DsmServiceJson.EncodeString(cap.RequestFormat, df.Trim());
        if (update.TimeFormat is { } tf) p["time_format"] = DsmServiceJson.EncodeString(cap.RequestFormat, tf.Trim());

        if (p.Count == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.region_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", cap.SelectedVersion!.Value, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        _ = await GetRegionTimeSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.region_save", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> SyncNtpNowAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? server = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Region.NTP", 2, 3);
        var p = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(server))
        {
            p["servers"] = JsonSerializer.Serialize(new[] { server.Trim() });
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, "sync", 2, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.ntp_sync", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<NasDdnsProvider>> ListDdnsProvidersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.DDNS.Provider", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
        var list = new List<NasDdnsProvider>();
        if (DsmServiceJson.TryGetArray(d, out var arr, "providers", "items"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmServiceJson.ReadString(item, "id", "provider");
                if (!string.IsNullOrWhiteSpace(id))
                {
                    list.Add(new NasDdnsProvider(id, DsmServiceJson.ReadString(item, "name", "provider") ?? id));
                }
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<NasDdnsRecord>> ListDdnsRecordDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.DDNS.Record", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
        return ParseDdnsRecords(d);
    }

    public Task<MutationResult> CreateDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default) =>
        SubmitDdnsMutationAsync(profile, capabilities, session, "create", request, ct);

    public Task<MutationResult> UpdateDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default) =>
        SubmitDdnsMutationAsync(profile, capabilities, session, "set", request, ct);

    public Task<MutationResult> TestDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasDdnsUpsertRequest request, CancellationToken ct = default) =>
        SubmitDdnsMutationAsync(profile, capabilities, session, "test", request, ct);

    public async Task<MutationResult> UpdateDdnsIpNowAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.DDNS.Record", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, "update_ip_address", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.ddns_update_ip", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteDdnsRecordAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string providerId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.ddns_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.DDNS.Record", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["id"] = JsonSerializer.Serialize(new[] { providerId.Trim() }) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.ddns_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    private async Task<MutationResult> SubmitDdnsMutationAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string method, NasDdnsUpsertRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProviderId) || string.IsNullOrWhiteSpace(request.Hostname))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, $"nas.ddns_{method}", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.DDNS.Record", 1, 1);
        var p = new Dictionary<string, string>
        {
            ["provider"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.ProviderId.Trim()),
            ["hostname"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Hostname.Trim()),
            ["username"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Username ?? string.Empty),
            ["enable"] = request.Enabled ? "true" : "false",
            ["heartbeat"] = request.Heartbeat ? "true" : "false",
        };
        if (!string.IsNullOrEmpty(request.Password))
        {
            p["passwd"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Password);
        }

        if (!string.IsNullOrEmpty(request.ExistingRecordId))
        {
            p["id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.ExistingRecordId);
        }

        if (!string.IsNullOrEmpty(request.NetworkType)) p["net"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.NetworkType);
        if (!string.IsNullOrEmpty(request.ExternalIp)) p["ip"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.ExternalIp);
        if (!string.IsNullOrEmpty(request.Ipv6)) p["ipv6"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Ipv6);
        if (!string.IsNullOrEmpty(request.InterfaceV4)) p["interface_v4"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.InterfaceV4);
        if (!string.IsNullOrEmpty(request.InterfaceV6)) p["interface_v6"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.InterfaceV6);

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, method, 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, $"nas.ddns_{method}", true, true, new MutationResultCounts(1, 0, 0));
    }

    internal static IReadOnlyList<NasEthernetInterface> ParseEthernetInterfaces(JsonElement data)
    {
        var arr = data.ValueKind == JsonValueKind.Array
            ? data
            : DsmServiceJson.TryGetArray(data, out var found, "interfaces", "items") ? found : default;
        if (arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<NasEthernetInterface>();
        foreach (var iface in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(iface, "ifname", "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            list.Add(new NasEthernetInterface(
                Id: id,
                IpAddress: DsmServiceJson.ReadString(iface, "ip", "ethernet_ip"),
                SubnetMask: DsmServiceJson.ReadString(iface, "mask", "ethernet_mask"),
                Gateway: DsmServiceJson.ReadString(iface, "gateway", "ethernet_gateway"),
                MacAddress: ReadEthernetMac(iface),
                SpeedMbps: Math.Max(0, DsmServiceJson.ReadLong(iface, "speed", "ethernet_speed")),
                DhcpEnabled: DsmServiceJson.ReadBool(iface, "use_dhcp", "ethernet_use_dhcp"),
                IsDefaultGateway: DsmServiceJson.ReadNullableBool(iface, "is_default_gateway", "ethernet_is_default_gateway"),
                Mtu: DsmServiceJson.ReadNullableInt(iface, "mtu", "mtu_config", "ethernet_mtu"),
                VlanEnabled: DsmServiceJson.ReadNullableBool(iface, "enable_vlan", "ethernet_enable_vlan"),
                VlanId: DsmServiceJson.ReadNullableInt(iface, "vlan_id", "ethernet_vlan_id"),
                Dns: DsmServiceJson.ReadString(iface, "dns", "ethernet_dns"),
                Status: DsmServiceJson.ReadString(iface, "status", "ethernet_status") ?? string.Empty));
        }

        return list;
    }

    private static string ReadEthernetMac(JsonElement obj) =>
        (DsmServiceJson.ReadString(obj, "mac", "hwaddr", "mac_addr", "eth_mac", "mac_address", "ethernet_mac", "macAddress") ?? string.Empty).Trim();

    internal static IReadOnlyList<NasDdnsRecord> ParseDdnsRecords(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "records"))
        {
            return [];
        }

        var list = new List<NasDdnsRecord>();
        foreach (var r in arr.EnumerateArray())
        {
            var rawStatus = DsmServiceJson.ReadString(r, "status") ?? string.Empty;
            list.Add(new NasDdnsRecord(
                ProviderId: DsmServiceJson.ReadString(r, "provider", "id") ?? string.Empty,
                Hostname: DsmServiceJson.ReadString(r, "hostname") ?? string.Empty,
                Username: DsmServiceJson.ReadString(r, "username") ?? string.Empty,
                ExternalIp: DsmServiceJson.ReadString(r, "ip") ?? string.Empty,
                Ipv6: DsmServiceJson.ReadString(r, "ipv6") ?? string.Empty,
                Enabled: DsmServiceJson.ReadNullableBool(r, "enable") ?? true,
                Heartbeat: DsmServiceJson.ReadBool(r, "heartbeat"),
                StatusKind: DdnsStatusClassifier.Classify(rawStatus),
                RawStatus: rawStatus,
                LastUpdated: DsmServiceJson.ReadString(r, "last_update", "last_updated") ?? string.Empty,
                NetworkType: DsmServiceJson.ReadString(r, "net"),
                InterfaceV4: DsmServiceJson.ReadString(r, "interface_v4"),
                InterfaceV6: DsmServiceJson.ReadString(r, "interface_v6")));
        }

        return list;
    }

    internal static NasPowerScheduleSnapshot ParsePowerSchedule(JsonElement data)
    {
        var entries = new List<NasPowerScheduleEntry>();
        var hasDualArrays = data.ValueKind == JsonValueKind.Object &&
                            (data.TryGetProperty("poweron_tasks", out _) || data.TryGetProperty("poweroff_tasks", out _));

        if (hasDualArrays)
        {
            ParsePowerTaskArray(data, "poweron_tasks", NasPowerScheduleAction.Startup, entries);
            ParsePowerTaskArray(data, "poweroff_tasks", NasPowerScheduleAction.Shutdown, entries);
            var editable = data.TryGetProperty("poweron_tasks", out var onArr) && onArr.ValueKind == JsonValueKind.Array &&
                           data.TryGetProperty("poweroff_tasks", out var offArr) && offArr.ValueKind == JsonValueKind.Array;
            return new NasPowerScheduleSnapshot(entries, editable);
        }

        if (DsmServiceJson.TryGetArray(data, out var arr, "schedules", "items"))
        {
            var idx = 0;
            foreach (var item in arr.EnumerateArray())
            {
                var actionStr = (DsmServiceJson.ReadString(item, "action", "type", "operation") ?? string.Empty).ToLowerInvariant();
                var action = actionStr is "shutdown" or "stop" or "poweroff" or "power_off"
                    ? NasPowerScheduleAction.Shutdown
                    : NasPowerScheduleAction.Startup;
                entries.Add(new NasPowerScheduleEntry(
                    Id: DsmServiceJson.ReadString(item, "id", "schedule_id") ?? $"schedule-{idx}",
                    Action: action,
                    Enabled: DsmServiceJson.ReadBool(item, "enabled", "enable"),
                    Hour: Math.Clamp(DsmServiceJson.ReadInt(item, "hour"), 0, 23),
                    Minute: Math.Clamp(DsmServiceJson.ReadInt(item, "min", "minute"), 0, 59),
                    Weekdays: ParseWeekdays(DsmServiceJson.ReadString(item, "weekdays"))));
                idx++;
            }
        }

        return new NasPowerScheduleSnapshot(entries, Editable: false);
    }

    private static void ParsePowerTaskArray(JsonElement data, string key, NasPowerScheduleAction action, List<NasPowerScheduleEntry> target)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, key))
        {
            return;
        }

        var idx = 0;
        foreach (var item in arr.EnumerateArray())
        {
            target.Add(new NasPowerScheduleEntry(
                Id: DsmServiceJson.ReadString(item, "id") ?? $"{key}-{idx}",
                Action: action,
                Enabled: DsmServiceJson.ReadBool(item, "enabled", "enable"),
                Hour: Math.Clamp(DsmServiceJson.ReadInt(item, "hour"), 0, 23),
                Minute: Math.Clamp(DsmServiceJson.ReadInt(item, "min", "minute"), 0, 59),
                Weekdays: ParseWeekdays(DsmServiceJson.ReadString(item, "weekdays"))));
            idx++;
        }
    }

    private static IReadOnlyList<DayOfWeek> ParseWeekdays(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var days = new List<DayOfWeek>();
        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) &&
                num is >= 0 and <= 6 &&
                !days.Contains((DayOfWeek)num))
            {
                days.Add((DayOfWeek)num);
            }
        }

        return days;
    }
}
