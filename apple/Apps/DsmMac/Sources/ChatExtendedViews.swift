import AppKit
import DsmCore
import DsmLocalization
import SwiftUI

/// 工作区级扩展弹窗枚举，避免多个独立 sheet 修饰符拖慢类型检查。
enum ChatWorkspaceExtendedSheet: String, Identifiable {
    case publicChannels
    case userPreferences

    var id: String { rawValue }
}

/// 会话级扩展弹窗枚举。
enum ChatConversationExtendedSheet: String, Identifiable {
    case starredMessages
    case channelSettings

    var id: String { rawValue }
}

/// 会话级扩展弹窗修饰符，避免向大型聊天视图继续串联泛型修饰符。
struct ChatConversationExtendedSheetModifier: ViewModifier {
    @Binding var sheet: ChatConversationExtendedSheet?
    let model: ChatWorkspaceModel
    let conversation: ChatConversation

    func body(content: Content) -> some View {
        content.macSheet(item: $sheet) { active in
            switch active {
            case .starredMessages:
                ChatStarredMessagesSheet(model: model, conversation: conversation)
            case .channelSettings:
                ChatChannelSettingsSheet(model: model, conversation: conversation)
            }
        }
    }
}

/// 支持行内 Markdown 与自动链接识别的消息正文视图。
struct ChatFormattedMessageText: View {
    let text: String
    let isCurrentUser: Bool

    var body: some View {
        Text(Self.attributedContent(for: text))
            .font(.system(size: 13.5))
            .tint(isCurrentUser ? Color.white : MacAppearancePalette.adaptiveAccentText)
            .textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true)
    }

    private static func attributedContent(for raw: String) -> AttributedString {
        var attributed: AttributedString
        if let parsed = try? AttributedString(
            markdown: raw,
            options: AttributedString.MarkdownParsingOptions(
                interpretedSyntax: .inlineOnlyPreservingWhitespace
            )
        ) {
            attributed = parsed
        } else {
            attributed = AttributedString(raw)
        }

        // 补充识别裸网址，点击即可在默认浏览器打开。
        if let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) {
            let plain = String(attributed.characters)
            let nsRange = NSRange(plain.startIndex..<plain.endIndex, in: plain)
            for match in detector.matches(in: plain, options: [], range: nsRange) {
                guard let url = match.url,
                      let scheme = url.scheme?.lowercased(),
                      scheme == "http" || scheme == "https",
                      let swiftRange = Range(match.range, in: plain),
                      let lower = AttributedString.Index(swiftRange.lowerBound, within: attributed),
                      let upper = AttributedString.Index(swiftRange.upperBound, within: attributed) else { continue }
                if attributed[lower..<upper].link == nil {
                    attributed[lower..<upper].link = url
                    attributed[lower..<upper].underlineStyle = .single
                }
            }
        }
        return attributed
    }
}

/// 多文件待发送附件队列条。
struct ChatMultiAttachmentStrip: View {
    let urls: [URL]
    let onRemove: (URL) -> Void
    let onClearAll: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            if urls.count > 1 {
                HStack {
                    Text(L10n.string("chat.attachments.queueCount", urls.count))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button(L10n.string("chat.attachments.clearAll"), action: onClearAll)
                        .buttonStyle(.link)
                        .font(.caption)
                }
            }
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(urls, id: \.self) { url in
                        HStack(spacing: 6) {
                            Image(systemName: "doc.fill")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            Text(url.lastPathComponent)
                                .font(.caption)
                                .lineLimit(1)
                                .truncationMode(.middle)
                                .frame(maxWidth: 160)
                            Button {
                                onRemove(url)
                            } label: {
                                Image(systemName: "xmark.circle.fill")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            .buttonStyle(.plain)
                            .help(L10n.string("ios.chat.attachment.remove"))
                        }
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color.primary.opacity(0.07), in: Capsule())
                    }
                }
            }
        }
    }
}

