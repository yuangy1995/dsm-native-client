import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation
import Photos
import PhotosUI
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// 照片模块状态与业务协调器：按工作区隔离保活，每次请求实时读取 `context.photos` 以支持网络热切换。
@MainActor
@Observable
final class MobilePhotosStore {
    let context: MobileWorkspaceContext
    let thumbnailCache: MobilePhotosThumbnailCache

    // MARK: - 顶层浏览与偏好状态

    var selectedTab: MobilePhotosTab = .timeline
    private(set) var availableSpaces: [SynologyPhotoSpace] = []
    var selectedSpace: SynologyPhotoSpace = .personal
    var columns: Int {
        didSet {
            let clamped = MobilePhotosColumnPreference.clamp(columns)
            if clamped != columns {
                columns = clamped
                return
            }
            MobilePhotosColumnPreference.save(clamped, defaults: defaults)
        }
    }

    var isSearchExpanded = false
    var searchText = ""
    private(set) var activeSearchKeyword = ""

    var selection = MobilePhotoSelectionState()
    private(set) var managementFeatures: Set<SynologyPhotosManagementFeature> = []
    private(set) var accessLoaded = false
    private(set) var isInitialLoading = false
    private(set) var isRefreshing = false
    private(set) var isMutating = false
    private(set) var errorMessage: String?

    // MARK: - 时间线

    private(set) var timelinePhotos: [SynologyPhoto] = []
    private(set) var timelineHasMore = false
    private(set) var timelineNextOffset = 0
    private(set) var isLoadingMoreTimeline = false
    @ObservationIgnored private var timelineQuery: SynologyPhotoQuery?

    // MARK: - 目录

    private(set) var folderStack: [SynologyPhotoCollection] = []
    private(set) var subfolders: [SynologyPhotoCollection] = []
    private(set) var folderPhotos: [SynologyPhoto] = []
    private(set) var folderSort = SynologyPhotoSort()
    private(set) var folderHasMore = false
    private(set) var folderNextOffset = 0
    private(set) var isLoadingFolders = false
    private(set) var isLoadingMoreFolderPhotos = false
    private(set) var folderErrorMessage: String?

    // MARK: - 相册

    private(set) var albums: [SynologyPhotoCollection] = []
    private(set) var albumsHasMore = false
    private(set) var albumsNextOffset = 0
    private(set) var isLoadingAlbums = false
    private(set) var albumsErrorMessage: String?
    private(set) var selectedAlbum: SynologyPhotoCollection?
    private(set) var albumPhotos: [SynologyPhoto] = []
    private(set) var albumHasMore = false
    private(set) var albumNextOffset = 0
    private(set) var isLoadingAlbumPhotos = false
    private(set) var albumAccess: SynologyPhotoAlbumAccess?
    private(set) var albumSharing: SynologyPhotoSharingState?
    private(set) var albumFrozen: SynologyPhotoFrozenAlbum?
    private(set) var albumCondition: SynologyPhotoAlbumCondition?

    // MARK: - 人物与主题

    var peopleSubtab: MobilePhotosPeopleSubtab = .people
    private(set) var availableCategories: Set<SynologyPhotoCategory> = []
    private(set) var peopleItems: [SynologyPhotoCollection] = []
    private(set) var themeItems: [SynologyPhotoCollection] = []
    private(set) var isLoadingPeople = false
    private(set) var peopleErrorMessage: String?
    private(set) var selectedCategory: SynologyPhotoCategory?
    private(set) var selectedCategoryCollection: SynologyPhotoCollection?
    private(set) var categoryPhotos: [SynologyPhoto] = []
    private(set) var categoryHasMore = false
    private(set) var categoryNextOffset = 0
    private(set) var isLoadingCategoryPhotos = false
    @ObservationIgnored private var categoryQuery: SynologyPhotoQuery?

    // MARK: - 共享

    var sharedScope: SynologyPhotoShareScope = .withMe
    private(set) var sharedEntries: [SynologyPhotoSharedEntry] = []
    private(set) var isLoadingShared = false
    private(set) var sharedErrorMessage: String?
    private(set) var selectedSharedEntry: SynologyPhotoSharedEntry?
    private(set) var sharedAlbumPhotos: [SynologyPhoto] = []
    private(set) var sharedAlbumHasMore = false
    private(set) var sharedAlbumNextOffset = 0
    private(set) var isLoadingSharedAlbum = false
    private(set) var selectedPhotoRequest: SynologyPhotoRequest?

    // MARK: - 上传与分步入册

    private(set) var isUploading = false
    private(set) var uploadProgressText: String?
    var pendingAlbumAttach: MobilePhotosPendingAlbumAttach?

    // MARK: - 维护与缓存

    private(set) var maintenanceStatus: SynologyPhotoLibraryMaintenanceStatus?
    private(set) var conversionCache: SynologyPhotoConversionCache?
    private(set) var isLoadingMaintenance = false

    // MARK: - 弹窗协作状态

    private(set) var addableAlbums: [SynologyPhotoCollection] = []
    private(set) var isLoadingAddableAlbums = false
    private(set) var folderCovers: [Int: [UIImage]] = [:]
    private(set) var sharedAlbumIDs: Set<Int> = []

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let pageSize = 120
    @ObservationIgnored private var loadGeneration = 0
    @ObservationIgnored private var activeThumbnailTasks: [String: Task<UIImage?, Never>] = [:]
    @ObservationIgnored private var lastConnectionRevision: Int

    init(
        context: MobileWorkspaceContext,
        defaults: UserDefaults = .standard,
        thumbnailCache: MobilePhotosThumbnailCache = MobilePhotosThumbnailCache()
    ) {
        self.context = context
        self.defaults = defaults
        self.thumbnailCache = thumbnailCache
        self.columns = MobilePhotosColumnPreference.load(defaults: defaults)
        self.lastConnectionRevision = context.connectionRevision
    }

    // MARK: - 派生属性

    /// 仅当账号同时具备个人与共享空间时才显示空间切换入口。
    var showsSpaceSwitcher: Bool {
        availableSpaces.count > 1 && selectedTab.supportsSpaceSwitcher
    }

    var currentFolder: SynologyPhotoCollection? {
        folderStack.last
    }

    var canCreateFolder: Bool {
        managementFeatures.contains(.folders)
    }

    var canManageAlbums: Bool {
        managementFeatures.contains(.albums)
    }

    var canTransferFiles: Bool {
        managementFeatures.contains(.fileTransfer)
    }

    var canUpload: Bool {
        managementFeatures.contains(.upload)
    }

