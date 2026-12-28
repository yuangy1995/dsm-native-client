import AppKit
import DsmCore
import SwiftUI
import UniformTypeIdentifiers
import DsmLocalization

struct ChatWorkspaceView: View {
    @Environment(\.accessibilityReduceMotion) private var reducesMotion
    @Bindable var model: ChatWorkspaceModel
    var readNotificationPermission: @MainActor () async -> Bool = ChatNotificationService.isEnabled
    @State private var presentsSearch = false
    @State private var extendedSheet: ChatWorkspaceExtendedSheet?
    @State private var notificationMessage: String?
    @State private var notificationsEnabled: Bool?
    @State private var presentsNewConversation = false
    @State private var selectedConversationIDs: Set<String> = []
    @State private var pendingConversationDeletion: Set<String> = []
    @State private var presentsConversationDeletionConfirmation = false
    @State private var conversationFilterText = ""

    private var filteredConversations: [ChatConversation] {
        let query = conversationFilterText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return model.conversations }
        return model.conversations.filter { conversation in
            conversation.title.localizedCaseInsensitiveContains(query)
                || model.conversationSummary(conversation).localizedCaseInsensitiveContains(query)
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            MacPageHeader(title: L10n.string("ui.4da199fae933d4fa")) {
                Button { presentsSearch = true } label: {
                    Label(L10n.string("chat.search.title"), systemImage: "magnifyingglass")
                }.disabled(!model.canSearchMessages)
                Button { extendedSheet = .publicChannels } label: {
                    Label(L10n.string("chat.channel.public.title"), systemImage: "number")
                }.disabled(!model.canUseMessaging)
                Button { extendedSheet = .userPreferences } label: {
                    Label(L10n.string("chat.preferences.title"), systemImage: "gearshape")
                }.disabled(!model.canUseMessaging)
                if notificationsEnabled == false {
                    Button {
                        Task {
                            notificationsEnabled = await ChatNotificationService.enable()
                            if notificationsEnabled == false {
                                notificationMessage = L10n.string("chat.notification.denied")
                            }
                        }
                    } label: {
                        Label(L10n.string("chat.notification.enable"), systemImage: "bell")
                    }
                }
                Button {
                    Task { await model.reload() }
                } label: {
                    Label(L10n.string("ui.a4d302df47192b25"), systemImage: "arrow.clockwise")
                }
                .disabled(model.isLoading)
                .help(L10n.string("ui.550b0751f537f74e"))
            }
            HSplitView {
                conversationColumn
                    .frame(minWidth: 240, idealWidth: 280, maxWidth: 360)
                conversationDetail
                    .frame(minWidth: 420, maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .macOperationOverlay {
            if model.canUseMessaging, model.statusIsError, let message = model.statusMessage {
                MacOperationFeedback(message: message, isError: true, onDismiss: model.clearStatus)
            }
            if let toast = model.activeToast {
                InAppToastOverlayView(toast: toast)
                    .transition(.move(edge: .top).combined(with: .opacity))
                    .onTapGesture { model.dismissToast() }
                    .accessibilityHint(L10n.string("ui.4fdf8b59f329f5ba"))
            }
        }
        .animation(
            reducesMotion ? nil : .spring(response: 0.3, dampingFraction: 0.82),
            value: model.activeToast?.id
        )
        .task {
            notificationsEnabled = await readNotificationPermission()
            await model.loadIfNeeded()
            await model.refreshForegroundChat()
        }
        .background(ChatWindowActivity { active in
            model.isChatWindowActive = active
            if active {
                Task {
                    notificationsEnabled = await readNotificationPermission()
                    await model.synchronizeVisibleReadState()
                }
            }
        })
        .onAppear { model.setChatVisibility(true) }
        .onDisappear { model.setChatVisibility(false) }
        .macSheet(isPresented: $presentsSearch) {
            ChatSearchSheet(model: model, conversation: model.selectedConversation)
        }
        .alert(L10n.string("chat.notification.title"), isPresented: Binding(
            get: { notificationMessage != nil }, set: { if !$0 { notificationMessage = nil } }
        )) {
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) { notificationMessage = nil }
        } message: { Text(notificationMessage ?? "") }
        .macSheet(isPresented: $presentsNewConversation) {
            NewChatSheet(model: model)
        }
        .macSheet(item: $extendedSheet) { sheet in
            switch sheet {
            case .publicChannels:
                ChatPublicChannelsSheet(model: model)
            case .userPreferences:
                ChatUserPreferencesSheet(model: model)
            }
        }
        .alert(
            pendingConversationDeletion.count == 1 ? L10n.string("ui.aea0944d46f20836") : L10n.string("ui.bfa1f429dab3881b", String(describing: pendingConversationDeletion.count)),
            isPresented: $presentsConversationDeletionConfirmation
        ) {
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
            Button(L10n.string("ui.d51250d14a5142e5"), role: .destructive) {
                let ids = pendingConversationDeletion
                pendingConversationDeletion = []
                Task {
                    _ = await model.closeConversations(ids: ids)
                    selectedConversationIDs.subtract(ids)
                }
            }
            .disabled(model.isPerformingAction)
        } message: {
            Text(L10n.string("ui.89d21bc75f46d321"))
        }
        .onChange(of: model.selectedConversationID, initial: true) { _, selectedID in
            guard selectedConversationIDs.count <= 1 else { return }
            selectedConversationIDs = selectedID.map { [$0] } ?? []
        }
    }

    private var newConversationHelp: String {
        if model.canCreateDirectConversation || model.canCreateGroupConversation {
            return L10n.string("ui.c9f2141af12cca30")
        }
        return L10n.string("ui.a6a7346a19011239")
    }

    private var conversationColumn: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Text(L10n.string("ui.a63280253f17d440"))
                    .font(.headline)
                Button {
                    presentsNewConversation = true
                } label: {
                    Label(L10n.string("ui.08d90be0bab08c36"), systemImage: "plus")
                        .labelStyle(.iconOnly)
                        .frame(width: 24, height: 24)
                }
                .buttonStyle(MacToolbarButtonStyle())
                .disabled(!model.canCreateDirectConversation && !model.canCreateGroupConversation)
                .help(newConversationHelp)
                .accessibilityLabel(L10n.string("ui.08d90be0bab08c36"))
                Spacer()
                if model.isLoading {
                    ProgressView()
                        .controlSize(.small)
                        .accessibilityLabel(L10n.string("ui.fc34c019b007657d"))
                }
            }
            .padding(.horizontal, 20)
            .padding(.vertical, 12)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            if model.canUseMessaging && !model.conversations.isEmpty {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.secondary)
                    TextField(L10n.string("chat.conversations.filter"), text: $conversationFilterText)
                        .textFieldStyle(.plain)
                        .font(.system(size: 12.5))
                    if !conversationFilterText.isEmpty {
                        Button {
                            conversationFilterText = ""
                        } label: {
                            Image(systemName: "xmark.circle.fill")
                                .font(.system(size: 12))
                                .foregroundStyle(.tertiary)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ui.7ee8b2d0ae7ade97"))
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(Color.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .padding(.horizontal, 10)
                .padding(.top, 8)
                .padding(.bottom, 4)
            }

            if !model.canUseMessaging {
                ChatServiceStateView(
                    status: model.availability.status,
                    message: model.statusMessage,
                    isLoading: model.isLoading,
                    onRetry: { Task { await model.reload() } }
                )
            } else if model.conversations.isEmpty, !model.isLoading {
                ContentUnavailableView {
                    Label(L10n.string("ui.fa8376c2939150e8"), systemImage: "bubble.left.and.bubble.right")
                } description: {
                    Text(L10n.string("ui.7e7926db0d47d6e0"))
                } actions: {
                    Button(L10n.string("ui.08d90be0bab08c36")) {
                        presentsNewConversation = true
                    }
                    .disabled(!model.canCreateDirectConversation && !model.canCreateGroupConversation)
                }
                .fillsAvailableContentArea()
            } else {
                List(selection: conversationSelection) {
                    ForEach(filteredConversations) { conversation in
                        ConversationRow(
                            conversation: conversation,
                            summary: model.conversationSummary(conversation),
                            users: model.users,
                            currentUserID: model.currentUserID,
                            isPinned: model.isConversationPinned(conversation.id),
                            isSelected: selectedConversationIDs.contains(conversation.id)
                                || (selectedConversationIDs.isEmpty && model.selectedConversationID == conversation.id)
                        )
                            .tag(conversation.id)
                            .listRowInsets(EdgeInsets(top: 2, leading: 8, bottom: 2, trailing: 8))
                            .listRowSeparator(.hidden)
                            .listRowBackground(Color.clear)
                            .contextMenu {
                                Button {
                                    model.toggleConversationPin(id: conversation.id)
                                } label: {
                                    Label(
                                        model.isConversationPinned(conversation.id)
                                            ? L10n.string("ui.c92179b74af61689")
                                            : L10n.string("ui.1fd17bddc21bff44"),
                                        systemImage: model.isConversationPinned(conversation.id)
                                            ? "pin.slash"
                                            : "pin"
                                    )
                                }

                                Divider()

                                Button(role: .destructive) {
                                    requestConversationDeletion(from: conversation.id)
                                } label: {
                                    Label(conversationDeletionTitle(for: conversation.id), systemImage: "trash")
                                }
                                .disabled(!model.canCloseConversations || model.isPerformingAction)
                            }
                    }
                }
                .listStyle(.inset)
                .macThemedScrollContent(selection: selectedConversationIDs)
                .onDeleteCommand {
                    requestConversationDeletion(ids: selectedConversationIDs)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(MacGlassSurface(role: .sidebar))
    }

    private var conversationSelection: Binding<Set<String>> {
        Binding(
            get: { selectedConversationIDs },
            set: { ids in
                selectedConversationIDs = ids
                let selectedID: String?
                if let current = model.selectedConversationID, ids.contains(current) {
                    selectedID = current
                } else {
                    selectedID = ids.first
                }
                Task { await model.selectConversation(id: selectedID) }
            }
        )
    }

    private func conversationDeletionTargets(from conversationID: String) -> Set<String> {
        selectedConversationIDs.contains(conversationID) && selectedConversationIDs.count > 1
            ? selectedConversationIDs
            : [conversationID]
    }

    private func conversationDeletionTitle(for conversationID: String) -> String {
        let count = conversationDeletionTargets(from: conversationID).count
        return count == 1 ? L10n.string("ui.d51250d14a5142e5") : L10n.string("ui.ebf1ed6fef62420a", String(describing: count))
    }

    private func requestConversationDeletion(from conversationID: String) {
        requestConversationDeletion(ids: conversationDeletionTargets(from: conversationID))
    }

    private func requestConversationDeletion(ids: Set<String>) {
        guard model.canCloseConversations, !model.isPerformingAction, !ids.isEmpty else { return }
        pendingConversationDeletion = ids
        presentsConversationDeletionConfirmation = true
    }

    @ViewBuilder
    private var conversationDetail: some View {
        if let conversation = model.selectedConversation {
            ChatConversationView(model: model, conversation: conversation)
                .id(conversation.id)
        } else if model.canUseMessaging {
            ContentUnavailableView(
                L10n.string("ui.4fc5349db1ff0c87"),
                systemImage: "bubble.left",
                description: Text(L10n.string("ui.62de39c2c4ba2300"))
            )
            .fillsAvailableContentArea()
        } else {
            ChatUnavailableDetail(status: model.availability.status)
        }
    }
}

private struct ConversationRow: View {
    let conversation: ChatConversation
    let summary: String
    let users: [ChatUser]
    let currentUserID: String?
    let isPinned: Bool
    let isSelected: Bool
    @State private var isHovered = false

    private var directUser: ChatUser? {
        guard conversation.kind == .direct else { return nil }
        let otherID = conversation.memberIDs.first { $0 != currentUserID }
        return users.first { $0.id == otherID }
    }

    var body: some View {
        HStack(spacing: 11) {
            if let directUser {
                ChatAvatar(name: directUser.displayName, imageData: directUser.avatarData, size: 38)
            } else if conversation.kind == .group {
                ZStack {
                    Circle().fill(Color.accentColor.opacity(0.14))
                    Image(systemName: "person.2.fill")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                }
                .frame(width: 38, height: 38)
                .accessibilityHidden(true)
            } else {
                ChatAvatar(name: conversation.title, imageData: nil, size: 38)
            }

            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 5) {
                    Text(conversation.title)
                        .font(.system(size: 13.5, weight: .semibold))
                        .lineLimit(1)
                    if conversation.isEncrypted {
                        Image(systemName: "lock.fill")
                            .font(.system(size: 10))
                            .foregroundStyle(.secondary)
                            .accessibilityLabel(L10n.string("ui.85a68e03fe6e6789"))
                    }
                    if isPinned {
                        Image(systemName: "pin.fill")
                            .font(.system(size: 10))
                            .foregroundStyle(.secondary)
                            .accessibilityLabel(L10n.string("ui.fb47db5e65ff7fa0"))
                    }
                    Spacer(minLength: 4)
                    if let lastActivityAt = conversation.lastActivityAt {
                        Text(ChatTimeFormat.conversationListString(from: lastActivityAt))
                            .font(.system(size: 11))
                            .monospacedDigit()
                            .foregroundStyle(.tertiary)
                    }
                }
                HStack(spacing: 6) {
                    Text(summary)
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer(minLength: 4)
                    if conversation.unreadCount > 0 {
                        Text(conversation.unreadCount > 99 ? "99+" : "\(conversation.unreadCount)")
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 1.5)
                            .frame(minWidth: 18)
                            .background(MacAppearancePalette.adaptiveAccentFill, in: Capsule())
                            .accessibilityLabel(L10n.string("ui.d03793ec01fb7aee", String(describing: conversation.unreadCount)))
                    }
                }
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .background {
            // 选中态由外层 List 的 macThemedScrollContent 统一绘制，避免双层套娃高亮框。
            if !isSelected && isHovered {
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .fill(Color.primary.opacity(0.05))
            } else if !isSelected && isPinned {
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .fill(Color.primary.opacity(0.025))
            }
        }
        .contentShape(RoundedRectangle(cornerRadius: 9, style: .continuous))
        .onHover { isHovered = $0 }
        .accessibilityElement(children: .combine)
    }
}

private struct ChatServiceStateView: View {
    let status: ChatAvailabilityStatus
    let message: String?
    let isLoading: Bool
    let onRetry: () -> Void

    var body: some View {
        VStack(spacing: 14) {
            Image(systemName: status == .unavailable ? "bubble.left.and.exclamationmark.bubble.right" : "checkmark.shield")
                .font(.system(size: 34))
                .foregroundStyle(.secondary)
                .accessibilityHidden(true)
            Text(status == .unavailable ? L10n.string("ui.4bb23165e9cfcb54") : L10n.string("ui.ac42be48e1fe5bdd"))
                .font(.headline)
            Text(message ?? L10n.string("ui.bb4dbbe3d77db669"))
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            Button {
                onRetry()
            } label: {
                if isLoading {
                    ProgressView()
                        .controlSize(.small)
                } else {
                    Text(L10n.string("ui.c25fb86b1e96e063"))
                }
            }
            .disabled(isLoading)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(24)
    }
}

private struct ChatUnavailableDetail: View {
    let status: ChatAvailabilityStatus

    var body: some View {
        ContentUnavailableView {
            Label(
                status == .unavailable ? L10n.string("ui.4b7c1ba33c604c88") : L10n.string("ui.005661966fc924b6"),
                systemImage: status == .unavailable ? "exclamationmark.bubble" : "lock.shield"
            )
        } description: {
            Text(
                status == .unavailable
                    ? L10n.string("ui.b1da68b82fb50f16")
                    : L10n.string("ui.c54a3dbc28e361c3")
            )
        }
        .fillsAvailableContentArea()
    }
}

private struct ChatConversationView: View {
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation
    @State private var editingMessage: ChatMessage?
    @State private var replyingTo: ChatMessage?
    @State private var votingMessage: ChatMessage?
    @State private var playingMedia: ChatMediaSelection?
    @State private var voicePlayback = ChatVoicePlayback()
    @State private var presentsVoiceRecorder = false
    @State private var attachmentSelectionConversationID: String?
    @State private var presentsFileImporter = false
    @State private var presentsPollComposer = false
    @State private var presentsReminderList = false
    @State private var presentsGroupMembers = false
    @State private var presentsPinnedMessages = false
    @State private var extendedSheet: ChatConversationExtendedSheet?
    @State private var reminderMessage: ChatMessage?
    @State private var presentsScheduledMessageComposer = false
    @State private var presentsScheduledMessageList = false
    @State private var selectedMessageIDs: Set<String> = []
    @State private var presentsForwardSheet = false
    @State private var pendingMessageDeletion: Set<String> = []
    @State private var presentsMessageDeletionConfirmation = false
    @State private var scrollToLatestRequest = 0
    @State private var presentsImagePreview = false
    @State private var previewedImage: NSImage?
    @State private var imagePreviewTask: Task<Void, Never>?
    @State private var composerFocusRequest = 0
    @State private var isDropTargeted = false

    private var isSelectionMode: Bool { !selectedMessageIDs.isEmpty }

    private var directUser: ChatUser? {
        guard conversation.kind == .direct else { return nil }
        let otherID = conversation.memberIDs.first { $0 != model.currentUserID }
        return model.users.first { $0.id == otherID }
    }

    var body: some View {
        VStack(spacing: 0) {
            conversationHeader
            Divider()

            if conversation.isEncrypted {
                ContentUnavailableView(L10n.string("chat.encrypted.title"), systemImage: "lock.fill",
                                       description: Text(L10n.string("chat.encrypted.description")))
                    .fillsAvailableContentArea()
            } else if model.isLoadingMessages {
                ProgressView(L10n.string("ui.68e4421f9ccf609d"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if model.messages.isEmpty, let error = model.messageLoadError {
                ContentUnavailableView {
                    Label(L10n.string("chat.messages.loadFailed"), systemImage: "exclamationmark.bubble")
                } description: {
                    Text(error)
                } actions: {
                    Button(L10n.string("ui.b8784c8dd5636ff2")) {
                        Task { await model.selectConversation(id: conversation.id) }
                    }
                }
                .fillsAvailableContentArea()
            } else if model.messages.isEmpty {
                emptyConversationState
            } else {
                ScrollViewReader { proxy in
                    GeometryReader { viewport in
                    ZStack(alignment: .bottomTrailing) {
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            if model.hasMoreMessagesBefore {
                                Button {
                                    Task {
                                        if let anchorID = await model.loadEarlierMessages() {
                                            proxy.scrollTo(anchorID, anchor: .top)
                                        }
                                    }
                                } label: {
                                    if model.isLoadingEarlierMessages {
                                        ProgressView(L10n.string("ui.9f4249261605e43b"))
                                            .controlSize(.small)
                                    } else {
                                        Label(L10n.string("ui.1843f002069657ae"), systemImage: "arrow.up.circle")
                                    }
                                }
                                .buttonStyle(.borderless)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .disabled(model.isLoadingEarlierMessages)
                                .padding(.vertical, 8)
                            }

                            ForEach(Array(model.messages.enumerated()), id: \.element.id) { index, message in
                                let showsTimeDivider = shouldShowTimeDivider(at: index)
                                let grouped = isGroupedWithPrevious(at: index, showsTimeDivider: showsTimeDivider)
                                if showsTimeDivider {
                                    ChatTimeDivider(date: message.sentAt)
                                        .padding(.top, index == 0 ? 4 : 16)
                                        .padding(.bottom, 8)
                                }
                                ChatMessageRow(
                                    message: message,
                                    users: model.users,
                                    isCurrentUser: model.isCurrentUser(message),
                                    showsSender: conversation.kind == .group,
                                    isGroupedWithPrevious: grouped,
                                    isSelectionMode: isSelectionMode,
                                    isSelected: selectedMessageIDs.contains(message.id),
                                    isAwaitingConfirmation: model.isAwaitingMessageConfirmation(message.id),
                                    failureMessage: model.sendFailureMessage(for: message.id),
                                    uploadProgress: model.uploadProgress(for: message.id),
                                    downloadProgress: model.attachmentDownloadProgress(for: message.id),
                                    thumbnailData: model.thumbnailData(for: message.id),
                                    canDownloadAttachments: model.canDownloadAttachments,
                                    canEdit: model.canEdit(message),
                                    canForward: model.canForward(message),
                                    canPin: model.canPin(message),
                                    canRemind: model.canManageReminders,
                                    hasReminder: model.reminder(for: message.id) != nil,
                                    canDelete: model.canDelete(message),
                                    isPerformingAction: model.isPerformingAction,
                                    onCancel: { model.cancelMessageSend(id: message.id) },
                                    onRetry: { Task { await model.retryMessage(id: message.id) } },
                                    onCancelDownload: {
                                        model.cancelAttachmentDownload(messageID: message.id)
                                    },
                                    onLoadThumbnail: { attachment in
                                        Task {
                                            await model.loadAttachmentThumbnail(
                                                messageID: message.id,
                                                attachment: attachment
                                            )
                                        }
                                    },
                                    onPreviewImage: { attachment in
                                        presentImagePreview(message: message, attachment: attachment)
                                    },
                                    onSaveAttachment: { attachment in
                                        saveAttachment(message: message, attachment: attachment)
                                    },
                                    onCopyText: copyMessageText,
                                    onReply: model.canReply ? { voicePlayback.stop(); replyingTo = message } : nil,
                                    onEdit: { editingMessage = message },
                                    onForward: { presentForwardSheet(from: message.id) },
                                    onToggleSelect: { toggleMessageSelection(message.id) },
                                    onTogglePin: {
                                        Task { _ = await model.setMessagePinned(message, isPinned: !message.isPinned) }
                                    },
                                    onToggleStar: {
                                        Task { _ = await model.setMessageStarred(message, isStarred: !message.isStarred) }
                                    },
                                    onRemind: { reminderMessage = message },
                                    onDelete: { requestMessageDeletion(from: message.id) },
                                    onVote: model.canVote ? { votingMessage = message } : nil,
                                    onPlayMedia: { attachment in
                                        let selection = ChatMediaSelection(message: message, attachment: attachment)
                                        if attachment.kind == .voice {
                                            Task { await voicePlayback.toggle(selection, model: model) }
                                        } else {
                                            voicePlayback.stop()
                                            playingMedia = selection
                                        }
                                    },
                                    voicePlayback: voicePlayback
                                )
                                    .padding(.top, grouped ? 3 : (showsTimeDivider ? 0 : 10))
                                    .id(message.id)
                                    .background {
                                        if message.id == model.messages.last(where: { $0.deliveryState == .sent })?.id {
                                            GeometryReader { geometry in
                                                let frame = geometry.frame(in: .named("chat-message-scroll"))
                                                let visibleID = (frame.maxY > 0 && frame.minY < viewport.size.height + 40) ? message.id : nil
                                                Color.clear
                                                    .onChange(of: visibleID, initial: true) { _, id in
                                                        model.updateVisibleMessage(id)
                                                        if id != nil { Task { await model.synchronizeVisibleReadState() } }
                                                    }
                                                    .onDisappear {
                                                        if message.id == model.messages.last(where: { $0.deliveryState == .sent })?.id {
                                                            model.updateVisibleMessage(nil)
                                                        }
                                                    }
                                            }
                                        }
                                    }
                                    .contentShape(Rectangle())
                                    .onTapGesture {
                                        if isSelectionMode {
                                            toggleMessageSelection(message.id)
                                        }
                                    }
                                    .contextMenu {
                                        if message.deliveryState == .failed {
                                            Button {
                                                Task { await model.retryMessage(id: message.id) }
                                            } label: {
                                                Label(L10n.string(model.isAwaitingMessageConfirmation(message.id)
                                                    ? "chat.send.check" : "ui.9287ac799e545bb0"), systemImage: "arrow.clockwise")
                                            }
                                            .disabled(model.isPerformingAction)
                                            Button(role: .destructive) {
                                                model.removeFailedMessage(id: message.id)
                                            } label: {
                                                Label(L10n.string("ui.a07bcb96af2f3182"), systemImage: "trash")
                                            }
                                            .disabled(model.isAwaitingMessageConfirmation(message.id))
                                        } else if message.deliveryState == .sending {
                                            Button(role: .destructive) {
                                                model.cancelMessageSend(id: message.id)
                                            } label: {
                                                Label(L10n.string("ui.554bfa5fa81c82cb"), systemImage: "xmark.circle")
                                            }
                                        } else {
                                            if let text = message.text, !text.isEmpty {
                                                Button {
                                                    copyMessageText(text)
                                                } label: {
                                                    Label(L10n.string("ios.chat.action.copy"), systemImage: "doc.on.doc")
                                                }
                                            }
                                            if model.canReply {
                                                Button(L10n.string("chat.thread.reply"), systemImage: "arrowshape.turn.up.left") { replyingTo = message }
                                            }
                                            if model.canEdit(message) {
                                                Button(L10n.string("chat.edit.action"), systemImage: "pencil") { editingMessage = message }
                                                    .disabled(model.isPerformingAction)
                                            }
                                            if let attachment = message.attachments.first,
                                               model.canDownloadAttachments {
                                                Divider()
                                                if attachment.kind == .image {
                                                    Button {
                                                        presentImagePreview(message: message, attachment: attachment)
                                                    } label: {
                                                        Label(L10n.string("ui.de078ce976cebdbd"), systemImage: "photo")
                                                    }
                                                }
                                                Button {
                                                    saveAttachment(message: message, attachment: attachment)
                                                } label: {
                                                    Label(L10n.string("ui.f0ab22db233be1f5"), systemImage: "square.and.arrow.down")
                                                }
                                            }
                                            if model.canManageReminders || model.canPin(message) {
                                                Divider()
                                            }
                                            if model.canManageReminders {
                                                Button {
                                                    reminderMessage = message
                                                } label: {
                                                    Label(
                                                        model.reminder(for: message.id) == nil ? L10n.string("ui.d6171a625a79e798") : L10n.string("ui.908ae6359d3ff66e"),
                                                        systemImage: "bell"
                                                    )
                                                }
                                                .disabled(model.isPerformingAction)
                                            }
                                            if model.canPin(message) {
                                                Button {
                                                    Task {
                                                        _ = await model.setMessagePinned(
                                                            message,
                                                            isPinned: !message.isPinned
                                                        )
                                                    }
                                                } label: {
                                                    Label(
                                                        message.isPinned ? L10n.string("ui.02bf53bf7b24aff8") : L10n.string("ui.9948214d915ca840"),
                                                        systemImage: message.isPinned ? "pin.slash" : "pin"
                                                    )
                                                }
                                                .disabled(model.isPerformingAction)
                                            }
                                            Button {
                                                Task { _ = await model.setMessageStarred(message, isStarred: !message.isStarred) }
                                            } label: {
                                                Label(
                                                    L10n.string(message.isStarred ? "chat.star.unstar" : "chat.star.star"),
                                                    systemImage: message.isStarred ? "star.slash" : "star"
                                                )
                                            }
                                            .disabled(model.isPerformingAction)
                                            if model.canForward(message) {
                                                Divider()
                                                Button {
                                                    presentForwardSheet(from: message.id)
                                                } label: {
                                                    Label(L10n.string("ui.31e2b7f36595d8a5"), systemImage: "arrowshape.turn.up.right")
                                                }
                                                .disabled(model.isPerformingAction)
                                                Button {
                                                    toggleMessageSelection(message.id)
                                                } label: {
                                                    Label(
                                                        selectedMessageIDs.contains(message.id) ? L10n.string("ui.74966e20df2ea9fd") : L10n.string("chat.action.select"),
                                                        systemImage: selectedMessageIDs.contains(message.id) ? "checkmark.circle.fill" : "checklist"
                                                    )
                                                }
                                            }
                                            if model.canDelete(message) {
                                                Divider()
                                                Button(role: .destructive) {
                                                    requestMessageDeletion(from: message.id)
                                                } label: {
                                                    Label(messageDeletionTitle(for: message.id), systemImage: "trash")
                                                }
                                                .disabled(model.isPerformingAction)
                                            }
                                        }
                                    }
                            }
                        }
                        .padding(.horizontal, 20)
                        .padding(.vertical, 14)
                        .frame(maxWidth: .infinity)
                    }
                    .defaultScrollAnchor(.bottom)
                    .coordinateSpace(name: "chat-message-scroll")
                    .macThemedScrollContent()
                    .background(MacGlassSurface(role: .content))
                    .task(id: viewport.size.height > 0 ? conversation.id : nil) {
                        guard viewport.size.height > 0 else { return }
                        await Task.yield()
                        guard !Task.isCancelled else { return }
                        if let lastID = model.messages.last?.id {
                            proxy.scrollTo(lastID, anchor: .bottom)
                        }
                    }
                    .onChange(of: model.messages.last?.id) { _, lastID in
                        guard let lastID,
                              let lastMessage = model.messages.last,
                              model.isCurrentUser(lastMessage) || model.isConversationAtBottom else { return }
                        proxy.scrollTo(lastID, anchor: .bottom)
                    }
                    .onChange(of: scrollToLatestRequest) { _, _ in
                        guard let lastID = model.messages.last?.id else { return }
                        withAnimation(.easeOut(duration: 0.2)) {
                            proxy.scrollTo(lastID, anchor: .bottom)
                        }
                        model.clearNewMessageIndicator()
                    }

                    if model.newMessageCount > 0 || !model.isConversationAtBottom {
                        Button {
                            scrollToLatestRequest += 1
                        } label: {
                            HStack(spacing: 5) {
                                Image(systemName: "chevron.down")
                                    .font(.system(size: 11, weight: .bold))
                                Text(model.newMessageCount > 0
                                    ? L10n.string("ui.b20347ae4157386f", String(describing: model.newMessageCount))
                                    : L10n.string("chat.scroll.to-bottom"))
                                    .font(.system(size: 12, weight: .medium))
                            }
                            .foregroundStyle(model.newMessageCount > 0 ? Color.white : Color.primary)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 7)
                            .background {
                                if model.newMessageCount > 0 {
                                    Capsule().fill(MacAppearancePalette.adaptiveAccentFill)
                                } else {
                                    Capsule()
                                        .fill(.regularMaterial)
                                        .overlay(Capsule().stroke(Color.primary.opacity(0.12), lineWidth: 0.5))
                                }
                            }
                            .shadow(color: .black.opacity(0.14), radius: 6, y: 2)
                        }
                        .buttonStyle(.plain)
                        .padding(.trailing, 18)
                        .padding(.bottom, 14)
                        .help(L10n.string("ui.e15f7624e326b635"))
                    }
                    }
                    }
                }
            }

            if !selectedMessageIDs.isEmpty {
                selectionBar
            }
            Divider()
            composer
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(MacGlassSurface(role: .content))
        .onDrop(of: [.fileURL], isTargeted: $isDropTargeted) { providers in
            handleDroppedFiles(providers)
        }
        .overlay {
            if isDropTargeted && model.canSendAttachments && !conversation.isEncrypted {
                ZStack {
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .fill(Color.accentColor.opacity(0.10))
                        .overlay(
                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .strokeBorder(Color.accentColor, style: StrokeStyle(lineWidth: 2, dash: [7, 5]))
                        )
                    Label(L10n.string("chat.composer.drop-hint"), systemImage: "paperclip")
                        .font(.headline)
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                        .padding(.horizontal, 18)
                        .padding(.vertical, 10)
                        .background(.regularMaterial, in: Capsule())
                }
                .padding(12)
                .allowsHitTesting(false)
            }
        }
        .fileImporter(
            isPresented: $presentsFileImporter,
            allowedContentTypes: [.item],
            allowsMultipleSelection: true
        ) { result in
            if case .success(let urls) = result,
               let targetID = attachmentSelectionConversationID,
               targetID == model.selectedConversationID {
                model.appendAttachments(urls, for: targetID)
            }
            attachmentSelectionConversationID = nil
        }
        .macSheet(item: $editingMessage) { message in ChatEditSheet(model: model, message: message) }
        .macSheet(item: $replyingTo) { message in ChatDiscussionSheet(model: model, initialMessage: message) }
        .macSheet(item: $votingMessage) { message in ChatVotingSheet(model: model, initialMessage: message) }
        .macSheet(item: $playingMedia) { media in ChatMediaSheet(model: model, selection: media) }
        .macSheet(isPresented: $presentsVoiceRecorder) { ChatVoiceSheet(model: model, conversation: conversation) }
        .macSheet(isPresented: $presentsPollComposer) {
            CreatePollSheet(model: model, conversation: conversation)
        }
        .macSheet(isPresented: $presentsReminderList) {
            ReminderListSheet(model: model)
        }
        .macSheet(isPresented: $presentsGroupMembers) {
            GroupMembersSheet(model: model, conversation: conversation)
        }
        .macSheet(isPresented: $presentsPinnedMessages) {
            PinnedMessagesSheet(model: model, conversation: conversation)
        }
        .modifier(ChatConversationExtendedSheetModifier(sheet: $extendedSheet, model: model, conversation: conversation))
        .macSheet(isPresented: $presentsScheduledMessageComposer) {
            ScheduledMessageComposerSheet(model: model, conversation: conversation)
        }
        .macSheet(isPresented: $presentsScheduledMessageList) {
            ScheduledMessageListSheet(model: model)
        }
        .macSheet(item: $reminderMessage) { message in
            ReminderEditorSheet(model: model, message: message)
        }
        .macSheet(isPresented: $presentsImagePreview) {
            ChatImagePreviewSheet(image: previewedImage)
        }
        .macSheet(isPresented: $presentsForwardSheet) {
            ForwardMessagesSheet(
                model: model,
                messageIDs: selectedMessageIDs
            ) {
                selectedMessageIDs = []
            }
        }
        .alert(
            pendingMessageDeletion.count == 1 ? L10n.string("ui.7d4bf0c7c1ff1a7e") : L10n.string("ui.cbcd5916d736a88e", String(describing: pendingMessageDeletion.count)),
            isPresented: $presentsMessageDeletionConfirmation
        ) {
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
            Button(L10n.string("ui.053d6b4dd1f3b718"), role: .destructive) {
                let ids = pendingMessageDeletion
                pendingMessageDeletion = []
                Task {
                    _ = await model.deleteMessages(ids: ids)
                    selectedMessageIDs.subtract(ids)
                }
            }
            .disabled(model.isPerformingAction)
        } message: {
            Text(L10n.string("ui.e7f653c71078a6ce"))
        }
        .onChange(of: conversation.id) { _, _ in
            voicePlayback.stop()
            playingMedia = nil
            selectedMessageIDs = []
            presentsForwardSheet = false
            presentsImagePreview = false
            previewedImage = nil
            imagePreviewTask?.cancel()
            presentsFileImporter = false
            attachmentSelectionConversationID = nil
        }
        .onChange(of: presentsImagePreview) { _, isPresented in
            if !isPresented { imagePreviewTask?.cancel(); previewedImage = nil }
        }
        .onDisappear {
            voicePlayback.stop()
            imagePreviewTask?.cancel()
            presentsFileImporter = false
            attachmentSelectionConversationID = nil
        }
    }

    private var selectionBar: some View {
        HStack(spacing: 10) {
            Label(
                L10n.string("ui.abe7ab8cbde4908f", String(describing: selectedMessageIDs.count)),
                systemImage: "checkmark.circle.fill"
            )
            .font(.callout.weight(.medium))
            .foregroundStyle(.secondary)

            Spacer()

            Button {
                presentsForwardSheet = true
            } label: {
                Label(L10n.string("ui.02107ba378e21710"), systemImage: "arrowshape.turn.up.right")
            }
            .buttonStyle(.borderedProminent)
            .disabled(
                selectedMessages.count != selectedMessageIDs.count
                    || !selectedMessages.allSatisfy(model.canForward)
                    || model.isPerformingAction
            )

            if selectedMessages.count == selectedMessageIDs.count,
               selectedMessages.allSatisfy(model.canDelete) {
                Button(role: .destructive) {
                    requestMessageDeletion(for: selectedMessageIDs)
                } label: {
                    Label(L10n.string("ui.2f9daa828907b93f"), systemImage: "trash")
                }
                .disabled(model.isPerformingAction)
            }

            Button(L10n.string("ui.74966e20df2ea9fd")) {
                selectedMessageIDs = []
            }
            .keyboardShortcut(.cancelAction)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 9)
        .background(MacGlassSurface(role: .toolbar))
    }

    private var selectedMessages: [ChatMessage] {
        model.messages.filter { selectedMessageIDs.contains($0.id) }
    }

    private var conversationHeader: some View {
        HStack(spacing: 11) {
            if let directUser {
                ChatAvatar(name: directUser.displayName, imageData: directUser.avatarData, size: 34)
            } else if conversation.kind == .group {
                ZStack {
                    Circle().fill(Color.accentColor.opacity(0.14))
                    Image(systemName: "person.2.fill")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                }
                .frame(width: 34, height: 34)
                .accessibilityHidden(true)
            } else {
                ChatAvatar(name: conversation.title, imageData: nil, size: 34)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(conversation.title)
                    .font(.system(size: 14.5, weight: .semibold))
                    .lineLimit(1)
                Text(model.memberSummary(for: conversation))
                    .font(.system(size: 11.5))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer()
            HStack(spacing: 4) {
                if conversation.kind == .group, model.canViewGroupMembers {
                    ChatFlatIconButton(
                        systemImage: "person.2",
                        label: L10n.string("ui.6003a1eadb5754b1")
                    ) {
                        presentsGroupMembers = true
                    }
                }
                if model.canManagePinnedMessages {
                    ChatFlatIconButton(
                        systemImage: "pin",
                        label: L10n.string("chat.pinned.open")
                    ) {
                        presentsPinnedMessages = true
                    }
                }
                ChatFlatIconButton(
                    systemImage: model.starredMessages.isEmpty ? "star" : "star.fill",
                    label: L10n.string("chat.star.listTitle")
                ) {
                    extendedSheet = .starredMessages
                }
                if !conversation.isEncrypted {
                    ChatFlatIconButton(
                        systemImage: "slider.horizontal.3",
                        label: L10n.string("chat.channel.settings.title")
                    ) {
                        extendedSheet = .channelSettings
                    }
                }
                if model.canManageReminders {
                    ChatFlatIconButton(
                        systemImage: model.reminders.isEmpty ? "bell" : "bell.badge",
                        label: L10n.string("ui.3f7aab4e272aa227")
                    ) {
                        presentsReminderList = true
                    }
                }
                if model.canScheduleMessages {
                    ChatFlatIconButton(
                        systemImage: model.scheduledMessages.isEmpty ? "clock" : "clock.badge",
                        label: L10n.string("ui.9a57b15141045f99")
                    ) {
                        presentsScheduledMessageList = true
                    }
                }
            }
            if conversation.isEncrypted {
                Label(L10n.string("ui.b66975fbd35fa85d"), systemImage: "lock.fill")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 3)
                    .background(Color.primary.opacity(0.06), in: Capsule())
            }
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 10)
        .background(MacGlassSurface(role: .toolbar))
    }

    private var emptyConversationState: some View {
        ZStack {
            MacGlassSurface(role: .content)

            VStack(spacing: 14) {
                Image(systemName: conversation.kind == .group
                    ? "person.2.fill"
                    : "bubble.left.and.bubble.right.fill")
                    .font(.system(size: 30, weight: .medium))
                    .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                    .frame(width: 64, height: 64)
                    .background(Color.accentColor.opacity(0.10), in: Circle())
                    .accessibilityHidden(true)

                VStack(spacing: 6) {
                    Text(emptyConversationTitle)
                        .font(.title3.weight(.semibold))
                        .multilineTextAlignment(.center)
                    Text(L10n.string("ui.15a3dea878ee9537"))
                        .font(.callout)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                }

                if model.canSendText {
                    Button {
                        composerFocusRequest += 1
                    } label: {
                        Label(L10n.string("ui.bf35b31e17d057e6"), systemImage: "square.and.pencil")
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.regular)
                    .disabled(model.isPerformingAction)
                    .accessibilityHint(L10n.string("ui.a492b178304eda98"))
                }
            }
            .frame(maxWidth: 380)
            .padding(.horizontal, 32)
            .padding(.vertical, 28)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .layoutPriority(1)
        .accessibilityElement(children: .contain)
    }

    private var emptyConversationTitle: String {
        switch conversation.kind {
        case .direct:
            L10n.string("ui.639159cf49a082cc", String(describing: conversation.title))
        case .group:
            L10n.string("ui.13bcea0b712e2b0c", String(describing: conversation.title))
        }
    }

    private var composer: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 4) {
                ChatFlatIconButton(
                    systemImage: "face.smiling",
                    label: L10n.string("ui.9692543077ef0182"),
                    accessibilityLabel: L10n.string("ui.d405f59076940eb3"),
                    isDisabled: !model.canSendText || model.isPerformingAction
                ) {
                    composerFocusRequest += 1
                    DispatchQueue.main.async {
                        NSApp.orderFrontCharacterPalette(nil)
                    }
                }

                ChatFlatIconButton(
                    systemImage: "paperclip",
                    label: model.canSendAttachments ? L10n.string("ui.92ef78e381a90762") : L10n.string("ui.e19b010fb03f1d59"),
                    accessibilityLabel: L10n.string("ui.c8a47d0018480abe"),
                    isDisabled: conversation.isEncrypted || !model.canUseMessaging || model.isPerformingAction
                ) {
                    if model.canSendAttachments {
                        attachmentSelectionConversationID = conversation.id
                        presentsFileImporter = true
                    } else {
                        model.showAttachmentUnavailable()
                    }
                }

                ChatFlatIconButton(
                    systemImage: "mic",
                    label: L10n.string("chat.voice.title"),
                    isDisabled: !model.canRecordVoice || model.isPerformingAction
                ) {
                    voicePlayback.stop()
                    presentsVoiceRecorder = true
                }

                ChatFlatIconButton(
                    systemImage: "chart.bar.xaxis",
                    label: model.canCreatePoll ? L10n.string("ui.54f9e511a851c7da") : L10n.string("ui.073b8283ad1a2e59"),
                    accessibilityLabel: L10n.string("ui.54f9e511a851c7da"),
                    isDisabled: !model.canCreatePoll || model.isPerformingAction
                ) {
                    presentsPollComposer = true
                }

                ChatFlatIconButton(
                    systemImage: "calendar.badge.clock",
                    label: model.canScheduleMessages ? L10n.string("ui.d8c36838861566a9") : L10n.string("ui.91b646fc9336888c"),
                    accessibilityLabel: L10n.string("ui.d8c36838861566a9"),
                    isDisabled: !model.canScheduleMessages || model.isPerformingAction
                ) {
                    presentsScheduledMessageComposer = true
                }

                Spacer(minLength: 8)

                Text(L10n.string("chat.composer.hint"))
                    .font(.system(size: 11))
                    .foregroundStyle(.tertiary)
                    .lineLimit(1)
            }

            if attachmentURLs.count == 1, let attachmentURL = attachmentURLs.first {
                ChatAttachmentPreviewChip(url: attachmentURL) {
                    model.removeAttachment(attachmentURL, for: conversation.id)
                }
            } else if attachmentURLs.count > 1 {
                ChatMultiAttachmentStrip(
                    urls: attachmentURLs,
                    onRemove: { url in model.removeAttachment(url, for: conversation.id) },
                    onClearAll: { model.updateAttachments([], for: conversation.id) }
                )
            }

            ChatComposerTextView(
                text: draftText,
                placeholder: L10n.string("ui.a410452649b38b31"),
                isDisabled: !model.canSendText || model.isPerformingAction,
                focusRequestCount: composerFocusRequest,
                onSend: send,
                onPasteImage: model.canSendAttachments ? { image in
                    if let url = model.stagePastedImage(image) {
                        model.appendAttachments([url], for: conversation.id)
                    }
                } : nil,
                onPasteFileURL: model.canSendAttachments ? { url in
                    model.appendAttachments([url], for: conversation.id)
                } : nil
            )
            .frame(height: composerEditorHeight)

            HStack {
                Spacer()
                Button(action: send) {
                    if model.isPerformingAction {
                        ProgressView()
                            .controlSize(.small)
                            .frame(width: 62, height: 28)
                    } else {
                        Label(L10n.string("ui.edecf0ae6e5144f9"), systemImage: "paperplane.fill")
                            .font(.system(size: 12.5, weight: .semibold))
                            .foregroundStyle(canSend ? Color.white : Color.secondary.opacity(0.65))
                            .padding(.horizontal, 14)
                            .frame(height: 28)
                            .background(
                                RoundedRectangle(cornerRadius: 7, style: .continuous)
                                    .fill(canSend ? MacAppearancePalette.adaptiveAccentFill : Color.primary.opacity(0.08))
                            )
                    }
                }
                .buttonStyle(.plain)
                .disabled(!canSend)
                .keyboardShortcut(.return, modifiers: .command)
            }
        }
        .padding(.horizontal, 14)
        .padding(.top, 6)
        .padding(.bottom, 10)
        .background(MacGlassSurface(role: .toolbar))
    }

    private var composerEditorHeight: CGFloat {
        let text = model.draftText(for: conversation.id)
        let explicitLines = text.split(separator: "\n", omittingEmptySubsequences: false).count
        let wrappedLines = max(1, (text.count + 48) / 48)
        let lines = min(6, max(explicitLines, wrappedLines))
        return CGFloat(34 + (lines - 1) * 20)
    }

    private var canSend: Bool {
        !model.isPerformingAction
            && ((model.canSendText && !model.draftText(for: conversation.id).trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                || (model.canSendAttachments && !attachmentURLs.isEmpty))
    }

    private func send() {
        guard canSend else { return }
        let text = model.draftText(for: conversation.id)
        let urls = attachmentURLs
        let conversationID = conversation.id
        Task {
            _ = await model.send(text: text, attachmentURLs: urls, conversationID: conversationID)
        }
    }

    private var attachmentURLs: [URL] { model.attachmentURLs(for: conversation.id) }

    private var draftText: Binding<String> {
        Binding(
            get: { model.draftText(for: conversation.id) },
            set: { model.updateDraft($0, for: conversation.id) }
        )
    }

    private func shouldShowTimeDivider(at index: Int) -> Bool {
        guard index > 0 else { return true }
        let previous = model.messages[index - 1].sentAt
        let current = model.messages[index].sentAt
        if !Calendar.current.isDate(previous, inSameDayAs: current) {
            return true
        }
        return current.timeIntervalSince(previous) >= 300
    }

    private func isGroupedWithPrevious(at index: Int, showsTimeDivider: Bool) -> Bool {
        guard index > 0, !showsTimeDivider else { return false }
        let previous = model.messages[index - 1]
        let current = model.messages[index]
        return previous.deliveryState == .sent
            && current.deliveryState == .sent
            && previous.senderID == current.senderID
            && model.isCurrentUser(previous) == model.isCurrentUser(current)
    }

    private func copyMessageText(_ text: String) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        model.showToast(L10n.string("ios.chat.action.copied"), icon: "doc.on.doc")
    }

    private func handleDroppedFiles(_ providers: [NSItemProvider]) -> Bool {
        let matching = providers.filter { $0.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier) }
        guard model.canSendAttachments, !conversation.isEncrypted, !model.isPerformingAction, !matching.isEmpty else {
            return false
        }
        let targetConversationID = conversation.id
        for provider in matching {
            provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
                let resolvedURL: URL?
                if let data = item as? Data {
                    resolvedURL = URL(dataRepresentation: data, relativeTo: nil)
                } else if let url = item as? URL {
                    resolvedURL = url
                } else {
                    resolvedURL = nil
                }
                guard let resolvedURL, resolvedURL.isFileURL else { return }
                Task { @MainActor in
                    guard model.selectedConversationID == targetConversationID else { return }
                    model.appendAttachments([resolvedURL], for: targetConversationID)
                }
            }
        }
        return true
    }

