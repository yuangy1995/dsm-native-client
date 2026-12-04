import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

/// 会话消息详情页：消息气泡、单附件预览与播放、长按/点击气泡操作、已读同步与微信风底部输入栏。
struct MobileChatConversationView: View {
    let context: MobileWorkspaceContext
    let model: MobileChatModel
    let conversationID: String

    @State private var ownerID = UUID()
    @State private var voiceComposer = MobileChatVoiceComposer()
    @State private var actionMenuMessageID: String?
    @State private var editingMessage: ChatMessage?
    @State private var editDraft = ""
    @State private var deletingMessage: ChatMessage?
    @State private var forwardingMessage: ChatMessage?
    @State private var reminderMessage: ChatMessage?
    @State private var reminderDate = Date().addingTimeInterval(1_800)
    private enum SubPage: Hashable, Identifiable {
        case createPoll, createSchedule, details
        var id: Self { self }
    }

    @State private var activeThreadMessage: ChatMessage?
    @State private var activeSubPage: SubPage?
    @State private var mediaGallerySession: MobileChatMediaGallerySession?
    @State private var lastScrolledMessageID: String?
    @Environment(\.lsPalette) private var palette
    @Environment(\.dismiss) private var dismiss

    private var conversation: ChatConversation? {
        model.state.conversations.first { $0.id == conversationID }
    }

    private var messages: [ChatMessage] {
        model.state.messagesByConversation[conversationID]?.messages ?? []
    }

    private var latestSentMessageID: String? {
        messages.last(where: { $0.deliveryState == .sent })?.id
    }

    private var pendingSends: [MobileChatSendStore.Entry] {
        (model.sending?.entries ?? []).filter {
            $0.conversationID == conversationID && $0.threadID == nil && $0.hasUnfinished
        }
    }

    private var remotePresentationBinding: Binding<MobileChatRemoteAttachmentPresentation?> {
        Binding(
            get: { model.remoteAttachmentPresentation },
            set: { if $0 == nil { model.dismissRemoteAttachmentPresentation() } }
        )
    }

    private var mediaGalleryItems: [MobileChatMediaItem] {
        messages.compactMap { message in
            guard let attachment = message.attachments.first,
                  (attachment.kind == .image || attachment.kind == .video),
                  model.canUseRemoteAttachment(attachment, in: message) else {
                return nil
            }
            return MobileChatMediaItem(
                messageID: message.id,
                conversationID: message.conversationID,
                attachment: attachment
            )
        }
    }

    private func openMediaGallery(for attachment: ChatAttachment, in message: ChatMessage) {
        let items = mediaGalleryItems
        if let index = items.firstIndex(where: { $0.messageID == message.id && $0.attachment.id == attachment.id }) {
            mediaGallerySession = MobileChatMediaGallerySession(items: items, initialIndex: index)
        } else {
            model.previewRemoteAttachment(attachment, in: message)
        }
    }

