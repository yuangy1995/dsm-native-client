import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Observation
import SwiftUI

// MARK: - 文件权限与所有者管理驱动与状态机

protocol MobileFilePermissionsDriver: Sendable {
    func loadPermissions(for item: FileItem) async throws -> FilePermissionSnapshot
    func loadAccess() async throws -> FileStationAdvancedAccess
    func listPrincipals(prefix: String, offset: Int, limit: Int) async throws -> FileStationPrincipalPage
    func changePermissions(_ change: FilePermissionChange) async throws -> MutationResult
    func reviewPermissions(_ change: FilePermissionChange) async throws -> MutationResult
}

struct DsmFilePermissionsDriver: MobileFilePermissionsDriver {
    private let repositoryProvider: @MainActor @Sendable () -> DsmFileRepository

    init(repositoryProvider: @escaping @MainActor @Sendable () -> DsmFileRepository) {
        self.repositoryProvider = repositoryProvider
    }

    func loadPermissions(for item: FileItem) async throws -> FilePermissionSnapshot {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadFilePermissions(item)
    }

    func loadAccess() async throws -> FileStationAdvancedAccess {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.loadFileStationAdvancedAccess()
    }

    func listPrincipals(prefix: String, offset: Int, limit: Int) async throws -> FileStationPrincipalPage {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.listFileStationPrincipals(prefix: prefix, offset: offset, limit: limit)
    }

    func changePermissions(_ change: FilePermissionChange) async throws -> MutationResult {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.changeFilePermissions(change)
    }

    func reviewPermissions(_ change: FilePermissionChange) async throws -> MutationResult {
        let repo = await MainActor.run { repositoryProvider() }
        return try await repo.reviewFilePermissions(change)
    }
}

@MainActor
@Observable
final class MobileFilePermissionsStore {
    static let maxExplicitRules = 200

    let item: FileItem
    let driver: any MobileFilePermissionsDriver
    let toasts: LSToastCenter?

    private(set) var snapshot: FilePermissionSnapshot?
    private(set) var access: FileStationAdvancedAccess?
    private(set) var isLoading = true
    private(set) var errorMessage: String?

    var explicitRules: [FileACLRule] = []
    var posixDigits: [Int] = [7, 5, 5]
    var selectedOwner: FileStationPrincipal?
    var selectedGroup: FileStationPrincipal?
    var applyRecursively = false

    private(set) var isSaving = false
    private(set) var submittedChange: FilePermissionChange?
    private(set) var pendingResult: MutationResult?
    private(set) var saveErrorMessage: String?

    init(item: FileItem, driver: any MobileFilePermissionsDriver, toasts: LSToastCenter? = nil) {
        self.item = item
        self.driver = driver
        self.toasts = toasts
    }

    // MARK: - 权限门禁（对齐 DsmMac 与 DsmFileRepository+Permissions 不变量）

    var baselineExplicitRules: [FileACLRule] {
        snapshot?.rules.filter { $0.level == 0 } ?? []
    }

    var inheritedRules: [FileACLRule] {
        snapshot?.rules.filter { $0.level > 0 } ?? []
    }

    var posixModeString: String {
        posixDigits.map(String.init).joined()
    }

    var permitsChanges: Bool {
        guard let snapshot else { return false }
        return snapshot.canChangePermissions || (snapshot.owner?.canChange == true && access?.isAdministrator == true)
    }

    var editable: Bool {
        !isLoading && !isSaving && submittedChange == nil && access?.writesEnabled == true && permitsChanges
    }

    var canEditRules: Bool {
        editable && snapshot?.canChangePermissions == true
    }

    var canChangeOwner: Bool {
        guard editable, let snapshot, access?.isAdministrator == true else { return false }
        return snapshot.isACL ? (snapshot.owner?.canChange == true) : true
    }

    var canChangeGroup: Bool {
        guard editable, let snapshot, !snapshot.isACL, access?.isAdministrator == true else { return false }
        return true
    }

    var hasChanges: Bool {
        guard let snapshot else { return false }
        let rulesChanged = snapshot.isACL && explicitRules != baselineExplicitRules
        let posixChanged = !snapshot.isACL && posixModeString != (snapshot.posixMode ?? "000")
        return rulesChanged || posixChanged || selectedOwner != nil || selectedGroup != nil
    }

    var removedRules: [FileACLRule] {
        guard let snapshot, snapshot.isACL else { return [] }
        return baselineExplicitRules.filter { old in
            !explicitRules.contains { Self.sameRuleIdentity($0, old) }
        }
    }

    var changedAccountNames: [String] {
        guard let snapshot, snapshot.isACL else { return [] }
        let old = baselineExplicitRules
        let names = old.filter { !explicitRules.contains($0) }.map(\.ownerName)
            + explicitRules.filter { !old.contains($0) }.map(\.ownerName)
        return Array(Set(names.map { $0.isEmpty ? L10n.string("files.permissions.unknownAccount") : $0 })).sorted()
    }

