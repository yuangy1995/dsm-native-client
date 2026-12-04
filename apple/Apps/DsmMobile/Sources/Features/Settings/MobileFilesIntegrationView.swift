import DsmCore
import DsmLocalization
import FileProvider
import Foundation
import Observation
import OSLog
import SwiftUI
import UIKit

/// 封装系统“文件”位置的注册、信号、本地修改捕获与移除。
protocol MobileFilesDomainControlling: Sendable {
    func registrations() async throws -> [UUID: Bool]
    func add(_ location: MobileFilesLocation) async throws
    func signal(_ location: MobileFilesLocation) async throws
    func captureLocalChanges(_ location: MobileFilesLocation) async throws
    func recover(_ record: DesktopDriveWritebackRecord, location: MobileFilesLocation) async throws
    func settle(_ location: MobileFilesLocation) async throws
    func remove(_ location: MobileFilesLocation) async throws
}

struct MobileFilesDomainController: MobileFilesDomainControlling {
    func registrations() async throws -> [UUID: Bool] {
        try await withCheckedThrowingContinuation { continuation in
            NSFileProviderManager.getDomainsWithCompletionHandler { domains, error in
                if let error {
                    continuation.resume(throwing: error)
                } else {
                    let result = Dictionary(
                        domains.compactMap { domain in
                            UUID(uuidString: domain.identifier.rawValue).map { ($0, domain.userEnabled) }
                        },
                        uniquingKeysWith: { _, latest in latest }
                    )
                    continuation.resume(returning: result)
                }
            }
        }
    }

    func add(_ location: MobileFilesLocation) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            NSFileProviderManager.add(location.domain) { error in
                if let error { continuation.resume(throwing: error) } else { continuation.resume() }
            }
        }
    }

    func signal(_ location: MobileFilesLocation) async throws {
        let manager = try manager(location)
        try await manager.signalEnumerator(for: .rootContainer)
        try await manager.signalEnumerator(for: .workingSet)
    }

    func captureLocalChanges(_ location: MobileFilesLocation) async throws {
        try MobileFilesDependencies.localBridge(for: location).storage.capturePendingFiles()
    }

    func recover(_ record: DesktopDriveWritebackRecord, location: MobileFilesLocation) async throws {
        try await MobileFilesDependencies.localBridge(for: location).recover(record)
    }

    func settle(_ location: MobileFilesLocation) async throws {
        try MobileFilesDependencies.localBridge(for: location).storage.requireNoUnsavedChanges()
    }

    func remove(_ location: MobileFilesLocation) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            NSFileProviderManager.remove(location.domain) { error in
                if let error { continuation.resume(throwing: error) } else { continuation.resume() }
            }
        }
    }

    private func manager(_ location: MobileFilesLocation) throws -> NSFileProviderManager {
        guard let manager = NSFileProviderManager(for: location.domain) else {
            throw NSFileProviderError(.providerNotFound)
        }
        return manager
    }
}

struct MobileFilesLocationState: Identifiable {
    let location: MobileFilesLocation
    let registered: Bool
    let systemEnabled: Bool
    let hasAccess: Bool
    let paused: Bool
    let editing: Bool
    let deleting: Bool
    let records: [DesktopDriveWritebackRecord]
    var id: UUID { location.id }

    var statusKey: String {
        if !registered { return "ios.settings.files.status.not_added" }
        if !hasAccess { return "ios.settings.files.status.changed" }
        if !systemEnabled { return "ios.settings.files.status.enable_in_files" }
        if paused { return "ios.settings.files.status.paused" }
        return "ios.settings.files.status.available"
    }
}

/// 管理当前 NAS 在系统“文件” App 中的位置、读写/删除独立授权以及安全移除流程。
@MainActor
@Observable
final class MobileFilesIntegrationModel {
    private static let logger = Logger(subsystem: "io.github.qwertyuiop1995.dsmnativeclient.mobile", category: "FilesLocation")

    let locations: MobileFilesLocationStore
    let accounts: MobileExtensionAccountStore
    let domains: any MobileFilesDomainControlling
    private let currentProfile: () -> NasProfile?
    private let toasts: LSToastCenter

