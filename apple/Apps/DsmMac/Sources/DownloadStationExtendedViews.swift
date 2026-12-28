import DsmCore
import DsmLocalization
import Foundation
import SwiftUI

// MARK: - ServiceManagementModel 下载管理扩展方法

extension ServiceManagementModel {
    func loadDownloadTaskDetails(id: String) async throws -> DownloadStationTaskDetails {
        try await repository.loadDownloadTaskDetails(id: id)
    }

    func changeDownloadTaskDestination(task: DownloadStationTask, destination: String) async -> Bool {
        await perform(module: .downloads, success: L10n.string("downloads.toast.destination_changed")) {
            let result = try await self.repository.changeDownloadTaskDestination(task: task, destination: destination)
            if result.status != .confirmedSuccess {
                throw AppError(
                    category: .conflict,
                    isRetryable: false,
                    safeUserMessage: L10n.string("download.edit.changed")
                )
            }
        }
    }

    func clearCompletedDownloads() async -> Bool {
        let finishedIDs = (downloads?.tasks ?? []).filter {
            let s = $0.status.lowercased()
            return s == "finished" || s == "completed"
        }.map(\.id)
        guard !finishedIDs.isEmpty else { return false }
        return await perform(module: .downloads, success: L10n.string("downloads.toast.cleared_completed")) {
            try await self.repository.deleteDownloadTasks(ids: finishedIDs, removeData: false)
        }
    }

    func pauseAllDownloads() async -> Bool {
        let ids = (downloads?.tasks ?? []).filter {
            Self.supportsDownloadAction(.pause, task: $0, supportsFinishSeeding: supportsDownloadFinishSeeding)
        }.map(\.id)
        guard !ids.isEmpty else { return false }
        return await perform(module: .downloads, success: L10n.string("ui.e92d259b77a73203")) {
            try await self.repository.controlDownloadTasks(ids: ids, action: .pause)
        }
    }

    func resumeAllDownloads() async -> Bool {
        let ids = (downloads?.tasks ?? []).filter {
            Self.supportsDownloadAction(.resume, task: $0, supportsFinishSeeding: supportsDownloadFinishSeeding)
        }.map(\.id)
        guard !ids.isEmpty else { return false }
        return await perform(module: .downloads, success: L10n.string("ui.d2dfb94bf1fdb4e6")) {
            try await self.repository.controlDownloadTasks(ids: ids, action: .resume)
        }
    }

    func createBatchDownloads(uris: [String], destination: String?, username: String?, password: String?) async -> Bool {
        let cleaned = uris.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        guard !cleaned.isEmpty else { return false }
        return await perform(module: .downloads, success: L10n.string("downloads.toast.batch_created", cleaned.count)) {
            try await self.repository.createDownloadTasksBatch(
                uris: cleaned,
                destination: destination,
                username: username,
                password: password
            )
        }
    }

    func loadBTFiles(taskID: String) async throws -> [DownloadBTFileEntry] {
        try await repository.loadDownloadTaskBTFiles(taskID: taskID)
    }

