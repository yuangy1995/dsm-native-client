import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation

/// 控制台全屏会话包装：持有固定目标虚拟机名称与单次隔离会话。
struct MobileVirtualMachineConsolePresentation: Identifiable {
    let id: UUID
    let machineName: String
    let session: VirtualMachineConsoleSession

    init(machineName: String, session: VirtualMachineConsoleSession) {
        id = session.id
        self.machineName = machineName
        self.session = session
    }
}

/// 虚拟机模块状态与数据协调器：覆盖清单、电源/删除、基础设置、创建、映像/网络管理、只读保护与安全控制台。
@MainActor
@Observable
final class MobileVirtualMachinesStore {
    let context: MobileWorkspaceContext

    var selectedTab: MobileVirtualMachinesTab = .machines

    private(set) var snapshot: VirtualMachineManagerSnapshot?
    private(set) var controlStates: [String: VirtualMachineControlState] = [:]
    private(set) var imageInventory: VirtualMachineImageInventory?
    private(set) var networkInventory: VirtualMachineNetworkInventory?

    private(set) var supportsCreation = false
    private(set) var supportsSettings = false
    private(set) var supportsConsole = false
    private(set) var supportsNetworkManagement = false

    private(set) var isLoading = false
    private(set) var errorMessage: String?
    private(set) var busyMachineIDs: Set<String> = []
    private(set) var busyImageIDs: Set<String> = []
    private(set) var busyNetworkIDs: Set<String> = []
    private(set) var isOpeningConsole = false

    var activeConsole: MobileVirtualMachineConsolePresentation?

    @ObservationIgnored private var pollingTask: Task<Void, Never>?
    private static let freshnessKey = "vms.overview"

    init(context: MobileWorkspaceContext) {
        self.context = context
    }

    // MARK: - 计算属性

    var machines: [VirtualMachine] { snapshot?.machines ?? [] }
    var images: [VirtualMachineImageState] { imageInventory?.images ?? [] }
    var fallbackImages: [VirtualizationResource] { snapshot?.images ?? [] }
    var networks: [VirtualMachineNetworkState] { networkInventory?.networks ?? [] }
    var fallbackNetworks: [VirtualizationResource] { snapshot?.networks ?? [] }

    var protectionSummary: MobileVirtualMachineProtectionSummary {
        MobileVirtualMachineProtectionSummary(snapshot: snapshot)
    }

    var hasTransitioningMachines: Bool {
        machines.contains { MobileVirtualMachineStatus(rawStatus: $0.status) == .transitioning }
    }

    func eligibility(for machine: VirtualMachine) -> MobileVirtualMachineEligibility {
        MobileVirtualMachineEligibility(
            machine: machine,
            controlState: controlStates[machine.id],
            supportsConsole: supportsConsole,
            supportsSettings: supportsSettings
        )
    }

    // MARK: - 生命周期与轮询