    private(set) var rows: [MobileFilesLocationState] = []
    private(set) var loading = false
    private(set) var busy = false
    private(set) var hasLoaded = false

    init(
        locations: MobileFilesLocationStore,
        accounts: MobileExtensionAccountStore,
        domains: any MobileFilesDomainControlling = MobileFilesDomainController(),
        toasts: LSToastCenter,
        currentProfile: @escaping () -> NasProfile?
    ) {
        self.locations = locations
        self.accounts = accounts
        self.domains = domains
        self.toasts = toasts
        self.currentProfile = currentProfile
    }

    func reload() async {
        guard !loading else { return }
        loading = true
        defer { loading = false }
        do {
            try await readRows()
            hasLoaded = true
        } catch {
            hasLoaded = true
            toasts.show(message(for: error), kind: .error)
        }
    }

    func add() async {
        await perform(successToast: L10n.string("ios.settings.files.added.toast")) {
            var stage = "account"
            do {
                let account = try self.account()
                stage = "reserve"
                let location = try self.locations.reserve(account: account)
                stage = "configuration"
                let store = try self.locations.configurationStore(id: location.id)
                if try await store.configuration(mappingID: location.id) == nil {
                    try await store.saveConnection(profile: account.connection.profile, capabilities: account.connection.capabilitySet)
                    try await store.saveMapping(location.mapping)
                    try await store.setMappingState(.available, mappingID: location.id)
                }
                stage = "account-recheck"
                try self.requireCurrent(location)
                stage = "registration-list"
                let isRegistered = try await self.domains.registrations()[location.id] != nil
                if !isRegistered {
                    stage = "registration-add"
                    try await self.domains.add(location)
                }
                stage = "account-recheck"
                try self.requireCurrent(location)
                stage = "registration-readback"
                guard try await self.domains.registrations()[location.id] != nil else {
                    throw NSFileProviderError(.providerNotFound)
                }
            } catch {
                Self.logFailure(error, stage: stage)
                throw error
            }
        }
    }

    func setPaused(_ paused: Bool, location: MobileFilesLocation) async {
        await perform {
            if paused { try self.requireLocalAccess(location) } else { try self.requireCurrent(location) }
            let store = try self.locations.configurationStore(id: location.id)
            try await store.setMappingPaused(paused, mappingID: location.id)
            if !paused {
                try await store.setMappingState(.available, mappingID: location.id)
                try await store.setProviderAvailable(true)
            }
            try await self.domains.signal(location)
        }
    }

    func setEditing(_ enabled: Bool, location: MobileFilesLocation) async {
        await changeAuthorization(location) { try $0.setEnabled(enabled, mappingID: location.id) }
    }

    func setDeleting(_ enabled: Bool, location: MobileFilesLocation) async {
        await changeAuthorization(location) { try $0.setDeletionEnabled(enabled, mappingID: location.id) }
    }

    func retry(_ record: DesktopDriveWritebackRecord, location: MobileFilesLocation) async {
        await perform {
            try self.requireCurrent(location)
            let journal = try self.locations.writebackStore(id: location.id)
            do {
                let lease = try journal.lock(mappingID: location.id)
                defer { withExtendedLifetime(lease) {} }
                guard var current = try journal.pendingRecords(mappingID: location.id).first(where: { $0.id == record.id }),
                      try journal.isEnabled(mappingID: location.id),
                      try (!current.isDeletion || journal.isDeletionEnabled(mappingID: location.id)) else {
                    throw DesktopDriveWritebackError.disabled
                }
                current.allowOverwrite = true
                if current.phase == .conflict { current.phase = .prepared }
                try journal.save(current)
            }
            try await self.domains.recover(record, location: location)
        }
    }

    func exportURL(_ record: DesktopDriveWritebackRecord, location: MobileFilesLocation) throws -> URL {
        try requireLocalAccess(location)
        let journal = try locations.writebackStore(id: location.id)
        let lease = try journal.lock(mappingID: location.id)
        defer { withExtendedLifetime(lease) {} }
        guard let current = try journal.pendingRecords(mappingID: location.id).first(where: { $0.id == record.id }),
              let hash = current.contentHash else {
            throw DesktopDriveWritebackError.invalidItem
        }
        let url = try journal.contentURL(for: current)
        guard try DesktopDriveWritebackStore.hash(of: url) == hash else {
            throw DesktopDriveWritebackError.invalidItem
        }
        return url
    }

