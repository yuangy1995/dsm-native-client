import DsmCore
import DsmLocalization
import Foundation

/// 虚拟机模块一级分类：严格遵循矩阵范围（虚拟机 / 映像 / 网络 / 只读保护）。
enum MobileVirtualMachinesTab: String, CaseIterable, Identifiable, Sendable {
    case machines
    case images
    case networks
    case protection

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .machines: "ios.vms.tab.machines"
        case .images: "ios.vms.tab.images"
        case .networks: "ios.vms.tab.networks"
        case .protection: "ios.vms.tab.protection"
        }
    }
}

/// 虚拟机规范化电源状态。
enum MobileVirtualMachineStatus: Equatable, Sendable {
    case running
    case shutdown
    case transitioning
    case error
    case other

    init(rawStatus: String) {
        let value = rawStatus.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch value {
        case "running", "online":
            self = .running
        case "shutdown", "stopped", "off", "offline":
            self = .shutdown
        case "booting", "shutting_down", "migrating", "creating", "importing", "cloning", "preparing", "saving", "restoring":
            self = .transitioning
        case "error", "failed", "inaccessible", "crashed":
            self = .error
        default:
            self = .other
        }
    }

    var titleKey: String {
        switch self {
        case .running: "ios.vms.status.running"
        case .shutdown: "ios.vms.status.shutdown"
        case .transitioning: "ios.vms.status.transitioning"
        case .error: "ios.vms.status.error"
        case .other: "ios.vms.status.other"
        }
    }
}

/// 虚拟机电源与管理操作资格：以真实 `VirtualMachineControlState` 为权威来源。
struct MobileVirtualMachineEligibility: Equatable, Sendable {
    let canPowerOn: Bool
    let canShutdown: Bool
    let canForcePowerOff: Bool
    let canRestart: Bool
    let canDelete: Bool
    let canOpenConsole: Bool
    let canEditBasicSettings: Bool

    init(
        machine: VirtualMachine,
        controlState: VirtualMachineControlState?,
        supportsConsole: Bool,
        supportsSettings: Bool
    ) {
        if let state = controlState {
            canPowerOn = state.supports(.powerOn)
            canShutdown = state.supports(.shutdown)
            canForcePowerOff = state.supports(.powerOff)
            canRestart = state.supports(.restart)
            canDelete = state.canDelete
            canOpenConsole = supportsConsole && state.status == "running"
            canEditBasicSettings = supportsSettings && (state.status == "shutdown" || state.status == "running")
        } else {
            let status = MobileVirtualMachineStatus(rawStatus: machine.status)
            canPowerOn = status == .shutdown
            canShutdown = status == .running
            canForcePowerOff = status == .running
            canRestart = status == .running
            canDelete = status == .shutdown
            canOpenConsole = supportsConsole && status == .running
            canEditBasicSettings = supportsSettings && (status == .shutdown || status == .running)
        }
    }
}

/// VMM 保护清单摘要（只读）：妥善兼容 `protect_ids=[]` 空列表而不视为错误。
struct MobileVirtualMachineProtectionSummary: Equatable, Sendable {
    let plans: [VirtualizationResource]
    let schedulePolicies: [VirtualizationResource]
    let retentionPolicies: [VirtualizationResource]
    let isUnavailable: Bool
    let hasReadError: Bool

    var isEmpty: Bool {
        plans.isEmpty && schedulePolicies.isEmpty && retentionPolicies.isEmpty
    }

    init(snapshot: VirtualMachineManagerSnapshot?) {
        plans = snapshot?.protectionPlans ?? []
        schedulePolicies = snapshot?.protectionSchedulePolicies ?? []
        retentionPolicies = snapshot?.protectionRetentionPolicies ?? []
        isUnavailable = snapshot?.unavailableSections.contains(.protection) == true
        // 仅当保护区读失败且确实没有任何数据可展示时才标记错误；空清单本身合法。
        let empty = plans.isEmpty && schedulePolicies.isEmpty && retentionPolicies.isEmpty
        hasReadError = snapshot?.failedSections.contains(.protection) == true && empty
    }
}

/// 移动端 VMM 控制台快捷按键定义（遵循标准 RFB KeyEvent 协议，8 字节一帧）。
enum MobileConsoleShortcut: String, CaseIterable, Identifiable, Sendable {
    case ctrlAltDel
    case escape
    case tab
    case altTab
    case superKey
    case f2
    case f12

    var id: String { rawValue }

    var labelKey: String {
        switch self {
        case .ctrlAltDel: "ios.vms.console.key.ctrl-alt-del"
        case .escape: "ios.vms.console.key.esc"
        case .tab: "ios.vms.console.key.tab"
        case .altTab: "ios.vms.console.key.alt-tab"
        case .superKey: "ios.vms.console.key.super"
        case .f2: "ios.vms.console.key.f2"
        case .f12: "ios.vms.console.key.f12"
        }
    }

    /// 对应的 X11 KeySym 组合序列（按顺序按下，逆序抬起）。
    var keysyms: [UInt32] {
        switch self {
        case .ctrlAltDel: [0xFFE3, 0xFFE9, 0xFFFF]
        case .escape: [0xFF1B]
        case .tab: [0xFF09]
        case .altTab: [0xFFE9, 0xFF09]
        case .superKey: [0xFFEB]
        case .f2: [0xFFBF]
        case .f12: [0xFFC9]
        }
    }
}

/// RFB 键盘事件帧编码器（Message Type 4: KeyEvent）。
enum MobileRFBKeyEncoder {
    static func keyEventFrame(keysym: UInt32, isDown: Bool) -> Data {
        var bytes = Data(capacity: 8)
        bytes.append(4) // RFB KeyEvent
        bytes.append(isDown ? 1 : 0)
        bytes.append(0)
        bytes.append(0)
        bytes.append(UInt8((keysym >> 24) & 0xFF))
        bytes.append(UInt8((keysym >> 16) & 0xFF))
        bytes.append(UInt8((keysym >> 8) & 0xFF))
        bytes.append(UInt8(keysym & 0xFF))
        return bytes
    }

    static func frames(for shortcut: MobileConsoleShortcut) -> [Data] {
        let down = shortcut.keysyms.map { keyEventFrame(keysym: $0, isDown: true) }
        let up = shortcut.keysyms.reversed().map { keyEventFrame(keysym: $0, isDown: false) }
        return down + up
    }
}

/// 虚拟机模块格式化与友好错误映射。
enum MobileVirtualMachineFormat {
    static func memory(_ bytes: Int64?) -> String {
        guard let bytes, bytes > 0 else { return "—" }
        return ByteCountFormatter.string(fromByteCount: bytes, countStyle: .memory)
    }

    static func storage(_ bytes: Int64?) -> String {
        guard let bytes, bytes > 0 else { return "—" }
        return ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }

    static func userErrorMessage(_ error: Error, fallbackKey: String) -> String {
        if let appError = error as? AppError, !appError.safeUserMessage.isEmpty {
            return appError.safeUserMessage
        }
        return L10n.string(fallbackKey)
    }
}
