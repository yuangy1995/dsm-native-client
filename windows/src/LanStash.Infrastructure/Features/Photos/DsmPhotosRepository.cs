using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;
using LanStash.Infrastructure.Features.Files;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Photos;

/// <summary>
/// Synology Photos 仓储实现，严格遵循 docs/api/reference/photos.md：
/// - 个人空间 SYNO.Foto.* 与共享空间 SYNO.FotoTeam.* 分离；
/// - 共享空间未启用返回 DSM 错误码 801 时精准识别为未启用；
/// - 时间单位严格按 time=Unix秒、indexed_time=Unix毫秒、video_meta.duration=毫秒换算为秒解析；
/// - 删除主流程走 BackgroundTask.File.delete v1；
/// - 下载与流媒体响应流封装 OwnedPhotoDownloadStream 确保 HttpResponseMessage 与 DsmApiClient 同步释放不泄漏。
/// </summary>
public sealed partial class DsmPhotosRepository(Func<NasProfile, DsmApiClient> clientFactory) : IPhotosRepository
{
    private const string ItemAdditional =
        """["thumbnail","resolution","orientation","video_convert","video_meta","provider_user_id","exif","tag","rating","description","address","gps"]""";

    private const string FolderItemAdditional =
        """["thumbnail","resolution","orientation","video_convert","video_meta","exif","tag","rating","description","gps"]""";

    private const string FolderItemMinimalAdditional =
        """["thumbnail","resolution","orientation","video_convert","video_meta","rating"]""";

    private const string ItemDetailAdditional =
        """["folder","thumbnail","resolution","orientation","video_convert","video_meta","provider_user_id","exif","tag","rating","description","address","gps","geocoding_id","motion_photo","person"]""";

    private const string SearchFilterSetting =
        """{"item_type":true,"time":true,"person":true,"geocoding":true,"rating":true,"general_tag":true,"camera":true,"lens":true,"iso":true,"aperture":true,"focal_length_group":true,"exposure_time_group":true}""";

    private static readonly string[] PreferredStreamQualities =
        ["raw", "orig_h264", "high", "medium", "low", "mobile"];

    private static readonly string[] AddressComponents =
        ["country", "state", "county", "city", "town", "district", "village", "route", "landmark"];

    private static string Ns(PhotoSpace space) => space == PhotoSpace.Shared ? "SYNO.FotoTeam" : "SYNO.Foto";

    public async Task<PhotoUserCapabilities> GetUserCapabilitiesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var userCap = capabilities.Require("SYNO.Foto.UserInfo", 1, 1);
        using var client = clientFactory(profile);
        var me = await client.SendJsonAsync(
            profile, userCap.Path, userCap.Name, "me", 1, userCap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var sharedEnabled = false;
        if (capabilities.TryFind("SYNO.Foto.Setting.TeamSpace", out var teamCap))
        {
            try
            {
                var teamData = await client.SendJsonAsync(
                    profile, teamCap.Path, teamCap.Name, "get", 1, teamCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                sharedEnabled = DsmFileRepository.ReadBool(teamData, "enabled");
            }
            catch (AppErrorException ex) when (ex.DsmCode == 801)
            {
                sharedEnabled = false;
            }
        }

        return new PhotoUserCapabilities(
            Enabled: DsmFileRepository.ReadBool(me, "enabled"),
            UserId: (int)DsmFileRepository.ReadLong(me, "id"),
            IsAdmin: DsmFileRepository.ReadBool(me, "is_admin"),
            SharedSpaceEnabled: sharedEnabled,
            DisplayName: DsmFileRepository.ReadString(me, "name") ?? profile.UsernameHint ?? string.Empty);
    }

    public async Task<PhotoSpaceAvailability> CheckAvailableSpacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var personalEnabled = false;
        var sharedEnabled = false;
        var disabledBy801 = false;

        using var client = clientFactory(profile);

        if (capabilities.TryFind("SYNO.Foto.UserInfo", out var userCap))
        {
            var me = await client.SendJsonAsync(
                profile, userCap.Path, userCap.Name, "me", 1, userCap.RequestFormat,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            personalEnabled = DsmFileRepository.ReadBool(me, "enabled");
        }

        string? teamSpacePermission = null;
        if (capabilities.TryFind("SYNO.Foto.Setting.User", out var userSetCap))
        {
            try
            {
                var userSet = await client.SendJsonAsync(
                    profile, userSetCap.Path, userSetCap.Name, "get", 1, userSetCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                if (userSet.ValueKind == JsonValueKind.Object && userSet.TryGetProperty("enable_home_service", out _))
                {
                    personalEnabled = personalEnabled && DsmFileRepository.ReadBool(userSet, "enable_home_service");
                }

                teamSpacePermission = DsmFileRepository.ReadString(userSet, "team_space_permission");
            }
            catch (AppErrorException ex) when (ex.Category is AppErrorCategory.ApiUnavailable or AppErrorCategory.PermissionDenied)
            {
                // Setting.User 读取不可用时不掩盖其他空间的可用性判定。
            }
        }

        if (capabilities.TryFind("SYNO.Foto.Setting.TeamSpace", out var teamCap))
        {
            try
            {
                var teamData = await client.SendJsonAsync(
                    profile, teamCap.Path, teamCap.Name, "get", 1, teamCap.RequestFormat,
                    session: session, cancellationToken: ct).ConfigureAwait(false);
                sharedEnabled = DsmFileRepository.ReadBool(teamData, "enabled");
                if (sharedEnabled && string.Equals(teamSpacePermission, "none", StringComparison.OrdinalIgnoreCase))
                {
                    sharedEnabled = false;
                }
            }
            catch (AppErrorException ex) when (ex.DsmCode == 801)
            {
                sharedEnabled = false;
                disabledBy801 = true;
            }
        }
        else if (capabilities.TryFind("SYNO.FotoTeam.Browse.Folder", out var teamFolderCap))
        {
            try
            {
                await client.SendJsonAsync(
                    profile, teamFolderCap.Path, teamFolderCap.Name, "list", 1, teamFolderCap.RequestFormat,
                    new Dictionary<string, string> { ["offset"] = "0", ["limit"] = "1" },
                    session, cancellationToken: ct).ConfigureAwait(false);
                sharedEnabled = true;
            }
            catch (AppErrorException ex) when (ex.DsmCode == 801)
            {
                sharedEnabled = false;
                disabledBy801 = true;
            }
            catch (AppErrorException ex) when (ex.Category == AppErrorCategory.PermissionDenied)
            {
                sharedEnabled = false;
            }
        }

        var available = new List<PhotoSpace>(2);
        if (personalEnabled) available.Add(PhotoSpace.Personal);
        if (sharedEnabled) available.Add(PhotoSpace.Shared);

        return new PhotoSpaceAvailability(personalEnabled, sharedEnabled, disabledBy801, available);
    }

    public Task<IReadOnlyList<PhotoItem>> ListItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, long? folderId = null, long? albumId = null, CancellationToken ct = default) =>
        ListItemsAsync(
            profile,
            capabilities,
            session,
            new PhotoItemQuery(Space: space, Offset: offset, Limit: limit, FolderId: folderId, AlbumId: albumId),
            ct);

    public async Task<IReadOnlyList<PhotoItem>> ListItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItemQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var isLiveFilter = string.Equals(query.Type, "live", StringComparison.OrdinalIgnoreCase);

        // “最近添加”智能分类优先走 <NS>.Browse.RecentlyAdded.list v1。
        if (query.RecentlyAdded &&
            query.FolderId is null &&
            query.AlbumId is null &&
            query.ConceptId is null &&
            !HasFilterDimensions(query) &&
            capabilities.TryFind($"{Ns(query.Space)}.Browse.RecentlyAdded", out var recentCap))
        {
            using var recentClient = clientFactory(profile);
            var recentData = await recentClient.SendJsonAsync(
                profile, recentCap.Path, recentCap.Name, "list", 1, recentCap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["offset"] = query.Offset.ToString(CultureInfo.InvariantCulture),
                    ["limit"] = query.Limit.ToString(CultureInfo.InvariantCulture),
                    ["additional"] = ItemAdditional,
                },
                session, cancellationToken: ct).ConfigureAwait(false);
            var recentItems = ParsePhotoItems(recentData, query.Space);
            return isLiveFilter ? recentItems.Where(static i => i.IsLivePhoto).ToArray() : recentItems;
        }

