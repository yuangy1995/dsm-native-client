import AppKit
import DsmCore
import DsmLocalization
import Foundation
import SwiftUI
import UniformTypeIdentifiers

enum ContainerManagerActiveSheet: Identifiable {
    case detail(name: String, tab: ContainerDetailTab)
    case editor(mode: ContainerEditorMode, profile: ContainerProfileConfiguration)
    case exportContainer(name: String)
    case networkMembers(network: ContainerNetwork)
    case createProject
    case projectDetail(id: String)
    case registries
    case imagePath(isImport: Bool, image: ContainerImage?)

    var id: String {
        switch self {
        case .detail(let name, let tab): "detail-\(name)-\(tab.rawValue)"
        case .editor(_, let profile): "editor-\(profile.name)-\(profile.image)"
        case .exportContainer(let name): "export-\(name)"
        case .networkMembers(let network): "net-\(network.id)"
        case .createProject: "create-project"
        case .projectDetail(let id): "project-\(id)"
        case .registries: "registries"
        case .imagePath(let isImport, let image): "img-\(isImport)-\(image?.id ?? "none")"
        }
    }
}

struct ContainerManagerActiveSheetContent: View {
    @Bindable var model: ServiceManagementModel
    let sheet: ContainerManagerActiveSheet

    var body: some View {
        switch sheet {
        case .detail(let name, let tab):
            ContainerDetailSheet(model: model, containerName: name, initialTab: tab)
        case .editor(let mode, let profile):
            ContainerEditorSheet(
                model: model,
                mode: mode,
                initialProfile: profile,
                availableImages: model.containers?.images ?? [],
                availableNetworks: model.containers?.networks ?? []
            )
        case .exportContainer(let name):
            ContainerExportSheet(model: model, containerName: name)
        case .networkMembers(let network):
            ContainerNetworkMembersSheet(model: model, network: network)
        case .createProject:
            ContainerProjectCreateSheet(model: model)
        case .projectDetail(let id):
            ContainerProjectDetailSheet(model: model, projectID: id)
        case .registries:
            ContainerRegistriesSheet(model: model)
        case .imagePath(let isImport, let image):
            ContainerImagePathActionSheet(model: model, isImport: isImport, targetImage: image)
        }
    }
}

// MARK: - ServiceManagementModel 容器管理扩展方法

extension ServiceManagementModel {
    func refreshContainerStats() async {
        guard enabledModules.contains(.containers) else { return }
        if let stats = try? await repository.loadContainerStats() {
            var map: [String: ContainerLiveStat] = [:]
            for item in stats { map[item.name] = item }
            containerStatsByName = map
        }
    }

    func loadContainerDetail(name: String) async throws -> ContainerDetail {
        try await repository.loadContainerDetail(name: name)
    }

    func loadContainerProcesses(name: String) async throws -> [ContainerProcess] {
        try await repository.loadContainerProcesses(name: name)
    }

    func loadContainerLogs(
        name: String,
        level: String?,
        keyword: String,
        sortDescending: Bool,
        offset: Int,
        limit: Int
    ) async throws -> ContainerLogPage {
        try await repository.loadContainerLogs(
            name: name,
            level: level,
            keyword: keyword,
            sortDescending: sortDescending,
            offset: offset,
            limit: limit
        )
    }

    func exportContainerLogs(name: String, format: String, level: String?, keyword: String) async throws -> Data {
        try await repository.exportContainerLogs(name: name, format: format, level: level, keyword: keyword)
    }

    func openContainerTerminal(name: String) async throws -> any ContainerTerminalSession {
        try await repository.openContainerTerminal(name: name)
    }

    func forceStopContainers(confirmedIDs: Set<String>) async -> Bool {
        guard !confirmedIDs.isEmpty else { return false }
        return await perform(module: .containers, success: L10n.string("container.toast.force_stopped")) {
            try await self.repository.forceStopContainers(ids: Array(confirmedIDs))
        }
    }

    func createContainer(_ profile: ContainerProfileConfiguration, runInstantly: Bool, isDuplicate: Bool = false) async -> Bool {
        await perform(
            module: .containers,
            success: L10n.string(isDuplicate ? "container.toast.duplicated" : "container.toast.created")
        ) {
            try await self.repository.createContainer(profile, runInstantly: runInstantly)
        }
    }

    func updateContainer(originalName: String, profile: ContainerProfileConfiguration) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.toast.updated")) {
            try await self.repository.updateContainer(originalName: originalName, profile: profile)
        }
    }

    func resetContainer(name: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.toast.reset")) {
            try await self.repository.resetContainer(name: name)
        }
    }

    func exportContainer(name: String, settingsOnly: Bool, dsmPath: String?) async throws -> Data {
        if settingsOnly {
            return try await repository.exportContainerProfile(name: name, dsmPath: dsmPath)
        }
        return try await repository.exportContainerArchive(name: name, dsmPath: dsmPath)
    }

    func loadContainerNetworkCandidates() async throws -> [String] {
        try await repository.loadContainerNetworkCandidates()
    }

    func updateContainerNetworkMembers(networkName: String, containers: [String]) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.network.members.saved")) {
            try await self.repository.updateContainerNetworkMembers(networkName: networkName, containers: containers)
        }
    }

    func loadContainerProjectShareInfo(path: String) async throws -> ContainerProjectShareInfo {
        try await repository.loadContainerProjectShareInfo(path: path)
    }

    func loadContainerProjectDetail(id: String) async throws -> ContainerProjectDetail {
        try await repository.loadContainerProjectDetail(id: id)
    }

    func createContainerProject(_ request: ContainerProjectCreation) async throws -> ContainerProjectDetail {
        let created = try await repository.createContainerProject(request)
        await activate(.containers, force: true)
        message = L10n.string("container.project.toast.created")
        messageIsError = false
        return created
    }

    func updateContainerProject(id: String, content: String) async throws -> ContainerProjectDetail {
        let updated = try await repository.updateContainerProject(id: id, content: content)
        await activate(.containers, force: true)
        message = L10n.string("container.project.toast.saved")
        messageIsError = false
        return updated
    }

    func runContainerProjectAction(
        id: String,
        action: ContainerProjectAction,
        onOutput: @escaping @Sendable (String) async -> Void
    ) async throws -> String {
        let output = try await repository.runContainerProjectAction(id: id, action: action, onOutput: onOutput)
        await activate(.containers, force: true)
        message = L10n.string("container.project.toast.action_done")
        messageIsError = false
        return output
    }

    func loadContainerProjectLog(id: String) async throws -> String {
        try await repository.loadContainerProjectLog(id: id)
    }

    func deleteContainerProject(id: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.project.toast.deleted")) {
            try await self.repository.deleteContainerProject(id: id)
        }
    }

    func pruneContainerImages() async -> Bool {
        await perform(module: .containers, success: L10n.string("container.image.toast.pruned")) {
            try await self.repository.pruneContainerImages()
        }
    }

    func upgradeContainerImage(repository repoName: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.image.toast.upgraded")) {
            try await self.repository.upgradeContainerImage(repository: repoName) { _ in }
        }
    }

    func exportContainerImage(repository repoName: String, tag: String, dsmPath: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.image.toast.exported")) {
            try await self.repository.exportContainerImage(repository: repoName, tag: tag, dsmPath: dsmPath)
        }
    }

    func importContainerImage(dsmPath: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.image.toast.imported")) {
            try await self.repository.importContainerImage(dsmPath: dsmPath)
        }
    }

    func loadContainerRegistries() async throws -> ContainerRegistrySnapshot {
        try await repository.loadContainerRegistries()
    }

    func selectContainerRegistry(name: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.registry.toast.selected")) {
            try await self.repository.selectContainerRegistry(name: name)
        }
    }

    func createContainerRegistry(_ draft: ContainerRegistryDraft) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.registry.toast.saved")) {
            try await self.repository.createContainerRegistry(draft)
        }
    }

    func updateContainerRegistry(_ draft: ContainerRegistryDraft) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.registry.toast.saved")) {
            try await self.repository.updateContainerRegistry(draft)
        }
    }

    func deleteContainerRegistry(name: String) async -> Bool {
        await perform(module: .containers, success: L10n.string("container.registry.toast.deleted")) {
            try await self.repository.deleteContainerRegistry(name: name)
        }
    }

    func exportContainerActivityLogs(format: String, level: String?, keyword: String) async throws -> Data {
        try await repository.exportContainerActivityLogs(format: format, level: level, keyword: keyword)
    }
}

