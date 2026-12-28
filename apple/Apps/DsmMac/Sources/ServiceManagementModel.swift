import DsmCore
import Foundation
import Observation
import DsmLocalization

actor UnavailableServiceManagementRepository: ServiceManagementRepository {
    private func unavailable() -> AppError {
        AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("ui.2096260091060844")
        )
    }

    func loadDownloadStation() async throws -> DownloadStationSnapshot { throw unavailable() }
    func createDownloadTask(uri: String, destination: String?) async throws { throw unavailable() }
    func createDownloadTask(
        fileURL: URL,
        destination: String?,
        unzipPassword: String?
    ) async throws {
        throw unavailable()
    }
    func loadDownloadStationSettings() async throws -> DownloadStationSettings {
        throw unavailable()
    }
    func saveDownloadStationSettings(_ settings: DownloadStationSettings) async throws {
        throw unavailable()
    }
    func controlDownloadTasks(ids: [String], action: DownloadStationTaskAction) async throws {
        throw unavailable()
    }
    func deleteDownloadTasks(ids: [String], removeData: Bool) async throws { throw unavailable() }
    func loadContainerManager() async throws -> ContainerManagerSnapshot { throw unavailable() }
    func controlContainers(ids: [String], action: ContainerAction) async throws {
        throw unavailable()
    }
    func deleteContainers(ids: [String]) async throws { throw unavailable() }
    func searchContainerImages(query: String) async throws -> [ContainerRegistryImage] {
        throw unavailable()
    }
    func loadContainerImageTags(repository: String) async throws -> [String] {
        throw unavailable()
    }
    func pullContainerImage(repository: String, tag: String) async throws { throw unavailable() }
    func deleteContainerImages(ids: [String]) async throws { throw unavailable() }
    func createContainerNetwork(_ configuration: ContainerNetworkCreation) async throws { throw unavailable() }
    func deleteContainerNetworks(ids: [String]) async throws { throw unavailable() }
    func loadVirtualMachineManager() async throws -> VirtualMachineManagerSnapshot {
        throw unavailable()
    }
    func createVirtualMachine(_ configuration: VirtualMachineCreation) async throws {
        throw unavailable()
    }
    func updateVirtualMachine(
        id: String,
        configuration: VirtualMachineUpdate
    ) async throws {
        throw unavailable()
    }
    func openVirtualMachineConsole(id: String) async throws -> VirtualMachineConsoleSession {
        throw unavailable()
    }
    func controlVirtualMachines(ids: [String], action: VirtualMachinePowerAction) async throws {
        throw unavailable()
    }
    func deleteVirtualMachines(ids: [String]) async throws { throw unavailable() }
    func updateVirtualMachineNetwork(
        id: String,
        configuration: VirtualMachineNetworkUpdate
    ) async throws {
        throw unavailable()
    }
    func deleteVirtualMachineNetworks(ids: [String]) async throws { throw unavailable() }
    func deleteVirtualMachineImages(ids: [String]) async throws { throw unavailable() }
}

@MainActor
@Observable
final class ServiceManagementModel {
    enum Module: CaseIterable, Hashable {
        case downloads
        case containers
        case virtualMachines
    }

    private(set) var downloads: DownloadStationSnapshot?
    private(set) var downloadsLoadFailed = false
    private var isRefreshingDownloads = false
    private var downloadsRevision = 0
    private(set) var containers: ContainerManagerSnapshot?
    var containerStatsByName: [String: ContainerLiveStat] = [:]
    private(set) var virtualMachines: VirtualMachineManagerSnapshot?
    private(set) var isLoading = false
    private(set) var isPerformingAction = false
    var enabledModules = Set(Module.allCases)
    private var consoleGeneration = UUID()
    @ObservationIgnored private var consoleSessions: [UUID: VirtualMachineConsoleSession] = [:]
    @ObservationIgnored private var consoleWindows: [UUID: @MainActor () -> Void] = [:]
    var message: String?
    var messageIsError = false
    var downloadSelection: Set<String> = []
    var containerSelection: Set<String> = []
    var imageSelection: Set<String> = []
    private var imageDeletionReviewIDs: Set<String> = []
    var canReviewImageDeletion: Bool { !imageDeletionReviewIDs.isEmpty && !isPerformingAction }
    var canDeleteImages: Bool {
        guard !isPerformingAction, imageDeletionReviewIDs.isEmpty, !imageSelection.isEmpty,
              let images = containers?.images else { return false }
        let selected = images.filter { imageSelection.contains($0.id) }
        return selected.count == imageSelection.count && selected.allSatisfy { $0.sourceImageID != nil && !$0.isInUse }
    }
    var networkSelection: Set<String> = []
    var virtualMachineSelection: Set<String> = []
    var virtualMachineNetworkSelection: Set<String> = []
    var virtualMachineImageSelection: Set<String> = []

