import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 下载模块状态与数据协调器：管理任务、RSS、BT 搜索与设置，并遵守 45 秒保鲜窗口和隐藏暂停轮询规则。
@MainActor
@Observable
final class MobileDownloadsStore {
    let context: MobileWorkspaceContext

    var selectedTab: MobileDownloadsTab = .tasks
    var selectedFilter: MobileDownloadTaskFilter = .all

    // 任务列表
    private(set) var snapshot: DownloadStationSnapshot?
    private(set) var isLoadingTasks = false
    private(set) var tasksError: String?
    private(set) var busyTaskIDs: Set<String> = []
    private(set) var supportsDestinationEditing = false
    private(set) var supportsTaskRemoval = true
    private(set) var supportsFinishSeeding = false

    // RSS
    private(set) var supportsRSS = false
    private(set) var rssSites: [DownloadRSSSite] = []
    private(set) var selectedRSSSiteID: Int?
    private(set) var rssFeeds: [DownloadRSSFeed] = []
    private(set) var isLoadingRSS = false
    private(set) var isLoadingRSSFeeds = false
    private(set) var refreshingRSSSiteIDs: Set<Int> = []
    private(set) var rssError: String?

    // BT 搜索
    private(set) var btCatalog: DownloadBTSearchCatalog?
    private(set) var btResults: [DownloadBTSearchResult] = []
    private(set) var isLoadingBTCatalog = false
    private(set) var isSearchingBT = false
    private(set) var btError: String?
    var btQuery = ""
    var btSort: DownloadBTSearchSort = .seeds
    var btSelectedCategoryID: String?

    // 下载设置
    private(set) var settingsSnapshot: DownloadSettingsSnapshot?
    private(set) var settings: DownloadStationSettings?
    private(set) var isLoadingSettings = false
    private(set) var isSavingSettings = false
    private(set) var settingsError: String?

    @ObservationIgnored private var pollingTask: Task<Void, Never>?
    @ObservationIgnored private var activeConnectionRevision = -1

    private static let tasksFreshnessKey = "downloads.tasks"
    private static let rssFreshnessKey = "downloads.rss"
    private static let btCatalogFreshnessKey = "downloads.bt.catalog"

    init(context: MobileWorkspaceContext) {
        self.context = context
        supportsDestinationEditing = context.services.supportsDownloadDestinationEditing
        supportsTaskRemoval = context.services.supportsDownloadTaskRemoval
        supportsFinishSeeding = context.services.supportsDownloadFinishSeeding
    }

    // MARK: - 计算属性

    var allTasks: [DownloadStationTask] {
        snapshot?.tasks ?? []
    }

    var filteredTasks: [DownloadStationTask] {
        allTasks.filter { selectedFilter.matches($0) }
    }

    var hasActiveTasks: Bool {
        allTasks.contains { MobileDownloadTaskStatus(rawStatus: $0.status).isActive }
    }

    var defaultDestination: String {
        snapshot?.defaultDestination ?? settings?.defaultDestination ?? ""
    }

    // MARK: - 生命周期与轮询

    func handleAppear() async {
        syncCapabilities()
        if activeConnectionRevision != context.connectionRevision {
            activeConnectionRevision = context.connectionRevision
        }
        await refreshCurrentTabIfNeeded()
        updatePollingState()
    }

    func handleVisibilityChanged(_ visible: Bool) {
        if visible {
            Task { [weak self] in
                await self?.handleAppear()
            }
        } else {
            stopPolling()
        }
    }

    func switchTab(_ tab: MobileDownloadsTab) async {
        selectedTab = tab
        await refreshCurrentTabIfNeeded()
        updatePollingState()
    }

    func refreshCurrentTab(force: Bool = true) async {
        switch selectedTab {
        case .tasks:
            await loadTasks(force: force)
        case .rss:
            await loadRSSSites(force: force)
        case .btSearch:
            await loadBTCatalog(force: force)
        }
        updatePollingState()
    }

    func stopPolling() {
        pollingTask?.cancel()
        pollingTask = nil
    }

    private func syncCapabilities() {
        let services = context.services
        supportsDestinationEditing = services.supportsDownloadDestinationEditing
        supportsTaskRemoval = services.supportsDownloadTaskRemoval
        supportsFinishSeeding = services.supportsDownloadFinishSeeding
        Task { [weak self] in
            let rss = await services.supportsDownloadRSS
            self?.supportsRSS = rss
        }
    }

