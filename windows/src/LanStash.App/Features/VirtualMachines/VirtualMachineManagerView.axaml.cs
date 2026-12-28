using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.VirtualMachines;

namespace LanStash.App.Features.VirtualMachines;

/// <summary>虚拟机列表行展示模型（零冻结画刷、全本地化规格摘要）。</summary>
public sealed class VmGuestRowItem
{
    public VirtualMachineItem Item { get; }
    public string GuestId => Item.GuestId;
    public string Name => Item.Name;
    public string SpecsSummary { get; }
    public string NetworkDiskMeta { get; }
    public bool HasNetworkDiskMeta => !string.IsNullOrWhiteSpace(NetworkDiskMeta);
    public string LocalizedStatus { get; }
    public bool IsRunning { get; }
    public bool IsStopped { get; }
    public bool IsOtherState { get; }
    public bool CanPowerOn => !IsRunning;

    public VmGuestRowItem(VirtualMachineItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        var status = (item.Status ?? string.Empty).Trim().ToLowerInvariant();
        IsRunning = status == "running";
        IsStopped = status is "shutdown" or "stopped" or "poweroff" or "off" or "";
        IsOtherState = !IsRunning && !IsStopped;

        LocalizedStatus = status switch
        {
            "running" => l10n.GetString("StatusRunning"),
            "shutdown" or "stopped" or "poweroff" or "off" or "" => l10n.GetString("StatusStopped"),
            "preparing" or "starting" or "booting" => l10n.GetString("VmmStatusStarting"),
            "shutting_down" => l10n.GetString("VmmStatusShuttingDown"),
            "suspended" or "paused" => l10n.GetString("VmmStatusSuspended"),
            _ => l10n.GetString("VmmStatusOther"),
        };

        var ramText = DisplayFormatters.FormatBytes(Math.Max(0, item.VramSizeMb) * 1024L * 1024L);
        var storage = string.IsNullOrWhiteSpace(item.StorageName)
            ? l10n.GetString("VmmUnknownValue")
            : item.StorageName;
        SpecsSummary = l10n.Format("VmmSpecsSummary", item.VcpuCount, ramText, storage);

        var metaParts = new List<string>();
        if (item.IpAddresses.Count > 0)
        {
            metaParts.Add(l10n.Format("VmmGuestIpSummary", string.Join(", ", item.IpAddresses.Take(2))));
        }

        if (item.VirtualDisks.Count > 0)
        {
            var totalDiskBytes = item.VirtualDisks.Sum(static d => Math.Max(0, d.SizeBytes));
            metaParts.Add(l10n.Format("VmmGuestDisksSummary", item.VirtualDisks.Count, DisplayFormatters.FormatBytes(totalDiskBytes)));
        }

        NetworkDiskMeta = string.Join("  ·  ", metaParts);
    }
}

/// <summary>VMM 主机节点展示模型。</summary>
public sealed class VmHostRowItem
{
    public VmHostItem Item { get; }
    public string Name => Item.Name;
    public string StatusLabel { get; }
    public bool IsHealthy { get; }
    public bool IsWarning => !IsHealthy;
    public double CpuUsedPercent { get; }
    public double RamUsedPercent { get; }
    public string CpuSummary { get; }
    public string RamSummary { get; }

    public VmHostRowItem(VmHostItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        var st = (item.Status ?? string.Empty).Trim().ToLowerInvariant();
        IsHealthy = st is "healthy" or "normal" or "online" or "running";
        StatusLabel = IsHealthy
            ? l10n.GetString("VmmHealthNormal")
            : l10n.GetString("VmmHealthWarning");

        var usedCpu = Math.Max(0, item.TotalCpuCores - item.FreeCpuCores);
        CpuUsedPercent = item.TotalCpuCores > 0 ? Math.Clamp((double)usedCpu / item.TotalCpuCores * 100.0, 0, 100) : 0;
        CpuSummary = item.FreeCpuGhz is > 0
            ? l10n.Format(
                "VmmHostCpuSummaryWithGhz",
                item.FreeCpuCores,
                item.TotalCpuCores,
                item.FreeCpuGhz.Value.ToString("0.0#", CultureInfo.CurrentCulture))
            : l10n.Format("VmmHostCpuSummary", item.FreeCpuCores, item.TotalCpuCores);

        var usedRam = Math.Max(0, item.TotalRamMb - item.FreeRamMb);
        RamUsedPercent = item.TotalRamMb > 0 ? Math.Clamp((double)usedRam / item.TotalRamMb * 100.0, 0, 100) : 0;
        RamSummary = l10n.Format(
            "VmmHostRamUsedSummary",
            DisplayFormatters.FormatBytes(usedRam * 1024L * 1024L),
            DisplayFormatters.FormatBytes(item.TotalRamMb * 1024L * 1024L),
            DisplayFormatters.FormatBytes(Math.Max(0, item.FreeRamMb) * 1024L * 1024L));
    }
}

/// <summary>VMM 存储空间展示模型。</summary>
public sealed class VmStorageRowItem
{
    public VmStorageItem Item { get; }
    public string Name => Item.Name;
    public string LocationSummary { get; }
    public string StatusLabel { get; }
    public double UsedPercent { get; }
    public string CapacitySummary { get; }

    public VmStorageRowItem(VmStorageItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.HostName)) parts.Add(item.HostName);
        if (!string.IsNullOrWhiteSpace(item.VolumePath)) parts.Add(item.VolumePath);
        LocationSummary = parts.Count > 0 ? string.Join("  ·  ", parts) : l10n.GetString("VmmUnknownValue");

        var st = (item.Status ?? string.Empty).Trim().ToLowerInvariant();
        StatusLabel = st is "healthy" or "normal" or "online"
            ? l10n.GetString("VmmHealthNormal")
            : l10n.GetString("VmmHealthWarning");

        UsedPercent = item.SizeBytes > 0 ? Math.Clamp((double)item.UsedBytes / item.SizeBytes * 100.0, 0, 100) : 0;
        CapacitySummary = l10n.Format(
            "VmmStorageCapacitySummary",
            DisplayFormatters.FormatBytes(item.UsedBytes),
            DisplayFormatters.FormatBytes(item.SizeBytes),
            Math.Round(UsedPercent));
    }
}

