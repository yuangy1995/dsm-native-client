using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;

namespace LanStash.App.Features.NasAdmin;

public sealed record PoolRowItem(string Title, string UsageText, double Percent, string Detail);
public sealed record VolumeRowItem(string Title, string UsageText, double Percent);
public sealed record DiskRowItem(NasDiskItem Disk, string Title, string Detail);
public sealed record AnalysisRowItem(string Title, string Subtitle, string MetricText);

public sealed class ExternalDeviceRowItem
{
    public NasExternalStorageDevice Device { get; }
    public string Title { get; }
    public string BusLabel { get; }
    public string Detail { get; }
    public bool HasCapacity => Device.TotalBytes > 0;
    public double UsedPercent => Device.TotalBytes > 0
        ? Math.Clamp((double)Device.UsedBytes / Device.TotalBytes * 100.0, 0, 100)
        : 0;

    public ExternalDeviceRowItem(NasExternalStorageDevice device)
    {
        Device = device;
        var l10n = LocalizationService.Current;
        Title = string.IsNullOrWhiteSpace(device.Title) ? device.DeviceId : device.Title;
        BusLabel = l10n.GetString(device.Bus == NasExternalStorageBus.ESata ? "AdminExternalBusEsata" : "AdminExternalBusUsb");

        var parts = new List<string>();
        var model = $"{device.Vendor} {device.Product}".Trim();
        if (!string.IsNullOrWhiteSpace(model)) parts.Add(model);
        if (!string.IsNullOrWhiteSpace(device.Status)) parts.Add(NasAdminView.LocalizeHealthStatus(device.Status));
        if (device.TotalBytes > 0)
        {
            parts.Add($"{DisplayFormatters.FormatBytes(device.UsedBytes)} / {DisplayFormatters.FormatBytes(device.TotalBytes)}");
        }

        Detail = parts.Count > 0 ? string.Join("  ·  ", parts) : l10n.GetString("AdminUnknownValue");
    }
}

public sealed record ShareAccessRowItem(string Title, string Subtitle, string PermissionLabel)
{
    public bool IsSuccess { get; init; }
    public bool IsWarning { get; init; }
    public bool IsDanger { get; init; }
    public bool IsNeutral { get; init; } = true;
}

public sealed record ProcessRowItem(string Name, string Subtitle, string PrimaryMetric, string SecondaryMetric);

public sealed class LogRowItem
{
    public NasLogEntry Entry { get; }
    public string Description => Entry.Description;
    public string MetaSummary { get; }
    public string LevelLabel { get; }
    public string LevelKey { get; }
    public bool IsError { get; }
    public bool IsWarning { get; }
    public bool IsInfo { get; }

    public LogRowItem(NasLogEntry entry)
    {
        Entry = entry;
        var l10n = LocalizationService.Current;
        var lvl = (entry.Level ?? string.Empty).Trim().ToLowerInvariant();
        if (lvl.Contains("err", StringComparison.Ordinal) || lvl.Contains("crit", StringComparison.Ordinal))
        {
            IsError = true;
            LevelKey = "Error";
            LevelLabel = l10n.GetString("AdminLogLevelError");
        }
        else if (lvl.Contains("warn", StringComparison.Ordinal))
        {
            IsWarning = true;
            LevelKey = "Warning";
            LevelLabel = l10n.GetString("AdminLogLevelWarning");
        }
        else
        {
            IsInfo = true;
            LevelKey = "Info";
            LevelLabel = l10n.GetString("AdminLogLevelInfo");
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Time)) parts.Add(entry.Time);
        if (!string.IsNullOrWhiteSpace(entry.User)) parts.Add(entry.User);
        if (!string.IsNullOrWhiteSpace(entry.LogType)) parts.Add(entry.LogType);
        MetaSummary = string.Join("  ·  ", parts);
    }
}

public sealed record ConnectionRowItem(NasConnectionItem Item, string Title, string Detail, bool IsCurrentUser)
{
    public bool CanKick => !IsCurrentUser && Item.CanBeKicked;

    public string? KickDisabledTooltip => IsCurrentUser
        ? LocalizationService.Current.GetString("AdminConnectionCannotKickCurrentTooltip")
        : !Item.CanBeKicked
            ? LocalizationService.Current.GetString("AdminConnectionCannotKickTooltip")
            : null;
}

/// <summary>
/// NAS 管理全量 21 页控制台视图（概览 + 20 个 Windows 范围管理页面，明确不含 macOS 专属 DSM 在线更新）。
/// 支持 ISectionNavigable、无参构造、2 秒实时性能采样曲线、主动空间分析、全部五态及写操作防连点锁。
/// </summary>
public sealed partial class NasAdminView : UserControl, ISectionNavigable, IDisposable
{
    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;
    private readonly DispatcherTimer _overviewTimer;

    private readonly ObservableCollection<PoolRowItem> _pools = [];
    private readonly ObservableCollection<VolumeRowItem> _volumes = [];
    private readonly ObservableCollection<AnalysisRowItem> _analysisRows = [];
    private readonly ObservableCollection<ExternalDeviceRowItem> _visibleExternalDevices = [];
    private readonly ObservableCollection<ShareAccessRowItem> _visibleShareAccess = [];
    private readonly ObservableCollection<ProcessRowItem> _visibleProcesses = [];
    private readonly ObservableCollection<LogRowItem> _visibleLogs = [];
    private readonly ObservableCollection<ConnectionRowItem> _connections = [];

    private NasSystemOverview? _lastSystemOverview;
    private NasSystemHealthSnapshot? _lastSystemHealth;
    private NasUtilizationSnapshot? _lastUtilization;
    private NasStorageOverview? _lastStorageOverview;
    private IReadOnlyList<NasEthernetInterface> _lastEthernetInterfaces = [];
    private IReadOnlyList<NasProcessItem> _overviewProcesses = [];

    private IReadOnlyList<NasExternalStorageDevice> _allExternalDevices = [];
    private IReadOnlyList<NasShareFolderItem> _allShares = [];
    private IReadOnlyList<NasShareAccessEntry> _allShareAccess = [];
    private IReadOnlyList<NasProcessItem> _allProcesses = [];
    private IReadOnlyList<NasProcessGroupItem> _allProcessGroups = [];
    private IReadOnlyList<NasLogEntry> _allLogs = [];
    private StorageAnalysisReport? _analysisReport;
    private CancellationTokenSource? _analysisCts;

    private NasAdminPane _activePane = NasAdminPane.Overview;
    private string _overviewSubTab = "Dashboard";
    private string _selectedOverviewNic = "total";
    private bool _updatingNicCombo;
    private bool _serialRevealed;
    private bool _infoCenterGeneralLoaded;
    private bool _infoCenterNetworkLoaded;
    private bool _infoCenterServiceLoaded;
    private NasNetworkSettings? _cachedInfoNetworkSettings;
    private NasFileServicesSettings? _cachedInfoFileServices;
    private NasTerminalSettings? _cachedInfoTerminal;
    private NasRemoteAccessSettings? _cachedInfoRemoteAccess;
    private NasSecuritySettings? _cachedInfoSecurity;
    private IReadOnlyList<NasServicePortItem> _cachedInfoServicePorts = [];
    private string _storageSubTab = "Overview";
    private string _analysisSubTab = "Shares";
    private string _externalFilter = "All";
    private string _processMode = "Processes";
    private string _logFilter = "All";

    private bool _isMutating;
    private bool _overviewPolling;
    private bool _disposed;
    private int _loadGeneration;

    /// <summary>供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。</summary>
    public NasAdminView()
    {
        InitializeComponent();
        PoolsList.ItemsSource = _pools;
        VolumesList.ItemsSource = _volumes;
        AnalysisResultsList.ItemsSource = _analysisRows;
        ExternalDevicesList.ItemsSource = _visibleExternalDevices;
        ShareAccessList.ItemsSource = _visibleShareAccess;
        ProcessesList.ItemsSource = _visibleProcesses;
        LogsList.ItemsSource = _visibleLogs;
        ConnectionsList.ItemsSource = _connections;
        TasksList.ItemsSource = _taskRows;
        AccountsList.ItemsSource = _visibleAccountRows;

        _overviewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _overviewTimer.Tick += OnOverviewTimerTick;

        ConfigureOverviewCharts();
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public NasAdminView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
        : this()
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _ = showToast;
        DeviceSubtitleText.Text = workspace.SavedProfile.DisplayName;
        UpdateSectionTabs();
        _ = LoadActivePaneAsync();
    }