    @ObservationIgnored let repository: any ServiceManagementRepository
    @ObservationIgnored let imagePulls: ContainerImagePullModel
    @ObservationIgnored private let fileRepository: (any FileRepository)?
    @ObservationIgnored private var loadedModules: Set<Module> = []

    init(
        repository: any ServiceManagementRepository = UnavailableServiceManagementRepository(),
        fileRepository: (any FileRepository)? = nil
    ) {
        self.repository = repository
        self.fileRepository = fileRepository
        self.imagePulls = ContainerImagePullModel(repository: repository)
    }

    func setEnabledModules(_ modules: Set<Module>) {
        enabledModules = modules
        loadedModules.formIntersection(modules)
        if !modules.contains(.downloads) {
            downloadsRevision += 1
            downloads = nil
            downloadsLoadFailed = false
            downloadSelection = []
        }
        if !modules.contains(.containers) {
            imagePulls.deactivate()
            containers = nil
            containerSelection = []; imageSelection = []; networkSelection = []
        }
        if !modules.contains(.virtualMachines) {
            closeVirtualMachineConsoles()
            virtualMachines = nil
            virtualMachineSelection = []; virtualMachineNetworkSelection = []; virtualMachineImageSelection = []
        }
    }

    func activate(_ module: Module, force: Bool = false) async {
        guard enabledModules.contains(module) else { return }
        message = nil
        guard force || !loadedModules.contains(module) else { return }
        if module == .downloads { downloadsRevision += 1 }
        let downloadRevision = downloadsRevision
        isLoading = true
        do {
            switch module {
            case .downloads:
                let value = try await repository.loadDownloadStation()
                if enabledModules.contains(module), !Task.isCancelled, downloadsRevision == downloadRevision {
                    downloads = value
                    downloadsLoadFailed = false
                    downloadSelection.formIntersection(Set(value.tasks.map(\.id)))
                }
            case .containers:
                let value = try await repository.loadContainerManager()
                if enabledModules.contains(module), !Task.isCancelled { containers = value }
            case .virtualMachines:
                let value = try await repository.loadVirtualMachineManager()
                if enabledModules.contains(module), !Task.isCancelled { virtualMachines = value }
            }
            if enabledModules.contains(module), !Task.isCancelled { loadedModules.insert(module) }
            isLoading = false
        } catch {
            isLoading = false
            if module == .downloads, !(error is CancellationError) { downloadsLoadFailed = true }
            show(error)
        }
    }

    /// 页面在前台时更新，只读取任务；失败时保留最后一次结果与操作反馈。
    func refreshDownloads() async {
        guard enabledModules.contains(.downloads), !isLoading, !isPerformingAction,
              !isRefreshingDownloads else { return }
        isRefreshingDownloads = true
        let revision = downloadsRevision
        defer { isRefreshingDownloads = false }
        do {
            let snapshot = try await repository.loadDownloadStation()
            guard enabledModules.contains(.downloads), !Task.isCancelled, !isPerformingAction,
                  !isLoading, downloadsRevision == revision else { return }
            downloads = snapshot
            downloadsLoadFailed = false
            downloadSelection.formIntersection(Set(snapshot.tasks.map(\.id)))
        } catch {
            if enabledModules.contains(.downloads), !Task.isCancelled, downloadsRevision == revision {
                downloadsLoadFailed = true
            }
        }
    }

    func loadDownloadSearchCatalog() async throws -> DownloadBTSearchCatalog {
        guard enabledModules.contains(.downloads), downloads?.hasBTSearch == true else { throw CancellationError() }
        return try await repository.loadDownloadBTSearchCatalog()
    }