    private func toggleMessageSelection(_ messageID: String) {
        if selectedMessageIDs.contains(messageID) {
            selectedMessageIDs.remove(messageID)
        } else {
            selectedMessageIDs.insert(messageID)
        }
    }

    private func messageDeletionTargets(from messageID: String) -> Set<String> {
        guard selectedMessageIDs.contains(messageID) else { return [messageID] }
        let deletableIDs = Set(
            model.messages
                .filter { selectedMessageIDs.contains($0.id) && model.canDelete($0) }
                .map(\.id)
        )
        return deletableIDs.contains(messageID) ? deletableIDs : [messageID]
    }

    private func messageDeletionTitle(for messageID: String) -> String {
        let count = messageDeletionTargets(from: messageID).count
        return count == 1 ? L10n.string("ui.053d6b4dd1f3b718") : L10n.string("ui.f435464807a3dd7d", String(describing: count))
    }

    private func requestMessageDeletion(from messageID: String) {
        requestMessageDeletion(for: messageDeletionTargets(from: messageID))
    }

    private func requestMessageDeletion(for ids: Set<String>) {
        let selectedMessages = model.messages.filter { ids.contains($0.id) }
        guard selectedMessages.count == ids.count,
              selectedMessages.allSatisfy(model.canDelete),
              !model.isPerformingAction else { return }
        pendingMessageDeletion = ids
        presentsMessageDeletionConfirmation = true
    }

