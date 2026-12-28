using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Infrastructure.Features.Chat;

namespace LanStash.App.Features.Chat;

/// <summary>
/// Synology Chat 桌面工作区视图（对标 macOS 1.0.20）：
/// - 左侧实时筛选会话列表、置顶持久化、未读计数同步、新建单聊/群聊、右键隐藏确认；
/// - 右侧实时连接状态胶囊、搜索/成员/置顶/提醒/定时抽屉、加密会话只读保护、多选批量转发/删除；
/// - 非 ListBox 消息流、自动滚底、悬浮回到底部、向上加载历史消息、图片缩略图/灯箱、语音波形、文件下载、投票、回应与线程回复；
/// - 富媒体输入框：Enter 发送 / Shift+Enter 换行 / Ctrl+Enter 发送、文件拖放与剪贴板图片粘贴暂存、Emoji 面板与创建投票/定时。
/// </summary>
public sealed partial class ChatWorkspaceView : UserControl, IDisposable
{
    private static readonly string[] ComposerEmojis =
    [
        "😀", "😂", "😊", "😍", "🤔", "😎",
        "👍", "👏", "🙏", "🎉", "🔥", "❤️",
        "👀", "💯", "✅", "⚡", "📌", "📎",
        "📁", "🚀", "💡", "🛠️", "⏰", "😅",
    ];

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;
    private readonly Action<string>? _showToast;
    private readonly ChatPinnedChannelsStore _pinnedStore = new();
    private readonly ObservableCollection<ChatChannelItem> _visibleChannels = [];
    private readonly ObservableCollection<ChatPostItem> _posts = [];
    private readonly List<ChatChannelItem> _allChannels = [];
    private readonly Dictionary<int, ChatUser> _users = [];
    private readonly Dictionary<string, string> _lastMessagePreviews = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastPostTimestamps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastMarkedViewTimestamps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Bitmap> _thumbnailCache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _thumbGate = new(4, 4);
    private readonly DsmChatRealtimeClient _realtimeClient;
    private readonly ChatVoicePlayerService _voicePlayer = new();

    private CancellationTokenSource? _realtimeCts;
    private CancellationTokenSource? _thumbCts;
    private ChatChannelItem? _activeChannel;
    private ChatAdminSettings? _adminSettings;
    private ChatStagedAttachment? _stagedAttachment;
    private long _channelSwitchGeneration;
    private bool _isRebindingChannels;
    private bool _isMultiSelectMode;
    private bool _hasOlderMessages;
    private bool _isLoadingOlder;
    private bool _isSending;
    private bool _isNearBottom = true;
    private bool _disposed;
    private bool _channelsLoadedOnce;

    /// <summary>供 Avalonia XAML 运行时加载器使用的无参构造函数（消除 AVLN3001）。</summary>
    public ChatWorkspaceView()
    {
        _realtimeClient = new DsmChatRealtimeClient();
        InitializeComponent();
        BuildComposerEmojiPicker();
    }

    /// <summary>主窗口工作区构造函数（完整保留既有签名）。</summary>
    public ChatWorkspaceView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _showToast = showToast;
        _realtimeClient = new DsmChatRealtimeClient(AppRuntimeServices.Current.CertificatePinStore);

        InitializeComponent();
        BuildComposerEmojiPicker();

        ChannelsList.ItemsSource = _visibleChannels;
        PostsItemsControl.ItemsSource = _posts;

        _realtimeClient.EventReceived += OnRealtimeEvent;
        _realtimeClient.ConnectionStateChanged += OnRealtimeConnectionStateChanged;
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;

        ConversationDropArea.AddHandler(DragDrop.DragOverEvent, ConversationDropArea_DragOver);
        ConversationDropArea.AddHandler(DragDrop.DragLeaveEvent, ConversationDropArea_DragLeave);
        ConversationDropArea.AddHandler(DragDrop.DropEvent, ConversationDropArea_Drop);
        MessageInputBox.AddHandler(InputElement.KeyDownEvent, MessageInputBox_TunnelKeyDown, RoutingStrategies.Tunnel);

        KeyDown += ChatWorkspaceView_KeyDown;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;

        UpdateRealtimeStatusPill(_realtimeClient.ConnectionState);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _realtimeClient.EventReceived -= OnRealtimeEvent;
        _realtimeClient.ConnectionStateChanged -= OnRealtimeConnectionStateChanged;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;

