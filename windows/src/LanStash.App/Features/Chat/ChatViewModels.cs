using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using LanStash.App.Localization;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Storage;

namespace LanStash.App.Features.Chat;

/// <summary>
/// 本地置顶会话持久化存储（按 NAS 配置 ID 隔离，保存于隔离数据目录 chat-pins.json）。
/// </summary>
internal sealed class ChatPinnedChannelsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _filePath;
    private readonly object _gate = new();
    private Dictionary<string, HashSet<string>> _pinsByProfile;

    public ChatPinnedChannelsStore(string? dataDirectory = null)
    {
        var root = AppPaths.ResolveDataDirectory(dataDirectory);
        _filePath = Path.Combine(root, "chat-pins.json");
        _pinsByProfile = Load(_filePath);
    }

    public bool IsPinned(Guid profileId, string channelId)
    {
        lock (_gate)
        {
            return _pinsByProfile.TryGetValue(profileId.ToString("D"), out var set) && set.Contains(channelId);
        }
    }

    public bool TogglePinned(Guid profileId, string channelId)
    {
        bool nowPinned;
        Dictionary<string, List<string>> snapshot;
        lock (_gate)
        {
            var key = profileId.ToString("D");
            if (!_pinsByProfile.TryGetValue(key, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _pinsByProfile[key] = set;
            }

            if (set.Contains(channelId))
            {
                set.Remove(channelId);
                nowPinned = false;
            }
            else
            {
                set.Add(channelId);
                nowPinned = true;
            }

            snapshot = _pinsByProfile.ToDictionary(
                static kvp => kvp.Key,
                static kvp => kvp.Value.OrderBy(static id => id, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
        }

        try
        {
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            AtomicTextFile.WriteAllText(_filePath, json);
        }
        catch
        {
            // 本地置顶写盘失败不阻断当前会话浏览。
        }

        return nowPinned;
    }

    private static Dictionary<string, HashSet<string>> Load(string filePath)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (!File.Exists(filePath))
        {
            return result;
        }

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(filePath), JsonOptions);
            if (raw is null)
            {
                return result;
            }

            foreach (var (profileKey, channelIds) in raw)
            {
                if (!string.IsNullOrWhiteSpace(profileKey) && channelIds is not null)
                {
                    result[profileKey] = new HashSet<string>(
                        channelIds.Where(static id => !string.IsNullOrWhiteSpace(id)),
                        StringComparer.Ordinal);
                }
            }
        }
        catch
        {
            // 损坏的本地置顶文件自动回退为空集合。
        }

        return result;
    }
}

/// <summary>
/// Chat 时间戳归一化与智能可读时间格式化工具（兼容 DSM 秒/毫秒/微秒时间戳）。
/// </summary>
internal static class ChatTimeFormatter
{
    public static long NormalizeToUnixSeconds(long rawTimestamp)
    {
        if (rawTimestamp <= 0)
        {
            return 0;
        }

        return rawTimestamp > 1_000_000_000_000_000L
            ? rawTimestamp / 1_000_000L
            : rawTimestamp > 10_000_000_000L
                ? rawTimestamp / 1_000L
                : rawTimestamp;
    }

    public static DateTimeOffset? ToLocalDateTime(long rawTimestamp)
    {
        var seconds = NormalizeToUnixSeconds(rawTimestamp);
        if (seconds <= 0)
        {
            return null;
        }

        seconds = Math.Clamp(seconds, -62135596800L, 253402300799L);
        return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();
    }

    public static string FormatSmartConversationTime(long rawTimestamp)
    {
        var dt = ToLocalDateTime(rawTimestamp);
        if (dt is null)
        {
            return string.Empty;
        }

        var local = dt.Value;
        var today = DateTimeOffset.Now.Date;
        if (local.Date == today)
        {
            return local.ToString("HH:mm", CultureInfo.CurrentCulture);
        }

        if (local.Date == today.AddDays(-1))
        {
            return LocalizationService.Current.GetString("ChatTimeYesterday");
        }

        if (local.Year == today.Year)
        {
            return local.ToString("MM-dd", CultureInfo.CurrentCulture);
        }

        return local.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture);
    }

    public static string FormatMessageTime(long rawTimestamp)
    {
        var dt = ToLocalDateTime(rawTimestamp);
        return dt is null ? string.Empty : dt.Value.ToString("HH:mm", CultureInfo.CurrentCulture);
    }

    public static string FormatFullDateTime(long rawTimestamp)
    {
        var dt = ToLocalDateTime(rawTimestamp);
        return dt is null ? "—" : dt.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
    }

    public static string FormatTimeDivider(long rawTimestamp)
    {
        var dt = ToLocalDateTime(rawTimestamp);
        if (dt is null)
        {
            return string.Empty;
        }

        var local = dt.Value;
        var today = DateTimeOffset.Now.Date;
        var timePart = local.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (local.Date == today)
        {
            return LocalizationService.Current.Format("ChatTimeDividerToday", timePart);
        }

        if (local.Date == today.AddDays(-1))
        {
            return LocalizationService.Current.Format("ChatTimeDividerYesterday", timePart);
        }

        return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
    }
}