/// 公开频道浏览与创建面板。
struct ChatPublicChannelsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel

    @State private var channels: [ChatPublicChannel] = []
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var filterText = ""
    @State private var showCreateForm = false
    @State private var newName = ""
    @State private var newPurpose = ""

    private var filteredChannels: [ChatPublicChannel] {
        let query = filterText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return channels }
        return channels.filter {
            $0.name.localizedCaseInsensitiveContains(query)
                || $0.purpose.localizedCaseInsensitiveContains(query)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(L10n.string("chat.channel.public.title"))
                    .font(.title2.bold())
                Spacer()
                Button {
                    showCreateForm.toggle()
                } label: {
                    Label(L10n.string("chat.channel.public.new"), systemImage: showCreateForm ? "chevron.up" : "plus")
                }
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            if showCreateForm {
                VStack(alignment: .leading, spacing: 10) {
                    TextField(L10n.string("chat.channel.public.namePlaceholder"), text: $newName)
                        .textFieldStyle(.roundedBorder)
                    TextField(L10n.string("chat.channel.public.purposePlaceholder"), text: $newPurpose)
                        .textFieldStyle(.roundedBorder)
                    HStack {
                        Spacer()
                        Button(L10n.string("chat.channel.public.createAction")) {
                            Task {
                                if await model.createPublicChannel(name: newName, purpose: newPurpose) {
                                    dismiss()
                                }
                            }
                        }
                        .buttonStyle(.borderedProminent)
                        .disabled(newName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || model.isPerformingAction)
                    }
                }
                .padding(16)
                .background(Color.primary.opacity(0.04))
                Divider()
            }

            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .foregroundStyle(.secondary)
                TextField(L10n.string("chat.channel.public.search"), text: $filterText)
                    .textFieldStyle(.plain)
            }
            .padding(10)
            .background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 8))
            .padding(.horizontal, 16)
            .padding(.vertical, 10)

            if isLoading {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let errorMessage {
                ContentUnavailableView(
                    L10n.string("chat.channel.public.loadFailed"),
                    systemImage: "exclamationmark.triangle",
                    description: Text(errorMessage)
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if filteredChannels.isEmpty {
                ContentUnavailableView(
                    L10n.string("chat.channel.public.empty"),
                    systemImage: "number",
                    description: Text(L10n.string("chat.channel.public.emptyHint"))
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(filteredChannels) { channel in
                    HStack(spacing: 12) {
                        Image(systemName: "number")
                            .font(.headline)
                            .foregroundStyle(Color.accentColor)
                            .frame(width: 28, height: 28)
                            .background(Color.accentColor.opacity(0.12), in: RoundedRectangle(cornerRadius: 7))
                        VStack(alignment: .leading, spacing: 2) {
                            Text(channel.name)
                                .font(.headline)
                            if !channel.purpose.isEmpty {
                                Text(channel.purpose)
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(2)
                            }
                            Text(L10n.string("chat.channel.memberCount", channel.memberCount))
                                .font(.caption2)
                                .foregroundStyle(.tertiary)
                        }
                        Spacer()
                        if channel.isJoined {
                            Button(L10n.string("chat.channel.public.open")) {
                                Task {
                                    await model.selectConversation(id: channel.id)
                                    dismiss()
                                }
                            }
                            .buttonStyle(.bordered)
                        } else {
                            Button(L10n.string("chat.channel.public.join")) {
                                Task {
                                    if await model.joinPublicChannel(id: channel.id) {
                                        dismiss()
                                    }
                                }
                            }
                            .buttonStyle(.borderedProminent)
                            .disabled(model.isPerformingAction)
                        }
                    }
                    .padding(.vertical, 4)
                }
                .listStyle(.inset)
            }
        }
        .frame(minWidth: 500, minHeight: 440)
        .background(MacGlassSurface(role: .sidebar))
        .task { await reload() }
    }

    private func reload() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        do {
            channels = try await model.loadPublicChannels()
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
        }
    }
}

