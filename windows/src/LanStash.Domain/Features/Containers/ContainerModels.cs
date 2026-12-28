using System.Globalization;
using System.Text.RegularExpressions;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Containers;

/// <summary>Docker 容器摘要条目（保留原 6 个位置字段向后兼容，并通过 init 属性补充运行态、网络、端口与 Compose 标签）。</summary>
public sealed record DockerContainerItem(
    string Id,
    string Name,
    string Image,
    string State,
    string StatusText,
    long CreatedUnixSeconds)
{
    public bool IsRunning => string.Equals(State, "running", StringComparison.OrdinalIgnoreCase);

    /// <summary>DSM 返回的人类可读运行时长文案（up_status）。</summary>
    public string UpStatus { get; init; } = string.Empty;

    /// <summary>容器启动时间戳（up_time，Unix 秒）。</summary>
    public long UpTimeUnixSeconds { get; init; }

    /// <summary>容器最近退出时间戳（finish_time，Unix 秒）。</summary>
    public long FinishTimeUnixSeconds { get; init; }

    /// <summary>State.StartedAt ISO 时间戳。</summary>
    public string? StartedAt { get; init; }

    /// <summary>State.FinishedAt ISO 时间戳。</summary>
    public string? FinishedAt { get; init; }

    /// <summary>State.ExitCode 退出码。</summary>
    public int? ExitCode { get; init; }

    /// <summary>是否处于重启中（State.Restarting）。</summary>
    public bool IsRestarting { get; init; }

    /// <summary>是否已暂停（State.Paused）。</summary>
    public bool IsPaused { get; init; }

    /// <summary>是否由 DSM 系统或套件托管（is_package）。</summary>
    public bool IsPackageManaged { get; init; }

    /// <summary>是否启用 Web Station 服务门户（enable_service_portal）。</summary>
    public bool EnableServicePortal { get; init; }

    /// <summary>容器启动命令（cmd）。</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>容器已接入的网络名称列表（NetworkSettings.Networks）。</summary>
    public IReadOnlyList<string> Networks { get; init; } = [];

    /// <summary>容器已分配的 IPv4/IPv6 地址列表（NetworkSettings）。</summary>
    public IReadOnlyList<string> IpAddresses { get; init; } = [];

    /// <summary>容器端口映射列表（NetworkSettings.Ports / Ports）。</summary>
    public IReadOnlyList<DockerPortBinding> Ports { get; init; } = [];

    /// <summary>所属 Compose 项目名称（Labels["com.docker.compose.project"]）。</summary>
    public string? ComposeProject { get; init; }
}

/// <summary>容器实时 CPU 与内存占用快照（SYNO.Docker.Container.Resource.get v1）。</summary>
public sealed record DockerContainerResourceStats(
    string ContainerId,
    string ContainerName,
    double? CpuPercent,
    long? MemoryBytes,
    long? MemoryLimitBytes);

/// <summary>容器端口映射条目。</summary>
public sealed record DockerPortBinding(int? HostPort, int ContainerPort, string Protocol);

/// <summary>容器环境变量条目。</summary>
public sealed record DockerEnvVariable(string Key, string Value);

/// <summary>容器存储卷挂载条目。</summary>
public sealed record DockerMountBinding(string HostPath, string ContainerPath, string AccessType);

/// <summary>Docker 容器完整详情模型（含端口、环境变量、挂载卷、网络、重启策略与资源摘要）。</summary>
public sealed record DockerContainerDetails(
    string Id,
    string Name,
    string Image,
    string State,
    string StatusText,
    string RestartPolicy,
    IReadOnlyList<DockerPortBinding> Ports,
    IReadOnlyList<DockerEnvVariable> Environment,
    IReadOnlyList<DockerMountBinding> Mounts,
    IReadOnlyList<string> Networks,
    double? CpuPercent = null,
    long? MemoryBytes = null,
    long? MemoryLimitBytes = null)
{
    /// <summary>网络模式（HostConfig.NetworkMode）。</summary>
    public string NetworkMode { get; init; } = string.Empty;

    /// <summary>CPU 优先级或权重。</summary>
    public int? CpuPriority { get; init; }

    /// <summary>容器启动命令。</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>所属 Compose 项目名称。</summary>
    public string? ComposeProject { get; init; }

    /// <summary>是否由套件托管。</summary>
    public bool IsPackageManaged { get; init; }
}

