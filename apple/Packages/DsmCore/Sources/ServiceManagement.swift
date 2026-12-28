import DsmLocalization
import Foundation

public enum ServiceContractSource: String, Equatable, Sendable {
    case official
    case internalAPI
}

public struct DownloadStationTask: Identifiable, Equatable, Sendable {
    public let id: String
    public let title: String
    public let status: String
    public let sizeBytes: Int64?
    public let downloadedBytes: Int64?
    public let uploadedBytes: Int64?
    public let downloadBytesPerSecond: Int64?
    public let uploadBytesPerSecond: Int64?
    public let destination: String?
    public let errorDescription: String?

    public init(
        id: String,
        title: String,
        status: String,
        sizeBytes: Int64? = nil,
        downloadedBytes: Int64? = nil,
        uploadedBytes: Int64? = nil,
        downloadBytesPerSecond: Int64? = nil,
        uploadBytesPerSecond: Int64? = nil,
        destination: String? = nil,
        errorDescription: String? = nil
    ) {
        self.id = id
        self.title = title
        self.status = status
        self.sizeBytes = sizeBytes
        self.downloadedBytes = downloadedBytes
        self.uploadedBytes = uploadedBytes
        self.downloadBytesPerSecond = downloadBytesPerSecond
        self.uploadBytesPerSecond = uploadBytesPerSecond
        self.destination = destination
        self.errorDescription = errorDescription
    }

    public var progress: Double? {
        guard let sizeBytes, sizeBytes > 0, let downloadedBytes, downloadedBytes >= 0 else { return nil }
        return min(1, max(0, Double(downloadedBytes) / Double(sizeBytes)))
    }

    public var remainingSeconds: TimeInterval? {
        guard status.lowercased() == "downloading", let sizeBytes, sizeBytes > 0,
              let downloadedBytes, downloadedBytes >= 0,
              let downloadBytesPerSecond, downloadBytesPerSecond > 0 else { return nil }
        return max(0, (Double(sizeBytes) - Double(downloadedBytes)) / Double(downloadBytesPerSecond))
    }

    public var shareRatio: Double? {
        guard let downloadedBytes, downloadedBytes > 0,
              let uploadedBytes, uploadedBytes >= 0 else { return nil }
        return Double(uploadedBytes) / Double(downloadedBytes)
    }
}

public struct DownloadStationSnapshot: Equatable, Sendable {
    public let source: ServiceContractSource
    public let tasks: [DownloadStationTask]
    public let hasActivitySummary: Bool
    public let hasBTSearch: Bool
    public let downloadBytesPerSecond: Int64
    public let uploadBytesPerSecond: Int64
    public let emuleDownloadBytesPerSecond: Int64
    public let emuleUploadBytesPerSecond: Int64
    public let defaultDestination: String?
    /// 完整分页已结束才为 true；旧摘要和内部备用快照不得作为对象不存在的证据。
    public let isComplete: Bool
    public let statistics: DownloadStationStatistics?

    public init(
        source: ServiceContractSource,
        tasks: [DownloadStationTask],
        hasActivitySummary: Bool = false,
        hasBTSearch: Bool = false,
        downloadBytesPerSecond: Int64 = 0,
        uploadBytesPerSecond: Int64 = 0,
        emuleDownloadBytesPerSecond: Int64 = 0,
        emuleUploadBytesPerSecond: Int64 = 0,
        defaultDestination: String? = nil,
        isComplete: Bool = false,
        statistics: DownloadStationStatistics? = nil
    ) {
        self.source = source
        self.tasks = tasks
        self.hasActivitySummary = hasActivitySummary
        self.hasBTSearch = hasBTSearch
        self.downloadBytesPerSecond = downloadBytesPerSecond
        self.uploadBytesPerSecond = uploadBytesPerSecond
        self.emuleDownloadBytesPerSecond = emuleDownloadBytesPerSecond
        self.emuleUploadBytesPerSecond = emuleUploadBytesPerSecond
        self.defaultDestination = defaultDestination
        self.isComplete = isComplete
        self.statistics = statistics ?? (hasActivitySummary ? DownloadStationStatistics(
            downloadBytesPerSecond: downloadBytesPerSecond,
            uploadBytesPerSecond: uploadBytesPerSecond,
            emuleDownloadBytesPerSecond: emuleDownloadBytesPerSecond,
            emuleUploadBytesPerSecond: emuleUploadBytesPerSecond
        ) : nil)
    }
}

/// Download Station 公开接口可读取和修改的服务器设置。
/// `0` 表示不限速，单位均为 KB/s。
public struct DownloadStationSettings: Equatable, Sendable {
    public var defaultDestination: String
    public var isEMuleEnabled: Bool
    public var isAutoExtractEnabled: Bool
    public var btDownloadLimit: Int
    public var btUploadLimit: Int
    public var httpDownloadLimit: Int
    public var ftpDownloadLimit: Int
    public var nzbDownloadLimit: Int
    public var emuleDownloadLimit: Int
    public var emuleUploadLimit: Int
    public var isScheduleEnabled: Bool
    public var isEMuleScheduleEnabled: Bool