    func stop(_ record: DesktopDriveWritebackRecord, location: MobileFilesLocation, exportedCopy: Bool = false) async {
        await changeAuthorization(location, requiresNetworkAccess: false) { journal in
            guard let current = try journal.pendingRecords(mappingID: location.id).first(where: { $0.id == record.id }) else { return }
            guard current.contentHash == nil || exportedCopy else { throw DesktopDriveWritebackError.pendingChanges }
            try journal.keepLocally(current)
        }
    }

    func remove(_ location: MobileFilesLocation) async -> Bool {
        var succeeded = false
        await perform(successToast: L10n.string("ios.settings.files.removed.toast")) {
            try self.requireLocalAccess(location)
            let journal = try self.locations.writebackStore(id: location.id)
            try journal.requireNoPendingChanges(mappingID: location.id)
            let store = try self.locations.configurationStore(id: location.id)
            let runtime = try await store.runtime(mappingID: location.id)
            if (try? self.requireCurrent(location)) != nil, !runtime.isManuallyPaused,
               try await store.isProviderAvailable(), try await self.domains.registrations()[location.id] == true {
                try await self.domains.settle(location)
            }
            try self.requireLocalAccess(location)
            let lease = try journal.lock(mappingID: location.id)
            defer { withExtendedLifetime(lease) {} }
            try journal.requireNoPendingChanges(mappingID: location.id)
            // 先暂停并禁用远端请求；若系统移除失败，位置保持安全暂停状态。
            try await store.setMappingPaused(true, mappingID: location.id)
            try await store.setProviderAvailable(false)
            try await self.domains.remove(location)
            guard try await self.domains.registrations()[location.id] == nil else {
                throw NSFileProviderError(.cannotSynchronize)
            }
            try self.locations.remove(location)
            // 保留恢复目录，绝不随移除位置清空尚未确认的本机副本。
            succeeded = true
        }
        return succeeded
    }

    private func account() throws -> MobileExtensionAccount {
        guard let profile = currentProfile(),
              let account = try accounts.accounts().first(where: {
                  $0.identity == MobileWorkspaceIdentity(profile)
                      && $0.profile.pinnedCertificateSHA256 == profile.pinnedCertificateSHA256
              }) else {
            throw NSFileProviderError(.notAuthenticated)
        }
        return account
    }

    private func requireLocalAccess(_ location: MobileFilesLocation) throws {
        guard let profile = currentProfile(),
              MobileWorkspaceIdentity(profile) == location.identity,
              try locations.location(id: location.id) == location else {
            throw NSFileProviderError(.notAuthenticated)
        }
    }

    private func requireCurrent(_ location: MobileFilesLocation) throws {
        guard let profile = currentProfile(),
              MobileWorkspaceIdentity(profile) == location.identity,
              profile.pinnedCertificateSHA256 == location.profile.pinnedCertificateSHA256 else {
            throw NSFileProviderError(.notAuthenticated)
        }
        _ = try locations.requireCurrent(location, accounts: accounts)
    }

    private func readRows() async throws {
        guard let profile = currentProfile() else { throw NSFileProviderError(.notAuthenticated) }
        let identity = MobileWorkspaceIdentity(profile)
        let registrations = try await domains.registrations()
        var result: [MobileFilesLocationState] = []
        for location in try locations.locations() where location.identity == identity {
            if registrations[location.id] != nil {
                try await domains.captureLocalChanges(location)
            }
            let store = try locations.configurationStore(id: location.id)
            let journal = try locations.writebackStore(id: location.id)
            let runtime = try await store.runtime(mappingID: location.id)
            result.append(
                MobileFilesLocationState(
                    location: location,
                    registered: registrations[location.id] != nil,
                    systemEnabled: registrations[location.id] == true,
                    hasAccess: (try? locations.requireCurrent(location, accounts: accounts)) != nil
                        && profile.pinnedCertificateSHA256 == location.profile.pinnedCertificateSHA256,
                    paused: runtime.isManuallyPaused,
                    editing: try journal.isEnabled(mappingID: location.id),
                    deleting: try journal.isDeletionEnabled(mappingID: location.id),
                    records: try journal.pendingRecords(mappingID: location.id)
                )
            )
        }
        guard currentProfile().map(MobileWorkspaceIdentity.init) == identity else {
            throw NSFileProviderError(.notAuthenticated)
        }
        rows = result
    }

