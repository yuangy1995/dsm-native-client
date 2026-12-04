import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 计划任务启停依赖协议，便于单元测试覆盖“启用→停用”与“停用→重新启用”。
protocol MobileScheduledTaskControlDriver: Sendable {
    func setScheduledTaskEnabled(id: Int, realOwner: String?, enabled: Bool) async throws
    func loadScheduledTasks() async throws -> [NasScheduledTask]
}

struct DsmNasScheduledTaskControlDriver: MobileScheduledTaskControlDriver {
    private let repositoryProvider: @MainActor @Sendable () -> DsmNasAdministrationRepository

    init(repositoryProvider: @escaping @MainActor @Sendable () -> DsmNasAdministrationRepository) {
        self.repositoryProvider = repositoryProvider
    }

    func setScheduledTaskEnabled(id: Int, realOwner: String?, enabled: Bool) async throws {
        let repo = await MainActor.run { repositoryProvider() }
        try await repo.setScheduledTaskEnabled(id: id, realOwner: realOwner, enabled: enabled)
    }

    func loadScheduledTasks() async throws -> [NasScheduledTask] {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadScheduledTasks()
    }
}

/// 计划任务启停纯业务逻辑：提交 `set_enable` 并强制回读列表确认状态真正翻转。
enum MobileScheduledTaskToggleCoordinator {
    static func setEnabled(
        task: NasScheduledTask,
        enabled: Bool,
        driver: any MobileScheduledTaskControlDriver
    ) async throws -> [NasScheduledTask] {
        guard let numericID = Int(task.id) else {
            throw AppError(
                category: .invalidResponse,
                isRetryable: false,
                safeUserMessage: L10n.string("ios.nas.tasks.error.toggle-failed")
            )
        }
        try await driver.setScheduledTaskEnabled(id: numericID, realOwner: task.realOwner, enabled: enabled)
        let refreshed = try await driver.loadScheduledTasks()
        guard let updated = refreshed.first(where: { $0.id == task.id }),
              updated.isEnabled == enabled else {
            throw AppError(
                category: .conflict,
                isRetryable: true,
                safeUserMessage: L10n.string("ios.nas.tasks.error.state-unchanged")
            )
        }
        return refreshed
    }
}

/// 套件展示行模型（融合已安装套件与套件中心目录条目）。
struct MobileNasPackageRow: Identifiable, Equatable, Sendable {
    let id: String
    let name: String
    let installed: NasPackage?
    let catalog: NasPackageCatalogEntry?

    var isInstalled: Bool { installed != nil }
    var isRunning: Bool { installed.map(MobileNasMetricFormatter.isPackageRunning) ?? false }
    var isUpdateAvailable: Bool {
        guard let installed else { return false }
        if installed.isUpgradeAvailable { return true }
        if let catalog, catalog.isUpdateAvailable, catalog.version != installed.version { return true }
        return false
    }
    var currentVersion: String? { installed?.version ?? catalog?.installedVersion }
    var targetVersion: String? { catalog?.version }
    var summary: String {
        let text = installed?.packageDescription ?? catalog?.description ?? ""
        return text.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}

/// 设备管理（NAS Admin）统一状态管理器：
/// - 覆盖 6 个一级 Tab（概览/存储/套件/计划任务/用户/日志）的数据、保鲜缓存与操作；
/// - 离开页面或切到非概览 Tab 时自动停止概览性能轮询；
/// - 后台套件升级交由全局 `MobilePackageOperationManager.shared` 管理，切页不丢进度。
@MainActor
@Observable
final class MobileNasAdminStore {
    let context: MobileWorkspaceContext
    let packageManager: MobilePackageOperationManager

    var selectedTab: MobileNasTab = .overview

    // 搜索状态（按需展开）
    var isSearchExpanded = false
    var packageSearchQuery = ""
    var userSearchQuery = ""
    var logSearchQuery = ""

    // 概览
    private(set) var overview: NasSystemOverview?
    private(set) var performance: NasPerformanceSnapshot?
    private(set) var connections: [NasConnection] = []
    private(set) var overviewLoading = false
    private(set) var overviewError: String?
    private(set) var isSubmittingPowerAction = false
    private(set) var disconnectingConnectionIDs: Set<String> = []

