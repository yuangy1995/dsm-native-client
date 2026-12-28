import DsmCore
import DsmLocalization
import Foundation
import SwiftUI

// MARK: - ServiceManagementModel VMM 扩展方法

extension ServiceManagementModel {
    func loadVmmClusterSummary() async -> VirtualMachineClusterSummary? {
        try? await repository.loadVirtualMachineClusterSummary()
    }

    func loadVmmHardwareSettings(guestID: String) async throws -> VirtualMachineHardwareSettings {
        try await repository.loadVirtualMachineHardwareSettings(guestID: guestID)
    }

    func saveVmmHardwareSettings(_ settings: VirtualMachineHardwareSettings) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.hardware_saved")) {
            try await self.repository.saveVirtualMachineHardwareSettings(settings)
        }
    }

    func listVmmSnapshots(guestID: String) async throws -> [VirtualMachineSnapshot] {
        try await repository.listVirtualMachineSnapshots(guestID: guestID)
    }

    func takeVmmSnapshot(guestID: String, description: String, isLocked: Bool) async -> Bool {
        do {
            try await repository.takeVirtualMachineSnapshot(guestID: guestID, description: description, isLocked: isLocked)
            message = L10n.string("vmm.toast.snapshot_taken")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func updateVmmSnapshot(id: String, description: String, isLocked: Bool) async -> Bool {
        do {
            try await repository.updateVirtualMachineSnapshot(id: id, description: description, isLocked: isLocked)
            message = L10n.string("vmm.toast.snapshot_updated")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func restoreVmmSnapshot(guestID: String, snapshotID: String, takeBackup: Bool, powerOff: Bool) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.snapshot_restored")) {
            try await self.repository.restoreVirtualMachineSnapshot(
                guestID: guestID,
                snapshotID: snapshotID,
                takeSnapshotBeforeRestore: takeBackup,
                powerOff: powerOff
            )
        }
    }

    func deleteVmmSnapshots(ids: [String]) async -> Bool {
        do {
            try await repository.deleteVirtualMachineSnapshots(ids: ids)
            message = L10n.string("vmm.toast.snapshot_deleted")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func cloneVmmMachine(guestID: String, newName: String) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.cloned")) {
            try await self.repository.cloneVirtualMachine(guestID: guestID, newName: newName)
        }
    }

    func forceResetVmmMachine(guestID: String) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.force_reset")) {
            try await self.repository.forceResetVirtualMachine(guestID: guestID)
        }
    }

    func exportVmmMachineOVA(guestID: String, name: String, targetFolderPath: String) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.export_started")) {
            try await self.repository.exportVirtualMachineOVA(guestID: guestID, name: name, targetFolderPath: targetFolderPath)
        }
    }

    func loadVmmAvailableInterfaces() async throws -> [VirtualMachineAvailableInterface] {
        try await repository.loadVirtualMachineAvailableInterfaces()
    }

    func createVmmNetwork(_ request: VirtualMachineNetworkCreation) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.network_created")) {
            try await self.repository.createVirtualMachineNetwork(request)
        }
    }

    func importVmmImageFromNAS(_ request: VirtualMachineImageImportRequest) async -> Bool {
        await perform(module: .virtualMachines, success: L10n.string("vmm.toast.image_import_started")) {
            try await self.repository.importVirtualMachineImageFromNAS(request)
        }
    }
}

// MARK: - 统一 VMM 弹窗路由

enum VirtualMachineActiveSheet: Identifiable {
    case snapshots(machine: VirtualMachine)
    case hardware(machine: VirtualMachine)
    case clone(machine: VirtualMachine)
    case exportOVA(machine: VirtualMachine)
    case createNetwork
    case importImage

    var id: String {
        switch self {
        case .snapshots(let m): "snaps-\(m.id)"
        case .hardware(let m): "hw-\(m.id)"
        case .clone(let m): "clone-\(m.id)"
        case .exportOVA(let m): "ova-\(m.id)"
        case .createNetwork: "create-net"
        case .importImage: "import-img"
        }
    }
}

struct VirtualMachineActiveSheetContent: View {
    @Bindable var model: ServiceManagementModel
    let sheet: VirtualMachineActiveSheet