    private func changeAuthorization(
        _ location: MobileFilesLocation,
        requiresNetworkAccess: Bool = true,
        operation: (DesktopDriveWritebackStore) throws -> Void
    ) async {
        await perform {
            if requiresNetworkAccess { try self.requireCurrent(location) } else { try self.requireLocalAccess(location) }
            let journal = try self.locations.writebackStore(id: location.id)
            do {
                let lease = try journal.lock(mappingID: location.id)
                defer { withExtendedLifetime(lease) {} }
                try operation(journal)
            }
            try await self.domains.signal(location)
        }
    }

    private func perform(successToast: String? = nil, _ operation: () async throws -> Void) async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        var readingRows = false
        do {
            try await operation()
            readingRows = true
            try await readRows()
            hasLoaded = true
            if let successToast {
                toasts.show(successToast, kind: .success)
            }
        } catch {
            if readingRows { Self.logFailure(error, stage: "rows-readback") }
            toasts.show(message(for: error), kind: .error)
            try? await readRows()
        }
    }

    private static func logFailure(_ error: Error, stage: String) {
        let issue = error as NSError
        logger.error("files-location failed stage=\(stage, privacy: .public) domain=\(issue.domain, privacy: .public) code=\(issue.code, privacy: .public)")
    }

    private func message(for error: Error) -> String {
        if (error as? NSFileProviderError)?.code == .notAuthenticated {
            return L10n.string("ios.settings.files.error.sign_in")
        }
        if #available(iOS 17.1, *) {
            let issue = error as NSError
            let underlying = issue.userInfo[NSUnderlyingErrorKey] as? NSError
            if issue.domain == NSFileProviderErrorDomain,
               issue.code == NSFileProviderError.applicationExtensionNotFound.rawValue
                || (issue.code == NSFileProviderError.providerNotFound.rawValue
                    && underlying?.domain == NSFileProviderErrorDomain
                    && underlying?.code == NSFileProviderError.applicationExtensionNotFound.rawValue) {
                return L10n.string("ios.settings.files.error.extension_unavailable")
            }
        }
        if let failure = error as? DesktopDriveWritebackError, failure == .pendingChanges || failure == .busy {
            return L10n.string("ios.settings.files.error.pending")
        }
        return L10n.string("ios.settings.files.error.generic")
    }
}

/// 系统“文件”位置集成全屏子页面。
struct MobileFilesIntegrationView: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext

    @State private var integration: MobileFilesIntegrationModel?
    @State private var unavailable = false

    var body: some View {
        Group {
            if let integration {
                MobileFilesIntegrationContentView(
                    integration: integration,
                    deviceName: context.profile.displayName,
                    toasts: model.toasts
                )
            } else if unavailable {
                LSEmptyState(
                    systemImage: "folder.badge.gearshape",
                    title: L10n.string("ios.settings.files.unavailable.title"),
                    message: L10n.string("ios.settings.files.unavailable.message")
                )
            } else {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.settings.files_integration"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            guard integration == nil, !unavailable else { return }
            do {
                guard let access = model.session.extensionAccess else {
                    throw MobileExtensionAccountError.unavailable
                }
                let created = MobileFilesIntegrationModel(
                    locations: try .live(),
                    accounts: access.accounts,
                    toasts: model.toasts,
                    currentProfile: { [session = model.session, id = context.id] in
                        session.context(for: id)?.profile
                    }
                )
                integration = created
                await created.reload()
            } catch {
                unavailable = true
            }
        }
    }
}

