import DsmCore
import DsmLocalization
import Foundation

/// 下载模块一级分类。
enum MobileDownloadsTab: String, CaseIterable, Identifiable, Sendable {
    case tasks
    case rss
    case btSearch

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .tasks: "ios.downloads.tab.tasks"
        case .rss: "ios.downloads.tab.rss"
        case .btSearch: "ios.downloads.tab.bt-search"
        }
    }
}

/// 下载任务列表状态筛选。
enum MobileDownloadTaskFilter: String, CaseIterable, Identifiable, Sendable {
    case all
    case active
    case paused
    case finished
    case error

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .all: "ios.downloads.filter.all"
        case .active: "ios.downloads.filter.active"
        case .paused: "ios.downloads.filter.paused"
        case .finished: "ios.downloads.filter.finished"
        case .error: "ios.downloads.filter.error"
        }
    }

    var systemImage: String {
        switch self {
        case .all: "tray.full"
        case .active: "arrow.down.circle"
        case .paused: "pause.circle"
        case .finished: "checkmark.circle"
        case .error: "exclamationmark.triangle"
        }
    }

    func matches(_ task: DownloadStationTask) -> Bool {
        let status = MobileDownloadTaskStatus(rawStatus: task.status)
        switch self {
        case .all:
            return true
        case .active:
            return status.isActive
        case .paused:
            return status == .paused
        case .finished:
            return status == .finished
        case .error:
            return status == .error
        }
    }
}

/// 下载任务规范化状态：避免直接拿本地化文案参与业务判断。
enum MobileDownloadTaskStatus: Equatable, Sendable {
    case downloading
    case seeding
    case paused
    case finished
    case waiting
    case processing
    case error
    case other

    init(rawStatus: String) {
        switch rawStatus.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "downloading":
            self = .downloading
        case "seeding":
            self = .seeding
        case "paused":
            self = .paused
        case "finished":
            self = .finished
        case "waiting", "filehosting_waiting":
            self = .waiting
        case "hash_checking", "checking", "finishing", "extracting":
            self = .processing
        case "error":
            self = .error
        default:
            self = .other
        }
    }

    var isActive: Bool {
        switch self {
        case .downloading, .seeding, .waiting, .processing:
            true
        case .paused, .finished, .error, .other:
            false
        }
    }

    var canPause: Bool {
        switch self {
        case .downloading, .seeding, .waiting, .processing:
            true
        default:
            false
        }
    }

    var canResume: Bool {
        self == .paused || self == .error
    }

    var canFinishSeeding: Bool {
        self == .seeding
    }

    var titleKey: String {
        switch self {
        case .downloading: "ios.downloads.status.downloading"
        case .seeding: "ios.downloads.status.seeding"
        case .paused: "ios.downloads.status.paused"
        case .finished: "ios.downloads.status.finished"
        case .waiting: "ios.downloads.status.waiting"
        case .processing: "ios.downloads.status.processing"
        case .error: "ios.downloads.status.error"
        case .other: "ios.downloads.status.other"
        }
    }
}

/// 移除下载任务的确认选择：明确区分“仅移除任务”与“移出未完成文件并移除任务”。
enum MobileDownloadRemoveMode: Equatable, Sendable {
    case removeTaskOnly
    case moveUnfinishedFilesAndRemove

    var forceComplete: Bool {
        self == .moveUnfinishedFilesAndRemove
    }

    var titleKey: String {
        switch self {
        case .removeTaskOnly: "ios.downloads.remove.mode.task-only"
        case .moveUnfinishedFilesAndRemove: "ios.downloads.remove.mode.move-unfinished"
        }
    }

    var descriptionKey: String {
        switch self {
        case .removeTaskOnly: "ios.downloads.remove.mode.task-only.desc"
        case .moveUnfinishedFilesAndRemove: "ios.downloads.remove.mode.move-unfinished.desc"
        }
    }
}

/// 移除确认弹窗状态：为未完成任务提供明确的处理选项，已完成任务仅需移除任务。
struct MobileDownloadRemoveConfirmation: Identifiable, Equatable, Sendable {
    let task: DownloadStationTask
    var mode: MobileDownloadRemoveMode

