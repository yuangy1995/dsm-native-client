import DsmCore
import DsmLocalization
import DsmVirtualMachineConsoleFeature
import SwiftUI

// MARK: - 虚拟机详情全屏子页

struct MobileVirtualMachineDetailView: View {
    let store: MobileVirtualMachinesStore
    let initialMachine: VirtualMachine

    @State private var showEditSettings = false
    @State private var showForcePowerOff = false
    @State private var showDeleteConfirm = false

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private var machine: VirtualMachine {
        store.machines.first(where: { $0.id == initialMachine.id }) ?? initialMachine
    }

    private var status: MobileVirtualMachineStatus {
        MobileVirtualMachineStatus(rawStatus: machine.status)
    }

    private var eligibility: MobileVirtualMachineEligibility {
        store.eligibility(for: machine)
    }

    private var isBusy: Bool {
        store.busyMachineIDs.contains(machine.id)
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("ios.vms.detail.overview")) {
                    LSValueRow(
                        systemImage: "desktopcomputer",
                        label: L10n.string("ios.vms.detail.name"),
                        value: machine.name,
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "circle.fill",
                        label: L10n.string("ios.vms.detail.status"),
                        value: L10n.string(status.titleKey),
                        showsChevron: false
                    )
                    if let cpu = machine.cpuCount {
                        LSValueRow(
                            systemImage: "cpu",
                            label: L10n.string("ios.vms.detail.cpu"),
                            value: L10n.string("ios.vms.metric.vcpu", cpu),
                            showsChevron: false
                        )
                    }
                    LSValueRow(
                        systemImage: "memorychip",
                        label: L10n.string("ios.vms.detail.memory"),
                        value: MobileVirtualMachineFormat.memory(machine.memoryBytes),
                        showsChevron: false
                    )
                    if let storage = machine.storageBytes {
                        LSValueRow(
                            systemImage: "internaldrive",
                            label: L10n.string("ios.vms.detail.storage"),
                            value: MobileVirtualMachineFormat.storage(storage),
                            showsChevron: false
                        )
                    }
                    if let host = machine.host, !host.isEmpty {
                        LSValueRow(
                            systemImage: "server.rack",
                            label: L10n.string("ios.vms.detail.host"),
                            value: host,
                            showsChevron: false
                        )
                    }
                    if let ip = machine.ipAddress, !ip.isEmpty {
                        LSValueRow(
                            systemImage: "network",
                            label: L10n.string("ios.vms.detail.ip"),
                            value: ip,
                            showsChevron: false
                        )
                    }
                    if let desc = machine.description, !desc.isEmpty {
                        LSValueRow(
                            systemImage: "text.alignleft",
                            label: L10n.string("ios.vms.detail.description"),
                            value: desc,
                            showsChevron: false
                        )
                    }
                }