/// <summary>VMM 虚拟网络展示模型。</summary>
public sealed class VmNetworkRowItem
{
    public VmNetworkItem Item { get; }
    public string Name => Item.Name;
    public string TypeLabel { get; }
    public string DetailSummary { get; }

    public VmNetworkRowItem(VmNetworkItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        var isPrivate = string.Equals(item.Type, "private", StringComparison.OrdinalIgnoreCase);
        TypeLabel = l10n.GetString(isPrivate ? "VmmNetworkTypePrivate" : "VmmNetworkTypeExternal");

        var details = new List<string>
        {
            l10n.Format("VmmNetworkGuestCount", item.GuestCount),
        };
        if (item.VlanId is > 0)
        {
            details.Add(l10n.Format("VmmNetworkVlanTag", item.VlanId.Value));
        }

        DetailSummary = string.Join("  ·  ", details);
    }
}

/// <summary>VMM 虚拟映像展示模型（含存储位置与大小信息）。</summary>
public sealed class VmImageRowItem
{
    public VmImageItem Item { get; }
    public string Name => Item.Name;
    public string TypeLabel { get; }
    public string TypeAndStoragesSummary { get; }
    public bool HasSize => Item.SizeBytes is > 0;
    public string SizeText => Item.SizeBytes is > 0 ? DisplayFormatters.FormatBytes(Item.SizeBytes.Value) : string.Empty;

    public VmImageRowItem(VmImageItem item)
    {
        Item = item;
        var l10n = LocalizationService.Current;
        var normalized = (item.ImageType ?? string.Empty).Trim().ToLowerInvariant();
        TypeLabel = normalized switch
        {
            "iso" => l10n.GetString("VmmImageTypeIso"),
            "disk" => l10n.GetString("VmmImageTypeDisk"),
            "ova" => l10n.GetString("VmmImageTypeOva"),
            _ => string.IsNullOrWhiteSpace(item.ImageType) ? l10n.GetString("VmmUnknownValue") : item.ImageType,
        };

        TypeAndStoragesSummary = item.StorageLocations.Count > 0
            ? $"{TypeLabel}  ·  {l10n.Format("VmmImageStoragesFormat", string.Join(", ", item.StorageLocations))}"
            : TypeLabel;
    }
}

/// <summary>VMM 保护计划只读展示项。</summary>
public sealed record VmProtectionRowItem(string Title, string Subtitle);

/// <summary>VMM 事件日志展示行模型。</summary>
public sealed class VmEventRowItem
{
    public VmEventLogItem Entry { get; }
    public string EventText => Entry.EventText;
    public string MetaSummary { get; }
    public string SeverityLabel { get; }
    public string SeverityKey { get; }
    public bool IsError { get; }
    public bool IsWarning { get; }
    public bool IsInfo { get; }

    public VmEventRowItem(VmEventLogItem entry)
    {
        Entry = entry;
        var l10n = LocalizationService.Current;
        var lvl = (entry.Level ?? string.Empty).Trim().ToLowerInvariant();
        if (lvl.Contains("err", StringComparison.Ordinal) || lvl.Contains("crit", StringComparison.Ordinal))
        {
            IsError = true;
            SeverityKey = "Error";
            SeverityLabel = l10n.GetString("VmmSeverityError");
        }
        else if (lvl.Contains("warn", StringComparison.Ordinal))
        {
            IsWarning = true;
            SeverityKey = "Warning";
            SeverityLabel = l10n.GetString("VmmSeverityWarning");
        }
        else
        {
            IsInfo = true;
            SeverityKey = "Info";
            SeverityLabel = l10n.GetString("VmmSeverityInfo");
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Time)) parts.Add(entry.Time);
        if (!string.IsNullOrWhiteSpace(entry.User)) parts.Add(entry.User);
        MetaSummary = string.Join("  ·  ", parts);
    }
}

/// <summary>
/// Virtual Machine Manager 7 分区管理视图：虚拟机、主机、存储、网络、映像、保护计划（只读）、事件日志。
/// 支持 ISectionNavigable、无参构造函数、上下文工具栏、详情检查器与全量危险操作确认。
/// </summary>
public sealed partial class VirtualMachineManagerView : UserControl, ISectionNavigable, IDisposable
{
    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;

    private readonly ObservableCollection<VmGuestRowItem> _visibleGuests = [];
    private readonly ObservableCollection<VmHostRowItem> _hosts = [];
    private readonly ObservableCollection<VmStorageRowItem> _storages = [];
    private readonly ObservableCollection<VmNetworkRowItem> _networks = [];
    private readonly ObservableCollection<VmImageRowItem> _images = [];
    private readonly ObservableCollection<VmProtectionRowItem> _protectionItems = [];
    private readonly ObservableCollection<VmEventRowItem> _visibleEvents = [];

    private IReadOnlyList<VirtualMachineItem> _allGuests = [];
    private VmClusterOverview? _clusterOverview;
    private IReadOnlyList<string> _protectionPlanIds = [];
    private IReadOnlyList<VmEventLogItem> _allEvents = [];
    private readonly Dictionary<string, string> _imageNameById = new(StringComparer.OrdinalIgnoreCase);

    private string _activePane = "Guests";
    private string _guestStatusFilter = "All";
    private string _protectionSubTab = "Plans";
    private string _eventSeverityFilter = "All";
    private bool _isMutating;
    private bool _isOpeningConsole;
    private bool _disposed;
    private int _loadGeneration;
    private int _inspectorGeneration;