        // 相册上下文始终走统一 SYNO.Foto.Browse.Item，由 owner_user_id 推导每项真实归属空间。
        var apiName = query.AlbumId is not null
            ? "SYNO.Foto.Browse.Item"
            : $"{Ns(query.Space)}.Browse.Item";
        var cap = capabilities.Require(apiName, 1, 7);

        var useFilterMethod = !query.PreferSimpleList &&
                              query.FolderId is null &&
                              query.AlbumId is null &&
                              query.ConceptId is null &&
                              cap.SupportsVersion(2) &&
                              HasFilterDimensions(query);

        var parameters = new Dictionary<string, string>
        {
            ["offset"] = query.Offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = query.Limit.ToString(CultureInfo.InvariantCulture),
            ["additional"] = query.FolderId is not null ? FolderItemAdditional : ItemAdditional,
        };

        string method;
        int version;
        if (useFilterMethod)
        {
            method = "list_with_filter";
            version = 2;
            AppendFilterParameters(parameters, query, cap.RequestFormat);
        }
        else
        {
            method = "list";
            version = cap.SupportsVersion(4) ? 4 : cap.SelectedVersion!.Value;

            if (query.FolderId is { } folderId)
            {
                var resolvedFolderId = folderId;
                if (resolvedFolderId <= 0)
                {
                    var rootFolder = await GetRootFolderAsync(profile, capabilities, session, query.Space, ct)
                        .ConfigureAwait(false);
                    if (rootFolder is { Id: > 0 })
                    {
                        resolvedFolderId = rootFolder.Id;
                    }
                }

                if (resolvedFolderId > 0)
                {
                    parameters["folder_id"] = resolvedFolderId.ToString(CultureInfo.InvariantCulture);
                }
            }

            if (query.AlbumId is { } albumId)
            {
                parameters["album_id"] = albumId.ToString(CultureInfo.InvariantCulture);
            }

            if (query.PersonId is { } personId)
            {
                parameters["person_id"] = personId.ToString(CultureInfo.InvariantCulture);
            }

            if (query.ConceptId is { } conceptId)
            {
                parameters["concept_id"] = conceptId.ToString(CultureInfo.InvariantCulture);
            }

            if (query.TagId is { } tagId)
            {
                parameters["general_tag_id"] = tagId.ToString(CultureInfo.InvariantCulture);
            }

            if (query.LocationId is { } locationId)
            {
                parameters["geocoding_id"] = locationId.ToString(CultureInfo.InvariantCulture);
            }

            if (!isLiveFilter &&
                query.Type is not null &&
                (string.Equals(query.Type, "photo", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(query.Type, "video", StringComparison.OrdinalIgnoreCase)))
            {
                parameters["type"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, query.Type.ToLowerInvariant());
            }

            if (query.StartTimeUnixSeconds is { } startTime)
            {
                parameters["start_time"] = startTime.ToString(CultureInfo.InvariantCulture);
            }

            if (query.EndTimeUnixSeconds is { } endTime)
            {
                parameters["end_time"] = endTime.ToString(CultureInfo.InvariantCulture);
            }
        }

        if (!string.IsNullOrWhiteSpace(query.SortBy))
        {
            parameters["sort_by"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, query.SortBy);
        }
        else if (query.FolderId is not null)
        {
            parameters["sort_by"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "takentime");
        }

        if (!string.IsNullOrWhiteSpace(query.SortDirection))
        {
            parameters["sort_direction"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, query.SortDirection);
        }
        else if (query.FolderId is not null)
        {
            parameters["sort_direction"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "desc");
        }

        using var client = clientFactory(profile);
        JsonElement data;
        try
        {
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, method, version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (query.FolderId is not null && IsRetryableParameterRejection(ex))
        {
            // 部分 DSM Photos 版本在目录 Item.list 中仅接受精简 additional 字段集合，遇参数拒绝时平滑降级重试。
            parameters["additional"] = FolderItemMinimalAdditional;
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, method, version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }

        var items = ParsePhotoItems(data, query.Space, deriveSpaceFromOwner: query.AlbumId is not null);
        return isLiveFilter ? items.Where(static i => i.IsLivePhoto).ToArray() : items;
    }

    public async Task<PhotoTimelineSummary> GetTimelineSummaryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string groupUnit = "month", PhotoItemQuery? filter = null, CancellationToken ct = default)
    {
        var normalizedUnit = string.Equals(groupUnit, "day", StringComparison.OrdinalIgnoreCase) ? "day" : "month";
        var apiName = $"{Ns(space)}.Browse.Timeline";
        if (!capabilities.TryFind(apiName, out var rawCap))
        {
            return new PhotoTimelineSummary(space, normalizedUnit, 0, []);
        }

        var useFilter = filter is not null &&
                        filter.FolderId is null &&
                        filter.AlbumId is null &&
                        filter.ConceptId is null &&
                        HasFilterDimensions(filter) &&
                        rawCap.SupportsVersion(3);

        var parameters = new Dictionary<string, string>
        {
            ["timeline_group_unit"] = DsmFileRepository.FormatStringParam(rawCap.RequestFormat, normalizedUnit),
        };

        string method;
        int version;
        if (useFilter && filter is not null)
        {
            method = "get_with_filter";
            version = 3;
            AppendFilterParameters(parameters, filter, rawCap.RequestFormat);
        }
        else
        {
            method = "get";
            version = rawCap.SupportsVersion(5) ? 5 : rawCap.SelectVersion(1, 5).SelectedVersion!.Value;
            if (filter?.FolderId is { } fid) parameters["folder_id"] = fid.ToString(CultureInfo.InvariantCulture);
            if (filter?.AlbumId is { } aid) parameters["album_id"] = aid.ToString(CultureInfo.InvariantCulture);
            if (filter?.ConceptId is { } cid) parameters["concept_id"] = cid.ToString(CultureInfo.InvariantCulture);
            if (filter?.PersonId is { } pid) parameters["person_id"] = pid.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, rawCap.Path, rawCap.Name, method, version, rawCap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        var buckets = new List<PhotoTimelineBucket>();
        var total = 0;
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("section", out var sections) &&
            sections.ValueKind == JsonValueKind.Array)
        {
            foreach (var sec in sections.EnumerateArray())
            {
                if (sec.ValueKind != JsonValueKind.Object ||
                    !sec.TryGetProperty("list", out var list) ||
                    list.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var entry in list.EnumerateArray())
                {
                    var year = (int)DsmFileRepository.ReadLong(entry, "year");
                    var month = (int)DsmFileRepository.ReadLong(entry, "month");
                    var day = (int)DsmFileRepository.ReadLong(entry, "day");
                    var count = (int)DsmFileRepository.ReadLong(entry, "item_count");
                    if (count <= 0)
                    {
                        continue;
                    }

                    buckets.Add(new PhotoTimelineBucket(year, month, day, count));
                    total += count;
                }
            }
        }

        return new PhotoTimelineSummary(space, normalizedUnit, total, buckets);
    }