    var mayRemoveAccess: Bool {
        guard let snapshot else { return false }
        if !snapshot.isACL {
            if let original = snapshot.posixMode,
               let oldBits = Int(original, radix: 8),
               let newBits = Int(posixModeString, radix: 8),
               (oldBits & ~newBits) != 0 {
                return true
            }
            return false
        }
        if !removedRules.isEmpty { return true }
        let old = baselineExplicitRules
        return explicitRules.contains { rule in
            guard let previous = old.first(where: { Self.sameRuleIdentity($0, rule) }) else {
                return rule.effect == .deny
            }
            return previous.effect != rule.effect
                || previous.inheritance != rule.inheritance
                || (rule.effect == .allow
                    ? !previous.rights.isSubset(of: rule.rights)
                    : !rule.rights.isSubset(of: previous.rights))
        }
    }

    private static func sameRuleIdentity(_ lhs: FileACLRule, _ rhs: FileACLRule) -> Bool {
        lhs.ownerType == rhs.ownerType
            && lhs.ownerName == rhs.ownerName
            && lhs.ownerID == rhs.ownerID
            && lhs.effect == rhs.effect
    }

    // MARK: - 规则与所有者草稿编辑

    func addPrincipals(_ principals: Set<FileStationPrincipal>) {
        guard canEditRules else { return }
        let ordered = principals.sorted { $0.id < $1.id }
        for principal in ordered {
            guard explicitRules.count < Self.maxExplicitRules else { break }
            let exists = explicitRules.contains {
                $0.ownerName == principal.name && $0.ownerType == principal.kind.rawValue
            }
            guard !exists else { continue }
            explicitRules.append(
                FileACLRule(
                    ownerType: principal.kind.rawValue,
                    ownerName: principal.name,
                    effect: .allow,
                    rights: [.readData, .readAttributes, .readExtendedAttributes, .readPermissions],
                    inheritance: [.thisFolder],
                    level: 0
                )
            )
        }
        saveErrorMessage = nil
    }

    func updateRule(at index: Int, to updated: FileACLRule) {
        guard canEditRules, explicitRules.indices.contains(index), updated.level == 0 else { return }
        explicitRules[index] = updated
        saveErrorMessage = nil
    }

    func removeRule(at index: Int) {
        guard canEditRules, explicitRules.indices.contains(index) else { return }
        explicitRules.remove(at: index)
        saveErrorMessage = nil
    }

    @discardableResult
    func selectOwner(_ principal: FileStationPrincipal?) -> Bool {
        guard canChangeOwner else { return false }
        if let principal, snapshot?.isACL == false, principal.kind != .user {
            saveErrorMessage = L10n.string("files.permissions.chooseOne")
            return false
        }
        selectedOwner = principal
        saveErrorMessage = nil
        return true
    }

    @discardableResult
    func selectGroup(_ principal: FileStationPrincipal?) -> Bool {
        guard canChangeGroup else { return false }
        if let principal, principal.kind != .group {
            saveErrorMessage = L10n.string("files.permissions.chooseOne")
            return false
        }
        selectedGroup = principal
        saveErrorMessage = nil
        return true
    }

    func buildChange() -> FilePermissionChange? {
        guard let snapshot, editable, hasChanges else { return nil }
        let updatedExplicit = snapshot.isACL && explicitRules != baselineExplicitRules ? explicitRules : nil
        let updatedPosix = !snapshot.isACL && posixModeString != snapshot.posixMode ? posixModeString : nil
        let recursive = applyRecursively && snapshot.target.isDirectory
        return FilePermissionChange(
            baseline: snapshot,
            explicitRules: updatedExplicit,
            posixMode: updatedPosix,
            owner: selectedOwner,
            group: snapshot.isACL ? nil : selectedGroup,
            recursive: recursive,
            confirmedScope: recursive,
            confirmedOwner: selectedOwner != nil || selectedGroup != nil,
            confirmedAccessRemoval: true
        )
    }

    // MARK: - 读取、提交与写后回读

    func load() async {
        isLoading = true
        errorMessage = nil
        saveErrorMessage = nil
        defer { isLoading = false }
        do {
            let loaded = try await driver.loadPermissions(for: item)
            snapshot = loaded
            explicitRules = loaded.rules.filter { $0.level == 0 }
            if let mode = loaded.posixMode, mode.count == 3 {
                let parsed = mode.compactMap { Int(String($0)) }
                posixDigits = parsed.count == 3 ? parsed : [7, 5, 5]
            } else {
                posixDigits = [7, 5, 5]
            }
            selectedOwner = nil
            selectedGroup = nil
            applyRecursively = false
            submittedChange = nil
            pendingResult = nil
            access = try? await driver.loadAccess()
        } catch {
            errorMessage = Self.userMessage(for: error)
        }
    }

