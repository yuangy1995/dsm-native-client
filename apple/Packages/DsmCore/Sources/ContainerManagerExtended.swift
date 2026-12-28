import DsmLocalization
import Foundation

/// 容器端口映射条目，对齐 DSM `port_bindings` 结构。
public struct ContainerPortBinding: Identifiable, Equatable, Hashable, Sendable {
    public var id: String { "\(hostPort):\(containerPort)/\(protocolType)" }
    /// `0` 表示自动分配本机端口。
    public var hostPort: Int
    public var containerPort: Int
    /// 协议类型：tcp 或 udp。
    public var protocolType: String

    public init(hostPort: Int = 0, containerPort: Int = 80, protocolType: String = "tcp") {
        self.hostPort = hostPort
        self.containerPort = containerPort
        self.protocolType = protocolType
    }
}

/// 容器存储卷映射条目，对齐 DSM `volume_bindings` 结构。
public struct ContainerVolumeBinding: Identifiable, Equatable, Hashable, Sendable {
    public var id: String { "\(hostPath):\(mountPoint):\(accessType)" }
    public var hostPath: String
    public var mountPoint: String
    /// 访问模式：rw 或 ro。
    public var accessType: String
    public var isDirectory: Bool

    public init(hostPath: String, mountPoint: String, accessType: String = "rw", isDirectory: Bool = true) {
        self.hostPath = hostPath
        self.mountPoint = mountPoint
        self.accessType = accessType
        self.isDirectory = isDirectory
    }
}

/// 容器环境变量条目。
public struct ContainerEnvVariable: Identifiable, Equatable, Hashable, Sendable {
    public var id: String { key }
    public var key: String
    public var value: String

    public init(key: String, value: String) {
        self.key = key
        self.value = value
    }
}

/// 容器网络绑定摘要。
public struct ContainerNetworkBinding: Identifiable, Equatable, Hashable, Sendable {
    public var id: String { name }
    public var name: String
    public var driver: String

    public init(name: String, driver: String = "bridge") {
        self.name = name
        self.driver = driver
    }
}

/// 容器链接条目。
public struct ContainerLinkBinding: Identifiable, Equatable, Hashable, Sendable {
    public var id: String { "\(containerName):\(alias)" }
    public var containerName: String
    public var alias: String

    public init(containerName: String, alias: String) {
        self.containerName = containerName
        self.alias = alias
    }
}

/// 容器创建、编辑与复制使用的完整配置模型。
public struct ContainerProfileConfiguration: Equatable, Sendable {
    public var name: String
    public var image: String
    public var command: String
    /// DSM CPU 优先级：0（低）、50（中）、90（高）或 10。
    public var cpuPriority: Int
    /// 内存上限（字节）；`0` 表示不限制。
    public var memoryLimitBytes: Int64
    public var enableRestartPolicy: Bool
    public var privileged: Bool
    public var useHostNetwork: Bool
    public var enablePublishAllPorts: Bool
    public var portBindings: [ContainerPortBinding]
    public var volumeBindings: [ContainerVolumeBinding]
    public var envVariables: [ContainerEnvVariable]
    public var networks: [ContainerNetworkBinding]
    public var links: [ContainerLinkBinding]
    public var capAdd: [String]
    public var capDrop: [String]
    public var enableWebShortcut: Bool
    public var webShortcutURL: String

    public init(
        name: String = "",
        image: String = "",
        command: String = "",
        cpuPriority: Int = 50,
        memoryLimitBytes: Int64 = 0,
        enableRestartPolicy: Bool = false,
        privileged: Bool = false,
        useHostNetwork: Bool = false,
        enablePublishAllPorts: Bool = false,
        portBindings: [ContainerPortBinding] = [],
        volumeBindings: [ContainerVolumeBinding] = [],
        envVariables: [ContainerEnvVariable] = [],
        networks: [ContainerNetworkBinding] = [ContainerNetworkBinding(name: "bridge", driver: "bridge")],
        links: [ContainerLinkBinding] = [],
        capAdd: [String] = [],
        capDrop: [String] = [],
        enableWebShortcut: Bool = false,
        webShortcutURL: String = ""
    ) {
        self.name = name
        self.image = image
        self.command = command
        self.cpuPriority = cpuPriority
        self.memoryLimitBytes = memoryLimitBytes
        self.enableRestartPolicy = enableRestartPolicy
        self.privileged = privileged
        self.useHostNetwork = useHostNetwork
        self.enablePublishAllPorts = enablePublishAllPorts
        self.portBindings = portBindings
        self.volumeBindings = volumeBindings
        self.envVariables = envVariables
        self.networks = networks
        self.links = links
        self.capAdd = capAdd
        self.capDrop = capDrop
        self.enableWebShortcut = enableWebShortcut
        self.webShortcutURL = webShortcutURL
    }
}