/// <summary>语音/音频波形可视化单柱交互模型（支持播放进度高亮与点击拖动定位）。</summary>
public sealed class ChatWaveformBarItem : INotifyPropertyChanged
{
    private bool _isPlayed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ChatAttachmentItem Owner { get; }
    public int Index { get; }
    public double BarHeight { get; }
    public double SeekFraction { get; }

    public bool IsPlayed
    {
        get => _isPlayed;
        set
        {
            if (_isPlayed != value)
            {
                _isPlayed = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlayed)));
            }
        }
    }

    public ChatWaveformBarItem(ChatAttachmentItem owner, int index, int totalBars, double barHeight)
    {
        Owner = owner;
        Index = index;
        BarHeight = barHeight;
        SeekFraction = totalBars > 0 ? Math.Clamp((index + 0.5) / totalBars, 0.0, 1.0) : 0.0;
    }
}

/// <summary>
/// Chat 结构化附件展示项（零静态画刷，支持异步缩略图懒加载、.jfif/动图、视频独立卡片与 WhatsApp 风格行内可播放语音条）。
/// </summary>
public sealed class ChatAttachmentItem : INotifyPropertyChanged
{
    private Bitmap? _thumbnail;
    private bool _isLoadingThumbnail;
    private bool _thumbnailFailed;
    private bool _isVoicePlaying;
    private bool _isVoiceLoading;
    private double _voicePlaybackRate = 1.0;
    private double _elapsedSeconds;
    private double _resolvedDurationSeconds;
    private double _playbackProgress;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string PostId { get; }
    public ChatAttachment Attachment { get; }
    public bool IsMine { get; }
    public string FormattedTimestamp { get; }
    public bool IsPinned { get; }
    public string FileId => Attachment.FileId;
    public string FileName => Attachment.FileName;
    public long FileSize => Attachment.FileSize;
    public string FormattedSize => Attachment.FileSize > 0 ? DisplayFormatters.FormatBytes(Attachment.FileSize) : string.Empty;
    public ChatAttachmentKind Kind => Attachment.Kind;

    public bool IsImage => Kind == ChatAttachmentKind.Image;
    public bool IsAudio => Kind == ChatAttachmentKind.Audio;
    public bool IsVideo => Kind == ChatAttachmentKind.Video;
    public bool IsFileOnly => Kind == ChatAttachmentKind.File;
    public bool IsGenericFile => Kind == ChatAttachmentKind.File;
    public bool HasDuration => EffectiveDurationSeconds > 0;
    public double EffectiveDurationSeconds =>
        _resolvedDurationSeconds > 0
            ? _resolvedDurationSeconds
            : (Attachment.DurationMs is > 0 ? Attachment.DurationMs.Value / 1000.0 : 0.0);

    public string FormattedDuration => EffectiveDurationSeconds > 0
        ? DisplayFormatters.FormatDuration(EffectiveDurationSeconds)
        : string.Empty;

    public string VoiceTimeDisplay
    {
        get
        {
            if (_isVoicePlaying || _elapsedSeconds > 0.05)
            {
                var elapsed = DisplayFormatters.FormatDuration(_elapsedSeconds);
                return EffectiveDurationSeconds > 0
                    ? $"{elapsed} / {DisplayFormatters.FormatDuration(EffectiveDurationSeconds)}"
                    : elapsed;
            }

            if (!string.IsNullOrEmpty(FormattedDuration))
            {
                return FormattedDuration;
            }

            return !string.IsNullOrEmpty(FormattedSize)
                ? FormattedSize
                : LocalizationService.Current.GetString("ChatVoiceMessageBadge");
        }
    }

