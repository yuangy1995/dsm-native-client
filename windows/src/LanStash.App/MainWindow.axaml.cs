using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Features.Chat;
using LanStash.App.Features.Containers;
using LanStash.App.Features.Downloads;
using LanStash.App.Features.Files;
using LanStash.App.Features.NasAdmin;
using LanStash.App.Features.Photos;
using LanStash.App.Features.Settings;
using LanStash.App.Features.Transfers;
using LanStash.App.Features.VirtualMachines;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Features.Auth;

namespace LanStash.App;

public sealed record DeviceSwitcherRowItem(
    Guid ProfileId,
    string DisplayName,
    string Host,
    bool IsConnected,
    bool IsActive,
    string RouteBadge,
    bool CanMoveUp,
    bool CanMoveDown)
{
    public bool IsOffline => !IsConnected;
    public bool HasRouteBadge => !string.IsNullOrEmpty(RouteBadge);
}

public sealed partial class MainWindow : Window
{
    private const double DefaultSidebarWidth = 241;
    private const double MinSidebarWidth = 210;

    private bool _showsSidebar = true;
    private double _savedSidebarWidth = DefaultSidebarWidth;
    private bool _showingAddNasLogin;
    private bool _allowExplicitClose;
    private bool _exitConfirmationInProgress;
    private int _modalScrimCount;
    private int _sessionInitStarted;

    private CancellationTokenSource? _toastCts;
    private CancellationTokenSource? _startupCts;
    private Action? _activeToastAction;
    private Guid? _lastStorageLoadedProfileId;

    private readonly AppSettingsView _settingsView = new();
    private readonly Dictionary<(Guid ProfileId, WorkspaceSectionKind Kind), Control> _viewCache = new();
    private readonly Dictionary<Guid, WorkspaceOwnerLease> _cachedLeases = new();

