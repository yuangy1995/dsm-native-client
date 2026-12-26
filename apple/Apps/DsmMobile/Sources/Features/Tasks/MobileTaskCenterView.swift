import DsmLocalization
import SwiftUI

/// 统一任务中心全屏子页面：支持 NAS 范围切换、状态筛选胶囊、实时汇总速率/全局控制与多选批量删除。
struct MobileTaskCenterView: View {
    let model: MobileAppModel

    @State private var selectedFilter: MobileTaskFilter = .all
    @State private var selectedScope: MobileTaskScope = .allNas
    @State private var isSelectionMode = false
    @State private var selectedTaskIDs: Set<UUID> = []
    @State private var isConfirmBatchDeletePresented = false
    @State private var pendingSourceDeleteTask: MobileTransferTask?
    @Environment(\.lsPalette) private var palette

    private var tasks: MobileTaskCenter { model.tasks }

    private var activeProfileID: UUID? {
        model.session.activeProfileID
    }

    private var showScopeToggle: Bool {
        guard let activeProfileID else { return false }
        if model.session.profiles.count > 1 { return true }
        return tasks.tasks.contains { !$0.belongs(to: activeProfileID) }
    }

    private var scopedProfileID: UUID? {
        (showScopeToggle && selectedScope == .currentNas) ? activeProfileID : nil
    }

    private var scopedTasks: [MobileTransferTask] {
        tasks.filteredTasks(filter: .all, scopeProfileID: scopedProfileID)
    }

    private var visibleTasks: [MobileTransferTask] {
        tasks.filteredTasks(filter: selectedFilter, scopeProfileID: scopedProfileID)
    }

    private var activeSummaryTasks: [MobileTransferTask] {
        scopedTasks.filter { $0.status.countsAsActive }
    }

    private var pausedSummaryTasks: [MobileTransferTask] {
        scopedTasks.filter { $0.status.isPaused }
    }

    private var hasPausable: Bool {
        scopedTasks.contains { $0.status == .running || $0.status == .queued }
    }

    private var hasResumable: Bool {
        !pausedSummaryTasks.isEmpty
    }

    private var hasFinished: Bool {
        scopedTasks.contains { $0.status.isFinished }
    }

    private var hasBatchDeletable: Bool {
        scopedTasks.contains { $0.canBatchDelete }
    }

    private var selectableVisibleIDs: Set<UUID> {
        Set(visibleTasks.filter(\.canBatchDelete).map(\.id))
    }

    private var pendingConfirmTasks: [MobileTransferTask] {
        visibleTasks.filter { $0.status == .awaitingSourceDeleteConfirm }
    }

    private var activeOrPausedTasks: [MobileTransferTask] {
        visibleTasks.filter { !$0.status.isFinished && $0.status != .awaitingSourceDeleteConfirm }
    }

    private var finishedTasks: [MobileTransferTask] {
        visibleTasks.filter { $0.status.isFinished }
    }

