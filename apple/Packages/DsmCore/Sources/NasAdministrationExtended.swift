import Foundation
import DsmLocalization

/// 共享文件夹条目。
public struct NasSharedFolder: Identifiable, Hashable, Sendable {
    public var id: String { name }
    public let name: String
    public let volumePath: String
    public let description: String
    public let enableRecycleBin: Bool
    public let recycleBinAdminOnly: Bool
    public let hidden: Bool
    public let isUSBShare: Bool

    public init(
        name: String,
        volumePath: String,
        description: String = "",
        enableRecycleBin: Bool = false,
        recycleBinAdminOnly: Bool = true,
        hidden: Bool = false,
        isUSBShare: Bool = false
    ) {
        self.name = name
        self.volumePath = volumePath
        self.description = description
        self.enableRecycleBin = enableRecycleBin
        self.recycleBinAdminOnly = recycleBinAdminOnly
        self.hidden = hidden
        self.isUSBShare = isUSBShare
    }
}

/// 共享文件夹新建或编辑草稿。
public struct NasSharedFolderDraft: Equatable, Sendable {
    public var name: String
    public var volumePath: String
    public var description: String
    public var enableRecycleBin: Bool
    public var recycleBinAdminOnly: Bool
    public var hidden: Bool

    public init(
        name: String = "",
        volumePath: String = "/volume1",
        description: String = "",
        enableRecycleBin: Bool = true,
        recycleBinAdminOnly: Bool = true,
        hidden: Bool = false
    ) {
        self.name = name
        self.volumePath = volumePath
        self.description = description
        self.enableRecycleBin = enableRecycleBin
        self.recycleBinAdminOnly = recycleBinAdminOnly
        self.hidden = hidden
    }
}

/// 反向代理规则条目。
public struct NasReverseProxyRule: Identifiable, Hashable, Sendable {
    public var id: String { uuid.isEmpty ? "\(description)-\(frontendHost):\(frontendPort)" : uuid }
    public let uuid: String
    public var description: String
    public var frontendHost: String
    public var frontendPort: Int
    public var frontendHTTPS: Bool
    public var frontendHSTS: Bool
    public var backendHost: String
    public var backendPort: Int
    public var backendHTTPS: Bool

    public init(
        uuid: String = "",
        description: String = "",
        frontendHost: String = "",
        frontendPort: Int = 443,
        frontendHTTPS: Bool = true,
        frontendHSTS: Bool = false,
        backendHost: String = "127.0.0.1",
        backendPort: Int = 8080,
        backendHTTPS: Bool = false
    ) {
        self.uuid = uuid
        self.description = description
        self.frontendHost = frontendHost
        self.frontendPort = frontendPort
        self.frontendHTTPS = frontendHTTPS
        self.frontendHSTS = frontendHSTS
        self.backendHost = backendHost
        self.backendPort = backendPort
        self.backendHTTPS = backendHTTPS
    }
}

/// 登录门户端口与协议概览。
public struct NasLoginPortalSettings: Equatable, Sendable {
    public let httpPort: Int
    public let httpsPort: Int
    public let enableHTTPSRedirect: Bool
    public let enableHSTS: Bool
    public let enableCustomDomain: Bool
    public let customDomain: String
    public let enableSPDY: Bool
    public let enableServerHeader: Bool

    public init(
        httpPort: Int = 5000,
        httpsPort: Int = 5001,
        enableHTTPSRedirect: Bool = false,
        enableHSTS: Bool = false,
        enableCustomDomain: Bool = false,
        customDomain: String = "",
        enableSPDY: Bool = true,
        enableServerHeader: Bool = true
    ) {
        self.httpPort = httpPort
        self.httpsPort = httpsPort
        self.enableHTTPSRedirect = enableHTTPSRedirect
        self.enableHSTS = enableHSTS
        self.enableCustomDomain = enableCustomDomain
        self.customDomain = customDomain
        self.enableSPDY = enableSPDY
        self.enableServerHeader = enableServerHeader
    }
}

/// 系统已安装的 TLS 证书条目。
public struct NasCertificateEntry: Identifiable, Hashable, Sendable {
    public let id: String
    public let description: String
    public let issuer: String
    public let subject: String
    public let validFrom: String
    public let validTill: String
    public let isDefault: Bool
    public let isBroken: Bool
    public let renewable: Bool
    public let signatureAlgorithm: String
    public let serviceNames: [String]