    /// <summary>供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。</summary>
    public VirtualMachineManagerView()
    {
        InitializeComponent();
        GuestsList.ItemsSource = _visibleGuests;
        HostsList.ItemsSource = _hosts;
        StoragesList.ItemsSource = _storages;
        NetworksList.ItemsSource = _networks;
        ImagesList.ItemsSource = _images;
        ProtectionList.ItemsSource = _protectionItems;
        EventsList.ItemsSource = _visibleEvents;

        SizeChanged += OnViewSizeChanged;
        KeyDown += VirtualMachineManagerView_KeyDown;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnViewSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (GuestsContentSplitGrid.ColumnDefinitions.Count < 2)
        {
            return;
        }

        var w = e.NewSize.Width;
        if (w > 0 && w < 780)
        {
            GuestsContentSplitGrid.ColumnDefinitions[1].Width = new GridLength(0);
            VmInspectorBorder.IsVisible = false;
        }
        else if (w > 0 && w < 980)
        {
            GuestsContentSplitGrid.ColumnDefinitions[1].Width = new GridLength(290);
            VmInspectorBorder.IsVisible = true;
        }
        else
        {
            GuestsContentSplitGrid.ColumnDefinitions[1].Width = new GridLength(372);
            VmInspectorBorder.IsVisible = true;
        }
    }

