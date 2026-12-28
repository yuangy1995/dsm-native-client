using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;

namespace LanStash.App.Features.NasAdmin;

/// <summary>计划任务列表行展示模型（全本地化类型/状态/下次触发时间，零硬编码英文）。</summary>
public sealed class TaskRowItem
{
    public NasScheduledTaskItem Item { get; }
    public string Name => Item.Name;
    public bool IsEnabled => Item.Enabled;
    public bool IsDisabled => !Item.Enabled;
    public bool CanRun => Item.CanRun;
    public bool CanEdit => Item.CanEdit;
    public bool CanDelete => Item.CanDelete;
    public string EnabledLabel { get; }
    public string ToggleButtonLabel { get; }
    public string Subtitle { get; }
    public string NextTriggerLine { get; }
    public bool HasNextTrigger { get; }

    public TaskRowItem(NasScheduledTaskItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        EnabledLabel = l10n.GetString(item.Enabled ? "AdminStatusEnabled" : "AdminStatusDisabled");
        ToggleButtonLabel = l10n.GetString(item.Enabled ? "AdminTaskDisableButton" : "AdminTaskEnableButton");

        var localizedType = FormatTaskType(item.TaskType, l10n);
        var actionSummary = FormatTaskAction(item.Action, l10n);
        Subtitle = l10n.Format("AdminTaskRowSubtitleFormat", localizedType, item.Owner, actionSummary);

        var formattedTrigger = FormatNextTrigger(item.NextTriggerTime, l10n);
        HasNextTrigger = !string.IsNullOrWhiteSpace(formattedTrigger);
        NextTriggerLine = HasNextTrigger
            ? l10n.Format("AdminTaskNextTriggerFormat", formattedTrigger)
            : string.Empty;
    }

    private static string FormatTaskType(string? rawType, LocalizationService l10n)
    {
        var (key, fallback) = NasTaskDisplayRules.ClassifyTaskType(rawType);
        return !string.IsNullOrEmpty(key) ? l10n.GetString(key) : (fallback ?? l10n.GetString("AdminTaskTypeGeneric"));
    }

    private static string FormatTaskAction(string? rawAction, LocalizationService l10n)
    {
        var (key, fallback) = NasTaskDisplayRules.ClassifyTaskAction(rawAction);
        return !string.IsNullOrEmpty(key) ? l10n.GetString(key) : (fallback ?? l10n.GetString("AdminTaskActionDefault"));
    }

    private static string FormatNextTrigger(string? rawTrigger, LocalizationService l10n)
    {
        var (key, fallback) = NasTaskDisplayRules.ClassifyNextTrigger(rawTrigger);
        return !string.IsNullOrEmpty(key) ? l10n.GetString(key) : (fallback ?? string.Empty);
    }
}

/// <summary>用户与群组统一行展示模型（执行当前账号及保留系统账号删除保护，按状态区分徽章语义色）。</summary>
public sealed class AccountRowItem
{
    public bool IsUser { get; }
    public NasUserItem? User { get; }
    public NasGroupItem? Group { get; }
    public string Name { get; }
    public string Detail { get; }
    public string BadgeText { get; }
    public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeText);
    public bool IsBadgeSuccess { get; }
    public bool IsBadgeAccent { get; }
    public bool IsBadgeWarning { get; }
    public bool IsBadgeNeutral { get; }
    public bool CanDelete { get; }

    public AccountRowItem(NasUserItem user, string? currentUsername)
    {
        IsUser = true;
        User = user;
        Name = user.Name;
        CanDelete = NasAccountRules.CanDeleteUser(user.Name, currentUsername);

        var l10n = LocalizationService.Current;
        var isSelf = !string.IsNullOrWhiteSpace(currentUsername) &&
                     string.Equals(user.Name, currentUsername, StringComparison.OrdinalIgnoreCase);

        if (isSelf)
        {
            BadgeText = l10n.GetString("AdminAccountBadgeCurrentUser");
            IsBadgeAccent = true;
        }
        else if (NasAccountRules.IsReservedUser(user.Name))
        {
            BadgeText = l10n.GetString("AdminAccountBadgeSystem");
            IsBadgeNeutral = true;
        }
        else if (user.ExpiryState == NasUserExpiryState.Now)
        {
            BadgeText = l10n.GetString("AdminAccountExpiryNow");
            IsBadgeNeutral = true;
        }
        else if (user.ExpiryState == NasUserExpiryState.ScheduledDate)
        {
            BadgeText = l10n.Format("AdminAccountExpiryDateFormat", user.ExpiryRawValue);
            IsBadgeWarning = true;
        }
        else
        {
            BadgeText = l10n.GetString("AdminAccountExpiryNormal");
            IsBadgeSuccess = true;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(user.Description)) parts.Add(user.Description);
        if (!string.IsNullOrWhiteSpace(user.Email)) parts.Add(user.Email);
        Detail = parts.Count > 0 ? string.Join("  ·  ", parts) : l10n.GetString("AdminAccountNoDescription");
    }

    public AccountRowItem(NasGroupItem group)
    {
        IsUser = false;
        Group = group;
        Name = group.Name;
        CanDelete = NasAccountRules.CanDeleteGroup(group.Name);

        var l10n = LocalizationService.Current;
        if (NasAccountRules.IsReservedGroup(group.Name))
        {
            BadgeText = l10n.GetString("AdminAccountBadgeSystem");
            IsBadgeNeutral = true;
        }
        else
        {
            BadgeText = string.Empty;
        }

        Detail = string.IsNullOrWhiteSpace(group.Description)
            ? l10n.GetString("AdminAccountNoDescription")
            : group.Description;
    }
}

/// <summary>
/// NAS 管理三大高交互业务控制台：套件中心（5 标签 + 响应式自适应网格 + SPK/设置/源）、
/// 计划任务（完整 CRUD + 历史与 stdout/stderr 输出）与账号群组（保护当前与系统保留账号）。
/// </summary>
public sealed partial class NasAdminView
{
    private const int MaxPackageIconCacheEntries = 256;

    private readonly ObservableCollection<TaskRowItem> _taskRows = [];
    private readonly ObservableCollection<AccountRowItem> _visibleAccountRows = [];

    private readonly Dictionary<string, Bitmap> _packageIconCache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _packageIconLru = new();
    private readonly SemaphoreSlim _packageIconSemaphore = new(8, 8);
    private CancellationTokenSource? _packageIconLoadCts;

    private NasPackageCatalogSnapshot? _packageCatalogSnapshot;
    private IReadOnlyList<NasPackageCatalogEntry> _allPackages = [];
    private IReadOnlyList<NasUserItem> _allUsers = [];
    private IReadOnlyList<NasGroupItem> _allGroups = [];

    private NasPackageTab _activePackageTab = NasPackageTab.Installed;
    private string _selectedPackageCategoryId = string.Empty;
    private bool _updatingPackageCategoryCombo;
    private string _packageViewMode = "Grid";
    private string? _activeDownloadTaskId;
    private bool _isPackageOperationRunning;
    private string _accountsScope = "Users";

    private void CancelPackageIconLoads()
    {
        var old = Interlocked.Exchange(ref _packageIconLoadCts, null);
        if (old is not null)
        {
            try { old.Cancel(); } catch { }
            old.Dispose();
        }
    }

    private void DisposePackageIconResources()
    {
        CancelPackageIconLoads();
        foreach (var bmp in _packageIconCache.Values)
        {
            bmp.Dispose();
        }

        _packageIconCache.Clear();
        _packageIconLru.Clear();
        _packageIconSemaphore.Dispose();
    }

    // ---- 15. 套件中心（真实图标 + 统一目录合并 + DSM 7.2.1 升级流水线） ----

