using System.Net;
using System.Text;
using System.Web;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;
using LanStash.Infrastructure.Features.Photos;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// Wave 4B Synology Photos 1.9.1 Web 对齐单元测试：
/// 覆盖 list_with_filter v2 路由、Timeline 汇总、缩略图 unit_id 与无 size 规则、地点/收集请求/人脸/筛选器、
/// Live Photo 视频单元解析、完整视频/地址/目录元数据以及持久化旋转回读验证。
/// </summary>
public sealed class PhotosWebParityTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "LabA", "192.168.1.50", 5001);
    private static readonly AuthSession TestSession = new("sid_photos_test", "csrf_photos_token", null, IsPortalPort: false);

    private static CapabilitySet BuildPhotosCapabilities()
    {
        var apis = new (string Name, int MaxVer)[]
        {
            ("SYNO.Foto.Browse.Item", 6),
            ("SYNO.FotoTeam.Browse.Item", 6),
            ("SYNO.Foto.Browse.Timeline", 5),
            ("SYNO.FotoTeam.Browse.Timeline", 5),
            ("SYNO.Foto.Browse.Folder", 2),
            ("SYNO.FotoTeam.Browse.Folder", 2),
            ("SYNO.Foto.Browse.Album", 5),
            ("SYNO.Foto.Browse.Person", 3),
            ("SYNO.FotoTeam.Browse.Person", 3),
            ("SYNO.Foto.Browse.Concept", 2),
            ("SYNO.FotoTeam.Browse.Concept", 2),
            ("SYNO.Foto.Browse.Geocoding", 1),
            ("SYNO.FotoTeam.Browse.Geocoding", 1),
            ("SYNO.Foto.Browse.RecentlyAdded", 5),
            ("SYNO.FotoTeam.Browse.RecentlyAdded", 5),
            ("SYNO.Foto.Browse.Category", 3),
            ("SYNO.Foto.Browse.Unit", 3),
            ("SYNO.FotoTeam.Browse.Unit", 3),
            ("SYNO.Foto.Search.Filter", 3),
            ("SYNO.FotoTeam.Search.Filter", 3),
            ("SYNO.Foto.PhotoRequest", 1),
            ("SYNO.Foto.Download", 2),
            ("SYNO.FotoTeam.Download", 2),
            ("SYNO.Foto.Streaming", 2),
            ("SYNO.FotoTeam.Streaming", 2),
        };

        var dict = apis.ToDictionary(
            static x => x.Name,
            static x => new ApiCapability(x.Name, "entry.cgi", 1, x.MaxVer, DsmRequestFormat.Json),
            StringComparer.Ordinal);
        return new CapabilitySet(dict);
    }

    [Fact]
    public async Task ListItemsRoutesPhotoVideoAndFilterDimensionsToListWithFilterV2WithoutRequiringRating()
    {
        var captured = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            captured.Add(ReadRequestParams(req));
            return JsonResponse("""
            {
              "success": true,
              "data": {
                "list": [
                  { "id": 10, "filename": "a.jpg", "filesize": 100, "time": 1760688000, "indexed_time": 1760688001000, "owner_user_id": 7, "folder_id": 1, "type": "photo" },
                  { "id": 11, "filename": "b.heic", "filesize": 200, "time": 1760688001, "indexed_time": 1760688002000, "owner_user_id": 0, "folder_id": 2, "type": "live" }
                ]
              }
            }
            """);
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        // 1) 仅选照片（无 Rating）必须路由至 list_with_filter v2 + item_type=[0]
        await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal, Type: "photo"));
        Assert.Equal("list_with_filter", captured[0]["method"]);
        Assert.Equal("2", captured[0]["version"]);
        Assert.Equal("[0]", captured[0]["item_type"]);
        Assert.False(captured[0].ContainsKey("rating"));

        // 2) 仅选视频（无 Rating）必须路由至 list_with_filter v2 + item_type=[1]
        await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal, Type: "video"));
        Assert.Equal("list_with_filter", captured[1]["method"]);
        Assert.Equal("2", captured[1]["version"]);
        Assert.Equal("[1]", captured[1]["item_type"]);

        // 3) 地点/标签/相机/镜头/时间区间（无 Rating）均路由至 list_with_filter v2
        await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(
            PhotoSpace.Personal,
            LocationId: 42,
            TagId: 7,
            CameraId: 11,
            LensId: 22,
            StartTimeUnixSeconds: 1700000000));
        Assert.Equal("list_with_filter", captured[2]["method"]);
        Assert.Equal("[42]", captured[2]["geocoding"]);
        Assert.Equal("[7]", captured[2]["general_tag"]);
        Assert.Equal("\"or\"", captured[2]["general_tag_policy"]);
        Assert.Equal("[11]", captured[2]["camera"]);
        Assert.Equal("[22]", captured[2]["lens"]);
        Assert.Contains("\"start_time\":1700000000", captured[2]["time"], StringComparison.Ordinal);

        // 4) 实况照片不猜测未验证的 item_type=[2]，而是安全过滤 IsLivePhoto
        var liveOnly = await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal, Type: "live"));
        Assert.False(captured[3].ContainsKey("item_type"));
        Assert.Single(liveOnly);
        Assert.Equal(11, liveOnly[0].Id);
        Assert.True(liveOnly[0].IsLivePhoto);

        // 5) 未筛选时间线走 Browse.Item.list v4
        await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal));
        Assert.Equal("list", captured[4]["method"]);
        Assert.Equal("4", captured[4]["version"]);

        // 6) 最近添加走 Browse.RecentlyAdded.list v1
        await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal, RecentlyAdded: true));
        Assert.Equal("SYNO.Foto.Browse.RecentlyAdded", captured[5]["api"]);
        Assert.Equal("list", captured[5]["method"]);
        Assert.Equal("1", captured[5]["version"]);

        // 7) 相册内始终走统一 SYNO.Foto.Browse.Item，并按 owner_user_id 推导每项真实空间（0=Shared，非0=Personal）
        var albumItems = await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Shared, AlbumId: 99));
        Assert.Equal("SYNO.Foto.Browse.Item", captured[6]["api"]);
        Assert.Equal("list", captured[6]["method"]);
        Assert.Equal("99", captured[6]["album_id"]);
        Assert.Equal(PhotoSpace.Personal, albumItems[0].Space);
        Assert.Equal(PhotoSpace.Shared, albumItems[1].Space);
    }

    [Fact]
    public async Task GetTimelineSummaryCallsGetV5AndGetWithFilterV3AndComputesExactTotals()
    {
        var captured = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            captured.Add(ReadRequestParams(req));
            return JsonResponse("""
            {
              "success": true,
              "data": {
                "section": [
                  {
                    "offset": 0,
                    "limit": 200,
                    "list": [
                      { "year": 2026, "month": 12, "day": 26, "item_count": 15 },
                      { "year": 2026, "month": 11, "day": 10, "item_count": 8 }
                    ]
                  }
                ]
              }
            }
            """);
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        var allSummary = await repo.GetTimelineSummaryAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "month");
        Assert.Equal(23, allSummary.TotalItemCount);
        Assert.Equal(2, allSummary.Buckets.Count);
        Assert.Equal("2026-12", allSummary.Buckets[0].MonthKey);
        Assert.Equal("get", captured[0]["method"]);
        Assert.Equal("5", captured[0]["version"]);
        Assert.Equal("\"month\"", captured[0]["timeline_group_unit"]);

        var videoSummary = await repo.GetTimelineSummaryAsync(
            TestProfile, caps, TestSession, PhotoSpace.Personal, "day",
            new PhotoItemQuery(PhotoSpace.Personal, Type: "video"));
        Assert.Equal(23, videoSummary.TotalItemCount);
        Assert.Equal("get_with_filter", captured[1]["method"]);
        Assert.Equal("3", captured[1]["version"]);
        Assert.Equal("[1]", captured[1]["item_type"]);
        Assert.Equal("\"day\"", captured[1]["timeline_group_unit"]);
    }

    [Fact]
    public async Task EntityThumbnailsUseUnitIdAndOmitSizeForPersonFaceAndFolderWithoutLeakingSessionInUrl()
    {
        var requestedUris = new List<Uri>();
        var handler = new RecordingHttpHandler(req =>
        {
            requestedUris.Add(req.RequestUri!);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xD9]),
            };
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // 1) 普通媒体项使用 unit_id + type=unit + size=m，且相册内走 /p/ 并带 album_id
        var unitBytes = await repo.GetEntityThumbnailBytesAsync(
            TestProfile, TestSession, PhotoSpace.Shared, PhotoEntityThumbnailKind.Unit,
            entityId: 50099, cacheKey: "50099_k", size: "m", albumId: 88);
        Assert.NotNull(unitBytes);
        Assert.Contains("/synofoto/api/v2/p/Thumbnail/get", requestedUris[0].AbsolutePath, StringComparison.Ordinal);
        var q0 = HttpUtility.ParseQueryString(requestedUris[0].Query);
        Assert.Equal("50099", q0["id"]);
        Assert.Equal("unit", q0["type"]);
        Assert.Equal("m", q0["size"]);
        Assert.Equal("88", q0["album_id"]);
        Assert.Null(q0["_sid"]);

        // 2) type=person 严禁携带 size 参数
        await repo.GetEntityThumbnailBytesAsync(
            TestProfile, TestSession, PhotoSpace.Personal, PhotoEntityThumbnailKind.Person,
            entityId: 12, cacheKey: "p12_k", size: "m");
        var q1 = HttpUtility.ParseQueryString(requestedUris[1].Query);
        Assert.Equal("12", q1["id"]);
        Assert.Equal("person", q1["type"]);
        Assert.Null(q1["size"]);

        // 3) type=face 严禁携带 size 参数
        await repo.GetEntityThumbnailBytesAsync(
            TestProfile, TestSession, PhotoSpace.Shared, PhotoEntityThumbnailKind.Face,
            entityId: 77, cacheKey: "f77_k", size: "m");
        Assert.Contains("/synofoto/api/v2/t/Thumbnail/get", requestedUris[2].AbsolutePath, StringComparison.Ordinal);
        var q2 = HttpUtility.ParseQueryString(requestedUris[2].Query);
        Assert.Equal("face", q2["type"]);
        Assert.Null(q2["size"]);

        // 4) type=folder 携带 folder_cover_seq 且严禁携带 size 参数
        await repo.GetEntityThumbnailBytesAsync(
            TestProfile, TestSession, PhotoSpace.Personal, PhotoEntityThumbnailKind.Folder,
            entityId: 33, cacheKey: "dir33_k", size: "m", folderCoverSeq: 0);
        var q3 = HttpUtility.ParseQueryString(requestedUris[3].Query);
        Assert.Equal("folder", q3["type"]);
        Assert.Equal("0", q3["folder_cover_seq"]);
        Assert.Null(q3["size"]);
    }

    [Fact]
    public async Task PlacesPeopleFoldersAlbumsPhotoRequestsFacesAndSearchFiltersParseAllFields()
    {
        var calls = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            calls.Add(p);
            var api = p["api"];
            var method = p["method"];

            if (api == "SYNO.Foto.Browse.Geocoding" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 201,
                        "name": "Shanghai",
                        "country": "China",
                        "first_level": "Shanghai",
                        "second_level": "Pudong",
                        "item_count": 42,
                        "additional": { "thumbnail": { "unit_id": 9101, "cache_key": "geo_k" } }
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Person" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 15,
                        "name": "Alice",
                        "item_count": 30,
                        "show": true,
                        "additional": { "thumbnail": { "cache_key": "person_15_k" } }
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Folder" && method == "get")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "folder": {
                      "id": 1,
                      "name": "/",
                      "parent": 0,
                      "owner_user_id": 7,
                      "shared": false
                    }
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Folder" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 50,
                        "name": "/2026/Trips",
                        "parent": 1,
                        "owner_user_id": 7,
                        "shared": false,
                        "additional": { "thumbnail": [{ "folder_cover_seq": 0, "cache_key": "dir_custom_k" }] }
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Album" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 70,
                        "name": "Best Shots",
                        "item_count": 19,
                        "shared": true,
                        "passphrase": "abc",
                        "owner_user_id": 7,
                        "type": "condition",
                        "freeze_album": false,
                        "additional": { "thumbnail": { "unit_id": 8801, "cache_key": "alb_k" } }
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.PhotoRequest" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "passphrase": "req_01",
                        "subject": "Wedding Photos",
                        "description": "Upload original JPGs",
                        "library": "personal_space",
                        "folder_home_path": "/PhotoRequest/Wedding",
                        "folder_id": 91,
                        "album_id": 70,
                        "album_name": "Wedding",
                        "expiration": 1800000000,
                        "filesize_limit": 26214400,
                        "is_folder_valid": true,
                        "sharing_link": "https://nas.local/mo/request/req_01"
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Search.Filter" && method == "list")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "camera": [{ "id": 1, "name": "Sony A7M4" }],
                    "lens": [{ "id": 2, "name": "FE 35mm F1.4" }],
                    "aperture": [{ "id": 3, "name": "f/1.4" }],
                    "iso": [{ "id": 4, "name": "100" }],
                    "geocoding": [{ "id": 5, "name": "Shanghai" }],
                    "general_tag": [{ "id": 6, "name": "Travel" }],
                    "item_type": [0, 1]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Item" && method == "list_face")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "face_id": 555,
                        "person_id": 15,
                        "name": "Alice",
                        "additional": { "thumbnail": { "cache_key": "face_555_k" } }
                      }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{"list":[]}}""");
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        var places = await repo.ListPlacesAsync(TestProfile, caps, TestSession, PhotoSpace.Personal);
        var place = Assert.Single(places);
        Assert.Equal(201, place.Id);
        Assert.Equal("Shanghai", place.Name);
        Assert.Equal("China", place.Country);
        Assert.Equal(9101, place.ThumbnailUnitId);
        Assert.Equal("geo_k", place.ThumbnailCacheKey);

        var people = await repo.ListPeopleAsync(TestProfile, caps, TestSession, PhotoSpace.Personal);
        var person = Assert.Single(people);
        Assert.Equal("person_15_k", person.ThumbnailCacheKey);
        Assert.Null(person.ThumbnailUnitId);
        Assert.Equal("true", calls[1]["show_more"]);
        Assert.Contains("thumbnail", calls[1]["additional"], StringComparison.Ordinal);

        var folders = await repo.ListFoldersAsync(TestProfile, caps, TestSession, PhotoSpace.Personal);
        var folder = Assert.Single(folders);
        Assert.Equal("Trips", folder.Name);
        Assert.Equal("/2026/Trips", folder.Path);
        Assert.Equal(0L, folder.CoverFolderSeq);
        Assert.Equal("dir_custom_k", folder.CoverCacheKey);

        var albums = await repo.ListAlbumsAsync(TestProfile, caps, TestSession);
        var album = Assert.Single(albums);
        Assert.Equal(8801, album.CoverUnitId);
        Assert.Equal("alb_k", album.CoverCacheKey);
        Assert.Equal("condition", album.AlbumType);

        var requests = await repo.ListPhotoRequestsAsync(TestProfile, caps, TestSession);
        var reqItem = Assert.Single(requests);
        Assert.Equal("req_01", reqItem.Passphrase);
        Assert.Equal("Wedding Photos", reqItem.Subject);
        Assert.Equal("/PhotoRequest/Wedding", reqItem.FolderHomePath);
        Assert.Equal(26214400, reqItem.FileSizeLimitBytes);
        Assert.Equal("https://nas.local/mo/request/req_01", reqItem.SharingLink);

        var filters = await repo.GetSearchFilterOptionsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal);
        Assert.Equal("Sony A7M4", Assert.Single(filters.Cameras).Name);
        Assert.Equal("FE 35mm F1.4", Assert.Single(filters.Lenses).Name);
        Assert.Equal([0, 1], filters.ItemTypes);

        var faces = await repo.ListItemFacesAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 1001);
        var face = Assert.Single(faces);
        Assert.Equal(555, face.FaceId);
        Assert.Equal(15, face.PersonId);
        Assert.Equal("Alice", face.Name);
        Assert.Equal("face_555_k", face.ThumbnailCacheKey);
    }

    [Fact]
    public async Task LivePhotoVideoUnitExtractsUniqueVideoUnitAndUsesUnitIdForDownload()
    {
        var captured = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            captured.Add(p);
            if (p["api"] == "SYNO.Foto.Browse.Unit" && p["method"] == "get")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id_item": 3001,
                        "type": "live",
                        "unit": [
                          { "id": 30011, "live_type": "photo" },
                          {
                            "id": 30012,
                            "live_type": "video",
                            "additional": {
                              "video_meta": { "duration": 2650, "video_codec": "hevc" },
                              "video_convert": []
                            }
                          }
                        ]
                      }
                    ]
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([0x00, 0x00, 0x00, 0x18]),
            };
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        var liveUnit = await repo.GetLivePhotoVideoUnitAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 3001);
        Assert.NotNull(liveUnit);
        Assert.Equal(3001, liveUnit!.ItemId);
        Assert.Equal(30012, liveUnit.UnitId);
        Assert.Equal("hevc", liveUnit.VideoCodec);
        Assert.Equal(2.65, liveUnit.DurationSeconds!.Value, 2);
        Assert.Equal("[3001]", captured[0]["id_item"]);
        Assert.False(captured[0].ContainsKey("id"));

        // 无转码档位时走 Download.download v2 且必须传 unit_id=[30012]，绝不传 item_id=[3001]
        await using var stream = await repo.OpenLiveVideoUnitDownloadStreamAsync(
            TestProfile, caps, TestSession, PhotoSpace.Personal, liveUnit);
        var buf = new byte[4];
        Assert.Equal(4, await stream.ReadAsync(buf));
        Assert.Equal("SYNO.Foto.Download", captured[1]["api"]);
        Assert.Equal("[30012]", captured[1]["unit_id"]);
        Assert.False(captured[1].ContainsKey("item_id"));
    }

    [Fact]
    public async Task GetItemDetailsParsesVideoCodecFullAddressFolderPathAndMediaBadges()
    {
        var captured = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            captured.Add(ReadRequestParams(req));
            return JsonResponse("""
            {
              "success": true,
              "data": {
                "list": [
                  {
                    "id": 4001,
                    "filename": "drone_4k.MP4",
                    "filesize": 125000000,
                    "time": 1760688000,
                    "indexed_time": 1760688002500,
                    "owner_user_id": 7,
                    "folder_id": 50,
                    "type": "video",
                    "additional": {
                      "orientation": 1,
                      "orientation_original": 1,
                      "provider_user_id": 7,
                      "resolution": { "width": 3840, "height": 2160 },
                      "thumbnail": { "unit_id": 40019, "cache_key": "40019_k", "sm": "ready", "m": "ready", "xl": "broken" },
                      "video_meta": { "duration": 94500, "video_codec": "hevc", "frame_rate_num": 60000, "frame_rate_den": 1001, "bitrate": 45000000 },
                      "video_convert": [{ "quality": "high" }, { "quality": "mobile" }],
                      "address": { "country": "China", "state": "Shanghai", "city": "Shanghai", "district": "Pudong", "route": "Century Ave" },
                      "gps": { "latitude": 31.2304, "longitude": 121.4737 },
                      "folder": { "id": 50, "name": "/2026/Drone" }
                    }
                  }
                ]
              }
            }
            """);
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        var item = await repo.GetItemDetailsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, 4001);
        Assert.NotNull(item);
        Assert.Equal("get", captured[0]["method"]);
        Assert.Equal("5", captured[0]["version"]);
        Assert.Contains("\"folder\"", captured[0]["additional"], StringComparison.Ordinal);

        Assert.Equal(40019, item!.EffectiveThumbnailUnitId);
        Assert.True(item.ThumbnailSmReady);
        Assert.True(item.ThumbnailMReady);
        Assert.False(item.ThumbnailXlReady);
        Assert.Equal("hevc", item.VideoCodec);
        Assert.True(item.Is4K);
        Assert.True(item.IsHevc);
        Assert.True(item.IsHighFrameRate);
        Assert.Equal(59.94, item.VideoFrameRate!.Value, 2);
        Assert.Equal(45000000, item.VideoBitrate);
        Assert.Equal(["high", "mobile"], item.VideoConvertQualities);
        Assert.Equal(7, item.ProviderUserId);
        Assert.Equal("China, Shanghai, Pudong, Century Ave", item.FullAddress);
        Assert.Equal("/2026/Drone", item.FolderPath);
        Assert.Equal(8.3, item.Megapixels!.Value, 1);

        // 验证照片特殊格式徽章分类：普通 jpg 返回 null，RAW/HEIC/GIF/JFIF/LIVE 返回对应标识
        var jpg = new PhotoItem(1, PhotoSpace.Personal, "IMG_001.JPG", 100, 1, 1, 7, 1, "photo");
        var raw = new PhotoItem(2, PhotoSpace.Personal, "DSC_001.ARW", 100, 1, 1, 7, 1, "photo");
        var heic = new PhotoItem(3, PhotoSpace.Personal, "IMG_002.HEIC", 100, 1, 1, 7, 1, "photo");
        var live = new PhotoItem(4, PhotoSpace.Personal, "IMG_003.HEIC", 100, 1, 1, 7, 1, "live");
        Assert.Null(jpg.SpecialPhotoFormatKey);
        Assert.Equal("RAW", raw.SpecialPhotoFormatKey);
        Assert.Equal("HEIC", heic.SpecialPhotoFormatKey);
        Assert.Equal("LIVE", live.SpecialPhotoFormatKey);
    }

    [Fact]
    public async Task RotateItemSendsCounterClockwiseActionAndVerifiesReadBackOrientation()
    {
        var calls = new List<Dictionary<string, string>>();
        var readBackOrientation = 8;
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            calls.Add(p);
            if (p["method"] == "get")
            {
                return JsonResponse($$"""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 501,
                        "filename": "portrait.jpg",
                        "filesize": 1024,
                        "time": 1760688000,
                        "indexed_time": 1760688001000,
                        "owner_user_id": 7,
                        "folder_id": 1,
                        "type": "photo",
                        "additional": { "orientation": {{readBackOrientation}} }
                      }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{}}""");
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        // 1) 正常静态 JPG 逆时针旋转（1 -> 8）并通过 Item.get v5 回读验证
        var photo = new PhotoItem(501, PhotoSpace.Personal, "portrait.jpg", 1024, 1760688000, 1760688001000, 7, 1, "photo", Orientation: 1);
        var okResult = await repo.RotateItemAsync(TestProfile, caps, TestSession, photo);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, okResult.Mutation.Status);
        Assert.Equal(8, okResult.ExpectedOrientation);
        Assert.Equal(8, okResult.UpdatedItem!.Orientation);
        Assert.Equal("set", calls[0]["method"]);
        Assert.Equal("2", calls[0]["version"]);
        Assert.Equal("\"counter_clockwise\"", calls[0]["rotate_action"]);
        Assert.Equal("get", calls[1]["method"]);
        Assert.Equal("5", calls[1]["version"]);

        // 2) 回读方向不一致时降级为 SubmittedButUnverified，绝不误报确认成功
        readBackOrientation = 1;
        var unverifiedResult = await repo.RotateItemAsync(TestProfile, caps, TestSession, photo);
        Assert.Equal(MutationResultStatus.SubmittedButUnverified, unverifiedResult.Mutation.Status);

        // 3) 视频 / GIF / WebP / 360 禁止旋转（直接校验拦截，不发出网络请求）
        var callsBefore = calls.Count;
        var video = new PhotoItem(502, PhotoSpace.Personal, "clip.mp4", 1024, 1, 1, 7, 1, "video");
        var gif = new PhotoItem(503, PhotoSpace.Personal, "anim.gif", 1024, 1, 1, 7, 1, "photo");
        var webp = new PhotoItem(504, PhotoSpace.Personal, "img.webp", 1024, 1, 1, 7, 1, "photo");
        Assert.Equal(MutationResultStatus.ConfirmedFailure, (await repo.RotateItemAsync(TestProfile, caps, TestSession, video)).Mutation.Status);
        Assert.Equal(MutationResultStatus.ConfirmedFailure, (await repo.RotateItemAsync(TestProfile, caps, TestSession, gif)).Mutation.Status);
        Assert.Equal(MutationResultStatus.ConfirmedFailure, (await repo.RotateItemAsync(TestProfile, caps, TestSession, webp)).Mutation.Status);
        Assert.Equal(callsBefore, calls.Count);
    }

    [Fact]
    public async Task ListFoldersResolvesRootViaFolderGetV2SendsSortAndFallsBackWithoutAdditional()
    {
        var calls = new List<Dictionary<string, string>>();
        var rejectFolderAdditional = false;
        var rejectItemAdditional = false;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            calls.Add(p);
            var api = p["api"];
            var method = p["method"];

            if (api == "SYNO.Foto.Browse.Folder" && method == "get")
            {
                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "folder": {
                      "id": 17,
                      "name": "/",
                      "parent": 0,
                      "owner_user_id": 7,
                      "shared": false
                    }
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Folder" && method == "list")
            {
                if (rejectFolderAdditional && p.ContainsKey("additional"))
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 201,
                        "name": "/MobileBackup",
                        "parent": 17,
                        "owner_user_id": 7,
                        "shared": false
                      }
                    ]
                  }
                }
                """);
            }

            if (api == "SYNO.Foto.Browse.Item" && method == "list")
            {
                if (rejectItemAdditional && p.TryGetValue("additional", out var add) && add.Contains("exif", StringComparison.Ordinal))
                {
                    return JsonResponse("""{"success":false,"error":{"code":120}}""");
                }

                return JsonResponse("""
                {
                  "success": true,
                  "data": {
                    "list": [
                      {
                        "id": 901,
                        "filename": "root_pic.jpg",
                        "filesize": 2048,
                        "time": 1760688000,
                        "indexed_time": 1760688001000,
                        "owner_user_id": 7,
                        "folder_id": 17,
                        "type": "photo"
                      }
                    ]
                  }
                }
                """);
            }

            return JsonResponse("""{"success":true,"data":{"list":[]}}""");
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        // 1) parentFolderId=0 时先调用 Browse.Folder.get v2(name="/")，再带真实 id + sort_by + sort_direction + additional 调 list v2
        var folders = await repo.ListFoldersAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, parentFolderId: 0);
        var folder = Assert.Single(folders);
        Assert.Equal(201, folder.Id);
        Assert.Equal("MobileBackup", folder.Name);

        Assert.Equal("get", calls[0]["method"]);
        Assert.Equal("2", calls[0]["version"]);
        Assert.Equal("\"/\"", calls[0]["name"]);
        Assert.Contains("access_permission", calls[0]["additional"], StringComparison.Ordinal);

        Assert.Equal("list", calls[1]["method"]);
        Assert.Equal("2", calls[1]["version"]);
        Assert.Equal("17", calls[1]["id"]);
        Assert.Equal("\"filename\"", calls[1]["sort_by"]);
        Assert.Equal("\"asc\"", calls[1]["sort_direction"]);
        Assert.Equal("""["thumbnail"]""", calls[1]["additional"]);

        // 2) 当 DSM 拒绝 additional=["thumbnail"] (code=120) 时，平滑移除 additional 重试并成功
        rejectFolderAdditional = true;
        var fallbackFolders = await repo.ListFoldersAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, parentFolderId: 17);
        Assert.Single(fallbackFolders);
        Assert.True(calls[2].ContainsKey("additional"));
        Assert.False(calls[3].ContainsKey("additional"));
        Assert.Equal("17", calls[3]["id"]);
        Assert.Equal("\"filename\"", calls[3]["sort_by"]);

        // 3) FolderId=0 查目录项目时解析真实根目录 ID 并补齐默认排序，遇到 additional 拒绝时降级为精简集合重试
        rejectItemAdditional = true;
        var rootItems = await repo.ListItemsAsync(TestProfile, caps, TestSession, new PhotoItemQuery(PhotoSpace.Personal, FolderId: 0));
        var rootItem = Assert.Single(rootItems);
        Assert.Equal(901, rootItem.Id);
        var retryCall = calls[^1];
        Assert.Equal("17", retryCall["folder_id"]);
        Assert.Equal("\"takentime\"", retryCall["sort_by"]);
        Assert.Equal("\"desc\"", retryCall["sort_direction"]);
        Assert.DoesNotContain("provider_user_id", retryCall["additional"], StringComparison.Ordinal);
        Assert.DoesNotContain("exif", retryCall["additional"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListSharedWithOthersSendsShareModifyTimeSortAndHandlesEmptyList()
    {
        var calls = new List<Dictionary<string, string>>();
        var returnEmpty = false;

        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            calls.Add(p);
            if (returnEmpty)
            {
                return JsonResponse("""{"success":true,"data":{"list":[]}}""");
            }

            return JsonResponse("""
            {
              "success": true,
              "data": {
                "list": [
                  {
                    "id": 808,
                    "name": "Family Shared",
                    "item_count": 12,
                    "shared": true,
                    "additional": {
                      "thumbnail": { "unit_id": 8081, "cache_key": "8081_k" },
                      "sharing_info": { "passphrase": "pp_shared", "sharing_link": "https://nas.local/mo/sharing/pp_shared" }
                    }
                  }
                ]
              }
            }
            """);
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        // 1) 非空响应：必须携带 category="shared" + sort_by="share_modify_time" + sort_direction="desc"
        var shared = await repo.ListSharedWithOthersAsync(TestProfile, caps, TestSession);
        var entry = Assert.Single(shared);
        Assert.Equal(808L, entry.AlbumId);
        Assert.Equal("Family Shared", entry.Name);
        Assert.Equal("pp_shared", entry.Passphrase);
        Assert.Equal("https://nas.local/mo/sharing/pp_shared", entry.SharingLink);
        Assert.Equal(8081L, entry.CoverUnitId);

        Assert.Equal("SYNO.Foto.Browse.Album", calls[0]["api"]);
        Assert.Equal("list", calls[0]["method"]);
        Assert.Equal("4", calls[0]["version"]);
        Assert.Equal("\"shared\"", calls[0]["category"]);
        Assert.Equal("\"share_modify_time\"", calls[0]["sort_by"]);
        Assert.Equal("\"desc\"", calls[0]["sort_direction"]);
        Assert.Equal("""["thumbnail","sharing_info"]""", calls[0]["additional"]);

        // 2) 零共享条目时干净返回空列表
        returnEmpty = true;
        var empty = await repo.ListSharedWithOthersAsync(TestProfile, caps, TestSession);
        Assert.Empty(empty);
    }

    [Fact]
    public async Task TimelineSummaryAggregatesAllMonthsWithoutTruncationAndDerivesConsistentLiveResidual()
    {
        var captured = new List<Dictionary<string, string>>();
        var handler = new RecordingHttpHandler(req =>
        {
            var p = ReadRequestParams(req);
            captured.Add(p);

            if (p["api"] == "SYNO.Foto.Search.Filter")
            {
                return JsonResponse("""{"success":true,"data":{"item_type":[0,1],"camera":[],"lens":[],"aperture":[],"iso":[],"geocoding":[],"general_tag":[]}}""");
            }

            // 构造跨 48 个月（超过 36 个月）的数据：前 36 个月合计 47333，更早 12 个月合计 224181，总计 271514
            var isPhoto = p.TryGetValue("item_type", out var it) && it == "[0]";
            var isVideo = p.TryGetValue("item_type", out var itv) && itv == "[1]";
            var sb = new StringBuilder();
            sb.Append("""{"success":true,"data":{"section":[{"offset":0,"limit":500,"list":[""");
            var idx = 0;
            for (var year = 2026; year >= 2023; year--)
            {
                for (var month = 12; month >= 1; month--)
                {
                    if (idx > 0) sb.Append(',');
                    int count;
                    if (isPhoto)
                    {
                        count = idx == 0 ? 40328 - 35 : (idx < 36 ? 1 : (idx == 36 ? 260529 - 40328 - 11 : 1));
                    }
                    else if (isVideo)
                    {
                        count = idx == 0 ? 907 - 35 : (idx < 36 ? 1 : (idx == 36 ? 1600 - 907 - 11 : 1));
                    }
                    else
                    {
                        // 每个月满足 all >= photo + video：其中 35 个较新月与 11 个较早月各有 1 照片 + 1 视频 = 2 项
                        count = idx == 0 ? 47333 - (35 * 2) : (idx < 36 ? 2 : (idx == 36 ? 271514 - 47333 - (11 * 2) : 2));
                    }

                    sb.Append($$"""{"year":{{year}},"month":{{month}},"day":1,"item_count":{{count}}}""");
                    idx++;
                }
            }

            sb.Append("]}]}}");
            return JsonResponse(sb.ToString());
        });

        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var caps = BuildPhotosCapabilities();

        var allSummary = await repo.GetTimelineSummaryAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "month");
        var photoSummary = await repo.GetTimelineSummaryAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "month", new PhotoItemQuery(PhotoSpace.Personal, Type: "photo"));
        var videoSummary = await repo.GetTimelineSummaryAsync(TestProfile, caps, TestSession, PhotoSpace.Personal, "month", new PhotoItemQuery(PhotoSpace.Personal, Type: "video"));
        var liveSummary = PhotoTimelineSummary.ComputeResidualSummary(allSummary, photoSummary, videoSummary);

        // 顶部总数与“全部月份”计数必须完全相等，绝不可只统计前 36 个月（47333）
        Assert.Equal(271514, allSummary.TotalItemCount);
        var (allMonthsTotal, allMonths) = allSummary.AggregateByMonth();
        Assert.Equal(271514, allMonthsTotal);
        Assert.Equal(48, allMonths.Count);
        Assert.Equal(allSummary.TotalItemCount, allMonths.Sum(static m => m.Count));

        Assert.Equal(260529, photoSummary.TotalItemCount);
        Assert.Equal(260529, photoSummary.AggregateByMonth().AllMonthsTotal);
        Assert.Equal(1600, videoSummary.TotalItemCount);
        Assert.Equal(1600, videoSummary.AggregateByMonth().AllMonthsTotal);

        // Photos + Videos + Live(Residual) == All，零未解释差额
        Assert.Equal(9385, liveSummary.TotalItemCount);
        Assert.Equal(9385, liveSummary.AggregateByMonth().AllMonthsTotal);
        Assert.Equal(allSummary.TotalItemCount, photoSummary.TotalItemCount + videoSummary.TotalItemCount + liveSummary.TotalItemCount);

        // Search.Filter.list v3 必须携带 setting 字段
        var filterOpts = await repo.GetSearchFilterOptionsAsync(TestProfile, caps, TestSession, PhotoSpace.Personal);
        Assert.Equal([0, 1], filterOpts.ItemTypes);
        Assert.Contains("\"item_type\":true", captured[^1]["setting"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task VideoThumbnailSelectsReadySizesDetectsSolidBlackPixelsAndRejectsHtmlErrorBody()
    {
        // 1) m 损坏、sm 与 xl 就绪：网格偏好 m 时必须优先选择 sm -> xl，最后才回退 m
        var videoMBroken = new PhotoItem(
            10, PhotoSpace.Personal, "hevc.MOV", 1024, 1760688000, 1760688000000, 7, 1, "video",
            ThumbnailUnitId: 90010, ThumbnailSmReady: true, ThumbnailMReady: false, ThumbnailXlReady: true, VideoCodec: "hevc");
        Assert.Equal(90010, videoMBroken.EffectiveThumbnailUnitId);
        Assert.Equal(["sm", "xl", "m"], videoMBroken.GetPreferredThumbnailSizes("m"));
        Assert.Equal(["xl", "sm", "m"], videoMBroken.GetPreferredThumbnailSizes("xl"));

        // 2) xl 损坏、m 与 sm 就绪：灯箱偏好 xl 时必须跳过损坏的 xl，优先选 m -> sm
        var videoXlBroken = videoMBroken with { ThumbnailSmReady = true, ThumbnailMReady = true, ThumbnailXlReady = false };
        Assert.Equal(["m", "sm", "xl"], videoXlBroken.GetPreferredThumbnailSizes("xl"));

        // 3) 全部未就绪或服务端未返回标记时，按偏好顺序依次回退
        var unknownReady = videoMBroken with { ThumbnailSmReady = false, ThumbnailMReady = false, ThumbnailXlReady = false };
        Assert.Equal(["m", "sm", "xl"], unknownReady.GetPreferredThumbnailSizes("m"));
        Assert.Equal(["xl", "m", "sm"], unknownReady.GetPreferredThumbnailSizes("xl"));

        // 4) 纯黑帧像素检测：全黑 BGRA 返回 true，任意有效高亮像素返回 false
        var blackBuffer = new byte[4 * 4 * 4]; // 4x4 BGRA，全 0（仅 Alpha=255）
        for (var i = 3; i < blackBuffer.Length; i += 4)
        {
            blackBuffer[i] = 255;
        }

        Assert.True(PhotoItem.AreRgbaPixelsSolidBlack(blackBuffer, 4, 4, 16));

        blackBuffer[20] = 64; // 注入一个非黑通道值
        Assert.False(PhotoItem.AreRgbaPixelsSolidBlack(blackBuffer, 4, 4, 16));
        Assert.False(PhotoItem.AreRgbaPixelsSolidBlack([], 0, 0, 0));

        // 5) GetEntityThumbnailBytesAsync 必须拒收 HTTP 200 HTML 报错页，放行真实 JPEG
        var returnHtml = true;
        var handler = new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = returnHtml
                ? new StringContent("<html><body>500 error</body></html>", Encoding.UTF8, "text/html")
                : new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xD9]),
        });
        var repo = new DsmPhotosRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        Assert.Null(await repo.GetEntityThumbnailBytesAsync(TestProfile, TestSession, PhotoSpace.Personal, PhotoEntityThumbnailKind.Unit, 90010, "k", "m"));
        returnHtml = false;
        Assert.NotNull(await repo.GetEntityThumbnailBytesAsync(TestProfile, TestSession, PhotoSpace.Personal, PhotoEntityThumbnailKind.Unit, 90010, "k", "m"));
    }

    [Fact]
    public void ExifOrientationMapsAllEightValuesToDistinctLocalizedResourceKeys()
    {
        var keys = Enumerable.Range(1, 8)
            .Select(PhotoItem.GetOrientationLocalizationKey)
            .ToArray();

        Assert.Equal(8, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.StartsWith("PhotosOrientation", k, StringComparison.Ordinal));
        Assert.Equal("PhotosOrientationNormal", PhotoItem.GetOrientationLocalizationKey(1));
        Assert.Equal("PhotosOrientationRotate180", PhotoItem.GetOrientationLocalizationKey(3));
        Assert.Equal("PhotosOrientationRotate90Cw", PhotoItem.GetOrientationLocalizationKey(6));
        Assert.Equal("PhotosOrientationRotate90Ccw", PhotoItem.GetOrientationLocalizationKey(8));
        Assert.Equal("PhotosOrientationNormal", PhotoItem.GetOrientationLocalizationKey(0));
        Assert.Equal("PhotosOrientationNormal", PhotoItem.GetOrientationLocalizationKey(99));
    }

    [Fact]
    public async Task VideoThumbnailProtectsDarkNightFramesSupportsReadyAliasesAndCascadesUsingUnitId()
    {
        // 1) 纯黑帧与极轻微压缩噪点（>=98.5% 像素 <=8 且最大通道 <=16）判定为纯黑；夜景暗帧带亮点或低亮度内容不误判
        const int w = 20;
        const int h = 20;
        const int rowBytes = w * 4;
        var pureBlack = new byte[h * rowBytes];
        for (var i = 3; i < pureBlack.Length; i += 4)
        {
            pureBlack[i] = 255;
        }

        Assert.True(PhotoItem.AreRgbaPixelsSolidBlack(pureBlack, w, h, rowBytes));

        // 注入 1%（4 像素）微弱噪点 RGB=12（<=16），99% 像素仍 <=8 -> 仍属纯黑无效帧
        var noisyBlack = (byte[])pureBlack.Clone();
        for (var p = 0; p < 4; p++)
        {
            noisyBlack[p * 4] = 12;
        }

        Assert.True(PhotoItem.AreRgbaPixelsSolidBlack(noisyBlack, w, h, rowBytes));

        // 注入 1 个真实夜景亮点像素 RGB=140（>16）-> 绝不误判为纯黑帧
        var darkNightWithLamp = (byte[])pureBlack.Clone();
        darkNightWithLamp[0] = 140;
        Assert.False(PhotoItem.AreRgbaPixelsSolidBlack(darkNightWithLamp, w, h, rowBytes));

        // 注入 5%（20 像素）微亮区域 RGB=14（近黑比例 95% < 98.5%）-> 绝不误判为纯黑帧
        var dimIndoorFrame = (byte[])pureBlack.Clone();
        for (var p = 0; p < 20; p++)
        {
            dimIndoorFrame[p * 4] = 14;
        }

        Assert.False(PhotoItem.AreRgbaPixelsSolidBlack(dimIndoorFrame, w, h, rowBytes));

        // 2) ParsePhotoItems 兼容 m_ready/sm_ready/xl_ready 布尔键与 done/ame_defect 状态，并保留 unit_id != item.id
        var listHandler = new RecordingHttpHandler(_ => JsonResponse("""
        {
          "success": true,
          "data": {
            "list": [
              {
                "id": 6001,
                "filename": "hevc_night.MOV",
                "filesize": 50000000,
                "time": 1766700000,
                "indexed_time": 1766700000000,
                "owner_user_id": 7,
                "folder_id": 1,
                "type": "video",
                "additional": {
                  "thumbnail": { "unit_id": 96001, "cache_key": "96001_ck", "sm": "done", "m": "ame_defect", "xl_ready": true },
                  "video_meta": { "duration": 601000, "video_codec": "hevc" }
                }
              }
            ]
          }
        }
        """));
        var listRepo = new DsmPhotosRepository(_ => new DsmApiClient(listHandler, disposeHandler: false));
        var parsed = Assert.Single(await listRepo.ListItemsAsync(TestProfile, BuildPhotosCapabilities(), TestSession, new PhotoItemQuery(PhotoSpace.Personal)));
        Assert.Equal(6001, parsed.Id);
        Assert.Equal(96001, parsed.EffectiveThumbnailUnitId);
        Assert.True(parsed.ThumbnailSmReady);
        Assert.False(parsed.ThumbnailMReady);
        Assert.True(parsed.ThumbnailXlReady);
        Assert.Equal(["sm", "xl", "m"], parsed.GetPreferredThumbnailSizes("m"));

        // 3) 级联回退：sm 返回纯黑字节（被判定不可用）-> xl 返回有效 JPEG；全程传 id=unit_id(96001) 与 type=unit
        var requestedUris = new List<Uri>();
        byte[] blackJpegMarker = [0xFF, 0xD8, 0x00, 0x00];
        byte[] goodJpegMarker = [0xFF, 0xD8, 0x11, 0x22];
        var thumbHandler = new RecordingHttpHandler(req =>
        {
            requestedUris.Add(req.RequestUri!);
            var qs = HttpUtility.ParseQueryString(req.RequestUri!.Query);
            return qs["size"] switch
            {
                "sm" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(blackJpegMarker) },
                "xl" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(goodJpegMarker) },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });

        var thumbRepo = new DsmPhotosRepository(_ => new DsmApiClient(thumbHandler, disposeHandler: false));
        var best = await thumbRepo.GetBestItemThumbnailBytesAsync(
            TestProfile,
            TestSession,
            parsed,
            preferredSize: "m",
            isUnusableImage: bytes => bytes.SequenceEqual(blackJpegMarker));

        Assert.Equal(goodJpegMarker, best);
        Assert.Equal(2, requestedUris.Count);
        var q0 = HttpUtility.ParseQueryString(requestedUris[0].Query);
        var q1 = HttpUtility.ParseQueryString(requestedUris[1].Query);
        Assert.Equal("96001", q0["id"]);
        Assert.Equal("unit", q0["type"]);
        Assert.Equal("sm", q0["size"]);
        Assert.Equal("96001", q1["id"]);
        Assert.Equal("xl", q1["size"]);

        // 4) 当所有尺寸均未标记 ready（如 m=ame_defect/sm=broken/xl=waiting）时，经由 IPhotosRepository 仍会完整级联 m -> sm -> xl
        var noneReadyItem = parsed with { ThumbnailSmReady = false, ThumbnailMReady = false, ThumbnailXlReady = false };
        var noneReadySizes = new List<string>();
        var noneReadyHandler = new RecordingHttpHandler(req =>
        {
            var size = HttpUtility.ParseQueryString(req.RequestUri!.Query)["size"] ?? string.Empty;
            noneReadySizes.Add(size);
            return size == "xl"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(goodJpegMarker) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        IPhotosRepository repoViaInterface = new DsmPhotosRepository(_ => new DsmApiClient(noneReadyHandler, disposeHandler: false));
        var fallbackBytes = await repoViaInterface.GetBestItemThumbnailBytesAsync(TestProfile, TestSession, noneReadyItem, preferredSize: "m");
        Assert.Equal(goodJpegMarker, fallbackBytes);
        Assert.Equal(["m", "sm", "xl"], noneReadySizes);
    }

    [Fact]
    public void LivePhotoMonthAggregationMergesObservedDecemberMonthAndFolderRootHidesEmptyMediaToolbar()
    {
        // 1) 当 2026-12 实况照片已被服务端 photo 桶计入导致差值为 0 时，合并已加载的 2026-12 观测数后不得遗漏 2026-12，
        //    且顶部实况照片计数与月份条“全部月份”计数读取同一 ResolveUnifiedMonthSummary 数值完全一致。
        var allSummary = new PhotoTimelineSummary(
            PhotoSpace.Personal, "month", 120,
            [new PhotoTimelineBucket(2026, 12, 1, 100), new PhotoTimelineBucket(2026, 11, 1, 20)]);
        var photoSummary = new PhotoTimelineSummary(
            PhotoSpace.Personal, "month", 98,
            [new PhotoTimelineBucket(2026, 12, 1, 95), new PhotoTimelineBucket(2026, 11, 1, 3)]);
        var videoSummary = new PhotoTimelineSummary(
            PhotoSpace.Personal, "month", 6,
            [new PhotoTimelineBucket(2026, 12, 1, 5), new PhotoTimelineBucket(2026, 11, 1, 1)]);

        var liveResidual = PhotoTimelineSummary.ComputeResidualSummary(allSummary, photoSummary, videoSummary);
        Assert.Single(liveResidual.Buckets);
        Assert.Equal("2026-11", liveResidual.Buckets[0].MonthKey);
        Assert.Equal(16, liveResidual.Buckets[0].ItemCount);

        var observed = new Dictionary<string, int>(StringComparer.Ordinal) { ["2026-12"] = 49, ["2026-11"] = 120 };
        var (unifiedTotal, months) = PhotoTimelineSummary.ResolveUnifiedMonthSummary(liveResidual, observed);
        Assert.Equal(2, months.Count);
        Assert.Equal(("2026-12", 49), months[0]);
        Assert.Equal(("2026-11", 120), months[1]);
        Assert.Equal(169, unifiedTotal);
        Assert.Equal(unifiedTotal, liveResidual.AggregateByMonthWithObserved(observed).AllMonthsTotal);

        // 2) 文件夹根目录无直接媒体项时（即使残留筛选态）始终隐藏全 0 媒体筛选条与时间线排序栏；子目录按规则显示或隐藏
        Assert.False(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: true, loadedMediaTileCount: 0, hasActiveFilters: false, isFolderRoot: true));
        Assert.False(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: true, loadedMediaTileCount: 0, hasActiveFilters: true, isFolderRoot: true));
        Assert.False(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: true, loadedMediaTileCount: 0, hasActiveFilters: false, isFolderRoot: false));
        Assert.True(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: true, loadedMediaTileCount: 5, hasActiveFilters: false, isFolderRoot: false));
        Assert.True(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: true, loadedMediaTileCount: 0, hasActiveFilters: true, isFolderRoot: false));
        Assert.True(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: true, isFoldersPage: false, loadedMediaTileCount: 0, hasActiveFilters: false));
        Assert.False(PhotoWorkspaceUiRules.ShouldShowMediaToolbar(isShowingGridView: false, isFoldersPage: false, loadedMediaTileCount: 10, hasActiveFilters: false));
    }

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
}