        StopRealtime();
        _voicePlayer.Dispose();
        CancelThumbnails();
        DisposeCachedThumbnails();
        _thumbGate.Dispose();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        StartRealtime();
        if (!_channelsLoadedOnce)
        {
            _ = LoadChannelsAndSettingsAsync(showLoading: true);
        }
        else
        {
            ReportAggregateUnreadCount();
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        StopRealtime();
        _voicePlayer.Stop();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            UpdateRealtimeStatusPill(_realtimeClient.ConnectionState);
            UpdateActiveChannelHeader();
            UpdateMultiSelectBarText();
            RebuildChannelModelsPreservingSelection();
            if (_activeChannel is not null && _posts.Count > 0)
            {
                RebuildPostItemsFromCurrentPosts();
            }
        });
    }

    private void StartRealtime()
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        StopRealtime();
        _realtimeCts = new CancellationTokenSource();
        var token = _realtimeCts.Token;
        _ = Task.Run(
            () => _realtimeClient.RunAsync(_workspace.ActiveConnectionProfile, _workspace.Session, token),
            token);
    }

    private void StopRealtime()
    {
        var cts = Interlocked.Exchange(ref _realtimeCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    private void OnRealtimeConnectionStateChanged(object? sender, ChatRealtimeConnectionState state)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                UpdateRealtimeStatusPill(state);
            }
        });
    }

    private void OnRealtimeEvent(object? sender, ChatRealtimeEventKind kind)
    {
        if (_disposed || _workspace is null || !_workspace.Lease.IsCurrent)
        {
            return;
        }

        if (kind != ChatRealtimeEventKind.ContentChanged)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _workspace is null || !_workspace.Lease.IsCurrent)
            {
                return;
            }

            _ = RefreshFromRealtimeAsync();
        });
    }

    private async Task RefreshFromRealtimeAsync()
    {
        await LoadChannelsAndSettingsAsync(showLoading: false);
        if (_activeChannel is not null)
        {
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: true);
        }
    }

    private void UpdateRealtimeStatusPill(ChatRealtimeConnectionState state)
    {
        var l10n = LocalizationService.Current;
        var (textKey, cssClass) = state switch
        {
            ChatRealtimeConnectionState.Connected => ("ChatRealtimeLive", "live"),
            ChatRealtimeConnectionState.PollingFallback => ("ChatRealtimePolling", "polling"),
            ChatRealtimeConnectionState.Reconnecting => ("ChatRealtimeReconnecting", "reconnecting"),
            _ => ("ChatRealtimeOffline", "offline"),
        };

        RealtimeStatusText.Text = l10n.GetString(textKey);
        RealtimeStatusDot.Classes.Set("live", cssClass == "live");
        RealtimeStatusDot.Classes.Set("polling", cssClass == "polling");
        RealtimeStatusDot.Classes.Set("reconnecting", cssClass == "reconnecting");
    }

    private void BuildComposerEmojiPicker()
    {
        ComposerEmojiPanel.Children.Clear();
        foreach (var emoji in ComposerEmojis)
        {
            var btn = new Button
            {
                Classes = { "mac-ghost" },
                Content = emoji,
                Width = 36,
                Height = 34,
                Padding = new Thickness(0),
                FontSize = 17,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var captured = emoji;
            btn.Click += (_, _) =>
            {
                InsertTextIntoComposer(captured);
                EmojiPickerButton.Flyout?.Hide();
            };
            ComposerEmojiPanel.Children.Add(btn);
        }
    }

    private void InsertTextIntoComposer(string text)
    {
        if (!MessageInputBox.IsEnabled)
        {
            return;
        }

        var current = MessageInputBox.Text ?? string.Empty;
        var caret = Math.Clamp(MessageInputBox.CaretIndex, 0, current.Length);
        MessageInputBox.Text = current.Insert(caret, text);
        MessageInputBox.CaretIndex = caret + text.Length;
        MessageInputBox.Focus();
    }

    private async Task LoadChannelsAndSettingsAsync(bool showLoading)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        if (showLoading)
        {
            SetChannelsState(loading: true, error: null);
        }

        try
        {
            try
            {
                var users = await AppRuntimeServices.Current.ChatRepository.ListUsersAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
                _users.Clear();
                foreach (var u in users)
                {
                    _users[u.UserId] = u;
                }
            }
            catch
            {
                // 用户目录读取失败时保留原始会话名称降级展示。
            }

            if (_adminSettings is null)
            {
                try
                {
                    _adminSettings = await AppRuntimeServices.Current.ChatRepository.ReadAdminSettingsAsync(
                        _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
                }
                catch
                {
                    // 管理员配置不可用时采用默认允许策略，不阻断消息主流程。
                }
            }

            var rawChannels = await AppRuntimeServices.Current.ChatRepository.ListChannelsAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);

            var activeId = _activeChannel?.ChannelId;
            var profileId = _workspace.SavedProfile.Id;
            var currentUser = _workspace.SavedProfile.UsernameHint;

            _allChannels.Clear();
            foreach (var ch in rawChannels)
            {
                var isPinned = _pinnedStore.IsPinned(profileId, ch.ChannelId);
                _lastMessagePreviews.TryGetValue(ch.ChannelId, out var preview);
                long? lastPostOverride = _lastPostTimestamps.TryGetValue(ch.ChannelId, out var cachedTs) ? cachedTs : null;
                _allChannels.Add(new ChatChannelItem(ch, _users, currentUser, isPinned, preview, lastPostOverride));
            }

            _channelsLoadedOnce = true;
            ApplyChannelFilterAndSort(preserveChannelId: activeId);
            ReportAggregateUnreadCount();
        }
        catch (Exception ex)
        {
            if (showLoading || _allChannels.Count == 0)
            {
                SetChannelsState(loading: false, error: LocalizationService.Current.GetErrorMessage(ex));
            }
            else
            {
                NotifyError(ex);
            }
        }
    }

    private void RebuildChannelModelsPreservingSelection()
    {
        if (_workspace is null || _allChannels.Count == 0)
        {
            return;
        }

        var activeId = _activeChannel?.ChannelId;
        var profileId = _workspace.SavedProfile.Id;
        var currentUser = _workspace.SavedProfile.UsernameHint;
        var snapshot = _allChannels.Select(static c => c.Channel).ToArray();

        _allChannels.Clear();
        foreach (var ch in snapshot)
        {
            var isPinned = _pinnedStore.IsPinned(profileId, ch.ChannelId);
            _lastMessagePreviews.TryGetValue(ch.ChannelId, out var preview);
            long? lastPostOverride = _lastPostTimestamps.TryGetValue(ch.ChannelId, out var cachedTs) ? cachedTs : null;
            _allChannels.Add(new ChatChannelItem(ch, _users, currentUser, isPinned, preview, lastPostOverride));
        }

        ApplyChannelFilterAndSort(preserveChannelId: activeId);
    }

    private void ApplyChannelFilterAndSort(string? preserveChannelId = null)
    {
        var keyword = (ConversationFilterBox.Text ?? string.Empty).Trim();
        ClearConversationFilterButton.IsVisible = !string.IsNullOrEmpty(keyword);

        var sorted = _allChannels
            .OrderByDescending(static c => c.IsPinned)
            .ThenByDescending(static c => c.LastPostAt)
            .ThenBy(static c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Where(c => string.IsNullOrEmpty(keyword) ||
                        c.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                        c.LastMessagePreview.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var targetId = preserveChannelId ?? _activeChannel?.ChannelId;

        _isRebindingChannels = true;
        try
        {
            _visibleChannels.Clear();
            foreach (var item in sorted)
            {
                _visibleChannels.Add(item);
            }

            if (_allChannels.Count == 0)
            {
                SetChannelsState(loading: false, error: null, empty: true);
            }
            else if (_visibleChannels.Count == 0)
            {
                SetChannelsState(loading: false, error: null, filteredEmpty: true);
            }
            else
            {
                SetChannelsState(loading: false, error: null);
                if (!string.IsNullOrEmpty(targetId))
                {
                    var match = _visibleChannels.FirstOrDefault(c => string.Equals(c.ChannelId, targetId, StringComparison.Ordinal));
                    if (match is not null)
                    {
                        if (!ReferenceEquals(ChannelsList.SelectedItem, match))
                        {
                            ChannelsList.SelectedItem = match;
                        }

                        if (IsSameActiveChannel(match.ChannelId))
                        {
                            // 同一会话在侧栏刷新后仅原地更新对象引用与标题栏，不清空消息流、不触发整页加载态。
                            _activeChannel = match;
                            UpdateActiveChannelHeader();
                            UpdateComposerEnabledState();
                        }
                    }
                }
            }
        }
        finally
        {
            _isRebindingChannels = false;
        }
    }

    private void SetChannelsState(bool loading, string? error, bool empty = false, bool filteredEmpty = false)
    {
        ChannelsLoadingPanel.IsVisible = loading;
        ChannelsErrorPanel.IsVisible = !loading && !string.IsNullOrEmpty(error);
        if (!string.IsNullOrEmpty(error))
        {
            ChannelsErrorText.Text = error;
        }

        ChannelsEmptyPanel.IsVisible = !loading && string.IsNullOrEmpty(error) && empty;
        ChannelsFilteredEmptyPanel.IsVisible = !loading && string.IsNullOrEmpty(error) && !empty && filteredEmpty;
        ChannelsList.IsVisible = !loading && string.IsNullOrEmpty(error) && !empty && !filteredEmpty;
    }

    private void ReportAggregateUnreadCount()
    {
        var total = _allChannels.Sum(static c => Math.Max(0, c.UnreadCount));
        AppRuntimeServices.Current.ReportChatUnreadCount(total);
    }

    private bool IsSameActiveChannel(string? channelId) =>
        _activeChannel is not null &&
        !string.IsNullOrEmpty(channelId) &&
        string.Equals(_activeChannel.ChannelId, channelId, StringComparison.Ordinal);

    private void ChannelsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRebindingChannels)
        {
            return;
        }

        ActivateChannel(ChannelsList.SelectedItem as ChatChannelItem);
    }

    private void ActivateChannel(ChatChannelItem? next)
    {
        if (ReferenceEquals(next, _activeChannel))
        {
            return;
        }

        if (next is not null && IsSameActiveChannel(next.ChannelId))
        {
            // 同一 ChannelId 重新绑定时仅更新活动实例与头部元数据，保留现有消息流不闪白。
            _activeChannel = next;
            UpdateActiveChannelHeader();
            UpdateComposerEnabledState();
            return;
        }

        _channelSwitchGeneration++;
        _voicePlayer.Stop();
        _activeChannel = next;
        _hasOlderMessages = false;
        _isNearBottom = true;
        JumpToBottomButton.IsVisible = false;
        ExitMultiSelectMode();
        ClearStagedAttachment();
        UpdateActiveChannelPinnedBadge(0);
        UpdateActiveChannelHeader();
        UpdateComposerEnabledState();

        if (_activeChannel is null)
        {
            _posts.Clear();
            SetPostsState(noSelection: true);
            return;
        }

        _ = LoadPostsAsync(_activeChannel, showLoading: true, autoScrollIfNearBottom: false, forceScrollToBottom: true);
        _ = RefreshActiveChannelPinnedCountAsync(_activeChannel);
    }

    private void UpdateActiveChannelHeader()
    {
        var l10n = LocalizationService.Current;
        if (_activeChannel is null)
        {
            ActiveChannelAvatar.IsVisible = false;
            ActiveChannelTitle.Text = l10n.GetString("SidebarChatLabel.Text");
            ActiveChannelMembersPill.IsVisible = false;
            ActiveChannelPinnedPill.IsVisible = false;
            ActiveChannelEncryptedPill.IsVisible = false;
            ActiveChannelSubtitle.IsVisible = false;
            UpdateActiveChannelMetaRowVisibility();
            EncryptedReadOnlyBanner.IsVisible = false;
            SetHeaderActionButtonsEnabled(false);
            return;
        }

        ActiveChannelAvatar.IsVisible = true;
        ActiveChannelInitials.Text = _activeChannel.AvatarInitials;
        for (var i = 0; i < 6; i++)
        {
            ActiveChannelAvatar.Classes.Set($"av{i}", _activeChannel.AvatarSlot == i);
        }

        ActiveChannelTitle.Text = _activeChannel.DisplayName;

        ActiveChannelMembersPill.IsVisible = _activeChannel.MemberCount > 0;
        if (_activeChannel.MemberCount > 0)
        {
            ActiveChannelMembersText.Text = l10n.Format("ChatChannelMemberCount", _activeChannel.MemberCount);
        }

        ActiveChannelEncryptedPill.IsVisible = _activeChannel.IsEncrypted;

        var subtitleParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_activeChannel.Purpose))
        {
            subtitleParts.Add(_activeChannel.Purpose);
        }
        else if (!string.IsNullOrWhiteSpace(_activeChannel.LocalizedPeerStatus))
        {
            subtitleParts.Add(_activeChannel.LocalizedPeerStatus);
        }

        ActiveChannelSubtitle.Text = string.Join(" · ", subtitleParts);
        ActiveChannelSubtitle.IsVisible = subtitleParts.Count > 0;
        UpdateActiveChannelMetaRowVisibility();
        EncryptedReadOnlyBanner.IsVisible = _activeChannel.IsEncrypted;
        SetHeaderActionButtonsEnabled(true);
    }

    private void UpdateActiveChannelPinnedBadge(int pinnedCount)
    {
        var count = Math.Max(0, pinnedCount);
        ActiveChannelPinnedPill.IsVisible = _activeChannel is not null && count > 0;
        if (count > 0)
        {
            ActiveChannelPinnedText.Text = LocalizationService.Current.Format("ChatHeaderPinnedCountBadge", count);
        }

        UpdateActiveChannelMetaRowVisibility();
    }

    private void UpdateActiveChannelMetaRowVisibility()
    {
        ActiveChannelMetaRow.IsVisible =
            ActiveChannelMembersPill.IsVisible ||
            ActiveChannelPinnedPill.IsVisible ||
            ActiveChannelEncryptedPill.IsVisible ||
            ActiveChannelSubtitle.IsVisible;
    }

    private async Task RefreshActiveChannelPinnedCountAsync(ChatChannelItem channelItem)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        var switchGeneration = _channelSwitchGeneration;
        try
        {
            var pinned = await AppRuntimeServices.Current.ChatRepository.ListPinnedPostsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                channelItem.ChannelId,
                offset: 0,
                limit: 100);
            if (_disposed || switchGeneration != _channelSwitchGeneration || !IsSameActiveChannel(channelItem.ChannelId))
            {
                return;
            }

            UpdateActiveChannelPinnedBadge(pinned.Count);
        }
        catch
        {
            // 置顶数量接口不可用时回退使用当前已加载消息中的置顶统计，不阻断阅读。
            if (!_disposed && switchGeneration == _channelSwitchGeneration && IsSameActiveChannel(channelItem.ChannelId))
            {
                UpdateActiveChannelPinnedBadge(_posts.Count(static p => p.IsPinned));
            }
        }
    }

    private void SetHeaderActionButtonsEnabled(bool enabled)
    {
        MembersButton.IsEnabled = enabled;
        PinnedMessagesButton.IsEnabled = enabled;
        RemindersButton.IsEnabled = enabled;
        ScheduledMessagesButton.IsEnabled = enabled;
        MultiSelectToggleButton.IsEnabled = enabled;
        RefreshMessagesButton.IsEnabled = enabled;
        CloseChannelButton.IsEnabled = enabled;
    }

    private void UpdateComposerEnabledState()
    {
        var canCompose = _activeChannel is not null && !_activeChannel.IsEncrypted && !_isSending;
        var canUpload = canCompose && (_adminSettings is null || _adminSettings.AllowPcUpload);

        MessageInputBox.IsEnabled = canCompose;
        SendButton.IsEnabled = canCompose;
        AttachButton.IsEnabled = canUpload;
        EmojiPickerButton.IsEnabled = canCompose;
        CreatePollButton.IsEnabled = canCompose;
        ScheduleComposerButton.IsEnabled = canCompose;
    }

    private async Task LoadPostsAsync(
        ChatChannelItem channelItem,
        bool showLoading,
        bool autoScrollIfNearBottom = true,
        bool forceScrollToBottom = false)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        var switchGeneration = _channelSwitchGeneration;
        if (showLoading)
        {
            SetPostsState(loading: true);
        }

        try
        {
            const int pageSize = 50;
            var list = await AppRuntimeServices.Current.ChatRepository.ListPostsAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                channelItem.ChannelId, prevCount: pageSize);

            if (_disposed || switchGeneration != _channelSwitchGeneration || !IsSameActiveChannel(channelItem.ChannelId))
            {
                return;
            }

            var currentChannel = _activeChannel ?? channelItem;
            var ordered = list.OrderBy(static p => p.CreatedAt).ThenBy(static p => p.PostId, StringComparer.Ordinal).ToArray();
            _hasOlderMessages = ordered.Length >= pageSize;
            LoadOlderButton.IsVisible = _hasOlderMessages;

            PopulatePosts(ordered);

            if (ordered.Length > 0)
            {
                var latest = ordered[^1];
                var preview = BuildPreviewSnippet(latest);
                var latestTimestamp = ordered.Max(static p => p.CreatedAt);
                if (!string.IsNullOrEmpty(preview))
                {
                    _lastMessagePreviews[currentChannel.ChannelId] = preview;
                }

                if (latestTimestamp > 0)
                {
                    _lastPostTimestamps[currentChannel.ChannelId] = latestTimestamp;
                }

                currentChannel.UpdateLastActivity(latestTimestamp, preview);

                // 标记会话已读并立即刷新侧栏与主导航未读/提及角标；同一最新时间戳仅上报一次，避免实时回声触发反复刷新。
                var hadUnread = currentChannel.UnreadCount > 0 || currentChannel.UnreadMentionCount > 0;
                if (hadUnread)
                {
                    currentChannel.UnreadCount = 0;
                    currentChannel.UnreadMentionCount = 0;
                    ReportAggregateUnreadCount();
                }

                var shouldMarkViewed = hadUnread ||
                    !_lastMarkedViewTimestamps.TryGetValue(currentChannel.ChannelId, out var prevMarkedAt) ||
                    latestTimestamp > prevMarkedAt;
                if (shouldMarkViewed && latestTimestamp > 0)
                {
                    _lastMarkedViewTimestamps[currentChannel.ChannelId] = latestTimestamp;
                    _ = MarkViewedSafelyAsync(currentChannel.ChannelId, latestTimestamp);
                }
            }

            if (_posts.Any(static p => p.IsPinned) && !ActiveChannelPinnedPill.IsVisible)
            {
                UpdateActiveChannelPinnedBadge(_posts.Count(static p => p.IsPinned));
            }

            if (ordered.Length == 0)
            {
                SetPostsState(empty: true);
            }
            else
            {
                SetPostsState(normal: true);
                if (forceScrollToBottom || (autoScrollIfNearBottom && _isNearBottom))
                {
                    ScrollMessagesToBottomDeferred();
                }
            }
        }
        catch (Exception ex)
        {
            if (_disposed || switchGeneration != _channelSwitchGeneration || !IsSameActiveChannel(channelItem.ChannelId))
            {
                return;
            }

            if (showLoading || _posts.Count == 0)
            {
                SetPostsState(error: LocalizationService.Current.GetErrorMessage(ex));
            }
            else
            {
                NotifyError(ex);
            }
        }
    }

    private async Task MarkViewedSafelyAsync(string channelId, long lastViewAt)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.ChatRepository.MarkChannelViewedAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                channelId, lastViewAt);
        }
        catch
        {
            // 已读上报失败不打断当前消息阅读。
        }
    }

    private void PopulatePosts(IReadOnlyList<ChatPost> orderedPosts)
    {
        var selectedIds = _posts.Where(static p => p.IsSelected).Select(static p => p.PostId).ToHashSet(StringComparer.Ordinal);
        var currentUser = _workspace?.SavedProfile.UsernameHint;
        var showSenderLabel = _activeChannel?.IsGroup == true;
        DateTimeOffset? prevTime = null;
        ChatPost? prevVisiblePost = null;

        var desired = new List<ChatPostItem>(orderedPosts.Count);
        foreach (var post in orderedPosts)
        {
            // 二次兜底过滤空系统/机器人辅助记录，彻底避免空白或占位气泡。
            if (!ChatPostDisplayRules.ShouldDisplayPost(post))
            {
                continue;
            }

            var curTime = ChatTimeFormatter.ToLocalDateTime(post.CreatedAt);
            string? divider = null;
            if (curTime is not null &&
                (prevTime is null || curTime.Value.Date != prevTime.Value.Date || (curTime.Value - prevTime.Value).TotalMinutes >= 15))
            {
                divider = ChatTimeFormatter.FormatTimeDivider(post.CreatedAt);
            }

            var groupedWithPrev = string.IsNullOrEmpty(divider) &&
                                  prevVisiblePost is not null &&
                                  prevVisiblePost.CreatorId == post.CreatorId &&
                                  prevTime is not null &&
                                  curTime is not null &&
                                  (curTime.Value - prevTime.Value).TotalMinutes < 5;

            var item = new ChatPostItem(
                post,
                _users,
                currentUser,
                divider,
                _isMultiSelectMode,
                isGroupedWithPrevious: groupedWithPrev,
                showSenderLabel: showSenderLabel)
            {
                IsSelected = selectedIds.Contains(post.PostId),
            };
            desired.Add(item);

            prevTime = curTime;
            prevVisiblePost = item.IsSystemNotice ? null : post;
        }

        // 同会话实时刷新时就地差量合并，避免整表 Clear 导致滚动跳动与文本选区丢失。
        var sameChannel = _posts.Count > 0 && desired.Count > 0 &&
                          string.Equals(_posts[0].ChannelId, desired[0].ChannelId, StringComparison.Ordinal);
        if (!sameChannel)
        {
            _posts.Clear();
            foreach (var item in desired)
            {
                _posts.Add(item);
            }
        }
        else
        {
            var desiredIds = desired.Select(static d => d.PostId).ToHashSet(StringComparer.Ordinal);
            for (var i = _posts.Count - 1; i >= 0; i--)
            {
                if (!desiredIds.Contains(_posts[i].PostId))
                {
                    _posts.RemoveAt(i);
                }
            }

            for (var i = 0; i < desired.Count; i++)
            {
                var next = desired[i];
                if (i < _posts.Count && string.Equals(_posts[i].PostId, next.PostId, StringComparison.Ordinal))
                {
                    if (!IsEquivalentPostItem(_posts[i], next))
                    {
                        _posts[i] = next;
                    }
                    else
                    {
                        _posts[i].IsSelectionMode = _isMultiSelectMode;
                        _posts[i].IsSelected = next.IsSelected;
                    }

                    continue;
                }

                var existingIdx = -1;
                for (var j = i + 1; j < _posts.Count; j++)
                {
                    if (string.Equals(_posts[j].PostId, next.PostId, StringComparison.Ordinal))
                    {
                        existingIdx = j;
                        break;
                    }
                }

                if (existingIdx >= 0)
                {
                    var existing = _posts[existingIdx];
                    _posts.Move(existingIdx, i);
                    if (!IsEquivalentPostItem(existing, next))
                    {
                        _posts[i] = next;
                    }
                    else
                    {
                        existing.IsSelectionMode = _isMultiSelectMode;
                        existing.IsSelected = next.IsSelected;
                    }
                }
                else
                {
                    _posts.Insert(i, next);
                }
            }
        }

        _voicePlayer.RebindActiveItem(_posts);
        UpdateMultiSelectBarText();
        StartLoadingThumbnails(_posts.ToArray());
    }

    private static bool IsEquivalentPostItem(ChatPostItem a, ChatPostItem b)
    {
        if (!string.Equals(a.Message, b.Message, StringComparison.Ordinal) ||
            a.IsPinned != b.IsPinned ||
            a.IsEdited != b.IsEdited ||
            a.IsDeleted != b.IsDeleted ||
            a.HasReminder != b.HasReminder ||
            a.ThreadReplyCount != b.ThreadReplyCount ||
            a.IsGroupedWithPrevious != b.IsGroupedWithPrevious ||
            !string.Equals(a.TimeDividerText, b.TimeDividerText, StringComparison.Ordinal) ||
            a.Attachments.Count != b.Attachments.Count ||
            a.Reactions.Count != b.Reactions.Count ||
            a.HasPoll != b.HasPoll)
        {
            return false;
        }

        for (var i = 0; i < a.Reactions.Count; i++)
        {
            if (a.Reactions[i] != b.Reactions[i])
            {
                return false;
            }
        }

        if (a.Poll is not null && b.Poll is not null)
        {
            if (a.Poll.IsClosed != b.Poll.IsClosed ||
                !string.Equals(a.Poll.MetaSummary, b.Poll.MetaSummary, StringComparison.Ordinal) ||
                a.Poll.Choices.Count != b.Poll.Choices.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Poll.Choices.Count; i++)
            {
                if (a.Poll.Choices[i] != b.Poll.Choices[i])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void RebuildPostItemsFromCurrentPosts()
    {
        var raw = _posts.Select(static p => p.Post).ToArray();
        PopulatePosts(raw);
    }

    private void SetPostsState(
        bool noSelection = false,
        bool loading = false,
        string? error = null,
        bool empty = false,
        bool normal = false)
    {
        NoChannelSelectedPanel.IsVisible = noSelection;
        PostsLoadingPanel.IsVisible = loading;
        PostsErrorPanel.IsVisible = !string.IsNullOrEmpty(error);
        if (!string.IsNullOrEmpty(error))
        {
            PostsErrorText.Text = error;
        }

        PostsEmptyPanel.IsVisible = empty;
        MessagesScrollViewer.IsVisible = normal;
        if (!normal)
        {
            JumpToBottomButton.IsVisible = false;
        }
    }

    private void StartLoadingThumbnails(IReadOnlyList<ChatPostItem> postItems)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        CancelThumbnails();
        _thumbCts = new CancellationTokenSource();
        var token = _thumbCts.Token;

        foreach (var post in postItems)
        {
            foreach (var att in post.Attachments)
            {
                if (!att.IsImage && !att.IsVideo)
                {
                    continue;
                }

                if (att.HasThumbnail)
                {
                    continue;
                }

                var cacheKey = $"{att.PostId}:{att.FileId}";
                if (_thumbnailCache.TryGetValue(cacheKey, out var cached))
                {
                    att.Thumbnail = cached;
                    continue;
                }

                _ = LoadAttachmentThumbnailAsync(att, cacheKey, token);
            }
        }
    }

    private async Task LoadAttachmentThumbnailAsync(ChatAttachmentItem attachment, string cacheKey, CancellationToken ct)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        attachment.IsLoadingThumbnail = true;
        var entered = false;
        try
        {
            await _thumbGate.WaitAsync(ct);
            entered = true;

            byte[]? payload = null;
            var decodeHintName = "thumb.jpg";
            var repo = AppRuntimeServices.Current.ChatRepository;
            var profile = _workspace.ActiveConnectionProfile;
            var caps = _workspace.Capabilities;
            var session = _workspace.Session;

            foreach (var thumbType in new[] { "sm", "lg" })
            {
                try
                {
                    await using var thumbStream = await repo.OpenAttachmentStreamAsync(
                        profile, caps, session,
                        attachment.PostId, attachment.FileId, thumbnail: true, thumbnailType: thumbType, ct: ct);
                    using var ms = new MemoryStream();
                    await thumbStream.CopyToAsync(ms, ct);
                    var bytes = ms.ToArray();
                    if (bytes.Length > 0)
                    {
                        payload = bytes;
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                }
            }

            // 图片附件若服务端无缩略图，回退拉取原图流并走统一解码器（含 WIC HEIC/WebP 支持）；视频不下载整文件作缩略图。
            if (payload is null && attachment.IsImage)
            {
                await using var rawStream = await repo.OpenAttachmentStreamAsync(
                    profile, caps, session,
                    attachment.PostId, attachment.FileId, thumbnail: false, ct: ct);
                using var ms = new MemoryStream();
                await rawStream.CopyToAsync(ms, ct);
                payload = ms.ToArray();
                decodeHintName = attachment.FileName;
            }

            if (payload is not { Length: > 0 })
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_disposed)
                    {
                        attachment.ThumbnailFailed = true;
                    }
                });
                return;
            }

            var decoded = await AnimatedImageDecoder.DecodeAsync(payload, decodeHintName, ct);
            var bitmap = decoded.PrimaryFrame;
            for (var i = 1; i < decoded.Frames.Count; i++)
            {
                decoded.Frames[i].Dispose();
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    return;
                }

                if (_thumbnailCache.TryGetValue(cacheKey, out var existing))
                {
                    bitmap.Dispose();
                    attachment.Thumbnail = existing;
                }
                else
                {
                    _thumbnailCache[cacheKey] = bitmap;
                    attachment.Thumbnail = bitmap;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // 切换会话取消缩略图加载属正常流程。
        }
        catch
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    attachment.ThumbnailFailed = true;
                }
            });
        }
        finally
        {
            if (entered && !_disposed)
            {
                try
                {
                    _thumbGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // 视图释放时忽略。
                }
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    attachment.IsLoadingThumbnail = false;
                }
            });
        }
    }

    private void CancelThumbnails()
    {
        var cts = Interlocked.Exchange(ref _thumbCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    private void DisposeCachedThumbnails()
    {
        foreach (var post in _posts)
        {
            foreach (var att in post.Attachments)
            {
                att.Thumbnail = null;
            }
        }

        foreach (var bmp in _thumbnailCache.Values)
        {
            bmp.Dispose();
        }

        _thumbnailCache.Clear();
    }

    private void ScrollMessagesToBottomDeferred()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !MessagesScrollViewer.IsVisible)
            {
                return;
            }

            MessagesScrollViewer.ScrollToEnd();
            _isNearBottom = true;
            JumpToBottomButton.IsVisible = false;
        }, DispatcherPriority.Background);
    }

    private void MessagesScrollViewer_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        var maxOffsetY = Math.Max(0, MessagesScrollViewer.Extent.Height - MessagesScrollViewer.Viewport.Height);
        var distanceFromBottom = maxOffsetY - MessagesScrollViewer.Offset.Y;
        _isNearBottom = distanceFromBottom <= 80;
        JumpToBottomButton.IsVisible = MessagesScrollViewer.IsVisible && maxOffsetY > 180 && distanceFromBottom > 140;
    }

    private void JumpToBottomButton_Click(object? sender, RoutedEventArgs e)
    {
        MessagesScrollViewer.ScrollToEnd();
        _isNearBottom = true;
        JumpToBottomButton.IsVisible = false;
    }

    private async void LoadOlderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _activeChannel is null || _isLoadingOlder || _posts.Count == 0)
        {
            return;
        }

        var channel = _activeChannel;
        var oldestPostId = _posts[0].PostId;
        var previousExtent = MessagesScrollViewer.Extent.Height;
        var previousOffsetY = MessagesScrollViewer.Offset.Y;

        _isLoadingOlder = true;
        LoadOlderButton.IsEnabled = false;
        try
        {
            var switchGeneration = _channelSwitchGeneration;
            const int pageSize = 50;
            var older = await AppRuntimeServices.Current.ChatRepository.ListPostsBeforeAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                channel.ChannelId, oldestPostId, prevCount: pageSize);

            if (_disposed || switchGeneration != _channelSwitchGeneration || !IsSameActiveChannel(channel.ChannelId))
            {
                return;
            }

            if (older.Count == 0)
            {
                _hasOlderMessages = false;
                LoadOlderButton.IsVisible = false;
                AppRuntimeServices.Current.ShowToast(
                    LocalizationService.Current.GetString("ChatNoOlderMessagesToast"),
                    ToastKind.Info);
                return;
            }

            _hasOlderMessages = older.Count >= pageSize;
            LoadOlderButton.IsVisible = _hasOlderMessages;

            var existingIds = _posts.Select(static p => p.PostId).ToHashSet(StringComparer.Ordinal);
            var combined = older
                .Where(p => !existingIds.Contains(p.PostId))
                .Concat(_posts.Select(static p => p.Post))
                .OrderBy(static p => p.CreatedAt)
                .ThenBy(static p => p.PostId, StringComparer.Ordinal)
                .ToArray();

            PopulatePosts(combined);

            // 保持原阅读位置不跳回顶部
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed)
                {
                    return;
                }

                var delta = Math.Max(0, MessagesScrollViewer.Extent.Height - previousExtent);
                MessagesScrollViewer.Offset = new Vector(MessagesScrollViewer.Offset.X, previousOffsetY + delta);
            }, DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            _isLoadingOlder = false;
            LoadOlderButton.IsEnabled = true;
        }
    }

    private void ConversationFilterBox_TextChanged(object? sender, TextChangedEventArgs e) =>
        ApplyChannelFilterAndSort();

    private void ClearConversationFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        ConversationFilterBox.Text = string.Empty;
        ApplyChannelFilterAndSort();
    }

    private void RefreshChannelsButton_Click(object? sender, RoutedEventArgs e) =>
        _ = LoadChannelsAndSettingsAsync(showLoading: _allChannels.Count == 0);

    private void RefreshMessagesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeChannel is not null)
        {
            _ = LoadPostsAsync(_activeChannel, showLoading: _posts.Count == 0, autoScrollIfNearBottom: true);
        }
    }

    private async void NewChatButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        if (_users.Count == 0)
        {
            await LoadChannelsAndSettingsAsync(showLoading: false);
        }

        var created = await ChatDialogs.ShowNewChatDialogAsync(
            _hostWindow, _workspace, _users, _workspace.SavedProfile.UsernameHint);
        if (created is null)
        {
            return;
        }

        await LoadChannelsAndSettingsAsync(showLoading: false);
        SelectChannelById(created.ChannelId);
    }

    private async void SearchMessagesButton_Click(object? sender, RoutedEventArgs e)
    {
        await OpenSearchDialogAsync();
    }

    private async Task OpenSearchDialogAsync()
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        var targetChannelId = await ChatDialogs.ShowSearchDialogAsync(
            _hostWindow, _workspace, _users, _allChannels, _activeChannel);
        if (!string.IsNullOrEmpty(targetChannelId))
        {
            SelectChannelById(targetChannelId);
        }
    }

    private void SelectChannelById(string channelId)
    {
        var match = _visibleChannels.FirstOrDefault(c => string.Equals(c.ChannelId, channelId, StringComparison.Ordinal));
        if (match is null && !string.IsNullOrEmpty(ConversationFilterBox.Text))
        {
            ConversationFilterBox.Text = string.Empty;
            ApplyChannelFilterAndSort(preserveChannelId: _activeChannel?.ChannelId);
            match = _visibleChannels.FirstOrDefault(c => string.Equals(c.ChannelId, channelId, StringComparison.Ordinal));
        }

        if (match is not null)
        {
            ChannelsList.SelectedItem = match;
            ActivateChannel(match);
        }
    }

    private async void MembersButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        await ChatDialogs.ShowMembersDialogAsync(_hostWindow, _workspace, _activeChannel, _users);
    }

    private async void PinnedMessagesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        var changed = await ChatDialogs.ShowPinnedMessagesDialogAsync(_hostWindow, _workspace, _activeChannel, _users);
        if (changed && _activeChannel is not null)
        {
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
            _ = RefreshActiveChannelPinnedCountAsync(_activeChannel);
        }
    }

    private async void RemindersButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        await ChatDialogs.ShowRemindersDialogAsync(_hostWindow, _workspace, _activeChannel);
    }

    private async void ScheduledMessagesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        await ChatDialogs.ShowScheduledMessagesDialogAsync(_hostWindow, _workspace, _activeChannel);
    }

    private void ChannelContextPin_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || sender is not MenuItem { Tag: ChatChannelItem item })
        {
            return;
        }

        var pinned = _pinnedStore.TogglePinned(_workspace.SavedProfile.Id, item.ChannelId);
        item.IsPinned = pinned;
        ApplyChannelFilterAndSort(preserveChannelId: _activeChannel?.ChannelId);
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.GetString(pinned ? "ChatToastConversationPinned" : "ChatToastConversationUnpinned"),
            ToastKind.Info);
    }

    private async void ChannelContextClose_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ChatChannelItem item })
        {
            await ConfirmAndCloseChannelAsync(item);
        }
    }

    private async void CloseChannelButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeChannel is not null)
        {
            await ConfirmAndCloseChannelAsync(_activeChannel);
        }
    }

    private async Task ConfirmAndCloseChannelAsync(ChatChannelItem channelItem)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            _hostWindow,
            l10n.GetString("ChatCloseChannelConfirmTitle"),
            l10n.Format("ChatCloseChannelConfirmMessage", channelItem.DisplayName),
            l10n.GetString("ChatCloseChannelButton.Content"),
            l10n.GetString("ActionCancel"),
            isDestructive: false);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.ChatRepository.CloseChannelAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, channelItem.ChannelId);

            if (IsSameActiveChannel(channelItem.ChannelId))
            {
                _channelSwitchGeneration++;
                _activeChannel = null;
                _posts.Clear();
                UpdateActiveChannelHeader();
                UpdateComposerEnabledState();
                SetPostsState(noSelection: true);
            }

            AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastConversationHidden"), ToastKind.Success);
            await LoadChannelsAndSettingsAsync(showLoading: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private void MultiSelectToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isMultiSelectMode)
        {
            ExitMultiSelectMode();
        }
        else
        {
            EnterMultiSelectMode(initialPost: null);
        }
    }

    private void EnterMultiSelectMode(ChatPostItem? initialPost)
    {
        _isMultiSelectMode = true;
        MultiSelectToggleButton.Classes.Set("active", true);
        MultiSelectBar.IsVisible = true;
        foreach (var item in _posts)
        {
            item.IsSelectionMode = true;
            if (initialPost is not null && string.Equals(item.PostId, initialPost.PostId, StringComparison.Ordinal))
            {
                item.IsSelected = true;
            }
        }

        UpdateMultiSelectBarText();
    }

    private void ExitMultiSelectMode()
    {
        _isMultiSelectMode = false;
        MultiSelectToggleButton.Classes.Set("active", false);
        MultiSelectBar.IsVisible = false;
        foreach (var item in _posts)
        {
            item.IsSelectionMode = false;
        }
    }

    private void ExitMultiSelectButton_Click(object? sender, RoutedEventArgs e) => ExitMultiSelectMode();

    private void MessageSelectionCheck_Click(object? sender, RoutedEventArgs e) => UpdateMultiSelectBarText();

    private void MessageRow_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isMultiSelectMode ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            sender is not Border { DataContext: ChatPostItem item })
        {
            return;
        }

        // 点击行内复选框或按钮时由控件本身处理，其余区域点击即切换勾选状态。
        if (e.Source is Visual src &&
            src.GetSelfAndVisualAncestors().Any(static v => v is CheckBox or Button))
        {
            return;
        }

        item.IsSelected = !item.IsSelected;
        UpdateMultiSelectBarText();
        e.Handled = true;
    }

    private void UpdateMultiSelectBarText()
    {
        var count = _posts.Count(static p => p.IsSelected);
        MultiSelectCountText.Text = LocalizationService.Current.Format("ChatMultiSelectCount", count);
        BatchForwardButton.IsEnabled = count > 0;
        BatchDeleteButton.IsEnabled = count > 0;
    }

    private async void BatchForwardButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = _posts.Where(static p => p.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        await ForwardPostsAsync(selected);
        ExitMultiSelectMode();
    }

    private async void BatchDeleteButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        var selected = _posts.Where(static p => p.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            _hostWindow,
            l10n.GetString("ChatDeleteBatchConfirmTitle"),
            l10n.Format("ChatDeleteBatchConfirmMessage", selected.Length),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        var deletedCount = 0;
        var failedCount = 0;
        foreach (var post in selected)
        {
            try
            {
                await AppRuntimeServices.Current.ChatRepository.DeleteMessageAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, post.PostId);
                deletedCount++;
            }
            catch
            {
                failedCount++;
            }
        }

        ExitMultiSelectMode();
        if (failedCount == 0)
        {
            AppRuntimeServices.Current.ShowToast(l10n.Format("ChatToastBatchDeleted", deletedCount), ToastKind.Success);
        }
        else
        {
            AppRuntimeServices.Current.ShowToast(
                l10n.Format("ChatToastBatchDeletePartial", deletedCount, failedCount),
                ToastKind.Warning);
        }

        await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
    }

    private async void MessageContextCopy_Click(object? sender, RoutedEventArgs e)
    {
        if (_hostWindow?.Clipboard is not { } clipboard ||
            !TryExtractPostItem(sender, out var item) ||
            string.IsNullOrEmpty(item.Message))
        {
            return;
        }

        await clipboard.SetTextAsync(item.Message);
        AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
    }

    private async void MessageContextThread_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractPostItem(sender, out var item))
        {
            await OpenThreadAsync(item);
        }
    }

    private async void MessageThreadPill_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractPostItem(sender, out var item))
        {
            await OpenThreadAsync(item);
        }
    }

    private async Task OpenThreadAsync(ChatPostItem postItem)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null)
        {
            return;
        }

        var replied = await ChatDialogs.ShowThreadDialogAsync(_hostWindow, _workspace, _activeChannel, postItem, _users);
        if (replied && _activeChannel is not null)
        {
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
        }
    }

    private async void MessageContextReact_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || !TryExtractPostItem(sender, out var item))
        {
            return;
        }

        // 从悬浮动作栏按钮触发时使用轻量级就地 Flyout 气泡，避免重量级模态框打断聊天流。
        if (sender is Control anchor && sender is not MenuItem)
        {
            var flyout = new Flyout { Placement = PlacementMode.Top };
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var emoji in ChatDialogs.DefaultQuickEmojis)
            {
                var captured = emoji;
                var btn = new Button
                {
                    Classes = { "mac-ghost" },
                    Content = emoji,
                    Width = 34,
                    Height = 34,
                    Padding = new Thickness(0),
                    FontSize = 17,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                btn.Click += async (_, _) =>
                {
                    flyout.Hide();
                    var alreadyMine = item.Reactions.Any(r =>
                        string.Equals(r.Emoji, captured, StringComparison.Ordinal) && r.SelectedByMe);
                    await ToggleReactionAsync(item.PostId, captured, alreadyMine);
                };
                strip.Children.Add(btn);
            }

            flyout.Content = strip;
            flyout.ShowAt(anchor);
            return;
        }

        var l10n = LocalizationService.Current;
        string? pickedEmoji = null;
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var emoji in ChatDialogs.DefaultQuickEmojis)
        {
            var btn = new Button
            {
                Classes = { "mac-secondary" },
                Content = emoji,
                Width = 44,
                Height = 40,
                FontSize = 18,
                Margin = new Thickness(4),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var captured = emoji;
            btn.Click += (_, _) =>
            {
                pickedEmoji = captured;
                if (TopLevel.GetTopLevel(btn) is Window w)
                {
                    w.Close();
                }
            };
            panel.Children.Add(btn);
        }

        await DialogHelper.ShowCustomContentAsync(
            _hostWindow,
            l10n.GetString("ChatReactPickerTitle"),
            panel,
            width: 390,
            height: 210,
            closeLabel: l10n.GetString("ActionCancel"));

        if (!string.IsNullOrEmpty(pickedEmoji))
        {
            var alreadyMine = item.Reactions.Any(r =>
                string.Equals(r.Emoji, pickedEmoji, StringComparison.Ordinal) && r.SelectedByMe);
            await ToggleReactionAsync(item.PostId, pickedEmoji, alreadyMine);
        }
    }

    private async void ReactionChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChatReactionChip chip })
        {
            await ToggleReactionAsync(chip.PostId, chip.Emoji, chip.SelectedByMe);
        }
    }

    private async Task ToggleReactionAsync(string postId, string emoji, bool currentlySelected)
    {
        if (_workspace is null || _activeChannel is null)
        {
            return;
        }

        try
        {
            var result = currentlySelected
                ? await AppRuntimeServices.Current.ChatRepository.RemoveReactionAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, postId, emoji)
                : await AppRuntimeServices.Current.ChatRepository.AddReactionAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, postId, emoji);

            if (result.Status == MutationResultStatus.Unsupported)
            {
                AppRuntimeServices.Current.ShowToast(
                    LocalizationService.Current.GetString("ErrorApiUnavailable"),
                    ToastKind.Warning);
                return;
            }

            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void MessageContextForward_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractPostItem(sender, out var item))
        {
            await ForwardPostsAsync([item]);
        }
    }

    private async Task ForwardPostsAsync(IReadOnlyList<ChatPostItem> items)
    {
        if (_workspace is null || _hostWindow is null || items.Count == 0)
        {
            return;
        }

        var targets = await ChatDialogs.ShowForwardDialogAsync(_hostWindow, _allChannels, items.Count);
        if (targets is null || targets.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        try
        {
            foreach (var post in items)
            {
                await AppRuntimeServices.Current.ChatRepository.ForwardMessageAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                    post.PostId, targets);
            }

            AppRuntimeServices.Current.ShowToast(
                l10n.Format("ChatToastForwarded", items.Count, targets.Count),
                ToastKind.Success);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void MessageContextPin_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _activeChannel is null || !TryExtractPostItem(sender, out var item))
        {
            return;
        }

        try
        {
            var targetPin = !item.IsPinned;
            await AppRuntimeServices.Current.ChatRepository.SetPinnedAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                _activeChannel.ChannelId, item.PostId, targetPin);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString(targetPin ? "ChatToastPinned" : "ChatToastUnpinned"),
                ToastKind.Success);
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
            _ = RefreshActiveChannelPinnedCountAsync(_activeChannel);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void MessageContextEdit_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || !TryExtractPostItem(sender, out var item))
        {
            return;
        }

        if (!item.CanEdit)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var updated = await DialogHelper.ShowTextInputAsync(
            _hostWindow,
            l10n.GetString("ChatEditMessageTitle"),
            l10n.GetString("ChatEditMessagePrompt"),
            initialValue: item.Message,
            confirmLabel: l10n.GetString("ActionSave"));
        if (string.IsNullOrWhiteSpace(updated) || string.Equals(updated, item.Message, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.ChatRepository.EditMessageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                _activeChannel.ChannelId, item.PostId, updated);
            AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastMessageEdited"), ToastKind.Success);
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void MessageContextReminder_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || !TryExtractPostItem(sender, out var item))
        {
            return;
        }

        var remindAtMs = await ChatDialogs.ShowSetReminderDialogAsync(_hostWindow, item.Message);
        if (remindAtMs is null)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.ChatRepository.CreateReminderAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                item.PostId, remindAtMs.Value);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("ChatToastReminderCreated"),
                ToastKind.Success);
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private void MessageContextMultiSelect_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractPostItem(sender, out var item))
        {
            EnterMultiSelectMode(item);
        }
    }

    private async void MessageContextDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || !TryExtractPostItem(sender, out var item))
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            _hostWindow,
            l10n.GetString("ChatDeleteMessageConfirmTitle"),
            l10n.GetString("ChatDeleteMessageConfirmMessage"),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.ChatRepository.DeleteMessageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.PostId);
            AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastMessageDeleted"), ToastKind.Success);
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
            _ = RefreshActiveChannelPinnedCountAsync(_activeChannel);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void AttachmentImagePreview_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || sender is not Button { Tag: ChatAttachmentItem att })
        {
            return;
        }

        await ChatDialogs.ShowImageLightboxDialogAsync(_hostWindow, _workspace, att);
    }

    private async void AttachmentVideoPlay_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || sender is not Button { Tag: ChatAttachmentItem att })
        {
            return;
        }

        _voicePlayer.Stop();
        await ChatDialogs.ShowVideoPlayerDialogAsync(_hostWindow, _workspace, att);
    }

    private void AttachmentVoicePlay_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || sender is not Button { Tag: ChatAttachmentItem att })
        {
            return;
        }

        _ = _voicePlayer.ToggleAsync(_workspace, att);
    }

    private void VoiceWaveformBar_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || sender is not Button { Tag: ChatWaveformBarItem bar })
        {
            return;
        }

        if (!bar.Owner.IsVoicePlaying && bar.Owner.PlaybackProgress <= 0.001)
        {
            _ = _voicePlayer.ToggleAsync(_workspace, bar.Owner);
        }
        else
        {
            _voicePlayer.Seek(bar.Owner, bar.SeekFraction);
        }
    }

    private void AttachmentVoiceSpeed_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChatAttachmentItem att })
        {
            _voicePlayer.CycleSpeed(att);
        }
    }

    private async void AttachmentDownload_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || sender is not Button { Tag: ChatAttachmentItem att })
        {
            return;
        }

        await ChatDialogs.SaveAttachmentToLocalAsync(_hostWindow, _workspace, att);
    }

    private async void PollChoiceVote_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _activeChannel is null || sender is not Button { Tag: ChatPollChoiceItem choice })
        {
            return;
        }

        try
        {
            var postItem = _posts.FirstOrDefault(p => string.Equals(p.PostId, choice.PostId, StringComparison.Ordinal));
            var choiceIds = new List<string>();
            if (postItem?.Poll is { Poll.AllowsMultipleSelection: true } pollVm)
            {
                foreach (var c in pollVm.Choices)
                {
                    if (string.Equals(c.ChoiceId, choice.ChoiceId, StringComparison.Ordinal))
                    {
                        if (!c.SelectedByMe)
                        {
                            choiceIds.Add(c.ChoiceId);
                        }
                    }
                    else if (c.SelectedByMe)
                    {
                        choiceIds.Add(c.ChoiceId);
                    }
                }
            }
            else
            {
                choiceIds.Add(choice.ChoiceId);
            }

            if (choiceIds.Count == 0)
            {
                choiceIds.Add(choice.ChoiceId);
            }

            await AppRuntimeServices.Current.ChatRepository.CastVoteAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                choice.PostId, choiceIds);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("ChatToastVoteSubmitted"),
                ToastKind.Success);
            await LoadPostsAsync(_activeChannel, showLoading: false, autoScrollIfNearBottom: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async void CreatePollButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || _activeChannel.IsEncrypted)
        {
            return;
        }

        var created = await ChatDialogs.ShowCreatePollDialogAsync(_hostWindow, _workspace, _activeChannel);
        if (created && _activeChannel is not null)
        {
            await LoadPostsAsync(_activeChannel, showLoading: false, forceScrollToBottom: true);
        }
    }

    private async void ScheduleComposerButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _activeChannel is null || _activeChannel.IsEncrypted)
        {
            return;
        }

        var draft = (MessageInputBox.Text ?? string.Empty).Trim();
        var created = await ChatDialogs.ShowCreateScheduledMessageDialogAsync(_hostWindow, _workspace, _activeChannel, draft);
        if (created && !string.IsNullOrEmpty(draft))
        {
            MessageInputBox.Text = string.Empty;
        }
    }

    private async void AttachButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_hostWindow is null || _activeChannel is null || _activeChannel.IsEncrypted)
        {
            return;
        }

        var files = await _hostWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = LocalizationService.Current.GetString("ChatAttachPickerTitle"),
        });

        var file = files.FirstOrDefault();
        var path = file?.TryGetLocalPath();
        if (file is null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        StageLocalFileAttachment(path, file.Name);
    }

    private void StageLocalFileAttachment(string path, string? displayName = null)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return;
            }

            if (_adminSettings is { FileSizeLimitBytes: > 0 } && info.Length > _adminSettings.FileSizeLimitBytes)
            {
                AppRuntimeServices.Current.ShowToast(
                    LocalizationService.Current.Format(
                        "ChatAttachmentTooLargeToast",
                        DisplayFormatters.FormatBytes(_adminSettings.FileSizeLimitBytes)),
                    ToastKind.Warning);
                return;
            }

            _stagedAttachment = new ChatStagedAttachment(
                FileName: string.IsNullOrWhiteSpace(displayName) ? info.Name : displayName,
                FileSize: info.Length,
                LocalFilePath: path);
            UpdateStagedAttachmentUi();
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private void StageMemoryAttachment(string fileName, byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return;
        }

        if (_adminSettings is { FileSizeLimitBytes: > 0 } && bytes.Length > _adminSettings.FileSizeLimitBytes)
        {
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.Format(
                    "ChatAttachmentTooLargeToast",
                    DisplayFormatters.FormatBytes(_adminSettings.FileSizeLimitBytes)),
                ToastKind.Warning);
            return;
        }

        _stagedAttachment = new ChatStagedAttachment(fileName, bytes.Length, MemoryBytes: bytes);
        UpdateStagedAttachmentUi();
    }

    private void ClearStagedAttachment()
    {
        _stagedAttachment = null;
        UpdateStagedAttachmentUi();
    }

    private void RemoveStagedAttachmentButton_Click(object? sender, RoutedEventArgs e) => ClearStagedAttachment();

    private void UpdateStagedAttachmentUi()
    {
        if (_stagedAttachment is null)
        {
            StagedAttachmentChip.IsVisible = false;
            return;
        }

        StagedAttachmentNameText.Text = _stagedAttachment.FileName;
        StagedAttachmentSizeText.Text = $"({_stagedAttachment.FormattedSize})";
        StagedAttachmentChip.IsVisible = true;
    }

    private void ConversationDropArea_DragOver(object? sender, DragEventArgs e)
    {
        var canAccept = _activeChannel is not null &&
                        !_activeChannel.IsEncrypted &&
                        (_adminSettings is null || _adminSettings.AllowPcUpload) &&
                        e.DataTransfer.Contains(DataFormat.File);

        e.DragEffects = canAccept ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlayBanner.IsVisible = canAccept;
        e.Handled = true;
    }

    private void ConversationDropArea_DragLeave(object? sender, DragEventArgs e)
    {
        DropOverlayBanner.IsVisible = false;
    }

    private void ConversationDropArea_Drop(object? sender, DragEventArgs e)
    {
        DropOverlayBanner.IsVisible = false;
        if (_activeChannel is null || _activeChannel.IsEncrypted)
        {
            return;
        }

        var files = e.DataTransfer.TryGetFiles();
        var firstLocal = files?
            .Select(static f => f.TryGetLocalPath())
            .FirstOrDefault(static p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));

        if (!string.IsNullOrWhiteSpace(firstLocal))
        {
            StageLocalFileAttachment(firstLocal);
            MessageInputBox.Focus();
        }

        e.Handled = true;
    }

    private void ChatWorkspaceView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            _ = OpenSearchDialogAsync();
            return;
        }

        if (e.Key == Key.Escape && _isMultiSelectMode)
        {
            e.Handled = true;
            ExitMultiSelectMode();
        }
    }

    private void MessageInputBox_TunnelKeyDown(object? sender, KeyEventArgs e)
    {
        // 隧道阶段拦截 Enter（无 Shift）或 Ctrl+Enter 发送；Shift+Enter 保留多行换行。
        if (e.Key == Key.Enter)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                _ = SendCurrentMessageAsync();
            }

            return;
        }

        // Ctrl+V：异步探测剪贴板图片或文件并暂存为附件胶囊（对标 macOS 1.0.20）；纯文本保持原粘贴流程。
        if (e.Key == Key.V && e.KeyModifiers.HasFlag(KeyModifiers.Control) && _hostWindow?.Clipboard is { } clipboard)
        {
            _ = TryStageAttachmentFromClipboardAsync(clipboard);
        }
    }

    private async Task<bool> TryStageAttachmentFromClipboardAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        if (_activeChannel is null || _activeChannel.IsEncrypted || (_adminSettings is not null && !_adminSettings.AllowPcUpload))
        {
            return false;
        }

        try
        {
            var fileItem = await clipboard.TryGetFileAsync();
            var localPath = fileItem?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                StageLocalFileAttachment(localPath, fileItem?.Name);
                return true;
            }

            using var bitmap = await clipboard.TryGetBitmapAsync();
            if (bitmap is not null)
            {
                using var ms = new MemoryStream();
                bitmap.Save(ms, PngBitmapEncoderOptions.Default);
                var fileName = $"pasted-image-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.png";
                StageMemoryAttachment(fileName, ms.ToArray());
                return true;
            }
        }
        catch
        {
            // 剪贴板不可用时退回标准文本粘贴。
        }

        return false;
    }

    private void SendButton_Click(object? sender, RoutedEventArgs e) => _ = SendCurrentMessageAsync();

    private async Task SendCurrentMessageAsync()
    {
        if (_workspace is null || _activeChannel is null || _activeChannel.IsEncrypted || _isSending)
        {
            return;
        }

        var text = (MessageInputBox.Text ?? string.Empty).Trim();
        var attachment = _stagedAttachment;
        if (string.IsNullOrEmpty(text) && attachment is null)
        {
            return;
        }

        var channel = _activeChannel;
        _isSending = true;
        UpdateComposerEnabledState();

        try
        {
            MutationResult result;
            if (attachment is not null)
            {
                await using Stream stream = !string.IsNullOrEmpty(attachment.LocalFilePath)
                    ? File.OpenRead(attachment.LocalFilePath)
                    : new MemoryStream(attachment.MemoryBytes ?? [], writable: false);
                (_, result) = await AppRuntimeServices.Current.ChatRepository.SendAttachmentAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                    channel.ChannelId, attachment.FileName, stream, caption: text);

                // 仅在请求明确未提交且失败时保留暂存附件；已提交（含 SubmittedButUnverified）立即清空防止重复上传。
                if (result.Status == MutationResultStatus.ConfirmedSuccess || result.RequiresReadOnlyVerification || result.Submitted)
                {
                    ClearStagedAttachment();
                }
            }
            else
            {
                (_, result) = await AppRuntimeServices.Current.ChatRepository.SendTextMessageAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                    channel.ChannelId, text);
            }

            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                MessageInputBox.Text = string.Empty;
                await LoadPostsAsync(channel, showLoading: false, forceScrollToBottom: true);
            }
            else if (result.RequiresReadOnlyVerification)
            {
                // 未知结果禁止自动或误点重发：清空输入区，弹出只读回查提示并主动刷新消息流。
                MessageInputBox.Text = string.Empty;
                AppRuntimeServices.Current.ShowToast(
                    LocalizationService.Current.GetString("ChatSendUnverifiedNotice"),
                    ToastKind.Warning);
                await LoadPostsAsync(channel, showLoading: false, forceScrollToBottom: true);
            }
            else
            {
                var errKey = result.Status switch
                {
                    MutationResultStatus.PermissionDenied => "ErrorPermissionDenied",
                    MutationResultStatus.Unsupported => "ErrorApiUnavailable",
                    _ => result.LocalizationKey ?? "ErrorUnknown",
                };
                AppRuntimeServices.Current.ShowToast(
                    LocalizationService.Current.GetString(errKey),
                    ToastKind.Error);
                if (result.RequiresRefresh)
                {
                    await LoadPostsAsync(channel, showLoading: false, forceScrollToBottom: false);
                }
            }
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            _isSending = false;
            UpdateComposerEnabledState();
            MessageInputBox.Focus();
        }
    }

    private void NotifyError(Exception ex)
    {
        var msg = LocalizationService.Current.GetErrorMessage(ex);
        if (_showToast is not null)
        {
            _showToast(msg);
        }
        else
        {
            AppRuntimeServices.Current.ShowToast(msg, ToastKind.Error);
        }
    }

    private static bool TryExtractPostItem(object? sender, out ChatPostItem item)
    {
        if (sender is Control { Tag: ChatPostItem found })
        {
            item = found;
            return true;
        }

        item = null!;
        return false;
    }

    private static string BuildPreviewSnippet(ChatPost post)
    {
        if (post.DeletedAt is > 0)
        {
            return LocalizationService.Current.GetString("ChatDeletedMessagePlaceholder");
        }

        if (!string.IsNullOrWhiteSpace(post.Message))
        {
            return post.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        if (post.Poll is not null)
        {
            return LocalizationService.Current.Format("ChatPollPreviewPrefix", post.Poll.Question);
        }

        if (post.Attachments.Count > 0)
        {
            var first = post.Attachments[0];
            return first.Kind switch
            {
                ChatAttachmentKind.Image => LocalizationService.Current.GetString("ChatPreviewImage"),
                ChatAttachmentKind.Audio => LocalizationService.Current.GetString("ChatPreviewAudio"),
                ChatAttachmentKind.Video => LocalizationService.Current.GetString("ChatPreviewVideo"),
                _ => LocalizationService.Current.Format("ChatPreviewFile", first.FileName),
            };
        }

        return string.Empty;
    }
}
