import AVKit
import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

// MARK: - 发起新会话 / 私人群聊（全屏 Inset Grouped 表单）

struct MobileChatNewConversationView: View {
    enum Mode: Hashable { case direct, group }

    let context: MobileWorkspaceContext
    let model: MobileChatModel

    @State private var mode: Mode = .direct
    @State private var groupTitle = ""
    @State private var query = ""
    @State private var selectedUserIDs: Set<String> = []
    @Environment(\.lsPalette) private var palette
    @Environment(\.dismiss) private var dismiss

    private var creator: MobileChatConversationCreator? { model.conversationCreator }

    private var filteredUsers: [ChatUser] {
        let users = creator?.users ?? []
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return users }
        return users.filter { $0.displayName.localizedStandardContains(trimmed) }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                if let creator {
                    if creator.canCreateDirect && creator.canCreateGroup {
                        Picker(L10n.string("ios.chat.new.mode"), selection: $mode) {
                            Text(L10n.string("ios.chat.new.direct")).tag(Mode.direct)
                            Text(L10n.string("ios.chat.new.group")).tag(Mode.group)
                        }
                        .pickerStyle(.segmented)
                        .onChange(of: mode) { _, _ in selectedUserIDs.removeAll() }
                    }

                    if mode == .group && creator.canCreateGroup {
                        LSFormSection(title: L10n.string("ios.chat.new.group-section")) {
                            LSTextFieldRow(
                                systemImage: "person.2",
                                label: L10n.string("ios.chat.new.group-name"),
                                text: $groupTitle,
                                placeholder: L10n.string("ios.chat.new.group-name-placeholder")
                            )
                        }
                    }

                    LSFormSection(title: L10n.string("ios.chat.new.members-section")) {
                        LSTextFieldRow(
                            systemImage: "magnifyingglass",
                            label: L10n.string("ios.chat.new.search-users"),
                            text: $query,
                            placeholder: L10n.string("ios.chat.new.search-users-placeholder")
                        )
                        if creator.pageState == .loading {
                            ProgressView()
                                .frame(maxWidth: .infinity, minHeight: 56)
                        } else if creator.pageState == .error {
                            Button(L10n.string("ios.chat.action.retry")) {
                                Task { await creator.loadUsers() }
                            }
                            .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                        } else if filteredUsers.isEmpty {
                            Text(L10n.string("ios.chat.new.no-users"))
                                .font(.subheadline)
                                .foregroundStyle(.secondary)
                                .frame(maxWidth: .infinity, minHeight: 56)
                        } else {
                            ForEach(filteredUsers) { user in
                                let selected = selectedUserIDs.contains(user.id)
                                Button {
                                    if mode == .direct {
                                        selectedUserIDs = [user.id]
                                    } else if selected {
                                        selectedUserIDs.remove(user.id)
                                    } else {
                                        selectedUserIDs.insert(user.id)
                                    }
                                } label: {
                                    HStack(spacing: 12) {
                                        Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                                            .foregroundStyle(selected ? palette.accent : .secondary)
                                        Text(user.displayName)
                                            .foregroundStyle(.primary)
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

                    Button {
                        Task { await submit(creator: creator) }
                    } label: {
                        if creator.isSubmitting {
                            ProgressView().tint(.white)
                        } else {
                            Text(L10n.string(mode == .direct ? "ios.chat.new.start-direct" : "ios.chat.new.create-group"))
                        }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .disabled(!canSubmit(creator: creator))
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.new.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task {
            if let creator {
                if !creator.canCreateDirect && creator.canCreateGroup { mode = .group }
                await creator.loadUsers()
            }
        }
    }

    private func canSubmit(creator: MobileChatConversationCreator) -> Bool {
        guard !creator.isSubmitting else { return false }
        if mode == .direct {
            return creator.canCreateDirect && selectedUserIDs.count == 1
        }
        return creator.canCreateGroup
            && !groupTitle.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && !selectedUserIDs.isEmpty
    }

    private func submit(creator: MobileChatConversationCreator) async {
        guard let profileID = model.activeProfileID else { return }
        let generation = creator.repositoryGeneration
        let outcome: ChatConversationCreateOutcome?
        if mode == .direct, let userID = selectedUserIDs.first {
            outcome = await creator.openDirectConversation(userID: userID)
        } else {
            outcome = await creator.createGroup(title: groupTitle, memberIDs: Array(selectedUserIDs))
        }
        if let conversation = outcome?.confirmedConversation {
            _ = await model.acceptCreatedConversation(
                conversation,
                sourceProfileID: profileID,
                sourceCreator: creator,
                sourceGeneration: generation
            )
            context.toasts.show(L10n.string("ios.chat.new.created"), kind: .success)
            dismiss()
        } else {
            context.toasts.show(L10n.string("chat.conversation.unconfirmed"), kind: .error)
        }
    }
}

// MARK: - 线程讨论子页

struct MobileChatThreadView: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String
    let messageID: String

    @State private var replyDraft = ""
    @Environment(\.lsPalette) private var palette

    private var interaction: MobileChatInteractionModel? { model.interaction }

    var body: some View {
        VStack(spacing: 0) {
            if let interaction {
                if interaction.isLoadingThread && interaction.root == nil {
                    ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if interaction.missingMessage {
                    LSEmptyState(
                        systemImage: "bubble.left.and.exclamationmark.bubble.right",
                        title: L10n.string("ios.chat.thread.missing.title"),
                        message: L10n.string("ios.chat.thread.missing.message")
                    )
                } else if interaction.threadError && interaction.root == nil {
                    LSEmptyState(
                        systemImage: "wifi.exclamationmark",
                        title: L10n.string("ios.chat.thread.error.title")
                    ) {
                        Button(L10n.string("ios.chat.action.retry")) {
                            Task { await openMessage() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 200)
                    }
                } else {
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 12) {
                            if let root = interaction.root {
                                threadRootCard(root)
                            }
                            if interaction.replies.hasMoreBefore {
                                Button(L10n.string("ios.chat.messages.load-more")) {
                                    Task { await interaction.loadReplies(more: true) }
                                }
                                .font(.footnote.weight(.medium))
                                .foregroundStyle(palette.accent)
                                .frame(maxWidth: .infinity)
                            }
                            let latestID = interaction.replies.messages.last?.id
                            ForEach(interaction.replies.messages) { reply in
                                threadReplyRow(reply, isLatest: reply.id == latestID)
                            }
                        }
                        .padding(LSMetrics.pagePadding)
                    }
                    replyComposerBar(interaction: interaction)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.thread.title"))
        .navigationBarTitleDisplayMode(.inline)
        .task(id: "\(conversationID):\(messageID)") {
            await openMessage()
        }
        .onDisappear {
            model.interaction?.closeDiscussion()
        }
    }

    private func openMessage() async {
        let cached = model.state.messagesByConversation[conversationID]?.messages.first { $0.id == messageID }
            ?? model.interaction?.searchMessages.first { $0.id == messageID && $0.conversationID == conversationID }
        if let cached {
            await model.interaction?.open(cached)
        } else {
            let stub = ChatMessage(id: messageID, conversationID: conversationID, senderID: "", sentAt: Date())
            await model.interaction?.open(stub)
        }
    }

    private func threadRootCard(_ root: ChatMessage) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(root.senderDisplayName ?? "")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.secondary)
                Spacer()
                Text(MobileChatFormatters.fullTimestamp(root.sentAt))
                    .font(.caption2)
                    .foregroundStyle(.secondary)
            }
            if let text = root.text, !text.isEmpty {
                Text(MobileChatEmojiShortcodes.renderShortcodes(text))
                    .font(.body)
                    .textSelection(.enabled)
            }
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .lsCard()
    }

    private func threadReplyRow(_ reply: ChatMessage, isLatest: Bool) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text(reply.senderDisplayName ?? "")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.secondary)
                Spacer()
                Text(MobileChatFormatters.timestamp(reply.sentAt))
                    .font(.caption2)
                    .foregroundStyle(.secondary)
            }
            if let text = reply.text, !text.isEmpty {
                Text(MobileChatEmojiShortcodes.renderShortcodes(text))
                    .font(.subheadline)
                    .textSelection(.enabled)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .lsCard(radius: 12)
        .overlay(alignment: .bottom) {
            if isLatest {
                MobileChatReadVisibility(identity: "thread:\(reply.id)") { visible in
                    model.interaction?.synchronizeVisibleReply(reply.id, isVisible: visible)
                }
                .frame(width: 4, height: 4)
            }
        }
    }

    private func replyComposerBar(interaction: MobileChatInteractionModel) -> some View {
        HStack(spacing: 10) {
            TextField(L10n.string("ios.chat.thread.placeholder"), text: $replyDraft, axis: .vertical)
                .lineLimit(1...4)
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous).strokeBorder(palette.stroke, lineWidth: 1))
            Button {
                let text = replyDraft
                Task {
                    if await interaction.sendReply(text) {
                        replyDraft = ""
                    } else if let key = interaction.mutationErrorKey {
                        context.toasts.show(L10n.string(key), kind: .error)
                    }
                }
            } label: {
                Image(systemName: "arrow.up")
                    .font(.system(size: 16, weight: .bold))
                    .foregroundStyle(.white)
                    .frame(width: 36, height: 36)
                    .background(interaction.canSendReply(replyDraft) ? palette.accent : palette.accent.opacity(0.4), in: Circle())
            }
            .buttonStyle(.plain)
            .disabled(!interaction.canSendReply(replyDraft))
            .accessibilityLabel(L10n.string("ios.chat.input.send"))
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .background(palette.surface)
        .overlay(alignment: .top) { Rectangle().fill(palette.separator).frame(height: 1) }
    }
}

// MARK: - 消息搜索全屏子页

struct MobileChatSearchView: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String?

    @State private var query = ""
    @Environment(\.lsPalette) private var palette

    private var interaction: MobileChatInteractionModel? { model.interaction }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField(L10n.string("ios.chat.search.placeholder"), text: $query)
                    .submitLabel(.search)
                    .onSubmit {
                        Task { await interaction?.search(query, conversationID: conversationID) }
                    }
                if !query.isEmpty {
                    Button { query = "" } label: {
                        Image(systemName: "xmark.circle.fill").foregroundStyle(.tertiary)
                    }
                    .buttonStyle(.plain)
                }
                Button(L10n.string("ios.chat.search.submit")) {
                    Task { await interaction?.search(query, conversationID: conversationID) }
                }
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(palette.accent)
                .buttonStyle(.plain)
            }
            .padding(.horizontal, 12)
            .frame(height: 42)
            .lsCard(radius: 12)
            .padding(LSMetrics.pagePadding)

