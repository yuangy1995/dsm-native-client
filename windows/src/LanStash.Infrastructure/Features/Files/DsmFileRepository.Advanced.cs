using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Files;

public sealed partial class DsmFileRepository
{
    private static readonly HashSet<string> ValidArchiveFormats = new(StringComparer.OrdinalIgnoreCase) { "zip", "7z" };
    private static readonly HashSet<string> ValidCompressLevels = new(StringComparer.OrdinalIgnoreCase) { "store", "fastest", "moderate", "best" };
    private static readonly HashSet<string> ValidCompressModes = new(StringComparer.OrdinalIgnoreCase) { "add", "replace" };
    private static readonly HashSet<string> ValidShareAllowModes = new(StringComparer.Ordinal) { "admin", "everyone", "per_user" };
    private static readonly HashSet<string> ValidMountAllowModes = new(StringComparer.Ordinal) { "admin", "everyone" };
    private static readonly HashSet<string> ValidBandwidthEnableModes = new(StringComparer.Ordinal) { "bandwidth_disable", "bandwidth_enable", "bandwidth_schedule" };

    public async Task<IReadOnlyList<FileShareLinkItem>> ListShareLinksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Sharing", 3, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 3, cap.RequestFormat,
            new Dictionary<string, string> { ["offset"] = "0", ["limit"] = "500" },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<FileShareLinkItem>();
        if (data.TryGetProperty("links", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (ParseShareLink(item) is { } parsed)
                {
                    list.Add(parsed);
                }
            }
        }