    func updateBTFiles(taskID: String, indices: [Int], wanted: Bool?, priority: String?) async -> Bool {
        do {
            try await repository.updateDownloadTaskBTFiles(taskID: taskID, indices: indices, wanted: wanted, priority: priority)
            message = L10n.string("downloads.toast.bt_files_updated")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func loadBTTrackers(taskID: String) async throws -> [DownloadBTTrackerEntry] {
        try await repository.loadDownloadTaskBTTrackers(taskID: taskID)
    }

    func addBTTrackers(taskID: String, trackers: [String]) async -> Bool {
        do {
            try await repository.addDownloadTaskBTTrackers(taskID: taskID, trackers: trackers)
            message = L10n.string("downloads.toast.tracker_added")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func deleteBTTrackers(taskID: String, trackers: [String]) async -> Bool {
        do {
            try await repository.deleteDownloadTaskBTTrackers(taskID: taskID, trackers: trackers)
            message = L10n.string("downloads.toast.tracker_deleted")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }

    func loadRSSSites() async throws -> [DownloadRSSSite] {
        try await repository.loadDownloadRSSSites()
    }

    func loadRSSFeeds(siteID: Int) async throws -> [DownloadRSSFeed] {
        try await repository.loadDownloadRSSFeeds(siteID: siteID)
    }

    func refreshRSSSite(_ site: DownloadRSSSite) async throws -> DownloadRSSRefreshReceipt {
        try await repository.refreshDownloadRSSSite(site)
    }

    func addRSSFeed(url: String, username: String?, password: String?) async throws {
        try await repository.addDownloadRSSFeed(url: url, username: username, password: password)
    }

    func deleteRSSFeeds(ids: [Int]) async throws {
        try await repository.deleteDownloadRSSFeeds(ids: ids)
    }

    func refreshAllRSSFeeds() async throws {
        try await repository.refreshAllDownloadRSSFeeds()
    }

    func listRSSFilters(feedID: Int) async throws -> [DownloadRSSFilterRule] {
        try await repository.listDownloadRSSFilters(feedID: feedID)
    }

    func saveRSSFilter(_ rule: DownloadRSSFilterRule) async throws {
        try await repository.saveDownloadRSSFilter(rule)
    }

    func deleteRSSFilters(ids: [Int]) async throws {
        try await repository.deleteDownloadRSSFilters(ids: ids)
    }

    func testRSSFilter(match: String, notMatch: String, isRegex: Bool, testString: String) async throws -> Bool {
        try await repository.testDownloadRSSFilter(match: match, notMatch: notMatch, isRegex: isRegex, testString: testString)
    }

    func loadDownloadAdvancedSettings() async throws -> DownloadAdvancedSettings {
        try await repository.loadDownloadAdvancedSettings()
    }

    func saveDownloadAdvancedSettings(_ settings: DownloadAdvancedSettings) async -> Bool {
        await perform(module: .downloads, success: L10n.string("downloads.toast.advanced_saved")) {
            try await self.repository.saveDownloadAdvancedSettings(settings)
        }
    }

    func toggleBTSearchPlugins(_ plugins: [DownloadBTSearchModule]) async -> Bool {
        do {
            try await repository.toggleDownloadBTSearchPlugins(plugins)
            message = L10n.string("downloads.toast.plugins_saved")
            messageIsError = false
            return true
        } catch {
            show(error)
            return false
        }
    }
}

// MARK: - 统一弹窗路由

enum DownloadStationActiveSheet: Identifiable {
    case rssManager
    case advancedSettings
    case batchURLs
    case editDestination(task: DownloadStationTask)

    var id: String {
        switch self {
        case .rssManager: "rss"
        case .advancedSettings: "advanced-settings"
        case .batchURLs: "batch-urls"
        case .editDestination(let task): "dest-\(task.id)"
        }
    }
}

struct DownloadStationActiveSheetContent: View {
    @Bindable var model: ServiceManagementModel
    let sheet: DownloadStationActiveSheet

    var body: some View {
        switch sheet {
        case .rssManager:
            DownloadRSSManagerSheet(model: model)
        case .advancedSettings:
            DownloadAdvancedSettingsSheet(model: model)
        case .batchURLs:
            DownloadBatchURLSheet(model: model)
        case .editDestination(let task):
            DownloadTaskDestinationSheet(model: model, task: task)
        }
    }
}

// MARK: - 增强任务详情面板（常规 / 子文件与优先级 / Tracker 管理 / Peer）

enum DownloadTaskDetailTab: String, CaseIterable, Identifiable {
    case general
    case files
    case trackers
    case peers

    var id: Self { self }

    var title: String {
        switch self {
        case .general: L10n.string("downloads.details.tab.general")
        case .files: L10n.string("downloads.details.tab.files")
        case .trackers: L10n.string("downloads.details.tab.trackers")
        case .peers: L10n.string("downloads.details.tab.peers")
        }
    }
}

struct DownloadTaskRichDetailPanel: View {
    @Bindable var model: ServiceManagementModel
    let task: DownloadStationTask
    let onEditDestination: (DownloadStationTask) -> Void

    @State private var tab: DownloadTaskDetailTab = .general
    @State private var details: DownloadStationTaskDetails?
    @State private var btFiles: [DownloadBTFileEntry] = []
    @State private var btTrackers: [DownloadBTTrackerEntry] = []
    @State private var newTrackersText = ""
    @State private var isLoading = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(task.title).font(.headline).lineLimit(1)
                Spacer()
                Picker("", selection: $tab) {
                    ForEach(DownloadTaskDetailTab.allCases) { item in
                        Text(item.title).tag(item)
                    }
                }
                .pickerStyle(.segmented)
                .frame(width: 300)
                Button(L10n.string("downloads.action.edit_destination")) {
                    onEditDestination(task)
                }
                .controlSize(.small)
            }
            .padding(.horizontal, 16)
            .padding(.top, 10)

            Group {
                switch tab {
                case .general: generalTab
                case .files: filesTab
                case .trackers: trackersTab
                case .peers: peersTab
                }
            }
            .frame(maxWidth: .infinity, minHeight: 150, maxHeight: 220, alignment: .topLeading)
        }
        .task(id: task.id) {
            await loadAllDetails()
        }
    }

    private func loadAllDetails() async {
        isLoading = true
        details = try? await model.loadDownloadTaskDetails(id: task.id)
        btFiles = (try? await model.loadBTFiles(taskID: task.id)) ?? []
        btTrackers = (try? await model.loadBTTrackers(taskID: task.id)) ?? []
        isLoading = false
    }

    private var generalTab: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 8) {
                    GridRow {
                        field(L10n.string("download.workspace.status"), ServiceFormat.status(task.status))
                        field(L10n.string("download.workspace.size"), MacDownloadFormat.bytes(task.sizeBytes))
                        field(L10n.string("download.workspace.progress"), task.progress.map(MacDownloadFormat.percent) ?? MacDownloadFormat.unknown)
                    }
                    GridRow {
                        field(L10n.string("download.workspace.downloaded"), MacDownloadFormat.bytes(task.downloadedBytes))
                        field(L10n.string("download.workspace.uploaded"), MacDownloadFormat.bytes(task.uploadedBytes))
                        field(
                            L10n.string("download.workspace.ratio"),
                            task.shareRatio.map { $0.formatted(.number.precision(.fractionLength(2)).locale(AppLanguageStore.shared.locale)) } ?? MacDownloadFormat.unknown
                        )
                    }
                    GridRow {
                        field(L10n.string("downloads.details.type"), details?.kind ?? MacDownloadFormat.unknown)
                        field(L10n.string("downloads.details.owner"), details?.owner ?? MacDownloadFormat.unknown)
                        field(
                            L10n.string("downloads.details.seeds_peers"),
                            "\(details?.connectedSeeders ?? 0) / \(details?.connectedLeechers ?? details?.totalPeers ?? 0)"
                        )
                    }
                }
                field(L10n.string("ui.0b7e2876922e4662"), task.destination ?? MacDownloadFormat.unknown)
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 12)
            .font(.callout)
        }
    }

    private func field(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).textSelection(.enabled)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    @ViewBuilder
    private var filesTab: some View {
        if !btFiles.isEmpty {
            List(btFiles) { file in
                HStack(spacing: 10) {
                    Toggle("", isOn: Binding(
                        get: { file.wanted },
                        set: { wanted in
                            Task {
                                if await model.updateBTFiles(taskID: task.id, indices: [file.index], wanted: wanted, priority: nil) {
                                    btFiles = (try? await model.loadBTFiles(taskID: task.id)) ?? btFiles
                                }
                            }
                        }
                    ))
                    .labelsHidden()
                    Text(file.name).lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Text(MacDownloadFormat.bytes(file.sizeBytes)).font(.caption).foregroundStyle(.secondary)
                    Text(MacDownloadFormat.percent(file.progress)).font(.caption).frame(width: 44, alignment: .trailing)
                    Picker("", selection: Binding(
                        get: { file.priority },
                        set: { priority in
                            Task {
                                if await model.updateBTFiles(taskID: task.id, indices: [file.index], wanted: nil, priority: priority) {
                                    btFiles = (try? await model.loadBTFiles(taskID: task.id)) ?? btFiles
                                }
                            }
                        }
                    )) {
                        Text(L10n.string("downloads.details.files.skip")).tag("skip")
                        Text(L10n.string("downloads.details.files.low")).tag("low")
                        Text(L10n.string("downloads.details.files.normal")).tag("normal")
                        Text(L10n.string("downloads.details.files.high")).tag("high")
                    }
                    .frame(width: 84)
                }
                .font(.caption)
            }
            .listStyle(.inset)
        } else if let legacyFiles = details?.files, !legacyFiles.isEmpty {
            List(Array(legacyFiles.enumerated()), id: \.offset) { _, file in
                HStack {
                    Text(file.name).lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Text(MacDownloadFormat.bytes(file.sizeBytes)).foregroundStyle(.secondary)
                    if let priority = file.priority { Text(priority).foregroundStyle(.secondary) }
                }
                .font(.caption)
            }
            .listStyle(.inset)
        } else if isLoading {
            ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            Text(L10n.string("downloads.details.files.empty"))
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private var trackersTab: some View {
        VStack(spacing: 6) {
            HStack(spacing: 8) {
                TextField(L10n.string("downloads.details.trackers.add_placeholder"), text: $newTrackersText)
                    .textFieldStyle(.roundedBorder)
                    .font(.caption)
                Button(L10n.string("downloads.details.trackers.add")) {
                    let urls = newTrackersText
                        .components(separatedBy: .whitespacesAndNewlines)
                        .filter { !$0.isEmpty }
                    newTrackersText = ""
                    Task {
                        if await model.addBTTrackers(taskID: task.id, trackers: urls) {
                            btTrackers = (try? await model.loadBTTrackers(taskID: task.id)) ?? btTrackers
                        }
                    }
                }
                .controlSize(.small)
                .disabled(newTrackersText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
            .padding(.horizontal, 16)

            if !btTrackers.isEmpty {
                List(btTrackers) { tracker in
                    HStack {
                        Text(tracker.displayAddress).lineLimit(1)
                        Spacer()
                        Text(tracker.status).foregroundStyle(.secondary)
                        Text("\(tracker.seeds)/\(tracker.peers)").foregroundStyle(.secondary)
                        Button(role: .destructive) {
                            Task {
                                if await model.deleteBTTrackers(taskID: task.id, trackers: [tracker.rawURL]) {
                                    btTrackers = (try? await model.loadBTTrackers(taskID: task.id)) ?? btTrackers
                                }
                            }
                        } label: {
                            Image(systemName: "trash")
                        }
                        .buttonStyle(.borderless)
                    }
                    .font(.caption)
                }
                .listStyle(.inset)
            } else if let legacy = details?.trackers, !legacy.isEmpty {
                List(Array(legacy.enumerated()), id: \.offset) { _, tracker in
                    HStack {
                        Text(tracker.displayAddress).lineLimit(1)
                        Spacer()
                        Text(tracker.status ?? "").foregroundStyle(.secondary)
                    }
                    .font(.caption)
                }
                .listStyle(.inset)
            } else {
                Text(L10n.string("downloads.details.trackers.empty"))
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    @ViewBuilder
    private var peersTab: some View {
        if let peers = details?.peers, !peers.isEmpty {
            List(Array(peers.enumerated()), id: \.offset) { _, peer in
                HStack {
                    Text(peer.address).font(.caption.monospaced())
                    if let client = peer.client { Text(client).foregroundStyle(.secondary) }
                    Spacer()
                    if let progress = peer.progress { Text(MacDownloadFormat.percent(progress)) }
                    Text(MacDownloadFormat.speed(peer.downloadBytesPerSecond)).foregroundStyle(.secondary)
                }
                .font(.caption)
            }
            .listStyle(.inset)
        } else {
            Text(L10n.string("downloads.details.peers.empty"))
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }
}

// MARK: - 修改保存位置弹窗

struct DownloadTaskDestinationSheet: View {
    @Bindable var model: ServiceManagementModel
    let task: DownloadStationTask
    @Environment(\.dismiss) private var dismiss

    @State private var destination: String
    @State private var isSaving = false

    init(model: ServiceManagementModel, task: DownloadStationTask) {
        self.model = model
        self.task = task
        _destination = State(initialValue: task.destination ?? "")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("downloads.action.edit_destination")).font(.title3.weight(.semibold))
            Text(task.title).font(.callout).foregroundStyle(.secondary).lineLimit(2)
            NasPathPickerField(
                label: L10n.string("ui.0b7e2876922e4662"),
                path: $destination,
                mode: .folder,
                transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
            )
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.save")) {
                    Task {
                        isSaving = true
                        let ok = await model.changeDownloadTaskDestination(task: task, destination: destination)
                        isSaving = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSaving || destination.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 500)
    }
}

// MARK: - 批量添加链接弹窗

struct DownloadBatchURLSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var urlsText = ""
    @State private var destination = ""
    @State private var requiresAuth = false
    @State private var username = ""
    @State private var password = ""
    @State private var isSubmitting = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string("downloads.batch.title")).font(.title3.weight(.semibold))
            Text(L10n.string("downloads.batch.placeholder")).font(.caption).foregroundStyle(.secondary)
            TextEditor(text: $urlsText)
                .font(.system(size: 12, design: .monospaced))
                .frame(height: 150)
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.25)))
            NasPathPickerField(
                label: L10n.string("ui.0b7e2876922e4662"),
                path: $destination,
                mode: .folder,
                transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
            )
            Toggle(L10n.string("downloads.batch.auth_toggle"), isOn: $requiresAuth)
            if requiresAuth {
                HStack {
                    TextField(L10n.string("downloads.batch.username"), text: $username)
                    SecureField(L10n.string("downloads.batch.password"), text: $password)
                }
                .textFieldStyle(.roundedBorder)
            }
            HStack {
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("ui.52b312406b04b9a7")) {
                    let lines = urlsText
                        .split(whereSeparator: \.isNewline)
                        .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                        .filter { !$0.isEmpty }
                    Task {
                        isSubmitting = true
                        let ok = await model.createBatchDownloads(
                            uris: lines,
                            destination: destination.isEmpty ? model.downloads?.defaultDestination : destination,
                            username: requiresAuth ? username : nil,
                            password: requiresAuth ? password : nil
                        )
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || urlsText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 540)
        .onAppear {
            destination = model.downloads?.defaultDestination ?? ""
        }
    }
}

// MARK: - RSS 订阅与自动下载规则管理弹窗

struct DownloadRSSManagerSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var sites: [DownloadRSSSite] = []
    @State private var selectedSiteID: Int?
    @State private var feeds: [DownloadRSSFeed] = []
    @State private var filters: [DownloadRSSFilterRule] = []
    @State private var rightTab = 0
    @State private var newFeedURL = ""
    @State private var editingFilter: DownloadRSSFilterRule?
    @State private var isLoading = true
    @State private var feedback: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("downloads.rss.title")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("downloads.rss.refresh_all")) {
                    Task {
                        try? await model.refreshAllRSSFeeds()
                        feedback = L10n.string("downloads.toast.rss_refreshed")
                        await loadSites()
                    }
                }
                Button(L10n.string("container.common.close")) { dismiss() }
            }

            HStack(spacing: 8) {
                TextField(L10n.string("downloads.rss.feed_url"), text: $newFeedURL)
                    .textFieldStyle(.roundedBorder)
                Button(L10n.string("downloads.rss.add_feed")) {
                    let url = newFeedURL
                    newFeedURL = ""
                    Task {
                        do {
                            try await model.addRSSFeed(url: url, username: nil, password: nil)
                            feedback = L10n.string("downloads.toast.rss_added")
                            await loadSites()
                        } catch {
                            feedback = (error as? AppError)?.safeUserMessage
                        }
                    }
                }
                .disabled(newFeedURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }

            if let feedback {
                Text(feedback).font(.caption).foregroundStyle(.secondary)
            }

            HSplitView {
                List(sites, selection: $selectedSiteID) { site in
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(site.title).fontWeight(.medium).lineLimit(1)
                        }
                        Spacer()
                        Button {
                            Task {
                                _ = try? await model.refreshRSSSite(site)
                                await loadSelectedSite()
                            }
                        } label: {
                            Image(systemName: "arrow.clockwise")
                        }
                        .buttonStyle(.borderless)
                        Button(role: .destructive) {
                            Task {
                                try? await model.deleteRSSFeeds(ids: [site.id])
                                feedback = L10n.string("downloads.toast.rss_deleted")
                                await loadSites()
                            }
                        } label: {
                            Image(systemName: "trash")
                        }
                        .buttonStyle(.borderless)
                    }
                    .tag(site.id)
                }
                .listStyle(.sidebar)
                .frame(minWidth: 210, maxWidth: 260)
                .overlay {
                    if !isLoading && sites.isEmpty {
                        Text(L10n.string("downloads.rss.empty_feeds")).foregroundStyle(.secondary)
                    }
                }

                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Picker("", selection: $rightTab) {
                            Text(L10n.string("downloads.rss.tab.items")).tag(0)
                            Text(L10n.string("downloads.rss.tab.filters")).tag(1)
                        }
                        .pickerStyle(.segmented)
                        .frame(width: 240)
                        Spacer()
                        if rightTab == 1, let selectedSiteID {
                            Button(L10n.string("downloads.rss.filter.add")) {
                                editingFilter = DownloadRSSFilterRule(
                                    feedID: selectedSiteID,
                                    destination: model.downloads?.defaultDestination ?? ""
                                )
                            }
                        }
                    }

                    if rightTab == 0 {
                        List(feeds) { item in
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(item.title).lineLimit(2)
                                    Text(MacDownloadFormat.bytes(item.sizeBytes)).font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button(L10n.string("downloads.rss.download_item")) {
                                    Task {
                                        _ = await model.createDownload(uri: item.downloadURI, destination: model.downloads?.defaultDestination)
                                    }
                                }
                                .controlSize(.small)
                            }
                        }
                        .listStyle(.inset)
                        .overlay {
                            if feeds.isEmpty {
                                Text(L10n.string("downloads.rss.empty_items")).foregroundStyle(.secondary)
                            }
                        }
                    } else {
                        List(filters) { rule in
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(rule.name).fontWeight(.medium)
                                    Text("\(rule.match) → \(rule.destination)").font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button(L10n.string("container.action.edit")) {
                                    editingFilter = rule
                                }
                                .controlSize(.small)
                                Button(role: .destructive) {
                                    if let id = rule.id {
                                        Task {
                                            try? await model.deleteRSSFilters(ids: [id])
                                            feedback = L10n.string("downloads.toast.rss_filter_deleted")
                                            await loadSelectedSite()
                                        }
                                    }
                                } label: {
                                    Image(systemName: "trash")
                                }
                                .buttonStyle(.borderless)
                            }
                        }
                        .listStyle(.inset)
                        .overlay {
                            if filters.isEmpty {
                                Text(L10n.string("downloads.rss.filter.empty")).foregroundStyle(.secondary)
                            }
                        }
                    }
                }
                .padding(.leading, 8)
            }
        }
        .padding(20)
        .frame(minWidth: 780, minHeight: 520)
        .task { await loadSites() }
        .onChange(of: selectedSiteID) { _, _ in Task { await loadSelectedSite() } }
        .sheet(item: $editingFilter) { rule in
            DownloadRSSFilterEditorSheet(model: model, rule: rule) {
                editingFilter = nil
                feedback = L10n.string("downloads.toast.rss_filter_saved")
                Task { await loadSelectedSite() }
            }
        }
    }

    private func loadSites() async {
        isLoading = true
        sites = (try? await model.loadRSSSites()) ?? []
        if selectedSiteID == nil || !sites.contains(where: { $0.id == selectedSiteID }) {
            selectedSiteID = sites.first?.id
        }
        await loadSelectedSite()
        isLoading = false
    }

    private func loadSelectedSite() async {
        guard let selectedSiteID else { feeds = []; filters = []; return }
        feeds = (try? await model.loadRSSFeeds(siteID: selectedSiteID)) ?? []
        filters = (try? await model.listRSSFilters(feedID: selectedSiteID)) ?? []
    }
}