    @discardableResult
    func saveConfirmed() async -> MutationResult? {
        guard !isSaving, let change = buildChange() else { return nil }
        isSaving = true
        saveErrorMessage = nil
        defer { isSaving = false }
        do {
            let result = try await driver.changePermissions(change)
            return await handleSaveResult(result, change: change)
        } catch {
            // 提交前失败（例如自我拒绝预检拦截或基线已变）保持解锁，让用户调整规则或刷新后重试。
            submittedChange = nil
            pendingResult = nil
            let message = Self.userMessage(for: error)
            saveErrorMessage = message
            toasts?.show(message, kind: .error)
            return nil
        }
    }

    @discardableResult
    func refreshPendingReview() async -> MutationResult? {
        guard !isSaving, let submittedChange else { return nil }
        isSaving = true
        saveErrorMessage = nil
        defer { isSaving = false }
        do {
            let result = try await driver.reviewPermissions(submittedChange)
            return await handleSaveResult(result, change: submittedChange)
        } catch {
            let message = Self.userMessage(for: error)
            saveErrorMessage = message
            toasts?.show(message, kind: .error)
            return nil
        }
    }

    private func handleSaveResult(_ result: MutationResult, change: FilePermissionChange) async -> MutationResult {
        switch result.status {
        case .confirmedSuccess:
            submittedChange = nil
            pendingResult = nil
            await load()
            toasts?.show(L10n.string("files.permissions.saved"))
        case .permissionDenied:
            submittedChange = nil
            pendingResult = nil
            let message = L10n.string("files.permissions.cannotEdit")
            saveErrorMessage = message
            toasts?.show(message, kind: .error)
        default:
            if result.requiresRefresh {
                submittedChange = change
                pendingResult = result
                let message = result.localizationKey.map { L10n.string($0) }
                    ?? L10n.string("ios.files.permissions.pending.toast")
                toasts?.show(message, kind: .info)
            } else {
                submittedChange = nil
                pendingResult = nil
                let message = L10n.string("ios.files.permissions.error.save")
                saveErrorMessage = message
                toasts?.show(message, kind: .error)
            }
        }
        return result
    }

    private static func userMessage(for error: Error) -> String {
        if let appError = error as? AppError { return appError.safeUserMessage }
        if let localized = error as? LocalizedError, let desc = localized.errorDescription { return desc }
        return L10n.string("files.advanced.readFailed")
    }
}

// MARK: - 文件权限与所有者主页面

struct MobileFilePermissionsView: View {
    let context: MobileWorkspaceContext
    let item: FileItem

    @Environment(\.lsPalette) private var palette
    @State private var store: MobileFilePermissionsStore
    @State private var route: PermissionSubRoute?
    @State private var isConfirmSavePresented = false

    private enum PermissionSubRoute: Hashable, Identifiable {
        case editRule(Int)
        case addPrincipals
        case pickOwner
        case pickGroup

        var id: String {
            switch self {
            case .editRule(let index): "edit-rule-\(index)"
            case .addPrincipals: "add-principals"
            case .pickOwner: "pick-owner"
            case .pickGroup: "pick-group"
            }
        }
    }

    init(context: MobileWorkspaceContext, item: FileItem) {
        self.context = context
        self.item = item
        let driver = DsmFilePermissionsDriver { context.files }
        _store = State(initialValue: MobileFilePermissionsStore(item: item, driver: driver, toasts: context.toasts))
    }

