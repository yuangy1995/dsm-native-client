import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 设备配置、登录连接与多台 NAS 的会话生命周期。
///
/// - 可同时保持多台 NAS 在线，其中一台为当前工作区；可单独断开任意一台。
/// - 自动登录只在冷启动时触发一次；使用中退出登录只清除会话，不改变自动登录开关。
/// - 设备列表点击连接时，先恢复已保存会话，失效后使用已保存密码重新登录。
@MainActor
@Observable
final class MobileSessionModel {
    enum Origin { case form, list }

    struct Submission {
        var profile: NasProfile
        let account: String
        let password: String
        let otpCode: String?
        let rememberPassword: Bool
        let autoLogin: Bool
        let origin: Origin
    }

    private enum Retry {
        case login(Submission)
        case restore(NasProfile, origin: Origin)
    }

    typealias SessionValidator = @Sendable (MobileWorkspace) async throws -> Void

    private(set) var profiles: [NasProfile]
    private(set) var savedPasswordIDs: Set<UUID> = []
    /// 在线工作区，按连接先后排列。
    private(set) var contexts: [MobileWorkspaceContext] = []
    private(set) var activeProfileID: UUID?
    private(set) var progress: MobileConnectProgress?
    var pendingCertificate: MobileCertificatePrompt?
    /// 表单内需用户对照处理的错误。
    var formError: String?
    var needsOTP = false
    /// 设备列表发起连接但缺少密码或验证码时，请求界面打开编辑页。
    var credentialRequest: NasProfile?
    /// 已有工作区在线时，用户正在设备列表中添加或连接另一台 NAS。
    var isAddingDevice = false

    let network: MobileNetworkMonitor
    let tasks: MobileTaskCenter
    let store: MobileProfileStore
    let sessions: any SessionSecureStoring
    let passwords: any PasswordSecureStoring
    let auth: any AuthRepository
    let resolver: any QuickConnectResolving
    let extensionAccess: MobileExtensionAccess?
    let toasts: LSToastCenter
    let validateSession: SessionValidator
    let prober: MobileRouteProber
    let keepAliveInterval: Duration
    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored private var attemptID: UUID?
    @ObservationIgnored private var retry: Retry?
    @ObservationIgnored private var started = false
    @ObservationIgnored var keepAliveTask: Task<Void, Never>?
    @ObservationIgnored var routeTask: Task<Void, Never>?
    @ObservationIgnored var isReevaluatingRoutes = false

    init(store: MobileProfileStore, sessions: any SessionSecureStoring, passwords: any PasswordSecureStoring,
         auth: (any AuthRepository)? = nil, resolver: any QuickConnectResolving = DsmQuickConnectResolver(),
         extensionAccess: MobileExtensionAccess?, toasts: LSToastCenter,
         network: MobileNetworkMonitor? = nil, tasks: MobileTaskCenter? = nil,
         prober: MobileRouteProber = MobileRouteProber(), keepAliveInterval: Duration = .seconds(240),
         validateSession: @escaping SessionValidator = MobileSessionModel.validateWithFileAccess) {
        self.store = store
        self.sessions = sessions
        self.passwords = passwords
        self.auth = auth ?? DsmAuthRepository(sessionStore: sessions)
        self.resolver = resolver
        self.extensionAccess = extensionAccess
        self.toasts = toasts
        self.network = network ?? MobileNetworkMonitor()
        self.tasks = tasks ?? MobileTaskCenter()
        self.prober = prober
        self.keepAliveInterval = keepAliveInterval
        self.validateSession = validateSession
        profiles = store.load()
        try? extensionAccess?.accounts.reconcileProfiles(profiles)
        self.network.addHandler { [weak self] change in self?.networkChanged(change) }
    }

    var isConnecting: Bool { progress != nil }

    /// 当前工作区。
    var activeContext: MobileWorkspaceContext? { contexts.first { $0.id == activeProfileID } }

    var workspace: MobileWorkspace? { activeContext?.workspace }

    /// 获取另一台在线 NAS 的上下文与仓库。
    func context(for profileID: UUID) -> MobileWorkspaceContext? { contexts.first { $0.id == profileID } }

    func isOnline(_ profile: NasProfile) -> Bool { context(for: profile.id) != nil }

    func autoLogin(for profile: NasProfile) -> Bool { store.autoLogin(for: profile.id) }

    func savedPassword(for profile: NasProfile) async -> String? { try? await passwords.load(for: profile.id) }