    public init(
        defaultDestination: String = "",
        isEMuleEnabled: Bool = false,
        isAutoExtractEnabled: Bool = false,
        btDownloadLimit: Int = 0,
        btUploadLimit: Int = 0,
        httpDownloadLimit: Int = 0,
        ftpDownloadLimit: Int = 0,
        nzbDownloadLimit: Int = 0,
        emuleDownloadLimit: Int = 0,
        emuleUploadLimit: Int = 0,
        isScheduleEnabled: Bool = false,
        isEMuleScheduleEnabled: Bool = false
    ) {
        self.defaultDestination = defaultDestination
        self.isEMuleEnabled = isEMuleEnabled
        self.isAutoExtractEnabled = isAutoExtractEnabled
        self.btDownloadLimit = btDownloadLimit
        self.btUploadLimit = btUploadLimit
        self.httpDownloadLimit = httpDownloadLimit
        self.ftpDownloadLimit = ftpDownloadLimit
        self.nzbDownloadLimit = nzbDownloadLimit
        self.emuleDownloadLimit = emuleDownloadLimit
        self.emuleUploadLimit = emuleUploadLimit
        self.isScheduleEnabled = isScheduleEnabled
        self.isEMuleScheduleEnabled = isEMuleScheduleEnabled
    }
}

public enum DownloadStationTaskAction: String, Sendable {
    case pause
    case resume
    case finish
}

public struct DownloadTaskControlRequest: Equatable, Sendable {
    public let task: DownloadStationTask
    public let action: DownloadStationTaskAction

    public init(task: DownloadStationTask, action: DownloadStationTaskAction) {
        self.task = task
        self.action = action
    }
}

public struct DownloadTaskControlOutcome: Equatable, Sendable {
    public let result: MutationResult
    public let taskID: String
    public let task: DownloadStationTask?

    public init(result: MutationResult, taskID: String, task: DownloadStationTask?) {
        self.result = result
        self.taskID = taskID
        self.task = task
    }
}

public struct DownloadTaskCreateRequest: Equatable, Sendable {
    public let uri: String
    public let destination: String?

    public init(uri: String, destination: String?) {
        self.uri = uri
        self.destination = destination
    }
}

public struct DownloadTaskFileCreateRequest: Equatable, Sendable {
    public let fileURL: URL
    public let destination: String?
    public let unzipPassword: String?

    public init(fileURL: URL, destination: String?, unzipPassword: String? = nil) {
        self.fileURL = fileURL
        self.destination = destination
        self.unzipPassword = unzipPassword
    }
}

public struct DownloadTaskCreateOutcome: Equatable, Sendable {
    public let result: MutationResult
    public let taskID: String?
    public let task: DownloadStationTask?
    /// 官方成功回执只证明添加请求已被接受，不证明下载完成或特定任务的归属。
    public let requestAccepted: Bool

    public init(result: MutationResult, taskID: String?, task: DownloadStationTask?, requestAccepted: Bool = false) {
        self.result = result
        self.taskID = taskID
        self.task = task
        self.requestAccepted = requestAccepted
    }
}

public struct DownloadBTSearchModule: Identifiable, Equatable, Sendable {
    public let id: String
    public let title: String
    public let isEnabled: Bool

    public init(id: String, title: String, isEnabled: Bool) {
        self.id = id
        self.title = title
        self.isEnabled = isEnabled
    }
}

public struct DownloadBTSearchCategory: Identifiable, Equatable, Sendable {
    public let id: String
    public let title: String

    public init(id: String, title: String) {
        self.id = id
        self.title = title
    }
}

public struct DownloadBTSearchCatalog: Equatable, Sendable {
    public let modules: [DownloadBTSearchModule]
    public let categories: [DownloadBTSearchCategory]

    public init(
        modules: [DownloadBTSearchModule],
        categories: [DownloadBTSearchCategory]
    ) {
        self.modules = modules
        self.categories = categories
    }
}

public enum DownloadBTSearchModuleScope: Equatable, Sendable {
    case all
    case enabled
    case selected([String])
}

public enum DownloadBTSearchSort: String, CaseIterable, Equatable, Sendable {
    case title
    case size
    case date
    case peers
    case provider
    case seeds
    case leeches = "leechs"
}

public enum DownloadBTSearchDirection: String, CaseIterable, Equatable, Sendable {
    case ascending = "asc"
    case descending = "desc"
}

/// Download Station BT 搜索输入只应驻留在界面/进程内存中，不进入持久化状态。
public struct DownloadBTSearchRequest: Equatable, Sendable {
    public let keyword: String
    public let moduleScope: DownloadBTSearchModuleScope
    public let categoryID: String?
    public let sort: DownloadBTSearchSort
    public let direction: DownloadBTSearchDirection
    public let titleFilter: String

    public init(
        keyword: String,
        moduleScope: DownloadBTSearchModuleScope = .enabled,
        categoryID: String? = nil,
        sort: DownloadBTSearchSort = .seeds,
        direction: DownloadBTSearchDirection = .descending,
        titleFilter: String = ""
    ) {
        self.keyword = keyword
        self.moduleScope = moduleScope
        self.categoryID = categoryID
        self.sort = sort
        self.direction = direction
        self.titleFilter = titleFilter
    }
}

public struct DownloadBTSearchResult: Identifiable, Equatable, Sendable {
    public var id: String { downloadURI }
    public let title: String
    public let sizeBytes: Int64?
    public let listedAt: String?
    public let downloadURI: String
    public let externalLink: String?
    public let peers: Int?
    public let seeds: Int?
    public let leeches: Int?
    public let provider: String?