/// 单容器完整详情（组合 `details` 运行态与 `profile` 配置态）。
public struct ContainerDetail: Equatable, Sendable {
    public let id: String
    public let name: String
    public let image: String
    public let status: String
    public let isRunning: Bool
    public let isPaused: Bool
    public let isRestarting: Bool
    public let isPackageManaged: Bool
    public let isExporting: Bool
    public let createdAt: Date?
    public let startedAt: Date?
    public let finishedAt: Date?
    public let exitCode: Int?
    public let restartCount: Int?
    public let pid: Int?
    public let ipAddress: String?
    public let macAddress: String?
    public let hostname: String?
    public let workingDirectory: String?
    public let memoryBytes: Int64?
    public let memoryPercent: Double?
    public let labels: [String: String]
    public let profile: ContainerProfileConfiguration

    public init(
        id: String,
        name: String,
        image: String,
        status: String,
        isRunning: Bool,
        isPaused: Bool = false,
        isRestarting: Bool = false,
        isPackageManaged: Bool = false,
        isExporting: Bool = false,
        createdAt: Date? = nil,
        startedAt: Date? = nil,
        finishedAt: Date? = nil,
        exitCode: Int? = nil,
        restartCount: Int? = nil,
        pid: Int? = nil,
        ipAddress: String? = nil,
        macAddress: String? = nil,
        hostname: String? = nil,
        workingDirectory: String? = nil,
        memoryBytes: Int64? = nil,
        memoryPercent: Double? = nil,
        labels: [String: String] = [:],
        profile: ContainerProfileConfiguration
    ) {
        self.id = id
        self.name = name
        self.image = image
        self.status = status
        self.isRunning = isRunning
        self.isPaused = isPaused
        self.isRestarting = isRestarting
        self.isPackageManaged = isPackageManaged
        self.isExporting = isExporting
        self.createdAt = createdAt
        self.startedAt = startedAt
        self.finishedAt = finishedAt
        self.exitCode = exitCode
        self.restartCount = restartCount
        self.pid = pid
        self.ipAddress = ipAddress
        self.macAddress = macAddress
        self.hostname = hostname
        self.workingDirectory = workingDirectory
        self.memoryBytes = memoryBytes
        self.memoryPercent = memoryPercent
        self.labels = labels
        self.profile = profile
    }
}

/// 单个容器的实时性能指标。
public struct ContainerLiveStat: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let cpuPercent: Double
    public let memoryUsageBytes: Int64
    public let memoryLimitBytes: Int64
    public let networkRxBytes: Int64
    public let networkTxBytes: Int64
    public let processCount: Int

    public init(
        id: String,
        name: String,
        cpuPercent: Double,
        memoryUsageBytes: Int64,
        memoryLimitBytes: Int64,
        networkRxBytes: Int64 = 0,
        networkTxBytes: Int64 = 0,
        processCount: Int = 0
    ) {
        self.id = id
        self.name = name
        self.cpuPercent = cpuPercent
        self.memoryUsageBytes = memoryUsageBytes
        self.memoryLimitBytes = memoryLimitBytes
        self.networkRxBytes = networkRxBytes
        self.networkTxBytes = networkTxBytes
        self.processCount = processCount
    }
}

/// 容器内部运行进程条目。
public struct ContainerProcess: Identifiable, Equatable, Sendable {
    public var id: String { "\(pid)-\(command)" }
    public let pid: String
    public let command: String
    public let cpuPercent: Double
    public let memoryBytes: Int64
    public let memoryPercent: Double
    public let startedAt: String

    public init(
        pid: String,
        command: String,
        cpuPercent: Double,
        memoryBytes: Int64,
        memoryPercent: Double,
        startedAt: String
    ) {
        self.pid = pid
        self.command = command
        self.cpuPercent = cpuPercent
        self.memoryBytes = memoryBytes
        self.memoryPercent = memoryPercent
        self.startedAt = startedAt
    }
}

/// 单容器日志条目。
public struct ContainerLogEntry: Identifiable, Equatable, Sendable {
    public let id: String
    public let createdAt: String
    public let stream: String
    public let text: String

    public init(id: String, createdAt: String, stream: String, text: String) {
        self.id = id
        self.createdAt = createdAt
        self.stream = stream
        self.text = text
    }
}

/// 单容器日志分页结果。
public struct ContainerLogPage: Equatable, Sendable {
    public let total: Int
    public let offset: Int
    public let limit: Int
    public let entries: [ContainerLogEntry]

    public init(total: Int, offset: Int, limit: Int, entries: [ContainerLogEntry]) {
        self.total = total
        self.offset = offset
        self.limit = limit
        self.entries = entries
    }
}

