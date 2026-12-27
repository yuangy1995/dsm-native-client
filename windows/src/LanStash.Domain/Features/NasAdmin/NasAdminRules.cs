using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace LanStash.Domain.Features.NasAdmin;

/// <summary>DDNS 状态语义枚举（严格对齐 macOS 1.0.20 formattedDDNSStatus，供界面中英文本地化渲染）。</summary>
public enum DdnsStatusKind
{
    Unknown,
    Normal,
    Updating,
    Disabled,
    AuthError,
    NetworkError,
    HostnameError,
    Error,
}

/// <summary>DDNS 原始状态码分类器，绝不返回硬编码英文展示文案。</summary>
public static class DdnsStatusClassifier
{
    public static DdnsStatusKind Classify(string? rawStatus)
    {
        var trimmed = rawStatus?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return DdnsStatusKind.Unknown;
        }

        var token = trimmed.ToLowerInvariant();
        return token switch
        {
            "service_ddns_normal" or "normal" => DdnsStatusKind.Normal,
            "service_ddns_loading" or "loading" or "updating" => DdnsStatusKind.Updating,
            "service_ddns_disabled" or "disabled" => DdnsStatusKind.Disabled,
            "error" => DdnsStatusKind.Error,
            _ when token.StartsWith("service_ddns_", StringComparison.Ordinal) => ClassifyPrefixedToken(token),
            _ => DdnsStatusKind.Unknown,
        };
    }

    private static DdnsStatusKind ClassifyPrefixedToken(string token)
    {
        if (token.Contains("auth", StringComparison.Ordinal))
        {
            return DdnsStatusKind.AuthError;
        }

        if (token.Contains("connect", StringComparison.Ordinal) ||
            token.Contains("network", StringComparison.Ordinal) ||
            token.Contains("timeout", StringComparison.Ordinal) ||
            token.Contains("resolve", StringComparison.Ordinal))
        {
            return DdnsStatusKind.NetworkError;
        }

        if (token.Contains("host", StringComparison.Ordinal) ||
            token.Contains("fqdn", StringComparison.Ordinal))
        {
            return DdnsStatusKind.HostnameError;
        }

        if (token.Contains("error", StringComparison.Ordinal) ||
            token.Contains("fail", StringComparison.Ordinal))
        {
            return DdnsStatusKind.Error;
        }

        return DdnsStatusKind.Unknown;
    }
}

/// <summary>
/// 物理/虚拟网口配置校验规则（移植 cc30b2e3：同时允许 eth* 与 Open vSwitch 的 ovs_eth* 网卡标识）。
/// </summary>
public static class NasEthernetSettingsRules
{
    public static bool SafeId(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        (id.StartsWith("eth", StringComparison.Ordinal) || id.StartsWith("ovs_eth", StringComparison.Ordinal)) &&
        id.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    public static bool IsComplete(NasEthernetInterface value) =>
        SafeId(value.Id) &&
        value.IsDefaultGateway is not null &&
        value.VlanEnabled is not null &&
        value.Mtu is >= 576 and <= 9000 &&
        (value.VlanEnabled != true || value.VlanId is >= 1 and <= 4094) &&
        (value.DhcpEnabled ||
         (value.IpAddress is not null &&
          value.SubnetMask is not null &&
          value.Gateway is not null &&
          value.Dns is not null));

    public static bool IsValid(NasEthernetInterface value)
    {
        if (!IsComplete(value))
        {
            return false;
        }

        if (value.DhcpEnabled)
        {
            return true;
        }

        if (!IsValidIpv4(value.IpAddress!) || !IsValidSubnetMask(value.SubnetMask!))
        {
            return false;
        }

        if (value.Gateway!.Length > 0 && !IsValidIpv4(value.Gateway))
        {
            return false;
        }

        return value.Dns!
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .All(IsValidIpv4);
    }

    public static bool IsValidIpv4(string value) =>
        value.Split('.').Length == 4 &&
        IPAddress.TryParse(value, out var address) &&
        address.AddressFamily == AddressFamily.InterNetwork &&
        string.Equals(address.ToString(), value, StringComparison.Ordinal);

    private static bool IsValidSubnetMask(string value)
    {
        if (!IsValidIpv4(value))
        {
            return false;
        }

        uint mask = 0;
        foreach (var part in IPAddress.Parse(value).GetAddressBytes())
        {
            mask = (mask << 8) | part;
        }

        var inverse = ~mask;
        return mask != 0 && (inverse & (inverse + 1)) == 0;
    }
}

/// <summary>NAS 账号与群组安全守卫规则，防止误删当前登录账号及系统保留账号/群组。</summary>
public static class NasAccountRules
{
    public static bool IsReservedUser(string? username) =>
        !string.IsNullOrWhiteSpace(username) &&
        username.Trim().ToLowerInvariant() is "root" or "admin" or "guest" or "http" or "synopkg";