    public init(
        title: String,
        sizeBytes: Int64? = nil,
        listedAt: String? = nil,
        downloadURI: String,
        externalLink: String? = nil,
        peers: Int? = nil,
        seeds: Int? = nil,
        leeches: Int? = nil,
        provider: String? = nil
    ) {
        self.title = title
        self.sizeBytes = sizeBytes
        self.listedAt = listedAt
        self.downloadURI = downloadURI
        self.externalLink = externalLink
        self.peers = peers
        self.seeds = seeds
        self.leeches = leeches
        self.provider = provider
    }
}

public struct ContainerInstance: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let image: String
    public let project: String?
    public let status: String
    public let cpuUsage: Double?
    public let memoryBytes: Int64?
    public let createdAt: Date?

    public init(
        id: String,
        name: String,
        image: String,
        project: String? = nil,
        status: String,
        cpuUsage: Double? = nil,
        memoryBytes: Int64? = nil,
        createdAt: Date? = nil
    ) {
        self.id = id
        self.name = name
        self.image = image
        self.project = project
        self.status = status
        self.cpuUsage = cpuUsage
        self.memoryBytes = memoryBytes
        self.createdAt = createdAt
    }
}

public struct ContainerImage: Identifiable, Equatable, Sendable {
    public let id: String
    public let repository: String
    public let tag: String
    public let sizeBytes: Int64?
    public let createdAt: Date?
    public let isInUse: Bool
    // 只有官方 tags 清单建立的标签行才具备可写原始身份；旧摘要仍可只读展示。
    public let sourceImageID: String?

    public static func selectionID(imageID: String, repository: String, tag: String) -> String {
        [imageID, repository, tag].map { "\($0.utf8.count):\($0)" }.joined()
    }

    public init(
        id: String,
        repository: String,
        tag: String,
        sizeBytes: Int64? = nil,
        createdAt: Date? = nil,
        isInUse: Bool = false,
        sourceImageID: String? = nil
    ) {
        self.id = id
        self.repository = repository
        self.tag = tag
        self.sizeBytes = sizeBytes
        self.createdAt = createdAt
        self.isInUse = isInUse
        self.sourceImageID = sourceImageID
    }
}

public struct ContainerRegistryImage: Identifiable, Equatable, Sendable {
    public var id: String { "\(registry)/\(name)" }
    public let name: String
    public let registry: String
    public let description: String?
    public let starCount: Int
    public let isOfficial: Bool
    public let isAutomated: Bool
    public let isTrusted: Bool

    public init(
        name: String,
        registry: String,
        description: String? = nil,
        starCount: Int = 0,
        isOfficial: Bool = false,
        isAutomated: Bool = false,
        isTrusted: Bool = false
    ) {
        self.name = name
        self.registry = registry
        self.description = description
        self.starCount = starCount
        self.isOfficial = isOfficial
        self.isAutomated = isAutomated
        self.isTrusted = isTrusted
    }
}

public struct ContainerNetwork: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let driver: String
    public let connectedContainerCount: Int
    public let subnet: String?
    public let gateway: String?
    public let isIPv6Enabled: Bool?
    public let connectedContainerNames: [String]?
    public let ipRange: String?

    public init(
        id: String, name: String, driver: String, connectedContainerCount: Int = 0,
        subnet: String? = nil, gateway: String? = nil, isIPv6Enabled: Bool? = nil,
        connectedContainerNames: [String]? = nil, ipRange: String? = nil
    ) {
        self.id = id
        self.name = name
        self.driver = driver
        self.connectedContainerCount = connectedContainerCount
        self.subnet = subnet
        self.gateway = gateway
        self.isIPv6Enabled = isIPv6Enabled
        self.connectedContainerNames = connectedContainerNames
        self.ipRange = ipRange
    }

    public var canDelete: Bool {
        connectedContainerCount == 0 && !["bridge", "host", "none"].contains(name)
    }
}

public struct ContainerProject: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let status: String
    public let containerCount: Int

    public init(id: String, name: String, status: String, containerCount: Int = 0) {
        self.id = id
        self.name = name
        self.status = status
        self.containerCount = containerCount
    }
}

public struct ServiceEvent: Identifiable, Equatable, Sendable {
    public let id: String
    public let timestamp: Date?
    public let level: String
    public let user: String?
    public let message: String

    public init(id: String, timestamp: Date?, level: String, user: String?, message: String) {
        self.id = id
        self.timestamp = timestamp
        self.level = level
        self.user = user
        self.message = message
    }
}

public enum ContainerManagerSection: String, Hashable, Sendable {
    case images
    case networks
    case projects
    case logs
}

public struct ContainerManagerSnapshot: Equatable, Sendable {
    public let containers: [ContainerInstance]
    public let images: [ContainerImage]
    public let networks: [ContainerNetwork]
    public let projects: [ContainerProject]
    public let events: [ServiceEvent]
    public let unavailableSections: Set<ContainerManagerSection>
    public let failedSections: Set<ContainerManagerSection>
    public let canCreateNetworks: Bool

    public init(
        containers: [ContainerInstance],
        images: [ContainerImage],
        networks: [ContainerNetwork],
        projects: [ContainerProject],
        events: [ServiceEvent],
        unavailableSections: Set<ContainerManagerSection> = [],
        failedSections: Set<ContainerManagerSection> = [],
        canCreateNetworks: Bool = false
    ) {
        self.containers = containers
        self.images = images
        self.networks = networks
        self.projects = projects
        self.events = events
        self.unavailableSections = unavailableSections
        self.failedSections = failedSections
        self.canCreateNetworks = canCreateNetworks
    }
}

