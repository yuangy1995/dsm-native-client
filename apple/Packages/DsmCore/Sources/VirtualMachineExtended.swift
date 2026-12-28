import DsmLocalization
import Foundation

/// VMM 集群健康总览。
public struct VirtualMachineClusterSummary: Equatable, Sendable {
    public let status: String
    public let runningGuests: Int
    public let healthyGuests: Int
    public let warningGuests: Int
    public let errorGuests: Int
    public let healthyHosts: Int
    public let healthyStorages: Int

    public init(
        status: String,
        runningGuests: Int,
        healthyGuests: Int,
        warningGuests: Int,
        errorGuests: Int,
        healthyHosts: Int,
        healthyStorages: Int
    ) {
        self.status = status
        self.runningGuests = runningGuests
        self.healthyGuests = healthyGuests
        self.warningGuests = warningGuests
        self.errorGuests = errorGuests
        self.healthyHosts = healthyHosts
        self.healthyStorages = healthyStorages
    }
}

/// 虚拟机快照记录（对齐 `SYNO.Virtualization.GuestProtect.Snap` `gsnaps` 结构）。
public struct VirtualMachineSnapshot: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let description: String
    public let createdAtTimestamp: Int64
    public let createdAtText: String
    public let isLocked: Bool
    public let status: Int

    public init(
        id: String,
        name: String,
        description: String,
        createdAtTimestamp: Int64,
        createdAtText: String,
        isLocked: Bool,
        status: Int
    ) {
        self.id = id
        self.name = name
        self.description = description
        self.createdAtTimestamp = createdAtTimestamp
        self.createdAtText = createdAtText
        self.isLocked = isLocked
        self.status = status
    }
}

/// 虚拟机磁盘配置条目。
public struct VirtualMachineDiskConfig: Identifiable, Equatable, Sendable {
    public var id: String
    public var vdiskID: String?
    public var sizeGiB: Int
    public var controllerMode: Int
    public var unmap: Bool
    public var isNew: Bool
    public var markedForDeletion: Bool

    public init(
        id: String = UUID().uuidString,
        vdiskID: String? = nil,
        sizeGiB: Int = 20,
        controllerMode: Int = 1,
        unmap: Bool = false,
        isNew: Bool = false,
        markedForDeletion: Bool = false
    ) {
        self.id = id
        self.vdiskID = vdiskID
        self.sizeGiB = sizeGiB
        self.controllerMode = controllerMode
        self.unmap = unmap
        self.isNew = isNew
        self.markedForDeletion = markedForDeletion
    }
}

/// 虚拟机网卡配置条目。
public struct VirtualMachineNICConfig: Identifiable, Equatable, Sendable {
    public var id: String
    public var vnicID: String?
    public var networkID: String
    public var macAddress: String
    public var modelType: Int
    public var preferSRIOV: Bool
    public var isNew: Bool
    public var markedForDeletion: Bool

    public init(
        id: String = UUID().uuidString,
        vnicID: String? = nil,
        networkID: String = "",
        macAddress: String = "",
        modelType: Int = 1,
        preferSRIOV: Bool = false,
        isNew: Bool = false,
        markedForDeletion: Bool = false
    ) {
        self.id = id
        self.vnicID = vnicID
        self.networkID = networkID
        self.macAddress = macAddress
        self.modelType = modelType
        self.preferSRIOV = preferSRIOV
        self.isNew = isNew
        self.markedForDeletion = markedForDeletion
    }
}

/// 虚拟机完整硬件与高级配置（用于详情检视与多盘/多网卡/ISO/显卡/键盘编辑）。
public struct VirtualMachineHardwareSettings: Equatable, Sendable {
    public let guestID: String
    public var name: String
    public var description: String
    public var cpuCount: Int
    public var memoryMiB: Int
    public var cpuWeight: Int
    public var startupBehavior: VirtualMachineStartupBehavior
    public let originalUseUEFI: Bool
    public var useUEFI: Bool
    public var bootFrom: String
    public var videoCard: String
    public var keyboardLayout: String
    public var isoImages: [String]
    public var usbVersion: Int
    public var cpuPassthrough: Bool
    public var hyperVEnlighten: Bool
    public var disks: [VirtualMachineDiskConfig]
    public var nics: [VirtualMachineNICConfig]