    var canMaintainLibrary: Bool {
        managementFeatures.contains(.libraryMaintenance)
    }

    var canEditMetadata: Bool {
        managementFeatures.contains(.metadata)
    }

    var canRotate: Bool {
        managementFeatures.contains(.rotation)
    }

    var canEditTags: Bool {
        managementFeatures.contains(.tags)
    }

    var canCreateTags: Bool {
        managementFeatures.contains(.tagCreation)
    }

    /// 当前活跃网格中展示的照片列表（用于多选全选与批量操作）。
    var activePhotos: [SynologyPhoto] {
        switch selectedTab {
        case .timeline:
            return timelinePhotos
        case .folders:
            return folderPhotos
        case .albums:
            return selectedAlbum == nil ? [] : albumPhotos
        case .people:
            return selectedCategoryCollection == nil ? [] : categoryPhotos
        case .shared:
            return selectedSharedEntry?.albumID == nil ? [] : sharedAlbumPhotos
        }
    }

    var selectedPhotos: [SynologyPhoto] {
        activePhotos.filter { selection.contains($0.id) }
    }

    var supportsCurrentTabRemoveFromAlbum: Bool {
        selectedTab == .albums && selectedAlbum?.acceptsManualMembers == true && (albumAccess?.isOwner == true || albumAccess?.canContribute == true)
    }

    func isAlbumShared(_ album: SynologyPhotoCollection) -> Bool {
        album.space == .shared || sharedAlbumIDs.contains(album.id)
    }

    // MARK: - 生命周期与保鲜

    func handleAppear() async {
        if lastConnectionRevision != context.connectionRevision {
            lastConnectionRevision = context.connectionRevision
            activeThumbnailTasks.values.forEach { $0.cancel() }
            activeThumbnailTasks.removeAll()
            sharedAlbumIDs = []
        }
        let key = freshnessKey(for: selectedTab, space: selectedSpace)
        let action = context.freshnessAction(for: key)
        switch action {
        case .reuse:
            return
        case .load:
            await loadCurrentTab(silent: false)
        case .refreshInBackground:
            await loadCurrentTab(silent: true)
        }
    }

    func switchTab(_ tab: MobilePhotosTab) async {
        guard tab != selectedTab else { return }
        selection.exit()
        selectedTab = tab
        if tab != .timeline, isSearchExpanded {
            isSearchExpanded = false
            searchText = ""
            activeSearchKeyword = ""
        }
        let key = freshnessKey(for: tab, space: selectedSpace)
        switch context.freshnessAction(for: key) {
        case .reuse:
            return
        case .load:
            await loadCurrentTab(silent: false)
        case .refreshInBackground:
            await loadCurrentTab(silent: true)
        }
    }

    func switchSpace(_ space: SynologyPhotoSpace) async {
        guard availableSpaces.contains(space), space != selectedSpace else { return }
        selection.exit()
        selectedSpace = space
        folderStack = []
        subfolders = []
        folderPhotos = []
        folderCovers = [:]
        selectedCategory = nil
        selectedCategoryCollection = nil
        categoryPhotos = []
        await loadManagementFeatures(in: space)
        await loadCurrentTab(silent: false)
    }

    func refreshActiveTab() async {
        context.invalidateFreshness(freshnessKey(for: selectedTab, space: selectedSpace))
        await loadCurrentTab(silent: !activePhotos.isEmpty || !albums.isEmpty || !subfolders.isEmpty)
    }

    private func freshnessKey(for tab: MobilePhotosTab, space: SynologyPhotoSpace) -> String {
        "photos.\(tab.rawValue).\(space.rawValue)"
    }

    // MARK: - 权限与数据加载

    private func ensureAccessLoaded() async throws {
        if accessLoaded, !availableSpaces.isEmpty { return }
        let access = try await context.photos.access()
        availableSpaces = access.spaces
        if !availableSpaces.contains(selectedSpace), let first = availableSpaces.first {
            selectedSpace = first
        }
        accessLoaded = true
        await loadManagementFeatures(in: selectedSpace)
    }

    private func loadManagementFeatures(in space: SynologyPhotoSpace) async {
        managementFeatures = await context.photos.managementFeatures(in: space)
    }

    func loadCurrentTab(silent: Bool) async {
        loadGeneration += 1
        let generation = loadGeneration
        if !silent {
            errorMessage = nil
            if !accessLoaded { isInitialLoading = true }
        } else {
            isRefreshing = true
        }
        defer {
            if generation == loadGeneration {
                isInitialLoading = false
                isRefreshing = false
            }
        }
        do {
            try await ensureAccessLoaded()
            guard generation == loadGeneration, !Task.isCancelled else { return }
            guard !availableSpaces.isEmpty else {
                errorMessage = L10n.string("ios.photos.error.no-access")
                return
            }
            switch selectedTab {
            case .timeline:
                await loadTimeline(silent: silent, generation: generation)
            case .folders:
                await loadFolders(silent: silent, generation: generation)
            case .albums:
                if let album = selectedAlbum {
                    await loadAlbumItems(album, silent: silent)
                } else {
                    await loadAlbums(silent: silent)
                }
            case .people:
                if let category = selectedCategory, let collection = selectedCategoryCollection {
                    await loadCategoryItems(category: category, collection: collection, silent: silent)
                } else {
                    await loadPeopleAndThemes(silent: silent)
                }
            case .shared:
                if let entry = selectedSharedEntry, let albumID = entry.albumID {
                    await loadSharedAlbumItems(entry: entry, albumID: albumID, silent: silent)
                } else {
                    await loadSharedEntries(silent: silent)
                }
            }
            if generation == loadGeneration {
                context.markFresh(freshnessKey(for: selectedTab, space: selectedSpace))
            }
        } catch is CancellationError {
            return
        } catch {
            guard generation == loadGeneration else { return }
            errorMessage = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
        }
    }

    // MARK: - 时间线与搜索

    func submitSearch() async {
        selection.exit()
        activeSearchKeyword = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        if selectedTab != .timeline {
            selectedTab = .timeline
        }
        loadGeneration += 1
        await loadTimeline(silent: false, generation: loadGeneration)
    }

    func clearSearch() async {
        searchText = ""
        isSearchExpanded = false
        guard !activeSearchKeyword.isEmpty else { return }
        activeSearchKeyword = ""
        selection.exit()
        loadGeneration += 1
        await loadTimeline(silent: false, generation: loadGeneration)
    }

