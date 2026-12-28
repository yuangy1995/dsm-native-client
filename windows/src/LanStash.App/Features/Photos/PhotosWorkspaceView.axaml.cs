using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Photos;

namespace LanStash.App.Features.Photos;

/// <summary>
/// Synology Photos 主工作区视图：
/// - 自动检测个人/共享空间可用性，仅双空间可用时显示简洁“我的照片 / 共享照片”切换器；
/// - 顶部常驻媒体类型分段胶囊（全部 / 照片 / 视频 / 实况照片）+ 整库实时计数 + 排序 + 按日/按月分组切换；
/// - 完整实现时间线（分页 + 虚拟化 + 整库跨月跳转 + 多维动态筛选）、文件夹（可点击下钻 + 封面 + 面包屑 + 增删改）、
///   相册（智能分类含人物圆形头像与地点 + 用户相册封面直读与下钻管理）、共享（共享给我 / 我共享的 / 照片收集）四大真实交互分区；
/// - 支持全量右键菜单、单点角标多选、按日分组全选、悬浮批量栏、拖放与目标选择器上传（经 TransferCenter 追踪进度）。
/// </summary>
public sealed partial class PhotosWorkspaceView : UserControl, ISectionNavigable, IDisposable
{
    private const int PageSize = 120;

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;
    private readonly Action<string> _showToast;

    private readonly ObservableCollection<PhotoTileItem> _tiles = [];
    private readonly ObservableCollection<PhotoDateGroup> _dateGroups = [];
    private readonly ObservableCollection<PhotoMonthChip> _monthChips = [];
    private readonly ObservableCollection<PhotoFolderBreadcrumb> _folderBreadcrumbs = [];
    private readonly ObservableCollection<PhotoCollectionCard> _inlineFolders = [];
    private readonly ObservableCollection<PhotoCollectionCard> _smartCategories = [];
    private readonly ObservableCollection<PhotoCollectionCard> _collectionCards = [];

    private readonly List<PhotoFolderBreadcrumb> _folderStack = [];
    private IReadOnlyList<PhotoTag> _availableTags = [];
    private IReadOnlyList<PhotoPlace> _availablePlaces = [];
    private PhotoSearchFilterOptions _searchFilterOptions = PhotoSearchFilterOptions.Empty;
    private IReadOnlyList<PhotoAlbum> _cachedAlbums = [];
    private IReadOnlyList<PhotoFolder> _cachedRootFolders = [];

    private PhotoSpace _space = PhotoSpace.Personal;
    private PhotoWorkspacePage _activePage = PhotoWorkspacePage.Timeline;
    private string _sharingSubTab = "WithMe";
    private string _activeMediaType = "all"; // "all" | "photo" | "video" | "live"
    private string _timelineGroupUnit = "day"; // "day" | "month"
    private string _sortBy = "takentime";
    private string _sortDirection = "desc";
    private bool _hasCheckedSpaces;
    private bool _hasLoadedOnce;
    private bool _isSuppressingFilterEvents;

    // 整库/当前容器的媒体类型实时计数与跨月时间线索引（按媒体类型分别缓存完整汇总，确保顶部计数与“全部月份”一致）
    private int? _pillAllCount;
    private int? _pillPhotoCount;
    private int? _pillVideoCount;
    private int? _pillLiveCount;
    private PhotoTimelineSummary? _allSummary;
    private PhotoTimelineSummary? _photoSummary;
    private PhotoTimelineSummary? _videoSummary;
    private PhotoTimelineSummary? _liveSummary;
    private readonly Dictionary<string, int> _observedLiveMonthCounts = new(StringComparer.Ordinal);

    // 分页与下钻状态
    private int _currentOffset;
    private bool _hasMorePages;
    private bool _isLoadingMore;
    private string? _activeMonthFilter;
    private PhotoAlbum? _drillAlbum;
    private PhotoPerson? _drillPerson;
    private PhotoPlace? _drillPlace;
    private PhotoConcept? _drillConcept;
    private PhotoTag? _drillTag;
    private string? _drillSmartMode; // "recently_added" | "videos" | "people_list" | "places_list" | "concepts_list" | "tags_list"

    private int _lastClickedTileIndex = -1;
    private bool _isSelectionMode;
    private PhotoTileItem? _pressedPhotoTile;
    private Point _pressedTileOrigin;
    private bool _suppressNextTileRelease;
    private MarqueeSelectionController? _marqueeController;
    private HashSet<PhotoTileItem> _marqueeBaselineSelection = [];
    private PhotoTileItem? _contextPhotoTile;
    private PhotoCollectionCard? _contextCollectionCard;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _thumbCts;
    private CancellationTokenSource? _summaryCts;
    private bool _isDestructiveActionInFlight;
    private bool _isCompactToolbarLayout;
    private bool _isDisposed;

    /// <summary>
    /// 供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。
    /// </summary>
    public PhotosWorkspaceView()
    {
        var services = AppRuntimeServices.Current;
        _workspace = services.SessionCoordinator.ActiveWorkspace;
        _hostWindow = null;
        _showToast = msg => services.ShowToast(msg, ToastKind.Info);
        InitializePhotosCore();
    }

