import DsmCore
import DsmLocalization
import SwiftUI

/// Chat 模块内部的全屏页面路由，由外层 `NavigationStack` 统一推入。
enum MobileChatRoute: Hashable {
    case conversation(String)
    case newConversation
    case thread(conversationID: String, messageID: String)
    case search(conversationID: String?)
    case details(conversationID: String)
    case createPoll(conversationID: String)
    case createSchedule(conversationID: String)
}

/// Synology Chat 主页：会话列表、按需筛选、15 秒保鲜窗口、隐藏暂停实时通道与路线热切换。
struct MobileChatRootView: View {
    private static let freshnessKey = "chat.conversations"

    private static func persistentRecoveryRoot() -> URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.temporaryDirectory
        return base.appendingPathComponent("LanStashChatRecovery", isDirectory: true)
    }

    let context: MobileWorkspaceContext
    @State private var model = MobileChatModel(interactionRecoveryRoot: Self.persistentRecoveryRoot())
    @State private var showsFilterBar = false
    @State private var actionMenuConversationID: String?
    @State private var pendingCloseConversation: ChatConversation?
    @State private var lastConnectionRevision = -1
    @Environment(\.lsPalette) private var palette

    private var filterBinding: Binding<String> {
        Binding(
            get: { model.state.conversationFilter },
            set: { model.setConversationFilter($0) }
        )
    }

    var body: some View {
        VStack(spacing: 0) {
            headerControls
            contentArea
        }
        .lsPageBackground()
        .navigationDestination(for: MobileChatRoute.self) { route in
            switch route {
            case .conversation(let conversationID):
                MobileChatConversationView(context: context, model: model, conversationID: conversationID)
            case .newConversation:
                MobileChatNewConversationView(context: context, model: model)
            case .thread(let conversationID, let messageID):
                MobileChatThreadView(context: context, model: model, conversationID: conversationID, messageID: messageID)
            case .search(let conversationID):
                MobileChatSearchView(context: context, model: model, conversationID: conversationID)
            case .details(let conversationID):
                MobileChatDetailsView(context: context, model: model, conversationID: conversationID)
            case .createPoll(let conversationID):
                MobileChatCreatePollView(context: context, model: model, conversationID: conversationID)
            case .createSchedule(let conversationID):
                MobileChatCreateScheduleView(context: context, model: model, conversationID: conversationID)
            }
        }
        .lsDialog(item: $pendingCloseConversation) { conversation in
            LSDialogCard(
                systemImage: "xmark.bin",
                tint: palette.danger,
                title: L10n.string("ios.chat.close.confirm.title"),
                message: L10n.string("ios.chat.close.confirm.message", conversation.title)
            ) {
                Button(L10n.string("ios.chat.close.confirm.action"), role: .destructive) {
                    let target = conversation
                    pendingCloseConversation = nil
                    Task {
                        await model.management?.close([target])
                        if model.management?.closeResults[target.id] == .closed {
                            context.toasts.show(L10n.string("ios.chat.close.success"), kind: .success)
                        } else if let key = model.management?.errorKey {
                            context.toasts.show(L10n.string(key), kind: .error)
                        }
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.chat.action.cancel")) {
                    pendingCloseConversation = nil
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .task(id: context.isVisible(.chat)) {
            await handleVisibilityChange(context.isVisible(.chat))
        }
        .onChange(of: context.connectionRevision) { _, revision in
            guard lastConnectionRevision >= 0, revision != lastConnectionRevision else { return }
            lastConnectionRevision = revision
            model.rebindRepository(context.chat)
        }
        .onDisappear {
            if !context.isVisible(.chat) {
                model.interruptChatAudio()
            }
        }
    }

    private func handleVisibilityChange(_ visible: Bool) async {
        if !visible {
            model.interruptChatAudio()
            await model.setForegroundRealtimeActive(false)
            return
        }
        let needsActivate = model.activeProfileID != context.id
        if needsActivate {
            lastConnectionRevision = context.connectionRevision
            await model.activate(profileID: context.id, repository: context.chat, context: context.identity.storageIdentifier)
            context.markFresh(Self.freshnessKey)
            await model.notifications.refreshAuthorization()
        } else {
            switch context.freshnessAction(for: Self.freshnessKey, window: MobileFreshness.chatWindow) {
            case .load:
                await model.reloadConversations()
                context.markFresh(Self.freshnessKey)
            case .reuse:
                break
            case .refreshInBackground:
                await model.reloadConversations()
                if model.state.selectedConversationID != nil, model.state.visibleConversationID != nil {
                    await model.refreshMessages(preservingHistory: true)
                }
                context.markFresh(Self.freshnessKey)
            }
        }
        if context.isVisible(.chat) {
            await model.setForegroundRealtimeActive(true)
        }
    }

    private var headerControls: some View {
        VStack(spacing: 8) {
            HStack(spacing: 10) {
                if showsFilterBar {
                    HStack(spacing: 8) {
                        Image(systemName: "magnifyingglass")
                            .foregroundStyle(.secondary)
                        TextField(L10n.string("ios.chat.filter.placeholder"), text: filterBinding)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                        if !model.state.conversationFilter.isEmpty {
                            Button { model.setConversationFilter("") } label: {
                                Image(systemName: "xmark.circle.fill")
                                    .foregroundStyle(.tertiary)
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(L10n.string("ios.form.clear"))
                        }
                    }
                    .padding(.horizontal, 12)
                    .frame(height: 38)
                    .background(palette.surface, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(palette.stroke, lineWidth: 1))

                    Button(L10n.string("ios.chat.action.cancel")) {
                        model.setConversationFilter("")
                        withAnimation(.easeOut(duration: 0.16)) { showsFilterBar = false }
                    }
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(palette.accent)
                    .buttonStyle(.plain)
                } else {
                    Spacer(minLength: 0)
                    Button {
                        withAnimation(.easeOut(duration: 0.16)) { showsFilterBar = true }
                    } label: {
                        Image(systemName: "magnifyingglass")
                            .font(.system(size: 16, weight: .medium))
                            .foregroundStyle(.primary)
                            .frame(width: 36, height: 36)
                            .lsCard(radius: 10)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.chat.filter.open"))

                    if model.interaction?.canSearch == true {
                        NavigationLink(value: MobileChatRoute.search(conversationID: nil)) {
                            Image(systemName: "doc.text.magnifyingglass")
                                .font(.system(size: 16, weight: .medium))
                                .foregroundStyle(.primary)
                                .frame(width: 36, height: 36)
                                .lsCard(radius: 10)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ios.chat.search.all"))
                    }

                    if model.canCreateConversation {
                        NavigationLink(value: MobileChatRoute.newConversation) {
                            Image(systemName: "plus")
                                .font(.system(size: 16, weight: .semibold))
                                .foregroundStyle(.white)
                                .frame(width: 36, height: 36)
                                .background(palette.accent, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ios.chat.new.title"))
                    }

                    Button {
                        Task {
                            await model.reloadConversations()
                            context.markFresh(Self.freshnessKey)
                        }
                    } label: {
                        Image(systemName: "arrow.clockwise")
                            .font(.system(size: 15, weight: .medium))
                            .foregroundStyle(.primary)
                            .frame(width: 36, height: 36)
                            .lsCard(radius: 10)
                    }
                    .buttonStyle(.plain)
                    .disabled(model.state.isRefreshingConversations)
                    .accessibilityLabel(L10n.string("ios.chat.action.refresh"))
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.top, 8)
            .padding(.bottom, 6)
        }
    }

    @ViewBuilder
    private var contentArea: some View {
        if model.state.availability.status == .unavailable {
            LSEmptyState(
                systemImage: "bubble.left.and.exclamationmark.bubble.right",
                title: L10n.string("ios.chat.unavailable.title"),
                message: L10n.string("ios.chat.unavailable.message")
            ) {
                Button(L10n.string("ios.chat.action.retry")) {
                    Task {
                        await model.reloadConversations()
                        context.markFresh(Self.freshnessKey)
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else {
            switch model.state.conversationPageState {
            case .loading:
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            case .error:
                LSEmptyState(
                    systemImage: "wifi.exclamationmark",
                    title: L10n.string("ios.chat.list.error.title"),
                    message: L10n.string("ios.chat.list.error.message")
                ) {
                    Button(L10n.string("ios.chat.action.retry")) {
                        Task {
                            await model.reloadConversations()
                            context.markFresh(Self.freshnessKey)
                        }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 200)
                }
            case .empty:
                LSEmptyState(
                    systemImage: "bubble.left.and.bubble.right",
                    title: L10n.string("ios.chat.list.empty.title"),
                    message: L10n.string("ios.chat.list.empty.message")
                ) {
                    if model.canCreateConversation {
                        NavigationLink(value: MobileChatRoute.newConversation) {
                            Text(L10n.string("ios.chat.new.title"))
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 220)
                    }
                }
            case .filteredEmpty:
                LSEmptyState(
                    systemImage: "magnifyingglass",
                    title: L10n.string("ios.chat.filter.empty.title"),
                    message: L10n.string("ios.chat.filter.empty.message")
                )
            case .content:
                conversationList
            }
        }
    }

    private var conversationList: some View {
        ScrollView {
            LazyVStack(spacing: 0) {
                let items = model.state.visibleConversations
                let lastID = items.last?.id
                ForEach(items) { conversation in
                    conversationRow(conversation)
                    if conversation.id != lastID {
                        Rectangle()
                            .fill(palette.separator)
                            .frame(height: 1)
                            .padding(.leading, 76)
                    }
                }
            }
            .lsCard()
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.vertical, 8)
        }
        .refreshable {
            await model.reloadConversations()
            context.markFresh(Self.freshnessKey)
        }
    }

    private func conversationRow(_ conversation: ChatConversation) -> some View {
        let isPinned = model.state.isConversationPinned(conversation.id)
        let menuPresented = Binding<Bool>(
            get: { actionMenuConversationID == conversation.id },
            set: { if !$0 && actionMenuConversationID == conversation.id { actionMenuConversationID = nil } }
        )

        return HStack(spacing: 12) {
            NavigationLink(value: MobileChatRoute.conversation(conversation.id)) {
                HStack(spacing: 12) {
                    avatarView(for: conversation)
                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 6) {
                            Text(conversation.title)
                                .font(.body.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            conversationKindBadge(for: conversation)
                            if isPinned {
                                Image(systemName: "pin.fill")
                                    .font(.caption2)
                                    .foregroundStyle(palette.accent)
                            }
                            if conversation.isEncrypted {
                                Image(systemName: "lock.fill")
                                    .font(.caption2)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer(minLength: 4)
                            if let time = conversation.lastActivityAt {
                                Text(MobileChatFormatters.timestamp(time))
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                        }
                        HStack(spacing: 8) {
                            Text(summaryText(for: conversation))
                                .font(.subheadline)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                            Spacer(minLength: 4)
                            if conversation.unreadCount > 0 {
                                Text(MobileChatFormatters.badgeText(conversation.unreadCount))
                                    .font(.caption2.weight(.bold))
                                    .foregroundStyle(.white)
                                    .padding(.horizontal, 6)
                                    .frame(minWidth: 20, minHeight: 20)
                                    .background(palette.danger, in: Capsule())
                            }
                        }
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            Button {
                actionMenuConversationID = conversation.id
            } label: {
                Image(systemName: "ellipsis")
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .frame(width: 32, height: 36)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.chat.conversation.more"))
            .lsPopover(isPresented: menuPresented, arrowEdge: .top) {
                VStack(spacing: 0) {
                    LSMenuRow(
                        title: L10n.string(isPinned ? "ios.chat.conversation.unpin" : "ios.chat.conversation.pin"),
                        systemImage: isPinned ? "pin.slash" : "pin"
                    ) {
                        actionMenuConversationID = nil
                        model.toggleConversationPinned(conversation)
                        context.toasts.show(
                            L10n.string(isPinned ? "ios.chat.conversation.unpinned" : "ios.chat.conversation.pinned"),
                            kind: .info
                        )
                    }
                    if model.management?.canClose(conversation) == true {
                        LSMenuDivider()
                        LSMenuRow(
                            title: L10n.string("ios.chat.close.action"),
                            systemImage: "xmark.bin",
                            role: .destructive
                        ) {
                            actionMenuConversationID = nil
                            pendingCloseConversation = conversation
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
        .contentShape(Rectangle())
    }

    private func avatarView(for conversation: ChatConversation) -> some View {
        ZStack {
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .fill(conversation.kind == .group ? palette.accent.opacity(0.14) : palette.fill)
                .frame(width: 46, height: 46)
            if conversation.kind == .group {
                Image(systemName: "person.2.fill")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(palette.accent)
            } else {
                Text(String(conversation.title.prefix(1)).uppercased())
                    .font(.headline.weight(.semibold))
                    .foregroundStyle(palette.accent)
            }
        }
    }

    private func conversationKindBadge(for conversation: ChatConversation) -> some View {
        let kind = MobileChatConversationBadgeKind.classify(conversation)
        let isHighlighted = kind == .group || kind == .bot
        return Text(L10n.string(kind.titleKey))
            .font(.caption2.weight(.medium))
            .foregroundStyle(isHighlighted ? palette.accent : .secondary)
            .padding(.horizontal, 6)
            .padding(.vertical, 2)
            .background(isHighlighted ? palette.accent.opacity(0.12) : palette.fill, in: Capsule())
            .fixedSize()
    }

    private func summaryText(for conversation: ChatConversation) -> String {
        if conversation.isEncrypted {
            return L10n.string("chat.encrypted.title")
        }
        if let summary = conversation.lastMessageSummary?.trimmingCharacters(in: .whitespacesAndNewlines),
           !summary.isEmpty {
            return MobileChatEmojiShortcodes.renderShortcodes(summary)
        }
        return L10n.string("ios.chat.list.no-preview")
    }
}
