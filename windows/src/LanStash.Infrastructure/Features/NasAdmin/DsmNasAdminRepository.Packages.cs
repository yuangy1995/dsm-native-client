using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.NasAdmin;

/// <summary>
/// 套件中心（Package Center）完整 DSM 7.2.1 读写仓储实现：
/// - 套件图标读取：已安装优先 SYNO.Core.Package.Thumb v1，目录/回退走 SYNO.Core.Package.Thumb.Server v1（128 -> 72），
///   兼容内联 base64 与无凭据 SSRF 防护 HTTPS 缩略图回退；全程校验图像魔数与大小上限；
/// - 统一目录合并：联合 SYNO.Core.Package.list v2（完整保留 available_operation.upgrade 原始元数据）与
///   SYNO.Core.Package.Server.list v2（official/beta/community/categories），采用 "{id}:{beta|stable}" 复合键避免互相覆盖；
/// - 完整安装/升级状态机：Beta 协议 -> feasibility_check v1（兼容无 data）-> get_queue 固定 v1 -> check 固定 v2 ->
///   快速路径(blqinst=true) / 分步下载(blqinst=false) -> status v1(task_id) / cancel v1(taskid) ->
///   Download.check v1（严格拒绝 codesign_error，恒传 check_codesign=true）-> 向导选项与清理 -> 权威 Package.list v2 版本核验；
/// - Feed add/delete v1 严格通过 JSON 字符串 list 参数提交；启停/卸载共享 Repository 级互斥锁并执行可行性预检与回读确认。
/// </summary>
public sealed partial class DsmNasAdminRepository
{
    public const int PackageNoDefaultVolumeDsmCode = 4501;
    public const int MaxPackageNasIconBytes = 2 * 1024 * 1024;
    public const int MaxPackageExternalIconBytes = 1 * 1024 * 1024;

    private static readonly string[] CheckForwardKeys =
    [
        "size",
        "depsers",
        "deppkgs",
        "conflictpkgs",
        "breakpkgs",
        "replacepkgs",
        "install_type",
        "install_on_cold_storage",
    ];

    private static readonly HttpClient SharedExternalThumbClient = CreateCookieLessExternalClient();

    private readonly SemaphoreSlim _packageMutationGate = new(1, 1);
    private readonly object _serverThumbHashGate = new();
    private readonly Dictionary<string, HashSet<string>> _serverThumbHashToPkgIds = new(StringComparer.Ordinal);

    /// <summary>套件安装与状态轮询间隔（默认 1 秒，单测可设为 TimeSpan.Zero 加速）。</summary>
    internal TimeSpan PackageInstallPollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>NAS 侧套件缩略图接口单次请求超时上限（防止未缓存套件阻塞图标并发管线）。</summary>
    internal TimeSpan PackageThumbNasTimeout { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>单测可注入的外部无凭据图标 HTTP 客户端工厂（默认使用共享无 Cookie、禁重定向客户端）。</summary>
    internal Func<HttpClient>? ExternalThumbnailClientFactory { get; init; }

    /// <summary>单测可覆盖 DNS 解析，避免依赖公网环境。</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>>? ExternalHostResolver { get; init; }

    public async Task<IReadOnlyList<NasPackageItem>> ListPackagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Package", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["additional"] = """["description","dsm_apps","status","url","startable"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasPackageItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "packages"))
        {
            foreach (var p in arr.EnumerateArray())
            {
                var status = string.Empty;
                var desc = string.Empty;
                var startable = false;
                if (p.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
                {
                    status = DsmServiceJson.ReadString(add, "status") ?? string.Empty;
                    desc = SanitizePackageText(DsmServiceJson.ReadString(add, "description"));
                    startable = DsmServiceJson.ReadBool(add, "startable");
                }

                list.Add(new NasPackageItem(
                    DsmServiceJson.ReadString(p, "id") ?? string.Empty,
                    DsmServiceJson.ReadString(p, "name") ?? string.Empty,
                    DsmServiceJson.ReadString(p, "version") ?? string.Empty,
                    status,
                    desc,
                    startable));
            }
        }

        return list;
    }