private struct DownloadRSSFilterEditorSheet: View {
    @Bindable var model: ServiceManagementModel
    @State var rule: DownloadRSSFilterRule
    let onSaved: () -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var testTitle = ""
    @State private var testResult: Bool?
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string("downloads.rss.filter.add")).font(.title3.weight(.semibold))
            Form {
                TextField(L10n.string("downloads.rss.filter.name"), text: $rule.name)
                TextField(L10n.string("downloads.rss.filter.match"), text: $rule.match)
                TextField(L10n.string("downloads.rss.filter.not_match"), text: $rule.notMatch)
                NasPathPickerField(
                    label: L10n.string("ui.0b7e2876922e4662"),
                    path: $rule.destination,
                    mode: .folder,
                    transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                )
                Toggle(L10n.string("downloads.rss.filter.regex"), isOn: $rule.isRegex)
                Toggle(L10n.string("container.common.enabled"), isOn: $rule.isEnabled)
                HStack {
                    TextField(L10n.string("downloads.rss.filter.test_input"), text: $testTitle)
                    Button(L10n.string("downloads.rss.filter.test")) {
                        Task {
                            testResult = try? await model.testRSSFilter(
                                match: rule.match,
                                notMatch: rule.notMatch,
                                isRegex: rule.isRegex,
                                testString: testTitle
                            )
                        }
                    }
                    .disabled(testTitle.isEmpty)
                }
                if let testResult {
                    Text(L10n.string(testResult ? "downloads.rss.filter.matched" : "downloads.rss.filter.not_matched"))
                        .foregroundStyle(testResult ? .green : .orange)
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
                    Task {
                        do {
                            try await model.saveRSSFilter(rule)
                            onSaved()
                        } catch {
                            errorMessage = (error as? AppError)?.safeUserMessage
                        }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(rule.name.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(20)
        .frame(width: 500, height: 420)
    }
}

// MARK: - Download Station 2 完整高级设置弹窗（6 页签 + 7x24 计划表 + BT 搜索插件管理）

struct DownloadAdvancedSettingsSheet: View {
    @Bindable var model: ServiceManagementModel
    @Environment(\.dismiss) private var dismiss

    @State private var settings = DownloadAdvancedSettings()
    @State private var plugins: [DownloadBTSearchModule] = []
    @State private var selectedTab = 0
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("downloads.action.advanced_settings")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("container.editor.submit.save")) {
                    Task { await save() }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isLoading || isSaving)
            }

            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }

            if isLoading {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                TabView(selection: $selectedTab) {
                    locationTab.tabItem { Text(L10n.string("downloads.settings.tab.location")) }.tag(0)
                    btTab.tabItem { Text(L10n.string("downloads.settings.tab.bt")) }.tag(1)
                    ftpHttpTab.tabItem { Text(L10n.string("downloads.settings.tab.ftp_http")) }.tag(2)
                    extractTab.tabItem { Text(L10n.string("downloads.settings.tab.extract")) }.tag(3)
                    scheduleTab.tabItem { Text(L10n.string("downloads.settings.tab.schedule")) }.tag(4)
                    rssSearchTab.tabItem { Text(L10n.string("downloads.settings.tab.rss_search")) }.tag(5)
                }
            }
        }
        .padding(20)
        .frame(width: 740, height: 540)
        .task { await load() }
    }

    private func load() async {
        isLoading = true
        do {
            settings = try await model.loadDownloadAdvancedSettings()
            if let catalog = try? await model.loadDownloadSearchCatalog() {
                plugins = catalog.modules
            }
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage
        }
        isLoading = false
    }

    private func save() async {
        isSaving = true
        errorMessage = nil
        let ok = await model.saveDownloadAdvancedSettings(settings)
        if ok && !plugins.isEmpty {
            _ = await model.toggleBTSearchPlugins(plugins)
        }
        isSaving = false
        if ok { dismiss() } else { errorMessage = model.message }
    }

    private var locationTab: some View {
        Form {
            NasPathPickerField(
                label: L10n.string("ui.0b7e2876922e4662"),
                path: $settings.defaultDestination,
                mode: .folder,
                transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
            )
            Toggle(L10n.string("downloads.settings.watch_enable"), isOn: $settings.enableWatchFolder)
            if settings.enableWatchFolder {
                NasPathPickerField(
                    label: L10n.string("downloads.settings.watch_folder"),
                    path: $settings.watchFolderPath,
                    mode: .folder,
                    allowClear: true,
                    transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                    loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                )
                Toggle(L10n.string("downloads.settings.watch_delete"), isOn: $settings.deleteWatchedFile)
            }
        }
        .formStyle(.grouped)
    }

    private var btTab: some View {
        Form {
            TextField(L10n.string("downloads.settings.bt_tcp_port"), value: $settings.btTcpPort, format: .number)
            TextField(L10n.string("downloads.settings.bt_dht_port"), value: $settings.btDhtPort, format: .number)
            Picker(L10n.string("downloads.settings.bt_encrypt"), selection: $settings.btEncryptMode) {
                Text(L10n.string("downloads.settings.bt_encrypt.auto")).tag("auto")
                Text(L10n.string("downloads.settings.bt_encrypt.force")).tag("force")
                Text(L10n.string("downloads.settings.bt_encrypt.disable")).tag("disable")
            }
            TextField(L10n.string("downloads.settings.bt_max_peers"), value: $settings.btMaxPeers, format: .number)
            TextField(L10n.string("downloads.settings.bt_seeding_ratio"), value: $settings.btSeedingRatio, format: .number)
            TextField(L10n.string("downloads.settings.bt_seeding_time"), value: $settings.btSeedingIntervalMinutes, format: .number)
            Toggle(L10n.string("downloads.settings.bt_dht"), isOn: $settings.btEnableDHT)
            Toggle(L10n.string("downloads.settings.bt_upnp"), isOn: $settings.btEnablePortForwarding)
            Toggle(L10n.string("downloads.settings.bt_preview"), isOn: $settings.btEnablePreview)
            Toggle(L10n.string("downloads.settings.bt_auto_remove"), isOn: $settings.btEnableSeedingAutoRemove)
        }
        .formStyle(.grouped)
    }

    private var ftpHttpTab: some View {
        Form {
            TextField(L10n.string("downloads.settings.schedule_dl_rate"), value: $settings.ftpHttpMaxDownloadRate, format: .number)
            Toggle(L10n.string("downloads.settings.ftp_max_conn_enable"), isOn: $settings.enableFtpMaxConnections)
            if settings.enableFtpMaxConnections {
                TextField(L10n.string("downloads.settings.ftp_max_conn"), value: $settings.ftpMaxConnections, format: .number)
            }
        }
        .formStyle(.grouped)
    }

    private var extractTab: some View {
        Form {
            Toggle(L10n.string("downloads.settings.tab.extract"), isOn: $settings.enableAutoExtract)
            if settings.enableAutoExtract {
                Toggle(L10n.string("downloads.settings.extract_custom"), isOn: $settings.extractToCustomPath)
                if settings.extractToCustomPath {
                    NasPathPickerField(
                        label: L10n.string("downloads.settings.extract_path"),
                        path: $settings.extractPath,
                        mode: .folder,
                        allowClear: true,
                        transformPath: { $0.trimmingCharacters(in: CharacterSet(charactersIn: "/")) },
                        loadItems: { try await model.loadNasItems(in: $0, foldersOnly: true) }
                    )
                }
                Toggle(L10n.string("downloads.settings.extract_subfolder"), isOn: $settings.extractCreateSubfolder)
                Toggle(L10n.string("downloads.settings.extract_overwrite"), isOn: $settings.extractOverwrite)
                Toggle(L10n.string("downloads.settings.extract_delete"), isOn: $settings.extractDeleteArchive)
            }
        }
        .formStyle(.grouped)
    }

    private var scheduleTab: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Form {
                    TextField(L10n.string("downloads.settings.schedule_max_tasks"), value: $settings.maxActiveTasks, format: .number)
                    Toggle(L10n.string("downloads.settings.schedule_enable"), isOn: $settings.enableSchedule)
                    if settings.enableSchedule {
                        TextField(L10n.string("downloads.settings.schedule_dl_rate"), value: $settings.scheduleDownloadRate, format: .number)
                        TextField(L10n.string("downloads.settings.schedule_ul_rate"), value: $settings.scheduleUploadRate, format: .number)
                    }
                }
                .formStyle(.grouped)
                .frame(height: settings.enableSchedule ? 190 : 110)

                if settings.enableSchedule {
                    Text(L10n.string("downloads.settings.schedule_hint")).font(.caption).foregroundStyle(.secondary)
                    DownloadWeeklyScheduleGrid(grid: $settings.scheduleGrid)
                }
            }
            .padding(12)
        }
    }

    private var rssSearchTab: some View {
        Form {
            Section {
                TextField(L10n.string("downloads.settings.rss_interval"), value: $settings.rssUpdateIntervalMinutes, format: .number)
            }
            if !plugins.isEmpty {
                Section(L10n.string("downloads.settings.search_plugins")) {
                    ForEach(plugins.indices, id: \.self) { idx in
                        Toggle(plugins[idx].title, isOn: Binding(
                            get: { plugins[idx].isEnabled },
                            set: { enabled in
                                let item = plugins[idx]
                                plugins[idx] = DownloadBTSearchModule(id: item.id, title: item.title, isEnabled: enabled)
                            }
                        ))
                    }
                }
            }
        }
        .formStyle(.grouped)
    }
}

