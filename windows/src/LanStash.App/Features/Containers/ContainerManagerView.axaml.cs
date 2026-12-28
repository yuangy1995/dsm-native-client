using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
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
using LanStash.Domain.Features.Containers;

namespace LanStash.App.Features.Containers;

/// <summary>容器列表行展示模型（零冻结画刷，支持异步增量刷新实时 CPU、内存与端口映射）。</summary>
public sealed class ContainerRowItem : INotifyPropertyChanged
{
    private double? _cpuPercent;
    private long? _memoryBytes;
    private long? _memoryLimitBytes;
    private IReadOnlyList<DockerPortBinding> _ports;

    public event PropertyChangedEventHandler? PropertyChanged;

    public DockerContainerItem Item { get; }
    public string Name => Item.Name;
    public string Image => Item.Image;
    public string Subtitle { get; }
    public string UptimeDisplay { get; }
    public string PortsSummary => FormatPortsSummary(_ports, LocalizationService.Current.GetString("ContainerUnknownValue"));
    public string NetworkAndPortsLine => BuildNetworkAndPortsLine(Item, _ports);
    public bool HasNetworkOrPorts => !string.IsNullOrWhiteSpace(NetworkAndPortsLine);
    public bool IsPackageManaged => Item.IsPackageManaged;
    public bool HasComposeProject => !string.IsNullOrWhiteSpace(Item.ComposeProject);
    public string ComposeProjectBadge { get; }
    public string LocalizedState { get; }
    public bool IsRunning { get; }
    public bool IsPausedOrRestarting { get; }
    public bool IsStopped { get; }
    public bool IsOtherState { get; }
    public bool CanStart => !IsRunning;
    public bool CanStop => IsRunning;

    /// <summary>仅当实时 CPU 占用经四舍五入后大于 0.0% 时使用强调色，0.0% 与空闲占位符统一呈中性灰。</summary>
    public bool HasCpuStats => _cpuPercent is { } cpu && Math.Round(cpu, 1) > 0.0;

    public string CpuText => _cpuPercent is { } cpu
        ? string.Format(CultureInfo.CurrentCulture, "{0:0.0}%", cpu)
        : LocalizationService.Current.GetString("ContainerUnknownValue");

    public string MemoryText => _memoryBytes is { } mem
        ? (_memoryLimitBytes is > 0
            ? $"{DisplayFormatters.FormatBytes(mem)} / {DisplayFormatters.FormatBytes(_memoryLimitBytes.Value)}"
            : DisplayFormatters.FormatBytes(mem))
        : LocalizationService.Current.GetString("ContainerUnknownValue");

    public string MemoryTooltip => MemoryText;

    public ContainerRowItem(
        DockerContainerItem item,
        DockerContainerResourceStats? stats = null,
        IReadOnlyList<DockerPortBinding>? enrichedPorts = null)
    {
        Item = item;
        _ports = item.Ports.Count > 0 ? item.Ports : (enrichedPorts ?? []);
        var l10n = LocalizationService.Current;
        var state = (item.State ?? string.Empty).Trim().ToLowerInvariant();
        IsRunning = state == "running";
        IsPausedOrRestarting = state is "paused" or "restarting";
        IsStopped = state is "stopped" or "exited" or "created" or "";
        IsOtherState = !IsRunning && !IsPausedOrRestarting && !IsStopped;

        LocalizedState = state switch
        {
            "running" => l10n.GetString("StatusRunning"),
            "paused" => l10n.GetString("ContainerStatePaused"),
            "restarting" => l10n.GetString("ContainerStateRestarting"),
            "stopped" or "exited" or "created" or "" => l10n.GetString("StatusStopped"),
            _ => l10n.GetString("ContainerStateOther"),
        };

        var unknown = l10n.GetString("ContainerUnknownValue");
        var localizedUpStatus = !string.IsNullOrWhiteSpace(item.UpStatus)
            ? ContainerStatusFormatter.FormatStatusText(item.UpStatus, l10n.GetString, l10n.Format)
            : string.Empty;
        var localizedRawStatus = !string.IsNullOrWhiteSpace(item.StatusText)
            ? ContainerStatusFormatter.FormatStatusText(item.StatusText, l10n.GetString, l10n.Format)
            : string.Empty;

        UptimeDisplay = !string.IsNullOrWhiteSpace(localizedUpStatus)
            ? localizedUpStatus
            : !string.IsNullOrWhiteSpace(localizedRawStatus)
                ? localizedRawStatus
                : item.UpTimeUnixSeconds > 0
                    ? DisplayFormatters.FormatUnixSeconds(item.UpTimeUnixSeconds)
                    : unknown;

        var createdText = item.CreatedUnixSeconds > 0
            ? DisplayFormatters.FormatUnixSeconds(item.CreatedUnixSeconds)
            : unknown;
        Subtitle = !string.IsNullOrWhiteSpace(localizedUpStatus)
            ? $"{item.Image}  ·  {localizedUpStatus}"
            : l10n.Format("ContainerRowSubtitle", item.Image, createdText);

        ComposeProjectBadge = !string.IsNullOrWhiteSpace(item.ComposeProject)
            ? l10n.Format("ContainerBadgeComposePrefix", item.ComposeProject)
            : string.Empty;

        if (stats is not null)
        {
            ApplyResourceStats(stats);
        }
    }

    public void ApplyResourceStats(DockerContainerResourceStats stats)
    {
        if (stats.CpuPercent is not null) _cpuPercent = stats.CpuPercent;
        if (stats.MemoryBytes is not null) _memoryBytes = stats.MemoryBytes;
        if (stats.MemoryLimitBytes is not null) _memoryLimitBytes = stats.MemoryLimitBytes;
        OnPropertyChanged(nameof(HasCpuStats));
        OnPropertyChanged(nameof(CpuText));
        OnPropertyChanged(nameof(MemoryText));
        OnPropertyChanged(nameof(MemoryTooltip));
    }