    public async Task<NasPackageCatalogSnapshot> LoadPackageCatalogSnapshotAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool forceReload = false, CancellationToken ct = default)
    {
        var catalogByCompositeKey = new Dictionary<string, NasPackageCatalogEntry>(StringComparer.Ordinal);
        var categories = new List<NasPackageCategory>();
        var serverCatalogAvailable = false;
        var communityAvailable = true;

        JsonElement? officialResp = null;
        JsonElement? othersResp = null;

        // 先刷新 SYNO.Core.Package.Server.list（特别是 forceReload=true 时），让 DSM 同步远端目录缓存后再读取
        // SYNO.Core.Package.list v2，确保 available_operation.upgrade 反映最新可更新候选而非旧缓存。
        if (capabilities.TryFind("SYNO.Core.Package.Server", out var serverCap))
        {
            var serverVer = Math.Min(2, serverCap.MaxVersion);
            using var client = clientFactory(profile);
            var official = await client.SendJsonAsync(
                profile, serverCap.Path, serverCap.Name, "list", serverVer, serverCap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["blforcereload"] = forceReload ? "true" : "false",
                    ["blloadothers"] = "false",
                },
                session, cancellationToken: ct).ConfigureAwait(false);

            officialResp = official.Clone();
            serverCatalogAvailable = true;

            if (DsmServiceJson.TryGetArray(official, out var catArr, "categories"))
            {
                var seenCat = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in catArr.EnumerateArray())
                {
                    var catId = DsmServiceJson.ReadString(c, "id");
                    var catName = DsmServiceJson.ReadString(c, "dname", "name");
                    if (!string.IsNullOrWhiteSpace(catId) && !string.IsNullOrWhiteSpace(catName) && seenCat.Add(catId))
                    {
                        categories.Add(new NasPackageCategory(catId, catName));
                    }
                }
            }

            // 尽力加载第三方/社群来源目录，失败不阻断官方与已安装目录。
            try
            {
                var others = await client.SendJsonAsync(
                    profile, serverCap.Path, serverCap.Name, "list", serverVer, serverCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["blforcereload"] = forceReload ? "true" : "false",
                        ["blloadothers"] = "true",
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                othersResp = others.Clone();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                communityAvailable = false;
            }
        }

        var installedData = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var installedMap = installedData.Installed;
        var upgradeRawMap = installedData.UpgradeRawElements;

        if (officialResp is { } offJson)
        {
            MergeServerPackagesIntoCatalog(offJson, "packages", forceBeta: false, isCommunity: false, installedMap, catalogByCompositeKey);
            MergeServerPackagesIntoCatalog(offJson, "beta_packages", forceBeta: true, isCommunity: false, installedMap, catalogByCompositeKey);
        }

        if (othersResp is { } othJson)
        {
            MergeServerPackagesIntoCatalog(othJson, "packages", forceBeta: false, isCommunity: true, installedMap, catalogByCompositeKey);
        }

        // 用 DSM 7.2.1 Package.list 返回的权威 available_operation.upgrade 对象覆盖并补全升级元数据，
        // 同时保留社群/来源与下载元数据，避免社群更新被误判为官方快速升级。
        var authoritativeUpgradeByPkgId = new Dictionary<string, NasPackageCatalogEntry>(StringComparer.Ordinal);
        foreach (var (pkgId, rawUpgrade) in upgradeRawMap)
        {
            if (!installedMap.TryGetValue(pkgId, out var inst))
            {
                continue;
            }

            var stableKey = $"{pkgId}:stable";
            var betaKey = $"{pkgId}:beta";
            catalogByCompositeKey.TryGetValue(stableKey, out var existingServerEntry);
            if (existingServerEntry is null)
            {
                catalogByCompositeKey.TryGetValue(betaKey, out existingServerEntry);
            }

            var upgradeEntry = BuildCatalogEntryFromRaw(
                rawUpgrade,
                inst,
                forceBeta: existingServerEntry?.IsBeta ?? false,
                isCommunity: existingServerEntry?.IsCommunity ?? false,
                explicitUpgrade: true);
            if (upgradeEntry is null)
            {
                continue;
            }

            if (existingServerEntry is not null)
            {
                var explicitSource = DsmServiceJson.ReadString(rawUpgrade, "source");
                var effectiveIsCommunity = string.IsNullOrWhiteSpace(explicitSource) ? existingServerEntry.IsCommunity : upgradeEntry.IsCommunity;
                var effectiveIsOfficial = string.IsNullOrWhiteSpace(explicitSource) ? existingServerEntry.IsOfficial : upgradeEntry.IsOfficial;
                var effectiveSource = string.IsNullOrWhiteSpace(explicitSource) ? existingServerEntry.Source : upgradeEntry.Source;

                upgradeEntry = upgradeEntry with
                {
                    IsCommunity = effectiveIsCommunity,
                    IsOfficial = effectiveIsOfficial,
                    SupportsQuickInstall = effectiveIsOfficial && upgradeEntry.SupportsQuickInstall,
                    Source = effectiveSource,
                    DownloadUrl = !string.IsNullOrWhiteSpace(upgradeEntry.DownloadUrl) ? upgradeEntry.DownloadUrl : existingServerEntry.DownloadUrl,
                    Checksum = !string.IsNullOrWhiteSpace(upgradeEntry.Checksum) ? upgradeEntry.Checksum : existingServerEntry.Checksum,
                    FileSizeBytes = upgradeEntry.FileSizeBytes ?? existingServerEntry.FileSizeBytes,
                    PackageType = upgradeEntry.PackageType ?? existingServerEntry.PackageType,
                    Categories = upgradeEntry.Categories.Count > 0 ? upgradeEntry.Categories : existingServerEntry.Categories,
                    ThumbnailUrls = upgradeEntry.ThumbnailUrls.Count > 0 ? upgradeEntry.ThumbnailUrls : existingServerEntry.ThumbnailUrls,
                    Changelog = !string.IsNullOrWhiteSpace(upgradeEntry.Changelog) ? upgradeEntry.Changelog : existingServerEntry.Changelog,
                    InlineIconBase64 = upgradeEntry.InlineIconBase64 ?? existingServerEntry.InlineIconBase64,
                };
            }

            catalogByCompositeKey[upgradeEntry.CatalogKey] = upgradeEntry;
            authoritativeUpgradeByPkgId[pkgId] = upgradeEntry;
        }

        // 为已安装列表融合权威升级候选或目录元数据（Logo URL、体积、Changelog、快速升级能力），确保在「已安装」页点击升级也具备完整参数。
        var installedEntries = new List<NasPackageCatalogEntry>(installedMap.Count);
        foreach (var (pkgId, inst) in installedMap)
        {
            NasPackageCatalogEntry mergedInstalled;
            if (authoritativeUpgradeByPkgId.TryGetValue(pkgId, out var upg))
            {
                mergedInstalled = upg;
            }
            else if (catalogByCompositeKey.TryGetValue($"{pkgId}:stable", out var stableMatch) ||
                     catalogByCompositeKey.TryGetValue($"{pkgId}:beta", out stableMatch))
            {
                mergedInstalled = stableMatch with
                {
                    InstalledVersion = inst.Version,
                    Status = inst.Status,
                    Startable = inst.Startable,
                    CanStart = inst.CanStart,
                    CanStop = inst.CanStop,
                    CanUninstall = inst.CanUninstall,
                    DsmApps = inst.DsmApps,
                    InstallType = inst.InstallType ?? stableMatch.InstallType,
                    InstalledTimestampUnix = inst.InstalledTimestampUnix,
                    PackageUrl = inst.PackageUrl ?? stableMatch.PackageUrl,
                    InlineIconBase64 = inst.InlineIconBase64 ?? stableMatch.InlineIconBase64,
                };
            }
            else
            {
                mergedInstalled = BuildInstalledOnlyEntry(inst);
                catalogByCompositeKey.TryAdd(mergedInstalled.CatalogKey, mergedInstalled);
            }

            installedEntries.Add(mergedInstalled);
        }

        var sortedInstalled = installedEntries.OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var sortedAll = catalogByCompositeKey.Values.OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var sortedUpdates = sortedAll.Where(static p => p.HasUpgrade).ToArray();
        var sortedBeta = sortedAll.Where(static p => p.IsBeta).ToArray();
        var sortedCommunity = sortedAll.Where(static p => p.IsCommunity).ToArray();

        return new NasPackageCatalogSnapshot(
            Installed: sortedInstalled,
            All: sortedAll,
            Updates: sortedUpdates,
            Beta: sortedBeta,
            Community: sortedCommunity,
            Categories: categories,
            CommunityAvailable: communityAvailable,
            ServerCatalogAvailable: serverCatalogAvailable);
    }

    public async Task<IReadOnlyList<NasPackageCatalogEntry>> ListPackagesByTabAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageTab tab, CancellationToken ct = default)
    {
        var snapshot = await LoadPackageCatalogSnapshotAsync(profile, capabilities, session, forceReload: false, ct).ConfigureAwait(false);
        return tab switch
        {
            NasPackageTab.Installed => snapshot.Installed,
            NasPackageTab.All => snapshot.All,
            NasPackageTab.Updates => snapshot.Updates,
            NasPackageTab.Beta => snapshot.Beta,
            NasPackageTab.Community => snapshot.Community,
            _ => snapshot.All,
        };
    }

    public async Task<NasPackageCatalogEntry?> GetPackageDetailAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, CancellationToken ct = default)
    {
        var snapshot = await LoadPackageCatalogSnapshotAsync(profile, capabilities, session, forceReload: false, ct).ConfigureAwait(false);
        return snapshot.Installed.FirstOrDefault(p => string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase))
            ?? snapshot.All.FirstOrDefault(p => string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<byte[]?> GetPackageIconBytesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, string? version, bool isInstalled,
        IReadOnlyList<string>? thumbnailUrls = null, string? inlineIconBase64 = null,
        int size = 128, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return null;
        }

        var normalizedSize = size is 72 or 128 or 256 ? size : 128;
        var cleanId = packageId.Trim();
        var cleanVer = version?.Trim() ?? string.Empty;

        // 1. 已安装套件优先调用 SYNO.Core.Package.Thumb v1（GET，凭据仅走 Cookie + X-SYNO-TOKEN 请求头）
        if (isInstalled &&
            capabilities.TryFind("SYNO.Core.Package.Thumb", out var thumbCap) &&
            thumbCap.SupportsVersion(1))
        {
            using var client = clientFactory(profile);
            var bytes = await FetchPackageThumbFromNasAsync(client, profile, thumbCap, cleanId, cleanVer, normalizedSize, session, ct)
                .ConfigureAwait(false);
            if (bytes is not null)
            {
                return bytes;
            }
        }

        // 2. 载荷内联 base64（零网络开销，即时解码）
        if (!string.IsNullOrWhiteSpace(inlineIconBase64) &&
            TryDecodeInlineIconBase64(inlineIconBase64, out var inlineBytes))
        {
            return inlineBytes;
        }

        var hasServerThumbCap = capabilities.TryFind("SYNO.Core.Package.Thumb.Server", out var serverThumbCap) &&
                                serverThumbCap.SupportsVersion(1);
        var hasExternalThumbs = thumbnailUrls is { Count: > 0 };

        // 3. 未安装目录/社群套件优先走 Server.list 提供的 thumbnail[] 无凭据 HTTPS 外链（对齐 DSM 网页版套件中心）：
        // 真实 DSM 7.2.1 的 SYNO.Core.Package.Thumb.Server 在未缓存图标时会直接返回 HTTP 200 的通用 S 占位 PNG，
        // 若先调 Thumb.Server 会短路导致所有官方/社群未安装套件均显示通用 S 占位图。
        if (!isInstalled && hasExternalThumbs)
        {
            var externalBytes = await TryFetchExternalThumbnailCandidatesAsync(thumbnailUrls!, ct).ConfigureAwait(false);
            if (externalBytes is not null)
            {
                return externalBytes;
            }
        }

        // 4. 离线/无外链或已安装回退时调用 SYNO.Core.Package.Thumb.Server v1（128 -> 72 -> 256），
        // 并检测跨多个不同套件返回完全相同 SHA-256 字节的通用占位 PNG，避免误把通用 S 当作真实 Logo。
        if (hasServerThumbCap && serverThumbCap is not null)
        {
            using var client = clientFactory(profile);
            var candidateSizes = new List<int> { normalizedSize };
            if (!candidateSizes.Contains(72)) candidateSizes.Add(72);
            if (!candidateSizes.Contains(256)) candidateSizes.Add(256);

            foreach (var candidateSize in candidateSizes)
            {
                var bytes = await FetchPackageThumbFromNasAsync(client, profile, serverThumbCap, cleanId, cleanVer, candidateSize, session, ct)
                    .ConfigureAwait(false);
                if (bytes is null)
                {
                    continue;
                }

                if (!isInstalled && IsLikelyGenericServerPlaceholder(cleanId, bytes))
                {
                    continue;
                }

                return bytes;
            }
        }

        // 5. 已安装套件全部 NAS 接口失败后的兜底无凭据 HTTPS 外链
        if (isInstalled && hasExternalThumbs)
        {
            var externalBytes = await TryFetchExternalThumbnailCandidatesAsync(thumbnailUrls!, ct).ConfigureAwait(false);
            if (externalBytes is not null)
            {
                return externalBytes;
            }
        }

        return null;
    }

    private bool IsLikelyGenericServerPlaceholder(string packageId, byte[] imageBytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(imageBytes));
        lock (_serverThumbHashGate)
        {
            if (_serverThumbHashToPkgIds.Count >= 256 && !_serverThumbHashToPkgIds.ContainsKey(hash))
            {
                _serverThumbHashToPkgIds.Clear();
            }

            if (!_serverThumbHashToPkgIds.TryGetValue(hash, out var pkgIds))
            {
                pkgIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _serverThumbHashToPkgIds[hash] = pkgIds;
            }

            pkgIds.Add(packageId);
            return pkgIds.Count >= 2;
        }
    }

    private async Task<byte[]?> TryFetchExternalThumbnailCandidatesAsync(IReadOnlyList<string> thumbnailUrls, CancellationToken ct)
    {
        foreach (var rawUrl in OrderPreferredThumbnailUrls(thumbnailUrls))
        {
            var normalizedUrl = NormalizeExternalThumbnailCandidateUrl(rawUrl);
            if (!await TryValidateExternalThumbnailUriAsync(normalizedUrl, ct).ConfigureAwait(false))
            {
                continue;
            }

            var externalBytes = await FetchExternalThumbnailBytesAsync(new Uri(normalizedUrl!), ct).ConfigureAwait(false);
            if (externalBytes is not null)
            {
                return externalBytes;
            }
        }

        return null;
    }

    /// <summary>
    /// 规范化套件目录缩略图外链：
    /// - 协议相对 //host/... 归一化为 https://；
    /// - 仅对已验证支持 HTTPS 的 Synology 官方及 SynoCommunity 套件 CDN 域名将 http:// 升级为 https://
    ///   （SynoCommunity spkrepo 在目录 JSON 中常下发 http://packages.synocommunity.com/...）；
    /// - 绝不放行明文 HTTP，也绝不自动改写任意未知第三方域名的 http:// 链接。
    /// </summary>
    internal static string? NormalizeExternalThumbnailCandidateUrl(string? rawUrl)
    {
        var trimmed = rawUrl?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = "https:" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(uri.UserInfo) &&
            (uri.IsDefaultPort || uri.Port == 80) &&
            IsKnownHttpsPackageCdnHost(uri.Host))
        {
            var builder = new UriBuilder(uri)
            {
                Scheme = Uri.UriSchemeHttps,
                Port = -1,
            };
            return builder.Uri.AbsoluteUri;
        }

        return trimmed;
    }

    private static bool IsKnownHttpsPackageCdnHost(string? rawHost)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            return false;
        }

        var host = rawHost.Trim().TrimEnd('.').ToLowerInvariant();
        return host is "synologydownload.com" or "synology.com" or "synology.cn" or "synocommunity.com" ||
               host.EndsWith(".synologydownload.com", StringComparison.Ordinal) ||
               host.EndsWith(".synology.com", StringComparison.Ordinal) ||
               host.EndsWith(".synology.cn", StringComparison.Ordinal) ||
               host.EndsWith(".synocommunity.com", StringComparison.Ordinal);
    }

    public async Task<NasPackageInstallPlan> PreparePackageInstallPlanAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasPackageCatalogEntry> requestedEntries, CancellationToken ct = default)
    {
        if (requestedEntries.Count == 0)
        {
            return new NasPackageInstallPlan([], [], [], [], [], [], IsBusy: false, BetaAgreementRequired: false, NeedsVolumeSelection: false);
        }

        using var client = clientFactory(profile);

        // Step 0：测试版通道协议检查（SYNO.Core.Package.Info.get v1）
        if (requestedEntries.Any(static e => e.IsBeta) &&
            capabilities.TryFind("SYNO.Core.Package.Info", out var infoCap) &&
            infoCap.SupportsVersion(1))
        {
            var infoData = await client.SendJsonAsync(
                profile, infoCap.Path, infoCap.Name, "get", 1, infoCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);

            var prereleaseOk = infoData.TryGetProperty("prerelease", out var pre) &&
                               pre.ValueKind == JsonValueKind.Object &&
                               DsmServiceJson.ReadBool(pre, "success") &&
                               DsmServiceJson.ReadBool(pre, "agreed");
            if (!prereleaseOk)
            {
                return new NasPackageInstallPlan([], [], [], [], [], [], IsBusy: false, BetaAgreementRequired: true, NeedsVolumeSelection: false);
            }
        }

        // Step 1：SYNO.Core.Package.feasibility_check v1（成功可仅返回 {"success":true} 无 data）
        if (capabilities.TryFind("SYNO.Core.Package", out var pkgCap) && pkgCap.SupportsVersion(1))
        {
            await SendFeasibilityCheckAsync(
                client, profile, pkgCap, "install_check",
                requestedEntries.Select(static e => e.Id).Distinct(StringComparer.Ordinal).ToArray(),
                session, ct).ConfigureAwait(false);
        }

        // Step 2：SYNO.Core.Package.Installation.get_queue 固定 v1（v2 在 DSM 7.2.1 返回 103）
        var instCap = capabilities.Require("SYNO.Core.Package.Installation", 1, 2);
        var pkgsPayload = requestedEntries.Select(static e => new
        {
            pkg = e.Id,
            operation = "install",
            version = e.Version,
            beta = e.IsBeta,
        }).ToArray();

        var queueData = await client.SendJsonAsync(
            profile, instCap.Path, instCap.Name, "get_queue", 1, instCap.RequestFormat,
            new Dictionary<string, string>
            {
                ["pkgs"] = JsonSerializer.Serialize(pkgsPayload),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var nonExist = ReadQueuePackageNames(queueData, "non_exist_pkgs");
        var conflicted = ReadQueuePackageNames(queueData, "conflicted_pkgs");
        var broken = ReadQueuePackageNames(queueData, "broken_pkgs");
        var replaced = ReadQueuePackageNames(queueData, "replaced_pkgs");
        var paused = ReadQueuePackageNames(queueData, "paused_pkgs");

        if (nonExist.Count > 0 || conflicted.Count > 0)
        {
            return new NasPackageInstallPlan([], nonExist, conflicted, broken, replaced, paused, IsBusy: false, BetaAgreementRequired: false, NeedsVolumeSelection: false);
        }

        var entryLookup = requestedEntries.ToDictionary(static e => e.CatalogKey, StringComparer.Ordinal);
        var fallbackById = requestedEntries.GroupBy(static e => e.Id, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.Ordinal);

        // 若队列包含额外依赖套件，从完整目录补齐元数据。
        var orderedEntries = new List<NasPackageCatalogEntry>();
        var queueMissingLookup = new List<(string Id, bool Beta, string? Version)>();
        if (DsmServiceJson.TryGetArray(queueData, out var queueArr, "queue"))
        {
            foreach (var step in queueArr.EnumerateArray())
            {
                var stepId = DsmServiceJson.ReadString(step, "pkg");
                if (string.IsNullOrWhiteSpace(stepId)) continue;
                var stepBeta = DsmServiceJson.ReadBool(step, "beta");
                var stepVer = DsmServiceJson.ReadString(step, "version");
                var compositeKey = $"{stepId}:{(stepBeta ? "beta" : "stable")}";

                if (entryLookup.TryGetValue(compositeKey, out var direct))
                {
                    orderedEntries.Add(direct);
                }
                else if (fallbackById.TryGetValue(stepId, out var byId))
                {
                    orderedEntries.Add(byId);
                }
                else
                {
                    queueMissingLookup.Add((stepId, stepBeta, stepVer));
                }
            }
        }

        if (queueMissingLookup.Count > 0)
        {
            var freshCatalog = await LoadPackageCatalogSnapshotAsync(profile, capabilities, session, forceReload: false, ct).ConfigureAwait(false);
            var catalogByKey = freshCatalog.All.ToDictionary(static e => e.CatalogKey, StringComparer.Ordinal);
            var catalogById = freshCatalog.All.GroupBy(static e => e.Id, StringComparer.Ordinal)
                .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.Ordinal);

            // 按队列原始顺序重新组装完整计划项
            orderedEntries.Clear();
            if (DsmServiceJson.TryGetArray(queueData, out var queueArr2, "queue"))
            {
                foreach (var step in queueArr2.EnumerateArray())
                {
                    var stepId = DsmServiceJson.ReadString(step, "pkg");
                    if (string.IsNullOrWhiteSpace(stepId)) continue;
                    var stepBeta = DsmServiceJson.ReadBool(step, "beta");
                    var compositeKey = $"{stepId}:{(stepBeta ? "beta" : "stable")}";

                    if (entryLookup.TryGetValue(compositeKey, out var found) ||
                        catalogByKey.TryGetValue(compositeKey, out found) ||
                        fallbackById.TryGetValue(stepId, out found) ||
                        catalogById.TryGetValue(stepId, out found))
                    {
                        if (!orderedEntries.Any(e => string.Equals(e.Id, found.Id, StringComparison.Ordinal)))
                        {
                            orderedEntries.Add(found);
                        }
                    }
                }
            }
        }

        if (orderedEntries.Count == 0)
        {
            orderedEntries.AddRange(requestedEntries);
        }

        // Step 3：逐项执行 SYNO.Core.Package.Installation.check 固定 v2
        var planItems = new List<NasPackageInstallPlanItem>(orderedEntries.Count);
        var needsVolumeSelection = false;
        IReadOnlyList<NasPackageVolumeInfo>? cachedSettingVolumes = null;

        foreach (var entry in orderedEntries)
        {
            ct.ThrowIfCancellationRequested();
            var isUpgrade = !string.IsNullOrWhiteSpace(entry.InstalledVersion);
            var isSystemPackage = IsSystemInstallType(entry.InstallType);
            var checkParams = BuildInstallationCheckParameters(entry.Id, entry.Version, isUpgrade, blCheckDep: false, entry.RawCheckMetadataJson, instCap.RequestFormat);

            try
            {
                var checkData = await client.SendJsonAsync(
                    profile, instCap.Path, instCap.Name, "check", Math.Min(2, instCap.MaxVersion), instCap.RequestFormat,
                    checkParams, session, cancellationToken: ct).ConfigureAwait(false);

                if (DsmServiceJson.ReadNullableBool(checkData, "is_occupied") == true)
                {
                    return new NasPackageInstallPlan([], nonExist, conflicted, broken, replaced, paused, IsBusy: true, BetaAgreementRequired: false, NeedsVolumeSelection: false);
                }

                var volumes = ParseVolumeList(checkData);
                var defaultVol = DsmServiceJson.ReadString(checkData, "volume_path")
                    ?? (volumes.Count == 1 ? volumes[0].MountPoint : string.Empty);

                if (volumes.Count == 0 && !isSystemPackage)
                {
                    cachedSettingVolumes ??= await TryReadPackageSettingVolumesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                    volumes = cachedSettingVolumes;
                    if (string.IsNullOrWhiteSpace(defaultVol) && volumes.Count == 1)
                    {
                        defaultVol = volumes[0].MountPoint;
                    }
                }

                if (!isSystemPackage && (string.IsNullOrWhiteSpace(defaultVol) || volumes.Count > 1))
                {
                    needsVolumeSelection = true;
                }

                planItems.Add(new NasPackageInstallPlanItem(entry, volumes, defaultVol, isSystemPackage, isUpgrade));
            }
            catch (AppErrorException ex) when (ex.DsmCode == PackageNoDefaultVolumeDsmCode)
            {
                cachedSettingVolumes ??= await TryReadPackageSettingVolumesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                needsVolumeSelection = true;
                planItems.Add(new NasPackageInstallPlanItem(entry, cachedSettingVolumes, string.Empty, isSystemPackage, isUpgrade));
            }
        }

        return new NasPackageInstallPlan(
            Items: planItems,
            NonExistPackages: nonExist,
            ConflictedPackages: conflicted,
            BrokenPackages: broken,
            ReplacedPackages: replaced,
            PausedPackages: paused,
            IsBusy: false,
            BetaAgreementRequired: false,
            NeedsVolumeSelection: needsVolumeSelection);
    }

    public async Task<MutationResult> ExecutePackageInstallPlanStepAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallPlanItem planItem, string volumePath, bool startAfterInstall,
        int stepIndex = 0, int totalSteps = 1,
        IProgress<NasPackageInstallProgress>? progress = null,
        Func<NasPackageDownloadCheckResult, Task<NasPackageWizardAnswers?>>? onWizardPrompt = null,
        Action<string>? onDownloadTaskStarted = null,
        CancellationToken ct = default)
    {
        var entry = planItem.Entry;
        var operation = planItem.IsUpgrade ? "nas.package_upgrade" : "nas.package_install";

        if (entry.IsPaidPackage)
        {
            return new MutationResult(
                MutationResultStatus.ConfirmedFailure, operation, false, false,
                new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unsupported, "AdminPkgPaidPurchaseRequired");
        }

        var request = new NasPackageInstallRequest(
            PackageId: entry.Id,
            VolumePath: planItem.IsSystemPackage ? (volumePath ?? string.Empty) : volumePath,
            QuickInstall: entry.SupportsQuickInstall,
            IsOfficial: entry.IsOfficial,
            IsBeta: entry.IsBeta,
            StartAfterInstall: startAfterInstall,
            DownloadUrl: entry.DownloadUrl,
            Checksum: entry.Checksum,
            FileSizeBytes: entry.FileSizeBytes,
            PackageType: entry.PackageType)
        {
            TargetVersion = entry.Version,
            RawCheckMetadataJson = entry.RawCheckMetadataJson,
        };

        return await InstallOrUpgradeCoreAsync(
            profile, capabilities, session, request,
            isUpgrade: planItem.IsUpgrade,
            allowEmptyVolume: planItem.IsSystemPackage,
            packageDisplayName: entry.Name,
            stepIndex: stepIndex,
            totalSteps: totalSteps,
            progress: progress,
            onWizardPrompt: onWizardPrompt,
            onDownloadTaskStarted: onDownloadTaskStarted,
            ct: ct).ConfigureAwait(false);
    }

    public async Task<MutationResult> CancelPackageDownloadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_cancel", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // 注意：SYNO.Core.Package.Installation.cancel v1 要求字段名为 taskid（无下划线），与 status 的 task_id 不同。
        var cap = capabilities.Require("SYNO.Core.Package.Installation", 1, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "cancel", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["taskid"] = DsmServiceJson.EncodeString(cap.RequestFormat, taskId.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.CancellationRequestedAfterSubmission,
            "nas.package_cancel",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(0, 0, 1));
    }

    public async Task<MutationResult> CleanPackageTempAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? taskId, string? uploadedFilePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(taskId) && string.IsNullOrWhiteSpace(uploadedFilePath))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_clean", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.Package.Installation", 1, 2);
        using var client = clientFactory(profile);

        if (!string.IsNullOrWhiteSpace(uploadedFilePath))
        {
            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["path"] = DsmServiceJson.EncodeString(cap.RequestFormat, uploadedFilePath.Trim()),
                },
                session, cancellationToken: ct).ConfigureAwait(false);
        }
        else
        {
            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "clean", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["task_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, taskId!.Trim()),
                },
                session, cancellationToken: ct).ConfigureAwait(false);
        }

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.package_clean", true, false, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> ControlPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, bool start, CancellationToken ct = default)
    {
        var operation = start ? "nas.package_start" : "nas.package_stop";
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        if (!await _packageMutationGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict, "AdminPkgBusyError");
        }

        try
        {
            var cap = capabilities.Require("SYNO.Core.Package.Control", 1, 1);
            using var client = clientFactory(profile);
            IReadOnlyList<string> dsmApps = [];
            var hasPkgCap = capabilities.TryFind("SYNO.Core.Package", out var pkgCap);

            if (hasPkgCap)
            {
                var installed = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                if (installed.Installed.TryGetValue(packageId, out var inst))
                {
                    dsmApps = inst.DsmApps;
                }

                if (pkgCap.SupportsVersion(1))
                {
                    await SendFeasibilityCheckAsync(
                        client, profile, pkgCap, start ? "start_check" : "stop_check", [packageId], session, ct).ConfigureAwait(false);
                }
            }

            var parameters = new Dictionary<string, string>
            {
                ["id"] = DsmServiceJson.EncodeString(cap.RequestFormat, packageId),
            };
            if (start)
            {
                // 对齐 macOS 与 dsm-packages.md：启动无界面套件也须恒传 dsm_apps=[]，避免 DSM 120 缺参。
                parameters["dsm_apps"] = JsonSerializer.Serialize(dsmApps);
            }

            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, start ? "start" : "stop", 1, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);

            if (hasPkgCap)
            {
                var verified = await PollPackageControlStateAsync(profile, capabilities, session, packageId, expectRunning: start, ct).ConfigureAwait(false);
                if (!verified)
                {
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }
            }

            return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(1, 0, 0));
        }
        finally
        {
            _packageMutationGate.Release();
        }
    }

    public Task<MutationResult> InstallPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallRequest request, CancellationToken ct = default) =>
        InstallOrUpgradeCoreAsync(
            profile, capabilities, session, request,
            isUpgrade: false, allowEmptyVolume: false, packageDisplayName: request.PackageId,
            stepIndex: 0, totalSteps: 1, progress: null, onWizardPrompt: null, onDownloadTaskStarted: null, ct: ct);

    public Task<MutationResult> UpgradePackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageInstallRequest request, CancellationToken ct = default) =>
        InstallOrUpgradeCoreAsync(
            profile, capabilities, session, request,
            isUpgrade: true, allowEmptyVolume: false, packageDisplayName: request.PackageId,
            stepIndex: 0, totalSteps: 1, progress: null, onWizardPrompt: null, onDownloadTaskStarted: null, ct: ct);

    public async Task<MutationResult> UninstallPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_uninstall", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        if (!await _packageMutationGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_uninstall", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict, "AdminPkgBusyError");
        }

        try
        {
            var cap = capabilities.Require("SYNO.Core.Package.Uninstallation", 1, 1);
            using var client = clientFactory(profile);
            IReadOnlyList<string> dsmApps = [];
            var hasPkgCap = capabilities.TryFind("SYNO.Core.Package", out var pkgCap);

            if (hasPkgCap)
            {
                var installed = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                if (installed.Installed.TryGetValue(packageId, out var inst))
                {
                    if (!inst.CanUninstall)
                    {
                        return new MutationResult(
                            MutationResultStatus.PermissionDenied, "nas.package_uninstall", false, false,
                            new MutationResultCounts(0, 1, 0), MutationErrorCategory.Permission);
                    }

                    dsmApps = inst.DsmApps;
                }

                if (pkgCap.SupportsVersion(1))
                {
                    await SendFeasibilityCheckAsync(client, profile, pkgCap, "uninstall_check", [packageId], session, ct).ConfigureAwait(false);
                }
            }

            var parameters = new Dictionary<string, string>
            {
                ["id"] = DsmServiceJson.EncodeString(cap.RequestFormat, packageId),
                // 对齐 macOS 与 dsm-packages.md：卸载始终传入 dsm_apps 数组（无桌面入口时传 []）。
                ["dsm_apps"] = JsonSerializer.Serialize(dsmApps),
            };

            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "uninstall", 1, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);

            if (hasPkgCap)
            {
                var removed = await PollPackageRemovedAsync(profile, capabilities, session, packageId, ct).ConfigureAwait(false);
                if (!removed)
                {
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, "nas.package_uninstall", true, true, new MutationResultCounts(0, 0, 1));
                }
            }

            return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.package_uninstall", true, true, new MutationResultCounts(1, 0, 0));
        }
        finally
        {
            _packageMutationGate.Release();
        }
    }

    public async Task<(string? UploadedTaskOrPath, MutationResult Result)> UploadSpkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string fileName, Stream spkStream, CancellationToken ct = default)
    {
        var safeName = string.IsNullOrWhiteSpace(fileName) ? "package.spk" : Path.GetFileName(fileName);
        var cap = capabilities.Require("SYNO.Core.Package.Installation", 1, 2);
        var fields = new Dictionary<string, string>
        {
            ["additional"] = """["description","maintainer","distributor","startable","dsm_apps","status","install_reboot","install_type","install_on_cold_storage","break_pkgs","replace_pkgs"]""",
        };

        using var client = clientFactory(profile);
        var data = await client.SendMultipartAsync(
            profile, cap.Path, cap.Name, "upload", 1, fields, "file", safeName, spkStream, session, cancellationToken: ct)
            .ConfigureAwait(false);

        var handle = DsmServiceJson.ReadString(data, "task_id", "taskid", "filename", "path");
        var status = string.IsNullOrEmpty(handle) ? MutationResultStatus.SubmittedButUnverified : MutationResultStatus.ConfirmedSuccess;
        var counts = string.IsNullOrEmpty(handle) ? new MutationResultCounts(0, 0, 1) : new MutationResultCounts(1, 0, 0);
        return (handle, new MutationResult(status, "nas.package_upload_spk", true, true, counts));
    }

    public async Task<NasPackageCenterSettings> GetPackageCenterSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var settingCap = capabilities.Require("SYNO.Core.Package.Setting", 1, 1);
        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, settingCap.Path, settingCap.Name, "get", 1, settingCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);

        var volumes = ParseVolumeList(d);

        string? defaultVolume = DsmServiceJson.ReadString(d, "default_vol", "volume_path");
        if (string.Equals(defaultVolume, "no_default_vol", StringComparison.OrdinalIgnoreCase))
        {
            defaultVolume = null;
        }

        var hasDefaultVolume = !string.IsNullOrWhiteSpace(defaultVolume);
        if (!hasDefaultVolume && capabilities.TryFind("SYNO.Core.Package.Setting.Volume", out var volCap))
        {
            try
            {
                var volData = await client.SendJsonAsync(profile, volCap.Path, volCap.Name, "get", 1, volCap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
                var volPath = DsmServiceJson.ReadString(volData, "default_vol", "volume_path");
                if (!string.IsNullOrWhiteSpace(volPath) &&
                    !string.Equals(volPath, "no_default_vol", StringComparison.OrdinalIgnoreCase))
                {
                    defaultVolume = volPath;
                    hasDefaultVolume = true;
                }
            }
            catch (AppErrorException ex) when (ex.DsmCode == PackageNoDefaultVolumeDsmCode)
            {
                // DSM 4501 明确表示尚未配置默认安装卷，不视为致命错误。
                defaultVolume = null;
                hasDefaultVolume = false;
            }
        }

        return new NasPackageCenterSettings(
            AutoUpdateEnabled: DsmServiceJson.ReadBool(d, "enable_autoupdate"),
            AutoUpdateAll: DsmServiceJson.ReadBool(d, "autoupdateall"),
            AutoUpdateImportant: DsmServiceJson.ReadBool(d, "autoupdateimportant"),
            BetaChannelEnabled: DsmServiceJson.ReadBool(d, "update_channel"),
            TrustLevel: DsmServiceJson.ReadInt(d, "trust_level"),
            EmailNotificationEnabled: DsmServiceJson.ReadBool(d, "enable_email"),
            DefaultVolumePath: defaultVolume,
            HasDefaultVolume: hasDefaultVolume,
            AvailableVolumes: volumes);
    }

    public async Task<MutationResult> UpdatePackageCenterSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasPackageCenterSettingsUpdate update, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        var succeeded = 0;

        var settingParams = new Dictionary<string, string>();
        if (update.AutoUpdateEnabled is { } au) settingParams["enable_autoupdate"] = au ? "true" : "false";
        if (update.AutoUpdateAll is { } aua) settingParams["autoupdateall"] = aua ? "true" : "false";
        if (update.AutoUpdateImportant is { } aui) settingParams["autoupdateimportant"] = aui ? "true" : "false";
        if (update.BetaChannelEnabled is { } beta) settingParams["update_channel"] = beta ? "beta" : "stable";
        if (update.TrustLevel is { } tl) settingParams["trust_level"] = tl.ToString(CultureInfo.InvariantCulture);
        if (update.EmailNotificationEnabled is { } email) settingParams["enable_email"] = email ? "true" : "false";
        if (update.DefaultVolumePath is not null)
        {
            // 对齐 macOS 与 dsm-packages.md：Setting.Volume 仅有 get 无 set，默认安装卷必须通过 SYNO.Core.Package.Setting.set 提交。
            var trimmedVol = update.DefaultVolumePath.Trim();
            settingParams["default_vol"] = string.IsNullOrEmpty(trimmedVol) ? "no_default_vol" : trimmedVol;
        }

        if (settingParams.Count > 0)
        {
            var cap = capabilities.Require("SYNO.Core.Package.Setting", 1, 1);
            if (settingParams.TryGetValue("update_channel", out var channel))
            {
                settingParams["update_channel"] = DsmServiceJson.EncodeString(cap.RequestFormat, channel);
            }

            if (settingParams.TryGetValue("default_vol", out var defVol))
            {
                settingParams["default_vol"] = DsmServiceJson.EncodeString(cap.RequestFormat, defVol);
            }

            await client.SendJsonAsync(profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat, settingParams, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (succeeded == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_settings_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.package_settings_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    public async Task<IReadOnlyList<NasPackageSourceItem>> ListPackageSourcesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.Package.Feed", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat, session: session, cancellationToken: ct).ConfigureAwait(false);
        var list = new List<NasPackageSourceItem>();
        if (DsmServiceJson.TryGetArray(d, out var arr, "items"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                var feed = DsmServiceJson.ReadString(item, "feed");
                var name = DsmServiceJson.ReadString(item, "name");
                if (!string.IsNullOrWhiteSpace(feed))
                {
                    list.Add(new NasPackageSourceItem(name ?? feed, feed));
                }
            }
        }

        return list;
    }

    public async Task<MutationResult> AddPackageSourceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string feedUrl, CancellationToken ct = default)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        var trimmedFeed = feedUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || string.IsNullOrWhiteSpace(trimmedFeed))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_source_add", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        if (!Uri.TryCreate(trimmedFeed, UriKind.Absolute, out var parsedFeed) ||
            parsedFeed.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(parsedFeed.UserInfo))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_source_add", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // DSM 7.2.1 SYNO.Core.Package.Feed.add v1 要求参数为 list（JSON 文本字符串：{"name":"...","feed":"..."}）。
        var cap = capabilities.Require("SYNO.Core.Package.Feed", 1, 1);
        var innerJson = JsonSerializer.Serialize(new { name = trimmedName, feed = trimmedFeed });
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "add", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["list"] = DsmServiceJson.EncodeString(cap.RequestFormat, innerJson),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.package_source_add", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeletePackageSourceAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string feedUrl, CancellationToken ct = default)
    {
        _ = name;
        var trimmedFeed = feedUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedFeed))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.package_source_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // DSM 7.2.1 SYNO.Core.Package.Feed.delete v1 要求参数为 list（JSON 文本字符串：["<feed-url>"]）。
        var cap = capabilities.Require("SYNO.Core.Package.Feed", 1, 1);
        var innerJson = JsonSerializer.Serialize(new[] { trimmedFeed });
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["list"] = DsmServiceJson.EncodeString(cap.RequestFormat, innerJson),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.package_source_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    // ---- 核心安装 / 升级状态机 ----

    private async Task<MutationResult> InstallOrUpgradeCoreAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        NasPackageInstallRequest request,
        bool isUpgrade,
        bool allowEmptyVolume,
        string packageDisplayName,
        int stepIndex,
        int totalSteps,
        IProgress<NasPackageInstallProgress>? progress,
        Func<NasPackageDownloadCheckResult, Task<NasPackageWizardAnswers?>>? onWizardPrompt,
        Action<string>? onDownloadTaskStarted,
        CancellationToken ct)
    {
        var operation = isUpgrade ? "nas.package_upgrade" : "nas.package_install";
        if (string.IsNullOrWhiteSpace(request.PackageId) ||
            (!allowEmptyVolume && string.IsNullOrWhiteSpace(request.VolumePath)))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        if (!await _packageMutationGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict, "AdminPkgBusyError");
        }

        try
        {
            var cap = capabilities.Require("SYNO.Core.Package.Installation", 1, 2);
            var pkgId = request.PackageId.Trim();
            var selectedVolume = request.VolumePath?.Trim() ?? string.Empty;
            var methodName = isUpgrade ? "upgrade" : "install";

            var parameters = new Dictionary<string, string>
            {
                ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, pkgId),
                ["blqinst"] = request.QuickInstall ? "true" : "false",
            };

            if (request.QuickInstall)
            {
                parameters["volume_path"] = DsmServiceJson.EncodeString(cap.RequestFormat, selectedVolume);
                parameters["is_syno"] = request.IsOfficial ? "true" : "false";
                parameters["beta"] = request.IsBeta ? "true" : "false";
                parameters["installrunpackage"] = request.StartAfterInstall ? "true" : "false";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.DownloadUrl) || string.IsNullOrWhiteSpace(request.Checksum))
                {
                    return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
                }

                parameters["url"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.DownloadUrl);
                parameters["checksum"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Checksum);
                parameters["filesize"] = Math.Max(0, request.FileSizeBytes ?? 0).ToString(CultureInfo.InvariantCulture);
                parameters["type"] = (request.PackageType ?? 0).ToString(CultureInfo.InvariantCulture);
                parameters["operation"] = DsmServiceJson.EncodeString(cap.RequestFormat, methodName);
            }

            progress?.Report(new NasPackageInstallProgress(
                pkgId, packageDisplayName, stepIndex, totalSteps,
                request.QuickInstall ? NasPackageInstallPhase.Installing : NasPackageInstallPhase.Downloading,
                0, CanCancelDownload: false));

            using var client = clientFactory(profile);
            NasPackageInstallStatus initial;
            try
            {
                initial = await SendPackageInstallationRequestAsync(
                    client, profile, cap, methodName, 1, parameters, session, ct).ConfigureAwait(false);
            }
            catch (AppErrorException ex) when (ex.DsmCode == PackageNoDefaultVolumeDsmCode)
            {
                return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict, "ErrorPackageNoDefaultVolume");
            }

            if (initial.Progress is < 0)
            {
                return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
            }

            if (!string.IsNullOrWhiteSpace(initial.TaskId) && !request.QuickInstall)
            {
                onDownloadTaskStarted?.Invoke(initial.TaskId);
            }

            var stepFinished = initial.Finished;
            var stepSuccess = initial.Success != false && initial.ErrorCode is null or 0;

            if (!stepFinished)
            {
                if (string.IsNullOrWhiteSpace(initial.TaskId))
                {
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }

                var polled = await PollInstallationTaskAsync(
                    client, profile, cap, initial.TaskId, pkgId, packageDisplayName,
                    isQuickPath: request.QuickInstall, stepIndex, totalSteps, progress, session, ct).ConfigureAwait(false);

                if (polled is null)
                {
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }

                stepFinished = polled.Finished;
                stepSuccess = polled.Success != false && polled.ErrorCode is null or 0;
            }

            if (!stepFinished)
            {
                return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
            }

            if (!stepSuccess)
            {
                return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
            }

            // 分步路径（blqinst=false）：下载完成后进入 Download.check v1 -> 代码签名门禁 -> 许可/向导 -> 复检 -> 最终 install/upgrade v1
            if (!request.QuickInstall)
            {
                progress?.Report(new NasPackageInstallProgress(
                    pkgId, packageDisplayName, stepIndex, totalSteps,
                    NasPackageInstallPhase.VerifyingDownload, null, CanCancelDownload: false));

                var dlCap = capabilities.Require("SYNO.Core.Package.Installation.Download", 1, 1);
                var dlCheckData = await client.SendJsonAsync(
                    profile, dlCap.Path, dlCap.Name, "check", 1, dlCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["taskid"] = DsmServiceJson.EncodeString(dlCap.RequestFormat, "@SYNOPKG_DOWNLOAD_" + pkgId),
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                var checkResult = ParseDownloadCheckResult(pkgId, dlCheckData);

                // 严格拒绝 codesign_error，绝不发送 check_codesign=false！
                if (!string.IsNullOrWhiteSpace(checkResult.CodesignError))
                {
                    await TryCleanTempSafeAsync(profile, capabilities, session, checkResult.TaskId, checkResult.Filename, ct).ConfigureAwait(false);
                    return new MutationResult(
                        MutationResultStatus.ConfirmedFailure, operation, false, false,
                        new MutationResultCounts(0, 1, 0), MutationErrorCategory.Permission, "AdminPkgCodesignError");
                }

                if (checkResult.HasUnsupportedWizardFields)
                {
                    await TryCleanTempSafeAsync(profile, capabilities, session, checkResult.TaskId, checkResult.Filename, ct).ConfigureAwait(false);
                    return new MutationResult(
                        MutationResultStatus.ConfirmedFailure, operation, false, false,
                        new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unsupported, "AdminPkgUnsupportedWizardInDsm");
                }

                var extraValuesJson = request.ExtraValuesJson ?? BuildDefaultExtraValuesJson(checkResult.Fields);
                var finalVolume = selectedVolume;
                var finalStartAfter = request.StartAfterInstall && checkResult.Startable && !checkResult.InstallReboot;

                if (!string.IsNullOrWhiteSpace(checkResult.LicenseText) && onWizardPrompt is null)
                {
                    await TryCleanTempSafeAsync(profile, capabilities, session, checkResult.TaskId, checkResult.Filename, ct).ConfigureAwait(false);
                    return new MutationResult(
                        MutationResultStatus.ConfirmedFailure, operation, false, false,
                        new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation, "AdminPkgOptionsRequired");
                }

                if (onWizardPrompt is not null &&
                    (!string.IsNullOrWhiteSpace(checkResult.LicenseText) || checkResult.Fields.Count > 0))
                {
                    progress?.Report(new NasPackageInstallProgress(
                        pkgId, packageDisplayName, stepIndex, totalSteps,
                        NasPackageInstallPhase.NeedsOptions, null, CanCancelDownload: false));

                    var answers = await onWizardPrompt(checkResult).ConfigureAwait(false);
                    if (answers is null || (!string.IsNullOrWhiteSpace(checkResult.LicenseText) && !answers.LicenseAccepted))
                    {
                        await TryCleanTempSafeAsync(profile, capabilities, session, checkResult.TaskId, checkResult.Filename, ct).ConfigureAwait(false);
                        return new MutationResult(
                            MutationResultStatus.CancelledBeforeSubmission, operation, false, false,
                            new MutationResultCounts(0, 0, 0));
                    }

                    extraValuesJson = string.IsNullOrWhiteSpace(answers.ExtraValuesJson) ? "{}" : answers.ExtraValuesJson;
                    if (!string.IsNullOrWhiteSpace(answers.VolumePath))
                    {
                        finalVolume = answers.VolumePath.Trim();
                    }

                    if (answers.StartAfterInstall is { } overrideStart)
                    {
                        finalStartAfter = overrideStart && checkResult.Startable && !checkResult.InstallReboot;
                    }
                }

                // 最终提交前复检 feasibility_check v1 与 Installation.check v2
                if (capabilities.TryFind("SYNO.Core.Package", out var recheckPkgCap) && recheckPkgCap.SupportsVersion(1))
                {
                    await SendFeasibilityCheckAsync(client, profile, recheckPkgCap, "install_check", [pkgId], session, ct).ConfigureAwait(false);
                }

                var recheckParams = BuildInstallationCheckParameters(
                    pkgId, request.TargetVersion ?? string.Empty, isUpgrade, blCheckDep: request.ManualUpload,
                    checkResult.RawCheckMetadataJson ?? request.RawCheckMetadataJson, cap.RequestFormat);
                var recheckData = await client.SendJsonAsync(
                    profile, cap.Path, cap.Name, "check", Math.Min(2, cap.MaxVersion), cap.RequestFormat,
                    recheckParams, session, cancellationToken: ct).ConfigureAwait(false);

                if (DsmServiceJson.ReadNullableBool(recheckData, "is_occupied") == true)
                {
                    await TryCleanTempSafeAsync(profile, capabilities, session, checkResult.TaskId, checkResult.Filename, ct).ConfigureAwait(false);
                    return new MutationResult(
                        MutationResultStatus.ConfirmedFailure, operation, false, false,
                        new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict, "AdminPkgBusyError");
                }

                // 最终同步/正式 install/upgrade v1（恒定 check_codesign = true）
                var finalParams = new Dictionary<string, string>
                {
                    ["volume_path"] = DsmServiceJson.EncodeString(cap.RequestFormat, finalVolume),
                    ["extra_values"] = DsmServiceJson.EncodeString(cap.RequestFormat, extraValuesJson),
                    ["type"] = checkResult.PackageType.ToString(CultureInfo.InvariantCulture),
                    ["check_codesign"] = "true",
                    ["force"] = request.ManualUpload ? "false" : "true",
                    ["installrunpackage"] = finalStartAfter ? "true" : "false",
                };

                if (!string.IsNullOrWhiteSpace(checkResult.TaskId))
                {
                    finalParams["task_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, checkResult.TaskId);
                }
                else if (!string.IsNullOrWhiteSpace(checkResult.Filename))
                {
                    finalParams["path"] = DsmServiceJson.EncodeString(cap.RequestFormat, checkResult.Filename);
                }
                else
                {
                    return new MutationResult(
                        MutationResultStatus.ConfirmedFailure, operation, false, false,
                        new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
                }

                progress?.Report(new NasPackageInstallProgress(
                    pkgId, packageDisplayName, stepIndex, totalSteps,
                    NasPackageInstallPhase.Installing, null, CanCancelDownload: false));

                try
                {
                    var finalResp = await SendPackageInstallationRequestAsync(
                        client, profile, cap, methodName, 1, finalParams, session, ct).ConfigureAwait(false);

                    if (finalResp.Progress is < 0 || finalResp.Success == false || finalResp.ErrorCode is > 0)
                    {
                        return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
                    }

                    if (!finalResp.Finished && !string.IsNullOrWhiteSpace(finalResp.TaskId))
                    {
                        var finalPoll = await PollInstallationTaskAsync(
                            client, profile, cap, finalResp.TaskId, pkgId, packageDisplayName,
                            isQuickPath: true, stepIndex, totalSteps, progress, session, ct).ConfigureAwait(false);
                        if (finalPoll is null || !finalPoll.Finished)
                        {
                            return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                        }

                        if (finalPoll.Success == false || finalPoll.ErrorCode is > 0)
                        {
                            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
                        }
                    }
                }
                catch (AppErrorException ex) when (ex.DsmCode is not null)
                {
                    return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
                }
                catch (OperationCanceledException)
                {
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }
                catch
                {
                    // 提交后网络中断等不确定状态：走只读列表核对，绝不自动重放 install/upgrade。
                    if (capabilities.TryFind("SYNO.Core.Package", out _))
                    {
                        var recovered = await VerifyInstalledPackageAsync(profile, capabilities, session, pkgId, request.TargetVersion, ct).ConfigureAwait(false);
                        if (recovered)
                        {
                            return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(1, 0, 0));
                        }
                    }

                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }
            }

            // Step 9：权威 Package.list v2 版本与终态回读确认（仅当能力集包含 SYNO.Core.Package 时执行）
            if (capabilities.TryFind("SYNO.Core.Package", out _))
            {
                progress?.Report(new NasPackageInstallProgress(
                    pkgId, packageDisplayName, stepIndex, totalSteps,
                    NasPackageInstallPhase.VerifyingResult, 1.0, CanCancelDownload: false));

                var verified = await VerifyInstalledPackageAsync(profile, capabilities, session, pkgId, request.TargetVersion, ct).ConfigureAwait(false);
                if (!verified)
                {
                    progress?.Report(new NasPackageInstallProgress(
                        pkgId, packageDisplayName, stepIndex, totalSteps,
                        NasPackageInstallPhase.Unverified, null, CanCancelDownload: false));
                    return new MutationResult(MutationResultStatus.SubmittedButUnverified, operation, true, true, new MutationResultCounts(0, 0, 1));
                }
            }

            progress?.Report(new NasPackageInstallProgress(
                pkgId, packageDisplayName, stepIndex, totalSteps,
                NasPackageInstallPhase.Completed, 1.0, CanCancelDownload: false));

            return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(1, 0, 0));
        }
        finally
        {
            _packageMutationGate.Release();
        }
    }

    private async Task<NasPackageInstallStatus?> PollInstallationTaskAsync(
        DsmApiClient client,
        NasProfile profile,
        ApiCapability cap,
        string taskId,
        string packageId,
        string packageDisplayName,
        bool isQuickPath,
        int stepIndex,
        int totalSteps,
        IProgress<NasPackageInstallProgress>? progress,
        AuthSession session,
        CancellationToken ct)
    {
        for (var poll = 0; poll < 180; poll++)
        {
            ct.ThrowIfCancellationRequested();

            // 关键修复：SYNO.Core.Package.Installation.status v1 必须传 task_id（带下划线）！
            var status = await SendPackageInstallationRequestAsync(
                client, profile, cap, "status", 1,
                new Dictionary<string, string>
                {
                    ["task_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, taskId),
                },
                session, ct).ConfigureAwait(false);

            var clampedFraction = status.Progress is { } frac && double.IsFinite(frac)
                ? Math.Clamp(frac, 0.0, 1.0)
                : (double?)null;

            progress?.Report(new NasPackageInstallProgress(
                packageId,
                packageDisplayName,
                stepIndex,
                totalSteps,
                isQuickPath ? NasPackageInstallPhase.Installing : NasPackageInstallPhase.Downloading,
                clampedFraction,
                CanCancelDownload: !isQuickPath && !status.Finished,
                ActiveTaskId: taskId));

            if (status.Finished)
            {
                return status;
            }

            if (PackageInstallPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(PackageInstallPollInterval, ct).ConfigureAwait(false);
            }
        }

        return null;
    }

    private async Task<bool> VerifyInstalledPackageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, string? expectedVersion, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var installed = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                if (installed.Installed.TryGetValue(packageId, out var current))
                {
                    var versionOk = string.IsNullOrWhiteSpace(expectedVersion) ||
                                    string.Equals(current.Version, expectedVersion, StringComparison.OrdinalIgnoreCase);
                    if (versionOk && IsTerminalPackageStatus(current.Status))
                    {
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch
            {
                // 回读短暂失败不自动重放写请求，仅重试只读列表。
            }

            if (attempt < 4 && PackageInstallPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(PackageInstallPollInterval, ct).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task<bool> PollPackageControlStateAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, bool expectRunning, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var installed = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                if (installed.Installed.TryGetValue(packageId, out var current))
                {
                    var normalized = current.Status.Trim().ToLowerInvariant();
                    if (expectRunning && normalized is "running" or "active")
                    {
                        return true;
                    }

                    if (!expectRunning && normalized is "stopped" or "inactive")
                    {
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch
            {
                // 只读回读失败时继续有限次重试。
            }

            if (attempt < 9 && PackageInstallPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(PackageInstallPollInterval, ct).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task<bool> PollPackageRemovedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string packageId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var installed = await LoadInstalledRawMapAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                if (!installed.Installed.ContainsKey(packageId))
                {
                    return true;
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch
            {
                // 只读回读失败时继续有限次重试。
            }

            if (attempt < 9 && PackageInstallPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(PackageInstallPollInterval, ct).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task TryCleanTempSafeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? taskId, string? filename, CancellationToken ct)
    {
        try
        {
            await CleanPackageTempAsync(profile, capabilities, session, taskId, filename, ct).ConfigureAwait(false);
        }
        catch
        {
            // 清理暂存包失败不覆盖主错误提示。
        }
    }

    private async Task<IReadOnlyList<NasPackageVolumeInfo>> TryReadPackageSettingVolumesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct)
    {
        try
        {
            var settings = await GetPackageCenterSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
            return settings.AvailableVolumes;
        }
        catch
        {
            return [];
        }
    }

    private static async Task SendFeasibilityCheckAsync(
        DsmApiClient client,
        NasProfile profile,
        ApiCapability pkgCap,
        string checkType,
        IReadOnlyList<string> packageIds,
        AuthSession session,
        CancellationToken ct)
    {
        // DSM 7.2.1 feasibility_check v1 成功时常仅返回 {"success":true} 而无 data 属性，SendJsonAsync 已安全兼容。
        _ = await client.SendJsonAsync(
            profile, pkgCap.Path, pkgCap.Name, "feasibility_check", 1, pkgCap.RequestFormat,
            new Dictionary<string, string>
            {
                ["type"] = DsmServiceJson.EncodeString(pkgCap.RequestFormat, checkType),
                ["packages"] = JsonSerializer.Serialize(packageIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);
    }

    private static async Task<NasPackageInstallStatus> SendPackageInstallationRequestAsync(
        DsmApiClient client,
        NasProfile profile,
        ApiCapability capability,
        string method,
        int version,
        IReadOnlyDictionary<string, string> parameters,
        AuthSession session,
        CancellationToken ct)
    {
        // 通过 SendStreamAsync 读取原始信封，以合并顶层 taskid/progress/finished 与 data 节点。
        using var response = await client.SendStreamAsync(
            profile, capability.Path, capability.Name, method, version, capability.RequestFormat,
            parameters, session, HttpMethod.Post, cancellationToken: ct).ConfigureAwait(false);

        var bytes = await DsmServiceJson.ReadBoundedResponseBytesAsync(response, DsmApiClient.DefaultMaxJsonBytes, ct).ConfigureAwait(false);
        return ParsePackageInstallationEnvelope(bytes);
    }

    /// <summary>
    /// 套件安装响应信封解析：
    /// - 合并顶层 taskid/task_id/progress/finished/blqinst/success 与 data 内字段；
    /// - 将 DSM 4501 映射为未配置默认卷错误（ErrorPackageNoDefaultVolume）。
    /// </summary>
    internal static NasPackageInstallStatus ParsePackageInstallationEnvelope(byte[] bodyBytes)
    {
        using var doc = JsonDocument.Parse(bodyBytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        if (!root.TryGetProperty("success", out var successProp) || successProp.ValueKind != JsonValueKind.True)
        {
            if (root.TryGetProperty("error", out var errObj) &&
                errObj.ValueKind == JsonValueKind.Object &&
                errObj.TryGetProperty("code", out var codeProp) &&
                codeProp.TryGetInt32(out var code))
            {
                if (code == PackageNoDefaultVolumeDsmCode)
                {
                    throw new AppErrorException(
                        AppErrorCategory.Conflict,
                        isRetryable: false,
                        safeMessageKey: "ErrorPackageNoDefaultVolume",
                        dsmCode: PackageNoDefaultVolumeDsmCode);
                }

                throw DsmErrorMapper.MapDsmCode(code);
            }

            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        var hasData = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object;
        var taskId = DsmServiceJson.ReadString(root, "taskid", "task_id")
            ?? (hasData ? DsmServiceJson.ReadString(data, "taskid", "task_id") : null);
        var progress = DsmServiceJson.ReadNullableDouble(root, "progress")
            ?? (hasData ? DsmServiceJson.ReadNullableDouble(data, "progress") : null);
        var finished = DsmServiceJson.ReadNullableBool(root, "finished", "finish")
            ?? (hasData ? DsmServiceJson.ReadNullableBool(data, "finished", "finish") : null)
            ?? false;
        var quick = DsmServiceJson.ReadNullableBool(root, "blqinst")
            ?? (hasData ? DsmServiceJson.ReadNullableBool(data, "blqinst") : null)
            ?? false;
        var errorCode = DsmServiceJson.ReadNullableInt(root, "error_code")
            ?? (hasData ? DsmServiceJson.ReadNullableInt(data, "error_code") : null);
        var opSuccess = hasData && data.TryGetProperty("success", out _)
            ? DsmServiceJson.ReadNullableBool(data, "success")
            : DsmServiceJson.ReadNullableBool(root, "success");

        return new NasPackageInstallStatus(taskId, progress, finished, quick, errorCode)
        {
            Success = opSuccess,
        };
    }

    // ---- 图标获取与安全校验 ----

    private async Task<byte[]?> FetchPackageThumbFromNasAsync(
        DsmApiClient client,
        NasProfile profile,
        ApiCapability cap,
        string packageId,
        string version,
        int size,
        AuthSession session,
        CancellationToken ct)
    {
        using var thumbTimeoutCts = PackageThumbNasTimeout > TimeSpan.Zero
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : null;
        thumbTimeoutCts?.CancelAfter(PackageThumbNasTimeout);
        var effectiveCt = thumbTimeoutCts?.Token ?? ct;

        try
        {
            using var response = await client.SendStreamAsync(
                profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, packageId),
                    ["ver"] = DsmServiceJson.EncodeString(cap.RequestFormat, version),
                    ["size"] = size.ToString(CultureInfo.InvariantCulture),
                },
                session, HttpMethod.Get, cancellationToken: effectiveCt).ConfigureAwait(false);

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not null && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var bytes = await DsmServiceJson.ReadBoundedResponseBytesAsync(response, MaxPackageNasIconBytes, effectiveCt).ConfigureAwait(false);
            return IsValidPackageImageBytes(bytes) ? bytes : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private const int MaxExternalThumbnailRedirects = 5;

    private async Task<byte[]?> FetchExternalThumbnailBytesAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            var http = ExternalThumbnailClientFactory?.Invoke() ?? SharedExternalThumbClient;
            var currentUri = uri;

            // 保持底层 AllowAutoRedirect=false 与 UseCookies=false，手动跟踪最多 5 跳 HTTPS 重定向并在每一跳复核 SSRF。
            for (var hop = 0; hop <= MaxExternalThumbnailRedirects; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                request.Headers.TryAddWithoutValidation("Accept", "image/png, image/jpeg, image/webp, image/gif, image/*;q=0.8");
                request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) LanStash/1.0");

                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                var statusCode = (int)response.StatusCode;
                if (statusCode is 301 or 302 or 303 or 307 or 308 &&
                    response.Headers.Location is { } location)
                {
                    if (hop >= MaxExternalThumbnailRedirects)
                    {
                        return null;
                    }

                    var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (!await TryValidateExternalThumbnailUriAsync(nextUri.AbsoluteUri, ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    currentUri = nextUri;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType is not null &&
                    (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
                     mediaType.Contains("html", StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                var bytes = await DsmServiceJson.ReadBoundedResponseBytesAsync(response, MaxPackageExternalIconBytes, ct).ConfigureAwait(false);
                return IsValidPackageImageBytes(bytes) ? bytes : null;
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static IEnumerable<string> OrderPreferredThumbnailUrls(IReadOnlyList<string> rawUrls)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var preferred = new List<string>();
        var others = new List<string>();

        foreach (var raw in rawUrls)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
            {
                continue;
            }

            if (trimmed.Contains("256", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("128", StringComparison.OrdinalIgnoreCase))
            {
                preferred.Add(trimmed);
            }
            else
            {
                others.Add(trimmed);
            }
        }

        foreach (var url in preferred) yield return url;
        foreach (var url in others) yield return url;
    }

    private async Task<bool> TryValidateExternalThumbnailUriAsync(string? rawUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var host = uri.Host.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (host is "localhost" ||
            host.EndsWith(".localhost", StringComparison.Ordinal) ||
            host.EndsWith(".local", StringComparison.Ordinal) ||
            host.EndsWith(".internal", StringComparison.Ordinal) ||
            host.EndsWith(".lan", StringComparison.Ordinal) ||
            host.EndsWith(".home.arpa", StringComparison.Ordinal) ||
            host.EndsWith(".localdomain", StringComparison.Ordinal))
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            // 字面 IP 地址一律按最严格 SSRF 列表校验（包含回环、私网、链路本地、CGNAT 与 IPv6 ULA）。
            return !IsBlockedSsrfAddress(ip);
        }

        // 拒绝单标签内网短主机名（如 nas / router），仅允许公网标准多级域名。
        if (!host.Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        var hasSystemProxy = ExternalHostResolver is null && IsSystemProxyConfiguredForUri(uri);

        try
        {
            IPAddress[] addresses;
            if (ExternalHostResolver is not null)
            {
                addresses = await ExternalHostResolver(host, ct).ConfigureAwait(false);
            }
            else
            {
                using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                dnsCts.CancelAfter(TimeSpan.FromSeconds(4));
                addresses = await Dns.GetHostAddressesAsync(host, dnsCts.Token).ConfigureAwait(false);
            }

            if (addresses.Length == 0)
            {
                return hasSystemProxy;
            }

            // 对公网多级域名，允许 Windows TUN/VPN/代理分配的 Fake-IP（198.18.0.0/15、100.64.0.0/10、fc00::/7），
            // 但仍严格拦截任何解析到回环、RFC1918 内网、链路本地或云元数据地址的域名。
            return addresses.All(static addr => !IsBlockedResolvedHostAddress(addr));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 当本机配置了系统 HTTP 代理且无本地直连 DNS 时，允许无凭据 HTTPS 客户端经系统代理发起请求。
            return hasSystemProxy;
        }
    }

    private static bool IsSystemProxyConfiguredForUri(Uri uri)
    {
        try
        {
            var proxy = HttpClient.DefaultProxy;
            if (proxy is null || proxy.IsBypassed(uri))
            {
                return false;
            }

            var proxyUri = proxy.GetProxy(uri);
            return proxyUri is not null && !Uri.Equals(proxyUri, uri);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 公网 FQDN 解析结果 SSRF 检查：
    /// 始终拦截回环、未指定、多播/广播、链路本地/元数据与 RFC1918 局域网段，
    /// 放行 Windows TUN/VPN 透明代理常见的 Fake-IP 段（198.18.0.0/15、100.64.0.0/10、fc00::/7）。
    /// </summary>
    internal static bool IsBlockedResolvedHostAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) ||
            address.Equals(IPAddress.Any) ||
            address.Equals(IPAddress.IPv6Any) ||
            address.Equals(IPAddress.None) ||
            address.Equals(IPAddress.Broadcast))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 0 ||
                   b[0] == 10 ||
                   b[0] == 127 ||
                   (b[0] == 169 && b[1] == 254) ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   b[0] >= 224;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal;
        }

        return true;
    }

    internal static bool IsBlockedSsrfAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IsBlockedResolvedHostAddress(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            // CGNAT 100.64.0.0/10 对字面 IP 仍然拦截
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            // Unique Local Address fc00::/7 对字面 IP 仍然拦截
            return (b[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    internal static bool IsValidPackageImageBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 4)
        {
            return false;
        }

        // 严格拒绝 JSON 报错信封
        foreach (var ch in bytes)
        {
            if (ch is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') continue;
            if (ch is (byte)'{' or (byte)'[') return false;
            break;
        }

        // PNG: 89 50 4E 47
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return true;
        }

        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return true;
        }

        // GIF: 47 49 46 38 (GIF8)
        if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38)
        {
            return true;
        }

        // WebP: RIFF....WEBP
        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return true;
        }

        // BMP: 42 4D / ICO: 00 00 01 00
        if ((bytes[0] == 0x42 && bytes[1] == 0x4D) ||
            (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x00))
        {
            return true;
        }

        return false;
    }

    private static bool TryDecodeInlineIconBase64(string raw, out byte[] decoded)
    {
        decoded = [];
        var trimmed = raw.Trim();
        var commaIndex = trimmed.IndexOf(',');
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIndex >= 0)
        {
            trimmed = trimmed[(commaIndex + 1)..];
        }

        if (trimmed.Length == 0 || trimmed.Length > MaxPackageNasIconBytes * 2)
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromBase64String(trimmed);
            if (bytes.Length <= MaxPackageNasIconBytes && IsValidPackageImageBytes(bytes))
            {
                decoded = bytes;
                return true;
            }
        }
        catch
        {
            // 非法 base64 静默降级
        }

        return false;
    }

    private static HttpClient CreateCookieLessExternalClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    // ---- 目录读取与合并辅助 ----

    private sealed record InstalledPackageRaw(
        string Id,
        string Name,
        string Version,
        string Status,
        string Description,
        string Maintainer,
        string Distributor,
        bool Startable,
        bool CanStart,
        bool CanStop,
        bool CanUninstall,
        string? InstallType,
        IReadOnlyList<string> DsmApps,
        long? InstalledTimestampUnix,
        bool HasExplicitInstallTime,
        string? PackageUrl,
        string? InlineIconBase64,
        bool HasAvailableOperationObject);

    private async Task<(Dictionary<string, InstalledPackageRaw> Installed, Dictionary<string, JsonElement> UpgradeRawElements)>
        LoadInstalledRawMapAsync(NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct)
    {
        var cap = capabilities.Require("SYNO.Core.Package", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "1000",
                ["additional"] = """["status","description","install_type","startable","dsm_apps","available_operation","ctl_uninstall","maintainer","distributor","url"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var installed = new Dictionary<string, InstalledPackageRaw>(StringComparer.Ordinal);
        var upgrades = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        if (!DsmServiceJson.TryGetArray(data, out var arr, "packages"))
        {
            return (installed, upgrades);
        }

        foreach (var p in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(p, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var add = p.TryGetProperty("additional", out var addObj) && addObj.ValueKind == JsonValueKind.Object ? addObj : p;
            var version = DsmServiceJson.ReadString(p, "version") ?? string.Empty;
            var status = DsmServiceJson.ReadString(add, "status", "status_code") ?? "unknown";
            var lowerStatus = status.Trim().ToLowerInvariant();
            var isRunning = lowerStatus is "running" or "active";
            var isStopped = lowerStatus is "stopped" or "inactive";
            var startable = DsmServiceJson.ReadBool(add, "startable");
            var installType = DsmServiceJson.ReadString(add, "install_type");
            var ctlUninstall = DsmServiceJson.ReadNullableBool(add, "ctl_uninstall");
            var isSystem = IsSystemInstallType(installType);

            var hasOpObject = false;
            var opSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (add.TryGetProperty("available_operation", out var ops))
            {
                if (ops.ValueKind == JsonValueKind.Object)
                {
                    hasOpObject = true;
                    if (ops.TryGetProperty("upgrade", out var upg) && upg.ValueKind == JsonValueKind.Object)
                    {
                        upgrades[id] = upg.Clone();
                    }
                }
                else if (ops.ValueKind == JsonValueKind.Array)
                {
                    foreach (var op in ops.EnumerateArray())
                    {
                        if (op.ValueKind == JsonValueKind.String && op.GetString() is { Length: > 0 } opStr)
                        {
                            opSet.Add(opStr);
                        }
                    }
                }
            }

            var canStart = startable && isStopped && (hasOpObject || opSet.Contains("start") || opSet.Count == 0);
            var canStop = startable && isRunning && (hasOpObject || opSet.Contains("stop") || opSet.Count == 0);
            var canUninstall = !isSystem &&
                               ctlUninstall != false &&
                               (ctlUninstall == true || opSet.Contains("uninstall") || (ctlUninstall is null && !hasOpObject && opSet.Count == 0));

            var dsmApps = ReadDsmApps(add);
            var normalizedTs = ParsePackageTimestamp(p, add, out var hasExplicitInstallTime);

            string? pkgUrl = null;
            if (add.TryGetProperty("url", out var urlProp))
            {
                if (urlProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var u in urlProp.EnumerateArray())
                    {
                        if (u.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(u.GetString()))
                        {
                            pkgUrl = u.GetString();
                            break;
                        }
                    }
                }
                else if (urlProp.ValueKind == JsonValueKind.String)
                {
                    pkgUrl = urlProp.GetString();
                }
            }

            var (_, inlineIcon) = ExtractThumbnailsAndInlineIcon(p, add);

            installed[id] = new InstalledPackageRaw(
                Id: id,
                Name: DsmServiceJson.ReadString(p, "name") ?? id,
                Version: version,
                Status: status,
                Description: SanitizePackageText(DsmServiceJson.ReadString(add, "description")),
                Maintainer: DsmServiceJson.ReadString(add, "maintainer") ?? string.Empty,
                Distributor: DsmServiceJson.ReadString(add, "distributor") ?? string.Empty,
                Startable: startable,
                CanStart: canStart,
                CanStop: canStop,
                CanUninstall: canUninstall,
                InstallType: installType,
                DsmApps: dsmApps,
                InstalledTimestampUnix: normalizedTs,
                HasExplicitInstallTime: hasExplicitInstallTime,
                PackageUrl: pkgUrl,
                InlineIconBase64: inlineIcon,
                HasAvailableOperationObject: hasOpObject);
        }

        SanitizeSnapshotClockTimestamps(installed, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return (installed, upgrades);
    }

    /// <summary>
    /// 解析套件安装时间：缺失或 0 一律返回 null（绝不回退 DateTime.Now）；
    /// 优先读取显式 install_time/installed_at，其次兼容 timestamp（支持毫秒自动归一为秒）。
    /// </summary>
    internal static long? ParsePackageTimestamp(JsonElement pkgObj, JsonElement additionalObj, out bool isExplicitInstallTime)
    {
        var explicitTs = DsmServiceJson.ReadNullableLong(additionalObj, "install_time", "installed_at")
            ?? DsmServiceJson.ReadNullableLong(pkgObj, "install_time", "installed_at");
        if (explicitTs is > 0)
        {
            isExplicitInstallTime = true;
            return explicitTs.Value > 10_000_000_000L ? explicitTs.Value / 1000L : explicitTs.Value;
        }

        isExplicitInstallTime = false;
        var rawTs = DsmServiceJson.ReadNullableLong(pkgObj, "timestamp")
            ?? DsmServiceJson.ReadNullableLong(additionalObj, "timestamp");
        if (rawTs is not > 0)
        {
            return null;
        }

        return rawTs.Value > 10_000_000_000L ? rawTs.Value / 1000L : rawTs.Value;
    }

    /// <summary>
    /// 过滤真实 DSM 7.2.1 Package.list 返回的查询快照时间戳：
    /// 当批量列表中 3 个及以上未提供显式 install_time 的套件共享 5 秒内相同的 timestamp，
    /// 或内置系统套件的 timestamp 与当前时刻差值小于 2 分钟时，判定为服务端列表查询时钟而非安装时间并置为 null。
    /// </summary>
    private static void SanitizeSnapshotClockTimestamps(Dictionary<string, InstalledPackageRaw> installed, long nowUnixSeconds)
    {
        var fallbackStamped = installed.Values
            .Where(static item => !item.HasExplicitInstallTime && item.InstalledTimestampUnix is > 0)
            .ToList();

        var isBatchSnapshotClock = false;
        if (fallbackStamped.Count >= 3)
        {
            var timestamps = fallbackStamped.Select(static item => item.InstalledTimestampUnix!.Value).OrderBy(static t => t).ToArray();
            var median = timestamps[timestamps.Length / 2];
            var clusteredCount = timestamps.Count(t => Math.Abs(t - median) <= 5);
            if (clusteredCount >= 3 && clusteredCount * 10 >= timestamps.Length * 8)
            {
                isBatchSnapshotClock = true;
            }
        }

        foreach (var item in fallbackStamped)
        {
            var isSystemClockEcho = IsSystemInstallType(item.InstallType) &&
                                    Math.Abs(item.InstalledTimestampUnix!.Value - nowUnixSeconds) <= 120;
            if (isBatchSnapshotClock || isSystemClockEcho)
            {
                installed[item.Id] = item with { InstalledTimestampUnix = null };
            }
        }
    }

    /// <summary>
    /// 提取套件缩略图 URL 列表与内联 Base64 图标：兼容 thumbnail 字符串数组/单字符串、
    /// 嵌套 info/additional 节点以及以 URL 形式返回的 icon_256/icon_128/icon_72 字段。
    /// </summary>
    internal static (IReadOnlyList<string> ThumbnailUrls, string? InlineIconBase64) ExtractThumbnailsAndInlineIcon(
        JsonElement primary, JsonElement secondary)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? inlineBase64 = null;

        void AddUrl(string? raw)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                trimmed = "https:" + trimmed;
            }

            if (seen.Add(trimmed))
            {
                urls.Add(trimmed);
            }
        }

        void InspectContainer(JsonElement obj)
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            ReadOnlySpan<string> thumbKeys = ["thumbnail", "thumbnails", "thumb", "thumbs", "icon_url", "icon_urls"];
            foreach (var key in thumbKeys)
            {
                if (!obj.TryGetProperty(key, out var prop)) continue;
                if (prop.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in prop.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.String)
                        {
                            AddUrl(entry.GetString());
                        }
                        else if (entry.ValueKind == JsonValueKind.Object)
                        {
                            AddUrl(DsmServiceJson.ReadString(entry, "url", "src", "href"));
                        }
                    }
                }
                else if (prop.ValueKind == JsonValueKind.String)
                {
                    AddUrl(prop.GetString());
                }
            }

            ReadOnlySpan<string> iconKeys = ["icon_256", "icon_128", "icon_72", "icon"];
            foreach (var key in iconKeys)
            {
                if (!obj.TryGetProperty(key, out var iconProp)) continue;
                if (iconProp.ValueKind == JsonValueKind.Object)
                {
                    InspectContainer(iconProp);
                    ReadOnlySpan<string> sizeKeys = ["256", "128", "72"];
                    foreach (var sizeKey in sizeKeys)
                    {
                        var nestedVal = DsmServiceJson.ReadString(iconProp, sizeKey)?.Trim();
                        if (string.IsNullOrEmpty(nestedVal)) continue;
                        if (nestedVal.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                            nestedVal.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            nestedVal.StartsWith("//", StringComparison.Ordinal))
                        {
                            AddUrl(nestedVal);
                        }
                        else if (inlineBase64 is null)
                        {
                            inlineBase64 = nestedVal;
                        }
                    }

                    continue;
                }

                if (iconProp.ValueKind != JsonValueKind.String) continue;
                var value = iconProp.GetString()?.Trim();
                if (string.IsNullOrEmpty(value)) continue;
                if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    value.StartsWith("//", StringComparison.Ordinal))
                {
                    AddUrl(value);
                }
                else if (inlineBase64 is null)
                {
                    inlineBase64 = value;
                }
            }
        }

        InspectContainer(primary);
        if (primary.ValueKind == JsonValueKind.Object)
        {
            if (primary.TryGetProperty("info", out var infoObj) && infoObj.ValueKind == JsonValueKind.Object)
            {
                InspectContainer(infoObj);
            }

            if (primary.TryGetProperty("additional", out var addObj) && addObj.ValueKind == JsonValueKind.Object)
            {
                InspectContainer(addObj);
            }
        }

        if (secondary.ValueKind == JsonValueKind.Object)
        {
            InspectContainer(secondary);
        }

        return (urls, inlineBase64);
    }

    private static void MergeServerPackagesIntoCatalog(
        JsonElement response,
        string arrayKey,
        bool forceBeta,
        bool isCommunity,
        IReadOnlyDictionary<string, InstalledPackageRaw> installedMap,
        Dictionary<string, NasPackageCatalogEntry> catalog)
    {
        if (!DsmServiceJson.TryGetArray(response, out var arr, arrayKey))
        {
            return;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            installedMap.TryGetValue(id, out var inst);
            var entry = BuildCatalogEntryFromRaw(item, inst, forceBeta, isCommunity, explicitUpgrade: false);
            if (entry is null)
            {
                continue;
            }

            // 同复合键下官方源优先，避免第三方同名条目覆盖官方元数据。
            if (catalog.TryGetValue(entry.CatalogKey, out var existing) && existing.IsOfficial && !entry.IsOfficial)
            {
                continue;
            }

            catalog[entry.CatalogKey] = entry;
        }
    }

    private static NasPackageCatalogEntry? BuildCatalogEntryFromRaw(
        JsonElement raw,
        InstalledPackageRaw? installed,
        bool forceBeta,
        bool isCommunity,
        bool explicitUpgrade)
    {
        var id = DsmServiceJson.ReadString(raw, "id") ?? installed?.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var isBeta = forceBeta || DsmServiceJson.ReadBool(raw, "beta", "is_beta");
        var source = DsmServiceJson.ReadString(raw, "source") ?? (isCommunity ? "community" : "syno");
        var isOfficial = string.Equals(source, "syno", StringComparison.OrdinalIgnoreCase);
        var version = DsmServiceJson.ReadString(raw, "version") ?? installed?.Version ?? string.Empty;
        var isInstalled = installed is not null;

        // 严格遵循 DSM 7.2.1 快速安装/升级判定规则（!= false，而非 == true）
        var quickFlagKey = isInstalled ? "qupgrade" : "qinst";
        var topQuickFlag = DsmServiceJson.ReadNullableBool(raw, quickFlagKey);
        bool? infoBlQinst = raw.TryGetProperty("info", out var infoObj) && infoObj.ValueKind == JsonValueKind.Object
            ? DsmServiceJson.ReadNullableBool(infoObj, "blqinst")
            : null;
        var supportsQuick = isOfficial && topQuickFlag != false && infoBlQinst != false;

        // 权威升级规则：
        // 1. 优先采信 DSM Package.list 返回的 available_operation.upgrade 显式候选；
        // 2. 若 Server.list（含官方/社群源）中存在同通道且严格更新的版本（按 Synology 版本分段数值比较，绝不误判降级或 Beta），
        //    即使 DSM 7 的 Package.list 返回空 available_operation:{} 也能准确归入「可更新」清单。
        var versionDiffers = isInstalled &&
                             !string.IsNullOrWhiteSpace(version) &&
                             !string.Equals(installed!.Version, version, StringComparison.OrdinalIgnoreCase);
        var hasUpgrade = explicitUpgrade
            ? versionDiffers
            : (versionDiffers && !isBeta && IsSynologyVersionNewer(version, installed!.Version));

        var categories = ReadStringArray(raw, "category");
        var (thumbnails, rawInlineIcon) = ExtractThumbnailsAndInlineIcon(raw, default);
        var inlineIcon = rawInlineIcon ?? installed?.InlineIconBase64;
        var rawCheckMeta = SerializeCheckForwardMetadata(raw);
        var depNames = ExtractDependencyNames(raw);
        var installType = DsmServiceJson.ReadString(raw, "install_type") ?? installed?.InstallType;
        var coldStorage = DsmServiceJson.ReadNullableBool(raw, "install_on_cold_storage");

        string? priceText = null;
        if (raw.TryGetProperty("price", out var priceProp) && priceProp.ValueKind != JsonValueKind.Null)
        {
            priceText = priceProp.ValueKind == JsonValueKind.String ? priceProp.GetString() : priceProp.GetRawText();
        }

        var dsmApps = ReadDsmApps(raw);
        if (dsmApps.Count == 0 && installed is not null)
        {
            dsmApps = installed.DsmApps;
        }

        return new NasPackageCatalogEntry(
            Id: id,
            Name: DsmServiceJson.ReadString(raw, "dname", "name") ?? installed?.Name ?? id,
            Version: version,
            InstalledVersion: installed?.Version,
            Status: installed?.Status ?? "available",
            Description: SanitizePackageText(DsmServiceJson.ReadString(raw, "desc", "description")) is { Length: > 0 } desc
                ? desc
                : (installed?.Description ?? string.Empty),
            Maintainer: DsmServiceJson.ReadString(raw, "maintainer") ?? installed?.Maintainer ?? string.Empty,
            Distributor: DsmServiceJson.ReadString(raw, "distributor") ?? installed?.Distributor ?? string.Empty,
            Startable: installed?.Startable ?? false,
            CanUninstall: installed?.CanUninstall ?? false,
            IsBeta: isBeta,
            IsCommunity: isCommunity || (!isOfficial && !string.Equals(source, "syno", StringComparison.OrdinalIgnoreCase)),
            HasUpgrade: hasUpgrade,
            SupportsQuickInstall: supportsQuick,
            DownloadUrl: DsmServiceJson.ReadString(raw, "link"),
            Checksum: DsmServiceJson.ReadString(raw, "md5"),
            FileSizeBytes: DsmServiceJson.ReadNullableLong(raw, "size"),
            PackageType: DsmServiceJson.ReadNullableInt(raw, "type"))
        {
            CatalogKey = $"{id}:{(isBeta ? "beta" : "stable")}",
            Changelog = SanitizePackageText(DsmServiceJson.ReadString(raw, "changelog")),
            Source = source,
            IsOfficial = isOfficial,
            Categories = categories,
            ThumbnailUrls = thumbnails,
            InlineIconBase64 = inlineIcon,
            DsmApps = dsmApps,
            InstallType = installType,
            InstallOnColdStorage = coldStorage,
            CanStart = installed?.CanStart ?? false,
            CanStop = installed?.CanStop ?? false,
            InstalledTimestampUnix = installed?.InstalledTimestampUnix,
            Price = priceText,
            DependencyPackageNames = depNames,
            PackageUrl = installed?.PackageUrl,
            RawCheckMetadataJson = rawCheckMeta,
        };
    }

    private static NasPackageCatalogEntry BuildInstalledOnlyEntry(InstalledPackageRaw inst) =>
        new(
            Id: inst.Id,
            Name: inst.Name,
            Version: inst.Version,
            InstalledVersion: inst.Version,
            Status: inst.Status,
            Description: inst.Description,
            Maintainer: inst.Maintainer,
            Distributor: inst.Distributor,
            Startable: inst.Startable,
            CanUninstall: inst.CanUninstall,
            IsBeta: false,
            IsCommunity: false,
            HasUpgrade: false,
            SupportsQuickInstall: false)
        {
            CatalogKey = $"{inst.Id}:stable",
            Source = "syno",
            IsOfficial = true,
            DsmApps = inst.DsmApps,
            InstallType = inst.InstallType,
            CanStart = inst.CanStart,
            CanStop = inst.CanStop,
            InstalledTimestampUnix = inst.InstalledTimestampUnix,
            PackageUrl = inst.PackageUrl,
            InlineIconBase64 = inst.InlineIconBase64,
        };

    // ---- Download.check 与向导解析辅助 ----

    internal static NasPackageDownloadCheckResult ParseDownloadCheckResult(string packageId, JsonElement data)
    {
        var hasAdd = data.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object;

        string? ReadMetaString(params string[] keys) =>
            (hasAdd ? DsmServiceJson.ReadString(add, keys) : null) ?? DsmServiceJson.ReadString(data, keys);

        var codesignError = ReadMetaString("codesign_error");
        if (string.IsNullOrWhiteSpace(codesignError))
        {
            var codesignFlag = (hasAdd ? DsmServiceJson.ReadNullableBool(add, "codesign_error") : null)
                ?? DsmServiceJson.ReadNullableBool(data, "codesign_error");
            if (codesignFlag == true)
            {
                codesignError = "codesign_error";
            }
        }

        var taskId = ReadMetaString("task_id", "taskid");
        var filename = DsmServiceJson.ReadString(data, "filename", "path");
        var pkgType = DsmServiceJson.ReadNullableInt(data, "type")
            ?? (hasAdd ? DsmServiceJson.ReadNullableInt(add, "type") : null)
            ?? 0;
        var startable = (hasAdd ? DsmServiceJson.ReadNullableBool(add, "startable") : null)
            ?? DsmServiceJson.ReadNullableBool(data, "startable")
            ?? true;
        var installReboot = (hasAdd ? DsmServiceJson.ReadNullableBool(add, "install_reboot") : null)
            ?? DsmServiceJson.ReadNullableBool(data, "install_reboot")
            ?? false;

        // DSM 7.2.1 许可字段为英式拼写 licence，兼容美式 license。
        var rawLicense = ReadMetaString("licence", "license");
        var license = string.IsNullOrWhiteSpace(rawLicense) ? null : SanitizePackageText(rawLicense);

        var (fields, hasUnsupported) = ParseWizardInstallPages(data, hasAdd ? add : default);
        var rawMeta = SerializeDownloadCheckForwardMetadata(data, hasAdd ? add : default);

        return new NasPackageDownloadCheckResult(
            PackageId: packageId,
            TaskId: taskId,
            Filename: filename,
            PackageType: pkgType,
            Startable: startable,
            InstallReboot: installReboot,
            LicenseText: license,
            Fields: fields,
            HasUnsupportedWizardFields: hasUnsupported,
            CodesignError: codesignError,
            RawCheckMetadataJson: rawMeta);
    }

    private static (IReadOnlyList<NasPackageWizardField> Fields, bool HasUnsupported) ParseWizardInstallPages(
        JsonElement data, JsonElement add)
    {
        JsonElement pagesEl = default;
        var found = (add.ValueKind == JsonValueKind.Object && add.TryGetProperty("install_pages", out pagesEl))
            || data.TryGetProperty("install_pages", out pagesEl);
        if (!found || pagesEl.ValueKind == JsonValueKind.Null)
        {
            return ([], false);
        }

        JsonDocument? parsedDoc = null;
        try
        {
            JsonElement arrayEl;
            if (pagesEl.ValueKind == JsonValueKind.Array)
            {
                arrayEl = pagesEl;
            }
            else if (pagesEl.ValueKind == JsonValueKind.String)
            {
                var rawStr = pagesEl.GetString()?.Trim();
                if (string.IsNullOrEmpty(rawStr))
                {
                    return ([], false);
                }

                // DSM install_pages 可能为 URL 编码的 JSON 文本
                var decoded = rawStr.StartsWith('[') ? rawStr : Uri.UnescapeDataString(rawStr);
                parsedDoc = JsonDocument.Parse(decoded);
                if (parsedDoc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return ([], true);
                }

                arrayEl = parsedDoc.RootElement;
            }
            else
            {
                return ([], true);
            }

            var fields = new List<NasPackageWizardField>();
            foreach (var page in arrayEl.EnumerateArray())
            {
                if (page.ValueKind != JsonValueKind.Object) continue;

                // 脚本校验/动态页面不支持，引导用户前往 DSM 完成
                if (HasNonEmptyProperty(page, "activate_v2") ||
                    HasNonEmptyProperty(page, "deactivate_v2") ||
                    HasNonEmptyProperty(page, "next_v2"))
                {
                    return (fields, true);
                }

                // DSM install_pages 实际结构为 page.items[] -> item.subitems[]，同时向下兼容旧平铺 page.subitems[]。
                if (DsmServiceJson.TryGetArray(page, out var pageItems, "items"))
                {
                    foreach (var groupItem in pageItems.EnumerateArray())
                    {
                        if (groupItem.ValueKind != JsonValueKind.Object) continue;
                        if (!ParseWizardItemContainer(groupItem, fields))
                        {
                            return (fields, true);
                        }
                    }

                    continue;
                }

                if (!DsmServiceJson.TryGetArray(page, out var subitems, "subitems"))
                {
                    continue;
                }

                foreach (var item in subitems.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    if (!ParseSingleWizardField(item, item, fields))
                    {
                        return (fields, true);
                    }
                }
            }

            return (fields, false);
        }
        catch
        {
            return ([], true);
        }
        finally
        {
            parsedDoc?.Dispose();
        }
    }

    private static bool HasUnsupportedValidator(JsonElement element)
    {
        if (!element.TryGetProperty("validator", out var val) || val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return false;
        }

        if (val.ValueKind == JsonValueKind.String)
        {
            return !string.IsNullOrWhiteSpace(val.GetString());
        }

        if (val.ValueKind == JsonValueKind.Object)
        {
            // 允许仅含基础长度/必填校验的静态 validator；存在自定义 JS 函数或正则时降级标记不支持。
            return HasNonEmptyProperty(val, "fn") ||
                   HasNonEmptyProperty(val, "regex") ||
                   HasNonEmptyProperty(val, "vtype");
        }

        return false;
    }

    private static bool ParseWizardItemContainer(JsonElement groupItem, List<NasPackageWizardField> fields)
    {
        if (DsmServiceJson.ReadBool(groupItem, "hidden") ||
            DsmServiceJson.ReadBool(groupItem, "disabled") ||
            HasUnsupportedValidator(groupItem) ||
            HasNonEmptyProperty(groupItem, "listeners") ||
            HasNonEmptyProperty(groupItem, "api_store"))
        {
            return false;
        }

        var groupType = (DsmServiceJson.ReadString(groupItem, "type") ?? string.Empty).Trim().ToLowerInvariant();
        if (groupType is "singleselect" or "radio" or "combobox")
        {
            return ParseSingleWizardField(groupItem, groupItem, fields);
        }

        if (DsmServiceJson.TryGetArray(groupItem, out var subitems, "subitems"))
        {
            foreach (var sub in subitems.EnumerateArray())
            {
                if (sub.ValueKind != JsonValueKind.Object) continue;
                if (!ParseSingleWizardField(groupItem, sub, fields))
                {
                    return false;
                }
            }

            return true;
        }

        return ParseSingleWizardField(groupItem, groupItem, fields);
    }

    private static bool ParseSingleWizardField(JsonElement container, JsonElement item, List<NasPackageWizardField> fields)
    {
        if (DsmServiceJson.ReadBool(item, "hidden") ||
            DsmServiceJson.ReadBool(item, "disabled") ||
            HasUnsupportedValidator(item) ||
            HasNonEmptyProperty(item, "listeners") ||
            HasNonEmptyProperty(item, "vtype") ||
            HasNonEmptyProperty(item, "regex") ||
            HasNonEmptyProperty(item, "api_store"))
        {
            return false;
        }

        var type = (DsmServiceJson.ReadString(item, "type")
            ?? DsmServiceJson.ReadString(container, "type")
            ?? string.Empty).Trim().ToLowerInvariant();
        var key = DsmServiceJson.ReadString(item, "key") ?? string.Empty;
        var desc = SanitizePackageText(DsmServiceJson.ReadString(item, "desc", "fieldLabel")
            ?? DsmServiceJson.ReadString(container, "desc", "fieldLabel"));
        var defaultText = DsmServiceJson.ReadString(item, "defaultValue") ?? string.Empty;
        var defaultBool = DsmServiceJson.ReadBool(item, "defaultValue");
        var allowBlank = DsmServiceJson.ReadNullableBool(item, "allowBlank");
        if (allowBlank is null && item.TryGetProperty("validator", out var valObj) && valObj.ValueKind == JsonValueKind.Object)
        {
            allowBlank = DsmServiceJson.ReadNullableBool(valObj, "allowBlank");
        }

        var required = allowBlank == false;

        switch (type)
        {
            case "desc" or "description" or "label":
                fields.Add(new NasPackageWizardField(key, desc, NasPackageWizardFieldKind.Description, defaultText, false, false, []));
                return true;
            case "textfield" or "text":
                if (string.IsNullOrWhiteSpace(key)) return false;
                var isPwd = string.Equals(DsmServiceJson.ReadString(item, "inputType"), "password", StringComparison.OrdinalIgnoreCase);
                fields.Add(new NasPackageWizardField(key, desc, isPwd ? NasPackageWizardFieldKind.Password : NasPackageWizardFieldKind.Text, defaultText, false, required, []));
                return true;
            case "password":
                if (string.IsNullOrWhiteSpace(key)) return false;
                fields.Add(new NasPackageWizardField(key, desc, NasPackageWizardFieldKind.Password, defaultText, false, required, []));
                return true;
            case "checkbox" or "toggle" or "multiselect":
                if (string.IsNullOrWhiteSpace(key)) return false;
                fields.Add(new NasPackageWizardField(key, desc, NasPackageWizardFieldKind.Checkbox, string.Empty, defaultBool, false, []));
                return true;
            case "singleselect" or "radio" or "combobox":
                var options = new List<NasPackageWizardOption>();
                var effectiveKey = key;
                if (DsmServiceJson.TryGetArray(item, out var optArr, "subitems", "store"))
                {
                    foreach (var opt in optArr.EnumerateArray())
                    {
                        if (opt.ValueKind == JsonValueKind.Array && opt.GetArrayLength() >= 1)
                        {
                            // DSM combobox store 常见为二维数组 [["val", "Label"], ...]
                            var v = opt[0].ValueKind == JsonValueKind.String ? opt[0].GetString() : opt[0].GetRawText();
                            var l = opt.GetArrayLength() >= 2
                                ? SanitizePackageText(opt[1].ValueKind == JsonValueKind.String ? opt[1].GetString() : opt[1].GetRawText())
                                : string.Empty;
                            if (!string.IsNullOrWhiteSpace(v))
                            {
                                options.Add(new NasPackageWizardOption(v, string.IsNullOrWhiteSpace(l) ? v : l));
                            }
                        }
                        else if (opt.ValueKind == JsonValueKind.String)
                        {
                            var s = opt.GetString();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                options.Add(new NasPackageWizardOption(s, s));
                            }
                        }
                        else if (opt.ValueKind == JsonValueKind.Object)
                        {
                            var optVal = DsmServiceJson.ReadString(opt, "key", "value");
                            if (!string.IsNullOrWhiteSpace(optVal))
                            {
                                var rawOptLbl = SanitizePackageText(DsmServiceJson.ReadString(opt, "desc", "label", "name"));
                                var optLbl = string.IsNullOrWhiteSpace(rawOptLbl) ? optVal : rawOptLbl;
                                options.Add(new NasPackageWizardOption(optVal, optLbl));
                                if (string.IsNullOrWhiteSpace(effectiveKey))
                                {
                                    effectiveKey = optVal;
                                }

                                if (DsmServiceJson.ReadBool(opt, "defaultValue") && string.IsNullOrEmpty(defaultText))
                                {
                                    defaultText = optVal;
                                }
                            }
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(effectiveKey) || options.Count == 0)
                {
                    return false;
                }

                var kind = type is "radio" or "singleselect" ? NasPackageWizardFieldKind.Radio : NasPackageWizardFieldKind.Choice;
                fields.Add(new NasPackageWizardField(effectiveKey, desc, kind, string.IsNullOrEmpty(defaultText) ? options[0].Value : defaultText, false, required, options));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 按 Synology 套件版本号分段数值比较（如 "2.2.2-3412" > "2.2.1-3406"、"1.10.0-100" > "1.9.9-999"）；
    /// 仅当候选版本严格高于已安装版本时返回 true，防止把降级或开发前缀误判为可更新。
    /// </summary>
    internal static bool IsSynologyVersionNewer(string? candidateVersion, string? installedVersion)
    {
        if (string.IsNullOrWhiteSpace(candidateVersion) || string.IsNullOrWhiteSpace(installedVersion))
        {
            return false;
        }

        if (string.Equals(candidateVersion.Trim(), installedVersion.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        static List<(bool IsNum, long Num, string Text)> Tokenize(string v)
        {
            var tokens = new List<(bool, long, string)>();
            var i = 0;
            while (i < v.Length)
            {
                if (!char.IsLetterOrDigit(v[i]))
                {
                    i++;
                    continue;
                }

                var start = i;
                var isDigit = char.IsDigit(v[i]);
                while (i < v.Length && char.IsDigit(v[i]) == isDigit && char.IsLetterOrDigit(v[i]))
                {
                    i++;
                }

                var seg = v[start..i];
                if (isDigit && long.TryParse(seg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                {
                    tokens.Add((true, n, seg));
                }
                else
                {
                    tokens.Add((false, 0, seg));
                }
            }

            return tokens;
        }

        var candTokens = Tokenize(candidateVersion.Trim());
        var instTokens = Tokenize(installedVersion.Trim());
        var count = Math.Max(candTokens.Count, instTokens.Count);
        for (var i = 0; i < count; i++)
        {
            var hasC = i < candTokens.Count;
            var hasI = i < instTokens.Count;
            if (!hasC) return false;
            if (!hasI) return candTokens[i].IsNum ? candTokens[i].Num > 0 : false;

            var c = candTokens[i];
            var inst = instTokens[i];
            if (c.IsNum && inst.IsNum)
            {
                if (c.Num != inst.Num) return c.Num > inst.Num;
            }
            else if (c.IsNum != inst.IsNum)
            {
                // 数字段优先于预发布字母段（例如 1.0.0-1 > 1.0.0-beta）
                return c.IsNum;
            }
            else
            {
                var cmp = StringComparer.OrdinalIgnoreCase.Compare(c.Text, inst.Text);
                if (cmp != 0) return cmp > 0;
            }
        }

        return false;
    }

    private static string BuildDefaultExtraValuesJson(IReadOnlyList<NasPackageWizardField> fields)
    {
        if (fields.Count == 0)
        {
            return "{}";
        }

        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            if (f.Kind == NasPackageWizardFieldKind.Description || string.IsNullOrWhiteSpace(f.Key))
            {
                continue;
            }

            map[f.Key] = f.Kind == NasPackageWizardFieldKind.Checkbox ? f.DefaultBool : f.DefaultText;
        }

        return JsonSerializer.Serialize(map);
    }

    private static Dictionary<string, string> BuildInstallationCheckParameters(
        string packageId,
        string version,
        bool blUpgrade,
        bool blCheckDep,
        string? rawMetadataJson,
        DsmRequestFormat format)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = DsmServiceJson.EncodeString(format, packageId),
            ["blCheckDep"] = blCheckDep ? "true" : "false",
        };
        if (!string.IsNullOrWhiteSpace(version))
        {
            parameters["ver"] = DsmServiceJson.EncodeString(format, version);
            parameters["blupgrade"] = blUpgrade ? "true" : "false";
        }

        if (!string.IsNullOrWhiteSpace(rawMetadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawMetadataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var key in CheckForwardKeys)
                    {
                        if (!doc.RootElement.TryGetProperty(key, out var val) || val.ValueKind == JsonValueKind.Null)
                        {
                            continue;
                        }

                        parameters[key] = EncodeJsonElementParameter(val, format);
                    }
                }
            }
            catch
            {
                // 忽略损坏的预检缓存，保留基础必填参数。
            }
        }

        return parameters;
    }

    private static string EncodeJsonElementParameter(JsonElement value, DsmRequestFormat format) =>
        value.ValueKind switch
        {
            JsonValueKind.String => DsmServiceJson.EncodeString(format, value.GetString() ?? string.Empty),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => value.GetRawText(),
            _ => value.GetRawText(),
        };

    private static string? SerializeCheckForwardMetadata(JsonElement raw)
    {
        using var buffer = new MemoryStream();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        var count = 0;
        foreach (var key in CheckForwardKeys)
        {
            if (raw.TryGetProperty(key, out var prop) && prop.ValueKind != JsonValueKind.Null)
            {
                writer.WritePropertyName(key);
                prop.WriteTo(writer);
                count++;
            }
        }

        writer.WriteEndObject();
        writer.Flush();
        return count > 0 ? Encoding.UTF8.GetString(buffer.ToArray()) : null;
    }

    private static string? SerializeDownloadCheckForwardMetadata(JsonElement data, JsonElement add)
    {
        (string Target, string Source)[] mapping =
        [
            ("install_type", "install_type"),
            ("install_on_cold_storage", "install_on_cold_storage"),
            ("breakpkgs", "break_pkgs"),
            ("replacepkgs", "replace_pkgs"),
        ];

        using var buffer = new MemoryStream();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        var count = 0;
        foreach (var (target, source) in mapping)
        {
            var foundProp = false;
            JsonElement prop = default;
            if (add.ValueKind == JsonValueKind.Object &&
                add.TryGetProperty(source, out var addProp) &&
                addProp.ValueKind != JsonValueKind.Null)
            {
                prop = addProp;
                foundProp = true;
            }
            else if (data.TryGetProperty(source, out var dataProp) &&
                     dataProp.ValueKind != JsonValueKind.Null)
            {
                prop = dataProp;
                foundProp = true;
            }

            if (foundProp)
            {
                writer.WritePropertyName(target);
                prop.WriteTo(writer);
                count++;
            }
        }

        writer.WriteEndObject();
        writer.Flush();
        return count > 0 ? Encoding.UTF8.GetString(buffer.ToArray()) : null;
    }

    private static IReadOnlyList<NasPackageVolumeInfo> ParseVolumeList(JsonElement parent)
    {
        var volumes = new List<NasPackageVolumeInfo>();
        if (!DsmServiceJson.TryGetArray(parent, out var volArr, "volume_list"))
        {
            return volumes;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in volArr.EnumerateArray())
        {
            var mount = DsmServiceJson.ReadString(v, "mount_point");
            if (string.IsNullOrWhiteSpace(mount) || !seen.Add(mount))
            {
                continue;
            }

            volumes.Add(new NasPackageVolumeInfo(
                MountPoint: mount,
                DisplayName: DsmServiceJson.ReadString(v, "display") ?? mount,
                FreeBytes: Math.Max(0, DsmServiceJson.ReadLong(v, "size_free")),
                TotalBytes: Math.Max(0, DsmServiceJson.ReadLong(v, "size_total"))));
        }

        return volumes;
    }

    private static IReadOnlyList<string> ReadQueuePackageNames(JsonElement queueData, string key)
    {
        var list = new List<string>();
        if (!DsmServiceJson.TryGetArray(queueData, out var arr, key))
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var name = item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : DsmServiceJson.ReadString(item, "dname", "pkg", "name", "id");
            if (!string.IsNullOrWhiteSpace(name))
            {
                list.Add(name.Trim());
            }
        }

        return list;
    }

    private static IReadOnlyList<string> ReadDsmApps(JsonElement parent)
    {
        if (!parent.TryGetProperty("dsm_apps", out var prop))
        {
            return [];
        }

        if (prop.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var entry in prop.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } s)
                {
                    list.Add(s);
                }
            }

            return list;
        }

        if (prop.ValueKind == JsonValueKind.String && prop.GetString() is { Length: > 0 } str)
        {
            return str.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        }

        return [];
    }

    private static IReadOnlyList<string> ExtractDependencyNames(JsonElement raw)
    {
        if (!raw.TryGetProperty("deppkgs", out var dep) || dep.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        var list = new List<string>();
        switch (dep.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in dep.EnumerateObject())
                {
                    if (!string.IsNullOrWhiteSpace(prop.Name))
                    {
                        list.Add(prop.Name);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in dep.EnumerateArray())
                {
                    var name = item.ValueKind == JsonValueKind.String
                        ? item.GetString()
                        : DsmServiceJson.ReadString(item, "dname", "pkg", "name", "id");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        list.Add(name);
                    }
                }

                break;
            case JsonValueKind.String:
                foreach (var part in (dep.GetString() ?? string.Empty).Split([',', ';', ':'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!string.IsNullOrWhiteSpace(part))
                    {
                        list.Add(part);
                    }
                }

                break;
        }

        return list;
    }

    private static bool IsSystemInstallType(string? installType) =>
        !string.IsNullOrWhiteSpace(installType) &&
        installType.Trim().ToLowerInvariant() is "system" or "system_hidden";

    private static bool IsTerminalPackageStatus(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        status.Trim().ToLowerInvariant() is "running" or "stopped" or "active" or "inactive";

    private static bool HasNonEmptyProperty(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) &&
        prop.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
        !(prop.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(prop.GetString()));

    /// <summary>
    /// 清洗 DSM 套件描述、更新日志与许可中的 HTML/脚本/样式标签，仅保留安全纯文本。
    /// </summary>
    internal static string SanitizePackageText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var text = ScriptStyleBlockRegex().Replace(raw, string.Empty);
        text = BlockBreakTagRegex().Replace(text, "\n");
        text = ListItemOpenTagRegex().Replace(text, "• ");
        text = AnyHtmlTagRegex().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        text = ExcessiveNewlinesRegex().Replace(text, "\n\n");
        return text.Trim();
    }

    [GeneratedRegex(@"<\s*(script|style)\b[^>]*>[\s\S]*?<\s*/\s*\1\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptStyleBlockRegex();

    [GeneratedRegex(@"<\s*(br\s*/?|/\s*(p|div|li|h[1-6]|tr))\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreakTagRegex();

    [GeneratedRegex(@"<\s*li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItemOpenTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyHtmlTagRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessiveNewlinesRegex();
}
