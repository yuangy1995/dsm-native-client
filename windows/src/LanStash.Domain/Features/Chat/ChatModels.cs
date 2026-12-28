using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Chat;

/// <summary>Synology Chat 用户资料模型（保留原 6 个位置字段向后兼容，补充在线状态 status）。</summary>
public sealed record ChatUser(
    int UserId,
    int DsmUid,
    string Username,
    string Nickname,
    bool IsDeleted,
    bool IsDisabled)
{
    /// <summary>用户当前在线状态（例如 online / away / offline / dnd）。</summary>
    public string Status { get; init; } = string.Empty;
}

/// <summary>Synology Chat 会话模型。</summary>
public sealed record ChatChannel(
    string ChannelId,
    string Name,
    string Purpose,
    string ChannelType,
    bool IsEncrypted,
    bool IsJoined,
    bool IsStarred,
    long LastPostAt,
    long LastViewAt,
    int UnreadCount,
    int UnreadMentionCount,
    int MemberCount,
    IReadOnlyList<int>? MemberIds = null);

/// <summary>Chat 附件类型分类（含 .jfif 图像识别）。</summary>
public enum ChatAttachmentKind
{
    Image,
    Video,
    Audio,
    File,
}

/// <summary>结构化 Chat 消息附件描述。</summary>
public sealed record ChatAttachment(
    string FileId,
    string FileName,
    long FileSize,
    string? MimeType,
    ChatAttachmentKind Kind,
    string? ThumbnailUrl = null,
    IReadOnlyDictionary<string, string>? DownloadParams = null,
    long? DurationMs = null);

/// <summary>Chat 消息表情回应汇总。</summary>
public sealed record ChatReaction(
    string Emoji,
    int Count,
    bool SelectedByMe);

/// <summary>Chat 内嵌投票摘要模型。</summary>
public sealed record ChatPollSummary(
    string PollId,
    string Question,
    bool AllowsMultipleSelection,
    bool IsAnonymous,
    bool IsClosed,
    long? ExpiresAtMs,
    IReadOnlyList<ChatVoteChoice> Choices);

/// <summary>
/// Chat 消息模型：保留原有 12 个位置字段向后兼容，并通过 init 属性补充附件、回应、线程、置顶、编辑、投票与提醒信息。
/// </summary>
public sealed record ChatPost(
    string PostId,
    string ChannelId,
    int CreatorId,
    string Message,
    string PostType,
    long CreatedAt,
    long? EditedAt,
    long? DeletedAt,
    bool IsStarred,
    bool IsSticky,
    int CommentCount,
    string? ThreadId)
{
    /// <summary>结构化附件列表。</summary>
    public IReadOnlyList<ChatAttachment> Attachments { get; init; } = [];

    /// <summary>表情回应汇总列表。</summary>
    public IReadOnlyList<ChatReaction> Reactions { get; init; } = [];

    /// <summary>线程回复数。</summary>
    public int ThreadReplyCount { get; init; }

    /// <summary>是否已置顶。</summary>
    public bool IsPinned { get; init; }

    /// <summary>是否已编辑。</summary>
    public bool IsEdited { get; init; }

    /// <summary>内嵌投票摘要。</summary>
    public ChatPollSummary? Poll { get; init; }

    /// <summary>关联提醒标识。</summary>
    public string? ReminderId { get; init; }
}