    public static bool IsReservedGroup(string? groupName) =>
        !string.IsNullOrWhiteSpace(groupName) &&
        groupName.Trim().ToLowerInvariant() is "administrators" or "users" or "http";

    public static bool CanDeleteUser(string? targetUsername, string? currentUsername)
    {
        if (string.IsNullOrWhiteSpace(targetUsername) || IsReservedUser(targetUsername))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(currentUsername) &&
            string.Equals(targetUsername.Trim(), currentUsername.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool CanDeleteGroup(string? groupName) =>
        !string.IsNullOrWhiteSpace(groupName) && !IsReservedGroup(groupName);
}

/// <summary>NAS 健康与设备状态分类枚举（涵盖 DSM 7.2.1 status_level_* 内部键）。</summary>
public enum NasHealthStatusKind
{
    Unknown,
    Normal,
    Connected,
    Warning,
    Critical,
    Stopped,
    NotSupported,
}

/// <summary>DSM 健康/连接/存储状态原始键分类器（零硬编码展示文本，仅返回语义枚举与本地化键）。</summary>
public static class NasHealthStatusClassifier
{
    public static NasHealthStatusKind Classify(string? raw)
    {
        var token = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(token))
        {
            return NasHealthStatusKind.Unknown;
        }

        if (token.StartsWith("status_level_", StringComparison.Ordinal))
        {
            token = token["status_level_".Length..];
        }

        return token switch
        {
            "normal" or "healthy" or "ok" or "pass" or "passed" or "ready" or "online" or "running" or "active" => NasHealthStatusKind.Normal,
            "connected" => NasHealthStatusKind.Connected,
            "warning" or "degraded" or "attention" => NasHealthStatusKind.Warning,
            "danger" or "critical" or "crashed" or "failing" or "error" or "failed" or "abnormal" => NasHealthStatusKind.Critical,
            "stopped" or "offline" or "inactive" or "disconnected" => NasHealthStatusKind.Stopped,
            "not_supported" or "unsupported" => NasHealthStatusKind.NotSupported,
            _ => NasHealthStatusKind.Unknown,
        };
    }

    public static string? GetLocalizationKey(NasHealthStatusKind kind) => kind switch
    {
        NasHealthStatusKind.Normal => "AdminHealthNormal",
        NasHealthStatusKind.Connected => "SidebarConnectedLabel.Text",
        NasHealthStatusKind.Warning => "AdminHealthWarning",
        NasHealthStatusKind.Critical => "AdminHealthError",
        NasHealthStatusKind.Stopped => "StatusStopped",
        NasHealthStatusKind.NotSupported => "AdminHealthNotSupported",
        _ => null,
    };
}

/// <summary>DSM 存储 RAID 类型、硬盘分配角色与盘位标题解析规则。</summary>
public static class NasStorageDisplayRules
{
    /// <summary>将 DSM 原始 RAID 类型键映射为本地化资源键与回退文本。</summary>
    public static (string ResourceKey, string? RawFallback) ClassifyRaidType(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return ("AdminUnknownValue", null);
        }

