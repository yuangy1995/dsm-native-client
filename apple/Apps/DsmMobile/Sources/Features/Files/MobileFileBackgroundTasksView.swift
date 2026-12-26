import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation
import SwiftUI

// MARK: - NAS 后台任务驱动协议与状态管理

protocol MobileFileBackgroundTasksDriver: Sendable {
    func listBackgroundTasks(offset: Int, limit: Int) async throws -> FileBackgroundTaskPage
    @MainActor func canStopBackgroundTask(_ task: FileBackgroundTaskSummary) -> Bool
    func controlBackgroundTask(_ task: FileBackgroundTaskSummary, clearFinished: Bool) async throws -> MutationResult
}

struct DsmFileBackgroundTasksDriver: MobileFileBackgroundTasksDriver {
    private let repositoryProvider: @MainActor @Sendable () -> DsmFileRepository

    init(repositoryProvider: @escaping @MainActor @Sendable () -> DsmFileRepository) {
        self.repositoryProvider = repositoryProvider
    }

    func listBackgroundTasks(offset: Int, limit: Int) async throws -> FileBackgroundTaskPage {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.listBackgroundTasks(offset: offset, limit: limit)
    }

    @MainActor
    func canStopBackgroundTask(_ task: FileBackgroundTaskSummary) -> Bool {
        repositoryProvider().canStopBackgroundTask(task)
    }

    func controlBackgroundTask(_ task: FileBackgroundTaskSummary, clearFinished: Bool) async throws -> MutationResult {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.controlBackgroundTask(task, clearFinished: clearFinished)
    }
}

enum MobileFileBackgroundTaskFilter: String, CaseIterable, Identifiable, Equatable, Sendable {
    case all
    case active
    case finished

    var id: String { rawValue }

    var title: String {
        switch self {
        case .all: L10n.string("background-tasks.filter-all")
        case .active: L10n.string("background-tasks.filter-active")
        case .finished: L10n.string("background-tasks.filter-finished")
        }
    }

    func matches(_ task: FileBackgroundTaskSummary) -> Bool {
        switch self {
        case .all: true
        case .active: task.state == .active
        case .finished: task.state == .finished
        }
    }
}

@MainActor
@Observable
final class MobileFileBackgroundTasksStore {
    let driver: any MobileFileBackgroundTasksDriver
    let toasts: LSToastCenter?

    var filter: MobileFileBackgroundTaskFilter = .all
    private(set) var tasks: [FileBackgroundTaskSummary] = []
    private(set) var hasMore = false
    private(set) var nextOffset = 0
    private(set) var isLoading = false
    private(set) var isLoadingMore = false
    private(set) var isClearingAllFinished = false
    private(set) var errorMessage: String?
    private(set) var controllingTaskIDs: Set<String> = []

    @ObservationIgnored private var generation = UUID()
    @ObservationIgnored private var pollingTask: Task<Void, Never>?

    init(driver: any MobileFileBackgroundTasksDriver, toasts: LSToastCenter? = nil) {
        self.driver = driver
        self.toasts = toasts
    }

    var visibleTasks: [FileBackgroundTaskSummary] {
        tasks.filter { filter.matches($0) }
    }

    var clearableFinishedTasks: [FileBackgroundTaskSummary] {
        tasks.filter { Self.canClearTask($0) }
    }

    var hasActiveTasks: Bool {
        tasks.contains { $0.state == .active }
    }

    static func canClearTask(_ task: FileBackgroundTaskSummary) -> Bool {
        task.state == .finished && task.createdAt != nil && task.method == "start"
    }

    func canStopTask(_ task: FileBackgroundTaskSummary) -> Bool {
        driver.canStopBackgroundTask(task)
    }

