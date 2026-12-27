using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Application.Transfers;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Features.Photos;
using LanStash.Infrastructure.Features.Files;
using LanStash.Infrastructure.Features.Photos;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// Wave 1B File Station 与 Synology Photos 后端 API、预览分类、主动空间分析、防泄漏流及跨 NAS 安全门禁单元测试。
/// </summary>
public sealed class FilesAndPhotosApiTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "LabA", "192.168.1.50", 5001);
    private static readonly AuthSession TestSession = new("sid_test_token", "syno_csrf_token", null, IsPortalPort: false);

    private static CapabilitySet BuildAllCapabilities()
    {
        var apis = new[]
        {
            "SYNO.FileStation.Info",
            "SYNO.FileStation.List",
            "SYNO.FileStation.Thumb",
            "SYNO.FileStation.Download",
            "SYNO.FileStation.Upload",
            "SYNO.FileStation.CreateFolder",
            "SYNO.FileStation.Rename",
            "SYNO.FileStation.CopyMove",
            "SYNO.FileStation.Delete",
            "SYNO.FileStation.Search",
            "SYNO.FileStation.DirSize",
            "SYNO.FileStation.MD5",
            "SYNO.FileStation.Favorite",
            "SYNO.FileStation.BackgroundTask",
            "SYNO.FileStation.Sharing",
            "SYNO.FileStation.Compress",
            "SYNO.FileStation.Extract",
            "SYNO.FileStation.Property",
            "SYNO.FileStation.Property.ACLOwner",
            "SYNO.Core.ACL",
            "SYNO.FileStation.VirtualFolder",
            "SYNO.FileStation.Mount",
            "SYNO.FileStation.Mount.List",
            "SYNO.FileStation.VFS.Protocol",
            "SYNO.FileStation.VFS.Profile",
            "SYNO.FileStation.VFS.Connection",
            "SYNO.FileStation.Settings",
            "SYNO.Core.BandwidthControl",
            "SYNO.Foto.UserInfo",
            "SYNO.Foto.Setting.User",
            "SYNO.Foto.Setting.TeamSpace",
            "SYNO.Foto.Browse.Item",
            "SYNO.FotoTeam.Browse.Item",
            "SYNO.Foto.Browse.Folder",
            "SYNO.FotoTeam.Browse.Folder",
            "SYNO.Foto.Browse.Album",
            "SYNO.Foto.Browse.NormalAlbum",
            "SYNO.Foto.Browse.Person",
            "SYNO.FotoTeam.Browse.Person",
            "SYNO.Foto.Browse.Concept",
            "SYNO.FotoTeam.Browse.Concept",
            "SYNO.Foto.Browse.GeneralTag",
            "SYNO.FotoTeam.Browse.GeneralTag",
            "SYNO.Foto.Search.Search",
            "SYNO.FotoTeam.Search.Search",
            "SYNO.Foto.BackgroundTask.File",
            "SYNO.FotoTeam.BackgroundTask.File",
            "SYNO.Foto.BackgroundTask.Info",
            "SYNO.Foto.Sharing.Misc",
            "SYNO.Foto.Sharing.Passphrase",
            "SYNO.Foto.Upload.Item",
            "SYNO.FotoTeam.Upload.Item",
            "SYNO.Foto.Download",
            "SYNO.FotoTeam.Download",
            "SYNO.Foto.Index",
            "SYNO.FotoTeam.Index",
        };

        var dict = new Dictionary<string, ApiCapability>(StringComparer.Ordinal);
        foreach (var api in apis)
        {
            dict[api] = new ApiCapability(api, "entry.cgi", 1, 7, DsmRequestFormat.Json);
        }

        return new CapabilitySet(dict);
    }

    // ==================== 1. JFIF、预览分类、TS 嗅探与文本格式化 ====================

    [Fact]
    public void PreviewClassifierSupportsJfifHeicOfficeArchiveAndSniffsTsPackets()
    {
        var jfif = new FileItem("holiday.jfif", "/photos/holiday.jfif", false);
        Assert.True(jfif.IsImage);
        Assert.True(jfif.SupportsThumbnail);
        Assert.Equal(FilePreviewKind.Image, FilePreviewClassifier.Classify(jfif));
        Assert.Equal("image/jpeg", FilePreviewClassifier.GetMediaContentType(jfif.Name, FilePreviewKind.Image));
        Assert.True(PhotoItem.IsSupportedPhotoExtension("holiday.jfif"));

        Assert.Equal(FilePreviewKind.Image, FilePreviewClassifier.Classify("pic.heic"));
        Assert.Equal(FilePreviewKind.Image, FilePreviewClassifier.Classify("pic.heif"));
        Assert.Equal(FilePreviewKind.Image, FilePreviewClassifier.Classify("pic.webp"));
        Assert.Equal(FilePreviewKind.Pdf, FilePreviewClassifier.Classify("manual.pdf"));
        Assert.Equal(FilePreviewKind.OfficeReadOnly, FilePreviewClassifier.Classify("report.docx"));
        Assert.Equal(FilePreviewKind.OfficeReadOnly, FilePreviewClassifier.Classify("sheet.xlsx"));
        Assert.Equal(FilePreviewKind.OfficeReadOnly, FilePreviewClassifier.Classify("slides.pptx"));
        Assert.Equal(FilePreviewKind.Archive, FilePreviewClassifier.Classify("backup.7z"));
        Assert.Equal(FilePreviewKind.Archive, FilePreviewClassifier.Classify("disk.iso"));
        Assert.Equal(FilePreviewKind.Archive, FilePreviewClassifier.Classify("logs.tbz"));
        Assert.Equal(FilePreviewKind.TextCode, FilePreviewClassifier.Classify("config.json"));
        Assert.Equal(FilePreviewKind.Audio, FilePreviewClassifier.Classify("track.flac"));
        Assert.Equal(FilePreviewKind.Unsupported, FilePreviewClassifier.Classify("folder", isDirectory: true));

        // 构造 188 字节步长 MPEG-TS 同步包（0x47 重复 3 次）应识别为 Video
        var tsVideoBytes = new byte[188 * 3 + 10];
        tsVideoBytes[0] = 0x47;
        tsVideoBytes[188] = 0x47;
        tsVideoBytes[376] = 0x47;
        Assert.True(FilePreviewClassifier.RequiresContentSniffing("clip.ts"));
        Assert.Equal(FilePreviewKind.Video, FilePreviewClassifier.Classify("clip.ts", false, tsVideoBytes));

        // TypeScript 源码文本应识别为 TextCode
        var tsCodeBytes = Encoding.UTF8.GetBytes("export const answer: number = 42;\n");
        Assert.Equal(FilePreviewKind.TextCode, FilePreviewClassifier.Classify("app.ts", false, tsCodeBytes));
    }

    [Fact]
    public void TextDocumentFormatterFormatsValidJsonAndXmlAndReportsCleanErrors()
    {
        var jsonOk = TextDocumentFormatter.FormatJson("""{"title":"测试","items":[1,2]}""");
        Assert.True(jsonOk.Success);
        Assert.NotNull(jsonOk.FormattedText);
        Assert.Contains("\"title\": \"测试\"", jsonOk.FormattedText);
        Assert.Contains('\n', jsonOk.FormattedText);

        var jsonErr = TextDocumentFormatter.FormatJson("{invalid json");
        Assert.False(jsonErr.Success);
        Assert.Null(jsonErr.FormattedText);
        Assert.False(string.IsNullOrWhiteSpace(jsonErr.ErrorMessage));

        var xmlOk = TextDocumentFormatter.FormatXml("<root><item id=\"1\">hi</item></root>");
        Assert.True(xmlOk.Success);
        Assert.NotNull(xmlOk.FormattedText);
        Assert.DoesNotContain("<?xml", xmlOk.FormattedText);
        Assert.Contains("  <item id=\"1\">hi</item>", xmlOk.FormattedText);

        var xmlWithDecl = TextDocumentFormatter.FormatXml("<?xml version=\"1.0\" encoding=\"utf-8\"?><root><a/></root>");
        Assert.True(xmlWithDecl.Success);
        Assert.Contains("<?xml", xmlWithDecl.FormattedText);

        var xmlErr = TextDocumentFormatter.FormatXml("<root><unclosed></root>");
        Assert.False(xmlErr.Success);
        Assert.False(string.IsNullOrWhiteSpace(xmlErr.ErrorMessage));
    }

    // ==================== 2. File Station 高级搜索 4 步生命周期 ====================

    [Fact]
    public async Task FileSearchRunsFull4StepLifecycleWithAllFiltersAndHasNotIndexShare()
    {
        var recordedCalls = new List<(string Method, Dictionary<string, string> Params)>();
        var listCallCount = 0;

        var handler = new RecordingHttpHandler(req =>
        {
            var form = ReadRequestParams(req);
            var method = form["method"];
            recordedCalls.Add((method, form));

            if (method == "start")
            {
                return JsonResponse("""{"success":true,"data":{"taskid":"search_42","has_not_index_share":true}}""");
            }

            if (method == "list")
            {
                listCallCount++;
                if (listCallCount == 1)
                {
                    return JsonResponse("""{"success":true,"data":{"finished":false,"offset":0,"total":0,"files":[]}}""");
                }

                if (listCallCount == 2)
                {
                    return JsonResponse("""{"success":true,"data":{"finished":true,"offset":0,"total":1,"files":[]}}""");
                }

                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "finished": true,
                    "offset": 0,
                    "total": 1,
                    "has_not_index_share": true,
                    "files": [
                      { "name": "budget.pdf", "path": "/docs/budget.pdf", "isdir": false, "additional": { "size": 1024 } }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var query = new FileSearchQuery(
            FolderPaths: ["/docs"],
            Pattern: "budget",
            Recursive: true,
            FileType: "file",
            SearchContent: true,
            Extension: ".pdf",
            SizeFrom: 100,
            SizeTo: 50000,
            Owner: "alice",
            Group: "users",
            ModifiedTimeFrom: 1700000000,
            ModifiedTimeTo: 1700099999,
            CreateTimeFrom: 1690000000,
            CreateTimeTo: 1690099999,
            AccessTimeFrom: 1700010000,
            AccessTimeTo: 1700020000);

        var result = await repo.SearchFilesAsync(TestProfile, BuildAllCapabilities(), TestSession, query);

        Assert.True(result.HasNotIndexShare);
        Assert.Single(result.Items);
        Assert.Equal("budget.pdf", result.Items[0].Name);

        var startCall = recordedCalls.First(c => c.Method == "start");
        Assert.Equal("\"pdf\"", startCall.Params["extension"]);
        Assert.Equal("\"alice\"", startCall.Params["owner"]);
        Assert.Equal("\"users\"", startCall.Params["group"]);
        Assert.Equal("true", startCall.Params["search_content"]);
        Assert.Equal("\"advance\"", startCall.Params["search_type"]);
        Assert.Equal("1700000000", startCall.Params["mtime_from"]);
        Assert.Equal("1690000000", startCall.Params["crtime_from"]);
        Assert.Equal("1700010000", startCall.Params["atime_from"]);

        // 必须依次执行 start -> list -> stop -> clean
        Assert.Contains(recordedCalls, c => c.Method == "stop");
        Assert.Contains(recordedCalls, c => c.Method == "clean");
    }

    [Fact]
    public async Task FileSearchCancellationStillStopsAndCleansNasSearchTask()
    {
        var methods = new List<string>();
        using var cts = new CancellationTokenSource();

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var method = p["method"];
            methods.Add(method);
            if (method == "start")
            {
                return JsonResponse("""{"success":true,"data":{"taskid":"search_cancel"}}""");
            }

            if (method == "list")
            {
                cts.Cancel();
                return JsonResponse("""{"success":true,"data":{"finished":false,"offset":0,"total":0,"files":[]}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var ex = await Record.ExceptionAsync(() =>
            repo.SearchFilesAsync(TestProfile, BuildAllCapabilities(), TestSession, new FileSearchQuery(["/docs"], "report"), ct: cts.Token));

        Assert.NotNull(ex);
        Assert.True(
            ex is OperationCanceledException or AppErrorException { Category: AppErrorCategory.Cancelled },
            $"Expected cancellation exception, got {ex.GetType().Name}: {ex.Message}");
        Assert.Contains("stop", methods);
        Assert.Contains("clean", methods);
    }

    // ==================== 3. 回收站列表与恢复 ====================

    [Fact]
    public async Task RecycleListSkipsDisabledSharesAndRestoreUsesCopyMoveV3WithReadBack()
    {
        var methods = new List<(string Api, string Method, Dictionary<string, string> Params)>();
        var restored = false;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p["api"];
            var method = p["method"];
            methods.Add((api, method, p));

            if (api == "SYNO.FileStation.List" && method == "list_share")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "offset": 0, "total": 2,
                    "shares": [
                      { "name": "docs", "path": "/docs", "isdir": true },
                      { "name": "norecycle", "path": "/norecycle", "isdir": true }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.FileStation.List" && method == "list")
            {
                var folder = p["folder_path"];
                if (folder.Contains("norecycle", StringComparison.Ordinal))
                {
                    return JsonResponse("""{"success":false,"error":{"code":408}}""");
                }

                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "offset": 0, "total": 1,
                    "files": [
                      { "name": "old.txt", "path": "/docs/#recycle/old.txt", "isdir": false, "additional": { "size": 12 } }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.FileStation.CopyMove" && method == "start")
            {
                Assert.Equal("3", p["version"]);
                Assert.Equal("true", p["remove_src"]);
                Assert.Equal("false", p["overwrite"]);
                return JsonResponse("""{"success":true,"data":{"taskid":"cm_1"}}""");
            }

            if (api == "SYNO.FileStation.CopyMove" && method == "status")
            {
                restored = true;
                return JsonResponse("""{"success":true,"data":{"finished":true}}""");
            }

            if (api == "SYNO.FileStation.List" && method == "getinfo")
            {
                var pathArg = p["path"];
                if (pathArg.Contains("/docs/old.txt", StringComparison.Ordinal) && restored)
                {
                    return JsonResponse("""{"success":true,"data":{"files":[{"name":"old.txt","path":"/docs/old.txt","isdir":false}]}}""");
                }

                // 回收站源路径已不存在
                return JsonResponse("""{"success":true,"data":{"files":[]}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var items = await repo.ListRecycleItemsAsync(TestProfile, BuildAllCapabilities(), TestSession);
        Assert.Single(items);
        Assert.Equal("/docs/#recycle/old.txt", items[0].Path);

        var restoreResult = await repo.RestoreFromRecycleAsync(
            TestProfile, BuildAllCapabilities(), TestSession,
            ["/docs/#recycle/old.txt"], "/docs");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, restoreResult.Status);
        Assert.Equal(1, restoreResult.Counts.Succeeded);
    }

    // ==================== 4. 归档防路径逃逸与逗号分隔选择解压 ====================

    [Fact]
    public async Task ArchiveListFiltersPathTraversalAndExtractSendsCommaSeparatedItemIds()
    {
        Dictionary<string, string>? extractParams = null;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var method = p["method"];

            if (method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "items": [
                      { "itemid": 1, "name": "safe.txt", "path": "docs/safe.txt", "is_dir": false, "size": 100 },
                      { "item_id": 2, "name": "sub.txt", "path": "docs/sub.txt", "is_dir": false, "size": 200 },
                      { "itemid": 3, "name": "evil", "path": "../../etc/passwd", "is_dir": false, "size": 50 },
                      { "itemid": 4, "name": "abs", "path": "/etc/shadow", "is_dir": false, "size": 50 },
                      { "itemid": 5, "name": "win", "path": "C:\\Windows\\win.ini", "is_dir": false, "size": 50 }
                    ]
                  }
                }
                """);
            }

            if (method == "start")
            {
                extractParams = p;
                return JsonResponse("""{"success":true,"data":{"taskid":"ext_9"}}""");
            }

            if (method == "status")
            {
                return JsonResponse("""{"success":true,"data":{"finished":true}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var entries = await repo.ListArchiveEntriesAsync(TestProfile, BuildAllCapabilities(), TestSession, "/docs/a.zip", password: "pw", codepage: "chs");

        Assert.Equal(2, entries.Count);
        Assert.Equal(1, entries[0].ItemId);
        Assert.Equal(2, entries[1].ItemId);

        var extractRes = await repo.ExtractArchiveAsync(
            TestProfile, BuildAllCapabilities(), TestSession,
            new ExtractArchiveOptions("/docs/a.zip", "/docs/out", Overwrite: true, KeepDir: false, CreateSubfolder: false, ItemIds: [1, 2, 3], Codepage: "chs", Password: "123"));

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, extractRes.Status);
        Assert.NotNull(extractParams);
        // 关键不变量：item_id 必须是逗号分隔字符串 "1,2,3"，非 JSON 数组 [1,2,3]
        Assert.Equal("\"1,2,3\"", extractParams!["item_id"]);
        Assert.Equal("\"chs\"", extractParams["codepage"]);
        Assert.Equal("\"123\"", extractParams["password"]);
        Assert.Equal("false", extractParams["keep_dir"]);
        Assert.Equal("true", extractParams["overwrite"]);
    }

    // ==================== 5. ACL real_path、自我拒绝预检与限速 notexist 保护 ====================

    [Fact]
    public async Task AclEnforcesRealPathBlocksSelfDeniedAndBandwidthPreservesNotExist()
    {
        var aclSetCalled = false;
        var bwMethod = string.Empty;
        var bwProtocol = string.Empty;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p["api"];
            var method = p["method"];

            if (api == "SYNO.Core.ACL" && method == "check_self_denied")
            {
                Assert.Equal("\"/volume1/docs\"", p["file_path"]);
                return JsonResponse("""{"success":true,"data":{"is_denied":true}}""");
            }

            if (api == "SYNO.Core.ACL" && method == "set")
            {
                aclSetCalled = true;
                return JsonResponse("""{"success":true,"data":{"finished":true}}""");
            }

            if (api == "SYNO.Core.BandwidthControl" && method == "list")
            {
                bwMethod = method;
                bwProtocol = p["protocol"];
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "total": 2,
                    "bandwidths": [
                      { "name": "alice", "owner_type": "local_user", "protocol": "FileStation", "policy": "notexist", "schedule_plan": "", "upload_limit_1": 0, "download_limit_1": 0 },
                      { "name": "bob", "owner_type": "local_user", "protocol": "FileStation", "policy": "disabled", "schedule_plan": "", "upload_limit_1": 0, "download_limit_1": 0 }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // 自我拒绝预检命中时必须阻断 SYNO.Core.ACL.set
        var aclReq = new FilePermissionWriteRequest(
            RealPath: "/volume1/docs",
            IsAclMode: true,
            ExplicitRules: [new FileAclRuleEdit("alice", "user", "deny", new FileAclRights(ReadData: true), new FileAclInheritance())]);
        var permResult = await repo.SetFilePermissionsAsync(TestProfile, BuildAllCapabilities(), TestSession, aclReq);

        Assert.Equal(MutationResultStatus.PermissionDenied, permResult.Status);
        Assert.False(aclSetCalled);

        // 非物理路径应拒绝
        await Assert.ThrowsAsync<AppErrorException>(() =>
            repo.CheckAclSelfDeniedAsync(TestProfile, BuildAllCapabilities(), TestSession, new FilePermissionWriteRequest("relative/path")));

        // BandwidthControl 必须使用 list 与首字母大写 "FileStation"，严格区分 notexist 与 disabled
        var rules = await repo.ListBandwidthRulesAsync(TestProfile, BuildAllCapabilities(), TestSession);
        Assert.Equal("list", bwMethod);
        Assert.Equal("\"FileStation\"", bwProtocol);
        Assert.Equal(BandwidthPolicyKind.NotExist, rules[0].Policy);
        Assert.Equal(BandwidthPolicyKind.Disabled, rules[1].Policy);

        // 严禁回写 notexist
        var badUpdate = await repo.UpdateBandwidthRuleAsync(
            TestProfile, BuildAllCapabilities(), TestSession,
            new BandwidthRuleUpdate("alice", "local_user", BandwidthPolicyKind.NotExist, string.Empty, 0, 0));
        Assert.Equal(MutationResultStatus.ConfirmedFailure, badUpdate.Status);
        Assert.Equal(MutationErrorCategory.Validation, badUpdate.ErrorCategory);
    }

    [Fact]
    public async Task AclSetSucceedsWithTaskIdAndReadBackWhenNotSelfDenied()
    {
        var seenMethods = new List<(string Api, string Method)>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p["api"];
            var method = p["method"];
            seenMethods.Add((api, method));

            if (api == "SYNO.Core.ACL" && method == "check_self_denied")
            {
                return JsonResponse("""{"success":true,"data":{"is_denied":false}}""");
            }

            if (api == "SYNO.Core.ACL" && method == "set")
            {
                return JsonResponse("""{"success":true,"data":{"task_id":"acl_task_1","finished":false}}""");
            }

            if (api == "SYNO.Core.ACL" && method == "status")
            {
                Assert.Equal("\"acl_task_1\"", p["task_id"]);
                return JsonResponse("""{"success":true,"data":{"finished":true}}""");
            }

            if (api == "SYNO.FileStation.Property.ACLOwner" && method == "get")
            {
                return JsonResponse("""{"success":true,"data":{"name":"alice","hasPrivilege":true}}""");
            }

            if (api == "SYNO.Core.ACL" && method == "get")
            {
                return JsonResponse("""{"success":true,"data":{"is_acl":true,"is_inherited":true,"acl_editable":true,"change_permission":true,"acl":[]}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var res = await repo.SetFilePermissionsAsync(
            TestProfile, BuildAllCapabilities(), TestSession,
            new FilePermissionWriteRequest(
                RealPath: "/volume1/docs",
                IsAclMode: true,
                OwnerName: "alice",
                ExplicitRules: [new FileAclRuleEdit("alice", "user", "allow", new FileAclRights(ReadData: true, WriteData: true), new FileAclInheritance())],
                Recursive: true));

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, res.Status);
        Assert.Contains(("SYNO.Core.ACL", "check_self_denied"), seenMethods);
        Assert.Contains(("SYNO.Core.ACL", "set"), seenMethods);
        Assert.Contains(("SYNO.Core.ACL", "status"), seenMethods);
        Assert.Contains(("SYNO.Core.ACL", "get"), seenMethods);
    }

    // ==================== 6. Sharing 编辑、Mount/ISO/VFS ====================

    [Fact]
    public async Task ShareUpdateRespectsPasswordIntentAndMountsAndVfsSendExpectedParameters()
    {
        var captured = new List<(string Api, string Method, Dictionary<string, string> Params)>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            captured.Add((p["api"], p["method"], p));
            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildAllCapabilities();

        // 保留密码时不发送 password 字段
        var keepRes = await repo.UpdateShareLinkAsync(TestProfile, caps, TestSession,
            new UpdateShareLinkRequest("lnk1", SharePasswordIntent.Keep, DateExpiredIntent: ShareDateIntent.Clear, ExpireTimes: 10, ProtectType: "user", ProtectUsers: ["alice"], PreviousProtectUsers: []));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, keepRes.Status);
        var editCall = captured.Single(c => c.Api == "SYNO.FileStation.Sharing" && c.Method == "edit");
        Assert.False(editCall.Params.ContainsKey("password"));
        Assert.Equal("\"0\"", editCall.Params["date_expired"]);
        Assert.Equal("10", editCall.Params["expire_times"]);
        Assert.Equal("""["alice"]""", editCall.Params["new_protect_users"]);

        // 远程挂载 CIFS + ISO 挂载 + VFS 创建/连接/断开
        var cifsRes = await repo.MountRemoteFolderAsync(TestProfile, caps, TestSession,
            new RemoteMountRequest("cifs", "192.168.1.99", "share/data", "/docs/mnt", Account: "u1", Password: "p1"));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, cifsRes.Status);
        var mountCall = captured.Single(c => c.Api == "SYNO.FileStation.Mount" && c.Method == "mount_remote");
        Assert.Equal("\"CIFS\"", mountCall.Params["mount_type"]);
        Assert.Equal("\"//192.168.1.99/share/data\"", mountCall.Params["server_ip"]);

        var isoRes = await repo.MountIsoAsync(TestProfile, caps, TestSession, "/docs/os.iso", "/docs/iso_mnt");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, isoRes.Status);

        var vfsCreate = await repo.CreateVfsProfileAsync(TestProfile, caps, TestSession,
            new VfsProfileCreateRequest("sftp", "files.example.com", 22, "Remote", "u1", "secret"));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, vfsCreate.Status);

        var vfsConn = await repo.ConnectVfsProfileAsync(TestProfile, caps, TestSession, "prof_1");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, vfsConn.Status);
    }

    // ==================== 7. StorageAnalysisEngine（含 .jfif 归类与 MD5 重复检测） ====================

    [Fact]
    public async Task StorageAnalysisEngineClassifiesJfifAsPhotosAndDetectsMd5Duplicates()
    {
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p["api"];
            var method = p["method"];

            if (api == "SYNO.FileStation.List" && method == "list_share")
            {
                return JsonResponse("""{"success":true,"data":{"offset":0,"total":1,"shares":[{"name":"media","path":"/media","isdir":true}]}}""");
            }

            if (api == "SYNO.FileStation.List" && method == "list")
            {
                return JsonResponse($$"""
                {
                  "success": true,
                  "data": {
                    "offset": 0, "total": 3,
                    "files": [
                      { "name": "a.jfif", "path": "/media/a.jfif", "isdir": false, "additional": { "size": 5000, "owner": {"user":"alice","group":"users","uid":1,"gid":1}, "time": {"atime":{{nowSec}},"mtime":{{nowSec}},"ctime":{{nowSec}},"crtime":{{nowSec}}} } },
                      { "name": "a_copy.jfif", "path": "/media/a_copy.jfif", "isdir": false, "additional": { "size": 5000, "owner": {"user":"alice","group":"users","uid":1,"gid":1}, "time": {"atime":{{nowSec}},"mtime":{{nowSec}},"ctime":{{nowSec}},"crtime":{{nowSec}}} } },
                      { "name": "movie.mp4", "path": "/media/movie.mp4", "isdir": false, "additional": { "size": 90000, "owner": {"user":"bob","group":"users","uid":2,"gid":1}, "time": {"atime":{{nowSec}},"mtime":{{nowSec}},"ctime":{{nowSec}},"crtime":{{nowSec}}} } }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.FileStation.MD5" && method == "start")
            {
                return JsonResponse("""{"success":true,"data":{"taskid":"md5_1"}}""");
            }

            if (api == "SYNO.FileStation.MD5" && method == "status")
            {
                return JsonResponse("""{"success":true,"data":{"finished":true,"md5":"abc123deadbeef"}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var engine = new StorageAnalysisEngine(repo);
        var report = await engine.AnalyzeAsync(TestProfile, BuildAllCapabilities(), TestSession);

        Assert.Equal(3, report.TotalFileCount);
        Assert.Equal(100000, report.TotalUsedBytes);

        var photosCat = report.FileTypes.Single(c => c.Kind == StorageAnalysisCategoryKind.Photos);
        Assert.Equal(2, photosCat.FileCount);
        Assert.Equal(10000, photosCat.UsedBytes);

        Assert.Single(report.PotentialDuplicates);
        Assert.Equal("abc123deadbeef", report.PotentialDuplicates[0].Md5Hash);
        Assert.Equal(5000, report.PotentialDuplicates[0].ReclaimableBytes);
        Assert.Equal(2, report.Owners.Count);
        Assert.Equal("movie.mp4", report.LargeFiles[0].Name);
    }

    // ==================== 8. FileBrowserController 前进/后退/Recent/排序分组/跨 NAS 移动保护 ====================

    [Fact]
    public async Task FileBrowserControllerSupportsBackForwardRecentPersistenceAndSafeCrossNasMove()
    {
        var tempStorePath = Path.Combine(Path.GetTempPath(), $"lanstash-recent-{Guid.NewGuid():N}.json");
        var deletedPaths = new List<string>();
        try
        {
            var handler = new RecordingHttpHandler(req =>
            {
                if (req.Content is MultipartFormDataContent)
                {
                    return JsonResponse("""{"success":true,"data":{}}""");
                }

                var p = ReadRequestParams(req);
                var api = p["api"];
                var method = p["method"];

                if (api == "SYNO.FileStation.List" && method == "list_share")
                {
                    return JsonResponse("""{"success":true,"data":{"offset":0,"total":1,"shares":[{"name":"docs","path":"/docs","isdir":true}]}}""");
                }

                if (api == "SYNO.FileStation.List" && method == "list")
                {
                    return JsonResponse("""{"success":true,"data":{"offset":0,"total":1,"files":[{"name":"a.txt","path":"/docs/a.txt","isdir":false,"additional":{"size":5,"owner":{"user":"alice","group":"users","uid":1,"gid":1}}}]}}""");
                }

                if (api == "SYNO.FileStation.Download")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")),
                    };
                }

                if (api == "SYNO.FileStation.Upload")
                {
                    return JsonResponse("""{"success":true,"data":{}}""");
                }

                if (api == "SYNO.FileStation.List" && method == "getinfo")
                {
                    // 模拟目标路径已存在（用于 Skip 冲突分支）或验证成功
                    if (p["path"].Contains("/dest/conflict.txt", StringComparison.Ordinal))
                    {
                        return JsonResponse("""{"success":true,"data":{"files":[{"name":"conflict.txt","path":"/dest/conflict.txt","isdir":false,"additional":{"size":5}}]}}""");
                    }

                    if (p["path"].Contains("/dest/a.txt", StringComparison.Ordinal))
                    {
                        return JsonResponse("""{"success":true,"data":{"files":[{"name":"a.txt","path":"/dest/a.txt","isdir":false,"additional":{"size":5}}]}}""");
                    }

                    return JsonResponse("""{"success":true,"data":{"files":[]}}""");
                }

                if (api == "SYNO.FileStation.Delete" && method == "start")
                {
                    deletedPaths.Add(p["path"]);
                    return JsonResponse("""{"success":true,"data":{"taskid":"del_1"}}""");
                }

                if (api == "SYNO.FileStation.Delete" && method == "status")
                {
                    return JsonResponse("""{"success":true,"data":{"finished":true}}""");
                }

                return JsonResponse("""{"success":true,"data":{}}""");
            });

            var repo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
            var transferCenter = new TransferCenter();
            var recentStore = new RecentFilesStore(tempStorePath);
            var controller = new FileBrowserController(repo, transferCenter, recentStore);

            var owner1 = new WorkspaceOwner(TestProfile.Id, "alice", 1);
            var lease = new WorkspaceOwnerLease(owner1, () => owner1);
            var ws1 = new ConnectedWorkspaceContext(TestProfile, TestProfile, BuildAllCapabilities(), TestSession, DesktopAppPrivileges.None, ConnectionRoute.Local, lease.Owner, lease);
            var targetProfile = new NasProfile(Guid.NewGuid(), "LabB", "192.168.1.60", 5001);
            var owner2 = new WorkspaceOwner(targetProfile.Id, "bob", 1);
            var lease2 = new WorkspaceOwnerLease(owner2, () => owner2);
            var ws2 = new ConnectedWorkspaceContext(targetProfile, targetProfile, BuildAllCapabilities(), TestSession, DesktopAppPrivileges.None, ConnectionRoute.Local, lease2.Owner, lease2);

            await controller.LoadDirectoryAsync(ws1, "/docs");
            Assert.True(controller.CanGoBack);
            Assert.False(controller.CanGoForward);

            await controller.GoBackAsync(ws1);
            Assert.Equal("/", controller.CurrentPath);
            Assert.True(controller.CanGoForward);

            await controller.GoForwardAsync(ws1);
            Assert.Equal("/docs", controller.CurrentPath);

            // Recent 持久化与移除/清空
            controller.RecordRecent(new FileItem("a.txt", "/docs/a.txt", false, Size: 5));
            var reloadedStore = new RecentFilesStore(tempStorePath);
            Assert.Single(reloadedStore.GetItems(TestProfile.Id));
            Assert.True(controller.RemoveRecentItem("/docs/a.txt"));
            Assert.Empty(controller.RecentItems);
            controller.RecordRecent(new FileItem("b.txt", "/docs/b.txt", false, Size: 10));
            await controller.ClearRecentAsync();
            Assert.Empty(controller.RecentItems);

            // 跨 NAS 移动：存在跳过项时严禁删除源
            var skippedMove = await controller.CrossNasMoveAsync(
                ws1, ws2,
                [new FileItem("conflict.txt", "/docs/conflict.txt", false, Size: 5)],
                "/dest",
                confirmDeleteSourceAfterVerifiedTransfer: true,
                conflictResolution: FileConflictResolution.Skip);
            Assert.Equal(1, skippedMove.SkippedFiles);
            Assert.Equal(0, skippedMove.SourceDeletedCount);
            Assert.Empty(deletedPaths);

            // 跨 NAS 移动：未显式确认时不删源，但报告已核验可删路径
            var unconfirmedMove = await controller.CrossNasMoveAsync(
                ws1, ws2,
                [new FileItem("a.txt", "/docs/a.txt", false, Size: 5)],
                "/dest",
                confirmDeleteSourceAfterVerifiedTransfer: false,
                conflictResolution: FileConflictResolution.Overwrite);
            Assert.Equal(1, unconfirmedMove.TransferredFiles);
            Assert.Equal(0, unconfirmedMove.SourceDeletedCount);
            Assert.Single(unconfirmedMove.VerifiedSourcePathsReadyToDelete);
            Assert.Empty(deletedPaths);

            // 跨 NAS 移动：100% 回读核验且显式确认后才删源
            var confirmedMove = await controller.CrossNasMoveAsync(
                ws1, ws2,
                [new FileItem("a.txt", "/docs/a.txt", false, Size: 5)],
                "/dest",
                confirmDeleteSourceAfterVerifiedTransfer: true,
                conflictResolution: FileConflictResolution.Overwrite);
            Assert.Equal(MutationResultStatus.ConfirmedSuccess, confirmedMove.Mutation.Status);
            Assert.Equal(1, confirmedMove.SourceDeletedCount);
            Assert.Single(deletedPaths);

            // 排序（按 Owner）与分组（按 Type）
            controller.SortField = FileSortField.Owner;
            controller.SortDescending = true;
            controller.GroupingMode = FileGroupingMode.Type;
            var groups = controller.ApplySortAndGroup(
            [
                new FileItem("img.jfif", "/docs/img.jfif", false, Size: 10, Owner: new FileOwnerInfo("alice", "users", 1, 1)),
                new FileItem("note.md", "/docs/note.md", false, Size: 20, Owner: new FileOwnerInfo("zoe", "users", 2, 1)),
            ]);
            Assert.Equal(2, groups.Count);
            Assert.Contains(groups, g => g.GroupKey == "Image");
            Assert.Contains(groups, g => g.GroupKey == "Document");

            // 多选 ZIP 下载流
            await using var zipStream = await repo.OpenDownloadZipStreamAsync(TestProfile, BuildAllCapabilities(), TestSession, ["/docs/a.txt", "/docs/b.txt"]);
            var zipBuf = new byte[5];
            Assert.Equal(5, await zipStream.ReadAsync(zipBuf));
        }
        finally
        {
            if (File.Exists(tempStorePath))
            {
                File.Delete(tempStorePath);
            }
        }
    }

    // ==================== 9. Synology Photos 下载流释放防泄漏 ====================

    [Fact]
    public async Task PhotosOpenDownloadStreamDisposesInnerStreamResponseAndClientCleanly()
    {
        var handlerDisposed = false;
        var innerStreamDisposed = false;

        var trackingContent = new TrackingStreamContent([1, 2, 3, 4], () => innerStreamDisposed = true);
        var trackingHandler = new TrackingDisposableHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = trackingContent },
            () => handlerDisposed = true);

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(trackingHandler, disposeHandler: true));
        var stream = await repo.OpenDownloadStreamAsync(TestProfile, BuildAllCapabilities(), TestSession, PhotoSpace.Personal, [101]);

        var buffer = new byte[4];
        var read = await stream.ReadAsync(buffer);
        Assert.Equal(4, read);
        Assert.False(handlerDisposed);
        Assert.False(innerStreamDisposed);

        await stream.DisposeAsync();
        Assert.True(innerStreamDisposed);
        Assert.True(handlerDisposed);
    }

    // ==================== 10. Synology Photos 801 空间检测、EXIF、duration ms->s 与全量管理 API ====================

    [Fact]
    public async Task PhotosCheckSpacesHandles801AndHidesSwitcherWhenOnlyOneSpaceAvailable()
    {
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            return p["api"] switch
            {
                "SYNO.Foto.UserInfo" => JsonResponse("""{"success":true,"data":{"enabled":true,"id":7,"is_admin":false,"name":"alice"}}"""),
                "SYNO.Foto.Setting.User" => JsonResponse("""{"success":true,"data":{"enable_home_service":true,"team_space_permission":"none"}}"""),
                "SYNO.Foto.Setting.TeamSpace" => JsonResponse("""{"success":false,"error":{"code":801}}"""),
                _ => JsonResponse("""{"success":true,"data":{}}"""),
            };
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var availability = await repo.CheckAvailableSpacesAsync(TestProfile, BuildAllCapabilities(), TestSession);

        Assert.True(availability.PersonalSpaceEnabled);
        Assert.False(availability.SharedSpaceEnabled);
        Assert.True(availability.SharedSpaceDisabledBy801);
        Assert.Single(availability.AvailableSpaces);
        Assert.False(availability.ShouldShowSpaceSwitcher);
    }

    [Fact]
    public async Task PhotosParsesExifRatingTagsAndVideoDurationMillisecondsToSeconds()
    {
        var captured = new List<(string Api, string Method, Dictionary<string, string> Params)>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            captured.Add((p["api"], p["method"], p));
            return JsonResponse("""
            {
              "success": true,
              "data": {
                "list": [
                  {
                    "id": 888,
                    "filename": "clip.MOV",
                    "filesize": 2048000,
                    "time": 1760688000,
                    "indexed_time": 1760688001250,
                    "owner_user_id": 7,
                    "folder_id": 12,
                    "type": "video",
                    "additional": {
                      "description": "sunset",
                      "orientation": 6,
                      "rating": 5,
                      "resolution": { "width": 3840, "height": 2160 },
                      "thumbnail": { "cache_key": "888_k" },
                      "video_meta": { "duration": 27400 },
                      "exif": { "camera": "Sony A7M4", "lens": "FE 35mm F1.4", "aperture": "f/1.4", "exposure_time": "1/500", "iso": "200", "focal_length": "35 mm" },
                      "tag": [{ "id": 3, "name": "travel" }],
                      "gps": { "latitude": 31.23, "longitude": 121.47 },
                      "address": { "country": "CN", "city": "Shanghai" }
                    }
                  }
                ]
              }
            }
            """);
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var items = await repo.ListItemsAsync(
            TestProfile, BuildAllCapabilities(), TestSession,
            new PhotoItemQuery(PhotoSpace.Personal, Offset: 0, Limit: 50, Rating: 5, Type: "video", TagId: 3, StartTimeUnixSeconds: 1700000000, EndTimeUnixSeconds: 1800000000));

        Assert.Single(items);
        var item = items[0];
        Assert.Equal(27.4, item.VideoDurationSeconds!.Value, 3);
        Assert.Equal("Sony A7M4", item.Camera);
        Assert.Equal("FE 35mm F1.4", item.Lens);
        Assert.Equal("f/1.4", item.Aperture);
        Assert.Equal("1/500", item.ExposureTime);
        Assert.Equal("200", item.Iso);
        Assert.Equal("35 mm", item.FocalLength);
        Assert.Equal(5, item.Rating);
        Assert.Equal(6, item.Orientation);
        Assert.Single(item.Tags!);
        Assert.Equal("travel", item.Tags![0].Name);
        Assert.Equal("Shanghai", item.City);

        // 带评分筛选走 list_with_filter v2
        var call = Assert.Single(captured);
        Assert.Equal("list_with_filter", call.Method);
        Assert.Equal("2", call.Params["version"]);
        Assert.Equal("[5]", call.Params["rating"]);
        Assert.Equal("[1]", call.Params["item_type"]);
    }

    [Fact]
    public async Task PhotosManagementApisCoverAlbumsFoldersTagsPeopleSharingTasksReindexAndSplitUpload()
    {
        var calls = new List<(string Api, string Method, Dictionary<string, string> Params)>();
        var failAlbumAdd = false;

        var handler = new RecordingHttpHandler(req =>
        {
            if (req.Content is MultipartFormDataContent)
            {
                calls.Add(("SYNO.Foto.Upload.Item", "upload", new Dictionary<string, string>()));
                return JsonResponse("""{"success":true,"data":{"id":9001}}""");
            }

            var p = ReadRequestParams(req);
            var api = p["api"];
            var method = p["method"];
            calls.Add((api, method, p));

            if (api == "SYNO.Foto.Browse.NormalAlbum" && method == "add_item" && failAlbumAdd)
            {
                return JsonResponse("""{"success":false,"error":{"code":105}}""");
            }

            if (api == "SYNO.Foto.Browse.GeneralTag" && method == "create")
            {
                return JsonResponse("""{"success":true,"data":{"tag":{"id":11,"name":"family"}}}""");
            }

            if (api == "SYNO.Foto.Browse.Folder" && method == "create")
            {
                return JsonResponse("""{"success":true,"data":{"folder":{"id":55,"name":"Trips","parent":1,"owner_user_id":7,"shared":false}}}""");
            }

            if (api == "SYNO.Foto.Sharing.Passphrase" && method == "set_shared")
            {
                return JsonResponse("""{"success":true,"data":{"passphrase":"pp_xyz","sharing_link":"https://nas/mo/sharing/pp_xyz"}}""");
            }

            if (api == "SYNO.Foto.BackgroundTask.Info" && method == "list_user_task")
            {
                return JsonResponse("""{"success":true,"data":{"list":[{"id":77,"operation":"copy","status":"processing","total":10,"completion":4,"error":0,"skip":0,"overwrite":0,"create_time":1760688000}]}}""");
            }

            if (api == "SYNO.Foto.Sharing.Misc" && method == "list_shared_with_me_album")
            {
                return JsonResponse("""{"success":true,"data":{"list":[{"id":301,"name":"Shared Album","shared":true,"passphrase":"p1","item_count":8}]}}""");
            }

            return JsonResponse("""{"success":true,"data":{"list":[]}}""");
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildAllCapabilities();

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RenameAlbumAsync(TestProfile, caps, TestSession, 10, "Summer")).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.AddItemsToAlbumAsync(TestProfile, caps, TestSession, 10, [1, 2])).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RemoveItemsFromAlbumAsync(TestProfile, caps, TestSession, 10, [2])).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.SetAlbumCoverAsync(TestProfile, caps, TestSession, 10, 1)).Status);

        var tag = await repo.CreateTagAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "family");
        Assert.NotNull(tag);
        Assert.Equal(11, tag!.Id);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.AddTagToItemsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [1], [11])).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RemoveTagFromItemsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [1], [11])).Status);

        var folder = await repo.CreateFolderAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 1, "Trips");
        Assert.NotNull(folder);
        Assert.Equal(55, folder!.Id);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RenameFolderAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 55, "Trips 2026")).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.MoveItemsToFolderAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [1], 55)).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.CopyItemsToFolderAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [1], 55)).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.DeleteFolderAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 55)).Status);

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RenamePersonAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 4, "Alice")).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.MergePeopleAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 4, [5, 6], "Alice")).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.SetItemRatingAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [1], 4)).Status);

        var sharedWithMe = await repo.ListSharedWithMeAsync(TestProfile, caps, TestSession);
        Assert.Single(sharedWithMe);
        var shareLink = await repo.CreatePhotoShareLinkAsync(TestProfile, caps, TestSession, 10, password: "pw", expirationUnixSeconds: 1800000000);
        Assert.True(shareLink.Enabled);
        Assert.Equal("pp_xyz", shareLink.Passphrase);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.DeletePhotoShareLinkAsync(TestProfile, caps, TestSession, 10)).Status);

        var bgTasks = await repo.ListBackgroundTasksAsync(TestProfile, caps, TestSession);
        Assert.Single(bgTasks);
        Assert.Equal(77, bgTasks[0].Id);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.AbortBackgroundTaskAsync(TestProfile, caps, TestSession, 77)).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.TriggerReindexAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "thumbnail")).Status);

        // 拆分式上传入册：当第 2 步 add_item 失败时保留 UploadedItemId=9001 且绝不重复上传文件
        failAlbumAdd = true;
        await using var ms = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);
        var splitResult = await repo.UploadPhotoToAlbumAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 1, 10, "photo.jfif", ms);
        Assert.True(splitResult.UploadedToLibrary);
        Assert.False(splitResult.AddedToAlbum);
        Assert.Equal(9001, splitResult.UploadedItemId);
        Assert.Equal(MutationResultStatus.PartialSuccess, splitResult.Mutation.Status);
        Assert.Single(calls, c => c.Api == "SYNO.Foto.Upload.Item");
    }

    // ==================== Test HTTP Helpers ====================

    private static Dictionary<string, string> ReadRequestParams(HttpRequestMessage request)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (request.Method == HttpMethod.Get && !string.IsNullOrEmpty(request.RequestUri?.Query))
        {
            var qs = HttpUtility.ParseQueryString(request.RequestUri.Query);
            foreach (string? key in qs.AllKeys)
            {
                if (key is not null)
                {
                    result[key] = qs[key] ?? string.Empty;
                }
            }

            return result;
        }

        if (request.Content is FormUrlEncodedContent)
        {
            var body = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var qs = HttpUtility.ParseQueryString(body);
            foreach (string? key in qs.AllKeys)
            {
                if (key is not null)
                {
                    result[key] = qs[key] ?? string.Empty;
                }
            }
        }

        return result;
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class TrackingDisposableHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder,
        Action onDisposed) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                onDisposed();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class TrackingStreamContent(byte[] data, Action onInnerStreamDisposed) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(data, 0, data.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = data.Length;
            return true;
        }

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new TrackingMemoryStream(data, onInnerStreamDisposed));

        private sealed class TrackingMemoryStream(byte[] bytes, Action onDisposed) : MemoryStream(bytes)
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    onDisposed();
                }

                base.Dispose(disposing);
            }
        }
    }
}