public enum ContainerAction: String, Codable, CaseIterable, Sendable {
    case start
    case stop
    case restart
}

/// 公开与已记录内部 VMM 的启动策略；开启与恢复原状态不能合并为布尔值。
public enum VirtualMachineStartupBehavior: Int, CaseIterable, Sendable {
    case off = 0
    case restorePreviousState = 1
    case powerOn = 2

    public var localizationKey: String {
        switch self {
        case .off: "virtual-machine.startup.off"
        case .restorePreviousState: "virtual-machine.startup.restore"
        case .powerOn: "virtual-machine.startup.on"
        }
    }
}

public struct VirtualMachine: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let status: String
    public let description: String?
    public let hostID: String?
    public let host: String?
    public let storageID: String?
    public let cpuCount: Int?
    public let memoryBytes: Int64?
    public let storageBytes: Int64?
    public let ipAddress: String?
    public let keyboardLayout: String?
    public let autoStart: Bool
    public let cpuWeight: Int?
    public let startupBehavior: VirtualMachineStartupBehavior?

    public init(
        id: String,
        name: String,
        status: String,
        description: String? = nil,
        hostID: String? = nil,
        host: String? = nil,
        storageID: String? = nil,
        cpuCount: Int? = nil,
        memoryBytes: Int64? = nil,
        storageBytes: Int64? = nil,
        ipAddress: String? = nil,
        keyboardLayout: String? = nil,
        autoStart: Bool = false,
        cpuWeight: Int? = nil,
        startupBehavior: VirtualMachineStartupBehavior? = nil
    ) {
        self.id = id
        self.name = name
        self.status = status
        self.description = description
        self.hostID = hostID
        self.host = host
        self.storageID = storageID
        self.cpuCount = cpuCount
        self.memoryBytes = memoryBytes
        self.storageBytes = storageBytes
        self.ipAddress = ipAddress
        self.keyboardLayout = keyboardLayout
        self.autoStart = startupBehavior.map { $0 != .off } ?? autoStart
        self.cpuWeight = cpuWeight
        self.startupBehavior = startupBehavior
    }
}

public struct VirtualizationResource: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let status: String?
    public let detail: String?
    public let hostID: String?
    public let hostName: String?
    public let allocatedBytes: Int64?
    public let capacityBytes: Int64?

    public init(
        id: String,
        name: String,
        status: String? = nil,
        detail: String? = nil,
        hostID: String? = nil,
        hostName: String? = nil,
        allocatedBytes: Int64? = nil,
        capacityBytes: Int64? = nil
    ) {
        self.id = id
        self.name = name
        self.status = status
        self.detail = detail
        self.hostID = hostID
        self.hostName = hostName
        self.allocatedBytes = allocatedBytes
        self.capacityBytes = capacityBytes
    }
}

public struct VirtualMachineNetworkUpdate: Equatable, Sendable {
    public let name: String

    public init(name: String) {
        self.name = name
    }
}

public enum VirtualMachineManagerSection: String, Hashable, Sendable {
    case hosts
    case storages
    case networks
    case images
    case protection
    case logs
}

public enum VirtualMachineOperatingSystem: String, CaseIterable, Identifiable, Sendable {
    case windows
    case linux
    case other

    public var id: Self { self }
}

public enum VirtualMachineFirmware: String, CaseIterable, Identifiable, Sendable {
    case legacy
    case uefi

    public var id: Self { self }
}

public struct VirtualMachineCreation: Equatable, Sendable {
    public let name: String
    public let operatingSystem: VirtualMachineOperatingSystem
    public let storageID: String
    public let networkID: String
    public let bootImageID: String?
    public let cpuCount: Int
    public let memoryMiB: Int
    public let diskGiB: Int
    public let description: String?
    public let firmware: VirtualMachineFirmware
    public let autoStart: Bool
    public let powerOnAfterCreation: Bool
    public let startupBehavior: VirtualMachineStartupBehavior

    public init(
        name: String,
        operatingSystem: VirtualMachineOperatingSystem,
        storageID: String,
        networkID: String,
        bootImageID: String? = nil,
        cpuCount: Int,
        memoryMiB: Int,
        diskGiB: Int,
        description: String? = nil,
        firmware: VirtualMachineFirmware = .legacy,
        autoStart: Bool = false,
        powerOnAfterCreation: Bool = false,
        startupBehavior: VirtualMachineStartupBehavior? = nil
    ) {
        self.name = name
        self.operatingSystem = operatingSystem
        self.storageID = storageID
        self.networkID = networkID
        self.bootImageID = bootImageID
        self.cpuCount = cpuCount
        self.memoryMiB = memoryMiB
        self.diskGiB = diskGiB
        self.description = description
        self.firmware = firmware
        self.autoStart = (startupBehavior ?? (autoStart ? .powerOn : .off)) != .off
        self.powerOnAfterCreation = powerOnAfterCreation
        self.startupBehavior = startupBehavior ?? (autoStart ? .powerOn : .off)
    }
}

public struct VirtualMachineUpdate: Equatable, Sendable {
    public let name: String?
    public let description: String?
    public let cpuCount: Int?
    public let memoryMiB: Int?
    public let cpuWeight: Int?
    public let autoStart: Bool?
    public let startupBehavior: VirtualMachineStartupBehavior?