    private func loadTimeline(silent: Bool, generation: Int) async {
        if !silent {
            isInitialLoading = timelinePhotos.isEmpty
            errorMessage = nil
        }
        do {
            let repo = context.photos
            let space = selectedSpace
            let keyword = activeSearchKeyword
            let days = keyword.isEmpty
                ? try await repo.timeline(in: space)
                : try await repo.searchTimeline(in: space, keyword: keyword)
            guard generation == loadGeneration, !Task.isCancelled else { return }
            guard let range = MobilePhotoTimestamp.queryRange(for: days) else {
                timelinePhotos = []
                timelineHasMore = false
                timelineNextOffset = 0
                timelineQuery = nil
                errorMessage = nil
                return
            }
            let query: SynologyPhotoQuery = keyword.isEmpty
                ? .timeline(startTime: range.lowerBound, endTime: range.upperBound)
                : .search(keyword: keyword, startTime: range.lowerBound, endTime: range.upperBound)
            let page = try await repo.photos(in: space, query: query, offset: 0, limit: pageSize)
            guard generation == loadGeneration, !Task.isCancelled else { return }
            timelineQuery = query
            timelinePhotos = page.items
            timelineNextOffset = page.nextOffset
            timelineHasMore = page.hasMore
            errorMessage = nil
            selection.prune(validIDs: Set(page.items.map(\.id)))
        } catch is CancellationError {
            return
        } catch {
            guard generation == loadGeneration else { return }
            let message = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
            if timelinePhotos.isEmpty {
                errorMessage = message
            } else {
                context.toasts.show(message, kind: .error)
            }
        }
    }

    func loadMoreTimeline() async {
        guard timelineHasMore, !isLoadingMoreTimeline, let query = timelineQuery else { return }
        isLoadingMoreTimeline = true
        defer { isLoadingMoreTimeline = false }
        let generation = loadGeneration
        do {
            let page = try await context.photos.photos(in: selectedSpace, query: query, offset: timelineNextOffset, limit: pageSize)
            guard generation == loadGeneration, !Task.isCancelled else { return }
            appendUniquePhotos(page.items, into: &timelinePhotos)
            timelineNextOffset = page.nextOffset
            timelineHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-more-failed"), kind: .error)
        }
    }

    // MARK: - 目录浏览与管理

    private func loadFolders(silent: Bool, generation: Int) async {
        if !silent {
            isLoadingFolders = true
            folderErrorMessage = nil
        }
        defer { if generation == loadGeneration { isLoadingFolders = false } }
        do {
            let repo = context.photos
            let space = selectedSpace
            if folderStack.isEmpty {
                let root = try await repo.rootFolder(in: space)
                guard generation == loadGeneration, !Task.isCancelled else { return }
                folderStack = [root]
            }
            guard let folder = folderStack.last else { return }
            let sort: SynologyPhotoSort
            if managementFeatures.contains(.folderSorting) {
                sort = (try? await repo.folderSort(folder)) ?? (folder.sort ?? SynologyPhotoSort())
            } else {
                sort = folder.sort ?? SynologyPhotoSort()
            }
            guard generation == loadGeneration, !Task.isCancelled else { return }
            folderSort = sort
            let children = try await repo.folders(in: space, parentID: folder.id, offset: 0, limit: pageSize, direction: sort.direction)
            guard generation == loadGeneration, !Task.isCancelled else { return }
            let page = try await repo.photos(in: space, query: .folder(id: folder.id, sort: sort), offset: 0, limit: pageSize)
            guard generation == loadGeneration, !Task.isCancelled else { return }
            subfolders = children
            folderPhotos = page.items
            folderNextOffset = page.nextOffset
            folderHasMore = page.hasMore
            folderErrorMessage = nil
            selection.prune(validIDs: Set(page.items.map(\.id)))
            loadFolderCoversInBackground(children)
        } catch is CancellationError {
            return
        } catch {
            guard generation == loadGeneration else { return }
            folderErrorMessage = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
        }
    }

    func openFolder(_ folder: SynologyPhotoCollection) async {
        selection.exit()
        folderStack.append(folder)
        loadGeneration += 1
        await loadFolders(silent: false, generation: loadGeneration)
    }

    func navigateToFolder(at index: Int) async {
        guard folderStack.indices.contains(index) else { return }
        selection.exit()
        folderStack = Array(folderStack.prefix(index + 1))
        loadGeneration += 1
        await loadFolders(silent: false, generation: loadGeneration)
    }

    func navigateUpFolder() async {
        guard folderStack.count > 1 else { return }
        await navigateToFolder(at: folderStack.count - 2)
    }

    func loadMoreFolderPhotos() async {
        guard folderHasMore, !isLoadingMoreFolderPhotos, let folder = currentFolder else { return }
        isLoadingMoreFolderPhotos = true
        defer { isLoadingMoreFolderPhotos = false }
        let generation = loadGeneration
        do {
            let page = try await context.photos.photos(
                in: selectedSpace,
                query: .folder(id: folder.id, sort: folderSort),
                offset: folderNextOffset,
                limit: pageSize
            )
            guard generation == loadGeneration, !Task.isCancelled else { return }
            appendUniquePhotos(page.items, into: &folderPhotos)
            folderNextOffset = page.nextOffset
            folderHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-more-failed"), kind: .error)
        }
    }

    func updateFolderSort(_ newSort: SynologyPhotoSort) async {
        guard let folder = currentFolder else { return }
        folderSort = newSort
        if managementFeatures.contains(.folderSorting) {
            do {
                try await performMutation(.setFolderSort(folder: folder, sort: newSort))
            } catch {
                context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            }
        }
        loadGeneration += 1
        await loadFolders(silent: false, generation: loadGeneration)
    }