// MARK: - 导出保存面板辅助

@MainActor
private func saveExportedDataToDisk(_ data: Data, suggestedName: String, contentType: UTType) -> Bool {
    let panel = NSSavePanel()
    panel.nameFieldStringValue = suggestedName
    panel.allowedContentTypes = [contentType]
    guard panel.runModal() == .OK, let url = panel.url else { return false }
    do {
        try data.write(to: url, options: .atomic)
        return true
    } catch {
        return false
    }
}

// MARK: - 容器详情、进程、日志与交互终端弹窗

enum ContainerDetailTab: String, CaseIterable, Identifiable {
    case overview
    case processes
    case logs
    case terminal

    var id: Self { self }

    var title: String {
        switch self {
        case .overview: L10n.string("container.detail.tab.overview")
        case .processes: L10n.string("container.detail.tab.processes")
        case .logs: L10n.string("container.detail.tab.logs")
        case .terminal: L10n.string("container.detail.tab.terminal")
        }
    }
}

struct ContainerDetailSheet: View {
    @Bindable var model: ServiceManagementModel
    let containerName: String
    let initialTab: ContainerDetailTab
    @Environment(\.dismiss) private var dismiss

    @State private var selectedTab: ContainerDetailTab
    @State private var detail: ContainerDetail?
    @State private var processes: [ContainerProcess] = []
    @State private var logPage: ContainerLogPage?
    @State private var isLoading = false
    @State private var errorMessage: String?

    // 日志过滤与分页状态
    @State private var logSearch = ""
    @State private var logLevel = "all"
    @State private var logOffset = 0
    private let logLimit = 100

