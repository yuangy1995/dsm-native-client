import DsmCore
import XCTest
@testable import DsmMobile

@MainActor
final class MobileSessionModelTests: XCTestCase {
    private var defaults: UserDefaults!
    private var suite: String!

    override func setUp() async throws {
        suite = "MobileSessionModelTests.\(UUID().uuidString)"
        defaults = UserDefaults(suiteName: suite)
    }

    override func tearDown() async throws {
        defaults.removePersistentDomain(forName: suite)
    }

    func test表单登录成功后保存配置密码与自动登录() async throws {
        let (model, auth, passwords) = makeModel()
        var draft = MobileConnectionDraft()
        draft.address = "nas.example.com"
        draft.username = "alice"
        draft.password = "secret"
        draft.autoLogin = true
        model.submit(draft)
        try await waitUntil { model.workspace != nil }
        let profile = try XCTUnwrap(model.workspace?.profile)
        XCTAssertEqual(model.profiles.map(\.id), [profile.id])
        XCTAssertEqual(auth.logins, 1)
        let saved: String? = try await passwords.load(for: profile.id)
        XCTAssertEqual(saved, "secret")
        XCTAssertTrue(model.autoLogin(for: profile))
        XCTAssertNil(model.progress)
    }

    func test退出登录只清除会话不关闭自动登录也不删密码() async throws {
        let (model, _, passwords) = makeModel()
        let profile = try await signIn(model)
        model.logout()
        XCTAssertNil(model.workspace)
        XCTAssertTrue(model.autoLogin(for: profile))
        let saved: String? = try await passwords.load(for: profile.id)
        XCTAssertEqual(saved, "secret")
    }

    func test退出后在设备列表点连接使用已保存密码直接重连() async throws {
        let (model, auth, _) = makeModel()
        let profile = try await signIn(model)
        model.logout()
        try await waitUntil { auth.logouts == 1 }
        model.connect(profile)
        try await waitUntil { model.workspace != nil }
        XCTAssertEqual(auth.logins, 2)
        XCTAssertNil(model.credentialRequest)
    }

    func test没有已保存凭据时请求打开编辑页() async throws {
        let profile = try NasProfile(displayName: "NAS", host: "nas.example.com", port: 5001, usernameHint: "alice")
        MobileProfileStore(defaults: defaults).save([profile])
        let (model, auth, _) = makeModel()
        model.connect(profile)
        try await waitUntil { model.credentialRequest != nil }
        XCTAssertEqual(model.credentialRequest?.id, profile.id)
        XCTAssertEqual(auth.logins, 0)
        XCTAssertNil(model.progress)
    }

    func test设备列表连接失败用悬浮提示而表单失败内联显示() async throws {
        let toasts = LSToastCenter()
        let (model, auth, _) = makeModel(toasts: toasts)
        auth.loginError = AppError(category: .authenticationRequired, isRetryable: false, safeUserMessage: "密码错误")
        var draft = MobileConnectionDraft()
        draft.address = "nas.example.com"
        draft.username = "alice"
        draft.password = "wrong"
        model.submit(draft)
        try await waitUntil { model.formError != nil }
        XCTAssertEqual(model.formError, "密码错误")
        XCTAssertNil(toasts.current)
    }

    func test移除设备删除本机密码与自动登录() async throws {
        let (model, _, passwords) = makeModel()
        let profile = try await signIn(model)
        model.remove(profile)
        XCTAssertTrue(model.profiles.isEmpty)
        XCTAssertNil(model.workspace)
        XCTAssertFalse(model.autoLogin(for: profile))
        try await waitUntil {
            let saved: String? = try? await passwords.load(for: profile.id)
            return saved == nil
        }
    }

    func test地址或账号变化时生成新的设备编号() throws {
        let existing = try NasProfile(displayName: "NAS", host: "a.example.com", port: 5001, usernameHint: "alice")
        var draft = MobileConnectionDraft(profile: existing, password: "x", autoLogin: false)
        XCTAssertEqual(try draft.makeProfile(existing: existing).id, existing.id)
        draft.username = "bob"
        XCTAssertNotEqual(try draft.makeProfile(existing: existing).id, existing.id)
        draft.username = "alice"
        draft.address = "b.example.com"
        XCTAssertNotEqual(try draft.makeProfile(existing: existing).id, existing.id)
    }

    // MARK: - 辅助

    private func makeModel(toasts: LSToastCenter = LSToastCenter()) -> (MobileSessionModel, FakeAuth, MemorySecureStore) {
        let auth = FakeAuth()
        let passwords = MemorySecureStore()
        let model = MobileSessionModel(store: MobileProfileStore(defaults: defaults), sessions: MemorySecureStore(),
                                       passwords: passwords, auth: auth, extensionAccess: nil, toasts: toasts,
                                       validateSession: { _ in })
        return (model, auth, passwords)
    }

    private func signIn(_ model: MobileSessionModel) async throws -> NasProfile {
        var draft = MobileConnectionDraft()
        draft.address = "nas.example.com"
        draft.username = "alice"
        draft.password = "secret"
        draft.autoLogin = true
        model.submit(draft)
        try await waitUntil { model.workspace != nil }
        return try XCTUnwrap(model.workspace?.profile)
    }

    private func waitUntil(_ condition: @MainActor () async -> Bool) async throws {
        for _ in 0..<500 {
            if await condition() { return }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTFail("等待条件超时")
    }
}

final class FakeAuth: AuthRepository, @unchecked Sendable {
    private let lock = NSLock()
    private var _logins = 0
    private var _logouts = 0
    var loginError: Error?
    var logins: Int { lock.withLock { _logins } }
    var logouts: Int { lock.withLock { _logouts } }

    func discover(profile: NasProfile) async throws -> CapabilitySet { CapabilitySet([:]) }

    func login(profile: NasProfile, capabilities: CapabilitySet, account: String, password: String,
               otpCode: String?) async throws -> AuthSession {
        lock.withLock { _logins += 1 }
        if let loginError { throw loginError }
        return AuthSession(sid: "sid", synoToken: nil, did: nil, isPortalPort: false)
    }

    func restoreSession(for profileID: UUID) async throws -> AuthSession? { nil }
    func clearSession(for profileID: UUID) async throws {}
    func logout(profile: NasProfile, capabilities: CapabilitySet, session: AuthSession) async throws {
        lock.withLock { _logouts += 1 }
    }
}

actor MemorySecureStore: SessionSecureStoring, PasswordSecureStoring {
    private var sessions: [UUID: AuthSession] = [:]
    private var passwords: [UUID: String] = [:]

    func save(_ session: AuthSession, for profileID: UUID) async throws { sessions[profileID] = session }
    func load(for profileID: UUID) async throws -> AuthSession? { sessions[profileID] }
    func save(_ password: String, for profileID: UUID) async throws { passwords[profileID] = password }
    func load(for profileID: UUID) async throws -> String? { passwords[profileID] }
    func remove(for profileID: UUID) async throws {
        sessions[profileID] = nil
        passwords[profileID] = nil
    }
}
