using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Application.Transfers;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;

namespace LanStash.App.Features.Chat;

/// <summary>
/// Synology Chat 辅助模态弹窗集合：
/// 新建会话（单聊 / 私人群聊）、消息搜索、成员列表、置顶消息、提醒管理、定时消息、发起投票、转发消息、线程回复抽屉与图片灯箱预览。
/// 所有弹窗均复用 DialogHelper（自动具备 Esc 关闭、模态遮罩与主题动态响应）。
/// </summary>
internal static class ChatDialogs
{
    private static readonly string[] QuickReactionEmojis = ["👍", "❤️", "😂", "🎉", "👀", "🔥", "✅"];

    public static IReadOnlyList<string> DefaultQuickEmojis => QuickReactionEmojis;

    /// <summary>新建单聊或私人群聊弹窗。</summary>
    public static async Task<ChatChannel?> ShowNewChatDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        IReadOnlyDictionary<int, ChatUser> users,
        string? currentUsername)
    {
        var l10n = LocalizationService.Current;
        var eligibleUsers = users.Values
            .Where(u => !u.IsDeleted && !u.IsDisabled &&
                        (string.IsNullOrEmpty(currentUsername) ||
                         !string.Equals(u.Username, currentUsername, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(static u => ChatChannelItem.FormatUserDisplayName(u), StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        ChatChannel? createdChannel = null;
        var isGroupMode = false;
        ChatUser? selectedDirectUser = null;
        var selectedGroupUserIds = new HashSet<int>();

        var root = new StackPanel { Spacing = 12 };

        // 模式切换胶囊（单聊 / 私人群聊）
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var directTabBtn = new Button
        {
            Classes = { "mac-pill-tab", "active" },
            Content = l10n.GetString("ChatNewDirectTab"),
        };
        AutomationProperties.SetAutomationId(directTabBtn, "ChatNewDirectTabButton");

        var groupTabBtn = new Button
        {
            Classes = { "mac-pill-tab" },
            Content = l10n.GetString("ChatNewGroupTab"),
        };
        AutomationProperties.SetAutomationId(groupTabBtn, "ChatNewGroupTabButton");

        tabRow.Children.Add(directTabBtn);
        tabRow.Children.Add(groupTabBtn);
        root.Children.Add(tabRow);

        // 群名输入区（仅私人群聊模式显示）
        var groupNamePanel = new StackPanel { Spacing = 6, IsVisible = false };
        groupNamePanel.Children.Add(new TextBlock
        {
            Text = l10n.GetString("ChatGroupNameLabel"),
            Classes = { "mac-section-header" },
        });
        var groupNameBox = new TextBox
        {
            Classes = { "mac-input" },
            PlaceholderText = l10n.GetString("ChatGroupNamePlaceholder"),
        };
        AutomationProperties.SetAutomationId(groupNameBox, "ChatNewGroupNameInput");
        groupNamePanel.Children.Add(groupNameBox);
        root.Children.Add(groupNamePanel);

        // 用户搜索框
        var searchBox = new TextBox
        {
            Classes = { "mac-search" },
            PlaceholderText = l10n.GetString("ChatUserSearchPlaceholder"),
        };
        AutomationProperties.SetAutomationId(searchBox, "ChatNewUserSearchBox");
        root.Children.Add(searchBox);

        // 选中人数提示与错误条
        var selectionSummary = new TextBlock { Classes = { "mac-muted" } };
        root.Children.Add(selectionSummary);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        // 用户列表容器（右侧预留滚动条留白）
        var usersHost = new StackPanel { Spacing = 4 };
        var listScroll = new ScrollViewer
        {
            Height = 250,
            Padding = new Thickness(0, 0, 12, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = usersHost,
        };
        root.Children.Add(listScroll);

        void RenderUsers()
        {
            usersHost.Children.Clear();
            var keyword = (searchBox.Text ?? string.Empty).Trim();
            var filtered = eligibleUsers.Where(u =>
                string.IsNullOrEmpty(keyword) ||
                u.Nickname.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                u.Username.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (filtered.Length == 0)
            {
                usersHost.Children.Add(new TextBlock
                {
                    Text = l10n.GetString(eligibleUsers.Length == 0 ? "ChatNoUsersAvailable" : "ChatNoMatchingUsers"),
                    Classes = { "mac-muted" },
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 24, 0, 0),
                });
            }
            else
            {
                foreach (var user in filtered)
                {
                    var displayName = ChatChannelItem.FormatUserDisplayName(user);
                    var sub = !string.Equals(displayName, user.Username, StringComparison.OrdinalIgnoreCase)
                        ? $"@{user.Username}"
                        : string.Empty;

                    if (isGroupMode)
                    {
                        var check = new CheckBox
                        {
                            IsChecked = selectedGroupUserIds.Contains(user.UserId),
                            Content = string.IsNullOrEmpty(sub) ? displayName : $"{displayName} ({sub})",
                            Margin = new Thickness(4, 2),
                        };
                        check.IsCheckedChanged += (_, _) =>
                        {
                            if (check.IsChecked == true)
                            {
                                selectedGroupUserIds.Add(user.UserId);
                            }
                            else
                            {
                                selectedGroupUserIds.Remove(user.UserId);
                            }

                            UpdateSummary();
                        };
                        usersHost.Children.Add(check);
                    }
                    else
                    {
                        var isSelected = selectedDirectUser?.UserId == user.UserId;
                        var rowBtn = new Button
                        {
                            Classes = { "sidebar-nav" },
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Left,
                            Padding = new Thickness(10, 7),
                        };
                        if (isSelected)
                        {
                            rowBtn.Classes.Add("active");
                        }

                        var rowGrid = new Grid
                        {
                            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                            ColumnSpacing = 8,
                        };
                        var nameStack = new StackPanel { Spacing = 1 };
                        nameStack.Children.Add(new TextBlock { Text = displayName, FontWeight = FontWeight.SemiBold, FontSize = 13 });
                        if (!string.IsNullOrEmpty(sub))
                        {
                            nameStack.Children.Add(new TextBlock { Text = sub, Classes = { "mac-muted" } });
                        }

                        Grid.SetColumn(nameStack, 0);
                        rowGrid.Children.Add(nameStack);
                        if (isSelected)
                        {
                            var checkIcon = new PathIcon
                            {
                                Width = 14,
                                Height = 14,
                                Data = MacIcons.Parse(MacIcons.Check),
                                VerticalAlignment = VerticalAlignment.Center,
                            };
                            Grid.SetColumn(checkIcon, 1);
                            rowGrid.Children.Add(checkIcon);
                        }

                        rowBtn.Content = rowGrid;
                        rowBtn.Click += (_, _) =>
                        {
                            selectedDirectUser = user;
                            errorBanner.IsVisible = false;
                            RenderUsers();
                            UpdateSummary();
                        };
                        usersHost.Children.Add(rowBtn);
                    }
                }
            }

            UpdateSummary();
        }

        void UpdateSummary()
        {
            if (isGroupMode)
            {
                selectionSummary.Text = l10n.Format("ChatGroupSelectedCount", selectedGroupUserIds.Count);
            }
            else
            {
                selectionSummary.Text = selectedDirectUser is not null
                    ? l10n.Format("ChatDirectSelectedUser", ChatChannelItem.FormatUserDisplayName(selectedDirectUser))
                    : l10n.GetString("ChatDirectPickUserHint");
            }
        }

        directTabBtn.Click += (_, _) =>
        {
            isGroupMode = false;
            directTabBtn.Classes.Set("active", true);
            groupTabBtn.Classes.Set("active", false);
            groupNamePanel.IsVisible = false;
            errorBanner.IsVisible = false;
            RenderUsers();
        };

        groupTabBtn.Click += (_, _) =>
        {
            isGroupMode = true;
            directTabBtn.Classes.Set("active", false);
            groupTabBtn.Classes.Set("active", true);
            groupNamePanel.IsVisible = true;
            errorBanner.IsVisible = false;
            RenderUsers();
        };

        searchBox.TextChanged += (_, _) => RenderUsers();
        RenderUsers();

        var confirmed = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatNewConversationTitle"),
            root,
            width: 500,
            height: 520,
            primaryLabel: l10n.GetString("ChatStartConversationButton"),
            onPrimary: async () =>
            {
                errorBanner.IsVisible = false;
                try
                {
                    if (!isGroupMode)
                    {
                        if (selectedDirectUser is null)
                        {
                            errorText.Text = l10n.GetString("ChatDirectUserRequired");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        var (channel, result) = await AppRuntimeServices.Current.ChatRepository.CreateDirectChannelAsync(
                            workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, selectedDirectUser.UserId);
                        if (result.Status == MutationResultStatus.ConfirmedFailure)
                        {
                            errorText.Text = l10n.GetString("ErrorUnknown");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        createdChannel = channel;
                        return true;
                    }
                    else
                    {
                        var groupName = (groupNameBox.Text ?? string.Empty).Trim();
                        if (string.IsNullOrWhiteSpace(groupName))
                        {
                            errorText.Text = l10n.GetString("ChatGroupNameRequired");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        var (channel, result) = await AppRuntimeServices.Current.ChatRepository.CreatePrivateGroupAsync(
                            workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                            groupName, selectedGroupUserIds.ToArray());
                        if (result.Status == MutationResultStatus.ConfirmedFailure)
                        {
                            errorText.Text = l10n.GetString("ErrorUnknown");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        createdChannel = channel;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorBanner.IsVisible = true;
                    return false;
                }
            });

        return confirmed ? createdChannel : null;
    }

    /// <summary>消息搜索弹窗（支持当前会话或全部会话搜索，点击结果跳转至对应会话）。</summary>
    public static async Task<string?> ShowSearchDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        IReadOnlyDictionary<int, ChatUser> users,
        IReadOnlyList<ChatChannelItem> channels,
        ChatChannelItem? activeChannel)
    {
        var l10n = LocalizationService.Current;
        string? jumpToChannelId = null;
        var currentOnly = activeChannel is not null;

        var root = new StackPanel { Spacing = 12 };

        var searchRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
        };
        var queryBox = new TextBox
        {
            Classes = { "mac-search" },
            PlaceholderText = l10n.GetString("ChatSearchMessagesPlaceholder"),
        };
        AutomationProperties.SetAutomationId(queryBox, "ChatSearchKeywordInput");
        var searchBtn = new Button
        {
            Classes = { "mac-primary" },
            Content = l10n.GetString("ChatSearchAction"),
        };
        AutomationProperties.SetAutomationId(searchBtn, "ChatSearchExecuteButton");
        Grid.SetColumn(queryBox, 0);
        Grid.SetColumn(searchBtn, 1);
        searchRow.Children.Add(queryBox);
        searchRow.Children.Add(searchBtn);
        root.Children.Add(searchRow);

        var scopeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var scopeCurrentBtn = new Button
        {
            Classes = { "mac-pill" },
            Content = l10n.GetString("ChatSearchScopeCurrent"),
            IsEnabled = activeChannel is not null,
        };
        var scopeAllBtn = new Button
        {
            Classes = { "mac-pill" },
            Content = l10n.GetString("ChatSearchScopeAll"),
        };
        scopeCurrentBtn.Classes.Set("active", currentOnly);
        scopeAllBtn.Classes.Set("active", !currentOnly);
        scopeRow.Children.Add(scopeCurrentBtn);
        scopeRow.Children.Add(scopeAllBtn);
        root.Children.Add(scopeRow);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4, IsVisible = false };
        root.Children.Add(loadingBar);

        var statusText = new TextBlock
        {
            Text = l10n.GetString("ChatSearchInitialHint"),
            Classes = { "mac-muted" },
            TextWrapping = TextWrapping.Wrap,
        };
        root.Children.Add(statusText);

        var resultsPanel = new StackPanel { Spacing = 8 };
        root.Children.Add(resultsPanel);

        var channelNameMap = channels.ToDictionary(static c => c.ChannelId, static c => c.DisplayName, StringComparer.Ordinal);

        async Task RunSearchAsync()
        {
            var keyword = (queryBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(keyword))
            {
                resultsPanel.Children.Clear();
                statusText.Text = l10n.GetString("ChatSearchInitialHint");
                statusText.IsVisible = true;
                return;
            }

            loadingBar.IsVisible = true;
            searchBtn.IsEnabled = false;
            statusText.IsVisible = false;
            resultsPanel.Children.Clear();

            try
            {
                IReadOnlyList<int>? scopeIds = null;
                if (currentOnly && activeChannel is not null && int.TryParse(activeChannel.ChannelId, out var cid))
                {
                    scopeIds = [cid];
                }

                var hits = await AppRuntimeServices.Current.ChatRepository.SearchPostsAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                    keyword, scopeIds, offset: 0, limit: 50);

                if (hits.Count == 0)
                {
                    statusText.Text = l10n.GetString("ChatSearchNoResults");
                    statusText.IsVisible = true;
                    return;
                }

                statusText.Text = l10n.Format("ChatSearchResultCount", hits.Count);
                statusText.IsVisible = true;

                foreach (var hit in hits)
                {
                    var sender = users.TryGetValue(hit.CreatorId, out var u)
                        ? ChatChannelItem.FormatUserDisplayName(u)
                        : $"#{hit.CreatorId}";
                    var chName = channelNameMap.TryGetValue(hit.ChannelId, out var resolvedCh)
                        ? resolvedCh
                        : $"#{hit.ChannelId}";

                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 9) };
                    var cardStack = new StackPanel { Spacing = 4 };
                    var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                    header.Children.Add(new TextBlock
                    {
                        Text = $"{sender} · {chName}",
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12.5,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                    var timeLabel = new TextBlock
                    {
                        Text = ChatTimeFormatter.FormatFullDateTime(hit.CreatedAt),
                        Classes = { "mac-muted" },
                    };
                    Grid.SetColumn(timeLabel, 1);
                    header.Children.Add(timeLabel);
                    cardStack.Children.Add(header);

                    cardStack.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(hit.Message)
                            ? l10n.GetString("ChatAttachmentPreviewFallback")
                            : hit.Message,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                        MaxLines = 3,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });

                    var footerRow = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 6,
                    };
                    var jumpBtn = new Button
                    {
                        Classes = { "mac-ghost" },
                        Content = l10n.GetString("ChatSearchOpenConversation"),
                    };
                    var targetId = hit.ChannelId;
                    jumpBtn.Click += (_, _) =>
                    {
                        jumpToChannelId = targetId;
                        if (TopLevel.GetTopLevel(jumpBtn) is Window w)
                        {
                            w.Close();
                        }
                    };
                    footerRow.Children.Add(jumpBtn);
                    cardStack.Children.Add(footerRow);

                    card.Child = cardStack;
                    resultsPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
                searchBtn.IsEnabled = true;
            }
        }

        scopeCurrentBtn.Click += (_, _) =>
        {
            currentOnly = true;
            scopeCurrentBtn.Classes.Set("active", true);
            scopeAllBtn.Classes.Set("active", false);
            if (!string.IsNullOrWhiteSpace(queryBox.Text))
            {
                _ = RunSearchAsync();
            }
        };

        scopeAllBtn.Click += (_, _) =>
        {
            currentOnly = false;
            scopeCurrentBtn.Classes.Set("active", false);
            scopeAllBtn.Classes.Set("active", true);
            if (!string.IsNullOrWhiteSpace(queryBox.Text))
            {
                _ = RunSearchAsync();
            }
        };

        searchBtn.Click += (_, _) => _ = RunSearchAsync();
        queryBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _ = RunSearchAsync();
            }
        };

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatSearchMessagesTitle"),
            root,
            width: 580,
            height: 540,
            closeLabel: l10n.GetString("ActionClose"));

        return jumpToChannelId;
    }

    /// <summary>会话成员列表弹窗。</summary>
    public static async Task ShowMembersDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel,
        IReadOnlyDictionary<int, ChatUser> users)
    {
        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var searchBox = new TextBox
        {
            Classes = { "mac-search" },
            PlaceholderText = l10n.GetString("ChatUserSearchPlaceholder"),
        };
        root.Children.Add(searchBox);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        root.Children.Add(loadingBar);

        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        root.Children.Add(statusText);

        var membersPanel = new StackPanel { Spacing = 6 };
        root.Children.Add(membersPanel);

        var loadedUsers = new List<ChatUser>();

        void Render()
        {
            membersPanel.Children.Clear();
            var kw = (searchBox.Text ?? string.Empty).Trim();
            var filtered = loadedUsers.Where(u =>
                string.IsNullOrEmpty(kw) ||
                u.Nickname.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                u.Username.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (filtered.Length == 0)
            {
                statusText.Text = l10n.GetString(loadedUsers.Count == 0 ? "ChatMembersEmpty" : "ChatNoMatchingUsers");
                statusText.IsVisible = true;
                return;
            }

            statusText.Text = l10n.Format("ChatChannelMemberCount", filtered.Length);
            statusText.IsVisible = true;

            foreach (var u in filtered)
            {
                var display = ChatChannelItem.FormatUserDisplayName(u);
                var row = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(10, 8) };
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
                var avatar = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    Classes = { "mac-card" },
                    Padding = new Thickness(0),
                    Child = new TextBlock
                    {
                        Text = ChatChannelItem.GetInitials(display),
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
                info.Children.Add(new TextBlock { Text = display, FontWeight = FontWeight.SemiBold, FontSize = 13 });
                if (!string.IsNullOrWhiteSpace(u.Username))
                {
                    info.Children.Add(new TextBlock { Text = $"@{u.Username}", Classes = { "mac-muted" } });
                }

                Grid.SetColumn(avatar, 0);
                Grid.SetColumn(info, 1);
                grid.Children.Add(avatar);
                grid.Children.Add(info);
                row.Child = grid;
                membersPanel.Children.Add(row);
            }
        }

        searchBox.TextChanged += (_, _) => Render();

        async Task LoadAsync()
        {
            loadingBar.IsVisible = true;
            statusText.IsVisible = false;
            loadedUsers.Clear();
            try
            {
                IReadOnlyList<int> memberIds;
                try
                {
                    memberIds = await AppRuntimeServices.Current.ChatRepository.ListChannelMembersAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, channel.ChannelId);
                }
                catch
                {
                    memberIds = channel.Channel.MemberIds ?? [];
                }

                foreach (var id in memberIds)
                {
                    if (users.TryGetValue(id, out var user))
                    {
                        loadedUsers.Add(user);
                    }
                    else
                    {
                        loadedUsers.Add(new ChatUser(id, id, $"user-{id}", $"#{id}", false, false));
                    }
                }

                Render();
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        _ = LoadAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("ChatMembersDialogTitle", channel.DisplayName),
            root,
            width: 460,
            height: 480,
            closeLabel: l10n.GetString("ActionClose"));
    }

    /// <summary>置顶消息列表弹窗（支持一键取消置顶）。</summary>
    public static async Task<bool> ShowPinnedMessagesDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel,
        IReadOnlyDictionary<int, ChatUser> users)
    {
        var l10n = LocalizationService.Current;
        var changed = false;
        var root = new StackPanel { Spacing = 10 };
        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        var listPanel = new StackPanel { Spacing = 8 };

        root.Children.Add(loadingBar);
        root.Children.Add(statusText);
        root.Children.Add(listPanel);

        async Task LoadAsync()
        {
            loadingBar.IsVisible = true;
            statusText.IsVisible = false;
            listPanel.Children.Clear();
            try
            {
                var posts = await AppRuntimeServices.Current.ChatRepository.ListPinnedPostsAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, channel.ChannelId);
                if (posts.Count == 0)
                {
                    statusText.Text = l10n.GetString("ChatPinnedEmpty");
                    statusText.IsVisible = true;
                    return;
                }

                foreach (var p in posts)
                {
                    var sender = users.TryGetValue(p.CreatorId, out var u)
                        ? ChatChannelItem.FormatUserDisplayName(u)
                        : $"#{p.CreatorId}";
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
                    var stack = new StackPanel { Spacing = 6 };

                    var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                    header.Children.Add(new TextBlock
                    {
                        Text = $"{sender} · {ChatTimeFormatter.FormatFullDateTime(p.CreatedAt)}",
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12,
                    });

                    var unpinBtn = new Button
                    {
                        Classes = { "mac-ghost" },
                        Content = l10n.GetString("ChatActionUnpinMessage"),
                    };
                    var postId = p.PostId;
                    unpinBtn.Click += async (_, _) =>
                    {
                        unpinBtn.IsEnabled = false;
                        try
                        {
                            await AppRuntimeServices.Current.ChatRepository.SetPinnedAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                                channel.ChannelId, postId, pinned: false);
                            changed = true;
                            AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastUnpinned"), ToastKind.Success);
                            await LoadAsync();
                        }
                        catch (Exception ex)
                        {
                            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
                            unpinBtn.IsEnabled = true;
                        }
                    };
                    Grid.SetColumn(unpinBtn, 1);
                    header.Children.Add(unpinBtn);
                    stack.Children.Add(header);

                    stack.Children.Add(new SelectableTextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(p.Message)
                            ? l10n.GetString("ChatAttachmentPreviewFallback")
                            : p.Message,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                    });

                    card.Child = stack;
                    listPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        _ = LoadAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatPinnedMessagesTitle"),
            root,
            width: 520,
            height: 480,
            closeLabel: l10n.GetString("ActionClose"));

        return changed;
    }

    /// <summary>消息提醒列表弹窗（支持查看和删除提醒）。</summary>
    public static async Task ShowRemindersDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel)
    {
        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };
        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        var listPanel = new StackPanel { Spacing = 8 };

        root.Children.Add(loadingBar);
        root.Children.Add(statusText);
        root.Children.Add(listPanel);

        async Task LoadAsync()
        {
            loadingBar.IsVisible = true;
            statusText.IsVisible = false;
            listPanel.Children.Clear();
            try
            {
                var reminders = await AppRuntimeServices.Current.ChatRepository.ListRemindersAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, channel.ChannelId);
                if (reminders.Count == 0)
                {
                    statusText.Text = l10n.GetString("ChatRemindersEmpty");
                    statusText.IsVisible = true;
                    return;
                }

                foreach (var rem in reminders)
                {
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                    var info = new StackPanel { Spacing = 4 };
                    info.Children.Add(new TextBlock
                    {
                        Text = ChatTimeFormatter.FormatFullDateTime(rem.RemindAt),
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12,
                    });
                    info.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(rem.PreviewText)
                            ? l10n.GetString("ChatAttachmentPreviewFallback")
                            : rem.PreviewText,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                    });

                    var delBtn = new Button
                    {
                        Classes = { "mac-danger" },
                        Content = l10n.GetString("ActionDelete"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    var targetPostId = rem.PostId;
                    var reminderTimeText = ChatTimeFormatter.FormatFullDateTime(rem.RemindAt);
                    var reminderBody = string.IsNullOrWhiteSpace(rem.PreviewText)
                        ? l10n.GetString("ChatAttachmentPreviewFallback")
                        : rem.PreviewText;
                    delBtn.Click += async (_, _) =>
                    {
                        var dialogOwner = TopLevel.GetTopLevel(delBtn) as Window ?? owner;
                        var confirmed = await DialogHelper.ShowConfirmAsync(
                            dialogOwner,
                            $"{l10n.GetString("ActionDelete")} · {l10n.GetString("ChatRemindersTitle")}",
                            $"{reminderTimeText}{Environment.NewLine}{reminderBody}",
                            l10n.GetString("ActionDelete"),
                            l10n.GetString("ActionCancel"),
                            isDestructive: true);
                        if (!confirmed)
                        {
                            return;
                        }

                        delBtn.IsEnabled = false;
                        try
                        {
                            var result = await AppRuntimeServices.Current.ChatRepository.DeleteReminderAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, targetPostId);
                            if (result.Status == MutationResultStatus.ConfirmedSuccess)
                            {
                                AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastReminderDeleted"), ToastKind.Success);
                            }
                            else
                            {
                                AppRuntimeServices.Current.ShowToast(
                                    l10n.GetString(result.LocalizationKey ?? "ErrorUnknown"),
                                    ToastKind.Warning);
                            }

                            await LoadAsync();
                        }
                        catch (Exception ex)
                        {
                            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
                            delBtn.IsEnabled = true;
                        }
                    };

                    Grid.SetColumn(info, 0);
                    Grid.SetColumn(delBtn, 1);
                    grid.Children.Add(info);
                    grid.Children.Add(delBtn);
                    card.Child = grid;
                    listPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        _ = LoadAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatRemindersTitle"),
            root,
            width: 500,
            height: 460,
            closeLabel: l10n.GetString("ActionClose"));
    }

    /// <summary>设置消息提醒时间选择弹窗。</summary>
    public static async Task<long?> ShowSetReminderDialogAsync(Window owner, string messagePreview)
    {
        var l10n = LocalizationService.Current;
        var defaultTarget = DateTimeOffset.Now.AddHours(1);
        long? chosenMs = null;

        var root = new StackPanel { Spacing = 12 };
        if (!string.IsNullOrWhiteSpace(messagePreview))
        {
            var previewCard = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(10, 8) };
            previewCard.Child = new TextBlock
            {
                Text = messagePreview,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12.5,
            };
            root.Children.Add(previewCard);
        }

        var datePicker = new DatePicker { SelectedDate = defaultTarget };
        var timePicker = new TimePicker { SelectedTime = defaultTarget.TimeOfDay };

        // 快捷预设按钮
        var presetsRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddPreset(string labelKey, Func<DateTimeOffset> compute)
        {
            var btn = new Button
            {
                Classes = { "mac-pill" },
                Content = l10n.GetString(labelKey),
                Margin = new Thickness(0, 0, 6, 4),
            };
            btn.Click += (_, _) =>
            {
                var target = compute();
                datePicker.SelectedDate = target;
                timePicker.SelectedTime = target.TimeOfDay;
            };
            presetsRow.Children.Add(btn);
        }

        AddPreset("ChatTimePreset15Min", () => DateTimeOffset.Now.AddMinutes(15));
        AddPreset("ChatTimePreset1Hour", () => DateTimeOffset.Now.AddHours(1));
        AddPreset("ChatTimePresetTomorrowMorning", () =>
        {
            var tomorrow = DateTimeOffset.Now.Date.AddDays(1).AddHours(9);
            return new DateTimeOffset(tomorrow, DateTimeOffset.Now.Offset);
        });
        root.Children.Add(presetsRow);

        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPickDateLabel"), Classes = { "mac-section-header" } });
        root.Children.Add(datePicker);
        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPickTimeLabel"), Classes = { "mac-section-header" } });
        root.Children.Add(timePicker);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatSetReminderTitle"),
            root,
            width: 440,
            height: 410,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: () =>
            {
                var dt = CombineDateAndTime(datePicker.SelectedDate, timePicker.SelectedTime);
                if (dt <= DateTimeOffset.Now.AddSeconds(10))
                {
                    errorText.Text = l10n.GetString("ChatFutureTimeRequired");
                    errorBanner.IsVisible = true;
                    return Task.FromResult(false);
                }

                chosenMs = dt.ToUnixTimeMilliseconds();
                return Task.FromResult(true);
            });

        return ok ? chosenMs : null;
    }

    /// <summary>定时发送消息管理弹窗（列出并支持取消或新建定时消息）。</summary>
    public static async Task ShowScheduledMessagesDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel)
    {
        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var topBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var createBtn = new Button
        {
            Classes = { "mac-primary" },
            Content = l10n.GetString("ChatScheduleNewButton"),
            IsEnabled = !channel.IsEncrypted,
        };
        topBar.Children.Add(createBtn);
        root.Children.Add(topBar);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        var listPanel = new StackPanel { Spacing = 8 };

        root.Children.Add(loadingBar);
        root.Children.Add(statusText);
        root.Children.Add(listPanel);

        async Task LoadAsync()
        {
            loadingBar.IsVisible = true;
            statusText.IsVisible = false;
            listPanel.Children.Clear();
            try
            {
                var items = await AppRuntimeServices.Current.ChatRepository.ListScheduledMessagesAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, channel.ChannelId);
                if (items.Count == 0)
                {
                    statusText.Text = l10n.GetString("ChatScheduledEmpty");
                    statusText.IsVisible = true;
                    return;
                }

                foreach (var item in items)
                {
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                    var info = new StackPanel { Spacing = 4 };
                    info.Children.Add(new TextBlock
                    {
                        Text = ChatTimeFormatter.FormatFullDateTime(item.SendAt),
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12,
                    });
                    info.Children.Add(new TextBlock
                    {
                        Text = item.Message,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                    });

                    var delBtn = new Button
                    {
                        Classes = { "mac-danger" },
                        Content = l10n.GetString("ActionDelete"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    var jobId = item.CronJobId;
                    var sendTimeText = ChatTimeFormatter.FormatFullDateTime(item.SendAt);
                    var scheduledBody = item.Message;
                    delBtn.Click += async (_, _) =>
                    {
                        var dialogOwner = TopLevel.GetTopLevel(delBtn) as Window ?? owner;
                        var confirmed = await DialogHelper.ShowConfirmAsync(
                            dialogOwner,
                            $"{l10n.GetString("ActionDelete")} · {l10n.GetString("ChatScheduledMessagesTitle")}",
                            $"{sendTimeText}{Environment.NewLine}{scheduledBody}",
                            l10n.GetString("ActionDelete"),
                            l10n.GetString("ActionCancel"),
                            isDestructive: true);
                        if (!confirmed)
                        {
                            return;
                        }

                        delBtn.IsEnabled = false;
                        try
                        {
                            var result = await AppRuntimeServices.Current.ChatRepository.DeleteScheduledMessageAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, jobId);
                            if (result.Status == MutationResultStatus.ConfirmedSuccess)
                            {
                                AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastScheduledDeleted"), ToastKind.Success);
                            }
                            else
                            {
                                AppRuntimeServices.Current.ShowToast(
                                    l10n.GetString(result.LocalizationKey ?? "ErrorUnknown"),
                                    ToastKind.Warning);
                            }

                            await LoadAsync();
                        }
                        catch (Exception ex)
                        {
                            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
                            delBtn.IsEnabled = true;
                        }
                    };

                    Grid.SetColumn(info, 0);
                    Grid.SetColumn(delBtn, 1);
                    grid.Children.Add(info);
                    grid.Children.Add(delBtn);
                    card.Child = grid;
                    listPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        createBtn.Click += async (_, _) =>
        {
            var created = await ShowCreateScheduledMessageDialogAsync(owner, workspace, channel, initialText: null);
            if (created)
            {
                await LoadAsync();
            }
        };

        _ = LoadAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatScheduledMessagesTitle"),
            root,
            width: 520,
            height: 480,
            closeLabel: l10n.GetString("ActionClose"));
    }

    /// <summary>创建定时消息弹窗。</summary>
    public static async Task<bool> ShowCreateScheduledMessageDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel,
        string? initialText)
    {
        var l10n = LocalizationService.Current;
        var defaultTarget = DateTimeOffset.Now.AddHours(1);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatScheduleMessageBodyLabel"), Classes = { "mac-section-header" } });
        var msgBox = new TextBox
        {
            Classes = { "mac-input" },
            Text = initialText ?? string.Empty,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 96,
            PlaceholderText = l10n.GetString("ChatMessageInputBox.PlaceholderText"),
        };
        root.Children.Add(msgBox);

        var datePicker = new DatePicker { SelectedDate = defaultTarget };
        var timePicker = new TimePicker { SelectedTime = defaultTarget.TimeOfDay };

        var presetsRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddPreset(string labelKey, Func<DateTimeOffset> compute)
        {
            var btn = new Button
            {
                Classes = { "mac-pill" },
                Content = l10n.GetString(labelKey),
                Margin = new Thickness(0, 0, 6, 4),
            };
            btn.Click += (_, _) =>
            {
                var target = compute();
                datePicker.SelectedDate = target;
                timePicker.SelectedTime = target.TimeOfDay;
            };
            presetsRow.Children.Add(btn);
        }

        AddPreset("ChatTimePreset15Min", () => DateTimeOffset.Now.AddMinutes(15));
        AddPreset("ChatTimePreset1Hour", () => DateTimeOffset.Now.AddHours(1));
        AddPreset("ChatTimePresetTomorrowMorning", () =>
        {
            var tomorrow = DateTimeOffset.Now.Date.AddDays(1).AddHours(9);
            return new DateTimeOffset(tomorrow, DateTimeOffset.Now.Offset);
        });
        root.Children.Add(presetsRow);

        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPickDateLabel"), Classes = { "mac-section-header" } });
        root.Children.Add(datePicker);
        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPickTimeLabel"), Classes = { "mac-section-header" } });
        root.Children.Add(timePicker);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        return await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatScheduleCreateTitle"),
            root,
            width: 480,
            height: 490,
            primaryLabel: l10n.GetString("ChatScheduleConfirmButton"),
            onPrimary: async () =>
            {
                errorBanner.IsVisible = false;
                var message = (msgBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(message))
                {
                    errorText.Text = l10n.GetString("ChatScheduleMessageRequired");
                    errorBanner.IsVisible = true;
                    return false;
                }

                var sendAt = CombineDateAndTime(datePicker.SelectedDate, timePicker.SelectedTime);
                if (sendAt <= DateTimeOffset.Now.AddSeconds(15))
                {
                    errorText.Text = l10n.GetString("ChatFutureTimeRequired");
                    errorBanner.IsVisible = true;
                    return false;
                }

                try
                {
                    var (_, result) = await AppRuntimeServices.Current.ChatRepository.CreateScheduledMessageAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                        channel.ChannelId, message, sendAt.ToUnixTimeMilliseconds());
                    if (result.Status == MutationResultStatus.ConfirmedFailure)
                    {
                        errorText.Text = l10n.GetString("ErrorUnknown");
                        errorBanner.IsVisible = true;
                        return false;
                    }

                    AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastScheduledCreated"), ToastKind.Success);
                    return true;
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorBanner.IsVisible = true;
                    return false;
                }
            });
    }

    /// <summary>发起投票弹窗（支持多选、匿名与动态增删选项）。</summary>
    public static async Task<bool> ShowCreatePollDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel)
    {
        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPollQuestionLabel"), Classes = { "mac-section-header" } });
        var questionBox = new TextBox
        {
            Classes = { "mac-input" },
            PlaceholderText = l10n.GetString("ChatPollQuestionPlaceholder"),
        };
        AutomationProperties.SetAutomationId(questionBox, "ChatPollQuestionInput");
        root.Children.Add(questionBox);

        root.Children.Add(new TextBlock { Text = l10n.GetString("ChatPollOptionsLabel"), Classes = { "mac-section-header" } });
        var optionBoxes = new List<TextBox>();
        var optionsHost = new StackPanel { Spacing = 6 };
        root.Children.Add(optionsHost);

        void RebuildOptionRows()
        {
            optionsHost.Children.Clear();
            for (var i = 0; i < optionBoxes.Count; i++)
            {
                var idx = i;
                var box = optionBoxes[i];
                box.PlaceholderText = l10n.Format("ChatPollOptionPlaceholder", idx + 1);

                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
                Grid.SetColumn(box, 0);
                row.Children.Add(box);

                if (optionBoxes.Count > 2)
                {
                    var removeBtn = new Button
                    {
                        Classes = { "mac-icon-btn" },
                        Content = new PathIcon { Width = 12, Height = 12, Data = MacIcons.Parse(MacIcons.Close) },
                    };
                    ToolTip.SetTip(removeBtn, l10n.GetString("ChatPollRemoveOptionTooltip"));
                    AutomationProperties.SetName(removeBtn, l10n.GetString("ChatPollRemoveOptionTooltip"));
                    removeBtn.Click += (_, _) =>
                    {
                        optionBoxes.RemoveAt(idx);
                        RebuildOptionRows();
                    };
                    Grid.SetColumn(removeBtn, 1);
                    row.Children.Add(removeBtn);
                }

                optionsHost.Children.Add(row);
            }
        }

        optionBoxes.Add(new TextBox { Classes = { "mac-input" } });
        optionBoxes.Add(new TextBox { Classes = { "mac-input" } });
        RebuildOptionRows();

        var addOptionBtn = new Button
        {
            Classes = { "mac-secondary" },
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = l10n.GetString("ChatPollAddOptionButton"),
        };
        addOptionBtn.Click += (_, _) =>
        {
            if (optionBoxes.Count >= 10)
            {
                return;
            }

            optionBoxes.Add(new TextBox { Classes = { "mac-input" } });
            RebuildOptionRows();
        };
        root.Children.Add(addOptionBtn);

        var (pollOptsCard, pollOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("ChatPollOptionsSectionTitle"));
        var multiToggle = SettingsFormBuilder.AddToggleRow(pollOptsHost, l10n.GetString("ChatPollAllowMultipleCheck"), isChecked: false);
        var anonToggle = SettingsFormBuilder.AddToggleRow(pollOptsHost, l10n.GetString("ChatPollAnonymousCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(pollOptsHost);
        root.Children.Add(pollOptsCard);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        return await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatCreatePollTitle"),
            root,
            width: 500,
            height: 500,
            primaryLabel: l10n.GetString("ChatCreatePollSubmitButton"),
            onPrimary: async () =>
            {
                errorBanner.IsVisible = false;
                var question = (questionBox.Text ?? string.Empty).Trim();
                var options = optionBoxes
                    .Select(static b => (b.Text ?? string.Empty).Trim())
                    .Where(static s => s.Length > 0)
                    .ToArray();

                if (string.IsNullOrEmpty(question))
                {
                    errorText.Text = l10n.GetString("ChatPollQuestionRequired");
                    errorBanner.IsVisible = true;
                    return false;
                }

                if (options.Length < 2)
                {
                    errorText.Text = l10n.GetString("ChatPollOptionsRequired");
                    errorBanner.IsVisible = true;
                    return false;
                }

                try
                {
                    var (_, result) = await AppRuntimeServices.Current.ChatRepository.CreatePollAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                        channel.ChannelId, question, options,
                        multiSelect: multiToggle.IsChecked == true,
                        anonymous: anonToggle.IsChecked == true);
                    if (result.Status == MutationResultStatus.ConfirmedFailure)
                    {
                        errorText.Text = l10n.GetString("ErrorUnknown");
                        errorBanner.IsVisible = true;
                        return false;
                    }

                    AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatToastPollCreated"), ToastKind.Success);
                    return true;
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorBanner.IsVisible = true;
                    return false;
                }
            });
    }

    /// <summary>转发单条或多条消息至一个或多个未加密会话的弹窗。</summary>
    public static async Task<IReadOnlyList<string>?> ShowForwardDialogAsync(
        Window owner,
        IReadOnlyList<ChatChannelItem> allChannels,
        int messageCount)
    {
        var l10n = LocalizationService.Current;
        var available = allChannels.Where(static c => !c.IsEncrypted).ToArray();
        var selectedIds = new HashSet<string>(StringComparer.Ordinal);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock
        {
            Text = l10n.Format("ChatForwardSummary", messageCount),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
        });

        var searchBox = new TextBox
        {
            Classes = { "mac-search" },
            PlaceholderText = l10n.GetString("ChatFilterConversationsPlaceholder"),
        };
        root.Children.Add(searchBox);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        var listHost = new StackPanel { Spacing = 4 };
        var scroll = new ScrollViewer
        {
            Height = 250,
            Padding = new Thickness(0, 0, 12, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listHost,
        };
        root.Children.Add(scroll);

        void Render()
        {
            listHost.Children.Clear();
            var kw = (searchBox.Text ?? string.Empty).Trim();
            var filtered = available.Where(c =>
                string.IsNullOrEmpty(kw) ||
                c.DisplayName.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (filtered.Length == 0)
            {
                listHost.Children.Add(new TextBlock
                {
                    Text = l10n.GetString("ChatForwardNoTargets"),
                    Classes = { "mac-muted" },
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 24, 0, 0),
                });
                return;
            }

            foreach (var ch in filtered)
            {
                var check = new CheckBox
                {
                    IsChecked = selectedIds.Contains(ch.ChannelId),
                    Content = ch.DisplayName,
                    Margin = new Thickness(4, 2),
                };
                var id = ch.ChannelId;
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked == true)
                    {
                        selectedIds.Add(id);
                    }
                    else
                    {
                        selectedIds.Remove(id);
                    }

                    errorBanner.IsVisible = false;
                };
                listHost.Children.Add(check);
            }
        }

        searchBox.TextChanged += (_, _) => Render();
        Render();

        var confirmed = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatForwardDialogTitle"),
            root,
            width: 460,
            height: 460,
            primaryLabel: l10n.GetString("ChatForwardConfirmButton"),
            onPrimary: () =>
            {
                if (selectedIds.Count == 0)
                {
                    errorText.Text = l10n.GetString("ChatForwardSelectTargetRequired");
                    errorBanner.IsVisible = true;
                    return Task.FromResult(false);
                }

                return Task.FromResult(true);
            });

        return confirmed ? selectedIds.ToArray() : null;
    }

    /// <summary>线程回复抽屉弹窗（加载该消息下的全部回复并支持发送新回复）。</summary>
    public static async Task<bool> ShowThreadDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatChannelItem channel,
        ChatPostItem rootPost,
        IReadOnlyDictionary<int, ChatUser> users)
    {
        var l10n = LocalizationService.Current;
        var replied = false;

        var layout = new StackPanel { Spacing = 12 };

        // 根消息摘要卡片
        var rootCard = new Border { Classes = { "mac-card" }, Padding = new Thickness(12, 10) };
        var rootStack = new StackPanel { Spacing = 4 };
        rootStack.Children.Add(new TextBlock
        {
            Text = $"{rootPost.SenderName} · {ChatTimeFormatter.FormatFullDateTime(rootPost.Post.CreatedAt)}",
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
        });
        rootStack.Children.Add(new SelectableTextBlock
        {
            Text = string.IsNullOrWhiteSpace(rootPost.Message)
                ? l10n.GetString("ChatAttachmentPreviewFallback")
                : rootPost.Message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
        });
        rootCard.Child = rootStack;
        layout.Children.Add(rootCard);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        var repliesPanel = new StackPanel { Spacing = 8 };

        layout.Children.Add(loadingBar);
        layout.Children.Add(statusText);
        layout.Children.Add(repliesPanel);

        // 回复输入区
        var replyRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            IsVisible = !channel.IsEncrypted,
        };
        var replyBox = new TextBox
        {
            Classes = { "mac-input" },
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 40,
            MaxHeight = 96,
            PlaceholderText = l10n.GetString("ChatThreadReplyPlaceholder"),
        };
        var sendReplyBtn = new Button
        {
            Classes = { "mac-primary" },
            Content = l10n.GetString("ChatSendButton.Content"),
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Grid.SetColumn(replyBox, 0);
        Grid.SetColumn(sendReplyBtn, 1);
        replyRow.Children.Add(replyBox);
        replyRow.Children.Add(sendReplyBtn);
        layout.Children.Add(replyRow);

        async Task LoadRepliesAsync()
        {
            loadingBar.IsVisible = true;
            statusText.IsVisible = false;
            repliesPanel.Children.Clear();
            try
            {
                var posts = await AppRuntimeServices.Current.ChatRepository.ListThreadPostsAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                    channel.ChannelId, rootPost.PostId);
                if (posts.Count == 0)
                {
                    statusText.Text = l10n.GetString("ChatThreadEmpty");
                    statusText.IsVisible = true;
                    return;
                }

                foreach (var p in posts.OrderBy(static x => x.CreatedAt))
                {
                    var sender = users.TryGetValue(p.CreatorId, out var u)
                        ? ChatChannelItem.FormatUserDisplayName(u)
                        : $"#{p.CreatorId}";
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(11, 8) };
                    var stack = new StackPanel { Spacing = 3 };
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"{sender} · {ChatTimeFormatter.FormatFullDateTime(p.CreatedAt)}",
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 11.5,
                    });
                    stack.Children.Add(new SelectableTextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(p.Message)
                            ? l10n.GetString("ChatAttachmentPreviewFallback")
                            : p.Message,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                    });
                    card.Child = stack;
                    repliesPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        async Task SendReplyAsync()
        {
            var text = (replyBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            sendReplyBtn.IsEnabled = false;
            try
            {
                var (_, result) = await AppRuntimeServices.Current.ChatRepository.ReplyThreadAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                    channel.ChannelId, rootPost.PostId, text);
                replyBox.Text = string.Empty;
                replied = true;
                if (result.RequiresReadOnlyVerification)
                {
                    AppRuntimeServices.Current.ShowToast(l10n.GetString("ChatSendUnverifiedNotice"), ToastKind.Warning);
                }

                await LoadRepliesAsync();
            }
            catch (Exception ex)
            {
                AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
            }
            finally
            {
                sendReplyBtn.IsEnabled = true;
            }
        }

        sendReplyBtn.Click += (_, _) => _ = SendReplyAsync();
        replyBox.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || !e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            {
                e.Handled = true;
                _ = SendReplyAsync();
            }
        }, RoutingStrategies.Tunnel);

        _ = LoadRepliesAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ChatThreadDialogTitle"),
            layout,
            width: 560,
            height: 540,
            closeLabel: l10n.GetString("ActionClose"));

        return replied;
    }

    /// <summary>图片与动图附件全尺寸灯箱预览弹窗（支持 GIF / 动态 WebP / HEIC 服务端回退 / 滚轮缩放与拖拽平移）。</summary>
    public static async Task ShowImageLightboxDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatAttachmentItem attachmentItem)
    {
        var l10n = LocalizationService.Current;
        var actualSize = false;
        var dialogClosed = false;
        var zoom = 1.0;
        var isPanning = false;
        var panStart = default(Avalonia.Point);
        var panOriginX = 0.0;
        var panOriginY = 0.0;

        var scaleTransform = new ScaleTransform(1, 1);
        var translateTransform = new TranslateTransform(0, 0);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            RowSpacing = 10,
        };

        var metaRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        metaRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(attachmentItem.FormattedSize)
                ? attachmentItem.FileName
                : $"{attachmentItem.FileName} ({attachmentItem.FormattedSize})",
            FontSize = 12.5,
            Classes = { "mac-muted" },
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var animToggleBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("MediaPlayerPauseAction"),
            IsVisible = false,
        };
        Grid.SetColumn(animToggleBtn, 1);
        metaRow.Children.Add(animToggleBtn);

        var zoomBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("ChatImageZoomActual"),
            IsEnabled = false,
        };
        Grid.SetColumn(zoomBtn, 2);
        metaRow.Children.Add(zoomBtn);
        Grid.SetRow(metaRow, 0);
        root.Children.Add(metaRow);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        Grid.SetRow(loadingBar, 1);
        root.Children.Add(loadingBar);

        var statusText = new TextBlock { Classes = { "mac-muted" }, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(statusText, 2);
        root.Children.Add(statusText);

        var imageControl = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Avalonia.RelativePoint(0.5, 0.5, Avalonia.RelativeUnit.Relative),
            RenderTransform = new TransformGroup { Children = { scaleTransform, translateTransform } },
            IsVisible = false,
        };
        var animPlayer = new AnimatedImagePlayer(imageControl);
        animPlayer.PlaybackStateChanged += (_, _) =>
        {
            animToggleBtn.IsVisible = animPlayer.IsAnimated;
            animToggleBtn.Content = l10n.GetString(animPlayer.IsPlaying ? "MediaPlayerPauseAction" : "MediaPlayerPlayAction");
        };
        animToggleBtn.Click += (_, _) => animPlayer.TogglePlayPause();

        void ApplyZoom()
        {
            scaleTransform.ScaleX = zoom;
            scaleTransform.ScaleY = zoom;
            if (zoom <= 1.0 && !actualSize)
            {
                translateTransform.X = 0;
                translateTransform.Y = 0;
            }
        }

        void ToggleFitActual()
        {
            actualSize = !actualSize;
            zoom = 1.0;
            translateTransform.X = 0;
            translateTransform.Y = 0;
            imageControl.Stretch = actualSize ? Stretch.None : Stretch.Uniform;
            ApplyZoom();
            zoomBtn.Content = l10n.GetString(actualSize ? "ChatImageZoomFit" : "ChatImageZoomActual");
        }

        var canvasBorder = new Border
        {
            Classes = { "mac-subtle-card" },
            MinHeight = 360,
            Padding = new Thickness(8),
            ClipToBounds = true,
            Background = Brushes.Transparent,
            Child = imageControl,
        };
        canvasBorder.DoubleTapped += (_, e) =>
        {
            if (imageControl.IsVisible)
            {
                ToggleFitActual();
                e.Handled = true;
            }
        };
        canvasBorder.PointerWheelChanged += (_, e) =>
        {
            if (!imageControl.IsVisible) return;
            zoom = Math.Clamp(zoom * (e.Delta.Y > 0 ? 1.18 : 1.0 / 1.18), 0.25, 6.0);
            ApplyZoom();
            e.Handled = true;
        };
        canvasBorder.PointerPressed += (_, e) =>
        {
            if (!imageControl.IsVisible || !e.GetCurrentPoint(canvasBorder).Properties.IsLeftButtonPressed) return;
            if (zoom > 1.01 || actualSize)
            {
                isPanning = true;
                panStart = e.GetPosition(canvasBorder);
                panOriginX = translateTransform.X;
                panOriginY = translateTransform.Y;
                e.Pointer.Capture(canvasBorder);
            }
        };
        canvasBorder.PointerMoved += (_, e) =>
        {
            if (!isPanning) return;
            var pos = e.GetPosition(canvasBorder);
            translateTransform.X = panOriginX + (pos.X - panStart.X);
            translateTransform.Y = panOriginY + (pos.Y - panStart.Y);
        };
        canvasBorder.PointerReleased += (_, e) =>
        {
            if (isPanning)
            {
                isPanning = false;
                e.Pointer.Capture(null);
            }
        };
        Grid.SetRow(canvasBorder, 3);
        root.Children.Add(canvasBorder);

        zoomBtn.Click += (_, _) => ToggleFitActual();

        using var loadCts = new CancellationTokenSource();

        async Task<DecodedImageAsset?> TryLoadServerThumbnailAsync(string thumbType, CancellationToken ct)
        {
            try
            {
                await using var thumbStream = await AppRuntimeServices.Current.ChatRepository.OpenAttachmentStreamAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                    attachmentItem.PostId, attachmentItem.FileId, thumbnail: true, thumbnailType: thumbType, ct: ct);
                using var ms = new MemoryStream();
                await thumbStream.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                if (bytes.Length == 0 || ct.IsCancellationRequested)
                {
                    return null;
                }

                return await AnimatedImageDecoder.DecodeAsync(bytes, "thumb.jpg", ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        async Task LoadFullImageAsync()
        {
            var ct = loadCts.Token;
            var hitMissingCodec = false;
            Exception? lastError = null;
            DecodedImageAsset? decoded = null;

            try
            {
                try
                {
                    await using var rawStream = await AppRuntimeServices.Current.ChatRepository.OpenAttachmentStreamAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                        attachmentItem.PostId, attachmentItem.FileId, thumbnail: false, ct: ct);
                    using var ms = new MemoryStream();
                    await rawStream.CopyToAsync(ms, ct);
                    decoded = await AnimatedImageDecoder.DecodeAsync(ms.ToArray(), attachmentItem.FileName, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (AppErrorException ex) when (ex.Category == AppErrorCategory.Cancelled)
                {
                    throw;
                }
                catch (UnsupportedImageCodecException codecEx)
                {
                    hitMissingCodec = true;
                    lastError = codecEx;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }

                if (decoded is null && !dialogClosed && !ct.IsCancellationRequested)
                {
                    // 原图下载失败或系统缺少 HEIF/RAW 编解码器时，自动降级至 NAS 服务端高清缩略图（lg -> sm）。
                    decoded = await TryLoadServerThumbnailAsync("lg", ct)
                              ?? await TryLoadServerThumbnailAsync("sm", ct);
                }

                if (dialogClosed || ct.IsCancellationRequested)
                {
                    decoded?.Dispose();
                    return;
                }

                if (decoded is not null)
                {
                    animPlayer.SetAsset(decoded, autoPlay: true);
                    imageControl.IsVisible = true;
                    zoomBtn.IsEnabled = true;
                    if (hitMissingCodec)
                    {
                        statusText.Text = l10n.GetString("PreviewHeicFallbackNotice");
                        statusText.IsVisible = true;
                    }
                }
                else if (attachmentItem.Thumbnail is not null)
                {
                    imageControl.Source = attachmentItem.Thumbnail;
                    imageControl.IsVisible = true;
                    zoomBtn.IsEnabled = true;
                    if (hitMissingCodec)
                    {
                        statusText.Text = l10n.GetString("PreviewHeicFallbackNotice");
                        statusText.IsVisible = true;
                    }
                }
                else
                {
                    statusText.Text = hitMissingCodec
                        ? l10n.GetString("PreviewHeicMissingCodecMessage")
                        : l10n.GetErrorMessage(lastError ?? new InvalidOperationException());
                    statusText.IsVisible = true;
                }
            }
            catch (Exception ex) when (dialogClosed ||
                                       ct.IsCancellationRequested ||
                                       ex is OperationCanceledException ||
                                       ex is AppErrorException { Category: AppErrorCategory.Cancelled })
            {
            }
            catch (Exception ex)
            {
                if (!dialogClosed)
                {
                    statusText.Text = l10n.GetErrorMessage(ex);
                    statusText.IsVisible = true;
                }
            }
            finally
            {
                if (!dialogClosed)
                {
                    loadingBar.IsVisible = false;
                }
            }
        }

        _ = LoadFullImageAsync();

        try
        {
            await DialogHelper.ShowCustomContentAsync(
                owner,
                l10n.GetString("ChatImagePreviewTitle"),
                root,
                width: 860,
                height: 660,
                primaryLabel: l10n.GetString("ChatAttachmentSaveButton"),
                onPrimary: async () =>
                {
                    await SaveAttachmentToLocalAsync(owner, workspace, attachmentItem);
                    return false;
                },
                closeLabel: l10n.GetString("ActionClose"),
                canResize: true,
                wrapInScrollViewer: false);
        }
        finally
        {
            dialogClosed = true;
            loadCts.Cancel();
            animPlayer.Dispose();
        }
    }

    /// <summary>Chat 视频附件应用内流式播放窗（支持窗口缩放，免整文件下载与外部应用联动）。</summary>
    public static async Task ShowVideoPlayerDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatAttachmentItem attachmentItem)
    {
        var l10n = LocalizationService.Current;
        var videoPlayer = new InAppVideoPlayerControl();
        videoPlayer.EscapePressed += (_, _) => (TopLevel.GetTopLevel(videoPlayer) as Window)?.Close();

        var videoFrame = new Border
        {
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            MinHeight = 340,
            Child = videoPlayer,
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 10,
        };
        var titleBlock = new TextBlock
        {
            Text = string.IsNullOrEmpty(attachmentItem.FormattedSize)
                ? attachmentItem.FileName
                : $"{attachmentItem.FileName} · {attachmentItem.FormattedSize}",
            FontSize = 12.5,
            Classes = { "mac-muted" },
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetRow(titleBlock, 0);
        Grid.SetRow(videoFrame, 1);
        root.Children.Add(titleBlock);
        root.Children.Add(videoFrame);

        var contentType = LanStash.Domain.Features.Files.FilePreviewClassifier.GetMediaContentType(
            attachmentItem.FileName,
            LanStash.Domain.Features.Files.FilePreviewKind.Video) ?? attachmentItem.Attachment.MimeType ?? "video/mp4";

        var profile = workspace.ActiveConnectionProfile;
        var caps = workspace.Capabilities;
        var session = workspace.Session;

        videoPlayer.LoadRemoteStream(
            title: attachmentItem.FileName,
            contentType: contentType,
            fileSizeBytes: attachmentItem.FileSize > 0 ? attachmentItem.FileSize : null,
            streamOpener: (rangeStart, rangeEnd, ct) =>
                AppRuntimeServices.Current.ChatRepository.OpenAttachmentStreamAsync(
                    profile, caps, session, attachmentItem.PostId, attachmentItem.FileId,
                    thumbnail: false, rangeStart: rangeStart, rangeEnd: rangeEnd, ct: ct),
            isLivePhoto: false,
            autoPlay: true);

        try
        {
            await DialogHelper.ShowCustomContentAsync(
                owner,
                l10n.GetString("ChatVideoPreviewTitle"),
                root,
                width: 900,
                height: 640,
                primaryLabel: l10n.GetString("ChatAttachmentSaveButton"),
                onPrimary: async () =>
                {
                    await SaveAttachmentToLocalAsync(owner, workspace, attachmentItem);
                    return false;
                },
                closeLabel: l10n.GetString("ActionClose"),
                canResize: true,
                wrapInScrollViewer: false);
        }
        finally
        {
            videoPlayer.Dispose();
        }
    }

    /// <summary>通过事务性写入器将任意 Chat 附件保存至本机，并弹出可一键定位资源管理器的成功提示。</summary>
    public static async Task SaveAttachmentToLocalAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        ChatAttachmentItem attachmentItem)
    {
        var l10n = LocalizationService.Current;
        var suggestedName = SanitizeFileName(attachmentItem.FileName);
        var savedFile = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = l10n.GetString("ChatAttachmentSaveTitle"),
            SuggestedFileName = suggestedName,
            ShowOverwritePrompt = true,
        });

        var localPath = savedFile?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            await using var remoteStream = await AppRuntimeServices.Current.ChatRepository.OpenAttachmentStreamAsync(
                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                attachmentItem.PostId, attachmentItem.FileId, thumbnail: false);
            await using var writer = TransactionalDownloadWriter.Create(localPath, overwrite: true);
            await writer.CopyFromAsync(remoteStream);
            await writer.CommitAsync();

            AppRuntimeServices.Current.ShowToast(
                l10n.Format("ChatAttachmentSavedToast", attachmentItem.FileName),
                ToastKind.Success,
                actionLabel: l10n.GetString("ChatAttachmentShowInExplorer"),
                onAction: () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private static DateTimeOffset CombineDateAndTime(DateTimeOffset? date, TimeSpan? time)
    {
        var baseDate = (date ?? DateTimeOffset.Now).Date;
        var t = time ?? DateTimeOffset.Now.TimeOfDay;
        var combined = baseDate.Add(t);
        return new DateTimeOffset(combined, DateTimeOffset.Now.Offset);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((name ?? "attachment").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "attachment" : cleaned;
    }
}