    public string VoiceSpeedLabel => _voicePlaybackRate == Math.Floor(_voicePlaybackRate)
        ? string.Format(CultureInfo.InvariantCulture, "{0:0}×", _voicePlaybackRate)
        : string.Format(CultureInfo.InvariantCulture, "{0:0.#}×", _voicePlaybackRate);

    public bool ShowVoiceSpeedPill => _isVoicePlaying || _elapsedSeconds > 0.05;

    public double VoiceBubbleWidth
    {
        get
        {
            var seconds = EffectiveDurationSeconds;
            if (seconds <= 0)
            {
                return 252;
            }

            var ratio = Math.Clamp((seconds - 2.0) / 43.0, 0.0, 1.0);
            return Math.Round(236.0 + ratio * 84.0);
        }
    }

    public string VideoMetaSummary =>
        !string.IsNullOrEmpty(FormattedDuration) && !string.IsNullOrEmpty(FormattedSize)
            ? $"{FormattedDuration} · {FormattedSize}"
            : !string.IsNullOrEmpty(FormattedSize)
                ? FormattedSize
                : LocalizationService.Current.GetString("ChatVideoBadgeLabel");

    public string FileMetaSummary =>
        !string.IsNullOrEmpty(FormattedSize) && !string.IsNullOrEmpty(FormattedTimestamp)
            ? $"{FormattedSize} · {FormattedTimestamp}"
            : !string.IsNullOrEmpty(FormattedSize)
                ? FormattedSize
                : FormattedTimestamp;

