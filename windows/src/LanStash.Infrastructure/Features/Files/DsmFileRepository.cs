using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Files;

/// <summary>
/// File Station 核心仓储实现，严格遵循 docs/api/reference/files.md。
/// </summary>
public sealed partial class DsmFileRepository(Func<NasProfile, DsmApiClient> clientFactory) : IFileRepository
{
    private const string ShareAdditional = """["real_path","size","owner","time","perm","mount_point_type","volume_status"]""";
    private const string FileAdditional = """["real_path","size","owner","time","perm","type","mount_point_type"]""";

    public async Task<FileServiceInfo> GetServiceInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Info", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", cap.SelectedVersion!.Value,
            cap.RequestFormat, session: session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var enableIso = false;
        var enableRemote = false;
        if (data.TryGetProperty("support_virtual", out var virt))
        {
            if (virt.ValueKind == JsonValueKind.Object)
            {
                enableIso = ReadBool(virt, "enable_iso_mount");
                enableRemote = ReadBool(virt, "enable_remote_mount");
            }
            else if (virt.ValueKind == JsonValueKind.String)
            {
                var text = virt.GetString() ?? string.Empty;
                enableIso = text.Contains("iso", StringComparison.OrdinalIgnoreCase);
                enableRemote = text.Contains("cifs", StringComparison.OrdinalIgnoreCase) || text.Contains("nfs", StringComparison.OrdinalIgnoreCase);
            }
        }