    /// 冷启动：读取已保存密码标记，并对上次使用且开启自动登录的设备尝试恢复。
    func start() async {
        guard !started else { return }
        started = true
        for profile in profiles where await savedPassword(for: profile) != nil { savedPasswordIDs.insert(profile.id) }
        guard let profile = profiles.first(where: { $0.id == store.lastProfileID }) ?? profiles.first,
              store.autoLogin(for: profile.id), savedPasswordIDs.contains(profile.id) else { return }
        restore(profile, origin: .list)
    }

    /// 设备列表中的“连接”；已在线的设备直接切换过去。
    func connect(_ profile: NasProfile) {
        guard !isConnecting else { return }
        if isOnline(profile) {
            activate(profile.id)
            isAddingDevice = false
            return
        }
        restore(profile, origin: .list)
    }

    /// 编辑表单中的“连接”。
    func submit(_ draft: MobileConnectionDraft) {
        guard !isConnecting else { return }
        formError = nil
        do {
            let existing = profiles.first { $0.id == draft.profileID }
            let otp = draft.otpCode.trimmingCharacters(in: .whitespaces)
            login(Submission(profile: try draft.makeProfile(existing: existing),
                             account: draft.username.trimmingCharacters(in: .whitespaces), password: draft.password,
                             otpCode: otp.isEmpty ? nil : otp, rememberPassword: draft.rememberPassword,
                             autoLogin: draft.autoLogin, origin: .form))
        } catch {
            formError = Self.message(for: error)
        }
    }

    func cancelConnection() {
        task?.cancel()
        task = nil
        attemptID = nil
        progress = nil
    }

    /// 切换当前工作区：释放旧工作区的页面状态，旧会话保持在线。
    func activate(_ profileID: UUID) {
        guard let next = context(for: profileID) else { return }
        if activeProfileID != profileID { activeContext?.deactivate() }
        activeProfileID = profileID
        store.lastProfileID = profileID
        next.activate()
    }

    /// 退出当前 NAS 的登录。
    func logout() {
        guard let activeProfileID else { return }
        disconnect(activeProfileID, toast: L10n.string("ios.toast.signed-out"))
    }

    /// 单独断开一台 NAS：只清除该设备的会话，不改变自动登录与已保存密码。
    func disconnect(_ profileID: UUID, toast: String? = nil) {
        guard let context = context(for: profileID), revokeExtension(profileID) else { return }
        if activeProfileID == profileID { cancelConnection() }
        let workspace = context.workspace
        drop(context)
        let auth = auth, sessions = sessions
        Task {
            // 先移除本地会话，防止退出后立刻重连读到旧会话或新会话被迟到删除。
            try? await sessions.remove(for: profileID)
            try? await auth.logout(profile: workspace.connection, capabilities: workspace.capabilities, session: workspace.session)
        }
        toasts.show(toast ?? L10n.string("ios.toast.disconnected", workspace.profile.displayName))
    }

    func remove(_ profile: NasProfile) {
        guard revokeExtension(profile.id) else { return }
        if let context = context(for: profile.id) { drop(context) }
        if credentialRequest?.id == profile.id { credentialRequest = nil }
        profiles.removeAll { $0.id == profile.id }
        savedPasswordIDs.remove(profile.id)
        store.save(profiles)
        store.removeAutoLogin(for: profile.id)
        if store.lastProfileID == profile.id { store.lastProfileID = nil }
        let sessions = sessions, passwords = passwords
        Task {
            try? await sessions.remove(for: profile.id)
            try? await passwords.remove(for: profile.id)
        }
    }

    func trustPendingCertificate() {
        guard let prompt = pendingCertificate, prompt.allowsTrust, let retry else { return }
        pendingCertificate = nil
        self.retry = nil
        let original: NasProfile
        switch retry {
        case .login(let submission): original = submission.profile
        case .restore(let profile, _): original = profile
        }
        do {
            let updated = try original.updating(pinnedCertificateSHA256: prompt.review.sha256Fingerprint)
            guard revokeExtension(original.id) else { return }
            if profiles.contains(where: { $0.id == updated.id }) { upsert(updated) }
            switch retry {
            case .login(var submission):
                submission.profile = updated
                login(submission)
            case .restore(_, let origin):
                restore(updated, origin: origin)
            }
        } catch {
            report(error, origin: .list, profile: original)
        }
    }

    func dismissCertificate() {
        pendingCertificate = nil
        retry = nil
    }

    // MARK: - 连接流程