    var body: some View {
        ZStack {
            VStack(spacing: 0) {
                if let conversation, conversation.isEncrypted {
                    LSEmptyState(
                        systemImage: "lock.shield",
                        title: L10n.string("chat.encrypted.title"),
                        message: L10n.string("chat.encrypted.description")
                    )
                } else {
                    if !pendingSends.isEmpty {
                        pendingSendRecoveryStrip
                    }
                    messageListArea
                    if let conversation {
                        MobileChatInputBar(
                            model: model,
                            voiceComposer: voiceComposer,
                            conversation: conversation,
                            onOpenPoll: { activeSubPage = .createPoll },
                            onOpenSchedule: { activeSubPage = .createSchedule },
                            onOpenAnnouncements: { activeSubPage = .details },
                            onToast: { message, kind in context.toasts.show(message, kind: kind) }
                        )
                    }
                }
            }
            if voiceComposer.isRecordingOverlayVisible {
                MobileChatVoiceRecordingHUD(
                    isCancelling: voiceComposer.isCancelling,
                    duration: model.audio.duration
                )
                .transition(.scale(scale: 0.92).combined(with: .opacity))
            }
        }
        .animation(.easeOut(duration: 0.16), value: voiceComposer.isRecordingOverlayVisible)
        .lsPageBackground()
        .navigationTitle(conversation?.title ?? L10n.string("ios.chat.conversation.fallback-title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItemGroup(placement: .topBarTrailing) {
                if model.interaction?.canSearch == true, conversation?.isEncrypted != true {
                    NavigationLink(value: MobileChatRoute.search(conversationID: conversationID)) {
                        Image(systemName: "magnifyingglass")
                    }
                    .accessibilityLabel(L10n.string("ios.chat.search.title"))
                }
                NavigationLink(value: MobileChatRoute.details(conversationID: conversationID)) {
                    Image(systemName: "ellipsis.circle")
                }
                .accessibilityLabel(L10n.string("ios.chat.details.title"))
            }
        }
        .navigationDestination(item: $activeThreadMessage) { message in
            MobileChatThreadView(
                context: context,
                model: model,
                conversationID: message.conversationID,
                messageID: message.id
            )
        }
        .navigationDestination(item: $activeSubPage) { page in
            switch page {
            case .createPoll:
                MobileChatCreatePollView(context: context, model: model, conversationID: conversationID)
            case .createSchedule:
                MobileChatCreateScheduleView(context: context, model: model, conversationID: conversationID)
            case .details:
                MobileChatDetailsView(context: context, model: model, conversationID: conversationID)
            }
        }
        .fullScreenCover(item: $mediaGallerySession) { session in
            MobileChatMediaViewer(
                items: session.items,
                initialIndex: session.initialIndex,
                model: model
            ) {
                mediaGallerySession = nil
            }
        }
        .fullScreenCover(item: remotePresentationBinding) { presentation in
            MobileChatMediaViewer(presentation: presentation) {
                model.dismissRemoteAttachmentPresentation()
            }
        }
        .lsDialog(item: $editingMessage) { target in
            LSDialogCard(
                systemImage: "pencil",
                title: L10n.string("ios.chat.edit.title")
            ) {
                LSDialogTextField(placeholder: L10n.string("ios.chat.edit.placeholder"), text: $editDraft)
            } actions: {
                Button(L10n.string("ios.chat.action.save")) {
                    let text = editDraft
                    editingMessage = nil
                    Task {
                        let ok = await model.interaction?.edit(target, text: text) == true
                        if ok {
                            context.toasts.show(L10n.string("ios.chat.edit.success"), kind: .success)
                        } else if let key = model.interaction?.mutationErrorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(editDraft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                Button(L10n.string("ios.chat.action.cancel")) {
                    editingMessage = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deletingMessage) { target in
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.chat.delete.confirm.title"),
                message: L10n.string("ios.chat.delete.confirm.message")
            ) {
                Button(L10n.string("ios.chat.delete.confirm.action"), role: .destructive) {
                    deletingMessage = nil
                    Task {
                        await model.deleteMessage(target)
                        if let key = model.deletion?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        } else {
                            context.toasts.show(L10n.string("ios.chat.delete.success"), kind: .success)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.chat.action.cancel")) {
                    deletingMessage = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $forwardingMessage) { target in
            MobileChatForwardDialog(
                context: context,
                model: model,
                message: target,
                onDismiss: { forwardingMessage = nil }
            )
        }
        .lsDialog(item: $reminderMessage) { target in
            LSDialogCard(
                systemImage: "bell.badge",
                title: L10n.string("ios.chat.reminder.set.title"),
                message: L10n.string("ios.chat.reminder.set.message")
            ) {
                DatePicker(
                    L10n.string("ios.chat.reminder.time"),
                    selection: $reminderDate,
                    in: Date().addingTimeInterval(60)...,
                    displayedComponents: [.date, .hourAndMinute]
                )
                .datePickerStyle(.compact)
                .labelsHidden()
            } actions: {
                Button(L10n.string("ios.chat.reminder.confirm")) {
                    let chosen = reminderDate
                    reminderMessage = nil
                    Task {
                        let existing = model.timedActions?.reminders.first { $0.messageID == target.id }
                        let ok = await model.timedActions?.setReminder(for: target, at: chosen, replacing: existing) == true
                        if ok {
                            context.toasts.show(L10n.string("ios.chat.reminder.saved"), kind: .success)
                        } else if let key = model.timedActions?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button(L10n.string("ios.chat.action.cancel")) {
                    reminderMessage = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .task(id: conversationID) {
            if let conversation {
                if model.state.selectedConversationID != conversationID {
                    await model.selectConversation(conversation)
                }
                model.enterConversation(conversationID, ownerID: ownerID)
                await model.interaction?.loadPolicy()
            }
        }
        .onDisappear {
            voiceComposer.reset(audio: model.audio)
            model.leaveConversation(conversationID, ownerID: ownerID)
        }
        .onChange(of: model.state.conversations) { _, list in
            if !list.contains(where: { $0.id == conversationID }) {
                dismiss()
            }
        }
        .onChange(of: model.sending?.errorKey) { _, key in
            guard let key else { return }
            context.toasts.show(L10n.string(key), kind: .error)
        }
        .onChange(of: model.state.attachmentErrorCategory) { _, category in
            guard category != nil else { return }
            context.toasts.show(L10n.string("ios.chat.attachment.prepare-failed"), kind: .error)
        }
        .onChange(of: model.state.remoteAttachmentErrorCategory) { _, category in
            guard category != nil else { return }
            context.toasts.show(L10n.string("ios.chat.attachment.download-failed"), kind: .error)
        }
        .onChange(of: model.audio.playbackErrorID) { _, id in
            guard id != nil else { return }
            context.toasts.show(L10n.string("ios.chat.voice.play-failed"), kind: .error)
        }
    }

    private var pendingSendRecoveryStrip: some View {
        HStack(spacing: 10) {
            Image(systemName: "clock.arrow.circlepath")
                .foregroundStyle(palette.accent)
            Text(L10n.string("ios.chat.send.pending"))
                .font(.footnote)
                .foregroundStyle(.secondary)
                .lineLimit(2)
            Spacer(minLength: 4)
            if let entry = pendingSends.first {
                Button(L10n.string("chat.send.check")) {
                    Task {
                        // 仅回读已提交回执，绝不自动重发。
                        _ = await model.sending?.run(entry.id, sendPrepared: false)
                    }
                }
                .font(.footnote.weight(.semibold))
                .foregroundStyle(palette.accent)
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(palette.surface)
        .overlay(alignment: .bottom) { Rectangle().fill(palette.separator).frame(height: 1) }
    }

    @ViewBuilder
    private var messageListArea: some View {
        switch model.state.messagePageState {
        case .loading where messages.isEmpty:
            ProgressView()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .error where messages.isEmpty:
            LSEmptyState(
                systemImage: "exclamationmark.bubble",
                title: L10n.string("chat.messages.loadFailed"),
                message: L10n.string("ios.chat.messages.error.message")
            ) {
                Button(L10n.string("ios.chat.action.retry")) {
                    Task { await model.refreshMessages() }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        case .empty where messages.isEmpty:
            LSEmptyState(
                systemImage: "bubble.left",
                title: L10n.string("ios.chat.messages.empty.title"),
                message: L10n.string("ios.chat.messages.empty.message")
            )
        default:
            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(spacing: 12) {
                        if model.state.selectedMessages.hasMoreBefore {
                            loadMoreHeader
                        }
                        ForEach(Array(messages.enumerated()), id: \.element.id) { index, message in
                            VStack(spacing: 8) {
                                if MobileChatTimestampGrouping.shouldShowDivider(at: index, in: messages) {
                                    Text(MobileChatFormatters.dividerTimestamp(message.sentAt))
                                        .font(.caption2.weight(.medium))
                                        .foregroundStyle(.secondary)
                                        .padding(.top, index == 0 ? 0 : 4)
                                        .padding(.bottom, 2)
                                        .frame(maxWidth: .infinity)
                                }
                                messageRow(message)
                            }
                            .id(message.id)
                        }
                    }
                    .padding(.horizontal, 14)
                    .padding(.vertical, 12)
                }
                .scrollDismissesKeyboard(.interactively)
                .onAppear {
                    if let lastID = messages.last?.id, lastScrolledMessageID == nil {
                        lastScrolledMessageID = lastID
                        proxy.scrollTo(lastID, anchor: .bottom)
                    }
                }
                .onChange(of: messages.last?.id) { _, newLastID in
                    guard let newLastID, newLastID != lastScrolledMessageID else { return }
                    lastScrolledMessageID = newLastID
                    withAnimation(.easeOut(duration: 0.2)) {
                        proxy.scrollTo(newLastID, anchor: .bottom)
                    }
                }
            }
        }
    }

    private var loadMoreHeader: some View {
        Group {
            if model.state.isLoadingMoreMessages {
                ProgressView()
                    .padding(.vertical, 8)
            } else {
                Button {
                    Task { await model.loadMoreMessages() }
                } label: {
                    Text(L10n.string(
                        model.state.loadMoreMessagesFailed
                            ? "ios.chat.messages.load-more-retry"
                            : "ios.chat.messages.load-more"
                    ))
                    .font(.footnote.weight(.medium))
                    .foregroundStyle(palette.accent)
                    .padding(.horizontal, 14)
                    .padding(.vertical, 6)
                    .lsCard(radius: 14)
                }
                .buttonStyle(.plain)
            }
        }
        .frame(maxWidth: .infinity)
    }

    private func messageRow(_ message: ChatMessage) -> some View {
        let isLatestSent = message.id == latestSentMessageID
        let menuPresented = Binding<Bool>(
            get: { actionMenuMessageID == message.id },
            set: { if !$0 && actionMenuMessageID == message.id { actionMenuMessageID = nil } }
        )

        return MobileChatMessageBubble(
            message: message,
            isGroup: conversation?.kind == .group,
            model: model,
            onOpenMedia: { attachment in openMediaGallery(for: attachment, in: message) },
            onOpenThread: { activeThreadMessage = message },
            onOpenActions: { actionMenuMessageID = message.id },
            onVote: { choices in
                Task {
                    let ok = await model.polls?.vote(message, choices: choices) == true
                    if ok {
                        context.toasts.show(L10n.string("ios.chat.poll.voted"), kind: .success)
                    } else if let key = model.polls?.errorKey {
                        context.toasts.show(L10n.string(key), kind: .error)
                    }
                }
            }
        )
        .lsPopover(isPresented: menuPresented, arrowEdge: .top) {
            messageActionMenu(for: message)
        }
        .overlay(alignment: .bottom) {
            if isLatestSent {
                MobileChatReadVisibility(identity: "\(conversationID):\(message.id)") { visible in
                    model.updateVisibleMessage(message.id, isVisible: visible, conversationID: conversationID, ownerID: ownerID)
                }
                .frame(width: 4, height: 4)
            }
        }
    }

    @ViewBuilder
    private func messageActionMenu(for message: ChatMessage) -> some View {
        VStack(spacing: 0) {
            if model.state.availability.supportedFeatures.contains(.threadedReplies), message.threadID == nil {
                LSMenuRow(title: L10n.string("ios.chat.action.reply-thread"), systemImage: "bubble.left.and.text.bubble.right") {
                    actionMenuMessageID = nil
                    activeThreadMessage = message
                }
            }
            if let text = message.text, !text.isEmpty {
                LSMenuRow(title: L10n.string("ios.chat.action.copy"), systemImage: "doc.on.doc") {
                    actionMenuMessageID = nil
                    UIPasteboard.general.string = text
                    context.toasts.show(L10n.string("ios.chat.action.copied"), kind: .success)
                }
            }
            if model.interaction?.canEdit(message) == true {
                LSMenuRow(title: L10n.string("ios.chat.action.edit"), systemImage: "pencil") {
                    actionMenuMessageID = nil
                    editDraft = message.text ?? ""
                    editingMessage = message
                }
            }
            if model.management?.canPin(message) == true {
                let targetPin = !message.isPinned
                LSMenuRow(
                    title: L10n.string(targetPin ? "ios.chat.action.pin" : "ios.chat.action.unpin"),
                    systemImage: targetPin ? "pin" : "pin.slash"
                ) {
                    actionMenuMessageID = nil
                    Task {
                        let ok = await model.management?.setPinned(message, isPinned: targetPin) == true
                        if ok {
                            context.toasts.show(
                                L10n.string(targetPin ? "ios.chat.announcement.pinned" : "ios.chat.announcement.unpinned"),
                                kind: .success
                            )
                        } else if let key = model.management?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
            }
            if model.forwarding?.canSelect(message) == true {
                LSMenuRow(title: L10n.string("ios.chat.action.forward"), systemImage: "arrowshape.turn.up.right") {
                    actionMenuMessageID = nil
                    forwardingMessage = message
                }
            }
            if model.timedActions?.canSetReminder(message) == true {
                LSMenuRow(title: L10n.string("ios.chat.action.remind"), systemImage: "bell") {
                    actionMenuMessageID = nil
                    reminderDate = Date().addingTimeInterval(1_800)
                    reminderMessage = message
                }
            }
            if let attachment = message.attachments.first, model.canOpenRemoteAttachment(attachment, in: message) {
                LSMenuRow(title: L10n.string("ios.chat.attachment.save"), systemImage: "square.and.arrow.up") {
                    actionMenuMessageID = nil
                    model.saveRemoteAttachment(attachment, in: message)
                }
            }
            if model.canDeleteMessage(message) {
                LSMenuDivider()
                LSMenuRow(title: L10n.string("ios.chat.action.delete"), systemImage: "trash", role: .destructive) {
                    actionMenuMessageID = nil
                    deletingMessage = message
                }
            }
        }
    }
}

/// 单条聊天消息气泡：区分收发方向，原样渲染服务端正文，支持图片/视频/语音/文件单附件与投票卡片。
struct MobileChatMessageBubble: View {
    let message: ChatMessage
    let isGroup: Bool
    let model: MobileChatModel
    let onOpenMedia: (ChatAttachment) -> Void
    let onOpenThread: () -> Void
    let onOpenActions: () -> Void
    let onVote: (Set<String>) -> Void

    @Environment(\.lsPalette) private var palette

    private var isMine: Bool { message.isFromCurrentUser == true }

    private var bubbleShape: UnevenRoundedRectangle {
        UnevenRoundedRectangle(
            topLeadingRadius: isMine ? 16 : 4,
            bottomLeadingRadius: 16,
            bottomTrailingRadius: 16,
            topTrailingRadius: isMine ? 4 : 16,
            style: .continuous
        )
    }

    var body: some View {
        let renderedText = message.text.map(MobileChatEmojiShortcodes.renderShortcodes)
        let isPureEmoji = renderedText.map {
            MobileChatEmojiShortcodes.isPureShortEmoji($0) && message.attachments.isEmpty && message.poll == nil
        } ?? false

        HStack(alignment: .top, spacing: 8) {
            if isMine { Spacer(minLength: 44) }
            if !isMine { senderAvatar }

            VStack(alignment: isMine ? .trailing : .leading, spacing: 4) {
                if !isMine, isGroup, let name = message.senderDisplayName, !name.isEmpty {
                    Text(name)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(.secondary)
                        .padding(.leading, 4)
                }

                VStack(alignment: .leading, spacing: 8) {
                    if let attachment = message.attachments.first {
                        attachmentView(attachment)
                    }
                    if let poll = message.poll {
                        pollCard(poll)
                    }
                    if let text = renderedText, !text.isEmpty {
                        // 仅将服务端短码渲染为标准 Emoji，不改写业务文案。
                        Text(text)
                            .font(isPureEmoji ? .system(size: 28) : .body)
                            .foregroundStyle(isMine ? .white : .primary)
                            .textSelection(.enabled)
                    }
                    if message.attachments.isEmpty, message.poll == nil, (message.text ?? "").isEmpty {
                        Text(L10n.string("ios.chat.message.unsupported"))
                            .font(.subheadline)
                            .foregroundStyle(isMine ? .white.opacity(0.8) : .secondary)
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 9)
                .background(
                    isMine ? palette.accent : palette.surface,
                    in: bubbleShape
                )
                .overlay(
                    bubbleShape
                        .strokeBorder(isMine ? .clear : palette.stroke, lineWidth: 1)
                )
                .contentShape(bubbleShape)
                .onLongPressGesture(perform: onOpenActions)

                metadataRow
            }

            if !isMine { Spacer(minLength: 44) }
        }
    }

    private var senderAvatar: some View {
        let initial = String((message.senderDisplayName ?? "?").prefix(1)).uppercased()
        return Text(initial)
            .font(.caption.weight(.semibold))
            .foregroundStyle(palette.accent)
            .frame(width: 34, height: 34)
            .background(palette.surface, in: Circle())
            .overlay(Circle().strokeBorder(palette.stroke, lineWidth: 1))
    }

    private var metadataRow: some View {
        HStack(spacing: 6) {
            if message.isPinned {
                Label(L10n.string("ios.chat.badge.pinned"), systemImage: "pin.fill")
                    .font(.caption2)
                    .foregroundStyle(palette.accent)
            }
            if message.editedAt != nil {
                Text(L10n.string("ios.chat.badge.edited"))
                    .font(.caption2)
                    .foregroundStyle(.secondary)
            }
            if let replies = message.replyCount, replies > 0 {
                Button(action: onOpenThread) {
                    HStack(spacing: 3) {
                        Image(systemName: "bubble.left.and.text.bubble.right")
                        Text(L10n.string("ios.chat.thread.count", replies.formatted()))
                    }
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(palette.accent)
                }
                .buttonStyle(.plain)
            }
            Button(action: onOpenActions) {
                Image(systemName: "ellipsis")
                    .font(.caption2)
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 4)
                    .padding(.vertical, 2)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.chat.message.actions"))
        }
        .padding(.horizontal, 4)
    }

    @ViewBuilder
    private func attachmentView(_ attachment: ChatAttachment) -> some View {
        let isDownloading = model.state.remoteAttachmentMessageID == message.id
        switch attachment.kind {
        case .image:
            Button {
                onOpenMedia(attachment)
            } label: {
                ZStack {
                    if let data = model.state.attachmentThumbnailsByMessageID[message.id],
                       let image = UIImage(data: data) {
                        Image(uiImage: image)
                            .resizable()
                            .scaledToFill()
                            .frame(maxWidth: 220, maxHeight: 220)
                            .clipped()
                            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    } else {
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .fill(isMine ? Color.white.opacity(0.18) : palette.fill)
                            .frame(width: 180, height: 120)
                            .overlay {
                                Image(systemName: "photo")
                                    .font(.title2)
                                    .foregroundStyle(isMine ? .white : .secondary)
                            }
                    }
                    if isDownloading {
                        ProgressView()
                            .tint(.white)
                            .padding(10)
                            .background(.black.opacity(0.45), in: Circle())
                    }
                }
            }
            .buttonStyle(.plain)
            .task(id: message.id) {
                model.loadAttachmentThumbnail(for: message)
            }

        case .video:
            let isLoadingThumb = model.state.loadingAttachmentThumbnailIDs.contains(message.id)
            Button {
                onOpenMedia(attachment)
            } label: {
                VStack(alignment: .leading, spacing: 5) {
                    ZStack {
                        if let data = model.state.attachmentThumbnailsByMessageID[message.id],
                           let image = UIImage(data: data) {
                            Image(uiImage: image)
                                .resizable()
                                .scaledToFill()
                                .frame(width: 204, height: 164)
                                .clipped()
                        } else {
                            Color(red: 0.10, green: 0.13, blue: 0.19)
                                .frame(width: 204, height: 164)
                                .overlay {
                                    if !isLoadingThumb {
                                        Image(systemName: "video.fill")
                                            .font(.system(size: 32))
                                            .foregroundStyle(.white.opacity(0.35))
                                    }
                                }
                        }

                        if isDownloading || isLoadingThumb {
                            ProgressView()
                                .tint(.white)
                                .frame(width: 44, height: 44)
                                .background(Color.black.opacity(0.55), in: Circle())
                        } else {
                            Image(systemName: "play.fill")
                                .font(.system(size: 20, weight: .semibold))
                                .foregroundStyle(.white)
                                .offset(x: 1.5)
                                .frame(width: 44, height: 44)
                                .background(Color.black.opacity(0.55), in: Circle())
                        }
                    }
                    .frame(width: 204, height: 164)
                    .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    .overlay(alignment: .bottomTrailing) {
                        if let ms = attachment.durationMilliseconds, ms > 0 {
                            Text(MobileChatFormatters.duration(Double(ms) / 1_000))
                                .font(.caption2.weight(.semibold))
                                .monospacedDigit()
                                .foregroundStyle(.white)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(Color.black.opacity(0.58), in: Capsule())
                                .padding(6)
                        }
                    }

                    Text(attachment.fileName)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(isMine ? .white.opacity(0.92) : .secondary)
                        .lineLimit(1)
                        .frame(maxWidth: 204, alignment: .leading)
                }
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.chat.video.play"))
            .task(id: message.id) {
                model.loadAttachmentThumbnail(for: message)
            }

        case .voice:
            let playing = model.audio.playbackID == message.id && model.audio.isPlaying
            Button {
                model.toggleVoicePlayback(attachment, in: message)
            } label: {
                HStack(spacing: 8) {
                    if isDownloading {
                        ProgressView().controlSize(.small).tint(isMine ? .white : palette.accent)
                    } else {
                        Image(systemName: playing ? "pause.fill" : "waveform")
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundStyle(isMine ? .white : palette.accent)
                    }
                    Text(
                        attachment.durationMilliseconds.map {
                            MobileChatFormatters.duration(Double($0) / 1_000)
                        } ?? L10n.string("ios.chat.voice.label")
                    )
                    .font(.subheadline.monospacedDigit().weight(.medium))
                    .foregroundStyle(isMine ? .white : .primary)
                }
                .frame(minWidth: 74, alignment: .leading)
            }
            .buttonStyle(.plain)

        case .file:
            Button {
                model.previewRemoteAttachment(attachment, in: message)
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: "doc.fill")
                        .font(.title3)
                        .foregroundStyle(isMine ? .white : palette.accent)
                        .frame(width: 36, height: 36)
                        .background(isMine ? Color.white.opacity(0.18) : palette.fill, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(attachment.fileName)
                            .font(.subheadline.weight(.medium))
                            .foregroundStyle(isMine ? .white : .primary)
                            .lineLimit(2)
                        if let bytes = attachment.sizeBytes {
                            Text(ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file))
                                .font(.caption)
                                .foregroundStyle(isMine ? .white.opacity(0.8) : .secondary)
                        }
                    }
                    if isDownloading {
                        ProgressView().controlSize(.small).tint(isMine ? .white : palette.accent)
                    }
                }
            }
            .buttonStyle(.plain)
        }
    }

    private func pollCard(_ poll: ChatPoll) -> some View {
        let selected = Set(poll.options.filter(\.isSelectedByCurrentUser).map(\.id))
        let totalVotes = max(1, poll.options.reduce(0) { $0 + $1.voteCount })
        return VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: "chart.bar.doc.horizontal")
                    .font(.caption.weight(.semibold))
                Text(poll.question)
                    .font(.subheadline.weight(.semibold))
            }
            .foregroundStyle(isMine ? .white : .primary)

            ForEach(poll.options) { option in
                let isChosen = option.isSelectedByCurrentUser
                Button {
                    var next = selected
                    if poll.allowsMultipleSelection {
                        if isChosen { next.remove(option.id) } else { next.insert(option.id) }
                    } else {
                        next = [option.id]
                    }
                    guard !next.isEmpty, next != selected else { return }
                    onVote(next)
                } label: {
                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 6) {
                            Image(systemName: isChosen ? "checkmark.circle.fill" : "circle")
                                .font(.caption)
                            Text(option.text)
                                .font(.footnote)
                                .lineLimit(2)
                            Spacer(minLength: 4)
                            Text(option.voteCount.formatted())
                                .font(.caption2.monospacedDigit())
                        }
                        GeometryReader { geo in
                            let ratio = CGFloat(option.voteCount) / CGFloat(totalVotes)
                            RoundedRectangle(cornerRadius: 2)
                                .fill(isMine ? Color.white.opacity(0.35) : palette.accent.opacity(0.28))
                                .frame(width: max(0, geo.size.width * ratio), height: 4)
                        }
                        .frame(height: 4)
                    }
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .foregroundStyle(isMine ? .white : .primary)
                    .background(
                        isMine ? Color.white.opacity(0.14) : palette.fill,
                        in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                    )
                }
                .buttonStyle(.plain)
                .disabled(poll.isClosed || model.polls?.hasVoting != true)
            }
            if poll.isClosed {
                Text(L10n.string("ios.chat.poll.closed"))
                    .font(.caption2)
                    .foregroundStyle(isMine ? .white.opacity(0.75) : .secondary)
            }
        }
        .frame(minWidth: 200)
    }
}