    public init(
        id: String,
        description: String,
        issuer: String,
        subject: String,
        validFrom: String,
        validTill: String,
        isDefault: Bool,
        isBroken: Bool,
        renewable: Bool,
        signatureAlgorithm: String,
        serviceNames: [String]
    ) {
        self.id = id
        self.description = description
        self.issuer = issuer
        self.subject = subject
        self.validFrom = validFrom
        self.validTill = validTill
        self.isDefault = isDefault
        self.isBroken = isBroken
        self.renewable = renewable
        self.signatureAlgorithm = signatureAlgorithm
        self.serviceNames = serviceNames
    }
}

/// 自动封锁允许/封锁名单条目。
public struct NasAutoBlockRuleEntry: Identifiable, Hashable, Sendable {
    public var id: String { "\(isDeny ? "deny" : "allow")-\(ip)" }
    public let ip: String
    public let isDeny: Bool
    public let recordTime: String
    public let expireTime: String

    public init(ip: String, isDeny: Bool, recordTime: String = "", expireTime: String = "") {
        self.ip = ip
        self.isDeny = isDeny
        self.recordTime = recordTime
        self.expireTime = expireTime
    }
}

/// 安全与防火墙只读明细汇总。
public struct NasSecurityDetailsSnapshot: Equatable, Sendable {
    public let certificates: [NasCertificateEntry]
    public let denyRules: [NasAutoBlockRuleEntry]
    public let allowRules: [NasAutoBlockRuleEntry]
    public let firewallProfiles: [String]
    public let sessionTimeoutMinutes: Int?
    public let enableCSRFProtection: Bool?
    public let skipIPChecking: Bool?
    public let restartCleanSession: Bool?
    public let allowStaySignedIn: Bool?
    public let allowTrustDevice2FA: Bool?
    public let enableCSPHeader: Bool?

    public init(
        certificates: [NasCertificateEntry] = [],
        denyRules: [NasAutoBlockRuleEntry] = [],
        allowRules: [NasAutoBlockRuleEntry] = [],
        firewallProfiles: [String] = [],
        sessionTimeoutMinutes: Int? = nil,
        enableCSRFProtection: Bool? = nil,
        skipIPChecking: Bool? = nil,
        restartCleanSession: Bool? = nil,
        allowStaySignedIn: Bool? = nil,
        allowTrustDevice2FA: Bool? = nil,
        enableCSPHeader: Bool? = nil
    ) {
        self.certificates = certificates
        self.denyRules = denyRules
        self.allowRules = allowRules
        self.firewallProfiles = firewallProfiles
        self.sessionTimeoutMinutes = sessionTimeoutMinutes
        self.enableCSRFProtection = enableCSRFProtection
        self.skipIPChecking = skipIPChecking
        self.restartCleanSession = restartCleanSession
        self.allowStaySignedIn = allowStaySignedIn
        self.allowTrustDevice2FA = allowTrustDevice2FA
        self.enableCSPHeader = enableCSPHeader
    }
}

/// 常规网络设置概览。
public struct NasNetworkGeneralSettings: Equatable, Sendable {
    public let serverName: String
    public let gateway: String
    public let dnsManual: Bool
    public let dnsPrimary: String
    public let dnsSecondary: String
    public let ipv4First: Bool
    public let arpIgnore: Bool

    public init(
        serverName: String = "",
        gateway: String = "",
        dnsManual: Bool = false,
        dnsPrimary: String = "",
        dnsSecondary: String = "",
        ipv4First: Bool = false,
        arpIgnore: Bool = false
    ) {
        self.serverName = serverName
        self.gateway = gateway
        self.dnsManual = dnsManual
        self.dnsPrimary = dnsPrimary
        self.dnsSecondary = dnsSecondary
        self.ipv4First = ipv4First
        self.arpIgnore = arpIgnore
    }
}

/// 实时打开文件句柄条目。
public struct NasOpenedFileHandle: Identifiable, Hashable, Sendable {
    public let id: String
    public let filename: String
    public let path: String
    public let service: String
    public let user: String
    public let host: String
    public let pid: String

    public init(id: String, filename: String, path: String, service: String, user: String, host: String, pid: String) {
        self.id = id
        self.filename = filename
        self.path = path
        self.service = service
        self.user = user
        self.host = host
        self.pid = pid
    }
}

/// 开机或关机触发的事件计划任务。
public struct NasEventTask: Identifiable, Hashable, Sendable {
    public let id: String
    public let name: String
    public let event: String
    public let owner: String
    public let enabled: Bool
    public let description: String
    public let lastStartTime: String
    public let lastStopTime: String
    public let lastExitCode: Int?

    public init(
        id: String,
        name: String,
        event: String,
        owner: String,
        enabled: Bool,
        description: String = "",
        lastStartTime: String = "",
        lastStopTime: String = "",
        lastExitCode: Int? = nil
    ) {
        self.id = id
        self.name = name
        self.event = event
        self.owner = owner
        self.enabled = enabled
        self.description = description
        self.lastStartTime = lastStartTime
        self.lastStopTime = lastStopTime
        self.lastExitCode = lastExitCode
    }
}