    public void ApplyPorts(IReadOnlyList<DockerPortBinding> ports)
    {
        if (ports.Count == 0)
        {
            return;
        }

        _ports = ports;
        OnPropertyChanged(nameof(PortsSummary));
        OnPropertyChanged(nameof(NetworkAndPortsLine));
        OnPropertyChanged(nameof(HasNetworkOrPorts));
    }

    private static string BuildNetworkAndPortsLine(DockerContainerItem item, IReadOnlyList<DockerPortBinding> ports)
    {
        var l10n = LocalizationService.Current;
        var metaParts = new List<string>();
        if (item.Networks.Count > 0)
        {
            var netJoined = string.Join(", ", item.Networks);
            var ipPart = item.IpAddresses.Count > 0 ? $" ({string.Join(", ", item.IpAddresses.Take(2))})" : string.Empty;
            metaParts.Add(l10n.Format("ContainerNetworksInlineFormat", netJoined + ipPart));
        }
        else if (item.IpAddresses.Count > 0)
        {
            metaParts.Add(string.Join(", ", item.IpAddresses.Take(2)));
        }

        if (ports.Count > 0)
        {
            metaParts.Add(FormatPortsSummary(ports, l10n.GetString("ContainerUnknownValue")));
        }

        return string.Join("  ·  ", metaParts);
    }

    private static string FormatPortsSummary(IReadOnlyList<DockerPortBinding> ports, string fallback)
    {
        if (ports.Count == 0)
        {
            return fallback;
        }

        var parts = ports
            .Take(3)
            .Select(static p => p.HostPort is > 0
                ? $"{p.HostPort}→{p.ContainerPort}/{p.Protocol}"
                : $"{p.ContainerPort}/{p.Protocol}")
            .ToList();
        if (ports.Count > 3)
        {
            parts.Add($"+{ports.Count - 3}");
        }

        return string.Join(", ", parts);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Docker 映像行展示模型（含容器引用计数、创建时间、虚拟大小与摘要）。</summary>
public sealed class ContainerImageRowItem
{
    public DockerImageItem Item { get; }
    public string Repository => Item.Repository;
    public string TagsSummary { get; }
    public string SizeText => DisplayFormatters.FormatBytes(Item.SizeBytes);
    public bool Upgradable => Item.Upgradable;
    public int UsedByContainersCount { get; }
    public bool IsInUse => UsedByContainersCount > 0;
    public bool IsUnused => UsedByContainersCount == 0;
    public string UsageBadgeText { get; }
    public string MetaLine { get; }
    public bool HasMetaLine => !string.IsNullOrWhiteSpace(MetaLine);
    public string? DigestTooltip { get; }

    public ContainerImageRowItem(DockerImageItem item, int usedByContainersCount = 0)
    {
        Item = item;
        UsedByContainersCount = Math.Max(0, usedByContainersCount);
        var l10n = LocalizationService.Current;
        var tagsText = item.Tags.Count > 0
            ? string.Join(", ", item.Tags)
            : l10n.GetString("ContainerImageUntagged");
        TagsSummary = l10n.Format("ContainerImageTagsFormat", tagsText);

        UsageBadgeText = UsedByContainersCount > 0
            ? l10n.Format("ContainerImageInUseBadge", UsedByContainersCount)
            : l10n.GetString("ContainerImageUnusedBadge");

        var createdText = item.CreatedUnixSeconds > 0
            ? DisplayFormatters.FormatUnixSeconds(item.CreatedUnixSeconds)
            : string.Empty;
        var showVirtual = item.VirtualSizeBytes > 0 && item.VirtualSizeBytes != item.SizeBytes;
        if (!string.IsNullOrEmpty(createdText) && showVirtual)
        {
            MetaLine = l10n.Format("ContainerImageMetaFormat", createdText, DisplayFormatters.FormatBytes(item.VirtualSizeBytes));
        }
        else if (!string.IsNullOrEmpty(createdText))
        {
            MetaLine = l10n.Format("ContainerImageCreatedFormat", createdText);
        }
        else if (showVirtual)
        {
            MetaLine = DisplayFormatters.FormatBytes(item.VirtualSizeBytes);
        }
        else
        {
            MetaLine = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(item.Digest))
        {
            var shortDigest = item.Digest.Length > 24 ? item.Digest[..24] + "…" : item.Digest;
            DigestTooltip = item.Digest;
            MetaLine = string.IsNullOrEmpty(MetaLine) ? shortDigest : $"{MetaLine}  ·  {shortDigest}";
        }
    }

    /// <summary>交叉匹配指定映像正被多少容器引用（委托领域模型实现，确保测试与界面一致）。</summary>
    public static int CountContainersUsingImage(DockerImageItem image, IReadOnlyList<DockerContainerItem> containers) =>
        image.CountUsedByContainers(containers);
}

/// <summary>Docker 网络行展示模型。</summary>
public sealed class ContainerNetworkRowItem
{
    public DockerNetworkItem Item { get; }
    public string Name => Item.Name;
    public string Summary { get; }
    public string ContainerCountText { get; }

    public ContainerNetworkRowItem(DockerNetworkItem item)
    {
        Item = item;
        var subnet = string.IsNullOrWhiteSpace(item.Subnet)
            ? LocalizationService.Current.GetString("ContainerUnknownValue")
            : item.Subnet;
        Summary = $"{item.Driver}  ·  {subnet}";
        ContainerCountText = LocalizationService.Current.Format("ContainerNetworkAttachedCount", item.Containers.Count);
    }
}

/// <summary>Docker Compose 项目只读行模型。</summary>
public sealed class ContainerProjectRowItem
{
    public DockerProjectItem Item { get; }
    public string Name => Item.Name;
    public string PathText => string.IsNullOrWhiteSpace(Item.Path)
        ? LocalizationService.Current.GetString("ContainerUnknownValue")
        : Item.Path;
    public string StatusText { get; }

    public ContainerProjectRowItem(DockerProjectItem item)
    {
        Item = item;
        var normalized = (item.Status ?? string.Empty).Trim().ToLowerInvariant();
        StatusText = normalized switch
        {
            "running" => LocalizationService.Current.GetString("StatusRunning"),
            "stopped" or "exited" => LocalizationService.Current.GetString("StatusStopped"),
            _ => string.IsNullOrWhiteSpace(item.Status)
                ? LocalizationService.Current.GetString("ContainerUnknownValue")
                : item.Status,
        };
    }
}

/// <summary>Container Manager 事件日志展示行模型。</summary>
public sealed class ContainerEventRowItem
{
    public DockerLogEntry Entry { get; }
    public string Message => Entry.Message;
    public string SeverityLabel { get; }
    public string MetaSummary { get; }
    public bool IsError { get; }
    public bool IsWarning { get; }
    public bool IsInfo { get; }
    public string SeverityKey { get; }

    public ContainerEventRowItem(DockerLogEntry entry)
    {
        Entry = entry;
        var lvl = (entry.Level ?? string.Empty).Trim().ToLowerInvariant();
        if (lvl.Contains("err", StringComparison.Ordinal) || lvl.Contains("crit", StringComparison.Ordinal))
        {
            IsError = true;
            SeverityKey = "Error";
            SeverityLabel = LocalizationService.Current.GetString("ContainerSeverityError");
        }
        else if (lvl.Contains("warn", StringComparison.Ordinal))
        {
            IsWarning = true;
            SeverityKey = "Warning";
            SeverityLabel = LocalizationService.Current.GetString("ContainerSeverityWarning");
        }
        else
        {
            IsInfo = true;
            SeverityKey = "Info";
            SeverityLabel = LocalizationService.Current.GetString("ContainerSeverityInfo");
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Time)) parts.Add(entry.Time);
        if (!string.IsNullOrWhiteSpace(entry.User)) parts.Add(entry.User);
        if (!string.IsNullOrWhiteSpace(entry.Stream)) parts.Add(entry.Stream);
        MetaSummary = string.Join("  ·  ", parts);
    }
}

/// <summary>
/// Container Manager 6 分区管理视图：总览、容器、映像、网络、项目（只读）、事件日志。
/// 支持 ISectionNavigable 缓存复用、上下文敏感工具栏、全量五态与防连点锁。
/// </summary>
public sealed partial class ContainerManagerView : UserControl, ISectionNavigable, IDisposable
{
    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly Window? _hostWindow;