private struct MobileFilesIntegrationContentView: View {
    let integration: MobileFilesIntegrationModel
    let deviceName: String
    let toasts: LSToastCenter

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                if integration.loading && !integration.hasLoaded {
                    ProgressView()
                        .padding(.top, 48)
                } else if integration.hasLoaded && integration.rows.isEmpty {
                    LSEmptyState(
                        systemImage: "folder.badge.plus",
                        title: L10n.string("ios.settings.files.empty.title"),
                        message: L10n.string("ios.settings.files.empty.message", deviceName)
                    ) {
                        Button(L10n.string("ios.settings.files.add")) {
                            Task { await integration.add() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(integration.busy || integration.loading)
                        .accessibilityIdentifier("settings.files.add")
                    }
                } else {
                    LSFormSection(title: L10n.string("ios.settings.files.section.locations")) {
                        ForEach(integration.rows) { row in
                            NavigationLink {
                                MobileFilesLocationDetailView(
                                    integration: integration,
                                    location: row.location,
                                    toasts: toasts
                                )
                            } label: {
                                LSValueRow(
                                    systemImage: "externaldrive.connected.to.line.below",
                                    label: row.location.profile.displayName,
                                    value: L10n.string(row.statusKey)
                                )
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("settings.files.row")
                        }
                    }

                    if !integration.rows.contains(where: { $0.registered && $0.hasAccess }) {
                        Button(L10n.string("ios.settings.files.add")) {
                            Task { await integration.add() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(integration.busy || integration.loading)
                        .accessibilityIdentifier("settings.files.add")
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .refreshable { await integration.reload() }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    Task { await integration.reload() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .disabled(integration.busy || integration.loading)
                .accessibilityLabel(L10n.string("ios.settings.files.refresh"))
            }
        }
    }
}

private struct MobileFilesLocationDetailView: View {
    let integration: MobileFilesIntegrationModel
    let location: MobileFilesLocation
    let toasts: LSToastCenter

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var confirmsEditing = false
    @State private var confirmsDeleting = false
    @State private var confirmsRemove = false
    @State private var retrying: DesktopDriveWritebackRecord?
    @State private var stopping: DesktopDriveWritebackRecord?
    @State private var exporting: ExportRequest?

    private struct ExportRequest: Identifiable {
        let id = UUID()
        let record: DesktopDriveWritebackRecord
        let url: URL
        let stopAfterExport: Bool
    }

    private var row: MobileFilesLocationState? {
        integration.rows.first { $0.id == location.id }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                if let row {
                    LSFormSection(
                        title: L10n.string("ios.settings.files.section.controls"),
                        footer: footerText(for: row)
                    ) {
                        LSToggleRow(
                            systemImage: "pause.circle",
                            label: L10n.string("ios.settings.files.pause"),
                            isOn: Binding(
                                get: { row.paused },
                                set: { value in Task { await integration.setPaused(value, location: location) } }
                            ),
                            identifier: "settings.files.pause"
                        )
                        .disabled(!row.hasAccess && row.paused)

                        LSToggleRow(
                            systemImage: "pencil",
                            label: L10n.string("ios.settings.files.editing"),
                            isOn: Binding(
                                get: { row.editing },
                                set: { value in
                                    if value {
                                        confirmsEditing = true
                                    } else {
                                        Task { await integration.setEditing(false, location: location) }
                                    }
                                }
                            ),
                            identifier: "settings.files.editing"
                        )
                        .disabled(!row.hasAccess)

                        LSToggleRow(
                            systemImage: "trash",
                            label: L10n.string("ios.settings.files.deleting"),
                            isOn: Binding(
                                get: { row.deleting },
                                set: { value in
                                    if value {
                                        confirmsDeleting = true
                                    } else {
                                        Task { await integration.setDeleting(false, location: location) }
                                    }
                                }
                            ),
                            identifier: "settings.files.deleting"
                        )
                        .disabled(!row.editing || !row.hasAccess)
                    }

                    LSFormSection(title: L10n.string("ios.settings.files.pending.section")) {
                        if row.records.isEmpty {
                            HStack(spacing: 12) {
                                Image(systemName: "checkmark.circle")
                                    .font(.system(size: 17, weight: .medium))
                                    .foregroundStyle(palette.success)
                                    .frame(width: 24)
                                Text(L10n.string("ios.settings.files.pending.empty"))
                                    .foregroundStyle(.secondary)
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, 16)
                            .frame(minHeight: LSMetrics.rowHeight)
                        } else {
                            ForEach(row.records) { record in
                                recordRow(record, state: row)
                            }
                        }
                    }

                    Button { confirmsRemove = true } label: {
                        Text(L10n.string("ios.settings.files.remove"))
                            .font(.body.weight(.semibold))
                            .foregroundStyle(palette.danger)
                            .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                            .lsCard()
                    }
                    .buttonStyle(.plain)
                    .disabled(integration.busy)
                    .accessibilityIdentifier("settings.files.remove")
                }
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .lsPageBackground()
        .disabled(integration.busy)
        .navigationTitle(location.profile.displayName)
        .navigationBarTitleDisplayMode(.inline)
        .refreshable { await integration.reload() }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    Task { await integration.reload() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .disabled(integration.busy || integration.loading)
                .accessibilityLabel(L10n.string("ios.settings.files.refresh"))
            }
        }
        .lsDialog(isPresented: $confirmsEditing) {
            SettingsConfirmDialog(
                systemImage: "pencil",
                tint: palette.accent,
                title: L10n.string("ios.settings.files.confirm.editing.title"),
                message: L10n.string("ios.settings.files.confirm.editing.message"),
                confirmTitle: L10n.string("ios.settings.files.confirm.editing.action"),
                role: nil
            ) {
                Task { await integration.setEditing(true, location: location) }
            }
        }
        .lsDialog(isPresented: $confirmsDeleting) {
            SettingsConfirmDialog(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.settings.files.confirm.deleting.title"),
                message: L10n.string("ios.settings.files.confirm.deleting.message"),
                confirmTitle: L10n.string("ios.settings.files.confirm.deleting.action"),
                role: .destructive
            ) {
                Task { await integration.setDeleting(true, location: location) }
            }
        }
        .lsDialog(isPresented: $confirmsRemove) {
            SettingsConfirmDialog(
                systemImage: "folder.badge.minus",
                tint: palette.danger,
                title: L10n.string("ios.settings.files.confirm.remove.title"),
                message: L10n.string("ios.settings.files.confirm.remove.message", location.profile.displayName),
                confirmTitle: L10n.string("ios.settings.files.remove"),
                role: .destructive
            ) {
                Task {
                    if await integration.remove(location) {
                        dismiss()
                    }
                }
            }
        }
        .lsDialog(item: $retrying) { record in
            SettingsConfirmDialog(
                systemImage: "arrow.clockwise",
                tint: record.isDeletion ? palette.danger : palette.accent,
                title: L10n.string("ios.settings.files.confirm.retry.title"),
                message: L10n.string(
                    record.isDeletion
                        ? "ios.settings.files.confirm.retry.delete"
                        : "ios.settings.files.confirm.retry.save"
                ),
                confirmTitle: L10n.string("ios.settings.files.pending.retry"),
                role: record.isDeletion ? .destructive : nil
            ) {
                Task { await integration.retry(record, location: location) }
            }
        }
        .lsDialog(item: $stopping) { record in
            SettingsConfirmDialog(
                systemImage: "stop.circle",
                tint: palette.danger,
                title: L10n.string("ios.settings.files.confirm.stop.title"),
                message: L10n.string("ios.settings.files.confirm.stop.message"),
                confirmTitle: L10n.string("ios.settings.files.pending.stop"),
                role: .destructive
            ) {
                if record.contentHash != nil {
                    beginExport(record, stopAfterExport: true)
                } else {
                    Task { await integration.stop(record, location: location) }
                }
            }
        }
        .sheet(item: $exporting) { request in
            MobileSettingsDocumentExporter(url: request.url) { didExport in
                exporting = nil
                if didExport, request.stopAfterExport {
                    Task { await integration.stop(request.record, location: location, exportedCopy: true) }
                }
            }
        }
    }

    private func footerText(for row: MobileFilesLocationState) -> String {
        if !row.hasAccess { return L10n.string("ios.settings.files.footer.changed") }
        if !row.systemEnabled { return L10n.string("ios.settings.files.footer.enable") }
        if row.paused { return L10n.string("ios.settings.files.footer.paused") }
        return L10n.string("ios.settings.files.footer.default")
    }

    private func recordRow(_ record: DesktopDriveWritebackRecord, state: MobileFilesLocationState) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text((record.destinationPath as NSString).lastPathComponent)
                .font(.body.weight(.medium))
                .lineLimit(2)
            Text(L10n.string(record.phase == .conflict ? "ios.settings.files.pending.conflict" : "ios.settings.files.pending.waiting"))
                .font(.footnote)
                .foregroundStyle(.secondary)
            HStack(spacing: 10) {
                Button(L10n.string("ios.settings.files.pending.retry")) {
                    retrying = record
                }
                .font(.subheadline.weight(.medium))
                .foregroundStyle(.white)
                .padding(.horizontal, 12)
                .frame(minHeight: 34)
                .background(palette.accent, in: Capsule())
                .buttonStyle(.plain)
                .disabled(!state.hasAccess || !state.editing || (record.isDeletion && !state.deleting))

                if record.contentHash != nil {
                    Button(L10n.string("ios.settings.files.pending.export")) {
                        beginExport(record, stopAfterExport: false)
                    }
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(.primary)
                    .padding(.horizontal, 12)
                    .frame(minHeight: 34)
                    .background(palette.fill, in: Capsule())
                    .buttonStyle(.plain)
                }

                Button(L10n.string("ios.settings.files.pending.stop")) {
                    stopping = record
                }
                .font(.subheadline.weight(.medium))
                .foregroundStyle(palette.danger)
                .padding(.horizontal, 12)
                .frame(minHeight: 34)
                .background(palette.dangerFill, in: Capsule())
                .buttonStyle(.plain)
            }
            .padding(.top, 2)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }

    private func beginExport(_ record: DesktopDriveWritebackRecord, stopAfterExport: Bool) {
        do {
            let url = try integration.exportURL(record, location: location)
            exporting = ExportRequest(record: record, url: url, stopAfterExport: stopAfterExport)
        } catch {
            toasts.show(L10n.string("ios.settings.files.error.export"), kind: .error)
        }
    }
}

/// 居中确认弹窗：用于设置中心内的编辑授权、删除授权、清理缓存及移除确认。
struct SettingsConfirmDialog: View {
    let systemImage: String
    let tint: Color
    let title: String
    let message: String
    let confirmTitle: String
    let role: ButtonRole?
    var confirmIdentifier: String?
    let confirm: () -> Void

    @Environment(\.lsDialogDismiss) private var dismiss

    var body: some View {
        LSDialogCard(systemImage: systemImage, tint: tint, title: title, message: message) {
            Button(confirmTitle, role: role) {
                dismiss()
                confirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: role))
            .accessibilityIdentifier(confirmIdentifier ?? "")

            Button(L10n.string("ios.common.cancel")) { dismiss() }
                .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

/// 系统文档导出器：用于将待同步的本机副本安全导出到用户指定位置。
private struct MobileSettingsDocumentExporter: UIViewControllerRepresentable {
    let url: URL
    let completion: (Bool) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(completion: completion) }

    func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let controller = UIDocumentPickerViewController(forExporting: [url], asCopy: true)
        controller.delegate = context.coordinator
        return controller
    }

    func updateUIViewController(_ uiViewController: UIDocumentPickerViewController, context: Context) {}

    @MainActor
    final class Coordinator: NSObject, UIDocumentPickerDelegate {
        private let completion: (Bool) -> Void
        private var finished = false

        init(completion: @escaping (Bool) -> Void) {
            self.completion = completion
        }

        func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
            finish(exported: !urls.isEmpty)
        }

        func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) {
            finish(exported: false)
        }

        private func finish(exported: Bool) {
            guard !finished else { return }
            finished = true
            completion(exported)
        }
    }
}
