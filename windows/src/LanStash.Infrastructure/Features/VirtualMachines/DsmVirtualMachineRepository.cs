using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.VirtualMachines;

/// <summary>
/// Virtual Machine Manager 仓储实现，严格遵循 docs/api/reference/virtual-machines.md：
/// - 优先公开 SYNO.Virtualization.API.*（v1），公开与内部解码独立不混用；
/// - Guest.get_setting 严格固定 v1（v2 返回 103），读取内存单位为 KiB、写入单位为 MiB；
/// - 兼容 GuestProtect.Plan.list 返回 protect_ids=[] 空清单；
/// - 提供主机/存储/强制关机/编辑/创建/网络管理/映像导入删除及隔离控制台会话。
/// </summary>
public sealed class DsmVirtualMachineRepository(Func<NasProfile, DsmApiClient> clientFactory) : IVirtualMachineRepository
{
    /// <summary>异步建机任务轮询间隔（测试可覆盖为 <see cref="TimeSpan.Zero"/>）。</summary>
    internal TimeSpan CreateTaskPollInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    private static readonly int[] AllowedCpuWeights = [8, 64, 256, 512, 1024];

    private static int NormalizeCpuWeight(int weight)
    {
        var best = AllowedCpuWeights[0];
        var bestDiff = Math.Abs(weight - best);
        for (var i = 1; i < AllowedCpuWeights.Length; i++)
        {
            var diff = Math.Abs(weight - AllowedCpuWeights[i]);
            if (diff < bestDiff)
            {
                best = AllowedCpuWeights[i];
                bestDiff = diff;
            }
        }

        return best;
    }
    public async Task<VmClusterOverview?> GetClusterOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Virtualization.Cluster", out var rawCap))
        {
            return null;
        }

        var version = rawCap.SupportsVersion(2)
            ? 2
            : rawCap.SelectVersion(1, 2).SelectedVersion!.Value;
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, rawCap.Path, rawCap.Name, "get", version, rawCap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var overview = ParseClusterOverview(data);

        // 若 Cluster.get v2 未返回明确授权文案，只读探测 Pro / vDSM 许可清单（失败静默降级）。
        if (string.IsNullOrWhiteSpace(overview.LicenseSummary))
        {
            int? proCount = null;
            int? vdsmCount = null;
            var probedAny = false;

            if (capabilities.TryFind("SYNO.Virtualization.License.Pro", out var proCap))
            {
                try
                {
                    var proData = await client.SendJsonAsync(
                        profile, proCap.Path, proCap.Name, "list", 1, proCap.RequestFormat,
                        session: session, cancellationToken: ct).ConfigureAwait(false);
                    proCount = CountLicenseEntries(proData);
                    probedAny = true;
                }
                catch
                {
                    // 只读许可探测失败时降级保留集群摘要，不阻断主页面加载。
                }
            }

            if (capabilities.TryFind("SYNO.Virtualization.License.VDSM", out var vdsmCap))
            {
                try
                {
                    var vdsmData = await client.SendJsonAsync(
                        profile, vdsmCap.Path, vdsmCap.Name, "list", 1, vdsmCap.RequestFormat,
                        session: session, cancellationToken: ct).ConfigureAwait(false);
                    vdsmCount = CountLicenseEntries(vdsmData);
                    probedAny = true;
                }
                catch
                {
                    // 只读许可探测失败时降级保留集群摘要，不阻断主页面加载。
                }
            }

            if (probedAny)
            {
                var hasPaid = (proCount ?? 0) > 0 || (vdsmCount ?? 0) > 0;
                overview = overview with
                {
                    ActiveProLicenses = proCount,
                    ActiveVdsmLicenses = vdsmCount,
                    LicenseProbedStandard = !hasPaid,
                };
            }
        }

