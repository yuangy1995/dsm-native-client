import DsmLocalization
import Foundation

/// Download Station RSS 自动下载过滤规则。
public struct DownloadRSSFilterRule: Identifiable, Equatable, Sendable {
    public var id: Int?
    public var feedID: Int
    public var name: String
    public var match: String
    public var notMatch: String
    public var destination: String
    public var isEnabled: Bool
    public var isRegex: Bool

    public init(
        id: Int? = nil,
        feedID: Int,
        name: String = "",
        match: String = "",
        notMatch: String = "",
        destination: String = "",
        isEnabled: Bool = true,
        isRegex: Bool = false
    ) {
        self.id = id
        self.feedID = feedID
        self.name = name
        self.match = match
        self.notMatch = notMatch
        self.destination = destination
        self.isEnabled = isEnabled
        self.isRegex = isRegex
    }
}

/// BT 任务子文件条目（支持勾选下载与优先级调整）。
public struct DownloadBTFileEntry: Identifiable, Equatable, Sendable {
    public var id: Int { index }
    public let index: Int
    public let name: String
    public let sizeBytes: Int64
    public let downloadedBytes: Int64
    public let progress: Double
    public let priority: String
    public let wanted: Bool

    public init(
        index: Int,
        name: String,
        sizeBytes: Int64,
        downloadedBytes: Int64,
        progress: Double,
        priority: String,
        wanted: Bool
    ) {
        self.index = index
        self.name = name
        self.sizeBytes = sizeBytes
        self.downloadedBytes = downloadedBytes
        self.progress = progress
        self.priority = priority
        self.wanted = wanted
    }
}

/// BT 任务 Tracker 条目（支持新增/删除）。
public struct DownloadBTTrackerEntry: Identifiable, Equatable, Sendable {
    public var id: String { rawURL }
    public let rawURL: String
    public let displayAddress: String
    public let status: String
    public let seeds: Int
    public let peers: Int

    public init(rawURL: String, displayAddress: String, status: String, seeds: Int, peers: Int) {
        self.rawURL = rawURL
        self.displayAddress = displayAddress
        self.status = status
        self.seeds = seeds
        self.peers = peers
    }
}

/// Download Station 2 完整高级设置。
public struct DownloadAdvancedSettings: Equatable, Sendable {
    // 位置与监控目录
    public var defaultDestination: String
    public var enableWatchFolder: Bool
    public var deleteWatchedFile: Bool
    public var watchFolderPath: String

    // BT 高级设置
    public var btTcpPort: Int
    public var btDhtPort: Int
    public var btEnableDHT: Bool
    public var btEnablePortForwarding: Bool
    public var btEnablePreview: Bool
    public var btEnableSeedingAutoRemove: Bool
    public var btEncryptMode: String
    public var btMaxDownloadRate: Int
    public var btMaxUploadRate: Int
    public var btMaxPeers: Int
    public var btSeedingRatio: Int
    public var btSeedingIntervalMinutes: Int

    // FTP/HTTP
    public var ftpHttpMaxDownloadRate: Int
    public var enableFtpMaxConnections: Bool
    public var ftpMaxConnections: Int

    // 自动解压
    public var enableAutoExtract: Bool
    public var extractToCustomPath: Bool
    public var extractPath: String
    public var extractCreateSubfolder: Bool
    public var extractOverwrite: Bool
    public var extractDeleteArchive: Bool

    // 下载计划与并发（7x24 = 168 字符，0=暂停 1=立即 2=限速）
    public var enableSchedule: Bool
    public var scheduleGrid: String
    public var scheduleDownloadRate: Int
    public var scheduleUploadRate: Int
    public var maxActiveTasks: Int
    public var maxActiveTasksLimit: Int
    public var taskOrder: String

    // RSS 更新间隔（分钟）
    public var rssUpdateIntervalMinutes: Int

