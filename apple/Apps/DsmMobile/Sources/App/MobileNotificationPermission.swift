import Foundation
import UserNotifications

/// 首次进入工作区时申请一次通知权限；用户拒绝后不再反复打扰。
enum MobileNotificationPermission {
    static let requestedKey = "lanstash.mobile.notifications.requested.v1"

    @MainActor
    static func requestOnce(defaults: UserDefaults) {
        guard !defaults.bool(forKey: requestedKey) else { return }
        defaults.set(true, forKey: requestedKey)
        Task {
            let center = UNUserNotificationCenter.current()
            guard await center.notificationSettings().authorizationStatus == .notDetermined else { return }
            _ = try? await center.requestAuthorization(options: [.alert, .sound, .badge])
        }
    }
}