    private readonly ObservableCollection<ContainerRowItem> _visibleContainers = [];
    private readonly ObservableCollection<ContainerRowItem> _overviewRunningContainers = [];
    private readonly ObservableCollection<ContainerEventRowItem> _overviewRecentEvents = [];
    private readonly ObservableCollection<ContainerImageRowItem> _visibleImages = [];
    private readonly ObservableCollection<ContainerNetworkRowItem> _visibleNetworks = [];
    private readonly ObservableCollection<ContainerProjectRowItem> _projects = [];
    private readonly ObservableCollection<ContainerEventRowItem> _visibleEvents = [];

    private IReadOnlyList<DockerContainerItem> _allContainers = [];
    private IReadOnlyList<DockerImageItem> _allImages = [];
    private IReadOnlyList<DockerNetworkItem> _allNetworks = [];
    private IReadOnlyList<DockerLogEntry> _allEvents = [];
    private IReadOnlyList<DockerLogEntry> _recentOverviewEvents = [];
    private IReadOnlyDictionary<string, DockerContainerResourceStats> _containerStats =
        new Dictionary<string, DockerContainerResourceStats>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<DockerPortBinding>> _enrichedContainerPorts =
        new(StringComparer.OrdinalIgnoreCase);

    private string _activePane = "Overview";
    private string _containerStatusFilter = "All";
    private string _eventSeverityFilter = "All";
    private bool _isMutating;
    private bool _disposed;
    private int _loadGeneration;
    private int _statsGeneration;