    private func presentForwardSheet(from messageID: String) {
        if !selectedMessageIDs.contains(messageID) {
            selectedMessageIDs = [messageID]
        }
        presentsForwardSheet = true
    }

    private func presentImagePreview(message: ChatMessage, attachment: ChatAttachment) {
        guard attachment.kind == .image,
              model.canDownloadAttachments,
              !model.isPerformingAction else { return }
        let conversationID = conversation.id
        previewedImage = nil
        presentsImagePreview = true
        imagePreviewTask?.cancel()
        imagePreviewTask = Task {
            let image = await model.loadAttachmentPreview(messageID: message.id, attachment: attachment)
            guard !Task.isCancelled, model.selectedConversationID == conversationID else { return }
            previewedImage = image
            if image == nil { presentsImagePreview = false }
        }
    }

    private func saveAttachment(message: ChatMessage, attachment: ChatAttachment) {
        guard model.canDownloadAttachments, !model.isPerformingAction else { return }
        let panel = NSSavePanel()
        panel.nameFieldStringValue = URL(fileURLWithPath: attachment.fileName).lastPathComponent
        panel.canCreateDirectories = true
        panel.title = L10n.string("ui.f6c71ae760ba11e7")
        panel.prompt = L10n.string("ui.a3030bf8f16dc63c")
        panel.begin { response in
            guard response == .OK, let destination = panel.url else { return }
            Task {
                _ = await model.downloadAttachment(
                    messageID: message.id,
                    attachment: attachment,
                    to: destination
                )
            }
        }
    }
}

