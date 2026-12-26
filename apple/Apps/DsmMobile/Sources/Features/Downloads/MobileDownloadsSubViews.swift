import DsmCore
import DsmLocalization
import SwiftUI
import UIKit
import UniformTypeIdentifiers

// MARK: - 任务详情全屏子页

private enum MobileDownloadDetailDialog: Identifiable {
    case remove(MobileDownloadRemoveConfirmation)
    case finishSeeding(DownloadStationTask)

    var id: String {
        switch self {
        case .remove(let confirmation): "remove:\(confirmation.id)"
        case .finishSeeding(let task): "finish-seeding:\(task.id)"
        }
    }
}

struct MobileDownloadTaskDetailView: View {
    let store: MobileDownloadsStore
    let initialTask: DownloadStationTask

    @State private var currentTask: DownloadStationTask
    @State private var details: DownloadStationTaskDetails?
    @State private var isLoadingDetails = false
    @State private var showFolderPicker = false
    @State private var activeDialog: MobileDownloadDetailDialog?

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    init(store: MobileDownloadsStore, initialTask: DownloadStationTask) {
        self.store = store
        self.initialTask = initialTask
        _currentTask = State(initialValue: initialTask)
    }

    private var status: MobileDownloadTaskStatus {
        MobileDownloadTaskStatus(rawStatus: currentTask.status)
    }

