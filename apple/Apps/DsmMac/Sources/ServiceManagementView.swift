import AppKit
import DsmCore
import DsmVirtualMachineConsoleFeature
import SwiftUI
import UniformTypeIdentifiers
import WebKit
import DsmLocalization

extension ContainerManagerPane {
    var title: String {
        switch self {
        case .overview: L10n.string("ui.a33db573055626c5")
        case .containers: L10n.string("ui.6d23f04b26967d64")
        case .images: L10n.string("ui.ceb4432ba2356217")
        case .networks: L10n.string("ui.97b31b5d63f57e51")
        case .projects: L10n.string("ui.79f326be4409d51f")
        case .events: L10n.string("ui.f98dfe0b4d543087")
        }
    }

    var icon: String {
        switch self {
        case .overview: "square.grid.2x2"
        case .containers: "shippingbox"
        case .images: "square.stack.3d.up"
        case .networks: "network"
        case .projects: "folder"
        case .events: "clock.arrow.circlepath"
        }
    }
}

extension VirtualMachineManagerPane {
    var title: String {
        switch self {
        case .machines: L10n.string("ui.f3fb4b3a41570007")
        case .hosts: L10n.string("ui.e87d9f23a3f5a830")
        case .storages: L10n.string("ui.a3434acddb75d8fb")
        case .networks: L10n.string("ui.97b31b5d63f57e51")
        case .images: L10n.string("ui.ceb4432ba2356217")
        case .protection: L10n.string("ui.0f810a7901cf0422")
        case .events: L10n.string("ui.7dbac1c20f237bd4")
        }
    }

    var icon: String {
        switch self {
        case .machines: "desktopcomputer"
        case .hosts: "server.rack"
        case .storages: "internaldrive"
        case .networks: "network"
        case .images: "square.stack.3d.up"
        case .protection: "shield.checkered"
        case .events: "doc.text.magnifyingglass"
        }
    }
}

struct ServiceManagementView: View {
    let module: ServiceManagementModel.Module
    @Bindable var model: ServiceManagementModel
    let containerPane: ContainerManagerPane
    let virtualMachinePane: VirtualMachineManagerPane
    let onSelectContainerPane: @MainActor @Sendable (ContainerManagerPane) -> Void
    let onSelectVirtualMachinePane: @MainActor @Sendable (VirtualMachineManagerPane) -> Void

    init(
        module: ServiceManagementModel.Module,
        model: ServiceManagementModel,
        containerPane: ContainerManagerPane = .overview,
        virtualMachinePane: VirtualMachineManagerPane = .machines,
        onSelectContainerPane: @escaping @MainActor @Sendable (ContainerManagerPane) -> Void = { _ in },
        onSelectVirtualMachinePane: @escaping @MainActor @Sendable (VirtualMachineManagerPane) -> Void = { _ in }
    ) {
        self.module = module
        self.model = model
        self.containerPane = containerPane
        self.virtualMachinePane = virtualMachinePane
        self.onSelectContainerPane = onSelectContainerPane
        self.onSelectVirtualMachinePane = onSelectVirtualMachinePane
    }

    var body: some View {
        Group {
            switch module {
            case .downloads:
                DownloadStationView(model: model)
            case .containers:
                ContainerManagerView(model: model, pane: containerPane, onSelectPane: onSelectContainerPane)
            case .virtualMachines:
                VirtualMachineManagerView(model: model, pane: virtualMachinePane, onSelectPane: onSelectVirtualMachinePane)
            }
        }
        .macOperationOverlay {
            if let message = model.message {
                MacOperationFeedback(message: message, isError: model.messageIsError, autoDismiss: !model.messageIsError,
                    onDismiss: { model.message = nil })
            }
        }
        .macThemedScrollContent(selection: [model.downloadSelection, model.containerSelection, model.imageSelection,
            model.networkSelection, model.virtualMachineSelection, model.virtualMachineNetworkSelection, model.virtualMachineImageSelection])
        .task(id: module) {
            await model.activate(module)
        }

    }
}

private struct ServiceHeader: View {
    let title: String
    let subtitle: String
    let isLoading: Bool
    let refresh: () -> Void

    var body: some View {
        MacPageHeader(title: title, subtitle: subtitle) {
            if isLoading {
                ProgressView().controlSize(.small).accessibilityLabel(L10n.string("ui.30fa385526238641"))
            }
            Button(action: refresh) {
                Label(L10n.string("ui.aee88743413144a2"), systemImage: "arrow.clockwise")
            }
            .disabled(isLoading)
            .keyboardShortcut("r", modifiers: .command)
            .buttonStyle(MacToolbarButtonStyle())
        }
    }
}

private struct EmptyServiceState: View {
    let title: String
    let message: String
    let icon: String

