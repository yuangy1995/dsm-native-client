using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.NasAdmin;

/// <summary>
/// NAS 系统监控、存储/SMART、日志、连接、外接存储、共享矩阵、进程与电源控制仓储，
/// 严格遵循 docs/api/reference/system-management.md 与 docs/api/reference/storage.md。
/// </summary>
public sealed partial class DsmNasAdminRepository(Func<NasProfile, DsmApiClient> clientFactory) : INasAdminRepository
{
    public async Task<NasSystemOverview> GetSystemOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.System", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "info", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseSystemOverview(data);
    }

    /// <summary>解析 SYNO.Core.System.info v3 完整系统硬件与固件响应（序列号仅驻留内存，绝不写入日志）。</summary>
    internal static NasSystemOverview ParseSystemOverview(JsonElement data)
    {
        var usbDevices = ParseAttachedDevices(data, "usb_dev");
        var sataDevices = ParseAttachedDevices(data, "sata_dev");

        return new NasSystemOverview(
            Model: DsmServiceJson.ReadString(data, "model") ?? string.Empty,
            FirmwareVersion: DsmServiceJson.ReadString(data, "firmware_ver") ?? string.Empty,
            CpuCores: (int)DsmServiceJson.ReadLong(data, "cpu_cores"),
            RamSizeMb: DsmServiceJson.ReadLong(data, "ram_size"),
            SystemTemperature: (int)DsmServiceJson.ReadLong(data, "sys_temp"),
            TemperatureWarning: DsmServiceJson.ReadBool(data, "temperature_warning", "sys_tempwarn"),
            UptimeText: DsmServiceJson.ReadString(data, "up_time") ?? string.Empty,
            TimeZone: DsmServiceJson.ReadString(data, "time_zone") ?? string.Empty)
        {
            SerialNumber = DsmServiceJson.ReadString(data, "serial") ?? string.Empty,
            FirmwareDate = DsmServiceJson.ReadString(data, "firmware_date") ?? string.Empty,
            CpuVendor = DsmServiceJson.ReadString(data, "cpu_vendor") ?? string.Empty,
            CpuFamily = DsmServiceJson.ReadString(data, "cpu_family") ?? string.Empty,
            CpuSeries = DsmServiceJson.ReadString(data, "cpu_series") ?? string.Empty,
            CpuClockSpeedMhz = Math.Max(0, DsmServiceJson.ReadInt(data, "cpu_clock_speed")),
            SystemTime = DsmServiceJson.ReadString(data, "time") ?? string.Empty,
            TimeZoneDescription = DsmServiceJson.ReadString(data, "time_zone_desc") ?? string.Empty,
            UsbDevices = usbDevices,
            SataDevices = sataDevices,
        };
    }

    public async Task<NasSystemHealthSnapshot> GetSystemHealthAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var hostname = string.Empty;
        var healthType = string.Empty;
        var healthDesc = string.Empty;
        var uptime = string.Empty;
        var interfaces = new List<string>();
        var isCrashed = false;
        var upgradeReady = false;
        var extNicIncompatible = false;
        var needsReboot = false;
        int? fanSpeedMode = null;

        using var client = clientFactory(profile);

        // 各项健康与状态接口均按能力尽力读取，单接口不可用时自动降级，绝不阻断总览页。
        if (capabilities.TryFind("SYNO.Core.System.SystemHealth", out var healthCap) && healthCap.SupportsVersion(1))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, healthCap.Path, healthCap.Name, "get", 1, healthCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                hostname = DsmServiceJson.ReadString(d, "hostname") ?? string.Empty;
                uptime = DsmServiceJson.ReadString(d, "uptime") ?? string.Empty;
                if (d.TryGetProperty("rule", out var rule) && rule.ValueKind == JsonValueKind.Object)
                {
                    healthType = DsmServiceJson.ReadString(rule, "type", "priority") ?? string.Empty;
                    healthDesc = DsmServiceJson.ReadString(rule, "description") ?? string.Empty;
                }

                if (DsmServiceJson.TryGetArray(d, out var ifArr, "interfaces"))
                {
                    foreach (var item in ifArr.EnumerateArray())
                    {
                        var text = item.ValueKind == JsonValueKind.String
                            ? item.GetString()
                            : DsmServiceJson.ReadString(item, "id", "ifname", "name", "ip");
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            interfaces.Add(text.Trim());
                        }
                    }
                }
            }
            catch
            {
                // SystemHealth 不可用时保持降级。
            }
        }

        if (capabilities.TryFind("SYNO.Core.System.Status", out var statusCap) && statusCap.SupportsVersion(1))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, statusCap.Path, statusCap.Name, "get", 1, statusCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                isCrashed = DsmServiceJson.ReadBool(d, "is_system_crashed");
                upgradeReady = DsmServiceJson.ReadBool(d, "upgrade_ready");
                extNicIncompatible = DsmServiceJson.ReadBool(d, "ext_nic_is_incompatible");
            }
            catch
            {
                // System.Status 不可用时保持降级。
            }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.NeedReboot", out var rebootCap) && rebootCap.SupportsVersion(1))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, rebootCap.Path, rebootCap.Name, "get", 1, rebootCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                needsReboot = DsmServiceJson.ReadBool(d, "need_reboot");
            }
            catch
            {
                // NeedReboot 不可用时保持降级。
            }
        }

        if (capabilities.TryFind("SYNO.Core.Hardware.FanSpeed", out var fanCap) && fanCap.SupportsVersion(1))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, fanCap.Path, fanCap.Name, "get", 1, fanCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                fanSpeedMode = ParseFanSpeedMode(d);
            }
            catch
            {
                // FanSpeed 不可用时保持降级。
            }
        }

        return new NasSystemHealthSnapshot(
            Hostname: hostname,
            HealthType: healthType,
            HealthDescription: healthDesc,
            Uptime: uptime,
            IsSystemCrashed: isCrashed,
            UpgradeReady: upgradeReady,
            ExternalNicIncompatible: extNicIncompatible,
            NeedsReboot: needsReboot,
            FanSpeedMode: fanSpeedMode,
            HealthInterfaces: interfaces);
    }

    public async Task<IReadOnlyList<NasServicePortItem>> ListServicePortsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.Service.PortInfo", out var cap) || !cap.SupportsVersion(1))
        {
            return [];
        }

        try
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "load", 1, cap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);

            return ParseServicePorts(data);
        }
        catch
        {
            return [];
        }
    }

    internal static IReadOnlyList<NasServicePortItem> ParseServicePorts(JsonElement data)
    {
        var list = new List<NasServicePortItem>();
        JsonElement arr;
        if (data.ValueKind == JsonValueKind.Array)
        {
            arr = data;
        }
        else if (!DsmServiceJson.TryGetArray(data, out arr, "port_info", "services", "items"))
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var serviceName = DsmServiceJson.ReadString(item, "service", "service_id", "app_name", "name", "id") ?? string.Empty;
            var displayName = DsmServiceJson.ReadString(item, "display_name", "title", "desc", "app_name", "service", "name") ?? serviceName;
            var (ports, embeddedProto) = ReadPortsAndProtocol(item);
            var protocol = NormalizePortProtocol(DsmServiceJson.ReadString(item, "protocol", "proto", "port_protocol") ?? embeddedProto);
            var direction = DsmServiceJson.ReadString(item, "direction", "type") ?? string.Empty;

            if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(ports))
            {
                continue;
            }

            list.Add(new NasServicePortItem(
                ServiceName: serviceName,
                DisplayName: displayName,
                Protocol: protocol,
                Ports: ports,
                Direction: direction));
        }

        return list;
    }

    /// <summary>
    /// 统一解析 SYNO.Core.Hardware.FanSpeed.get 响应：
    /// 真实 DSM 7.2.1 返回 {"cool_fan":"yes","fan_type":11,"dual_fan_speed":"quietfan"}（fan_type 为支持位掩码而非当前档位），
    /// 同时兼容历史或测试中的 1/2/3 数值编码（1=全速，2=低温，3=静音）。
    /// </summary>
    internal static int? ParseFanSpeedMode(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var rawMode = DsmServiceJson.ReadString(data, "dual_fan_speed", "mode");
        if (!string.IsNullOrWhiteSpace(rawMode))
        {
            var token = rawMode.Trim().ToLowerInvariant();
            var mapped = token switch
            {
                "fullfan" or "highfan" or "full" or "high" or "1" => 1,
                "coolfan" or "cool" or "2" => 2,
                "quietfan" or "lowfan" or "quietstopfan" or "quiet" or "low" or "3" => 3,
                _ => (int?)null,
            };
            if (mapped is not null)
            {
                return mapped;
            }
        }

        // 仅当未提供 dual_fan_speed 字符串时，兼容 1..3 整型档位（绝不将 bitmask 11/15 误判为档位）。
        foreach (var key in new[] { "dual_fan_speed", "cool_fan", "fan_type" })
        {
            var num = DsmServiceJson.ReadNullableInt(data, key);
            if (num is >= 1 and <= 3)
            {
                return num;
            }
        }

        return null;
    }

    public async Task<NasUtilizationSnapshot> GetUtilizationAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.System.Utilization", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "current"),
                ["resource"] = DsmServiceJson.EncodeString(cap.RequestFormat, "all"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseUtilizationSnapshot(data);
    }

    /// <summary>解析 SYNO.Core.System.Utilization.get(resource="all") 完整实时性能指标。</summary>
    internal static NasUtilizationSnapshot ParseUtilizationSnapshot(JsonElement data)
    {
        var cpuUser = 0;
        var cpuSys = 0;
        var cpuOther = 0;
        double? load1 = null;
        double? load5 = null;
        double? load15 = null;

        if (data.TryGetProperty("cpu", out var cpu) && cpu.ValueKind == JsonValueKind.Object)
        {
            cpuUser = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(cpu, "user_load")), 0, 100);
            cpuSys = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(cpu, "system_load")), 0, 100);
            cpuOther = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(cpu, "other_load")), 0, 100);
            load1 = ParseDsmLoadAverage(cpu, "1min_load");
            load5 = ParseDsmLoadAverage(cpu, "5min_load");
            load15 = ParseDsmLoadAverage(cpu, "15min_load");
        }

        var cpuTotal = Math.Clamp(cpuUser + cpuSys + cpuOther, 0, 100);

        var memPercent = 0;
        var swapPercent = 0;
        long? totalRealKb = null;
        long? availRealKb = null;
        long? cachedKb = null;
        long? bufferKb = null;
        long? totalSwapKb = null;
        long? availSwapKb = null;

        if (data.TryGetProperty("memory", out var mem) && mem.ValueKind == JsonValueKind.Object)
        {
            memPercent = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(mem, "real_usage")), 0, 100);
            swapPercent = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(mem, "swap_usage")), 0, 100);
            totalRealKb = DsmServiceJson.ReadNullableLong(mem, "total_real");
            availRealKb = DsmServiceJson.ReadNullableLong(mem, "avail_real");
            cachedKb = DsmServiceJson.ReadNullableLong(mem, "cached");
            bufferKb = DsmServiceJson.ReadNullableLong(mem, "buffer");
            totalSwapKb = DsmServiceJson.ReadNullableLong(mem, "total_swap");
            availSwapKb = DsmServiceJson.ReadNullableLong(mem, "avail_swap");
        }

        var netInterfaces = new List<NasNetworkInterfaceThroughput>();
        long rx = 0, tx = 0;
        var foundTotalNet = false;
        if (DsmServiceJson.TryGetArray(data, out var netArr, "network"))
        {
            foreach (var net in netArr.EnumerateArray())
            {
                var dev = DsmServiceJson.ReadString(net, "device");
                if (string.IsNullOrWhiteSpace(dev))
                {
                    continue;
                }

                var devRx = Math.Max(0, DsmServiceJson.ReadLong(net, "rx"));
                var devTx = Math.Max(0, DsmServiceJson.ReadLong(net, "tx"));
                netInterfaces.Add(new NasNetworkInterfaceThroughput(dev, devRx, devTx));

                if (string.Equals(dev, "total", StringComparison.OrdinalIgnoreCase))
                {
                    rx = devRx;
                    tx = devTx;
                    foundTotalNet = true;
                }
            }

            if (!foundTotalNet && netInterfaces.Count > 0)
            {
                rx = netInterfaces.Sum(static n => n.RxBytesPerSec);
                tx = netInterfaces.Sum(static n => n.TxBytesPerSec);
            }
        }

        long diskRead = 0, diskWrite = 0, diskReadIops = 0, diskWriteIops = 0;
        var diskUtil = 0;
        var diskDevices = new List<NasDiskUtilizationItem>();
        if (data.TryGetProperty("disk", out var diskEl) && diskEl.ValueKind == JsonValueKind.Object)
        {
            if (DsmServiceJson.TryGetArray(diskEl, out var totalArr, "total"))
            {
                foreach (var d in totalArr.EnumerateArray())
                {
                    diskRead += Math.Max(0, DsmServiceJson.ReadLong(d, "read_byte"));
                    diskWrite += Math.Max(0, DsmServiceJson.ReadLong(d, "write_byte"));
                    diskReadIops += Math.Max(0, DsmServiceJson.ReadLong(d, "read_access"));
                    diskWriteIops += Math.Max(0, DsmServiceJson.ReadLong(d, "write_access"));
                    diskUtil = Math.Max(diskUtil, Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(d, "utilization")), 0, 100));
                }
            }
            else if (diskEl.TryGetProperty("total", out var totalObj) && totalObj.ValueKind == JsonValueKind.Object)
            {
                diskRead = Math.Max(0, DsmServiceJson.ReadLong(totalObj, "read_byte"));
                diskWrite = Math.Max(0, DsmServiceJson.ReadLong(totalObj, "write_byte"));
                diskReadIops = Math.Max(0, DsmServiceJson.ReadLong(totalObj, "read_access"));
                diskWriteIops = Math.Max(0, DsmServiceJson.ReadLong(totalObj, "write_access"));
                diskUtil = Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(totalObj, "utilization")), 0, 100);
            }

            if (DsmServiceJson.TryGetArray(diskEl, out var perDiskArr, "disk"))
            {
                foreach (var item in perDiskArr.EnumerateArray())
                {
                    var dev = DsmServiceJson.ReadString(item, "device");
                    if (string.IsNullOrWhiteSpace(dev)) continue;
                    diskDevices.Add(new NasDiskUtilizationItem(
                        Device: dev,
                        DisplayName: DsmServiceJson.ReadString(item, "display_name") ?? dev,
                        ReadBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(item, "read_byte")),
                        WriteBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(item, "write_byte")),
                        ReadIops: Math.Max(0, DsmServiceJson.ReadLong(item, "read_access")),
                        WriteIops: Math.Max(0, DsmServiceJson.ReadLong(item, "write_access")),
                        UtilizationPercent: Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(item, "utilization")), 0, 100)));
                }
            }
        }

        long spaceRead = 0, spaceWrite = 0, spaceReadIops = 0, spaceWriteIops = 0;
        var spaceVolumes = new List<NasDiskUtilizationItem>();
        if (data.TryGetProperty("space", out var spaceEl) && spaceEl.ValueKind == JsonValueKind.Object)
        {
            if (DsmServiceJson.TryGetArray(spaceEl, out var spaceTotalArr, "total"))
            {
                foreach (var sItem in spaceTotalArr.EnumerateArray())
                {
                    spaceRead += Math.Max(0, DsmServiceJson.ReadLong(sItem, "read_byte"));
                    spaceWrite += Math.Max(0, DsmServiceJson.ReadLong(sItem, "write_byte"));
                    spaceReadIops += Math.Max(0, DsmServiceJson.ReadLong(sItem, "read_access"));
                    spaceWriteIops += Math.Max(0, DsmServiceJson.ReadLong(sItem, "write_access"));
                }
            }
            else if (spaceEl.TryGetProperty("total", out var spaceTotalObj) && spaceTotalObj.ValueKind == JsonValueKind.Object)
            {
                spaceRead = Math.Max(0, DsmServiceJson.ReadLong(spaceTotalObj, "read_byte"));
                spaceWrite = Math.Max(0, DsmServiceJson.ReadLong(spaceTotalObj, "write_byte"));
                spaceReadIops = Math.Max(0, DsmServiceJson.ReadLong(spaceTotalObj, "read_access"));
                spaceWriteIops = Math.Max(0, DsmServiceJson.ReadLong(spaceTotalObj, "write_access"));
            }

            if (DsmServiceJson.TryGetArray(spaceEl, out var volArr, "volume"))
            {
                foreach (var item in volArr.EnumerateArray())
                {
                    var dev = DsmServiceJson.ReadString(item, "device");
                    if (string.IsNullOrWhiteSpace(dev)) continue;
                    spaceVolumes.Add(new NasDiskUtilizationItem(
                        Device: dev,
                        DisplayName: DsmServiceJson.ReadString(item, "display_name") ?? dev,
                        ReadBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(item, "read_byte")),
                        WriteBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(item, "write_byte")),
                        ReadIops: Math.Max(0, DsmServiceJson.ReadLong(item, "read_access")),
                        WriteIops: Math.Max(0, DsmServiceJson.ReadLong(item, "write_access")),
                        UtilizationPercent: Math.Clamp((int)Math.Round(DsmServiceJson.ReadDouble(item, "utilization")), 0, 100)));
                }
            }
        }

        var nfsStats = new List<NasNfsUtilizationItem>();
        if (DsmServiceJson.TryGetArray(data, out var nfsArr, "nfs"))
        {
            foreach (var item in nfsArr.EnumerateArray())
            {
                var dev = DsmServiceJson.ReadString(item, "device") ?? "nfs";
                nfsStats.Add(new NasNfsUtilizationItem(
                    Device: dev,
                    ReadOps: Math.Max(0, DsmServiceJson.ReadLong(item, "read_OPS")),
                    WriteOps: Math.Max(0, DsmServiceJson.ReadLong(item, "write_OPS"))));
            }
        }

        return new NasUtilizationSnapshot(cpuTotal, memPercent, rx, tx)
        {
            DiskReadBytesPerSec = diskRead,
            DiskWriteBytesPerSec = diskWrite,
            CpuUserPercent = cpuUser,
            CpuSystemPercent = cpuSys,
            CpuOtherPercent = cpuOther,
            LoadAverage1Min = load1,
            LoadAverage5Min = load5,
            LoadAverage15Min = load15,
            SwapUsagePercent = swapPercent,
            MemoryTotalRealKb = totalRealKb,
            MemoryAvailableRealKb = availRealKb,
            MemoryCachedKb = cachedKb,
            MemoryBufferKb = bufferKb,
            MemoryTotalSwapKb = totalSwapKb,
            MemoryAvailableSwapKb = availSwapKb,
            NetworkInterfaces = netInterfaces,
            DiskUtilizationPercent = diskUtil,
            DiskReadIops = diskReadIops,
            DiskWriteIops = diskWriteIops,
            DiskDevices = diskDevices,
            SpaceReadBytesPerSec = spaceRead,
            SpaceWriteBytesPerSec = spaceWrite,
            SpaceReadIops = spaceReadIops,
            SpaceWriteIops = spaceWriteIops,
            SpaceVolumes = spaceVolumes,
            NfsStats = nfsStats,
        };
    }

    public async Task<NasStorageOverview> GetStorageOverviewAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Storage.CGI.Storage", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "load_info", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseStorageOverview(data);
    }

    internal static NasStorageOverview ParseStorageOverview(JsonElement data)
    {
        var overallStatus = string.Empty;
        if (data.TryGetProperty("overview_data", out var overviewData) && overviewData.ValueKind == JsonValueKind.Object)
        {
            overallStatus = DsmServiceJson.ReadString(overviewData, "status_level") ?? string.Empty;
        }

        int? bayNumber = null;
        if (data.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object)
        {
            if (string.IsNullOrWhiteSpace(overallStatus))
            {
                overallStatus = DsmServiceJson.ReadString(env, "status") ?? string.Empty;
            }

            var parsedBay = DsmServiceJson.ReadNullableInt(env, "bay_number");
            if (parsedBay is > 0)
            {
                bayNumber = parsedBay;
            }
        }

        var detectedPools = ParsePoolIdList(data, "detected_pools");
        var missingPools = ParsePoolIdList(data, "missing_pools");

        var pools = new List<NasStoragePoolItem>();
        if (DsmServiceJson.TryGetArray(data, out var poolArr, "storagePools"))
        {
            foreach (var p in poolArr.EnumerateArray())
            {
                long total = 0, used = 0;
                if (p.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Object)
                {
                    total = Math.Max(0, DsmServiceJson.ReadLong(sz, "total"));
                    used = Math.Max(0, DsmServiceJson.ReadLong(sz, "used"));
                }

                var diskIds = ReadStringArray(p, "disks");
                var spareDiskIds = ReadStringArray(p, "spares");

                // DSM 中 data_scrubbing 为对象（{ is_actioning: bool, next_schedule_time?: ... }），同时兼容布尔或扁平回退。
                bool? reportedScrubbing = null;
                long scrubScheduleUnix = 0;
                if (p.TryGetProperty("data_scrubbing", out var scrubProp))
                {
                    if (scrubProp.ValueKind == JsonValueKind.Object)
                    {
                        reportedScrubbing = DsmServiceJson.ReadNullableBool(scrubProp, "is_actioning");
                        scrubScheduleUnix = Math.Max(0, DsmServiceJson.ReadLong(scrubProp, "next_schedule_time"));
                    }
                    else if (scrubProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        reportedScrubbing = scrubProp.GetBoolean();
                    }
                }

                reportedScrubbing ??= DsmServiceJson.ReadNullableBool(p, "is_actioning");
                var rawNextSchedule = Math.Max(0, DsmServiceJson.ReadLong(p, "next_schedule_time"));
                var effectiveNextSchedule = rawNextSchedule > 0 ? rawNextSchedule : scrubScheduleUnix;

                var reportedWritable = DsmServiceJson.ReadNullableBool(p, "is_writable");
                var summaryStatus = DsmServiceJson.ReadString(p, "summary_status", "status", "space_status") ?? string.Empty;
                var poolId = DsmServiceJson.ReadString(p, "id", "uuid", "num_id") ?? string.Empty;

                pools.Add(new NasStoragePoolItem(
                    Id: poolId,
                    Status: DsmServiceJson.ReadString(p, "status") ?? summaryStatus,
                    RaidType: DsmServiceJson.ReadString(p, "device_type", "raidType") ?? string.Empty,
                    TotalBytes: total,
                    UsedBytes: used,
                    DiskIds: diskIds,
                    NextScheduleTimeUnix: effectiveNextSchedule)
                {
                    Name = DsmServiceJson.ReadString(p, "desc", "vol_desc") ?? poolId,
                    SummaryStatus = summaryStatus,
                    IsWritable = reportedWritable ?? true,
                    ReportedWritable = reportedWritable,
                    IsScrubbing = reportedScrubbing ?? false,
                    ReportedScrubbing = reportedScrubbing,
                    SpareDiskIds = spareDiskIds,
                    MaximalDiskSizeBytes = DsmServiceJson.ReadNullableLong(p, "maximal_disk_size", "max_disk_size"),
                    MinimalDiskSizeBytes = DsmServiceJson.ReadNullableLong(p, "minimal_disk_size", "min_disk_size"),
                });
            }
        }

        var volumes = new List<NasVolumeItem>();
        if (DsmServiceJson.TryGetArray(data, out var volArr, "volumes"))
        {
            foreach (var v in volArr.EnumerateArray())
            {
                long total = 0, used = 0;
                if (v.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Object)
                {
                    total = Math.Max(0, DsmServiceJson.ReadLong(sz, "total"));
                    used = Math.Max(0, DsmServiceJson.ReadLong(sz, "used"));
                }

                var volId = DsmServiceJson.ReadString(v, "id", "uuid", "vol_path") ?? string.Empty;
                var mountPath = DsmServiceJson.ReadString(v, "vol_path") ?? string.Empty;
                var reportedEncrypted = DsmServiceJson.ReadNullableBool(v, "is_encrypted");
                var reportedWritable = DsmServiceJson.ReadNullableBool(v, "is_writable");

                volumes.Add(new NasVolumeItem(
                    volId,
                    DsmServiceJson.ReadString(v, "summary_status", "status", "space_status") ?? string.Empty,
                    total,
                    used,
                    DsmServiceJson.ReadString(v, "fs_type"))
                {
                    Name = DsmServiceJson.ReadString(v, "vol_desc", "desc", "vol_path") ?? volId,
                    MountPath = mountPath,
                    PoolId = DsmServiceJson.ReadString(v, "pool_path"),
                    AvailableBytes = Math.Max(0, total - used),
                    IsEncrypted = reportedEncrypted ?? false,
                    ReportedEncrypted = reportedEncrypted,
                    IsWritable = reportedWritable ?? true,
                    ReportedWritable = reportedWritable,
                    MaxFsSizeBytes = DsmServiceJson.ReadNullableLong(v, "max_fs_size"),
                });
            }
        }

        var disks = new List<NasDiskItem>();
        if (DsmServiceJson.TryGetArray(data, out var diskArr, "disks"))
        {
            foreach (var d in diskArr.EnumerateArray())
            {
                var id = DsmServiceJson.ReadString(d, "id");
                var device = DsmServiceJson.ReadString(d, "device");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(device))
                {
                    continue;
                }

                var location = string.Empty;
                if (d.TryGetProperty("container", out var container) && container.ValueKind == JsonValueKind.Object)
                {
                    location = DsmServiceJson.ReadString(container, "str") ?? string.Empty;
                }

                var numId = DsmServiceJson.ReadNullableInt(d, "num_id", "slot_id", "bay_id");
                var diskBayNumber = numId is > 0 ? numId : null;
                var diskName = DsmServiceJson.ReadString(d, "longName", "name")
                    ?? (diskBayNumber is { } bn ? $"Drive {bn}" : DsmServiceJson.ReadString(d, "device") ?? id);

                var remainLife = DsmServiceJson.ReadNullableInt(d, "remain_life");
                var badSectors = DsmServiceJson.ReadNullableInt(d, "unc");
                var powerOnHours = DsmServiceJson.ReadNullableLong(d, "power_on_hours", "power_on_time", "smart_power_on_hours");

                disks.Add(new NasDiskItem(
                    id,
                    device,
                    diskName,
                    DsmServiceJson.ReadString(d, "model") ?? string.Empty,
                    Math.Max(0, DsmServiceJson.ReadLong(d, "size_total")),
                    (int)DsmServiceJson.ReadLong(d, "temp"),
                    DsmServiceJson.ReadString(d, "summary_status_key", "drive_status_key", "overview_status", "status") ?? string.Empty,
                    DsmServiceJson.ReadString(d, "smart_status") ?? string.Empty)
                {
                    Vendor = DsmServiceJson.ReadString(d, "vendor") ?? string.Empty,
                    SerialNumber = DsmServiceJson.ReadString(d, "serial") ?? string.Empty,
                    FirmwareVersion = DsmServiceJson.ReadString(d, "firm") ?? string.Empty,
                    DiskType = DsmServiceJson.ReadString(d, "diskType", "portType") ?? string.Empty,
                    IsSsd = DsmServiceJson.ReadBool(d, "isSsd"),
                    BayNumber = diskBayNumber,
                    Location = location,
                    UsedBy = DsmServiceJson.ReadString(d, "used_by", "allocation_role") ?? string.Empty,
                    SupportsSmartTest = DsmServiceJson.ReadBool(d, "smart_test_support"),
                    Is4KNative = DsmServiceJson.ReadNullableBool(d, "is4Kn"),
                    EstimatedLifePercent = remainLife is >= 0 ? remainLife : null,
                    BadSectorCount = badSectors is >= 0 ? badSectors : null,
                    ExceedBadSectorThreshold = DsmServiceJson.ReadBool(d, "exceed_bad_sector_thr"),
                    IhmTesting = DsmServiceJson.ReadBool(d, "ihm_testing"),
                    PowerOnHours = powerOnHours is >= 0 ? powerOnHours : null,
                });
            }
        }

        var ssdCaches = new List<NasSsdCacheItem>();
        if (DsmServiceJson.TryGetArray(data, out var cacheArr, "ssdCaches", "sharedCaches"))
        {
            foreach (var c in cacheArr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) continue;
                long total = 0, used = 0;
                if (c.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Object)
                {
                    total = Math.Max(0, DsmServiceJson.ReadLong(sz, "total"));
                    used = Math.Max(0, DsmServiceJson.ReadLong(sz, "used"));
                }

                ssdCaches.Add(new NasSsdCacheItem(
                    Id: DsmServiceJson.ReadString(c, "id", "uuid") ?? string.Empty,
                    Status: DsmServiceJson.ReadString(c, "status", "summary_status") ?? string.Empty,
                    CacheType: DsmServiceJson.ReadString(c, "type", "cache_type", "device_type") ?? string.Empty,
                    TotalBytes: total,
                    UsedBytes: used,
                    VolumePath: DsmServiceJson.ReadString(c, "vol_path", "volume_path"),
                    DiskIds: ReadStringArray(c, "disks")));
            }
        }

        return new NasStorageOverview(volumes, disks)
        {
            StoragePools = pools,
            OverallStatus = overallStatus,
            BayNumber = bayNumber,
            DetectedPoolIds = detectedPools,
            MissingPoolIds = missingPools,
            SsdCaches = ssdCaches,
        };
    }

    private static IReadOnlyList<NasAttachedDeviceSummary> ParseAttachedDevices(JsonElement data, string key)
    {
        var list = new List<NasAttachedDeviceSummary>();
        if (!DsmServiceJson.TryGetArray(data, out var arr, key))
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = DsmServiceJson.ReadString(item, "id", "dev_id", "path") ?? string.Empty;
            var name = DsmServiceJson.ReadString(item, "product", "name", "model") ?? id;
            var vendor = DsmServiceJson.ReadString(item, "producer", "vendor") ?? string.Empty;
            var cls = DsmServiceJson.ReadString(item, "cls", "class", "type") ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(id))
            {
                list.Add(new NasAttachedDeviceSummary(id, name, vendor, cls));
            }
        }

        return list;
    }

    private static (string Ports, string Protocol) ReadPortsAndProtocol(JsonElement item)
    {
        var collected = new List<string>();
        var protos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AppendPortValue(JsonElement prop)
        {
            if (prop.ValueKind == JsonValueKind.String)
            {
                var raw = prop.GetString()?.Trim();
                if (!string.IsNullOrEmpty(raw))
                {
                    foreach (var part in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                    {
                        var clean = part.Trim();
                        if (!string.IsNullOrEmpty(clean) && !collected.Contains(clean, StringComparer.OrdinalIgnoreCase))
                        {
                            collected.Add(clean);
                        }
                    }
                }
            }
            else if (prop.ValueKind == JsonValueKind.Number)
            {
                var text = prop.GetRawText();
                if (!string.IsNullOrEmpty(text) && !collected.Contains(text, StringComparer.OrdinalIgnoreCase))
                {
                    collected.Add(text);
                }
            }
            else if (prop.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in prop.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.Object)
                    {
                        var entryProto = DsmServiceJson.ReadString(entry, "protocol", "proto");
                        if (!string.IsNullOrWhiteSpace(entryProto))
                        {
                            protos.Add(entryProto.Trim());
                        }

                        var entryPort = DsmServiceJson.ReadString(entry, "dst_ports", "dst_port", "port", "ports", "src_ports", "src_port", "port_num");
                        if (!string.IsNullOrWhiteSpace(entryPort))
                        {
                            if (!collected.Contains(entryPort, StringComparer.OrdinalIgnoreCase))
                            {
                                collected.Add(entryPort);
                            }
                        }
                        else
                        {
                            var from = DsmServiceJson.ReadString(entry, "from", "start", "min");
                            var to = DsmServiceJson.ReadString(entry, "to", "end", "max");
                            if (!string.IsNullOrWhiteSpace(from))
                            {
                                var range = !string.IsNullOrWhiteSpace(to) && !string.Equals(from, to, StringComparison.Ordinal)
                                    ? $"{from}-{to}"
                                    : from;
                                if (!collected.Contains(range, StringComparer.OrdinalIgnoreCase))
                                {
                                    collected.Add(range);
                                }
                            }
                        }
                    }
                    else
                    {
                        AppendPortValue(entry);
                    }
                }
            }
        }

        // DSM SYNO.Core.Service.PortInfo.load 常见端口键名：dst_ports / dst_port / ports / port / src_ports / src_port / port_num / port_list
        ReadOnlySpan<string> primaryKeys = ["ports", "port", "dst_ports", "dst_port", "port_num", "port_list", "port_range", "ports_str"];
        foreach (var key in primaryKeys)
        {
            if (item.TryGetProperty(key, out var prop))
            {
                AppendPortValue(prop);
            }
        }

        if (collected.Count == 0)
        {
            ReadOnlySpan<string> fallbackKeys = ["src_ports", "src_port"];
            foreach (var key in fallbackKeys)
            {
                if (item.TryGetProperty(key, out var prop))
                {
                    AppendPortValue(prop);
                }
            }
        }

        return (string.Join(", ", collected), string.Join("/", protos));
    }

    private static string NormalizePortProtocol(string? rawProtocol)
    {
        if (string.IsNullOrWhiteSpace(rawProtocol))
        {
            return string.Empty;
        }

        var parts = rawProtocol
            .Split([',', '/', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => p.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return string.Join("/", parts);
    }

    private static double? ParseDsmLoadAverage(JsonElement cpu, string propertyName)
    {
        var raw = DsmServiceJson.ReadNullableDouble(cpu, propertyName);
        if (raw is null || raw.Value < 0 || !double.IsFinite(raw.Value))
        {
            return null;
        }

        // DSM Utilization 1min_load/5min_load/15min_load 惯例以整数百分位上报（例如 125 表示 1.25）；若已为浮点小数则直接保留。
        if (cpu.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            var rawText = prop.GetRawText();
            if (!rawText.Contains('.', StringComparison.Ordinal))
            {
                return Math.Round(raw.Value / 100.0, 2);
            }
        }

        return Math.Round(raw.Value, 2);
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement parent, string key)
    {
        var list = new List<string>();
        if (!DsmServiceJson.TryGetArray(parent, out var arr, key))
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text)
            {
                list.Add(text);
            }
        }

        return list;
    }

    private static IReadOnlyList<string> ParsePoolIdList(JsonElement parent, string key)
    {
        var list = new List<string>();
        if (!DsmServiceJson.TryGetArray(parent, out var arr, key))
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : DsmServiceJson.ReadString(item, "id", "pool_path", "uuid");
            if (!string.IsNullOrWhiteSpace(id))
            {
                list.Add(id);
            }
        }

        return list;
    }

    public async Task<MutationResult> RunSmartTestAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, string testType, CancellationToken ct = default)
    {
        // SMART 检测必须传原始 device 字段（不可用 UI 磁盘 id 替代）
        if (string.IsNullOrWhiteSpace(rawDevicePath))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest");
        }

        var cap = capabilities.Require("SYNO.Core.Storage.Disk", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "do_smart_test", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["device"] = DsmServiceJson.EncodeString(cap.RequestFormat, rawDevicePath),
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, testType),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "storage.smart_test", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<NasSmartTestStatus?> GetSmartTestStatusAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawDevicePath))
        {
            return null;
        }

        var cap = capabilities.Require("SYNO.Core.Storage.Disk", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get_smart_test_log", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["device"] = DsmServiceJson.EncodeString(cap.RequestFormat, rawDevicePath),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var latestTime = DsmServiceJson.ReadLong(data, "latest_test_time");
        if (DsmServiceJson.TryGetArray(data, out var arr, "testInfo") && arr.GetArrayLength() > 0)
        {
            var item = arr[0];
            var remain = DsmServiceJson.ReadInt(item, "remain");
            return new NasSmartTestStatus(
                Device: DsmServiceJson.ReadString(item, "device") ?? rawDevicePath,
                LatestTestTimeUnix: latestTime,
                LatestTestResult: DsmServiceJson.ReadString(item, "latest_test_result") ?? string.Empty,
                LatestTestType: DsmServiceJson.ReadString(item, "latest_test_type") ?? string.Empty,
                QuickTimeMinutes: DsmServiceJson.ReadInt(item, "quickTime"),
                ExtendTimeMinutes: DsmServiceJson.ReadInt(item, "extendTime"),
                RemainPercent: remain,
                IsTesting: remain > 0 || DsmServiceJson.ReadBool(item, "ihm_testing", "perf_testing"));
        }

        return null;
    }

    public async Task<IReadOnlyList<NasSmartTestLogEntry>> GetSmartTestHistoryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string rawDevicePath, int offset = 0, int limit = 50, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawDevicePath))
        {
            return [];
        }

        var cap = capabilities.Require("SYNO.Core.Storage.Disk", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "disk_test_log_get", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["device"] = DsmServiceJson.EncodeString(cap.RequestFormat, rawDevicePath),
                ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                ["limit"] = Math.Clamp(limit, 1, 200).ToString(CultureInfo.InvariantCulture),
                ["sort_by"] = DsmServiceJson.EncodeString(cap.RequestFormat, "time"),
                ["sort_direction"] = DsmServiceJson.EncodeString(cap.RequestFormat, "DESC"),
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "smart"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasSmartTestLogEntry>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "testLog", "logs"))
        {
            foreach (var entry in arr.EnumerateArray())
            {
                list.Add(new NasSmartTestLogEntry(
                    Type: DsmServiceJson.ReadString(entry, "type") ?? string.Empty,
                    TestType: DsmServiceJson.ReadString(entry, "test_type") ?? string.Empty,
                    Result: DsmServiceJson.ReadString(entry, "result") ?? string.Empty,
                    TestCode: DsmServiceJson.ReadInt(entry, "test_code"),
                    TimeUnix: DsmServiceJson.ReadLong(entry, "time")));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<NasLogEntry>> ListLogsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 100, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.SyslogClient.Log", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                ["limit"] = Math.Clamp(limit, 1, 500).ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasLogEntry>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "items", "logs"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new NasLogEntry(
                    Time: DsmServiceJson.ReadString(item, "time") ?? string.Empty,
                    Level: DsmServiceJson.ReadString(item, "level") ?? string.Empty,
                    User: DsmServiceJson.ReadString(item, "who") ?? string.Empty,
                    LogType: DsmServiceJson.ReadString(item, "logtype", "orginalLogType") ?? string.Empty,
                    Description: DsmServiceJson.ReadString(item, "descr") ?? string.Empty));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<NasConnectionItem>> ListConnectionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.CurrentConnection", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["start"] = "0",
                ["limit"] = "500",
                ["sort_by"] = DsmServiceJson.EncodeString(cap.RequestFormat, "time"),
                ["sort_direction"] = DsmServiceJson.EncodeString(cap.RequestFormat, "DESC"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var localIps = ResolveLocalClientIps(profile);
        return ParseConnections(data, session.Did, profile.UsernameHint, localIps, sessionScope: "FileStation");
    }

    /// <summary>
    /// 分层解析 SYNO.Core.CurrentConnection.list 的当前会话标识（严格防误标与防自踢）：
    /// 1) 优先信任 DSM 显式 is_current_connected/is_current/current/self=true；
    /// 2) 其次匹配非空精确 did（兼容 DSM 7.2.1 对 API 会话恒返回 is_current_connected=false 的行为）；
    /// 3) 其次匹配当前用户 HTTP/HTTPS 且 can_be_kicked=false 的受保护会话；
    /// 4) 最后仅当本机来源 IP 与会话域（如 FileStation）可唯一锁定单条活跃会话时标记 1 条，绝不按用户名批量误标多条连接。
    /// </summary>
    internal static IReadOnlyList<NasConnectionItem> ParseConnections(
        JsonElement data,
        string? currentSessionDid = null,
        string? currentUsername = null,
        IReadOnlySet<string>? localClientIps = null,
        string? sessionScope = null)
    {
        var rawRows = new List<(NasConnectionItem Item, bool? RawCanBeKicked)>();
        if (!DsmServiceJson.TryGetArray(data, out var arr, "items"))
        {
            return [];
        }

        foreach (var item in arr.EnumerateArray())
        {
            var did = DsmServiceJson.ReadString(item, "did");
            var pid = DsmServiceJson.ReadNullableInt(item, "pid");
            var type = DsmServiceJson.ReadString(item, "type") ?? string.Empty;
            var isHttp = !string.IsNullOrEmpty(did) ||
                         type.Contains("http", StringComparison.OrdinalIgnoreCase);

            var explicitCurrent = DsmServiceJson.ReadNullableBool(item, "is_current_connected", "is_current", "current", "self");
            var rawCanBeKicked = DsmServiceJson.ReadNullableBool(item, "can_be_kicked");
            var isExplicitCurrent = explicitCurrent == true;

            var conn = new NasConnectionItem(
                DsmServiceJson.ReadString(item, "who") ?? string.Empty,
                DsmServiceJson.ReadString(item, "from") ?? string.Empty,
                type,
                DsmServiceJson.ReadString(item, "time") ?? string.Empty)
            {
                Pid = pid,
                Did = did,
                Description = DsmServiceJson.ReadString(item, "descr"),
                IsHttpConnection = isHttp,
                IsCurrent = isExplicitCurrent,
                CanBeKicked = !isExplicitCurrent && (rawCanBeKicked ?? true),
            };
            rawRows.Add((conn, rawCanBeKicked));
        }

        var result = rawRows.Select(static r => r.Item).ToList();
        if (result.Count == 0 || result.Any(static c => c.IsCurrent))
        {
            return result;
        }

        // 层级 2：精确匹配当前会话 did（即使 DSM 显式返回了 is_current_connected=false）
        var normalizedSessionDid = string.IsNullOrWhiteSpace(currentSessionDid) ? null : currentSessionDid.Trim();
        if (normalizedSessionDid is not null)
        {
            var didMatched = false;
            for (var i = 0; i < result.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(result[i].Did) &&
                    string.Equals(result[i].Did!.Trim(), normalizedSessionDid, StringComparison.Ordinal))
                {
                    result[i] = result[i] with { IsCurrent = true, CanBeKicked = false };
                    didMatched = true;
                }
            }

            if (didMatched)
            {
                return result;
            }
        }

        var normalizedUser = string.IsNullOrWhiteSpace(currentUsername) ? null : currentUsername.Trim();
        var normalizedScope = string.IsNullOrWhiteSpace(sessionScope) ? null : sessionScope.Trim();

        bool MatchesUser(NasConnectionItem c) =>
            normalizedUser is null || string.Equals(c.Who.Trim(), normalizedUser, StringComparison.OrdinalIgnoreCase);

        bool MatchesScope(NasConnectionItem c) =>
            normalizedScope is not null &&
            !string.IsNullOrWhiteSpace(c.Description) &&
            string.Equals(c.Description.Trim(), normalizedScope, StringComparison.OrdinalIgnoreCase);

        bool MatchesLocalIp(NasConnectionItem c) =>
            localClientIps is { Count: > 0 } &&
            !string.IsNullOrWhiteSpace(c.From) &&
            localClientIps.Contains(NormalizeIpAddressString(c.From));

        // 层级 3：DSM 标记 can_be_kicked=false 的当前用户 HTTP/HTTPS 受保护会话
        var protectedIndices = new List<int>();
        for (var i = 0; i < rawRows.Count; i++)
        {
            var (item, rawCanKick) = rawRows[i];
            if (rawCanKick == false && item.IsHttpConnection && MatchesUser(item))
            {
                protectedIndices.Add(i);
            }
        }

        if (protectedIndices.Count == 1)
        {
            var idx = protectedIndices[0];
            result[idx] = result[idx] with { IsCurrent = true, CanBeKicked = false };
            return result;
        }

        if (protectedIndices.Count > 1)
        {
            var narrowed = protectedIndices.Where(i => MatchesScope(result[i]) && MatchesLocalIp(result[i])).ToList();
            if (narrowed.Count == 0) narrowed = protectedIndices.Where(i => MatchesScope(result[i])).ToList();
            if (narrowed.Count == 0) narrowed = protectedIndices.Where(i => MatchesLocalIp(result[i])).ToList();
            if (narrowed.Count > 0)
            {
                var bestIdx = PickMostRecentConnectionIndex(result, narrowed);
                result[bestIdx] = result[bestIdx] with { IsCurrent = true, CanBeKicked = false };
                return result;
            }
        }

        // 层级 4：仅当能依据本机来源 IP 或会话作用域锁定至多 1 条当前用户 HTTP/HTTPS 会话时标记（严禁批量误标多条）
        if (normalizedUser is not null || localClientIps is { Count: > 0 })
        {
            var userHttpIndices = new List<int>();
            for (var i = 0; i < result.Count; i++)
            {
                if (result[i].IsHttpConnection && MatchesUser(result[i]))
                {
                    userHttpIndices.Add(i);
                }
            }

            if (userHttpIndices.Count > 0)
            {
                var scopeAndIp = userHttpIndices.Where(i => MatchesScope(result[i]) && MatchesLocalIp(result[i])).ToList();
                if (scopeAndIp.Count > 0)
                {
                    var bestIdx = PickMostRecentConnectionIndex(result, scopeAndIp);
                    result[bestIdx] = result[bestIdx] with { IsCurrent = true, CanBeKicked = false };
                    return result;
                }

                if (normalizedUser is not null)
                {
                    var scopeOnly = userHttpIndices.Where(i => MatchesScope(result[i])).ToList();
                    if (scopeOnly.Count == 1)
                    {
                        var idx = scopeOnly[0];
                        result[idx] = result[idx] with { IsCurrent = true, CanBeKicked = false };
                        return result;
                    }
                }

                var ipOnly = userHttpIndices.Where(i => MatchesLocalIp(result[i])).ToList();
                if (ipOnly.Count > 0)
                {
                    var bestIdx = PickMostRecentConnectionIndex(result, ipOnly);
                    result[bestIdx] = result[bestIdx] with { IsCurrent = true, CanBeKicked = false };
                    return result;
                }
            }
        }

        return result;
    }

    private static int PickMostRecentConnectionIndex(IReadOnlyList<NasConnectionItem> items, IReadOnlyList<int> candidateIndices)
    {
        var bestIdx = candidateIndices[0];
        DateTimeOffset? bestTime = TryParseConnectionTimestamp(items[bestIdx].Time);
        for (var k = 1; k < candidateIndices.Count; k++)
        {
            var idx = candidateIndices[k];
            var parsed = TryParseConnectionTimestamp(items[idx].Time);
            if (parsed is not null && (bestTime is null || parsed.Value > bestTime.Value))
            {
                bestTime = parsed;
                bestIdx = idx;
            }
        }

        return bestIdx;
    }

    private static DateTimeOffset? TryParseConnectionTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal,
            out var dto)
            ? dto
            : null;
    }

    private static string NormalizeIpAddressString(string raw)
    {
        var trimmed = raw.Trim();
        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
        }

        return trimmed;
    }

    /// <summary>
    /// 零外发数据包获取本机连接 NAS 所使用的本地 IP 集合（本地 UDP 路由表探测 + 活动网卡单播地址），
    /// 仅用于协助 CurrentConnection.list 在 DSM 未返回 is_current_connected 时精准识别本机单条会话。
    /// </summary>
    private static HashSet<string> ResolveLocalClientIps(NasProfile profile)
    {
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(profile.Host) &&
            IPAddress.TryParse(profile.Host.Trim(), out var targetIp))
        {
            try
            {
                var family = targetIp.AddressFamily;
                using var udp = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
                udp.Connect(targetIp, profile.EffectivePort > 0 ? profile.EffectivePort : 5001);
                if (udp.LocalEndPoint is IPEndPoint localEp)
                {
                    var localAddr = localEp.Address.IsIPv4MappedToIPv6 ? localEp.Address.MapToIPv4() : localEp.Address;
                    if (!IPAddress.IsLoopback(localAddr))
                    {
                        ips.Add(localAddr.ToString());
                    }
                }
            }
            catch
            {
                // 路由探测失败时回退至本地网卡枚举。
            }
        }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    var addr = uni.Address.IsIPv4MappedToIPv6 ? uni.Address.MapToIPv4() : uni.Address;
                    if (IPAddress.IsLoopback(addr) || addr.IsIPv6LinkLocal)
                    {
                        continue;
                    }

                    ips.Add(addr.ToString());
                }
            }
        }
        catch
        {
            // 网卡枚举不可用时静默降级。
        }

        return ips;
    }

    public async Task<MutationResult> KickConnectionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasConnectionItem connection, CancellationToken ct = default)
    {
        if (connection.IsCurrent || !connection.CanBeKicked)
        {
            return new MutationResult(
                MutationResultStatus.PermissionDenied,
                "nas.kick_connection",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Permission);
        }

        var cap = capabilities.Require("SYNO.Core.CurrentConnection", 1, 1);
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (connection.IsHttpConnection && !string.IsNullOrEmpty(connection.Did))
        {
            parameters["http_conn"] = JsonSerializer.Serialize(new[]
            {
                new
                {
                    did = connection.Did,
                    descr = connection.Description ?? string.Empty,
                    who = connection.Who,
                    from = connection.From,
                },
            });
            parameters["service_conn"] = "[]";
        }
        else if (connection.Pid is { } pid)
        {
            parameters["http_conn"] = "[]";
            parameters["service_conn"] = JsonSerializer.Serialize(new[]
            {
                new
                {
                    pid = pid.ToString(CultureInfo.InvariantCulture),
                    type = connection.Type,
                    who = connection.Who,
                    from = connection.From,
                },
            });
        }
        else
        {
            parameters["http_conn"] = "[]";
            parameters["service_conn"] = "[]";
            parameters["who"] = DsmServiceJson.EncodeString(cap.RequestFormat, connection.Who);
            parameters["from"] = DsmServiceJson.EncodeString(cap.RequestFormat, connection.From);
            parameters["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, connection.Type);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "kick_connection", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.kick_connection", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> TriggerPowerActionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        bool reboot, CancellationToken ct = default)
    {
        // 写前必先调用 Core.System.info 预检
        _ = await GetSystemOverviewAsync(profile, capabilities, session, ct).ConfigureAwait(false);

        var cap = capabilities.Require("SYNO.Core.System", 1, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, reboot ? "reboot" : "shutdown", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            reboot ? "nas.reboot" : "nas.shutdown",
            true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<NasExternalStorageDevice>> ListExternalStorageDevicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var devices = new List<NasExternalStorageDevice>();
        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Core.ExternalDevice.Storage.USB", out var usbCap))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, usbCap.Path, usbCap.Name, "list", 1, usbCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                ParseExternalDevices(d, NasExternalStorageBus.Usb, devices);
            }
            catch
            {
                // 单总线失败不阻断另一总线读取。
            }
        }

        if (capabilities.TryFind("SYNO.Core.ExternalDevice.Storage.eSATA", out var esataCap))
        {
            try
            {
                var d = await client.SendJsonAsync(
                    profile, esataCap.Path, esataCap.Name, "list", 1, esataCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                ParseExternalDevices(d, NasExternalStorageBus.ESata, devices);
            }
            catch
            {
                // 单总线失败不阻断另一总线读取。
            }
        }

        return devices;
    }

    public async Task<IReadOnlyList<NasShareFolderItem>> ListShareFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var items = new List<NasShareFolderItem>();
        if (!capabilities.TryFind("SYNO.Core.Share", out var cap))
        {
            return items;
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion ?? 1, cap.RequestFormat,
            new Dictionary<string, string> { ["additional"] = """["recyclebin","vol_path"]""" },
            session, cancellationToken: ct).ConfigureAwait(false);
        if (DsmServiceJson.TryGetArray(d, out var arr, "shares"))
        {
            foreach (var s in arr.EnumerateArray())
            {
                items.Add(new NasShareFolderItem(
                    Name: DsmServiceJson.ReadString(s, "name") ?? string.Empty,
                    VolPath: DsmServiceJson.ReadString(s, "vol_path") ?? string.Empty,
                    Description: DsmServiceJson.ReadString(s, "desc") ?? string.Empty,
                    EnableRecycleBin: DsmServiceJson.ReadBool(s, "enable_recycle_bin")));
            }
        }

        return items;
    }

    public async Task<IReadOnlyList<NasShareAccessEntry>> ListShareAccessMatrixAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? shareName = null, CancellationToken ct = default)
    {
        var entries = new List<NasShareAccessEntry>();
        if (!capabilities.TryFind("SYNO.Core.Share.Permission", out var permCap))
        {
            return entries;
        }

        var shares = !string.IsNullOrWhiteSpace(shareName)
            ? [shareName.Trim()]
            : (await ListShareFoldersAsync(profile, capabilities, session, ct).ConfigureAwait(false)).Select(static s => s.Name).ToArray();

        using var client = clientFactory(profile);
        foreach (var targetShare in shares)
        {
            if (string.IsNullOrWhiteSpace(targetShare))
            {
                continue;
            }

            try
            {
                var data = await client.SendJsonAsync(
                    profile, permCap.Path, permCap.Name, "list", Math.Min(1, permCap.MaxVersion), permCap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["name"] = DsmServiceJson.EncodeString(permCap.RequestFormat, targetShare),
                        ["user_group_type"] = DsmServiceJson.EncodeString(permCap.RequestFormat, "local_user"),
                        ["offset"] = "0",
                        ["limit"] = "200",
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                if (DsmServiceJson.TryGetArray(data, out var arr, "permissions", "shares", "items"))
                {
                    foreach (var p in arr.EnumerateArray())
                    {
                        var principal = DsmServiceJson.ReadString(p, "name");
                        if (string.IsNullOrWhiteSpace(principal))
                        {
                            continue;
                        }

                        var perm = DsmServiceJson.ReadBool(p, "is_writable") ? "rw"
                            : DsmServiceJson.ReadBool(p, "is_readonly") ? "ro"
                            : DsmServiceJson.ReadBool(p, "is_deny") ? "na"
                            : DsmServiceJson.ReadString(p, "permission") ?? "none";

                        entries.Add(new NasShareAccessEntry(
                            ShareName: targetShare,
                            PrincipalName: principal,
                            PrincipalType: DsmServiceJson.ReadString(p, "type") ?? "user",
                            Permission: perm));
                    }
                }
            }
            catch
            {
                // 单共享权限读取失败不阻断其余共享文件夹矩阵。
            }
        }

        return entries;
    }

    public async Task<IReadOnlyList<NasProcessItem>> ListProcessesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.System.Process", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseProcesses(d);
    }

    public async Task<IReadOnlyList<NasProcessGroupItem>> ListProcessGroupsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.System.ProcessGroup", out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var d = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["start"] = "0",
                ["limit"] = "500",
            },
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseProcessGroups(d);
    }

    /// <summary>
    /// 移植 cc30b2e3 进程解析：兼容 process/processes/items，并从 command 命令行仅提取首个可执行文件基名。
    /// </summary>
    internal static IReadOnlyList<NasProcessItem> ParseProcesses(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "process", "processes", "items"))
        {
            return [];
        }

        var items = new List<NasProcessItem>();
        var seenPids = new HashSet<int>();
        foreach (var p in arr.EnumerateArray())
        {
            var pid = DsmServiceJson.ReadInt(p, "pid", "process_id");
            if (pid < 0 || !seenPids.Add(pid))
            {
                continue;
            }

            var explicitName = DsmServiceJson.ReadString(p, "name", "process_name");
            var rawCommand = DsmServiceJson.ReadString(p, "command");
            var cleanName = !string.IsNullOrWhiteSpace(explicitName)
                ? explicitName.Trim()
                : ExtractExecutableBasename(rawCommand);

            if (string.IsNullOrWhiteSpace(cleanName))
            {
                continue;
            }

            items.Add(new NasProcessItem(
                Pid: pid,
                Command: cleanName,
                CpuPercent: DsmServiceJson.ReadDouble(p, "cpu") / 10.0,
                MemoryKb: Math.Max(0, DsmServiceJson.ReadLong(p, "mem", "memory")))
            {
                GroupId = DsmServiceJson.ReadString(p, "group_id", "group", "service"),
                Status = DsmServiceJson.ReadString(p, "status"),
            });
        }

        return items;
    }

    /// <summary>
    /// 移植 cc30b2e3 进程分组解析：兼容真实 DSM 7.2.1 slices[].unit_name + process[] 结构与 groups/items 格式。
    /// </summary>
    internal static IReadOnlyList<NasProcessGroupItem> ParseProcessGroups(JsonElement data)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "slices", "groups", "items"))
        {
            return [];
        }

        var groups = new List<NasProcessGroupItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(item, "unit_name", "id", "group_id", "service");
            var name = DsmServiceJson.ReadString(item, "display_name", "name", "service", "unit_name") ?? id;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !seen.Add(id))
            {
                continue;
            }

            var processCount = DsmServiceJson.ReadNullableInt(item, "process_count", "count");
            if (processCount is null &&
                DsmServiceJson.TryGetArray(item, out var procArr, "process", "processes", "procs"))
            {
                processCount = procArr.GetArrayLength();
            }

            groups.Add(new NasProcessGroupItem(
                Id: id,
                Name: name,
                Status: DsmServiceJson.ReadString(item, "status") ?? string.Empty,
                ProcessCount: Math.Max(0, processCount ?? 0)));
        }

        return groups;
    }

    /// <summary>
    /// 仅提取命令行中首个可执行路径的基名，剥离目录前缀与所有命令行参数。
    /// </summary>
    internal static string ExtractExecutableBasename(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return string.Empty;
        }

        var executable = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(executable))
        {
            return string.Empty;
        }

        var segments = executable.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return (segments.LastOrDefault() ?? executable).Trim();
    }

    // ---- 向后兼容的旧 KV 读取入口（零硬编码英文展示文案，仅返回语义键与原始技术值） ----

    public async Task<IReadOnlyList<NasKeyValueItem>> ListFileServicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var s = await GetFileServicesSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var items = new List<NasKeyValueItem>();
        if (s.SmbEnabled is { } smb) items.Add(new NasKeyValueItem("smb", smb ? "enabled" : "disabled", s.SmbWorkgroup));
        if (s.AfpEnabled is { } afp) items.Add(new NasKeyValueItem("afp", afp ? "enabled" : "disabled"));
        if (s.NfsEnabled is { } nfs) items.Add(new NasKeyValueItem("nfs", nfs ? "enabled" : "disabled"));
        if (s.FtpEnabled is not null || s.FtpsEnabled is not null)
        {
            var ftpOn = s.FtpEnabled == true || s.FtpsEnabled == true;
            items.Add(new NasKeyValueItem("ftp", ftpOn ? "enabled" : "disabled", s.FtpPort is > 0 ? s.FtpPort.Value.ToString(CultureInfo.InvariantCulture) : string.Empty));
        }

        if (s.SftpEnabled is { } sftp)
        {
            items.Add(new NasKeyValueItem("sftp", sftp ? "enabled" : "disabled", s.SftpPort is > 0 ? s.SftpPort.Value.ToString(CultureInfo.InvariantCulture) : string.Empty));
        }

        return items;
    }

    public async Task<IReadOnlyList<NasKeyValueItem>> ListTerminalInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Core.Terminal", out _))
        {
            return [];
        }

        var t = await GetTerminalSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return
        [
            new NasKeyValueItem("ssh", t.SshEnabled ? "enabled" : "disabled", t.SshPort > 0 ? t.SshPort.ToString(CultureInfo.InvariantCulture) : string.Empty),
            new NasKeyValueItem("telnet", t.TelnetEnabled ? "enabled" : "disabled"),
        ];
    }

    public async Task<IReadOnlyList<NasKeyValueItem>> ListNetworkInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var items = new List<NasKeyValueItem>();
        var net = await GetNetworkSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(net.ServerName))
        {
            items.Add(new NasKeyValueItem("server_name", net.ServerName, net.Gateway));
        }

        var interfaces = await ListEthernetInterfacesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        foreach (var iface in interfaces)
        {
            items.Add(new NasKeyValueItem(iface.Id, iface.IpAddress ?? string.Empty, iface.MacAddress));
        }

        return items;
    }

    public async Task<IReadOnlyList<NasKeyValueItem>> ListExternalDevicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var devices = await ListExternalStorageDevicesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return devices.Select(static d => new NasKeyValueItem(d.Title, d.Status, d.Product)).ToArray();
    }

    public async Task<IReadOnlyList<NasKeyValueItem>> ListDdnsRecordsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var records = await ListDdnsRecordDetailsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return records.Select(static r => new NasKeyValueItem(r.Hostname, r.StatusKind.ToString(), r.ExternalIp)).ToArray();
    }

    private static void ParseExternalDevices(JsonElement data, NasExternalStorageBus bus, List<NasExternalStorageDevice> target)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "devices"))
        {
            return;
        }

        foreach (var dev in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(dev, "dev_id", "id") ?? string.Empty;
            var title = DsmServiceJson.ReadString(dev, "dev_title", "name") ?? id;
            target.Add(new NasExternalStorageDevice(
                DeviceId: id,
                Title: title,
                Product: DsmServiceJson.ReadString(dev, "product") ?? string.Empty,
                Vendor: DsmServiceJson.ReadString(dev, "vendor") ?? string.Empty,
                Bus: bus,
                Status: DsmServiceJson.ReadString(dev, "status") ?? string.Empty,
                TotalBytes: Math.Max(0, DsmServiceJson.ReadLong(dev, "total_size", "size_total")),
                UsedBytes: Math.Max(0, DsmServiceJson.ReadLong(dev, "used_size", "size_used"))));
        }
    }
}
