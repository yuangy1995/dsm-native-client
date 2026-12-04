import Foundation
import Observation
import UserNotifications

/// 统一处理点击本地通知后的页面跳转（任务中心或指定 NAS 的消息页）。
@MainActor
@Observable
final class MobileNotificationRouter: NSObject {
    enum Destination: Equatable, Sendable {
        case taskCenter(profileID: UUID?)
        case chat(profileID: UUID, channelID: Int?)
    }

    static let shared = MobileNotificationRouter()

    nonisolated static let destinationKey = "ls_dest"
    nonisolated static let profileIDKey = "ls_profile_id"
    nonisolated static let channelIDKey = "ls_channel_id"

    var pending: Destination?

    func install() {
        UNUserNotificationCenter.current().delegate = self
    }

    func consume() -> Destination? {
        defer { pending = nil }
        return pending
    }

    nonisolated static func postTaskNotification(identifier: String, title: String, body: String, profileID: UUID?) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.sound = .default
        var info: [AnyHashable: Any] = [destinationKey: "tasks"]
        if let profileID { info[profileIDKey] = profileID.uuidString }
        content.userInfo = info
        let request = UNNotificationRequest(identifier: identifier, content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }

    nonisolated static func postChatNotification(identifier: String, title: String, body: String,
                                                 profileID: UUID, channelID: Int?) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.sound = .default
        var info: [AnyHashable: Any] = [destinationKey: "chat", profileIDKey: profileID.uuidString]
        if let channelID { info[channelIDKey] = channelID }
        content.userInfo = info
        let request = UNNotificationRequest(identifier: identifier, content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }

    nonisolated static func parse(userInfo: [AnyHashable: Any]) -> Destination? {
        guard let dest = userInfo[destinationKey] as? String else { return nil }
        let profileID = (userInfo[profileIDKey] as? String).flatMap(UUID.init(uuidString:))
        switch dest {
        case "tasks":
            return .taskCenter(profileID: profileID)
        case "chat":
            guard let profileID else { return nil }
            let channelID = userInfo[channelIDKey] as? Int
            return .chat(profileID: profileID, channelID: channelID)
        default:
            return nil
        }
    }
}

extension MobileNotificationRouter: UNUserNotificationCenterDelegate {
    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification
    ) async -> UNNotificationPresentationOptions {
        [.banner, .sound]
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse
    ) async {
        guard let destination = Self.parse(userInfo: response.notification.request.content.userInfo) else { return }
        await MainActor.run {
            MobileNotificationRouter.shared.pending = destination
        }
    }
}
