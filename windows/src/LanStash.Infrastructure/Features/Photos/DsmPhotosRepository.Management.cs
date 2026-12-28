using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;
using LanStash.Infrastructure.Features.Files;

namespace LanStash.Infrastructure.Features.Photos;

/// <summary>
/// Synology Photos 管理、相册、目录、人物、标签、分享、分步上传与后台维护接口。
/// </summary>
public sealed partial class DsmPhotosRepository
{
    public async Task<PhotoAlbum?> CreateNormalAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, IReadOnlyList<long>? initialItemIds = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Foto.Browse.NormalAlbum", 1, 4);
        var parameters = new Dictionary<string, string>
        {
            ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, name),
            ["item"] = JsonSerializer.Serialize(initialItemIds ?? []),
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        if (data.TryGetProperty("album", out var albumEl) && albumEl.ValueKind == JsonValueKind.Object)
        {
            return new PhotoAlbum(
                DsmFileRepository.ReadLong(albumEl, "id"),
                DsmFileRepository.ReadString(albumEl, "name") ?? name,
                (int)DsmFileRepository.ReadLong(albumEl, "item_count"),
                DsmFileRepository.ReadBool(albumEl, "shared"),
                DsmFileRepository.ReadString(albumEl, "passphrase"),
                (int)DsmFileRepository.ReadLong(albumEl, "owner_user_id"),
                "normal",
                false);
        }

