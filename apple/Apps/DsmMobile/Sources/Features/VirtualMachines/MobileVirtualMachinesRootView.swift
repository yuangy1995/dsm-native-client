import DsmCore
import DsmLocalization
import SwiftUI

private struct MobileVirtualMachineRoute: Hashable, Identifiable {
    let machine: VirtualMachine
    var id: String { machine.id }
    static func == (lhs: Self, rhs: Self) -> Bool { lhs.machine.id == rhs.machine.id }
    func hash(into hasher: inout Hasher) { hasher.combine(machine.id) }
}

/// 虚拟机模块根视图：顶部下划线分类栏（虚拟机 / 映像 / 网络 / 保护），严格遵循矩阵边界与控制台安全隔离规范。
struct MobileVirtualMachinesRootView: View {
    let context: MobileWorkspaceContext

    @State private var store: MobileVirtualMachinesStore
    @State private var selectedMachineRoute: MobileVirtualMachineRoute?
    @State private var editMachineRoute: MobileVirtualMachineRoute?
    @State private var showCreatePage = false
    @State private var activeMenuMachineID: String?

    @State private var forcePowerOffTarget: VirtualMachine?
    @State private var deleteMachineTarget: VirtualMachine?
    @State private var deleteImageTarget: VirtualMachineImageState?
    @State private var renameNetworkTarget: VirtualMachineNetworkState?
    @State private var renameNetworkDraft = ""
    @State private var deleteNetworkTarget: VirtualMachineNetworkState?