/// <summary>Docker 容器日志或套件事件日志条目。</summary>
public sealed record DockerLogEntry(
    string Time,
    string Level,
    string Stream,
    string Message,
    string? User = null,
    string? LogType = null);

/// <summary>Docker 映像摘要条目（保留原 5 个位置字段向后兼容，补充创建时间、虚拟大小与摘要）。</summary>
public sealed record DockerImageItem(
    string Id,
    string Repository,
    IReadOnlyList<string> Tags,
    long SizeBytes,
    bool Upgradable)
{
    /// <summary>映像创建时间戳（Unix 秒）。</summary>
    public long CreatedUnixSeconds { get; init; }

    /// <summary>映像虚拟大小（virtual_size，字节）。</summary>
    public long VirtualSizeBytes { get; init; }

    /// <summary>本地映像摘要（digest）。</summary>
    public string Digest { get; init; } = string.Empty;

    /// <summary>远端映像摘要（remote_digest）。</summary>
    public string RemoteDigest { get; init; } = string.Empty;

    /// <summary>映像描述说明（description）。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>交叉匹配指定容器列表中正在引用本映像的容器数量（支持 repository:tag、默认 latest 与镜像 ID）。</summary>
    public int CountUsedByContainers(IReadOnlyList<DockerContainerItem> containers)
    {
        if (containers.Count == 0)
        {
            return 0;
        }

        var candidateRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repo = (Repository ?? string.Empty).Trim();
        var normalizedRepo = StripDefaultRegistryPrefix(repo);
        if (!string.IsNullOrEmpty(repo))
        {
            if (Tags.Count == 0)
            {
                candidateRefs.Add(repo);
                candidateRefs.Add(normalizedRepo);
            }
            else
            {
                foreach (var tag in Tags)
                {
                    if (string.IsNullOrWhiteSpace(tag)) continue;
                    candidateRefs.Add($"{repo}:{tag}");
                    candidateRefs.Add($"{normalizedRepo}:{tag}");
                    if (string.Equals(tag, "latest", StringComparison.OrdinalIgnoreCase))
                    {
                        candidateRefs.Add(repo);
                        candidateRefs.Add(normalizedRepo);
                    }
                }
            }
        }

        var imageId = (Id ?? string.Empty).Trim();
        var count = 0;
        foreach (var c in containers)
        {
            var cImg = (c.Image ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cImg)) continue;
            var normalizedCImg = StripDefaultRegistryPrefix(cImg);
            if (candidateRefs.Contains(cImg) ||
                candidateRefs.Contains(normalizedCImg) ||
                (!string.IsNullOrEmpty(imageId) &&
                 (string.Equals(cImg, imageId, StringComparison.OrdinalIgnoreCase) ||
                  imageId.StartsWith(cImg, StringComparison.OrdinalIgnoreCase))))
            {
                count++;
            }
        }

        return count;
    }

    private static string StripDefaultRegistryPrefix(string imageRef)
    {
        var s = imageRef.Trim();
        if (s.StartsWith("docker.io/", StringComparison.OrdinalIgnoreCase))
        {
            s = s["docker.io/".Length..];
        }

        if (s.StartsWith("library/", StringComparison.OrdinalIgnoreCase))
        {
            s = s["library/".Length..];
        }

        return s;
    }
}

/// <summary>Docker 网络定义（保留 7 个原位置字段并补充扩展配置）。</summary>
public sealed record DockerNetworkItem(
    string Id,
    string Name,
    string Driver,
    string Subnet,
    string Gateway,
    bool EnableIpv6,
    IReadOnlyList<string> Containers)
{
    /// <summary>IPv4 地址范围。</summary>
    public string IpRange { get; init; } = string.Empty;

    /// <summary>是否禁用伪装（Masquerade）。</summary>
    public bool DisableMasquerade { get; init; }

    /// <summary>IPv6 子网。</summary>
    public string Ipv6Subnet { get; init; } = string.Empty;

    /// <summary>IPv6 网关。</summary>
    public string Ipv6Gateway { get; init; } = string.Empty;

    /// <summary>IPv6 地址范围。</summary>
    public string Ipv6IpRange { get; init; } = string.Empty;
}

