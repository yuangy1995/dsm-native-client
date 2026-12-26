import DsmCore
import DsmLocalization
import Foundation

/// 设备管理一级页签。
enum MobileNasTab: String, CaseIterable, Identifiable, Sendable {
    case overview
    case storage
    case packages
    case tasks
    case users
    case logs

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .overview: "ios.nas.tab.overview"
        case .storage: "ios.nas.tab.storage"
        case .packages: "ios.nas.tab.packages"
        case .tasks: "ios.nas.tab.tasks"
        case .users: "ios.nas.tab.users"
        case .logs: "ios.nas.tab.logs"
        }
    }

    var freshnessKey: String { "nas.\(rawValue)" }

    /// 是否支持按需展开搜索栏。
    var supportsSearch: Bool {
        switch self {
        case .packages, .users, .logs: true
        case .overview, .storage, .tasks: false
        }
    }
}

/// 存储、磁盘与健康状态语义级别。
enum MobileStorageHealthLevel: Equatable, Sendable {
    case healthy
    case warning
    case critical
    case working
    case unknown
}

/// 存储健康状态、RAID 模式与 S.M.A.R.T 状态映射，避免向界面暴露原始 DSM 内部标记。
enum MobileStorageStatusMapper {
    struct StatusPresentation: Equatable, Sendable {
        let level: MobileStorageHealthLevel
        let titleKey: String

        var title: String { L10n.string(titleKey) }
    }

    static func health(for raw: String?) -> StatusPresentation {
        let token = normalize(raw)
        guard !token.isEmpty else {
            return StatusPresentation(level: .unknown, titleKey: "ios.nas.status.unknown")
        }
        switch token {
        case "status_level_normal", "normal", "healthy", "good", "ok", "online", "ready", "initialized", "active":
            return StatusPresentation(level: .healthy, titleKey: "ios.nas.storage.status.healthy")
        case "status_level_warning", "status_level_attention", "warning", "attention", "degraded",
             "background", "attention_required", "not_initialized", "uninitialized", "unused":
            return StatusPresentation(level: .warning, titleKey: token == "degraded"
                ? "ios.nas.storage.status.degraded"
                : (token == "not_initialized" || token == "uninitialized"
                    ? "ios.nas.storage.status.not-initialized"
                    : "ios.nas.storage.status.attention"))
        case "status_level_danger", "status_level_critical", "status_level_crashed",
             "crashed", "danger", "critical", "error", "failed", "failing",
             "system_partition_failed", "read_only", "readonly":
            if token == "crashed" || token == "status_level_crashed" {
                return StatusPresentation(level: .critical, titleKey: "ios.nas.storage.status.crashed")
            }
            if token == "read_only" || token == "readonly" {
                return StatusPresentation(level: .warning, titleKey: "ios.nas.storage.status.read-only")
            }
            return StatusPresentation(level: .critical, titleKey: "ios.nas.storage.status.critical")
        case "expanding", "repairing", "migrating", "converting", "creating",
             "deleting", "checking", "scrubbing", "rebuilding", "resyncing", "actioning":
            return StatusPresentation(level: .working, titleKey: "ios.nas.storage.status.working")
        default:
            if token.contains("normal") || token.contains("healthy") {
                return StatusPresentation(level: .healthy, titleKey: "ios.nas.storage.status.healthy")
            }
            if token.contains("crash") || token.contains("fail") || token.contains("critical") || token.contains("danger") {
                return StatusPresentation(level: .critical, titleKey: "ios.nas.storage.status.critical")
            }
            if token.contains("degrad") {
                return StatusPresentation(level: .warning, titleKey: "ios.nas.storage.status.degraded")
            }
            if token.contains("warn") || token.contains("attention") {
                return StatusPresentation(level: .warning, titleKey: "ios.nas.storage.status.attention")
            }
            if token.contains("scrub") || token.contains("repair") || token.contains("expand") || token.contains("check") {
                return StatusPresentation(level: .working, titleKey: "ios.nas.storage.status.working")
            }
            return StatusPresentation(level: .unknown, titleKey: "ios.nas.status.unknown")
        }
    }

    static func smartStatus(for raw: String?) -> StatusPresentation {
        let token = normalize(raw)
        guard !token.isEmpty else {
            return StatusPresentation(level: .unknown, titleKey: "ios.nas.status.unknown")
        }
        switch token {
        case "normal", "healthy", "ok", "pass", "passed", "good":
            return StatusPresentation(level: .healthy, titleKey: "ios.nas.storage.status.healthy")
        case "warning", "attention", "failing_soon":
            return StatusPresentation(level: .warning, titleKey: "ios.nas.storage.status.attention")
        case "failing", "failed", "critical", "error", "abnormal":
            return StatusPresentation(level: .critical, titleKey: "ios.nas.storage.status.critical")
        case "not_supported", "unsupported", "none":
            return StatusPresentation(level: .unknown, titleKey: "ios.nas.storage.smart.unsupported")
        default:
            return health(for: raw)
        }
    }