    public init(
        defaultDestination: String = "",
        enableWatchFolder: Bool = false,
        deleteWatchedFile: Bool = false,
        watchFolderPath: String = "",
        btTcpPort: Int = 16881,
        btDhtPort: Int = 6881,
        btEnableDHT: Bool = true,
        btEnablePortForwarding: Bool = true,
        btEnablePreview: Bool = true,
        btEnableSeedingAutoRemove: Bool = false,
        btEncryptMode: String = "auto",
        btMaxDownloadRate: Int = 0,
        btMaxUploadRate: Int = 0,
        btMaxPeers: Int = 50,
        btSeedingRatio: Int = 0,
        btSeedingIntervalMinutes: Int = 0,
        ftpHttpMaxDownloadRate: Int = 0,
        enableFtpMaxConnections: Bool = false,
        ftpMaxConnections: Int = 3,
        enableAutoExtract: Bool = false,
        extractToCustomPath: Bool = false,
        extractPath: String = "",
        extractCreateSubfolder: Bool = false,
        extractOverwrite: Bool = false,
        extractDeleteArchive: Bool = false,
        enableSchedule: Bool = false,
        scheduleGrid: String = String(repeating: "1", count: 168),
        scheduleDownloadRate: Int = 0,
        scheduleUploadRate: Int = 0,
        maxActiveTasks: Int = 10,
        maxActiveTasksLimit: Int = 80,
        taskOrder: String = "request",
        rssUpdateIntervalMinutes: Int = 60
    ) {
        self.defaultDestination = defaultDestination
        self.enableWatchFolder = enableWatchFolder
        self.deleteWatchedFile = deleteWatchedFile
        self.watchFolderPath = watchFolderPath
        self.btTcpPort = btTcpPort
        self.btDhtPort = btDhtPort
        self.btEnableDHT = btEnableDHT
        self.btEnablePortForwarding = btEnablePortForwarding
        self.btEnablePreview = btEnablePreview
        self.btEnableSeedingAutoRemove = btEnableSeedingAutoRemove
        self.btEncryptMode = btEncryptMode
        self.btMaxDownloadRate = btMaxDownloadRate
        self.btMaxUploadRate = btMaxUploadRate
        self.btMaxPeers = btMaxPeers
        self.btSeedingRatio = btSeedingRatio
        self.btSeedingIntervalMinutes = btSeedingIntervalMinutes
        self.ftpHttpMaxDownloadRate = ftpHttpMaxDownloadRate
        self.enableFtpMaxConnections = enableFtpMaxConnections
        self.ftpMaxConnections = ftpMaxConnections
        self.enableAutoExtract = enableAutoExtract
        self.extractToCustomPath = extractToCustomPath
        self.extractPath = extractPath
        self.extractCreateSubfolder = extractCreateSubfolder
        self.extractOverwrite = extractOverwrite
        self.extractDeleteArchive = extractDeleteArchive
        self.enableSchedule = enableSchedule
        self.scheduleGrid = scheduleGrid
        self.scheduleDownloadRate = scheduleDownloadRate
        self.scheduleUploadRate = scheduleUploadRate
        self.maxActiveTasks = maxActiveTasks
        self.maxActiveTasksLimit = maxActiveTasksLimit
        self.taskOrder = taskOrder
        self.rssUpdateIntervalMinutes = rssUpdateIntervalMinutes
    }
}

public extension ServiceManagementRepository {
    private static func downloadExtendedUnavailable() -> AppError {
        AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("shared.2096260091060844")
        )
    }

    func loadDownloadTaskDetails(id: String) async throws -> DownloadStationTaskDetails {
        throw Self.downloadExtendedUnavailable()
    }

    func changeDownloadTaskDestination(task: DownloadStationTask, destination: String) async throws -> MutationResult {
        throw Self.downloadExtendedUnavailable()
    }

    func loadDownloadRSSSites() async throws -> [DownloadRSSSite] {
        throw Self.downloadExtendedUnavailable()
    }

    func loadDownloadRSSFeeds(siteID: Int) async throws -> [DownloadRSSFeed] {
        throw Self.downloadExtendedUnavailable()
    }

    func refreshDownloadRSSSite(_ site: DownloadRSSSite) async throws -> DownloadRSSRefreshReceipt {
        throw Self.downloadExtendedUnavailable()
    }

    func createDownloadTasksBatch(
        uris: [String],
        destination: String?,
        username: String?,
        password: String?
    ) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func loadDownloadTaskBTFiles(taskID: String) async throws -> [DownloadBTFileEntry] {
        []
    }

    func updateDownloadTaskBTFiles(
        taskID: String,
        indices: [Int],
        wanted: Bool?,
        priority: String?
    ) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func loadDownloadTaskBTTrackers(taskID: String) async throws -> [DownloadBTTrackerEntry] {
        []
    }

    func addDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func deleteDownloadTaskBTTrackers(taskID: String, trackers: [String]) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func addDownloadRSSFeed(url: String, username: String?, password: String?) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func deleteDownloadRSSFeeds(ids: [Int]) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func refreshAllDownloadRSSFeeds() async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func listDownloadRSSFilters(feedID: Int) async throws -> [DownloadRSSFilterRule] {
        []
    }

    func saveDownloadRSSFilter(_ rule: DownloadRSSFilterRule) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func deleteDownloadRSSFilters(ids: [Int]) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func testDownloadRSSFilter(
        match: String,
        notMatch: String,
        isRegex: Bool,
        testString: String
    ) async throws -> Bool {
        throw Self.downloadExtendedUnavailable()
    }

    func loadDownloadAdvancedSettings() async throws -> DownloadAdvancedSettings {
        throw Self.downloadExtendedUnavailable()
    }

    func saveDownloadAdvancedSettings(_ settings: DownloadAdvancedSettings) async throws {
        throw Self.downloadExtendedUnavailable()
    }

    func toggleDownloadBTSearchPlugins(_ plugins: [DownloadBTSearchModule]) async throws {
        throw Self.downloadExtendedUnavailable()
    }
}