    var body: some View {
        ContentUnavailableView(title, systemImage: icon, description: Text(message))
            .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

enum MacDownloadFilter: String, CaseIterable, Identifiable {
    case all, active, downloading, seeding, finished, paused, waiting, error
    var id: Self { self }
    var title: String {
        switch self {
        case .all: L10n.string("download.workspace.filter.all")
        case .active: L10n.string("download.workspace.filter.active")
        case .downloading: L10n.string("download.workspace.filter.downloading")
        case .seeding: L10n.string("download.workspace.filter.seeding")
        case .finished: L10n.string("download.workspace.filter.finished")
        case .paused: L10n.string("download.workspace.filter.paused")
        case .waiting: L10n.string("download.workspace.filter.waiting")
        case .error: L10n.string("download.workspace.filter.error")
        }
    }
    var icon: String {
        switch self {
        case .all: "tray.full"
        case .active: "arrow.triangle.2.circlepath"
        case .downloading: "arrow.down.circle"
        case .seeding: "arrow.up.circle"
        case .finished: "checkmark.circle"
        case .paused: "pause.circle"
        case .waiting: "clock"
        case .error: "exclamationmark.triangle"
        }
    }
    func contains(_ task: DownloadStationTask) -> Bool {
        let status = task.status.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch self {
        case .all: return true
        case .active: return ["downloading", "uploading", "seeding", "waiting", "checking", "hash_checking", "filehosting_waiting", "extracting"].contains(status)
        case .downloading: return status == "downloading"
        case .seeding: return ["seeding", "uploading"].contains(status)
        case .finished: return ["finished", "completed"].contains(status)
        case .paused: return ["paused", "stopped"].contains(status)
        case .waiting: return ["waiting", "filehosting_waiting"].contains(status)
        case .error: return ["error", "failed"].contains(status)
        }
    }
}

struct MacDownloadRow: Identifiable {
    let task: DownloadStationTask
    var id: String { task.id }
    var title: String { task.title }
    var status: String {
        switch task.status.lowercased() {
        case "checking", "hash_checking": L10n.string("download.workspace.checking")
        case "extracting": L10n.string("download.workspace.extracting")
        case "filehosting_waiting": L10n.string("download.workspace.filter.waiting")
        case "waiting": MacDownloadFilter.waiting.title
        case "downloading": MacDownloadFilter.downloading.title
        case "uploading", "seeding": MacDownloadFilter.seeding.title
        case "finished", "completed": MacDownloadFilter.finished.title
        case "paused", "stopped": MacDownloadFilter.paused.title
        case "error", "failed": MacDownloadFilter.error.title
        default: L10n.string("ui.ec0d9bdb00a4a8f6")
        }
    }
    var progress: Double? {
        if MacDownloadFilter.finished.contains(task) { return 1 }
        return task.progress
    }
    var progressSort: Double { progress ?? -1 }
    var sizeSort: Int64 { task.sizeBytes ?? -1 }
    var downloadSort: Int64 { task.downloadBytesPerSecond ?? -1 }
    var uploadSort: Int64 { task.uploadBytesPerSecond ?? -1 }
    var remainingSeconds: Double? {
        guard task.status.lowercased() == "downloading", let size = task.sizeBytes,
              let done = task.downloadedBytes, let speed = task.downloadBytesPerSecond,
              size > done, done >= 0, speed > 0 else { return nil }
        return Double(size - done) / Double(speed)
    }
    var remainingSort: Double { remainingSeconds ?? .greatestFiniteMagnitude }
    var ratio: Double? {
        guard let uploaded = task.uploadedBytes, let downloaded = task.downloadedBytes,
              downloaded > 0, uploaded >= 0 else { return nil }
        return Double(uploaded) / Double(downloaded)
    }
    var color: Color {
        if MacDownloadFilter.finished.contains(task) { return .green }
        if MacDownloadFilter.error.contains(task) { return .red }
        if MacDownloadFilter.paused.contains(task) { return .orange }
        return .accentColor
    }
    var icon: String {
        if MacDownloadFilter.finished.contains(task) { return "checkmark.circle.fill" }
        if MacDownloadFilter.error.contains(task) { return "exclamationmark.triangle.fill" }
        if MacDownloadFilter.paused.contains(task) { return "pause.circle.fill" }
        if MacDownloadFilter.seeding.contains(task) { return "arrow.up.circle.fill" }
        return "arrow.down.circle.fill"
    }
    static func visibleTasks(_ tasks: [DownloadStationTask], filter: MacDownloadFilter, query: String) -> [DownloadStationTask] {
        let query = query.trimmingCharacters(in: .whitespacesAndNewlines)
        return tasks.filter { filter.contains($0) && (query.isEmpty || $0.title.localizedStandardContains(query)) }
    }
}

private struct DownloadStationView: View {
    @Environment(\.scenePhase) private var scenePhase
    @Bindable var model: ServiceManagementModel
    @State private var filter: MacDownloadFilter = .all
    @State private var query = ""
    @State private var sortOrder = [KeyPathComparator(\MacDownloadRow.title)]
    @State private var showsCreate = false
    @State private var showsSettings = false
    @State private var showsSearch = false
    @State private var showsDetails = false
    @State private var activeDownloadSheet: DownloadStationActiveSheet?
    @State private var deleteChoice: DeleteChoice?
    @State private var confirmedDeleteIDs: Set<String> = []
    @State private var showsFinishSeedingConfirmation = false
    @State private var confirmedFinishSeedingIDs: Set<String> = []

    private enum DeleteChoice {
        case taskOnly
        case finishIncomplete
    }

    private var tasks: [DownloadStationTask] {
        MacDownloadRow.visibleTasks(model.downloads?.tasks ?? [], filter: filter, query: query)
    }
    private var rows: [MacDownloadRow] { tasks.map { MacDownloadRow(task: $0) }.sorted(using: sortOrder) }
    private var selectedTask: DownloadStationTask? {
        guard model.downloadSelection.count == 1 else { return nil }
        return tasks.first { model.downloadSelection.contains($0.id) }
    }
    private var hasSelectedTasks: Bool {
        tasks.contains { model.downloadSelection.contains($0.id) }
    }
    private var isShowingDetails: Bool { showsDetails && hasSelectedTasks }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ServiceHeader(
                title: L10n.string("ui.5248507df52ff455"),
                subtitle: speedSummary,
                isLoading: model.isLoading
            ) { Task { await model.activate(.downloads, force: true) } }

            HStack(spacing: 12) {
                HStack {
                    Button {
                        Task { await model.controlDownloads(.resume) }
                    } label: {
                        Label(L10n.string("ui.7c9691192f1b7340"), systemImage: "play.fill")
                    }
                    .disabled(!model.canControlDownloads(.resume))
                    .labelStyle(.iconOnly)
                    .help(L10n.string("ui.7c9691192f1b7340"))
                    Button {
                        Task { await model.controlDownloads(.pause) }
                    } label: {
                        Label(L10n.string("ui.8d12fc0d4eb26021"), systemImage: "pause.fill")
                    }
                    .disabled(!model.canControlDownloads(.pause))
                    .labelStyle(.iconOnly)
                    .help(L10n.string("ui.8d12fc0d4eb26021"))
                    if model.supportsDownloadFinishSeeding {
                        Button {
                            prepareFinishSeeding()
                        } label: {
                            Label(L10n.string("download-task.finish-seeding.action"), systemImage: "checkmark.circle")
                        }
                        .disabled(!model.canControlDownloads(.finish))
                        .labelStyle(.iconOnly)
                        .help(L10n.string("download-task.finish-seeding.action"))
                    }
                    Menu {
                        Button(L10n.string("ui.3a72267129185266"), role: .destructive) {
                            prepareDeletion(.taskOnly)
                        }
                        Button(L10n.string("ui.810ad53a1c16de5d"), role: .destructive) {
                            prepareDeletion(.finishIncomplete)
                        }
                    } label: {
                        Label(L10n.string("ui.6135d4159e892541"), systemImage: "trash")
                    }
                    .disabled(model.downloadSelection.isEmpty || model.isPerformingAction)
                    .labelStyle(.iconOnly)
                    Button {
                        showsSettings = true
                    } label: {
                        Label(L10n.string("ui.df3d58c7d84b85f2"), systemImage: "gearshape")
                    }
                    .disabled(model.isPerformingAction)
                    .labelStyle(.iconOnly)
                    .help(L10n.string("ui.df3d58c7d84b85f2"))
                    Button {
                        activeDownloadSheet = .advancedSettings
                    } label: {
                        Label(L10n.string("downloads.action.advanced_settings"), systemImage: "slider.horizontal.3")
                    }
                    .disabled(model.isPerformingAction)
                    .help(L10n.string("downloads.action.advanced_settings"))
                    Button {
                        activeDownloadSheet = .rssManager
                    } label: {
                        Label(L10n.string("downloads.action.rss"), systemImage: "dot.radiowaves.up.forward")
                    }
                    .disabled(model.isPerformingAction)
                    Menu {
                        Button(L10n.string("downloads.action.resume_all")) { Task { await model.resumeAllDownloads() } }
                        Button(L10n.string("downloads.action.pause_all")) { Task { await model.pauseAllDownloads() } }
                        Divider()
                        Button(L10n.string("downloads.action.clear_completed")) { Task { await model.clearCompletedDownloads() } }
                        Divider()
                        Button(L10n.string("downloads.action.batch_urls")) { activeDownloadSheet = .batchURLs }
                    } label: {
                        Label(L10n.string("chat.action.more"), systemImage: "ellipsis.circle")
                    }
                    .disabled(model.isPerformingAction)
                    .labelStyle(.iconOnly)
                    Button {
                        showsCreate = true
                    } label: {
                        Label(L10n.string("ui.52b312406b04b9a7"), systemImage: "plus")
                    }
                    .buttonStyle(MacToolbarButtonStyle(prominent: true))
                    .disabled(model.isPerformingAction)
                }
                .buttonStyle(MacToolbarButtonStyle())
                Spacer(minLength: 8)
                if model.downloads?.hasBTSearch == true {
                    Button { showsSearch = true } label: {
                        Label(L10n.string("download.workspace.bt-search"), systemImage: "globe")
                    }
                    .help(L10n.string("download.workspace.bt-search"))
                    .disabled(model.isPerformingAction)
                }
                TextField(L10n.string("download.workspace.search"), text: $query)
                    .textFieldStyle(.roundedBorder)
                    .frame(minWidth: 100, idealWidth: 170, maxWidth: 220)
                Toggle(isOn: Binding(get: { isShowingDetails }, set: { showsDetails = $0 })) {
                    Label(L10n.string("download.workspace.details"), systemImage: "rectangle.bottomthird.inset.filled")
                }
                .toggleStyle(.button)
                .labelStyle(.iconOnly)
                .help(L10n.string("download.workspace.details"))
                .disabled(!hasSelectedTasks)
            }
            .padding(.horizontal, 20)
            .padding(.vertical, 10)
            .background(MacGlassSurface(role: .toolbar))
            Divider()

            if model.downloadsLoadFailed {
                HStack {
                    Label(L10n.string("download.workspace.refresh-failed"), systemImage: "exclamationmark.triangle")
                    Spacer()
                    Button(L10n.string("ui.aee88743413144a2")) {
                        Task { await model.activate(.downloads, force: true) }
                    }.disabled(model.isLoading)
                }
                .font(.callout)
                .padding(12)
                Divider()
            }
            HSplitView {
                categorySidebar
                    .frame(minWidth: 135, idealWidth: 155, maxWidth: 200)
                Group {
                    if isShowingDetails {
                        VSplitView {
                            taskContent.frame(minHeight: 150)
                            taskDetails.frame(minHeight: 140, idealHeight: 195, maxHeight: 320)
                        }
                    } else {
                        taskContent
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Divider()
            HStack {
                Text(L10n.string("download.workspace.count", tasks.count, model.downloadSelection.count))
                Spacer()
                Text(speedSummary)
            }
            .font(.caption)
            .foregroundStyle(.secondary)
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
        }
        .fillsAvailableContentArea(alignment: .topLeading)
        .onChange(of: tasks.map(\.id)) { _, ids in
            model.downloadSelection.formIntersection(Set(ids))
        }
        .onChange(of: model.downloadSelection) { previous, current in
            if current.isEmpty {
                showsDetails = false
            } else if !current.isSubset(of: previous) {
                // 只在选入任务时展开；刷新移除失效选择不会重新打开已关闭的详情。
                showsDetails = true
            }
        }
        .task {
            while !Task.isCancelled {
                do { try await Task.sleep(for: .seconds(3)) } catch { return }
                if scenePhase == .active, deleteChoice == nil, !showsSettings, !showsCreate, !showsSearch {
                    await model.refreshDownloads()
                }
            }
        }
        .macSheet(isPresented: $showsSearch) {
            MacDownloadSearchSheet(model: model)
        }
        .macSheet(isPresented: $showsCreate) {
            CreateDownloadSheet(
                defaultDestination: model.downloads?.defaultDestination,
                loadFolders: { path in
                    try await model.loadDownloadDestinationFolders(in: path)
                },
                submitURL: { uri, destination in
                    let succeeded = await model.createDownload(uri: uri, destination: destination)
                    if succeeded { showsCreate = false }
                    return succeeded
                },
                submitFile: { fileURL, destination, unzipPassword in
                    let succeeded = await model.createDownload(
                        fileURL: fileURL,
                        destination: destination,
                        unzipPassword: unzipPassword
                    )
                    if succeeded { showsCreate = false }
                    return succeeded
                }
            )
        }
        .sheet(item: $activeDownloadSheet) { sheet in
            DownloadStationActiveSheetContent(model: model, sheet: sheet)
        }
        .macSheet(isPresented: $showsSettings) {
            DownloadSettingsSheet(
                loadFolders: { path in
                    try await model.loadDownloadDestinationFolders(in: path)
                },
                load: {
                    try await model.loadDownloadSettings()
                },
                save: { settings in
                    let succeeded = await model.saveDownloadSettings(settings)
                    if succeeded { showsSettings = false }
                    return succeeded
                }
            )
        }
        .confirmationDialog(
            deleteChoice == .finishIncomplete
                ? L10n.string("download-task.finish-incomplete.confirm-title")
                : L10n.string("ui.f0b382eeac27d246"),
            isPresented: Binding(
                get: { deleteChoice != nil },
                set: { if !$0 { deleteChoice = nil } }
            )
        ) {
            Button(
                deleteChoice == .finishIncomplete ? L10n.string("ui.631851c80f615dc3") : L10n.string("ui.3a72267129185266"),
                role: .destructive
            ) {
                let forceComplete = deleteChoice == .finishIncomplete
                deleteChoice = nil
                let ids = confirmedDeleteIDs
                Task { await model.deleteDownloads(forceComplete: forceComplete, confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { deleteChoice = nil }
        } message: {
            Text(
                deleteChoice == .finishIncomplete
                    ? L10n.string("ui.7ee4c98525fb52f7")
                    : L10n.string("ui.3719b045e8772446")
            )
        }
        .confirmationDialog(
            L10n.string("download-task.finish-seeding.confirm-title"),
            isPresented: $showsFinishSeedingConfirmation
        ) {
            Button(L10n.string("download-task.finish-seeding.confirm-action")) {
                let ids = confirmedFinishSeedingIDs
                confirmedFinishSeedingIDs = []
                showsFinishSeedingConfirmation = false
                Task { await model.controlDownloads(.finish, confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {
                confirmedFinishSeedingIDs = []
                showsFinishSeedingConfirmation = false
            }
        } message: {
            Text(L10n.string("download-task.finish-seeding.confirm-message"))
        }
    }

    private func prepareDeletion(_ choice: DeleteChoice) {
        confirmedDeleteIDs = model.downloadSelection
        deleteChoice = choice
    }

    private func prepareFinishSeeding() {
        let eligibleIDs = Set(model.downloadActionIDs(.finish))
        guard !eligibleIDs.isEmpty else { return }
        confirmedFinishSeedingIDs = eligibleIDs
        showsFinishSeedingConfirmation = true
    }

    private var categorySidebar: some View {
        List(selection: $filter) {
            ForEach(MacDownloadFilter.allCases) { category in
                HStack {
                    Label(category.title, systemImage: category.icon)
                    Spacer(minLength: 2)
                    Text((model.downloads?.tasks.filter { category.contains($0) }.count ?? 0)
                        .formatted(.number.locale(AppLanguageStore.shared.locale)))
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                }
                .tag(category)
            }
        }
        .listStyle(.sidebar)
        .accessibilityLabel(L10n.string("download.workspace.categories"))
    }

    @ViewBuilder private var taskContent: some View {
        if model.downloads == nil, model.isLoading {
            ProgressView(L10n.string("download.workspace.loading"))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if model.downloads == nil, model.downloadsLoadFailed {
            ContentUnavailableView(L10n.string("download.workspace.load-failed"), systemImage: "wifi.exclamationmark",
                description: Text(L10n.string("download.workspace.retry-hint")))
        } else if tasks.isEmpty {
            ContentUnavailableView {
                Label(L10n.string("download.workspace.empty"), systemImage: "tray")
            } description: {
                Text(L10n.string(filter == .all && query.isEmpty ? "download.workspace.empty-hint" : "download.workspace.filtered-hint"))
            } actions: {
                if filter == .all && query.isEmpty {
                    Button(L10n.string("ui.52b312406b04b9a7")) { showsCreate = true }
                } else {
                    Button(L10n.string("download.workspace.show-all")) { filter = .all; query = "" }
                }
            }
        } else {
            taskTable
        }
    }

    private var taskTable: some View {
        Table(rows, selection: $model.downloadSelection, sortOrder: $sortOrder) {
            TableColumn(L10n.string("download.workspace.name"), value: \.title) { row in
                Label { Text(row.title).lineLimit(1).help(row.title) } icon: {
                    Image(systemName: row.icon).foregroundStyle(row.color)
                }
            }.width(min: 180, ideal: 270)
            TableColumn(L10n.string("download.workspace.size"), value: \.sizeSort) { row in
                Text(MacDownloadFormat.bytes(row.task.sizeBytes)).monospacedDigit()
            }.width(min: 70, ideal: 85)
            TableColumn(L10n.string("download.workspace.progress"), value: \.progressSort) { row in
                VStack(alignment: .leading, spacing: 3) {
                    Text(row.status).font(.caption).foregroundStyle(row.color)
                    if let progress = row.progress {
                        HStack(spacing: 6) {
                            ProgressView(value: progress).tint(row.color)
                            Text(MacDownloadFormat.percent(progress)).font(.caption2).monospacedDigit()
                        }
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel(L10n.string("download.workspace.progress"))
                        .accessibilityValue(MacDownloadFormat.percent(progress))
                    }
                }.padding(.vertical, 3)
            }.width(min: 120, ideal: 155)
            TableColumn(L10n.string("download.workspace.download-speed"), value: \.downloadSort) { row in
                Text(MacDownloadFormat.speed(row.task.downloadBytesPerSecond)).monospacedDigit()
            }.width(min: 85, ideal: 100)
            TableColumn(L10n.string("download.workspace.upload-speed"), value: \.uploadSort) { row in
                Text(MacDownloadFormat.speed(row.task.uploadBytesPerSecond)).monospacedDigit()
            }.width(min: 85, ideal: 100)
            TableColumn(L10n.string("download.workspace.remaining"), value: \.remainingSort) { row in
                Text(MacDownloadFormat.remaining(row.remainingSeconds)).monospacedDigit()
            }.width(min: 75, ideal: 95)
        }
        .contextMenu(forSelectionType: String.self) { ids in
            if !ids.isEmpty {
                Button(L10n.string("ui.7c9691192f1b7340")) {
                    model.downloadSelection = ids
                    Task { await model.controlDownloads(.resume) }
                }
                .disabled(model.isPerformingAction || !tasks.contains { ids.contains($0.id) && ServiceManagementModel.supportsDownloadAction(.resume, task: $0) })
                Button(L10n.string("ui.8d12fc0d4eb26021")) {
                    model.downloadSelection = ids
                    Task { await model.controlDownloads(.pause) }
                }
                .disabled(model.isPerformingAction || !tasks.contains { ids.contains($0.id) && ServiceManagementModel.supportsDownloadAction(.pause, task: $0) })
                if model.supportsDownloadFinishSeeding {
                    Button(L10n.string("download-task.finish-seeding.action")) {
                        model.downloadSelection = ids
                        prepareFinishSeeding()
                    }
                    .disabled(model.isPerformingAction || !tasks.contains {
                        ids.contains($0.id) && ServiceManagementModel.supportsDownloadAction(
                            .finish,
                            task: $0,
                            supportsFinishSeeding: model.supportsDownloadFinishSeeding
                        )
                    })
                }
                Divider()
                Button(L10n.string("ui.3a72267129185266"), role: .destructive) {
                    model.downloadSelection = ids
                    prepareDeletion(.taskOnly)
                }.disabled(model.isPerformingAction)
            }
        } primaryAction: { ids in
            model.downloadSelection = ids
            showsDetails = true
        }
    }

    private var taskDetails: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string("download.workspace.details")).font(.headline)
                Spacer()
                Button {
                    showsDetails = false
                } label: {
                    Label(L10n.string("download.workspace.close-details"), systemImage: "xmark")
                }
                .labelStyle(.iconOnly)
                .buttonStyle(.borderless)
                .help(L10n.string("download.workspace.close-details"))
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
            Divider()
            ScrollView {
                if let task = selectedTask {
                    DownloadTaskRichDetailPanel(model: model, task: task) { editingTask in
                        activeDownloadSheet = .editDestination(task: editingTask)
                    }
                } else {
                    Text(L10n.string(model.downloadSelection.isEmpty ? "download.workspace.select-task" : "download.workspace.multiple-tasks"))
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity, minHeight: 120)
                }
            }
        }
    }

    private func detail(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).textSelection(.enabled)
        }.frame(maxWidth: .infinity, alignment: .leading)
    }

    private var speedSummary: String {
        guard let snapshot = model.downloads, snapshot.hasActivitySummary else {
            return L10n.string("download.workspace.speed-unavailable")
        }
        return L10n.string("ui.22779f62aa21a7ad", MacDownloadFormat.speed(snapshot.downloadBytesPerSecond), MacDownloadFormat.speed(snapshot.uploadBytesPerSecond))
    }
}

@MainActor
enum MacDownloadFormat {
    static var unknown: String { L10n.string("download.workspace.unknown") }
    static func bytes(_ value: Int64?) -> String {
        guard let value, value >= 0 else { return unknown }
        return value.formatted(.byteCount(style: .file, spellsOutZero: false).locale(AppLanguageStore.shared.locale))
    }
    static func speed(_ value: Int64?) -> String {
        guard let value, value >= 0 else { return L10n.string("download.speed.none") }
        return L10n.string("ui.3b14d1af77ab3e3e", bytes(value))
    }
    static func percent(_ value: Double) -> String {
        value.formatted(.percent.precision(.fractionLength(0)).locale(AppLanguageStore.shared.locale))
    }
    static func remaining(_ value: Double?) -> String {
        guard let value else { return L10n.string("download.remaining.none") }
        let formatter = DateComponentsFormatter()
        var calendar = Calendar.current
        calendar.locale = AppLanguageStore.shared.locale
        formatter.calendar = calendar
        formatter.allowedUnits = [.day, .hour, .minute, .second]
        formatter.maximumUnitCount = 2
        formatter.unitsStyle = .abbreviated
        return formatter.string(from: value) ?? L10n.string("download.remaining.none")
    }
}

private struct MacDownloadSearchSheet: View {
    let model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss
    @State private var keyword = ""
    @State private var catalog: DownloadBTSearchCatalog?
    @State private var results: [DownloadBTSearchResult] = []
    @State private var selectedIDs: Set<String> = []
    @State private var requestID = 0
    @State private var submittedRequest: DownloadBTSearchRequest?
    @State private var providerMode = "enabled"
    @State private var providerIDs: Set<String> = []
    @State private var categoryID: String?
    @State private var resultSort: DownloadBTSearchSort = .seeds
    @State private var direction: DownloadBTSearchDirection = .descending
    @State private var titleFilter = ""
    @State private var isLoadingCatalog = true
    @State private var isSearching = false
    @State private var hasSearched = false
    @State private var errorMessage: String?
    @State private var selectedResult: DownloadBTSearchResult?

    private var hasInvalidInput: Bool {
        [keyword, titleFilter].contains { value in
            value.trimmingCharacters(in: .whitespacesAndNewlines).count > 200 ||
                value.unicodeScalars.contains { CharacterSet.controlCharacters.contains($0) }
        }
    }
    private var canSearch: Bool {
        let value = keyword.trimmingCharacters(in: .whitespacesAndNewlines)
        return !value.isEmpty && !hasInvalidInput &&
            !selectedProviders.isEmpty && !isSearching
    }
    private var selectedProviders: [DownloadBTSearchModule] {
        (catalog?.modules ?? []).filter { provider in
            switch providerMode {
            case "all": true
            case "selected": providerIDs.contains(provider.id)
            default: provider.isEnabled
            }
        }
    }
    private var searchRequest: DownloadBTSearchRequest {
        let scope: DownloadBTSearchModuleScope = switch providerMode {
        case "all": .all
        case "selected": .selected(providerIDs.sorted())
        default: .enabled
        }
        return DownloadBTSearchRequest(keyword: keyword, moduleScope: scope, categoryID: categoryID,
            sort: resultSort, direction: direction, titleFilter: titleFilter)
    }
    private var searchOptions: some View {
        DisclosureGroup(L10n.string("mobile.downloads.bt-search.filters.title")) {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 12) {
                    Picker(L10n.string("mobile.downloads.bt-search.provider.label"), selection: $providerMode) {
                        Text(L10n.string("mobile.downloads.bt-search.provider.enabled")).tag("enabled")
                        Text(L10n.string("mobile.downloads.bt-search.provider.all")).tag("all")
                        Text(L10n.string("mobile.downloads.bt-search.provider.selected")).tag("selected")
                    }
                    .macFilterControl(height: 30)
                    Picker(L10n.string("mobile.downloads.bt-search.category.label"), selection: $categoryID) {
                        Text(L10n.string("mobile.downloads.bt-search.category.all")).tag(String?.none)
                        ForEach(catalog?.categories ?? []) { category in
                            Text(category.title).tag(Optional(category.id))
                        }
                    }
                    .macFilterControl(height: 30)
                }
                if providerMode == "selected" {
                    Menu(L10n.string("mobile.downloads.bt-search.provider.selected")) {
                        ForEach(catalog?.modules ?? []) { provider in
                            Toggle(provider.title, isOn: Binding(
                                get: { providerIDs.contains(provider.id) },
                                set: { if $0 { providerIDs.insert(provider.id) } else { providerIDs.remove(provider.id) } }
                            ))
                        }
                    }
                    .fixedSize()
                    .macFilterControl(height: 30)
                    if providerIDs.isEmpty {
                        Text(L10n.string("mobile.downloads.bt-search.provider.empty-selection"))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
                HStack(spacing: 12) {
                    Picker(L10n.string("mobile.downloads.bt-search.sort.label"), selection: $resultSort) {
                        ForEach(DownloadBTSearchSort.allCases, id: \.self) { sort in
                            Text(sortTitle(sort)).tag(sort)
                        }
                    }
                    .macFilterControl(height: 30)
                    Picker(L10n.string("mobile.downloads.bt-search.direction.label"), selection: $direction) {
                        Text(L10n.string("mobile.downloads.bt-search.direction.desc")).tag(DownloadBTSearchDirection.descending)
                        Text(L10n.string("mobile.downloads.bt-search.direction.asc")).tag(DownloadBTSearchDirection.ascending)
                    }
                    .macFilterControl(height: 30)
                }
                MacInlineSearchField(
                    text: $titleFilter,
                    prompt: L10n.string("mobile.downloads.bt-search.title-filter.label"),
                    height: 32,
                    bindsCommandF: false
                )
            }.padding(.top, 8)
        }
    }
    private func sortTitle(_ sort: DownloadBTSearchSort) -> String {
        switch sort {
        case .title: L10n.string("mobile.downloads.bt-search.sort.title")
        case .size: L10n.string("mobile.downloads.bt-search.sort.size")
        case .date: L10n.string("mobile.downloads.bt-search.sort.date")
        case .peers: L10n.string("mobile.downloads.bt-search.sort.peers")
        case .provider: L10n.string("mobile.downloads.bt-search.sort.provider")
        case .seeds: L10n.string("mobile.downloads.bt-search.sort.seeds")
        case .leeches: L10n.string("mobile.downloads.bt-search.sort.leeches")
        }
    }
    private var searchHeader: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string("download.workspace.bt-search"))
                .font(.title2.weight(.semibold))
            HStack(spacing: 8) {
                MacInlineSearchField(
                    text: $keyword,
                    prompt: L10n.string("download.workspace.keywords"),
                    height: 36,
                    bindsCommandF: false
                )
                .onSubmit { if canSearch { beginSearch() } }
                Button(action: beginSearch) {
                    Label(L10n.string("mobile.downloads.bt-search.search"), systemImage: "magnifyingglass")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(!canSearch)
            }
            if hasInvalidInput {
                Text(L10n.string("mobile.downloads.bt-search.input.invalid"))
                    .font(.caption).foregroundStyle(.red)
            }
            if catalog != nil {
                searchOptions
                if !selectedProviders.isEmpty {
                    let providers = selectedProviders.map(\.title).joined(separator: ", ")
                    Text(L10n.string("download.workspace.providers", providers))
                        .font(.caption).foregroundStyle(.secondary)
                        .lineLimit(1)
                        .help(providers)
                }
            }
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(MacGlassSurface(role: .toolbar))
    }

    @ViewBuilder private var searchContent: some View {
        if isLoadingCatalog || isSearching {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string(isLoadingCatalog
                    ? "mobile.downloads.bt-search.catalog.loading"
                    : "mobile.downloads.bt-search.searching"))
                    .font(.callout).foregroundStyle(.secondary)
            }
        } else if let errorMessage {
            ContentUnavailableView {
                Label(L10n.string("download.workspace.search-unavailable"), systemImage: "exclamationmark.triangle")
            } description: {
                Text(errorMessage)
            } actions: {
                Button(L10n.string("mobile.downloads.bt-search.retry")) {
                    if catalog == nil { reloadSearchOptions() } else { beginSearch() }
                }
                .buttonStyle(MacToolbarButtonStyle())
                .disabled(catalog != nil && !canSearch)
            }
        } else if selectedProviders.isEmpty {
            ContentUnavailableView {
                Label(L10n.string("mobile.downloads.bt-search.catalog.empty.title"), systemImage: "globe")
            } description: {
                Text(L10n.string(providerMode == "selected"
                    ? "mobile.downloads.bt-search.provider.empty-selection"
                    : "mobile.downloads.bt-search.catalog.empty.message"))
            } actions: {
                Button(L10n.string("ui.aee88743413144a2"), action: reloadSearchOptions)
                    .buttonStyle(MacToolbarButtonStyle())
            }
        } else if results.isEmpty {
            ContentUnavailableView(
                L10n.string(hasSearched ? "mobile.downloads.bt-search.empty.title" : "download.workspace.search-ready"),
                systemImage: "magnifyingglass",
                description: hasSearched ? Text(L10n.string("mobile.downloads.bt-search.empty.message")) : nil
            )
        } else {
            Table(results, selection: $selectedIDs) {
                TableColumn(L10n.string("download.workspace.name")) { result in Text(result.title).help(result.title) }
                    .width(min: 220, ideal: 350)
                TableColumn(L10n.string("download.workspace.size")) { result in Text(MacDownloadFormat.bytes(result.sizeBytes)) }
                    .width(90)
                TableColumn(L10n.string("download.workspace.seeds")) { result in
                    Text(result.seeds.map { $0.formatted(.number.locale(AppLanguageStore.shared.locale)) } ?? MacDownloadFormat.unknown)
                }.width(70)
                TableColumn(L10n.string("download.workspace.provider")) { result in Text(result.provider ?? MacDownloadFormat.unknown) }
                    .width(110)
            }
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            searchHeader
            Divider()
            searchContent.fillsAvailableContentArea()
            Divider()
            HStack(spacing: 12) {
                Text(L10n.string("download.workspace.search-privacy"))
                    .font(.caption).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                Button(L10n.string("download.workspace.close")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button(L10n.string("ui.52b312406b04b9a7")) {
                    selectedResult = results.first { selectedIDs.contains($0.id) }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(selectedIDs.count != 1 || isSearching || isLoadingCatalog || model.isPerformingAction)
            }
            .buttonStyle(MacToolbarButtonStyle())
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(width: 760, height: 620, alignment: .topLeading)
        .fillsAvailableContentArea(alignment: .topLeading)
        .onChange(of: searchRequest) { _, _ in
            guard catalog != nil else { return }
            errorMessage = nil
            submittedRequest = nil
            requestID += 1
            results = []
            selectedIDs = []
            hasSearched = false
            isSearching = false
        }
        .task(id: requestID) {
            do {
                if catalog == nil {
                    isLoadingCatalog = true
                    errorMessage = nil
                    let loaded = try await model.loadDownloadSearchCatalog()
                    try Task.checkCancellation()
                    catalog = loaded
                    isLoadingCatalog = false
                    providerIDs.formIntersection(Set(loaded.modules.map(\.id)))
                    if let categoryID, !loaded.categories.contains(where: { $0.id == categoryID }) {
                        self.categoryID = nil
                    }
                    errorMessage = nil
                }
                guard let submittedRequest else { return }
                let found = try await model.searchDownloads(submittedRequest, catalog: catalog)
                try Task.checkCancellation()
                results = found
                hasSearched = true
                isSearching = false
            } catch {
                guard !Task.isCancelled else { return }
                errorMessage = L10n.string(catalog == nil
                    ? "mobile.downloads.bt-search.catalog.error"
                    : "mobile.downloads.bt-search.search.error")
                isLoadingCatalog = false
                isSearching = false
            }
        }
        .macSheet(isPresented: Binding(get: { selectedResult != nil }, set: { if !$0 { selectedResult = nil } })) {
            if let selectedResult {
                CreateDownloadSheet(
                    defaultDestination: model.downloads?.defaultDestination,
                    loadFolders: { try await model.loadDownloadDestinationFolders(in: $0) },
                    submitURL: { uri, destination in
                        let success = await model.createDownload(uri: uri, destination: destination)
                        if success { self.selectedResult = nil }
                        return success
                    },
                    submitFile: { url, destination, password in
                        let success = await model.createDownload(fileURL: url, destination: destination, unzipPassword: password)
                        if success { self.selectedResult = nil }
                        return success
                    },
                    initialURI: selectedResult.downloadURI
                )
            }
        }
    }
    private func reloadSearchOptions() {
        catalog = nil
        submittedRequest = nil
        results = []
        selectedIDs = []
        hasSearched = false
        isSearching = false
        errorMessage = nil
        isLoadingCatalog = true
        requestID += 1
    }
    private func beginSearch() {
        guard canSearch else { return }
        submittedRequest = searchRequest
        results = []
        selectedIDs = []
        errorMessage = nil
        isSearching = true
        requestID += 1
    }
}

struct CreateDownloadSheet: View {
    private enum Source: String, CaseIterable, Identifiable {
        case file
        case url

        var id: Self { self }
        var title: String {
            switch self {
            case .file: L10n.string("ui.4c8a4e3da39e5c2a")
            case .url: L10n.string("ui.abb7b877109a1746")
            }
        }
    }

    let defaultDestination: String?
    let loadFolders: (String?) async throws -> [FileItem]
    let submitURL: (String, String?) async -> Bool
    let submitFile: (URL, String?, String?) async -> Bool
    var initialURI: String? = nil
    @Environment(\.dismiss) private var dismiss
    @State private var source: Source = .file
    @State private var uri = ""
    @State private var selectedFileURL: URL?
    @State private var unzipPassword = ""
    @State private var destination = ""
    @State private var isSubmitting = false
    @State private var showsDestinationPicker = false

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text(L10n.string("ui.52b312406b04b9a7")).font(.title2.weight(.semibold))
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(14)
                .background(MacGlassSurface(role: .toolbar).clipShape(RoundedRectangle(cornerRadius: 12)))
            MacPageTabs(options: Source.allCases, selection: $source, title: { $0.title })
                .accessibilityLabel(L10n.string("ui.1f39096f50fcbc99"))
            Form {
                if source == .file {
                    LabeledContent(L10n.string("ui.00a38e1c717a7a03")) {
                        HStack(spacing: 8) {
                            Label(
                                selectedFileURL?.lastPathComponent ?? L10n.string("ui.a96f374e86bc73e4"),
                                systemImage: "doc.badge.plus"
                            )
                            .lineLimit(1)
                            .truncationMode(.middle)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            Button(L10n.string("ui.29d75b8eb8866bb4"), action: chooseTaskFile)
                        }
                    }
                    SecureField(L10n.string("ui.c2a29d7321f21fa1"), text: $unzipPassword)
                } else {
                    TextField(L10n.string("ui.5518511f5b5add04"), text: $uri, axis: .vertical)
                        .lineLimit(3...6)
                }
                LabeledContent(L10n.string("ui.0b7e2876922e4662")) {
                    HStack(spacing: 8) {
                        Label(destinationDisplay, systemImage: "folder")
                            .lineLimit(1)
                            .truncationMode(.middle)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .accessibilityLabel(L10n.string("ui.27978521d005ac46", String(describing: destinationDisplay)))
                        if destination != normalizedDefaultDestination {
                            Button(L10n.string("ui.ba2e93e73037c71e")) {
                                destination = normalizedDefaultDestination
                            }
                        }
                        Button(L10n.string("ui.4aea6b5ff7a5857c")) {
                            showsDestinationPicker = true
                        }
                    }
                }
            }
            Text(helpText)
                .font(.caption)
                .foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                Button(L10n.string("ui.52b312406b04b9a7")) {
                    isSubmitting = true
                    Task {
                        let selectedDestination =
                            destination.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                            ? defaultDestination
                            : destination
                        switch source {
                        case .file:
                            if let selectedFileURL {
                                _ = await submitFile(
                                    selectedFileURL,
                                    selectedDestination,
                                    unzipPassword.trimmingCharacters(in: .whitespacesAndNewlines)
                                )
                            }
                        case .url:
                            _ = await submitURL(uri, selectedDestination)
                        }
                        isSubmitting = false
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(!canSubmit || isSubmitting)
            }
            .buttonStyle(MacToolbarButtonStyle())
        }
        .padding(24)
        .frame(width: 620)
        .fillsAvailableContentArea(alignment: .topLeading)
        .background(MacGlassSurface(role: .sidebar))
        .onAppear {
            destination = normalizedDefaultDestination
            if let initialURI { source = .url; uri = initialURI }
        }
        .macSheet(isPresented: $showsDestinationPicker) {
            DownloadDestinationPicker(
                selectedDestination: destination,
                loadFolders: loadFolders,
                onSelect: {
                    destination = $0
                    showsDestinationPicker = false
                },
                onCancel: {
                    showsDestinationPicker = false
                }
            )
        }
    }

    private var normalizedDefaultDestination: String {
        Self.normalizeDestination(defaultDestination ?? "")
    }

    private var destinationDisplay: String {
        destination.isEmpty ? L10n.string("ui.113d2c57a282180f") : "/\(destination)"
    }

    private var canSubmit: Bool {
        switch source {
        case .file:
            selectedFileURL != nil
        case .url:
            !uri.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        }
    }

    private var helpText: String {
        switch source {
        case .file:
            L10n.string("ui.c879b7fd860d70d4")
        case .url:
            L10n.string("ui.9dc5f2124edb52cc")
        }
    }

    private func chooseTaskFile() {
        let panel = NSOpenPanel()
        panel.title = L10n.string("ui.525bd66f339aafa2")
        panel.prompt = L10n.string("ui.c11330b85234f9c0")
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = ["torrent", "nzb", "txt"].compactMap {
            UTType(filenameExtension: $0)
        }
        guard panel.runModal() == .OK else { return }
        selectedFileURL = panel.url
    }

    private static func normalizeDestination(_ path: String) -> String {
        path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
    }
}

struct DownloadSettingsSheet: View {
    let loadFolders: (String?) async throws -> [FileItem]
    let load: () async throws -> DownloadStationSettings
    let save: (DownloadStationSettings) async -> Bool

    @Environment(\.dismiss) private var dismiss
    @State private var settings: DownloadStationSettings?
    @State private var errorMessage: String?
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var showsDestinationPicker = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text(L10n.string("ui.f988df886e7d7e73")).font(.title2.weight(.semibold))
                Spacer()
                if isLoading || isSaving {
                    ProgressView().controlSize(.small)
                }
            }
            .padding(14)
            .background(MacGlassSurface(role: .toolbar).clipShape(RoundedRectangle(cornerRadius: 12)))

            if let settingsBinding {
                Form {
                    Section(L10n.string("ui.40fae00b7c6d8ac0")) {
                        LabeledContent(L10n.string("ui.22939a4ebb0b8d00")) {
                            HStack(spacing: 8) {
                                Label(
                                    destinationDisplay(settingsBinding.wrappedValue),
                                    systemImage: "folder"
                                )
                                .lineLimit(1)
                                .truncationMode(.middle)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                Button(L10n.string("ui.4aea6b5ff7a5857c")) {
                                    showsDestinationPicker = true
                                }
                            }
                        }
                        Toggle(L10n.string("ui.36ec0018d6d2e3cf"), isOn: settingsBinding.isEMuleEnabled)
                        Toggle(L10n.string("ui.1ec1e57766d7769a"), isOn: settingsBinding.isAutoExtractEnabled)
                    }

                    Section(L10n.string("ui.b4b2fe2e349f95a5")) {
                        speedField(L10n.string("ui.72f4d786f20ef7d0"), value: settingsBinding.btDownloadLimit)
                        speedField(L10n.string("ui.4475d765a50bb50e"), value: settingsBinding.btUploadLimit)
                        speedField(L10n.string("ui.6669be0cf447b7bc"), value: webLimitBinding(settingsBinding))
                        speedField(L10n.string("ui.810040fd1925dbd0"), value: settingsBinding.nzbDownloadLimit)
                        speedField(L10n.string("ui.9d6bf94d4704e700"), value: settingsBinding.emuleDownloadLimit)
                        speedField(L10n.string("ui.6c4096f61b5a084f"), value: settingsBinding.emuleUploadLimit)
                        Text(L10n.string("ui.4b7f80b866336348"))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }

                    Section(L10n.string("ui.d2375298b39b3c94")) {
                        Toggle(L10n.string("ui.f6075112320525c0"), isOn: settingsBinding.isScheduleEnabled)
                        Toggle(L10n.string("ui.c24278e3a16b4c52"), isOn: settingsBinding.isEMuleScheduleEnabled)
                            .disabled(!settingsBinding.wrappedValue.isScheduleEnabled)
                    }
                }
                .formStyle(.grouped)
                .macThemedScrollContent()
            } else if let errorMessage {
                ContentUnavailableView(
                    L10n.string("ui.7fdd539ffbe65c3f"),
                    systemImage: "gearshape.fill",
                    description: Text(errorMessage)
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                Spacer()
            }

            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                Button(L10n.string("ui.a3030bf8f16dc63c")) {
                    guard let settings else { return }
                    isSaving = true
                    Task {
                        _ = await save(settings)
                        isSaving = false
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(settings == nil || isLoading || isSaving)
            }
            .buttonStyle(MacToolbarButtonStyle())
        }
        .padding(24)
        .frame(width: 680, height: 650)
        .background(MacGlassSurface(role: .sidebar))
        .task {
            do {
                settings = try await load()
            } catch let error as AppError {
                errorMessage = error.safeUserMessage
            } catch {
                errorMessage = L10n.string("ui.ab820ed96cf327c2")
            }
            isLoading = false
        }
        .macSheet(isPresented: $showsDestinationPicker) {
            DownloadDestinationPicker(
                selectedDestination: settings?.defaultDestination ?? "",
                loadFolders: loadFolders,
                onSelect: {
                    settings?.defaultDestination = $0
                    showsDestinationPicker = false
                },
                onCancel: {
                    showsDestinationPicker = false
                }
            )
        }
    }

    private var settingsBinding: Binding<DownloadStationSettings>? {
        guard settings != nil else { return nil }
        return Binding(
            get: { settings ?? DownloadStationSettings() },
            set: { settings = $0 }
        )
    }

    private func speedField(_ title: String, value: Binding<Int>) -> some View {
        LabeledContent(title) {
            HStack(spacing: 6) {
                TextField("0", value: value, format: .number)
                    .labelsHidden()
                    .textFieldStyle(.roundedBorder)
                    .accessibilityLabel(title)
                    .multilineTextAlignment(.trailing)
                    .frame(width: 110)
                Text(L10n.string("unit.kilobytes_per_second")).foregroundStyle(.secondary)
            }
        }
    }

    private func webLimitBinding(
        _ settings: Binding<DownloadStationSettings>
    ) -> Binding<Int> {
        Binding(
            get: { settings.wrappedValue.ftpDownloadLimit },
            set: {
                settings.wrappedValue.httpDownloadLimit = max(0, $0)
                settings.wrappedValue.ftpDownloadLimit = max(0, $0)
            }
        )
    }

    private func destinationDisplay(_ settings: DownloadStationSettings) -> String {
        let path = settings.defaultDestination.trimmingCharacters(
            in: CharacterSet(charactersIn: "/")
        )
        return path.isEmpty ? L10n.string("ui.88f6fc489aa185af") : "/\(path)"
    }
}

struct DownloadDestinationPicker: View {
    private struct Location {
        let path: String?
        let canWrite: Bool
    }

    let selectedDestination: String
    let loadFolders: (String?) async throws -> [FileItem]
    let onSelect: (String) -> Void
    let onCancel: () -> Void

    @State private var location = Location(path: nil, canWrite: false)
    @State private var history: [Location] = []
    @State private var folders: [FileItem] = []
    @State private var isLoading = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string("ui.9ee6e08b1f3e18a1"))
                    .font(.headline)
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { onCancel() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 12)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            HStack(spacing: 8) {
                Button {
                    Task { await goBack() }
                } label: {
                    Label(L10n.string("ui.572cf45ba43634b3"), systemImage: "chevron.backward")
                }
                .labelStyle(.iconOnly)
                .disabled(history.isEmpty || isLoading)
                .help(L10n.string("ui.2bab713fde4ebc53"))
                Text(locationTitle)
                    .font(.subheadline)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .accessibilityLabel(L10n.string("ui.4b8e2df221ec32ef", String(describing: locationTitle)))
                Spacer()
                if isLoading {
                    ProgressView()
                        .controlSize(.small)
                        .accessibilityLabel(L10n.string("ui.6b47f90bd6bd7cce"))
                }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 10)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            Group {
                if isLoading && folders.isEmpty {
                    ProgressView(L10n.string("ui.038b9263cfd8c1a8"))
                        .fillsAvailableContentArea()
                } else if let errorMessage {
                    ContentUnavailableView {
                        Label(L10n.string("ui.c7046f4c767b4d60"), systemImage: "exclamationmark.triangle")
                    } description: {
                        Text(errorMessage)
                    } actions: {
                        Button(L10n.string("ui.35588dcb9be3dc8e")) {
                            Task { await reload() }
                        }
                    }
                    .fillsAvailableContentArea()
                } else if folders.isEmpty {
                    ContentUnavailableView(
                        L10n.string("ui.2e3012c9f8d17867"),
                        systemImage: "folder",
                        description: Text(
                            location.path == nil
                                ? L10n.string("ui.e5181b73526b80b5")
                                : L10n.string("ui.8ed1c0e8bd363f97")
                        )
                    )
                    .fillsAvailableContentArea()
                } else {
                    folderList
                }
            }

            Divider()

            HStack(spacing: 12) {
                Text(selectionHint)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { onCancel() }
                Button(L10n.string("ui.1ab259e4d2286371")) {
                    guard let path = location.path else { return }
                    onSelect(Self.downloadStationPath(from: path))
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(location.path == nil || !location.canWrite || isLoading)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 12)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 540, minHeight: 440)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await reload() }
    }

    private var folderList: some View {
        List(folders) { folder in
            let canWrite = folder.permissions?.canWrite != false
            Button {
                Task { await open(folder) }
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: canWrite ? "folder.fill" : "folder.badge.minus")
                        .foregroundStyle(canWrite ? MacAppearancePalette.adaptiveAccentText : Color.secondary)
                        .accessibilityHidden(true)
                    Text(folder.name)
                        .lineLimit(1)
                    if Self.downloadStationPath(from: folder.path) == selectedDestination {
                        Text(L10n.string("ui.8d30e0eb426fee8f"))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    Image(systemName: "chevron.right")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .accessibilityHidden(true)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(isLoading)
            .accessibilityHint(
                canWrite
                    ? L10n.string("ui.fcf8b4bff0df782d")
                    : L10n.string("ui.32566e1138fc4714")
            )
        }
        .listStyle(.inset)
    }

    private var locationTitle: String {
        location.path ?? L10n.string("ui.8df2fa80a06c49b5")
    }

    private var selectionHint: String {
        guard location.path != nil else {
            return L10n.string("ui.1d6e8d61f9bf0615")
        }
        return location.canWrite
            ? L10n.string("ui.4678a2e85ab192f0")
            : L10n.string("ui.3160b68f56978d8b")
    }

    private func open(_ folder: FileItem) async {
        let previous = location
        history.append(previous)
        location = Location(
            path: folder.path,
            canWrite: folder.permissions?.canWrite != false
        )
        await reload()
    }

    private func goBack() async {
        guard let previous = history.popLast() else { return }
        location = previous
        await reload()
    }

    private func reload() async {
        isLoading = true
        errorMessage = nil
        do {
            folders = try await loadFolders(location.path)
            isLoading = false
        } catch {
            folders = []
            errorMessage = (error as? AppError)?.safeUserMessage
                ?? L10n.string("ui.44a58a5148d0b6dd")
            isLoading = false
        }
    }

    private static func downloadStationPath(from fileStationPath: String) -> String {
        fileStationPath.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
    }
}