    func startPollingIfNeeded() {
        stopPolling()
        pollingTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(4))
                guard !Task.isCancelled, let self else { break }
                if self.hasActiveTasks && !self.isLoading && !self.isLoadingMore && self.controllingTaskIDs.isEmpty {
                    await self.refresh(silent: true)
                }
            }
        }
    }

    func stopPolling() {
        pollingTask?.cancel()
        pollingTask = nil
    }

    func refresh(silent: Bool = false) async {
        let token = UUID()
        generation = token
        if !silent {
            isLoading = true
            errorMessage = nil
        }
        defer {
            if token == generation {
                isLoading = false
            }
        }
        do {
            let page = try await driver.listBackgroundTasks(offset: 0, limit: 100)
            guard token == generation, !Task.isCancelled else { return }
            tasks = page.tasks
            nextOffset = page.nextOffset
            hasMore = page.hasMore
            errorMessage = nil
        } catch is CancellationError {
            return
        } catch {
            guard token == generation else { return }
            if !silent {
                errorMessage = Self.userMessage(for: error)
            }
        }
    }

    func loadMore() async {
        guard hasMore, !isLoading, !isLoadingMore else { return }
        let token = generation
        let offset = nextOffset
        isLoadingMore = true
        defer { isLoadingMore = false }
        do {
            let page = try await driver.listBackgroundTasks(offset: offset, limit: 100)
            guard token == generation, !Task.isCancelled else { return }
            let existingIDs = Set(tasks.map(\.id))
            tasks.append(contentsOf: page.tasks.filter { !existingIDs.contains($0.id) })
            nextOffset = page.nextOffset
            hasMore = page.hasMore
        } catch is CancellationError {
            return
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
        }
    }

    @discardableResult
    func controlTask(_ task: FileBackgroundTaskSummary, clearFinished: Bool) async -> MutationResult? {
        if clearFinished {
            guard Self.canClearTask(task) else { return nil }
        } else {
            guard canStopTask(task) else { return nil }
        }
        guard controllingTaskIDs.insert(task.id).inserted else { return nil }
        defer { controllingTaskIDs.remove(task.id) }
        do {
            let result = try await driver.controlBackgroundTask(task, clearFinished: clearFinished)
            switch result.status {
            case .confirmedSuccess:
                toasts?.show(L10n.string(clearFinished ? "files.tasks.cleared" : "files.tasks.stopped"))
            case .unsupported:
                toasts?.show(L10n.string("files.tasks.unsupported"), kind: .info)
            case .permissionDenied:
                toasts?.show(L10n.string("ios.files.bg-tasks.error.permission"), kind: .error)
            default:
                let key = clearFinished ? "ios.files.bg-tasks.toast.clear-pending" : "ios.files.bg-tasks.toast.stop-pending"
                toasts?.show(L10n.string(key), kind: .info)
            }
            await refresh(silent: true)
            return result
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
            return nil
        }
    }

    func clearAllFinishedTasks() async {
        guard !isClearingAllFinished else { return }
        let targets = clearableFinishedTasks
        guard !targets.isEmpty else { return }
        isClearingAllFinished = true
        defer { isClearingAllFinished = false }
        var succeeded = 0
        var failed = 0
        for task in targets {
            guard controllingTaskIDs.insert(task.id).inserted else { continue }
            defer { controllingTaskIDs.remove(task.id) }
            do {
                let result = try await driver.controlBackgroundTask(task, clearFinished: true)
                if result.status == .confirmedSuccess {
                    succeeded += 1
                } else {
                    failed += 1
                }
            } catch {
                failed += 1
            }
        }
        await refresh(silent: true)
        if failed == 0, succeeded > 0 {
            toasts?.show(L10n.string("ios.files.bg-tasks.toast.cleared-count", succeeded))
        } else if succeeded > 0 {
            toasts?.show(L10n.string("ios.files.bg-tasks.toast.cleared-partial", succeeded, failed), kind: .info)
        } else {
            toasts?.show(L10n.string("ios.files.bg-tasks.toast.clear-pending"), kind: .error)
        }
    }

    private static func userMessage(for error: Error) -> String {
        if let appError = error as? AppError { return appError.safeUserMessage }
        if let localized = error as? LocalizedError, let desc = localized.errorDescription { return desc }
        return L10n.string("background-tasks.error-description")
    }
}

// MARK: - NAS 后台任务全屏子页

struct MobileFileBackgroundTasksView: View {
    let context: MobileWorkspaceContext

    @Environment(\.lsPalette) private var palette
    @State private var store: MobileFileBackgroundTasksStore
    @State private var detailTask: FileBackgroundTaskSummary?
    @State private var pendingAction: TaskControlRequest?
    @State private var isConfirmClearAllPresented = false

    private struct TaskControlRequest: Identifiable {
        let task: FileBackgroundTaskSummary
        let clearFinished: Bool
        var id: String { "\(task.id):\(clearFinished)" }
    }

    init(context: MobileWorkspaceContext) {
        self.context = context
        let driver = DsmFileBackgroundTasksDriver { context.files }
        _store = State(initialValue: MobileFileBackgroundTasksStore(driver: driver, toasts: context.toasts))
    }