    public async Task<PhotoFolder?> GetRootFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, CancellationToken ct = default)
    {
        var apiName = $"{Ns(space)}.Browse.Folder";
        var cap = capabilities.Require(apiName, 1, 2);
        var version = cap.SupportsVersion(2) ? 2 : cap.SelectedVersion!.Value;
        var parameters = new Dictionary<string, string>
        {
            ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "/"),
        };
        if (version >= 2)
        {
            parameters["additional"] = """["access_permission"]""";
        }

        using var client = clientFactory(profile);
        JsonElement data;
        try
        {
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "get", version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (parameters.ContainsKey("additional") && IsRetryableParameterRejection(ex))
        {
            parameters.Remove("additional");
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "get", version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }

        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("folder", out var folderEl) &&
            folderEl.ValueKind == JsonValueKind.Object)
        {
            var folder = ParseFolder(folderEl, space);
            return folder.Id > 0 ? folder : null;
        }

        return null;
    }

    public async Task<IReadOnlyList<PhotoFolder>> ListFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long parentFolderId = 0, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var apiName = $"{Ns(space)}.Browse.Folder";
        var cap = capabilities.Require(apiName, 1, 2);
        var version = cap.SupportsVersion(2) ? 2 : cap.SelectedVersion!.Value;

        // 严格遵循 photos-library.md 与 SynologyPhotosRepository.swift：根目录必须先经 Browse.Folder.get v2(name="/") 解析真实 id。
        var effectiveParentId = parentFolderId;
        if (effectiveParentId <= 0)
        {
            var rootFolder = await GetRootFolderAsync(profile, capabilities, session, space, ct).ConfigureAwait(false);
            if (rootFolder is { Id: > 0 })
            {
                effectiveParentId = rootFolder.Id;
            }
        }

        var parameters = new Dictionary<string, string>
        {
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["sort_by"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "filename"),
            ["sort_direction"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "asc"),
        };
        if (effectiveParentId > 0)
        {
            parameters["id"] = effectiveParentId.ToString(CultureInfo.InvariantCulture);
        }

        if (version >= 2)
        {
            parameters["additional"] = """["thumbnail"]""";
        }

        using var client = clientFactory(profile);
        JsonElement data;
        try
        {
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "list", version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (parameters.ContainsKey("additional") && IsRetryableParameterRejection(ex))
        {
            // 若 DSM 拒绝 Browse.Folder.list 的 additional=["thumbnail"]，移除 additional 平滑重试，保留目录浏览主流程。
            parameters.Remove("additional");
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "list", version, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }

        var result = new List<PhotoFolder>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                result.Add(ParseFolder(item, space));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PhotoAlbum>> ListAlbumsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Foto.Browse.Album", 1, 5);
        var version = cap.SupportsVersion(4) ? 4 : cap.SelectedVersion!.Value;
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", version, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["category"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "normal_share_with_me"),
                ["additional"] = """["thumbnail","sharing_info"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoAlbum>();
        if (data.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                result.Add(ParseAlbum(item));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PhotoPerson>> ListPeopleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require($"{Ns(space)}.Browse.Person", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = """["thumbnail"]""",
                ["show_more"] = "true",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoPerson>();
        if (data.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var (unitId, cacheKey, _) = ParseAdditionalThumbnail(item);
                result.Add(new PhotoPerson(
                    DsmFileRepository.ReadLong(item, "id"),
                    space,
                    DsmFileRepository.ReadString(item, "name") ?? string.Empty,
                    (int)DsmFileRepository.ReadLong(item, "item_count"),
                    DsmFileRepository.ReadBool(item, "show"),
                    ThumbnailUnitId: unitId,
                    ThumbnailCacheKey: cacheKey));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PhotoConcept>> ListConceptsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require($"{Ns(space)}.Browse.Concept", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = """["thumbnail"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoConcept>();
        if (data.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var (unitId, cacheKey, _) = ParseAdditionalThumbnail(item);
                result.Add(new PhotoConcept(
                    DsmFileRepository.ReadLong(item, "id"),
                    space,
                    DsmFileRepository.ReadString(item, "name") ?? string.Empty,
                    (int)DsmFileRepository.ReadLong(item, "item_count"),
                    ThumbnailUnitId: unitId,
                    ThumbnailCacheKey: cacheKey));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PhotoPlace>> ListPlacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var apiName = $"{Ns(space)}.Browse.Geocoding";
        if (!capabilities.TryFind(apiName, out var cap))
        {
            return [];
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = """["thumbnail"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoPlace>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmFileRepository.ReadLong(item, "id");
                if (id <= 0)
                {
                    continue;
                }

                var (unitId, cacheKey, _) = ParseAdditionalThumbnail(item);
                var country = NullIfEmpty(DsmFileRepository.ReadString(item, "country"));
                var firstLevel = NullIfEmpty(DsmFileRepository.ReadString(item, "first_level"));
                var secondLevel = NullIfEmpty(DsmFileRepository.ReadString(item, "second_level"));
                var name = NullIfEmpty(DsmFileRepository.ReadString(item, "name"))
                    ?? secondLevel
                    ?? firstLevel
                    ?? country
                    ?? string.Empty;

                result.Add(new PhotoPlace(
                    Id: id,
                    Space: space,
                    Name: name,
                    Country: country,
                    FirstLevel: firstLevel,
                    SecondLevel: secondLevel,
                    ItemCount: (int)DsmFileRepository.ReadLong(item, "item_count"),
                    ThumbnailUnitId: unitId,
                    ThumbnailCacheKey: cacheKey));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PhotoFace>> ListItemFacesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default)
    {
        if (itemId <= 0)
        {
            return [];
        }

        var apiName = albumId is > 0 ? "SYNO.Foto.Browse.Item" : $"{Ns(space)}.Browse.Item";
        if (!capabilities.TryFind(apiName, out var cap) || !cap.SupportsVersion(6))
        {
            return [];
        }

        var parameters = new Dictionary<string, string>
        {
            ["id_item"] = itemId.ToString(CultureInfo.InvariantCulture),
            ["additional"] = """["thumbnail"]""",
        };
        if (albumId is > 0)
        {
            parameters["album_id"] = albumId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list_face", 6, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoFace>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var faceId = DsmFileRepository.ReadLong(item, "face_id");
                if (faceId <= 0)
                {
                    faceId = DsmFileRepository.ReadLong(item, "id");
                }

                var personId = DsmFileRepository.ReadLong(item, "person_id");
                if (faceId <= 0 && personId <= 0)
                {
                    continue;
                }

                var (unitId, cacheKey, _) = ParseAdditionalThumbnail(item);
                result.Add(new PhotoFace(
                    FaceId: faceId,
                    PersonId: personId,
                    Name: DsmFileRepository.ReadString(item, "name") ?? string.Empty,
                    ThumbnailCacheKey: cacheKey,
                    ThumbnailUnitId: unitId));
            }
        }

        return result;
    }

    public async Task<PhotoItem?> GetItemDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default)
    {
        if (itemId <= 0)
        {
            return null;
        }

        var apiName = albumId is > 0 ? "SYNO.Foto.Browse.Item" : $"{Ns(space)}.Browse.Item";
        var cap = capabilities.Require(apiName, 1, 7);
        var version = cap.SupportsVersion(5) ? 5 : cap.SelectedVersion!.Value;
        var parameters = new Dictionary<string, string>
        {
            ["id"] = JsonSerializer.Serialize(new[] { itemId }),
            ["additional"] = ItemDetailAdditional,
        };
        if (albumId is > 0)
        {
            parameters["album_id"] = albumId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", version, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        var parsed = ParsePhotoItems(data, space, deriveSpaceFromOwner: albumId is > 0);
        return parsed.FirstOrDefault();
    }

    public async Task<IReadOnlyList<string>> ListEnabledCategoriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Foto.Browse.Category", out var cap))
        {
            return ["recently_added", "person", "geocoding", "general_tag", "video", "concept"];
        }

        var version = cap.SupportsVersion(3) ? 3 : cap.SelectVersion(1, 3).SelectedVersion!.Value;
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", version, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<string>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmFileRepository.ReadString(item, "id");
                if (!string.IsNullOrWhiteSpace(id))
                {
                    result.Add(id);
                }
            }
        }

        return result;
    }

    public async Task<PhotoSearchFilterOptions> GetSearchFilterOptionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, CancellationToken ct = default)
    {
        var apiName = $"{Ns(space)}.Search.Filter";
        if (!capabilities.TryFind(apiName, out var cap) || !cap.SupportsVersion(3))
        {
            return PhotoSearchFilterOptions.Empty;
        }

        using var client = clientFactory(profile);
        var parameters = new Dictionary<string, string>
        {
            ["additional"] = """["thumbnail"]""",
            ["setting"] = SearchFilterSetting,
        };
        JsonElement data;
        try
        {
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "list", 3, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (IsRetryableParameterRejection(ex))
        {
            parameters.Remove("setting");
            data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "list", 3, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }

        if (data.ValueKind != JsonValueKind.Object)
        {
            return PhotoSearchFilterOptions.Empty;
        }

        var itemTypes = new List<int>();
        if (data.TryGetProperty("item_type", out var typeArr) && typeArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in typeArr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var val))
                {
                    itemTypes.Add(val);
                }
                else if (el.ValueKind == JsonValueKind.Object)
                {
                    var id = (int)DsmFileRepository.ReadLong(el, "id");
                    if (id >= 0) itemTypes.Add(id);
                }
            }
        }

        return new PhotoSearchFilterOptions(
            Cameras: ParseFilterOptionArray(data, "camera"),
            Lenses: ParseFilterOptionArray(data, "lens"),
            Apertures: ParseFilterOptionArray(data, "aperture"),
            Isos: ParseFilterOptionArray(data, "iso"),
            Locations: ParseFilterOptionArray(data, "geocoding"),
            Tags: ParseFilterOptionArray(data, "general_tag"),
            ItemTypes: itemTypes);
    }

    public async Task<PhotoLiveVideoUnit?> GetLivePhotoVideoUnitAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, long? albumId = null, CancellationToken ct = default)
    {
        if (itemId <= 0)
        {
            return null;
        }

        var apiName = albumId is > 0 ? "SYNO.Foto.Browse.Unit" : $"{Ns(space)}.Browse.Unit";
        if (!capabilities.TryFind(apiName, out var cap))
        {
            return null;
        }

        // 按 docs/api/reference/photos.md：Browse.Unit.get 必须传 id_item 数组，传 id 会返回 120。
        var parameters = new Dictionary<string, string>
        {
            ["id_item"] = JsonSerializer.Serialize(new[] { itemId }),
            ["additional"] = """["orientation","resolution","thumbnail","video_meta","video_convert"]""",
        };
        if (albumId is > 0)
        {
            parameters["album_id"] = albumId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("list", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        PhotoLiveVideoUnit? matched = null;
        foreach (var entry in list.EnumerateArray())
        {
            var entryItemId = DsmFileRepository.ReadLong(entry, "id_item");
            if (entryItemId > 0 && entryItemId != itemId)
            {
                continue;
            }

            if (!entry.TryGetProperty("unit", out var units) || units.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var unit in units.EnumerateArray())
            {
                var liveType = DsmFileRepository.ReadString(unit, "live_type");
                var unitType = DsmFileRepository.ReadString(unit, "type");
                var unitFilename = DsmFileRepository.ReadString(unit, "filename") ?? string.Empty;
                var isExplicitVideoUnit = string.Equals(liveType, "video", StringComparison.OrdinalIgnoreCase);
                var isFallbackVideoUnit =
                    !string.Equals(liveType, "photo", StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(unitType, "video", StringComparison.OrdinalIgnoreCase) ||
                     unitFilename.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) ||
                     unitFilename.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
                if (!isExplicitVideoUnit && !isFallbackVideoUnit)
                {
                    continue;
                }

                var unitId = DsmFileRepository.ReadLong(unit, "id");
                if (unitId <= 0)
                {
                    unitId = DsmFileRepository.ReadLong(unit, "unit_id");
                }

                if (unitId <= 0)
                {
                    continue;
                }

                // 仅接受唯一确定的 live_type == "video" 单元，避免歧义误播。
                if (matched is not null)
                {
                    return null;
                }

                string? codec = null;
                double? duration = null;
                IReadOnlyList<string>? qualities = null;
                if (unit.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
                {
                    if (add.TryGetProperty("video_meta", out var vmeta) && vmeta.ValueKind == JsonValueKind.Object)
                    {
                        codec = NullIfEmpty(DsmFileRepository.ReadString(vmeta, "video_codec"));
                        var rawDur = DsmFileRepository.ReadDouble(vmeta, "duration");
                        duration = rawDur > 0 ? rawDur / 1000.0 : null;
                    }

                    qualities = ParseVideoConvertQualities(add);
                }

                matched = new PhotoLiveVideoUnit(itemId, unitId, "video", codec, duration, qualities);
            }
        }

        return matched;
    }

    public async Task<IReadOnlyList<PhotoItem>> SearchItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string keyword, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require($"{Ns(space)}.Search.Search", 1, 6);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list_item", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["keyword"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, keyword),
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = ItemAdditional,
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParsePhotoItems(data, space);
    }

    public async Task<Stream> OpenDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, CancellationToken ct = default)
    {
        var cap = capabilities.Require($"{Ns(space)}.Download", 2, 2);
        var client = clientFactory(profile);
        try
        {
            return await client.SendStreamOwnedAsync(
                profile, cap.Path, cap.Name, "download", 2, cap.RequestFormat,
                new Dictionary<string, string> { ["item_id"] = JsonSerializer.Serialize(itemIds) },
                session, HttpMethod.Get, cancellationToken: ct, extraOwner: client).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public Task<Stream> OpenVideoStreamOrDownloadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItem item, long? unitIdOverride = null, long? albumId = null,
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var targetUnitId = unitIdOverride is > 0 ? unitIdOverride.Value : item.EffectiveThumbnailUnitId;
        return OpenMediaStreamCoreAsync(
            profile,
            capabilities,
            session,
            item.Space,
            itemId: item.Id,
            unitId: targetUnitId,
            useUnitDownloadParam: unitIdOverride is > 0,
            convertQualities: item.VideoConvertQualities,
            albumId: albumId,
            rangeStart: rangeStart,
            rangeEnd: rangeEnd,
            ct: ct);
    }

    public Task<Stream> OpenLiveVideoUnitDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, PhotoLiveVideoUnit liveUnit, long? albumId = null,
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(liveUnit);
        return OpenMediaStreamCoreAsync(
            profile,
            capabilities,
            session,
            space,
            itemId: liveUnit.ItemId,
            unitId: liveUnit.UnitId,
            useUnitDownloadParam: true,
            convertQualities: liveUnit.VideoConvertQualities,
            albumId: albumId,
            rangeStart: rangeStart,
            rangeEnd: rangeEnd,
            ct: ct);
    }

    private async Task<Stream> OpenMediaStreamCoreAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        PhotoSpace space,
        long itemId,
        long unitId,
        bool useUnitDownloadParam,
        IReadOnlyList<string>? convertQualities,
        long? albumId,
        long? rangeStart,
        long? rangeEnd,
        CancellationToken ct)
    {
        var ns = albumId is > 0 ? "SYNO.Foto" : Ns(space);
        var quality = SelectBestStreamQuality(convertQualities);
        RangeHeaderValue? range = rangeStart is not null
            ? new RangeHeaderValue(rangeStart, rangeEnd)
            : null;

        // 对齐 macOS：quality 为空或 raw 时直接走 Download v2 读取原画流；
        // 仅当存在已转码档位时走 Streaming v2，且普通视频使用 type=item + id=itemId，实况视频单元使用 type=unit + id=unitId。
        if (!string.IsNullOrEmpty(quality) &&
            !string.Equals(quality, "raw", StringComparison.OrdinalIgnoreCase) &&
            capabilities.TryFind($"{ns}.Streaming", out var streamCap) &&
            streamCap.SupportsVersion(2))
        {
            var streamTargetId = useUnitDownloadParam ? unitId : itemId;
            var streamTargetType = useUnitDownloadParam ? "unit" : "item";
            var streamParams = new Dictionary<string, string>
            {
                ["id"] = streamTargetId.ToString(CultureInfo.InvariantCulture),
                ["type"] = DsmFileRepository.FormatStringParam(streamCap.RequestFormat, streamTargetType),
                ["quality"] = DsmFileRepository.FormatStringParam(streamCap.RequestFormat, quality),
                ["use_mov"] = "true",
            };
            if (albumId is > 0)
            {
                streamParams["album_id"] = albumId.Value.ToString(CultureInfo.InvariantCulture);
            }

            var streamClient = clientFactory(profile);
            try
            {
                return await streamClient.SendStreamOwnedAsync(
                    profile, streamCap.Path, streamCap.Name, "streaming", 2, streamCap.RequestFormat,
                    streamParams, session, HttpMethod.Get, range: range, cancellationToken: ct, extraOwner: streamClient).ConfigureAwait(false);
            }
            catch
            {
                streamClient.Dispose();
                throw;
            }
        }

        var dlCap = capabilities.Require($"{ns}.Download", 2, 2);
        var dlParams = new Dictionary<string, string>();
        if (useUnitDownloadParam)
        {
            dlParams["unit_id"] = JsonSerializer.Serialize(new[] { unitId });
        }
        else
        {
            dlParams["item_id"] = JsonSerializer.Serialize(new[] { itemId });
        }

        if (albumId is > 0)
        {
            dlParams["album_id"] = albumId.Value.ToString(CultureInfo.InvariantCulture);
        }

        var dlClient = clientFactory(profile);
        try
        {
            return await dlClient.SendStreamOwnedAsync(
                profile, dlCap.Path, dlCap.Name, "download", 2, dlCap.RequestFormat,
                dlParams, session, HttpMethod.Get, range: range, cancellationToken: ct, extraOwner: dlClient).ConfigureAwait(false);
        }
        catch
        {
            dlClient.Dispose();
            throw;
        }
    }

    public Task<byte[]?> GetThumbnailAsync(
        NasProfile profile, AuthSession session,
        PhotoSpace space, long unitId, string? cacheKey, string size = "m", CancellationToken ct = default) =>
        GetEntityThumbnailBytesAsync(
            profile,
            session,
            space,
            PhotoEntityThumbnailKind.Unit,
            unitId,
            cacheKey,
            size: size,
            ct: ct);

    public async Task<byte[]?> GetEntityThumbnailBytesAsync(
        NasProfile profile, AuthSession session,
        PhotoSpace space, PhotoEntityThumbnailKind kind, long entityId, string? cacheKey,
        string? size = "m", long? albumId = null, long? folderCoverSeq = null, CancellationToken ct = default)
    {
        if (entityId <= 0)
        {
            return null;
        }

        var spaceSegment = (albumId is > 0 || kind == PhotoEntityThumbnailKind.Album)
            ? "p"
            : (space == PhotoSpace.Shared ? "t" : "p");
        var typeParam = kind switch
        {
            PhotoEntityThumbnailKind.Person => "person",
            PhotoEntityThumbnailKind.Face => "face",
            PhotoEntityThumbnailKind.Folder => "folder",
            // 对齐 macOS 与 Synology Photos v2 规范：相册封面使用 type=unit + album_id，不传非法 type=album。
            PhotoEntityThumbnailKind.Album => "unit",
            _ => "unit",
        };
        var encodedCacheKey = Uri.EscapeDataString(string.IsNullOrEmpty(cacheKey)
            ? entityId.ToString(CultureInfo.InvariantCulture)
            : JsonSerializer.Serialize(cacheKey));

        var sb = new StringBuilder();
        sb.Append("/synofoto/api/v2/")
            .Append(spaceSegment)
            .Append("/Thumbnail/get?id=")
            .Append(entityId.ToString(CultureInfo.InvariantCulture))
            .Append("&cache_key=")
            .Append(encodedCacheKey)
            .Append("&type=")
            .Append(typeParam);

        // 仅 unit / album 携带 size；person / face / folder 按 Synology Photos 规范严禁附加 size。
        if (kind is PhotoEntityThumbnailKind.Unit or PhotoEntityThumbnailKind.Album &&
            !string.IsNullOrWhiteSpace(size))
        {
            sb.Append("&size=").Append(Uri.EscapeDataString(size));
        }

        if (kind == PhotoEntityThumbnailKind.Folder && folderCoverSeq.HasValue)
        {
            sb.Append("&folder_cover_seq=").Append(folderCoverSeq.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (albumId is > 0)
        {
            sb.Append("&album_id=").Append(albumId.Value.ToString(CultureInfo.InvariantCulture));
        }

        using var client = clientFactory(profile);
        var bytes = await client.GetRawBytesAsync(profile, sb.ToString(), session, maxBytes: 4 * 1024 * 1024, cancellationToken: ct)
            .ConfigureAwait(false);
        return bytes is { Length: > 0 } && !LooksLikeTextErrorPayload(bytes) ? bytes : null;
    }

    /// <summary>
    /// 按条目缩略图就绪标记与偏好顺序依次尝试 m / sm / xl 缩略图，
    /// 遇到 HTTP 失败、错误正文或调用方判定为不可用（如纯黑帧）时自动顺延至下一个尺寸。
    /// </summary>
    public async Task<byte[]?> GetBestItemThumbnailBytesAsync(
        NasProfile profile,
        AuthSession session,
        PhotoItem item,
        string preferredSize = "m",
        long? albumId = null,
        Func<byte[], bool>? isUnusableImage = null,
        bool allowUnusableFallback = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var candidateSizes = item.GetPreferredThumbnailSizes(preferredSize);
        byte[]? unusableFallback = null;

        foreach (var size in candidateSizes)
        {
            ct.ThrowIfCancellationRequested();
            byte[]? bytes;
            try
            {
                bytes = await GetEntityThumbnailBytesAsync(
                    profile,
                    session,
                    item.Space,
                    PhotoEntityThumbnailKind.Unit,
                    item.EffectiveThumbnailUnitId,
                    item.ThumbnailCacheKey,
                    size: size,
                    albumId: albumId,
                    ct: ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                continue;
            }

            if (bytes is not { Length: > 0 })
            {
                continue;
            }

            if (isUnusableImage is not null && isUnusableImage(bytes))
            {
                unusableFallback ??= bytes;
                continue;
            }

            return bytes;
        }

        return allowUnusableFallback ? unusableFallback : null;
    }

    /// <summary>
    /// 判断 DSM 错误是否为可降级重试的参数/字段拒绝（如 101 缺参/非法参数、120 参数条件校验失败），
    /// 绝不吞没 801 共享空间未启用、105 权限拒绝、106/119 会话失效等业务或鉴权错误。
    /// </summary>
    private static bool IsRetryableParameterRejection(AppErrorException ex) =>
        ex.DsmCode is 101 or 120;

    /// <summary>
    /// 过滤服务端偶发以 HTTP 200 返回的 HTML/JSON 错误正文，防止损坏缩略图进入图像解码器。
    /// </summary>
    private static bool LooksLikeTextErrorPayload(byte[] bytes)
    {
        var i = 0;
        while (i < bytes.Length && i < 16 && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            i++;
        }

        return i < bytes.Length && bytes[i] is (byte)'<' or (byte)'{' or (byte)'[';
    }

    internal static IReadOnlyList<PhotoItem> ParsePhotoItems(JsonElement data, PhotoSpace space) =>
        ParsePhotoItems(data, space, deriveSpaceFromOwner: false);

    internal static IReadOnlyList<PhotoItem> ParsePhotoItems(JsonElement data, PhotoSpace fallbackSpace, bool deriveSpaceFromOwner)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("list", out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<PhotoItem>();
        foreach (var el in arr.EnumerateArray())
        {
            var id = DsmFileRepository.ReadLong(el, "id");
            var filename = DsmFileRepository.ReadString(el, "filename");
            if (id <= 0 || string.IsNullOrEmpty(filename))
            {
                continue;
            }

            var ownerUserId = (int)DsmFileRepository.ReadLong(el, "owner_user_id");
            var effectiveSpace = deriveSpaceFromOwner && el.TryGetProperty("owner_user_id", out _)
                ? (ownerUserId == 0 ? PhotoSpace.Shared : PhotoSpace.Personal)
                : fallbackSpace;

            string? description = null;
            var orientation = 1;
            var orientationOriginal = 1;
            var width = 0;
            var height = 0;
            long thumbnailUnitId = 0;
            string? cacheKey = null;
            var thumbSmReady = false;
            var thumbMReady = false;
            var thumbXlReady = false;
            double? duration = null;
            string? videoCodec = null;
            double? videoFrameRate = null;
            long? videoBitrate = null;
            IReadOnlyList<string>? videoConvertQualities = null;
            int? providerUserId = null;
            string? camera = null;
            string? lens = null;
            string? aperture = null;
            string? exposureTime = null;
            string? iso = null;
            string? focalLength = null;
            var rating = (int)DsmFileRepository.ReadLong(el, "rating");
            List<PhotoTag>? tags = null;
            double? latitude = null;
            double? longitude = null;
            string? country = null;
            string? city = null;
            string? fullAddress = null;
            string? folderPath = null;

            if (el.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
            {
                description = DsmFileRepository.ReadString(add, "description");
                var parsedOri = (int)DsmFileRepository.ReadLong(add, "orientation");
                if (parsedOri is >= 1 and <= 8) orientation = parsedOri;

                var parsedOriOrig = (int)DsmFileRepository.ReadLong(add, "orientation_original");
                orientationOriginal = parsedOriOrig is >= 1 and <= 8 ? parsedOriOrig : orientation;

                if (add.TryGetProperty("rating", out _))
                {
                    rating = (int)DsmFileRepository.ReadLong(add, "rating");
                }

                if (add.TryGetProperty("provider_user_id", out var provEl) && provEl.ValueKind != JsonValueKind.Null)
                {
                    providerUserId = (int)DsmFileRepository.ReadLong(add, "provider_user_id");
                }

                if (add.TryGetProperty("resolution", out var res) && res.ValueKind == JsonValueKind.Object)
                {
                    width = (int)DsmFileRepository.ReadLong(res, "width");
                    height = (int)DsmFileRepository.ReadLong(res, "height");
                }

                if (add.TryGetProperty("thumbnail", out var thumbEl))
                {
                    JsonElement thumb = default;
                    if (thumbEl.ValueKind == JsonValueKind.Object)
                    {
                        thumb = thumbEl;
                    }
                    else if (thumbEl.ValueKind == JsonValueKind.Array && thumbEl.GetArrayLength() > 0 && thumbEl[0].ValueKind == JsonValueKind.Object)
                    {
                        thumb = thumbEl[0];
                    }

                    if (thumb.ValueKind == JsonValueKind.Object)
                    {
                        thumbnailUnitId = DsmFileRepository.ReadLong(thumb, "unit_id");
                        cacheKey = DsmFileRepository.ReadString(thumb, "cache_key");
                        thumbSmReady = ReadThumbnailSizeReady(thumb, "sm", "sm_ready");
                        thumbMReady = ReadThumbnailSizeReady(thumb, "m", "m_ready");
                        thumbXlReady = ReadThumbnailSizeReady(thumb, "xl", "xl_ready");
                    }
                }

                if (add.TryGetProperty("video_meta", out var vmeta) && vmeta.ValueKind == JsonValueKind.Object)
                {
                    var rawDuration = DsmFileRepository.ReadDouble(vmeta, "duration");
                    // Synology Photos API 返回的 video_meta.duration 单位为毫秒，换算为秒。
                    duration = rawDuration > 0 ? rawDuration / 1000.0 : null;
                    videoCodec = NullIfEmpty(DsmFileRepository.ReadString(vmeta, "video_codec"));

                    var fpsNum = DsmFileRepository.ReadDouble(vmeta, "frame_rate_num");
                    var fpsDen = DsmFileRepository.ReadDouble(vmeta, "frame_rate_den");
                    if (fpsNum > 0 && fpsDen > 0)
                    {
                        videoFrameRate = Math.Round(fpsNum / fpsDen, 2);
                    }
                    else
                    {
                        var directFps = DsmFileRepository.ReadDouble(vmeta, "fps");
                        if (directFps <= 0)
                        {
                            directFps = DsmFileRepository.ReadDouble(vmeta, "frame_rate");
                        }

                        if (directFps > 0)
                        {
                            videoFrameRate = Math.Round(directFps, 2);
                        }
                    }

                    var rawBitrate = DsmFileRepository.ReadLong(vmeta, "bitrate");
                    if (rawBitrate > 0)
                    {
                        videoBitrate = rawBitrate;
                    }
                }

                videoConvertQualities = ParseVideoConvertQualities(add);

                // additional.exif 全部字段实测均为字符串（含 iso）。
                if (add.TryGetProperty("exif", out var exif) && exif.ValueKind == JsonValueKind.Object)
                {
                    camera = NullIfEmpty(DsmFileRepository.ReadString(exif, "camera"));
                    lens = NullIfEmpty(DsmFileRepository.ReadString(exif, "lens"));
                    aperture = NullIfEmpty(DsmFileRepository.ReadString(exif, "aperture"));
                    exposureTime = NullIfEmpty(DsmFileRepository.ReadString(exif, "exposure_time"));
                    iso = NullIfEmpty(DsmFileRepository.ReadString(exif, "iso"));
                    focalLength = NullIfEmpty(DsmFileRepository.ReadString(exif, "focal_length"));
                }

                if (add.TryGetProperty("tag", out var tagArr) && tagArr.ValueKind == JsonValueKind.Array)
                {
                    tags = [];
                    foreach (var t in tagArr.EnumerateArray())
                    {
                        var tid = DsmFileRepository.ReadLong(t, "id");
                        var tname = DsmFileRepository.ReadString(t, "name");
                        if (tid > 0 && !string.IsNullOrEmpty(tname))
                        {
                            tags.Add(new PhotoTag(tid, effectiveSpace, tname));
                        }
                    }
                }

                // 无 GPS 时服务端不返回 gps 键，存在时解析经纬度。
                if (add.TryGetProperty("gps", out var gps) && gps.ValueKind == JsonValueKind.Object)
                {
                    if (gps.TryGetProperty("latitude", out _) && gps.TryGetProperty("longitude", out _))
                    {
                        latitude = DsmFileRepository.ReadDouble(gps, "latitude");
                        longitude = DsmFileRepository.ReadDouble(gps, "longitude");
                    }
                }

                if (add.TryGetProperty("address", out var addr) && addr.ValueKind == JsonValueKind.Object)
                {
                    country = NullIfEmpty(DsmFileRepository.ReadString(addr, "country"));
                    city = NullIfEmpty(DsmFileRepository.ReadString(addr, "city"));

                    var parts = new List<string>(AddressComponents.Length);
                    foreach (var key in AddressComponents)
                    {
                        var part = NullIfEmpty(DsmFileRepository.ReadString(addr, key));
                        if (part is not null && !parts.Contains(part, StringComparer.OrdinalIgnoreCase))
                        {
                            parts.Add(part);
                        }
                    }

                    if (parts.Count > 0)
                    {
                        fullAddress = string.Join(", ", parts);
                    }
                }

                if (add.TryGetProperty("folder", out var folderEl))
                {
                    if (folderEl.ValueKind == JsonValueKind.String)
                    {
                        folderPath = NullIfEmpty(folderEl.GetString());
                    }
                    else if (folderEl.ValueKind == JsonValueKind.Object)
                    {
                        folderPath = NullIfEmpty(DsmFileRepository.ReadString(folderEl, "path"))
                            ?? NullIfEmpty(DsmFileRepository.ReadString(folderEl, "name"));
                    }
                }
            }

            result.Add(new PhotoItem(
                Id: id,
                Space: effectiveSpace,
                Filename: filename,
                FileSize: DsmFileRepository.ReadLong(el, "filesize"),
                TimeUnixSeconds: DsmFileRepository.ReadLong(el, "time"),
                IndexedTimeUnixMilliseconds: DsmFileRepository.ReadLong(el, "indexed_time"),
                OwnerUserId: ownerUserId,
                FolderId: DsmFileRepository.ReadLong(el, "folder_id"),
                MediaType: DsmFileRepository.ReadString(el, "type") ?? "photo",
                Description: description,
                Orientation: orientation,
                Width: width,
                Height: height,
                ThumbnailCacheKey: cacheKey,
                VideoDurationSeconds: duration,
                Camera: camera,
                Lens: lens,
                Aperture: aperture,
                ExposureTime: exposureTime,
                Iso: iso,
                FocalLength: focalLength,
                Rating: Math.Clamp(rating, 0, 5),
                Tags: tags,
                Latitude: latitude,
                Longitude: longitude,
                Country: country,
                City: city,
                ThumbnailUnitId: thumbnailUnitId > 0 ? thumbnailUnitId : id,
                ThumbnailSmReady: thumbSmReady,
                ThumbnailMReady: thumbMReady,
                ThumbnailXlReady: thumbXlReady,
                OrientationOriginal: orientationOriginal,
                VideoCodec: videoCodec,
                VideoFrameRate: videoFrameRate,
                VideoBitrate: videoBitrate,
                VideoConvertQualities: videoConvertQualities,
                ProviderUserId: providerUserId,
                FullAddress: fullAddress,
                FolderPath: folderPath));
        }

        return result;
    }

    private static bool HasFilterDimensions(PhotoItemQuery query)
    {
        var isPhotoOrVideo = string.Equals(query.Type, "photo", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(query.Type, "video", StringComparison.OrdinalIgnoreCase);
        return isPhotoOrVideo ||
               query.Rating is not null ||
               query.LocationId is not null ||
               query.TagId is not null ||
               query.CameraId is not null ||
               query.LensId is not null ||
               query.ApertureId is not null ||
               query.IsoId is not null ||
               query.StartTimeUnixSeconds is not null ||
               query.EndTimeUnixSeconds is not null;
    }

    private static void AppendFilterParameters(
        Dictionary<string, string> parameters,
        PhotoItemQuery query,
        DsmRequestFormat requestFormat)
    {
        if (string.Equals(query.Type, "photo", StringComparison.OrdinalIgnoreCase))
        {
            parameters["item_type"] = "[0]";
        }
        else if (string.Equals(query.Type, "video", StringComparison.OrdinalIgnoreCase))
        {
            parameters["item_type"] = "[1]";
        }

        if (query.Rating is { } rating)
        {
            parameters["rating"] = JsonSerializer.Serialize(new[] { Math.Clamp(rating, 0, 5) });
        }

        if (query.PersonId is { } pid)
        {
            parameters["person"] = JsonSerializer.Serialize(new[] { pid });
            parameters["person_policy"] = DsmFileRepository.FormatStringParam(requestFormat, "or");
        }

        if (query.LocationId is { } lid)
        {
            parameters["geocoding"] = JsonSerializer.Serialize(new[] { lid });
        }

        if (query.TagId is { } tid)
        {
            parameters["general_tag"] = JsonSerializer.Serialize(new[] { tid });
            parameters["general_tag_policy"] = DsmFileRepository.FormatStringParam(requestFormat, "or");
        }

        if (query.CameraId is { } cid)
        {
            parameters["camera"] = JsonSerializer.Serialize(new[] { cid });
        }

        if (query.LensId is { } lensId)
        {
            parameters["lens"] = JsonSerializer.Serialize(new[] { lensId });
        }

        if (query.ApertureId is { } apertureId)
        {
            parameters["aperture"] = JsonSerializer.Serialize(new[] { apertureId });
        }

        if (query.IsoId is { } isoId)
        {
            parameters["iso"] = JsonSerializer.Serialize(new[] { isoId });
        }

        if (query.StartTimeUnixSeconds is not null || query.EndTimeUnixSeconds is not null)
        {
            var rangeObj = new JsonObject();
            if (query.StartTimeUnixSeconds is { } start)
            {
                rangeObj["start_time"] = start;
            }

            if (query.EndTimeUnixSeconds is { } end)
            {
                rangeObj["end_time"] = end;
            }

            parameters["time"] = new JsonArray(rangeObj).ToJsonString();
        }
    }

    private static IReadOnlyList<string>? ParseVideoConvertQualities(JsonElement additional)
    {
        if (!additional.TryGetProperty("video_convert", out var vcArr) || vcArr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var qualities = new List<string>();
        foreach (var entry in vcArr.EnumerateArray())
        {
            var quality = NullIfEmpty(DsmFileRepository.ReadString(entry, "quality"));
            if (quality is not null && !qualities.Contains(quality, StringComparer.OrdinalIgnoreCase))
            {
                qualities.Add(quality);
            }
        }

        return qualities.Count > 0 ? qualities : null;
    }

    private static string? SelectBestStreamQuality(IReadOnlyList<string>? qualities)
    {
        if (qualities is null || qualities.Count == 0)
        {
            return null;
        }

        foreach (var preferred in PreferredStreamQualities)
        {
            foreach (var available in qualities)
            {
                if (string.Equals(available, preferred, StringComparison.OrdinalIgnoreCase))
                {
                    return available;
                }
            }
        }

        return null;
    }

    private static IReadOnlyList<PhotoFilterOption> ParseFilterOptionArray(JsonElement data, string propertyName)
    {
        if (!data.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<PhotoFilterOption>();
        foreach (var el in arr.EnumerateArray())
        {
            var id = (int)DsmFileRepository.ReadLong(el, "id");
            var name = NullIfEmpty(DsmFileRepository.ReadString(el, "name"));
            if (id > 0 && name is not null)
            {
                list.Add(new PhotoFilterOption(id, name));
            }
        }

        return list;
    }

    private static (long? UnitId, string? CacheKey, long? FolderCoverSeq) ParseAdditionalThumbnail(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("additional", out var add) ||
            add.ValueKind != JsonValueKind.Object ||
            !add.TryGetProperty("thumbnail", out var thumb))
        {
            return (null, null, null);
        }

        JsonElement target;
        if (thumb.ValueKind == JsonValueKind.Object)
        {
            target = thumb;
        }
        else if (thumb.ValueKind == JsonValueKind.Array && thumb.GetArrayLength() > 0)
        {
            target = thumb[0];
            if (target.ValueKind != JsonValueKind.Object)
            {
                return (null, null, null);
            }
        }
        else
        {
            return (null, null, null);
        }

        var rawUnitId = DsmFileRepository.ReadLong(target, "unit_id");
        var cacheKey = NullIfEmpty(DsmFileRepository.ReadString(target, "cache_key"));
        long? folderSeq = target.TryGetProperty("folder_cover_seq", out _)
            ? DsmFileRepository.ReadLong(target, "folder_cover_seq")
            : null;
        return (rawUnitId > 0 ? rawUnitId : null, cacheKey, folderSeq);
    }

    private static PhotoFolder ParseFolder(JsonElement item, PhotoSpace space)
    {
        var (unitId, cacheKey, folderSeq) = ParseAdditionalThumbnail(item);
        var rawName = DsmFileRepository.ReadString(item, "name") ?? string.Empty;
        var displayName = rawName.Contains('/', StringComparison.Ordinal)
            ? rawName.TrimEnd('/').Split('/').LastOrDefault(static s => !string.IsNullOrEmpty(s)) ?? rawName
            : rawName;
        var path = rawName.StartsWith('/') ? rawName : NullIfEmpty(DsmFileRepository.ReadString(item, "path"));

        return new PhotoFolder(
            Id: DsmFileRepository.ReadLong(item, "id"),
            Space: space,
            Name: displayName,
            ParentId: DsmFileRepository.ReadLong(item, "parent"),
            OwnerUserId: (int)DsmFileRepository.ReadLong(item, "owner_user_id"),
            IsShared: DsmFileRepository.ReadBool(item, "shared"),
            CoverUnitId: unitId,
            CoverCacheKey: cacheKey,
            CoverFolderSeq: folderSeq,
            Path: path);
    }

    private static PhotoAlbum ParseAlbum(JsonElement item)
    {
        var (unitId, cacheKey, _) = ParseAdditionalThumbnail(item);
        return new PhotoAlbum(
            Id: DsmFileRepository.ReadLong(item, "id"),
            Name: DsmFileRepository.ReadString(item, "name") ?? string.Empty,
            ItemCount: (int)DsmFileRepository.ReadLong(item, "item_count"),
            IsShared: DsmFileRepository.ReadBool(item, "shared"),
            Passphrase: DsmFileRepository.ReadString(item, "passphrase"),
            OwnerUserId: (int)DsmFileRepository.ReadLong(item, "owner_user_id"),
            AlbumType: DsmFileRepository.ReadString(item, "type") ?? "normal",
            IsFrozen: DsmFileRepository.ReadBool(item, "freeze_album"),
            CoverUnitId: unitId,
            CoverCacheKey: cacheKey);
    }

    /// <summary>
    /// 读取服务端缩略图就绪状态（兼容 sm/m/xl 字符串 ready/done 与 sm_ready/m_ready/xl_ready 布尔形态）。
    /// </summary>
    private static bool ReadThumbnailSizeReady(JsonElement thumb, string key, string legacyReadyKey)
    {
        if (thumb.TryGetProperty(key, out var val))
        {
            if (val.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (val.ValueKind == JsonValueKind.String)
            {
                var status = val.GetString();
                if (string.Equals(status, "ready", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(status, "done", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (thumb.TryGetProperty(legacyReadyKey, out var legacyVal))
        {
            if (legacyVal.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (legacyVal.ValueKind == JsonValueKind.String)
            {
                var status = legacyVal.GetString();
                return string.Equals(status, "ready", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(status, "true", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(status, "done", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// 持有并托管内层响应流、HttpResponseMessage 与 DsmApiClient 的下载流包装器，
    /// 调用方 Dispose / DisposeAsync 时按顺序释放全部非托管与连接资源，彻底杜绝泄漏。
    /// </summary>
    internal sealed class OwnedPhotoDownloadStream(Stream inner, HttpResponseMessage response, DsmApiClient client) : Stream
    {
        private bool _disposed;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                inner.Dispose();
                response.Dispose();
                client.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                await inner.DisposeAsync().ConfigureAwait(false);
                response.Dispose();
                client.Dispose();
            }

            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