    public init(
        name: String? = nil,
        description: String? = nil,
        cpuCount: Int? = nil,
        memoryMiB: Int? = nil,
        cpuWeight: Int? = nil,
        autoStart: Bool? = nil,
        startupBehavior: VirtualMachineStartupBehavior? = nil
    ) {
        self.name = name
        self.description = description
        self.cpuCount = cpuCount
        self.memoryMiB = memoryMiB
        self.cpuWeight = cpuWeight
        self.autoStart = autoStart
        self.startupBehavior = startupBehavior ?? autoStart.map { $0 ? .powerOn : .off }
    }
}

public struct VirtualMachineManagerSnapshot: Equatable, Sendable {
    public let source: ServiceContractSource
    public let machines: [VirtualMachine]
    public let hosts: [VirtualizationResource]
    public let storages: [VirtualizationResource]
    public let networks: [VirtualizationResource]
    public let images: [VirtualizationResource]
    public let protectionPlans: [VirtualizationResource]
    public let protectionSchedulePolicies: [VirtualizationResource]
    public let protectionRetentionPolicies: [VirtualizationResource]
    public let events: [ServiceEvent]
    public let unavailableSections: Set<VirtualMachineManagerSection>
    public let failedSections: Set<VirtualMachineManagerSection>

    public init(
        source: ServiceContractSource,
        machines: [VirtualMachine],
        hosts: [VirtualizationResource],
        storages: [VirtualizationResource],
        networks: [VirtualizationResource],
        images: [VirtualizationResource],
        protectionPlans: [VirtualizationResource],
        protectionSchedulePolicies: [VirtualizationResource] = [],
        protectionRetentionPolicies: [VirtualizationResource] = [],
        events: [ServiceEvent],
        unavailableSections: Set<VirtualMachineManagerSection> = [],
        failedSections: Set<VirtualMachineManagerSection> = []
    ) {
        self.source = source
        self.machines = machines
        self.hosts = hosts
        self.storages = storages
        self.networks = networks
        self.images = images
        self.protectionPlans = protectionPlans
        self.protectionSchedulePolicies = protectionSchedulePolicies
        self.protectionRetentionPolicies = protectionRetentionPolicies
        self.events = events
        self.unavailableSections = unavailableSections
        self.failedSections = failedSections
    }
}

public enum VirtualMachinePowerAction: String, Hashable, Sendable {
    case powerOn
    case shutdown
    case powerOff
    case restart
}

/// 三个套件的统一管理契约。公开 API 优先，内部接口必须由实现层逐项能力发现。
public protocol ServiceManagementRepository: Sendable {
    func loadDownloadStation() async throws -> DownloadStationSnapshot
    func createDownloadTask(uri: String, destination: String?) async throws
    func createDownloadTaskResult(
        _ request: DownloadTaskCreateRequest
    ) async throws -> DownloadTaskCreateOutcome
    func createDownloadTaskFileResult(
        _ request: DownloadTaskFileCreateRequest
    ) async throws -> DownloadTaskCreateOutcome
    func loadDownloadBTSearchCatalog() async throws -> DownloadBTSearchCatalog
    func searchDownloadBT(
        _ request: DownloadBTSearchRequest
    ) async throws -> [DownloadBTSearchResult]
    func createDownloadTask(
        fileURL: URL,
        destination: String?,
        unzipPassword: String?
    ) async throws
    func loadDownloadStationSettings() async throws -> DownloadStationSettings
    func saveDownloadStationSettings(_ settings: DownloadStationSettings) async throws
    var supportsDownloadFinishSeeding: Bool { get }
    func controlDownloadTasks(ids: [String], action: DownloadStationTaskAction) async throws
    func controlDownloadTaskResult(
        _ request: DownloadTaskControlRequest
    ) async throws -> DownloadTaskControlOutcome
    // removeData 为历史兼容参数名；实际映射 force_complete，true 表示结束并移出未完成文件，不是删除数据。
    func deleteDownloadTasks(ids: [String], removeData: Bool) async throws
    func deleteDownloadTasksResult(ids: [String], removeData: Bool) async throws -> MutationResult
    func loadDownloadTaskDetails(id: String) async throws -> DownloadStationTaskDetails
    func changeDownloadTaskDestination(task: DownloadStationTask, destination: String) async throws -> MutationResult
    func loadDownloadRSSSites() async throws -> [DownloadRSSSite]
    func loadDownloadRSSFeeds(siteID: Int) async throws -> [DownloadRSSFeed]
    func refreshDownloadRSSSite(_ site: DownloadRSSSite) async throws -> DownloadRSSRefreshReceipt
    func createDownloadTasksBatch(uris: [String], destination: String?, username: String?, password: String?) async throws
    func loadDownloadTaskBTFiles(taskID: String) async throws -> [DownloadBTFileEntry]
    func updateDownloadTaskBTFiles(taskID: String, indices: [Int], wanted: Bool?, priority: String?) async throws
    func loadDownloadTaskBTTrackers(taskID: String) async throws -> [DownloadBTTrackerEntry]
    func addDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws
    func deleteDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws
    func addDownloadRSSFeed(url: String, username: String?, password: String?) async throws
    func deleteDownloadRSSFeeds(ids: [Int]) async throws
    func refreshAllDownloadRSSFeeds() async throws
    func listDownloadRSSFilters(feedID: Int) async throws -> [DownloadRSSFilterRule]
    func saveDownloadRSSFilter(_ rule: DownloadRSSFilterRule) async throws
    func deleteDownloadRSSFilters(ids: [Int]) async throws
    func testDownloadRSSFilter(match: String, notMatch: String, isRegex: Bool, testString: String) async throws -> Bool
    func loadDownloadAdvancedSettings() async throws -> DownloadAdvancedSettings
    func saveDownloadAdvancedSettings(_ settings: DownloadAdvancedSettings) async throws
    func toggleDownloadBTSearchPlugins(_ plugins: [DownloadBTSearchModule]) async throws