    private var isBusy: Bool {
        store.busyTaskIDs.contains(currentTask.id)
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                overviewCard
                actionsSection
                infoSection
                if let files = details?.files, !files.isEmpty {
                    filesSection(files)
                }
                if let trackers = details?.trackers, !trackers.isEmpty {
                    trackersSection(trackers)
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.downloads.detail.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            await loadDetails()
        }
        .onChange(of: store.snapshot) { _, snapshot in
            if let latest = snapshot?.tasks.first(where: { $0.id == currentTask.id }) {
                currentTask = latest
            }
        }
        .navigationDestination(isPresented: $showFolderPicker) {
            MobileDownloadFolderPickerView(
                context: store.context,
                initialDestination: currentTask.destination ?? store.defaultDestination
            ) { chosen in
                showFolderPicker = false
                Task {
                    if let updated = await store.editDestination(for: currentTask, destination: chosen) {
                        currentTask = updated
                    }
                }
            }
        }
        .lsDialog(item: $activeDialog) { dialog in
            switch dialog {
            case .remove(let confirmation):
                LSDialogCard(
                    systemImage: "trash",
                    tint: palette.danger,
                    title: L10n.string("ios.downloads.remove.title"),
                    message: L10n.string("ios.downloads.remove.message", confirmation.task.title)
                ) {
                    if confirmation.isUnfinished {
                        VStack(spacing: 8) {
                            removeModeButton(
                                mode: .removeTaskOnly,
                                selected: confirmation.mode == .removeTaskOnly
                            ) {
                                activeDialog = .remove(MobileDownloadRemoveConfirmation(task: confirmation.task, mode: .removeTaskOnly))
                            }
                            removeModeButton(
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
                        Task {
                            if await store.removeTask(target.task, mode: target.mode) {
                                dismiss()
                            }
                        }
                    } label: {
                        Text(L10n.string("ios.downloads.remove.confirm"))
                    }
                    .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                    Button(L10n.string("ios.common.cancel")) {
                        activeDialog = nil
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                }
            case .finishSeeding(let task):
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
        }
    }

    private var overviewCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(currentTask.title)
                .font(.headline)
                .foregroundStyle(.primary)

            if let progress = currentTask.progress {
                ProgressView(value: progress)
                    .tint(status == .error ? palette.danger : palette.accent)
            }

            HStack {
                Text(L10n.string(status.titleKey))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(status == .error ? palette.danger : palette.accent)
                Spacer()
                Text(MobileDownloadFormat.percentage(currentTask.progress))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.secondary)
                    .monospacedDigit()
            }

            HStack(spacing: 16) {
                Label(MobileDownloadFormat.speed(currentTask.downloadBytesPerSecond), systemImage: "arrow.down")
                    .font(.caption)
                    .foregroundStyle(palette.accent)
                    .monospacedDigit()
                Label(MobileDownloadFormat.speed(currentTask.uploadBytesPerSecond), systemImage: "arrow.up")
                    .font(.caption)
                    .foregroundStyle(palette.success)
                    .monospacedDigit()
                Spacer()
            }
        }
        .padding(16)
        .lsCard()
    }

    private var actionsSection: some View {
        LSFormSection(title: L10n.string("ios.downloads.detail.actions")) {
            if status.canPause {
                Button {
                    Task { _ = await store.controlTask(currentTask, action: .pause) }
                } label: {
                    LSValueRow(systemImage: "pause.circle", label: L10n.string("ios.downloads.action.pause"), showsChevron: false)
                }
                .buttonStyle(.plain)
                .disabled(isBusy)
            }
            if status.canResume {
                Button {
                    Task { _ = await store.controlTask(currentTask, action: .resume) }
                } label: {
                    LSValueRow(systemImage: "play.circle", label: L10n.string("ios.downloads.action.resume"), showsChevron: false)
                }
                .buttonStyle(.plain)
                .disabled(isBusy)
            }
            if status.canFinishSeeding
                && store.supportsFinishSeeding
                && (currentTask.downloadedBytes.map { $0 > 0 } ?? true) {
                Button {
                    activeDialog = .finishSeeding(currentTask)
                } label: {
                    LSValueRow(systemImage: "stop.circle", label: L10n.string("ios.downloads.action.finish-seeding"), showsChevron: false)
                }
                .buttonStyle(.plain)
                .disabled(isBusy)
            }
            if store.supportsDestinationEditing {
                Button {
                    showFolderPicker = true
                } label: {
                    LSValueRow(
                        systemImage: "folder",
                        label: L10n.string("ios.downloads.action.edit-destination"),
                        value: MobileDownloadPathHelper.displayPath(currentTask.destination)
                    )
                }
                .buttonStyle(.plain)
                .disabled(isBusy)
            }
            if store.supportsTaskRemoval {
                Button {
                    activeDialog = .remove(MobileDownloadRemoveConfirmation(task: currentTask))
                } label: {
                    LSValueRow(
                        systemImage: "trash",
                        label: L10n.string("ios.downloads.action.remove"),
                        tint: palette.danger,
                        showsChevron: false
                    )
                }
                .buttonStyle(.plain)
                .disabled(isBusy)
            }
        }
    }

    private var infoSection: some View {
        LSFormSection(title: L10n.string("ios.downloads.detail.info")) {
            LSValueRow(
                systemImage: "internaldrive",
                label: L10n.string("ios.downloads.detail.size"),
                value: MobileDownloadFormat.byteCount(currentTask.sizeBytes),
                showsChevron: false
            )
            LSValueRow(
                systemImage: "arrow.down.doc",
                label: L10n.string("ios.downloads.detail.downloaded"),
                value: MobileDownloadFormat.byteCount(currentTask.downloadedBytes),
                showsChevron: false
            )
            LSValueRow(
                systemImage: "arrow.up.doc",
                label: L10n.string("ios.downloads.detail.uploaded"),
                value: MobileDownloadFormat.byteCount(currentTask.uploadedBytes),
                showsChevron: false
            )
            LSValueRow(
                systemImage: "folder",
                label: L10n.string("ios.downloads.detail.destination"),
                value: MobileDownloadPathHelper.displayPath(currentTask.destination),
                showsChevron: false
            )
            if let ratio = currentTask.shareRatio {
                LSValueRow(
                    systemImage: "arrow.triangle.2.circlepath",
                    label: L10n.string("ios.downloads.detail.share-ratio"),
                    value: String(format: "%.2f", ratio),
                    showsChevron: false
                )
            }
            if let seeders = details?.connectedSeeders, let leechers = details?.connectedLeechers {
                LSValueRow(
                    systemImage: "person.2",
                    label: L10n.string("ios.downloads.detail.peers"),
                    value: L10n.string("ios.downloads.detail.peers.value", seeders, leechers),
                    showsChevron: false
                )
            }
            if isLoadingDetails {
                HStack(spacing: 10) {
                    ProgressView()
                    Text(L10n.string("ios.downloads.detail.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                    Spacer()
                }
                .padding(.horizontal, 16)
                .frame(minHeight: LSMetrics.rowHeight)
            }
        }
    }

    private func filesSection(_ files: [DownloadStationTaskFile]) -> some View {
        LSFormSection(title: L10n.string("ios.downloads.detail.files", files.count)) {
            ForEach(Array(files.prefix(30).enumerated()), id: \.offset) { _, file in
                VStack(alignment: .leading, spacing: 4) {
                    Text(file.name)
                        .font(.subheadline)
                        .foregroundStyle(.primary)
                        .lineLimit(2)
                    Text("\(MobileDownloadFormat.byteCount(file.downloadedBytes)) / \(MobileDownloadFormat.byteCount(file.sizeBytes))")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
            }
        }
    }

    private func trackersSection(_ trackers: [DownloadStationTaskTracker]) -> some View {
        LSFormSection(title: L10n.string("ios.downloads.detail.trackers", trackers.count)) {
            ForEach(Array(trackers.prefix(20).enumerated()), id: \.offset) { _, tracker in
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(tracker.displayAddress)
                            .font(.subheadline)
                            .lineLimit(1)
                        if let statusText = tracker.status, !statusText.isEmpty {
                            Text(statusText)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                    Spacer()
                    if let seeds = tracker.seeds {
                        Text(L10n.string("ios.downloads.bt.seeds", seeds))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .monospacedDigit()
                    }
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
            }
        }
    }

    private func removeModeButton(mode: MobileDownloadRemoveMode, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(alignment: .top, spacing: 10) {
                Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                    .foregroundStyle(selected ? palette.accent : .secondary)
                VStack(alignment: .leading, spacing: 2) {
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

    private func loadDetails() async {
        isLoadingDetails = true
        defer { isLoadingDetails = false }
        if let loaded = try? await store.loadTaskDetails(id: currentTask.id) {
            details = loaded
            currentTask = loaded.task
        }
    }
}

// MARK: - 新建下载任务全屏子页

struct MobileDownloadCreateTaskView: View {
    enum SourceKind: String, CaseIterable, Identifiable {
        case link
        case taskFile
        var id: String { rawValue }
    }

    let store: MobileDownloadsStore
    let prefilledURI: String?
    let onCreated: () -> Void

    @State private var sourceKind: SourceKind = .link
    @State private var linkText = ""
    @State private var detectedClipboardLink: String?
    @State private var selectedFileURL: URL?
    @State private var selectedFileName: String?
    @State private var unzipPassword = ""
    @State private var destination: String
    @State private var showFileImporter = false
    @State private var showFolderPicker = false
    @State private var isSubmitting = false

    @Environment(\.lsPalette) private var palette

    init(
        store: MobileDownloadsStore,
        prefilledURI: String?,
        initialSourceKind: SourceKind = .link,
        onCreated: @escaping () -> Void
    ) {
        self.store = store
        self.prefilledURI = prefilledURI
        self.onCreated = onCreated
        _sourceKind = State(initialValue: initialSourceKind)
        _destination = State(initialValue: store.defaultDestination)
    }

    private var canSubmit: Bool {
        guard !isSubmitting else { return false }
        switch sourceKind {
        case .link:
            return !linkText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        case .taskFile:
            return selectedFileURL != nil
        }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                Picker("", selection: $sourceKind) {
                    Text(L10n.string("ios.downloads.create.mode.link")).tag(SourceKind.link)
                    Text(L10n.string("ios.downloads.create.mode.file")).tag(SourceKind.taskFile)
                }
                .pickerStyle(.segmented)

                if sourceKind == .link {
                    linkSourceSection
                } else {
                    fileSourceSection
                }

                LSFormSection(title: L10n.string("ios.downloads.create.destination.section")) {
                    Button {
                        showFolderPicker = true
                    } label: {
                        LSValueRow(
                            systemImage: "folder",
                            label: L10n.string("ios.downloads.create.destination.label"),
                            value: MobileDownloadPathHelper.displayPath(destination)
                        )
                    }
                    .buttonStyle(.plain)
                }

                Button {
                    Task { await submit() }
                } label: {
                    if isSubmitting {
                        ProgressView().tint(.white)
                    } else {
                        Text(L10n.string("ios.downloads.create.submit"))
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!canSubmit)
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.downloads.create.title"))
        .navigationBarTitleDisplayMode(.inline)
        .onAppear {
            if let prefilledURI, !prefilledURI.isEmpty, linkText.isEmpty {
                linkText = prefilledURI
            }
            if linkText.isEmpty {
                detectedClipboardLink = MobileDownloadLinkDetector.detectDownloadLink(in: UIPasteboard.general.string)
            }
        }
        .fileImporter(
            isPresented: $showFileImporter,
            allowedContentTypes: [
                UTType(filenameExtension: "torrent") ?? .data,
                UTType(filenameExtension: "nzb") ?? .xml,
                .plainText,
                .data
            ]
        ) { result in
            switch result {
            case .success(let url):
                selectedFileURL = url
                selectedFileName = url.lastPathComponent
            case .failure:
                store.context.toasts.show(L10n.string("ios.downloads.create.file.read-failed"), kind: .error)
            }
        }
        .navigationDestination(isPresented: $showFolderPicker) {
            MobileDownloadFolderPickerView(context: store.context, initialDestination: destination) { chosen in
                destination = chosen
                showFolderPicker = false
            }
        }
    }

    @ViewBuilder
    private var linkSourceSection: some View {
        if let clipboard = detectedClipboardLink, clipboard != linkText {
            Button {
                linkText = clipboard
                detectedClipboardLink = nil
            } label: {
                HStack(spacing: 12) {
                    Image(systemName: "doc.on.clipboard")
                        .font(.system(size: 18, weight: .semibold))
                        .foregroundStyle(palette.accent)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(L10n.string("ios.downloads.create.clipboard.title"))
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(.primary)
                        Text(clipboard)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                    Spacer()
                    Text(L10n.string("ios.downloads.create.clipboard.fill"))
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.accent)
                }
                .padding(14)
                .lsCard()
            }
            .buttonStyle(.plain)
        }

        LSFormSection(
            title: L10n.string("ios.downloads.create.link.section"),
            footer: L10n.string("ios.downloads.create.link.footer")
        ) {
            LSTextFieldRow(
                systemImage: "link",
                label: L10n.string("ios.downloads.create.link.label"),
                text: $linkText,
                placeholder: L10n.string("ios.downloads.create.link.placeholder")
            )
            Button {
                if let text = UIPasteboard.general.string?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty {
                    linkText = text
                } else {
                    store.context.toasts.show(L10n.string("ios.downloads.create.clipboard.empty"), kind: .info)
                }
            } label: {
                LSValueRow(
                    systemImage: "doc.on.clipboard",
                    label: L10n.string("ios.downloads.create.paste"),
                    tint: palette.accent,
                    showsChevron: false
                )
            }
            .buttonStyle(.plain)
        }
    }

    private var fileSourceSection: some View {
        LSFormSection(
            title: L10n.string("ios.downloads.create.file.section"),
            footer: L10n.string("ios.downloads.create.file.footer")
        ) {
            Button {
                showFileImporter = true
            } label: {
                LSValueRow(
                    systemImage: "doc.badge.plus",
                    label: L10n.string("ios.downloads.create.file.choose"),
                    value: selectedFileName ?? L10n.string("ios.downloads.create.file.none")
                )
            }
            .buttonStyle(.plain)

            LSTextFieldRow(
                systemImage: "lock",
                label: L10n.string("ios.downloads.create.unzip-password"),
                text: $unzipPassword,
                placeholder: L10n.string("ios.downloads.create.optional"),
                kind: .secure
            )
        }
    }

    private func submit() async {
        isSubmitting = true
        defer { isSubmitting = false }
        let dest = destination.isEmpty ? nil : destination
        let succeeded: Bool
        switch sourceKind {
        case .link:
            succeeded = await store.createTask(uri: linkText, destination: dest)
        case .taskFile:
            guard let url = selectedFileURL else { return }
            let accessed = url.startAccessingSecurityScopedResource()
            defer { if accessed { url.stopAccessingSecurityScopedResource() } }
            succeeded = await store.createTask(fileURL: url, destination: dest, unzipPassword: unzipPassword)
        }
        if succeeded {
            onCreated()
        }
    }
}

// MARK: - 可视化 NAS 目录选择器

struct MobileDownloadFolderPickerView: View {
    let context: MobileWorkspaceContext
    let initialDestination: String
    let onSelect: (String) -> Void

    @State private var currentPath = "/"
    @State private var folders: [FileItem] = []
    @State private var isLoading = false
    @State private var inlineError: String?

    @Environment(\.lsPalette) private var palette

    private var normalizedCurrentDestination: String {
        MobileDownloadPathHelper.normalizeDestination(fromFileStationPath: currentPath)
    }

    private var canConfirm: Bool {
        MobileDownloadPathHelper.isValidDestination(normalizedCurrentDestination)
    }

    var body: some View {
        VStack(spacing: 0) {
            if currentPath != "/" {
                HStack(spacing: 8) {
                    Button {
                        let parent = (currentPath as NSString).deletingLastPathComponent
                        Task { await load(path: parent.isEmpty ? "/" : parent) }
                    } label: {
                        Label(L10n.string("ios.downloads.folder.up"), systemImage: "chevron.left")
                            .font(.subheadline.weight(.medium))
                            .foregroundStyle(palette.accent)
                    }
                    .buttonStyle(.plain)
                    Spacer()
                    Text(normalizedCurrentDestination)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.head)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .background(palette.surface)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(palette.separator).frame(height: 1)
                }
            }

            if isLoading {
                VStack(spacing: 10) {
                    ProgressView()
                    Text(L10n.string("ios.downloads.folder.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let inlineError {
                LSEmptyState(
                    systemImage: "folder.badge.questionmark",
                    title: L10n.string("ios.downloads.folder.error.title"),
                    message: inlineError
                ) {
                    Button(L10n.string("ios.downloads.action.retry")) {
                        Task { await load(path: currentPath) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if folders.isEmpty {
                LSEmptyState(
                    systemImage: "folder",
                    title: L10n.string("ios.downloads.folder.empty.title"),
                    message: L10n.string("ios.downloads.folder.empty.message")
                )
            } else {
                ScrollView {
                    LSFormSection {
                        ForEach(folders) { folder in
                            Button {
                                Task { await load(path: folder.path) }
                            } label: {
                                LSValueRow(systemImage: "folder.fill", label: folder.name, tint: palette.accent)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }

            VStack(spacing: 8) {
                Button {
                    onSelect(normalizedCurrentDestination)
                } label: {
                    Text(L10n.string("ios.downloads.folder.choose-current"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!canConfirm)
            }
            .padding(LSMetrics.pagePadding)
            .background(palette.surface)
            .overlay(alignment: .top) {
                Rectangle().fill(palette.separator).frame(height: 1)
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.downloads.folder.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            let start = initialDestination.isEmpty ? "/" : "/" + MobileDownloadPathHelper.normalizeDestination(fromFileStationPath: initialDestination)
            await load(path: start)
        }
    }

    private func load(path: String) async {
        isLoading = true
        inlineError = nil
        do {
            let page: FilePage
            if path == "/" {
                page = try await context.files.listShares(offset: 0, limit: 200)
            } else {
                page = try await context.files.listFolder(path: path, offset: 0, limit: 500)
            }
            currentPath = path
            folders = page.items.filter { $0.kind == .directory }
        } catch {
            if path != "/" {
                await load(path: "/")
                return
            }
            inlineError = MobileDownloadFormat.userErrorMessage(error, fallbackKey: "ios.downloads.folder.error.load")
        }
        isLoading = false
    }
}

// MARK: - 下载设置全屏子页

struct MobileDownloadSettingsView: View {
    let store: MobileDownloadsStore

    @State private var draft = DownloadStationSettings()
    @State private var btDownloadText = "0"
    @State private var btUploadText = "0"
    @State private var httpDownloadText = "0"
    @State private var ftpDownloadText = "0"
    @State private var nzbDownloadText = "0"
    @State private var emuleDownloadText = "0"
    @State private var emuleUploadText = "0"
    @State private var showFolderPicker = false
    @State private var hasLoadedDraft = false

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Group {
            if store.isLoadingSettings && !hasLoadedDraft {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.downloads.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.settingsError, !hasLoadedDraft {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.downloads.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.downloads.action.retry")) {
                        Task { await load() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else {
                ScrollView {
                    VStack(spacing: 18) {
                        LSFormSection(title: L10n.string("ios.downloads.settings.general")) {
                            Button {
                                showFolderPicker = true
                            } label: {
                                LSValueRow(
                                    systemImage: "folder",
                                    label: L10n.string("ios.downloads.settings.default-destination"),
                                    value: MobileDownloadPathHelper.displayPath(draft.defaultDestination)
                                )
                            }
                            .buttonStyle(.plain)

                            LSToggleRow(
                                systemImage: "archivebox",
                                label: L10n.string("ios.downloads.settings.auto-extract"),
                                isOn: $draft.isAutoExtractEnabled
                            )
                            LSToggleRow(
                                systemImage: "network",
                                label: L10n.string("ios.downloads.settings.emule"),
                                isOn: $draft.isEMuleEnabled
                            )
                        }

                        LSFormSection(
                            title: L10n.string("ios.downloads.settings.limits"),
                            footer: L10n.string("ios.downloads.settings.limits.footer")
                        ) {
                            LSTextFieldRow(
                                systemImage: "arrow.down",
                                label: L10n.string("ios.downloads.settings.bt-down"),
                                text: $btDownloadText,
                                placeholder: "0",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "arrow.up",
                                label: L10n.string("ios.downloads.settings.bt-up"),
                                text: $btUploadText,
                                placeholder: "0",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "globe",
                                label: L10n.string("ios.downloads.settings.http-down"),
                                text: $httpDownloadText,
                                placeholder: "0",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "externaldrive.connected.to.line.below",
                                label: L10n.string("ios.downloads.settings.ftp-down"),
                                text: $ftpDownloadText,
                                placeholder: "0",
                                kind: .number
                            )
                            LSTextFieldRow(
                                systemImage: "doc.zipper",
                                label: L10n.string("ios.downloads.settings.nzb-down"),
                                text: $nzbDownloadText,
                                placeholder: "0",
                                kind: .number
                            )
                            if draft.isEMuleEnabled {
                                LSTextFieldRow(
                                    systemImage: "arrow.down.circle",
                                    label: L10n.string("ios.downloads.settings.emule-down"),
                                    text: $emuleDownloadText,
                                    placeholder: "0",
                                    kind: .number
                                )
                                LSTextFieldRow(
                                    systemImage: "arrow.up.circle",
                                    label: L10n.string("ios.downloads.settings.emule-up"),
                                    text: $emuleUploadText,
                                    placeholder: "0",
                                    kind: .number
                                )
                            }
                        }

                        LSFormSection(title: L10n.string("ios.downloads.settings.schedule")) {
                            LSToggleRow(
                                systemImage: "clock",
                                label: L10n.string("ios.downloads.settings.schedule.enabled"),
                                isOn: $draft.isScheduleEnabled
                            )
                            if draft.isEMuleEnabled {
                                LSToggleRow(
                                    systemImage: "clock.badge.checkmark",
                                    label: L10n.string("ios.downloads.settings.schedule.emule"),
                                    isOn: $draft.isEMuleScheduleEnabled
                                )
                            }
                        }

                        Button {
                            Task { await save() }
                        } label: {
                            if store.isSavingSettings {
                                ProgressView().tint(.white)
                            } else {
                                Text(L10n.string("ios.downloads.settings.save"))
                            }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(store.isSavingSettings)
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.downloads.settings.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            await load()
        }
        .navigationDestination(isPresented: $showFolderPicker) {
            MobileDownloadFolderPickerView(context: store.context, initialDestination: draft.defaultDestination) { chosen in
                draft.defaultDestination = chosen
                showFolderPicker = false
            }
        }
    }

    private func load() async {
        await store.loadSettings()
        if let loaded = store.settings {
            draft = loaded
            btDownloadText = String(loaded.btDownloadLimit)
            btUploadText = String(loaded.btUploadLimit)
            httpDownloadText = String(loaded.httpDownloadLimit)
            ftpDownloadText = String(loaded.ftpDownloadLimit)
            nzbDownloadText = String(loaded.nzbDownloadLimit)
            emuleDownloadText = String(loaded.emuleDownloadLimit)
            emuleUploadText = String(loaded.emuleUploadLimit)
            hasLoadedDraft = true
        }
    }

    private func save() async {
        var next = draft
        next.btDownloadLimit = Int(btDownloadText) ?? 0
        next.btUploadLimit = Int(btUploadText) ?? 0
        next.httpDownloadLimit = Int(httpDownloadText) ?? 0
        next.ftpDownloadLimit = Int(ftpDownloadText) ?? 0
        next.nzbDownloadLimit = Int(nzbDownloadText) ?? 0
        next.emuleDownloadLimit = Int(emuleDownloadText) ?? 0
        next.emuleUploadLimit = Int(emuleUploadText) ?? 0
        if await store.saveSettings(next) {
            dismiss()
        }
    }
}

// MARK: - RSS 视图

struct MobileDownloadRSSView: View {
    let store: MobileDownloadsStore
    let onCreateFromURI: (String) -> Void

    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.isLoadingRSS && store.rssSites.isEmpty {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.downloads.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if !store.supportsRSS {
                LSEmptyState(
                    systemImage: "dot.radiowaves.up.forward",
                    title: L10n.string("ios.downloads.rss.unavailable.title"),
                    message: L10n.string("ios.downloads.rss.unavailable.message")
                )
            } else if let error = store.rssError, store.rssSites.isEmpty {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.downloads.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.downloads.action.retry")) {
                        Task { await store.loadRSSSites(force: true) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if store.rssSites.isEmpty {
                LSEmptyState(
                    systemImage: "dot.radiowaves.up.forward",
                    title: L10n.string("ios.downloads.rss.empty.title"),
                    message: L10n.string("ios.downloads.rss.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 14) {
                        sitesStrip
                        feedsList
                    }
                    .padding(.vertical, 12)
                }
                .refreshable {
                    await store.loadRSSSites(force: true, showFullLoader: false)
                }
            }
        }
    }

    private var sitesStrip: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 10) {
                ForEach(store.rssSites) { site in
                    let selected = store.selectedRSSSiteID == site.id
                    let refreshing = store.refreshingRSSSiteIDs.contains(site.id) || site.isUpdating
                    HStack(spacing: 8) {
                        Button {
                            Task { await store.selectRSSSite(site) }
                        } label: {
                            Text(site.title)
                                .font(.subheadline.weight(selected ? .semibold : .regular))
                                .foregroundStyle(selected ? palette.accent : .primary)
                                .lineLimit(1)
                        }
                        .buttonStyle(.plain)

                        Button {
                            Task { await store.refreshRSSSite(site) }
                        } label: {
                            if refreshing {
                                ProgressView().controlSize(.mini)
                            } else {
                                Image(systemName: "arrow.clockwise")
                                    .font(.caption.weight(.semibold))
                                    .foregroundStyle(.secondary)
                            }
                        }
                        .buttonStyle(.plain)
                        .disabled(refreshing)
                        .accessibilityLabel(L10n.string("ios.downloads.rss.refresh-site"))
                    }
                    .padding(.horizontal, 14)
                    .padding(.vertical, 9)
                    .lsCard(radius: 18)
                    .overlay(
                        RoundedRectangle(cornerRadius: 18, style: .continuous)
                            .strokeBorder(selected ? palette.accent : .clear, lineWidth: 1.5)
                    )
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
        }
    }

    @ViewBuilder
    private var feedsList: some View {
        if store.isLoadingRSSFeeds && store.rssFeeds.isEmpty {
            ProgressView()
                .padding(.top, 40)
        } else if store.rssFeeds.isEmpty {
            LSEmptyState(
                systemImage: "newspaper",
                title: L10n.string("ios.downloads.rss.feeds-empty.title"),
                message: L10n.string("ios.downloads.rss.feeds-empty.message")
            )
            .padding(.top, 24)
        } else {
            LazyVStack(spacing: 10) {
                ForEach(store.rssFeeds) { feed in
                    HStack(spacing: 12) {
                        VStack(alignment: .leading, spacing: 4) {
                            Text(feed.title)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(2)
                            Text(MobileDownloadFormat.byteCount(feed.sizeBytes))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .monospacedDigit()
                        }
                        Spacer(minLength: 8)
                        Button {
                            onCreateFromURI(feed.downloadURI)
                        } label: {
                            Image(systemName: "arrow.down.circle.fill")
                                .font(.system(size: 24))
                                .foregroundStyle(palette.accent)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ios.downloads.action.download-item"))
                    }
                    .padding(14)
                    .lsCard()
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
        }
    }
}

// MARK: - BT 搜索视图

struct MobileDownloadBTSearchView: View {
    @Bindable var store: MobileDownloadsStore
    let onCreateFromURI: (String) -> Void

    @State private var showSortPopover = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            searchHeader
            resultsArea
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private var searchHeader: some View {
        VStack(spacing: 10) {
            HStack(spacing: 10) {
                HStack(spacing: 8) {
                    Image(systemName: "magnifyingglass")
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                    TextField(L10n.string("ios.downloads.bt.search.placeholder"), text: $store.btQuery)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .submitLabel(.search)
                        .onSubmit {
                            Task { await store.performBTSearch() }
                        }
                    if !store.btQuery.isEmpty {
                        Button {
                            store.btQuery = ""
                        } label: {
                            Image(systemName: "xmark.circle.fill")
                                .foregroundStyle(.tertiary)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 12)
                .frame(height: 42)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))

                Button {
                    Task { await store.performBTSearch() }
                } label: {
                    Text(L10n.string("ios.downloads.bt.search.button"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 14)
                        .frame(height: 42)
                        .background(palette.accent, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(store.isSearchingBT)
            }

            HStack {
                Text(L10n.string("ios.downloads.bt.results.count", store.btResults.count))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                Button {
                    showSortPopover = true
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "arrow.up.arrow.down")
                            .font(.caption2)
                        Text(L10n.string(sortKey(store.btSort)))
                            .font(.caption.weight(.medium))
                    }
                    .foregroundStyle(palette.accent)
                }
                .buttonStyle(.plain)
                .lsPopover(isPresented: $showSortPopover, arrowEdge: .top) {
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach([DownloadBTSearchSort.seeds, .size, .date, .title], id: \.self) { sort in
                            LSMenuRow(
                                title: L10n.string(sortKey(sort)),
                                systemImage: "arrow.up.arrow.down",
                                isSelected: store.btSort == sort
                            ) {
                                store.btSort = sort
                                showSortPopover = false
                                if !store.btQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                                    Task { await store.performBTSearch() }
                                }
                            }
                        }
                    }
                }
            }
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.vertical, 10)
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    @ViewBuilder
    private var resultsArea: some View {
        if store.isSearchingBT || store.isLoadingBTCatalog {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string("ios.downloads.bt.searching"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.btError, store.btResults.isEmpty {
            LSEmptyState(
                systemImage: "magnifyingglass",
                title: L10n.string("ios.downloads.bt.error.title"),
                message: error
            )
        } else if store.btResults.isEmpty {
            LSEmptyState(
                systemImage: "magnifyingglass",
                title: L10n.string("ios.downloads.bt.empty.title"),
                message: L10n.string("ios.downloads.bt.empty.message")
            )
        } else {
            ScrollView {
                LazyVStack(spacing: 10) {
                    ForEach(store.btResults) { item in
                        HStack(spacing: 12) {
                            VStack(alignment: .leading, spacing: 5) {
                                Text(item.title)
                                    .font(.subheadline.weight(.semibold))
                                    .foregroundStyle(.primary)
                                    .lineLimit(2)
                                HStack(spacing: 10) {
                                    Text(MobileDownloadFormat.byteCount(item.sizeBytes))
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                        .monospacedDigit()
                                    if let seeds = item.seeds {
                                        Text(L10n.string("ios.downloads.bt.seeds", seeds))
                                            .font(.caption)
                                            .foregroundStyle(palette.success)
                                            .monospacedDigit()
                                    }
                                    if let provider = item.provider, !provider.isEmpty {
                                        Text(provider)
                                            .font(.caption)
                                            .foregroundStyle(.secondary)
                                            .lineLimit(1)
                                    }
                                }
                            }
                            Spacer(minLength: 8)
                            Button {
                                onCreateFromURI(item.downloadURI)
                            } label: {
                                Image(systemName: "arrow.down.circle.fill")
                                    .font(.system(size: 24))
                                    .foregroundStyle(palette.accent)
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.downloads.action.download-item"))
                        }
                        .padding(14)
                        .lsCard()
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
        }
    }

    private func sortKey(_ sort: DownloadBTSearchSort) -> String {
        switch sort {
        case .seeds: "ios.downloads.bt.sort.seeds"
        case .size: "ios.downloads.bt.sort.size"
        case .date: "ios.downloads.bt.sort.date"
        case .title: "ios.downloads.bt.sort.title"
        default: "ios.downloads.bt.sort.seeds"
        }
    }
}
