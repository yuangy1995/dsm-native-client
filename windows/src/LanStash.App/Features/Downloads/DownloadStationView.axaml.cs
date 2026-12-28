using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Downloads;

namespace LanStash.App.Features.Downloads;

/// <summary>
/// Download Station 桌面工作区视图（对标 macOS 1.0.20 与五端矩阵）：
/// - 3 秒可切换自动刷新计时器（打开模态弹窗或离页时自动暂停）；
/// - 自适应全局下载/上传速率、8 分类实时计数侧栏、可排序 6 列表格（零冻结画刷动态斑马纹）；
/// - 结束做种（SYNO.DownloadStation2.Task.Complete v1 + 前置校验 + 防重复提交 + 确认弹窗）；
/// - 区分“仅移除任务”与“结束并保留未完成文件”的双路径破坏性删除确认；
/// - 升级新建任务（URL/磁力 + .torrent/.nzb + 可视化 NAS 文件夹选择器）、BT 搜索、RSS 订阅管理、下载设置与可折叠底部详情检查器。
/// </summary>
public sealed partial class DownloadStationView : UserControl, IDisposable
{
    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;
    private readonly Action<string>? _showToast;
    private readonly ObservableCollection<DownloadTaskRow> _visibleTasks = [];
    private readonly ObservableCollection<DownloadTaskFileRow> _detailFiles = [];
    private readonly ObservableCollection<DownloadTaskTrackerRow> _detailTrackers = [];
    private readonly ObservableCollection<DownloadTaskPeerRow> _detailPeers = [];
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly HashSet<string> _finishSeedingInFlight = new(StringComparer.Ordinal);

    private IReadOnlyList<DownloadTaskItem> _allTasks = [];
    private DownloadStatisticSnapshot _lastStats = new(0, 0);
    private DownloadTaskDetails? _activeDetails;
    private string? _activeDetailsTaskId;
    private string? _cachedDefaultDestination;
    private string _activeFilter = "all";
    private string _activeDetailsTab = "Summary";
    private DownloadSortColumn _sortColumn = DownloadSortColumn.Name;
    private bool _sortDescending;
    private bool _autoRefreshEnabled = true;
    private bool _detailsPaneVisible;
    private bool _isLoading;
    private bool _isDeletingTasks;
    private bool _isSyncingSelection;
    private bool _hasLoadedOnce;
    private int _openModalCount;
    private bool _disposed;

    /// <summary>供 Avalonia XAML 运行时加载器使用的无参构造函数（消除 AVLN3001）。</summary>
    public DownloadStationView()
    {
        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        InitializeComponent();
    }

    /// <summary>主窗口工作区构造函数（完整保留既有签名）。</summary>
    public DownloadStationView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _showToast = showToast;
        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _autoRefreshTimer.Tick += AutoRefreshTimer_Tick;

        InitializeComponent();

        TasksList.ItemsSource = _visibleTasks;
        DetailsFilesList.ItemsSource = _detailFiles;
        DetailsTrackersList.ItemsSource = _detailTrackers;
        DetailsPeersList.ItemsSource = _detailPeers;

        ConfigureCapabilityVisibility();
        UpdateSortHeaderIndicators();
        UpdateAutoRefreshButtonUi();

        LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        KeyDown += DownloadStationView_KeyDown;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _autoRefreshTimer.Stop();
        _autoRefreshTimer.Tick -= AutoRefreshTimer_Tick;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private bool SupportsFinishSeeding =>
        _workspace is not null &&
        _workspace.Capabilities.TryFind("SYNO.DownloadStation2.Task.Complete", out var cap) &&
        cap.SupportsVersion(1);

    private bool SupportsBtSearch =>
        _workspace is not null &&
        _workspace.Capabilities.TryFind("SYNO.DownloadStation.BTSearch", out _);

    private bool SupportsRss =>
        _workspace is not null &&
        _workspace.Capabilities.TryFind("SYNO.DownloadStation.RSS.Site", out _);

