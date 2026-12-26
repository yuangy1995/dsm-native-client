import DsmCore
import DsmLocalization
import Foundation
import UIKit

/// 照片一级分类页签。
enum MobilePhotosTab: String, CaseIterable, Identifiable, Sendable {
    case timeline
    case folders
    case albums
    case people
    case shared

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .timeline: "ios.photos.tab.timeline"
        case .folders: "ios.photos.tab.folders"
        case .albums: "ios.photos.tab.albums"
        case .people: "ios.photos.tab.people"
        case .shared: "ios.photos.tab.shared"
        }
    }

    var systemImage: String {
        switch self {
        case .timeline: "photo.on.rectangle"
        case .folders: "folder"
        case .albums: "rectangle.stack"
        case .people: "person.2"
        case .shared: "person.2.wave.2"
        }
    }

    /// 空间切换仅适用于按个人／共享隔离的分类；相册与共享页为跨空间统一视图。
    var supportsSpaceSwitcher: Bool {
        switch self {
        case .timeline, .folders, .people: true
        case .albums, .shared: false
        }
    }
}

/// 人物页签下的子分类。
enum MobilePhotosPeopleSubtab: String, CaseIterable, Identifiable, Sendable {
    case people
    case themes

    var id: String { rawValue }

    var titleKey: String {
        switch self {
        case .people: "ios.photos.people.subtab.people"
        case .themes: "ios.photos.people.subtab.themes"
        }
    }

    var category: SynologyPhotoCategory {
        switch self {
        case .people: .person
        case .themes: .concept
        }
    }
}

/// 网格列数偏好：支持 2–5 列直选并持久化在本机。
enum MobilePhotosColumnPreference {
    static let storageKey = "lanstash.mobile.photos.grid-columns.v1"
    static let supportedColumns = [2, 3, 4, 5]
    static let minimumColumns = 2
    static let maximumColumns = 5
    static let defaultColumns = 3

    static func clamp(_ value: Int) -> Int {
        min(max(value, minimumColumns), maximumColumns)
    }

    static func load(defaults: UserDefaults = .standard) -> Int {
        let stored = defaults.integer(forKey: storageKey)
        guard stored != 0 else { return defaultColumns }
        return clamp(stored)
    }

    static func save(_ columns: Int, defaults: UserDefaults = .standard) {
        defaults.set(clamp(columns), forKey: storageKey)
    }
}

/// 照片网格角标分类：实况照片仅展示同心圆图标，视频展示底部渐变与纯白时长。
enum MobilePhotoBadge: Equatable, Sendable {
    case none
    case livePhoto
    case video(durationText: String)

    var showsVideoPlayFallback: Bool {
        if case .video(let durationText) = self {
            return durationText.isEmpty
        }
        return false
    }

    static func isVideoMediaType(_ mediaType: String) -> Bool {
        mediaType == "video" || mediaType == "video360" || mediaType == "video_360"
    }

    static func classify(_ photo: SynologyPhoto) -> MobilePhotoBadge {
        if photo.mediaType == "live" || photo.mediaType == "motion_photo" {
            return .livePhoto
        }
        if isVideoMediaType(photo.mediaType) {
            return .video(durationText: formatDuration(photo.duration))
        }
        return .none
    }

    static func formatDuration(_ seconds: Double?) -> String {
        guard let seconds, seconds.isFinite, seconds > 0 else { return "" }
        let total = max(1, Int(seconds.rounded(.down)))
        let hours = total / 3_600
        let minutes = (total % 3_600) / 60
        let secs = total % 60
        if hours > 0 {
            return String(format: "%d:%02d:%02d", hours, minutes, secs)
        }
        return String(format: "%d:%02d", minutes, secs)
    }
}

/// Unix 毫秒时间戳解析与日期分组辅助。
enum MobilePhotoTimestamp {
    /// Synology Photos 索引时间以 Unix 毫秒表示；保留毫秒精度转换。
    static func date(fromUnixMilliseconds milliseconds: Double) -> Date {
        guard milliseconds.isFinite else { return Date(timeIntervalSince1970: 0) }
        return Date(timeIntervalSince1970: milliseconds / 1_000.0)
    }

    static func date(fromUnixMilliseconds milliseconds: Int64) -> Date {
        Date(timeIntervalSince1970: Double(milliseconds) / 1_000.0)
    }