    private func login(_ submission: Submission) {
        run(name: submission.profile.displayName, stage: .locating) { [self] attempt in
            let connection = try await discover(submission.profile, attempt: attempt)
            setStage(.signingIn, attempt)
            let session = try await auth.login(profile: connection.profile, capabilities: connection.capabilities,
                                               account: submission.account, password: submission.password,
                                               otpCode: submission.otpCode)
            try check(attempt)
            if submission.rememberPassword {
                try await passwords.save(submission.password, for: submission.profile.id)
                savedPasswordIDs.insert(submission.profile.id)
            } else {
                try? await passwords.remove(for: submission.profile.id)
                savedPasswordIDs.remove(submission.profile.id)
            }
            try check(attempt)
            store.setAutoLogin(submission.autoLogin && submission.rememberPassword, for: submission.profile.id)
            try await finish(MobileWorkspace(profile: submission.profile, connection: connection.profile,
                                             capabilities: connection.capabilities, session: session,
                                             route: connection.route), attempt: attempt)
        } failure: { [self] error in
            if error is DsmCertificateTrustError { retry = .login(submission) }
            report(error, origin: submission.origin, profile: submission.profile)
        }
    }

    private func restore(_ profile: NasProfile, origin: Origin) {
        run(name: profile.displayName, stage: .restoring) { [self] attempt in
            guard let session = try await sessions.load(for: profile.id) else {
                try await loginWithSavedPassword(profile, origin: origin, attempt: attempt)
                return
            }
            try check(attempt)
            let connection = try await discover(profile, attempt: attempt)
            let workspace = MobileWorkspace(profile: profile, connection: connection.profile,
                                            capabilities: connection.capabilities, session: session, route: connection.route)
            do {
                try await validateSession(workspace)
            } catch let error as AppError where [.authenticationRequired, .otpRequired].contains(error.category) {
                try check(attempt)
                guard revokeExtension(profile.id) else { throw CancellationError() }
                try? await sessions.remove(for: profile.id)
                try await loginWithSavedPassword(profile, origin: origin, attempt: attempt)
                return
            }
            try check(attempt)
            try await finish(workspace, attempt: attempt)
        } failure: { [self] error in
            if error is DsmCertificateTrustError { retry = .restore(profile, origin: origin) }
            report(error, origin: origin, profile: profile)
        }
    }

    /// 会话不存在或已失效时使用已保存密码；没有密码则请求用户填写。
    private func loginWithSavedPassword(_ profile: NasProfile, origin: Origin, attempt: UUID) async throws {
        guard let password = await savedPassword(for: profile) else {
            try check(attempt)
            finishAttempt(attempt)
            savedPasswordIDs.remove(profile.id)
            credentialRequest = profile
            return
        }
        try check(attempt)
        finishAttempt(attempt)
        login(Submission(profile: profile, account: profile.usernameHint ?? "", password: password, otpCode: nil,
                         rememberPassword: true, autoLogin: store.autoLogin(for: profile.id), origin: origin))
    }

    private func finish(_ workspace: MobileWorkspace, attempt: UUID) async throws {
        if let extensionAccess {
            do {
                try await extensionAccess.publish(profile: workspace.profile, connection: workspace.connection,
                                                  capabilities: workspace.capabilities, session: workspace.session)
            } catch is CancellationError {
                throw CancellationError()
            } catch {
                // 系统“文件”与分享暂不可用不阻断 App 内登录。
                toasts.show(L10n.string("ios.connect.error.extensions"), kind: .info)
            }
        }
        try check(attempt)
        let context = try makeContext(workspace)
        upsert(workspace.profile)
        needsOTP = false
        formError = nil
        credentialRequest = nil
        attach(context)
        activate(context.id)
        isAddingDevice = false
        finishAttempt(attempt)
    }

