using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Appearance;
using LanStash.Application.Session;
using LanStash.Domain;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.App.Features.Auth;

public sealed record SavedProfileRow(
    NasProfile Profile,
    bool IsConnected,
    bool CanMoveUp,
    bool CanMoveDown)
{
    public Guid ProfileId => Profile.Id;
    public string DisplayName => Profile.DisplayName;
    public string Host => Profile.Host;
    public bool IsOffline => !IsConnected;
}

public sealed partial class LoginView : UserControl
{
    private readonly ObservableCollection<SavedProfileRow> _profiles = [];
    private Guid? _editingProfileId;
    private Guid? _connectingProfileId;
    private int _selectionLoadVersion;
    private bool _isConnecting;
    private bool _isExternalConnecting;
    private bool _syncingSelectors;
    private CancellationTokenSource? _connectCts;
    private bool _ownsConnectCts;

    public event EventHandler? Connected;
    public event EventHandler? Cancelled;

    public LoginView()
    {
        InitializeComponent();
        SavedProfilesList.ItemsSource = _profiles;
        PortBox.Text = NasProfile.DefaultHttpsPort.ToString();

        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        Loaded += LoginView_Loaded;
        KeyDown += LoginView_KeyDown;
    }

    private void OnAttachedToVisualTree(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        AppRuntimeServices.Current.SessionCoordinator.ConnectionProgressChanged += OnConnectionProgressChanged;
        AppRuntimeServices.Current.AppearanceStore.Changed += OnAppearanceChanged;
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        SyncQuickControls();
    }

    private void OnDetachedFromVisualTree(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        AppRuntimeServices.Current.SessionCoordinator.ConnectionProgressChanged -= OnConnectionProgressChanged;
        AppRuntimeServices.Current.AppearanceStore.Changed -= OnAppearanceChanged;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
        CancelAndDisposeOwnedConnectCts();
    }

    private void CancelAndDisposeOwnedConnectCts()
    {
        var previous = _connectCts;
        var owned = _ownsConnectCts;
        _connectCts = null;
        _ownsConnectCts = false;
        if (previous is null)
        {
            return;
        }

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (owned)
        {
            previous.Dispose();
        }
    }

    private void OnAppearanceChanged(object? sender, AppearancePreferences e) =>
        Dispatcher.UIThread.Post(SyncQuickControls);

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(SyncQuickControls);

    private void OnConnectionProgressChanged(object? sender, ConnectionProgressEventArgs e)
    {
        // ConnectionProgressChanged 可能在 ConfigureAwait(false) 后的后台线程触发，
        // 严禁在 Dispatcher.UIThread.Post 之前读取 ConnectingOverlay.IsVisible 等 Avalonia UI 属性，
        // 否则启动自动登录期间会抛出 InvalidOperationException 跨线程访问异常。
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isConnecting && !_isExternalConnecting && !ConnectingOverlay.IsVisible)
            {
                return;
            }

            if (_connectingProfileId is { } targetId && e.ProfileId != targetId)
            {
                return;
            }

