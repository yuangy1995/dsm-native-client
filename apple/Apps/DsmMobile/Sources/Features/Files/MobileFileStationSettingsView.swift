import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation
import SwiftUI
import UIKit

// MARK: - 文件服务设置驱动协议与状态管理

protocol MobileFileStationSettingsDriver: Sendable {
    func loadAccess() async throws -> FileStationAdvancedAccess
    func loadSettings() async throws -> FileStationSettings
    func listPolicyAccounts(
        kind: FileStationPrincipal.Kind,
        query: String,
        offset: Int,
        limit: Int
    ) async throws -> FileStationPolicyAccountPage
    func listBandwidth(
        ownerType: FileStationBandwidthEntry.OwnerType,
        offset: Int,
        limit: Int
    ) async throws -> FileStationBandwidthPage
    func loadSharingTheme() async throws -> FileStationSharingTheme
    func changeSettings(_ change: FileStationSettingsChange, confirmed: Bool) async throws -> MutationResult
    func reviewSettings(_ change: FileStationSettingsChange) async throws -> MutationResult
}

struct DsmFileStationSettingsDriver: MobileFileStationSettingsDriver {
    private let repositoryProvider: @MainActor @Sendable () -> DsmFileRepository

    init(repositoryProvider: @escaping @MainActor @Sendable () -> DsmFileRepository) {
        self.repositoryProvider = repositoryProvider
    }

    func loadAccess() async throws -> FileStationAdvancedAccess {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadFileStationAdvancedAccess()
    }

    func loadSettings() async throws -> FileStationSettings {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadFileStationSettings()
    }

    func listPolicyAccounts(
        kind: FileStationPrincipal.Kind,
        query: String,
        offset: Int,
        limit: Int
    ) async throws -> FileStationPolicyAccountPage {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.listFileStationPolicyAccounts(kind: kind, query: query, offset: offset, limit: limit)
    }

    func listBandwidth(
        ownerType: FileStationBandwidthEntry.OwnerType,
        offset: Int,
        limit: Int
    ) async throws -> FileStationBandwidthPage {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.listFileStationBandwidth(ownerType: ownerType, offset: offset, limit: limit)
    }

    func loadSharingTheme() async throws -> FileStationSharingTheme {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadFileStationSharingTheme()
    }

    func changeSettings(_ change: FileStationSettingsChange, confirmed: Bool) async throws -> MutationResult {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.changeFileStationSettings(change, confirmed: confirmed)
    }

    func reviewSettings(_ change: FileStationSettingsChange) async throws -> MutationResult {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.reviewFileStationSettings(change)
    }
}

enum MobileFileStationSettingsTab: String, CaseIterable, Identifiable, Equatable, Sendable {
    case general
    case bandwidth
    case theme

    var id: String { rawValue }

    var title: String {
        switch self {
        case .general: L10n.string("files.settings.general")
        case .bandwidth: L10n.string("files.settings.speed")
        case .theme: L10n.string("files.settings.appearance")
        }
    }
}

@MainActor
@Observable
final class MobileFileStationSettingsStore {
    let driver: any MobileFileStationSettingsDriver
    let toasts: LSToastCenter?

    var selectedTab: MobileFileStationSettingsTab = .general

    private(set) var access: FileStationAdvancedAccess?
    private(set) var accessLoaded = false

    // 常规设置
    private(set) var generalBaseline: FileStationSettings?
    var generalDraft: FileStationSettings?
    private(set) var generalLoading = false
    private(set) var generalError: String?
    private(set) var isSavingGeneral = false
    private(set) var pendingGeneralChange: FileStationSettingsChange?

    // 限速列表
    var bandwidthOwnerType: FileStationBandwidthEntry.OwnerType = .localUser
    var bandwidthQuery = ""
    private(set) var bandwidthRows: [FileStationBandwidthEntry] = []
    private(set) var bandwidthOffset = 0
    private(set) var bandwidthTotal = 0
    private(set) var bandwidthLoading = false
    private(set) var bandwidthError: String?
    @ObservationIgnored private var bandwidthGeneration = UUID()

    // 分享页外观
    private(set) var themeBaseline: FileStationSharingTheme?
    var themeDraft: FileStationSharingTheme?
    private(set) var themeLoading = false
    private(set) var themeError: String?
    private(set) var isSavingTheme = false
    private(set) var pendingThemeChange: FileStationSettingsChange?

    init(driver: any MobileFileStationSettingsDriver, toasts: LSToastCenter? = nil) {
        self.driver = driver
        self.toasts = toasts
    }

    var isAdminWritable: Bool {
        access?.writesEnabled == true && access?.isAdministrator == true
    }

    var readOnlyNoticeKey: String? {
        guard accessLoaded, !isAdminWritable else { return nil }
        return access?.isAdministrator == false
            ? "files.advanced.adminRequired"
            : "files.advanced.permissionUnavailable"
    }

    // MARK: - 常规设置计算与校验

    var generalHasChanges: Bool {
        guard let baseline = generalBaseline, let draft = generalDraft else { return false }
        return baseline != draft
    }

    var isGeneralValid: Bool {
        guard let draft = generalDraft else { return false }
        return Self.isValidGeneral(draft)
    }

    var canSaveGeneral: Bool {
        isAdminWritable && !isSavingGeneral && pendingGeneralChange == nil && generalHasChanges && isGeneralValid
    }

    static func isValidGeneral(_ settings: FileStationSettings) -> Bool {
        guard settings.bandwidth != .notConfigured,
              settings.remoteMounts != .selected,
              settings.isoMounts != .selected,
              (0...999_999_999).contains(settings.defaultLinkLimit) else {
            return false
        }
        if settings.bandwidth == .scheduled {
            return FileStationWeeklySchedule.isValid(settings.schedule, perAccount: false)
        }
        return settings.schedule.isEmpty || FileStationWeeklySchedule.isValid(settings.schedule, perAccount: false)
    }

    // MARK: - 限速校验