    func searchDownloads(_ request: DownloadBTSearchRequest, catalog: DownloadBTSearchCatalog?) async throws -> [DownloadBTSearchResult] {
        guard enabledModules.contains(.downloads), downloads?.hasBTSearch == true else { throw CancellationError() }
        guard let catalog,
              request.categoryID == nil || catalog.categories.contains(where: { $0.id == request.categoryID }) else {
            throw AppError(category: .conflict, isRetryable: false,
                safeUserMessage: L10n.string("mobile.downloads.bt-search.catalog.error"))
        }
        if case let .selected(ids) = request.moduleScope {
            guard !ids.isEmpty, Set(ids).isSubset(of: Set(catalog.modules.map(\.id))) else {
                throw AppError(category: .conflict, isRetryable: false,
                    safeUserMessage: L10n.string("mobile.downloads.bt-search.provider.empty-selection"))
            }
        }
        return try await repository.searchDownloadBT(request)
    }

    func createDownload(uri: String, destination: String?) async -> Bool {
        await perform(module: .downloads, success: L10n.string("ui.39d5a540439cf47a")) {
            try await self.repository.createDownloadTask(uri: uri, destination: destination)
        }
    }

    func createDownload(
        fileURL: URL,
        destination: String?,
        unzipPassword: String?
    ) async -> Bool {
        await perform(module: .downloads, success: L10n.string("ui.39d5a540439cf47a")) {
            try await self.repository.createDownloadTask(
                fileURL: fileURL,
                destination: destination,
                unzipPassword: unzipPassword
            )
        }
    }

    func loadDownloadSettings() async throws -> DownloadStationSettings {
        guard enabledModules.contains(.downloads) else { throw CancellationError() }
        return try await repository.loadDownloadStationSettings()
    }

    func saveDownloadSettings(_ settings: DownloadStationSettings) async -> Bool {
        await perform(module: .downloads, success: L10n.string("ui.a2d1cb440a90d59f")) {
            try await self.repository.saveDownloadStationSettings(settings)
        }
    }

    func loadDownloadDestinationFolders(in path: String?) async throws -> [FileItem] {
        guard enabledModules.contains(.downloads) else { throw CancellationError() }
        return try await loadNasItems(in: path, foldersOnly: true)
    }

