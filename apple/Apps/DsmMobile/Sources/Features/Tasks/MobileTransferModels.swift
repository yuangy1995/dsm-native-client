import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation

/// 统一任务中心支持的传输类型。
enum MobileTransferKind: String, Codable, Equatable, Sendable {
    case upload
    case download
    case crossNasCopy
    case crossNasMove

    var isCrossNas: Bool {
        self == .crossNasCopy || self == .crossNasMove
    }

    var systemImage: String {
        switch self {
        case .upload: "arrow.up.circle.fill"
        case .download: "arrow.down.circle.fill"
        case .crossNasCopy: "arrow.left.arrow.right.circle.fill"
        case .crossNasMove: "arrow.right.doc.on.clipboard"
        }
    }

    var title: String {
        switch self {
        case .upload: L10n.string("ios.tasks.kind.upload")
        case .download: L10n.string("ios.tasks.kind.download")
        case .crossNasCopy: L10n.string("ios.tasks.kind.cross-nas-copy")
        case .crossNasMove: L10n.string("ios.tasks.kind.cross-nas-move")
        }
    }
}

/// 传输所处阶段，用于跨 NAS 两阶段进度与状态文案。
enum MobileTransferPhase: String, Codable, Equatable, Sendable {
    case preparing
    case downloading
    case uploading
    case finalizing
}

/// 传输任务生命周期状态。
enum MobileTransferStatus: String, Codable, Equatable, Sendable {
    case queued
    case running
    case paused
    case pausedByCellular
    case awaitingSourceDeleteConfirm
    case completed
    case failed
    case cancelled

    /// 计入顶栏任务角标的活动状态。
    var countsAsActive: Bool {
        self == .queued || self == .running || self == .awaitingSourceDeleteConfirm
    }

    var isFinished: Bool {
        self == .completed || self == .failed || self == .cancelled
    }

    var isPaused: Bool {
        self == .paused || self == .pausedByCellular
    }
}

/// 任务中心状态筛选胶囊。
enum MobileTaskFilter: String, CaseIterable, Identifiable, Equatable, Sendable {
    case all
    case active
    case paused
    case completed
    case failed

    var id: String { rawValue }

    var title: String {
        switch self {
        case .all: L10n.string("ios.tasks.filter.all")
        case .active: L10n.string("ios.tasks.filter.active")
        case .paused: L10n.string("ios.tasks.filter.paused")
        case .completed: L10n.string("ios.tasks.filter.completed")
        case .failed: L10n.string("ios.tasks.filter.failed")
        }
    }

    func matches(_ task: MobileTransferTask) -> Bool {
        switch self {
        case .all: true
        case .active: task.status.countsAsActive
        case .paused: task.status.isPaused
        case .completed: task.status == .completed
        case .failed: task.status == .failed || task.status == .cancelled
        }
    }
}

/// 任务中心 NAS 范围筛选。
enum MobileTaskScope: String, CaseIterable, Identifiable, Equatable, Sendable {
    case currentNas
    case allNas

    var id: String { rawValue }

    var title: String {
        switch self {
        case .currentNas: L10n.string("ios.tasks.scope.current-nas")
        case .allNas: L10n.string("ios.tasks.scope.all-nas")
        }
    }
}

/// 实时速率与预计剩余时间格式化辅助。
enum MobileTransferMetricsFormatter {
    static func formatSpeed(_ bytesPerSecond: Double) -> String {
        let clamped = max(0, Int64(bytesPerSecond.rounded()))
        let formatter = ByteCountFormatter()
        formatter.countStyle = .file
        return "\(formatter.string(fromByteCount: clamped))/s"
    }

    static func remainingBytes(for task: MobileTransferTask) -> Int64 {
        guard task.totalBytes > 0 else { return 0 }
        let stageRemaining = max(0, task.totalBytes - task.transferredBytes)
        if task.kind.isCrossNas && task.phase == .downloading {
            return stageRemaining + task.totalBytes
        }
        return stageRemaining
    }

