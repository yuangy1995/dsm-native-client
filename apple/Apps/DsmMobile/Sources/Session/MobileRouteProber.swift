import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation

/// 当前连接路线：局域网直连、外网直连或 QuickConnect 中转。
enum MobileRoute: Equatable, Sendable {
    case lan, internet, relay

    var title: String {
        switch self {
        case .lan: L10n.string("ios.route.lan")
        case .internet: L10n.string("ios.route.internet")
        case .relay: L10n.string("ios.route.relay")
        }
    }

    /// 直接地址按主机判断：私有、链路本地地址与 `.local` 名称视为局域网。
    static func classify(host: String) -> MobileRoute {
        if DsmQuickConnectResolver.isTrustedRelayHost(host) { return .relay }
        let value = host.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        if value.hasSuffix(".local") || value == "localhost" { return .lan }
        let octets = value.split(separator: ".").compactMap { UInt8($0) }
        if octets.count == 4, value.split(separator: ".").count == 4 {
            switch (octets[0], octets[1]) {
            case (10, _), (127, _), (169, 254), (192, 168): return .lan
            case (172, 16...31): return .lan
            default: return .internet
            }
        }
        if value.contains(":") {
            if value.hasPrefix("fe8") || value.hasPrefix("fe9") || value.hasPrefix("fea") || value.hasPrefix("feb")
                || value.hasPrefix("fc") || value.hasPrefix("fd") || value == "::1" {
                return .lan
            }
        }
        return .internet
    }
}

/// 并发探测连接候选：所有候选同时发起，最先成功者胜出；局域网与外网分别有独立的超时上限。
struct MobileRouteProber: Sendable {
    struct Candidate: Sendable {
        let profile: NasProfile
        let route: MobileRoute
    }

    struct Result: Sendable {
        let profile: NasProfile
        let capabilities: CapabilitySet
        let route: MobileRoute
    }

    struct Timeout: Error {}

    typealias Discover = @Sendable (NasProfile) async throws -> CapabilitySet

    var lanTimeout: Duration = .milliseconds(2_500)
    var internetTimeout: Duration = .seconds(5)

    func timeout(for route: MobileRoute) -> Duration { route == .lan ? lanTimeout : internetTimeout }

    /// 返回最先成功的候选；全部失败或超时返回 `nil`。只做能力发现，不发送账号密码。
    func firstReachable(_ candidates: [Candidate], discover: @escaping Discover) async throws -> Result? {
        let winner = await withTaskGroup(of: Result?.self) { group -> Result? in
            for candidate in candidates {
                let limit = timeout(for: candidate.route)
                group.addTask {
                    try? await Self.withTimeout(limit) {
                        Result(profile: candidate.profile, capabilities: try await discover(candidate.profile),
                               route: candidate.route)
                    }
                }
            }
            for await result in group {
                if let result {
                    group.cancelAll()
                    return result
                }
            }
            return nil
        }
        try Task.checkCancellation()
        return winner
    }

    /// 在时限内确认地址仍可达。
    func isReachable(_ profile: NasProfile, route: MobileRoute, discover: @escaping Discover) async -> Bool {
        (try? await Self.withTimeout(timeout(for: route)) { try await discover(profile) }) != nil
    }

    static func withTimeout<T: Sendable>(_ limit: Duration, _ operation: @escaping @Sendable () async throws -> T) async throws -> T {
        try await withThrowingTaskGroup(of: T.self) { group in
            group.addTask { try await operation() }
            group.addTask {
                try await Task.sleep(for: limit)
                throw Timeout()
            }
            defer { group.cancelAll() }
            guard let value = try await group.next() else { throw CancellationError() }
            return value
        }
    }
}