    func loadNasItems(in path: String?, foldersOnly: Bool) async throws -> [FileItem] {
        guard let fileRepository else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("ui.5c35b65dfdeab500")
            )
        }

        var items: [FileItem] = []
        var offset = 0
        while true {
            let page = if let path {
                try await fileRepository.listFolder(path: path, offset: offset, limit: 500)
            } else {
                try await fileRepository.listShares(offset: offset, limit: 500)
            }
            if foldersOnly {
                items.append(contentsOf: page.items.filter(\.isDirectory))
            } else {
                items.append(contentsOf: page.items)
            }
            guard page.hasMore else { break }
            let nextOffset = page.offset + page.items.count
            guard nextOffset > offset else { break }
            offset = nextOffset
        }

        return items.sorted { lhs, rhs in
            if lhs.isDirectory != rhs.isDirectory { return lhs.isDirectory }
            return lhs.name.localizedStandardCompare(rhs.name) == .orderedAscending
        }
    }

    var supportsDownloadFinishSeeding: Bool {
        repository.supportsDownloadFinishSeeding
    }

    static func supportsDownloadAction(
        _ action: DownloadStationTaskAction,
        task: DownloadStationTask,
        supportsFinishSeeding: Bool = false
    ) -> Bool {
        let status = task.status.trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
            .replacingOccurrences(of: "-", with: "_")
            .replacingOccurrences(of: " ", with: "_")
        switch action {
        case .resume:
            return status == "paused"
        case .pause:
            return ["waiting", "downloading", "uploading", "seeding", "checking", "hash_checking", "filehosting_waiting", "extracting"].contains(status)
        case .finish:
            guard supportsFinishSeeding, status == "seeding" else { return false }
            return task.downloadedBytes.map { $0 > 0 } ?? true
        }
    }

    func canControlDownloads(_ action: DownloadStationTaskAction) -> Bool {
        !isPerformingAction && !downloadActionIDs(action).isEmpty
    }

    func downloadActionIDs(_ action: DownloadStationTaskAction) -> [String] {
        (downloads?.tasks ?? []).filter {
            downloadSelection.contains($0.id)
                && Self.supportsDownloadAction(
                    action,
                    task: $0,
                    supportsFinishSeeding: supportsDownloadFinishSeeding
                )
        }.map(\.id)
    }

    func controlDownloads(
        _ action: DownloadStationTaskAction,
        confirmedIDs: Set<String>? = nil
    ) async -> Bool {
        if let confirmedIDs {
            let eligibleIDs = Set(downloadActionIDs(action))
            guard !confirmedIDs.isEmpty, confirmedIDs == eligibleIDs else {
                message = L10n.string("download.workspace.selection-changed")
                messageIsError = true
                return false
            }
        }
        let ids = downloadActionIDs(action)
        guard !ids.isEmpty else { return false }
        return await perform(module: .downloads, success: downloadActionMessage(action)) {
            try await self.repository.controlDownloadTasks(ids: ids, action: action)
        }
    }

    func deleteDownloads(forceComplete: Bool, confirmedIDs: Set<String>? = nil) async -> Bool {
        if let confirmedIDs {
            let currentIDs = Set(downloads?.tasks.map(\.id) ?? [])
            guard !confirmedIDs.isEmpty, confirmedIDs == downloadSelection,
                  confirmedIDs.isSubset(of: currentIDs) else {
                message = L10n.string("download.workspace.selection-changed")
                messageIsError = true
                return false
            }
        }
        let ids = Array(downloadSelection)
        let statusPrefix = forceComplete ? "download-task.finish-incomplete" : "download-task.delete"
        let succeeded = await performDeletion(
            module: .downloads,
            successKey: "\(statusPrefix).completed",
            statusKeyPrefix: statusPrefix,
            operation: {
                try await self.repository.deleteDownloadTasksResult(
                    ids: ids,
                    // 共享协议保留旧参数名以兼容已有调用；实际语义是 force_complete，不是删除数据。
                    removeData: forceComplete
                )
            },
            isVerified: {
                guard let tasks = self.downloads?.tasks else { return false }
                let remaining = Set(tasks.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            downloadSelection.removeAll()
        } else if let tasks = downloads?.tasks {
            downloadSelection.formIntersection(Set(tasks.map(\.id)))
        }
        return succeeded
    }

    func controlContainers(_ action: ContainerAction, confirmedIDs: Set<String>? = nil) async -> Bool {
        if let confirmedIDs, confirmedIDs != containerSelection || confirmedIDs.isEmpty {
            message = L10n.string("container.control.changed")
            messageIsError = true
            return false
        }
        let ids = Array(containerSelection)
        return await perform(module: .containers, success: containerActionMessage(action)) {
            try await self.repository.controlContainers(ids: ids, action: action)
        }
    }

    func deleteContainers() async -> Bool {
        let ids = Array(containerSelection)
        let succeeded = await performDeletion(
            module: .containers,
            successKey: "container.delete.completed",
            statusKeyPrefix: "container.delete",
            operation: {
                try await self.repository.deleteContainersResult(ids: ids)
            },
            isVerified: {
                guard let containers = self.containers?.containers else { return false }
                let remaining = Set(containers.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            containerSelection.removeAll()
        } else if let containers = containers?.containers {
            containerSelection.formIntersection(Set(containers.map(\.id)))
        }
        return succeeded
    }

    func searchImages(query: String) async throws -> [ContainerRegistryImage] {
        try await repository.searchContainerImages(query: query)
    }

    func loadImageTags(repositoryName: String) async throws -> [String] {
        try await repository.loadContainerImageTags(repository: repositoryName)
    }

    func clearMessage() {
        message = nil
        messageIsError = false
    }

    func deleteImages(confirmedIDs: Set<String>? = nil) async -> Bool {
        guard canDeleteImages, confirmedIDs == nil || confirmedIDs == imageSelection else {
            message = L10n.string("container-image.delete.selection-changed"); messageIsError = true
            return false
        }
        return await performImageDeletion(ids: imageSelection, reviewOnly: false)
    }

    func reviewImageDeletion() async -> Bool {
        guard canReviewImageDeletion else { return false }
        return await performImageDeletion(ids: imageDeletionReviewIDs, reviewOnly: true)
    }

    private func performImageDeletion(ids: Set<String>, reviewOnly: Bool) async -> Bool {
        guard enabledModules.contains(.containers), !isPerformingAction else { return false }
        // 异常退出也不让未知写入变成可再次提交；独立核查方法从不调用删除。
        imageDeletionReviewIDs = ids
        let succeeded = await performDeletion(
            module: .containers,
            successKey: "container-image.delete.completed",
            statusKeyPrefix: "container-image.delete",
            operation: {
                let result: MutationResult
                if reviewOnly { result = try await self.repository.reviewContainerImageDeletion(ids: ids.sorted()) }
                else { result = try await self.repository.deleteContainerImagesResult(ids: ids.sorted()) }
                if result.status == .confirmedSuccess || (!reviewOnly && (!result.submitted || result.counts.unknown == 0)) {
                    self.imageDeletionReviewIDs.removeAll()
                }
                return result
            },
            // 仅采用仓库的标签级回查；旧选择 ID 消失可能只是标签指向了另一个镜像。
            isVerified: { false }
        )
        if succeeded {
            imageSelection.removeAll()
        } else if let images = containers?.images {
            imageSelection.formIntersection(Set(images.map(\.id)))
        }
        return succeeded
    }

    func createNetwork(_ configuration: ContainerNetworkCreation) async -> Bool {
        guard containers?.canCreateNetworks == true else {
            message = L10n.string("container.network.creation.unavailable")
            messageIsError = true
            return false
        }
        return await perform(module: .containers, success: L10n.string("ui.61d332338cf142a9")) {
            try await self.repository.createContainerNetwork(configuration)
        }
    }

    var canDeleteNetworks: Bool {
        guard !networkSelection.isEmpty, !isPerformingAction, let networks = containers?.networks else { return false }
        return networkSelection.allSatisfy { id in
            networks.contains { $0.id == id && $0.connectedContainerCount == 0 && !["bridge", "host", "none"].contains($0.name) }
        }
    }

    func deleteNetworks() async -> Bool {
        guard canDeleteNetworks else { return false }
        let ids = Array(networkSelection)
        let succeeded = await performDeletion(
            module: .containers,
            successKey: "container-network.delete.completed",
            statusKeyPrefix: "container-network.delete",
            operation: {
                try await self.repository.deleteContainerNetworksResult(ids: ids)
            },
            isVerified: {
                guard let networks = self.containers?.networks else { return false }
                let remaining = Set(networks.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            networkSelection.removeAll()
        } else if let networks = containers?.networks {
            networkSelection.formIntersection(Set(networks.map(\.id)))
        }
        return succeeded
    }

    func controlVirtualMachines(_ action: VirtualMachinePowerAction, confirmedIDs: [String]? = nil) async -> Bool {
        if let confirmedIDs, Set(confirmedIDs) != virtualMachineSelection {
            message = L10n.string("virtual-machine.power.target-changed")
            messageIsError = true
            return false
        }
        let ids = confirmedIDs ?? Array(virtualMachineSelection)
        let unverifiedMessage = L10n.string("virtual-machine.power.unverified")
        let supportsTransitionPolling = action == .shutdown || action == .powerOn || action == .powerOff
        return await perform(module: .virtualMachines, success: virtualMachineActionMessage(action)) {
            do {
                try await self.repository.controlVirtualMachines(ids: ids, action: action)
            } catch let error as AppError where supportsTransitionPolling && error.safeUserMessage == unverifiedMessage {
                // 正常关机或开机属于异步系统操作，指令已被 NAS 接受，短暂轮询只读状态等待过渡完成，不重复发送电源指令。
                for _ in 0..<20 {
                    try await Task.sleep(for: .milliseconds(1500))
                    try Task.checkCancellation()
                    do {
                        try await self.repository.controlVirtualMachines(ids: ids, action: action)
                        return
                    } catch let retryError as AppError where retryError.safeUserMessage == unverifiedMessage {
                        continue
                    }
                }
                throw AppError(
                    category: .conflict,
                    isRetryable: true,
                    safeUserMessage: L10n.string("virtual-machine.power.inProgress")
                )
            }
        }
    }

    func createVirtualMachine(_ configuration: VirtualMachineCreation) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("ui.e85fb3219f35e4d9")) {
            try await self.repository.createVirtualMachine(configuration)
        }
    }

    func updateVirtualMachine(
        id: String,
        configuration: VirtualMachineUpdate
    ) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("ui.7a5aa7a5b63ab45d")) {
            try await self.repository.updateVirtualMachine(id: id, configuration: configuration)
        }
    }

    func openVirtualMachineConsole(id: String) async -> VirtualMachineConsoleSession? {
        guard enabledModules.contains(.virtualMachines), !isPerformingAction else { return nil }
        let generation = consoleGeneration
        isPerformingAction = true
        message = nil
        defer { isPerformingAction = false }
        do {
            let session = try await repository.openVirtualMachineConsole(id: id)
            guard !Task.isCancelled, generation == consoleGeneration, enabledModules.contains(.virtualMachines) else {
                await session.transport.close(); return nil
            }
            consoleSessions[session.id] = session
            return session
        } catch {
            if generation == consoleGeneration { show(error) }
            return nil
        }
    }

    @discardableResult func registerConsoleWindow(_ session: VirtualMachineConsoleSession, close: @escaping @MainActor () -> Void) -> Bool {
        guard consoleSessions[session.id] != nil else { close(); return false }
        consoleWindows[session.id] = close
        return true
    }
    func releaseConsole(_ id: UUID) {
        consoleWindows[id] = nil
        if let session = consoleSessions.removeValue(forKey: id) { Task { await session.transport.close() } }
    }
    func closeVirtualMachineConsoles() {
        consoleGeneration = UUID()
        let windows = consoleWindows.values, sessions = consoleSessions.values
        consoleWindows = [:]; consoleSessions = [:]
        for close in windows { close() }
        for session in sessions { Task { await session.transport.close() } }
    }

    func deleteVirtualMachines() async -> Bool {
        let ids = Array(virtualMachineSelection)
        let succeeded = await performDeletion(
            module: .virtualMachines,
            successKey: "virtual-machine.delete.completed",
            statusKeyPrefix: "virtual-machine.delete",
            operation: {
                try await self.repository.deleteVirtualMachinesResult(ids: ids)
            },
            isVerified: {
                guard let machines = self.virtualMachines?.machines else { return false }
                let remaining = Set(machines.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            virtualMachineSelection.removeAll()
        } else if let machines = virtualMachines?.machines {
            virtualMachineSelection.formIntersection(Set(machines.map(\.id)))
        }
        return succeeded
    }

    func updateVirtualMachineNetwork(
        id: String,
        configuration: VirtualMachineNetworkUpdate
    ) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("ui.a6f14bc31d9a9865")) {
            try await self.repository.updateVirtualMachineNetwork(
                id: id,
                configuration: configuration
            )
        }
    }

    func deleteVirtualMachineNetworks() async -> Bool {
        let ids = Array(virtualMachineNetworkSelection)
        let succeeded = await performDeletion(
            module: .virtualMachines,
            successKey: "virtual-machine-network.delete.completed",
            statusKeyPrefix: "virtual-machine-network.delete",
            operation: {
                try await self.repository.deleteVirtualMachineNetworksResult(ids: ids)
            },
            isVerified: {
                guard let networks = self.virtualMachines?.networks else { return false }
                let remaining = Set(networks.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            virtualMachineNetworkSelection.removeAll()
        } else if let networks = virtualMachines?.networks {
            virtualMachineNetworkSelection.formIntersection(Set(networks.map(\.id)))
        }
        return succeeded
    }

    func deleteVirtualMachineImages() async -> Bool {
        let ids = Array(virtualMachineImageSelection)
        let succeeded = await performDeletion(
            module: .virtualMachines,
            successKey: "virtual-machine-image.delete.completed",
            statusKeyPrefix: "virtual-machine-image.delete",
            operation: {
                try await self.repository.deleteVirtualMachineImagesResult(ids: ids)
            },
            isVerified: {
                guard let images = self.virtualMachines?.images else { return false }
                let remaining = Set(images.map(\.id))
                return ids.allSatisfy { !remaining.contains($0) }
            }
        )
        if succeeded {
            virtualMachineImageSelection.removeAll()
        } else if let images = virtualMachines?.images {
            virtualMachineImageSelection.formIntersection(Set(images.map(\.id)))
        }
        return succeeded
    }

    func perform(
        module: Module,
        success: String,
        operation: () async throws -> Void
    ) async -> Bool {
        guard enabledModules.contains(module), !isPerformingAction else { return false }
        if module == .downloads { downloadsRevision += 1 }
        isPerformingAction = true
        message = nil
        do {
            try await operation()
            await activate(module, force: true)
            isPerformingAction = false
            message = success
            messageIsError = false
            return true
        } catch {
            isPerformingAction = false
            show(error)
            return false
        }
    }

    private func performDeletion(
        module: Module,
        successKey: String,
        statusKeyPrefix: String,
        operation: () async throws -> MutationResult,
        isVerified: () -> Bool
    ) async -> Bool {
        guard enabledModules.contains(module), !isPerformingAction else { return false }
        if module == .downloads { downloadsRevision += 1 }
        isPerformingAction = true
        message = nil
        do {
            let result = try await operation()
            if result.requiresRefresh || result.status == .confirmedSuccess {
                await activate(module, force: true)
            }
            isPerformingAction = false
            // VMM 的清单消失不能证明本次写入已被接受；最终结果由仓库持有的回执决定。
            let canConfirmFromRefresh = module != .virtualMachines && result.submitted && result.counts.failed == 0
                && [.submittedButUnverified, .cancellationRequestedAfterSubmission, .partialSuccess].contains(result.status)
            if result.status == .confirmedSuccess || (canConfirmFromRefresh && isVerified()) {
                message = L10n.string(successKey)
                messageIsError = false
                return true
            }
            let feedback = Self.deletionFeedback(
                for: result.status,
                keyPrefix: statusKeyPrefix
            )
            message = L10n.string(feedback.resourceKey)
            messageIsError = feedback.isError
            return false
        } catch {
            isPerformingAction = false
            show(error)
            return false
        }
    }

    struct DeletionFeedback: Equatable {
        let resourceKey: String
        let isError: Bool
    }

    static func deletionFeedback(
        for status: MutationResultStatus,
        keyPrefix: String
    ) -> DeletionFeedback {
        switch status {
        case .confirmedSuccess:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).completed",
                isError: false
            )
        case .cancelledBeforeSubmission:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).cancelled",
                isError: false
            )
        case .submittedButUnverified, .cancellationRequestedAfterSubmission:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).unverified",
                isError: true
            )
        case .partialSuccess:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).partial",
                isError: true
            )
        case .permissionDenied:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).permission-denied",
                isError: true
            )
        case .unsupported:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).unsupported",
                isError: true
            )
        case .confirmedFailure:
            DeletionFeedback(
                resourceKey: "\(keyPrefix).failed",
                isError: true
            )
        }
    }

    func show(_ error: Error) {
        if let error = error as? AppError {
            message = error.safeUserMessage
        } else {
            message = L10n.string("ui.07c3ca42af19db4f")
        }
        messageIsError = true
    }

    private func downloadActionMessage(_ action: DownloadStationTaskAction) -> String {
        switch action {
        case .pause: L10n.string("ui.e92d259b77a73203")
        case .resume: L10n.string("ui.d2dfb94bf1fdb4e6")
        case .finish: L10n.string("ui.287d24db8dad0fa3")
        }
    }

    private func containerActionMessage(_ action: ContainerAction) -> String {
        switch action {
        case .start: L10n.string("ui.6d5c71c2cd7591a3")
        case .stop: L10n.string("ui.cac5f89795617cfc")
        case .restart: L10n.string("ui.0e38eb0289861e83")
        }
    }

    private func virtualMachineActionMessage(_ action: VirtualMachinePowerAction) -> String {
        switch action {
        case .powerOn: L10n.string("ui.565b777988041d0d")
        case .shutdown: L10n.string("ui.f1e72db5333c1d47")
        case .powerOff: L10n.string("ui.6114112c59e35363")
        case .restart: L10n.string("ui.5a7ffdba46d8b7b8")
        }
    }
}