    public string FileExtensionBadge
    {
        get
        {
            var ext = Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(ext))
            {
                return "FILE";
            }

            return ext.Length > 4 ? ext[..4] : ext;
        }
    }

    public string AudioMetaLine => VoiceTimeDisplay;

    public IReadOnlyList<ChatWaveformBarItem> WaveformBars { get; }

    public bool IsVoicePlaying
    {
        get => _isVoicePlaying;
        set
        {
            if (_isVoicePlaying != value)
            {
                _isVoicePlaying = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsVoicePausedOrIdle));
                OnPropertyChanged(nameof(ShowVoiceSpeedPill));
                OnPropertyChanged(nameof(VoiceTimeDisplay));
            }
        }
    }

    public bool IsVoicePausedOrIdle => !_isVoicePlaying && !_isVoiceLoading;

    public bool IsVoiceLoading
    {
        get => _isVoiceLoading;
        set
        {
            if (_isVoiceLoading != value)
            {
                _isVoiceLoading = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsVoicePausedOrIdle));
            }
        }
    }

    public double VoicePlaybackRate
    {
        get => _voicePlaybackRate;
        set
        {
            if (Math.Abs(_voicePlaybackRate - value) > 0.001)
            {
                _voicePlaybackRate = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(VoiceSpeedLabel));
            }
        }
    }

    public double PlaybackProgress => _playbackProgress;

    public void UpdateVoiceProgress(double elapsedSeconds, double totalDurationSeconds)
    {
        _elapsedSeconds = Math.Max(0, elapsedSeconds);
        if (totalDurationSeconds > 0)
        {
            var changedWidth = Math.Abs(_resolvedDurationSeconds - totalDurationSeconds) > 0.5;
            _resolvedDurationSeconds = totalDurationSeconds;
            if (changedWidth)
            {
                OnPropertyChanged(nameof(VoiceBubbleWidth));
                OnPropertyChanged(nameof(FormattedDuration));
            }
        }

        _playbackProgress = totalDurationSeconds > 0
            ? Math.Clamp(_elapsedSeconds / totalDurationSeconds, 0.0, 1.0)
            : 0.0;

        for (var i = 0; i < WaveformBars.Count; i++)
        {
            var barThreshold = (i + 0.35) / Math.Max(1, WaveformBars.Count);
            WaveformBars[i].IsPlayed = _playbackProgress >= barThreshold;
        }

        OnPropertyChanged(nameof(PlaybackProgress));
        OnPropertyChanged(nameof(VoiceTimeDisplay));
        OnPropertyChanged(nameof(ShowVoiceSpeedPill));
    }

    public void ResetVoiceProgress()
    {
        _elapsedSeconds = 0;
        _playbackProgress = 0;
        foreach (var bar in WaveformBars)
        {
            bar.IsPlayed = false;
        }

        OnPropertyChanged(nameof(PlaybackProgress));
        OnPropertyChanged(nameof(VoiceTimeDisplay));
        OnPropertyChanged(nameof(ShowVoiceSpeedPill));
    }

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (!ReferenceEquals(_thumbnail, value))
            {
                _thumbnail = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasThumbnail));
                OnPropertyChanged(nameof(ShowImagePlaceholder));
            }
        }
    }

    public bool IsLoadingThumbnail
    {
        get => _isLoadingThumbnail;
        set
        {
            if (_isLoadingThumbnail != value)
            {
                _isLoadingThumbnail = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowImagePlaceholder));
            }
        }
    }

    public bool ThumbnailFailed
    {
        get => _thumbnailFailed;
        set
        {
            if (_thumbnailFailed != value)
            {
                _thumbnailFailed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowImagePlaceholder));
            }
        }
    }

    public bool HasThumbnail => _thumbnail is not null;
    public bool ShowImagePlaceholder => IsImage && _thumbnail is null;

    public ChatAttachmentItem(
        string postId,
        ChatAttachment attachment,
        bool isMine = false,
        string formattedTimestamp = "",
        bool isPinned = false)
    {
        PostId = postId;
        Attachment = attachment;
        IsMine = isMine;
        FormattedTimestamp = formattedTimestamp;
        IsPinned = isPinned;
        WaveformBars = attachment.Kind == ChatAttachmentKind.Audio
            ? BuildDeterministicWaveform(this, $"{postId}:{attachment.FileId}:{attachment.FileName}")
            : [];
    }

    private static IReadOnlyList<ChatWaveformBarItem> BuildDeterministicWaveform(ChatAttachmentItem owner, string seedKey)
    {
        const int barCount = 26;
        uint hash = 2166136261u;
        foreach (var ch in seedKey)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        var bars = new List<ChatWaveformBarItem>(barCount);
        for (var i = 0; i < barCount; i++)
        {
            hash ^= (uint)(i * 31 + 17);
            hash *= 16777619u;
            var normalized = (hash % 100) / 100.0;
            // 中间略高、两端柔和收敛的 WhatsApp 语音波形轮廓
            var envelope = 0.45 + 0.55 * Math.Sin((i + 1) * Math.PI / (barCount + 1));
            var height = Math.Round(5.0 + normalized * 20.0 * envelope, 1);
            bars.Add(new ChatWaveformBarItem(owner, i, barCount, height));
        }

        return bars;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Chat 消息表情回应胶囊展示模型。</summary>
public sealed record ChatReactionChip(
    string PostId,
    string Emoji,
    int Count,
    bool SelectedByMe)
{
    public string DisplayText => $"{Emoji} {Count}";
}

/// <summary>Chat 投票选项展示模型。</summary>
public sealed record ChatPollChoiceItem(
    string PostId,
    string ChoiceId,
    string Text,
    int Count,
    double Percentage,
    bool SelectedByMe,
    bool CanVote)
{
    public string VoteSummary => LocalizationService.Current.Format("ChatPollChoiceVotes", Count, Math.Round(Percentage));
}

/// <summary>Chat 内嵌投票卡片展示模型。</summary>
public sealed class ChatPollViewModel
{
    public string PostId { get; }
    public ChatPollSummary Poll { get; }
    public string Question => Poll.Question;
    public bool IsClosed => Poll.IsClosed;
    public string MetaSummary { get; }
    public IReadOnlyList<ChatPollChoiceItem> Choices { get; }

    public ChatPollViewModel(string postId, ChatPollSummary poll, int? currentUserId = null)
    {
        PostId = postId;
        Poll = poll;

        var totalVotes = Math.Max(0, poll.Choices.Sum(static c => c.Count));
        var parts = new List<string>
        {
            LocalizationService.Current.GetString(poll.AllowsMultipleSelection ? "ChatPollMultiSelectTag" : "ChatPollSingleSelectTag"),
        };
        if (poll.IsAnonymous)
        {
            parts.Add(LocalizationService.Current.GetString("ChatPollAnonymousTag"));
        }

        parts.Add(LocalizationService.Current.GetString(poll.IsClosed ? "ChatPollClosedTag" : "ChatPollOpenTag"));
        parts.Add(LocalizationService.Current.Format("ChatPollTotalVotes", totalVotes));
        MetaSummary = string.Join(" · ", parts);

        Choices = poll.Choices
            .Select(c => new ChatPollChoiceItem(
                PostId: postId,
                ChoiceId: c.ChoiceId,
                Text: c.Text,
                Count: c.Count,
                Percentage: totalVotes > 0 ? Math.Clamp(c.Count * 100.0 / totalVotes, 0.0, 100.0) : 0.0,
                SelectedByMe: c.SelectedByMe || (currentUserId is { } uid && c.VoterIds is { Count: > 0 } && c.VoterIds.Contains(uid)),
                CanVote: !poll.IsClosed))
            .ToArray();
    }
}

/// <summary>
/// Chat 左侧会话列表项（使用动态主题槽位类，绝不在构造阶段固化 IBrush）。
/// </summary>
public sealed class ChatChannelItem : INotifyPropertyChanged
{
    private bool _isPinned;
    private int _unreadCount;
    private int _unreadMentionCount;
    private long _lastPostAt;
    private string _smartTimestamp;
    private string _lastMessagePreview;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ChatChannel Channel { get; }
    public string ChannelId => Channel.ChannelId;
    public string DisplayName { get; }
    public string AvatarInitials { get; }
    public int AvatarSlot { get; }
    public bool AvatarSlot0 => AvatarSlot == 0;
    public bool AvatarSlot1 => AvatarSlot == 1;
    public bool AvatarSlot2 => AvatarSlot == 2;
    public bool AvatarSlot3 => AvatarSlot == 3;
    public bool AvatarSlot4 => AvatarSlot == 4;
    public bool AvatarSlot5 => AvatarSlot == 5;

    public bool IsEncrypted => Channel.IsEncrypted;
    public bool IsDirect =>
        string.Equals(Channel.ChannelType, "direct", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Channel.ChannelType, "anonymous", StringComparison.OrdinalIgnoreCase);
    public bool IsGroup => !IsDirect;
    public int MemberCount => Channel.MemberCount > 0 ? Channel.MemberCount : (Channel.MemberIds?.Count ?? 0);
    public string Purpose => (Channel.Purpose ?? string.Empty).Trim();
    public bool HasPurpose => !string.IsNullOrWhiteSpace(Channel.Purpose);
    public string PeerStatus { get; }
    public bool IsPeerOnline => string.Equals(PeerStatus, "online", StringComparison.OrdinalIgnoreCase);
    public bool IsPeerAway => string.Equals(PeerStatus, "away", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(PeerStatus, "dnd", StringComparison.OrdinalIgnoreCase);
    public bool IsPeerOffline => string.Equals(PeerStatus, "offline", StringComparison.OrdinalIgnoreCase);
    public string? LocalizedPeerStatus => PeerStatus.ToLowerInvariant() switch
    {
        "online" => LocalizationService.Current.GetString("ChatUserStatusOnline"),
        "away" or "dnd" => LocalizationService.Current.GetString("ChatUserStatusAway"),
        "offline" => LocalizationService.Current.GetString("ChatUserStatusOffline"),
        _ => null,
    };
    public long LastPostAt => _lastPostAt;
    public string SmartTimestamp => _smartTimestamp;
    public bool HasTimestamp => !string.IsNullOrEmpty(_smartTimestamp);

    public void UpdateLastActivity(long timestamp, string? preview = null)
    {
        var normalizedSec = ChatTimeFormatter.NormalizeToUnixSeconds(timestamp);
        if (normalizedSec > 0 && normalizedSec >= _lastPostAt)
        {
            _lastPostAt = normalizedSec;
            var formatted = ChatTimeFormatter.FormatSmartConversationTime(normalizedSec);
            if (!string.Equals(_smartTimestamp, formatted, StringComparison.Ordinal))
            {
                _smartTimestamp = formatted;
                OnPropertyChanged(nameof(SmartTimestamp));
                OnPropertyChanged(nameof(HasTimestamp));
            }
        }

        if (!string.IsNullOrWhiteSpace(preview))
        {
            LastMessagePreview = preview;
        }
    }

    public string LastMessagePreview
    {
        get => _lastMessagePreview;
        set
        {
            if (!string.Equals(_lastMessagePreview, value, StringComparison.Ordinal))
            {
                _lastMessagePreview = value;
                OnPropertyChanged();
            }
        }
    }

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            var normalized = Math.Max(0, value);
            if (_unreadCount != normalized)
            {
                _unreadCount = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasUnread));
                OnPropertyChanged(nameof(UnreadBadgeText));
            }
        }
    }

    public bool HasUnread => _unreadCount > 0;
    public string UnreadBadgeText => _unreadCount > 99 ? "99+" : _unreadCount.ToString(CultureInfo.InvariantCulture);

    public int UnreadMentionCount
    {
        get => _unreadMentionCount;
        set
        {
            var normalized = Math.Max(0, value);
            if (_unreadMentionCount != normalized)
            {
                _unreadMentionCount = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasUnreadMention));
                OnPropertyChanged(nameof(UnreadMentionBadgeText));
                OnPropertyChanged(nameof(UnreadMentionTooltip));
            }
        }
    }

    public bool HasUnreadMention => _unreadMentionCount > 0;
    public string UnreadMentionBadgeText => _unreadMentionCount > 99 ? "@99+" : $"@{_unreadMentionCount}";
    public string UnreadMentionTooltip => LocalizationService.Current.Format("ChatMentionBadgeTooltip", _unreadMentionCount);

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PinMenuLabel));
            }
        }
    }

    public string PinMenuLabel => LocalizationService.Current.GetString(
        _isPinned ? "ChatActionUnpinConversation" : "ChatActionPinConversation");

    public ChatChannelItem(
        ChatChannel channel,
        IReadOnlyDictionary<int, ChatUser> users,
        string? currentUsername,
        bool isPinned,
        string? lastPreviewOverride = null,
        long? lastPostAtOverride = null)
    {
        Channel = channel;
        _isPinned = isPinned;
        _unreadCount = Math.Max(0, channel.UnreadCount);
        _unreadMentionCount = Math.Max(0, channel.UnreadMentionCount);
        DisplayName = ResolveChannelName(channel, users, currentUsername);
        PeerStatus = ResolveDirectPeerStatus(channel, users, currentUsername);
        AvatarInitials = GetInitials(DisplayName);
        AvatarSlot = PickAvatarSlot(DisplayName);
        var channelSec = ChatTimeFormatter.NormalizeToUnixSeconds(channel.LastPostAt);
        var overrideSec = lastPostAtOverride is > 0 ? ChatTimeFormatter.NormalizeToUnixSeconds(lastPostAtOverride.Value) : 0;
        _lastPostAt = Math.Max(channelSec, overrideSec);
        _smartTimestamp = ChatTimeFormatter.FormatSmartConversationTime(_lastPostAt);

        if (!string.IsNullOrWhiteSpace(lastPreviewOverride))
        {
            _lastMessagePreview = lastPreviewOverride;
        }
        else if (!string.IsNullOrWhiteSpace(channel.Purpose))
        {
            _lastMessagePreview = channel.Purpose.Trim();
        }
        else if (channel.IsEncrypted)
        {
            _lastMessagePreview = LocalizationService.Current.GetString("ChatEncryptedChannelSubtitle");
        }
        else if (IsDirect)
        {
            _lastMessagePreview = LocalizationService.Current.GetString("ChatDirectChannelType");
        }
        else if (MemberCount > 0)
        {
            _lastMessagePreview = LocalizationService.Current.Format("ChatChannelMemberCount", MemberCount);
        }
        else
        {
            _lastMessagePreview = LocalizationService.Current.GetString("ChatGroupChannelType");
        }
    }

    internal static string GetInitials(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "#";
        }

        return trimmed[..1].ToUpperInvariant();
    }

    internal static int PickAvatarSlot(string key)
    {
        unchecked
        {
            uint hash = 2166136261u;
            foreach (var ch in key ?? string.Empty)
            {
                hash ^= ch;
                hash *= 16777619u;
            }

            return (int)(hash % 6u);
        }
    }

    internal static string ResolveChannelName(
        ChatChannel channel,
        IReadOnlyDictionary<int, ChatUser> users,
        string? currentUsername)
    {
        var raw = channel.Name?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(raw) && !int.TryParse(raw, out _))
        {
            return raw;
        }

        if (channel.MemberIds is { Count: > 0 })
        {
            var peerNames = new List<string>();
            foreach (var mid in channel.MemberIds)
            {
                if (users.TryGetValue(mid, out var u))
                {
                    if (!string.IsNullOrEmpty(currentUsername) &&
                        string.Equals(u.Username, currentUsername, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    peerNames.Add(FormatUserDisplayName(u));
                }
            }

            if (peerNames.Count > 0)
            {
                return string.Join(", ", peerNames);
            }
        }

        if (int.TryParse(raw, out var uid) && users.TryGetValue(uid, out var user))
        {
            return FormatUserDisplayName(user);
        }

        return string.IsNullOrEmpty(raw) ? $"#{channel.ChannelId}" : raw;
    }

    internal static string ResolveDirectPeerStatus(
        ChatChannel channel,
        IReadOnlyDictionary<int, ChatUser> users,
        string? currentUsername)
    {
        var isDirect = string.Equals(channel.ChannelType, "direct", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(channel.ChannelType, "anonymous", StringComparison.OrdinalIgnoreCase);
        if (!isDirect)
        {
            return string.Empty;
        }

        if (channel.MemberIds is { Count: > 0 })
        {
            foreach (var mid in channel.MemberIds)
            {
                if (users.TryGetValue(mid, out var u))
                {
                    if (!string.IsNullOrEmpty(currentUsername) &&
                        string.Equals(u.Username, currentUsername, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(u.Status))
                    {
                        return u.Status.Trim();
                    }
                }
            }
        }

        if (int.TryParse(channel.Name?.Trim(), out var uid) &&
            users.TryGetValue(uid, out var directUser) &&
            !string.IsNullOrWhiteSpace(directUser.Status))
        {
            return directUser.Status.Trim();
        }

        return string.Empty;
    }

    internal static string FormatUserDisplayName(ChatUser user) =>
        !string.IsNullOrWhiteSpace(user.Nickname) ? user.Nickname : user.Username;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>
/// Chat 消息气泡展示模型（零冻结 IBrush，所有浅深色外观完全由 XAML DynamicResource + Style 类驱动）。
/// </summary>
public sealed class ChatPostItem : INotifyPropertyChanged
{
    private bool _isSelectionMode;
    private bool _isSelected;
    private readonly bool _hasRawMessageText;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ChatPost Post { get; }
    public string PostId => Post.PostId;
    public string ChannelId => Post.ChannelId;
    public string SenderName { get; }
    public string SenderInitials { get; }
    public int AvatarSlot { get; }
    public bool AvatarSlot0 => AvatarSlot == 0;
    public bool AvatarSlot1 => AvatarSlot == 1;
    public bool AvatarSlot2 => AvatarSlot == 2;
    public bool AvatarSlot3 => AvatarSlot == 3;
    public bool AvatarSlot4 => AvatarSlot == 4;
    public bool AvatarSlot5 => AvatarSlot == 5;

    public bool IsMine { get; }
    public bool IsOther => !IsMine;
    public bool IsSystemNotice { get; }
    public bool IsRegularMessage => !IsSystemNotice;
    public bool IsGroupedWithPrevious { get; }
    public bool ShowPeerAvatar => IsRegularMessage && !IsMine && !IsGroupedWithPrevious;
    public bool ShowPeerAvatarSpacer => IsRegularMessage && !IsMine && IsGroupedWithPrevious;
    public bool ShowSenderNameLine => IsRegularMessage && !IsMine && !IsGroupedWithPrevious && _showSenderLabel;
    public HorizontalAlignment BubbleAlignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public Avalonia.Thickness MessageRowMargin => IsGroupedWithPrevious ? new Avalonia.Thickness(0, 1, 0, 1) : new Avalonia.Thickness(0, 5, 0, 2);

    private readonly bool _showSenderLabel;

    public string Message { get; }
    public bool HasMessageText => !string.IsNullOrWhiteSpace(Message);

    /// <summary>
    /// 控制气泡外层正文文本是否显示：当消息内嵌投票且外层文本为空白或与投票标题完全重复时隐藏外层，避免投票标题重复渲染两次。
    /// </summary>
    public bool ShowOuterMessageText =>
        ChatPostDisplayRules.ShouldShowOuterMessageText(Message, Poll?.Poll);

    public string FormattedTime { get; }
    public string TimeDividerText { get; }
    public bool ShowTimeDivider => !string.IsNullOrEmpty(TimeDividerText);

    public bool IsPinned => Post.IsPinned || Post.IsSticky;
    public bool IsEdited => Post.IsEdited || Post.EditedAt is > 0;
    public bool IsDeleted => Post.DeletedAt is > 0;
    public bool HasReminder => !string.IsNullOrWhiteSpace(Post.ReminderId);
    public bool CanEdit => IsMine && !IsDeleted && Post.Poll is null && _hasRawMessageText;
    public bool CanCopy => !IsDeleted && _hasRawMessageText;

    public string PinMenuLabel => LocalizationService.Current.GetString(
        IsPinned ? "ChatActionUnpinMessage" : "ChatActionPinMessage");

    public int ThreadReplyCount => Post.ThreadReplyCount > 0 ? Post.ThreadReplyCount : Post.CommentCount;
    public bool HasThreadReplies => ThreadReplyCount > 0;
    public string ThreadReplyLabel => LocalizationService.Current.Format("ChatThreadReplyCount", ThreadReplyCount);

    public IReadOnlyList<ChatAttachmentItem> Attachments { get; }
    public bool HasAttachments => Attachments.Count > 0;

    public IReadOnlyList<ChatReactionChip> Reactions { get; }
    public bool HasReactions => Reactions.Count > 0;

    public ChatPollViewModel? Poll { get; }
    public bool HasPoll => Poll is not null;

    /// <summary>
    /// 指示该消息是否为无外层文本的独立富卡片（如投票、语音或媒体文件卡片），
    /// 供界面移除外层蓝色/灰色厚气泡壳，令卡片以原生样式清爽呈现。
    /// </summary>
    public bool IsStandaloneRichCard => !ShowOuterMessageText && (HasPoll || HasAttachments);

    public bool IsSelectionMode
    {
        get => _isSelectionMode;
        set
        {
            if (_isSelectionMode != value)
            {
                _isSelectionMode = value;
                if (!value)
                {
                    IsSelected = false;
                }

                OnPropertyChanged();
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public ChatPostItem(
        ChatPost post,
        IReadOnlyDictionary<int, ChatUser> users,
        string? currentUsername,
        string? timeDividerText = null,
        bool isSelectionMode = false,
        bool isGroupedWithPrevious = false,
        bool showSenderLabel = true)
    {
        Post = post;
        _isSelectionMode = isSelectionMode;
        IsGroupedWithPrevious = isGroupedWithPrevious;
        _showSenderLabel = showSenderLabel;

        var isMine = false;
        string? senderUsername = null;
        if (users.TryGetValue(post.CreatorId, out var user))
        {
            SenderName = ChatChannelItem.FormatUserDisplayName(user);
            senderUsername = user.Username;
            isMine = !string.IsNullOrEmpty(currentUsername) &&
                     string.Equals(user.Username, currentUsername, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            SenderName = $"#{post.CreatorId}";
        }

        IsMine = isMine;
        IsSystemNotice = !isMine && ChatPostDisplayRules.IsSystemOrBotNotice(post, senderUsername);
        SenderInitials = ChatChannelItem.GetInitials(SenderName);
        AvatarSlot = ChatChannelItem.PickAvatarSlot(SenderName);
        FormattedTime = ChatTimeFormatter.FormatMessageTime(post.CreatedAt);
        TimeDividerText = timeDividerText ?? string.Empty;

        _hasRawMessageText = !string.IsNullOrWhiteSpace(post.Message);

        Attachments = IsDeleted
            ? []
            : post.Attachments
                .Select(a => new ChatAttachmentItem(post.PostId, a, isMine, FormattedTime, IsPinned))
                .ToArray();

        Reactions = IsDeleted
            ? []
            : post.Reactions
                .Where(static r => !string.IsNullOrWhiteSpace(r.Emoji) && r.Count > 0)
                .Select(r => new ChatReactionChip(post.PostId, r.Emoji, r.Count, r.SelectedByMe))
                .ToArray();

        int? currentUserId = null;
        if (!string.IsNullOrEmpty(currentUsername))
        {
            foreach (var pair in users)
            {
                if (string.Equals(pair.Value.Username, currentUsername, StringComparison.OrdinalIgnoreCase))
                {
                    currentUserId = pair.Key;
                    break;
                }
            }
        }

        Poll = !IsDeleted && post.Poll is not null
            ? new ChatPollViewModel(post.PostId, post.Poll, currentUserId)
            : null;

        if (IsDeleted)
        {
            Message = LocalizationService.Current.GetString("ChatDeletedMessagePlaceholder");
        }
        else if (_hasRawMessageText)
        {
            Message = post.Message;
        }
        else
        {
            Message = string.Empty;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>输入框暂存的待发送附件（支持本地拖放/选择文件或剪贴板粘贴截图）。</summary>
public sealed record ChatStagedAttachment(
    string FileName,
    long FileSize,
    string? LocalFilePath = null,
    byte[]? MemoryBytes = null)
{
    public string FormattedSize => DisplayFormatters.FormatBytes(FileSize);
}
