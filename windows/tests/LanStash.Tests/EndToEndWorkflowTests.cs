using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Web;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Features.Containers;
using LanStash.Domain.Features.Downloads;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Domain.Features.Photos;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.Containers;
using LanStash.Infrastructure.Features.Downloads;
using LanStash.Infrastructure.Features.Files;
using LanStash.Infrastructure.Features.NasAdmin;
using LanStash.Infrastructure.Features.Photos;
using LanStash.Infrastructure.Features.VirtualMachines;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// 严格模拟真实 DSM 7.2.1 后端契约的端到端测试套件：
/// 使用程序生成的合成测试文件（静态 JPEG、Google/Samsung 内嵌 MP4 动态照片、HEIC、MP4、文本），
/// 全链路验证上传 -> 列表 -> 缩略图/流媒体预览/动态片段抽取 -> 元数据更新 -> 删除 -> 回读校验，
/// 并对本轮修复的 Photos / Package Center / Chat / FileStation / Download / Container / VMM / NAS Admin 契约逐项强校验。
/// </summary>
public sealed class EndToEndWorkflowTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "LabStrict721", "192.168.10.20", 5001);
    private static readonly AuthSession TestSession = new("sid_e2e_strict", "syno_csrf_e2e", null, IsPortalPort: false);

    // ==================== 合成测试载荷工厂 ====================

    private static byte[] CreateMinimalJpegBytes() =>
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
        0xFF, 0xDB, 0x00, 0x04, 0x00, 0x10,
        0xFF, 0xD9,
    ];

    private static byte[] CreateSyntheticMp4Bytes(int sizeBytes = 4096)
    {
        var mp4 = new byte[sizeBytes];
        // ftyp box (24 bytes): size=24, "ftyp", major="mp42"
        mp4[3] = 24;
        Encoding.ASCII.GetBytes("ftypmp42\0\0\0\0mp42isom").CopyTo(mp4, 4);
        // moov box header at offset 24
        var moovLen = sizeBytes - 24;
        mp4[24] = (byte)((moovLen >> 24) & 0xFF);
        mp4[25] = (byte)((moovLen >> 16) & 0xFF);
        mp4[26] = (byte)((moovLen >> 8) & 0xFF);
        mp4[27] = (byte)(moovLen & 0xFF);
        Encoding.ASCII.GetBytes("moov").CopyTo(mp4, 28);
        for (var i = 32; i < mp4.Length; i++)
        {
            mp4[i] = (byte)((i * 31) & 0xFF);
        }

        return mp4;
    }

    private static byte[] CreateGoogleV2MotionPhotoJpeg(byte[] mp4Payload)
    {
        var xmp = $"""
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description xmlns:GCamera="http://ns.google.com/photos/1.0/camera/"
                                 xmlns:Container="http://ns.google.com/photos/1.0/container/"
                                 xmlns:Item="http://ns.google.com/photos/1.0/container/item/"
                                 GCamera:MotionPhoto="1"
                                 GCamera:MotionPhotoVersion="1">
                  <Container:Directory>
                    <rdf:Seq>
                      <rdf:li rdf:parseType="Resource">
                        <Container:Item Item:Mime="image/jpeg" Item:Semantic="Primary" />
                      </rdf:li>
                      <rdf:li rdf:parseType="Resource">
                        <Container:Item Item:Mime="video/mp4" Item:Semantic="MotionPhoto" Item:Length="{mp4Payload.Length}" />
                      </rdf:li>
                    </rdf:Seq>
                  </Container:Directory>
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            """;
        var xmpBytes = Encoding.UTF8.GetBytes(xmp);
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8, 0xFF, 0xE1]);
        var segLen = xmpBytes.Length + 2;
        ms.WriteByte((byte)((segLen >> 8) & 0xFF));
        ms.WriteByte((byte)(segLen & 0xFF));
        ms.Write(xmpBytes);
        ms.Write([0xFF, 0xD9]);
        ms.Write(mp4Payload);
        return ms.ToArray();
    }

    private static byte[] CreateLegacyMicroVideoJpeg(byte[] mp4Payload)
    {
        var xmp = $"""<x:xmpmeta GCamera:MicroVideo="1" GCamera:MicroVideoOffset="{mp4Payload.Length}" />""";
        var xmpBytes = Encoding.UTF8.GetBytes(xmp);
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8, 0xFF, 0xE1]);
        var segLen = xmpBytes.Length + 2;
        ms.WriteByte((byte)((segLen >> 8) & 0xFF));
        ms.WriteByte((byte)(segLen & 0xFF));
        ms.Write(xmpBytes);
        ms.Write([0xFF, 0xD9]);
        ms.Write(mp4Payload);
        return ms.ToArray();
    }

    private static byte[] CreateSamsungMotionPhotoJpeg(byte[] mp4Payload)
    {
        using var ms = new MemoryStream();
        ms.Write(CreateMinimalJpegBytes());
        ms.Write(Encoding.ASCII.GetBytes("MotionPhoto_Data"));
        ms.Write(mp4Payload);
        return ms.ToArray();
    }

    private static byte[] CreateSyntheticHeicBytes()
    {
        var data = new byte[128];
        data[3] = 24;
        Encoding.ASCII.GetBytes("ftypheic\0\0\0\0mif1heic").CopyTo(data, 4);
        return data;
    }

    // ==================== 1. MotionPhotoExtractor 全格式与边界测试 ====================

    [Fact]
    public void MotionPhotoExtractor_ExtractsAllFormatsAndRejectsInvalidPayloads()
    {
        var expectedMp4 = CreateSyntheticMp4Bytes(4096);

        var v2 = MotionPhotoExtractor.TryExtractEmbeddedMp4(CreateGoogleV2MotionPhotoJpeg(expectedMp4));
        Assert.NotNull(v2);
        Assert.Equal(expectedMp4, v2);

        var legacy = MotionPhotoExtractor.TryExtractEmbeddedMp4(CreateLegacyMicroVideoJpeg(expectedMp4));
        Assert.NotNull(legacy);
        Assert.Equal(expectedMp4, legacy);

        var samsung = MotionPhotoExtractor.TryExtractEmbeddedMp4(CreateSamsungMotionPhotoJpeg(expectedMp4));
        Assert.NotNull(samsung);
        Assert.Equal(expectedMp4, samsung);

        // 无 XMP 标记、仅 JPEG EOI 后紧跟 MP4 尾部时亦应命中兜底扫描
        using var bareTrailer = new MemoryStream();
        bareTrailer.Write(CreateMinimalJpegBytes());
        bareTrailer.Write(expectedMp4);
        var fallback = MotionPhotoExtractor.TryExtractEmbeddedMp4(bareTrailer.ToArray());
        Assert.NotNull(fallback);
        Assert.Equal(expectedMp4, fallback);

        // 普通静态 JPEG 与过小/畸形数据必须返回 null
        Assert.Null(MotionPhotoExtractor.TryExtractEmbeddedMp4(CreateMinimalJpegBytes()));
        Assert.Null(MotionPhotoExtractor.TryExtractEmbeddedMp4([]));
        Assert.Null(MotionPhotoExtractor.TryExtractEmbeddedMp4(CreateGoogleV2MotionPhotoJpeg(CreateSyntheticMp4Bytes(512))));
    }

    // ==================== 2. Photos 全链路 E2E（生成 -> 上传 -> 预览/动态抽取 -> 更新 -> 分享 -> 删除 -> 回读） ====================

    [Fact]
    public async Task PhotosEndToEnd_UploadPreviewExtractMotionUpdateShareAndDelete_StrictlyEnforcesDsm721Contracts()
    {
        var embeddedMp4 = CreateSyntheticMp4Bytes(4096);
        var motionPhotoBytes = CreateGoogleV2MotionPhotoJpeg(embeddedMp4);
        var staticPhotoBytes = CreateMinimalJpegBytes();
        var liveVideoUnitBytes = CreateSyntheticMp4Bytes(3072);

        var itemsById = new Dictionary<long, (string Name, byte[] Bytes, string Type, int Rating, string Desc, long FolderId)>();
        long nextId = 500;
        var shareSequence = new List<string>();
        var lastStreamingParams = new Dictionary<string, string>();
        var lastDeleteParams = new Dictionary<string, string>();
        var lastThumbParams = new Dictionary<string, string>();
        var lastUploadUrlQuery = string.Empty;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p.GetValueOrDefault("api", string.Empty);
            var method = p.GetValueOrDefault("method", string.Empty);

            if (api == "SYNO.Foto.Upload.Item")
            {
                lastUploadUrlQuery = req.RequestUri?.Query ?? string.Empty;
                // 严格校验：CGI multipart 必须在 URL query 带上 api/version/method，正文带 mtime
                Assert.Contains("api=SYNO.Foto.Upload.Item", lastUploadUrlQuery, StringComparison.Ordinal);
                Assert.Contains($"method={method}", lastUploadUrlQuery, StringComparison.Ordinal);

                var multipartText = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
                Assert.True(
                    multipartText.Contains("name=\"mtime\"", StringComparison.Ordinal) ||
                    multipartText.Contains("name=mtime", StringComparison.Ordinal));

                var isMotion = multipartText.Contains("IMG_6541.JPG", StringComparison.Ordinal);
                var folderId = method == "upload_to_folder" ? 88L : 1L;
                if (method == "upload_to_folder")
                {
                    Assert.True(
                        multipartText.Contains("name=\"target_folder_id\"", StringComparison.Ordinal) ||
                        multipartText.Contains("name=target_folder_id", StringComparison.Ordinal));
                }
                else
                {
                    Assert.Equal("upload", method);
                    Assert.Contains("PhotoLibrary", multipartText, StringComparison.Ordinal);
                }

                var id = ++nextId;
                itemsById[id] = isMotion
                    ? ("IMG_6541.JPG", motionPhotoBytes, "live", 0, string.Empty, folderId)
                    : ("TEST_STATIC.JPG", staticPhotoBytes, "photo", 0, string.Empty, folderId);

                return JsonResponse($$$"""{"success":true,"data":{"id":{{{id}}},"action":"add"}}""");
            }

            if (api == "SYNO.Foto.Browse.Item" && method == "list")
            {
                Assert.Contains("\"rating\"", p.GetValueOrDefault("additional", string.Empty), StringComparison.Ordinal);
                var payload = JsonSerializer.Serialize(new
                {
                    success = true,
                    data = new
                    {
                        list = itemsById.Select(kv => new
                        {
                            id = kv.Key,
                            filename = kv.Value.Name,
                            filesize = kv.Value.Bytes.Length,
                            time = 1766500000L,
                            indexed_time = 1766500001000L,
                            owner_user_id = 1,
                            folder_id = kv.Value.FolderId,
                            type = kv.Value.Type,
                            additional = new
                            {
                                rating = kv.Value.Rating,
                                description = kv.Value.Desc,
                                thumbnail = new
                                {
                                    unit_id = kv.Key * 10,
                                    cache_key = $"ck_{kv.Key}",
                                    sm = "ready",
                                    m = "ready",
                                    xl = "ready",
                                },
                            },
                        }).ToArray(),
                    },
                });
                return JsonResponse(payload);
            }

            if (api == "SYNO.Foto.Browse.Unit" && method == "get")
            {
                // 单文件 Motion Photo 仅存在静态 photo 单元（无独立 video 单元）
                return JsonResponse("""{"success":true,"data":{"list":[{"id":9001,"type":"photo","live_type":"photo","filename":"IMG_6541.JPG"}]}}""");
            }

            if (api == "SYNO.Foto.Download" && method == "download")
            {
                if (p.TryGetValue("item_id", out var itemIdRaw) && itemIdRaw.Contains("999999", StringComparison.Ordinal))
                {
                    // 模拟 DSM HTTP 200 JSON 错误体，必须由客户端抛出 AppErrorException 而非把 JSON 当图片/视频流返回
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                var matchedId = itemsById.Keys.First(id => p.GetValueOrDefault("item_id", string.Empty).Contains(id.ToString(), StringComparison.Ordinal));
                var bytes = itemsById[matchedId].Bytes;
                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                return resp;
            }

            if (api == "SYNO.Foto.Streaming" && method == "streaming")
            {
                lastStreamingParams = p;
                // 严格校验普通视频必须传 type="item"（传 type="unit" 在 DSM 上返回 120）
                if (!p.GetValueOrDefault("type", string.Empty).Contains("item", StringComparison.Ordinal))
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(liveVideoUnitBytes) };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("video/quicktime");
                return resp;
            }

            if (api == "SYNO.Foto.Thumbnail" ||
                (req.RequestUri?.AbsolutePath.Contains("/Thumbnail/get", StringComparison.Ordinal) == true))
            {
                lastThumbParams = p;
                if (p.GetValueOrDefault("type", string.Empty).Contains("album", StringComparison.Ordinal))
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(staticPhotoBytes) };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                return resp;
            }

            if (api == "SYNO.Foto.Browse.Item" && method == "set")
            {
                var id = long.Parse(p["id"].Trim('[', ']'));
                if (itemsById.TryGetValue(id, out var cur))
                {
                    var rating = p.TryGetValue("rating", out var rRaw) && int.TryParse(rRaw, out var r) ? r : cur.Rating;
                    var desc = p.TryGetValue("description", out var dRaw) ? dRaw.Trim('"') : cur.Desc;
                    itemsById[id] = (cur.Name, cur.Bytes, cur.Type, rating, desc, cur.FolderId);
                }

                return JsonResponse("""{"success":true,"data":{"error_list":[]}}""");
            }

            if (api == "SYNO.Foto.Sharing.Passphrase")
            {
                var enabledTag = p.GetValueOrDefault("enabled", string.Empty);
                shareSequence.Add($"{method}:{enabledTag}:{p.GetValueOrDefault("permission", string.Empty)}:{p.GetValueOrDefault("passphrase", string.Empty)}");
                if (p.GetValueOrDefault("album_id", string.Empty) == "99")
                {
                    // 模拟缺失 passphrase 的异常相册，测试安全门禁必须中止而非开启裸奔公开分享。
                    return JsonResponse("""{"success":true,"data":{}}""");
                }

                return JsonResponse("""{"success":true,"data":{"passphrase":"share-token-e2e","url":"https://nas.example/mo/sharing/share-token-e2e"}}""");
            }

            if (api == "SYNO.Foto.BackgroundTask.File" && method == "delete")
            {
                lastDeleteParams = p;
                // 严格复现真实 DSM 7.2.1 行为：缺少 folder_id="[]" 时返回错误码 120（正是此前删除报错根因）
                if (!p.TryGetValue("folder_id", out var folderIdParam) || folderIdParam != "[]")
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                var rawIds = JsonSerializer.Deserialize<long[]>(p["item_id"]) ?? [];
                foreach (var id in rawIds)
                {
                    itemsById.Remove(id);
                }

                return JsonResponse("""{"success":true,"data":{}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Foto.Upload.Item", "entry.cgi", 1, 4),
            ("SYNO.Foto.Browse.Item", "entry.cgi", 1, 6),
            ("SYNO.Foto.Browse.Unit", "entry.cgi", 1, 3),
            ("SYNO.Foto.Download", "entry.cgi", 1, 2),
            ("SYNO.Foto.Streaming", "entry.cgi", 1, 2),
            ("SYNO.Foto.Thumbnail", "entry.cgi", 1, 2),
            ("SYNO.Foto.Sharing.Passphrase", "entry.cgi", 1, 1),
            ("SYNO.Foto.BackgroundTask.File", "entry.cgi", 1, 1));

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // 1) 上传测试文件：一个单文件动态照片到指定目录，一个静态图到时间线
        var tempDir = Path.Combine(Path.GetTempPath(), $"lanstash_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var motionPath = Path.Combine(tempDir, "IMG_6541.JPG");
            var staticPath = Path.Combine(tempDir, "TEST_STATIC.JPG");
            await File.WriteAllBytesAsync(motionPath, motionPhotoBytes);
            await File.WriteAllBytesAsync(staticPath, staticPhotoBytes);

            await using (var fsMotion = File.OpenRead(motionPath))
            {
                await repo.UploadPhotoAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, targetFolderId: 88, fileName: "IMG_6541.JPG", content: fsMotion);
            }

            await using (var fsStatic = File.OpenRead(staticPath))
            {
                await repo.UploadPhotoAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, targetFolderId: 0, fileName: "TEST_STATIC.JPG", content: fsStatic);
            }

            // 2) 列表回读：确认两项已入库
            var listed = await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal));
            Assert.Equal(2, listed.Count);
            var motionItem = Assert.Single(listed, static i => i.Filename == "IMG_6541.JPG");
            var staticItem = Assert.Single(listed, static i => i.Filename == "TEST_STATIC.JPG");
            Assert.True(motionItem.IsLivePhoto);

            // 3) 实况照片播放链路：Browse.Unit.get 无独立视频单元 -> 下载原图 -> 抽取内嵌 MP4 -> 本地 Range 流服务器播放
            var liveUnit = await repo.GetLivePhotoVideoUnitAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, motionItem.Id);
            Assert.Null(liveUnit);

            await using var dlStream = await repo.OpenDownloadStreamAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [motionItem.Id]);
            using var dlMs = new MemoryStream();
            await dlStream.CopyToAsync(dlMs);
            var extracted = MotionPhotoExtractor.TryExtractEmbeddedMp4(dlMs.ToArray());
            Assert.NotNull(extracted);
            Assert.Equal(embeddedMp4, extracted);

            // 4) LocalMediaStreamServer 验证：video/quicktime 归一为 video/mp4、拒绝非法 text/html 透传且支持 HTTP 206 Range 请求
            Assert.Equal("video/mp4", LocalMediaStreamServer.ResolveEffectiveMediaType("text/html; charset=utf-8", "video/quicktime"));
            Assert.Equal("application/octet-stream", LocalMediaStreamServer.ResolveEffectiveMediaType("image/svg+xml", "text/html"));
            var extractedFile = Path.Combine(tempDir, "extracted.mov");
            await File.WriteAllBytesAsync(extractedFile, extracted);
            using var streamServer = LocalMediaStreamServer.StartForLocalFile(extractedFile, "video/quicktime");
            using var http = new HttpClient();
            using var rangeReq = new HttpRequestMessage(HttpMethod.Get, streamServer.MediaUri);
            rangeReq.Headers.Range = new RangeHeaderValue(0, 63);
            using var rangeResp = await http.SendAsync(rangeReq);
            Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
            Assert.Equal("video/mp4", rangeResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal(64, (await rangeResp.Content.ReadAsByteArrayAsync()).Length);

            // 5) 下载流遇 HTTP 200 JSON 错误体时必须抛出异常而非吞错
            await Assert.ThrowsAsync<AppErrorException>(() =>
                repo.OpenDownloadStreamAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [999999]));

            // 6) 普通视频流式播放必须发送 type=item 而非 type=unit
            var fakeVideoItem = new PhotoItem(
                Id: 777, Space: PhotoSpace.Personal, Filename: "clip.mov", FileSize: 3072, TimeUnixSeconds: 1766500000,
                IndexedTimeUnixMilliseconds: 0, OwnerUserId: 1, FolderId: 1, MediaType: "video",
                ThumbnailCacheKey: "ck_777", ThumbnailUnitId: 7770, VideoCodec: "h264", VideoConvertQualities: ["medium"]);
            await using (var vStream = await repo.OpenVideoStreamOrDownloadAsync(TestProfile, caps, TestSession, fakeVideoItem))
            {
                using var vMs = new MemoryStream();
                await vStream.CopyToAsync(vMs);
                Assert.Equal(liveVideoUnitBytes.Length, vMs.Length);
            }

            Assert.Contains("item", lastStreamingParams["type"], StringComparison.Ordinal);

            // 7) 相册封面缩略图必须使用 type=unit 而非非法 type=album
            var albumThumb = await repo.GetEntityThumbnailBytesAsync(
                TestProfile, TestSession, PhotoSpace.Personal, PhotoEntityThumbnailKind.Album, 123, "ck_alb");
            Assert.NotNull(albumThumb);
            Assert.Equal("unit", lastThumbParams["type"].Trim('"'));

            // 8) 元数据评分更新 + 密码分享（先关 -> 写公开权限+密码 -> 开启）+ 无 passphrase 安全中止验证
            await repo.UpdateItemMetadataAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, motionItem.Id, description: "tested", rating: 5);
            var share = await repo.CreatePhotoShareLinkAsync(
                TestProfile, caps, TestSession, albumId: 12,
                password: "secret", expirationUnixSeconds: 1800000000);
            Assert.Equal("share-token-e2e", share.Passphrase);
            Assert.True(shareSequence.Count >= 3);
            Assert.StartsWith("set_shared:false:", shareSequence[0], StringComparison.Ordinal);
            Assert.StartsWith("update:", shareSequence[1], StringComparison.Ordinal);
            Assert.Contains("public", shareSequence[1], StringComparison.Ordinal);
            Assert.StartsWith("set_shared:true:", shareSequence[2], StringComparison.Ordinal);

            shareSequence.Clear();
            var unsafeShare = await repo.CreatePhotoShareLinkAsync(
                TestProfile, caps, TestSession, albumId: 99, password: "secret");
            Assert.False(unsafeShare.Enabled);
            Assert.Equal(MutationResultStatus.ConfirmedFailure, unsafeShare.Mutation.Status);
            Assert.DoesNotContain(shareSequence, static s => s.StartsWith("set_shared:true:", StringComparison.Ordinal));

            // 9) 删除测试照片（严格验证 folder_id="[]"）并回读确认库中已彻底移除
            await repo.DeleteItemsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, [motionItem.Id, staticItem.Id]);
            Assert.Equal("[]", lastDeleteParams["folder_id"]);

            var afterDelete = await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal));
            Assert.Empty(afterDelete);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // ==================== 3. 套件中心可更新刷新顺序、版本比较与社群元数据保留 ====================

    [Fact]
    public async Task PackageCenterEndToEnd_RefreshesServerFirstDetectsCommunityAndOfficialUpgradesAndUsesValidSettingsApi()
    {
        var callOrder = new List<string>();
        var capturedSettingsCall = new Dictionary<string, string>();
        var capturedStartParams = new Dictionary<string, string>();
        var capturedUninstallParams = new Dictionary<string, string>();

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p.GetValueOrDefault("api", string.Empty);
            var method = p.GetValueOrDefault("method", string.Empty);
            callOrder.Add($"{api}.{method}");

            if (api == "SYNO.Core.Package.Server" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "packages": [
                      {
                        "id": "SynologyPhotos",
                        "dname": "Synology Photos",
                        "version": "1.9.2-10099",
                        "desc": "Official photo app",
                        "category": ["multimedia"],
                        "is_beta": false,
                        "source": "Synology",
                        "size": 102400
                      },
                      {
                        "id": "CommunityTool",
                        "dname": "Community Tool",
                        "version": "2.4.10-12",
                        "desc": "Community package",
                        "category": ["utilities"],
                        "is_beta": false,
                        "source": "SynoCommunity",
                        "link": "https://packages.synocommunity.com/tool-2.4.10.spk",
                        "md5": "abc123",
                        "size": 204800
                      },
                      {
                        "id": "BetaOnlyPkg",
                        "dname": "Beta Pkg",
                        "version": "3.0.0-0001",
                        "is_beta": true,
                        "source": "Synology"
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Core.Package" && method == "list")
            {
                // 模拟真实 DSM 7：available_operation 为空对象 {}，不自动标记社群套件可更新
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "packages": [
                      {
                        "id": "SynologyPhotos",
                        "name": "Synology Photos",
                        "version": "1.9.1-10080",
                        "additional": {
                          "status": "running",
                          "ctl_uninstall": true,
                          "available_operation": {}
                        }
                      },
                      {
                        "id": "CommunityTool",
                        "name": "Community Tool",
                        "version": "2.4.9-99",
                        "additional": {
                          "status": "running",
                          "ctl_uninstall": true,
                          "available_operation": {}
                        }
                      },
                      {
                        "id": "BetaOnlyPkg",
                        "name": "Beta Pkg",
                        "version": "2.9.0-0001",
                        "additional": {
                          "status": "running",
                          "ctl_uninstall": true,
                          "available_operation": {}
                        }
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Core.Package.Setting.Volume")
            {
                return JsonResponse("""{"success":false,"error":{"code":103}}""");
            }

            if (api == "SYNO.Core.Package.Setting" && method == "get")
            {
                return JsonResponse("""{"success":true,"data":{"default_vol":"no_default_vol","trust_level":2,"update_channel":"stable"}}""");
            }

            if (api == "SYNO.Core.Package.Setting" && method == "set")
            {
                capturedSettingsCall = p;
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            if (api == "SYNO.Core.Package.Control" && method == "start")
            {
                capturedStartParams = p;
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            if (api == "SYNO.Core.Package.Uninstallation" && method == "uninstall")
            {
                capturedUninstallParams = p;
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Package", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Server", "entry.cgi", 1, 2),
            ("SYNO.Core.Package.Setting", "entry.cgi", 1, 1),
            ("SYNO.Core.Package.Control", "entry.cgi", 1, 1),
            ("SYNO.Core.Package.Uninstallation", "entry.cgi", 1, 1));

        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var snapshot = await repo.LoadPackageCatalogSnapshotAsync(TestProfile, caps, TestSession, forceReload: true);

        // 1) Server.list 必须在 Package.list 之前调用，确保 DSM 先刷新缓存
        var serverIdx = callOrder.IndexOf("SYNO.Core.Package.Server.list");
        var installedIdx = callOrder.IndexOf("SYNO.Core.Package.list");
        Assert.True(serverIdx >= 0 && installedIdx > serverIdx);

        // 2) 官方与社群套件均通过语义版本对比识别为可更新，Beta 不得混入稳定版更新
        Assert.Equal(2, snapshot.Updates.Count);
        var officialUp = Assert.Single(snapshot.Updates, static x => x.Id == "SynologyPhotos");
        var communityUp = Assert.Single(snapshot.Updates, static x => x.Id == "CommunityTool");
        Assert.True(officialUp.HasUpgrade);
        Assert.True(communityUp.HasUpgrade);
        Assert.True(communityUp.IsCommunity);
        Assert.Equal("https://packages.synocommunity.com/tool-2.4.10.spk", communityUp.DownloadUrl);
        Assert.Equal("abc123", communityUp.Checksum);

        // 3) 版本号比较边界
        Assert.True(DsmNasAdminRepository.IsSynologyVersionNewer("2.4.10-12", "2.4.9-99"));
        Assert.True(DsmNasAdminRepository.IsSynologyVersionNewer("7.2.1-69058", "7.2.1-69057"));
        Assert.False(DsmNasAdminRepository.IsSynologyVersionNewer("1.9.1-10080", "1.9.1-10080"));
        Assert.False(DsmNasAdminRepository.IsSynologyVersionNewer("1.8.9-99999", "1.9.0-1"));

        // 4) 套件设置：no_default_vol 视为空，保存默认卷走 Setting.set（绝不调用不存在的 Setting.Volume.set）
        var settings = await repo.GetPackageCenterSettingsAsync(TestProfile, caps, TestSession);
        Assert.False(settings.HasDefaultVolume);
        await repo.UpdatePackageCenterSettingsAsync(TestProfile, caps, TestSession, new NasPackageCenterSettingsUpdate(DefaultVolumePath: "/volume1"));
        Assert.Equal("\"/volume1\"", capturedSettingsCall["default_vol"]);

        // 5) 启停与卸载始终发送 dsm_apps="[]"
        var startRes = await repo.ControlPackageAsync(TestProfile, caps, TestSession, "SynologyPhotos", start: true);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, startRes.Status);
        Assert.True(capturedStartParams.ContainsKey("dsm_apps"), $"Missing dsm_apps; calls={string.Join(",", callOrder)}; keys={string.Join(",", capturedStartParams.Keys)}");
        Assert.Equal("[]", capturedStartParams["dsm_apps"]);
        var uninstRes = await repo.UninstallPackageAsync(TestProfile, caps, TestSession, "CommunityTool");
        Assert.True(capturedUninstallParams.ContainsKey("dsm_apps"), $"Missing uninstall dsm_apps; status={uninstRes.Status}");
        Assert.Equal("[]", capturedUninstallParams["dsm_apps"]);
    }

    // ==================== 4. Synology Chat 附件（HEIC 预览与缩略图）/ 投票 / 提醒 / 定时 / 搜索 ====================

    [Fact]
    public async Task ChatEndToEnd_AttachmentWithoutFileIdAndRemindersVotesGlobalSearch_StrictlyEnforcesContracts()
    {
        var heicBytes = CreateSyntheticHeicBytes();
        var jpegThumbBytes = CreateMinimalJpegBytes();
        var reminderParams = new Dictionary<string, string>();
        var scheduleParams = new Dictionary<string, string>();
        var searchParams = new Dictionary<string, string>();

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p.GetValueOrDefault("api", string.Empty);
            var method = p.GetValueOrDefault("method", string.Empty);

            if (api == "SYNO.Chat.Post.File" && (method == "get" || method == "thumbnail"))
            {
                // 严格校验：SYNO.Chat.Post.File.get/thumbnail v2 禁止携带伪造的 file_id 参数
                if (p.ContainsKey("file_id"))
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                var isThumb = method == "thumbnail";
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(isThumb ? jpegThumbBytes : heicBytes),
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue(isThumb ? "image/jpeg" : "image/heic");
                return resp;
            }

            if (api == "SYNO.Chat.Post.Reminder" && method == "set")
            {
                reminderParams = p;
                return JsonResponse("""{"success":true,"data":{"remind_id":99}}""");
            }

            if (api == "SYNO.Chat.Post.Schedule" && method == "create")
            {
                scheduleParams = p;
                return JsonResponse("""{"success":true,"data":{"schedule_id":100}}""");
            }

            if (api == "SYNO.Chat.Post" && method == "search")
            {
                searchParams = p;
                return JsonResponse("""{"success":true,"data":{"posts":[]}}""");
            }

            if (api == "SYNO.Chat.Post" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "posts": [
                      {
                        "post_id": 8801,
                        "channel_id": 42,
                        "creator_id": 7,
                        "create_at": 1766500000000,
                        "message": "Vote now",
                        "encrypted": true,
                        "file_props": [
                          { "file_name": "IMG_3765.HEIC", "size": 5096123, "mime_type": "image/heic" }
                        ],
                        "poll": {
                          "question": "Lunch?",
                          "choices": [
                            { "id": "c1", "text": "Ramen", "count": 2, "voters": [7, 9] },
                            { "id": "c2", "text": "Sushi", "count": 0, "voters": [] }
                          ]
                        }
                      }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Chat.Post", "entry.cgi", 1, 8),
            ("SYNO.Chat.Post.File", "entry.cgi", 1, 2),
            ("SYNO.Chat.Post.Reminder", "entry.cgi", 1, 1),
            ("SYNO.Chat.Post.Schedule", "entry.cgi", 1, 1),
            ("SYNO.Chat.Search", "entry.cgi", 1, 2));

        var repo = new DsmChatRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var posts = await repo.ListPostsAsync(TestProfile, caps, TestSession, "42");
        var post = Assert.Single(posts);
        Assert.NotNull(post.Poll);
        Assert.Contains(7, post.Poll!.Choices[0].VoterIds!);

        var att = Assert.Single(post.Attachments);
        // 下载原图 HEIC（不得携带 file_id）
        await using (var raw = await repo.OpenAttachmentStreamAsync(TestProfile, caps, TestSession, post.PostId, att.FileId, thumbnail: false))
        {
            using var ms = new MemoryStream();
            await raw.CopyToAsync(ms);
            Assert.Equal(heicBytes, ms.ToArray());
        }

        // 回退服务端 JPEG 高清缩略图（lg）
        await using (var thumb = await repo.OpenAttachmentStreamAsync(TestProfile, caps, TestSession, post.PostId, att.FileId, thumbnail: true, thumbnailType: "lg"))
        {
            using var ms = new MemoryStream();
            await thumb.CopyToAsync(ms);
            Assert.Equal(jpegThumbBytes, ms.ToArray());
        }

        // 提醒与定时消息时间戳必须为 JSON 字符串，全局搜索必须传 in="[]"
        await repo.CreateReminderAsync(TestProfile, caps, TestSession, "8801", 1766510000);
        Assert.StartsWith("\"", reminderParams["remind_at"], StringComparison.Ordinal);

        await repo.CreateScheduledMessageAsync(TestProfile, caps, TestSession, "42", "hello", 1766520000);
        Assert.StartsWith("\"", scheduleParams["send_at"], StringComparison.Ordinal);

        await repo.SearchPostsAsync(TestProfile, caps, TestSession, "test", channelIds: null);
        Assert.Equal("[]", searchParams["in"]);
    }

    // ==================== 5. FileStation / Download / Container / VMM / NAS Admin 契约回归 ====================

    [Fact]
    public async Task FileStationDownloadContainerVmmNasAdmin_StrictDsm721ContractsPass()
    {
        var recorded = new List<(string Api, string Method, int Version, HttpMethod HttpMethod, Dictionary<string, string> Params)>();
        var vmTaskPolls = 0;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            var api = p.GetValueOrDefault("api", string.Empty);
            var method = p.GetValueOrDefault("method", string.Empty);
            var version = int.TryParse(p.GetValueOrDefault("version", "1"), out var v) ? v : 1;
            recorded.Add((api, method, version, req.Method, p));

            // FileStation
            if (api == "SYNO.FileStation.Thumb" && method == "get")
            {
                Assert.Equal(HttpMethod.Get, req.Method);
                Assert.InRange(version, 1, 2);
                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(CreateMinimalJpegBytes()) };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                return resp;
            }

            if (api == "SYNO.FileStation.VFS.Profile" && method == "list")
            {
                Assert.Contains("all", p.GetValueOrDefault("protocol", string.Empty), StringComparison.Ordinal);
                return JsonResponse("""{"success":true,"data":{"profiles":[]}}""");
            }

            if (api == "SYNO.FileStation.Sharing" && method == "delete")
            {
                Assert.StartsWith("[", p["id"], StringComparison.Ordinal);
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            // Download Station per-item partial failure detection
            if (api == "SYNO.DownloadStation.Task" && method == "pause")
            {
                return JsonResponse("""{"success":true,"data":[{"id":"t1","error":0},{"id":"t2","error":403}]}""");
            }

            // Container Manager Compose Projects ID-keyed object map
            if (api == "SYNO.Docker.Project" && method == "list")
            {
                return JsonResponse("""{"success":true,"data":{"proj-1":{"id":"proj-1","name":"media-stack","path":"/volume1/docker/media","status":"RUNNING"}}}""");
            }

            if (api == "SYNO.Docker.Registry" && method == "tags")
            {
                return JsonResponse("""{"success":true,"data":{"tags":["latest","1.27-alpine"]}}""");
            }

            // VMM reboot -> internal pwr_ctl & async CreateGuest polling
            if (api == "SYNO.Virtualization.API.Guest.Action" && method == "reboot")
            {
                return JsonResponse("""{"success":false,"error":{"code":103}}""");
            }

            if (api == "SYNO.Virtualization.Guest.Action" && method == "pwr_ctl")
            {
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            if (api == "SYNO.Virtualization.API.Guest" && method == "create")
            {
                return JsonResponse("""{"success":true,"data":{"task_id":"vmm-task-1"}}""");
            }

            if (api == "SYNO.Virtualization.API.Task.Info" && method == "get")
            {
                vmTaskPolls++;
                return vmTaskPolls < 2
                    ? JsonResponse("""{"success":true,"data":{"finish":false}}""")
                    : JsonResponse("""{"success":true,"data":{"finish":true,"task_info":{"guest_id":"guest-created-9"}}}""");
            }

            // NAS Admin
            if (api == "SYNO.Core.Network.Ethernet" && method == "set")
            {
                Assert.Equal(1, version);
                Assert.True(p.ContainsKey("configs"));
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            if (api == "SYNO.Core.CurrentConnection" && method == "kick_connection")
            {
                Assert.True(p.ContainsKey("http_conn") && p.ContainsKey("service_conn"));
                Assert.Contains("\"pid\":\"4321\"", p["service_conn"], StringComparison.Ordinal);
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            if (api == "SYNO.Core.Region.NTP" && method == "sync")
            {
                Assert.Equal("[\"pool.ntp.org\"]", p["servers"]);
                return JsonResponse("""{"success":true,"data":{}}""");
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.FileStation.Thumb", "entry.cgi", 1, 3),
            ("SYNO.FileStation.VFS.Profile", "entry.cgi", 1, 1),
            ("SYNO.FileStation.Sharing", "entry.cgi", 1, 3),
            ("SYNO.DownloadStation.Task", "entry.cgi", 1, 3),
            ("SYNO.Docker.Project", "entry.cgi", 1, 1),
            ("SYNO.Docker.Registry", "entry.cgi", 1, 1),
            ("SYNO.Docker.Network", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Guest", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Guest.Action", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.Guest.Action", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.API.Task.Info", "entry.cgi", 1, 1),
            ("SYNO.Core.Network.Ethernet", "entry.cgi", 1, 2),
            ("SYNO.Core.CurrentConnection", "entry.cgi", 1, 1),
            ("SYNO.Core.Region.NTP", "entry.cgi", 1, 3));

        // FileStation checks
        var fileRepo = new DsmFileRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var thumb = await fileRepo.GetThumbnailAsync(TestProfile, caps, TestSession, "/video/demo.mp4");
        Assert.NotNull(thumb);
        await fileRepo.ListVfsProfilesAsync(TestProfile, caps, TestSession);
        await fileRepo.DeleteShareLinkAsync(TestProfile, caps, TestSession, "link-1");

        // Download Station partial failure check
        var dlRepo = new DsmDownloadRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var pauseRes = await dlRepo.PauseTasksAsync(TestProfile, caps, TestSession, ["t1", "t2"]);
        Assert.Equal(MutationResultStatus.PartialSuccess, pauseRes.Status);
        Assert.Equal(1, pauseRes.Counts.Succeeded);
        Assert.Equal(1, pauseRes.Counts.Failed);

        // Container Manager Compose map + registry object + built-in network guard
        var containerRepo = new DsmContainerRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var projects = await containerRepo.ListProjectsAsync(TestProfile, caps, TestSession);
        var proj = Assert.Single(projects);
        Assert.Equal("media-stack", proj.Name);
        var tags = await containerRepo.ListRegistryTagsAsync(TestProfile, caps, TestSession, "nginx");
        Assert.Contains("latest", tags);
        var bridgeDelete = await containerRepo.DeleteNetworkAsync(TestProfile, caps, TestSession, "bridge");
        Assert.Equal(MutationResultStatus.ConfirmedFailure, bridgeDelete.Status);

        // VMM reboot internal routing + multi-poll create
        var vmRepo = new DsmVirtualMachineRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            CreateTaskPollInterval = TimeSpan.Zero,
        };
        var rebootRes = await vmRepo.PerformPowerActionAsync(TestProfile, caps, TestSession, "vm-1", "reboot");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, rebootRes.Status);
        var (createdId, createRes) = await vmRepo.CreateGuestAsync(TestProfile, caps, TestSession,
            new VirtualMachineCreateRequest("TestVM", "desc", "stor-1", VcpuNum: 2, VramSizeMiB: 2048, DiskSizeMiB: 20480, NetworkId: "net-1"));
        Assert.Equal("guest-created-9", createdId);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, createRes.Status);
        Assert.Equal(2, vmTaskPolls);

        // NAS Admin Ethernet v1 configs + KickConnection both arrays + NTP servers array
        var nasRepo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var ethRes = await nasRepo.SaveEthernetInterfaceAsync(TestProfile, caps, TestSession,
            new NasEthernetInterface("eth0", null, null, null, "00:11:32:aa:bb:cc", 1000, DhcpEnabled: true, IsDefaultGateway: true, Mtu: 1500, VlanEnabled: false, VlanId: null, Dns: null, Status: "connected"));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, ethRes.Status);

        var kickRes = await nasRepo.KickConnectionAsync(TestProfile, caps, TestSession,
            new NasConnectionItem("other", "192.168.1.99", "SMB", "2026-12-28") { Pid = 4321, IsHttpConnection = false, CanBeKicked = true });
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, kickRes.Status);

        var ntpRes = await nasRepo.SyncNtpNowAsync(TestProfile, caps, TestSession, "pool.ntp.org");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, ntpRes.Status);
    }

    // ==================== Helpers ====================

    private static CapabilitySet BuildCaps(
        DsmRequestFormat format,
        params (string Name, string Path, int MinVer, int MaxVer)[] entries)
    {
        var dict = entries.ToDictionary(
            static e => e.Name,
            e => new ApiCapability(e.Name, e.Path, e.MinVer, e.MaxVer, format),
            StringComparer.Ordinal);
        return new CapabilitySet(dict);
    }

    private static Dictionary<string, string> ReadRequestParams(HttpRequestMessage request)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (request.RequestUri is not null && !string.IsNullOrEmpty(request.RequestUri.Query))
        {
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            foreach (string? key in query.AllKeys)
            {
                if (!string.IsNullOrEmpty(key))
                {
                    result[key] = query[key] ?? string.Empty;
                }
            }
        }

        if (request.Content is FormUrlEncodedContent or StringContent)
        {
            var body = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var form = HttpUtility.ParseQueryString(body);
            foreach (string? key in form.AllKeys)
            {
                if (!string.IsNullOrEmpty(key))
                {
                    result[key] = form[key] ?? string.Empty;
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
}
