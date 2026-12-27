using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Features.Containers;
using LanStash.Domain.Features.Downloads;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.Containers;
using LanStash.Infrastructure.Features.Downloads;
using LanStash.Infrastructure.Features.Files;
using LanStash.Infrastructure.Features.VirtualMachines;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// 覆盖 Wave 4C 五大模块（Container Manager、VMM、File Station、Download Station、Synology Chat）
/// DSM 7.2.1 网页端信息密度升级的协议解析、能力门控降级与领域辅助逻辑单元测试。
/// </summary>
public sealed class ModulesWebParityTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "Lab", "192.168.1.30", 5001, usernameHint: "alice");
    private static readonly AuthSession TestSession = new("sid-token-123", "syno-token-456", "did-789", IsPortalPort: false);

    // =========================================================================
    // 1. Container Manager 信息密度测试
    // =========================================================================

    [Fact]
    public void ContainerParse_ExtractsUptimeStatePackageCmdNetworksPortsAndComposeProject()
    {
        const string json = """
        {
          "containers": [
            {
              "id": "c-nginx-01",
              "name": "/web-proxy",
              "image": "nginx:1.27-alpine",
              "status": "Up 3 days",
              "up_status": "Up 3 days",
              "up_time": 1760000000,
              "finish_time": 0,
              "created": 1759000000,
              "is_package": true,
              "enable_service_portal": true,
              "cmd": ["nginx", "-g", "daemon off;"],
              "State": {
                "Running": true,
                "Paused": false,
                "Restarting": false,
                "ExitCode": 0,
                "StartedAt": "2026-12-20T08:00:00Z",
                "FinishedAt": "0001-01-01T00:00:00Z"
              },
              "NetworkSettings": {
                "Networks": {
                  "bridge": { "IPAddress": "172.17.0.3" },
                  "edge-net": { "IPAddress": "172.25.0.10" }
                },
                "Ports": {
                  "80/tcp": [ { "HostIp": "0.0.0.0", "HostPort": "8080" } ],
                  "443/tcp": [ { "HostIp": "0.0.0.0", "HostPort": "8443" } ]
                }
              },
              "Labels": {
                "com.docker.compose.project": "edge-stack"
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var items = DsmContainerRepository.ParseContainers(doc.RootElement);
        var container = Assert.Single(items);

        Assert.Equal("c-nginx-01", container.Id);
        Assert.Equal("web-proxy", container.Name);
        Assert.True(container.IsRunning);
        Assert.Equal("Up 3 days", container.UpStatus);
        Assert.Equal(1760000000, container.UpTimeUnixSeconds);
        Assert.Equal("2026-12-20T08:00:00Z", container.StartedAt);
        Assert.Equal(0, container.ExitCode);
        Assert.True(container.IsPackageManaged);
        Assert.True(container.EnableServicePortal);
        Assert.Equal("nginx -g daemon off;", container.Command);
        Assert.Equal(new[] { "bridge", "edge-net" }, container.Networks);
        Assert.Equal(new[] { "172.17.0.3", "172.25.0.10" }, container.IpAddresses);
        Assert.Equal(2, container.Ports.Count);
        Assert.Contains(container.Ports, p => p.HostPort == 8080 && p.ContainerPort == 80 && p.Protocol == "tcp");
        Assert.Contains(container.Ports, p => p.HostPort == 8443 && p.ContainerPort == 443 && p.Protocol == "tcp");
        Assert.Equal("edge-stack", container.ComposeProject);
    }

    [Fact]
    public void ContainerImages_ParsesCreatedVirtualSizeDigestAndCountsUsedByContainers()
    {
        const string imageJson = """
        {
          "images": [
            {
              "id": "sha256:aaa111",
              "repository": "library/nginx",
              "tags": ["1.27-alpine", "latest"],
              "size": 45000000,
              "virtual_size": 52000000,
              "created": 1758000000,
              "digest": "sha256:digest-nginx-001",
              "remote_digest": "sha256:digest-nginx-002",
              "upgradable": true,
              "description": "Official nginx"
            },
            {
              "id": "sha256:bbb222",
              "repository": "redis",
              "tags": ["7-alpine"],
              "size": 31000000,
              "virtual_size": 31000000,
              "created": 1757000000,
              "digest": "sha256:digest-redis-001",
              "upgradable": false
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(imageJson);
        var images = DsmContainerRepository.ParseImages(doc.RootElement);
        Assert.Equal(2, images.Count);

        var nginxImg = images[0];
        Assert.Equal(1758000000, nginxImg.CreatedUnixSeconds);
        Assert.Equal(52000000, nginxImg.VirtualSizeBytes);
        Assert.Equal("sha256:digest-nginx-001", nginxImg.Digest);
        Assert.Equal("sha256:digest-nginx-002", nginxImg.RemoteDigest);
        Assert.True(nginxImg.Upgradable);

        var containers = new[]
        {
            new DockerContainerItem("c1", "web1", "nginx:1.27-alpine", "running", "Up 2h", 1760000000),
            new DockerContainerItem("c2", "web2", "nginx", "exited", "Exited (0)", 1759000000),
            new DockerContainerItem("c3", "db1", "postgres:16", "running", "Up 1d", 1759000000),
        };

        Assert.Equal(2, nginxImg.CountUsedByContainers(containers));
        Assert.Equal(0, images[1].CountUsedByContainers(containers));
    }

    [Fact]
    public async Task ContainerResourceStats_CapabilityGatedAndDegradesSilently()
    {
        var containers = new[]
        {
            new DockerContainerItem("c1", "web", "nginx", "running", "Up 1h", 1760000000),
            new DockerContainerItem("c2", "worker", "alpine", "running", "Up 1h", 1760000000),
            new DockerContainerItem("c3", "stopped-job", "alpine", "exited", "Exited", 1759000000),
        };

        var requestedNames = new List<string>();
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var name = form.TryGetValue("name", out var rawName) ? rawName.Trim('"') : string.Empty;
            lock (requestedNames) requestedNames.Add(name);

            if (name == "worker")
            {
                return JsonError(401);
            }

            return JsonOk("""{"cpu":12.4,"memory":134217728,"memory_limit":1073741824}""");
        });

        var repo = new DsmContainerRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // 缺少 SYNO.Docker.Container.Resource 能力时直接返回空字典，不发出任何请求
        var emptyWhenUnsupported = await repo.GetContainersResourceStatsAsync(TestProfile, CapabilitySet.Empty, TestSession, containers);
        Assert.Empty(emptyWhenUnsupported);
        Assert.Empty(requestedNames);

        // 启用能力后仅查询运行中容器，单容器报错静默降级不抛异常
        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Docker.Container.Resource", "entry.cgi", 1, 1));
        var stats = await repo.GetContainersResourceStatsAsync(TestProfile, caps, TestSession, containers);

        Assert.Equal(2, requestedNames.Count);
        Assert.DoesNotContain("stopped-job", requestedNames);
        Assert.True(stats.TryGetValue("c1", out var webStats));
        Assert.Equal(12.4, webStats!.CpuPercent);
        Assert.Equal(134217728, webStats.MemoryBytes);
        Assert.Equal(1073741824, webStats.MemoryLimitBytes);
        Assert.False(stats.ContainsKey("c2"));
    }

    [Fact]
    public async Task ContainerParseAndResourceStats_HandlesHostConfigPortsAndNestedResourceFormats()
    {
        const string listJson = """
        {
          "containers": [
            {
              "id": "c-app-1",
              "name": "synology-app",
              "image": "example/app:latest",
              "status": "Up 2 months (healthy)",
              "State": { "Running": true },
              "HostConfig": {
                "PortBindings": {
                  "5000/tcp": [ { "HostIp": "0.0.0.0", "HostPort": "10001" } ]
                }
              }
            }
          ]
        }
        """;

        using var listDoc = JsonDocument.Parse(listJson);
        var containers = DsmContainerRepository.ParseContainers(listDoc.RootElement);
        var app = Assert.Single(containers);
        var port = Assert.Single(app.Ports);
        Assert.Equal(10001, port.HostPort);
        Assert.Equal(5000, port.ContainerPort);
        Assert.Equal("tcp", port.Protocol);

        // 验证嵌套 resource 对象以及 102 回退 Resource.list 提取实时 CPU 与内存
        using var nestedDoc = JsonDocument.Parse("""{"resource":{"cpu_usage":3.7,"memory_size":67108864,"mem_limit":536870912}}""");
        var nestedStats = DsmContainerRepository.ParseContainerResourceStats(nestedDoc.RootElement, "c-app-1", "synology-app");
        Assert.NotNull(nestedStats);
        Assert.Equal(3.7, nestedStats!.CpuPercent);
        Assert.Equal(67108864, nestedStats.MemoryBytes);
        Assert.Equal(536870912, nestedStats.MemoryLimitBytes);

        var listFallbackHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return form["method"] switch
            {
                "get" => JsonError(102),
                "list" => JsonOk("""{"containers":[{"id":"c-app-1","name":"synology-app","cpu":1.5,"memory":33554432}]}"""),
                _ => throw new InvalidOperationException(),
            };
        });
        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Docker.Container.Resource", "entry.cgi", 1, 1));
        var repo = new DsmContainerRepository(_ => new DsmApiClient(listFallbackHandler, disposeHandler: false));
        var resolved = await repo.GetContainersResourceStatsAsync(TestProfile, caps, TestSession, containers);
        Assert.True(resolved.TryGetValue("c-app-1", out var live));
        Assert.Equal(1.5, live!.CpuPercent);
        Assert.Equal(33554432, live.MemoryBytes);
    }

    [Fact]
    public void ContainerStatusFormatter_LocalizesDockerUptimeHealthAndExitedStrings()
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ContainerHealthHealthy"] = "healthy",
            ["ContainerHealthUnhealthy"] = "unhealthy",
            ["ContainerHealthStarting"] = "starting",
            ["ContainerStatePaused"] = "Paused",
            ["ContainerStateRestarting"] = "Restarting",
            ["ContainerStatusCreated"] = "Created",
            ["ContainerStatusDead"] = "Dead",
            ["ContainerStatusRemoving"] = "Removing",
            ["ContainerUptimeUpFormat"] = "Up {0}",
            ["ContainerUptimeWithSuffixFormat"] = "{0} ({1})",
            ["ContainerStatusExitedFormat"] = "Exited ({0})",
            ["ContainerStatusExitedAgoFormat"] = "Exited ({0}) {1} ago",
            ["ContainerStatusRestartingAgoFormat"] = "Restarting ({0}) {1} ago",
            ["ContainerDurationLessThanSecond"] = "less than 1s",
            ["ContainerDurationAboutMinute"] = "about 1 min",
            ["ContainerDurationAboutHour"] = "about 1 hr",
            ["ContainerDurationSeconds"] = "{0}s",
            ["ContainerDurationMinutes"] = "{0} min",
            ["ContainerDurationHours"] = "{0} hr",
            ["ContainerDurationDays"] = "{0} d",
            ["ContainerDurationWeeks"] = "{0} wk",
            ["ContainerDurationMonths"] = "{0} mo",
            ["ContainerDurationYears"] = "{0} yr",
        };
        string Get(string k) => table[k];
        string Fmt(string k, object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, table[k], args);

        Assert.Equal("Up 2 mo (healthy)", ContainerStatusFormatter.FormatStatusText("Up 2 months (healthy)", Get, Fmt));
        Assert.Equal("Up 3 d (unhealthy)", ContainerStatusFormatter.FormatStatusText("Up 3 days (unhealthy)", Get, Fmt));
        Assert.Equal("Up 15s (starting)", ContainerStatusFormatter.FormatStatusText("Up 15 seconds (health: starting)", Get, Fmt));
        Assert.Equal("Up about 1 hr (Paused)", ContainerStatusFormatter.FormatStatusText("Up About an hour (Paused)", Get, Fmt));
        Assert.Equal("Up less than 1s", ContainerStatusFormatter.FormatStatusText("Up Less than a second", Get, Fmt));
        Assert.Equal("Exited (0) 5 min ago", ContainerStatusFormatter.FormatStatusText("Exited (0) 5 minutes ago", Get, Fmt));
        Assert.Equal("Exited (137)", ContainerStatusFormatter.FormatStatusText("Exited (137)", Get, Fmt));
        Assert.Equal("Restarting (1) 2 wk ago", ContainerStatusFormatter.FormatStatusText("Restarting (1) 2 weeks ago", Get, Fmt));
        Assert.Equal("Created", ContainerStatusFormatter.FormatStatusText("Created", Get, Fmt));
        Assert.Equal("Dead", ContainerStatusFormatter.FormatStatusText("Dead", Get, Fmt));
        Assert.Equal("Custom state", ContainerStatusFormatter.FormatStatusText("Custom state", Get, Fmt));
    }

    // =========================================================================
    // 2. Virtual Machine Manager 信息密度测试
    // =========================================================================

    [Fact]
    public void VmmPublicGuests_ParsesIpAutorunStorageIdVdisksAndVnics()
    {
        const string json = """
        {
          "guests": [
            {
              "guest_id": "vm-01",
              "guest_name": "ubuntu-server",
              "status": "running",
              "vcpu_num": 4,
              "vram_size": 4096,
              "storage_id": "repo-1",
              "storage_name": "VM Storage 1",
              "description": "App host",
              "autorun": 2,
              "ip": ["192.168.1.88", "fe80::1"],
              "vdisks": [
                { "vdisk_id": "d-1", "vdisk_size": 65536, "controller": 1, "unmap": true },
                { "vdisk_id": "d-2", "vdisk_size": 102400, "controller": 3, "unmap": false }
              ],
              "vnics": [
                { "vnic_id": "n-1", "mac": "02:11:32:aa:bb:cc", "model": 1, "network_id": "net-1", "network_name": "Default VM Network" }
              ]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var guests = DsmVirtualMachineRepository.ParsePublicGuests(doc.RootElement);
        var vm = Assert.Single(guests);

        Assert.Equal("vm-01", vm.GuestId);
        Assert.Equal(2, vm.Autorun);
        Assert.Equal("repo-1", vm.StorageId);
        Assert.Equal(new[] { "192.168.1.88", "fe80::1" }, vm.IpAddresses);

        Assert.Equal(2, vm.VirtualDisks.Count);
        Assert.Equal(65536L * 1024L * 1024L, vm.VirtualDisks[0].SizeBytes);
        Assert.Equal("VirtIO", vm.VirtualDisks[0].Controller);
        Assert.True(vm.VirtualDisks[0].Unmap);
        Assert.Equal("SATA", vm.VirtualDisks[1].Controller);

        var nic = Assert.Single(vm.VirtualNics);
        Assert.Equal("02:11:32:aa:bb:cc", nic.Mac);
        Assert.Equal("VirtIO", nic.Model);
        Assert.Equal("net-1", nic.NetworkId);
        Assert.Equal("Default VM Network", nic.NetworkName);
    }

    [Fact]
    public async Task VmmClusterAndGuestSettingsV1_ParsesExtendedFieldsAndFixesVersions()
    {
        string? clusterVersion = null;
        string? settingVersion = null;
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form.GetValueOrDefault("api", string.Empty);
            var method = form.GetValueOrDefault("method", string.Empty);
            var ver = form.GetValueOrDefault("version", string.Empty);

            return (api, method) switch
            {
                ("SYNO.Virtualization.Cluster", "get") => Capture(() => clusterVersion = ver, JsonOk("""
                {
                  "cluster_status": "healthy",
                  "guest_summ": { "running": 3, "total": 5 },
                  "host_summ": { "healthy": 2, "total": 2, "total_cpu_core": 16, "free_cpu_core": 10, "total_ram_size": 32768, "free_ram_size": 16384 },
                  "repo_summ": { "total_size": 2199023255552, "used_size": 549755813888 },
                  "license_summ": { "license_type": "VMM Pro", "active": 2, "total": 3 },
                  "reasons": ["Host 2 maintenance scheduled"]
                }
                """)),
                ("SYNO.Virtualization.Guest", "get_setting") => Capture(() => settingVersion = ver, JsonOk("""
                {
                  "guest_id": "vm-01",
                  "name": "ubuntu-server",
                  "desc": "Production",
                  "autorun": 1,
                  "vcpu_num": 4,
                  "cpu_weight": 512,
                  "vram_size": 4194304,
                  "kb_layout": "en-us",
                  "video_card": "vmvga",
                  "use_ovmf": true,
                  "boot_from": "disk",
                  "repo_id": "repo-1",
                  "cpu_passthru": true,
                  "cpu_pin_num": 2,
                  "hyperv_enlighten": true,
                  "is_ha_enabled": true,
                  "iso_images": ["ubuntu-24.04.iso", "unmounted"],
                  "usb_version": "3.0",
                  "vdisks": [
                    { "vdisk_id": "vd-1", "size": "21474836480", "vdisk_mode": 1, "unmap": true }
                  ],
                  "vnics": [
                    { "vnic_id": "vn-1", "mac": "02:11:32:11:22:33", "vnic_type": 2, "network_id": "net-1" }
                  ]
                }
                """)),
                ("SYNO.Virtualization.API.Host", "list") => JsonOk("""
                {
                  "hosts": [
                    { "host_id": "h-1", "host_name": "nas-node-1", "status": "healthy", "total_cpu_core": 8, "free_cpu_core": 4, "total_ram_size": 16384, "free_ram_size": 8192 }
                  ]
                }
                """),
                ("SYNO.Virtualization.Host", "list") => JsonOk("""
                {
                  "hosts": [
                    { "host_id": "h-1", "host_name": "nas-node-1", "status": "healthy", "total_cpu_core": 8, "free_cpu_core": 4, "total_ram_size": 16384, "free_ram_size": 8192, "free_cpu_ghz": 12.6 }
                  ]
                }
                """),
                ("SYNO.Virtualization.API.Guest.Image", "list") => JsonOk("""
                {
                  "images": [
                    { "image_id": "img-1", "image_name": "ubuntu-24.04.iso", "type": "iso", "storages": [{ "storage_name": "Storage 1" }, { "storage_name": "Storage 2" }] }
                  ]
                }
                """),
                _ => JsonOk("{}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Virtualization.Cluster", "entry.cgi", 1, 2),
            ("SYNO.Virtualization.Guest", "entry.cgi", 1, 2),
            ("SYNO.Virtualization.API.Host", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.Host", "entry.cgi", 1, 2),
            ("SYNO.Virtualization.API.Guest.Image", "entry.cgi", 1, 1));
        var repo = new DsmVirtualMachineRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var cluster = await repo.GetClusterOverviewAsync(TestProfile, caps, TestSession);
        Assert.NotNull(cluster);
        Assert.Equal("2", clusterVersion);
        Assert.True(cluster!.IsHealthy);
        Assert.Equal(3, cluster.RunningGuests);
        Assert.Equal(5, cluster.TotalGuests);
        Assert.Equal(2, cluster.OnlineHosts);
        Assert.Equal(10, cluster.FreeCpuCores);
        Assert.Equal("VMM Pro (2/3)", cluster.LicenseSummary);
        Assert.Single(cluster.Reasons);

        var settings = await repo.GetGuestSettingsAsync(TestProfile, caps, TestSession, "vm-01");
        Assert.Equal("1", settingVersion);
        Assert.Equal(4096, settings.VramSizeMiB);
        Assert.True(settings.CpuPassthru);
        Assert.Equal(2, settings.CpuPinNum);
        Assert.True(settings.HyperVEnlighten);
        Assert.True(settings.IsHaEnabled);
        Assert.Equal(new[] { "ubuntu-24.04.iso" }, settings.IsoImages);
        Assert.Equal("3.0", settings.UsbVersion);
        var disk = Assert.Single(settings.VirtualDisks);
        Assert.Equal(21474836480L, disk.SizeBytes);
        Assert.True(disk.Unmap);
        var nic = Assert.Single(settings.VirtualNics);
        Assert.Equal("e1000", nic.Model);
        Assert.Equal("02:11:32:11:22:33", nic.Mac);

        var hosts = await repo.ListHostsAsync(TestProfile, caps, TestSession);
        var host = Assert.Single(hosts);
        Assert.Equal(12.6, host.FreeCpuGhz);

        var images = await repo.ListImagesAsync(TestProfile, caps, TestSession);
        var image = Assert.Single(images);
        Assert.Equal(new[] { "Storage 1", "Storage 2" }, image.StorageLocations);
    }

    [Fact]
    public async Task VmmClusterAndNetworksAggregation_PopulatesMetricsLicenseAndConnectedVmCount()
    {
        // 模拟真实 DSM 7.2.1：Cluster.get v2 仅返回健康计数，License.Pro/VDSM.list 返回空数组，API.Network.list 无 num_guests
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Virtualization.Cluster", "get") => JsonOk("""
                {
                  "cluster_status": "healthy",
                  "guest_summ": { "running": 1, "healthy": 1 },
                  "host_summ": { "healthy": 1 },
                  "repo_summ": { "healthy": 1 },
                  "license_summ": { "healthy": 1 },
                  "reasons": []
                }
                """),
                ("SYNO.Virtualization.License.Pro", "list") => JsonOk("""{"licenses":[]}"""),
                ("SYNO.Virtualization.License.VDSM", "list") => JsonOk("""{"licenses":[]}"""),
                ("SYNO.Virtualization.API.Storage", "list") => JsonOk("""
                {"storages":[{"storage_id":"st-1","storage_name":"Storage 1","host_id":"h-1","host_name":"nas","size":7319060,"used":4309647,"status":"healthy","volume_path":"/volume1"}]}
                """),
                ("SYNO.Virtualization.API.Host", "list") => JsonOk("""
                {"hosts":[{"host_id":"h-1","host_name":"nas","status":"healthy","total_cpu_core":4,"free_cpu_core":2,"total_ram_size":11816,"free_ram_size":6461}]}
                """),
                ("SYNO.Virtualization.API.Network", "list") => JsonOk("""
                {"networks":[{"network_id":"net-ext-1","network_name":"Default VM Network","type":"external"}]}
                """),
                _ => JsonOk("{}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Virtualization.Cluster", "entry.cgi", 1, 2),
            ("SYNO.Virtualization.License.Pro", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.License.VDSM", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Storage", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Host", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Network", "entry.cgi", 1, 1));
        var repo = new DsmVirtualMachineRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var rawCluster = await repo.GetClusterOverviewAsync(TestProfile, caps, TestSession);
        Assert.NotNull(rawCluster);
        Assert.True(rawCluster!.LicenseProbedStandard);

        var hosts = await repo.ListHostsAsync(TestProfile, caps, TestSession);
        var storages = await repo.ListStoragesAsync(TestProfile, caps, TestSession);
        var guests = new[]
        {
            new VirtualMachineItem("vm-1", "Win11", "running", 2, 4096, "Storage 1", string.Empty)
            {
                VirtualNics =
                [
                    new VmVirtualNicItem("nic-1", "02:11:32:aa:bb:cc", "VirtIO", "net-ext-1", "Default VM Network"),
                    new VmVirtualNicItem("nic-2", "02:11:32:aa:bb:dd", "VirtIO", "net-ext-1", "Default VM Network"),
                ],
            },
        };

        var merged = VirtualMachineClusterAggregator.MergeOverview(rawCluster, guests, hosts, storages);
        Assert.NotNull(merged);
        Assert.Equal(4, merged!.TotalCpuCores);
        Assert.Equal(2, merged.FreeCpuCores);
        Assert.Equal(11816, merged.TotalRamMb);
        Assert.Equal(6461, merged.FreeRamMb);
        Assert.Equal(7_319_060L * 1024L * 1024L, merged.TotalStorageBytes);
        Assert.Equal(4_309_647L * 1024L * 1024L, merged.UsedStorageBytes);

        // 同虚拟机挂两张同一网络的网卡仅计为 1 台已连接虚拟机
        var networks = await repo.ListNetworksAsync(TestProfile, caps, TestSession);
        Assert.Equal(0, networks[0].GuestCount);
        var enrichedNets = VirtualMachineClusterAggregator.AttachNetworkGuestCounts(networks, guests);
        var net = Assert.Single(enrichedNets);
        Assert.Equal(1, net.GuestCount);
    }

    // =========================================================================
    // 3. File Station 信息密度测试
    // =========================================================================

    [Fact]
    public void FileStationParse_ExtractsVolumeStatusMountPointTypeAndAllThreeTimestamps()
    {
        const string json = """
        {
          "shares": [
            {
              "name": "media",
              "path": "/media",
              "isdir": true,
              "additional": {
                "real_path": "/volume1/media",
                "size": 0,
                "mount_point_type": "cifs",
                "owner": { "user": "alice", "group": "users", "uid": 1026, "gid": 100 },
                "time": { "atime": 1760000300, "mtime": 1760000200, "ctime": 1760000250, "crtime": 1760000100 },
                "perm": {
                  "posix": 755,
                  "is_acl_mode": true,
                  "acl": { "append": true, "del": false, "exec": true, "read": true, "write": true },
                  "adv_right": { "disable_download": false, "disable_list": false, "disable_modify": true }
                },
                "volume_status": {
                  "freespace": 250000000000,
                  "totalspace": 1000000000000,
                  "readonly": true
                }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var items = DsmFileRepository.ParseFileList(doc.RootElement, "shares");
        var share = Assert.Single(items);

        Assert.Equal("/volume1/media", share.RealPath);
        Assert.Equal("cifs", share.MountPointType);
        Assert.NotNull(share.VolumeStatus);
        Assert.Equal(250_000_000_000L, share.VolumeStatus!.FreeSpaceBytes);
        Assert.Equal(1_000_000_000_000L, share.VolumeStatus.TotalSpaceBytes);
        Assert.Equal(750_000_000_000L, share.VolumeStatus.UsedSpaceBytes);
        Assert.Equal(75.0, share.VolumeStatus.UsedPercent);
        Assert.True(share.VolumeStatus.IsReadOnly);

        Assert.NotNull(share.Time);
        Assert.Equal(1760000100, share.Time!.CreateTime);
        Assert.Equal(1760000200, share.Time.ModifiedTime);
        Assert.Equal(1760000300, share.Time.AccessTime);
        Assert.NotNull(share.Time.CreatedDateTime);
        Assert.NotNull(share.Time.AccessedDateTime);

        Assert.NotNull(share.Permission);
        Assert.Equal(755, share.Permission!.PosixMode);
        Assert.True(share.Permission.IsAclMode);
        Assert.True(share.Permission.DisableModify);
        Assert.False(share.Permission.Acl!.Delete);
    }

    // =========================================================================
    // 4. Download Station 信息密度测试
    // =========================================================================

    [Fact]
    public void DownloadStationParse_ExtractsErrorDetailPeerTelemetryTimestampsAndSeedElapsed()
    {
        const string json = """
        {
          "tasks": [
            {
              "id": "dbid_42",
              "title": "ubuntu-24.04.iso",
              "size": 5368709120,
              "status": "error",
              "type": "bt",
              "username": "alice",
              "status_extra": {
                "error_detail": "disk_full"
              },
              "additional": {
                "transfer": {
                  "size_downloaded": 2684354560,
                  "size_uploaded": 4026531840,
                  "speed_download": 10485760,
                  "speed_upload": 2097152
                },
                "detail": {
                  "destination": "downloads/isos",
                  "create_time": 1760000100,
                  "started_time": 1760000120,
                  "completed_time": 0,
                  "priority": "high",
                  "seedelapsed": 3600,
                  "connected_seeders": 12,
                  "connected_leechers": 8,
                  "connected_peers": 20,
                  "total_peers": 95,
                  "total_pieces": 2048,
                  "waiting_seconds": 0
                }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var tasks = DsmDownloadRepository.ParsePublicTasks(doc.RootElement);
        var task = Assert.Single(tasks);

        Assert.Equal("dbid_42", task.Id);
        Assert.Equal("disk_full", task.ErrorDetail);
        Assert.Equal("downloads/isos", task.Destination);
        Assert.Equal(1760000100, task.CreateTimeUnix);
        Assert.Equal(1760000120, task.StartedTimeUnix);
        Assert.Equal(0, task.CompletedTimeUnix);
        Assert.Equal("high", task.Priority);
        Assert.Equal(3600, task.SeedElapsedSeconds);
        Assert.Equal(12, task.ConnectedSeeders);
        Assert.Equal(8, task.ConnectedLeechers);
        Assert.Equal(20, task.ConnectedPeers);
        Assert.Equal(95, task.TotalPeers);
        Assert.Equal(2048, task.TotalPieces);
    }

    // =========================================================================
    // 5. Synology Chat 信息密度测试
    // =========================================================================

    [Fact]
    public void ChatParse_ExtractsUnreadMentionPurposeMemberCountAndUserStatus()
    {
        const string usersJson = """
        {
          "users": [
            { "user_id": 10, "dsm_uid": 1026, "username": "alice", "nickname": "Alice", "status": "online", "deleted": false, "is_disabled": false },
            { "user_id": 11, "dsm_uid": 1027, "username": "bob", "nickname": "Bob", "status": "away", "deleted": false, "is_disabled": false }
          ]
        }
        """;

        const string channelsJson = """
        {
          "channels": [
            {
              "channel_id": "55",
              "name": "Engineering",
              "purpose": "Daily release coordination",
              "type": "private",
              "encrypted": false,
              "is_joined": true,
              "is_star": false,
              "last_post_at": 1760005000000,
              "last_view_at": 1760004000000,
              "unread": 7,
              "unread_mention": 3,
              "total_member_count": 12,
              "members": [10, 11]
            }
          ]
        }
        """;

        using var usersDoc = JsonDocument.Parse(usersJson);
        var users = DsmChatRepository.ParseUsers(usersDoc.RootElement);
        Assert.Equal(2, users.Count);
        Assert.Equal("online", users[0].Status);
        Assert.Equal("away", users[1].Status);

        using var channelsDoc = JsonDocument.Parse(channelsJson);
        var channels = DsmChatRepository.ParseChannels(channelsDoc.RootElement);
        var channel = Assert.Single(channels);
        Assert.Equal("Engineering", channel.Name);
        Assert.Equal("Daily release coordination", channel.Purpose);
        Assert.Equal(7, channel.UnreadCount);
        Assert.Equal(3, channel.UnreadMentionCount);
        Assert.Equal(12, channel.MemberCount);
    }

    [Fact]
    public void ChatPosts_ExtractsBotPropsAttachmentsAndDeduplicatesPollTitle()
    {
        const string postsJson = """
        {
          "posts": [
            {
              "post_id": "bot-1",
              "channel_id": "27",
              "creator_id": 99,
              "message": "",
              "type": "normal",
              "create_at": 1760000000000,
              "props": {
                "attachments": [
                  {
                    "pretext": "NAS Alert",
                    "title": "Backup Completed",
                    "text": "Task HyperBackup finished cleanly.",
                    "fields": [
                      { "title": "Target", "value": "volume1" }
                    ]
                  }
                ]
              }
            },
            {
              "post_id": "bot-2",
              "channel_id": "27",
              "creator_id": 99,
              "message": "",
              "type": "normal",
              "create_at": 1760000001000,
              "props": "{\"attachments\":[{\"fallback\":\"Webhook fallback summary\"}]}"
            },
            {
              "post_id": "poll-1",
              "channel_id": "27",
              "creator_id": 10,
              "message": "Dinner plan?",
              "type": "normal",
              "create_at": 1760000002000,
              "props": {
                "vote": {
                  "vote_id": "v-9",
                  "message": "Dinner plan?",
                  "state": "open",
                  "choices": [
                    { "id": "1", "text": "Hotpot", "count": 1, "selected": true },
                    { "id": "2", "text": "BBQ", "count": 0, "selected": false }
                  ]
                }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(postsJson);
        var posts = DsmChatRepository.ParsePosts(doc.RootElement, "posts");
        Assert.Equal(3, posts.Count);

        // 机器人富文本附件提取为可读文本，且不误判为可下载文件附件
        var bot1 = posts[0];
        Assert.Contains("NAS Alert", bot1.Message, StringComparison.Ordinal);
        Assert.Contains("Backup Completed", bot1.Message, StringComparison.Ordinal);
        Assert.Contains("Task HyperBackup finished cleanly.", bot1.Message, StringComparison.Ordinal);
        Assert.Contains("Target: volume1", bot1.Message, StringComparison.Ordinal);
        Assert.Empty(bot1.Attachments);

        // JSON 字符串化 props 中的 fallback 字段也能正常提取
        var bot2 = posts[1];
        Assert.Equal("Webhook fallback summary", bot2.Message);
        Assert.Empty(bot2.Attachments);

        // 投票消息正文与投票标题重复时隐藏外层重复标题；正文不同时保留外层说明
        var pollPost = posts[2];
        Assert.NotNull(pollPost.Poll);
        Assert.False(ChatPostDisplayRules.ShouldShowOuterMessageText(pollPost.Message, pollPost.Poll));
        Assert.False(ChatPostDisplayRules.ShouldShowOuterMessageText("   ", pollPost.Poll));
        Assert.True(ChatPostDisplayRules.ShouldShowOuterMessageText("Please vote before 6pm", pollPost.Poll));
        Assert.True(ChatPostDisplayRules.ShouldShowOuterMessageText("Normal text", poll: null));
    }

    // =========================================================================
    // 辅助桩
    // =========================================================================

    private static CapabilitySet BuildCaps(DsmRequestFormat format, params (string Name, string Path, int Min, int Max)[] items)
    {
        var dict = new Dictionary<string, ApiCapability>(StringComparer.Ordinal);
        foreach (var (name, path, min, max) in items)
        {
            dict[name] = new ApiCapability(name, path, min, max, format);
        }

        return new CapabilitySet(dict);
    }

    private static HttpResponseMessage JsonOk(string dataJson) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"success\":true,\"data\":" + dataJson + "}", Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage JsonError(int code) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"success\":false,\"error\":{\"code\":" + code + "}}", Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage Capture(Action action, HttpResponseMessage response)
    {
        action();
        return response;
    }

    private static Dictionary<string, string> ParseRequestParams(HttpRequestMessage request)
    {
        var raw = request.Method == HttpMethod.Get
            ? request.RequestUri?.Query.TrimStart('?') ?? string.Empty
            : request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;

        var parsed = HttpUtility.ParseQueryString(raw);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string? key in parsed.AllKeys)
        {
            if (key is not null)
            {
                result[key] = parsed[key] ?? string.Empty;
            }
        }

        return result;
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