    var body: some View {
        switch sheet {
        case .snapshots(let machine):
            VirtualMachineSnapshotsSheet(model: model, machine: machine)
        case .hardware(let machine):
            VirtualMachineHardwareEditorSheet(model: model, machine: machine)
        case .clone(let machine):
            VirtualMachineCloneSheet(model: model, machine: machine)
        case .exportOVA(let machine):
            VirtualMachineExportOVASheet(model: model, machine: machine)
        case .createNetwork:
            VirtualMachineCreateNetworkSheet(model: model)
        case .importImage:
            VirtualMachineImportImageSheet(model: model)
        }
    }
}

// MARK: - 集群健康总览横条

struct VirtualMachineClusterStrip: View {
    let summary: VirtualMachineClusterSummary

    var body: some View {
        HStack(spacing: 14) {
            SummaryCard(
                title: L10n.string("vmm.cluster.status"),
                value: ServiceFormat.status(summary.status),
                icon: "checkmark.shield",
                tint: summary.status.lowercased() == "normal" ? .green : .orange
            )
            SummaryCard(
                title: L10n.string("vmm.cluster.guests"),
                value: "\(summary.runningGuests) / \(summary.healthyGuests)",
                icon: "desktopcomputer",
                tint: .blue
            )
            SummaryCard(
                title: L10n.string("vmm.cluster.hosts"),
                value: "\(summary.healthyHosts)",
                icon: "server.rack",
                tint: .indigo
            )
            SummaryCard(
                title: L10n.string("vmm.cluster.storages"),
                value: "\(summary.healthyStorages)",
                icon: "internaldrive",
                tint: .teal
            )
        }
        .padding(.bottom, 6)
    }
}

// MARK: - 快照管理弹窗

struct VirtualMachineSnapshotsSheet: View {
    @Bindable var model: ServiceManagementModel
    let machine: VirtualMachine
    @Environment(\.dismiss) private var dismiss

    @State private var snapshots: [VirtualMachineSnapshot] = []
    @State private var newDescription = ""
    @State private var newLocked = false
    @State private var isLoading = true
    @State private var isBusy = false
    @State private var restoreTarget: VirtualMachineSnapshot?
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("vmm.snapshots.title", machine.name)).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.7bdd5ce1e298a972")) { Task { await reload() } }
                    .disabled(isLoading || isBusy)
                Button(L10n.string("container.common.close")) { dismiss() }
            }

            HStack(spacing: 8) {
                TextField(L10n.string("vmm.snapshots.desc_placeholder"), text: $newDescription)
                    .textFieldStyle(.roundedBorder)
                Toggle(L10n.string("vmm.snapshots.locked"), isOn: $newLocked)
                Button(L10n.string("vmm.snapshots.take")) {
                    Task {
                        isBusy = true
                        let ok = await model.takeVmmSnapshot(guestID: machine.id, description: newDescription, isLocked: newLocked)
                        if ok { newDescription = ""; newLocked = false }
                        await reload()
                        isBusy = false
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isBusy)
            }

            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }

            if isLoading {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if snapshots.isEmpty {
                ContentUnavailableView(L10n.string("vmm.snapshots.empty"), systemImage: "camera.aperture")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(snapshots) { snap in
                    HStack(spacing: 10) {
                        Image(systemName: snap.isLocked ? "lock.fill" : "camera.aperture")
                            .foregroundStyle(snap.isLocked ? .orange : .accentColor)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(snap.description.isEmpty ? snap.name : snap.description).fontWeight(.medium)
                            Text(snap.createdAtText).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button(snap.isLocked ? L10n.string("container.common.disabled") : L10n.string("vmm.snapshots.locked")) {
                            Task {
                                isBusy = true
                                _ = await model.updateVmmSnapshot(id: snap.id, description: snap.description, isLocked: !snap.isLocked)
                                await reload()
                                isBusy = false
                            }
                        }
                        .controlSize(.small)
                        .disabled(isBusy)
                        Button(L10n.string("vmm.snapshots.restore")) {
                            restoreTarget = snap
                        }
                        .controlSize(.small)
                        .disabled(isBusy)
                        Button(role: .destructive) {
                            Task {
                                isBusy = true
                                _ = await model.deleteVmmSnapshots(ids: [snap.id])
                                await reload()
                                isBusy = false
                            }
                        } label: {
                            Image(systemName: "trash")
                        }
                        .buttonStyle(.borderless)
                        .disabled(isBusy || snap.isLocked)
                    }
                }
                .listStyle(.inset)
            }
        }
        .padding(20)
        .frame(width: 680, height: 460)
        .task { await reload() }
        .confirmationDialog(
            L10n.string("vmm.snapshots.restore_confirm_title"),
            isPresented: Binding(get: { restoreTarget != nil }, set: { if !$0 { restoreTarget = nil } })
        ) {
            Button(L10n.string("vmm.snapshots.restore"), role: .destructive) {
                if let snap = restoreTarget {
                    restoreTarget = nil
                    Task {
                        isBusy = true
                        _ = await model.restoreVmmSnapshot(
                            guestID: machine.id,
                            snapshotID: snap.id,
                            takeBackup: false,
                            powerOff: false
                        )
                        isBusy = false
                    }
                }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { restoreTarget = nil }
        } message: {
            Text(L10n.string(
                "vmm.snapshots.restore_confirm_message",
                machine.name,
                restoreTarget?.description.isEmpty == false ? (restoreTarget?.description ?? "") : (restoreTarget?.name ?? "")
            ))
        }
    }

    private func reload() async {
        isLoading = true
        errorMessage = nil
        do {
            snapshots = try await model.listVmmSnapshots(guestID: machine.id)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage
        }
        isLoading = false
    }
}

