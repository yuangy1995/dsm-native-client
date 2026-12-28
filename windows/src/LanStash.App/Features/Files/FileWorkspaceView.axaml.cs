using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Files;

/// <summary>
/// File Station 主工作区视图：支持 6 个侧栏子分区无缝切换、可点击与可编辑面包屑、前后导航、
/// 5 列可排序列表与可缩放分组网格、右键上下文菜单、外部拖入上传与内部拖拽移动撤销、
/// 服务端跨目录与高级搜索、3 选冲突与跨 NAS 复制移动、归档浏览解压、权限编辑与设置管理。
/// </summary>
public sealed partial class FileWorkspaceView : UserControl, ISectionNavigable, IDisposable
{
    private const double AutoHideInspectorBreakpoint = 800.0;
    private const double DragStartThreshold = 6.0;

    private static readonly DataFormat<string> InternalDragPathsFormat =
        DataFormat.CreateInProcessFormat<string>("LanStash.FileDragPaths");

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly FileBrowserController _controller;
    private readonly Window? _hostWindow;
    private readonly Action<string> _showToast;

    private readonly ObservableCollection<FilePresentationItem> _visibleItems = [];
    private readonly ObservableCollection<FileGroupSection> _groupedSections = [];
    private readonly ObservableCollection<BreadcrumbSegment> _breadcrumbs = [];
    private readonly ObservableCollection<FileShareLinkPresentation> _shareLinkRows = [];
    private readonly ObservableCollection<RemoteLocationPresentation> _remoteLocationRows = [];
    private readonly HashSet<string> _selectedPaths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _favoritePaths = new(StringComparer.Ordinal);

    private WorkspaceSectionKind _sectionKind = WorkspaceSectionKind.Files;
    private string _initialPath = "/";
    private bool _hasLoadedOnce;
    private IReadOnlyList<FileItem> _allItems = [];
    private IReadOnlyList<FileShareLinkItem> _allShareLinks = [];
    private IReadOnlyList<RemoteLocationPresentation> _allRemoteLocations = [];
    private string _remoteFilterCategory = "all";

    private bool _isGridMode = true;
    private FileGridSizeMode _gridSizeMode = FileGridSizeMode.Medium;
    private bool _userWantsInspector = true;
    private bool _isRecursiveSearchMode;
    private bool _isShowingServerSearchResults;
    private FileSearchQuery? _activeAdvancedSearchQuery;

    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;
    private CancellationTokenSource? _thumbCts;
    private CancellationTokenSource? _inspectorThumbCts;
    private Bitmap? _ownedInspectorBitmap;
    private bool _isDestructiveActionInFlight;
    private bool _isDisposed;
    private bool _isSyncingSelection;
    private FilePresentationItem? _lastRightClickHitItem;
    private Point? _dragPressOrigin;
    private PointerPressedEventArgs? _dragPressArgs;
    private FilePresentationItem? _dragCandidate;
    private FilePresentationItem? _deferredSingleSelectItem;
    private string? _selectionAnchorPath;
    private bool _dragInProgress;
    private DragMoveUndoRecord? _lastDragMoveUndo;
    private MarqueeSelectionController? _marqueeController;
    private HashSet<string> _marqueeBaselinePaths = new(StringComparer.Ordinal);
    private FilePreviewWindow? _activePreviewWindow;

    /// <summary>
    /// 供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。
    /// </summary>
    public FileWorkspaceView()
    {
        var services = AppRuntimeServices.Current;
        _workspace = services.SessionCoordinator.ActiveWorkspace;
        _hostWindow = null;
        _showToast = msg => services.ShowToast(msg, ToastKind.Info);
        _controller = new FileBrowserController(services.FileRepository, services.TransferCenter, services.RecentFiles);

        InitializeViewCore();
    }

    public FileWorkspaceView(
        ConnectedWorkspaceContext workspace,
        Window hostWindow,
        Action<string> showToast,
        WorkspaceSectionKind sectionKind = WorkspaceSectionKind.Files,
        string initialPath = "/")
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _showToast = showToast;
        _sectionKind = sectionKind;
        _initialPath = string.IsNullOrWhiteSpace(initialPath) ? "/" : initialPath;
        var services = AppRuntimeServices.Current;
        _controller = new FileBrowserController(services.FileRepository, services.TransferCenter, services.RecentFiles);