        if ((!enableIso || !enableRemote) && data.TryGetProperty("support_virtual_protocol", out var vp))
        {
            var tokens = new List<string>();
            if (vp.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in vp.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } s) tokens.Add(s);
                }
            }
            else if (vp.ValueKind == JsonValueKind.String && vp.GetString() is { Length: > 0 } s)
            {
                tokens.AddRange(s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }

            foreach (var token in tokens)
            {
                if (token.Equals("iso", StringComparison.OrdinalIgnoreCase)) enableIso = true;
                if (token.Equals("cifs", StringComparison.OrdinalIgnoreCase) || token.Equals("nfs", StringComparison.OrdinalIgnoreCase)) enableRemote = true;
            }
        }

        return new FileServiceInfo(
            IsManager: ReadBool(data, "is_manager"),
            Hostname: ReadString(data, "hostname") ?? profile.DisplayName,
            SupportSharing: ReadBool(data, "support_sharing"),
            SupportVfs: ReadBool(data, "support_vfs"),
            SupportFileRequest: ReadBool(data, "support_file_request"),
            EnableIsoMount: enableIso,
            EnableRemoteMount: enableRemote,
            SystemCodepage: ReadString(data, "system_codepage") ?? "utf8",
            Uid: (int)ReadLong(data, "uid"));
    }

    public async Task<FileListPage> ListSharesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 500, bool descending = false, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.List", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["sort_by"] = FormatStringParam(cap.RequestFormat, "name"),
            ["sort_direction"] = FormatStringParam(cap.RequestFormat, descending ? "desc" : "asc"),
            ["additional"] = ShareAdditional,
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list_share", cap.SelectedVersion!.Value,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var items = ParseFileList(data, "shares");
        return new FileListPage((int)ReadLong(data, "offset"), (int)ReadLong(data, "total"), items);
    }

    public async Task<FileListPage> ListFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string folderPath, int offset = 0, int limit = 500,
        FileSortField sortBy = FileSortField.Name, bool descending = false,
        string fileType = "all", CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.List", 1, 2);
        var sortKey = sortBy switch
        {
            FileSortField.Size => "size",
            FileSortField.ModifiedTime => "mtime",
            FileSortField.Type => "type",
            FileSortField.Owner => "user",
            _ => "name",
        };
        var parameters = new Dictionary<string, string>
        {
            ["folder_path"] = FormatStringParam(cap.RequestFormat, folderPath),
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["sort_by"] = FormatStringParam(cap.RequestFormat, sortKey),
            ["sort_direction"] = FormatStringParam(cap.RequestFormat, descending ? "desc" : "asc"),
            ["filetype"] = FormatStringParam(cap.RequestFormat, fileType),
            ["additional"] = FileAdditional,
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var items = ParseFileList(data, "files");
        return new FileListPage((int)ReadLong(data, "offset"), (int)ReadLong(data, "total"), items);
    }

    public async Task<IReadOnlyList<FileItem>> GetInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        if (paths.Count == 0)
        {
            return [];
        }

        var cap = capabilities.Require("SYNO.FileStation.List", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(paths),
            ["additional"] = FileAdditional,
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "getinfo", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        return ParseFileList(data, "files");
    }

    public async Task<byte[]?> GetThumbnailAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string size = "medium", CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Thumb", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = FormatStringParam(cap.RequestFormat, path),
            ["size"] = FormatStringParam(cap.RequestFormat, size),
            ["rotate"] = "0",
        };

        using var client = clientFactory(profile);
        using var response = await client.SendStreamAsync(
            profile, cap.Path, cap.Name, "get", cap.SelectedVersion!.Value,
            cap.RequestFormat, parameters, session, HttpMethod.Get, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return bytes.Length > 0 ? bytes : null;
    }

    public async Task<Stream> OpenDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, string mode = "download",
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Download", 1, 2);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(paths),
            ["mode"] = FormatStringParam(cap.RequestFormat, mode),
        };

        RangeHeaderValue? range = rangeStart is not null
            ? new RangeHeaderValue(rangeStart, rangeEnd)
            : null;

        var client = clientFactory(profile);
        try
        {
            return await client.SendStreamOwnedAsync(
                profile, cap.Path, cap.Name, "download", cap.SelectedVersion!.Value,
                cap.RequestFormat, parameters, session, HttpMethod.Get, range, DsmErrorContext.FileStation, ct, extraOwner: client)
                .ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public Task<Stream> OpenDownloadZipStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        if (paths is null || paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required for ZIP download.", nameof(paths));
        }

        return OpenDownloadStreamAsync(profile, capabilities, session, paths, mode: "download", rangeStart: null, rangeEnd: null, ct: ct);
    }

    public async Task<MutationResult> UploadFileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string destinationFolderPath, string fileName, Stream content,
        string overwrite = "false", bool createParents = true, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Upload", 2, 3);
        var fields = new Dictionary<string, string>
        {
            ["path"] = destinationFolderPath,
            ["create_parents"] = createParents ? "true" : "false",
            ["overwrite"] = overwrite,
        };

        using var client = clientFactory(profile);
        try
        {
            await client.SendMultipartAsync(
                profile, cap.Path, cap.Name, "upload", cap.SelectedVersion!.Value,
                fields, "file", fileName, content, session, DsmErrorContext.FileStation, ct)
                .ConfigureAwait(false);

            return new MutationResult(
                MutationResultStatus.ConfirmedSuccess,
                "file.upload",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(1, 0, 0));
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            return new MutationResult(
                MutationResultStatus.SubmittedButUnverified,
                "file.upload",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(0, 0, 1),
                MutationErrorCategory.Network,
                ex.SafeMessageKey);
        }
    }

    public async Task<MutationResult> CreateFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string parentFolderPath, string folderName, bool forceParent = false, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.CreateFolder", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["folder_path"] = JsonSerializer.Serialize(new[] { parentFolderPath }),
            ["name"] = JsonSerializer.Serialize(new[] { folderName }),
            ["force_parent"] = forceParent ? "true" : "false",
        };

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.create_folder",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> RenameAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string newName, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Rename", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(new[] { path }),
            ["name"] = JsonSerializer.Serialize(new[] { newName }),
        };

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "rename", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.rename",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> CopyOrMoveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> sourcePaths, string destinationFolderPath,
        bool removeSource, bool overwrite, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.CopyMove", 1, 3);
        var version = cap.SelectedVersion!.Value;
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(sourcePaths),
            ["dest_folder_path"] = FormatStringParam(cap.RequestFormat, destinationFolderPath),
            ["overwrite"] = overwrite ? "true" : "false",
            ["remove_src"] = removeSource ? "true" : "false",
            ["accurate_progress"] = "true",
        };

        using var client = clientFactory(profile);
        var startData = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", version,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var taskId = ReadString(startData, "taskid");
        if (string.IsNullOrEmpty(taskId))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        await PollAsyncTaskToCompletionAsync(client, profile, cap, version, taskId, session, ct).ConfigureAwait(false);
        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            removeSource ? "file.move" : "file.copy",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(sourcePaths.Count, 0, 0));
    }

    public async Task<MutationResult> DeleteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, bool recursive = true, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Delete", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(paths),
            ["recursive"] = recursive ? "true" : "false",
            ["accurate_progress"] = "true",
        };

        using var client = clientFactory(profile);
        var startData = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var taskId = ReadString(startData, "taskid");
        if (string.IsNullOrEmpty(taskId))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        await PollAsyncTaskToCompletionAsync(client, profile, cap, 2, taskId, session, ct).ConfigureAwait(false);
        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.delete",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(paths.Count, 0, 0));
    }

    public async Task<IReadOnlyList<FileItem>> ListRecycleItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? sharePath = null, CancellationToken ct = default)
    {
        var recycleFolders = new List<string>();
        if (string.IsNullOrWhiteSpace(sharePath) || sharePath.Trim() == "/")
        {
            var shares = await ListAllSharesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
            foreach (var share in shares)
            {
                if (!string.IsNullOrWhiteSpace(share.Path))
                {
                    recycleFolders.Add($"{share.Path.TrimEnd('/')}/#recycle");
                }
            }
        }
        else
        {
            var normalized = "/" + sharePath.Trim().Replace('\\', '/').Trim('/');
            var hasRecycleSegment = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(static s => string.Equals(s, "#recycle", StringComparison.OrdinalIgnoreCase));
            recycleFolders.Add(hasRecycleSegment ? normalized : $"{normalized}/#recycle");
        }

        var collected = new List<FileItem>();
        foreach (var recycleFolder in recycleFolders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var offset = 0;
                const int pageSize = 500;
                while (true)
                {
                    var page = await ListFolderAsync(
                        profile, capabilities, session, recycleFolder,
                        offset: offset, limit: pageSize, ct: ct).ConfigureAwait(false);
                    collected.AddRange(page.Items);
                    offset += page.Items.Count;
                    if (page.Items.Count == 0 || offset >= page.Total)
                    {
                        break;
                    }
                }
            }
            catch (AppErrorException ex) when (ex.Category is AppErrorCategory.NotFound or AppErrorCategory.PermissionDenied)
            {
                // 共享文件夹未启用回收站或无权访问该回收站时跳过，不阻断其他共享。
            }
        }

        return collected;
    }

    public async Task<MutationResult> RestoreFromRecycleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> recyclePaths, string destinationPath, CancellationToken ct = default)
    {
        if (recyclePaths is null || recyclePaths.Count == 0 ||
            string.IsNullOrWhiteSpace(destinationPath) ||
            !destinationPath.StartsWith('/') ||
            ContainsRecycleSegment(destinationPath) ||
            recyclePaths.Any(static p => string.IsNullOrWhiteSpace(p) || !ContainsRecycleSegment(p)))
        {
            return new MutationResult(
                MutationResultStatus.ConfirmedFailure,
                "file.recycle_restore",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, Math.Max(1, recyclePaths?.Count ?? 1), 0),
                MutationErrorCategory.Validation,
                diagnosticTag: "file.recycle.invalid_path");
        }

        var normalizedDest = destinationPath.TrimEnd('/');
        if (string.IsNullOrEmpty(normalizedDest))
        {
            return new MutationResult(
                MutationResultStatus.ConfirmedFailure,
                "file.recycle_restore",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, recyclePaths.Count, 0),
                MutationErrorCategory.Validation,
                diagnosticTag: "file.recycle.invalid_dest");
        }

        // 严格按 docs/api/reference/files.md：回收站恢复固定 CopyMove v3，remove_src=true，overwrite=false。
        var cap = capabilities.Require("SYNO.FileStation.CopyMove", 3, 3);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(recyclePaths),
            ["dest_folder_path"] = FormatStringParam(cap.RequestFormat, normalizedDest),
            ["overwrite"] = "false",
            ["remove_src"] = "true",
            ["accurate_progress"] = "true",
        };

        using var client = clientFactory(profile);
        try
        {
            var startData = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "start", 3,
                cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
                .ConfigureAwait(false);

            var taskId = ReadString(startData, "taskid");
            if (string.IsNullOrEmpty(taskId))
            {
                throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
            }

            await PollAsyncTaskToCompletionAsync(client, profile, cap, 3, taskId, session, ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            return new MutationResult(
                MutationResultStatus.SubmittedButUnverified,
                "file.recycle_restore",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(0, 0, recyclePaths.Count),
                MutationErrorCategory.Network,
                ex.SafeMessageKey,
                diagnosticTag: "file.recycle.unverified");
        }

        // 回读校验：确认目标目录出现还原条目且回收站原路径已消失。
        var expectedDestinations = recyclePaths
            .Select(p => $"{normalizedDest}/{GetFileNameFromUnixPath(p)}")
            .ToArray();

        try
        {
            var destInfo = await GetInfoAsync(profile, capabilities, session, expectedDestinations, ct).ConfigureAwait(false);
            var existingDestPaths = new HashSet<string>(destInfo.Select(static i => i.Path), StringComparer.Ordinal);

            HashSet<string> remainingSources;
            try
            {
                var srcInfo = await GetInfoAsync(profile, capabilities, session, recyclePaths, ct).ConfigureAwait(false);
                remainingSources = new HashSet<string>(srcInfo.Select(static i => i.Path), StringComparer.Ordinal);
            }
            catch (AppErrorException ex) when (ex.Category == AppErrorCategory.NotFound)
            {
                remainingSources = [];
            }

            var confirmed = 0;
            for (var i = 0; i < recyclePaths.Count; i++)
            {
                if (existingDestPaths.Contains(expectedDestinations[i]) && !remainingSources.Contains(recyclePaths[i]))
                {
                    confirmed++;
                }
            }

            if (confirmed == recyclePaths.Count)
            {
                return new MutationResult(
                    MutationResultStatus.ConfirmedSuccess,
                    "file.recycle_restore",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(confirmed, 0, 0));
            }

            var unknown = recyclePaths.Count - confirmed;
            return confirmed > 0
                ? new MutationResult(
                    MutationResultStatus.PartialSuccess,
                    "file.recycle_restore",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(confirmed, 0, unknown),
                    diagnosticTag: "file.recycle.partial_verify")
                : new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "file.recycle_restore",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, unknown),
                    diagnosticTag: "file.recycle.verify_mismatch");
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            return new MutationResult(
                MutationResultStatus.SubmittedButUnverified,
                "file.recycle_restore",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(0, 0, recyclePaths.Count),
                MutationErrorCategory.Network,
                ex.SafeMessageKey,
                diagnosticTag: "file.recycle.verify_error");
        }
    }

    public async Task<string> StartSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileSearchQuery query, CancellationToken ct = default)
    {
        var (taskId, _) = await StartSearchCoreAsync(profile, capabilities, session, query, ct).ConfigureAwait(false);
        return taskId;
    }

    public async Task<FileSearchPage> PollSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, int offset = 0, int limit = 200, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Search", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["taskid"] = FormatStringParam(cap.RequestFormat, taskId),
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["additional"] = FileAdditional,
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        return new FileSearchPage(
            TaskId: taskId,
            Finished: ReadBool(data, "finished"),
            Offset: (int)ReadLong(data, "offset"),
            Total: (int)ReadLong(data, "total"),
            HasUnindexedShare: ReadBool(data, "has_not_index_share"),
            Items: ParseFileList(data, "files"));
    }

    public async Task StopAndCleanSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Search", 2, 2);
        var parameters = new Dictionary<string, string> { ["taskid"] = FormatStringParam(cap.RequestFormat, taskId) };
        using var client = clientFactory(profile);
        try
        {
            await client.SendJsonAsync(profile, cap.Path, cap.Name, "stop", 2, cap.RequestFormat, parameters, session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            // stop 失败不阻断 clean。
        }

        await client.SendJsonAsync(profile, cap.Path, cap.Name, "clean", 2, cap.RequestFormat, parameters, session, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<FileSearchResult> SearchFilesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileSearchQuery query, int maxResults = 1000, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var effectiveMax = Math.Max(1, maxResults);

        var (taskId, hasNotIndexShare) = await StartSearchCoreAsync(profile, capabilities, session, query, ct)
            .ConfigureAwait(false);

        try
        {
            // 第 2 步：轮询直到 finished=true，避免在扫描未完成时提前分页漏项。
            var delayMs = 200;
            for (var attempt = 0; attempt < 240; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var probe = await PollSearchAsync(profile, capabilities, session, taskId, offset: 0, limit: 1, ct: ct)
                    .ConfigureAwait(false);
                hasNotIndexShare |= probe.HasUnindexedShare;
                if (probe.Finished)
                {
                    break;
                }

                await Task.Delay(delayMs, ct).ConfigureAwait(false);
                delayMs = Math.Min(delayMs * 2, 1000);
            }

            // 第 3 步：分页拉取全部匹配结果。
            var results = new List<FileItem>();
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            var offset = 0;
            var total = 0;
            const int pageSize = 200;

            while (results.Count < effectiveMax)
            {
                ct.ThrowIfCancellationRequested();
                var pageLimit = Math.Min(pageSize, effectiveMax - results.Count);
                var page = await PollSearchAsync(profile, capabilities, session, taskId, offset: offset, limit: pageLimit, ct: ct)
                    .ConfigureAwait(false);
                hasNotIndexShare |= page.HasUnindexedShare;
                total = Math.Max(total, page.Total);

                foreach (var item in page.Items)
                {
                    if (seenPaths.Add(item.Path))
                    {
                        results.Add(item);
                    }
                }

                offset += page.Items.Count;
                if (page.Items.Count == 0 || offset >= page.Total)
                {
                    break;
                }
            }

            var truncated = total > results.Count;
            return new FileSearchResult(results, total, hasNotIndexShare, truncated);
        }
        finally
        {
            // 第 4 步：使用独立短超时令牌执行 stop + clean，确保调用方取消时仍能释放 NAS 搜索任务。
            try
            {
                using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await StopAndCleanSearchAsync(profile, capabilities, session, taskId, cleanupCts.Token)
                    .ConfigureAwait(false);
            }
            catch
            {
                // 清理失败不覆盖已获取的搜索结果或原始取消/错误异常。
            }
        }
    }

    private async Task<(string TaskId, bool HasNotIndexShare)> StartSearchCoreAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileSearchQuery query, CancellationToken ct)
    {
        var cap = capabilities.Require("SYNO.FileStation.Search", 2, 2);
        var folders = await ResolveSearchFoldersAsync(profile, capabilities, session, query.FolderPaths, ct)
            .ConfigureAwait(false);

        var parameters = new Dictionary<string, string>
        {
            ["folder_path"] = JsonSerializer.Serialize(folders),
            ["pattern"] = FormatStringParam(cap.RequestFormat, query.Pattern),
            ["recursive"] = query.Recursive ? "true" : "false",
            ["filetype"] = FormatStringParam(cap.RequestFormat, string.IsNullOrWhiteSpace(query.FileType) ? "all" : query.FileType),
        };

        if (query.SearchContent)
        {
            parameters["search_content"] = "true";
            parameters["search_type"] = FormatStringParam(cap.RequestFormat, "advance");
        }

        if (!string.IsNullOrWhiteSpace(query.Extension))
        {
            parameters["extension"] = FormatStringParam(cap.RequestFormat, query.Extension.Trim().TrimStart('.'));
        }

        if (!string.IsNullOrWhiteSpace(query.Owner))
        {
            parameters["owner"] = FormatStringParam(cap.RequestFormat, query.Owner.Trim());
        }

        if (!string.IsNullOrWhiteSpace(query.Group))
        {
            parameters["group"] = FormatStringParam(cap.RequestFormat, query.Group.Trim());
        }

        if (query.SizeFrom is not null)
        {
            parameters["size_from"] = query.SizeFrom.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.SizeTo is not null)
        {
            parameters["size_to"] = query.SizeTo.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.ModifiedTimeFrom is not null)
        {
            parameters["mtime_from"] = query.ModifiedTimeFrom.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.ModifiedTimeTo is not null)
        {
            parameters["mtime_to"] = query.ModifiedTimeTo.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.CreateTimeFrom is not null)
        {
            parameters["crtime_from"] = query.CreateTimeFrom.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.CreateTimeTo is not null)
        {
            parameters["crtime_to"] = query.CreateTimeTo.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.AccessTimeFrom is not null)
        {
            parameters["atime_from"] = query.AccessTimeFrom.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (query.AccessTimeTo is not null)
        {
            parameters["atime_to"] = query.AccessTimeTo.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 2,
            cap.RequestFormat, parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
            .ConfigureAwait(false);

        var taskId = ReadString(data, "taskid")
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        var hasNotIndexShare = ReadBool(data, "has_not_index_share");
        return (taskId, hasNotIndexShare);
    }

    private async Task<IReadOnlyList<string>> ResolveSearchFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> requestedFolders, CancellationToken ct)
    {
        var nonRoot = requestedFolders
            .Where(static p => !string.IsNullOrWhiteSpace(p) && p.Trim() != "/")
            .Select(static p => "/" + p.Trim().Replace('\\', '/').Trim('/'))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (nonRoot.Length > 0)
        {
            return nonRoot;
        }

        // DSM SYNO.FileStation.Search 不接受虚拟根目录 "/"，自动展开当前可见共享文件夹列表。
        var shares = await ListAllSharesAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return shares.Select(static s => s.Path).Where(static p => !string.IsNullOrWhiteSpace(p)).ToArray();
    }

    private async Task<IReadOnlyList<FileItem>> ListAllSharesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct)
    {
        var result = new List<FileItem>();
        var offset = 0;
        const int pageSize = 500;
        while (true)
        {
            var page = await ListSharesAsync(profile, capabilities, session, offset, pageSize, ct: ct).ConfigureAwait(false);
            result.AddRange(page.Items);
            offset += page.Items.Count;
            if (page.Items.Count == 0 || offset >= page.Total)
            {
                break;
            }
        }

        return result;
    }

    public async Task<DirectorySizeSnapshot> ComputeDirectorySizeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.DirSize", 2, 2);
        using var client = clientFactory(profile);
        var start = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["path"] = JsonSerializer.Serialize(paths) },
            session, cancellationToken: ct).ConfigureAwait(false);

        var taskId = ReadString(start, "taskid")
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");

        var status = await PollAsyncTaskToCompletionAsync(client, profile, cap, 2, taskId, session, ct).ConfigureAwait(false);
        return new DirectorySizeSnapshot(
            Finished: true,
            DirectoryCount: (int)ReadLong(status, "num_dir"),
            FileCount: (int)ReadLong(status, "num_file"),
            TotalSize: ReadLong(status, "total_size"));
    }

    public async Task<string?> ComputeFileMd5Async(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string filePath, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.MD5", 1, 2);
        var version = cap.SelectedVersion!.Value;
        using var client = clientFactory(profile);
        var start = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", version, cap.RequestFormat,
            new Dictionary<string, string> { ["file_path"] = FormatStringParam(cap.RequestFormat, filePath) },
            session, cancellationToken: ct).ConfigureAwait(false);

        var taskId = ReadString(start, "taskid")
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");

        var status = await PollAsyncTaskToCompletionAsync(client, profile, cap, version, taskId, session, ct).ConfigureAwait(false);
        return ReadString(status, "md5");
    }

    public async Task<IReadOnlyList<FileFavoriteItem>> ListFavoritesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Favorite", 2, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["offset"] = "0", ["limit"] = "5000" },
            session, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<FileFavoriteItem>();
        if (data.TryGetProperty("favorites", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var path = ReadString(item, "path");
                if (!string.IsNullOrEmpty(path))
                {
                    result.Add(new FileFavoriteItem(path, ReadString(item, "name") ?? path, ReadString(item, "status") ?? "valid"));
                }
            }
        }

        return result;
    }

    public async Task<MutationResult> AddFavoriteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string name, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Favorite", 2, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "add", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["path"] = FormatStringParam(cap.RequestFormat, path),
                ["name"] = FormatStringParam(cap.RequestFormat, name),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.favorite_add", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> RemoveFavoriteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Favorite", 2, 2);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["path"] = FormatStringParam(cap.RequestFormat, path) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.favorite_remove", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<FileBackgroundTaskItem>> ListBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.BackgroundTask", 3, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 3, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "200",
                ["sort_by"] = FormatStringParam(cap.RequestFormat, "crtime"),
                ["sort_direction"] = FormatStringParam(cap.RequestFormat, "desc"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<FileBackgroundTaskItem>();
        if (data.TryGetProperty("tasks", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var taskId = ReadString(item, "taskid");
                if (string.IsNullOrEmpty(taskId))
                {
                    continue;
                }

                list.Add(new FileBackgroundTaskItem(
                    TaskId: taskId,
                    Api: ReadString(item, "api") ?? string.Empty,
                    Method: ReadString(item, "method") ?? string.Empty,
                    Finished: ReadBool(item, "finished"),
                    Progress: ReadDouble(item, "progress"),
                    Path: ReadString(item, "path"),
                    DestFolderPath: ReadString(item, "dest_folder_path")));
            }
        }

        return list;
    }

    public async Task<MutationResult> StopOrCleanBackgroundTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, bool clean, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return new MutationResult(
                MutationResultStatus.ConfirmedFailure,
                clean ? "file.bg_clean" : "file.bg_stop",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Validation);
        }

        // 对齐 macOS 与 docs/api/reference/files.md：
        // SYNO.FileStation.BackgroundTask v3 仅有 list 与 clear_finished（无 stop/clean）；
        // 清理已完成任务走 clear_finished，停止运行中任务须通过列表识别其真实任务 API 后调用对应 API 的 stop 方法。
        if (clean)
        {
            return await ClearFinishedBackgroundTasksAsync(profile, capabilities, session, [taskId], ct).ConfigureAwait(false);
        }

        var tasks = await ListBackgroundTasksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var match = tasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal));
        var taskApiName = ResolveBackgroundTaskStopApi(match?.Api);
        if (string.IsNullOrEmpty(taskApiName) || !capabilities.TryFind(taskApiName, out var stopCap))
        {
            return new MutationResult(
                MutationResultStatus.Unsupported,
                "file.bg_stop",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Unsupported);
        }

        var stopVersion = stopCap.Name switch
        {
            "SYNO.FileStation.CopyMove" or "SYNO.FileStation.Compress" => Math.Min(3, stopCap.MaxVersion),
            _ => Math.Min(2, stopCap.MaxVersion),
        };
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, stopCap.Path, stopCap.Name, "stop", stopVersion, stopCap.RequestFormat,
            new Dictionary<string, string> { ["taskid"] = FormatStringParam(stopCap.RequestFormat, taskId) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.bg_stop",
            true, true, new MutationResultCounts(1, 0, 0));
    }

    private static string? ResolveBackgroundTaskStopApi(string? apiName)
    {
        if (string.IsNullOrWhiteSpace(apiName))
        {
            return null;
        }

        var trimmed = apiName.Trim();
        return trimmed switch
        {
            "SYNO.FileStation.CopyMove" or "SYNO.FileStation.Delete" or "SYNO.FileStation.Compress" or "SYNO.FileStation.Extract" => trimmed,
            _ when trimmed.Contains("CopyMove", StringComparison.OrdinalIgnoreCase) => "SYNO.FileStation.CopyMove",
            _ when trimmed.Contains("Delete", StringComparison.OrdinalIgnoreCase) => "SYNO.FileStation.Delete",
            _ when trimmed.Contains("Compress", StringComparison.OrdinalIgnoreCase) => "SYNO.FileStation.Compress",
            _ when trimmed.Contains("Extract", StringComparison.OrdinalIgnoreCase) => "SYNO.FileStation.Extract",
            _ => null,
        };
    }

    public async Task<MutationResult> ClearFinishedBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default)
    {
        if (taskIds is null || taskIds.Count == 0)
        {
            return new MutationResult(
                MutationResultStatus.ConfirmedFailure,
                "file.bg_clear_finished",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.FileStation.BackgroundTask", 3, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "clear_finished", 3, cap.RequestFormat,
            new Dictionary<string, string> { ["taskid"] = JsonSerializer.Serialize(taskIds) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.bg_clear_finished",
            true, true, new MutationResultCounts(taskIds.Count, 0, 0));
    }

    private static async Task<JsonElement> PollAsyncTaskToCompletionAsync(
        DsmApiClient client, NasProfile profile, ApiCapability cap, int version,
        string taskId, AuthSession session, CancellationToken ct, string taskIdKey = "taskid")
    {
        for (var attempt = 0; attempt < 240; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var status = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "status", version, cap.RequestFormat,
                new Dictionary<string, string> { [taskIdKey] = FormatStringParam(cap.RequestFormat, taskId) },
                session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct)
                .ConfigureAwait(false);

            if (ReadBool(status, "finished"))
            {
                return status;
            }

            await Task.Delay(500, ct).ConfigureAwait(false);
        }

        throw new AppErrorException(AppErrorCategory.Timeout, true, "ErrorTimeout");
    }

    internal static string FormatStringParam(DsmRequestFormat format, string value) =>
        format == DsmRequestFormat.Json ? JsonSerializer.Serialize(value) : value;

    private static bool ContainsRecycleSegment(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(static seg => string.Equals(seg, "#recycle", StringComparison.OrdinalIgnoreCase));

    private static string GetFileNameFromUnixPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    internal static IReadOnlyList<FileItem> ParseFileList(JsonElement container, string arrayPropertyName)
    {
        if (container.ValueKind != JsonValueKind.Object ||
            !container.TryGetProperty(arrayPropertyName, out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<FileItem>();
        foreach (var el in arr.EnumerateArray())
        {
            if (ParseFileItem(el) is { } parsed)
            {
                items.Add(parsed);
            }
        }

        return items;
    }

    internal static FileItem? ParseFileItem(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = ReadString(el, "name");
        var path = ReadString(el, "path");
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
        {
            return null;
        }

        var isDir = ReadBool(el, "isdir");
        string? realPath = null;
        long size = 0;
        string? fileType = null;
        string? mountType = null;
        FileOwnerInfo? owner = null;
        FileTimeInfo? time = null;
        FilePermissionSummary? perm = null;
        FileVolumeStatus? volumeStatus = null;

        if (el.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
        {
            realPath = ReadString(add, "real_path");
            size = ReadLong(add, "size");
            fileType = ReadString(add, "type");
            if (string.IsNullOrEmpty(fileType))
            {
                fileType = null;
            }

            var rawMount = ReadString(add, "mount_point_type");
            mountType = string.IsNullOrEmpty(rawMount) ? null : rawMount;

            if (add.TryGetProperty("owner", out var ownerEl) && ownerEl.ValueKind == JsonValueKind.Object)
            {
                owner = new FileOwnerInfo(
                    ReadString(ownerEl, "user") ?? string.Empty,
                    ReadString(ownerEl, "group") ?? string.Empty,
                    (int)ReadLong(ownerEl, "uid"),
                    (int)ReadLong(ownerEl, "gid"));
            }

            if (add.TryGetProperty("time", out var timeEl) && timeEl.ValueKind == JsonValueKind.Object)
            {
                time = new FileTimeInfo(
                    ReadLong(timeEl, "atime"),
                    ReadLong(timeEl, "mtime"),
                    ReadLong(timeEl, "ctime"),
                    ReadLong(timeEl, "crtime"));
            }

            if (add.TryGetProperty("perm", out var permEl) && permEl.ValueKind == JsonValueKind.Object)
            {
                FileAclFlags? aclFlags = null;
                if (permEl.TryGetProperty("acl", out var aclEl) && aclEl.ValueKind == JsonValueKind.Object)
                {
                    aclFlags = new FileAclFlags(
                        ReadBool(aclEl, "append"),
                        ReadBool(aclEl, "del"),
                        ReadBool(aclEl, "exec"),
                        ReadBool(aclEl, "read"),
                        ReadBool(aclEl, "write"));
                }

                var advDisableDownload = false;
                var advDisableList = false;
                var advDisableModify = false;
                if (permEl.TryGetProperty("adv_right", out var advEl) && advEl.ValueKind == JsonValueKind.Object)
                {
                    advDisableDownload = ReadBool(advEl, "disable_download");
                    advDisableList = ReadBool(advEl, "disable_list");
                    advDisableModify = ReadBool(advEl, "disable_modify");
                }

                perm = new FilePermissionSummary(
                    (int)ReadLong(permEl, "posix"),
                    ReadBool(permEl, "is_acl_mode"),
                    aclFlags,
                    advDisableDownload,
                    advDisableList,
                    advDisableModify);
            }

            if (add.TryGetProperty("volume_status", out var volEl) && volEl.ValueKind == JsonValueKind.Object)
            {
                var freeSpace = Math.Max(0, ReadLong(volEl, "freespace"));
                var totalSpace = Math.Max(0, ReadLong(volEl, "totalspace"));
                var isReadOnly = ReadBool(volEl, "readonly");
                volumeStatus = new FileVolumeStatus(freeSpace, totalSpace, isReadOnly);
            }
        }

        return new FileItem(name, path, isDir, realPath, size, fileType, mountType, owner, time, perm)
        {
            VolumeStatus = volumeStatus,
        };
    }

    internal static string? ReadString(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null,
        };
    }

    internal static IReadOnlyList<string> ReadStringArray(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(name, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var el in prop.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String && el.GetString() is { } s)
            {
                list.Add(s);
            }
        }

        return list;
    }

    internal static long ReadLong(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return 0;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetInt64(out var v) => v,
            JsonValueKind.Number when prop.TryGetDouble(out var d) => (long)d,
            JsonValueKind.String when long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
            _ => 0,
        };
    }

    internal static double ReadDouble(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return 0;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetDouble(out var d) => d,
            JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) => s,
            _ => 0,
        };
    }

    internal static bool ReadBool(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return false;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number when prop.TryGetInt32(out var n) => n != 0,
            JsonValueKind.String => prop.GetString() is "1" or "true" or "TRUE",
            _ => false,
        };
    }

    private sealed class OwnedResponseStream(Stream inner, HttpResponseMessage response, DsmApiClient client) : Stream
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
