using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Transfers;

public sealed class TransferRowItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public TransferTaskItem Task { get; private set; }
    public Guid TaskId => Task.Id;
    public string DisplayName => Task.DisplayName;
    public string RouteDetail { get; private set; } = string.Empty;
    public string StateLabel { get; private set; } = string.Empty;
    public double ProgressPercent => Task.ProgressPercent;
    public string PercentText => $"{Math.Round(Task.ProgressPercent):0}%";
    public string ProgressDetail { get; private set; } = string.Empty;
    public string? ErrorMessage { get; private set; }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public StreamGeometry CategoryIcon { get; private set; } = MacIcons.Parse(MacIcons.Transfer);

    public bool IsRunning => Task.State == TransferTaskState.Running;
    public bool IsPausedOrQueued => Task.State is TransferTaskState.Paused or TransferTaskState.Queued or TransferTaskState.UnknownNeedsReview;
    public bool IsSucceeded => Task.State == TransferTaskState.Succeeded;
    public bool IsFailed => Task.State == TransferTaskState.Failed;
    public bool IsCancelled => Task.State == TransferTaskState.Cancelled;

    public bool CanPause => Task.CanPause;
    public bool CanResume => Task.CanResume;
    public bool CanRetry => Task.CanRetry;
    public bool CanCancel => Task.CanCancel;
    public bool IsTerminal => Task.IsTerminal;
    public string? LocalTargetPath => Task.LocalTargetPath;
    public bool CanShowInExplorer { get; private set; }

    public TransferRowItem(TransferTaskItem task)
    {
        Task = task;
        UpdateFrom(task, notify: false);
    }

    public void UpdateFrom(TransferTaskItem task, bool notify = true)
    {
        Task = task;
        StateLabel = FormatState(task.State);
        ErrorMessage = FormatTransferError(task.ErrorMessage);
        RouteDetail = BuildRouteDetail(task.SourceSummary, task.DestinationSummary);
        ProgressDetail = string.IsNullOrWhiteSpace(task.ProgressSummary) ? StateLabel : task.ProgressSummary;
        CategoryIcon = MacIcons.Parse(task.Category switch
        {
            TransferCategory.Upload => MacIcons.Upload,
            TransferCategory.Download => MacIcons.Download,
            _ => MacIcons.Transfer,
        });
        CanShowInExplorer = !string.IsNullOrWhiteSpace(task.LocalTargetPath) &&
                            (File.Exists(task.LocalTargetPath) || Directory.Exists(task.LocalTargetPath));

        if (notify)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private static string BuildRouteDetail(string source, string dest)
    {
        if (string.IsNullOrWhiteSpace(source)) return dest;
        if (string.IsNullOrWhiteSpace(dest)) return source;
        return $"{source}  →  {dest}";
    }

    private static string? FormatTransferError(string? rawError)
    {
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return null;
        }

        var trimmed = rawError.Trim();
        // 仅允许将已知双语资源键映射为界面文案；原始异常文本或系统路径一律降级为安全通用错误提示。
        return LocalizationService.Current.HasKey(trimmed)
            ? LocalizationService.Current.GetString(trimmed)
            : LocalizationService.Current.GetString("ErrorUnknownRetryable");
    }

    private static string FormatState(TransferTaskState state) => state switch
    {
        TransferTaskState.Queued => LocalizationService.Current.GetString("TransferStateQueued"),
        TransferTaskState.Running => LocalizationService.Current.GetString("TransferStateRunning"),
        TransferTaskState.Paused => LocalizationService.Current.GetString("TransferStatePaused"),
        TransferTaskState.Succeeded => LocalizationService.Current.GetString("TransferStateSucceeded"),
        TransferTaskState.Failed => LocalizationService.Current.GetString("TransferStateFailed"),
        TransferTaskState.Cancelled => LocalizationService.Current.GetString("TransferStateCancelled"),
        TransferTaskState.UnknownNeedsReview => LocalizationService.Current.GetString("TransferStateNeedsReview"),
        _ => LocalizationService.Current.GetString("TransferStateRunning"),
    };
}

public sealed class NasBackgroundTaskRow
{
    public FileBackgroundTaskItem Task { get; }
    public string TaskId => Task.TaskId;
    public string OperationLabel { get; }
    public string PathSummary { get; }
    public double ProgressPercent => Math.Clamp(Task.Progress * 100.0, 0.0, 100.0);
    public string PercentText => $"{Math.Round(ProgressPercent):0}%";
    public bool IsFinished => Task.Finished;
    public bool IsActive => !Task.Finished;
    public bool CanStop => !Task.Finished;
    public string StatusLabel { get; }

