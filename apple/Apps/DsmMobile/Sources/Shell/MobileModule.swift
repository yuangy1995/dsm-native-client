import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation

/// 工作区一级功能。顺序即 iPad 侧栏与“更多”菜单中的展示顺序；原始值用于本机持久化，不得改名。
enum MobileModule: String, CaseIterable, Identifiable, Hashable, Sendable {
    case files, photos, chat, nas, downloads, containers, virtualMachines, settings

    var id: String { rawValue }

    var title: String {
        switch self {
        case .files: L10n.string("ios.module.files")
        case .photos: L10n.string("ios.module.photos")
        case .chat: L10n.string("ios.module.chat")
        case .nas: L10n.string("ios.module.nas")
        case .downloads: L10n.string("ios.module.downloads")
        case .containers: L10n.string("ios.module.containers")
        case .virtualMachines: L10n.string("ios.module.virtual-machines")
        case .settings: L10n.string("ios.module.settings")
        }
    }

    var systemImage: String {
        switch self {
        case .files: "folder"
        case .photos: "photo.on.rectangle.angled"
        case .chat: "bubble.left.and.bubble.right"
        case .nas: "externaldrive"
        case .downloads: "arrow.down.circle"
        case .containers: "shippingbox"
        case .virtualMachines: "desktopcomputer"
        case .settings: "gearshape"
        }
    }

    /// 文件与设置始终可用；其余模块需要 NAS 具备对应接口并经账号权限确认。
    var requiresAuthorization: Bool { self != .files && self != .settings }

    func isAvailable(in capabilities: CapabilitySet) -> Bool {
        func supports(_ apiName: String) -> Bool { capabilities[apiName]?.selectedVersion != nil }
        switch self {
        case .files, .settings:
            return true
        case .downloads:
            return supports(DsmAPIName.downloadStationTask) || supports(DsmAPIName.downloadStation2Task)
        case .containers:
            return supports(DsmAPIName.dockerContainer)
        case .virtualMachines:
            return supports(DsmAPIName.virtualizationAPIGuest) || supports(DsmAPIName.virtualizationGuest)
        case .nas:
            return [DsmAPIName.coreSystem, DsmAPIName.coreSystemUtilization, DsmAPIName.storageOverview,
                    DsmAPIName.coreUpgradeServer].contains(where: supports)
        case .photos:
            // Photos 按方法固定使用 v1，不参与全局 selectedVersion 自动选版，需与 SynologyPhotosRepository.call 及 macOS 对齐。
            return ["SYNO.Foto.UserInfo", "SYNO.Foto.Setting.User", "SYNO.Foto.Setting.Admin",
                    "SYNO.Foto.Setting.TeamSpace"].allSatisfy { name in
                guard let capability = capabilities[name] else { return false }
                return capability.minVersion <= 1 && capability.maxVersion >= 1 && capability.requestFormat == .json
            }
        case .chat:
            return supports(DsmAPIName.chatChannel) && supports(DsmAPIName.chatUser)
        }
    }
}

struct MobileModuleAccessSnapshot: Sendable, Equatable {
    var allowed: Set<MobileModule> = []
    var lookupFailed = false
}

/// 只读取既有权限摘要和照片访问设置，不用业务列表试探套件权限。
struct MobileModuleAccessReader: Sendable {
    let capabilities: CapabilitySet
    let readPrivileges: @Sendable () async throws -> DsmDesktopAppPrivileges
    let readPhotoAccess: @Sendable () async throws -> Void

    func read() async -> MobileModuleAccessSnapshot {
        var result = MobileModuleAccessSnapshot()
        do {
            result.allowed = Self.resolve(try await readPrivileges(), capabilities: capabilities)
        } catch {
            result.lookupFailed = true
            if Task.isCancelled || Self.stopsFurtherReads(error) { return result }
        }
        guard !Task.isCancelled else { return .init(lookupFailed: true) }
        if MobileModule.photos.isAvailable(in: capabilities) {
            do {
                try await readPhotoAccess()
                result.allowed.insert(.photos)
            } catch {
                if let error = error as? AppError,
                   [.permissionDenied, .apiUnavailable, .versionUnsupported].contains(error.category) {
                    result.allowed.remove(.photos)
                } else { result.lookupFailed = true }
            }
        }
        return result
    }

    static func resolve(_ privileges: DsmDesktopAppPrivileges, capabilities: CapabilitySet) -> Set<MobileModule> {
        let mappings: [(MobileModule, DsmDesktopApplication)] = [
            (.chat, .chat), (.downloads, .downloads), (.virtualMachines, .virtualMachines),
            (.containers, .containers), (.nas, .nasSettings)
        ]
        return Set(mappings.compactMap { module, application in
            let allowed: Bool
            switch module {
            case .nas:
                allowed = privileges.isAdministrator && privileges.applications[application] != false
            case .containers:
                // 与 macOS/Android 对齐：DSM 常不在 AppPrivilege 中为管理员单列容器键，管理员默认允许（显式 false 除外）。
                allowed = (privileges.isAdministrator && privileges.applications[application] != false)
                    || privileges.applications[application] == true
            default:
                allowed = privileges.applications[application] == true
            }
            return allowed && module.isAvailable(in: capabilities) ? module : nil
        })
    }

    private static func stopsFurtherReads(_ error: Error) -> Bool {
        if error is CancellationError || error is DsmCertificateTrustError { return true }
        guard let error = error as? AppError else { return false }
        return [.tlsUntrusted, .tlsCertificateChanged, .cancelled, .authenticationRequired].contains(error.category)
    }
}
