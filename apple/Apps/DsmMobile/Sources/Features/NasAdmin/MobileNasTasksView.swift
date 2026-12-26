import DsmCore
import DsmLocalization
import SwiftUI

/// 设备管理 — 计划任务页：展示全部已启用与已停用任务，支持停用与重新启用、手动运行与确认弹窗。
struct MobileNasTasksView: View {
    let store: MobileNasAdminStore

    @State private var runTarget: NasScheduledTask?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.tasksLoading && store.scheduledTasks.isEmpty {
                MobileNasLoadingState(message: L10n.string("ios.nas.tasks.loading"))
            } else if let error = store.tasksError, store.scheduledTasks.isEmpty {
                LSEmptyState(
                    systemImage: "calendar.badge.exclamationmark",
                    title: L10n.string("ios.nas.tasks.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.nas.retry")) {
                        Task { await store.loadTasks(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if store.scheduledTasks.isEmpty {
                LSEmptyState(
                    systemImage: "calendar.badge.clock",
                    title: L10n.string("ios.nas.tasks.empty.title"),
                    message: L10n.string("ios.nas.tasks.empty.message")
                )
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 12) {
                        let enabledCount = store.scheduledTasks.filter(\.isEnabled).count
                        MobileNasSectionTitle(
                            title: L10n.string("ios.nas.tasks.section"),
                            trailing: L10n.string("ios.nas.tasks.summary", enabledCount, store.scheduledTasks.count)
                        )
                        ForEach(store.scheduledTasks) { task in
                            taskCard(task)
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.loadTasks(silent: false)
                }
            }
        }
        .lsDialog(item: $runTarget) { task in
            ScheduledTaskRunConfirmDialog(task: task) {
                Task { await store.runTask(task) }
            }
        }
    }

    private func taskCard(_ task: NasScheduledTask) -> some View {
        let isBusy = store.busyTaskIDs.contains(task.id)
        let toggleBinding = Binding<Bool>(
            get: { task.isEnabled },
            set: { newValue in
                guard newValue != task.isEnabled else { return }
                Task { await store.setTaskEnabled(task, enabled: newValue) }
            }
        )

        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 10) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(task.name)
                        .font(.subheadline.weight(.semibold))
                        .lineLimit(2)
                    HStack(spacing: 6) {
                        Text(MobileNasMetricFormatter.taskTypeTitle(task.type))
                            .font(.caption2.weight(.medium))
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(palette.fill, in: Capsule())
                        if let owner = task.owner, !owner.isEmpty {
                            Text(owner)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                }
                Spacer(minLength: 8)
                if isBusy {
                    ProgressView().controlSize(.small)
                } else {
                    Toggle(L10n.string("ios.nas.tasks.toggle.label"), isOn: toggleBinding)
                        .labelsHidden()
                        .tint(palette.accent)
                        .disabled(!task.isEnabledKnown || Int(task.id) == nil)
                        .accessibilityIdentifier("nas.task.toggle.\(task.id)")
                }
            }

            Rectangle().fill(palette.separator).frame(height: 1)

            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(L10n.string(task.isEnabled ? "ios.nas.tasks.status.enabled" : "ios.nas.tasks.status.disabled"))
                        .font(.caption.weight(.medium))
                        .foregroundStyle(task.isEnabled ? palette.success : .secondary)
                    if let next = MobileNasMetricFormatter.taskNextTriggerTitle(task.nextTriggerDescription) {
                        Text(L10n.string("ios.nas.tasks.next-run", next))
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                }
                Spacer()
                if task.canRun && Int(task.id) != nil {
                    let isPowerTask = MobileNasMetricFormatter.isPowerScheduledTask(task)
                    Button {
                        runTarget = task
                    } label: {
                        Label(L10n.string("ios.nas.tasks.action.run"), systemImage: "play.fill")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(isPowerTask ? palette.danger : palette.accent)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 7)
                            .background(isPowerTask ? palette.dangerFill : palette.accent.opacity(0.12), in: Capsule())
                    }
                    .buttonStyle(.plain)
                    .disabled(isBusy)
                    .accessibilityIdentifier("nas.task.run.\(task.id)")
                }
            }
        }
        .padding(14)
        .lsCard()
    }
}

private struct ScheduledTaskRunConfirmDialog: View {
    let task: NasScheduledTask
    let onConfirm: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let isPowerTask = MobileNasMetricFormatter.isPowerScheduledTask(task)
        LSDialogCard(
            systemImage: isPowerTask ? "power" : "play.circle.fill",
            tint: isPowerTask ? palette.danger : palette.accent,
            title: L10n.string("ios.nas.tasks.run.confirm.title"),
            message: L10n.string("ios.nas.tasks.run.confirm.message", task.name)
        ) {
            Button(L10n.string("ios.nas.tasks.action.run"), role: isPowerTask ? .destructive : nil) {
                dismiss()
                onConfirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: isPowerTask ? .destructive : nil))

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}