    init(model: ServiceManagementModel, containerName: String, initialTab: ContainerDetailTab = .overview) {
        self.model = model
        self.containerName = containerName
        self.initialTab = initialTab
        _selectedTab = State(initialValue: initialTab)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(detail?.name ?? containerName).font(.title3.weight(.semibold))
                    if let image = detail?.image, !image.isEmpty {
                        Text(image).font(.caption).foregroundStyle(.secondary)
                    }
                }
                Spacer()
                Button(L10n.string("ui.7bdd5ce1e298a972")) {
                    Task { await reloadCurrentTab() }
                }
                .disabled(isLoading)
                Button(L10n.string("container.common.close")) { dismiss() }
            }
            .padding(16)

            Picker("", selection: $selectedTab) {
                ForEach(ContainerDetailTab.allCases) { tab in
                    Text(tab.title).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .padding(.horizontal, 16)
            .padding(.bottom, 12)
            Divider()

            if let errorMessage {
                HStack {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                    Text(errorMessage).font(.callout)
                    Spacer()
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 8)
                .background(Color.orange.opacity(0.1))
            }

            Group {
                switch selectedTab {
                case .overview:
                    overviewBody
                case .processes:
                    processesBody
                case .logs:
                    logsBody
                case .terminal:
                    if detail?.isRunning == false {
                        ContentUnavailableView(
                            L10n.string("container.detail.tab.terminal"),
                            systemImage: "terminal",
                            description: Text(L10n.string("container.detail.not_running_hint"))
                        )
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                    } else {
                        ContainerTerminalPanel(model: model, containerName: containerName)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .frame(minWidth: 780, minHeight: 540)
        .task {
            await loadDetail()
            if selectedTab == .processes { await loadProcesses() }
            if selectedTab == .logs { await loadLogs() }
        }
        .onChange(of: selectedTab) { _, tab in
            Task {
                if tab == .processes { await loadProcesses() }
                if tab == .logs { await loadLogs() }
            }
        }
    }

    private func reloadCurrentTab() async {
        await loadDetail()
        switch selectedTab {
        case .overview, .terminal: break
        case .processes: await loadProcesses()
        case .logs: await loadLogs()
        }
    }

    private func loadDetail() async {
        isLoading = true
        errorMessage = nil
        do {
            detail = try await model.loadContainerDetail(name: containerName)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }

    private func loadProcesses() async {
        guard detail?.isRunning != false else { processes = []; return }
        isLoading = true
        errorMessage = nil
        do {
            processes = try await model.loadContainerProcesses(name: containerName)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }

    private func loadLogs() async {
        isLoading = true
        errorMessage = nil
        do {
            logPage = try await model.loadContainerLogs(
                name: containerName,
                level: logLevel == "all" ? nil : logLevel,
                keyword: logSearch,
                sortDescending: true,
                offset: logOffset,
                limit: logLimit
            )
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }

    @ViewBuilder
    private var overviewBody: some View {
        if let detail {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 8) {
                        detailRow(L10n.string("container.detail.field.id"), String(detail.id.prefix(16)))
                        detailRow(L10n.string("container.detail.field.image"), detail.image)
                        detailRow(L10n.string("container.detail.field.status"), ServiceFormat.status(detail.status))
                        if let ip = detail.ipAddress, !ip.isEmpty {
                            detailRow(L10n.string("container.detail.field.ip"), ip)
                        }
                        detailRow(
                            L10n.string("container.detail.field.cpu_priority"),
                            cpuPriorityLabel(detail.profile.cpuPriority)
                        )
                        detailRow(
                            L10n.string("container.detail.field.memory_limit"),
                            detail.profile.memoryLimitBytes > 0
                                ? ServiceFormat.bytes(detail.profile.memoryLimitBytes)
                                : L10n.string("container.detail.unlimited")
                        )
                        detailRow(
                            L10n.string("container.detail.field.restart_policy"),
                            detail.profile.enableRestartPolicy ? L10n.string("container.common.enabled") : L10n.string("container.common.disabled")
                        )
                        detailRow(
                            L10n.string("container.detail.field.network_mode"),
                            detail.profile.useHostNetwork
                                ? L10n.string("container.detail.host_network")
                                : detail.profile.networks.map(\.name).joined(separator: ", ")
                        )
                        if !detail.profile.command.isEmpty {
                            detailRow(L10n.string("container.detail.field.command"), detail.profile.command)
                        }
                    }

                    Divider()
                    VStack(alignment: .leading, spacing: 6) {
                        Text(L10n.string("container.detail.field.ports")).font(.headline)
                        if detail.profile.portBindings.isEmpty {
                            Text(L10n.string("container.detail.empty_items")).foregroundStyle(.secondary)
                        } else {
                            ForEach(detail.profile.portBindings) { port in
                                let hostText = port.hostPort == 0 ? L10n.string("container.detail.auto_port") : "\(port.hostPort)"
                                Text("\(hostText) → \(port.containerPort)/\(port.protocolType.uppercased())")
                                    .font(.callout.monospaced())
                            }
                        }
                    }

                    Divider()
                    VStack(alignment: .leading, spacing: 6) {
                        Text(L10n.string("container.detail.field.volumes")).font(.headline)
                        if detail.profile.volumeBindings.isEmpty {
                            Text(L10n.string("container.detail.empty_items")).foregroundStyle(.secondary)
                        } else {
                            ForEach(detail.profile.volumeBindings) { vol in
                                Text("\(vol.hostPath) → \(vol.mountPoint) (\(vol.accessType.uppercased()))")
                                    .font(.callout.monospaced())
                            }
                        }
                    }

                    Divider()
                    VStack(alignment: .leading, spacing: 6) {
                        Text(L10n.string("container.detail.field.env")).font(.headline)
                        if detail.profile.envVariables.isEmpty {
                            Text(L10n.string("container.detail.empty_items")).foregroundStyle(.secondary)
                        } else {
                            ForEach(detail.profile.envVariables) { env in
                                Text("\(env.key)=\(env.value)")
                                    .font(.callout.monospaced())
                                    .textSelection(.enabled)
                            }
                        }
                    }
                }
                .padding(20)
            }
        } else if isLoading {
            ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            ContentUnavailableView(
                L10n.string("container.section.failed"),
                systemImage: "shippingbox"
            )
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private func detailRow(_ title: String, _ value: String) -> some View {
        GridRow {
            Text(title).foregroundStyle(.secondary).frame(width: 140, alignment: .leading)
            Text(value).textSelection(.enabled)
        }
        .font(.callout)
    }

    private func cpuPriorityLabel(_ value: Int) -> String {
        switch value {
        case ..<25: L10n.string("container.editor.cpu_low")
        case 75...: L10n.string("container.editor.cpu_high")
        default: L10n.string("container.editor.cpu_medium")
        }
    }

    @ViewBuilder
    private var processesBody: some View {
        if detail?.isRunning == false {
            ContentUnavailableView(
                L10n.string("container.detail.tab.processes"),
                systemImage: "cpu",
                description: Text(L10n.string("container.detail.not_running_hint"))
            )
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if processes.isEmpty && isLoading {
            ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if processes.isEmpty {
            ContentUnavailableView(
                L10n.string("container.process.empty"),
                systemImage: "cpu"
            )
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            List(processes) { proc in
                HStack(spacing: 12) {
                    Text(proc.pid).font(.callout.monospaced()).frame(width: 64, alignment: .leading)
                    Text(proc.command).font(.callout.monospaced()).lineLimit(2)
                    Spacer()
                    Text(String(format: "%.1f%%", proc.cpuPercent)).font(.caption.monospaced()).frame(width: 60, alignment: .trailing)
                    Text(ServiceFormat.bytes(proc.memoryBytes)).font(.caption.monospaced()).frame(width: 84, alignment: .trailing)
                }
            }
            .listStyle(.inset)
        }
    }

    private var logsBody: some View {
        VStack(spacing: 10) {
            HStack(spacing: 8) {
                TextField(L10n.string("container.detail.logs.search"), text: $logSearch)
                    .textFieldStyle(.roundedBorder)
                    .onSubmit {
                        logOffset = 0
                        Task { await loadLogs() }
                    }
                Picker("", selection: $logLevel) {
                    Text(L10n.string("container.logs.level.all")).tag("all")
                    Text(L10n.string("container.logs.level.stdout")).tag("stdout")
                    Text(L10n.string("container.logs.level.stderr")).tag("stderr")
                }
                .frame(width: 140)
                .onChange(of: logLevel) { _, _ in
                    logOffset = 0
                    Task { await loadLogs() }
                }
                Button(L10n.string("ui.7bdd5ce1e298a972")) {
                    Task { await loadLogs() }
                }
                Menu(L10n.string("container.action.export")) {
                    Button(L10n.string("container.logs.export_csv")) {
                        Task { await exportLogs(format: "csv") }
                    }
                    Button(L10n.string("container.logs.export_html")) {
                        Task { await exportLogs(format: "html") }
                    }
                }
            }
            .padding(.horizontal, 16)
            .padding(.top, 12)

            if let page = logPage, !page.entries.isEmpty {
                List(page.entries) { entry in
                    HStack(alignment: .top, spacing: 10) {
                        Text(entry.stream.uppercased())
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(entry.stream == "stderr" ? .red : .secondary)
                            .frame(width: 52, alignment: .leading)
                        Text(entry.createdAt)
                            .font(.caption.monospaced())
                            .foregroundStyle(.secondary)
                            .frame(width: 156, alignment: .leading)
                        Text(entry.text)
                            .font(.caption.monospaced())
                            .textSelection(.enabled)
                    }
                }
                .listStyle(.inset)

                HStack {
                    let start = min(page.total, page.offset + 1)
                    let end = min(page.total, page.offset + page.entries.count)
                    Text(L10n.string("container.logs.page", start, end, page.total))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button(L10n.string("container.logs.prev")) {
                        logOffset = max(0, logOffset - logLimit)
                        Task { await loadLogs() }
                    }
                    .disabled(logOffset == 0 || isLoading)
                    Button(L10n.string("container.logs.next")) {
                        logOffset += logLimit
                        Task { await loadLogs() }
                    }
                    .disabled(logOffset + page.entries.count >= page.total || isLoading)
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 12)
            } else if isLoading {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ContentUnavailableView(
                    L10n.string("container.detail.logs.empty"),
                    systemImage: "doc.text.magnifyingglass"
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    private func exportLogs(format: String) async {
        do {
            let data = try await model.exportContainerLogs(
                name: containerName,
                format: format,
                level: logLevel == "all" ? nil : logLevel,
                keyword: logSearch
            )
            let type: UTType = format == "html" ? .html : .commaSeparatedText
            _ = saveExportedDataToDisk(data, suggestedName: "\(containerName)-logs.\(format)", contentType: type)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
    }
}

// MARK: - 容器交互终端面板（原生 /docker/ws）

struct ContainerTerminalPanel: View {
    @Bindable var model: ServiceManagementModel
    let containerName: String

    @State private var session: (any ContainerTerminalSession)?
    @State private var tabs: [ContainerTerminalTab] = []
    @State private var activeTabID: String?
    @State private var buffers: [String: String] = [:]
    @State private var commandInput = ""
    @State private var newShellCommand = "/bin/sh"
    @State private var isConnected = false
    @State private var statusMessage: String?

    var body: some View {
        HSplitView {
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 6) {
                    TextField(L10n.string("container.terminal.command_placeholder"), text: $newShellCommand)
                        .textFieldStyle(.roundedBorder)
                        .font(.caption.monospaced())
                    Button(L10n.string("container.terminal.new_shell")) {
                        Task { try? await session?.createTerminal(command: newShellCommand) }
                    }
                }
                List(tabs, selection: $activeTabID) { tab in
                    HStack {
                        Image(systemName: "terminal").foregroundStyle(.secondary)
                        Text(tab.title).lineLimit(1)
                        Spacer()
                        if tab.id != containerName {
                            Button {
                                Task { try? await session?.deleteTerminal(ttyID: tab.id) }
                            } label: {
                                Image(systemName: "xmark.circle").foregroundStyle(.secondary)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .tag(tab.id)
                }
                .listStyle(.sidebar)
            }
            .padding(10)
            .frame(minWidth: 190, maxWidth: 240)

            VStack(spacing: 0) {
                HStack {
                    Circle()
                        .fill(isConnected ? Color.green : Color.orange)
                        .frame(width: 8, height: 8)
                    Text(statusMessage ?? (isConnected ? L10n.string("container.terminal.connected") : L10n.string("container.terminal.connecting")))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button(L10n.string("container.terminal.ctrl_c")) {
                        Task { try? await session?.sendInput("\u{03}") }
                    }
                    .disabled(!isConnected)
                    Button(L10n.string("container.terminal.ctrl_d")) {
                        Task { try? await session?.sendInput("\u{04}") }
                    }
                    .disabled(!isConnected)
                    Button(L10n.string("container.terminal.clear")) {
                        if let activeTabID { buffers[activeTabID] = "" }
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
                Divider()

                ScrollViewReader { proxy in
                    ScrollView {
                        Text(activeOutputText)
                            .font(.system(size: 12, design: .monospaced))
                            .foregroundStyle(Color(nsColor: .textColor))
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .textSelection(.enabled)
                            .padding(12)
                            .id("terminal-bottom")
                    }
                    .background(Color(nsColor: .textBackgroundColor))
                    .onChange(of: activeOutputText.count) { _, _ in
                        proxy.scrollTo("terminal-bottom", anchor: .bottom)
                    }
                }
                Divider()

                HStack(spacing: 8) {
                    TextField(L10n.string("container.terminal.input_placeholder"), text: $commandInput)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(size: 12, design: .monospaced))
                        .onSubmit { sendCommandLine() }
                    Button(L10n.string("container.terminal.send")) { sendCommandLine() }
                        .disabled(!isConnected)
                }
                .padding(10)
            }
        }
        .task {
            await startTerminal()
        }
        .onChange(of: activeTabID) { _, newID in
            guard let newID else { return }
            Task {
                isConnected = false
                try? await session?.attach(ttyID: newID, force: true)
            }
        }
        .onDisappear {
            let current = session
            session = nil
            Task { await current?.close() }
        }
    }

    private var activeOutputText: String {
        guard let activeTabID else { return L10n.string("container.terminal.select_or_create") }
        return buffers[activeTabID] ?? ""
    }

    private func sendCommandLine() {
        let line = commandInput
        commandInput = ""
        Task { try? await session?.sendInput(line + "\n") }
    }

    private func startTerminal() async {
        do {
            let created = try await model.openContainerTerminal(name: containerName)
            session = created
            try await created.start()
            for await event in created.events {
                switch event {
                case .tabsUpdated(let updated):
                    tabs = updated
                    if activeTabID == nil, let first = updated.first {
                        activeTabID = first.id
                    } else if let current = activeTabID, !updated.contains(where: { $0.id == current }) {
                        activeTabID = updated.first?.id
                    }
                case .attached(let ttyID):
                    if activeTabID == ttyID {
                        isConnected = true
                        statusMessage = nil
                    }
                case .output(let ttyID, let text):
                    let cleaned = Self.stripANSIEscapes(text)
                    var existing = buffers[ttyID] ?? ""
                    existing.append(cleaned)
                    if existing.count > 120_000 {
                        existing = String(existing.suffix(100_000))
                    }
                    buffers[ttyID] = existing
                case .closed(let ttyID, let message):
                    if ttyID == nil || ttyID == activeTabID {
                        isConnected = false
                        if let message { statusMessage = message }
                    }
                }
            }
        } catch {
            statusMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("container.terminal.disconnected")
        }
    }

    private static func stripANSIEscapes(_ input: String) -> String {
        let pattern = #"\u{001B}\[[0-9;?]*[ -/]*[@-~]|\u{001B}\][^\u{0007}]*\u{0007}"#
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return input }
        let range = NSRange(input.startIndex..., in: input)
        return regex.stringByReplacingMatches(in: input, range: range, withTemplate: "")
            .replacingOccurrences(of: "\r\n", with: "\n")
    }
}

// MARK: - 容器新建 / 编辑 / 复制向导弹窗

enum ContainerEditorMode {
    case create
    case edit(originalName: String, isRunning: Bool)
    case duplicate
}

struct ContainerEditorSheet: View {
    @Bindable var model: ServiceManagementModel
    let mode: ContainerEditorMode
    let availableImages: [ContainerImage]
    let availableNetworks: [ContainerNetwork]
    @Environment(\.dismiss) private var dismiss

    @State private var profile: ContainerProfileConfiguration
    @State private var runInstantly: Bool
    @State private var memoryMiBText: String
    @State private var isSubmitting = false
    @State private var errorMessage: String?

    init(
        model: ServiceManagementModel,
        mode: ContainerEditorMode,
        initialProfile: ContainerProfileConfiguration,
        availableImages: [ContainerImage],
        availableNetworks: [ContainerNetwork]
    ) {
        self.model = model
        self.mode = mode
        self.availableImages = availableImages
        self.availableNetworks = availableNetworks
        _profile = State(initialValue: initialProfile)
        _runInstantly = State(initialValue: true)
        let mib = initialProfile.memoryLimitBytes > 0 ? initialProfile.memoryLimitBytes / (1024 * 1024) : 0
        _memoryMiBText = State(initialValue: "\(mib)")
    }

    private var titleText: String {
        switch mode {
        case .create: L10n.string("container.editor.title.create")
        case .edit: L10n.string("container.editor.title.edit")
        case .duplicate: L10n.string("container.editor.title.duplicate")
        }
    }

    private var submitTitle: String {
        switch mode {
        case .create: L10n.string("container.editor.submit.create")
        case .edit: L10n.string("container.editor.submit.save")
        case .duplicate: L10n.string("container.editor.submit.duplicate")
        }
    }

    private var isEditingRunningContainer: Bool {
        if case .edit(_, let isRunning) = mode { return isRunning }
        return false
    }

    private var imageChoices: [String] {
        var names = availableImages.map { "\($0.repository):\($0.tag)" }
        if !profile.image.isEmpty && !names.contains(profile.image) {
            names.insert(profile.image, at: 0)
        }
        return Array(NSOrderedSet(array: names)) as? [String] ?? names
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(titleText).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(submitTitle) { Task { await submit() } }
                    .buttonStyle(.borderedProminent)
                    .disabled(isSubmitting || isEditingRunningContainer || profile.name.trimmingCharacters(in: .whitespaces).count < 2 || profile.image.isEmpty)
            }
            .padding(16)
            Divider()

            if isEditingRunningContainer {
                HStack {
                    Image(systemName: "info.circle.fill").foregroundStyle(.orange)
                    Text(L10n.string("container.editor.stop_hint")).font(.callout)
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Color.orange.opacity(0.1))
            }

            if let errorMessage {
                Text(errorMessage)
                    .foregroundStyle(.red)
                    .font(.callout)
                    .padding(.horizontal, 16)
                    .padding(.top, 8)
            }

            Form {
                Section(L10n.string("container.editor.section.general")) {
                    TextField(L10n.string("container.editor.name"), text: $profile.name)
                    if case .create = mode, !imageChoices.isEmpty {
                        Picker(L10n.string("container.editor.image"), selection: $profile.image) {
                            ForEach(imageChoices, id: \.self) { name in
                                Text(name).tag(name)
                            }
                        }
                    } else {
                        TextField(L10n.string("container.editor.image"), text: $profile.image)
                            .disabled({
                                if case .edit = mode { return true }
                                return false
                            }())
                    }
                    TextField(L10n.string("container.editor.command"), text: $profile.command)
                    if case .edit = mode {
                    } else {
                        Toggle(L10n.string("container.editor.run_now"), isOn: $runInstantly)
                    }
                }

                Section(L10n.string("container.editor.section.resources")) {
                    Picker(L10n.string("container.detail.field.cpu_priority"), selection: $profile.cpuPriority) {
                        Text(L10n.string("container.editor.cpu_low")).tag(10)
                        Text(L10n.string("container.editor.cpu_medium")).tag(50)
                        Text(L10n.string("container.editor.cpu_high")).tag(90)
                    }
                    TextField(L10n.string("container.editor.memory_mib"), text: $memoryMiBText)
                    Toggle(L10n.string("container.editor.restart"), isOn: $profile.enableRestartPolicy)
                    Toggle(L10n.string("container.editor.privileged"), isOn: $profile.privileged)
                    Toggle(L10n.string("container.editor.host_network"), isOn: $profile.useHostNetwork)
                }

                if !profile.useHostNetwork {
                    Section {
                        ForEach(profile.portBindings.indices, id: \.self) { idx in
                            HStack {
                                TextField(
                                    L10n.string("container.editor.host_port"),
                                    value: $profile.portBindings[idx].hostPort,
                                    format: .number
                                )
                                TextField(
                                    L10n.string("container.editor.container_port"),
                                    value: $profile.portBindings[idx].containerPort,
                                    format: .number
                                )
                                Picker("", selection: $profile.portBindings[idx].protocolType) {
                                    Text(verbatim: "TCP").tag("tcp")
                                    Text(verbatim: "UDP").tag("udp")
                                }
                                .frame(width: 80)
                                Button(role: .destructive) {
                                    profile.portBindings.remove(at: idx)
                                } label: {
                                    Image(systemName: "trash")
                                }
                                .buttonStyle(.borderless)
                            }
                        }
                        Button(L10n.string("container.editor.add_port")) {
                            profile.portBindings.append(ContainerPortBinding(hostPort: 0, containerPort: 80, protocolType: "tcp"))
                        }
                    } header: {
                        Text(L10n.string("container.editor.section.ports"))
                    }
                }

                Section {
                    ForEach(profile.volumeBindings.indices, id: \.self) { idx in
                        HStack {
                            NasPathPickerField(
                                label: nil,
                                path: $profile.volumeBindings[idx].hostPath,
                                mode: .folderOrFile,
                                compact: true,
                                loadItems: { try await model.loadNasItems(in: $0, foldersOnly: false) }
                            )
                            TextField(L10n.string("container.editor.mount_path"), text: $profile.volumeBindings[idx].mountPoint)
                                .frame(minWidth: 120, maxWidth: 170)
                            Picker("", selection: $profile.volumeBindings[idx].accessType) {
                                Text(L10n.string("container.editor.readwrite")).tag("rw")
                                Text(L10n.string("container.editor.readonly")).tag("ro")
                            }
                            .frame(width: 96)
                            Button(role: .destructive) {
                                profile.volumeBindings.remove(at: idx)
                            } label: {
                                Image(systemName: "trash")
                            }
                            .buttonStyle(.borderless)
                        }
                    }
                    Button(L10n.string("container.editor.add_volume")) {
                        profile.volumeBindings.append(ContainerVolumeBinding(hostPath: "", mountPoint: "/data", accessType: "rw"))
                    }
                } header: {
                    Text(L10n.string("container.editor.section.volumes"))
                }

                Section {
                    ForEach(profile.envVariables.indices, id: \.self) { idx in
                        HStack {
                            TextField(L10n.string("container.editor.env_key"), text: $profile.envVariables[idx].key)
                            TextField(L10n.string("container.editor.env_value"), text: $profile.envVariables[idx].value)
                            Button(role: .destructive) {
                                profile.envVariables.remove(at: idx)
                            } label: {
                                Image(systemName: "trash")
                            }
                            .buttonStyle(.borderless)
                        }
                    }
                    Button(L10n.string("container.editor.add_env")) {
                        profile.envVariables.append(ContainerEnvVariable(key: "", value: ""))
                    }
                } header: {
                    Text(L10n.string("container.editor.section.env"))
                }
            }
            .formStyle(.grouped)
            .disabled(isEditingRunningContainer)
        }
        .frame(minWidth: 640, minHeight: 560)
    }

    private func submit() async {
        isSubmitting = true
        errorMessage = nil
        var draft = profile
        let parsedMiB = Int64(memoryMiBText.trimmingCharacters(in: .whitespaces)) ?? 0
        draft.memoryLimitBytes = max(0, parsedMiB) * 1024 * 1024
        if draft.useHostNetwork {
            draft.networks = [ContainerNetworkBinding(name: "host", driver: "host")]
        } else if draft.networks.isEmpty {
            let fallback = availableNetworks.first(where: { $0.name == "bridge" })?.name ?? "bridge"
            draft.networks = [ContainerNetworkBinding(name: fallback, driver: "bridge")]
        }

        let succeeded: Bool
        switch mode {
        case .create:
            succeeded = await model.createContainer(draft, runInstantly: runInstantly, isDuplicate: false)
        case .duplicate:
            succeeded = await model.createContainer(draft, runInstantly: runInstantly, isDuplicate: true)
        case .edit(let originalName, _):
            succeeded = await model.updateContainer(originalName: originalName, profile: draft)
        }
        isSubmitting = false
        if succeeded {
            dismiss()
        } else {
            errorMessage = model.message ?? L10n.string("ui.07c3ca42af19db4f")
        }
    }
}

// MARK: - 容器导出弹窗

struct ContainerExportSheet: View {
    @Bindable var model: ServiceManagementModel
    let containerName: String
    @Environment(\.dismiss) private var dismiss

    @State private var settingsOnly = true
    @State private var exportToNAS = false
    @State private var nasPath = ""
    @State private var isExporting = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(L10n.string("container.export.title")).font(.title3.weight(.semibold))
            Picker("", selection: $settingsOnly) {
                Text(L10n.string("container.export.mode.settings")).tag(true)
                Text(L10n.string("container.export.mode.full")).tag(false)
            }
            .pickerStyle(.radioGroup)

            Picker("", selection: $exportToNAS) {
                Text(L10n.string("container.export.dest.local")).tag(false)
                Text(L10n.string("container.export.dest.nas")).tag(true)
            }
            .pickerStyle(.radioGroup)

            if exportToNAS {
                NasPathPickerField(
                    label: L10n.string("container.export.nas_path"),
                    path: $nasPath,
                    mode: .folder,
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                )
            }

            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }

            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.export.submit")) {
                    Task { await runExport() }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isExporting || (exportToNAS && nasPath.trimmingCharacters(in: .whitespaces).isEmpty))
            }
        }
        .padding(20)
        .frame(width: 500)
    }

    private func runExport() async {
        isExporting = true
        errorMessage = nil
        do {
            let data = try await model.exportContainer(
                name: containerName,
                settingsOnly: settingsOnly,
                dsmPath: exportToNAS ? nasPath : nil
            )
            if exportToNAS {
                model.message = L10n.string("container.toast.exported_nas")
                model.messageIsError = false
                dismiss()
            } else {
                let ext = settingsOnly ? "json" : "tar"
                let type: UTType = settingsOnly ? .json : .data
                if saveExportedDataToDisk(data, suggestedName: "\(containerName).\(ext)", contentType: type) {
                    model.message = L10n.string("container.toast.exported")
                    model.messageIsError = false
                    dismiss()
                }
            }
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isExporting = false
    }
}

// MARK: - 网络关联容器管理弹窗

struct ContainerNetworkMembersSheet: View {
    @Bindable var model: ServiceManagementModel
    let network: ContainerNetwork
    @Environment(\.dismiss) private var dismiss

    @State private var candidates: [String] = []
    @State private var selected: Set<String>
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var errorMessage: String?

    init(model: ServiceManagementModel, network: ContainerNetwork) {
        self.model = model
        self.network = network
        _selected = State(initialValue: Set(network.connectedContainerNames ?? []))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string("container.network.members.title", network.name))
                .font(.title3.weight(.semibold))
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }
            if isLoading {
                ProgressView().frame(maxWidth: .infinity, minHeight: 200)
            } else if candidates.isEmpty {
                ContentUnavailableView(L10n.string("container.network.members.empty"), systemImage: "shippingbox")
                    .frame(maxWidth: .infinity, minHeight: 200)
            } else {
                List(candidates, id: \.self) { name in
                    Toggle(isOn: Binding(
                        get: { selected.contains(name) },
                        set: { checked in
                            if checked { selected.insert(name) } else { selected.remove(name) }
                        }
                    )) {
                        Text(name)
                    }
                }
                .listStyle(.inset)
                .frame(minHeight: 220)
            }
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.save")) {
                    Task {
                        isSaving = true
                        let ok = await model.updateContainerNetworkMembers(
                            networkName: network.name,
                            containers: selected.sorted()
                        )
                        isSaving = false
                        if ok { dismiss() } else { errorMessage = model.message }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isLoading || isSaving)
            }
        }
        .padding(20)
        .frame(width: 460, height: 380)
        .task {
            do {
                candidates = try await model.loadContainerNetworkCandidates()
            } catch {
                errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
            }
            isLoading = false
        }
    }
}

// MARK: - Compose 项目新建与详情管理弹窗

struct ContainerProjectCreateSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var sharePath = ""
    @State private var yamlContent = "services:\n  app:\n    image: nginx:alpine\n"
    @State private var buildImmediately = true
    @State private var detectedHint: String?
    @State private var isSubmitting = false
    @State private var outputLog = ""
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("container.project.create.title")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.create")) {
                    Task { await submit() }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || name.trimmingCharacters(in: .whitespaces).isEmpty || sharePath.trimmingCharacters(in: .whitespaces).isEmpty)
            }

            HStack(spacing: 10) {
                TextField(L10n.string("container.project.name"), text: $name)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 180)
                NasPathPickerField(
                    label: nil,
                    path: $sharePath,
                    mode: .folder,
                    compact: true,
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                ) { _ in
                    Task { await checkFolder() }
                }
                Button(L10n.string("container.project.detect")) {
                    Task { await checkFolder() }
                }
                .disabled(sharePath.trimmingCharacters(in: .whitespaces).isEmpty)
            }

            if let detectedHint {
                Text(detectedHint).font(.caption).foregroundStyle(.green)
            }
            if let errorMessage {
                Text(errorMessage).font(.callout).foregroundStyle(.red)
            }

            Text(L10n.string("container.project.yaml")).font(.headline)
            TextEditor(text: $yamlContent)
                .font(.system(size: 12, design: .monospaced))
                .frame(minHeight: 220)
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.25)))

            Toggle(L10n.string("container.project.build_now"), isOn: $buildImmediately)

            if !outputLog.isEmpty {
                Text(L10n.string("container.project.output")).font(.headline)
                ScrollView {
                    Text(outputLog)
                        .font(.system(size: 11, design: .monospaced))
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .textSelection(.enabled)
                        .padding(8)
                }
                .frame(height: 120)
                .background(Color(nsColor: .textBackgroundColor))
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.25)))
            }
        }
        .padding(20)
        .frame(minWidth: 660, minHeight: 500)
    }

    private func checkFolder() async {
        do {
            let info = try await model.loadContainerProjectShareInfo(path: sharePath)
            if info.hasExistingComposeFile && !info.existingContent.isEmpty {
                yamlContent = info.existingContent
                detectedHint = L10n.string("container.project.existing_found")
            } else {
                detectedHint = nil
            }
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage
        }
    }

    private func submit() async {
        isSubmitting = true
        errorMessage = nil
        do {
            let created = try await model.createContainerProject(
                ContainerProjectCreation(name: name, sharePath: sharePath, content: yamlContent)
            )
            if buildImmediately {
                _ = try await model.runContainerProjectAction(id: created.id, action: .build) { text in
                    await MainActor.run { outputLog = text }
                }
            }
            dismiss()
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isSubmitting = false
    }
}

