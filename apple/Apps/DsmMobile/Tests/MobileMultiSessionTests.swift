import DsmCore
import DsmNetwork
import XCTest
@testable import DsmMobile

@MainActor
final class MobileMultiSessionTests: XCTestCase {
    private var defaults: UserDefaults!
    private var suite: String!

    override func setUp() async throws {
        suite = "MobileMultiSessionTests.\(UUID().uuidString)"
        defaults = UserDefaults(suiteName: suite)
    }

    override func tearDown() async throws {
        defaults.removePersistentDomain(forName: suite)
    }

    func test多台NAS同时在线可切换并单独断开() async throws {
        let auth = RoutingAuth()
        let model = makeModel(auth: auth)
        let a = try await signIn(model, address: "a.example.com")
        let b = try await signIn(model, address: "b.example.com")
        XCTAssertEqual(model.contexts.map(\.id), [a.id, b.id])
        XCTAssertEqual(model.activeProfileID, b.id)
        let contextA = try XCTUnwrap(model.context(for: a.id))
        let contextB = try XCTUnwrap(model.context(for: b.id))

        model.activate(a.id)
        XCTAssertTrue(contextA.isActive)
        XCTAssertFalse(contextB.isActive, "切换后旧工作区释放页面状态")
        XCTAssertEqual(model.workspace?.profile.id, a.id)

        model.connect(b)
        XCTAssertEqual(model.activeProfileID, b.id, "已在线的设备直接切换，不重新登录")
        XCTAssertEqual(auth.logins, 2)

        model.disconnect(b.id)
        XCTAssertEqual(model.contexts.map(\.id), [a.id])
        XCTAssertEqual(model.activeProfileID, a.id)
        try await waitUntil { auth.logouts == 1 }
        XCTAssertTrue(model.autoLogin(for: b), "断开不改变自动登录")
    }

    func test保活发现会话失效时只断开该NAS() async throws {
        let expired = HostFlag()
        let toasts = LSToastCenter()
        let model = makeModel(toasts: toasts) { workspace in
            if expired.value == workspace.connection.host {
                throw AppError(category: .authenticationRequired, isRetryable: false, safeUserMessage: "x")
            }
        }
        let a = try await signIn(model, address: "a.example.com")
        _ = try await signIn(model, address: "b.example.com")
        expired.value = "b.example.com"
        await model.keepAliveTick()
        XCTAssertEqual(model.contexts.map(\.id), [a.id])
        XCTAssertEqual(model.activeProfileID, a.id)
        XCTAssertEqual(toasts.current?.kind, .error)
    }

    func test前台定时保活进入后台后停止() async throws {
        let counter = HostFlag()
        let model = makeModel(keepAliveInterval: .milliseconds(20)) { _ in counter.increment() }
        _ = try await signIn(model, address: "a.example.com")
        model.setForeground(true)
        try await waitUntil { counter.count >= 2 }
        model.setForeground(false)
        XCTAssertFalse(try XCTUnwrap(model.activeContext).isVisible(.files))
        let stopped = counter.count
        try await Task.sleep(for: .milliseconds(120))
        XCTAssertLessThanOrEqual(counter.count, stopped + 1)
    }

    func test静默连接已保存的NAS且不切换当前工作区() async throws {
        let auth = RoutingAuth()
        let model = makeModel(auth: auth)
        let a = try await signIn(model, address: "a.example.com")
        let b = try await signIn(model, address: "b.example.com")
        model.disconnect(b.id)
        try await waitUntil { auth.logouts == 1 }
        model.activate(a.id)
        let context = try await model.connectSilently(b.id)
        XCTAssertEqual(context.id, b.id)
        XCTAssertEqual(model.activeProfileID, a.id)
        XCTAssertEqual(Set(model.contexts.map(\.id)), [a.id, b.id])
        let again = try await model.connectSilently(b.id)
        XCTAssertTrue(again === context, "已在线直接复用")
    }

    func test静默连接缺少凭据时报错且不弹出表单() async throws {
        let profile = try NasProfile(displayName: "NAS", host: "c.example.com", port: 5001, usernameHint: "alice")
        MobileProfileStore(defaults: defaults).save([profile])
        let model = makeModel()
        do {
            _ = try await model.connectSilently(profile.id)
            XCTFail("应当失败")
        } catch {
            XCTAssertTrue(error is MobileSilentConnectError)
        }
        XCTAssertNil(model.credentialRequest)
        XCTAssertNil(model.progress)
        XCTAssertTrue(model.contexts.isEmpty)
    }

    func test回到同局域网后原地热升级为局域网直连() async throws {
        let auth = RoutingAuth()
        auth.set("192.168.1.10", nil)
        auth.set("203.0.113.5", 10)
        let model = makeModel(auth: auth, resolver: FakeResolver())
        _ = try await signIn(model, address: "mynas")
        let context = try XCTUnwrap(model.activeContext)
        XCTAssertEqual(context.workspace.route, .internet)

        auth.set("192.168.1.10", 10)
        await model.reevaluateRoutes()
        XCTAssertTrue(model.activeContext === context, "不退出登录、不重建工作区")
        XCTAssertEqual(context.workspace.route, .lan)
        XCTAssertEqual(context.workspace.connection.host, "192.168.1.10")
        XCTAssertEqual(context.connectionRevision, 1)
    }