    public MainWindow()
    {
        InitializeComponent();
        Title = LocalizationService.Current.GetString("AppName");
        RestorePersistedSidebarGroupStates();

        var services = AppRuntimeServices.Current;
        services.SessionCoordinator.StateChanged += (_, _) =>
            Dispatcher.UIThread.Post(RefreshShellState);
        services.TransferCenter.TaskUpdated += (_, _) =>
            Dispatcher.UIThread.Post(UpdateTransferBadge);
        services.TransferCenter.TaskRemoved += (_, _) =>
            Dispatcher.UIThread.Post(UpdateTransferBadge);
        services.ToastRequested += (_, notification) =>
            Dispatcher.UIThread.Post(() => DisplayToast(notification));
        services.PreferencesChanged += (_, _) =>
            Dispatcher.UIThread.Post(RefreshShellState);
        services.ChatUnreadCountChanged += (_, count) =>
            Dispatcher.UIThread.Post(() => UpdateChatUnreadBadge(count));

        LocalizationService.Current.LanguageChanged += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                Title = LocalizationService.Current.GetString("AppName");
                RefreshShellState();
            });

        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        KeyDown += MainWindow_KeyDown;
        Closing += MainWindow_Closing;

        Closed += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            CancelStartupCts();
            DisposeToastCts();
            DisposeAllCachedViews();
            if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        };

        UpdateChatUnreadBadge(services.ChatUnreadCount);
        Opened += OnMainWindowOpened;
    }

    private void OnMainWindowOpened(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _sessionInitStarted, 1) == 0)
        {
            _ = InitializeSessionAsync();
        }
    }

    internal void RefreshWindowSurface()
    {
        InvalidateVisual();
    }

    private bool IsModalScrimActive => Volatile.Read(ref _modalScrimCount) > 0;

    /// <summary>
    /// 供 DialogHelper 在模态弹窗打开期间启用半透明遮罩并阻断底层命中测试，支持嵌套引用计数。
    /// </summary>
    internal IDisposable AcquireModalScrim()
    {
        if (Interlocked.Increment(ref _modalScrimCount) == 1)
        {
            Dispatcher.UIThread.Post(() => ApplyModalScrimState(isActive: true));
        }

        return new ModalScrimLease(this);
    }

    private void ReleaseModalScrim()
    {
        if (Interlocked.Decrement(ref _modalScrimCount) <= 0)
        {
            Interlocked.Exchange(ref _modalScrimCount, 0);
            Dispatcher.UIThread.Post(() => ApplyModalScrimState(isActive: false));
        }
    }

    private void ApplyModalScrimState(bool isActive)
    {
        // 复核当前计数，防止异步派发乱序导致遮罩或命中测试状态错位。
        var active = isActive && Volatile.Read(ref _modalScrimCount) > 0;
        ModalScrimOverlay.IsVisible = active;
        WorkspaceHostGrid.IsHitTestVisible = !active;
        LoginHostView.IsHitTestVisible = !active;
        TitlebarControlsPanel.IsHitTestVisible = !active;
    }

    /// <summary>
    /// 关闭与目标工作区模块无关的独立预览窗，避免已打开的预览窗在跨模块切换或退出后继续遮挡主窗口顶层。
    /// </summary>
    private void CloseUnrelatedPreviewWindows(WorkspaceSection? targetSection, Guid? onlyProfileId = null)
    {
        foreach (var owned in OwnedWindows.ToArray())
        {
            var shouldClose = owned switch
            {
                PhotoPreviewWindow => targetSection is null || targetSection.Kind != WorkspaceSectionKind.Photos,
                FilePreviewWindow => targetSection is null || !targetSection.BelongsToFileModule,
                VirtualMachineConsoleWindow vmWin => targetSection is null && (onlyProfileId is null || vmWin.ProfileId == onlyProfileId.Value),
                _ => false,
            };

            if (shouldClose)
            {
                owned.Close();
            }
        }
    }

    /// <summary>
    /// 显式退出应用入口（由系统托盘退出菜单或关闭确认调用）：存在活跃传输时先向用户二次确认。
    /// </summary>
    internal async Task RequestExplicitExitAsync()
    {
        if (_exitConfirmationInProgress)
        {
            return;
        }

        var activeTransfers = AppRuntimeServices.Current.TransferCenter.TotalActiveCount;
        if (activeTransfers > 0)
        {
            _exitConfirmationInProgress = true;
            try
            {
                if (!IsVisible)
                {
                    Show();
                }

                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }

                Activate();

                var confirmed = await DialogHelper.ShowConfirmAsync(
                    this,
                    LocalizationService.Current.GetString("ExitActiveTransfersConfirmTitle"),
                    LocalizationService.Current.Format("ExitActiveTransfersConfirmMessage", activeTransfers),
                    LocalizationService.Current.GetString("ActionExitApp"),
                    LocalizationService.Current.GetString("ActionCancel"),
                    isDestructive: true);
                if (!confirmed)
                {
                    return;
                }
            }
            finally
            {
                _exitConfirmationInProgress = false;
            }
        }

        _allowExplicitClose = true;
        Close();
    }

    internal void ShowToast(string message) =>
        AppRuntimeServices.Current.ShowToast(message, ToastKind.Info);

    private void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowExplicitClose || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            return;
        }

        if (AppRuntimeServices.Current.CloseToTrayEnabled && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            Hide();
            if (Avalonia.Application.Current is App app)
            {
                app.RefreshTrayState();
            }

            return;
        }

        if (AppRuntimeServices.Current.TransferCenter.TotalActiveCount > 0)
        {
            e.Cancel = true;
            _ = RequestExplicitExitAsync();
        }
    }

    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!WorkspaceHostGrid.IsVisible || IsModalScrimActive)
        {
            return;
        }

        var ctrlOnly = e.KeyModifiers == KeyModifiers.Control;
        var ctrlShift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);

        if (ctrlOnly && e.Key == Key.B)
        {
            e.Handled = true;
            ToggleSidebarButton_Click(this, new RoutedEventArgs());
        }
        else if (ctrlOnly && e.Key == Key.OemComma)
        {
            e.Handled = true;
            NavigateToSection(WorkspaceSection.Settings());
        }
        else if (ctrlShift && e.Key == Key.T)
        {
            e.Handled = true;
            NavigateToSection(WorkspaceSection.Transfers());
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500);
                await AppRuntimeServices.Current.SessionCoordinator.ReevaluateRoutesAsync();
            }
            catch
            {
                // 网络变更静默探测失败不中断主窗口。
            }
        });
    }

    private void DisposeToastCts()
    {
        var previous = _toastCts;
        _toastCts = null;
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            previous.Dispose();
        }
    }

    private void DisplayToast(ToastNotification notification)
    {
        DisposeToastCts();
        var currentCts = new CancellationTokenSource();
        _toastCts = currentCts;
        var token = currentCts.Token;

        _activeToastAction = notification.OnAction;
        ToastMessageText.Text = notification.Message;

        var (iconData, brushKey) = notification.Kind switch
        {
            ToastKind.Success => (MacIcons.Check, "LanStashSuccessBrush"),
            ToastKind.Warning => (MacIcons.Warning, "LanStashWarningBrush"),
            ToastKind.Error => (MacIcons.Error, "LanStashDangerBrush"),
            _ => (MacIcons.Info, "LanStashAccentTextBrush"),
        };

        ToastKindIcon.Data = MacIcons.Parse(iconData);
        if (Avalonia.Application.Current is { } app &&
            app.TryFindResource(brushKey, app.ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            ToastKindIcon.Foreground = brush;
        }

        var hasAction = !string.IsNullOrWhiteSpace(notification.ActionLabel) && notification.OnAction is not null;
        ToastActionButton.IsVisible = hasAction;
        ToastActionButton.Content = notification.ActionLabel ?? string.Empty;
        MotionTransitions.AnimateFloatingShow(ToastOverlay, slideY: 14, durationMs: 210);

        var duration = hasAction ? TimeSpan.FromSeconds(6) : TimeSpan.FromSeconds(3.5);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(duration, token);
                Dispatcher.UIThread.Post(HideToast);
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void HideToast()
    {
        ToastOverlay.IsVisible = false;
        _activeToastAction = null;
    }

    private void ToastActionButton_Click(object? sender, RoutedEventArgs e)
    {
        var callback = _activeToastAction;
        DisposeToastCts();
        HideToast();
        callback?.Invoke();
    }

    private void ToastDismissButton_Click(object? sender, RoutedEventArgs e)
    {
        DisposeToastCts();
        HideToast();
    }

    private void CancelStartupCts()
    {
        var previous = Interlocked.Exchange(ref _startupCts, null);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task InitializeSessionAsync()
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        await coordinator.InitializeAsync();

        var targetProfile = coordinator.Profiles.FirstOrDefault(static p => p.AutoLoginEnabled)
            ?? (coordinator.SelectedProfileId is { } sid
                ? coordinator.Profiles.FirstOrDefault(p => p.Id == sid)
                : null);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (targetProfile is not null)
            {
                LoginHostView.SelectProfileForLogin(targetProfile.Id);
            }
            else
            {
                LoginHostView.RefreshProfiles();
            }
        });

        if (targetProfile is null)
        {
            Dispatcher.UIThread.Post(RefreshShellState);
            return;
        }

        using var autoCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _startupCts, autoCts);
        await Dispatcher.UIThread.InvokeAsync(() =>
            LoginHostView.SetExternalConnectingOverlay(true, targetProfile.DisplayName, autoCts, targetProfile.Id));

        try
        {
            await ExecuteStartupConnectAsync(coordinator, targetProfile, autoCts.Token);
        }
        catch (OperationCanceledException)
        {
            // 用户主动取消自动登录或窗口关闭，停留在登录页。
        }
        catch (CertificateTrustRequiredException certEx)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                LoginHostView.SetExternalConnectingOverlay(false, externalCts: autoCts));

            var trusted = await Dispatcher.UIThread.InvokeAsync(() =>
                DialogHelper.ShowCertificateReviewAsync(this, certEx.Prompt));
            if (trusted)
            {
                coordinator.TrustCertificate(certEx.Prompt);
                var pinnedProfile = targetProfile.WithPinnedCertificate(certEx.Prompt.PresentedSha256);
                await Dispatcher.UIThread.InvokeAsync(() =>
                    LoginHostView.SetExternalConnectingOverlay(true, pinnedProfile.DisplayName, autoCts, pinnedProfile.Id));
                try
                {
                    await ExecuteStartupConnectAsync(coordinator, pinnedProfile, autoCts.Token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception retryEx)
                {
                    Dispatcher.UIThread.Post(() =>
                        AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(retryEx), ToastKind.Error));
                }
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                    AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("CertificateReviewRejected"), ToastKind.Warning));
            }
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
                AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error));
        }
        finally
        {
            Interlocked.CompareExchange(ref _startupCts, null, autoCts);
            await Dispatcher.UIThread.InvokeAsync(() =>
                LoginHostView.SetExternalConnectingOverlay(false, externalCts: autoCts));
        }

        Dispatcher.UIThread.Post(RefreshShellState);
    }

    private static async Task ExecuteStartupConnectAsync(
        AppSessionCoordinator coordinator,
        NasProfile targetProfile,
        CancellationToken cancellationToken)
    {
        if (!targetProfile.AutoLoginEnabled)
        {
            await coordinator.TryRestoreSessionAsync(targetProfile.Id, cancellationToken);
            return;
        }

        ConnectedWorkspaceContext? autoConnected = null;
        try
        {
            autoConnected = await coordinator.TryAutoLoginAsync(cancellationToken);
        }
        catch (AppErrorException ex) when (CanFallbackToFreshAutoLogin(ex))
        {
            // 旧会话在 DSM 返回非 119 权限/响应错误时，安全回退一次使用已保存凭据重新登录，避免冷启动误退回登录页。
            var savedPassword = await coordinator.LoadSavedPasswordAsync(targetProfile.Id, cancellationToken);
            if (!string.IsNullOrWhiteSpace(targetProfile.UsernameHint) && !string.IsNullOrEmpty(savedPassword))
            {
                autoConnected = await coordinator.ConnectAsync(
                    targetProfile,
                    targetProfile.UsernameHint,
                    savedPassword,
                    otpCode: null,
                    rememberPassword: true,
                    autoLoginEnabled: true,
                    rememberDevice: targetProfile.RememberDeviceEnabled,
                    progress: null,
                    cancellationToken: cancellationToken);
            }
            else
            {
                throw;
            }
        }

        if (autoConnected is null && coordinator.SelectedProfileId is { } id && id != targetProfile.Id)
        {
            await coordinator.TryRestoreSessionAsync(id, cancellationToken);
        }
    }

    private static bool CanFallbackToFreshAutoLogin(AppErrorException ex)
    {
        if (ex.Category is AppErrorCategory.Cancelled or AppErrorCategory.OtpRequired)
        {
            return false;
        }

        if (ex.SafeMessageKey is "ErrorInvalidCredentials" or "ErrorAccountDisabled" or "ErrorIpBlocked")
        {
            return false;
        }

        return ex.Category is AppErrorCategory.PermissionDenied
            or AppErrorCategory.InvalidResponse
            or AppErrorCategory.ServerBusy
            or AppErrorCategory.Timeout
            or AppErrorCategory.Unknown;
    }

    private void RefreshShellState()
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        EvictStaleCachedViews(coordinator);

        var workspace = coordinator.ActiveWorkspace;
        if (workspace is null || _showingAddNasLogin)
        {
            if (workspace is null)
            {
                _showingAddNasLogin = false;
                _lastStorageLoadedProfileId = null;
                SidebarStoragePanel.IsVisible = false;
                UpdateChatUnreadBadge(0);
            }

            WorkspaceHostGrid.IsVisible = false;
            ToggleSidebarButton.IsVisible = false;
            LoginHostView.IsVisible = true;
            LoginHostView.RefreshProfiles();
            UpdateTitlebarContext(workspace: null);
            return;
        }

        LoginHostView.IsVisible = false;
        WorkspaceHostGrid.IsVisible = true;
        ToggleSidebarButton.IsVisible = true;

        ActiveDeviceNameText.Text = workspace.SavedProfile.DisplayName;
        var routeText = FormatRouteLabel(workspace.Route);
        ActiveRouteStatusText.Text = routeText;
        FooterRouteStatusText.Text = routeText;
        UpdateTitlebarContext(workspace);

        RefreshDeviceSwitcherRows(coordinator, workspace);
        ApplySidebarPrivilegeVisibility(workspace);
        UpdateTransferBadge();
        UpdateChatUnreadBadge(AppRuntimeServices.Current.GetChatUnreadCount(workspace.SavedProfile.Id));

        if (_lastStorageLoadedProfileId != workspace.SavedProfile.Id)
        {
            _lastStorageLoadedProfileId = workspace.SavedProfile.Id;
            SidebarStoragePanel.IsVisible = false;
            _ = LoadSidebarStorageSummaryAsync(workspace);
        }

        RenderActiveSection(workspace);
    }

    private void UpdateTitlebarContext(ConnectedWorkspaceContext? workspace)
    {
        if (workspace is null)
        {
            TitlebarContextText.Text = string.Empty;
            TitlebarContextText.IsVisible = false;
            TitlebarControlsPanel.Margin = new Thickness(96, 0, 0, 0);
            return;
        }

        // 避让左上角 Avalonia 内置应用标题区（x=12..76）：
        // 侧边栏展开时将折叠按钮置于 241px 侧边栏右上边缘（204px）；收起时置于标题右侧（96px）并追加当前 NAS 名称。
        TitlebarControlsPanel.Margin = _showsSidebar
            ? new Thickness(204, 0, 0, 0)
            : new Thickness(96, 0, 0, 0);
        TitlebarContextText.Text = $"· {workspace.SavedProfile.DisplayName}";
        TitlebarContextText.IsVisible = !_showsSidebar;
    }

    private void RefreshDeviceSwitcherRows(AppSessionCoordinator coordinator, ConnectedWorkspaceContext activeWorkspace)
    {
        var profiles = coordinator.Profiles;
        var rows = new List<DeviceSwitcherRowItem>(profiles.Count);
        for (var i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            var connected = coordinator.GetWorkspace(profile.Id);
            rows.Add(new DeviceSwitcherRowItem(
                ProfileId: profile.Id,
                DisplayName: profile.DisplayName,
                Host: profile.Host,
                IsConnected: connected is not null,
                IsActive: profile.Id == activeWorkspace.SavedProfile.Id,
                RouteBadge: connected is not null ? FormatRouteLabel(connected.Route) : string.Empty,
                CanMoveUp: i > 0,
                CanMoveDown: i < profiles.Count - 1));
        }

        DeviceSwitcherItemsControl.ItemsSource = rows;
    }

    private void ApplySidebarPrivilegeVisibility(ConnectedWorkspaceContext workspace)
    {
        var services = AppRuntimeServices.Current;
        var caps = workspace.Capabilities;
        var priv = workspace.Privileges;

        FilesGroupContainer.IsVisible = services.IsModuleEnabled("Files");
        PhotosGroupContainer.IsVisible = DsmAuthRepository.IsPhotosAvailable(caps) && services.IsModuleEnabled("Photos");
        NavChatButton.IsVisible = (priv.Chat || caps["SYNO.Chat.Channel"] is not null) && services.IsModuleEnabled("Chat");
        NavDownloadsButton.IsVisible = (priv.DownloadStation || caps["SYNO.DownloadStation.Task"] is not null) && services.IsModuleEnabled("Downloads");
        ContainersGroupContainer.IsVisible = (priv.ContainerManager || caps["SYNO.Docker.Container"] is not null) && services.IsModuleEnabled("Containers");
        VmsGroupContainer.IsVisible = (priv.VirtualMachineManager || caps["SYNO.Virtualization.API.Guest"] is not null) && services.IsModuleEnabled("VirtualMachines");
        NavNasSettingsButton.IsVisible = (priv.AdminCenter || priv.IsAdmin) && services.IsModuleEnabled("NasAdmin");
    }

    private void UpdateTransferBadge()
    {
        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null)
        {
            NavTransfersBadge.IsVisible = false;
            return;
        }

        var active = AppRuntimeServices.Current.TransferCenter.GetActiveCountForProfile(workspace.SavedProfile.Id);
        NavTransfersBadge.IsVisible = active > 0;
        NavTransfersBadgeText.Text = active > 99 ? "99+" : active.ToString();
    }

    private void UpdateChatUnreadBadge(int count)
    {
        ChatUnreadBadge.IsVisible = count > 0;
        ChatUnreadBadgeText.Text = count > 99 ? "99+" : count.ToString();
    }

    private async Task LoadSidebarStorageSummaryAsync(ConnectedWorkspaceContext workspace)
    {
        try
        {
            var storage = await AppRuntimeServices.Current.NasAdminRepository.GetStorageOverviewAsync(
                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);
            var total = storage.Volumes.Sum(static v => v.TotalBytes);
            var used = storage.Volumes.Sum(static v => v.UsedBytes);
            if (total > 0 && workspace.Lease.IsCurrent)
            {
                var percent = Math.Clamp((double)used / total * 100.0, 0.0, 100.0);
                var free = Math.Max(0, total - used);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!workspace.Lease.IsCurrent ||
                        AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace?.SavedProfile.Id != workspace.SavedProfile.Id)
                    {
                        return;
                    }

                    SidebarStorageText.Text = $"{DisplayFormatters.FormatBytes(used)} / {DisplayFormatters.FormatBytes(total)}";
                    SidebarStoragePercentText.Text = $"{Math.Round(percent):0}%";
                    SidebarStorageBar.Value = percent;
                    ToolTip.SetTip(
                        SidebarStoragePanel,
                        LocalizationService.Current.Format(
                            "SidebarStorageTooltip",
                            DisplayFormatters.FormatBytes(used),
                            DisplayFormatters.FormatBytes(free),
                            DisplayFormatters.FormatBytes(total),
                            storage.Volumes.Count));
                    SidebarStoragePanel.IsVisible = true;
                });
            }
        }
        catch
        {
            // 非管理员或存储接口不可用时静默隐藏容量条。
        }
    }

    private void RenderActiveSection(ConnectedWorkspaceContext workspace)
    {
        var section = workspace.ActiveSection;
        HighlightSidebarSelection(section);

        var profileId = workspace.SavedProfile.Id;
        Control view;

        if (section.Kind == WorkspaceSectionKind.Settings)
        {
            view = _settingsView;
            _settingsView.NavigateToSection(section);
        }
        else
        {
            // 若文件模块视图已实现 ISectionNavigable，则所有文件子入口共享同一缓存实例以保留浏览历史与最近记录；
            // 否则按 (ProfileId, Kind) 缓存，切走再切回仍完整保留滚动位置、路径与搜索状态。
            var cacheKey = (profileId, section.Kind);
            if (section.BelongsToFileModule &&
                _viewCache.TryGetValue((profileId, WorkspaceSectionKind.Files), out var sharedFileView) &&
                sharedFileView is ISectionNavigable)
            {
                cacheKey = (profileId, WorkspaceSectionKind.Files);
            }

            if (!_viewCache.TryGetValue(cacheKey, out var cachedView))
            {
                cachedView = CreateSectionView(workspace, section);
                if (section.BelongsToFileModule && cachedView is ISectionNavigable)
                {
                    cacheKey = (profileId, WorkspaceSectionKind.Files);
                }

                _viewCache[cacheKey] = cachedView;
                _cachedLeases[profileId] = workspace.Lease;
            }

            if (cachedView is ISectionNavigable navigable)
            {
                navigable.NavigateToSection(section);
            }

            view = cachedView;
        }

        if (!ReferenceEquals(WorkspaceContentHost.Content, view))
        {
            WorkspaceContentHost.Content = view;
            MotionTransitions.AnimateEnter(view, slideY: 9, durationMs: 200);
        }
    }

    private Control CreateSectionView(ConnectedWorkspaceContext workspace, WorkspaceSection section) =>
        section.Kind switch
        {
            WorkspaceSectionKind.Files or WorkspaceSectionKind.Recycle or WorkspaceSectionKind.Favorites
                or WorkspaceSectionKind.Recent or WorkspaceSectionKind.RemoteLocations or WorkspaceSectionKind.SharedLinks =>
                new FileWorkspaceView(workspace, this, ShowToast, section.Kind, section.Path ?? "/"),
            WorkspaceSectionKind.Photos => new PhotosWorkspaceView(workspace, this, ShowToast),
            WorkspaceSectionKind.Chat => new ChatWorkspaceView(workspace, this, ShowToast),
            WorkspaceSectionKind.DownloadStation => new DownloadStationView(workspace, this, ShowToast),
            WorkspaceSectionKind.ContainerManager => new ContainerManagerView(workspace, this, ShowToast),
            WorkspaceSectionKind.VirtualMachineManager => new VirtualMachineManagerView(workspace, this, ShowToast),
            WorkspaceSectionKind.NasSettings => new NasAdminView(workspace, this, ShowToast),
            WorkspaceSectionKind.Transfers => new TransfersView(workspace.SavedProfile.Id),
            _ => new FileWorkspaceView(workspace, this, ShowToast, WorkspaceSectionKind.Files, "/"),
        };

    private void EvictStaleCachedViews(AppSessionCoordinator coordinator)
    {
        var staleProfiles = new List<Guid>();
        foreach (var (profileId, cachedLease) in _cachedLeases)
        {
            var liveWorkspace = coordinator.GetWorkspace(profileId);
            if (liveWorkspace is null || !cachedLease.IsCurrent || !ReferenceEquals(liveWorkspace.Lease, cachedLease))
            {
                staleProfiles.Add(profileId);
            }
        }

        foreach (var profileId in staleProfiles)
        {
            EvictCachedViewsForProfile(profileId);
        }
    }

    private void EvictCachedViewsForProfile(Guid profileId)
    {
        CloseUnrelatedPreviewWindows(targetSection: null, onlyProfileId: profileId);
        AppRuntimeServices.Current.ClearChatUnreadCount(profileId);
        _cachedLeases.Remove(profileId);
        var keysToRemove = _viewCache.Keys.Where(k => k.ProfileId == profileId).ToArray();
        foreach (var key in keysToRemove)
        {
            if (_viewCache.Remove(key, out var control))
            {
                if (ReferenceEquals(WorkspaceContentHost.Content, control))
                {
                    WorkspaceContentHost.Content = null;
                }

                (control as IDisposable)?.Dispose();
            }
        }
    }

    private void DisposeAllCachedViews()
    {
        CloseUnrelatedPreviewWindows(targetSection: null);
        foreach (var control in _viewCache.Values)
        {
            (control as IDisposable)?.Dispose();
        }

        _viewCache.Clear();
        _cachedLeases.Clear();
    }

    private void HighlightSidebarSelection(WorkspaceSection section)
    {
        NavFilesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Files);
        NavFavoritesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Favorites);
        NavRecentButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Recent);
        NavRemoteLocationsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.RemoteLocations);
        NavSharedLinksButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.SharedLinks);
        NavRecycleButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Recycle);

        NavPhotosButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Photos && !PhotosSubmenuPanel.IsVisible);
        NavPhotosTimelineButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Photos && section.EffectivePhotoPage == PhotoWorkspacePage.Timeline);
        NavPhotosFoldersButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Photos && section.EffectivePhotoPage == PhotoWorkspacePage.Folders);
        NavPhotosAlbumsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Photos && section.EffectivePhotoPage == PhotoWorkspacePage.Albums);
        NavPhotosSharingButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Photos && section.EffectivePhotoPage == PhotoWorkspacePage.Sharing);

        NavChatButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Chat);
        NavDownloadsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.DownloadStation);

        NavContainersButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.ContainerManager && !ContainersSubmenuPanel.IsVisible);
        NavContainersListButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.ContainerManager && section.EffectiveContainerPane == ContainerManagerPane.Containers);
        NavContainersImagesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.ContainerManager && section.EffectiveContainerPane == ContainerManagerPane.Images);
        NavContainersNetworksButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.ContainerManager && section.EffectiveContainerPane == ContainerManagerPane.Networks);
        NavContainersProjectsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.ContainerManager && section.EffectiveContainerPane == ContainerManagerPane.Projects);

        NavVirtualMachinesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && !VmsSubmenuPanel.IsVisible);
        NavVmMachinesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && section.EffectiveVmPane == VirtualMachineManagerPane.VirtualMachines);
        NavVmNetworksButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && section.EffectiveVmPane == VirtualMachineManagerPane.Networks);
        NavVmImagesButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && section.EffectiveVmPane == VirtualMachineManagerPane.Images);
        NavVmProtectionButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && section.EffectiveVmPane == VirtualMachineManagerPane.Protection);
        NavVmEventsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.VirtualMachineManager && section.EffectiveVmPane == VirtualMachineManagerPane.Events);

        NavNasSettingsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.NasSettings);
        NavTransfersButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Transfers);
        NavSettingsButton.Classes.Set("active", section.Kind == WorkspaceSectionKind.Settings);
    }

    private void RestorePersistedSidebarGroupStates()
    {
        var services = AppRuntimeServices.Current;
        ApplyGroupExpanded("Files", services.GetSidebarGroupExpanded("Files", defaultExpanded: true));
        ApplyGroupExpanded("Photos", services.GetSidebarGroupExpanded("Photos", defaultExpanded: false));
        ApplyGroupExpanded("Containers", services.GetSidebarGroupExpanded("Containers", defaultExpanded: false));
        ApplyGroupExpanded("VirtualMachines", services.GetSidebarGroupExpanded("VirtualMachines", defaultExpanded: false));
    }

    private void ApplyGroupExpanded(string groupKey, bool expanded)
    {
        var chevronData = MacIcons.Parse(expanded ? MacIcons.ChevronDown : MacIcons.ChevronRight);
        switch (groupKey)
        {
            case "Files":
                FilesSubmenuPanel.IsVisible = expanded;
                FilesGroupChevron.Data = chevronData;
                break;
            case "Photos":
                PhotosSubmenuPanel.IsVisible = expanded;
                PhotosGroupChevron.Data = chevronData;
                break;
            case "Containers":
                ContainersSubmenuPanel.IsVisible = expanded;
                ContainersGroupChevron.Data = chevronData;
                break;
            case "VirtualMachines":
                VmsSubmenuPanel.IsVisible = expanded;
                VmsGroupChevron.Data = chevronData;
                break;
        }
    }

    private void ToggleModuleGroupButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive || sender is not Button { Tag: string groupKey })
        {
            return;
        }

        var next = groupKey switch
        {
            "Files" => !FilesSubmenuPanel.IsVisible,
            "Photos" => !PhotosSubmenuPanel.IsVisible,
            "Containers" => !ContainersSubmenuPanel.IsVisible,
            "VirtualMachines" => !VmsSubmenuPanel.IsVisible,
            _ => false,
        };

        ApplyGroupExpanded(groupKey, next);
        AppRuntimeServices.Current.SetSidebarGroupExpanded(groupKey, next);

        if (AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace is { } workspace)
        {
            HighlightSidebarSelection(workspace.ActiveSection);
        }
    }

    private void NavigateToSection(WorkspaceSection section)
    {
        if (IsModalScrimActive)
        {
            return;
        }

        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null)
        {
            return;
        }

        CloseUnrelatedPreviewWindows(section);
        workspace.ActiveSection = section;
        RenderActiveSection(workspace);
    }

    private void LoginHostView_Connected(object? sender, EventArgs e)
    {
        _showingAddNasLogin = false;
        RefreshShellState();
        AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("ToastConnected"), ToastKind.Success);
    }

    private void LoginHostView_Cancelled(object? sender, EventArgs e)
    {
        if (AppRuntimeServices.Current.SessionCoordinator.ConnectedWorkspaces.Count == 0)
        {
            return;
        }

        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        if (coordinator.ActiveWorkspace is null)
        {
            var firstOnline = coordinator.ConnectedWorkspaces.First();
            coordinator.SelectProfile(firstOnline.SavedProfile.Id);
        }

        _showingAddNasLogin = false;
        RefreshShellState();
    }

    private void ToggleSidebarButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive)
        {
            return;
        }

        _showsSidebar = !_showsSidebar;
        var sidebarColumn = WorkspaceHostGrid.ColumnDefinitions[0];
        if (!_showsSidebar)
        {
            _savedSidebarWidth = sidebarColumn.Width.Value >= MinSidebarWidth ? sidebarColumn.Width.Value : DefaultSidebarWidth;
            sidebarColumn.MinWidth = 0;
            sidebarColumn.Width = new GridLength(0);
            SidebarContainer.IsVisible = false;
        }
        else
        {
            sidebarColumn.MinWidth = MinSidebarWidth;
            sidebarColumn.Width = new GridLength(_savedSidebarWidth);
            SidebarContainer.IsVisible = true;
            MotionTransitions.AnimateDrawerReveal(SidebarContainer, slideX: -14, durationMs: 180);
        }

        UpdateTitlebarContext(AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace);
    }

    private void SidebarNavButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive || sender is not Button { Tag: string tag })
        {
            return;
        }

        NavigateToSection(WorkspaceSection.ParseTag(tag));
    }

    private async void SwitchProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive || sender is not Button { Tag: Guid profileId })
        {
            return;
        }

        DeviceSwitcherButton.Flyout?.Hide();
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        if (coordinator.ActiveWorkspace?.SavedProfile.Id != profileId)
        {
            CloseUnrelatedPreviewWindows(targetSection: null);
        }

        coordinator.SelectProfile(profileId);
        if (coordinator.ActiveWorkspace is null)
        {
            try
            {
                var restored = await coordinator.TryRestoreSessionAsync(profileId);
                if (restored is null)
                {
                    _showingAddNasLogin = true;
                    LoginHostView.SelectProfileForLogin(profileId);
                }
            }
            catch (Exception ex)
            {
                AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
                _showingAddNasLogin = true;
                LoginHostView.SelectProfileForLogin(profileId);
            }
        }

        RefreshShellState();
    }

    private async void MoveProfileUpButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid profileId })
        {
            await AppRuntimeServices.Current.SessionCoordinator.MoveProfileAsync(profileId, -1);
        }
    }

    private async void MoveProfileDownButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid profileId })
        {
            await AppRuntimeServices.Current.SessionCoordinator.MoveProfileAsync(profileId, 1);
        }
    }

    private async void RenameProfileFromFlyoutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid profileId })
        {
            return;
        }

        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var profile = coordinator.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            return;
        }

        DeviceSwitcherButton.Flyout?.Hide();
        var newName = await DialogHelper.ShowTextInputAsync(
            this,
            LocalizationService.Current.GetString("ShellRenameNasDialogTitle"),
            LocalizationService.Current.GetString("ShellRenameNasDialogPrompt"),
            initialValue: profile.DisplayName,
            confirmLabel: LocalizationService.Current.GetString("ActionSave"));
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, profile.DisplayName, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await coordinator.RenameProfileAsync(profileId, newName);
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("SettingsConnectionRenamedToast"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void DisconnectProfileFromFlyoutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid profileId })
        {
            return;
        }

        DeviceSwitcherButton.Flyout?.Hide();
        await ConfirmAndDisconnectProfileAsync(profileId);
    }

    private void AddNasFromFlyoutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive)
        {
            return;
        }

        CloseUnrelatedPreviewWindows(targetSection: null);
        DeviceSwitcherButton.Flyout?.Hide();
        _showingAddNasLogin = true;
        WorkspaceHostGrid.IsVisible = false;
        ToggleSidebarButton.IsVisible = false;
        LoginHostView.IsVisible = true;
        LoginHostView.RefreshProfiles();
        LoginHostView.StartNewProfile();
        UpdateTitlebarContext(workspace: null);
    }

    private async void LogoutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (IsModalScrimActive)
        {
            return;
        }

        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null)
        {
            return;
        }

        await ConfirmAndDisconnectProfileAsync(workspace.SavedProfile.Id);
    }

    private async Task ConfirmAndDisconnectProfileAsync(Guid profileId)
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var workspace = coordinator.GetWorkspace(profileId);
        if (workspace is null)
        {
            return;
        }

        var activeTransfers = AppRuntimeServices.Current.TransferCenter.TotalActiveCount;
        var profileActiveTransfers = AppRuntimeServices.Current.TransferCenter.GetActiveCountForProfile(profileId);
        var message = profileActiveTransfers > 0 || activeTransfers > 0
            ? LocalizationService.Current.Format(
                "LogoutConfirmActiveTransfersMessage",
                workspace.SavedProfile.DisplayName,
                Math.Max(profileActiveTransfers, activeTransfers))
            : LocalizationService.Current.Format("LogoutConfirmMessage", workspace.SavedProfile.DisplayName);

        var confirmed = await DialogHelper.ShowConfirmAsync(
            this,
            LocalizationService.Current.GetString("LogoutConfirmTitle"),
            message,
            LocalizationService.Current.GetString("ActionSignOut"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await coordinator.DisconnectProfileAsync(profileId, logoutRemote: true);
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Warning);
        }

        EvictCachedViewsForProfile(profileId);
        RefreshShellState();
    }

    private static string FormatRouteLabel(ConnectionRoute route) => route switch
    {
        ConnectionRoute.Local => LocalizationService.Current.GetString("RouteLocal"),
        ConnectionRoute.External => LocalizationService.Current.GetString("RouteExternal"),
        _ => LocalizationService.Current.GetString("RouteQuickConnect"),
    };

    private sealed class ModalScrimLease(MainWindow owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.ReleaseModalScrim();
            }
        }
    }
}