    public NasBackgroundTaskRow(FileBackgroundTaskItem task)
    {
        Task = task;
        OperationLabel = FormatOperationLabel(task.Api, task.Method);
        PathSummary = BuildPathSummary(task.Path, task.DestFolderPath);
        StatusLabel = LocalizationService.Current.GetString(task.Finished ? "TransferStateSucceeded" : "TransferStateRunning");
    }

    private static string BuildPathSummary(string? path, string? dest)
    {
        if (!string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(dest))
        {
            return $"{path}  →  {dest}";
        }

        if (!string.IsNullOrWhiteSpace(path)) return path;
        if (!string.IsNullOrWhiteSpace(dest)) return dest;
        return LocalizationService.Current.GetString("TransfersNasTaskGenericTarget");
    }

    private static string FormatOperationLabel(string api, string method)
    {
        var combined = $"{api}.{method}".ToLowerInvariant();
        if (combined.Contains("copymove"))
        {
            return LocalizationService.Current.GetString("TransfersNasOpCopyMove");
        }

        if (combined.Contains("delete"))
        {
            return LocalizationService.Current.GetString("TransfersNasOpDelete");
        }

        if (combined.Contains("compress"))
        {
            return LocalizationService.Current.GetString("TransfersNasOpCompress");
        }

        if (combined.Contains("extract"))
        {
            return LocalizationService.Current.GetString("TransfersNasOpExtract");
        }

        return LocalizationService.Current.GetString("TransfersNasOpGeneric");
    }
}

public sealed partial class TransfersView : UserControl, ISectionNavigable
{
    private Guid _profileId;
    private string _activeSource = "App";
    private string _appFilter = "All";
    private string _nasFilter = "All";
    private bool _nasLoading;
    private string? _nasErrorMessage;

    private readonly ObservableCollection<TransferRowItem> _visibleAppRows = [];
    private readonly ObservableCollection<NasBackgroundTaskRow> _visibleNasRows = [];
    private readonly DispatcherTimer _appRefreshThrottleTimer;
    private bool _appRefreshPending;
    private IReadOnlyList<FileBackgroundTaskItem> _allNasTasks = [];

    /// <summary>
    /// 供 Avalonia XAML 加载器与设计器使用的无参构造函数（彻底消除 AVLN3001）。
    /// </summary>
    public TransfersView()
        : this(AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace?.SavedProfile.Id ?? Guid.Empty)
    {
    }

    public TransfersView(Guid profileId)
    {
        _profileId = profileId;
        InitializeComponent();
        AppTasksListView.ItemsSource = _visibleAppRows;
        NasTasksListView.ItemsSource = _visibleNasRows;

        _appRefreshThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _appRefreshThrottleTimer.Tick += (_, _) =>
        {
            _appRefreshThrottleTimer.Stop();
            if (_appRefreshPending)
            {
                _appRefreshPending = false;
                RefreshAppTasks();
            }
        };

        KeyDown += TransfersView_KeyDown;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void TransfersView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 || (e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            if (_activeSource == "Nas") _ = LoadNasTasksAsync();
            else RefreshAppTasks();
            e.Handled = true;
        }
    }

    public void NavigateToSection(WorkspaceSection section)
    {
        var activeId = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace?.SavedProfile.Id;
        if (activeId is { } id && id != Guid.Empty)
        {
            _profileId = id;
        }

        if (_activeSource == "Nas")
        {
            _ = LoadNasTasksAsync();
        }
        else
        {
            RefreshAppTasks();
        }
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var center = AppRuntimeServices.Current.TransferCenter;
        center.TaskUpdated += OnTaskUpdated;
        center.TaskRemoved += OnTaskRemoved;
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;

        if (_profileId == Guid.Empty)
        {
            _profileId = AppRuntimeServices.Current.SessionCoordinator.ActiveWorkspace?.SavedProfile.Id ?? Guid.Empty;
        }

        RefreshAppTasks();
        if (_activeSource == "Nas")
        {
            _ = LoadNasTasksAsync();
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _appRefreshThrottleTimer.Stop();
        _appRefreshPending = false;
        var center = AppRuntimeServices.Current.TransferCenter;
        center.TaskUpdated -= OnTaskUpdated;
        center.TaskRemoved -= OnTaskRemoved;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private void OnTaskUpdated(object? sender, TransferTaskItem item)
    {
        if (_profileId != Guid.Empty && item.Owner.ProfileId != _profileId)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (item.IsTerminal)
            {
                _appRefreshThrottleTimer.Stop();
                _appRefreshPending = false;
                RefreshAppTasks();
                return;
            }

            _appRefreshPending = true;
            if (!_appRefreshThrottleTimer.IsEnabled)
            {
                _appRefreshThrottleTimer.Start();
            }
        });
    }