    private Task LoadPackagesPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation) =>
        LoadPackagesPageAsync(repo, p, c, s, generation, forceReload: false);

    private async Task LoadPackagesPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation, bool forceReload)
    {
        var snapshot = await repo.LoadPackageCatalogSnapshotAsync(p, c, s, forceReload);
        if (generation != _loadGeneration) return;

        _packageCatalogSnapshot = snapshot;
        SyncPackageCategoryPicker(snapshot.Categories);
        SelectCurrentTabPackageList();
        UpdatePackageTabButtons();
        RenderPackageCards();
    }

    private void SelectCurrentTabPackageList()
    {
        if (_packageCatalogSnapshot is null)
        {
            _allPackages = [];
            return;
        }

        _allPackages = _activePackageTab switch
        {
            NasPackageTab.Installed => _packageCatalogSnapshot.Installed,
            NasPackageTab.All => _packageCatalogSnapshot.All,
            NasPackageTab.Updates => _packageCatalogSnapshot.Updates,
            NasPackageTab.Beta => _packageCatalogSnapshot.Beta,
            NasPackageTab.Community => _packageCatalogSnapshot.Community,
            _ => _packageCatalogSnapshot.All,
        };
    }

    private void SyncPackageCategoryPicker(IReadOnlyList<NasPackageCategory> categories)
    {
        var l10n = LocalizationService.Current;
        var options = new List<AdminComboOption>
        {
            new(string.Empty, l10n.GetString("AdminPkgCategoryAll")),
        };
        foreach (var cat in categories)
        {
            options.Add(new AdminComboOption(cat.Id, cat.Name));
        }

        _updatingPackageCategoryCombo = true;
        try
        {
            PackageCategoryCombo.ItemsSource = options;
            var idx = options.FindIndex(o => string.Equals(o.Value, _selectedPackageCategoryId, StringComparison.Ordinal));
            PackageCategoryCombo.SelectedIndex = idx >= 0 ? idx : 0;
            if (idx < 0) _selectedPackageCategoryId = string.Empty;
        }
        finally
        {
            _updatingPackageCategoryCombo = false;
        }
    }

    private void PackageTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<NasPackageTab>(tag, out var tab)) return;
        if (_activePackageTab == tab) return;
        _activePackageTab = tab;
        if (_packageCatalogSnapshot is not null)
        {
            SelectCurrentTabPackageList();
            UpdatePackageTabButtons();
            RenderPackageCards();
        }
        else
        {
            UpdatePackageTabButtons();
            _ = LoadActivePaneAsync();
        }
    }

    private async void PkgForceRefreshButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _isPackageOperationRunning) return;
        var generation = Interlocked.Increment(ref _loadGeneration);
        HideAllPanels();
        LoadingPanel.IsVisible = true;
        RefreshButton.IsEnabled = false;
        try
        {
            await LoadPackagesPageAsync(
                AppRuntimeServices.Current.NasAdminRepository,
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                generation,
                forceReload: true);
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;
            HideAllPanels();
            ErrorText.Text = LocalizationService.Current.GetErrorMessage(ex);
            ErrorPanel.IsVisible = true;
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                LoadingPanel.IsVisible = false;
                RefreshButton.IsEnabled = !_isMutating;
            }
        }
    }

    private void UpdatePackageTabButtons()
    {
        var l10n = LocalizationService.Current;
        var snap = _packageCatalogSnapshot;

        PkgTabInstalledBtn.Content = snap is not null
            ? l10n.Format("AdminPkgTabCompactFormat", l10n.GetString("AdminPkgTabInstalled"), snap.Installed.Count)
            : l10n.GetString("AdminPkgTabInstalled");
        PkgTabAllBtn.Content = snap is not null
            ? l10n.Format("AdminPkgTabCompactFormat", l10n.GetString("AdminPkgTabAll"), snap.All.Count)
            : l10n.GetString("AdminPkgTabAll");
        PkgTabBetaBtn.Content = snap is not null
            ? l10n.Format("AdminPkgTabCompactFormat", l10n.GetString("AdminPkgTabBeta"), snap.Beta.Count)
            : l10n.GetString("AdminPkgTabBeta");
        PkgTabCommunityBtn.Content = snap is not null
            ? l10n.Format("AdminPkgTabCompactFormat", l10n.GetString("AdminPkgTabCommunity"), snap.Community.Count)
            : l10n.GetString("AdminPkgTabCommunity");

        var updateCount = snap?.Updates.Count ?? 0;
        PkgTabUpdatesLabel.Text = l10n.GetString("AdminPkgTabUpdates");
        PkgUpdatesCountBadgeText.Text = updateCount.ToString();
        PkgUpdatesCountBadge.IsVisible = updateCount > 0;

        UpdateAllPackagesButton.IsVisible = _activePackageTab == NasPackageTab.Updates && updateCount > 0;
        UpdateAllPackagesButton.IsEnabled = !_isPackageOperationRunning && !_isMutating;

        PkgTabInstalledBtn.Classes.Set("active", _activePackageTab == NasPackageTab.Installed);
        PkgTabAllBtn.Classes.Set("active", _activePackageTab == NasPackageTab.All);
        PkgTabUpdatesBtn.Classes.Set("active", _activePackageTab == NasPackageTab.Updates);
        PkgTabBetaBtn.Classes.Set("active", _activePackageTab == NasPackageTab.Beta);
        PkgTabCommunityBtn.Classes.Set("active", _activePackageTab == NasPackageTab.Community);
    }

    private void PackageSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => RenderPackageCards();

    private void PackageCategoryCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingPackageCategoryCombo) return;
        _selectedPackageCategoryId = (PackageCategoryCombo.SelectedItem as AdminComboOption)?.Value ?? string.Empty;
        RenderPackageCards();
    }

    private void PackageViewMode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode } || _packageViewMode == mode) return;
        _packageViewMode = mode;
        PkgViewGridBtn.Classes.Set("active", _packageViewMode == "Grid");
        PkgViewListBtn.Classes.Set("active", _packageViewMode == "List");
        RenderPackageCards();
    }

    private void PackagesScrollHost_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_activePane == NasAdminPane.Packages && PackagesPanel.IsVisible)
        {
            UpdatePackageCardWidths();
        }
    }

    private void RenderPackageCards()
    {
        if (_activePane != NasAdminPane.Packages) return;
        var l10n = LocalizationService.Current;
        var keyword = (PackageSearchBox.Text ?? string.Empty).Trim();

        CancelPackageIconLoads();
        _packageIconLoadCts = new CancellationTokenSource();
        var iconCt = _packageIconLoadCts.Token;

        IEnumerable<NasPackageCatalogEntry> query = _allPackages;
        if (!string.IsNullOrEmpty(_selectedPackageCategoryId))
        {
            query = query.Where(pkg => pkg.Categories.Contains(_selectedPackageCategoryId, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(keyword))
        {
            query = query.Where(pkg =>
                pkg.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                pkg.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                pkg.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.ToList();

        PackagesWrapPanel.Children.Clear();
        PkgCommunityNoticeBanner.IsVisible = _activePackageTab == NasPackageTab.Community &&
                                             _packageCatalogSnapshot is { CommunityAvailable: false };

        HideAllPanels();
        PackagesPanel.IsVisible = true;

        if (_allPackages.Count == 0)
        {
            EmptyStateText.Text = _activePackageTab switch
            {
                NasPackageTab.Updates => l10n.GetString("AdminPkgUpdatesEmptyState"),
                NasPackageTab.Community => l10n.GetString("AdminPkgCommunityEmptyState"),
                NasPackageTab.Beta => l10n.GetString("AdminPkgBetaEmptyState"),
                _ => l10n.GetString("AdminPkgEmptyState"),
            };
            EmptyStatePanel.Margin = new Thickness(0, 52, 0, 0);
            EmptyStatePanel.IsVisible = true;
            return;
        }

        if (filtered.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
            return;
        }

        var isListMode = _packageViewMode == "List";
        var cardWidth = isListMode ? ComputePackageListRowWidth() : ComputeAdaptivePackageCardWidth();
        var pendingIcons = new List<(NasPackageCatalogEntry Pkg, Image TargetImage, Border FallbackTile)>(filtered.Count);

        foreach (var pkg in filtered)
        {
            var card = isListMode
                ? BuildPackageListRow(pkg, cardWidth, out var logoImg, out var fallbackTile)
                : BuildPackageCard(pkg, cardWidth, out logoImg, out fallbackTile);
            PackagesWrapPanel.Children.Add(card);
            pendingIcons.Add((pkg, logoImg, fallbackTile));
        }

        // 卡片渲染完成后在后台有界并发加载真实套件 Logo，绝不阻塞列表首屏渲染。
        foreach (var (pkg, targetImage, fallbackTile) in pendingIcons)
        {
            _ = LoadPackageLogoIntoControlAsync(pkg, targetImage, fallbackTile, iconCt);
        }
    }

    private double ComputeAdaptivePackageCardWidth()
    {
        var viewportWidth = PackagesScrollHost.Bounds.Width;
        if (viewportWidth <= 100) viewportWidth = 760;
        var usable = Math.Max(280, viewportWidth - 28);
        const double gap = 12;
        var columns = Math.Max(1, (int)((usable + gap) / 316));
        return Math.Floor((usable - (columns - 1) * gap) / columns);
    }

    private double ComputePackageListRowWidth()
    {
        var viewportWidth = PackagesScrollHost.Bounds.Width;
        if (viewportWidth <= 100) viewportWidth = 760;
        return Math.Max(320, viewportWidth - 28);
    }

    private void UpdatePackageCardWidths()
    {
        var width = _packageViewMode == "List" ? ComputePackageListRowWidth() : ComputeAdaptivePackageCardWidth();
        foreach (var child in PackagesWrapPanel.Children)
        {
            if (child is Border border)
            {
                border.Width = width;
            }
        }
    }

    private Control BuildPackageLogoFrame(
        NasPackageCatalogEntry pkg, bool large, out Image logoImage, out Border fallbackTile)
    {
        var size = large ? 56 : 44;
        var iconSize = large ? 26 : 20;
        var tileClass = large ? "admin-pkg-icon-tile-lg" : "admin-pkg-icon-tile";

        var glyph = new PathIcon
        {
            Width = iconSize,
            Height = iconSize,
            Data = MacIcons.Parse(ResolvePackageFallbackIconData(pkg.Id)),
        };
        glyph.Classes.Add("admin-pkg-fallback-glyph");

        fallbackTile = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(large ? 12 : 10),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = glyph,
        };
        fallbackTile.Classes.Add(tileClass);
        if (large)
        {
            var tile = fallbackTile;
            // 模态详情窗位于独立 Window 视觉树，通过主题资源实时绑定占位底色与图标色。
            void ApplyModalTileTheme()
            {
                tile.Background = ResolveDynamicBrush("LanStashAccentSoftBrush");
                tile.BorderBrush = ResolveDynamicBrush("LanStashCardBorderBrush");
                glyph.Foreground = ResolveDynamicBrush("LanStashAccentTextBrush");
            }

            ApplyModalTileTheme();
            tile.ActualThemeVariantChanged += (_, _) => ApplyModalTileTheme();
        }

        logoImage = new Image
        {
            Width = size,
            Height = size,
            Stretch = Stretch.UniformToFill,
            IsVisible = false,
        };

        var clipBorder = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(large ? 12 : 10),
            ClipToBounds = true,
            Child = logoImage,
        };

        var container = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        container.Children.Add(fallbackTile);
        container.Children.Add(clipBorder);

        var cacheKey = BuildPackageIconCacheKey(pkg);
        if (_packageIconCache.TryGetValue(cacheKey, out var cached))
        {
            TouchPackageIconCacheKey(cacheKey);
            logoImage.Source = cached;
            logoImage.IsVisible = true;
            fallbackTile.IsVisible = false;
        }

        return container;
    }

    private static string ResolvePackageFallbackIconData(string packageId)
    {
        var id = (packageId ?? string.Empty).Trim().ToLowerInvariant();
        if (id.Contains("photo", StringComparison.Ordinal)) return MacIcons.Photo;
        if (id.Contains("container", StringComparison.Ordinal) || id.Contains("docker", StringComparison.Ordinal)) return MacIcons.Container;
        if (id.Contains("virtual", StringComparison.Ordinal)) return MacIcons.VirtualMachine;
        if (id.Contains("download", StringComparison.Ordinal)) return MacIcons.Download;
        if (id.Contains("file", StringComparison.Ordinal)) return MacIcons.Folder;
        if (id.Contains("chat", StringComparison.Ordinal) || id.Contains("mail", StringComparison.Ordinal)) return MacIcons.Chat;
        if (id.Contains("backup", StringComparison.Ordinal) || id.Contains("snapshot", StringComparison.Ordinal)) return MacIcons.Archive;
        if (id.Contains("audio", StringComparison.Ordinal)) return MacIcons.Audio;
        if (id.Contains("video", StringComparison.Ordinal) || id.Contains("media", StringComparison.Ordinal)) return MacIcons.Video;
        if (id.Contains("drive", StringComparison.Ordinal) || id.Contains("cloud", StringComparison.Ordinal) || id.Contains("web", StringComparison.Ordinal)) return MacIcons.Globe;
        if (id.Contains("smb", StringComparison.Ordinal) || id.Contains("dns", StringComparison.Ordinal) || id.Contains("vpn", StringComparison.Ordinal)) return MacIcons.Transfer;
        if (id.Contains("security", StringComparison.Ordinal) || id.Contains("antivirus", StringComparison.Ordinal) || id.Contains("oauth", StringComparison.Ordinal)) return MacIcons.Shield;
        if (id.Contains("log", StringComparison.Ordinal)) return MacIcons.Log;
        if (id.Contains("node", StringComparison.Ordinal) || id.Contains("python", StringComparison.Ordinal) || id.Contains("git", StringComparison.Ordinal) || id.Contains("php", StringComparison.Ordinal)) return MacIcons.Code;
        return MacIcons.Layers;
    }

    private string BuildPackageIconCacheKey(NasPackageCatalogEntry pkg)
    {
        var profileId = _workspace?.SavedProfile.Id.ToString("N") ?? "none";
        var ver = !string.IsNullOrWhiteSpace(pkg.InstalledVersion) ? pkg.InstalledVersion : pkg.Version;
        return $"{profileId}:{pkg.Id}:{ver}";
    }

    private void TouchPackageIconCacheKey(string key)
    {
        var node = _packageIconLru.Find(key);
        if (node is not null)
        {
            _packageIconLru.Remove(node);
            _packageIconLru.AddLast(node);
        }
    }

    private void StorePackageIconInCache(string key, Bitmap bitmap)
    {
        if (_packageIconCache.TryGetValue(key, out var existing))
        {
            if (ReferenceEquals(existing, bitmap)) return;
            existing.Dispose();
            _packageIconCache[key] = bitmap;
            TouchPackageIconCacheKey(key);
            return;
        }

        while (_packageIconCache.Count >= MaxPackageIconCacheEntries && _packageIconLru.First is { } oldest)
        {
            var oldestKey = oldest.Value;
            _packageIconLru.RemoveFirst();
            if (_packageIconCache.Remove(oldestKey, out var evicted))
            {
                evicted.Dispose();
            }
        }

        _packageIconCache[key] = bitmap;
        _packageIconLru.AddLast(key);
    }

    private async Task LoadPackageLogoIntoControlAsync(
        NasPackageCatalogEntry pkg, Image logoImage, Border fallbackTile, CancellationToken ct)
    {
        if (_workspace is null || _disposed || ct.IsCancellationRequested) return;
        var cacheKey = BuildPackageIconCacheKey(pkg);
        if (_packageIconCache.ContainsKey(cacheKey)) return;

        var acquired = false;
        try
        {
            await _packageIconSemaphore.WaitAsync(ct);
            acquired = true;
            if (_disposed || ct.IsCancellationRequested) return;

            var isInstalled = !string.IsNullOrWhiteSpace(pkg.InstalledVersion);
            var version = isInstalled ? pkg.InstalledVersion : pkg.Version;
            var bytes = await AppRuntimeServices.Current.NasAdminRepository.GetPackageIconBytesAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                pkg.Id,
                version,
                isInstalled,
                pkg.ThumbnailUrls,
                pkg.InlineIconBase64,
                size: 128,
                ct: ct);

            if (bytes is null || bytes.Length == 0 || _disposed || ct.IsCancellationRequested) return;

            Bitmap? decoded = null;
            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                decoded = Bitmap.DecodeToWidth(ms, 128);
            }
            catch
            {
                decoded?.Dispose();
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    decoded.Dispose();
                    return;
                }

                StorePackageIconInCache(cacheKey, decoded);
                logoImage.Source = _packageIconCache[cacheKey];
                logoImage.IsVisible = true;
                fallbackTile.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
            // 标签切换或视图销毁时静默取消。
        }
        catch
        {
            // 单个图标加载失败保留精美矢量占位图标，不阻断页面。
        }
        finally
        {
            if (acquired && !_disposed)
            {
                try { _packageIconSemaphore.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private Control BuildPackageCard(
        NasPackageCatalogEntry pkg, double width, out Image logoImage, out Border fallbackTile)
    {
        var l10n = LocalizationService.Current;
        var isInstalled = !string.IsNullOrWhiteSpace(pkg.InstalledVersion);
        var isRunning = string.Equals(pkg.Status, "running", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pkg.Status, "active", StringComparison.OrdinalIgnoreCase);

        var (badgeText, badgeClass) = ResolvePackageBadge(pkg, isInstalled, isRunning, l10n);
        var badge = CreateStatusBadge(badgeText, badgeClass);

        var logoFrame = BuildPackageLogoFrame(pkg, large: false, out logoImage, out fallbackTile);

        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        var titleBlock = new TextBlock
        {
            Text = pkg.Name,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(titleBlock, 0);
        Grid.SetColumn(badge, 1);
        titleRow.Children.Add(titleBlock);
        titleRow.Children.Add(badge);

        var metaText = FormatPackageMetaWithoutSize(pkg, isInstalled, l10n);
        var subRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var subText = new TextBlock
        {
            Text = metaText,
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        subText.Classes.Add("mac-muted");
        ToolTip.SetTip(subText, FormatPackageSubline(pkg, isInstalled, l10n));
        Grid.SetColumn(subText, 0);
        subRow.Children.Add(subText);

        if (pkg.FileSizeBytes is > 0)
        {
            var sizeText = new TextBlock
            {
                Text = DisplayFormatters.FormatBytes(pkg.FileSizeBytes.Value),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sizeText.Classes.Add("mac-muted");
            Grid.SetColumn(sizeText, 1);
            subRow.Children.Add(sizeText);
        }

        var metaColumn = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        metaColumn.Children.Add(titleRow);
        metaColumn.Children.Add(subRow);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 11 };
        Grid.SetColumn(logoFrame, 0);
        Grid.SetColumn(metaColumn, 1);
        header.Children.Add(logoFrame);
        header.Children.Add(metaColumn);

        var descText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(pkg.Description) ? l10n.GetString("AdminPkgNoDescription") : pkg.Description,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MinHeight = 34,
        };
        descText.Classes.Add("mac-muted");

        var actionsRow = BuildPackageActionButtons(pkg, isInstalled, isRunning, l10n);

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(header);
        body.Children.Add(descText);
        body.Children.Add(actionsRow);

        var card = new Border
        {
            Width = width,
            Padding = new Thickness(14, 12),
            Margin = new Thickness(0, 0, 12, 12),
            Child = body,
        };
        card.Classes.Add("mac-card");
        card.DoubleTapped += (_, _) => _ = ShowPackageDetailModalAsync(pkg);
        return card;
    }

    private Control BuildPackageListRow(
        NasPackageCatalogEntry pkg, double width, out Image logoImage, out Border fallbackTile)
    {
        var l10n = LocalizationService.Current;
        var isInstalled = !string.IsNullOrWhiteSpace(pkg.InstalledVersion);
        var isRunning = string.Equals(pkg.Status, "running", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pkg.Status, "active", StringComparison.OrdinalIgnoreCase);

        var (badgeText, badgeClass) = ResolvePackageBadge(pkg, isInstalled, isRunning, l10n);
        var logoFrame = BuildPackageLogoFrame(pkg, large: false, out logoImage, out fallbackTile);

        var infoStack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var titleLine = new WrapPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(new TextBlock
        {
            Text = pkg.Name,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
        });
        titleLine.Children.Add(CreateStatusBadge(badgeText, badgeClass));
        infoStack.Children.Add(titleLine);

        var subLine = new TextBlock
        {
            Text = FormatPackageSubline(pkg, isInstalled, l10n),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        subLine.Classes.Add("mac-muted");
        infoStack.Children.Add(subLine);

        if (!string.IsNullOrWhiteSpace(pkg.Description))
        {
            var descLine = new TextBlock
            {
                Text = pkg.Description,
                FontSize = 12,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            descLine.Classes.Add("mac-muted");
            infoStack.Children.Add(descLine);
        }

        var actionsRow = BuildPackageActionButtons(pkg, isInstalled, isRunning, l10n);
        actionsRow.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        Grid.SetColumn(logoFrame, 0);
        Grid.SetColumn(infoStack, 1);
        Grid.SetColumn(actionsRow, 2);
        grid.Children.Add(logoFrame);
        grid.Children.Add(infoStack);
        grid.Children.Add(actionsRow);

        var row = new Border
        {
            Width = width,
            Padding = new Thickness(14, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid,
        };
        row.Classes.Add("mac-card");
        row.DoubleTapped += (_, _) => _ = ShowPackageDetailModalAsync(pkg);
        return row;
    }

    private StackPanel BuildPackageActionButtons(
        NasPackageCatalogEntry pkg, bool isInstalled, bool isRunning, LocalizationService l10n)
    {
        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var detailBtn = new Button { Content = l10n.GetString("AdminPkgDetailsButton") };
        detailBtn.Classes.Add("mac-secondary");
        detailBtn.Click += (_, _) => _ = ShowPackageDetailModalAsync(pkg);
        actionsRow.Children.Add(detailBtn);

        if (!isInstalled)
        {
            var installBtn = new Button { Content = l10n.GetString("AdminPkgInstallButton"), IsEnabled = !_isPackageOperationRunning };
            installBtn.Classes.Add("mac-primary");
            installBtn.Click += (_, _) => _ = RunPackageInstallOrUpgradeFlowAsync([pkg]);
            actionsRow.Children.Add(installBtn);
        }
        else if (pkg.HasUpgrade)
        {
            var upgradeBtn = new Button { Content = l10n.GetString("AdminPkgUpgradeButton"), IsEnabled = !_isPackageOperationRunning };
            upgradeBtn.Classes.Add("mac-primary");
            upgradeBtn.Click += (_, _) => _ = RunPackageInstallOrUpgradeFlowAsync([pkg]);
            actionsRow.Children.Add(upgradeBtn);
        }
        else if (pkg.Startable)
        {
            var ctrlBtn = new Button
            {
                Content = l10n.GetString(isRunning ? "ContainersStopButton.Content" : "ContainersStartButton.Content"),
                IsEnabled = !_isPackageOperationRunning,
            };
            ctrlBtn.Classes.Add(isRunning ? "mac-danger" : "mac-primary");
            ctrlBtn.Click += (_, _) => _ = ControlPackageWithConfirmAsync(pkg, start: !isRunning);
            actionsRow.Children.Add(ctrlBtn);
        }

        return actionsRow;
    }

    private static (string BadgeText, string BadgeClass) ResolvePackageBadge(
        NasPackageCatalogEntry pkg, bool isInstalled, bool isRunning, LocalizationService l10n) =>
        isInstalled
            ? (pkg.HasUpgrade
                ? (l10n.GetString("AdminPkgStatusUpgradable"), "admin-badge-warning")
                : isRunning
                    ? (l10n.GetString("StatusRunning"), "admin-badge-success")
                    : (l10n.GetString("StatusStopped"), "admin-badge-neutral"))
            : (l10n.GetString("AdminPkgStatusAvailable"), "admin-badge-accent");

    private static string FormatPackageMetaWithoutSize(NasPackageCatalogEntry pkg, bool isInstalled, LocalizationService l10n)
    {
        var hasDistinctUpgradeVersion = isInstalled &&
                                        pkg.HasUpgrade &&
                                        !string.IsNullOrWhiteSpace(pkg.Version) &&
                                        !string.Equals(pkg.Version, pkg.InstalledVersion, StringComparison.OrdinalIgnoreCase);
        var versionText = hasDistinctUpgradeVersion
            ? l10n.Format("AdminPkgVersionUpgradeFormat", pkg.InstalledVersion!, pkg.Version)
            : (pkg.InstalledVersion ?? pkg.Version);

        var parts = new List<string> { versionText };
        var publisher = !string.IsNullOrWhiteSpace(pkg.Distributor) ? pkg.Distributor : pkg.Maintainer;
        if (!string.IsNullOrWhiteSpace(publisher)) parts.Add(publisher);
        return string.Join("  ·  ", parts);
    }

    private static string FormatPackageSubline(NasPackageCatalogEntry pkg, bool isInstalled, LocalizationService l10n)
    {
        var baseText = FormatPackageMetaWithoutSize(pkg, isInstalled, l10n);
        return pkg.FileSizeBytes is > 0
            ? $"{baseText}  ·  {DisplayFormatters.FormatBytes(pkg.FileSizeBytes.Value)}"
            : baseText;
    }

    private async Task ShowPackageDetailModalAsync(NasPackageCatalogEntry pkg)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var isInstalled = !string.IsNullOrWhiteSpace(pkg.InstalledVersion);
        var isRunning = string.Equals(pkg.Status, "running", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pkg.Status, "active", StringComparison.OrdinalIgnoreCase);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 16) };

        // 顶部 56x56 真实 Logo + 标题与独立模态窗内着色状态胶囊
        var logoFrame = BuildPackageLogoFrame(pkg, large: true, out var modalLogo, out var modalFallback);
        using var modalIconCts = new CancellationTokenSource();
        _ = LoadPackageLogoIntoControlAsync(pkg, modalLogo, modalFallback, modalIconCts.Token);

        var (badgeText, badgeClass) = ResolvePackageBadge(pkg, isInstalled, isRunning, l10n);
        var headerRight = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var titleWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        titleWrap.Children.Add(new TextBlock { Text = pkg.Name, FontSize = 16, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center });
        titleWrap.Children.Add(CreateModalStatusBadge(badgeText, badgeClass));
        headerRight.Children.Add(titleWrap);
        var subLine = new TextBlock { Text = FormatPackageSubline(pkg, isInstalled, l10n), FontSize = 12 };
        subLine.Classes.Add("mac-muted");
        headerRight.Children.Add(subLine);

        var heroGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14 };
        Grid.SetColumn(logoFrame, 0);
        Grid.SetColumn(headerRight, 1);
        heroGrid.Children.Add(logoFrame);
        heroGrid.Children.Add(headerRight);
        body.Children.Add(heroGrid);

        var (infoCard, infoRows) = SettingsFormBuilder.CreateSectionCard(string.Empty);
        SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldId"), pkg.Id);
        if (isInstalled)
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldInstalledVersion"), pkg.InstalledVersion!);
        }

        if (!string.IsNullOrWhiteSpace(pkg.Version))
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldVersion"), pkg.Version);
        }

        if (isInstalled)
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldStatus"), LocalizeHealthStatus(pkg.Status));
        }

        var sourceLabel = pkg.IsBeta
            ? l10n.GetString("AdminPkgSourceBeta")
            : pkg.IsCommunity
                ? l10n.GetString("AdminPkgSourceCommunity")
                : l10n.GetString("AdminPkgSourceOfficial");
        SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldSource"), sourceLabel);

        if (!string.IsNullOrWhiteSpace(pkg.Distributor))
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldDistributor"), pkg.Distributor);
        }

        if (!string.IsNullOrWhiteSpace(pkg.Maintainer))
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldMaintainer"), pkg.Maintainer);
        }

        if (pkg.FileSizeBytes is > 0)
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldSize"), DisplayFormatters.FormatBytes(pkg.FileSizeBytes.Value));
        }

        if (!string.IsNullOrWhiteSpace(pkg.InstallType))
        {
            var installTypeLabel = pkg.InstallType.Trim().ToLowerInvariant() is "system" or "system_hidden"
                ? l10n.GetString("AdminPkgInstallTypeSystem")
                : l10n.GetString("AdminPkgInstallTypeStandard");
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldInstallType"), installTypeLabel);
        }

        if (pkg.InstalledTimestampUnix is > 0)
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldInstalledAt"), DisplayFormatters.FormatUnixSeconds(pkg.InstalledTimestampUnix.Value));
        }

        if (pkg.DependencyPackageNames.Count > 0)
        {
            SettingsFormBuilder.AddKvRow(infoRows, l10n.GetString("AdminPkgFieldDependencies"), string.Join(", ", pkg.DependencyPackageNames));
        }

        SettingsFormBuilder.FinalizeRows(infoRows);
        body.Children.Add(infoCard);

        // 清洗后的简介
        var descSection = new StackPanel { Spacing = 4 };
        descSection.Children.Add(new TextBlock { Text = l10n.GetString("AdminPkgFieldDescriptionSection"), FontSize = 12.5, FontWeight = FontWeight.SemiBold });
        descSection.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(pkg.Description) ? l10n.GetString("AdminPkgNoDescription") : pkg.Description,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
        });
        body.Children.Add(descSection);

        // 清洗后的更新日志（Release Notes / Changelog），底部与关闭按钮通过细分隔线与留白清晰区隔。
        if (!string.IsNullOrWhiteSpace(pkg.Changelog))
        {
            var clStack = new StackPanel { Spacing = 6 };
            clStack.Children.Add(new TextBlock { Text = l10n.GetString("AdminPkgFieldReleaseNotes"), FontSize = 12.5, FontWeight = FontWeight.SemiBold });
            clStack.Children.Add(new TextBlock
            {
                Text = pkg.Changelog,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                LineHeight = 18,
            });
            body.Children.Add(new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(14, 12), Child = clStack });
        }

        Func<Task>? pendingModalAction = null;
        void CloseDetailAndRun(Control trigger, Func<Task> action)
        {
            pendingModalAction = action;
            if (TopLevel.GetTopLevel(trigger) is Window w)
            {
                w.Close();
            }
        }

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        if (!isInstalled)
        {
            var installBtn = new Button { Content = l10n.GetString("AdminPkgInstallButton"), Margin = new Thickness(0, 0, 8, 4), IsEnabled = !_isPackageOperationRunning };
            installBtn.Classes.Add("mac-primary");
            installBtn.Click += (_, _) => CloseDetailAndRun(installBtn, () => RunPackageInstallOrUpgradeFlowAsync([pkg]));
            actions.Children.Add(installBtn);
        }
        else
        {
            if (pkg.HasUpgrade)
            {
                var upgBtn = new Button { Content = l10n.GetString("AdminPkgUpgradeButton"), Margin = new Thickness(0, 0, 8, 4), IsEnabled = !_isPackageOperationRunning };
                upgBtn.Classes.Add("mac-primary");
                upgBtn.Click += (_, _) => CloseDetailAndRun(upgBtn, () => RunPackageInstallOrUpgradeFlowAsync([pkg]));
                actions.Children.Add(upgBtn);
            }

            if (pkg.Startable)
            {
                var ctrlBtn = new Button
                {
                    Content = l10n.GetString(isRunning ? "ContainersStopButton.Content" : "ContainersStartButton.Content"),
                    Margin = new Thickness(0, 0, 8, 4),
                    IsEnabled = !_isPackageOperationRunning,
                };
                ctrlBtn.Classes.Add(isRunning ? "mac-secondary" : "mac-primary");
                ctrlBtn.Click += (_, _) => CloseDetailAndRun(ctrlBtn, () => ControlPackageWithConfirmAsync(pkg, start: !isRunning));
                actions.Children.Add(ctrlBtn);
            }

            if (pkg.CanUninstall)
            {
                var uninstBtn = new Button { Content = l10n.GetString("AdminPkgUninstallButton"), Margin = new Thickness(0, 0, 0, 4), IsEnabled = !_isPackageOperationRunning };
                uninstBtn.Classes.Add("mac-danger");
                uninstBtn.Click += (_, _) => CloseDetailAndRun(uninstBtn, () => UninstallPackageWithConfirmAsync(pkg));
                actions.Children.Add(uninstBtn);
            }
        }

        if (actions.Children.Count > 0)
        {
            body.Children.Add(CreateModalDivider());
            body.Children.Add(actions);
        }

        await DialogHelper.ShowCustomContentAsync(
            owner,
            pkg.Name,
            body,
            width: 600,
            height: 580,
            closeLabel: l10n.GetString("ActionClose"));
        modalIconCts.Cancel();

        // 详情弹窗完全关闭后再启动安装/升级/启停/卸载向导，彻底消除多模态叠加与进度条被遮挡问题。
        if (pendingModalAction is not null)
        {
            await pendingModalAction();
        }
    }

    private async Task ControlPackageWithConfirmAsync(NasPackageCatalogEntry pkg, bool start)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating || _isPackageOperationRunning) return;
        var l10n = LocalizationService.Current;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString(start ? "AdminPkgStartConfirmTitle" : "AdminPkgStopConfirmTitle"),
            l10n.Format(start ? "AdminPkgStartConfirmMessage" : "AdminPkgStopConfirmMessage", pkg.Name),
            l10n.GetString(start ? "ContainersStartButton.Content" : "ContainersStopButton.Content"),
            l10n.GetString("ActionCancel"),
            isDestructive: !start);
        if (!ok) return;

        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.ControlPackageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, pkg.Id, start),
            start ? "AdminPkgStartedToast" : "AdminPkgStoppedToast");
    }

    private void UpdateAllPackagesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_packageCatalogSnapshot is null || _packageCatalogSnapshot.Updates.Count == 0) return;
        _ = RunPackageInstallOrUpgradeFlowAsync(_packageCatalogSnapshot.Updates);
    }

    private async Task RunPackageInstallOrUpgradeFlowAsync(IReadOnlyList<NasPackageCatalogEntry> requestedEntries)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating || _isPackageOperationRunning || requestedEntries.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        if (requestedEntries.Any(static e => e.IsPaidPackage))
        {
            NotifyUser(l10n.GetString("AdminPkgPaidPurchaseRequired"), ToastKind.Warning);
            return;
        }

        var repo = AppRuntimeServices.Current.NasAdminRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        _isPackageOperationRunning = true;
        _isMutating = true;
        RefreshButton.IsEnabled = false;
        UpdateAllPackagesButton.IsEnabled = false;
        ShowPackageProgressBanner(
            requestedEntries[0].Name, 0, requestedEntries.Count,
            NasPackageInstallPhase.Preflight, null, canCancel: false);

        try
        {
            // Step 0-3：完整预检计划（Beta 协议 -> feasibility_check v1 -> get_queue 固定 v1 -> check 固定 v2）
            var plan = await repo.PreparePackageInstallPlanAsync(p, c, s, requestedEntries);

            if (plan.BetaAgreementRequired)
            {
                HidePackageProgressBanner();
                NotifyUser(l10n.GetString("AdminPkgBetaAgreementRequired"), ToastKind.Warning);
                return;
            }

            if (plan.IsBusy)
            {
                HidePackageProgressBanner();
                NotifyUser(l10n.GetString("AdminPkgBusyError"), ToastKind.Warning);
                return;
            }

            if (plan.NonExistPackages.Count > 0 || plan.ConflictedPackages.Count > 0)
            {
                HidePackageProgressBanner();
                var errLines = new List<string>();
                if (plan.NonExistPackages.Count > 0)
                {
                    errLines.Add(l10n.Format("AdminPkgMissingDepsFormat", string.Join(", ", plan.NonExistPackages)));
                }

                if (plan.ConflictedPackages.Count > 0)
                {
                    errLines.Add(l10n.Format("AdminPkgConflictedDepsFormat", string.Join(", ", plan.ConflictedPackages)));
                }

                await DialogHelper.ShowCustomContentAsync(
                    owner,
                    l10n.GetString("AdminPkgDependencyConflictTitle"),
                    new TextBlock { Text = string.Join("\n\n", errLines), TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                    width: 480,
                    height: 260,
                    closeLabel: l10n.GetString("ActionClose"));
                return;
            }

            if (plan.Items.Count == 0)
            {
                HidePackageProgressBanner();
                return;
            }

            HidePackageProgressBanner();

            // Step 4：展示完整依赖队列、更新日志、影响告警与目标存储卷确认窗
            var confirmation = await ShowPackageInstallPlanConfirmModalAsync(owner, plan);
            if (confirmation is null)
            {
                return;
            }

            var (chosenVolumes, startAfterInstall) = confirmation.Value;
            var completedCount = 0;

            for (var i = 0; i < plan.Items.Count; i++)
            {
                var item = plan.Items[i];
                var vol = chosenVolumes.TryGetValue(item.Entry.Id, out var selectedVol)
                    ? selectedVol
                    : item.DefaultVolumePath;

                var progress = new Progress<NasPackageInstallProgress>(prog =>
                {
                    _activeDownloadTaskId = prog.CanCancelDownload ? prog.ActiveTaskId : null;
                    ShowPackageProgressBanner(
                        prog.PackageName, prog.StepIndex, prog.TotalSteps,
                        prog.Phase, prog.ProgressFraction, prog.CanCancelDownload);
                });

                var result = await repo.ExecutePackageInstallPlanStepAsync(
                    p, c, s, item, vol, startAfterInstall,
                    stepIndex: i,
                    totalSteps: plan.Items.Count,
                    progress: progress,
                    onWizardPrompt: check => ShowPackageWizardModalAsync(owner, item.Entry.Name, check),
                    onDownloadTaskStarted: tid => Dispatcher.UIThread.Post(() =>
                    {
                        _activeDownloadTaskId = tid;
                        PkgCancelDownloadButton.IsVisible = true;
                        PkgCancelDownloadButton.IsEnabled = true;
                    }));

                _activeDownloadTaskId = null;

                if (result.Status == MutationResultStatus.ConfirmedSuccess)
                {
                    completedCount++;
                    continue;
                }

                if (result.Status == MutationResultStatus.CancelledBeforeSubmission)
                {
                    break;
                }

                if (result.Status == MutationResultStatus.SubmittedButUnverified)
                {
                    NotifyUser(l10n.GetString("AdminPkgUnverifiedHint"), ToastKind.Warning);
                    break;
                }

                ReportAdminMutationResult(result, item.IsUpgrade ? "AdminPkgUpgradedToast" : "AdminPkgInstalledToast");
                break;
            }

            if (completedCount == plan.Items.Count)
            {
                if (plan.Items.Count > 1)
                {
                    NotifyUser(l10n.Format("AdminPkgUpdateAllCompletedToast", completedCount), ToastKind.Success);
                }
                else
                {
                    NotifyUser(l10n.GetString(plan.Items[0].IsUpgrade ? "AdminPkgUpgradedToast" : "AdminPkgInstalledToast"), ToastKind.Success);
                }
            }
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _activeDownloadTaskId = null;
            _isPackageOperationRunning = false;
            _isMutating = false;
            HidePackageProgressBanner();
            RefreshButton.IsEnabled = true;
            await LoadActivePaneAsync();
        }
    }

    private async Task<(Dictionary<string, string> Volumes, bool StartAfterInstall)?> ShowPackageInstallPlanConfirmModalAsync(
        Window owner, NasPackageInstallPlan plan)
    {
        var l10n = LocalizationService.Current;
        var isBatch = plan.Items.Count > 1;
        var primary = plan.Items[0];
        var title = isBatch
            ? l10n.GetString("AdminPkgUpdateAllConfirmTitle")
            : l10n.GetString(primary.IsUpgrade ? "AdminPkgUpgradeConfirmTitle" : "AdminPkgInstallConfirmTitle");
        var confirmLabel = isBatch
            ? l10n.GetString("AdminPkgUpdateAllButton")
            : l10n.GetString(primary.IsUpgrade ? "AdminPkgUpgradeButton" : "AdminPkgInstallButton");

        var body = new StackPanel { Spacing = 12 };

        using var confirmIconCts = new CancellationTokenSource();
        if (!isBatch)
        {
            var logoFrame = BuildPackageLogoFrame(primary.Entry, large: true, out var logoImg, out var fallbackTile);
            _ = LoadPackageLogoIntoControlAsync(primary.Entry, logoImg, fallbackTile, confirmIconCts.Token);

            var headInfo = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            headInfo.Children.Add(new TextBlock { Text = primary.Entry.Name, FontSize = 15, FontWeight = FontWeight.Bold });
            var verSummary = new TextBlock { Text = FormatPackageSubline(primary.Entry, primary.IsUpgrade, l10n), FontSize = 12 };
            verSummary.Classes.Add("mac-muted");
            headInfo.Children.Add(verSummary);

            var hero = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
            Grid.SetColumn(logoFrame, 0);
            Grid.SetColumn(headInfo, 1);
            hero.Children.Add(logoFrame);
            hero.Children.Add(headInfo);
            body.Children.Add(hero);
        }
        else
        {
            body.Children.Add(new TextBlock
            {
                Text = l10n.Format("AdminPkgUpdateAllConfirmMessage", plan.Items.Count),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
            });
        }

        // 队列清单（保持服务端依赖顺序）
        var queueStack = new StackPanel { Spacing = 6 };
        queueStack.Children.Add(new TextBlock
        {
            Text = l10n.Format("AdminPkgInstallPlanQueueTitle", plan.Items.Count),
            FontSize = 12.5,
            FontWeight = FontWeight.SemiBold,
        });

        var volumePickers = new Dictionary<string, ComboBox>(StringComparer.Ordinal);
        foreach (var item in plan.Items)
        {
            var itemRow = new StackPanel { Spacing = 4 };
            var verText = item.IsUpgrade && !string.IsNullOrWhiteSpace(item.Entry.InstalledVersion)
                ? l10n.Format("AdminPkgVersionUpgradeFormat", item.Entry.InstalledVersion, item.Entry.Version)
                : item.Entry.Version;
            itemRow.Children.Add(new TextBlock { Text = $"{item.Entry.Name}  ·  {verText}", FontSize = 12.5, FontWeight = FontWeight.Medium });

            if (!item.IsSystemPackage && item.Volumes.Count > 0 && (item.Volumes.Count > 1 || string.IsNullOrWhiteSpace(item.DefaultVolumePath)))
            {
                var opts = item.Volumes.Select(v => new AdminComboOption(
                    v.MountPoint,
                    v.FreeBytes > 0
                        ? $"{v.DisplayName} ({l10n.Format("AdminPkgVolumeFreeFormat", DisplayFormatters.FormatBytes(v.FreeBytes))})"
                        : v.DisplayName)).ToList();
                var combo = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = opts,
                    SelectedIndex = Math.Max(0, opts.FindIndex(o => string.Equals(o.Value, item.DefaultVolumePath, StringComparison.OrdinalIgnoreCase))),
                };
                volumePickers[item.Entry.Id] = combo;
                itemRow.Children.Add(CreateLabeledInput(l10n.GetString("AdminPkgSelectVolumeLabel"), combo));
            }

            queueStack.Children.Add(itemRow);
        }

        body.Children.Add(new Border { Classes = { "mac-subtle-card" }, Child = queueStack });

        // 暂停 / 替换 / 受影响套件告警
        var affected = plan.BrokenPackages.Concat(plan.ReplacedPackages).Concat(plan.PausedPackages)
            .Where(static x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (affected.Count > 0)
        {
            var warn = new Border { Classes = { "mac-banner-warning" } };
            warn.Child = new TextBlock
            {
                Text = l10n.Format("AdminPkgAffectedWarningFormat", string.Join(", ", affected)),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            };
            body.Children.Add(warn);
        }

        // 单套件更新日志预览
        if (!isBatch && !string.IsNullOrWhiteSpace(primary.Entry.Changelog))
        {
            var clCard = new StackPanel { Spacing = 4 };
            clCard.Children.Add(new TextBlock { Text = l10n.GetString("AdminPkgFieldReleaseNotes"), FontSize = 12, FontWeight = FontWeight.SemiBold });
            clCard.Children.Add(new TextBlock { Text = primary.Entry.Changelog, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxLines = 8, TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(new Border { Classes = { "mac-subtle-card" }, Child = clCard });
        }

        var startAfterCheck = new CheckBox
        {
            Content = l10n.GetString("AdminPkgStartAfterInstallCheck"),
            IsChecked = true,
        };
        body.Children.Add(startAfterCheck);

        var confirmed = await DialogHelper.ShowCustomContentAsync(
            owner,
            title,
            body,
            width: 560,
            height: 500,
            primaryLabel: confirmLabel,
            closeLabel: l10n.GetString("ActionCancel"));
        confirmIconCts.Cancel();

        if (!confirmed) return null;

        var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in plan.Items)
        {
            if (volumePickers.TryGetValue(item.Entry.Id, out var picker) &&
                picker.SelectedItem is AdminComboOption opt)
            {
                chosen[item.Entry.Id] = opt.Value;
            }
            else
            {
                chosen[item.Entry.Id] = !string.IsNullOrWhiteSpace(item.DefaultVolumePath)
                    ? item.DefaultVolumePath
                    : (item.Volumes.FirstOrDefault()?.MountPoint ?? string.Empty);
            }
        }

        return (chosen, startAfterCheck.IsChecked == true);
    }

    private static async Task<NasPackageWizardAnswers?> ShowPackageWizardModalAsync(
        Window owner, string packageName, NasPackageDownloadCheckResult check)
    {
        var l10n = LocalizationService.Current;
        var body = new StackPanel { Spacing = 12 };

        if (check.InstallReboot)
        {
            var rebootBanner = new Border { Classes = { "mac-banner-warning" } };
            rebootBanner.Child = new TextBlock { Text = l10n.GetString("AdminPkgInstallRebootNotice"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            body.Children.Add(rebootBanner);
        }

        CheckBox? licenseCheck = null;
        if (!string.IsNullOrWhiteSpace(check.LicenseText))
        {
            var licBox = new StackPanel { Spacing = 6 };
            licBox.Children.Add(new TextBlock { Text = l10n.GetString("AdminPkgLicenseSectionTitle"), FontSize = 13, FontWeight = FontWeight.SemiBold });
            licBox.Children.Add(new TextBlock { Text = check.LicenseText, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new Border { Classes = { "mac-subtle-card" }, Child = licBox });

            licenseCheck = new CheckBox
            {
                Content = l10n.GetString("AdminPkgLicenseAcceptCheck"),
                IsChecked = false,
            };
            body.Children.Add(licenseCheck);
        }

        var fieldReaders = new List<(NasPackageWizardField Field, Func<object> ReadValue)>();
        foreach (var field in check.Fields)
        {
            switch (field.Kind)
            {
                case NasPackageWizardFieldKind.Description:
                    body.Children.Add(new TextBlock { Text = field.Label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
                    break;
                case NasPackageWizardFieldKind.Text:
                {
                    var tb = new TextBox { Text = field.DefaultText, Classes = { "mac-input" } };
                    body.Children.Add(CreateLabeledInput(field.Label, tb));
                    fieldReaders.Add((field, () => tb.Text ?? string.Empty));
                    break;
                }
                case NasPackageWizardFieldKind.Password:
                {
                    var pb = new TextBox { Text = field.DefaultText, PasswordChar = '•', Classes = { "mac-input" } };
                    body.Children.Add(CreateLabeledInput(field.Label, pb));
                    fieldReaders.Add((field, () => pb.Text ?? string.Empty));
                    break;
                }
                case NasPackageWizardFieldKind.Checkbox:
                {
                    var cb = new CheckBox { Content = field.Label, IsChecked = field.DefaultBool };
                    body.Children.Add(cb);
                    fieldReaders.Add((field, () => cb.IsChecked == true));
                    break;
                }
                case NasPackageWizardFieldKind.Radio:
                case NasPackageWizardFieldKind.Choice:
                {
                    var opts = field.Options.Select(static o => new AdminComboOption(o.Value, o.Label)).ToList();
                    var combo = new ComboBox
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        ItemsSource = opts,
                        SelectedIndex = Math.Max(0, opts.FindIndex(o => string.Equals(o.Value, field.DefaultText, StringComparison.Ordinal))),
                    };
                    body.Children.Add(CreateLabeledInput(field.Label, combo));
                    fieldReaders.Add((field, () => (combo.SelectedItem as AdminComboOption)?.Value ?? field.DefaultText));
                    break;
                }
            }
        }

        NasPackageWizardAnswers? submitted = null;
        await DialogHelper.ShowCustomContentAsync(
            owner,
            $"{l10n.GetString("AdminPkgWizardModalTitle")} · {packageName}",
            body,
            width: 560,
            height: 520,
            primaryLabel: l10n.GetString("ActionConfirm"),
            onPrimary: () =>
            {
                if (licenseCheck is not null && licenseCheck.IsChecked != true)
                {
                    NotifyUser(l10n.GetString("AdminPkgOptionsRequired"), ToastKind.Warning);
                    return Task.FromResult(false);
                }

                var values = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var (field, read) in fieldReaders)
                {
                    var val = read();
                    if (field.Required && val is string sVal && string.IsNullOrWhiteSpace(sVal))
                    {
                        NotifyUser(l10n.GetString("AdminPkgOptionsRequired"), ToastKind.Warning);
                        return Task.FromResult(false);
                    }

                    values[field.Key] = val;
                }

                submitted = new NasPackageWizardAnswers(
                    LicenseAccepted: licenseCheck is null || licenseCheck.IsChecked == true,
                    ExtraValuesJson: JsonSerializer.Serialize(values));
                return Task.FromResult(true);
            },
            closeLabel: l10n.GetString("ActionCancel"));

        return submitted;
    }

    private void ShowPackageProgressBanner(
        string packageName, int stepIndex, int totalSteps, NasPackageInstallPhase phase, double? fraction, bool canCancel)
    {
        var l10n = LocalizationService.Current;
        PkgProgressTitleText.Text = totalSteps > 1
            ? l10n.Format("AdminPkgProgressQueueFormat", packageName, stepIndex + 1, totalSteps)
            : packageName;

        PkgProgressPhaseText.Text = phase switch
        {
            NasPackageInstallPhase.Preflight => l10n.GetString("AdminPkgPhasePreflight"),
            NasPackageInstallPhase.Downloading => l10n.GetString("AdminPkgPhaseDownloading"),
            NasPackageInstallPhase.VerifyingDownload => l10n.GetString("AdminPkgPhaseVerifyingDownload"),
            NasPackageInstallPhase.NeedsOptions => l10n.GetString("AdminPkgPhaseNeedsOptions"),
            NasPackageInstallPhase.Installing => l10n.GetString("AdminPkgPhaseInstalling"),
            NasPackageInstallPhase.VerifyingResult => l10n.GetString("AdminPkgPhaseVerifyingResult"),
            _ => l10n.GetString("AdminPkgPhaseInstalling"),
        };

        if (fraction is { } f && double.IsFinite(f))
        {
            var pct = Math.Clamp(f * 100.0, 0, 100);
            PkgProgressBar.IsIndeterminate = false;
            PkgProgressBar.Value = pct;
            PkgProgressPercentText.Text = $"{Math.Round(pct):0}%";
        }
        else
        {
            PkgProgressBar.IsIndeterminate = true;
            PkgProgressPercentText.Text = string.Empty;
        }

        PkgCancelDownloadButton.IsVisible = canCancel && !string.IsNullOrWhiteSpace(_activeDownloadTaskId);
        PkgCancelDownloadButton.IsEnabled = PkgCancelDownloadButton.IsVisible;
        PkgProgressBanner.IsVisible = true;
    }

    private void HidePackageProgressBanner()
    {
        PkgProgressBanner.IsVisible = false;
        PkgCancelDownloadButton.IsVisible = false;
    }

    private async void PkgCancelDownloadButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || string.IsNullOrWhiteSpace(_activeDownloadTaskId)) return;
        PkgCancelDownloadButton.IsEnabled = false;
        try
        {
            await AppRuntimeServices.Current.NasAdminRepository.CancelPackageDownloadAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _activeDownloadTaskId);
            NotifyUser(LocalizationService.Current.GetString("AdminPkgDownloadCancelledToast"), ToastKind.Info);
        }
        catch (Exception ex)
        {
            NotifyUser(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task UninstallPackageWithConfirmAsync(NasPackageCatalogEntry pkg)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating || _isPackageOperationRunning) return;
        var l10n = LocalizationService.Current;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminPkgUninstallConfirmTitle"),
            l10n.Format("AdminPkgUninstallConfirmMessage", pkg.Name),
            l10n.GetString("AdminPkgUninstallButton"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!ok) return;

        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.UninstallPackageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, pkg.Id),
            "AdminPkgUninstalledToast");
    }

    private async void UploadSpkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating || _isPackageOperationRunning) return;
        var l10n = LocalizationService.Current;

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = l10n.GetString("AdminPkgUploadSpkDialogTitle"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(l10n.GetString("AdminPkgSpkFileFilter")) { Patterns = ["*.spk"] },
            ],
        });
        if (files.Count == 0) return;

        var file = files[0];
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminPkgUploadSpkConfirmTitle"),
            l10n.Format("AdminPkgUploadSpkConfirmMessage", file.Name),
            l10n.GetString("AdminPkgUploadSpkButton"),
            l10n.GetString("ActionCancel"));
        if (!ok) return;

        await RunAdminMutationAsync(
            async () =>
            {
                await using var stream = await file.OpenReadAsync();
                var (_, res) = await AppRuntimeServices.Current.NasAdminRepository.UploadSpkAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, file.Name, stream);
                return res;
            },
            "AdminPkgSpkUploadedToast");
    }

    private async void PackageSettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.NasAdminRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        NasPackageCenterSettings settings;
        IReadOnlyList<NasPackageSourceItem> sources;
        try
        {
            settings = await repo.GetPackageCenterSettingsAsync(p, c, s);
            sources = await repo.ListPackageSourcesAsync(p, c, s);
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        var (prefCard, prefRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminPkgSettingsGeneralSection"));
        var autoUpdateToggle = SettingsFormBuilder.AddToggleRow(prefRows, l10n.GetString("AdminPkgSettingAutoUpdate"), settings.AutoUpdateEnabled);
        var autoAllToggle = SettingsFormBuilder.AddToggleRow(prefRows, l10n.GetString("AdminPkgSettingAutoAll"), settings.AutoUpdateAll);
        var autoImpToggle = SettingsFormBuilder.AddToggleRow(prefRows, l10n.GetString("AdminPkgSettingAutoImportant"), settings.AutoUpdateImportant);
        var betaToggle = SettingsFormBuilder.AddToggleRow(prefRows, l10n.GetString("AdminPkgSettingBetaChannel"), settings.BetaChannelEnabled);
        var emailToggle = SettingsFormBuilder.AddToggleRow(prefRows, l10n.GetString("AdminPkgSettingEmailNotify"), settings.EmailNotificationEnabled);

        var volOptions = settings.AvailableVolumes.Select(v => new AdminComboOption(
            v.MountPoint,
            $"{v.DisplayName} ({DisplayFormatters.FormatBytes(v.FreeBytes)})")).ToList();
        var volCombo = new ComboBox
        {
            ItemsSource = volOptions,
            SelectedIndex = settings.DefaultVolumePath is not null
                ? Math.Max(0, volOptions.FindIndex(v => string.Equals(v.Value, settings.DefaultVolumePath, StringComparison.OrdinalIgnoreCase)))
                : (volOptions.Count > 0 ? 0 : -1),
        };
        if (volOptions.Count > 0)
        {
            SettingsFormBuilder.AddComboRow(prefRows, l10n.GetString("AdminPkgDefaultVolumeLabel"), volCombo);
        }

        SettingsFormBuilder.FinalizeRows(prefRows);

        var sourcesPanel = new StackPanel { Spacing = 8 };
        var currentSources = sources.ToList();

        void RenderSources()
        {
            sourcesPanel.Children.Clear();
            if (currentSources.Count == 0)
            {
                var empty = new TextBlock { Text = l10n.GetString("AdminPkgSourcesEmpty"), FontSize = 12 };
                empty.Classes.Add("mac-muted");
                sourcesPanel.Children.Add(empty);
                return;
            }

            foreach (var src in currentSources)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                var info = new StackPanel { Spacing = 1 };
                info.Children.Add(new TextBlock { Text = src.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold });
                var url = new TextBlock { Text = src.FeedUrl, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
                url.Classes.Add("mac-muted");
                info.Children.Add(url);

                var delBtn = new Button { Content = l10n.GetString("ActionDeleteButton.Content") };
                delBtn.Classes.Add("mac-danger");
                var captured = src;
                delBtn.Click += async (_, _) =>
                {
                    var confirmed = await DialogHelper.ShowConfirmAsync(
                        owner,
                        l10n.GetString("AdminPkgDeleteSourceConfirmTitle"),
                        l10n.Format("AdminPkgDeleteSourceConfirmMessage", captured.Name),
                        l10n.GetString("ActionDelete"),
                        l10n.GetString("ActionCancel"),
                        isDestructive: true);
                    if (!confirmed) return;

                    try
                    {
                        var res = await repo.DeletePackageSourceAsync(p, c, s, captured.Name, captured.FeedUrl);
                        ReportAdminMutationResult(res, "AdminPkgSourceDeletedToast");
                        if (res.Status == MutationResultStatus.ConfirmedSuccess)
                        {
                            currentSources.Remove(captured);
                            RenderSources();
                        }
                    }
                    catch (Exception ex)
                    {
                        NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
                    }
                };

                Grid.SetColumn(info, 0);
                Grid.SetColumn(delBtn, 1);
                row.Children.Add(info);
                row.Children.Add(delBtn);
                sourcesPanel.Children.Add(row);
            }
        }

        RenderSources();

        var newSrcNameBox = CreateInputBox(string.Empty, l10n.GetString("AdminPkgSourceNamePlaceholder"));
        var newSrcUrlBox = CreateInputBox(string.Empty, l10n.GetString("AdminPkgSourceUrlPlaceholder"));
        var trustHintBanner = new Border { Classes = { "mac-banner-warning" } };
        trustHintBanner.Child = new TextBlock { Text = l10n.GetString("AdminPkgSourceTrustWarning"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        var addSourceBtn = new Button { Content = l10n.GetString("AdminPkgAddSourceButton"), HorizontalAlignment = HorizontalAlignment.Right };
        addSourceBtn.Classes.Add("mac-secondary");
        addSourceBtn.Click += async (_, _) =>
        {
            var srcName = (newSrcNameBox.Text ?? string.Empty).Trim();
            var srcUrl = (newSrcUrlBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(srcName) || string.IsNullOrEmpty(srcUrl)) return;

            try
            {
                var res = await repo.AddPackageSourceAsync(p, c, s, srcName, srcUrl);
                ReportAdminMutationResult(res, "AdminPkgSourceAddedToast");
                if (res.Status == MutationResultStatus.ConfirmedSuccess)
                {
                    currentSources.Add(new NasPackageSourceItem(srcName, srcUrl));
                    newSrcNameBox.Text = string.Empty;
                    newSrcUrlBox.Text = string.Empty;
                    RenderSources();
                }
            }
            catch (Exception ex)
            {
                NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            }
        };

        var (srcCard, srcRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminPkgSourcesSectionTitle"));
        SettingsFormBuilder.AddTextRow(srcRows, l10n.GetString("AdminPkgSourceNameLabel"), newSrcNameBox, inputWidth: 250);
        SettingsFormBuilder.AddTextRow(srcRows, l10n.GetString("AdminPkgSourceUrlLabel"), newSrcUrlBox, inputWidth: 250);
        SettingsFormBuilder.FinalizeRows(srcRows);

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 12) };
        body.Children.Add(prefCard);
        if (!settings.HasDefaultVolume)
        {
            var noVolBanner = new Border { Classes = { "mac-banner-warning" } };
            noVolBanner.Child = new TextBlock { Text = l10n.GetString("AdminPkgNoDefaultVolumePrompt"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            body.Children.Add(noVolBanner);
        }

        body.Children.Add(CreateModalDivider());
        body.Children.Add(trustHintBanner);
        body.Children.Add(new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(14, 10), Child = sourcesPanel });
        body.Children.Add(srcCard);
        body.Children.Add(SettingsFormBuilder.CreateActionBar(addSourceBtn));

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("AdminPkgSettingsModalTitle"),
            body,
            width: 580,
            height: 600,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var ok = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("AdminSaveSettingsConfirmTitle"),
                    l10n.GetString("AdminPkgSettingsSaveConfirmMessage"),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!ok) return false;

                try
                {
                    var chosenVol = (volCombo.SelectedItem as AdminComboOption)?.Value;
                    var update = new NasPackageCenterSettingsUpdate(
                        AutoUpdateEnabled: autoUpdateToggle.IsChecked == true,
                        AutoUpdateAll: autoAllToggle.IsChecked == true,
                        AutoUpdateImportant: autoImpToggle.IsChecked == true,
                        BetaChannelEnabled: betaToggle.IsChecked == true,
                        EmailNotificationEnabled: emailToggle.IsChecked == true,
                        DefaultVolumePath: chosenVol);
                    var res = await repo.UpdatePackageCenterSettingsAsync(p, c, s, update);
                    ReportAdminMutationResult(res, "AdminSettingsSavedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));
    }

    // ---- 16. 计划任务 ----

    private async Task LoadTasksPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var tasks = await repo.ListScheduledTasksAsync(p, c, s);
        if (generation != _loadGeneration) return;

        _taskRows.Clear();
        foreach (var t in tasks)
        {
            _taskRows.Add(new TaskRowItem(t));
        }

        HideAllPanels();
        TasksPanel.IsVisible = true;
        if (_taskRows.Count == 0)
        {
            EmptyStateText.Text = LocalizationService.Current.GetString("NasAdminEmptyState");
            EmptyStatePanel.IsVisible = true;
        }
    }

    private void CreateTaskButton_Click(object? sender, RoutedEventArgs e) => _ = ShowTaskUpsertModalAsync(existing: null);

    private void EditTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NasScheduledTaskItem item }) _ = ShowTaskUpsertModalAsync(item);
    }

    private async Task ShowTaskUpsertModalAsync(NasScheduledTaskItem? existing)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        var (schedCard, schedRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminTaskModalScheduleSection"));
        var nameBox = CreateInputBox(existing?.Name ?? string.Empty, l10n.GetString("AdminTaskNamePlaceholder"));
        var ownerBox = CreateInputBox(existing?.Owner ?? (_workspace.SavedProfile.UsernameHint ?? string.Empty), l10n.GetString("AdminTaskOwnerPlaceholder"));
        SettingsFormBuilder.AddTextRow(schedRows, l10n.GetString("AdminTaskNameLabel"), nameBox, inputWidth: 250);
        SettingsFormBuilder.AddTextRow(schedRows, l10n.GetString("AdminTaskOwnerLabel"), ownerBox, inputWidth: 250);
        var enabledToggle = SettingsFormBuilder.AddToggleRow(schedRows, l10n.GetString("AdminStatusEnabled"), existing?.Enabled ?? true);
        var rootToggle = SettingsFormBuilder.AddToggleRow(
            schedRows,
            l10n.GetString("AdminTaskRootPrivilegeCheck"),
            string.Equals(existing?.Owner, "root", StringComparison.OrdinalIgnoreCase));
        var hourInput = SettingsFormBuilder.AddNumberRow(schedRows, l10n.GetString("AdminFieldHour"), 3m, 0m, 23m, 1m, l10n.GetString("AdminUnitHour"));
        var minInput = SettingsFormBuilder.AddNumberRow(schedRows, l10n.GetString("AdminFieldMinute"), 0m, 0m, 59m, 5m, l10n.GetString("AdminUnitMinutes"));

        void SyncRootOwner() => ownerBox.IsEnabled = rootToggle.IsChecked != true;
        rootToggle.IsCheckedChanged += (_, _) => SyncRootOwner();
        SyncRootOwner();

        var dayChecks = new List<(DayOfWeek Day, CheckBox Check)>();
        var daysPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var chk = new CheckBox { Content = FormatWeekday(day), Margin = new Thickness(0, 0, 10, 4), IsChecked = true };
            dayChecks.Add((day, chk));
            daysPanel.Children.Add(chk);
        }

        SettingsFormBuilder.AddCustomRow(schedRows, l10n.GetString("AdminPowerScheduleWeekdaysLabel"), daysPanel);
        SettingsFormBuilder.FinalizeRows(schedRows);

        var (scriptCard, scriptRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminTaskModalScriptSection"));
        var scriptBox = new TextBox
        {
            Text = existing?.Action ?? string.Empty,
            PlaceholderText = l10n.GetString("AdminTaskScriptPlaceholder"),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            MinHeight = 100,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
        };
        scriptBox.Classes.Add("mac-input");
        var scriptBlock = CreateLabeledInput(l10n.GetString("AdminTaskScriptLabel"), scriptBox);
        var scriptRowBorder = new Border { Child = scriptBlock, HorizontalAlignment = HorizontalAlignment.Stretch };
        scriptRowBorder.Classes.Add("mac-settings-row");
        scriptRows.Children.Add(scriptRowBorder);

        var notifyErrToggle = SettingsFormBuilder.AddToggleRow(scriptRows, l10n.GetString("AdminTaskNotifyErrorCheck"), false);
        var emailBox = CreateInputBox(string.Empty, l10n.GetString("AdminTaskNotifyEmailPlaceholder"));
        SettingsFormBuilder.AddTextRow(scriptRows, l10n.GetString("AdminTaskNotifyEmailLabel"), emailBox, inputWidth: 250);
        SettingsFormBuilder.FinalizeRows(scriptRows);

        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 12) };
        form.Children.Add(schedCard);
        form.Children.Add(scriptCard);
        form.Children.Add(errText);

        var isEdit = existing is not null;
        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(isEdit ? "AdminTaskEditModalTitle" : "AdminTaskCreateModalTitle"),
            form,
            width: 580,
            height: 620,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var taskName = (nameBox.Text ?? string.Empty).Trim();
                var ownerName = rootToggle.IsChecked == true ? "root" : (ownerBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(taskName) || string.IsNullOrEmpty(ownerName))
                {
                    errText.Text = l10n.GetString("AdminTaskValidationRequired");
                    errText.IsVisible = true;
                    return false;
                }

                var ok = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString(isEdit ? "AdminTaskEditConfirmTitle" : "AdminTaskCreateConfirmTitle"),
                    l10n.Format(isEdit ? "AdminTaskEditConfirmMessage" : "AdminTaskCreateConfirmMessage", taskName),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!ok) return false;

                errText.IsVisible = false;
                try
                {
                    var weekDays = string.Join(',', dayChecks.Where(x => x.Check.IsChecked == true).Select(x => ((int)x.Day).ToString(CultureInfo.InvariantCulture)));
                    var req = new NasScheduledTaskSaveRequest(
                        Id: existing?.Id,
                        Name: taskName,
                        Owner: ownerName,
                        RealOwner: existing?.RealOwner ?? ownerName,
                        Enabled: enabledToggle.IsChecked == true,
                        Script: scriptBox.Text ?? string.Empty,
                        DateType: 0,
                        WeekDays: weekDays,
                        Hour: (int)(hourInput.Value ?? 3),
                        Minute: (int)(minInput.Value ?? 0),
                        NotifyOnError: notifyErrToggle.IsChecked == true,
                        NotificationEmails: (emailBox.Text ?? string.Empty).Trim(),
                        IsRootTask: rootToggle.IsChecked == true);

                    var repo = AppRuntimeServices.Current.NasAdminRepository;
                    var res = isEdit
                        ? await repo.UpdateTaskAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req)
                        : await repo.CreateTaskAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req);
                    ReportAdminMutationResult(res, isEdit ? "AdminTaskUpdatedToast" : "AdminTaskCreatedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    errText.Text = l10n.GetErrorMessage(ex);
                    errText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved) await LoadActivePaneAsync();
    }

    private async void ToggleTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasScheduledTaskItem item } || _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var nextEnable = !item.Enabled;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString(nextEnable ? "AdminTaskEnableConfirmTitle" : "AdminTaskDisableConfirmTitle"),
            l10n.Format(nextEnable ? "AdminTaskEnableConfirmMessage" : "AdminTaskDisableConfirmMessage", item.Name),
            l10n.GetString(nextEnable ? "AdminTaskEnableButton" : "AdminTaskDisableButton"),
            l10n.GetString("ActionCancel"));
        if (!ok) return;

        var realOwner = string.IsNullOrWhiteSpace(item.RealOwner) ? item.Owner : item.RealOwner;
        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.SetTaskEnabledAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                [new NasTaskEnableTarget(item.Id, realOwner, nextEnable)]),
            "AdminSettingsSavedToast");
    }

    private async void RunTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasScheduledTaskItem item } || _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminTaskRunConfirmTitle"),
            l10n.Format("AdminTaskRunConfirmMessage", item.Name),
            l10n.GetString("NasAdminRunTaskButton.Content"),
            l10n.GetString("ActionCancel"));
        if (!ok) return;

        var realOwner = string.IsNullOrWhiteSpace(item.RealOwner) ? item.Owner : item.RealOwner;
        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.RunTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                [new NasTaskTarget(item.Id, realOwner)]),
            "AdminTaskStartedToast",
            reloadAfter: false);
    }

    private async void DeleteTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasScheduledTaskItem item } || _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminTaskDeleteConfirmTitle"),
            l10n.Format("AdminTaskDeleteConfirmMessage", item.Name),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!ok) return;

        var realOwner = string.IsNullOrWhiteSpace(item.RealOwner) ? item.Owner : item.RealOwner;
        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.DeleteTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                [new NasTaskTarget(item.Id, realOwner)]),
            "AdminTaskDeletedToast");
    }

    private async void TaskHistoryButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasScheduledTaskItem item } || _workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.NasAdminRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        var historyList = new ListBox { MaxHeight = 160, Background = Brushes.Transparent, Padding = new Thickness(0, 0, 8, 4) };
        var historyContainer = new Border
        {
            Classes = { "mac-subtle-card" },
            Padding = new Thickness(6),
            Child = historyList,
        };
        var stdoutBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            MinHeight = 110,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            FontSize = 12,
        };
        stdoutBox.Classes.Add("mac-input");

        var stderrBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            MinHeight = 84,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            FontSize = 12,
        };
        stderrBox.Classes.Add("mac-input");

        var statusText = new TextBlock { Text = l10n.GetString("AdminTaskHistoryLoading"), FontSize = 12.5 };

        var entries = new List<NasTaskHistoryEntry>();
        historyList.SelectionChanged += async (_, _) =>
        {
            var idx = historyList.SelectedIndex;
            if (idx < 0 || idx >= entries.Count) return;
            var entry = entries[idx];
            statusText.Text = l10n.GetString("AdminTaskLoadingOutput");
            try
            {
                var output = await repo.GetTaskOutputAsync(p, c, s, item.Name, entry.ResultId);
                stdoutBox.Text = string.IsNullOrEmpty(output.Stdout) ? l10n.GetString("AdminTaskOutputEmpty") : output.Stdout;
                stderrBox.Text = string.IsNullOrEmpty(output.Stderr) ? l10n.GetString("AdminTaskOutputEmpty") : output.Stderr;
                statusText.Text = l10n.Format("AdminTaskExitCodeFormat", entry.ExitCode, LocalizeHealthStatus(entry.ExitType));
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
            }
        };

        async Task LoadHistoryAsync()
        {
            try
            {
                var list = await repo.GetTaskHistoryAsync(p, c, s, item.Id, item.RealOwner, item.Name);
                entries.Clear();
                entries.AddRange(list);
                historyList.ItemsSource = entries
                    .Select(h => $"{h.StartTime}  →  {h.StopTime}  ·  {l10n.Format("AdminTaskExitCodeFormat", h.ExitCode, LocalizeHealthStatus(h.ExitType))}")
                    .ToList();
                if (entries.Count == 0)
                {
                    statusText.Text = l10n.GetString("AdminTaskHistoryEmpty");
                }
                else
                {
                    historyList.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
            }
        }

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 16) };
        body.Children.Add(statusText);
        body.Children.Add(historyContainer);
        body.Children.Add(CreateLabeledInput(l10n.GetString("AdminTaskStdoutLabel"), stdoutBox));
        body.Children.Add(CreateLabeledInput(l10n.GetString("AdminTaskStderrLabel"), stderrBox));

        _ = LoadHistoryAsync();
        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("AdminTaskHistoryModalTitle", item.Name),
            body,
            width: 680,
            height: 600,
            closeLabel: l10n.GetString("ActionClose"));
    }

    // ---- 17. 账号与群组 ----

    private async Task LoadAccountsPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var usersTask = repo.ListUsersAsync(p, c, s);
        var groupsTask = repo.ListGroupsAsync(p, c, s);
        await Task.WhenAll(usersTask, groupsTask);
        if (generation != _loadGeneration) return;

        _allUsers = usersTask.Result;
        _allGroups = groupsTask.Result;
        ApplyAccountFilters();
    }

    private void AccountsScopeTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _accountsScope = tag;
        AccountsUsersTabBtn.Classes.Set("active", _accountsScope == "Users");
        AccountsGroupsTabBtn.Classes.Set("active", _accountsScope == "Groups");
        CreateAccountButtonText.Text = LocalizationService.Current.GetString(
            _accountsScope == "Users" ? "AdminUserCreateButton" : "AdminGroupCreateButton");
        ApplyAccountFilters();
    }

    private void AccountsSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyAccountFilters();

    private void ApplyAccountFilters()
    {
        if (_activePane != NasAdminPane.Accounts) return;
        var keyword = (AccountsSearchBox.Text ?? string.Empty).Trim();
        var currentUser = _workspace?.SavedProfile.UsernameHint;
        _visibleAccountRows.Clear();

        var totalSource = _accountsScope == "Users" ? _allUsers.Count : _allGroups.Count;
        if (_accountsScope == "Users")
        {
            foreach (var u in _allUsers)
            {
                if (!string.IsNullOrEmpty(keyword) &&
                    !u.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !u.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !u.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _visibleAccountRows.Add(new AccountRowItem(u, currentUser));
            }
        }
        else
        {
            foreach (var g in _allGroups)
            {
                if (!string.IsNullOrEmpty(keyword) &&
                    !g.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !g.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _visibleAccountRows.Add(new AccountRowItem(g));
            }
        }

        HideAllPanels();
        AccountsPanel.IsVisible = true;
        if (totalSource == 0)
        {
            EmptyStateText.Text = LocalizationService.Current.GetString("NasAdminEmptyState");
            EmptyStatePanel.IsVisible = true;
        }
        else if (_visibleAccountRows.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
        }
    }

    private void CreateAccountButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_accountsScope == "Users") _ = ShowUserUpsertModalAsync(existing: null);
        else _ = ShowGroupUpsertModalAsync(existing: null);
    }

    private void EditAccountRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountRowItem row }) return;
        if (row.IsUser && row.User is not null) _ = ShowUserUpsertModalAsync(row.User);
        else if (!row.IsUser && row.Group is not null) _ = ShowGroupUpsertModalAsync(row.Group);
    }

    private async void ResetPasswordRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountRowItem { IsUser: true, User: { } user } } ||
            _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        var newPwd = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.Format("AdminUserResetPwdModalTitle", user.Name),
            l10n.GetString("AdminUserResetPwdPrompt"),
            watermark: l10n.GetString("AdminFieldPassword"),
            confirmLabel: l10n.GetString("ActionSave"),
            isPassword: true);
        if (string.IsNullOrEmpty(newPwd)) return;

        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminUserResetPwdConfirmTitle"),
            l10n.Format("AdminUserResetPwdConfirmMessage", user.Name),
            l10n.GetString("ActionSave"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!ok) return;

        var req = new NasUserUpsertRequest(
            Name: user.Name,
            Description: user.Description,
            Email: user.Email,
            ExpiryState: user.ExpiryState,
            ExpiryDate: user.ExpiryState == NasUserExpiryState.ScheduledDate ? user.ExpiryRawValue : null,
            Password: newPwd);

        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.UpdateUserAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req),
            "AdminUserPasswordResetToast",
            reloadAfter: false);
    }

    private async void DeleteAccountRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountRowItem row } || _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        if (!row.CanDelete)
        {
            NotifyUser(LocalizationService.Current.GetString("AdminAccountDeleteProtectedError"), ToastKind.Warning);
            return;
        }

        var l10n = LocalizationService.Current;
        var ok = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString(row.IsUser ? "AdminUserDeleteConfirmTitle" : "AdminGroupDeleteConfirmTitle"),
            l10n.Format(row.IsUser ? "AdminUserDeleteConfirmMessage" : "AdminGroupDeleteConfirmMessage", row.Name),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!ok) return;

        if (row.IsUser)
        {
            await RunAdminMutationAsync(
                () => AppRuntimeServices.Current.NasAdminRepository.DeleteUserAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                    row.Name, _workspace.SavedProfile.UsernameHint),
                "AdminUserDeletedToast");
        }
        else
        {
            await RunAdminMutationAsync(
                () => AppRuntimeServices.Current.NasAdminRepository.DeleteGroupAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, row.Name),
                "AdminGroupDeletedToast");
        }
    }

    private async Task ShowUserUpsertModalAsync(NasUserItem? existing)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var isEdit = existing is not null;

        var nameBox = CreateInputBox(existing?.Name ?? string.Empty, l10n.GetString("AdminFieldUsername"));
        nameBox.IsEnabled = !isEdit;
        var descBox = CreateInputBox(existing?.Description ?? string.Empty, l10n.GetString("AdminAccountDescPlaceholder"));
        var emailBox = CreateInputBox(existing?.Email ?? string.Empty, l10n.GetString("AdminAccountEmailPlaceholder"));
        var pwdBox = CreatePasswordBox(l10n.GetString(isEdit ? "AdminPasswordLeaveBlankPlaceholder" : "AdminFieldPassword"));

        var expiryOpts = new List<AdminComboOption>
        {
            new("Normal", l10n.GetString("AdminAccountExpiryNormal")),
            new("Now", l10n.GetString("AdminAccountExpiryNow")),
            new("ScheduledDate", l10n.GetString("AdminAccountExpiryScheduled")),
        };
        var expiryCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = expiryOpts,
            SelectedIndex = existing?.ExpiryState switch
            {
                NasUserExpiryState.Now => 1,
                NasUserExpiryState.ScheduledDate => 2,
                _ => 0,
            },
        };
        var dateBox = CreateInputBox(
            existing?.ExpiryState == NasUserExpiryState.ScheduledDate ? existing.ExpiryRawValue : string.Empty,
            l10n.GetString("AdminAccountExpiryDatePlaceholder"));
        dateBox.IsVisible = expiryCombo.SelectedIndex == 2;
        expiryCombo.SelectionChanged += (_, _) => dateBox.IsVisible = expiryCombo.SelectedIndex == 2;

        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminFieldUsername"), nameBox));
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminAccountDescLabel"), descBox));
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminAccountEmailLabel"), emailBox));
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminFieldPassword"), pwdBox));
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminAccountExpiryLabel"), expiryCombo));
        form.Children.Add(dateBox);
        form.Children.Add(errText);

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(isEdit ? "AdminUserEditModalTitle" : "AdminUserCreateModalTitle"),
            form,
            width: 480,
            height: 490,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var username = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(username) || (!isEdit && string.IsNullOrEmpty(pwdBox.Text)))
                {
                    errText.Text = l10n.GetString("AdminUserValidationRequired");
                    errText.IsVisible = true;
                    return false;
                }

                if (!isEdit && NasAccountRules.IsReservedUser(username))
                {
                    errText.Text = l10n.GetString("AdminAccountReservedNameError");
                    errText.IsVisible = true;
                    return false;
                }

                var expiryState = expiryCombo.SelectedIndex switch
                {
                    1 => NasUserExpiryState.Now,
                    2 => NasUserExpiryState.ScheduledDate,
                    _ => NasUserExpiryState.Normal,
                };
                var expiryDate = expiryState == NasUserExpiryState.ScheduledDate ? (dateBox.Text ?? string.Empty).Trim() : null;
                if (expiryState == NasUserExpiryState.ScheduledDate && string.IsNullOrEmpty(expiryDate))
                {
                    errText.Text = l10n.GetString("AdminAccountExpiryDateRequired");
                    errText.IsVisible = true;
                    return false;
                }

                var ok = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString(isEdit ? "AdminUserEditConfirmTitle" : "AdminUserCreateConfirmTitle"),
                    l10n.Format(isEdit ? "AdminUserEditConfirmMessage" : "AdminUserCreateConfirmMessage", username),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!ok) return false;

                try
                {
                    var req = new NasUserUpsertRequest(
                        Name: username,
                        Description: (descBox.Text ?? string.Empty).Trim(),
                        Email: (emailBox.Text ?? string.Empty).Trim(),
                        ExpiryState: expiryState,
                        ExpiryDate: expiryDate,
                        Password: string.IsNullOrEmpty(pwdBox.Text) ? null : pwdBox.Text);
                    var repo = AppRuntimeServices.Current.NasAdminRepository;
                    var res = isEdit
                        ? await repo.UpdateUserAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req)
                        : await repo.CreateUserAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req);
                    ReportAdminMutationResult(res, isEdit ? "AdminUserUpdatedToast" : "AdminUserCreatedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    errText.Text = l10n.GetErrorMessage(ex);
                    errText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved) await LoadActivePaneAsync();
    }

    private async Task ShowGroupUpsertModalAsync(NasGroupItem? existing)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var isEdit = existing is not null;

        var nameBox = CreateInputBox(existing?.Name ?? string.Empty, l10n.GetString("AdminGroupNamePlaceholder"));
        nameBox.IsEnabled = !isEdit;
        var descBox = CreateInputBox(existing?.Description ?? string.Empty, l10n.GetString("AdminAccountDescPlaceholder"));
        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminGroupNameLabel"), nameBox));
        form.Children.Add(CreateLabeledInput(l10n.GetString("AdminAccountDescLabel"), descBox));
        form.Children.Add(errText);

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(isEdit ? "AdminGroupEditModalTitle" : "AdminGroupCreateModalTitle"),
            form,
            width: 460,
            height: 320,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var groupName = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(groupName))
                {
                    errText.Text = l10n.GetString("AdminGroupNameRequired");
                    errText.IsVisible = true;
                    return false;
                }

                if (!isEdit && NasAccountRules.IsReservedGroup(groupName))
                {
                    errText.Text = l10n.GetString("AdminAccountReservedNameError");
                    errText.IsVisible = true;
                    return false;
                }

                var ok = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString(isEdit ? "AdminGroupEditConfirmTitle" : "AdminGroupCreateConfirmTitle"),
                    l10n.Format(isEdit ? "AdminGroupEditConfirmMessage" : "AdminGroupCreateConfirmMessage", groupName),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!ok) return false;

                try
                {
                    var repo = AppRuntimeServices.Current.NasAdminRepository;
                    var desc = (descBox.Text ?? string.Empty).Trim();
                    var res = isEdit
                        ? await repo.UpdateGroupAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, groupName, desc)
                        : await repo.CreateGroupAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, groupName, desc);
                    ReportAdminMutationResult(res, isEdit ? "AdminGroupUpdatedToast" : "AdminGroupCreatedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    errText.Text = l10n.GetErrorMessage(ex);
                    errText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved) await LoadActivePaneAsync();
    }
}