        return trimmed.ToLowerInvariant() switch
        {
            "shr_with_1_disk_protect" or "shr_1" or "shr1" or "shr" => ("AdminRaidShr1", null),
            "shr_with_2_disk_protect" or "shr_2" or "shr2" => ("AdminRaidShr2", null),
            "shr_without_disk_protect" or "shr_0" => ("AdminRaidShrNoProtect", null),
            "raid_0" or "raid0" => ("AdminRaid0", null),
            "raid_1" or "raid1" => ("AdminRaid1", null),
            "raid_5" or "raid5" => ("AdminRaid5", null),
            "raid_6" or "raid6" => ("AdminRaid6", null),
            "raid_10" or "raid10" => ("AdminRaid10", null),
            "raid_f1" or "f1" => ("AdminRaidF1", null),
            "basic" or "single" => ("AdminRaidBasic", null),
            "jbod" => ("AdminRaidJbod", null),
            _ => (string.Empty, trimmed),
        };
    }

    /// <summary>将 DSM 硬盘分配用途（如 reuse_1、pool_1、spare、cache、not_initialized）映射为本地化键与参数。</summary>
    public static (string ResourceKey, string? FormatArg, string? RawFallback) ClassifyDiskAllocation(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return (string.Empty, null, null);
        }

        var lower = trimmed.ToLowerInvariant();
        if (TryExtractTrailingPositiveNumber(lower, "reuse_", out var poolNum) ||
            TryExtractTrailingPositiveNumber(lower, "pool_", out poolNum) ||
            TryExtractTrailingPositiveNumber(lower, "storage_pool_", out poolNum))
        {
            return ("AdminDiskAllocationPoolFormat", poolNum.ToString(CultureInfo.InvariantCulture), null);
        }

        if (TryExtractTrailingPositiveNumber(lower, "ssdcache_", out var cacheNum) ||
            TryExtractTrailingPositiveNumber(lower, "cache_", out cacheNum))
        {
            return ("AdminDiskAllocationCacheNumberFormat", cacheNum.ToString(CultureInfo.InvariantCulture), null);
        }

        return lower switch
        {
            "spare" or "hot_spare" or "global_spare" => ("AdminDiskAllocationSpare", null, null),
            "cache" or "ssd_cache" or "ssdcache" => ("AdminDiskAllocationCache", null, null),
            "not_initialized" or "unused" or "unallocated" or "free" or "none" => ("AdminDiskAllocationUnallocated", null, null),
            "system" => ("AdminDiskAllocationSystem", null, null),
            _ => (string.Empty, null, trimmed),
        };
    }