    /// 返回 RAID / 存储池模式的本地化键（标准英文缩写如 RAID 5 也经由资源键管理，保持双语一致）。
    static func raidTitleKey(for raw: String?) -> String {
        let token = normalize(raw)
        switch token {
        case "single", "single_disk", "basic_single":
            return "ios.nas.storage.raid.single"
        case "basic":
            return "ios.nas.storage.raid.basic"
        case "jbod":
            return "ios.nas.storage.raid.jbod"
        case "shr", "shr_1", "shr1":
            return "ios.nas.storage.raid.shr"
        case "shr_2", "shr2":
            return "ios.nas.storage.raid.shr2"
        case "raid_0", "raid0":
            return "ios.nas.storage.raid.raid0"
        case "raid_1", "raid1":
            return "ios.nas.storage.raid.raid1"
        case "raid_5", "raid5":
            return "ios.nas.storage.raid.raid5"
        case "raid_6", "raid6":
            return "ios.nas.storage.raid.raid6"
        case "raid_10", "raid10":
            return "ios.nas.storage.raid.raid10"
        case "raid_f1", "raidf1":
            return "ios.nas.storage.raid.raidf1"
        default:
            return "ios.nas.storage.raid.unknown"
        }
    }

    static func localizedRaidMode(_ raw: String?) -> String {
        L10n.string(raidTitleKey(for: raw))
    }

    static func externalStatusTitleKey(for status: NasExternalStorageStatus) -> String {
        switch status {
        case .ready: "ios.nas.storage.external.ready"
        case .busy: "ios.nas.storage.external.busy"
        case .unavailable: "ios.nas.storage.external.unavailable"
        case .unknown: "ios.nas.status.unknown"
        }
    }

    static func externalConnectionLabel(for connection: NasExternalStorageConnection) -> String {
        switch connection {
        case .usb: L10n.string("ios.nas.storage.external.usb")
        case .eSATA: L10n.string("ios.nas.storage.external.esata")
        }
    }

    static func localizedPoolName(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if let number = trailingNumber(matching: "^(?:reuse|pool|storage_pool)[_\\s]*(\\d+)$", in: trimmed) {
            return L10n.string("ios.nas.storage.pool.numbered", number)
        }
        return trimmed.isEmpty ? raw : trimmed
    }

    static func localizedVolumeName(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if let number = trailingNumber(matching: "^volume[_\\s]*(\\d+)$", in: trimmed) {
            return L10n.string("ios.nas.storage.volume.numbered", number)
        }
        return trimmed.isEmpty ? raw : trimmed
    }

    static func localizedDriveName(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if let number = trailingNumber(matching: "^drive[_\\s]*(\\d+)$", in: trimmed) {
            return L10n.string("ios.nas.storage.drive.numbered", number)
        }
        return trimmed.isEmpty ? raw : trimmed
    }

    static func localizedDiskUsedBy(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        let lower = trimmed.lowercased()
        if lower == "unused" || lower == "uninitialized" {
            return L10n.string("ios.nas.storage.disk.used.unused")
        }
        if lower.contains("spare") {
            return L10n.string("ios.nas.storage.disk.used.hot-spare")
        }
        if lower.contains("cache") {
            return L10n.string("ios.nas.storage.disk.used.ssd-cache")
        }
        return localizedPoolName(trimmed)
    }

    private static func trailingNumber(matching pattern: String, in text: String) -> String? {
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return nil }
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        guard let match = regex.firstMatch(in: text, options: [], range: range),
              match.numberOfRanges > 1,
              let numRange = Range(match.range(at: 1), in: text) else {
            return nil
        }
        return String(text[numRange])
    }

    private static func normalize(_ raw: String?) -> String {
        guard let raw else { return "" }
        return raw
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
            .replacingOccurrences(of: "-", with: "_")
            .replacingOccurrences(of: " ", with: "_")
    }
}

/// 系统日志时间筛选范围。
enum MobileNasLogTimeRange: String, CaseIterable, Identifiable, Sendable {
    case all
    case today
    case last7Days
    case last30Days

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .all: "ios.nas.logs.time.all"
        case .today: "ios.nas.logs.time.today"
        case .last7Days: "ios.nas.logs.time.7d"
        case .last30Days: "ios.nas.logs.time.30d"
        }
    }
}

