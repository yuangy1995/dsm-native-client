import DsmCore
import DsmLocalization
import Foundation

/// 容器模块一级分类：容器 / 映像 / 网络 / 项目（只读）/ 日志（只读）。
enum MobileContainersTab: String, CaseIterable, Identifiable, Sendable {
    case containers
    case images
    case networks
    case projects
    case logs

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .containers: "ios.containers.tab.containers"
        case .images: "ios.containers.tab.images"
        case .networks: "ios.containers.tab.networks"
        case .projects: "ios.containers.tab.projects"
        case .logs: "ios.containers.tab.logs"
        }
    }
}

/// 容器规范化状态。
enum MobileContainerStatus: Equatable, Sendable {
    case running
    case paused
    case restarting
    case stopped
    case error
    case other

    init(rawStatus: String) {
        let value = rawStatus.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if value.contains("restart") {
            self = .restarting
        } else if value.contains("pause") {
            self = .paused
        } else if ["running", "started", "up"].contains(value) || value.hasPrefix("up ") {
            self = .running
        } else if ["stopped", "exited", "created", "dead", "down"].contains(value) || value.hasPrefix("exited") {
            self = .stopped
        } else if value.contains("error") || value.contains("fail") {
            self = .error
        } else {
            self = .other
        }
    }

    var titleKey: String {
        switch self {
        case .running: "ios.containers.status.running"
        case .paused: "ios.containers.status.paused"
        case .restarting: "ios.containers.status.restarting"
        case .stopped: "ios.containers.status.stopped"
        case .error: "ios.containers.status.error"
        case .other: "ios.containers.status.other"
        }
    }
}

/// 容器操作资格判定：优先使用真实 `ContainerControlState`，缺席时按安全回退仅开放合理操作。
struct MobileContainerActionEligibility: Equatable, Sendable {
    let canStart: Bool
    let canStop: Bool
    let canRestart: Bool
    let canDelete: Bool
    let isManagedByPackage: Bool

    init(container: ContainerInstance, controlState: ContainerControlState?) {
        if let state = controlState {
            canStart = state.supports(.start)
            canStop = state.supports(.stop)
            canRestart = state.supports(.restart)
            canDelete = state.canDelete
            isManagedByPackage = state.managedByPackage == true
        } else {
            let status = MobileContainerStatus(rawStatus: container.status)
            canStart = status == .stopped
            canStop = status == .running || status == .restarting
            canRestart = status == .running
            canDelete = status == .stopped
            isManagedByPackage = false
        }
    }
}

/// 映像拉取状态映射：统一解释拉取进行态与终态（兼容 Registry v1、data: null 及 1202 终态）。
struct MobileContainerPullDisplayState: Equatable, Sendable {
    enum Tone: Equatable, Sendable {
        case active
        case success
        case warning
        case error
    }

    let isTerminal: Bool
    let isSuccess: Bool
    let stageTitleKey: String
    let tone: Tone

    init(progress: ContainerImagePullProgress) {
        isTerminal = progress.stage.isTerminal
        switch progress.stage {
        case .awaitingReceipt:
            isSuccess = false
            stageTitleKey = "ios.containers.pull.stage.submitting"
            tone = .active
        case .downloading:
            isSuccess = false
            stageTitleKey = "ios.containers.pull.stage.downloading"
            tone = .active
        case .needsReview:
            isSuccess = false
            stageTitleKey = "ios.containers.pull.stage.in-progress"
            tone = .warning
        case .ready:
            isSuccess = true
            stageTitleKey = "ios.containers.pull.stage.ready"
            tone = .success
        case .rejected:
            isSuccess = false
            stageTitleKey = progress.outcome.status == .permissionDenied
                ? "ios.containers.error.permission"
                : "ios.containers.pull.stage.failed"
            tone = .error
        }
    }
}

/// 容器模块数值与错误信息格式化。
enum MobileContainerFormat {
    static func cpuPercent(_ value: Double?) -> String {
        guard let value, value.isFinite, value >= 0 else { return "—" }
        return String(format: "%.1f%%", value)
    }

    static func memory(_ bytes: Int64?) -> String {
        guard let bytes, bytes >= 0 else { return "—" }
        return ByteCountFormatter.string(fromByteCount: bytes, countStyle: .memory)
    }

    static func fileSize(_ bytes: Int64?) -> String {
        guard let bytes, bytes >= 0 else { return "—" }
        return ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    static func userErrorMessage(_ error: Error, fallbackKey: String) -> String {
        if let appError = error as? AppError, !appError.safeUserMessage.isEmpty {
            return appError.safeUserMessage
        }
        return L10n.string(fallbackKey)
    }
}
