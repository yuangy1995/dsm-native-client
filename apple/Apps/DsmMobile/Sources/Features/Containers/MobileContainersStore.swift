import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 容器模块状态与数据协调器：管理容器、映像、拉取与网络，支持 45 秒保鲜与隐藏暂停轮询。
@MainActor
@Observable
final class MobileContainersStore {
    let context: MobileWorkspaceContext

    var selectedTab: MobileContainersTab = .containers

    private(set) var snapshot: ContainerManagerSnapshot?
    private(set) var controlStates: [String: ContainerControlState] = [:]
    private(set) var deletionTargets: [String: ContainerImage] = [:]
    private(set) var activePulls: [ContainerImagePullProgress] = []
    private(set) var canPullImages = false
    private(set) var canCreateNetworks = false

    private(set) var isLoading = false
    private(set) var errorMessage: String?
    private(set) var busyContainerIDs: Set<String> = []
    private(set) var busyImageIDs: Set<String> = []
    private(set) var busyNetworkIDs: Set<String> = []

    // 注册表搜索与拉取
    var registryQuery = ""
    private(set) var registryResults: [ContainerRegistryImage] = []
    private(set) var isSearchingRegistry = false
    private(set) var registryError: String?
    private(set) var isStartingPull = false

    @ObservationIgnored private var pullPollingTask: Task<Void, Never>?
    private static let freshnessKey = "containers.overview"

    init(context: MobileWorkspaceContext) {
        self.context = context
    }

    // MARK: - 计算属性

    var containers: [ContainerInstance] { snapshot?.containers ?? [] }
    var images: [ContainerImage] { snapshot?.images ?? [] }
    var networks: [ContainerNetwork] { snapshot?.networks ?? [] }
    var projects: [ContainerProject] { snapshot?.projects ?? [] }
    var events: [ServiceEvent] { snapshot?.events ?? [] }
    var unavailableSections: Set<ContainerManagerSection> { snapshot?.unavailableSections ?? [] }
    var failedSections: Set<ContainerManagerSection> { snapshot?.failedSections ?? [] }

    var hasRunningPulls: Bool {
        activePulls.contains { !$0.stage.isTerminal }
    }

    func eligibility(for container: ContainerInstance) -> MobileContainerActionEligibility {
        MobileContainerActionEligibility(container: container, controlState: controlStates[container.id])
    }

    // MARK: - 生命周期与轮询