    private void ConfigureCapabilityVisibility()
    {
        FinishSeedingButton.IsVisible = SupportsFinishSeeding;
        BtSearchButton.IsVisible = SupportsBtSearch;
        RssFeedsButton.IsVisible = SupportsRss;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        if (!_hasLoadedOnce)
        {
            _ = LoadAsync(showLoadingSpinner: true);
            _ = PreloadDefaultDestinationAsync();
        }
        else
        {
            _ = LoadAsync(showLoadingSpinner: false);
        }

        if (_autoRefreshEnabled)
        {
            _autoRefreshTimer.Start();
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _autoRefreshTimer.Stop();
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

            UpdateAutoRefreshButtonUi();
            UpdateSpeedSummary();
            ApplyFilterAndSort(preserveSelection: true);
            if (_activeDetails is not null)
            {
                RenderDetails(_activeDetails);
            }
        });
    }

    private void AutoRefreshTimer_Tick(object? sender, EventArgs e)
    {
        if (_disposed || _workspace is null || !_autoRefreshEnabled || _openModalCount > 0 || _isLoading || TasksList.ContextMenu?.IsOpen == true)
        {
            return;
        }

        if (!_workspace.Lease.IsCurrent)
        {
            _autoRefreshTimer.Stop();
            return;
        }

        _ = RefreshBackgroundTickAsync();
    }

    private async Task RefreshBackgroundTickAsync()
    {
        await LoadAsync(showLoadingSpinner: false);
        if (_detailsPaneVisible && !string.IsNullOrEmpty(_activeDetailsTaskId))
        {
            await LoadTaskDetailsAsync(_activeDetailsTaskId, showLoading: false);
        }
    }

    private async Task PreloadDefaultDestinationAsync()
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        try
        {
            var settings = await AppRuntimeServices.Current.DownloadRepository.ReadSettingsAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
            _cachedDefaultDestination = settings.DefaultDestination;
        }
        catch
        {
            // 读取默认目录失败不阻断列表展示。
        }
    }

    private async Task LoadAsync(bool showLoadingSpinner)
    {
        if (_workspace is null || _disposed || _isLoading)
        {
            return;
        }

        _isLoading = true;
        if (showLoadingSpinner)
        {
            SetTableState(loading: true);
        }

        try
        {
            var repo = AppRuntimeServices.Current.DownloadRepository;
            _allTasks = await repo.ListTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
            try
            {
                _lastStats = await repo.GetStatisticsAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
            }
            catch
            {
                // 全局统计不可用时依据当前任务列表速率求和降级显示。
                _lastStats = new DownloadStatisticSnapshot(
                    _allTasks.Sum(static t => Math.Max(0, t.DownloadSpeedBytesPerSec)),
                    _allTasks.Sum(static t => Math.Max(0, t.UploadSpeedBytesPerSec)));
            }

            _hasLoadedOnce = true;
            UpdateCategoryCounts();
            UpdateSpeedSummary();
            ApplyFilterAndSort(preserveSelection: true);
        }
        catch (Exception ex)
        {
            if (showLoadingSpinner || _allTasks.Count == 0)
            {
                SetTableState(error: LocalizationService.Current.GetErrorMessage(ex));
            }
            else
            {
                NotifyError(ex);
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void UpdateCategoryCounts()
    {
        CountAllText.Text = _allTasks.Count.ToString(CultureInfo.InvariantCulture);
        CountActiveText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsActive(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountDownloadingText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsDownloading(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountSeedingText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsSeeding(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountFinishedText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsFinished(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountPausedText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsPaused(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountWaitingText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsWaiting(t.Status)).ToString(CultureInfo.InvariantCulture);
        CountErrorText.Text = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsError(t.Status)).ToString(CultureInfo.InvariantCulture);
    }

    private void UpdateSpeedSummary()
    {
        var activeCount = _allTasks.Count(static t => DownloadTaskStatusClassifier.IsActive(t.Status));
        SpeedSummaryText.Text = LocalizationService.Current.Format(
            "DownloadSpeedSummaryAdaptive",
            DisplayFormatters.FormatSpeed(_lastStats.DownloadSpeedBytesPerSec),
            DisplayFormatters.FormatSpeed(_lastStats.UploadSpeedBytesPerSec),
            activeCount,
            _allTasks.Count);
    }

    private void ApplyFilterAndSort(bool preserveSelection)
    {
        var selectedIds = preserveSelection
            ? SelectedTaskRows.Select(static r => r.Id).ToHashSet(StringComparer.Ordinal)
            : [];

        var keyword = (SearchBox.Text ?? string.Empty).Trim();
        var filtered = _allTasks.Where(t =>
            DownloadTaskStatusClassifier.MatchesCategory(t, _activeFilter) &&
            (string.IsNullOrEmpty(keyword) || t.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)));

        var sorted = ApplySorting(filtered).ToArray();

        _isSyncingSelection = true;
        try
        {
            // 就地差量更新行对象，3 秒轮询不再重建全部控件，保留滚动位置、悬停态与多选。
            var desiredIds = sorted.Select(static s => s.Id).ToHashSet(StringComparer.Ordinal);
            for (var i = _visibleTasks.Count - 1; i >= 0; i--)
            {
                if (!desiredIds.Contains(_visibleTasks[i].Id))
                {
                    _visibleTasks.RemoveAt(i);
                }
            }

            for (var i = 0; i < sorted.Length; i++)
            {
                var task = sorted[i];
                var isAlt = i % 2 == 1;
                if (i < _visibleTasks.Count && string.Equals(_visibleTasks[i].Id, task.Id, StringComparison.Ordinal))
                {
                    _visibleTasks[i].UpdateFrom(task, isAlt);
                    continue;
                }

                var existingIdx = -1;
                for (var j = i + 1; j < _visibleTasks.Count; j++)
                {
                    if (string.Equals(_visibleTasks[j].Id, task.Id, StringComparison.Ordinal))
                    {
                        existingIdx = j;
                        break;
                    }
                }

                if (existingIdx >= 0)
                {
                    var row = _visibleTasks[existingIdx];
                    _visibleTasks.Move(existingIdx, i);
                    row.UpdateFrom(task, isAlt);
                }
                else
                {
                    _visibleTasks.Insert(i, new DownloadTaskRow(task, isAlt));
                }
            }

            if (_allTasks.Count == 0)
            {
                SetTableState(empty: true);
            }
            else if (_visibleTasks.Count == 0)
            {
                SetTableState(filteredEmpty: true);
            }
            else
            {
                SetTableState(normal: true);
                if (TasksList.SelectedItems is not null)
                {
                    if (!preserveSelection)
                    {
                        TasksList.SelectedItems.Clear();
                    }
                    else if (selectedIds.Count > 0)
                    {
                        var currentlySelected = TasksList.SelectedItems.OfType<DownloadTaskRow>()
                            .Select(static r => r.Id).ToHashSet(StringComparer.Ordinal);
                        foreach (var row in _visibleTasks)
                        {
                            if (selectedIds.Contains(row.Id) && !currentlySelected.Contains(row.Id))
                            {
                                TasksList.SelectedItems.Add(row);
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            _isSyncingSelection = false;
        }

        UpdateSelectionButtons();
        UpdateFooterSummary();
    }

    private IEnumerable<DownloadTaskItem> ApplySorting(IEnumerable<DownloadTaskItem> source) =>
        (_sortColumn, _sortDescending) switch
        {
            (DownloadSortColumn.Name, false) => source.OrderBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Name, true) => source.OrderByDescending(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Size, false) => source.OrderBy(static t => t.SizeBytes).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Size, true) => source.OrderByDescending(static t => t.SizeBytes).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Progress, false) => source.OrderBy(static t => t.Progress).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Progress, true) => source.OrderByDescending(static t => t.Progress).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.DownloadSpeed, false) => source.OrderBy(static t => t.DownloadSpeedBytesPerSec).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.DownloadSpeed, true) => source.OrderByDescending(static t => t.DownloadSpeedBytesPerSec).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.UploadSpeed, false) => source.OrderBy(static t => t.UploadSpeedBytesPerSec).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.UploadSpeed, true) => source.OrderByDescending(static t => t.UploadSpeedBytesPerSec).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.ShareRatio, false) => source.OrderBy(static t => DownloadTaskStatusClassifier.ComputeShareRatioSortKey(t.DownloadedBytes, t.UploadedBytes)).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.ShareRatio, true) => source.OrderByDescending(static t => DownloadTaskStatusClassifier.ComputeShareRatioSortKey(t.DownloadedBytes, t.UploadedBytes)).ThenBy(static t => t.Title, StringComparer.CurrentCultureIgnoreCase),
            (DownloadSortColumn.Eta, false) => source.OrderBy(static t => DownloadTaskStatusClassifier.ComputeEtaSeconds(t) ?? double.MaxValue),
            (DownloadSortColumn.Eta, true) => source.OrderByDescending(static t => DownloadTaskStatusClassifier.ComputeEtaSeconds(t) ?? -1.0),
            _ => source,
        };

    private void SetTableState(bool loading = false, string? error = null, bool empty = false, bool filteredEmpty = false, bool normal = false)
    {
        LoadingPanel.IsVisible = loading;
        ErrorPanel.IsVisible = !loading && !string.IsNullOrEmpty(error);
        if (!string.IsNullOrEmpty(error))
        {
            ErrorText.Text = error;
        }

        EmptyPanel.IsVisible = !loading && string.IsNullOrEmpty(error) && empty;
        FilteredEmptyPanel.IsVisible = !loading && string.IsNullOrEmpty(error) && !empty && filteredEmpty;
        TasksList.IsVisible = !loading && string.IsNullOrEmpty(error) && !empty && !filteredEmpty && normal;
    }

    private void UpdateSortHeaderIndicators()
    {
        var arrow = _sortDescending ? "↓" : "↑";
        SortNameArrow.Text = _sortColumn == DownloadSortColumn.Name ? arrow : string.Empty;
        SortSizeArrow.Text = _sortColumn == DownloadSortColumn.Size ? arrow : string.Empty;
        SortProgressArrow.Text = _sortColumn == DownloadSortColumn.Progress ? arrow : string.Empty;
        SortDlArrow.Text = _sortColumn == DownloadSortColumn.DownloadSpeed ? arrow : string.Empty;
        SortUlArrow.Text = _sortColumn == DownloadSortColumn.UploadSpeed ? arrow : string.Empty;
        SortRatioArrow.Text = _sortColumn == DownloadSortColumn.ShareRatio ? arrow : string.Empty;
        SortEtaArrow.Text = _sortColumn == DownloadSortColumn.Eta ? arrow : string.Empty;
    }

    private void UpdateAutoRefreshButtonUi()
    {
        var l10n = LocalizationService.Current;
        AutoRefreshToggleButton.Classes.Set("active", _autoRefreshEnabled);
        AutoRefreshIcon.Data = MacIcons.Parse(_autoRefreshEnabled ? MacIcons.Pause : MacIcons.Play);
        AutoRefreshLabel.Text = l10n.GetString(_autoRefreshEnabled ? "DownloadAutoRefreshOn" : "DownloadAutoRefreshOff");
    }

    private IReadOnlyList<DownloadTaskRow> SelectedTaskRows =>
        (TasksList.SelectedItems?.OfType<DownloadTaskRow>() ?? []).ToArray();

    private void UpdateSelectionButtons()
    {
        var selected = SelectedTaskRows;
        var hasSelection = selected.Count > 0;
        ResumeButton.IsEnabled = hasSelection;
        PauseButton.IsEnabled = hasSelection;
        RemoveMenuButton.IsEnabled = hasSelection && !_isDeletingTasks;

        var canFinishSeeding = SupportsFinishSeeding &&
            selected.Any(r => r.CanFinishSeeding && !_finishSeedingInFlight.Contains(r.Id));
        FinishSeedingButton.IsEnabled = canFinishSeeding;
    }

    private void UpdateFooterSummary()
    {
        var l10n = LocalizationService.Current;
        FooterSummaryText.Text = l10n.Format("DownloadFooterSummary", _visibleTasks.Count, _allTasks.Count);
        var selectedCount = SelectedTaskRows.Count;
        FooterSelectionText.Text = selectedCount > 0
            ? l10n.Format("DownloadFooterSelected", selectedCount)
            : string.Empty;
    }

    private void SortHeaderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<DownloadSortColumn>(tag, out var col))
        {
            return;
        }

        if (_sortColumn == col)
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _sortColumn = col;
            _sortDescending = col is DownloadSortColumn.DownloadSpeed or DownloadSortColumn.UploadSpeed or DownloadSortColumn.Size or DownloadSortColumn.Progress or DownloadSortColumn.ShareRatio;
        }

        UpdateSortHeaderIndicators();
        ApplyFilterAndSort(preserveSelection: true);
    }

    private void FilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        _activeFilter = tag;
        UpdateFilterSidebarActiveClasses();
        ApplyFilterAndSort(preserveSelection: false);
    }

    private void UpdateFilterSidebarActiveClasses()
    {
        FilterAllBtn.Classes.Set("active", _activeFilter == "all");
        FilterActiveBtn.Classes.Set("active", _activeFilter == "active");
        FilterDownloadingBtn.Classes.Set("active", _activeFilter == "downloading");
        FilterSeedingBtn.Classes.Set("active", _activeFilter == "seeding");
        FilterFinishedBtn.Classes.Set("active", _activeFilter == "finished");
        FilterPausedBtn.Classes.Set("active", _activeFilter == "paused");
        FilterWaitingBtn.Classes.Set("active", _activeFilter == "waiting");
        FilterErrorBtn.Classes.Set("active", _activeFilter == "error");
    }

    private void ResetFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        _activeFilter = "all";
        SearchBox.Text = string.Empty;
        UpdateFilterSidebarActiveClasses();
        ApplyFilterAndSort(preserveSelection: false);
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e) =>
        ApplyFilterAndSort(preserveSelection: true);

    private void TasksList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingSelection)
        {
            return;
        }

        UpdateSelectionButtons();
        UpdateFooterSummary();

        var firstSelected = SelectedTaskRows.FirstOrDefault();
        if (_detailsPaneVisible)
        {
            if (firstSelected is not null)
            {
                _ = LoadTaskDetailsAsync(firstSelected.Id, showLoading: !string.Equals(_activeDetailsTaskId, firstSelected.Id, StringComparison.Ordinal));
            }
            else
            {
                ClearDetailsPanel();
            }
        }
    }

    private void TasksList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        var first = SelectedTaskRows.FirstOrDefault();
        if (first is null)
        {
            return;
        }

        SetDetailsPaneVisible(true);
        _ = LoadTaskDetailsAsync(first.Id, showLoading: true);
    }

    private void AutoRefreshToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _autoRefreshEnabled = !_autoRefreshEnabled;
        UpdateAutoRefreshButtonUi();
        if (_autoRefreshEnabled)
        {
            _autoRefreshTimer.Start();
            _ = LoadAsync(showLoadingSpinner: false);
        }
        else
        {
            _autoRefreshTimer.Stop();
        }
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) =>
        _ = LoadAsync(showLoadingSpinner: _allTasks.Count == 0);

    private void DownloadStationView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox && e.Key != Key.Escape)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.F5 || (ctrl && e.Key == Key.R))
        {
            e.Handled = true;
            _ = LoadAsync(showLoadingSpinner: false);
        }
        else if (ctrl && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.A && TasksList.IsVisible && TasksList.SelectedItems is not null)
        {
            TasksList.SelectedItems.Clear();
            foreach (var row in _visibleTasks)
            {
                TasksList.SelectedItems.Add(row);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Delete && SelectedTaskRows.Count > 0)
        {
            _ = ConfirmAndRemoveTasksAsync(SelectedTaskRows, moveIncompleteToDestination: false);
            e.Handled = true;
        }
        else if (e.Key == Key.Space && SelectedTaskRows.Count > 0)
        {
            if (SelectedTaskRows.Any(static r => r.IsPaused || r.IsWaiting))
            {
                ResumeButton_Click(sender, new RoutedEventArgs());
            }
            else
            {
                PauseButton_Click(sender, new RoutedEventArgs());
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SelectedTaskRows is [var single])
        {
            SetDetailsPaneVisible(!_detailsPaneVisible || !string.Equals(_activeDetailsTaskId, single.Id, StringComparison.Ordinal));
            if (_detailsPaneVisible)
            {
                _ = LoadTaskDetailsAsync(single.Id, showLoading: true);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (SearchBox.IsFocused && !string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Text = string.Empty;
            }
            else
            {
                TasksList.SelectedItems?.Clear();
            }

            e.Handled = true;
        }
    }

    private async Task RunModalAsync(Func<Task> modalAction)
    {
        _openModalCount++;
        try
        {
            await modalAction();
        }
        finally
        {
            _openModalCount = Math.Max(0, _openModalCount - 1);
        }
    }

    private async void CreateTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        var created = false;
        await RunModalAsync(async () =>
        {
            created = await DownloadDialogs.ShowCreateDownloadDialogAsync(
                _hostWindow, _workspace, prefilledUri: null, defaultDestination: _cachedDefaultDestination);
        });

        if (created)
        {
            await LoadAsync(showLoadingSpinner: false);
        }
    }

    private async void BtSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        var created = false;
        await RunModalAsync(async () =>
        {
            created = await DownloadDialogs.ShowBtSearchDialogAsync(_hostWindow, _workspace, _cachedDefaultDestination);
        });

        if (created)
        {
            await LoadAsync(showLoadingSpinner: false);
        }
    }

    private async void RssFeedsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        var created = false;
        await RunModalAsync(async () =>
        {
            created = await DownloadDialogs.ShowRssFeedsDialogAsync(_hostWindow, _workspace, _cachedDefaultDestination);
        });

        if (created)
        {
            await LoadAsync(showLoadingSpinner: false);
        }
    }

    private async void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        await RunModalAsync(async () =>
        {
            var updated = await DownloadDialogs.ShowSettingsDialogAsync(_hostWindow, _workspace);
            if (updated is not null)
            {
                _cachedDefaultDestination = updated.DefaultDestination;
            }
        });
    }

    private async void ResumeButton_Click(object? sender, RoutedEventArgs e) =>
        await ResumeTasksAsync(SelectedTaskRows.Select(static r => r.Id).ToArray());

    private async void PauseButton_Click(object? sender, RoutedEventArgs e) =>
        await PauseTasksAsync(SelectedTaskRows.Select(static r => r.Id).ToArray());

    private async void FinishSeedingButton_Click(object? sender, RoutedEventArgs e) =>
        await ConfirmAndFinishSeedingAsync(SelectedTaskRows.Where(static r => r.CanFinishSeeding).ToArray());

    private async void RemoveTaskOnly_Click(object? sender, RoutedEventArgs e) =>
        await ConfirmAndRemoveTasksAsync(SelectedTaskRows, moveIncompleteToDestination: false);

    private async void RemoveKeepUnfinished_Click(object? sender, RoutedEventArgs e) =>
        await ConfirmAndRemoveTasksAsync(SelectedTaskRows, moveIncompleteToDestination: true);

    private async void ResumeAllMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        var ids = _allTasks
            .Where(static t => DownloadTaskStatusClassifier.IsPaused(t.Status) || DownloadTaskStatusClassifier.IsError(t.Status))
            .Select(static t => t.Id)
            .ToArray();
        if (ids.Length == 0)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("DownloadNoPausedTasksToast"), ToastKind.Info);
            return;
        }

        await ResumeTasksAsync(ids);
    }

    private async void PauseAllMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        var ids = _allTasks
            .Where(static t => DownloadTaskStatusClassifier.IsActive(t.Status) || DownloadTaskStatusClassifier.IsWaiting(t.Status))
            .Select(static t => t.Id)
            .ToArray();
        if (ids.Length == 0)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("DownloadNoActiveTasksToast"), ToastKind.Info);
            return;
        }

        await PauseTasksAsync(ids);
    }

    private async void ClearCompletedMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _hostWindow is null || _isDeletingTasks)
        {
            return;
        }

        var completed = _allTasks
            .Where(static t => DownloadTaskStatusClassifier.IsFinished(t.Status))
            .ToArray();
        if (completed.Length == 0)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("DownloadNoCompletedTasksToast"), ToastKind.Info);
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = false;
        await RunModalAsync(async () =>
        {
            confirmed = await DialogHelper.ShowConfirmAsync(
                _hostWindow,
                l10n.GetString("DownloadClearCompletedConfirmTitle"),
                l10n.Format("DownloadClearCompletedConfirmMessage", completed.Length),
                l10n.GetString("DownloadActionClearCompleted"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
        });

        if (!confirmed || _isDeletingTasks)
        {
            return;
        }

        _isDeletingTasks = true;
        UpdateSelectionButtons();
        try
        {
            var result = await AppRuntimeServices.Current.DownloadRepository.DeleteTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                completed.Select(static t => t.Id).ToArray(), moveIncompleteToDestination: false);
            HandleDeleteMutationResult(result, l10n.Format("DownloadToastClearedCompleted", completed.Length));
            if (result.RequiresRefresh || result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                await LoadAsync(showLoadingSpinner: false);
            }
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            _isDeletingTasks = false;
            UpdateSelectionButtons();
        }
    }

    private async void TaskContextResume_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractTaskTargets(sender, out var targets))
        {
            await ResumeTasksAsync(targets.Select(static t => t.Id).ToArray());
        }
    }

    private async void TaskContextPause_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractTaskTargets(sender, out var targets))
        {
            await PauseTasksAsync(targets.Select(static t => t.Id).ToArray());
        }
    }

    private async void TaskContextFinishSeeding_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractTaskTargets(sender, out var targets))
        {
            await ConfirmAndFinishSeedingAsync(targets.Where(static t => t.CanFinishSeeding).ToArray());
        }
    }

    private async void TaskContextEditDestination_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DownloadTaskRow row })
        {
            await EditTaskDestinationAsync(row.Id, row.Destination);
        }
    }

    private void TaskContextViewDetails_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DownloadTaskRow row })
        {
            SetDetailsPaneVisible(true);
            _ = LoadTaskDetailsAsync(row.Id, showLoading: true);
        }
    }

    private async void TaskContextRemoveOnly_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractTaskTargets(sender, out var targets))
        {
            await ConfirmAndRemoveTasksAsync(targets, moveIncompleteToDestination: false);
        }
    }

    private async void TaskContextRemoveKeepUnfinished_Click(object? sender, RoutedEventArgs e)
    {
        if (TryExtractTaskTargets(sender, out var targets))
        {
            await ConfirmAndRemoveTasksAsync(targets, moveIncompleteToDestination: true);
        }
    }

    private bool TryExtractTaskTargets(object? sender, out IReadOnlyList<DownloadTaskRow> targets)
    {
        if (sender is MenuItem { Tag: DownloadTaskRow clicked })
        {
            var selected = SelectedTaskRows;
            targets = selected.Any(r => string.Equals(r.Id, clicked.Id, StringComparison.Ordinal))
                ? selected
                : [clicked];
            return true;
        }

        targets = [];
        return false;
    }

    private async Task ResumeTasksAsync(IReadOnlyList<string> taskIds)
    {
        if (_workspace is null || taskIds.Count == 0)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.DownloadRepository.ResumeTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, taskIds);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.Format("DownloadToastResumed", taskIds.Count),
                ToastKind.Success);
            await LoadAsync(showLoadingSpinner: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async Task PauseTasksAsync(IReadOnlyList<string> taskIds)
    {
        if (_workspace is null || taskIds.Count == 0)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.DownloadRepository.PauseTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, taskIds);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.Format("DownloadToastPaused", taskIds.Count),
                ToastKind.Success);
            await LoadAsync(showLoadingSpinner: false);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    /// <summary>
    /// 结束做种（macOS 1.0.20 对齐：前置校验 + 确认弹窗 + 防重复提交锁 + 显式 MutationResult 处理）。
    /// </summary>
    private async Task ConfirmAndFinishSeedingAsync(IReadOnlyList<DownloadTaskRow> eligibleRows)
    {
        if (_workspace is null || _hostWindow is null || !SupportsFinishSeeding)
        {
            return;
        }

        var targets = eligibleRows
            .Where(r => r.CanFinishSeeding && !_finishSeedingInFlight.Contains(r.Id))
            .ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var summaryNames = FormatTaskNameSummary(targets);
        var confirmed = false;
        await RunModalAsync(async () =>
        {
            confirmed = await DialogHelper.ShowConfirmAsync(
                _hostWindow,
                l10n.GetString("DownloadFinishSeedingConfirmTitle"),
                l10n.Format("DownloadFinishSeedingConfirmMessage", targets.Length, summaryNames),
                l10n.GetString("DownloadFinishSeedingButton"),
                l10n.GetString("ActionCancel"),
                isDestructive: false);
        });

        if (!confirmed)
        {
            return;
        }

        foreach (var t in targets)
        {
            _finishSeedingInFlight.Add(t.Id);
        }

        UpdateSelectionButtons();

        var succeeded = 0;
        var needsRefreshNotice = false;
        var failed = 0;
        try
        {
            foreach (var t in targets)
            {
                try
                {
                    var result = await AppRuntimeServices.Current.DownloadRepository.FinishSeedingAsync(
                        _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, t.Id);
                    if (result.Status == MutationResultStatus.ConfirmedSuccess)
                    {
                        succeeded++;
                    }
                    else if (result.RequiresReadOnlyVerification)
                    {
                        needsRefreshNotice = true;
                    }
                    else
                    {
                        failed++;
                    }
                }
                catch
                {
                    failed++;
                }
            }
        }
        finally
        {
            foreach (var t in targets)
            {
                _finishSeedingInFlight.Remove(t.Id);
            }

            UpdateSelectionButtons();
        }

        if (succeeded > 0 && failed == 0 && !needsRefreshNotice)
        {
            AppRuntimeServices.Current.ShowToast(
                l10n.Format("DownloadFinishSeedingSucceededToast", succeeded),
                ToastKind.Success);
        }
        else if (needsRefreshNotice)
        {
            AppRuntimeServices.Current.ShowToast(
                l10n.GetString("DownloadFinishSeedingRefreshToast"),
                ToastKind.Info);
        }
        else if (failed > 0)
        {
            AppRuntimeServices.Current.ShowToast(
                l10n.GetString("DownloadFinishSeedingFailedToast"),
                ToastKind.Warning);
        }

        await LoadAsync(showLoadingSpinner: false);
    }

    private async Task ConfirmAndRemoveTasksAsync(IReadOnlyList<DownloadTaskRow> rows, bool moveIncompleteToDestination)
    {
        if (_workspace is null || _hostWindow is null || rows.Count == 0 || _isDeletingTasks)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var summaryNames = FormatTaskNameSummary(rows);
        var titleKey = moveIncompleteToDestination
            ? "DownloadRemoveKeepUnfinishedConfirmTitle"
            : "DownloadRemoveTaskOnlyConfirmTitle";
        var msgKey = moveIncompleteToDestination
            ? "DownloadRemoveKeepUnfinishedConfirmMessage"
            : "DownloadRemoveTaskOnlyConfirmMessage";
        var confirmBtnKey = moveIncompleteToDestination
            ? "DownloadRemoveKeepUnfinishedConfirmButton"
            : "DownloadRemoveTaskOnlyConfirmButton";

        var confirmed = false;
        await RunModalAsync(async () =>
        {
            confirmed = await DialogHelper.ShowConfirmAsync(
                _hostWindow,
                l10n.GetString(titleKey),
                l10n.Format(msgKey, rows.Count, summaryNames),
                l10n.GetString(confirmBtnKey),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
        });

        if (!confirmed || _isDeletingTasks)
        {
            return;
        }

        _isDeletingTasks = true;
        UpdateSelectionButtons();
        try
        {
            var result = await AppRuntimeServices.Current.DownloadRepository.DeleteTasksAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session,
                rows.Select(static r => r.Id).ToArray(), moveIncompleteToDestination);

            if (result.Status == MutationResultStatus.ConfirmedSuccess &&
                !string.IsNullOrEmpty(_activeDetailsTaskId) &&
                rows.Any(r => string.Equals(r.Id, _activeDetailsTaskId, StringComparison.Ordinal)))
            {
                ClearDetailsPanel();
            }

            HandleDeleteMutationResult(result, l10n.Format("DownloadToastRemoved", rows.Count));
            if (result.RequiresRefresh || result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                await LoadAsync(showLoadingSpinner: false);
            }
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            _isDeletingTasks = false;
            UpdateSelectionButtons();
        }
    }

    private static void HandleDeleteMutationResult(MutationResult result, string successToastMessage)
    {
        var l10n = LocalizationService.Current;
        if (result.Status == MutationResultStatus.ConfirmedSuccess)
        {
            AppRuntimeServices.Current.ShowToast(successToastMessage, ToastKind.Success);
            return;
        }

        if (result.RequiresReadOnlyVerification)
        {
            AppRuntimeServices.Current.ShowToast(l10n.GetString("ErrorUnknownRetryable"), ToastKind.Warning);
            return;
        }

        var errorKey = result.Status switch
        {
            MutationResultStatus.PermissionDenied => "ErrorPermissionDenied",
            MutationResultStatus.Unsupported => "ErrorApiUnavailable",
            _ => result.LocalizationKey ?? "ErrorUnknown",
        };
        AppRuntimeServices.Current.ShowToast(l10n.GetString(errorKey), ToastKind.Error);
    }

    private async Task EditTaskDestinationAsync(string taskId, string? currentDestination)
    {
        if (_workspace is null || _hostWindow is null)
        {
            return;
        }

        string? picked = null;
        await RunModalAsync(async () =>
        {
            picked = await NasFolderPickerDialog.PickFolderAsync(_hostWindow, _workspace, currentDestination ?? _cachedDefaultDestination);
        });

        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.DownloadRepository.EditDestinationAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, taskId, picked);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.Format("DownloadDestinationUpdatedToast", picked),
                ToastKind.Success);
            await LoadAsync(showLoadingSpinner: false);
            if (_detailsPaneVisible && string.Equals(_activeDetailsTaskId, taskId, StringComparison.Ordinal))
            {
                await LoadTaskDetailsAsync(taskId, showLoading: false);
            }
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private void ToggleDetailsButton_Click(object? sender, RoutedEventArgs e)
    {
        SetDetailsPaneVisible(!_detailsPaneVisible);
        if (_detailsPaneVisible)
        {
            var first = SelectedTaskRows.FirstOrDefault();
            if (first is not null)
            {
                _ = LoadTaskDetailsAsync(first.Id, showLoading: true);
            }
            else
            {
                ClearDetailsPanel();
            }
        }
    }

    private void CloseDetailsButton_Click(object? sender, RoutedEventArgs e) => SetDetailsPaneVisible(false);

    private void SetDetailsPaneVisible(bool visible)
    {
        _detailsPaneVisible = visible;
        ToggleDetailsButton.Classes.Set("active", visible);
        DetailsSplitter.IsVisible = visible;
        DetailsPanel.IsVisible = visible;
        RightWorkspaceGrid.RowDefinitions[2].Height = visible
            ? new GridLength(264, GridUnitType.Pixel)
            : GridLength.Auto;
    }

    private void DetailsTabButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tab })
        {
            return;
        }

        _activeDetailsTab = tab;
        UpdateDetailsTabVisibility();
    }

    private void UpdateDetailsTabVisibility()
    {
        var hasDetails = _activeDetails is not null;
        var isBt = _activeDetails is not null &&
                   DownloadTaskStatusClassifier.IsBitTorrentTask(_activeDetails.Task.TaskType);
        DetailsTabTrackersBtn.IsVisible = !hasDetails || isBt;
        DetailsTabPeersBtn.IsVisible = !hasDetails || isBt;

        if (hasDetails && !isBt && _activeDetailsTab is "Trackers" or "Peers")
        {
            _activeDetailsTab = "Summary";
        }

        DetailsTabSummaryBtn.Classes.Set("active", _activeDetailsTab == "Summary");
        DetailsTabFilesBtn.Classes.Set("active", _activeDetailsTab == "Files");
        DetailsTabTrackersBtn.Classes.Set("active", isBt && _activeDetailsTab == "Trackers");
        DetailsTabPeersBtn.Classes.Set("active", isBt && _activeDetailsTab == "Peers");

        DetailsSummaryScroll.IsVisible = hasDetails && _activeDetailsTab == "Summary";
        DetailsFilesContainer.IsVisible = hasDetails && _activeDetailsTab == "Files";
        DetailsTrackersContainer.IsVisible = hasDetails && isBt && _activeDetailsTab == "Trackers";
        DetailsPeersContainer.IsVisible = hasDetails && isBt && _activeDetailsTab == "Peers";
    }

    private void RefreshDetailsButton_Click(object? sender, RoutedEventArgs e)
    {
        var targetId = _activeDetailsTaskId ?? SelectedTaskRows.FirstOrDefault()?.Id;
        if (!string.IsNullOrEmpty(targetId))
        {
            _ = LoadTaskDetailsAsync(targetId, showLoading: true);
        }
    }

    private async Task LoadTaskDetailsAsync(string taskId, bool showLoading)
    {
        if (_workspace is null || _disposed)
        {
            return;
        }

        _activeDetailsTaskId = taskId;
        if (showLoading)
        {
            DetailsNoSelectionText.IsVisible = false;
            DetailsErrorPanel.IsVisible = false;
            DetailsSummaryScroll.IsVisible = false;
            DetailsFilesContainer.IsVisible = false;
            DetailsTrackersContainer.IsVisible = false;
            DetailsPeersContainer.IsVisible = false;
            DetailsLoadingBar.IsVisible = true;
        }

        try
        {
            var details = await AppRuntimeServices.Current.DownloadRepository.GetTaskDetailsAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, taskId);

            if (!string.Equals(_activeDetailsTaskId, taskId, StringComparison.Ordinal) || _disposed)
            {
                return;
            }

            _activeDetails = details;
            RenderDetails(details);
        }
        catch (Exception ex)
        {
            if (showLoading || _activeDetails is null)
            {
                DetailsErrorText.Text = LocalizationService.Current.GetErrorMessage(ex);
                DetailsErrorPanel.IsVisible = true;
                DetailsNoSelectionText.IsVisible = false;
            }
        }
        finally
        {
            DetailsLoadingBar.IsVisible = false;
        }
    }

    private void RenderDetails(DownloadTaskDetails details)
    {
        var l10n = LocalizationService.Current;
        var task = details.Task;
        var isBt = DownloadTaskStatusClassifier.IsBitTorrentTask(task.TaskType);

        DetailsNoSelectionText.IsVisible = false;
        DetailsErrorPanel.IsVisible = false;
        DetailsHeaderTitle.Text = task.Title;

        DetailsTabFilesBtn.Content = l10n.Format("DownloadDetailsTabFilesCount", details.Files.Count);
        DetailsTabTrackersBtn.Content = l10n.Format("DownloadDetailsTabTrackersCount", details.Trackers.Count);
        DetailsTabPeersBtn.Content = l10n.Format("DownloadDetailsTabPeersCount", details.Peers.Count);

        DetailTrackerHealthRow.IsVisible = isBt;
        DetailRatioRow.IsVisible = isBt;
        DetailSeedElapsedRow.IsVisible = isBt;
        DetailSeedsPeersRow.IsVisible = isBt;

        DetailTitleText.Text = task.Title;
        DetailStatusText.Text = DownloadTaskStatusClassifier.FormatLocalizedStatus(task.Status);
        DetailTypeText.Text = DownloadTaskStatusClassifier.FormatLocalizedTaskType(task.TaskType);
        DetailPriorityText.Text = string.IsNullOrWhiteSpace(details.Priority) ? "—" : LocalizePriority(details.Priority);
        DetailSizeText.Text = task.SizeBytes > 0 ? DisplayFormatters.FormatBytes(task.SizeBytes) : "—";
        DetailProgressText.Text = $"{Math.Round(task.Progress * 100.0):0.#}%";
        DetailTransferredText.Text = l10n.Format(
            "DownloadDetailTransferredValue",
            DisplayFormatters.FormatBytes(task.DownloadedBytes),
            DisplayFormatters.FormatBytes(task.UploadedBytes));
        DetailRatioText.Text = DownloadTaskStatusClassifier.FormatShareRatio(task.DownloadedBytes, task.UploadedBytes);
        DetailSeedElapsedText.Text = details.SeedElapsedSeconds is > 0
            ? DisplayFormatters.FormatDuration(details.SeedElapsedSeconds.Value)
            : "—";

        var hasPeerStats = task.ConnectedSeeders is not null ||
                           task.ConnectedLeechers is not null ||
                           task.ConnectedPeers is not null ||
                           details.Peers.Count > 0;
        if (hasPeerStats)
        {
            var seeds = task.ConnectedSeeders ?? 0;
            var leechers = task.ConnectedLeechers ?? 0;
            var peers = task.ConnectedPeers ?? details.Peers.Count;
            DetailSeedsPeersText.Text = l10n.Format("DownloadDetailSeedsPeersFormat", seeds, leechers, peers);
        }
        else
        {
            DetailSeedsPeersText.Text = "—";
        }

        if (details.Trackers.Count > 0)
        {
            var workingCount = details.Trackers.Count(static tr =>
                tr.Status.Contains("success", StringComparison.OrdinalIgnoreCase) ||
                tr.Status.Contains("working", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tr.Status.Trim(), "ok", StringComparison.OrdinalIgnoreCase));
            DetailTrackerHealthText.Text = l10n.Format("DownloadDetailTrackerHealthValue", workingCount, details.Trackers.Count);
        }
        else
        {
            DetailTrackerHealthText.Text = "—";
        }

        DetailCreatedText.Text = details.CreatedTimeUnix is > 0 ? DisplayFormatters.FormatUnixSeconds(details.CreatedTimeUnix.Value) : "—";
        DetailStartedText.Text = details.StartedTimeUnix is > 0 ? DisplayFormatters.FormatUnixSeconds(details.StartedTimeUnix.Value) : "—";
        DetailCompletedText.Text = details.CompletedTimeUnix is > 0 ? DisplayFormatters.FormatUnixSeconds(details.CompletedTimeUnix.Value) : "—";
        DetailDestinationText.Text = string.IsNullOrWhiteSpace(details.Destination) ? "—" : details.Destination;

        DetailUriRow.IsVisible = !string.IsNullOrWhiteSpace(details.Uri);
        DetailUriText.Text = details.Uri ?? string.Empty;

        var localizedErrorDetail = DownloadTaskStatusClassifier.FormatLocalizedErrorDetail(task.ErrorDetail);
        var showErrorBanner = !string.IsNullOrWhiteSpace(localizedErrorDetail) || DownloadTaskStatusClassifier.IsError(task.Status);
        DetailsErrorGuidanceBanner.IsVisible = showErrorBanner;
        DetailsErrorGuidanceText.Text = !string.IsNullOrWhiteSpace(localizedErrorDetail)
            ? localizedErrorDetail
            : l10n.GetString("DownloadDetailsErrorGuidance");

        // 子文件列表
        _detailFiles.Clear();
        for (var i = 0; i < details.Files.Count; i++)
        {
            var f = details.Files[i];
            var pct = f.SizeBytes > 0 ? Math.Clamp((double)f.DownloadedBytes / f.SizeBytes * 100.0, 0.0, 100.0) : 0.0;
            _detailFiles.Add(new DownloadTaskFileRow(
                FileName: f.FileName,
                FormattedSize: DisplayFormatters.FormatBytes(f.SizeBytes),
                ProgressPercent: pct,
                PercentText: $"{Math.Round(pct):0}%",
                PriorityLabel: LocalizePriority(f.Priority),
                IsAlternateRow: i % 2 == 1));
        }

        DetailsFilesEmptyText.IsVisible = _detailFiles.Count == 0;

        // Trackers 列表（仅展示安全脱敏后的 OriginUrl）
        _detailTrackers.Clear();
        for (var i = 0; i < details.Trackers.Count; i++)
        {
            var tr = details.Trackers[i];
            var peersSummary = l10n.Format(
                "DownloadTrackerSeedsPeers",
                tr.Seeds?.ToString(CultureInfo.InvariantCulture) ?? "—",
                tr.Peers?.ToString(CultureInfo.InvariantCulture) ?? "—");
            _detailTrackers.Add(new DownloadTaskTrackerRow(
                OriginUrl: tr.OriginUrl,
                Status: string.IsNullOrWhiteSpace(tr.Status) ? "—" : tr.Status,
                PeersSummary: peersSummary,
                IsAlternateRow: i % 2 == 1));
        }

        DetailsTrackersEmptyText.IsVisible = _detailTrackers.Count == 0;

        // Peers 列表
        _detailPeers.Clear();
        for (var i = 0; i < details.Peers.Count; i++)
        {
            var pr = details.Peers[i];
            var progressText = pr.Progress.HasValue ? $"{Math.Round(pr.Progress.Value * 100.0):0}%" : "—";
            _detailPeers.Add(new DownloadTaskPeerRow(
                Address: pr.Address,
                Agent: string.IsNullOrWhiteSpace(pr.Agent) ? "—" : pr.Agent,
                ProgressText: progressText,
                DownloadSpeedText: pr.DownloadSpeedBytesPerSec > 0 ? DisplayFormatters.FormatSpeed(pr.DownloadSpeedBytesPerSec) : "—",
                UploadSpeedText: pr.UploadSpeedBytesPerSec > 0 ? DisplayFormatters.FormatSpeed(pr.UploadSpeedBytesPerSec) : "—",
                IsAlternateRow: i % 2 == 1));
        }

        DetailsPeersEmptyText.IsVisible = _detailPeers.Count == 0;
        UpdateDetailsTabVisibility();
    }

    private void ClearDetailsPanel()
    {
        _activeDetails = null;
        _activeDetailsTaskId = null;
        DetailsHeaderTitle.Text = string.Empty;
        DetailsLoadingBar.IsVisible = false;
        DetailsErrorPanel.IsVisible = false;
        DetailsSummaryScroll.IsVisible = false;
        DetailsFilesContainer.IsVisible = false;
        DetailsTrackersContainer.IsVisible = false;
        DetailsPeersContainer.IsVisible = false;
        DetailsNoSelectionText.IsVisible = true;
        UpdateDetailsTabVisibility();
    }

    private async void DetailChangeDestinationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeDetails is null)
        {
            return;
        }

        await EditTaskDestinationAsync(_activeDetails.Task.Id, _activeDetails.Destination);
    }

    private async void DetailCopyUriButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_hostWindow?.Clipboard is not { } clipboard || string.IsNullOrWhiteSpace(_activeDetails?.Uri))
        {
            return;
        }

        await clipboard.SetTextAsync(_activeDetails.Uri);
        AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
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

    private static string LocalizePriority(string? priority)
    {
        var l10n = LocalizationService.Current;
        return (priority ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "high" => l10n.GetString("DownloadPriorityHigh"),
            "low" => l10n.GetString("DownloadPriorityLow"),
            "skip" => l10n.GetString("DownloadPrioritySkip"),
            _ => l10n.GetString("DownloadPriorityNormal"),
        };
    }

    private static string FormatTaskNameSummary(IReadOnlyList<DownloadTaskRow> rows)
    {
        const int maxShown = 5;
        var names = rows.Take(maxShown).Select(static r => $"• {r.Title}").ToList();
        if (rows.Count > maxShown)
        {
            names.Add(LocalizationService.Current.Format("DownloadAndMoreTasks", rows.Count - maxShown));
        }

        return string.Join(Environment.NewLine, names);
    }
}
