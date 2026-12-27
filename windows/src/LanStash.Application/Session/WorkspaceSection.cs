namespace LanStash.Application.Session;

public enum PhotoWorkspacePage
{
    Timeline,
    Folders,
    Albums,
    Sharing,
    People,
    Places,
    Tags,
    Maintenance,
}

public enum ContainerManagerPane
{
    Containers,
    Images,
    Networks,
    Projects,
}

public enum VirtualMachineManagerPane
{
    VirtualMachines,
    Networks,
    Images,
    Protection,
    Events,
}

/// <summary>
/// 对齐 macOS NasAdministrationView 的 NAS 管理全量 21 个页面（概览 + 20 个管理子页）。
/// </summary>
public enum NasAdminPane
{
    Overview,
    Storage,
    ExternalStorage,
    Zram,
    FileServices,
    Terminal,
    Network,
    Interfaces,
    Hardware,
    PowerSchedule,
    RemoteAccess,
    Security,
    Region,
    Ddns,
    Packages,
    Tasks,
    Accounts,
    ShareAccess,
    Processes,
    Logs,
    Connections,
}

public enum WorkspaceSectionKind
{
    Files,
    Recycle,
    Photos,
    Favorites,
    Recent,
    RemoteLocations,
    SharedLinks,
    Transfers,
    Chat,
    NasSettings,
    DownloadStation,
    ContainerManager,
    VirtualMachineManager,
    Settings,
}

