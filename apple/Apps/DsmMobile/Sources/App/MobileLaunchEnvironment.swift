import DsmCore
import Foundation

/// 启动环境。正式运行使用标准偏好与安全存储；仅 Debug 构建的界面测试使用隔离的内存状态。
struct MobileLaunchEnvironment {
    let defaults: UserDefaults
    let sessions: any SessionSecureStoring
    let passwords: any PasswordSecureStoring
    let usesExtensions: Bool

    @MainActor static let current: MobileLaunchEnvironment = {
#if DEBUG
        if ProcessInfo.processInfo.arguments.contains("-ls-ui-testing") {
            let suite = "lanstash.mobile.ui-testing"
            UserDefaults().removePersistentDomain(forName: suite)
            return MobileLaunchEnvironment(defaults: UserDefaults(suiteName: suite) ?? .standard,
                                           sessions: MobileVolatileSecureStore(), passwords: MobileVolatileSecureStore(),
                                           usesExtensions: false)
        }
#endif
        return MobileLaunchEnvironment(defaults: .standard, sessions: MobileSecureStores.sessions(),
                                       passwords: MobileSecureStores.passwords(), usesExtensions: true)
    }()
}

#if DEBUG
/// 界面测试专用：只存在于本次进程内存，不读写钥匙串。
actor MobileVolatileSecureStore: SessionSecureStoring, PasswordSecureStoring {
    private var sessionValues: [UUID: AuthSession] = [:]
    private var passwordValues: [UUID: String] = [:]

    func save(_ session: AuthSession, for profileID: UUID) async throws { sessionValues[profileID] = session }
    func load(for profileID: UUID) async throws -> AuthSession? { sessionValues[profileID] }
    func save(_ password: String, for profileID: UUID) async throws { passwordValues[profileID] = password }
    func load(for profileID: UUID) async throws -> String? { passwordValues[profileID] }
    func remove(for profileID: UUID) async throws {
        sessionValues[profileID] = nil
        passwordValues[profileID] = nil
    }
}
#endif