    func loadContainerManager() async throws -> ContainerManagerSnapshot
    func controlContainers(ids: [String], action: ContainerAction) async throws
    func loadContainerControlStates() async throws -> [ContainerControlState]
    func controlContainer(_ target: ContainerControlState, action: ContainerAction,
                          observer: @escaping ContainerControlObserver) async throws
    func deleteContainers(ids: [String]) async throws
    func deleteContainersResult(ids: [String]) async throws -> MutationResult
    func searchContainerImages(query: String) async throws -> [ContainerRegistryImage]
    func loadContainerImageTags(repository: String) async throws -> [String]
    func pullContainerImage(repository: String, tag: String) async throws
    func canStartContainerImagePull() async -> Bool
    func startContainerImagePull(_ request: ContainerImagePullRequest) async throws -> ContainerImagePullProgress
    func startContainerImagePull(_ request: ContainerImagePullRequest, observer: @escaping ContainerImagePullObserver) async throws -> ContainerImagePullProgress
    func restoreContainerImagePull(_ recovery: ContainerImagePullRecovery) async throws -> ContainerImagePullProgress
    func loadContainerImagePulls() async throws -> [ContainerImagePullProgress]
    func reviewContainerImagePull(id: UUID) async throws -> ContainerImagePullProgress?
    func deleteContainerImages(ids: [String]) async throws
    func deleteContainerImagesResult(ids: [String]) async throws -> MutationResult
    func reviewContainerImageDeletion(ids: [String]) async throws -> MutationResult
    func loadContainerImageDeletionTargets() async throws -> [ContainerImage]
    func deleteContainerImages(_ request: ContainerImageDeletionRequest, observer: @escaping ContainerImageDeletionObserver) async throws -> ContainerImageDeletionProgress
    func restoreContainerImageDeletion(_ recovery: ContainerImageDeletionRecovery) async throws -> ContainerImageDeletionProgress
    func createContainerNetwork(_ configuration: ContainerNetworkCreation) async throws
    func deleteContainerNetworks(ids: [String]) async throws
    func deleteContainerNetworksResult(ids: [String]) async throws -> MutationResult
    func loadContainerDetail(name: String) async throws -> ContainerDetail
    func loadContainerStats() async throws -> [ContainerLiveStat]
    func loadContainerProcesses(name: String) async throws -> [ContainerProcess]
    func loadContainerLogs(
        name: String,
        level: String?,
        keyword: String,
        sortDescending: Bool,
        offset: Int,
        limit: Int
    ) async throws -> ContainerLogPage
    func exportContainerLogs(
        name: String,
        format: String,
        level: String?,
        keyword: String
    ) async throws -> Data
    func forceStopContainers(ids: [String]) async throws
    func createContainer(_ profile: ContainerProfileConfiguration, runInstantly: Bool) async throws
    func updateContainer(originalName: String, profile: ContainerProfileConfiguration) async throws
    func resetContainer(name: String) async throws
    func exportContainerProfile(name: String, dsmPath: String?) async throws -> Data
    func exportContainerArchive(name: String, dsmPath: String?) async throws -> Data
    func openContainerTerminal(name: String) async throws -> any ContainerTerminalSession
    func loadContainerNetworkCandidates() async throws -> [String]
    func updateContainerNetworkMembers(networkName: String, containers: [String]) async throws
    func loadContainerProjectShareInfo(path: String) async throws -> ContainerProjectShareInfo
    func loadContainerProjectDetail(id: String) async throws -> ContainerProjectDetail
    func createContainerProject(_ request: ContainerProjectCreation) async throws -> ContainerProjectDetail
    func updateContainerProject(id: String, content: String) async throws -> ContainerProjectDetail
    func runContainerProjectAction(
        id: String,
        action: ContainerProjectAction,
        onOutput: @escaping @Sendable (String) async -> Void
    ) async throws -> String
    func loadContainerProjectLog(id: String) async throws -> String
    func deleteContainerProject(id: String) async throws
    func upgradeContainerImage(
        repository: String,
        onProgress: @escaping @Sendable (String) async -> Void
    ) async throws
    func pruneContainerImages() async throws
    func exportContainerImage(repository: String, tag: String, dsmPath: String) async throws
    func importContainerImage(dsmPath: String) async throws
    func loadContainerRegistries() async throws -> ContainerRegistrySnapshot
    func selectContainerRegistry(name: String) async throws
    func createContainerRegistry(_ draft: ContainerRegistryDraft) async throws
    func updateContainerRegistry(_ draft: ContainerRegistryDraft) async throws
    func deleteContainerRegistry(name: String) async throws
    func exportContainerActivityLogs(format: String, level: String?, keyword: String) async throws -> Data

