import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import ImageIO
import Observation
import UIKit

/// 文件页工作区级状态管理：
/// - 每次请求实时读取 `context.files`，避免路线热切换后持有过期仓库。
/// - 遵守 45 秒保鲜窗口（`context.freshnessAction`）：窗口内 0ms 复用内存，过期时保持旧列表后台静默刷新。
/// - 导航至另一目录或分区时自动退出多选态。
@MainActor
@Observable
final class MobileFilesModel {
    private static let layoutDefaultsKey = "lanstash.mobile.files.layout.v1"
    private static let pageSize = 200
    private static let maxThumbnails = 200
    private static let maxRecentLocations = 12
    private static let maxLocalThumbnailFallbackBytes: Int64 = 12 * 1_024 * 1_024
    private static let maxConcurrentLocalThumbnailFallbacks = 3

    let context: MobileWorkspaceContext

    private(set) var location: MobileFilesBrowserLocation = .sharesRoot
    private(set) var items: [FileItem] = []
    private(set) var hasMore = false
    private(set) var isLoading = false
    private(set) var isRefreshing = false
    private(set) var isLoadingMore = false
    private(set) var errorMessage: String?

    var layout: MobileFilesLayout {
        didSet { defaults.set(layout.rawValue, forKey: Self.layoutDefaultsKey) }
    }
    var sortField: MobileFilesSortField = .name
    var sortDirection: FileListSortDirection = .ascending

    // 按需展开的搜索栏
    var isSearchExpanded = false
    var searchText = ""
    var searchContents = false
    private(set) var isSearching = false
    private(set) var searchResults: [FileItem] = []
    private(set) var searchError: String?
    private(set) var searchIndexIncomplete = false
    private(set) var hasExecutedSearch = false

    // 收藏、最近位置、远程挂载、全局分享链接、回收站
    private(set) var favorites: [FavoriteLocation] = []
    private(set) var recentLocations: [MobileFilesRecentLocation] = []
    private(set) var remoteVirtualFolders: [FileVirtualFolder] = []
    private(set) var remoteMountConnections: [RemoteMountConnection] = []
    private(set) var vfsProfiles: [FileVFSProfile] = []
    private(set) var shareLinks: [FileShareLink] = []
    private(set) var recycleLocations: [FileRecycleLocation] = []
    private(set) var busyVFSProfileID: String?
    private(set) var busyUnmountPoint: String?

    // 多选与流量提醒
    var selection = MobileFilesSelectionState()
    var transferPrompt: MobileFilesTransferPrompt?

    // 内存缩略图缓存
    private(set) var thumbnails: [String: UIImage] = [:]

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private var folderCache: [String: [FileItem]] = [:]
    @ObservationIgnored private var loadTask: Task<Void, Never>?
    @ObservationIgnored private var searchTask: Task<Void, Never>?
    @ObservationIgnored private var thumbnailTasks: [String: Task<Void, Never>] = [:]
    @ObservationIgnored private var failedThumbnailPaths: Set<String> = []
    @ObservationIgnored private var activeLocalThumbnailFallbackCount = 0
    @ObservationIgnored private var localThumbnailFallbackWaiters: [CheckedContinuation<Void, Never>] = []
    @ObservationIgnored private var lastConnectionRevision = 0
    @ObservationIgnored private var nextOffset = 0
    @ObservationIgnored private var loadGeneration = 0

    /// 每次访问均实时读取，确保路线热切换后使用最新仓库。
    var repository: DsmFileRepository { context.files }

    init(context: MobileWorkspaceContext, defaults: UserDefaults = .standard) {
        self.context = context
        self.defaults = defaults
        self.layout = defaults.string(forKey: Self.layoutDefaultsKey)
            .flatMap(MobileFilesLayout.init(rawValue:)) ?? .list
        self.lastConnectionRevision = context.connectionRevision
        self.recentLocations = Self.loadRecentLocations(for: context.id, defaults: defaults)
    }

    var selectedItems: [FileItem] {
        displayedItems.filter { selection.selectedPaths.contains($0.path) }
    }

    var displayedItems: [FileItem] {
        let base = (isSearchExpanded && hasExecutedSearch) ? searchResults : items
        return MobileFilesHelpers.sortedItems(base, field: sortField, direction: sortDirection)
    }

    var isShowingSearchResults: Bool {
        isSearchExpanded && hasExecutedSearch
    }

    var isInsideRecycleBin: Bool {
        if case .folder(let path) = location {
            return path.split(separator: "/").contains("#recycle")
        }
        return false
    }

    func isFavorited(_ path: String) -> Bool {
        favorites.contains { $0.path == path }
    }

    // MARK: - 生命周期与 45s 保鲜

    func onAppear() {
        context.tasks.attachFromWorkspace(context)
        if lastConnectionRevision != context.connectionRevision {
            lastConnectionRevision = context.connectionRevision
            failedThumbnailPaths.removeAll()
        }
        loadCurrentLocation(forceReload: false)
    }

