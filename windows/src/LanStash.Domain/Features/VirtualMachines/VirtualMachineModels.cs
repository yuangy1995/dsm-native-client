using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.VirtualMachines;

/// <summary>VMM 虚拟磁盘条目（统一归一化为字节数，未知容量使用 -1 哨兵，同时保留原始控制器与空间回收标志）。</summary>
public sealed record VmVirtualDiskItem(
    string VdiskId,
    long SizeBytes,
    string Controller,
    bool Unmap)
{
    /// <summary>换算为 MiB 的磁盘容量（兼容公开 API 的 vdisk_size 单位；未知容量返回 0）。</summary>
    public long SizeMb => SizeBytes > 0 ? SizeBytes / (1024L * 1024L) : 0;
}

/// <summary>VMM 虚拟网卡条目。</summary>
public sealed record VmVirtualNicItem(
    string VnicId,
    string Mac,
    string Model,
    string NetworkId,
    string NetworkName);

/// <summary>VMM 集群健康与资源汇总（由 SYNO.Virtualization.Cluster.get v2 读取）。</summary>
public sealed record VmClusterOverview(
    string ClusterStatus,
    int RunningGuests,
    int TotalGuests,
    int OnlineHosts,
    int TotalHosts,
    int TotalCpuCores,
    int FreeCpuCores,
    long TotalRamMb,
    long FreeRamMb,
    long TotalStorageBytes,
    long UsedStorageBytes,
    string LicenseSummary,
    IReadOnlyList<string> Reasons)
{
    public bool IsHealthy =>
        string.Equals(ClusterStatus, "healthy", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ClusterStatus, "normal", StringComparison.OrdinalIgnoreCase);

    public bool IsError =>
        string.Equals(ClusterStatus, "error", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ClusterStatus, "critical", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ClusterStatus, "crashed", StringComparison.OrdinalIgnoreCase);

    /// <summary>已激活的 VMM Pro 许可数量（来自 SYNO.Virtualization.License.Pro.list v1 只读探测）。</summary>
    public int? ActiveProLicenses { get; init; }

    /// <summary>已激活的 vDSM 许可数量（来自 SYNO.Virtualization.License.VDSM.list v1 只读探测）。</summary>
    public int? ActiveVdsmLicenses { get; init; }

    /// <summary>是否已通过集群摘要或只读许可探测确认为免费基础版（无附加 Pro/vDSM 授权）。</summary>
    public bool LicenseProbedStandard { get; init; }
}

/// <summary>VMM 虚拟机摘要条目（保留原 7 个位置字段向后兼容，补充 IP、自动启动、存储 ID、虚拟磁盘与虚拟网卡）。</summary>
public sealed record VirtualMachineItem(
    string GuestId,
    string Name,
    string Status,
    int VcpuCount,
    long VramSizeMb,
    string StorageName,
    string Description)
{
    public bool IsRunning => string.Equals(Status, "running", StringComparison.OrdinalIgnoreCase);

    /// <summary>虚拟机已分配的 IPv4/IPv6 地址列表（ip[]）。</summary>
    public IReadOnlyList<string> IpAddresses { get; init; } = [];

    /// <summary>自动启动策略（0=关闭，1=恢复原状态，2=总是启动）。</summary>
    public int Autorun { get; init; }

    /// <summary>关联存储空间标识（storage_id）。</summary>
    public string StorageId { get; init; } = string.Empty;

    /// <summary>挂载的虚拟磁盘列表（vdisks[]）。</summary>
    public IReadOnlyList<VmVirtualDiskItem> VirtualDisks { get; init; } = [];

    /// <summary>挂载的虚拟网卡列表（vnics[]）。</summary>
    public IReadOnlyList<VmVirtualNicItem> VirtualNics { get; init; } = [];
}