        return overview;
    }

    private static int CountLicenseEntries(JsonElement data)
    {
        if (DsmServiceJson.TryGetArray(data, out var arr, "licenses", "items", "list"))
        {
            return arr.GetArrayLength();
        }

        return 0;
    }

    public async Task<IReadOnlyList<VirtualMachineItem>> ListGuestsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Virtualization.API.Guest", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["additional"] = "true" },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParsePublicGuests(data);
    }

    public async Task<IReadOnlyList<VmHostItem>> ListHostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.Virtualization.API.Host", out var pubCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "list", 1, pubCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            var publicHosts = ParsePublicHosts(data);

            // 公开与内部解码严格独立：仅在内部 Host.list v2 可用时只读补充 free_cpu_ghz。
            if (publicHosts.Count > 0 && capabilities.TryFind("SYNO.Virtualization.Host", out var optInternalCap))
            {
                try
                {
                    var selected = optInternalCap.SelectVersion(1, 2).SelectedVersion!.Value;
                    var internalData = await client.SendJsonAsync(
                        profile, optInternalCap.Path, optInternalCap.Name, "list", selected, optInternalCap.RequestFormat,
                        session: session, cancellationToken: ct).ConfigureAwait(false);
                    var internalMap = ParseInternalHosts(internalData)
                        .ToDictionary(static h => h.HostId, StringComparer.OrdinalIgnoreCase);

                    return publicHosts
                        .Select(h => internalMap.TryGetValue(h.HostId, out var ext)
                            ? h with { FreeCpuGhz = ext.FreeCpuGhz ?? h.FreeCpuGhz, TotalCpuGhz = ext.TotalCpuGhz ?? h.TotalCpuGhz }
                            : h)
                        .ToArray();
                }
                catch
                {
                    // 内部主机扩展字段读取失败时降级保留公开主机列表。
                }
            }

            return publicHosts;
        }

        var internalCap = capabilities.Require("SYNO.Virtualization.Host", 1, 2);
        using var internalClient = clientFactory(profile);
        var internalOnlyData = await internalClient.SendJsonAsync(
            profile, internalCap.Path, internalCap.Name, "list", internalCap.SelectedVersion!.Value, internalCap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);
        return ParseInternalHosts(internalOnlyData);
    }

    public async Task<IReadOnlyList<VmStorageItem>> ListStoragesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.Virtualization.API.Storage", out var pubCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "list", 1, pubCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            return ParseStorages(data, isInternalRepo: false);
        }

        var internalCap = capabilities.Require("SYNO.Virtualization.Repo", 1, 2);
        using var internalClient = clientFactory(profile);
        var internalData = await internalClient.SendJsonAsync(
            profile, internalCap.Path, internalCap.Name, "list", internalCap.SelectedVersion!.Value, internalCap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);
        return ParseStorages(internalData, isInternalRepo: true);
    }

    public async Task<MutationResult> PerformPowerActionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, string action, CancellationToken ct = default)
    {
        using var client = clientFactory(profile);
        // 公开 SYNO.Virtualization.API.Guest.Action 不包含 reboot 方法（返回 103），
        // 重启或无公开 Action 能力时统一走内部 SYNO.Virtualization.Guest.Action v1 method=pwr_ctl。
        if (!string.Equals(action, "reboot", StringComparison.OrdinalIgnoreCase) &&
            capabilities.TryFind("SYNO.Virtualization.API.Guest.Action", out var pubCap))
        {
            await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, action, 1, pubCap.RequestFormat,
                new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(pubCap.RequestFormat, guestId) },
                session, cancellationToken: ct).ConfigureAwait(false);
        }
        else
        {
            var internalCap = capabilities.Require("SYNO.Virtualization.Guest.Action", 1, 1);
            await client.SendJsonAsync(
                profile, internalCap.Path, internalCap.Name, "pwr_ctl", 1, internalCap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["guest_id"] = DsmServiceJson.EncodeString(internalCap.RequestFormat, guestId),
                    ["action"] = DsmServiceJson.EncodeString(internalCap.RequestFormat, action),
                },
                session, cancellationToken: ct).ConfigureAwait(false);
        }

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, $"vm.{action}", true, true, new MutationResultCounts(1, 0, 0));
    }

    public Task<MutationResult> ForcePowerOffAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default) =>
        PerformPowerActionAsync(profile, capabilities, session, guestId, "poweroff", ct);

    public async Task<MutationResult> DeleteGuestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.Virtualization.API.Guest", out var pubCap))
        {
            using var pubClient = clientFactory(profile);
            await pubClient.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "delete", 1, pubCap.RequestFormat,
                new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(pubCap.RequestFormat, guestId) },
                session, cancellationToken: ct).ConfigureAwait(false);
            return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.delete", true, true, new MutationResultCounts(1, 0, 0));
        }

        var cap = capabilities.Require("SYNO.Virtualization.Guest", 1, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, guestId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<VirtualMachineSettings> GetGuestSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default)
    {
        // 严格固定 v1（v2 实测返回 103）；内部接口 vram_size 读取单位为 KiB。
        var cap = capabilities.Require("SYNO.Virtualization.Guest", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get_setting", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, guestId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseGuestSettings(data, guestId);
    }

    public async Task<MutationResult> UpdateGuestSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VirtualMachineEditRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.GuestId) ||
            string.IsNullOrWhiteSpace(request.Name) ||
            request.VcpuNum < 1 ||
            request.VramSizeMiB < 128)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.update_settings", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // 严格按契约：SYNO.Virtualization.Guest.set v1 写入 vram_size 单位为 MiB（与 get_setting KiB 不同）；
        // 先读取当前配置，仅提交变更的 CPU/内存/权重字段（避免运行态编辑名称描述时被后端拒绝），并附带 synovmm_ui_id。
        VirtualMachineSettings? before = null;
        try
        {
            before = await GetGuestSettingsAsync(profile, capabilities, session, request.GuestId, ct).ConfigureAwait(false);
        }
        catch
        {
            // 预读失败时退回提交基础变更字段。
        }

        var cap = capabilities.Require("SYNO.Virtualization.Guest", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["guest_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.GuestId),
            ["synovmm_ui_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, Guid.NewGuid().ToString("D")),
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
            ["desc"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Description ?? string.Empty),
            ["autorun"] = request.Autorun.ToString(CultureInfo.InvariantCulture),
        };
        if (before is null || request.VcpuNum != before.VcpuNum)
        {
            parameters["vcpu_num"] = request.VcpuNum.ToString(CultureInfo.InvariantCulture);
        }

        if (before is null || request.CpuWeight != before.CpuWeight)
        {
            parameters["cpu_weight"] = NormalizeCpuWeight(request.CpuWeight).ToString(CultureInfo.InvariantCulture);
        }

        if (before is null || request.VramSizeMiB != before.VramSizeMiB)
        {
            parameters["vram_size"] = request.VramSizeMiB.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            parameters,
            session, cancellationToken: ct).ConfigureAwait(false);

        // 写后回读并按 KiB -> MiB 换算核对。
        try
        {
            var after = await GetGuestSettingsAsync(profile, capabilities, session, request.GuestId, ct).ConfigureAwait(false);
            if (string.Equals(after.Name, request.Name.Trim(), StringComparison.Ordinal) &&
                after.VcpuNum == request.VcpuNum &&
                after.VramSizeMiB == request.VramSizeMiB)
            {
                return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.update_settings", true, true, new MutationResultCounts(1, 0, 0));
            }
        }
        catch
        {
            // 回读失败保守返回未验证，禁止重发。
        }

        return new MutationResult(MutationResultStatus.SubmittedButUnverified, "vm.update_settings", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<(string? GuestId, MutationResult Result)> CreateGuestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VirtualMachineCreateRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name) ||
            string.IsNullOrWhiteSpace(request.StorageId) ||
            string.IsNullOrWhiteSpace(request.NetworkId) ||
            request.VcpuNum < 1 ||
            request.VramSizeMiB < 128 ||
            request.DiskSizeMiB < 1024)
        {
            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        var cap = capabilities.Require("SYNO.Virtualization.API.Guest", 1, 1);
        var vdisks = JsonSerializer.Serialize(new[]
        {
            new { create_type = 0, vdisk_size = request.DiskSizeMiB },
        });
        var vnics = JsonSerializer.Serialize(new[]
        {
            new { network_id = request.NetworkId },
        });

        var parameters = new Dictionary<string, string>
        {
            ["guest_name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
            ["description"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Description ?? string.Empty),
            ["storage_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.StorageId),
            ["vcpu_num"] = request.VcpuNum.ToString(CultureInfo.InvariantCulture),
            ["vram_size"] = request.VramSizeMiB.ToString(CultureInfo.InvariantCulture),
            ["autorun"] = request.Autorun.ToString(CultureInfo.InvariantCulture),
            ["vdisks"] = vdisks,
            ["vnics"] = vnics,
            ["auto_clean_task"] = "false",
        };
        if (!string.IsNullOrWhiteSpace(request.IsoImageId))
        {
            parameters["iso_images"] = JsonSerializer.Serialize(new[] { request.IsoImageId });
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        var guestId = DsmServiceJson.ReadString(data, "guest_id");
        var taskId = DsmServiceJson.ReadString(data, "task_id");

        if (string.IsNullOrEmpty(guestId) && !string.IsNullOrEmpty(taskId) &&
            capabilities.TryFind("SYNO.Virtualization.API.Task.Info", out var taskCap))
        {
            try
            {
                for (var attempt = 0; attempt < 30; attempt++)
                {
                    var taskInfo = await client.SendJsonAsync(
                        profile, taskCap.Path, taskCap.Name, "get", 1, taskCap.RequestFormat,
                        new Dictionary<string, string> { ["task_id"] = DsmServiceJson.EncodeString(taskCap.RequestFormat, taskId) },
                        session, cancellationToken: ct).ConfigureAwait(false);

                    var finished = DsmServiceJson.ReadBool(taskInfo, "finish", "finished");
                    if (taskInfo.TryGetProperty("task_info", out var infoObj) && infoObj.ValueKind == JsonValueKind.Object)
                    {
                        guestId = DsmServiceJson.ReadString(infoObj, "guest_id");
                        var taskError = DsmServiceJson.ReadNullableInt(infoObj, "error");
                        if (finished && taskError is > 0)
                        {
                            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.create", true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unknown));
                        }
                    }
                    else
                    {
                        guestId = DsmServiceJson.ReadString(taskInfo, "guest_id");
                    }

                    if (!string.IsNullOrEmpty(guestId) || finished)
                    {
                        break;
                    }

                    if (CreateTaskPollInterval > TimeSpan.Zero)
                    {
                        await Task.Delay(CreateTaskPollInterval, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 任务仍在进行或读取暂不可用时返回未确认，绝不凭名称认领。
            }
        }

        if (!string.IsNullOrEmpty(guestId))
        {
            return (guestId, new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.create", true, true, new MutationResultCounts(1, 0, 0)));
        }

        return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "vm.create", true, true, new MutationResultCounts(0, 0, 1)));
    }

    public async Task<IReadOnlyList<VmNetworkItem>> ListNetworksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.Virtualization.API.Network", out var pubCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "list", 1, pubCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);

            var list = new List<VmNetworkItem>();
            if (DsmServiceJson.TryGetArray(data, out var arr, "networks"))
            {
                foreach (var n in arr.EnumerateArray())
                {
                    list.Add(new VmNetworkItem(
                        DsmServiceJson.ReadString(n, "network_id", "id") ?? string.Empty,
                        DsmServiceJson.ReadString(n, "network_name", "name") ?? string.Empty)
                    {
                        Type = DsmServiceJson.ReadString(n, "type") ?? string.Empty,
                        VlanId = DsmServiceJson.ReadNullableInt(n, "vlan_id"),
                        HostId = DsmServiceJson.ReadString(n, "host_id"),
                        GuestCount = ReadNetworkGuestCount(n),
                    });
                }
            }

            return list;
        }

        var internalCap = capabilities.Require("SYNO.Virtualization.Network", 1, 2);
        using var internalClient = clientFactory(profile);
        var internalData = await internalClient.SendJsonAsync(
            profile, internalCap.Path, internalCap.Name, "list", internalCap.SelectedVersion!.Value, internalCap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var internalList = new List<VmNetworkItem>();
        if (DsmServiceJson.TryGetArray(internalData, out var intArr, "networks"))
        {
            foreach (var n in intArr.EnumerateArray())
            {
                internalList.Add(new VmNetworkItem(
                    DsmServiceJson.ReadString(n, "network_id", "id") ?? string.Empty,
                    DsmServiceJson.ReadString(n, "name", "network_name") ?? string.Empty)
                {
                    Type = DsmServiceJson.ReadString(n, "type") ?? string.Empty,
                    VlanId = DsmServiceJson.ReadNullableInt(n, "vlan_id"),
                    HostId = DsmServiceJson.ReadString(n, "host_id"),
                    GuestCount = ReadNetworkGuestCount(n),
                });
            }
        }

        return internalList;
    }

    private static int ReadNetworkGuestCount(JsonElement networkObj)
    {
        var explicitCount = DsmServiceJson.ReadInt(networkObj, "num_guests", "guest_count");
        if (explicitCount > 0)
        {
            return explicitCount;
        }

        if (DsmServiceJson.TryGetArray(networkObj, out var guestsArr, "guests", "vms"))
        {
            return guestsArr.GetArrayLength();
        }

        if (networkObj.TryGetProperty("vswitch", out var vswitch) &&
            vswitch.ValueKind == JsonValueKind.Object &&
            DsmServiceJson.TryGetArray(vswitch, out var vsGuests, "guests", "vms"))
        {
            return vsGuests.GetArrayLength();
        }

        return 0;
    }

    public async Task<MutationResult> CreateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmNetworkUpsertRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.network_create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Virtualization.Network", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
            ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, string.IsNullOrWhiteSpace(request.Type) ? "external" : request.Type.Trim()),
        };
        if (request.VlanId is { } vlan)
        {
            parameters["vlan_id"] = vlan.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(request.HostId))
        {
            parameters["host_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.HostId);
        }

        if (request.InterfacesAdd is { Count: > 0 })
        {
            parameters["interfaces"] = JsonSerializer.Serialize(request.InterfacesAdd);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.network_create", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> UpdateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmNetworkUpsertRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.NetworkId) || string.IsNullOrWhiteSpace(request.Name))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.network_update", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Virtualization.Network", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["network_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.NetworkId),
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
        };

        if (string.Equals(request.Type, "external", StringComparison.OrdinalIgnoreCase))
        {
            parameters["interfaces_add"] = JsonSerializer.Serialize(request.InterfacesAdd ?? []);
            parameters["interfaces_remove"] = JsonSerializer.Serialize(request.InterfacesRemove ?? []);
        }
        else if (!string.IsNullOrWhiteSpace(request.HostId))
        {
            parameters["host_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.HostId);
        }

        if (request.VlanId is > 0)
        {
            parameters["vlan_id"] = request.VlanId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.network_update", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string networkId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(networkId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.network_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Virtualization.Network", 1, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["network_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, networkId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.network_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<VmImageItem>> ListImagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Virtualization.API.Guest.Image", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParsePublicImages(data);
    }

    internal static IReadOnlyList<VmImageItem> ParsePublicImages(JsonElement data)
    {
        var list = new List<VmImageItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "images"))
        {
            foreach (var i in arr.EnumerateArray())
            {
                var storages = new List<string>();
                if (DsmServiceJson.TryGetArray(i, out var stArr, "storages", "repos"))
                {
                    foreach (var st in stArr.EnumerateArray())
                    {
                        var label = st.ValueKind == JsonValueKind.String
                            ? st.GetString()
                            : DsmServiceJson.ReadString(st, "storage_name", "repo_name", "name", "storage_id", "repo_id");
                        if (!string.IsNullOrWhiteSpace(label) && !storages.Contains(label, StringComparer.Ordinal))
                        {
                            storages.Add(label);
                        }
                    }
                }

                list.Add(new VmImageItem(
                    DsmServiceJson.ReadString(i, "image_id", "id") ?? string.Empty,
                    DsmServiceJson.ReadString(i, "image_name", "name") ?? string.Empty,
                    DsmServiceJson.ReadString(i, "type") ?? string.Empty)
                {
                    StorageLocations = storages,
                    SizeBytes = DsmServiceJson.ReadNullableLong(i, "size", "file_size"),
                });
            }
        }

        return list;
    }

    public async Task<(string? TaskId, MutationResult Result)> ImportImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VmImageImportRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.ImageName) ||
            string.IsNullOrWhiteSpace(request.SourceFilePath) ||
            request.StorageIds.Count == 0)
        {
            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.image_import", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        var cap = capabilities.Require("SYNO.Virtualization.API.Guest.Image", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["image_name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.ImageName.Trim()),
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, string.IsNullOrWhiteSpace(request.ImageType) ? "iso" : request.ImageType.Trim()),
                ["ds_file_path"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.SourceFilePath.Trim()),
                ["storage_ids"] = JsonSerializer.Serialize(request.StorageIds),
                ["auto_clean_task"] = "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var taskId = DsmServiceJson.ReadString(data, "task_id");
        return !string.IsNullOrEmpty(taskId)
            ? (taskId, new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.image_import", true, true, new MutationResultCounts(1, 0, 0)))
            : (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "vm.image_import", true, true, new MutationResultCounts(0, 0, 1)));
    }

    public async Task<MutationResult> DeleteImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string imageId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imageId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "vm.image_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Virtualization.API.Guest.Image", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["image_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, imageId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "vm.image_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<string>> ListProtectionPlanIdsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Virtualization.GuestProtect.Plan", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseProtectionIds(data);
    }

    public async Task<IReadOnlyList<VmEventLogItem>> ListEventLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Virtualization.Log", 1, 1);
        using var client = clientFactory(profile);
        // 遵循 virtual-machines.md：SYNO.Virtualization.Log.list 不传 action="load"。
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "100",
                ["sort_by"] = DsmServiceJson.EncodeString(cap.RequestFormat, "time"),
                ["sort_dir"] = DsmServiceJson.EncodeString(cap.RequestFormat, "DESC"),
                ["loglevel"] = DsmServiceJson.EncodeString(cap.RequestFormat, string.Empty),
                ["filter_content"] = DsmServiceJson.EncodeString(cap.RequestFormat, string.Empty),
                ["datefrom"] = "0",
                ["dateto"] = "0",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<VmEventLogItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "logs"))
        {
            foreach (var l in arr.EnumerateArray())
            {
                list.Add(new VmEventLogItem(
                    DsmServiceJson.ReadString(l, "time") ?? string.Empty,
                    DsmServiceJson.ReadString(l, "level") ?? string.Empty,
                    DsmServiceJson.ReadString(l, "user") ?? string.Empty,
                    DsmServiceJson.ReadString(l, "event") ?? string.Empty));
            }
        }

        return list;
    }

    public async Task<VmmConsoleSession> GetConsoleSessionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string guestId, CancellationToken ct = default)
    {
        var guestCap = capabilities.Require("SYNO.Virtualization.Guest", 2, 2);
        using var client = clientFactory(profile);

        // 先通过公开 SYNO.Virtualization.API.Guest（get 优先，必要时回退 list）核对虚拟机处于 running 状态。
        if (capabilities.TryFind("SYNO.Virtualization.API.Guest", out var pubGuestCap))
        {
            string? publicStatus = null;
            try
            {
                var pubDetail = await client.SendJsonAsync(
                    profile, pubGuestCap.Path, pubGuestCap.Name, "get", 1, pubGuestCap.RequestFormat,
                    new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(pubGuestCap.RequestFormat, guestId) },
                    session, cancellationToken: ct).ConfigureAwait(false);
                publicStatus = DsmServiceJson.ReadString(pubDetail, "status");
            }
            catch (AppErrorException ex) when (ex.Category is not (AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied))
            {
                try
                {
                    var pubListData = await client.SendJsonAsync(
                        profile, pubGuestCap.Path, pubGuestCap.Name, "list", 1, pubGuestCap.RequestFormat,
                        new Dictionary<string, string> { ["additional"] = "true" },
                        session, cancellationToken: ct).ConfigureAwait(false);
                    var matched = ParsePublicGuests(pubListData)
                        .FirstOrDefault(g => string.Equals(g.GuestId, guestId, StringComparison.OrdinalIgnoreCase));
                    publicStatus = matched?.Status;
                }
                catch (AppErrorException listEx) when (listEx.Category is not (AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied))
                {
                    // 公开前置查询暂不可用时，交由下方内部 Guest.get v2 的 is_online 校验把关。
                }
            }

            if (!string.IsNullOrWhiteSpace(publicStatus) &&
                !string.Equals(publicStatus, "running", StringComparison.OrdinalIgnoreCase))
            {
                throw new AppErrorException(AppErrorCategory.Conflict, false, "ErrorVmConsoleRequiresRunning");
            }
        }

        // 真实 DSM 7.2.1 的 SYNO.Virtualization.Guest.get v2 仅返回 { guest_id, name, is_online, kb_layout }，
        // 不包含 "status" 字段；严禁将缺失的 status 判为未运行，仅在显式存在非空 status 时才额外校验。
        var detail = await client.SendJsonAsync(
            profile, guestCap.Path, guestCap.Name, "get", 2, guestCap.RequestFormat,
            new Dictionary<string, string> { ["guest_id"] = DsmServiceJson.EncodeString(guestCap.RequestFormat, guestId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        var returnedGuestId = DsmServiceJson.ReadString(detail, "guest_id");
        if (!string.IsNullOrWhiteSpace(returnedGuestId) &&
            !string.Equals(returnedGuestId, guestId, StringComparison.OrdinalIgnoreCase))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        var status = DsmServiceJson.ReadString(detail, "status");
        var isOnline = DsmServiceJson.ReadNullableBool(detail, "is_online") == true;
        var statusRejected = !string.IsNullOrWhiteSpace(status) &&
                             !string.Equals(status, "running", StringComparison.OrdinalIgnoreCase);
        if (!isOnline || statusRejected)
        {
            throw new AppErrorException(AppErrorCategory.Conflict, false, "ErrorVmConsoleRequiresRunning");
        }

        var guestName = DsmServiceJson.ReadString(detail, "name", "guest_name") ?? guestId;
        var kbLayout = DsmServiceJson.ReadString(detail, "kb_layout") ?? "Default";
        if (string.Equals(kbLayout, "Default", StringComparison.OrdinalIgnoreCase) &&
            capabilities.TryFind("SYNO.Virtualization.Setting.General", out var generalCap))
        {
            var general = await client.SendJsonAsync(
                profile, generalCap.Path, generalCap.Name, "get", 1, generalCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            var globalKb = DsmServiceJson.ReadString(general, "kb_layout");
            if (!string.IsNullOrWhiteSpace(globalKb) && !string.Equals(globalKb, "Default", StringComparison.OrdinalIgnoreCase))
            {
                kbLayout = globalKb;
            }
        }

        var origin = profile.BuildBaseUri();
        var windowId = Guid.NewGuid();
        var navigationUri = VmmConsoleSecurityRules.CreateNavigationUri(origin, guestId, guestName, kbLayout, windowId);
        var socketUri = VmmConsoleSecurityRules.CreateSocketUri(origin, guestId, windowId);

        return new VmmConsoleSession(
            ProfileId: profile.Id,
            GuestId: guestId,
            GuestName: guestName,
            KeyboardLayout: kbLayout,
            WindowId: windowId,
            NavigationUri: navigationUri,
            SocketUri: socketUri,
            ManagedCspHeader: VmmConsoleSecurityRules.ManagedContentSecurityPolicy,
            DirectCspHeader: VmmConsoleSecurityRules.BuildDirectContentSecurityPolicy(origin));
    }

    internal static IReadOnlyList<VirtualMachineItem> ParsePublicGuests(JsonElement data)
    {
        var list = new List<VirtualMachineItem>();
        if (!DsmServiceJson.TryGetArray(data, out var arr, "guests"))
        {
            return list;
        }

        foreach (var g in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(g, "guest_id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var ips = new List<string>();
            if (DsmServiceJson.TryGetArray(g, out var ipArr, "ip", "ips"))
            {
                foreach (var ipEl in ipArr.EnumerateArray())
                {
                    var ip = ipEl.ValueKind == JsonValueKind.String
                        ? ipEl.GetString()
                        : DsmServiceJson.ReadString(ipEl, "ip", "address");
                    if (!string.IsNullOrWhiteSpace(ip) && !ips.Contains(ip.Trim(), StringComparer.Ordinal))
                    {
                        ips.Add(ip.Trim());
                    }
                }
            }

            var vdisks = ParsePublicVirtualDisks(g);
            var vnics = ParseVirtualNics(g);

            list.Add(new VirtualMachineItem(
                GuestId: id,
                Name: DsmServiceJson.ReadString(g, "guest_name", "name") ?? id,
                Status: DsmServiceJson.ReadString(g, "status") ?? "unknown",
                VcpuCount: (int)DsmServiceJson.ReadLong(g, "vcpu_num"),
                VramSizeMb: DsmServiceJson.ReadLong(g, "vram_size"),
                StorageName: DsmServiceJson.ReadString(g, "storage_name") ?? string.Empty,
                Description: DsmServiceJson.ReadString(g, "description", "desc") ?? string.Empty)
            {
                IpAddresses = ips,
                Autorun = DsmServiceJson.ReadInt(g, "autorun"),
                StorageId = DsmServiceJson.ReadString(g, "storage_id") ?? string.Empty,
                VirtualDisks = vdisks,
                VirtualNics = vnics,
            });
        }

        return list;
    }

    internal static VmClusterOverview ParseClusterOverview(JsonElement data)
    {
        var status = DsmServiceJson.ReadString(data, "cluster_status", "status") ?? "unknown";

        int runningGuests = 0, totalGuests = 0;
        if (data.TryGetProperty("guest_summ", out var gs) && gs.ValueKind == JsonValueKind.Object)
        {
            runningGuests = DsmServiceJson.ReadInt(gs, "running", "running_num", "online", "poweron");
            var healthy = DsmServiceJson.ReadInt(gs, "healthy", "healthy_num");
            var warning = DsmServiceJson.ReadInt(gs, "warning", "warning_num");
            var error = DsmServiceJson.ReadInt(gs, "error", "error_num");
            var shutdown = DsmServiceJson.ReadInt(gs, "shutdown", "stopped", "poweroff");
            totalGuests = DsmServiceJson.ReadNullableInt(gs, "total", "total_num")
                ?? (healthy + warning + error > 0 ? healthy + warning + error : runningGuests + shutdown);
        }

        int onlineHosts = 0, totalHosts = 0, totalCpu = 0, freeCpu = 0;
        long totalRamMb = 0, freeRamMb = 0;
        if (data.TryGetProperty("host_summ", out var hs) && hs.ValueKind == JsonValueKind.Object)
        {
            onlineHosts = DsmServiceJson.ReadInt(hs, "healthy", "online", "running", "healthy_num");
            var warningHosts = DsmServiceJson.ReadInt(hs, "warning", "warning_num");
            var errorHosts = DsmServiceJson.ReadInt(hs, "error", "error_num", "offline");
            totalHosts = DsmServiceJson.ReadNullableInt(hs, "total", "total_num")
                ?? (onlineHosts + warningHosts + errorHosts);
            totalCpu = DsmServiceJson.ReadInt(hs, "total_cpu_core", "cpu_core", "total_cpu");
            freeCpu = DsmServiceJson.ReadInt(hs, "free_cpu_core", "free_cpu");
            totalRamMb = DsmServiceJson.ReadLong(hs, "total_ram_size", "ram_size", "total_ram");
            freeRamMb = DsmServiceJson.ReadLong(hs, "free_ram_size", "free_ram");
        }

        long totalStorage = 0, usedStorage = 0;
        if (data.TryGetProperty("repo_summ", out var rs) && rs.ValueKind == JsonValueKind.Object)
        {
            totalStorage = Math.Max(0, DsmServiceJson.ReadLong(rs, "total_size", "size", "capacity"));
            usedStorage = Math.Max(0, DsmServiceJson.ReadLong(rs, "used_size", "used"));
        }

        var licenseSummary = string.Empty;
        var licenseProbedStandard = false;
        if (data.TryGetProperty("license_summ", out var ls) && ls.ValueKind == JsonValueKind.Object)
        {
            var licType = DsmServiceJson.ReadString(ls, "license_type", "type", "edition", "status");
            var activeCount = DsmServiceJson.ReadNullableInt(ls, "active", "used", "valid");
            var totalCount = DsmServiceJson.ReadNullableInt(ls, "total", "quota", "max");
            if (!string.IsNullOrWhiteSpace(licType) && activeCount is not null && totalCount is not null)
            {
                licenseSummary = $"{licType} ({activeCount}/{totalCount})";
            }
            else if (!string.IsNullOrWhiteSpace(licType))
            {
                licenseSummary = licType;
            }
            else if (activeCount is not null && totalCount is not null)
            {
                licenseSummary = $"{activeCount}/{totalCount}";
            }
            else
            {
                // 真实 DSM 7.2.1 的 license_summ 为健康状态摘要对象（如 healthy/warning/error 计数），
                // 未配置付费 Pro/vDSM 许可时标识为基础版（由 UI 本地化展示）。
                var healthyLic = DsmServiceJson.ReadNullableInt(ls, "healthy", "healthy_num");
                var warningLic = DsmServiceJson.ReadNullableInt(ls, "warning", "warning_num");
                var errorLic = DsmServiceJson.ReadNullableInt(ls, "error", "error_num");
                if (healthyLic is not null || warningLic is not null || errorLic is not null || ls.EnumerateObject().Any())
                {
                    licenseProbedStandard = true;
                }
            }
        }

        var reasons = new List<string>();
        if (DsmServiceJson.TryGetArray(data, out var reasonsArr, "reasons"))
        {
            foreach (var r in reasonsArr.EnumerateArray())
            {
                var text = r.ValueKind == JsonValueKind.String
                    ? r.GetString()
                    : DsmServiceJson.ReadString(r, "reason", "message", "description", "code");
                if (!string.IsNullOrWhiteSpace(text))
                {
                    reasons.Add(text.Trim());
                }
            }
        }

        return new VmClusterOverview(
            ClusterStatus: status,
            RunningGuests: runningGuests,
            TotalGuests: totalGuests,
            OnlineHosts: onlineHosts,
            TotalHosts: totalHosts,
            TotalCpuCores: totalCpu,
            FreeCpuCores: freeCpu,
            TotalRamMb: totalRamMb,
            FreeRamMb: freeRamMb,
            TotalStorageBytes: totalStorage,
            UsedStorageBytes: usedStorage,
            LicenseSummary: licenseSummary,
            Reasons: reasons)
        {
            LicenseProbedStandard = licenseProbedStandard,
        };
    }

    internal static VirtualMachineSettings ParseGuestSettings(JsonElement data, string fallbackGuestId)
    {
        var vramKiB = Math.Max(0, DsmServiceJson.ReadLong(data, "vram_size"));

        var isoImages = new List<string>();
        if (DsmServiceJson.TryGetArray(data, out var isoArr, "iso_images"))
        {
            foreach (var el in isoArr.EnumerateArray())
            {
                var val = el.ValueKind == JsonValueKind.String
                    ? el.GetString()
                    : DsmServiceJson.ReadString(el, "name", "image_name", "id", "image_id");
                if (!string.IsNullOrWhiteSpace(val) &&
                    !string.Equals(val.Trim(), "unmounted", StringComparison.OrdinalIgnoreCase))
                {
                    isoImages.Add(val.Trim());
                }
            }
        }

        return new VirtualMachineSettings(
            GuestId: DsmServiceJson.ReadString(data, "guest_id") ?? fallbackGuestId,
            Name: DsmServiceJson.ReadString(data, "name", "guest_name") ?? fallbackGuestId,
            Description: DsmServiceJson.ReadString(data, "desc", "description") ?? string.Empty,
            Autorun: DsmServiceJson.ReadInt(data, "autorun"),
            VcpuNum: Math.Max(1, DsmServiceJson.ReadInt(data, "vcpu_num")),
            CpuWeight: DsmServiceJson.ReadInt(data, "cpu_weight"),
            VramSizeKiB: vramKiB,
            VramSizeMiB: vramKiB / 1024,
            KeyboardLayout: DsmServiceJson.ReadString(data, "kb_layout") ?? "Default",
            VideoCard: DsmServiceJson.ReadString(data, "video_card") ?? string.Empty,
            UseOvmf: DsmServiceJson.ReadBool(data, "use_ovmf"),
            BootFrom: DsmServiceJson.ReadString(data, "boot_from"),
            RepoId: DsmServiceJson.ReadString(data, "repo_id"))
        {
            CpuPassthru = DsmServiceJson.ReadBool(data, "cpu_passthru"),
            CpuPinNum = Math.Max(0, DsmServiceJson.ReadInt(data, "cpu_pin_num")),
            HyperVEnlighten = DsmServiceJson.ReadBool(data, "hyperv_enlighten"),
            IsHaEnabled = DsmServiceJson.ReadBool(data, "is_ha_enabled"),
            IsoImages = isoImages,
            UsbVersion = DsmServiceJson.ReadString(data, "usb_version") ?? string.Empty,
            VirtualDisks = ParseInternalSettingsVirtualDisks(data),
            VirtualNics = ParseVirtualNics(data),
        };
    }

    /// <summary>
    /// 公开端点（SYNO.Virtualization.API.Guest.list v1）专用虚拟磁盘解码器：
    /// 严格按公开契约将整型 vdisk_size 视为 MiB 换算为字节，不混用内部字节/GiB 字段，缺失控制器不静默伪造 VirtIO。
    /// </summary>
    internal static IReadOnlyList<VmVirtualDiskItem> ParsePublicVirtualDisks(JsonElement container)
    {
        var result = new List<VmVirtualDiskItem>();
        if (!DsmServiceJson.TryGetArray(container, out var arr, "vdisks"))
        {
            return result;
        }

        foreach (var d in arr.EnumerateArray())
        {
            if (d.ValueKind != JsonValueKind.Object) continue;
            var id = DsmServiceJson.ReadString(d, "vdisk_id", "id") ?? string.Empty;
            var sizeBytes = DsmServiceJson.ReadNullableLong(d, "vdisk_size") is { } sizeMb and >= 0
                ? checked(sizeMb * 1024L * 1024L)
                : -1L;
            var controller = NormalizeDiskController(DsmServiceJson.ReadString(d, "controller"));
            var unmap = DsmServiceJson.ReadBool(d, "unmap");
            result.Add(new VmVirtualDiskItem(id, sizeBytes, controller, unmap));
        }

        return result;
    }

    /// <summary>
    /// 内部端点（SYNO.Virtualization.Guest.get_setting v1）专用虚拟磁盘解码器：
    /// 优先解析内部 size（字节字符串）；若缺省 size 而含内部 vdisk_size 则按内部 GiB 换算，严禁回落为公开 MiB；
    /// 缺失大小保留 -1 哨兵，缺失控制器保留空串，绝不静默伪造 VirtIO。
    /// </summary>
    internal static IReadOnlyList<VmVirtualDiskItem> ParseInternalSettingsVirtualDisks(JsonElement container)
    {
        var result = new List<VmVirtualDiskItem>();
        if (!DsmServiceJson.TryGetArray(container, out var arr, "vdisks"))
        {
            return result;
        }

        foreach (var d in arr.EnumerateArray())
        {
            if (d.ValueKind != JsonValueKind.Object) continue;
            var id = DsmServiceJson.ReadString(d, "vdisk_id", "id") ?? string.Empty;

            long sizeBytes;
            if (DsmServiceJson.ReadNullableLong(d, "size") is { } rawBytes and >= 0)
            {
                sizeBytes = rawBytes;
            }
            else if (DsmServiceJson.ReadNullableLong(d, "vdisk_size") is { } sizeGiB and >= 0)
            {
                sizeBytes = checked(sizeGiB * 1024L * 1024L * 1024L);
            }
            else
            {
                sizeBytes = -1L;
            }

            var controller = NormalizeDiskController(DsmServiceJson.ReadString(d, "vdisk_mode", "controller"));
            var unmap = DsmServiceJson.ReadBool(d, "unmap");
            result.Add(new VmVirtualDiskItem(id, sizeBytes, controller, unmap));
        }

        return result;
    }

    private static IReadOnlyList<VmVirtualNicItem> ParseVirtualNics(JsonElement container)
    {
        var result = new List<VmVirtualNicItem>();
        if (!DsmServiceJson.TryGetArray(container, out var arr, "vnics"))
        {
            return result;
        }

        foreach (var n in arr.EnumerateArray())
        {
            if (n.ValueKind != JsonValueKind.Object) continue;
            result.Add(new VmVirtualNicItem(
                VnicId: DsmServiceJson.ReadString(n, "vnic_id", "id") ?? string.Empty,
                Mac: DsmServiceJson.ReadString(n, "mac") ?? string.Empty,
                Model: NormalizeNicModel(DsmServiceJson.ReadString(n, "model", "vnic_type")),
                NetworkId: DsmServiceJson.ReadString(n, "network_id") ?? string.Empty,
                NetworkName: DsmServiceJson.ReadString(n, "network_name", "name") ?? string.Empty));
        }

        return result;
    }

    private static string NormalizeDiskController(string? raw) => (raw ?? string.Empty).Trim() switch
    {
        "1" => "VirtIO",
        "2" => "IDE",
        "3" => "SATA",
        { Length: > 0 } other => other,
        _ => string.Empty,
    };

    private static string NormalizeNicModel(string? raw) => (raw ?? string.Empty).Trim() switch
    {
        "1" => "VirtIO",
        "2" => "e1000",
        "3" => "RTL8139",
        { Length: > 0 } other => other,
        _ => "VirtIO",
    };

    internal static IReadOnlyList<VmHostItem> ParseHosts(JsonElement data) => ParsePublicHosts(data);

    internal static IReadOnlyList<VmHostItem> ParsePublicHosts(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "hosts"))
        {
            return [];
        }

        var list = new List<VmHostItem>();
        foreach (var h in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(h, "host_id", "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            list.Add(new VmHostItem(
                HostId: id,
                Name: DsmServiceJson.ReadString(h, "host_name", "name") ?? id,
                Status: DsmServiceJson.ReadString(h, "status") ?? string.Empty,
                TotalCpuCores: DsmServiceJson.ReadInt(h, "total_cpu_core", "cpu_core"),
                FreeCpuCores: DsmServiceJson.ReadInt(h, "free_cpu_core"),
                TotalRamMb: DsmServiceJson.ReadLong(h, "total_ram_size", "ram_size"),
                FreeRamMb: DsmServiceJson.ReadLong(h, "free_ram_size"))
            {
                FreeCpuGhz = DsmServiceJson.ReadNullableDouble(h, "free_cpu_ghz"),
                TotalCpuGhz = DsmServiceJson.ReadNullableDouble(h, "total_cpu_ghz"),
            });
        }

        return list;
    }

    internal static IReadOnlyList<VmHostItem> ParseInternalHosts(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "hosts"))
        {
            return [];
        }

        var list = new List<VmHostItem>();
        foreach (var h in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(h, "host_id", "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            list.Add(new VmHostItem(
                HostId: id,
                Name: DsmServiceJson.ReadString(h, "host_name", "name") ?? id,
                Status: DsmServiceJson.ReadString(h, "status") ?? string.Empty,
                TotalCpuCores: DsmServiceJson.ReadInt(h, "total_cpu_core", "cpu_core"),
                FreeCpuCores: DsmServiceJson.ReadInt(h, "free_cpu_core"),
                TotalRamMb: DsmServiceJson.ReadLong(h, "total_ram_size", "ram_size"),
                FreeRamMb: DsmServiceJson.ReadLong(h, "free_ram_size"))
            {
                FreeCpuGhz = DsmServiceJson.ReadNullableDouble(h, "free_cpu_ghz"),
                TotalCpuGhz = DsmServiceJson.ReadNullableDouble(h, "total_cpu_ghz"),
            });
        }

        return list;
    }

    internal static IReadOnlyList<VmStorageItem> ParseStorages(JsonElement data, bool isInternalRepo)
    {
        var key = isInternalRepo ? "repos" : "storages";
        if (!DsmServiceJson.TryGetArray(data, out var arr, key, "storages", "repos"))
        {
            return [];
        }

        var list = new List<VmStorageItem>();
        foreach (var s in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(s, "storage_id", "repo_id", "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var rawSize = Math.Max(0, DsmServiceJson.ReadLong(s, "size"));
            var rawUsed = Math.Max(0, DsmServiceJson.ReadLong(s, "used"));
            var rawAllocated = Math.Max(0, DsmServiceJson.ReadLong(s, "allocated_size"));

            // 严格区分公开与内部容量单位：
            // 公开 SYNO.Virtualization.API.Storage v1 的 size / used 为整型 MiB（须乘 1024^2 转为字节）；
            // 内部 SYNO.Virtualization.Repo v2 保留原始字节/数字字符串，严禁与公开 MiB 混用。
            var sizeBytes = isInternalRepo ? rawSize : checked(rawSize * 1024L * 1024L);
            var usedBytes = isInternalRepo ? rawUsed : checked(rawUsed * 1024L * 1024L);
            var allocatedBytes = isInternalRepo ? rawAllocated : checked(rawAllocated * 1024L * 1024L);

            list.Add(new VmStorageItem(
                StorageId: id,
                Name: DsmServiceJson.ReadString(s, "storage_name", "name") ?? id,
                HostId: DsmServiceJson.ReadString(s, "host_id") ?? string.Empty,
                HostName: DsmServiceJson.ReadString(s, "host_name") ?? string.Empty,
                SizeBytes: sizeBytes,
                UsedBytes: usedBytes,
                AllocatedBytes: allocatedBytes,
                Status: DsmServiceJson.ReadString(s, "status") ?? string.Empty,
                VolumePath: DsmServiceJson.ReadString(s, "volume_path", "vol_path") ?? string.Empty));
        }

        return list;
    }

    internal static IReadOnlyList<string> ParseProtectionIds(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("protect_ids", out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var ids = new List<string>();
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } id)
            {
                ids.Add(id);
            }
            else if (el.ValueKind == JsonValueKind.Number)
            {
                ids.Add(el.GetRawText());
            }
        }

        return ids;
    }
}