    func handleAppear() async {
        switch context.freshnessAction(for: Self.freshnessKey) {
        case .reuse:
            await refreshActivePullsSilently()
        case .load:
            await loadAll(force: true, showFullLoader: snapshot == nil)
        case .refreshInBackground:
            await loadAll(force: true, showFullLoader: false)
        }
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

    func stopPolling() {
        pullPollingTask?.cancel()
        pullPollingTask = nil
    }

    private func updatePollingState() {
        guard context.isVisible(.containers), hasRunningPulls else {
            stopPolling()
            return
        }
        guard pullPollingTask == nil else { return }
        pullPollingTask = Task { [weak self] in
            while !Task.isCancelled {
                do {
                    try await Task.sleep(for: .seconds(4))
                } catch {
                    return
                }
                guard let self, !Task.isCancelled else { return }
                guard self.context.isVisible(.containers) else {
                    self.pullPollingTask = nil
                    return
                }
                await self.pollActivePulls()
                if !self.hasRunningPulls {
                    self.pullPollingTask = nil
                    return
                }
            }
        }
    }

    // MARK: - 加载

    func loadAll(force: Bool = false, showFullLoader: Bool = true) async {
        if !force, context.freshnessAction(for: Self.freshnessKey) == .reuse {
            return
        }
        if showFullLoader { isLoading = true }
        errorMessage = nil
        do {
            let services = context.services
            let loadedSnapshot = try await services.loadContainerManager()
            snapshot = loadedSnapshot
            canPullImages = await services.canStartContainerImagePull()
            canCreateNetworks = await services.canCreateContainerNetworks

            if let states = try? await services.loadContainerControlStates() {
                controlStates = Dictionary(uniqueKeysWithValues: states.map { ($0.id, $0) })
            }
            if let targets = try? await services.loadContainerImageDeletionTargets() {
                deletionTargets = Dictionary(uniqueKeysWithValues: targets.map { ($0.id, $0) })
            }
            if let pulls = try? await services.loadContainerImagePulls() {
                activePulls = pulls
            }
            context.markFresh(Self.freshnessKey)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            let message = MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.error.load")
            if snapshot == nil {
                errorMessage = message
            } else if showFullLoader {
                context.toasts.show(message, kind: .error)
            }
        }
        isLoading = false
        updatePollingState()
    }

    // MARK: - 容器控制与删除

    func controlContainer(_ container: ContainerInstance, action: ContainerAction) async -> Bool {
        guard busyContainerIDs.insert(container.id).inserted else { return false }
        defer { busyContainerIDs.remove(container.id) }
        do {
            if let target = controlStates[container.id], target.supports(action) {
                try await context.services.controlContainer(target, action: action) { _ in }
            } else {
                try await context.services.controlContainers(ids: [container.id], action: action)
            }
            let toastKey: String = switch action {
            case .start: "ios.containers.toast.started"
            case .stop: "ios.containers.toast.stopped"
            case .restart: "ios.containers.toast.restarted"
            }
            context.toasts.show(L10n.string(toastKey, container.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.error.action-failed"),
                kind: .error
            )
            return false
        }
    }

    func deleteContainer(_ container: ContainerInstance) async -> Bool {
        guard busyContainerIDs.insert(container.id).inserted else { return false }
        defer { busyContainerIDs.remove(container.id) }
        do {
            if let target = controlStates[container.id], target.canDelete {
                try await context.services.deleteContainer(target) { _ in }
            } else {
                let result = try await context.services.deleteContainersResult(ids: [container.id])
                guard result.status == .confirmedSuccess else {
                    let message = result.localizationKey.map { L10n.string($0) }
                        ?? L10n.string("ios.containers.error.delete-failed")
                    context.toasts.show(message, kind: .error)
                    await loadAll(force: true, showFullLoader: false)
                    return false
                }
            }
            context.toasts.show(L10n.string("ios.containers.toast.deleted", container.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.error.delete-failed"),
                kind: .error
            )
            return false
        }
    }

    // MARK: - 映像搜索、拉取与删除

    func searchRegistry() async {
        let query = registryQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else {
            context.toasts.show(L10n.string("ios.containers.registry.empty-query"), kind: .info)
            return
        }
        isSearchingRegistry = true
        registryError = nil
        do {
            registryResults = try await context.services.searchContainerImages(query: query)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            registryError = MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.registry.error.search")
            context.toasts.show(registryError ?? L10n.string("ios.containers.registry.error.search"), kind: .error)
        }
        isSearchingRegistry = false
    }

    func loadTags(repository: String) async throws -> [String] {
        try await context.services.loadContainerImageTags(repository: repository)
    }

    func pullImage(repository: String, tag: String) async -> Bool {
        let cleanRepo = repository.trimmingCharacters(in: .whitespacesAndNewlines)
        let cleanTag = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        guard ContainerImagePullRequest.isValidTarget(repository: cleanRepo, tag: cleanTag) else {
            context.toasts.show(L10n.string("ios.containers.pull.error.invalid"), kind: .error)
            return false
        }
        isStartingPull = true
        defer { isStartingPull = false }
        do {
            let request = ContainerImagePullRequest(repository: cleanRepo, tag: cleanTag, isConfirmed: true)
            let progress = try await context.services.startContainerImagePull(request) { _ in }
            upsertPull(progress)
            let display = MobileContainerPullDisplayState(progress: progress)
            if display.isSuccess {
                context.toasts.show(L10n.string("ios.containers.pull.toast.ready", progress.referenceKey), kind: .success)
                await loadAll(force: true, showFullLoader: false)
                return true
            } else if display.isTerminal {
                let message = progress.outcome.localizationKey.map { L10n.string($0) }
                    ?? L10n.string(display.stageTitleKey)
                context.toasts.show(message, kind: .error)
                return false
            } else {
                context.toasts.show(L10n.string("ios.containers.pull.toast.started", progress.referenceKey), kind: .info)
                updatePollingState()
                return true
            }
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.pull.error.failed"),
                kind: .error
            )
            return false
        }
    }

    func deleteImage(_ image: ContainerImage) async -> Bool {
        guard !image.isInUse else {
            context.toasts.show(L10n.string("ios.containers.image.in-use"), kind: .error)
            return false
        }
        guard busyImageIDs.insert(image.id).inserted else { return false }
        defer { busyImageIDs.remove(image.id) }
        do {
            let resolvedTarget = deletionTargets[image.id]
                ?? (image.sourceImageID != nil ? image : nil)
            if let resolvedTarget, ContainerImageDeletionTarget(resolvedTarget) != nil {
                let request = ContainerImageDeletionRequest(targets: [resolvedTarget], isConfirmed: true)
                let progress = try await context.services.deleteContainerImages(request) { _ in }
                if progress.outcome.status == .confirmedSuccess {
                    context.toasts.show(
                        L10n.string("ios.containers.image.toast.deleted", "\(image.repository):\(image.tag)"),
                        kind: .success
                    )
                    await loadAll(force: true, showFullLoader: false)
                    return true
                }
                let message = progress.outcome.localizationKey.map { L10n.string($0) }
                    ?? L10n.string("ios.containers.image.error.delete-failed")
                context.toasts.show(message, kind: .error)
                await loadAll(force: true, showFullLoader: false)
                return false
            } else {
                let result = try await context.services.deleteContainerImagesResult(ids: [image.id])
                if result.status == .confirmedSuccess {
                    context.toasts.show(
                        L10n.string("ios.containers.image.toast.deleted", "\(image.repository):\(image.tag)"),
                        kind: .success
                    )
                    await loadAll(force: true, showFullLoader: false)
                    return true
                }
                let message = result.localizationKey.map { L10n.string($0) }
                    ?? L10n.string("ios.containers.image.error.delete-failed")
                context.toasts.show(message, kind: .error)
                await loadAll(force: true, showFullLoader: false)
                return false
            }
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.image.error.delete-failed"),
                kind: .error
            )
            return false
        }
    }

    private func refreshActivePullsSilently() async {
        if let pulls = try? await context.services.loadContainerImagePulls() {
            activePulls = pulls
        }
    }

    private func pollActivePulls() async {
        let runningIDs = activePulls.filter { !$0.stage.isTerminal }.map(\.id)
        var anyCompleted = false
        for id in runningIDs {
            if let updated = try? await context.services.reviewContainerImagePull(id: id) {
                upsertPull(updated)
                if updated.stage == .ready {
                    anyCompleted = true
                    context.toasts.show(
                        L10n.string("ios.containers.pull.toast.ready", updated.referenceKey),
                        kind: .success
                    )
                } else if updated.stage == .rejected {
                    let message = updated.outcome.localizationKey.map { L10n.string($0) }
                        ?? L10n.string("ios.containers.pull.stage.failed")
                    context.toasts.show(message, kind: .error)
                }
            }
        }
        if anyCompleted {
            await loadAll(force: true, showFullLoader: false)
        }
    }

    private func upsertPull(_ progress: ContainerImagePullProgress) {
        if let index = activePulls.firstIndex(where: { $0.id == progress.id }) {
            activePulls[index] = progress
        } else {
            activePulls.insert(progress, at: 0)
        }
    }

    // MARK: - 网络创建与删除

    func createNetwork(_ configuration: ContainerNetworkCreation) async -> Bool {
        if let issue = configuration.validationIssue {
            context.toasts.show(L10n.string(issue.rawValue), kind: .error)
            return false
        }
        do {
            try await context.services.createContainerNetwork(configuration) { _ in }
            context.toasts.show(L10n.string("ios.containers.network.toast.created", configuration.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.network.error.create"),
                kind: .error
            )
            return false
        }
    }

    func deleteNetwork(_ network: ContainerNetwork) async -> Bool {
        guard network.canDelete else {
            context.toasts.show(L10n.string("ios.containers.network.cannot-delete"), kind: .error)
            return false
        }
        guard busyNetworkIDs.insert(network.id).inserted else { return false }
        defer { busyNetworkIDs.remove(network.id) }
        do {
            try await context.services.deleteContainerNetwork(network) { _ in }
            context.toasts.show(L10n.string("ios.containers.network.toast.deleted", network.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.network.error.delete"),
                kind: .error
            )
            return false
        }
    }
}