    func createFolder(named rawName: String) async -> Bool {
        let name = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard SynologyPhotosMutation.isValidFolderName(name), let parent = currentFolder else {
            context.toasts.show(L10n.string("ios.photos.folder.invalid-name"), kind: .error)
            return false
        }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.createFolder(parentID: parent.id, name: name, space: selectedSpace))
            context.toasts.show(L10n.string("ios.photos.toast.folder-created", name), kind: .success)
            loadGeneration += 1
            await loadFolders(silent: true, generation: loadGeneration)
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func renameFolder(_ folder: SynologyPhotoCollection, to rawName: String) async -> Bool {
        let name = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard SynologyPhotosMutation.isValidFolderName(name) else {
            context.toasts.show(L10n.string("ios.photos.folder.invalid-name"), kind: .error)
            return false
        }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.renameFolder(folder: folder, name: name))
            context.toasts.show(L10n.string("ios.photos.toast.renamed"), kind: .success)
            loadGeneration += 1
            await loadFolders(silent: true, generation: loadGeneration)
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func transferPhotos(_ photos: [SynologyPhoto], to folder: SynologyPhotoCollection, move: Bool) async -> Bool {
        guard !photos.isEmpty else { return false }
        isMutating = true
        defer { isMutating = false }
        let mutation: SynologyPhotosMutation = move
            ? .move(photos, folderID: folder.id, destinationSpace: folder.space)
            : .copy(photos, folderID: folder.id, destinationSpace: folder.space)
        do {
            _ = try await performMutation(mutation)
            selection.exit()
            context.toasts.show(
                L10n.string(move ? "ios.photos.toast.moved" : "ios.photos.toast.copied", photos.count),
                kind: .success
            )
            await refreshActiveTab()
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func listFolders(in space: SynologyPhotoSpace, parentID: Int?) async throws -> (parent: SynologyPhotoCollection, children: [SynologyPhotoCollection]) {
        let repo = context.photos
        let parent: SynologyPhotoCollection
        if let parentID {
            parent = try await repo.folder(id: parentID, in: space)
        } else {
            parent = try await repo.rootFolder(in: space)
        }
        let children = try await repo.folders(in: space, parentID: parent.id, offset: 0, limit: 200)
        return (parent, children)
    }

    private func loadFolderCoversInBackground(_ folders: [SynologyPhotoCollection]) {
        let revision = context.connectionRevision
        let repo = context.photos
        for folder in folders.prefix(24) {
            guard folderCovers[folder.id] == nil else { continue }
            Task { [weak self] in
                guard let dataList = try? await repo.folderCoverImages(folder), !dataList.isEmpty else { return }
                let images = await Task.detached(priority: .utility) {
                    dataList.prefix(4).compactMap { UIImage(data: $0) }
                }.value
                guard !images.isEmpty, let self, self.context.connectionRevision == revision else { return }
                self.folderCovers[folder.id] = images
            }
        }
    }

    // MARK: - 相册浏览与管理

    func loadAlbums(silent: Bool) async {
        if !silent {
            isLoadingAlbums = albums.isEmpty
            albumsErrorMessage = nil
        }
        defer { isLoadingAlbums = false }
        do {
            let list = try await context.photos.albums(offset: 0, limit: 200)
            albums = list
            albumsNextOffset = list.count
            albumsHasMore = list.count == 200
            albumsErrorMessage = nil
            refreshSharedAlbumIDsInBackground()
        } catch is CancellationError {
            return
        } catch {
            albumsErrorMessage = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
        }
    }

    private func refreshSharedAlbumIDsInBackground() {
        let revision = context.connectionRevision
        let repo = context.photos
        Task { [weak self] in
            async let withMe = try? repo.sharedEntries(.withMe, offset: 0, limit: 200)
            async let withOthers = try? repo.sharedEntries(.withOthers, offset: 0, limit: 200)
            let combined = (await withMe ?? []) + (await withOthers ?? [])
            let ids = Set(combined.compactMap(\.albumID))
            guard let self, self.context.connectionRevision == revision, !ids.isEmpty else { return }
            self.sharedAlbumIDs.formUnion(ids)
        }
    }

    func openAlbum(_ album: SynologyPhotoCollection) async {
        selection.exit()
        selectedAlbum = album
        albumPhotos = []
        albumAccess = nil
        albumSharing = nil
        albumFrozen = nil
        albumCondition = nil
        await loadAlbumItems(album, silent: false)
    }

    func closeAlbum() {
        selection.exit()
        selectedAlbum = nil
        albumPhotos = []
        albumAccess = nil
        albumSharing = nil
        albumFrozen = nil
        albumCondition = nil
    }

    func loadAlbumItems(_ album: SynologyPhotoCollection, silent: Bool) async {
        if !silent { isLoadingAlbumPhotos = true }
        defer { isLoadingAlbumPhotos = false }
        do {
            let repo = context.photos
            let sort = (try? await repo.albumSort(id: album.id)) ?? SynologyPhotoSort(direction: .descending)
            let page = try await repo.photos(in: album.space, query: .album(id: album.id, sort: sort), offset: 0, limit: pageSize)
            albumPhotos = page.items
            albumNextOffset = page.nextOffset
            albumHasMore = page.hasMore
            selection.prune(validIDs: Set(page.items.map(\.id)))
            albumAccess = try? await repo.albumAccess(id: album.id)
            albumSharing = try? await repo.albumSharing(id: album.id)
            if let sharing = albumSharing {
                if sharing.access != .disabled {
                    sharedAlbumIDs.insert(album.id)
                } else {
                    sharedAlbumIDs.remove(album.id)
                }
            }
            if album.isFrozen {
                albumFrozen = try? await repo.frozenAlbum(id: album.id)
            } else if album.isConditional {
                albumCondition = try? await repo.albumCondition(id: album.id)
            }
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed"), kind: .error)
        }
    }

    func loadMoreAlbumPhotos() async {
        guard let album = selectedAlbum, albumHasMore, !isLoadingAlbumPhotos else { return }
        isLoadingAlbumPhotos = true
        defer { isLoadingAlbumPhotos = false }
        do {
            let sort = (try? await context.photos.albumSort(id: album.id)) ?? SynologyPhotoSort(direction: .descending)
            let page = try await context.photos.photos(in: album.space, query: .album(id: album.id, sort: sort), offset: albumNextOffset, limit: pageSize)
            appendUniquePhotos(page.items, into: &albumPhotos)
            albumNextOffset = page.nextOffset
            albumHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-more-failed"), kind: .error)
        }
    }

    func loadAddableAlbums() async {
        isLoadingAddableAlbums = true
        defer { isLoadingAddableAlbums = false }
        do {
            let fetched = try await context.photos.addableAlbums(offset: 0, limit: 200)
            addableAlbums = fetched.filter(\.acceptsManualMembers)
        } catch {
            addableAlbums = albums.filter(\.acceptsManualMembers)
        }
    }

    func createAlbum(named rawName: String, photos: [SynologyPhoto] = []) async -> SynologyPhotoCollection? {
        let name = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else {
            context.toasts.show(L10n.string("ios.photos.album.empty-name"), kind: .error)
            return nil
        }
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.createAlbum(name: name, photos: photos))
            context.toasts.show(L10n.string("ios.photos.toast.album-created", name), kind: .success)
            await loadAlbums(silent: true)
            return result.album
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return nil
        }
    }