    var body: some View {
        VStack(spacing: 0) {
            scopeBanner
            filterCapsulesBar

            Group {
                if store.isLoading && store.tasks.isEmpty {
                    VStack(spacing: 12) {
                        ProgressView()
                        Text(L10n.string("background-tasks.loading"))
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let error = store.errorMessage, store.tasks.isEmpty {
                    LSEmptyState(
                        systemImage: "exclamationmark.triangle",
                        title: L10n.string("background-tasks.error-title"),
                        message: error
                    ) {
                        Button(L10n.string("background-tasks.retry")) {
                            Task { await store.refresh() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else if store.tasks.isEmpty {
                    LSEmptyState(
                        systemImage: "clock.badge.checkmark",
                        title: L10n.string("background-tasks.empty-title"),
                        message: L10n.string("background-tasks.empty-description")
                    )
                } else if store.visibleTasks.isEmpty {
                    LSEmptyState(
                        systemImage: "line.3.horizontal.decrease.circle",
                        title: L10n.string("background-tasks.filtered-empty-title"),
                        message: L10n.string("background-tasks.filtered-empty-description")
                    ) {
                        Button(L10n.string("background-tasks.show-all")) {
                            store.filter = .all
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else {
                    ScrollView {
                        VStack(spacing: 12) {
                            ForEach(store.visibleTasks) { task in
                                taskCard(task)
                            }
                            if store.hasMore {
                                Button {
                                    Task { await store.loadMore() }
                                } label: {
                                    if store.isLoadingMore {
                                        ProgressView()
                                    } else {
                                        Text(L10n.string("background-tasks.load-more"))
                                    }
                                }
                                .buttonStyle(LSSecondaryButtonStyle())
                                .disabled(store.isLoadingMore)
                            }
                        }
                        .padding(LSMetrics.pagePadding)
                    }
                    .refreshable {
                        await store.refresh()
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.files.bg-tasks.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if !store.clearableFinishedTasks.isEmpty {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.files.bg-tasks.clear-finished")) {
                        isConfirmClearAllPresented = true
                    }
                    .disabled(store.isClearingAllFinished)
                }
            }
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    Task { await store.refresh() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .disabled(store.isLoading)
                .accessibilityLabel(L10n.string("background-tasks.refresh"))
            }
        }
        .task {
            await store.refresh()
            store.startPollingIfNeeded()
        }
        .onDisappear {
            store.stopPolling()
        }
        .lsDialog(item: $pendingAction) { request in
            LSDialogCard(
                systemImage: request.clearFinished ? "trash" : "stop.circle",
                tint: palette.danger,
                title: L10n.string(request.clearFinished ? "files.tasks.clear" : "files.tasks.stop"),
                message: L10n.string(request.clearFinished ? "files.tasks.clearNotice" : "files.tasks.stopNotice")
            ) {
                Button(role: .destructive) {
                    pendingAction = nil
                    Task { _ = await store.controlTask(request.task, clearFinished: request.clearFinished) }
                } label: {
                    Text(L10n.string(request.clearFinished ? "files.tasks.clear" : "files.tasks.stop"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    pendingAction = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(isPresented: $isConfirmClearAllPresented) {
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.files.bg-tasks.clear-all.title"),
                message: L10n.string("ios.files.bg-tasks.clear-all.message", store.clearableFinishedTasks.count)
            ) {
                Button(role: .destructive) {
                    isConfirmClearAllPresented = false
                    Task { await store.clearAllFinishedTasks() }
                } label: {
                    Text(L10n.string("ios.files.bg-tasks.clear-finished"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    isConfirmClearAllPresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $detailTask) { task in
            taskDetailDialog(task)
        }
    }

    private var scopeBanner: some View {
        HStack(spacing: 10) {
            Image(systemName: "server.rack")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(palette.accent)
            Text(L10n.string("ios.files.bg-tasks.subtitle", context.profile.displayName))
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .lsCard(radius: 12)
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.top, 10)
    }

    private var filterCapsulesBar: some View {
        HStack(spacing: 8) {
            ForEach(MobileFileBackgroundTaskFilter.allCases) { option in
                let isSelected = store.filter == option
                let count = store.tasks.filter { option.matches($0) }.count
                Button {
                    store.filter = option
                } label: {
                    HStack(spacing: 4) {
                        Text(option.title)
                            .font(.footnote.weight(isSelected ? .semibold : .medium))
                        if count > 0 {
                            Text("\(count)")
                                .font(.caption2.monospacedDigit().weight(.semibold))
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
            Spacer()
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.vertical, 10)
    }

    private func taskCard(_ task: FileBackgroundTaskSummary) -> some View {
        let isBusy = store.controllingTaskIDs.contains(task.id)
        let canClear = MobileFileBackgroundTasksStore.canClearTask(task)
        let canStop = store.canStopTask(task)
        let isActive = task.state == .active

        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 12) {
                Image(systemName: Self.iconName(for: task.kind))
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(isActive ? palette.accent : .secondary)
                    .frame(width: 36, height: 36)
                    .background((isActive ? palette.accent : Color.secondary).opacity(0.12), in: RoundedRectangle(cornerRadius: 10, style: .continuous))

                VStack(alignment: .leading, spacing: 3) {
                    Text(Self.kindTitle(for: task.kind))
                        .font(.subheadline.weight(.semibold))
                    if let created = task.createdAt {
                        Text(created.formatted(.dateTime.year().month().day().hour().minute().locale(L10n.locale)))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }

                Spacer(minLength: 8)

                Text(L10n.string(isActive ? "background-tasks.state-active" : "background-tasks.state-finished"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(isActive ? palette.accent : .secondary)
                    .padding(.horizontal, 9)
                    .padding(.vertical, 4)
                    .background((isActive ? palette.accent : Color.secondary).opacity(0.12), in: Capsule())
            }

            if let progress = task.progress {
                ProgressView(value: min(max(progress, 0), 1))
                    .tint(isActive ? palette.accent : .secondary)
            } else if isActive {
                ProgressView()
                    .progressViewStyle(.linear)
                    .tint(palette.accent)
            }

            if let metrics = Self.progressSummary(for: task) {
                Text(metrics)
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }

            HStack(spacing: 10) {
                Button {
                    detailTask = task
                } label: {
                    Label(L10n.string("files.tasks.details"), systemImage: "info.circle")
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.primary)
                        .frame(maxWidth: .infinity, minHeight: 38)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)

                if canStop || canClear {
                    Button(role: .destructive) {
                        pendingAction = TaskControlRequest(task: task, clearFinished: canClear)
                    } label: {
                        if isBusy {
                            ProgressView()
                                .controlSize(.small)
                                .frame(maxWidth: .infinity, minHeight: 38)
                                .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        } else {
                            Label(
                                L10n.string(canClear ? "files.tasks.clear" : "files.tasks.stop"),
                                systemImage: canClear ? "trash" : "stop.circle"
                            )
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(palette.danger)
                            .frame(maxWidth: .infinity, minHeight: 38)
                            .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        }
                    }
                    .buttonStyle(.plain)
                    .disabled(isBusy)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    private func taskDetailDialog(_ task: FileBackgroundTaskSummary) -> some View {
        LSDialogCard(
            systemImage: Self.iconName(for: task.kind),
            title: Self.kindTitle(for: task.kind),
            message: context.profile.displayName
        ) {
            VStack(alignment: .leading, spacing: 10) {
                detailRow(
                    label: L10n.string("background-tasks.filter-label"),
                    value: L10n.string(task.state == .finished ? "background-tasks.state-finished" : "background-tasks.state-active")
                )
                if let created = task.createdAt {
                    detailRow(
                        label: L10n.string("files.tasks.created"),
                        value: created.formatted(.dateTime.year().month().day().hour().minute().second().locale(L10n.locale))
                    )
                }
                if let progress = task.progress {
                    detailRow(
                        label: L10n.string("ios.files.bg-tasks.detail.progress"),
                        value: "\(Int((min(max(progress, 0), 1) * 100).rounded()))%"
                    )
                }
                if let metrics = Self.progressSummary(for: task) {
                    Text(metrics)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Text(L10n.string("files.tasks.scope"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        } actions: {
            Button(L10n.string("files.common.close")) {
                detailTask = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func detailRow(label: String, value: String) -> some View {
        HStack {
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Text(value)
                .font(.caption.weight(.medium))
                .foregroundStyle(.primary)
                .multilineTextAlignment(.trailing)
        }
    }

    static func kindTitle(for kind: FileBackgroundTaskKind) -> String {
        switch kind {
        case .copyOrMove: L10n.string("background-tasks.kind-copy-move")
        case .delete: L10n.string("background-tasks.kind-delete")
        case .compress: L10n.string("background-tasks.kind-compress")
        case .extract: L10n.string("background-tasks.kind-extract")
        }
    }

    static func iconName(for kind: FileBackgroundTaskKind) -> String {
        switch kind {
        case .copyOrMove: "doc.on.doc"
        case .delete: "trash"
        case .compress: "archivebox"
        case .extract: "arrow.up.doc"
        }
    }

    static func progressSummary(for task: FileBackgroundTaskSummary) -> String? {
        var parts: [String] = []
        if let processed = task.processedItemCount, let total = task.totalItemCount, total > 0 {
            parts.append(L10n.string(
                "background-tasks.items-progress",
                processed.formatted(.number.locale(L10n.locale)),
                total.formatted(.number.locale(L10n.locale))
            ))
        } else if let processed = task.processedItemCount {
            parts.append(L10n.string(
                "background-tasks.items-processed",
                processed.formatted(.number.locale(L10n.locale))
            ))
        }
        if let processed = task.processedBytes, let total = task.totalBytes, total > 0 {
            parts.append(L10n.string(
                "background-tasks.bytes-progress",
                processed.formatted(.byteCount(style: .file).locale(L10n.locale)),
                total.formatted(.byteCount(style: .file).locale(L10n.locale))
            ))
        } else if let processed = task.processedBytes {
            parts.append(L10n.string(
                "background-tasks.bytes-processed",
                processed.formatted(.byteCount(style: .file).locale(L10n.locale))
            ))
        }
        if parts.isEmpty, task.progress == nil {
            return L10n.string("background-tasks.progress-unknown")
        }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }
}