    var id: String { task.id }

    var isUnfinished: Bool {
        let status = MobileDownloadTaskStatus(rawStatus: task.status)
        return status != .finished && status != .seeding
    }

    init(task: DownloadStationTask, mode: MobileDownloadRemoveMode = .removeTaskOnly) {
        self.task = task
        self.mode = mode
    }
}

/// 剪贴板下载链接检测：识别常见可提交到 NAS 下载服务的链接协议。
enum MobileDownloadLinkDetector {
    private static let supportedSchemes: Set<String> = ["http", "https", "ftp", "ftps", "magnet", "ed2k"]

    static func detectDownloadLink(in rawText: String?) -> String? {
        guard let rawText else { return nil }
        let trimmed = rawText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed.count <= 8_192 else { return nil }

        // 先按空白拆词检查首个合法下载链接，方便用户复制整段含链接的文本。
        let candidates = [trimmed] + trimmed
            .components(separatedBy: .whitespacesAndNewlines)
            .map { $0.trimmingCharacters(in: CharacterSet(charactersIn: "<>\"'()[]{}.,;")) }
            .filter { !$0.isEmpty }

        for candidate in candidates {
            if isSupportedDownloadURI(candidate) {
                return candidate
            }
        }
        return nil
    }

    static func isSupportedDownloadURI(_ candidate: String) -> Bool {
        let trimmed = candidate.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty,
              !trimmed.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains),
              let colon = trimmed.firstIndex(of: ":") else {
            return false
        }
        let scheme = trimmed[..<colon].lowercased()
        guard supportedSchemes.contains(scheme) else { return false }

        switch scheme {
        case "magnet":
            return trimmed.lowercased().hasPrefix("magnet:?") && trimmed.count > 10
        case "ed2k":
            return trimmed.lowercased().hasPrefix("ed2k://") && trimmed.count > 10
        default:
            guard let components = URLComponents(string: trimmed),
                  let host = components.host,
                  !host.isEmpty else {
                return false
            }
            return true
        }
    }
}

/// 下载目标目录归一化：将 File Station 绝对路径转为下载服务使用的共享目录相对路径。
enum MobileDownloadPathHelper {
    static func normalizeDestination(fromFileStationPath path: String) -> String {
        let stripped = path
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        return stripped
    }

    static func isValidDestination(_ destination: String) -> Bool {
        DownloadTaskDestinationChange.validDestination(destination)
    }

    static func displayPath(_ destination: String?) -> String {
        guard let destination, !destination.isEmpty else {
            return L10n.string("ios.downloads.destination.default")
        }
        return destination
    }
}

/// 下载模块的通俗数值格式化工具。
enum MobileDownloadFormat {
    static func byteCount(_ bytes: Int64?) -> String {
        guard let bytes, bytes >= 0 else { return "—" }
        return ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    static func speed(_ bytesPerSecond: Int64?) -> String {
        guard let bytesPerSecond, bytesPerSecond > 0 else {
            return L10n.string("ios.downloads.speed.zero")
        }
        let unit = ByteCountFormatter.string(fromByteCount: bytesPerSecond, countStyle: .file)
        return L10n.string("ios.downloads.speed.per-second", unit)
    }

    static func remainingTime(_ seconds: TimeInterval?) -> String? {
        guard let seconds, seconds.isFinite, seconds > 0 else { return nil }
        let formatter = DateComponentsFormatter()
        formatter.allowedUnits = seconds >= 3_600 ? [.hour, .minute] : [.minute, .second]
        formatter.unitsStyle = .abbreviated
        formatter.maximumUnitCount = 2
        return formatter.string(from: seconds)
    }

    static func percentage(_ progress: Double?) -> String {
        guard let progress else { return "—" }
        let clamped = min(1, max(0, progress))
        return "\(Int((clamped * 100).rounded()))%"
    }

    static func userErrorMessage(_ error: Error, fallbackKey: String) -> String {
        if let appError = error as? AppError, !appError.safeUserMessage.isEmpty {
            return appError.safeUserMessage
        }
        return L10n.string(fallbackKey)
    }
}