    func loadVirtualMachineManager() async throws -> VirtualMachineManagerSnapshot
    func loadVirtualMachineControlStates() async throws -> [VirtualMachineControlState]
    func controlVirtualMachine(_ target: VirtualMachineControlState, action: VirtualMachinePowerAction,
                               observer: @escaping VirtualMachineControlObserver) async throws
    func deleteVirtualMachine(_ target: VirtualMachineControlState,
                              observer: @escaping VirtualMachineControlObserver) async throws
    func createVirtualMachine(_ configuration: VirtualMachineCreation) async throws
    func updateVirtualMachine(id: String, configuration: VirtualMachineUpdate) async throws
    func openVirtualMachineConsole(id: String) async throws -> VirtualMachineConsoleSession
    func controlVirtualMachines(ids: [String], action: VirtualMachinePowerAction) async throws
    func deleteVirtualMachines(ids: [String]) async throws
    func deleteVirtualMachinesResult(ids: [String]) async throws -> MutationResult
    func loadVirtualMachineNetworks() async throws -> VirtualMachineNetworkInventory
    func updateVirtualMachineNetwork(_ target: VirtualMachineNetworkState, configuration: VirtualMachineNetworkUpdate,
                                     observer: @escaping VirtualMachineControlObserver) async throws
    func deleteVirtualMachineNetwork(_ target: VirtualMachineNetworkState,
                                     observer: @escaping VirtualMachineControlObserver) async throws
    func updateVirtualMachineNetwork(
        id: String,
        configuration: VirtualMachineNetworkUpdate
    ) async throws
    func deleteVirtualMachineNetworks(ids: [String]) async throws
    func deleteVirtualMachineNetworksResult(ids: [String]) async throws -> MutationResult
    func deleteVirtualMachineImages(ids: [String]) async throws
    func deleteVirtualMachineImagesResult(ids: [String]) async throws -> MutationResult
    func loadVirtualMachineImages() async throws -> VirtualMachineImageInventory
    func deleteVirtualMachineImage(_ target: VirtualMachineImageState,
                                   observer: @escaping VirtualMachineControlObserver) async throws
    func loadVirtualMachineClusterSummary() async throws -> VirtualMachineClusterSummary?
    func loadVirtualMachineHardwareSettings(guestID: String) async throws -> VirtualMachineHardwareSettings
    func saveVirtualMachineHardwareSettings(_ settings: VirtualMachineHardwareSettings) async throws
    func listVirtualMachineSnapshots(guestID: String) async throws -> [VirtualMachineSnapshot]
    func takeVirtualMachineSnapshot(guestID: String, description: String, isLocked: Bool) async throws
    func updateVirtualMachineSnapshot(id: String, description: String, isLocked: Bool) async throws
    func restoreVirtualMachineSnapshot(guestID: String, snapshotID: String, takeSnapshotBeforeRestore: Bool, powerOff: Bool) async throws
    func deleteVirtualMachineSnapshots(ids: [String]) async throws
    func cloneVirtualMachine(guestID: String, newName: String) async throws
    func forceResetVirtualMachine(guestID: String) async throws
    func exportVirtualMachineOVA(guestID: String, name: String, targetFolderPath: String) async throws
    func loadVirtualMachineAvailableInterfaces() async throws -> [VirtualMachineAvailableInterface]
    func createVirtualMachineNetwork(_ request: VirtualMachineNetworkCreation) async throws
    func importVirtualMachineImageFromNAS(_ request: VirtualMachineImageImportRequest) async throws
}

public extension ServiceManagementRepository {
    var supportsDownloadFinishSeeding: Bool { false }