/// 系统日志严重级别筛选。
enum MobileNasLogSeverity: String, CaseIterable, Identifiable, Sendable {
    case all
    case error
    case warning
    case info

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .all: "ios.nas.logs.level.all"
        case .error: "ios.nas.logs.level.error"
        case .warning: "ios.nas.logs.level.warning"
        case .info: "ios.nas.logs.level.info"
        }
    }
}

/// 日志各严重级别实时统计。
struct MobileNasLogSeverityCounts: Equatable, Sendable {
    let all: Int
    let error: Int
    let warning: Int
    let info: Int

    func count(for severity: MobileNasLogSeverity) -> Int {
        switch severity {
        case .all: all
        case .error: error
        case .warning: warning
        case .info: info
        }
    }
}

/// 日志严重级别归一与多维筛选。
enum MobileNasLogFilter {
    static func classifyLevel(_ raw: String?) -> MobileNasLogSeverity {
        let token = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if token.contains("err") || token.contains("crit") || token.contains("alert")
            || token.contains("emerg") || token.contains("fatal") {
            return .error
        }
        if token.contains("warn") {
            return .warning
        }
        return .info
    }

    static func severityCounts(
        entries: [NasLogEntry],
        timeRange: MobileNasLogTimeRange,
        query: String = "",
        now: Date = Date(),
        calendar: Calendar = .current
    ) -> MobileNasLogSeverityCounts {
        let scoped = filter(
            entries: entries,
            timeRange: timeRange,
            severity: .all,
            query: query,
            now: now,
            calendar: calendar
        )
        var errorCount = 0
        var warningCount = 0
        var infoCount = 0
        for entry in scoped {
            switch classifyLevel(entry.level) {
            case .error: errorCount += 1
            case .warning: warningCount += 1
            case .info, .all: infoCount += 1
            }
        }
        return MobileNasLogSeverityCounts(
            all: scoped.count,
            error: errorCount,
            warning: warningCount,
            info: infoCount
        )
    }

    static func filter(
        entries: [NasLogEntry],
        timeRange: MobileNasLogTimeRange,
        severity: MobileNasLogSeverity,
        query: String,
        now: Date = Date(),
        calendar: Calendar = .current
    ) -> [NasLogEntry] {
        let trimmedQuery = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let cutoffDate: Date? = {
            switch timeRange {
            case .all:
                return nil
            case .today:
                return calendar.startOfDay(for: now)
            case .last7Days:
                return now.addingTimeInterval(-7 * 86_400)
            case .last30Days:
                return now.addingTimeInterval(-30 * 86_400)
            }
        }()

        return entries.filter { entry in
            if let cutoffDate {
                guard let date = entry.date, date >= cutoffDate else { return false }
            }
            if severity != .all {
                guard classifyLevel(entry.level) == severity else { return false }
            }
            if !trimmedQuery.isEmpty {
                let haystacks = [entry.message, entry.account ?? "", entry.source ?? ""]
                guard haystacks.contains(where: { $0.lowercased().contains(trimmedQuery) }) else {
                    return false
                }
            }
            return true
        }
    }
}

/// 套件中心筛选分类（5 分类：已安装 / 可更新 / 官方 / 社群 / 全部来源）。
enum MobileNasPackageFilter: String, CaseIterable, Identifiable, Sendable {
    case installed
    case updatable
    case official
    case community
    case allSources

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .installed: "ios.nas.packages.filter.installed"
        case .updatable: "ios.nas.packages.filter.updatable"
        case .official: "ios.nas.packages.filter.official"
        case .community: "ios.nas.packages.filter.community"
        case .allSources: "ios.nas.packages.filter.all-sources"
        }
    }

    static func filter(
        rows: [MobileNasPackageRow],
        filter: MobileNasPackageFilter,
        query: String
    ) -> [MobileNasPackageRow] {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return rows.filter { row in
            switch filter {
            case .installed:
                guard row.isInstalled else { return false }
            case .updatable:
                guard row.isUpdateAvailable else { return false }
            case .official:
                guard row.catalog?.isOfficial == true else { return false }
            case .community:
                guard row.catalog?.isOfficial == false else { return false }
            case .allSources:
                break
            }
            if !trimmed.isEmpty {
                let matchName = row.name.lowercased().contains(trimmed)
                let matchDesc = row.summary.lowercased().contains(trimmed)
                guard matchName || matchDesc else { return false }
            }
            return true
        }
    }
}

/// 面向终端用户的数值、时长与日期格式化器（始终遵循 App 当前语言）。
enum MobileNasMetricFormatter {
    static func bytes(_ value: Int64?) -> String {
        guard let value, value >= 0 else { return "—" }
        let formatter = ByteCountFormatter()
        formatter.allowedUnits = [.useKB, .useMB, .useGB, .useTB]
        formatter.countStyle = .file
        return formatter.string(fromByteCount: value)
    }