struct ChatImagePreviewSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast
    let image: NSImage?

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string("ui.ba8b49f3fd10b338"))
                    .font(.headline)
                Spacer()
                Button { dismiss() } label: {
                    Label(L10n.string("ui.1eb05d3115088bdf"), systemImage: "xmark")
                }
                .buttonStyle(MacToolbarButtonStyle())
                .keyboardShortcut(.cancelAction)
                .help(L10n.string("ui.1eb05d3115088bdf"))
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
            Group {
                if let image {
                    Image(nsImage: image)
                        .resizable()
                        .scaledToFit()
                        .padding(20)
                        .accessibilityLabel(L10n.string("ui.ba8b49f3fd10b338"))
                } else {
                    ProgressView()
                        .controlSize(.large)
                        .accessibilityLabel(L10n.string("ui.facec40ad268aefe"))
                }
            }
            .fillsAvailableContentArea()
            .background(MacAppearancePalette(scheme: scheme, increasedContrast: contrast == .increased).previewCanvas)
        }
        .frame(minWidth: 720, idealWidth: 960, minHeight: 520, idealHeight: 720)
    }
}

struct ForwardMessagesSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let messageIDs: Set<String>
    let onComplete: () -> Void
    @State private var selectedConversationIDs: Set<String> = []
    @State private var selectedUserIDs: Set<String> = []
    @State private var searchText = ""
    @State private var forwardErrorMessage: String?

    private var conversationCandidates: [ChatConversation] {
        model.conversations.filter { conversation in
            guard conversation.id != model.selectedConversationID else { return false }
            let query = normalizedSearchText
            return query.isEmpty
                || conversation.title.localizedCaseInsensitiveContains(query)
        }
    }

    private var contactCandidates: [ChatUser] {
        let existingDirectUserIDs = Set(
            model.conversations
                .filter { $0.kind == .direct }
                .flatMap(\.memberIDs)
        )
        return model.users.filter { user in
            guard user.isCurrentUser != true,
                  user.id != model.currentUserID,
                  !user.isDisabled,
                  !existingDirectUserIDs.contains(user.id) else {
                return false
            }
            return normalizedSearchText.isEmpty
                || user.displayName.localizedCaseInsensitiveContains(normalizedSearchText)
                || user.id.localizedCaseInsensitiveContains(normalizedSearchText)
        }
    }

    private var normalizedSearchText: String {
        searchText.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var selectedTargetCount: Int {
        selectedConversationIDs.count + selectedUserIDs.count
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("ui.119f4645f840e0f0"))
                        .font(.title2.bold())
                    Text(L10n.string("ui.5515ea66b67846d1", String(describing: messageIDs.count)))
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
            Divider()

            TextField(L10n.string("ui.404de5b870b3e6a2"), text: $searchText)
                .textFieldStyle(.roundedBorder)
                .padding(.horizontal, 20)
                .padding(.vertical, 12)

            if conversationCandidates.isEmpty, contactCandidates.isEmpty {
                ContentUnavailableView(
                    normalizedSearchText.isEmpty ? L10n.string("ui.9e060cfc78fbe2a5") : L10n.string("ui.c4132456f663ee3b"),
                    systemImage: normalizedSearchText.isEmpty ? "person.2.slash" : "magnifyingglass",
                    description: Text(normalizedSearchText.isEmpty ? L10n.string("ui.38c00260f7d51dda") : L10n.string("ui.5a7c1c3bbad8e5a8"))
                )
                .fillsAvailableContentArea()
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 4) {
                        if !conversationCandidates.isEmpty {
                            recipientSectionTitle(L10n.string("ui.fe4bfec108f7cd07"))
                            ForEach(conversationCandidates) { conversation in
                                recipientButton(
                                    title: conversation.title,
                                    subtitle: model.memberSummary(for: conversation),
                                    systemImage: conversation.kind == .group
                                        ? "person.2.fill"
                                        : "person.crop.circle.fill",
                                    isSelected: selectedConversationIDs.contains(conversation.id)
                                ) {
                                    toggleConversationSelection(conversation.id)
                                }
                            }
                        }

                        if !contactCandidates.isEmpty {
                            recipientSectionTitle(L10n.string("ui.3303b56982a00fd1"))
                                .padding(.top, conversationCandidates.isEmpty ? 0 : 10)
                            ForEach(contactCandidates) { user in
                                recipientButton(
                                    title: user.displayName,
                                    subtitle: L10n.string("ui.4da59d59da8a6a6d"),
                                    systemImage: "person.crop.circle.badge.plus",
                                    isSelected: selectedUserIDs.contains(user.id)
                                ) {
                                    toggleUserSelection(user.id)
                                }
                            }
                        }
                    }
                    .padding(.horizontal, 12)
                    .padding(.bottom, 12)
                }
            }

            if let forwardErrorMessage {
                Label(forwardErrorMessage, systemImage: "exclamationmark.circle.fill")
                    .font(.callout)
                    .foregroundStyle(.red)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 20)
                    .padding(.vertical, 8)
            }

            Divider()

            HStack {
                Text(selectedTargetCount == 0
                    ? L10n.string("ui.4b7a63cb61fc5c74")
                    : L10n.string("ui.2b1630ff83287eb8", String(describing: selectedTargetCount)))
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button {
                    Task {
                        forwardErrorMessage = nil
                        let succeeded = await model.forwardMessages(
                            ids: messageIDs,
                            to: selectedConversationIDs,
                            newDirectUserIDs: selectedUserIDs
                        )
                        if succeeded {
                            onComplete()
                            dismiss()
                        } else {
                            forwardErrorMessage = model.statusMessage
                                ?? L10n.string("ui.b72286c6d758db40")
                        }
                    }
                } label: {
                    if model.isPerformingAction {
                        ProgressView()
                            .controlSize(.small)
                    } else {
                        Label(L10n.string("ui.02107ba378e21710"), systemImage: "arrowshape.turn.up.right")
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(selectedTargetCount == 0 || model.isPerformingAction)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 480, idealWidth: 520, minHeight: 480, idealHeight: 600)
        .background(MacGlassSurface(role: .sidebar))
    }

    private func recipientSectionTitle(_ title: String) -> some View {
        Text(title)
            .font(.caption.weight(.semibold))
            .foregroundStyle(.secondary)
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .accessibilityAddTraits(.isHeader)
    }

    private func recipientButton(
        title: String,
        subtitle: String,
        systemImage: String,
        isSelected: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Image(systemName: systemImage)
                    .font(.title3)
                    .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                    .frame(width: 30, height: 30)
                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.body.weight(.medium))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    Text(subtitle)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                Spacer()
                Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                    .font(.title3)
                    .foregroundStyle(isSelected ? Color.accentColor : Color.secondary)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 9)
            .contentShape(Rectangle())
            .background(MacSelectionSurface(isSelected: isSelected, cornerRadius: 9))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(
            L10n.string(
                "chat.target.accessibility",
                title,
                subtitle,
                isSelected ? L10n.string("selection.selected") : L10n.string("selection.not_selected")
            )
        )
        .accessibilityValue(isSelected ? L10n.string("ui.3f4ebc4aad9793b6") : L10n.string("ui.1182c5454f113db5"))
    }

    private func toggleConversationSelection(_ id: String) {
        if selectedConversationIDs.contains(id) {
            selectedConversationIDs.remove(id)
        } else {
            selectedConversationIDs.insert(id)
        }
    }

    private func toggleUserSelection(_ id: String) {
        if selectedUserIDs.contains(id) {
            selectedUserIDs.remove(id)
        } else {
            selectedUserIDs.insert(id)
        }
    }
}

struct GroupMembersSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation

    var body: some View {
        VStack(spacing: 0) {
            sheetHeader(
                title: L10n.string("ui.9d8692671d208b74"),
                subtitle: L10n.string("ui.11d084f57f81c408", String(describing: conversation.title), String(describing: model.conversationMembers.count))
            )
            Divider()

            if model.isLoadingConversationMembers {
                ProgressView(L10n.string("ui.82c870073f68d0ca"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = model.conversationMemberLoadError {
                retryState(
                    title: L10n.string("ui.2237485372f84189"),
                    message: error,
                    systemImage: "person.2.slash"
                ) {
                    Task { await model.loadConversationMembers() }
                }
            } else if model.conversationMembers.isEmpty {
                ContentUnavailableView(
                    L10n.string("ui.2b66ff22025ce6d0"),
                    systemImage: "person.2",
                    description: Text(L10n.string("ui.11cf9b18b7bf28d2"))
                )
                .fillsAvailableContentArea()
            } else {
                List(model.conversationMembers) { member in
                    HStack(spacing: 12) {
                        ChatAvatar(name: member.displayName, imageData: member.avatarData, size: 32)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(member.displayName)
                                .font(.body.weight(.medium))
                            if member.isCurrentUser == true {
                                Text(L10n.string("ui.a0c7716669b5ded0"))
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                        }
                        Spacer()
                        if member.isDisabled {
                            Text(L10n.string("ui.a8c3698b5b8c485d"))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                    .padding(.vertical, 4)
                }
            }
        }
        .frame(minWidth: 460, minHeight: 420)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await model.loadConversationMembers() }
    }

    private func sheetHeader(title: String, subtitle: String) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: 3) {
                Text(title)
                    .font(.title2.bold())
                Text(subtitle)
                    .font(.callout)
                    .foregroundStyle(.secondary)
            }
            Spacer()
            Button(L10n.string("ui.c0b3fbff51ccc40b")) { dismiss() }
                .keyboardShortcut(.cancelAction)
        }
        .padding(16)
        .buttonStyle(MacToolbarButtonStyle())
        .background(MacGlassSurface(role: .toolbar))
    }

    private func retryState(
        title: String,
        message: String,
        systemImage: String,
        action: @escaping () -> Void
    ) -> some View {
        ContentUnavailableView {
            Label(title, systemImage: systemImage)
        } description: {
            Text(message)
        } actions: {
            Button(L10n.string("ui.b8784c8dd5636ff2"), action: action)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

struct PinnedMessagesSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("chat.pinned.title"))
                        .font(.title2.bold())
                    Text(conversation.title)
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.c0b3fbff51ccc40b")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
            Divider()

            if model.isLoadingPinnedMessages {
                ProgressView(L10n.string("ui.45cfae641f1cd044"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = model.pinnedMessageLoadError {
                ContentUnavailableView {
                    Label(L10n.string("chat.pinned.loadFailed"), systemImage: "pin.slash")
                } description: {
                    Text(error)
                } actions: {
                    Button(L10n.string("ui.b8784c8dd5636ff2")) {
                        Task { await model.loadPinnedMessages() }
                    }
                }
                .fillsAvailableContentArea()
            } else if model.pinnedMessages.isEmpty {
                ContentUnavailableView(
                    L10n.string("chat.pinned.empty"),
                    systemImage: "pin",
                    description: Text(L10n.string("chat.pinned.empty.description"))
                )
                .fillsAvailableContentArea()
            } else {
                List(model.pinnedMessages) { message in
                    HStack(alignment: .top, spacing: 12) {
                        Image(systemName: "pin.fill")
                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                            .frame(width: 24)
                            .accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(messageSummary(message))
                                .lineLimit(3)
                            HStack(spacing: 6) {
                                Text(message.senderDisplayName ?? model.displayName(for: message.senderID) ?? L10n.string("ui.9d8692671d208b74"))
                                if let pinnedAt = message.pinnedAt {
                                    Text("·")
                                    Text(Self.formatter.string(from: pinnedAt))
                                }
                            }
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if model.canPin(message) { Button {
                            Task {
                                _ = await model.setMessagePinned(message, isPinned: false)
                            }
                        } label: {
                            Label(L10n.string("ui.02bf53bf7b24aff8"), systemImage: "pin.slash")
                                .labelStyle(.iconOnly)
                                .frame(width: 28, height: 28)
                        }
                        .buttonStyle(.borderless)
                        .help(L10n.string("ui.02bf53bf7b24aff8"))
                        .accessibilityLabel(L10n.string("ui.02bf53bf7b24aff8"))
                        .disabled(model.isPerformingAction) }
                    }
                    .padding(.vertical, 5)
                }
            }
        }
        .frame(minWidth: 520, minHeight: 420)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await model.loadPinnedMessages() }
    }

    private func messageSummary(_ message: ChatMessage) -> String {
        if let text = message.text?.trimmingCharacters(in: .whitespacesAndNewlines),
           !text.isEmpty {
            return text
        }
        if let attachment = message.attachments.first {
            return L10n.string("ui.b04b74f55264f515", String(describing: attachment.fileName))
        }
        return L10n.string("ui.ea0959a31f383a54")
    }

    private static var formatter: DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter
    }
}

