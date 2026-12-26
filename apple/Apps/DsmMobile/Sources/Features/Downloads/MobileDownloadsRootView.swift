import DsmCore
import DsmLocalization
import SwiftUI

/// 供 `navigationDestination(item:)` 使用的轻量路由包装，避免依赖 `DownloadStationTask: Hashable`。
private struct MobileDownloadTaskRoute: Hashable, Identifiable {
    let task: DownloadStationTask
    var id: String { task.id }
    static func == (lhs: Self, rhs: Self) -> Bool { lhs.task.id == rhs.task.id }
    func hash(into hasher: inout Hasher) { hasher.combine(task.id) }
}

private enum MobileDownloadDialog: Identifiable {
    case remove(MobileDownloadRemoveConfirmation)
    case finishSeeding(DownloadStationTask)

    var id: String {
        switch self {
        case .remove(let confirmation): "remove:\(confirmation.id)"
        case .finishSeeding(let task): "finish-seeding:\(task.id)"
        }
    }
}

/// 下载模块根视图：顶部下划线分类栏（任务 / RSS / BT 搜索），无半屏面板，操作统一走全屏子页、气泡菜单与悬浮提示。
struct MobileDownloadsRootView: View {
    let context: MobileWorkspaceContext

    @State private var store: MobileDownloadsStore
    @State private var showFilterPopover = false
    @State private var showAddPopover = false
    @State private var showMorePopover = false
    @State private var showCreatePage = false
    @State private var createSourceKind: MobileDownloadCreateTaskView.SourceKind = .link
    @State private var showSettingsPage = false
    @State private var selectedTaskRoute: MobileDownloadTaskRoute?
    @State private var editDestinationRoute: MobileDownloadTaskRoute?
    @State private var activeMenuTaskID: String?
    @State private var activeDialog: MobileDownloadDialog?
    @State private var prefilledCreateURI: String?