            ApplyConnectionStage(e.Stage);
        });
    }

    private async void LoginView_Loaded(object? sender, RoutedEventArgs e)
    {
        SyncQuickControls();
        RefreshProfiles();
        if (_profiles.Count > 0 && SavedProfilesList.SelectedItem is null && _editingProfileId is null)
        {
            SavedProfilesList.SelectedIndex = 0;
            await LoadSavedPasswordSafelyAsync(_profiles[0].ProfileId, ++_selectionLoadVersion);
        }
    }

    private void LoginView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        if (ConnectingOverlay.IsVisible)
        {
            e.Handled = true;
            _connectCts?.Cancel();
            return;
        }

        if (BackToWorkspaceButton.IsVisible)
        {
            e.Handled = true;
            Cancelled?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RefreshProfiles()
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var selectedId = (SavedProfilesList.SelectedItem as SavedProfileRow)?.ProfileId ?? _editingProfileId;

        _profiles.Clear();
        var list = coordinator.Profiles;
        for (var i = 0; i < list.Count; i++)
        {
            var profile = list[i];
            _profiles.Add(new SavedProfileRow(
                profile,
                IsConnected: coordinator.IsProfileConnected(profile.Id),
                CanMoveUp: i > 0,
                CanMoveDown: i < list.Count - 1));
        }

        if (selectedId is { } id)
        {
            var match = _profiles.FirstOrDefault(r => r.ProfileId == id);
            if (match is not null)
            {
                SavedProfilesList.SelectedItem = match;
            }
        }

        BackToWorkspaceButton.IsVisible = coordinator.ConnectedWorkspaces.Count > 0;
        DeleteProfileButton.IsEnabled = SavedProfilesList.SelectedItem is SavedProfileRow;
    }

    public void SelectProfileForLogin(Guid profileId)
    {
        RefreshProfiles();
        var match = _profiles.FirstOrDefault(r => r.ProfileId == profileId);
        if (match is not null)
        {
            SavedProfilesList.SelectedItem = match;
        }
    }

    public void StartNewProfile()
    {
        Interlocked.Increment(ref _selectionLoadVersion);
        SavedProfilesList.SelectedItem = null;
        _editingProfileId = null;
        DisplayNameBox.Text = string.Empty;
        HostBox.Text = string.Empty;
        PortBox.Text = NasProfile.DefaultHttpsPort.ToString();
        AccountBox.Text = string.Empty;
        PasswordBox.Text = string.Empty;
        OtpBox.Text = string.Empty;
        OtpPanel.IsVisible = false;
        RememberPasswordCheck.IsChecked = true;
        AutoLoginCheck.IsChecked = false;
        RememberDeviceCheck.IsChecked = false;
        StatusBanner.IsVisible = false;
        DeleteProfileButton.IsEnabled = false;
        BackToWorkspaceButton.IsVisible = AppRuntimeServices.Current.SessionCoordinator.ConnectedWorkspaces.Count > 0;
    }

    private void SyncQuickControls()
    {
        _syncingSelectors = true;
        try
        {
            LoginLanguageCombo.SelectedIndex = LocalizationService.Current.Selection switch
            {
                AppLanguageSelection.English => 1,
                AppLanguageSelection.SimplifiedChinese => 2,
                _ => 0,
            };

            var mode = AppRuntimeServices.Current.AppearanceStore.Current.Mode;
            var (iconData, tooltipKey) = mode switch
            {
                MacAppearanceMode.Fog => (MacIcons.Sun, "AppearanceModeFog.Content"),
                MacAppearanceMode.Ink => (MacIcons.Moon, "AppearanceModeInk.Content"),
                _ => (MacIcons.Monitor, "AppearanceModeSystem.Content"),
            };
            LoginThemeToggleIcon.Data = MacIcons.Parse(iconData);
            ToolTip.SetTip(LoginThemeToggleButton, LocalizationService.Current.GetString(tooltipKey));
        }
        finally
        {
            _syncingSelectors = false;
        }
    }

    private void LoginLanguageCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelectors || LoginLanguageCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var selection = item.Tag?.ToString() switch
        {
            "English" => AppLanguageSelection.English,
            "SimplifiedChinese" => AppLanguageSelection.SimplifiedChinese,
            _ => AppLanguageSelection.System,
        };
        LocalizationService.Current.SetSelection(selection);
    }

    private void LoginThemeToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        var current = AppRuntimeServices.Current.AppearanceStore.Current.Mode;
        var next = current switch
        {
            MacAppearanceMode.System => MacAppearanceMode.Fog,
            MacAppearanceMode.Fog => MacAppearanceMode.Ink,
            _ => MacAppearanceMode.System,
        };
        AppRuntimeServices.Current.AppearanceStore.SetMode(next);
        SyncQuickControls();
    }

    private void BackToWorkspaceButton_Click(object? sender, RoutedEventArgs e) =>
        Cancelled?.Invoke(this, EventArgs.Empty);

    private async void SavedProfilesList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var loadVersion = Interlocked.Increment(ref _selectionLoadVersion);
        if (SavedProfilesList.SelectedItem is not SavedProfileRow row)
        {
            DeleteProfileButton.IsEnabled = false;
            return;
        }

        var profile = row.Profile;
        _editingProfileId = profile.Id;
        DisplayNameBox.Text = profile.DisplayName;
        HostBox.Text = profile.Host;
        PortBox.Text = profile.EffectivePort.ToString();
        AccountBox.Text = profile.UsernameHint ?? string.Empty;
        PasswordBox.Text = string.Empty;
        OtpBox.Text = string.Empty;
        OtpPanel.IsVisible = false;
        RememberDeviceCheck.IsChecked = profile.RememberDeviceEnabled;
        AutoLoginCheck.IsChecked = profile.AutoLoginEnabled;
        if (profile.AutoLoginEnabled)
        {
            RememberPasswordCheck.IsChecked = true;
        }

        DeleteProfileButton.IsEnabled = true;
        StatusBanner.IsVisible = false;

        await LoadSavedPasswordSafelyAsync(profile.Id, loadVersion);
    }

    private async Task LoadSavedPasswordSafelyAsync(Guid profileId, int expectedVersion)
    {
        var saved = await AppRuntimeServices.Current.SessionCoordinator.LoadSavedPasswordAsync(profileId);
        // 严格比对版本序号与当前编辑设备，避免快速切换列表项引发密码串填。
        if (Volatile.Read(ref _selectionLoadVersion) != expectedVersion || _editingProfileId != profileId)
        {
            return;
        }

        PasswordBox.Text = saved ?? string.Empty;
    }

    private async void SavedProfilesList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SavedProfilesList.SelectedItem is SavedProfileRow row)
        {
            await QuickConnectSavedProfileAsync(row.ProfileId);
        }
    }

    private async void ProfileContextConnect_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid profileId })
        {
            await QuickConnectSavedProfileAsync(profileId);
        }
    }

    private async void ProfileContextMoveUp_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid profileId })
        {
            await AppRuntimeServices.Current.SessionCoordinator.MoveProfileAsync(profileId, -1);
            RefreshProfiles();
        }
    }

    private async void ProfileContextMoveDown_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid profileId })
        {
            await AppRuntimeServices.Current.SessionCoordinator.MoveProfileAsync(profileId, 1);
            RefreshProfiles();
        }
    }

    private async void ProfileContextDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid profileId })
        {
            await ConfirmAndDeleteProfileAsync(profileId);
        }
    }

    private async Task QuickConnectSavedProfileAsync(Guid profileId)
    {
        if (_isConnecting)
        {
            return;
        }

        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var profile = coordinator.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            return;
        }

        // 若该 NAS 已在线，直接切换回工作区。
        if (coordinator.IsProfileConnected(profileId))
        {
            coordinator.SelectProfile(profileId);
            Connected?.Invoke(this, EventArgs.Empty);
            return;
        }

        SelectProfileForLogin(profileId);
        var savedPassword = await coordinator.LoadSavedPasswordAsync(profileId);
        if (!string.IsNullOrWhiteSpace(profile.UsernameHint) && !string.IsNullOrEmpty(savedPassword))
        {
            await ExecuteConnectAsync(profile, profile.UsernameHint, savedPassword, otpCode: null);
        }
        else
        {
            PasswordBox.Focus();
        }
    }

    private void AutoLoginCheck_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (AutoLoginCheck.IsChecked == true)
        {
            RememberPasswordCheck.IsChecked = true;
        }
    }

    private void RememberPasswordCheck_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (RememberPasswordCheck.IsChecked != true)
        {
            AutoLoginCheck.IsChecked = false;
        }
    }

    private void NewProfileButton_Click(object? sender, RoutedEventArgs e) => StartNewProfile();

    private async void DeleteProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (SavedProfilesList.SelectedItem is SavedProfileRow row)
        {
            await ConfirmAndDeleteProfileAsync(row.ProfileId);
        }
    }

    private async Task ConfirmAndDeleteProfileAsync(Guid profileId)
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var profile = coordinator.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("LoginDeleteConfirmTitle"),
            LocalizationService.Current.Format("LoginDeleteConfirmMessage", profile.DisplayName),
            LocalizationService.Current.GetString("ActionDelete"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);

        if (confirmed)
        {
            await coordinator.RemoveProfileAsync(profile.Id);
            RefreshProfiles();
            StartNewProfile();
        }
    }

    private async void ConnectButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isConnecting)
        {
            return;
        }

        if (!TryBuildProfile(out var profile, out var validationMessage))
        {
            ShowStatus(validationMessage);
            return;
        }

        var account = (AccountBox.Text ?? string.Empty).Trim();
        var password = PasswordBox.Text ?? string.Empty;
        if (string.IsNullOrEmpty(account) || string.IsNullOrEmpty(password))
        {
            ShowStatus(LocalizationService.Current.GetString("LoginCredentialsRequired"));
            return;
        }

        await ExecuteConnectAsync(profile!, account, password, OtpBox.Text);
    }

    private void SubmitField_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ConnectButton_Click(sender, new RoutedEventArgs());
        }
    }

    private void CancelConnectButton_Click(object? sender, RoutedEventArgs e)
    {
        _connectCts?.Cancel();
    }

    public void SetExternalConnectingOverlay(bool visible, string? targetName = null, CancellationTokenSource? externalCts = null, Guid? targetProfileId = null)
    {
        if (visible)
        {
            CancelAndDisposeOwnedConnectCts();
            _connectCts = externalCts;
            _ownsConnectCts = false;
            _isExternalConnecting = true;
            _connectingProfileId = targetProfileId;
            ConnectButton.IsEnabled = false;
            SetConnectingOverlay(true, targetName, LocalizationService.Current.GetString("LoginConnectingStatus"));
        }
        else
        {
            if (ReferenceEquals(_connectCts, externalCts) || externalCts is null)
            {
                if (_ownsConnectCts)
                {
                    CancelAndDisposeOwnedConnectCts();
                }
                else
                {
                    _connectCts = null;
                }
            }

            _isExternalConnecting = false;
            if (!_isConnecting)
            {
                _connectingProfileId = null;
            }

            ConnectButton.IsEnabled = true;
            SetConnectingOverlay(false);
        }
    }

    private async Task ExecuteConnectAsync(NasProfile profile, string account, string password, string? otpCode)
    {
        _isConnecting = true;
        _connectingProfileId = profile.Id;
        CancelAndDisposeOwnedConnectCts();
        var currentCts = new CancellationTokenSource();
        _connectCts = currentCts;
        _ownsConnectCts = true;
        var ct = currentCts.Token;
        ConnectButton.IsEnabled = false;
        StatusBanner.IsVisible = false;
        SetConnectingOverlay(true, profile.DisplayName, LocalizationService.Current.GetString("LoginConnectingStatus"));

        var progress = new Progress<ConnectionProgressStage>(ApplyConnectionStage);

        try
        {
            await AppRuntimeServices.Current.SessionCoordinator.ConnectAsync(
                profile,
                account,
                password,
                otpCode,
                RememberPasswordCheck.IsChecked == true,
                AutoLoginCheck.IsChecked == true,
                RememberDeviceCheck.IsChecked == true,
                progress,
                ct);

            // 一次性验证码仅驻留内存，连接后立即清空。
            OtpBox.Text = string.Empty;
            SetConnectingOverlay(false);
            Connected?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            SetConnectingOverlay(false);
            ShowStatus(LocalizationService.Current.GetString("ErrorCancelled"));
        }
        catch (CertificateTrustRequiredException certEx)
        {
            SetConnectingOverlay(false);
            var trusted = TopLevel.GetTopLevel(this) is Window owner &&
                          await DialogHelper.ShowCertificateReviewAsync(owner, certEx.Prompt);
            if (trusted)
            {
                AppRuntimeServices.Current.SessionCoordinator.TrustCertificate(certEx.Prompt);
                var pinnedProfile = profile.WithPinnedCertificate(certEx.Prompt.PresentedSha256);
                _isConnecting = false;
                ConnectButton.IsEnabled = true;
                await ExecuteConnectAsync(pinnedProfile, account, password, otpCode);
                return;
            }

            ShowStatus(LocalizationService.Current.GetString("CertificateReviewRejected"));
        }
        catch (AppErrorException appEx) when (appEx.Category == AppErrorCategory.OtpRequired)
        {
            SetConnectingOverlay(false);
            OtpPanel.IsVisible = true;
            ShowStatus(LocalizationService.Current.GetErrorMessage(appEx));
            OtpBox.Focus();
        }
        catch (Exception ex)
        {
            SetConnectingOverlay(false);
            ShowStatus(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            if (ReferenceEquals(_connectCts, currentCts))
            {
                _connectCts = null;
                _ownsConnectCts = false;
            }

            currentCts.Dispose();
            _isConnecting = false;
            _connectingProfileId = null;
            ConnectButton.IsEnabled = true;
            SetConnectingOverlay(false);
        }
    }

    private void ApplyConnectionStage(ConnectionProgressStage stage)
    {
        var (labelKey, stepNumber) = stage switch
        {
            ConnectionProgressStage.ResolvingQuickConnect => ("LoginStageResolvingQuickConnect", 1),
            ConnectionProgressStage.ProbingLan => ("LoginStageProbingLan", 2),
            ConnectionProgressStage.CheckingCertificate => ("LoginStageCheckingCertificate", 3),
            ConnectionProgressStage.DiscoveringCapabilities => ("LoginStageDiscoveringCapabilities", 4),
            ConnectionProgressStage.Authenticating => ("LoginStageAuthenticating", 5),
            ConnectionProgressStage.LoadingPrivileges => ("LoginStageLoadingPrivileges", 6),
            _ => ("LoginConnectingStatus", 1),
        };

        ConnectingOverlaySubtitle.Text = LocalizationService.Current.GetString(labelKey);
        ConnectingOverlayStepText.Text = LocalizationService.Current.Format("LoginStageProgressStep", stepNumber, 6);
    }

    private void SetConnectingOverlay(bool visible, string? targetName = null, string? subtitle = null)
    {
        if (visible)
        {
            ConnectingOverlayTitle.Text = !string.IsNullOrWhiteSpace(targetName)
                ? LocalizationService.Current.Format("LoginConnectingDeviceTitle", targetName)
                : LocalizationService.Current.GetString("LoginConnectingStatus");
            ConnectingOverlaySubtitle.Text = subtitle ?? LocalizationService.Current.GetString("LoginConnectingStatus");
            ConnectingOverlayStepText.Text = string.Empty;
            ConnectingOverlay.IsVisible = true;
        }
        else
        {
            ConnectingOverlay.IsVisible = false;
        }
    }

    private bool TryBuildProfile(out NasProfile? profile, out string errorMessage)
    {
        profile = null;
        errorMessage = string.Empty;

        int? fallbackPort = int.TryParse((PortBox.Text ?? string.Empty).Trim(), out var parsedPort) ? parsedPort : null;

        try
        {
            var parsed = NasAddressParser.Parse(HostBox.Text ?? string.Empty, fallbackPort);
            var displayName = string.IsNullOrWhiteSpace(DisplayNameBox.Text) ? parsed.Host : DisplayNameBox.Text.Trim();
            var existing = _editingProfileId is { } id
                ? AppRuntimeServices.Current.SessionCoordinator.Profiles.FirstOrDefault(p => p.Id == id)
                : null;
            profile = new NasProfile(
                existing?.Id ?? Guid.NewGuid(),
                displayName,
                parsed.Host,
                parsed.Port,
                parsed.PortOverride,
                (AccountBox.Text ?? string.Empty).Trim(),
                existing?.PinnedCertificateSha256,
                existing?.LastDsmBuild,
                AutoLoginCheck.IsChecked == true,
                RememberDeviceCheck.IsChecked == true);
            return true;
        }
        catch (NasProfileValidationException ex)
        {
            errorMessage = ex.Reason switch
            {
                NasProfileValidationError.EmptyDisplayName => LocalizationService.Current.GetString("ValidationEmptyDisplayName"),
                NasProfileValidationError.InvalidHost => LocalizationService.Current.GetString("ValidationInvalidHost"),
                NasProfileValidationError.InvalidPort => LocalizationService.Current.GetString("ValidationInvalidPort"),
                _ => LocalizationService.Current.GetString("ErrorInvalidRequest"),
            };
            return false;
        }
    }

    private void ShowStatus(string message)
    {
        StatusMessageText.Text = message;
        StatusBanner.IsVisible = true;
    }
}