    public PhotosWorkspaceView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _showToast = showToast;
        InitializePhotosCore();
    }

    private Window? ResolveHostWindow() =>
        _hostWindow ?? TopLevel.GetTopLevel(this) as Window;

    private void PhotosTopToolbar_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width > 0 && e.NewSize.Width < 860;
        if (compact == _isCompactToolbarLayout)
        {
            return;
        }

        _isCompactToolbarLayout = compact;
        var searchCol = PhotosTopToolbarGrid.ColumnDefinitions[2];
        if (compact)
        {
            Grid.SetColumnSpan(PhotosNavPanel, 4);
            Grid.SetRow(SearchBoxHost, 1);
            Grid.SetColumn(SearchBoxHost, 0);
            Grid.SetColumnSpan(SearchBoxHost, 3);
            SearchBoxHost.Margin = new Thickness(0, 6, 0, 0);
            searchCol.MinWidth = 0;
            searchCol.MaxWidth = double.PositiveInfinity;

            Grid.SetRow(PhotosRightActionsPanel, 1);
            Grid.SetColumn(PhotosRightActionsPanel, 3);
            PhotosRightActionsPanel.Margin = new Thickness(6, 6, 0, 0);
        }
        else
        {
            Grid.SetColumnSpan(PhotosNavPanel, 1);
            Grid.SetRow(SearchBoxHost, 0);
            Grid.SetColumn(SearchBoxHost, 2);
            Grid.SetColumnSpan(SearchBoxHost, 1);
            SearchBoxHost.Margin = new Thickness(8, 0, 0, 0);
            searchCol.MinWidth = 150;
            searchCol.MaxWidth = 240;

            Grid.SetRow(PhotosRightActionsPanel, 0);
            Grid.SetColumn(PhotosRightActionsPanel, 3);
            PhotosRightActionsPanel.Margin = new Thickness(6, 0, 0, 0);
        }
    }

    private void InitializePhotosCore()
    {
        InitializeComponent();

        PhotoGroupsControl.ItemsSource = _dateGroups;
        MonthJumpChipsControl.ItemsSource = _monthChips;
        FolderBreadcrumbsControl.ItemsSource = _folderBreadcrumbs;
        InlineFoldersControl.ItemsSource = _inlineFolders;
        SmartCategoriesControl.ItemsSource = _smartCategories;
        CollectionCardsControl.ItemsSource = _collectionCards;

        _isSuppressingFilterEvents = true;
        SortOrderCombo.SelectedIndex = 0;
        FilterRatingCombo.SelectedIndex = 0;
        _isSuppressingFilterEvents = false;

        var tileMenu = new ContextMenu();
        tileMenu.Opening += PhotoTileContextMenu_Opening;
        PhotosScrollViewer.ContextMenu = tileMenu;

        var cardMenu = new ContextMenu();
        cardMenu.Opening += CollectionCardContextMenu_Opening;
        CollectionsScrollViewer.ContextMenu = cardMenu;

        _marqueeController = new MarqueeSelectionController(
            surface: PhotosMainContentGrid,
            overlayCanvas: PhotosMarqueeCanvas,
            canStartMarquee: (source, _) =>
            {
                if (!PhotosScrollViewer.IsVisible || _tiles.Count == 0)
                {
                    return false;
                }

                // 排除悬浮批量操作栏与顶部文件夹卡片
                if (IsInsideControl(source, BatchActionBar) || IsInsideControl(source, InlineFoldersSection))
                {
                    return false;
                }

                var hitTile = FindAncestorPhotoTile(source);
                _marqueeController?.MarkStartedOnBlank(hitTile is null);
                // 照片网格无内部拖拽移动冲突：无论从空白处还是直接从照片上按下拖拽，超过阈值即启动平滑框选！
                return true;
            },
            getScrollViewer: () => PhotosScrollViewer.IsVisible ? PhotosScrollViewer : null,
            hitTestItems: HitTestPhotoTilesInOverlayRect,
            applySelection: ApplyPhotoMarqueeSelection,
            onBlankClick: hasModifier =>
            {
                if (!hasModifier && (_isSelectionMode || SelectedTiles.Count > 0))
                {
                    ClearPhotoSelection();
                }
            },
            onMarqueeStarted: () =>
            {
                _pressedPhotoTile = null;
                _suppressNextTileRelease = true;
                _marqueeBaselineSelection = SelectedTiles.ToHashSet();
                _isSelectionMode = true;
                UpdateBatchActionBar();
            },
            onMarqueeEnded: _ =>
            {
                _marqueeBaselineSelection.Clear();
                if (SelectedTiles.Count == 0)
                {
                    _isSelectionMode = false;
                    UpdateBatchActionBar();
                }

                Dispatcher.UIThread.Post(() => _suppressNextTileRelease = false, DispatcherPriority.Background);
            });

        AddHandler(DragDrop.DragOverEvent, OnPhotosDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnPhotosDragLeave);
        AddHandler(DragDrop.DropEvent, OnPhotosDrop);

        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;

        UpdateTabVisuals();
        UpdateSpaceSwitcherVisuals();
        UpdateMediaTypePillsVisual();
        UpdateTimelineGroupUnitVisuals();
    }

    /// <summary>
    /// 实现 ISectionNavigable：支持从侧边栏平滑切换至时间线、文件夹、相册、人物、地点、标签或共享。
    /// </summary>
    public void NavigateToSection(WorkspaceSection section)
    {
        var targetPage = section.EffectivePhotoPage;
        if (_hasLoadedOnce && targetPage == _activePage && !IsInAlbumDrillDown)
        {
            return;
        }

        _hasLoadedOnce = true;
        SwitchToPage(targetPage);
    }

    private bool IsInAlbumDrillDown =>
        _drillAlbum is not null || _drillPerson is not null || _drillPlace is not null ||
        _drillConcept is not null || _drillTag is not null || !string.IsNullOrEmpty(_drillSmartMode);

    private bool IsShowingGridView =>
        _activePage == PhotoWorkspacePage.Timeline ||
        _activePage == PhotoWorkspacePage.Folders ||
        (_activePage == PhotoWorkspacePage.Albums &&
         (_drillAlbum is not null || _drillPerson is not null || _drillPlace is not null ||
          _drillConcept is not null || _drillTag is not null ||
          _drillSmartMode is "recently_added" or "videos")) ||
        (_activePage == PhotoWorkspacePage.Sharing && _drillAlbum is not null);

    private long CurrentFolderId => _folderStack.Count > 0 ? _folderStack[^1].FolderId : 0;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;

        // 切到设置页切换语言时当前视图可能处于脱离视觉树状态，重新挂载时必须全量刷新本地化文案与日期分组。
        RefreshAllLocalizedUi();

        if (!_hasCheckedSpaces && _workspace is not null)
        {
            _hasCheckedSpaces = true;
            _ = CheckSpacesAndFilterOptionsAsync();
        }

        if (!_hasLoadedOnce && _workspace is not null)
        {
            _hasLoadedOnce = true;
            _ = LoadCurrentViewAsync(resetPagination: true);
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
        CancelAndDisposeCts(ref _thumbCts);
        CancelAndDisposeCts(ref _summaryCts);
    }

    /// <summary>
    /// 在切号、登出或主窗口释放缓存视图时取消后台加载、退订语言事件并释放缓存缩略图位图。
    /// </summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _marqueeController?.Dispose();
        _marqueeController = null;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
        CancelAndDisposeCts(ref _loadCts);
        CancelAndDisposeCts(ref _thumbCts);
        CancelAndDisposeCts(ref _summaryCts);
        DisposeTileThumbnails();
        DisposeInlineFolderCovers();
        DisposeCollectionCovers();
    }

    private void DisposeTileThumbnails()
    {
        foreach (var tile in _tiles)
        {
            if (tile.Thumbnail is { } bmp)
            {
                tile.Thumbnail = null;
                bmp.Dispose();
            }
        }
    }

    private void DisposeInlineFolderCovers()
    {
        foreach (var card in _inlineFolders)
        {
            if (card.CoverThumbnail is { } bmp)
            {
                card.CoverThumbnail = null;
                bmp.Dispose();
            }
        }
    }

    private void DisposeCollectionCovers()
    {
        foreach (var card in _collectionCards)
        {
            if (card.CoverThumbnail is { } bmp)
            {
                card.CoverThumbnail = null;
                bmp.Dispose();
            }
        }
    }

    private static void CancelAndDisposeCts(ref CancellationTokenSource? cts)
    {
        var existing = Interlocked.Exchange(ref cts, null);
        if (existing is null)
        {
            return;
        }

        try
        {
            existing.Cancel();
        }
        catch
        {
        }

        existing.Dispose();
    }

    private static string FormatPhotoMutationFailure(MutationResult result)
    {
        var l10n = LocalizationService.Current;
        return result.Status switch
        {
            MutationResultStatus.PermissionDenied => l10n.GetString("ErrorPermissionDenied"),
            MutationResultStatus.Unsupported => l10n.GetString("ErrorVersionUnsupported"),
            MutationResultStatus.SubmittedButUnverified or MutationResultStatus.PartialSuccess =>
                l10n.GetString("FilesOperationPartialToast"),
            MutationResultStatus.CancelledBeforeSubmission or MutationResultStatus.CancellationRequestedAfterSubmission =>
                l10n.GetString("ErrorCancelled"),
            _ => l10n.GetString("ErrorUnknownRetryable"),
        };
    }

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RefreshAllLocalizedUi);

    private void RefreshAllLocalizedUi()
    {
        RebuildAdvancedFilterDropdowns();
        UpdateCreateContextTooltip();
        UpdateMediaTypeBarVisibility();
        UpdateMediaTypePillsVisual();

        if (_folderStack.Count > 0)
        {
            _folderStack[0] = _folderStack[0] with
            {
                DisplayName = LocalizationService.Current.GetString("PhotosFoldersRootLabel"),
            };
            SyncFolderBreadcrumbsUi();
        }

        if (_smartCategories.Count > 0)
        {
            var loc = LocalizationService.Current;
            _smartCategories.Clear();
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("recently_added", loc.GetString("PhotosSmartRecentlyAdded"), MacIcons.Clock));
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("people_list", loc.GetString("PhotosTabPeopleBtn.Content"), MacIcons.Users));
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("places_list", loc.GetString("PhotosSmartPlaces"), MacIcons.Globe));
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("tags_list", loc.GetString("PhotosSmartTags"), MacIcons.Pin));
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("videos", loc.GetString("PhotosSmartVideos"), MacIcons.Video));
            _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("concepts_list", loc.GetString("PhotosSmartConcepts"), MacIcons.Search));
            CollectionsSectionTitleText.Text = loc.GetString("PhotosUserAlbumsHeader");
        }

        foreach (var tile in _tiles)
        {
            tile.RefreshLocalizedProperties();
        }

        if (_tiles.Count > 0)
        {
            RebuildDateGroupsFromTiles();
        }

        RebuildMonthChips();
        UpdateContextSubBar();
        if (EmptyStatePanel.IsVisible)
        {
            ShowEmptyState(isFiltered: false);
        }

        if (!ErrorStatePanel.IsVisible && !LoadingPanel.IsVisible && IsShowingGridView)
        {
            UpdatePhotoCountText();
        }

        UpdateBatchActionBar();
    }

    private async Task CheckSpacesAndFilterOptionsAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        try
        {
            var availability = await repo.CheckAvailableSpacesAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session).ConfigureAwait(false);

            Dispatcher.UIThread.Post(() =>
            {
                // 严格遵守 UI_GUIDELINES_ZH：仅当个人空间与共享空间均可用时显示简洁切换器；单空间时彻底隐藏。
                SpaceSwitcherPanel.IsVisible = availability.ShouldShowSpaceSwitcher;
                if (!availability.AvailableSpaces.Contains(_space) && availability.AvailableSpaces.Count > 0)
                {
                    _space = availability.AvailableSpaces[0];
                    UpdateSpaceSwitcherVisuals();
                    _ = LoadCurrentViewAsync(resetPagination: true);
                }
            });
        }
        catch
        {
            Dispatcher.UIThread.Post(() => SpaceSwitcherPanel.IsVisible = false);
        }

        await RefreshFilterOptionsAsync();
    }

    private async Task RefreshAvailableTagsAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        try
        {
            _availableTags = await AppRuntimeServices.Current.PhotosRepository.ListTagsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _space).ConfigureAwait(false);
            Dispatcher.UIThread.Post(RebuildAdvancedFilterDropdowns);
        }
        catch
        {
            _availableTags = [];
            Dispatcher.UIThread.Post(RebuildAdvancedFilterDropdowns);
        }
    }

    private async Task RefreshFilterOptionsAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        var profile = _workspace.ActiveConnectionProfile;
        var caps = _workspace.Capabilities;
        var session = _workspace.Session;

        var tagsTask = Task.Run(async () =>
        {
            try { return await repo.ListTagsAsync(profile, caps, session, _space).ConfigureAwait(false); }
            catch { return (IReadOnlyList<PhotoTag>)[]; }
        });
        var placesTask = Task.Run(async () =>
        {
            try { return await repo.ListPlacesAsync(profile, caps, session, _space, limit: 100).ConfigureAwait(false); }
            catch { return (IReadOnlyList<PhotoPlace>)[]; }
        });
        var filterTask = Task.Run(async () =>
        {
            try { return await repo.GetSearchFilterOptionsAsync(profile, caps, session, _space).ConfigureAwait(false); }
            catch { return PhotoSearchFilterOptions.Empty; }
        });

        await Task.WhenAll(tagsTask, placesTask, filterTask).ConfigureAwait(false);
        _availableTags = tagsTask.Result;
        _availablePlaces = placesTask.Result;
        _searchFilterOptions = filterTask.Result;

        Dispatcher.UIThread.Post(RebuildAdvancedFilterDropdowns);
    }

    private void RebuildAdvancedFilterDropdowns()
    {
        _isSuppressingFilterEvents = true;
        try
        {
            var l10n = LocalizationService.Current;

            // 标签
            var prevTagId = (FilterTagCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
            FilterTagCombo.Items.Clear();
            FilterTagCombo.Items.Add(new ComboBoxItem { Tag = null, Content = l10n.GetString("PhotosFilterTagAll") });
            var tagSelIdx = 0;
            for (var i = 0; i < _availableTags.Count; i++)
            {
                var tag = _availableTags[i];
                FilterTagCombo.Items.Add(new ComboBoxItem { Tag = tag.Id, Content = tag.Name });
                if (prevTagId.HasValue && prevTagId.Value == tag.Id) tagSelIdx = i + 1;
            }

            FilterTagCombo.SelectedIndex = tagSelIdx;

            // 地点（优先取 Geocoding.list，缺省回退 Search.Filter.list）
            var prevLocId = (FilterLocationCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
            FilterLocationCombo.Items.Clear();
            FilterLocationCombo.Items.Add(new ComboBoxItem { Tag = null, Content = l10n.GetString("PhotosFilterLocationAll") });
            var locSelIdx = 0;
            if (_availablePlaces.Count > 0)
            {
                for (var i = 0; i < _availablePlaces.Count; i++)
                {
                    var place = _availablePlaces[i];
                    FilterLocationCombo.Items.Add(new ComboBoxItem { Tag = place.Id, Content = place.Name });
                    if (prevLocId.HasValue && prevLocId.Value == place.Id) locSelIdx = i + 1;
                }
            }
            else
            {
                for (var i = 0; i < _searchFilterOptions.Locations.Count; i++)
                {
                    var locOpt = _searchFilterOptions.Locations[i];
                    FilterLocationCombo.Items.Add(new ComboBoxItem { Tag = (long)locOpt.Id, Content = locOpt.Name });
                    if (prevLocId.HasValue && prevLocId.Value == locOpt.Id) locSelIdx = i + 1;
                }
            }

            FilterLocationCombo.SelectedIndex = locSelIdx;
            FilterLocationPanel.IsVisible = FilterLocationCombo.Items.Count > 1;

            // 相机（Search.Filter.list v3）
            var prevCamId = (FilterCameraCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
            FilterCameraCombo.Items.Clear();
            FilterCameraCombo.Items.Add(new ComboBoxItem { Tag = null, Content = l10n.GetString("PhotosFilterCameraAll") });
            var camSelIdx = 0;
            for (var i = 0; i < _searchFilterOptions.Cameras.Count; i++)
            {
                var cam = _searchFilterOptions.Cameras[i];
                FilterCameraCombo.Items.Add(new ComboBoxItem { Tag = cam.Id, Content = cam.Name });
                if (prevCamId.HasValue && prevCamId.Value == cam.Id) camSelIdx = i + 1;
            }

            FilterCameraCombo.SelectedIndex = camSelIdx;
            FilterCameraPanel.IsVisible = _searchFilterOptions.Cameras.Count > 0;

            // 镜头（Search.Filter.list v3）
            var prevLensId = (FilterLensCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
            FilterLensCombo.Items.Clear();
            FilterLensCombo.Items.Add(new ComboBoxItem { Tag = null, Content = l10n.GetString("PhotosFilterLensAll") });
            var lensSelIdx = 0;
            for (var i = 0; i < _searchFilterOptions.Lenses.Count; i++)
            {
                var lens = _searchFilterOptions.Lenses[i];
                FilterLensCombo.Items.Add(new ComboBoxItem { Tag = lens.Id, Content = lens.Name });
                if (prevLensId.HasValue && prevLensId.Value == lens.Id) lensSelIdx = i + 1;
            }

            FilterLensCombo.SelectedIndex = lensSelIdx;
            FilterLensPanel.IsVisible = _searchFilterOptions.Lenses.Count > 0;
        }
        finally
        {
            _isSuppressingFilterEvents = false;
        }
    }

    private void SwitchToPage(PhotoWorkspacePage page)
    {
        _activePage = page switch
        {
            PhotoWorkspacePage.Folders => PhotoWorkspacePage.Folders,
            PhotoWorkspacePage.Albums or PhotoWorkspacePage.People or PhotoWorkspacePage.Tags or PhotoWorkspacePage.Places => PhotoWorkspacePage.Albums,
            PhotoWorkspacePage.Sharing => PhotoWorkspacePage.Sharing,
            _ => PhotoWorkspacePage.Timeline,
        };

        ClearDrillDownState();
        // 切换顶层分区时重置媒体类型筛选，防止从时间线“实况照片/视频”切入“文件夹”时残留筛选态。
        _activeMediaType = "all";
        if (page == PhotoWorkspacePage.People)
        {
            _drillSmartMode = "people_list";
        }
        else if (page == PhotoWorkspacePage.Places)
        {
            _drillSmartMode = "places_list";
        }
        else if (page == PhotoWorkspacePage.Tags)
        {
            _drillSmartMode = "tags_list";
        }

        if (_activePage == PhotoWorkspacePage.Folders && _folderStack.Count == 0)
        {
            ResetFolderBreadcrumbs();
        }

        ResetPillCounts();
        UpdateTabVisuals();
        UpdateMediaTypeBarVisibility();
        MotionTransitions.AnimateEnter(
            IsShowingGridView ? PhotosScrollViewer : CollectionsScrollViewer,
            slideY: 8,
            durationMs: 185);
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void ClearDrillDownState()
    {
        _drillAlbum = null;
        _drillPerson = null;
        _drillPlace = null;
        _drillConcept = null;
        _drillTag = null;
        _drillSmartMode = null;
        _activeMonthFilter = null;
    }

    private void ResetPillCounts()
    {
        _pillAllCount = null;
        _pillPhotoCount = null;
        _pillVideoCount = null;
        _pillLiveCount = null;
        _allSummary = null;
        _photoSummary = null;
        _videoSummary = null;
        _liveSummary = null;
        _observedLiveMonthCounts.Clear();
        UpdateMediaTypePillsVisual();
    }

    private void ResetFolderBreadcrumbs()
    {
        _folderStack.Clear();
        _folderStack.Add(new PhotoFolderBreadcrumb(0, LocalizationService.Current.GetString("PhotosFoldersRootLabel"), IsLast: true));
        SyncFolderBreadcrumbsUi();
    }

    private void SyncFolderBreadcrumbsUi()
    {
        _folderBreadcrumbs.Clear();
        for (var i = 0; i < _folderStack.Count; i++)
        {
            var entry = _folderStack[i];
            _folderBreadcrumbs.Add(entry with { IsLast = i == _folderStack.Count - 1 });
        }

        FolderBackButton.IsEnabled = _folderStack.Count > 1;
    }

    private void UpdateTabVisuals()
    {
        TabTimelineBtn.Classes.Set("active", _activePage == PhotoWorkspacePage.Timeline);
        TabFoldersBtn.Classes.Set("active", _activePage == PhotoWorkspacePage.Folders);
        TabAlbumsBtn.Classes.Set("active", _activePage == PhotoWorkspacePage.Albums);
        TabSharingBtn.Classes.Set("active", _activePage == PhotoWorkspacePage.Sharing);
        UpdateCreateContextTooltip();
    }

    private void UpdateCreateContextTooltip()
    {
        var key = _activePage == PhotoWorkspacePage.Folders
            ? "FilesNewFolderButton.Content"
            : "PhotosCreateAlbumTooltip";
        var label = LocalizationService.Current.GetString(key);
        ToolTip.SetTip(CreateContextButton, label);
    }

    private void UpdateSpaceSwitcherVisuals()
    {
        SpacePersonalBtn.Classes.Set("active", _space == PhotoSpace.Personal);
        SpaceSharedBtn.Classes.Set("active", _space == PhotoSpace.Shared);
    }

    private void UpdateMediaTypeBarVisibility()
    {
        var inSmartVideos = _drillSmartMode == "videos";
        var inRecentlyAdded = _drillSmartMode == "recently_added";
        var isFoldersPage = _activePage == PhotoWorkspacePage.Folders;
        var isFolderRoot = isFoldersPage && _folderStack.Count <= 1;
        var showMediaBar = PhotoWorkspaceUiRules.ShouldShowMediaToolbar(
            IsShowingGridView,
            isFoldersPage,
            _tiles.Count,
            HasActiveFilters(),
            isFolderRoot: isFolderRoot);

        MediaTypeBarPanel.IsVisible = showMediaBar;
        TimelineGroupingPanel.IsVisible = showMediaBar;

        // 进入“视频”智能分类后隐藏无意义的“仅照片 (0)”与“实况照片 (0)”胶囊。
        TypePhotoPill.IsVisible = !inSmartVideos;
        TypeLivePill.IsVisible = !inSmartVideos;

        // “最近添加”按添加时间排序，隐藏会误导用户的“拍摄时间”下拉框并显示“添加时间 (最新)”标签。
        SortOrderCombo.IsVisible = !inRecentlyAdded;
        RecentSortBadge.IsVisible = inRecentlyAdded;
    }

    private void UpdateMediaTypePillsVisual()
    {
        var l10n = LocalizationService.Current;
        var effectiveType = _drillSmartMode == "videos" ? "video" : _activeMediaType;

        TypeAllPill.Classes.Set("active", effectiveType == "all");
        TypePhotoPill.Classes.Set("active", effectiveType == "photo");
        TypeVideoPill.Classes.Set("active", effectiveType == "video");
        TypeLivePill.Classes.Set("active", effectiveType == "live");

        TypeAllPill.Content = FormatPillLabel(l10n.GetString("PhotosFilterTypeAll"), _pillAllCount);
        TypePhotoPill.Content = FormatPillLabel(l10n.GetString("PhotosFilterTypePhoto"), _pillPhotoCount);
        TypeVideoPill.Content = FormatPillLabel(l10n.GetString("PhotosFilterTypeVideo"), _pillVideoCount);
        TypeLivePill.Content = FormatPillLabel(l10n.GetString("PhotosFilterTypeLive"), _pillLiveCount);
    }

    private static string FormatPillLabel(string label, int? count) =>
        count.HasValue
            ? LocalizationService.Current.Format("PhotosTypePillCount", label, count.Value)
            : label;

    private void UpdateTimelineGroupUnitVisuals()
    {
        GroupDayBtn.Classes.Set("active", _timelineGroupUnit == "day");
        GroupMonthBtn.Classes.Set("active", _timelineGroupUnit == "month");
    }

    private bool HasActiveFilters()
    {
        var ratingTag = (FilterRatingCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var tagId = (FilterTagCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var locId = (FilterLocationCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var camId = (FilterCameraCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        var lensId = (FilterLensCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        return !string.IsNullOrWhiteSpace(SearchBox.Text) ||
               _activeMediaType != "all" ||
               (!string.IsNullOrEmpty(ratingTag) && ratingTag != "0") ||
               tagId.HasValue ||
               locId.HasValue ||
               camId.HasValue ||
               lensId.HasValue ||
               FilterDateFromPicker.SelectedDate.HasValue ||
               FilterDateToPicker.SelectedDate.HasValue ||
               !string.IsNullOrEmpty(_activeMonthFilter);
    }

    private bool HasNonKeywordFilters()
    {
        var ratingTag = (FilterRatingCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var tagId = (FilterTagCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var locId = (FilterLocationCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var camId = (FilterCameraCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        var lensId = (FilterLensCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        return _activeMediaType != "all" ||
               (!string.IsNullOrEmpty(ratingTag) && ratingTag != "0") ||
               tagId.HasValue ||
               locId.HasValue ||
               camId.HasValue ||
               lensId.HasValue ||
               FilterDateFromPicker.SelectedDate.HasValue ||
               FilterDateToPicker.SelectedDate.HasValue ||
               !string.IsNullOrEmpty(_activeMonthFilter);
    }

    private void UpdateFilterButtonState()
    {
        ToggleFilterButton.Classes.Set("active", FilterBarPanel.IsVisible || HasActiveFilters());
    }

    private void UpdateContextSubBar()
    {
        MonthJumpScroll.IsVisible = false;
        FolderBreadcrumbPanel.IsVisible = false;
        DrillDownHeaderPanel.IsVisible = false;
        SharingSubTabsPanel.IsVisible = false;
        NewFolderSubButton.IsVisible = false;
        RenameAlbumSubButton.IsVisible = false;
        ShareAlbumSubButton.IsVisible = false;
        DeleteAlbumSubButton.IsVisible = false;
        NewTagSubButton.IsVisible = false;

        var showBar = false;
        if (_activePage == PhotoWorkspacePage.Timeline && _monthChips.Count > 1)
        {
            MonthJumpScroll.IsVisible = true;
            showBar = true;
        }
        else if (_activePage == PhotoWorkspacePage.Folders)
        {
            FolderBreadcrumbPanel.IsVisible = true;
            NewFolderSubButton.IsVisible = true;
            showBar = true;
        }
        else if (_activePage == PhotoWorkspacePage.Albums && IsInAlbumDrillDown)
        {
            DrillDownHeaderPanel.IsVisible = true;
            DrillDownTitleText.Text = ResolveDrillDownTitle();
            if (_drillAlbum is not null)
            {
                RenameAlbumSubButton.IsVisible = true;
                ShareAlbumSubButton.IsVisible = true;
                DeleteAlbumSubButton.IsVisible = true;
            }
            else if (_drillSmartMode == "tags_list")
            {
                NewTagSubButton.IsVisible = true;
            }

            showBar = true;
        }
        else if (_activePage == PhotoWorkspacePage.Sharing)
        {
            if (_drillAlbum is not null)
            {
                DrillDownHeaderPanel.IsVisible = true;
                DrillDownTitleText.Text = _drillAlbum.Name;
            }
            else
            {
                SharingSubTabsPanel.IsVisible = true;
                SharingWithMeBtn.Classes.Set("active", _sharingSubTab == "WithMe");
                SharingWithOthersBtn.Classes.Set("active", _sharingSubTab == "WithOthers");
                SharingRequestsBtn.Classes.Set("active", _sharingSubTab == "PhotoRequests");
            }

            showBar = true;
        }

        ContextSubBar.IsVisible = showBar;
    }

    private string ResolveDrillDownTitle()
    {
        var l10n = LocalizationService.Current;
        if (_drillAlbum is not null) return _drillAlbum.Name;
        if (_drillPerson is not null) return string.IsNullOrWhiteSpace(_drillPerson.Name) ? l10n.Format("PhotosUnnamedPerson", _drillPerson.Id) : _drillPerson.Name;
        if (_drillPlace is not null) return _drillPlace.Name;
        if (_drillConcept is not null) return _drillConcept.Name;
        if (_drillTag is not null) return _drillTag.Name;
        return _drillSmartMode switch
        {
            "recently_added" => l10n.GetString("PhotosSmartRecentlyAdded"),
            "videos" => l10n.GetString("PhotosSmartVideos"),
            "people_list" => l10n.GetString("PhotosTabPeopleBtn.Content"),
            "places_list" => l10n.GetString("PhotosSmartPlaces"),
            "concepts_list" => l10n.GetString("PhotosSmartConcepts"),
            "tags_list" => l10n.GetString("PhotosSmartTags"),
            _ => string.Empty,
        };
    }

    // ==================== 主数据加载（4 大真实交互分区 + 整库汇总计数 + 分页） ====================

    private CancellationToken ResetLoadCts()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        return _loadCts.Token;
    }

    private async Task LoadCurrentViewAsync(bool resetPagination)
    {
        if (_workspace is null)
        {
            return;
        }

        if (resetPagination)
        {
            _currentOffset = 0;
            _hasMorePages = false;
            DisposeTileThumbnails();
            _tiles.Clear();
            _dateGroups.Clear();
            DisposeInlineFolderCovers();
            _inlineFolders.Clear();
            InlineFoldersSection.IsVisible = false;
            PhotoCountText.Text = string.Empty;
            if (_activePage != PhotoWorkspacePage.Timeline)
            {
                _monthChips.Clear();
            }

            ClearPhotoSelection();
        }

        var ct = ResetLoadCts();
        CancelAndDisposeCts(ref _thumbCts);
        _thumbCts = new CancellationTokenSource();
        var thumbCt = _thumbCts.Token;

        UpdateMediaTypeBarVisibility();
        UpdateMediaTypePillsVisual();
        UpdateFilterButtonState();
        if (resetPagination)
        {
            SetLoading(true);
        }

        try
        {
            if (_activePage == PhotoWorkspacePage.Timeline)
            {
                if (resetPagination)
                {
                    _ = RefreshTimelineSummaryCountsAsync();
                }

                await LoadTimelinePageAsync(resetPagination, ct, thumbCt);
            }
            else if (_activePage == PhotoWorkspacePage.Folders)
            {
                await LoadFoldersViewAsync(resetPagination, ct, thumbCt);
            }
            else if (_activePage == PhotoWorkspacePage.Albums)
            {
                await LoadAlbumsOrDrillViewAsync(resetPagination, ct, thumbCt);
            }
            else if (_activePage == PhotoWorkspacePage.Sharing)
            {
                await LoadSharingViewAsync(resetPagination, ct, thumbCt);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (AppErrorException ex) when (ex.DsmCode == 801)
        {
            ShowErrorState(LocalizationService.Current.GetString("PhotosSharedSpaceDisabled"));
        }
        catch (Exception ex)
        {
            ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            SetLoading(false);
            _isLoadingMore = false;
            UpdateMediaTypeBarVisibility();
            UpdateContextSubBar();
        }
    }

    private PhotoItemQuery BuildPhotoQuery(
        int offset,
        string? mediaTypeOverride = null,
        bool useServerLiveBypass = false,
        int? limitOverride = null)
    {
        var ratingTag = (FilterRatingCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var tagId = (FilterTagCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var locationId = (FilterLocationCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        var cameraId = (FilterCameraCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        var lensId = (FilterLensCombo.SelectedItem as ComboBoxItem)?.Tag as int?;

        int? rating = int.TryParse(ratingTag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r > 0 ? r : null;
        var chosenType = mediaTypeOverride ?? (_drillSmartMode == "videos" ? "video" : _activeMediaType);
        string? mediaType = chosenType switch
        {
            "photo" => "photo",
            "video" => "video",
            "live" => useServerLiveBypass ? null : "live",
            _ => null,
        };

        long? startUnix = FilterDateFromPicker.SelectedDate is { } dFrom
            ? new DateTimeOffset(dFrom.Date, TimeZoneInfo.Local.GetUtcOffset(dFrom.Date)).ToUnixTimeSeconds()
            : null;
        long? endUnix = FilterDateToPicker.SelectedDate is { } dTo
            ? new DateTimeOffset(dTo.Date.AddDays(1).AddSeconds(-1), TimeZoneInfo.Local.GetUtcOffset(dTo.Date)).ToUnixTimeSeconds()
            : null;

        if (!string.IsNullOrEmpty(_activeMonthFilter) &&
            DateTime.TryParseExact(_activeMonthFilter + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
        {
            var monthEnd = monthStart.AddMonths(1).AddSeconds(-1);
            startUnix = new DateTimeOffset(monthStart, TimeZoneInfo.Local.GetUtcOffset(monthStart)).ToUnixTimeSeconds();
            endUnix = new DateTimeOffset(monthEnd, TimeZoneInfo.Local.GetUtcOffset(monthEnd)).ToUnixTimeSeconds();
        }

        var sortBy = _drillSmartMode == "recently_added" ? "indexed_time" : _sortBy;
        var sortDir = _drillSmartMode == "recently_added" ? "desc" : _sortDirection;

        return new PhotoItemQuery(
            Space: _space,
            Offset: offset,
            Limit: limitOverride ?? PageSize,
            FolderId: _activePage == PhotoWorkspacePage.Folders ? CurrentFolderId : null,
            AlbumId: _drillAlbum?.Id,
            PersonId: _drillPerson?.Id,
            ConceptId: _drillConcept?.Id,
            TagId: _drillTag?.Id ?? tagId,
            Type: mediaType,
            Rating: rating,
            StartTimeUnixSeconds: startUnix,
            EndTimeUnixSeconds: endUnix,
            SortBy: sortBy,
            SortDirection: sortDir,
            LocationId: _drillPlace?.Id ?? locationId,
            CameraId: cameraId,
            LensId: lensId,
            RecentlyAdded: _drillSmartMode == "recently_added",
            PreferSimpleList: _drillSmartMode == "videos");
    }

    /// <summary>
    /// 按 photos-library.md 分页规范连续扫描原始分页并按原始返回条数推进 offset，
    /// 解决实况照片在客户端筛选时单页硬上限停在首批次命中数（如 50 条）的问题。
    /// </summary>
    private async Task<(IReadOnlyList<PhotoItem> Items, int TotalRawConsumed, bool HasMore)> FetchClientFilteredLivePageAsync(
        IPhotosRepository repo,
        string? keywordFilter,
        CancellationToken ct)
    {
        if (_workspace is null)
        {
            return ([], 0, false);
        }

        const int liveBatchLimit = 200;
        const int maxScanBatches = 10;

        var collected = new List<PhotoItem>(PageSize);
        var totalRawConsumed = 0;
        var lastBatchCount = 0;

        for (var batchIdx = 0; batchIdx < maxScanBatches; batchIdx++)
        {
            ct.ThrowIfCancellationRequested();
            var query = BuildPhotoQuery(
                _currentOffset + totalRawConsumed,
                useServerLiveBypass: true,
                limitOverride: liveBatchLimit);
            var batch = await repo.ListItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                query,
                ct);
            if (ct.IsCancellationRequested)
            {
                return (collected, totalRawConsumed, false);
            }

            lastBatchCount = batch.Count;
            totalRawConsumed += lastBatchCount;

            foreach (var item in batch)
            {
                if (!item.IsLivePhoto)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(keywordFilter) &&
                    !item.Filename.Contains(keywordFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                collected.Add(item);
            }

            if (lastBatchCount < liveBatchLimit || collected.Count >= PageSize)
            {
                break;
            }
        }

        return (collected, totalRawConsumed, lastBatchCount >= liveBatchLimit);
    }

    private async Task RefreshTimelineSummaryCountsAsync()
    {
        if (_workspace is null || _activePage != PhotoWorkspacePage.Timeline)
        {
            return;
        }

        CancelAndDisposeCts(ref _summaryCts);
        _summaryCts = new CancellationTokenSource();
        var ct = _summaryCts.Token;

        var repo = AppRuntimeServices.Current.PhotosRepository;
        var profile = _workspace.ActiveConnectionProfile;
        var caps = _workspace.Capabilities;
        var session = _workspace.Session;

        // 构造不带媒体类型但保留其余筛选条件的基线查询，以获取精准的 全部 / 照片 / 视频 整库计数与月份桶。
        var baseQuery = BuildPhotoQuery(0, mediaTypeOverride: "all") with { StartTimeUnixSeconds = null, EndTimeUnixSeconds = null };
        if (FilterDateFromPicker.SelectedDate is { } dFrom)
        {
            baseQuery = baseQuery with { StartTimeUnixSeconds = new DateTimeOffset(dFrom.Date, TimeZoneInfo.Local.GetUtcOffset(dFrom.Date)).ToUnixTimeSeconds() };
        }

        if (FilterDateToPicker.SelectedDate is { } dTo)
        {
            baseQuery = baseQuery with { EndTimeUnixSeconds = new DateTimeOffset(dTo.Date.AddDays(1).AddSeconds(-1), TimeZoneInfo.Local.GetUtcOffset(dTo.Date)).ToUnixTimeSeconds() };
        }

        var allTask = SafeTimelineSummaryAsync(repo, profile, caps, session, _space, "month", baseQuery, ct);
        var photoTask = SafeTimelineSummaryAsync(repo, profile, caps, session, _space, "month", baseQuery with { Type = "photo" }, ct);
        var videoTask = SafeTimelineSummaryAsync(repo, profile, caps, session, _space, "month", baseQuery with { Type = "video" }, ct);

        await Task.WhenAll(allTask, photoTask, videoTask).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        var allSummary = allTask.Result;
        var photoSummary = photoTask.Result;
        var videoSummary = videoTask.Result;

        Dispatcher.UIThread.Post(() =>
        {
            if (ct.IsCancellationRequested || _activePage != PhotoWorkspacePage.Timeline)
            {
                return;
            }

            if (allSummary is not null)
            {
                _allSummary = allSummary;
                _pillAllCount = allSummary.TotalItemCount;
            }

            if (photoSummary is not null)
            {
                _photoSummary = photoSummary;
                _pillPhotoCount = photoSummary.TotalItemCount;
            }

            if (videoSummary is not null)
            {
                _videoSummary = videoSummary;
                _pillVideoCount = videoSummary.TotalItemCount;
            }

            if (allSummary is not null && photoSummary is not null && videoSummary is not null)
            {
                _liveSummary = PhotoTimelineSummary.ComputeResidualSummary(allSummary, photoSummary, videoSummary);
                SyncUnifiedLivePillCount();
            }
            else
            {
                _liveSummary = null;
            }

            RebuildMonthChips();
            UpdateContextSubBar();
            UpdateMediaTypePillsVisual();
        });
    }

    private static async Task<PhotoTimelineSummary?> SafeTimelineSummaryAsync(
        IPhotosRepository repo,
        NasProfile profile,
        CapabilitySet caps,
        AuthSession session,
        PhotoSpace space,
        string groupUnit,
        PhotoItemQuery filter,
        CancellationToken ct)
    {
        try
        {
            return await repo.GetTimelineSummaryAsync(profile, caps, session, space, groupUnit, filter, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task LoadTimelinePageAsync(bool reset, CancellationToken ct, CancellationToken thumbCt)
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        var keyword = (SearchBox.Text ?? string.Empty).Trim();
        var clientLiveFilter = _activeMediaType == "live";
        IReadOnlyList<PhotoItem> filteredPage;
        int rawCount;
        bool? hasMoreOverride = null;

        if (clientLiveFilter)
        {
            var liveResult = await FetchClientFilteredLivePageAsync(
                repo,
                string.IsNullOrEmpty(keyword) ? null : keyword,
                ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            filteredPage = liveResult.Items;
            rawCount = liveResult.TotalRawConsumed;
            hasMoreOverride = liveResult.HasMore;
        }
        else
        {
            IReadOnlyList<PhotoItem> rawPage;
            if (!string.IsNullOrEmpty(keyword) && !HasNonKeywordFilters())
            {
                rawPage = await repo.SearchItemsAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    _space,
                    keyword,
                    offset: _currentOffset,
                    limit: PageSize,
                    ct: ct);
            }
            else
            {
                var query = BuildPhotoQuery(_currentOffset);
                rawPage = await repo.ListItemsAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    query,
                    ct);
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            rawCount = rawPage.Count;
            filteredPage = !string.IsNullOrEmpty(keyword) && HasNonKeywordFilters()
                ? rawPage.Where(i => i.Filename.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray()
                : rawPage;
        }

        InlineFoldersSection.IsVisible = false;
        AppendPhotoPage(filteredPage, rawCount, reset, thumbCt, hasMoreOverride: hasMoreOverride);
    }

    private async Task LoadFoldersViewAsync(bool reset, CancellationToken ct, CancellationToken thumbCt)
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        if (reset)
        {
            if (_folderStack.Count == 0)
            {
                ResetFolderBreadcrumbs();
            }

            // 根目录必须先通过 Browse.Folder.get v2(name="/") 解析真实正整数 ID，避免向 DSM 发送 folder_id=0。
            if (_folderStack.Count == 1 && _folderStack[0].FolderId <= 0)
            {
                var rootFolder = await repo.GetRootFolderAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    _space,
                    ct);
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (rootFolder is { Id: > 0 })
                {
                    _folderStack[0] = _folderStack[0] with { FolderId = rootFolder.Id };
                    SyncFolderBreadcrumbsUi();
                }
            }

            var subFolders = await repo.ListFoldersAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _space,
                parentFolderId: CurrentFolderId,
                ct: ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (_folderStack.Count <= 1)
            {
                _cachedRootFolders = subFolders;
            }

            DisposeInlineFolderCovers();
            _inlineFolders.Clear();
            foreach (var folder in subFolders)
            {
                _inlineFolders.Add(PhotoCollectionCard.FromFolder(folder));
            }

            if (_inlineFolders.Count > 0)
            {
                _ = LoadFolderCoversAsync(_inlineFolders.ToArray(), thumbCt);
            }
        }

        var clientLiveFilter = _activeMediaType == "live";
        IReadOnlyList<PhotoItem> page;
        int rawCount;
        bool? hasMoreOverride = null;
        if (clientLiveFilter)
        {
            var liveResult = await FetchClientFilteredLivePageAsync(repo, keywordFilter: null, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            page = liveResult.Items;
            rawCount = liveResult.TotalRawConsumed;
            hasMoreOverride = liveResult.HasMore;
        }
        else
        {
            var rawPage = await repo.ListItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                BuildPhotoQuery(_currentOffset),
                ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            page = rawPage;
            rawCount = rawPage.Count;
        }

        InlineFoldersSection.IsVisible = _inlineFolders.Count > 0;
        AppendPhotoPage(
            page,
            rawCount,
            reset,
            thumbCt,
            allowFoldersOnlyNonEmpty: _inlineFolders.Count > 0,
            hasMoreOverride: hasMoreOverride);
    }

    private async Task LoadAlbumsOrDrillViewAsync(bool reset, CancellationToken ct, CancellationToken thumbCt)
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;

        // 1) 已下钻至具体照片网格（用户相册 / 人物 / 地点 / 主题 / 标签 / 最近添加 / 视频）
        if (_drillAlbum is not null || _drillPerson is not null || _drillPlace is not null ||
            _drillConcept is not null || _drillTag is not null || _drillSmartMode is "recently_added" or "videos")
        {
            InlineFoldersSection.IsVisible = false;
            var clientLiveFilter = _activeMediaType == "live" && _drillSmartMode != "videos";
            if (clientLiveFilter)
            {
                var liveResult = await FetchClientFilteredLivePageAsync(repo, keywordFilter: null, ct);
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                AppendPhotoPage(liveResult.Items, liveResult.TotalRawConsumed, reset, thumbCt, hasMoreOverride: liveResult.HasMore);
                return;
            }

            var rawPage = await repo.ListItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                BuildPhotoQuery(_currentOffset),
                ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            AppendPhotoPage(rawPage, rawPage.Count, reset, thumbCt);
            return;
        }

        // 2) 下钻至智能分类子列表（人物 / 地点 / 主题 / 标签）
        if (_drillSmartMode is "people_list" or "places_list" or "concepts_list" or "tags_list")
        {
            SmartCategoriesSection.IsVisible = false;
            DisposeCollectionCovers();
            _collectionCards.Clear();
            var l10n = LocalizationService.Current;
            if (_drillSmartMode == "people_list")
            {
                CollectionsSectionTitleText.Text = l10n.GetString("PhotosTabPeopleBtn.Content");
                var people = await repo.ListPeopleAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space, ct: ct);
                foreach (var p in people)
                {
                    _collectionCards.Add(PhotoCollectionCard.FromPerson(p));
                }

                ShowCollectionCardsResult();
                _ = LoadCollectionCoversAsync(_collectionCards.ToArray(), thumbCt);
                return;
            }

            if (_drillSmartMode == "places_list")
            {
                CollectionsSectionTitleText.Text = l10n.GetString("PhotosSmartPlaces");
                var places = await repo.ListPlacesAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space, ct: ct);
                _availablePlaces = places;
                foreach (var place in places)
                {
                    _collectionCards.Add(PhotoCollectionCard.FromPlace(place));
                }

                ShowCollectionCardsResult();
                _ = LoadCollectionCoversAsync(_collectionCards.ToArray(), thumbCt);
                return;
            }

            if (_drillSmartMode == "concepts_list")
            {
                CollectionsSectionTitleText.Text = l10n.GetString("PhotosSmartConcepts");
                var concepts = await repo.ListConceptsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space, ct: ct);
                foreach (var c in concepts)
                {
                    _collectionCards.Add(PhotoCollectionCard.FromConcept(c));
                }

                ShowCollectionCardsResult();
                _ = LoadCollectionCoversAsync(_collectionCards.ToArray(), thumbCt);
                return;
            }

            CollectionsSectionTitleText.Text = l10n.GetString("PhotosSmartTags");
            var tags = await repo.ListTagsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space, ct: ct);
            _availableTags = tags;
            foreach (var t in tags)
            {
                _collectionCards.Add(PhotoCollectionCard.FromTag(t));
            }

            ShowCollectionCardsResult();
            return;
        }

        // 3) 相册根页：顶部 6 大智能分类（含 Places 地点与 People 人物头像）+ 底部用户相册（封面直读，无 N+1）
        var loc = LocalizationService.Current;
        _smartCategories.Clear();
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("recently_added", loc.GetString("PhotosSmartRecentlyAdded"), MacIcons.Clock));
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("people_list", loc.GetString("PhotosTabPeopleBtn.Content"), MacIcons.Users));
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("places_list", loc.GetString("PhotosSmartPlaces"), MacIcons.Globe));
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("tags_list", loc.GetString("PhotosSmartTags"), MacIcons.Pin));
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("videos", loc.GetString("PhotosSmartVideos"), MacIcons.Video));
        _smartCategories.Add(PhotoCollectionCard.FromSmartCategory("concepts_list", loc.GetString("PhotosSmartConcepts"), MacIcons.Search));
        SmartCategoriesSection.IsVisible = true;
        CollectionsSectionTitleText.Text = loc.GetString("PhotosUserAlbumsHeader");

        var albums = await repo.ListAlbumsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, ct: ct);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        _cachedAlbums = albums;
        DisposeCollectionCovers();
        _collectionCards.Clear();
        foreach (var album in albums)
        {
            _collectionCards.Add(PhotoCollectionCard.FromAlbum(album));
        }

        HideAllContentStates();
        CollectionsScrollViewer.IsVisible = true;
        ZoomControlsPanel.IsVisible = false;
        PhotoCountText.Text = loc.Format("FilesItemCount", _collectionCards.Count);
        _ = LoadAlbumCoversAsync(_collectionCards.ToArray(), thumbCt);
    }

    private async Task LoadSharingViewAsync(bool reset, CancellationToken ct, CancellationToken thumbCt)
    {
        if (_workspace is null)
        {
            return;
        }

        var repo = AppRuntimeServices.Current.PhotosRepository;
        if (_drillAlbum is not null)
        {
            InlineFoldersSection.IsVisible = false;
            var clientLiveFilter = _activeMediaType == "live";
            if (clientLiveFilter)
            {
                var liveResult = await FetchClientFilteredLivePageAsync(repo, keywordFilter: null, ct);
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                AppendPhotoPage(liveResult.Items, liveResult.TotalRawConsumed, reset, thumbCt, hasMoreOverride: liveResult.HasMore);
                return;
            }

            var rawPage = await repo.ListItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                BuildPhotoQuery(_currentOffset),
                ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            AppendPhotoPage(rawPage, rawPage.Count, reset, thumbCt);
            return;
        }

        SmartCategoriesSection.IsVisible = false;
        DisposeCollectionCovers();
        _collectionCards.Clear();

        if (_sharingSubTab == "PhotoRequests")
        {
            CollectionsSectionTitleText.Text = LocalizationService.Current.GetString("PhotosSharingRequestsTab");
            var requests = await repo.ListPhotoRequestsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, ct: ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            foreach (var req in requests)
            {
                _collectionCards.Add(PhotoCollectionCard.FromPhotoRequest(req));
            }

            ShowCollectionCardsResult();
            return;
        }

        CollectionsSectionTitleText.Text = LocalizationService.Current.GetString(
            _sharingSubTab == "WithMe" ? "PhotosSharingWithMeTab" : "PhotosSharingWithOthersTab");

        var sharedItems = _sharingSubTab == "WithMe"
            ? await repo.ListSharedWithMeAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, ct: ct)
            : await repo.ListSharedWithOthersAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, ct: ct);
        if (ct.IsCancellationRequested)
        {
            return;
        }

        var ownedByMe = _sharingSubTab == "WithOthers";
        foreach (var item in sharedItems)
        {
            _collectionCards.Add(PhotoCollectionCard.FromSharedItem(item, ownedByMe));
        }

        ShowCollectionCardsResult();
        _ = LoadCollectionCoversAsync(_collectionCards.ToArray(), thumbCt);
    }

    private void ShowCollectionCardsResult()
    {
        ZoomControlsPanel.IsVisible = false;
        PhotoCountText.Text = LocalizationService.Current.Format("FilesItemCount", _collectionCards.Count);
        if (_collectionCards.Count == 0 && !SmartCategoriesSection.IsVisible)
        {
            ShowEmptyState(isFiltered: false);
            return;
        }

        HideAllContentStates();
        CollectionsScrollViewer.IsVisible = true;
    }

    private void AppendPhotoPage(
        IReadOnlyList<PhotoItem> page,
        int rawPageCount,
        bool reset,
        CancellationToken thumbCt,
        bool allowFoldersOnlyNonEmpty = false,
        bool? hasMoreOverride = null)
    {
        var tileSize = ZoomSlider.Value;
        var newlyAdded = new List<PhotoTileItem>(page.Count);
        var existingIds = reset ? new HashSet<long>() : _tiles.Select(static t => t.Item.Id).ToHashSet();

        foreach (var item in page)
        {
            if (!existingIds.Add(item.Id))
            {
                continue;
            }

            var tile = new PhotoTileItem(item, tileSize);
            _tiles.Add(tile);
            newlyAdded.Add(tile);
        }

        _currentOffset += rawPageCount;
        _hasMorePages = hasMoreOverride ?? rawPageCount >= PageSize;
        LoadMoreButton.IsVisible = _hasMorePages;

        RecordObservedLiveMonthsFromTiles();
        UpdateMediaTypeBarVisibility();
        UpdateLoadedPillCountsFallback();
        RebuildDateGroupsFromTiles();
        RebuildMonthChips();
        UpdateContextSubBar();
        UpdatePhotoCountText();

        if (_tiles.Count == 0 && !allowFoldersOnlyNonEmpty)
        {
            ShowEmptyState(isFiltered: HasActiveFilters());
            return;
        }

        HideAllContentStates();
        PhotosScrollViewer.IsVisible = true;
        ZoomControlsPanel.IsVisible = _tiles.Count > 0;

        if (newlyAdded.Count > 0)
        {
            _ = LoadPhotoThumbnailsAsync(newlyAdded, thumbCt);
        }
    }

    /// <summary>
    /// 从当前已加载网格中汇总实况照片的本地月份分布，补充服务端差值汇总中可能归零的当月（例如 2026-12）。
    /// </summary>
    private void RecordObservedLiveMonthsFromTiles()
    {
        if (_activePage != PhotoWorkspacePage.Timeline || _tiles.Count == 0)
        {
            return;
        }

        var currentCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tile in _tiles)
        {
            if (!tile.Item.IsLivePhoto || tile.Item.TimeUnixSeconds <= 0)
            {
                continue;
            }

            var monthKey = DateTimeOffset.FromUnixTimeSeconds(tile.Item.TimeUnixSeconds)
                .ToLocalTime()
                .ToString("yyyy-MM", CultureInfo.InvariantCulture);
            currentCounts[monthKey] = currentCounts.TryGetValue(monthKey, out var prev) ? prev + 1 : 1;
        }

        foreach (var (monthKey, count) in currentCounts)
        {
            _observedLiveMonthCounts[monthKey] = _observedLiveMonthCounts.TryGetValue(monthKey, out var existing)
                ? Math.Max(existing, count)
                : count;
        }

        if (_liveSummary is not null || _observedLiveMonthCounts.Count > 0)
        {
            SyncUnifiedLivePillCount();
        }
    }

    /// <summary>
    /// 保持顶部“实况照片”胶囊计数与月份跳转条“全部月份”计数读取同一合并口径，避免两者数值不一致。
    /// </summary>
    private void SyncUnifiedLivePillCount()
    {
        if (_activePage != PhotoWorkspacePage.Timeline)
        {
            return;
        }

        if (_liveSummary is null && _observedLiveMonthCounts.Count == 0)
        {
            return;
        }

        var (unifiedTotal, _) = PhotoTimelineSummary.ResolveUnifiedMonthSummary(_liveSummary, _observedLiveMonthCounts);
        _pillLiveCount = unifiedTotal;
    }

    private void UpdateLoadedPillCountsFallback()
    {
        if (_drillSmartMode == "videos")
        {
            _pillAllCount = _tiles.Count;
            _pillVideoCount = _tiles.Count;
            _pillPhotoCount = 0;
            _pillLiveCount = 0;
            UpdateMediaTypePillsVisual();
            return;
        }

        if (_activePage != PhotoWorkspacePage.Timeline)
        {
            // 在文件夹、相册、人物、地点等非时间线容器中，按已加载集合统计且保证 Photos + Videos + Live == All。
            if (_activeMediaType == "all")
            {
                _pillAllCount = _tiles.Count;
                _pillVideoCount = _tiles.Count(static t => t.Item.IsVideo);
                _pillLiveCount = _tiles.Count(static t => t.Item.IsLivePhoto);
                _pillPhotoCount = _tiles.Count(static t => !t.Item.IsVideo && !t.Item.IsLivePhoto);
            }
            else if (_activeMediaType == "live")
            {
                _pillLiveCount = _tiles.Count;
            }

            UpdateMediaTypePillsVisual();
            return;
        }

        // 时间线视图以整库时间线汇总为准，绝不用首屏已加载的少量条数（如 50）覆盖整库实况照片总数。
        if (_allSummary is null && _activeMediaType == "all")
        {
            _pillAllCount = _tiles.Count;
            _pillVideoCount = _tiles.Count(static t => t.Item.IsVideo);
            _pillLiveCount = _tiles.Count(static t => t.Item.IsLivePhoto);
            _pillPhotoCount = _tiles.Count(static t => !t.Item.IsVideo && !t.Item.IsLivePhoto);
        }
        else if (_liveSummary is null && _activeMediaType == "live")
        {
            _pillLiveCount = _tiles.Count;
        }

        UpdateMediaTypePillsVisual();
    }

    private void RebuildDateGroupsFromTiles()
    {
        _dateGroups.Clear();
        var l10n = LocalizationService.Current;
        var byMonth = _timelineGroupUnit == "month";
        var useAddedTime = _drillSmartMode == "recently_added";

        foreach (var group in _tiles.GroupBy(t => ResolveGroupKey(t.Item, byMonth, useAddedTime)))
        {
            var groupTiles = new ObservableCollection<PhotoTileItem>(group);
            var firstTime = groupTiles
                .Select(t => ResolveEffectiveGroupUnixSeconds(t.Item, useAddedTime))
                .FirstOrDefault(static ts => ts > 0);
            var header = FormatGroupHeader(group.Key, firstTime, byMonth);
            var monthKey = group.Key.Length >= 7 ? group.Key[..7] : string.Empty;

            var photoCount = groupTiles.Count(static t => !t.Item.IsVideo);
            var videoCount = groupTiles.Count(static t => t.Item.IsVideo);
            var photoPart = photoCount > 0
                ? (photoCount == 1
                    ? l10n.Format("PhotosGroupPhotoCountSingular", photoCount)
                    : l10n.Format("PhotosGroupPhotosOnly", photoCount))
                : string.Empty;
            var videoPart = videoCount > 0
                ? (videoCount == 1
                    ? l10n.Format("PhotosGroupVideoCountSingular", videoCount)
                    : l10n.Format("PhotosGroupVideosOnly", videoCount))
                : string.Empty;
            var breakdown = (photoCount, videoCount) switch
            {
                (> 0, > 0) => $"{photoPart} · {videoPart}",
                (> 0, 0) => photoPart,
                (0, > 0) => videoPart,
                _ => string.Empty,
            };

            var locations = groupTiles
                .Select(static t => !string.IsNullOrWhiteSpace(t.Item.City)
                    ? (!string.IsNullOrWhiteSpace(t.Item.Country) ? $"{t.Item.City}, {t.Item.Country}" : t.Item.City)
                    : t.Item.Country)
                .OfType<string>()
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToArray();
            var locationSummary = locations.Length > 0 ? string.Join(" · ", locations) : string.Empty;

            _dateGroups.Add(new PhotoDateGroup(monthKey, header, groupTiles, breakdown, locationSummary));
        }
    }

    private static long ResolveEffectiveGroupUnixSeconds(PhotoItem item, bool useAddedTime) =>
        useAddedTime && item.IndexedTimeUnixMilliseconds > 0
            ? item.IndexedTimeUnixMilliseconds / 1000L
            : item.TimeUnixSeconds;

    private static string ResolveGroupKey(PhotoItem item, bool byMonth, bool useAddedTime)
    {
        var unixSeconds = ResolveEffectiveGroupUnixSeconds(item, useAddedTime);
        if (unixSeconds <= 0)
        {
            return "—";
        }

        var local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
        return byMonth
            ? local.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static CultureInfo ResolveAppCulture()
    {
        var lang = LocalizationService.Current.ResolvedLanguage;
        return lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("zh-CN")
            : CultureInfo.GetCultureInfo("en-US");
    }

    private static string FormatGroupHeader(string key, long sampleUnixSeconds, bool byMonth)
    {
        if (sampleUnixSeconds <= 0 || key == "—")
        {
            return "—";
        }

        var local = DateTimeOffset.FromUnixTimeSeconds(sampleUnixSeconds).ToLocalTime();
        var culture = ResolveAppCulture();
        return byMonth
            ? local.ToString("Y", culture)
            : local.ToString("D", culture);
    }

    private void RebuildMonthChips()
    {
        if (_activePage != PhotoWorkspacePage.Timeline)
        {
            _monthChips.Clear();
            return;
        }

        _monthChips.Clear();

        // 按当前选中的媒体类型选取对应整库汇总（不截断前 36 个月，保证“全部月份”计数与顶部媒体胶囊完全一致）。
        var activeSummary = _activeMediaType switch
        {
            "photo" => _photoSummary ?? _allSummary,
            "video" => _videoSummary ?? _allSummary,
            "live" => _liveSummary,
            _ => _allSummary,
        };

        if (activeSummary is { Buckets.Count: > 0 } ||
            (_activeMediaType == "live" && _observedLiveMonthCounts.Count > 0))
        {
            var (allMonthsTotal, grouped) = _activeMediaType == "live"
                ? PhotoTimelineSummary.ResolveUnifiedMonthSummary(_liveSummary, _observedLiveMonthCounts)
                : activeSummary!.AggregateByMonth();
            if (_activeMediaType == "live")
            {
                _pillLiveCount = allMonthsTotal;
                UpdateMediaTypePillsVisual();
            }

            if (grouped.Count > 1)
            {
                _monthChips.Add(new PhotoMonthChip(string.Empty, LocalizationService.Current.GetString("PhotosMonthAllLabel"), allMonthsTotal)
                {
                    IsActive = string.IsNullOrEmpty(_activeMonthFilter),
                });
            }

            foreach (var g in grouped)
            {
                _monthChips.Add(new PhotoMonthChip(g.MonthKey, g.MonthKey, g.Count)
                {
                    IsActive = string.Equals(_activeMonthFilter, g.MonthKey, StringComparison.Ordinal),
                });
            }

            return;
        }

        var monthCounts = _tiles
            .Where(static t => t.Item.TimeUnixSeconds > 0)
            .GroupBy(static t => DateTimeOffset.FromUnixTimeSeconds(t.Item.TimeUnixSeconds).ToLocalTime().ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .OrderByDescending(static g => g.Key)
            .ToArray();

        if (monthCounts.Length > 1)
        {
            var allChip = new PhotoMonthChip(string.Empty, LocalizationService.Current.GetString("PhotosMonthAllLabel"), _tiles.Count)
            {
                IsActive = string.IsNullOrEmpty(_activeMonthFilter),
            };
            _monthChips.Add(allChip);
        }

        foreach (var g in monthCounts)
        {
            _monthChips.Add(new PhotoMonthChip(g.Key, g.Key, g.Count())
            {
                IsActive = string.Equals(_activeMonthFilter, g.Key, StringComparison.Ordinal),
            });
        }
    }

    private async Task LoadPhotoThumbnailsAsync(IReadOnlyList<PhotoTileItem> tiles, CancellationToken ct)
    {
        if (_workspace is null || tiles.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(6);
        var repo = AppRuntimeServices.Current.PhotosRepository;
        var activeAlbumId = _drillAlbum?.Id;
        var tasks = tiles.Select(async tile =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // 优先选择服务端就绪的缩略图尺寸；HEVC 视频若返回纯黑帧会自动尝试 sm/xl 兜底尺寸。
                var bmp = await PhotoThumbnailLoader.LoadItemBitmapAsync(
                    repo,
                    _workspace.ActiveConnectionProfile,
                    _workspace.Session,
                    tile.Item,
                    preferredSize: "m",
                    decodeWidth: 320,
                    albumId: activeAlbumId,
                    allowSolidBlackFallback: false,
                    ct: ct).ConfigureAwait(false);
                if (bmp is null)
                {
                    return;
                }

                if (ct.IsCancellationRequested)
                {
                    bmp.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (_isDisposed || ct.IsCancellationRequested)
                    {
                        bmp.Dispose();
                        return;
                    }

                    tile.Thumbnail = bmp;
                });
            }
            catch
            {
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task LoadAlbumCoversAsync(IReadOnlyList<PhotoCollectionCard> cards, CancellationToken ct)
    {
        if (_workspace is null || cards.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4);
        var repo = AppRuntimeServices.Current.PhotosRepository;
        var tasks = cards
            .Where(static c => c.Album is { ItemCount: > 0 })
            .Take(36)
            .Select(async card =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var album = card.Album!;
                    byte[]? bytes = null;

                    // 优先直接从 Album.list v4 返回的 additional.thumbnail 读取封面，消除 N+1 ListItemsAsync 调用。
                    if (album.CoverUnitId is > 0)
                    {
                        bytes = await repo.GetEntityThumbnailBytesAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Session,
                            PhotoSpace.Personal,
                            PhotoEntityThumbnailKind.Unit,
                            album.CoverUnitId.Value,
                            album.CoverCacheKey,
                            size: "m",
                            albumId: album.Id,
                            ct: ct).ConfigureAwait(false);
                    }
                    else
                    {
                        var first = await repo.ListItemsAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            new PhotoItemQuery(Space: _space, Offset: 0, Limit: 1, AlbumId: album.Id),
                            ct).ConfigureAwait(false);
                        if (first.Count > 0 && !ct.IsCancellationRequested)
                        {
                            var item = first[0];
                            bytes = await repo.GetEntityThumbnailBytesAsync(
                                _workspace.ActiveConnectionProfile,
                                _workspace.Session,
                                item.Space,
                                PhotoEntityThumbnailKind.Unit,
                                item.EffectiveThumbnailUnitId,
                                item.ThumbnailCacheKey,
                                size: "m",
                                albumId: album.Id,
                                ct: ct).ConfigureAwait(false);
                        }
                    }

                    if (bytes is not { Length: > 0 } || ct.IsCancellationRequested)
                    {
                        return;
                    }

                    using var ms = new MemoryStream(bytes);
                    var bmp = Bitmap.DecodeToWidth(ms, 280);
                    Dispatcher.UIThread.Post(() => card.CoverThumbnail = bmp);
                }
                catch
                {
                }
                finally
                {
                    gate.Release();
                }
            });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task LoadFolderCoversAsync(IReadOnlyList<PhotoCollectionCard> cards, CancellationToken ct)
    {
        if (_workspace is null || cards.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4);
        var repo = AppRuntimeServices.Current.PhotosRepository;
        var tasks = cards
            .Where(static c => c.Folder is not null && (c.Folder.CoverUnitId is > 0 || c.Folder.CoverFolderSeq.HasValue))
            .Take(36)
            .Select(async card =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var folder = card.Folder!;
                    byte[]? bytes;
                    if (folder.CoverFolderSeq.HasValue)
                    {
                        bytes = await repo.GetEntityThumbnailBytesAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Session,
                            folder.Space,
                            PhotoEntityThumbnailKind.Folder,
                            folder.Id,
                            folder.CoverCacheKey,
                            size: null,
                            folderCoverSeq: folder.CoverFolderSeq,
                            ct: ct).ConfigureAwait(false);
                    }
                    else
                    {
                        bytes = await repo.GetEntityThumbnailBytesAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Session,
                            folder.Space,
                            PhotoEntityThumbnailKind.Unit,
                            folder.CoverUnitId!.Value,
                            folder.CoverCacheKey,
                            size: "m",
                            ct: ct).ConfigureAwait(false);
                    }

                    if (bytes is not { Length: > 0 } || ct.IsCancellationRequested)
                    {
                        return;
                    }

                    using var ms = new MemoryStream(bytes);
                    var bmp = Bitmap.DecodeToWidth(ms, 120);
                    Dispatcher.UIThread.Post(() => card.CoverThumbnail = bmp);
                }
                catch
                {
                }
                finally
                {
                    gate.Release();
                }
            });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task LoadCollectionCoversAsync(IReadOnlyList<PhotoCollectionCard> cards, CancellationToken ct)
    {
        if (_workspace is null || cards.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(5);
        var repo = AppRuntimeServices.Current.PhotosRepository;
        var tasks = cards.Take(48).Select(async card =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                byte[]? bytes = null;
                if (card.Person is { } person)
                {
                    // 人物头像：若返回 unit_id 用 type=unit+size=m；仅 cache_key 时用 type=person 且严禁传 size。
                    bytes = person.ThumbnailUnitId is > 0
                        ? await repo.GetEntityThumbnailBytesAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Session,
                            person.Space,
                            PhotoEntityThumbnailKind.Unit,
                            person.ThumbnailUnitId.Value,
                            person.ThumbnailCacheKey,
                            size: "m",
                            ct: ct).ConfigureAwait(false)
                        : await repo.GetEntityThumbnailBytesAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Session,
                            person.Space,
                            PhotoEntityThumbnailKind.Person,
                            person.Id,
                            person.ThumbnailCacheKey,
                            size: null,
                            ct: ct).ConfigureAwait(false);
                }
                else if (card.Place is { ThumbnailUnitId: > 0 } place)
                {
                    bytes = await repo.GetEntityThumbnailBytesAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Session,
                        place.Space,
                        PhotoEntityThumbnailKind.Unit,
                        place.ThumbnailUnitId.Value,
                        place.ThumbnailCacheKey,
                        size: "m",
                        ct: ct).ConfigureAwait(false);
                }
                else if (card.Concept is { ThumbnailUnitId: > 0 } concept)
                {
                    bytes = await repo.GetEntityThumbnailBytesAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Session,
                        concept.Space,
                        PhotoEntityThumbnailKind.Unit,
                        concept.ThumbnailUnitId.Value,
                        concept.ThumbnailCacheKey,
                        size: "m",
                        ct: ct).ConfigureAwait(false);
                }
                else if (card.SharedItem is { CoverUnitId: > 0 } shared)
                {
                    bytes = await repo.GetEntityThumbnailBytesAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Session,
                        PhotoSpace.Personal,
                        PhotoEntityThumbnailKind.Unit,
                        shared.CoverUnitId.Value,
                        shared.CoverCacheKey,
                        size: "m",
                        albumId: shared.AlbumId,
                        ct: ct).ConfigureAwait(false);
                }

                if (bytes is not { Length: > 0 } || ct.IsCancellationRequested)
                {
                    return;
                }

                using var ms = new MemoryStream(bytes);
                var bmp = Bitmap.DecodeToWidth(ms, 240);
                Dispatcher.UIThread.Post(() => card.CoverThumbnail = bmp);
            }
            catch
            {
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    // ==================== 5 大状态切换 ====================

    private void HideAllContentStates()
    {
        LoadingPanel.IsVisible = false;
        EmptyStatePanel.IsVisible = false;
        FilteredEmptyPanel.IsVisible = false;
        ErrorStatePanel.IsVisible = false;
        PhotosScrollViewer.IsVisible = false;
        CollectionsScrollViewer.IsVisible = false;
    }

    private void SetLoading(bool loading)
    {
        if (loading)
        {
            HideAllContentStates();
            LoadingPanel.IsVisible = true;
            BatchActionBar.IsVisible = false;
        }
        else
        {
            LoadingPanel.IsVisible = false;
        }
    }

    private void ShowEmptyState(bool isFiltered)
    {
        HideAllContentStates();
        BatchActionBar.IsVisible = false;
        if (isFiltered)
        {
            FilteredEmptyPanel.IsVisible = true;
            return;
        }

        var l10n = LocalizationService.Current;
        var isEmptyTags = _activePage == PhotoWorkspacePage.Albums && _drillSmartMode == "tags_list";
        if (isEmptyTags)
        {
            EmptyStateIcon.Data = MacIcons.Parse(MacIcons.Pin);
            EmptyStateTitleText.Text = l10n.GetString("PhotosTagsEmptyTitle");
            EmptyStateHintText.Text = l10n.GetString("PhotosTagsEmptyHint");
            EmptyActionButton.Content = l10n.GetString("PhotosCreateTagButton");
            EmptyActionButton.IsVisible = true;
        }
        else
        {
            EmptyStateIcon.Data = MacIcons.Parse(MacIcons.Photo);
            EmptyStateTitleText.Text = l10n.GetString("PhotosEmptyState");
            EmptyStateHintText.Text = l10n.GetString(_activePage == PhotoWorkspacePage.Sharing
                ? (_sharingSubTab == "PhotoRequests" ? "PhotosRequestsEmptyHint" : "PhotosSharingEmptyHint")
                : "PhotosEmptyUploadHint");
            EmptyActionButton.Content = l10n.GetString("PhotosUploadButton.Content");
            EmptyActionButton.IsVisible = _activePage != PhotoWorkspacePage.Sharing;
        }

        EmptyStatePanel.IsVisible = true;
    }

    private void EmptyActionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePage == PhotoWorkspacePage.Albums && _drillSmartMode == "tags_list")
        {
            CreateTagButton_Click(sender, e);
            return;
        }

        UploadFilesMenuItem_Click(sender, e);
    }

    private void ShowErrorState(string message)
    {
        HideAllContentStates();
        BatchActionBar.IsVisible = false;
        ZoomControlsPanel.IsVisible = false;
        PhotoCountText.Text = string.Empty;
        ErrorStateText.Text = message;
        ErrorStatePanel.IsVisible = true;
    }

    private void UpdatePhotoCountText()
    {
        var count = _activePage == PhotoWorkspacePage.Folders
            ? _inlineFolders.Count + _tiles.Count
            : _tiles.Count;
        PhotoCountText.Text = LocalizationService.Current.Format("FilesItemCount", count);
    }

    // ==================== 顶部交互、媒体胶囊、排序、分组与滚动分页 ====================

    private void TabPill_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var target = tag switch
        {
            "Folders" => PhotoWorkspacePage.Folders,
            "Albums" => PhotoWorkspacePage.Albums,
            "Sharing" => PhotoWorkspacePage.Sharing,
            _ => PhotoWorkspacePage.Timeline,
        };
        SwitchToPage(target);
    }

    private void SpaceSwitcher_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var next = tag == "Shared" ? PhotoSpace.Shared : PhotoSpace.Personal;
        if (next == _space)
        {
            return;
        }

        _space = next;
        _activeMediaType = "all";
        UpdateSpaceSwitcherVisuals();
        ClearDrillDownState();
        ResetPillCounts();
        ResetFolderBreadcrumbs();
        _ = RefreshFilterOptionsAsync();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void MediaTypePill_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string nextType })
        {
            return;
        }

        if (_drillSmartMode == "videos" && nextType != "video")
        {
            _drillSmartMode = null;
            _activePage = PhotoWorkspacePage.Timeline;
            UpdateTabVisuals();
        }

        if (string.Equals(_activeMediaType, nextType, StringComparison.Ordinal))
        {
            return;
        }

        _activeMediaType = nextType;
        UpdateMediaTypePillsVisual();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void SortOrderCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingFilterEvents)
        {
            return;
        }

        var tag = (SortOrderCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "takentime:desc";
        var parts = tag.Split(':');
        if (parts.Length == 2)
        {
            _sortBy = parts[0];
            _sortDirection = parts[1];
            _ = LoadCurrentViewAsync(resetPagination: true);
        }
    }

    private void TimelineGroupUnit_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string unit } ||
            string.Equals(_timelineGroupUnit, unit, StringComparison.Ordinal))
        {
            return;
        }

        _timelineGroupUnit = unit == "month" ? "month" : "day";
        UpdateTimelineGroupUnitVisuals();
        RebuildDateGroupsFromTiles();
    }

    private void SharingSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string sub } || sub == _sharingSubTab)
        {
            return;
        }

        _sharingSubTab = sub;
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void ToggleFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        FilterBarPanel.IsVisible = !FilterBarPanel.IsVisible;
        UpdateFilterButtonState();
    }

    private void FilterControl_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingFilterEvents)
        {
            return;
        }

        _observedLiveMonthCounts.Clear();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void FilterDate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingFilterEvents)
        {
            return;
        }

        _activeMonthFilter = null;
        _observedLiveMonthCounts.Clear();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void ResetFiltersButton_Click(object? sender, RoutedEventArgs e)
    {
        _isSuppressingFilterEvents = true;
        try
        {
            SearchBox.Text = string.Empty;
            _activeMediaType = "all";
            FilterRatingCombo.SelectedIndex = 0;
            if (FilterTagCombo.Items.Count > 0) FilterTagCombo.SelectedIndex = 0;
            if (FilterLocationCombo.Items.Count > 0) FilterLocationCombo.SelectedIndex = 0;
            if (FilterCameraCombo.Items.Count > 0) FilterCameraCombo.SelectedIndex = 0;
            if (FilterLensCombo.Items.Count > 0) FilterLensCombo.SelectedIndex = 0;
            FilterDateFromPicker.SelectedDate = null;
            FilterDateToPicker.SelectedDate = null;
            _activeMonthFilter = null;
        }
        finally
        {
            _isSuppressingFilterEvents = false;
        }

        _observedLiveMonthCounts.Clear();
        UpdateMediaTypePillsVisual();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        ClearSearchButton.IsVisible = !string.IsNullOrWhiteSpace(SearchBox.Text);
    }

    private void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _observedLiveMonthCounts.Clear();
            if (_activePage != PhotoWorkspacePage.Timeline)
            {
                SwitchToPage(PhotoWorkspacePage.Timeline);
            }
            else
            {
                _ = LoadCurrentViewAsync(resetPagination: true);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ClearSearchButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void SubmitSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        _observedLiveMonthCounts.Clear();
        if (_activePage != PhotoWorkspacePage.Timeline)
        {
            SwitchToPage(PhotoWorkspacePage.Timeline);
        }
        else
        {
            _ = LoadCurrentViewAsync(resetPagination: true);
        }
    }

    private void ClearSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        _observedLiveMonthCounts.Clear();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void MonthChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PhotoMonthChip chip })
        {
            return;
        }

        _activeMonthFilter = string.IsNullOrEmpty(chip.MonthKey) ? null : chip.MonthKey;
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void FolderBackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_folderStack.Count <= 1)
        {
            return;
        }

        _folderStack.RemoveAt(_folderStack.Count - 1);
        _activeMediaType = "all";
        SyncFolderBreadcrumbsUi();
        ResetPillCounts();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void FolderBreadcrumb_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PhotoFolderBreadcrumb crumb })
        {
            return;
        }

        var idx = _folderStack.FindIndex(f => f.FolderId == crumb.FolderId);
        if (idx >= 0 && idx < _folderStack.Count - 1)
        {
            _folderStack.RemoveRange(idx + 1, _folderStack.Count - idx - 1);
            _activeMediaType = "all";
            SyncFolderBreadcrumbsUi();
            ResetPillCounts();
            _ = LoadCurrentViewAsync(resetPagination: true);
        }
    }

    private void DrillDownBackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_drillPerson is not null)
        {
            _drillPerson = null;
            _drillSmartMode = "people_list";
        }
        else if (_drillPlace is not null)
        {
            _drillPlace = null;
            _drillSmartMode = "places_list";
        }
        else if (_drillConcept is not null)
        {
            _drillConcept = null;
            _drillSmartMode = "concepts_list";
        }
        else if (_drillTag is not null)
        {
            _drillTag = null;
            _drillSmartMode = "tags_list";
        }
        else
        {
            ClearDrillDownState();
        }

        ResetPillCounts();
        _ = LoadCurrentViewAsync(resetPagination: true);
    }

    private void PhotosScrollViewer_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (!_hasMorePages || _isLoadingMore || LoadingPanel.IsVisible)
        {
            return;
        }

        var remaining = PhotosScrollViewer.Extent.Height - PhotosScrollViewer.Viewport.Height - PhotosScrollViewer.Offset.Y;
        if (remaining < 280)
        {
            _isLoadingMore = true;
            _ = LoadCurrentViewAsync(resetPagination: false);
        }
    }

    private void LoadMoreButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_hasMorePages && !_isLoadingMore)
        {
            _isLoadingMore = true;
            _ = LoadCurrentViewAsync(resetPagination: false);
        }
    }

    private void ZoomSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        foreach (var tile in _tiles)
        {
            tile.TileSize = e.NewValue;
        }
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) =>
        _ = LoadCurrentViewAsync(resetPagination: true);
}
