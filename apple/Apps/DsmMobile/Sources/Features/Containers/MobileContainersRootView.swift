import DsmCore
import DsmLocalization
import SwiftUI

private struct MobileContainerRoute: Hashable, Identifiable {
    let container: ContainerInstance
    var id: String { container.id }
    static func == (lhs: Self, rhs: Self) -> Bool { lhs.container.id == rhs.container.id }
    func hash(into hasher: inout Hasher) { hasher.combine(container.id) }
}

/// 容器模块根视图：顶部下划线分类栏（容器 / 映像 / 网络），严格遵循矩阵边界。
struct MobileContainersRootView: View {
    let context: MobileWorkspaceContext

    @State private var store: MobileContainersStore
    @State private var selectedContainerRoute: MobileContainerRoute?
    @State private var activeMenuContainerID: String?
    @State private var deleteContainerTarget: ContainerInstance?
    @State private var deleteImageTarget: ContainerImage?
    @State private var deleteNetworkTarget: ContainerNetwork?
    @State private var showPullRegistryPage = false
    @State private var showCreateNetworkPage = false

    @Environment(\.lsPalette) private var palette

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobileContainersStore(context: context))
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
        .onChange(of: context.isVisible(.containers)) { _, visible in
            store.handleVisibilityChanged(visible)
        }
        .onDisappear {
            store.stopPolling()
        }
        .navigationDestination(item: $selectedContainerRoute) { route in
            MobileContainerDetailView(store: store, initialContainer: route.container)
        }
        .navigationDestination(isPresented: $showPullRegistryPage) {
            MobileContainerRegistryPullView(store: store) {
                showPullRegistryPage = false
            }
        }
        .navigationDestination(isPresented: $showCreateNetworkPage) {
            MobileContainerCreateNetworkView(store: store) {
                showCreateNetworkPage = false
            }
        }
        .lsDialog(item: $deleteContainerTarget) { target in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.containers.delete.title"),
                message: L10n.string("ios.containers.delete.message", target.name)
            ) {
                Button(role: .destructive) {
                    deleteContainerTarget = nil
                    Task { _ = await store.deleteContainer(target) }
                } label: {
                    Text(L10n.string("ios.containers.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    deleteContainerTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deleteImageTarget) { target in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.containers.image.delete.title"),
                message: L10n.string("ios.containers.image.delete.message", "\(target.repository):\(target.tag)")
            ) {
                Button(role: .destructive) {
                    deleteImageTarget = nil
                    Task { _ = await store.deleteImage(target) }
                } label: {
                    Text(L10n.string("ios.containers.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    deleteImageTarget = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deleteNetworkTarget) { target in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.containers.network.delete.title"),
                message: L10n.string("ios.containers.network.delete.message", target.name)
            ) {
                Button(role: .destructive) {
                    deleteNetworkTarget = nil
                    Task { _ = await store.deleteNetwork(target) }
                } label: {
                    Text(L10n.string("ios.containers.action.delete"))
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
                    ForEach(MobileContainersTab.allCases) { tab in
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
                        .accessibilityIdentifier("containers.tab.\(tab.rawValue)")
                    }
                }
                .padding(.leading, 16)
                .padding(.trailing, 8)
            }

            HStack(spacing: 2) {
                if store.selectedTab == .images && store.canPullImages {
                    Button {
                        showPullRegistryPage = true
                    } label: {
                        Image(systemName: "arrow.down.circle")
                            .font(.system(size: 17, weight: .medium))
                            .foregroundStyle(palette.accent)
                            .frame(width: 36, height: 36)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.containers.pull.entry"))
                } else if store.selectedTab == .networks && store.canCreateNetworks {
                    Button {
                        showCreateNetworkPage = true
                    } label: {
                        Image(systemName: "plus")
                            .font(.system(size: 17, weight: .medium))
                            .foregroundStyle(palette.accent)
                            .frame(width: 36, height: 36)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.containers.network.create.entry"))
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
                .accessibilityLabel(L10n.string("ios.containers.action.refresh"))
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
                Text(L10n.string("ios.containers.loading"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.errorMessage, store.snapshot == nil {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.containers.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.containers.action.retry")) {
                    Task { await store.loadAll(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else {
            switch store.selectedTab {
            case .containers:
                containersListView
            case .images:
                imagesListView
            case .networks:
                networksListView
            case .projects:
                projectsListView
            case .logs:
                logsListView
            }
        }
    }

    // MARK: - 容器清单

    @ViewBuilder
    private var containersListView: some View {
        if store.containers.isEmpty {
            LSEmptyState(
                systemImage: "shippingbox",
                title: L10n.string("ios.containers.empty.title"),
                message: L10n.string("ios.containers.empty.message")
            )
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.containers) { container in
                        containerCard(container)
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        }
    }

    private func containerCard(_ container: ContainerInstance) -> some View {
        let status = MobileContainerStatus(rawStatus: container.status)
        let eligibility = store.eligibility(for: container)
        let isBusy = store.busyContainerIDs.contains(container.id)
        let menuPresented = Binding(
            get: { activeMenuContainerID == container.id },
            set: { activeMenuContainerID = $0 ? container.id : nil }
        )

        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 8) {
                Button {
                    selectedContainerRoute = MobileContainerRoute(container: container)
                } label: {
                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 8) {
                            Text(container.name)
                                .font(.body.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            containerStatusBadge(status)
                        }
                        Text(container.image)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)

                if isBusy {
                    ProgressView()
                        .frame(width: 32, height: 32)
                } else {
                    HStack(spacing: 2) {
                        if eligibility.canStop {
                            Button {
                                Task { _ = await store.controlContainer(container, action: .stop) }
                            } label: {
                                Image(systemName: "stop.circle")
                                    .font(.system(size: 20, weight: .medium))
                                    .foregroundStyle(palette.danger)
                                    .frame(width: 34, height: 34)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.containers.action.stop"))
                            .accessibilityIdentifier("containers.quick.stop.\(container.id)")
                        } else if eligibility.canStart {
                            Button {
                                Task { _ = await store.controlContainer(container, action: .start) }
                            } label: {
                                Image(systemName: "play.circle")
                                    .font(.system(size: 20, weight: .medium))
                                    .foregroundStyle(palette.accent)
                                    .frame(width: 34, height: 34)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.containers.action.start"))
                            .accessibilityIdentifier("containers.quick.start.\(container.id)")
                        }

                        Button {
                            activeMenuContainerID = container.id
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
                            containerActionMenu(container, eligibility: eligibility)
                        }
                    }
                }
            }

            Button {
                selectedContainerRoute = MobileContainerRoute(container: container)
            } label: {
                HStack(spacing: 16) {
                    Label(
                        L10n.string("ios.containers.metric.cpu", MobileContainerFormat.cpuPercent(container.cpuUsage)),
                        systemImage: "cpu"
                    )
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .monospacedDigit()

                    Label(
                        L10n.string("ios.containers.metric.memory", MobileContainerFormat.memory(container.memoryBytes)),
                        systemImage: "memorychip"
                    )
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .monospacedDigit()

                    Spacer()
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        }
        .padding(14)
        .lsCard()
    }

    private func containerActionMenu(_ container: ContainerInstance, eligibility: MobileContainerActionEligibility) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            LSMenuRow(
                title: L10n.string("ios.containers.action.details"),
                systemImage: "info.circle"
            ) {
                activeMenuContainerID = nil
                selectedContainerRoute = MobileContainerRoute(container: container)
            }
            if eligibility.canStart {
                LSMenuRow(
                    title: L10n.string("ios.containers.action.start"),
                    systemImage: "play.circle"
                ) {
                    activeMenuContainerID = nil
                    Task { _ = await store.controlContainer(container, action: .start) }
                }
            }
            if eligibility.canStop {
                LSMenuRow(
                    title: L10n.string("ios.containers.action.stop"),
                    systemImage: "stop.circle"
                ) {
                    activeMenuContainerID = nil
                    Task { _ = await store.controlContainer(container, action: .stop) }
                }
            }
            if eligibility.canRestart {
                LSMenuRow(
                    title: L10n.string("ios.containers.action.restart"),
                    systemImage: "arrow.clockwise.circle"
                ) {
                    activeMenuContainerID = nil
                    Task { _ = await store.controlContainer(container, action: .restart) }
                }
            }
            if eligibility.canDelete {
                LSMenuDivider()
                LSMenuRow(
                    title: L10n.string("ios.containers.action.delete"),
                    systemImage: "trash",
                    role: .destructive
                ) {
                    activeMenuContainerID = nil
                    deleteContainerTarget = container
                }
            }
        }
    }

    private func containerStatusBadge(_ status: MobileContainerStatus) -> some View {
        let color: Color = switch status {
        case .running: palette.success
        case .restarting: palette.accent
        case .paused, .stopped, .other: .secondary
        case .error: palette.danger
        }
        return Text(L10n.string(status.titleKey))
            .font(.caption2.weight(.semibold))
            .foregroundStyle(color)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(color.opacity(0.12), in: Capsule())
    }

    // MARK: - 项目清单（只读）

    @ViewBuilder
    private var projectsListView: some View {
        if store.unavailableSections.contains(.projects) {
            LSEmptyState(
                systemImage: "square.stack.3d.up.slash",
                title: L10n.string("ios.containers.projects.unavailable.title"),
                message: L10n.string("ios.containers.projects.unavailable.message")
            )
        } else if store.failedSections.contains(.projects) && store.projects.isEmpty {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.containers.error.title"),
                message: L10n.string("ios.containers.projects.error.message")
            ) {
                Button(L10n.string("ios.containers.action.retry")) {
                    Task { await store.loadAll(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else if store.projects.isEmpty {
            LSEmptyState(
                systemImage: "square.stack.3d.up",
                title: L10n.string("ios.containers.projects.empty.title"),
                message: L10n.string("ios.containers.projects.empty.message")
            )
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.projects) { project in
                        let projStatus = MobileContainerStatus(rawStatus: project.status)
                        HStack(spacing: 12) {
                            Image(systemName: "square.stack.3d.up.fill")
                                .font(.system(size: 18, weight: .medium))
                                .foregroundStyle(palette.accent)
                                .frame(width: 34, height: 34)
                                .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                            VStack(alignment: .leading, spacing: 4) {
                                HStack(spacing: 8) {
                                    Text(project.name)
                                        .font(.body.weight(.semibold))
                                        .foregroundStyle(.primary)
                                        .lineLimit(1)
                                    containerStatusBadge(projStatus)
                                }
                                if project.containerCount > 0 {
                                    Text(L10n.string("ios.containers.projects.container-count", project.containerCount))
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                }
                            }
                            Spacer(minLength: 0)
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
        }
    }

    // MARK: - 容器日志（只读）

    @ViewBuilder
    private var logsListView: some View {
        if store.unavailableSections.contains(.logs) {
            LSEmptyState(
                systemImage: "doc.text.magnifyingglass",
                title: L10n.string("ios.containers.logs.unavailable.title"),
                message: L10n.string("ios.containers.logs.unavailable.message")
            )
        } else if store.failedSections.contains(.logs) && store.events.isEmpty {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.containers.error.title"),
                message: L10n.string("ios.containers.logs.error.message")
            ) {
                Button(L10n.string("ios.containers.action.retry")) {
                    Task { await store.loadAll(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else if store.events.isEmpty {
            LSEmptyState(
                systemImage: "doc.text",
                title: L10n.string("ios.containers.logs.empty.title"),
                message: L10n.string("ios.containers.logs.empty.message")
            )
        } else {
            ScrollView {
                LazyVStack(spacing: 10) {
                    ForEach(store.events) { event in
                        containerEventRow(event)
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        }
    }

    private func containerEventRow(_ event: ServiceEvent) -> some View {
        let severity = eventSeverityColor(event.level)
        return VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(eventLevelLabel(event.level))
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(severity)
                    .padding(.horizontal, 7)
                    .padding(.vertical, 2)
                    .background(severity.opacity(0.12), in: Capsule())

                if let user = event.user, !user.isEmpty {
                    Text(user)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }

                Spacer(minLength: 6)

                if let timestamp = event.timestamp {
                    Text(Self.formatEventDate(timestamp))
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                }
            }
            Text(event.message)
                .font(.subheadline)
                .foregroundStyle(.primary)
                .fixedSize(horizontal: false, vertical: true)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(14)
        .lsCard()
    }

    private func eventSeverityColor(_ rawLevel: String) -> Color {
        let lower = rawLevel.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if lower.contains("err") || lower.contains("crit") || lower.contains("fail") {
            return palette.danger
        }
        if lower.contains("warn") {
            return Color(red: 0.90, green: 0.56, blue: 0.14)
        }
        return palette.accent
    }

    private func eventLevelLabel(_ rawLevel: String) -> String {
        let lower = rawLevel.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if lower.contains("err") || lower.contains("crit") || lower.contains("fail") {
            return L10n.string("ios.nas.logs.level.error")
        }
        if lower.contains("warn") {
            return L10n.string("ios.nas.logs.level.warning")
        }
        return L10n.string("ios.nas.logs.level.info")
    }

    @MainActor
    private static func formatEventDate(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = AppLanguageStore.shared.locale
        formatter.dateStyle = .short
        formatter.timeStyle = .short
        return formatter.string(from: date)
    }

    // MARK: - 映像清单

    private var imagesListView: some View {
        ScrollView {
            LazyVStack(spacing: 12) {
                if !store.activePulls.isEmpty {
                    VStack(alignment: .leading, spacing: 8) {
                        Text(L10n.string("ios.containers.pull.active.section"))
                            .font(.footnote.weight(.semibold))
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 4)

                        ForEach(store.activePulls) { pull in
                            pullProgressCard(pull)
                        }
                    }
                }

                if store.images.isEmpty {
                    LSEmptyState(
                        systemImage: "opticaldisc",
                        title: L10n.string("ios.containers.images.empty.title"),
                        message: L10n.string("ios.containers.images.empty.message")
                    ) {
                        if store.canPullImages {
                            Button(L10n.string("ios.containers.pull.entry")) {
                                showPullRegistryPage = true
                            }
                            .buttonStyle(LSPrimaryButtonStyle())
                            .frame(maxWidth: 220)
                        }
                    }
                    .padding(.top, 24)
                } else {
                    ForEach(store.images) { image in
                        imageCard(image)
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .refreshable {
            await store.loadAll(force: true, showFullLoader: false)
        }
    }

    private func pullProgressCard(_ pull: ContainerImagePullProgress) -> some View {
        let display = MobileContainerPullDisplayState(progress: pull)
        let tint: Color = switch display.tone {
        case .active: palette.accent
        case .success: palette.success
        case .warning: .orange
        case .error: palette.danger
        }
        return VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(pull.referenceKey)
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)
                Spacer()
                Text(L10n.string(display.stageTitleKey))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(tint)
            }
            if !display.isTerminal {
                if let percent = pull.percentage {
                    ProgressView(value: min(1, max(0, percent / 100)))
                        .tint(palette.accent)
                } else {
                    ProgressView()
                        .progressViewStyle(.linear)
                        .tint(palette.accent)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    private func imageCard(_ image: ContainerImage) -> some View {
        let isBusy = store.busyImageIDs.contains(image.id)
        return HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 5) {
                HStack(spacing: 8) {
                    Text(image.repository)
                        .font(.body.weight(.semibold))
                        .lineLimit(1)
                    Text(image.tag)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(palette.accent)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 2)
                        .background(palette.accent.opacity(0.12), in: Capsule())
                }
                HStack(spacing: 10) {
                    Text(MobileContainerFormat.fileSize(image.sizeBytes))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                    if image.isInUse {
                        Text(L10n.string("ios.containers.image.in-use.badge"))
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(palette.success)
                    }
                }
            }
            Spacer(minLength: 8)
            if isBusy {
                ProgressView()
            } else if !image.isInUse {
                Button {
                    deleteImageTarget = image
                } label: {
                    Image(systemName: "trash")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(palette.danger)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.containers.action.delete"))
            }
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 网络清单

    @ViewBuilder
    private var networksListView: some View {
        if store.networks.isEmpty {
            LSEmptyState(
                systemImage: "network",
                title: L10n.string("ios.containers.networks.empty.title"),
                message: L10n.string("ios.containers.networks.empty.message")
            ) {
                if store.canCreateNetworks {
                    Button(L10n.string("ios.containers.network.create.entry")) {
                        showCreateNetworkPage = true
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 220)
                }
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(store.networks) { network in
                        networkCard(network)
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadAll(force: true, showFullLoader: false)
            }
        }
    }

    private func networkCard(_ network: ContainerNetwork) -> some View {
        let isBusy = store.busyNetworkIDs.contains(network.id)
        return HStack(alignment: .top, spacing: 12) {
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 8) {
                    Text(network.name)
                        .font(.body.weight(.semibold))
                    Text(network.driver)
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 2)
                        .background(palette.fill, in: Capsule())
                }
                if let subnet = network.subnet, !subnet.isEmpty {
                    Text(L10n.string("ios.containers.network.subnet.value", subnet))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                }
                if let gateway = network.gateway, !gateway.isEmpty {
                    Text(L10n.string("ios.containers.network.gateway.value", gateway))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                }
                Text(L10n.string("ios.containers.network.connected", network.connectedContainerCount))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            if isBusy {
                ProgressView()
            } else if network.canDelete {
                Button {
                    deleteNetworkTarget = network
                } label: {
                    Image(systemName: "trash")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(palette.danger)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.containers.action.delete"))
            }
        }
        .padding(14)
        .lsCard()
    }
}