    public init(
        guestID: String,
        name: String,
        description: String,
        cpuCount: Int,
        memoryMiB: Int,
        cpuWeight: Int,
        startupBehavior: VirtualMachineStartupBehavior,
        originalUseUEFI: Bool,
        useUEFI: Bool,
        bootFrom: String,
        videoCard: String,
        keyboardLayout: String,
        isoImages: [String],
        usbVersion: Int,
        cpuPassthrough: Bool,
        hyperVEnlighten: Bool,
        disks: [VirtualMachineDiskConfig],
        nics: [VirtualMachineNICConfig]
    ) {
        self.guestID = guestID
        self.name = name
        self.description = description
        self.cpuCount = cpuCount
        self.memoryMiB = memoryMiB
        self.cpuWeight = cpuWeight
        self.startupBehavior = startupBehavior
        self.originalUseUEFI = originalUseUEFI
        self.useUEFI = useUEFI
        self.bootFrom = bootFrom
        self.videoCard = videoCard
        self.keyboardLayout = keyboardLayout
        self.isoImages = isoImages
        self.usbVersion = usbVersion
        self.cpuPassthrough = cpuPassthrough
        self.hyperVEnlighten = hyperVEnlighten
        self.disks = disks
        self.nics = nics
    }
}

/// VMM 可用物理网口条目（用于创建外部虚拟交换机）。
public struct VirtualMachineAvailableInterface: Identifiable, Equatable, Sendable {
    public var id: String { "\(hostID):\(interfaceID)" }
    public let hostID: String
    public let interfaceID: String
    public let isChecked: Bool

    public init(hostID: String, interfaceID: String, isChecked: Bool) {
        self.hostID = hostID
        self.interfaceID = interfaceID
        self.isChecked = isChecked
    }
}

/// VMM 虚拟网络新建请求。
public struct VirtualMachineNetworkCreation: Equatable, Sendable {
    public var name: String
    public var isPrivate: Bool
    public var hostID: String
    public var vlanID: Int
    public var interfaces: [VirtualMachineAvailableInterface]

    public init(
        name: String,
        isPrivate: Bool = true,
        hostID: String = "",
        vlanID: Int = 0,
        interfaces: [VirtualMachineAvailableInterface] = []
    ) {
        self.name = name
        self.isPrivate = isPrivate
        self.hostID = hostID
        self.vlanID = vlanID
        self.interfaces = interfaces
    }
}

/// VMM 从 NAS 共享目录导入 ISO 或磁盘映像的请求。
public struct VirtualMachineImageImportRequest: Equatable, Sendable {
    public var name: String
    /// 映像类型：iso 或 disk。
    public var type: String
    public var nasFilePath: String
    public var storageIDs: [String]

    public init(name: String, type: String = "iso", nasFilePath: String, storageIDs: [String]) {
        self.name = name
        self.type = type
        self.nasFilePath = nasFilePath
        self.storageIDs = storageIDs
    }
}

public extension ServiceManagementRepository {
    private static func vmmExtendedUnavailable() -> AppError {
        AppError(
            category: .apiUnavailable,
            isRetryable: false,
            safeUserMessage: L10n.string("shared.2096260091060844")
        )
    }

    func loadVirtualMachineClusterSummary() async throws -> VirtualMachineClusterSummary? {
        nil
    }

    func loadVirtualMachineHardwareSettings(guestID: String) async throws -> VirtualMachineHardwareSettings {
        throw Self.vmmExtendedUnavailable()
    }

    func saveVirtualMachineHardwareSettings(_ settings: VirtualMachineHardwareSettings) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func listVirtualMachineSnapshots(guestID: String) async throws -> [VirtualMachineSnapshot] {
        []
    }

    func takeVirtualMachineSnapshot(guestID: String, description: String, isLocked: Bool) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func updateVirtualMachineSnapshot(id: String, description: String, isLocked: Bool) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func restoreVirtualMachineSnapshot(
        guestID: String,
        snapshotID: String,
        takeSnapshotBeforeRestore: Bool,
        powerOff: Bool
    ) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func deleteVirtualMachineSnapshots(ids: [String]) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func cloneVirtualMachine(guestID: String, newName: String) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func forceResetVirtualMachine(guestID: String) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func exportVirtualMachineOVA(guestID: String, name: String, targetFolderPath: String) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func loadVirtualMachineAvailableInterfaces() async throws -> [VirtualMachineAvailableInterface] {
        []
    }

    func createVirtualMachineNetwork(_ request: VirtualMachineNetworkCreation) async throws {
        throw Self.vmmExtendedUnavailable()
    }

    func importVirtualMachineImageFromNAS(_ request: VirtualMachineImageImportRequest) async throws {
        throw Self.vmmExtendedUnavailable()
    }
}