    // 存储
    private(set) var storage: NasStorageSnapshot?
    private(set) var externalStorage: NasExternalStorageDirectory?
    private(set) var storageLoading = false
    private(set) var storageError: String?
    private(set) var diskTestStatuses: [String: NasDiskTestStatus] = [:]
    private(set) var loadingDiskTestIDs: Set<String> = []
    private(set) var busyDiskTestIDs: Set<String> = []

    // 套件
    var packageFilter: MobileNasPackageFilter = .installed
    private(set) var installedPackages: [NasPackage] = []
    private(set) var packageCatalog: NasPackageCatalog?
    private(set) var packagesLoading = false
    private(set) var packagesError: String?
    private(set) var busyPackageIDs: Set<String> = []

    // 计划任务
    private(set) var scheduledTasks: [NasScheduledTask] = []
    private(set) var tasksLoading = false
    private(set) var tasksError: String?
    private(set) var busyTaskIDs: Set<String> = []

    // 用户管理
    private(set) var accountDirectory: NasAccountDirectory?
    private(set) var usersLoading = false
    private(set) var usersError: String?
    private(set) var busyUserNames: Set<String> = []

    // 系统日志
    var logTimeRange: MobileNasLogTimeRange = .all
    var logSeverity: MobileNasLogSeverity = .all
    private(set) var logEntries: [NasLogEntry] = []
    private(set) var logsTotal = 0
    private(set) var logsLoading = false
    private(set) var logsError: String?

    @ObservationIgnored private var overviewPollingTask: Task<Void, Never>?
    @ObservationIgnored private var diskPollingTasks: [String: Task<Void, Never>] = [:]

    init(
        context: MobileWorkspaceContext,
        packageManager: MobilePackageOperationManager = .shared
    ) {
        self.context = context
        self.packageManager = packageManager
    }

    var currentSearchQuery: String {
        get {
            switch selectedTab {
            case .packages: packageSearchQuery
            case .users: userSearchQuery
            case .logs: logSearchQuery
            case .overview, .storage, .tasks: ""
            }
        }
        set {
            switch selectedTab {
            case .packages: packageSearchQuery = newValue
            case .users: userSearchQuery = newValue
            case .logs: logSearchQuery = newValue
            case .overview, .storage, .tasks: break
            }
        }
    }

    var currentUsername: String? { context.profile.usernameHint }

    // MARK: - 生命周期与页签保鲜

    func handleAppear() async {
        await loadTabIfNeeded(selectedTab)
        updateOverviewPolling()
    }

    func handleVisibilityChanged(_ visible: Bool) async {
        if visible {
            await loadTabIfNeeded(selectedTab)
            updateOverviewPolling()
        } else {
            stopOverviewPolling()
            stopAllDiskTestPolling()
        }
    }

    func switchTab(_ tab: MobileNasTab) async {
        guard selectedTab != tab else { return }
        selectedTab = tab
        if !tab.supportsSearch {
            isSearchExpanded = false
        }
        updateOverviewPolling()
        await loadTabIfNeeded(tab)
    }

    func refreshCurrentTab() async {
        await loadTab(selectedTab, silent: false)
    }

    func toggleSearch() {
        if isSearchExpanded {
            currentSearchQuery = ""
            isSearchExpanded = false
        } else {
            isSearchExpanded = true
        }
    }

    private func loadTabIfNeeded(_ tab: MobileNasTab) async {
        switch context.freshnessAction(for: tab.freshnessKey) {
        case .reuse:
            return
        case .load:
            await loadTab(tab, silent: false)
        case .refreshInBackground:
            await loadTab(tab, silent: true)
        }
    }

    private func loadTab(_ tab: MobileNasTab, silent: Bool) async {
        switch tab {
        case .overview: await loadOverview(silent: silent)
        case .storage: await loadStorage(silent: silent)
        case .packages: await loadPackages(silent: silent)
        case .tasks: await loadTasks(silent: silent)
        case .users: await loadUsers(silent: silent)
        case .logs: await loadLogs(silent: silent)
        }
    }

    // MARK: - 概览与安全电源控制