    func pullToRefresh() async {
        await performLoad(for: location, forceReload: true, backgroundSilent: false)
    }

    // MARK: - 导航与分区切换

    func selectSection(_ section: MobileFilesSection) {
        selection.resetForNavigation()
        collapseSearch()
        switch section {
        case .shares:
            navigate(to: .sharesRoot)
        case .favorites:
            navigate(to: .favoritesList)
        case .recent:
            recentLocations = Self.loadRecentLocations(for: context.id, defaults: defaults)
            navigate(to: .recentList)
        case .remoteMounts:
            navigate(to: .remoteMountsList)
        case .shareLinks:
            navigate(to: .shareLinksList)
        case .recycleBins:
            navigate(to: .recycleBinsList)
        }
    }

    func openFolder(_ path: String, name: String? = nil) {
        guard !selection.isActive else { return }
        selection.resetForNavigation()
        collapseSearch()
        if path == "/" {
            navigate(to: .sharesRoot)
            return
        }
        let folderName = name ?? (path as NSString).lastPathComponent
        recordRecentLocation(name: folderName, path: path)
        navigate(to: .folder(path: path))
    }

    func openVFSProfile(_ profile: FileVFSProfile) {
        guard profile.state == .connected else {
            context.toasts.show(L10n.string("ios.files.remote.disconnected"), kind: .info)
            return
        }
        selection.resetForNavigation()
        collapseSearch()
        navigate(to: .vfsFolder(profile: profile, path: profile.uri))
    }

    func openVFSFolder(_ path: String) {
        guard case .vfsFolder(let profile, _) = location else { return }
        selection.resetForNavigation()
        navigate(to: .vfsFolder(profile: profile, path: path))
    }

    func navigateUp() {
        selection.resetForNavigation()
        switch location {
        case .folder(let path):
            let parent = MobileFilesHelpers.parentPath(of: path)
            navigate(to: parent == "/" ? .sharesRoot : .folder(path: parent))
        case .vfsFolder(let profile, let path):
            let root = profile.uri.hasSuffix("/") ? String(profile.uri.dropLast()) : profile.uri
            if path == root {
                navigate(to: .remoteMountsList)
            } else {
                let parent = (path as NSString).deletingLastPathComponent
                navigate(to: .vfsFolder(profile: profile, path: parent.count < root.count ? root : parent))
            }
        default:
            navigate(to: .sharesRoot)
        }
    }

    func navigate(to next: MobileFilesBrowserLocation) {
        selection.resetForNavigation()
        location = next
        loadCurrentLocation(forceReload: false)
    }

    func setSort(field: MobileFilesSortField) {
        if sortField == field {
            sortDirection = sortDirection == .ascending ? .descending : .ascending
        } else {
            sortField = field
            sortDirection = .ascending
        }
        if field != .type {
            loadCurrentLocation(forceReload: true)
        }
    }

    func setSortDirection(_ direction: FileListSortDirection) {
        guard sortDirection != direction else { return }
        sortDirection = direction
        if sortField != .type {
            loadCurrentLocation(forceReload: true)
        }
    }

    // MARK: - 加载与分页

    func loadCurrentLocation(forceReload: Bool) {
        let target = location
        let key = target.freshnessKey

        if !forceReload {
            let action = context.freshnessAction(for: key)
            switch action {
            case .reuse:
                if restoreCachedItemsIfAvailable(for: target) {
                    errorMessage = nil
                    isLoading = false
                    return
                }
            case .refreshInBackground:
                if restoreCachedItemsIfAvailable(for: target) {
                    errorMessage = nil
                    isLoading = false
                    startLoadTask(for: target, forceReload: true, backgroundSilent: true)
                    return
                }
            case .load:
                break
            }
        }
        startLoadTask(for: target, forceReload: forceReload, backgroundSilent: false)
    }

    func loadMoreIfNeeded(currentItem: FileItem) {
        guard !isShowingSearchResults, hasMore, !isLoadingMore, !isLoading,
              items.last?.id == currentItem.id else { return }
        let target = location
        let offset = nextOffset
        let options = FileListOptions(sortField: sortField.apiSortField, sortDirection: sortDirection)
        isLoadingMore = true
        Task { [weak self] in
            guard let self else { return }
            defer { self.isLoadingMore = false }
            do {
                let page: FilePage
                switch target {
                case .sharesRoot:
                    page = try await repository.listShares(offset: offset, limit: Self.pageSize, options: options)
                case .folder(let path):
                    page = try await repository.listFolder(path: path, offset: offset, limit: Self.pageSize, options: options)
                case .vfsFolder(let profile, let path):
                    page = try await repository.listFileVFSFolder(profile, path: path, offset: offset, limit: Self.pageSize)
                default:
                    return
                }
                guard self.location == target else { return }
                let existingIDs = Set(self.items.map(\.id))
                let fresh = page.items.filter { !existingIDs.contains($0.id) }
                self.items.append(contentsOf: fresh)
                self.folderCache[target.freshnessKey] = self.items
                self.nextOffset = page.offset + page.items.count
                self.hasMore = page.hasMore && !page.items.isEmpty
            } catch {
                self.context.toasts.show(Self.userMessage(for: error), kind: .error)
            }
        }
    }

