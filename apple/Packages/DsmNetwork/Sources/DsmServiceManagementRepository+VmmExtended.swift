import DsmCore
import DsmLocalization
import Foundation

extension DsmServiceManagementRepository {
    private func requireVmmExtCapability(_ apiName: String, preferredVersion: Int? = nil) throws -> (ApiCapability, Int) {
        guard let capability = capabilities[apiName],
              let version = preferredVersion ?? capability.selectedVersion,
              capability.minVersion <= version,
              capability.maxVersion >= version else {
            throw AppError(
                category: .apiUnavailable,
                isRetryable: false,
                safeUserMessage: L10n.string("shared.2096260091060844")
            )
        }
        return (capability, version)
    }

    private func vmmExtCall(
        _ apiName: String,
        method: String,
        preferredVersion: Int? = nil,
        parameters: [String: DsmParameterValue] = [:],
        emptySuccessPayload: DsmDynamicJSON? = nil
    ) async throws -> DsmDynamicJSON {
        let (capability, version) = try requireVmmExtCapability(apiName, preferredVersion: preferredVersion)
        do {
            return try await client.call(
                path: capability.path,
                api: capability.name,
                version: version,
                method: method,
                requestFormat: capability.requestFormat,
                parameters: parameters,
                credential: credential,
                as: DsmDynamicJSON.self,
                emptySuccessPayload: emptySuccessPayload
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    private func vmmExtCallVoid(
        _ apiName: String,
        method: String,
        preferredVersion: Int? = nil,
        parameters: [String: DsmParameterValue] = [:]
    ) async throws {
        let (capability, version) = try requireVmmExtCapability(apiName, preferredVersion: preferredVersion)
        do {
            try await client.callVoid(
                path: capability.path,
                api: capability.name,
                version: version,
                method: method,
                requestFormat: capability.requestFormat,
                parameters: parameters,
                credential: credential
            )
        } catch let error as DsmNetworkError {
            throw DsmErrorMapper.map(error)
        }
    }

    // MARK: - 集群总览

    public func loadVirtualMachineClusterSummary() async throws -> VirtualMachineClusterSummary? {
        guard capabilities[DsmAPIName.virtualizationCluster] != nil else { return nil }
        let payload = try await vmmExtCall(
            DsmAPIName.virtualizationCluster,
            method: "get",
            preferredVersion: 2
        )
        let guestSumm = payload["guest_summ"]
        let hostSumm = payload["host_summ"]
        let repoSumm = payload["repo_summ"]
        return VirtualMachineClusterSummary(
            status: payload.string(["cluster_status"]) ?? "normal",
            runningGuests: Int(guestSumm?.integer(["running"]) ?? 0),
            healthyGuests: Int(guestSumm?.integer(["healthy"]) ?? 0),
            warningGuests: Int(guestSumm?.integer(["warning"]) ?? 0),
            errorGuests: Int(guestSumm?.integer(["error"]) ?? 0),
            healthyHosts: Int(hostSumm?.integer(["healthy"]) ?? 0),
            healthyStorages: Int(repoSumm?.integer(["healthy"]) ?? 0)
        )
    }

    // MARK: - 虚拟机完整硬件读取与编辑

    public func loadVirtualMachineHardwareSettings(guestID: String) async throws -> VirtualMachineHardwareSettings {
        let payload = try await vmmExtCall(
            DsmAPIName.virtualizationGuest,
            method: "get_setting",
            preferredVersion: 1,
            parameters: ["guest_id": .string(guestID)]
        )
        let memoryKiB = Int(payload.integer(["vram_size"]) ?? 1_048_576)
        let memoryMiB = max(256, memoryKiB >= 65_536 ? memoryKiB / 1_024 : memoryKiB)
        let autorunRaw = Int(payload.integer(["autorun"]) ?? 0)
        let startup = VirtualMachineStartupBehavior(rawValue: autorunRaw) ?? .off
        let useUEFI = payload.boolean(["use_ovmf"]) ?? false
        let isos = (payload["iso_images"]?.array ?? []).compactMap(\.scalarString)
        let disks = (payload["vdisks"]?.array ?? []).enumerated().map { idx, row in
            let bytes = row.integer(["size"]) ?? 0
            let gib = max(1, Int(bytes > 10_000 ? bytes / 1_073_741_824 : (row.integer(["vdisk_size"]) ?? 10)))
            return VirtualMachineDiskConfig(
                id: row.string(["vdisk_id"]) ?? "disk-\(idx)",
                vdiskID: row.string(["vdisk_id"]),
                sizeGiB: gib,
                controllerMode: Int(row.integer(["vdisk_mode"]) ?? 1),
                unmap: row.boolean(["unmap"]) ?? false,
                isNew: false
            )
        }
        let nics = (payload["vnics"]?.array ?? []).enumerated().map { idx, row in
            VirtualMachineNICConfig(
                id: row.string(["vnic_id"]) ?? "nic-\(idx)",
                vnicID: row.string(["vnic_id"]),
                networkID: row.string(["network_id"]) ?? "",
                macAddress: row.string(["mac"]) ?? "",
                modelType: Int(row.integer(["vnic_type"]) ?? 1),
                preferSRIOV: row.boolean(["prefer_sriov"]) ?? false,
                isNew: false
            )
        }
        return VirtualMachineHardwareSettings(
            guestID: guestID,
            name: payload.string(["name"]) ?? "",
            description: payload["desc"]?.scalarString ?? "",
            cpuCount: Int(payload.integer(["vcpu_num"]) ?? 1),
            memoryMiB: memoryMiB,
            cpuWeight: Int(payload.integer(["cpu_weight"]) ?? 256),
            startupBehavior: startup,
            originalUseUEFI: useUEFI,
            useUEFI: useUEFI,
            bootFrom: payload.string(["boot_from"]) ?? "disk",
            videoCard: payload.string(["video_card"]) ?? "vmvga",
            keyboardLayout: payload.string(["kb_layout"]) ?? "Default",
            isoImages: isos.count >= 2 ? Array(isos.prefix(2)) : (isos + Array(repeating: "unmounted", count: max(0, 2 - isos.count))),
            usbVersion: Int(payload.integer(["usb_version"]) ?? 0),
            cpuPassthrough: payload.boolean(["cpu_passthru"]) ?? true,
            hyperVEnlighten: payload.boolean(["hyperv_enlighten"]) ?? true,
            disks: disks,
            nics: nics
        )
    }

    public func saveVirtualMachineHardwareSettings(_ settings: VirtualMachineHardwareSettings) async throws {
        var diskPayloads: [[String: DsmJSONValue]] = []
        for (idx, disk) in settings.disks.enumerated() {
            if disk.markedForDeletion {
                if let vdiskID = disk.vdiskID {
                    diskPayloads.append([
                        "type": .string("delete"),
                        "vdisk_id": .string(vdiskID)
                    ])
                }
            } else if disk.isNew {
                diskPayloads.append([
                    "type": .string("add"),
                    "vdisk_size": .integer(max(1, disk.sizeGiB)),
                    "vdisk_mode": .integer(disk.controllerMode),
                    "name": .string("disk-\(idx + 1)"),
                    "unmap": .boolean(disk.unmap),
                    "iops_enable": .boolean(false),
                    "dev_limit": .integer(0),
                    "dev_reservation": .integer(0),
                    "dev_weight": .integer(3),
                    "idx": .integer(idx)
                ])
            } else if let vdiskID = disk.vdiskID {
                diskPayloads.append([
                    "type": .string("edit"),
                    "vdisk_id": .string(vdiskID),
                    "vdisk_size": .integer(max(1, disk.sizeGiB)),
                    "vdisk_mode": .integer(disk.controllerMode),
                    "unmap": .boolean(disk.unmap),
                    "idx": .integer(idx)
                ])
            }
        }
        var nicPayloads: [[String: DsmJSONValue]] = []
        for nic in settings.nics {
            if nic.markedForDeletion {
                if let vnicID = nic.vnicID {
                    nicPayloads.append([
                        "type": .string("delete"),
                        "vnic_id": .string(vnicID)
                    ])
                }
            } else if nic.isNew {
                nicPayloads.append([
                    "type": .string("add"),
                    "network_id": .string(nic.networkID),
                    "mac": .string(nic.macAddress.isEmpty ? Self.generatedVmmMAC() : nic.macAddress),
                    "vnic_type": .integer(nic.modelType),
                    "prefer_sriov": .boolean(nic.preferSRIOV)
                ])
            } else if let vnicID = nic.vnicID {
                nicPayloads.append([
                    "type": .string("edit"),
                    "vnic_id": .string(vnicID),
                    "network_id": .string(nic.networkID),
                    "mac": .string(nic.macAddress),
                    "vnic_type": .integer(nic.modelType),
                    "prefer_sriov": .boolean(nic.preferSRIOV)
                ])
            }
        }
        let isos = settings.isoImages.map { $0.isEmpty ? "unmounted" : $0 }
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationGuest,
            method: "set",
            preferredVersion: 1,
            parameters: [
                "guest_id": .string(settings.guestID),
                "name": .string(settings.name.trimmingCharacters(in: .whitespacesAndNewlines)),
                "desc": .string(settings.description),
                "vcpu_num": .integer(max(1, settings.cpuCount)),
                "vram_size": .integer(max(256, settings.memoryMiB)),
                "cpu_weight": .integer(settings.cpuWeight),
                "autorun": .integer(settings.startupBehavior.rawValue),
                "old_use_ovmf": .boolean(settings.originalUseUEFI),
                "use_ovmf": .boolean(settings.useUEFI),
                "boot_from": .string(settings.bootFrom),
                "video_card": .string(settings.videoCard),
                "kb_layout": .string(settings.keyboardLayout),
                "iso_images": .stringArray(isos),
                "usb_version": .integer(settings.usbVersion),
                "usbs": .stringArray(["unmounted", "unmounted", "unmounted", "unmounted"]),
                "cpu_passthru": .boolean(settings.cpuPassthrough),
                "hyperv_enlighten": .boolean(settings.hyperVEnlighten),
                "cpu_pin_num": .integer(0),
                "vdisks": .objectArray(diskPayloads),
                "vnics": .objectArray(nicPayloads)
            ],
            emptySuccessPayload: .object([:])
        )
    }

    // MARK: - 快照管理

    public func listVirtualMachineSnapshots(guestID: String) async throws -> [VirtualMachineSnapshot] {
        let payload = try await vmmExtCall(
            DsmAPIName.virtualizationProtectionSnap,
            method: "list",
            preferredVersion: 1,
            parameters: ["guest_id": .string(guestID)],
            emptySuccessPayload: .object([:])
        )
        let rows = payload["gsnaps"]?.array ?? payload["guest_snaps"]?.array ?? []
        return rows.compactMap { row in
            guard let id = row.string(["gsnap_id"]) else { return nil }
            return VirtualMachineSnapshot(
                id: id,
                name: row.string(["gsnap_name"]) ?? id,
                description: row["desc"]?.scalarString ?? "",
                createdAtTimestamp: row.integer(["gsnap_time"]) ?? 0,
                createdAtText: row.string(["gsnap_time_str"]) ?? "",
                isLocked: row.boolean(["is_user_locked"]) ?? false,
                status: Int(row.integer(["status"]) ?? 0)
            )
        }.sorted { $0.createdAtTimestamp > $1.createdAtTimestamp }
    }

    public func takeVirtualMachineSnapshot(guestID: String, description: String, isLocked: Bool) async throws {
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationProtectionSnap,
            method: "create_start",
            preferredVersion: 1,
            parameters: [
                "guest_id": .string(guestID),
                "taken_by": .string("admin"),
                "desc": .string(description),
                "is_user_locked": .boolean(isLocked),
                "synovmm_ui_id": .string(UUID().uuidString.lowercased())
            ],
            emptySuccessPayload: .object([:])
        )
        try await Task.sleep(nanoseconds: 1_500_000_000)
    }

    public func updateVirtualMachineSnapshot(id: String, description: String, isLocked: Bool) async throws {
        try await vmmExtCallVoid(
            DsmAPIName.virtualizationProtectionSnap,
            method: "set",
            preferredVersion: 1,
            parameters: [
                "gsnap_id": .string(id),
                "desc": .string(description),
                "is_user_locked": .boolean(isLocked)
            ]
        )
    }

    public func restoreVirtualMachineSnapshot(
        guestID: String,
        snapshotID: String,
        takeSnapshotBeforeRestore: Bool,
        powerOff: Bool
    ) async throws {
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationProtectionSnap,
            method: "restore_start",
            preferredVersion: 1,
            parameters: [
                "gsnap_id": .string(snapshotID),
                "guest_id": .string(guestID),
                "is_gsnap_created": .boolean(takeSnapshotBeforeRestore),
                "poweroff_guest": .boolean(powerOff),
                "synovmm_ui_id": .string(UUID().uuidString.lowercased())
            ],
            emptySuccessPayload: .object([:])
        )
        try await Task.sleep(nanoseconds: 2_000_000_000)
    }

