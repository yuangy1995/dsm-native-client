import DsmCore
import Foundation
import Observation

/// 组合根：集中创建 App 级依赖，并把它们交给界面。
@MainActor
@Observable
final class MobileAppModel {
    let settings: MobileAppSettings
    let toasts: LSToastCenter
    let session: MobileSessionModel
    let defaults: UserDefaults
    let notifications: MobileNotificationRouter
    /// 界面测试环境不弹出系统权限请求。
    let requestsSystemPermissions: Bool

    var network: MobileNetworkMonitor { session.network }
    var tasks: MobileTaskCenter { session.tasks }

    init(settings: MobileAppSettings, toasts: LSToastCenter, session: MobileSessionModel, defaults: UserDefaults,
         notifications: MobileNotificationRouter = .shared, requestsSystemPermissions: Bool) {
        self.settings = settings
        self.toasts = toasts
        self.session = session
        self.defaults = defaults
        self.notifications = notifications
        self.requestsSystemPermissions = requestsSystemPermissions
    }

    static func live() -> MobileAppModel {
        let environment = MobileLaunchEnvironment.current
        let toasts = LSToastCenter()
        let extensionAccess = environment.usesExtensions ? try? MobileExtensionAccess.live() : nil
        Task { await extensionAccess?.cleanRetiredSessions() }
        if environment.usesExtensions { MobileNotificationRouter.shared.install() }
        let session = MobileSessionModel(store: MobileProfileStore(defaults: environment.defaults),
                                         sessions: environment.sessions, passwords: environment.passwords,
                                         extensionAccess: extensionAccess, toasts: toasts)
        let model = MobileAppModel(settings: MobileAppSettings(defaults: environment.defaults), toasts: toasts, session: session,
                                   defaults: environment.defaults, requestsSystemPermissions: environment.usesExtensions)
        model.tasks.attach(session: model.session, settings: model.settings, toasts: model.toasts, network: model.network)
#if DEBUG
        model.installUITestWorkspaces()
#endif
        return model
    }
}