    private func startLoadTask(for target: MobileFilesBrowserLocation, forceReload: Bool, backgroundSilent: Bool) {
        loadTask?.cancel()
        loadTask = Task { [weak self] in
            await self?.performLoad(for: target, forceReload: forceReload, backgroundSilent: backgroundSilent)
        }
    }

    private func performLoad(for target: MobileFilesBrowserLocation, forceReload: Bool, backgroundSilent: Bool) async {
        loadGeneration += 1
        let generation = loadGeneration
        if backgroundSilent {
            isRefreshing = true
        } else {
            isLoading = true
            errorMessage = nil
        }
        defer {
            if generation == loadGeneration {
                isLoading = false
                isRefreshing = false
            }
        }
        let options = FileListOptions(sortField: sortField.apiSortField, sortDirection: sortDirection)
        do {
            switch target {
            case .sharesRoot:
                let page = try await repository.listShares(offset: 0, limit: Self.pageSize, options: options)
                guard generation == loadGeneration, !Task.isCancelled else { return }
                items = page.items
                nextOffset = page.offset + page.items.count
                hasMore = page.hasMore
                folderCache[target.freshnessKey] = page.items
                if favorites.isEmpty {
                    favorites = (try? await repository.listFavorites()) ?? favorites
                }
            case .folder(let path):
                let page = try await repository.listFolder(path: path, offset: 0, limit: Self.pageSize, options: options)
                guard generation == loadGeneration, !Task.isCancelled else { return }
                items = page.items
                nextOffset = page.offset + page.items.count
                hasMore = page.hasMore
                folderCache[target.freshnessKey] = page.items
            case .favoritesList:
                let list = try await repository.listFavorites()
                guard generation == loadGeneration, !Task.isCancelled else { return }
                favorites = list
                hasMore = false
            case .recentList:
                recentLocations = Self.loadRecentLocations(for: context.id, defaults: defaults)
                hasMore = false
            case .remoteMountsList:
                let repo = repository
                async let virtualTask = try? repo.listVirtualFolders(offset: 0, limit: 200)
                async let inventoryTask = try? repo.remoteMountInventory()
                async let vfsTask = try? repo.listFileVFSProfiles()
                let virtualPage = await virtualTask
                let inventory = await inventoryTask
                let profiles = await vfsTask
                guard generation == loadGeneration, !Task.isCancelled else { return }
                remoteVirtualFolders = virtualPage?.folders ?? []
                remoteMountConnections = inventory?.connections ?? []
                vfsProfiles = profiles ?? []
                hasMore = false
            case .vfsFolder(let profile, let path):
                let page = try await repository.listFileVFSFolder(profile, path: path, offset: 0, limit: Self.pageSize)
                guard generation == loadGeneration, !Task.isCancelled else { return }
                items = page.items
                nextOffset = page.offset + page.items.count
                hasMore = page.hasMore
                folderCache[target.freshnessKey] = page.items
            case .shareLinksList:
                let links = try await repository.listShareLinks()
                guard generation == loadGeneration, !Task.isCancelled else { return }
                shareLinks = links
                hasMore = false
            case .recycleBinsList:
                let result = try await repository.discoverRecycleLocations()
                guard generation == loadGeneration, !Task.isCancelled else { return }
                recycleLocations = result.locations
                hasMore = false
            }
            context.markFresh(target.freshnessKey)
            errorMessage = nil
        } catch is CancellationError {
            return
        } catch {
            guard generation == loadGeneration else { return }
            if backgroundSilent {
                context.toasts.show(Self.userMessage(for: error), kind: .error)
            } else {
                errorMessage = Self.userMessage(for: error)
            }
        }
    }

    private func restoreCachedItemsIfAvailable(for target: MobileFilesBrowserLocation) -> Bool {
        switch target {
        case .sharesRoot, .folder, .vfsFolder:
            guard let cached = folderCache[target.freshnessKey] else { return false }
            items = cached
            nextOffset = cached.count
            return true
        case .favoritesList:
            return !favorites.isEmpty
        case .recentList:
            return true
        case .remoteMountsList:
            return !remoteVirtualFolders.isEmpty || !remoteMountConnections.isEmpty || !vfsProfiles.isEmpty
        case .shareLinksList:
            return !shareLinks.isEmpty
        case .recycleBinsList:
            return !recycleLocations.isEmpty
        }
    }

    // MARK: - 搜索

    func toggleSearch() {
        if isSearchExpanded {
            collapseSearch()
        } else {
            selection.exit()
            isSearchExpanded = true
        }
    }

    func collapseSearch() {
        searchTask?.cancel()
        searchTask = nil
        isSearchExpanded = false
        searchText = ""
        searchResults = []
        searchError = nil
        searchIndexIncomplete = false
        hasExecutedSearch = false
        isSearching = false
    }

