using System.Globalization;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Infrastructure.Features.Chat;

namespace LanStash.Infrastructure.Features.NasAdmin;

/// <summary>
/// 账号群组与计划任务仓储实现：
/// - 计划任务列表固定 v3，创建/更新使用 v4，run/set_enable/delete 严格使用 v2 对象数组（contracts/request-fixtures/task-scheduler/）；
/// - get_history_status_list 兼容顶层 JSON 数组，支持按需读取脚本 stdout/stderr 输出；
/// - 用户过期支持 "normal"|"now"|日期三态，删除账号/群组强制保护当前登录账号与系统保留条目。
/// </summary>
public sealed partial class DsmNasAdminRepository
{
    // ---- 账号与群组 ----

    public async Task<IReadOnlyList<NasUserItem>> ListUsersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.User", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "500",
                ["additional"] = """["email","description","expired"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasUserItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "users"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                var rawExpired = (DsmServiceJson.ReadString(item, "expired") ?? "normal").Trim();
                var expiryState = rawExpired.ToLowerInvariant() switch
                {
                    "" or "normal" => NasUserExpiryState.Normal,
                    "now" => NasUserExpiryState.Now,
                    _ => NasUserExpiryState.ScheduledDate,
                };

                list.Add(new NasUserItem(
                    DsmServiceJson.ReadString(item, "name") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "description") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "email") ?? string.Empty,
                    expiryState == NasUserExpiryState.Now)
                {
                    ExpiryState = expiryState,
                    ExpiryRawValue = string.IsNullOrEmpty(rawExpired) ? "normal" : rawExpired,
                });
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<NasGroupItem>> ListGroupsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.Group", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["offset"] = "0",
                ["limit"] = "500",
                ["name_only"] = "false",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasGroupItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "groups"))
        {
            foreach (var g in arr.EnumerateArray())
            {
                var name = DsmServiceJson.ReadString(g, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                list.Add(new NasGroupItem(
                    Name: name,
                    Description: DsmServiceJson.ReadString(g, "description") ?? string.Empty,
                    Gid: DsmServiceJson.ReadNullableInt(g, "gid")));
            }
        }

        return list;
    }

    public Task<MutationResult> CreateUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasUserUpsertRequest request, CancellationToken ct = default) =>
        SaveUserCoreAsync(profile, capabilities, session, request, isCreate: true, ct);

    public Task<MutationResult> UpdateUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasUserUpsertRequest request, CancellationToken ct = default) =>
        SaveUserCoreAsync(profile, capabilities, session, request, isCreate: false, ct);

    public async Task<MutationResult> DeleteUserAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string username, string? currentUsername = null, CancellationToken ct = default)
    {
        var activeUser = !string.IsNullOrWhiteSpace(currentUsername) ? currentUsername : profile.UsernameHint;
        if (!NasAccountRules.CanDeleteUser(username, activeUser))
        {
            return new MutationResult(
                MutationResultStatus.PermissionDenied,
                "nas.user_delete",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Permission);
        }

        var cap = capabilities.Require("SYNO.Core.User", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = JsonSerializer.Serialize(new[] { username.Trim() }),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.user_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> CreateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string description = "", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || NasAccountRules.IsReservedGroup(name))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.group_create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.Group", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, name.Trim()),
                ["description"] = DsmServiceJson.EncodeString(cap.RequestFormat, description ?? string.Empty),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.group_create", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> UpdateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, string description, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.group_update", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.Group", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, name.Trim()),
                ["description"] = DsmServiceJson.EncodeString(cap.RequestFormat, description ?? string.Empty),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.group_update", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, CancellationToken ct = default)
    {
        if (!NasAccountRules.CanDeleteGroup(name))
        {
            return new MutationResult(
                MutationResultStatus.PermissionDenied,
                "nas.group_delete",
                submitted: false,
                requiresRefresh: false,
                new MutationResultCounts(0, 1, 0),
                MutationErrorCategory.Permission);
        }

        var cap = capabilities.Require("SYNO.Core.Group", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = JsonSerializer.Serialize(new[] { name.Trim() }),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.group_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    private async Task<MutationResult> SaveUserCoreAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasUserUpsertRequest request, bool isCreate, CancellationToken ct)
    {
        var operation = isCreate ? "nas.user_create" : "nas.user_update";
        if (string.IsNullOrWhiteSpace(request.Name) ||
            (isCreate && (NasAccountRules.IsReservedUser(request.Name) || string.IsNullOrEmpty(request.Password))))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var expiredValue = FormatUserExpiredValue(request.ExpiryState, request.ExpiryDate);
        if (expiredValue is null)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var cap = capabilities.Require("SYNO.Core.User", 1, 1);
        var p = new Dictionary<string, string>
        {
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
            ["description"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Description ?? string.Empty),
            ["email"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Email ?? string.Empty),
            ["expired"] = DsmServiceJson.EncodeString(cap.RequestFormat, expiredValue),
        };
        if (!string.IsNullOrEmpty(request.Password))
        {
            p["password"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Password);
            p["password_confirm"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Password);
        }

        if (request.Groups is { Count: > 0 })
        {
            p["groups"] = JsonSerializer.Serialize(request.Groups);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, isCreate ? "create" : "set", 1, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(1, 0, 0));
    }

    internal static string? FormatUserExpiredValue(NasUserExpiryState state, string? expiryDate) => state switch
    {
        NasUserExpiryState.Normal => "normal",
        NasUserExpiryState.Now => "now",
        NasUserExpiryState.ScheduledDate when !string.IsNullOrWhiteSpace(expiryDate) => expiryDate.Trim(),
        _ => null,
    };

    // ---- 计划任务 ----

    public async Task<IReadOnlyList<NasScheduledTaskItem>> ListScheduledTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        // TaskScheduler.list 固定 v3（v4 返回 103）
        var cap = capabilities.Require("SYNO.Core.TaskScheduler", 3, 4);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 3, cap.RequestFormat,
            new Dictionary<string, string> { ["start"] = "0", ["limit"] = "500" },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<NasScheduledTaskItem>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "tasks"))
        {
            foreach (var item in arr.EnumerateArray())
            {
                list.Add(new NasScheduledTaskItem(
                    (int)DsmServiceJson.ReadLong(item, "id"),
                    DsmServiceJson.ReadString(item, "name") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "owner") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "real_owner") ?? string.Empty,
                    DsmServiceJson.ReadString(item, "action") ?? string.Empty,
                    DsmServiceJson.ReadBool(item, "enable"),
                    DsmServiceJson.ReadBool(item, "can_run"))
                {
                    TaskType = DsmServiceJson.ReadString(item, "type") ?? string.Empty,
                    NextTriggerTime = DsmServiceJson.ReadString(item, "next_trigger_time") ?? string.Empty,
                    CanEdit = DsmServiceJson.ReadBool(item, "can_edit"),
                    CanDelete = DsmServiceJson.ReadBool(item, "can_delete"),
                });
            }
        }

        return list;
    }

    public async Task<MutationResult> SetScheduledTaskEnabledAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, bool enabled, CancellationToken ct = default)
    {
        var realOwner = await ResolveTaskRealOwnerAsync(profile, capabilities, session, taskId, ct).ConfigureAwait(false);
        return await SetTaskEnabledAsync(profile, capabilities, session, [new NasTaskEnableTarget(taskId, realOwner, enabled)], ct).ConfigureAwait(false);
    }

    public async Task<MutationResult> RunScheduledTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, CancellationToken ct = default)
    {
        var realOwner = await ResolveTaskRealOwnerAsync(profile, capabilities, session, taskId, ct).ConfigureAwait(false);
        return await RunTasksAsync(profile, capabilities, session, [new NasTaskTarget(taskId, realOwner)], ct).ConfigureAwait(false);
    }

    public Task<MutationResult> CreateTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasScheduledTaskSaveRequest request, CancellationToken ct = default) =>
        SaveScheduledTaskCoreAsync(profile, capabilities, session, request, isCreate: true, ct);

    public Task<MutationResult> UpdateTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasScheduledTaskSaveRequest request, CancellationToken ct = default) =>
        SaveScheduledTaskCoreAsync(profile, capabilities, session, request, isCreate: false, ct);

    public async Task<MutationResult> DeleteTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskTarget> targets, CancellationToken ct = default)
    {
        if (targets.Count == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.task_delete", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // 严格按 contracts/request-fixtures/task-scheduler/delete/：v2 对象数组 tasks: [{id, real_owner}]
        var cap = capabilities.Require("SYNO.Core.TaskScheduler", 2, 4);
        var payload = JsonSerializer.Serialize(targets.Select(static t => new { id = t.Id, real_owner = t.RealOwner }).ToArray());
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["tasks"] = payload },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.task_delete", true, true, new MutationResultCounts(targets.Count, 0, 0));
    }

    public async Task<MutationResult> SetTaskEnabledAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskEnableTarget> targets, CancellationToken ct = default)
    {
        if (targets.Count == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.task_enable", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // 严格按 contracts/request-fixtures/task-scheduler/set-enable/：v2 对象数组 status: [{id, real_owner, enable}]
        var cap = capabilities.Require("SYNO.Core.TaskScheduler", 2, 4);
        var payload = JsonSerializer.Serialize(targets.Select(static t => new { id = t.Id, real_owner = t.RealOwner, enable = t.Enable }).ToArray());
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set_enable", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["status"] = payload },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.task_enable", true, true, new MutationResultCounts(targets.Count, 0, 0));
    }

    public async Task<MutationResult> RunTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<NasTaskTarget> targets, CancellationToken ct = default)
    {
        if (targets.Count == 0)
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, "nas.task_run", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        // 严格按 contracts/request-fixtures/task-scheduler/run/：v2 对象数组 tasks: [{id, real_owner}]
        var cap = capabilities.Require("SYNO.Core.TaskScheduler", 2, 4);
        var payload = JsonSerializer.Serialize(targets.Select(static t => new { id = t.Id, real_owner = t.RealOwner }).ToArray());
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "run", 2, cap.RequestFormat,
            new Dictionary<string, string> { ["tasks"] = payload },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "nas.task_run", true, true, new MutationResultCounts(targets.Count, 0, 0));
    }

    public async Task<IReadOnlyList<NasTaskHistoryEntry>> GetTaskHistoryAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int taskId, string? realOwner = null, string? taskName = null, CancellationToken ct = default)
    {
        if (capabilities.TryFind("SYNO.Core.TaskScheduler", out var cap))
        {
            var p = new Dictionary<string, string>
            {
                ["id"] = taskId.ToString(CultureInfo.InvariantCulture),
            };
            if (!string.IsNullOrWhiteSpace(realOwner))
            {
                p["real_owner"] = DsmServiceJson.EncodeString(cap.RequestFormat, realOwner);
            }

            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "get_history_status_list", 1, cap.RequestFormat,
                p, session, cancellationToken: ct).ConfigureAwait(false);

            var parsed = ParseTaskHistory(data);
            if (parsed.Count > 0 || string.IsNullOrWhiteSpace(taskName))
            {
                return parsed;
            }
        }

        if (!string.IsNullOrWhiteSpace(taskName) && capabilities.TryFind("SYNO.Core.EventScheduler", out var eventCap))
        {
            using var client = clientFactory(profile);
            var data = await client.SendJsonAsync(
                profile, eventCap.Path, eventCap.Name, "result_list", 1, eventCap.RequestFormat,
                new Dictionary<string, string>
                {
                    ["task_name"] = DsmServiceJson.EncodeString(eventCap.RequestFormat, taskName),
                },
                session, cancellationToken: ct).ConfigureAwait(false);

            return ParseTaskHistory(data);
        }

        return [];
    }

    public async Task<NasTaskOutput> GetTaskOutputAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskName, string resultId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Core.EventScheduler", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "result_get_file", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["task_name"] = DsmServiceJson.EncodeString(cap.RequestFormat, taskName),
                ["result_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, resultId),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new NasTaskOutput(
            Stdout: DsmServiceJson.ReadString(data, "script_out", "stdout") ?? string.Empty,
            Stderr: DsmServiceJson.ReadString(data, "script_in", "stderr") ?? string.Empty);
    }

    internal static IReadOnlyList<NasTaskHistoryEntry> ParseTaskHistory(JsonElement data)
    {
        // Core.TaskScheduler.get_history_status_list v1 直接返回顶层 JSON 数组。
        var arr = data.ValueKind == JsonValueKind.Array
            ? data
            : DsmServiceJson.TryGetArray(data, out var found, "results", "history", "items") ? found : default;
        if (arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<NasTaskHistoryEntry>();
        var idx = 0;
        foreach (var item in arr.EnumerateArray())
        {
            var exitObj = item.TryGetProperty("exit_info", out var eObj) && eObj.ValueKind == JsonValueKind.Object ? eObj : item;
            var timestamp = DsmServiceJson.ReadLong(item, "timestamp");
            var resultId = DsmServiceJson.ReadString(item, "result_id", "id")
                ?? (timestamp > 0 ? timestamp.ToString(CultureInfo.InvariantCulture) : $"history-{idx}");

            list.Add(new NasTaskHistoryEntry(
                ResultId: resultId,
                StartTime: DsmServiceJson.ReadString(item, "start_time") ?? string.Empty,
                StopTime: DsmServiceJson.ReadString(item, "stop_time") ?? string.Empty,
                ExitType: DsmServiceJson.ReadString(exitObj, "exit_type") ?? DsmServiceJson.ReadString(item, "exit_type") ?? string.Empty,
                ExitCode: DsmServiceJson.ReadInt(exitObj, "exit_code"),
                Timestamp: timestamp));
            idx++;
        }

        return list;
    }

    private async Task<MutationResult> SaveScheduledTaskCoreAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        NasScheduledTaskSaveRequest request, bool isCreate, CancellationToken ct)
    {
        var operation = isCreate ? "nas.task_create" : "nas.task_update";
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Owner) ||
            (!isCreate && request.Id is null))
        {
            return new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation);
        }

        var apiName = request.IsRootTask && capabilities.TryFind("SYNO.Core.TaskScheduler.Root", out _)
            ? "SYNO.Core.TaskScheduler.Root"
            : "SYNO.Core.TaskScheduler";
        var cap = capabilities.Require(apiName, 4, 4);

        var schedule = new Dictionary<string, object>
        {
            ["date_type"] = request.DateType,
            ["week_day"] = request.WeekDays ?? string.Empty,
            ["repeat_date"] = request.RepeatDate,
            ["hour"] = Math.Clamp(request.Hour, 0, 23),
            ["minute"] = Math.Clamp(request.Minute, 0, 59),
            ["repeat_hour"] = request.RepeatHour,
            ["repeat_min"] = request.RepeatMinute,
            ["last_work_hour"] = request.LastWorkHour,
            ["repeat_min_store_config"] = new[] { 1, 5, 10, 15, 20, 30 },
            ["repeat_hour_store_config"] = Enumerable.Range(1, 23).ToArray(),
        };
        if (request.MonthlyWeek is { Count: > 0 })
        {
            schedule["monthly_week"] = request.MonthlyWeek;
        }

        if (!string.IsNullOrWhiteSpace(request.Date))
        {
            schedule["date"] = request.Date.Trim();
        }

        var extra = new Dictionary<string, object>
        {
            ["script"] = request.Script ?? string.Empty,
            ["notify_enable"] = request.NotifyOnError || !string.IsNullOrWhiteSpace(request.NotificationEmails),
            ["notify_if_error"] = request.NotifyOnError,
            ["notify_mail"] = request.NotificationEmails ?? string.Empty,
        };

        var p = new Dictionary<string, string>
        {
            ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Name.Trim()),
            ["owner"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.Owner.Trim()),
            ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "script"),
            ["enable"] = request.Enabled ? "true" : "false",
            ["schedule"] = JsonSerializer.Serialize(schedule),
            ["extra"] = JsonSerializer.Serialize(extra),
        };
        if (!isCreate && request.Id is { } existingId)
        {
            p["id"] = existingId.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(request.RealOwner))
        {
            p["real_owner"] = DsmServiceJson.EncodeString(cap.RequestFormat, request.RealOwner.Trim());
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(profile, cap.Path, cap.Name, isCreate ? "create" : "set", 4, cap.RequestFormat, p, session, cancellationToken: ct).ConfigureAwait(false);
        return new MutationResult(MutationResultStatus.ConfirmedSuccess, operation, true, true, new MutationResultCounts(1, 0, 0));
    }

    private async Task<string> ResolveTaskRealOwnerAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, int taskId, CancellationToken ct)
    {
        try
        {
            var tasks = await ListScheduledTasksAsync(profile, capabilities, session, ct).ConfigureAwait(false);
            var matched = tasks.FirstOrDefault(t => t.Id == taskId);
            if (matched is not null && !string.IsNullOrWhiteSpace(matched.RealOwner))
            {
                return matched.RealOwner;
            }
        }
        catch
        {
            // 查询失败时回退当前用户提示名。
        }

        return profile.UsernameHint ?? string.Empty;
    }
}