/// 聊天用户偏好设置面板。
struct ChatUserPreferencesSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel

    @State private var prefs = ChatUserPreferences()
    @State private var isLoading = true
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(L10n.string("chat.preferences.title"))
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            if isLoading {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let errorMessage {
                ContentUnavailableView(
                    L10n.string("chat.preferences.loadFailed"),
                    systemImage: "exclamationmark.triangle",
                    description: Text(errorMessage)
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                Form {
                    Section(L10n.string("chat.preferences.section.notifications")) {
                        Toggle(L10n.string("chat.preferences.muteAll"), isOn: $prefs.muteAll)
                        Toggle(L10n.string("chat.preferences.showPreview"), isOn: $prefs.showMessagePreview)
                        Toggle(L10n.string("chat.preferences.browserAlert"), isOn: $prefs.browserNotifications)
                    }
                    Section(L10n.string("chat.preferences.section.display")) {
                        Toggle(L10n.string("chat.preferences.pinUnread"), isOn: $prefs.pinUnreadSidebar)
                        Toggle(L10n.string("chat.preferences.calendar"), isOn: $prefs.calendarEnabled)
                        Picker(L10n.string("chat.preferences.nameFormat"), selection: $prefs.displayNameFormat) {
                            Text(L10n.string("chat.preferences.nameFormat.nickname")).tag("nickname")
                            Text(L10n.string("chat.preferences.nameFormat.username")).tag("username")
                        }
                    }
                }
                .formStyle(.grouped)
            }

            HStack {
                Spacer()
                Button(L10n.string("photos.detail.save")) {
                    Task {
                        if await model.saveUserPreferences(prefs) {
                            dismiss()
                        }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isLoading || errorMessage != nil || model.isPerformingAction)
                .keyboardShortcut(.defaultAction)
            }
            .padding(16)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(minWidth: 460, minHeight: 380)
        .background(MacGlassSurface(role: .sidebar))
        .task {
            isLoading = true
            errorMessage = nil
            defer { isLoading = false }
            do {
                prefs = try await model.loadUserPreferences()
            } catch {
                errorMessage = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
            }
        }
    }
}

/// 频道设置与成员管理面板（用途、静音、邀请新成员、移除成员）。
struct ChatChannelSettingsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation

    @State private var prefs: ChatChannelPreferences
    @State private var isLoading = true
    @State private var loadError: String?
    @State private var inviteSelection: Set<String> = []
    @State private var showInviteList = false

    init(model: ChatWorkspaceModel, conversation: ChatConversation) {
        self.model = model
        self.conversation = conversation
        _prefs = State(initialValue: ChatChannelPreferences(channelID: conversation.id))
    }

    private var invitableUsers: [ChatUser] {
        let memberIDs = Set(model.conversationMembers.map(\.id))
        return model.users.filter { $0.isCurrentUser != true && !memberIDs.contains($0.id) }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(L10n.string("chat.channel.settings.title"))
                        .font(.title2.bold())
                    Text(conversation.title)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            if isLoading {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        if let loadError {
                            Text(loadError)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }

                        VStack(alignment: .leading, spacing: 10) {
                            Text(L10n.string("chat.channel.settings.general"))
                                .font(.headline)
                            TextField(L10n.string("chat.channel.public.purposePlaceholder"), text: $prefs.purpose, axis: .vertical)
                                .textFieldStyle(.roundedBorder)
                                .lineLimit(1...3)
                            Toggle(L10n.string("chat.channel.settings.mute"), isOn: $prefs.isMuted)
                            HStack {
                                Spacer()
                                Button(L10n.string("photos.detail.save")) {
                                    Task { _ = await model.saveChannelPreferences(prefs) }
                                }
                                .buttonStyle(.borderedProminent)
                                .disabled(model.isPerformingAction)
                            }
                        }

                        if conversation.kind == .group {
                            Divider()
                            VStack(alignment: .leading, spacing: 10) {
                                HStack {
                                    Text(L10n.string("chat.channel.members.title"))
                                        .font(.headline)
                                    Spacer()
                                    if !invitableUsers.isEmpty {
                                        Button {
                                            showInviteList.toggle()
                                        } label: {
                                            Label(L10n.string("chat.channel.members.invite"), systemImage: "person.badge.plus")
                                        }
                                        .buttonStyle(.bordered)
                                        .controlSize(.small)
                                    }
                                }

                                if showInviteList {
                                    VStack(alignment: .leading, spacing: 6) {
                                        ForEach(invitableUsers) { user in
                                            Button {
                                                if !inviteSelection.insert(user.id).inserted {
                                                    inviteSelection.remove(user.id)
                                                }
                                            } label: {
                                                HStack {
                                                    Image(systemName: inviteSelection.contains(user.id) ? "checkmark.circle.fill" : "circle")
                                                        .foregroundStyle(inviteSelection.contains(user.id) ? Color.accentColor : .secondary)
                                                    Text(user.displayName)
                                                    Spacer()
                                                }
                                            }
                                            .buttonStyle(.plain)
                                        }
                                        HStack {
                                            Spacer()
                                            Button(L10n.string("chat.channel.members.confirmInvite")) {
                                                let ids = Array(inviteSelection)
                                                Task {
                                                    if await model.inviteChannelMembers(conversationID: conversation.id, userIDs: ids) {
                                                        inviteSelection = []
                                                        showInviteList = false
                                                    }
                                                }
                                            }
                                            .buttonStyle(.borderedProminent)
                                            .controlSize(.small)
                                            .disabled(inviteSelection.isEmpty || model.isPerformingAction)
                                        }
                                    }
                                    .padding(10)
                                    .background(Color.primary.opacity(0.05), in: RoundedRectangle(cornerRadius: 8))
                                }

                                ForEach(model.conversationMembers) { member in
                                    HStack {
                                        ChatAvatar(name: member.displayName, imageData: member.avatarData, size: 28)
                                        Text(member.displayName)
                                        Spacer()
                                        if member.isCurrentUser != true {
                                            Button(role: .destructive) {
                                                Task { _ = await model.kickChannelMember(conversationID: conversation.id, userID: member.id) }
                                            } label: {
                                                Text(L10n.string("chat.channel.members.remove"))
                                            }
                                            .buttonStyle(.bordered)
                                            .controlSize(.small)
                                            .disabled(model.isPerformingAction)
                                        }
                                    }
                                }
                            }
                        }
                    }
                    .padding(20)
                }
            }
        }
        .frame(minWidth: 480, minHeight: 430)
        .background(MacGlassSurface(role: .sidebar))
        .task {
            isLoading = true
            loadError = nil
            defer { isLoading = false }
            if conversation.kind == .group {
                await model.loadConversationMembers()
            }
            do {
                prefs = try await model.loadChannelPreferences(conversationID: conversation.id)
            } catch {
                loadError = (error as? AppError)?.safeUserMessage ?? error.localizedDescription
            }
        }
    }
}