/// <summary>VMM 主机节点条目（保留原 7 个位置字段，补充可用主频 GHz）。</summary>
public sealed record VmHostItem(
    string HostId,
    string Name,
    string Status,
    int TotalCpuCores,
    int FreeCpuCores,
    long TotalRamMb,
    long FreeRamMb)
{
    /// <summary>主机可用 CPU 频率（GHz，来自内部 Host.list v2 的 free_cpu_ghz）。</summary>
    public double? FreeCpuGhz { get; init; }

    /// <summary>主机总 CPU 频率（GHz，若接口返回）。</summary>
    public double? TotalCpuGhz { get; init; }
}

/// <summary>VMM 存储空间条目（兼容公开整型与内部数字字符串容量）。</summary>
public sealed record VmStorageItem(
    string StorageId,
    string Name,
    string HostId,
    string HostName,
    long SizeBytes,
    long UsedBytes,
    long AllocatedBytes,
    string Status,
    string VolumePath);

/// <summary>VMM 虚拟网络条目。</summary>
public sealed record VmNetworkItem(string NetworkId, string Name)
{
    public string Type { get; init; } = string.Empty;
    public int? VlanId { get; init; }
    public string? HostId { get; init; }
    public int GuestCount { get; init; }
}

/// <summary>VMM 虚拟映像条目（保留原 3 个位置字段，补充存储位置列表与大小）。</summary>
public sealed record VmImageItem(string ImageId, string Name, string ImageType)
{
    /// <summary>映像所在存储空间名称或标识列表（storages[]）。</summary>
    public IReadOnlyList<string> StorageLocations { get; init; } = [];

    /// <summary>映像文件大小（字节，若接口返回）。</summary>
    public long? SizeBytes { get; init; }
}

/// <summary>VMM 事件日志条目。</summary>
public sealed record VmEventLogItem(string Time, string Level, string User, string EventText);

/// <summary>
/// VMM 虚拟机设置快照：严格由 SYNO.Virtualization.Guest.get_setting v1 读取（vram_size 原值为 KiB，换算为 MiB 供界面编辑）。
/// </summary>
public sealed record VirtualMachineSettings(
    string GuestId,
    string Name,
    string Description,
    int Autorun,
    int VcpuNum,
    int CpuWeight,
    long VramSizeKiB,
    long VramSizeMiB,
    string KeyboardLayout,
    string VideoCard,
    bool UseOvmf,
    string? BootFrom = null,
    string? RepoId = null)
{
    /// <summary>是否启用 CPU 透传（cpu_passthru）。</summary>
    public bool CpuPassthru { get; init; }

    /// <summary>CPU 绑定核心数（cpu_pin_num）。</summary>
    public int CpuPinNum { get; init; }

    /// <summary>是否启用 Hyper-V 兼容优化（hyperv_enlighten）。</summary>
    public bool HyperVEnlighten { get; init; }

    /// <summary>是否启用高可用性 HA（is_ha_enabled）。</summary>
    public bool IsHaEnabled { get; init; }

    /// <summary>已挂载的光盘 ISO 映像列表（iso_images[]，已过滤空槽 unmounted）。</summary>
    public IReadOnlyList<string> IsoImages { get; init; } = [];

    /// <summary>USB 控制器版本（usb_version）。</summary>
    public string UsbVersion { get; init; } = string.Empty;

    /// <summary>虚拟磁盘配置列表（vdisks[]）。</summary>
    public IReadOnlyList<VmVirtualDiskItem> VirtualDisks { get; init; } = [];

    /// <summary>虚拟网卡配置列表（vnics[]）。</summary>
    public IReadOnlyList<VmVirtualNicItem> VirtualNics { get; init; } = [];
}

/// <summary>VMM 虚拟机基础设置写入请求（vram_size 严格以 MiB 提交）。</summary>
public sealed record VirtualMachineEditRequest(
    string GuestId,
    string Name,
    string Description,
    int Autorun,
    int VcpuNum,
    int CpuWeight,
    long VramSizeMiB,
    string KeyboardLayout);

