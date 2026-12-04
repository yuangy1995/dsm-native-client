import DsmCore
import DsmNetwork
import Foundation
import Observation

/// 页面数据保鲜：新鲜窗口内切回直接复用内存；超过窗口先展示旧数据，再在后台静默刷新。
struct MobileFreshness: Equatable {
    enum Action: Equatable {
        /// 从未加载，需要首次加载（可显示加载状态）。
        case load
        /// 仍在新鲜窗口内，直接复用，不发请求。
        case reuse
        /// 已过期：保持旧画面，后台静默刷新，不显示全屏加载。
        case refreshInBackground
    }

    static let standardWindow: TimeInterval = 45
    static let chatWindow: TimeInterval = 15

    private(set) var loadedAt: Date?

    func action(window: TimeInterval = Self.standardWindow, now: Date = Date()) -> Action {
        guard let loadedAt else { return .load }
        return now.timeIntervalSince(loadedAt) < window ? .reuse : .refreshInBackground
    }

    mutating func markLoaded(now: Date = Date()) { loadedAt = now }

    mutating func invalidate() { loadedAt = nil }
}

/// 一台已连接 NAS 的工作区上下文：账号身份、各模块仓库、可用模块、页面可见性与保鲜记录。
///
/// - 各模块每次发请求时读取 `files`、`photos` 等仓库属性，不要长期持有旧实例：
///   路线热切换（局域网 ↔ 外网/中转）会原地替换仓库并递增 `connectionRevision`，页面状态保持不变。
/// - 隐藏页面（`isVisible(_:)` 为假）应暂停周期轮询。
@MainActor
@Observable
final class MobileWorkspaceContext: Identifiable {
    /// 设备配置编号。
    nonisolated let id: UUID
    private(set) var workspace: MobileWorkspace
    private(set) var files: DsmFileRepository
    private(set) var photos: SynologyPhotosRepository
    private(set) var services: DsmServiceManagementRepository
    private(set) var chat: DsmChatRepository
    private(set) var nas: DsmNasAdministrationRepository
    /// 路线热切换次数；依赖地址的缓存（例如缩略图地址）可据此重建。
    private(set) var connectionRevision = 0

    let toasts: LSToastCenter
    let network: MobileNetworkMonitor
    let tasks: MobileTaskCenter
    /// 用于跨 NAS 选择器：获取其他在线 NAS 或静默登录已保存的 NAS。
    private(set) weak var session: MobileSessionModel?

    /// 经权限确认的可选模块（文件与设置始终可用）。
    private(set) var authorizedModules: Set<MobileModule> = []
    private(set) var isLoadingModules = false
    private(set) var moduleLookupFailed = false

    /// 当前展示的一级页面；工作区未激活或 App 在后台时为 `nil`。
    private(set) var visibleModule: MobileModule?
    private(set) var isActive = false
    private(set) var isForeground = true

    @ObservationIgnored private var accessReader: MobileModuleAccessReader
    @ObservationIgnored private var accessTask: Task<Void, Never>?
    @ObservationIgnored private var freshness: [String: MobileFreshness] = [:]
    @ObservationIgnored private var modulesLoaded = false

    init(workspace: MobileWorkspace, toasts: LSToastCenter, network: MobileNetworkMonitor, tasks: MobileTaskCenter,
         session: MobileSessionModel?) throws {
        id = workspace.profile.id
        self.workspace = workspace
        let repositories = try Self.makeRepositories(workspace)
        files = repositories.files
        photos = repositories.photos
        services = repositories.services
        chat = repositories.chat
        nas = repositories.nas
        accessReader = repositories.access
        self.toasts = toasts
        self.network = network
        self.tasks = tasks
        self.session = session
    }

    var profile: NasProfile { workspace.profile }
    var identity: MobileWorkspaceIdentity { MobileWorkspaceIdentity(workspace.profile) }

    /// 按固定顺序列出当前账号可用的一级模块（含设置）。
    var availableModules: [MobileModule] { MobileModule.allCases.filter(isAvailable) }

    func isAvailable(_ module: MobileModule) -> Bool {
        !module.requiresAuthorization || authorizedModules.contains(module)
    }

    /// 页面是否正被用户看到；为假时暂停轮询。
    func isVisible(_ module: MobileModule) -> Bool { isActive && isForeground && visibleModule == module }

    // MARK: - 保鲜