    @Environment(\.lsPalette) private var palette
    @Environment(\.scenePhase) private var scenePhase

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobileVirtualMachinesStore(context: context))
    }

    var body: some View {
        VStack(spacing: 0) {
            topControlHeader
            contentArea
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsPageBackground()
        .task {
            await store.handleAppear()
        }
        .onChange(of: context.isVisible(.virtualMachines)) { _, visible in
            store.handleVisibilityChanged(visible)
        }
        .onChange(of: context.isActive) { _, active in
            if !active {
                store.closeConsole()
                store.stopPolling()
            }
        }
        .onChange(of: context.isForeground) { _, foreground in
            if !foreground {
                store.closeConsole()
                store.stopPolling()
            }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase != .active {
                store.closeConsole()
            }
        }
        .onDisappear {
            store.stopPolling()
        }
        .navigationDestination(item: $selectedMachineRoute) { route in
            MobileVirtualMachineDetailView(store: store, initialMachine: route.machine)
        }
        .navigationDestination(item: $editMachineRoute) { route in
            MobileVirtualMachineEditSettingsView(store: store, machine: route.machine)
        }
        .navigationDestination(isPresented: $showCreatePage) {
            MobileVirtualMachineCreateView(store: store) {
                showCreatePage = false
            }
        }
        .fullScreenCover(
            item: Binding(
                get: { store.activeConsole },
                set: { if $0 == nil { store.closeConsole() } }
            ),
            onDismiss: { store.closeConsole() }
        ) { presentation in
            MobileVirtualMachineConsoleScreen(
                presentation: presentation,
                toasts: context.toasts,
                onClose: { store.closeConsole() }
            )
        }
        .lsDialog(item: $forcePowerOffTarget) { machine in
            LSDialogCard(
                systemImage: "power",
                tint: palette.danger,
                title: L10n.string("ios.vms.force-off.title"),
                message: L10n.string("ios.vms.force-off.message", machine.name)
            ) {
                Button(role: .destructive) {
                    forcePowerOffTarget = nil
                    Task { _ = await store.controlPower(machine, action: .powerOff) }
                } label: {
                    Text(L10n.string("ios.vms.action.force-off"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    forcePowerOffTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deleteMachineTarget) { machine in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.vms.delete.title"),
                message: L10n.string("ios.vms.delete.message", machine.name)
            ) {
                Button(role: .destructive) {
                    deleteMachineTarget = nil
                    Task { _ = await store.deleteMachine(machine) }
                } label: {
                    Text(L10n.string("ios.vms.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    deleteMachineTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deleteImageTarget) { image in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.vms.image.delete.title"),
                message: L10n.string("ios.vms.image.delete.message", image.name ?? image.id)
            ) {
                Button(role: .destructive) {
                    deleteImageTarget = nil
                    Task { _ = await store.deleteImage(image) }
                } label: {
                    Text(L10n.string("ios.vms.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    deleteImageTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $renameNetworkTarget) { network in
            LSDialogCard(
                systemImage: "pencil",
                title: L10n.string("ios.vms.network.rename.title"),
                message: L10n.string("ios.vms.network.rename.message", network.name)
            ) {
                LSDialogTextField(
                    placeholder: L10n.string("ios.vms.network.rename.placeholder"),
                    text: $renameNetworkDraft
                )
            } actions: {
                Button {
                    let name = renameNetworkDraft
                    renameNetworkTarget = nil
                    Task { _ = await store.renameNetwork(network, newName: name) }
                } label: {
                    Text(L10n.string("ios.vms.action.save"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!VirtualMachineNetworkState.isValidName(renameNetworkDraft.trimmingCharacters(in: .whitespacesAndNewlines)))

                Button(L10n.string("ios.common.cancel")) {
                    renameNetworkTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deleteNetworkTarget) { network in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.vms.network.delete.title"),
                message: L10n.string("ios.vms.network.delete.message", network.name)
            ) {
                Button(role: .destructive) {
                    deleteNetworkTarget = nil
                    Task { _ = await store.deleteNetwork(network) }
                } label: {
                    Text(L10n.string("ios.vms.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    deleteNetworkTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    // MARK: - 顶部下划线分类栏

    private var topControlHeader: some View {
        HStack(spacing: 6) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 18) {
                    ForEach(MobileVirtualMachinesTab.allCases) { tab in
                        let selected = store.selectedTab == tab
                        Button {
                            store.selectedTab = tab
                        } label: {
                            VStack(spacing: 8) {
                                Text(L10n.string(tab.titleKey))
                                    .font(.subheadline.weight(selected ? .semibold : .regular))
                                    .foregroundStyle(selected ? palette.accent : .secondary)
                                    .lineLimit(1)
                                Rectangle()
                                    .fill(selected ? palette.accent : .clear)
                                    .frame(height: 2.5)
                                    .clipShape(Capsule())
                            }
                            .padding(.top, 10)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(selected ? .isSelected : [])
                        .accessibilityIdentifier("vms.tab.\(tab.rawValue)")
                    }
                }
                .padding(.leading, 16)
                .padding(.trailing, 8)
            }

            HStack(spacing: 2) {
                if store.selectedTab == .machines && store.supportsCreation {
                    Button {
                        showCreatePage = true
                    } label: {
                        Image(systemName: "plus")
                            .font(.system(size: 17, weight: .medium))
                            .foregroundStyle(palette.accent)
                            .frame(width: 36, height: 36)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.vms.create.entry"))
                }

                Button {
                    Task { await store.loadAll(force: true) }
                } label: {
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(.secondary)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.vms.action.refresh"))
            }
            .padding(.trailing, 10)
        }
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    @ViewBuilder
    private var contentArea: some View {
        if store.isLoading && store.snapshot == nil {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string("ios.vms.loading"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.errorMessage, store.snapshot == nil {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.vms.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.vms.action.retry")) {
                    Task { await store.loadAll(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else {
            switch store.selectedTab {
            case .machines:
                machinesListView
            case .images:
                imagesListView
            case .networks:
                networksListView
            case .protection:
                protectionListView
            }
        }
    }

    // MARK: - 虚拟机清单

    @ViewBuilder
    private var machinesListView: some View {
        if store.machines.isEmpty {
            LSEmptyState(
                systemImage: "desktopcomputer",
                title: L10n.string("ios.vms.empty.title"),
                message: L10n.string("ios.vms.empty.message")
            ) {
                if store.supportsCreation {
                    Button(L10n.string("ios.vms.create.entry")) {
                        showCreatePage = true
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 200)
                }
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.machines) { machine in
                        machineCard(machine)
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        }
    }

    private func machineCard(_ machine: VirtualMachine) -> some View {
        let status = MobileVirtualMachineStatus(rawStatus: machine.status)
        let eligibility = store.eligibility(for: machine)
        let isBusy = store.busyMachineIDs.contains(machine.id)
        let menuPresented = Binding(
            get: { activeMenuMachineID == machine.id },
            set: { activeMenuMachineID = $0 ? machine.id : nil }
        )

        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 8) {
                Button {
                    selectedMachineRoute = MobileVirtualMachineRoute(machine: machine)
                } label: {
                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 8) {
                            Text(machine.name)
                                .font(.body.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            machineStatusBadge(status)
                        }
                        if let host = machine.host, !host.isEmpty {
                            Text(host)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)

                if isBusy {
                    ProgressView()
                        .frame(width: 32, height: 32)
                } else {
                    HStack(spacing: 4) {
                        if eligibility.canOpenConsole {
                            Button {
                                Task { await store.openConsole(for: machine) }
                            } label: {
                                Label(L10n.string("ios.vms.action.console"), systemImage: "display")
                                    .font(.caption.weight(.semibold))
                                    .foregroundStyle(palette.accent)
                                    .padding(.horizontal, 10)
                                    .frame(minHeight: 30)
                                    .background(palette.accent.opacity(0.12), in: Capsule())
                            }
                            .buttonStyle(.plain)
                            .disabled(store.isOpeningConsole)
                            .accessibilityIdentifier("vms.quick.console.\(machine.id)")
                        } else if eligibility.canPowerOn {
                            Button {
                                Task { _ = await store.controlPower(machine, action: .powerOn) }
                            } label: {
                                Label(L10n.string("ios.vms.action.power-on"), systemImage: "play.fill")
                                    .font(.caption.weight(.semibold))
                                    .foregroundStyle(palette.accent)
                                    .padding(.horizontal, 10)
                                    .frame(minHeight: 30)
                                    .background(palette.accent.opacity(0.12), in: Capsule())
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("vms.quick.power-on.\(machine.id)")
                        }

                        Button {
                            activeMenuMachineID = machine.id
                        } label: {
                            Image(systemName: "ellipsis")
                                .font(.system(size: 16, weight: .semibold))
                                .foregroundStyle(.secondary)
                                .frame(width: 32, height: 34)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ios.common.more"))
                        .lsPopover(isPresented: menuPresented, arrowEdge: .top) {
                            machineActionMenu(machine, eligibility: eligibility)
                        }
                    }
                }
            }

            Button {
                selectedMachineRoute = MobileVirtualMachineRoute(machine: machine)
            } label: {
                HStack(spacing: 14) {
                    if let cpu = machine.cpuCount {
                        Label(L10n.string("ios.vms.metric.vcpu", cpu), systemImage: "cpu")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .monospacedDigit()
                    }
                    Label(MobileVirtualMachineFormat.memory(machine.memoryBytes), systemImage: "memorychip")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                    if let ip = machine.ipAddress, !ip.isEmpty {
                        Label(ip, systemImage: "network")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                    Spacer()
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        }
        .padding(14)
        .lsCard()
    }

    private func machineActionMenu(_ machine: VirtualMachine, eligibility: MobileVirtualMachineEligibility) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            LSMenuRow(title: L10n.string("ios.vms.action.details"), systemImage: "info.circle") {
                activeMenuMachineID = nil
                selectedMachineRoute = MobileVirtualMachineRoute(machine: machine)
            }
            if eligibility.canOpenConsole {
                LSMenuRow(title: L10n.string("ios.vms.action.console"), systemImage: "display") {
                    activeMenuMachineID = nil
                    Task { await store.openConsole(for: machine) }
                }
            }
            if eligibility.canEditBasicSettings {
                LSMenuRow(title: L10n.string("ios.vms.action.edit-settings"), systemImage: "slider.horizontal.3") {
                    activeMenuMachineID = nil
                    editMachineRoute = MobileVirtualMachineRoute(machine: machine)
                }
            }
            LSMenuDivider()
            if eligibility.canPowerOn {
                LSMenuRow(title: L10n.string("ios.vms.action.power-on"), systemImage: "play.circle") {
                    activeMenuMachineID = nil
                    Task { _ = await store.controlPower(machine, action: .powerOn) }
                }
            }
            if eligibility.canShutdown {
                LSMenuRow(title: L10n.string("ios.vms.action.shutdown"), systemImage: "power") {
                    activeMenuMachineID = nil
                    Task { _ = await store.controlPower(machine, action: .shutdown) }
                }
            }
            if eligibility.canRestart {
                LSMenuRow(title: L10n.string("ios.vms.action.restart"), systemImage: "arrow.clockwise.circle") {
                    activeMenuMachineID = nil
                    Task { _ = await store.controlPower(machine, action: .restart) }
                }
            }
            if eligibility.canForcePowerOff {
                LSMenuRow(title: L10n.string("ios.vms.action.force-off"), systemImage: "bolt.slash", role: .destructive) {
                    activeMenuMachineID = nil
                    forcePowerOffTarget = machine
                }
            }
            if eligibility.canDelete {
                LSMenuDivider()
                LSMenuRow(title: L10n.string("ios.vms.action.delete"), systemImage: "trash", role: .destructive) {
                    activeMenuMachineID = nil
                    deleteMachineTarget = machine
                }
            }
        }
    }

    private func machineStatusBadge(_ status: MobileVirtualMachineStatus) -> some View {
        let color: Color = switch status {
        case .running: palette.success
        case .transitioning: palette.accent
        case .shutdown, .other: .secondary
        case .error: palette.danger
        }
        return Text(L10n.string(status.titleKey))
            .font(.caption2.weight(.semibold))
            .foregroundStyle(color)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(color.opacity(0.12), in: Capsule())
    }

    // MARK: - 映像管理

    @ViewBuilder
    private var imagesListView: some View {
        if !store.images.isEmpty {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.images) { image in
                        let isBusy = store.busyImageIDs.contains(image.id)
                        HStack(spacing: 12) {
                            VStack(alignment: .leading, spacing: 4) {
                                Text(image.name ?? image.id)
                                    .font(.body.weight(.semibold))
                                    .lineLimit(1)
                                HStack(spacing: 8) {
                                    if let type = image.type, !type.isEmpty {
                                        Text(type.uppercased())
                                            .font(.caption2.weight(.semibold))
                                            .foregroundStyle(palette.accent)
                                            .padding(.horizontal, 7)
                                            .padding(.vertical, 2)
                                            .background(palette.accent.opacity(0.12), in: Capsule())
                                    }
                                    if image.isInUse == true {
                                        Text(L10n.string("ios.vms.image.in-use"))
                                            .font(.caption)
                                            .foregroundStyle(palette.success)
                                    }
                                }
                            }
                            Spacer(minLength: 8)
                            if isBusy {
                                ProgressView()
                            } else if image.canDelete {
                                Button {
                                    deleteImageTarget = image
                                } label: {
                                    Image(systemName: "trash")
                                        .font(.system(size: 16, weight: .medium))
                                        .foregroundStyle(palette.danger)
                                        .frame(width: 36, height: 36)
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel(L10n.string("ios.vms.action.delete"))
                            }
                        }
                        .padding(14)
                        .lsCard()
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        } else if !store.fallbackImages.isEmpty {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.fallbackImages) { image in
                        VStack(alignment: .leading, spacing: 4) {
                            Text(image.name).font(.body.weight(.semibold))
                            if let detail = image.detail, !detail.isEmpty {
                                Text(detail).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(14)
                        .lsCard()
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        } else {
            LSEmptyState(
                systemImage: "opticaldisc",
                title: L10n.string("ios.vms.images.empty.title"),
                message: L10n.string("ios.vms.images.empty.message")
            )
        }
    }

    // MARK: - 网络管理

    @ViewBuilder
    private var networksListView: some View {
        if !store.networks.isEmpty {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.networks) { network in
                        let isBusy = store.busyNetworkIDs.contains(network.id)
                        HStack(spacing: 12) {
                            VStack(alignment: .leading, spacing: 5) {
                                HStack(spacing: 8) {
                                    Text(network.name)
                                        .font(.body.weight(.semibold))
                                        .lineLimit(1)
                                    Text(network.type)
                                        .font(.caption2.weight(.semibold))
                                        .foregroundStyle(.secondary)
                                        .padding(.horizontal, 7)
                                        .padding(.vertical, 2)
                                        .background(palette.fill, in: Capsule())
                                }
                                HStack(spacing: 10) {
                                    if network.vlanID > 0 {
                                        Text(L10n.string("ios.vms.network.vlan", network.vlanID))
                                            .font(.caption)
                                            .foregroundStyle(.secondary)
                                            .monospacedDigit()
                                    }
                                    Text(L10n.string("ios.vms.network.guests", network.guests.count))
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                }
                            }
                            Spacer(minLength: 8)
                            if isBusy {
                                ProgressView()
                            } else if store.supportsNetworkManagement {
                                HStack(spacing: 4) {
                                    Button {
                                        renameNetworkDraft = network.name
                                        renameNetworkTarget = network
                                    } label: {
                                        Image(systemName: "pencil")
                                            .font(.system(size: 15, weight: .medium))
                                            .foregroundStyle(palette.accent)
                                            .frame(width: 36, height: 36)
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel(L10n.string("ios.vms.network.rename.action"))

                                    Button {
                                        deleteNetworkTarget = network
                                    } label: {
                                        Image(systemName: "trash")
                                            .font(.system(size: 15, weight: .medium))
                                            .foregroundStyle(palette.danger)
                                            .frame(width: 36, height: 36)
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel(L10n.string("ios.vms.action.delete"))
                                }
                            }
                        }
                        .padding(14)
                        .lsCard()
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        } else if !store.fallbackNetworks.isEmpty {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.fallbackNetworks) { network in
                        VStack(alignment: .leading, spacing: 4) {
                            Text(network.name).font(.body.weight(.semibold))
                            if let detail = network.detail, !detail.isEmpty {
                                Text(detail).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(14)
                        .lsCard()
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        } else {
            LSEmptyState(
                systemImage: "network",
                title: L10n.string("ios.vms.networks.empty.title"),
                message: L10n.string("ios.vms.networks.empty.message")
            )
        }
    }

    // MARK: - 保护（只读）

    @ViewBuilder
    private var protectionListView: some View {
        let summary = store.protectionSummary
        if summary.isUnavailable {
            LSEmptyState(
                systemImage: "shield.slash",
                title: L10n.string("ios.vms.protection.unavailable.title"),
                message: L10n.string("ios.vms.protection.unavailable.message")
            )
        } else if summary.hasReadError {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.vms.error.title"),
                message: L10n.string("ios.vms.protection.error.load")
            ) {
                Button(L10n.string("ios.vms.action.retry")) {
                    Task { await store.loadAll(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 180)
            }
        } else if summary.isEmpty {
            LSEmptyState(
                systemImage: "shield",
                title: L10n.string("ios.vms.protection.empty.title"),
                message: L10n.string("ios.vms.protection.empty.message")
            )
        } else {
            ScrollView {
                VStack(spacing: 18) {
                    if !summary.plans.isEmpty {
                        LSFormSection(title: L10n.string("ios.vms.protection.plans")) {
                            ForEach(summary.plans) { plan in
                                LSValueRow(
                                    systemImage: "shield.checkered",
                                    label: plan.name,
                                    value: plan.status ?? plan.detail,
                                    showsChevron: false
                                )
                            }
                        }
                    }
                    if !summary.schedulePolicies.isEmpty {
                        LSFormSection(title: L10n.string("ios.vms.protection.schedules")) {
                            ForEach(summary.schedulePolicies) { item in
                                LSValueRow(
                                    systemImage: "calendar.badge.clock",
                                    label: item.name,
                                    value: item.detail,
                                    showsChevron: false
                                )
                            }
                        }
                    }
                    if !summary.retentionPolicies.isEmpty {
                        LSFormSection(title: L10n.string("ios.vms.protection.retentions")) {
                            ForEach(summary.retentionPolicies) { item in
                                LSValueRow(
                                    systemImage: "clock.arrow.circlepath",
                                    label: item.name,
                                    value: item.detail,
                                    showsChevron: false
                                )
                            }
                        }
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        }
    }
}