        return null;
    }

    public async Task<MutationResult> RenameAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, string newName, CancellationToken ct = default)
    {
        if (albumId <= 0 || string.IsNullOrWhiteSpace(newName))
        {
            return ValidationFailure("photos.album_rename", "photos.album.invalid_name");
        }

        var cap = capabilities.Require("SYNO.Foto.Browse.Album", 1, 5);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set_name", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, newName.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.album_rename", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> AddItemsToAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, IReadOnlyList<long> itemIds, CancellationToken ct = default)
    {
        if (albumId <= 0 || itemIds is null || itemIds.Count == 0)
        {
            return ValidationFailure("photos.album_add_items", "photos.album.invalid_items");
        }

        var cap = capabilities.Require("SYNO.Foto.Browse.NormalAlbum", 1, 4);
        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "add_item", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["item"] = JsonSerializer.Serialize(itemIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.album_add_items", itemIds.Count, resp);
    }

    public async Task<MutationResult> RemoveItemsFromAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, IReadOnlyList<long> itemIds, CancellationToken ct = default)
    {
        if (albumId <= 0 || itemIds is null || itemIds.Count == 0)
        {
            return ValidationFailure("photos.album_remove_items", "photos.album.invalid_items");
        }

        var cap = capabilities.Require("SYNO.Foto.Browse.NormalAlbum", 1, 4);
        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete_item", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["item"] = JsonSerializer.Serialize(itemIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.album_remove_items", itemIds.Count, resp);
    }

    public async Task<MutationResult> SetAlbumCoverAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, long itemId, CancellationToken ct = default)
    {
        if (albumId <= 0 || itemId <= 0)
        {
            return ValidationFailure("photos.album_set_cover", "photos.album.invalid_cover");
        }

        var cap = capabilities.Require("SYNO.Foto.Browse.Album", 1, 5);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set_cover", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["id_item"] = itemId.ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.album_set_cover", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Foto.Browse.Album", 1, 5);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["id"] = JsonSerializer.Serialize(new[] { albumId }) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.album_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<PhotoTag>> ListTagsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require($"{Ns(space)}.Browse.GeneralTag", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoTag>();
        if (data.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmFileRepository.ReadLong(item, "id");
                var name = DsmFileRepository.ReadString(item, "name");
                if (id > 0 && !string.IsNullOrEmpty(name))
                {
                    result.Add(new PhotoTag(id, space, name, (int)DsmFileRepository.ReadLong(item, "item_count")));
                }
            }
        }

        return result;
    }

    public async Task<PhotoTag?> CreateTagAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.GeneralTag", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, name.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        if (data.TryGetProperty("tag", out var tagEl) && tagEl.ValueKind == JsonValueKind.Object)
        {
            var id = DsmFileRepository.ReadLong(tagEl, "id");
            if (id > 0)
            {
                return new PhotoTag(id, space, DsmFileRepository.ReadString(tagEl, "name") ?? name.Trim());
            }
        }

        return null;
    }

    public async Task<MutationResult> AddTagToItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, IReadOnlyList<long> tagIds, CancellationToken ct = default)
    {
        if (itemIds is null || itemIds.Count == 0 || tagIds is null || tagIds.Count == 0)
        {
            return ValidationFailure("photos.tag_add", "photos.tag.invalid_args");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Item", 1, 7);
        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "add_tag", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = JsonSerializer.Serialize(itemIds),
                ["tag"] = JsonSerializer.Serialize(tagIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.tag_add", itemIds.Count, resp);
    }

    public async Task<MutationResult> RemoveTagFromItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, IReadOnlyList<long> tagIds, CancellationToken ct = default)
    {
        if (itemIds is null || itemIds.Count == 0 || tagIds is null || tagIds.Count == 0)
        {
            return ValidationFailure("photos.tag_remove", "photos.tag.invalid_args");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Item", 1, 7);
        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "remove_tag", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = JsonSerializer.Serialize(itemIds),
                ["tag"] = JsonSerializer.Serialize(tagIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.tag_remove", itemIds.Count, resp);
    }

    public async Task<PhotoFolder?> CreateFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long parentFolderId, string name, CancellationToken ct = default)
    {
        if (parentFolderId <= 0 || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Folder", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["target_id"] = parentFolderId.ToString(CultureInfo.InvariantCulture),
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, name.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        if (data.TryGetProperty("folder", out var folderEl) && folderEl.ValueKind == JsonValueKind.Object)
        {
            return ParseFolder(folderEl, space);
        }

        return null;
    }

    public async Task<MutationResult> RenameFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long folderId, string newName, CancellationToken ct = default)
    {
        if (folderId <= 0 || string.IsNullOrWhiteSpace(newName))
        {
            return ValidationFailure("photos.folder_rename", "photos.folder.invalid_name");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Folder", 1, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "rename", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = folderId.ToString(CultureInfo.InvariantCulture),
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, newName.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.folder_rename", true, true, new MutationResultCounts(1, 0, 0));
    }

    public Task<MutationResult> MoveItemsToFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, long targetFolderId,
        string duplicateAction = "skip", IReadOnlyList<long>? folderIds = null, CancellationToken ct = default) =>
        TransferItemsToFolderAsync(profile, capabilities, session, space, itemIds, folderIds, targetFolderId, duplicateAction, move: true, ct);

    public Task<MutationResult> CopyItemsToFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, long targetFolderId,
        string duplicateAction = "skip", IReadOnlyList<long>? folderIds = null, CancellationToken ct = default) =>
        TransferItemsToFolderAsync(profile, capabilities, session, space, itemIds, folderIds, targetFolderId, duplicateAction, move: false, ct);

    private async Task<MutationResult> TransferItemsToFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, IReadOnlyList<long>? folderIds,
        long targetFolderId, string duplicateAction, bool move, CancellationToken ct)
    {
        var operation = move ? "photos.folder_move" : "photos.folder_copy";
        var effectiveFolders = folderIds ?? [];
        var totalCount = (itemIds?.Count ?? 0) + effectiveFolders.Count;
        if (targetFolderId <= 0 || totalCount == 0)
        {
            return ValidationFailure(operation, "photos.folder.invalid_transfer");
        }

        var action = string.Equals(duplicateAction, "overwrite", StringComparison.OrdinalIgnoreCase) ? "overwrite" : "skip";
        var cap = capabilities.Require($"{Ns(space)}.BackgroundTask.File", 1, 1);
        var parameters = new Dictionary<string, string>
        {
            ["item_id"] = JsonSerializer.Serialize(itemIds ?? []),
            ["folder_id"] = JsonSerializer.Serialize(effectiveFolders),
            ["target_folder_id"] = targetFolderId.ToString(CultureInfo.InvariantCulture),
            ["action"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, action),
        };
        if (move)
        {
            var extraInfoJson = JsonSerializer.Serialize(new
            {
                version = 2,
                source_library = space == PhotoSpace.Shared ? "shared_space" : "personal_space",
            });
            parameters["extra_info"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, extraInfoJson);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, move ? "move" : "copy", 1, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(totalCount, 0, 0));
    }

    public async Task<MutationResult> DeleteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long folderId, CancellationToken ct = default)
    {
        if (folderId <= 0)
        {
            return ValidationFailure("photos.folder_delete", "photos.folder.invalid_id");
        }

        // 按 docs/api/reference/photos.md：删除主流程走 BackgroundTask.File.delete v1。
        var cap = capabilities.Require($"{Ns(space)}.BackgroundTask.File", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["item_id"] = "[]",
                ["folder_id"] = JsonSerializer.Serialize(new[] { folderId }),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.folder_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> RenamePersonAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long personId, string newName, CancellationToken ct = default)
    {
        if (personId <= 0 || string.IsNullOrWhiteSpace(newName))
        {
            return ValidationFailure("photos.person_rename", "photos.person.invalid_name");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Person", 1, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = personId.ToString(CultureInfo.InvariantCulture),
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, newName.Trim()),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.person_rename", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> MergePeopleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetPersonId, IReadOnlyList<long> mergedPersonIds, string name, CancellationToken ct = default)
    {
        if (targetPersonId <= 0 || mergedPersonIds is null || mergedPersonIds.Count == 0 || mergedPersonIds.Contains(targetPersonId))
        {
            return ValidationFailure("photos.person_merge", "photos.person.invalid_merge");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Person", 2, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "merge", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["target_id"] = targetPersonId.ToString(CultureInfo.InvariantCulture),
                ["merged_id"] = JsonSerializer.Serialize(mergedPersonIds),
                ["name"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, name ?? string.Empty),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.person_merge", true, true, new MutationResultCounts(mergedPersonIds.Count + 1, 0, 0));
    }

    public async Task<MutationResult> SetItemRatingAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, int rating, CancellationToken ct = default)
    {
        if (itemIds is null || itemIds.Count == 0 || rating is < 0 or > 5)
        {
            return ValidationFailure("photos.item_rating", "photos.rating.invalid");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Item", 2, 7);
        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = JsonSerializer.Serialize(itemIds),
                ["rating"] = rating.ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.item_rating", itemIds.Count, resp);
    }

    public async Task<MutationResult> UpdateItemMetadataAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long itemId, string? description = null, int? rating = null, long? absoluteUnixSeconds = null, int? orientation = null, CancellationToken ct = default)
    {
        if (itemId <= 0 ||
            (rating is { } r && r is < 0 or > 5) ||
            (orientation is { } ori && ori is < 1 or > 8))
        {
            return ValidationFailure("photos.item_update", "photos.metadata.invalid");
        }

        var cap = capabilities.Require($"{Ns(space)}.Browse.Item", 2, 7);
        var parameters = new Dictionary<string, string>
        {
            ["id"] = JsonSerializer.Serialize(new[] { itemId }),
        };
        if (description is not null) parameters["description"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, description);
        if (rating is not null) parameters["rating"] = rating.Value.ToString(CultureInfo.InvariantCulture);
        if (absoluteUnixSeconds is not null) parameters["time"] = absoluteUnixSeconds.Value.ToString(CultureInfo.InvariantCulture);
        if (orientation is not null) parameters["orientation"] = orientation.Value.ToString(CultureInfo.InvariantCulture);

        using var client = clientFactory(profile);
        var resp = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 2, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluateBatchErrorList("photos.item_update", 1, resp);
    }

    public async Task<PhotoRotateResult> RotateItemAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id <= 0 || !item.CanRotateOnNas)
        {
            return new PhotoRotateResult(
                null,
                null,
                ValidationFailure("photos.item_rotate", "photos.rotate.unsupported_media"));
        }

        var expectedOrientation = PhotoItem.ComputeCounterClockwiseOrientation(item.Orientation);
        var cap = capabilities.Require($"{Ns(item.Space)}.Browse.Item", 2, 7);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["id"] = JsonSerializer.Serialize(new[] { item.Id }),
                ["rotate_action"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "counter_clockwise"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        // 严格按 photos-management.md：旋转提交后必须通过 Item.get v5 回读验证方向更新。
        try
        {
            var readBack = await GetItemDetailsAsync(profile, capabilities, session, item.Space, item.Id, ct: ct)
                .ConfigureAwait(false);
            if (readBack is not null && readBack.Id == item.Id && readBack.Orientation == expectedOrientation)
            {
                return new PhotoRotateResult(
                    readBack,
                    expectedOrientation,
                    new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.item_rotate", true, true, new MutationResultCounts(1, 0, 0)));
            }

            return new PhotoRotateResult(
                readBack,
                expectedOrientation,
                new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "photos.item_rotate",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    diagnosticTag: "photos.rotate.orientation_mismatch"));
        }
        catch (AppErrorException ex)
        {
            return new PhotoRotateResult(
                null,
                expectedOrientation,
                new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "photos.item_rotate",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    ex.IsRetryable ? MutationErrorCategory.Network : MutationErrorCategory.Server,
                    ex.SafeMessageKey,
                    diagnosticTag: "photos.rotate.readback_failed"));
        }
    }

    public async Task<MutationResult> DeleteItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, IReadOnlyList<long> itemIds, CancellationToken ct = default)
    {
        if (itemIds is null || itemIds.Count == 0)
        {
            return ValidationFailure("photos.item_delete", "photos.delete.empty");
        }

        // 按 docs/api/discovery/endpoints/photos-management.md 与 macOS 实现：
        // BackgroundTask.File.delete v1 必须同时传入 item_id 与 folder_id（即使删除纯照片也必须传 folder_id=[]，否则 DSM 返回错误 120）。
        var cap = capabilities.Require($"{Ns(space)}.BackgroundTask.File", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["item_id"] = JsonSerializer.Serialize(itemIds),
                ["folder_id"] = "[]",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.item_delete", true, true, new MutationResultCounts(itemIds.Count, 0, 0));
    }

    private static MutationResult EvaluateBatchErrorList(string operation, int totalCount, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("error_list", out var errArr) &&
            errArr.ValueKind == JsonValueKind.Array)
        {
            var failedCount = errArr.GetArrayLength();
            if (failedCount > 0)
            {
                var succeeded = Math.Max(0, totalCount - failedCount);
                return new MutationResult(
                    succeeded > 0 ? MutationResultStatus.PartialSuccess : MutationResultStatus.ConfirmedFailure,
                    operation,
                    submitted: true,
                    requiresRefresh: succeeded > 0,
                    new MutationResultCounts(succeeded, failedCount, 0),
                    MutationErrorCategory.Server);
            }
        }

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(totalCount, 0, 0));
    }

    public async Task<IReadOnlyList<PhotoSharedItem>> ListSharedWithMeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Foto.Sharing.Misc", 2, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list_shared_with_me_album", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = """["sharing_info","thumbnail","access_permission"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseSharedItems(data, "shared_with_me");
    }

    public async Task<IReadOnlyList<PhotoSharedItem>> ListSharedWithOthersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        // 严格遵循 photos-library.md 与 SynologyPhotosRepository.swift：
        // `category=shared` 必须附带 `sort_by=share_modify_time` 与 `sort_direction=desc`，缺省会触发 DSM 错误 120。
        var cap = capabilities.Require("SYNO.Foto.Browse.Album", 1, 5);
        var version = cap.SupportsVersion(4) ? 4 : cap.SelectedVersion!.Value;
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", version, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["category"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "shared"),
                ["sort_by"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "share_modify_time"),
                ["sort_direction"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "desc"),
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["additional"] = """["thumbnail","sharing_info"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseSharedItems(data, "shared_with_others");
    }

    public async Task<IReadOnlyList<PhotoRequestItem>> ListPhotoRequestsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Foto.PhotoRequest", out var cap))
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
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoRequestItem>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var passphrase = DsmFileRepository.ReadString(item, "passphrase") ?? string.Empty;
                var subject = DsmFileRepository.ReadString(item, "subject") ?? string.Empty;
                if (string.IsNullOrEmpty(passphrase) && string.IsNullOrEmpty(subject))
                {
                    continue;
                }

                var rawFolderId = DsmFileRepository.ReadLong(item, "folder_id");
                var rawAlbumId = DsmFileRepository.ReadLong(item, "album_id");
                result.Add(new PhotoRequestItem(
                    Passphrase: passphrase,
                    Subject: subject,
                    Description: NullIfEmpty(DsmFileRepository.ReadString(item, "description")),
                    Library: DsmFileRepository.ReadString(item, "library") ?? "personal_space",
                    FolderHomePath: NullIfEmpty(DsmFileRepository.ReadString(item, "folder_home_path")),
                    FolderId: rawFolderId > 0 ? rawFolderId : null,
                    AlbumId: rawAlbumId > 0 ? rawAlbumId : null,
                    AlbumName: NullIfEmpty(DsmFileRepository.ReadString(item, "album_name")),
                    ExpirationUnixSeconds: DsmFileRepository.ReadLong(item, "expiration"),
                    FileSizeLimitBytes: DsmFileRepository.ReadLong(item, "filesize_limit"),
                    IsFolderValid: !item.TryGetProperty("is_folder_valid", out _) || DsmFileRepository.ReadBool(item, "is_folder_valid"),
                    SharingLink: NullIfEmpty(DsmFileRepository.ReadString(item, "sharing_link"))));
            }
        }

        return result;
    }

    public async Task<PhotoShareLinkResult> CreatePhotoShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, string? password = null, long? expirationUnixSeconds = null, CancellationToken ct = default)
    {
        if (albumId <= 0)
        {
            return new PhotoShareLinkResult(
                albumId, null, null, false,
                ValidationFailure("photos.share_create", "photos.share.invalid_album"));
        }

        // 对齐 macOS：若设置了密码或有效期，先确保关闭分享并写入公开权限/密码/有效期后再启用，避免无密码裸露窗口。
        var hasProtectionParams = password is not null || expirationUnixSeconds is not null;
        var cap = capabilities.Require("SYNO.Foto.Sharing.Passphrase", 1, 1);
        using var client = clientFactory(profile);
        string? passphrase = null;
        string? sharingLink = null;

        if (hasProtectionParams)
        {
            var disableData = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "set_shared", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["policy"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "album"),
                    ["album_id"] = albumId.ToString(CultureInfo.InvariantCulture),
                    ["enabled"] = "false",
                },
                session, cancellationToken: ct).ConfigureAwait(false);
            passphrase = DsmFileRepository.ReadString(disableData, "passphrase");
            sharingLink = DsmFileRepository.ReadString(disableData, "sharing_link");
        }
        else
        {
            var openData = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "set_shared", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["policy"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "album"),
                    ["album_id"] = albumId.ToString(CultureInfo.InvariantCulture),
                    ["enabled"] = "true",
                },
                session, cancellationToken: ct).ConfigureAwait(false);
            passphrase = DsmFileRepository.ReadString(openData, "passphrase");
            sharingLink = DsmFileRepository.ReadString(openData, "sharing_link");
        }

        // 若 set_shared 未直接返回 passphrase，则通过 Browse.Album.get v4 只读补全。
        if (string.IsNullOrEmpty(passphrase) && capabilities.TryFind("SYNO.Foto.Browse.Album", out var albumCap) && albumCap.SupportsVersion(4))
        {
            var albumData = await client.SendJsonAsync(
                profile, albumCap.Path, albumCap.Name, "get", 4, albumCap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["id"] = JsonSerializer.Serialize(new[] { albumId }),
                    ["additional"] = """["sharing_info"]""",
                },
                session, cancellationToken: ct).ConfigureAwait(false);

            if (albumData.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    passphrase = DsmFileRepository.ReadString(item, "passphrase");
                    if (item.TryGetProperty("additional", out var add) &&
                        add.TryGetProperty("sharing_info", out var info) &&
                        info.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrEmpty(passphrase))
                        {
                            passphrase = DsmFileRepository.ReadString(info, "passphrase");
                        }

                        if (string.IsNullOrEmpty(sharingLink))
                        {
                            sharingLink = DsmFileRepository.ReadString(info, "sharing_link");
                        }
                    }
                }
            }
        }

        if (hasProtectionParams && string.IsNullOrEmpty(passphrase))
        {
            // 安全门禁（对齐 macOS）：设置了密码或有效期但未能取得 passphrase 时绝不开启裸奔公开分享。
            return new PhotoShareLinkResult(
                AlbumId: albumId,
                Passphrase: null,
                SharingLink: null,
                Enabled: false,
                Mutation: new MutationResult(
                    MutationResultStatus.ConfirmedFailure,
                    "photos.share_create",
                    submitted: true,
                    requiresRefresh: false,
                    new MutationResultCounts(0, 1, 0),
                    MutationErrorCategory.Unknown));
        }

        if (!string.IsNullOrEmpty(passphrase))
        {
            var updateParams = new Dictionary<string, string>
            {
                ["passphrase"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, passphrase),
                ["permission"] = """[{"action":"update","role":"view","member":{"type":"public"}}]""",
            };
            if (password is not null)
            {
                updateParams["password"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, password);
            }

            if (expirationUnixSeconds is { } exp)
            {
                updateParams["expiration"] = exp.ToString(CultureInfo.InvariantCulture);
            }

            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "update", 1, cap.RequestFormat,
                updateParams, session, cancellationToken: ct).ConfigureAwait(false);
        }

        if (hasProtectionParams)
        {
            var enableData = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "set_shared", 1, cap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["policy"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "album"),
                    ["album_id"] = albumId.ToString(CultureInfo.InvariantCulture),
                    ["enabled"] = "true",
                },
                session, cancellationToken: ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(passphrase)) passphrase = DsmFileRepository.ReadString(enableData, "passphrase");
            if (string.IsNullOrEmpty(sharingLink)) sharingLink = DsmFileRepository.ReadString(enableData, "sharing_link");
        }

        return new PhotoShareLinkResult(
            AlbumId: albumId,
            Passphrase: passphrase,
            SharingLink: sharingLink,
            Enabled: true,
            Mutation: new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.share_create", true, true, new MutationResultCounts(1, 0, 0)));
    }

    public async Task<MutationResult> DeletePhotoShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long albumId, CancellationToken ct = default)
    {
        if (albumId <= 0)
        {
            return ValidationFailure("photos.share_delete", "photos.share.invalid_album");
        }

        var cap = capabilities.Require("SYNO.Foto.Sharing.Passphrase", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set_shared", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["policy"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, "album"),
                ["album_id"] = albumId.ToString(CultureInfo.InvariantCulture),
                ["enabled"] = "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.share_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> UploadPhotoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetFolderId, string fileName, Stream content, CancellationToken ct = default)
    {
        var (_, mutation) = await UploadPhotoCoreAsync(profile, capabilities, session, space, targetFolderId, fileName, content, ct)
            .ConfigureAwait(false);
        return mutation;
    }

    public async Task<PhotoUploadToAlbumResult> UploadPhotoToAlbumAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetFolderId, long albumId, string fileName, Stream content, CancellationToken ct = default)
    {
        if (albumId <= 0 || string.IsNullOrWhiteSpace(fileName))
        {
            return new PhotoUploadToAlbumResult(
                null, false, false,
                ValidationFailure("photos.upload_to_album", "photos.upload.invalid_args"));
        }

        // 第 1 步：独立上传原件并获取明确返回的 itemId，绝不在入册失败时重复上传原件。
        var (uploadedItemId, uploadMutation) = await UploadPhotoCoreAsync(
            profile, capabilities, session, space, targetFolderId, fileName, content, ct).ConfigureAwait(false);

        if (uploadMutation.Status != MutationResultStatus.ConfirmedSuccess || uploadedItemId is not { } itemId)
        {
            return new PhotoUploadToAlbumResult(
                uploadedItemId,
                UploadedToLibrary: uploadMutation.Status == MutationResultStatus.ConfirmedSuccess,
                AddedToAlbum: false,
                Mutation: uploadMutation.Status == MutationResultStatus.ConfirmedSuccess
                    ? new MutationResult(
                        MutationResultStatus.SubmittedButUnverified,
                        "photos.upload_to_album",
                        submitted: true,
                        requiresRefresh: true,
                        new MutationResultCounts(0, 0, 1),
                        diagnosticTag: "photos.upload.missing_item_id")
                    : uploadMutation);
        }

        // 第 2 步：独立调用 SYNO.Foto.Browse.NormalAlbum.add_item 将已落盘原件加入目标相册。
        try
        {
            await AddItemsToAlbumAsync(profile, capabilities, session, albumId, [itemId], ct).ConfigureAwait(false);
            return new PhotoUploadToAlbumResult(
                itemId,
                UploadedToLibrary: true,
                AddedToAlbum: true,
                Mutation: new MutationResult(
                    MutationResultStatus.ConfirmedSuccess,
                    "photos.upload_to_album",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(1, 0, 0)));
        }
        catch (AppErrorException ex)
        {
            var category = ex.Category == AppErrorCategory.PermissionDenied
                ? MutationErrorCategory.Permission
                : ex.IsRetryable ? MutationErrorCategory.Network : MutationErrorCategory.Server;
            return new PhotoUploadToAlbumResult(
                itemId,
                UploadedToLibrary: true,
                AddedToAlbum: false,
                Mutation: new MutationResult(
                    MutationResultStatus.PartialSuccess,
                    "photos.upload_to_album",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(1, ex.IsRetryable ? 0 : 1, ex.IsRetryable ? 1 : 0),
                    category,
                    ex.SafeMessageKey,
                    diagnosticTag: "photos.upload.album_add_failed"));
        }
    }

    private async Task<(long? ItemId, MutationResult Mutation)> UploadPhotoCoreAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, long targetFolderId, string fileName, Stream content, CancellationToken ct)
    {
        var cap = capabilities.Require($"{Ns(space)}.Upload.Item", 1, 7);
        var mtimeSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var isFolderTarget = targetFolderId > 0;
        var uploadMethod = isFolderTarget ? "upload_to_folder" : "upload";
        var fields = new Dictionary<string, string>
        {
            ["name"] = JsonSerializer.Serialize(fileName),
            ["duplicate"] = JsonSerializer.Serialize("rename"),
            ["mtime"] = mtimeSeconds.ToString(CultureInfo.InvariantCulture),
        };
        if (isFolderTarget)
        {
            fields["target_folder_id"] = targetFolderId.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            fields["folder"] = """["PhotoLibrary"]""";
            fields["uploadDestination"] = JsonSerializer.Serialize("timeline");
        }

        using var client = clientFactory(profile);
        try
        {
            var data = await client.SendMultipartAsync(
                profile, cap.Path, cap.Name, uploadMethod, 1,
                fields, "file", fileName, content, session, cancellationToken: ct).ConfigureAwait(false);

            var itemId = DsmFileRepository.ReadLong(data, "id");
            if (itemId <= 0)
            {
                itemId = DsmFileRepository.ReadLong(data, "unit_id");
            }

            return (
                itemId > 0 ? itemId : null,
                new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.upload", true, true, new MutationResultCounts(1, 0, 0)));
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            return (
                null,
                new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "photos.upload",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    MutationErrorCategory.Network,
                    ex.SafeMessageKey));
        }
    }

    public async Task<IReadOnlyList<PhotoBackgroundTask>> ListBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        // 按 docs/api/reference/photos.md：必须调用 list_user_task（调用 list 会返回错误 103）。
        var cap = capabilities.Require("SYNO.Foto.BackgroundTask.Info", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list_user_task", 1, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<PhotoBackgroundTask>();
        if (data.TryGetProperty("list", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmFileRepository.ReadLong(item, "id");
                if (id <= 0)
                {
                    continue;
                }

                long? targetFolderId = null;
                int? targetOwnerUserId = null;
                if (item.TryGetProperty("target_folder", out var tf) && tf.ValueKind == JsonValueKind.Object)
                {
                    var tfId = DsmFileRepository.ReadLong(tf, "id");
                    if (tfId > 0) targetFolderId = tfId;
                    targetOwnerUserId = (int)DsmFileRepository.ReadLong(tf, "owner_user_id");
                }

                result.Add(new PhotoBackgroundTask(
                    Id: id,
                    Operation: DsmFileRepository.ReadString(item, "operation") ?? string.Empty,
                    Status: DsmFileRepository.ReadString(item, "status") ?? string.Empty,
                    Total: (int)DsmFileRepository.ReadLong(item, "total"),
                    Completion: (int)DsmFileRepository.ReadLong(item, "completion"),
                    ErrorCount: (int)DsmFileRepository.ReadLong(item, "error"),
                    SkipCount: (int)DsmFileRepository.ReadLong(item, "skip"),
                    OverwriteCount: (int)DsmFileRepository.ReadLong(item, "overwrite"),
                    CreateTimeUnixSeconds: DsmFileRepository.ReadLong(item, "create_time"),
                    TargetFolderId: targetFolderId,
                    TargetOwnerUserId: targetOwnerUserId));
            }
        }

        return result;
    }

    public async Task<MutationResult> AbortBackgroundTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        long taskId, CancellationToken ct = default)
    {
        if (taskId <= 0)
        {
            return ValidationFailure("photos.bg_abort", "photos.bg.invalid_task_id");
        }

        var cap = capabilities.Require("SYNO.Foto.BackgroundTask.Info", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "abort_task", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["id"] = JsonSerializer.Serialize(new[] { taskId }) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.bg_abort", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> TriggerReindexAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        PhotoSpace space, string type = "basic", CancellationToken ct = default)
    {
        var normalizedType = string.Equals(type, "thumbnail", StringComparison.OrdinalIgnoreCase) ? "thumbnail" : "basic";
        var cap = capabilities.Require($"{Ns(space)}.Index", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "reindex", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["type"] = DsmFileRepository.FormatStringParam(cap.RequestFormat, normalizedType) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "photos.reindex", true, true, new MutationResultCounts(1, 0, 0));
    }

    private static IReadOnlyList<PhotoSharedItem> ParseSharedItems(JsonElement data, string scope)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("list", out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<PhotoSharedItem>();
        foreach (var item in arr.EnumerateArray())
        {
            var albumId = DsmFileRepository.ReadLong(item, "id");
            var passphrase = DsmFileRepository.ReadString(item, "passphrase");
            string? sharingLink = DsmFileRepository.ReadString(item, "sharing_link");

            if (item.TryGetProperty("additional", out var add) &&
                add.ValueKind == JsonValueKind.Object &&
                add.TryGetProperty("sharing_info", out var info) &&
                info.ValueKind == JsonValueKind.Object)
            {
                if (string.IsNullOrEmpty(passphrase))
                {
                    passphrase = DsmFileRepository.ReadString(info, "passphrase");
                }

                if (string.IsNullOrEmpty(sharingLink))
                {
                    sharingLink = DsmFileRepository.ReadString(info, "sharing_link");
                }
            }

            var id = albumId > 0
                ? albumId.ToString(CultureInfo.InvariantCulture)
                : passphrase ?? string.Empty;
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var (coverUnitId, coverCacheKey, _) = ParseAdditionalThumbnail(item);
            list.Add(new PhotoSharedItem(
                Id: id,
                Name: DsmFileRepository.ReadString(item, "name") ?? DsmFileRepository.ReadString(item, "subject") ?? string.Empty,
                AlbumId: albumId > 0 ? albumId : null,
                Passphrase: passphrase,
                SharingLink: sharingLink,
                IsShared: DsmFileRepository.ReadBool(item, "shared") || !string.IsNullOrEmpty(passphrase),
                ItemCount: (int)DsmFileRepository.ReadLong(item, "item_count"),
                Scope: scope,
                CoverUnitId: coverUnitId,
                CoverCacheKey: coverCacheKey));
        }

        return list;
    }

    private static MutationResult ValidationFailure(string operation, string diagnosticTag) =>
        new(MutationResultStatus.ConfirmedFailure, operation, submitted: false, requiresRefresh: false,
            new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation, diagnosticTag: diagnosticTag);
}