    func freshnessAction(for key: String, window: TimeInterval = MobileFreshness.standardWindow,
                         now: Date = Date()) -> MobileFreshness.Action {
        (freshness[key] ?? MobileFreshness()).action(window: window, now: now)
    }

    func markFresh(_ key: String, now: Date = Date()) { freshness[key, default: MobileFreshness()].markLoaded(now: now) }

    func invalidateFreshness(_ key: String? = nil) {
        if let key { freshness[key] = nil } else { freshness.removeAll() }
    }

    // MARK: - 生命周期（由会话与外壳调用）

    func activate() {
        guard !isActive else { return }
        isActive = true
        if !modulesLoaded { refreshModuleAccessInBackground() }
    }

    /// 离开该工作区：释放页面状态相关记录，停止权限读取。会话与仓库仍保持在线。
    func deactivate() {
        isActive = false
        visibleModule = nil
        freshness.removeAll()
        accessTask?.cancel()
        accessTask = nil
        isLoadingModules = false
    }

    func setVisibleModule(_ module: MobileModule?) { visibleModule = module }

    func setForeground(_ foreground: Bool) { isForeground = foreground }

    func refreshModuleAccessInBackground() {
        accessTask?.cancel()
        accessTask = Task { [weak self] in await self?.refreshModuleAccess() }
    }

    /// 重新读取权限，只过滤入口，不清空已打开页面的数据。
    func refreshModuleAccess() async {
        let reader = accessReader
        isLoadingModules = true
        let snapshot = await reader.read()
        guard !Task.isCancelled else { return }
        authorizedModules = snapshot.allowed
        moduleLookupFailed = snapshot.lookupFailed
        isLoadingModules = false
        modulesLoaded = true
    }

    /// 路线热切换：保留身份与页面状态，原地替换连接地址与仓库。
    func updateConnection(_ updated: MobileWorkspace) throws {
        guard updated.profile.id == id else { return }
        let repositories = try Self.makeRepositories(updated)
        workspace = updated
        files = repositories.files
        photos = repositories.photos
        services = repositories.services
        chat = repositories.chat
        nas = repositories.nas
        accessReader = repositories.access
        connectionRevision += 1
    }

    func tearDown() {
        deactivate()
        authorizedModules = []
        modulesLoaded = false
    }

#if DEBUG
    /// 界面测试专用：直接授权模块，不读取 NAS 权限。
    func grantModulesForUITesting(_ modules: Set<MobileModule>) {
        authorizedModules = modules
        modulesLoaded = true
    }
#endif

    private typealias Repositories = (files: DsmFileRepository, photos: SynologyPhotosRepository,
                                      services: DsmServiceManagementRepository, chat: DsmChatRepository,
                                      nas: DsmNasAdministrationRepository, access: MobileModuleAccessReader)

    private static func makeRepositories(_ workspace: MobileWorkspace) throws -> Repositories {
        let profile = workspace.connection, capabilities = workspace.capabilities, session = workspace.session
        // 权限刷新不清空照片页正在使用的对象权限与预览缓存，因此单独创建只读实例。
        let photoAccess = try SynologyPhotosRepository(profile: profile, capabilities: capabilities, session: session)
        let privileges = try DsmDesktopAppPrivilegesService(profile: profile, transport: URLSessionTransport(
            expectedHost: profile.host,
            pinnedCertificateSHA256: profile.pinnedCertificateSHA256,
            requiresSystemCertificateTrust: DsmQuickConnectResolver.isTrustedRelayHost(profile.host)
        ))
        return (
            files: try DsmFileRepository(profile: profile, capabilities: capabilities, session: session),
            photos: try SynologyPhotosRepository(profile: profile, capabilities: capabilities, session: session,
                                                 deletionEnabled: true),
            services: try DsmServiceManagementRepository(profile: profile, capabilities: capabilities, session: session,
                                                         containerNetworkCreationEnabled: true),
            chat: try DsmChatRepository(profile: profile, capabilities: capabilities, session: session),
            nas: try DsmNasAdministrationRepository(profile: profile, capabilities: capabilities, session: session),
            access: MobileModuleAccessReader(capabilities: capabilities,
                                             readPrivileges: { try await privileges.read(capabilities: capabilities, session: session) },
                                             readPhotoAccess: { _ = try await photoAccess.access() })
        )
    }
}