/// 当前会话的星标 / 收藏消息列表面板。
struct ChatStarredMessagesSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Bindable var model: ChatWorkspaceModel
    let conversation: ChatConversation

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(L10n.string("chat.star.listTitle"))
                        .font(.title2.bold())
                    Text(conversation.title)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(18)
            .buttonStyle(MacToolbarButtonStyle())
            .background(MacGlassSurface(role: .toolbar))

            let items = model.starredMessages
            if items.isEmpty {
                ContentUnavailableView(
                    L10n.string("chat.star.emptyTitle"),
                    systemImage: "star",
                    description: Text(L10n.string("chat.star.emptyMessage"))
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(items) { message in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            Text(message.senderDisplayName ?? message.senderID)
                                .font(.caption.weight(.semibold))
                            Spacer()
                            Text(message.sentAt, style: .date)
                                .font(.caption2)
                                .foregroundStyle(.secondary)
                            Button {
                                Task { _ = await model.setMessageStarred(message, isStarred: false) }
                            } label: {
                                Image(systemName: "star.slash")
                                    .foregroundStyle(.orange)
                            }
                            .buttonStyle(.plain)
                            .help(L10n.string("chat.star.unstar"))
                        }
                        if let text = message.text, !text.isEmpty {
                            Text(text)
                                .font(.callout)
                                .textSelection(.enabled)
                        } else if let poll = message.poll {
                            Text(poll.question)
                                .font(.callout)
                        } else if let file = message.attachments.first {
                            Label(file.fileName, systemImage: "paperclip")
                                .font(.callout)
                        }
                    }
                    .padding(.vertical, 4)
                }
                .listStyle(.inset)
            }
        }
        .frame(minWidth: 460, minHeight: 380)
        .background(MacGlassSurface(role: .sidebar))
    }
}
