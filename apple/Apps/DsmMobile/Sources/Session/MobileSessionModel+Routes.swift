import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation

/// 跨 NAS 选择器静默连接失败：目标 NAS 暂时不可用（不会弹出登录或证书确认）。
struct MobileSilentConnectError: LocalizedError, Equatable {
    var errorDescription: String? { L10n.string("ios.session.target-unavailable") }
}

extension MobileSessionModel {
    // MARK: - 前台保活

    /// App 进入前台时每 4 分钟对所有在线 NAS 做一次轻量只读保活；进入后台时停止。
    func setForeground(_ foreground: Bool) {
        contexts.forEach { $0.setForeground(foreground) }
        keepAliveTask?.cancel()
        keepAliveTask = nil
        guard foreground else { return }
        let interval = keepAliveInterval
        keepAliveTask = Task { [weak self] in
            while !Task.isCancelled {
                do { try await Task.sleep(for: interval) } catch { return }
                await self?.keepAliveTick()
            }
        }
    }

    /// 会话已失效的 NAS 会被断开并提示；网络暂时不可达不断开，由路线切换处理。
    func keepAliveTick() async {
        for context in contexts {
            let workspace = context.workspace
            do {
                try await validateSession(workspace)
            } catch let error as AppError where [.authenticationRequired, .otpRequired].contains(error.category) {
                guard self.context(for: context.id) === context, context.workspace == workspace,
                      revokeExtension(context.id) else { continue }
                drop(context)
                let sessions = sessions, profileID = context.id
                Task { try? await sessions.remove(for: profileID) }
                toasts.show(L10n.string("ios.session.expired", workspace.profile.displayName), kind: .error)
            } catch {
                continue
            }
        }
    }

    // MARK: - 跨 NAS

    /// 获取一台 NAS 的上下文：已在线直接返回；否则先恢复已保存会话，再尝试已保存密码。
    /// 全程静默，失败只抛出 `MobileSilentConnectError`，绝不弹出登录表单。新连接加入在线列表但不切换当前工作区。
    func connectSilently(_ profileID: UUID) async throws -> MobileWorkspaceContext {
        if let context = context(for: profileID) { return context }
        guard let profile = profiles.first(where: { $0.id == profileID }) else { throw MobileSilentConnectError() }
        do {
            let found = try await discover(profile, attempt: nil)
            var workspace: MobileWorkspace?
            if let session = try await sessions.load(for: profileID) {
                let candidate = MobileWorkspace(profile: profile, connection: found.profile,
                                                capabilities: found.capabilities, session: session, route: found.route)
                do {
                    try await validateSession(candidate)
                    workspace = candidate
                } catch let error as AppError where [.authenticationRequired, .otpRequired].contains(error.category) {
                    try? await sessions.remove(for: profileID)
                }
            }
            if workspace == nil {
                guard let password = await savedPassword(for: profile) else { throw MobileSilentConnectError() }
                let session = try await auth.login(profile: found.profile, capabilities: found.capabilities,
                                                   account: profile.usernameHint ?? "", password: password, otpCode: nil)
                workspace = MobileWorkspace(profile: profile, connection: found.profile, capabilities: found.capabilities,
                                            session: session, route: found.route)
            }
            try Task.checkCancellation()
            if let context = context(for: profileID) { return context }
            guard let workspace else { throw MobileSilentConnectError() }
            _ = try? await extensionAccess?.publish(profile: workspace.profile, connection: workspace.connection,
                                                capabilities: workspace.capabilities, session: workspace.session)
            let context = try makeContext(workspace)
            attach(context)
            return context
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            throw MobileSilentConnectError()
        }
    }

    // MARK: - 路线双向切换

    func networkChanged(_ change: MobileNetworkChange) {
        routeTask?.cancel()
        routeTask = nil
        guard change.current.isSatisfied, !contexts.isEmpty else { return }
        routeTask = Task { [weak self] in await self?.reevaluateRoutes() }
    }

    /// 网络变化后静默复查在线的 QuickConnect 工作区：
    /// - 切到蜂窝或计费网络时，从局域网回落到外网直连或中转；
    /// - 回到不计费网络时，静默探测局域网候选，会话校验通过后原地热升级，不退出登录、不重置浏览位置；
    /// - 当前局域网地址失效时重新寻找可用路线。
    func reevaluateRoutes() async {
        guard !isReevaluatingRoutes, !isConnecting, pendingCertificate == nil else { return }
        isReevaluatingRoutes = true
        defer { isReevaluatingRoutes = false }
        let metered = network.kind.isMetered
        let auth = auth
        let discoverCapabilities: MobileRouteProber.Discover = { try await auth.discover(profile: $0) }
        for context in contexts {
            guard !Task.isCancelled else { return }
            let current = context.workspace
            guard let address = try? NasAddressParser.parse(current.profile.host, defaultPort: current.profile.port),
                  address.kind == .quickConnect else { continue }
            var candidate: MobileRouteProber.Result?
            if metered {
                if current.route == .lan {
                    candidate = try? await discover(current.profile, attempt: nil, excludingLocal: true)
                }
            } else if current.route != .lan {
                candidate = await probeLocalRoute(current.profile, quickConnectID: address.host)
            } else if !(await prober.isReachable(current.connection, route: .lan, discover: discoverCapabilities)) {
                candidate = try? await discover(current.profile, attempt: nil)
            }
            guard let candidate, candidate.route != current.route || candidate.profile.host != current.connection.host
                    || candidate.profile.port != current.connection.port else { continue }
            let upgraded = MobileWorkspace(profile: current.profile, connection: candidate.profile,
                                           capabilities: candidate.capabilities, session: current.session,
                                           route: candidate.route)
            guard (try? await validateSession(upgraded)) != nil, !Task.isCancelled,
                  self.context(for: context.id) === context, context.workspace == current else { continue }
            do {
                try context.updateConnection(upgraded)
            } catch {
                continue
            }
            _ = try? await extensionAccess?.publish(profile: upgraded.profile, connection: upgraded.connection,
                                                capabilities: upgraded.capabilities, session: upgraded.session)
        }
    }

    private func probeLocalRoute(_ profile: NasProfile, quickConnectID: String) async -> MobileRouteProber.Result? {
        guard let endpoints = try? await resolver.resolve(id: quickConnectID) else { return nil }
        let candidates = endpoints.filter { $0.kind == .local }.compactMap { endpoint in
            (try? profile.updating(host: endpoint.host, port: profile.portOverride ?? endpoint.port)).map {
                MobileRouteProber.Candidate(profile: $0, route: .lan)
            }
        }
        guard !candidates.isEmpty else { return nil }
        let auth = auth
        return try? await prober.firstReachable(candidates, discover: { try await auth.discover(profile: $0) })
    }
}
