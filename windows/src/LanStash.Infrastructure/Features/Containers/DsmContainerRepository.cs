using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Containers;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Containers;

/// <summary>
/// Container Manager 仓储实现，严格遵循 docs/api/reference/containers.md：
/// - Registry 固定 v1（v2 返回 103）；
/// - Network 列表使用单数键 network；
/// - Project.list 兼容无项目时的 data: null 或空对象 {}；
/// - 映像拉取 DSM 1202 视为明确拉取失败终态；
/// - 补齐容器详情、容器日志（优先 Container.Log 回退 Docker.Log）、套件事件日志（action=load 完整筛选参数）与网络增删。
/// </summary>
public sealed class DsmContainerRepository(Func<NasProfile, DsmApiClient> clientFactory) : IContainerRepository
{
    /// <summary>映像拉取状态轮询间隔（默认 1 秒，单测可缩短）。</summary>
    internal TimeSpan PullPollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<DockerContainerItem>> ListContainersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Container", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "-1",
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "all"),
                ["details"] = "true",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseContainers(data);
    }

    public async Task<IReadOnlyDictionary<string, DockerContainerResourceStats>> GetContainersResourceStatsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<DockerContainerItem> containers, CancellationToken ct = default)
    {
        var result = new Dictionary<string, DockerContainerResourceStats>(StringComparer.OrdinalIgnoreCase);
        if (containers.Count == 0 || !capabilities.TryFind("SYNO.Docker.Container.Resource", out var resCap))
        {
            return result;
        }

        var runningTargets = containers
            .Where(static c => c.IsRunning && !string.IsNullOrWhiteSpace(c.Name))
            .DistinctBy(static c => c.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (runningTargets.Length == 0)
        {
            return result;
        }

        using var gate = new SemaphoreSlim(4, 4);
        using var client = clientFactory(profile);
        var sync = new object();

        var tasks = runningTargets.Select(async container =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                DockerContainerResourceStats? stats = null;
                try
                {
                    var resData = await client.SendJsonAsync(
                        profile, resCap.Path, resCap.Name, "get", 1, resCap.RequestFormat,
                        new Dictionary<string, string>
                        {
                            ["name"] = DsmServiceJson.EncodeString(resCap.RequestFormat, container.Name),
                        },
                        session, cancellationToken: ct).ConfigureAwait(false);

                    stats = ParseContainerResourceStats(resData, container.Id, container.Name);
                }
                catch (AppErrorException ex) when (ex.DsmCode is 101 or 114)
                {
                    // 部分 DSM 版本使用 id 而非 name 查询容器资源，按参数错误兜底一次。
                    var byIdData = await client.SendJsonAsync(
                        profile, resCap.Path, resCap.Name, "get", 1, resCap.RequestFormat,
                        new Dictionary<string, string>
                        {
                            ["id"] = DsmServiceJson.EncodeString(resCap.RequestFormat, container.Id),
                        },
                        session, cancellationToken: ct).ConfigureAwait(false);
                    stats = ParseContainerResourceStats(byIdData, container.Id, container.Name);
                }
                catch (AppErrorException ex) when (ex.DsmCode == 102)
                {
                    // 若服务端不支持 get 方法（102），尝试 list 列表端点提取对应容器资源。
                    var listData = await client.SendJsonAsync(
                        profile, resCap.Path, resCap.Name, "list", 1, resCap.RequestFormat,
                        session: session, cancellationToken: ct).ConfigureAwait(false);
                    stats = ParseContainerResourceStats(listData, container.Id, container.Name);
                }

                if (stats is not null)
                {
                    lock (sync)
                    {
                        result[container.Id] = stats;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 单容器资源读取失败时静默降级为“—”，不阻断主列表展示。
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return result;
    }

    internal static DockerContainerResourceStats? ParseContainerResourceStats(
        JsonElement resData,
        string containerId,
        string containerName)
    {
        if (resData.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // 若返回数组（如 Resource.list 的 containers/resources），先按 name/id 匹配目标条目。
        if (DsmServiceJson.TryGetArray(resData, out var listArr, "containers", "resources", "items", "list"))
        {
            foreach (var entry in listArr.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var entryName = (DsmServiceJson.ReadString(entry, "name", "Name") ?? string.Empty).TrimStart('/');
                var entryId = DsmServiceJson.ReadString(entry, "id", "Id") ?? string.Empty;
                if ((!string.IsNullOrEmpty(containerName) && string.Equals(entryName, containerName, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(containerId) && string.Equals(entryId, containerId, StringComparison.OrdinalIgnoreCase)))
                {
                    return ParseContainerResourceStats(entry, containerId, containerName);
                }
            }

            return null;
        }

        // 解包常见嵌套对象（resource / stats / stat / data）。
        var target = resData;
        foreach (var wrapperKey in new[] { "resource", "stats", "stat", "data" })
        {
            if (resData.TryGetProperty(wrapperKey, out var nested) && nested.ValueKind == JsonValueKind.Object)
            {
                target = nested;
                break;
            }
        }

        var cpu = DsmServiceJson.ReadNullableDouble(target, "cpu", "cpu_percent", "cpuPercent", "cpu_usage", "cpuUsage", "cpu_percentage");
        var mem = DsmServiceJson.ReadNullableLong(target, "memory", "memory_bytes", "mem_usage", "memory_usage", "memoryUsage", "memory_size", "memorySize", "mem", "rss", "used_memory");
        var memLimit = DsmServiceJson.ReadNullableLong(target, "memory_limit", "mem_limit", "memoryLimit", "memory_total", "total_memory");

        if (cpu is null && mem is null)
        {
            return null;
        }

        return new DockerContainerResourceStats(containerId, containerName, cpu, mem, memLimit);
    }

    internal static IReadOnlyList<DockerContainerItem> ParseContainers(JsonElement data)
    {
        var list = new List<DockerContainerItem>();
        if (!DsmServiceJson.TryGetArray(data, out var arr, "containers"))
        {
            return list;
        }

        foreach (var c in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(c, "id", "Id");
            var name = (DsmServiceJson.ReadString(c, "name", "Name") ?? string.Empty).TrimStart('/');
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var upStatus = DsmServiceJson.ReadString(c, "up_status") ?? string.Empty;
            var rawStatus = DsmServiceJson.ReadString(c, "status", "Status") ?? upStatus;
            var rawState = DsmServiceJson.ReadString(c, "state", "State");
            var normalizedState = NormalizeContainerState(rawState, rawStatus, c);

            string? startedAt = null;
            string? finishedAt = null;
            int? exitCode = null;
            var isRestarting = false;
            var isPaused = false;
            if ((c.TryGetProperty("State", out var stateObj) || c.TryGetProperty("state", out stateObj)) &&
                stateObj.ValueKind == JsonValueKind.Object)
            {
                startedAt = DsmServiceJson.ReadString(stateObj, "StartedAt", "started_at");
                finishedAt = DsmServiceJson.ReadString(stateObj, "FinishedAt", "finished_at");
                exitCode = DsmServiceJson.ReadNullableInt(stateObj, "ExitCode", "exit_code");
                isRestarting = DsmServiceJson.ReadBool(stateObj, "Restarting", "restarting");
                isPaused = DsmServiceJson.ReadBool(stateObj, "Paused", "paused");
            }

            var command = ReadContainerCommand(c);
            var (networks, ipAddresses, ports) = ParseContainerNetworkSettings(c);
            var composeProject = ReadComposeProjectLabel(c);

            list.Add(new DockerContainerItem(
                Id: id,
                Name: name,
                Image: DsmServiceJson.ReadString(c, "image", "Image") ?? string.Empty,
                State: normalizedState,
                StatusText: string.IsNullOrWhiteSpace(rawStatus) ? upStatus : rawStatus,
                CreatedUnixSeconds: DsmServiceJson.ReadLong(c, "created", "Created"))
            {
                UpStatus = upStatus,
                UpTimeUnixSeconds = DsmServiceJson.ReadLong(c, "up_time"),
                FinishTimeUnixSeconds = DsmServiceJson.ReadLong(c, "finish_time"),
                StartedAt = startedAt,
                FinishedAt = finishedAt,
                ExitCode = exitCode,
                IsRestarting = isRestarting,
                IsPaused = isPaused,
                IsPackageManaged = DsmServiceJson.ReadBool(c, "is_package"),
                EnableServicePortal = DsmServiceJson.ReadBool(c, "enable_service_portal"),
                Command = command,
                Networks = networks,
                IpAddresses = ipAddresses,
                Ports = ports,
                ComposeProject = composeProject,
            });
        }

        return list;
    }

    private static string ReadContainerCommand(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (var propName in new[] { "cmd", "Cmd", "Command" })
        {
            if (!obj.TryGetProperty(propName, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString() ?? string.Empty;
            }

            if (prop.ValueKind == JsonValueKind.Array)
            {
                var parts = new List<string>();
                foreach (var el in prop.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } part)
                    {
                        parts.Add(part);
                    }
                }

                if (parts.Count > 0)
                {
                    return string.Join(" ", parts);
                }
            }
        }

        if (obj.TryGetProperty("Config", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
        {
            return ReadContainerCommand(cfg);
        }

        return string.Empty;
    }

    private static string? ReadComposeProjectLabel(JsonElement obj)
    {
        static string? TryReadFromLabels(JsonElement container)
        {
            if (container.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var key in new[] { "Labels", "labels" })
            {
                if (container.TryGetProperty(key, out var labels) && labels.ValueKind == JsonValueKind.Object)
                {
                    var val = DsmServiceJson.ReadString(labels, "com.docker.compose.project");
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        return val.Trim();
                    }
                }
            }

            return null;
        }

        var direct = TryReadFromLabels(obj);
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        if (obj.TryGetProperty("Config", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
        {
            return TryReadFromLabels(cfg);
        }

        return null;
    }

    private static (IReadOnlyList<string> Networks, IReadOnlyList<string> IpAddresses, IReadOnlyList<DockerPortBinding> Ports)
        ParseContainerNetworkSettings(JsonElement containerObj)
    {
        var networks = new List<string>();
        var ips = new List<string>();
        var ports = new List<DockerPortBinding>();

        void AddNetwork(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !networks.Contains(value, StringComparer.Ordinal))
            {
                networks.Add(value);
            }
        }

        void AddIp(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !ips.Contains(value, StringComparer.Ordinal))
            {
                ips.Add(value);
            }
        }

        if (containerObj.TryGetProperty("NetworkSettings", out var nsObj) && nsObj.ValueKind == JsonValueKind.Object)
        {
            AddIp(DsmServiceJson.ReadString(nsObj, "IPAddress", "ip_address"));
            AddIp(DsmServiceJson.ReadString(nsObj, "GlobalIPv6Address"));

            if (nsObj.TryGetProperty("Networks", out var netsMap) && netsMap.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in netsMap.EnumerateObject())
                {
                    AddNetwork(prop.Name);
                    if (prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        AddIp(DsmServiceJson.ReadString(prop.Value, "IPAddress", "ip_address"));
                        AddIp(DsmServiceJson.ReadString(prop.Value, "GlobalIPv6Address"));
                    }
                }
            }

            if (nsObj.TryGetProperty("Ports", out var portsMap) && portsMap.ValueKind == JsonValueKind.Object)
            {
                ParsePortsObjectMap(portsMap, ports);
            }
        }

        // 兼容 HostConfig.PortBindings 与内嵌 profile.port_bindings（真实 DSM Container.list details=true 常见结构）
        if (ports.Count == 0 &&
            containerObj.TryGetProperty("HostConfig", out var hostCfgObj) &&
            hostCfgObj.ValueKind == JsonValueKind.Object &&
            hostCfgObj.TryGetProperty("PortBindings", out var hostPortBindings) &&
            hostPortBindings.ValueKind == JsonValueKind.Object)
        {
            ParsePortsObjectMap(hostPortBindings, ports);
        }

        if (ports.Count == 0 &&
            containerObj.TryGetProperty("profile", out var profileObj) &&
            profileObj.ValueKind == JsonValueKind.Object &&
            DsmServiceJson.TryGetArray(profileObj, out var profilePorts, "port_bindings"))
        {
            ParsePortBindingsArray(profilePorts, ports);
        }

        // 兼容列表项顶层 Ports / port_bindings 数组格式
        if (ports.Count == 0 && DsmServiceJson.TryGetArray(containerObj, out var portsArr, "Ports", "ports", "port_bindings"))
        {
            ParsePortBindingsArray(portsArr, ports);
        }

        if (networks.Count == 0 && DsmServiceJson.TryGetArray(containerObj, out var netArr, "network", "networks"))
        {
            foreach (var n in netArr.EnumerateArray())
            {
                var netName = n.ValueKind == JsonValueKind.String ? n.GetString() : DsmServiceJson.ReadString(n, "name", "Name");
                AddNetwork(netName);
            }
        }

        var distinctPorts = ports
            .Distinct()
            .ToArray();
        return (networks, ips, distinctPorts);
    }

    private static void ParsePortBindingsArray(JsonElement portsArr, List<DockerPortBinding> target)
    {
        foreach (var p in portsArr.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object) continue;
            var cPort = DsmServiceJson.ReadInt(p, "PrivatePort", "container_port", "local_port");
            var hPort = DsmServiceJson.ReadNullableInt(p, "PublicPort", "host_port");
            var proto = DsmServiceJson.ReadString(p, "Type", "type", "protocol") ?? "tcp";
            if (cPort > 0)
            {
                target.Add(new DockerPortBinding(hPort is > 0 ? hPort : null, cPort, proto));
            }
        }
    }

    private static void ParsePortsObjectMap(JsonElement portsMap, List<DockerPortBinding> target)
    {
        foreach (var prop in portsMap.EnumerateObject())
        {
            var parts = prop.Name.Split('/');
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cPort))
            {
                continue;
            }

            var proto = parts.Length > 1 ? parts[1] : "tcp";
            if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0)
            {
                foreach (var binding in prop.Value.EnumerateArray())
                {
                    var hPort = DsmServiceJson.ReadNullableInt(binding, "HostPort", "host_port");
                    target.Add(new DockerPortBinding(hPort is > 0 ? hPort : null, cPort, proto));
                }
            }
            else
            {
                target.Add(new DockerPortBinding(null, cPort, proto));
            }
        }
    }

    public async Task<DockerContainerDetails> GetContainerDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Container", 1, 1);
        var containers = await ListContainersAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var matched = containers.FirstOrDefault(c =>
            string.Equals(c.Id, containerId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Name, containerId, StringComparison.OrdinalIgnoreCase));
        var targetName = matched?.Name ?? containerId;

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, targetName) },
            session, cancellationToken: ct).ConfigureAwait(false);

        double? cpuPercent = null;
        long? memoryBytes = null;
        long? memoryLimitBytes = null;

        // 可选读取容器资源摘要（失败降级，不阻断详情展示）。
        if (capabilities.TryFind("SYNO.Docker.Container.Resource", out var resCap))
        {
            try
            {
                var resData = await client.SendJsonAsync(
                    profile, resCap.Path, resCap.Name, "get", 1, resCap.RequestFormat,
                    new Dictionary<string, string> { ["name"] = DsmServiceJson.EncodeString(resCap.RequestFormat, targetName) },
                    session, cancellationToken: ct).ConfigureAwait(false);
                if (ParseContainerResourceStats(resData, matched?.Id ?? containerId, targetName) is { } parsedStats)
                {
                    cpuPercent = parsedStats.CpuPercent;
                    memoryBytes = parsedStats.MemoryBytes;
                    memoryLimitBytes = parsedStats.MemoryLimitBytes;
                }
            }
            catch
            {
                // 详情候选接口失败按只读降级处理。
            }
        }

        return ParseContainerDetails(data, matched, containerId, cpuPercent, memoryBytes, memoryLimitBytes);
    }

    public async Task<IReadOnlyList<DockerLogEntry>> GetContainerLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerId, int limit = 200, CancellationToken ct = default)
    {
        var safeLimit = Math.Clamp(limit, 1, 1000);
        var targetName = containerId;
        if (capabilities.TryFind("SYNO.Docker.Container", out _))
        {
            try
            {
                var list = await ListContainersAsync(profile, capabilities, session, ct).ConfigureAwait(false);
                var matched = list.FirstOrDefault(c =>
                    string.Equals(c.Id, containerId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.Name, containerId, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    targetName = matched.Name;
                }
            }
            catch
            {
                // 名称解析失败时沿用调用方传入标识。
            }
        }

        if (capabilities.TryFind("SYNO.Docker.Container.Log", out var containerLogCap))
        {
            using var client = clientFactory(profile);
            var encodedName = DsmServiceJson.EncodeString(containerLogCap.RequestFormat, targetName);
            var encodedSort = DsmServiceJson.EncodeString(containerLogCap.RequestFormat, "DESC");
            var encodedEmpty = DsmServiceJson.EncodeString(containerLogCap.RequestFormat, string.Empty);
            var limitStr = safeLimit.ToString(CultureInfo.InvariantCulture);

            // 尝试 1：标准 documented get v1 参数集合
            try
            {
                var data = await client.SendJsonAsync(
                    profile, containerLogCap.Path, containerLogCap.Name, "get", 1, containerLogCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["name"] = encodedName,
                        ["from"] = "0",
                        ["to"] = "0",
                        ["level"] = encodedEmpty,
                        ["keyword"] = encodedEmpty,
                        ["sort_dir"] = encodedSort,
                        ["offset"] = "0",
                        ["limit"] = limitStr,
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                return ParseContainerLogs(data);
            }
            catch (AppErrorException ex) when (ex.Category is not (AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied))
            {
                // 真实 DSM 7.2.1 部分构建不接受 from=0/to=0 或空 level，继续尝试精简参数与 list 变体。
            }

            // 尝试 2：精简 get v1（省略 from/to/level/keyword）
            try
            {
                var data = await client.SendJsonAsync(
                    profile, containerLogCap.Path, containerLogCap.Name, "get", 1, containerLogCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["name"] = encodedName,
                        ["sort_dir"] = encodedSort,
                        ["offset"] = "0",
                        ["limit"] = limitStr,
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                return ParseContainerLogs(data);
            }
            catch (AppErrorException ex) when (ex.Category is not (AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied))
            {
                // 继续尝试 list 方法（部分 Container Manager 24.x 版本通过 list 获取日期清单或日志条目）。
            }

            // 尝试 3：SYNO.Docker.Container.Log list v1（若返回 dates 日期列表则按最新日期二次 get）
            try
            {
                var listData = await client.SendJsonAsync(
                    profile, containerLogCap.Path, containerLogCap.Name, "list", 1, containerLogCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["name"] = encodedName,
                        ["sort_dir"] = encodedSort,
                        ["offset"] = "0",
                        ["limit"] = limitStr,
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                if (DsmServiceJson.TryGetArray(listData, out _, "logs", "items", "list"))
                {
                    return ParseContainerLogs(listData);
                }

                if (DsmServiceJson.TryGetArray(listData, out var datesArr, "dates", "date_list"))
                {
                    string? latestDate = null;
                    foreach (var d in datesArr.EnumerateArray())
                    {
                        var val = d.ValueKind == JsonValueKind.String ? d.GetString() : DsmServiceJson.ReadString(d, "date");
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            latestDate = val.Trim();
                        }
                    }

                    if (!string.IsNullOrEmpty(latestDate))
                    {
                        var datedData = await client.SendJsonAsync(
                            profile, containerLogCap.Path, containerLogCap.Name, "get", 1, containerLogCap.RequestFormat,
                            new Dictionary<string, string>
                            {
                                ["name"] = encodedName,
                                ["date"] = DsmServiceJson.EncodeString(containerLogCap.RequestFormat, latestDate),
                                ["sort_dir"] = encodedSort,
                                ["offset"] = "0",
                                ["limit"] = limitStr,
                            },
                            session, cancellationToken: ct).ConfigureAwait(false);
                        return ParseContainerLogs(datedData);
                    }

                    // 容器尚无任何日期日志文件时返回干净空列表。
                    return [];
                }
            }
            catch (AppErrorException ex) when (ex.Category is not (AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied))
            {
                // 容器单日志端点在当前 DSM 版本失败时，平滑回退至 read-verified 的 SYNO.Docker.Log 套件事件日志过滤。
            }
        }

        return await ListEventLogsAsync(
            profile, capabilities, session,
            limit: safeLimit, offset: 0, logLevel: string.Empty, filterContent: targetName,
            dateFrom: 0, dateTo: 0, ct: ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DockerLogEntry>> ListEventLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int limit = 200, int offset = 0, string logLevel = "", string filterContent = "",
        long dateFrom = 0, long dateTo = 0, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Log", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["action"] = DsmServiceJson.EncodeString(cap.RequestFormat, "load"),
                ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                ["limit"] = Math.Clamp(limit, 1, 1000).ToString(CultureInfo.InvariantCulture),
                ["sort_by"] = DsmServiceJson.EncodeString(cap.RequestFormat, "time"),
                ["sort_dir"] = DsmServiceJson.EncodeString(cap.RequestFormat, "DESC"),
                ["loglevel"] = DsmServiceJson.EncodeString(cap.RequestFormat, logLevel ?? string.Empty),
                ["filter_content"] = DsmServiceJson.EncodeString(cap.RequestFormat, filterContent ?? string.Empty),
                ["datefrom"] = Math.Max(0, dateFrom).ToString(CultureInfo.InvariantCulture),
                ["dateto"] = Math.Max(0, dateTo).ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseEventLogs(data);
    }

    internal static string NormalizeContainerState(string? rawState, string rawStatus, JsonElement containerObj)
    {
        if (!string.IsNullOrWhiteSpace(rawState))
        {
            return rawState.Trim().ToLowerInvariant();
        }

        if ((containerObj.TryGetProperty("State", out var stateObj) || containerObj.TryGetProperty("state", out stateObj)) &&
            stateObj.ValueKind == JsonValueKind.Object)
        {
            if (DsmServiceJson.ReadBool(stateObj, "Running", "running")) return "running";
            if (DsmServiceJson.ReadBool(stateObj, "Paused", "paused")) return "paused";
            if (DsmServiceJson.ReadBool(stateObj, "Restarting", "restarting")) return "restarting";
            var explicitStatus = DsmServiceJson.ReadString(stateObj, "Status", "status");
            if (!string.IsNullOrWhiteSpace(explicitStatus))
            {
                return explicitStatus.Trim().ToLowerInvariant();
            }

            return "exited";
        }

        if (rawStatus.StartsWith("Up", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawStatus, "running", StringComparison.OrdinalIgnoreCase))
        {
            return "running";
        }

        if (rawStatus.StartsWith("Exited", StringComparison.OrdinalIgnoreCase) ||
            rawStatus.StartsWith("Created", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawStatus, "stopped", StringComparison.OrdinalIgnoreCase))
        {
            return "exited";
        }

        return "stopped";
    }

    public async Task<MutationResult> ControlContainerAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerName, string action, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Container", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, action, 1, cap.RequestFormat,
            new Dictionary<string, string> { ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, containerName) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, $"container.{action}", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteContainerAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerName, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Container", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, containerName),
                ["force"] = "false",
                ["preserve_profile"] = "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "container.delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<DockerImageItem>> ListImagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Image", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "-1",
                ["show_dsm"] = "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseImages(data);
    }

    internal static IReadOnlyList<DockerImageItem> ParseImages(JsonElement data)
    {
        var list = new List<DockerImageItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "images"))
        {
            foreach (var img in arr.EnumerateArray())
            {
                var tags = new List<string>();
                if (DsmServiceJson.TryGetArray(img, out var tagArr, "tags"))
                {
                    foreach (var t in tagArr.EnumerateArray())
                    {
                        if (t.GetString() is { Length: > 0 } tagStr)
                        {
                            tags.Add(tagStr);
                        }
                    }
                }

                list.Add(new DockerImageItem(
                    Id: DsmServiceJson.ReadString(img, "id") ?? string.Empty,
                    Repository: DsmServiceJson.ReadString(img, "repository") ?? string.Empty,
                    Tags: tags,
                    SizeBytes: Math.Max(0, DsmServiceJson.ReadLong(img, "size")),
                    Upgradable: DsmServiceJson.ReadBool(img, "upgradable"))
                {
                    CreatedUnixSeconds = Math.Max(0, DsmServiceJson.ReadLong(img, "created")),
                    VirtualSizeBytes = Math.Max(0, DsmServiceJson.ReadLong(img, "virtual_size")),
                    Digest = DsmServiceJson.ReadString(img, "digest") ?? string.Empty,
                    RemoteDigest = DsmServiceJson.ReadString(img, "remote_digest") ?? string.Empty,
                    Description = DsmServiceJson.ReadString(img, "description") ?? string.Empty,
                });
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DockerRegistrySearchItem>> SearchRegistryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string query, CancellationToken ct = default)
    {
        // Registry 固定 v1（v2 实测返回 103）
        var cap = capabilities.Require("SYNO.Docker.Registry", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "search", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["q"] = DsmServiceJson.EncodeString(cap.RequestFormat, query),
                ["offset"] = "0",
                ["limit"] = "50",
                ["page_size"] = "50",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<DockerRegistrySearchItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "data"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new DockerRegistrySearchItem(
                    DsmServiceJson.ReadString(item, "name") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "description") ?? string.Empty,
                    (int)DsmServiceJson.ReadLong(item, "star_count"),
                    DsmServiceJson.ReadBool(item, "is_official")));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<string>> ListRegistryTagsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Registry", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "tags", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["repo"] = DsmServiceJson.EncodeString(cap.RequestFormat, repository) },
            session, cancellationToken: ct).ConfigureAwait(false);

        var tags = new List<string>();
        var arr = data.ValueKind == JsonValueKind.Array
            ? data
            : (DsmServiceJson.TryGetArray(data, out var nested, "data", "tags", "items") ? nested : default);
        if (arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } rawTag)
                {
                    tags.Add(rawTag);
                }
                else if (DsmServiceJson.ReadString(el, "tag", "name") is { Length: > 0 } tag)
                {
                    tags.Add(tag);
                }
            }
        }

        return tags;
    }

    public async Task<MutationResult> PullImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, string tag, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Image", 1, 1);
        using var client = clientFactory(profile);
        var start = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "pull_start", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["repository"] = DsmServiceJson.EncodeString(cap.RequestFormat, repository),
                ["tag"] = DsmServiceJson.EncodeString(cap.RequestFormat, tag),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var taskId = DsmServiceJson.ReadString(start, "task_id");
        if (string.IsNullOrEmpty(taskId))
        {
            return new MutationResult(MutationResultStatus.SubmittedButUnverified, "container.pull", true, true, new MutationResultCounts(0, 0, 1));
        }

        for (var i = 0; i < 180; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var status = await client.SendJsonAsync(
                    profile, cap.Path, cap.Name, "pull_status", 1, cap.RequestFormat,
                    new Dictionary<string, string> { ["task_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, taskId) },
                    session, cancellationToken: ct).ConfigureAwait(false);
                if (DsmServiceJson.ReadBool(status, "finished"))
                {
                    return new MutationResult(MutationResultStatus.ConfirmedSuccess, "container.pull", true, true, new MutationResultCounts(1, 0, 0));
                }
            }
            catch (AppErrorException ex) when (ex.DsmCode == 1202)
            {
                // DSM 1202 为明确拉取失败终态
                return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.pull", true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
            }

            if (PullPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(PullPollInterval, ct).ConfigureAwait(false);
            }
        }

        return new MutationResult(MutationResultStatus.SubmittedButUnverified, "container.pull", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<MutationResult> DeleteImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, string tag, string? imageId = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Image", 1, 1);
        var isUntagged = string.IsNullOrWhiteSpace(tag) ||
                         string.Equals(tag, "<none>", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(repository, "<none>", StringComparison.OrdinalIgnoreCase);
        var identity = !string.IsNullOrWhiteSpace(imageId) ? imageId : repository;
        var payload = isUntagged
            ? JsonSerializer.Serialize(new[] { new { identity } })
            : JsonSerializer.Serialize(new[] { new { repository, tags = new[] { tag } } });
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["images"] = payload },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "container.image_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<DockerNetworkItem>> ListNetworksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Network", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseNetworks(data);
    }

    public async Task<MutationResult> CreateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DockerNetworkCreateRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name) || name.Any(char.IsControl))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Docker.Network", 1, 1);
        var existing = await ListNetworksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        if (existing.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict);
        }

        var parameters = new Dictionary<string, string>
        {
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, name),
            ["enable_ipv6"] = request.EnableIpv6 ? "true" : "false",
            ["disable_masquerade"] = request.DisableMasquerade ? "true" : "false",
        };
        if (!string.IsNullOrWhiteSpace(request.Subnet))
        {
            parameters["subnet"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Subnet.Trim());
        }

        if (!string.IsNullOrWhiteSpace(request.IpRange))
        {
            parameters["iprange"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.IpRange.Trim());
        }

        if (!string.IsNullOrWhiteSpace(request.Gateway))
        {
            parameters["gateway"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Gateway.Trim());
        }

        if (request.EnableIpv6)
        {
            if (!string.IsNullOrWhiteSpace(request.Ipv6Subnet))
            {
                parameters["ipv6_subnet"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Ipv6Subnet.Trim());
            }

            if (!string.IsNullOrWhiteSpace(request.Ipv6IpRange))
            {
                parameters["ipv6_iprange"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Ipv6IpRange.Trim());
            }

            if (!string.IsNullOrWhiteSpace(request.Ipv6Gateway))
            {
                parameters["ipv6_gateway"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Ipv6Gateway.Trim());
            }
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        var after = await ListNetworksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return after.Any(n => string.Equals(n.Name, name, StringComparison.Ordinal))
            ? new MutationResult(MutationResultStatus.ConfirmedSuccess, "container.network_create", true, true, new MutationResultCounts(1, 0, 0))
            : new MutationResult(MutationResultStatus.SubmittedButUnverified, "container.network_create", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<MutationResult> DeleteNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string networkName, CancellationToken ct = default)
    {
        var name = (networkName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Docker.Network", 1, 1);
        var existing = await ListNetworksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var target = existing.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.Ordinal));
        if (target is null)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict);
        }

        if (target.Name.Equals("bridge", StringComparison.OrdinalIgnoreCase) ||
            target.Name.Equals("host", StringComparison.OrdinalIgnoreCase) ||
            target.Name.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            target.Containers.Count > 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict);
        }

        var payload = JsonSerializer.Serialize(new[]
        {
            new
            {
                id = target.Id,
                _key = target.Id,
                name = target.Name,
                driver = target.Driver,
                containers = target.Containers,
                enable_ipv6 = target.EnableIpv6,
                disable_masquerade = target.DisableMasquerade,
                subnet = target.Subnet,
                gateway = target.Gateway,
                iprange = target.IpRange,
                ipv6_subnet = target.Ipv6Subnet,
                ipv6_gateway = target.Ipv6Gateway,
                ipv6_iprange = target.Ipv6IpRange,
            },
        });

        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "remove", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["networks"] = payload },
            session, cancellationToken: ct).ConfigureAwait(false);

        if (DsmServiceJson.TryGetArray(resp, out var failedArr, "failed") && failedArr.GetArrayLength() > 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "container.network_delete", true, true, new MutationResultCounts(0, failedArr.GetArrayLength(), 0), MutationErrorCategory.Server);
        }

        var after = await ListNetworksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return after.All(n => !string.Equals(n.Id, target.Id, StringComparison.Ordinal))
            ? new MutationResult(MutationResultStatus.ConfirmedSuccess, "container.network_delete", true, true, new MutationResultCounts(1, 0, 0))
            : new MutationResult(MutationResultStatus.SubmittedButUnverified, "container.network_delete", true, true, new MutationResultCounts(0, 0, 1));
    }

    public async Task<IReadOnlyList<DockerProjectItem>> ListProjectsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Docker.Project", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseProjects(data);
    }

    internal static DockerContainerDetails ParseContainerDetails(
        JsonElement data,
        DockerContainerItem? summary,
        string fallbackId,
        double? cpuPercent,
        long? memoryBytes,
        long? memoryLimitBytes)
    {
        var details = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("details", out var dObj) && dObj.ValueKind == JsonValueKind.Object
            ? dObj
            : data;
        var profileObj = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("profile", out var pObj) && pObj.ValueKind == JsonValueKind.Object
            ? pObj
            : default;

        var id = DsmServiceJson.ReadString(details, "Id", "id") ?? summary?.Id ?? fallbackId;
        var name = (DsmServiceJson.ReadString(details, "Name", "name")
            ?? DsmServiceJson.ReadString(profileObj, "name")
            ?? summary?.Name
            ?? fallbackId).TrimStart('/');
        var image = DsmServiceJson.ReadString(profileObj, "image")
            ?? (details.TryGetProperty("Config", out var cfgObj) ? DsmServiceJson.ReadString(cfgObj, "Image") : null)
            ?? DsmServiceJson.ReadString(details, "Image", "image")
            ?? summary?.Image
            ?? string.Empty;

        var rawStatus = DsmServiceJson.ReadString(details, "Status", "status") ?? summary?.StatusText ?? string.Empty;
        var state = NormalizeContainerState(DsmServiceJson.ReadString(details, "State", "state"), rawStatus, details);

        var restartPolicy = string.Empty;
        if (details.TryGetProperty("HostConfig", out var hostCfg) &&
            hostCfg.ValueKind == JsonValueKind.Object &&
            hostCfg.TryGetProperty("RestartPolicy", out var rpObj) &&
            rpObj.ValueKind == JsonValueKind.Object)
        {
            restartPolicy = DsmServiceJson.ReadString(rpObj, "Name", "name") ?? string.Empty;
        }
        else if (profileObj.ValueKind == JsonValueKind.Object)
        {
            restartPolicy = DsmServiceJson.ReadBool(profileObj, "enable_restart_policy") ? "always" : "no";
        }

        var ports = new List<DockerPortBinding>();
        if (DsmServiceJson.TryGetArray(profileObj, out var portBindings, "port_bindings"))
        {
            foreach (var pb in portBindings.EnumerateArray())
            {
                var containerPort = DsmServiceJson.ReadInt(pb, "container_port");
                var hostPort = DsmServiceJson.ReadNullableInt(pb, "host_port");
                var protocol = DsmServiceJson.ReadString(pb, "type", "protocol") ?? "tcp";
                if (containerPort > 0)
                {
                    ports.Add(new DockerPortBinding(hostPort is > 0 ? hostPort : null, containerPort, protocol));
                }
            }
        }
        else if (details.TryGetProperty("NetworkSettings", out var nsObj) &&
                 nsObj.ValueKind == JsonValueKind.Object &&
                 nsObj.TryGetProperty("Ports", out var portsMap) &&
                 portsMap.ValueKind == JsonValueKind.Object)
        {
            ParsePortsObjectMap(portsMap, ports);
        }
        else if (details.TryGetProperty("HostConfig", out var hostCfgForPorts) &&
                 hostCfgForPorts.ValueKind == JsonValueKind.Object &&
                 hostCfgForPorts.TryGetProperty("PortBindings", out var hostPortBindings) &&
                 hostPortBindings.ValueKind == JsonValueKind.Object)
        {
            ParsePortsObjectMap(hostPortBindings, ports);
        }

        var env = new List<DockerEnvVariable>();
        if (DsmServiceJson.TryGetArray(profileObj, out var envArr, "env_variables"))
        {
            foreach (var item in envArr.EnumerateArray())
            {
                var key = DsmServiceJson.ReadString(item, "key");
                if (!string.IsNullOrEmpty(key))
                {
                    env.Add(new DockerEnvVariable(key, DsmServiceJson.ReadString(item, "value") ?? string.Empty));
                }
            }
        }
        else if (details.TryGetProperty("Config", out var configForEnv) &&
                 DsmServiceJson.TryGetArray(configForEnv, out var configEnvArr, "Env"))
        {
            foreach (var item in configEnvArr.EnumerateArray())
            {
                var raw = item.GetString();
                if (string.IsNullOrEmpty(raw))
                {
                    continue;
                }

                var eq = raw.IndexOf('=');
                if (eq > 0)
                {
                    env.Add(new DockerEnvVariable(raw[..eq], raw[(eq + 1)..]));
                }
                else
                {
                    env.Add(new DockerEnvVariable(raw, string.Empty));
                }
            }
        }

        var mounts = new List<DockerMountBinding>();
        if (DsmServiceJson.TryGetArray(profileObj, out var volArr, "volume_bindings"))
        {
            foreach (var v in volArr.EnumerateArray())
            {
                mounts.Add(new DockerMountBinding(
                    HostPath: DsmServiceJson.ReadString(v, "host_volume_file", "host_path") ?? string.Empty,
                    ContainerPath: DsmServiceJson.ReadString(v, "mount_point", "container_path") ?? string.Empty,
                    AccessType: DsmServiceJson.ReadString(v, "type") ?? "rw"));
            }
        }
        else if (DsmServiceJson.TryGetArray(details, out var mountArr, "Mounts"))
        {
            foreach (var m in mountArr.EnumerateArray())
            {
                var rw = DsmServiceJson.ReadNullableBool(m, "RW");
                mounts.Add(new DockerMountBinding(
                    HostPath: DsmServiceJson.ReadString(m, "Source") ?? string.Empty,
                    ContainerPath: DsmServiceJson.ReadString(m, "Destination") ?? string.Empty,
                    AccessType: rw == false ? "ro" : "rw"));
            }
        }

        var networks = new List<string>();
        if (DsmServiceJson.TryGetArray(profileObj, out var netArr, "network"))
        {
            foreach (var n in netArr.EnumerateArray())
            {
                var netName = n.ValueKind == JsonValueKind.String ? n.GetString() : DsmServiceJson.ReadString(n, "name");
                if (!string.IsNullOrWhiteSpace(netName) && !networks.Contains(netName, StringComparer.Ordinal))
                {
                    networks.Add(netName);
                }
            }
        }
        else if (details.TryGetProperty("NetworkSettings", out var netSettings) &&
                 netSettings.ValueKind == JsonValueKind.Object &&
                 netSettings.TryGetProperty("Networks", out var netsMap) &&
                 netsMap.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in netsMap.EnumerateObject())
            {
                networks.Add(prop.Name);
            }
        }

        var networkMode = details.TryGetProperty("HostConfig", out var hostCfgForNet) && hostCfgForNet.ValueKind == JsonValueKind.Object
            ? (DsmServiceJson.ReadString(hostCfgForNet, "NetworkMode", "network_mode") ?? string.Empty)
            : string.Empty;
        var cpuPriority = profileObj.ValueKind == JsonValueKind.Object
            ? DsmServiceJson.ReadNullableInt(profileObj, "cpu_priority")
            : null;
        if (cpuPriority is null && details.TryGetProperty("HostConfig", out var hostCfgForCpu) && hostCfgForCpu.ValueKind == JsonValueKind.Object)
        {
            cpuPriority = DsmServiceJson.ReadNullableInt(hostCfgForCpu, "CpuShares");
        }

        var detailCommand = ReadContainerCommand(details);
        if (string.IsNullOrWhiteSpace(detailCommand) && profileObj.ValueKind == JsonValueKind.Object)
        {
            detailCommand = ReadContainerCommand(profileObj);
        }

        if (string.IsNullOrWhiteSpace(detailCommand))
        {
            detailCommand = summary?.Command ?? string.Empty;
        }

        var composeProject = ReadComposeProjectLabel(details) ?? summary?.ComposeProject;
        var isPackageManaged = DsmServiceJson.ReadNullableBool(details, "is_package")
            ?? DsmServiceJson.ReadNullableBool(profileObj, "is_package")
            ?? summary?.IsPackageManaged
            ?? false;

        return new DockerContainerDetails(
            Id: id,
            Name: name,
            Image: image,
            State: state,
            StatusText: rawStatus,
            RestartPolicy: restartPolicy,
            Ports: ports,
            Environment: env,
            Mounts: mounts,
            Networks: networks,
            CpuPercent: cpuPercent,
            MemoryBytes: memoryBytes,
            MemoryLimitBytes: memoryLimitBytes)
        {
            NetworkMode = networkMode,
            CpuPriority = cpuPriority,
            Command = detailCommand,
            ComposeProject = composeProject,
            IsPackageManaged = isPackageManaged,
        };
    }

    internal static IReadOnlyList<DockerLogEntry> ParseContainerLogs(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "logs", "items", "list"))
        {
            return [];
        }

        var result = new List<DockerLogEntry>();
        foreach (var item in arr.EnumerateArray())
        {
            var text = DsmServiceJson.ReadString(item, "text", "event", "message", "msg", "log");
            if (text is null)
            {
                continue;
            }

            var stream = DsmServiceJson.ReadString(item, "stream", "type") ?? "stdout";
            var level = string.Equals(stream, "stderr", StringComparison.OrdinalIgnoreCase) ? "error" : "info";
            result.Add(new DockerLogEntry(
                Time: DsmServiceJson.ReadString(item, "created", "time", "date") ?? string.Empty,
                Level: DsmServiceJson.ReadString(item, "level") ?? level,
                Stream: stream,
                Message: text));
        }

        return result;
    }

    internal static IReadOnlyList<DockerLogEntry> ParseEventLogs(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "logs", "events", "data", "list"))
        {
            return [];
        }

        var result = new List<DockerLogEntry>();
        foreach (var item in arr.EnumerateArray())
        {
            result.Add(new DockerLogEntry(
                Time: DsmServiceJson.ReadString(item, "time", "created") ?? string.Empty,
                Level: DsmServiceJson.ReadString(item, "level") ?? "info",
                Stream: "event",
                Message: DsmServiceJson.ReadString(item, "event", "message", "text") ?? string.Empty,
                User: DsmServiceJson.ReadString(item, "user"),
                LogType: DsmServiceJson.ReadString(item, "log_type")));
        }

        return result;
    }

    internal static IReadOnlyList<DockerNetworkItem> ParseNetworks(JsonElement data)
    {
        // 注意列表键为单数 network
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("network", out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<DockerNetworkItem>();
        foreach (var n in arr.EnumerateArray())
        {
            var containers = new List<string>();
            if (DsmServiceJson.TryGetArray(n, out var cArr, "containers"))
            {
                foreach (var c in cArr.EnumerateArray())
                {
                    if (c.GetString() is { Length: > 0 } name)
                    {
                        containers.Add(name);
                    }
                }
            }

            list.Add(new DockerNetworkItem(
                DsmServiceJson.ReadString(n, "id") ?? string.Empty,
                DsmServiceJson.ReadString(n, "name") ?? string.Empty,
                DsmServiceJson.ReadString(n, "driver") ?? string.Empty,
                DsmServiceJson.ReadString(n, "subnet") ?? string.Empty,
                DsmServiceJson.ReadString(n, "gateway") ?? string.Empty,
                DsmServiceJson.ReadBool(n, "enable_ipv6"),
                containers)
            {
                IpRange = DsmServiceJson.ReadString(n, "iprange") ?? string.Empty,
                DisableMasquerade = DsmServiceJson.ReadBool(n, "disable_masquerade"),
                Ipv6Subnet = DsmServiceJson.ReadString(n, "ipv6_subnet") ?? string.Empty,
                Ipv6Gateway = DsmServiceJson.ReadString(n, "ipv6_gateway") ?? string.Empty,
                Ipv6IpRange = DsmServiceJson.ReadString(n, "ipv6_iprange") ?? string.Empty,
            });
        }

        return list;
    }

    internal static IReadOnlyList<DockerProjectItem> ParseProjects(JsonElement data)
    {
        // 无项目时实测可返回 data: null 或空对象 {}；有项目时 DSM 返回按项目 ID 键控的对象映射 {"<id>": {...}}，同时兼容数组形态。
        if (data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return [];
        }

        var list = new List<DockerProjectItem>();
        if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                list.Add(new DockerProjectItem(
                    DsmServiceJson.ReadString(item, "id") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "name") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "status") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "path") ?? string.Empty));
            }

            return list;
        }

        if (data.ValueKind == JsonValueKind.Object)
        {
            if (data.TryGetProperty("projects", out var p) && p.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in p.EnumerateArray())
                {
                    list.Add(new DockerProjectItem(
                        DsmServiceJson.ReadString(item, "id") ?? string.Empty,
                        DsmServiceJson.ReadString(item, "name") ?? string.Empty,
                        DsmServiceJson.ReadString(item, "status") ?? string.Empty,
                        DsmServiceJson.ReadString(item, "path") ?? string.Empty));
                }

                return list;
            }

            foreach (var prop in data.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var projId = DsmServiceJson.ReadString(prop.Value, "id") ?? prop.Name;
                var projName = DsmServiceJson.ReadString(prop.Value, "name") ?? projId;
                var projStatus = DsmServiceJson.ReadString(prop.Value, "status") ?? string.Empty;
                var projPath = DsmServiceJson.ReadString(prop.Value, "path") ?? string.Empty;
                list.Add(new DockerProjectItem(projId, projName, projStatus, projPath));
            }
        }

        return list;
    }
}