    func loadOverview(silent: Bool) async {
        if !silent || overview == nil {
            overviewLoading = true
        }
        overviewError = nil
        let repo = context.nas
        do {
            async let overviewTask = repo.loadSystemOverview()
            async let perfTask: NasPerformanceSnapshot? = try? await repo.loadPerformanceSnapshot()
            async let connTask: NasConnectionPage? = try? await repo.loadConnections(offset: 0, limit: 100)
            async let storageTask: NasStorageSnapshot? = try? await repo.loadStorage()
            let fetchedOverview = try await overviewTask
            let fetchedPerf = await perfTask
            let fetchedConn = await connTask
            let fetchedStorage = await storageTask
            overview = fetchedOverview
            if let fetchedPerf { performance = fetchedPerf }
            if let fetchedConn { connections = fetchedConn.connections }
            if let fetchedStorage { storage = fetchedStorage }
            context.markFresh(MobileNasTab.overview.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.overview.load-failed"
            )
            if overview == nil {
                overviewError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        overviewLoading = false
    }

    private func updateOverviewPolling() {
        let shouldPoll = context.isVisible(.nas) && selectedTab == .overview
        if shouldPoll {
            guard overviewPollingTask == nil else { return }
            overviewPollingTask = Task { [weak self] in
                while !Task.isCancelled {
                    do { try await Task.sleep(for: .seconds(6)) } catch { return }
                    guard let self, self.context.isVisible(.nas), self.selectedTab == .overview else {
                        return
                    }
                    let repo = self.context.nas
                    if let snapshot = try? await repo.loadPerformanceSnapshot() {
                        guard !Task.isCancelled else { return }
                        self.performance = snapshot
                    }
                }
            }
        } else {
            stopOverviewPolling()
        }
    }

    private func stopOverviewPolling() {
        overviewPollingTask?.cancel()
        overviewPollingTask = nil
    }

    func disconnectConnection(_ connection: NasConnection) async {
        guard !connection.isCurrentConnection,
              connection.canDisconnect,
              !disconnectingConnectionIDs.contains(connection.id) else {
            return
        }
        disconnectingConnectionIDs.insert(connection.id)
        defer { disconnectingConnectionIDs.remove(connection.id) }
        do {
            try await context.nas.disconnectConnection(connection)
            context.toasts.show(
                L10n.string("ios.nas.overview.connections.disconnect.success", connection.account),
                kind: .success
            )
            if let refreshed = try? await context.nas.loadConnections(offset: 0, limit: 100) {
                connections = refreshed.connections
            }
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(
                    for: error,
                    fallbackKey: "ios.nas.overview.connections.disconnect.failed"
                ),
                kind: .error
            )
        }
    }

    func performPowerAction(_ action: NasPowerAction) async {
        guard !isSubmittingPowerAction else { return }
        isSubmittingPowerAction = true
        defer { isSubmittingPowerAction = false }
        do {
            let result = try await context.nas.performPowerActionResult(action)
            switch result.status {
            case .confirmedSuccess:
                let key = action == .reboot ? "ios.nas.power.reboot.sent" : "ios.nas.power.shutdown.sent"
                context.toasts.show(L10n.string(key), kind: .success)
            case .permissionDenied:
                context.toasts.show(L10n.string("ios.nas.error.permission-denied"), kind: .error)
            case .unsupported:
                context.toasts.show(L10n.string("ios.nas.power.unsupported"), kind: .error)
            case .cancelledBeforeSubmission:
                break
            case .submittedButUnverified, .cancellationRequestedAfterSubmission:
                context.toasts.show(L10n.string("ios.nas.power.submitted-unknown"), kind: .info)
            default:
                context.toasts.show(L10n.string("ios.nas.power.failed"), kind: .error)
            }
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.power.failed"),
                kind: .error
            )
        }
    }

    // MARK: - 存储与 S.M.A.R.T 检测