private struct ContainerManagerView: View {
    @Bindable var model: ServiceManagementModel
    let pane: ContainerManagerPane
    let onSelectPane: @MainActor @Sendable (ContainerManagerPane) -> Void
    @State private var confirmsContainerDelete = false
    @State private var confirmsContainerControl = false
    @State private var confirmsForceStop = false
    @State private var confirmsResetContainer = false
    @State private var resetTargetName: String?
    @State private var pendingContainerAction: ContainerAction = .start
    @State private var pendingContainerSelection: Set<String> = []
    @State private var confirmsImageDelete = false
    @State private var confirmsImagePrune = false
    @State private var pendingImageSelection: Set<String> = []
    @State private var confirmsNetworkDelete = false
    @State private var showsPullImage = false
    @State private var showsCreateNetwork = false
    @State private var activeSheet: ContainerManagerActiveSheet?
    @State private var containerSearch = ""
    @State private var logSearch = ""
    @State private var logLevel: String?
    @State private var networkSearch = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ServiceHeader(
                title: L10n.string("ui.aaf778d85ce5c2ed"),
                subtitle: containerSummary,
                isLoading: model.isLoading
            ) { Task { await model.activate(.containers, force: true) } }
            MacPageTabs(options: ContainerManagerPane.allCases, selection: paneSelection, title: { $0.title })
                .padding(.horizontal, 20)
                .padding(.vertical, 10)
                .background(MacGlassSurface(role: .toolbar))
            Divider()