    /// <summary>
    /// 解析硬盘主标题：优先采用盘位编号（BayNumber / Drive N）而非机箱型号 container.str（例如 DS418play）。
    /// </summary>
    public static (int? BayNumber, string? FallbackTitle) ResolveDriveBayDisplay(NasDiskItem disk, string? nasModel = null)
    {
        var name = (disk.Name ?? string.Empty).Trim();
        var location = (disk.Location ?? string.Empty).Trim();
        var modelTrim = (nasModel ?? string.Empty).Trim();

        // M.2 / NVMe 专用槽位名称（如 "M.2 Drive 1"）直接保留槽位说明。
        if (!string.IsNullOrEmpty(name) &&
            (name.Contains("M.2", StringComparison.OrdinalIgnoreCase) ||
             name.Contains("NVMe", StringComparison.OrdinalIgnoreCase)))
        {
            return (null, name);
        }

        if (disk.BayNumber is > 0)
        {
            return (disk.BayNumber.Value, null);
        }

        if (TryParseDriveLabelNumber(name, out var parsedBay))
        {
            return (parsedBay, null);
        }

        if (!string.IsNullOrEmpty(name) &&
            (string.IsNullOrEmpty(modelTrim) || !string.Equals(name, modelTrim, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, name);
        }

        if (!string.IsNullOrEmpty(location) &&
            (string.IsNullOrEmpty(modelTrim) || !string.Equals(location, modelTrim, StringComparison.OrdinalIgnoreCase)))
        {
            if (TryParseDriveLabelNumber(location, out var locBay))
            {
                return (locBay, null);
            }

            return (null, location);
        }

        return (null, disk.Id);
    }

    private static bool TryExtractTrailingPositiveNumber(string token, string prefix, out int number)
    {
        number = 0;
        if (!token.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = token[prefix.Length..];
        return suffix.Length > 0 &&
               int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
               number > 0;
    }

    private static bool TryParseDriveLabelNumber(string text, out int number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        ReadOnlySpan<string> prefixes = ["Drive ", "Disk ", "\u786c\u76d8 ", "\u786c\u789f "];
        foreach (var prefix in prefixes)
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = text[prefix.Length..].Trim();
                if (int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>DSM 系统时间（英文 ctime）、时区秒偏移与原始运行时长格式化工具。</summary>
public static class NasTimeFormatRules
{
    private static readonly string[] DsmDateFormats =
    [
        "ddd MMM d HH:mm:ss yyyy",
        "ddd MMM  d HH:mm:ss yyyy",
        "ddd MMM dd HH:mm:ss yyyy",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy/MM/dd HH:mm:ss",
        "yyyy-MM-dd HH:mm",
        "yyyy/MM/dd HH:mm",
    ];

    /// <summary>将 DSM 英文 ctime（如 `Sun Dec 27 01:14:31 2026`）规范为 `yyyy-MM-dd HH:mm:ss`。</summary>
    public static string FormatDsmDateTime(string? rawTime, long? unixTimestamp = null)
    {
        var trimmed = (rawTime ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            // 折叠 POSIX ctime 单日双空格，确保稳定解析。
            var normalized = string.Join(' ', trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (DateTime.TryParseExact(
                    normalized,
                    DsmDateFormats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces,
                    out var parsed))
            {
                return parsed.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }

            if (DateTimeOffset.TryParse(
                    trimmed,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces,
                    out var dto))
            {
                return dto.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
        }

        if (unixTimestamp is > 0)
        {
            var seconds = unixTimestamp.Value > 10_000_000_000L ? unixTimestamp.Value / 1000L : unixTimestamp.Value;
            seconds = Math.Clamp(seconds, -62135596800L, 253402300799L);
            return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return trimmed;
    }

    /// <summary>将时区秒偏移（如 `28800` / `-18000`）格式化为 `UTC+08:00` / `UTC-05:00`。</summary>
    public static string FormatTimezoneOffset(string? rawOffset)
    {
        var trimmed = (rawOffset ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        if (trimmed.StartsWith("UTC", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("GMT", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var totalSeconds))
        {
            var sign = totalSeconds >= 0 ? "+" : "-";
            var absMinutes = Math.Abs(totalSeconds) / 60;
            var hours = absMinutes / 60;
            var minutes = absMinutes % 60;
            return string.Create(CultureInfo.InvariantCulture, $"UTC{sign}{hours:D2}:{minutes:D2}");
        }

        return trimmed;
    }

    /// <summary>解析 DSM 原始运行时长（如 `1561:44:51` 或 `5 days, 02:15:00`）为 (Days, Hours, Minutes)。</summary>
    public static (int Days, int Hours, int Minutes)? TryParseDsmUptime(string? rawUptime)
    {
        var trimmed = (rawUptime ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var extraDays = 0;
        var timePart = trimmed;
        var commaIndex = trimmed.IndexOf(',');
        if (commaIndex > 0)
        {
            var dayPrefix = trimmed[..commaIndex].Trim();
            var firstToken = dayPrefix.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (int.TryParse(firstToken, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedDays))
            {
                extraDays = parsedDays;
                timePart = trimmed[(commaIndex + 1)..].Trim();
            }
        }

        var parts = timePart.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length >= 2 &&
            int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var rawHours) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) &&
            minutes is >= 0 and < 60)
        {
            var totalDays = extraDays + (rawHours / 24);
            var remHours = rawHours % 24;
            return (totalDays, remHours, minutes);
        }

        if (long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var totalSeconds) && totalSeconds >= 0)
        {
            var totalMins = (int)(totalSeconds / 60);
            var days = totalMins / (24 * 60);
            var hours = (totalMins % (24 * 60)) / 60;
            var mins = totalMins % 60;
            return (days, hours, mins);
        }

        return null;
    }
}

/// <summary>DSM 计划任务类型、内部动作占位符与下次触发令牌（如 event_script / bootup / #schedule:power_on#）分类器。</summary>
public static class NasTaskDisplayRules
{
    public static (string ResourceKey, string? RawFallback) ClassifyTaskType(string? rawType)
    {
        var trimmed = (rawType ?? string.Empty).Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "script" or "custom" => ("AdminTaskTypeScript", null),
            "event_script" or "triggered" or "event" => ("AdminTaskTypeEvent", null),
            "power" or "shutdown" or "reboot" => ("AdminTaskTypePower", null),
            "recycle" => ("AdminTaskTypeRecycle", null),
            "beep" => ("AdminTaskTypeBeep", null),
            "service" => ("AdminTaskTypeService", null),
            "" => ("AdminTaskTypeGeneric", null),
            _ => (string.Empty, trimmed),
        };
    }

    public static (string ResourceKey, string? RawFallback) ClassifyTaskAction(string? rawAction)
    {
        var trimmed = (rawAction ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return ("AdminTaskActionDefault", null);
        }

        var token = trimmed.ToLowerInvariant();
        if (token is "user-defined script" or "user defined script" or "#schedule:user_defined_script#" or "#schedule:script#")
        {
            return ("AdminTaskTypeScript", null);
        }

        if (token is "#schedule:power_on#" or "power_on" or "poweron" or "power on" or "startup")
        {
            return ("AdminPowerActionStartup", null);
        }

        if (token is "#schedule:power_off#" or "power_off" or "poweroff" or "power off" or "shutdown")
        {
            return ("AdminPowerActionShutdown", null);
        }

        if (token is "#schedule:reboot#" or "reboot")
        {
            return ("AdminTaskActionReboot", null);
        }

        if (token is "#schedule:service_start#" or "service_start" or "start service")
        {
            return ("AdminTaskActionServiceStart", null);
        }

        if (token is "#schedule:service_stop#" or "service_stop" or "stop service")
        {
            return ("AdminTaskActionServiceStop", null);
        }

        if (token is "#schedule:beep#" or "#schedule:beep_off#" or "#beep#" or "beep control")
        {
            return ("AdminTaskTypeBeep", null);
        }

        if (token is "#schedule:recycle#" or "#schedule:empty_recycle_bin#" or "#recycle#" or "empty recycle bin" or "recycle bin")
        {
            return ("AdminTaskTypeRecycle", null);
        }

        if (trimmed.StartsWith('#') && trimmed.EndsWith('#'))
        {
            return ("AdminTaskActionDefault", null);
        }

        var display = trimmed.Length > 72 ? trimmed[..72] + "…" : trimmed;
        return (string.Empty, display);
    }

    /// <summary>将 DSM 计划任务 next_trigger_time 中的事件令牌（bootup/shutdown/never）映射为本地化键，时间字符串原样透传。</summary>
    public static (string ResourceKey, string? RawFallback) ClassifyNextTrigger(string? rawTrigger)
    {
        var trimmed = (rawTrigger ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return (string.Empty, null);
        }

        return trimmed.ToLowerInvariant() switch
        {
            "bootup" or "boot_up" or "boot-up" or "startup" => ("AdminTaskTriggerBootup", null),
            "shutdown" or "poweroff" or "power_off" => ("AdminTaskTriggerShutdown", null),
            "never" or "none" or "-" or "n/a" => ("AdminTaskTriggerNever", null),
            _ => (string.Empty, trimmed),
        };
    }
}