    func runSearch() {
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else {
            searchResults = []
            hasExecutedSearch = false
            searchError = nil
            return
        }
        searchTask?.cancel()
        isSearching = true
        searchError = nil
        searchIndexIncomplete = false
        let currentLocation = location
        let includeContents = searchContents
        searchTask = Task { [weak self] in
            guard let self else { return }
            defer { self.isSearching = false }
            do {
                let folders: [String]
                switch currentLocation {
                case .folder(let path):
                    folders = [path]
                default:
                    if let cached = folderCache["files./"] {
                        folders = cached.map(\.path)
                    } else {
                        folders = try await repository.listShares(offset: 0, limit: 200).items.map(\.path)
                    }
                }
                guard !folders.isEmpty else {
                    self.searchResults = []
                    self.hasExecutedSearch = true
                    return
                }
                let request = FileSearchRequest(
                    folders: folders,
                    recursive: true,
                    name: query,
                    searchesContents: includeContents
                )
                let report = try await repository.searchWithReport(request)
                guard !Task.isCancelled else { return }
                self.searchResults = report.items
                self.searchIndexIncomplete = report.indexCoverage == .incomplete
                self.hasExecutedSearch = true
            } catch is CancellationError {
                return
            } catch {
                self.searchError = Self.userMessage(for: error)
                self.hasExecutedSearch = true
            }
        }
    }

    // MARK: - 缩略图加载

    func loadThumbnailIfNeeded(for item: FileItem) {
        let kind = PreviewKind.classify(item)
        guard !item.isDirectory,
              kind == .image || kind == .video,
              thumbnails[item.path] == nil,
              !failedThumbnailPaths.contains(item.path),
              thumbnailTasks[item.path] == nil else { return }
        let path = item.path
        let repo = repository
        thumbnailTasks[path] = Task { [weak self] in
            defer { self?.thumbnailTasks[path] = nil }
            if let data = try? await repo.getThumbnail(path: path, size: .medium),
               !Task.isCancelled,
               let image = UIImage(data: data) {
                self?.storeThumbnail(image, for: path)
                return
            }
            guard !Task.isCancelled, let self else { return }
            if kind == .image,
               let fallback = await self.loadLocalImageThumbnailFallback(for: item, using: repo) {
                self.storeThumbnail(fallback, for: path)
                return
            }
            if !Task.isCancelled {
                self.failedThumbnailPaths.insert(path)
            }
        }
    }

    private func storeThumbnail(_ image: UIImage, for path: String) {
        if thumbnails.count >= Self.maxThumbnails {
            thumbnails.removeAll(keepingCapacity: true)
        }
        thumbnails[path] = image
    }

    /// 当 DSM 服务端未为特定图片（如 JFIF / HEIC）生成缩略图时，对受限体积图片降采样生成本地缩略图。
    private func loadLocalImageThumbnailFallback(for item: FileItem, using repo: DsmFileRepository) async -> UIImage? {
        if let sizeBytes = item.sizeBytes, sizeBytes <= 0 || sizeBytes > Self.maxLocalThumbnailFallbackBytes {
            return nil
        }
        guard await acquireLocalThumbnailFallbackSlot() else { return nil }
        defer { releaseLocalThumbnailFallbackSlot() }
        guard !Task.isCancelled else { return nil }

        let tempURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashThumb-\(UUID().uuidString)-\(item.name)")
        defer { try? FileManager.default.removeItem(at: tempURL) }
        do {
            try await repo.download(remotePath: item.path, to: tempURL, expectedSize: item.sizeBytes) { _, _ in }
            guard !Task.isCancelled else { return nil }
            let fileSize = (try? FileManager.default.attributesOfItem(atPath: tempURL.path)[.size] as? NSNumber)?.int64Value ?? 0
            guard fileSize > 0, fileSize <= Self.maxLocalThumbnailFallbackBytes else { return nil }
            return await Task.detached(priority: .utility) {
                Self.decodeDownsampledImage(at: tempURL, maxPixelSize: 320)
            }.value
        } catch {
            await repo.removePartialDownload(to: tempURL)
            return nil
        }
    }

    private func acquireLocalThumbnailFallbackSlot() async -> Bool {
        while activeLocalThumbnailFallbackCount >= Self.maxConcurrentLocalThumbnailFallbacks {
            if Task.isCancelled { return false }
            await withCheckedContinuation { continuation in
                localThumbnailFallbackWaiters.append(continuation)
            }
        }
        guard !Task.isCancelled else { return false }
        activeLocalThumbnailFallbackCount += 1
        return true
    }

    private func releaseLocalThumbnailFallbackSlot() {
        if activeLocalThumbnailFallbackCount > 0 {
            activeLocalThumbnailFallbackCount -= 1
        }
        let waiters = localThumbnailFallbackWaiters
        localThumbnailFallbackWaiters.removeAll()
        waiters.forEach { $0.resume() }
    }