            Group {
                if model.isLoading, model.containers == nil {
                    ProgressView().fillsAvailableContentArea()
                } else if let section = paneSection, model.containers?.failedSections.contains(section) == true {
                    containerReadState(title: "container.section.failed", message: "container.section.retry")
                } else if let section = paneSection, model.containers?.unavailableSections.contains(section) == true {
                    containerReadState(title: "container.section.unavailable", message: "container.section.unavailable.message")
                } else if model.containers == nil {
                    containerReadState(title: "container.section.failed", message: "container.section.retry")
                } else {
                switch pane {
                case .overview: overview
                case .containers: containerList
                case .images: imageList
                case .networks: networkList
                case .projects: projectList
                case .events: eventList(model.containers?.events ?? [])
                }
                }
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .fillsAvailableContentArea(alignment: .topLeading)
        }
        .confirmationDialog(L10n.string("container.control.confirm.title"), isPresented: $confirmsContainerControl) {
            Button(containerControlTitle, role: pendingContainerAction == .start ? nil : .destructive) {
                let action = pendingContainerAction
                let ids = pendingContainerSelection
                Task { await model.controlContainers(action, confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.control.confirm.message", pendingContainerSelection.count))
        }
        .confirmationDialog(L10n.string("ui.e63f7b537862f807"), isPresented: $confirmsContainerDelete) {
            Button(L10n.string("ui.60fc3386091b5647"), role: .destructive) {
                Task { await model.deleteContainers() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("ui.d146f8b315800ce5"))
        }
        .confirmationDialog(L10n.string("ui.08e648b8e120039f"), isPresented: $confirmsImageDelete) {
            Button(L10n.string("ui.17f38b5ced278466"), role: .destructive) {
                let ids = pendingImageSelection
                Task { await model.deleteImages(confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container-image.delete.confirm", pendingImageSelection.count))
        }
        .confirmationDialog(L10n.string("ui.ee4929b66715cd3c"), isPresented: $confirmsNetworkDelete) {
            Button(L10n.string("ui.8e3a6be52ed69dde"), role: .destructive) {
                Task { await model.deleteNetworks() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("ui.cd8a980b07eec901"))
        }
        .macSheet(isPresented: $showsPullImage) {
            PullImageSheet(
                search: { try await model.searchImages(query: $0) },
                loadTags: { try await model.loadImageTags(repositoryName: $0) },
                tracking: model.imagePulls
            )
        }
        .onChange(of: showsPullImage) { _, visible in
            if !visible, model.imagePulls.takeParentRefreshRequest() { Task { await model.activate(.containers, force: true) } }
        }
        .macSheet(isPresented: $showsCreateNetwork) {
            CreateNetworkSheet(canSubmit: model.containers?.canCreateNetworks == true) { configuration in
                let succeeded = await model.createNetwork(configuration)
                if succeeded { showsCreateNetwork = false }
                return succeeded ? nil : (model.message ?? L10n.string("container.network.creation.review"))
            }
        }
        .confirmationDialog(L10n.string("container.confirm.force_stop.title"), isPresented: $confirmsForceStop) {
            Button(L10n.string("container.action.force_stop"), role: .destructive) {
                let ids = pendingContainerSelection
                Task { await model.forceStopContainers(confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.confirm.force_stop.message", pendingContainerSelection.count))
        }
        .confirmationDialog(L10n.string("container.confirm.reset.title"), isPresented: $confirmsResetContainer) {
            Button(L10n.string("container.action.reset"), role: .destructive) {
                if let name = resetTargetName {
                    Task { await model.resetContainer(name: name) }
                }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.confirm.reset.message", resetTargetName ?? ""))
        }
        .confirmationDialog(L10n.string("container.image.confirm.prune.title"), isPresented: $confirmsImagePrune) {
            Button(L10n.string("container.image.action.prune"), role: .destructive) {
                Task { await model.pruneContainerImages() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.image.confirm.prune.message"))
        }
        .sheet(item: $activeSheet) { sheet in
            ContainerManagerActiveSheetContent(model: model, sheet: sheet)
        }
        .task(id: pane) {
            if pane == .overview || pane == .containers {
                await model.refreshContainerStats()
            }
        }
    }

    private var paneSelection: Binding<ContainerManagerPane> {
        Binding(
            get: { pane },
            set: { pane in
                Task { @MainActor in onSelectPane(pane) }
            }
        )
    }

    private var paneSection: ContainerManagerSection? {
        switch pane {
        case .images: .images
        case .networks: .networks
        case .projects: .projects
        case .events: .logs
        case .overview, .containers: nil
        }
    }

    private func containerReadState(title: String, message: String) -> some View {
        ContentUnavailableView {
            Label(L10n.string(title), systemImage: "shippingbox")
        } description: {
            Text(L10n.string(message))
        } actions: {
            Button(L10n.string("ui.7bdd5ce1e298a972")) {
                Task { await model.activate(.containers, force: true) }
            }.disabled(model.isLoading)
        }.fillsAvailableContentArea()
    }

    private var containerSummary: String {
        let containers = model.containers?.containers ?? []
        let running = containers.filter {
            ["running", "started", "up"].contains($0.status.lowercased())
        }.count
        return L10n.string("ui.0bd7c9fa74d70720", String(describing: running), String(describing: containers.count))
    }

    private var overview: some View {
        let snapshot = model.containers
        let stats = Array(model.containerStatsByName.values)
        let totalCPU = stats.reduce(0.0) { $0 + $1.cpuPercent }
        let totalMem = stats.reduce(Int64(0)) { $0 + $1.memoryUsageBytes }
        let runningCount = (snapshot?.containers ?? []).filter {
            ["running", "started", "up"].contains($0.status.lowercased())
        }.count
        return LazyVGrid(
            columns: [GridItem(.adaptive(minimum: 180), spacing: 14)],
            spacing: 14
        ) {
            SummaryCard(title: L10n.string("ui.6d23f04b26967d64"), value: "\(snapshot?.containers.count ?? 0)", icon: "shippingbox", tint: MacAppearancePalette.adaptiveAccentText)
            SummaryCard(title: L10n.string("container.overview.running_containers"), value: "\(runningCount)", icon: "play.circle", tint: .green)
            SummaryCard(title: L10n.string("ui.ceb4432ba2356217"), value: "\(snapshot?.images.count ?? 0)", icon: "square.stack.3d.up", tint: .purple)
            SummaryCard(title: L10n.string("ui.97b31b5d63f57e51"), value: "\(snapshot?.networks.count ?? 0)", icon: "network", tint: .teal)
            SummaryCard(title: L10n.string("ui.79f326be4409d51f"), value: "\(snapshot?.projects.count ?? 0)", icon: "square.grid.2x2", tint: .orange)
            SummaryCard(title: L10n.string("container.overview.live_cpu"), value: String(format: "%.1f%%", totalCPU), icon: "cpu", tint: .blue)
            SummaryCard(title: L10n.string("container.overview.live_memory"), value: ServiceFormat.bytes(totalMem), icon: "memorychip", tint: .pink)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .padding(.top, 8)
    }

    private var containerControlTitle: String {
        switch pendingContainerAction {
        case .start: L10n.string("ui.56410fc65314dfb5")
        case .stop: L10n.string("ui.ca4d973c0b006b75")
        case .restart: L10n.string("ui.4c7c6cc2eb16ec30")
        }
    }

    private func confirmContainerControl(_ action: ContainerAction) {
        pendingContainerAction = action
        pendingContainerSelection = model.containerSelection
        confirmsContainerControl = true
    }

    private var selectedSingleContainer: ContainerInstance? {
        guard model.containerSelection.count == 1, let id = model.containerSelection.first else { return nil }
        return model.containers?.containers.first(where: { $0.id == id })
    }

    private func openEditContainer(_ item: ContainerInstance, duplicate: Bool) {
        Task {
            do {
                let detail = try await model.loadContainerDetail(name: item.name)
                var profile = detail.profile
                if duplicate {
                    profile.name = "\(detail.name)-copy"
                    activeSheet = .editor(mode: .duplicate, profile: profile)
                } else {
                    activeSheet = .editor(mode: .edit(originalName: detail.name, isRunning: detail.isRunning), profile: profile)
                }
            } catch {
                model.show(error)
            }
        }
    }

    private var selectedContainers: [ContainerInstance] {
        (model.containers?.containers ?? []).filter { model.containerSelection.contains($0.id) }
    }

    private func isContainerRunning(_ status: String) -> Bool {
        ["running", "started", "up"].contains(status.lowercased())
    }

    private var containerList: some View {
        let filteredContainers = (model.containers?.containers ?? []).filter {
            let query = containerSearch.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !query.isEmpty else { return true }
            return $0.name.localizedCaseInsensitiveContains(query) || $0.image.localizedCaseInsensitiveContains(query)
        }
        let hasStoppedSelection = selectedContainers.contains { !isContainerRunning($0.status) }
        let hasRunningSelection = selectedContainers.contains { isContainerRunning($0.status) }
        return VStack(spacing: 10) {
            HStack(spacing: 8) {
                MacInlineSearchField(
                    text: $containerSearch,
                    prompt: L10n.string("container.search.prompt"),
                    height: 34,
                    bindsCommandF: false
                )
                .frame(maxWidth: 240)
                Button(L10n.string("ui.56410fc65314dfb5")) { confirmContainerControl(.start) }
                    .disabled(!hasStoppedSelection || model.isPerformingAction)
                Button(L10n.string("ui.ca4d973c0b006b75")) { confirmContainerControl(.stop) }
                    .disabled(!hasRunningSelection || model.isPerformingAction)
                Button(L10n.string("ui.4c7c6cc2eb16ec30")) { confirmContainerControl(.restart) }
                    .disabled(!hasRunningSelection || model.isPerformingAction)
                Button(L10n.string("container.action.force_stop")) {
                    pendingContainerSelection = model.containerSelection
                    confirmsForceStop = true
                }
                .disabled(!hasRunningSelection || model.isPerformingAction)
                if let single = selectedSingleContainer {
                    Button(L10n.string("container.action.details")) {
                        activeSheet = .detail(name: single.name, tab: .overview)
                    }
                    Button(L10n.string("container.action.terminal")) {
                        activeSheet = .detail(name: single.name, tab: .terminal)
                    }
                    Button(L10n.string("container.action.edit")) {
                        openEditContainer(single, duplicate: false)
                    }
                }
                Spacer()
                Button(L10n.string("ui.2f9daa828907b93f"), role: .destructive) { confirmsContainerDelete = true }
                    .disabled(model.containerSelection.isEmpty || model.isPerformingAction)
                Button {
                    let defaultImage = model.containers?.images.first.map { "\($0.repository):\($0.tag)" } ?? ""
                    activeSheet = .editor(mode: .create, profile: ContainerProfileConfiguration(name: "", image: defaultImage))
                } label: {
                    Label(L10n.string("container.action.create"), systemImage: "plus")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
            }
            List(filteredContainers, selection: $model.containerSelection) { item in
                let stat = model.containerStatsByName[item.name]
                HStack {
                    StatusDot(status: item.status)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(item.name).fontWeight(.medium)
                        Text(item.image).font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if let cpu = stat?.cpuPercent ?? item.cpuUsage {
                        Text(L10n.string("processor.usage.percent", String(format: "%.1f", cpu)))
                    }
                    if let memory = stat?.memoryUsageBytes ?? item.memoryBytes {
                        Text(ServiceFormat.bytes(memory))
                    }
                    Text(ServiceFormat.status(item.status))
                        .foregroundStyle(.secondary)
                    Button(L10n.string("container.action.details")) {
                        activeSheet = .detail(name: item.name, tab: .overview)
                    }
                    .controlSize(.small)
                }
                .font(.callout)
                .macDataRowSurface()
                .contextMenu {
                    if isContainerRunning(item.status) {
                        Button(L10n.string("ui.ca4d973c0b006b75")) {
                            model.containerSelection = [item.id]
                            confirmContainerControl(.stop)
                        }
                        Button(L10n.string("ui.4c7c6cc2eb16ec30")) {
                            model.containerSelection = [item.id]
                            confirmContainerControl(.restart)
                        }
                    } else {
                        Button(L10n.string("ui.56410fc65314dfb5")) {
                            model.containerSelection = [item.id]
                            confirmContainerControl(.start)
                        }
                    }
                    Divider()
                    Button(L10n.string("container.action.details")) { activeSheet = .detail(name: item.name, tab: .overview) }
                    Button(L10n.string("container.action.logs")) { activeSheet = .detail(name: item.name, tab: .logs) }
                    Button(L10n.string("container.action.terminal")) { activeSheet = .detail(name: item.name, tab: .terminal) }
                    Divider()
                    Button(L10n.string("container.action.edit")) { openEditContainer(item, duplicate: false) }
                    Button(L10n.string("container.action.duplicate")) { openEditContainer(item, duplicate: true) }
                    Button(L10n.string("container.action.export")) { activeSheet = .exportContainer(name: item.name) }
                    Divider()
                    Button(L10n.string("container.action.reset"), role: .destructive) {
                        resetTargetName = item.name
                        confirmsResetContainer = true
                    }
                }
                .tag(item.id)
            }
            .listStyle(.inset)
            .overlay {
                if filteredContainers.isEmpty {
                    EmptyServiceState(
                        title: L10n.string("container.section.empty"),
                        message: L10n.string(containerSearch.isEmpty ? "container.section.empty.message" : "container.filter.empty"),
                        icon: "shippingbox"
                    )
                }
            }
        }
    }

    private var selectedSingleImage: ContainerImage? {
        guard model.imageSelection.count == 1, let id = model.imageSelection.first else { return nil }
        return model.containers?.images.first(where: { $0.id == id })
    }

    private var imageList: some View {
        VStack(spacing: 10) {
            HStack(spacing: 8) {
                Button(L10n.string("container.image.action.registries")) {
                    activeSheet = .registries
                }
                Button(L10n.string("container.image.action.import")) {
                    activeSheet = .imagePath(isImport: true, image: nil)
                }
                if let selectedImage = selectedSingleImage {
                    Button(L10n.string("container.image.action.upgrade")) {
                        Task { await model.upgradeContainerImage(repository: selectedImage.repository) }
                    }
                    .disabled(model.isPerformingAction)
                    Button(L10n.string("container.image.action.export")) {
                        activeSheet = .imagePath(isImport: false, image: selectedImage)
                    }
                }
                Button(L10n.string("container.image.action.prune")) {
                    confirmsImagePrune = true
                }
                .disabled(model.isPerformingAction)
                Spacer()
                if model.canReviewImageDeletion {
                    Button(L10n.string("container-image.delete.review")) { Task { await model.reviewImageDeletion() } }
                }
                Button(L10n.string("ui.2f9daa828907b93f"), role: .destructive) {
                    pendingImageSelection = model.imageSelection
                    confirmsImageDelete = true
                }
                    .disabled(!model.canDeleteImages)
                Button {
                    model.clearMessage()
                    showsPullImage = true
                } label: {
                    Label(L10n.string("ui.54c566409f4d5f69"), systemImage: "magnifyingglass")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
            }
            List(model.containers?.images ?? [], selection: $model.imageSelection) { image in
                HStack {
                    Image(systemName: "square.stack.3d.up.fill").foregroundStyle(.purple)
                    Text(image.repository).fontWeight(.medium)
                    Text(image.tag).foregroundStyle(.secondary)
                    Spacer()
                    Text(ServiceFormat.bytes(image.sizeBytes ?? 0)).foregroundStyle(.secondary)
                    if image.isInUse {
                        Text(L10n.string("ui.fa48e89389404e60"))
                            .font(.caption.weight(.medium))
                            .foregroundStyle(.green)
                    }
                }
                .macDataRowSurface()
                .contextMenu {
                    Button(L10n.string("container.action.create")) {
                        activeSheet = .editor(mode: .create, profile: ContainerProfileConfiguration(name: "", image: "\(image.repository):\(image.tag)"))
                    }
                    Button(L10n.string("container.image.action.upgrade")) {
                        Task { await model.upgradeContainerImage(repository: image.repository) }
                    }
                    Button(L10n.string("container.image.action.export")) {
                        activeSheet = .imagePath(isImport: false, image: image)
                    }
                }
                .tag(image.id)
            }
            .listStyle(.inset)
            .overlay {
                if model.containers?.images.isEmpty == true {
                    EmptyServiceState(title: L10n.string("container.section.empty"), message: L10n.string("container.section.empty.message"), icon: "square.stack.3d.up")
                }
            }
        }
    }

    private var networkList: some View {
        let networks = (model.containers?.networks ?? []).filter {
            networkSearch.isEmpty || $0.name.localizedCaseInsensitiveContains(networkSearch) || $0.driver.localizedCaseInsensitiveContains(networkSearch)
        }
        return VStack(spacing: 10) {
            HStack(spacing: 10) {
                MacInlineSearchField(
                    text: $networkSearch,
                    prompt: L10n.string("container.network.search"),
                    height: 36,
                    bindsCommandF: false
                )
                .frame(maxWidth: 300)
                Spacer()
                Button(L10n.string("ui.2f9daa828907b93f"), role: .destructive) { confirmsNetworkDelete = true }
                    .disabled(!model.canDeleteNetworks)
                Button {
                    showsCreateNetwork = true
                } label: {
                    Label(L10n.string("ui.bbb95fc4344b8391"), systemImage: "plus")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
            }
            List(networks, selection: $model.networkSelection) { network in
                DisclosureGroup {
                    ContainerNetworkDetailsView(network: network)
                        .padding(.top, 8)
                } label: {
                HStack {
                    Image(systemName: "network").foregroundStyle(.green)
                    Text(network.name).fontWeight(.medium)
                    Text(network.driver).foregroundStyle(.secondary)
                    Spacer()
                    Text(L10n.string("ui.9e93c07975ef7973", String(describing: network.connectedContainerCount)))
                        .foregroundStyle(.secondary)
                    if !["host", "none"].contains(network.name) {
                        Button(L10n.string("container.network.members.action")) {
                            activeSheet = .networkMembers(network: network)
                        }
                        .controlSize(.small)
                    }
                }
                }
                .macDataRowSurface()
                .tag(network.id)
            }
            .listStyle(.inset)
            .overlay {
                if networks.isEmpty {
                    EmptyServiceState(title: L10n.string("container.section.empty"), message: L10n.string(networkSearch.isEmpty ? "container.section.empty.message" : "container.filter.empty"), icon: "network")
                }
            }
        }
    }

    private var projectList: some View {
        VStack(spacing: 10) {
            HStack {
                Spacer()
                Button {
                    activeSheet = .createProject
                } label: {
                    Label(L10n.string("container.project.action.create"), systemImage: "plus")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
            }
            List(model.containers?.projects ?? []) { project in
                HStack {
                    StatusDot(status: project.status)
                    Text(project.name).fontWeight(.medium)
                    Spacer()
                    Text(L10n.string("ui.9e93c07975ef7973", String(describing: project.containerCount))).foregroundStyle(.secondary)
                    Text(ServiceFormat.status(project.status)).foregroundStyle(.secondary)
                    Button(L10n.string("container.project.action.open")) {
                        activeSheet = .projectDetail(id: project.id)
                    }
                    .controlSize(.small)
                }
                .macDataRowSurface()
            }
            .listStyle(.inset)
            .overlay {
                if model.containers?.projects.isEmpty == true {
                    EmptyServiceState(title: L10n.string("container.section.empty"), message: L10n.string("container.section.empty.message"), icon: "square.grid.2x2")
                }
            }
        }
    }

    private func eventList(_ events: [ServiceEvent]) -> some View {
        VStack(spacing: 10) {
            HStack {
                Spacer()
                Button(L10n.string("container.events.export_csv")) {
                    Task { await exportActivityLogs(format: "csv") }
                }
                Button(L10n.string("container.events.export_html")) {
                    Task { await exportActivityLogs(format: "html") }
                }
            }
            ServiceEventLogView(
                events: events,
                selectedLevel: $logLevel,
                searchText: $logSearch,
                levelLabel: L10n.string("container.logs.level"),
                searchPrompt: L10n.string("container.logs.search"),
                emptyTitle: L10n.string("container.section.empty"),
                emptyMessage: L10n.string("container.logs.empty"),
                filteredEmptyTitle: L10n.string("container.section.empty"),
                filteredEmptyMessage: L10n.string("container.filter.empty")
            )
        }
    }

    private func exportActivityLogs(format: String) async {
        do {
            let data = try await model.exportContainerActivityLogs(format: format, level: logLevel, keyword: logSearch)
            let panel = NSSavePanel()
            panel.nameFieldStringValue = "container-manager-logs.\(format)"
            if panel.runModal() == .OK, let url = panel.url {
                try data.write(to: url, options: .atomic)
                model.message = L10n.string("container.toast.exported")
                model.messageIsError = false
            }
        } catch {
            model.show(error)
        }
    }
}

/// 容器与虚拟机共享的日志筛选与列表视图：筛选条、列头和行卡片严格对齐，并提供语义化日志级别徽章。
private struct ServiceEventLogView: View {
    @Environment(\.colorScheme) private var scheme
    let events: [ServiceEvent]
    @Binding var selectedLevel: String?
    @Binding var searchText: String
    let levelLabel: String
    let searchPrompt: String
    let emptyTitle: String
    let emptyMessage: String
    let filteredEmptyTitle: String
    let filteredEmptyMessage: String
    var isLoading = false

    private var availableLevels: [String] {
        Array(Set(events.map(\.level))).sorted()
    }

    private var filteredEvents: [ServiceEvent] {
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        return events.filter { event in
            let matchesLevel = selectedLevel == nil || event.level == selectedLevel
            guard matchesLevel, !query.isEmpty else { return matchesLevel }
            return event.message.localizedCaseInsensitiveContains(query)
                || event.level.localizedCaseInsensitiveContains(query)
                || Self.localizedLevel(event.level).localizedCaseInsensitiveContains(query)
                || event.user?.localizedCaseInsensitiveContains(query) == true
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Picker(levelLabel, selection: $selectedLevel) {
                    Text(L10n.string("ui.5c55a67935af8f45")).tag(String?.none)
                    ForEach(availableLevels, id: \.self) { level in
                        Text(Self.localizedLevel(level)).tag(Optional(level))
                    }
                }
                .labelsHidden()
                .fixedSize()
                .macFilterControl(height: 34)

                MacInlineSearchField(
                    text: $searchText,
                    prompt: searchPrompt,
                    height: 34,
                    bindsCommandF: false
                )
                .frame(maxWidth: 320)

                Spacer(minLength: 12)

                Text(L10n.string("ui.08f9603e78071336", String(filteredEvents.count)))
                    .font(.callout)
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
                    .accessibilityLabel(L10n.string("ui.0c920203a10756c5", String(filteredEvents.count)))
            }

            HStack(spacing: 12) {
                Text(L10n.string("container.logs.time"))
                    .frame(width: 168, alignment: .leading)
                Text(L10n.string("container.logs.level"))
                    .frame(width: 72, alignment: .leading)
                Text(L10n.string("container.logs.user"))
                    .frame(width: 116, alignment: .leading)
                Text(L10n.string("container.logs.event"))
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .font(.caption.weight(.medium))
            .foregroundStyle(.secondary)
            .padding(.horizontal, 12)

            List(filteredEvents) { event in
                HStack(alignment: .top, spacing: 12) {
                    Text(
                        event.timestamp?.formatted(
                            .dateTime.year().month().day().hour().minute().second().locale(L10n.locale)
                        ) ?? "—"
                    )
                    .foregroundStyle(.secondary)
                    .monospacedDigit()
                    .frame(width: 168, alignment: .leading)

                    levelBadge(for: event.level)
                        .frame(width: 72, alignment: .leading)

                    Text(event.user ?? "—")
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .frame(width: 116, alignment: .leading)

                    Text(event.message)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .font(.callout)
                .frame(maxWidth: .infinity, alignment: .leading)
                .macDataRowSurface()
                .listRowInsets(EdgeInsets(top: 4, leading: 0, bottom: 4, trailing: 0))
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
            .overlay {
                if filteredEvents.isEmpty && !isLoading {
                    EmptyServiceState(
                        title: events.isEmpty ? emptyTitle : filteredEmptyTitle,
                        message: events.isEmpty ? emptyMessage : filteredEmptyMessage,
                        icon: "list.bullet.rectangle"
                    )
                }
            }
        }
    }

    private func levelBadge(for level: String) -> some View {
        let severity = Self.severity(of: level)
        let foreground: Color
        let background: Color
        switch severity {
        case .error:
            foreground = scheme == .dark ? Color(red: 1.0, green: 0.48, blue: 0.48) : Color(red: 0.78, green: 0.14, blue: 0.14)
            background = Color.red.opacity(scheme == .dark ? 0.18 : 0.11)
        case .warning:
            foreground = scheme == .dark ? Color(red: 1.0, green: 0.72, blue: 0.34) : Color(red: 0.74, green: 0.40, blue: 0.04)
            background = Color.orange.opacity(scheme == .dark ? 0.18 : 0.12)
        case .info:
            foreground = MacAppearancePalette.adaptiveAccentText
            background = MacAppearancePalette.adaptiveAccentText.opacity(scheme == .dark ? 0.15 : 0.11)
        case .other:
            foreground = .secondary
            background = Color.primary.opacity(0.08)
        }
        return Text(Self.localizedLevel(level))
            .font(.caption.weight(.semibold))
            .foregroundStyle(foreground)
            .padding(.horizontal, 8)
            .padding(.vertical, 2.5)
            .background(background, in: Capsule())
            .lineLimit(1)
    }

    private enum Severity {
        case info, warning, error, other
    }

    private static func severity(of level: String) -> Severity {
        let normalized = level.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if ["err", "error", "fatal", "critical", "crit", "emerg", "alert"].contains(normalized)
            || normalized.contains("error")
            || level.contains(L10n.string("ui.0bc1fb72ae1be5c5")) {
            return .error
        }
        if ["warn", "warning"].contains(normalized)
            || normalized.contains("warn")
            || level.contains(L10n.string("ui.a8b7a4480407ac8a")) {
            return .warning
        }
        if ["info", "information", "notice"].contains(normalized) {
            return .info
        }
        return .other
    }

    static func localizedLevel(_ level: String) -> String {
        switch severity(of: level) {
        case .info: L10n.string("container.logs.info")
        case .warning: L10n.string("container.logs.warning")
        case .error: L10n.string("container.logs.error")
        case .other: level
        }
    }
}

/// 只展示已读取的网络详情，不提供配置修改入口；缺失字段不推断为关闭或空列表。
struct ContainerNetworkDetailsView: View {
    let network: ContainerNetwork

    var body: some View {
        Grid(alignment: .leading, horizontalSpacing: 24, verticalSpacing: 10) {
            if let subnet = network.subnet, !subnet.isEmpty {
                GridRow {
                    Text(L10n.string("container.network.subnet")).foregroundStyle(.secondary)
                    Text(subnet).textSelection(.enabled)
                }
            }
            if let gateway = network.gateway, !gateway.isEmpty {
                GridRow {
                    Text(L10n.string("container.network.gateway")).foregroundStyle(.secondary)
                    Text(gateway).textSelection(.enabled)
                }
            }
            GridRow {
                Text(L10n.string("container.network.ipv6")).foregroundStyle(.secondary)
                Text(L10n.string(network.isIPv6Enabled.map { $0 ? "container.network.enabled" : "container.network.disabled" } ?? "container.network.notProvided"))
            }
            GridRow(alignment: .top) {
                Text(L10n.string("container.network.containers")).foregroundStyle(.secondary)
                if let names = network.connectedContainerNames {
                    if names.isEmpty {
                        Text(L10n.string("container.network.noneConnected")).foregroundStyle(.secondary)
                    } else {
                        VStack(alignment: .leading, spacing: 6) {
                            ForEach(names, id: \.self) { name in
                                Text(name).textSelection(.enabled)
                            }
                        }
                    }
                } else {
                    Text(L10n.string("container.network.notProvided")).foregroundStyle(.secondary)
                }
            }
        }
        .font(.callout)
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

private struct VirtualMachineManagerView: View {
    enum ProtectionPane: String, CaseIterable, Identifiable {
        case plans
        case schedules
        case retentions

        var id: Self { self }
        var title: String {
            switch self {
            case .plans: L10n.string("ui.677050193f34702b")
            case .schedules: L10n.string("ui.457b5e7e319ab16a")
            case .retentions: L10n.string("ui.00213c7f272b9a59")
            }
        }
    }

    @Bindable var model: ServiceManagementModel
    let pane: VirtualMachineManagerPane
    let onSelectPane: @MainActor @Sendable (VirtualMachineManagerPane) -> Void
    @State private var protectionPane: ProtectionPane = .plans
    @State private var pendingPowerAction: VirtualMachinePowerAction?
    @State private var pendingPowerIDs: [String] = []
    @State private var confirmsDelete = false
    @State private var confirmsNetworkDelete = false
    @State private var confirmsImageDelete = false
    @State private var deletingImage: VirtualizationResource?
    @State private var showsCreation = false
    @State private var editingMachine: VirtualMachine?
    @State private var editingNetwork: VirtualizationResource?
    @State private var activeVmmSheet: VirtualMachineActiveSheet?
    @State private var clusterSummary: VirtualMachineClusterSummary?
    @State private var forceResetTarget: VirtualMachine?
    @State private var logSearch = ""
    @State private var logLevel: String?
    @State private var consoleWindowController: VirtualMachineConsoleWindowController?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ServiceHeader(
                title: L10n.string("ui.80c43bd2481c9580"),
                subtitle: L10n.string("ui.c7892f3db4ba87d6", String(describing: model.virtualMachines?.machines.count ?? 0)),
                isLoading: model.isLoading
            ) { Task { await model.activate(.virtualMachines, force: true) } }
            MacPageTabs(options: VirtualMachineManagerPane.allCases, selection: paneSelection, title: { $0.title })
                .padding(.horizontal, 20)
                .padding(.vertical, 10)
                .background(MacGlassSurface(role: .toolbar))
            Divider()

            Group {
            switch pane {
            case .machines: machineList
            case .hosts:
                resourceList(
                    model.virtualMachines?.hosts ?? [],
                    icon: "server.rack",
                    section: .hosts
                )
            case .storages:
                resourceList(
                    model.virtualMachines?.storages ?? [],
                    icon: "internaldrive",
                    section: .storages
                )
            case .networks: networkList
            case .images: imageList
            case .protection: protectionView
            case .events: eventList
            }
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
        }
        .confirmationDialog(
            powerConfirmationTitle,
            isPresented: Binding(
                get: { pendingPowerAction != nil },
                set: { if !$0 { pendingPowerAction = nil } }
            )
        ) {
            Button(powerConfirmationButton, role: pendingPowerAction == .powerOff ? .destructive : nil) {
                guard let action = pendingPowerAction else { return }
                let ids = pendingPowerIDs
                pendingPowerAction = nil
                Task { await model.controlVirtualMachines(action, confirmedIDs: ids) }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { pendingPowerAction = nil }
        } message: {
            Text(powerConfirmationMessage)
        }
        .confirmationDialog(L10n.string("ui.ad40eb8a01cc6468"), isPresented: $confirmsDelete) {
            Button(L10n.string("ui.09c9bbb37a697b22"), role: .destructive) {
                Task { await model.deleteVirtualMachines() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("ui.67d3d2f7145c7bb6"))
        }
        .confirmationDialog(L10n.string("ui.ee4929b66715cd3c"), isPresented: $confirmsNetworkDelete) {
            Button(L10n.string("ui.8e3a6be52ed69dde"), role: .destructive) {
                Task { await model.deleteVirtualMachineNetworks() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("ui.1f42dd983ef3248f"))
        }
        .confirmationDialog(
            deletingImage != nil
                ? L10n.string("image.delete.confirm", deletingImage?.name ?? "")
                : L10n.string("ui.08e648b8e120039f"),
            isPresented: Binding(
                get: { confirmsImageDelete || deletingImage != nil },
                set: { if !$0 { confirmsImageDelete = false; deletingImage = nil } }
            )
        ) {
            Button(L10n.string("ui.17f38b5ced278466"), role: .destructive) {
                if let image = deletingImage {
                    model.virtualMachineImageSelection = [image.id]
                }
                deletingImage = nil
                confirmsImageDelete = false
                Task { await model.deleteVirtualMachineImages() }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {
                deletingImage = nil
                confirmsImageDelete = false
            }
        } message: {
            if let image = deletingImage {
                Text(L10n.string("ui.1ac52411484d9eb2", String(describing: image.name)))
            } else {
                Text(L10n.string("ui.44af5924ab3698a1"))
            }
        }
        .macSheet(isPresented: $showsCreation) {
            CreateVirtualMachineSheet(
                snapshot: model.virtualMachines,
                submit: { await model.createVirtualMachine($0) }
            )
        }
        .macSheet(item: $editingMachine) { machine in
            EditVirtualMachineSheet(
                machine: machine,
                submit: { await model.updateVirtualMachine(id: machine.id, configuration: $0) }
            )
        }
        .macSheet(item: $editingNetwork) { network in
            EditVirtualMachineNetworkSheet(
                network: network,
                submit: {
                    await model.updateVirtualMachineNetwork(
                        id: network.id,
                        configuration: $0
                    )
                }
            )
        }
        .sheet(item: $activeVmmSheet) { sheet in
            VirtualMachineActiveSheetContent(model: model, sheet: sheet)
        }
        .confirmationDialog(
            L10n.string("vmm.confirm.force_reset.title"),
            isPresented: Binding(get: { forceResetTarget != nil }, set: { if !$0 { forceResetTarget = nil } })
        ) {
            Button(L10n.string("vmm.action.force_reset"), role: .destructive) {
                if let target = forceResetTarget {
                    forceResetTarget = nil
                    Task { await model.forceResetVmmMachine(guestID: target.id) }
                }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { forceResetTarget = nil }
        } message: {
            Text(L10n.string("vmm.confirm.force_reset.message", forceResetTarget?.name ?? ""))
        }
        .task {
            clusterSummary = await model.loadVmmClusterSummary()
        }
        .onChange(of: model.virtualMachines?.machines) { _, _ in
            Task { clusterSummary = await model.loadVmmClusterSummary() }
        }
    }

    private var paneSelection: Binding<VirtualMachineManagerPane> {
        Binding(
            get: { pane },
            set: { pane in
                Task { @MainActor in onSelectPane(pane) }
            }
        )
    }

    private var machineList: some View {
        VStack(spacing: 10) {
            if let clusterSummary {
                VirtualMachineClusterStrip(summary: clusterSummary)
            }
            HStack {
                Button {
                    showsCreation = true
                } label: {
                    Label(L10n.string("ui.50ef2f4cf6a46924"), systemImage: "plus")
                }
                .keyboardShortcut("n", modifiers: .command)
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(
                    model.isPerformingAction
                        || model.virtualMachines?.storages.isEmpty != false
                        || model.virtualMachines?.networks.isEmpty != false
                )
                Button {
                    editingMachine = selectedMachine
                } label: {
                    Label(L10n.string("ui.37090f45651676fc"), systemImage: "slider.horizontal.3")
                }
                .disabled(selectedMachine == nil || model.isPerformingAction)
                Button {
                    guard let machine = selectedMachine else { return }
                    if let consoleWindowController, consoleWindowController.machineID == machine.id {
                        consoleWindowController.show()
                        return
                    }
                    consoleWindowController?.close()
                    Task {
                        guard let session = await model.openVirtualMachineConsole(id: machine.id) else {
                            return
                        }
                        let controller = VirtualMachineConsoleWindowController(
                            machineID: machine.id, machineName: machine.name,
                            session: session
                        )
                        controller.onClose = {
                            model.releaseConsole(session.id)
                            consoleWindowController = nil
                        }
                        guard model.registerConsoleWindow(session, close: { controller.close() }) else { return }
                        consoleWindowController = controller
                        controller.show()
                    }
                } label: {
                    Label(L10n.string("ui.678b783fb578172b"), systemImage: "display")
                }
                .keyboardShortcut("r", modifiers: [.command, .shift])
                .disabled(
                    selectedMachine == nil
                        || selectedMachine.map { !isRunning($0.status) } == true
                        || model.isPerformingAction
                )
                Divider().frame(height: 18)
                let selectedMachines = (model.virtualMachines?.machines ?? []).filter { model.virtualMachineSelection.contains($0.id) }
                let hasStoppedVM = selectedMachines.contains { !isRunning($0.status) }
                let hasRunningVM = selectedMachines.contains { isRunning($0.status) }
                Button(L10n.string("ui.56410fc65314dfb5")) { confirmPowerAction(.powerOn) }
                    .disabled(!hasStoppedVM || model.isPerformingAction)
                Button(L10n.string("ui.0c6d079c4c60bcf5")) { confirmPowerAction(.shutdown) }
                    .disabled(!hasRunningVM || model.isPerformingAction)
                Menu(L10n.string("ui.38844b135cf70dfc")) {
                    Button(L10n.string("ui.4c7c6cc2eb16ec30")) { confirmPowerAction(.restart) }
                        .disabled(!hasRunningVM)
                    if let single = selectedMachine {
                        Button(L10n.string("vmm.action.force_reset"), role: .destructive) {
                            forceResetTarget = single
                        }
                        .disabled(!isRunning(single.status))
                        Divider()
                        Button(L10n.string("vmm.action.snapshots")) { activeVmmSheet = .snapshots(machine: single) }
                        Button(L10n.string("vmm.action.hardware")) { activeVmmSheet = .hardware(machine: single) }
                        Button(L10n.string("vmm.action.clone")) { activeVmmSheet = .clone(machine: single) }
                        Button(L10n.string("vmm.action.export_ova")) { activeVmmSheet = .exportOVA(machine: single) }
                    }
                    Divider()
                    Button(L10n.string("ui.b775502757e1b262"), role: .destructive) {
                        confirmPowerAction(.powerOff)
                    }
                    .disabled(!hasRunningVM)
                    Button(L10n.string("ui.0552e329ccf875fb"), role: .destructive) { confirmsDelete = true }
                }
                .fixedSize()
                .macFilterControl(height: 36)
                .disabled(model.virtualMachineSelection.isEmpty || model.isPerformingAction)
                Spacer()
            }

            let machines = model.virtualMachines?.machines ?? []
            if machines.isEmpty, !model.isLoading {
                EmptyServiceState(
                    title: L10n.string("ui.7c1ae9a0ba0f3e91"),
                    message: L10n.string("ui.49e52b056f9720b2"),
                    icon: "desktopcomputer"
                )
            } else {
                List(machines, selection: $model.virtualMachineSelection) { machine in
                    HStack(spacing: 12) {
                        Image(systemName: "desktopcomputer")
                            .font(.title2)
                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                            .frame(width: 42, height: 42)
                            .background(Color.accentColor.opacity(0.08), in: RoundedRectangle(cornerRadius: 10))
                            .accessibilityHidden(true)
                        StatusDot(status: machine.status)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(machine.name).fontWeight(.medium)
                            Text(machine.host ?? L10n.string("ui.1f7269533836a148"))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if let cpu = machine.cpuCount { Text(L10n.string("ui.4e1409633e0962fd", String(describing: cpu))) }
                        if let memory = machine.memoryBytes { Text(ServiceFormat.bytes(memory)) }
                        Text(ServiceFormat.status(machine.status)).foregroundStyle(.secondary)
                    }
                    .font(.callout)
                    .macDataRowSurface()
                    .contextMenu {
                        if isRunning(machine.status) {
                            Button(L10n.string("ui.0c6d079c4c60bcf5")) {
                                model.virtualMachineSelection = [machine.id]
                                confirmPowerAction(.shutdown)
                            }
                            Button(L10n.string("ui.4c7c6cc2eb16ec30")) {
                                model.virtualMachineSelection = [machine.id]
                                confirmPowerAction(.restart)
                            }
                        } else {
                            Button(L10n.string("ui.56410fc65314dfb5")) {
                                model.virtualMachineSelection = [machine.id]
                                confirmPowerAction(.powerOn)
                            }
                        }
                        Button(L10n.string("ui.37090f45651676fc")) {
                            model.virtualMachineSelection = [machine.id]
                            editingMachine = machine
                        }
                        Divider()
                        Button(L10n.string("vmm.action.snapshots")) { activeVmmSheet = .snapshots(machine: machine) }
                        Button(L10n.string("vmm.action.hardware")) { activeVmmSheet = .hardware(machine: machine) }
                        Button(L10n.string("vmm.action.clone")) { activeVmmSheet = .clone(machine: machine) }
                        Button(L10n.string("vmm.action.export_ova")) { activeVmmSheet = .exportOVA(machine: machine) }
                    }
                    .tag(machine.id)
                    .listRowSeparator(.hidden)
                    .listRowBackground(Color.clear)
                }
                .listStyle(.inset)
            }
        }
    }

    private var selectedMachine: VirtualMachine? {
        guard model.virtualMachineSelection.count == 1,
              let id = model.virtualMachineSelection.first else {
            return nil
        }
        return model.virtualMachines?.machines.first(where: { $0.id == id })
    }

    private func isRunning(_ status: String) -> Bool {
        ["running", "started", "up", "online"].contains(status.lowercased())
    }

    private func resourceList(
        _ resources: [VirtualizationResource],
        icon: String,
        section: VirtualMachineManagerSection? = nil
    ) -> some View {
        Group {
            if let section, isUnavailable(section) {
                unavailableState(icon: icon)
            } else if resources.isEmpty, !model.isLoading {
                EmptyServiceState(
                    title: L10n.string("ui.193f5172b1a610e3"),
                    message: L10n.string("ui.eb8c045aa9ca1324"),
                    icon: icon
                )
            } else {
                List(resources) { resource in
                    HStack {
                        Image(systemName: icon).foregroundStyle(.indigo)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(resource.name).fontWeight(.medium)
                            if let detail = resource.detail {
                                Text(detail).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        Spacer()
                        if let allocated = resource.allocatedBytes, let capacity = resource.capacityBytes, capacity > 0 {
                            VStack(alignment: .trailing, spacing: 3) {
                                Text("\(ServiceFormat.bytes(allocated)) / \(ServiceFormat.bytes(capacity))")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                ProgressView(value: min(1.0, Double(allocated) / Double(capacity)))
                                    .frame(width: 110)
                            }
                        }
                        if let status = resource.status {
                            Text(ServiceFormat.status(status)).foregroundStyle(.secondary)
                        }
                    }
                    .macDataRowSurface()
                }
                .listStyle(.inset)
            }
        }
    }

    private var networkList: some View {
        VStack(spacing: 10) {
            HStack {
                Button {
                    activeVmmSheet = .createNetwork
                } label: {
                    Label(L10n.string("vmm.action.create_network"), systemImage: "plus")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(model.isPerformingAction)
                Button {
                    editingNetwork = selectedNetwork
                } label: {
                    Label(L10n.string("ui.37090f45651676fc"), systemImage: "pencil")
                }
                .disabled(selectedNetwork == nil || model.isPerformingAction)
                Button(role: .destructive) {
                    confirmsNetworkDelete = true
                } label: {
                    Label(L10n.string("ui.2f9daa828907b93f"), systemImage: "trash")
                }
                .disabled(
                    model.virtualMachineNetworkSelection.isEmpty
                        || model.isPerformingAction
                )
                Spacer()
            }

            if isUnavailable(.networks) {
                unavailableState(icon: "network")
            } else {
                selectableResourceList(
                    model.virtualMachines?.networks ?? [],
                    selection: $model.virtualMachineNetworkSelection,
                    icon: "network",
                    emptyMessage: L10n.string("ui.61feec1ad1dfaeaa")
                )
            }
        }
    }

    private var imageList: some View {
        VStack(spacing: 10) {
            HStack {
                Button {
                    activeVmmSheet = .importImage
                } label: {
                    Label(L10n.string("vmm.action.import_image"), systemImage: "square.and.arrow.down")
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(model.isPerformingAction || model.virtualMachines?.storages.isEmpty != false)
                Spacer()
            }
            if isUnavailable(.images) {
                unavailableState(icon: "opticaldisc")
            } else {
                selectableResourceList(
                    model.virtualMachines?.images ?? [],
                    selection: $model.virtualMachineImageSelection,
                    icon: "opticaldisc",
                    emptyMessage: L10n.string("ui.1f0117cd8f4f1c48"),
                    onDelete: { resource in
                        deletingImage = resource
                        model.virtualMachineImageSelection = [resource.id]
                        confirmsImageDelete = true
                    }
                )
            }
        }
    }

    private func selectableResourceList(
        _ resources: [VirtualizationResource],
        selection: Binding<Set<String>>,
        icon: String,
        emptyMessage: String,
        onDelete: ((VirtualizationResource) -> Void)? = nil
    ) -> some View {
        Group {
            if resources.isEmpty, !model.isLoading {
                EmptyServiceState(
                    title: L10n.string("ui.193f5172b1a610e3"),
                    message: emptyMessage,
                    icon: icon
                )
            } else {
                List(resources, selection: selection) { resource in
                    HStack {
                        Image(systemName: icon)
                            .foregroundStyle(.indigo)
                            .accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(resource.name).fontWeight(.medium)
                            if let detail = resource.detail {
                                Text(detail)
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                        }
                        Spacer()
                        if let status = resource.status {
                            Text(ServiceFormat.status(status))
                                .foregroundStyle(.secondary)
                        }
                        if let onDelete {
                            Button(role: .destructive) {
                                onDelete(resource)
                            } label: {
                                Label(L10n.string("ui.2f9daa828907b93f"), systemImage: "trash")
                            }
                            .buttonStyle(.borderless)
                            .disabled(model.isPerformingAction)
                            .help(L10n.string("ui.917a7a94b8712191"))
                        }
                    }
                    .font(.callout)
                    .macDataRowSurface()
                    .tag(resource.id)
                    .contextMenu {
                        if let onDelete {
                            Button(role: .destructive) {
                                onDelete(resource)
                            } label: {
                                Label(L10n.string("ui.2f9daa828907b93f"), systemImage: "trash")
                            }
                        }
                    }
                }
                .listStyle(.inset)
            }
        }
    }

    private var selectedNetwork: VirtualizationResource? {
        guard model.virtualMachineNetworkSelection.count == 1,
              let id = model.virtualMachineNetworkSelection.first else {
            return nil
        }
        return model.virtualMachines?.networks.first(where: { $0.id == id })
    }

    private var protectionView: some View {
        VStack(alignment: .leading, spacing: 10) {
            MacPageTabs(options: ProtectionPane.allCases, selection: $protectionPane, title: { $0.title })
            .frame(maxWidth: 420, alignment: .leading)

            if isUnavailable(.protection) {
                unavailableState(icon: "shield.checkered")
            } else {
                switch protectionPane {
                case .plans:
                    resourceList(
                        model.virtualMachines?.protectionPlans ?? [],
                        icon: "shield.checkered"
                    )
                case .schedules:
                    resourceList(
                        model.virtualMachines?.protectionSchedulePolicies ?? [],
                        icon: "calendar.badge.clock"
                    )
                case .retentions:
                    resourceList(
                        model.virtualMachines?.protectionRetentionPolicies ?? [],
                        icon: "clock.arrow.circlepath"
                    )
                }
            }
        }
    }

    @ViewBuilder
    private var eventList: some View {
        if isUnavailable(.logs) {
            unavailableState(icon: "list.bullet.rectangle")
        } else {
            ServiceEventLogView(
                events: model.virtualMachines?.events ?? [],
                selectedLevel: $logLevel,
                searchText: $logSearch,
                levelLabel: L10n.string("ui.3d9d02e83d396eb7"),
                searchPrompt: L10n.string("ui.1b9b75f51d2061d7"),
                emptyTitle: L10n.string("ui.dcb3b8dbca4fe140"),
                emptyMessage: L10n.string("ui.ecf80647b8e4391b"),
                filteredEmptyTitle: L10n.string("ui.865c08a7984a645c"),
                filteredEmptyMessage: L10n.string("ui.3304fa471bdc74d4"),
                isLoading: model.isLoading
            )
        }
    }

    private func isUnavailable(_ section: VirtualMachineManagerSection) -> Bool {
        model.virtualMachines?.unavailableSections.contains(section) == true
    }

    private func unavailableState(icon: String) -> some View {
        VStack(spacing: 12) {
            EmptyServiceState(
                title: L10n.string("ui.109cd48ec39191ef"),
                message: L10n.string("ui.c092d7f7594f314f"),
                icon: icon
            )
            Button(L10n.string("ui.7bdd5ce1e298a972")) {
                Task { await model.activate(.virtualMachines, force: true) }
            }
            .disabled(model.isLoading)
        }
    }

    private func confirmPowerAction(_ action: VirtualMachinePowerAction) {
        // 确认绑定当时选择，弹窗期间的新选择不得扩大操作范围。
        pendingPowerIDs = model.virtualMachineSelection.sorted()
        pendingPowerAction = action
    }

    private var powerConfirmationTitle: String {
        switch pendingPowerAction {
        case .powerOn: L10n.string("ui.5999db1c5bcd59ea")
        case .shutdown: L10n.string("ui.77e0d3de8918fc1e")
        case .powerOff: L10n.string("ui.755b142b5e3f542b")
        case .restart: L10n.string("ui.88568c6d970bcb8c")
        case nil: ""
        }
    }

    private var powerConfirmationButton: String {
        switch pendingPowerAction {
        case .powerOn: L10n.string("ui.56410fc65314dfb5")
        case .shutdown: L10n.string("ui.0c6d079c4c60bcf5")
        case .powerOff: L10n.string("ui.95e6d4dab18115c2")
        case .restart: L10n.string("ui.4c7c6cc2eb16ec30")
        case nil: ""
        }
    }

    private var powerConfirmationMessage: String {
        pendingPowerAction == .powerOff
            ? L10n.string("ui.5657849d1aaa3d79")
            : L10n.string("ui.105effc619602b8b")
    }
}

struct EditVirtualMachineNetworkSheet: View {
    let network: VirtualizationResource
    let submit: (VirtualMachineNetworkUpdate) async -> Bool
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var isSaving = false

    init(
        network: VirtualizationResource,
        submit: @escaping (VirtualMachineNetworkUpdate) async -> Bool
    ) {
        self.network = network
        self.submit = submit
        _name = State(initialValue: network.name)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text(L10n.string("ui.d1650277320baac5"))
                .font(.title2.bold())
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(14)
                .background(MacGlassSurface(role: .toolbar).clipShape(RoundedRectangle(cornerRadius: 12)))
            Form {
                TextField(L10n.string("ui.d44e9b3d3b31d37b"), text: $name)
                    .textFieldStyle(.roundedBorder)
            }
            Text(L10n.string("ui.cfef0ea3f7b9cf6a"))
                .font(.callout)
                .foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button(isSaving ? L10n.string("ui.6bdb4435095e5d28") : L10n.string("ui.a3030bf8f16dc63c")) {
                    isSaving = true
                    Task {
                        let succeeded = await submit(
                            VirtualMachineNetworkUpdate(
                                name: name.trimmingCharacters(in: .whitespacesAndNewlines)
                            )
                        )
                        isSaving = false
                        if succeeded { dismiss() }
                    }
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(
                    isSaving
                        || name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                )
            }
            .buttonStyle(MacToolbarButtonStyle())
        }
        .padding(24)
        .frame(width: 440)
        .fillsAvailableContentArea(alignment: .topLeading)
        .background(MacGlassSurface(role: .sidebar))
        .interactiveDismissDisabled(isSaving)
    }
}

struct CreateVirtualMachineSheet: View {
    let snapshot: VirtualMachineManagerSnapshot?
    let submit: (VirtualMachineCreation) async -> Bool
    @Environment(\.dismiss) private var dismiss
    @State private var step = 0
    @State private var name = ""
    @State private var operatingSystem: VirtualMachineOperatingSystem = .linux
    @State private var description = ""
    @State private var cpuCount = 2
    @State private var memoryGiB = 2
    @State private var diskGiB = 20
    @State private var storageID = ""
    @State private var networkID = ""
    @State private var imageID = ""
    @State private var firmware: VirtualMachineFirmware = .legacy
    @State private var startupBehavior = VirtualMachineStartupBehavior.off
    @State private var powerOnAfterCreation = false
    @State private var confirmsCreation = false
    @State private var isSubmitting = false

    private let stepTitles = [L10n.string("ui.e8df058725699a17"), L10n.string("ui.2c37d50911e8f6fa"), L10n.string("ui.3933d78a8f0d2181")]

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text(L10n.string("ui.5f2c0e533b04bbb4")).font(.title2.weight(.semibold))
                    Text(L10n.string("ui.823c07fbeb2b65e1", String(describing: step + 1), String(describing: stepTitles.count), String(describing: stepTitles[step])))
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                ProgressView(value: Double(step + 1), total: Double(stepTitles.count))
                    .frame(width: 180)
                    .accessibilityLabel(L10n.string("ui.a7bed16ef55763e1"))
                    .accessibilityValue(L10n.string("ui.161a76ddf252f824", String(describing: step + 1), String(describing: stepTitles.count)))
            }
            .padding(20)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            Form {
                switch step {
                case 0:
                    Section(L10n.string("ui.f3fb4b3a41570007")) {
                        TextField(L10n.string("ui.d44e9b3d3b31d37b"), text: $name)
                            .accessibilityHint(L10n.string("ui.90461e9bf1e3bc09"))
                        Picker(L10n.string("ui.360480034cc3e9d3"), selection: $operatingSystem) {
                            Text(L10n.string("operating_system.windows")).tag(VirtualMachineOperatingSystem.windows)
                            Text(L10n.string("operating_system.linux")).tag(VirtualMachineOperatingSystem.linux)
                            Text(L10n.string("ui.d2909f1647e7c891")).tag(VirtualMachineOperatingSystem.other)
                        }
                        TextField(L10n.string("ui.19ad97a6aca8b249"), text: $description, axis: .vertical)
                            .lineLimit(2...4)
                    }
                case 1:
                    Section(L10n.string("ui.7f5cc0a851ac4208")) {
                        Stepper(L10n.string("ui.bb5b9e48a5da55ca", String(describing: cpuCount)), value: $cpuCount, in: 1...64)
                        Stepper(L10n.string("ui.66c70ccb2d262130", String(describing: memoryGiB)), value: $memoryGiB, in: 1...1_024)
                        Text(L10n.string("ui.67ade39ec6c1f46b"))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                default:
                    Section(L10n.string("ui.8abdc8d4e6d8a103")) {
                        Picker(L10n.string("ui.26de3dd933ce00e3"), selection: $storageID) {
                            ForEach(snapshot?.storages ?? []) { resource in
                                Text(resource.name).tag(resource.id)
                            }
                        }
                        Stepper(L10n.string("ui.7c6d6431eee3c5ee", String(describing: diskGiB)), value: $diskGiB, in: 10...1_048_576)
                        Picker(L10n.string("ui.97b31b5d63f57e51"), selection: $networkID) {
                            ForEach(snapshot?.networks ?? []) { resource in
                                Text(resource.name).tag(resource.id)
                            }
                        }
                    }
                    Section(L10n.string("ui.56410fc65314dfb5")) {
                        Picker(L10n.string("ui.7aa6fa597cb79db4"), selection: $imageID) {
                            Text(L10n.string("ui.7edc5052876d6c37")).tag("")
                            ForEach(snapshot?.images ?? []) { resource in
                                Text(resource.name).tag(resource.id)
                            }
                        }
                        Picker(L10n.string("ui.a981c51cd86afd77"), selection: $firmware) {
                            Text(L10n.string("firmware.legacy_bios")).tag(VirtualMachineFirmware.legacy)
                            Text(L10n.string("firmware.uefi")).tag(VirtualMachineFirmware.uefi)
                        }
                        Picker(L10n.string("virtual-machine.startup.title"), selection: $startupBehavior) {
                            ForEach(VirtualMachineStartupBehavior.allCases, id: \.self) { behavior in
                                Text(L10n.string(behavior.localizationKey)).tag(behavior)
                            }
                        }
                        Toggle(L10n.string("ui.e6f251f0421991aa"), isOn: $powerOnAfterCreation)
                    }
                }
            }
            .formStyle(.grouped)
            .macThemedScrollContent()
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            Divider()

            HStack {
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Spacer()
                if step > 0 {
                    Button(L10n.string("ui.da336fdc0dbd1818")) { step -= 1 }
                        .disabled(isSubmitting)
                }
                if step < stepTitles.count - 1 {
                    Button(L10n.string("ui.acfc4e74a650e7df")) { step += 1 }
                        .buttonStyle(MacToolbarButtonStyle(prominent: true))
                        .keyboardShortcut(.defaultAction)
                        .disabled(!canContinue || isSubmitting)
                } else {
                    Button {
                        confirmsCreation = true
                    } label: {
                        if isSubmitting {
                            ProgressView().controlSize(.small)
                        } else {
                            Text(L10n.string("ui.0dcae6dc6ec16060"))
                        }
                    }
                    .buttonStyle(MacToolbarButtonStyle(prominent: true))
                    .keyboardShortcut(.defaultAction)
                    .disabled(!canCreate || isSubmitting)
                }
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 620, idealWidth: 680, minHeight: 500, idealHeight: 580)
        .background(MacGlassSurface(role: .sidebar))
        .onAppear {
            storageID = storageID.isEmpty ? snapshot?.storages.first?.id ?? "" : storageID
            networkID = networkID.isEmpty ? snapshot?.networks.first?.id ?? "" : networkID
        }
        .interactiveDismissDisabled(isSubmitting)
        .confirmationDialog(L10n.string("ui.e654f7902a1c46f1"), isPresented: $confirmsCreation) {
            Button(L10n.string("ui.cf9fb1d68001bd37")) {
                Task {
                    isSubmitting = true
                    let succeeded = await submit(configuration)
                    isSubmitting = false
                    if succeeded { dismiss() }
                }
            }
            Button(L10n.string("ui.84eef12f27a433d7"), role: .cancel) {}
        } message: {
            Text(L10n.string("ui.15261cbb837fb193", String(describing: cpuCount), String(describing: memoryGiB), String(describing: diskGiB)))
        }
    }

    private var normalizedName: String {
        name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var canContinue: Bool {
        switch step {
        case 0:
            !normalizedName.isEmpty
                && normalizedName.count <= 255
                && description.count <= 1_024
        default:
            true
        }
    }

    private var canCreate: Bool {
        !normalizedName.isEmpty && !storageID.isEmpty && !networkID.isEmpty
    }

    private var configuration: VirtualMachineCreation {
        VirtualMachineCreation(
            name: normalizedName,
            operatingSystem: operatingSystem,
            storageID: storageID,
            networkID: networkID,
            bootImageID: imageID.isEmpty ? nil : imageID,
            cpuCount: cpuCount,
            memoryMiB: memoryGiB * 1_024,
            diskGiB: diskGiB,
            description: description.trimmingCharacters(in: .whitespacesAndNewlines),
            firmware: firmware,
            powerOnAfterCreation: powerOnAfterCreation,
            startupBehavior: startupBehavior
        )
    }
}

struct EditVirtualMachineSheet: View {
    let machine: VirtualMachine
    let submit: (VirtualMachineUpdate) async -> Bool
    @Environment(\.dismiss) private var dismiss
    @State private var name: String
    @State private var description: String
    @State private var cpuCount: Int
    @State private var memoryGiB: Int
    @State private var priority: Int?
    @State private var startupBehavior: VirtualMachineStartupBehavior?
    @State private var confirmsSave = false
    @State private var isSubmitting = false

    init(
        machine: VirtualMachine,
        submit: @escaping (VirtualMachineUpdate) async -> Bool
    ) {
        self.machine = machine
        self.submit = submit
        _name = State(initialValue: machine.name)
        _description = State(initialValue: machine.description ?? "")
        _cpuCount = State(initialValue: machine.cpuCount ?? 1)
        _memoryGiB = State(
            initialValue: max(1, Int((machine.memoryBytes ?? 1_073_741_824) / 1_073_741_824))
        )
        _priority = State(initialValue: machine.cpuWeight)
        _startupBehavior = State(initialValue: machine.startupBehavior)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 4) {
                Text(L10n.string("ui.3f4bfb5bd8fc2b38")).font(.title2.weight(.semibold))
                Text(machine.name).font(.callout).foregroundStyle(.secondary)
            }
            .padding(20)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            Form {
                Section(L10n.string("ui.40fae00b7c6d8ac0")) {
                    TextField(L10n.string("ui.d44e9b3d3b31d37b"), text: $name)
                    TextField(L10n.string("ui.19ad97a6aca8b249"), text: $description, axis: .vertical)
                        .lineLimit(2...4)
                    Picker(L10n.string("ui.74e92edaaa85d6a3"), selection: $priority) {
                        if machine.cpuWeight == nil {
                            Text(L10n.string("virtual-machine.setting.unknown")).tag(Int?.none)
                        } else if let weight = machine.cpuWeight, ![8, 64, 256, 512, 1024].contains(weight) {
                            Text(L10n.string("virtual-machine.priority.current", String(describing: weight))).tag(Optional(weight))
                        }
                        Text(L10n.string("virtual-machine.priority.low")).tag(Optional(8))
                        Text(L10n.string("virtual-machine.priority.below-normal")).tag(Optional(64))
                        Text(L10n.string("ui.6bea77acefb364ac")).tag(Optional(256))
                        Text(L10n.string("virtual-machine.priority.above-normal")).tag(Optional(512))
                        Text(L10n.string("virtual-machine.priority.high")).tag(Optional(1024))
                    }
                    Picker(L10n.string("virtual-machine.startup.title"), selection: $startupBehavior) {
                        if machine.startupBehavior == nil {
                            Text(L10n.string("virtual-machine.setting.unknown")).tag(VirtualMachineStartupBehavior?.none)
                        }
                        ForEach(VirtualMachineStartupBehavior.allCases, id: \.self) { behavior in
                            Text(L10n.string(behavior.localizationKey)).tag(Optional(behavior))
                        }
                    }
                }
                Section(L10n.string("ui.7f5cc0a851ac4208")) {
                    Stepper(L10n.string("ui.bb5b9e48a5da55ca", String(describing: cpuCount)), value: $cpuCount, in: 1...64)
                        .disabled(isRunning)
                    Stepper(L10n.string("ui.66c70ccb2d262130", String(describing: memoryGiB)), value: $memoryGiB, in: 1...1_024)
                        .disabled(isRunning)
                    if isRunning {
                        Label(
                            L10n.string("ui.b622d3a704e293d5"),
                            systemImage: "info.circle"
                        )
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .accessibilityElement(children: .combine)
                    }
                }
            }
            .formStyle(.grouped)
            .macThemedScrollContent()

            Divider()

            HStack {
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Spacer()
                Button(L10n.string("ui.5eaaf3264a3f652d")) { confirmsSave = true }
                    .buttonStyle(MacToolbarButtonStyle(prominent: true))
                    .keyboardShortcut(.defaultAction)
                    .disabled(!isValid || !hasChanges || isSubmitting)
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 560, idealWidth: 620, minHeight: 460, idealHeight: 520)
        .background(MacGlassSurface(role: .sidebar))
        .interactiveDismissDisabled(isSubmitting)
        .confirmationDialog(L10n.string("ui.ae182336517d15ef"), isPresented: $confirmsSave) {
            Button(L10n.string("ui.991bb7cfe5a81550")) {
                Task {
                    isSubmitting = true
                    let succeeded = await submit(update)
                    isSubmitting = false
                    if succeeded { dismiss() }
                }
            }
            Button(L10n.string("ui.84eef12f27a433d7"), role: .cancel) {}
        } message: {
            Text(isRunning ? L10n.string("ui.d0fcf04434f861fb") : L10n.string("ui.4e02a5a907afb67a"))
        }
    }

    private var isRunning: Bool {
        ["running", "started", "up", "online"].contains(machine.status.lowercased())
    }

    private var normalizedName: String {
        name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isValid: Bool {
        !normalizedName.isEmpty && normalizedName.count <= 255 && description.count <= 1_024
    }

    private var hasChanges: Bool {
        normalizedName != machine.name
            || description != (machine.description ?? "")
            || priority != machine.cpuWeight
            || startupBehavior != machine.startupBehavior
            || (!isRunning && cpuCount != (machine.cpuCount ?? 1))
            || (!isRunning
                && memoryGiB
                    != max(1, Int((machine.memoryBytes ?? 1_073_741_824) / 1_073_741_824)))
    }

    private var update: VirtualMachineUpdate {
        VirtualMachineUpdate(
            name: normalizedName == machine.name ? nil : normalizedName,
            description: description == (machine.description ?? "") ? nil : description,
            cpuCount: !isRunning && cpuCount != (machine.cpuCount ?? 1) ? cpuCount : nil,
            memoryMiB: !isRunning
                && memoryGiB
                    != max(1, Int((machine.memoryBytes ?? 1_073_741_824) / 1_073_741_824))
                ? memoryGiB * 1_024
                : nil,
            cpuWeight: priority == machine.cpuWeight ? nil : priority,
            startupBehavior: startupBehavior == machine.startupBehavior ? nil : startupBehavior
        )
    }
}

@MainActor
private final class VirtualMachineConsoleWindowController: NSWindowController, NSWindowDelegate {
    var onClose: (() -> Void)?
    let machineID: String

    init(machineID: String, machineName: String, session: VirtualMachineConsoleSession) {
        self.machineID = machineID
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1_100, height: 760),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = L10n.string("ui.cc15f5e62327b120", String(describing: machineName))
        window.minSize = NSSize(width: 720, height: 480)
        window.collectionBehavior.insert(.fullScreenPrimary)
        window.tabbingMode = .disallowed
        window.isReleasedWhenClosed = false

        super.init(window: window)
        window.delegate = self
        window.contentView = NSHostingView(
            rootView: VirtualMachineConsoleWindowView(
                machineName: machineName,
                session: session,
                close: { [weak self] in
                    self?.close()
                },
                toggleFullScreen: { [weak self] in
                    self?.window?.toggleFullScreen(nil)
                }
            )
            .macAppearanceRoot()
        )
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError(L10n.string("ui.d9a88c8c1cc92db6"))
    }

    func show() {
        window?.center()
        showWindow(nil)
        window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func windowWillClose(_ notification: Notification) {
        // 立即释放非持久网页视图，避免控制台会话在窗口关闭后继续驻留。
        window?.contentView = nil
        onClose?()
        onClose = nil
    }
}

// 隔离窗口检查复用此外壳；不改变控制台网页的会话配置。
struct VirtualMachineConsoleWindowView: View {
    let machineName: String
    let session: VirtualMachineConsoleSession
    let close: () -> Void
    let toggleFullScreen: () -> Void

    var body: some View {
        VStack(spacing: 0) {
            Color.clear.frame(height: 40).allowsHitTesting(false)
            HStack {
                Label(machineName, systemImage: "display")
                    .font(.headline)
                Spacer()
                Button {
                    toggleFullScreen()
                } label: {
                    Label(L10n.string("ui.aa8b6477c2ce1916"), systemImage: "arrow.up.left.and.arrow.down.right")
                }
                .keyboardShortcut("f", modifiers: [.command, .control])
                .help(L10n.string("ui.8f0b51770d50edbd"))
                .accessibilityHint(L10n.string("ui.1b99651d3233525a"))
                Button(L10n.string("ui.3fd47edce45b3603")) { close() }
                    .keyboardShortcut("w", modifiers: .command)
            }
            .buttonStyle(MacToolbarButtonStyle())
            .padding(.horizontal, 20)
            .padding(.vertical, 12)
            .background(MacGlassSurface(role: .toolbar))
            Divider()
            VirtualMachineConsoleView(session: session)
                .accessibilityLabel(L10n.string("ui.c3247acb301cfeb0", String(describing: machineName)))
        }
        .background(MacGlassSurface(role: .sidebar).ignoresSafeArea())
        .background(MacWorkspaceWindowChrome(fullSize: true))
        .ignoresSafeArea(.container, edges: .top)
        .frame(minWidth: 720, idealWidth: 1_100, minHeight: 480, idealHeight: 760)
    }
}


struct SummaryCard: View {
    let title: String
    let value: String
    let icon: String
    let tint: Color

    var body: some View {
        HStack(spacing: 13) {
            Image(systemName: icon)
                .font(.title3.weight(.semibold))
                .foregroundStyle(tint)
                .frame(width: 38, height: 38)
                .background(tint.opacity(0.12), in: RoundedRectangle(cornerRadius: 10))
            VStack(alignment: .leading, spacing: 2) {
                Text(value).font(.title2.weight(.semibold)).monospacedDigit()
                Text(title).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
        }
        .padding(14)
        .background(
            MacCardFill(),
            in: RoundedRectangle(cornerRadius: 12)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 12)
                .stroke(Color.primary.opacity(0.08))
        )
        .accessibilityElement(children: .combine)
    }
}

private struct StatusDot: View {
    let status: String

    var body: some View {
        Circle()
            .fill(color)
            .frame(width: 9, height: 9)
            .overlay(Circle().stroke(Color.primary.opacity(0.14)))
            .accessibilityLabel(ServiceFormat.status(status))
    }

    private var color: Color {
        switch status.lowercased() {
        case "running", "started", "up", "healthy", "online": .green
        case "paused", "stopped", "shutdown", "offline": .secondary
        case "error", "failed", "unhealthy": .red
        default: .orange
        }
    }
}

@MainActor
struct PullImageSheet: View {
    let search: (String) async throws -> [ContainerRegistryImage]
    let loadTags: (String) async throws -> [String]
    @Bindable var tracking: ContainerImagePullModel
    @Environment(\.dismiss) private var dismiss
    @State private var query = ""
    @State private var results: [ContainerRegistryImage] = []
    @State private var selectedImageID: String?
    @State private var repository = ""
    @State private var tags: [String] = []
    @State private var tag = "latest"
    @State private var hasSearched = false
    @State private var isSearching = false
    @State private var isLoadingTags = false
    @State private var isSubmitting = false
    @State private var errorMessage: String?
    @State private var searchErrorMessage: String?
    @State private var searchTask: Task<Void, Never>?
    @State private var tagTask: Task<Void, Never>?
    @State private var tagLoadID = UUID()
    @State private var showingDownloads = false
    @State private var startingTask: Task<Void, Never>?
    @State private var checkingTask: Task<Void, Never>?

    private var tagSuggestions: [String] {
        let normalized = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        let matches = normalized.isEmpty
            ? tags
            : tags.filter { $0.localizedCaseInsensitiveContains(normalized) }
        return Array(matches.prefix(8))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            // 顶部 Header
            VStack(alignment: .leading, spacing: 12) {
                Text(L10n.string("ui.ca0af0bbf50d2b45"))
                    .font(.title2.weight(.semibold))

                Picker(L10n.string("container-image.pull.section"), selection: $showingDownloads) {
                    Text(L10n.string("container-image.pull.search")).tag(false)
                    Text(L10n.string("container-image.pull.tasks")).tag(true)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .fixedSize(horizontal: true, vertical: false)
                .frame(maxWidth: .infinity, alignment: .leading)
                if tracking.isBusy { ProgressView().controlSize(.small) }
                else if !tracking.isAvailable { Text(L10n.string("container-image.pull.unavailable")).font(.caption).foregroundStyle(.secondary) }

                if !showingDownloads {
                HStack(spacing: 8) {
                    TextField(L10n.string("ui.41b3f0900cf8fd0f"), text: $query)
                        .textFieldStyle(.roundedBorder)
                        .disabled(isSubmitting)
                        .onSubmit { beginSearch() }
                        .accessibilityHint(L10n.string("ui.cf00ba193f6977fa"))
                    Button {
                        beginSearch()
                    } label: {
                        if isSearching {
                            ProgressView().controlSize(.small)
                        } else {
                            Label(L10n.string("ui.44ce7ae909bbb28b"), systemImage: "magnifyingglass")
                        }
                    }
                    .buttonStyle(MacToolbarButtonStyle(prominent: true))
                    .disabled(
                        query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                            || isSearching
                            || isSubmitting
                    )
                    .keyboardShortcut(.defaultAction)
                }
                }
            }
            .padding(18)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            // 中央主列表区：充满剩余的全部垂直高度！
            Group {
                if showingDownloads {
                    downloadTasks
                } else if isSearching {
                    VStack(spacing: 12) {
                        ProgressView()
                        Text(L10n.string("ui.326539c4b5681140"))
                            .font(.callout)
                            .foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let searchErrorMessage {
                    ContentUnavailableView {
                        Label(L10n.string("container-image.search.failed"), systemImage: "wifi.exclamationmark")
                    } description: {
                        Text(searchErrorMessage)
                    } actions: {
                        Button(L10n.string("container-image.search.retry")) { beginSearch() }
                            .buttonStyle(MacToolbarButtonStyle())
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if hasSearched && results.isEmpty {
                    ContentUnavailableView(
                        L10n.string("ui.fd4d26c833ae1a5f"),
                        systemImage: "magnifyingglass",
                        description: Text(L10n.string("ui.492a18ca73e90820"))
                    )
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if results.isEmpty {
                    ContentUnavailableView(
                        L10n.string("ui.0526a189f40b7360"),
                        systemImage: "shippingbox",
                        description: Text(L10n.string("ui.1ef15e3b65ff17cd"))
                    )
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    List(results, selection: $selectedImageID) { image in
                        HStack(alignment: .top, spacing: 12) {
                            Image(
                                systemName: image.isOfficial
                                    ? "checkmark.seal.fill"
                                    : "shippingbox"
                            )
                            .foregroundStyle(image.isOfficial ? .blue : .secondary)
                            .frame(width: 22)
                            .accessibilityHidden(true)
                            VStack(alignment: .leading, spacing: 4) {
                                HStack(spacing: 8) {
                                    Text(image.name).fontWeight(.medium)
                                    if image.isOfficial {
                                        Text(L10n.string("ui.e73e38c1f65d0326"))
                                            .font(.caption2.weight(.semibold))
                                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                                            .padding(.horizontal, 6)
                                            .padding(.vertical, 2)
                                            .background(MacAppearancePalette.adaptiveAccentText.opacity(0.12), in: Capsule())
                                    }
                                }
                                if let description = image.description {
                                    Text(description)
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                        .lineLimit(2)
                                }
                            }
                            Spacer()
                            if image.starCount > 0 {
                                Label(image.starCount.formatted(.number.locale(AppLanguageStore.shared.locale)), systemImage: "star.fill")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                        }
                        .padding(.vertical, 5)
                        .tag(image.id)
                        .accessibilityElement(children: .combine)
                    }
                    .listStyle(.inset)
                    .macThemedScrollContent(selection: selectedImageID)
                    .disabled(isSubmitting)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            // 已选镜像与标签选择框
            if !showingDownloads, !repository.isEmpty {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Label(L10n.string("ui.389d1756df651b7c", String(describing: repository)), systemImage: "checkmark.circle.fill")
                            .font(.subheadline.weight(.medium))
                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                        Spacer()
                        if !isLoadingTags && tags.isEmpty {
                            Button(L10n.string("container-image.tags.retry")) { beginTagLoad(for: repository) }
                                .buttonStyle(MacToolbarButtonStyle())
                        }
                        if isLoadingTags {
                            ProgressView().controlSize(.small)
                                .accessibilityLabel(L10n.string("ui.f060a7a7228db374"))
                        }
                    }
                    HStack(spacing: 8) {
                        Text(L10n.string("ui.596e85c0537dd625"))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        TextField(L10n.string("ui.50df581521d18cc1"), text: $tag)
                            .textFieldStyle(.roundedBorder)
                            .disabled(isLoadingTags || isSubmitting)
                            .accessibilityHint(L10n.string("ui.3827d10546d97ed3"))
                    }
                    if !tagSuggestions.isEmpty && !isLoadingTags {
                        ScrollView(.horizontal) {
                            HStack(spacing: 6) {
                                ForEach(tagSuggestions, id: \.self) { suggestion in
                                    Button(suggestion) { tag = suggestion }
                                        .buttonStyle(.bordered)
                                        .controlSize(.small)
                                }
                            }
                        }
                        .scrollIndicators(.hidden)
                        .disabled(isSubmitting)
                    }
                    Text(L10n.string("container-image.pull.risk")).font(.caption).foregroundStyle(.secondary)
                }
                .padding(12)
                .background(Color.primary.opacity(0.04), in: RoundedRectangle(cornerRadius: 8))
                .padding(.horizontal, 18)
                .padding(.vertical, 8)
            }

            if let errorMessage = showingDownloads ? tracking.errorMessage : errorMessage {
                Label(errorMessage, systemImage: "exclamationmark.triangle.fill")
                    .font(.callout)
                    .foregroundStyle(.red)
                    .padding(.horizontal, 18)
                    .padding(.bottom, 8)
                    .accessibilityElement(children: .combine)
            }

            Divider()

            // 固底 Footer 操作栏
            HStack {
                Spacer()
                Button(L10n.string("container-image.pull.close"), role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                if showingDownloads {
                    Button(L10n.string("container-image.pull.review")) {
                        checkingTask?.cancel()
                        checkingTask = Task { await tracking.refresh() }
                    }
                    .buttonStyle(MacToolbarButtonStyle(prominent: true)).disabled(!tracking.canReview)
                } else {
                Button(L10n.string("ui.ca0af0bbf50d2b45")) {
                    tracking.setTarget(repository: repository, tag: tag)
                    tracking.confirm(true)
                    guard tracking.canSubmit else { return }
                    isSubmitting = true
                    errorMessage = nil
                    startingTask = Task {
                        await tracking.submit()
                        isSubmitting = false
                        if !Task.isCancelled { showingDownloads = true }
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(
                    !tracking.canConfirm || repository.isEmpty
                        || tag.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                        || !tags.contains(
                            tag.trimmingCharacters(in: .whitespacesAndNewlines)
                        )
                        || isLoadingTags
                        || isSubmitting
                )
                }
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(width: 620, height: 640)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await tracking.watch() }
        .onAppear { if !tracking.results.isEmpty { showingDownloads = true } }
        .onDisappear {
            searchTask?.cancel(); tagTask?.cancel(); tagLoadID = UUID()
            startingTask?.cancel(); checkingTask?.cancel(); tracking.deactivate()
        }
        .onChange(of: repository) { _, value in tracking.setTarget(repository: value, tag: tag) }
        .onChange(of: tag) { _, value in tracking.setTarget(repository: repository, tag: value) }
        .onChange(of: selectedImageID) { _, newValue in
            guard let image = results.first(where: { $0.id == newValue }) else { return }
            repository = image.name
            tag = "latest"
            tags = []
            errorMessage = nil
            beginTagLoad(for: image.name)
        }
    }

    private var downloadTasks: some View {
        Group {
            if tracking.results.isEmpty {
                ContentUnavailableView(L10n.string("container-image.pull.empty"), systemImage: "arrow.down.circle",
                    description: Text(L10n.string("container-image.pull.empty-message")))
            } else {
                List(tracking.results) { value in
                    VStack(alignment: .leading, spacing: 8) {
                        Text("\(value.repository):\(value.tag)").fontWeight(.medium)
                        Text(ContainerImagePullModel.statusText(value)).font(.callout).foregroundStyle(.secondary)
                        if let percentage = value.percentage { ProgressView(value: percentage, total: 100) }
                        else if value.stage == .downloading { ProgressView().controlSize(.small) }
                    }
                    .padding(.vertical, 6)
                    .accessibilityElement(children: .combine)
                }
                .listStyle(.inset)
                .macThemedScrollContent()
            }
        }
        .fillsAvailableContentArea()
    }

    @MainActor
    private func beginSearch() {
        guard !isSearching else { return }
        searchTask = Task { await performSearch() }
    }

    @MainActor
    private func beginTagLoad(for repository: String) {
        tagTask?.cancel()
        let id = UUID()
        tagLoadID = id
        tagTask = Task { await performTagLoad(for: repository, id: id) }
    }

    @MainActor
    private func performSearch() async {
        let normalized = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !normalized.isEmpty, !isSearching else { return }
        isSearching = true
        defer { isSearching = false }
        errorMessage = nil
        searchErrorMessage = nil
        tagTask?.cancel()
        tagLoadID = UUID()
        selectedImageID = nil
        repository = ""
        tags = []
        isLoadingTags = false
        do {
            let loaded = try await search(normalized)
            guard !Task.isCancelled else { return }
            results = loaded
            hasSearched = true
        } catch {
            guard !Task.isCancelled else { return }
            results = []
            hasSearched = true
            searchErrorMessage = imageReadMessage(for: error, fallback: "ui.7b2f11d094f2a9b9")
        }
    }

    @MainActor
    private func performTagLoad(for repository: String, id: UUID) async {
        isLoadingTags = true
        errorMessage = nil
        do {
            let loadedTags = try await loadTags(repository)
            guard !Task.isCancelled, tagLoadID == id, self.repository == repository else { return }
            tags = loadedTags
            if !tags.contains(tag), let first = tags.first {
                tag = first
            }
            if tags.isEmpty {
                errorMessage = L10n.string("ui.394350058428e0ad")
            }
        } catch {
            guard !Task.isCancelled, tagLoadID == id, self.repository == repository else { return }
            tags = []
            errorMessage = imageReadMessage(for: error, fallback: "ui.29a0c35e68c4ba5a")
        }
        if !Task.isCancelled, tagLoadID == id, self.repository == repository {
            isLoadingTags = false
        }
    }

    private func imageReadMessage(for error: Error, fallback: String) -> String {
        switch (error as? AppError)?.category {
        case .authenticationRequired: return L10n.string("container-image.search.sign-in")
        case .permissionDenied: return L10n.string("container-image.search.permission")
        default: return L10n.string(fallback)
        }
    }
}

struct CreateNetworkSheet: View {
    let canSubmit: Bool
    let submit: (ContainerNetworkCreation) async -> String?
    @Environment(\.dismiss) private var dismiss
    @State private var configuration: ContainerNetworkCreation
    @State private var isSubmitting = false
    @State private var confirmsCreation = false
    @State private var errorMessage: String?

    init(canSubmit: Bool = false, configuration: ContainerNetworkCreation = .init(),
         submit: @escaping (ContainerNetworkCreation) async -> String?) {
        self.canSubmit = canSubmit
        self.submit = submit
        _configuration = State(initialValue: configuration)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text(L10n.string("ui.49fe5148286aa7f8")).font(.title2.weight(.semibold))
                .frame(maxWidth: .infinity, alignment: .leading)
            ScrollView {
                Form {
                    TextField(L10n.string("ui.ac8d90dfa36e5134"), text: $configuration.name)
                    Picker(L10n.string("container.network.create.ipv4"), selection: $configuration.usesManualIPv4) {
                        Text(L10n.string("container.network.create.automatic")).tag(false)
                        Text(L10n.string("container.network.create.manual")).tag(true)
                    }
                    Group {
                        TextField(L10n.string("container.network.subnet"), text: $configuration.subnet)
                        TextField(L10n.string("container.network.create.range"), text: $configuration.ipRange)
                        TextField(L10n.string("container.network.gateway"), text: $configuration.gateway)
                    }.disabled(!configuration.usesManualIPv4)
                    Picker(L10n.string("container.network.create.ipv6"), selection: $configuration.isIPv6Enabled) {
                        Text(L10n.string("container.network.create.off")).tag(false)
                        Text(L10n.string("container.network.create.manual")).tag(true)
                    }
                    Group {
                        TextField(L10n.string("container.network.create.ipv6Subnet"), text: $configuration.ipv6Subnet)
                        TextField(L10n.string("container.network.create.ipv6Range"), text: $configuration.ipv6Range)
                        TextField(L10n.string("container.network.create.ipv6Gateway"), text: $configuration.ipv6Gateway)
                    }.disabled(!configuration.isIPv6Enabled)
                    Toggle(L10n.string("container.network.create.disableMasquerade"), isOn: $configuration.disableMasquerade)
                        .toggleStyle(.checkbox)
                }
                .disabled(isSubmitting)
                .padding(4)
            }
            if !canSubmit {
                Text(L10n.string("container.network.creation.unavailable"))
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                if isSubmitting { ProgressView().controlSize(.small) }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { dismiss() }
                    .disabled(isSubmitting).keyboardShortcut(.cancelAction)
                Button(L10n.string("ui.c03b2ae791fe7fa1")) {
                    errorMessage = nil
                    if let issue = configuration.validationIssue { errorMessage = L10n.string(issue.rawValue) }
                    else { confirmsCreation = true }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(!canSubmit || configuration.name.isEmpty || isSubmitting)
                .keyboardShortcut(.defaultAction)
            }
            .buttonStyle(MacToolbarButtonStyle())
        }
        .padding(24)
        .frame(width: 560, height: 540)
        .background(MacGlassSurface(role: .sidebar))
        .interactiveDismissDisabled(isSubmitting)
        .onChange(of: configuration.usesManualIPv4) { _, manual in
            if !manual { configuration.subnet = ""; configuration.ipRange = ""; configuration.gateway = "" }
        }
        .onChange(of: configuration.isIPv6Enabled) { _, enabled in
            if !enabled { configuration.ipv6Subnet = ""; configuration.ipv6Range = ""; configuration.ipv6Gateway = "" }
        }
        .confirmationDialog(L10n.string("container.network.create.confirm.title", configuration.name), isPresented: $confirmsCreation) {
            Button(L10n.string("ui.c03b2ae791fe7fa1")) {
                guard canSubmit, !isSubmitting else { return }
                isSubmitting = true
                Task {
                    errorMessage = await submit(configuration)
                    isSubmitting = false
                    if errorMessage == nil { dismiss() }
                }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.network.create.confirm.message"))
        }
    }
}

enum ServiceFormat {
    static func bytes(_ value: Int64) -> String {
        ByteCountFormatter.string(fromByteCount: value, countStyle: .file)
    }

    static func speed(_ value: Int64) -> String {
        L10n.string("ui.3b14d1af77ab3e3e", String(describing: bytes(value)))
    }

    static func status(_ raw: String) -> String {
        switch raw.lowercased() {
        case "running", "started", "up": L10n.string("ui.9273b8cc8f40fabd")
        case "restarting", "rebooting": L10n.string("container.status.restarting")
        case "stopped", "shutdown", "offline", "exited": L10n.string("ui.f006455e3baf2b0b")
        case "shutting_down": L10n.string("vmm.status.shuttingDown")
        case "powering_on", "starting", "preparing": L10n.string("vmm.status.starting")
        case "paused": L10n.string("ui.eb0c326b60ae897a")
        case "waiting", "created": L10n.string("ui.7a287e16547c1189")
        case "downloading": L10n.string("ui.06b2117d58cc6295")
        case "uploading", "seeding": L10n.string("ui.acad4927ac1c4ecd")
        case "finished", "completed": L10n.string("ui.f28461bb49c85647")
        case "error", "failed", "dead": L10n.string("ui.b7e3e715f18b9bac")
        case "healthy", "online", "normal": L10n.string("ui.296de0e31f8c22d9")
        case "unhealthy", "warning": L10n.string("ui.34c01d4e4769a3bc")
        default: raw.isEmpty ? L10n.string("ui.ec0d9bdb00a4a8f6") : raw
        }
    }
}
