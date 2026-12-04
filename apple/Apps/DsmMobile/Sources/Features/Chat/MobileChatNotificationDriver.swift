import DsmLocalization
import Foundation
import UserNotifications

enum MobileChatNotificationAuthorization: Sendable { case notDetermined, allowed, denied }

struct MobileChatNotice: Equatable, Sendable {
    let id: String
    let scope: String
    let profileID: UUID?
    let conversationID: String
    let messageID: String
    let date: Date?

    init(id: String, scope: String, profileID: UUID? = nil, conversationID: String, messageID: String, date: Date?) {
        self.id = id
        self.scope = scope
        self.profileID = profileID
        self.conversationID = conversationID
        self.messageID = messageID
        self.date = date
    }
}

@MainActor
protocol MobileChatNotificationDriving: AnyObject {
    var onOpen: ((String, String, String) -> Void)? { get set }
    var shouldPresent: ((String) -> Bool)? { get set }
    func authorization() async -> MobileChatNotificationAuthorization
    func requestAuthorization() async throws -> Bool
    func add(_ notice: MobileChatNotice) async throws
    func remove(ids: [String]) async
    func removeReminders(scope: String, keepingIDs: Set<String>) async
    func removeAll(exceptScope: String?) async
}

/// 只保存账号隔离标识与消息定位，不把正文、附件、地址或凭据交给通知中心。
/// 统一通过 `MobileNotificationRouter` 承载点击路由，不抢占全局通知中心代理。
@MainActor
final class MobileSystemChatNotificationDriver: NSObject, MobileChatNotificationDriving {
    var onOpen: ((String, String, String) -> Void)?
    var shouldPresent: ((String) -> Bool)?
    private let center = UNUserNotificationCenter.current()
    private var isRunningTests: Bool {
        ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil || NSClassFromString("XCTestCase") != nil
    }

    override init() {
        super.init()
    }

    func authorization() async -> MobileChatNotificationAuthorization {
        guard !isRunningTests else { return .denied }
        switch await center.notificationSettings().authorizationStatus {
        case .authorized, .provisional, .ephemeral: return .allowed
        case .notDetermined: return .notDetermined
        default: return .denied
        }
    }

    func requestAuthorization() async throws -> Bool {
        guard !isRunningTests else { return false }
        return try await center.requestAuthorization(options: [.alert, .sound])
    }

    func add(_ notice: MobileChatNotice) async throws {
        guard !isRunningTests else { return }
        let title = L10n.string(notice.date == nil ? "chat.notification.title" : "ios.chat.notification.reminder-title")
        let body = L10n.string(notice.date == nil ? "ios.chat.notification.message" : "ios.chat.notification.reminder")
        let channelID = Int(notice.conversationID)
        if notice.date == nil, let profileID = notice.profileID {
            MobileNotificationRouter.postChatNotification(
                identifier: notice.id,
                title: title,
                body: body,
                profileID: profileID,
                channelID: channelID
            )
            return
        }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.sound = .default
        content.threadIdentifier = "ios.chat.\(notice.scope).\(notice.conversationID)"
        var info: [AnyHashable: Any] = [
            "chatScope": notice.scope,
            "conversationID": notice.conversationID,
            "messageID": notice.messageID
        ]
        if let profileID = notice.profileID {
            info[MobileNotificationRouter.destinationKey] = "chat"
            info[MobileNotificationRouter.profileIDKey] = profileID.uuidString
            if let channelID { info[MobileNotificationRouter.channelIDKey] = channelID }
        }
        content.userInfo = info
        let trigger = notice.date.map { UNTimeIntervalNotificationTrigger(timeInterval: max(1, $0.timeIntervalSinceNow), repeats: false) }
        try await center.add(UNNotificationRequest(identifier: notice.id, content: content, trigger: trigger))
    }

    func remove(ids: [String]) async {
        guard !isRunningTests, !ids.isEmpty else { return }
        center.removePendingNotificationRequests(withIdentifiers: ids)
        center.removeDeliveredNotifications(withIdentifiers: ids)
    }

    func removeAll(exceptScope: String?) async {
        guard !isRunningTests else { return }
        let pending = await center.pendingNotificationRequests().map(\.identifier)
        let delivered = await center.deliveredNotifications().map { $0.request.identifier }
        let keeps = exceptScope.map { "ios.chat.\($0)." }
        await remove(ids: Array(Set(pending + delivered)).filter {
            $0.hasPrefix("ios.chat.") && (keeps == nil || !$0.hasPrefix(keeps!))
        })
    }

    func removeReminders(scope: String, keepingIDs: Set<String>) async {
        guard !isRunningTests else { return }
        let pending = await center.pendingNotificationRequests().map(\.identifier)
        // 已按时显示的提醒留给用户查看；这里只清理尚未触发的旧计划。
        center.removePendingNotificationRequests(withIdentifiers: pending.filter {
            $0.hasPrefix("ios.chat.\(scope).reminder.") && !keepingIDs.contains($0)
        })
    }
}
