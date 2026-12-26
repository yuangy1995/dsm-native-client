import CoreGraphics
import DsmCore
import DsmFileFeature
import DsmLocalization
import Foundation

/// 文件展示布局：列表或 2 / 3 / 4 列网格（下拉菜单直选）。
enum MobileFilesLayout: String, Codable, CaseIterable, Identifiable, Equatable, Sendable {
    case list
    case grid2
    case grid3
    case grid4

    var id: String { rawValue }

    var isGrid: Bool { self != .list }

    var columnCount: Int {
        switch self {
        case .list: 1
        case .grid2: 2
        case .grid3: 3
        case .grid4: 4
        }
    }

    /// 网格卡片右上角 `···` 按钮直径：按列数严格自适应，避免遮挡缩略图。
    var gridMenuButtonSize: CGFloat {
        switch self {
        case .list, .grid2: 24
        case .grid3: 20
        case .grid4: 18
        }
    }

    var gridMenuIconSize: CGFloat {
        switch self {
        case .list, .grid2: 12
        case .grid3: 10
        case .grid4: 9
        }
    }

    var title: String {
        switch self {
        case .list: L10n.string("ios.files.layout.list")
        case .grid2: L10n.string("ios.files.layout.grid2")
        case .grid3: L10n.string("ios.files.layout.grid3")
        case .grid4: L10n.string("ios.files.layout.grid4")
        }
    }

    var systemImage: String {
        switch self {
        case .list: "list.bullet"
        case .grid2: "square.grid.2x2"
        case .grid3: "square.grid.3x3"
        case .grid4: "rectangle.grid.3x2"
        }
    }
}

/// 排序字段：按名称、大小、修改时间或类型。
enum MobileFilesSortField: String, Codable, CaseIterable, Identifiable, Equatable, Sendable {
    case name
    case size
    case modifiedTime
    case type

    var id: String { rawValue }

    var title: String {
        switch self {
        case .name: L10n.string("ios.files.sort.name")
        case .size: L10n.string("ios.files.sort.size")
        case .modifiedTime: L10n.string("ios.files.sort.modified")
        case .type: L10n.string("ios.files.sort.type")
        }
    }

    var systemImage: String {
        switch self {
        case .name: "textformat"
        case .size: "internaldrive"
        case .modifiedTime: "clock"
        case .type: "doc.text"
        }
    }

    var apiSortField: FileListSortField {
        switch self {
        case .name, .type: .name
        case .size: .size
        case .modifiedTime: .modifiedTime
        }
    }
}

/// 文件页顶级位置分区。
enum MobileFilesSection: String, CaseIterable, Identifiable, Equatable, Sendable {
    case shares
    case favorites
    case recent
    case remoteMounts
    case shareLinks
    case recycleBins

    var id: String { rawValue }

    var title: String {
        switch self {
        case .shares: L10n.string("ios.files.section.shares")
        case .favorites: L10n.string("ios.files.section.favorites")
        case .recent: L10n.string("ios.files.section.recent")
        case .remoteMounts: L10n.string("ios.files.section.remote")
        case .shareLinks: L10n.string("ios.files.section.share-links")
        case .recycleBins: L10n.string("ios.files.section.recycle")
        }
    }

    var systemImage: String {
        switch self {
        case .shares: "folder"
        case .favorites: "star"
        case .recent: "clock.arrow.circlepath"
        case .remoteMounts: "externaldrive.connected.to.line.below"
        case .shareLinks: "link"
        case .recycleBins: "trash"
        }
    }
}

/// 当前浏览位置。
enum MobileFilesBrowserLocation: Equatable, Sendable {
    case sharesRoot
    case folder(path: String)
    case favoritesList
    case recentList
    case remoteMountsList
    case vfsFolder(profile: FileVFSProfile, path: String)
    case shareLinksList
    case recycleBinsList

    var freshnessKey: String {
        switch self {
        case .sharesRoot: "files./"
        case .folder(let path): "files.\(path)"
        case .favoritesList: "files.favorites"
        case .recentList: "files.recent"
        case .remoteMountsList: "files.remote-mounts"
        case .vfsFolder(let profile, let path): "files.vfs.\(profile.id).\(path)"
        case .shareLinksList: "files.share-links"
        case .recycleBinsList: "files.recycle-bins"
        }
    }