    func loadStorage(silent: Bool) async {
        if !silent || storage == nil {
            storageLoading = true
        }
        storageError = nil
        let repo = context.nas
        do {
            async let storageTask = repo.loadStorage()
            async let externalTask: NasExternalStorageDirectory? = try? await repo.loadExternalStorage()
            let fetchedStorage = try await storageTask
            let fetchedExternal = await externalTask
            storage = fetchedStorage
            if let fetchedExternal { externalStorage = fetchedExternal }
            context.markFresh(MobileNasTab.storage.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.storage.load-failed"
            )
            if storage == nil {
                storageError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        storageLoading = false
    }

    var totalStorageBytes: Int64 {
        guard let storage else { return 0 }
        let volumeSum = storage.volumes.compactMap(\.totalBytes).reduce(0, +)
        if volumeSum > 0 { return volumeSum }
        return storage.pools.compactMap(\.totalBytes).reduce(0, +)
    }

    var usedStorageBytes: Int64 {
        guard let storage else { return 0 }
        let volumeSum = storage.volumes.compactMap(\.usedBytes).reduce(0, +)
        if volumeSum > 0 { return volumeSum }
        return storage.pools.compactMap(\.usedBytes).reduce(0, +)
    }

    func loadDiskTestStatus(for disk: NasDisk) async {
        guard disk.supportsSmartTest else { return }
        loadingDiskTestIDs.insert(disk.id)
        defer { loadingDiskTestIDs.remove(disk.id) }
        do {
            let status = try await context.nas.loadDiskTestStatus(disk: disk)
            diskTestStatuses[disk.id] = status
            if status.isRunning {
                startDiskTestPolling(for: disk)
            } else {
                stopDiskTestPolling(for: disk.id)
            }
        } catch {
            // 仅在状态不存在时提示，避免打开弹窗时频繁干扰
            if diskTestStatuses[disk.id] == nil {
                context.toasts.show(
                    MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.storage.smart.load-failed"),
                    kind: .error
                )
            }
        }
    }

    func startDiskTest(for disk: NasDisk, type: NasDiskTestType) async {
        guard disk.supportsSmartTest, !busyDiskTestIDs.contains(disk.id) else { return }
        busyDiskTestIDs.insert(disk.id)
        defer { busyDiskTestIDs.remove(disk.id) }
        do {
            // 仓库内部严格校验硬盘身份并使用原始 `disk.deviceID` 作为 `device` 参数。
            let status = try await context.nas.startDiskTest(diskID: disk.id, type: type)
            diskTestStatuses[disk.id] = status
            let key = type == .quick ? "ios.nas.storage.smart.quick-started" : "ios.nas.storage.smart.extended-started"
            context.toasts.show(L10n.string(key), kind: .success)
            startDiskTestPolling(for: disk)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.storage.smart.start-failed"),
                kind: .error
            )
        }
    }

    func stopDiskTest(for disk: NasDisk) async {
        guard disk.supportsSmartTest, !busyDiskTestIDs.contains(disk.id) else { return }
        busyDiskTestIDs.insert(disk.id)
        defer { busyDiskTestIDs.remove(disk.id) }
        do {
            let status = try await context.nas.stopDiskTest(diskID: disk.id)
            diskTestStatuses[disk.id] = status
            stopDiskTestPolling(for: disk.id)
            context.toasts.show(L10n.string("ios.nas.storage.smart.stopped"), kind: .success)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.storage.smart.stop-failed"),
                kind: .error
            )
        }
    }

    func stopDiskTestPolling(for diskID: String) {
        diskPollingTasks[diskID]?.cancel()
        diskPollingTasks[diskID] = nil
    }

    private func startDiskTestPolling(for disk: NasDisk) {
        guard diskPollingTasks[disk.id] == nil else { return }
        diskPollingTasks[disk.id] = Task { [weak self] in
            while !Task.isCancelled {
                do { try await Task.sleep(for: .seconds(5)) } catch { return }
                guard let self, self.context.isVisible(.nas) else { return }
                if let status = try? await self.context.nas.loadDiskTestStatus(disk: disk) {
                    guard !Task.isCancelled else { return }
                    self.diskTestStatuses[disk.id] = status
                    if !status.isRunning {
                        self.diskPollingTasks[disk.id] = nil
                        return
                    }
                }
            }
        }
    }

    private func stopAllDiskTestPolling() {
        for task in diskPollingTasks.values { task.cancel() }
        diskPollingTasks.removeAll()
    }

    // MARK: - 套件中心