    /// <summary>供 Avalonia XAML 加载器与设计器使用的无参构造函数（消除 AVLN3001）。</summary>
    public ContainerManagerView()
    {
        InitializeComponent();
        ContainersList.ItemsSource = _visibleContainers;
        OverviewRunningContainersList.ItemsSource = _overviewRunningContainers;
        OverviewRecentEventsList.ItemsSource = _overviewRecentEvents;
        ImagesList.ItemsSource = _visibleImages;
        NetworksList.ItemsSource = _visibleNetworks;
        ProjectsList.ItemsSource = _projects;
        EventsList.ItemsSource = _visibleEvents;

        KeyDown += ContainerManagerView_KeyDown;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void ContainerManagerView_KeyDown(object? sender, KeyEventArgs e)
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
            if (_activePane == "Containers") { ContainerSearchBox.Focus(); ContainerSearchBox.SelectAll(); e.Handled = true; }
            else if (_activePane == "Images") { ImageSearchBox.Focus(); ImageSearchBox.SelectAll(); e.Handled = true; }
            else if (_activePane == "Events") { EventsSearchBox.Focus(); EventsSearchBox.SelectAll(); e.Handled = true; }
        }
        else if (e.Key == Key.Enter && _activePane == "Containers" && ContainersList.SelectedItem is ContainerRowItem row)
        {
            _ = ShowContainerDetailsModalAsync(row.Item);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (_activePane == "Containers" && DeleteButton.IsEnabled) { DeleteButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
            else if (_activePane == "Images" && DeleteImageButton.IsEnabled) { DeleteImageButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
            else if (_activePane == "Networks" && DeleteNetworkButton.IsEnabled) { DeleteNetworkButton_Click(sender, new RoutedEventArgs()); e.Handled = true; }
        }
        else if (e.Key == Key.Escape && e.Source is TextBox tb && !string.IsNullOrEmpty(tb.Text))
        {
            tb.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void ContainersList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row)
        {
            _ = ShowContainerDetailsModalAsync(row.Item);
            e.Handled = true;
        }
    }

    public ContainerManagerView(ConnectedWorkspaceContext workspace, Window hostWindow, Action<string> showToast)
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
        if (section.Kind != WorkspaceSectionKind.ContainerManager)
        {
            return;
        }

        if (section.ContainerPane is { } pane)
        {
            var mapped = pane switch
            {
                ContainerManagerPane.Containers => "Containers",
                ContainerManagerPane.Images => "Images",
                ContainerManagerPane.Networks => "Networks",
                ContainerManagerPane.Projects => "Projects",
                _ => "Overview",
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
            ApplyContainerFilters();
            ApplyImageFilters();
            RebuildNetworksView();
            ApplyEventFilters();
            UpdateOverviewCards();
        });

    private Window? ResolveHostWindow() => _hostWindow ?? TopLevel.GetTopLevel(this) as Window;

    private void NotifyUser(string message, ToastKind kind = ToastKind.Info)
    {
        AppRuntimeServices.Current.ShowToast(message, kind);
    }

    private void UpdatePaneTabs()
    {
        PaneOverviewBtn.Classes.Set("active", _activePane == "Overview");
        PaneContainersBtn.Classes.Set("active", _activePane == "Containers");
        PaneImagesBtn.Classes.Set("active", _activePane == "Images");
        PaneNetworksBtn.Classes.Set("active", _activePane == "Networks");
        PaneProjectsBtn.Classes.Set("active", _activePane == "Projects");
        PaneEventsBtn.Classes.Set("active", _activePane == "Events");

        ContainersToolbar.IsVisible = _activePane == "Containers";
        ImagesToolbar.IsVisible = _activePane == "Images";
        NetworksToolbar.IsVisible = _activePane == "Networks";
        EventsToolbar.IsVisible = _activePane == "Events";
        ContextToolbarHost.IsVisible = _activePane is "Containers" or "Images" or "Networks" or "Events";
        UpdateActionButtons();
    }

    private void HideAllContentPanels()
    {
        LoadingPanel.IsVisible = false;
        ErrorPanel.IsVisible = false;
        EmptyStatePanel.IsVisible = false;
        FilteredEmptyPanel.IsVisible = false;
        OverviewPanel.IsVisible = false;
        ContainersList.IsVisible = false;
        ImagesList.IsVisible = false;
        NetworksSplitGrid.IsVisible = false;
        ProjectsList.IsVisible = false;
        EventsList.IsVisible = false;
    }

    private async Task LoadCurrentPaneAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _loadGeneration);
        HideAllContentPanels();
        LoadingPanel.IsVisible = true;
        UpdateActionButtons();