/// <summary>VMM 创建虚拟机请求参数（内存与磁盘均以 MiB 计）。</summary>
public sealed record VirtualMachineCreateRequest(
    string Name,
    string Description,
    string StorageId,
    int VcpuNum,
    long VramSizeMiB,
    long DiskSizeMiB,
    string NetworkId,
    string? IsoImageId = null,
    int Autorun = 0,
    string? KeyboardLayout = null,
    bool UseUefi = false);

/// <summary>VMM 虚拟网络创建或更新请求。</summary>
public sealed record VmNetworkUpsertRequest(
    string Name,
    string Type,
    string? NetworkId = null,
    string? HostId = null,
    int? VlanId = null,
    IReadOnlyList<string>? InterfacesAdd = null,
    IReadOnlyList<string>? InterfacesRemove = null);

/// <summary>VMM 从 NAS 文件导入映像请求。</summary>
public sealed record VmImageImportRequest(
    string ImageName,
    string ImageType,
    string SourceFilePath,
    IReadOnlyList<string> StorageIds);

/// <summary>VMM 隔离控制台会话信息（仅存内存，严禁写入持久化或日志）。</summary>
public sealed record VmmConsoleSession(
    Guid ProfileId,
    string GuestId,
    string GuestName,
    string KeyboardLayout,
    Guid WindowId,
    Uri NavigationUri,
    Uri SocketUri,
    string ManagedCspHeader,
    string DirectCspHeader);

/// <summary>
/// VMM 隔离 WebView 控制台安全策略（严格对齐 cc30b2e3）：
/// - 托管桥接模式下强制 CSP connect-src 'none'; frame-src 'none'; worker-src 'none'；
/// - 响应上限：HTML 4 MiB、静态资源 8 MiB、语言包 1 MiB；
/// - 静态资源 MIME 白名单包含 app/sounds/bell.mp3（audio/mpeg）及 font/ttf、font/woff、font/woff2。
/// </summary>
public static class VmmConsoleSecurityRules
{
    public const string ConsolePath = "/webman/3rdparty/Virtualization/noVNC/vnc.html";
    public const int MaxHtmlBytes = 4 * 1024 * 1024;
    public const int MaxStaticAssetBytes = 8 * 1024 * 1024;
    public const int MaxLocaleBytes = 1 * 1024 * 1024;

    public const string ManagedContentSecurityPolicy =
        "connect-src 'none'; object-src 'none'; frame-src 'none'; worker-src 'none'; base-uri 'none'; form-action 'none'";

    public static bool IsSecureOrigin(Uri? origin) =>
        origin is { IsAbsoluteUri: true, Scheme: "https" } &&
        !string.IsNullOrWhiteSpace(origin.Host) &&
        string.IsNullOrEmpty(origin.UserInfo) &&
        string.IsNullOrEmpty(origin.Query) &&
        string.IsNullOrEmpty(origin.Fragment);

    public static Uri CreateNavigationUri(Uri origin, string guestId, string guestName, string keyboardLayout, Guid windowId)
    {
        ValidateTarget(origin, guestId, guestName, keyboardLayout, windowId, out var alias);
        var queryPairs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["autoconnect"] = "true",
            ["reconnect"] = "false",
            ["path"] = "synovirtualization/ws/" + guestId,
            ["title"] = guestName,
            ["app_id"] = windowId.ToString("D"),
            ["kb_layout"] = keyboardLayout,
            ["v"] = string.Empty,
            ["app_alias"] = alias,
        };

        var prefix = alias.Length == 0 ? string.Empty : "/" + Uri.EscapeDataString(alias);
        return new UriBuilder(origin)
        {
            Path = prefix + ConsolePath,
            Query = string.Join("&", queryPairs.Select(static kv =>
                $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}")),
            Fragment = string.Empty,
        }.Uri;
    }