    func loadPackages(silent: Bool) async {
        if !silent || (installedPackages.isEmpty && packageCatalog == nil) {
            packagesLoading = true
        }
        packagesError = nil
        let repo = context.nas
        do {
            async let installedTask = repo.loadPackages()
            async let catalogTask: NasPackageCatalog? = try? await repo.loadPackageCatalog()
            let fetchedInstalled = try await installedTask
            let fetchedCatalog = await catalogTask
            installedPackages = fetchedInstalled
            if let fetchedCatalog { packageCatalog = fetchedCatalog }
            context.markFresh(MobileNasTab.packages.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.packages.load-failed"
            )
            if installedPackages.isEmpty {
                packagesError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        packagesLoading = false
    }

    var allPackageRows: [MobileNasPackageRow] {
        var rowsByID: [String: MobileNasPackageRow] = [:]
        var catalogByPackageID: [String: NasPackageCatalogEntry] = [:]
        for entry in packageCatalog?.entries ?? [] {
            if let existing = catalogByPackageID[entry.packageID] {
                // 优先选择可更新或正式版条目
                if entry.isUpdateAvailable && !existing.isUpdateAvailable {
                    catalogByPackageID[entry.packageID] = entry
                } else if !entry.isBeta && existing.isBeta {
                    catalogByPackageID[entry.packageID] = entry
                }
            } else {
                catalogByPackageID[entry.packageID] = entry
            }
        }
        for pkg in installedPackages {
            rowsByID[pkg.id] = MobileNasPackageRow(
                id: pkg.id,
                name: pkg.name,
                installed: pkg,
                catalog: catalogByPackageID[pkg.id]
            )
        }
        for (pkgID, entry) in catalogByPackageID where rowsByID[pkgID] == nil {
            rowsByID[pkgID] = MobileNasPackageRow(
                id: pkgID,
                name: entry.name,
                installed: nil,
                catalog: entry
            )
        }
        return rowsByID.values.sorted { lhs, rhs in
            if lhs.isUpdateAvailable != rhs.isUpdateAvailable { return lhs.isUpdateAvailable }
            if lhs.isInstalled != rhs.isInstalled { return lhs.isInstalled }
            return lhs.name.localizedStandardCompare(rhs.name) == .orderedAscending
        }
    }

    var filteredPackageRows: [MobileNasPackageRow] {
        MobileNasPackageFilter.filter(
            rows: allPackageRows,
            filter: packageFilter,
            query: packageSearchQuery
        )
    }

    func activePackageOperations() -> [MobilePackageOperationState] {
        packageManager.operations(for: context.id)
    }

    func packageOperation(for packageID: String) -> MobilePackageOperationState? {
        packageManager.state(for: context.id, packageID: packageID)
    }

    func controlPackage(_ package: NasPackage, action: NasPackageAction) async {
        guard !busyPackageIDs.contains(package.id) else { return }
        busyPackageIDs.insert(package.id)
        defer { busyPackageIDs.remove(package.id) }
        do {
            try await context.nas.controlPackage(id: package.id, action: action)
            await loadPackages(silent: true)
            let key: String
            switch action {
            case .start: key = "ios.nas.packages.toast.started"
            case .stop: key = "ios.nas.packages.toast.stopped"
            case .uninstall: key = "ios.nas.packages.toast.uninstalled"
            case .upgrade: key = "ios.nas.packages.op.succeeded"
            }
            context.toasts.show(L10n.string(key, package.name), kind: .success)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.packages.control-failed"),
                kind: .error
            )
        }
    }

    func startInstallOrUpgrade(row: MobileNasPackageRow) {
        guard let catalog = row.catalog else {
            context.toasts.show(L10n.string("ios.nas.packages.catalog-unavailable"), kind: .error)
            return
        }
        let fallbackRepo = context.nas
        let driver = DsmNasPackageOperationDriver { [weak context, fallbackRepo] in
            // 路由热切换时优先获取最新仓库实例，工作区释放时安全回退
            context?.nas ?? fallbackRepo
        }
        packageManager.startOperation(
            profileID: context.id,
            packageID: row.id,
            packageName: row.name,
            catalogID: catalog.id,
            previousVersion: row.installed?.version,
            targetVersion: catalog.version,
            startAfterInstall: true,
            driver: driver
        ) { [weak self] finalState in
            guard let self else { return }
            switch finalState.phase {
            case .succeeded:
                let key = finalState.isUpgrade ? "ios.nas.packages.toast.upgraded" : "ios.nas.packages.toast.installed"
                self.context.toasts.show(L10n.string(key, finalState.packageName), kind: .success)
                Task { await self.loadPackages(silent: true) }
            case .failed:
                self.context.toasts.show(
                    finalState.errorMessage ?? L10n.string("ios.nas.packages.op.failed-generic"),
                    kind: .error
                )
                Task { await self.loadPackages(silent: true) }
            case .cancelled:
                self.context.toasts.show(L10n.string("ios.nas.packages.toast.cancelled", finalState.packageName), kind: .info)
            default:
                break
            }
        }
    }

    // MARK: - 计划任务

    func loadTasks(silent: Bool) async {
        if !silent || scheduledTasks.isEmpty {
            tasksLoading = true
        }
        tasksError = nil
        do {
            scheduledTasks = try await context.nas.loadScheduledTasks()
            context.markFresh(MobileNasTab.tasks.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.tasks.load-failed"
            )
            if scheduledTasks.isEmpty {
                tasksError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        tasksLoading = false
    }

    func setTaskEnabled(_ task: NasScheduledTask, enabled: Bool) async {
        guard !busyTaskIDs.contains(task.id) else { return }
        busyTaskIDs.insert(task.id)
        defer { busyTaskIDs.remove(task.id) }
        let driver = DsmNasScheduledTaskControlDriver { [context] in context.nas }
        do {
            let updatedList = try await MobileScheduledTaskToggleCoordinator.setEnabled(
                task: task,
                enabled: enabled,
                driver: driver
            )
            scheduledTasks = updatedList
            context.markFresh(MobileNasTab.tasks.freshnessKey)
            let key = enabled ? "ios.nas.tasks.toast.enabled" : "ios.nas.tasks.toast.disabled"
            context.toasts.show(L10n.string(key, task.name), kind: .success)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.tasks.error.toggle-failed"),
                kind: .error
            )
            await loadTasks(silent: true)
        }
    }

    func runTask(_ task: NasScheduledTask) async {
        guard let numericID = Int(task.id), !busyTaskIDs.contains(task.id) else { return }
        busyTaskIDs.insert(task.id)
        defer { busyTaskIDs.remove(task.id) }
        do {
            try await context.nas.runScheduledTask(id: numericID, realOwner: task.realOwner)
            context.toasts.show(L10n.string("ios.nas.tasks.toast.run-sent", task.name), kind: .success)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.tasks.error.run-failed"),
                kind: .error
            )
        }
    }

    // MARK: - 用户管理

    func loadUsers(silent: Bool) async {
        if !silent || accountDirectory == nil {
            usersLoading = true
        }
        usersError = nil
        do {
            accountDirectory = try await context.nas.loadAccountsAndGroups()
            context.markFresh(MobileNasTab.users.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.users.load-failed"
            )
            if accountDirectory == nil {
                usersError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        usersLoading = false
    }

    var filteredUsers: [NasAccount] {
        let users = accountDirectory?.users ?? []
        let query = userSearchQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let filtered: [NasAccount]
        if query.isEmpty {
            filtered = users
        } else {
            filtered = users.filter { user in
                user.name.lowercased().contains(query)
                    || (user.description ?? "").lowercased().contains(query)
                    || (user.email ?? "").lowercased().contains(query)
            }
        }
        return filtered.sorted { lhs, rhs in
            lhs.name.localizedStandardCompare(rhs.name) == .orderedAscending
        }
    }

    var availableGroups: [NasAccount] {
        (accountDirectory?.groups ?? []).sorted {
            $0.name.localizedStandardCompare($1.name) == .orderedAscending
        }
    }

    func isCurrentUser(_ user: NasAccount) -> Bool {
        guard let currentUsername else { return false }
        return user.name.caseInsensitiveCompare(currentUsername) == .orderedSame
    }

    func toggleUserEnabled(_ user: NasAccount, enabled: Bool) async {
        guard !isCurrentUser(user), !busyUserNames.contains(user.name) else { return }
        busyUserNames.insert(user.name)
        defer { busyUserNames.remove(user.name) }
        let draft = NasAccountDraft(
            originalName: user.name,
            name: user.name,
            description: user.description ?? "",
            email: user.email ?? "",
            isExpired: !enabled,
            groups: user.groups
        )
        do {
            try await context.nas.saveAccount(draft)
            await loadUsers(silent: true)
            let key = enabled ? "ios.nas.users.toast.enabled" : "ios.nas.users.toast.disabled"
            context.toasts.show(L10n.string(key, user.name), kind: .success)
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.users.error.save-failed"),
                kind: .error
            )
        }
    }

    func saveUser(_ draft: NasAccountDraft) async -> Bool {
        let keyName = draft.originalName ?? draft.name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !keyName.isEmpty, !busyUserNames.contains(keyName) else { return false }
        busyUserNames.insert(keyName)
        defer { busyUserNames.remove(keyName) }
        do {
            try await context.nas.saveAccount(draft)
            await loadUsers(silent: true)
            let toastKey = draft.originalName == nil ? "ios.nas.users.toast.created" : "ios.nas.users.toast.updated"
            context.toasts.show(L10n.string(toastKey, keyName), kind: .success)
            return true
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.users.error.save-failed"),
                kind: .error
            )
            return false
        }
    }

    func resetPassword(for user: NasAccount, newPassword: String, confirmation: String) async -> Bool {
        guard !newPassword.isEmpty, newPassword == confirmation else {
            context.toasts.show(L10n.string("ios.nas.users.error.password-mismatch"), kind: .error)
            return false
        }
        let draft = NasAccountDraft(
            originalName: user.name,
            name: user.name,
            description: user.description ?? "",
            email: user.email ?? "",
            isExpired: user.isExpired,
            groups: user.groups,
            password: newPassword,
            passwordConfirmation: confirmation
        )
        busyUserNames.insert(user.name)
        defer { busyUserNames.remove(user.name) }
        do {
            try await context.nas.saveAccount(draft)
            context.toasts.show(L10n.string("ios.nas.users.toast.password-reset", user.name), kind: .success)
            return true
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.users.error.password-failed"),
                kind: .error
            )
            return false
        }
    }

