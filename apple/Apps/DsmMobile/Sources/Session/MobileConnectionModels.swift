import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation

/// 连接过程中向用户展示的阶段。
enum MobileConnectStage: Equatable {
    case locating, local, internet, relay, signingIn, restoring

    var title: String {
        switch self {
        case .locating: L10n.string("ios.connect.stage.locating")
        case .local: L10n.string("ios.connect.stage.local")
        case .internet: L10n.string("ios.connect.stage.internet")
        case .relay: L10n.string("ios.connect.stage.relay")
        case .signingIn: L10n.string("ios.connect.stage.signing-in")
        case .restoring: L10n.string("ios.connect.stage.restoring")
        }
    }
}

struct MobileConnectProgress: Equatable {
    let profileName: String
    var stage: MobileConnectStage
}

/// 表单中的待提交连接信息。
struct MobileConnectionDraft: Equatable {
    var profileID: UUID?
    var displayName = ""
    var address = ""
    var port = ""
    var username = ""
    var password = ""
    var otpCode = ""
    var rememberPassword = true
    var autoLogin = false

    init() {}

    init(profile: NasProfile, password: String?, autoLogin: Bool) {
        profileID = profile.id
        displayName = profile.displayName
        address = profile.host
        port = profile.portOverride.map(String.init) ?? ""
        username = profile.usernameHint ?? ""
        self.password = password ?? ""
        rememberPassword = password != nil
        self.autoLogin = autoLogin && password != nil
    }

    var canSubmit: Bool {
        !address.trimmingCharacters(in: .whitespaces).isEmpty
            && !username.trimmingCharacters(in: .whitespaces).isEmpty && !password.isEmpty
    }

    /// 生成设备配置。地址或账号改变时视为另一条连接，生成新编号，绝不把旧会话交给新目标。
    func makeProfile(existing: NasProfile?) throws -> NasProfile {
        let trimmedPort = port.trimmingCharacters(in: .whitespaces)
        var manualPort: Int?
        if !trimmedPort.isEmpty {
            guard let parsed = Int(trimmedPort), (1...65_535).contains(parsed) else {
                throw NasProfileValidationError.invalidPort
            }
            manualPort = parsed
        }
        let parsed = try NasAddressParser.parse(address, defaultPort: manualPort ?? 5_001)
        let portOverride = parsed.hasExplicitPort ? parsed.port : manualPort
        let name = displayName.trimmingCharacters(in: .whitespaces)
        let candidate = try NasProfile(
            id: existing?.id ?? UUID(),
            displayName: name.isEmpty ? parsed.host : name,
            host: parsed.host,
            port: portOverride ?? parsed.port,
            portOverride: portOverride,
            usernameHint: username,
            pinnedCertificateSHA256: existing.flatMap { $0.host == parsed.host && $0.portOverride == portOverride ? $0.pinnedCertificateSHA256 : nil },
            lastDsmBuild: existing.flatMap { $0.host == parsed.host ? $0.lastDsmBuild : nil }
        )
        guard let existing, MobileWorkspaceIdentity(existing) != MobileWorkspaceIdentity(candidate) else { return candidate }
        return try NasProfile(displayName: candidate.displayName, host: candidate.host, port: candidate.port,
                              portOverride: candidate.portOverride, usernameHint: candidate.usernameHint)
    }
}

/// 待用户确认的证书。
struct MobileCertificatePrompt: Identifiable {
    let id = UUID()
    let error: DsmCertificateTrustError
    let previousFingerprint: String?

    var review: DsmCertificateReview { error.review }

    var isChange: Bool { if case .changed = error { true } else { false } }

    var allowsTrust: Bool {
        if case .invalid = error { return false }
        return review.canBePinned
    }

    var formattedPreviousFingerprint: String? {
        previousFingerprint.map { value in
            stride(from: 0, to: value.count, by: 2).map { offset in
                let start = value.index(value.startIndex, offsetBy: offset)
                return String(value[start..<value.index(start, offsetBy: min(2, value.distance(from: start, to: value.endIndex)))])
            }.joined(separator: ":")
        }
    }
}

/// 已登录的工作区：用户保存的配置、实际连接地址、接口能力、会话与当前路线。
struct MobileWorkspace: Equatable {
    let profile: NasProfile
    let connection: NasProfile
    let capabilities: CapabilitySet
    let session: AuthSession
    var route: MobileRoute

    init(profile: NasProfile, connection: NasProfile, capabilities: CapabilitySet, session: AuthSession,
         route: MobileRoute? = nil) {
        self.profile = profile
        self.connection = connection
        self.capabilities = capabilities
        self.session = session
        self.route = route ?? MobileRoute.classify(host: connection.host)
    }

    /// 当前路线是否经 QuickConnect 中转。
    var isRelay: Bool { route == .relay }

    static func == (lhs: Self, rhs: Self) -> Bool {
        lhs.profile == rhs.profile && lhs.connection == rhs.connection && lhs.session == rhs.session && lhs.route == rhs.route
    }
}
