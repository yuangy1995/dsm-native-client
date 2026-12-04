import DsmCore
import DsmLocalization
import SwiftUI

/// 用户新建/编辑全屏子页面路由。
enum MobileNasUserEditorRoute: Hashable, Identifiable {
    case create
    case edit(username: String)

    var id: String {
        switch self {
        case .create: "create"
        case .edit(let username): "edit:\(username)"
        }
    }
}

/// 设备管理 — 用户管理页：按需搜索、状态与管理员徽章、行内启停开关、居中重置密码/删除确认弹窗，以及推入全屏分组表单新建/编辑用户。
struct MobileNasUsersView: View {
    let store: MobileNasAdminStore
    let onEditUser: (String) -> Void
    let onCreateUser: () -> Void

    @State private var selectedUser: NasAccount?
    @State private var passwordResetTarget: NasAccount?
    @State private var deleteTarget: NasAccount?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.usersLoading && store.accountDirectory == nil {
                MobileNasLoadingState(message: L10n.string("ios.nas.users.loading"))
            } else if let error = store.usersError, store.accountDirectory == nil {
                LSEmptyState(
                    systemImage: "person.2.slash",
                    title: L10n.string("ios.nas.users.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.nas.retry")) {
                        Task { await store.loadUsers(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else {
                let users = store.filteredUsers
                if users.isEmpty {
                    let isSearching = !store.userSearchQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    LSEmptyState(
                        systemImage: "person.2",
                        title: L10n.string(isSearching ? "ios.nas.users.search-empty.title" : "ios.nas.users.empty.title"),
                        message: L10n.string(isSearching ? "ios.nas.users.search-empty.message" : "ios.nas.users.empty.message")
                    ) {
                        if isSearching {
                            Button(L10n.string("ios.nas.filter.reset")) {
                                store.userSearchQuery = ""
                            }
                            .buttonStyle(LSSecondaryButtonStyle())
                            .frame(maxWidth: 180)
                        } else {
                            Button(L10n.string("ios.nas.users.create.title")) {
                                onCreateUser()
                            }
                            .buttonStyle(LSPrimaryButtonStyle())
                            .frame(maxWidth: 180)
                        }
                    }
                } else {
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 10) {
                            MobileNasSectionTitle(
                                title: L10n.string("ios.nas.users.section"),
                                trailing: L10n.string("ios.nas.count.items", users.count)
                            )
                            VStack(spacing: 0) {
                                ForEach(Array(users.enumerated()), id: \.element.id) { index, user in
                                    userRow(user)
                                    if index < users.count - 1 {
                                        Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 64)
                                    }
                                }
                            }
                            .lsCard()
                        }
                        .padding(LSMetrics.pagePadding)
                    }
                    .refreshable {
                        await store.loadUsers(silent: false)
                    }
                }
            }
        }
        .lsDialog(item: $selectedUser) { user in
            MobileNasUserActionDialog(
                user: user,
                isCurrentUser: store.isCurrentUser(user),
                onEdit: { onEditUser(user.name) },
                onResetPassword: { passwordResetTarget = user },
                onToggleEnabled: { enabled in
                    Task { await store.toggleUserEnabled(user, enabled: enabled) }
                },
                onDelete: { deleteTarget = user }
            )
        }
        .lsDialog(item: $passwordResetTarget) { user in
            MobileNasResetPasswordDialog(user: user) { newPassword, confirm in
                await store.resetPassword(for: user, newPassword: newPassword, confirmation: confirm)
            }
        }
        .lsDialog(item: $deleteTarget) { user in
            MobileNasDeleteUserDialog(user: user) {
                Task { await store.deleteUser(user) }
            }
        }
    }

    private func userRow(_ user: NasAccount) -> some View {
        let isCurrent = store.isCurrentUser(user)
        let isSystem = MobileNasMetricFormatter.isSystemAccount(user)
        let isAdmin = MobileNasMetricFormatter.isAdminAccount(user)
        let isBusy = store.busyUserNames.contains(user.name)
        let enabledBinding = Binding<Bool>(
            get: { !user.isExpired },
            set: { newValue in
                guard newValue != !user.isExpired else { return }
                Task { await store.toggleUserEnabled(user, enabled: newValue) }
            }
        )

        return HStack(spacing: 12) {
            Button {
                selectedUser = user
            } label: {
                HStack(spacing: 12) {
                    Image(systemName: isAdmin ? "person.badge.shield.checkmark.fill" : "person.crop.circle.fill")
                        .font(.system(size: 20, weight: .medium))
                        .foregroundStyle(user.isExpired ? .secondary : (isAdmin ? palette.accent : .primary))
                        .frame(width: 36, height: 36)
                        .background(
                            (user.isExpired ? palette.fill : palette.accent.opacity(0.10)),
                            in: Circle()
                        )

                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 6) {
                            Text(user.name)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            if isAdmin {
                                Text(L10n.string("ios.nas.users.badge.admin"))
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(palette.accent)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.accent.opacity(0.12), in: Capsule())
                            }
                            if isCurrent {
                                Text(L10n.string("ios.nas.users.badge.current"))
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(palette.success)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.success.opacity(0.12), in: Capsule())
                            } else if isSystem {
                                Text(L10n.string("ios.nas.users.badge.system"))
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(.secondary)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.fill, in: Capsule())
                            }
                            if user.isExpired {
                                Text(L10n.string("ios.nas.users.status.disabled"))
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(.secondary)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.fill, in: Capsule())
                            }
                        }

                        if let subtitle = userSubtitle(user) {
                            Text(subtitle)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                    Spacer(minLength: 6)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if isBusy {
                ProgressView().controlSize(.small)
            } else {
                Toggle(L10n.string("ios.nas.users.toggle.label"), isOn: enabledBinding)
                    .labelsHidden()
                    .tint(palette.accent)
                    .disabled(isCurrent || !user.canEdit)
                    .accessibilityIdentifier("nas.user.toggle.\(user.name)")
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
    }

    private func userSubtitle(_ user: NasAccount) -> String? {
        let parts = [user.description, user.email]
            .compactMap { $0?.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }
}

// MARK: - 居中用户操作卡片弹窗

private struct MobileNasUserActionDialog: View {
    let user: NasAccount
    let isCurrentUser: Bool
    let onEdit: () -> Void
    let onResetPassword: () -> Void
    let onToggleEnabled: (Bool) -> Void
    let onDelete: () -> Void

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let isAdmin = MobileNasMetricFormatter.isAdminAccount(user)
        let statusText = L10n.string(user.isExpired ? "ios.nas.users.status.disabled" : "ios.nas.users.status.enabled")
        let messageText: String = {
            if let email = user.email, !email.isEmpty {
                return "\(statusText) · \(email)"
            }
            return statusText
        }()

        LSDialogCard(
            systemImage: isAdmin ? "person.badge.shield.checkmark.fill" : "person.crop.circle.fill",
            title: user.name,
            message: messageText
        ) {
            EmptyView()
        } actions: {
            if user.canEdit {
                Button(L10n.string("ios.nas.users.action.edit")) {
                    dismiss()
                    onEdit()
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button(L10n.string("ios.nas.users.action.reset-password")) {
                    dismiss()
                    onResetPassword()
                }
                .buttonStyle(LSSecondaryButtonStyle())

                if !isCurrentUser {
                    Button(L10n.string(user.isExpired ? "ios.nas.users.action.enable" : "ios.nas.users.action.disable")) {
                        dismiss()
                        onToggleEnabled(user.isExpired)
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                }
            }

            if user.canDelete && !isCurrentUser {
                Button(L10n.string("ios.nas.users.action.delete"), role: .destructive) {
                    dismiss()
                    onDelete()
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
            }

            Button(L10n.string("ios.nas.close")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

// MARK: - 居中重置密码弹窗（使用 LSDialogTextField）

private struct MobileNasResetPasswordDialog: View {
    let user: NasAccount
    let onSubmit: (String, String) async -> Bool

    @State private var password = ""
    @State private var confirmation = ""
    @State private var isSubmitting = false
    @Environment(\.lsDialogDismiss) private var dismiss

    private var canSubmit: Bool {
        !password.isEmpty && password == confirmation && !isSubmitting
    }

    var body: some View {
        LSDialogCard(
            systemImage: "key.fill",
            title: L10n.string("ios.nas.users.reset-password.title"),
            message: L10n.string("ios.nas.users.reset-password.message", user.name)
        ) {
            VStack(spacing: 10) {
                LSDialogTextField(
                    placeholder: L10n.string("ios.nas.users.field.new-password"),
                    text: $password,
                    isSecure: true
                )
                LSDialogTextField(
                    placeholder: L10n.string("ios.nas.users.field.confirm-password"),
                    text: $confirmation,
                    isSecure: true
                )
                if !confirmation.isEmpty && password != confirmation {
                    Text(L10n.string("ios.nas.users.error.password-mismatch"))
                        .font(.caption)
                        .foregroundStyle(.red)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
        } actions: {
            Button(L10n.string("ios.nas.users.reset-password.confirm")) {
                Task {
                    isSubmitting = true
                    let ok = await onSubmit(password, confirmation)
                    isSubmitting = false
                    if ok { dismiss() }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(!canSubmit)

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

// MARK: - 居中删除用户确认弹窗

private struct MobileNasDeleteUserDialog: View {
    let user: NasAccount
    let onConfirm: () -> Void

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: "person.crop.circle.badge.xmark",
            tint: palette.danger,
            title: L10n.string("ios.nas.users.delete.confirm.title"),
            message: L10n.string("ios.nas.users.delete.confirm.message", user.name)
        ) {
            Button(L10n.string("ios.nas.users.action.delete"), role: .destructive) {
                dismiss()
                onConfirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

// MARK: - 全屏 Inset Grouped 新建 / 编辑用户表单（绝不使用半屏 Sheet，无重复页面标题头）

struct MobileNasUserEditorView: View {
    let store: MobileNasAdminStore
    let route: MobileNasUserEditorRoute

    @State private var username = ""
    @State private var description = ""
    @State private var email = ""
    @State private var isEnabled = true
    @State private var password = ""
    @State private var confirmPassword = ""
    @State private var selectedGroups: Set<String> = []
    @State private var didInitialize = false
    @State private var isSaving = false

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private var editingAccount: NasAccount? {
        guard case .edit(let name) = route else { return nil }
        return store.accountDirectory?.users.first { $0.name == name }
    }

    private var isCreate: Bool {
        if case .create = route { return true }
        return false
    }

    private var isEditingCurrentUser: Bool {
        guard let account = editingAccount else { return false }
        return store.isCurrentUser(account)
    }

    private var canSave: Bool {
        guard !isSaving else { return false }
        let trimmedName = username.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedName.isEmpty else { return false }
        if isCreate {
            return !password.isEmpty && password == confirmPassword
        }
        if !password.isEmpty {
            return password == confirmPassword
        }
        return true
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                LSFormSection(title: L10n.string("ios.nas.users.form.section.basic")) {
                    if isCreate {
                        LSTextFieldRow(
                            systemImage: "person",
                            label: L10n.string("ios.nas.users.field.username"),
                            text: $username,
                            placeholder: L10n.string("ios.nas.users.field.username.placeholder"),
                            kind: .username,
                            identifier: "nas.user.form.username"
                        )
                    } else {
                        LSValueRow(
                            systemImage: "person",
                            label: L10n.string("ios.nas.users.field.username"),
                            value: username,
                            showsChevron: false
                        )
                    }
                    LSTextFieldRow(
                        systemImage: "text.alignleft",
                        label: L10n.string("ios.nas.users.field.description"),
                        text: $description,
                        placeholder: L10n.string("ios.nas.users.field.description.placeholder"),
                        identifier: "nas.user.form.description"
                    )
                    LSTextFieldRow(
                        systemImage: "envelope",
                        label: L10n.string("ios.nas.users.field.email"),
                        text: $email,
                        placeholder: L10n.string("ios.nas.users.field.email.placeholder"),
                        identifier: "nas.user.form.email"
                    )
                }

                LSFormSection(
                    title: L10n.string("ios.nas.users.form.section.security"),
                    footer: isCreate ? nil : L10n.string("ios.nas.users.form.password-optional")
                ) {
                    LSTextFieldRow(
                        systemImage: "lock",
                        label: L10n.string(isCreate ? "ios.nas.users.field.password" : "ios.nas.users.field.new-password"),
                        text: $password,
                        placeholder: L10n.string("ios.nas.users.field.password.placeholder"),
                        kind: .secure,
                        identifier: "nas.user.form.password"
                    )
                    LSTextFieldRow(
                        systemImage: "checkmark.shield",
                        label: L10n.string("ios.nas.users.field.confirm-password"),
                        text: $confirmPassword,
                        placeholder: L10n.string("ios.nas.users.field.confirm-password.placeholder"),
                        kind: .secure,
                        identifier: "nas.user.form.confirm-password"
                    )
                    if !isEditingCurrentUser {
                        LSToggleRow(
                            systemImage: "checkmark.circle",
                            label: L10n.string("ios.nas.users.field.enabled"),
                            isOn: $isEnabled,
                            identifier: "nas.user.form.enabled"
                        )
                    }
                }

                if !store.availableGroups.isEmpty && !isEditingCurrentUser {
                    LSFormSection(title: L10n.string("ios.nas.users.form.section.groups")) {
                        ForEach(store.availableGroups) { group in
                            let selected = selectedGroups.contains(group.name)
                            Button {
                                if selected {
                                    selectedGroups.remove(group.name)
                                } else {
                                    selectedGroups.insert(group.name)
                                }
                            } label: {
                                HStack(spacing: 12) {
                                    Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                                        .font(.system(size: 18, weight: .medium))
                                        .foregroundStyle(selected ? palette.accent : .secondary)
                                        .frame(width: 24)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(group.name)
                                            .foregroundStyle(.primary)
                                        if let desc = group.description, !desc.isEmpty {
                                            Text(desc)
                                                .font(.caption)
                                                .foregroundStyle(.secondary)
                                                .lineLimit(1)
                                        }
                                    }
                                    Spacer()
                                }
                                .padding(.horizontal, 16)
                                .frame(minHeight: LSMetrics.rowHeight)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string(isCreate ? "ios.nas.users.create.title" : "ios.nas.users.edit.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .confirmationAction) {
                Button(L10n.string("ios.nas.save")) {
                    Task { await submit() }
                }
                .fontWeight(.semibold)
                .disabled(!canSave)
                .accessibilityIdentifier("nas.user.form.save")
            }
        }
        .onAppear {
            guard !didInitialize else { return }
            didInitialize = true
            if let account = editingAccount {
                username = account.name
                description = account.description ?? ""
                email = account.email ?? ""
                isEnabled = !account.isExpired
                selectedGroups = Set(account.groups ?? [])
            } else if store.availableGroups.contains(where: { $0.name.lowercased() == "users" }) {
                selectedGroups = ["users"]
            }
        }
    }

    private func submit() async {
        guard canSave else { return }
        isSaving = true
        let groupsParameter: [String]? = {
            if isEditingCurrentUser { return editingAccount?.groups }
            if !store.availableGroups.isEmpty { return Array(selectedGroups).sorted() }
            return editingAccount?.groups
        }()
        let draft = NasAccountDraft(
            originalName: editingAccount?.name,
            name: username.trimmingCharacters(in: .whitespacesAndNewlines),
            description: description.trimmingCharacters(in: .whitespacesAndNewlines),
            email: email.trimmingCharacters(in: .whitespacesAndNewlines),
            isExpired: !isEnabled,
            groups: groupsParameter,
            password: password,
            passwordConfirmation: confirmPassword
        )
        let saved = await store.saveUser(draft)
        isSaving = false
        if saved {
            dismiss()
        }
    }
}
