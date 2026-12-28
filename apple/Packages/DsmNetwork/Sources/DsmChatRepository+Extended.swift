import DsmCore
import Foundation
import DsmLocalization

/// Synology Chat 扩展接口实现：消息星标、公开频道发现/创建/加入、频道偏好、成员管理与用户偏好。
public extension DsmChatRepository {
    func setMessageStarred(_ message: ChatMessage, isStarred: Bool) async throws -> ChatMessage {
        try rejectKnownEncryptedConversation(message.conversationID)
        guard supportsVersion(DsmAPIName.chatPost, version: 5) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        try await callVoid(
            DsmAPIName.chatPost,
            method: isStarred ? "star" : "unstar",
            parameters: ["post_id": .string(message.id)],
            version: 5
        )
        let updated = ChatMessage(
            id: message.id,
            clientRequestID: message.clientRequestID,
            conversationID: message.conversationID,
            senderID: message.senderID,
            senderDisplayName: message.senderDisplayName,
            isFromCurrentUser: message.isFromCurrentUser,
            sentAt: message.sentAt,
            text: message.text,
            attachments: message.attachments,
            poll: message.poll,
            deliveryState: message.deliveryState,
            encryptionState: message.encryptionState,
            pinnedAt: message.pinnedAt,
            isStarred: isStarred,
            kind: message.kind,
            threadID: message.threadID,
            replyCount: message.replyCount,
            editedAt: message.editedAt
        )
        knownMessagesByID[updated.id] = updated
        return updated
    }

    func listPublicChannels() async throws -> [ChatPublicChannel] {
        guard supportsVersion(DsmAPIName.chatChannel, version: 5) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        let payload = try await callRaw(
            DsmAPIName.chatChannel,
            method: "list",
            parameters: [
                "type": .string("public"),
                "limit": .integer(100)
            ],
            version: 5
        )
        let items = payload.objectValue?.array(for: "channels") ?? payload.arrayValue ?? []
        return items.compactMap { item -> ChatPublicChannel? in
            guard let object = item.objectValue,
                  let id = object.firstString(for: ["channel_id", "id"]) else { return nil }
            let name = object.firstNonEmptyString(for: ["name", "title"])
                ?? L10n.string("chat.channel.public.unnamed", id)
            return ChatPublicChannel(
                id: id,
                name: name,
                purpose: object.firstString(for: ["purpose"]) ?? "",
                memberCount: object.firstInt(for: ["total_member_count", "member_count"]) ?? 0,
                isJoined: object.firstBool(for: ["is_joined"]) ?? false
            )
        }
    }

    func createPublicChannel(name: String, purpose: String) async throws -> ChatConversation {
        let trimmedName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedName.isEmpty else {
            throw AppError(category: .conflict, isRetryable: false, safeUserMessage: L10n.string("chat.channel.nameRequired"))
        }
        guard supportsVersion(DsmAPIName.chatChannelNamed, version: 1) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        var params: [String: DsmParameterValue] = [
            "type": .string("public"),
            "name": .string(trimmedName)
        ]
        let trimmedPurpose = purpose.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedPurpose.isEmpty {
            params["purpose"] = .string(trimmedPurpose)
        }
        let payload = try await callRaw(
            DsmAPIName.chatChannelNamed,
            method: "create",
            parameters: params,
            version: 1
        )
        guard let channelID = payload.objectValue?.firstString(for: ["channel_id", "id"]) else {
            throw invalidChatResponse()
        }
        return try await joinPublicChannel(id: channelID)
    }

    func joinPublicChannel(id: String) async throws -> ChatConversation {
        let trimmedID = id.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedID.isEmpty else { throw invalidChatResponse() }
        guard supportsVersion(DsmAPIName.chatChannelNamed, version: 1) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        try await callVoid(
            DsmAPIName.chatChannelNamed,
            method: "join",
            parameters: ["channel_id": .string(trimmedID)],
            version: 1
        )
        let conversations = try await listConversations()
        if let matched = conversations.first(where: { $0.id == trimmedID }) {
            return matched
        }
        return ChatConversation(
            id: trimmedID,
            kind: .group,
            title: L10n.string("chat.channel.public.unnamed", trimmedID),
            memberIDs: []
        )
    }