    static func formatETA(remainingBytes: Int64, bytesPerSecond: Double) -> String? {
        guard remainingBytes > 0, bytesPerSecond >= 1 else { return nil }
        let seconds = Int(ceil(Double(remainingBytes) / bytesPerSecond))
        if seconds < 1 {
            return L10n.string("ios.tasks.eta.less-than-second")
        }
        if seconds < 60 {
            return L10n.string("ios.tasks.eta.seconds", seconds)
        }
        if seconds < 3600 {
            return L10n.string("ios.tasks.eta.minutes-seconds", seconds / 60, seconds % 60)
        }
        return L10n.string("ios.tasks.eta.hours-minutes", seconds / 3600, (seconds % 3600) / 60)
    }
}

/// 传输前网络与流量分级提醒。
enum MobileTransferWarningKind: Equatable, Sendable {
    case none
    case offlineBlocked
    case cellularCrossNasConfirm
    case cellularLargeConfirm
    case relayConfirm

    var blocksTransfer: Bool { self == .offlineBlocked }
    var requiresConfirmation: Bool { self != .none && self != .offlineBlocked }

    var title: String {
        switch self {
        case .none: ""
        case .offlineBlocked: L10n.string("ios.tasks.warning.offline.title")
        case .cellularCrossNasConfirm: L10n.string("ios.tasks.warning.cellular-cross-nas.title")
        case .cellularLargeConfirm: L10n.string("ios.tasks.warning.cellular-large.title")
        case .relayConfirm: L10n.string("ios.tasks.warning.relay.title")
        }
    }

    var message: String {
        switch self {
        case .none: ""
        case .offlineBlocked: L10n.string("ios.tasks.warning.offline.message")
        case .cellularCrossNasConfirm: L10n.string("ios.tasks.warning.cellular-cross-nas.message")
        case .cellularLargeConfirm: L10n.string("ios.tasks.warning.cellular-large.message")
        case .relayConfirm: L10n.string("ios.tasks.warning.relay.message")
        }
    }

    var confirmButtonTitle: String {
        switch self {
        case .none, .offlineBlocked: L10n.string("ios.tasks.warning.confirm")
        case .cellularCrossNasConfirm, .cellularLargeConfirm: L10n.string("ios.tasks.warning.continue-cellular")
        case .relayConfirm: L10n.string("ios.tasks.warning.continue-relay")
        }
    }
}

/// 传输前流量保护与网络分级判定。
enum MobileTransferGuard {
    /// 蜂窝/计费热点下触发大文件确认的阈值（20 MB）。
    static let cellularConfirmationThresholdBytes: Int64 = 20 * 1_024 * 1_024
    /// 中转路线下触发大文件确认的阈值（50 MB）。
    static let relayConfirmationThresholdBytes: Int64 = 50 * 1_024 * 1_024

    /// 根据当前网络、是否跨 NAS、预估体积和流量提醒开关计算提醒级别。
    /// - 离线：始终阻止。
    /// - 蜂窝/计费热点 + 跨 NAS：因经本机中转消耗约双倍流量，无论体积大小始终要求确认。
    /// - 蜂窝/计费热点 + 普通传输：开启保护且体积达到阈值（或未知大小）时确认。
    /// - 中转路线：开启保护且跨 NAS 或体积达到阈值时确认。
    /// - 免费 Wi‑Fi：直接放行。
    static func warningKind(
        for networkKind: MobileNetworkKind,
        isCrossNas: Bool,
        estimatedBytes: Int64,
        guardEnabled: Bool = true
    ) -> MobileTransferWarningKind {
        switch networkKind {
        case .offline:
            return .offlineBlocked
        case .cellular, .meteredHotspot:
            if isCrossNas {
                return .cellularCrossNasConfirm
            }
            guard guardEnabled else { return .none }
            if estimatedBytes <= 0 || estimatedBytes >= cellularConfirmationThresholdBytes {
                return .cellularLargeConfirm
            }
            return .none
        case .relay:
            guard guardEnabled else { return .none }
            if isCrossNas || estimatedBytes >= relayConfirmationThresholdBytes {
                return .relayConfirm
            }
            return .none
        case .freeWiFi:
            return .none
        }
    }
}

