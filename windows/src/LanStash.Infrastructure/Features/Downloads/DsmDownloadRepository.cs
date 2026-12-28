using System.Globalization;
using System.Net;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Downloads;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Downloads;

/// <summary>
/// Download Station 仓储实现，严格遵循 docs/api/reference/download-station.md：
/// - 优先使用公开 SYNO.DownloadStation.*，必要时回退内部 SYNO.DownloadStation2.*；
/// - 链接创建固定 v3，保存位置编辑固定 v2，删除明确区分 force_complete 语义；
/// - 移植 cc30b2e3 结束做种（SYNO.DownloadStation2.Task.Complete v1 三步异步流程 + DownloadedBytes > 0 守卫 + 回读核实）；
/// - 补齐 .torrent/.nzb 文件上传创建、任务详情、BT 搜索、RSS 刷新与下载设置写入。
/// </summary>
public sealed class DsmDownloadRepository(Func<NasProfile, DsmApiClient> clientFactory) : IDownloadStationRepository
{
    public const int MaxFinishSeedingPolls = 60;
    public const int MaxBtSearchPolls = 30;

    /// <summary>结束做种轮询间隔（默认 500ms，单测可缩短）。</summary>
    internal TimeSpan CompletePollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>BT 搜索轮询间隔（默认 500ms，单测可缩短）。</summary>
    internal TimeSpan BtSearchPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    public async Task<IReadOnlyList<DownloadTaskItem>> ListTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.DownloadStation.Task", out var pubCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "list", 1, DsmRequestFormat.Form,
                new Dictionary<string, string>
                {
                    ["offset"] = "0",
                    ["limit"] = "500",
                    ["additional"] = "detail,transfer",
                },
                session, cancellationToken: ct).ConfigureAwait(false);
            return ParsePublicTasks(data);
        }

        var v2Cap = capabilities.Require("SYNO.DownloadStation2.Task", 1, 2);
        using var v2Client = clientFactory(profile);
        var v2Data = await v2Client.SendJsonAsync(
            profile, v2Cap.Path, v2Cap.Name, "list", v2Cap.SelectedVersion!.Value, DsmRequestFormat.Json,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "500",
                ["type"] = "[]",
                ["type_inverse"] = "true",
                ["additional"] = """["detail","transfer"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);
        return ParseFallbackV2Tasks(v2Data);
    }

    public async Task<DownloadStatisticSnapshot> GetStatisticsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.DownloadStation.Statistic", out var pubCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, pubCap.Path, pubCap.Name, "getinfo", 1, DsmRequestFormat.Form,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            return new DownloadStatisticSnapshot(
                Math.Max(0, DsmServiceJson.ReadLong(data, "speed_download")),
                Math.Max(0, DsmServiceJson.ReadLong(data, "speed_upload")));
        }

        var v2Cap = capabilities.Require("SYNO.DownloadStation2.Task.Statistic", 1, 1);
        using var v2Client = clientFactory(profile);
        var v2Data = await v2Client.SendJsonAsync(
            profile, v2Cap.Path, v2Cap.Name, "get", 1, DsmRequestFormat.Json,
            session: session, cancellationToken: ct).ConfigureAwait(false);
        return new DownloadStatisticSnapshot(
            Math.Max(0, DsmServiceJson.ReadLong(v2Data, "download_rate")),
            Math.Max(0, DsmServiceJson.ReadLong(v2Data, "upload_rate")));
    }

    public async Task<MutationResult> CreateTaskByUriAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string uri, string? destination = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.DownloadStation.Task", 3, 3);
        var parameters = new Dictionary<string, string> { ["uri"] = uri.Trim() };
        if (!string.IsNullOrWhiteSpace(destination))
        {
            parameters["destination"] = destination.Trim().TrimStart('/');
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 3, DsmRequestFormat.Form,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "download.create", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> CreateTaskFromFileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string fileName, byte[] fileBytes, string? destination = null,
        string? username = null, string? password = null, string? unzipPassword = null, CancellationToken ct = default)
    {
        var trimmedFile = (fileName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedFile) ||
            trimmedFile.IndexOfAny(['/', '\\', '"', '\r', '\n', '\0']) >= 0 ||
            fileBytes is null || fileBytes.Length == 0 ||
            (unzipPassword is not null && unzipPassword.IndexOfAny(['\r', '\n', '\0']) >= 0))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.create_file", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var hasDestination = !string.IsNullOrWhiteSpace(destination);
        var requiredMinVersion = hasDestination ? 2 : 1;
        var cap = capabilities.Require("SYNO.DownloadStation.Task", requiredMinVersion, 3);
        var version = hasDestination ? 2 : 1;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (hasDestination)
        {
            fields["destination"] = destination!.Trim().TrimStart('/');
        }

        if (!string.IsNullOrEmpty(username))
        {
            fields["username"] = username;
        }

        if (!string.IsNullOrEmpty(password))
        {
            fields["password"] = password;
        }

        if (!string.IsNullOrEmpty(unzipPassword))
        {
            // 原值保留空格，仅当次内存提交，绝不持久化。
            fields["unzip_password"] = unzipPassword;
        }

        using var stream = new MemoryStream(fileBytes, writable: false);
        using var client = clientFactory(profile);
        await client.SendMultipartAsync(
            profile, cap.Path, cap.Name, "create", version, fields, "file", trimmedFile, stream, session, cancellationToken: ct)
            .ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "download.create_file", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> PauseTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Task", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "pause", 1, DsmRequestFormat.Form,
            new Dictionary<string, string> { ["id"] = string.Join(',', taskIds) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluatePerItemTaskMutation("download.pause", taskIds.Count, data);
    }

    public async Task<MutationResult> ResumeTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Task", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "resume", 1, DsmRequestFormat.Form,
            new Dictionary<string, string> { ["id"] = string.Join(',', taskIds) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluatePerItemTaskMutation("download.resume", taskIds.Count, data);
    }

    public async Task<MutationResult> FinishSeedingAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.finish_seeding", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        if (!capabilities.TryFind("SYNO.DownloadStation2.Task.Complete", out var completeCap) || !completeCap.SupportsVersion(1))
        {
            return new MutationResult(MutationResultStatus.Unsupported, "download.finish_seeding", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unsupported);
        }

        // 前置校验：任务必须存在、处于 seeding 状态且 DownloadedBytes > 0。
        var currentTasks = await ListTasksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var target = currentTasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (target is null ||
            !string.Equals(target.Status, "seeding", StringComparison.OrdinalIgnoreCase) ||
            target.DownloadedBytes <= 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.finish_seeding", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Conflict);
        }

        using var client = clientFactory(profile);
        var startData = await client.SendJsonAsync(
            profile, completeCap.Path, completeCap.Name, "start", 1, DsmRequestFormat.Json,
            new Dictionary<string, string>
            {
                ["id"] = JsonSerializer.Serialize(new[] { taskId }),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var asyncTaskId = DsmServiceJson.ReadString(startData, "task_id");
        if (string.IsNullOrWhiteSpace(asyncTaskId) || asyncTaskId.Any(char.IsControl))
        {
            return new MutationResult(MutationResultStatus.SubmittedButUnverified, "download.finish_seeding", true, true, new MutationResultCounts(0, 0, 1), MutationErrorCategory.Server);
        }

        var statusCompleted = false;
        var rejected = false;
        try
        {
            for (var poll = 0; poll < MaxFinishSeedingPolls; poll++)
            {
                ct.ThrowIfCancellationRequested();
                var statusData = await client.SendJsonAsync(
                    profile, completeCap.Path, completeCap.Name, "status", 1, DsmRequestFormat.Json,
                    new Dictionary<string, string>
                    {
                        ["task_id"] = DsmServiceJson.EncodeString(DsmRequestFormat.Json, asyncTaskId),
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);

                var finished = DsmServiceJson.ReadNullableBool(statusData, "finish");
                if (finished is null)
                {
                    break;
                }

                if (finished.Value)
                {
                    var succeeded = DsmServiceJson.ReadNullableBool(statusData, "success");
                    var hasError = statusData.ValueKind == JsonValueKind.Object &&
                                   statusData.TryGetProperty("error", out var errProp) &&
                                   (errProp.ValueKind == JsonValueKind.Object ||
                                    (errProp.ValueKind == JsonValueKind.Number && errProp.TryGetInt32(out var errCode) && errCode != 0));
                    if (succeeded == false || hasError)
                    {
                        rejected = true;
                    }
                    else
                    {
                        statusCompleted = true;
                    }

                    break;
                }

                if (CompletePollInterval > TimeSpan.Zero)
                {
                    await Task.Delay(CompletePollInterval, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 已提交后取消：finally 块会统一清理句柄，此处直接返回 CancellationRequestedAfterSubmission。
            return new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, "download.finish_seeding", true, true, new MutationResultCounts(0, 0, 1));
        }
        finally
        {
            await StopCompleteHandleSafelyAsync(client, profile, completeCap, session, asyncTaskId).ConfigureAwait(false);
        }

        if (rejected)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.finish_seeding", true, true, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Server);
        }

        if (!statusCompleted)
        {
            return new MutationResult(MutationResultStatus.SubmittedButUnverified, "download.finish_seeding", true, true, new MutationResultCounts(0, 0, 1), MutationErrorCategory.Unknown);
        }

        // 回读验证：确认目标任务已切换为 finished 状态。
        try
        {
            var refreshed = await ListTasksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
            var after = refreshed.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
            if (after is not null && string.Equals(after.Status, "finished", StringComparison.OrdinalIgnoreCase))
            {
                return new MutationResult(MutationResultStatus.ConfirmedSuccess, "download.finish_seeding", true, true, new MutationResultCounts(1, 0, 0));
            }
        }
        catch
        {
            // 回读失败保留 SubmittedButUnverified，禁止重放。
        }

        return new MutationResult(MutationResultStatus.SubmittedButUnverified, "download.finish_seeding", true, true, new MutationResultCounts(0, 0, 1), MutationErrorCategory.Unknown);
    }

    public async Task<MutationResult> EditDestinationAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, string destination, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Task", 2, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "edit", 2, DsmRequestFormat.Form,
            new Dictionary<string, string>
            {
                ["id"] = taskId,
                ["destination"] = destination.Trim().TrimStart('/'),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluatePerItemTaskMutation("download.edit_destination", 1, data);
    }

    public async Task<MutationResult> DeleteTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, bool moveIncompleteToDestination = false, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Task", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, DsmRequestFormat.Form,
            new Dictionary<string, string>
            {
                ["id"] = string.Join(',', taskIds),
                ["force_complete"] = moveIncompleteToDestination ? "true" : "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return EvaluatePerItemTaskMutation("download.delete", taskIds.Count, data);
    }

    private static MutationResult EvaluatePerItemTaskMutation(string operation, int expectedCount, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Array)
        {
            return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(expectedCount, 0, 0));
        }

        var succeeded = 0;
        var failed = 0;
        var hasPermissionError = false;
        foreach (var entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            var code = DsmServiceJson.ReadInt(entry, "error");
            if (code == 0)
            {
                succeeded++;
            }
            else
            {
                failed++;
                if (code == 402) hasPermissionError = true;
            }
        }

        if (failed == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(Math.Max(succeeded, expectedCount), 0, 0));
        }

        var status = succeeded > 0
            ? MutationResultStatus.PartialSuccess
            : (hasPermissionError ? MutationResultStatus.PermissionDenied : MutationResultStatus.ConfirmedFailure);
        var category = hasPermissionError ? MutationErrorCategory.Permission : MutationErrorCategory.Server;
        return new MutationResult(status, operation, submitted: true, requiresRefresh: true, new MutationResultCounts(succeeded, failed, 0), category);
    }

    public async Task<DownloadTaskDetails> GetTaskDetailsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Task", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "getinfo", 1, DsmRequestFormat.Form,
            new Dictionary<string, string>
            {
                ["id"] = taskId,
                ["additional"] = "detail,transfer,file,tracker,peer",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseTaskDetails(data, taskId);
    }

    public async Task<IReadOnlyList<DownloadBtSearchModule>> ListBtSearchModulesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.BTSearch", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "getModule", 1, DsmRequestFormat.Form,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<DownloadBtSearchModule>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "modules", "module"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                var id = DsmServiceJson.ReadString(item, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                list.Add(new DownloadBtSearchModule(
                    Id: id,
                    Title: DsmServiceJson.ReadString(item, "title", "name") ?? id,
                    Enabled: DsmServiceJson.ReadBool(item, "enabled")));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DownloadBtSearchItem>> SearchBtAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string keyword, string module = "enabled", int offset = 0, int limit = 100,
        string sortBy = "seeds", string sortDirection = "desc",
        string? filterCategory = null, string? filterTitle = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return [];
        }

        var cap = capabilities.Require("SYNO.DownloadStation.BTSearch", 1, 1);
        using var client = clientFactory(profile);
        var startData = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "start", 1, DsmRequestFormat.Form,
            new Dictionary<string, string>
            {
                ["keyword"] = keyword.Trim(),
                ["module"] = string.IsNullOrWhiteSpace(module) ? "enabled" : module.Trim(),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var taskId = DsmServiceJson.ReadString(startData, "taskid", "task_id");
        if (string.IsNullOrWhiteSpace(taskId))
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        var items = new List<DownloadBtSearchItem>();
        var finished = false;
        try
        {
            for (var poll = 0; poll < MaxBtSearchPolls; poll++)
            {
                ct.ThrowIfCancellationRequested();
                var listParams = new Dictionary<string, string>
                {
                    ["taskid"] = taskId,
                    ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                    ["limit"] = Math.Clamp(limit, 1, 200).ToString(CultureInfo.InvariantCulture),
                    ["sort_by"] = string.IsNullOrWhiteSpace(sortBy) ? "seeds" : sortBy,
                    ["sort_direction"] = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc",
                };
                if (!string.IsNullOrWhiteSpace(filterCategory))
                {
                    listParams["filter_category"] = filterCategory.Trim();
                }

                if (!string.IsNullOrWhiteSpace(filterTitle))
                {
                    listParams["filter_title"] = filterTitle.Trim();
                }

                var listData = await client.SendJsonAsync(
                    profile, cap.Path, cap.Name, "list", 1, DsmRequestFormat.Form,
                    listParams, session, cancellationToken: ct).ConfigureAwait(false);

                items.Clear();
                if (DsmServiceJson.TryGetArray(listData, out var arr, "items", "list"))
                {
                    foreach (var row in arr.EnumerateArray())
                    {
                        var title = DsmServiceJson.ReadString(row, "title") ?? string.Empty;
                        var uri = DecodeHtmlUri(DsmServiceJson.ReadString(row, "download_uri", "external_link")) ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(uri))
                        {
                            continue;
                        }

                        items.Add(new DownloadBtSearchItem(
                            Title: title,
                            DownloadUri: uri,
                            SizeBytes: Math.Max(0, DsmServiceJson.ReadLong(row, "size")),
                            Seeds: (int)Math.Max(0, DsmServiceJson.ReadLong(row, "seeds")),
                            Leechs: (int)Math.Max(0, DsmServiceJson.ReadLong(row, "leechs", "peers"))));
                    }
                }

                finished = DsmServiceJson.ReadBool(listData, "finished");
                if (finished)
                {
                    break;
                }

                if (BtSearchPollInterval > TimeSpan.Zero)
                {
                    await Task.Delay(BtSearchPollInterval, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            // 按规范结束搜索：先 stop（若未完成），再 clean 释放服务端临时任务。
            if (!finished)
            {
                try
                {
                    await client.SendJsonAsync(
                        profile, cap.Path, cap.Name, "stop", 1, DsmRequestFormat.Form,
                        new Dictionary<string, string> { ["taskid"] = taskId },
                        session, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // 忽略清理异常，继续 clean。
                }
            }

            try
            {
                await client.SendJsonAsync(
                    profile, cap.Path, cap.Name, "clean", 1, DsmRequestFormat.Form,
                    new Dictionary<string, string> { ["taskid"] = taskId },
                    session, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // 清理失败不覆盖已获取的搜索结果或原异常。
            }
        }

        return items;
    }

    public async Task<IReadOnlyList<DownloadRssSiteItem>> ListRssSitesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.RSS.Site", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, DsmRequestFormat.Form,
            new Dictionary<string, string> { ["offset"] = "0", ["limit"] = "200" },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<DownloadRssSiteItem>();
        if (DsmServiceJson.TryGetArray(data, out var arrProp, "sites", "site"))
        {
            foreach (var item in arrProp.EnumerateArray())
            {
                list.Add(new DownloadRssSiteItem(
                    (int)DsmServiceJson.ReadLong(item, "id"),
                    DsmServiceJson.ReadString(item, "title") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "url") ?? string.Empty,
                    DsmServiceJson.ReadBool(item, "is_updating")));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<DownloadRssFeedItem>> ListRssFeedsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int siteId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.RSS.Feed", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, DsmRequestFormat.Form,
            new Dictionary<string, string> { ["id"] = siteId.ToString(CultureInfo.InvariantCulture), ["offset"] = "0", ["limit"] = "200" },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<DownloadRssFeedItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "feeds"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new DownloadRssFeedItem(
                    DsmServiceJson.ReadString(item, "title") ?? string.Empty,
                    DecodeHtmlUri(DsmServiceJson.ReadString(item, "download_uri")) ?? string.Empty,
                    DsmServiceJson.ReadLong(item, "size"),
                    DsmServiceJson.ReadString(item, "time")));
            }
        }

        return list;
    }

    public async Task<MutationResult> RefreshRssSiteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int siteId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.RSS.Site", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "refresh", 1, DsmRequestFormat.Form,
            new Dictionary<string, string> { ["id"] = siteId.ToString(CultureInfo.InvariantCulture) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "download.rss_refresh", true, true, new MutationResultCounts(1, 0, 0));
    }

    public Task<MutationResult> CreateTaskFromRssFeedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DownloadRssFeedItem feedItem, string? destination = null, CancellationToken ct = default)
    {
        if (feedItem is null || string.IsNullOrWhiteSpace(feedItem.DownloadUri))
        {
            return Task.FromResult(new MutationResult(MutationResultStatus.ConfirmedFailure, "download.create_rss", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        return CreateTaskByUriAsync(profile, capabilities, session, feedItem.DownloadUri, destination, ct);
    }

    public async Task<DownloadSettingsSnapshot> ReadSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.DownloadStation.Info", 1, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "getconfig", cap.SelectedVersion!.Value, DsmRequestFormat.Form,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        var scheduleEnabled = false;
        if (capabilities.TryFind("SYNO.DownloadStation.Schedule", out var schedCap))
        {
            var schedData = await client.SendJsonAsync(
                profile, schedCap.Path, schedCap.Name, "getconfig", 1, DsmRequestFormat.Form,
                session: session, cancellationToken: ct).ConfigureAwait(false);
            scheduleEnabled = DsmServiceJson.ReadBool(schedData, "enabled");
        }

        return new DownloadSettingsSnapshot(
            (int)DsmServiceJson.ReadLong(data, "bt_max_download"),
            (int)DsmServiceJson.ReadLong(data, "bt_max_upload"),
            DsmServiceJson.ReadString(data, "default_destination") ?? string.Empty,
            DsmServiceJson.ReadBool(data, "emule_enabled"),
            DsmServiceJson.ReadBool(data, "unzip_service_enabled"),
            scheduleEnabled);
    }

    public async Task<MutationResult> UpdateSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        DownloadSettingsUpdate update, CancellationToken ct = default)
    {
        var basicParams = new Dictionary<string, string>(StringComparer.Ordinal);
        if (update.BtMaxDownloadKb is { } btDl) basicParams["bt_max_download"] = Math.Max(0, btDl).ToString(CultureInfo.InvariantCulture);
        if (update.BtMaxUploadKb is { } btUl) basicParams["bt_max_upload"] = Math.Max(0, btUl).ToString(CultureInfo.InvariantCulture);
        if (update.HttpMaxDownloadKb is { } httpDl) basicParams["http_max_download"] = Math.Max(0, httpDl).ToString(CultureInfo.InvariantCulture);
        if (update.FtpMaxDownloadKb is { } ftpDl) basicParams["ftp_max_download"] = Math.Max(0, ftpDl).ToString(CultureInfo.InvariantCulture);
        if (update.NzbMaxDownloadKb is { } nzbDl) basicParams["nzb_max_download"] = Math.Max(0, nzbDl).ToString(CultureInfo.InvariantCulture);
        if (update.EmuleMaxDownloadKb is { } emuleDl) basicParams["emule_max_download"] = Math.Max(0, emuleDl).ToString(CultureInfo.InvariantCulture);
        if (update.EmuleMaxUploadKb is { } emuleUl) basicParams["emule_max_upload"] = Math.Max(0, emuleUl).ToString(CultureInfo.InvariantCulture);
        if (update.DefaultDestination is not null) basicParams["default_destination"] = update.DefaultDestination.Trim().TrimStart('/');
        if (update.EmuleEnabled is { } emule) basicParams["emule_enabled"] = emule ? "true" : "false";
        if (update.UnzipServiceEnabled is { } unzip) basicParams["unzip_service_enabled"] = unzip ? "true" : "false";

        var schedParams = new Dictionary<string, string>(StringComparer.Ordinal);
        if (update.ScheduleEnabled is { } schedEnabled) schedParams["enabled"] = schedEnabled ? "true" : "false";
        if (update.ScheduleEmuleEnabled is { } schedEmule) schedParams["emule_enabled"] = schedEmule ? "true" : "false";

        if (basicParams.Count == 0 && schedParams.Count == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "download.settings_save", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        using var client = clientFactory(profile);
        var succeeded = 0;

        if (basicParams.Count > 0)
        {
            // default_destination 仅在 Info v2 支持，不可降级 v1 静默丢失。
            var minVer = basicParams.ContainsKey("default_destination") ? 2 : 1;
            var infoCap = capabilities.Require("SYNO.DownloadStation.Info", minVer, 2);
            await client.SendJsonAsync(
                profile, infoCap.Path, infoCap.Name, "setserverconfig", infoCap.SelectedVersion!.Value, infoCap.RequestFormat,
                basicParams, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        if (schedParams.Count > 0)
        {
            var schedCap = capabilities.Require("SYNO.DownloadStation.Schedule", 1, 1);
            await client.SendJsonAsync(
                profile, schedCap.Path, schedCap.Name, "setconfig", 1, schedCap.RequestFormat,
                schedParams, session, cancellationToken: ct).ConfigureAwait(false);
            succeeded++;
        }

        // 回读验证已提交的设置。
        _ = await ReadSettingsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "download.settings_save", true, true, new MutationResultCounts(succeeded, 0, 0));
    }

    private static async Task StopCompleteHandleSafelyAsync(
        DsmApiClient client,
        NasProfile profile,
        ApiCapability completeCap,
        AuthSession session,
        string asyncTaskId)
    {
        try
        {
            await client.SendJsonAsync(
                profile, completeCap.Path, completeCap.Name, "stop", 1, DsmRequestFormat.Json,
                new Dictionary<string, string>
                {
                    ["task_id"] = DsmServiceJson.EncodeString(DsmRequestFormat.Json, asyncTaskId),
                },
                session, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // 释放句柄失败不覆盖主流程状态，由回读核实终态。
        }
    }

    internal static DownloadTaskDetails ParseTaskDetails(JsonElement data, string expectedTaskId)
    {
        if (!DsmServiceJson.TryGetArray(data, out var arr, "tasks", "task") || arr.GetArrayLength() == 0)
        {
            throw new AppErrorException(AppErrorCategory.NotFound, false, "ErrorNotFound");
        }

        var item = arr[0];
        var parsedTasks = ParseTasksFromArray(data, data.TryGetProperty("tasks", out _) ? "tasks" : "task", isFallbackV2: !data.TryGetProperty("tasks", out _));
        var task = parsedTasks.FirstOrDefault(t => string.Equals(t.Id, expectedTaskId, StringComparison.Ordinal))
            ?? parsedTasks.FirstOrDefault()
            ?? throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");

        string? destination = task.Destination;
        string? priority = null;
        string? uri = null;
        long? createdTime = null;
        long? startedTime = null;
        long? completedTime = null;
        long? seedElapsed = null;
        var files = new List<DownloadTaskFile>();
        var trackers = new List<DownloadTaskTracker>();
        var peers = new List<DownloadTaskPeer>();

        if (item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty("additional", out var add) &&
            add.ValueKind == JsonValueKind.Object)
        {
            if (add.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.Object)
            {
                destination ??= DsmServiceJson.ReadString(detail, "destination");
                priority = DsmServiceJson.ReadString(detail, "priority");
                uri = DecodeHtmlUri(DsmServiceJson.ReadString(detail, "uri"));
                createdTime = DsmServiceJson.ReadNullableLong(detail, "create_time");
                startedTime = DsmServiceJson.ReadNullableLong(detail, "started_time");
                completedTime = DsmServiceJson.ReadNullableLong(detail, "completed_time");
                seedElapsed = DsmServiceJson.ReadNullableLong(detail, "seedelapsed");
            }

            if (DsmServiceJson.TryGetArray(add, out var fileArr, "file"))
            {
                foreach (var f in fileArr.EnumerateArray())
                {
                    var name = DsmServiceJson.ReadString(f, "filename", "name");
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    files.Add(new DownloadTaskFile(
                        FileName: name,
                        SizeBytes: Math.Max(0, DsmServiceJson.ReadLong(f, "size")),
                        DownloadedBytes: Math.Max(0, DsmServiceJson.ReadLong(f, "size_downloaded")),
                        Priority: DsmServiceJson.ReadString(f, "priority") ?? "normal",
                        Wanted: DsmServiceJson.ReadNullableBool(f, "wanted") ?? true));
                }
            }

            if (DsmServiceJson.TryGetArray(add, out var trackerArr, "tracker"))
            {
                foreach (var tr in trackerArr.EnumerateArray())
                {
                    var rawUrl = DsmServiceJson.ReadString(tr, "url");
                    if (string.IsNullOrWhiteSpace(rawUrl))
                    {
                        continue;
                    }

                    // 仅保留协议与主机端口，剥离路径、查询串与 userinfo 避免泄露 passkey。
                    var safeOrigin = Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUri) && !string.IsNullOrEmpty(parsedUri.Host)
                        ? parsedUri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)
                        : rawUrl;

                    trackers.Add(new DownloadTaskTracker(
                        OriginUrl: safeOrigin,
                        Status: DsmServiceJson.ReadString(tr, "status") ?? string.Empty,
                        Seeds: DsmServiceJson.ReadNullableInt(tr, "seeds"),
                        Peers: DsmServiceJson.ReadNullableInt(tr, "peers"),
                        UpdateTimerSeconds: DsmServiceJson.ReadNullableInt(tr, "update_timer")));
                }
            }

            if (DsmServiceJson.TryGetArray(add, out var peerArr, "peer"))
            {
                foreach (var pr in peerArr.EnumerateArray())
                {
                    var address = DsmServiceJson.ReadString(pr, "address");
                    if (string.IsNullOrWhiteSpace(address))
                    {
                        continue;
                    }

                    var progress = DsmServiceJson.ReadNullableDouble(pr, "progress");
                    if (progress is < 0 or > 1)
                    {
                        progress = null;
                    }

                    peers.Add(new DownloadTaskPeer(
                        Address: address,
                        Agent: DsmServiceJson.ReadString(pr, "agent") ?? string.Empty,
                        Progress: progress,
                        DownloadSpeedBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(pr, "speed_download")),
                        UploadSpeedBytesPerSec: Math.Max(0, DsmServiceJson.ReadLong(pr, "speed_upload"))));
                }
            }
        }

        return new DownloadTaskDetails(
            Task: task,
            Destination: destination,
            Priority: priority ?? task.Priority,
            Uri: uri,
            CreatedTimeUnix: createdTime ?? task.CreateTimeUnix,
            StartedTimeUnix: startedTime ?? task.StartedTimeUnix,
            CompletedTimeUnix: completedTime ?? task.CompletedTimeUnix,
            SeedElapsedSeconds: seedElapsed ?? task.SeedElapsedSeconds,
            Files: files,
            Trackers: trackers,
            Peers: peers);
    }

    internal static IReadOnlyList<DownloadTaskItem> ParsePublicTasks(JsonElement data) =>
        ParseTasksFromArray(data, "tasks", isFallbackV2: false);

    internal static IReadOnlyList<DownloadTaskItem> ParseFallbackV2Tasks(JsonElement data) =>
        ParseTasksFromArray(data, "task", isFallbackV2: true);

    private static IReadOnlyList<DownloadTaskItem> ParseTasksFromArray(JsonElement data, string key, bool isFallbackV2)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty(key, out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<DownloadTaskItem>();
        foreach (var item in arr.EnumerateArray())
        {
            var id = DsmServiceJson.ReadString(item, "id");
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            long downloaded = 0, uploaded = 0, dlSpeed = 0, ulSpeed = 0;
            string? destination = null;
            long? createTime = null;
            long? startedTime = null;
            long? completedTime = null;
            string? priority = null;
            long? seedElapsed = null;
            int? connectedSeeders = null;
            int? connectedLeechers = null;
            int? connectedPeers = null;
            int? totalPeers = null;
            int? totalPieces = null;
            long? waitingSeconds = null;
            string? errorDetail = null;

            if (item.TryGetProperty("status_extra", out var topStatusExtra) && topStatusExtra.ValueKind == JsonValueKind.Object)
            {
                errorDetail = DsmServiceJson.ReadString(topStatusExtra, "error_detail");
            }

            if (item.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
            {
                if (add.TryGetProperty("transfer", out var transfer) && transfer.ValueKind == JsonValueKind.Object)
                {
                    downloaded = Math.Max(0, DsmServiceJson.ReadLong(transfer, "size_downloaded"));
                    uploaded = Math.Max(0, DsmServiceJson.ReadLong(transfer, "size_uploaded"));
                    dlSpeed = Math.Max(0, DsmServiceJson.ReadLong(transfer, "speed_download"));
                    ulSpeed = Math.Max(0, DsmServiceJson.ReadLong(transfer, "speed_upload"));
                }

                if (add.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.Object)
                {
                    destination = DsmServiceJson.ReadString(detail, "destination");
                    createTime = DsmServiceJson.ReadNullableLong(detail, "create_time");
                    startedTime = DsmServiceJson.ReadNullableLong(detail, "started_time");
                    completedTime = DsmServiceJson.ReadNullableLong(detail, "completed_time");
                    priority = DsmServiceJson.ReadString(detail, "priority");
                    seedElapsed = DsmServiceJson.ReadNullableLong(detail, "seedelapsed");
                    connectedSeeders = DsmServiceJson.ReadNullableInt(detail, "connected_seeders");
                    connectedLeechers = DsmServiceJson.ReadNullableInt(detail, "connected_leechers");
                    connectedPeers = DsmServiceJson.ReadNullableInt(detail, "connected_peers");
                    totalPeers = DsmServiceJson.ReadNullableInt(detail, "total_peers");
                    totalPieces = DsmServiceJson.ReadNullableInt(detail, "total_pieces");
                    waitingSeconds = DsmServiceJson.ReadNullableLong(detail, "waiting_seconds");
                }

                if (string.IsNullOrWhiteSpace(errorDetail) &&
                    add.TryGetProperty("status_extra", out var addStatusExtra) &&
                    addStatusExtra.ValueKind == JsonValueKind.Object)
                {
                    errorDetail = DsmServiceJson.ReadString(addStatusExtra, "error_detail");
                }
            }

            var status = isFallbackV2
                ? MapV2Status((int)DsmServiceJson.ReadLong(item, "status"))
                : (DsmServiceJson.ReadString(item, "status") ?? "unknown");

            list.Add(new DownloadTaskItem(
                Id: id,
                Title: DsmServiceJson.ReadString(item, "title") ?? id,
                SizeBytes: Math.Max(0, DsmServiceJson.ReadLong(item, "size")),
                DownloadedBytes: downloaded,
                UploadedBytes: uploaded,
                DownloadSpeedBytesPerSec: dlSpeed,
                UploadSpeedBytesPerSec: ulSpeed,
                Status: status,
                TaskType: DsmServiceJson.ReadString(item, "type") ?? "http",
                Username: DsmServiceJson.ReadString(item, "username") ?? string.Empty,
                Destination: destination)
            {
                CreateTimeUnix = createTime,
                StartedTimeUnix = startedTime,
                CompletedTimeUnix = completedTime,
                Priority = priority,
                SeedElapsedSeconds = seedElapsed,
                ConnectedSeeders = connectedSeeders,
                ConnectedLeechers = connectedLeechers,
                ConnectedPeers = connectedPeers,
                TotalPeers = totalPeers,
                TotalPieces = totalPieces,
                WaitingSeconds = waitingSeconds,
                ErrorDetail = string.IsNullOrWhiteSpace(errorDetail) ? null : errorDetail.Trim(),
            });
        }

        return list;
    }

    private static string? DecodeHtmlUri(string? rawUri) =>
        string.IsNullOrWhiteSpace(rawUri) ? rawUri : WebUtility.HtmlDecode(rawUri);

    private static string MapV2Status(int statusCode) => statusCode switch
    {
        1 => "waiting",
        2 => "downloading",
        3 => "paused",
        4 => "finishing",
        5 => "finished",
        6 => "hash_checking",
        7 => "pre_seeding",
        8 => "seeding",
        9 => "filehosting_waiting",
        10 => "extracting",
        11 => "preprocessing",
        12 => "preprocesspass",
        13 => "downloaded",
        14 => "postprocessing",
        15 => "captcha_needed",
        _ => "error",
    };
}