        try
        {
            var repo = AppRuntimeServices.Current.ContainerRepository;
            var p = _workspace.ActiveConnectionProfile;
            var c = _workspace.Capabilities;
            var s = _workspace.Session;

            switch (_activePane)
            {
                case "Overview":
                {
                    var containersTask = SafeLoadListAsync(() => repo.ListContainersAsync(p, c, s));
                    var imagesTask = SafeLoadListAsync(() => repo.ListImagesAsync(p, c, s));
                    var networksTask = SafeLoadListAsync(() => repo.ListNetworksAsync(p, c, s));
                    var projectsTask = SafeLoadListAsync(() => repo.ListProjectsAsync(p, c, s));
                    var recentEventsTask = SafeLoadListAsync(() => repo.ListEventLogsAsync(p, c, s, limit: 5));

                    await Task.WhenAll(containersTask, imagesTask, networksTask, projectsTask, recentEventsTask);
                    if (generation != _loadGeneration) return;

                    _allContainers = containersTask.Result;
                    _allImages = imagesTask.Result;
                    _allNetworks = networksTask.Result;
                    _recentOverviewEvents = recentEventsTask.Result;
                    _projects.Clear();
                    foreach (var proj in projectsTask.Result) _projects.Add(new ContainerProjectRowItem(proj));

                    HideAllContentPanels();
                    UpdateOverviewCards();
                    OverviewPanel.IsVisible = true;
                    _ = EnrichContainerStatsAsync(_allContainers);
                    break;
                }
                case "Containers":
                {
                    var list = await repo.ListContainersAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _allContainers = list;
                    ApplyContainerFilters();
                    _ = EnrichContainerStatsAsync(_allContainers);
                    break;
                }
                case "Images":
                {
                    var imagesTask = repo.ListImagesAsync(p, c, s);
                    var containersTask = SafeLoadListAsync(() => repo.ListContainersAsync(p, c, s));
                    await Task.WhenAll(imagesTask, containersTask);
                    if (generation != _loadGeneration) return;
                    _allImages = imagesTask.Result;
                    if (containersTask.Result.Count > 0 || _allContainers.Count == 0)
                    {
                        _allContainers = containersTask.Result;
                    }

                    ApplyImageFilters();
                    break;
                }
                case "Networks":
                {
                    var list = await repo.ListNetworksAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _allNetworks = list;
                    RebuildNetworksView();
                    break;
                }
                case "Projects":
                {
                    var list = await repo.ListProjectsAsync(p, c, s);
                    if (generation != _loadGeneration) return;
                    _projects.Clear();
                    foreach (var proj in list) _projects.Add(new ContainerProjectRowItem(proj));
                    HideAllContentPanels();
                    if (_projects.Count == 0)
                    {
                        ShowEmptyState(LocalizationService.Current.GetString("ContainerProjectsEmptyState"));
                    }
                    else
                    {
                        ProjectsList.IsVisible = true;
                    }

                    break;
                }
                case "Events":
                {
                    var logs = await repo.ListEventLogsAsync(p, c, s, limit: 200);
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

    private async Task EnrichContainerStatsAsync(IReadOnlyList<DockerContainerItem> containers)
    {
        if (_workspace is null || _disposed || containers.Count == 0)
        {
            return;
        }

        var statsGen = Interlocked.Increment(ref _statsGeneration);
        var repo = AppRuntimeServices.Current.ContainerRepository;
        var profile = _workspace.ActiveConnectionProfile;
        var capabilities = _workspace.Capabilities;
        var session = _workspace.Session;

        // 1. 并发拉取运行中容器的实时 CPU / 内存占用
        try
        {
            var stats = await repo.GetContainersResourceStatsAsync(profile, capabilities, session, containers);
            if (_disposed || statsGen != _statsGeneration)
            {
                return;
            }

            if (stats.Count > 0)
            {
                _containerStats = stats;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed || statsGen != _statsGeneration) return;
                    foreach (var row in _visibleContainers)
                    {
                        if (stats.TryGetValue(row.Item.Id, out var s)) row.ApplyResourceStats(s);
                    }

                    foreach (var row in _overviewRunningContainers)
                    {
                        if (stats.TryGetValue(row.Item.Id, out var s)) row.ApplyResourceStats(s);
                    }
                });
            }
        }
        catch
        {
            // 实时资源统计失败时静默降级为“—”，不影响容器主列表与总览交互。
        }

        // 2. 真实 DSM Container.list v1 常省略 port_bindings；对运行中且列表无端口信息的容器并发只读补齐详情端口与资源。
        var runningMissingPorts = containers
            .Where(static c => c.IsRunning && c.Ports.Count == 0)
            .Take(16)
            .ToArray();
        if (runningMissingPorts.Length == 0 || _disposed || statsGen != _statsGeneration)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4, 4);
        var detailTasks = runningMissingPorts.Select(async container =>
        {
            await gate.WaitAsync();
            try
            {
                if (_disposed || statsGen != _statsGeneration) return;
                var details = await repo.GetContainerDetailsAsync(profile, capabilities, session, container.Id);
                if (_disposed || statsGen != _statsGeneration) return;

                if (details.Ports.Count > 0 || details.CpuPercent is not null || details.MemoryBytes is not null)
                {
                    var detailStats = details.CpuPercent is not null || details.MemoryBytes is not null
                        ? new DockerContainerResourceStats(container.Id, container.Name, details.CpuPercent, details.MemoryBytes, details.MemoryLimitBytes)
                        : null;

                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_disposed || statsGen != _statsGeneration) return;
                        if (details.Ports.Count > 0)
                        {
                            _enrichedContainerPorts[container.Id] = details.Ports;
                        }

                        foreach (var row in _visibleContainers)
                        {
                            if (!string.Equals(row.Item.Id, container.Id, StringComparison.OrdinalIgnoreCase)) continue;
                            if (details.Ports.Count > 0) row.ApplyPorts(details.Ports);
                            if (detailStats is not null) row.ApplyResourceStats(detailStats);
                        }

                        foreach (var row in _overviewRunningContainers)
                        {
                            if (!string.Equals(row.Item.Id, container.Id, StringComparison.OrdinalIgnoreCase)) continue;
                            if (details.Ports.Count > 0) row.ApplyPorts(details.Ports);
                            if (detailStats is not null) row.ApplyResourceStats(detailStats);
                        }
                    });
                }
            }
            catch
            {
                // 单容器详情补齐失败时静默降级，不影响主界面。
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(detailTasks);
    }

    private void UpdateOverviewCards()
    {
        var l10n = LocalizationService.Current;
        var runningCount = _allContainers.Count(static c => c.IsRunning);
        var stoppedCount = Math.Max(0, _allContainers.Count - runningCount);
        OverviewContainersCountText.Text = $"{runningCount} / {_allContainers.Count}";
        OverviewContainersSubText.Text = l10n.Format("ContainerOverviewContainersSubDetail", runningCount, stoppedCount);

        OverviewImagesCountText.Text = _allImages.Count.ToString(CultureInfo.InvariantCulture);
        var totalImageBytes = _allImages.Sum(static i => Math.Max(0, i.SizeBytes));
        var upgradableCount = _allImages.Count(static i => i.Upgradable);
        OverviewImagesSubText.Text = l10n.Format(
            "ContainerOverviewImagesSubDetail",
            DisplayFormatters.FormatBytes(totalImageBytes),
            upgradableCount);

        OverviewNetworksCountText.Text = _allNetworks.Count.ToString(CultureInfo.InvariantCulture);
        OverviewNetworksSubText.Text = l10n.Format("ContainerOverviewNetworksSub", _allNetworks.Count);

        OverviewProjectsCountText.Text = _projects.Count.ToString(CultureInfo.InvariantCulture);
        OverviewProjectsSubText.Text = l10n.GetString("ContainerOverviewProjectsSub");

        // 总览：运行中容器快捷表
        _overviewRunningContainers.Clear();
        foreach (var c in _allContainers.Where(static c => c.IsRunning))
        {
            _containerStats.TryGetValue(c.Id, out var st);
            _enrichedContainerPorts.TryGetValue(c.Id, out var enrichedPorts);
            _overviewRunningContainers.Add(new ContainerRowItem(c, st, enrichedPorts));
        }

        OverviewRunningTableContainer.IsVisible = _overviewRunningContainers.Count > 0;
        OverviewRunningEmptyText.IsVisible = _overviewRunningContainers.Count == 0;

        // 总览：最近 5 条套件事件
        _overviewRecentEvents.Clear();
        foreach (var ev in _recentOverviewEvents.Take(5))
        {
            _overviewRecentEvents.Add(new ContainerEventRowItem(ev));
        }

        OverviewRecentEventsList.IsVisible = _overviewRecentEvents.Count > 0;
        OverviewRecentEventsEmptyText.IsVisible = _overviewRecentEvents.Count == 0;
    }