struct ContainerProjectDetailSheet: View {
    @Bindable var model: ServiceManagementModel
    let projectID: String
    @Environment(\.dismiss) private var dismiss

    @State private var detail: ContainerProjectDetail?
    @State private var yamlContent = ""
    @State private var outputLog = ""
    @State private var isLoading = true
    @State private var isRunningAction = false
    @State private var confirmsDelete = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(detail?.name ?? projectID).font(.title3.weight(.semibold))
                    if let detail {
                        Text("\(detail.sharePath) · \(ServiceFormat.status(detail.status))")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                Spacer()
                Button(L10n.string("container.common.close")) { dismiss() }
            }

            HStack(spacing: 8) {
                Button(L10n.string("container.project.action.build")) { Task { await run(.build) } }
                Button(L10n.string("container.project.action.start")) { Task { await run(.start) } }
                Button(L10n.string("container.project.action.stop")) { Task { await run(.stop) } }
                Button(L10n.string("container.project.action.restart")) { Task { await run(.restart) } }
                Button(L10n.string("container.project.action.clean")) { Task { await run(.clean) } }
                Button(L10n.string("container.project.action.logs")) { Task { await loadLog() } }
                Spacer()
                if detail?.isPackageManaged == false {
                    Button(L10n.string("container.project.action.delete"), role: .destructive) {
                        confirmsDelete = true
                    }
                }
            }
            .disabled(isLoading || isRunningAction)

            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }

            HStack {
                Text(L10n.string("container.project.yaml")).font(.headline)
                Spacer()
                if detail?.isPackageManaged == false {
                    Button(L10n.string("container.project.save_yaml")) {
                        Task { await saveYAML() }
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(isLoading || isRunningAction)
                }
            }
            TextEditor(text: $yamlContent)
                .font(.system(size: 12, design: .monospaced))
                .frame(minHeight: 200)
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.25)))
                .disabled(detail?.isPackageManaged == true)

            HStack {
                Text(L10n.string("container.project.output")).font(.headline)
                if isRunningAction {
                    ProgressView().controlSize(.small)
                    Text(L10n.string("container.project.running_action")).font(.caption).foregroundStyle(.secondary)
                }
            }
            ScrollView {
                Text(outputLog)
                    .font(.system(size: 11, design: .monospaced))
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .textSelection(.enabled)
                    .padding(8)
            }
            .frame(minHeight: 140)
            .background(Color(nsColor: .textBackgroundColor))
            .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.25)))
        }
        .padding(20)
        .frame(minWidth: 740, minHeight: 580)
        .task { await loadDetail() }
        .confirmationDialog(L10n.string("container.project.confirm.delete.title"), isPresented: $confirmsDelete) {
            Button(L10n.string("container.project.action.delete"), role: .destructive) {
                Task {
                    if await model.deleteContainerProject(id: projectID) {
                        dismiss()
                    } else {
                        errorMessage = model.message
                    }
                }
            }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: {
            Text(L10n.string("container.project.confirm.delete.message", detail?.name ?? projectID))
        }
    }

    private func loadDetail() async {
        isLoading = true
        do {
            let loaded = try await model.loadContainerProjectDetail(id: projectID)
            detail = loaded
            yamlContent = loaded.content
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }

    private func saveYAML() async {
        isRunningAction = true
        errorMessage = nil
        do {
            detail = try await model.updateContainerProject(id: projectID, content: yamlContent)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isRunningAction = false
    }

    private func run(_ action: ContainerProjectAction) async {
        isRunningAction = true
        errorMessage = nil
        do {
            outputLog = try await model.runContainerProjectAction(id: projectID, action: action) { text in
                await MainActor.run { outputLog = text }
            }
            await loadDetail()
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isRunningAction = false
    }

    private func loadLog() async {
        isRunningAction = true
        errorMessage = nil
        do {
            outputLog = try await model.loadContainerProjectLog(id: projectID)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isRunningAction = false
    }
}

// MARK: - 注册表管理与映像导入/导出弹窗

struct ContainerRegistriesSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var snapshot: ContainerRegistrySnapshot?
    @State private var isLoading = true
    @State private var editingDraft: ContainerRegistryDraft?
    @State private var isCreatingNew = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("container.registry.title")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("container.registry.add")) {
                    isCreatingNew = true
                    editingDraft = ContainerRegistryDraft()
                }
                Button(L10n.string("container.common.close")) { dismiss() }
            }
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }
            if isLoading {
                ProgressView().frame(maxWidth: .infinity, minHeight: 240)
            } else {
                List(snapshot?.registries ?? []) { entry in
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            HStack(spacing: 6) {
                                Text(entry.name).fontWeight(.medium)
                                if entry.isCurrent {
                                    Text(L10n.string("container.registry.active"))
                                        .font(.caption2.weight(.semibold))
                                        .padding(.horizontal, 6)
                                        .padding(.vertical, 2)
                                        .background(Color.accentColor.opacity(0.15))
                                        .clipShape(Capsule())
                                }
                            }
                            Text(entry.url).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        if !entry.isCurrent {
                            Button(L10n.string("container.registry.use")) {
                                Task {
                                    if await model.selectContainerRegistry(name: entry.name) {
                                        await reload()
                                    } else {
                                        errorMessage = model.message
                                    }
                                }
                            }
                        }
                        Button(L10n.string("container.action.edit")) {
                            isCreatingNew = false
                            editingDraft = ContainerRegistryDraft(
                                name: entry.name,
                                url: entry.url,
                                enableMirror: entry.enableMirror,
                                mirrorURLs: entry.mirrorURLs,
                                enableTrustSelfSigned: entry.enableTrustSelfSigned,
                                username: entry.username
                            )
                        }
                        if !entry.isDefaultSynology && !entry.isCurrent {
                            Button(L10n.string("ui.2f9daa828907b93f"), role: .destructive) {
                                Task {
                                    if await model.deleteContainerRegistry(name: entry.name) {
                                        await reload()
                                    } else {
                                        errorMessage = model.message
                                    }
                                }
                            }
                        }
                    }
                }
                .listStyle(.inset)
            }
        }
        .padding(20)
        .frame(width: 620, height: 420)
        .task { await reload() }
        .sheet(isPresented: Binding(
            get: { editingDraft != nil },
            set: { if !$0 { editingDraft = nil } }
        )) {
            if let draft = editingDraft {
                ContainerRegistryEditorSubsheet(
                    model: model,
                    draft: draft,
                    isNew: isCreatingNew
                ) {
                    editingDraft = nil
                    Task { await reload() }
                }
            }
        }
    }

    private func reload() async {
        isLoading = true
        do {
            snapshot = try await model.loadContainerRegistries()
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }
}