    public func deleteVirtualMachineSnapshots(ids: [String]) async throws {
        guard !ids.isEmpty else { return }
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationProtectionSnap,
            method: "delete_start",
            preferredVersion: 1,
            parameters: [
                "gsnap_ids": .stringArray(ids),
                "deleted_by": .string("user"),
                "site": .string("main")
            ],
            emptySuccessPayload: .object([:])
        )
        try await Task.sleep(nanoseconds: 1_500_000_000)
    }

    // MARK: - 克隆、强制重置与 OVA 导出

    public func cloneVirtualMachine(guestID: String, newName: String) async throws {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationGuestAction,
            method: "clone",
            preferredVersion: 1,
            parameters: [
                "guest_id": .string(guestID),
                "name": .string(trimmed),
                "clone_num": .integer(1),
                "synovmm_ui_id": .string(UUID().uuidString.lowercased())
            ],
            emptySuccessPayload: .object([:])
        )
        try await Task.sleep(nanoseconds: 2_000_000_000)
    }

    public func forceResetVirtualMachine(guestID: String) async throws {
        try await vmmExtCallVoid(
            DsmAPIName.virtualizationGuestAction,
            method: "reset",
            preferredVersion: 1,
            parameters: ["guest_id": .string(guestID)]
        )
    }

    public func exportVirtualMachineOVA(guestID: String, name: String, targetFolderPath: String) async throws {
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationGuestAction,
            method: "export",
            preferredVersion: 1,
            parameters: [
                "guest_id": .string(guestID),
                "name": .string(name),
                "target_ova_path": .string(targetFolderPath),
                "ova_mode": .integer(1),
                "synovmm_ui_id": .string(UUID().uuidString.lowercased())
            ],
            emptySuccessPayload: .object([:])
        )
    }

    // MARK: - 虚拟网络创建与物理网口发现

    public func loadVirtualMachineAvailableInterfaces() async throws -> [VirtualMachineAvailableInterface] {
        let payload = try await vmmExtCall(
            DsmAPIName.virtualizationNetwork,
            method: "list_avail_interface",
            preferredVersion: 1,
            emptySuccessPayload: .object([:])
        )
        return (payload["interfaces"]?.array ?? []).compactMap { row in
            guard let hostID = row.string(["host_id"]),
                  let ifaceID = row.string(["interface_id"]) else { return nil }
            return VirtualMachineAvailableInterface(
                hostID: hostID,
                interfaceID: ifaceID,
                isChecked: row.boolean(["checked"]) ?? false
            )
        }
    }

    public func createVirtualMachineNetwork(_ request: VirtualMachineNetworkCreation) async throws {
        let trimmed = request.name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        var params: [String: DsmParameterValue] = [
            "name": .string(trimmed),
            "type": .string(request.isPrivate ? "private" : "external")
        ]
        if request.isPrivate {
            params["host_id"] = .string(request.hostID)
        } else {
            params["vlan_id"] = .integer(max(0, request.vlanID))
            params["interfaces"] = .objectArray(request.interfaces.map {
                [
                    "host_id": .string($0.hostID),
                    "interface_id": .string($0.interfaceID)
                ]
            })
        }
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationNetwork,
            method: "create",
            preferredVersion: 1,
            parameters: params,
            emptySuccessPayload: .object([:])
        )
    }

    // MARK: - 从 NAS 共享文件夹导入 ISO / 磁盘映像

    public func importVirtualMachineImageFromNAS(_ request: VirtualMachineImageImportRequest) async throws {
        let trimmedName = request.name.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedPath = request.nasFilePath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedName.isEmpty, !trimmedPath.isEmpty, !request.storageIDs.isEmpty else { return }
        if capabilities[DsmAPIName.virtualizationAPIGuestImage] != nil {
            _ = try await vmmExtCall(
                DsmAPIName.virtualizationAPIGuestImage,
                method: "create",
                preferredVersion: 1,
                parameters: [
                    "image_name": .string(trimmedName),
                    "type": .string(request.type),
                    "ds_file_path": .string(trimmedPath),
                    "storage_ids": .stringArray(request.storageIDs),
                    "auto_clean_task": .boolean(true)
                ],
                emptySuccessPayload: .object([:])
            )
            return
        }
        _ = try await vmmExtCall(
            DsmAPIName.virtualizationGuestImage,
            method: "create",
            preferredVersion: 2,
            parameters: [
                "name": .string(trimmedName),
                "type": .string(request.type),
                "ds_file_path": .string(trimmedPath),
                "image_repos": .stringArray(request.storageIDs),
                "get_patch_by": .string("ds")
            ],
            emptySuccessPayload: .object([:])
        )
    }

    private static func generatedVmmMAC() -> String {
        let bytes = (0..<3).map { _ in Int.random(in: 0...255) }
        return String(format: "02:11:32:%02x:%02x:%02x", bytes[0], bytes[1], bytes[2])
    }
}