    private void VirtualMachineManagerView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox && e.Key != Key.Escape)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.F5 || (ctrl && e.Key == Key.R))
        {
            RefreshButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.F)
        {
            if (_activePane == "Guests") { GuestSearchBox.Focus(); GuestSearchBox.SelectAll(); e.Handled = true; }
            else if (_activePane == "Events") { EventsSearchBox.Focus(); EventsSearchBox.SelectAll(); e.Handled = true; }
        }
        else if (e.Key == Key.Enter && _activePane == "Guests" && GuestsList.SelectedItem is VmGuestRowItem row)
        {
            if (row.IsRunning) _ = ShowConsoleModalAsync(row.Item);
            else _ = ShowEditVmModalAsync(row.Item);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (_activePane == "Guests" && DeleteVmButton.IsEnabled) { DeleteVmButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
            else if (_activePane == "Networks" && DeleteNetButton.IsEnabled) { DeleteNetworkButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
            else if (_activePane == "Images" && DeleteImageButton.IsEnabled) { DeleteImageButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
        }
        else if (e.Key == Key.Escape && e.Source is TextBox tb && !string.IsNullOrEmpty(tb.Text))
        {
            tb.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void GuestsList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row)
        {
            if (row.IsRunning) _ = ShowConsoleModalAsync(row.Item);
            else _ = ShowEditVmModalAsync(row.Item);
            e.Handled = true;
        }
    }

    public VirtualMachineManagerView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
        : this()
    {
        _workspace = workspace;
        _hostWindow = hostWindow;
        _ = showToast;
        UpdatePaneTabs();
        _ = LoadCurrentPaneAsync();
    }

    public void NavigateToSection(WorkspaceSection section)
    {
        if (section.Kind != WorkspaceSectionKind.VirtualMachineManager)
        {
            return;
        }

        if (section.VmPane is { } pane)
        {
            var mapped = pane switch
            {
                VirtualMachineManagerPane.Networks => "Networks",
                VirtualMachineManagerPane.Images => "Images",
                VirtualMachineManagerPane.Protection => "Protection",
                VirtualMachineManagerPane.Events => "Events",
                _ => "Guests",
            };
            if (_activePane != mapped)
            {
                _activePane = mapped;
                UpdatePaneTabs();
                _ = LoadCurrentPaneAsync();
                return;
            }
        }

        _ = LoadCurrentPaneAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (!_disposed)
        {
            LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Current.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            RenderClusterSummary(_clusterOverview);
            ApplyGuestFilters();
            RebuildProtectionList();
            ApplyEventFilters();
        });

    private Window? ResolveHostWindow() => _hostWindow ?? TopLevel.GetTopLevel(this) as Window;

    private static void NotifyUser(string message, ToastKind kind = ToastKind.Info) =>
        AppRuntimeServices.Current.ShowToast(message, kind);

    private void UpdatePaneTabs()
    {
        PaneGuestsBtn.Classes.Set("active", _activePane == "Guests");
        PaneHostsBtn.Classes.Set("active", _activePane == "Hosts");
        PaneStoragesBtn.Classes.Set("active", _activePane == "Storages");
        PaneNetworksBtn.Classes.Set("active", _activePane == "Networks");
        PaneImagesBtn.Classes.Set("active", _activePane == "Images");
        PaneProtectionBtn.Classes.Set("active", _activePane == "Protection");
        PaneEventsBtn.Classes.Set("active", _activePane == "Events");

        GuestsToolbar.IsVisible = _activePane == "Guests";
        NetworksToolbar.IsVisible = _activePane == "Networks";
        ImagesToolbar.IsVisible = _activePane == "Images";
        ProtectionToolbar.IsVisible = _activePane == "Protection";
        EventsToolbar.IsVisible = _activePane == "Events";
        ContextToolbarHost.IsVisible = _activePane is "Guests" or "Networks" or "Images" or "Protection" or "Events";
        UpdateActionButtons();
    }

    private void HideAllContentPanels()
    {
        LoadingPanel.IsVisible = false;
        ErrorPanel.IsVisible = false;
        EmptyStatePanel.IsVisible = false;
        FilteredEmptyPanel.IsVisible = false;
        GuestsSplitGrid.IsVisible = false;
        HostsList.IsVisible = false;
        StoragesList.IsVisible = false;
        NetworksList.IsVisible = false;
        ImagesList.IsVisible = false;
        ProtectionList.IsVisible = false;
        EventsList.IsVisible = false;
    }

    private async Task LoadCurrentPaneAsync()
    {
        if (_workspace is null) return;

        var generation = Interlocked.Increment(ref _loadGeneration);
        HideAllContentPanels();
        LoadingPanel.IsVisible = true;
        UpdateActionButtons();

        try
        {
            var repo = AppRuntimeServices.Current.VirtualMachineRepository;
            var p = _workspace.ActiveConnectionProfile;
            var c = _workspace.Capabilities;
            var s = _workspace.Session;

            switch (_activePane)
            {
                case "Guests":
                {
                    var guestsTask = repo.ListGuestsAsync(p, c, s);
                    var clusterTask = SafeLoadClusterOverviewAsync(repo, p, c, s);
                    var hostsTask = SafeLoadListAsync(() => repo.ListHostsAsync(p, c, s));
                    var storagesTask = SafeLoadListAsync(() => repo.ListStoragesAsync(p, c, s));
                    await Task.WhenAll(guestsTask, clusterTask, hostsTask, storagesTask);
                    if (generation != _loadGeneration) return;
                    _allGuests = guestsTask.Result;
                    _clusterOverview = VirtualMachineClusterAggregator.MergeOverview(
                        clusterTask.Result, _allGuests, hostsTask.Result, storagesTask.Result);
                    RenderClusterSummary(_clusterOverview);
                    ApplyGuestFilters();
                    break;
                }
                case "Hosts":
                {
                    var list = await repo.ListHostsAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _hosts.Clear();
                    foreach (var host in list) _hosts.Add(new VmHostRowItem(host));
                    HideAllContentPanels();
                    if (_hosts.Count == 0) ShowEmptyState(LocalizationService.Current.GetString("VmmHostsEmptyState"));
                    else HostsList.IsVisible = true;
                    break;
                }
                case "Storages":
                {
                    var list = await repo.ListStoragesAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _storages.Clear();
                    foreach (var st in list) _storages.Add(new VmStorageRowItem(st));
                    HideAllContentPanels();
                    if (_storages.Count == 0) ShowEmptyState(LocalizationService.Current.GetString("VmmStoragesEmptyState"));
                    else StoragesList.IsVisible = true;
                    break;
                }
                case "Networks":
                {
                    var netsTask = repo.ListNetworksAsync(p, c, s);
                    var guestsTask = SafeLoadListAsync(() => repo.ListGuestsAsync(p, c, s));
                    await Task.WhenAll(netsTask, guestsTask);
                    if (generation != _loadGeneration) return;
                    if (guestsTask.Result.Count > 0 || _allGuests.Count == 0)
                    {
                        _allGuests = guestsTask.Result;
                    }

                    var enrichedNets = VirtualMachineClusterAggregator.AttachNetworkGuestCounts(netsTask.Result, _allGuests);
                    _networks.Clear();
                    foreach (var net in enrichedNets) _networks.Add(new VmNetworkRowItem(net));
                    HideAllContentPanels();
                    if (_networks.Count == 0)
                    {
                        ShowEmptyState(
                            LocalizationService.Current.GetString("VmmNetworksEmptyState"),
                            LocalizationService.Current.GetString("VmmActionCreateNetwork"));
                    }
                    else
                    {
                        NetworksList.IsVisible = true;
                    }

                    break;
                }
                case "Images":
                {
                    var list = await repo.ListImagesAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _images.Clear();
                    foreach (var img in list) _images.Add(new VmImageRowItem(img));
                    HideAllContentPanels();
                    if (_images.Count == 0)
                    {
                        ShowEmptyState(
                            LocalizationService.Current.GetString("VmmImagesEmptyState"),
                            LocalizationService.Current.GetString("VmmActionImportImage"));
                    }
                    else
                    {
                        ImagesList.IsVisible = true;
                    }

                    break;
                }
                case "Protection":
                {
                    var ids = await repo.ListProtectionPlanIdsAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _protectionPlanIds = ids;
                    RebuildProtectionList();
                    break;
                }
                case "Events":
                {
                    var logs = await repo.ListEventLogsAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _allEvents = logs;
                    ApplyEventFilters();
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;
            HideAllContentPanels();
            ErrorText.Text = LocalizationService.Current.GetErrorMessage(ex);
            ErrorPanel.IsVisible = true;
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                LoadingPanel.IsVisible = false;
                UpdateActionButtons();
            }
        }
    }

    private static async Task<VmClusterOverview?> SafeLoadClusterOverviewAsync(
        IVirtualMachineRepository repo,
        LanStash.Domain.Auth.NasProfile profile,
        CapabilitySet capabilities,
        LanStash.Domain.Auth.AuthSession session)
    {
        try
        {
            return await repo.GetClusterOverviewAsync(profile, capabilities, session);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<T>> SafeLoadListAsync<T>(Func<Task<IReadOnlyList<T>>> loader)
    {
        try
        {
            return await loader();
        }
        catch
        {
            return [];
        }
    }

    private void RenderClusterSummary(VmClusterOverview? cluster)
    {
        if (cluster is null)
        {
            ClusterSummaryStrip.IsVisible = false;
            return;
        }

        var l10n = LocalizationService.Current;
        var unknown = l10n.GetString("VmmUnknownValue");
        ClusterSummaryStrip.IsVisible = true;
        ClusterStatusHealthyBadge.IsVisible = cluster.IsHealthy;
        ClusterStatusErrorBadge.IsVisible = cluster.IsError;
        ClusterStatusWarningBadge.IsVisible = !cluster.IsHealthy && !cluster.IsError;

        var totalGuests = cluster.TotalGuests > 0 ? cluster.TotalGuests : _allGuests.Count;
        var runningGuests = cluster.TotalGuests > 0 ? cluster.RunningGuests : _allGuests.Count(static g => g.IsRunning);
        ClusterGuestsText.Text = l10n.Format("VmmClusterGuestsValue", runningGuests, totalGuests);
        ClusterHostsText.Text = l10n.Format("VmmClusterHostsValue", cluster.OnlineHosts, cluster.TotalHosts);

        if (cluster.TotalCpuCores > 0 || cluster.TotalRamMb > 0)
        {
            var cpuPart = cluster.TotalCpuCores > 0
                ? l10n.Format("VmmClusterCpuFreeFormat", cluster.FreeCpuCores, cluster.TotalCpuCores)
                : unknown;
            var ramPart = cluster.TotalRamMb > 0
                ? l10n.Format(
                    "VmmClusterRamFreeFormat",
                    DisplayFormatters.FormatBytes(cluster.FreeRamMb * 1024L * 1024L),
                    DisplayFormatters.FormatBytes(cluster.TotalRamMb * 1024L * 1024L))
                : unknown;
            ClusterComputeText.Text = $"{cpuPart} · {ramPart}";
            ToolTip.SetTip(ClusterComputeText, ClusterComputeText.Text);
        }
        else
        {
            ClusterComputeText.Text = unknown;
            ToolTip.SetTip(ClusterComputeText, null);
        }

        ClusterStorageText.Text = cluster.TotalStorageBytes > 0
            ? $"{DisplayFormatters.FormatBytes(cluster.UsedStorageBytes)} / {DisplayFormatters.FormatBytes(cluster.TotalStorageBytes)}"
            : unknown;
        ToolTip.SetTip(ClusterStorageText, cluster.TotalStorageBytes > 0 ? ClusterStorageText.Text : null);
        ClusterLicenseText.Text = FormatClusterLicenseSummary(cluster, l10n, unknown);
        ToolTip.SetTip(ClusterLicenseText, ClusterLicenseText.Text);

        if (cluster.Reasons.Count > 0)
        {
            ClusterReasonsText.Text = l10n.Format("VmmClusterReasonsFormat", string.Join("; ", cluster.Reasons));
            ClusterReasonsText.IsVisible = true;
        }
        else
        {
            ClusterReasonsText.IsVisible = false;
        }
    }

    private static string FormatClusterLicenseSummary(VmClusterOverview cluster, LocalizationService l10n, string unknown)
    {
        if (!string.IsNullOrWhiteSpace(cluster.LicenseSummary))
        {
            return cluster.LicenseSummary;
        }

        var pro = cluster.ActiveProLicenses ?? 0;
        var vdsm = cluster.ActiveVdsmLicenses ?? 0;
        if (pro > 0 && vdsm > 0)
        {
            return l10n.Format("VmmLicenseProAndVdsmCount", pro, vdsm);
        }

        if (pro > 0)
        {
            return l10n.Format("VmmLicenseProCount", pro);
        }

        if (vdsm > 0)
        {
            return l10n.Format("VmmLicenseVdsmCount", vdsm);
        }

        return cluster.LicenseProbedStandard ? l10n.GetString("VmmLicenseStandard") : unknown;
    }

    private void ShowEmptyState(string message, string? actionLabel = null)
    {
        HideAllContentPanels();
        EmptyStateText.Text = message;
        EmptyActionButton.IsVisible = !string.IsNullOrWhiteSpace(actionLabel);
        EmptyActionButton.Content = actionLabel ?? string.Empty;
        EmptyStatePanel.IsVisible = true;
    }

    private void ApplyGuestFilters()
    {
        if (_activePane != "Guests") return;

        var selectedId = (GuestsList.SelectedItem as VmGuestRowItem)?.GuestId;
        var keyword = (GuestSearchBox.Text ?? string.Empty).Trim();
        _visibleGuests.Clear();

        foreach (var g in _allGuests)
        {
            var row = new VmGuestRowItem(g);
            var matchesState = _guestStatusFilter switch
            {
                "Running" => row.IsRunning,
                "Stopped" => row.IsStopped,
                "Other" => row.IsOtherState,
                _ => true,
            };
            if (!matchesState) continue;

            if (!string.IsNullOrEmpty(keyword) &&
                !g.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !g.StorageName.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !g.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _visibleGuests.Add(row);
        }

        HideAllContentPanels();
        if (_allGuests.Count == 0)
        {
            ShowEmptyState(
                LocalizationService.Current.GetString("VmEmptyState"),
                LocalizationService.Current.GetString("VmmActionCreateVm"));
        }
        else if (_visibleGuests.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            GuestsSplitGrid.IsVisible = true;
            var toSelect = _visibleGuests.FirstOrDefault(x => x.GuestId == selectedId) ?? _visibleGuests[0];
            GuestsList.SelectedItem = toSelect;
            _ = LoadInspectorForGuestAsync(toSelect);
        }

        UpdateActionButtons();
    }

    private async Task LoadInspectorForGuestAsync(VmGuestRowItem? row)
    {
        var gen = Interlocked.Increment(ref _inspectorGeneration);
        if (row is null || _workspace is null)
        {
            VmInspectorEmptyText.IsVisible = true;
            VmInspectorContent.IsVisible = false;
            VmInspectorLoadingBar.IsVisible = false;
            return;
        }

        var l10n = LocalizationService.Current;
        var unknown = l10n.GetString("VmmUnknownValue");
        VmInspectorEmptyText.IsVisible = false;
        VmInspectorContent.IsVisible = true;
        InspectorNameText.Text = row.Name;
        InspectorStatusText.Text = row.LocalizedStatus;
        InspectorComputeText.Text = l10n.Format(
            "VmmInspectorComputeSummary",
            row.Item.VcpuCount,
            DisplayFormatters.FormatBytes(Math.Max(0, row.Item.VramSizeMb) * 1024L * 1024L));
        InspectorCpuFeaturesText.Text = unknown;
        InspectorIpText.Text = row.Item.IpAddresses.Count > 0
            ? string.Join(", ", row.Item.IpAddresses)
            : unknown;
        RenderInspectorNics(row.Item.VirtualNics);
        InspectorStorageText.Text = string.IsNullOrWhiteSpace(row.Item.StorageName) ? unknown : row.Item.StorageName;
        RenderInspectorDisks(row.Item.VirtualDisks);
        InspectorAutorunText.Text = FormatAutorunLabel(row.Item.Autorun);
        InspectorHaText.Text = unknown;
        InspectorFirmwareText.Text = unknown;
        InspectorBootFromText.Text = unknown;
        InspectorIsoText.Text = l10n.GetString("VmmNoIsoMounted");
        InspectorUsbText.Text = unknown;
        InspectorVideoCardText.Text = unknown;
        InspectorKeyboardText.Text = unknown;
        InspectorDescText.Text = string.IsNullOrWhiteSpace(row.Item.Description) ? unknown : row.Item.Description;

        VmInspectorLoadingBar.IsVisible = true;
        try
        {
            var settings = await AppRuntimeServices.Current.VirtualMachineRepository.GetGuestSettingsAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, row.GuestId);
            if (gen != _inspectorGeneration) return;

            InspectorComputeText.Text = l10n.Format(
                "VmmInspectorComputeDetailed",
                settings.VcpuNum,
                DisplayFormatters.FormatBytes(Math.Max(0, settings.VramSizeMiB) * 1024L * 1024L),
                settings.CpuWeight);

            var cpuFeatures = new List<string>();
            if (settings.CpuPassthru) cpuFeatures.Add(l10n.GetString("VmmFeatureCpuPassthru"));
            if (settings.HyperVEnlighten) cpuFeatures.Add(l10n.GetString("VmmFeatureHyperV"));
            if (settings.CpuPinNum > 0) cpuFeatures.Add(l10n.Format("VmmFeatureCpuPin", settings.CpuPinNum));
            InspectorCpuFeaturesText.Text = cpuFeatures.Count > 0
                ? string.Join(" · ", cpuFeatures)
                : l10n.GetString("VmmFeatureStandard");

            if (settings.VirtualNics.Count > 0)
            {
                // 保留列表接口提供的 network_name（当 get_setting 未携带 network_name 时按 vnic_id/network_id 补齐）
                var mergedNics = MergeNicNames(settings.VirtualNics, row.Item.VirtualNics);
                RenderInspectorNics(mergedNics);
            }

            if (settings.VirtualDisks.Count > 0)
            {
                var mergedDisks = VirtualMachineClusterAggregator.MergeVirtualDisks(settings.VirtualDisks, row.Item.VirtualDisks);
                RenderInspectorDisks(mergedDisks);
            }

            InspectorAutorunText.Text = FormatAutorunLabel(settings.Autorun);
            InspectorHaText.Text = l10n.GetString(settings.IsHaEnabled ? "VmmStatusEnabled" : "VmmStatusDisabled");
            InspectorFirmwareText.Text = l10n.GetString(settings.UseOvmf ? "VmmFirmwareUefi" : "VmmFirmwareLegacy");
            InspectorBootFromText.Text = string.IsNullOrWhiteSpace(settings.BootFrom) ? unknown : settings.BootFrom;
            InspectorIsoText.Text = settings.IsoImages.Count > 0
                ? await ResolveIsoDisplayNamesAsync(settings.IsoImages)
                : l10n.GetString("VmmNoIsoMounted");
            ToolTip.SetTip(InspectorIsoText, settings.IsoImages.Count > 0 ? string.Join(", ", settings.IsoImages) : null);
            InspectorUsbText.Text = string.IsNullOrWhiteSpace(settings.UsbVersion) ? unknown : settings.UsbVersion;
            InspectorVideoCardText.Text = string.IsNullOrWhiteSpace(settings.VideoCard) ? unknown : settings.VideoCard;
            InspectorKeyboardText.Text = string.IsNullOrWhiteSpace(settings.KeyboardLayout) ||
                                         string.Equals(settings.KeyboardLayout, "Default", StringComparison.OrdinalIgnoreCase)
                ? l10n.GetString("VmmKeyboardDefault")
                : settings.KeyboardLayout;
            if (!string.IsNullOrWhiteSpace(settings.Description))
            {
                InspectorDescText.Text = settings.Description;
            }
        }
        catch
        {
            // 详情设置读取失败时保留基础列表摘要，不阻断主浏览流程。
        }
        finally
        {
            if (gen == _inspectorGeneration)
            {
                VmInspectorLoadingBar.IsVisible = false;
            }
        }
    }

    private static string FormatAutorunLabel(int autorun)
    {
        var l10n = LocalizationService.Current;
        return autorun switch
        {
            1 => l10n.GetString("VmmAutorunLastState"),
            2 => l10n.GetString("VmmAutorunAlways"),
            _ => l10n.GetString("VmmAutorunOff"),
        };
    }

    private void RenderInspectorDisks(IReadOnlyList<VmVirtualDiskItem> disks)
    {
        var l10n = LocalizationService.Current;
        var unknown = l10n.GetString("VmmUnknownValue");
        var items = disks.Select(d =>
        {
            var sizeText = d.SizeBytes > 0 ? DisplayFormatters.FormatBytes(d.SizeBytes) : unknown;
            var baseText = !string.IsNullOrWhiteSpace(d.Controller)
                ? l10n.Format("VmmDiskItemFormat", sizeText, d.Controller)
                : sizeText;
            return d.Unmap ? $"{baseText} · {l10n.GetString("VmmDiskUnmapBadge")}" : baseText;
        }).ToArray();

        InspectorDisksList.ItemsSource = items;
        InspectorNoDisksText.IsVisible = items.Length == 0;
    }

    private void RenderInspectorNics(IReadOnlyList<VmVirtualNicItem> nics)
    {
        var l10n = LocalizationService.Current;
        var unknown = l10n.GetString("VmmUnknownValue");
        var items = nics.Select(n =>
        {
            var netName = !string.IsNullOrWhiteSpace(n.NetworkName)
                ? n.NetworkName
                : (!string.IsNullOrWhiteSpace(n.NetworkId) ? n.NetworkId : unknown);
            var mac = string.IsNullOrWhiteSpace(n.Mac) ? unknown : n.Mac;
            return l10n.Format("VmmNicItemFormat", netName, n.Model, mac);
        }).ToArray();

        InspectorNicsList.ItemsSource = items;
        InspectorNoNicsText.IsVisible = items.Length == 0;
    }

    private static IReadOnlyList<VmVirtualNicItem> MergeNicNames(
        IReadOnlyList<VmVirtualNicItem> settingsNics,
        IReadOnlyList<VmVirtualNicItem> listNics)
    {
        if (listNics.Count == 0)
        {
            return settingsNics;
        }

        var nameByNetworkId = listNics
            .Where(static n => !string.IsNullOrWhiteSpace(n.NetworkId) && !string.IsNullOrWhiteSpace(n.NetworkName))
            .GroupBy(static n => n.NetworkId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First().NetworkName, StringComparer.OrdinalIgnoreCase);

        return settingsNics
            .Select(n => string.IsNullOrWhiteSpace(n.NetworkName) &&
                         !string.IsNullOrWhiteSpace(n.NetworkId) &&
                         nameByNetworkId.TryGetValue(n.NetworkId, out var resolved)
                ? n with { NetworkName = resolved }
                : n)
            .ToArray();
    }

    private void RebuildProtectionList()
    {
        if (_activePane != "Protection") return;
        var l10n = LocalizationService.Current;
        _protectionItems.Clear();

        if (_protectionSubTab == "Plans")
        {
            foreach (var id in _protectionPlanIds)
            {
                _protectionItems.Add(new VmProtectionRowItem(
                    l10n.Format("VmmProtectionPlanTitle", id),
                    l10n.GetString("VmmProtectionPlanSubtitle")));
            }
        }

        HideAllContentPanels();
        if (_protectionItems.Count == 0)
        {
            var msgKey = _protectionSubTab switch
            {
                "Schedules" => "VmmProtectionSchedulesEmpty",
                "Retentions" => "VmmProtectionRetentionsEmpty",
                _ => "VmmProtectionPlansEmpty",
            };
            ShowEmptyState(l10n.GetString(msgKey));
        }
        else
        {
            ProtectionList.IsVisible = true;
        }
    }

    private void ApplyEventFilters()
    {
        if (_activePane != "Events") return;

        var keyword = (EventsSearchBox.Text ?? string.Empty).Trim();
        _visibleEvents.Clear();

        foreach (var entry in _allEvents)
        {
            var row = new VmEventRowItem(entry);
            if (_eventSeverityFilter != "All" && row.SeverityKey != _eventSeverityFilter) continue;

            if (!string.IsNullOrEmpty(keyword) &&
                !entry.EventText.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !entry.User.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _visibleEvents.Add(row);
        }

        HideAllContentPanels();
        if (_allEvents.Count == 0) ShowEmptyState(LocalizationService.Current.GetString("VmmEventsEmptyState"));
        else if (_visibleEvents.Count == 0) FilteredEmptyPanel.IsVisible = true;
        else EventsList.IsVisible = true;
    }

    private void UpdateActionButtons()
    {
        var enabled = !_isMutating;
        RefreshButton.IsEnabled = enabled;

        var selectedGuest = _activePane == "Guests" ? GuestsList.SelectedItem as VmGuestRowItem : null;
        CreateVmButton.IsEnabled = enabled;
        PowerOnButton.IsEnabled = enabled && selectedGuest is { CanPowerOn: true };
        ShutdownButton.IsEnabled = enabled && selectedGuest is { IsRunning: true };
        RebootButton.IsEnabled = enabled && selectedGuest is { IsRunning: true };
        ForcePowerOffButton.IsEnabled = enabled && selectedGuest is { IsRunning: true };
        EditVmButton.IsEnabled = enabled && selectedGuest is not null;
        OpenConsoleButton.IsEnabled = enabled && selectedGuest is { IsRunning: true };
        DeleteVmButton.IsEnabled = enabled && selectedGuest is not null;

        var selectedNet = _activePane == "Networks" ? NetworksList.SelectedItem as VmNetworkRowItem : null;
        CreateNetButton.IsEnabled = enabled;
        EditNetButton.IsEnabled = enabled && selectedNet is not null;
        DeleteNetButton.IsEnabled = enabled && selectedNet is not null;

        var selectedImage = _activePane == "Images" ? ImagesList.SelectedItem as VmImageRowItem : null;
        ImportImageButton.IsEnabled = enabled;
        DeleteImageButton.IsEnabled = enabled && selectedImage is not null;
    }

    private async Task RunMutationAsync(Func<Task<MutationResult>> action, string successKey, bool reloadAfter = true)
    {
        if (_isMutating || _workspace is null) return;
        _isMutating = true;
        UpdateActionButtons();
        try
        {
            var result = await action();
            ReportMutationResult(result, successKey);
            if (reloadAfter)
            {
                await LoadCurrentPaneAsync();
            }
        }
        catch (Exception ex)
        {
            NotifyUser(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isMutating = false;
            UpdateActionButtons();
        }
    }

    private static void ReportMutationResult(MutationResult result, string successKey)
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
                var key = !string.IsNullOrWhiteSpace(result.LocalizationKey) ? result.LocalizationKey : "ErrorUnknown";
                NotifyUser(l10n.GetString(key), ToastKind.Error);
                break;
            case MutationResultStatus.SubmittedButUnverified:
                NotifyUser(l10n.GetString("VmmActionSubmittedToast"), ToastKind.Info);
                break;
            default:
                NotifyUser(l10n.GetString(successKey), ToastKind.Info);
                break;
        }
    }

    private async Task<string> ResolveIsoDisplayNamesAsync(IReadOnlyList<string> isoIds)
    {
        if (_workspace is not null && isoIds.Any(id => !_imageNameById.ContainsKey(id)))
        {
            try
            {
                var images = await AppRuntimeServices.Current.VirtualMachineRepository.ListImagesAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session);
                foreach (var img in images)
                {
                    if (!string.IsNullOrWhiteSpace(img.ImageId) && !string.IsNullOrWhiteSpace(img.Name))
                    {
                        _imageNameById[img.ImageId] = img.Name;
                    }
                }
            }
            catch
            {
                // 映像列表读取失败时回退展示原始标识。
            }
        }

        return string.Join(", ", isoIds.Select(id =>
            _imageNameById.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name : id));
    }

    private void RowOpenConsole_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: VirtualMachineItem item })
        {
            _ = ShowConsoleModalAsync(item);
        }
    }

    private void PaneTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || _activePane == tag) return;
        _activePane = tag;
        UpdatePaneTabs();
        AnimateActivePaneHost();
        _ = LoadCurrentPaneAsync();
    }

    private void AnimateActivePaneHost()
    {
        Control? target = _activePane switch
        {
            "Guests" => GuestsSplitGrid,
            "Hosts" => HostsList,
            "Storages" => StoragesList,
            "Networks" => NetworksList,
            "Images" => ImagesList,
            "Protection" => ProtectionList,
            "Events" => EventsList,
            _ => null,
        };
        MotionTransitions.AnimateEnter(target, slideY: 7, durationMs: 175);
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) => _ = LoadCurrentPaneAsync();

    private void EmptyActionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePane == "Guests") CreateVmButton_Click(sender, e);
        else if (_activePane == "Networks") CreateNetworkButton_Click(sender, e);
        else if (_activePane == "Images") ImportImageButton_Click(sender, e);
    }

    private void ResetFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePane == "Guests")
        {
            GuestSearchBox.Text = string.Empty;
            _guestStatusFilter = "All";
            UpdateVmFilterChips();
            ApplyGuestFilters();
        }
        else if (_activePane == "Events")
        {
            EventsSearchBox.Text = string.Empty;
            _eventSeverityFilter = "All";
            UpdateVmEventFilterChips();
            ApplyEventFilters();
        }
    }

    private void GuestSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyGuestFilters();
    private void EventsSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyEventFilters();

    private void VmFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _guestStatusFilter = tag;
        UpdateVmFilterChips();
        ApplyGuestFilters();
    }

    private void UpdateVmFilterChips()
    {
        VmFilterAllBtn.Classes.Set("active", _guestStatusFilter == "All");
        VmFilterRunningBtn.Classes.Set("active", _guestStatusFilter == "Running");
        VmFilterStoppedBtn.Classes.Set("active", _guestStatusFilter == "Stopped");
        VmFilterOtherBtn.Classes.Set("active", _guestStatusFilter == "Other");
    }

    private void ProtectionSubTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _protectionSubTab = tag;
        ProtPlansBtn.Classes.Set("active", _protectionSubTab == "Plans");
        ProtSchedulesBtn.Classes.Set("active", _protectionSubTab == "Schedules");
        ProtRetentionsBtn.Classes.Set("active", _protectionSubTab == "Retentions");
        RebuildProtectionList();
    }

    private void VmEventFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _eventSeverityFilter = tag;
        UpdateVmEventFilterChips();
        ApplyEventFilters();
    }

    private void UpdateVmEventFilterChips()
    {
        VmEventAllBtn.Classes.Set("active", _eventSeverityFilter == "All");
        VmEventInfoBtn.Classes.Set("active", _eventSeverityFilter == "Info");
        VmEventWarnBtn.Classes.Set("active", _eventSeverityFilter == "Warning");
        VmEventErrBtn.Classes.Set("active", _eventSeverityFilter == "Error");
    }

    private void GuestsList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateActionButtons();
        _ = LoadInspectorForGuestAsync(GuestsList.SelectedItem as VmGuestRowItem);
    }

    private void NetworksList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateActionButtons();
    private void ImagesList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void PowerOnButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = PowerOnAsync(row.Item);
    }

    private void ShutdownButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = ShutdownWithConfirmAsync(row.Item);
    }

    private void RebootButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = RebootWithConfirmAsync(row.Item);
    }

    private void ForcePowerOffButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = ForcePowerOffWithConfirmAsync(row.Item);
    }

    private void EditVmButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = ShowEditVmModalAsync(row.Item);
    }

    private void OpenConsoleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = ShowConsoleModalAsync(row.Item);
    }

    private void DeleteVmButton_Click(object? sender, RoutedEventArgs e)
    {
        if (GuestsList.SelectedItem is VmGuestRowItem row) _ = DeleteVmWithConfirmAsync(row.Item);
    }

    private void EditNetworkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (NetworksList.SelectedItem is VmNetworkRowItem row) _ = ShowUpsertNetworkModalAsync(row.Item);
    }

    private void DeleteNetworkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (NetworksList.SelectedItem is VmNetworkRowItem row) _ = DeleteNetworkWithConfirmAsync(row.Item);
    }

    private void DeleteImageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ImagesList.SelectedItem is VmImageRowItem row) _ = DeleteImageWithConfirmAsync(row.Item);
    }

    private void ContextPowerOn_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = PowerOnAsync(item);
    }

    private void ContextShutdown_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = ShutdownWithConfirmAsync(item);
    }

    private void ContextReboot_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = RebootWithConfirmAsync(item);
    }

    private void ContextForcePowerOff_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = ForcePowerOffWithConfirmAsync(item);
    }

    private void ContextOpenConsole_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = ShowConsoleModalAsync(item);
    }

    private void ContextEditVm_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = ShowEditVmModalAsync(item);
    }

    private void ContextDeleteVm_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VirtualMachineItem item }) _ = DeleteVmWithConfirmAsync(item);
    }

    private void ContextEditNetwork_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VmNetworkItem item }) _ = ShowUpsertNetworkModalAsync(item);
    }

    private void ContextDeleteNetwork_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VmNetworkItem item }) _ = DeleteNetworkWithConfirmAsync(item);
    }

    private void ContextDeleteImage_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: VmImageItem item }) _ = DeleteImageWithConfirmAsync(item);
    }

    private Task PowerOnAsync(VirtualMachineItem item)
    {
        if (_workspace is null) return Task.CompletedTask;
        return RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.PerformPowerActionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId, "poweron"),
            "VmmPowerOnSuccessToast");
    }

    private async Task ShutdownWithConfirmAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmmShutdownConfirmTitle"),
            l10n.Format("VmmShutdownConfirmMessage", item.Name),
            l10n.GetString("VmShutdownButton.Content"),
            l10n.GetString("ActionCancel"));
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.PerformPowerActionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId, "shutdown"),
            "VmmShutdownSuccessToast");
    }

    private async Task RebootWithConfirmAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmmRebootConfirmTitle"),
            l10n.Format("VmmRebootConfirmMessage", item.Name),
            l10n.GetString("VmRebootButton.Content"),
            l10n.GetString("ActionCancel"));
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.PerformPowerActionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId, "reboot"),
            "VmmRebootSuccessToast");
    }

    private async Task ForcePowerOffWithConfirmAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmmForceOffConfirmTitle"),
            l10n.Format("VmmForceOffConfirmMessage", item.Name),
            l10n.GetString("VmmActionForcePowerOff"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.ForcePowerOffAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId),
            "VmmForceOffSuccessToast");
    }

    private async Task DeleteVmWithConfirmAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmDeleteConfirmTitle"),
            l10n.Format("VmDeleteConfirmMessage", item.Name),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.DeleteGuestAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId),
            "VmmDeleteSuccessToast");
    }

    private async Task DeleteNetworkWithConfirmAsync(VmNetworkItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmmDeleteNetworkConfirmTitle"),
            l10n.Format("VmmDeleteNetworkConfirmMessage", item.Name),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.DeleteNetworkAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.NetworkId),
            "VmmNetworkDeletedToast");
    }

    private async Task DeleteImageWithConfirmAsync(VmImageItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("VmmDeleteImageConfirmTitle"),
            l10n.Format("VmmDeleteImageConfirmMessage", item.Name),
            l10n.GetString("ActionDelete"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.VirtualMachineRepository.DeleteImageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.ImageId),
            "VmmImageDeletedToast");
    }
}