    func createDownloadTaskResult(
        _ request: DownloadTaskCreateRequest
    ) async throws -> DownloadTaskCreateOutcome {
        try DownloadTaskCreateOutcome(
            result: MutationResult(
                status: .unsupported,
                operation: "downloadCreate",
                submitted: false,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0),
                errorCategory: .unsupported,
                localizationKey: "download-task.create.unsupported",
                diagnosticTag: "download-task.create.unsupported"
            ),
            taskID: nil,
            task: nil
        )
    }

    func createDownloadTaskFileResult(
        _ request: DownloadTaskFileCreateRequest
    ) async throws -> DownloadTaskCreateOutcome {
        try DownloadTaskCreateOutcome(
            result: MutationResult(
                status: .unsupported,
                operation: "downloadCreate",
                submitted: false,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0),
                errorCategory: .unsupported,
                localizationKey: "download-task.create.unsupported",
                diagnosticTag: "download-task.create.unsupported"
            ),
            taskID: nil,
            task: nil
        )
    }

    func loadDownloadBTSearchCatalog() async throws -> DownloadBTSearchCatalog {
        throw AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("shared.2096260091060844")
        )
    }

    func searchDownloadBT(
        _ request: DownloadBTSearchRequest
    ) async throws -> [DownloadBTSearchResult] {
        throw AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("shared.2096260091060844")
        )
    }

    func controlDownloadTaskResult(
        _ request: DownloadTaskControlRequest
    ) async throws -> DownloadTaskControlOutcome {
        let operation: String
        switch request.action {
        case .pause:
            operation = "downloadPause"
        case .resume:
            operation = "downloadResume"
        case .finish:
            operation = "downloadControl"
        }
        return try DownloadTaskControlOutcome(
            result: MutationResult(
                status: .unsupported,
                operation: operation,
                submitted: false,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0),
                errorCategory: .unsupported,
                localizationKey: "download-task.control.unsupported",
                diagnosticTag: "download-task.control.unsupported"
            ),
            taskID: request.task.id,
            task: nil
        )
    }

    func deleteDownloadTasksResult(
        ids: [String],
        removeData: Bool
    ) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "downloadTaskDelete",
            localizationPrefix: "download-task.delete",
            count: ids.count
        )
    }

    func loadContainerControlStates() async throws -> [ContainerControlState] {
        throw AppError(category: .apiUnavailable, isRetryable: false,
                       safeUserMessage: L10n.string("container.control.changed"))
    }

    func controlContainer(_ target: ContainerControlState, action: ContainerAction,
                          observer: @escaping ContainerControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false,
                       safeUserMessage: L10n.string("container.control.changed"))
    }

    func deleteContainersResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "containerDelete",
            localizationPrefix: "container.delete",
            count: ids.count
        )
    }

    func deleteContainerImagesResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "containerImageDelete",
            localizationPrefix: "container-image.delete",
            count: ids.count
        )
    }

    func canStartContainerImagePull() async -> Bool { false }
    func startContainerImagePull(_ request: ContainerImagePullRequest) async throws -> ContainerImagePullProgress {
        try ContainerImagePullProgress(id: request.id, repository: request.repository, tag: request.tag, stage: .rejected,
            outcome: unsupportedDeletionResult(operation: "containerImagePull", localizationPrefix: "container-image.pull", count: 1))
    }
    func loadContainerImagePulls() async throws -> [ContainerImagePullProgress] { [] }

    func startContainerImagePull(_ request: ContainerImagePullRequest, observer: @escaping ContainerImagePullObserver) async throws -> ContainerImagePullProgress {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("container-image.pull.unavailable"))
    }

    func restoreContainerImagePull(_ recovery: ContainerImagePullRecovery) async throws -> ContainerImagePullProgress {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("container-image.pull.unavailable"))
    }
    // 默认核查绝不回退到启动请求，旧适配器没有任务记录时返回未知。
    func reviewContainerImagePull(id: UUID) async throws -> ContainerImagePullProgress? { nil }

    // 只读核查不能默认转调删除，旧适配器不实现时明确返回不支持。
    func reviewContainerImageDeletion(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(operation: "containerImageDelete", localizationPrefix: "container-image.delete", count: ids.count)
    }

    func loadContainerImageDeletionTargets() async throws -> [ContainerImage] {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("container-image.delete.unsupported"))
    }
    func deleteContainerImages(_ request: ContainerImageDeletionRequest, observer: @escaping ContainerImageDeletionObserver) async throws -> ContainerImageDeletionProgress {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("container-image.delete.unsupported"))
    }
    func restoreContainerImageDeletion(_ recovery: ContainerImageDeletionRecovery) async throws -> ContainerImageDeletionProgress {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("container-image.delete.unsupported"))
    }

    func deleteContainerNetworksResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "containerNetworkDelete",
            localizationPrefix: "container-network.delete",
            count: ids.count
        )
    }

    func loadVirtualMachineControlStates() async throws -> [VirtualMachineControlState] {
        throw AppError(category: .apiUnavailable, isRetryable: false,
                       safeUserMessage: L10n.string("virtual-machine.power.unavailable"))
    }

    func controlVirtualMachine(_ target: VirtualMachineControlState, action: VirtualMachinePowerAction,
                               observer: @escaping VirtualMachineControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false,
                       safeUserMessage: L10n.string("virtual-machine.power.unavailable"))
    }

    func deleteVirtualMachine(_ target: VirtualMachineControlState,
                              observer: @escaping VirtualMachineControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false,
                       safeUserMessage: L10n.string("virtual-machine.power.unavailable"))
    }

    func deleteVirtualMachinesResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "virtualMachineDelete",
            localizationPrefix: "virtual-machine.delete",
            count: ids.count
        )
    }

    func deleteVirtualMachineNetworksResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "virtualMachineNetworkDelete",
            localizationPrefix: "virtual-machine-network.delete",
            count: ids.count
        )
    }

    func loadVirtualMachineNetworks() async throws -> VirtualMachineNetworkInventory {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("virtual-machine-network.unavailable"))
    }
    func updateVirtualMachineNetwork(_ target: VirtualMachineNetworkState, configuration: VirtualMachineNetworkUpdate,
                                     observer: @escaping VirtualMachineControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("virtual-machine-network.unavailable"))
    }
    func deleteVirtualMachineNetwork(_ target: VirtualMachineNetworkState,
                                     observer: @escaping VirtualMachineControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("virtual-machine-network.unavailable"))
    }

    func deleteVirtualMachineImagesResult(ids: [String]) async throws -> MutationResult {
        try unsupportedDeletionResult(
            operation: "virtualMachineImageDelete",
            localizationPrefix: "virtual-machine-image.delete",
            count: ids.count
        )
    }

    func loadVirtualMachineImages() async throws -> VirtualMachineImageInventory {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("virtual-machine-image.delete.unsupported"))
    }
    func deleteVirtualMachineImage(_ target: VirtualMachineImageState,
                                   observer: @escaping VirtualMachineControlObserver) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("virtual-machine-image.delete.unsupported"))
    }

    private func unsupportedDeletionResult(
        operation: String,
        localizationPrefix: String,
        count: Int
    ) throws -> MutationResult {
        try MutationResult(
            status: .unsupported,
            operation: operation,
            submitted: false,
            requiresRefresh: false,
            counts: MutationResultCounts(
                succeeded: 0,
                failed: count,
                unknown: 0
            ),
            errorCategory: .unsupported,
            localizationKey: "\(localizationPrefix).unsupported",
            diagnosticTag: "\(localizationPrefix).unsupported"
        )
    }
}