    var filteredBandwidthRows: [FileStationBandwidthEntry] {
        let trimmed = bandwidthQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return bandwidthRows }
        return bandwidthRows.filter { $0.name.localizedCaseInsensitiveContains(trimmed) }
    }

    static func isValidBandwidth(_ entry: FileStationBandwidthEntry) -> Bool {
        guard entry.policy != .notConfigured else { return false }
        let rates = [entry.uploadLimit, entry.downloadLimit, entry.alternateUploadLimit, entry.alternateDownloadLimit]
        guard rates.allSatisfy({ $0 == 0 || (10...999_999_999).contains($0) }) else { return false }
        if entry.policy == .scheduled {
            return FileStationWeeklySchedule.isValid(entry.schedule, perAccount: true)
        }
        return entry.schedule.isEmpty || FileStationWeeklySchedule.isValid(entry.schedule, perAccount: true)
    }

    // MARK: - 分享页主题校验

    var themeHasChanges: Bool {
        guard let baseline = themeBaseline, let draft = themeDraft else { return false }
        return baseline != draft
    }

    var isThemeValid: Bool {
        guard let baseline = themeBaseline, let draft = themeDraft else { return false }
        return Self.isValidTheme(baseline: baseline, updated: draft)
    }

    var canSaveTheme: Bool {
        isAdminWritable && !isSavingTheme && pendingThemeChange == nil && themeHasChanges && isThemeValid
    }

    static func needsNewThemeImage(baseline: FileStationSharingTheme, updated: FileStationSharingTheme) -> Bool {
        (updated.customLogo && !baseline.customLogo && updated.logoImage == nil)
            || (updated.customBackground && !baseline.customBackground && updated.backgroundImage == nil)
    }

    static func isValidTheme(baseline: FileStationSharingTheme, updated: FileStationSharingTheme) -> Bool {
        guard updated.footer.count <= 512,
              !updated.footer.contains(where: { $0 == "\n" || $0 == "\r" }),
              updated.backgroundColor.range(of: "^#[0-9a-fA-F]{6}$", options: .regularExpression) != nil,
              !needsNewThemeImage(baseline: baseline, updated: updated) else {
            return false
        }
        return true
    }

    static func color(fromHex hex: String) -> Color {
        let cleaned = hex.hasPrefix("#") ? String(hex.dropFirst()) : hex
        let number = UInt32(cleaned, radix: 16) ?? 0xFFFFFF
        return Color(
            red: Double((number >> 16) & 255) / 255,
            green: Double((number >> 8) & 255) / 255,
            blue: Double(number & 255) / 255
        )
    }

    static func hexString(from color: Color) -> String? {
        let uiColor = UIColor(color)
        var red: CGFloat = 0
        var green: CGFloat = 0
        var blue: CGFloat = 0
        var alpha: CGFloat = 0
        guard uiColor.getRed(&red, green: &green, blue: &blue, alpha: &alpha) else { return nil }
        let r = min(max(Int((red * 255).rounded()), 0), 255)
        let g = min(max(Int((green * 255).rounded()), 0), 255)
        let b = min(max(Int((blue * 255).rounded()), 0), 255)
        return String(format: "#%02X%02X%02X", r, g, b)
    }

    // MARK: - 加载与保存

    func loadInitial() async {
        await loadAccess()
        await loadGeneral(force: false)
    }

    func loadAccess() async {
        do {
            access = try await driver.loadAccess()
        } catch {
            access = nil
        }
        accessLoaded = true
    }

    func loadGeneral(force: Bool) async {
        if !force, generalBaseline != nil { return }
        generalLoading = true
        generalError = nil
        defer { generalLoading = false }
        do {
            let loaded = try await driver.loadSettings()
            generalBaseline = loaded
            generalDraft = loaded
            pendingGeneralChange = nil
        } catch {
            generalError = Self.userMessage(for: error)
        }
    }

    @discardableResult
    func saveGeneral() async -> MutationResult? {
        guard canSaveGeneral, let baseline = generalBaseline, let draft = generalDraft else { return nil }
        let change = FileStationSettingsChange.general(baseline: baseline, updated: draft)
        isSavingGeneral = true
        defer { isSavingGeneral = false }
        do {
            let result = try await driver.changeSettings(change, confirmed: true)
            return await handleGeneralResult(result, change: change)
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
            return nil
        }
    }

    @discardableResult
    func refreshGeneralPending() async -> MutationResult? {
        guard !isSavingGeneral, let pending = pendingGeneralChange else { return nil }
        isSavingGeneral = true
        defer { isSavingGeneral = false }
        do {
            let result = try await driver.reviewSettings(pending)
            return await handleGeneralResult(result, change: pending)
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
            return nil
        }
    }

    private func handleGeneralResult(_ result: MutationResult, change: FileStationSettingsChange) async -> MutationResult {
        switch result.status {
        case .confirmedSuccess:
            pendingGeneralChange = nil
            await loadGeneral(force: true)
            toasts?.show(L10n.string("files.settings.saved"))
        case .permissionDenied:
            pendingGeneralChange = nil
            toasts?.show(L10n.string("files.advanced.adminRequired"), kind: .error)
        default:
            if result.requiresRefresh {
                pendingGeneralChange = change
                toasts?.show(L10n.string("ios.files.settings.toast.still-applying"), kind: .info)
            } else {
                pendingGeneralChange = nil
                toasts?.show(L10n.string("ios.files.settings.toast.save-failed"), kind: .error)
            }
        }
        return result
    }

    func loadBandwidth(reset: Bool) async {
        let token: UUID
        if reset {
            token = UUID()
            bandwidthGeneration = token
            bandwidthRows = []
            bandwidthOffset = 0
            bandwidthTotal = 0
        } else {
            guard !bandwidthLoading, bandwidthOffset < bandwidthTotal else { return }
            token = bandwidthGeneration
        }
        bandwidthLoading = true
        bandwidthError = nil
        do {
            let page = try await driver.listBandwidth(
                ownerType: bandwidthOwnerType,
                offset: bandwidthOffset,
                limit: 100
            )
            guard token == bandwidthGeneration, !Task.isCancelled else { return }
            let existingIDs = Set(bandwidthRows.map(\.id))
            bandwidthRows.append(contentsOf: page.items.filter { !existingIDs.contains($0.id) })
            bandwidthOffset = page.nextOffset
            bandwidthTotal = page.total
            bandwidthLoading = false
        } catch {
            guard token == bandwidthGeneration, !Task.isCancelled else { return }
            bandwidthLoading = false
            bandwidthError = Self.userMessage(for: error)
        }
    }

    func saveBandwidth(
        baseline: FileStationBandwidthEntry,
        updated: FileStationBandwidthEntry
    ) async throws -> MutationResult {
        guard isAdminWritable, baseline != updated, Self.isValidBandwidth(updated) else {
            throw AppError(
                category: .invalidResponse,
                isRetryable: false,
                safeUserMessage: L10n.string("files.settings.invalidRate")
            )
        }
        let change = FileStationSettingsChange.bandwidth(baseline: baseline, updated: updated)
        return try await driver.changeSettings(change, confirmed: true)
    }

    func reviewBandwidth(_ change: FileStationSettingsChange) async throws -> MutationResult {
        try await driver.reviewSettings(change)
    }

    func loadTheme(force: Bool) async {
        if !force, themeBaseline != nil { return }
        themeLoading = true
        themeError = nil
        defer { themeLoading = false }
        do {
            let loaded = try await driver.loadSharingTheme()
            themeBaseline = loaded
            themeDraft = loaded
            pendingThemeChange = nil
        } catch {
            themeError = Self.userMessage(for: error)
        }
    }

    @discardableResult
    func saveTheme() async -> MutationResult? {
        guard canSaveTheme, let baseline = themeBaseline, let draft = themeDraft else { return nil }
        let change = FileStationSettingsChange.theme(baseline: baseline, updated: draft)
        isSavingTheme = true
        defer { isSavingTheme = false }
        do {
            let result = try await driver.changeSettings(change, confirmed: true)
            return await handleThemeResult(result, change: change)
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
            return nil
        }
    }

    @discardableResult
    func refreshThemePending() async -> MutationResult? {
        guard !isSavingTheme, let pending = pendingThemeChange else { return nil }
        isSavingTheme = true
        defer { isSavingTheme = false }
        do {
            let result = try await driver.reviewSettings(pending)
            return await handleThemeResult(result, change: pending)
        } catch {
            toasts?.show(Self.userMessage(for: error), kind: .error)
            return nil
        }
    }

    private func handleThemeResult(_ result: MutationResult, change: FileStationSettingsChange) async -> MutationResult {
        switch result.status {
        case .confirmedSuccess:
            pendingThemeChange = nil
            await loadTheme(force: true)
            toasts?.show(L10n.string("files.settings.saved"))
        case .permissionDenied:
            pendingThemeChange = nil
            toasts?.show(L10n.string("files.advanced.adminRequired"), kind: .error)
        default:
            if result.requiresRefresh {
                pendingThemeChange = change
                toasts?.show(L10n.string("ios.files.settings.toast.still-applying"), kind: .info)
            } else {
                pendingThemeChange = nil
                toasts?.show(L10n.string("ios.files.settings.toast.save-failed"), kind: .error)
            }
        }
        return result
    }

    private static func userMessage(for error: Error) -> String {
        if let appError = error as? AppError { return appError.safeUserMessage }
        if let localized = error as? LocalizedError, let desc = localized.errorDescription { return desc }
        return L10n.string("files.settings.loadFailed")
    }
}

