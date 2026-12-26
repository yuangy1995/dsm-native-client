using LanStash.App.Views.Photos;
using LanStash.App.Localization;
using LanStash.App.Features.Chat;
using LanStash.App.Features.Settings;
using LanStash.App.Features.Files.Sharing;
using LanStash.App.Features.Files;
using LanStash.App.Features.Files.CopyMove;
using LanStash.App.Features.Files.Locations;
using LanStash.App.Features.Files.Mutations;
using LanStash.App.Features.Files.Recycle;
using LanStash.App.Features.NasAdmin;
using LanStash.App.Features.Transfers;
using LanStash.App.Features.Photos.Synology;
using LanStash.App.ViewModels;
using LanStash.Domain;
using LanStash.Infrastructure;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LanStash.App.Views;

public sealed partial class ShellPage : Page
{
    private readonly AppViewModel _app;
    private readonly AppSettingsService _settings = AppSettingsService.Current;
    private readonly WorkspacePage _workspace;
    private readonly ForegroundTransferCoordinator _transfers;
    private readonly WindowsTransferPickerService? _transferPicker;
    private readonly bool _transfersOwnedByWorkspace;
    private FilesPage? _files;
    private Guid? _filesProfileId;
    private SynologyPhotosPage? _photos;
    private Guid? _photosProfileId;
    private ISynologyPhotosRepository? _photosRepository;
    private ChatPage? _chat;
    private Guid? _chatProfileId;
    private DownloadStationPage? _downloads;
    private Guid? _downloadsProfileId;
    private ContainerManagerPage? _containers;
    private Guid? _containersProfileId;
    private IContainerManagerRepository? _containerRepository;
    private VirtualMachineManagerPage? _virtualMachines;
    private Guid? _virtualMachinesProfileId;
    private NasDetailsPage? _nasDetails;
    private Guid? _nasDetailsProfileId;
    private INasDetailsRepository? _nasDetailsRepository;
    private TransferActivityPage? _activity;
    private bool _isWindowVisible = true;
    private bool _isWindowActive;
    private long _navigationGeneration;
    private readonly Dictionary<Guid, CrossNasTargetRepositoryLease> _crossNasTargetLeases = [];

    public ShellPage(AppViewModel app)
        : this(app, null)
    {
    }

    internal ShellPage(
        AppViewModel app,
        IForegroundTransferNotificationService? transferNotifications)
    {
        InitializeComponent();
        Navigation.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty,
            (_, _) => UpdateNavigationLayout());
        _app = app;
        _workspace = new WorkspacePage(app);
        (_transfers, _transferPicker, _transfersOwnedByWorkspace) = app.GetWorkspaceTransfers(transferNotifications);
        Loaded += ShellPage_Loaded;
        Unloaded += ShellPage_Unloaded;
        var localization = LocalizationService.Current;
        AutomationProperties.SetName(SignOutButton, localization.Get("ActionSignOut"));
        SidebarStorageText.Text = localization.Get("UnknownValue");
        AppNameText.Text = localization.Get("AppName");
        ActivityItem.Content = localization.ModuleTitle(AppModule.Transfers);
        ActivityItem.Tag = AppModule.Transfers;
        if (SettingsItem is NavigationViewItem settingsItem)
        {
            settingsItem.Content = localization.Get("ModuleSettings");
        }
        ProfileName.Text = app.ActiveProfile?.DisplayName ?? "NAS";
        AutomationProperties.SetName(
            ProfileMenuButton,
            localization.Get("ProfileMenuAutomationName"));