        return list;
    }

    public Task<FileShareLinkItem?> CreateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, string? password = null, string? dateExpired = null,
        bool enableUpload = false, CancellationToken ct = default) =>
        CreateShareLinkAsync(
            profile,
            capabilities,
            session,
            new CreateShareLinkOptions(paths, password, dateExpired, EnableUpload: enableUpload),
            ct);

    public async Task<FileShareLinkItem?> CreateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        CreateShareLinkOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var cap = capabilities.Require("SYNO.FileStation.Sharing", 3, 3);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(options.Paths),
        };

        if (!string.IsNullOrEmpty(options.Password))
        {
            parameters["password"] = FormatStringParam(cap.RequestFormat, options.Password);
        }

        if (!string.IsNullOrEmpty(options.DateExpired))
        {
            parameters["date_expired"] = FormatStringParam(cap.RequestFormat, options.DateExpired);
        }

        if (!string.IsNullOrEmpty(options.DateAvailable))
        {
            parameters["date_available"] = FormatStringParam(cap.RequestFormat, options.DateAvailable);
        }

        if (options.ExpireTimes is { } expireTimes and >= 0 and <= 9999)
        {
            parameters["expire_times"] = expireTimes.ToString(CultureInfo.InvariantCulture);
        }

        if (options.EnableUpload)
        {
            parameters["enable_upload"] = "true";
        }

        if (options.IsFileRequest)
        {
            parameters["file_request"] = "true";
        }

        if (options.UploadLimitBytes is > 0)
        {
            parameters["limit_size"] = options.UploadLimitBytes.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(options.ProtectType))
        {
            parameters["protect_type"] = FormatStringParam(cap.RequestFormat, options.ProtectType);
            if (string.Equals(options.ProtectType, "user", StringComparison.Ordinal))
            {
                var users = options.ProtectUsers ?? [];
                var groups = options.ProtectGroups ?? [];
                parameters["protect_users"] = JsonSerializer.Serialize(users);
                parameters["protect_groups"] = JsonSerializer.Serialize(groups);
                parameters["new_protect_users"] = JsonSerializer.Serialize(users);
                parameters["new_protect_groups"] = JsonSerializer.Serialize(groups);
            }
        }

        if (options.RequestName is not null)
        {
            parameters["request_name"] = FormatStringParam(cap.RequestFormat, options.RequestName);
        }

        if (options.RequestInfo is not null)
        {
            parameters["request_info"] = FormatStringParam(cap.RequestFormat, options.RequestInfo);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 3, cap.RequestFormat, parameters,
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        if (data.TryGetProperty("links", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var itemErr = (int)ReadLong(item, "error");
                if (itemErr != 0)
                {
                    throw DsmErrorMapper.MapDsmCode(itemErr, DsmErrorContext.FileStation, Guid.NewGuid());
                }

                if (ParseShareLink(item) is { } parsed)
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    public async Task<MutationResult> UpdateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        UpdateShareLinkRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.LinkId))
        {
            return ValidationFailure("file.share_edit", "file.share.invalid_id");
        }

        if (request.PasswordIntent == SharePasswordIntent.Replace && string.IsNullOrEmpty(request.Password))
        {
            return ValidationFailure("file.share_edit", "file.share.empty_password");
        }

        if (request.ExpireTimes is < 0 or > 9999)
        {
            return ValidationFailure("file.share_edit", "file.share.invalid_expire_times");
        }

        if (string.Equals(request.ProtectType, "user", StringComparison.Ordinal) &&
            (request.ProtectUsers is null || request.ProtectUsers.Count == 0) &&
            (request.ProtectGroups is null || request.ProtectGroups.Count == 0))
        {
            // 具名分享不允许空成员静默降级为公开链接。
            return ValidationFailure("file.share_edit", "file.share.empty_principals");
        }

        var cap = capabilities.Require("SYNO.FileStation.Sharing", 3, 3);
        var parameters = new Dictionary<string, string>
        {
            ["id"] = JsonSerializer.Serialize(new[] { request.LinkId }),
        };

        switch (request.PasswordIntent)
        {
            case SharePasswordIntent.Replace:
                parameters["password"] = FormatStringParam(cap.RequestFormat, request.Password!);
                break;
            case SharePasswordIntent.Clear:
                parameters["password"] = FormatStringParam(cap.RequestFormat, string.Empty);
                break;
            case SharePasswordIntent.Keep:
                // 保留密码时严禁发送 password 字段。
                break;
        }

        if (request.DateExpiredIntent == ShareDateIntent.Clear)
        {
            parameters["date_expired"] = FormatStringParam(cap.RequestFormat, "0");
        }
        else if (request.DateExpiredIntent == ShareDateIntent.Set && !string.IsNullOrWhiteSpace(request.DateExpired))
        {
            parameters["date_expired"] = FormatStringParam(cap.RequestFormat, request.DateExpired);
        }

        if (request.DateAvailableIntent == ShareDateIntent.Clear)
        {
            parameters["date_available"] = FormatStringParam(cap.RequestFormat, "0");
        }
        else if (request.DateAvailableIntent == ShareDateIntent.Set && !string.IsNullOrWhiteSpace(request.DateAvailable))
        {
            parameters["date_available"] = FormatStringParam(cap.RequestFormat, request.DateAvailable);
        }

        if (request.ExpireTimes is { } expireTimes)
        {
            parameters["expire_times"] = expireTimes.ToString(CultureInfo.InvariantCulture);
        }

        if (request.EnableUpload is { } enableUpload)
        {
            parameters["enable_upload"] = enableUpload ? "true" : "false";
        }

        if (request.UploadLimitBytes is { } uploadLimit and >= 0)
        {
            parameters["limit_size"] = uploadLimit.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(request.ProtectType))
        {
            if (request.ProtectType is not ("none" or "password" or "user"))
            {
                return ValidationFailure("file.share_edit", "file.share.invalid_protect_type");
            }

            parameters["protect_type"] = FormatStringParam(cap.RequestFormat, request.ProtectType);
            if (request.ProtectType == "user")
            {
                var users = request.ProtectUsers ?? [];
                var groups = request.ProtectGroups ?? [];
                var prevUsers = request.PreviousProtectUsers ?? [];
                var prevGroups = request.PreviousProtectGroups ?? [];
                parameters["protect_users"] = JsonSerializer.Serialize(users);
                parameters["protect_groups"] = JsonSerializer.Serialize(groups);
                parameters["new_protect_users"] = JsonSerializer.Serialize(users.Except(prevUsers, StringComparer.Ordinal).ToArray());
                parameters["new_protect_groups"] = JsonSerializer.Serialize(groups.Except(prevGroups, StringComparer.Ordinal).ToArray());
            }
        }

        if (request.IsFileRequest)
        {
            parameters["file_request"] = "true";
        }

        if (request.RequestName is not null)
        {
            parameters["request_name"] = FormatStringParam(cap.RequestFormat, request.RequestName);
        }

        if (request.RequestInfo is not null)
        {
            parameters["request_info"] = FormatStringParam(cap.RequestFormat, request.RequestInfo);
        }

        using var client = clientFactory(profile);
        try
        {
            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "edit", 3, cap.RequestFormat, parameters,
                session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            return new MutationResult(
                MutationResultStatus.SubmittedButUnverified,
                "file.share_edit",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(0, 0, 1),
                MutationErrorCategory.Network,
                ex.SafeMessageKey);
        }

        return new MutationResult(
            MutationResultStatus.ConfirmedSuccess,
            "file.share_edit",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string linkId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Sharing", 3, 3);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 3, cap.RequestFormat,
            // 对齐 macOS 与 files.md：Sharing.delete v3 要求 id 为字符串数组。
            new Dictionary<string, string> { ["id"] = JsonSerializer.Serialize(new[] { linkId }) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.share_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public Task<MutationResult> CompressAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> sourcePaths, string destinationArchivePath,
        string format = "zip", string level = "moderate", string? password = null, CancellationToken ct = default) =>
        CompressAsync(
            profile,
            capabilities,
            session,
            new CompressOptions(sourcePaths, destinationArchivePath, format, level, Mode: "add", Password: password),
            ct);

    public async Task<MutationResult> CompressAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        CompressOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.SourcePaths.Count == 0 ||
            string.IsNullOrWhiteSpace(options.DestinationArchivePath) ||
            !ValidArchiveFormats.Contains(options.Format) ||
            !ValidCompressLevels.Contains(options.Level) ||
            !ValidCompressModes.Contains(options.Mode))
        {
            return ValidationFailure("file.compress", "file.compress.invalid_options");
        }

        var cap = capabilities.Require("SYNO.FileStation.Compress", 3, 3);
        var parameters = new Dictionary<string, string>
        {
            ["path"] = JsonSerializer.Serialize(options.SourcePaths),
            ["dest_file_path"] = FormatStringParam(cap.RequestFormat, options.DestinationArchivePath),
            ["level"] = FormatStringParam(cap.RequestFormat, options.Level.ToLowerInvariant()),
            ["mode"] = FormatStringParam(cap.RequestFormat, options.Mode.ToLowerInvariant()),
            ["format"] = FormatStringParam(cap.RequestFormat, options.Format.ToLowerInvariant()),
        };
        if (!string.IsNullOrEmpty(options.Password))
        {
            parameters["password"] = FormatStringParam(cap.RequestFormat, options.Password);
        }

        using var client = clientFactory(profile);
        var start = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 3, cap.RequestFormat, parameters,
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var taskId = ReadString(start, "taskid")
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");

        await PollAsyncTaskToCompletionAsync(client, profile, cap, 3, taskId, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.compress", true, true, new MutationResultCounts(1, 0, 0));
    }

    public Task<IReadOnlyList<ArchiveEntryItem>> ListArchiveEntriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string? password = null, CancellationToken ct = default) =>
        ListArchiveEntriesAsync(profile, capabilities, session, archivePath, password, codepage: null, itemId: null, ct: ct);

    public async Task<IReadOnlyList<ArchiveEntryItem>> ListArchiveEntriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string? password, string? codepage, int? itemId = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Extract", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["file_path"] = FormatStringParam(cap.RequestFormat, archivePath),
            ["offset"] = "0",
            ["limit"] = "500",
            ["sort_by"] = FormatStringParam(cap.RequestFormat, "name"),
            ["sort_direction"] = FormatStringParam(cap.RequestFormat, "asc"),
            ["item_id"] = (itemId ?? -1).ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(password))
        {
            parameters["password"] = FormatStringParam(cap.RequestFormat, password);
        }

        if (!string.IsNullOrWhiteSpace(codepage))
        {
            parameters["codepage"] = FormatStringParam(cap.RequestFormat, codepage.Trim());
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 2, cap.RequestFormat, parameters,
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<ArchiveEntryItem>();
        if (data.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var path = ReadString(item, "path") ?? ReadString(item, "name") ?? string.Empty;
                var name = ReadString(item, "name") ?? path;
                // 严格防路径逃逸校验：过滤包含 ..、绝对根路径、盘符或控制字符的条目。
                if (!IsSafeArchiveEntryPath(path) || !IsSafeArchiveEntryName(name))
                {
                    continue;
                }

                // 官方文档字段表为 itemid，示例为 item_id，解码须同时兼容。
                var parsedItemId = item.TryGetProperty("itemid", out _)
                    ? (int)ReadLong(item, "itemid")
                    : (int)ReadLong(item, "item_id");

                list.Add(new ArchiveEntryItem(
                    ItemId: parsedItemId,
                    Name: name,
                    Path: path,
                    IsDirectory: ReadBool(item, "is_dir"),
                    Size: ReadLong(item, "size")));
            }
        }

        return list;
    }

    public Task<MutationResult> ExtractArchiveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string destinationFolderPath,
        bool overwrite = false, bool createSubfolder = true,
        IReadOnlyList<int>? itemIds = null, string? password = null, CancellationToken ct = default) =>
        ExtractArchiveAsync(
            profile,
            capabilities,
            session,
            new ExtractArchiveOptions(
                archivePath,
                destinationFolderPath,
                Overwrite: overwrite,
                KeepDir: true,
                CreateSubfolder: createSubfolder,
                ItemIds: itemIds,
                Codepage: null,
                Password: password),
            ct);

    public async Task<MutationResult> ExtractArchiveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        ExtractArchiveOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.ArchivePath) || string.IsNullOrWhiteSpace(options.DestinationFolderPath))
        {
            return ValidationFailure("file.extract", "file.extract.invalid_path");
        }

        var cap = capabilities.Require("SYNO.FileStation.Extract", 2, 2);
        var parameters = new Dictionary<string, string>
        {
            ["file_path"] = FormatStringParam(cap.RequestFormat, options.ArchivePath),
            ["dest_folder_path"] = FormatStringParam(cap.RequestFormat, options.DestinationFolderPath),
            ["overwrite"] = options.Overwrite ? "true" : "false",
            ["keep_dir"] = options.KeepDir ? "true" : "false",
            ["create_subfolder"] = options.CreateSubfolder ? "true" : "false",
        };

        // 严格遵循 docs/api/reference/files.md：item_id 为逗号分隔字符串 "1,2,3"，非 JSON 数组。
        if (options.ItemIds is { Count: > 0 })
        {
            var joinedIds = string.Join(",", options.ItemIds.Select(static id => id.ToString(CultureInfo.InvariantCulture)));
            parameters["item_id"] = FormatStringParam(cap.RequestFormat, joinedIds);
        }

        if (!string.IsNullOrWhiteSpace(options.Codepage))
        {
            parameters["codepage"] = FormatStringParam(cap.RequestFormat, options.Codepage.Trim());
        }

        if (!string.IsNullOrEmpty(options.Password))
        {
            parameters["password"] = FormatStringParam(cap.RequestFormat, options.Password);
        }

        using var client = clientFactory(profile);
        var start = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 2, cap.RequestFormat, parameters,
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var taskId = ReadString(start, "taskid")
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");

        await PollAsyncTaskToCompletionAsync(client, profile, cap, 2, taskId, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.extract", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<FileAclSnapshot> ReadPermissionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string realPath, CancellationToken ct = default)
    {
        // 按 docs/api/reference/files.md 4.1：权限接口必须传物理路径 real_path
        if (string.IsNullOrWhiteSpace(realPath) || !realPath.StartsWith('/'))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest");
        }

        var ownerName = string.Empty;
        using var client = clientFactory(profile);
        if (capabilities.TryFind("SYNO.FileStation.Property.ACLOwner", out var ownerCap))
        {
            var ownerData = await client.SendJsonAsync(
                profile, ownerCap.Path, ownerCap.Name, "get", 1, ownerCap.RequestFormat,
                new Dictionary<string, string> { ["file"] = FormatStringParam(ownerCap.RequestFormat, realPath) },
                session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);
            ownerName = ReadString(ownerData, "name") ?? string.Empty;
        }

        var aclCap = capabilities.Require("SYNO.Core.ACL", 1, 1);
        var aclData = await client.SendJsonAsync(
            profile, aclCap.Path, aclCap.Name, "get", 1, aclCap.RequestFormat,
            new Dictionary<string, string>
            {
                ["file_path"] = FormatStringParam(aclCap.RequestFormat, realPath),
                ["type"] = FormatStringParam(aclCap.RequestFormat, "all"),
                ["include_noname_rules"] = "true",
            },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var entries = new List<FileAclEntry>();
        if (aclData.TryGetProperty("acl", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var rule in arr.EnumerateArray())
            {
                var perm = rule.TryGetProperty("permission", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
                entries.Add(new FileAclEntry(
                    OwnerName: ReadString(rule, "owner_name") ?? string.Empty,
                    OwnerType: ReadString(rule, "owner_type") ?? string.Empty,
                    PermissionType: ReadString(rule, "permission_type") ?? "allow",
                    CanRead: ReadBool(perm, "read_data"),
                    CanWrite: ReadBool(perm, "write_data"),
                    CanExecute: ReadBool(perm, "exe_file"),
                    CanDelete: ReadBool(perm, "delete"),
                    IsInherited: ReadLong(rule, "level") > 0));
            }
        }

        return new FileAclSnapshot(
            RealPath: realPath,
            OwnerName: ownerName,
            IsAcl: ReadBool(aclData, "is_acl"),
            IsInherited: ReadBool(aclData, "is_inherited"),
            AclEditable: ReadBool(aclData, "acl_editable"),
            CanChangePermission: ReadBool(aclData, "change_permission"),
            Entries: entries);
    }

    public async Task<AclSelfDeniedResult> CheckAclSelfDeniedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FilePermissionWriteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RealPath) || !request.RealPath.StartsWith('/'))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidRequest");
        }

        var aclCap = capabilities.Require("SYNO.Core.ACL", 1, 1);
        var parameters = BuildAclParameters(aclCap.RequestFormat, request);

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, aclCap.Path, aclCap.Name, "check_self_denied", 1, aclCap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var isDenied = ReadBool(data, "is_denied");
        return new AclSelfDeniedResult(isDenied, isDenied ? "Self-denial detected by SYNO.Core.ACL." : null);
    }

    public async Task<MutationResult> SetFilePermissionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FilePermissionWriteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RealPath) || !request.RealPath.StartsWith('/'))
        {
            return ValidationFailure("file.permissions_set", "file.permissions.invalid_real_path");
        }

        if (request.IsAclMode)
        {
            // 写前强制执行自我拒绝预检，防止管理员将自己锁出目录。
            var selfCheck = await CheckAclSelfDeniedAsync(profile, capabilities, session, request, ct)
                .ConfigureAwait(false);
            if (selfCheck.IsDenied)
            {
                return new MutationResult(
                    MutationResultStatus.PermissionDenied,
                    "file.permissions_set",
                    submitted: false,
                    requiresRefresh: false,
                    new MutationResultCounts(0, 1, 0),
                    MutationErrorCategory.Permission,
                    diagnosticTag: "file.acl.self_denied");
            }

            var aclCap = capabilities.Require("SYNO.Core.ACL", 1, 1);
            var parameters = BuildAclParameters(aclCap.RequestFormat, request);

            using var client = clientFactory(profile);
            try
            {
                var response = await client.SendJsonAsync(
                    profile, aclCap.Path, aclCap.Name, "set", 1, aclCap.RequestFormat,
                    parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

                var taskId = ReadString(response, "task_id");
                if (!string.IsNullOrEmpty(taskId) && !ReadBool(response, "finished"))
                {
                    await PollAsyncTaskToCompletionAsync(client, profile, aclCap, 1, taskId, session, ct, taskIdKey: "task_id")
                        .ConfigureAwait(false);
                }
            }
            catch (AppErrorException ex) when (ex.IsRetryable)
            {
                return new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "file.permissions_set",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    MutationErrorCategory.Network,
                    ex.SafeMessageKey);
            }

            // 回读核对 ACL 权限快照。
            try
            {
                var updated = await ReadPermissionsAsync(profile, capabilities, session, request.RealPath, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(request.OwnerName) &&
                    !string.IsNullOrEmpty(updated.OwnerName) &&
                    !string.Equals(updated.OwnerName, request.OwnerName, StringComparison.Ordinal))
                {
                    return new MutationResult(
                        MutationResultStatus.SubmittedButUnverified,
                        "file.permissions_set",
                        submitted: true,
                        requiresRefresh: true,
                        new MutationResultCounts(0, 0, 1),
                        diagnosticTag: "file.acl.owner_mismatch");
                }
            }
            catch (AppErrorException ex) when (ex.IsRetryable)
            {
                return new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "file.permissions_set",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    MutationErrorCategory.Network,
                    ex.SafeMessageKey);
            }

            return new MutationResult(
                MutationResultStatus.ConfirmedSuccess,
                "file.permissions_set",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(1, 0, 0));
        }
        else
        {
            // POSIX 模式通过 SYNO.FileStation.Property set v1 提交。
            if (request.PosixMode is null && request.OwnerName is null && request.GroupName is null)
            {
                return ValidationFailure("file.permissions_set", "file.posix.no_changes");
            }

            if (request.PosixMode is not null && !IsValidPosixMode(request.PosixMode))
            {
                return ValidationFailure("file.permissions_set", "file.posix.invalid_mode");
            }

            var propCap = capabilities.Require("SYNO.FileStation.Property", 1, 1);
            var virtualPath = string.IsNullOrWhiteSpace(request.VirtualPath) ? request.RealPath : request.VirtualPath;
            var parentDir = request.IsDirectory ? virtualPath : GetParentUnixPath(virtualPath);
            var parameters = new Dictionary<string, string>
            {
                ["files"] = JsonSerializer.Serialize(new[] { request.RealPath }),
                ["dir_paths"] = JsonSerializer.Serialize(new[] { parentDir }),
                ["mode"] = FormatStringParam(propCap.RequestFormat, request.PosixMode ?? "-1"),
                ["posix_mode_recur"] = (request.Recursive && request.PosixMode is not null) ? "true" : "false",
                ["posix_owner_recur"] = (request.Recursive && (request.OwnerName is not null || request.GroupName is not null)) ? "true" : "false",
            };

            if (!string.IsNullOrWhiteSpace(request.OwnerName))
            {
                parameters["owner"] = FormatStringParam(propCap.RequestFormat, request.OwnerName);
            }

            if (!string.IsNullOrWhiteSpace(request.GroupName))
            {
                parameters["group"] = FormatStringParam(propCap.RequestFormat, request.GroupName);
            }

            using var client = clientFactory(profile);
            try
            {
                var response = await client.SendJsonAsync(
                    profile, propCap.Path, propCap.Name, "set", 1, propCap.RequestFormat,
                    parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

                var taskId = ReadString(response, "taskid");
                if (!string.IsNullOrEmpty(taskId) && !ReadBool(response, "finished"))
                {
                    await PollAsyncTaskToCompletionAsync(client, profile, propCap, 1, taskId, session, ct, taskIdKey: "taskid")
                        .ConfigureAwait(false);
                }
            }
            catch (AppErrorException ex) when (ex.IsRetryable)
            {
                return new MutationResult(
                    MutationResultStatus.SubmittedButUnverified,
                    "file.permissions_set",
                    submitted: true,
                    requiresRefresh: true,
                    new MutationResultCounts(0, 0, 1),
                    MutationErrorCategory.Network,
                    ex.SafeMessageKey);
            }

            // 回读核对 POSIX 变更（提供虚拟路径且具备 List v2 能力时执行）。
            if (!string.IsNullOrWhiteSpace(request.VirtualPath) && capabilities.TryFind("SYNO.FileStation.List", out var listCap) && listCap.SupportsVersion(2))
            {
                try
                {
                    var info = await GetInfoAsync(profile, capabilities, session, [request.VirtualPath], ct).ConfigureAwait(false);
                    var current = info.FirstOrDefault();
                    if (current?.Permission is not null &&
                        request.PosixMode is not null &&
                        int.TryParse(request.PosixMode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expectedPosix) &&
                        current.Permission.PosixMode != expectedPosix)
                    {
                        return new MutationResult(
                            MutationResultStatus.SubmittedButUnverified,
                            "file.permissions_set",
                            submitted: true,
                            requiresRefresh: true,
                            new MutationResultCounts(0, 0, 1),
                            diagnosticTag: "file.posix.verify_mismatch");
                    }
                }
                catch (AppErrorException ex) when (ex.IsRetryable)
                {
                    return new MutationResult(
                        MutationResultStatus.SubmittedButUnverified,
                        "file.permissions_set",
                        submitted: true,
                        requiresRefresh: true,
                        new MutationResultCounts(0, 0, 1),
                        MutationErrorCategory.Network,
                        ex.SafeMessageKey);
                }
            }

            return new MutationResult(
                MutationResultStatus.ConfirmedSuccess,
                "file.permissions_set",
                submitted: true,
                requiresRefresh: true,
                new MutationResultCounts(1, 0, 0));
        }
    }

    public async Task<IReadOnlyList<FileItem>> ListVirtualFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string type, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.VirtualFolder", 2, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["type"] = FormatStringParam(cap.RequestFormat, type),
                ["offset"] = "0",
                ["limit"] = "200",
                ["additional"] = ShareAdditional,
            },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return ParseFileList(data, "folders");
    }

    public async Task<MountListSnapshot> ListMountsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Mount.List", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            session: session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var enableIso = false;
        var enableRemote = false;
        if (data.TryGetProperty("mountConfig", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
        {
            enableIso = ReadBool(cfg, "enable_iso_mount");
            enableRemote = ReadBool(cfg, "enable_remote_mount");
        }

        var remoteMounts = ParseMountEntries(data, "remoteList", isIso: false);
        var isoMounts = ParseMountEntries(data, "isoList", isIso: true);
        return new MountListSnapshot(enableIso, enableRemote, remoteMounts, isoMounts);
    }

    public async Task<MutationResult> MountRemoteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        RemoteMountRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsValidMountPoint(request.MountPoint) ||
            !TryBuildRemoteSource(request.Server, request.RemotePath, request.Protocol, out var normalizedProtocol, out var serverSource))
        {
            return ValidationFailure("file.mount_remote", "file.mount.invalid_request");
        }

        var cap = capabilities.Require("SYNO.FileStation.Mount", 1, 1);
        var parameters = new Dictionary<string, string>
        {
            ["mount_type"] = FormatStringParam(cap.RequestFormat, normalizedProtocol),
            ["server_ip"] = FormatStringParam(cap.RequestFormat, serverSource),
            ["mount_point"] = FormatStringParam(cap.RequestFormat, request.MountPoint),
            ["user_set"] = "true",
            ["auto_mount"] = request.AutoMount ? "true" : "false",
        };

        if (normalizedProtocol == "CIFS")
        {
            var account = string.IsNullOrWhiteSpace(request.Domain)
                ? request.Account ?? string.Empty
                : $"{request.Domain}\\{request.Account}";
            parameters["account"] = FormatStringParam(cap.RequestFormat, account);
            parameters["passwd"] = FormatStringParam(cap.RequestFormat, request.Password ?? string.Empty);
        }
        else
        {
            var nfsVer = request.NfsVersion is "3" or "4" ? request.NfsVersion : "3";
            var transport = string.Equals(request.NfsTransport, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
            if (nfsVer == "4" && transport != "tcp")
            {
                return ValidationFailure("file.mount_remote", "file.mount.nfs4_requires_tcp");
            }

            parameters["nfs_version"] = FormatStringParam(cap.RequestFormat, nfsVer);
            parameters["protocol"] = FormatStringParam(cap.RequestFormat, transport);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "mount_remote", 1, cap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.mount_remote", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> UnmountRemoteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string mountPoint, CancellationToken ct = default)
    {
        if (!IsValidMountPoint(mountPoint))
        {
            return ValidationFailure("file.unmount_remote", "file.mount.invalid_mount_point");
        }

        var cap = capabilities.Require("SYNO.FileStation.Mount.List", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "unmount", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["mount_point"] = JsonSerializer.Serialize(new[] { mountPoint }) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.unmount_remote", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> MountIsoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string isoPath, string mountPoint, bool autoMount = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(isoPath) ||
            !isoPath.StartsWith('/') ||
            !isoPath.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ||
            !IsValidMountPoint(mountPoint))
        {
            return ValidationFailure("file.mount_iso", "file.iso.invalid_request");
        }

        var cap = capabilities.Require("SYNO.FileStation.Mount", 1, 1);
        var parameters = new Dictionary<string, string>
        {
            ["source"] = FormatStringParam(cap.RequestFormat, isoPath),
            ["mount_point"] = FormatStringParam(cap.RequestFormat, mountPoint),
            ["auto_mount"] = autoMount ? "true" : "false",
            ["user_set"] = "true",
        };

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "mount_iso", 1, cap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.mount_iso", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> UnmountIsoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string mountPoint, CancellationToken ct = default)
    {
        if (!IsValidMountPoint(mountPoint))
        {
            return ValidationFailure("file.unmount_iso", "file.iso.invalid_mount_point");
        }

        var cap = capabilities.Require("SYNO.FileStation.Mount.List", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "unmount", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["mount_point"] = JsonSerializer.Serialize(new[] { mountPoint }) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.unmount_iso", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<VfsProtocolItem>> ListVfsProtocolsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.VFS.Protocol", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            session: session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<VfsProtocolItem>();
        if (data.TryGetProperty("protocols", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new VfsProtocolItem(
                    ReadString(item, "protocol") ?? string.Empty,
                    ReadString(item, "name") ?? string.Empty,
                    (int)ReadLong(item, "default_port"),
                    ReadBool(item, "has_server")));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<VfsProfileItem>> ListVfsProfilesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.VFS.Profile", 1, 1);
        using var client = clientFactory(profile);
        // 对齐 macOS：DSM 7.2.1 省略 protocol="all" 时 VFS.Profile.list 会持续挂起直至超时。
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["protocol"] = FormatStringParam(cap.RequestFormat, "all"),
            },
            session: session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<VfsProfileItem>();
        if (data.TryGetProperty("profiles", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new VfsProfileItem(
                    Id: ReadString(item, "id") ?? string.Empty,
                    Protocol: ReadString(item, "protocol") ?? string.Empty,
                    ProtocolName: ReadString(item, "protocol_name") ?? string.Empty,
                    Hostname: ReadString(item, "hostname") ?? string.Empty,
                    Port: (int)ReadLong(item, "port"),
                    Alias: ReadString(item, "alias") ?? string.Empty,
                    Account: ReadString(item, "account") ?? string.Empty,
                    Uri: ReadString(item, "uri") ?? string.Empty,
                    ConnectStatus: (int)ReadLong(item, "connect_status")));
            }
        }

        return list;
    }

    public async Task<MutationResult> ConnectVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string profileId, bool force = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return ValidationFailure("file.vfs_connect", "file.vfs.invalid_profile_id");
        }

        var cap = capabilities.Require("SYNO.FileStation.VFS.Connection", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["profile_id"] = FormatStringParam(cap.RequestFormat, profileId),
                ["force"] = force ? "true" : "false",
            },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.vfs_connect", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DisconnectVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string connectionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return ValidationFailure("file.vfs_disconnect", "file.vfs.invalid_connection_id");
        }

        var cap = capabilities.Require("SYNO.FileStation.VFS.Connection", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["id"] = FormatStringParam(cap.RequestFormat, connectionId) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.vfs_disconnect", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> CreateVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VfsProfileCreateRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Protocol) ||
            string.IsNullOrWhiteSpace(request.Hostname) ||
            request.Port is < 1 or > 65535)
        {
            return ValidationFailure("file.vfs_create_profile", "file.vfs.invalid_profile");
        }

        var cap = capabilities.Require("SYNO.FileStation.VFS.Profile", 1, 1);
        var normalizedUriPath = request.Protocol.Equals("dav", StringComparison.OrdinalIgnoreCase) ||
                                request.Protocol.Equals("davs", StringComparison.OrdinalIgnoreCase)
            ? (request.UriPath ?? string.Empty).TrimStart('/')
            : (request.UriPath ?? string.Empty);
        var parameters = new Dictionary<string, string>
        {
            ["protocol"] = FormatStringParam(cap.RequestFormat, request.Protocol),
            ["hostname"] = FormatStringParam(cap.RequestFormat, request.Hostname),
            ["port"] = request.Port.ToString(CultureInfo.InvariantCulture),
            ["alias"] = FormatStringParam(cap.RequestFormat, request.Alias),
            ["account"] = FormatStringParam(cap.RequestFormat, request.Account),
            ["codepage"] = FormatStringParam(cap.RequestFormat, request.Codepage),
            ["uri_path"] = FormatStringParam(cap.RequestFormat, normalizedUriPath),
            ["max_connection"] = request.UsesOneConnection ? "1" : "0",
        };

        if (request.Password is not null)
        {
            parameters["password"] = FormatStringParam(cap.RequestFormat, request.Password);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.vfs_create_profile", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string profileId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return ValidationFailure("file.vfs_delete_profile", "file.vfs.invalid_profile_id");
        }

        var cap = capabilities.Require("SYNO.FileStation.VFS.Profile", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["id"] = FormatStringParam(cap.RequestFormat, profileId) },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.vfs_delete_profile", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<FileStationSettingsSnapshot> ReadSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.FileStation.Settings", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            session: session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var bwPolicy = ReadString(data, "bandwidth_enable");
        var bwEnabled = bwPolicy is "bandwidth_enable" or "bandwidth_schedule" || ReadBool(data, "bandwidth_enable");

        var sharingMode = ReadString(data, "sharing_allow");
        var sharingAllowed = sharingMode is "admin" or "everyone" or "per_user" || ReadBool(data, "sharing_allow");

        var reqMode = ReadString(data, "file_request_allow");
        var reqAllowed = reqMode is "admin" or "everyone" or "per_user" || ReadBool(data, "file_request_allow");

        return new FileStationSettingsSnapshot(
            BandwidthEnable: bwEnabled,
            SharingAllow: sharingAllowed,
            FileRequestAllow: reqAllowed,
            TransferLogEnable: ReadBool(data, "transfer_log_enable"),
            UseUnixDefaultPerm: ReadBool(data, "use_unix_default_perm"),
            BandwidthPolicy: bwPolicy,
            SchedulePlan: ReadString(data, "schedule_plan"),
            SharingAllowMode: sharingMode,
            FileRequestAllowMode: reqMode,
            RemoteMountAllowMode: ReadString(data, "rf_allow"),
            VirtualDriveAllowMode: ReadString(data, "vd_allow"),
            EnableListUserGroup: ReadBool(data, "enable_list_usergrp"),
            EnableSharingCustomSetting: ReadBool(data, "enable_sharing_custom_setting"),
            SharingDefaultLimit: (int)ReadLong(data, "sharing_default_limit"));
    }

    public async Task<MutationResult> UpdateFileStationSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileStationSettingsUpdate update, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var cap = capabilities.Require("SYNO.FileStation.Settings", 1, 1);
        var parameters = new Dictionary<string, string>();

        if (update.TransferLogEnable is { } transferLog)
        {
            parameters["transfer_log_enable"] = transferLog ? "true" : "false";
        }

        if (update.UseUnixDefaultPerm is { } useUnix)
        {
            parameters["use_unix_default_perm"] = useUnix ? "true" : "false";
        }

        if (update.EnableListUserGroup is { } listUserGrp)
        {
            parameters["enable_list_usergrp"] = listUserGrp ? "true" : "false";
        }

        if (update.SharingAllowMode is not null)
        {
            if (!ValidShareAllowModes.Contains(update.SharingAllowMode))
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_sharing_allow");
            }

            parameters["sharing_allow"] = FormatStringParam(cap.RequestFormat, update.SharingAllowMode);
        }

        if (update.FileRequestAllowMode is not null)
        {
            if (!ValidShareAllowModes.Contains(update.FileRequestAllowMode))
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_file_request_allow");
            }

            parameters["file_request_allow"] = FormatStringParam(cap.RequestFormat, update.FileRequestAllowMode);
        }

        if (update.RemoteMountAllowMode is not null)
        {
            if (!ValidMountAllowModes.Contains(update.RemoteMountAllowMode))
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_rf_allow");
            }

            parameters["rf_allow"] = FormatStringParam(cap.RequestFormat, update.RemoteMountAllowMode);
        }

        if (update.VirtualDriveAllowMode is not null)
        {
            if (!ValidMountAllowModes.Contains(update.VirtualDriveAllowMode))
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_vd_allow");
            }

            parameters["vd_allow"] = FormatStringParam(cap.RequestFormat, update.VirtualDriveAllowMode);
        }

        if (update.BandwidthPolicy is not null)
        {
            if (!ValidBandwidthEnableModes.Contains(update.BandwidthPolicy))
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_bandwidth_policy");
            }

            parameters["bandwidth_enable"] = FormatStringParam(cap.RequestFormat, update.BandwidthPolicy);
        }

        if (update.SchedulePlan is not null)
        {
            parameters["schedule_plan"] = FormatStringParam(cap.RequestFormat, update.SchedulePlan);
        }

        if (update.EnableSharingCustomSetting is { } customSharing)
        {
            parameters["enable_sharing_custom_setting"] = FormatStringParam(cap.RequestFormat, customSharing ? "true" : "false");
        }

        if (update.SharingDefaultLimit is { } defaultLimit)
        {
            if (defaultLimit < 0)
            {
                return ValidationFailure("file.settings_update", "file.settings.invalid_default_limit");
            }

            parameters["sharing_default_limit"] = defaultLimit.ToString(CultureInfo.InvariantCulture);
        }

        if (parameters.Count == 0)
        {
            return ValidationFailure("file.settings_update", "file.settings.no_changes");
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.settings_update", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<BandwidthRuleItem>> ListBandwidthRulesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string ownerType = "local_user", int offset = 0, int limit = 500, CancellationToken ct = default)
    {
        // 严格按 docs/api/reference/files.md 4.4：读方法必须为 list（非 get），且 protocol 必须为首字母大写的 "FileStation"。
        var cap = capabilities.Require("SYNO.Core.BandwidthControl", 1, 1);
        var parameters = new Dictionary<string, string>
        {
            ["protocol"] = FormatStringParam(cap.RequestFormat, "FileStation"),
            ["owner_type"] = FormatStringParam(cap.RequestFormat, ownerType),
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            parameters, session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        var result = new List<BandwidthRuleItem>();
        if (data.TryGetProperty("bandwidths", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var rawPolicy = ReadString(item, "policy") ?? string.Empty;
                // 严禁将 notexist 归并为 disabled。
                var policy = rawPolicy switch
                {
                    "notexist" => BandwidthPolicyKind.NotExist,
                    "disabled" => BandwidthPolicyKind.Disabled,
                    "enabled" => BandwidthPolicyKind.Enabled,
                    "scheduled" => BandwidthPolicyKind.Scheduled,
                    _ => throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse"),
                };

                result.Add(new BandwidthRuleItem(
                    Name: ReadString(item, "name") ?? string.Empty,
                    OwnerType: ReadString(item, "owner_type") ?? ownerType,
                    Protocol: ReadString(item, "protocol") ?? "FileStation",
                    Policy: policy,
                    SchedulePlan: ReadString(item, "schedule_plan") ?? string.Empty,
                    UploadLimit1: ReadLong(item, "upload_limit_1"),
                    DownloadLimit1: ReadLong(item, "download_limit_1"),
                    UploadLimit2: ReadLong(item, "upload_limit_2"),
                    DownloadLimit2: ReadLong(item, "download_limit_2"),
                    UploadResult: ReadLong(item, "upload_result"),
                    DownloadResult: ReadLong(item, "download_result")));
            }
        }

        return result;
    }

    public async Task<MutationResult> UpdateBandwidthRuleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        BandwidthRuleUpdate update, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        // 严格禁止将未配置标记 notexist 回写至 NAS。
        if (string.IsNullOrWhiteSpace(update.Name) ||
            string.IsNullOrWhiteSpace(update.OwnerType) ||
            update.Policy == BandwidthPolicyKind.NotExist)
        {
            return ValidationFailure("file.bandwidth_update", "file.bandwidth.invalid_policy");
        }

        var policyText = update.Policy switch
        {
            BandwidthPolicyKind.Disabled => "disabled",
            BandwidthPolicyKind.Enabled => "enabled",
            BandwidthPolicyKind.Scheduled => "scheduled",
            _ => throw new ArgumentOutOfRangeException(nameof(update)),
        };

        var cap = capabilities.Require("SYNO.Core.BandwidthControl", 1, 1);
        var payload = new JsonArray(new JsonObject
        {
            ["name"] = update.Name,
            ["protocol"] = "FileStation",
            ["owner_type"] = update.OwnerType,
            ["policy"] = policyText,
            ["schedule_plan"] = update.SchedulePlan ?? string.Empty,
            ["upload_limit_1"] = update.UploadLimit1,
            ["download_limit_1"] = update.DownloadLimit1,
            ["upload_limit_2"] = update.UploadLimit2,
            ["download_limit_2"] = update.DownloadLimit2,
        });

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["bandwidths"] = payload.ToJsonString() },
            session, errorContext: DsmErrorContext.FileStation, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "file.bandwidth_update", true, true, new MutationResultCounts(1, 0, 0));
    }

    internal static FileShareLinkItem? ParseShareLink(JsonElement item)
    {
        var id = ReadString(item, "id");
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        var projectName = ReadString(item, "project_name");
        return new FileShareLinkItem(
            Id: id,
            Name: ReadString(item, "name") ?? string.Empty,
            Path: ReadString(item, "path") ?? string.Empty,
            Url: ReadString(item, "url") ?? string.Empty,
            IsFolder: ReadBool(item, "isFolder"),
            HasPassword: ReadBool(item, "has_password"),
            DateExpired: ReadString(item, "date_expired"),
            DateAvailable: ReadString(item, "date_available"),
            ExpireTimes: (int)ReadLong(item, "expire_times"),
            EnableUpload: ReadBool(item, "enable_upload"),
            LinkOwner: ReadString(item, "link_owner"),
            ProtectType: ReadString(item, "protect_type"),
            ProtectUsers: ReadStringArray(item, "protect_users"),
            ProtectGroups: ReadStringArray(item, "protect_groups"),
            UploadLimitBytes: ReadLong(item, "limit_size"),
            RequestName: ReadString(item, "request_name"),
            RequestInfo: ReadString(item, "request_info"),
            Status: ReadString(item, "status"),
            IsFileRequest: string.Equals(projectName, "SYNO.SDS.App.SharingUpload.Application", StringComparison.Ordinal));
    }

    internal static bool IsSafeArchiveEntryPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.Any(char.IsControl))
        {
            return false;
        }

        if (path.StartsWith('/') || path.StartsWith('\\'))
        {
            return false;
        }

        // 禁止 Windows 盘符路径（如 C:\... 或 C:/...）。
        if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
        {
            return false;
        }

        var segments = path.Split(['/', '\\'], StringSplitOptions.None);
        return !segments.Any(static s => s == "..");
    }

    private static bool IsSafeArchiveEntryName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        !name.Any(char.IsControl) &&
        !name.Contains("..", StringComparison.Ordinal);

    private static Dictionary<string, string> BuildAclParameters(DsmRequestFormat format, FilePermissionWriteRequest request)
    {
        var rulesArray = new JsonArray();
        if (request.ExplicitRules is not null)
        {
            foreach (var rule in request.ExplicitRules)
            {
                rulesArray.Add(new JsonObject
                {
                    ["owner_type"] = rule.OwnerType,
                    ["owner_name"] = rule.OwnerName,
                    ["permission_type"] = rule.PermissionType,
                    ["permission"] = new JsonObject
                    {
                        ["read_data"] = rule.Rights.ReadData,
                        ["write_data"] = rule.Rights.WriteData,
                        ["exe_file"] = rule.Rights.ExecuteFile,
                        ["append_data"] = rule.Rights.AppendData,
                        ["delete"] = rule.Rights.Delete,
                        ["delete_sub"] = rule.Rights.DeleteSub,
                        ["read_attr"] = rule.Rights.ReadAttr,
                        ["write_attr"] = rule.Rights.WriteAttr,
                        ["read_ext_attr"] = rule.Rights.ReadExtAttr,
                        ["write_ext_attr"] = rule.Rights.WriteExtAttr,
                        ["read_perm"] = rule.Rights.ReadPerm,
                        ["change_perm"] = rule.Rights.ChangePerm,
                        ["take_ownership"] = rule.Rights.TakeOwnership,
                    },
                    ["inherit"] = new JsonObject
                    {
                        ["child_files"] = rule.Inheritance.ChildFiles,
                        ["child_folders"] = rule.Inheritance.ChildFolders,
                        ["this_folder"] = rule.Inheritance.ThisFolder,
                        ["all_descendants"] = rule.Inheritance.AllDescendants,
                    },
                });
            }
        }

        var hasRulesChange = request.ExplicitRules is not null;
        var parameters = new Dictionary<string, string>
        {
            ["file_path"] = FormatStringParam(format, request.RealPath),
            ["change_acl"] = hasRulesChange ? "true" : "false",
            ["rules"] = rulesArray.ToJsonString(),
            ["inherited"] = request.IsInherited ? "true" : "false",
            ["acl_recur"] = (request.Recursive && hasRulesChange) ? "true" : "false",
        };

        if (!string.IsNullOrWhiteSpace(request.OwnerName))
        {
            parameters["change_acl_owner"] = "true";
            parameters["acl_owner_type"] = FormatStringParam(format, string.IsNullOrWhiteSpace(request.OwnerType) ? "user" : request.OwnerType);
            parameters["acl_owner"] = FormatStringParam(format, request.OwnerName);
            parameters["acl_owner_recur"] = request.Recursive ? "true" : "false";
        }

        return parameters;
    }

    private static IReadOnlyList<RemoteMountEntry> ParseMountEntries(JsonElement data, string propertyName, bool isIso)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty(propertyName, out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<RemoteMountEntry>();
        foreach (var item in arr.EnumerateArray())
        {
            var mountPoint = ReadString(item, "mount_point") ?? ReadString(item, "path");
            if (string.IsNullOrEmpty(mountPoint))
            {
                continue;
            }

            result.Add(new RemoteMountEntry(
                MountPoint: mountPoint,
                SourcePath: ReadString(item, "server_ip") ?? ReadString(item, "source") ?? string.Empty,
                ProtocolType: ReadString(item, "mount_type") ?? (isIso ? "ISO" : "CIFS"),
                AutoMount: ReadBool(item, "auto_mount"),
                IsIso: isIso));
        }

        return result;
    }

    private static bool IsValidMountPoint(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path.Length <= 4096 &&
        path.StartsWith('/') &&
        path != "/" &&
        !path.EndsWith('/') &&
        !path.Contains("//", StringComparison.Ordinal) &&
        !path.Contains('\\') &&
        !path.Any(char.IsControl) &&
        !path.Split('/').Any(static seg => seg is "." or "..");

    private static bool TryBuildRemoteSource(
        string server, string remotePath, string protocol,
        out string normalizedProtocol, out string source)
    {
        normalizedProtocol = string.Empty;
        source = string.Empty;

        if (string.Equals(protocol, "cifs", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(protocol, "smb", StringComparison.OrdinalIgnoreCase))
        {
            normalizedProtocol = "CIFS";
        }
        else if (string.Equals(protocol, "nfs", StringComparison.OrdinalIgnoreCase))
        {
            normalizedProtocol = "NFS";
        }
        else
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(server) ||
            server.Length > 256 ||
            server.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)) ||
            server.IndexOfAny(['/', '\\', '@', '?', '#']) >= 0 ||
            Uri.CheckHostName(server) == UriHostNameType.Unknown ||
            string.Equals(server, "localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(server.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(remotePath) || remotePath.Length > 4096 || remotePath.Any(char.IsControl))
        {
            return false;
        }

        var cleanPath = normalizedProtocol == "CIFS" ? remotePath.Replace('\\', '/') : remotePath;
        cleanPath = cleanPath.TrimStart('/');
        if (cleanPath.Length == 0 ||
            cleanPath.Contains("//", StringComparison.Ordinal) ||
            cleanPath.Contains('\\') ||
            cleanPath.Split('/').Any(static seg => seg is "." or ".."))
        {
            return false;
        }

        source = normalizedProtocol == "CIFS" ? $"//{server}/{cleanPath}" : $"{server}:/{cleanPath}";
        return true;
    }

    private static bool IsValidPosixMode(string mode) =>
        mode.Length == 3 && mode.All(static c => c is >= '0' and <= '7');

    private static string GetParentUnixPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        return idx <= 0 ? "/" : trimmed[..idx];
    }

    private static MutationResult ValidationFailure(string operation, string diagnosticTag) =>
        new(MutationResultStatus.ConfirmedFailure, operation, submitted: false, requiresRefresh: false,
            new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation, diagnosticTag: diagnosticTag);
}