/// 容器交互式终端会话项。
public struct ContainerTerminalTab: Identifiable, Equatable, Sendable {
    public let id: String
    public var title: String

    public init(id: String, title: String) {
        self.id = id
        self.title = title
    }
}

/// 容器终端事件流。
public enum ContainerTerminalEvent: Sendable {
    case tabsUpdated([ContainerTerminalTab])
    case attached(ttyID: String)
    case output(ttyID: String, text: String)
    case closed(ttyID: String?, message: String?)
}

/// 容器交互式终端原生 WebSocket 会话协议（对应 `/docker/ws`）。
public protocol ContainerTerminalSession: AnyObject, Sendable {
    var events: AsyncStream<ContainerTerminalEvent> { get }
    func start() async throws
    func createTerminal(command: String) async throws
    func attach(ttyID: String, force: Bool) async throws
    func sendInput(_ text: String) async throws
    func resize(rows: Int, cols: Int) async throws
    func renameTerminal(ttyID: String, title: String) async throws
    func deleteTerminal(ttyID: String) async throws
    func close() async
}

/// Compose 项目共享目录检测结果。
public struct ContainerProjectShareInfo: Equatable, Sendable {
    public let composePath: String
    public let existingContent: String
    public let hasExistingComposeFile: Bool

    public init(composePath: String, existingContent: String, hasExistingComposeFile: Bool) {
        self.composePath = composePath
        self.existingContent = existingContent
        self.hasExistingComposeFile = hasExistingComposeFile
    }
}

/// Compose 项目详情。
public struct ContainerProjectDetail: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let status: String
    public let state: String
    public let sharePath: String
    public let volumePath: String
    public let content: String
    public let containerIDs: [String]
    public let isPackageManaged: Bool
    public let enableServicePortal: Bool
    public let servicePortalName: String
    public let servicePortalPort: Int
    public let servicePortalProtocol: String
    public let createdAt: Date?
    public let updatedAt: Date?

    public init(
        id: String,
        name: String,
        status: String,
        state: String = "",
        sharePath: String,
        volumePath: String = "",
        content: String,
        containerIDs: [String] = [],
        isPackageManaged: Bool = false,
        enableServicePortal: Bool = false,
        servicePortalName: String = "",
        servicePortalPort: Int = 0,
        servicePortalProtocol: String = "",
        createdAt: Date? = nil,
        updatedAt: Date? = nil
    ) {
        self.id = id
        self.name = name
        self.status = status
        self.state = state
        self.sharePath = sharePath
        self.volumePath = volumePath
        self.content = content
        self.containerIDs = containerIDs
        self.isPackageManaged = isPackageManaged
        self.enableServicePortal = enableServicePortal
        self.servicePortalName = servicePortalName
        self.servicePortalPort = servicePortalPort
        self.servicePortalProtocol = servicePortalProtocol
        self.createdAt = createdAt
        self.updatedAt = updatedAt
    }
}

/// Compose 项目新建请求。
public struct ContainerProjectCreation: Equatable, Sendable {
    public var name: String
    public var sharePath: String
    public var content: String
    public var enableServicePortal: Bool
    public var servicePortalName: String
    public var servicePortalPort: Int
    public var servicePortalProtocol: String

    public init(
        name: String,
        sharePath: String,
        content: String,
        enableServicePortal: Bool = false,
        servicePortalName: String = "",
        servicePortalPort: Int = 0,
        servicePortalProtocol: String = "http"
    ) {
        self.name = name
        self.sharePath = sharePath
        self.content = content
        self.enableServicePortal = enableServicePortal
        self.servicePortalName = servicePortalName
        self.servicePortalPort = servicePortalPort
        self.servicePortalProtocol = servicePortalProtocol
    }
}

/// Compose 项目流式控制动作。
public enum ContainerProjectAction: String, CaseIterable, Sendable {
    case build = "build_stream"
    case start = "start_stream"
    case stop = "stop_stream"
    case restart = "restart_stream"
    case clean = "clean_stream"
}

/// 映像注册表条目。
public struct ContainerRegistryEntry: Identifiable, Equatable, Sendable {
    public var id: String { name }
    public var name: String
    public var url: String
    public var isDefaultSynology: Bool
    public var isCurrent: Bool
    public var enableMirror: Bool
    public var mirrorURLs: [String]
    public var enableTrustSelfSigned: Bool
    public var username: String

    public init(
        name: String,
        url: String,
        isDefaultSynology: Bool = false,
        isCurrent: Bool = false,
        enableMirror: Bool = false,
        mirrorURLs: [String] = [],
        enableTrustSelfSigned: Bool = false,
        username: String = ""
    ) {
        self.name = name
        self.url = url
        self.isDefaultSynology = isDefaultSynology
        self.isCurrent = isCurrent
        self.enableMirror = enableMirror
        self.mirrorURLs = mirrorURLs
        self.enableTrustSelfSigned = enableTrustSelfSigned
        self.username = username
    }
}