    private void ShowEmptyState(string message, string? actionLabel = null)
    {
        HideAllContentPanels();
        EmptyStateText.Text = message;
        EmptyActionButton.IsVisible = !string.IsNullOrWhiteSpace(actionLabel);
        EmptyActionButton.Content = actionLabel ?? string.Empty;
        EmptyStatePanel.IsVisible = true;
    }

    private void ApplyContainerFilters()
    {
        if (_activePane != "Containers") return;

        var keyword = (ContainerSearchBox.Text ?? string.Empty).Trim();
        _visibleContainers.Clear();

        foreach (var item in _allContainers)
        {
            _containerStats.TryGetValue(item.Id, out var st);
            _enrichedContainerPorts.TryGetValue(item.Id, out var enrichedPorts);
            var row = new ContainerRowItem(item, st, enrichedPorts);
            var stateMatches = _containerStatusFilter switch
            {
                "Running" => row.IsRunning,
                "Stopped" => row.IsStopped,
                "Other" => row.IsPausedOrRestarting || row.IsOtherState,
                _ => true,
            };
            if (!stateMatches) continue;

            if (!string.IsNullOrEmpty(keyword) &&
                !item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !item.Image.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !(item.ComposeProject?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            _visibleContainers.Add(row);
        }

        HideAllContentPanels();
        if (_allContainers.Count == 0)
        {
            ShowEmptyState(LocalizationService.Current.GetString("ContainersEmptyState"));
        }
        else if (_visibleContainers.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            ContainersList.IsVisible = true;
        }

        UpdateActionButtons();
    }

    private void ApplyImageFilters()
    {
        if (_activePane != "Images") return;

        var keyword = (ImageSearchBox.Text ?? string.Empty).Trim();
        _visibleImages.Clear();

        foreach (var img in _allImages)
        {
            if (!string.IsNullOrEmpty(keyword) &&
                !img.Repository.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !img.Tags.Any(t => t.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var usedByCount = ContainerImageRowItem.CountContainersUsingImage(img, _allContainers);
            _visibleImages.Add(new ContainerImageRowItem(img, usedByCount));
        }

        HideAllContentPanels();
        if (_allImages.Count == 0)
        {
            ShowEmptyState(
                LocalizationService.Current.GetString("ContainerImagesEmptyState"),
                LocalizationService.Current.GetString("ContainerActionPullImage"));
        }
        else if (_visibleImages.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            ImagesList.IsVisible = true;
        }

        UpdateActionButtons();
    }

    private void RebuildNetworksView()
    {
        if (_activePane != "Networks") return;

        var selectedName = (NetworksList.SelectedItem as ContainerNetworkRowItem)?.Name;
        _visibleNetworks.Clear();
        foreach (var net in _allNetworks)
        {
            _visibleNetworks.Add(new ContainerNetworkRowItem(net));
        }

        HideAllContentPanels();
        if (_visibleNetworks.Count == 0)
        {
            ShowEmptyState(
                LocalizationService.Current.GetString("ContainerNetworksEmptyState"),
                LocalizationService.Current.GetString("ContainerActionCreateNetwork"));
        }
        else
        {
            NetworksSplitGrid.IsVisible = true;
            var toSelect = _visibleNetworks.FirstOrDefault(n => n.Name == selectedName) ?? _visibleNetworks[0];
            NetworksList.SelectedItem = toSelect;
            RenderNetworkDetails(toSelect.Item);
        }

        UpdateActionButtons();
    }

    private void RenderNetworkDetails(DockerNetworkItem? net)
    {
        if (net is null)
        {
            NetworkDetailEmptyText.IsVisible = true;
            NetworkDetailContent.IsVisible = false;
            return;
        }

        NetworkDetailEmptyText.IsVisible = false;
        NetworkDetailContent.IsVisible = true;
        var unknown = LocalizationService.Current.GetString("ContainerUnknownValue");
        NetDetailNameText.Text = net.Name;
        NetDetailDriverText.Text = string.IsNullOrWhiteSpace(net.Driver) ? unknown : net.Driver;
        NetDetailSubnetText.Text = string.IsNullOrWhiteSpace(net.Subnet) ? unknown : net.Subnet;
        NetDetailGatewayText.Text = string.IsNullOrWhiteSpace(net.Gateway) ? unknown : net.Gateway;
        NetDetailIpRangeText.Text = string.IsNullOrWhiteSpace(net.IpRange) ? unknown : net.IpRange;
        NetDetailIpv6Text.Text = net.EnableIpv6
            ? LocalizationService.Current.Format(
                "ContainerNetworkIpv6EnabledFormat",
                string.IsNullOrWhiteSpace(net.Ipv6Subnet) ? unknown : net.Ipv6Subnet,
                string.IsNullOrWhiteSpace(net.Ipv6Gateway) ? unknown : net.Ipv6Gateway)
            : LocalizationService.Current.GetString("ContainerStatusDisabled");

        NetDetailContainersList.ItemsSource = net.Containers;
        NetDetailNoContainersText.IsVisible = net.Containers.Count == 0;
    }

    private void ApplyEventFilters()
    {
        if (_activePane != "Events") return;

        var keyword = (EventsSearchBox.Text ?? string.Empty).Trim();
        _visibleEvents.Clear();

        foreach (var entry in _allEvents)
        {
            var row = new ContainerEventRowItem(entry);
            if (_eventSeverityFilter != "All" && row.SeverityKey != _eventSeverityFilter)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(keyword) &&
                !entry.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !(entry.User?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            _visibleEvents.Add(row);
        }

        HideAllContentPanels();
        if (_allEvents.Count == 0)
        {
            ShowEmptyState(LocalizationService.Current.GetString("ContainerEventsEmptyState"));
        }
        else if (_visibleEvents.Count == 0)
        {
            FilteredEmptyPanel.IsVisible = true;
        }
        else
        {
            EventsList.IsVisible = true;
        }
    }

    private void UpdateActionButtons()
    {
        var enabled = !_isMutating;
        RefreshButton.IsEnabled = enabled;

        var selectedContainer = _activePane == "Containers" ? ContainersList.SelectedItem as ContainerRowItem : null;
        StartButton.IsEnabled = enabled && selectedContainer is { CanStart: true };
        StopButton.IsEnabled = enabled && selectedContainer is { CanStop: true };
        RestartButton.IsEnabled = enabled && selectedContainer is not null;
        LogsButton.IsEnabled = enabled && selectedContainer is not null;
        DetailsButton.IsEnabled = enabled && selectedContainer is not null;
        DeleteButton.IsEnabled = enabled && selectedContainer is not null;

        var selectedImage = _activePane == "Images" ? ImagesList.SelectedItem as ContainerImageRowItem : null;
        PullImageButton.IsEnabled = enabled;
        DeleteImageButton.IsEnabled = enabled && selectedImage is not null;

        var selectedNet = _activePane == "Networks" ? NetworksList.SelectedItem as ContainerNetworkRowItem : null;
        CreateNetworkButton.IsEnabled = enabled;
        DeleteNetworkButton.IsEnabled = enabled && selectedNet is not null;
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

    private void ReportMutationResult(MutationResult result, string successKey)
    {
        switch (result.Status)
        {
            case MutationResultStatus.ConfirmedSuccess:
                NotifyUser(LocalizationService.Current.GetString(successKey), ToastKind.Success);
                break;
            case MutationResultStatus.PermissionDenied:
                NotifyUser(LocalizationService.Current.GetString("ErrorPermissionDenied"), ToastKind.Error);
                break;
            case MutationResultStatus.Unsupported:
                NotifyUser(LocalizationService.Current.GetString("ErrorApiUnavailable"), ToastKind.Warning);
                break;
            case MutationResultStatus.ConfirmedFailure:
                var failKey = !string.IsNullOrWhiteSpace(result.LocalizationKey) ? result.LocalizationKey : "ErrorUnknown";
                NotifyUser(LocalizationService.Current.GetString(failKey), ToastKind.Error);
                break;
            case MutationResultStatus.SubmittedButUnverified:
                NotifyUser(LocalizationService.Current.GetString("ContainerActionSubmitted"), ToastKind.Info);
                break;
            default:
                NotifyUser(LocalizationService.Current.GetString(successKey), ToastKind.Info);
                break;
        }
    }

    private void PaneTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || _activePane == tag) return;
        _activePane = tag;
        UpdatePaneTabs();
        Control? target = tag switch
        {
            "Overview" => OverviewPanel,
            "Containers" => ContainersList,
            "Images" => ImagesList,
            "Networks" => NetworksSplitGrid,
            "Projects" => ProjectsList,
            "Events" => EventsList,
            _ => null,
        };
        MotionTransitions.AnimateEnter(target, slideY: 7, durationMs: 175);
        _ = LoadCurrentPaneAsync();
    }

    private void QuickJump_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _activePane = tag;
        UpdatePaneTabs();
        _ = LoadCurrentPaneAsync();
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) => _ = LoadCurrentPaneAsync();

    private void EmptyActionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePane == "Images") PullImageButton_Click(sender, e);
        else if (_activePane == "Networks") CreateNetworkButton_Click(sender, e);
    }

    private void ResetFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePane == "Containers")
        {
            ContainerSearchBox.Text = string.Empty;
            _containerStatusFilter = "All";
            UpdateContainerFilterChips();
            ApplyContainerFilters();
        }
        else if (_activePane == "Images")
        {
            ImageSearchBox.Text = string.Empty;
            ApplyImageFilters();
        }
        else if (_activePane == "Events")
        {
            EventsSearchBox.Text = string.Empty;
            _eventSeverityFilter = "All";
            UpdateEventFilterChips();
            ApplyEventFilters();
        }
    }

    private void ContainerSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyContainerFilters();
    private void ImageSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyImageFilters();
    private void EventsSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyEventFilters();

    private void ContainerFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _containerStatusFilter = tag;
        UpdateContainerFilterChips();
        ApplyContainerFilters();
    }

    private void UpdateContainerFilterChips()
    {
        FilterAllBtn.Classes.Set("active", _containerStatusFilter == "All");
        FilterRunningBtn.Classes.Set("active", _containerStatusFilter == "Running");
        FilterStoppedBtn.Classes.Set("active", _containerStatusFilter == "Stopped");
        FilterOtherBtn.Classes.Set("active", _containerStatusFilter == "Other");
    }

    private void EventFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _eventSeverityFilter = tag;
        UpdateEventFilterChips();
        ApplyEventFilters();
    }

    private void UpdateEventFilterChips()
    {
        EventFilterAllBtn.Classes.Set("active", _eventSeverityFilter == "All");
        EventFilterInfoBtn.Classes.Set("active", _eventSeverityFilter == "Info");
        EventFilterWarnBtn.Classes.Set("active", _eventSeverityFilter == "Warning");
        EventFilterErrBtn.Classes.Set("active", _eventSeverityFilter == "Error");
    }

    private void ContainersList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateActionButtons();
    private void ImagesList_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void NetworksList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var selected = NetworksList.SelectedItem as ContainerNetworkRowItem;
        RenderNetworkDetails(selected?.Item);
        UpdateActionButtons();
    }

    private void StartButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = ControlContainerAsync(row.Item, "start");
    }

    private void StopButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = ControlContainerAsync(row.Item, "stop");
    }

    private void RestartButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = ControlContainerAsync(row.Item, "restart");
    }

    private void LogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = ShowContainerLogsModalAsync(row.Item);
    }

    private void DetailsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = ShowContainerDetailsModalAsync(row.Item);
    }

    private void DeleteButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ContainersList.SelectedItem is ContainerRowItem row) _ = DeleteContainerWithConfirmAsync(row.Item);
    }

    private void RowStopButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DockerContainerItem item }) _ = ControlContainerAsync(item, "stop");
    }

    private void RowRestartButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DockerContainerItem item }) _ = ControlContainerAsync(item, "restart");
    }

    private void RowLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DockerContainerItem item }) _ = ShowContainerLogsModalAsync(item);
    }

    private void RowDetailsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DockerContainerItem item }) _ = ShowContainerDetailsModalAsync(item);
    }

    private void ContextStart_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = ControlContainerAsync(item, "start");
    }

    private void ContextStop_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = ControlContainerAsync(item, "stop");
    }

    private void ContextRestart_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = ControlContainerAsync(item, "restart");
    }

    private void ContextLogs_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = ShowContainerLogsModalAsync(item);
    }

    private void ContextDetails_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = ShowContainerDetailsModalAsync(item);
    }

    private void ContextDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerContainerItem item }) _ = DeleteContainerWithConfirmAsync(item);
    }

    private void DeleteImageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ImagesList.SelectedItem is ContainerImageRowItem row) _ = DeleteImageWithConfirmAsync(row.Item);
    }

    private void ContextDeleteImage_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerImageItem item }) _ = DeleteImageWithConfirmAsync(item);
    }

    private void DeleteNetworkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (NetworksList.SelectedItem is ContainerNetworkRowItem row) _ = DeleteNetworkWithConfirmAsync(row.Item);
    }

    private void ContextDeleteNetwork_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: DockerNetworkItem item }) _ = DeleteNetworkWithConfirmAsync(item);
    }

    private async Task ControlContainerAsync(DockerContainerItem item, string action)
    {
        if (_workspace is null || _isMutating) return;

        if (action is "stop" or "restart")
        {
            if (ResolveHostWindow() is not { } owner) return;
            var l10n = LocalizationService.Current;
            var isStop = action == "stop";
            var actionLabel = l10n.GetString(isStop ? "ContainersStopButton.Content" : "ContainersRestartButton.Content");
            var title = $"{actionLabel} — {item.Name}";
            var message = $"{actionLabel} · {l10n.GetString("ContainersPaneContainers.Content")}: {item.Name}{Environment.NewLine}{l10n.GetString("ContainerFieldImage")}: {item.Image}";
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                title,
                message,
                actionLabel,
                l10n.GetString("ActionCancel"),
                isDestructive: isStop);
            if (!confirmed) return;
        }

        var successKey = action switch
        {
            "start" => "ContainerStartedToast",
            "stop" => "ContainerStoppedToast",
            _ => "ContainerRestartedToast",
        };
        await RunMutationAsync(
            () => AppRuntimeServices.Current.ContainerRepository.ControlContainerAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Name, action),
            successKey);
    }

    private async Task DeleteContainerWithConfirmAsync(DockerContainerItem item)
    {
        if (_workspace is null || _isMutating || ResolveHostWindow() is not { } owner) return;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("ContainersDeleteConfirmTitle"),
            LocalizationService.Current.Format("ContainersDeleteConfirmMessage", item.Name),
            LocalizationService.Current.GetString("ActionDelete"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.ContainerRepository.DeleteContainerAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Name),
            "ContainerDeletedToast");
    }

    private async Task DeleteImageWithConfirmAsync(DockerImageItem item)
    {
        if (_workspace is null || _isMutating || ResolveHostWindow() is not { } owner) return;
        var tag = item.Tags.FirstOrDefault() ?? string.Empty;
        var label = string.IsNullOrEmpty(tag) ? item.Repository : $"{item.Repository}:{tag}";
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("ContainerDeleteImageConfirmTitle"),
            LocalizationService.Current.Format("ContainerDeleteImageConfirmMessage", label),
            LocalizationService.Current.GetString("ActionDelete"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.ContainerRepository.DeleteImageAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Repository, tag, item.Id),
            "ContainerImageDeletedToast");
    }

    private async Task DeleteNetworkWithConfirmAsync(DockerNetworkItem item)
    {
        if (_workspace is null || _isMutating || ResolveHostWindow() is not { } owner) return;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            LocalizationService.Current.GetString("ContainerDeleteNetworkConfirmTitle"),
            LocalizationService.Current.Format("ContainerDeleteNetworkConfirmMessage", item.Name),
            LocalizationService.Current.GetString("ActionDelete"),
            LocalizationService.Current.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed) return;

        await RunMutationAsync(
            () => AppRuntimeServices.Current.ContainerRepository.DeleteNetworkAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Name),
            "ContainerNetworkDeletedToast");
    }
}