    /// 套件返回日历日期；用覆盖全部时区的边界读取，避免本机与 NAS 时区差异漏掉边缘照片。
    static func queryRange(for days: [SynologyPhotoDay]) -> ClosedRange<Int>? {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 0) ?? .gmt
        let dates = days.compactMap {
            calendar.date(from: DateComponents(year: $0.year, month: $0.month, day: $0.day))
        }
        guard let first = dates.min(), let last = dates.max() else { return nil }
        return max(0, Int(first.timeIntervalSince1970) - 86_400)...(Int(last.timeIntervalSince1970) + 172_800)
    }
}

/// 时间线按日分组区块。
struct MobilePhotoSection: Identifiable, Equatable, Sendable {
    let id: String
    let date: Date
    let title: String
    let photos: [SynologyPhoto]

    /// 按日期（日历天）分组，保留每组内原有顺序，组间按日期降序排列。
    static func group(
        photos: [SynologyPhoto],
        calendar: Calendar = .autoupdatingCurrent,
        locale: Locale = L10n.locale,
        now: Date = Date()
    ) -> [MobilePhotoSection] {
        guard !photos.isEmpty else { return [] }
        let entries = photos.map { ($0, $0.takenAt) }
        return group(entries: entries, calendar: calendar, locale: locale, now: now)
    }

    /// 按给定 Unix 毫秒时间戳分组（常用于索引时间或测试边界验证）。
    static func group(
        photosWithMilliseconds entries: [(photo: SynologyPhoto, timestampMs: Int64)],
        calendar: Calendar = .autoupdatingCurrent,
        locale: Locale = L10n.locale,
        now: Date = Date()
    ) -> [MobilePhotoSection] {
        let mapped = entries.map { ($0.photo, MobilePhotoTimestamp.date(fromUnixMilliseconds: $0.timestampMs)) }
        return group(entries: mapped, calendar: calendar, locale: locale, now: now)
    }

    private static func group(
        entries: [(photo: SynologyPhoto, date: Date)],
        calendar: Calendar,
        locale: Locale,
        now: Date
    ) -> [MobilePhotoSection] {
        var buckets: [Date: [SynologyPhoto]] = [:]
        for entry in entries {
            let dayStart = calendar.startOfDay(for: entry.date)
            buckets[dayStart, default: []].append(entry.photo)
        }
        let sortedDays = buckets.keys.sorted(by: >)
        let currentYear = calendar.component(.year, from: now)
        let sameYearFormatter = DateFormatter()
        sameYearFormatter.calendar = calendar
        sameYearFormatter.timeZone = calendar.timeZone
        sameYearFormatter.locale = locale
        sameYearFormatter.setLocalizedDateFormatFromTemplate("MMMMd")

        let otherYearFormatter = DateFormatter()
        otherYearFormatter.calendar = calendar
        otherYearFormatter.timeZone = calendar.timeZone
        otherYearFormatter.locale = locale
        otherYearFormatter.setLocalizedDateFormatFromTemplate("yMMMMd")

        let keyFormatter = DateFormatter()
        keyFormatter.calendar = calendar
        keyFormatter.timeZone = calendar.timeZone
        keyFormatter.locale = Locale(identifier: "en_US_POSIX")
        keyFormatter.dateFormat = "yyyy-MM-dd"

        return sortedDays.compactMap { day in
            guard let items = buckets[day] else { return nil }
            let year = calendar.component(.year, from: day)
            let title: String
            if calendar.isDate(day, inSameDayAs: now) {
                title = L10n.string("ios.photos.date.today")
            } else if let yesterday = calendar.date(byAdding: .day, value: -1, to: now),
                      calendar.isDate(day, inSameDayAs: yesterday) {
                title = L10n.string("ios.photos.date.yesterday")
            } else if year == currentYear {
                title = sameYearFormatter.string(from: day)
            } else {
                title = otherYearFormatter.string(from: day)
            }
            return MobilePhotoSection(
                id: keyFormatter.string(from: day),
                date: day,
                title: title,
                photos: items
            )
        }
    }
}

/// 照片多选状态机：长按进入，切分类或目录自动退出，多选态点击仅切换勾选。
struct MobilePhotoSelectionState: Equatable, Sendable {
    private(set) var isSelecting = false
    private(set) var selectedIDs: Set<SynologyPhotoID> = []

    var count: Int { selectedIDs.count }
    var isEmpty: Bool { selectedIDs.isEmpty }

    mutating func enter(with id: SynologyPhotoID) {
        isSelecting = true
        selectedIDs.insert(id)
    }

    mutating func toggle(_ id: SynologyPhotoID) {
        guard isSelecting else { return }
        if selectedIDs.contains(id) {
            selectedIDs.remove(id)
        } else {
            selectedIDs.insert(id)
        }
    }

    mutating func selectAll(_ ids: [SynologyPhotoID]) {
        isSelecting = true
        selectedIDs.formUnion(ids)
    }