                LSFormSection(title: L10n.string("ios.vms.detail.actions")) {
                    if eligibility.canOpenConsole {
                        Button {
                            Task { await store.openConsole(for: machine) }
                        } label: {
                            LSValueRow(
                                systemImage: "display",
                                label: L10n.string("ios.vms.action.console"),
                                tint: palette.accent
                            )
                        }
                        .buttonStyle(.plain)
                        .disabled(store.isOpeningConsole)
                    }
                    if eligibility.canEditBasicSettings {
                        Button {
                            showEditSettings = true
                        } label: {
                            LSValueRow(
                                systemImage: "slider.horizontal.3",
                                label: L10n.string("ios.vms.action.edit-settings")
                            )
                        }
                        .buttonStyle(.plain)
                    }
                    if eligibility.canPowerOn {
                        Button {
                            Task { _ = await store.controlPower(machine, action: .powerOn) }
                        } label: {
                            LSValueRow(systemImage: "play.circle", label: L10n.string("ios.vms.action.power-on"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canShutdown {
                        Button {
                            Task { _ = await store.controlPower(machine, action: .shutdown) }
                        } label: {
                            LSValueRow(systemImage: "power", label: L10n.string("ios.vms.action.shutdown"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canRestart {
                        Button {
                            Task { _ = await store.controlPower(machine, action: .restart) }
                        } label: {
                            LSValueRow(systemImage: "arrow.clockwise.circle", label: L10n.string("ios.vms.action.restart"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canForcePowerOff {
                        Button {
                            showForcePowerOff = true
                        } label: {
                            LSValueRow(
                                systemImage: "bolt.slash",
                                label: L10n.string("ios.vms.action.force-off"),
                                tint: palette.danger,
                                showsChevron: false
                            )
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canDelete {
                        Button {
                            showDeleteConfirm = true
                        } label: {
                            LSValueRow(
                                systemImage: "trash",
                                label: L10n.string("ios.vms.action.delete"),
                                tint: palette.danger,
                                showsChevron: false
                            )
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.vms.detail.title"))
        .navigationBarTitleDisplayMode(.inline)
        .navigationDestination(isPresented: $showEditSettings) {
            MobileVirtualMachineEditSettingsView(store: store, machine: machine)
        }
        .lsDialog(isPresented: $showForcePowerOff) {
            LSDialogCard(
                systemImage: "power",
                tint: palette.danger,
                title: L10n.string("ios.vms.force-off.title"),
                message: L10n.string("ios.vms.force-off.message", machine.name)
            ) {
                Button(role: .destructive) {
                    showForcePowerOff = false
                    Task { _ = await store.controlPower(machine, action: .powerOff) }
                } label: {
                    Text(L10n.string("ios.vms.action.force-off"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    showForcePowerOff = false
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(isPresented: $showDeleteConfirm) {
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.vms.delete.title"),
                message: L10n.string("ios.vms.delete.message", machine.name)
            ) {
                Button(role: .destructive) {
                    showDeleteConfirm = false
                    Task {
                        if await store.deleteMachine(machine) {
                            dismiss()
                        }
                    }
                } label: {
                    Text(L10n.string("ios.vms.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    showDeleteConfirm = false
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }
}

// MARK: - 虚拟机基础设置编辑全屏子页

struct MobileVirtualMachineEditSettingsView: View {
    let store: MobileVirtualMachinesStore
    let machine: VirtualMachine

    @State private var loadedState: VirtualMachineSettingsState?
    @State private var name = ""
    @State private var descriptionText = ""
    @State private var cpuText = ""
    @State private var memoryMiBText = ""
    @State private var startupBehavior: VirtualMachineStartupBehavior = .off
    @State private var showStartupPopover = false
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var loadError: String?

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Group {
            if isLoading {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.vms.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let loadError {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.vms.error.title"),
                    message: loadError
                ) {
                    Button(L10n.string("ios.vms.action.retry")) {
                        Task { await load() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if let state = loadedState {
                ScrollView {
                    VStack(spacing: 18) {
                        LSFormSection(title: L10n.string("ios.vms.settings.basic")) {
                            LSTextFieldRow(
                                systemImage: "desktopcomputer",
                                label: L10n.string("ios.vms.detail.name"),
                                text: $name
                            )
                            LSTextFieldRow(
                                systemImage: "text.alignleft",
                                label: L10n.string("ios.vms.detail.description"),
                                text: $descriptionText,
                                placeholder: L10n.string("ios.vms.settings.description.placeholder")
                            )
                            Button {
                                showStartupPopover = true
                            } label: {
                                LSValueRow(
                                    systemImage: "power.circle",
                                    label: L10n.string("virtual-machine.startup.title"),
                                    value: L10n.string(startupBehavior.localizationKey)
                                )
                            }
                            .buttonStyle(.plain)
                            .lsPopover(isPresented: $showStartupPopover, arrowEdge: .bottom) {
                                VStack(alignment: .leading, spacing: 0) {
                                    ForEach(VirtualMachineStartupBehavior.allCases, id: \.self) { option in
                                        LSMenuRow(
                                            title: L10n.string(option.localizationKey),
                                            systemImage: "power",
                                            isSelected: startupBehavior == option
                                        ) {
                                            startupBehavior = option
                                            showStartupPopover = false
                                        }
                                    }
                                }
                                .fixedSize(horizontal: false, vertical: true)
                            }
                        }

                        LSFormSection(
                            title: L10n.string("ios.vms.settings.hardware"),
                            footer: state.canEditHardware ? nil : L10n.string("ios.vms.settings.hardware.shutdown-only")
                        ) {
                            if state.canEditHardware {
                                LSTextFieldRow(
                                    systemImage: "cpu",
                                    label: L10n.string("ios.vms.settings.cpu-cores"),
                                    text: $cpuText,
                                    placeholder: "2",
                                    kind: .number
                                )
                                LSTextFieldRow(
                                    systemImage: "memorychip",
                                    label: L10n.string("ios.vms.settings.memory-mib"),
                                    text: $memoryMiBText,
                                    placeholder: "2048",
                                    kind: .number
                                )
                            } else {
                                LSValueRow(
                                    systemImage: "cpu",
                                    label: L10n.string("ios.vms.settings.cpu-cores"),
                                    value: cpuText.isEmpty ? "—" : cpuText,
                                    showsChevron: false
                                )
                                LSValueRow(
                                    systemImage: "memorychip",
                                    label: L10n.string("ios.vms.settings.memory-mib"),
                                    value: memoryMiBText.isEmpty ? "—" : memoryMiBText,
                                    showsChevron: false
                                )
                            }
                        }

                        Button {
                            Task { await save(state: state) }
                        } label: {
                            if isSaving {
                                ProgressView().tint(.white)
                            } else {
                                Text(L10n.string("ios.vms.action.save"))
                            }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(isSaving || name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.vms.settings.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            await load()
        }
    }

    private func load() async {
        isLoading = true
        loadError = nil
        do {
            let state = try await store.loadSettings(id: machine.id)
            loadedState = state
            name = state.name
            descriptionText = state.description ?? ""
            cpuText = state.cpuCount.map(String.init) ?? ""
            memoryMiBText = state.memoryMiB.map(String.init) ?? ""
            startupBehavior = state.startupBehavior ?? .off
        } catch {
            loadError = MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.settings.error.load")
        }
        isLoading = false
    }

    private func save(state: VirtualMachineSettingsState) async {
        isSaving = true
        defer { isSaving = false }
        let trimmedName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let update = VirtualMachineUpdate(
            name: trimmedName == state.name ? nil : trimmedName,
            description: descriptionText == (state.description ?? "") ? nil : descriptionText,
            cpuCount: state.canEditHardware ? Int(cpuText) : nil,
            memoryMiB: state.canEditHardware ? Int(memoryMiBText) : nil,
            startupBehavior: startupBehavior == state.startupBehavior ? nil : startupBehavior
        )
        if await store.saveSettings(target: state, update: update) {
            dismiss()
        }
    }
}

// MARK: - 创建虚拟机全屏子页（Inset Grouped 表单，无半屏面板）

struct MobileVirtualMachineCreateView: View {
    let store: MobileVirtualMachinesStore
    let onCreated: () -> Void

    @State private var resources: VirtualMachineCreationResources?
    @State private var isLoading = true
    @State private var loadError: String?
    @State private var isSubmitting = false

    @State private var name = ""
    @State private var descriptionText = ""
    @State private var operatingSystem: VirtualMachineOperatingSystem = .linux
    @State private var firmware: VirtualMachineFirmware = .uefi
    @State private var selectedStorageID = ""
    @State private var selectedNetworkID = ""
    @State private var selectedImageID: String?
    @State private var cpuText = "2"
    @State private var memoryMiBText = "2048"
    @State private var diskGiBText = "32"
    @State private var startupBehavior: VirtualMachineStartupBehavior = .off
    @State private var powerOnAfterCreation = true

    @State private var showOSPopover = false
    @State private var showFirmwarePopover = false
    @State private var showStoragePopover = false
    @State private var showNetworkPopover = false
    @State private var showImagePopover = false
    @State private var showStartupPopover = false

    private var availableStorages: [VirtualMachineCreationStorage] {
        resources?.storages.filter(\.isAvailable) ?? []
    }

    private var selectedStorage: VirtualMachineCreationStorage? {
        availableStorages.first(where: { $0.id == selectedStorageID })
    }

    private var matchingImages: [VirtualMachineCreationImage] {
        guard let storage = selectedStorage else { return [] }
        return resources?.images.filter { $0.storageID == storage.id && $0.hostID == storage.hostID } ?? []
    }

    private var canSubmit: Bool {
        !isSubmitting
            && !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && !selectedStorageID.isEmpty
            && (Int(cpuText) ?? 0) >= 1
            && (Int(memoryMiBText) ?? 0) >= 256
            && (Int(diskGiBText) ?? 0) >= 1
    }

    var body: some View {
        Group {
            if isLoading {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.vms.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let loadError {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.vms.error.title"),
                    message: loadError
                ) {
                    Button(L10n.string("ios.vms.action.retry")) {
                        Task { await loadResources() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if availableStorages.isEmpty {
                LSEmptyState(
                    systemImage: "internaldrive",
                    title: L10n.string("ios.vms.create.no-storage.title"),
                    message: L10n.string("ios.vms.create.no-storage.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 18) {
                        LSFormSection(title: L10n.string("ios.vms.create.section.general")) {
                            LSTextFieldRow(
                                systemImage: "desktopcomputer",
                                label: L10n.string("ios.vms.detail.name"),
                                text: $name,
                                placeholder: L10n.string("ios.vms.create.name.placeholder")
                            )
                            LSTextFieldRow(
                                systemImage: "text.alignleft",
                                label: L10n.string("ios.vms.detail.description"),
                                text: $descriptionText,
                                placeholder: L10n.string("ios.vms.settings.description.placeholder")
                            )
                            Button { showOSPopover = true } label: {
                                LSValueRow(
                                    systemImage: "laptopcomputer",
                                    label: L10n.string("ios.vms.create.os"),
                                    value: L10n.string(osKey(operatingSystem))
                                )
                            }
                            .buttonStyle(.plain)
                            .lsPopover(isPresented: $showOSPopover, arrowEdge: .top) {
                                VStack(alignment: .leading, spacing: 0) {
                                    ForEach(VirtualMachineOperatingSystem.allCases) { os in
                                        LSMenuRow(title: L10n.string(osKey(os)), systemImage: "laptopcomputer", isSelected: operatingSystem == os) {
                                            operatingSystem = os
                                            showOSPopover = false
                                        }
                                    }
                                }
                            }

                            Button { showFirmwarePopover = true } label: {
                                LSValueRow(
                                    systemImage: "cpu.fill",
                                    label: L10n.string("ios.vms.create.firmware"),
                                    value: L10n.string(firmwareKey(firmware))
                                )
                            }
                            .buttonStyle(.plain)
                            .lsPopover(isPresented: $showFirmwarePopover, arrowEdge: .top) {
                                VStack(alignment: .leading, spacing: 0) {
                                    ForEach(VirtualMachineFirmware.allCases) { item in
                                        LSMenuRow(title: L10n.string(firmwareKey(item)), systemImage: "cpu", isSelected: firmware == item) {
                                            firmware = item
                                            showFirmwarePopover = false
                                        }
                                    }
                                }
                            }
                        }

                        LSFormSection(title: L10n.string("ios.vms.create.section.resources")) {
                            Button { showStoragePopover = true } label: {
                                LSValueRow(
                                    systemImage: "internaldrive",
                                    label: L10n.string("ios.vms.create.storage"),
                                    value: selectedStorage?.name ?? "—"
                                )
                            }
                            .buttonStyle(.plain)
                            .lsPopover(isPresented: $showStoragePopover, arrowEdge: .top) {
                                ScrollView {
                                    VStack(alignment: .leading, spacing: 0) {
                                        ForEach(availableStorages) { storage in
                                            LSMenuRow(
                                                title: storage.name,
                                                systemImage: "internaldrive",
                                                isSelected: selectedStorageID == storage.id
                                            ) {
                                                selectedStorageID = storage.id
                                                if !matchingImages.contains(where: { $0.id == selectedImageID }) {
                                                    selectedImageID = nil
                                                }
                                                showStoragePopover = false
                                            }
                                        }
                                    }
                                }
                                .frame(maxHeight: 280)
                            }

                            if let networks = resources?.networks, !networks.isEmpty {
                                Button { showNetworkPopover = true } label: {
                                    LSValueRow(
                                        systemImage: "network",
                                        label: L10n.string("ios.vms.create.network"),
                                        value: networks.first(where: { $0.id == selectedNetworkID })?.name
                                            ?? L10n.string("ios.vms.create.none")
                                    )
                                }
                                .buttonStyle(.plain)
                                .lsPopover(isPresented: $showNetworkPopover, arrowEdge: .top) {
                                    ScrollView {
                                        VStack(alignment: .leading, spacing: 0) {
                                            LSMenuRow(title: L10n.string("ios.vms.create.none"), systemImage: "nosign", isSelected: selectedNetworkID.isEmpty) {
                                                selectedNetworkID = ""
                                                showNetworkPopover = false
                                            }
                                            ForEach(networks) { network in
                                                LSMenuRow(title: network.name, systemImage: "network", isSelected: selectedNetworkID == network.id) {
                                                    selectedNetworkID = network.id
                                                    showNetworkPopover = false
                                                }
                                            }
                                        }
                                    }
                                    .frame(maxHeight: 280)
                                }
                            }

                            if !matchingImages.isEmpty {
                                Button { showImagePopover = true } label: {
                                    LSValueRow(
                                        systemImage: "opticaldisc",
                                        label: L10n.string("ios.vms.create.iso"),
                                        value: matchingImages.first(where: { $0.id == selectedImageID })?.name
                                            ?? L10n.string("ios.vms.create.none")
                                    )
                                }
                                .buttonStyle(.plain)
                                .lsPopover(isPresented: $showImagePopover, arrowEdge: .top) {
                                    ScrollView {
                                        VStack(alignment: .leading, spacing: 0) {
                                            LSMenuRow(title: L10n.string("ios.vms.create.none"), systemImage: "nosign", isSelected: selectedImageID == nil) {
                                                selectedImageID = nil
                                                showImagePopover = false
                                            }
                                            ForEach(matchingImages, id: \.id) { image in
                                                LSMenuRow(title: image.name, systemImage: "opticaldisc", isSelected: selectedImageID == image.id) {
                                                    selectedImageID = image.id
                                                    showImagePopover = false
                                                }
                                            }
                                        }
                                    }
                                    .frame(maxHeight: 280)
                                }
                            }
                        }

                        LSFormSection(title: L10n.string("ios.vms.create.section.specs")) {
                            LSTextFieldRow(
                                systemImage: "cpu",
                                label: L10n.string("ios.vms.settings.cpu-cores"),
                                text: $cpuText,
                                placeholder: "2",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "memorychip",
                                label: L10n.string("ios.vms.settings.memory-mib"),
                                text: $memoryMiBText,
                                placeholder: "2048",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "externaldrive",
                                label: L10n.string("ios.vms.create.disk-gib"),
                                text: $diskGiBText,
                                placeholder: "32",
                                kind: .number
                            )
                            Button { showStartupPopover = true } label: {
                                LSValueRow(
                                    systemImage: "power.circle",
                                    label: L10n.string("virtual-machine.startup.title"),
                                    value: L10n.string(startupBehavior.localizationKey)
                                )
                            }
                            .buttonStyle(.plain)
                            .lsPopover(isPresented: $showStartupPopover, arrowEdge: .bottom) {
                                VStack(alignment: .leading, spacing: 0) {
                                    ForEach(VirtualMachineStartupBehavior.allCases, id: \.self) { option in
                                        LSMenuRow(title: L10n.string(option.localizationKey), systemImage: "power", isSelected: startupBehavior == option) {
                                            startupBehavior = option
                                            showStartupPopover = false
                                        }
                                    }
                                }
                                .fixedSize(horizontal: false, vertical: true)
                            }
                            LSToggleRow(
                                systemImage: "play.circle",
                                label: L10n.string("ios.vms.create.power-on"),
                                isOn: $powerOnAfterCreation
                            )
                        }

                        Button {
                            Task { await submit() }
                        } label: {
                            if isSubmitting {
                                ProgressView().tint(.white)
                            } else {
                                Text(L10n.string("ios.vms.create.submit"))
                            }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(!canSubmit)
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.vms.create.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            await loadResources()
        }
    }

    private func loadResources() async {
        isLoading = true
        loadError = nil
        do {
            let loaded = try await store.loadCreationResources()
            resources = loaded
            if selectedStorageID.isEmpty, let firstStorage = loaded.storages.first(where: \.isAvailable) {
                selectedStorageID = firstStorage.id
            }
            if selectedNetworkID.isEmpty, let firstNet = loaded.networks.first {
                selectedNetworkID = firstNet.id
            }
        } catch {
            loadError = MobileVirtualMachineFormat.userErrorMessage(error, fallbackKey: "ios.vms.create.error.load")
        }
        isLoading = false
    }

    private func submit() async {
        isSubmitting = true
        defer { isSubmitting = false }
        let config = VirtualMachineCreation(
            name: name.trimmingCharacters(in: .whitespacesAndNewlines),
            operatingSystem: operatingSystem,
            storageID: selectedStorageID,
            networkID: selectedNetworkID,
            bootImageID: selectedImageID,
            cpuCount: Int(cpuText) ?? 2,
            memoryMiB: Int(memoryMiBText) ?? 2048,
            diskGiB: Int(diskGiBText) ?? 32,
            description: descriptionText.isEmpty ? nil : descriptionText,
            firmware: firmware,
            powerOnAfterCreation: powerOnAfterCreation,
            startupBehavior: startupBehavior
        )
        if await store.createMachine(configuration: config, resources: resources) {
            onCreated()
        }
    }

    private func osKey(_ os: VirtualMachineOperatingSystem) -> String {
        switch os {
        case .windows: "ios.vms.os.windows"
        case .linux: "ios.vms.os.linux"
        case .other: "ios.vms.os.other"
        }
    }

    private func firmwareKey(_ firmware: VirtualMachineFirmware) -> String {
        switch firmware {
        case .legacy: "ios.vms.firmware.legacy"
        case .uefi: "ios.vms.firmware.uefi"
        }
    }
}

// MARK: - VMM 全屏安全控制台与移动端快捷键栏

struct MobileVirtualMachineConsoleScreen: View {
    let presentation: MobileVirtualMachineConsolePresentation
    let toasts: LSToastCenter
    let onClose: () -> Void

    @State private var isSendingKey = false
    @State private var isTouchpadMode = true
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Label(presentation.machineName, systemImage: "display")
                    .font(.headline)
                    .foregroundStyle(.primary)
                    .lineLimit(1)
                Spacer(minLength: 6)
                Button {
                    isTouchpadMode.toggle()
                    toasts.show(
                        L10n.string(isTouchpadMode ? "ios.vms.console.touchpad.enabled" : "ios.vms.console.touchpad.disabled"),
                        kind: .info
                    )
                } label: {
                    Label(L10n.string("ios.vms.console.touchpad"), systemImage: "hand.draw")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(isTouchpadMode ? .white : .primary)
                        .padding(.horizontal, 11)
                        .frame(minHeight: 32)
                        .background(isTouchpadMode ? palette.accent : palette.fill, in: Capsule())
                        .overlay(
                            Capsule().strokeBorder(isTouchpadMode ? .clear : palette.stroke, lineWidth: 1)
                        )
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(isTouchpadMode ? .isSelected : [])
                .accessibilityIdentifier("vms.console.touchpad")

                Button {
                    onClose()
                } label: {
                    Text(L10n.string("ios.vms.console.disconnect"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .padding(.horizontal, 12)
                        .frame(minHeight: 34)
                        .background(palette.dangerFill, in: Capsule())
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("vms.console.close")
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 10)
            .background(palette.surface)
            .overlay(alignment: .bottom) {
                Rectangle().fill(palette.separator).frame(height: 1)
            }

            VirtualMachineConsoleView(session: presentation.session)
                .frame(maxWidth: .infinity, maxHeight: .infinity)

            shortcutBar
        }
        .background(palette.page.ignoresSafeArea())
        .onDisappear {
            onClose()
        }
    }

    private var shortcutBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(MobileConsoleShortcut.allCases) { shortcut in
                    Button {
                        Task { await sendShortcut(shortcut) }
                    } label: {
                        Text(L10n.string(shortcut.labelKey))
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.primary)
                            .padding(.horizontal, 12)
                            .frame(minHeight: 34)
                            .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 10, style: .continuous)
                                    .strokeBorder(palette.stroke, lineWidth: 1)
                            )
                    }
                    .buttonStyle(.plain)
                    .disabled(isSendingKey)
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
        }
        .background(palette.surface)
        .overlay(alignment: .top) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func sendShortcut(_ shortcut: MobileConsoleShortcut) async {
        guard !isSendingKey else { return }
        isSendingKey = true
        defer { isSendingKey = false }
        let frames = MobileRFBKeyEncoder.frames(for: shortcut)
        let transport = presentation.session.transport
        do {
            for frame in frames {
                try await transport.send(frame)
            }
        } catch {
            toasts.show(L10n.string("ios.vms.console.error.key-send"), kind: .info)
        }
    }
}