    func renameAlbum(_ album: SynologyPhotoCollection, to rawName: String) async -> Bool {
        let name = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else {
            context.toasts.show(L10n.string("ios.photos.album.empty-name"), kind: .error)
            return false
        }
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.renameAlbum(id: album.id, name: name))
            if selectedAlbum?.id == album.id, let updated = result.album {
                selectedAlbum = updated
            }
            context.toasts.show(L10n.string("ios.photos.toast.renamed"), kind: .success)
            await loadAlbums(silent: true)
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func deleteAlbum(_ album: SynologyPhotoCollection) async -> Bool {
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.deleteAlbum(id: album.id))
            if selectedAlbum?.id == album.id { closeAlbum() }
            albums.removeAll { $0.id == album.id }
            context.toasts.show(L10n.string("ios.photos.toast.album-deleted"), kind: .success)
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func unfreezeAlbum(_ frozen: SynologyPhotoFrozenAlbum) async {
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.unfreezeAlbum(frozen))
            if let updated = result.album {
                selectedAlbum = updated
            }
            albumFrozen = nil
            context.toasts.show(L10n.string("ios.photos.toast.album-unfrozen"), kind: .success)
            await loadAlbums(silent: true)
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
        }
    }

    func addPhotos(_ photos: [SynologyPhoto], toAlbum album: SynologyPhotoCollection) async -> Bool {
        guard !photos.isEmpty else { return false }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.addToAlbum(id: album.id, photos: photos))
            selection.exit()
            context.toasts.show(L10n.string("ios.photos.toast.added-to-album", photos.count, album.name), kind: .success)
            if selectedAlbum?.id == album.id {
                await loadAlbumItems(album, silent: true)
            }
            return true
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return false
        }
    }

    func removePhotosFromCurrentAlbum(_ photos: [SynologyPhoto]) async {
        guard let album = selectedAlbum, !photos.isEmpty else { return }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.removeFromAlbum(id: album.id, photos: photos))
            let removed = Set(photos.map(\.id))
            albumPhotos.removeAll { removed.contains($0.id) }
            selection.exit()
            context.toasts.show(L10n.string("ios.photos.toast.removed-from-album", photos.count), kind: .success)
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
        }
    }

    // MARK: - 人物与主题

    func loadPeopleAndThemes(silent: Bool) async {
        if !silent {
            isLoadingPeople = peopleItems.isEmpty && themeItems.isEmpty
            peopleErrorMessage = nil
        }
        defer { isLoadingPeople = false }
        do {
            let repo = context.photos
            let space = selectedSpace
            let cats = (try? await repo.categories(in: space)) ?? []
            availableCategories = cats
            if cats.contains(.person) {
                peopleItems = (try? await repo.categoryItems(.person, in: space, offset: 0, limit: 200)) ?? []
            } else {
                peopleItems = []
            }
            if cats.contains(.concept) {
                themeItems = (try? await repo.categoryItems(.concept, in: space, offset: 0, limit: 200)) ?? []
            } else {
                themeItems = []
            }
            if peopleSubtab == .people, peopleItems.isEmpty, !themeItems.isEmpty {
                peopleSubtab = .themes
            }
            peopleErrorMessage = nil
        } catch is CancellationError {
            return
        } catch {
            peopleErrorMessage = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
        }
    }

    func openCategoryCollection(_ collection: SynologyPhotoCollection, category: SynologyPhotoCategory) async {
        selection.exit()
        selectedCategory = category
        selectedCategoryCollection = collection
        categoryPhotos = []
        await loadCategoryItems(category: category, collection: collection, silent: false)
    }

    func closeCategoryCollection() {
        selection.exit()
        selectedCategory = nil
        selectedCategoryCollection = nil
        categoryPhotos = []
        categoryQuery = nil
    }

    private func loadCategoryItems(category: SynologyPhotoCategory, collection: SynologyPhotoCollection, silent: Bool) async {
        if !silent { isLoadingCategoryPhotos = true }
        defer { isLoadingCategoryPhotos = false }
        do {
            let repo = context.photos
            let space = collection.space
            let days = try await repo.categoryTimeline(category, id: collection.id, in: space)
            guard let range = MobilePhotoTimestamp.queryRange(for: days) else {
                categoryPhotos = []
                categoryHasMore = false
                categoryNextOffset = 0
                categoryQuery = nil
                return
            }
            let query = SynologyPhotoQuery.category(category, id: collection.id, startTime: range.lowerBound, endTime: range.upperBound)
            let page = try await repo.photos(in: space, query: query, offset: 0, limit: pageSize)
            categoryQuery = query
            categoryPhotos = page.items
            categoryNextOffset = page.nextOffset
            categoryHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed"), kind: .error)
        }
    }

    func loadMoreCategoryPhotos() async {
        guard categoryHasMore, !isLoadingCategoryPhotos, let query = categoryQuery, let item = selectedCategoryCollection else { return }
        isLoadingCategoryPhotos = true
        defer { isLoadingCategoryPhotos = false }
        do {
            let page = try await context.photos.photos(in: item.space, query: query, offset: categoryNextOffset, limit: pageSize)
            appendUniquePhotos(page.items, into: &categoryPhotos)
            categoryNextOffset = page.nextOffset
            categoryHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-more-failed"), kind: .error)
        }
    }

    // MARK: - 共享

    func switchSharedScope(_ scope: SynologyPhotoShareScope) async {
        guard scope != sharedScope else { return }
        selection.exit()
        sharedScope = scope
        selectedSharedEntry = nil
        selectedPhotoRequest = nil
        sharedAlbumPhotos = []
        await loadSharedEntries(silent: false)
    }

    func loadSharedEntries(silent: Bool) async {
        if !silent {
            isLoadingShared = sharedEntries.isEmpty
            sharedErrorMessage = nil
        }
        defer { isLoadingShared = false }
        do {
            sharedEntries = try await context.photos.sharedEntries(sharedScope, offset: 0, limit: 200)
            sharedAlbumIDs.formUnion(sharedEntries.compactMap(\.albumID))
            sharedErrorMessage = nil
        } catch is CancellationError {
            return
        } catch {
            sharedErrorMessage = MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed")
        }
    }

    func openSharedEntry(_ entry: SynologyPhotoSharedEntry) async {
        selection.exit()
        selectedSharedEntry = entry
        if let albumID = entry.albumID {
            await loadSharedAlbumItems(entry: entry, albumID: albumID, silent: false)
        } else if sharedScope == .requests {
            isLoadingSharedAlbum = true
            defer { isLoadingSharedAlbum = false }
            selectedPhotoRequest = try? await context.photos.photoRequest(id: entry.id)
        }
    }

    func closeSharedEntry() {
        selection.exit()
        selectedSharedEntry = nil
        selectedPhotoRequest = nil
        sharedAlbumPhotos = []
    }

    private func loadSharedAlbumItems(entry: SynologyPhotoSharedEntry, albumID: Int, silent: Bool) async {
        if !silent { isLoadingSharedAlbum = true }
        defer { isLoadingSharedAlbum = false }
        do {
            let page = try await context.photos.photos(
                in: selectedSpace,
                query: .album(id: albumID, sort: SynologyPhotoSort(direction: .descending)),
                offset: 0,
                limit: pageSize
            )
            sharedAlbumPhotos = page.items
            sharedAlbumNextOffset = page.nextOffset
            sharedAlbumHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-failed"), kind: .error)
        }
    }

    func loadMoreSharedAlbumPhotos() async {
        guard let albumID = selectedSharedEntry?.albumID, sharedAlbumHasMore, !isLoadingSharedAlbum else { return }
        isLoadingSharedAlbum = true
        defer { isLoadingSharedAlbum = false }
        do {
            let page = try await context.photos.photos(
                in: selectedSpace,
                query: .album(id: albumID, sort: SynologyPhotoSort(direction: .descending)),
                offset: sharedAlbumNextOffset,
                limit: pageSize
            )
            appendUniquePhotos(page.items, into: &sharedAlbumPhotos)
            sharedAlbumNextOffset = page.nextOffset
            sharedAlbumHasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.load-more-failed"), kind: .error)
        }
    }

    // MARK: - 多选批量操作：保存到系统相册、删除、导出

    func saveToSystemPhotoLibrary(_ photos: [SynologyPhoto]) async {
        guard !photos.isEmpty else { return }
        let authorized = await requestPhotoLibraryAddAuthorization()
        guard authorized else {
            context.toasts.show(L10n.string("ios.photos.error.photo-library-denied"), kind: .error)
            return
        }
        isMutating = true
        defer { isMutating = false }
        var succeeded = 0
        var failed = 0
        let repo = context.photos
        for photo in photos {
            let tempURL = makeTemporaryFileURL(filename: photo.filename)
            defer { try? FileManager.default.removeItem(at: tempURL) }
            do {
                try await repo.downloadOriginal(photo, to: tempURL) { _, _ in }
                let isVideo = photo.mediaType == "video"
                try await saveFileToPhotoLibrary(url: tempURL, isVideo: isVideo)
                succeeded += 1
            } catch {
                failed += 1
            }
        }
        if failed == 0 {
            selection.exit()
            context.toasts.show(L10n.string("ios.photos.toast.saved-to-library", succeeded), kind: .success)
        } else if succeeded > 0 {
            context.toasts.show(L10n.string("ios.photos.toast.saved-partial", succeeded, failed), kind: .info)
        } else {
            context.toasts.show(L10n.string("ios.photos.error.save-failed"), kind: .error)
        }
    }

    func exportOriginalForSharing(_ photo: SynologyPhoto) async -> URL? {
        let tempURL = makeTemporaryFileURL(filename: photo.filename)
        do {
            try await context.photos.downloadOriginal(photo, to: tempURL) { _, _ in }
            return tempURL
        } catch {
            try? FileManager.default.removeItem(at: tempURL)
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.export-failed"), kind: .error)
            return nil
        }
    }

    func deletePhotos(_ photos: [SynologyPhoto]) async -> Bool {
        guard !photos.isEmpty else { return false }
        isMutating = true
        defer { isMutating = false }
        let repo = context.photos
        var deletedIDs: Set<SynologyPhotoID> = []
        var pendingCount = 0
        var lastError: Error?
        for photo in photos {
            do {
                try await repo.prepareDeletion(photo)
                let result = try await repo.deletePhoto(photo, operationID: UUID())
                switch result {
                case .confirmed:
                    deletedIDs.insert(photo.id)
                case .pendingReview:
                    pendingCount += 1
                    deletedIDs.insert(photo.id)
                }
            } catch {
                lastError = error
            }
        }
        if !deletedIDs.isEmpty {
            removeDeletedPhotosFromMemory(deletedIDs)
            selection.exit()
        }
        if let lastError, deletedIDs.isEmpty {
            context.toasts.show(MobilePhotosErrorText.message(for: lastError, fallbackKey: "ios.photos.error.delete-failed"), kind: .error)
            return false
        }
        if pendingCount > 0 {
            context.toasts.show(L10n.string("ios.photos.toast.delete-submitted", deletedIDs.count), kind: .info)
        } else if deletedIDs.count < photos.count {
            context.toasts.show(L10n.string("ios.photos.toast.delete-partial", deletedIDs.count, photos.count - deletedIDs.count), kind: .info)
        } else {
            context.toasts.show(L10n.string("ios.photos.toast.deleted", deletedIDs.count), kind: .success)
        }
        return !deletedIDs.isEmpty
    }

    private func removeDeletedPhotosFromMemory(_ ids: Set<SynologyPhotoID>) {
        timelinePhotos.removeAll { ids.contains($0.id) }
        folderPhotos.removeAll { ids.contains($0.id) }
        albumPhotos.removeAll { ids.contains($0.id) }
        categoryPhotos.removeAll { ids.contains($0.id) }
        sharedAlbumPhotos.removeAll { ids.contains($0.id) }
    }

    // MARK: - 多选上传（原件上传与加入相册严格分步）

    func uploadPickerItems(_ items: [PhotosPickerItem]) async {
        guard !items.isEmpty, !isUploading else { return }
        isUploading = true
        defer {
            isUploading = false
            uploadProgressText = nil
        }
        let targetSpace = selectedSpace
        let targetFolderID = selectedTab == .folders ? currentFolder?.id : nil
        let targetAlbum = selectedTab == .albums && selectedAlbum?.acceptsManualMembers == true ? selectedAlbum : nil

        var uploadedPhotos: [SynologyPhoto] = []
        var failedCount = 0
        for (index, item) in items.enumerated() {
            uploadProgressText = L10n.string("ios.photos.upload.progress", index + 1, items.count)
            do {
                guard let tempFile = try await exportPickerItem(item, index: index) else {
                    failedCount += 1
                    continue
                }
                defer { try? FileManager.default.removeItem(at: tempFile.url) }
                let mutation = SynologyPhotosMutation.upload(
                    file: tempFile.url,
                    size: tempFile.size,
                    modifiedAt: tempFile.modifiedAt,
                    folderID: targetFolderID,
                    space: targetAlbum == nil ? targetSpace : .personal,
                    duplicate: .rename
                )
                let result = try await performMutation(mutation)
                uploadedPhotos.append(contentsOf: result.photos)
            } catch {
                failedCount += 1
            }
        }

        guard !uploadedPhotos.isEmpty else {
            context.toasts.show(L10n.string("ios.photos.upload.failed"), kind: .error)
            return
        }

        // 第二步：若当前位于普通相册，独立执行入册；入册失败绝不重传原件，保留待入册快照供一键重试。
        if let targetAlbum {
            do {
                _ = try await performMutation(.addToAlbum(id: targetAlbum.id, photos: uploadedPhotos))
                pendingAlbumAttach = nil
                context.toasts.show(L10n.string("ios.photos.upload.album-done", uploadedPhotos.count, targetAlbum.name), kind: .success)
            } catch {
                pendingAlbumAttach = MobilePhotosPendingAlbumAttach(
                    albumID: targetAlbum.id,
                    albumName: targetAlbum.name,
                    uploadedPhotos: uploadedPhotos
                )
                context.toasts.show(L10n.string("ios.photos.upload.album-attach-failed", uploadedPhotos.count), kind: .error)
            }
        } else if failedCount > 0 {
            context.toasts.show(L10n.string("ios.photos.upload.partial", uploadedPhotos.count, failedCount), kind: .info)
        } else {
            context.toasts.show(L10n.string("ios.photos.upload.done", uploadedPhotos.count), kind: .success)
        }
        await refreshActiveTab()
    }

    /// 仅重试将已上传成功的原件加入目标相册，绝不重复上传文件。
    func retryPendingAlbumAttach() async {
        guard let pending = pendingAlbumAttach else { return }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.addToAlbum(id: pending.albumID, photos: pending.uploadedPhotos))
            pendingAlbumAttach = nil
            context.toasts.show(L10n.string("ios.photos.toast.added-to-album", pending.uploadedPhotos.count, pending.albumName), kind: .success)
            if selectedAlbum?.id == pending.albumID, let album = selectedAlbum {
                await loadAlbumItems(album, silent: true)
            }
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
        }
    }

    // MARK: - 照片详情编辑（评分 / 描述 / 拍摄时间 / 标签 / 旋转）

    func fetchDetails(for photo: SynologyPhoto) async throws -> SynologyPhoto {
        let detailed = try await context.photos.details(for: photo)
        replacePhotoInMemory(detailed)
        return detailed
    }

    func updatePhotoMetadata(_ photo: SynologyPhoto, edit: SynologyPhotoMetadataEdit) async -> SynologyPhoto? {
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.edit([photo], edit))
            let updated = await resolvedPhoto(from: result, fallback: photo)
            replacePhotoInMemory(updated)
            context.toasts.show(L10n.string("ios.photos.toast.details-saved"), kind: .success)
            return updated
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return nil
        }
    }

    func rotatePhoto(_ photo: SynologyPhoto) async -> SynologyPhoto? {
        guard photo.supportsRotation else { return nil }
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.rotatePhoto(photo))
            let updated = await resolvedPhoto(from: result, fallback: photo)
            replacePhotoInMemory(updated)
            context.toasts.show(L10n.string("ios.photos.toast.rotated"), kind: .success)
            return updated
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return nil
        }
    }

    func addTag(named rawName: String, to photo: SynologyPhoto) async -> SynologyPhoto? {
        let name = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return nil }
        isMutating = true
        defer { isMutating = false }
        do {
            let options = try? await context.photos.filterOptions(in: photo.id.space)
            let result: SynologyPhotosMutationResult
            if let existing = options?.tags.first(where: { $0.name.caseInsensitiveCompare(name) == .orderedSame }) {
                result = try await performMutation(.addTags([photo], ids: [existing.id]))
            } else {
                result = try await performMutation(.createTag(name: name, photos: [photo], space: photo.id.space))
            }
            let updated = await resolvedPhoto(from: result, fallback: photo)
            replacePhotoInMemory(updated)
            context.toasts.show(L10n.string("ios.photos.toast.tag-added"), kind: .success)
            return updated
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return nil
        }
    }

    func removeTag(_ tag: SynologyPhotoFilterChoice, from photo: SynologyPhoto) async -> SynologyPhoto? {
        isMutating = true
        defer { isMutating = false }
        do {
            let result = try await performMutation(.removeTags([photo], ids: [tag.id]))
            let updated = await resolvedPhoto(from: result, fallback: photo)
            replacePhotoInMemory(updated)
            context.toasts.show(L10n.string("ios.photos.toast.tag-removed"), kind: .success)
            return updated
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
            return nil
        }
    }

    private func resolvedPhoto(from result: SynologyPhotosMutationResult, fallback photo: SynologyPhoto) async -> SynologyPhoto {
        if let first = result.photos.first { return first }
        if let detailed = try? await context.photos.details(for: photo) { return detailed }
        return photo
    }

    private func replacePhotoInMemory(_ updated: SynologyPhoto) {
        replace(updated, in: &timelinePhotos)
        replace(updated, in: &folderPhotos)
        replace(updated, in: &albumPhotos)
        replace(updated, in: &categoryPhotos)
        replace(updated, in: &sharedAlbumPhotos)
    }

    private func replace(_ photo: SynologyPhoto, in list: inout [SynologyPhoto]) {
        guard let index = list.firstIndex(where: { $0.id == photo.id }) else { return }
        list[index] = photo
    }

    // MARK: - 维护与缓存管理

    func loadMaintenanceInfo() async {
        isLoadingMaintenance = true
        defer { isLoadingMaintenance = false }
        let repo = context.photos
        if managementFeatures.contains(.libraryMaintenance) {
            maintenanceStatus = try? await repo.libraryMaintenanceStatus(in: selectedSpace)
        } else {
            maintenanceStatus = nil
        }
        if managementFeatures.contains(.conversionCache) {
            conversionCache = try? await repo.conversionCache()
        } else {
            conversionCache = nil
        }
    }

    func startLibraryMaintenance(_ action: SynologyPhotoLibraryMaintenanceStatus.Action) async {
        guard let status = maintenanceStatus, status.canStart(action) else { return }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.maintainLibrary(status, action))
            context.toasts.show(
                L10n.string(action == .reindex ? "ios.photos.maintenance.reindex-started" : "ios.photos.maintenance.previews-started"),
                kind: .success
            )
            await loadMaintenanceInfo()
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
        }
    }

    func clearServerConversionCache() async {
        guard let cache = conversionCache, cache.canClear else { return }
        isMutating = true
        defer { isMutating = false }
        do {
            _ = try await performMutation(.clearConversionCache(cache))
            context.toasts.show(L10n.string("ios.photos.maintenance.server-cache-cleared"), kind: .success)
            await loadMaintenanceInfo()
        } catch {
            context.toasts.show(MobilePhotosErrorText.message(for: error, fallbackKey: "ios.photos.error.action-failed"), kind: .error)
        }
    }

    func clearLocalThumbnailCache() {
        thumbnailCache.clearAll()
        folderCovers.removeAll()
        context.toasts.show(L10n.string("ios.photos.maintenance.local-cache-cleared"), kind: .success)
    }

    // MARK: - 缩略图与预览图解码缓存

    func thumbnailImage(for photo: SynologyPhoto) async -> UIImage? {
        let key = MobilePhotosThumbnailCache.key(
            connectionRevision: context.connectionRevision,
            variant: .thumbnail,
            space: photo.id.space,
            id: photo.id.unitID,
            revision: photo.thumbnail?.revision
        )
        if let cached = thumbnailCache.image(forKey: key) {
            return cached
        }
        let repo = context.photos
        return await deduplicatedImageLoad(key: key) {
            try await repo.thumbnail(for: photo)
        }
    }

    func previewImage(for photo: SynologyPhoto) async -> UIImage? {
        let key = MobilePhotosThumbnailCache.key(
            connectionRevision: context.connectionRevision,
            variant: .preview,
            space: photo.id.space,
            id: photo.id.unitID,
            revision: photo.thumbnail?.revision
        )
        if let cached = thumbnailCache.image(forKey: key) {
            return cached
        }
        let repo = context.photos
        return await deduplicatedImageLoad(key: key) {
            try await repo.previewImage(for: photo)
        }
    }

    func albumThumbnailImage(for album: SynologyPhotoCollection) async -> UIImage? {
        let key = MobilePhotosThumbnailCache.key(
            connectionRevision: context.connectionRevision,
            variant: .album,
            space: album.space,
            id: album.id,
            revision: album.thumbnail?.revision
        )
        if let cached = thumbnailCache.image(forKey: key) {
            return cached
        }
        let repo = context.photos
        return await deduplicatedImageLoad(key: key) {
            try await repo.thumbnail(for: album)
        }
    }

    func categoryThumbnailImage(for collection: SynologyPhotoCollection, category: SynologyPhotoCategory) async -> UIImage? {
        let key = MobilePhotosThumbnailCache.key(
            connectionRevision: context.connectionRevision,
            variant: .category,
            space: collection.space,
            id: collection.id,
            revision: "\(category.rawValue)-\(collection.thumbnail?.revision ?? "")"
        )
        if let cached = thumbnailCache.image(forKey: key) {
            return cached
        }
        let repo = context.photos
        return await deduplicatedImageLoad(key: key) {
            try await repo.thumbnail(for: collection, category: category)
        }
    }

    func videoSource(for photo: SynologyPhoto) async throws -> MediaStreamSource {
        try await context.photos.videoSource(for: photo)
    }

    func videoQualities(for photo: SynologyPhoto) async throws -> [SynologyPhotoVideoQualityOption] {
        try await context.photos.videoQualities(for: photo)
    }

    private func deduplicatedImageLoad(
        key: String,
        loader: @escaping @Sendable () async throws -> Data
    ) async -> UIImage? {
        if let running = activeThumbnailTasks[key] {
            return await running.value
        }
        let cache = thumbnailCache
        let task = Task<UIImage?, Never> {
            guard let data = try? await loader(), !Task.isCancelled else { return nil }
            guard let image = await Task.detached(priority: .userInitiated, operation: {
                UIImage(data: data)?.preparingForDisplay() ?? UIImage(data: data)
            }).value else { return nil }
            cache.store(image, forKey: key)
            return image
        }
        activeThumbnailTasks[key] = task
        let result = await task.value
        activeThumbnailTasks[key] = nil
        return result
    }

    // MARK: - 内部通用辅助

    @discardableResult
    private func performMutation(_ mutation: SynologyPhotosMutation) async throws -> SynologyPhotosMutationResult {
        let repo = context.photos
        try await repo.prepareMutation(mutation)
        return try await repo.performMutation(mutation, operationID: UUID()) { _, _ in }
    }

    private func appendUniquePhotos(_ incoming: [SynologyPhoto], into target: inout [SynologyPhoto]) {
        var existing = Set(target.map(\.id))
        for item in incoming where existing.insert(item.id).inserted {
            target.append(item)
        }
    }

    private func makeTemporaryFileURL(filename: String) -> URL {
        let sanitized = URL(fileURLWithPath: filename).lastPathComponent
        let safeName = sanitized.isEmpty ? "photo.dat" : sanitized
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("LanStashPhotos", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("\(UUID().uuidString)-\(safeName)")
    }

    private func requestPhotoLibraryAddAuthorization() async -> Bool {
        let current = PHPhotoLibrary.authorizationStatus(for: .addOnly)
        switch current {
        case .authorized, .limited:
            return true
        case .notDetermined:
            let next = await PHPhotoLibrary.requestAuthorization(for: .addOnly)
            return next == .authorized || next == .limited
        default:
            return false
        }
    }

    private func saveFileToPhotoLibrary(url: URL, isVideo: Bool) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            PHPhotoLibrary.shared().performChanges({
                if isVideo {
                    PHAssetChangeRequest.creationRequestForAssetFromVideo(atFileURL: url)
                } else {
                    PHAssetChangeRequest.creationRequestForAssetFromImage(atFileURL: url)
                }
            }) { success, error in
                if success {
                    continuation.resume()
                } else {
                    continuation.resume(throwing: error ?? URLError(.cannotWriteToFile))
                }
            }
        }
    }

    private struct ExportedUploadFile: Sendable {
        let url: URL
        let size: Int64
        let modifiedAt: Date
    }

    private func exportPickerItem(_ item: PhotosPickerItem, index: Int) async throws -> ExportedUploadFile? {
        guard let data = try await item.loadTransferable(type: Data.self), !data.isEmpty else { return nil }
        let ext = item.supportedContentTypes.first?.preferredFilenameExtension ?? "jpg"
        let timestamp = Int(Date().timeIntervalSince1970)
        let filename = "IMG_\(timestamp)_\(index + 1).\(ext)"
        let url = makeTemporaryFileURL(filename: filename)
        try data.write(to: url, options: .atomic)
        let values = try url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey])
        let size = Int64(values.fileSize ?? data.count)
        let modified = values.contentModificationDate ?? Date()
        return ExportedUploadFile(url: url, size: size, modifiedAt: modified)
    }
}