/// 持久化传输任务记录。
struct MobileTransferTask: Identifiable, Codable, Equatable, Sendable {
    let id: UUID
    let kind: MobileTransferKind
    let fileName: String
    let sourceProfileID: UUID
    let sourceProfileName: String
    let sourcePath: String
    /// 多选或文件夹 ZIP 打包下载的远端路径集合；普通单文件传输为 `nil`。
    let archiveRemotePaths: [String]?
    let targetProfileID: UUID?
    let targetProfileName: String?
    let targetFolderPath: String?
    /// 相对任务根目录的本地文件路径（上传副本、下载落盘文件或跨 NAS 暂存文件）。
    var relativeLocalPath: String?
    let overwrite: Bool
    /// 是否已经向目标 NAS 发起过上传（仅重启/重试恢复场景用于防重复上传判定，首次传输不跳过同名文件）。
    var uploadAttempted: Bool
    var totalBytes: Int64
    var transferredBytes: Int64
    var phase: MobileTransferPhase
    var status: MobileTransferStatus
    var errorMessage: String?
    let createdAt: Date
    var updatedAt: Date

    init(
        id: UUID = UUID(),
        kind: MobileTransferKind,
        fileName: String,
        sourceProfileID: UUID,
        sourceProfileName: String,
        sourcePath: String,
        archiveRemotePaths: [String]? = nil,
        targetProfileID: UUID? = nil,
        targetProfileName: String? = nil,
        targetFolderPath: String? = nil,
        relativeLocalPath: String? = nil,
        overwrite: Bool = false,
        uploadAttempted: Bool = false,
        totalBytes: Int64 = 0,
        transferredBytes: Int64 = 0,
        phase: MobileTransferPhase = .preparing,
        status: MobileTransferStatus = .queued,
        errorMessage: String? = nil,
        createdAt: Date = Date(),
        updatedAt: Date = Date()
    ) {
        self.id = id
        self.kind = kind
        self.fileName = fileName
        self.sourceProfileID = sourceProfileID
        self.sourceProfileName = sourceProfileName
        self.sourcePath = sourcePath
        self.archiveRemotePaths = archiveRemotePaths
        self.targetProfileID = targetProfileID
        self.targetProfileName = targetProfileName
        self.targetFolderPath = targetFolderPath
        self.relativeLocalPath = relativeLocalPath
        self.overwrite = overwrite
        self.uploadAttempted = uploadAttempted
        self.totalBytes = max(0, totalBytes)
        self.transferredBytes = max(0, transferredBytes)
        self.phase = phase
        self.status = status
        self.errorMessage = errorMessage
        self.createdAt = createdAt
        self.updatedAt = updatedAt
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UUID.self, forKey: .id)
        kind = try container.decode(MobileTransferKind.self, forKey: .kind)
        fileName = try container.decode(String.self, forKey: .fileName)
        sourceProfileID = try container.decode(UUID.self, forKey: .sourceProfileID)
        sourceProfileName = try container.decode(String.self, forKey: .sourceProfileName)
        sourcePath = try container.decode(String.self, forKey: .sourcePath)
        archiveRemotePaths = try container.decodeIfPresent([String].self, forKey: .archiveRemotePaths)
        targetProfileID = try container.decodeIfPresent(UUID.self, forKey: .targetProfileID)
        targetProfileName = try container.decodeIfPresent(String.self, forKey: .targetProfileName)
        targetFolderPath = try container.decodeIfPresent(String.self, forKey: .targetFolderPath)
        relativeLocalPath = try container.decodeIfPresent(String.self, forKey: .relativeLocalPath)
        overwrite = try container.decode(Bool.self, forKey: .overwrite)
        uploadAttempted = try container.decodeIfPresent(Bool.self, forKey: .uploadAttempted) ?? false
        totalBytes = try container.decode(Int64.self, forKey: .totalBytes)
        transferredBytes = try container.decode(Int64.self, forKey: .transferredBytes)
        phase = try container.decode(MobileTransferPhase.self, forKey: .phase)
        status = try container.decode(MobileTransferStatus.self, forKey: .status)
        errorMessage = try container.decodeIfPresent(String.self, forKey: .errorMessage)
        createdAt = try container.decode(Date.self, forKey: .createdAt)
        updatedAt = try container.decode(Date.self, forKey: .updatedAt)
    }

    /// 跨 NAS 任务按两阶段合并计算总进度：下载占 0–50%，上传占 50–100%。
    var progressFraction: Double {
        switch status {
        case .completed, .awaitingSourceDeleteConfirm:
            return 1.0
        case .cancelled:
            return 0.0
        default:
            break
        }
        let stageFraction: Double = totalBytes > 0
            ? min(max(Double(transferredBytes) / Double(totalBytes), 0), 1)
            : 0
        if kind.isCrossNas {
            switch phase {
            case .preparing:
                return 0.0
            case .downloading:
                return stageFraction * 0.5
            case .uploading:
                return 0.5 + stageFraction * 0.5
            case .finalizing:
                return 0.98
            }
        }
        if phase == .finalizing { return 0.98 }
        return stageFraction
    }

    var isArchiveDownload: Bool {
        kind == .download && !(archiveRemotePaths?.isEmpty ?? true)
    }

    var iconSystemImage: String {
        isArchiveDownload ? "doc.zipper" : kind.systemImage
    }

    var hasIndeterminateProgress: Bool {
        status == .running && totalBytes <= 0 && !kind.isCrossNas
    }

    var targetFilePath: String? {
        guard let targetFolderPath else { return nil }
        let trimmed = targetFolderPath.hasSuffix("/") ? String(targetFolderPath.dropLast()) : targetFolderPath
        return trimmed.isEmpty ? "/\(fileName)" : "\(trimmed)/\(fileName)"
    }

    func belongs(to profileID: UUID) -> Bool {
        sourceProfileID == profileID || targetProfileID == profileID
    }

    /// 批量删除允许选择已完成、失败、已取消或已暂停的任务，避免误删运行中的传输。
    var canBatchDelete: Bool {
        status.isFinished || status.isPaused
    }

    var directionSummary: String {
        switch kind {
        case .upload:
            return L10n.string("ios.tasks.direction.upload", sourceProfileName)
        case .download:
            return L10n.string("ios.tasks.direction.download", sourceProfileName)
        case .crossNasCopy, .crossNasMove:
            return L10n.string("ios.tasks.direction.cross-nas", sourceProfileName, targetProfileName ?? "")
        }
    }

    var statusLabel: String {
        switch status {
        case .queued:
            return L10n.string("ios.tasks.status.queued")
        case .running:
            switch phase {
            case .preparing:
                return L10n.string("ios.tasks.phase.preparing")
            case .downloading:
                if kind.isCrossNas {
                    return L10n.string("ios.tasks.phase.cross-nas-reading", Int(progressFraction * 100))
                }
                if totalBytes > 0 {
                    return L10n.string("ios.tasks.phase.downloading", Int(progressFraction * 100))
                }
                if transferredBytes > 0 {
                    return L10n.string("ios.tasks.phase.downloading-bytes", MobileFilesHelpers.formatBytes(transferredBytes))
                }
                return L10n.string(isArchiveDownload ? "ios.tasks.phase.downloading-archive" : "ios.tasks.phase.preparing")
            case .uploading:
                return kind.isCrossNas
                    ? L10n.string("ios.tasks.phase.cross-nas-writing", Int(progressFraction * 100))
                    : L10n.string("ios.tasks.phase.uploading", Int(progressFraction * 100))
            case .finalizing:
                return L10n.string("ios.tasks.phase.finalizing")
            }
        case .paused:
            return L10n.string("ios.tasks.status.paused")
        case .pausedByCellular:
            return L10n.string("ios.tasks.status.paused-cellular")
        case .awaitingSourceDeleteConfirm:
            return L10n.string("ios.tasks.status.awaiting-delete")
        case .completed:
            return L10n.string("ios.tasks.status.completed")
        case .failed:
            return L10n.string("ios.tasks.status.failed")
        case .cancelled:
            return L10n.string("ios.tasks.status.cancelled")
        }
    }
}

/// 传输执行后端协议，默认由 `DsmFileRepository` 实现，便于单元测试注入。
protocol MobileTransferBackend: Sendable {
    func getInfo(paths: [String]) async throws -> [FileItem]
    func download(
        remotePath: String,
        to localURL: URL,
        expectedSize: Int64?,
        progress: @escaping FileTransferProgress
    ) async throws
    func downloadArchive(
        remotePaths: [String],
        to localURL: URL,
        progress: @escaping FileTransferProgress
    ) async throws
    func removePartialDownload(to localURL: URL) async
    func upload(
        localURL: URL,
        to folderPath: String,
        overwrite: Bool,
        progress: @escaping FileTransferProgress
    ) async throws
    func deleteResult(
        paths: [String],
        progress: @escaping FileTransferProgress
    ) async throws -> MutationResult
}

extension DsmFileRepository: MobileTransferBackend {}