    @Environment(\.lsPalette) private var palette

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobileDownloadsStore(context: context))
    }

    var body: some View {
        VStack(spacing: 0) {
            topControlHeader
            tabContent
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsPageBackground()
        .task {
            await store.handleAppear()
        }
        .onChange(of: context.isVisible(.downloads)) { _, visible in
            store.handleVisibilityChanged(visible)
        }
        .onDisappear {
            store.stopPolling()
        }
        .navigationDestination(item: $selectedTaskRoute) { route in
            MobileDownloadTaskDetailView(store: store, initialTask: route.task)
        }
        .navigationDestination(item: $editDestinationRoute) { route in
            MobileDownloadFolderPickerView(
                context: store.context,
                initialDestination: route.task.destination ?? store.defaultDestination
            ) { chosen in
                let targetTask = route.task
                editDestinationRoute = nil
                Task { _ = await store.editDestination(for: targetTask, destination: chosen) }
            }
        }
        .navigationDestination(isPresented: $showCreatePage) {
            MobileDownloadCreateTaskView(
                store: store,
                prefilledURI: prefilledCreateURI,
                initialSourceKind: createSourceKind
            ) {
                prefilledCreateURI = nil
                createSourceKind = .link
                showCreatePage = false
            }
        }
        .navigationDestination(isPresented: $showSettingsPage) {
            MobileDownloadSettingsView(store: store)
        }
        .lsDialog(item: $activeDialog) { dialog in
            switch dialog {
            case .remove(let confirmation):
                removeTaskDialog(confirmation)
            case .finishSeeding(let task):
                finishSeedingDialog(task)
            }
        }
    }

    // MARK: - 顶部下划线分类栏

    private var topControlHeader: some View {
        HStack(spacing: 6) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 18) {
                    ForEach(MobileDownloadsTab.allCases) { tab in
                        let selected = store.selectedTab == tab
                        Button {
                            Task { await store.switchTab(tab) }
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
                        .accessibilityIdentifier("downloads.tab.\(tab.rawValue)")
                    }
                }
                .padding(.leading, 16)
                .padding(.trailing, 8)
            }

            HStack(spacing: 2) {
                Button {
                    showAddPopover = true
                } label: {
                    Image(systemName: "plus")
                        .font(.system(size: 17, weight: .medium))
                        .foregroundStyle(palette.accent)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.downloads.action.add"))
                .accessibilityIdentifier("downloads.add")
                .lsPopover(isPresented: $showAddPopover, arrowEdge: .top) {
                    VStack(alignment: .leading, spacing: 0) {
                        LSMenuRow(
                            title: L10n.string("ios.downloads.action.add-link"),
                            systemImage: "link"
                        ) {
                            showAddPopover = false
                            prefilledCreateURI = nil
                            createSourceKind = .link
                            showCreatePage = true
                        }
                        LSMenuRow(
                            title: L10n.string("ios.downloads.action.add-file"),
                            systemImage: "doc.badge.plus"
                        ) {
                            showAddPopover = false
                            prefilledCreateURI = nil
                            createSourceKind = .taskFile
                            showCreatePage = true
                        }
                    }
                }

                Button {
                    showMorePopover = true
                } label: {
                    Image(systemName: "ellipsis.circle")
                        .font(.system(size: 17, weight: .medium))
                        .foregroundStyle(.secondary)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.common.more"))
                .lsPopover(isPresented: $showMorePopover, arrowEdge: .top) {
                    VStack(alignment: .leading, spacing: 0) {
                        LSMenuRow(
                            title: L10n.string("ios.downloads.action.add"),
                            systemImage: "plus.circle"
                        ) {
                            showMorePopover = false
                            prefilledCreateURI = nil
                            showCreatePage = true
                        }
                        LSMenuRow(
                            title: L10n.string("ios.downloads.action.settings"),
                            systemImage: "slider.horizontal.3"
                        ) {
                            showMorePopover = false
                            showSettingsPage = true
                        }
                        LSMenuDivider()
                        LSMenuRow(
                            title: L10n.string("ios.downloads.action.refresh"),
                            systemImage: "arrow.clockwise"
                        ) {
                            showMorePopover = false
                            Task { await store.refreshCurrentTab(force: true) }
                        }
                    }
                }
            }
            .padding(.trailing, 10)
        }
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    @ViewBuilder
    private var tabContent: some View {
        switch store.selectedTab {
        case .tasks:
            tasksTabView
        case .rss:
            MobileDownloadRSSView(store: store) { uri in
                prefilledCreateURI = uri
                showCreatePage = true
            }
        case .btSearch:
            MobileDownloadBTSearchView(store: store) { uri in
                prefilledCreateURI = uri
                showCreatePage = true
            }
        }
    }

    // MARK: - 任务列表

    @ViewBuilder
    private var tasksTabView: some View {
        if store.isLoadingTasks && store.snapshot == nil {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string("ios.downloads.loading"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.tasksError, store.snapshot == nil {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.downloads.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.downloads.action.retry")) {
                    Task { await store.loadTasks(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    tasksHeaderBar
                    if store.allTasks.isEmpty {
                        LSEmptyState(
                            systemImage: "arrow.down.circle",
                            title: L10n.string("ios.downloads.empty.title"),
                            message: L10n.string("ios.downloads.empty.message")
                        ) {
                            Button(L10n.string("ios.downloads.action.add")) {
                                prefilledCreateURI = nil
                                showCreatePage = true
                            }
                            .buttonStyle(LSPrimaryButtonStyle())
                            .frame(maxWidth: 200)
                        }
                        .padding(.top, 32)
                    } else if store.filteredTasks.isEmpty {
                        LSEmptyState(
                            systemImage: "line.3.horizontal.decrease.circle",
                            title: L10n.string("ios.downloads.filtered-empty.title"),
                            message: L10n.string("ios.downloads.filtered-empty.message")
                        ) {
                            Button(L10n.string("ios.downloads.filter.show-all")) {
                                store.selectedFilter = .all
                            }
                            .buttonStyle(LSSecondaryButtonStyle())
                            .frame(maxWidth: 200)
                        }
                        .padding(.top, 32)
                    } else {
                        ForEach(store.filteredTasks) { task in
                            taskRowCard(task)
                        }
                    }
                }
                .padding(.horizontal, LSMetrics.pagePadding)
                .padding(.vertical, 12)
            }
            .refreshable {
                await store.loadTasks(force: true, showFullLoader: false)
            }
        }
    }

    private var tasksHeaderBar: some View {
        HStack(spacing: 10) {
            if let snapshot = store.snapshot {
                HStack(spacing: 12) {
                    Label(MobileDownloadFormat.speed(snapshot.downloadBytesPerSecond), systemImage: "arrow.down")
                        .font(.caption.weight(.medium))
                        .foregroundStyle(palette.accent)
                        .monospacedDigit()
                    Label(MobileDownloadFormat.speed(snapshot.uploadBytesPerSecond), systemImage: "arrow.up")
                        .font(.caption.weight(.medium))
                        .foregroundStyle(palette.success)
                        .monospacedDigit()
                }
                .lineLimit(1)
            }
            Spacer(minLength: 8)
            Button {
                showFilterPopover = true
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: store.selectedFilter.systemImage)
                        .font(.caption.weight(.semibold))
                    Text(L10n.string(store.selectedFilter.titleKey))
                        .font(.caption.weight(.semibold))
                    Image(systemName: "chevron.down")
                        .font(.caption2.weight(.semibold))
                }
                .foregroundStyle(store.selectedFilter == .all ? .primary : palette.accent)
                .padding(.horizontal, 12)
                .frame(minHeight: 34)
                .lsCard(radius: 17)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.downloads.filter.label"))
            .lsPopover(isPresented: $showFilterPopover, arrowEdge: .top) {
                VStack(alignment: .leading, spacing: 0) {
                    ForEach(MobileDownloadTaskFilter.allCases) { filter in
                        LSMenuRow(
                            title: L10n.string(filter.titleKey),
                            systemImage: filter.systemImage,
                            isSelected: store.selectedFilter == filter
                        ) {
                            store.selectedFilter = filter
                            showFilterPopover = false
                        }
                    }
                }
            }
        }
    }

    private func taskRowCard(_ task: DownloadStationTask) -> some View {
        let status = MobileDownloadTaskStatus(rawStatus: task.status)
        let isBusy = store.busyTaskIDs.contains(task.id)
        let menuPresented = Binding(
            get: { activeMenuTaskID == task.id },
            set: { activeMenuTaskID = $0 ? task.id : nil }
        )

        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 8) {
                Button {
                    selectedTaskRoute = MobileDownloadTaskRoute(task: task)
                } label: {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(task.title)
                            .font(.body.weight(.semibold))
                            .foregroundStyle(.primary)
                            .lineLimit(2)
                            .multilineTextAlignment(.leading)

                        HStack(spacing: 8) {
                            statusBadge(status)
                            Text("\(MobileDownloadFormat.byteCount(task.downloadedBytes)) / \(MobileDownloadFormat.byteCount(task.sizeBytes))")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .monospacedDigit()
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
                    HStack(spacing: 2) {
                        if status.canPause {
                            Button {
                                Task { _ = await store.controlTask(task, action: .pause) }
                            } label: {
                                Image(systemName: "pause.circle")
                                    .font(.system(size: 20, weight: .medium))
                                    .foregroundStyle(palette.accent)
                                    .frame(width: 34, height: 34)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.downloads.action.pause"))
                            .accessibilityIdentifier("downloads.task.pause.\(task.id)")
                        } else if status.canResume {
                            Button {
                                Task { _ = await store.controlTask(task, action: .resume) }
                            } label: {
                                Image(systemName: "play.circle")
                                    .font(.system(size: 20, weight: .medium))
                                    .foregroundStyle(palette.accent)
                                    .frame(width: 34, height: 34)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.downloads.action.resume"))
                            .accessibilityIdentifier("downloads.task.resume.\(task.id)")
                        }

                        Button {
                            activeMenuTaskID = task.id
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
                            taskActionsMenu(task, status: status)
                        }
                    }
                }
            }

            Button {
                selectedTaskRoute = MobileDownloadTaskRoute(task: task)
            } label: {
                VStack(alignment: .leading, spacing: 8) {
                    if let progress = task.progress {
                        ProgressView(value: progress)
                            .tint(statusColor(status))
                    }

                    HStack(spacing: 12) {
                        if let down = task.downloadBytesPerSecond, down > 0 {
                            Label(MobileDownloadFormat.speed(down), systemImage: "arrow.down")
                                .font(.caption)
                                .foregroundStyle(palette.accent)
                                .monospacedDigit()
                        }
                        if let up = task.uploadBytesPerSecond, up > 0 {
                            Label(MobileDownloadFormat.speed(up), systemImage: "arrow.up")
                                .font(.caption)
                                .foregroundStyle(palette.success)
                                .monospacedDigit()
                        }
                        if let remaining = MobileDownloadFormat.remainingTime(task.remainingSeconds) {
                            Text(L10n.string("ios.downloads.remaining", remaining))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .monospacedDigit()
                        }
                        Spacer(minLength: 0)
                        Text(MobileDownloadFormat.percentage(task.progress))
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.secondary)
                            .monospacedDigit()
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        }
        .padding(14)
        .lsCard()
    }

    private func taskActionsMenu(_ task: DownloadStationTask, status: MobileDownloadTaskStatus) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            LSMenuRow(
                title: L10n.string("ios.downloads.action.details"),
                systemImage: "info.circle"
            ) {
                activeMenuTaskID = nil
                selectedTaskRoute = MobileDownloadTaskRoute(task: task)
            }
            if status.canPause {
                LSMenuRow(
                    title: L10n.string("ios.downloads.action.pause"),
                    systemImage: "pause.circle"
                ) {
                    activeMenuTaskID = nil
                    Task { _ = await store.controlTask(task, action: .pause) }
                }
            }
            if status.canResume {
                LSMenuRow(
                    title: L10n.string("ios.downloads.action.resume"),
                    systemImage: "play.circle"
                ) {
                    activeMenuTaskID = nil
                    Task { _ = await store.controlTask(task, action: .resume) }
                }
            }
            if status.canFinishSeeding
                && store.supportsFinishSeeding
                && (task.downloadedBytes.map { $0 > 0 } ?? true) {
                LSMenuRow(
                    title: L10n.string("ios.downloads.action.finish-seeding"),
                    systemImage: "stop.circle"
                ) {
                    activeMenuTaskID = nil
                    activeDialog = .finishSeeding(task)
                }
            }
            if store.supportsDestinationEditing {
                LSMenuRow(
                    title: L10n.string("ios.downloads.action.edit-destination"),
                    systemImage: "folder"
                ) {
                    activeMenuTaskID = nil
                    editDestinationRoute = MobileDownloadTaskRoute(task: task)
                }
            }
            if store.supportsTaskRemoval {
                LSMenuDivider()
                LSMenuRow(
                    title: L10n.string("ios.downloads.action.remove"),
                    systemImage: "trash",
                    role: .destructive
                ) {
                    activeMenuTaskID = nil
                    activeDialog = .remove(MobileDownloadRemoveConfirmation(task: task))
                }
            }
        }
    }

    private func statusBadge(_ status: MobileDownloadTaskStatus) -> some View {
        let color = statusColor(status)
        return Text(L10n.string(status.titleKey))
            .font(.caption2.weight(.semibold))
            .foregroundStyle(color)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(color.opacity(0.12), in: Capsule())
    }

    private func statusColor(_ status: MobileDownloadTaskStatus) -> Color {
        switch status {
        case .downloading, .waiting, .processing: palette.accent
        case .seeding, .finished: palette.success
        case .paused, .other: .secondary
        case .error: palette.danger
        }
    }

    // MARK: - 移除确认弹窗（明确区分仅移除任务与移出未完成文件）

    private func removeTaskDialog(_ confirmation: MobileDownloadRemoveConfirmation) -> some View {
        LSDialogCard(
            systemImage: "trash",
            tint: palette.danger,
            title: L10n.string("ios.downloads.remove.title"),
            message: L10n.string("ios.downloads.remove.message", confirmation.task.title)
        ) {
            if confirmation.isUnfinished {
                VStack(spacing: 8) {
                    removeModeOption(
                        mode: .removeTaskOnly,
                        selected: confirmation.mode == .removeTaskOnly
                    ) {
                        activeDialog = .remove(MobileDownloadRemoveConfirmation(task: confirmation.task, mode: .removeTaskOnly))
                    }
                    removeModeOption(
                        mode: .moveUnfinishedFilesAndRemove,
                        selected: confirmation.mode == .moveUnfinishedFilesAndRemove
                    ) {
                        activeDialog = .remove(MobileDownloadRemoveConfirmation(task: confirmation.task, mode: .moveUnfinishedFilesAndRemove))
                    }
                }
            }
        } actions: {
            Button(role: .destructive) {
                let target = confirmation
                activeDialog = nil
                Task { _ = await store.removeTask(target.task, mode: target.mode) }
            } label: {
                Text(L10n.string("ios.downloads.remove.confirm"))
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                activeDialog = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func finishSeedingDialog(_ task: DownloadStationTask) -> some View {
        LSDialogCard(
            systemImage: "stop.circle",
            tint: palette.accent,
            title: L10n.string("ios.downloads.finish-seeding.title"),
            message: L10n.string("ios.downloads.finish-seeding.message", task.title)
        ) {
            EmptyView()
        } actions: {
            Button {
                activeDialog = nil
                Task { _ = await store.controlTask(task, action: .finish) }
            } label: {
                Text(L10n.string("ios.downloads.finish-seeding.confirm"))
            }
            .buttonStyle(LSPrimaryButtonStyle())

            Button(L10n.string("ios.common.cancel")) {
                activeDialog = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func removeModeOption(mode: MobileDownloadRemoveMode, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(alignment: .top, spacing: 10) {
                Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 18, weight: .medium))
                    .foregroundStyle(selected ? palette.accent : .secondary)
                    .padding(.top, 1)
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string(mode.titleKey))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                    Text(L10n.string(mode.descriptionKey))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.leading)
                }
                Spacer(minLength: 0)
            }
            .padding(12)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous)
                    .strokeBorder(selected ? palette.accent : .clear, lineWidth: 1)
            )
        }
        .buttonStyle(.plain)
    }
}