/// 映像注册表新建或编辑草稿。
public struct ContainerRegistryDraft: Equatable, Sendable {
    public var name: String
    public var url: String
    public var enableMirror: Bool
    public var mirrorURLs: [String]
    public var enableTrustSelfSigned: Bool
    public var username: String
    public var password: String
    public var handleMirrorChange: Bool

    public init(
        name: String = "",
        url: String = "",
        enableMirror: Bool = false,
        mirrorURLs: [String] = [],
        enableTrustSelfSigned: Bool = false,
        username: String = "",
        password: String = "",
        handleMirrorChange: Bool = false
    ) {
        self.name = name
        self.url = url
        self.enableMirror = enableMirror
        self.mirrorURLs = mirrorURLs
        self.enableTrustSelfSigned = enableTrustSelfSigned
        self.username = username
        self.password = password
        self.handleMirrorChange = handleMirrorChange
    }
}

/// 映像仓库快照。
public struct ContainerRegistrySnapshot: Equatable, Sendable {
    public let currentRegistryName: String
    public let registries: [ContainerRegistryEntry]

    public init(currentRegistryName: String, registries: [ContainerRegistryEntry]) {
        self.currentRegistryName = currentRegistryName
        self.registries = registries
    }
}

public extension ServiceManagementRepository {
    private static func containerExtendedUnavailable() -> AppError {
        AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("shared.2096260091060844")
        )
    }

    func loadContainerDetail(name: String) async throws -> ContainerDetail {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerStats() async throws -> [ContainerLiveStat] {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerProcesses(name: String) async throws -> [ContainerProcess] {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerLogs(
        name: String,
        level: String?,
        keyword: String,
        sortDescending: Bool,
        offset: Int,
        limit: Int
    ) async throws -> ContainerLogPage {
        throw Self.containerExtendedUnavailable()
    }

    func exportContainerLogs(
        name: String,
        format: String,
        level: String?,
        keyword: String
    ) async throws -> Data {
        throw Self.containerExtendedUnavailable()
    }

    func forceStopContainers(ids: [String]) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func createContainer(
        _ profile: ContainerProfileConfiguration,
        runInstantly: Bool
    ) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func updateContainer(
        originalName: String,
        profile: ContainerProfileConfiguration
    ) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func resetContainer(name: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func exportContainerProfile(name: String, dsmPath: String?) async throws -> Data {
        throw Self.containerExtendedUnavailable()
    }

    func exportContainerArchive(name: String, dsmPath: String?) async throws -> Data {
        throw Self.containerExtendedUnavailable()
    }

    func openContainerTerminal(name: String) async throws -> any ContainerTerminalSession {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerNetworkCandidates() async throws -> [String] {
        throw Self.containerExtendedUnavailable()
    }

    func updateContainerNetworkMembers(networkName: String, containers: [String]) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerProjectShareInfo(path: String) async throws -> ContainerProjectShareInfo {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerProjectDetail(id: String) async throws -> ContainerProjectDetail {
        throw Self.containerExtendedUnavailable()
    }

    func createContainerProject(_ request: ContainerProjectCreation) async throws -> ContainerProjectDetail {
        throw Self.containerExtendedUnavailable()
    }

    func updateContainerProject(id: String, content: String) async throws -> ContainerProjectDetail {
        throw Self.containerExtendedUnavailable()
    }

    func runContainerProjectAction(
        id: String,
        action: ContainerProjectAction,
        onOutput: @escaping @Sendable (String) async -> Void
    ) async throws -> String {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerProjectLog(id: String) async throws -> String {
        throw Self.containerExtendedUnavailable()
    }

    func deleteContainerProject(id: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func upgradeContainerImage(
        repository: String,
        onProgress: @escaping @Sendable (String) async -> Void
    ) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func pruneContainerImages() async throws {
        throw Self.containerExtendedUnavailable()
    }

    func exportContainerImage(repository: String, tag: String, dsmPath: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func importContainerImage(dsmPath: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func loadContainerRegistries() async throws -> ContainerRegistrySnapshot {
        throw Self.containerExtendedUnavailable()
    }

    func selectContainerRegistry(name: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func createContainerRegistry(_ draft: ContainerRegistryDraft) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func updateContainerRegistry(_ draft: ContainerRegistryDraft) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func deleteContainerRegistry(name: String) async throws {
        throw Self.containerExtendedUnavailable()
    }

    func exportContainerActivityLogs(format: String, level: String?, keyword: String) async throws -> Data {
        throw Self.containerExtendedUnavailable()
    }
}