/// <summary>Chat 消息展示纯领域规则（投票标题去重、空辅助记录过滤与系统通知识别）。</summary>
public static class ChatPostDisplayRules
{
    /// <summary>
    /// 判断服务端返回的消息记录是否属于应向用户展示的有效消息（对齐 macOS DsmChatRepository.makeMessage）：
    /// 服务端在附件/置顶等操作后会产生无正文、无附件、无投票且未删除的辅助记录，不应生成空消息气泡。
    /// </summary>
    public static bool ShouldDisplayPost(ChatPost post)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (post.DeletedAt is > 0)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(post.Message))
        {
            return true;
        }

        if (post.Attachments.Count > 0 || post.Poll is not null)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 判断消息是否应渲染为居中轻量的系统/机器人提示条（仅当为系统或 synobot 且不含普通媒体附件与投票时）。
    /// </summary>
    public static bool IsSystemOrBotNotice(ChatPost post, string? senderUsername)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (post.DeletedAt is > 0 || post.Attachments.Count > 0 || post.Poll is not null)
        {
            return false;
        }

        var postType = (post.PostType ?? string.Empty).Trim();
        if (postType.StartsWith("system", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(postType, "bot", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(postType, "chatbot", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(senderUsername?.Trim(), "synobot", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断气泡外层正文文本是否需要渲染：若正文为空白，或与内嵌投票标题完全重复，则隐藏外层正文避免重复显示两次。
    /// </summary>
    public static bool ShouldShowOuterMessageText(string? message, ChatPollSummary? poll)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        if (poll is not null &&
            string.Equals(message.Trim(), poll.Question.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }
}

/// <summary>Chat 管理员配置策略。</summary>
public sealed record ChatAdminSettings(
    bool AllowEditMessage,
    int AllowEditWithinMinutes,
    bool AllowReadStatus,
    bool AllowPcUpload,
    long FileSizeLimitBytes);

/// <summary>Chat 投票选项模型。</summary>
public sealed record ChatVoteChoice(
    string ChoiceId,
    string Text,
    int Count,
    bool SelectedByMe,
    IReadOnlyList<int>? VoterIds = null);

/// <summary>Chat 消息提醒条目。</summary>
public sealed record ChatReminderItem(string PostId, string ChannelId, long RemindAt, string PreviewText);

/// <summary>Chat 定时发送消息条目。</summary>
public sealed record ChatScheduledPostItem(string CronJobId, string ChannelId, string Message, long SendAt);

/// <summary>Chat 实时通道事件枚举（仅驱动 HTTP 回读，不直接覆写本地消息）。</summary>
public enum ChatRealtimeEventKind
{
    Connected,
    ContentChanged,
    Disconnected,
    OversizedFrameDisconnected,
}

/// <summary>Chat 实时通道连接状态枚举（含 5 秒 HTTP 降级轮询态）。</summary>
public enum ChatRealtimeConnectionState
{
    Connected,
    PollingFallback,
    Reconnecting,
    Disconnected,
}

/// <summary>Synology Chat 领域仓储接口。</summary>
public interface IChatRepository
{
    Task<IReadOnlyList<ChatUser>> ListUsersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<ChatChannel>> ListChannelsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<ChatPost>> ListPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string threadId = "0", int prevCount = 50, int nextCount = 0, string? anchorPostId = null, CancellationToken ct = default);

    /// <summary>按锚点消息 ID 使用 prev_count 向上加载更早的历史消息。</summary>
    Task<IReadOnlyList<ChatPost>> ListPostsBeforeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string beforePostId, int prevCount = 50, string threadId = "0", CancellationToken ct = default);

    Task<IReadOnlyList<ChatPost>> SearchPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string keyword, IReadOnlyList<int>? channelIds = null, int offset = 0, int limit = 50, CancellationToken ct = default);

    Task<ChatAdminSettings> ReadAdminSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<(string? PostId, MutationResult Result)> SendTextMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string message, string? threadId = null, CancellationToken ct = default);

    Task<(string? PostId, MutationResult Result)> SendAttachmentAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string fileName, Stream fileStream, string? caption = null, string? threadId = null, CancellationToken ct = default);

    Task<MutationResult> EditMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string postId, string newMessage, CancellationToken ct = default);

    Task<MutationResult> DeleteMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default);

    Task<MutationResult> SetPinnedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string postId, bool pinned, CancellationToken ct = default);

    Task<MutationResult> ForwardMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, IReadOnlyList<string> targetChannelIds, CancellationToken ct = default);

    Task<MutationResult> MarkChannelViewedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, long lastViewAt, CancellationToken ct = default);

    Task<MutationResult> CloseChannelAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default);

    Task<IReadOnlyList<ChatVoteChoice>> GetVoteChoicesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default);

    Task<MutationResult> CastVoteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, IReadOnlyList<string> choiceIds, CancellationToken ct = default);

    /// <summary>发起与指定用户的未加密单聊（如已存在则直接返回既有会话）。</summary>
    Task<(ChatChannel? Channel, MutationResult Result)> CreateDirectChannelAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int userId, CancellationToken ct = default);

    /// <summary>创建私人群聊并依次加入与邀请成员。</summary>
    Task<(ChatChannel? Channel, MutationResult Result)> CreatePrivateGroupAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string name, IReadOnlyList<int> userIds, CancellationToken ct = default);

    /// <summary>读取指定会话的有效成员用户 ID 列表。</summary>
    Task<IReadOnlyList<int>> ListChannelMembersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default);

    /// <summary>打开附件原件或缩略图读取流（托管流在关闭时自动释放 HTTP 响应与客户端；支持 HTTP Range）。</summary>
    Task<Stream> OpenAttachmentStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string? fileId = null, bool thumbnail = false, string thumbnailType = "sm",
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default);

    /// <summary>读取指定根消息下的线程回复列表。</summary>
    Task<IReadOnlyList<ChatPost>> ListThreadPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string rootPostId, int prevCount = 50, string? anchorPostId = null, CancellationToken ct = default);

    /// <summary>在指定根消息线程下发送回复。</summary>
    Task<(string? PostId, MutationResult Result)> ReplyThreadAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string rootPostId, string message, CancellationToken ct = default);

    /// <summary>为消息添加表情回应。</summary>
    Task<MutationResult> AddReactionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string emoji, CancellationToken ct = default);

    /// <summary>移除消息表情回应。</summary>
    Task<MutationResult> RemoveReactionAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, string emoji, CancellationToken ct = default);

    /// <summary>在会话中发起投票。</summary>
    Task<(string? PostId, MutationResult Result)> CreatePollAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string question, IReadOnlyList<string> options,
        bool multiSelect = false, bool anonymous = false, long expireAtMs = 0, CancellationToken ct = default);

    /// <summary>读取指定会话的置顶消息列表。</summary>
    Task<IReadOnlyList<ChatPost>> ListPinnedPostsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, int offset = 0, int limit = 100, CancellationToken ct = default);

    /// <summary>读取指定会话的消息提醒列表。</summary>
    Task<IReadOnlyList<ChatReminderItem>> ListRemindersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default);

    /// <summary>设置消息提醒（Unix 毫秒时间戳）。</summary>
    Task<MutationResult> CreateReminderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, long remindAtMs, CancellationToken ct = default);

    /// <summary>删除消息提醒。</summary>
    Task<MutationResult> DeleteReminderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string postId, CancellationToken ct = default);

    /// <summary>读取指定会话的定时发送消息列表。</summary>
    Task<IReadOnlyList<ChatScheduledPostItem>> ListScheduledMessagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, CancellationToken ct = default);

    /// <summary>创建定时发送消息（Unix 毫秒时间戳）。</summary>
    Task<(string? CronJobId, MutationResult Result)> CreateScheduledMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string channelId, string message, long sendAtMs, CancellationToken ct = default);

    /// <summary>删除定时发送消息。</summary>
    Task<MutationResult> DeleteScheduledMessageAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string cronJobId, CancellationToken ct = default);
}