private struct ContainerRegistryEditorSubsheet: View {
    @Bindable var model: ServiceManagementModel
    @State var draft: ContainerRegistryDraft
    let isNew: Bool
    let onSaved: () -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var mirrorsText: String
    @State private var originalMirrorEnabled: Bool
    @State private var originalMirrors: [String]
    @State private var isSaving = false
    @State private var errorMessage: String?

    init(model: ServiceManagementModel, draft: ContainerRegistryDraft, isNew: Bool, onSaved: @escaping () -> Void) {
        self.model = model
        _draft = State(initialValue: draft)
        self.isNew = isNew
        self.onSaved = onSaved
        _mirrorsText = State(initialValue: draft.mirrorURLs.joined(separator: "\n"))
        _originalMirrorEnabled = State(initialValue: draft.enableMirror)
        _originalMirrors = State(initialValue: draft.mirrorURLs)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string(isNew ? "container.registry.add" : "container.action.edit"))
                .font(.title3.weight(.semibold))
            Form {
                TextField(L10n.string("container.registry.name"), text: $draft.name)
                    .disabled(!isNew)
                TextField(L10n.string("container.registry.url"), text: $draft.url)
                Toggle(L10n.string("container.registry.trust_ssc"), isOn: $draft.enableTrustSelfSigned)
                TextField(L10n.string("container.registry.username"), text: $draft.username)
                SecureField(L10n.string("container.registry.password"), text: $draft.password)
                if !isNew {
                    Toggle(L10n.string("container.registry.mirror"), isOn: $draft.enableMirror)
                    if draft.enableMirror {
                        Text(L10n.string("container.registry.mirror_urls")).font(.caption).foregroundStyle(.secondary)
                        TextEditor(text: $mirrorsText)
                            .font(.system(size: 12, design: .monospaced))
                            .frame(height: 80)
                    }
                }
            }
            .formStyle(.grouped)
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.save")) {
                    Task { await save() }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSaving || draft.name.trimmingCharacters(in: .whitespaces).isEmpty || draft.url.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 480, height: 420)
    }

    private func save() async {
        isSaving = true
        var payload = draft
        let parsedMirrors = mirrorsText
            .split(whereSeparator: \.isNewline)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        payload.mirrorURLs = parsedMirrors
        payload.handleMirrorChange = (payload.enableMirror != originalMirrorEnabled) || (parsedMirrors != originalMirrors)
        let ok = isNew
            ? await model.createContainerRegistry(payload)
            : await model.updateContainerRegistry(payload)
        isSaving = false
        if ok { onSaved() } else { errorMessage = model.message }
    }
}