    public void NavigateToSection(WorkspaceSection section)
    {
        if (section.Kind != WorkspaceSectionKind.NasSettings) return;

        var target = section.EffectiveNasAdminPane;
        if (_activePane != target)
        {
            _activePane = target;
            UpdateSectionTabs();
            SyncOverviewTimerState();
        }

        _ = LoadActivePaneAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _overviewTimer.Stop();
        _overviewTimer.Tick -= OnOverviewTimerTick;
        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        _analysisCts = null;
        DisposePackageIconResources();
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_disposed) return;
        LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        ConfigureOverviewCharts();
        SyncOverviewTimerState();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _overviewTimer.Stop();
        CancelPackageIconLoads();
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            ConfigureOverviewCharts();
            if (_activePane == NasAdminPane.Overview)
            {
                RenderOverviewBannerAndMetrics();
                if (_overviewSubTab != "Dashboard")
                {
                    RenderActiveInfoCenterSubTab();
                }
            }
            else if (_activePane == NasAdminPane.Storage)
            {
                if (_lastStorageOverview is not null)
                {
                    RenderStorageOverviewAndHardware(_lastStorageOverview);
                }

                if (_storageSubTab == "Analysis")
                {
                    RenderAnalysisSubTab();
                }
            }
            else if (_activePane == NasAdminPane.ExternalStorage)
            {
                ApplyExternalFilters();
            }
            else if (_activePane == NasAdminPane.Processes)
            {
                ApplyProcessFilters();
            }
            else if (_activePane == NasAdminPane.Logs)
            {
                ApplyLogFilters();
            }
            else if (_activePane == NasAdminPane.Packages)
            {
                UpdatePackageTabButtons();
                RenderPackageCards();
            }
            else if (_activePane == NasAdminPane.Accounts)
            {
                ApplyAccountFilters();
            }
        });

    private Window? ResolveHostWindow() => _hostWindow ?? TopLevel.GetTopLevel(this) as Window;

    private static void NotifyUser(string message, ToastKind kind = ToastKind.Info) =>
        AppRuntimeServices.Current.ShowToast(message, kind);

    private void ConfigureOverviewCharts()
    {
        var l10n = LocalizationService.Current;
        CpuMemChart.Configure(
            l10n.GetString("AdminChartCpuMemTitle"),
            l10n.GetString("AdminMetricCpuLabel"),
            l10n.GetString("AdminMetricMemoryLabel"),
            LiveMetricAxisMode.Percentage,
            "LanStashAccentBrush",
            "LanStashSuccessBrush");

        NetworkChart.Configure(
            l10n.GetString("AdminChartNetworkTitle"),
            l10n.GetString("AdminChartNetRxShort"),
            l10n.GetString("AdminChartNetTxShort"),
            LiveMetricAxisMode.SpeedBytesPerSec,
            "LanStashSuccessBrush",
            "LanStashAccentBrush");

        DiskIoChart.Configure(
            l10n.GetString("AdminChartDiskTitle"),
            l10n.GetString("AdminChartDiskReadShort"),
            l10n.GetString("AdminChartDiskWriteShort"),
            LiveMetricAxisMode.SpeedBytesPerSec,
            "LanStashWarningBrush",
            "LanStashAccentBrush");
    }

    private void SyncOverviewTimerState()
    {
        var shouldRun = !_disposed &&
                        _workspace is not null &&
                        _activePane == NasAdminPane.Overview &&
                        LiveRefreshToggle.IsChecked == true &&
                        IsAttachedToVisualTree();
        if (shouldRun)
        {
            if (!_overviewTimer.IsEnabled) _overviewTimer.Start();
        }
        else
        {
            if (_overviewTimer.IsEnabled) _overviewTimer.Stop();
        }
    }

    private bool IsAttachedToVisualTree() => TopLevel.GetTopLevel(this) is not null;

    private void UpdateSectionTabs()
    {
        var activeName = _activePane.ToString();
        foreach (var child in NavStack.Children)
        {
            if (child is Button { Tag: string tag } btn)
            {
                btn.Classes.Set("active", string.Equals(tag, activeName, StringComparison.Ordinal));
            }
        }
    }

    private void HideAllPanels()
    {
        LoadingPanel.IsVisible = false;
        ErrorPanel.IsVisible = false;
        EmptyStatePanel.IsVisible = false;
        EmptyStatePanel.Margin = new Thickness(0);
        FilteredEmptyPanel.IsVisible = false;
        OverviewPanel.IsVisible = false;
        StoragePanel.IsVisible = false;
        ExternalStoragePanel.IsVisible = false;
        PackagesPanel.IsVisible = false;
        TasksPanel.IsVisible = false;
        AccountsPanel.IsVisible = false;
        ShareAccessPanel.IsVisible = false;
        ProcessesPanel.IsVisible = false;
        LogsPanel.IsVisible = false;
        ConnectionsList.IsVisible = false;
        DynamicSettingsScroll.IsVisible = false;
    }

    private void ShowEmpty(string? message = null)
    {
        HideAllPanels();
        EmptyStateText.Text = message ?? LocalizationService.Current.GetString("NasAdminEmptyState");
        EmptyStatePanel.IsVisible = true;
    }

    private async Task LoadActivePaneAsync()
    {
        if (_workspace is null) return;

        var generation = Interlocked.Increment(ref _loadGeneration);
        HideAllPanels();
        LoadingPanel.IsVisible = true;
        RefreshButton.IsEnabled = false;
        SyncOverviewTimerState();

        try
        {
            var repo = AppRuntimeServices.Current.NasAdminRepository;
            var p = _workspace.ActiveConnectionProfile;
            var c = _workspace.Capabilities;
            var s = _workspace.Session;

            switch (_activePane)
            {
                case NasAdminPane.Overview:
                    await LoadOverviewAsync(repo, p, c, s, generation, isTimerTick: false);
                    break;
                case NasAdminPane.Storage:
                    await LoadStorageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.ExternalStorage:
                    _allExternalDevices = await repo.ListExternalStorageDevicesAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    ApplyExternalFilters();
                    break;
                case NasAdminPane.Zram:
                    await LoadZramPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.FileServices:
                    await LoadFileServicesPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Terminal:
                    await LoadTerminalPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Network:
                    await LoadNetworkProxyPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Interfaces:
                    await LoadInterfacesPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Hardware:
                    await LoadHardwarePageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.PowerSchedule:
                    await LoadPowerSchedulePageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.RemoteAccess:
                    await LoadRemoteAccessPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Security:
                    await LoadSecurityPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Region:
                    await LoadRegionTimePageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Ddns:
                    await LoadDdnsPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Packages:
                    await LoadPackagesPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Tasks:
                    await LoadTasksPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Accounts:
                    await LoadAccountsPageAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.ShareAccess:
                    await LoadShareAccessAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Processes:
                    await LoadProcessesAsync(repo, p, c, s, generation);
                    break;
                case NasAdminPane.Logs:
                    _allLogs = await repo.ListLogsAsync(p, c, s, offset: 0, limit: 200);
                    if (generation != _loadGeneration) return;
                    ApplyLogFilters();
                    break;
                case NasAdminPane.Connections:
                    await LoadConnectionsAsync(repo, p, c, s, generation);
                    break;
            }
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
                SyncOverviewTimerState();
            }
        }
    }

    // ---- 1. 总览、信息中心与实时性能 ----

    private async Task LoadOverviewAsync(
        INasAdminRepository repo,
        NasProfile p,
        CapabilitySet c,
        AuthSession s,
        int generation,
        bool isTimerTick)
    {
        if (!isTimerTick)
        {
            _infoCenterGeneralLoaded = false;
            _infoCenterNetworkLoaded = false;
            _infoCenterServiceLoaded = false;
        }

        var infoTask = isTimerTick ? Task.FromResult<NasSystemOverview?>(null) : LoadOverviewInfoSafeAsync(repo, p, c, s);
        var healthTask = isTimerTick ? Task.FromResult<NasSystemHealthSnapshot?>(null) : LoadSystemHealthSafeAsync(repo, p, c, s);
        var storageTask = isTimerTick ? Task.FromResult<NasStorageOverview?>(null) : LoadStorageSafeAsync(repo, p, c, s);
        var nicTask = isTimerTick ? Task.FromResult(_lastEthernetInterfaces) : LoadEthernetSafeAsync(repo, p, c, s);
        var utilTask = repo.GetUtilizationAsync(p, c, s);
        var connsTask = LoadConnectionsSafeAsync(repo, p, c, s);
        var procTask = LoadProcessesSafeAsync(repo, p, c, s);

        await Task.WhenAll(infoTask, healthTask, storageTask, nicTask, utilTask, connsTask, procTask);
        if (!isTimerTick && generation != _loadGeneration) return;

        if (infoTask.Result is { } info)
        {
            _lastSystemOverview = info;
            _infoCenterGeneralLoaded = true;
        }

        if (healthTask.Result is { } health) _lastSystemHealth = health;
        if (storageTask.Result is { } storage) _lastStorageOverview = storage;
        if (!isTimerTick) _lastEthernetInterfaces = nicTask.Result;

        _lastUtilization = utilTask.Result;
        _overviewProcesses = procTask.Result;

        RenderOverviewBannerAndMetrics();
        PushUtilizationChartSamples(_lastUtilization);
        RenderOverviewConnectionsPreview(connsTask.Result);
        RenderOverviewTopProcessesPreview(_overviewProcesses);
        RenderOverviewVolumesPreview(_lastStorageOverview);

        if (!isTimerTick)
        {
            HideAllPanels();
            OverviewPanel.IsVisible = true;
            UpdateOverviewSubTabVisibility();
            if (_overviewSubTab != "Dashboard")
            {
                await EnsureAndRenderInfoCenterSubTabAsync(generation);
            }
        }
    }

    private void RenderOverviewBannerAndMetrics()
    {
        var l10n = LocalizationService.Current;
        if (_lastSystemOverview is { } info)
        {
            DeviceTitleText.Text = !string.IsNullOrWhiteSpace(_lastSystemHealth?.Hostname)
                ? _lastSystemHealth.Hostname
                : (_workspace?.SavedProfile.DisplayName ?? string.Empty);
            ModelBadgeText.Text = string.IsNullOrWhiteSpace(info.Model) ? l10n.GetString("AdminUnknownValue") : info.Model;
            FirmwareText.Text = string.IsNullOrWhiteSpace(info.FirmwareDate)
                ? info.FirmwareVersion
                : $"{info.FirmwareVersion}  ·  {info.FirmwareDate}";

            var ramText = DisplayFormatters.FormatBytes(Math.Max(0, info.RamSizeMb) * 1024L * 1024L);
            var cpuText = FormatCpuSummary(info, l10n);
            HardwareCpuRamText.Text = string.IsNullOrWhiteSpace(cpuText)
                ? l10n.Format("AdminHardwareCpuRamFormat", info.CpuCores, ramText)
                : $"{cpuText}  ·  {ramText}";

            var thermalHigh = info.TemperatureWarning || info.SystemTemperature >= 60;
            var thermalElevated = !thermalHigh && info.SystemTemperature >= 50;
            HardwareTempText.Text = l10n.Format(
                thermalHigh ? "AdminOverviewThermalWarnFormat" : "AdminOverviewThermalNormalFormat",
                info.SystemTemperature);
            ApplyBadgeStyle(HardwareTempBadge, thermalHigh ? "admin-badge-danger" : thermalElevated ? "admin-badge-warning" : "admin-badge-success");

            if (_lastSystemHealth?.FanSpeedMode is >= 1 and <= 3)
            {
                HardwareFanText.Text = l10n.Format("AdminOverviewFanModeFormat", LocalizeFanMode(_lastSystemHealth.FanSpeedMode.Value, l10n));
                HardwareFanBadge.IsVisible = true;
            }
            else
            {
                HardwareFanBadge.IsVisible = false;
            }

            var uptime = !string.IsNullOrWhiteSpace(info.UptimeText)
                ? info.UptimeText
                : (_lastSystemHealth?.Uptime ?? string.Empty);
            HardwareUptimeText.Text = l10n.Format(
                "AdminHardwareUptimeFormat",
                FormatUptimeLocalized(uptime, l10n));
        }

        // 顶部系统健康徽章与警示横幅
        var health = _lastSystemHealth;
        if (health is not null && health.IsSystemCrashed)
        {
            OverviewHealthBadgeText.Text = l10n.GetString("AdminOverviewHealthCritical");
            ApplyBadgeStyle(OverviewHealthBadge, "admin-badge-danger");
            OverviewAlertBannerText.Text = l10n.GetString("AdminOverviewCrashBanner");
            OverviewAlertBanner.IsVisible = true;
        }
        else if (health is not null && health.NeedsReboot)
        {
            OverviewHealthBadgeText.Text = l10n.GetString("AdminOverviewHealthReboot");
            ApplyBadgeStyle(OverviewHealthBadge, "admin-badge-warning");
            OverviewAlertBannerText.Text = l10n.GetString("AdminOverviewRebootBanner");
            OverviewAlertBanner.IsVisible = true;
        }
        else if (health is not null &&
                 (health.ExternalNicIncompatible ||
                  string.Equals(health.HealthType, "warning", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(health.HealthType, "attention", StringComparison.OrdinalIgnoreCase)))
        {
            OverviewHealthBadgeText.Text = l10n.GetString("AdminOverviewHealthWarning");
            ApplyBadgeStyle(OverviewHealthBadge, "admin-badge-warning");
            OverviewAlertBanner.IsVisible = false;
        }
        else
        {
            OverviewHealthBadgeText.Text = l10n.GetString("AdminOverviewHealthHealthy");
            ApplyBadgeStyle(OverviewHealthBadge, "admin-badge-success");
            OverviewAlertBanner.IsVisible = false;
        }

        if (_lastUtilization is { } util)
        {
            KpiCpuText.Text = $"{util.CpuPercent}%";
            CpuBar.Value = util.CpuPercent;
            KpiCpuSubText.Text = l10n.Format("AdminOverviewCpuBreakdownFormat", util.CpuUserPercent, util.CpuSystemPercent, util.CpuOtherPercent);
            KpiCpuLoadAvgText.Text = util.LoadAverage1Min is { } l1 && util.LoadAverage5Min is { } l5 && util.LoadAverage15Min is { } l15
                ? l10n.Format("AdminOverviewLoadAvgFormat", l1, l5, l15)
                : string.Empty;

            KpiMemText.Text = $"{util.MemoryPercent}%";
            MemoryBar.Value = util.MemoryPercent;
            KpiMemSubText.Text = util.MemoryCachedKb is > 0 && util.MemoryAvailableRealKb is >= 0
                ? l10n.Format(
                    "AdminOverviewMemDetailFormat",
                    util.SwapUsagePercent,
                    DisplayFormatters.FormatBytes(util.MemoryCachedKb.Value * 1024L),
                    DisplayFormatters.FormatBytes(util.MemoryAvailableRealKb.Value * 1024L))
                : l10n.Format("AdminOverviewMemSubFormat", util.SwapUsagePercent);

            KpiNetRxLineText.Text = $"↓ {DisplayFormatters.FormatSpeed(util.NetworkRxBytesPerSec)}";
            KpiNetTxLineText.Text = $"↑ {DisplayFormatters.FormatSpeed(util.NetworkTxBytesPerSec)}";
            var primaryNic = _lastEthernetInterfaces.FirstOrDefault(static n => n.SpeedMbps > 0 && !string.IsNullOrWhiteSpace(n.IpAddress))
                ?? _lastEthernetInterfaces.FirstOrDefault(static n => n.SpeedMbps > 0);
            KpiNetSubText.Text = primaryNic is not null
                ? l10n.Format("AdminOverviewNicSpeedFormat", primaryNic.Id, FormatLinkSpeed(primaryNic.SpeedMbps))
                : l10n.GetString("AdminOverviewNicAllOption");

            var readShort = l10n.GetString("AdminChartDiskReadShort");
            var writeShort = l10n.GetString("AdminChartDiskWriteShort");
            KpiDiskReadLineText.Text = $"{readShort} {DisplayFormatters.FormatSpeed(util.DiskReadBytesPerSec)}";
            KpiDiskWriteLineText.Text = $"{writeShort} {DisplayFormatters.FormatSpeed(util.DiskWriteBytesPerSec)}";
            var diskTotalIops = util.DiskReadIops + util.DiskWriteIops;
            KpiDiskSubText.Text = diskTotalIops > 0
                ? l10n.Format("AdminOverviewDiskUtilIopsFormat", util.DiskUtilizationPercent, diskTotalIops)
                : l10n.Format("AdminOverviewDiskUtilFormat", util.DiskUtilizationPercent);

            KpiVolumeReadLineText.Text = $"{readShort} {DisplayFormatters.FormatSpeed(util.SpaceReadBytesPerSec)}";
            KpiVolumeWriteLineText.Text = $"{writeShort} {DisplayFormatters.FormatSpeed(util.SpaceWriteBytesPerSec)}";
            var nfsRead = util.NfsStats.Sum(static n => n.ReadOps);
            var nfsWrite = util.NfsStats.Sum(static n => n.WriteOps);
            if (nfsRead > 0 || nfsWrite > 0)
            {
                KpiVolumeIoSubText.Text = l10n.Format("AdminOverviewNfsIopsFormat", nfsRead, nfsWrite);
            }
            else if (util.SpaceReadIops > 0 || util.SpaceWriteIops > 0)
            {
                KpiVolumeIoSubText.Text = l10n.Format("AdminOverviewVolumeIopsFormat", util.SpaceReadIops, util.SpaceWriteIops);
            }
            else
            {
                KpiVolumeIoSubText.Text = l10n.Format("AdminOverviewVolumeIopsFormat", 0, 0);
            }

            SyncOverviewNicPickerOptions(util.NetworkInterfaces);
        }

        if (_lastStorageOverview is { } storage)
        {
            var totalBytes = storage.Volumes.Sum(static v => Math.Max(0, v.TotalBytes));
            var usedBytes = storage.Volumes.Sum(static v => Math.Max(0, v.UsedBytes));
            var pct = totalBytes > 0 ? Math.Clamp((double)usedBytes / totalBytes * 100.0, 0, 100) : 0;
            KpiStoragePercentText.Text = $"{pct:0.#}%";
            KpiStorageBar.Value = pct;
            KpiStorageUsageText.Text = $"{DisplayFormatters.FormatBytes(usedBytes)} / {DisplayFormatters.FormatBytes(totalBytes)}";
            var statusRaw = string.IsNullOrWhiteSpace(storage.OverallStatus) ? "normal" : storage.OverallStatus;
            KpiStorageBadgeText.Text = LocalizeHealthStatus(statusRaw);
            ApplyBadgeStyle(KpiStorageBadge, ResolveHealthBadgeClass(statusRaw));
        }
    }

    private void SyncOverviewNicPickerOptions(IReadOnlyList<NasNetworkInterfaceThroughput> interfaces)
    {
        var l10n = LocalizationService.Current;
        var desiredKeys = new List<string> { "total" };
        foreach (var nic in interfaces)
        {
            if (!string.Equals(nic.Device, "total", StringComparison.OrdinalIgnoreCase) &&
                !desiredKeys.Contains(nic.Device, StringComparer.OrdinalIgnoreCase))
            {
                desiredKeys.Add(nic.Device);
            }
        }

        var currentOptions = OverviewNetNicCombo.ItemsSource as IReadOnlyList<AdminComboOption>;
        if (currentOptions is not null &&
            currentOptions.Count == desiredKeys.Count &&
            currentOptions.Select(static o => o.Value).SequenceEqual(desiredKeys, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        _updatingNicCombo = true;
        try
        {
            var options = desiredKeys.Select(k => new AdminComboOption(
                k,
                string.Equals(k, "total", StringComparison.OrdinalIgnoreCase)
                    ? l10n.GetString("AdminOverviewNicAllOption")
                    : k)).ToList();
            OverviewNetNicCombo.ItemsSource = options;
            var idx = options.FindIndex(o => string.Equals(o.Value, _selectedOverviewNic, StringComparison.OrdinalIgnoreCase));
            OverviewNetNicCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _updatingNicCombo = false;
        }
    }

    private void PushUtilizationChartSamples(NasUtilizationSnapshot util)
    {
        CpuMemChart.PushSample(util.CpuPercent, util.MemoryPercent);

        var selectedNet = util.NetworkInterfaces.FirstOrDefault(n =>
            string.Equals(n.Device, _selectedOverviewNic, StringComparison.OrdinalIgnoreCase));
        var chartRx = selectedNet?.RxBytesPerSec ?? util.NetworkRxBytesPerSec;
        var chartTx = selectedNet?.TxBytesPerSec ?? util.NetworkTxBytesPerSec;
        NetworkChart.PushSample(chartRx, chartTx);

        DiskIoChart.PushSample(util.DiskReadBytesPerSec, util.DiskWriteBytesPerSec);
    }

    private void RenderOverviewConnectionsPreview(IReadOnlyList<NasConnectionItem> conns)
    {
        var l10n = LocalizationService.Current;
        OverviewConnCountText.Text = l10n.Format("AdminOverviewConnCountFormat", conns.Count);
        OverviewConnPreviewStack.Children.Clear();
        if (conns.Count == 0)
        {
            var empty = new TextBlock { Text = l10n.GetString("AdminOverviewNoActiveConnections"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            OverviewConnPreviewStack.Children.Add(empty);
            return;
        }

        foreach (var conn in conns.Take(5))
        {
            OverviewConnPreviewStack.Children.Add(new TextBlock
            {
                Text = $"{conn.Who}  ·  {conn.Type}  ·  {conn.From}",
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
    }

    private void RenderOverviewTopProcessesPreview(IReadOnlyList<NasProcessItem> procs)
    {
        var l10n = LocalizationService.Current;
        OverviewProcessCountText.Text = procs.Count.ToString();
        OverviewTopProcessesStack.Children.Clear();
        if (procs.Count == 0)
        {
            var empty = new TextBlock { Text = l10n.GetString("AdminOverviewNoProcesses"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            OverviewTopProcessesStack.Children.Add(empty);
            return;
        }

        foreach (var pr in procs.OrderByDescending(static p => p.CpuPercent).ThenByDescending(static p => p.MemoryKb).Take(5))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
            var name = new TextBlock { Text = pr.Command, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            var cpu = new TextBlock { Text = l10n.Format("AdminProcessCpuFormat", pr.CpuPercent), FontSize = 11.5, FontWeight = FontWeight.SemiBold };
            cpu.Classes.Add("admin-text-accent");
            var mem = new TextBlock { Text = DisplayFormatters.FormatBytes(Math.Max(0, pr.MemoryKb) * 1024L), FontSize = 11.5 };
            mem.Classes.Add("mac-muted");
            Grid.SetColumn(name, 0);
            Grid.SetColumn(cpu, 1);
            Grid.SetColumn(mem, 2);
            row.Children.Add(name);
            row.Children.Add(cpu);
            row.Children.Add(mem);
            OverviewTopProcessesStack.Children.Add(row);
        }
    }

    private void RenderOverviewVolumesPreview(NasStorageOverview? storage)
    {
        var l10n = LocalizationService.Current;
        OverviewVolumesPreviewStack.Children.Clear();
        if (storage is null || storage.Volumes.Count == 0)
        {
            OverviewVolumesCountText.Text = "0";
            var empty = new TextBlock { Text = l10n.GetString("NasAdminEmptyState"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            OverviewVolumesPreviewStack.Children.Add(empty);
            return;
        }

        OverviewVolumesCountText.Text = storage.Volumes.Count.ToString();
        foreach (var v in storage.Volumes.Take(4))
        {
            var pct = v.TotalBytes > 0 ? Math.Clamp((double)v.UsedBytes / v.TotalBytes * 100.0, 0, 100) : 0;
            var free = Math.Max(0, v.AvailableBytes > 0 ? v.AvailableBytes : v.TotalBytes - v.UsedBytes);
            var label = !string.IsNullOrWhiteSpace(v.MountPath) ? v.MountPath : v.Id;
            if (!string.IsNullOrWhiteSpace(v.FileSystem))
            {
                label = $"{label} ({v.FileSystem})";
            }

            var row = new StackPanel { Spacing = 3 };
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            var title = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            var usage = new TextBlock
            {
                Text = $"{DisplayFormatters.FormatBytes(v.UsedBytes)} / {DisplayFormatters.FormatBytes(v.TotalBytes)} · {l10n.Format("AdminStorageFreeSpaceFormat", DisplayFormatters.FormatBytes(free))}",
                FontSize = 11.5,
            };
            usage.Classes.Add("mac-muted");
            Grid.SetColumn(title, 0);
            Grid.SetColumn(usage, 1);
            top.Children.Add(title);
            top.Children.Add(usage);
            row.Children.Add(top);
            row.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 5, MinWidth = 0 });
            OverviewVolumesPreviewStack.Children.Add(row);
        }
    }

    private void OverviewNetNicCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingNicCombo) return;
        if (OverviewNetNicCombo.SelectedItem is AdminComboOption opt &&
            !string.Equals(_selectedOverviewNic, opt.Value, StringComparison.OrdinalIgnoreCase))
        {
            _selectedOverviewNic = opt.Value;
            NetworkChart.ClearSamples();
            if (_lastUtilization is not null)
            {
                PushUtilizationChartSamples(_lastUtilization);
            }
        }
    }

    private void OverviewSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        if (_overviewSubTab == tag) return;
        _overviewSubTab = tag;
        UpdateOverviewSubTabVisibility();
        if (_overviewSubTab != "Dashboard")
        {
            _ = EnsureAndRenderInfoCenterSubTabAsync(_loadGeneration);
        }
    }

    private void UpdateOverviewSubTabVisibility()
    {
        OverviewSubTabDashboardBtn.Classes.Set("active", _overviewSubTab == "Dashboard");
        OverviewSubTabGeneralBtn.Classes.Set("active", _overviewSubTab == "General");
        OverviewSubTabNetworkBtn.Classes.Set("active", _overviewSubTab == "Network");
        OverviewSubTabServiceBtn.Classes.Set("active", _overviewSubTab == "Service");
        OverviewSubTabStorageBtn.Classes.Set("active", _overviewSubTab == "Storage");

        OverviewDashboardSubPanel.IsVisible = _overviewSubTab == "Dashboard";
        OverviewInfoCenterHost.IsVisible = _overviewSubTab != "Dashboard";
        MotionTransitions.AnimateEnter(
            _overviewSubTab == "Dashboard" ? OverviewDashboardSubPanel : OverviewInfoCenterHost,
            slideY: 7,
            durationMs: 170);
    }

    private async Task EnsureAndRenderInfoCenterSubTabAsync(int generation)
    {
        if (_workspace is null) return;
        var repo = AppRuntimeServices.Current.NasAdminRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        try
        {
            if (_overviewSubTab == "General" && !_infoCenterGeneralLoaded)
            {
                _lastSystemOverview = await LoadOverviewInfoSafeAsync(repo, p, c, s);
                _infoCenterGeneralLoaded = true;
            }
            else if (_overviewSubTab == "Network" && !_infoCenterNetworkLoaded)
            {
                try { _cachedInfoNetworkSettings = await repo.GetNetworkSettingsAsync(p, c, s); } catch { }
                _lastEthernetInterfaces = await LoadEthernetSafeAsync(repo, p, c, s);
                _infoCenterNetworkLoaded = true;
            }
            else if (_overviewSubTab == "Service" && !_infoCenterServiceLoaded)
            {
                try { _cachedInfoFileServices = await repo.GetFileServicesSettingsAsync(p, c, s); } catch { }
                try { _cachedInfoTerminal = await repo.GetTerminalSettingsAsync(p, c, s); } catch { }
                try { _cachedInfoRemoteAccess = await repo.GetRemoteAccessSettingsAsync(p, c, s); } catch { }
                try { _cachedInfoSecurity = await repo.GetSecuritySettingsAsync(p, c, s); } catch { }
                _cachedInfoServicePorts = await repo.ListServicePortsAsync(p, c, s);
                _infoCenterServiceLoaded = true;
            }
        }
        catch
        {
            // 信息中心单项降级不影响其他字段展示。
        }

        if (generation != _loadGeneration || _activePane != NasAdminPane.Overview) return;
        RenderActiveInfoCenterSubTab();
    }

    private void RenderActiveInfoCenterSubTab()
    {
        OverviewInfoCenterHost.Children.Clear();
        switch (_overviewSubTab)
        {
            case "General":
                RenderInfoCenterGeneral();
                break;
            case "Network":
                RenderInfoCenterNetwork();
                break;
            case "Service":
                RenderInfoCenterService();
                break;
            case "Storage":
                RenderInfoCenterStorage();
                break;
        }
    }

    private void RenderInfoCenterGeneral()
    {
        var l10n = LocalizationService.Current;
        var info = _lastSystemOverview;
        if (info is null)
        {
            OverviewInfoCenterHost.Children.Add(WrapInCard(new TextBlock { Text = l10n.GetString("NasAdminEmptyState") }));
            return;
        }

        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInfoGeneralHardwareSection"));
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldModel"), string.IsNullOrWhiteSpace(info.Model) ? l10n.GetString("AdminUnknownValue") : info.Model);

        // 序列号默认脱敏，点击可显示或复制（严禁写入日志）。
        if (!string.IsNullOrWhiteSpace(info.SerialNumber))
        {
            var serialActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var eyeBtn = new Button
            {
                Classes = { "mac-icon-btn" },
                Content = new PathIcon { Width = 14, Height = 14, Data = MacIcons.Parse(MacIcons.Eye) },
            };
            ToolTip.SetTip(eyeBtn, l10n.GetString("AdminInfoRevealSerialTooltip"));
            AutomationProperties.SetName(eyeBtn, l10n.GetString("AdminInfoRevealSerialTooltip"));
            AutomationProperties.SetAutomationId(eyeBtn, "AdminInfoRevealSerialBtn");

            var copyBtn = new Button
            {
                Classes = { "mac-icon-btn" },
                Content = new PathIcon { Width = 14, Height = 14, Data = MacIcons.Parse(MacIcons.Copy) },
            };
            ToolTip.SetTip(copyBtn, l10n.GetString("AdminInfoCopySerialTooltip"));
            AutomationProperties.SetName(copyBtn, l10n.GetString("AdminInfoCopySerialTooltip"));
            AutomationProperties.SetAutomationId(copyBtn, "AdminInfoCopySerialBtn");
            var capturedSerial = info.SerialNumber;
            copyBtn.Click += async (_, _) => await CopyTextToClipboardAsync(capturedSerial);

            serialActions.Children.Add(eyeBtn);
            serialActions.Children.Add(copyBtn);

            var valText = SettingsFormBuilder.AddKvRow(
                rows,
                l10n.GetString("AdminInfoFieldSerial"),
                _serialRevealed ? info.SerialNumber : "••••••••••••",
                serialActions);

            eyeBtn.Click += (_, _) =>
            {
                _serialRevealed = !_serialRevealed;
                valText.Text = _serialRevealed ? info.SerialNumber : "••••••••••••";
            };
        }

        var cpuFull = FormatCpuSummary(info, l10n);
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldCpu"), string.IsNullOrWhiteSpace(cpuFull) ? l10n.GetString("AdminUnknownValue") : cpuFull);
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldMemory"), DisplayFormatters.FormatBytes(Math.Max(0, info.RamSizeMb) * 1024L * 1024L));
        SettingsFormBuilder.AddKvRow(
            rows,
            l10n.GetString("AdminInfoFieldThermal"),
            l10n.Format(info.TemperatureWarning || info.SystemTemperature >= 60 ? "AdminOverviewThermalWarnFormat" : "AdminOverviewThermalNormalFormat", info.SystemTemperature));
        if (_lastSystemHealth?.FanSpeedMode is >= 1 and <= 3)
        {
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminHardwareFanSpeedLabel"), LocalizeFanMode(_lastSystemHealth.FanSpeedMode.Value, l10n));
        }

        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldDsmVersion"), string.IsNullOrWhiteSpace(info.FirmwareVersion) ? l10n.GetString("AdminUnknownValue") : info.FirmwareVersion);
        if (!string.IsNullOrWhiteSpace(info.FirmwareDate))
        {
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldFirmwareDate"), info.FirmwareDate);
        }

        if (!string.IsNullOrWhiteSpace(info.SystemTime))
        {
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldSystemTime"), NasTimeFormatRules.FormatDsmDateTime(info.SystemTime));
        }

        var tz = !string.IsNullOrWhiteSpace(info.TimeZoneDescription) ? info.TimeZoneDescription : info.TimeZone;
        if (!string.IsNullOrWhiteSpace(tz))
        {
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldTimezone"), tz);
        }

        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInfoFieldUptime"), FormatUptimeLocalized(info.UptimeText, l10n));
        // usb_dev / sata_dev 为外接 USB / eSATA 设备计数，与内部硬盘槽位严格区分。
        SettingsFormBuilder.AddKvRow(
            rows,
            l10n.GetString("AdminInfoFieldExternalDevices"),
            l10n.Format("AdminInfoExternalDevicesSummaryFormat", info.UsbDevices.Count, info.SataDevices.Count));

        SettingsFormBuilder.FinalizeRows(rows);
        OverviewInfoCenterHost.Children.Add(card);
    }

    private void RenderInfoCenterNetwork()
    {
        var l10n = LocalizationService.Current;
        if (_cachedInfoNetworkSettings is { } net)
        {
            var (netCard, netRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInfoNetworkSummarySection"));
            SettingsFormBuilder.AddKvRow(netRows, l10n.GetString("AdminInfoFieldServerName"), string.IsNullOrWhiteSpace(net.ServerName) ? "—" : net.ServerName);
            SettingsFormBuilder.AddKvRow(netRows, l10n.GetString("AdminInfoFieldGateway"), string.IsNullOrWhiteSpace(net.Gateway) ? "—" : net.Gateway);
            var dnsList = string.Join(", ", new[] { net.DnsPrimary, net.DnsSecondary }.Where(static d => !string.IsNullOrWhiteSpace(d)));
            SettingsFormBuilder.AddKvRow(netRows, l10n.GetString("AdminInfoFieldDns"), string.IsNullOrWhiteSpace(dnsList) ? "—" : dnsList);
            var proxyVal = net.ProxyEnabled
                ? $"{net.HttpProxyHost}:{net.HttpProxyPort}"
                : l10n.GetString("AdminStatusDisabled");
            SettingsFormBuilder.AddKvRow(netRows, l10n.GetString("AdminInfoFieldProxy"), proxyVal);
            SettingsFormBuilder.FinalizeRows(netRows);
            OverviewInfoCenterHost.Children.Add(netCard);
        }

        if (_lastEthernetInterfaces.Count == 0)
        {
            var (emptyCard, emptyRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInfoNetworkInterfacesSection"));
            var empty = new TextBlock { Text = l10n.GetString("NasAdminEmptyState"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            var row = new Border { Child = empty, HorizontalAlignment = HorizontalAlignment.Stretch };
            row.Classes.Add("mac-settings-row");
            emptyRows.Children.Add(row);
            SettingsFormBuilder.FinalizeRows(emptyRows);
            OverviewInfoCenterHost.Children.Add(emptyCard);
            return;
        }

        foreach (var iface in _lastEthernetInterfaces)
        {
            var badges = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            badges.Children.Add(CreateStatusBadge(LocalizeHealthStatus(iface.Status), ResolveHealthBadgeClass(iface.Status)));
            if (iface.IsDefaultGateway == true)
            {
                badges.Children.Add(CreateStatusBadge(l10n.GetString("AdminInfoIfaceDefaultGwBadge"), "admin-badge-accent"));
            }

            if (iface.VlanEnabled == true && iface.VlanId is > 0)
            {
                badges.Children.Add(CreateStatusBadge(l10n.Format("AdminInfoIfaceVlanFormat", iface.VlanId.Value), "admin-badge-neutral"));
            }

            var (ifaceCard, ifaceRows) = SettingsFormBuilder.CreateSectionCard(iface.Id, headerAccessory: badges);
            var ipMask = string.IsNullOrWhiteSpace(iface.IpAddress)
                ? "—"
                : string.IsNullOrWhiteSpace(iface.SubnetMask) ? iface.IpAddress : $"{iface.IpAddress} / {iface.SubnetMask}";
            SettingsFormBuilder.AddKvRow(ifaceRows, l10n.GetString("AdminInfoIfaceIpMask"), ipMask);
            SettingsFormBuilder.AddKvRow(ifaceRows, l10n.GetString("AdminInfoIfaceMac"), string.IsNullOrWhiteSpace(iface.MacAddress) ? "—" : iface.MacAddress);

            var speedText = iface.SpeedMbps > 0 ? FormatLinkSpeed(iface.SpeedMbps) : "—";
            var mtuText = iface.Mtu is > 0 ? $"MTU {iface.Mtu.Value}" : string.Empty;
            SettingsFormBuilder.AddKvRow(ifaceRows, l10n.GetString("AdminInfoIfaceSpeedMtu"), string.IsNullOrEmpty(mtuText) ? speedText : $"{speedText}  ·  {mtuText}");
            SettingsFormBuilder.AddKvRow(ifaceRows, l10n.GetString("AdminInfoIfaceMode"), l10n.GetString(iface.DhcpEnabled ? "AdminInfoIfaceDhcp" : "AdminInfoIfaceStatic"));
            SettingsFormBuilder.FinalizeRows(ifaceRows);
            OverviewInfoCenterHost.Children.Add(ifaceCard);
        }
    }

    private void RenderInfoCenterService()
    {
        var l10n = LocalizationService.Current;
        var (matrixCard, matrixRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInfoServiceStatusSection"));

        void AddServiceRow(string labelKey, bool? enabled, string? extra = null)
        {
            if (enabled is null && string.IsNullOrWhiteSpace(extra)) return;
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrWhiteSpace(extra))
            {
                var exTxt = new TextBlock { Text = extra, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                exTxt.Classes.Add("mac-muted");
                right.Children.Add(exTxt);
            }

            if (enabled is { } flag)
            {
                right.Children.Add(CreateStatusBadge(
                    l10n.GetString(flag ? "AdminStatusEnabled" : "AdminStatusDisabled"),
                    flag ? "admin-badge-success" : "admin-badge-neutral"));
            }

            SettingsFormBuilder.AddCustomRow(matrixRows, l10n.GetString(labelKey), right);
        }

        if (_cachedInfoFileServices is { } fs)
        {
            AddServiceRow("AdminInfoServiceSmb", fs.SmbEnabled, fs.SmbWorkgroup);
            AddServiceRow("AdminInfoServiceNfs", fs.NfsEnabled);
            var ftpOn = fs.FtpEnabled == true || fs.FtpsEnabled == true;
            if (fs.FtpEnabled is not null || fs.FtpsEnabled is not null)
            {
                AddServiceRow("AdminInfoServiceFtp", ftpOn, fs.FtpPort is > 0 ? l10n.Format("AdminInfoPortFormat", fs.FtpPort.Value) : null);
            }

            AddServiceRow("AdminInfoServiceSftp", fs.SftpEnabled, fs.SftpPort is > 0 ? l10n.Format("AdminInfoPortFormat", fs.SftpPort.Value) : null);
            AddServiceRow("AdminInfoServiceBonjour", fs.BonjourEnabled, fs.TimeMachineEnabled == true ? l10n.GetString("AdminInfoTimeMachineLabel") : null);
            if (fs.DsmHttpPort is > 0 || fs.DsmHttpsPort is > 0)
            {
                AddServiceRow("AdminInfoServiceDsmPorts", null, l10n.Format("AdminInfoDsmPortsFormat", fs.DsmHttpPort?.ToString() ?? "—", fs.DsmHttpsPort?.ToString() ?? "—"));
            }
        }

        if (_cachedInfoTerminal is { } term)
        {
            AddServiceRow("AdminInfoServiceSsh", term.SshEnabled, term.SshPort > 0 ? l10n.Format("AdminInfoPortFormat", term.SshPort) : null);
            AddServiceRow("AdminInfoServiceTelnet", term.TelnetEnabled);
        }

        if (_cachedInfoRemoteAccess is { } ra)
        {
            AddServiceRow("AdminInfoServiceQuickConnect", ra.QuickConnectEnabled, ra.QuickConnectId);
        }

        if (_cachedInfoSecurity is { } sec)
        {
            AddServiceRow("AdminInfoServiceFirewall", sec.FirewallEnabled, sec.FirewallProfileName);
            AddServiceRow("AdminInfoServiceAutoBlock", sec.AutoBlockEnabled);
            if (sec.DosAdapters.Count > 0)
            {
                AddServiceRow("AdminInfoServiceDos", sec.DosAdapters.Any(static a => a.Enabled));
            }
        }

        SettingsFormBuilder.FinalizeRows(matrixRows);
        OverviewInfoCenterHost.Children.Add(matrixCard);

        var (portsCard, portsRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInfoServicePortsSection"));
        if (_cachedInfoServicePorts.Count == 0)
        {
            var empty = new TextBlock { Text = l10n.GetString("AdminInfoServicePortsEmpty"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            var row = new Border { Child = empty, HorizontalAlignment = HorizontalAlignment.Stretch };
            row.Classes.Add("mac-settings-row");
            portsRows.Children.Add(row);
        }
        else
        {
            foreach (var port in _cachedInfoServicePorts)
            {
                var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                if (!string.IsNullOrWhiteSpace(port.Protocol))
                {
                    right.Children.Add(CreateStatusBadge(port.Protocol.ToUpperInvariant(), "admin-badge-neutral"));
                }

                var portText = string.IsNullOrWhiteSpace(port.Ports) ? "—" : port.Ports;
                var pVal = new TextBlock { Text = portText, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                pVal.Classes.Add(string.IsNullOrWhiteSpace(port.Ports) ? "mac-muted" : "admin-text-accent");
                right.Children.Add(pVal);

                SettingsFormBuilder.AddCustomRow(portsRows, port.DisplayName, right);
            }
        }

        SettingsFormBuilder.FinalizeRows(portsRows);
        OverviewInfoCenterHost.Children.Add(portsCard);
    }

    private void RenderInfoCenterStorage()
    {
        var l10n = LocalizationService.Current;
        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminOverviewTabStorage"));
        if (_lastStorageOverview is not { } storage)
        {
            var empty = new TextBlock { Text = l10n.GetString("NasAdminEmptyState"), FontSize = 12 };
            empty.Classes.Add("mac-muted");
            var row = new Border { Child = empty, HorizontalAlignment = HorizontalAlignment.Stretch };
            row.Classes.Add("mac-settings-row");
            rows.Children.Add(row);
            SettingsFormBuilder.FinalizeRows(rows);
            OverviewInfoCenterHost.Children.Add(card);
            return;
        }

        var totalBytes = storage.Volumes.Sum(static v => Math.Max(0, v.TotalBytes));
        var usedBytes = storage.Volumes.Sum(static v => Math.Max(0, v.UsedBytes));
        var pct = totalBytes > 0 ? Math.Clamp((double)usedBytes / totalBytes * 100.0, 0, 100) : 0;

        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminStorageHealthBannerTitle"), LocalizeHealthStatus(string.IsNullOrWhiteSpace(storage.OverallStatus) ? "normal" : storage.OverallStatus));
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminStorageTotalCapacityTitle"), l10n.Format("AdminStorageUsageFormat", DisplayFormatters.FormatBytes(usedBytes), DisplayFormatters.FormatBytes(totalBytes), pct));
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminStoragePoolsSection"), storage.StoragePools.Count.ToString());
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminStorageVolumesSection"), storage.Volumes.Count.ToString());
        var driveSummary = storage.BayNumber is > 0
            ? l10n.Format("AdminStorageBayOccupancyFormat", storage.Disks.Count, storage.BayNumber.Value)
            : l10n.Format("AdminStorageDriveCountFormat", storage.Disks.Count);
        SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminStorageDisksSection"), driveSummary);
        SettingsFormBuilder.FinalizeRows(rows);

        var openBtn = new Button { Content = l10n.GetString("AdminOverviewOpenStorageButton") };
        openBtn.Classes.Add("mac-primary");
        openBtn.Click += JumpToStorage_Click;

        OverviewInfoCenterHost.Children.Add(card);
        OverviewInfoCenterHost.Children.Add(SettingsFormBuilder.CreateActionBar(openBtn));
    }

    private static string FormatCpuSummary(NasSystemOverview info, LocalizationService l10n)
    {
        var model = string.Join(" ", new[] { info.CpuVendor, info.CpuFamily, info.CpuSeries }.Where(static s => !string.IsNullOrWhiteSpace(s))).Trim();
        if (string.IsNullOrWhiteSpace(model))
        {
            return string.Empty;
        }

        if (info.CpuClockSpeedMhz > 0)
        {
            return l10n.Format("AdminInfoCpuSpecFormat", model, info.CpuCores, info.CpuClockSpeedMhz / 1000.0);
        }

        return l10n.Format("AdminInfoCpuCoresOnlyFormat", model, info.CpuCores);
    }

    private static string LocalizeFanMode(int mode, LocalizationService l10n) =>
        mode switch
        {
            1 => l10n.GetString("AdminHardwareFanFull"),
            2 => l10n.GetString("AdminHardwareFanCool"),
            3 => l10n.GetString("AdminHardwareFanQuiet"),
            _ => l10n.GetString("AdminUnknownValue"),
        };

    private static string FormatLinkSpeed(long speedMbps) =>
        speedMbps >= 1000 && speedMbps % 1000 == 0
            ? $"{speedMbps / 1000} Gbps"
            : speedMbps >= 1000
                ? $"{speedMbps / 1000.0:0.#} Gbps"
                : $"{speedMbps} Mbps";

    private static async Task<NasSystemOverview?> LoadOverviewInfoSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s) =>
        await repo.GetSystemOverviewAsync(p, c, s);

    private static async Task<NasSystemHealthSnapshot?> LoadSystemHealthSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        try { return await repo.GetSystemHealthAsync(p, c, s); } catch { return null; }
    }

    private static async Task<NasStorageOverview?> LoadStorageSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        try { return await repo.GetStorageOverviewAsync(p, c, s); } catch { return null; }
    }

    private static async Task<IReadOnlyList<NasEthernetInterface>> LoadEthernetSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        try { return await repo.ListEthernetInterfacesAsync(p, c, s); } catch { return []; }
    }

    private static async Task<IReadOnlyList<NasProcessItem>> LoadProcessesSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        try { return await repo.ListProcessesAsync(p, c, s); } catch { return []; }
    }

    private static async Task<IReadOnlyList<NasConnectionItem>> LoadConnectionsSafeAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        try { return await repo.ListConnectionsAsync(p, c, s); } catch { return []; }
    }

    private async void OnOverviewTimerTick(object? sender, EventArgs e)
    {
        if (_overviewPolling || _disposed || _workspace is null || _activePane != NasAdminPane.Overview) return;
        _overviewPolling = true;
        try
        {
            var repo = AppRuntimeServices.Current.NasAdminRepository;
            await LoadOverviewAsync(
                repo,
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _loadGeneration,
                isTimerTick: true);
        }
        catch
        {
            // 自动刷新单次失败静默跳过，避免在后台刷屏打扰用户。
        }
        finally
        {
            _overviewPolling = false;
        }
    }

    private void LiveRefreshToggle_IsCheckedChanged(object? sender, RoutedEventArgs e) => SyncOverviewTimerState();

    private void JumpToConnections_Click(object? sender, RoutedEventArgs e)
    {
        _activePane = NasAdminPane.Connections;
        UpdateSectionTabs();
        _ = LoadActivePaneAsync();
    }

    private void JumpToProcesses_Click(object? sender, RoutedEventArgs e)
    {
        _activePane = NasAdminPane.Processes;
        UpdateSectionTabs();
        _ = LoadActivePaneAsync();
    }

    private void JumpToStorage_Click(object? sender, RoutedEventArgs e)
    {
        _activePane = NasAdminPane.Storage;
        UpdateSectionTabs();
        _ = LoadActivePaneAsync();
    }

    private void RebootButton_Click(object? sender, RoutedEventArgs e) => _ = ConfirmPowerActionAsync(reboot: true);
    private void ShutdownButton_Click(object? sender, RoutedEventArgs e) => _ = ConfirmPowerActionAsync(reboot: false);

    private async Task ConfirmPowerActionAsync(bool reboot)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var title = l10n.GetString(reboot ? "NasAdminRebootConfirmTitle" : "NasAdminShutdownConfirmTitle");
        var message = l10n.Format(reboot ? "NasAdminRebootConfirmMessage" : "NasAdminShutdownConfirmMessage", _workspace.SavedProfile.DisplayName);
        var actionLabel = l10n.GetString(reboot ? "NasAdminRebootButton.Content" : "NasAdminShutdownButton.Content");

        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner, title, message, actionLabel, l10n.GetString("ActionCancel"), isDestructive: true);
        if (!confirmed) return;

        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.TriggerPowerActionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, reboot),
            reboot ? "NasAdminRebootAccepted" : "NasAdminShutdownAccepted",
            reloadAfter: false);
    }

    // ---- 2. 存储管理（高密度总览 / 主动空间分析 / 硬件与 SMART） ----

    private async Task LoadStorageAsync(
        INasAdminRepository repo,
        NasProfile p,
        CapabilitySet c,
        AuthSession s,
        int generation)
    {
        var storage = await repo.GetStorageOverviewAsync(p, c, s);
        if (generation != _loadGeneration) return;

        _lastStorageOverview = storage;
        RenderStorageOverviewAndHardware(storage);

        HideAllPanels();
        StoragePanel.IsVisible = true;
        UpdateStorageSubTabVisibility();
    }

    private void RenderStorageOverviewAndHardware(NasStorageOverview storage)
    {
        var l10n = LocalizationService.Current;
        var totalBytes = storage.Volumes.Sum(static v => Math.Max(0, v.TotalBytes));
        var usedBytes = storage.Volumes.Sum(static v => Math.Max(0, v.UsedBytes));
        var totalPct = totalBytes > 0 ? Math.Clamp((double)usedBytes / totalBytes * 100.0, 0, 100) : 0;

        var healthRaw = string.IsNullOrWhiteSpace(storage.OverallStatus) ? "normal" : storage.OverallStatus;
        StorageHealthBadgeText.Text = LocalizeHealthStatus(healthRaw);
        ApplyBadgeStyle(StorageHealthBadge, ResolveHealthBadgeClass(healthRaw));
        StorageBayOccupancyText.Text = storage.BayNumber is > 0
            ? l10n.Format("AdminStorageBayOccupancyFormat", storage.Disks.Count, storage.BayNumber.Value)
            : l10n.Format("AdminStorageDriveCountFormat", storage.Disks.Count);

        StorageTotalBar.Value = totalPct;
        StorageTotalUsageText.Text = l10n.Format(
            "AdminStorageUsageFormat",
            DisplayFormatters.FormatBytes(usedBytes),
            DisplayFormatters.FormatBytes(totalBytes),
            totalPct);
        StoragePoolsKpiText.Text = storage.StoragePools.Count.ToString();
        StorageVolumesKpiText.Text = storage.Volumes.Count.ToString();
        StorageDisksKpiText.Text = storage.Disks.Count.ToString();

        // 丢失 / 待装配存储池警示横幅
        if (storage.MissingPoolIds.Count > 0)
        {
            StoragePoolAlertText.Text = l10n.Format("AdminStorageMissingPoolsWarning", storage.MissingPoolIds.Count);
            StoragePoolAlertBanner.IsVisible = true;
        }
        else if (storage.DetectedPoolIds.Count > 0)
        {
            StoragePoolAlertText.Text = l10n.Format("AdminStorageDetectedPoolsNotice", storage.DetectedPoolIds.Count);
            StoragePoolAlertBanner.IsVisible = true;
        }
        else
        {
            StoragePoolAlertBanner.IsVisible = false;
        }

        // 2A. 存储池 → 卷层级卡片
        StorageOverviewHierarchyStack.Children.Clear();
        var matchedVolumeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pool in storage.StoragePools)
        {
            var poolVolumes = storage.Volumes
                .Where(v => !string.IsNullOrWhiteSpace(v.PoolId) &&
                            string.Equals(v.PoolId, pool.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var mv in poolVolumes) matchedVolumeIds.Add(mv.Id);

            StorageOverviewHierarchyStack.Children.Add(BuildStoragePoolHierarchyCard(pool, poolVolumes, l10n));
        }

        var unassignedVolumes = storage.Volumes.Where(v => !matchedVolumeIds.Contains(v.Id)).ToList();
        if (unassignedVolumes.Count > 0)
        {
            var unCard = CreateSettingsCard(l10n.GetString("AdminStorageUnassignedVolumesSection"));
            foreach (var v in unassignedVolumes)
            {
                unCard.Children.Add(BuildNestedVolumeCard(v, l10n));
            }

            StorageOverviewHierarchyStack.Children.Add(WrapInCard(unCard));
        }

        if (StorageOverviewHierarchyStack.Children.Count == 0)
        {
            var empty = new TextBlock { Text = l10n.GetString("NasAdminEmptyState"), FontSize = 12.5 };
            empty.Classes.Add("mac-muted");
            StorageOverviewHierarchyStack.Children.Add(empty);
        }

        // 2A. SSD 缓存卡片（防御性按需展示）
        StorageOverviewSsdCacheStack.Children.Clear();
        StorageOverviewSsdCacheSection.IsVisible = storage.SsdCaches.Count > 0;
        foreach (var cache in storage.SsdCaches)
        {
            var pct = cache.TotalBytes > 0 ? Math.Clamp((double)cache.UsedBytes / cache.TotalBytes * 100.0, 0, 100) : 0;
            var stack = new StackPanel { Spacing = 6 };
            var head = new WrapPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(cache.Id) ? l10n.GetString("AdminStorageSsdCachesSection") : cache.Id, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center });
            if (!string.IsNullOrWhiteSpace(cache.CacheType)) head.Children.Add(CreateStatusBadge(cache.CacheType, "admin-badge-accent"));
            head.Children.Add(CreateStatusBadge(LocalizeHealthStatus(cache.Status), ResolveHealthBadgeClass(cache.Status)));
            stack.Children.Add(head);
            if (cache.TotalBytes > 0)
            {
                stack.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 5, MinWidth = 0 });
            }

            var detail = $"{DisplayFormatters.FormatBytes(cache.UsedBytes)} / {DisplayFormatters.FormatBytes(cache.TotalBytes)}";
            if (cache.DiskIds.Count > 0)
            {
                detail += $"  ·  {l10n.Format("AdminStoragePoolMembersFormat", string.Join(", ", cache.DiskIds))}";
            }

            var meta = new TextBlock { Text = detail, FontSize = 12 };
            meta.Classes.Add("mac-muted");
            stack.Children.Add(meta);
            StorageOverviewSsdCacheStack.Children.Add(WrapInCard(stack));
        }

        // 2A. 硬盘健康条带
        var nasModel = _lastSystemOverview?.Model;
        StorageOverviewDriveStrip.Children.Clear();
        foreach (var disk in storage.Disks)
        {
            StorageOverviewDriveStrip.Children.Add(BuildCompactDriveHealthTile(disk, nasModel, l10n));
        }

        // 2C. 硬件页列表（存储池 / 存储卷 / 高密度硬盘卡片）
        _pools.Clear();
        foreach (var pool in storage.StoragePools)
        {
            var pct = pool.TotalBytes > 0 ? Math.Clamp((double)pool.UsedBytes / pool.TotalBytes * 100.0, 0, 100) : 0;
            var raid = LocalizeRaidType(pool.RaidType, l10n);
            var statusRaw = string.IsNullOrWhiteSpace(pool.SummaryStatus) ? pool.Status : pool.SummaryStatus;
            var displayName = string.IsNullOrWhiteSpace(pool.Name) ? pool.Id : pool.Name;
            var title = $"{displayName}  ·  {raid}  ·  {LocalizeHealthStatus(statusRaw)}";
            var usage = $"{DisplayFormatters.FormatBytes(pool.UsedBytes)} / {DisplayFormatters.FormatBytes(pool.TotalBytes)} ({pct:0.0}%)";

            var detailParts = new List<string>
            {
                l10n.Format("AdminStoragePoolDiskCount", pool.DiskIds.Count),
            };
            if (pool.SpareDiskIds.Count > 0)
            {
                detailParts.Add(l10n.Format("AdminStoragePoolSparesFormat", string.Join(", ", pool.SpareDiskIds)));
            }

            if (pool.IsScrubbing)
            {
                detailParts.Add(l10n.GetString("AdminStoragePoolScrubbingActive"));
            }

            // 严格守卫 next_schedule_time == 0，绝不格式化为 1970-01-01！
            var nextScrub = pool.NextScheduleTimeUnix > 0
                ? DisplayFormatters.FormatUnixSeconds(pool.NextScheduleTimeUnix)
                : l10n.GetString("AdminStorageNotScheduled");
            detailParts.Add(l10n.Format("AdminStoragePoolNextScrubFormat", nextScrub));

            _pools.Add(new PoolRowItem(title, usage, pct, string.Join("  ·  ", detailParts)));
        }

        _volumes.Clear();
        foreach (var v in storage.Volumes)
        {
            var pct = v.TotalBytes > 0 ? Math.Clamp((double)v.UsedBytes / v.TotalBytes * 100.0, 0, 100) : 0;
            var label = !string.IsNullOrWhiteSpace(v.MountPath) ? v.MountPath : v.Id;
            var tags = new List<string>();
            if (!string.IsNullOrWhiteSpace(v.FileSystem)) tags.Add(v.FileSystem);
            if (v.IsEncrypted) tags.Add(l10n.GetString("AdminStorageEncryptedBadge"));
            if (!v.IsWritable) tags.Add(l10n.GetString("AdminStorageReadOnlyBadge"));
            var tagPart = tags.Count > 0 ? $" ({string.Join(", ", tags)})" : string.Empty;
            var title = $"{label}{tagPart}  ·  {LocalizeHealthStatus(v.Status)}";
            var free = Math.Max(0, v.AvailableBytes > 0 ? v.AvailableBytes : v.TotalBytes - v.UsedBytes);
            var usage = $"{DisplayFormatters.FormatBytes(v.UsedBytes)} / {DisplayFormatters.FormatBytes(v.TotalBytes)} ({pct:0.0}% · {l10n.Format("AdminStorageFreeSpaceFormat", DisplayFormatters.FormatBytes(free))})";
            _volumes.Add(new VolumeRowItem(title, usage, pct));
        }

        StorageHardwareDisksStack.Children.Clear();
        foreach (var d in storage.Disks)
        {
            StorageHardwareDisksStack.Children.Add(BuildRichHardwareDiskCard(d, nasModel, l10n));
        }

        StoragePoolsEmptyText.IsVisible = _pools.Count == 0;
        StorageVolumesEmptyText.IsVisible = _volumes.Count == 0;
        StorageDisksEmptyText.IsVisible = storage.Disks.Count == 0;
    }

    private Control BuildStoragePoolHierarchyCard(
        NasStoragePoolItem pool, IReadOnlyList<NasVolumeItem> childVolumes, LocalizationService l10n)
    {
        var pct = pool.TotalBytes > 0 ? Math.Clamp((double)pool.UsedBytes / pool.TotalBytes * 100.0, 0, 100) : 0;
        var statusRaw = string.IsNullOrWhiteSpace(pool.SummaryStatus) ? pool.Status : pool.SummaryStatus;
        var displayName = string.IsNullOrWhiteSpace(pool.Name) ? pool.Id : pool.Name;

        var body = new StackPanel { Spacing = 8 };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var badges = new WrapPanel { Orientation = Orientation.Horizontal };
        badges.Children.Add(new TextBlock { Text = displayName, FontSize = 14, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(pool.RaidType)) badges.Children.Add(CreateStatusBadge(LocalizeRaidType(pool.RaidType, l10n), "admin-badge-accent"));
        badges.Children.Add(CreateStatusBadge(LocalizeHealthStatus(statusRaw), ResolveHealthBadgeClass(statusRaw)));
        if (!pool.IsWritable) badges.Children.Add(CreateStatusBadge(l10n.GetString("AdminStorageReadOnlyBadge"), "admin-badge-warning"));
        if (pool.IsScrubbing) badges.Children.Add(CreateStatusBadge(l10n.GetString("AdminStoragePoolScrubbingActive"), "admin-badge-accent"));

        var usageText = new TextBlock
        {
            Text = $"{DisplayFormatters.FormatBytes(pool.UsedBytes)} / {DisplayFormatters.FormatBytes(pool.TotalBytes)} ({pct:0.0}%)",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        usageText.Classes.Add("mac-muted");

        Grid.SetColumn(badges, 0);
        Grid.SetColumn(usageText, 1);
        head.Children.Add(badges);
        head.Children.Add(usageText);
        body.Children.Add(head);

        body.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 6, MinWidth = 0 });

        var metaParts = new List<string>();
        if (pool.DiskIds.Count > 0) metaParts.Add(l10n.Format("AdminStoragePoolMembersFormat", string.Join(", ", pool.DiskIds)));
        if (pool.SpareDiskIds.Count > 0) metaParts.Add(l10n.Format("AdminStoragePoolSparesFormat", string.Join(", ", pool.SpareDiskIds)));
        var nextScrub = pool.NextScheduleTimeUnix > 0
            ? DisplayFormatters.FormatUnixSeconds(pool.NextScheduleTimeUnix)
            : l10n.GetString("AdminStorageNotScheduled");
        metaParts.Add(l10n.Format("AdminStoragePoolNextScrubFormat", nextScrub));

        var metaText = new TextBlock { Text = string.Join("  ·  ", metaParts), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        metaText.Classes.Add("mac-muted");
        body.Children.Add(metaText);

        foreach (var vol in childVolumes)
        {
            body.Children.Add(BuildNestedVolumeCard(vol, l10n));
        }

        return WrapInCard(body);
    }

    private static Control BuildNestedVolumeCard(NasVolumeItem v, LocalizationService l10n)
    {
        var pct = v.TotalBytes > 0 ? Math.Clamp((double)v.UsedBytes / v.TotalBytes * 100.0, 0, 100) : 0;
        var free = Math.Max(0, v.AvailableBytes > 0 ? v.AvailableBytes : v.TotalBytes - v.UsedBytes);
        var label = !string.IsNullOrWhiteSpace(v.MountPath) ? v.MountPath : v.Id;

        var inner = new StackPanel { Spacing = 6 };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var left = new WrapPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(v.FileSystem)) left.Children.Add(CreateStatusBadge(v.FileSystem, "admin-badge-neutral"));
        if (v.IsEncrypted) left.Children.Add(CreateStatusBadge(l10n.GetString("AdminStorageEncryptedBadge"), "admin-badge-accent"));
        if (!v.IsWritable) left.Children.Add(CreateStatusBadge(l10n.GetString("AdminStorageReadOnlyBadge"), "admin-badge-warning"));

        var right = new TextBlock
        {
            Text = $"{DisplayFormatters.FormatBytes(v.UsedBytes)} / {DisplayFormatters.FormatBytes(v.TotalBytes)} · {l10n.Format("AdminStorageFreeSpaceFormat", DisplayFormatters.FormatBytes(free))}",
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        right.Classes.Add("mac-muted");

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        head.Children.Add(left);
        head.Children.Add(right);
        inner.Children.Add(head);
        inner.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 5, MinWidth = 0 });

        var card = new Border { Child = inner, Margin = new Thickness(0, 2, 0, 0) };
        card.Classes.Add("mac-subtle-card");
        return card;
    }

    private static Control BuildCompactDriveHealthTile(NasDiskItem disk, string? nasModel, LocalizationService l10n)
    {
        var bayLabel = ResolveDriveBayTitle(disk, nasModel, l10n);
        var tempBadgeClass = disk.Temperature >= 55 ? "admin-badge-danger" : disk.Temperature >= 45 ? "admin-badge-warning" : "admin-badge-success";

        var stack = new StackPanel { Spacing = 4 };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        var title = new TextBlock { Text = bayLabel, FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var tempBadge = CreateStatusBadge(l10n.Format("AdminTempCelsiusFormat", disk.Temperature), tempBadgeClass);
        Grid.SetColumn(title, 0);
        Grid.SetColumn(tempBadge, 1);
        top.Children.Add(title);
        top.Children.Add(tempBadge);
        stack.Children.Add(top);

        var line2 = new TextBlock
        {
            Text = $"{DisplayFormatters.FormatBytes(disk.SizeBytes)}  ·  {LocalizeHealthStatus(disk.Status)}",
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        line2.Classes.Add("mac-muted");
        stack.Children.Add(line2);

        var pills = new WrapPanel { Orientation = Orientation.Horizontal };
        if (disk.BadSectorCount is > 0 || disk.ExceedBadSectorThreshold)
        {
            pills.Children.Add(CreateStatusBadge(l10n.Format("AdminDiskBadSectorsWarningFormat", disk.BadSectorCount ?? 1), "admin-badge-danger"));
        }
        else if (disk.BadSectorCount == 0)
        {
            pills.Children.Add(CreateStatusBadge(l10n.GetString("AdminDiskBadSectorsZero"), "admin-badge-neutral"));
        }

        if (disk.EstimatedLifePercent is { } life)
        {
            pills.Children.Add(CreateStatusBadge(l10n.Format("AdminDiskSsdLifeFormat", life), life <= 20 ? "admin-badge-warning" : "admin-badge-success"));
        }

        if (pills.Children.Count > 0) stack.Children.Add(pills);

        var tile = new Border
        {
            Width = 220,
            Margin = new Thickness(0, 0, 8, 8),
            Child = stack,
        };
        tile.Classes.Add("mac-subtle-card");
        return tile;
    }

    private Control BuildRichHardwareDiskCard(NasDiskItem disk, string? nasModel, LocalizationService l10n)
    {
        var bayLabel = ResolveDriveBayTitle(disk, nasModel, l10n);
        var vendorModel = $"{disk.Vendor} {disk.Model}".Trim();
        var titleText = string.IsNullOrWhiteSpace(vendorModel) ? bayLabel : $"{bayLabel}  ·  {vendorModel}";
        var tempBadgeClass = disk.Temperature >= 55 ? "admin-badge-danger" : disk.Temperature >= 45 ? "admin-badge-warning" : "admin-badge-success";

        var left = new StackPanel { Spacing = 6 };

        // 标题独立成行，下方全部状态徽章齐平排列，避免“SMART 状态: 正常”单独折行。
        left.Children.Add(new TextBlock
        {
            Text = titleText,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var badgesRow = new WrapPanel { Orientation = Orientation.Horizontal };
        badgesRow.Children.Add(CreateStatusBadge(l10n.GetString(disk.IsSsd ? "AdminDiskTypeSsd" : "AdminDiskTypeHdd"), "admin-badge-accent"));
        if (!string.IsNullOrWhiteSpace(disk.DiskType)) badgesRow.Children.Add(CreateStatusBadge(disk.DiskType, "admin-badge-neutral"));
        if (disk.Is4KNative == true) badgesRow.Children.Add(CreateStatusBadge(l10n.GetString("AdminDiskBadge4Kn"), "admin-badge-neutral"));
        badgesRow.Children.Add(CreateStatusBadge(l10n.Format("AdminTempCelsiusFormat", disk.Temperature), tempBadgeClass));
        badgesRow.Children.Add(CreateStatusBadge(LocalizeHealthStatus(disk.Status), ResolveHealthBadgeClass(disk.Status)));
        badgesRow.Children.Add(CreateStatusBadge(
            $"{l10n.GetString("AdminDiskFieldSmartStatus")}: {LocalizeHealthStatus(disk.SmartStatus)}",
            ResolveHealthBadgeClass(disk.SmartStatus)));

        if (disk.BadSectorCount is > 0 || disk.ExceedBadSectorThreshold)
        {
            badgesRow.Children.Add(CreateStatusBadge(l10n.Format("AdminDiskBadSectorsWarningFormat", disk.BadSectorCount ?? 1), "admin-badge-danger"));
        }

        if (disk.EstimatedLifePercent is { } life)
        {
            badgesRow.Children.Add(CreateStatusBadge(l10n.Format("AdminDiskSsdLifeFormat", life), life <= 20 ? "admin-badge-warning" : "admin-badge-success"));
        }

        left.Children.Add(badgesRow);

        // 详细属性行：容量 / 分配用途 / 机箱（仅当与主机型号不同时展示）/ 固件 / 通电时长 / 坏道
        var metaParts = new List<string>
        {
            DisplayFormatters.FormatBytes(disk.SizeBytes),
        };
        var localizedAllocation = LocalizeDiskAllocation(disk.UsedBy, l10n);
        if (!string.IsNullOrWhiteSpace(localizedAllocation)) metaParts.Add($"{l10n.GetString("AdminDiskFieldAllocation")}: {localizedAllocation}");
        if (!string.IsNullOrWhiteSpace(disk.Location) &&
            !string.Equals(disk.Location, bayLabel, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(nasModel) || !string.Equals(disk.Location, nasModel, StringComparison.OrdinalIgnoreCase)))
        {
            metaParts.Add($"{l10n.GetString("AdminDiskFieldBay")}: {disk.Location}");
        }

        if (!string.IsNullOrWhiteSpace(disk.FirmwareVersion)) metaParts.Add($"{l10n.GetString("AdminDiskFieldFirmware")}: {disk.FirmwareVersion}");
        if (disk.PowerOnHours is > 0) metaParts.Add(l10n.Format("AdminDiskPowerOnHoursFormat", disk.PowerOnHours.Value));
        if (disk.BadSectorCount is 0) metaParts.Add(l10n.GetString("AdminDiskBadSectorsZero"));

        var metaText = new TextBlock { Text = string.Join("  ·  ", metaParts), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        metaText.Classes.Add("mac-muted");
        left.Children.Add(metaText);

        // 序列号 + 一键复制按钮
        if (!string.IsNullOrWhiteSpace(disk.SerialNumber))
        {
            var serialRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var serialLabel = new TextBlock
            {
                Text = $"{l10n.GetString("AdminDiskFieldSerial")}: {disk.SerialNumber}",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            serialLabel.Classes.Add("mac-muted");

            var copySerialBtn = new Button
            {
                Classes = { "mac-icon-btn" },
                Width = 26,
                Height = 26,
                Content = new PathIcon { Width = 12, Height = 12, Data = MacIcons.Parse(MacIcons.Copy) },
            };
            ToolTip.SetTip(copySerialBtn, l10n.GetString("AdminDiskCopySerialTooltip"));
            AutomationProperties.SetName(copySerialBtn, l10n.GetString("AdminDiskCopySerialTooltip"));
            AutomationProperties.SetAutomationId(copySerialBtn, $"AdminDiskCopySerial_{disk.Id}");
            var capturedSerial = disk.SerialNumber;
            copySerialBtn.Click += async (_, _) => await CopyTextToClipboardAsync(capturedSerial);

            serialRow.Children.Add(serialLabel);
            serialRow.Children.Add(copySerialBtn);
            left.Children.Add(serialRow);
        }

        var smartBtn = new Button
        {
            Content = l10n.GetString("AdminDiskSmartDetailsButton"),
            Tag = disk,
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = disk.SupportsSmartTest,
        };
        smartBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(smartBtn, $"AdminDiskSmartBtn_{disk.Id}");
        if (!disk.SupportsSmartTest)
        {
            ToolTip.SetTip(smartBtn, l10n.GetString("AdminDiskSmartUnsupportedTooltip"));
        }

        smartBtn.Click += OpenDiskSmartModal_Click;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(smartBtn, 1);
        grid.Children.Add(left);
        grid.Children.Add(smartBtn);

        var card = new Border { Padding = new Thickness(14, 12), Child = grid };
        card.Classes.Add("mac-card");
        return card;
    }

    private async Task CopyTextToClipboardAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (ResolveHostWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            NotifyUser(LocalizationService.Current.GetString("ActionCopied"), ToastKind.Success);
        }
    }

    private static Border CreateStatusBadge(string text, string badgeClass)
    {
        var border = new Border
        {
            Margin = new Thickness(0, 0, 6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text },
        };
        border.Classes.Add(badgeClass);
        return border;
    }

    private static void ApplyBadgeStyle(Border badge, string activeClass)
    {
        badge.Classes.Set("admin-badge-success", activeClass == "admin-badge-success");
        badge.Classes.Set("admin-badge-warning", activeClass == "admin-badge-warning");
        badge.Classes.Set("admin-badge-danger", activeClass == "admin-badge-danger");
        badge.Classes.Set("admin-badge-accent", activeClass == "admin-badge-accent");
        badge.Classes.Set("admin-badge-neutral", activeClass == "admin-badge-neutral");
    }

    private static Border CreateModalStatusBadge(string text, string badgeClass)
    {
        var (bgKey, fgKey, needsBorder) = badgeClass switch
        {
            "admin-badge-success" => ("LanStashSuccessSoftBrush", "LanStashSuccessBrush", false),
            "admin-badge-warning" => ("LanStashWarningSoftBrush", "LanStashWarningBrush", false),
            "admin-badge-danger" => ("LanStashDangerSoftBrush", "LanStashDangerBrush", false),
            "admin-badge-accent" => ("LanStashAccentSoftBrush", "LanStashAccentTextBrush", false),
            _ => ("LanStashCardBrush", "LanStashSecondaryTextBrush", true),
        };

        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = badgeClass == "admin-badge-neutral" ? FontWeight.Medium : FontWeight.SemiBold,
        };
        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2),
            Margin = new Thickness(0, 0, 6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = needsBorder ? new Thickness(1) : new Thickness(0),
            Child = label,
        };

        void ApplyTheme()
        {
            border.Background = ResolveDynamicBrush(bgKey);
            label.Foreground = ResolveDynamicBrush(fgKey);
            if (needsBorder)
            {
                border.BorderBrush = ResolveDynamicBrush("LanStashCardBorderBrush");
            }
        }

        ApplyTheme();
        border.ActualThemeVariantChanged += (_, _) => ApplyTheme();
        return border;
    }

    private static Border CreateModalDivider()
    {
        var divider = new Border
        {
            Height = 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 2),
        };
        void ApplyTheme() => divider.Background = ResolveDynamicBrush("LanStashSeparatorBrush");
        ApplyTheme();
        divider.ActualThemeVariantChanged += (_, _) => ApplyTheme();
        return divider;
    }

    private static IBrush ResolveDynamicBrush(string resourceKey)
    {
        if (Avalonia.Application.Current is { } app &&
            app.TryFindResource(resourceKey, app.ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }

        return Brushes.Transparent;
    }

    private static string ResolveHealthBadgeClass(string? raw) =>
        NasHealthStatusClassifier.Classify(raw) switch
        {
            NasHealthStatusKind.Normal or NasHealthStatusKind.Connected => "admin-badge-success",
            NasHealthStatusKind.Warning => "admin-badge-warning",
            NasHealthStatusKind.Critical => "admin-badge-danger",
            _ => "admin-badge-neutral",
        };

    private void StorageSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _storageSubTab = tag;
        UpdateStorageSubTabVisibility();
    }

    private void UpdateStorageSubTabVisibility()
    {
        StorageTabOverviewBtn.Classes.Set("active", _storageSubTab == "Overview");
        StorageTabAnalysisBtn.Classes.Set("active", _storageSubTab == "Analysis");
        StorageTabHardwareBtn.Classes.Set("active", _storageSubTab == "Hardware");

        StorageOverviewSubPanel.IsVisible = _storageSubTab == "Overview";
        StorageAnalysisSubPanel.IsVisible = _storageSubTab == "Analysis";
        StorageHardwareSubPanel.IsVisible = _storageSubTab == "Hardware";
    }

    private async void StartAnalysisButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || _analysisCts is not null) return;
        var l10n = LocalizationService.Current;
        _analysisCts = new CancellationTokenSource();
        StartAnalysisButton.IsEnabled = false;
        CancelAnalysisButton.IsVisible = true;
        AnalysisProgressBar.IsVisible = true;
        AnalysisProgressBar.IsIndeterminate = true;
        AnalysisStatusText.Text = l10n.GetString("AdminAnalysisScanning");

        try
        {
            var engine = new StorageAnalysisEngine(AppRuntimeServices.Current.FileRepository);
            var progress = new Progress<StorageAnalysisProgress>(p =>
            {
                if (p.Total > 0)
                {
                    AnalysisProgressBar.IsIndeterminate = false;
                    AnalysisProgressBar.Value = Math.Clamp((double)p.Completed / p.Total * 100.0, 0, 100);
                }

                AnalysisStatusText.Text = !string.IsNullOrWhiteSpace(p.CurrentPath)
                    ? l10n.Format("AdminAnalysisScanningPath", p.CurrentPath)
                    : l10n.GetString("AdminAnalysisScanning");
            });

            _analysisReport = await engine.AnalyzeAsync(_workspace, progress: progress, ct: _analysisCts.Token);
            AnalysisStatusText.Text = l10n.Format(
                "AdminAnalysisCompletedSummary",
                DisplayFormatters.FormatBytes(_analysisReport.TotalUsedBytes),
                _analysisReport.TotalFileCount,
                _analysisReport.TotalDirectoryCount);
            RenderAnalysisSubTab();
        }
        catch (OperationCanceledException)
        {
            AnalysisStatusText.Text = l10n.GetString("AdminAnalysisCancelled");
        }
        catch (Exception ex)
        {
            AnalysisStatusText.Text = l10n.GetErrorMessage(ex);
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _analysisCts?.Dispose();
            _analysisCts = null;
            StartAnalysisButton.IsEnabled = true;
            CancelAnalysisButton.IsVisible = false;
            AnalysisProgressBar.IsVisible = false;
        }
    }

    private void CancelAnalysisButton_Click(object? sender, RoutedEventArgs e) => _analysisCts?.Cancel();

    private void AnalysisSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _analysisSubTab = tag;
        AnalysisTabSharesBtn.Classes.Set("active", _analysisSubTab == "Shares");
        AnalysisTabTypesBtn.Classes.Set("active", _analysisSubTab == "Types");
        AnalysisTabLargeBtn.Classes.Set("active", _analysisSubTab == "Large");
        AnalysisTabDupsBtn.Classes.Set("active", _analysisSubTab == "Duplicates");
        AnalysisTabOwnersBtn.Classes.Set("active", _analysisSubTab == "Owners");
        AnalysisTabActivityBtn.Classes.Set("active", _analysisSubTab == "Activity");
        RenderAnalysisSubTab();
    }

    private void RenderAnalysisSubTab()
    {
        _analysisRows.Clear();
        if (_analysisReport is null) return;
        var l10n = LocalizationService.Current;

        switch (_analysisSubTab)
        {
            case "Shares":
                foreach (var sh in _analysisReport.TopShares)
                {
                    _analysisRows.Add(new AnalysisRowItem(
                        sh.Name,
                        l10n.Format("AdminAnalysisPathFilesFormat", sh.Path, sh.FileCount),
                        DisplayFormatters.FormatBytes(sh.UsedBytes)));
                }

                break;
            case "Types":
                foreach (var cat in _analysisReport.FileTypes)
                {
                    var label = cat.Kind switch
                    {
                        StorageAnalysisCategoryKind.Photos => l10n.GetString("AdminAnalysisCatPhotos"),
                        StorageAnalysisCategoryKind.Videos => l10n.GetString("AdminAnalysisCatVideos"),
                        StorageAnalysisCategoryKind.Audio => l10n.GetString("AdminAnalysisCatAudio"),
                        StorageAnalysisCategoryKind.Documents => l10n.GetString("AdminAnalysisCatDocuments"),
                        StorageAnalysisCategoryKind.Archives => l10n.GetString("AdminAnalysisCatArchives"),
                        StorageAnalysisCategoryKind.NoExtension => l10n.GetString("AdminAnalysisCatNoExtension"),
                        _ => l10n.GetString("AdminAnalysisCatOther"),
                    };
                    _analysisRows.Add(new AnalysisRowItem(
                        label,
                        l10n.Format("AdminAnalysisFileCountFormat", cat.FileCount),
                        DisplayFormatters.FormatBytes(cat.UsedBytes)));
                }

                break;
            case "Large":
                foreach (var f in _analysisReport.LargeFiles)
                {
                    _analysisRows.Add(new AnalysisRowItem(f.Name, f.Path, DisplayFormatters.FormatBytes(f.Size)));
                }

                break;
            case "Duplicates":
                if (_analysisReport.DuplicateMd5Unavailable)
                {
                    _analysisRows.Add(new AnalysisRowItem(
                        l10n.GetString("AdminAnalysisDupMd5NoticeTitle"),
                        l10n.GetString("AdminAnalysisDupMd5NoticeBody"),
                        string.Empty));
                }

                foreach (var g in _analysisReport.PotentialDuplicates)
                {
                    var first = g.Files.FirstOrDefault()?.Name ?? l10n.GetString("AdminUnknownValue");
                    _analysisRows.Add(new AnalysisRowItem(
                        first,
                        l10n.Format("AdminAnalysisDupGroupSubtitle", g.Files.Count, DisplayFormatters.FormatBytes(g.SizeBytes)),
                        l10n.Format("AdminAnalysisReclaimableFormat", DisplayFormatters.FormatBytes(g.ReclaimableBytes))));
                }

                break;
            case "Owners":
                foreach (var o in _analysisReport.Owners)
                {
                    var ownerName = o.OwnerName == "(Unknown)" ? l10n.GetString("AdminUnknownValue") : o.OwnerName;
                    _analysisRows.Add(new AnalysisRowItem(
                        ownerName,
                        l10n.Format("AdminAnalysisFileCountFormat", o.FileCount),
                        DisplayFormatters.FormatBytes(o.UsedBytes)));
                }

                break;
            case "Activity":
                foreach (var b in _analysisReport.RecentActivity)
                {
                    var bucketLabel = b.BucketKey switch
                    {
                        "Last7Days" => l10n.GetString("AdminAnalysisBucket7d"),
                        "Last30Days" => l10n.GetString("AdminAnalysisBucket30d"),
                        "Last90Days" => l10n.GetString("AdminAnalysisBucket90d"),
                        "Last365Days" => l10n.GetString("AdminAnalysisBucket365d"),
                        "Older" => l10n.GetString("AdminAnalysisBucketOlder"),
                        _ => l10n.GetString("AdminUnknownValue"),
                    };
                    _analysisRows.Add(new AnalysisRowItem(
                        bucketLabel,
                        l10n.Format("AdminAnalysisFileCountFormat", b.FileCount),
                        DisplayFormatters.FormatBytes(b.UsedBytes)));
                }

                break;
        }
    }

    private async void OpenDiskSmartModal_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasDiskItem disk } || _workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.NasAdminRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        var bayTitle = ResolveDriveBayTitle(disk, _lastSystemOverview?.Model, l10n);
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 12) };
        var (summaryCard, summaryRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminDiskSummarySection"));
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldBay"), bayTitle);
        if (!string.IsNullOrWhiteSpace(disk.Name) && !string.Equals(disk.Name, bayTitle, StringComparison.OrdinalIgnoreCase))
        {
            SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldName"), disk.Name);
        }

        if (!string.IsNullOrWhiteSpace(disk.Vendor)) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldVendor"), disk.Vendor);
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldModel"), string.IsNullOrWhiteSpace(disk.Model) ? l10n.GetString("AdminUnknownValue") : disk.Model);
        if (!string.IsNullOrWhiteSpace(disk.SerialNumber)) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldSerial"), disk.SerialNumber);
        if (!string.IsNullOrWhiteSpace(disk.FirmwareVersion)) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldFirmware"), disk.FirmwareVersion);
        var allocLabel = LocalizeDiskAllocation(disk.UsedBy, l10n);
        if (!string.IsNullOrWhiteSpace(allocLabel)) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldAllocation"), allocLabel);
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldCapacity"), DisplayFormatters.FormatBytes(disk.SizeBytes));
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldTemp"), l10n.Format("AdminTempCelsiusFormat", disk.Temperature));
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldHealth"), LocalizeHealthStatus(disk.Status));
        SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldSmartStatus"), LocalizeHealthStatus(disk.SmartStatus));
        if (disk.BadSectorCount is { } unc) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldBadSectors"), unc.ToString());
        if (disk.EstimatedLifePercent is { } life) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldSsdLife"), $"{life}%");
        if (disk.PowerOnHours is > 0) SettingsFormBuilder.AddKvRow(summaryRows, l10n.GetString("AdminDiskFieldPowerOnHours"), l10n.Format("AdminDiskPowerOnHoursFormat", disk.PowerOnHours.Value));
        SettingsFormBuilder.FinalizeRows(summaryRows);
        content.Children.Add(summaryCard);

        var smartStatusText = new TextBlock { Text = l10n.GetString("AdminLoadingState"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        var historyPanel = new StackPanel { Spacing = 6 };

        var quickBtn = new Button { Content = l10n.GetString("NasAdminSmartTestButton.Content"), IsEnabled = disk.SupportsSmartTest };
        quickBtn.Classes.Add("mac-primary");
        var extendBtn = new Button { Content = l10n.GetString("AdminSmartExtendedTestButton"), IsEnabled = disk.SupportsSmartTest };
        extendBtn.Classes.Add("mac-secondary");

        var testActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        testActions.Children.Add(quickBtn);
        testActions.Children.Add(extendBtn);

        var smartCard = CreateSettingsCard(l10n.GetString("AdminSmartSectionTitle"));
        smartCard.Children.Add(smartStatusText);
        smartCard.Children.Add(testActions);
        smartCard.Children.Add(historyPanel);
        content.Children.Add(smartCard);

        async Task RefreshSmartAsync()
        {
            try
            {
                var st = await repo.GetSmartTestStatusAsync(p, c, s, disk.Device);
                if (st is not null)
                {
                    var latestTime = st.LatestTestTimeUnix > 0 ? DisplayFormatters.FormatUnixSeconds(st.LatestTestTimeUnix) : l10n.GetString("AdminUnknownValue");
                    smartStatusText.Text = st.IsTesting
                        ? l10n.Format("AdminSmartInProgressFormat", Math.Max(0, 100 - st.RemainPercent))
                        : l10n.Format("AdminSmartLatestSummary", LocalizeHealthStatus(st.LatestTestResult), latestTime);
                }
                else
                {
                    smartStatusText.Text = l10n.GetString("AdminSmartNoStatus");
                }

                var history = await repo.GetSmartTestHistoryAsync(p, c, s, disk.Device);
                historyPanel.Children.Clear();
                if (history.Count == 0)
                {
                    var none = new TextBlock { Text = l10n.GetString("AdminSmartHistoryEmpty"), FontSize = 12 };
                    none.Classes.Add("mac-muted");
                    historyPanel.Children.Add(none);
                }
                else
                {
                    foreach (var h in history.Take(10))
                    {
                        var row = new TextBlock
                        {
                            Text = $"{DisplayFormatters.FormatUnixSeconds(h.TimeUnix)}  ·  {LocalizeSmartTestType(h.TestType)}  ·  {LocalizeHealthStatus(h.Result)}",
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap,
                        };
                        historyPanel.Children.Add(row);
                    }
                }
            }
            catch (Exception ex)
            {
                smartStatusText.Text = l10n.GetErrorMessage(ex);
            }
        }

        async Task TriggerSmartAsync(string testType, string confirmKey)
        {
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSmartConfirmTitle"),
                l10n.Format(confirmKey, disk.Name),
                l10n.GetString("ActionConfirm"),
                l10n.GetString("ActionCancel"));
            if (!confirmed) return;

            quickBtn.IsEnabled = false;
            extendBtn.IsEnabled = false;
            try
            {
                var res = await repo.RunSmartTestAsync(p, c, s, disk.Device, testType);
                ReportAdminMutationResult(res, "AdminSmartTestStartedToast");
                await RefreshSmartAsync();
            }
            catch (Exception ex)
            {
                NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            }
            finally
            {
                quickBtn.IsEnabled = true;
                extendBtn.IsEnabled = true;
            }
        }

        quickBtn.Click += (_, _) => _ = TriggerSmartAsync("quick", "AdminSmartQuickConfirmMessage");
        extendBtn.Click += (_, _) => _ = TriggerSmartAsync("extend", "AdminSmartExtendConfirmMessage");

        _ = RefreshSmartAsync();
        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("AdminDiskModalTitle", disk.Name),
            content,
            width: 580,
            height: 520,
            closeLabel: l10n.GetString("ActionClose"));
    }

    // ---- 3. 外接存储 ----

    private void ExternalFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _externalFilter = tag;
        ExtFilterAllBtn.Classes.Set("active", _externalFilter == "All");
        ExtFilterUsbBtn.Classes.Set("active", _externalFilter == "Usb");
        ExtFilterEsataBtn.Classes.Set("active", _externalFilter == "ESata");
        ApplyExternalFilters();
    }

    private void ApplyExternalFilters()
    {
        if (_activePane != NasAdminPane.ExternalStorage) return;

        _visibleExternalDevices.Clear();
        foreach (var d in _allExternalDevices)
        {
            if (_externalFilter == "Usb" && d.Bus != NasExternalStorageBus.Usb) continue;
            if (_externalFilter == "ESata" && d.Bus != NasExternalStorageBus.ESata) continue;
            _visibleExternalDevices.Add(new ExternalDeviceRowItem(d));
        }

        HideAllPanels();
        if (_allExternalDevices.Count == 0)
        {
            ShowEmpty(LocalizationService.Current.GetString("AdminExternalEmptyState"));
        }
        else if (_visibleExternalDevices.Count == 0)
        {
            ExternalStoragePanel.IsVisible = true;
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            ExternalStoragePanel.IsVisible = true;
        }
    }

    // ---- 18. 共享文件夹访问权限矩阵（只读） ----

    private async Task LoadShareAccessAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        _allShares = await repo.ListShareFoldersAsync(p, c, s);
        _allShareAccess = await repo.ListShareAccessMatrixAsync(p, c, s);
        if (generation != _loadGeneration) return;
        ApplyShareAccessFilters();
    }

    private void ShareAccessSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyShareAccessFilters();

    private void ApplyShareAccessFilters()
    {
        if (_activePane != NasAdminPane.ShareAccess) return;
        var l10n = LocalizationService.Current;
        var keyword = (ShareAccessSearchBox.Text ?? string.Empty).Trim();
        _visibleShareAccess.Clear();

        if (_allShareAccess.Count > 0)
        {
            foreach (var entry in _allShareAccess)
            {
                if (!string.IsNullOrEmpty(keyword) &&
                    !entry.ShareName.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !entry.PrincipalName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var permCode = entry.Permission.Trim().ToLowerInvariant();
                var permLabel = permCode switch
                {
                    "rw" => l10n.GetString("AdminPermReadWrite"),
                    "ro" => l10n.GetString("AdminPermReadOnly"),
                    "na" => l10n.GetString("AdminPermNoAccess"),
                    _ => l10n.GetString("AdminPermNone"),
                };
                _visibleShareAccess.Add(new ShareAccessRowItem(
                    entry.ShareName,
                    l10n.Format("AdminSharePrincipalFormat", entry.PrincipalName),
                    permLabel)
                {
                    IsSuccess = permCode == "rw",
                    IsWarning = permCode == "ro",
                    IsDanger = permCode == "na",
                    IsNeutral = permCode is not ("rw" or "ro" or "na"),
                });
            }
        }
        else
        {
            foreach (var sh in _allShares)
            {
                if (!string.IsNullOrEmpty(keyword) &&
                    !sh.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !sh.VolPath.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var recycleText = l10n.GetString(sh.EnableRecycleBin ? "AdminShareRecycleOn" : "AdminShareRecycleOff");
                _visibleShareAccess.Add(new ShareAccessRowItem(
                    sh.Name,
                    string.IsNullOrWhiteSpace(sh.Description) ? sh.VolPath : $"{sh.VolPath}  ·  {sh.Description}",
                    recycleText)
                {
                    IsSuccess = sh.EnableRecycleBin,
                    IsNeutral = !sh.EnableRecycleBin,
                });
            }
        }

        HideAllPanels();
        if (_allShareAccess.Count == 0 && _allShares.Count == 0)
        {
            ShowEmpty();
        }
        else if (_visibleShareAccess.Count == 0)
        {
            ShareAccessPanel.IsVisible = true;
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            ShareAccessPanel.IsVisible = true;
        }
    }

    // ---- 19. 系统进程与服务分组 ----

    private async Task LoadProcessesAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var procTask = repo.ListProcessesAsync(p, c, s);
        var grpTask = repo.ListProcessGroupsAsync(p, c, s);
        await Task.WhenAll(procTask, grpTask);
        if (generation != _loadGeneration) return;

        _allProcesses = procTask.Result;
        _allProcessGroups = grpTask.Result;
        ApplyProcessFilters();
    }

    private void ProcessModeTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _processMode = tag;
        ProcModeListBtn.Classes.Set("active", _processMode == "Processes");
        ProcModeGroupsBtn.Classes.Set("active", _processMode == "Groups");
        ProcessSortCombo.IsVisible = _processMode == "Processes";
        ApplyProcessFilters();
    }

    private void ProcessSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyProcessFilters();
    private void ProcessSortCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => ApplyProcessFilters();

    private void ApplyProcessFilters()
    {
        if (_activePane != NasAdminPane.Processes) return;
        var l10n = LocalizationService.Current;
        var keyword = (ProcessSearchBox.Text ?? string.Empty).Trim();
        _visibleProcesses.Clear();

        if (_processMode == "Groups")
        {
            foreach (var g in _allProcessGroups)
            {
                if (!string.IsNullOrEmpty(keyword) &&
                    !g.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                    !g.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var subtitle = !string.IsNullOrWhiteSpace(g.Status)
                    ? LocalizeHealthStatus(g.Status)
                    : (!string.IsNullOrWhiteSpace(g.Id) && !string.Equals(g.Id, g.Name, StringComparison.OrdinalIgnoreCase)
                        ? g.Id
                        : string.Empty);

                _visibleProcesses.Add(new ProcessRowItem(
                    g.Name,
                    subtitle,
                    l10n.Format("AdminProcessGroupCountFormat", g.ProcessCount),
                    string.Empty));
            }

            // 无论分组是否为空均保留 ProcessesPanel 与顶部子标签栏，避免切至空分组时无法切回系统进程。
            HideAllPanels();
            ProcessesPanel.IsVisible = true;
            if (_allProcessGroups.Count == 0)
            {
                ProcessesList.IsVisible = false;
                EmptyStateText.Text = l10n.GetString("AdminProcessGroupsEmpty");
                EmptyStatePanel.Margin = new Thickness(0, 52, 0, 0);
                EmptyStatePanel.IsVisible = true;
            }
            else if (_visibleProcesses.Count == 0)
            {
                ProcessesList.IsVisible = false;
                FilteredEmptyPanel.IsVisible = true;
            }
            else
            {
                ProcessesList.IsVisible = true;
            }

            return;
        }

        var sortTag = (ProcessSortCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Cpu";
        IEnumerable<NasProcessItem> query = _allProcesses;
        if (!string.IsNullOrEmpty(keyword))
        {
            query = query.Where(pr =>
                pr.Command.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                pr.Pid.ToString().Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        query = sortTag switch
        {
            "Memory" => query.OrderByDescending(static pr => pr.MemoryKb),
            "Name" => query.OrderBy(static pr => pr.Command, StringComparer.OrdinalIgnoreCase),
            "Pid" => query.OrderBy(static pr => pr.Pid),
            _ => query.OrderByDescending(static pr => pr.CpuPercent),
        };

        foreach (var pr in query)
        {
            _visibleProcesses.Add(new ProcessRowItem(
                pr.Command,
                l10n.Format("AdminProcessPidFormat", pr.Pid),
                l10n.Format("AdminProcessCpuFormat", pr.CpuPercent),
                DisplayFormatters.FormatBytes(Math.Max(0, pr.MemoryKb) * 1024L)));
        }

        HideAllPanels();
        ProcessesPanel.IsVisible = true;
        if (_allProcesses.Count == 0)
        {
            ProcessesList.IsVisible = false;
            EmptyStateText.Text = l10n.GetString("NasAdminEmptyState");
            EmptyStatePanel.Margin = new Thickness(0, 52, 0, 0);
            EmptyStatePanel.IsVisible = true;
        }
        else if (_visibleProcesses.Count == 0)
        {
            ProcessesList.IsVisible = false;
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            ProcessesList.IsVisible = true;
        }
    }

    // ---- 20. 系统日志 ----

    private void LogsSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyLogFilters();

    private void LogFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _logFilter = tag;
        LogFilterAllBtn.Classes.Set("active", _logFilter == "All");
        LogFilterErrBtn.Classes.Set("active", _logFilter == "Error");
        LogFilterWarnBtn.Classes.Set("active", _logFilter == "Warning");
        LogFilterInfoBtn.Classes.Set("active", _logFilter == "Info");
        ApplyLogFilters();
    }

    private void ApplyLogFilters()
    {
        if (_activePane != NasAdminPane.Logs) return;
        var keyword = (LogsSearchBox.Text ?? string.Empty).Trim();
        _visibleLogs.Clear();

        foreach (var entry in _allLogs)
        {
            var row = new LogRowItem(entry);
            if (_logFilter != "All" && row.LevelKey != _logFilter) continue;
            if (!string.IsNullOrEmpty(keyword) &&
                !entry.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !entry.User.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !entry.LogType.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _visibleLogs.Add(row);
        }

        HideAllPanels();
        if (_allLogs.Count == 0) ShowEmpty();
        else if (_visibleLogs.Count == 0)
        {
            LogsPanel.IsVisible = true;
            FilteredEmptyPanel.IsVisible = true;
        }
        else LogsPanel.IsVisible = true;
    }

    // ---- 21. 当前连接 ----

    private async Task LoadConnectionsAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var conns = await repo.ListConnectionsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        _connections.Clear();
        foreach (var conn in conns)
        {
            // 严格使用仓储按 DSM is_current_connected / did 解析出的 IsCurrent，绝不按用户名误标多条 HTTP 会话。
            _connections.Add(new ConnectionRowItem(
                conn,
                $"{conn.Who}  ·  {conn.Type}",
                $"{conn.From}  ·  {conn.Time}",
                conn.IsCurrent));
        }

        HideAllPanels();
        if (_connections.Count == 0) ShowEmpty(LocalizationService.Current.GetString("AdminOverviewNoActiveConnections"));
        else ConnectionsList.IsVisible = true;
    }

    private async void KickConnectionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NasConnectionItem conn } || _workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        if (conn.IsCurrent || !conn.CanBeKicked) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("AdminKickConnConfirmTitle"),
            l10n.Format("AdminKickConnConfirmMessage", conn.Who, conn.From, conn.Type),
            l10n.GetString("NasAdminKickConnectionButton.Content"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunAdminMutationAsync(
            () => AppRuntimeServices.Current.NasAdminRepository.KickConnectionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, conn),
            "AdminKickConnSuccessToast");
    }

    // ---- 通用导航、筛选重置与写操作封装 ----

    private void SectionTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<NasAdminPane>(tag, out var pane)) return;
        if (_activePane == pane) return;
        _activePane = pane;
        UpdateSectionTabs();
        SyncOverviewTimerState();
        _ = LoadActivePaneAsync();
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) => _ = LoadActivePaneAsync();

    private void ResetFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        switch (_activePane)
        {
            case NasAdminPane.ExternalStorage:
                _externalFilter = "All";
                ExtFilterAllBtn.Classes.Set("active", true);
                ExtFilterUsbBtn.Classes.Set("active", false);
                ExtFilterEsataBtn.Classes.Set("active", false);
                ApplyExternalFilters();
                break;
            case NasAdminPane.Packages:
                PackageSearchBox.Text = string.Empty;
                _selectedPackageCategoryId = string.Empty;
                if (PackageCategoryCombo.ItemsSource is IReadOnlyCollection<AdminComboOption> { Count: > 0 })
                {
                    PackageCategoryCombo.SelectedIndex = 0;
                }

                RenderPackageCards();
                break;
            case NasAdminPane.Accounts:
                AccountsSearchBox.Text = string.Empty;
                ApplyAccountFilters();
                break;
            case NasAdminPane.ShareAccess:
                ShareAccessSearchBox.Text = string.Empty;
                ApplyShareAccessFilters();
                break;
            case NasAdminPane.Processes:
                ProcessSearchBox.Text = string.Empty;
                ApplyProcessFilters();
                break;
            case NasAdminPane.Logs:
                LogsSearchBox.Text = string.Empty;
                _logFilter = "All";
                LogFilterAllBtn.Classes.Set("active", true);
                LogFilterErrBtn.Classes.Set("active", false);
                LogFilterWarnBtn.Classes.Set("active", false);
                LogFilterInfoBtn.Classes.Set("active", false);
                ApplyLogFilters();
                break;
        }
    }

    private async Task RunAdminMutationAsync(Func<Task<MutationResult>> action, string successKey, bool reloadAfter = true)
    {
        if (_isMutating || _workspace is null) return;
        _isMutating = true;
        RefreshButton.IsEnabled = false;
        try
        {
            var result = await action();
            ReportAdminMutationResult(result, successKey);
            if (reloadAfter)
            {
                await LoadActivePaneAsync();
            }
        }
        catch (Exception ex)
        {
            NotifyUser(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isMutating = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private static void ReportAdminMutationResult(MutationResult result, string successKey)
    {
        var l10n = LocalizationService.Current;
        switch (result.Status)
        {
            case MutationResultStatus.ConfirmedSuccess:
                NotifyUser(l10n.GetString(successKey), ToastKind.Success);
                break;
            case MutationResultStatus.PermissionDenied:
                NotifyUser(l10n.GetString("ErrorPermissionDenied"), ToastKind.Error);
                break;
            case MutationResultStatus.Unsupported:
                NotifyUser(l10n.GetString("ErrorApiUnavailable"), ToastKind.Warning);
                break;
            case MutationResultStatus.ConfirmedFailure:
                var failKey = result.LocalizationKey switch
                {
                    "ErrorPackageNoDefaultVolume" => "AdminPkgNoDefaultVolumePrompt",
                    { Length: > 0 } k => k,
                    _ => "ErrorUnknown",
                };
                NotifyUser(l10n.GetString(failKey), ToastKind.Error);
                break;
            case MutationResultStatus.SubmittedButUnverified:
                NotifyUser(l10n.GetString("NasAdminActionSubmittedToast"), ToastKind.Info);
                break;
            default:
                NotifyUser(l10n.GetString(successKey), ToastKind.Info);
                break;
        }
    }

    internal static string LocalizeHealthStatus(string? raw)
    {
        var l10n = LocalizationService.Current;
        var kind = NasHealthStatusClassifier.Classify(raw);
        if (NasHealthStatusClassifier.GetLocalizationKey(kind) is { } key)
        {
            return l10n.GetString(key);
        }

        var trimmed = (raw ?? string.Empty).Trim();
        return string.IsNullOrEmpty(trimmed) ? l10n.GetString("AdminUnknownValue") : trimmed;
    }

    internal static string LocalizeRaidType(string? raw, LocalizationService l10n)
    {
        var (key, fallback) = NasStorageDisplayRules.ClassifyRaidType(raw);
        return !string.IsNullOrEmpty(key) ? l10n.GetString(key) : (fallback ?? l10n.GetString("AdminUnknownValue"));
    }

    internal static string LocalizeDiskAllocation(string? raw, LocalizationService l10n)
    {
        var (key, arg, fallback) = NasStorageDisplayRules.ClassifyDiskAllocation(raw);
        if (!string.IsNullOrEmpty(key))
        {
            return arg is not null ? l10n.Format(key, arg) : l10n.GetString(key);
        }

        return fallback ?? string.Empty;
    }

    internal static string ResolveDriveBayTitle(NasDiskItem disk, string? nasModel, LocalizationService l10n)
    {
        var (bayNumber, fallback) = NasStorageDisplayRules.ResolveDriveBayDisplay(disk, nasModel);
        return bayNumber is > 0
            ? l10n.Format("AdminDiskBayNumberFormat", bayNumber.Value)
            : (fallback ?? disk.Id);
    }

    internal static string FormatUptimeLocalized(string? rawUptime, LocalizationService l10n)
    {
        if (string.IsNullOrWhiteSpace(rawUptime))
        {
            return l10n.GetString("AdminUnknownValue");
        }

        if (NasTimeFormatRules.TryParseDsmUptime(rawUptime) is { } parsed)
        {
            if (parsed.Days > 0)
            {
                return l10n.Format("AdminUptimeDaysHoursMinutesFormat", parsed.Days, parsed.Hours, parsed.Minutes);
            }

            if (parsed.Hours > 0)
            {
                return l10n.Format("AdminUptimeHoursMinutesFormat", parsed.Hours, parsed.Minutes);
            }

            return l10n.Format("AdminUptimeMinutesFormat", parsed.Minutes);
        }

        return rawUptime.Trim();
    }

    private static string LocalizeSmartTestType(string? raw)
    {
        var l10n = LocalizationService.Current;
        return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "quick" or "short" => l10n.GetString("NasAdminSmartTestButton.Content"),
            "extend" or "extended" or "long" => l10n.GetString("AdminSmartExtendedTestButton"),
            _ => string.IsNullOrWhiteSpace(raw) ? l10n.GetString("AdminUnknownValue") : raw.Trim(),
        };
    }

    private static StackPanel CreateSettingsCard(string title)
    {
        var inner = new StackPanel { Spacing = 10 };
        inner.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold });
        return inner;
    }

    private static Border WrapInCard(Control child)
    {
        var border = new Border { Padding = new Thickness(16), Child = child };
        border.Classes.Add("mac-card");
        return border;
    }

    private static StackPanel CreateLabeledInput(string label, Control input)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(input);
        return panel;
    }
}
