import Foundation
import DsmLocalization

/// 公开频道条目，用于浏览并加入已有公开频道。
public struct ChatPublicChannel: Identifiable, Hashable, Sendable {
    public let id: String
    public let name: String
    public let purpose: String
    public let memberCount: Int
    public let isJoined: Bool

    public init(
        id: String,
        name: String,
        purpose: String = "",
        memberCount: Int = 0,
        isJoined: Bool = false
    ) {
        self.id = id
        self.name = name
        self.purpose = purpose
        self.memberCount = max(0, memberCount)
        self.isJoined = isJoined
    }
}

/// 频道级别偏好设置。
public struct ChatChannelPreferences: Equatable, Sendable {
    public let channelID: String
    public var purpose: String
    public var isMuted: Bool

    public init(channelID: String, purpose: String = "", isMuted: Bool = false) {
        self.channelID = channelID
        self.purpose = purpose
        self.isMuted = isMuted
    }
}

/// 当前用户的聊天偏好设置。
public struct ChatUserPreferences: Equatable, Sendable {
    public var showMessagePreview: Bool
    public var muteAll: Bool
    public var browserNotifications: Bool
    public var pinUnreadSidebar: Bool
    public var calendarEnabled: Bool
    public var displayNameFormat: String

    public init(
        showMessagePreview: Bool = true,
        muteAll: Bool = false,
        browserNotifications: Bool = false,
        pinUnreadSidebar: Bool = false,
        calendarEnabled: Bool = true,
        displayNameFormat: String = "nickname"
    ) {
        self.showMessagePreview = showMessagePreview
        self.muteAll = muteAll
        self.browserNotifications = browserNotifications
        self.pinUnreadSidebar = pinUnreadSidebar
        self.calendarEnabled = calendarEnabled
        self.displayNameFormat = displayNameFormat
    }
}

public extension ChatRepository {
    func setMessageStarred(_ message: ChatMessage, isStarred: Bool) async throws -> ChatMessage {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func listPublicChannels() async throws -> [ChatPublicChannel] {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func createPublicChannel(name: String, purpose: String) async throws -> ChatConversation {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func joinPublicChannel(id: String) async throws -> ChatConversation {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func inviteChannelMembers(conversationID: String, userIDs: [String]) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func kickChannelMember(conversationID: String, userID: String) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func loadChannelPreferences(conversationID: String) async throws -> ChatChannelPreferences {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func saveChannelPreferences(_ preferences: ChatChannelPreferences) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func loadUserPreferences() async throws -> ChatUserPreferences {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }

    func saveUserPreferences(_ preferences: ChatUserPreferences) async throws {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: L10n.string("chat.feature.unavailable"))
    }
}