    private func refreshCurrentTabIfNeeded() async {
        switch selectedTab {
        case .tasks:
            switch context.freshnessAction(for: Self.tasksFreshnessKey) {
            case .reuse:
                return
            case .load:
                await loadTasks(force: true, showFullLoader: snapshot == nil)
            case .refreshInBackground:
                await loadTasks(force: true, showFullLoader: false)
            }
        case .rss:
            switch context.freshnessAction(for: Self.rssFreshnessKey) {
            case .reuse:
                return
            case .load:
                await loadRSSSites(force: true, showFullLoader: rssSites.isEmpty)
            case .refreshInBackground:
                await loadRSSSites(force: true, showFullLoader: false)
            }
        case .btSearch:
            switch context.freshnessAction(for: Self.btCatalogFreshnessKey) {
            case .reuse:
                return
            case .load:
                await loadBTCatalog(force: true)
            case .refreshInBackground:
                await loadBTCatalog(force: true)
            }
        }
    }

    private func updatePollingState() {
        guard context.isVisible(.downloads), selectedTab == .tasks, hasActiveTasks else {
            stopPolling()
            return
        }
        guard pollingTask == nil else { return }
        pollingTask = Task { [weak self] in
            while !Task.isCancelled {
                do {
                    try await Task.sleep(for: .seconds(6))
                } catch {
                    return
                }
                guard let self, !Task.isCancelled else { return }
                guard self.context.isVisible(.downloads), self.selectedTab == .tasks else {
                    self.pollingTask = nil
                    return
                }
                await self.loadTasks(force: true, showFullLoader: false)
                if !self.hasActiveTasks {
                    self.pollingTask = nil
                    return
                }
            }
        }
    }

    // MARK: - 任务加载与操作

    func loadTasks(force: Bool = false, showFullLoader: Bool = true) async {
        if !force, context.freshnessAction(for: Self.tasksFreshnessKey) == .reuse {
            return
        }
        if showFullLoader { isLoadingTasks = true }
        tasksError = nil
        do {
            let loaded = try await context.services.loadDownloadStation()
            snapshot = loaded
            supportsDestinationEditing = context.services.supportsDownloadDestinationEditing
            supportsTaskRemoval = context.services.supportsDownloadTaskRemoval
            supportsFinishSeeding = context.services.supportsDownloadFinishSeeding
            supportsRSS = await context.services.supportsDownloadRSS
            context.markFresh(Self.tasksFreshnessKey)
        } catch is CancellationError {
            // 取消不提示错误
        } catch {
            let message = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.error.load")
            if snapshot == nil {
                tasksError = message
            } else if showFullLoader {
                context.toasts.show(message, kind: .error)
            }
        }
        isLoadingTasks = false
        updatePollingState()
    }

    func loadTaskDetails(id: String) async throws -> DownloadStationTaskDetails {
        try await context.services.loadDownloadTaskDetails(id: id)
    }