/// <summary>创建 Docker 网络请求参数。</summary>
public sealed record DockerNetworkCreateRequest(
    string Name,
    bool EnableIpv6 = false,
    bool DisableMasquerade = false,
    string? Subnet = null,
    string? IpRange = null,
    string? Gateway = null,
    string? Ipv6Subnet = null,
    string? Ipv6IpRange = null,
    string? Ipv6Gateway = null);

/// <summary>Docker Compose 项目只读条目。</summary>
public sealed record DockerProjectItem(string Id, string Name, string Status, string Path);

/// <summary>镜像仓库搜索条目。</summary>
public sealed record DockerRegistrySearchItem(string Name, string Description, int StarCount, bool IsOfficial);

/// <summary>
/// Docker 引擎标准状态文案本地化解析器：
/// 将常见英文状态（Up X months/days/hours/minutes/seconds、健康状态后缀、Exited (N) X ago、Created、Restarting）
/// 映射为结构化资源键文案，未识别的自定义文案原样保留。
/// </summary>
public static partial class ContainerStatusFormatter
{
    [GeneratedRegex(@"^Up\s+(?<dur>.+?)(?:\s+\((?<suffix>[^()]+)\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UpStatusRegex();

    [GeneratedRegex(@"^Exited\s*\((?<code>-?\d+)\)(?:\s+(?<dur>.+?)\s+ago)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExitedStatusRegex();

    [GeneratedRegex(@"^Restarting(?:\s*\((?<code>-?\d+)\))?(?:\s+(?<dur>.+?)\s+ago)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RestartingStatusRegex();

    [GeneratedRegex(@"^(?<num>\d+)\s+(?<unit>seconds?|minutes?|hours?|days?|weeks?|months?|years?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumericDurationRegex();

    public static string FormatStatusText(
        string? rawStatus,
        Func<string, string> getString,
        Func<string, object[], string> format)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return string.Empty;
        }

        var trimmed = rawStatus.Trim();

        if (string.Equals(trimmed, "Created", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerStatusCreated");
        }

        if (string.Equals(trimmed, "Dead", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerStatusDead");
        }

        if (string.Equals(trimmed, "Removal In Progress", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerStatusRemoving");
        }

        var upMatch = UpStatusRegex().Match(trimmed);
        if (upMatch.Success)
        {
            var rawDuration = upMatch.Groups["dur"].Value.Trim();
            var localizedDuration = LocalizeDuration(rawDuration, getString, format);
            if (localizedDuration is not null)
            {
                var upBase = format("ContainerUptimeUpFormat", [localizedDuration]);
                var suffixGroup = upMatch.Groups["suffix"];
                if (suffixGroup.Success)
                {
                    var localizedSuffix = LocalizeStatusSuffix(suffixGroup.Value.Trim(), getString);
                    return format("ContainerUptimeWithSuffixFormat", [upBase, localizedSuffix]);
                }

                return upBase;
            }
        }

        var exitedMatch = ExitedStatusRegex().Match(trimmed);
        if (exitedMatch.Success)
        {
            var code = exitedMatch.Groups["code"].Value;
            var durGroup = exitedMatch.Groups["dur"];
            if (durGroup.Success)
            {
                var localizedDuration = LocalizeDuration(durGroup.Value.Trim(), getString, format);
                if (localizedDuration is not null)
                {
                    return format("ContainerStatusExitedAgoFormat", [code, localizedDuration]);
                }
            }

            return format("ContainerStatusExitedFormat", [code]);
        }

        var restartingMatch = RestartingStatusRegex().Match(trimmed);
        if (restartingMatch.Success)
        {
            var codeGroup = restartingMatch.Groups["code"];
            var durGroup = restartingMatch.Groups["dur"];
            if (codeGroup.Success && durGroup.Success)
            {
                var localizedDuration = LocalizeDuration(durGroup.Value.Trim(), getString, format);
                if (localizedDuration is not null)
                {
                    return format("ContainerStatusRestartingAgoFormat", [codeGroup.Value, localizedDuration]);
                }
            }

            return getString("ContainerStateRestarting");
        }

        return trimmed;
    }

    private static string? LocalizeDuration(
        string rawDuration,
        Func<string, string> getString,
        Func<string, object[], string> format)
    {
        var normalized = rawDuration.Trim();
        if (string.Equals(normalized, "Less than a second", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerDurationLessThanSecond");
        }

        if (string.Equals(normalized, "About a minute", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "a minute", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerDurationAboutMinute");
        }

        if (string.Equals(normalized, "About an hour", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "an hour", StringComparison.OrdinalIgnoreCase))
        {
            return getString("ContainerDurationAboutHour");
        }

        var numMatch = NumericDurationRegex().Match(normalized);
        if (!numMatch.Success ||
            !int.TryParse(numMatch.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
        {
            return null;
        }

        var unit = numMatch.Groups["unit"].Value.ToLowerInvariant();
        var key = unit switch
        {
            "second" or "seconds" => "ContainerDurationSeconds",
            "minute" or "minutes" => "ContainerDurationMinutes",
            "hour" or "hours" => "ContainerDurationHours",
            "day" or "days" => "ContainerDurationDays",
            "week" or "weeks" => "ContainerDurationWeeks",
            "month" or "months" => "ContainerDurationMonths",
            "year" or "years" => "ContainerDurationYears",
            _ => null,
        };

        return key is null ? null : format(key, [count]);
    }

    private static string LocalizeStatusSuffix(string rawSuffix, Func<string, string> getString)
    {
        var normalized = rawSuffix.Trim().ToLowerInvariant();
        return normalized switch
        {
            "healthy" => getString("ContainerHealthHealthy"),
            "unhealthy" => getString("ContainerHealthUnhealthy"),
            "starting" or "health: starting" => getString("ContainerHealthStarting"),
            "paused" => getString("ContainerStatePaused"),
            _ => rawSuffix.Trim(),
        };
    }
}

/// <summary>Container Manager 领域仓储接口。</summary>
public interface IContainerRepository
{
    Task<IReadOnlyList<DockerContainerItem>> ListContainersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>按能力门控并发读取运行中容器的实时 CPU 与内存占用（不支持或失败时静默降级）。</summary>
    Task<IReadOnlyDictionary<string, DockerContainerResourceStats>> GetContainersResourceStatsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<DockerContainerItem> containers, CancellationToken ct = default);

    /// <summary>读取指定容器详情（端口、环境变量、挂载卷、网络、重启策略与资源摘要）。</summary>
    Task<DockerContainerDetails> GetContainerDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerId, CancellationToken ct = default);

    /// <summary>读取指定容器日志（优先 SYNO.Docker.Container.Log，不可用时回退 SYNO.Docker.Log 过滤）。</summary>
    Task<IReadOnlyList<DockerLogEntry>> GetContainerLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerId, int limit = 200, CancellationToken ct = default);

    /// <summary>读取 Container Manager 套件事件日志（SYNO.Docker.Log v1，含 action=load 完整必填参数）。</summary>
    Task<IReadOnlyList<DockerLogEntry>> ListEventLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int limit = 200, int offset = 0, string logLevel = "", string filterContent = "",
        long dateFrom = 0, long dateTo = 0, CancellationToken ct = default);

    Task<MutationResult> ControlContainerAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerName, string action, CancellationToken ct = default);

    Task<MutationResult> DeleteContainerAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string containerName, CancellationToken ct = default);

    Task<IReadOnlyList<DockerImageItem>> ListImagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<DockerRegistrySearchItem>> SearchRegistryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string query, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListRegistryTagsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, CancellationToken ct = default);

    Task<MutationResult> PullImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, string tag, CancellationToken ct = default);

    Task<MutationResult> DeleteImageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string repository, string tag, string? imageId = null, CancellationToken ct = default);

    Task<IReadOnlyList<DockerNetworkItem>> ListNetworksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    /// <summary>创建 Docker 网络并回读确认。</summary>
    Task<MutationResult> CreateNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DockerNetworkCreateRequest request, CancellationToken ct = default);

    /// <summary>按名称删除 Docker 网络并回读确认。</summary>
    Task<MutationResult> DeleteNetworkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string networkName, CancellationToken ct = default);

    Task<IReadOnlyList<DockerProjectItem>> ListProjectsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);
}