    func deleteUser(_ user: NasAccount) async {
        guard user.canDelete, !isCurrentUser(user), !busyUserNames.contains(user.name) else { return }
        busyUserNames.insert(user.name)
        defer { busyUserNames.remove(user.name) }
        do {
            let result = try await context.nas.deleteAccountResult(name: user.name)
            await loadUsers(silent: true)
            switch result.status {
            case .confirmedSuccess:
                context.toasts.show(L10n.string("ios.nas.users.toast.deleted", user.name), kind: .success)
            case .permissionDenied:
                context.toasts.show(L10n.string("ios.nas.error.permission-denied"), kind: .error)
            default:
                context.toasts.show(L10n.string("ios.nas.users.error.delete-failed"), kind: .error)
            }
        } catch {
            context.toasts.show(
                MobileNasMetricFormatter.userSafeMessage(for: error, fallbackKey: "ios.nas.users.error.delete-failed"),
                kind: .error
            )
        }
    }

    // MARK: - 系统日志

    func loadLogs(silent: Bool) async {
        if !silent || logEntries.isEmpty {
            logsLoading = true
        }
        logsError = nil
        do {
            // 一次拉取充足条数（上限 500），支持多维本地筛选与搜索。
            let page = try await context.nas.loadLogs(offset: 0, limit: 500)
            logEntries = page.entries
            logsTotal = page.total
            context.markFresh(MobileNasTab.logs.freshnessKey)
        } catch is CancellationError {
            return
        } catch {
            let message = MobileNasMetricFormatter.userSafeMessage(
                for: error,
                fallbackKey: "ios.nas.logs.load-failed"
            )
            if logEntries.isEmpty {
                logsError = message
            } else if !silent {
                context.toasts.show(message, kind: .error)
            }
        }
        logsLoading = false
    }

    var logSeverityCounts: MobileNasLogSeverityCounts {
        MobileNasLogFilter.severityCounts(
            entries: logEntries,
            timeRange: logTimeRange,
            query: logSearchQuery
        )
    }

    var filteredLogs: [NasLogEntry] {
        MobileNasLogFilter.filter(
            entries: logEntries,
            timeRange: logTimeRange,
            severity: logSeverity,
            query: logSearchQuery
        )
    }
}