    /// 发现可用地址。QuickConnect 候选并发探测，最先成功者胜出；均不可用时请求中转。
    func discover(_ profile: NasProfile, attempt: UUID?, excludingLocal: Bool = false) async throws -> MobileRouteProber.Result {
        let address = try NasAddressParser.parse(profile.host, defaultPort: profile.port)
        guard address.kind == .quickConnect else {
            return .init(profile: profile, capabilities: try await auth.discover(profile: profile),
                         route: MobileRoute.classify(host: profile.host))
        }
        if let attempt { setStage(.locating, attempt) }
        let endpoints: [QuickConnectEndpoint]
        do {
            endpoints = try await resolver.resolve(id: address.host)
        } catch let error as QuickConnectResolutionError where error == .noDirectRoute {
            endpoints = []
        }
        let candidates = endpoints.filter { !excludingLocal || $0.kind != .local }.compactMap { endpoint in
            (try? profile.updating(host: endpoint.host, port: profile.portOverride ?? endpoint.port)).map {
                MobileRouteProber.Candidate(profile: $0, route: endpoint.kind == .local ? .lan : .internet)
            }
        }
        if !candidates.isEmpty {
            if let attempt {
                try check(attempt)
                setStage(candidates.contains { $0.route == .lan } ? .local : .internet, attempt)
            }
            let auth = auth
            if let result = try await prober.firstReachable(candidates, discover: { try await auth.discover(profile: $0) }) {
                return result
            }
        }
        if let attempt {
            try check(attempt)
            setStage(.relay, attempt)
        }
        let relay = try await resolver.requestRelay(id: address.host)
        let relayProfile = try profile.updating(host: relay.host, port: relay.port, clearCertificatePin: true)
        return .init(profile: relayProfile, capabilities: try await auth.discover(profile: relayProfile), route: .relay)
    }

    // MARK: - 工作区管理

    func makeContext(_ workspace: MobileWorkspace) throws -> MobileWorkspaceContext {
        try MobileWorkspaceContext(workspace: workspace, toasts: toasts, network: network, tasks: tasks, session: self)
    }

    /// 加入在线列表；同一设备重新登录时替换旧上下文。
    func attach(_ context: MobileWorkspaceContext) {
        if let old = self.context(for: context.id) {
            old.tearDown()
            contexts.removeAll { $0 === old }
        }
        context.setForeground(contexts.first?.isForeground ?? true)
        contexts.append(context)
    }

    /// 从在线列表移除；若是当前工作区，切换到仍在线的另一台。
    func drop(_ context: MobileWorkspaceContext) {
        context.tearDown()
        contexts.removeAll { $0 === context }
        guard activeProfileID == context.id else { return }
        activeProfileID = nil
        if let next = contexts.last { activate(next.id) }
    }

    // MARK: - 尝试管理

    private func run(name: String, stage: MobileConnectStage,
                     _ body: @escaping (UUID) async throws -> Void,
                     failure: @escaping (Error) -> Void) {
        let attempt = UUID()
        attemptID = attempt
        progress = MobileConnectProgress(profileName: name, stage: stage)
        task = Task { [self] in
            do {
                try await body(attempt)
            } catch is CancellationError {
                finishAttempt(attempt)
            } catch {
                guard attemptID == attempt else { return }
                finishAttempt(attempt)
                failure(error)
            }
        }
    }

    private func check(_ attempt: UUID) throws {
        try Task.checkCancellation()
        guard attemptID == attempt else { throw CancellationError() }
    }

    private func setStage(_ stage: MobileConnectStage, _ attempt: UUID) {
        guard attemptID == attempt else { return }
        progress?.stage = stage
    }

    private func finishAttempt(_ attempt: UUID) {
        guard attemptID == attempt else { return }
        attemptID = nil
        task = nil
        progress = nil
    }

    private func report(_ error: Error, origin: Origin, profile: NasProfile) {
        if let error = error as? DsmCertificateTrustError {
            pendingCertificate = MobileCertificatePrompt(error: error, previousFingerprint: profile.pinnedCertificateSHA256)
            return
        }
        let message = Self.message(for: error)
        needsOTP = (error as? AppError)?.category == .otpRequired
        switch origin {
        case .form:
            formError = message
        case .list where needsOTP:
            credentialRequest = profile
        case .list:
            toasts.show(message, kind: .error)
        }
    }

    private func upsert(_ profile: NasProfile) {
        profiles.removeAll { $0.id == profile.id }
        profiles.append(profile)
        profiles.sort { $0.displayName.localizedStandardCompare($1.displayName) == .orderedAscending }
        store.save(profiles)
        try? extensionAccess?.accounts.reconcileProfiles(profiles)
    }

    func revokeExtension(_ profileID: UUID) -> Bool {
        do {
            try extensionAccess?.revoke(profileID: profileID)
            return true
        } catch {
            toasts.show(L10n.string("ios.connect.error.extensions-revoke"), kind: .error)
            return false
        }
    }

    static func message(for error: Error) -> String {
        (error as? AppError)?.safeUserMessage
            ?? (error as? LocalizedError)?.errorDescription
            ?? L10n.string("ios.connect.error.generic")
    }
}