/// 硬盘 S.M.A.R.T. 检测计划条目。
public struct NasSmartScheduleItem: Identifiable, Hashable, Sendable {
    public let id: String
    public let name: String
    public let action: String
    public let enabled: Bool
    public let nextRun: String

    public init(id: String, name: String, action: String, enabled: Bool, nextRun: String = "") {
        self.id = id
        self.name = name
        self.action = action
        self.enabled = enabled
        self.nextRun = nextRun
    }
}

/// 实时文件句柄、系统健康、硬件与索引综合快照。
public struct NasSystemHealthDashboard: Equatable, Sendable {
    public let hostname: String
    public let uptime: String
    public let servicePortCount: Int
    public let networkGeneral: NasNetworkGeneralSettings?
    public let historyRecordingEnabled: Bool?
    public let isMediaReindexing: Bool?
    public let internalHDIdleMinutes: Int?
    public let usbHDIdleMinutes: Int?
    public let beepOnFanFail: Bool?
    public let beepOnVolumeCrash: Bool?
    public let upsEnabled: Bool?
    public let upsModel: String
    public let upsStatus: String
    public let upsChargePercent: Int?
    public let upsRuntimeSeconds: Int?
    public let openedFiles: [NasOpenedFileHandle]
    public let eventTasks: [NasEventTask]
    public let smartSchedules: [NasSmartScheduleItem]

    public init(
        hostname: String = "",
        uptime: String = "",
        servicePortCount: Int = 0,
        networkGeneral: NasNetworkGeneralSettings? = nil,
        historyRecordingEnabled: Bool? = nil,
        isMediaReindexing: Bool? = nil,
        internalHDIdleMinutes: Int? = nil,
        usbHDIdleMinutes: Int? = nil,
        beepOnFanFail: Bool? = nil,
        beepOnVolumeCrash: Bool? = nil,
        upsEnabled: Bool? = nil,
        upsModel: String = "",
        upsStatus: String = "",
        upsChargePercent: Int? = nil,
        upsRuntimeSeconds: Int? = nil,
        openedFiles: [NasOpenedFileHandle] = [],
        eventTasks: [NasEventTask] = [],
        smartSchedules: [NasSmartScheduleItem] = []
    ) {
        self.hostname = hostname
        self.uptime = uptime
        self.servicePortCount = servicePortCount
        self.networkGeneral = networkGeneral
        self.historyRecordingEnabled = historyRecordingEnabled
        self.isMediaReindexing = isMediaReindexing
        self.internalHDIdleMinutes = internalHDIdleMinutes
        self.usbHDIdleMinutes = usbHDIdleMinutes
        self.beepOnFanFail = beepOnFanFail
        self.beepOnVolumeCrash = beepOnVolumeCrash
        self.upsEnabled = upsEnabled
        self.upsModel = upsModel
        self.upsStatus = upsStatus
        self.upsChargePercent = upsChargePercent
        self.upsRuntimeSeconds = upsRuntimeSeconds
        self.openedFiles = openedFiles
        self.eventTasks = eventTasks
        self.smartSchedules = smartSchedules
    }
}

/// 反向代理与登录门户组合快照。
public struct NasPortalAndProxySnapshot: Equatable, Sendable {
    public let portal: NasLoginPortalSettings?
    public let rules: [NasReverseProxyRule]

    public init(portal: NasLoginPortalSettings? = nil, rules: [NasReverseProxyRule] = []) {
        self.portal = portal
        self.rules = rules
    }
}

public extension NasSettingsRepository {
    func listSharedFolders() async throws -> [NasSharedFolder] {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func createSharedFolder(_ draft: NasSharedFolderDraft) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func updateSharedFolder(_ draft: NasSharedFolderDraft) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func deleteSharedFolder(name: String) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func loadPortalAndReverseProxy() async throws -> NasPortalAndProxySnapshot {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func createReverseProxyRule(_ rule: NasReverseProxyRule) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func deleteReverseProxyRule(uuid: String) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func loadSecurityDetails() async throws -> NasSecurityDetailsSnapshot {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func deleteAutoBlockRule(ip: String, deny: Bool) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func loadSystemHealthDashboard() async throws -> NasSystemHealthDashboard {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func silenceHardwareBeep() async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func triggerMediaReindex() async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("shared.89527fd77aba1533"))
    }

    func loadLogCenterLogs(logType: String, keyword: String, offset: Int, limit: Int) async throws -> NasLogPage {
        try await loadLogs(offset: offset, limit: limit)
    }
}