struct ContainerImagePathActionSheet: View {
    @Bindable var model: ServiceManagementModel
    let isImport: Bool
    let targetImage: ContainerImage?
    @Environment(\.dismiss) private var dismiss

    @State private var nasPath = ""
    @State private var isSubmitting = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string(isImport ? "container.image.action.import" : "container.image.action.export"))
                .font(.title3.weight(.semibold))
            Form {
                NasPathPickerField(
                    label: L10n.string(isImport ? "container.image.nas_file_path" : "container.image.export_folder"),
                    path: $nasPath,
                    mode: isImport ? .file(allowedExtensions: ["tar", "gz", "tgz", "txz", "xz", "bz2"]) : .folder,
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: !isImport) }
                )
            }
            .formStyle(.grouped)
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string(isImport ? "container.image.action.import" : "container.image.action.export")) {
                    Task {
                        isSubmitting = true
                        let ok: Bool
                        if isImport {
                            ok = await model.importContainerImage(dsmPath: nasPath)
                        } else if let targetImage {
                            ok = await model.exportContainerImage(repository: targetImage.repository, tag: targetImage.tag, dsmPath: nasPath)
                        } else {
                            ok = false
                        }
                        isSubmitting = false
                        if ok { dismiss() } else { errorMessage = model.message }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || nasPath.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 500)
    }
}