// MARK: - 虚拟机高级硬件编辑弹窗（多盘 / 多网卡 / ISO / 显卡 / 键盘 / 启动顺序）

struct VirtualMachineHardwareEditorSheet: View {
    @Bindable var model: ServiceManagementModel
    let machine: VirtualMachine
    @Environment(\.dismiss) private var dismiss

    @State private var settings: VirtualMachineHardwareSettings?
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var errorMessage: String?

    private var availableNetworks: [VirtualizationResource] {
        model.virtualMachines?.networks ?? []
    }

    private var availableISOs: [VirtualizationResource] {
        model.virtualMachines?.images ?? []
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(L10n.string("vmm.hardware.title", machine.name)).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.save")) {
                    Task { await save() }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isLoading || isSaving || settings == nil)
            }
            .padding(16)
            Divider()

            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout).padding(.horizontal, 16).padding(.top, 8)
            }

            if isLoading {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if settings != nil {
                formContent
            }
        }
        .frame(width: 680, height: 580)
        .task { await load() }
    }

    private var formContent: some View {
        let binding = Binding(
            get: { settings! },
            set: { settings = $0 }
        )
        return Form {
            Section(L10n.string("vmm.hardware.section.compute")) {
                Stepper(
                    L10n.string("ui.4e1409633e0962fd", "\(binding.wrappedValue.cpuCount)"),
                    value: binding.cpuCount,
                    in: 1...64
                )
                TextField(
                    L10n.string("container.editor.memory_mib"),
                    value: binding.memoryMiB,
                    format: .number
                )
                Picker(L10n.string("vmm.hardware.video"), selection: binding.videoCard) {
                    Text(verbatim: "vmvga").tag("vmvga")
                    Text(verbatim: "vga").tag("vga")
                    Text(verbatim: "cirrus").tag("cirrus")
                }
                Picker(L10n.string("vmm.hardware.keyboard"), selection: binding.keyboardLayout) {
                    Text(verbatim: "Default").tag("Default")
                    Text(verbatim: "en-us").tag("en-us")
                    Text(verbatim: "en-gb").tag("en-gb")
                    Text(verbatim: "de").tag("de")
                    Text(verbatim: "fr").tag("fr")
                    Text(verbatim: "ja").tag("ja")
                }
                Picker(L10n.string("vmm.hardware.boot_from"), selection: binding.bootFrom) {
                    Text(L10n.string("vmm.hardware.boot.disk")).tag("disk")
                    Text(L10n.string("vmm.hardware.boot.iso")).tag("iso")
                }
                Toggle(L10n.string("vmm.hardware.cpu_passthru"), isOn: binding.cpuPassthrough)
                Toggle(L10n.string("vmm.hardware.hyperv"), isOn: binding.hyperVEnlighten)
            }

            Section(L10n.string("vmm.hardware.section.storage")) {
                ForEach(binding.disks.indices, id: \.self) { idx in
                    if !binding.wrappedValue.disks[idx].markedForDeletion {
                        HStack {
                            Text("#\(idx + 1)").frame(width: 28, alignment: .leading)
                            TextField(
                                L10n.string("vmm.hardware.disk_gib"),
                                value: binding.disks[idx].sizeGiB,
                                format: .number
                            )
                            .frame(width: 100)
                            Toggle(L10n.string("vmm.hardware.disk_unmap"), isOn: binding.disks[idx].unmap)
                            Spacer()
                            if binding.wrappedValue.disks.filter({ !$0.markedForDeletion }).count > 1 {
                                Button(role: .destructive) {
                                    if binding.wrappedValue.disks[idx].isNew {
                                        settings?.disks.remove(at: idx)
                                    } else {
                                        settings?.disks[idx].markedForDeletion = true
                                    }
                                } label: {
                                    Image(systemName: "trash")
                                }
                                .buttonStyle(.borderless)
                            }
                        }
                    }
                }
                Button(L10n.string("vmm.hardware.add_disk")) {
                    settings?.disks.append(VirtualMachineDiskConfig(sizeGiB: 20, controllerMode: 1, unmap: true, isNew: true))
                }
            }

            Section(L10n.string("vmm.hardware.section.network")) {
                ForEach(binding.nics.indices, id: \.self) { idx in
                    if !binding.wrappedValue.nics[idx].markedForDeletion {
                        HStack {
                            Picker("", selection: binding.nics[idx].networkID) {
                                ForEach(availableNetworks) { net in
                                    Text(net.name).tag(net.id)
                                }
                            }
                            Text(binding.wrappedValue.nics[idx].macAddress)
                                .font(.caption.monospaced())
                                .foregroundStyle(.secondary)
                            Spacer()
                            Button(role: .destructive) {
                                if binding.wrappedValue.nics[idx].isNew {
                                    settings?.nics.remove(at: idx)
                                } else {
                                    settings?.nics[idx].markedForDeletion = true
                                }
                            } label: {
                                Image(systemName: "trash")
                            }
                            .buttonStyle(.borderless)
                        }
                    }
                }
                Button(L10n.string("vmm.hardware.add_nic")) {
                    let defaultNet = availableNetworks.first?.id ?? ""
                    settings?.nics.append(VirtualMachineNICConfig(networkID: defaultNet, modelType: 1, isNew: true))
                }
            }

            Section(L10n.string("vmm.hardware.section.media")) {
                ForEach(0..<min(2, binding.wrappedValue.isoImages.count), id: \.self) { idx in
                    Picker(L10n.string("vmm.hardware.iso_slot", idx + 1), selection: binding.isoImages[idx]) {
                        Text(L10n.string("vmm.hardware.iso_unmounted")).tag("unmounted")
                        ForEach(availableISOs) { img in
                            Text(img.name).tag(img.id)
                        }
                    }
                }
            }
        }
        .formStyle(.grouped)
    }

    private func load() async {
        isLoading = true
        do {
            settings = try await model.loadVmmHardwareSettings(guestID: machine.id)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage
        }
        isLoading = false
    }

    private func save() async {
        guard let settings else { return }
        isSaving = true
        let ok = await model.saveVmmHardwareSettings(settings)
        isSaving = false
        if ok { dismiss() } else { errorMessage = model.message }
    }
}