    func inviteChannelMembers(conversationID: String, userIDs: [String]) async throws {
        try rejectKnownEncryptedConversation(conversationID)
        let cleaned = Array(Set(userIDs.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }))
        guard !cleaned.isEmpty else { return }
        guard supportsVersion(DsmAPIName.chatChannelNamed, version: 1) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        let intIDs = cleaned.compactMap(Int.init)
        let userParam: DsmParameterValue = intIDs.count == cleaned.count
            ? .integerArray(intIDs)
            : .stringArray(cleaned)
        try await callVoid(
            DsmAPIName.chatChannelNamed,
            method: "invite",
            parameters: [
                "channel_id": .string(conversationID),
                "user_ids": userParam
            ],
            version: 1
        )
    }

    func kickChannelMember(conversationID: String, userID: String) async throws {
        try rejectKnownEncryptedConversation(conversationID)
        guard supportsVersion(DsmAPIName.chatChannelPreference, version: 3) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        try await callVoid(
            DsmAPIName.chatChannelPreference,
            method: "kick",
            parameters: [
                "channel_id": .string(conversationID),
                "user_id": .string(userID)
            ],
            version: 3
        )
    }

    func loadChannelPreferences(conversationID: String) async throws -> ChatChannelPreferences {
        guard supportsVersion(DsmAPIName.chatChannelPreference, version: 3) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        let payload = try await callRaw(
            DsmAPIName.chatChannelPreference,
            method: "get",
            parameters: ["channel_id": .string(conversationID)],
            version: 3
        )
        let root = payload.objectValue ?? [:]
        let prefs = root["preferences"]?.objectValue ?? root
        return ChatChannelPreferences(
            channelID: conversationID,
            purpose: root.firstString(for: ["purpose"]) ?? prefs.firstString(for: ["purpose"]) ?? "",
            isMuted: prefs.firstBool(for: ["notification_mute"]) ?? root.firstBool(for: ["notification_mute"]) ?? false
        )
    }

    func saveChannelPreferences(_ preferences: ChatChannelPreferences) async throws {
        try rejectKnownEncryptedConversation(preferences.channelID)
        guard supportsVersion(DsmAPIName.chatChannelPreference, version: 3) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        try await callVoid(
            DsmAPIName.chatChannelPreference,
            method: "set",
            parameters: [
                "channel_id": .string(preferences.channelID),
                "purpose": .string(preferences.purpose),
                "notification_mute": .boolean(preferences.isMuted)
            ],
            version: 3
        )
    }

    func loadUserPreferences() async throws -> ChatUserPreferences {
        guard supportsVersion(DsmAPIName.chatUserPreference, version: 1) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        let payload = try await callRaw(
            DsmAPIName.chatUserPreference,
            method: "get",
            parameters: [:],
            version: 1
        )
        let root = payload.objectValue ?? [:]
        let prefs = root["preferences"]?.objectValue ?? root["preference"]?.objectValue ?? root
        return ChatUserPreferences(
            showMessagePreview: prefs.firstBool(for: ["notification_showmessage"]) ?? true,
            muteAll: prefs.firstBool(for: ["notification_mute"]) ?? false,
            browserNotifications: prefs.firstBool(for: ["notification_browser_active"]) ?? false,
            pinUnreadSidebar: prefs.firstBool(for: ["sidebar_pinning_unread"]) ?? false,
            calendarEnabled: prefs.firstBool(for: ["calendar_enable"]) ?? true,
            displayNameFormat: prefs.firstNonEmptyString(for: ["prefer_user_name_format"]) ?? "nickname"
        )
    }

    func saveUserPreferences(_ preferences: ChatUserPreferences) async throws {
        let version = supportsVersion(DsmAPIName.chatUserPreference, version: 4) ? 4 : 1
        guard supportsVersion(DsmAPIName.chatUserPreference, version: version) else {
            throw unsupported(L10n.string("chat.feature.unavailable"))
        }
        try await callVoid(
            DsmAPIName.chatUserPreference,
            method: "set",
            parameters: [
                "notification_showmessage": .boolean(preferences.showMessagePreview),
                "notification_mute": .boolean(preferences.muteAll),
                "notification_browser_active": .boolean(preferences.browserNotifications),
                "sidebar_pinning_unread": .boolean(preferences.pinUnreadSidebar),
                "calendar_enable": .boolean(preferences.calendarEnabled),
                "prefer_user_name_format": .string(preferences.displayNameFormat)
            ],
            version: version
        )
    }
}