    private void OnTaskRemoved(object? sender, Guid taskId) =>
        Dispatcher.UIThread.Post(RefreshAppTasks);

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            RefreshAppTasks();
            RefreshNasTaskView();
        });

    private void SourceTabButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string source })
        {
            return;
        }

        _activeSource = source;
        var isApp = source == "App";
        AppTransfersTabButton.Classes.Set("active", isApp);
        NasTasksTabButton.Classes.Set("active", !isApp);
        AppToolbarActions.IsVisible = isApp;
        NasToolbarActions.IsVisible = !isApp;
        AppFilterBar.IsVisible = isApp;
        NasFilterBar.IsVisible = !isApp;

        if (isApp)
        {
            RefreshAppTasks();
            MotionTransitions.AnimateEnter(AppTasksListView, slideY: 7, durationMs: 170);
        }
        else
        {
            _ = LoadNasTasksAsync();
            MotionTransitions.AnimateEnter(NasTasksListView, slideY: 7, durationMs: 170);
        }
    }

    private void AppFilterChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string filter })
        {
            return;
        }

        _appFilter = filter;
        RefreshAppTasks();
    }

    private void NasFilterChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string filter })
        {
            return;
        }

        _nasFilter = filter;
        RefreshNasTaskView();
    }

    private void ResetFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeSource == "App")
        {
            _appFilter = "All";
            RefreshAppTasks();
        }
        else
        {
            _nasFilter = "All";
            RefreshNasTaskView();
        }
    }

    private void RefreshAppTasks()
    {
        var all = _profileId == Guid.Empty
            ? AppRuntimeServices.Current.TransferCenter.GetAllTasks()
            : AppRuntimeServices.Current.TransferCenter.GetTasksForProfile(_profileId);

        var uploadCount = all.Count(static t => t.Category == TransferCategory.Upload);
        var downloadCount = all.Count(static t => t.Category == TransferCategory.Download);
        var fileOpsCount = all.Count(static t => t.Category == TransferCategory.FileOperation);
        var completedCount = all.Count(static t => t.State == TransferTaskState.Succeeded);
        var failedCount = all.Count(static t => t.State is TransferTaskState.Failed or TransferTaskState.Cancelled);

        var l10n = LocalizationService.Current;
        FilterAllBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterAll"), all.Count);
        FilterUploadBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterUpload"), uploadCount);
        FilterDownloadBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterDownload"), downloadCount);
        FilterFileOpsBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterFileOps"), fileOpsCount);
        FilterCompletedBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterCompleted"), completedCount);
        FilterFailedBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterFailed"), failedCount);

        FilterAllBtn.Classes.Set("active", _appFilter == "All");
        FilterUploadBtn.Classes.Set("active", _appFilter == "Upload");
        FilterDownloadBtn.Classes.Set("active", _appFilter == "Download");
        FilterFileOpsBtn.Classes.Set("active", _appFilter == "FileOperation");
        FilterCompletedBtn.Classes.Set("active", _appFilter == "Completed");
        FilterFailedBtn.Classes.Set("active", _appFilter == "Failed");

        var filtered = all.Where(t => _appFilter switch
        {
            "Upload" => t.Category == TransferCategory.Upload,
            "Download" => t.Category == TransferCategory.Download,
            "FileOperation" => t.Category == TransferCategory.FileOperation,
            "Completed" => t.State == TransferTaskState.Succeeded,
            "Failed" => t.State is TransferTaskState.Failed or TransferTaskState.Cancelled,
            _ => true,
        }).ToArray();

        // 就地差量同步行对象，避免高频进度上报期间 Clear() 导致暂停/取消按钮点空或滚动跳动。
        var desiredIds = filtered.Select(static f => f.Id).ToHashSet();
        for (var i = _visibleAppRows.Count - 1; i >= 0; i--)
        {
            if (!desiredIds.Contains(_visibleAppRows[i].TaskId))
            {
                _visibleAppRows.RemoveAt(i);
            }
        }

        for (var i = 0; i < filtered.Length; i++)
        {
            var task = filtered[i];
            if (i < _visibleAppRows.Count && _visibleAppRows[i].TaskId == task.Id)
            {
                _visibleAppRows[i].UpdateFrom(task);
                continue;
            }

            var existingIdx = -1;
            for (var j = i + 1; j < _visibleAppRows.Count; j++)
            {
                if (_visibleAppRows[j].TaskId == task.Id)
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                var row = _visibleAppRows[existingIdx];
                _visibleAppRows.Move(existingIdx, i);
                row.UpdateFrom(task);
            }
            else
            {
                _visibleAppRows.Insert(i, new TransferRowItem(task));
            }
        }

        ClearCompletedButton.IsEnabled = all.Any(static t =>
            t.State is TransferTaskState.Succeeded or TransferTaskState.Failed or TransferTaskState.Cancelled);

        if (_activeSource == "App")
        {
            UpdateFiveStateVisibility(
                isLoading: false,
                errorMessage: null,
                totalCount: all.Count,
                visibleCount: _visibleAppRows.Count,
                emptyKey: "TransfersEmptyState.Text",
                showAppList: true);
        }
    }

    private async Task LoadNasTasksAsync()
    {
        var workspace = GetTargetWorkspace();
        if (workspace is null)
        {
            _allNasTasks = [];
            _nasErrorMessage = LocalizationService.Current.GetString("ErrorAuthenticationRequired");
            RefreshNasTaskView();
            return;
        }

        _nasLoading = true;
        _nasErrorMessage = null;
        RefreshNasTaskView();

        try
        {
            _allNasTasks = await AppRuntimeServices.Current.FileRepository.ListBackgroundTasksAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session);
        }
        catch (Exception ex)
        {
            _nasErrorMessage = LocalizationService.Current.GetErrorMessage(ex);
        }
        finally
        {
            _nasLoading = false;
            RefreshNasTaskView();
        }
    }

    private void RefreshNasTaskView()
    {
        var activeCount = _allNasTasks.Count(static t => !t.Finished);
        var finishedCount = _allNasTasks.Count(static t => t.Finished);

        var l10n = LocalizationService.Current;
        NasFilterAllBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersFilterAll"), _allNasTasks.Count);
        NasFilterActiveBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersNasFilterActive"), activeCount);
        NasFilterFinishedBtn.Content = l10n.Format("TransfersFilterChipFormat", l10n.GetString("TransfersNasFilterFinished"), finishedCount);

        NasFilterAllBtn.Classes.Set("active", _nasFilter == "All");
        NasFilterActiveBtn.Classes.Set("active", _nasFilter == "Active");
        NasFilterFinishedBtn.Classes.Set("active", _nasFilter == "Finished");

        var filtered = _allNasTasks.Where(t => _nasFilter switch
        {
            "Active" => !t.Finished,
            "Finished" => t.Finished,
            _ => true,
        }).ToArray();

        _visibleNasRows.Clear();
        foreach (var item in filtered)
        {
            _visibleNasRows.Add(new NasBackgroundTaskRow(item));
        }

        ClearFinishedNasTasksButton.IsEnabled = finishedCount > 0 && !_nasLoading;

        if (_activeSource == "Nas")
        {
            UpdateFiveStateVisibility(
                isLoading: _nasLoading,
                errorMessage: _nasErrorMessage,
                totalCount: _allNasTasks.Count,
                visibleCount: _visibleNasRows.Count,
                emptyKey: "TransfersNasEmptyState",
                showAppList: false);
        }
    }

    private void UpdateFiveStateVisibility(
        bool isLoading,
        string? errorMessage,
        int totalCount,
        int visibleCount,
        string emptyKey,
        bool showAppList)
    {
        LoadingPanel.IsVisible = isLoading;
        ErrorPanel.IsVisible = !isLoading && !string.IsNullOrWhiteSpace(errorMessage);
        if (ErrorPanel.IsVisible)
        {
            ErrorStateText.Text = errorMessage;
        }

        EmptyStatePanel.IsVisible = !isLoading && !ErrorPanel.IsVisible && totalCount == 0;
        if (EmptyStatePanel.IsVisible)
        {
            EmptyStateText.Text = LocalizationService.Current.GetString(emptyKey);
        }

        FilteredEmptyPanel.IsVisible = !isLoading && !ErrorPanel.IsVisible && totalCount > 0 && visibleCount == 0;

        var showNormal = !isLoading && !ErrorPanel.IsVisible && visibleCount > 0;
        AppTasksListView.IsVisible = showNormal && showAppList;
        NasTasksListView.IsVisible = showNormal && !showAppList;
    }

    private ConnectedWorkspaceContext? GetTargetWorkspace()
    {
        var coordinator = AppRuntimeServices.Current.SessionCoordinator;
        return (_profileId != Guid.Empty ? coordinator.GetWorkspace(_profileId) : null)
            ?? coordinator.ActiveWorkspace;
    }

    private void ClearCompletedButton_Click(object? sender, RoutedEventArgs e)
    {
        AppRuntimeServices.Current.TransferCenter.ClearCompleted(_profileId == Guid.Empty ? null : _profileId);
        RefreshAppTasks();
    }

    private void RefreshNasTasksButton_Click(object? sender, RoutedEventArgs e) => _ = LoadNasTasksAsync();

    private void PauseTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.Pause(taskId);
    }

    private void PauseTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.Pause(taskId);
    }

    private void ResumeTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.Resume(taskId);
    }

    private void ResumeTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.Resume(taskId);
    }

    private async void RetryTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid taskId }) await AppRuntimeServices.Current.TransferCenter.RetryAsync(taskId);
    }

    private async void RetryTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid taskId }) await AppRuntimeServices.Current.TransferCenter.RetryAsync(taskId);
    }

    private async void CancelTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid taskId }) await ConfirmAndCancelAppTaskAsync(taskId);
    }

    private async void CancelTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid taskId }) await ConfirmAndCancelAppTaskAsync(taskId);
    }

    private async Task ConfirmAndCancelAppTaskAsync(Guid taskId)
    {
        var task = AppRuntimeServices.Current.TransferCenter.GetTask(taskId);
        if (task is null) return;

        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                LocalizationService.Current.GetString("TransfersCancelConfirmTitle"),
                LocalizationService.Current.Format("TransfersCancelConfirmMessage", task.DisplayName),
                LocalizationService.Current.GetString("TransfersCancelConfirmAction"),
                LocalizationService.Current.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed) return;
        }

        AppRuntimeServices.Current.TransferCenter.Cancel(taskId);
    }

    private void ShowInExplorerButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) WindowsNetworkDriveService.RevealFileInExplorer(path);
    }

    private void ShowInExplorerMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path }) WindowsNetworkDriveService.RevealFileInExplorer(path);
    }

    private void RemoveTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.RemoveTask(taskId);
    }

    private void RemoveTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: Guid taskId }) AppRuntimeServices.Current.TransferCenter.RemoveTask(taskId);
    }

    private async void StopNasTaskButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string taskId }) await ConfirmAndStopNasTaskAsync(taskId);
    }

    private async void StopNasTaskMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string taskId }) await ConfirmAndStopNasTaskAsync(taskId);
    }

    private async Task ConfirmAndStopNasTaskAsync(string taskId)
    {
        var workspace = GetTargetWorkspace();
        if (workspace is null || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("TransfersNasStopConfirmTitle"),
            LocalizationService.Current.GetString("TransfersNasStopConfirmMessage"),
            LocalizationService.Current.GetString("TransfersNasStopTaskAction"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.StopOrCleanBackgroundTaskAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                taskId,
                clean: false);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("TransfersNasTaskStoppedToast"),
                ToastKind.Success);
            await LoadNasTasksAsync();
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void ClearFinishedNasTasksButton_Click(object? sender, RoutedEventArgs e)
    {
        var workspace = GetTargetWorkspace();
        if (workspace is null)
        {
            return;
        }

        var finishedIds = _allNasTasks.Where(static t => t.Finished).Select(static t => t.TaskId).ToArray();
        if (finishedIds.Length == 0)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.ClearFinishedBackgroundTasksAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                finishedIds);
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("TransfersNasClearedToast"),
                ToastKind.Success);
            await LoadNasTasksAsync();
        }
        catch (Exception ex)
        {
            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }
}