    private nonisolated static func decodeDownsampledImage(at url: URL, maxPixelSize: Int) -> UIImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: maxPixelSize,
        ]
        guard let cgImage = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else {
            return nil
        }
        return UIImage(cgImage: cgImage)
    }

    // MARK: - 文件管理操作

    func createFolder(name: String) async -> Bool {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let parent = location.writableFolderPath else { return false }
        do {
            let outcome = try await repository.createFolderResult(parentPath: parent, name: trimmed)
            if outcome.result.status == .confirmedSuccess {
                context.invalidateFreshness(location.freshnessKey)
                await performLoad(for: location, forceReload: true, backgroundSilent: true)
                context.toasts.show(L10n.string("ios.files.toast.folder-created", trimmed))
                return true
            }
            context.toasts.show(L10n.string("ios.files.error.create-folder"), kind: .error)
            return false
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
            return false
        }
    }

    func rename(item: FileItem, newName: String) async -> Bool {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed != item.name else { return false }
        do {
            let outcome = try await repository.renameResult(path: item.path, newName: trimmed)
            if outcome.result.status == .confirmedSuccess {
                context.invalidateFreshness(location.freshnessKey)
                await performLoad(for: location, forceReload: true, backgroundSilent: true)
                context.toasts.show(L10n.string("ios.files.toast.renamed", trimmed))
                return true
            }
            context.toasts.show(L10n.string("ios.files.error.rename"), kind: .error)
            return false
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
            return false
        }
    }

    func delete(items targets: [FileItem]) async {
        guard !targets.isEmpty else { return }
        do {
            let result = try await repository.deleteResult(paths: targets.map(\.path)) { _, _ in }
            selection.exit()
            context.invalidateFreshness(location.freshnessKey)
            await performLoad(for: location, forceReload: true, backgroundSilent: true)
            if result.status == .confirmedSuccess {
                let message = targets.count == 1
                    ? L10n.string("ios.files.toast.deleted-one", targets[0].name)
                    : L10n.string("ios.files.toast.deleted-many", targets.count)
                context.toasts.show(message)
            } else {
                context.toasts.show(L10n.string("ios.files.error.delete"), kind: .error)
            }
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func restoreFromRecycle(item: FileItem) async {
        do {
            let request = FileRestoreFromRecycleRequest(profileID: context.id, item: item)
            let outcome = try await repository.restoreFromRecycleResult(request) { _, _ in }
            context.invalidateFreshness(location.freshnessKey)
            await performLoad(for: location, forceReload: true, backgroundSilent: true)
            if outcome.result.status == .confirmedSuccess {
                context.toasts.show(L10n.string("ios.files.toast.restored", item.name))
            } else {
                context.toasts.show(L10n.string("ios.files.error.restore"), kind: .error)
            }
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func toggleFavorite(item: FileItem) async {
        guard item.isDirectory else { return }
        do {
            if isFavorited(item.path) {
                try await repository.removeFavorite(path: item.path)
                favorites.removeAll { $0.path == item.path }
                context.toasts.show(L10n.string("ios.files.toast.unfavorited", item.name), kind: .info)
            } else {
                let result = try await repository.addFavoriteResult(path: item.path, name: item.name)
                if result.status == .confirmedSuccess {
                    favorites = (try? await repository.listFavorites()) ?? favorites
                    context.toasts.show(L10n.string("ios.files.toast.favorited", item.name))
                } else {
                    context.toasts.show(L10n.string("ios.files.error.favorite"), kind: .error)
                }
            }
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func removeFavorite(_ favorite: FavoriteLocation) async {
        do {
            try await repository.removeFavorite(path: favorite.path)
            favorites.removeAll { $0.path == favorite.path }
            context.invalidateFreshness(MobileFilesBrowserLocation.favoritesList.freshnessKey)
            context.toasts.show(L10n.string("ios.files.toast.unfavorited", favorite.name), kind: .info)
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func connectVFSProfile(_ profile: FileVFSProfile) async {
        guard busyVFSProfileID == nil, profile.state == .disconnected else { return }
        busyVFSProfileID = profile.id
        defer { busyVFSProfileID = nil }
        do {
            let result = try await repository.changeFileVFS(.connect(profile), password: nil, confirmed: true)
            context.invalidateFreshness(MobileFilesBrowserLocation.remoteMountsList.freshnessKey)
            await performLoad(for: .remoteMountsList, forceReload: true, backgroundSilent: true)
            if result.status == .confirmedSuccess {
                context.toasts.show(L10n.string("ios.files.remote.toast.connected", profile.alias))
            } else {
                context.toasts.show(L10n.string("ios.files.remote.error.connect"), kind: .error)
            }
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func disconnectVFSProfile(_ profile: FileVFSProfile) async {
        guard busyVFSProfileID == nil, profile.state == .connected else { return }
        busyVFSProfileID = profile.id
        defer { busyVFSProfileID = nil }
        do {
            let result = try await repository.changeFileVFS(.disconnect(profile), password: nil, confirmed: true)
            context.invalidateFreshness(MobileFilesBrowserLocation.remoteMountsList.freshnessKey)
            await performLoad(for: .remoteMountsList, forceReload: true, backgroundSilent: true)
            if result.status == .confirmedSuccess {
                context.toasts.show(L10n.string("ios.files.remote.toast.disconnected", profile.alias), kind: .info)
            } else {
                context.toasts.show(L10n.string("ios.files.remote.error.disconnect"), kind: .error)
            }
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func unmountRemoteMount(_ connection: RemoteMountConnection) async {
        guard busyUnmountPoint == nil else { return }
        busyUnmountPoint = connection.mountPoint
        defer { busyUnmountPoint = nil }
        do {
            try await repository.removeRemoteMount(expectedConnection: connection)
            context.invalidateFreshness(MobileFilesBrowserLocation.remoteMountsList.freshnessKey)
            await performLoad(for: .remoteMountsList, forceReload: true, backgroundSilent: true)
            context.toasts.show(L10n.string("ios.files.remote.toast.unmounted", connection.mountPoint), kind: .info)
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    func editShareLink(
        _ link: FileShareLink,
        password: FileShareLinkPasswordChange,
        expiresOn: FileShareLinkCalendarDate?
    ) async -> Bool {
        do {
            let request = try FileShareLinkEditRequest(
                baseline: link,
                password: password,
                availableOn: nil,
                expiresOn: expiresOn,
                keepsAvailableDate: true,
                keepsExpirationDate: false
            )
            let outcome = try await repository.editShareLink(request)
            if outcome.result.status == .confirmedSuccess {
                context.invalidateFreshness(MobileFilesBrowserLocation.shareLinksList.freshnessKey)
                await performLoad(for: .shareLinksList, forceReload: true, backgroundSilent: true)
                context.toasts.show(L10n.string("ios.files.share.toast.updated"))
                return true
            }
            context.toasts.show(L10n.string("ios.files.share.error.update"), kind: .error)
            return false
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
            return false
        }
    }

    func deleteShareLink(_ link: FileShareLink) async -> Bool {
        do {
            let result = try await repository.deleteShareLinkResult(link)
            if result.status == .confirmedSuccess {
                shareLinks.removeAll { $0.id == link.id }
                context.invalidateFreshness(MobileFilesBrowserLocation.shareLinksList.freshnessKey)
                context.toasts.show(L10n.string("ios.files.share.toast.cancelled"))
                return true
            }
            context.toasts.show(L10n.string("ios.files.share.error.cancel"), kind: .error)
            return false
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
            return false
        }
    }

    func compress(items targets: [FileItem], archiveName: String, password: String?) async -> Bool {
        guard !targets.isEmpty, let parent = location.writableFolderPath else { return false }
        let cleaned = archiveName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleaned.isEmpty else { return false }
        let finalName = cleaned.lowercased().hasSuffix(".zip") ? cleaned : "\(cleaned).zip"
        let destFile = "\(parent)/\(finalName)"
        do {
            try await repository.compress(
                paths: targets.map(\.path),
                destinationFilePath: destFile,
                format: .zip,
                level: .moderate,
                password: password?.isEmpty == true ? nil : password
            ) { _, _ in }
            selection.exit()
            context.invalidateFreshness(location.freshnessKey)
            await performLoad(for: location, forceReload: true, backgroundSilent: true)
            context.toasts.show(L10n.string("ios.files.toast.compressed", finalName))
            return true
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
            return false
        }
    }

    // MARK: - 统一复制／移动（同 NAS + 跨 NAS）

    func performCopyOrMove(
        items targets: [FileItem],
        operation: FileCopyMoveOperation,
        targetProfileID: UUID,
        targetProfileName: String,
        destinationFolder: String
    ) {
        guard !targets.isEmpty else { return }
        if targetProfileID == context.id {
            Task { [weak self] in
                await self?.performSameNasCopyOrMove(
                    items: targets,
                    operation: operation,
                    destinationFolder: destinationFolder
                )
            }
        } else {
            let filesOnly = targets.filter { !$0.isDirectory }
            guard !filesOnly.isEmpty else {
                context.toasts.show(L10n.string("ios.files.error.cross-nas-files-only"), kind: .info)
                return
            }
            let totalBytes = filesOnly.reduce(Int64(0)) { $0 + max(0, $1.sizeBytes ?? 0) }
            let kind: MobileTransferKind = operation == .move ? .crossNasMove : .crossNasCopy
            guardTransfer(isCrossNas: true, estimatedBytes: totalBytes) { [weak self] confirmedCellular in
                guard let self else { return }
                for item in filesOnly {
                    self.context.tasks.enqueueCrossNasTransfer(
                        kind: kind,
                        sourceProfileID: self.context.id,
                        sourceProfileName: self.context.profile.displayName,
                        sourcePath: item.path,
                        fileName: item.name,
                        expectedSize: item.sizeBytes ?? 0,
                        targetProfileID: targetProfileID,
                        targetProfileName: targetProfileName,
                        targetFolderPath: destinationFolder,
                        bypassInitialCellularPause: confirmedCellular
                    )
                }
                self.selection.exit()
                self.context.toasts.show(L10n.string("ios.files.toast.added-to-tasks", filesOnly.count))
            }
        }
    }

    private func performSameNasCopyOrMove(
        items targets: [FileItem],
        operation: FileCopyMoveOperation,
        destinationFolder: String
    ) async {
        do {
            if targets.count == 1 {
                let request = FileCopyMoveRequest(
                    profileID: context.id,
                    operation: operation,
                    source: targets[0],
                    destinationFolderPath: destinationFolder,
                    overwrite: false
                )
                let outcome = try await repository.copyMoveResult(request) { _, _ in }
                guard outcome.result.status == .confirmedSuccess else {
                    context.toasts.show(L10n.string("ios.files.error.copy-move"), kind: .error)
                    return
                }
            } else {
                let paths = targets.map(\.path)
                if operation == .move {
                    try await repository.move(paths: paths, to: destinationFolder, overwrite: false) { _, _ in }
                } else {
                    try await repository.copy(paths: paths, to: destinationFolder, overwrite: false) { _, _ in }
                }
            }
            selection.exit()
            context.invalidateFreshness(location.freshnessKey)
            context.invalidateFreshness("files.\(destinationFolder)")
            await performLoad(for: location, forceReload: true, backgroundSilent: true)
            let key = operation == .move ? "ios.files.toast.moved" : "ios.files.toast.copied"
            context.toasts.show(L10n.string(key, targets.count))
        } catch {
            context.toasts.show(Self.userMessage(for: error), kind: .error)
        }
    }

    // MARK: - 下载与上传（均走流量保护分级与统一任务中心）

    enum DownloadPlan: Equatable {
        case empty
        case singleFile(FileItem)
        case archive(remotePaths: [String], archiveFileName: String, estimatedBytes: Int64, itemCount: Int)
    }

    static func downloadPlan(for targets: [FileItem]) -> DownloadPlan {
        let eligible = targets.filter { item in
            let path = item.path.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !path.isEmpty, path != "/" else { return false }
            if item.isDirectory && item.isRecyclePath { return false }
            return true
        }
        guard !eligible.isEmpty else { return .empty }
        if eligible.count == 1, let item = eligible.first {
            if !item.isDirectory {
                return .singleFile(item)
            }
            return .archive(
                remotePaths: [item.path],
                archiveFileName: "\(item.name).zip",
                estimatedBytes: 0,
                itemCount: 1
            )
        }
        let hasDirectory = eligible.contains(where: \.isDirectory)
        let estimatedBytes: Int64 = hasDirectory
            ? 0
            : eligible.reduce(Int64(0)) { $0 + max(0, $1.sizeBytes ?? 0) }
        let archiveName = L10n.string("ios.files.download.batch-archive-name", eligible.count)
        return .archive(
            remotePaths: eligible.map(\.path),
            archiveFileName: archiveName,
            estimatedBytes: estimatedBytes,
            itemCount: eligible.count
        )
    }

    func enqueueDownloads(for targets: [FileItem]) {
        switch Self.downloadPlan(for: targets) {
        case .empty:
            context.toasts.show(L10n.string("ios.files.error.download-unavailable"), kind: .info)
        case .singleFile(let item):
            let totalBytes = max(0, item.sizeBytes ?? 0)
            guardTransfer(isCrossNas: false, estimatedBytes: totalBytes) { [weak self] confirmedCellular in
                guard let self else { return }
                self.context.tasks.enqueueDownload(
                    profileID: self.context.id,
                    profileName: self.context.profile.displayName,
                    remotePath: item.path,
                    fileName: item.name,
                    expectedSize: totalBytes,
                    bypassInitialCellularPause: confirmedCellular
                )
                self.selection.exit()
                self.context.toasts.show(L10n.string("ios.files.toast.added-to-tasks", 1))
            }
        case .archive(let remotePaths, let archiveFileName, let estimatedBytes, let itemCount):
            guardTransfer(isCrossNas: false, estimatedBytes: estimatedBytes) { [weak self] confirmedCellular in
                guard let self else { return }
                let task = self.context.tasks.enqueueArchiveDownload(
                    profileID: self.context.id,
                    profileName: self.context.profile.displayName,
                    remotePaths: remotePaths,
                    archiveFileName: archiveFileName,
                    bypassInitialCellularPause: confirmedCellular
                )
                self.selection.exit()
                let toastMessage = itemCount == 1
                    ? L10n.string("ios.files.toast.archive-folder-download-added", task.fileName)
                    : L10n.string("ios.files.toast.archive-batch-download-added", itemCount)
                self.context.toasts.show(toastMessage)
            }
        }
    }

    func enqueueUploads(from urls: [URL]) {
        guard let targetFolder = location.writableFolderPath, !urls.isEmpty else {
            context.toasts.show(L10n.string("ios.files.error.open-folder-to-upload"), kind: .info)
            return
        }
        var prepared: [(url: URL, name: String, size: Int64)] = []
        let tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashPick-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)

        for url in urls {
            let scoped = url.startAccessingSecurityScopedResource()
            defer { if scoped { url.stopAccessingSecurityScopedResource() } }
            let staged = tempRoot.appendingPathComponent(url.lastPathComponent)
            if (try? FileManager.default.copyItem(at: url, to: staged)) != nil {
                let size = Int64((try? staged.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
                prepared.append((staged, url.lastPathComponent, size))
            }
        }
        guard !prepared.isEmpty else {
            try? FileManager.default.removeItem(at: tempRoot)
            context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            return
        }
        let totalBytes = prepared.reduce(Int64(0)) { $0 + $1.size }
        guardTransfer(
            isCrossNas: false,
            estimatedBytes: totalBytes,
            onCancel: { try? FileManager.default.removeItem(at: tempRoot) }
        ) { [weak self] confirmedCellular in
            guard let self else {
                try? FileManager.default.removeItem(at: tempRoot)
                return
            }
            var added = 0
            for file in prepared {
                if (try? self.context.tasks.enqueueUpload(
                    profileID: self.context.id,
                    profileName: self.context.profile.displayName,
                    sourceFileURL: file.url,
                    targetFolderPath: targetFolder,
                    fileName: file.name,
                    bypassInitialCellularPause: confirmedCellular
                )) != nil {
                    added += 1
                }
            }
            try? FileManager.default.removeItem(at: tempRoot)
            if added > 0 {
                self.context.toasts.show(L10n.string("ios.files.toast.added-to-tasks", added))
            } else {
                self.context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            }
        }
    }

    func enqueueUploadData(_ data: Data, fileName: String) {
        guard let targetFolder = location.writableFolderPath else {
            context.toasts.show(L10n.string("ios.files.error.open-folder-to-upload"), kind: .info)
            return
        }
        let tempURL = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString)-\(fileName)")
        do {
            try data.write(to: tempURL, options: .atomic)
        } catch {
            context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            return
        }
        guardTransfer(
            isCrossNas: false,
            estimatedBytes: Int64(data.count),
            onCancel: { try? FileManager.default.removeItem(at: tempURL) }
        ) { [weak self] confirmedCellular in
            defer { try? FileManager.default.removeItem(at: tempURL) }
            guard let self else { return }
            do {
                _ = try self.context.tasks.enqueueUpload(
                    profileID: self.context.id,
                    profileName: self.context.profile.displayName,
                    sourceFileURL: tempURL,
                    targetFolderPath: targetFolder,
                    fileName: fileName,
                    bypassInitialCellularPause: confirmedCellular
                )
                self.context.toasts.show(L10n.string("ios.files.toast.added-to-tasks", 1))
            } catch {
                self.context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            }
        }
    }

    private func guardTransfer(
        isCrossNas: Bool,
        estimatedBytes: Int64,
        onCancel: (@MainActor () -> Void)? = nil,
        proceed: @escaping @MainActor (Bool) -> Void
    ) {
        let warning = context.tasks.warningKind(
            for: context.workspace,
            isCrossNas: isCrossNas,
            estimatedBytes: estimatedBytes
        )
        if warning.blocksTransfer {
            onCancel?()
            context.toasts.show(warning.message, kind: .error)
            return
        }
        if warning.requiresConfirmation {
            transferPrompt?.onCancel?()
            transferPrompt = MobileFilesTransferPrompt(
                warning: warning,
                onConfirm: { proceed(true) },
                onCancel: onCancel
            )
            return
        }
        proceed(false)
    }

    // MARK: - 最近访问位置

    private func recordRecentLocation(name: String, path: String) {
        var list = recentLocations.filter { $0.path != path }
        list.insert(MobileFilesRecentLocation(name: name, path: path, visitedAt: Date()), at: 0)
        if list.count > Self.maxRecentLocations {
            list = Array(list.prefix(Self.maxRecentLocations))
        }
        recentLocations = list
        Self.saveRecentLocations(list, for: context.id, defaults: defaults)
    }

    private static func recentKey(for profileID: UUID) -> String {
        "lanstash.mobile.files.recent.\(profileID.uuidString)"
    }

    private static func loadRecentLocations(for profileID: UUID, defaults: UserDefaults) -> [MobileFilesRecentLocation] {
        guard let data = defaults.data(forKey: recentKey(for: profileID)),
              let list = try? JSONDecoder().decode([MobileFilesRecentLocation].self, from: data) else { return [] }
        return list
    }

    private static func saveRecentLocations(_ list: [MobileFilesRecentLocation], for profileID: UUID, defaults: UserDefaults) {
        if let data = try? JSONEncoder().encode(list) {
            defaults.set(data, forKey: recentKey(for: profileID))
        }
    }

    static func userMessage(for error: Error) -> String {
        if let appError = error as? AppError { return appError.safeUserMessage }
        if let localized = error as? LocalizedError, let desc = localized.errorDescription { return desc }
        return L10n.string("ios.files.error.generic")
    }
}