    public static Uri CreateSocketUri(Uri origin, string guestId, Guid windowId)
    {
        if (!IsSecureOrigin(origin) || !IsSafeSegment(guestId) || windowId == Guid.Empty)
        {
            throw new ArgumentException("Invalid VMM console target.", nameof(guestId));
        }

        var alias = Uri.UnescapeDataString(origin.AbsolutePath.Trim('/'));
        if (alias.Length != 0 && !IsSafeSegment(alias))
        {
            throw new ArgumentException("Unsupported VMM origin alias.", nameof(origin));
        }

        var prefix = alias.Length == 0 ? string.Empty : "/" + Uri.EscapeDataString(alias);
        return new UriBuilder(origin)
        {
            Scheme = "wss",
            Port = origin.Port,
            Path = prefix + "/synovirtualization/ws/" + guestId,
            Query = "app_id=" + windowId.ToString("D"),
            Fragment = string.Empty,
        }.Uri;
    }

    public static string BuildDirectContentSecurityPolicy(Uri origin)
    {
        if (!IsSecureOrigin(origin))
        {
            throw new ArgumentException("VMM console origin must be HTTPS.", nameof(origin));
        }

        var wssOrigin = new UriBuilder(origin) { Scheme = "wss", Port = origin.Port, Path = string.Empty, Query = string.Empty, Fragment = string.Empty }.Uri;
        return $"connect-src {origin.GetLeftPart(UriPartial.Authority)} {wssOrigin.GetLeftPart(UriPartial.Authority)}; object-src 'none'; frame-src 'none'; worker-src 'none'; base-uri 'self'; form-action 'none'";
    }

    public static bool AllowsResource(Uri origin, Uri? candidate) =>
        candidate is { IsAbsoluteUri: true } &&
        string.IsNullOrEmpty(candidate.UserInfo) &&
        candidate.Scheme is "https" or "wss" &&
        candidate.IdnHost.Equals(origin.IdnHost, StringComparison.OrdinalIgnoreCase) &&
        candidate.Port == origin.Port;

    public static bool AllowsNavigation(Uri navigationUri, Uri? candidate) =>
        AllowsResource(navigationUri, candidate) &&
        candidate!.Scheme == Uri.UriSchemeHttps &&
        candidate.AbsolutePath == navigationUri.AbsolutePath &&
        candidate.Query == navigationUri.Query &&
        string.IsNullOrEmpty(candidate.Fragment);