    func controlTask(_ task: DownloadStationTask, action: DownloadStationTaskAction) async -> Bool {
        guard busyTaskIDs.insert(task.id).inserted else { return false }
        defer { busyTaskIDs.remove(task.id) }
        do {
            let outcome = try await context.services.controlDownloadTaskResult(
                DownloadTaskControlRequest(task: task, action: action)
            )
            switch outcome.result.status {
            case .confirmedSuccess:
                let key: String = switch action {
                case .pause: "ios.downloads.toast.paused"
                case .resume: "ios.downloads.toast.resumed"
                case .finish: "ios.downloads.toast.finished-seeding"
                }
                context.toasts.show(L10n.string(key), kind: .success)
                await loadTasks(force: true, showFullLoader: false)
                return true
            case .submittedButUnverified:
                context.toasts.show(L10n.string("ios.downloads.toast.action-submitted"), kind: .info)
                await loadTasks(force: true, showFullLoader: false)
                return true
            case .permissionDenied:
                context.toasts.show(L10n.string("ios.downloads.error.permission"), kind: .error)
                return false
            case .unsupported:
                context.toasts.show(L10n.string("ios.downloads.error.unsupported"), kind: .error)
                return false
            default:
                context.toasts.show(L10n.string("ios.downloads.error.action-failed"), kind: .error)
                return false
            }
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.error.action-failed"),
                kind: .error
            )
            return false
        }
    }

    func editDestination(for task: DownloadStationTask, destination: String) async -> DownloadStationTask? {
        let normalized = MobileDownloadPathHelper.normalizeDestination(fromFileStationPath: destination)
        let change = DownloadTaskDestinationChange(task: task, destination: normalized)
        guard change.isValid else {
            context.toasts.show(L10n.string("ios.downloads.destination.invalid"), kind: .error)
            return nil
        }
        guard busyTaskIDs.insert(task.id).inserted else { return nil }
        defer { busyTaskIDs.remove(task.id) }
        do {
            let outcome = try await context.services.changeDownloadTaskDestination(change) {}
            switch outcome {
            case .complete(let updated):
                context.toasts.show(L10n.string("ios.downloads.toast.destination-updated"), kind: .success)
                await loadTasks(force: true, showFullLoader: false)
                return updated
            case .pending:
                context.toasts.show(L10n.string("ios.downloads.toast.action-submitted"), kind: .info)
                await loadTasks(force: true, showFullLoader: false)
                return nil
            case .denied:
                context.toasts.show(L10n.string("ios.downloads.error.permission"), kind: .error)
                return nil
            case .changed, .rejected, .cancelledBeforeSubmission:
                context.toasts.show(L10n.string("ios.downloads.error.destination-failed"), kind: .error)
                return nil
            }
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.error.destination-failed"),
                kind: .error
            )
            return nil
        }
    }

    func removeTask(_ task: DownloadStationTask, mode: MobileDownloadRemoveMode) async -> Bool {
        guard busyTaskIDs.insert(task.id).inserted else { return false }
        defer { busyTaskIDs.remove(task.id) }
        let removal = DownloadTaskRemoval(task: task, forceComplete: mode.forceComplete)
        do {
            let outcome = try await context.services.removeDownloadTask(removal) {}
            switch outcome {
            case .removed:
                let key = mode.forceComplete
                    ? "ios.downloads.toast.removed-and-moved"
                    : "ios.downloads.toast.removed"
                context.toasts.show(L10n.string(key), kind: .success)
                await loadTasks(force: true, showFullLoader: false)
                return true
            case .pending:
                context.toasts.show(L10n.string("ios.downloads.toast.action-submitted"), kind: .info)
                await loadTasks(force: true, showFullLoader: false)
                return true
            case .denied:
                context.toasts.show(L10n.string("ios.downloads.error.permission"), kind: .error)
                return false
            case .changed, .rejected, .cancelledBeforeSubmission:
                context.toasts.show(L10n.string("ios.downloads.error.remove-failed"), kind: .error)
                return false
            }
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.error.remove-failed"),
                kind: .error
            )
            return false
        }
    }

    func createTask(uri: String, destination: String?) async -> Bool {
        let trimmed = uri.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            context.toasts.show(L10n.string("ios.downloads.create.error.empty-link"), kind: .error)
            return false
        }
        let normalizedDestination = destination.map(MobileDownloadPathHelper.normalizeDestination)
        let destParam = normalizedDestination?.isEmpty == false ? normalizedDestination : nil
        do {
            let outcome = try await context.services.createDownloadTaskResult(
                DownloadTaskCreateRequest(uri: trimmed, destination: destParam)
            )
            return await handleCreateOutcome(outcome)
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.create.error.failed"),
                kind: .error
            )
            return false
        }
    }

    func createTask(fileURL: URL, destination: String?, unzipPassword: String? = nil) async -> Bool {
        let normalizedDestination = destination.map(MobileDownloadPathHelper.normalizeDestination)
        let destParam = normalizedDestination?.isEmpty == false ? normalizedDestination : nil
        let password = unzipPassword?.isEmpty == false ? unzipPassword : nil
        do {
            let outcome = try await context.services.createDownloadTaskFileResult(
                DownloadTaskFileCreateRequest(fileURL: fileURL, destination: destParam, unzipPassword: password)
            )
            return await handleCreateOutcome(outcome)
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.create.error.failed"),
                kind: .error
            )
            return false
        }
    }

    private func handleCreateOutcome(_ outcome: DownloadTaskCreateOutcome) async -> Bool {
        switch outcome.result.status {
        case .confirmedSuccess:
            context.toasts.show(L10n.string("ios.downloads.toast.created"), kind: .success)
            await loadTasks(force: true, showFullLoader: false)
            return true
        case .submittedButUnverified where outcome.requestAccepted:
            context.toasts.show(L10n.string("ios.downloads.toast.created"), kind: .success)
            await loadTasks(force: true, showFullLoader: false)
            return true
        case .submittedButUnverified:
            context.toasts.show(L10n.string("ios.downloads.toast.action-submitted"), kind: .info)
            await loadTasks(force: true, showFullLoader: false)
            return true
        case .permissionDenied:
            context.toasts.show(L10n.string("ios.downloads.error.permission"), kind: .error)
            return false
        default:
            let message = outcome.result.localizationKey.map { L10n.string($0) }
                ?? L10n.string("ios.downloads.create.error.failed")
            context.toasts.show(message, kind: .error)
            return false
        }
    }

    // MARK: - RSS（只读列表、刷新与条目创建任务）

    func loadRSSSites(force: Bool = false, showFullLoader: Bool = true) async {
        if !force, context.freshnessAction(for: Self.rssFreshnessKey) == .reuse {
            return
        }
        if showFullLoader { isLoadingRSS = true }
        rssError = nil
        do {
            let supported = await context.services.supportsDownloadRSS
            supportsRSS = supported
            guard supported else {
                rssSites = []
                rssFeeds = []
                selectedRSSSiteID = nil
                isLoadingRSS = false
                return
            }
            let sites = try await context.services.loadDownloadRSSSites()
            rssSites = sites
            context.markFresh(Self.rssFreshnessKey)
            if let currentID = selectedRSSSiteID, sites.contains(where: { $0.id == currentID }) {
                await loadRSSFeeds(siteID: currentID)
            } else if let first = sites.first {
                selectedRSSSiteID = first.id
                await loadRSSFeeds(siteID: first.id)
            } else {
                selectedRSSSiteID = nil
                rssFeeds = []
            }
        } catch is CancellationError {
            // 忽略取消
        } catch {
            rssError = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.rss.error.load")
        }
        isLoadingRSS = false
    }

    func selectRSSSite(_ site: DownloadRSSSite) async {
        selectedRSSSiteID = site.id
        await loadRSSFeeds(siteID: site.id)
    }

    func loadRSSFeeds(siteID: Int) async {
        isLoadingRSSFeeds = true
        do {
            rssFeeds = try await context.services.loadDownloadRSSFeeds(siteID: siteID)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.rss.error.feeds"),
                kind: .error
            )
        }
        isLoadingRSSFeeds = false
    }

    func refreshRSSSite(_ site: DownloadRSSSite) async {
        guard refreshingRSSSiteIDs.insert(site.id).inserted else { return }
        defer { refreshingRSSSiteIDs.remove(site.id) }
        do {
            let receipt = try await context.services.refreshDownloadRSSSite(site) {}
            switch receipt {
            case .accepted:
                context.toasts.show(L10n.string("ios.downloads.rss.toast.refreshing"), kind: .success)
                await loadRSSSites(force: true, showFullLoader: false)
            case .unknown:
                context.toasts.show(L10n.string("ios.downloads.toast.action-submitted"), kind: .info)
            case .denied:
                context.toasts.show(L10n.string("ios.downloads.error.permission"), kind: .error)
            case .rejected, .cancelledBeforeSubmission:
                context.toasts.show(L10n.string("ios.downloads.rss.error.refresh"), kind: .error)
            }
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.rss.error.refresh"),
                kind: .error
            )
        }
    }

    // MARK: - BT 搜索

    func loadBTCatalog(force: Bool = false) async {
        if !force, btCatalog != nil, context.freshnessAction(for: Self.btCatalogFreshnessKey) == .reuse {
            return
        }
        isLoadingBTCatalog = true
        btError = nil
        do {
            btCatalog = try await context.services.loadDownloadBTSearchCatalog()
            context.markFresh(Self.btCatalogFreshnessKey)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            btError = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.bt.error.catalog")
        }
        isLoadingBTCatalog = false
    }

    func performBTSearch() async {
        let keyword = btQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !keyword.isEmpty else {
            context.toasts.show(L10n.string("ios.downloads.bt.error.empty-query"), kind: .info)
            return
        }
        isSearchingBT = true
        btError = nil
        do {
            let request = DownloadBTSearchRequest(
                keyword: keyword,
                moduleScope: .enabled,
                categoryID: btSelectedCategoryID,
                sort: btSort,
                direction: .descending
            )
            btResults = try await context.services.searchDownloadBT(request)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            btError = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.bt.error.search")
            context.toasts.show(btError ?? L10n.string("ios.downloads.bt.error.search"), kind: .error)
        }
        isSearchingBT = false
    }

    // MARK: - 下载设置

    func loadSettings() async {
        isLoadingSettings = true
        settingsError = nil
        do {
            async let loadedSettings = context.services.loadDownloadStationSettings()
            async let loadedSnapshot = context.services.loadDownloadSettingsSnapshot()
            settings = try await loadedSettings
            settingsSnapshot = try? await loadedSnapshot
        } catch is CancellationError {
            // 忽略取消
        } catch {
            settingsError = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.settings.error.load")
        }
        isLoadingSettings = false
    }

    func saveSettings(_ updated: DownloadStationSettings) async -> Bool {
        isSavingSettings = true
        defer { isSavingSettings = false }
        do {
            try await context.services.saveDownloadStationSettings(updated)
            settings = updated
            context.toasts.show(L10n.string("ios.downloads.settings.toast.saved"), kind: .success)
            await loadTasks(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.settings.error.save"),
                kind: .error
            )
            return false
        }
    }
}