// MARK: - 克隆、导出 OVA、新建网络与导入映像弹窗

struct VirtualMachineCloneSheet: View {
    @Bindable var model: ServiceManagementModel
    let machine: VirtualMachine
    @Environment(\.dismiss) private var dismiss

    @State private var newName: String
    @State private var isSubmitting = false

    init(model: ServiceManagementModel, machine: VirtualMachine) {
        self.model = model
        self.machine = machine
        _newName = State(initialValue: "\(machine.name)-clone")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("vmm.clone.title")).font(.title3.weight(.semibold))
            TextField(L10n.string("vmm.clone.new_name"), text: $newName)
                .textFieldStyle(.roundedBorder)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("vmm.action.clone")) {
                    Task {
                        isSubmitting = true
                        let ok = await model.cloneVmmMachine(guestID: machine.id, newName: newName)
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || newName.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 420)
    }
}

struct VirtualMachineExportOVASheet: View {
    @Bindable var model: ServiceManagementModel
    let machine: VirtualMachine
    @Environment(\.dismiss) private var dismiss

    @State private var folderPath = ""
    @State private var isSubmitting = false

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("vmm.export.title")).font(.title3.weight(.semibold))
            Form {
                NasPathPickerField(
                    label: L10n.string("vmm.export.folder"),
                    path: $folderPath,
                    mode: .folder,
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                )
            }
            .formStyle(.grouped)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("vmm.action.export_ova")) {
                    Task {
                        isSubmitting = true
                        let ok = await model.exportVmmMachineOVA(guestID: machine.id, name: machine.name, targetFolderPath: folderPath)
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || folderPath.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 500)
    }
}

struct VirtualMachineCreateNetworkSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var isPrivate = true
    @State private var selectedHostID = ""
    @State private var vlanID = 0
    @State private var interfaces: [VirtualMachineAvailableInterface] = []
    @State private var selectedInterfaceIDs: Set<String> = []
    @State private var isSubmitting = false

    private var hosts: [VirtualizationResource] { model.virtualMachines?.hosts ?? [] }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("vmm.network.create.title")).font(.title3.weight(.semibold))
            Form {
                TextField(L10n.string("vmm.network.name"), text: $name)
                Picker("", selection: $isPrivate) {
                    Text(L10n.string("vmm.network.type.private")).tag(true)
                    Text(L10n.string("vmm.network.type.external")).tag(false)
                }
                .pickerStyle(.segmented)
                if isPrivate {
                    Picker(L10n.string("vmm.network.host"), selection: $selectedHostID) {
                        ForEach(hosts) { host in
                            Text(host.name).tag(host.id)
                        }
                    }
                } else {
                    TextField(L10n.string("vmm.network.vlan"), value: $vlanID, format: .number)
                    Section(L10n.string("vmm.network.interfaces")) {
                        ForEach(interfaces) { iface in
                            Toggle("\(iface.interfaceID) (\(iface.hostID.prefix(8)))", isOn: Binding(
                                get: { selectedInterfaceIDs.contains(iface.id) },
                                set: { checked in
                                    if checked { selectedInterfaceIDs.insert(iface.id) } else { selectedInterfaceIDs.remove(iface.id) }
                                }
                            ))
                        }
                    }
                }
            }
            .formStyle(.grouped)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.create")) {
                    let chosen = interfaces.filter { selectedInterfaceIDs.contains($0.id) }
                    Task {
                        isSubmitting = true
                        let ok = await model.createVmmNetwork(VirtualMachineNetworkCreation(
                            name: name,
                            isPrivate: isPrivate,
                            hostID: selectedHostID,
                            vlanID: vlanID,
                            interfaces: chosen
                        ))
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || name.trimmingCharacters(in: .whitespaces).isEmpty || (isPrivate ? selectedHostID.isEmpty : selectedInterfaceIDs.isEmpty))
            }
        }
        .padding(20)
        .frame(width: 480, height: 380)
        .task {
            selectedHostID = hosts.first?.id ?? ""
            interfaces = (try? await model.loadVmmAvailableInterfaces()) ?? []
        }
    }
}

struct VirtualMachineImportImageSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var type = "iso"
    @State private var nasPath = ""
    @State private var selectedStorageID = ""
    @State private var isSubmitting = false

    private var storages: [VirtualizationResource] { model.virtualMachines?.storages ?? [] }

    private var imageFileExtensions: Set<String> {
        type == "iso" ? ["iso"] : ["img", "vmdk", "vdi", "ova", "qcow2", "raw", "vhd", "vhdx"]
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("vmm.image.import.title")).font(.title3.weight(.semibold))
            Form {
                TextField(L10n.string("vmm.image.name"), text: $name)
                Picker(L10n.string("vmm.image.type"), selection: $type) {
                    Text(L10n.string("vmm.image.type.iso")).tag("iso")
                    Text(L10n.string("vmm.image.type.disk")).tag("disk")
                }
                .pickerStyle(.segmented)
                NasPathPickerField(
                    label: L10n.string("vmm.image.nas_path"),
                    path: $nasPath,
                    mode: .file(allowedExtensions: imageFileExtensions),
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: false) }
                ) { chosen in
                    if name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        let base = ((chosen as NSString).lastPathComponent as NSString).deletingPathExtension
                        if !base.isEmpty { name = base }
                    }
                }
                Picker(L10n.string("vmm.image.storage"), selection: $selectedStorageID) {
                    ForEach(storages) { storage in
                        Text(storage.name).tag(storage.id)
                    }
                }
            }
            .formStyle(.grouped)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("vmm.action.import_image")) {
                    Task {
                        isSubmitting = true
                        let ok = await model.importVmmImageFromNAS(VirtualMachineImageImportRequest(
                            name: name,
                            type: type,
                            nasFilePath: nasPath,
                            storageIDs: selectedStorageID.isEmpty ? [] : [selectedStorageID]
                        ))
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || name.trimmingCharacters(in: .whitespaces).isEmpty || nasPath.trimmingCharacters(in: .whitespaces).isEmpty || selectedStorageID.isEmpty)
            }
        }
        .padding(20)
        .frame(width: 540, height: 340)
        .onAppear {
            selectedStorageID = storages.first?.id ?? ""
        }
    }
}
