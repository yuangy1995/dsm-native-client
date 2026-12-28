import AppKit
import DsmCore
import DsmLocalization
import SwiftUI
import UniformTypeIdentifiers

/// 共享文件夹管理页面（新增、编辑回收站/隐藏属性、删除）。
struct NasSharedFoldersView: View {
    private enum ActiveSheet: Identifiable {
        case create
        case edit(NasSharedFolder)

        var id: String {
            switch self {
            case .create: "create"
            case .edit(let folder): "edit-\(folder.name)"
            }
        }
    }

    let folders: [NasSharedFolder]
    var availableVolumes: [String] = []
    let isBusy: Bool
    let refresh: () async -> Void
    let onCreate: (NasSharedFolderDraft) async throws -> Void
    let onUpdate: (NasSharedFolderDraft) async throws -> Void
    let onDelete: (String) async throws -> Void

    @State private var searchText = ""
    @State private var activeSheet: ActiveSheet?
    @State private var pendingDelete: NasSharedFolder?
    @State private var feedbackMessage: String?
    @State private var feedbackIsError = false

    private var filteredFolders: [NasSharedFolder] {
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return folders }
        return folders.filter {
            $0.name.localizedCaseInsensitiveContains(query)
                || $0.description.localizedCaseInsensitiveContains(query)
                || $0.volumePath.localizedCaseInsensitiveContains(query)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(L10n.string("nas.shares.title"))
                        .font(.title2.weight(.semibold))
                    Text(L10n.string("nas.shares.subtitle", folders.count))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button {
                    activeSheet = .create
                } label: {
                    Label(L10n.string("nas.shares.create"), systemImage: "folder.badge.plus")
                }
                .buttonStyle(.borderedProminent)
                .disabled(isBusy)

                Button {
                    Task { await refresh() }
                } label: {
                    Label(L10n.string("ui.a4d302df47192b25"), systemImage: "arrow.clockwise")
                }
                .disabled(isBusy)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            if let feedbackMessage {
                HStack {
                    Image(systemName: feedbackIsError ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                        .foregroundStyle(feedbackIsError ? .red : .green)
                    Text(feedbackMessage)
                        .font(.callout)
                    Spacer()
                    Button(L10n.string("ui.2cd0f3be8738a86c")) { self.feedbackMessage = nil }
                        .buttonStyle(.borderless)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 8)
                .background((feedbackIsError ? Color.red : Color.green).opacity(0.08))
            }

            List(filteredFolders) { folder in
                HStack(spacing: 12) {
                    Image(systemName: folder.isUSBShare ? "externaldrive.fill" : "folder.fill")
                        .font(.title3)
                        .foregroundStyle(folder.hidden ? Color.secondary : Color.accentColor)
                    VStack(alignment: .leading, spacing: 3) {
                        HStack(spacing: 6) {
                            Text(folder.name)
                                .font(.headline)
                            Text(folder.volumePath)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            if folder.enableRecycleBin {
                                Text(L10n.string("nas.shares.badge.recycle"))
                                    .font(.caption2)
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 2)
                                    .background(Color.accentColor.opacity(0.12), in: Capsule())
                            }
                            if folder.hidden {
                                Text(L10n.string("nas.shares.badge.hidden"))
                                    .font(.caption2)
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 2)
                                    .background(Color.secondary.opacity(0.15), in: Capsule())
                            }
                        }
                        if !folder.description.isEmpty {
                            Text(folder.description)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                    Spacer()
                    if !folder.isUSBShare {
                        Button(L10n.string("photos.detail.edit")) {
                            activeSheet = .edit(folder)
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)
                        .disabled(isBusy)

                        Button(role: .destructive) {
                            pendingDelete = folder
                        } label: {
                            Image(systemName: "trash")
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)
                        .disabled(isBusy)
                        .help(L10n.string("nas.shares.delete"))
                    }
                }
                .padding(.vertical, 4)
            }
            .listStyle(.inset)
        }
        .macInlineSearch(text: $searchText, prompt: L10n.string("nas.shares.search"))
        .sheet(item: $activeSheet) { sheet in
            switch sheet {
            case .create:
                NasSharedFolderEditorSheet(
                    existing: nil,
                    availableVolumes: resolvedVolumeOptions,
                    defaultVolume: resolvedVolumeOptions.first ?? "/volume1",
                    onSubmit: { draft in
                        try await onCreate(draft)
                        feedbackIsError = false
                        feedbackMessage = L10n.string("nas.shares.created")
                    }
                )
            case .edit(let folder):
                NasSharedFolderEditorSheet(
                    existing: folder,
                    availableVolumes: resolvedVolumeOptions,
                    defaultVolume: folder.volumePath,
                    onSubmit: { draft in
                        try await onUpdate(draft)
                        feedbackIsError = false
                        feedbackMessage = L10n.string("nas.shares.updated")
                    }
                )
            }
        }
        .alert(
            L10n.string("nas.shares.deleteConfirmTitle"),
            isPresented: Binding(get: { pendingDelete != nil }, set: { if !$0 { pendingDelete = nil } }),
            presenting: pendingDelete
        ) { folder in
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { pendingDelete = nil }
            Button(L10n.string("nas.shares.delete"), role: .destructive) {
                let targetName = folder.name
                pendingDelete = nil
                Task {
                    do {
                        try await onDelete(targetName)
                        feedbackIsError = false
                        feedbackMessage = L10n.string("nas.shares.deleted")
                    } catch {
                        feedbackIsError = true
                        feedbackMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                    }
                }
            }
        } message: { folder in
            Text(L10n.string("nas.shares.deleteConfirmMessage", folder.name))
        }
    }

