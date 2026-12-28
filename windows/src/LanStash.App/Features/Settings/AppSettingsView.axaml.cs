using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.App.Theme;
using LanStash.Application.Appearance;
using LanStash.Application.Session;
using LanStash.Domain;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Storage;
using LanStash.Infrastructure.Features.Auth;

namespace LanStash.App.Features.Settings;

/// <summary>
/// 已保存 NAS 连接列表行展示模型。
/// </summary>
public sealed record SavedConnectionRowItem(
    Guid ProfileId,
    string DisplayName,
    string EndpointSummary,
    string RouteBadge,
    string StatusText,
    bool IsActive,
    bool IsConnected,
    bool IsLast = false)
{
    public bool IsOffline => !IsConnected;
    public bool IsConnectedNotActive => IsConnected && !IsActive;
    public bool HasRouteBadge => !string.IsNullOrEmpty(RouteBadge);
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// Windows 共享文件夹网络驱动器映射行模型。
/// </summary>
public sealed class ShareMountRowItem
{
    public string ShareName { get; init; } = string.Empty;
    public string Host { get; init; } = string.Empty;
    public string? MountedDriveLetter { get; init; }
    public bool IsLast { get; init; }
    public bool IsMounted => !string.IsNullOrEmpty(MountedDriveLetter);
    public bool CanMount => !IsMounted;
    public string TargetSummary => IsMounted
        ? $"{MountedDriveLetter}  →  \\\\{Host}\\{ShareName}"
        : $"\\\\{Host}\\{ShareName}";
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// 已挂载本地盘符行展示模型。
/// </summary>
public sealed record MountedDriveRowItem(
    string DriveLetter,
    string RemotePath,
    bool IsLast = false)
{
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// Cloud Files 同步文件夹映射行展示模型。
/// </summary>
public sealed record CloudMappingRowItem(
    Guid Id,
    string RemoteFolderPath,
    string LocalSyncRootPath,
    bool AllowEditing,
    bool AllowDeletion,
    bool IsLast = false)
{
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// 受信任自签名证书行展示模型。
/// </summary>
public sealed record TrustedCertRowItem(
    string HostPortKey,
    string FingerprintSha256,
    string FormattedFingerprint,
    bool IsLast = false)
{
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// 侧边栏功能入口开关行展示模型。
/// </summary>
public sealed record FeatureToggleRowItem(
    string ModuleKey,
    string Title,
    string StatusSubtitle,
    bool IsPermitted,
    bool IsEnabled,
    bool IsLast = false)
{
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

/// <summary>
/// 快捷键速查行展示模型。
/// </summary>
public sealed record ShortcutRowItem(string Keys, string Description, bool IsLast = false)
{
    public Thickness RowBorderThickness => IsLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}

public sealed partial class AppSettingsView : UserControl, ISectionNavigable
{
    private bool _isInitializing;
    private string _activeCategory = "General";

    private readonly ObservableCollection<SavedConnectionRowItem> _savedProfiles = [];
    private readonly ObservableCollection<MountedDriveRowItem> _mountedDrives = [];
    private readonly ObservableCollection<ShareMountRowItem> _shareRows = [];
    private readonly ObservableCollection<CloudMappingRowItem> _cloudMappings = [];
    private readonly ObservableCollection<TrustedCertRowItem> _trustedCerts = [];
    private readonly ObservableCollection<FeatureToggleRowItem> _featureRows = [];
    private readonly ObservableCollection<ShortcutRowItem> _shortcuts = [];

    public AppSettingsView()
    {
        InitializeComponent();
        SavedProfilesList.ItemsSource = _savedProfiles;
        MountedDrivesList.ItemsSource = _mountedDrives;
        DriveSharesList.ItemsSource = _shareRows;
        CloudMappingsList.ItemsSource = _cloudMappings;
        TrustedCertsList.ItemsSource = _trustedCerts;
        FeatureTogglesList.ItemsSource = _featureRows;
        ShortcutsList.ItemsSource = _shortcuts;

        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public void NavigateToSection(WorkspaceSection section) => SyncFromStores();

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        AppRuntimeServices.Current.AppearanceStore.Changed += OnAppearanceChanged;
        AppRuntimeServices.Current.SessionCoordinator.StateChanged += OnSessionStateChanged;
        SyncFromStores();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
        AppRuntimeServices.Current.AppearanceStore.Changed -= OnAppearanceChanged;
        AppRuntimeServices.Current.SessionCoordinator.StateChanged -= OnSessionStateChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(SyncFromStores);

    private void OnAppearanceChanged(object? sender, AppearancePreferences e) =>
        Dispatcher.UIThread.Post(SyncAppearanceControls);

    private void OnSessionStateChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            SyncConnectionSection();
            SyncFeatureToggles();
        });

    private void SyncFromStores()
    {
        _isInitializing = true;
        try
        {
            var services = AppRuntimeServices.Current;

            LanguageCombo.SelectedIndex = LocalizationService.Current.Selection switch
            {
                AppLanguageSelection.English => 1,
                AppLanguageSelection.SimplifiedChinese => 2,
                _ => 0,
            };

            CloseToTrayToggle.IsChecked = services.CloseToTrayEnabled;
            DefaultDownloadDirText.Text = services.GetEffectiveDownloadDirectory();

            ChunkSizeCombo.SelectedIndex = Array.IndexOf(
                AppRuntimeServices.AllowedDownloadChunkSizesMb,
                services.DownloadChunkSizeMb);
            if (ChunkSizeCombo.SelectedIndex < 0)
            {
                ChunkSizeCombo.SelectedIndex = 2; // 16 MB
            }

            SyncConnectionSection();
            SyncAppearanceControls();
            SyncFeatureToggles();
            SyncStorageSizes();
            SyncCloudDriveSection();
            SyncShortcutsAndAbout();
        }
        finally
        {
            _isInitializing = false;
        }

        if (_activeCategory == "Security")
        {
            _ = LoadTrustedCertificatesAsync();
        }
        else if (_activeCategory == "Mounts" && CloudDriveToggle.IsChecked == true)
        {
            _ = LoadShareMountsAsync();
        }
    }

    private void SyncConnectionSection()
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var l10n = LocalizationService.Current;
        var workspace = coordinator.ActiveWorkspace;

        ConnectionEmptyNotice.IsVisible = workspace is null;
        ConnectionDetailsPanel.IsVisible = workspace is not null;
        if (workspace is not null)
        {
            RenameNasInputBox.Text = workspace.SavedProfile.DisplayName;
            ConnectionEndpointText.Text = $"https://{workspace.ActiveConnectionProfile.Host}:{workspace.ActiveConnectionProfile.EffectivePort}";
            ConnectionRouteText.Text = FormatRouteLabel(workspace.Route, l10n);
            ConnectionAccountText.Text = workspace.SavedProfile.UsernameHint ?? "—";
            ConnectionTrusted2faText.Text = l10n.GetString(
                workspace.SavedProfile.RememberDeviceEnabled
                    ? "SettingsTrusted2faEnabled"
                    : "SettingsTrusted2faNotSet");
        }

        // 同步全部已保存 NAS 配置列表（展示名称、地址与端口、当前路由及在线状态）
        _savedProfiles.Clear();
        var profiles = coordinator.Profiles;
        SavedProfilesCountText.Text = profiles.Count > 0
            ? l10n.Format("SettingsSavedProfileCount", profiles.Count)
            : string.Empty;
        SavedProfilesEmptyRow.IsVisible = profiles.Count == 0;

        for (var i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            var connected = coordinator.GetWorkspace(profile.Id);
            var isConnected = connected is not null;
            var isActive = workspace is not null && profile.Id == workspace.SavedProfile.Id;

            var hostEndpoint = profile.IsQuickConnectCandidate
                ? profile.Host
                : $"{profile.Host}:{profile.EffectivePort}";
            var endpointSummary = string.IsNullOrWhiteSpace(profile.UsernameHint)
                ? hostEndpoint
                : $"{hostEndpoint} · {profile.UsernameHint}";

            var routeBadge = connected is not null ? FormatRouteLabel(connected.Route, l10n) : string.Empty;
            var statusText = isActive
                ? l10n.GetString("SettingsSavedProfileActiveBadge")
                : isConnected
                    ? l10n.GetString("SidebarConnectedLabel.Text")
                    : l10n.GetString("LoginDeviceOfflineTooltip");

            _savedProfiles.Add(new SavedConnectionRowItem(
                ProfileId: profile.Id,
                DisplayName: profile.DisplayName,
                EndpointSummary: endpointSummary,
                RouteBadge: routeBadge,
                StatusText: statusText,
                IsActive: isActive,
                IsConnected: isConnected,
                IsLast: i == profiles.Count - 1));
        }
    }

    private static string FormatRouteLabel(ConnectionRoute route, LocalizationService l10n) => route switch
    {
        ConnectionRoute.Local => l10n.GetString("RouteLocal"),
        ConnectionRoute.External => l10n.GetString("RouteExternal"),
        _ => l10n.GetString("RouteQuickConnect"),
    };

    private void SyncAppearanceControls()
    {
        var wasInit = _isInitializing;
        _isInitializing = true;
        try
        {
            var prefs = AppRuntimeServices.Current.AppearanceStore.Current;
            ThemeModeSystemBtn.Classes.Set("active", prefs.Mode == MacAppearanceMode.System);
            ThemeModeFogBtn.Classes.Set("active", prefs.Mode == MacAppearanceMode.Fog);
            ThemeModeInkBtn.Classes.Set("active", prefs.Mode == MacAppearanceMode.Ink);

            // 根据选定的外观模式明确计算有效深浅色，彻底修复切换 Fog/Ink 时 ActualThemeVariant 尚未刷新的滑块错位问题。
            var effectiveDark = ResolveEffectiveIsDark(prefs.Mode);
            var transparencyPercent = Math.Round(prefs.GetTransparency(effectiveDark) * 100.0);
            TransparencySlider.Value = transparencyPercent;
            TransparencyPercentText.Text = $"{transparencyPercent:0}%";

            var reducesTransparency = MacAppearanceColors.IsSystemReducedTransparency();
            TransparencySlider.IsEnabled = !reducesTransparency;
            ReducedTransparencyNotice.IsVisible = reducesTransparency;
        }
        finally
        {
            _isInitializing = wasInit;
        }
    }

    private bool ResolveEffectiveIsDark(MacAppearanceMode mode) => mode switch
    {
        MacAppearanceMode.Fog => false,
        MacAppearanceMode.Ink => true,
        _ => ActualThemeVariant == ThemeVariant.Dark,
    };

    private void SyncFeatureToggles()
    {
        var wasInit = _isInitializing;
        _isInitializing = true;
        try
        {
            _featureRows.Clear();
            var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
            var services = AppRuntimeServices.Current;
            var l10n = LocalizationService.Current;

            var caps = workspace?.Capabilities ?? CapabilitySet.Empty;
            var priv = workspace?.Privileges ?? DesktopAppPrivileges.None;
            var hasWorkspace = workspace is not null;

            (string Key, string TitleKey, bool Permitted)[] definitions =
            [
                ("Files", "SidebarFilesLabel.Text", hasWorkspace),
                ("Photos", "SidebarPhotosLabel.Text", DsmAuthRepository.IsPhotosAvailable(caps)),
                ("Chat", "SidebarChatLabel.Text", priv.Chat || caps["SYNO.Chat.Channel"] is not null),
                ("Downloads", "SidebarDownloadsLabel.Text", priv.DownloadStation || caps["SYNO.DownloadStation.Task"] is not null),
                ("Containers", "SidebarContainersLabel.Text", priv.ContainerManager || caps["SYNO.Docker.Container"] is not null),
                ("VirtualMachines", "SidebarVmLabel.Text", priv.VirtualMachineManager || caps["SYNO.Virtualization.API.Guest"] is not null),
                ("NasAdmin", "SidebarNasAdminLabel.Text", priv.AdminCenter || priv.IsAdmin),
            ];

            for (var i = 0; i < definitions.Length; i++)
            {
                var (key, titleKey, permitted) = definitions[i];
                var statusKey = !hasWorkspace
                    ? "SettingsFeatureRequiresLogin"
                    : permitted
                        ? "SettingsFeatureAvailable"
                        : "SettingsFeatureUnavailable";
                _featureRows.Add(new FeatureToggleRowItem(
                    ModuleKey: key,
                    Title: l10n.GetString(titleKey),
                    StatusSubtitle: l10n.GetString(statusKey),
                    IsPermitted: hasWorkspace && permitted,
                    IsEnabled: services.IsModuleEnabled(key),
                    IsLast: i == definitions.Length - 1));
            }
        }
        finally
        {
            _isInitializing = wasInit;
        }
    }

    private void SyncStorageSizes()
    {
        var cacheBytes = AppPaths.GetPreviewCacheSizeBytes(AppRuntimeServices.Current.AppDataDirectory);
        var totalBytes = AppRuntimeServices.Current.GetTotalAppDataSizeBytes();
        PreviewCacheSizeText.Text = DisplayFormatters.FormatBytes(cacheBytes);
        TotalAppDataSizeText.Text = DisplayFormatters.FormatBytes(totalBytes);
    }

    private void SyncCloudDriveSection()
    {
        var wasInit = _isInitializing;
        _isInitializing = true;
        try
        {
            var config = AppRuntimeServices.Current.CloudDrive.Current;
            CloudDriveToggle.IsChecked = config.FeatureEnabled;
            CloudMappingsPanel.IsVisible = config.FeatureEnabled;
            DriveMountPanel.IsVisible = config.FeatureEnabled;

            _cloudMappings.Clear();
            var mappings = config.Mappings;
            for (var i = 0; i < mappings.Count; i++)
            {
                var mapping = mappings[i];
                _cloudMappings.Add(new CloudMappingRowItem(
                    Id: mapping.Id,
                    RemoteFolderPath: mapping.RemoteFolderPath,
                    LocalSyncRootPath: mapping.LocalSyncRootPath,
                    AllowEditing: mapping.AllowEditing,
                    AllowDeletion: mapping.AllowDeletion,
                    IsLast: i == mappings.Count - 1));
            }

            CloudMappingsEmptyRow.IsVisible = _cloudMappings.Count == 0;
            RefreshAvailableDriveLetters();
        }
        finally
        {
            _isInitializing = wasInit;
        }
    }

    private void RefreshAvailableDriveLetters()
    {
        var previous = DriveLetterCombo.SelectedItem as string;
        var letters = WindowsNetworkDriveService.GetAvailableDriveLetters().ToList();
        DriveLetterCombo.ItemsSource = letters;
        if (letters.Count == 0)
        {
            DriveLetterCombo.SelectedIndex = -1;
            return;
        }

        if (!string.IsNullOrEmpty(previous) && letters.Contains(previous))
        {
            DriveLetterCombo.SelectedItem = previous;
        }
        else
        {
            DriveLetterCombo.SelectedIndex = 0;
        }
    }

    private void SyncShortcutsAndAbout()
    {
        var l10n = LocalizationService.Current;
        (string Keys, string DescKey)[] items =
        [
            ("Ctrl + B", "ShortcutToggleSidebar"),
            ("Ctrl + ,", "ShortcutOpenSettings"),
            ("Ctrl + Shift + T", "ShortcutOpenTransfers"),
            ("Ctrl + F", "ShortcutFocusSearch"),
            ("Space", "ShortcutQuickPreview"),
            ("F2", "ShortcutRenameItem"),
            ("Ctrl + C / X / V", "ShortcutClipboardOps"),
            ("Alt + Left / Up", "ShortcutNavigateFolder"),
            ("Esc", "ShortcutCancelClose"),
        ];

        _shortcuts.Clear();
        for (var i = 0; i < items.Length; i++)
        {
            _shortcuts.Add(new ShortcutRowItem(
                items[i].Keys,
                l10n.GetString(items[i].DescKey),
                IsLast: i == items.Length - 1));
        }

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        AboutVersionText.Text = $"{l10n.GetString("AppName")} {version}";
        AboutRuntimeText.Text = $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})";
        AboutDataDirText.Text = AppRuntimeServices.Current.AppDataDirectory;
    }

    private void CategoryBtn_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        _activeCategory = tag;
        NavGeneralBtn.Classes.Set("active", tag == "General");
        NavConnectionBtn.Classes.Set("active", tag == "Connection");
        NavAppearanceBtn.Classes.Set("active", tag == "Appearance");
        NavFeaturesBtn.Classes.Set("active", tag == "Features");
        NavStorageBtn.Classes.Set("active", tag == "Storage");
        NavMountsBtn.Classes.Set("active", tag == "Mounts");
        NavSecurityBtn.Classes.Set("active", tag == "Security");

        GeneralSection.IsVisible = tag == "General";
        ConnectionSection.IsVisible = tag == "Connection";
        AppearanceSection.IsVisible = tag == "Appearance";
        FeaturesSection.IsVisible = tag == "Features";
        StorageSection.IsVisible = tag == "Storage";
        MountsSection.IsVisible = tag == "Mounts";
        SecuritySection.IsVisible = tag == "Security";

        Control? activeSection = tag switch
        {
            "General" => GeneralSection,
            "Connection" => ConnectionSection,
            "Appearance" => AppearanceSection,
            "Features" => FeaturesSection,
            "Storage" => StorageSection,
            "Mounts" => MountsSection,
            "Security" => SecuritySection,
            _ => null,
        };
        MotionTransitions.AnimateEnter(activeSection, slideY: 8, durationMs: 180);

        if (tag == "Connection")
        {
            SyncConnectionSection();
        }
        else if (tag == "Features")
        {
            SyncFeatureToggles();
        }
        else if (tag == "Storage")
        {
            SyncStorageSizes();
        }
        else if (tag == "Mounts" && CloudDriveToggle.IsChecked == true)
        {
            _ = LoadShareMountsAsync();
        }
        else if (tag == "Security")
        {
            _ = LoadTrustedCertificatesAsync();
        }
    }

    private void LanguageCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || LanguageCombo.SelectedItem is not ComboBoxItem item)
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

    private void CloseToTrayToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        AppRuntimeServices.Current.CloseToTrayEnabled = CloseToTrayToggle.IsChecked == true;
    }

    private async void PickDownloadFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = LocalizationService.Current.GetString("SettingsDefaultDownloadDirTitle"),
        });

        var localPath = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath)) return;

        AppRuntimeServices.Current.DefaultDownloadDirectory = localPath;
        DefaultDownloadDirText.Text = AppRuntimeServices.Current.GetEffectiveDownloadDirectory();
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.GetString("SettingsDownloadDirUpdatedToast"),
            ToastKind.Success);
    }

    private void ResetDownloadFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        AppRuntimeServices.Current.DefaultDownloadDirectory = string.Empty;
        DefaultDownloadDirText.Text = AppRuntimeServices.Current.GetEffectiveDownloadDirectory();
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.GetString("SettingsDownloadDirUpdatedToast"),
            ToastKind.Info);
    }

    private async void GenerateCompatibilityReportButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        var caps = workspace?.Capabilities ?? CapabilitySet.Empty;
        var priv = workspace?.Privileges ?? DesktopAppPrivileges.None;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        // 严格遵循最小披露与脱敏原则：仅输出版本、路由类型与模块能力布尔值，绝不包含主机、IP、账号、路径或任何凭据。
        var payload = new
        {
            client = "LanStash-Windows",
            clientVersion = version,
            osDescription = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            dotnetRuntime = RuntimeInformation.FrameworkDescription,
            appLanguage = LocalizationService.Current.ResolvedLanguage,
            generatedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            connected = workspace is not null,
            routeType = workspace?.Route.ToString() ?? "None",
            discoveredApiCount = caps.Count,
            modules = new
            {
                fileStation = priv.FileStation || caps["SYNO.FileStation.List"] is not null,
                photos = DsmAuthRepository.IsPhotosAvailable(caps),
                chat = priv.Chat || caps["SYNO.Chat.Channel"] is not null,
                downloadStation = priv.DownloadStation || caps["SYNO.DownloadStation.Task"] is not null,
                containerManager = priv.ContainerManager || caps["SYNO.Docker.Container"] is not null,
                virtualMachineManager = priv.VirtualMachineManager || caps["SYNO.Virtualization.API.Guest"] is not null,
                adminCenter = priv.AdminCenter || priv.IsAdmin,
            },
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        await DialogHelper.ShowInfoWithCopyAsync(
            owner,
            LocalizationService.Current.GetString("SettingsCompatibilityReportTitle"),
            LocalizationService.Current.GetString("SettingsCompatibilityReportRedactedNotice"),
            json,
            LocalizationService.Current.GetString("ActionCopy"));
    }

    private async void SaveNasNameButton_Click(object? sender, RoutedEventArgs e)
    {
        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null) return;

        var newName = (RenameNasInputBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(newName))
        {
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("ValidationEmptyDisplayName"),
                ToastKind.Warning);
            return;
        }

        try
        {
            await AppRuntimeServices.Current.SessionCoordinator.RenameProfileAsync(workspace.SavedProfile.Id, newName);
            SyncConnectionSection();
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("SettingsConnectionRenamedToast"),
                ToastKind.Success);
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void ClearTrustedDeviceButton_Click(object? sender, RoutedEventArgs e)
    {
        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null || TopLevel.GetTopLevel(this) is not Window owner) return;

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("SettingsClearTrustedDeviceConfirmTitle"),
            LocalizationService.Current.Format("SettingsClearTrustedDeviceConfirmMessage", workspace.SavedProfile.DisplayName),
            LocalizationService.Current.GetString("SettingsClearTrustedDeviceButton"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await AppRuntimeServices.Current.SessionCoordinator.ClearTrustedDeviceAsync(workspace.SavedProfile.Id);
        SyncConnectionSection();
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.GetString("SettingsClearTrustedDeviceToast"),
            ToastKind.Success);
    }

    private void ThemeModeCard_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var mode = tag switch
        {
            "Fog" => MacAppearanceMode.Fog,
            "Ink" => MacAppearanceMode.Ink,
            _ => MacAppearanceMode.System,
        };
        AppRuntimeServices.Current.AppearanceStore.SetMode(mode);
        SyncAppearanceControls();
    }

    private void TransparencySlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isInitializing) return;
        var prefs = AppRuntimeServices.Current.AppearanceStore.Current;
        var effectiveDark = ResolveEffectiveIsDark(prefs.Mode);
        TransparencyPercentText.Text = $"{Math.Round(e.NewValue):0}%";
        AppRuntimeServices.Current.AppearanceStore.SetTransparency(e.NewValue / 100.0, effectiveDark);
    }

    private void ResetAppearanceButton_Click(object? sender, RoutedEventArgs e)
    {
        AppRuntimeServices.Current.AppearanceStore.Reset();
        SyncAppearanceControls();
    }

    private void FeatureModuleToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing || sender is not ToggleSwitch { Tag: string moduleKey } toggle) return;
        var wantsEnabled = toggle.IsChecked == true;
        if (wantsEnabled == AppRuntimeServices.Current.IsModuleEnabled(moduleKey))
        {
            return;
        }

        AppRuntimeServices.Current.SetModuleEnabled(moduleKey, wantsEnabled);
    }

    private async void RefreshCapabilitiesButton_Click(object? sender, RoutedEventArgs e)
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        var workspace = coordinator.ActiveWorkspace;
        if (workspace is null) return;

        RefreshCapabilitiesButton.IsEnabled = false;
        try
        {
            await coordinator.TryRestoreSessionAsync(workspace.SavedProfile.Id);
            SyncFeatureToggles();
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("SettingsCapabilitiesRefreshedToast"),
                ToastKind.Success);
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            RefreshCapabilitiesButton.IsEnabled = true;
        }
    }

    private void ChunkSizeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || ChunkSizeCombo.SelectedItem is not ComboBoxItem item) return;
        if (int.TryParse(item.Tag?.ToString(), out var sizeMb))
        {
            AppRuntimeServices.Current.DownloadChunkSizeMb = sizeMb;
        }
    }

    private void RecalculateStorageButton_Click(object? sender, RoutedEventArgs e) => SyncStorageSizes();

    private async void ClearPreviewCacheButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("SettingsClearCacheConfirmTitle"),
            LocalizationService.Current.GetString("SettingsClearCacheConfirmMessage"),
            LocalizationService.Current.GetString("SettingsClearPreviewCacheButton"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        var deleted = AppPaths.CleanupPreviewCache(maxBytes: 0, AppRuntimeServices.Current.AppDataDirectory);
        SyncStorageSizes();
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.Format("SettingsClearCacheDoneToast", deleted),
            ToastKind.Success);
    }

    private void CloudDriveToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        var enabled = CloudDriveToggle.IsChecked == true;
        AppRuntimeServices.Current.CloudDrive.SetFeatureEnabled(enabled);
        SyncCloudDriveSection();
        if (enabled)
        {
            _ = LoadShareMountsAsync();
        }
    }

    private async void CloudMappingAllowEdit_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing || sender is not ToggleSwitch { Tag: Guid mappingId } toggle) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var mapping = AppRuntimeServices.Current.CloudDrive.Current.Mappings.FirstOrDefault(m => m.Id == mappingId);
        if (mapping is null) return;

        var wantsEdit = toggle.IsChecked == true;
        if (wantsEdit == mapping.AllowEditing) return;

        if (wantsEdit)
        {
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                LocalizationService.Current.GetString("SettingsCloudAllowEditConfirmTitle"),
                LocalizationService.Current.Format("SettingsCloudAllowEditConfirmMessage", mapping.RemoteFolderPath),
                LocalizationService.Current.GetString("ActionConfirm"),
                LocalizationService.Current.GetString("ActionCancel"),
                isDestructive: false);
            if (!confirmed)
            {
                SyncCloudDriveSection();
                return;
            }
        }

        AppRuntimeServices.Current.CloudDrive.UpdatePermissions(
            mappingId,
            allowEditing: wantsEdit,
            allowDeletion: wantsEdit && mapping.AllowDeletion);
        SyncCloudDriveSection();
    }

    private async void CloudMappingAllowDelete_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing || sender is not ToggleSwitch { Tag: Guid mappingId } toggle) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var mapping = AppRuntimeServices.Current.CloudDrive.Current.Mappings.FirstOrDefault(m => m.Id == mappingId);
        if (mapping is null) return;

        var wantsDelete = toggle.IsChecked == true;
        if (wantsDelete == mapping.AllowDeletion) return;

        if (wantsDelete)
        {
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                LocalizationService.Current.GetString("SettingsCloudAllowDeleteConfirmTitle"),
                LocalizationService.Current.Format("SettingsCloudAllowDeleteConfirmMessage", mapping.RemoteFolderPath),
                LocalizationService.Current.GetString("ActionConfirm"),
                LocalizationService.Current.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                SyncCloudDriveSection();
                return;
            }
        }

        AppRuntimeServices.Current.CloudDrive.UpdatePermissions(
            mappingId,
            allowEditing: mapping.AllowEditing,
            allowDeletion: mapping.AllowEditing && wantsDelete);
        SyncCloudDriveSection();
    }

    private async void RemoveCloudMappingButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid mappingId } || TopLevel.GetTopLevel(this) is not Window owner) return;
        var mapping = AppRuntimeServices.Current.CloudDrive.Current.Mappings.FirstOrDefault(m => m.Id == mappingId);
        if (mapping is null) return;

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("SettingsCloudRemoveMappingTitle"),
            LocalizationService.Current.Format("SettingsCloudRemoveMappingMessage", mapping.RemoteFolderPath),
            LocalizationService.Current.GetString("DownloadsRemoveButton.Content"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        AppRuntimeServices.Current.CloudDrive.RemoveMapping(mappingId);
        SyncCloudDriveSection();
    }

    private async Task LoadShareMountsAsync()
    {
        RefreshAvailableDriveLetters();
        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null)
        {
            DriveMountStatusText.Text = LocalizationService.Current.GetString("ErrorAuthenticationRequired");
            return;
        }

        var host = workspace.ActiveConnectionProfile.Host;
        DriveMountStatusText.Text = LocalizationService.Current.Format("SettingsCurrentNasHostLabel", host);

        try
        {
            var mounted = WindowsNetworkDriveService.ListMountedDrives();
            var shares = await AppRuntimeServices.Current.FileRepository.ListSharesAsync(
                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);

            _mountedDrives.Clear();
            for (var i = 0; i < mounted.Count; i++)
            {
                var m = mounted[i];
                var isLastRow = i == mounted.Count - 1 && shares.Items.Count == 0;
                _mountedDrives.Add(new MountedDriveRowItem(m.DriveLetter, m.RemotePath, IsLast: isLastRow));
            }

            _shareRows.Clear();
            for (var i = 0; i < shares.Items.Count; i++)
            {
                var share = shares.Items[i];
                var shareName = share.Name;
                var match = mounted.FirstOrDefault(m =>
                    m.RemotePath.Equals($@"\\{host}\{shareName}", StringComparison.OrdinalIgnoreCase) ||
                    m.RemotePath.EndsWith($@"\{shareName}", StringComparison.OrdinalIgnoreCase));

                _shareRows.Add(new ShareMountRowItem
                {
                    ShareName = shareName,
                    Host = host,
                    MountedDriveLetter = match?.DriveLetter,
                    IsLast = i == shares.Items.Count - 1,
                });
            }
        }
        catch (Exception ex)
        {
            DriveMountStatusText.Text = LocalizationService.Current.GetErrorMessage(ex);
        }
    }

    private void RefreshDrivesButton_Click(object? sender, RoutedEventArgs e) => _ = LoadShareMountsAsync();

    private async void MountShareButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ShareMountRowItem item || item.IsMounted) return;
        var workspace = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace;
        if (workspace is null) return;
        btn.IsEnabled = false;

        try
        {
            var chosenLetter = DriveLetterCombo.SelectedItem as string
                ?? WindowsNetworkDriveService.GetAvailableDriveLetters().FirstOrDefault();
            if (string.IsNullOrEmpty(chosenLetter))
            {
                DriveMountStatusText.Text = LocalizationService.Current.GetString("CloudDriveNoFreeLetter");
                return;
            }

            var password = await AppRuntimeServices.Current.SessionCoordinator.LoadSavedPasswordAsync(workspace.SavedProfile.Id);
            var (ok, output) = await WindowsNetworkDriveService.MountShareAsync(
                chosenLetter, item.Host, item.ShareName, workspace.SavedProfile.UsernameHint, password);

            var statusMessage = ok
                ? LocalizationService.Current.Format("CloudDriveMountedToast", chosenLetter, item.ShareName)
                : output;
            DriveMountStatusText.Text = statusMessage;
            AppRuntimeServices.Current.ShowToast(statusMessage, ok ? ToastKind.Success : ToastKind.Error);
            await LoadShareMountsAsync();
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private async void UnmountShareButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ShareMountRowItem item } || string.IsNullOrEmpty(item.MountedDriveLetter)) return;
        await ConfirmAndUnmountDriveAsync(item.MountedDriveLetter);
    }

    private void OpenDriveButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ShareMountRowItem item } && !string.IsNullOrEmpty(item.MountedDriveLetter))
        {
            WindowsNetworkDriveService.OpenInExplorer($"{item.MountedDriveLetter}\\");
        }
    }

    private void OpenMountedLetterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string letter })
        {
            WindowsNetworkDriveService.OpenInExplorer($"{letter}\\");
        }
    }

    private async void UnmountMountedLetterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string letter })
        {
            await ConfirmAndUnmountDriveAsync(letter);
        }
    }

    private async Task ConfirmAndUnmountDriveAsync(string driveLetter)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                LocalizationService.Current.GetString("CloudDriveUnmountConfirmTitle"),
                LocalizationService.Current.Format("CloudDriveUnmountConfirmMessage", driveLetter),
                LocalizationService.Current.GetString("CloudDriveUnmountButton.Content"),
                LocalizationService.Current.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed) return;
        }

        var (ok, output) = await WindowsNetworkDriveService.UnmountDriveAsync(driveLetter);
        var message = ok
            ? LocalizationService.Current.Format("CloudDriveUnmountedToast", driveLetter)
            : output;
        DriveMountStatusText.Text = message;
        AppRuntimeServices.Current.ShowToast(message, ok ? ToastKind.Success : ToastKind.Error);
        await LoadShareMountsAsync();
    }

    private async Task LoadTrustedCertificatesAsync()
    {
        var pins = await AppRuntimeServices.Current.CertificatePinStore.ListPinsAsync();
        _trustedCerts.Clear();
        for (var i = 0; i < pins.Count; i++)
        {
            var entry = pins[i];
            _trustedCerts.Add(new TrustedCertRowItem(
                HostPortKey: entry.HostPortKey,
                FingerprintSha256: entry.FingerprintSha256,
                FormattedFingerprint: entry.FormattedFingerprint,
                IsLast: i == pins.Count - 1));
        }

        TrustedCertsEmptyRow.IsVisible = _trustedCerts.Count == 0;
    }

    private void RefreshTrustedCertsButton_Click(object? sender, RoutedEventArgs e) => _ = LoadTrustedCertificatesAsync();

    private async void CopyCertFingerprintButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fp } || TopLevel.GetTopLevel(this) is not Window owner) return;
        if (owner.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(fp);
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
        }
    }

    private async void RevokeCertButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string hostPortKey } || TopLevel.GetTopLevel(this) is not Window owner) return;

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("SettingsRevokeCertConfirmTitle"),
            LocalizationService.Current.Format("SettingsRevokeCertConfirmMessage", hostPortKey),
            LocalizationService.Current.GetString("SettingsRevokeCertButton"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        var matchingPin = _trustedCerts.FirstOrDefault(p =>
            string.Equals(p.HostPortKey, hostPortKey, StringComparison.OrdinalIgnoreCase));
        await AppRuntimeServices.Current.SessionCoordinator.RevokeCertificatePinAsync(
            hostPortKey,
            matchingPin?.FingerprintSha256);
        await LoadTrustedCertificatesAsync();
        AppRuntimeServices.Current.ShowToast(
            LocalizationService.Current.Format("SettingsRevokeCertDoneToast", hostPortKey),
            ToastKind.Success);
    }

    private void OpenDataDirButton_Click(object? sender, RoutedEventArgs e) =>
        WindowsNetworkDriveService.OpenInExplorer(AppRuntimeServices.Current.AppDataDirectory);
}