    var body: some View {
        VStack(spacing: 0) {
            if showScopeToggle {
                scopeToggleBar
            }

            if !scopedTasks.isEmpty {
                if !activeSummaryTasks.isEmpty || !pausedSummaryTasks.isEmpty {
                    activeSummaryCard
                }
                filterCapsulesBar
            }

            Group {
                if scopedTasks.isEmpty {
                    LSEmptyState(
                        systemImage: "arrow.up.arrow.down.circle",
                        title: L10n.string("ios.tasks.empty.title"),
                        message: L10n.string("ios.tasks.empty.message")
                    )
                } else if visibleTasks.isEmpty {
                    LSEmptyState(
                        systemImage: "line.3.horizontal.decrease.circle",
                        title: L10n.string("ios.tasks.filter.empty.title"),
                        message: L10n.string("ios.tasks.filter.empty.message")
                    )
                } else {
                    ScrollView {
                        VStack(spacing: 20) {
                            if !pendingConfirmTasks.isEmpty {
                                taskSection(title: L10n.string("ios.tasks.section.pending-action")) {
                                    ForEach(pendingConfirmTasks) { task in
                                        pendingDeleteRow(task)
                                    }
                                }
                            }
                            if !activeOrPausedTasks.isEmpty {
                                taskSection(title: L10n.string("ios.tasks.section.active")) {
                                    ForEach(activeOrPausedTasks) { task in
                                        activeTaskRow(task)
                                    }
                                }
                            }
                            if !finishedTasks.isEmpty {
                                taskSection(title: L10n.string("ios.tasks.section.finished")) {
                                    ForEach(finishedTasks) { task in
                                        finishedTaskRow(task)
                                    }
                                }
                            }
                        }
                        .padding(LSMetrics.pagePadding)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            if isSelectionMode {
                batchDeleteBottomBar
            }
        }
        .lsPageBackground()
        .navigationTitle(
            isSelectionMode
                ? L10n.string("ios.tasks.selection.count", selectedTaskIDs.count)
                : L10n.string("ios.tasks.title")
        )
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if isSelectionMode {
                ToolbarItem(placement: .topBarTrailing) {
                    let allSelected = !selectableVisibleIDs.isEmpty && selectableVisibleIDs.isSubset(of: selectedTaskIDs)
                    Button(L10n.string(allSelected ? "ios.tasks.selection.deselect-all" : "ios.tasks.selection.select-all")) {
                        if allSelected {
                            selectedTaskIDs.subtract(selectableVisibleIDs)
                        } else {
                            selectedTaskIDs.formUnion(selectableVisibleIDs)
                        }
                    }
                    .foregroundStyle(palette.accent)
                    .disabled(selectableVisibleIDs.isEmpty)
                }
            } else {
                if hasBatchDeletable {
                    ToolbarItem(placement: .topBarTrailing) {
                        Button {
                            selectedTaskIDs.removeAll()
                            isSelectionMode = true
                        } label: {
                            Image(systemName: "checklist")
                        }
                        .foregroundStyle(palette.accent)
                        .accessibilityLabel(L10n.string("ios.tasks.action.batch-manage"))
                    }
                }
                if hasFinished {
                    ToolbarItem(placement: .topBarTrailing) {
                        Button(L10n.string("ios.tasks.clear-finished")) {
                            tasks.clearFinished(profileID: scopedProfileID)
                        }
                        .foregroundStyle(palette.accent)
                    }
                }
            }
        }
        .onAppear {
            tasks.attach(
                session: model.session,
                settings: model.settings,
                toasts: model.toasts,
                network: model.network
            )
        }
        .onChange(of: scopedTasks.map(\.id)) { _, validIDs in
            let validSet = Set(validIDs)
            selectedTaskIDs.formIntersection(validSet)
            if isSelectionMode && !hasBatchDeletable {
                isSelectionMode = false
                selectedTaskIDs.removeAll()
            }
        }
        .lsDialog(isPresented: $isConfirmBatchDeletePresented) {
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.tasks.batch-delete.title"),
                message: L10n.string("ios.tasks.batch-delete.message", selectedTaskIDs.count)
            ) {
                Button(role: .destructive) {
                    let targets = selectedTaskIDs
                    isConfirmBatchDeletePresented = false
                    tasks.removeTasks(ids: targets)
                    selectedTaskIDs.removeAll()
                    isSelectionMode = false
                } label: {
                    Text(L10n.string("ios.tasks.action.delete-selected", selectedTaskIDs.count))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    isConfirmBatchDeletePresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $pendingSourceDeleteTask) { task in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.tasks.delete-source.title"),
                message: L10n.string("ios.tasks.delete-source.message", task.fileName, task.sourceProfileName)
            ) {
                Button(role: .destructive) {
                    let targetID = task.id
                    pendingSourceDeleteTask = nil
                    Task { await tasks.confirmDeleteSource(taskID: targetID) }
                } label: {
                    Text(L10n.string("ios.tasks.delete-source.confirm"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    pendingSourceDeleteTask = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    // MARK: - 顶部范围切换、活跃汇总卡片与状态筛选条

    private var scopeToggleBar: some View {
        HStack(spacing: 8) {
            ForEach(MobileTaskScope.allCases) { scope in
                let isSelected = selectedScope == scope
                Button {
                    selectedScope = scope
                    selectedTaskIDs.removeAll()
                } label: {
                    Text(scope.title)
                        .font(.footnote.weight(isSelected ? .semibold : .medium))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                        .frame(maxWidth: .infinity, minHeight: 32)
                        .background(
                            isSelected ? palette.accent.opacity(0.12) : palette.surface,
                            in: Capsule()
                        )
                        .overlay(
                            Capsule().strokeBorder(isSelected ? palette.accent.opacity(0.45) : palette.stroke, lineWidth: 1)
                        )
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.top, 10)
        .padding(.bottom, 4)
    }

    private var activeSummaryCard: some View {
        let combinedSpeed = tasks.combinedSpeedBytesPerSec(for: scopedTasks)
        let summaryTitle = pausedSummaryTasks.isEmpty
            ? L10n.string("ios.tasks.summary.active", activeSummaryTasks.count)
            : L10n.string("ios.tasks.summary.active-and-paused", activeSummaryTasks.count, pausedSummaryTasks.count)
        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .center, spacing: 10) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(summaryTitle)
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                    Text(
                        combinedSpeed > 0
                            ? MobileTransferMetricsFormatter.formatSpeed(combinedSpeed)
                            : L10n.string("ios.tasks.summary.waiting")
                    )
                    .font(.caption.monospacedDigit().weight(combinedSpeed > 0 ? .semibold : .regular))
                    .foregroundStyle(combinedSpeed > 0 ? palette.accent : .secondary)
                }

                Spacer(minLength: 8)

                HStack(spacing: 6) {
                    if hasPausable {
                        Button {
                            tasks.pauseAll(profileID: scopedProfileID)
                        } label: {
                            Label(L10n.string("ios.tasks.action.pause-all"), systemImage: "pause.fill")
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.primary)
                                .padding(.horizontal, 10)
                                .padding(.vertical, 7)
                                .background(palette.fill, in: Capsule())
                        }
                        .buttonStyle(.plain)
                    }
                    if hasResumable {
                        Button {
                            tasks.resumeAll(profileID: scopedProfileID)
                        } label: {
                            Label(L10n.string("ios.tasks.action.resume-all"), systemImage: "play.fill")
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.white)
                                .padding(.horizontal, 10)
                                .padding(.vertical, 7)
                                .background(palette.accent, in: Capsule())
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
        .padding(14)
        .lsCard()
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.top, 10)
    }

    private var filterCapsulesBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(MobileTaskFilter.allCases) { filter in
                    let count = scopedTasks.filter { filter.matches($0) }.count
                    let isSelected = selectedFilter == filter
                    Button {
                        selectedFilter = filter
                    } label: {
                        HStack(spacing: 4) {
                            Text(filter.title)
                                .font(.footnote.weight(isSelected ? .semibold : .medium))
                            if count > 0 {
                                Text("\(count)")
                                    .font(.caption2.monospacedDigit().weight(.semibold))
                                    .foregroundStyle(isSelected ? palette.accent : .secondary)
                            }
                        }
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 7)
                        .background(
                            isSelected ? palette.accent.opacity(0.12) : palette.surface,
                            in: Capsule()
                        )
                        .overlay(
                            Capsule().strokeBorder(isSelected ? palette.accent.opacity(0.45) : palette.stroke, lineWidth: 1)
                        )
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.vertical, 10)
        }
    }

    private var batchDeleteBottomBar: some View {
        HStack(spacing: 10) {
            Button {
                isSelectionMode = false
                selectedTaskIDs.removeAll()
            } label: {
                Text(L10n.string("ios.common.cancel"))
            }
            .buttonStyle(LSSecondaryButtonStyle())

            Button(role: .destructive) {
                isConfirmBatchDeletePresented = true
            } label: {
                Label(L10n.string("ios.tasks.action.delete-selected", selectedTaskIDs.count), systemImage: "trash")
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
            .disabled(selectedTaskIDs.isEmpty)
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.vertical, 10)
        .background(palette.surface)
        .overlay(alignment: .top) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func toggleSelection(for task: MobileTransferTask) {
        guard isSelectionMode, task.canBatchDelete else { return }
        if selectedTaskIDs.contains(task.id) {
            selectedTaskIDs.remove(task.id)
        } else {
            selectedTaskIDs.insert(task.id)
        }
    }

    @ViewBuilder
    private func taskSection<Content: View>(title: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(title)
                .font(.footnote.weight(.semibold))
                .foregroundStyle(.secondary)
                .padding(.horizontal, 6)
                .accessibilityAddTraits(.isHeader)
            VStack(spacing: 10) {
                content()
            }
        }
    }

    private func pendingDeleteRow(_ task: MobileTransferTask) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            taskHeader(task, tint: palette.accent)
            Text(L10n.string("ios.tasks.awaiting-delete.detail", task.targetProfileName ?? ""))
                .font(.footnote)
                .foregroundStyle(.secondary)
            if let error = task.errorMessage {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(palette.danger)
            }
            HStack(spacing: 10) {
                Button {
                    tasks.keepSourceAndComplete(taskID: task.id)
                } label: {
                    Text(L10n.string("ios.tasks.keep-source"))
                        .font(.subheadline.weight(.medium))
                        .frame(maxWidth: .infinity, minHeight: 40)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)

                Button(role: .destructive) {
                    pendingSourceDeleteTask = task
                } label: {
                    Text(L10n.string("ios.tasks.delete-source.action"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .frame(maxWidth: .infinity, minHeight: 40)
                        .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)
            }
        }
        .padding(14)
        .lsCard()
    }

    private func activeTaskRow(_ task: MobileTransferTask) -> some View {
        let isSelected = selectedTaskIDs.contains(task.id)
        let speed = task.status == .running ? tasks.speedBytesPerSec(for: task.id) : 0
        let eta = task.status == .running ? tasks.etaText(for: task) : nil
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                if isSelectionMode && task.canBatchDelete {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 20))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                }
                taskHeader(task, tint: task.status == .pausedByCellular ? .orange : palette.accent)
            }

            if task.hasIndeterminateProgress {
                ProgressView()
                    .progressViewStyle(.linear)
                    .tint(palette.accent)
            } else {
                ProgressView(value: task.progressFraction)
                    .tint(task.status.isPaused ? .secondary : palette.accent)
            }

            HStack(spacing: 8) {
                Text(task.statusLabel)
                    .font(.caption)
                    .foregroundStyle(task.status == .pausedByCellular ? .orange : .secondary)
                Spacer(minLength: 8)
                if task.totalBytes > 0 {
                    Text("\(Self.formatBytes(task.transferredBytes)) / \(Self.formatBytes(task.totalBytes))")
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                } else if task.transferredBytes > 0 {
                    Text(Self.formatBytes(task.transferredBytes))
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }

            if speed > 0 {
                HStack(spacing: 8) {
                    Text(MobileTransferMetricsFormatter.formatSpeed(speed))
                        .font(.caption.monospacedDigit().weight(.medium))
                        .foregroundStyle(palette.accent)
                    if let eta {
                        Text("·")
                            .font(.caption)
                            .foregroundStyle(.tertiary)
                        Text(L10n.string("ios.tasks.eta.remaining", eta))
                            .font(.caption.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                }
            }

            if !isSelectionMode {
                HStack(spacing: 10) {
                    if task.status.isPaused {
                        taskActionButton(
                            title: L10n.string("ios.tasks.action.resume"),
                            systemImage: "play.fill",
                            tint: palette.accent
                        ) {
                            tasks.resume(taskID: task.id)
                        }
                    } else {
                        taskActionButton(
                            title: L10n.string("ios.tasks.action.pause"),
                            systemImage: "pause.fill",
                            tint: .primary
                        ) {
                            tasks.pause(taskID: task.id)
                        }
                    }
                    taskActionButton(
                        title: L10n.string("ios.common.cancel"),
                        systemImage: "xmark",
                        tint: palette.danger
                    ) {
                        tasks.cancel(taskID: task.id)
                    }
                }
            }
        }
        .padding(14)
        .lsCard()
        .overlay(
            RoundedRectangle(cornerRadius: LSMetrics.cardRadius, style: .continuous)
                .strokeBorder(isSelectionMode && isSelected ? palette.accent : .clear, lineWidth: 1.5)
        )
        .opacity(isSelectionMode && !task.canBatchDelete ? 0.55 : 1)
        .contentShape(Rectangle())
        .onTapGesture {
            toggleSelection(for: task)
        }
    }

    private func finishedTaskRow(_ task: MobileTransferTask) -> some View {
        let isSelected = selectedTaskIDs.contains(task.id)
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                if isSelectionMode && task.canBatchDelete {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 20))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                }
                taskHeader(
                    task,
                    tint: task.status == .completed ? palette.success : (task.status == .failed ? palette.danger : .secondary)
                )
            }
            HStack {
                Text(task.statusLabel)
                    .font(.caption)
                    .foregroundStyle(task.status == .completed ? palette.success : (task.status == .failed ? palette.danger : .secondary))
                Spacer(minLength: 8)
                if task.totalBytes > 0 {
                    Text(Self.formatBytes(task.totalBytes))
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }
            if let error = task.errorMessage {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(palette.danger)
            }
            if !isSelectionMode {
                HStack(spacing: 10) {
                    if let downloadedURL = tasks.completedDownloadURL(for: task) {
                        ShareLink(item: downloadedURL) {
                            Label(L10n.string("ios.tasks.action.export"), systemImage: "square.and.arrow.up")
                                .font(.subheadline.weight(.medium))
                                .foregroundStyle(palette.accent)
                                .frame(maxWidth: .infinity, minHeight: 38)
                                .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        }
                    }
                    if task.status == .failed || task.status == .cancelled {
                        taskActionButton(
                            title: L10n.string("ios.tasks.action.retry"),
                            systemImage: "arrow.clockwise",
                            tint: palette.accent
                        ) {
                            tasks.retry(taskID: task.id)
                        }
                    }
                    taskActionButton(
                        title: L10n.string("ios.tasks.action.remove"),
                        systemImage: "trash",
                        tint: .secondary
                    ) {
                        tasks.remove(taskID: task.id)
                    }
                }
            }
        }
        .padding(14)
        .lsCard()
        .overlay(
            RoundedRectangle(cornerRadius: LSMetrics.cardRadius, style: .continuous)
                .strokeBorder(isSelectionMode && isSelected ? palette.accent : .clear, lineWidth: 1.5)
        )
        .contentShape(Rectangle())
        .onTapGesture {
            toggleSelection(for: task)
        }
    }

    private func taskHeader(_ task: MobileTransferTask, tint: Color) -> some View {
        HStack(spacing: 12) {
            Image(systemName: task.iconSystemImage)
                .font(.system(size: 20, weight: .semibold))
                .foregroundStyle(tint)
                .frame(width: 36, height: 36)
                .background(tint.opacity(0.12), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            VStack(alignment: .leading, spacing: 3) {
                Text(task.fileName)
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)
                Text(task.directionSummary)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
        }
    }

    private func taskActionButton(title: String, systemImage: String, tint: Color, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(title, systemImage: systemImage)
                .font(.subheadline.weight(.medium))
                .foregroundStyle(tint)
                .frame(maxWidth: .infinity, minHeight: 38)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private static func formatBytes(_ bytes: Int64) -> String {
        let formatter = ByteCountFormatter()
        formatter.countStyle = .file
        return formatter.string(fromByteCount: bytes)
    }
}