    func handleAppear() async {
        switch context.freshnessAction(for: Self.freshnessKey) {
        case .reuse:
            break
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
        pollingTask?.cancel()
        pollingTask = nil
    }

    private func updatePollingState() {
        guard context.isVisible(.virtualMachines), hasTransitioningMachines else {
            stopPolling()
            return
        }
        guard pollingTask == nil else { return }
        pollingTask = Task { [weak self] in
            while !Task.isCancelled {
                do {
                    try await Task.sleep(for: .seconds(5))
                } catch {
                    return
                }
                guard let self, !Task.isCancelled else { return }
                guard self.context.isVisible(.virtualMachines) else {
                    self.pollingTask = nil
                    return
                }
                await self.loadAll(force: true, showFullLoader: false)
                if !self.hasTransitioningMachines {
                    self.pollingTask = nil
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
            let loaded = try await services.loadVirtualMachineManager()
            snapshot = loaded
            supportsCreation = await services.supportsVirtualMachineCreation
            supportsSettings = await services.supportsVirtualMachineSettings
            supportsConsole = await services.supportsVirtualMachineConsole
            supportsNetworkManagement = await services.supportsVirtualMachineNetworks

            if let states = try? await services.loadVirtualMachineControlStates() {
                controlStates = Dictionary(uniqueKeysWithValues: states.map { ($0.id, $0) })
            }
            if let loadedImages = try? await services.loadVirtualMachineImages() {
                imageInventory = loadedImages
            }
            if let loadedNetworks = try? await services.loadVirtualMachineNetworks() {
                networkInventory = loadedNetworks
            }
            context.markFresh(Self.freshnessKey)
        } catch is CancellationError {
            // 忽略取消
        } catch {
            let message = MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.error.load")
            if snapshot == nil {
                errorMessage = message
            } else if showFullLoader {
                context.toasts.show(message, kind: .error)
            }
        }
        isLoading = false
        updatePollingState()
    }

    // MARK: - 电源控制与删除

    func controlPower(_ machine: VirtualMachine, action: VirtualMachinePowerAction) async -> Bool {
        guard busyMachineIDs.insert(machine.id).inserted else { return false }
        defer { busyMachineIDs.remove(machine.id) }
        do {
            if let target = controlStates[machine.id], target.supports(action) {
                try await context.services.controlVirtualMachine(target, action: action) { _ in }
            } else {
                try await context.services.controlVirtualMachines(ids: [machine.id], action: action)
            }
            let key: String = switch action {
            case .powerOn: "ios.vms.toast.powered-on"
            case .shutdown: "ios.vms.toast.shutdown"
            case .powerOff: "ios.vms.toast.forced-off"
            case .restart: "ios.vms.toast.restarted"
            }
            context.toasts.show(L10n.string(key, machine.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.error.power"),
                kind: .error
            )
            return false
        }
    }

    func deleteMachine(_ machine: VirtualMachine) async -> Bool {
        guard busyMachineIDs.insert(machine.id).inserted else { return false }
        defer { busyMachineIDs.remove(machine.id) }
        do {
            if let target = controlStates[machine.id], target.canDelete {
                try await context.services.deleteVirtualMachine(target) { _ in }
            } else {
                let result = try await context.services.deleteVirtualMachinesResult(ids: [machine.id])
                guard result.status == .confirmedSuccess else {
                    let message = result.localizationKey.map { L10n.string($0) }
                        ?? L10n.string("ios.vms.error.delete")
                    context.toasts.show(message, kind: .error)
                    await loadAll(force: true, showFullLoader: false)
                    return false
                }
            }
            context.toasts.show(L10n.string("ios.vms.toast.deleted", machine.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.error.delete"),
                kind: .error
            )
            return false
        }
    }

    // MARK: - 基础设置编辑

    func loadSettings(id: String) async throws -> VirtualMachineSettingsState {
        try await context.services.loadVirtualMachineSettings(id: id)
    }

    func saveSettings(target: VirtualMachineSettingsState, update: VirtualMachineUpdate) async -> Bool {
        do {
            try await context.services.updateVirtualMachine(target, configuration: update) { _ in }
            context.toasts.show(L10n.string("ios.vms.settings.toast.saved"), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.settings.error.save"),
                kind: .error
            )
            return false
        }
    }

    // MARK: - 创建虚拟机

    func loadCreationResources() async throws -> VirtualMachineCreationResources {
        try await context.services.loadVirtualMachineCreationResources()
    }

    func createMachine(
        configuration: VirtualMachineCreation,
        resources: VirtualMachineCreationResources?
    ) async -> Bool {
        do {
            let review = try await context.services.createVirtualMachine(
                configuration,
                expectedResources: resources,
                observer: nil
            )
            switch review {
            case .succeeded:
                context.toasts.show(L10n.string("ios.vms.create.toast.created", configuration.name), kind: .success)
                await loadAll(force: true, showFullLoader: false)
                return true
            case .pending:
                context.toasts.show(L10n.string("ios.vms.create.toast.submitted"), kind: .info)
                await loadAll(force: true, showFullLoader: false)
                return true
            case .failed:
                context.toasts.show(L10n.string("ios.vms.create.error.failed"), kind: .error)
                return false
            }
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.create.error.failed"),
                kind: .error
            )
            return false
        }
    }

    // MARK: - 控制台

    func openConsole(for machine: VirtualMachine) async {
        guard !isOpeningConsole else { return }
        isOpeningConsole = true
        defer { isOpeningConsole = false }
        do {
            let session: VirtualMachineConsoleSession
            if let target = controlStates[machine.id] {
                session = try await context.services.openVirtualMachineConsole(target)
            } else {
                session = try await context.services.openVirtualMachineConsole(id: machine.id)
            }
            activeConsole = MobileVirtualMachineConsolePresentation(machineName: machine.name, session: session)
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.console.error.open"),
                kind: .error
            )
        }
    }

    func closeConsole() {
        guard let presentation = activeConsole else { return }
        activeConsole = nil
        let transport = presentation.session.transport
        Task {
            await transport.close()
        }
    }

    // MARK: - 映像删除

    func deleteImage(_ image: VirtualMachineImageState) async -> Bool {
        guard image.canDelete else {
            context.toasts.show(L10n.string("ios.vms.image.cannot-delete"), kind: .error)
            return false
        }
        guard busyImageIDs.insert(image.id).inserted else { return false }
        defer { busyImageIDs.remove(image.id) }
        do {
            try await context.services.deleteVirtualMachineImage(image) { _ in }
            context.toasts.show(
                L10n.string("ios.vms.image.toast.deleted", image.name ?? image.id),
                kind: .success
            )
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.image.error.delete"),
                kind: .error
            )
            return false
        }
    }

    // MARK: - 网络重命名与删除

    func renameNetwork(_ network: VirtualMachineNetworkState, newName: String) async -> Bool {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard VirtualMachineNetworkState.isValidName(trimmed), trimmed != network.name else {
            context.toasts.show(L10n.string("ios.vms.network.error.invalid-name"), kind: .error)
            return false
        }
        guard busyNetworkIDs.insert(network.id).inserted else { return false }
        defer { busyNetworkIDs.remove(network.id) }
        do {
            try await context.services.updateVirtualMachineNetwork(
                network,
                configuration: VirtualMachineNetworkUpdate(name: trimmed)
            ) { _ in }
            context.toasts.show(L10n.string("ios.vms.network.toast.renamed", trimmed), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.network.error.rename"),
                kind: .error
            )
            return false
        }
    }

    func deleteNetwork(_ network: VirtualMachineNetworkState) async -> Bool {
        guard busyNetworkIDs.insert(network.id).inserted else { return false }
        defer { busyNetworkIDs.remove(network.id) }
        do {
            try await context.services.deleteVirtualMachineNetwork(network) { _ in }
            context.toasts.show(L10n.string("ios.vms.network.toast.deleted", network.name), kind: .success)
            await loadAll(force: true, showFullLoader: false)
            return true
        } catch {
            context.toasts.show(
                MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.network.error.delete"),
                kind: .error
            )
            return false
        }
    }
}
