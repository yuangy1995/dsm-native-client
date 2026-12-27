using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Web;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Infrastructure.Features.NasAdmin;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// 覆盖 Wave 4A（套件中心真实 Logo + DSM 7.2.1 升级流水线 + NAS 总览/信息中心/资源监控/存储管理器密度对齐）
/// 的协议契约、安全门禁与解析精度单元测试。
/// </summary>
public sealed class NasWebParityTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "Lab", "192.168.1.30", 5001, usernameHint: "alice");
    private static readonly AuthSession TestSession = new("sid-secret-123", "syno-csrf-456", "did-789", IsPortalPort: false);

    // 合法最小魔数图像样例
    private static readonly byte[] ValidPngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] ValidJpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
    private static readonly byte[] ValidGifBytes = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61];
    private static readonly byte[] ValidWebpBytes = [0x52, 0x49, 0x46, 0x46, 0x20, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    // =========================================================================
    // 1. 套件图标：Package.Thumb v1、Package.Thumb.Server v1、安全门禁与回退链
    // =========================================================================

    [Fact]
    public async Task PackageThumb_UsesHeaderOnlyAuthAndValidatesMagicBytesAndSizeLimit()
    {
        string? capturedQuery = null;
        string? capturedCookie = null;
        string? capturedToken = null;
        HttpMethod? capturedMethod = null;

        var handler = new RecordingHandler(req =>
        {
            capturedMethod = req.Method;
            capturedQuery = req.RequestUri?.Query ?? string.Empty;
            capturedCookie = req.Headers.TryGetValues("Cookie", out var c) ? string.Join("; ", c) : null;
            capturedToken = req.Headers.TryGetValues("X-SYNO-TOKEN", out var t) ? string.Join(",", t) : null;
            return BinaryOk("image/png", ValidPngBytes);
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package.Thumb", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var bytes = await repo.GetPackageIconBytesAsync(
            TestProfile, caps, TestSession, "SynologyPhotos", "1.9.1-10928", isInstalled: true, size: 128);

        Assert.Equal(ValidPngBytes, bytes);
        Assert.Equal(HttpMethod.Get, capturedMethod);
        Assert.NotNull(capturedCookie);
        Assert.Contains("id=sid-secret-123", capturedCookie!, StringComparison.Ordinal);
        Assert.Equal("syno-csrf-456", capturedToken);
        // 凭据绝不可出现在 URL 查询串中
        Assert.DoesNotContain("_sid", capturedQuery!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SynoToken", capturedQuery!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sid-secret-123", capturedQuery!, StringComparison.OrdinalIgnoreCase);

        // 验证魔数校验与 JSON 信封拒绝
        Assert.True(DsmNasAdminRepository.IsValidPackageImageBytes(ValidPngBytes));
        Assert.True(DsmNasAdminRepository.IsValidPackageImageBytes(ValidJpegBytes));
        Assert.True(DsmNasAdminRepository.IsValidPackageImageBytes(ValidGifBytes));
        Assert.True(DsmNasAdminRepository.IsValidPackageImageBytes(ValidWebpBytes));
        Assert.False(DsmNasAdminRepository.IsValidPackageImageBytes(Encoding.UTF8.GetBytes("""{"success":false,"error":{"code":105}}""")));
        Assert.False(DsmNasAdminRepository.IsValidPackageImageBytes([0x01, 0x02, 0x03, 0x04]));

        // 验证超出 2 MiB 上限被拒绝
        var oversized = new byte[DsmNasAdminRepository.MaxPackageNasIconBytes + 64];
        Array.Copy(ValidPngBytes, oversized, ValidPngBytes.Length);
        var oversizedHandler = new RecordingHandler(_ => BinaryOk("image/png", oversized));
        var oversizedRepo = new DsmNasAdminRepository(_ => new DsmApiClient(oversizedHandler, disposeHandler: false));
        Assert.Null(await oversizedRepo.GetPackageIconBytesAsync(TestProfile, caps, TestSession, "SynologyPhotos", "1.9.1-10928", isInstalled: true));
    }

    [Fact]
    public async Task PackageThumbServer_RetriesSize72OnJsonErrorAndBlocksSsrfExternalUrls()
    {
        var requestedSizes = new List<string>();
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            requestedSizes.Add(form["size"]);
            if (form["size"] == "128")
            {
                // 128 返回 JSON 错误信封 -> 应拒绝并自动降级重试 size=72
                return JsonRaw("""{"success":false,"error":{"code":408}}""");
            }

            return BinaryOk("image/png", ValidPngBytes);
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package.Thumb.Server", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var bytes = await repo.GetPackageIconBytesAsync(
            TestProfile, caps, TestSession, "ContainerManager", "24.0.2-1535", isInstalled: false, size: 128);

        Assert.Equal(ValidPngBytes, bytes);
        Assert.Equal(["128", "72"], requestedSizes);

        // 验证 SSRF 守卫：拒绝回环/私网/链路本地/HTTP/带凭据 URL，并验证外部公网 HTTPS 不附带 NAS Cookie/Token
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Loopback));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("10.0.0.5")));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("172.16.4.1")));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("192.168.1.30")));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("169.254.169.254")));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.IPv6Loopback));
        Assert.True(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("fc00::1")));
        Assert.False(DsmNasAdminRepository.IsBlockedSsrfAddress(IPAddress.Parse("93.184.216.34")));

        var externalCalls = new List<HttpRequestMessage>();
        var extHandler = new RecordingHandler(req =>
        {
            externalCalls.Add(req);
            return BinaryOk("image/jpeg", ValidJpegBytes);
        });

        var extRepo = new DsmNasAdminRepository(_ => new DsmApiClient(new RecordingHandler(_ => JsonError(404)), disposeHandler: false))
        {
            ExternalThumbnailClientFactory = () => new HttpClient(extHandler, disposeHandler: false),
            ExternalHostResolver = (host, _) => Task.FromResult<IPAddress[]>(host == "cdn.synology.example"
                ? [IPAddress.Parse("93.184.216.34")]
                : [IPAddress.Parse("127.0.0.1")]),
        };

        var extBytes = await extRepo.GetPackageIconBytesAsync(
            TestProfile,
            CapabilitySet.Empty,
            TestSession,
            "SamplePkg",
            "1.0.0",
            isInstalled: false,
            thumbnailUrls:
            [
                "http://cdn.synology.example/insecure.png",
                "https://user:pass@cdn.synology.example/creds.png",
                "https://127.0.0.1/ssrf.png",
                "https://localhost/ssrf.png",
                "https://internal.local/ssrf.png",
                "https://cdn.synology.example/icon_256.jpg",
            ]);

        Assert.Equal(ValidJpegBytes, extBytes);
        var extReq = Assert.Single(externalCalls);
        Assert.Equal("https://cdn.synology.example/icon_256.jpg", extReq.RequestUri!.ToString());
        Assert.False(extReq.Headers.Contains("Cookie"));
        Assert.False(extReq.Headers.Contains("X-SYNO-TOKEN"));
    }

    // =========================================================================
    // 2. 统一目录合并：available_operation.upgrade 保留、快速判定 != false、复合键与 HTML 清洗
    // =========================================================================

    [Fact]
    public async Task PackageCatalog_PreservesAvailableOperationUpgradeQuickRulesAndCompositeKeys()
    {
        string? serverReloadParam = null;
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];

            if (api == "SYNO.Core.Package" && method == "list")
            {
                return JsonOk("""
                {
                  "total": 2,
                  "packages": [
                    {
                      "id": "MediaServer",
                      "name": "Media Server",
                      "version": "2.2.1-3406",
                      "timestamp": 1760000000,
                      "additional": {
                        "status": "running",
                        "description": "<p>DLNA server</p><script>alert(1)</script>",
                        "install_type": "",
                        "startable": true,
                        "ctl_uninstall": true,
                        "dsm_apps": ["SYNO.SDS.MediaServer"],
                        "maintainer": "Synology Inc.",
                        "distributor": "Synology Inc.",
                        "available_operation": {
                          "upgrade": {
                            "id": "MediaServer",
                            "dname": "Media Server",
                            "version": "2.2.2-3412",
                            "desc": "<b>Updated</b> DLNA server",
                            "changelog": "<ul><li>Fix playback</li><style>body{}</style><li>Security patch</li></ul>",
                            "link": "https://global.synologydownload.com/MediaServer-2.2.2-3412.spk",
                            "md5": "abc123md5",
                            "size": 12345678,
                            "type": 0,
                            "source": "syno",
                            "qupgrade": true,
                            "info": { "blqinst": false },
                            "deppkgs": { "Perl": ">=5.0" },
                            "category": ["multimedia"],
                            "thumbnail": ["https://cdn.synology.example/ms.png"]
                          }
                        }
                      }
                    },
                    {
                      "id": "QuickTool",
                      "name": "Quick Tool",
                      "version": "1.0.0-0001",
                      "additional": {
                        "status": "stopped",
                        "startable": true,
                        "install_type": "system",
                        "ctl_uninstall": false,
                        "available_operation": {
                          "upgrade": {
                            "id": "QuickTool",
                            "dname": "Quick Tool",
                            "version": "1.1.0-0002",
                            "source": "syno"
                          }
                        }
                      }
                    }
                  ]
                }
                """);
            }

            if (api == "SYNO.Core.Package.Server" && method == "list")
            {
                serverReloadParam = form["blforcereload"];
                if (form["blloadothers"] == "true")
                {
                    return JsonOk("""
                    {
                      "packages": [
                        {
                          "id": "CommunityApp",
                          "dname": "Community App",
                          "version": "3.0.0",
                          "source": "community",
                          "qinst": true,
                          "link": "https://example.org/c.spk",
                          "md5": "deadbeef",
                          "size": 9000,
                          "type": 0
                        }
                      ]
                    }
                    """);
                }

                return JsonOk("""
                {
                  "categories": [
                    { "id": "multimedia", "dname": "Multimedia" },
                    { "id": "utilities", "dname": "Utilities" }
                  ],
                  "packages": [
                    {
                      "id": "DualChannel",
                      "dname": "Dual Channel",
                      "version": "1.0.0",
                      "source": "syno",
                      "beta": false,
                      "category": ["utilities"]
                    }
                  ],
                  "beta_packages": [
                    {
                      "id": "DualChannel",
                      "dname": "Dual Channel Beta",
                      "version": "2.0.0-beta",
                      "source": "syno",
                      "beta": true,
                      "category": ["utilities"]
                    }
                  ]
                }
                """);
            }

            throw new InvalidOperationException($"Unexpected call: {api}.{method}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Package", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Server", "entry.cgi", 1, 2));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var snapshot = await repo.LoadPackageCatalogSnapshotAsync(TestProfile, caps, TestSession, forceReload: true);

        Assert.Equal("true", serverReloadParam);
        Assert.Equal(2, snapshot.Categories.Count);
        Assert.Equal(2, snapshot.Updates.Count);

        // MediaServer：完整保留 available_operation.upgrade 元数据；info.blqinst=false -> SupportsQuickInstall=false
        var msInstalled = Assert.Single(snapshot.Installed, p => p.Id == "MediaServer");
        Assert.True(msInstalled.HasUpgrade);
        Assert.Equal("2.2.1-3406", msInstalled.InstalledVersion);
        Assert.Equal("2.2.2-3412", msInstalled.Version);
        Assert.False(msInstalled.SupportsQuickInstall);
        Assert.Equal("https://global.synologydownload.com/MediaServer-2.2.2-3412.spk", msInstalled.DownloadUrl);
        Assert.Equal("abc123md5", msInstalled.Checksum);
        Assert.Equal(12345678L, msInstalled.FileSizeBytes);
        Assert.Contains("Perl", msInstalled.DependencyPackageNames);
        Assert.NotNull(msInstalled.RawCheckMetadataJson);
        // HTML / script / style 已清洗
        Assert.DoesNotContain("<script>", msInstalled.Description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style>", msInstalled.Changelog, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Fix playback", msInstalled.Changelog, StringComparison.Ordinal);

        // QuickTool：官方源且 qupgrade 与 info.blqinst 未显式为 false -> SupportsQuickInstall == true；system 不可卸载
        var qtInstalled = Assert.Single(snapshot.Installed, p => p.Id == "QuickTool");
        Assert.True(qtInstalled.HasUpgrade);
        Assert.True(qtInstalled.SupportsQuickInstall);
        Assert.False(qtInstalled.CanUninstall);

        // Community：非官方源即使 qinst=true 也必须走分步（SupportsQuickInstall == false）
        var comm = Assert.Single(snapshot.Community);
        Assert.False(comm.IsOfficial);
        Assert.False(comm.SupportsQuickInstall);

        // Stable 与 Beta 复合键互不覆盖
        Assert.Single(snapshot.All, p => p.CatalogKey == "DualChannel:stable");
        Assert.Single(snapshot.All, p => p.CatalogKey == "DualChannel:beta");
        Assert.Single(snapshot.Beta, p => p.Id == "DualChannel" && p.Version == "2.0.0-beta");
    }

    // =========================================================================
    // 3. DSM 7.2.1 安装/升级状态机：status(task_id)、cancel(taskid)、feasibility 空 data、Download.check 签名门禁、Feed list
    // =========================================================================

    [Fact]
    public async Task PackageInstallation_FullStepByStepPipelineEnforcesWireContractsAndCodesignGate()
    {
        var recordedCalls = new List<(string Api, string Method, int Version, Dictionary<string, string> Params)>();
        var listCallCount = 0;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            var ver = int.Parse(form["version"]);
            recordedCalls.Add((api, method, ver, form));

            return (api, method) switch
            {
                // feasibility_check v1 返回无 data 的 {"success":true}
                ("SYNO.Core.Package", "feasibility_check") => JsonRaw("""{"success":true}"""),
                ("SYNO.Core.Package.Installation", "get_queue") => JsonOk("""
                {
                  "queue": [{ "pkg": "MediaServer", "beta": false, "version": "2.2.2-3412" }],
                  "non_exist_pkgs": [],
                  "conflicted_pkgs": [],
                  "broken_pkgs": [],
                  "replaced_pkgs": [],
                  "paused_pkgs": ["AudioStation"]
                }
                """),
                ("SYNO.Core.Package.Installation", "check") => JsonOk("""
                {
                  "is_occupied": false,
                  "volume_path": "/volume1",
                  "volume_list": [{ "mount_point": "/volume1", "display": "Volume 1", "size_free": 5000000, "size_total": 10000000 }]
                }
                """),
                ("SYNO.Core.Package.Installation", "upgrade") when form.TryGetValue("blqinst", out var blq) && blq == "false"
                    => JsonRaw("""{"success":true,"taskid":"@DL_MS","progress":0.1,"finished":false}"""),
                ("SYNO.Core.Package.Installation", "status")
                    => JsonRaw("""{"success":true,"taskid":"@DL_MS","progress":1.0,"finished":true}"""),
                ("SYNO.Core.Package.Installation.Download", "check") => JsonOk("""
                {
                  "task_id": "@CHECKED_MS",
                  "type": 0,
                  "startable": true,
                  "install_reboot": false,
                  "install_pages": "[]"
                }
                """),
                ("SYNO.Core.Package.Installation", "upgrade") when form.ContainsKey("check_codesign")
                    => JsonRaw("""{"success":true,"finished":true}"""),
                ("SYNO.Core.Package", "list") => ++listCallCount >= 1
                    ? JsonOk("""{"total":1,"packages":[{"id":"MediaServer","name":"Media Server","version":"2.2.2-3412","additional":{"status":"running","startable":true}}]}""")
                    : JsonOk("""{"total":0,"packages":[]}"""),
                ("SYNO.Core.Package.Installation", "cancel") => JsonRaw("""{"success":true}"""),
                _ => throw new InvalidOperationException($"Unexpected call: {api}.{method}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Package", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Installation", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Installation.Download", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            PackageInstallPollInterval = TimeSpan.Zero,
        };

        var entry = new NasPackageCatalogEntry(
            Id: "MediaServer",
            Name: "Media Server",
            Version: "2.2.2-3412",
            InstalledVersion: "2.2.1-3406",
            Status: "running",
            Description: "DLNA",
            Maintainer: "Synology",
            Distributor: "Synology",
            Startable: true,
            CanUninstall: true,
            IsBeta: false,
            IsCommunity: false,
            HasUpgrade: true,
            SupportsQuickInstall: false,
            DownloadUrl: "https://global.synologydownload.com/ms.spk",
            Checksum: "abc123",
            FileSizeBytes: 1024,
            PackageType: 0);

        var plan = await repo.PreparePackageInstallPlanAsync(TestProfile, caps, TestSession, [entry]);
        Assert.False(plan.IsBusy);
        Assert.False(plan.BetaAgreementRequired);
        Assert.Single(plan.Items);
        Assert.Equal(["AudioStation"], plan.PausedPackages);

        // 验证 get_queue 固定 v1，check 固定 v2
        Assert.Contains(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation" && c.Method == "get_queue" && c.Version == 1);
        Assert.Contains(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation" && c.Method == "check" && c.Version == 2);

        var res = await repo.ExecutePackageInstallPlanStepAsync(
            TestProfile, caps, TestSession, plan.Items[0], "/volume1", startAfterInstall: true);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, res.Status);

        // 关键核验：status 使用 task_id（带下划线），Download.check 使用 @SYNOPKG_DOWNLOAD_，最终 upgrade 恒定 check_codesign=true
        var statusCall = Assert.Single(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation" && c.Method == "status");
        Assert.True(statusCall.Params.ContainsKey("task_id"));
        Assert.False(statusCall.Params.ContainsKey("taskid"));
        Assert.Equal("\"@DL_MS\"", statusCall.Params["task_id"]);

        var dlCheckCall = Assert.Single(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation.Download" && c.Method == "check");
        Assert.Equal("\"@SYNOPKG_DOWNLOAD_MediaServer\"", dlCheckCall.Params["taskid"]);

        var finalUpgrade = Assert.Single(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation" && c.Method == "upgrade" && c.Params.ContainsKey("check_codesign"));
        Assert.Equal("true", finalUpgrade.Params["check_codesign"]);
        Assert.Equal("\"@CHECKED_MS\"", finalUpgrade.Params["task_id"]);

        // 关键核验：cancel v1 必须使用 taskid（无下划线）
        await repo.CancelPackageDownloadAsync(TestProfile, caps, TestSession, "@DL_MS");
        var cancelCall = Assert.Single(recordedCalls, c => c.Api == "SYNO.Core.Package.Installation" && c.Method == "cancel");
        Assert.True(cancelCall.Params.ContainsKey("taskid"));
        Assert.False(cancelCall.Params.ContainsKey("task_id"));
    }

    [Fact]
    public async Task PackageDownloadCheck_StrictlyRejectsCodesignErrorAndCleansTemp()
    {
        var cleaned = false;
        var finalSubmitted = false;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Core.Package.Installation", "install") when form.ContainsKey("blqinst")
                    => JsonRaw("""{"success":true,"taskid":"@DL_BAD","finished":true}"""),
                ("SYNO.Core.Package.Installation.Download", "check") => JsonOk("""
                {
                  "task_id": "@BAD_TEMP",
                  "codesign_error": "invalid_signature",
                  "type": 0
                }
                """),
                ("SYNO.Core.Package.Installation", "clean") => Capture(() => cleaned = true, JsonRaw("""{"success":true}""")),
                ("SYNO.Core.Package.Installation", "install") => Capture(() => finalSubmitted = true, JsonRaw("""{"success":true}""")),
                _ => throw new InvalidOperationException(),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Package.Installation", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Installation.Download", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            PackageInstallPollInterval = TimeSpan.Zero,
        };

        var result = await repo.InstallPackageAsync(
            TestProfile, caps, TestSession,
            new NasPackageInstallRequest("UntrustedPkg", "/volume1", QuickInstall: false, DownloadUrl: "https://example.org/u.spk", Checksum: "0000", FileSizeBytes: 512, PackageType: 0));

        Assert.Equal(MutationResultStatus.ConfirmedFailure, result.Status);
        Assert.Equal("AdminPkgCodesignError", result.LocalizationKey);
        Assert.True(cleaned);
        Assert.False(finalSubmitted);
    }

    [Fact]
    public async Task PackageFeed_AddAndDeleteSendJsonEncodedListString()
    {
        string? addListParam = null;
        string? deleteListParam = null;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            if (form["api"] == "SYNO.Core.Package.Feed" && form["method"] == "add")
            {
                addListParam = form["list"];
                return JsonRaw("""{"success":true}""");
            }

            if (form["api"] == "SYNO.Core.Package.Feed" && form["method"] == "delete")
            {
                deleteListParam = form["list"];
                return JsonRaw("""{"success":true}""");
            }

            throw new InvalidOperationException();
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package.Feed", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var addRes = await repo.AddPackageSourceAsync(TestProfile, caps, TestSession, "SynoCommunity", "https://packages.synocommunity.com/");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, addRes.Status);
        Assert.NotNull(addListParam);
        // 在 requestFormat=JSON 下，list 应为 JSON 字符串包覆的 JSON 文本对象
        var decodedAddJson = JsonSerializer.Deserialize<string>(addListParam!);
        Assert.Equal("""{"name":"SynoCommunity","feed":"https://packages.synocommunity.com/"}""", decodedAddJson);

        // 拒绝携带凭据的来源 URL
        var credRes = await repo.AddPackageSourceAsync(TestProfile, caps, TestSession, "Bad", "https://user:pass@packages.example.com/");
        Assert.Equal(MutationResultStatus.ConfirmedFailure, credRes.Status);

        var delRes = await repo.DeletePackageSourceAsync(TestProfile, caps, TestSession, "SynoCommunity", "https://packages.synocommunity.com/");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, delRes.Status);
        var decodedDelJson = JsonSerializer.Deserialize<string>(deleteListParam!);
        Assert.Equal("""["https://packages.synocommunity.com/"]""", decodedDelJson);
    }

    // =========================================================================
    // 4. NAS 总览（Core.System.info 扩展）、实时监控（resource="all"）、健康与端口
    // =========================================================================

    [Fact]
    public async Task SystemOverviewAndUtilizationAll_ParsesFullDsm721Fields()
    {
        string? capturedResourceParam = null;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Core.System", "info") => JsonOk("""
                {
                  "model": "DS923+",
                  "serial": "2340SBR000001",
                  "firmware_ver": "DSM 7.2.1-69057 Update 13",
                  "firmware_date": "2026/08/15",
                  "cpu_vendor": "AMD",
                  "cpu_family": "Ryzen",
                  "cpu_series": "R1600",
                  "cpu_cores": "2",
                  "cpu_clock_speed": 2600,
                  "ram_size": 16384,
                  "sys_temp": 43,
                  "temperature_warning": false,
                  "time": "2026-12-26 21:30:00",
                  "time_zone": "Shanghai",
                  "time_zone_desc": "(GMT+08:00) Beijing, Chongqing, Hong Kong, Urumqi",
                  "up_time": "25:02:03",
                  "usb_dev": [{ "id": "usb1", "product": "UPS", "producer": "APC", "cls": "hid" }],
                  "sata_dev": [{ "id": "sata1", "product": "WD40EFZX", "vendor": "WDC", "cls": "disk" }]
                }
                """),
                ("SYNO.Core.System.Utilization", "get") => Capture(() => capturedResourceParam = form["resource"], JsonOk("""
                {
                  "cpu": {
                    "user_load": 18,
                    "system_load": 7,
                    "other_load": 5,
                    "1min_load": 125,
                    "5min_load": 98,
                    "15min_load": 64
                  },
                  "memory": {
                    "real_usage": 48,
                    "swap_usage": 6,
                    "total_real": 16777216,
                    "avail_real": 8388608,
                    "cached": 4194304,
                    "buffer": 262144,
                    "total_swap": 2097152,
                    "avail_swap": 1966080
                  },
                  "network": [
                    { "device": "total", "rx": 500000, "tx": 250000 },
                    { "device": "eth0", "rx": 400000, "tx": 200000 },
                    { "device": "ovs_eth0", "rx": 100000, "tx": 50000 }
                  ],
                  "disk": {
                    "total": { "read_byte": 1048576, "write_byte": 524288, "read_access": 42, "write_access": 18, "utilization": 27 },
                    "disk": [{ "device": "sata1", "display_name": "Drive 1", "read_byte": 1048576, "write_byte": 524288, "read_access": 42, "write_access": 18, "utilization": 27 }]
                  },
                  "space": {
                    "total": { "read_byte": 2097152, "write_byte": 1048576, "read_access": 55, "write_access": 30 },
                    "volume": [{ "device": "volume1", "display_name": "Volume 1", "read_byte": 2097152, "write_byte": 1048576, "read_access": 55, "write_access": 30, "utilization": 19 }]
                  },
                  "nfs": [
                    { "device": "volume1", "read_OPS": 12, "write_OPS": 8 }
                  ]
                }
                """)),
                ("SYNO.Core.System.SystemHealth", "get") => JsonOk("""{"hostname":"nas-main","uptime":"25:02:03","rule":{"type":"normal","description":"healthy"},"interfaces":["eth0"]}"""),
                ("SYNO.Core.System.Status", "get") => JsonOk("""{"is_system_crashed":false,"upgrade_ready":true,"ext_nic_is_incompatible":false}"""),
                ("SYNO.Core.Hardware.NeedReboot", "get") => JsonOk("""{"need_reboot":true}"""),
                ("SYNO.Core.Hardware.FanSpeed", "get") => JsonOk("""{"cool_fan":2}"""),
                ("SYNO.Core.Service.PortInfo", "load") => JsonOk("""{"port_info":[{"service":"SMB","display_name":"SMB Service","protocol":"tcp","ports":[445,139]}]}"""),
                _ => throw new InvalidOperationException(),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.System", "entry.cgi", 1, 3),
            ("SYNO.Core.System.Utilization", "entry.cgi", 1, 1),
            ("SYNO.Core.System.SystemHealth", "entry.cgi", 1, 1),
            ("SYNO.Core.System.Status", "entry.cgi", 1, 1),
            ("SYNO.Core.Hardware.NeedReboot", "entry.cgi", 1, 1),
            ("SYNO.Core.Hardware.FanSpeed", "entry.cgi", 1, 1),
            ("SYNO.Core.Service.PortInfo", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var info = await repo.GetSystemOverviewAsync(TestProfile, caps, TestSession);
        Assert.Equal("2340SBR000001", info.SerialNumber);
        Assert.Equal("2026/08/15", info.FirmwareDate);
        Assert.Equal("AMD", info.CpuVendor);
        Assert.Equal("Ryzen", info.CpuFamily);
        Assert.Equal("R1600", info.CpuSeries);
        Assert.Equal(2600, info.CpuClockSpeedMhz);
        Assert.Equal("2026-12-26 21:30:00", info.SystemTime);
        Assert.Contains("GMT+08:00", info.TimeZoneDescription, StringComparison.Ordinal);
        Assert.Single(info.UsbDevices);
        Assert.Single(info.SataDevices);

        var util = await repo.GetUtilizationAsync(TestProfile, caps, TestSession);
        Assert.Equal("\"all\"", capturedResourceParam);
        Assert.Equal(30, util.CpuPercent); // 18 + 7 + 5 (other_load)
        Assert.Equal(18, util.CpuUserPercent);
        Assert.Equal(7, util.CpuSystemPercent);
        Assert.Equal(5, util.CpuOtherPercent);
        Assert.Equal(1.25, util.LoadAverage1Min);
        Assert.Equal(0.98, util.LoadAverage5Min);
        Assert.Equal(0.64, util.LoadAverage15Min);
        Assert.Equal(48, util.MemoryPercent);
        Assert.Equal(6, util.SwapUsagePercent);
        Assert.Equal(4194304L, util.MemoryCachedKb);
        Assert.Equal(3, util.NetworkInterfaces.Count);
        Assert.Contains(util.NetworkInterfaces, n => n.Device == "ovs_eth0" && n.RxBytesPerSec == 100000);
        Assert.Equal(27, util.DiskUtilizationPercent);
        Assert.Equal(2097152L, util.SpaceReadBytesPerSec);
        Assert.Equal(1048576L, util.SpaceWriteBytesPerSec);
        Assert.Single(util.DiskDevices);
        Assert.Single(util.SpaceVolumes);
        var nfs = Assert.Single(util.NfsStats);
        Assert.Equal(12, nfs.ReadOps);
        Assert.Equal(8, nfs.WriteOps);

        var health = await repo.GetSystemHealthAsync(TestProfile, caps, TestSession);
        Assert.Equal("nas-main", health.Hostname);
        Assert.True(health.NeedsReboot);
        Assert.True(health.UpgradeReady);
        Assert.Equal(2, health.FanSpeedMode);

        var ports = await repo.ListServicePortsAsync(TestProfile, caps, TestSession);
        var port = Assert.Single(ports);
        Assert.Equal("445, 139", port.Ports);
    }

    // =========================================================================
    // 5. 存储管理器：data_scrubbing 对象、next_schedule_time==0 守卫与 12+ 硬盘扩展字段
    // =========================================================================

    [Fact]
    public void StorageOverview_ParsesDataScrubbingObjectAllDiskFieldsAndZeroScheduleGuard()
    {
        const string json = """
        {
          "overview_data": { "status_level": "normal" },
          "env": { "bay_number": "4" },
          "detected_pools": ["reuse_2"],
          "missing_pools": [],
          "ssdCaches": [
            {
              "id": "ssdcache_1",
              "status": "normal",
              "type": "ro",
              "vol_path": "/volume1",
              "size": { "total": 500000000000, "used": 120000000000 },
              "disks": ["nvme0n1"]
            }
          ],
          "storagePools": [
            {
              "id": "reuse_1",
              "desc": "Storage Pool 1",
              "status": "normal",
              "summary_status": "normal",
              "raidType": "shr_1",
              "is_writable": true,
              "size": { "total": 8000000000000, "used": 4000000000000 },
              "disks": ["sata1", "sata2"],
              "spares": ["sata3"],
              "data_scrubbing": { "is_actioning": true },
              "next_schedule_time": 0
            }
          ],
          "volumes": [
            {
              "id": "volume_1",
              "vol_desc": "Main Volume",
              "vol_path": "/volume1",
              "pool_path": "reuse_1",
              "status": "normal",
              "fs_type": "btrfs",
              "is_encrypted": true,
              "is_writable": true,
              "max_fs_size": 108000000000000,
              "size": { "total": 8000000000000, "used": 3000000000000 }
            }
          ],
          "disks": [
            {
              "id": "sata1",
              "device": "/dev/sata1",
              "longName": "Drive 1",
              "vendor": "WDC",
              "model": "WD40EFZX-68AWUN0",
              "serial": "WD-WX1234567890",
              "firm": "81.00B81",
              "diskType": "SATA",
              "isSsd": false,
              "size_total": 4000787030016,
              "temp": 36,
              "status": "normal",
              "smart_status": "normal",
              "container": { "str": "Drive 1" },
              "used_by": "Storage Pool 1",
              "smart_test_support": true,
              "is4Kn": true,
              "remain_life": -1,
              "unc": 2,
              "exceed_bad_sector_thr": false,
              "ihm_testing": false,
              "power_on_hours": 14250
            },
            {
              "id": "nvme0n1",
              "device": "/dev/nvme0n1",
              "name": "M.2 Drive 1",
              "vendor": "Samsung",
              "model": "980 PRO",
              "serial": "S5GXNX0R123456",
              "firm": "5B2QGXA7",
              "diskType": "NVMe",
              "isSsd": true,
              "size_total": 1000204886016,
              "temp": 41,
              "status": "normal",
              "smart_status": "normal",
              "container": { "str": "M.2 Drive 1" },
              "used_by": "SSD Cache 1",
              "smart_test_support": false,
              "is4Kn": false,
              "remain_life": 96,
              "unc": 0
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var overview = DsmNasAdminRepository.ParseStorageOverview(doc.RootElement);

        Assert.Equal("normal", overview.OverallStatus);
        Assert.Equal(4, overview.BayNumber);
        Assert.Equal(["reuse_2"], overview.DetectedPoolIds);
        Assert.Empty(overview.MissingPoolIds);
        Assert.Single(overview.SsdCaches);

        var pool = Assert.Single(overview.StoragePools);
        Assert.Equal("Storage Pool 1", pool.Name);
        Assert.True(pool.IsWritable);
        Assert.True(pool.IsScrubbing);
        Assert.Equal(0L, pool.NextScheduleTimeUnix); // 0 守卫，不得格式化为 1970-01-01
        Assert.Equal(["sata3"], pool.SpareDiskIds);

        var vol = Assert.Single(overview.Volumes);
        Assert.Equal("Main Volume", vol.Name);
        Assert.Equal("/volume1", vol.MountPath);
        Assert.Equal("reuse_1", vol.PoolId);
        Assert.Equal(5000000000000L, vol.AvailableBytes);
        Assert.True(vol.IsEncrypted);
        Assert.True(vol.IsWritable);
        Assert.Equal(108000000000000L, vol.MaxFsSizeBytes);

        var hdd = Assert.Single(overview.Disks, d => d.Id == "sata1");
        Assert.Equal("WDC", hdd.Vendor);
        Assert.Equal("WD-WX1234567890", hdd.SerialNumber);
        Assert.Equal("81.00B81", hdd.FirmwareVersion);
        Assert.Equal("SATA", hdd.DiskType);
        Assert.False(hdd.IsSsd);
        Assert.Equal("Drive 1", hdd.Location);
        Assert.Equal("Storage Pool 1", hdd.UsedBy);
        Assert.True(hdd.SupportsSmartTest);
        Assert.True(hdd.Is4KNative);
        Assert.Null(hdd.EstimatedLifePercent); // remain_life = -1 -> null
        Assert.Equal(2, hdd.BadSectorCount);
        Assert.Equal(14250L, hdd.PowerOnHours);

        var ssd = Assert.Single(overview.Disks, d => d.Id == "nvme0n1");
        Assert.True(ssd.IsSsd);
        Assert.Equal("NVMe", ssd.DiskType);
        Assert.False(ssd.SupportsSmartTest);
        Assert.Equal(96, ssd.EstimatedLifePercent);
        Assert.Equal(0, ssd.BadSectorCount);
    }

    // =========================================================================
    // 6. Wave 6B Real-NAS 回归测试（DSM 7.2.1-69057 U13 实机发现项）
    // =========================================================================

    [Fact]
    public async Task PackageThumb_FollowsSafeHttpsCdnRedirectsAndBlocksSsrfRedirectTargets()
    {
        var visitedUris = new List<string>();
        var extHandler = new RecordingHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            visitedUris.Add(url);
            Assert.False(req.Headers.Contains("Cookie"));
            Assert.False(req.Headers.Contains("X-SYNO-TOKEN"));

            if (url == "https://packages.synocommunity.example/adguard/icon_256.png")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://cdn.synocommunity.example/assets/adguard_256.png");
                return redirect;
            }

            if (url == "https://cdn.synocommunity.example/assets/adguard_256.png")
            {
                return BinaryOk("image/png", ValidPngBytes);
            }

            if (url == "https://evil-redirect.example/icon.png")
            {
                var ssrfRedirect = new HttpResponseMessage(HttpStatusCode.Found);
                ssrfRedirect.Headers.Location = new Uri("https://127.0.0.1/internal.png");
                return ssrfRedirect;
            }

            if (url == "https://downgrade-redirect.example/icon.png")
            {
                var httpRedirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                httpRedirect.Headers.Location = new Uri("http://cdn.synocommunity.example/plain.png");
                return httpRedirect;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(new RecordingHandler(_ => JsonError(404)), disposeHandler: false))
        {
            ExternalThumbnailClientFactory = () => new HttpClient(extHandler, disposeHandler: false),
            ExternalHostResolver = (host, _) => Task.FromResult<IPAddress[]>(
                host is "packages.synocommunity.example" or "cdn.synocommunity.example" or "evil-redirect.example" or "downgrade-redirect.example"
                    ? [IPAddress.Parse("93.184.216.34")]
                    : [IPAddress.Parse("127.0.0.1")]),
        };

        // 1) 安全公网 HTTPS 302 重定向应成功加载图标（且零 Cookie/Token）
        var okBytes = await repo.GetPackageIconBytesAsync(
            TestProfile,
            CapabilitySet.Empty,
            TestSession,
            "AdGuardHome",
            "0.107.52",
            isInstalled: false,
            thumbnailUrls: ["https://packages.synocommunity.example/adguard/icon_256.png"]);
        Assert.Equal(ValidPngBytes, okBytes);
        Assert.Equal(
            [
                "https://packages.synocommunity.example/adguard/icon_256.png",
                "https://cdn.synocommunity.example/assets/adguard_256.png",
            ],
            visitedUris);

        // 2) 重定向至回环私网或降级 HTTP 必须被逐跳 SSRF 拦截
        Assert.Null(await repo.GetPackageIconBytesAsync(
            TestProfile, CapabilitySet.Empty, TestSession, "EvilPkg", "1.0", isInstalled: false,
            thumbnailUrls: ["https://evil-redirect.example/icon.png"]));
        Assert.Null(await repo.GetPackageIconBytesAsync(
            TestProfile, CapabilitySet.Empty, TestSession, "HttpPkg", "1.0", isInstalled: false,
            thumbnailUrls: ["https://downgrade-redirect.example/icon.png"]));

        // 3) Thumb.Server 128 与 72 均失败时应继续尝试 256
        var thumbSizes = new List<string>();
        var thumbHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            thumbSizes.Add(form["size"]);
            return form["size"] == "256" ? BinaryOk("image/png", ValidPngBytes) : JsonError(408);
        });
        var thumbCaps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package.Thumb.Server", "entry.cgi", 1, 1));
        var thumbRepo = new DsmNasAdminRepository(_ => new DsmApiClient(thumbHandler, disposeHandler: false));
        Assert.Equal(
            ValidPngBytes,
            await thumbRepo.GetPackageIconBytesAsync(TestProfile, thumbCaps, TestSession, "ActiveBackup", "2.6.3", isInstalled: false));
        Assert.Equal(["128", "72", "256"], thumbSizes);

        // 4) 单字符串 thumbnail 与 URL 形式 icon_256 均应正确提取为缩略图 URL
        using var singleThumbDoc = JsonDocument.Parse("""{"thumbnail":"https://cdn.synology.example/single.png","icon_256":"https://cdn.synology.example/256.png"}""");
        var (urls, inline) = DsmNasAdminRepository.ExtractThumbnailsAndInlineIcon(singleThumbDoc.RootElement, default);
        Assert.Null(inline);
        Assert.Equal(2, urls.Count);
        Assert.Contains("https://cdn.synology.example/single.png", urls);
        Assert.Contains("https://cdn.synology.example/256.png", urls);
    }

    [Fact]
    public async Task PackageCatalog_ReturnsNullInstalledTimestampWhenMissingZeroOrSnapshotClock()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            if (form["api"] == "SYNO.Core.Package" && form["method"] == "list")
            {
                return JsonOk($$"""
                {
                  "packages": [
                    {
                      "id": "MissingTsPkg",
                      "name": "Missing Ts",
                      "version": "1.0.0",
                      "additional": { "status": "running", "install_type": "system" }
                    },
                    {
                      "id": "ZeroTsPkg",
                      "name": "Zero Ts",
                      "version": "1.0.0",
                      "timestamp": 0,
                      "additional": { "status": "running", "install_type": "system" }
                    },
                    {
                      "id": "ActiveInsight",
                      "name": "Active Insight",
                      "version": "3.0.6",
                      "timestamp": {{nowUnix}},
                      "additional": { "status": "running", "install_type": "system" }
                    },
                    {
                      "id": "CloudSync",
                      "name": "Cloud Sync",
                      "version": "2.7.3",
                      "timestamp": {{nowUnix}},
                      "additional": { "status": "running", "install_type": "" }
                    },
                    {
                      "id": "AudioStation",
                      "name": "Audio Station",
                      "version": "7.1.1",
                      "timestamp": {{nowUnix + 1}},
                      "additional": { "status": "running", "install_type": "" }
                    },
                    {
                      "id": "ExplicitInstallTimePkg",
                      "name": "Explicit Install Time",
                      "version": "2.0.0",
                      "additional": { "status": "running", "install_type": "", "install_time": 1700000000 }
                    }
                  ]
                }
                """);
            }

            return JsonOk("{}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package", "entry.cgi", 1, 2));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var snap = await repo.LoadPackageCatalogSnapshotAsync(TestProfile, caps, TestSession);

        Assert.Null(Assert.Single(snap.Installed, p => p.Id == "MissingTsPkg").InstalledTimestampUnix);
        Assert.Null(Assert.Single(snap.Installed, p => p.Id == "ZeroTsPkg").InstalledTimestampUnix);
        Assert.Null(Assert.Single(snap.Installed, p => p.Id == "ActiveInsight").InstalledTimestampUnix);
        Assert.Null(Assert.Single(snap.Installed, p => p.Id == "CloudSync").InstalledTimestampUnix);
        Assert.Null(Assert.Single(snap.Installed, p => p.Id == "AudioStation").InstalledTimestampUnix);
        Assert.Equal(1700000000L, Assert.Single(snap.Installed, p => p.Id == "ExplicitInstallTimePkg").InstalledTimestampUnix);
    }

    [Fact]
    public async Task CurrentConnections_StrictlyMarksOnlyActualCurrentSessionAndBlocksSelfKick()
    {
        var kickCalls = 0;
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            if (form["api"] == "SYNO.Core.CurrentConnection" && form["method"] == "list")
            {
                return JsonOk("""
                {
                  "total": 4,
                  "items": [
                    { "who": "alice", "from": "192.168.1.10", "type": "HTTP/HTTPS", "time": "2026-12-27 01:14:00", "did": "did-current", "is_current_connected": true, "can_be_kicked": true },
                    { "who": "alice", "from": "192.168.1.11", "type": "HTTP/HTTPS", "time": "2026-12-26 09:00:00", "did": "did-other-1", "is_current_connected": false, "can_be_kicked": true },
                    { "who": "alice", "from": "192.168.1.12", "type": "HTTP/HTTPS", "time": "2026-12-15 10:00:00", "did": "did-other-2", "is_current_connected": false, "can_be_kicked": true },
                    { "who": "alice", "from": "192.168.1.13", "type": "SMB3", "time": "2026-12-26 20:00:00", "pid": 4321, "is_current_connected": false, "can_be_kicked": true }
                  ]
                }
                """);
            }

            if (form["api"] == "SYNO.Core.CurrentConnection" && form["method"] == "kick_connection")
            {
                kickCalls++;
                return JsonOk("{}");
            }

            return JsonOk("{}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.CurrentConnection", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var items = await repo.ListConnectionsAsync(TestProfile, caps, TestSession);

        Assert.Equal(4, items.Count);
        var current = Assert.Single(items, c => c.IsCurrent);
        Assert.Equal("did-current", current.Did);
        Assert.False(current.CanBeKicked);
        Assert.All(items.Where(c => !c.IsCurrent), c => Assert.True(c.CanBeKicked));

        // 严禁自踢当前会话
        var kickSelf = await repo.KickConnectionAsync(TestProfile, caps, TestSession, current);
        Assert.Equal(MutationResultStatus.PermissionDenied, kickSelf.Status);
        Assert.Equal(0, kickCalls);

        // 缺省 is_current_connected 时仅匹配精确 did（不按用户名误标多条 HTTP 会话）
        using var didFallbackDoc = JsonDocument.Parse("""
        {
          "items": [
            { "who": "alice", "from": "10.0.0.1", "type": "HTTP/HTTPS", "time": "2026-12-27 01:00:00", "did": "did-789" },
            { "who": "alice", "from": "10.0.0.2", "type": "HTTP/HTTPS", "time": "2026-12-26 01:00:00", "did": "did-other" }
          ]
        }
        """);
        var didMatched = DsmNasAdminRepository.ParseConnections(didFallbackDoc.RootElement, "did-789");
        Assert.Equal("did-789", Assert.Single(didMatched, c => c.IsCurrent).Did);
    }

    [Fact]
    public void RealDsmDisplayRules_LocalizeStatusRaidAllocationDriveBayCtimeOffsetUptimeAndTasks()
    {
        // status_level_* 内部键分类
        Assert.Equal(NasHealthStatusKind.Normal, NasHealthStatusClassifier.Classify("status_level_normal"));
        Assert.Equal("AdminHealthNormal", NasHealthStatusClassifier.GetLocalizationKey(NasHealthStatusClassifier.Classify("status_level_normal")));
        Assert.Equal(NasHealthStatusKind.Warning, NasHealthStatusClassifier.Classify("status_level_warning"));
        Assert.Equal(NasHealthStatusKind.Critical, NasHealthStatusClassifier.Classify("status_level_danger"));
        Assert.Equal(NasHealthStatusKind.Critical, NasHealthStatusClassifier.Classify("status_level_critical"));
        Assert.Equal(NasHealthStatusKind.Stopped, NasHealthStatusClassifier.Classify("disconnected"));

        // RAID 类型映射
        Assert.Equal("AdminRaidShr1", NasStorageDisplayRules.ClassifyRaidType("shr_with_1_disk_protect").ResourceKey);
        Assert.Equal("AdminRaidShr2", NasStorageDisplayRules.ClassifyRaidType("shr_with_2_disk_protect").ResourceKey);
        Assert.Equal("AdminRaid5", NasStorageDisplayRules.ClassifyRaidType("raid_5").ResourceKey);
        Assert.Equal("AdminRaidBasic", NasStorageDisplayRules.ClassifyRaidType("basic").ResourceKey);
        Assert.Equal("AdminRaidJbod", NasStorageDisplayRules.ClassifyRaidType("jbod").ResourceKey);
        Assert.Equal("AdminRaidF1", NasStorageDisplayRules.ClassifyRaidType("f1").ResourceKey);

        // 硬盘分配角色映射
        var reuse1 = NasStorageDisplayRules.ClassifyDiskAllocation("reuse_1");
        Assert.Equal("AdminDiskAllocationPoolFormat", reuse1.ResourceKey);
        Assert.Equal("1", reuse1.FormatArg);
        var pool2 = NasStorageDisplayRules.ClassifyDiskAllocation("pool_2");
        Assert.Equal("AdminDiskAllocationPoolFormat", pool2.ResourceKey);
        Assert.Equal("2", pool2.FormatArg);
        Assert.Equal("AdminDiskAllocationSpare", NasStorageDisplayRules.ClassifyDiskAllocation("spare").ResourceKey);
        Assert.Equal("AdminDiskAllocationCache", NasStorageDisplayRules.ClassifyDiskAllocation("cache").ResourceKey);
        Assert.Equal("AdminDiskAllocationUnallocated", NasStorageDisplayRules.ClassifyDiskAllocation("not_initialized").ResourceKey);
        Assert.Equal("AdminDiskAllocationUnallocated", NasStorageDisplayRules.ClassifyDiskAllocation("unused").ResourceKey);

        // 真实 DS418play 盘位解析：不得把 container.str ("DS418play") 当成硬盘名称
        using var ds418Doc = JsonDocument.Parse("""
        {
          "overview_data": { "status_level": "status_level_normal" },
          "env": { "bay_number": "4" },
          "storagePools": [{ "id": "reuse_1", "raidType": "shr_with_1_disk_protect", "status": "normal", "size": { "total": 1000, "used": 500 }, "disks": ["sata1"] }],
          "volumes": [],
          "disks": [
            {
              "id": "sata1",
              "device": "/dev/sata1",
              "num_id": 1,
              "longName": "Drive 1",
              "model": "WD40EFZX",
              "size_total": 4000000000000,
              "temp": 34,
              "status": "normal",
              "smart_status": "normal",
              "used_by": "reuse_1",
              "container": { "str": "DS418play" }
            }
          ]
        }
        """);
        var ds418Storage = DsmNasAdminRepository.ParseStorageOverview(ds418Doc.RootElement);
        var drive1 = Assert.Single(ds418Storage.Disks);
        Assert.Equal(1, drive1.BayNumber);
        var bayDisplay = NasStorageDisplayRules.ResolveDriveBayDisplay(drive1, "DS418play");
        Assert.Equal(1, bayDisplay.BayNumber);
        Assert.NotEqual("DS418play", bayDisplay.FallbackTitle);

        // DSM 英文 ctime、时区秒偏移与运行时长格式化
        Assert.Equal("2026-12-27 01:14:31", NasTimeFormatRules.FormatDsmDateTime("Sun Dec 27 01:14:31 2026"));
        Assert.Equal("2026-12-07 01:14:31", NasTimeFormatRules.FormatDsmDateTime("Mon Dec  7 01:14:31 2026"));
        Assert.Equal("UTC+08:00", NasTimeFormatRules.FormatTimezoneOffset("28800"));
        Assert.Equal("UTC-05:00", NasTimeFormatRules.FormatTimezoneOffset("-18000"));
        Assert.Equal("UTC+05:30", NasTimeFormatRules.FormatTimezoneOffset("19800"));
        Assert.Equal((65, 1, 44), NasTimeFormatRules.TryParseDsmUptime("1561:44:51"));

        // 计划任务类型与 #schedule:power_*# 映射
        Assert.Equal("AdminTaskTypePower", NasTaskDisplayRules.ClassifyTaskType("power").ResourceKey);
        Assert.Equal("AdminTaskTypeScript", NasTaskDisplayRules.ClassifyTaskType("custom").ResourceKey);
        Assert.Equal("AdminPowerActionStartup", NasTaskDisplayRules.ClassifyTaskAction("#schedule:power_on#").ResourceKey);
        Assert.Equal("AdminPowerActionShutdown", NasTaskDisplayRules.ClassifyTaskAction("#schedule:power_off#").ResourceKey);
    }

    [Fact]
    public async Task RealDsmFanSpeedSmbMacAndPortInfo_ParseCanonicalFieldsAccurately()
    {
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Core.Hardware.FanSpeed", "get") => JsonOk("""{"cool_fan":"yes","fan_type":11,"dual_fan_speed":"quietfan"}"""),
                ("SYNO.Core.FileServ.SMB", "get") => JsonOk("""{"enable_samba":true,"workgroup":"WORKGROUP"}"""),
                ("SYNO.Core.Network.Ethernet", "list") => JsonRaw("""{"success":true,"data":[{"ifname":"ovs_eth0","ip":"192.168.1.30","mask":"255.255.255.0","speed":1000,"status":"connected","use_dhcp":true}]}"""),
                ("SYNO.Core.Network.Ethernet", "get") => JsonOk("""{"ifname":"ovs_eth0","hwaddr":"00:11:32:AA:BB:CC"}"""),
                ("SYNO.Core.Service.PortInfo", "load") => JsonOk("""
                {
                  "port_info": [
                    { "app_name": "rsync", "title": "rsync", "dst_ports": "873", "protocol": "tcp" },
                    { "service_id": "ntp", "title": "NTP Service", "dst_port": 123, "protocol": "udp" },
                    { "title": "Web Station", "ports": [{ "port": 80, "protocol": "tcp" }, { "port": 443, "protocol": "tcp" }] }
                  ]
                }
                """),
                _ => JsonOk("{}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Hardware.FanSpeed", "entry.cgi", 1, 1),
            ("SYNO.Core.FileServ.SMB", "entry.cgi", 1, 3),
            ("SYNO.Core.Network.Ethernet", "entry.cgi", 1, 2),
            ("SYNO.Core.Service.PortInfo", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // 1) Overview 与 Hardware 均须将 dual_fan_speed="quietfan" 解析为 3（静音），绝不把 bitmask fan_type=11 误判为档位
        var health = await repo.GetSystemHealthAsync(TestProfile, caps, TestSession);
        var hw = await repo.GetHardwarePowerSettingsAsync(TestProfile, caps, TestSession);
        Assert.Equal(3, health.FanSpeedMode);
        Assert.Equal(3, hw.FanSpeedMode);

        // 2) SMB 读取真实 DSM enable_samba 字段
        var fs = await repo.GetFileServicesSettingsAsync(TestProfile, caps, TestSession);
        Assert.True(fs.SmbEnabled);
        Assert.Equal("WORKGROUP", fs.SmbWorkgroup);

        // 3) 网口 MAC 自动从 Ethernet.get v1 hwaddr 补全
        var ifaces = await repo.ListEthernetInterfacesAsync(TestProfile, caps, TestSession);
        var eth0 = Assert.Single(ifaces);
        Assert.Equal("00:11:32:AA:BB:CC", eth0.MacAddress);

        // 4) PortInfo 解析 dst_ports / dst_port / 对象数组端口
        var ports = await repo.ListServicePortsAsync(TestProfile, caps, TestSession);
        Assert.Equal(3, ports.Count);
        Assert.Equal(("TCP", "873"), (ports[0].Protocol, ports[0].Ports));
        Assert.Equal(("UDP", "123"), (ports[1].Protocol, ports[1].Ports));
        Assert.Equal(("TCP", "80, 443"), (ports[2].Protocol, ports[2].Ports));
    }

    // =========================================================================
    // 7. Wave 6D Real-NAS 残留缺陷回归测试（ProcessGroup / 套件外链 TUN / OVS MAC / 当前会话 / 计划任务令牌）
    // =========================================================================

    [Fact]
    public async Task ProcessGroups_ParsesRealDsmSlicesUnitNameAndProcessArrayCount()
    {
        Dictionary<string, string>? capturedParams = null;
        var handler = new RecordingHandler(req =>
        {
            capturedParams = ParseRequestParams(req);
            return JsonOk("""
            {
              "slices": [
                {
                  "unit_name": "pkg-ContainerManager-dockerd.service",
                  "name": "Container Manager",
                  "process": [
                    { "pid": 1001, "name": "dockerd" },
                    { "pid": 1002, "name": "containerd" }
                  ]
                },
                {
                  "unit_name": "system-sshd.slice",
                  "display_name": "SSH Daemon",
                  "status": "running",
                  "process_count": 3
                }
              ]
            }
            """);
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.System.ProcessGroup", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var groups = await repo.ListProcessGroupsAsync(TestProfile, caps, TestSession);
        Assert.NotNull(capturedParams);
        Assert.Equal("0", capturedParams!["start"]);
        Assert.Equal("500", capturedParams["limit"]);

        Assert.Equal(2, groups.Count);
        var docker = Assert.Single(groups, g => g.Id == "pkg-ContainerManager-dockerd.service");
        Assert.Equal("Container Manager", docker.Name);
        Assert.Equal(2, docker.ProcessCount);
        Assert.Equal(string.Empty, docker.Status);

        var ssh = Assert.Single(groups, g => g.Id == "system-sshd.slice");
        Assert.Equal("SSH Daemon", ssh.Name);
        Assert.Equal(3, ssh.ProcessCount);
        Assert.Equal("running", ssh.Status);
    }

    [Fact]
    public async Task PackageThumb_PrefersExternalCatalogUrlsOverGenericThumbServerAndUpgradesKnownCdnHttps()
    {
        var serverThumbCalls = 0;
        var externalCalls = new List<string>();

        // 模拟真实 DSM 7.2.1 的 Thumb.Server：对所有未安装套件都返回 HTTP 200 的通用 S 占位 PNG
        var nasHandler = new RecordingHandler(_ =>
        {
            serverThumbCalls++;
            return BinaryOk("image/png", ValidPngBytes);
        });

        var extHandler = new RecordingHandler(req =>
        {
            externalCalls.Add(req.RequestUri!.ToString());
            Assert.False(req.Headers.Contains("Cookie"));
            Assert.False(req.Headers.Contains("X-SYNO-TOKEN"));
            return BinaryOk("image/jpeg", ValidJpegBytes);
        });

        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Core.Package.Thumb.Server", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(nasHandler, disposeHandler: false))
        {
            ExternalThumbnailClientFactory = () => new HttpClient(extHandler, disposeHandler: false),
            ExternalHostResolver = (host, _) => Task.FromResult<IPAddress[]>(host switch
            {
                // 模拟 Windows TUN/Clash/Tailscale 透明代理返回 Fake-IP（含 198.18/15、100.64/10 与 IPv6 fc00::/7）
                "global.synologydownload.com" => [IPAddress.Parse("198.18.0.10"), IPAddress.Parse("fdfe:dcba:9876::1")],
                "packages.synocommunity.com" => [IPAddress.Parse("100.64.0.42")],
                "cndl.synology.cn" => [IPAddress.Parse("198.18.0.11")],
                "lan-leak.example" => [IPAddress.Parse("192.168.1.5")],
                "loopback-leak.example" => [IPAddress.Parse("127.0.0.1")],
                _ => [IPAddress.Parse("127.0.0.1")],
            }),
        };

        // 1) 未安装官方套件优先走外链（绝不被 Thumb.Server 的通用 S 占位图短路），并兼容 TUN Fake-IP
        var officialBytes = await repo.GetPackageIconBytesAsync(
            TestProfile, caps, TestSession, "ActiveBackup", "2.6.3", isInstalled: false,
            thumbnailUrls: ["https://global.synologydownload.com/download/Package/img/ActiveBackup/thumb_256.png"]);
        Assert.Equal(ValidJpegBytes, officialBytes);
        Assert.Equal(0, serverThumbCalls);

        // 2) SynoCommunity spkrepo 与 Synology 中国镜像的 http:// 外链自动安全升级为 https://（绝不发明文 HTTP）
        var communityBytes = await repo.GetPackageIconBytesAsync(
            TestProfile, caps, TestSession, "AdGuardHome", "0.107.52", isInstalled: false,
            thumbnailUrls: ["http://packages.synocommunity.com/adguardhome/1/icon_256.png"]);
        Assert.Equal(ValidJpegBytes, communityBytes);
        Assert.Contains("https://packages.synocommunity.com/adguardhome/1/icon_256.png", externalCalls);

        var cnMirrorBytes = await repo.GetPackageIconBytesAsync(
            TestProfile, caps, TestSession, "Docker", "24.0.2", isInstalled: false,
            thumbnailUrls: ["http://cndl.synology.cn/download/Package/img/Docker/thumb_256.png"]);
        Assert.Equal(ValidJpegBytes, cnMirrorBytes);
        Assert.Contains("https://cndl.synology.cn/download/Package/img/Docker/thumb_256.png", externalCalls);
        Assert.Equal(0, serverThumbCalls);

        // 3) 未知第三方域名的 http://、字面 CGNAT/ULA/回环/私网 IP、单标签内网名与解析至 RFC1918/回环的域名仍须严格拦截
        Assert.Null(await repo.GetPackageIconBytesAsync(
            TestProfile, CapabilitySet.Empty, TestSession, "InsecureUnknown", "1.0", isInstalled: false,
            thumbnailUrls: ["http://untrusted-feed.example/icon.png", "https://100.64.0.1/icon.png", "https://[fc00::1]/icon.png", "https://nas/icon.png"]));
        Assert.Null(await repo.GetPackageIconBytesAsync(
            TestProfile, CapabilitySet.Empty, TestSession, "LanLeak", "1.0", isInstalled: false,
            thumbnailUrls: ["https://lan-leak.example/icon.png", "https://loopback-leak.example/icon.png"]));
        Assert.Equal(3, externalCalls.Count);

        // 4) 无外链回退至 Thumb.Server 时，跨两个不同套件返回完全相同 SHA-256 通用占位图时须自动识别并丢弃
        var firstFallback = await repo.GetPackageIconBytesAsync(TestProfile, caps, TestSession, "OfflinePkgA", "1.0", isInstalled: false);
        Assert.Equal(ValidPngBytes, firstFallback);
        var secondFallback = await repo.GetPackageIconBytesAsync(TestProfile, caps, TestSession, "OfflinePkgB", "1.0", isInstalled: false);
        Assert.Null(secondFallback);

        // 5) 协议相对 // 链接与嵌套 icon 对象正确归一化为 https://
        using var protoRelDoc = JsonDocument.Parse("""{"thumbnail":["//global.synologydownload.com/img/p.png"],"icon":{"256":"//packages.synocommunity.com/i.png"}}""");
        var (urls, inline) = DsmNasAdminRepository.ExtractThumbnailsAndInlineIcon(protoRelDoc.RootElement, default);
        Assert.Null(inline);
        Assert.Contains("https://global.synologydownload.com/img/p.png", urls);
        Assert.Contains("https://packages.synocommunity.com/i.png", urls);
    }

    [Fact]
    public async Task EthernetInterfaces_EnrichesOvsMacFromSystemInfoNetworkAndStrippedPhysicalNic()
    {
        var requestedGetIfnames = new List<string>();
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            if (api == "SYNO.Core.Network.Ethernet" && method == "list")
            {
                return JsonRaw("""
                {
                  "success": true,
                  "data": [
                    { "ifname": "ovs_eth0", "ip": "192.168.1.30", "mask": "255.255.255.0", "speed": 1000, "status": "connected", "use_dhcp": true },
                    { "ifname": "ovs_eth1", "ip": "", "mask": "", "speed": 0, "status": "disconnected", "use_dhcp": true },
                    { "ifname": "ovs_eth2", "ip": "", "mask": "", "speed": 0, "status": "disconnected", "use_dhcp": true }
                  ]
                }
                """);
            }

            if (api == "SYNO.Core.System" && method == "info" && form.TryGetValue("type", out var t) && t.Contains("network", StringComparison.OrdinalIgnoreCase))
            {
                return JsonOk("""
                {
                  "hostname": "DS418play",
                  "nif": [
                    { "id": "ovs_eth0", "mac": "00-11-32-AA-BB-01", "addr": "192.168.1.30" }
                  ]
                }
                """);
            }

            if (api == "SYNO.Core.Network.Ethernet" && method == "get")
            {
                var ifname = form["ifname"].Trim('"');
                requestedGetIfnames.Add(ifname);
                return ifname == "eth1"
                    ? JsonOk("""{"ifname":"eth1","mac_addr":"00-11-32-AA-BB-02"}""")
                    : JsonOk("""{"ifname":"ovs_eth1"}""");
            }

            if (api == "SYNO.Core.Network.Interface" && method == "list")
            {
                return JsonRaw("""{"success":true,"data":[{"ifname":"eth2","mac":"00-11-32-AA-BB-03"}]}""");
            }

            return JsonOk("{}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Network.Ethernet", "entry.cgi", 1, 2),
            ("SYNO.Core.System", "entry.cgi", 1, 3),
            ("SYNO.Core.Network.Interface", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var ifaces = await repo.ListEthernetInterfacesAsync(TestProfile, caps, TestSession);
        Assert.Equal(3, ifaces.Count);
        Assert.Equal("00-11-32-AA-BB-01", Assert.Single(ifaces, i => i.Id == "ovs_eth0").MacAddress);
        Assert.Equal("00-11-32-AA-BB-02", Assert.Single(ifaces, i => i.Id == "ovs_eth1").MacAddress);
        Assert.Equal("00-11-32-AA-BB-03", Assert.Single(ifaces, i => i.Id == "ovs_eth2").MacAddress);
        Assert.Contains("eth1", requestedGetIfnames);
    }

    [Fact]
    public void CurrentConnections_DetectsCurrentSessionViaDidCanBeKickedFalseAndLocalScopeWithoutMultiTagging()
    {
        // 1) DSM 返回 is_current_connected=false 但 did 精确一致时仍须锁定当前会话并禁自踢
        using var didWithFalseFlag = JsonDocument.Parse("""
        {
          "items": [
            { "who": "alice", "from": "192.168.1.50", "type": "HTTP/HTTPS", "time": "2026-12-27 02:00:00", "did": "did-789", "is_current_connected": false, "can_be_kicked": true },
            { "who": "alice", "from": "192.168.1.60", "type": "HTTP/HTTPS", "time": "2026-12-26 20:00:00", "did": "did-other", "is_current_connected": false, "can_be_kicked": true }
          ]
        }
        """);
        var resDid = DsmNasAdminRepository.ParseConnections(didWithFalseFlag.RootElement, currentSessionDid: "did-789", currentUsername: "alice");
        var curDid = Assert.Single(resDid, c => c.IsCurrent);
        Assert.Equal("did-789", curDid.Did);
        Assert.False(curDid.CanBeKicked);

        // 2) 无 did 且 DSM 将当前会话标为 can_be_kicked=false 时须准确识别 1 条
        using var canKickFalseDoc = JsonDocument.Parse("""
        {
          "items": [
            { "who": "alice", "from": "192.168.1.50", "type": "HTTP/HTTPS", "time": "2026-12-27 02:05:00", "descr": "FileStation", "is_current_connected": false, "can_be_kicked": false },
            { "who": "alice", "from": "192.168.1.51", "type": "HTTP/HTTPS", "time": "2026-12-26 11:00:00", "descr": "DSM", "is_current_connected": false, "can_be_kicked": true },
            { "who": "alice", "from": "192.168.1.52", "type": "SMB3", "time": "2026-12-26 12:00:00", "pid": 900, "is_current_connected": false, "can_be_kicked": true }
          ]
        }
        """);
        var resProtected = DsmNasAdminRepository.ParseConnections(canKickFalseDoc.RootElement, currentSessionDid: null, currentUsername: "alice");
        var curProtected = Assert.Single(resProtected, c => c.IsCurrent);
        Assert.Equal("192.168.1.50", curProtected.From);
        Assert.False(curProtected.CanBeKicked);

        // 3) 10 条会话全为 is_current_connected=false & can_be_kicked=true 且无 did 时，按本机 IP + FileStation 仅标记最新 1 条，绝不误标多条
        using var tenSessionsDoc = JsonDocument.Parse("""
        {
          "items": [
            { "who": "alice", "from": "192.168.1.50", "type": "HTTP/HTTPS", "time": "2026-12-27 02:10:00", "descr": "FileStation", "is_current_connected": false, "can_be_kicked": true },
            { "who": "alice", "from": "192.168.1.50", "type": "HTTP/HTTPS", "time": "2026-12-26 08:00:00", "descr": "DSM", "is_current_connected": false, "can_be_kicked": true },
            { "who": "alice", "from": "192.168.1.50", "type": "HTTP/HTTPS", "time": "2026-12-25 08:00:00", "descr": "FileStation", "is_current_connected": false, "can_be_kicked": true },
            { "who": "alice", "from": "192.168.1.99", "type": "HTTP/HTTPS", "time": "2026-12-27 01:00:00", "descr": "DSM", "is_current_connected": false, "can_be_kicked": true }
          ]
        }
        """);
        var localIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "192.168.1.50" };
        var resScoped = DsmNasAdminRepository.ParseConnections(
            tenSessionsDoc.RootElement, currentSessionDid: null, currentUsername: "alice", localClientIps: localIps, sessionScope: "FileStation");
        var curScoped = Assert.Single(resScoped, c => c.IsCurrent);
        Assert.Equal("2026-12-27 02:10:00", curScoped.Time);
        Assert.False(curScoped.CanBeKicked);
        Assert.Equal(3, resScoped.Count(c => !c.IsCurrent && c.CanBeKicked));
    }

    [Fact]
    public void TaskDisplayRules_LocalizesEventScriptRebootShutdownAndTriggerTokens()
    {
        Assert.Equal("AdminTaskTypeEvent", NasTaskDisplayRules.ClassifyTaskType("event_script").ResourceKey);
        Assert.Equal("AdminTaskTypePower", NasTaskDisplayRules.ClassifyTaskType("reboot").ResourceKey);
        Assert.Equal("AdminTaskTypePower", NasTaskDisplayRules.ClassifyTaskType("shutdown").ResourceKey);

        Assert.Equal("AdminTaskTriggerBootup", NasTaskDisplayRules.ClassifyNextTrigger("bootup").ResourceKey);
        Assert.Equal("AdminTaskTriggerShutdown", NasTaskDisplayRules.ClassifyNextTrigger("shutdown").ResourceKey);
        Assert.Equal("AdminTaskTriggerNever", NasTaskDisplayRules.ClassifyNextTrigger("never").ResourceKey);
        Assert.Equal("AdminTaskTriggerNever", NasTaskDisplayRules.ClassifyNextTrigger("-").ResourceKey);

        var normalSchedule = NasTaskDisplayRules.ClassifyNextTrigger("2026-12-28 03:00:00");
        Assert.Equal(string.Empty, normalSchedule.ResourceKey);
        Assert.Equal("2026-12-28 03:00:00", normalSchedule.RawFallback);

        Assert.Equal("AdminTaskActionServiceStart", NasTaskDisplayRules.ClassifyTaskAction("#schedule:service_start#").ResourceKey);
        Assert.Equal("AdminTaskActionServiceStop", NasTaskDisplayRules.ClassifyTaskAction("#schedule:service_stop#").ResourceKey);
        Assert.Equal("AdminTaskActionReboot", NasTaskDisplayRules.ClassifyTaskAction("#schedule:reboot#").ResourceKey);
        Assert.Equal("AdminTaskTypeScript", NasTaskDisplayRules.ClassifyTaskAction("User-defined script").ResourceKey);
        Assert.Equal("AdminTaskTypeRecycle", NasTaskDisplayRules.ClassifyTaskAction("#schedule:empty_recycle_bin#").ResourceKey);
        Assert.Equal("AdminTaskTypeBeep", NasTaskDisplayRules.ClassifyTaskAction("#schedule:beep_off#").ResourceKey);
        Assert.Equal("AdminTaskActionDefault", NasTaskDisplayRules.ClassifyTaskAction("#schedule:unknown_internal#").ResourceKey);
    }

    // =========================================================================
    // 测试辅助桩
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
        JsonRaw("{\"success\":true,\"data\":" + dataJson + "}");

    private static HttpResponseMessage JsonError(int code) =>
        JsonRaw("{\"success\":false,\"error\":{\"code\":" + code + "}}");

    private static HttpResponseMessage JsonRaw(string rawJson) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage BinaryOk(string mediaType, byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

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