    var activeSection: MobileFilesSection {
        switch self {
        case .sharesRoot, .folder: .shares
        case .favoritesList: .favorites
        case .recentList: .recent
        case .remoteMountsList, .vfsFolder: .remoteMounts
        case .shareLinksList: .shareLinks
        case .recycleBinsList: .recycleBins
        }
    }

    var writableFolderPath: String? {
        switch self {
        case .folder(let path) where path != "/" && !path.split(separator: "/").contains("#recycle"):
            return path
        default:
            return nil
        }
    }

    var currentFolderPath: String? {
        switch self {
        case .folder(let path): return path
        case .vfsFolder(_, let path): return path
        default: return nil
        }
    }
}

/// 最近访问位置条目（按工作区隔离持久化）。
struct MobileFilesRecentLocation: Codable, Identifiable, Equatable, Sendable {
    var id: String { path }
    let name: String
    let path: String
    let visitedAt: Date
}

/// 面包屑节点。
struct MobileFilesBreadcrumb: Identifiable, Equatable, Sendable {
    let id: String
    let title: String
    let path: String
}

/// 多选状态机：长按进入，多选态点击仅切换勾选；切换目录自动清空并退出，避免“已选 0 项”残留。
struct MobileFilesSelectionState: Equatable, Sendable {
    private(set) var isActive = false
    private(set) var selectedPaths: Set<String> = []

    var count: Int { selectedPaths.count }

    mutating func enter(selecting path: String) {
        isActive = true
        selectedPaths.insert(path)
    }

    mutating func toggle(_ path: String) {
        guard isActive else { return }
        if selectedPaths.contains(path) {
            selectedPaths.remove(path)
        } else {
            selectedPaths.insert(path)
        }
    }

    mutating func toggleSelectAll(availablePaths: [String]) {
        guard isActive else { return }
        let allSet = Set(availablePaths)
        if !allSet.isEmpty && allSet.isSubset(of: selectedPaths) {
            selectedPaths.removeAll()
        } else {
            selectedPaths = allSet
        }
    }

    mutating func prune(validPaths: Set<String>) {
        selectedPaths.formIntersection(validPaths)
    }

    /// 导航至另一目录或分区时必须调用：自动退出多选并清空勾选集合。
    mutating func resetForNavigation() {
        isActive = false
        selectedPaths.removeAll()
    }

    mutating func exit() {
        isActive = false
        selectedPaths.removeAll()
    }
}

/// 传输前网络流量分级确认弹窗载荷。
struct MobileFilesTransferPrompt: Identifiable {
    let id = UUID()
    let warning: MobileTransferWarningKind
    let onConfirm: @MainActor () -> Void
    let onCancel: (@MainActor () -> Void)?

    init(
        warning: MobileTransferWarningKind,
        onConfirm: @escaping @MainActor () -> Void,
        onCancel: (@MainActor () -> Void)? = nil
    ) {
        self.warning = warning
        self.onConfirm = onConfirm
        self.onCancel = onCancel
    }
}

/// 复制／移动目标选择器请求。
struct MobileFilesDestinationRequest: Identifiable {
    let id = UUID()
    let operation: FileCopyMoveOperation
    let items: [FileItem]
}

/// 压缩包预览与解压、权限、分享、文本／PDF／媒体预览、文件服务设置与 NAS 后台任务的导航目标。
enum MobileFileSecondaryRoute: Hashable, Identifiable {
    case shareLinks(FileItem)
    case archiveBrowser(FileItem)
    case permissions(FileItem)
    case textEditor(FileItem)
    case pdfPreview(FileItem)
    case officePreview(FileItem)
    case fileStationSettings
    case backgroundTasks

    var id: String {
        switch self {
        case .shareLinks(let item): "share:\(item.id)"
        case .archiveBrowser(let item): "archive:\(item.id)"
        case .permissions(let item): "perm:\(item.id)"
        case .textEditor(let item): "text:\(item.id)"
        case .pdfPreview(let item): "pdf:\(item.id)"
        case .officePreview(let item): "office-preview:\(item.id)"
        case .fileStationSettings: "file-station-settings"
        case .backgroundTasks: "background-tasks"
        }
    }
}