struct ScheduledMessageComposerSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation
    @State private var text = ""
    @State private var sendAt = Date().addingTimeInterval(3_600)

    private var isResuming: Bool { model.pendingScheduledMessage(for: conversation.id) != nil }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("ui.33e4b16591ac7cba"))
                        .font(.title2.bold())
                    Text(L10n.string("ui.21fd7ed36d3cd598", String(describing: conversation.title)))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    TextField(L10n.string("ui.387278213e791913"), text: $text, axis: .vertical)
                        .lineLimit(3...8)
                        .textFieldStyle(.roundedBorder)

                    DatePicker(
                        L10n.string("ui.4b474d377140ad84"),
                        selection: $sendAt,
                        in: Date()...,
                        displayedComponents: [.date, .hourAndMinute]
                    )
                    .datePickerStyle(.field)

                    Text(L10n.string("ui.8eab5ec981463240"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                .padding(20)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .disabled(isResuming || model.isPerformingAction)

            HStack {
                Spacer()
                Button {
                    Task {
                        if isResuming { await model.loadScheduledMessages() }
                        guard model.selectedConversationID == conversation.id else { return }
                        if await model.createScheduledMessage(text: text, sendAt: sendAt) {
                            dismiss()
                        }
                    }
                } label: {
                    if model.isPerformingAction {
                        ProgressView().controlSize(.small)
                    } else {
                        Text(L10n.string(isResuming ? "chat.send.check" : "ui.5246400327a69731"))
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(
                    text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                        || (!isResuming && sendAt <= Date())
                        || model.isPerformingAction
                )
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 460, minHeight: 300)
        .background(MacGlassSurface(role: .sidebar))
        .macOperationOverlay {
            if model.statusIsError, let message = model.statusMessage {
                MacOperationFeedback(message: message, isError: true, onDismiss: model.clearStatus)
            }
        }
        .onAppear {
            if let draft = model.pendingScheduledMessage(for: conversation.id) {
                text = draft.text
                sendAt = draft.sendAt
            }
        }
    }
}

struct ScheduledMessageListSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    @State private var pendingDeletion: ChatScheduledMessage?

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string("ui.582feae291691f33"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.c0b3fbff51ccc40b")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
            Divider()

            if model.isLoadingScheduledMessages {
                ProgressView(L10n.string("ui.9ccea420a6e6866f"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = model.scheduledMessageLoadError {
                ContentUnavailableView {
                    Label(L10n.string("ui.e9a0f7a382024630"), systemImage: "clock.badge.exclamationmark")
                } description: {
                    Text(error)
                } actions: {
                    Button(L10n.string("ui.b8784c8dd5636ff2")) {
                        Task { await model.loadScheduledMessages() }
                    }
                }
                .fillsAvailableContentArea()
            } else if model.scheduledMessages.isEmpty {
                ContentUnavailableView(
                    L10n.string("ui.ed8995abb028578c"),
                    systemImage: "clock",
                    description: Text(L10n.string("ui.9b05e363d99f9af4"))
                )
                .fillsAvailableContentArea()
            } else {
                List(model.scheduledMessages) { scheduled in
                    HStack(spacing: 12) {
                        Image(systemName: "clock.badge.checkmark")
                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                            .accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(scheduled.text)
                                .lineLimit(2)
                            Text(Self.formatter.string(from: scheduled.sendAt))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button(role: .destructive) {
                            pendingDeletion = scheduled
                        } label: {
                            Label(L10n.string("ui.4a9551f5bd002309"), systemImage: "xmark.circle")
                                .labelStyle(.iconOnly)
                                .frame(width: 28, height: 28)
                        }
                        .buttonStyle(.borderless)
                        .help(L10n.string("ui.4a9551f5bd002309"))
                        .accessibilityLabel(L10n.string("ui.4a9551f5bd002309"))
                        .disabled(model.isPerformingAction)
                    }
                    .padding(.vertical, 4)
                }
            }
        }
        .frame(minWidth: 520, minHeight: 360)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await model.loadScheduledMessages() }
        .alert(L10n.string("ui.a4b22aa18e0da772"), isPresented: Binding(
            get: { pendingDeletion != nil },
            set: { if !$0 { pendingDeletion = nil } }
        )) {
            Button(L10n.string("ui.36745810fb80f3eb"), role: .cancel) { pendingDeletion = nil }
            Button(L10n.string("ui.554bfa5fa81c82cb"), role: .destructive) {
                guard let scheduled = pendingDeletion else { return }
                pendingDeletion = nil
                Task { _ = await model.deleteScheduledMessage(id: scheduled.id) }
            }
        } message: {
            Text(L10n.string("ui.25a625319ec21c9b"))
        }
    }

    private static var formatter: DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter
    }
}

struct ReminderEditorSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let message: ChatMessage
    @State private var remindAt = Date().addingTimeInterval(3_600)

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(model.reminder(for: message.id) == nil ? L10n.string("ui.b505f2e67d2915cf") : L10n.string("ui.a1515bb44f9169e6"))
                        .font(.title2.bold())
                    Text(message.text?.isEmpty == false ? message.text! : L10n.string("ui.402c881d6d0b5320"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(2)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    DatePicker(
                        L10n.string("ui.98b552661af4ee50"),
                        selection: $remindAt,
                        in: Date()...,
                        displayedComponents: [.date, .hourAndMinute]
                    )
                    .datePickerStyle(.field)

                }
                .padding(20)
                .frame(maxWidth: .infinity, alignment: .leading)
            }

            HStack {
                if model.reminder(for: message.id) != nil {
                    Button(L10n.string("ui.74b01f2e5a7e5b67"), role: .destructive) {
                        Task {
                            if await model.deleteReminder(messageID: message.id) {
                                dismiss()
                            }
                        }
                    }
                    .disabled(model.isPerformingAction)
                }
                Spacer()
                Button {
                    Task {
                        if await model.setReminder(messageID: message.id, remindAt: remindAt) {
                            dismiss()
                        }
                    }
                } label: {
                    if model.isPerformingAction {
                        ProgressView().controlSize(.small)
                    } else {
                        Text(L10n.string("ui.e1be3a5c3ec6c09b"))
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(remindAt <= Date() || model.isPerformingAction)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 420, minHeight: 220)
        .background(MacGlassSurface(role: .sidebar))
        .onAppear {
            if let existing = model.reminder(for: message.id) {
                remindAt = max(existing.remindAt, Date().addingTimeInterval(60))
            }
        }
    }
}

struct ReminderListSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    @State private var pendingDeletion: ChatReminder?

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string("ui.03671d6ddf237f70"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.c0b3fbff51ccc40b")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(16)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))
            Divider()

            if model.isLoadingReminders {
                ProgressView(L10n.string("ui.482e8b32018b86a4"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = model.reminderLoadError {
                ContentUnavailableView {
                    Label(L10n.string("ui.db9f66b5649c8570"), systemImage: "bell.slash")
                } description: {
                    Text(error)
                } actions: {
                    Button(L10n.string("ui.b8784c8dd5636ff2")) {
                        Task { await model.loadReminders() }
                    }
                }
                .fillsAvailableContentArea()
            } else if model.reminders.isEmpty {
                ContentUnavailableView(
                    L10n.string("ui.b95a48f81673658c"),
                    systemImage: "bell.slash",
                    description: Text(L10n.string("ui.a6e6b58600449352"))
                )
                .fillsAvailableContentArea()
            } else {
                List(model.reminders) { reminder in
                    HStack(spacing: 12) {
                        Image(systemName: "bell.fill")
                            .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                            .accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(messageSummary(for: reminder))
                                .lineLimit(2)
                            Text(Self.formatter.string(from: reminder.remindAt))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button(role: .destructive) {
                            pendingDeletion = reminder
                        } label: {
                            Label(L10n.string("ui.f3b07169f705a135"), systemImage: "bell.slash")
                                .labelStyle(.iconOnly)
                                .frame(width: 28, height: 28)
                        }
                        .buttonStyle(.borderless)
                        .help(L10n.string("ui.f3b07169f705a135"))
                        .accessibilityLabel(L10n.string("ui.f3b07169f705a135"))
                        .disabled(model.isPerformingAction)
                    }
                    .padding(.vertical, 4)
                }
            }
        }
        .frame(minWidth: 500, minHeight: 360)
        .macThemedScrollContent()
        .background(MacGlassSurface(role: .sidebar))
        .task { await model.loadReminders() }
        .alert(L10n.string("ui.b755927d881bc4f6"), isPresented: Binding(
            get: { pendingDeletion != nil },
            set: { if !$0 { pendingDeletion = nil } }
        )) {
            Button(L10n.string("ui.b4c72ea3ea038146"), role: .cancel) { pendingDeletion = nil }
            Button(L10n.string("ui.f3b07169f705a135"), role: .destructive) {
                guard let reminder = pendingDeletion else { return }
                pendingDeletion = nil
                Task { _ = await model.deleteReminder(messageID: reminder.messageID) }
            }
        } message: {
            Text(L10n.string("ui.00e7cde017aeb344"))
        }
    }

    private func messageSummary(for reminder: ChatReminder) -> String {
        guard let message = model.messages.first(where: { $0.id == reminder.messageID }) else {
            return L10n.string("ui.b8c17ea4bc20f1ae")
        }
        return message.text?.isEmpty == false
            ? message.text!
            : message.attachments.first?.fileName ?? L10n.string("ui.b8c17ea4bc20f1ae")
    }

    private static var formatter: DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter
    }
}

struct CreatePollSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation
    @State private var question = ""
    @State private var options = ["", ""]
    @State private var allowsMultipleSelection = false
    @State private var isAnonymous = false
    @State private var allowsAddingOptions = false
    @State private var hasDeadline = false
    @State private var closesAt = Date().addingTimeInterval(3600 * 24)
    @FocusState private var focusedField: Int?

    private var isResuming: Bool { model.pendingPollDraft(for: conversation.id) != nil }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("ui.54f9e511a851c7da"))
                        .font(.title2.bold())
                    Text(L10n.string("ui.21fd7ed36d3cd598", String(describing: conversation.title)))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(20)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    TextField(L10n.string("ui.9717eea92267e626"), text: $question, axis: .vertical)
                        .lineLimit(1...3)
                        .textFieldStyle(.roundedBorder)

                    VStack(alignment: .leading, spacing: 8) {
                        Text(L10n.string("ui.bb7486f4410fd370"))
                            .font(.headline)
                        ForEach(options.indices, id: \.self) { index in
                            HStack {
                                TextField(L10n.string("ui.042274cf3d451290", String(describing: index + 1)), text: $options[index])
                                    .focused($focusedField, equals: index)
                                if options.count > 2 {
                                    Button {
                                        options.remove(at: index)
                                    } label: {
                                        Label(L10n.string("ui.c484cd17875d55d1", String(describing: index + 1)), systemImage: "minus.circle")
                                            .labelStyle(.iconOnly)
                                    }
                                    .buttonStyle(.borderless)
                                }
                            }
                        }
                        if options.count < 10 {
                            Button {
                                options.append("")
                                focusedField = options.count - 1
                            } label: {
                                Label(L10n.string("ui.d063937855cf99a7"), systemImage: "plus.circle")
                            }
                            .buttonStyle(.borderless)
                        }
                    }

                    Toggle(L10n.string("ui.1fddd507a67e1366"), isOn: $allowsMultipleSelection)
                    Toggle(L10n.string("ui.55edffe99178b192"), isOn: $isAnonymous)
                    Toggle(L10n.string("chat.poll.allowAddOption"), isOn: $allowsAddingOptions)
                    Toggle(L10n.string("chat.poll.setDeadline"), isOn: $hasDeadline)
                    if hasDeadline {
                        DatePicker(
                            L10n.string("chat.poll.deadline"),
                            selection: $closesAt,
                            in: Date().addingTimeInterval(60)...,
                            displayedComponents: [.date, .hourAndMinute]
                        )
                    }
                }
                .padding(20)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .disabled(isResuming || model.isPerformingAction)


            HStack {
                Text(L10n.string("ui.83abddba8f54950a"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                Button {
                    Task {
                        if isResuming { await model.refreshCurrentConversation() }
                        guard model.selectedConversationID == conversation.id else { return }
                        if await model.createPoll(
                            question: question,
                            options: options,
                            allowsMultipleSelection: allowsMultipleSelection,
                            isAnonymous: isAnonymous,
                            allowsAddingOptions: allowsAddingOptions,
                            closesAt: hasDeadline ? closesAt : nil
                        ) {
                            dismiss()
                        }
                    }
                } label: {
                    if model.isPerformingAction {
                        ProgressView().controlSize(.small)
                    } else {
                        Text(L10n.string(isResuming ? "chat.send.check" : "ui.82c4fa27cdb5f875"))
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(!canSubmit || model.isPerformingAction)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 460, minHeight: 390)
        .background(MacGlassSurface(role: .sidebar))
        .macOperationOverlay {
            if model.statusIsError, let message = model.statusMessage {
                MacOperationFeedback(message: message, isError: true, onDismiss: model.clearStatus)
            }
        }
        .onAppear {
            if let draft = model.pendingPollDraft(for: conversation.id) {
                question = draft.question
                options = draft.options
                allowsMultipleSelection = draft.allowsMultipleSelection
                isAnonymous = draft.isAnonymous
                allowsAddingOptions = draft.allowsAddingOptions
                if let deadline = draft.closesAt {
                    hasDeadline = true
                    closesAt = deadline
                }
            }
        }
    }

    private var canSubmit: Bool {
        let normalizedQuestion = question.trimmingCharacters(in: .whitespacesAndNewlines)
        let normalizedOptions = options
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        let canonical = normalizedOptions.map { $0.lowercased() }
        return !normalizedQuestion.isEmpty
            && normalizedOptions.count >= 2
            && Set(canonical).count == normalizedOptions.count
    }
}

/// 限制子视图最大宽度但保持其真实内容宽度，避免附属徽章与悬停操作条飘离气泡边缘。
private struct ChatMaxWidthLayout: Layout {
    let maxWidth: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        guard let subview = subviews.first else { return .zero }
        let clampedWidth = proposal.width.map { min($0, maxWidth) } ?? maxWidth
        return subview.sizeThatFits(ProposedViewSize(width: clampedWidth, height: proposal.height))
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        guard let subview = subviews.first else { return }
        subview.place(at: bounds.origin, proposal: ProposedViewSize(bounds.size))
    }
}

/// 聊天气泡方向性圆角：发送方收紧右下角、接收方收紧左下角，保持现代桌面聊天软件的视觉识别。
private func chatBubbleShape(isCurrentUser: Bool, cornerRadius: CGFloat = 16, tailRadius: CGFloat = 5) -> UnevenRoundedRectangle {
    UnevenRoundedRectangle(
        cornerRadii: RectangleCornerRadii(
            topLeading: cornerRadius,
            bottomLeading: isCurrentUser ? cornerRadius : tailRadius,
            bottomTrailing: isCurrentUser ? tailRadius : cornerRadius,
            topTrailing: cornerRadius
        ),
        style: .continuous
    )
}

private struct ChatMessageRow: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast
    let message: ChatMessage
    let users: [ChatUser]
    let isCurrentUser: Bool
    let showsSender: Bool
    let isGroupedWithPrevious: Bool
    let isSelectionMode: Bool
    let isSelected: Bool
    let isAwaitingConfirmation: Bool
    let failureMessage: String?
    let uploadProgress: Double?
    let downloadProgress: Double?
    let thumbnailData: Data?
    let canDownloadAttachments: Bool
    let canEdit: Bool
    let canForward: Bool
    let canPin: Bool
    let canRemind: Bool
    let hasReminder: Bool
    let canDelete: Bool
    let isPerformingAction: Bool
    let onCancel: () -> Void
    let onRetry: () -> Void
    let onCancelDownload: () -> Void
    let onLoadThumbnail: (ChatAttachment) -> Void
    let onPreviewImage: (ChatAttachment) -> Void
    let onSaveAttachment: (ChatAttachment) -> Void
    let onCopyText: (String) -> Void
    var onReply: (() -> Void)? = nil
    let onEdit: () -> Void
    let onForward: () -> Void
    let onToggleSelect: () -> Void
    let onTogglePin: () -> Void
    let onToggleStar: () -> Void
    let onRemind: () -> Void
    let onDelete: () -> Void
    var onVote: (() -> Void)? = nil
    var onPlayMedia: ((ChatAttachment) -> Void)? = nil
    var voicePlayback: ChatVoicePlayback? = nil
    @State private var isHovered = false
    @State private var isImageHovered = false

    private var palette: MacAppearancePalette {
        MacAppearancePalette(scheme: scheme, increasedContrast: contrast == .increased)
    }

    private var senderName: String {
        if isCurrentUser { return L10n.string("ui.a0c7716669b5ded0") }
        return message.senderDisplayName
            ?? users.first(where: { $0.id == message.senderID })?.displayName
            ?? L10n.string("ui.4b947c53d3a318fa", String(describing: message.senderID))
    }

    private var trimmedText: String {
        message.text?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }

    private var isPureImageMessage: Bool {
        trimmedText.isEmpty
            && message.poll == nil
            && message.attachments.count == 1
            && message.attachments[0].kind == .image
    }

    private var isCaptionedImageMessage: Bool {
        !trimmedText.isEmpty
            && message.poll == nil
            && message.attachments.count == 1
            && message.attachments[0].kind == .image
    }

    private var isPureVoiceMessage: Bool {
        trimmedText.isEmpty
            && message.poll == nil
            && message.attachments.count == 1
            && message.attachments[0].kind == .voice
    }

    private var isPureVideoMessage: Bool {
        trimmedText.isEmpty
            && message.poll == nil
            && message.attachments.count == 1
            && message.attachments[0].kind == .video
    }

    private var isPureFileMessage: Bool {
        trimmedText.isEmpty
            && message.poll == nil
            && message.attachments.count == 1
            && message.attachments[0].kind == .file
    }

    private var embedsTimestampOverlay: Bool {
        isPureImageMessage || isPureVideoMessage
    }

    private var hasText: Bool {
        !trimmedText.isEmpty
    }

    private var shouldShowHoverBar: Bool {
        isHovered && !isSelectionMode && message.deliveryState == .sent
    }

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            if isSelectionMode {
                Button(action: onToggleSelect) {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 18))
                        .foregroundStyle(isSelected ? Color.accentColor : Color.secondary.opacity(0.6))
                        .frame(width: 22, height: 32)
                }
                .buttonStyle(.plain)
                .disabled(!canForward && !canDelete)
                .accessibilityLabel(L10n.string(isSelected ? "ui.74966e20df2ea9fd" : "ui.b8b9e1bf1a8c4d99"))
            }

            if isCurrentUser {
                Spacer(minLength: 64)
            } else {
                avatarSlot
                    .padding(.top, 1)
            }

            VStack(alignment: isCurrentUser ? .trailing : .leading, spacing: 4) {
                if !isCurrentUser && !isGroupedWithPrevious && (showsSender || message.senderID == "unknown") {
                    Text(senderName)
                        .font(.system(size: 11.5, weight: .medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .padding(.leading, 2)
                }

                HStack(alignment: .bottom, spacing: 8) {
                    if isCurrentUser {
                        if shouldShowHoverBar {
                            hoverActionBar
                                .transition(.opacity)
                        } else if (isHovered && !embedsTimestampOverlay) || hasExternalStatusBadges {
                            compactStatusIndicators
                        }
                    }

                    ChatMaxWidthLayout(maxWidth: 440) {
                        bubbleContent
                    }

                    if !isCurrentUser {
                        if shouldShowHoverBar {
                            hoverActionBar
                                .transition(.opacity)
                        } else if (isHovered && !embedsTimestampOverlay) || hasExternalStatusBadges {
                            compactStatusIndicators
                        }
                    }
                }

                deliveryStatus

                if let onReply, message.deliveryState == .sent, let replyCount = message.replyCount, replyCount > 0 {
                    Button(action: onReply) {
                        HStack(spacing: 4) {
                            Image(systemName: "bubble.left.and.bubble.right")
                                .font(.system(size: 10.5))
                            Text(L10n.string("chat.thread.count", replyCount))
                                .font(.system(size: 11.5, weight: .medium))
                            Image(systemName: "chevron.right")
                                .font(.system(size: 9, weight: .semibold))
                        }
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                        .padding(.horizontal, 9)
                        .padding(.vertical, 3.5)
                        .background(Color.accentColor.opacity(0.10), in: Capsule())
                    }
                    .buttonStyle(.plain)
                    .padding(.top, 1)
                }
            }

            if !isCurrentUser {
                Spacer(minLength: 64)
            }
        }
        .frame(maxWidth: .infinity, alignment: isCurrentUser ? .trailing : .leading)
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(isSelected ? palette.selection : .clear)
        )
        .overlay {
            if isSelected {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(Color.accentColor.opacity(0.55), lineWidth: 1)
            }
        }
        .onHover { isHovered = $0 }
        .accessibilityElement(children: onReply == nil && onVote == nil && message.attachments.isEmpty && message.deliveryState == .sent ? .combine : .contain)
        .accessibilityLabel(
            L10n.string(
                "chat.message.accessibility",
                senderName,
                Self.fullDateTimeFormatter.string(from: message.sentAt),
                deliveryAccessibilityText
            )
        )
        .accessibilityValue(message.text ?? message.poll?.question ?? "")
        .accessibilityAddTraits(isSelected ? .isSelected : [])
    }

    @ViewBuilder
    private var avatarSlot: some View {
        if isGroupedWithPrevious {
            Color.clear
                .frame(width: 32, height: 1)
                .accessibilityHidden(true)
        } else {
            ChatAvatar(
                name: senderName,
                imageData: users.first(where: {
                    isCurrentUser ? $0.isCurrentUser == true : $0.id == message.senderID
                })?.avatarData,
                size: 32
            )
        }
    }

    private var hasExternalStatusBadges: Bool {
        if embedsTimestampOverlay {
            return message.editedAt != nil || message.isStarred || message.encryptionState == .unlocked
        }
        return message.editedAt != nil || message.isPinned || message.isStarred || message.encryptionState == .unlocked
    }

    private var compactStatusIndicators: some View {
        HStack(spacing: 4) {
            if message.encryptionState == .unlocked {
                Image(systemName: "lock.fill")
                    .font(.system(size: 9.5))
                    .accessibilityLabel(L10n.string("ui.aed642276d2b2cc9"))
            }
            if message.isStarred {
                Image(systemName: "star.fill")
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(.orange)
                    .accessibilityLabel(L10n.string("chat.star.star"))
            }
            if message.isPinned && !embedsTimestampOverlay {
                Image(systemName: "pin.fill")
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundStyle(.secondary)
                    .accessibilityLabel(L10n.string("ui.99728d0e0224c355"))
            }
            if message.editedAt != nil {
                Text(L10n.string("chat.edit.edited"))
                    .font(.system(size: 10))
            }
            if isHovered && !embedsTimestampOverlay {
                Text(ChatTimeFormat.shortTimeString(from: message.sentAt))
                    .font(.system(size: 10.5))
                    .monospacedDigit()
            }
        }
        .foregroundStyle(.tertiary)
        .padding(.bottom, 3)
    }

    private var hoverActionBar: some View {
        HStack(spacing: 2) {
            if let text = message.text, hasText {
                hoverBarButton(systemImage: "doc.on.doc", help: L10n.string("ios.chat.action.copy")) {
                    onCopyText(text)
                }
            }
            if let onReply {
                hoverBarButton(systemImage: "arrowshape.turn.up.left", help: L10n.string("chat.thread.reply"), action: onReply)
            }
            if canForward {
                hoverBarButton(systemImage: "arrowshape.turn.up.right", help: L10n.string("ui.31e2b7f36595d8a5"), isDisabled: isPerformingAction, action: onForward)
            }
            if canPin {
                hoverBarButton(
                    systemImage: message.isPinned ? "pin.slash" : "pin",
                    help: L10n.string(message.isPinned ? "ui.02bf53bf7b24aff8" : "ui.9948214d915ca840"),
                    isDisabled: isPerformingAction,
                    action: onTogglePin
                )
            }
            hoverBarButton(
                systemImage: message.isStarred ? "star.fill" : "star",
                help: L10n.string(message.isStarred ? "chat.star.unstar" : "chat.star.star"),
                isDisabled: isPerformingAction,
                action: onToggleStar
            )
            Menu {
                if canEdit {
                    Button(L10n.string("chat.edit.action"), systemImage: "pencil", action: onEdit)
                        .disabled(isPerformingAction)
                }
                if canRemind {
                    Button {
                        onRemind()
                    } label: {
                        Label(
                            L10n.string(hasReminder ? "ui.908ae6359d3ff66e" : "ui.d6171a625a79e798"),
                            systemImage: "bell"
                        )
                    }
                    .disabled(isPerformingAction)
                }
                if let attachment = message.attachments.first, canDownloadAttachments {
                    if attachment.kind == .image {
                        Button {
                            onPreviewImage(attachment)
                        } label: {
                            Label(L10n.string("ui.de078ce976cebdbd"), systemImage: "photo")
                        }
                    }
                    Button {
                        onSaveAttachment(attachment)
                    } label: {
                        Label(L10n.string("ui.f0ab22db233be1f5"), systemImage: "square.and.arrow.down")
                    }
                }
                if canForward {
                    Button(L10n.string("chat.action.select"), systemImage: "checklist", action: onToggleSelect)
                }
                if canDelete {
                    Divider()
                    Button(role: .destructive, action: onDelete) {
                        Label(L10n.string("ui.053d6b4dd1f3b718"), systemImage: "trash")
                    }
                    .disabled(isPerformingAction)
                }
            } label: {
                Image(systemName: "ellipsis")
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(.secondary)
                    .frame(width: 24, height: 24)
                    .contentShape(Rectangle())
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help(L10n.string("chat.action.more"))
            .accessibilityLabel(L10n.string("chat.action.more"))
        }
        .padding(.horizontal, 5)
        .padding(.vertical, 3)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .stroke(Color.primary.opacity(0.10), lineWidth: 0.5)
        )
        .shadow(color: .black.opacity(0.10), radius: 4, y: 1)
    }

    private func hoverBarButton(
        systemImage: String,
        help: String,
        isDisabled: Bool = false,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            Image(systemName: systemImage)
                .font(.system(size: 11.5, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: 24, height: 24)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(isDisabled)
        .help(help)
        .accessibilityLabel(help)
    }

    @ViewBuilder
    private var bubbleContent: some View {
        if isPureImageMessage, let imageAttachment = message.attachments.first {
            standaloneImageBubble(imageAttachment)
        } else if isCaptionedImageMessage, let imageAttachment = message.attachments.first {
            captionedImageBubble(imageAttachment, caption: trimmedText)
        } else if isPureVoiceMessage, let voiceAttachment = message.attachments.first {
            standaloneVoiceBubble(voiceAttachment)
        } else if isPureVideoMessage, let videoAttachment = message.attachments.first {
            standaloneVideoBubble(videoAttachment)
        } else if isPureFileMessage, let fileAttachment = message.attachments.first {
            standaloneFileCard(fileAttachment)
        } else if let poll = message.poll {
            pollBubble(poll)
        } else {
            standardBubble
        }
    }

    /// 现代聊天图片尺寸算法：保留横竖图自然观感，对超长截图/超宽全景图做柔和裁剪避免缩成细条。
    private func chatImageMetrics(for image: NSImage) -> (size: CGSize, cropsToFill: Bool) {
        let rawWidth = max(image.size.width, 1)
        let rawHeight = max(image.size.height, 1)
        let rawRatio = rawWidth / rawHeight
        let clampedRatio = min(max(rawRatio, 0.58), 1.95)
        let cropsToFill = abs(rawRatio - clampedRatio) > 0.04

        let maxW: CGFloat
        let maxH: CGFloat
        if clampedRatio >= 1.15 {
            maxW = 320
            maxH = 236
        } else if clampedRatio <= 0.85 {
            maxW = 244
            maxH = 328
        } else {
            maxW = 264
            maxH = 264
        }

        var width = maxW
        var height = width / clampedRatio
        if height > maxH {
            height = maxH
            width = height * clampedRatio
        }
        width = max(width, 136).rounded()
        height = max(height, 112).rounded()
        return (CGSize(width: width, height: height), cropsToFill)
    }

    @ViewBuilder
    private func mediaImageCanvas(_ attachment: ChatAttachment, fixedWidth: CGFloat? = nil) -> some View {
        if canDownloadAttachments, let thumbnailData, let image = NSImage(data: thumbnailData) {
            let metrics = chatImageMetrics(for: image)
            let displaySize: CGSize = {
                guard let fixedWidth else { return metrics.size }
                let ratio = metrics.size.width / max(metrics.size.height, 1)
                return CGSize(width: fixedWidth, height: min(max(fixedWidth / ratio, 130), 260).rounded())
            }()
            Button {
                onPreviewImage(attachment)
            } label: {
                Group {
                    if metrics.cropsToFill || fixedWidth != nil {
                        Image(nsImage: image)
                            .resizable()
                            .scaledToFill()
                    } else {
                        Image(nsImage: image)
                            .resizable()
                            .scaledToFit()
                    }
                }
                .frame(width: displaySize.width, height: displaySize.height)
                .clipped()
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(L10n.string("ui.e201b318efc4814d", String(describing: attachment.fileName)))
            .accessibilityLabel(L10n.string("ui.d4c051bc4e2432c0", String(describing: attachment.fileName)))
        } else {
            let width = fixedWidth ?? 228
            let height: CGFloat = 166
            ZStack {
                LinearGradient(
                    colors: scheme == .dark
                        ? [Color(red: 0.16, green: 0.20, blue: 0.25), Color(red: 0.13, green: 0.16, blue: 0.21)]
                        : [Color(red: 0.90, green: 0.93, blue: 0.96), Color(red: 0.85, green: 0.89, blue: 0.94)],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
                if canDownloadAttachments {
                    ProgressView()
                        .controlSize(.small)
                        .padding(12)
                        .background(.ultraThinMaterial, in: Circle())
                } else {
                    Image(systemName: "photo")
                        .font(.system(size: 24, weight: .medium))
                        .foregroundStyle(.secondary)
                }
            }
            .frame(width: width, height: height)
        }
    }

    private func mediaTimeBadge(showPin: Bool = true) -> some View {
        HStack(spacing: 4) {
            if showPin && message.isPinned {
                Image(systemName: "pin.fill")
                    .font(.system(size: 9, weight: .semibold))
                    .accessibilityLabel(L10n.string("ui.99728d0e0224c355"))
            }
            Text(ChatTimeFormat.shortTimeString(from: message.sentAt))
                .font(.system(size: 10.5, weight: .semibold))
                .monospacedDigit()
        }
        .foregroundStyle(Color.white.opacity(0.95))
        .padding(.horizontal, 7)
        .padding(.vertical, 3)
        .background(Color.black.opacity(0.48), in: Capsule())
    }

    private func mediaHoverActions(_ attachment: ChatAttachment, showPreview: Bool) -> some View {
        HStack(spacing: 2) {
            if showPreview {
                Button {
                    onPreviewImage(attachment)
                } label: {
                    Image(systemName: "arrow.up.left.and.arrow.down.right")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 26, height: 26)
                        .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .help(L10n.string("ui.de078ce976cebdbd"))
                .accessibilityLabel(L10n.string("ui.de078ce976cebdbd"))
            }
            Button {
                onSaveAttachment(attachment)
            } label: {
                Image(systemName: "arrow.down.to.line")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 26, height: 26)
                    .contentShape(Circle())
            }
            .buttonStyle(.plain)
            .help(L10n.string("ui.a985840bfc1565dd"))
            .accessibilityLabel(L10n.string("ui.a985840bfc1565dd"))
        }
        .padding(.horizontal, 4)
        .padding(.vertical, 3)
        .background(Color.black.opacity(0.56), in: Capsule())
        .overlay(Capsule().stroke(Color.white.opacity(0.18), lineWidth: 0.5))
    }

    @ViewBuilder
    private var mediaDownloadProgressOverlay: some View {
        if let downloadProgress {
            HStack(spacing: 8) {
                ProgressView(value: downloadProgress)
                    .progressViewStyle(.linear)
                    .tint(.white)
                    .accessibilityLabel(L10n.string("ui.78be84b1df57bc4e"))
                    .accessibilityValue("\(Int((downloadProgress * 100).rounded()))%")
                Button(L10n.string("ui.2cd0f3be8738a86c"), action: onCancelDownload)
                    .buttonStyle(.plain)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.white)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(Color.black.opacity(0.68), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .padding(8)
        }
    }

    private func standaloneImageBubble(_ attachment: ChatAttachment) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 16, tailRadius: 5)
        return ZStack {
            mediaImageCanvas(attachment)
        }
        .clipShape(shape)
        .overlay(
            shape.stroke(
                scheme == .dark ? Color.white.opacity(0.14) : Color.black.opacity(0.08),
                lineWidth: 0.75
            )
        )
        .overlay(alignment: .topTrailing) {
            if canDownloadAttachments && isImageHovered && downloadProgress == nil {
                mediaHoverActions(attachment, showPreview: thumbnailData != nil)
                    .padding(8)
                    .transition(.opacity)
            }
        }
        .overlay(alignment: .bottomTrailing) {
            if downloadProgress != nil {
                mediaDownloadProgressOverlay
            } else {
                mediaTimeBadge()
                    .padding(8)
            }
        }
        .shadow(
            color: Color.black.opacity(scheme == .dark ? 0.28 : 0.11),
            radius: 8,
            y: 2
        )
        .animation(.easeInOut(duration: 0.14), value: isImageHovered)
        .onHover { isImageHovered = $0 }
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
        .task(id: message.id) {
            if canDownloadAttachments, thumbnailData == nil {
                onLoadThumbnail(attachment)
            }
        }
    }

    private func captionedImageWidth() -> CGFloat {
        if canDownloadAttachments, let thumbnailData, let image = NSImage(data: thumbnailData) {
            let metrics = chatImageMetrics(for: image)
            return min(max(metrics.size.width, 232), 308)
        }
        return 252
    }

    private func captionedImageBubble(_ attachment: ChatAttachment, caption: String) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 16, tailRadius: 5)
        let cardWidth = captionedImageWidth()
        return VStack(alignment: .leading, spacing: 0) {
            ZStack {
                mediaImageCanvas(attachment, fixedWidth: cardWidth)
            }
            .overlay(alignment: .topTrailing) {
                if canDownloadAttachments && isImageHovered && downloadProgress == nil {
                    mediaHoverActions(attachment, showPreview: thumbnailData != nil)
                        .padding(8)
                }
            }
            .overlay(alignment: .bottom) {
                mediaDownloadProgressOverlay
            }
            .onHover { isImageHovered = $0 }

            HStack(alignment: .bottom, spacing: 8) {
                Text(caption)
                    .font(.system(size: 13.5))
                    .foregroundStyle(isCurrentUser ? Color.white : Color.primary)
                    .textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 4)
                Text(ChatTimeFormat.shortTimeString(from: message.sentAt))
                    .font(.system(size: 10.5))
                    .monospacedDigit()
                    .foregroundStyle(isCurrentUser ? Color.white.opacity(0.75) : Color.secondary)
                    .fixedSize()
            }
            .padding(.horizontal, 13)
            .padding(.vertical, 10)
        }
        .frame(width: cardWidth, alignment: .leading)
        .background(isCurrentUser ? palette.accentFill : palette.card)
        .clipShape(shape)
        .overlay {
            shape.stroke(
                isCurrentUser
                    ? Color.white.opacity(scheme == .dark ? 0.12 : 0.08)
                    : palette.separator,
                lineWidth: 0.75
            )
        }
        .shadow(color: Color.black.opacity(scheme == .dark ? 0.22 : 0.08), radius: 6, y: 2)
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
        .task(id: message.id) {
            if canDownloadAttachments, thumbnailData == nil {
                onLoadThumbnail(attachment)
            }
        }
    }

    private func voiceBubbleWidth(for attachment: ChatAttachment) -> CGFloat {
        let selection = ChatMediaSelection(message: message, attachment: attachment)
        guard let seconds = voicePlayback?.resolvedDuration(for: selection), seconds > 0 else {
            return 236
        }
        let ratio = min(max((seconds - 2) / 43, 0), 1)
        return (214 + ratio * 84).rounded()
    }

    private func standaloneVoiceBubble(_ attachment: ChatAttachment) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 18, tailRadius: 5)
        let selection = ChatMediaSelection(message: message, attachment: attachment)
        return VStack(alignment: .leading, spacing: 7) {
            if canDownloadAttachments, let onPlayMedia {
                ChatVoiceWaveformBar(
                    selection: selection,
                    playback: voicePlayback,
                    isCurrentUser: isCurrentUser,
                    fallbackTimeLabel: ChatTimeFormat.shortTimeString(from: message.sentAt)
                ) {
                    onPlayMedia(attachment)
                }
            } else {
                HStack(spacing: 8) {
                    Image(systemName: "waveform")
                        .font(.system(size: 15, weight: .semibold))
                    Text(L10n.string("ios.chat.voice.label"))
                        .font(.system(size: 13, weight: .medium))
                }
                .foregroundStyle(isCurrentUser ? Color.white : Color.primary)
            }

            if let downloadProgress {
                HStack(spacing: 8) {
                    ProgressView(value: downloadProgress)
                        .progressViewStyle(.linear)
                        .tint(isCurrentUser ? .white : palette.accentFill)
                        .accessibilityLabel(L10n.string("ui.78be84b1df57bc4e"))
                        .accessibilityValue("\(Int((downloadProgress * 100).rounded()))%")
                    Button(L10n.string("ui.2cd0f3be8738a86c"), action: onCancelDownload)
                        .buttonStyle(.plain)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(isCurrentUser ? Color.white.opacity(0.90) : MacAppearancePalette.adaptiveAccentText)
                }
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 9)
        .frame(width: voiceBubbleWidth(for: attachment), alignment: .leading)
        .background(isCurrentUser ? palette.accentFill : palette.card, in: shape)
        .overlay {
            if !isCurrentUser {
                shape.stroke(palette.separator, lineWidth: 0.75)
            }
        }
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
    }

    private func standaloneVideoBubble(_ attachment: ChatAttachment) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 16, tailRadius: 5)
        return ZStack {
            LinearGradient(
                colors: scheme == .dark
                    ? [Color(red: 0.12, green: 0.17, blue: 0.24), Color(red: 0.08, green: 0.11, blue: 0.16)]
                    : [Color(red: 0.16, green: 0.23, blue: 0.33), Color(red: 0.11, green: 0.15, blue: 0.22)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            RadialGradient(
                colors: [palette.accentFill.opacity(0.28), .clear],
                center: .topTrailing,
                startRadius: 10,
                endRadius: 180
            )

            if canDownloadAttachments, let onPlayMedia {
                Button {
                    onPlayMedia(attachment)
                } label: {
                    ZStack {
                        Circle()
                            .fill(.ultraThinMaterial)
                            .overlay(Circle().stroke(Color.white.opacity(0.32), lineWidth: 0.75))
                        Image(systemName: "play.fill")
                            .font(.system(size: 18, weight: .bold))
                            .foregroundStyle(.white)
                            .offset(x: 1.5)
                    }
                    .frame(width: 48, height: 48)
                    .shadow(color: .black.opacity(0.28), radius: 8, y: 2)
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("chat.media.playback")
                .accessibilityLabel(L10n.string("chat.media.play"))
            } else {
                Image(systemName: "video.fill")
                    .font(.system(size: 26))
                    .foregroundStyle(.white.opacity(0.7))
            }
        }
        .frame(width: 268, height: 162)
        .overlay(alignment: .topTrailing) {
            if canDownloadAttachments && isImageHovered && downloadProgress == nil {
                mediaHoverActions(attachment, showPreview: false)
                    .padding(8)
                    .transition(.opacity)
            }
        }
        .overlay(alignment: .bottom) {
            if downloadProgress != nil {
                mediaDownloadProgressOverlay
            } else {
                HStack(spacing: 6) {
                    Label(L10n.string("ui.c20f7618d330a854"), systemImage: "video.fill")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.white.opacity(0.92))
                    if let sizeBytes = attachment.sizeBytes, sizeBytes > 0 {
                        Text("·")
                            .foregroundStyle(.white.opacity(0.5))
                        Text(ByteCountFormatter.string(fromByteCount: sizeBytes, countStyle: .file))
                            .font(.system(size: 10.5))
                            .foregroundStyle(.white.opacity(0.78))
                    }
                    Spacer(minLength: 6)
                    mediaTimeBadge()
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 8)
                .background(
                    LinearGradient(
                        colors: [.clear, Color.black.opacity(0.55)],
                        startPoint: .top,
                        endPoint: .bottom
                    )
                )
            }
        }
        .clipShape(shape)
        .overlay(
            shape.stroke(Color.white.opacity(scheme == .dark ? 0.14 : 0.18), lineWidth: 0.75)
        )
        .shadow(color: Color.black.opacity(scheme == .dark ? 0.28 : 0.14), radius: 8, y: 2)
        .onHover { isImageHovered = $0 }
        .help(attachment.fileName)
    }

    private func standaloneFileCard(_ attachment: ChatAttachment) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 14, tailRadius: 5)
        return VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 11) {
                ZStack {
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .fill(Color.accentColor.opacity(0.14))
                    Image(systemName: attachmentIcon(attachment.kind))
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                }
                .frame(width: 38, height: 38)

                VStack(alignment: .leading, spacing: 3) {
                    Text(attachment.fileName)
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(.primary)
                        .lineLimit(2)
                    if let sizeBytes = attachment.sizeBytes, sizeBytes > 0 {
                        Text(ByteCountFormatter.string(fromByteCount: sizeBytes, countStyle: .file))
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                }
                Spacer(minLength: 8)
                if canDownloadAttachments {
                    Button {
                        onSaveAttachment(attachment)
                    } label: {
                        Image(systemName: "arrow.down.circle")
                            .font(.system(size: 18))
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help(L10n.string("ui.a985840bfc1565dd"))
                    .accessibilityLabel(L10n.string("ui.a985840bfc1565dd"))
                }
            }

            if let downloadProgress {
                HStack(spacing: 8) {
                    ProgressView(value: downloadProgress)
                        .progressViewStyle(.linear)
                        .accessibilityLabel(L10n.string("ui.78be84b1df57bc4e"))
                        .accessibilityValue("\(Int((downloadProgress * 100).rounded()))%")
                    Button(L10n.string("ui.2cd0f3be8738a86c"), action: onCancelDownload)
                        .buttonStyle(.link)
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                        .font(.caption)
                }
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .frame(width: 276, alignment: .leading)
        .background(palette.card, in: shape)
        .overlay(
            shape.stroke(palette.separator, lineWidth: 0.75)
        )
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
    }

    private func pollBubble(_ poll: ChatPoll) -> some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 16, tailRadius: 5)
        let totalVotes = max(poll.options.reduce(0) { $0 + $1.voteCount }, 0)
        return VStack(alignment: .leading, spacing: 12) {
            HStack(alignment: .top, spacing: 7) {
                Image(systemName: "chart.bar.xaxis")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(isCurrentUser ? Color.white.opacity(0.90) : MacAppearancePalette.adaptiveAccentText)
                    .padding(.top, 2)
                Text(poll.question)
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(isCurrentUser ? Color.white : Color.primary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            VStack(spacing: 10) {
                ForEach(poll.options) { option in
                    let fraction = totalVotes > 0 ? CGFloat(option.voteCount) / CGFloat(totalVotes) : 0
                    VStack(alignment: .leading, spacing: 5) {
                        HStack(spacing: 7) {
                            Image(systemName: option.isSelectedByCurrentUser ? "checkmark.circle.fill" : "circle")
                                .font(.system(size: 13, weight: .medium))
                                .foregroundStyle(
                                    isCurrentUser
                                        ? Color.white.opacity(option.isSelectedByCurrentUser ? 1.0 : 0.72)
                                        : (option.isSelectedByCurrentUser ? MacAppearancePalette.adaptiveAccentText : Color.secondary)
                                )
                            Text(option.text)
                                .font(.system(size: 13, weight: option.isSelectedByCurrentUser ? .semibold : .regular))
                                .foregroundStyle(isCurrentUser ? Color.white : Color.primary)
                                .lineLimit(2)
                            Spacer(minLength: 8)
                            Text(L10n.string("chat.vote.count", option.voteCount))
                                .font(.system(size: 11, weight: .medium))
                                .monospacedDigit()
                                .foregroundStyle(isCurrentUser ? Color.white.opacity(0.86) : Color.secondary)
                        }

                        GeometryReader { geo in
                            ZStack(alignment: .leading) {
                                Capsule(style: .continuous)
                                    .fill(
                                        isCurrentUser
                                            ? Color.white.opacity(0.22)
                                            : Color.primary.opacity(scheme == .dark ? 0.12 : 0.08)
                                    )
                                if fraction > 0 {
                                    Capsule(style: .continuous)
                                        .fill(
                                            isCurrentUser
                                                ? Color.white.opacity(option.isSelectedByCurrentUser ? 0.95 : 0.72)
                                                : (scheme == .dark ? palette.accentText : palette.accentFill)
                                        )
                                        .frame(width: max(8, geo.size.width * fraction))
                                }
                            }
                        }
                        .frame(height: 5)
                    }
                }
            }

            if let onVote {
                Button(action: onVote) {
                    Text(L10n.string(poll.isClosed ? "chat.vote.results" : "chat.vote.title"))
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(isCurrentUser ? palette.accentFill : Color.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 7)
                        .background(
                            RoundedRectangle(cornerRadius: 9, style: .continuous)
                                .fill(isCurrentUser ? Color.white.opacity(0.95) : palette.accentFill)
                        )
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
        .frame(width: 286, alignment: .leading)
        .background(isCurrentUser ? palette.accentFill : palette.card, in: shape)
        .overlay {
            if !isCurrentUser {
                shape.stroke(palette.separator, lineWidth: 0.75)
            }
        }
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
    }

    private var standardBubble: some View {
        let shape = chatBubbleShape(isCurrentUser: isCurrentUser, cornerRadius: 16, tailRadius: 5)
        return VStack(alignment: .leading, spacing: 8) {
            if let text = message.text, message.poll == nil, !text.isEmpty {
                ChatFormattedMessageText(text: text, isCurrentUser: isCurrentUser)
            }

            ForEach(message.attachments) { attachment in
                inlineAttachmentCard(attachment)
            }
        }
        .padding(.horizontal, 13)
        .padding(.vertical, 9)
        .foregroundStyle(isCurrentUser ? Color.white : Color.primary)
        .background(
            isCurrentUser ? palette.accentFill : palette.card,
            in: shape
        )
        .overlay {
            if !isCurrentUser {
                shape.stroke(palette.separator, lineWidth: 0.75)
            }
        }
        .help(Self.fullDateTimeFormatter.string(from: message.sentAt))
    }

    @ViewBuilder
    private func inlineAttachmentCard(_ attachment: ChatAttachment) -> some View {
        if attachment.kind == .voice, canDownloadAttachments, let onPlayMedia {
            ChatVoiceWaveformBar(
                selection: ChatMediaSelection(message: message, attachment: attachment),
                playback: voicePlayback,
                isCurrentUser: isCurrentUser,
                fallbackTimeLabel: ChatTimeFormat.shortTimeString(from: message.sentAt)
            ) {
                onPlayMedia(attachment)
            }
            .frame(width: voiceBubbleWidth(for: attachment), alignment: .leading)
        } else {
            VStack(alignment: .leading, spacing: 7) {
                if canDownloadAttachments,
                   attachment.kind == .image,
                   let thumbnailData,
                   let image = NSImage(data: thumbnailData) {
                    let metrics = chatImageMetrics(for: image)
                    Button {
                        onPreviewImage(attachment)
                    } label: {
                        Image(nsImage: image)
                            .resizable()
                            .scaledToFill()
                            .frame(width: min(metrics.size.width, 260), height: min(metrics.size.height, 200))
                            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    }
                    .buttonStyle(.plain)
                    .help(L10n.string("ui.e201b318efc4814d", String(describing: attachment.fileName)))
                    .accessibilityLabel(L10n.string("ui.d4c051bc4e2432c0", String(describing: attachment.fileName)))
                }
                if canDownloadAttachments, attachment.kind == .video, let onPlayMedia {
                    ChatMediaPlaybackButton(selection: ChatMediaSelection(message: message, attachment: attachment),
                        playback: voicePlayback, isCurrentUser: isCurrentUser) { onPlayMedia(attachment) }
                }
                if attachment.kind != .image || thumbnailData == nil {
                    HStack(spacing: 8) {
                        Label(attachment.fileName, systemImage: attachmentIcon(attachment.kind))
                            .font(.callout)
                            .lineLimit(2)
                        if canDownloadAttachments {
                            Spacer(minLength: 8)
                            Button {
                                onSaveAttachment(attachment)
                            } label: {
                                Label(L10n.string("ui.f6c71ae760ba11e7"), systemImage: "square.and.arrow.down")
                                    .labelStyle(.iconOnly)
                            }
                            .buttonStyle(.borderless)
                            .help(L10n.string("ui.a985840bfc1565dd"))
                            .accessibilityLabel(L10n.string("ui.a985840bfc1565dd"))
                        }
                    }
                }
                if let downloadProgress {
                    HStack(spacing: 8) {
                        ProgressView(value: downloadProgress)
                            .progressViewStyle(.linear)
                            .accessibilityLabel(L10n.string("ui.78be84b1df57bc4e"))
                            .accessibilityValue("\(Int((downloadProgress * 100).rounded()))%")
                        Button(L10n.string("ui.2cd0f3be8738a86c"), action: onCancelDownload)
                            .buttonStyle(.link)
                            .foregroundStyle(isCurrentUser ? Color.white : MacAppearancePalette.adaptiveAccentText)
                            .font(.caption)
                    }
                }
            }
            .frame(maxWidth: 300, alignment: .leading)
            .padding(attachment.kind == .image && thumbnailData != nil ? 0 : 8)
            .background(
                attachment.kind == .image && thumbnailData != nil
                    ? Color.clear
                    : (isCurrentUser ? Color.white.opacity(0.12) : Color(nsColor: .windowBackgroundColor)),
                in: RoundedRectangle(cornerRadius: 10, style: .continuous)
            )
            .task(id: message.id) {
                if canDownloadAttachments, attachment.kind == .image, thumbnailData == nil {
                    onLoadThumbnail(attachment)
                }
            }
        }
    }

    @ViewBuilder
    private var deliveryStatus: some View {
        if message.deliveryState == .sending {
            VStack(alignment: .trailing, spacing: 5) {
                if let uploadProgress {
                    ProgressView(value: uploadProgress)
                        .progressViewStyle(.linear)
                        .frame(width: 140)
                        .accessibilityLabel(L10n.string("ui.09ea0803f63d0de2"))
                        .accessibilityValue("\(Int((uploadProgress * 100).rounded()))%")
                }
                HStack(spacing: 7) {
                    if uploadProgress == nil {
                        ProgressView()
                            .controlSize(.mini)
                    }
                    Text(uploadProgress.map { L10n.string("ui.9e26bbb23d1672d3", String(describing: Int(($0 * 100).rounded()))) } ?? L10n.string("ui.2d88d503d0ffb609"))
                    Button(L10n.string("ui.2cd0f3be8738a86c"), action: onCancel)
                        .buttonStyle(.link)
                        .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                        .font(.caption)
                }
            }
            .font(.caption)
            .foregroundStyle(.secondary)
            .accessibilityElement(children: .combine)
        } else if message.deliveryState == .failed {
            VStack(alignment: .trailing, spacing: 4) {
                Label(L10n.string(isAwaitingConfirmation ? "chat.send.pending" : "ui.ac77953a1e064ed6"),
                      systemImage: isAwaitingConfirmation ? "clock" : "exclamationmark.circle.fill")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(isAwaitingConfirmation ? Color.secondary : .red)
                if let failureMessage {
                    Text(failureMessage)
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.trailing)
                        .lineLimit(2)
                }
                Button(L10n.string(isAwaitingConfirmation ? "chat.send.check" : "ui.9287ac799e545bb0"), action: onRetry)
                    .buttonStyle(.link)
                    .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                    .font(.caption)
            }
        }
    }

    private var deliveryAccessibilityText: String {
        switch message.deliveryState {
        case .sending: L10n.string("ui.2d88d503d0ffb609")
        case .sent: L10n.string("ui.60823aaec73bd5db")
        case .failed: L10n.string(isAwaitingConfirmation ? "chat.send.pending" : "ui.ac77953a1e064ed6")
        }
    }

    private static var fullDateTimeFormatter: DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .medium
        return formatter
    }

    private func attachmentIcon(_ kind: ChatAttachmentKind) -> String {
        switch kind {
        case .image: "photo"
        case .video: "film"
        case .file: "doc"
        case .voice: "waveform"
        }
    }
}

struct ChatAvatar: View {
    @Environment(\.colorScheme) private var scheme
    let name: String
    var imageData: Data? = nil
    var size: CGFloat = 30

    var body: some View {
        Group {
            if let imageData, let image = NSImage(data: imageData) {
                Image(nsImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                ZStack {
                    Circle().fill(scheme == .dark ? Color.accentColor.opacity(0.32) : Color.accentColor.opacity(0.14))
                    Text(String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(1)).uppercased())
                        .font(.system(size: max(11, size * 0.42), weight: .semibold))
                        .foregroundStyle(scheme == .dark ? Color.white.opacity(0.92) : Color.accentColor)
                }
            }
        }
        .frame(width: size, height: size)
        .clipShape(Circle())
        .accessibilityHidden(true)
    }
}

private struct ChatTimeDivider: View {
    let date: Date

    var body: some View {
        HStack {
            Spacer()
            Text(ChatTimeFormat.messageDividerString(from: date))
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(.secondary)
                .monospacedDigit()
                .padding(.horizontal, 10)
                .padding(.vertical, 3)
                .background(Color.primary.opacity(0.05), in: Capsule())
            Spacer()
        }
        .accessibilityElement(children: .combine)
    }
}

private enum ChatTimeFormat {
    static func shortTimeString(from date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.setLocalizedDateFormatFromTemplate("Hm")
        return formatter.string(from: date)
    }

    static func conversationListString(from date: Date, now: Date = Date()) -> String {
        let calendar = Calendar.current
        if calendar.isDate(date, inSameDayAs: now) {
            return shortTimeString(from: date)
        }
        if calendar.isDateInYesterday(date) {
            return L10n.string("chat.time.yesterday")
        }
        if let days = calendar.dateComponents([.day], from: calendar.startOfDay(for: date), to: calendar.startOfDay(for: now)).day,
           days > 0, days < 7 {
            let formatter = DateFormatter()
            formatter.locale = L10n.locale
            formatter.setLocalizedDateFormatFromTemplate("EEE")
            return formatter.string(from: date)
        }
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        if calendar.component(.year, from: date) == calendar.component(.year, from: now) {
            formatter.setLocalizedDateFormatFromTemplate("Md")
        } else {
            formatter.setLocalizedDateFormatFromTemplate("yMd")
        }
        return formatter.string(from: date)
    }

    static func messageDividerString(from date: Date, now: Date = Date()) -> String {
        let calendar = Calendar.current
        let time = shortTimeString(from: date)
        if calendar.isDate(date, inSameDayAs: now) {
            return "\(L10n.string("chat.time.today")) \(time)"
        }
        if calendar.isDateInYesterday(date) {
            return "\(L10n.string("chat.time.yesterday")) \(time)"
        }
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        if calendar.component(.year, from: date) == calendar.component(.year, from: now) {
            formatter.setLocalizedDateFormatFromTemplate("MMMMEEEEd")
        } else {
            formatter.setLocalizedDateFormatFromTemplate("yMMMMEEEEd")
        }
        return "\(formatter.string(from: date)) \(time)"
    }
}

private struct ChatFlatIconButton: View {
    let systemImage: String
    let label: String
    var accessibilityLabel: String? = nil
    var isDisabled: Bool = false
    let action: () -> Void
    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            Image(systemName: systemImage)
                .font(.system(size: 14.5, weight: .regular))
                .foregroundStyle(isDisabled ? .tertiary : (isHovered ? .primary : .secondary))
                .frame(width: 28, height: 28)
                .background(
                    RoundedRectangle(cornerRadius: 7, style: .continuous)
                        .fill(isHovered && !isDisabled ? Color.primary.opacity(0.08) : .clear)
                )
                .contentShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(isDisabled)
        .onHover { isHovered = $0 }
        .help(label)
        .accessibilityLabel(accessibilityLabel ?? label)
    }
}

private struct ChatAttachmentPreviewChip: View {
    let url: URL
    let onRemove: () -> Void
    @State private var previewImage: NSImage?

    private var fileSizeText: String? {
        guard let values = try? url.resourceValues(forKeys: [.fileSizeKey]),
              let size = values.fileSize, size > 0 else { return nil }
        return ByteCountFormatter.string(fromByteCount: Int64(size), countStyle: .file)
    }

    var body: some View {
        HStack(spacing: 8) {
            if let previewImage {
                Image(nsImage: previewImage)
                    .resizable()
                    .scaledToFill()
                    .frame(width: 32, height: 32)
                    .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
            } else {
                Image(systemName: "paperclip")
                    .font(.system(size: 13))
                    .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                    .frame(width: 24, height: 24)
            }
            VStack(alignment: .leading, spacing: 1) {
                Text(url.lastPathComponent)
                    .font(.system(size: 12, weight: .medium))
                    .lineLimit(1)
                if let fileSizeText {
                    Text(fileSizeText)
                        .font(.system(size: 10.5))
                        .foregroundStyle(.secondary)
                }
            }
            Button(action: onRemove) {
                Image(systemName: "xmark.circle.fill")
                    .font(.system(size: 13))
                    .foregroundStyle(.secondary)
            }
            .buttonStyle(.plain)
            .help(L10n.string("ui.7ee8b2d0ae7ade97"))
            .accessibilityLabel(L10n.string("ui.7ee8b2d0ae7ade97"))
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .background(Color.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        .task(id: url) {
            let ext = url.pathExtension.lowercased()
            guard ["png", "jpg", "jpeg", "gif", "webp", "heic", "heif", "bmp", "tiff"].contains(ext) else {
                previewImage = nil
                return
            }
            previewImage = NSImage(contentsOf: url)
        }
    }
}

/// 原生多行桌面聊天输入器：Enter 发送（兼容中文输入法组字不误发）、Shift+Enter 换行、⌘V 粘贴图片/文件。
private struct ChatComposerTextView: NSViewRepresentable {
    @Binding var text: String
    let placeholder: String
    let isDisabled: Bool
    let focusRequestCount: Int
    let onSend: () -> Void
    let onPasteImage: ((NSImage) -> Void)?
    let onPasteFileURL: ((URL) -> Void)?

    func makeCoordinator() -> Coordinator {
        Coordinator(self)
    }

    func makeNSView(context: Context) -> NSScrollView {
        let scrollView = NSScrollView()
        scrollView.hasVerticalScroller = true
        scrollView.hasHorizontalScroller = false
        scrollView.autohidesScrollers = true
        scrollView.drawsBackground = false
        scrollView.borderType = .noBorder

        let textView = ComposerNSTextView()
        textView.delegate = context.coordinator
        textView.isRichText = false
        textView.importsGraphics = false
        textView.allowsUndo = true
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.drawsBackground = false
        textView.font = NSFont.systemFont(ofSize: 13.5)
        textView.textColor = .labelColor
        textView.insertionPointColor = .controlAccentColor
        textView.textContainerInset = NSSize(width: 2, height: 4)
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = [.width]
        textView.textContainer?.widthTracksTextView = true
        textView.placeholderText = placeholder
        textView.onSend = { [weak coordinator = context.coordinator] in
            coordinator?.parent.onSend()
        }
        textView.onPasteImage = { [weak coordinator = context.coordinator] image in
            coordinator?.parent.onPasteImage?(image)
        }
        textView.onPasteFileURL = { [weak coordinator = context.coordinator] url in
            coordinator?.parent.onPasteFileURL?(url)
        }
        textView.string = text
        textView.isEditable = !isDisabled
        textView.isSelectable = !isDisabled

        scrollView.documentView = textView
        context.coordinator.textView = textView
        return scrollView
    }

    func updateNSView(_ scrollView: NSScrollView, context: Context) {
        context.coordinator.parent = self
        guard let textView = context.coordinator.textView else { return }
        textView.placeholderText = placeholder
        textView.isEditable = !isDisabled
        textView.isSelectable = !isDisabled
        if !textView.hasMarkedText(), textView.string != text {
            context.coordinator.isUpdatingFromBinding = true
            textView.string = text
            textView.needsDisplay = true
            context.coordinator.isUpdatingFromBinding = false
        }
        if context.coordinator.lastFocusRequest != focusRequestCount {
            context.coordinator.lastFocusRequest = focusRequestCount
            if !isDisabled {
                DispatchQueue.main.async {
                    textView.window?.makeFirstResponder(textView)
                }
            }
        }
    }

    final class Coordinator: NSObject, NSTextViewDelegate {
        var parent: ChatComposerTextView
        weak var textView: ComposerNSTextView?
        var isUpdatingFromBinding = false
        var lastFocusRequest = 0

        init(_ parent: ChatComposerTextView) {
            self.parent = parent
            self.lastFocusRequest = parent.focusRequestCount
        }

        func textDidChange(_ notification: Notification) {
            guard !isUpdatingFromBinding, let textView else { return }
            if parent.text != textView.string {
                parent.text = textView.string
            }
            textView.needsDisplay = true
        }
    }

    final class ComposerNSTextView: NSTextView {
        var placeholderText: String = "" {
            didSet { if oldValue != placeholderText { needsDisplay = true } }
        }
        var onSend: (() -> Void)?
        var onPasteImage: ((NSImage) -> Void)?
        var onPasteFileURL: ((URL) -> Void)?

        override func keyDown(with event: NSEvent) {
            let isReturn = event.keyCode == 36 || event.keyCode == 76
            if isReturn && !hasMarkedText() {
                let modifiers = event.modifierFlags.intersection([.shift, .option, .control, .command])
                if modifiers.contains(.shift) || modifiers.contains(.option) || modifiers.contains(.control) {
                    insertNewline(nil)
                } else {
                    onSend?()
                }
                return
            }
            super.keyDown(with: event)
        }

        override func paste(_ sender: Any?) {
            let pasteboard = NSPasteboard.general
            let plainText = pasteboard.string(forType: .string) ?? ""
            if plainText.isEmpty {
                if let onPasteFileURL,
                   let urls = pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL],
                   let first = urls.first, first.isFileURL {
                    onPasteFileURL(first)
                    return
                }
                if let onPasteImage, let image = NSImage(pasteboard: pasteboard) {
                    onPasteImage(image)
                    return
                }
            }
            super.paste(sender)
        }

        override func draw(_ dirtyRect: NSRect) {
            super.draw(dirtyRect)
            if string.isEmpty && !placeholderText.isEmpty {
                let attributes: [NSAttributedString.Key: Any] = [
                    .font: font ?? NSFont.systemFont(ofSize: 13.5),
                    .foregroundColor: NSColor.placeholderTextColor
                ]
                let inset = textContainerInset
                let padding = textContainer?.lineFragmentPadding ?? 5
                let origin = NSPoint(x: inset.width + padding, y: inset.height)
                placeholderText.draw(at: origin, withAttributes: attributes)
            }
        }
    }
}

struct NewChatSheet: View {
    private enum Mode: String, CaseIterable, Identifiable {
        case direct
        case group

        var id: Self { self }
        var title: String { self == .direct ? L10n.string("ui.a3e47aadd86c332b") : L10n.string("ui.35b49ee58a4a0e82") }
    }

    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    @State private var mode: Mode = .direct
    @State private var selectedUserIDs: Set<String> = []
    @State private var groupTitle = ""
    @State private var createsEncryptedConversation = false
    @State private var userSearchText = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text(L10n.string("ui.08d90be0bab08c36"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(14)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar).clipShape(RoundedRectangle(cornerRadius: 12)))

            MacPageTabs(options: availableModes, selection: $mode, title: { $0.title })
                .accessibilityLabel(L10n.string("ui.4821f9f7af0425b0"))
                .disabled(model.hasPendingConversationCreation || model.isPerformingAction)

            if mode == .group {
                TextField(L10n.string("ui.12633e741c9ab2ed"), text: $groupTitle)
                    .disabled(model.hasPendingConversationCreation || model.isPerformingAction)
                Text(L10n.string("ui.b97d05b835c3cfc8"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }

            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .foregroundStyle(.secondary)
                    .accessibilityHidden(true)
                TextField(L10n.string("ui.64291b91ee7e76d4"), text: $userSearchText)
                    .textFieldStyle(.plain)
                if !userSearchText.isEmpty {
                    Button {
                        userSearchText = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ui.5c5418a623489e17"))
                    .help(L10n.string("ui.ee32f25f70508f9c"))
                }
            }
            .padding(.horizontal, 10)
            .frame(minHeight: 30)
            .background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 7))

            if filteredUsers.isEmpty {
                ContentUnavailableView {
                    Label(userSearchText.isEmpty ? L10n.string("ui.b7b405d8cf32c2de") : L10n.string("ui.77936eef94b251bd"), systemImage: "person.crop.circle.badge.questionmark")
                } description: {
                    Text(
                        userSearchText.isEmpty
                            ? L10n.string("ui.42107622c9bbf85c")
                            : L10n.string("ui.4e6788f38e6553a5")
                    )
                }
                .frame(minHeight: 80, maxHeight: .infinity)
            } else {
                List(filteredUsers) { user in
                    Button {
                        toggleSelection(for: user.id)
                    } label: {
                        HStack(spacing: 10) {
                            ChatAvatar(name: user.displayName, imageData: user.avatarData)
                            Text(user.displayName)
                            Spacer()
                            if selectedUserIDs.contains(user.id) {
                                Image(systemName: "checkmark.circle.fill")
                                    .foregroundStyle(MacAppearancePalette.adaptiveAccentText)
                                    .accessibilityHidden(true)
                            }
                        }
                        .contentShape(Rectangle())
                        .frame(minHeight: 34)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(user.displayName)
                    .accessibilityValue(selectedUserIDs.contains(user.id) ? L10n.string("ui.3f4ebc4aad9793b6") : L10n.string("ui.1182c5454f113db5"))
                }
                .listStyle(.inset)
                .macThemedScrollContent()
                .frame(minHeight: 80, maxHeight: .infinity)
                .disabled(model.hasPendingConversationCreation || model.isPerformingAction)
            }

            if mode == .group,
               model.availability.supportedFeatures.contains(.encryptedConversation) {
                Toggle(L10n.string("ui.d33475f3928dbe36"), isOn: $createsEncryptedConversation)
            }


            HStack {
                if model.users.isEmpty {
                    Label(L10n.string("ui.dfdb295f749db3a5"), systemImage: "info.circle")
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button {
                    createConversation()
                } label: {
                    if model.isPerformingAction {
                        ProgressView()
                            .controlSize(.small)
                    } else {
                        Text(model.hasPendingConversationCreation ? L10n.string("chat.send.check")
                             : mode == .direct ? L10n.string("ui.b263cff274346402") : L10n.string("ui.675ee6eef7be449d"))
                    }
                }
                .buttonStyle(MacToolbarButtonStyle(prominent: true))
                .disabled(!canSubmit || model.isPerformingAction)
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(minWidth: 460, minHeight: 460)
        .background(MacGlassSurface(role: .sidebar))
        .macOperationOverlay {
            if model.statusIsError, let message = model.statusMessage {
                MacOperationFeedback(message: message, isError: true, onDismiss: model.clearStatus)
            }
        }
        .onChange(of: mode) { _, _ in
            guard !model.hasPendingConversationCreation else { return }
            selectedUserIDs = []
            createsEncryptedConversation = false
            userSearchText = ""
        }
        .onAppear {
            if let draft = model.pendingGroupDraft {
                mode = .group
                groupTitle = draft.title
                selectedUserIDs = Set(draft.memberIDs)
            } else if let userID = model.pendingDirectUserID {
                mode = .direct
                selectedUserIDs = [userID]
            }
            if !availableModes.contains(mode), let firstMode = availableModes.first {
                mode = firstMode
            }
        }
    }

    private var availableModes: [Mode] {
        var modes: [Mode] = []
        if model.canCreateDirectConversation { modes.append(.direct) }
        if model.canCreateGroupConversation { modes.append(.group) }
        return modes
    }

    private var canSubmit: Bool {
        switch mode {
        case .direct:
            selectedUserIDs.count == 1
        case .group:
            selectedUserIDs.count >= 2
                && !groupTitle.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        }
    }

    private var filteredUsers: [ChatUser] {
        let candidates = model.users.filter { $0.isCurrentUser != true }
        let query = userSearchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return candidates }
        return candidates.filter {
            $0.displayName.localizedCaseInsensitiveContains(query)
                || $0.id.localizedCaseInsensitiveContains(query)
        }
    }

    private func createConversation() {
        Task {
            let succeeded: Bool
            switch mode {
            case .direct:
                guard let userID = selectedUserIDs.first else { return }
                succeeded = await model.openDirectConversation(userID: userID)
            case .group:
                succeeded = await model.createGroup(
                    title: groupTitle,
                    memberIDs: Array(selectedUserIDs),
                    isEncrypted: createsEncryptedConversation
                )
            }
            if succeeded { dismiss() }
        }
    }

    private func toggleSelection(for userID: String) {
        if selectedUserIDs.contains(userID) {
            selectedUserIDs.remove(userID)
        } else if mode == .direct {
            selectedUserIDs = [userID]
        } else {
            selectedUserIDs.insert(userID)
        }
    }
}
