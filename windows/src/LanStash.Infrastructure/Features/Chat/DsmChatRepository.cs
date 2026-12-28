using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Chat;

/// <summary>
/// Synology Chat 仓储实现，严格遵循 docs/api/reference/chat.md：
/// - 全部采用内部 SYNO.Chat.* 契约（含单聊、私人群聊、成员、附件流、线程、表情回应、投票、置顶、提醒、定时与历史分页）；
/// - 附件与投票均解析为结构化模型，支持 .jfif 图像识别；
/// - 附件下载通过托管流安全释放 HTTP 响应与 API 客户端。
/// </summary>
public sealed class DsmChatRepository(Func<NasProfile, DsmApiClient> clientFactory) : IChatRepository
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jfif", "png", "gif", "heic", "heif", "hif", "webp", "bmp", "tif", "tiff",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mov", "m4v", "webm", "mkv", "avi",
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "aac", "m4a", "mp3", "wav", "ogg", "oga", "flac", "opus", "wma",
    };

    public async Task<IReadOnlyList<ChatUser>> ListUsersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.User", 1, 3);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseUsers(data);
    }

    internal static IReadOnlyList<ChatUser> ParseUsers(JsonElement data)
    {
        var list = new List<ChatUser>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "users", "user", "list", "items"))
        {
            foreach (var u in arr.EnumerateArray())
            {
                list.Add(new ChatUser(
                    UserId: (int)DsmServiceJson.ReadLong(u, "user_id", "id"),
                    DsmUid: (int)DsmServiceJson.ReadLong(u, "dsm_uid"),
                    Username: DsmServiceJson.ReadString(u, "username") ?? string.Empty,
                    Nickname: DsmServiceJson.ReadString(u, "nickname", "display_name", "username") ?? string.Empty,
                    IsDeleted: DsmServiceJson.ReadBool(u, "deleted"),
                    IsDisabled: DsmServiceJson.ReadBool(u, "is_disabled", "disabled"))
                {
                    Status = DsmServiceJson.ReadString(u, "status") ?? string.Empty,
                });
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<ChatChannel>> ListChannelsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Channel", 1, 5);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", cap.SelectedVersion!.Value, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return ParseChannels(data);
    }

    internal static IReadOnlyList<ChatChannel> ParseChannels(JsonElement data)
    {
        var list = new List<ChatChannel>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "channels", "list", "items"))
        {
            foreach (var c in arr.EnumerateArray())
            {
                var id = DsmServiceJson.ReadString(c, "channel_id", "id");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                var memberIds = new List<int>();
                if (DsmServiceJson.TryGetArray(c, out var membersArr, "members", "member_ids"))
                {
                    foreach (var m in membersArr.EnumerateArray())
                    {
                        if (m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var mid))
                        {
                            memberIds.Add(mid);
                        }
                        else if (m.ValueKind == JsonValueKind.String && int.TryParse(m.GetString(), out var strMid))
                        {
                            memberIds.Add(strMid);
                        }
                        else if (m.ValueKind == JsonValueKind.Object)
                        {
                            var uid = (int)DsmServiceJson.ReadLong(m, "user_id", "id");
                            if (uid > 0)
                            {
                                memberIds.Add(uid);
                            }
                        }
                    }
                }

                list.Add(new ChatChannel(
                    ChannelId: id,
                    Name: DsmServiceJson.ReadString(c, "name", "channel_name") ?? string.Empty,
                    Purpose: DsmServiceJson.ReadString(c, "purpose") ?? string.Empty,
                    ChannelType: DsmServiceJson.ReadString(c, "type", "channel_type") ?? "private",
                    IsEncrypted: DsmServiceJson.ReadBool(c, "encrypted", "is_encrypted"),
                    IsJoined: DsmServiceJson.ReadBool(c, "is_joined"),
                    IsStarred: DsmServiceJson.ReadBool(c, "is_star"),
                    LastPostAt: DsmServiceJson.ReadLong(c, "last_post_at"),
                    LastViewAt: DsmServiceJson.ReadLong(c, "last_view_at"),
                    UnreadCount: (int)DsmServiceJson.ReadLong(c, "unread"),
                    UnreadMentionCount: (int)DsmServiceJson.ReadLong(c, "unread_mention", "unread_mention_count"),
                    MemberCount: (int)DsmServiceJson.ReadLong(c, "total_member_count", "member_count"),
                    MemberIds: memberIds));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<ChatPost>> ListPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string threadId = "0", int prevCount = 50, int nextCount = 0, string? anchorPostId = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        var parameters = new Dictionary<string, string>
        {
            ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
            ["thread_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, threadId),
            ["prev_count"] = Math.Max(0, prevCount).ToString(CultureInfo.InvariantCulture),
            ["next_count"] = Math.Max(0, nextCount).ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(anchorPostId))
        {
            parameters["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, anchorPostId);
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 5, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return ParsePosts(data, "posts", channelId);
    }

    public async Task<IReadOnlyList<ChatPost>> ListPostsBeforeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string beforePostId, int prevCount = 50, string threadId = "0", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(beforePostId))
        {
            return [];
        }

        var posts = await ListPostsAsync(
            profile, capabilities, session, channelId, threadId,
            prevCount: Math.Max(1, prevCount), nextCount: 0, anchorPostId: beforePostId, ct: ct).ConfigureAwait(false);

        // v5 分页响应可能包含定位消息本身，过滤掉锚点消息防止列表重复。
        return posts.Where(p => !string.Equals(p.PostId, beforePostId, StringComparison.Ordinal)).ToArray();
    }

    public async Task<IReadOnlyList<ChatPost>> SearchPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string keyword, IReadOnlyList<int>? channelIds = null, int offset = 0, int limit = 50, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        var parameters = new Dictionary<string, string>
        {
            ["keyword"] = DsmServiceJson.EncodeString(cap.RequestFormat, keyword),
            ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
            ["limit"] = Math.Clamp(limit, 1, 200).ToString(CultureInfo.InvariantCulture),
            ["in"] = channelIds is { Count: > 0 } ? JsonSerializer.Serialize(channelIds) : "[]",
        };

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "search", 5, cap.RequestFormat,
            parameters, session, cancellationToken: ct).ConfigureAwait(false);

        return ParsePosts(data, "search_results");
    }

    public async Task<ChatAdminSettings> ReadAdminSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Admin.Setting", 3, 4);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 3, cap.RequestFormat,
            session: session, cancellationToken: ct).ConfigureAwait(false);

        return new ChatAdminSettings(
            AllowEditMessage: DsmServiceJson.ReadBool(data, "allow_edit_message"),
            AllowEditWithinMinutes: (int)DsmServiceJson.ReadLong(data, "allow_edit_message_time_within_min"),
            AllowReadStatus: DsmServiceJson.ReadBool(data, "allow_read_status"),
            AllowPcUpload: DsmServiceJson.ReadBool(data, "allow_pc_upload"),
            FileSizeLimitBytes: DsmServiceJson.ReadLong(data, "file_size_limit"));
    }

    public async Task<(string? PostId, MutationResult Result)> SendTextMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string message, string? threadId = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        var parameters = new Dictionary<string, string>
        {
            ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
            ["message"] = DsmServiceJson.EncodeString(cap.RequestFormat, message),
        };
        if (!string.IsNullOrEmpty(threadId) && threadId != "0")
        {
            parameters["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "normal");
            parameters["is_thread"] = "false";
            parameters["thread_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, threadId);
        }

        using var client = clientFactory(profile);
        try
        {
            var data = await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "create", 5, cap.RequestFormat,
                parameters, session, cancellationToken: ct).ConfigureAwait(false);

            var postId = DsmServiceJson.ReadString(data, "post_id", "id");
            if (string.IsNullOrEmpty(postId))
            {
                return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "chat.send", true, true, new MutationResultCounts(0, 0, 1)));
            }

            return (postId, new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.send", true, true, new MutationResultCounts(1, 0, 0)));
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            // 无回执禁止凭相似正文重发，标记为未知待只读回查。
            return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "chat.send", true, true, new MutationResultCounts(0, 0, 1), MutationErrorCategory.Network, ex.SafeMessageKey));
        }
    }

    public async Task<(string? PostId, MutationResult Result)> SendAttachmentAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string fileName, Stream fileStream, string? caption = null, string? threadId = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        var fields = new Dictionary<string, string>
        {
            ["channel_id"] = channelId,
            ["type"] = "file",
            ["is_thread"] = "false",
        };
        if (!string.IsNullOrEmpty(caption))
        {
            fields["message"] = caption;
        }
        if (!string.IsNullOrEmpty(threadId) && threadId != "0")
        {
            fields["thread_id"] = threadId;
        }

        using var client = clientFactory(profile);
        try
        {
            var data = await client.SendMultipartAsync(
                profile, cap.Path, cap.Name, "create", 5, fields, "file", fileName, fileStream, session, cancellationToken: ct)
                .ConfigureAwait(false);

            var postId = DsmServiceJson.ReadString(data, "post_id", "id");
            var status = string.IsNullOrEmpty(postId) ? MutationResultStatus.SubmittedButUnverified : MutationResultStatus.ConfirmedSuccess;
            var counts = string.IsNullOrEmpty(postId) ? new MutationResultCounts(0, 0, 1) : new MutationResultCounts(1, 0, 0);
            return (postId, new MutationResult(status, "chat.send_file", true, true, counts));
        }
        catch (AppErrorException ex) when (ex.IsRetryable)
        {
            // 上传请求超时或网络抖动时可能已落盘，返回 SubmittedButUnverified 避免用户重复上传同一附件。
            return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "chat.send_file", true, true, new MutationResultCounts(0, 0, 1), MutationErrorCategory.Network, ex.SafeMessageKey));
        }
    }

    public async Task<MutationResult> EditMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string postId, string newMessage, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 8, 8);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 8, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["message"] = DsmServiceJson.EncodeString(cap.RequestFormat, newMessage),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.edit", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 5, cap.RequestFormat,
            new Dictionary<string, string> { ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> SetPinnedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string postId, bool pinned, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, pinned ? "pin" : "unpin", 5, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, pinned ? "chat.pin" : "chat.unpin", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> ForwardMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, IReadOnlyList<string> targetChannelIds, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        // 遵循 chat.md 规范：forward 的 channel_ids 为数字数组而非字符串数组。
        var numericIds = new List<long>(targetChannelIds.Count);
        foreach (var id in targetChannelIds)
        {
            if (long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                numericIds.Add(parsed);
            }
        }

        var encodedChannels = numericIds.Count == targetChannelIds.Count
            ? JsonSerializer.Serialize(numericIds)
            : JsonSerializer.Serialize(targetChannelIds);

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "forward", 5, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["channel_ids"] = encodedChannels,
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.forward", true, true, new MutationResultCounts(targetChannelIds.Count, 0, 0));
    }

    public async Task<MutationResult> MarkChannelViewedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, long lastViewAt, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Channel", 2, 5);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "view", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
                ["last_view_at"] = lastViewAt.ToString(CultureInfo.InvariantCulture),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.view", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> CloseChannelAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Channel", 5, 5);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "close", 5, cap.RequestFormat,
            new Dictionary<string, string> { ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.close_channel", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<ChatVoteChoice>> GetVoteChoicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Vote", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get_choices", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        var list = new List<ChatVoteChoice>();
        if (DsmServiceJson.TryGetArray(data, out var arr, "choices", "options"))
        {
            foreach (var c in arr.EnumerateArray())
            {
                list.Add(new ChatVoteChoice(
                    DsmServiceJson.ReadString(c, "choice_id", "option_id", "id") ?? string.Empty,
                    DsmServiceJson.ReadString(c, "text", "choice", "name", "title") ?? string.Empty,
                    (int)DsmServiceJson.ReadLong(c, "count", "vote_count", "votes"),
                    DsmServiceJson.ReadBool(c, "selected", "is_selected", "is_voted"),
                    ReadIntArray(c, "voters", "voter_ids")));
            }
        }

        return list;
    }

    public async Task<MutationResult> CastVoteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, IReadOnlyList<string> choiceIds, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Vote", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "vote", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["choice_ids"] = JsonSerializer.Serialize(choiceIds),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.vote", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<(ChatChannel? Channel, MutationResult Result)> CreateDirectChannelAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int userId, CancellationToken ct = default)
    {
        if (userId <= 0)
        {
            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "chat.create_direct", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        // 先核对是否已有同对端未加密双人会话，避免重复创建。
        var existingChannels = await ListChannelsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var existing = existingChannels.FirstOrDefault(c =>
            !c.IsEncrypted &&
            (string.Equals(c.ChannelType, "direct", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.ChannelType, "anonymous", StringComparison.OrdinalIgnoreCase)) &&
            c.MemberIds is not null &&
            c.MemberIds.Contains(userId) &&
            c.MemberIds.Count <= 2);
        if (existing is not null)
        {
            return (existing, new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.create_direct", true, false, new MutationResultCounts(1, 0, 0)));
        }

        var cap = capabilities.Require("SYNO.Chat.Channel.Anonymous", 2, 2);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "initiate", 2, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["user_ids"] = JsonSerializer.Serialize(new[] { userId.ToString(CultureInfo.InvariantCulture) }),
                ["encrypted"] = "false",
                ["channel_key_encs"] = "[]",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var createdId = DsmServiceJson.ReadString(data, "channel_id", "id");
        var refreshed = await ListChannelsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var matched = !string.IsNullOrEmpty(createdId)
            ? refreshed.FirstOrDefault(c => string.Equals(c.ChannelId, createdId, StringComparison.Ordinal))
            : refreshed.FirstOrDefault(c => !c.IsEncrypted && c.MemberIds is not null && c.MemberIds.Contains(userId) && c.MemberIds.Count <= 2);

        if (matched is not null)
        {
            return (matched, new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.create_direct", true, true, new MutationResultCounts(1, 0, 0)));
        }

        return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "chat.create_direct", true, true, new MutationResultCounts(0, 0, 1)));
    }

    public async Task<(ChatChannel? Channel, MutationResult Result)> CreatePrivateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, IReadOnlyList<int> userIds, CancellationToken ct = default)
    {
        var trimmedName = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "chat.create_group", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        var cap = capabilities.Require("SYNO.Chat.Channel.Named", 1, 1);
        using var client = clientFactory(profile);
        var createData = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["name"] = DsmServiceJson.EncodeString(cap.RequestFormat, trimmedName),
                ["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, "private"),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var channelId = DsmServiceJson.ReadString(createData, "channel_id", "id");
        if (string.IsNullOrEmpty(channelId))
        {
            return (null, new MutationResult(MutationResultStatus.SubmittedButUnverified, "chat.create_group", true, true, new MutationResultCounts(0, 0, 1)));
        }

        // 第二步：加入已创建群聊；第三步：邀请成员（部分失败不回滚已创建群聊）。
        var partialFailed = 0;
        try
        {
            await client.SendJsonAsync(
                profile, cap.Path, cap.Name, "join", 1, cap.RequestFormat,
                new Dictionary<string, string> { ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId) },
                session, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (AppErrorException)
        {
            partialFailed++;
        }

        var distinctMembers = userIds.Where(static id => id > 0).Distinct().ToArray();
        if (distinctMembers.Length > 0)
        {
            try
            {
                await client.SendJsonAsync(
                    profile, cap.Path, cap.Name, "invite", 1, cap.RequestFormat,
                    new Dictionary<string, string>
                    {
                        ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
                        ["user_ids"] = JsonSerializer.Serialize(distinctMembers.Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray()),
                        ["channel_key_encs"] = "[]",
                    },
                    session, cancellationToken: ct).ConfigureAwait(false);
            }
            catch (AppErrorException)
            {
                partialFailed++;
            }
        }

        var channels = await ListChannelsAsync(profile, capabilities, session, ct).ConfigureAwait(false);
        var created = channels.FirstOrDefault(c => string.Equals(c.ChannelId, channelId, StringComparison.Ordinal))
            ?? new ChatChannel(channelId, trimmedName, string.Empty, "private", false, true, false, 0, 0, 0, 0, distinctMembers.Length + 1, distinctMembers);

        var result = partialFailed > 0
            ? new MutationResult(MutationResultStatus.PartialSuccess, "chat.create_group", true, true, new MutationResultCounts(1, partialFailed, 0))
            : new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.create_group", true, true, new MutationResultCounts(1, 0, 0));

        return (created, result);
    }

    public async Task<IReadOnlyList<int>> ListChannelMembersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Channel.Member", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "get", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var broken = new HashSet<int>();
        if (DsmServiceJson.TryGetArray(data, out var brokenArr, "broken_user_ids"))
        {
            foreach (var item in brokenArr.EnumerateArray())
            {
                if (TryParseUserIdElement(item, out var brokenId))
                {
                    broken.Add(brokenId);
                }
            }
        }

        var members = new List<int>();
        if (DsmServiceJson.TryGetArray(data, out var idsArr, "user_ids", "members"))
        {
            foreach (var item in idsArr.EnumerateArray())
            {
                if (TryParseUserIdElement(item, out var uid) && !broken.Contains(uid) && !members.Contains(uid))
                {
                    members.Add(uid);
                }
            }
        }

        return members;
    }

    public async Task<Stream> OpenAttachmentStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string? fileId = null, bool thumbnail = false, string thumbnailType = "sm",
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.File", 2, 2);
        // 对齐 macOS 与 contracts/request-fixtures/chat/save-attachment：
        // SYNO.Chat.Post.File.get v2 仅接收 post_id，严禁传入伪造或多余的 file_id（否则 DSM 拒绝并返回 101/120）。
        var parameters = new Dictionary<string, string>
        {
            ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
        };
        if (thumbnail)
        {
            var normalizedThumb = thumbnailType is "lg" or "sm" ? thumbnailType : "sm";
            parameters["type"] = DsmServiceJson.EncodeString(cap.RequestFormat, normalizedThumb);
        }

        RangeHeaderValue? range = rangeStart is not null
            ? new RangeHeaderValue(rangeStart, rangeEnd)
            : null;

        var client = clientFactory(profile);
        try
        {
            return await client.SendStreamOwnedAsync(
                profile, cap.Path, cap.Name, thumbnail ? "thumbnail" : "get", 2, cap.RequestFormat,
                parameters, session, HttpMethod.Get, range: range, cancellationToken: ct, extraOwner: client).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<IReadOnlyList<ChatPost>> ListThreadPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string rootPostId, int prevCount = 50, string? anchorPostId = null, CancellationToken ct = default)
    {
        // 线程初始页不传根 post_id，仅传 thread_id=rootPostId。
        var posts = await ListPostsAsync(
            profile, capabilities, session, channelId, threadId: rootPostId,
            prevCount: prevCount, nextCount: 0, anchorPostId: anchorPostId, ct: ct).ConfigureAwait(false);

        return posts.Where(p => !string.Equals(p.PostId, rootPostId, StringComparison.Ordinal)).ToArray();
    }

    public Task<(string? PostId, MutationResult Result)> ReplyThreadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string rootPostId, string message, CancellationToken ct = default) =>
        SendTextMessageAsync(profile, capabilities, session, channelId, message, threadId: rootPostId, ct: ct);

    public async Task<MutationResult> AddReactionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string emoji, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Chat.Post.Reaction", out var cap))
        {
            return new MutationResult(MutationResultStatus.Unsupported, "chat.reaction_add", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unsupported);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["reaction"] = DsmServiceJson.EncodeString(cap.RequestFormat, emoji),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.reaction_add", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> RemoveReactionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string emoji, CancellationToken ct = default)
    {
        if (!capabilities.TryFind("SYNO.Chat.Post.Reaction", out var cap))
        {
            return new MutationResult(MutationResultStatus.Unsupported, "chat.reaction_remove", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Unsupported);
        }

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["reaction"] = DsmServiceJson.EncodeString(cap.RequestFormat, emoji),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.reaction_remove", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<(string? PostId, MutationResult Result)> CreatePollAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string question, IReadOnlyList<string> options,
        bool multiSelect = false, bool anonymous = false, long expireAtMs = 0, CancellationToken ct = default)
    {
        var validOptions = options.Select(static o => o.Trim()).Where(static o => o.Length > 0).ToArray();
        if (string.IsNullOrWhiteSpace(question) || validOptions.Length < 2)
        {
            return (null, new MutationResult(MutationResultStatus.ConfirmedFailure, "chat.poll_create", false, false, new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation));
        }

        var cap = capabilities.Require("SYNO.Chat.Post.Vote", 1, 1);
        var choicesPayload = JsonSerializer.Serialize(validOptions.Select(static text => new { text }).ToArray());
        var optionsPayload = JsonSerializer.Serialize(new
        {
            add_option = false,
            anonymous,
            multiple = multiSelect,
            expire_at = Math.Max(0, expireAtMs),
        });

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
                ["message"] = DsmServiceJson.EncodeString(cap.RequestFormat, question.Trim()),
                ["choices"] = choicesPayload,
                ["options"] = optionsPayload,
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var postId = DsmServiceJson.ReadString(data, "post_id", "id");
        var status = string.IsNullOrEmpty(postId) ? MutationResultStatus.SubmittedButUnverified : MutationResultStatus.ConfirmedSuccess;
        var counts = string.IsNullOrEmpty(postId) ? new MutationResultCounts(0, 0, 1) : new MutationResultCounts(1, 0, 0);
        return (postId, new MutationResult(status, "chat.poll_create", true, true, counts));
    }

    public async Task<IReadOnlyList<ChatPost>> ListPinnedPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, int offset = 0, int limit = 100, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post", 5, 8);
        var inParam = long.TryParse(channelId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericChannelId)
            ? JsonSerializer.Serialize(new[] { numericChannelId })
            : JsonSerializer.Serialize(new[] { channelId });

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "search", 5, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["in"] = inParam,
                ["has"] = """["pin"]""",
                ["offset"] = Math.Max(0, offset).ToString(CultureInfo.InvariantCulture),
                ["limit"] = Math.Clamp(limit, 1, 200).ToString(CultureInfo.InvariantCulture),
                ["sort_by"] = DsmServiceJson.EncodeString(cap.RequestFormat, "last_pin_at"),
                ["sort_by_array"] = """["is_sticky","last_pin_at"]""",
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var posts = ParsePosts(data, "search_results", channelId);
        return posts.Select(static p => p with { IsPinned = true }).ToArray();
    }

    public async Task<IReadOnlyList<ChatReminderItem>> ListRemindersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Reminder", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseReminders(data, channelId);
    }

    public async Task<MutationResult> CreateReminderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, long remindAtMs, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Reminder", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "set", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
                ["remind_at"] = DsmServiceJson.EncodeString(cap.RequestFormat, remindAtMs.ToString(CultureInfo.InvariantCulture)),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.reminder_set", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<MutationResult> DeleteReminderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Reminder", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["post_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, postId),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.reminder_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    public async Task<IReadOnlyList<ChatScheduledPostItem>> ListScheduledMessagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Schedule", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "list", 1, cap.RequestFormat,
            new Dictionary<string, string> { ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId) },
            session, cancellationToken: ct).ConfigureAwait(false);

        return ParseScheduledMessages(data, channelId);
    }

    public async Task<(string? CronJobId, MutationResult Result)> CreateScheduledMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string message, long sendAtMs, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Schedule", 1, 1);
        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "create", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["channel_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, channelId),
                ["message"] = DsmServiceJson.EncodeString(cap.RequestFormat, message),
                ["send_at"] = DsmServiceJson.EncodeString(cap.RequestFormat, sendAtMs.ToString(CultureInfo.InvariantCulture)),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        var cronJobId = DsmServiceJson.ReadString(data, "cronjob_id", "schedule_id", "id");
        var status = string.IsNullOrEmpty(cronJobId) ? MutationResultStatus.SubmittedButUnverified : MutationResultStatus.ConfirmedSuccess;
        var counts = string.IsNullOrEmpty(cronJobId) ? new MutationResultCounts(0, 0, 1) : new MutationResultCounts(1, 0, 0);
        return (cronJobId, new MutationResult(status, "chat.schedule_create", true, true, counts));
    }

    public async Task<MutationResult> DeleteScheduledMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string cronJobId, CancellationToken ct = default)
    {
        var cap = capabilities.Require("SYNO.Chat.Post.Schedule", 1, 1);
        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile, cap.Path, cap.Name, "delete", 1, cap.RequestFormat,
            new Dictionary<string, string>
            {
                ["cronjob_id"] = DsmServiceJson.EncodeString(cap.RequestFormat, cronJobId),
            },
            session, cancellationToken: ct).ConfigureAwait(false);

        return new MutationResult(MutationResultStatus.ConfirmedSuccess, "chat.schedule_delete", true, true, new MutationResultCounts(1, 0, 0));
    }

    internal static IReadOnlyList<ChatPost> ParsePosts(JsonElement data, string propertyName, string? fallbackChannelId = null)
    {
        JsonElement arr;
        if (data.ValueKind == JsonValueKind.Array)
        {
            arr = data;
        }
        else if (data.ValueKind == JsonValueKind.Object &&
                 data.TryGetProperty(propertyName, out var found) &&
                 found.ValueKind == JsonValueKind.Array)
        {
            arr = found;
        }
        else if (!DsmServiceJson.TryGetArray(data, out arr, "posts", "search_results", "items"))
        {
            return [];
        }

        var list = new List<ChatPost>();
        foreach (var p in arr.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var postId = DsmServiceJson.ReadString(p, "post_id", "id");
            if (string.IsNullOrEmpty(postId))
            {
                continue;
            }

            var createAt = DsmServiceJson.ReadLong(p, "create_at", "created_at", "timestamp");
            var explicitEditAt = DsmServiceJson.ReadLong(p, "edit_at");
            var updateAt = DsmServiceJson.ReadLong(p, "update_at");
            var resolvedEditAt = explicitEditAt > 0 ? explicitEditAt : (updateAt > createAt ? updateAt : 0);
            var deleteAt = DsmServiceJson.ReadLong(p, "delete_at");
            var message = DsmServiceJson.ReadString(p, "message", "text", "content") ?? string.Empty;

            var attachments = ParseAttachments(p, postId);
            var reactions = ParseReactions(p);
            var poll = ParsePollSummary(p, postId);

            // 真实 Synology Chat 的机器人 / Webhook / 系统消息常将正文放在 props.attachments 或 system_message 中，message 为空串。
            if (string.IsNullOrWhiteSpace(message) && deleteAt <= 0 && poll is null)
            {
                message = ExtractBotOrSystemMessage(p);
            }

            var isEncrypted = DsmServiceJson.ReadBool(p, "is_encrypted", "encrypted");
            // 对齐 macOS DsmChatRepository：过滤附件/置顶等操作产生的无正文、无附件、无投票、非加密辅助记录，不展示空系统占位气泡。
            if (string.IsNullOrWhiteSpace(message) && deleteAt <= 0 && attachments.Count == 0 && poll is null && !isEncrypted)
            {
                continue;
            }
            var commentCount = (int)DsmServiceJson.ReadLong(p, "comment_count");
            var replyCount = (int)DsmServiceJson.ReadLong(p, "reply_count");
            var threadReplyCount = replyCount > 0 ? replyCount : commentCount;
            var isSticky = DsmServiceJson.ReadBool(p, "is_sticky");
            var isPinned = isSticky || DsmServiceJson.ReadBool(p, "is_pin", "is_pinned") || DsmServiceJson.ReadLong(p, "last_pin_at") > 0;
            var reminderId = DsmServiceJson.ReadString(p, "reminder_id");

            list.Add(new ChatPost(
                PostId: postId,
                ChannelId: DsmServiceJson.ReadString(p, "channel_id", "conversation_id") ?? fallbackChannelId ?? string.Empty,
                CreatorId: (int)DsmServiceJson.ReadLong(p, "creator_id", "user_id", "sender_id"),
                Message: message,
                PostType: DsmServiceJson.ReadString(p, "type") ?? "normal",
                CreatedAt: createAt,
                EditedAt: resolvedEditAt > 0 ? resolvedEditAt : null,
                DeletedAt: deleteAt > 0 ? deleteAt : null,
                IsStarred: DsmServiceJson.ReadBool(p, "is_star"),
                IsSticky: isSticky,
                CommentCount: commentCount,
                ThreadId: DsmServiceJson.ReadString(p, "thread_id"))
            {
                Attachments = attachments,
                Reactions = reactions,
                ThreadReplyCount = threadReplyCount,
                IsPinned = isPinned,
                IsEdited = resolvedEditAt > 0,
                Poll = poll,
                ReminderId = reminderId,
            });
        }

        return list;
    }

    internal static ChatAttachmentKind ClassifyAttachmentKind(string fileName, string? mimeType, string? explicitExtension = null, bool isVoice = false)
    {
        if (isVoice)
        {
            return ChatAttachmentKind.Audio;
        }

        if (!string.IsNullOrWhiteSpace(mimeType))
        {
            if (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return ChatAttachmentKind.Image;
            }

            if (mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                return ChatAttachmentKind.Video;
            }

            if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            {
                return ChatAttachmentKind.Audio;
            }
        }

        var ext = !string.IsNullOrWhiteSpace(explicitExtension)
            ? explicitExtension.Trim().TrimStart('.')
            : Path.GetExtension(fileName).TrimStart('.');

        if (ImageExtensions.Contains(ext))
        {
            return ChatAttachmentKind.Image;
        }

        if (VideoExtensions.Contains(ext))
        {
            return ChatAttachmentKind.Video;
        }

        if (AudioExtensions.Contains(ext))
        {
            return ChatAttachmentKind.Audio;
        }

        return ChatAttachmentKind.File;
    }

    private static IReadOnlyList<ChatAttachment> ParseAttachments(JsonElement post, string postId)
    {
        var rawItems = new List<JsonElement>();
        if (DsmServiceJson.TryGetArray(post, out var filesArr, "files", "file_props"))
        {
            foreach (var item in filesArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    rawItems.Add(item);
                }
            }
        }
        else if (DsmServiceJson.TryGetArray(post, out var attArr, "attachments"))
        {
            foreach (var item in attArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && IsFileAttachmentObject(item))
                {
                    rawItems.Add(item);
                }
            }
        }
        else if (post.TryGetProperty("file_props", out var fileProps))
        {
            var unwrapped = TryUnwrapJsonObject(fileProps);
            if (unwrapped.ValueKind == JsonValueKind.Object && unwrapped.EnumerateObject().Any())
            {
                // 真实 DSM Chat Post.list v5 的 file_props 可为单个对象或 JSON 编码字符串。
                rawItems.Add(unwrapped);
            }
        }
        else if (post.TryGetProperty("props", out var propsEl))
        {
            var propsObj = TryUnwrapJsonObject(propsEl);
            if (propsObj.ValueKind == JsonValueKind.Object && propsObj.TryGetProperty("file_props", out var nestedFileProps))
            {
                var unwrapped = TryUnwrapJsonObject(nestedFileProps);
                if (unwrapped.ValueKind == JsonValueKind.Object && unwrapped.EnumerateObject().Any())
                {
                    rawItems.Add(unwrapped);
                }
            }
        }

        if (rawItems.Count == 0)
        {
            return [];
        }

        var result = new List<ChatAttachment>(rawItems.Count);
        for (var i = 0; i < rawItems.Count; i++)
        {
            var file = rawItems[i];
            var fileName = DsmServiceJson.ReadString(file, "name", "file_name", "filename", "title") ?? $"attachment-{i + 1}";
            var mimeType = DsmServiceJson.ReadString(file, "content_type", "mime_type", "media_type");
            // 仅读取显式后缀字段，不读取语义分类 type（避免 type=file 覆盖 .mp4/.jpg 文件名后缀）。
            var ext = DsmServiceJson.ReadString(file, "extension", "ext");
            var isVoice = DsmServiceJson.ReadBool(file, "is_voice");
            var kind = ClassifyAttachmentKind(fileName, mimeType, ext, isVoice);
            var fileId = DsmServiceJson.ReadString(file, "file_id", "id", "uuid") ?? $"{postId}-attachment-{i}";
            var size = Math.Max(0, DsmServiceJson.ReadLong(file, "size", "file_size", "bytes"));
            var duration = DsmServiceJson.ReadNullableLong(file, "duration_ms", "duration");
            var downloadParams = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["post_id"] = postId,
            };
            var thumbnailUrl = kind is ChatAttachmentKind.Image or ChatAttachmentKind.Video
                ? $"entry.cgi?api=SYNO.Chat.Post.File&version=2&method=thumbnail&post_id={Uri.EscapeDataString(JsonSerializer.Serialize(postId))}&type={Uri.EscapeDataString("\"sm\"")}"
                : null;

            result.Add(new ChatAttachment(
                FileId: fileId,
                FileName: fileName,
                FileSize: size,
                MimeType: mimeType,
                Kind: kind,
                ThumbnailUrl: thumbnailUrl,
                DownloadParams: downloadParams,
                DurationMs: duration is >= 0 ? duration : null));
        }

        return result;
    }

    private static IReadOnlyList<ChatReaction> ParseReactions(JsonElement post)
    {
        if (!post.TryGetProperty("reactions", out var reactionsProp))
        {
            return [];
        }

        var list = new List<ChatReaction>();
        if (reactionsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in reactionsProp.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var emoji = DsmServiceJson.ReadString(r, "reaction", "emoji", "name");
                if (string.IsNullOrWhiteSpace(emoji))
                {
                    continue;
                }

                var count = (int)Math.Max(0, DsmServiceJson.ReadLong(r, "count"));
                if (count == 0 && DsmServiceJson.TryGetArray(r, out var usersArr, "user_ids", "users"))
                {
                    count = usersArr.GetArrayLength();
                }

                list.Add(new ChatReaction(emoji, count, DsmServiceJson.ReadBool(r, "selected", "is_mine", "reacted")));
            }
        }
        else if (reactionsProp.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in reactionsProp.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    list.Add(new ChatReaction(prop.Name, prop.Value.GetArrayLength(), false));
                }
                else if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var count))
                {
                    list.Add(new ChatReaction(prop.Name, Math.Max(0, count), false));
                }
            }
        }

        return list;
    }

    private static ChatPollSummary? ParsePollSummary(JsonElement post, string postId)
    {
        JsonElement pollObj = default;
        if (post.TryGetProperty("props", out var propsEl))
        {
            var propsObj = TryUnwrapJsonObject(propsEl);
            if (propsObj.ValueKind == JsonValueKind.Object && propsObj.TryGetProperty("vote", out var voteEl))
            {
                pollObj = TryUnwrapJsonObject(voteEl);
            }
        }

        if (pollObj.ValueKind != JsonValueKind.Object)
        {
            foreach (var key in new[] { "vote", "poll", "vote_info" })
            {
                if (post.TryGetProperty(key, out var candidate))
                {
                    var unwrapped = TryUnwrapJsonObject(candidate);
                    if (unwrapped.ValueKind == JsonValueKind.Object)
                    {
                        pollObj = unwrapped;
                        break;
                    }
                }
            }
        }

        if (pollObj.ValueKind != JsonValueKind.Object ||
            !DsmServiceJson.TryGetArray(pollObj, out var choicesArr, "choices", "options") ||
            choicesArr.GetArrayLength() == 0)
        {
            return null;
        }

        var choices = new List<ChatVoteChoice>();
        var idx = 0;
        foreach (var item in choicesArr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                var id = DsmServiceJson.ReadString(item, "choice_id", "option_id", "id") ?? $"{postId}-choice-{idx}";
                var text = DsmServiceJson.ReadString(item, "text", "choice", "name", "title") ?? string.Empty;
                var count = (int)Math.Max(0, DsmServiceJson.ReadLong(item, "count", "vote_count", "votes"));
                var selected = DsmServiceJson.ReadBool(item, "selected", "is_selected", "is_voted", "voted");
                var voters = ReadIntArray(item, "voters", "voter_ids");
                choices.Add(new ChatVoteChoice(id, text, count, selected, voters));
            }
            else if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } label)
            {
                choices.Add(new ChatVoteChoice($"{postId}-choice-{idx}", label, 0, false));
            }

            idx++;
        }

        if (choices.Count == 0)
        {
            return null;
        }

        var settingsObj = pollObj.TryGetProperty("options", out var optEl) && TryUnwrapJsonObject(optEl) is { ValueKind: JsonValueKind.Object } unwrappedOpt
            ? unwrappedOpt
            : pollObj;
        var question = DsmServiceJson.ReadString(pollObj, "message", "question", "title")
            ?? DsmServiceJson.ReadString(post, "message", "text", "content")
            ?? string.Empty;
        var state = DsmServiceJson.ReadString(pollObj, "state");
        var isClosed = !string.IsNullOrEmpty(state)
            ? !string.Equals(state, "open", StringComparison.OrdinalIgnoreCase)
            : DsmServiceJson.ReadBool(pollObj, "closed", "is_closed", "expired");
        var expireAt = DsmServiceJson.ReadLong(settingsObj, "expire_at", "close_at", "closes_at");

        return new ChatPollSummary(
            PollId: DsmServiceJson.ReadString(pollObj, "vote_id", "poll_id", "id") ?? postId,
            Question: question,
            AllowsMultipleSelection: DsmServiceJson.ReadBool(settingsObj, "multiple", "allow_multiple"),
            IsAnonymous: DsmServiceJson.ReadBool(settingsObj, "anonymous", "is_anonymous"),
            IsClosed: isClosed,
            ExpiresAtMs: expireAt > 0 ? expireAt : null,
            Choices: choices);
    }

    private static bool IsFileAttachmentObject(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        // 文件附件具备 file_id / file_name / filename / content_type / mime_type / size 等元数据；
        // 仅含 fallback / pretext / fields / text 的为机器人富文本卡片，不应误判为可下载文件。
        if (DsmServiceJson.ReadString(obj, "file_id", "file_name", "filename", "content_type", "mime_type", "media_type") is not null ||
            DsmServiceJson.ReadNullableLong(obj, "size", "file_size", "bytes") is not null)
        {
            return true;
        }

        if (DsmServiceJson.ReadString(obj, "fallback", "pretext", "text", "author_name") is not null ||
            DsmServiceJson.TryGetArray(obj, out _, "fields"))
        {
            return false;
        }

        return DsmServiceJson.ReadString(obj, "name") is not null;
    }

    internal static string ExtractBotOrSystemMessage(JsonElement post)
    {
        var segments = new List<string>();

        static void AppendLine(List<string> target, string? value)
        {
            var trimmed = value?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && !target.Contains(trimmed, StringComparer.Ordinal))
            {
                target.Add(trimmed);
            }
        }

        static void ExtractRichAttachments(JsonElement container, List<string> target)
        {
            if (!container.TryGetProperty("attachments", out var attProp))
            {
                return;
            }

            var attArray = TryUnwrapJsonArray(attProp);
            if (attArray.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in attArray.EnumerateArray())
            {
                var attObj = TryUnwrapJsonObject(item);
                if (attObj.ValueKind != JsonValueKind.Object || IsFileAttachmentObject(attObj))
                {
                    continue;
                }

                var itemLines = new List<string>();
                AppendLine(itemLines, DsmServiceJson.ReadString(attObj, "pretext"));
                AppendLine(itemLines, DsmServiceJson.ReadString(attObj, "author_name"));
                AppendLine(itemLines, DsmServiceJson.ReadString(attObj, "title"));
                AppendLine(itemLines, DsmServiceJson.ReadString(attObj, "text", "body", "description"));

                if (DsmServiceJson.TryGetArray(attObj, out var fieldsArr, "fields"))
                {
                    foreach (var field in fieldsArr.EnumerateArray())
                    {
                        if (field.ValueKind != JsonValueKind.Object) continue;
                        var fTitle = DsmServiceJson.ReadString(field, "title", "name", "key")?.Trim();
                        var fValue = DsmServiceJson.ReadString(field, "value", "text")?.Trim();
                        if (!string.IsNullOrEmpty(fTitle) && !string.IsNullOrEmpty(fValue))
                        {
                            AppendLine(itemLines, $"{fTitle}: {fValue}");
                        }
                        else
                        {
                            AppendLine(itemLines, !string.IsNullOrEmpty(fValue) ? fValue : fTitle);
                        }
                    }
                }

                // 若正文与标题均为空，回退至 Slack/Synology Bot 标准的 fallback 摘要字段。
                if (itemLines.Count == 0)
                {
                    AppendLine(itemLines, DsmServiceJson.ReadString(attObj, "fallback", "summary"));
                }

                if (itemLines.Count > 0)
                {
                    AppendLine(target, string.Join(Environment.NewLine, itemLines));
                }
            }
        }

        if (post.TryGetProperty("props", out var propsEl))
        {
            var propsObj = TryUnwrapJsonObject(propsEl);
            if (propsObj.ValueKind == JsonValueKind.Object)
            {
                ExtractRichAttachments(propsObj, segments);
                AppendLine(segments, DsmServiceJson.ReadString(
                    propsObj, "system_message", "message", "text", "title", "body", "description", "summary", "fallback"));
            }
        }

        if (segments.Count == 0)
        {
            ExtractRichAttachments(post, segments);
        }

        if (segments.Count == 0)
        {
            AppendLine(segments, DsmServiceJson.ReadString(post, "system_message", "fallback", "title", "summary"));
        }

        return string.Join(Environment.NewLine, segments);
    }

    private static JsonElement TryUnwrapJsonArray(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element;
        }

        if (element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > 1 } raw && raw.TrimStart().StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
                // 忽略非 JSON 文本
            }
        }

        return default;
    }

    private static JsonElement TryUnwrapJsonObject(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            return element;
        }

        if (element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > 1 } raw && raw.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
                // 忽略非 JSON 文本
            }
        }

        return default;
    }

    private static IReadOnlyList<ChatReminderItem> ParseReminders(JsonElement data, string fallbackChannelId)
    {
        var items = new List<JsonElement>();
        if (data.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(data.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object));
        }
        else if (DsmServiceJson.TryGetArray(data, out var arr, "reminders", "posts", "reminder_list", "items", "list", "results"))
        {
            items.AddRange(arr.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object));
        }
        else if (data.ValueKind == JsonValueKind.Object && DsmServiceJson.ReadString(data, "post_id", "message_id") is not null)
        {
            items.Add(data);
        }

        var result = new List<ChatReminderItem>(items.Count);
        foreach (var item in items)
        {
            var postId = DsmServiceJson.ReadString(item, "post_id", "message_id");
            if (string.IsNullOrEmpty(postId))
            {
                continue;
            }

            var remindAt = DsmServiceJson.ReadLong(item, "remind_at", "reminde_at", "reminder_at", "time");
            if (remindAt == 0 && item.TryGetProperty("props", out var props) && TryUnwrapJsonObject(props) is { ValueKind: JsonValueKind.Object } propsObj)
            {
                remindAt = DsmServiceJson.ReadLong(propsObj, "remind_at", "reminde_at", "reminder_at", "time");
            }

            result.Add(new ChatReminderItem(
                PostId: postId,
                ChannelId: DsmServiceJson.ReadString(item, "channel_id", "conversation_id") ?? fallbackChannelId,
                RemindAt: remindAt,
                PreviewText: DsmServiceJson.ReadString(item, "message", "text", "content") ?? string.Empty));
        }

        return result;
    }

    private static IReadOnlyList<ChatScheduledPostItem> ParseScheduledMessages(JsonElement data, string fallbackChannelId)
    {
        var items = new List<JsonElement>();
        if (data.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(data.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object));
        }
        else if (DsmServiceJson.TryGetArray(data, out var arr, "schedules", "schedule_posts", "scheduled_posts", "cronjobs", "items", "list", "results"))
        {
            items.AddRange(arr.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object));
        }
        else if (data.ValueKind == JsonValueKind.Object && DsmServiceJson.ReadString(data, "cronjob_id", "schedule_id", "id") is not null)
        {
            items.Add(data);
        }

        var result = new List<ChatScheduledPostItem>(items.Count);
        foreach (var item in items)
        {
            var cronJobId = DsmServiceJson.ReadString(item, "cronjob_id", "schedule_id", "id");
            if (string.IsNullOrEmpty(cronJobId))
            {
                continue;
            }

            result.Add(new ChatScheduledPostItem(
                CronJobId: cronJobId,
                ChannelId: DsmServiceJson.ReadString(item, "channel_id", "conversation_id") ?? fallbackChannelId,
                Message: DsmServiceJson.ReadString(item, "message", "text", "content") ?? string.Empty,
                SendAt: DsmServiceJson.ReadLong(item, "send_at", "scheduled_at", "time")));
        }

        return result;
    }

    private static bool TryParseUserIdElement(JsonElement item, out int userId)
    {
        if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out userId) && userId > 0)
        {
            return true;
        }

        if (item.ValueKind == JsonValueKind.String && int.TryParse(item.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out userId) && userId > 0)
        {
            return true;
        }

        if (item.ValueKind == JsonValueKind.Object)
        {
            var parsed = (int)DsmServiceJson.ReadLong(item, "user_id", "id");
            if (parsed > 0)
            {
                userId = parsed;
                return true;
            }
        }

        userId = 0;
        return false;
    }

    private static IReadOnlyList<int>? ReadIntArray(JsonElement obj, params string[] keys)
    {
        if (!DsmServiceJson.TryGetArray(obj, out var arr, keys))
        {
            return null;
        }

        var ids = new List<int>();
        foreach (var el in arr.EnumerateArray())
        {
            if (TryParseUserIdElement(el, out var id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