/// 文件路径、归档安全与格式化辅助函数。
enum MobileFilesHelpers {
    static let archiveExtensions: Set<String> = ["zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "xz"]

    static func isArchive(_ item: FileItem) -> Bool {
        guard !item.isDirectory else { return false }
        return archiveExtensions.contains(item.fileExtension?.lowercased() ?? "")
    }

    static func isOfficeDocument(_ item: FileItem) -> Bool {
        OfficeDocumentFormat.supports(item)
    }

    /// 校验压缩包内部提取相对路径，严格拦截路径逃逸（`..`、绝对路径、反斜杠、盘符与控制字符）。
    static func isSafeArchiveExtractPath(_ relativePath: String) -> Bool {
        FileArchiveSelection.safeRelativePath(relativePath)
    }

    static func breadcrumbs(for path: String) -> [MobileFilesBreadcrumb] {
        let components = path.split(separator: "/").map(String.init)
        var result: [MobileFilesBreadcrumb] = []
        var accumulated = ""
        for part in components {
            accumulated += "/\(part)"
            result.append(MobileFilesBreadcrumb(id: accumulated, title: part, path: accumulated))
        }
        return result
    }

    static func vfsBreadcrumbs(profile: FileVFSProfile, path: String) -> [MobileFilesBreadcrumb] {
        let root = profile.uri.hasSuffix("/") ? String(profile.uri.dropLast()) : profile.uri
        var result = [MobileFilesBreadcrumb(id: root, title: profile.alias, path: root)]
        guard path.count > root.count, path.hasPrefix(root + "/") else { return result }
        let suffix = String(path.dropFirst(root.count + 1))
        var accumulated = root
        for part in suffix.split(separator: "/").map(String.init) {
            accumulated += "/\(part)"
            result.append(MobileFilesBreadcrumb(id: accumulated, title: part, path: accumulated))
        }
        return result
    }

    static func parentPath(of path: String) -> String {
        let components = path.split(separator: "/").map(String.init)
        guard components.count > 1 else { return "/" }
        return "/" + components.dropLast().joined(separator: "/")
    }

    static func iconName(for item: FileItem) -> String {
        if item.isDirectory {
            if item.isRecyclePath { return "trash.fill" }
            if let mount = item.mountPointType, mount != "normal", mount != "shared_folder" {
                return "externaldrive.fill"
            }
            return "folder.fill"
        }
        if isArchive(item) { return "doc.zipper" }
        if isOfficeDocument(item) { return "doc.richtext.fill" }
        switch PreviewKind.classify(item) {
        case .image: return "photo.fill"
        case .video: return "film.fill"
        case .audio: return "music.note"
        case .pdf: return "doc.text.fill"
        case .text: return "doc.plaintext.fill"
        case .unsupported: return "doc.fill"
        }
    }

    static func formatBytes(_ bytes: Int64?) -> String {
        guard let bytes, bytes >= 0 else { return "" }
        let formatter = ByteCountFormatter()
        formatter.countStyle = .file
        return formatter.string(fromByteCount: bytes)
    }

    static func formatDate(_ date: Date?) -> String {
        guard let date else { return "" }
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .short
        formatter.timeStyle = .short
        return formatter.string(from: date)
    }

    static func sortedItems(
        _ items: [FileItem],
        field: MobileFilesSortField,
        direction: FileListSortDirection
    ) -> [FileItem] {
        guard field == .type else { return items }
        return items.sorted { lhs, rhs in
            if lhs.isDirectory != rhs.isDirectory { return lhs.isDirectory }
            let leftExt = lhs.fileExtension?.lowercased() ?? ""
            let rightExt = rhs.fileExtension?.lowercased() ?? ""
            let order = leftExt.localizedStandardCompare(rightExt)
            if order != .orderedSame {
                return direction == .ascending ? (order == .orderedAscending) : (order == .orderedDescending)
            }
            let nameOrder = lhs.name.localizedStandardCompare(rhs.name)
            return direction == .ascending ? (nameOrder == .orderedAscending) : (nameOrder == .orderedDescending)
        }
    }
}