// MARK: - 文件服务设置主视图

struct MobileFileStationSettingsView: View {
    let context: MobileWorkspaceContext

    @Environment(\.lsPalette) private var palette
    @State private var store: MobileFileStationSettingsStore
    @State private var confirmSaveGeneral = false
    @State private var confirmSaveTheme = false
    @State private var activePolicyPicker: PolicyPickerKind?
    @State private var isGeneralSchedulePresented = false
    @State private var editingBandwidthRoute: BandwidthEditRoute?
    @State private var isOwnerTypeMenuPresented = false

    private enum PolicyPickerKind: Identifiable, Hashable {
        case sharing
        case fileRequests

        var id: Self { self }
    }

    private struct BandwidthEditRoute: Identifiable, Hashable {
        let entry: FileStationBandwidthEntry
        var id: String { entry.id }

        func hash(into hasher: inout Hasher) {
            hasher.combine(entry.id)
        }
    }

    init(context: MobileWorkspaceContext) {
        self.context = context
        let driver = DsmFileStationSettingsDriver { context.files }
        _store = State(initialValue: MobileFileStationSettingsStore(driver: driver, toasts: context.toasts))
    }

    var body: some View {
        VStack(spacing: 0) {
            tabBar
            Group {
                switch store.selectedTab {
                case .general:
                    generalTabView
                case .bandwidth:
                    bandwidthTabView
                case .theme:
                    themeTabView
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("files.settings.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                toolbarTrailingAction
            }
        }
        .task {
            await store.loadInitial()
        }
        .onChange(of: store.selectedTab) { _, tab in
            Task {
                switch tab {
                case .general:
                    await store.loadGeneral(force: false)
                case .bandwidth:
                    if store.bandwidthRows.isEmpty && !store.bandwidthLoading {
                        await store.loadBandwidth(reset: true)
                    }
                case .theme:
                    await store.loadTheme(force: false)
                }
            }
        }
        .navigationDestination(item: $activePolicyPicker) { kind in
            if store.generalDraft != nil {
                MobileFilePolicyAccountPickerView(
                    driver: store.driver,
                    title: kind == .sharing
                        ? L10n.string("files.settings.sharePermission")
                        : L10n.string("files.settings.requestPermission"),
                    selection: Binding(
                        get: {
                            kind == .sharing
                                ? (store.generalDraft?.sharingAccounts ?? [])
                                : (store.generalDraft?.requestAccounts ?? [])
                        },
                        set: { updated in
                            if kind == .sharing {
                                store.generalDraft?.sharingAccounts = updated
                            } else {
                                store.generalDraft?.requestAccounts = updated
                            }
                        }
                    )
                )
            }
        }
        .navigationDestination(isPresented: $isGeneralSchedulePresented) {
            if store.generalDraft != nil {
                MobileFileSchedulePageView(
                    title: L10n.string("files.settings.scheduleLimit"),
                    schedule: Binding(
                        get: { store.generalDraft?.schedule ?? "" },
                        set: { store.generalDraft?.schedule = $0 }
                    ),
                    perAccount: false,
                    editable: store.isAdminWritable && store.pendingGeneralChange == nil
                )
            }
        }
        .navigationDestination(item: $editingBandwidthRoute) { route in
            MobileFileBandwidthEditorView(
                store: store,
                baseline: route.entry,
                onSaved: {
                    Task { await store.loadBandwidth(reset: true) }
                }
            )
        }
        .lsDialog(isPresented: $confirmSaveGeneral) {
            LSDialogCard(
                systemImage: "gearshape.2",
                title: L10n.string("files.settings.confirm"),
                message: L10n.string("ios.files.settings.confirm.general-message")
            ) {
                Button {
                    confirmSaveGeneral = false
                    Task { _ = await store.saveGeneral() }
                } label: {
                    Text(L10n.string("files.settings.save"))
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button {
                    confirmSaveGeneral = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(isPresented: $confirmSaveTheme) {
            LSDialogCard(
                systemImage: "paintbrush",
                title: L10n.string("files.settings.confirm"),
                message: L10n.string("ios.files.settings.confirm.theme-message")
            ) {
                Button {
                    confirmSaveTheme = false
                    Task { _ = await store.saveTheme() }
                } label: {
                    Text(L10n.string("files.settings.save"))
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button {
                    confirmSaveTheme = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    @ViewBuilder
    private var toolbarTrailingAction: some View {
        switch store.selectedTab {
        case .general:
            if store.pendingGeneralChange != nil {
                Button(L10n.string("ios.files.settings.refresh-status")) {
                    Task { _ = await store.refreshGeneralPending() }
                }
                .disabled(store.isSavingGeneral)
            } else if store.isAdminWritable && store.generalBaseline != nil {
                Button(L10n.string("files.settings.save")) {
                    confirmSaveGeneral = true
                }
                .disabled(!store.canSaveGeneral)
            }
        case .bandwidth:
            Button {
                Task { await store.loadBandwidth(reset: true) }
            } label: {
                Image(systemName: "arrow.clockwise")
            }
            .disabled(store.bandwidthLoading)
            .accessibilityLabel(L10n.string("ios.nas.refresh"))
        case .theme:
            if store.pendingThemeChange != nil {
                Button(L10n.string("ios.files.settings.refresh-status")) {
                    Task { _ = await store.refreshThemePending() }
                }
                .disabled(store.isSavingTheme)
            } else if store.isAdminWritable && store.themeBaseline != nil {
                Button(L10n.string("files.settings.save")) {
                    confirmSaveTheme = true
                }
                .disabled(!store.canSaveTheme)
            }
        }
    }

    private var tabBar: some View {
        HStack(spacing: 8) {
            ForEach(MobileFileStationSettingsTab.allCases) { tab in
                let isSelected = store.selectedTab == tab
                Button {
                    store.selectedTab = tab
                } label: {
                    Text(tab.title)
                        .font(.footnote.weight(isSelected ? .semibold : .medium))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                        .frame(maxWidth: .infinity, minHeight: 34)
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

    @ViewBuilder
    private var readOnlyNoticeCard: some View {
        if let key = store.readOnlyNoticeKey {
            HStack(alignment: .top, spacing: 10) {
                Image(systemName: "lock.fill")
                    .foregroundStyle(.secondary)
                    .padding(.top, 2)
                Text(L10n.string(key))
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                Spacer(minLength: 0)
            }
            .padding(14)
            .lsCard()
        }
    }

    private func pendingStatusCard(isBusy: Bool, onRefresh: @escaping () -> Void) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "clock.arrow.circlepath")
                    .foregroundStyle(palette.accent)
                Text(L10n.string("ios.files.settings.pending.banner"))
                    .font(.footnote)
                    .foregroundStyle(.primary)
            }
            Button(action: onRefresh) {
                if isBusy {
                    ProgressView().tint(.white)
                } else {
                    Text(L10n.string("ios.files.settings.refresh-status"))
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(isBusy)
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 常规设置页签

    @ViewBuilder
    private var generalTabView: some View {
        if store.generalLoading && store.generalDraft == nil {
            ProgressView()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.generalError, store.generalDraft == nil {
            LSEmptyState(
                systemImage: "gearshape.badge.exclamationmark",
                title: L10n.string("files.settings.loadFailed"),
                message: error
            ) {
                Button(L10n.string("ios.files.action.retry")) {
                    Task { await store.loadGeneral(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 180)
            }
        } else if let draft = store.generalDraft {
            let editable = store.isAdminWritable && !store.isSavingGeneral && store.pendingGeneralChange == nil
            ScrollView {
                VStack(spacing: 18) {
                    readOnlyNoticeCard

                    if store.pendingGeneralChange != nil {
                        pendingStatusCard(isBusy: store.isSavingGeneral) {
                            Task { _ = await store.refreshGeneralPending() }
                        }
                    }

                    LSFormSection(title: L10n.string("files.settings.general")) {
                        LSToggleRow(
                            systemImage: "doc.text.magnifyingglass",
                            label: L10n.string("files.settings.recordTransfers"),
                            isOn: binding(\.recordsTransfers)
                        )
                        .disabled(!editable)

                        LSToggleRow(
                            systemImage: "lock.doc",
                            label: L10n.string("files.settings.defaultPermissions"),
                            isOn: binding(\.usesDefaultPermissions)
                        )
                        .disabled(!editable)

                        LSToggleRow(
                            systemImage: "person.2",
                            label: L10n.string("files.settings.showAccounts"),
                            isOn: binding(\.showsAccounts)
                        )
                        .disabled(!editable)

                        if draft.usesCustomSharingPage != nil {
                            LSToggleRow(
                                systemImage: "paintbrush",
                                label: L10n.string("files.settings.customSharingPage"),
                                isOn: Binding(
                                    get: { store.generalDraft?.usesCustomSharingPage == true },
                                    set: { store.generalDraft?.usesCustomSharingPage = $0 }
                                )
                            )
                            .disabled(!editable)
                        }
                    }

                    LSFormSection(title: L10n.string("ios.files.settings.section.sharing")) {
                        scopeRow(
                            systemImage: "link",
                            title: L10n.string("files.settings.sharePermission"),
                            selection: binding(\.sharing),
                            allowsSelected: true,
                            editable: editable
                        )
                        if draft.sharing == .selected {
                            Button {
                                activePolicyPicker = .sharing
                            } label: {
                                LSValueRow(
                                    systemImage: "person.crop.circle.badge.checkmark",
                                    label: L10n.string("files.settings.chooseAccounts", String(draft.sharingAccounts.count)),
                                    showsChevron: true
                                )
                            }
                            .buttonStyle(.plain)
                            .disabled(!editable)
                        }

                        scopeRow(
                            systemImage: "tray.and.arrow.down",
                            title: L10n.string("files.settings.requestPermission"),
                            selection: binding(\.fileRequests),
                            allowsSelected: true,
                            editable: editable
                        )
                        if draft.fileRequests == .selected {
                            Button {
                                activePolicyPicker = .fileRequests
                            } label: {
                                LSValueRow(
                                    systemImage: "person.crop.circle.badge.checkmark",
                                    label: L10n.string("files.settings.chooseAccounts", String(draft.requestAccounts.count)),
                                    showsChevron: true
                                )
                            }
                            .buttonStyle(.plain)
                            .disabled(!editable)
                        }

                        LSTextFieldRow(
                            systemImage: "number",
                            label: L10n.string("files.settings.linkLimit"),
                            text: Binding(
                                get: { String(store.generalDraft?.defaultLinkLimit ?? 0) },
                                set: { text in
                                    let digits = text.filter(\.isNumber)
                                    store.generalDraft?.defaultLinkLimit = Int(digits) ?? 0
                                }
                            ),
                            placeholder: "0",
                            kind: .number
                        )
                        .disabled(!editable)
                    }

                    LSFormSection(title: L10n.string("ios.files.settings.section.mounts")) {
                        scopeRow(
                            systemImage: "externaldrive.connected.to.line.below",
                            title: L10n.string("files.settings.mountPermission"),
                            selection: binding(\.remoteMounts),
                            allowsSelected: false,
                            editable: editable
                        )
                        scopeRow(
                            systemImage: "opticaldisc",
                            title: L10n.string("files.settings.isoPermission"),
                            selection: binding(\.isoMounts),
                            allowsSelected: false,
                            editable: editable
                        )
                    }

                    LSFormSection(title: L10n.string("files.settings.speed")) {
                        HStack(spacing: 12) {
                            Image(systemName: "speedometer")
                                .font(.system(size: 17, weight: .medium))
                                .foregroundStyle(.secondary)
                                .frame(width: 24)
                            Text(L10n.string("files.settings.speedPolicy"))
                            Spacer(minLength: 8)
                            Picker(L10n.string("files.settings.speedPolicy"), selection: Binding(
                                get: { store.generalDraft?.bandwidth ?? .disabled },
                                set: { policy in
                                    store.generalDraft?.bandwidth = policy
                                    if policy == .scheduled,
                                       store.generalDraft?.schedule.isEmpty == true {
                                        store.generalDraft?.schedule = String(repeating: "1", count: 168)
                                    }
                                }
                            )) {
                                Text(L10n.string("files.settings.unlimited")).tag(FileStationBandwidthPolicy.disabled)
                                Text(L10n.string("files.settings.alwaysLimit")).tag(FileStationBandwidthPolicy.enabled)
                                Text(L10n.string("files.settings.scheduleLimit")).tag(FileStationBandwidthPolicy.scheduled)
                            }
                            .pickerStyle(.menu)
                            .labelsHidden()
                            .disabled(!editable)
                        }
                        .padding(.horizontal, 16)
                        .frame(minHeight: LSMetrics.rowHeight)

                        if draft.bandwidth == .scheduled {
                            Button {
                                isGeneralSchedulePresented = true
                            } label: {
                                LSValueRow(
                                    systemImage: "calendar.badge.clock",
                                    label: L10n.string("ios.files.settings.schedule.edit"),
                                    showsChevron: true
                                )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadGeneral(force: true)
            }
        }
    }

    private func binding<Value>(_ keyPath: WritableKeyPath<FileStationSettings, Value>) -> Binding<Value> {
        Binding(
            get: { store.generalDraft![keyPath: keyPath] },
            set: { store.generalDraft?[keyPath: keyPath] = $0 }
        )
    }

    private func scopeRow(
        systemImage: String,
        title: String,
        selection: Binding<FileStationAccessScope>,
        allowsSelected: Bool,
        editable: Bool
    ) -> some View {
        HStack(spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 17, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: 24)
            Text(title)
            Spacer(minLength: 8)
            Picker(title, selection: selection) {
                Text(L10n.string("files.settings.administrators")).tag(FileStationAccessScope.administrators)
                Text(L10n.string("files.settings.everyone")).tag(FileStationAccessScope.everyone)
                if allowsSelected {
                    Text(L10n.string("files.settings.selectedAccounts")).tag(FileStationAccessScope.selected)
                }
            }
            .pickerStyle(.menu)
            .labelsHidden()
            .disabled(!editable)
        }
        .padding(.horizontal, 16)
        .frame(minHeight: LSMetrics.rowHeight)
    }

    // MARK: - 传输限速页签

    private var bandwidthTabView: some View {
        VStack(spacing: 0) {
            VStack(spacing: 10) {
                HStack(spacing: 10) {
                    Button {
                        isOwnerTypeMenuPresented = true
                    } label: {
                        HStack(spacing: 6) {
                            Text(ownerTypeTitle(store.bandwidthOwnerType))
                                .font(.subheadline.weight(.medium))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            Image(systemName: "chevron.down")
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.secondary)
                        }
                        .padding(.horizontal, 12)
                        .frame(height: 38)
                        .lsCard(radius: LSMetrics.fieldRadius)
                    }
                    .buttonStyle(.plain)
                    .lsPopover(isPresented: $isOwnerTypeMenuPresented, arrowEdge: .top) {
                        VStack(spacing: 0) {
                            ForEach(FileStationBandwidthEntry.OwnerType.allCases, id: \.self) { type in
                                LSMenuRow(
                                    title: ownerTypeTitle(type),
                                    systemImage: type.rawValue.contains("group") ? "person.2" : "person",
                                    isSelected: store.bandwidthOwnerType == type
                                ) {
                                    isOwnerTypeMenuPresented = false
                                    if store.bandwidthOwnerType != type {
                                        store.bandwidthOwnerType = type
                                        Task { await store.loadBandwidth(reset: true) }
                                    }
                                }
                            }
                        }
                    }

                    HStack(spacing: 8) {
                        Image(systemName: "magnifyingglass")
                            .foregroundStyle(.secondary)
                        TextField(L10n.string("files.principals.search"), text: $store.bandwidthQuery)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                        if !store.bandwidthQuery.isEmpty {
                            Button {
                                store.bandwidthQuery = ""
                            } label: {
                                Image(systemName: "xmark.circle.fill")
                                    .foregroundStyle(.tertiary)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.horizontal, 10)
                    .frame(height: 38)
                    .lsCard(radius: LSMetrics.fieldRadius)
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.bottom, 8)

            Group {
                if store.bandwidthLoading && store.bandwidthRows.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let error = store.bandwidthError, store.bandwidthRows.isEmpty {
                    LSEmptyState(
                        systemImage: "speedometer",
                        title: L10n.string("files.settings.loadFailed"),
                        message: error
                    ) {
                        Button(L10n.string("ios.files.action.retry")) {
                            Task { await store.loadBandwidth(reset: true) }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else if store.filteredBandwidthRows.isEmpty {
                    LSEmptyState(
                        systemImage: "person.2",
                        title: L10n.string("files.principals.empty"),
                        message: store.bandwidthQuery.isEmpty
                            ? L10n.string("files.settings.noAccounts")
                            : L10n.string("files.principals.emptyDetail")
                    )
                } else {
                    ScrollView {
                        VStack(spacing: 14) {
                            readOnlyNoticeCard

                            VStack(spacing: 0) {
                                ForEach(Array(store.filteredBandwidthRows.enumerated()), id: \.element.id) { index, entry in
                                    bandwidthRow(entry)
                                    if index < store.filteredBandwidthRows.count - 1 {
                                        Rectangle()
                                            .fill(palette.separator)
                                            .frame(height: 1)
                                            .padding(.leading, 52)
                                    }
                                }
                            }
                            .lsCard()

                            if store.bandwidthOffset < store.bandwidthTotal {
                                Button {
                                    Task { await store.loadBandwidth(reset: false) }
                                } label: {
                                    if store.bandwidthLoading {
                                        ProgressView()
                                    } else {
                                        Text(L10n.string("files.principals.more"))
                                    }
                                }
                                .buttonStyle(LSSecondaryButtonStyle())
                                .disabled(store.bandwidthLoading)
                            }
                        }
                        .padding(LSMetrics.pagePadding)
                    }
                    .refreshable {
                        await store.loadBandwidth(reset: true)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    @ViewBuilder
    private func bandwidthRow(_ entry: FileStationBandwidthEntry) -> some View {
        let rowBody = HStack(spacing: 12) {
            Image(systemName: entry.ownerType.rawValue.contains("group") ? "person.2" : "person")
                .font(.system(size: 16, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: 24)
            VStack(alignment: .leading, spacing: 3) {
                Text(entry.name)
                    .font(.body)
                    .foregroundStyle(.primary)
                    .lineLimit(1)
                Text(bandwidthSummary(entry))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            Spacer(minLength: 8)
            if store.isAdminWritable {
                Image(systemName: "chevron.right")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.tertiary)
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
        .contentShape(Rectangle())

        if store.isAdminWritable {
            Button {
                editingBandwidthRoute = BandwidthEditRoute(entry: entry)
            } label: {
                rowBody
            }
            .buttonStyle(.plain)
        } else {
            rowBody
        }
    }

    private func ownerTypeTitle(_ type: FileStationBandwidthEntry.OwnerType) -> String {
        switch type {
        case .localUser: L10n.string("files.settings.localUsers")
        case .localGroup: L10n.string("files.settings.localGroups")
        case .domainUser: L10n.string("files.settings.domainUsers")
        case .domainGroup: L10n.string("files.settings.domainGroups")
        case .ldapUser: L10n.string("files.settings.ldapUsers")
        case .ldapGroup: L10n.string("files.settings.ldapGroups")
        }
    }

    private func bandwidthSummary(_ entry: FileStationBandwidthEntry) -> String {
        switch entry.policy {
        case .notConfigured:
            return Self.unconfiguredBandwidthTitle(entry.ownerType)
        case .disabled:
            return L10n.string("files.settings.unlimited")
        case .enabled:
            return L10n.string(
                "ios.files.settings.bandwidth.rate-summary",
                L10n.string("files.settings.alwaysLimit"),
                Self.formatRate(entry.uploadLimit),
                Self.formatRate(entry.downloadLimit)
            )
        case .scheduled:
            return L10n.string(
                "ios.files.settings.bandwidth.rate-summary",
                L10n.string("files.settings.scheduleLimit"),
                Self.formatRate(entry.uploadLimit),
                Self.formatRate(entry.downloadLimit)
            )
        }
    }

    static func unconfiguredBandwidthTitle(_ ownerType: FileStationBandwidthEntry.OwnerType) -> String {
        switch ownerType {
        case .localUser, .ldapUser, .domainUser:
            L10n.string("files.settings.groupBandwidth")
        case .localGroup, .ldapGroup, .domainGroup:
            L10n.string("files.settings.noBandwidthConfiguration")
        }
    }

    private static func formatRate(_ kbPerSec: Int) -> String {
        kbPerSec <= 0
            ? L10n.string("files.settings.unlimited")
            : L10n.string("ios.files.settings.bandwidth.kbps", kbPerSec)
    }

    // MARK: - 分享页面外观页签

    @ViewBuilder
    private var themeTabView: some View {
        if store.themeLoading && store.themeDraft == nil {
            ProgressView()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.themeError, store.themeDraft == nil {
            LSEmptyState(
                systemImage: "paintbrush",
                title: L10n.string("files.settings.loadFailed"),
                message: error
            ) {
                Button(L10n.string("ios.files.action.retry")) {
                    Task { await store.loadTheme(force: true) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 180)
            }
        } else if let baseline = store.themeBaseline, let draft = store.themeDraft {
            let editable = store.isAdminWritable && !store.isSavingTheme && store.pendingThemeChange == nil
            ScrollView {
                VStack(spacing: 18) {
                    readOnlyNoticeCard

                    if store.pendingThemeChange != nil {
                        pendingStatusCard(isBusy: store.isSavingTheme) {
                            Task { _ = await store.refreshThemePending() }
                        }
                    }

                    LSFormSection(
                        title: L10n.string("ios.files.settings.theme.logo-section"),
                        footer: !baseline.customLogo
                            ? L10n.string("ios.files.settings.theme.image-desktop-note")
                            : nil
                    ) {
                        if baseline.customLogo {
                            LSToggleRow(
                                systemImage: "photo",
                                label: L10n.string("files.settings.keepLogo"),
                                isOn: Binding(
                                    get: { store.themeDraft?.customLogo == true },
                                    set: { store.themeDraft?.customLogo = $0 }
                                )
                            )
                            .disabled(!editable)
                        } else {
                            LSValueRow(
                                systemImage: "photo",
                                label: L10n.string("files.settings.keepLogo"),
                                value: L10n.string("ios.files.settings.theme.not-set"),
                                showsChevron: false
                            )
                        }

                        HStack(spacing: 12) {
                            Image(systemName: "rectangle.inset.topleft.filled")
                                .font(.system(size: 17, weight: .medium))
                                .foregroundStyle(.secondary)
                                .frame(width: 24)
                            Text(L10n.string("files.settings.logoPosition"))
                            Spacer(minLength: 8)
                            Picker(L10n.string("files.settings.logoPosition"), selection: Binding(
                                get: { store.themeDraft?.logoPosition ?? .topLeft },
                                set: { store.themeDraft?.logoPosition = $0 }
                            )) {
                                Text(L10n.string("files.settings.topLeft")).tag(FileStationSharingTheme.LogoPosition.topLeft)
                                Text(L10n.string("files.settings.topRight")).tag(FileStationSharingTheme.LogoPosition.topRight)
                                Text(L10n.string("files.settings.bottomLeft")).tag(FileStationSharingTheme.LogoPosition.bottomLeft)
                                Text(L10n.string("files.settings.bottomRight")).tag(FileStationSharingTheme.LogoPosition.bottomRight)
                            }
                            .pickerStyle(.menu)
                            .labelsHidden()
                            .disabled(!editable || !draft.customLogo)
                        }
                        .padding(.horizontal, 16)
                        .frame(minHeight: LSMetrics.rowHeight)
                    }

                    LSFormSection(
                        title: L10n.string("ios.files.settings.theme.background-section"),
                        footer: !baseline.customBackground
                            ? L10n.string("ios.files.settings.theme.image-desktop-note")
                            : nil
                    ) {
                        if baseline.customBackground {
                            LSToggleRow(
                                systemImage: "photo.on.rectangle",
                                label: L10n.string("files.settings.keepBackground"),
                                isOn: Binding(
                                    get: { store.themeDraft?.customBackground == true },
                                    set: { store.themeDraft?.customBackground = $0 }
                                )
                            )
                            .disabled(!editable)
                        } else {
                            LSValueRow(
                                systemImage: "photo.on.rectangle",
                                label: L10n.string("files.settings.keepBackground"),
                                value: L10n.string("ios.files.settings.theme.not-set"),
                                showsChevron: false
                            )
                        }

                        HStack(spacing: 12) {
                            Image(systemName: "aspectratio")
                                .font(.system(size: 17, weight: .medium))
                                .foregroundStyle(.secondary)
                                .frame(width: 24)
                            Text(L10n.string("files.settings.backgroundPosition"))
                            Spacer(minLength: 8)
                            Picker(L10n.string("files.settings.backgroundPosition"), selection: Binding(
                                get: { store.themeDraft?.backgroundPosition ?? .center },
                                set: { store.themeDraft?.backgroundPosition = $0 }
                            )) {
                                Text(L10n.string("files.settings.center")).tag(FileStationSharingTheme.BackgroundPosition.center)
                                Text(L10n.string("files.settings.fill")).tag(FileStationSharingTheme.BackgroundPosition.fill)
                                Text(L10n.string("files.settings.fit")).tag(FileStationSharingTheme.BackgroundPosition.fit)
                                Text(L10n.string("files.settings.stretch")).tag(FileStationSharingTheme.BackgroundPosition.stretch)
                                Text(L10n.string("files.settings.tile")).tag(FileStationSharingTheme.BackgroundPosition.tile)
                            }
                            .pickerStyle(.menu)
                            .labelsHidden()
                            .disabled(!editable || !draft.customBackground)
                        }
                        .padding(.horizontal, 16)
                        .frame(minHeight: LSMetrics.rowHeight)

                        HStack(spacing: 12) {
                            Image(systemName: "paintpalette")
                                .font(.system(size: 17, weight: .medium))
                                .foregroundStyle(.secondary)
                                .frame(width: 24)
                            if editable {
                                ColorPicker(
                                    L10n.string("files.settings.backgroundColor"),
                                    selection: Binding(
                                        get: { MobileFileStationSettingsStore.color(fromHex: draft.backgroundColor) },
                                        set: { chosen in
                                            if let hex = MobileFileStationSettingsStore.hexString(from: chosen) {
                                                store.themeDraft?.backgroundColor = hex
                                            }
                                        }
                                    ),
                                    supportsOpacity: false
                                )
                            } else {
                                Text(L10n.string("files.settings.backgroundColor"))
                                Spacer()
                                RoundedRectangle(cornerRadius: 6, style: .continuous)
                                    .fill(MobileFileStationSettingsStore.color(fromHex: draft.backgroundColor))
                                    .frame(width: 24, height: 24)
                                    .overlay(
                                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                                            .strokeBorder(palette.stroke, lineWidth: 1)
                                    )
                                Text(draft.backgroundColor)
                                    .font(.caption.monospaced())
                                    .foregroundStyle(.secondary)
                            }
                        }
                        .padding(.horizontal, 16)
                        .frame(minHeight: LSMetrics.rowHeight)
                    }

                    LSFormSection(
                        title: L10n.string("files.settings.footer"),
                        footer: !store.isThemeValid ? L10n.string("files.settings.invalidTheme") : nil
                    ) {
                        LSTextFieldRow(
                            systemImage: "text.alignleft",
                            label: L10n.string("files.settings.footer"),
                            text: Binding(
                                get: { store.themeDraft?.footer ?? "" },
                                set: { store.themeDraft?.footer = $0 }
                            ),
                            placeholder: L10n.string("ios.files.settings.theme.footer-placeholder")
                        )
                        .disabled(!editable)

                        LSToggleRow(
                            systemImage: "chevron.left.forwardslash.chevron.right",
                            label: L10n.string("files.settings.footerHTML"),
                            isOn: Binding(
                                get: { store.themeDraft?.footerUsesHTML == true },
                                set: { store.themeDraft?.footerUsesHTML = $0 }
                            )
                        )
                        .disabled(!editable)
                    }
                }
                .padding(LSMetrics.pagePadding)
            }
            .refreshable {
                await store.loadTheme(force: true)
            }
        }
    }
}

// MARK: - 策略账号选择器子页

private struct MobileFilePolicyAccountPickerView: View {
    let driver: any MobileFileStationSettingsDriver
    let title: String
    @Binding var selection: Set<FileStationPolicyAccountID>

    @Environment(\.lsPalette) private var palette
    @State private var kind: FileStationPrincipal.Kind = .user
    @State private var query = ""
    @State private var rows: [FileStationPolicyAccount] = []
    @State private var offset = 0
    @State private var total = 0
    @State private var isLoading = false
    @State private var errorMessage: String?
    @State private var generation = UUID()

    var body: some View {
        VStack(spacing: 0) {
            VStack(spacing: 10) {
                Picker(L10n.string("files.settings.accountType"), selection: $kind) {
                    Text(L10n.string("files.principals.user")).tag(FileStationPrincipal.Kind.user)
                    Text(L10n.string("files.principals.group")).tag(FileStationPrincipal.Kind.group)
                }
                .pickerStyle(.segmented)

                HStack(spacing: 8) {
                    Image(systemName: "magnifyingglass")
                        .foregroundStyle(.secondary)
                    TextField(L10n.string("files.principals.search"), text: $query)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    if !query.isEmpty {
                        Button { query = "" } label: {
                            Image(systemName: "xmark.circle.fill")
                                .foregroundStyle(.tertiary)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 12)
                .frame(height: 40)
                .lsCard(radius: LSMetrics.fieldRadius)
            }
            .padding(LSMetrics.pagePadding)

            Group {
                if isLoading && rows.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let errorMessage, rows.isEmpty {
                    LSEmptyState(
                        systemImage: "person.2",
                        title: L10n.string("files.principals.loadFailed"),
                        message: errorMessage
                    ) {
                        Button(L10n.string("ios.files.action.retry")) {
                            Task { await load(reset: true) }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else if rows.isEmpty {
                    LSEmptyState(
                        systemImage: "person.2",
                        title: L10n.string("files.principals.empty"),
                        message: L10n.string("files.principals.emptyDetail")
                    )
                } else {
                    ScrollView {
                        VStack(spacing: 14) {
                            LSFormSection(footer: L10n.string("files.settings.adminAccess")) {
                                ForEach(rows) { row in
                                    LSToggleRow(
                                        systemImage: row.id.kind == .user ? "person" : "person.2",
                                        label: row.name,
                                        isOn: Binding(
                                            get: { row.isAdministrator || selection.contains(row.id) },
                                            set: { enabled in
                                                if enabled {
                                                    selection.insert(row.id)
                                                } else {
                                                    selection.remove(row.id)
                                                }
                                            }
                                        )
                                    )
                                    .disabled(row.isAdministrator)
                                }
                            }
                            if offset < total {
                                Button {
                                    Task { await load(reset: false) }
                                } label: {
                                    if isLoading {
                                        ProgressView()
                                    } else {
                                        Text(L10n.string("files.principals.more"))
                                    }
                                }
                                .buttonStyle(LSSecondaryButtonStyle())
                                .disabled(isLoading)
                            }
                        }
                        .padding(.horizontal, LSMetrics.pagePadding)
                        .padding(.bottom, LSMetrics.pagePadding)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
        .task(id: "\(kind.rawValue):\(query)") {
            await load(reset: true)
        }
        .onDisappear { generation = UUID() }
    }

    private func load(reset: Bool) async {
        let token: UUID
        if reset {
            token = UUID()
            generation = token
            rows = []
            offset = 0
            total = 0
        } else {
            guard !isLoading else { return }
            token = generation
        }
        isLoading = true
        errorMessage = nil
        do {
            let page = try await driver.listPolicyAccounts(kind: kind, query: query, offset: offset, limit: 100)
            guard token == generation, !Task.isCancelled else { return }
            let existing = Set(rows.map(\.id))
            rows.append(contentsOf: page.items.filter { !existing.contains($0.id) })
            offset = page.nextOffset
            total = page.total
            isLoading = false
        } catch {
            guard token == generation, !Task.isCancelled else { return }
            isLoading = false
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("files.principals.loadFailed")
        }
    }
}

// MARK: - 单账号限速编辑子页

private struct MobileFileBandwidthEditorView: View {
    let store: MobileFileStationSettingsStore
    let baseline: FileStationBandwidthEntry
    let onSaved: () -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var draft: FileStationBandwidthEntry
    @State private var isSaving = false
    @State private var pendingChange: FileStationSettingsChange?
    @State private var confirmSave = false
    @State private var isSchedulePresented = false

    init(store: MobileFileStationSettingsStore, baseline: FileStationBandwidthEntry, onSaved: @escaping () -> Void) {
        self.store = store
        self.baseline = baseline
        self.onSaved = onSaved
        _draft = State(initialValue: baseline)
    }

    private var canSave: Bool {
        store.isAdminWritable
            && !isSaving
            && pendingChange == nil
            && draft != baseline
            && MobileFileStationSettingsStore.isValidBandwidth(draft)
    }

    var body: some View {
        let editable = store.isAdminWritable && !isSaving && pendingChange == nil
        ScrollView {
            VStack(spacing: 18) {
                if pendingChange != nil {
                    VStack(alignment: .leading, spacing: 10) {
                        Text(L10n.string("ios.files.settings.pending.banner"))
                            .font(.footnote)
                        Button(L10n.string("ios.files.settings.refresh-status")) {
                            Task { await refreshPending() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(isSaving)
                    }
                    .padding(14)
                    .lsCard()
                }

                LSFormSection(
                    title: baseline.name,
                    footer: draft.policy == .enabled || draft.policy == .scheduled
                        ? L10n.string("files.settings.rateUnits")
                        : nil
                ) {
                    HStack(spacing: 12) {
                        Image(systemName: "speedometer")
                            .foregroundStyle(.secondary)
                            .frame(width: 24)
                        Text(L10n.string("files.settings.speedPolicy"))
                        Spacer(minLength: 8)
                        Picker(L10n.string("files.settings.speedPolicy"), selection: $draft.policy) {
                            if baseline.policy == .notConfigured {
                                Text(MobileFileStationSettingsView.unconfiguredBandwidthTitle(baseline.ownerType))
                                    .tag(FileStationBandwidthPolicy.notConfigured)
                            }
                            Text(L10n.string("files.settings.unlimited")).tag(FileStationBandwidthPolicy.disabled)
                            Text(L10n.string("files.settings.alwaysLimit")).tag(FileStationBandwidthPolicy.enabled)
                            Text(L10n.string("files.settings.scheduleLimit")).tag(FileStationBandwidthPolicy.scheduled)
                        }
                        .pickerStyle(.menu)
                        .labelsHidden()
                        .disabled(!editable)
                    }
                    .padding(.horizontal, 16)
                    .frame(minHeight: LSMetrics.rowHeight)

                    if draft.policy == .enabled || draft.policy == .scheduled {
                        rateField(
                            systemImage: "arrow.up.circle",
                            label: L10n.string("files.settings.uploadLimit"),
                            value: $draft.uploadLimit,
                            editable: editable
                        )
                        rateField(
                            systemImage: "arrow.down.circle",
                            label: L10n.string("files.settings.downloadLimit"),
                            value: $draft.downloadLimit,
                            editable: editable
                        )
                    }

                    if draft.policy == .scheduled {
                        rateField(
                            systemImage: "arrow.up.circle.fill",
                            label: L10n.string("files.settings.alternateUpload"),
                            value: $draft.alternateUploadLimit,
                            editable: editable
                        )
                        rateField(
                            systemImage: "arrow.down.circle.fill",
                            label: L10n.string("files.settings.alternateDownload"),
                            value: $draft.alternateDownloadLimit,
                            editable: editable
                        )
                        Button {
                            isSchedulePresented = true
                        } label: {
                            LSValueRow(
                                systemImage: "calendar.badge.clock",
                                label: L10n.string("ios.files.settings.schedule.edit"),
                                showsChevron: true
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }

                if draft.policy != .notConfigured && !MobileFileStationSettingsStore.isValidBandwidth(draft) {
                    Text(L10n.string("files.settings.invalidRate"))
                        .font(.footnote)
                        .foregroundStyle(palette.danger)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 8)
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("files.settings.editLimit"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                if pendingChange != nil {
                    Button(L10n.string("ios.files.settings.refresh-status")) {
                        Task { await refreshPending() }
                    }
                    .disabled(isSaving)
                } else {
                    Button(L10n.string("files.settings.save")) {
                        confirmSave = true
                    }
                    .disabled(!canSave)
                }
            }
        }
        .onChange(of: draft.policy) { _, policy in
            if policy == .scheduled && draft.schedule.isEmpty {
                draft.schedule = String(repeating: "1", count: 168)
            }
        }
        .navigationDestination(isPresented: $isSchedulePresented) {
            MobileFileSchedulePageView(
                title: L10n.string("files.settings.scheduleLimit"),
                schedule: $draft.schedule,
                perAccount: true,
                editable: editable
            )
        }
        .lsDialog(isPresented: $confirmSave) {
            LSDialogCard(
                systemImage: "speedometer",
                title: L10n.string("files.settings.confirm"),
                message: L10n.string("ios.files.settings.confirm.bandwidth-message", baseline.name)
            ) {
                Button {
                    confirmSave = false
                    Task { await save() }
                } label: {
                    Text(L10n.string("files.settings.save"))
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button {
                    confirmSave = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    private func rateField(
        systemImage: String,
        label: String,
        value: Binding<Int>,
        editable: Bool
    ) -> some View {
        LSTextFieldRow(
            systemImage: systemImage,
            label: label,
            text: Binding(
                get: { String(value.wrappedValue) },
                set: { text in
                    let digits = text.filter(\.isNumber)
                    value.wrappedValue = Int(digits) ?? 0
                }
            ),
            placeholder: "0",
            kind: .number
        )
        .disabled(!editable)
    }

    private func save() async {
        guard canSave else { return }
        isSaving = true
        defer { isSaving = false }
        let change = FileStationSettingsChange.bandwidth(baseline: baseline, updated: draft)
        do {
            let result = try await store.saveBandwidth(baseline: baseline, updated: draft)
            handleResult(result, change: change)
        } catch {
            store.toasts?.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    private func refreshPending() async {
        guard !isSaving, let pendingChange else { return }
        isSaving = true
        defer { isSaving = false }
        do {
            let result = try await store.reviewBandwidth(pendingChange)
            handleResult(result, change: pendingChange)
        } catch {
            store.toasts?.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    private func handleResult(_ result: MutationResult, change: FileStationSettingsChange) {
        switch result.status {
        case .confirmedSuccess:
            pendingChange = nil
            store.toasts?.show(L10n.string("files.settings.saved"))
            onSaved()
            dismiss()
        case .permissionDenied:
            pendingChange = nil
            store.toasts?.show(L10n.string("files.advanced.adminRequired"), kind: .error)
        default:
            if result.requiresRefresh {
                pendingChange = change
                store.toasts?.show(L10n.string("ios.files.settings.toast.still-applying"), kind: .info)
            } else {
                pendingChange = nil
                store.toasts?.show(L10n.string("ios.files.settings.toast.save-failed"), kind: .error)
            }
        }
    }
}

// MARK: - 按周时间表编辑子页

private struct MobileFileSchedulePageView: View {
    let title: String
    @Binding var schedule: String
    let perAccount: Bool
    let editable: Bool

    @Environment(\.lsPalette) private var palette
    @State private var painting: UInt8 = 49

    private var weekdaySymbols: [String] {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        return formatter.shortWeekdaySymbols
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text(L10n.string("files.settings.scheduleClock"))
                    .font(.footnote)
                    .foregroundStyle(.secondary)

                if editable {
                    VStack(alignment: .leading, spacing: 10) {
                        Text(L10n.string("files.settings.paintSchedule"))
                            .font(.subheadline.weight(.semibold))
                        Picker(L10n.string("files.settings.paintSchedule"), selection: $painting) {
                            Text(L10n.string("files.settings.unlimited")).tag(UInt8(48))
                            Text(L10n.string("files.settings.defaultLimit")).tag(UInt8(49))
                            if perAccount {
                                Text(L10n.string("files.settings.alternateLimit")).tag(UInt8(50))
                            }
                        }
                        .pickerStyle(.segmented)

                        Button(L10n.string("files.settings.fillSchedule")) {
                            schedule = String(repeating: String(UnicodeScalar(painting)), count: 168)
                        }
                        .buttonStyle(LSSecondaryButtonStyle())
                    }
                    .padding(14)
                    .lsCard()
                }

                if FileStationWeeklySchedule.isValid(schedule, perAccount: perAccount) {
                    ScrollView(.horizontal, showsIndicators: true) {
                        Grid(horizontalSpacing: 4, verticalSpacing: 6) {
                            GridRow {
                                Color.clear.frame(width: 44, height: 18)
                                ForEach(0..<24, id: \.self) { hour in
                                    Text(hour.formatted(.number.locale(L10n.locale)))
                                        .font(.caption2.monospacedDigit())
                                        .foregroundStyle(.secondary)
                                        .frame(width: 28)
                                }
                            }
                            ForEach(0..<7, id: \.self) { day in
                                GridRow {
                                    Text(weekdaySymbols[day])
                                        .font(.caption.weight(.medium))
                                        .frame(width: 44, alignment: .leading)
                                    ForEach(0..<24, id: \.self) { hour in
                                        scheduleCell(day: day, hour: hour)
                                    }
                                }
                            }
                        }
                        .padding(14)
                    }
                    .lsCard()
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
    }

    private func scheduleCell(day: Int, hour: Int) -> some View {
        let index = day * 24 + hour
        let bytes = Array(schedule.utf8)
        let byte = index < bytes.count ? bytes[index] : 48
        let cellTitle = byte == 48
            ? L10n.string("files.settings.unlimited")
            : byte == 49
                ? L10n.string("files.settings.defaultLimit")
                : L10n.string("files.settings.alternateLimit")
        let fill: Color = byte == 48
            ? palette.fill
            : byte == 49
                ? palette.accent.opacity(0.28)
                : Color.orange.opacity(0.32)
        return Button {
            guard editable else { return }
            var updated = Array(schedule.utf8)
            guard index < updated.count else { return }
            updated[index] = painting
            schedule = String(decoding: updated, as: UTF8.self)
        } label: {
            Text(byte == 48 ? "○" : byte == 49 ? "●" : "◆")
                .font(.caption)
                .foregroundStyle(byte == 48 ? .secondary : (byte == 49 ? palette.accent : .orange))
                .frame(width: 28, height: 30)
                .background(fill, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(!editable)
        .accessibilityLabel(
            L10n.string(
                "files.settings.scheduleCell",
                weekdaySymbols[day],
                hour.formatted(.number.locale(L10n.locale)),
                cellTitle
            )
        )
    }
}