    /// <summary>
    /// 严格校验托管控制台静态资源路径并返回允许的 MIME 类型；不在白名单内的请求返回 null 并拒绝放行。
    /// </summary>
    public static string? ResolveAllowedAssetMimeType(Uri origin, Uri? candidate)
    {
        if (!IsSecureOrigin(origin) || !AllowsResource(origin, candidate) ||
            candidate!.Scheme != Uri.UriSchemeHttps || candidate.Fragment.Length != 0)
        {
            return null;
        }

        var path = candidate.AbsolutePath;
        if (path.Contains('%', StringComparison.Ordinal) ||
            path.Contains('\\', StringComparison.Ordinal) ||
            path.Contains("..", StringComparison.Ordinal) ||
            path.Contains(".cgi", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (candidate.Query.Length > 0 &&
            (!candidate.Query.StartsWith("?v=", StringComparison.Ordinal) ||
             candidate.Query.Length > 128 ||
             !candidate.Query[3..].All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
        {
            return null;
        }

        var alias = Uri.UnescapeDataString(origin.AbsolutePath.Trim('/'));
        var prefix = alias.Length == 0 ? string.Empty : "/" + alias;
        var iconPrefix = prefix + "/webman/3rdparty/Virtualization/images/VirtualManagement_";
        if (path.StartsWith(iconPrefix, StringComparison.Ordinal) &&
            path[iconPrefix.Length..] is "16.png" or "24.png" or "32.png" or "48.png" or "64.png" or "72.png" or "256.png")
        {
            return "image/png";
        }

        var assetPrefix = prefix + "/webman/3rdparty/Virtualization/noVNC/";
        if (!path.StartsWith(assetPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var relative = path[assetPrefix.Length..];
        if (relative == "app/sounds/bell.oga") return "audio/ogg";
        if (relative == "app/sounds/bell.mp3") return "audio/mpeg";
        if (relative.StartsWith("app/locale/", StringComparison.Ordinal) && relative.EndsWith(".json", StringComparison.Ordinal))
        {
            var locale = relative[11..^5].Split(['-', '_']);
            return locale.Length is 1 or 2 &&
                   locale[0].Length is 2 or 3 &&
                   locale[0].All(char.IsAsciiLetter) &&
                   (locale.Length == 1 || (locale[1].Length is >= 2 and <= 8 && locale[1].All(char.IsAsciiLetterOrDigit)))
                ? "application/json"
                : null;
        }

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".js" => "text/javascript",
            ".css" => "text/css",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            _ => null,
        };
    }

    private static void ValidateTarget(
        Uri origin,
        string guestId,
        string guestName,
        string keyboardLayout,
        Guid windowId,
        out string alias)
    {
        if (!IsSecureOrigin(origin) ||
            !IsSafeSegment(guestId) ||
            string.IsNullOrWhiteSpace(guestName) ||
            guestName.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(keyboardLayout) ||
            keyboardLayout.Any(char.IsControl) ||
            windowId == Guid.Empty)
        {
            throw new ArgumentException("Invalid VMM console session parameters.");
        }

        alias = Uri.UnescapeDataString(origin.AbsolutePath.Trim('/'));
        if (alias.Length != 0 && !IsSafeSegment(alias))
        {
            throw new ArgumentException("Unsupported VMM origin alias.", nameof(origin));
        }
    }

    private static bool IsSafeSegment(string value) =>
        !string.IsNullOrEmpty(value) && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

/// <summary>
/// VMM 纯领域聚合辅助器：
/// - 在 Cluster.get v2 仅返回健康计数时，从主机与存储列表补齐集群计算/存储指标；
/// - 交叉统计各虚拟网络实际挂载的虚拟机数量；
/// - 合并内部 get_setting 与公开列表磁盘条目，避免缺失字段覆盖已验证容量或控制器。
/// </summary>
public static class VirtualMachineClusterAggregator
{
    public static VmClusterOverview? MergeOverview(
        VmClusterOverview? cluster,
        IReadOnlyList<VirtualMachineItem> guests,
        IReadOnlyList<VmHostItem> hosts,
        IReadOnlyList<VmStorageItem> storages)
    {
        if (cluster is null && guests.Count == 0 && hosts.Count == 0 && storages.Count == 0)
        {
            return null;
        }

        var onlineHosts = hosts.Count(static h =>
        {
            var st = (h.Status ?? string.Empty).Trim().ToLowerInvariant();
            return st is "healthy" or "normal" or "online" or "running";
        });
        var totalCpu = hosts.Sum(static h => Math.Max(0, h.TotalCpuCores));
        var freeCpu = hosts.Sum(static h => Math.Max(0, h.FreeCpuCores));
        var totalRam = hosts.Sum(static h => Math.Max(0, h.TotalRamMb));
        var freeRam = hosts.Sum(static h => Math.Max(0, h.FreeRamMb));
        var totalStorage = storages.Sum(static s => Math.Max(0, s.SizeBytes));
        var usedStorage = storages.Sum(static s => Math.Max(0, s.UsedBytes));

        if (cluster is null)
        {
            return new VmClusterOverview(
                ClusterStatus: onlineHosts > 0 ? "healthy" : "warning",
                RunningGuests: guests.Count(static g => g.IsRunning),
                TotalGuests: guests.Count,
                OnlineHosts: onlineHosts,
                TotalHosts: hosts.Count,
                TotalCpuCores: totalCpu,
                FreeCpuCores: freeCpu,
                TotalRamMb: totalRam,
                FreeRamMb: freeRam,
                TotalStorageBytes: totalStorage,
                UsedStorageBytes: usedStorage,
                LicenseSummary: string.Empty,
                Reasons: []);
        }

        var mergedTotalHosts = cluster.TotalHosts > 0 ? cluster.TotalHosts : hosts.Count;
        var mergedOnlineHosts = cluster.TotalHosts > 0 ? cluster.OnlineHosts : onlineHosts;
        var mergedTotalCpu = cluster.TotalCpuCores > 0 ? cluster.TotalCpuCores : totalCpu;
        var mergedFreeCpu = cluster.TotalCpuCores > 0 ? cluster.FreeCpuCores : freeCpu;
        var mergedTotalRam = cluster.TotalRamMb > 0 ? cluster.TotalRamMb : totalRam;
        var mergedFreeRam = cluster.TotalRamMb > 0 ? cluster.FreeRamMb : freeRam;
        var mergedTotalStorage = cluster.TotalStorageBytes > 0 ? cluster.TotalStorageBytes : totalStorage;
        var mergedUsedStorage = cluster.TotalStorageBytes > 0 ? cluster.UsedStorageBytes : usedStorage;

        return cluster with
        {
            OnlineHosts = mergedOnlineHosts,
            TotalHosts = mergedTotalHosts,
            TotalCpuCores = mergedTotalCpu,
            FreeCpuCores = mergedFreeCpu,
            TotalRamMb = mergedTotalRam,
            FreeRamMb = mergedFreeRam,
            TotalStorageBytes = mergedTotalStorage,
            UsedStorageBytes = mergedUsedStorage,
        };
    }

    /// <summary>
    /// 按已加载虚拟机的 vnics[].network_id 与 network_name 交叉统计每个虚拟网络已连接的唯一虚拟机台数，
    /// 解决公开 SYNO.Virtualization.API.Network.list v1 省略 num_guests 导致始终显示 0 的问题。
    /// </summary>
    public static IReadOnlyList<VmNetworkItem> AttachNetworkGuestCounts(
        IReadOnlyList<VmNetworkItem> networks,
        IReadOnlyList<VirtualMachineItem> guests)
    {
        if (networks.Count == 0 || guests.Count == 0)
        {
            return networks;
        }

        var guestsByNetId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var guestsByNetName = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var guest in guests)
        {
            if (string.IsNullOrWhiteSpace(guest.GuestId) || guest.VirtualNics.Count == 0)
            {
                continue;
            }

            foreach (var nic in guest.VirtualNics)
            {
                if (!string.IsNullOrWhiteSpace(nic.NetworkId))
                {
                    if (!guestsByNetId.TryGetValue(nic.NetworkId, out var set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        guestsByNetId[nic.NetworkId] = set;
                    }

                    set.Add(guest.GuestId);
                }

                if (!string.IsNullOrWhiteSpace(nic.NetworkName))
                {
                    if (!guestsByNetName.TryGetValue(nic.NetworkName, out var set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        guestsByNetName[nic.NetworkName] = set;
                    }

                    set.Add(guest.GuestId);
                }
            }
        }

        return networks.Select(net =>
        {
            var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(net.NetworkId) && guestsByNetId.TryGetValue(net.NetworkId, out var byId))
            {
                matched.UnionWith(byId);
            }

            if (!string.IsNullOrWhiteSpace(net.Name) && guestsByNetName.TryGetValue(net.Name, out var byName))
            {
                matched.UnionWith(byName);
            }

            var resolvedCount = Math.Max(net.GuestCount, matched.Count);
            return resolvedCount == net.GuestCount ? net : net with { GuestCount = resolvedCount };
        }).ToArray();
    }

    /// <summary>
    /// 合并内部 get_setting 与公开列表的虚拟磁盘信息：当内部接口省略容量（SizeBytes &lt;= 0）或控制器时，
    /// 保留同 VdiskId（或同序号）公开磁盘的有效容量与控制器，避免误覆写。
    /// </summary>
    public static IReadOnlyList<VmVirtualDiskItem> MergeVirtualDisks(
        IReadOnlyList<VmVirtualDiskItem> settingsDisks,
        IReadOnlyList<VmVirtualDiskItem> publicDisks)
    {
        if (settingsDisks.Count == 0)
        {
            return publicDisks;
        }

        if (publicDisks.Count == 0)
        {
            return settingsDisks;
        }

        var publicById = publicDisks
            .Where(static d => !string.IsNullOrWhiteSpace(d.VdiskId))
            .GroupBy(static d => d.VdiskId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        var merged = new List<VmVirtualDiskItem>(settingsDisks.Count);
        for (var i = 0; i < settingsDisks.Count; i++)
        {
            var disk = settingsDisks[i];
            VmVirtualDiskItem? fallback = null;
            if (!string.IsNullOrWhiteSpace(disk.VdiskId))
            {
                publicById.TryGetValue(disk.VdiskId, out fallback);
            }

            if (fallback is null && settingsDisks.Count == publicDisks.Count)
            {
                fallback = publicDisks[i];
            }

            if (fallback is not null)
            {
                var size = disk.SizeBytes > 0 ? disk.SizeBytes : fallback.SizeBytes;
                var ctrl = !string.IsNullOrWhiteSpace(disk.Controller) ? disk.Controller : fallback.Controller;
                disk = disk with { SizeBytes = size, Controller = ctrl };
            }

            merged.Add(disk);
        }

        return merged;
    }
}

/// <summary>Virtual Machine Manager 领域仓储接口。</summary>
public interface IVirtualMachineRepository
{
    /// <summary>按能力门控读取 VMM 集群状态与资源汇总（SYNO.Virtualization.Cluster.get v2，不可用时返回 null）。</summary>
    Task<VmClusterOverview?> GetClusterOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<VirtualMachineItem>> ListGuestsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>读取 VMM 主机节点列表。</summary>
    Task<IReadOnlyList<VmHostItem>> ListHostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>读取 VMM 存储空间列表（兼容公开整型与内部数字字符串大小）。</summary>
    Task<IReadOnlyList<VmStorageItem>> ListStoragesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> PerformPowerActionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, string action, CancellationToken ct = default);

    /// <summary>强制断电（poweroff）指定虚拟机。</summary>
    Task<MutationResult> ForcePowerOffAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default);

    Task<MutationResult> DeleteGuestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default);

    /// <summary>读取虚拟机设置（严格固定 SYNO.Virtualization.Guest.get_setting v1，内存原值为 KiB）。</summary>
    Task<VirtualMachineSettings> GetGuestSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default);

    /// <summary>保存虚拟机基础设置（SYNO.Virtualization.Guest.set v1，vram_size 按 MiB 提交并回读校验）。</summary>
    Task<MutationResult> UpdateGuestSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VirtualMachineEditRequest request, CancellationToken ct = default);

    /// <summary>创建新虚拟机并尝试按 task_id 回查最终 guest_id。</summary>
    Task<(string? GuestId, MutationResult Result)> CreateGuestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VirtualMachineCreateRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<VmNetworkItem>> ListNetworksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>创建虚拟网络。</summary>
    Task<MutationResult> CreateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmNetworkUpsertRequest request, CancellationToken ct = default);

    /// <summary>更新虚拟网络。</summary>
    Task<MutationResult> UpdateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmNetworkUpsertRequest request, CancellationToken ct = default);

    /// <summary>删除虚拟网络。</summary>
    Task<MutationResult> DeleteNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string networkId, CancellationToken ct = default);

    Task<IReadOnlyList<VmImageItem>> ListImagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>从 NAS 文件导入虚拟映像。</summary>
    Task<(string? TaskId, MutationResult Result)> ImportImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmImageImportRequest request, CancellationToken ct = default);

    /// <summary>删除虚拟映像。</summary>
    Task<MutationResult> DeleteImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string imageId, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListProtectionPlanIdsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<VmEventLogItem>> ListEventLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>构建受隔离安全策略保护的 VMM 控制台会话（仅限运行中且在线虚拟机）。</summary>
    Task<VmmConsoleSession> GetConsoleSessionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default);
}