/// <summary>
/// 与 macOS WorkspaceSection 1:1 对齐的 14 个主工作区分区及全模块子页路由。
/// </summary>
public sealed record WorkspaceSection(
    WorkspaceSectionKind Kind,
    string? Path = null,
    PhotoWorkspacePage? PhotoPage = null,
    ContainerManagerPane? ContainerPane = null,
    VirtualMachineManagerPane? VmPane = null,
    NasAdminPane? NasAdminPage = null)
{
    public static IReadOnlyList<WorkspaceSectionKind> FileSubSectionKinds { get; } =
    [
        WorkspaceSectionKind.Recycle,
        WorkspaceSectionKind.Favorites,
        WorkspaceSectionKind.Recent,
        WorkspaceSectionKind.RemoteLocations,
        WorkspaceSectionKind.SharedLinks,
    ];

    public static IReadOnlyList<PhotoWorkspacePage> AllPhotoPages { get; } = Enum.GetValues<PhotoWorkspacePage>();

    public static IReadOnlyList<ContainerManagerPane> AllContainerPanes { get; } = Enum.GetValues<ContainerManagerPane>();

    public static IReadOnlyList<VirtualMachineManagerPane> AllVirtualMachinePanes { get; } = Enum.GetValues<VirtualMachineManagerPane>();

    public static IReadOnlyList<NasAdminPane> AllNasAdminPanes { get; } = Enum.GetValues<NasAdminPane>();

    public static WorkspaceSection Files(string path = "/") => new(WorkspaceSectionKind.Files, Path: path);
    public static WorkspaceSection Recycle(string path = "/") => new(WorkspaceSectionKind.Recycle, Path: path);
    public static WorkspaceSection Photos(PhotoWorkspacePage page = PhotoWorkspacePage.Timeline) => new(WorkspaceSectionKind.Photos, PhotoPage: page);
    public static WorkspaceSection Favorites() => new(WorkspaceSectionKind.Favorites);
    public static WorkspaceSection Recent() => new(WorkspaceSectionKind.Recent);
    public static WorkspaceSection RemoteLocations() => new(WorkspaceSectionKind.RemoteLocations);
    public static WorkspaceSection SharedLinks() => new(WorkspaceSectionKind.SharedLinks);
    public static WorkspaceSection Transfers() => new(WorkspaceSectionKind.Transfers);
    public static WorkspaceSection Chat() => new(WorkspaceSectionKind.Chat);
    public static WorkspaceSection NasSettings(NasAdminPane pane = NasAdminPane.Overview) => new(WorkspaceSectionKind.NasSettings, NasAdminPage: pane);
    public static WorkspaceSection DownloadStation() => new(WorkspaceSectionKind.DownloadStation);
    public static WorkspaceSection ContainerManager(ContainerManagerPane pane = ContainerManagerPane.Containers) => new(WorkspaceSectionKind.ContainerManager, ContainerPane: pane);
    public static WorkspaceSection VirtualMachineManager(VirtualMachineManagerPane pane = VirtualMachineManagerPane.VirtualMachines) => new(WorkspaceSectionKind.VirtualMachineManager, VmPane: pane);
    public static WorkspaceSection Settings() => new(WorkspaceSectionKind.Settings);

    public PhotoWorkspacePage EffectivePhotoPage => PhotoPage ?? PhotoWorkspacePage.Timeline;
    public ContainerManagerPane EffectiveContainerPane => ContainerPane ?? ContainerManagerPane.Containers;
    public VirtualMachineManagerPane EffectiveVmPane => VmPane ?? VirtualMachineManagerPane.VirtualMachines;
    public NasAdminPane EffectiveNasAdminPane => NasAdminPage ?? NasAdminPane.Overview;

    public bool BelongsToFileModule => Kind is
        WorkspaceSectionKind.Files or
        WorkspaceSectionKind.Recycle or
        WorkspaceSectionKind.Favorites or
        WorkspaceSectionKind.Recent or
        WorkspaceSectionKind.RemoteLocations or
        WorkspaceSectionKind.SharedLinks;

    public bool BelongsToPhotosModule => Kind == WorkspaceSectionKind.Photos;
    public bool BelongsToContainerModule => Kind == WorkspaceSectionKind.ContainerManager;
    public bool BelongsToVmModule => Kind == WorkspaceSectionKind.VirtualMachineManager;
    public bool BelongsToNasAdminModule => Kind == WorkspaceSectionKind.NasSettings;

    /// <summary>
    /// 解析侧边栏按钮 Tag 字符串（支持 "Photos:Albums"、"Containers:Images"、"Vms:Networks"、"NasAdmin:Packages" 等子页格式）。
    /// </summary>
    public static WorkspaceSection ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return Files();
        }

        var trimmed = tag.Trim();
        var colonIndex = trimmed.IndexOf(':');
        if (colonIndex > 0)
        {
            var module = trimmed[..colonIndex];
            var sub = trimmed[(colonIndex + 1)..];
            if (module.Equals("Photos", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<PhotoWorkspacePage>(sub, ignoreCase: true, out var photoPage))
            {
                return Photos(photoPage);
            }

            if ((module.Equals("ContainerManager", StringComparison.OrdinalIgnoreCase) ||
                 module.Equals("Containers", StringComparison.OrdinalIgnoreCase)) &&
                Enum.TryParse<ContainerManagerPane>(sub, ignoreCase: true, out var containerPane))
            {
                return ContainerManager(containerPane);
            }

            if ((module.Equals("VirtualMachineManager", StringComparison.OrdinalIgnoreCase) ||
                 module.Equals("Vms", StringComparison.OrdinalIgnoreCase)) &&
                Enum.TryParse<VirtualMachineManagerPane>(sub, ignoreCase: true, out var vmPane))
            {
                return VirtualMachineManager(vmPane);
            }

            if ((module.Equals("NasSettings", StringComparison.OrdinalIgnoreCase) ||
                 module.Equals("NasAdmin", StringComparison.OrdinalIgnoreCase)) &&
                Enum.TryParse<NasAdminPane>(sub, ignoreCase: true, out var adminPane))
            {
                return NasSettings(adminPane);
            }

            if (module.Equals("Files", StringComparison.OrdinalIgnoreCase))
            {
                return Files(string.IsNullOrWhiteSpace(sub) ? "/" : sub);
            }

            if (module.Equals("Recycle", StringComparison.OrdinalIgnoreCase))
            {
                return Recycle(string.IsNullOrWhiteSpace(sub) ? "/" : sub);
            }
        }

        return trimmed switch
        {
            "Files" => Files(),
            "Favorites" => Favorites(),
            "Recent" => Recent(),
            "RemoteLocations" => RemoteLocations(),
            "SharedLinks" => SharedLinks(),
            "Recycle" => Recycle(),
            "Photos" => Photos(),
            "Chat" => Chat(),
            "DownloadStation" => DownloadStation(),
            "ContainerManager" => ContainerManager(),
            "VirtualMachineManager" => VirtualMachineManager(),
            "NasSettings" => NasSettings(),
            "Transfers" => Transfers(),
            "Settings" => Settings(),
            _ => Files(),
        };
    }
}