    var body: some View {
        Group {
            if store.isLoading && store.snapshot == nil {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.errorMessage, store.snapshot == nil {
                LSEmptyState(
                    systemImage: "lock.shield",
                    title: L10n.string("files.permissions.loadFailed"),
                    message: error
                ) {
                    Button(L10n.string("ios.files.action.retry")) {
                        Task { await store.load() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if let snapshot = store.snapshot {
                ScrollView {
                    VStack(spacing: 18) {
                        statusNotices(snapshot)
                        summarySection(snapshot)
                        ownerSection(snapshot)
                        if snapshot.isACL {
                            aclExplicitSection(snapshot)
                            aclInheritedSection
                        } else {
                            posixSection(snapshot)
                        }
                        if snapshot.target.isDirectory && store.editable {
                            LSFormSection {
                                LSToggleRow(
                                    systemImage: "folder.fill.badge.gearshape",
                                    label: L10n.string("files.permissions.recursive"),
                                    isOn: $store.applyRecursively
                                )
                            }
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.load()
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("files.permissions.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                if store.submittedChange != nil {
                    Button(L10n.string("ios.files.settings.refresh-status")) {
                        Task { _ = await store.refreshPendingReview() }
                    }
                    .disabled(store.isSaving)
                } else if store.editable {
                    Button(L10n.string("files.permissions.save")) {
                        isConfirmSavePresented = true
                    }
                    .disabled(!store.hasChanges || store.isSaving)
                }
            }
        }
        .task { await store.load() }
        .navigationDestination(item: $route) { target in
            subRouteView(target)
        }
        .lsDialog(isPresented: $isConfirmSavePresented) {
            confirmSaveDialog
        }
    }

    @ViewBuilder
    private func statusNotices(_ snapshot: FilePermissionSnapshot) -> some View {
        if store.access?.writesEnabled != true {
            noticeBanner(
                systemImage: "lock.fill",
                tint: .secondary,
                message: L10n.string("files.advanced.permissionUnavailable")
            )
        } else if !store.permitsChanges {
            noticeBanner(
                systemImage: "lock.fill",
                tint: .secondary,
                message: snapshot.isACL
                    ? L10n.string("files.permissions.readOnly")
                    : L10n.string("files.advanced.adminRequired")
            )
        }

        if let saveError = store.saveErrorMessage {
            noticeBanner(
                systemImage: "exclamationmark.triangle.fill",
                tint: palette.danger,
                message: saveError
            )
        }

        if store.submittedChange != nil {
            VStack(alignment: .leading, spacing: 10) {
                let message = store.pendingResult?.localizationKey.map { L10n.string($0) }
                    ?? L10n.string("ios.files.permissions.pending.banner")
                HStack(alignment: .top, spacing: 8) {
                    Image(systemName: "clock.arrow.circlepath")
                        .foregroundStyle(palette.accent)
                    Text(message)
                        .font(.footnote)
                }
                Button {
                    Task { _ = await store.refreshPendingReview() }
                } label: {
                    if store.isSaving {
                        ProgressView().tint(.white)
                    } else {
                        Text(L10n.string("ios.files.settings.refresh-status"))
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(store.isSaving)
            }
            .padding(14)
            .lsCard()
        }
    }

    private func noticeBanner(systemImage: String, tint: Color, message: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: systemImage)
                .foregroundStyle(tint)
                .padding(.top, 2)
            Text(message)
                .font(.footnote)
                .foregroundStyle(tint == .secondary ? .secondary : tint)
            Spacer(minLength: 0)
        }
        .padding(14)
        .lsCard()
    }

    private func summarySection(_ snapshot: FilePermissionSnapshot) -> some View {
        LSFormSection(title: L10n.string("ios.files.permissions.summary")) {
            LSValueRow(
                systemImage: MobileFilesHelpers.iconName(for: snapshot.target),
                label: L10n.string("ios.files.details.name"),
                value: snapshot.target.name,
                showsChevron: false
            )
            LSValueRow(
                systemImage: "folder",
                label: L10n.string("ios.files.details.path"),
                value: snapshot.target.path,
                showsChevron: false
            )
            LSValueRow(
                systemImage: "shield.lefthalf.filled",
                label: L10n.string("ios.files.permissions.mode"),
                value: L10n.string(snapshot.isACL ? "ios.files.permissions.mode.advanced" : "ios.files.permissions.mode.basic"),
                showsChevron: false
            )
        }
    }

    private func ownerSection(_ snapshot: FilePermissionSnapshot) -> some View {
        let currentOwner = snapshot.owner?.name ?? snapshot.target.owner ?? "—"
        let currentGroup = snapshot.target.group ?? "—"
        return LSFormSection(
            title: L10n.string("ios.files.permissions.owner-section"),
            footer: store.access?.isAdministrator == false && store.permitsChanges
                ? L10n.string("ios.files.permissions.owner-admin-only")
                : nil
        ) {
            ownerRow(
                systemImage: "person",
                label: L10n.string("ios.files.permissions.owner"),
                currentValue: currentOwner,
                pendingValue: store.selectedOwner?.name,
                editable: store.canChangeOwner,
                onPick: { route = .pickOwner },
                onClear: { _ = store.selectOwner(nil) }
            )

            if !snapshot.isACL {
                ownerRow(
                    systemImage: "person.2",
                    label: L10n.string("ios.files.permissions.group"),
                    currentValue: currentGroup,
                    pendingValue: store.selectedGroup?.name,
                    editable: store.canChangeGroup,
                    onPick: { route = .pickGroup },
                    onClear: { _ = store.selectGroup(nil) }
                )
            }
        }
    }

    @ViewBuilder
    private func ownerRow(
        systemImage: String,
        label: String,
        currentValue: String,
        pendingValue: String?,
        editable: Bool,
        onPick: @escaping () -> Void,
        onClear: @escaping () -> Void
    ) -> some View {
        HStack(spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 17, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: 24)
            VStack(alignment: .leading, spacing: 2) {
                Text(label)
                    .font(.body)
                if let pendingValue {
                    Text("\(currentValue) → \(pendingValue)")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.accent)
                } else {
                    Text(currentValue)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 8)
            if editable {
                if pendingValue != nil {
                    Button(L10n.string("ios.files.permissions.reset"), action: onClear)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(.secondary)
                }
                Button(L10n.string("ios.files.permissions.change"), action: onPick)
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(palette.accent)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(palette.accent.opacity(0.12), in: Capsule())
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
    }

    // MARK: - ACL 显式与继承规则区

    private func aclExplicitSection(_ snapshot: FilePermissionSnapshot) -> some View {
        LSFormSection(
            title: L10n.string("files.permissions.explicit"),
            footer: !snapshot.canChangePermissions ? L10n.string("files.permissions.readOnly") : nil
        ) {
            if store.explicitRules.isEmpty {
                LSValueRow(
                    systemImage: "info.circle",
                    label: L10n.string("files.permissions.noExplicit"),
                    showsChevron: false
                )
            } else {
                ForEach(store.explicitRules.indices, id: \.self) { index in
                    let rule = store.explicitRules[index]
                    Button {
                        route = .editRule(index)
                    } label: {
                        aclRuleRow(rule, editable: store.canEditRules)
                    }
                    .buttonStyle(.plain)
                }
            }

            if store.canEditRules && store.explicitRules.count < MobileFilePermissionsStore.maxExplicitRules {
                Button {
                    route = .addPrincipals
                } label: {
                    LSValueRow(
                        systemImage: "person.badge.plus",
                        label: L10n.string("files.permissions.addAccount"),
                        tint: palette.accent,
                        showsChevron: true
                    )
                }
                .buttonStyle(.plain)
            }

            ForEach(Array(store.removedRules.enumerated()), id: \.offset) { _, removed in
                HStack(spacing: 12) {
                    Image(systemName: "minus.circle.fill")
                        .foregroundStyle(palette.danger)
                        .frame(width: 24)
                    Text(L10n.string("files.permissions.removing", removed.ownerName))
                        .font(.subheadline)
                        .foregroundStyle(palette.danger)
                    Spacer()
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
            }
        }
    }

    private var aclInheritedSection: some View {
        LSFormSection(
            title: L10n.string("files.permissions.inherited"),
            footer: L10n.string("ios.files.permissions.inherited-hint")
        ) {
            if store.inheritedRules.isEmpty {
                LSValueRow(
                    systemImage: "info.circle",
                    label: L10n.string("files.permissions.noInherited"),
                    showsChevron: false
                )
            } else {
                ForEach(Array(store.inheritedRules.enumerated()), id: \.offset) { _, rule in
                    aclRuleRow(rule, editable: false, isInherited: true)
                }
            }
        }
    }

    private func aclRuleRow(_ rule: FileACLRule, editable: Bool, isInherited: Bool = false) -> some View {
        let displayName = rule.ownerName.isEmpty
            ? L10n.string("files.permissions.unknownAccount")
            : rule.ownerName
        return HStack(spacing: 12) {
            Image(systemName: rule.effect == .allow ? "checkmark.shield" : "xmark.shield")
                .foregroundStyle(rule.effect == .allow ? palette.success : palette.danger)
                .frame(width: 24)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(displayName)
                        .font(.body)
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    if isInherited {
                        Text(L10n.string("ios.files.permissions.inherited-badge"))
                            .font(.caption2.weight(.medium))
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(palette.fill, in: Capsule())
                    }
                }
                Text(Self.aclSummary(for: rule))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            Spacer(minLength: 8)
            if editable {
                Image(systemName: "chevron.right")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.tertiary)
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .contentShape(Rectangle())
    }

    // MARK: - POSIX 基础权限区

    @ViewBuilder
    private func posixSection(_ snapshot: FilePermissionSnapshot) -> some View {
        let editable = store.canEditRules
        LSFormSection(title: L10n.string("ios.files.permissions.owner-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 0, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 0, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 0, bit: 1, editable: editable)
        }
        LSFormSection(title: L10n.string("ios.files.permissions.group-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 1, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 1, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 1, bit: 1, editable: editable)
        }
        LSFormSection(title: L10n.string("ios.files.permissions.others-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 2, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 2, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 2, bit: 1, editable: editable)
        }
    }

    private func posixBitRow(label: String, groupIndex: Int, bit: Int, editable: Bool) -> some View {
        let isOn = Binding<Bool>(
            get: { (store.posixDigits[groupIndex] & bit) != 0 },
            set: { enabled in
                guard editable else { return }
                if enabled {
                    store.posixDigits[groupIndex] |= bit
                } else {
                    store.posixDigits[groupIndex] &= ~bit
                }
            }
        )
        return LSToggleRow(systemImage: "checkmark.circle", label: label, isOn: isOn)
            .disabled(!editable)
    }

    // MARK: - 危险修改二次确认弹窗

    private var confirmSaveDialog: some View {
        let isHighRisk = store.mayRemoveAccess
            || store.applyRecursively
            || store.selectedOwner != nil
            || store.selectedGroup != nil
        return LSDialogCard(
            systemImage: isHighRisk ? "exclamationmark.shield.fill" : "lock.shield",
            tint: isHighRisk ? palette.danger : palette.accent,
            title: L10n.string("ios.files.permissions.confirm.title"),
            message: L10n.string("ios.files.permissions.confirm.message")
        ) {
            VStack(alignment: .leading, spacing: 8) {
                if let snapshot = store.snapshot, !snapshot.isACL, store.posixModeString != snapshot.posixMode {
                    confirmBullet(
                        systemImage: "slider.horizontal.3",
                        tint: .primary,
                        text: L10n.string("files.permissions.modeChange", snapshot.posixMode ?? "—", store.posixModeString)
                    )
                }
                if let owner = store.selectedOwner {
                    confirmBullet(
                        systemImage: "person.fill",
                        tint: palette.danger,
                        text: L10n.string("files.permissions.newOwner", owner.name)
                    )
                }
                if let group = store.selectedGroup {
                    confirmBullet(
                        systemImage: "person.2.fill",
                        tint: palette.danger,
                        text: L10n.string("files.permissions.newGroup", group.name)
                    )
                }
                if !store.changedAccountNames.isEmpty {
                    ForEach(Array(store.changedAccountNames.prefix(5).enumerated()), id: \.offset) { _, name in
                        confirmBullet(
                            systemImage: "shield",
                            tint: .primary,
                            text: L10n.string("files.permissions.accountChange", name)
                        )
                    }
                    if store.changedAccountNames.count > 5 {
                        Text(L10n.string("ios.files.permissions.confirm.more-accounts", store.changedAccountNames.count - 5))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                if store.applyRecursively && store.snapshot?.target.isDirectory == true {
                    confirmBullet(
                        systemImage: "folder.fill.badge.gearshape",
                        tint: palette.danger,
                        text: L10n.string("ios.files.permissions.confirm.recursive-risk")
                    )
                }
                if store.mayRemoveAccess {
                    confirmBullet(
                        systemImage: "exclamationmark.triangle.fill",
                        tint: palette.danger,
                        text: L10n.string("ios.files.permissions.confirm.removal-risk")
                    )
                }
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        } actions: {
            Button(role: isHighRisk ? .destructive : nil) {
                isConfirmSavePresented = false
                Task { _ = await store.saveConfirmed() }
            } label: {
                Text(L10n.string("files.permissions.save"))
            }
            .buttonStyle(LSPrimaryButtonStyle(role: isHighRisk ? .destructive : nil))

            Button {
                isConfirmSavePresented = false
            } label: {
                Text(L10n.string("ios.common.cancel"))
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func confirmBullet(systemImage: String, tint: Color, text: String) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: systemImage)
                .font(.caption.weight(.semibold))
                .foregroundStyle(tint)
                .padding(.top, 2)
            Text(text)
                .font(.caption)
                .foregroundStyle(tint == palette.danger ? palette.danger : .primary)
        }
    }

    // MARK: - 子页面导航

    @ViewBuilder
    private func subRouteView(_ target: PermissionSubRoute) -> some View {
        switch target {
        case .editRule(let index):
            if store.explicitRules.indices.contains(index) {
                MobileACLRuleEditorView(
                    rule: store.explicitRules[index],
                    isDirectory: item.isDirectory,
                    editable: store.canEditRules,
                    onSave: { updated in
                        store.updateRule(at: index, to: updated)
                    },
                    onDelete: {
                        store.removeRule(at: index)
                    }
                )
            }
        case .addPrincipals:
            MobileFilePrincipalPickerView(
                driver: store.driver,
                title: L10n.string("files.permissions.addAccount"),
                allowedKinds: Set(FileStationPrincipal.Kind.allCases),
                allowsMultiple: true,
                onComplete: { picked in
                    store.addPrincipals(picked)
                }
            )
        case .pickOwner:
            MobileFilePrincipalPickerView(
                driver: store.driver,
                title: L10n.string("files.permissions.chooseOwner"),
                allowedKinds: store.snapshot?.isACL == true ? Set(FileStationPrincipal.Kind.allCases) : [.user],
                allowsMultiple: false,
                onComplete: { picked in
                    if let first = picked.first {
                        _ = store.selectOwner(first)
                    }
                }
            )
        case .pickGroup:
            MobileFilePrincipalPickerView(
                driver: store.driver,
                title: L10n.string("files.permissions.chooseGroup"),
                allowedKinds: [.group],
                allowsMultiple: false,
                onComplete: { picked in
                    if let first = picked.first {
                        _ = store.selectGroup(first)
                    }
                }
            )
        }
    }

    static func aclSummary(for rule: FileACLRule) -> String {
        var labels: [String] = []
        if rule.rights.contains(.readData) || rule.rights.contains(.readAttributes) {
            labels.append(L10n.string("ios.files.permissions.read"))
        }
        if rule.rights.contains(.writeData) || rule.rights.contains(.append) || rule.rights.contains(.delete) {
            labels.append(L10n.string("ios.files.permissions.write"))
        }
        if rule.rights.contains(.changePermissions) || rule.rights.contains(.takeOwnership) {
            labels.append(L10n.string("ios.files.permissions.manage"))
        }
        let effect = L10n.string(rule.effect == .allow ? "files.permissions.allow" : "files.permissions.deny")
        return labels.isEmpty ? effect : "\(effect) · \(labels.joined(separator: " / "))"
    }
}

// MARK: - 单条 ACL 显式规则编辑子页

private struct MobileACLRuleEditorView: View {
    let isDirectory: Bool
    let editable: Bool
    let onSave: (FileACLRule) -> Void
    let onDelete: () -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var draft: FileACLRule
    @State private var isConfirmDeletePresented = false

    private static let readRights: [FileACLRight] = [
        .readData, .execute, .readAttributes, .readExtendedAttributes, .readPermissions
    ]
    private static let writeRights: [FileACLRight] = [
        .writeData, .append, .delete, .deleteChildren, .writeAttributes, .writeExtendedAttributes
    ]
    private static let manageRights: [FileACLRight] = [
        .changePermissions, .takeOwnership
    ]

    init(
        rule: FileACLRule,
        isDirectory: Bool,
        editable: Bool,
        onSave: @escaping (FileACLRule) -> Void,
        onDelete: @escaping () -> Void
    ) {
        self.isDirectory = isDirectory
        self.editable = editable
        self.onSave = onSave
        self.onDelete = onDelete
        _draft = State(initialValue: rule)
    }

    private var title: String {
        draft.ownerName.isEmpty ? L10n.string("files.permissions.unknownAccount") : draft.ownerName
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("files.permissions.effect")) {
                    HStack(spacing: 12) {
                        Image(systemName: draft.effect == .allow ? "checkmark.shield" : "xmark.shield")
                            .foregroundStyle(draft.effect == .allow ? palette.success : palette.danger)
                            .frame(width: 24)
                        Picker(L10n.string("files.permissions.effect"), selection: $draft.effect) {
                            Text(L10n.string("files.permissions.allow")).tag(FileACLRule.Effect.allow)
                            Text(L10n.string("files.permissions.deny")).tag(FileACLRule.Effect.deny)
                        }
                        .pickerStyle(.segmented)
                        .disabled(!editable)
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                }

                LSFormSection(title: L10n.string("ios.files.permissions.read")) {
                    ForEach(Self.readRights, id: \.self) { right in
                        rightRow(right)
                    }
                }

                LSFormSection(title: L10n.string("ios.files.permissions.write")) {
                    ForEach(Self.writeRights, id: \.self) { right in
                        rightRow(right)
                    }
                }

                LSFormSection(title: L10n.string("ios.files.permissions.manage")) {
                    ForEach(Self.manageRights, id: \.self) { right in
                        rightRow(right)
                    }
                }

                if isDirectory {
                    LSFormSection(title: L10n.string("ios.files.permissions.inheritance-section")) {
                        ForEach(FileACLInheritance.allCases, id: \.self) { scope in
                            LSToggleRow(
                                systemImage: "folder",
                                label: Self.inheritanceTitle(scope),
                                isOn: Binding(
                                    get: { draft.inheritance.contains(scope) },
                                    set: { enabled in
                                        if enabled { draft.inheritance.insert(scope) } else { draft.inheritance.remove(scope) }
                                    }
                                )
                            )
                            .disabled(!editable)
                        }
                    }
                }

                if editable {
                    Button(role: .destructive) {
                        isConfirmDeletePresented = true
                    } label: {
                        Label(L10n.string("files.permissions.removeRule"), systemImage: "trash")
                    }
                    .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if editable {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.files.selection.done")) {
                        onSave(draft)
                        dismiss()
                    }
                }
            }
        }
        .lsDialog(isPresented: $isConfirmDeletePresented) {
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("files.permissions.removeRule"),
                message: L10n.string("files.permissions.removing", title)
            ) {
                Button(role: .destructive) {
                    isConfirmDeletePresented = false
                    onDelete()
                    dismiss()
                } label: {
                    Text(L10n.string("files.permissions.removeRule"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    isConfirmDeletePresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    private func rightRow(_ right: FileACLRight) -> some View {
        LSToggleRow(
            systemImage: "checkmark.circle",
            label: Self.rightTitle(right),
            isOn: Binding(
                get: { draft.rights.contains(right) },
                set: { enabled in
                    if enabled { draft.rights.insert(right) } else { draft.rights.remove(right) }
                }
            )
        )
        .disabled(!editable)
    }

    private static func inheritanceTitle(_ scope: FileACLInheritance) -> String {
        switch scope {
        case .thisFolder: L10n.string("files.permissions.scope.current")
        case .childFiles: L10n.string("files.permissions.scope.files")
        case .childFolders: L10n.string("files.permissions.scope.folders")
        case .allDescendants: L10n.string("files.permissions.scope.descendants")
        }
    }

    private static func rightTitle(_ right: FileACLRight) -> String {
        switch right {
        case .readData: L10n.string("files.permissions.right.read")
        case .writeData: L10n.string("files.permissions.right.write")
        case .execute: L10n.string("files.permissions.right.execute")
        case .append: L10n.string("files.permissions.right.append")
        case .delete: L10n.string("files.permissions.right.delete")
        case .deleteChildren: L10n.string("files.permissions.right.deleteChildren")
        case .readAttributes: L10n.string("files.permissions.right.readAttributes")
        case .writeAttributes: L10n.string("files.permissions.right.writeAttributes")
        case .readExtendedAttributes: L10n.string("files.permissions.right.readExtended")
        case .writeExtendedAttributes: L10n.string("files.permissions.right.writeExtended")
        case .readPermissions: L10n.string("files.permissions.right.readPermissions")
        case .changePermissions: L10n.string("files.permissions.right.changePermissions")
        case .takeOwnership: L10n.string("files.permissions.right.owner")
        }
    }
}

// MARK: - 账号与群组选择子页

private struct MobileFilePrincipalPickerView: View {
    let driver: any MobileFilePermissionsDriver
    let title: String
    let allowedKinds: Set<FileStationPrincipal.Kind>
    let allowsMultiple: Bool
    let onComplete: (Set<FileStationPrincipal>) -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var query = ""
    @State private var items: [FileStationPrincipal] = []
    @State private var selection: Set<FileStationPrincipal> = []
    @State private var nextOffset = 0
    @State private var total = 0
    @State private var isLoading = false
    @State private var errorMessage: String?
    @State private var generation = UUID()

    private var visibleItems: [FileStationPrincipal] {
        items.filter { allowedKinds.contains($0.kind) }
    }

    var body: some View {
        VStack(spacing: 0) {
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
            .padding(LSMetrics.pagePadding)

            Group {
                if isLoading && items.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let errorMessage, items.isEmpty {
                    LSEmptyState(
                        systemImage: "person.crop.circle.badge.exclamationmark",
                        title: L10n.string("files.principals.loadFailed"),
                        message: errorMessage
                    ) {
                        Button(L10n.string("ios.files.action.retry")) {
                            Task { await load(reset: true) }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else if visibleItems.isEmpty {
                    LSEmptyState(
                        systemImage: "person.2",
                        title: L10n.string("files.principals.empty"),
                        message: L10n.string("files.principals.emptyDetail")
                    )
                } else {
                    ScrollView {
                        VStack(spacing: 14) {
                            VStack(spacing: 0) {
                                ForEach(Array(visibleItems.enumerated()), id: \.element.id) { index, principal in
                                    principalRow(principal)
                                    if index < visibleItems.count - 1 {
                                        Rectangle()
                                            .fill(palette.separator)
                                            .frame(height: 1)
                                            .padding(.leading, 52)
                                    }
                                }
                            }
                            .lsCard()

                            if nextOffset < total {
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
        .toolbar {
            if allowsMultiple {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.files.selection.done")) {
                        onComplete(selection)
                        dismiss()
                    }
                    .disabled(selection.isEmpty)
                }
            }
        }
        .task(id: query) {
            await load(reset: true)
        }
        .onDisappear { generation = UUID() }
    }

    private func principalRow(_ principal: FileStationPrincipal) -> some View {
        let isSelected = selection.contains(principal)
        return Button {
            if allowsMultiple {
                if isSelected {
                    selection.remove(principal)
                } else {
                    selection.insert(principal)
                }
            } else {
                onComplete([principal])
                dismiss()
            }
        } label: {
            HStack(spacing: 12) {
                Image(systemName: principal.kind == .user ? "person" : "person.2")
                    .font(.system(size: 16, weight: .medium))
                    .foregroundStyle(.secondary)
                    .frame(width: 24)
                VStack(alignment: .leading, spacing: 2) {
                    Text(principal.name)
                        .font(.body)
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    Text(L10n.string(principal.kind == .user ? "files.principals.user" : "files.principals.group"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer(minLength: 8)
                if allowsMultiple {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 20))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 11)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private func load(reset: Bool) async {
        let token: UUID
        if reset {
            token = UUID()
            generation = token
            items = []
            nextOffset = 0
            total = 0
        } else {
            guard !isLoading else { return }
            token = generation
        }
        isLoading = true
        errorMessage = nil
        do {
            let page = try await driver.listPrincipals(prefix: query, offset: nextOffset, limit: 100)
            guard token == generation, !Task.isCancelled else { return }
            let existing = Set(items.map(\.id))
            items.append(contentsOf: page.items.filter { !existing.contains($0.id) })
            nextOffset = page.nextOffset
            total = page.total
            isLoading = false
        } catch {
            guard token == generation, !Task.isCancelled else { return }
            isLoading = false
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("files.principals.loadFailed")
        }
    }
}