        InitializeViewCore();
    }

    private Window? ResolveHostWindow() =>
        _hostWindow ?? TopLevel.GetTopLevel(this) as Window;

    private void InitializeViewCore()
    {
        InitializeComponent();

        FileGridView.ItemsSource = _visibleItems;
        FileListView.ItemsSource = _visibleItems;
        FileGroupedItemsControl.ItemsSource = _groupedSections;
        BreadcrumbItemsControl.ItemsSource = _breadcrumbs;
        ShareLinksListView.ItemsSource = _shareLinkRows;
        RemoteLocationsListView.ItemsSource = _remoteLocationRows;

        var dynamicContextMenu = new ContextMenu();
        dynamicContextMenu.Opening += DynamicContextMenu_Opening;
        FileGridView.ContextMenu = dynamicContextMenu;
        FileListView.ContextMenu = dynamicContextMenu;
        FileGroupedGridScrollViewer.ContextMenu = dynamicContextMenu;
        EmptyStatePanel.ContextMenu = dynamicContextMenu;

        AddHandler(DragDrop.DragOverEvent, OnWorkspaceDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnWorkspaceDragLeave);
        AddHandler(DragDrop.DropEvent, OnWorkspaceDrop);
        AddHandler(KeyDownEvent, Workspace_KeyDown, RoutingStrategies.Tunnel);

        _marqueeController = new MarqueeSelectionController(
            surface: ContentHostGrid,
            overlayCanvas: FileMarqueeCanvas,
            canStartMarquee: (source, _) =>
            {
                if (!FileGridView.IsVisible && !FileGroupedGridScrollViewer.IsVisible && !FileListContainer.IsVisible)
                {
                    return false;
                }

                if (IsVisualDescendantOf(source, SelectionActionBar) ||
                    IsVisualDescendantOf(source, FileListHeaderBorder))
                {
                    return false;
                }

                // 命中具体文件项时交给文件选择与拖拽移动；命中空白处/边距/底部空隙即启用橡皮筋框选。
                var hitItem = FindAncestorPresentationItem(source);
                if (hitItem is not null)
                {
                    return false;
                }

                _marqueeController?.MarkStartedOnBlank(true);
                return true;
            },
            getScrollViewer: GetActiveFileScrollViewer,
            hitTestItems: HitTestFileItemsInOverlayRect,
            applySelection: ApplyFileMarqueeSelection,
            onBlankClick: hasModifier =>
            {
                if (!hasModifier && _selectedPaths.Count > 0)
                {
                    ClearSelection();
                }
            },
            onMarqueeStarted: () =>
            {
                _dragCandidate = null;
                _dragPressOrigin = null;
                _dragPressArgs = null;
                _deferredSingleSelectItem = null;
                _marqueeBaselinePaths = new HashSet<string>(_selectedPaths, StringComparer.Ordinal);
            },
            onMarqueeEnded: _ => _marqueeBaselinePaths.Clear());

        SizeChanged += OnWorkspaceSizeChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;

        UpdateSortHeaderLabels();
        UpdateViewOptionsIndicators();
        UpdateSearchScopeVisuals();
        UpdateViewModeVisuals();
        UpdateRootWriteActionStates();
    }

    /// <summary>
    /// 实现 ISectionNavigable：主窗口切回本缓存实例或切换 6 个文件侧栏入口时平滑跳转，保留浏览历史与状态。
    /// </summary>
    public void NavigateToSection(WorkspaceSection section)
    {
        var targetKind = section.BelongsToFileModule ? section.Kind : WorkspaceSectionKind.Files;
        var targetPath = string.IsNullOrWhiteSpace(section.Path) ? null : FileBrowserController.NormalizePath(section.Path);

        if (_hasLoadedOnce &&
            targetKind == _sectionKind &&
            (targetKind != WorkspaceSectionKind.Files ||
             targetPath is null ||
             string.Equals(targetPath, _controller.CurrentPath, StringComparison.Ordinal)))
        {
            if (targetKind == WorkspaceSectionKind.Recent)
            {
                LoadRecentSection();
            }

            UpdatePasteButtonState();
            return;
        }

        _hasLoadedOnce = true;
        _sectionKind = targetKind;
        _isShowingServerSearchResults = false;
        _activeAdvancedSearchQuery = null;
        ExitServerSearchButton.IsVisible = false;
        UnindexedSearchWarningBanner.IsVisible = false;
        CancelPathEdit();

        if (targetKind == WorkspaceSectionKind.Files)
        {
            var destination = targetPath ?? (_controller.CurrentPath == "/" ? _initialPath : _controller.CurrentPath);
            _ = LoadPathAsync(destination, pushHistory: false);
        }
        else
        {
            _ = LoadCurrentSectionAsync();
        }
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (Avalonia.Application.Current is { } app)
        {
            app.ActualThemeVariantChanged += OnThemeOrLanguageChanged;
        }

        LocalizationService.Current.LanguageChanged += OnThemeOrLanguageChanged;
        AppRuntimeServices.Current.RecentFiles.Changed += OnRecentFilesChanged;

        UpdateResponsiveInspector(Bounds.Width);
        UpdatePasteButtonState();
        RefreshLocalizedAndThemedText();

        if (!_hasLoadedOnce && _workspace is not null)
        {
            _hasLoadedOnce = true;
            _ = LoadCurrentSectionAsync();
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (Avalonia.Application.Current is { } app)
        {
            app.ActualThemeVariantChanged -= OnThemeOrLanguageChanged;
        }

        LocalizationService.Current.LanguageChanged -= OnThemeOrLanguageChanged;
        AppRuntimeServices.Current.RecentFiles.Changed -= OnRecentFilesChanged;

        CancelAndDisposeCts(ref _thumbCts);
        CancelAndDisposeCts(ref _inspectorThumbCts);
    }

    /// <summary>
    /// 在切号、登出或主窗口释放缓存视图时彻底取消后台任务、退订事件并释放缩略图位图资源。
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
        if (Avalonia.Application.Current is { } app)
        {
            app.ActualThemeVariantChanged -= OnThemeOrLanguageChanged;
        }

        LocalizationService.Current.LanguageChanged -= OnThemeOrLanguageChanged;
        AppRuntimeServices.Current.RecentFiles.Changed -= OnRecentFilesChanged;

        CancelAndDisposeCts(ref _loadCts);
        CancelAndDisposeCts(ref _thumbCts);
        CancelAndDisposeCts(ref _inspectorThumbCts);
        InspectorPreviewImage.Source = null;
        DisposeOwnedInspectorBitmap();
        DisposeVisibleThumbnails();
    }

    private void DisposeOwnedInspectorBitmap()
    {
        var owned = Interlocked.Exchange(ref _ownedInspectorBitmap, null);
        owned?.Dispose();
    }

    private void DisposeVisibleThumbnails()
    {
        foreach (var item in _visibleItems)
        {
            if (item.Thumbnail is { } bmp)
            {
                item.Thumbnail = null;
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

    private static string FormatMutationFailure(MutationResult result)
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

    private void OnThemeOrLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RefreshLocalizedAndThemedText);

    private void RefreshLocalizedAndThemedText()
    {
        foreach (var item in _visibleItems)
        {
            item.NotifyThemeOrLanguageChanged();
        }

        UpdateSortHeaderLabels();
        UpdateViewOptionsIndicators();
        UpdateSearchScopeVisuals();
        UpdateRootWriteActionStates();
        UpdateSectionHeaderChrome();

        var activeCount = _sectionKind switch
        {
            WorkspaceSectionKind.SharedLinks => _shareLinkRows.Count,
            WorkspaceSectionKind.RemoteLocations => _remoteLocationRows.Count,
            _ => _visibleItems.Count,
        };
        ItemCountText.Text = LocalizationService.Current.Format("FilesItemCount", activeCount);
        RefreshSelectionDependentUi();
    }

    private void OnRecentFilesChanged(object? sender, Guid profileId)
    {
        if (_workspace is null || profileId != _workspace.Owner.ProfileId)
        {
            return;
        }

        if (_sectionKind == WorkspaceSectionKind.Recent)
        {
            Dispatcher.UIThread.Post(LoadRecentSection);
        }
    }

    private void OnWorkspaceSizeChanged(object? sender, SizeChangedEventArgs e) =>
        UpdateResponsiveInspector(e.NewSize.Width);

    private void UpdateResponsiveInspector(double width)
    {
        var supportsViewAndInspector = _sectionKind is not (WorkspaceSectionKind.SharedLinks or WorkspaceSectionKind.RemoteLocations);
        var showInspector = _userWantsInspector &&
                            width >= AutoHideInspectorBreakpoint &&
                            supportsViewAndInspector;
        var wasVisible = InspectorPanel.IsVisible;
        FilesMainGrid.ColumnDefinitions[1].Width = showInspector ? new GridLength(244) : new GridLength(0);
        InspectorPanel.IsVisible = showInspector;
        if (showInspector && !wasVisible)
        {
            MotionTransitions.AnimateDrawerReveal(InspectorPanel, slideX: 14, durationMs: 170);
        }
        ToggleInspectorButton.IsVisible = supportsViewAndInspector;
        ToggleInspectorButton.Classes.Set("active", supportsViewAndInspector && _userWantsInspector);
        GridModeButton.IsVisible = supportsViewAndInspector;
        ListModeButton.IsVisible = supportsViewAndInspector;
        ViewOptionsButton.IsVisible = supportsViewAndInspector;
        if (!supportsViewAndInspector)
        {
            GridModeButton.Classes.Set("active", false);
            ListModeButton.Classes.Set("active", false);
        }
        else
        {
            GridModeButton.Classes.Set("active", _isGridMode);
            ListModeButton.Classes.Set("active", !_isGridMode);
        }
    }

    private void UpdateRootWriteActionStates()
    {
        var isRemoteLocations = _sectionKind == WorkspaceSectionKind.RemoteLocations;
        var isFilesMode = _sectionKind == WorkspaceSectionKind.Files && !_isShowingServerSearchResults;
        var canWriteInCurrentFolder = isFilesMode && _controller.CurrentPath != "/";

        // 远程位置根列表不支持上传、新建文件夹、粘贴或目录高级搜索，隐藏无关禁用控件；进入挂载目录后恢复显示。
        UploadButton.IsVisible = !isRemoteLocations;
        NewFolderButton.IsVisible = !isRemoteLocations;
        PasteButton.IsVisible = !isRemoteLocations;
        SearchScopeToggleButton.IsVisible = isFilesMode || _isShowingServerSearchResults;
        AdvancedSearchButton.IsVisible = !isRemoteLocations;

        UploadButton.IsEnabled = canWriteInCurrentFolder;
        NewFolderButton.IsEnabled = canWriteInCurrentFolder;

        var l10n = LocalizationService.Current;
        ToolTip.SetTip(UploadButton, l10n.GetString(canWriteInCurrentFolder ? "FilesUploadTooltip" : "FilesRootWriteDisabledTooltip"));
        ToolTip.SetTip(NewFolderButton, l10n.GetString(canWriteInCurrentFolder ? "FilesNewFolderTooltip" : "FilesRootWriteDisabledTooltip"));
        UpdatePasteButtonState();
    }

    private void UpdatePasteButtonState()
    {
        var canPaste = _sectionKind == WorkspaceSectionKind.Files &&
                       !_isShowingServerSearchResults &&
                       _controller.CurrentPath != "/" &&
                       AppRuntimeServices.Current.ClipboardService.HasItems;
        PasteButton.IsEnabled = canPaste;
    }

    private void UpdateSectionHeaderChrome()
    {
        var isNormalFiles = _sectionKind == WorkspaceSectionKind.Files && !_isShowingServerSearchResults;
        BreadcrumbContainer.IsVisible = isNormalFiles;
        SubSectionHeaderBar.IsVisible = !isNormalFiles;
        RecycleToolbarPanel.IsVisible = _sectionKind == WorkspaceSectionKind.Recycle;
        ClearRecentButton.IsVisible = _sectionKind == WorkspaceSectionKind.Recent;
        RemoteToolbarPanel.IsVisible = _sectionKind == WorkspaceSectionKind.RemoteLocations;
        ExitServerSearchButton.IsVisible = _isShowingServerSearchResults;

        var l10n = LocalizationService.Current;
        SubSectionTitleText.Text = _isShowingServerSearchResults
            ? l10n.GetString("FilesSearchResultsTitle")
            : _sectionKind switch
            {
                WorkspaceSectionKind.Recycle => l10n.GetString("SidebarRecycleLabel.Text"),
                WorkspaceSectionKind.Recent => l10n.GetString("SidebarRecentLabel.Text"),
                WorkspaceSectionKind.Favorites => l10n.GetString("SidebarFavoritesLabel.Text"),
                WorkspaceSectionKind.SharedLinks => l10n.GetString("SidebarSharedLabel.Text"),
                WorkspaceSectionKind.RemoteLocations => l10n.GetString("SidebarRemoteLabel.Text"),
                _ => _workspace?.SavedProfile.DisplayName ?? l10n.GetString("SidebarFilesLabel.Text"),
            };

        BackButton.IsEnabled = isNormalFiles && _controller.CanGoBack;
        ForwardButton.IsEnabled = isNormalFiles && _controller.CanGoForward;
        UpButton.IsEnabled = isNormalFiles && _controller.CanGoUp;
        UpdateRootWriteActionStates();
        UpdateResponsiveInspector(Bounds.Width);
    }

    private void RebuildBreadcrumbs()
    {
        _breadcrumbs.Clear();
        var rootName = _workspace?.SavedProfile.DisplayName ?? LocalizationService.Current.GetString("SidebarFilesLabel.Text");
        var segments = _controller.CurrentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        _breadcrumbs.Add(new BreadcrumbSegment(rootName, "/", IsRoot: true, IsLast: segments.Length == 0));
        var cumulative = string.Empty;
        for (var i = 0; i < segments.Length; i++)
        {
            cumulative += "/" + segments[i];
            _breadcrumbs.Add(new BreadcrumbSegment(segments[i], cumulative, IsRoot: false, IsLast: i == segments.Length - 1));
        }
    }

    private void UpdateSortHeaderLabels()
    {
        var l10n = LocalizationService.Current;
        SortHeaderNameButton.Content = FormatSortHeader(l10n.GetString("FilesSortName.Content"), FileSortField.Name);
        SortHeaderSizeButton.Content = FormatSortHeader(l10n.GetString("FilesSortSize.Content"), FileSortField.Size);
        SortHeaderKindButton.Content = FormatSortHeader(l10n.GetString("FilesSortKind"), FileSortField.Type);
        SortHeaderModifiedButton.Content = FormatSortHeader(l10n.GetString("FilesSortModified.Content"), FileSortField.ModifiedTime);
        SortHeaderOwnerButton.Content = FormatSortHeader(l10n.GetString("FilesSortOwner"), FileSortField.Owner);
    }

    private string FormatSortHeader(string label, FileSortField field)
    {
        if (_controller.SortField != field)
        {
            return label;
        }

        return _controller.SortDescending ? $"{label} ▼" : $"{label} ▲";
    }

    private void UpdateViewOptionsIndicators()
    {
        var l10n = LocalizationService.Current;
        GridSizeSmallItem.Header = PrefixCheck(l10n.GetString("FilesGridSizeSmall"), _gridSizeMode == FileGridSizeMode.Small);
        GridSizeMediumItem.Header = PrefixCheck(l10n.GetString("FilesGridSizeMedium"), _gridSizeMode == FileGridSizeMode.Medium);
        GridSizeLargeItem.Header = PrefixCheck(l10n.GetString("FilesGridSizeLarge"), _gridSizeMode == FileGridSizeMode.Large);

        GroupNoneItem.Header = PrefixCheck(l10n.GetString("FilesGroupNone"), _controller.GroupingMode == FileGroupingMode.None);
        GroupTypeItem.Header = PrefixCheck(l10n.GetString("FilesGroupType"), _controller.GroupingMode == FileGroupingMode.Type);
        GroupDateItem.Header = PrefixCheck(l10n.GetString("FilesGroupDate"), _controller.GroupingMode == FileGroupingMode.Date);
        GroupSizeItem.Header = PrefixCheck(l10n.GetString("FilesGroupSize"), _controller.GroupingMode == FileGroupingMode.Size);
    }

    private static string PrefixCheck(string label, bool isChecked) =>
        isChecked ? $"✓  {label}" : $"     {label}";

    private void UpdateSearchScopeVisuals()
    {
        var l10n = LocalizationService.Current;
        SearchScopeToggleButton.Content = l10n.GetString(
            _isRecursiveSearchMode ? "FilesSearchScopeAll" : "FilesSearchScopeCurrent");
        SearchScopeToggleButton.Classes.Set("active", _isRecursiveSearchMode);
        SearchBox.PlaceholderText = l10n.GetString(
            _isRecursiveSearchMode ? "FilesSearchRecursivePlaceholder" : "FilesSearchBox.PlaceholderText");
    }

    private void HideAllContentStates()
    {
        LoadingPanel.IsVisible = false;
        EmptyStatePanel.IsVisible = false;
        FilteredEmptyPanel.IsVisible = false;
        ErrorStatePanel.IsVisible = false;
        FileGridView.IsVisible = false;
        FileGroupedGridScrollViewer.IsVisible = false;
        FileListContainer.IsVisible = false;
        ShareLinksListView.IsVisible = false;
        RemoteLocationsListView.IsVisible = false;
    }

    private void SetLoading(bool loading, string? labelKey = null)
    {
        if (loading)
        {
            HideAllContentStates();
            ItemCountText.Text = string.Empty;
            LoadingLabelText.Text = LocalizationService.Current.GetString(labelKey ?? "FilesLoadingText");
            LoadingPanel.IsVisible = true;
            SelectionActionBar.IsVisible = false;
        }
        else
        {
            LoadingPanel.IsVisible = false;
        }
    }

    private void ShowErrorState(string message)
    {
        HideAllContentStates();
        ErrorStateText.Text = message;
        ErrorStatePanel.IsVisible = true;
        SelectionActionBar.IsVisible = false;
    }

    private void ShowEmptyStateForCurrentSection(bool isFiltered)
    {
        HideAllContentStates();
        SelectionActionBar.IsVisible = false;

        if (isFiltered)
        {
            FilteredEmptyPanel.IsVisible = true;
            return;
        }

        var l10n = LocalizationService.Current;
        var (titleKey, hintKey, showActions) = _sectionKind switch
        {
            WorkspaceSectionKind.Recycle => ("FilesRecycleEmptyTitle", "FilesRecycleEmptyHint", false),
            WorkspaceSectionKind.Recent => ("FilesRecentEmptyTitle", "FilesRecentEmptyHint", false),
            WorkspaceSectionKind.Favorites => ("FilesFavoritesEmptyTitle", "FilesFavoritesEmptyHint", false),
            WorkspaceSectionKind.SharedLinks => ("FilesSharesEmptyTitle", "FilesSharesEmptyHint", false),
            WorkspaceSectionKind.RemoteLocations => ("FilesRemoteEmptyTitle", "FilesRemoteEmptyHint", false),
            _ => _isShowingServerSearchResults
                ? ("FilesFilteredEmpty", "FilesFilteredEmptyHint", false)
                : ("FilesEmptyDirectory", "FilesEmptyDirectoryHint", _controller.CurrentPath != "/"),
        };

        EmptyStateTitleText.Text = l10n.GetString(titleKey);
        EmptyStateHintText.Text = l10n.GetString(hintKey);
        EmptyStateActions.IsVisible = showActions;
        EmptyStatePanel.IsVisible = true;
    }

    private void UpdateViewModeVisuals()
    {
        if (_sectionKind is WorkspaceSectionKind.SharedLinks or WorkspaceSectionKind.RemoteLocations)
        {
            GridModeButton.Classes.Set("active", false);
            ListModeButton.Classes.Set("active", false);
            return;
        }

        GridModeButton.Classes.Set("active", _isGridMode);
        ListModeButton.Classes.Set("active", !_isGridMode);

        if (_visibleItems.Count == 0 || LoadingPanel.IsVisible || ErrorStatePanel.IsVisible)
        {
            return;
        }

        HideAllContentStates();
        if (_isGridMode)
        {
            if (_controller.GroupingMode == FileGroupingMode.None)
            {
                FileGridView.IsVisible = true;
                RestoreListBoxSelection(FileGridView);
            }
            else
            {
                FileGroupedGridScrollViewer.IsVisible = true;
                SyncGroupedSelectionFlags();
            }
        }
        else
        {
            FileListContainer.IsVisible = true;
            RestoreListBoxSelection(FileListView);
        }
    }

    private IReadOnlyList<FilePresentationItem> SelectedPresentations =>
        _visibleItems.Where(i => _selectedPaths.Contains(i.Path)).ToArray();

    private IReadOnlyList<FileItem> SelectedItems =>
        SelectedPresentations.Select(static p => p.Item).ToArray();

    private void CaptureSelectionFromListBox(ListBox box)
    {
        if (_isSyncingSelection)
        {
            return;
        }

        _selectedPaths.Clear();
        if (box.SelectedItems is not null)
        {
            foreach (var item in box.SelectedItems.OfType<FilePresentationItem>())
            {
                _selectedPaths.Add(item.Path);
            }
        }

        SyncGroupedSelectionFlags();
        RefreshSelectionDependentUi();
    }

    private void RestoreListBoxSelection(ListBox box)
    {
        _isSyncingSelection = true;
        try
        {
            box.SelectedItems?.Clear();
            foreach (var item in _visibleItems)
            {
                if (_selectedPaths.Contains(item.Path))
                {
                    box.SelectedItems?.Add(item);
                }
            }
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void SyncGroupedSelectionFlags()
    {
        foreach (var item in _visibleItems)
        {
            item.IsSelected = _selectedPaths.Contains(item.Path);
        }
    }

    private void SetSelectionToPaths(IEnumerable<string> paths)
    {
        _selectedPaths.Clear();
        foreach (var path in paths)
        {
            _selectedPaths.Add(path);
        }

        SyncGroupedSelectionFlags();
        if (FileGridView.IsVisible)
        {
            RestoreListBoxSelection(FileGridView);
        }
        else if (FileListContainer.IsVisible)
        {
            RestoreListBoxSelection(FileListView);
        }

        RefreshSelectionDependentUi();
    }

    private void ClearSelection()
    {
        SetSelectionToPaths([]);
    }

    private void RefreshSelectionDependentUi()
    {
        var selected = SelectedPresentations;
        UpdateInspector(selected);

        var showFloatingBar = selected.Count > 0 &&
                              _sectionKind is not (WorkspaceSectionKind.SharedLinks or WorkspaceSectionKind.RemoteLocations);
        SelectionActionBar.IsVisible = showFloatingBar;
        if (showFloatingBar)
        {
            var isRecycle = _sectionKind == WorkspaceSectionKind.Recycle;
            var isRoot = _sectionKind == WorkspaceSectionKind.Files && _controller.CurrentPath == "/" && !_isShowingServerSearchResults;

            SelectionBarCountText.Text = LocalizationService.Current.Format("FilesSelectedCount", selected.Count);
            SelectionRestoreButton.IsVisible = isRecycle;
            SelectionDownloadButton.IsVisible = !isRecycle;
            SelectionShareButton.IsVisible = !isRecycle && !isRoot;
            SelectionCopyButton.IsVisible = !isRecycle;
            SelectionCutButton.IsVisible = !isRecycle && !isRoot;
            SelectionCompressButton.IsVisible = !isRecycle && !isRoot;
            SelectionDeleteButton.IsVisible = !isRoot;
        }

        RecycleRestoreButton.IsEnabled = _sectionKind == WorkspaceSectionKind.Recycle && selected.Count > 0;
    }

    private void UpdateInspector(IReadOnlyList<FilePresentationItem> selected)
    {
        CancelAndDisposeCts(ref _inspectorThumbCts);
        InspectorPreviewImage.Source = null;
        DisposeOwnedInspectorBitmap();
        if (selected.Count == 0)
        {
            InspectorEmptyPanel.IsVisible = true;
            InspectorDetailsPanel.IsVisible = false;
            return;
        }

        InspectorEmptyPanel.IsVisible = false;
        InspectorDetailsPanel.IsVisible = true;

        var l10n = LocalizationService.Current;
        var single = selected.Count == 1 ? selected[0] : null;
        if (single is not null)
        {
            InspectorNameText.Text = single.Name;
            InspectorMountBadgePill.IsVisible = single.HasMountPointType;
            InspectorMountBadgeText.Text = single.MountPointBadge;
            InspectorReadOnlyPill.IsVisible = single.IsReadOnlyVolume;

            InspectorVolumeCard.IsVisible = single.HasVolumeStatus;
            if (single.HasVolumeStatus && single.Item.VolumeStatus is { } vol)
            {
                InspectorVolumeProgressBar.Value = vol.UsedPercent;
                InspectorVolumePercentText.Text = $"{Math.Round(vol.UsedPercent):0}%";
                InspectorVolumeUsageText.Text = single.VolumeUsageSummary;
                InspectorVolumeFreeText.Text = single.VolumeFreeSummary;
            }

            InspectorKindText.Text = single.KindLabel;
            InspectorSizeText.Text = single.FormattedSize;
            InspectorMountRow.IsVisible = single.HasMountPointType;
            InspectorMountText.Text = single.MountPointBadge;

            if (single.Item.Owner is { } ownerInfo)
            {
                var baseOwner = single.OwnerGroupLabel;
                InspectorOwnerText.Text = ownerInfo.Uid > 0 || ownerInfo.Gid > 0
                    ? $"{baseOwner} ({ownerInfo.Uid}:{ownerInfo.Gid})"
                    : baseOwner;
            }
            else
            {
                InspectorOwnerText.Text = "—";
            }

            InspectorCreatedText.Text = single.FormattedCreated;
            InspectorModifiedText.Text = single.FormattedModified;
            InspectorAccessedText.Text = single.FormattedAccessed;

            // 权限摘要卡片（POSIX 八进制 + ACL 标记 + 有效 R/W/X/Del 徽章）
            if (single.Item.Permission is { } perm)
            {
                InspectorPermissionsCard.IsVisible = true;
                InspectorPosixBadge.IsVisible = perm.PosixMode > 0;
                InspectorPosixText.Text = perm.PosixMode > 0
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:D4}", perm.PosixMode)
                    : string.Empty;
                InspectorAclModeBadge.IsVisible = perm.IsAclMode;

                var canRead = perm.Acl?.Read ?? ((perm.PosixMode / 100) % 10 >= 4);
                var canWrite = perm.Acl?.Write ?? (((perm.PosixMode / 100) % 10) is 2 or 3 or 6 or 7);
                var canExec = perm.Acl?.Execute ?? (((perm.PosixMode / 100) % 10) % 2 == 1);
                var canDel = perm.Acl?.Delete ?? canWrite;

                InspectorPermReadBadge.IsVisible = canRead;
                InspectorPermWriteBadge.IsVisible = canWrite;
                InspectorPermExecBadge.IsVisible = canExec;
                InspectorPermDelBadge.IsVisible = canDel;

                var hasAdv = perm.DisableDownload || perm.DisableModify || perm.DisableList;
                InspectorAdvRestrictionsPanel.IsVisible = hasAdv;
                InspectorAdvNoDownloadBadge.IsVisible = perm.DisableDownload;
                InspectorAdvNoModifyBadge.IsVisible = perm.DisableModify;
                InspectorAdvNoListBadge.IsVisible = perm.DisableList;
            }
            else
            {
                InspectorPermissionsCard.IsVisible = false;
            }

            InspectorPathText.Text = single.Item.Path;
            InspectorCopyPathButton.IsVisible = true;
            var hasRealPath = !string.IsNullOrWhiteSpace(single.Item.RealPath);
            InspectorRealPathSection.IsVisible = hasRealPath;
            InspectorRealPathText.Text = single.Item.RealPath ?? string.Empty;

            if (single.Thumbnail is not null)
            {
                InspectorPreviewImage.Source = single.Thumbnail;
                InspectorPreviewImage.IsVisible = true;
                InspectorPreviewIcon.IsVisible = false;
            }
            else
            {
                InspectorPreviewImage.Source = null;
                InspectorPreviewImage.IsVisible = false;
                InspectorPreviewIcon.IsVisible = true;
                InspectorPreviewIcon.Data = single.IconGeometry;
                InspectorPreviewIcon.Foreground = single.IconBrush;

                if (single.Item.SupportsThumbnail && _workspace is not null)
                {
                    _inspectorThumbCts = new CancellationTokenSource();
                    _ = LoadInspectorThumbnailAsync(single.Item, _inspectorThumbCts.Token);
                }
            }
        }
        else
        {
            InspectorPreviewImage.Source = null;
            InspectorPreviewImage.IsVisible = false;
            InspectorPreviewIcon.IsVisible = true;
            InspectorPreviewIcon.Data = MacIcons.Parse(MacIcons.Layers);
            InspectorPreviewIcon.Foreground = FileThemeBrushHelper.Resolve("LanStashAccentTextBrush");
            InspectorNameText.Text = l10n.Format("FilesSelectedCount", selected.Count);
            InspectorMountBadgePill.IsVisible = false;
            InspectorReadOnlyPill.IsVisible = false;
            InspectorVolumeCard.IsVisible = false;
            InspectorMountRow.IsVisible = false;
            InspectorPermissionsCard.IsVisible = false;
            InspectorRealPathSection.IsVisible = false;
            InspectorCopyPathButton.IsVisible = false;
            InspectorKindText.Text = l10n.GetString("FilesInspectorMultipleKind");
            var totalBytes = selected.Where(static s => !s.IsDirectory).Sum(static s => s.Item.Size);
            InspectorSizeText.Text = DisplayFormatters.FormatBytes(totalBytes);
            InspectorCreatedText.Text = "—";
            InspectorModifiedText.Text = "—";
            InspectorAccessedText.Text = "—";
            InspectorOwnerText.Text = "—";
            InspectorPathText.Text = string.Join(Environment.NewLine, selected.Take(5).Select(static s => s.Name));
        }

        var isRoot = _sectionKind == WorkspaceSectionKind.Files && _controller.CurrentPath == "/" && !_isShowingServerSearchResults;
        InspectorPreviewButton.IsEnabled = single is not null && !single.IsDirectory;
        InspectorPropertiesButton.IsEnabled = single is not null;
        InspectorDownloadButton.IsEnabled = selected.Count > 0;
        InspectorShareButton.IsEnabled = selected.Count > 0 && !isRoot;
    }

    private async Task LoadInspectorThumbnailAsync(FileItem item, CancellationToken ct)
    {
        if (_workspace is null)
        {
            return;
        }

        try
        {
            var bytes = await AppRuntimeServices.Current.FileRepository.GetThumbnailAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Path,
                "large",
                ct).ConfigureAwait(false);
            if (bytes is not { Length: > 0 } || ct.IsCancellationRequested)
            {
                return;
            }

            using var ms = new MemoryStream(bytes);
            var bmp = Bitmap.DecodeToWidth(ms, 260);
            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || _isDisposed)
                {
                    bmp.Dispose();
                    return;
                }

                if (SelectedPresentations is [var current] && string.Equals(current.Path, item.Path, StringComparison.Ordinal))
                {
                    DisposeOwnedInspectorBitmap();
                    _ownedInspectorBitmap = bmp;
                    InspectorPreviewImage.Source = bmp;
                    InspectorPreviewImage.IsVisible = true;
                    InspectorPreviewIcon.IsVisible = false;
                }
                else
                {
                    bmp.Dispose();
                }
            });
        }
        catch
        {
            // 缩略图加载失败时保持清晰矢量图标。
        }
    }

    // ==================== 右键上下文菜单 ====================

    private void FileItemElement_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: FilePresentationItem presentation })
        {
            return;
        }

        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _lastRightClickHitItem = presentation;
            if (!_selectedPaths.Contains(presentation.Path))
            {
                SetSelectionToPaths([presentation.Path]);
            }

            return;
        }

        if (props.IsLeftButtonPressed)
        {
            _dragCandidate = presentation;
            _dragPressOrigin = e.GetPosition(this);
            _dragPressArgs = e;

            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (!ctrl && !shift && _selectedPaths.Contains(presentation.Path) && _selectedPaths.Count > 1)
            {
                // 多选状态下按住已选中项准备拖拽移动时，阻止 ListBox 在 PointerPressed 立刻把多选塌缩为单项；
                // 若未触发拖拽，再在 PointerReleased 收敛至该单项。
                _deferredSingleSelectItem = presentation;
                e.Handled = true;
            }
            else
            {
                _deferredSingleSelectItem = null;
                if (!shift)
                {
                    _selectionAnchorPath = presentation.Path;
                }
            }
        }
    }

    private void GroupedItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: FilePresentationItem presentation })
        {
            return;
        }

        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _lastRightClickHitItem = presentation;
            if (!_selectedPaths.Contains(presentation.Path))
            {
                SetSelectionToPaths([presentation.Path]);
                _selectionAnchorPath = presentation.Path;
            }

            return;
        }

        if (props.IsLeftButtonPressed)
        {
            _dragCandidate = presentation;
            _dragPressOrigin = e.GetPosition(this);
            _dragPressArgs = e;

            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

            if (ctrl)
            {
                _deferredSingleSelectItem = null;
                if (!_selectedPaths.Add(presentation.Path))
                {
                    _selectedPaths.Remove(presentation.Path);
                }

                _selectionAnchorPath = presentation.Path;
                SyncGroupedSelectionFlags();
                RefreshSelectionDependentUi();
            }
            else if (shift && !string.IsNullOrEmpty(_selectionAnchorPath))
            {
                _deferredSingleSelectItem = null;
                var startIdx = -1;
                var endIdx = -1;
                for (var i = 0; i < _visibleItems.Count; i++)
                {
                    if (string.Equals(_visibleItems[i].Path, _selectionAnchorPath, StringComparison.Ordinal)) startIdx = i;
                    if (string.Equals(_visibleItems[i].Path, presentation.Path, StringComparison.Ordinal)) endIdx = i;
                }

                if (startIdx >= 0 && endIdx >= 0)
                {
                    var min = Math.Min(startIdx, endIdx);
                    var max = Math.Max(startIdx, endIdx);
                    SetSelectionToPaths(_visibleItems.Skip(min).Take(max - min + 1).Select(static i => i.Path));
                }
            }
            else if (_selectedPaths.Contains(presentation.Path) && _selectedPaths.Count > 1)
            {
                _deferredSingleSelectItem = presentation;
            }
            else
            {
                _deferredSingleSelectItem = null;
                _selectionAnchorPath = presentation.Path;
                SetSelectionToPaths([presentation.Path]);
            }
        }
    }

    private void GroupedItem_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { Tag: FilePresentationItem item })
        {
            ActivatePresentationItem(item);
        }
    }

    private static bool IsVisualDescendantOf(Visual? source, Visual ancestor)
    {
        var cur = source;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, ancestor))
            {
                return true;
            }

            cur = cur.GetVisualParent();
        }

        return false;
    }

    private ScrollViewer? GetActiveFileScrollViewer()
    {
        if (FileGroupedGridScrollViewer.IsVisible)
        {
            return FileGroupedGridScrollViewer;
        }

        if (FileGridView.IsVisible)
        {
            return FileGridView.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        }

        if (FileListContainer.IsVisible)
        {
            return FileListView.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        }

        return null;
    }

    private IReadOnlyList<object> HitTestFileItemsInOverlayRect(Rect selectionRect)
    {
        Visual? host = FileGridView.IsVisible
            ? FileGridView
            : FileGroupedGridScrollViewer.IsVisible
                ? FileGroupedItemsControl
                : FileListContainer.IsVisible
                    ? FileListView
                    : null;
        if (host is null)
        {
            return [];
        }

        var hits = new List<object>();
        foreach (var visual in host.GetVisualDescendants())
        {
            if (visual is Border { Tag: FilePresentationItem item, IsVisible: true } border &&
                border.Bounds.Width > 0 &&
                border.Bounds.Height > 0)
            {
                var topLeft = border.TranslatePoint(default, FileMarqueeCanvas);
                if (topLeft is not null)
                {
                    var itemRect = new Rect(topLeft.Value, border.Bounds.Size);
                    if (MarqueeGeometry.Intersects(selectionRect, itemRect))
                    {
                        hits.Add(item);
                    }
                }
            }
        }

        return hits;
    }

    private void ApplyFileMarqueeSelection(IReadOnlyList<object> hitObjects, bool isAdditive)
    {
        var hitPaths = hitObjects.OfType<FilePresentationItem>().Select(static i => i.Path);
        if (isAdditive)
        {
            var combined = new HashSet<string>(_marqueeBaselinePaths, StringComparer.Ordinal);
            foreach (var p in hitPaths)
            {
                combined.Add(p);
            }

            SetSelectionToPaths(combined);
        }
        else
        {
            SetSelectionToPaths(hitPaths);
        }
    }

    private void FileView_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            var hitItem = FindAncestorPresentationItem(e.Source as Visual);
            _lastRightClickHitItem = hitItem;
            if (hitItem is null)
            {
                ClearSelection();
            }
        }
    }

    private void FileView_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_deferredSingleSelectItem is { } pendingSingle && !_dragInProgress)
        {
            _selectionAnchorPath = pendingSingle.Path;
            SetSelectionToPaths([pendingSingle.Path]);
        }

        _deferredSingleSelectItem = null;
        _dragCandidate = null;
        _dragPressOrigin = null;
        _dragPressArgs = null;
    }

    private async void FileView_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragInProgress ||
            _marqueeController?.IsDragging == true ||
            _dragCandidate is null ||
            _dragPressOrigin is null ||
            _dragPressArgs is null ||
            _sectionKind != WorkspaceSectionKind.Files ||
            _controller.CurrentPath == "/" ||
            _isShowingServerSearchResults)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _deferredSingleSelectItem = null;
            _dragCandidate = null;
            _dragPressOrigin = null;
            _dragPressArgs = null;
            return;
        }

        var current = e.GetPosition(this);
        var dx = current.X - _dragPressOrigin.Value.X;
        var dy = current.Y - _dragPressOrigin.Value.Y;
        if (Math.Sqrt(dx * dx + dy * dy) < DragStartThreshold)
        {
            return;
        }

        var itemsToDrag = _selectedPaths.Contains(_dragCandidate.Path)
            ? SelectedItems
            : [_dragCandidate.Item];
        if (itemsToDrag.Count == 0)
        {
            return;
        }

        var pressArgs = _dragPressArgs;
        _deferredSingleSelectItem = null;
        _dragCandidate = null;
        _dragPressOrigin = null;
        _dragPressArgs = null;
        _dragInProgress = true;

        try
        {
            var payload = string.Join("\n", itemsToDrag.Select(static i => i.Path));
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(InternalDragPathsFormat, payload));
            await DragDrop.DoDragDropAsync(pressArgs, transfer, DragDropEffects.Move);
        }
        catch
        {
            // 拖拽中途取消时不抛出未处理异常。
        }
        finally
        {
            _dragInProgress = false;
        }
    }

    private static FilePresentationItem? FindAncestorPresentationItem(Visual? visual)
    {
        while (visual is not null)
        {
            if (visual is Control { Tag: FilePresentationItem item })
            {
                return item;
            }

            visual = visual.GetVisualParent();
        }

        return null;
    }

    private static BreadcrumbSegment? FindAncestorBreadcrumb(Visual? visual)
    {
        while (visual is not null)
        {
            if (visual is Control { Tag: BreadcrumbSegment segment })
            {
                return segment;
            }

            visual = visual.GetVisualParent();
        }

        return null;
    }

    private void DynamicContextMenu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        menu.Items.Clear();
        var l10n = LocalizationService.Current;
        var selected = SelectedItems;
        var hitItem = _lastRightClickHitItem;
        var isItemMenu = hitItem is not null && selected.Count > 0;
        var isRecycle = _sectionKind == WorkspaceSectionKind.Recycle;
        var isRecent = _sectionKind == WorkspaceSectionKind.Recent;
        var isFavorites = _sectionKind == WorkspaceSectionKind.Favorites;
        var isRoot = _sectionKind == WorkspaceSectionKind.Files && _controller.CurrentPath == "/" && !_isShowingServerSearchResults;
        var canWriteHere = _sectionKind == WorkspaceSectionKind.Files && !isRoot && !_isShowingServerSearchResults;

        if (!isItemMenu)
        {
            // 空白区右键菜单：刷新 / 粘贴 / 新建文件夹 / 新建空白文件
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesRefreshButton.Content"), MacIcons.Refresh, (_, _) => RefreshButton_Click(null, new RoutedEventArgs())));

            if (canWriteHere)
            {
                var pasteItem = CreateMenuItem(l10n.GetString("FilesPasteButton.Content"), MacIcons.Paste, (_, _) => PasteButton_Click(null, new RoutedEventArgs()));
                pasteItem.IsEnabled = AppRuntimeServices.Current.ClipboardService.HasItems;
                menu.Items.Add(pasteItem);
                menu.Items.Add(new Separator());
                menu.Items.Add(CreateMenuItem(l10n.GetString("FilesNewFolderButton.Content"), MacIcons.NewFolder, (_, _) => NewFolderButton_Click(null, new RoutedEventArgs())));
                menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextNewBlankFile"), MacIcons.File, (_, _) => _ = CreateBlankFileAsync()));
            }
            else if (isRecent && _allItems.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(CreateMenuItem(l10n.GetString("FilesRecentClearAllButton"), MacIcons.Trash, (_, _) => ClearRecentButton_Click(null, new RoutedEventArgs())));
            }

            return;
        }

        var single = selected.Count == 1 ? selected[0] : null;

        if (isRecycle)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesRecycleRestoreButton"), MacIcons.Retry, (_, _) => RestoreSelectedButton_Click(null, new RoutedEventArgs())));
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionPropertiesPermissions"), MacIcons.Info, (_, _) => PropertiesSelectedButton_Click(null, new RoutedEventArgs()), enabled: single is not null));
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextDeletePermanent"), MacIcons.Trash, (_, _) => DeleteSelectedButton_Click(null, new RoutedEventArgs())));
            return;
        }

        // 打开 / 预览
        if (single is not null)
        {
            var openLabel = single.IsDirectory
                ? l10n.GetString("FilesContextOpenFolder")
                : l10n.GetString("FilesActionPreview.Content");
            menu.Items.Add(CreateMenuItem(openLabel, single.IsDirectory ? MacIcons.FolderOpen : MacIcons.Eye, (_, _) => ActivateItem(single)));
            menu.Items.Add(new Separator());
        }

        // 下载 / 打包下载 ZIP / 文件夹下载
        menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionDownload.Content"), MacIcons.Download, (_, _) => DownloadSelectedButton_Click(null, new RoutedEventArgs())));
        menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextDownloadZip"), MacIcons.Archive, (_, _) => _ = DownloadSelectedAsZipAsync()));
        if (single is { IsDirectory: true })
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextDownloadFolder"), MacIcons.Folder, (_, _) => _ = DownloadSelectedFolderAsync(single)));
        }

        menu.Items.Add(new Separator());

        // 复制 / 剪切 / 粘贴 / 重命名
        menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionCopy.Content"), MacIcons.Copy, (_, _) => CopySelectedButton_Click(null, new RoutedEventArgs())));
        if (!isRoot)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionCut.Content"), MacIcons.Cut, (_, _) => CutSelectedButton_Click(null, new RoutedEventArgs())));
        }

        if (canWriteHere && AppRuntimeServices.Current.ClipboardService.HasItems)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesPasteButton.Content"), MacIcons.Paste, (_, _) => PasteButton_Click(null, new RoutedEventArgs())));
        }

        if (single is not null && !isRoot)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionRename.Content"), MacIcons.Edit, (_, _) => RenameSelectedButton_Click(null, new RoutedEventArgs())));
        }

        menu.Items.Add(new Separator());

        // 分享链接 & 收藏 / 取消收藏
        if (!isRoot)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionShare.Content"), MacIcons.Share, (_, _) => ShareSelectedButton_Click(null, new RoutedEventArgs())));
        }

        if (single is { IsDirectory: true })
        {
            var isFav = isFavorites || _favoritePaths.Contains(single.Path);
            menu.Items.Add(CreateMenuItem(
                l10n.GetString(isFav ? "FilesContextRemoveFavorite" : "FilesActionFavorite.Content"),
                MacIcons.Star,
                (_, _) => _ = ToggleFavoriteAsync(single, isFav)));
        }

        if (isRecent && single is not null)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesRecentRemoveItem"), MacIcons.Close, (_, _) => RemoveRecentItem(single)));
        }

        // 压缩 & 解压（仅压缩包显示解压）
        if (!isRoot)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionCompressShort"), MacIcons.Archive, (_, _) => CompressSelectedButton_Click(null, new RoutedEventArgs())));
            if (single is { IsArchive: true })
            {
                menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextExtractArchive"), MacIcons.FolderOpen, (_, _) => _ = ShowExtractArchiveDialogAsync(single)));
            }
        }

        menu.Items.Add(new Separator());

        // 属性与权限 / MD5 校验
        if (single is not null)
        {
            menu.Items.Add(CreateMenuItem(l10n.GetString("FilesActionPropertiesPermissions"), MacIcons.Info, (_, _) => PropertiesSelectedButton_Click(null, new RoutedEventArgs())));
            if (!single.IsDirectory)
            {
                menu.Items.Add(CreateMenuItem(l10n.GetString("FilesContextComputeMd5"), MacIcons.Key, (_, _) => _ = ComputeAndShowMd5Async(single)));
            }
        }

        if (!isRoot)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(l10n.GetString("ActionDelete"), MacIcons.Trash, (_, _) => DeleteSelectedButton_Click(null, new RoutedEventArgs())));
        }
    }

    private static MenuItem CreateMenuItem(string header, string iconData, EventHandler<RoutedEventArgs> onClick, bool enabled = true)
    {
        var item = new MenuItem
        {
            Header = header,
            IsEnabled = enabled,
            Icon = new PathIcon { Width = 13, Height = 13, Data = MacIcons.Parse(iconData) },
        };
        item.Click += onClick;
        return item;
    }

    // ==================== 拖放处理（外部文件/文件夹上传 + 内部拖拽至文件夹移动） ====================

    private void OnWorkspaceDragOver(object? sender, DragEventArgs e)
    {
        var canDropHere = _sectionKind == WorkspaceSectionKind.Files && !_isShowingServerSearchResults;
        if (!canDropHere)
        {
            e.DragEffects = DragDropEffects.None;
            DropUploadOverlay.IsVisible = false;
            return;
        }

        if (e.DataTransfer.Contains(InternalDragPathsFormat))
        {
            var targetDir = ResolveInternalDropTargetPath(e.Source as Visual);
            e.DragEffects = targetDir is not null ? DragDropEffects.Move : DragDropEffects.None;
            DropUploadOverlay.IsVisible = false;
            return;
        }

        var files = e.DataTransfer.TryGetFiles();
        if (files is { Length: > 0 } && _controller.CurrentPath != "/")
        {
            e.DragEffects = DragDropEffects.Copy;
            DropUploadOverlay.IsVisible = true;
            return;
        }

        e.DragEffects = DragDropEffects.None;
        DropUploadOverlay.IsVisible = false;
    }

    private void OnWorkspaceDragLeave(object? sender, DragEventArgs e)
    {
        DropUploadOverlay.IsVisible = false;
    }

    private async void OnWorkspaceDrop(object? sender, DragEventArgs e)
    {
        DropUploadOverlay.IsVisible = false;
        if (_workspace is null || _sectionKind != WorkspaceSectionKind.Files || _isShowingServerSearchResults)
        {
            return;
        }

        // 1) 内部项目拖拽移动至目标文件夹或面包屑祖先目录
        if (e.DataTransfer.Contains(InternalDragPathsFormat))
        {
            var payload = e.DataTransfer.TryGetValue(InternalDragPathsFormat);
            var targetFolder = ResolveInternalDropTargetPath(e.Source as Visual);
            if (!string.IsNullOrWhiteSpace(payload) && !string.IsNullOrWhiteSpace(targetFolder))
            {
                var sourcePaths = payload.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                await MoveItemsByDragAsync(sourcePaths, targetFolder);
            }

            return;
        }

        // 2) 从 Windows 资源管理器拖入本地文件与文件夹上传
        var droppedItems = e.DataTransfer.TryGetFiles();
        if (droppedItems is not { Length: > 0 })
        {
            return;
        }

        if (_controller.CurrentPath == "/")
        {
            ShowToastInfo(LocalizationService.Current.GetString("FilesRootWriteDisabledTooltip"), ToastKind.Warning);
            return;
        }

        var localPaths = droppedItems
            .Select(static i => i.TryGetLocalPath())
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (localPaths.Length > 0)
        {
            await UploadLocalPathsAsync(localPaths);
        }
    }

    private string? ResolveInternalDropTargetPath(Visual? sourceVisual)
    {
        var crumb = FindAncestorBreadcrumb(sourceVisual);
        if (crumb is not null && !crumb.IsRoot && !string.Equals(crumb.FullPath, _controller.CurrentPath, StringComparison.Ordinal))
        {
            return crumb.FullPath;
        }

        var item = FindAncestorPresentationItem(sourceVisual);
        if (item is { IsDirectory: true })
        {
            return item.Path;
        }

        return null;
    }

    // ==================== 键盘快捷键 ====================

    private void Workspace_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox && e.Key != Key.Escape)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (ctrl && !shift && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.L && _sectionKind == WorkspaceSectionKind.Files)
        {
            EnterPathEditMode();
            e.Handled = true;
        }
        else if (ctrl && shift && e.Key == Key.N)
        {
            NewFolderButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.R)
        {
            RefreshButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            RefreshButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (alt && e.Key == Key.Left && BackButton.IsEnabled)
        {
            BackButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (alt && e.Key == Key.Right && ForwardButton.IsEnabled)
        {
            ForwardButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (alt && e.Key == Key.Up && UpButton.IsEnabled)
        {
            UpButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.A)
        {
            SetSelectionToPaths(_visibleItems.Select(static i => i.Path));
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.C)
        {
            CopySelectedButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.X)
        {
            CutSelectedButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.V)
        {
            PasteButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key == Key.Z && _lastDragMoveUndo is not null)
        {
            _ = UndoLastDragMoveAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.F2)
        {
            RenameSelectedButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            if (_activePreviewWindow is { IsVisible: true } activePreview)
            {
                activePreview.Close();
                e.Handled = true;
            }
            else if (SelectedItems is [var previewTarget] && !previewTarget.IsDirectory)
            {
                OpenPreview(previewTarget);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Enter && SelectedPresentations is [var only])
        {
            ActivatePresentationItem(only);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            DeleteSelectedButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Back && _sectionKind == WorkspaceSectionKind.Files && _controller.CanGoUp)
        {
            UpButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _marqueeController?.Cancel();
            if (PathEditBox.IsVisible)
            {
                CancelPathEdit();
            }
            else if (_selectedPaths.Count > 0)
            {
                ClearSelection();
            }

            e.Handled = true;
        }
    }

    // ==================== 导航、面包屑、排序与视图模式事件 ====================

    private void FileGridView_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        CaptureSelectionFromListBox(FileGridView);

    private void FileListView_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        CaptureSelectionFromListBox(FileListView);

    private void FileView_DoubleTapped(object? sender, TappedEventArgs e)
    {
        var hit = FindAncestorPresentationItem(e.Source as Visual)
                  ?? ((_isGridMode ? FileGridView.SelectedItem : FileListView.SelectedItem) as FilePresentationItem);
        if (hit is not null)
        {
            ActivatePresentationItem(hit);
        }
    }

    private void ActivatePresentationItem(FilePresentationItem presentation) =>
        ActivateItem(presentation.Item);

    private void ActivateItem(FileItem item)
    {
        if (_workspace is null)
        {
            return;
        }

        _controller.RecordRecent(_workspace.Owner.ProfileId, item);
        if (item.IsDirectory)
        {
            _sectionKind = WorkspaceSectionKind.Files;
            _isShowingServerSearchResults = false;
            _ = LoadPathAsync(item.Path, pushHistory: true);
        }
        else
        {
            OpenPreview(item);
        }
    }

    private void OpenPreview(FileItem item)
    {
        if (_workspace is null)
        {
            return;
        }

        if (_activePreviewWindow is { IsVisible: true } existing)
        {
            existing.Close();
        }

        var siblings = _visibleItems.Where(static i => !i.IsDirectory).Select(static i => i.Item).ToArray();
        var startIndex = Array.FindIndex(siblings, s => string.Equals(s.Path, item.Path, StringComparison.Ordinal));
        var preview = startIndex >= 0
            ? new FilePreviewWindow(_workspace, siblings, startIndex)
            : new FilePreviewWindow(_workspace, item);

        _activePreviewWindow = preview;
        preview.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activePreviewWindow, preview))
            {
                _activePreviewWindow = null;
            }
        };

        if (ResolveHostWindow() is { } owner)
        {
            preview.Show(owner);
        }
        else
        {
            preview.Show();
        }
    }

    private void BreadcrumbSegmentButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BreadcrumbSegment segment })
        {
            _ = LoadPathAsync(segment.FullPath, pushHistory: true);
        }
    }

    private void EditPathButton_Click(object? sender, RoutedEventArgs e)
    {
        if (PathEditBox.IsVisible)
        {
            CancelPathEdit();
        }
        else
        {
            EnterPathEditMode();
        }
    }

    private void EnterPathEditMode()
    {
        BreadcrumbScroll.IsVisible = false;
        PathEditBox.Text = _controller.CurrentPath;
        PathEditBox.IsVisible = true;
        PathEditBox.Focus();
        PathEditBox.SelectAll();
    }

    private void CancelPathEdit()
    {
        PathEditBox.IsVisible = false;
        BreadcrumbScroll.IsVisible = true;
    }

    private void PathEditBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var raw = PathEditBox.Text?.Trim();
            CancelPathEdit();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                _ = LoadPathAsync(FileBrowserController.NormalizePath(raw), pushHistory: true);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelPathEdit();
            e.Handled = true;
        }
    }

    private void PathEditBox_LostFocus(object? sender, FocusChangedEventArgs e)
    {
        CancelPathEdit();
    }

    private async void InspectorCopyPathButton_Click(object? sender, RoutedEventArgs e)
    {
        var text = InspectorPathText.Text;
        if (!string.IsNullOrWhiteSpace(text) && ResolveHostWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            ShowToastInfo(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
        }
    }

    private async void InspectorCopyRealPathButton_Click(object? sender, RoutedEventArgs e)
    {
        var text = InspectorRealPathText.Text;
        if (!string.IsNullOrWhiteSpace(text) && ResolveHostWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            ShowToastInfo(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
        }
    }

    private async void CopyPathButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ResolveHostWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(_controller.CurrentPath);
            ShowToastInfo(LocalizationService.Current.GetString("FilesPathCopiedToast"), ToastKind.Success);
        }
    }

    private void GridModeButton_Click(object? sender, RoutedEventArgs e)
    {
        _isGridMode = true;
        _controller.ViewMode = FileViewMode.Grid;
        UpdateViewModeVisuals();
    }

    private void ListModeButton_Click(object? sender, RoutedEventArgs e)
    {
        _isGridMode = false;
        _controller.ViewMode = FileViewMode.List;
        UpdateViewModeVisuals();
    }

    private void GridSizeMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        _gridSizeMode = tag switch
        {
            "Small" => FileGridSizeMode.Small,
            "Large" => FileGridSizeMode.Large,
            _ => FileGridSizeMode.Medium,
        };

        foreach (var item in _visibleItems)
        {
            item.ApplyGridSize(_gridSizeMode);
        }

        UpdateViewOptionsIndicators();
    }

    private void GroupByMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        _controller.GroupingMode = tag switch
        {
            "Type" => FileGroupingMode.Type,
            "Date" => FileGroupingMode.Date,
            "Size" => FileGroupingMode.Size,
            _ => FileGroupingMode.None,
        };

        UpdateViewOptionsIndicators();
        ApplyFilterAndRender();
    }

    private void SortColumnHeader_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var nextField = tag switch
        {
            "Size" => FileSortField.Size,
            "Type" => FileSortField.Type,
            "ModifiedTime" => FileSortField.ModifiedTime,
            "Owner" => FileSortField.Owner,
            _ => FileSortField.Name,
        };

        if (_controller.SortField == nextField)
        {
            _controller.SortDescending = !_controller.SortDescending;
        }
        else
        {
            _controller.SortField = nextField;
            _controller.SortDescending = false;
        }

        UpdateSortHeaderLabels();
        ApplyFilterAndRender();
    }

    private void ToggleInspectorButton_Click(object? sender, RoutedEventArgs e)
    {
        _userWantsInspector = !_userWantsInspector;
        UpdateResponsiveInspector(Bounds.Width);
    }

    private void ClearSelectionButton_Click(object? sender, RoutedEventArgs e) => ClearSelection();

    private void DismissUnindexedWarning_Click(object? sender, RoutedEventArgs e) =>
        UnindexedSearchWarningBanner.IsVisible = false;

    private void ShowToastInfo(string message, ToastKind kind = ToastKind.Info, string? actionLabel = null, Action? onAction = null)
    {
        if (kind == ToastKind.Info && actionLabel is null)
        {
            _showToast(message);
        }
        else
        {
            AppRuntimeServices.Current.ShowToast(message, kind, actionLabel, onAction);
        }
    }
}