private struct DownloadWeeklyScheduleGrid: View {
    @Binding var grid: String
    private let dayIndices = Array(0..<7)
    private let hourIndices = Array(0..<24)

    var body: some View {
        let chars = Array(grid.count == 168 ? grid : String(repeating: "1", count: 168))
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 12) {
                legendDot(.green, L10n.string("downloads.settings.schedule_mode.immediate"))
                legendDot(.orange, L10n.string("downloads.settings.schedule_mode.limited"))
                legendDot(.secondary.opacity(0.4), L10n.string("downloads.settings.schedule_mode.paused"))
            }
            .font(.caption)

            ForEach(dayIndices, id: \.self) { day in
                HStack(spacing: 2) {
                    Text(dayLabel(day))
                        .font(.caption2)
                        .frame(width: 34, alignment: .leading)
                    ForEach(hourIndices, id: \.self) { hour in
                        let idx = day * 24 + hour
                        let state = chars[idx]
                        Button {
                            var mutable = chars
                            mutable[idx] = nextState(state)
                            grid = String(mutable)
                        } label: {
                            RoundedRectangle(cornerRadius: 2)
                                .fill(color(for: state))
                                .frame(width: 22, height: 18)
                        }
                        .buttonStyle(.plain)
                        .help("\(dayLabel(day)) \(String(format: "%02d:00", hour))")
                    }
                }
            }
        }
    }

    private func legendDot(_ color: Color, _ label: String) -> some View {
        HStack(spacing: 4) {
            RoundedRectangle(cornerRadius: 2).fill(color).frame(width: 12, height: 12)
            Text(label)
        }
    }

    private func dayLabel(_ day: Int) -> String {
        let symbols = Calendar.current.shortWeekdaySymbols
        return day < symbols.count ? symbols[day] : "\(day)"
    }

    private func nextState(_ char: Character) -> Character {
        switch char {
        case "1": "2"
        case "2": "0"
        default: "1"
        }
    }

    private func color(for char: Character) -> Color {
        switch char {
        case "1": .green.opacity(0.75)
        case "2": .orange.opacity(0.8)
        default: .secondary.opacity(0.25)
        }
    }
}