            if let interaction {
                if interaction.isSearching && interaction.searchMessages.isEmpty {
                    ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if interaction.searchError && interaction.searchMessages.isEmpty {
                    LSEmptyState(
                        systemImage: "exclamationmark.magnifyingglass",
                        title: L10n.string("ios.chat.search.error")
                    )
                } else if interaction.hasSearched && interaction.searchMessages.isEmpty {
                    LSEmptyState(
                        systemImage: "magnifyingglass",
                        title: L10n.string("ios.chat.search.empty")
                    )
                } else {
                    ScrollView {
                        LazyVStack(spacing: 10) {
                            ForEach(interaction.searchMessages) { message in
                                NavigationLink(value: MobileChatRoute.thread(
                                    conversationID: message.conversationID,
                                    messageID: message.id
                                )) {
                                    VStack(alignment: .leading, spacing: 6) {
                                        HStack {
                                            Text(message.senderDisplayName ?? "")
                                                .font(.caption.weight(.semibold))
                                                .foregroundStyle(.secondary)
                                            Spacer()
                                            Text(MobileChatFormatters.fullTimestamp(message.sentAt))
                                                .font(.caption2)
                                                .foregroundStyle(.secondary)
                                        }
                                        Text(message.text.map(MobileChatEmojiShortcodes.renderShortcodes) ?? L10n.string("chat.preview.attachment"))
                                            .font(.subheadline)
                                            .foregroundStyle(.primary)
                                            .lineLimit(3)
                                            .multilineTextAlignment(.leading)
                                    }
                                    .padding(14)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                    .lsCard()
                                }
                                .buttonStyle(.plain)
                            }
                            if interaction.searchCursor != nil {
                                Button(L10n.string("ios.chat.search.load-more")) {
                                    Task { await interaction.search(query, conversationID: conversationID, more: true) }
                                }
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(palette.accent)
                                .padding(.vertical, 8)
                            }
                        }
                        .padding(.horizontal, LSMetrics.pagePadding)
                        .padding(.bottom, 16)
                    }
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.search.title"))
        .navigationBarTitleDisplayMode(.inline)
    }
}

// MARK: - 会话详情与管理（成员、公告、提醒、定时消息、通知开关、关闭会话）

struct MobileChatDetailsView: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String

    @State private var confirmClose = false
    @Environment(\.lsPalette) private var palette
    @Environment(\.dismiss) private var dismiss

    private var conversation: ChatConversation? {
        model.state.conversations.first { $0.id == conversationID }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                if let conversation {
                    if model.canViewMembers(for: conversation) {
                        membersSection
                    }
                    if model.canViewAnnouncements(for: conversation) {
                        announcementsSection
                    }
                    if model.timedActions?.canManageReminders == true && !conversation.isEncrypted {
                        remindersSection
                    }
                    if model.timedActions?.canManageSchedules == true && !conversation.isEncrypted {
                        schedulesSection
                    }
                    notificationsSection
                    if model.management?.canClose(conversation) == true {
                        Button(L10n.string("ios.chat.close.action"), role: .destructive) {
                            confirmClose = true
                        }
                        .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.details.title"))
        .navigationBarTitleDisplayMode(.inline)
        .lsDialog(isPresented: $confirmClose) {
            LSDialogCard(
                systemImage: "xmark.bin",
                tint: palette.danger,
                title: L10n.string("ios.chat.close.confirm.title"),
                message: L10n.string("ios.chat.close.confirm.message", conversation?.title ?? "")
            ) {
                Button(L10n.string("ios.chat.close.confirm.action"), role: .destructive) {
                    confirmClose = false
                    guard let conversation else { return }
                    Task {
                        await model.management?.close([conversation])
                        if model.management?.closeResults[conversation.id] == .closed {
                            context.toasts.show(L10n.string("ios.chat.close.success"), kind: .success)
                            dismiss()
                        } else if let key = model.management?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.chat.action.cancel")) { confirmClose = false }
                    .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .task(id: conversationID) {
            if let conversation {
                if model.canViewMembers(for: conversation) {
                    await model.loadConversationMembers()
                }
                if model.canViewAnnouncements(for: conversation) {
                    await model.loadConversationAnnouncements()
                }
                if model.timedActions?.canManageReminders == true && !conversation.isEncrypted {
                    await model.timedActions?.loadReminders(in: conversationID)
                }
                if model.timedActions?.canManageSchedules == true && !conversation.isEncrypted {
                    await model.timedActions?.loadSchedules(in: conversationID)
                }
            }
        }
    }

    private var membersSection: some View {
        let members = model.state.membersByConversation[conversationID] ?? []
        return LSFormSection(title: L10n.string("ios.chat.details.members")) {
            if model.state.memberPageState == .loading && members.isEmpty {
                ProgressView().frame(maxWidth: .infinity, minHeight: 50)
            } else if members.isEmpty {
                Text(L10n.string("ios.chat.details.members-empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 50)
            } else {
                ForEach(members) { member in
                    LSValueRow(systemImage: "person", label: member.displayName, showsChevron: false)
                }
            }
        }
    }

    private var announcementsSection: some View {
        let items = model.state.announcementsByConversation[conversationID] ?? []
        return LSFormSection(title: L10n.string("chat.pinned.title")) {
            if model.state.announcementPageState == .loading && items.isEmpty {
                ProgressView().frame(maxWidth: .infinity, minHeight: 50)
            } else if items.isEmpty {
                Text(L10n.string("chat.pinned.empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 50)
            } else {
                ForEach(items) { message in
                    HStack(spacing: 10) {
                        VStack(alignment: .leading, spacing: 3) {
                            Text(message.text.map(MobileChatEmojiShortcodes.renderShortcodes) ?? L10n.string("chat.preview.attachment"))
                                .font(.subheadline)
                                .lineLimit(2)
                            Text(MobileChatFormatters.fullTimestamp(message.sentAt))
                                .font(.caption2)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if model.management?.canPin(message) == true {
                            Button(L10n.string("ios.chat.action.unpin")) {
                                Task {
                                    let ok = await model.management?.setPinned(message, isPinned: false) == true
                                    if ok {
                                        context.toasts.show(L10n.string("ios.chat.announcement.unpinned"), kind: .success)
                                    } else if let key = model.management?.errorKey {
                                        context.toasts.show(L10n.string(key), kind: .error)
                                    }
                                }
                            }
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(palette.danger)
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                }
            }
        }
    }

    private var remindersSection: some View {
        let items = model.timedActions?.reminders ?? []
        return LSFormSection(title: L10n.string("ios.chat.details.reminders")) {
            if items.isEmpty {
                Text(L10n.string("ios.chat.details.reminders-empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 50)
            } else {
                ForEach(items) { reminder in
                    HStack {
                        Label(MobileChatFormatters.fullTimestamp(reminder.remindAt), systemImage: "bell")
                            .font(.subheadline)
                        Spacer()
                        Button(L10n.string("ios.chat.action.delete"), role: .destructive) {
                            Task {
                                let ok = await model.timedActions?.deleteReminder(reminder, in: conversationID) == true
                                if ok {
                                    context.toasts.show(L10n.string("ios.chat.reminder.deleted"), kind: .success)
                                } else if let key = model.timedActions?.errorKey {
                                    context.toasts.show(L10n.string(key), kind: .error)
                                }
                            }
                        }
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .buttonStyle(.plain)
                    }
                    .padding(.horizontal, 16)
                    .frame(minHeight: LSMetrics.rowHeight)
                }
            }
        }
    }

    private var schedulesSection: some View {
        let items = model.timedActions?.schedules ?? []
        return LSFormSection(title: L10n.string("ios.chat.details.schedules")) {
            if items.isEmpty {
                Text(L10n.string("ios.chat.details.schedules-empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 50)
            } else {
                ForEach(items) { item in
                    HStack(spacing: 10) {
                        VStack(alignment: .leading, spacing: 3) {
                            Text(item.text).font(.subheadline).lineLimit(2)
                            Text(MobileChatFormatters.fullTimestamp(item.sendAt))
                                .font(.caption2)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button(L10n.string("ios.chat.action.cancel"), role: .destructive) {
                            Task {
                                let ok = await model.timedActions?.deleteSchedule(item) == true
                                if ok {
                                    context.toasts.show(L10n.string("ios.chat.schedule.deleted"), kind: .success)
                                } else if let key = model.timedActions?.errorKey {
                                    context.toasts.show(L10n.string(key), kind: .error)
                                }
                            }
                        }
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .buttonStyle(.plain)
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                }
            }
        }
    }

    private var notificationsSection: some View {
        let binding = Binding<Bool>(
            get: { model.notifications.enabled },
            set: { value in
                Task {
                    await model.notifications.setEnabled(value)
                    if let key = model.notifications.errorKey {
                        context.toasts.show(L10n.string(key), kind: .error)
                    }
                }
            }
        )
        return LSFormSection(title: L10n.string("ios.chat.details.notifications")) {
            LSToggleRow(
                systemImage: "bell.badge",
                label: L10n.string("ios.chat.details.notifications-toggle"),
                isOn: binding
            )
        }
    }
}

// MARK: - 发起投票表单（全屏 Inset Grouped）

struct MobileChatCreatePollView: View {
    private struct DraftOption: Identifiable {
        let id = UUID()
        var text = ""
    }

    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String

    @State private var question = ""
    @State private var options: [DraftOption] = [DraftOption(), DraftOption()]
    @State private var allowsMultiple = false
    @State private var isAnonymous = false
    @Environment(\.lsPalette) private var palette
    @Environment(\.dismiss) private var dismiss

    private var conversation: ChatConversation? {
        model.state.conversations.first { $0.id == conversationID }
    }

    private var canSubmit: Bool {
        let validOptions = options.map { $0.text.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        return !question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && validOptions.count >= 2
            && Set(validOptions).count == validOptions.count
            && model.polls?.isMutating != true
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("ios.chat.poll.question-section")) {
                    LSTextFieldRow(
                        systemImage: "questionmark.circle",
                        label: L10n.string("ios.chat.poll.question"),
                        text: $question,
                        placeholder: L10n.string("ios.chat.poll.question-placeholder")
                    )
                }

                LSFormSection(title: L10n.string("ios.chat.poll.options-section")) {
                    ForEach(Array(options.enumerated()), id: \.element.id) { index, option in
                        let optionBinding = Binding<String>(
                            get: { options.first(where: { $0.id == option.id })?.text ?? "" },
                            set: { value in
                                if let idx = options.firstIndex(where: { $0.id == option.id }) {
                                    options[idx].text = value
                                }
                            }
                        )
                        HStack {
                            LSTextFieldRow(
                                systemImage: "list.bullet",
                                label: L10n.string("ios.chat.poll.option-label", (index + 1).formatted()),
                                text: optionBinding,
                                placeholder: L10n.string("ios.chat.poll.option-placeholder")
                            )
                            if options.count > 2 {
                                Button {
                                    options.removeAll { $0.id == option.id }
                                } label: {
                                    Image(systemName: "minus.circle.fill")
                                        .foregroundStyle(palette.danger)
                                        .padding(.trailing, 12)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                    if options.count < 10 {
                        Button {
                            options.append(DraftOption())
                        } label: {
                            Label(L10n.string("ios.chat.poll.add-option"), systemImage: "plus.circle")
                                .font(.subheadline.weight(.medium))
                                .foregroundStyle(palette.accent)
                                .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                        }
                        .buttonStyle(.plain)
                    }
                }

                LSFormSection(title: L10n.string("ios.chat.poll.settings-section")) {
                    LSToggleRow(systemImage: "checklist", label: L10n.string("ios.chat.poll.multiple"), isOn: $allowsMultiple)
                    LSToggleRow(systemImage: "eye.slash", label: L10n.string("ios.chat.poll.anonymous"), isOn: $isAnonymous)
                }

                Button(L10n.string("ios.chat.poll.create-action")) {
                    guard let conversation else { return }
                    Task {
                        let cleaned = options.map { $0.text.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
                        let ok = await model.polls?.create(
                            in: conversation,
                            question: question,
                            options: cleaned,
                            multiple: allowsMultiple,
                            anonymous: isAnonymous
                        ) == true
                        if ok {
                            context.toasts.show(L10n.string("ios.chat.poll.created"), kind: .success)
                            dismiss()
                        } else if let key = model.polls?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!canSubmit)
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.poll.create-title"))
        .navigationBarTitleDisplayMode(.inline)
    }
}

// MARK: - 定时消息表单（全屏 Inset Grouped）

struct MobileChatCreateScheduleView: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String

    @State private var text = ""
    @State private var sendAt = Date().addingTimeInterval(3_600)
    @Environment(\.dismiss) private var dismiss

    private var conversation: ChatConversation? {
        model.state.conversations.first { $0.id == conversationID }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("ios.chat.schedule.content-section")) {
                    LSTextFieldRow(
                        systemImage: "text.bubble",
                        label: L10n.string("ios.chat.schedule.message-label"),
                        text: $text,
                        placeholder: L10n.string("ios.chat.schedule.message-placeholder")
                    )
                    HStack {
                        Label(L10n.string("ios.chat.schedule.time-label"), systemImage: "clock")
                            .font(.subheadline)
                        Spacer()
                        DatePicker(
                            L10n.string("ios.chat.schedule.time-label"),
                            selection: $sendAt,
                            in: Date().addingTimeInterval(60)...,
                            displayedComponents: [.date, .hourAndMinute]
                        )
                        .labelsHidden()
                    }
                    .padding(.horizontal, 16)
                    .frame(minHeight: LSMetrics.rowHeight)
                }

                Button(L10n.string("ios.chat.schedule.create-action")) {
                    guard let conversation else { return }
                    Task {
                        let ok = await model.timedActions?.createSchedule(in: conversation, text: text, at: sendAt) == true
                        if ok {
                            context.toasts.show(L10n.string("ios.chat.schedule.created"), kind: .success)
                            dismiss()
                        } else if let key = model.timedActions?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || model.timedActions?.isBusy == true)
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.chat.schedule.create-title"))
        .navigationBarTitleDisplayMode(.inline)
    }
}

// MARK: - 居中转发目标选择弹窗（lsDialog）

struct MobileChatForwardDialog: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let message: ChatMessage
    let onDismiss: () -> Void

    @State private var selectedConversations: Set<String> = []
    @State private var selectedContacts: Set<String> = []
    @Environment(\.lsPalette) private var palette

    private var forwarding: MobileChatForwardModel? { model.forwarding }

    var body: some View {
        LSDialogCard(
            systemImage: "arrowshape.turn.up.right",
            title: L10n.string("ios.chat.forward.title")
        ) {
            if let forwarding {
                Group {
                    switch forwarding.targetState {
                    case .loading:
                        ProgressView().frame(height: 140)
                    case .error:
                        Text(L10n.string("ios.chat.forward.load-failed"))
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    case .empty:
                        Text(L10n.string("ios.chat.forward.empty"))
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    case .content:
                        ScrollView {
                            VStack(spacing: 4) {
                                ForEach(forwarding.conversations) { conv in
                                    selectableRow(title: conv.title, selected: selectedConversations.contains(conv.id)) {
                                        if selectedConversations.contains(conv.id) { selectedConversations.remove(conv.id) }
                                        else { selectedConversations.insert(conv.id) }
                                    }
                                }
                                ForEach(forwarding.contacts) { user in
                                    selectableRow(title: user.displayName, selected: selectedContacts.contains(user.id)) {
                                        if selectedContacts.contains(user.id) { selectedContacts.remove(user.id) }
                                        else { selectedContacts.insert(user.id) }
                                    }
                                }
                            }
                        }
                        .frame(maxHeight: 240)
                    }
                }
            }
        } actions: {
            Button(L10n.string("ios.chat.forward.confirm")) {
                guard let forwarding,
                      let batchID = forwarding.createBatch(
                        messages: [message],
                        conversationIDs: selectedConversations,
                        contactIDs: selectedContacts
                      ) else { return }
                onDismiss()
                Task {
                    await forwarding.run(batchID, continuePlanned: true)
                    if let key = forwarding.errorKey {
                        context.toasts.show(L10n.string(key), kind: .error)
                    } else {
                        context.toasts.show(L10n.string("ios.chat.forward.success"), kind: .success)
                    }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(selectedConversations.isEmpty && selectedContacts.isEmpty)

            Button(L10n.string("ios.chat.action.cancel"), action: onDismiss)
                .buttonStyle(LSSecondaryButtonStyle())
        }
        .task {
            await forwarding?.loadTargets(sourceConversationID: message.conversationID)
        }
    }

    private func selectableRow(title: String, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                    .foregroundStyle(selected ? palette.accent : .secondary)
                Text(title).font(.subheadline).foregroundStyle(.primary).lineLimit(1)
                Spacer()
            }
            .padding(.horizontal, 10)
            .frame(minHeight: 40)
            .background(selected ? palette.accent.opacity(0.08) : palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        }
        .buttonStyle(.plain)
    }
}

// MARK: - 全屏多附件滑动媒体查看器（分页画廊 / 缩放平移 / 视频播放 / 附件导出）

struct MobileChatMediaItem: Identifiable, Hashable, Sendable {
    var id: String { "\(messageID):\(attachment.id)" }
    let messageID: String
    let conversationID: String
    let attachment: ChatAttachment
}

struct MobileChatMediaGallerySession: Identifiable {
    let id = UUID()
    let items: [MobileChatMediaItem]
    let initialIndex: Int
}

struct MobileChatMediaViewer: View {
    private enum Mode {
        case gallery(items: [MobileChatMediaItem], model: MobileChatModel)
        case single(presentation: MobileChatRemoteAttachmentPresentation)
    }

    private let mode: Mode
    private let onClose: () -> Void

    @State private var currentIndex: Int
    @State private var showsChrome = true
    @State private var downloadedFiles: [String: (fileURL: URL, directoryURL: URL)] = [:]

    init(
        items: [MobileChatMediaItem],
        initialIndex: Int,
        model: MobileChatModel,
        onClose: @escaping () -> Void
    ) {
        self.mode = .gallery(items: items, model: model)
        self.onClose = onClose
        let clamped = items.isEmpty ? 0 : min(max(initialIndex, 0), items.count - 1)
        _currentIndex = State(initialValue: clamped)
    }

    init(
        presentation: MobileChatRemoteAttachmentPresentation,
        onClose: @escaping () -> Void
    ) {
        self.mode = .single(presentation: presentation)
        self.onClose = onClose
        _currentIndex = State(initialValue: 0)
    }

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()

            switch mode {
            case .gallery(let items, let model):
                galleryBody(items: items, model: model)
            case .single(let presentation):
                singleBody(presentation: presentation)
            }
        }
        .statusBarHidden(!showsChrome)
        .onDisappear {
            if case .gallery(_, let model) = mode {
                for entry in downloadedFiles.values {
                    model.cleanupMediaGalleryDirectory(entry.directoryURL)
                }
                downloadedFiles.removeAll()
            }
        }
    }

    @ViewBuilder
    private func galleryBody(items: [MobileChatMediaItem], model: MobileChatModel) -> some View {
        let safeIndex = items.isEmpty ? 0 : min(max(currentIndex, 0), items.count - 1)
        let currentItem = items.isEmpty ? nil : items[safeIndex]

        if items.isEmpty {
            unavailablePlaceholder
        } else {
            TabView(selection: $currentIndex) {
                ForEach(Array(items.enumerated()), id: \.element.id) { index, item in
                    MobileChatMediaGalleryPage(
                        item: item,
                        isCurrent: index == currentIndex,
                        model: model,
                        cachedFileURL: downloadedFiles[item.id]?.fileURL,
                        onFileDownloaded: { fileURL, directoryURL in
                            downloadedFiles[item.id] = (fileURL, directoryURL)
                        },
                        onToggleChrome: toggleChrome
                    )
                    .tag(index)
                }
            }
            .tabViewStyle(.page(indexDisplayMode: .never))
            .ignoresSafeArea()
        }

        if showsChrome {
            VStack(spacing: 0) {
                topChromeBar(
                    title: currentItem?.attachment.fileName ?? "",
                    subtitle: items.count > 1 ? L10n.string("ios.chat.media.index", safeIndex + 1, items.count) : nil,
                    shareURL: currentItem.flatMap { downloadedFiles[$0.id]?.fileURL }
                )
                Spacer()
            }
            .transition(.opacity)
        }
    }

    @ViewBuilder
    private func singleBody(presentation: MobileChatRemoteAttachmentPresentation) -> some View {
        let kind = MobileChatAttachmentSelection.kind(contentType: nil, fileName: presentation.title)
        Group {
            switch kind {
            case .image:
                if let image = UIImage(contentsOfFile: presentation.localURL.path) {
                    MobileChatZoomableImage(
                        image: image,
                        isCurrent: true,
                        onToggleChrome: toggleChrome
                    )
                } else {
                    unavailablePlaceholder
                }
            case .video:
                MobileChatLocalVideoPage(
                    url: presentation.localURL,
                    isCurrent: true,
                    onToggleChrome: toggleChrome
                )
            case .file, .voice:
                VStack(spacing: 16) {
                    Image(systemName: "doc.fill")
                        .font(.system(size: 52))
                        .foregroundStyle(.white.opacity(0.85))
                    Text(presentation.title)
                        .font(.headline)
                        .foregroundStyle(.white)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 24)
                    ShareLink(item: presentation.localURL) {
                        Label(L10n.string("ios.chat.attachment.save"), systemImage: "square.and.arrow.up")
                            .font(.body.weight(.semibold))
                            .padding(.horizontal, 22)
                            .padding(.vertical, 12)
                            .background(Color.white.opacity(0.18), in: Capsule())
                            .foregroundStyle(.white)
                    }
                }
            }
        }
        .ignoresSafeArea()

        if showsChrome {
            VStack(spacing: 0) {
                topChromeBar(
                    title: presentation.title,
                    subtitle: nil,
                    shareURL: presentation.localURL
                )
                Spacer()
            }
            .transition(.opacity)
        }
    }

    private func topChromeBar(title: String, subtitle: String?, shareURL: URL?) -> some View {
        HStack(spacing: 12) {
            Button(action: onClose) {
                Image(systemName: "xmark")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 40, height: 40)
                    .background(Color.black.opacity(0.45), in: Circle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.chat.action.close"))

            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.white)
                    .lineLimit(1)
                if let subtitle {
                    Text(subtitle)
                        .font(.caption)
                        .foregroundStyle(.white.opacity(0.78))
                }
            }

            Spacer(minLength: 8)

            if let shareURL {
                ShareLink(item: shareURL) {
                    Image(systemName: "square.and.arrow.up")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 40, height: 40)
                        .background(Color.black.opacity(0.45), in: Circle())
                }
                .accessibilityLabel(L10n.string("ios.chat.attachment.save"))
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 10)
        .padding(.bottom, 14)
        .background(
            LinearGradient(
                colors: [Color.black.opacity(0.72), .clear],
                startPoint: .top,
                endPoint: .bottom
            )
            .ignoresSafeArea(edges: .top)
        )
    }

    private func toggleChrome() {
        withAnimation(.easeInOut(duration: 0.2)) {
            showsChrome.toggle()
        }
    }

    private var unavailablePlaceholder: some View {
        VStack(spacing: 12) {
            Image(systemName: "exclamationmark.triangle")
                .font(.largeTitle)
                .foregroundStyle(.white)
            Text(L10n.string("chat.preview.unavailable"))
                .foregroundStyle(.white.opacity(0.85))
                .multilineTextAlignment(.center)
                .padding(.horizontal, 24)
        }
        .onTapGesture(perform: toggleChrome)
    }
}

private struct MobileChatMediaGalleryPage: View {
    let item: MobileChatMediaItem
    let isCurrent: Bool
    let model: MobileChatModel
    let cachedFileURL: URL?
    let onFileDownloaded: (URL, URL) -> Void
    let onToggleChrome: () -> Void

    @State private var image: UIImage?
    @State private var localVideoURL: URL?
    @State private var isLoading = true
    @State private var loadFailed = false

    var body: some View {
        ZStack {
            if item.attachment.kind == .video {
                if let url = localVideoURL ?? cachedFileURL {
                    MobileChatLocalVideoPage(
                        url: url,
                        isCurrent: isCurrent,
                        onToggleChrome: onToggleChrome
                    )
                } else if isLoading {
                    ProgressView().tint(.white)
                } else {
                    failedPlaceholder
                }
            } else {
                if let image {
                    MobileChatZoomableImage(
                        image: image,
                        isCurrent: isCurrent,
                        onToggleChrome: onToggleChrome
                    )
                } else if isLoading {
                    ProgressView().tint(.white)
                } else {
                    failedPlaceholder
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .task(id: "\(item.id)-\(isCurrent)") {
            guard isCurrent else { return }
            await loadIfNeeded()
        }
    }

    private func loadIfNeeded() async {
        if item.attachment.kind == .video {
            if let existing = localVideoURL ?? cachedFileURL {
                localVideoURL = existing
                isLoading = false
                loadFailed = false
                return
            }
            isLoading = true
            loadFailed = false
            if let result = await model.downloadMediaForGallery(
                messageID: item.messageID,
                fileName: item.attachment.fileName
            ) {
                onFileDownloaded(result.fileURL, result.directoryURL)
                localVideoURL = result.fileURL
                loadFailed = false
            } else {
                loadFailed = true
            }
            isLoading = false
            return
        }

        if image == nil,
           let thumbData = model.state.attachmentThumbnailsByMessageID[item.messageID],
           let thumbImage = UIImage(data: thumbData) {
            image = thumbImage
        }
        if let existing = cachedFileURL {
            if let decoded = await decodeImage(at: existing) {
                image = decoded
                isLoading = false
                loadFailed = false
                return
            }
        }
        isLoading = image == nil
        loadFailed = false
        if let result = await model.downloadMediaForGallery(
            messageID: item.messageID,
            fileName: item.attachment.fileName
        ) {
            onFileDownloaded(result.fileURL, result.directoryURL)
            if let decoded = await decodeImage(at: result.fileURL) {
                image = decoded
                isLoading = false
                loadFailed = false
                return
            }
        }
        if let largeData = await model.loadLargeAttachmentThumbnail(messageID: item.messageID),
           let fallback = await decodeImage(data: largeData) {
            image = fallback
            isLoading = false
            loadFailed = false
            return
        }
        isLoading = false
        loadFailed = (image == nil)
    }

    private func decodeImage(at url: URL) async -> UIImage? {
        await Task.detached(priority: .userInitiated) {
            UIImage(contentsOfFile: url.path)
        }.value
    }

    private func decodeImage(data: Data) async -> UIImage? {
        await Task.detached(priority: .userInitiated) {
            UIImage(data: data)
        }.value
    }

    private var failedPlaceholder: some View {
        VStack(spacing: 12) {
            Image(systemName: "photo")
                .font(.largeTitle)
                .foregroundStyle(.white.opacity(0.65))
            Text(L10n.string("chat.preview.unavailable"))
                .font(.subheadline)
                .foregroundStyle(.white.opacity(0.8))
                .multilineTextAlignment(.center)
                .padding(.horizontal, 24)
        }
        .onTapGesture(perform: onToggleChrome)
    }
}

/// 支持双指缩放、双击放大与放大态有界平移的图片画布；未缩放时将横向滑动让渡给分页画廊。
private struct MobileChatZoomableImage: View {
    let image: UIImage
    let isCurrent: Bool
    let onToggleChrome: () -> Void

    @State private var scale: CGFloat = 1
    @State private var lastScale: CGFloat = 1
    @State private var offset: CGSize = .zero
    @State private var lastOffset: CGSize = .zero

    var body: some View {
        GeometryReader { geo in
            Image(uiImage: image)
                .resizable()
                .scaledToFit()
                .frame(width: geo.size.width, height: geo.size.height)
                .scaleEffect(scale)
                .offset(offset)
                .contentShape(Rectangle())
                .gesture(magnificationGesture(containerSize: geo.size))
                .gesture(scale > 1.02 ? panGesture(containerSize: geo.size) : nil)
                .onTapGesture(count: 2) {
                    withAnimation(.spring(response: 0.28, dampingFraction: 0.85)) {
                        if scale > 1.05 {
                            resetZoom()
                        } else {
                            scale = 2.5
                            lastScale = 2.5
                        }
                    }
                }
                .onTapGesture(count: 1, perform: onToggleChrome)
        }
        .onChange(of: isCurrent) { _, active in
            if !active { resetZoom() }
        }
    }

    private func magnificationGesture(containerSize: CGSize) -> some Gesture {
        MagnificationGesture()
            .onChanged { value in
                let next = min(max(lastScale * value, 1), 5)
                scale = next
                if next <= 1.02 {
                    offset = .zero
                    lastOffset = .zero
                } else {
                    offset = clampedOffset(offset, scale: next, containerSize: containerSize)
                }
            }
            .onEnded { _ in
                lastScale = scale
                if scale <= 1.02 {
                    withAnimation(.easeOut(duration: 0.2)) { resetZoom() }
                } else {
                    let bounded = clampedOffset(offset, scale: scale, containerSize: containerSize)
                    offset = bounded
                    lastOffset = bounded
                }
            }
    }

    private func panGesture(containerSize: CGSize) -> some Gesture {
        DragGesture()
            .onChanged { value in
                let proposed = CGSize(
                    width: lastOffset.width + value.translation.width,
                    height: lastOffset.height + value.translation.height
                )
                offset = clampedOffset(proposed, scale: scale, containerSize: containerSize)
            }
            .onEnded { _ in
                lastOffset = offset
            }
    }

    private func clampedOffset(_ proposed: CGSize, scale: CGFloat, containerSize: CGSize) -> CGSize {
        let maxX = max(0, (containerSize.width * (scale - 1)) / 2)
        let maxY = max(0, (containerSize.height * (scale - 1)) / 2)
        return CGSize(
            width: min(max(proposed.width, -maxX), maxX),
            height: min(max(proposed.height, -maxY), maxY)
        )
    }

    private func resetZoom() {
        scale = 1
        lastScale = 1
        offset = .zero
        lastOffset = .zero
    }
}

private struct MobileChatLocalVideoPage: View {
    let url: URL
    let isCurrent: Bool
    let onToggleChrome: () -> Void

    @State private var player: AVPlayer?

    var body: some View {
        ZStack {
            if let player {
                VideoPlayer(player: player)
                    .simultaneousGesture(TapGesture().onEnded { onToggleChrome() })
            } else {
                ProgressView().tint(.white)
            }
        }
        .onAppear {
            if isCurrent { startPlayer() }
        }
        .onChange(of: isCurrent) { _, active in
            if active {
                startPlayer()
            } else {
                player?.pause()
            }
        }
        .onDisappear {
            player?.pause()
            player = nil
        }
    }

    private func startPlayer() {
        if let player {
            player.play()
            return
        }
        let avPlayer = AVPlayer(url: url)
        player = avPlayer
        avPlayer.play()
    }
}