    mutating func deselectAll() {
        selectedIDs.removeAll()
    }

    mutating func exit() {
        isSelecting = false
        selectedIDs.removeAll()
    }

    mutating func prune(validIDs: Set<SynologyPhotoID>) {
        selectedIDs.formIntersection(validIDs)
    }

    func contains(_ id: SynologyPhotoID) -> Bool {
        selectedIDs.contains(id)
    }

    func isAllSelected(in ids: [SynologyPhotoID]) -> Bool {
        !ids.isEmpty && ids.allSatisfy { selectedIDs.contains($0) }
    }
}

/// 照片两行多选底部操作栏状态快照：用于视图渲染与单测验证。
struct MobilePhotoBatchBarState: Equatable, Sendable {
    let selectedCount: Int
    let allSelected: Bool
    let hasSelection: Bool
    let canSave: Bool
    let canAddToAlbum: Bool
    let canTransfer: Bool
    let canRemoveFromAlbum: Bool
    let canDelete: Bool

    var selectToggleTitleKey: String {
        allSelected ? "ios.photos.select.none" : "ios.photos.select.all"
    }

    init(
        selection: MobilePhotoSelectionState,
        allPhotoIDs: [SynologyPhotoID],
        canManageAlbums: Bool,
        isFoldersTab: Bool,
        canTransferFiles: Bool,
        supportsRemoveFromAlbum: Bool,
        isMutating: Bool
    ) {
        let hasSelection = !selection.isEmpty
        self.selectedCount = selection.count
        self.allSelected = selection.isAllSelected(in: allPhotoIDs)
        self.hasSelection = hasSelection
        let actionable = hasSelection && !isMutating
        self.canSave = actionable
        self.canAddToAlbum = actionable && canManageAlbums
        self.canTransfer = actionable && isFoldersTab && canTransferFiles
        self.canRemoveFromAlbum = actionable && supportsRemoveFromAlbum
        self.canDelete = actionable
    }
}

/// 上传与入册分步记录：原件上传完成后独立执行入册，入册失败仅重试入册，不重传原件。
struct MobilePhotosPendingAlbumAttach: Equatable, Sendable {
    let albumID: Int
    let albumName: String
    let uploadedPhotos: [SynologyPhoto]
}

/// 照片页内已解码缩略图内存缓存，按连接版本、项目与尺寸隔离。
final class MobilePhotosThumbnailCache: @unchecked Sendable {
    enum Variant: String, Sendable {
        case thumbnail = "thumb"
        case preview = "preview"
        case album = "album"
        case category = "category"
        case folderCover = "folder-cover"
    }

    private let cache = NSCache<NSString, UIImage>()
    private let lock = NSLock()
    private var costByKey: [String: Int] = [:]
    private var totalBytes: Int64 = 0

    init(countLimit: Int = 600, totalCostLimit: Int = 96 * 1_024 * 1_024) {
        cache.countLimit = countLimit
        cache.totalCostLimit = totalCostLimit
    }

    static func key(
        connectionRevision: Int,
        variant: Variant,
        space: SynologyPhotoSpace,
        id: Int,
        revision: String?
    ) -> String {
        "\(connectionRevision):\(variant.rawValue):\(space.rawValue):\(id):\(revision ?? "")"
    }

    func image(forKey key: String) -> UIImage? {
        cache.object(forKey: key as NSString)
    }

    func store(_ image: UIImage, forKey key: String, byteCost: Int? = nil) {
        let estimated = byteCost ?? Self.estimatedBytes(for: image)
        cache.setObject(image, forKey: key as NSString, cost: estimated)
        lock.withLock {
            if let old = costByKey[key] {
                totalBytes -= Int64(old)
            }
            costByKey[key] = estimated
            totalBytes += Int64(estimated)
        }
    }

    var estimatedByteCount: Int64 {
        lock.withLock { max(0, totalBytes) }
    }

    func clearAll() {
        cache.removeAllObjects()
        lock.withLock {
            costByKey.removeAll()
            totalBytes = 0
        }
    }

    private static func estimatedBytes(for image: UIImage) -> Int {
        guard let cgImage = image.cgImage else { return 64 * 1_024 }
        return max(1, cgImage.bytesPerRow * cgImage.height)
    }
}

/// 将底层错误转换为面向普通用户的简洁说明，不暴露内部术语或错误码。
enum MobilePhotosErrorText {
    static func message(for error: Error, fallbackKey: String) -> String {
        if let appError = error as? AppError {
            return appError.safeUserMessage
        }
        return L10n.string(fallbackKey)
    }
}