        _settings.Changed += Settings_Changed;
        RebuildModuleNavigation(routeHiddenSelectionToSettings: false);
        UpdateNavigationLayout();
    }

    private async void ShellPage_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateNavigationLayout();
        if (ContentFrame.Content is not null || _navigationGeneration != 0) return;
        var first = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault();
        if (first?.Tag is AppModule module)
        {
            Navigation.SelectedItem = first;
            await OpenModuleAsync(module);
            await UpdateActivePageVisibilityAsync();
        }
    }

    private async void ShellPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ++_navigationGeneration;
        DetachChatPage();
        try
        {
            try
            {
                await CloseFilesPageAsync();
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
        finally
        {
            _photos?.Dispose();
            _photos = null;
            _photosProfileId = null;
            _photosRepository = null;
            _chat = null;
            _chatProfileId = null;
            _downloads?.Dispose();
            _downloads = null;
            _downloadsProfileId = null;
            _containers?.Dispose();
            _containers = null;
            _containersProfileId = null;
            _containerRepository = null;
            _virtualMachines?.Dispose();
            _virtualMachines = null;
            _virtualMachinesProfileId = null;
            _nasDetails?.Dispose();
            _nasDetails = null;
            _nasDetailsProfileId = null;
            _nasDetailsRepository = null;
            if (_activity is not null)
            {
                await _activity.DisposeAsync();
            }
            _activity = null;
            ReleaseCrossNasTargetLeases();
            if (!_transfersOwnedByWorkspace)
            {
                if (_transferPicker is { } picker) await picker.DisposeAsync();
                _transfers.Dispose();
            }
            _settings.Changed -= Settings_Changed;
        }
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (!SignOutButton.IsEnabled) return;
        SignOutButton.IsEnabled = false;
        try
        {
            var localization = LocalizationService.Current;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = localization.Get("DialogSignOutTitle"),
                Content = localization.Get("DialogSignOutMessage"),
                PrimaryButtonText = localization.Get("DialogSignOutAction"),
                CloseButtonText = localization.Get("ActionCancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (_files is not null && !await _files.PrepareToLeaveAsync(XamlRoot)) return;
            await CloseFilesPageAsync();
            CloseNasDetailsPage();
            await _app.LogoutAsync();
        }
        finally
        {
            SignOutButton.IsEnabled = true;
        }
    }

    internal void ToggleNavigationPane() => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;
    internal Task<bool> PrepareExitAsync() => _files?.PrepareToLeaveAsync(XamlRoot) ?? Task.FromResult(true);

    private void UpdateNavigationLayout()
    {
        // 紧凑栏只保留完整图标；设备、容量和连接详情随展开显示。
        StorageFooterItem.Visibility = Navigation.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPaneHeader.Visibility = StorageFooterItem.Visibility;
        foreach (var item in Navigation.MenuItems.Concat(Navigation.FooterMenuItems).OfType<NavigationViewItem>())
        {
            item.Margin = Navigation.IsPaneOpen ? new Thickness(10, 1, 10, 1) : new Thickness(0, 1, 0, 1);
        }
    }

    private void FileStorage_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileBrowserViewModel.StorageSpace) or
            nameof(FileBrowserViewModel.IsLoadingStorageSpace) or nameof(FileBrowserViewModel.IsStorageSpaceUnavailable))
            DispatcherQueue.TryEnqueue(UpdateSidebarStorage);
    }

    private void UpdateSidebarStorage()
    {
        if (_files?.BrowserModel is not { } model) return;
        StorageLoadingState.Visibility = model.IsLoadingStorageSpace ? Visibility.Visible : Visibility.Collapsed;
        StorageAvailableState.Visibility = model.HasStorageSpace ? Visibility.Visible : Visibility.Collapsed;
        StorageUnavailableState.Visibility = model.IsStorageSpaceUnavailable ? Visibility.Visible : Visibility.Collapsed;
        if (model.StorageSpace is not { } storage) return;
        SidebarStorageText.Text = LocalizationService.Current.Format("WorkspaceStorageRatio",
            FileBrowserViewModel.FormatBytes(storage.UsedBytes), FileBrowserViewModel.FormatBytes(storage.TotalBytes));
        SidebarStorageProgress.Value = storage.UsedFraction * 100;
    }

    private void ProfileMenu_Opening(object sender, object e)
    {
        var localization = LocalizationService.Current;
        ProfileMenu.Items.Clear();
        foreach (var profile in _app.Profiles)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = profile.DisplayName,
                IsChecked = profile.Id == _app.ActiveProfile?.Id,
                IsEnabled = profile.Id != _app.ActiveProfile?.Id,
                MinHeight = 44,
                Tag = profile,
            };
            item.Click += SwitchProfile_Click;
            ProfileMenu.Items.Add(item);
        }
        ProfileMenu.Items.Add(new MenuFlyoutSeparator());
        var addItem = new MenuFlyoutItem
        {
            Text = localization.Get("ActionAddNas"),
            Icon = new FontIcon { Glyph = "\uE710" },
            MinHeight = 44,
        };
        addItem.Click += AddProfile_Click;
        ProfileMenu.Items.Add(addItem);
        if (_app.ActiveProfile is not null)
        {
            var deleteItem = new MenuFlyoutItem
            {
                Text = localization.Get("ActionDeleteNas"),
                Icon = new FontIcon { Glyph = "\uE74D" },
                MinHeight = 44,
            };
            deleteItem.Click += DeleteProfile_Click;
            ProfileMenu.Items.Add(deleteItem);
        }
    }

    private async void SwitchProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NasProfile profile })
        {
            try
            {
                if (_files is not null && !await _files.PrepareToLeaveAsync(XamlRoot)) return;
                await CloseFilesPageAsync();
                CloseNasDetailsPage();
                await _app.SwitchProfileAsync(profile);
            }
            catch
            {
                _app.ReportProfileActionError();
            }
        }
    }

    private async void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_files is not null && !await _files.PrepareToLeaveAsync(XamlRoot)) return;
        _app.BeginAddingProfile();
    }

    private async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_app.ActiveProfile is not { } profile)
        {
            return;
        }
        var localization = LocalizationService.Current;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Get("DialogDeleteNasTitle"),
            Content = string.Format(
                localization.Get("DialogDeleteNasMessage"),
                profile.DisplayName),
            PrimaryButtonText = localization.Get("ActionDeleteNas"),
            CloseButtonText = localization.Get("ActionCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            try
            {
                if (_files is not null && !await _files.PrepareToLeaveAsync(XamlRoot)) return;
                await CloseFilesPageAsync();
                CloseNasDetailsPage();
                await _app.RemoveProfileAsync(profile);
            }
            catch
            {
                await ShowProfileActionErrorAsync();
            }
        }
    }

    private async Task ShowProfileActionErrorAsync()
    {
        var localization = LocalizationService.Current;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Get("ProfileActionErrorTitle"),
            Content = localization.Get("ProfileActionErrorMessage"),
            CloseButtonText = localization.Get("ActionClose"),
            DefaultButton = ContentDialogButton.Close,
        };
        await dialog.ShowAsync();
    }

    private async void Navigation_SelectionChanged(
        NavigationView sender,
        NavigationViewSelectionChangedEventArgs args)
    {
        foreach (var item in Navigation.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Icon is not { } icon) continue;
            if (ReferenceEquals(item, args.SelectedItem))
                icon.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["WorkspaceAccentBrush"];
            else icon.ClearValue(IconElement.ForegroundProperty);
        }
        if (args.IsSettingsSelected || ReferenceEquals(args.SelectedItem, SettingsItem))
        {
            ++_navigationGeneration;
            ContentFrame.Content = CreateSettingsPage();
            await UpdateActivePageVisibilityAsync();
            return;
        }
        var selectedTag = (args.SelectedItem as NavigationViewItem ?? args.SelectedItemContainer)?.Tag;
        if (selectedTag is AppModule module)
        {
            await OpenModuleAsync(module);
            await UpdateActivePageVisibilityAsync();
        }
        else if (selectedTag is SynologyPhotosSection section)
        {
            await OpenModuleAsync(AppModule.Photos);
            if (_photos is not null)
            {
                await _photos.ShowSectionAsync(section);
            }
            await UpdateActivePageVisibilityAsync();
        }
    }

    private async Task OpenModuleAsync(AppModule module)
    {
        var generation = ++_navigationGeneration;
        if (module == AppModule.Files &&
            _app.Repository is { } repository &&
            _app.ActiveProfile is { } profile &&
            _transferPicker is { } transferPicker)
        {
            var previewRepository = repository as IFilePreviewRepository ??
                new UnavailableFilePreviewRepository(Guid.Empty);
            var shareRepository = repository as IFileShareLinkRepository;
            if (shareRepository?.ProfileId != profile.Id)
            {
                shareRepository = null;
            }
            var locationsRepository = repository as IFileLocationsRepository;
            if (locationsRepository?.ProfileId != profile.Id)
            {
                locationsRepository = null;
            }
            var mutationRepository = repository as IFileMutationRepository;
            if (mutationRepository?.ProfileId != profile.Id)
            {
                mutationRepository = null;
            }
            var recycleRepository = repository as IFileRecycleRepository;
            if (recycleRepository?.ProfileId != profile.Id)
            {
                recycleRepository = null;
            }
            if (_files is not null && _filesProfileId != profile.Id)
            {
                await CloseFilesPageAsync();
                if (generation != _navigationGeneration) return;
            }
            _files ??= new FilesPage(
                repository,
                previewRepository,
                profile.Id.ToString(),
                transferPicker,
                shareRepository,
                FileShareLinkReviewBlocker.Current,
                locationsRepository,
                mutationRepository,
                FileMutationReviewBlocker.Current,
                recycleRepository: recycleRepository,
                recycleReviewBlocker: FileRecycleReviewBlocker.Current);
            _files.BrowserModel.PropertyChanged -= FileStorage_Changed;
            _files.BrowserModel.PropertyChanged += FileStorage_Changed;
            _files.BrowserModel.SetRootDisplayName(profile.DisplayName);
            UpdateSidebarStorage();
            WireCrossNasDependencies(_files, profile.Id);
            _filesProfileId = profile.Id;
            ContentFrame.Content = _files;
            return;
        }
        if (module == AppModule.Transfers &&
            _app.ActiveProfile is { } activityProfile &&
            _transferPicker is { } activityPicker)
        {
            var activityRepository = _app.Repository as IDownloadStationRepository;
            if (activityRepository?.ProfileId != activityProfile.Id)
            {
                activityRepository = new UnavailableDownloadStationRepository(
                    activityProfile.Id);
            }
            var fileActivityRepository = _app.Repository as IFileBackgroundTaskRepository;
            if (fileActivityRepository?.ProfileId != activityProfile.Id)
            {
                fileActivityRepository = new UnavailableFileBackgroundTaskRepository(
                    activityProfile.Id);
            }
            _activity ??= new TransferActivityPage(
                _transfers,
                activityPicker,
                activityProfile.Id.ToString(),
                activityRepository,
                fileActivityRepository,
                async folder =>
                {
                    if (_app.ActiveProfile?.Id != activityProfile.Id || !ReferenceEquals(_app.Repository, fileActivityRepository)) return;
                    await OpenModuleAsync(AppModule.Files);
                    if (_app.ActiveProfile?.Id != activityProfile.Id || !ReferenceEquals(_app.Repository, fileActivityRepository) || _files is null) return;
                    Navigation.SelectedItem = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag is AppModule.Files);
                    await _files.OpenActivityFolderAsync(folder);
                    await UpdateActivePageVisibilityAsync();
                });
            await _activity.SetWindowVisibleAsync(_isWindowVisible);
            if (generation != _navigationGeneration) return;
            ContentFrame.Content = _activity;
            return;
        }
        if (module == AppModule.Photos)
        {
            // 照片正式入口只接入 Photos，不根据路径或套件缺失回退 File Station。
            var photoRepository = (_app.Repository as ISynologyPhotosProvider)?.SynologyPhotos;
            if (photoRepository is null || _app.ActiveProfile is not { } photoProfile ||
                photoRepository.ProfileId != photoProfile.Id)
            {
                _photos?.Dispose(); _photos = null; _photosProfileId = null; _photosRepository = null;
                ContentFrame.Content = SynologyPhotosPage.CreateUnavailableState();
                return;
            }
            if (_photos is null || _photosProfileId != photoProfile.Id || !ReferenceEquals(_photosRepository, photoRepository))
            {
                _photos?.Dispose();
                _photos = new SynologyPhotosPage(photoRepository,
                    new WindowsTransferSavePicker(() => (Application.Current as App)?.MainWindow),
                    new WindowsTransferOpenPicker(() => (Application.Current as App)?.MainWindow));
                _photosProfileId = photoProfile.Id; _photosRepository = photoRepository;
            }
            ContentFrame.Content = _photos;
            return;
        }
        if (module == AppModule.Chat)
        {
            if (_app.Repository is not IChatRepository chatRepository ||
                _app.ActiveProfile is not { } chatProfile ||
                chatRepository.ProfileId != chatProfile.Id)
            {
                DetachChatPage();
                _chat = null;
                _chatProfileId = null;
                ContentFrame.Content = new ChatPage(
                    new UnavailableChatRepository(Guid.Empty));
                return;
            }
            if (_chat is null || _chatProfileId != chatProfile.Id)
            {
                DetachChatPage();
                _chat = _app.GetChatPage(chatRepository);
                _chatProfileId = chatProfile.Id;
            }
            await _chat.SetWindowVisibleAsync(_isWindowVisible);
            if (generation != _navigationGeneration) return;
            await _chat.SetWindowActiveAsync(_isWindowActive);
            if (generation != _navigationGeneration) return;
            ContentFrame.Content = _chat;
            return;
        }
        if (module == AppModule.Downloads)
        {
            if (_app.Repository is not IDownloadStationRepository downloadRepository ||
                _app.ActiveProfile is not { } downloadProfile ||
                downloadRepository.ProfileId != downloadProfile.Id)
            {
                _downloads?.Dispose();
                _downloads = new DownloadStationPage(
                    new UnavailableDownloadStationRepository(Guid.Empty),
                    _transfers);
                _downloadsProfileId = null;
                ContentFrame.Content = _downloads;
                return;
            }
            if (_downloads is null || _downloadsProfileId != downloadProfile.Id)
            {
                _downloads?.Dispose();
                _downloads = new DownloadStationPage(downloadRepository, _transfers);
                _downloadsProfileId = downloadProfile.Id;
            }
            ContentFrame.Content = _downloads;
            return;
        }
        if (module == AppModule.Containers)
        {
            if (_app.ActiveProfile is not { } containerProfile ||
                _app.Repository is not IContainerManagerRepository containerRepository ||
                containerRepository.ProfileId != containerProfile.Id)
            {
                _containers?.Dispose();
                _containers = new ContainerManagerPage(
                    new UnavailableContainerManagerRepository(
                        _app.ActiveProfile?.Id ?? Guid.Empty));
                _containersProfileId = null;
                _containerRepository = null;
                ContentFrame.Content = _containers;
                return;
            }
            if (_containers is null ||
                _containersProfileId != containerProfile.Id ||
                !ReferenceEquals(_containerRepository, containerRepository))
            {
                _containers?.Dispose();
                _containers = new ContainerManagerPage(containerRepository);
                _containersProfileId = containerProfile.Id;
                _containerRepository = containerRepository;
            }
            ContentFrame.Content = _containers;
            return;
        }
        if (module == AppModule.VirtualMachines)
        {
            if (_app.ActiveProfile is not { } virtualMachineProfile ||
                _app.Repository is not IVirtualMachineManagerRepository virtualMachineRepository ||
                virtualMachineRepository.ProfileId != virtualMachineProfile.Id)
            {
                _virtualMachines?.Dispose();
                _virtualMachines = new VirtualMachineManagerPage(
                    new UnavailableVirtualMachineManagerRepository(
                        _app.ActiveProfile?.Id ?? Guid.Empty));
                _virtualMachinesProfileId = null;
                ContentFrame.Content = _virtualMachines;
                return;
            }
            if (_virtualMachines is null ||
                _virtualMachinesProfileId != virtualMachineProfile.Id)
            {
                _virtualMachines?.Dispose();
                _virtualMachines = new VirtualMachineManagerPage(virtualMachineRepository);
                _virtualMachinesProfileId = virtualMachineProfile.Id;
            }
            ContentFrame.Content = _virtualMachines;
            return;
        }
        if (module == AppModule.NasSettings)
        {
            if (_app.ActiveProfile is not { } nasProfile ||
                _app.Repository is not INasDetailsRepository nasRepository ||
                nasRepository.ProfileId != nasProfile.Id)
            {
                _nasDetails?.Dispose();
                _nasDetails = new NasDetailsPage(
                    new UnavailableNasDetailsRepository(_app.ActiveProfile?.Id ?? Guid.Empty));
                _nasDetailsProfileId = null;
                _nasDetailsRepository = null;
                ContentFrame.Content = _nasDetails;
                return;
            }
            if (_nasDetails is null ||
                _nasDetailsProfileId != nasProfile.Id ||
                !ReferenceEquals(_nasDetailsRepository, nasRepository))
            {
                _nasDetails?.Dispose();
                var settingsRepository = nasRepository as INasSettingsRepository;
                _nasDetails = new NasDetailsPage(nasRepository, settingsRepository);
                _nasDetailsProfileId = nasProfile.Id;
                _nasDetailsRepository = nasRepository;
            }
            ContentFrame.Content = _nasDetails;
            return;
        }
        ContentFrame.Content = _workspace;
        await _workspace.ShowModuleAsync(module);
    }

    private async Task CloseFilesPageAsync()
    {
        var files = _files;
        _files = null;
        _filesProfileId = null;
        ReleaseCrossNasTargetLeases();
        if (files is null)
        {
            return;
        }
        if (ReferenceEquals(ContentFrame.Content, files))
        {
            ContentFrame.Content = _workspace;
        }
        try
        {
            files.BrowserModel.PropertyChanged -= FileStorage_Changed;
            await files.CloseAsync();
        }
        finally
        {
            files.Dispose();
        }
    }

    internal async Task SetWindowVisibleAsync(bool isVisible)
    {
        _isWindowVisible = isVisible;
        await UpdateActivePageVisibilityAsync();
    }

    internal async Task SetWindowActiveAsync(bool active)
    {
        _isWindowActive = active;
        if (_chat is not null) await _chat.SetWindowActiveAsync(active);
    }

    internal void DetachChatPage()
    {
        if (_chat is null) return;
        // 先解除视觉父节点，再允许新 Shell 复用同一工作区页面。
        if (ReferenceEquals(ContentFrame.Content, _chat)) ContentFrame.Content = null;
        _ = _chat.SetWindowVisibleAsync(false);
    }

    internal async Task ShowChatNotificationAsync(ChatNotificationTarget target)
    {
        var navigation = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag is AppModule.Chat);
        if (navigation is null) return;
        Navigation.SelectedItem = navigation;
        await OpenModuleAsync(AppModule.Chat);
        if (_chat is not null) await _chat.RevealNotificationAsync(target);
        await UpdateActivePageVisibilityAsync();
    }

    private async Task UpdateActivePageVisibilityAsync()
    {
        var isVisible = _isWindowVisible && ReferenceEquals(ContentFrame.Content, _photos);
        _photos?.SetWindowVisible(isVisible);
        if (_chat is not null)
        {
            isVisible = _isWindowVisible && ReferenceEquals(ContentFrame.Content, _chat);
            await _chat.SetWindowVisibleAsync(isVisible);
        }
        if (_activity is not null)
        {
            isVisible = _isWindowVisible && ReferenceEquals(ContentFrame.Content, _activity);
            await _activity.SetWindowVisibleAsync(isVisible);
        }
    }

    private void CloseNasDetailsPage()
    {
        var page = _nasDetails;
        _nasDetails = null;
        _nasDetailsProfileId = null;
        _nasDetailsRepository = null;
        if (page is null)
        {
            return;
        }
        if (ReferenceEquals(ContentFrame.Content, page))
        {
            ContentFrame.Content = _workspace;
        }
        page.Deactivate();
        page.Dispose();
    }

    private void Settings_Changed(object? sender, AppSettingsChangedEventArgs e)
    {
        if (e.ModuleVisibilityChanged)
        {
            DispatcherQueue.TryEnqueue(() =>
                RebuildModuleNavigation(routeHiddenSelectionToSettings: true));
        }
    }

    private void RebuildModuleNavigation(bool routeHiddenSelectionToSettings)
    {
        var wasSettingsSelected = ReferenceEquals(
            Navigation.SelectedItem,
            SettingsItem);
        var selectedModule = (Navigation.SelectedItem as NavigationViewItem)?.Tag is AppModule module
            ? module
            : (AppModule?)null;
        var visibleModules = _app.AvailableModules
            .Where(module => module != AppModule.Settings)
            .Where(module => module != AppModule.Transfers)
            .Where(_settings.IsModuleVisible)
            .ToArray();
        Navigation.MenuItems.Clear();
        var localization = LocalizationService.Current;
        foreach (var visibleModule in visibleModules)
        {
            var item = new NavigationViewItem
            {
                Content = new TextBlock { Text = localization.ModuleTitle(visibleModule), FontSize = 16 },
                Icon = WorkspaceIcons.ForModule(visibleModule),
                Tag = visibleModule,
                Style = (Style)Application.Current.Resources["WorkspaceNavigationItemStyle"],
            };
            AutomationProperties.SetName(item, localization.ModuleTitle(visibleModule));
            ToolTipService.SetToolTip(item, localization.ModuleTitle(visibleModule));
            if (visibleModule == AppModule.Photos)
            {
                foreach (var section in Enum.GetValues<SynologyPhotosSection>())
                {
                    item.MenuItems.Add(new NavigationViewItem
                    {
                        Content = localization.Get(section switch
                        {
                            SynologyPhotosSection.Folders => "PhotosLibraryFolders",
                            SynologyPhotosSection.Albums => "PhotosLibraryAlbums",
                            SynologyPhotosSection.Sharing => "PhotosLibrarySharing",
                            _ => "PhotosLibraryTimeline",
                        }),
                        Tag = section,
                        MinHeight = 40,
                    });
                }
            }
            Navigation.MenuItems.Add(item);
        }
        UpdateNavigationLayout();

        if (selectedModule == AppModule.Transfers)
        {
            Navigation.SelectedItem = ActivityItem;
            return;
        }

        var restored = selectedModule is { } selected
            ? Navigation.MenuItems.OfType<NavigationViewItem>()
                .FirstOrDefault(item => item.Tag is AppModule itemModule && itemModule == selected)
            : null;
        if (restored is not null)
        {
            Navigation.SelectedItem = restored;
            return;
        }
        if (wasSettingsSelected)
        {
            Navigation.SelectedItem = SettingsItem;
            return;
        }
        if (routeHiddenSelectionToSettings && selectedModule is { } hidden)
        {
            DisposeHiddenModulePage(hidden);
            Navigation.SelectedItem = SettingsItem;
            ContentFrame.Content = CreateSettingsPage();
            return;
        }
        Navigation.SelectedItem = Navigation.MenuItems.FirstOrDefault();
    }

    private AppSettingsPage CreateSettingsPage()
    {
        var settings = new AppSettingsPage { PrepareLanguageChangeAsync = PrepareExitAsync };
        settings.SavedRecordingsRequested += async (_, _) =>
        {
            if (ReferenceEquals(ContentFrame.Content, settings)) await ChatSavedRecordingsDialog.ShowForAsync(_app, settings);
        };
        settings.CloudDriveRequested += (_, _) =>
        {
            if (!ReferenceEquals(ContentFrame.Content, settings)) return;
            var cloud = new CloudDriveSettingsPage(_app);
            cloud.BackRequested += (_, _) =>
            {
                if (ReferenceEquals(ContentFrame.Content, cloud)) ContentFrame.Content = CreateSettingsPage();
            };
            ContentFrame.Content = cloud;
        };
        return settings;
    }

    private void DisposeHiddenModulePage(AppModule module)
    {
        switch (module)
        {
            case AppModule.Downloads:
                _downloads?.Dispose();
                _downloads = null;
                _downloadsProfileId = null;
                break;
            case AppModule.Containers:
                _containers?.Dispose();
                _containers = null;
                _containersProfileId = null;
                _containerRepository = null;
                break;
            case AppModule.VirtualMachines:
                _virtualMachines?.Dispose();
                _virtualMachines = null;
                _virtualMachinesProfileId = null;
                break;
            case AppModule.NasSettings:
                CloseNasDetailsPage();
                break;
        }
    }

    internal async Task ShowTransfersAsync(Guid? activityId = null)
    {
        Navigation.SelectedItem = ActivityItem;
        await OpenModuleAsync(AppModule.Transfers);
        await UpdateActivePageVisibilityAsync();
        if (activityId is { } id) _activity?.RevealActivity(id);
    }

    private void WireCrossNasDependencies(FilesPage page, Guid currentProfileId)
    {
        var otherProfiles = _app.Profiles
            .Where(p => p.Id != currentProfileId)
            .ToArray();
        if (otherProfiles.Length == 0) return;

        page.SetCrossNasDependencies(
            otherProfiles,
            RestoreCrossNasFolderSourceAsync);
    }

    private async Task<IFileCopyMoveFolderSource?> RestoreCrossNasFolderSourceAsync(
        Guid targetProfileId,
        CancellationToken cancellationToken)
    {
        if (_app.ActiveProfile?.Id == targetProfileId)
        {
            return null;
        }
        if (_crossNasTargetLeases.TryGetValue(targetProfileId, out var cached))
        {
            return new LeasedFileCopyMoveFolderSource(
                cached.FolderSource,
                cached.CreateReference());
        }

        var profile = _app.Profiles.FirstOrDefault(item => item.Id == targetProfileId);
        if (profile is null)
        {
            return null;
        }
        var session = await _app.LoadSavedSessionForCrossNasAsync(
            targetProfileId,
            cancellationToken).ConfigureAwait(true);
        if (session is null || session.ProfileId != targetProfileId)
        {
            return null;
        }

        var context = await _app.CreateCrossNasConnectionAsync(
            targetProfileId,
            cancellationToken).ConfigureAwait(true);
        try
        {
            var connection = await context.Resolver.DiscoverAsync(
                profile,
                updateStatus: null,
                cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            var repository = DsmRepository.CreateProduction(
                connection.Profile,
                session,
                context.Api,
                connection.Capabilities,
                WindowsProtectedTaskStore.CrossNas);
            await repository.InitializeCrossNasRecoveryAsync().ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (repository.ProfileId != targetProfileId ||
                !repository.CanReceiveCrossNasCopy ||
                !repository.FileMutationAvailability.CanCreateFolder ||
                repository is not IFileLocationsRepository locations)
            {
                context.Dispose();
                return null;
            }

            DsmRepository.RegisterRepository(targetProfileId, repository);
            var lease = new CrossNasTargetRepositoryLease(
                targetProfileId,
                repository,
                context.TakeOwnership(),
                new RepositoryFileCopyMoveFolderSource(
                    targetProfileId,
                    new RepositoryFileBrowserDataSource(repository),
                    locations),
                RemoveCrossNasTargetLease);
            _crossNasTargetLeases[targetProfileId] = lease;
            return new LeasedFileCopyMoveFolderSource(
                lease.FolderSource,
                lease.CreateReference());
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private void RemoveCrossNasTargetLease(CrossNasTargetRepositoryLease lease)
    {
        if (_crossNasTargetLeases.TryGetValue(lease.ProfileId, out var current) &&
            ReferenceEquals(current, lease))
        {
            _crossNasTargetLeases.Remove(lease.ProfileId);
        }
    }

    private void ReleaseCrossNasTargetLeases()
    {
        foreach (var lease in _crossNasTargetLeases.Values.ToArray())
        {
            lease.Dispose();
        }
        _crossNasTargetLeases.Clear();
    }

    private sealed class CrossNasTargetRepositoryLease : IDisposable
    {
        private readonly DsmRepository _repository;
        private readonly HttpClient _httpClient;
        private readonly Action<CrossNasTargetRepositoryLease> _release;
        private int _references;
        private bool _disposed;

        public CrossNasTargetRepositoryLease(
            Guid profileId,
            DsmRepository repository,
            HttpClient httpClient,
            IFileCopyMoveFolderSource folderSource,
            Action<CrossNasTargetRepositoryLease> release)
        {
            ProfileId = profileId;
            _repository = repository;
            _httpClient = httpClient;
            FolderSource = folderSource;
            _release = release;
        }

        public Guid ProfileId { get; }
        public IFileCopyMoveFolderSource FolderSource { get; }

        public IDisposable CreateReference()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Interlocked.Increment(ref _references);
            return new Reference(this);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            DsmRepository.UnregisterRepository(ProfileId, _repository);
            _httpClient.Dispose();
            _release(this);
        }

        private void ReleaseReference()
        {
            if (Interlocked.Decrement(ref _references) <= 0)
            {
                Dispose();
            }
        }

        private sealed class Reference(CrossNasTargetRepositoryLease owner) : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    owner.ReleaseReference();
                }
            }
        }
    }

    private sealed class UnavailableNasDetailsRepository(Guid profileId)
        : INasDetailsRepository
    {
        public Guid ProfileId { get; } = profileId;
        public NasDetailsAvailability Availability { get; } = new(
            NasDetailsAvailabilityStatus.Unavailable,
            new HashSet<NasDetailsReadFeature>());

        public Task<NasDetailsSnapshot> LoadDetailsAsync(
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NasDetailsSection<NasStorageAnalysisSummary>> LoadStorageAnalysisAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new NasDetailsSection<NasStorageAnalysisSummary>(
                NasDetailsSectionStatus.Unavailable,
                [],
                DiagnosticTag: "nas-details.storage-analysis.unavailable"));

        public Task<NasDetailsSection<NasStorageAnalysisSummary>> LoadDeepStorageAnalysisAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new NasDetailsSection<NasStorageAnalysisSummary>(
                NasDetailsSectionStatus.Unavailable,
                [],
                DiagnosticTag: "nas-details.storage-analysis.unavailable"));
    }

    private sealed class UnavailableChatRepository(Guid profileId) : IChatRepository
    {
        public Guid ProfileId { get; } = profileId;
        public ChatAvailability Availability { get; } = new(
            ChatAvailabilityStatus.Unavailable,
            new HashSet<ChatReadFeature>());

        public Task<IReadOnlyList<ChatUser>> ListUsersAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChatUser>>([]);

        public Task<IReadOnlyList<ChatUser>> ListConversationMembersAsync(
            string conversationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChatUser>>([]);

        public Task<IReadOnlyList<ChatConversation>> ListConversationsAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChatConversation>>([]);

        public Task<ChatMessagePage> ListMessagesAsync(
            string conversationId,
            string? beforeCursor,
            int limit,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ChatTextSendOutcome> SendTextAsync(
            ChatTextSendRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatTextSendOutcome(
                new MutationResult(
                    1,
                    MutationResultStatus.Unsupported,
                    "chatTextSend",
                    submitted: false,
                    requiresRefresh: false,
                    new MutationResultCounts(0, 1, 0),
                    MutationErrorCategory.Unsupported,
                    localizationKey: "chat.text-send.unsupported",
                    diagnosticTag: "chat.text-send.unavailable"),
                request.ConversationId,
                request.ClientRequestId,
                null));
    }

    private sealed class UnavailableDownloadStationRepository(Guid profileId)
        : IDownloadStationRepository
    {
        public Guid ProfileId { get; } = profileId;
        public DownloadStationAvailability Availability { get; } = new(
            DownloadStationAvailabilityStatus.Unavailable,
            new HashSet<DownloadStationReadFeature>());

        public Task<DownloadTaskPage> ListTasksAsync(
            int offset,
            int limit,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DownloadStationSnapshot> LoadSnapshotAsync(
            int offset,
            int limit,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DownloadTaskControlOutcome> ControlTaskAsync(
            DownloadTaskControlRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DownloadTaskControlOutcome(
                new MutationResult(
                    1,
                    MutationResultStatus.Unsupported,
                    request.Action switch
                    {
                        DownloadTaskControlAction.Pause => "downloadPause",
                        DownloadTaskControlAction.Resume => "downloadResume",
                        DownloadTaskControlAction.FinishSeeding => "downloadFinishSeeding",
                        _ => "downloadControl",
                    },
                    submitted: false,
                    requiresRefresh: false,
                    counts: new MutationResultCounts(0, 1, 0),
                    MutationErrorCategory.Unsupported,
                    localizationKey: "download-station.control.unsupported",
                    diagnosticTag: "download-station.control.unavailable"),
                request.Task.Id,
                null));
    }

    private sealed class UnavailableFilePreviewRepository(Guid profileId)
        : IFilePreviewRepository
    {
        public Guid ProfileId { get; } = profileId;

        public FileTextEditAvailability GetTextEditAvailability() => new(
            CanEdit: false,
            CanFormat: false,
            SupportedExtensions: Array.Empty<string>());

        public Task<string> DownloadTextContentAsync(
            string path,
            long maxBytes,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MutationResult> SaveTextContentAsync(
            string path,
            string content,
            string originalContent,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> FormatTextContentAsync(
            string text,
            TextFormatKind kind,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<FileRangeReadResult> ReadFileRangeResultAsync(
            string remotePath,
            long offset,
            long length,
            string? expectedContentVersion = null,
            long? expectedTotalLength = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public FileMD5Availability MD5Availability => new(CanCalculate: false);

        public Task<string> CalculateMD5Async(
            string path,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class UnavailableVirtualMachineManagerRepository(Guid profileId)
        : IVirtualMachineManagerRepository
    {
        public Guid ProfileId { get; } = profileId;
        public VirtualMachineManagerAvailability Availability { get; } = new(
            VirtualMachineManagerAvailabilityStatus.Unavailable,
            new HashSet<VirtualMachineManagerReadFeature>());

        public Task<VirtualMachineManagerSnapshot> LoadSnapshotAsync(
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class UnavailableContainerManagerRepository(Guid profileId)
        : IContainerManagerRepository
    {
        public Guid ProfileId { get; } = profileId;
        public ContainerManagerAvailability Availability { get; } = new(
            ContainerManagerAvailabilityStatus.Unavailable,
            new HashSet<ContainerManagerReadFeature>());

        public Task<ContainerManagerSnapshot> LoadSnapshotAsync(
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