    func test切到蜂窝网络时从局域网回落到外网() async throws {
        let auth = RoutingAuth()
        auth.set("192.168.1.10", 5)
        auth.set("203.0.113.5", 80)
        let network = MobileNetworkMonitor(debounce: .seconds(30))
        let model = makeModel(auth: auth, resolver: FakeResolver(), network: network)
        _ = try await signIn(model, address: "mynas")
        let context = try XCTUnwrap(model.activeContext)
        XCTAssertEqual(context.workspace.route, .lan)

        network.receive(MobilePathSnapshot(isSatisfied: true, interfaces: ["en0:wifi"]))
        network.receive(MobilePathSnapshot(isSatisfied: true, interfaces: ["pdp_ip0:cellular"], isExpensive: true,
                                           usesCellular: true))
        await model.reevaluateRoutes()
        XCTAssertTrue(model.activeContext === context)
        XCTAssertEqual(context.workspace.route, .internet)
        XCTAssertEqual(context.workspace.connection.host, "203.0.113.5")
    }

    // MARK: - 辅助

    private func makeModel(auth: any AuthRepository = RoutingAuth(), resolver: any QuickConnectResolving = FakeResolver(),
                           toasts: LSToastCenter = LSToastCenter(), network: MobileNetworkMonitor? = nil,
                           keepAliveInterval: Duration = .seconds(240),
                           validate: @escaping MobileSessionModel.SessionValidator = { _ in }) -> MobileSessionModel {
        MobileSessionModel(store: MobileProfileStore(defaults: defaults), sessions: MemorySecureStore(),
                           passwords: MemorySecureStore(),
                                  auth: auth, resolver: resolver, extensionAccess: nil, toasts: toasts, network: network,
                                  prober: MobileRouteProber(lanTimeout: .milliseconds(200), internetTimeout: .milliseconds(400)),
                                  keepAliveInterval: keepAliveInterval, validateSession: validate)
    }

    private func signIn(_ model: MobileSessionModel, address: String) async throws -> NasProfile {
        var draft = MobileConnectionDraft()
        draft.address = address
        draft.username = "alice"
        draft.password = "secret"
        draft.autoLogin = true
        let before = model.contexts.count
        model.submit(draft)
        try await waitUntil { model.contexts.count == before + 1 && !model.isConnecting }
        return try XCTUnwrap(model.workspace?.profile)
    }

    private func waitUntil(_ condition: @MainActor () -> Bool) async throws {
        for _ in 0..<500 {
            if condition() { return }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTFail("等待条件超时")
    }
}

final class HostFlag: @unchecked Sendable {
    private let lock = NSLock()
    private var _value: String?
    private var _count = 0
    var value: String? {
        get { lock.withLock { _value } }
        set { lock.withLock { _value = newValue } }
    }
    var count: Int { lock.withLock { _count } }
    func increment() { lock.withLock { _count += 1 } }
}

/// 按主机控制能力发现：`nil` 表示不可达，数值为响应延迟毫秒；未登记的主机立即成功。
final class RoutingAuth: AuthRepository, @unchecked Sendable {
    private let lock = NSLock()
    private var delays: [String: Int?] = [:]
    private var _logins = 0
    private var _logouts = 0
    var logins: Int { lock.withLock { _logins } }
    var logouts: Int { lock.withLock { _logouts } }

    func set(_ host: String, _ delay: Int?) { lock.withLock { delays[host] = .some(delay) } }

    func discover(profile: NasProfile) async throws -> CapabilitySet {
        let entry = lock.withLock { delays[profile.host] }
        switch entry {
        case .none: return CapabilitySet([:])
        case .some(.none): throw AppError(category: .networkUnavailable, isRetryable: true, safeUserMessage: "x")
        case .some(.some(let delay)):
            try await Task.sleep(for: .milliseconds(delay))
            return CapabilitySet([:])
        }
    }

    func login(profile: NasProfile, capabilities: CapabilitySet, account: String, password: String,
               otpCode: String?) async throws -> AuthSession {
        lock.withLock { _logins += 1 }
        return AuthSession(sid: "sid-\(profile.host)", synoToken: nil, did: nil, isPortalPort: false)
    }

    func restoreSession(for profileID: UUID) async throws -> AuthSession? { nil }
    func clearSession(for profileID: UUID) async throws {}
    func logout(profile: NasProfile, capabilities: CapabilitySet, session: AuthSession) async throws {
        lock.withLock { _logouts += 1 }
    }
}

struct FakeResolver: QuickConnectResolving {
    func resolve(id: String) async throws -> [QuickConnectEndpoint] {
        [QuickConnectEndpoint(host: "192.168.1.10", port: 5001, kind: .local),
         QuickConnectEndpoint(host: "203.0.113.5", port: 5001, kind: .external)]
    }

    func requestRelay(id: String) async throws -> QuickConnectEndpoint {
        throw QuickConnectResolutionError.relayUnavailable
    }
}