    static func speed(_ bytesPerSecond: Int64) -> String {
        let clamped = max(0, bytesPerSecond)
        let formatted = bytes(clamped)
        return L10n.string("ios.nas.metric.speed", formatted)
    }

    static func percent(_ value: Double) -> String {
        let clamped = min(max(value, 0), 100)
        return String(format: "%.0f%%", clamped)
    }

    static func temperature(_ celsius: Double?) -> String {
        guard let celsius, celsius.isFinite else { return "—" }
        return L10n.string("ios.nas.metric.temp", Int(celsius.rounded()))
    }

    static func uptime(_ seconds: Int64?) -> String {
        guard let seconds, seconds >= 0 else { return "—" }
        let totalMinutes = Int(seconds / 60)
        let days = totalMinutes / (24 * 60)
        let hours = (totalMinutes % (24 * 60)) / 60
        let minutes = totalMinutes % 60
        if days > 0 {
            return L10n.string("ios.nas.uptime.days-hours", days, hours)
        }
        if hours > 0 {
            return L10n.string("ios.nas.uptime.hours-minutes", hours, minutes)
        }
        return L10n.string("ios.nas.uptime.minutes", max(1, minutes))
    }

    @MainActor
    static func dateTime(_ date: Date?) -> String {
        guard let date else { return "—" }
        let formatter = DateFormatter()
        formatter.locale = AppLanguageStore.shared.locale
        formatter.dateStyle = .short
        formatter.timeStyle = .short
        return formatter.string(from: date)
    }

    static func userSafeMessage(for error: Error, fallbackKey: String) -> String {
        if let appError = error as? AppError, !appError.safeUserMessage.isEmpty {
            return appError.safeUserMessage
        }
        return L10n.string(fallbackKey)
    }

    static func packageStatusTitle(_ package: NasPackage) -> String {
        let normalized = (package.status ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch normalized {
        case "running", "active":
            return L10n.string("ios.nas.packages.status.running")
        case "stopped", "inactive":
            return L10n.string("ios.nas.packages.status.stopped")
        case "starting":
            return L10n.string("ios.nas.packages.status.starting")
        case "stopping":
            return L10n.string("ios.nas.packages.status.stopping")
        case "updating", "upgrading":
            return L10n.string("ios.nas.packages.status.updating")
        case "installing":
            return L10n.string("ios.nas.packages.status.installing")
        case "uninstalling":
            return L10n.string("ios.nas.packages.status.uninstalling")
        case "repairing":
            return L10n.string("ios.nas.packages.status.repairing")
        default:
            return L10n.string("ios.nas.status.unknown")
        }
    }

    static func isPackageRunning(_ package: NasPackage) -> Bool {
        let normalized = (package.status ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return normalized == "running" || normalized == "active"
    }

    static func taskTypeTitle(_ raw: String?) -> String {
        let normalized = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch normalized {
        case "script":
            return L10n.string("ios.nas.tasks.type.script")
        case "event_script":
            return L10n.string("nas.tasks.type.triggered")
        case "custom":
            return L10n.string("nas.tasks.type.custom")
        case "recycle":
            return L10n.string("ios.nas.tasks.type.recycle")
        case "beep":
            return L10n.string("ios.nas.tasks.type.beep")
        case "service":
            return L10n.string("ios.nas.tasks.type.service")
        case "shutdown", "reboot", "power":
            return L10n.string("ios.nas.tasks.type.power")
        default:
            return L10n.string("ios.nas.tasks.type.other")
        }
    }

    static func taskNextTriggerTitle(_ raw: String?) -> String? {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return nil
        }
        switch trimmed.lowercased() {
        case "bootup":
            return L10n.string("nas.tasks.trigger.bootup")
        case "shutdown":
            return L10n.string("nas.tasks.trigger.shutdown")
        case "never", "none":
            return L10n.string("nas.tasks.trigger.never")
        default:
            return trimmed
        }
    }

    static func isPowerScheduledTask(_ task: NasScheduledTask) -> Bool {
        let typeToken = (task.type ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if ["shutdown", "reboot", "power"].contains(typeToken) { return true }
        let actionToken = (task.action ?? "").lowercased()
        let nameToken = task.name.lowercased()
        let keywords = ["shutdown", "reboot", "poweroff", "power off"]
        return keywords.contains { actionToken.contains($0) || nameToken.contains($0) }
    }

    static func isAdminAccount(_ account: NasAccount) -> Bool {
        if account.name.lowercased() == "admin" { return true }
        return account.groups?.contains(where: { $0.lowercased() == "administrators" }) == true
    }

    static func isSystemAccount(_ account: NasAccount) -> Bool {
        let lower = account.name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return lower == "admin" || lower == "guest"
    }
}