    private var resolvedVolumeOptions: [String] {
        var seen = Set<String>()
        let combined = (availableVolumes + folders.map(\.volumePath))
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty && !$0.hasPrefix("/volumeUSB") && seen.insert($0).inserted }
            .sorted()
        return combined.isEmpty ? ["/volume1"] : combined
    }
}

private struct NasSharedFolderEditorSheet: View {
    @Environment(\.dismiss) private var dismiss
    let existing: NasSharedFolder?
    let availableVolumes: [String]
    let onSubmit: (NasSharedFolderDraft) async throws -> Void

    @State private var draft: NasSharedFolderDraft
    @State private var isSaving = false
    @State private var errorMessage: String?

    init(
        existing: NasSharedFolder?,
        availableVolumes: [String],
        defaultVolume: String,
        onSubmit: @escaping (NasSharedFolderDraft) async throws -> Void
    ) {
        self.existing = existing
        var volumes = availableVolumes
        if !defaultVolume.isEmpty, !volumes.contains(defaultVolume) {
            volumes.insert(defaultVolume, at: 0)
        }
        self.availableVolumes = volumes.isEmpty ? ["/volume1"] : volumes
        self.onSubmit = onSubmit
        if let existing {
            _draft = State(initialValue: NasSharedFolderDraft(
                name: existing.name,
                volumePath: existing.volumePath,
                description: existing.description,
                enableRecycleBin: existing.enableRecycleBin,
                recycleBinAdminOnly: existing.recycleBinAdminOnly,
                hidden: existing.hidden
            ))
        } else {
            _draft = State(initialValue: NasSharedFolderDraft(volumePath: defaultVolume))
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(L10n.string(existing == nil ? "nas.shares.create" : "nas.shares.editTitle"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .background(MacGlassSurface(role: .toolbar))

            Form {
                TextField(L10n.string("nas.shares.name"), text: $draft.name)
                    .disabled(existing != nil)
                Picker(L10n.string("nas.shares.volume"), selection: $draft.volumePath) {
                    ForEach(availableVolumes, id: \.self) { volume in
                        Text(volume).tag(volume)
                    }
                }
                .disabled(existing != nil)
                TextField(L10n.string("nas.shares.description"), text: $draft.description)
                Toggle(L10n.string("nas.shares.enableRecycle"), isOn: $draft.enableRecycleBin)
                if draft.enableRecycleBin {
                    Toggle(L10n.string("nas.shares.recycleAdminOnly"), isOn: $draft.recycleBinAdminOnly)
                }
                Toggle(L10n.string("nas.shares.hideInNetwork"), isOn: $draft.hidden)
            }
            .formStyle(.grouped)

            if let errorMessage {
                Text(errorMessage)
                    .font(.caption)
                    .foregroundStyle(.red)
                    .padding(.horizontal, 18)
            }

            HStack {
                Spacer()
                Button(L10n.string("photos.detail.save")) {
                    Task {
                        isSaving = true
                        errorMessage = nil
                        defer { isSaving = false }
                        do {
                            try await onSubmit(draft)
                            dismiss()
                        } catch {
                            errorMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                        }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(draft.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isSaving)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 440, minHeight: 360)
    }
}

/// 反向代理规则与登录门户概览页面。
struct NasPortalAndReverseProxyView: View {
    let snapshot: NasPortalAndProxySnapshot
    let isBusy: Bool
    let refresh: () async -> Void
    let onCreateRule: (NasReverseProxyRule) async throws -> Void
    let onDeleteRule: (String) async throws -> Void

    @State private var showCreateSheet = false
    @State private var pendingDelete: NasReverseProxyRule?
    @State private var feedbackMessage: String?
    @State private var feedbackIsError = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    Text(L10n.string("nas.proxy.title"))
                        .font(.title2.weight(.semibold))
                    Spacer()
                    Button {
                        showCreateSheet = true
                    } label: {
                        Label(L10n.string("nas.proxy.addRule"), systemImage: "plus")
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(isBusy)

                    Button {
                        Task { await refresh() }
                    } label: {
                        Label(L10n.string("ui.a4d302df47192b25"), systemImage: "arrow.clockwise")
                    }
                    .disabled(isBusy)
                }

                if let feedbackMessage {
                    HStack {
                        Image(systemName: feedbackIsError ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                            .foregroundStyle(feedbackIsError ? .red : .green)
                        Text(feedbackMessage).font(.callout)
                        Spacer()
                        Button(L10n.string("ui.2cd0f3be8738a86c")) { self.feedbackMessage = nil }
                            .buttonStyle(.borderless)
                    }
                    .padding(10)
                    .background((feedbackIsError ? Color.red : Color.green).opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
                }

                if let portal = snapshot.portal {
                    GroupBox(L10n.string("nas.portal.section")) {
                        Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 8) {
                            GridRow {
                                Text(L10n.string("nas.portal.httpPort")).foregroundStyle(.secondary)
                                Text(verbatim: "\(portal.httpPort)").monospacedDigit()
                                Text(L10n.string("nas.portal.httpsPort")).foregroundStyle(.secondary)
                                Text(verbatim: "\(portal.httpsPort)").monospacedDigit()
                            }
                            GridRow {
                                Text(L10n.string("nas.portal.httpsRedirect")).foregroundStyle(.secondary)
                                Text(L10n.string(portal.enableHTTPSRedirect ? "nas.common.enabled" : "nas.common.disabled"))
                                Text(L10n.string("nas.portal.hsts")).foregroundStyle(.secondary)
                                Text(L10n.string(portal.enableHSTS ? "nas.common.enabled" : "nas.common.disabled"))
                            }
                            if portal.enableCustomDomain && !portal.customDomain.isEmpty {
                                GridRow {
                                    Text(L10n.string("nas.portal.customDomain")).foregroundStyle(.secondary)
                                    Text(portal.customDomain).textSelection(.enabled)
                                }
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(6)
                    }
                }

                GroupBox(L10n.string("nas.proxy.rulesSection", snapshot.rules.count)) {
                    if snapshot.rules.isEmpty {
                        ContentUnavailableView(
                            L10n.string("nas.proxy.emptyTitle"),
                            systemImage: "arrow.triangle.branch",
                            description: Text(L10n.string("nas.proxy.emptyDescription"))
                        )
                        .frame(minHeight: 160)
                    } else {
                        VStack(spacing: 8) {
                            ForEach(snapshot.rules) { rule in
                                HStack(spacing: 12) {
                                    VStack(alignment: .leading, spacing: 3) {
                                        Text(rule.description.isEmpty ? rule.frontendHost : rule.description)
                                            .font(.headline)
                                        Text(verbatim: "\(rule.frontendHTTPS ? "https" : "http")://\(rule.frontendHost):\(rule.frontendPort) → \(rule.backendHTTPS ? "https" : "http")://\(rule.backendHost):\(rule.backendPort)")
                                            .font(.caption.monospaced())
                                            .foregroundStyle(.secondary)
                                            .textSelection(.enabled)
                                    }
                                    Spacer()
                                    Button(role: .destructive) {
                                        pendingDelete = rule
                                    } label: {
                                        Image(systemName: "trash")
                                    }
                                    .buttonStyle(.bordered)
                                    .controlSize(.small)
                                    .disabled(isBusy)
                                }
                                .padding(8)
                                .background(Color.primary.opacity(0.04), in: RoundedRectangle(cornerRadius: 8))
                            }
                        }
                        .padding(4)
                    }
                }
            }
            .padding(20)
        }
        .sheet(isPresented: $showCreateSheet) {
            NasReverseProxyRuleEditorSheet { rule in
                try await onCreateRule(rule)
                feedbackIsError = false
                feedbackMessage = L10n.string("nas.proxy.created")
            }
        }
        .alert(
            L10n.string("nas.proxy.deleteTitle"),
            isPresented: Binding(get: { pendingDelete != nil }, set: { if !$0 { pendingDelete = nil } }),
            presenting: pendingDelete
        ) { rule in
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { pendingDelete = nil }
            Button(L10n.string("nas.shares.delete"), role: .destructive) {
                let targetUUID = rule.uuid
                pendingDelete = nil
                Task {
                    do {
                        try await onDeleteRule(targetUUID)
                        feedbackIsError = false
                        feedbackMessage = L10n.string("nas.proxy.deleted")
                    } catch {
                        feedbackIsError = true
                        feedbackMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                    }
                }
            }
        } message: { rule in
            Text(L10n.string("nas.proxy.deleteMessage", rule.description.isEmpty ? rule.frontendHost : rule.description))
        }
    }
}

private struct NasReverseProxyRuleEditorSheet: View {
    @Environment(\.dismiss) private var dismiss
    let onSubmit: (NasReverseProxyRule) async throws -> Void

    @State private var rule = NasReverseProxyRule()
    @State private var frontendPortText = "443"
    @State private var backendPortText = "8080"
    @State private var isSaving = false
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(L10n.string("nas.proxy.addRule"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .background(MacGlassSurface(role: .toolbar))

            Form {
                Section(L10n.string("nas.proxy.source")) {
                    TextField(L10n.string("nas.proxy.ruleName"), text: $rule.description)
                    TextField(L10n.string("nas.proxy.host"), text: $rule.frontendHost)
                    TextField(L10n.string("nas.proxy.port"), text: $frontendPortText)
                    Toggle(L10n.string("nas.proxy.useHTTPS"), isOn: $rule.frontendHTTPS)
                    if rule.frontendHTTPS {
                        Toggle(L10n.string("nas.portal.hsts"), isOn: $rule.frontendHSTS)
                    }
                }
                Section(L10n.string("nas.proxy.destination")) {
                    TextField(L10n.string("nas.proxy.host"), text: $rule.backendHost)
                    TextField(L10n.string("nas.proxy.port"), text: $backendPortText)
                    Toggle(L10n.string("nas.proxy.useHTTPS"), isOn: $rule.backendHTTPS)
                }
            }
            .formStyle(.grouped)

            if let errorMessage {
                Text(errorMessage).font(.caption).foregroundStyle(.red).padding(.horizontal, 18)
            }

            HStack {
                Spacer()
                Button(L10n.string("photos.detail.save")) {
                    Task {
                        isSaving = true
                        errorMessage = nil
                        defer { isSaving = false }
                        var updated = rule
                        updated.frontendPort = Int(frontendPortText) ?? 443
                        updated.backendPort = Int(backendPortText) ?? 8080
                        do {
                            try await onSubmit(updated)
                            dismiss()
                        } catch {
                            errorMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                        }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(rule.description.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || rule.frontendHost.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isSaving)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 460, minHeight: 440)
    }
}

/// TLS 证书、自动封锁名单、防火墙方案与会话安全明细页面。
struct NasCertificatesAndSecurityView: View {
    let snapshot: NasSecurityDetailsSnapshot
    let isBusy: Bool
    let refresh: () async -> Void
    let onDeleteAutoBlock: (String, Bool) async throws -> Void

    @State private var feedbackMessage: String?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    Text(L10n.string("nas.securityDetails.title"))
                        .font(.title2.weight(.semibold))
                    Spacer()
                    Button {
                        Task { await refresh() }
                    } label: {
                        Label(L10n.string("ui.a4d302df47192b25"), systemImage: "arrow.clockwise")
                    }
                    .disabled(isBusy)
                }

                if let feedbackMessage {
                    Text(feedbackMessage)
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }

                GroupBox(L10n.string("nas.certs.section", snapshot.certificates.count)) {
                    if snapshot.certificates.isEmpty {
                        Text(L10n.string("nas.certs.empty"))
                            .foregroundStyle(.secondary)
                            .padding(8)
                    } else {
                        VStack(spacing: 10) {
                            ForEach(snapshot.certificates) { cert in
                                VStack(alignment: .leading, spacing: 6) {
                                    HStack {
                                        Image(systemName: cert.isBroken ? "exclamationmark.shield.fill" : "checkmark.seal.fill")
                                            .foregroundStyle(cert.isBroken ? .red : .green)
                                        Text(cert.description.isEmpty ? cert.subject : cert.description)
                                            .font(.headline)
                                        if cert.isDefault {
                                            Text(L10n.string("nas.certs.default"))
                                                .font(.caption2)
                                                .padding(.horizontal, 6)
                                                .padding(.vertical, 2)
                                                .background(Color.accentColor.opacity(0.14), in: Capsule())
                                        }
                                        Spacer()
                                        Text(cert.signatureAlgorithm)
                                            .font(.caption2)
                                            .foregroundStyle(.secondary)
                                    }
                                    HStack(spacing: 16) {
                                        if !cert.subject.isEmpty {
                                            Text(L10n.string("nas.certs.subject", cert.subject)).font(.caption).foregroundStyle(.secondary)
                                        }
                                        if !cert.issuer.isEmpty {
                                            Text(L10n.string("nas.certs.issuer", cert.issuer)).font(.caption).foregroundStyle(.secondary)
                                        }
                                    }
                                    if !cert.validTill.isEmpty {
                                        Text(L10n.string("nas.certs.validRange", cert.validFrom, cert.validTill))
                                            .font(.caption2)
                                            .foregroundStyle(.tertiary)
                                    }
                                    if !cert.serviceNames.isEmpty {
                                        Text(L10n.string("nas.certs.services", cert.serviceNames.joined(separator: ", ")))
                                            .font(.caption2)
                                            .foregroundStyle(.secondary)
                                            .lineLimit(2)
                                    }
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .padding(10)
                                .background(Color.primary.opacity(0.04), in: RoundedRectangle(cornerRadius: 8))
                            }
                        }
                        .padding(4)
                    }
                }

                GroupBox(L10n.string("nas.securityDetails.sessionSection")) {
                    Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 8) {
                        if let timeout = snapshot.sessionTimeoutMinutes {
                            GridRow {
                                Text(L10n.string("nas.securityDetails.timeout")).foregroundStyle(.secondary)
                                Text(L10n.string("nas.common.minutes", timeout))
                            }
                        }
                        if let csrf = snapshot.enableCSRFProtection {
                            GridRow {
                                Text(L10n.string("nas.securityDetails.csrf")).foregroundStyle(.secondary)
                                Text(L10n.string(csrf ? "nas.common.enabled" : "nas.common.disabled"))
                            }
                        }
                        if let stay = snapshot.allowStaySignedIn {
                            GridRow {
                                Text(L10n.string("nas.securityDetails.staySignedIn")).foregroundStyle(.secondary)
                                Text(L10n.string(stay ? "nas.common.enabled" : "nas.common.disabled"))
                            }
                        }
                        if !snapshot.firewallProfiles.isEmpty {
                            GridRow {
                                Text(L10n.string("nas.securityDetails.firewallProfiles")).foregroundStyle(.secondary)
                                Text(snapshot.firewallProfiles.joined(separator: ", "))
                            }
                        }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(6)
                }

                GroupBox(L10n.string("nas.autoblock.section", snapshot.denyRules.count, snapshot.allowRules.count)) {
                    if snapshot.denyRules.isEmpty && snapshot.allowRules.isEmpty {
                        Text(L10n.string("nas.autoblock.empty"))
                            .foregroundStyle(.secondary)
                            .padding(8)
                    } else {
                        VStack(spacing: 6) {
                            ForEach(snapshot.denyRules + snapshot.allowRules) { entry in
                                HStack {
                                    Image(systemName: entry.isDeny ? "hand.raised.fill" : "checkmark.shield.fill")
                                        .foregroundStyle(entry.isDeny ? .red : .green)
                                    Text(entry.ip)
                                        .font(.callout.monospaced())
                                        .textSelection(.enabled)
                                    Text(L10n.string(entry.isDeny ? "nas.autoblock.deny" : "nas.autoblock.allow"))
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                    Spacer()
                                    Button(role: .destructive) {
                                        Task {
                                            do {
                                                try await onDeleteAutoBlock(entry.ip, entry.isDeny)
                                            } catch {
                                                feedbackMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                                            }
                                        }
                                    } label: {
                                        Image(systemName: "trash")
                                    }
                                    .buttonStyle(.bordered)
                                    .controlSize(.small)
                                    .disabled(isBusy)
                                }
                                .padding(6)
                            }
                        }
                    }
                }
            }
            .padding(20)
        }
    }
}

/// 实时打开文件句柄、系统健康、硬件静音、媒体索引、S.M.A.R.T. 计划与开机/关机事件任务总览页面。
struct NasOpenedFilesAndHealthView: View {
    let dashboard: NasSystemHealthDashboard
    let isBusy: Bool
    let refresh: () async -> Void
    let onSilenceBeep: () async throws -> Void
    let onReindexMedia: () async throws -> Void

    @State private var fileFilter = ""
    @State private var feedbackMessage: String?

    private var filteredFiles: [NasOpenedFileHandle] {
        let query = fileFilter.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return dashboard.openedFiles }
        return dashboard.openedFiles.filter {
            $0.filename.localizedCaseInsensitiveContains(query)
                || $0.path.localizedCaseInsensitiveContains(query)
                || $0.service.localizedCaseInsensitiveContains(query)
                || $0.user.localizedCaseInsensitiveContains(query)
        }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    Text(L10n.string("nas.health.title"))
                        .font(.title2.weight(.semibold))
                    Spacer()
                    Button {
                        Task {
                            do {
                                try await onSilenceBeep()
                                feedbackMessage = L10n.string("nas.health.beepSilenced")
                            } catch {
                                feedbackMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                            }
                        }
                    } label: {
                        Label(L10n.string("nas.health.silenceBeep"), systemImage: "speaker.slash")
                    }
                    .buttonStyle(.bordered)
                    .disabled(isBusy)

                    Button {
                        Task {
                            do {
                                try await onReindexMedia()
                                feedbackMessage = L10n.string("nas.health.reindexStarted")
                            } catch {
                                feedbackMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
                            }
                        }
                    } label: {
                        Label(L10n.string("nas.health.reindexMedia"), systemImage: "arrow.triangle.2.circlepath")
                    }
                    .buttonStyle(.bordered)
                    .disabled(isBusy)

                    Button {
                        Task { await refresh() }
                    } label: {
                        Label(L10n.string("ui.a4d302df47192b25"), systemImage: "arrow.clockwise")
                    }
                    .disabled(isBusy)
                }

                if let feedbackMessage {
                    Text(feedbackMessage)
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }

                GroupBox(L10n.string("nas.health.systemSection")) {
                    Grid(alignment: .leading, horizontalSpacing: 20, verticalSpacing: 8) {
                        if !dashboard.hostname.isEmpty {
                            GridRow {
                                Text(L10n.string("nas.health.hostname")).foregroundStyle(.secondary)
                                Text(dashboard.hostname).textSelection(.enabled)
                            }
                        }
                        if let net = dashboard.networkGeneral {
                            GridRow {
                                Text(L10n.string("nas.health.gateway")).foregroundStyle(.secondary)
                                Text(net.gateway).monospacedDigit()
                            }
                            if !net.dnsPrimary.isEmpty {
                                GridRow {
                                    Text(L10n.string("nas.health.dns")).foregroundStyle(.secondary)
                                    Text([net.dnsPrimary, net.dnsSecondary].filter { !$0.isEmpty }.joined(separator: ", ")).monospacedDigit()
                                }
                            }
                        }
                        if let idle = dashboard.internalHDIdleMinutes {
                            GridRow {
                                Text(L10n.string("nas.health.hdHibernation")).foregroundStyle(.secondary)
                                Text(idle > 0 ? L10n.string("nas.common.minutes", idle) : L10n.string("nas.common.disabled"))
                            }
                        }
                        if let reindexing = dashboard.isMediaReindexing {
                            GridRow {
                                Text(L10n.string("nas.health.mediaIndexing")).foregroundStyle(.secondary)
                                Text(L10n.string(reindexing ? "nas.health.indexingRunning" : "nas.health.indexingIdle"))
                            }
                        }
                        if let upsEnabled = dashboard.upsEnabled {
                            GridRow {
                                Text(L10n.string("nas.health.ups")).foregroundStyle(.secondary)
                                if upsEnabled {
                                    Text("\(dashboard.upsModel) (\(dashboard.upsChargePercent ?? 0)%)")
                                } else {
                                    Text(L10n.string("nas.common.disabled"))
                                }
                            }
                        }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(6)
                }

                GroupBox(L10n.string("nas.health.openedFilesSection", dashboard.openedFiles.count)) {
                    VStack(alignment: .leading, spacing: 8) {
                        TextField(L10n.string("nas.health.openedFilesSearch"), text: $fileFilter)
                            .textFieldStyle(.roundedBorder)
                        if filteredFiles.isEmpty {
                            Text(L10n.string("nas.health.openedFilesEmpty"))
                                .foregroundStyle(.secondary)
                                .padding(8)
                        } else {
                            ForEach(filteredFiles.prefix(60)) { handle in
                                HStack {
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(handle.filename)
                                            .font(.callout.weight(.medium))
                                            .lineLimit(1)
                                        Text(handle.path)
                                            .font(.caption2)
                                            .foregroundStyle(.secondary)
                                            .lineLimit(1)
                                            .truncationMode(.middle)
                                    }
                                    Spacer()
                                    Text(handle.service)
                                        .font(.caption)
                                        .padding(.horizontal, 6)
                                        .padding(.vertical, 2)
                                        .background(Color.primary.opacity(0.06), in: Capsule())
                                    if !handle.user.isEmpty {
                                        Text(handle.user)
                                            .font(.caption)
                                            .foregroundStyle(.secondary)
                                    }
                                }
                                .padding(.vertical, 3)
                            }
                        }
                    }
                    .padding(4)
                }

                if !dashboard.eventTasks.isEmpty {
                    GroupBox(L10n.string("nas.health.eventTasksSection", dashboard.eventTasks.count)) {
                        VStack(spacing: 6) {
                            ForEach(dashboard.eventTasks) { task in
                                HStack {
                                    Image(systemName: task.enabled ? "bolt.circle.fill" : "bolt.slash.circle")
                                        .foregroundStyle(task.enabled ? .green : .secondary)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(task.name).font(.callout.weight(.medium))
                                        Text("\(task.event) · \(task.owner)").font(.caption).foregroundStyle(.secondary)
                                    }
                                    Spacer()
                                    if !task.lastStartTime.isEmpty {
                                        Text(task.lastStartTime).font(.caption2).foregroundStyle(.tertiary)
                                    }
                                }
                                .padding(.vertical, 3)
                            }
                        }
                        .padding(4)
                    }
                }

                if !dashboard.smartSchedules.isEmpty {
                    GroupBox(L10n.string("nas.health.smartSchedulesSection", dashboard.smartSchedules.count)) {
                        VStack(spacing: 6) {
                            ForEach(dashboard.smartSchedules) { item in
                                HStack {
                                    Image(systemName: "stethoscope")
                                        .foregroundStyle(item.enabled ? Color.accentColor : .secondary)
                                    Text(item.name).font(.callout)
                                    Spacer()
                                    if !item.nextRun.isEmpty {
                                        Text(item.nextRun).font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                                .padding(.vertical, 3)
                            }
                        }
                        .padding(4)
                    }
                }
            }
            .padding(20)
        }
    }
}

/// 将日志列表导出为标准 CSV 文件。
@MainActor
enum NasLogsCSVExporter {
    static func export(entries: [NasLogEntry]) {
        guard !entries.isEmpty else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.commaSeparatedText]
        panel.nameFieldStringValue = "nas-logs.csv"
        panel.canCreateDirectories = true
        guard panel.runModal() == .OK, let url = panel.url else { return }

        let formatter = ISO8601DateFormatter()
        var lines = ["Time,Level,Source,Account,Message"]
        for entry in entries {
            let fields = [
                entry.date.map { formatter.string(from: $0) } ?? "",
                entry.level ?? "",
                entry.source ?? "",
                entry.account ?? "",
                entry.message
            ].map { field -> String in
                let escaped = field.replacingOccurrences(of: "\"", with: "\"\"")
                return "\"\(escaped)\""
            }
            lines.append(fields.joined(separator: ","))
        }
        try? lines.joined(separator: "\n").write(to: url, atomically: true, encoding: .utf8)
    }
}
