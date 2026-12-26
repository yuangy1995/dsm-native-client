import Observation
import UIKit

/// 统一管理移动端媒体查看器的横竖屏切换与方向锁定，退出查看器时恢复系统默认方向。
@MainActor
@Observable
final class MobileOrientationController {
    static let shared = MobileOrientationController()

    private(set) var supportedOrientations: UIInterfaceOrientationMask = .allButUpsideDown
    private(set) var isLandscapeLocked = false

    private init() {}

    /// 当前活跃窗口是否处于横屏方向。
    var isCurrentlyLandscape: Bool {
        if let orientation = activeWindowScene?.interfaceOrientation, orientation != .unknown {
            return orientation.isLandscape
        }
        return isLandscapeLocked
    }

    func toggleLandscape() {
        setLandscape(!isCurrentlyLandscape)
    }

    func setLandscape(_ landscape: Bool) {
        isLandscapeLocked = landscape
        supportedOrientations = landscape ? .landscapeRight : .portrait
        applyOrientationUpdate(to: supportedOrientations)
    }

    /// 退出视频查看器时始终调用，恢复默认自由方向并在手机横屏状态下平滑回切竖屏。
    func resetToDefault() {
        let wasRestricted = isLandscapeLocked || supportedOrientations != .allButUpsideDown
        let wasLandscape = isCurrentlyLandscape
        isLandscapeLocked = false
        supportedOrientations = .allButUpsideDown
        guard wasRestricted else { return }
        if UIDevice.current.userInterfaceIdiom == .phone && wasLandscape {
            applyOrientationUpdate(to: .portrait)
            Task { @MainActor [weak self] in
                try? await Task.sleep(for: .milliseconds(250))
                guard let self, !self.isLandscapeLocked else { return }
                self.notifySupportedOrientationsChanged()
            }
        } else {
            notifySupportedOrientationsChanged()
        }
    }

    private var activeWindowScene: UIWindowScene? {
        UIApplication.shared.connectedScenes
            .compactMap { $0 as? UIWindowScene }
            .first { $0.activationState == .foregroundActive }
            ?? UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first
    }

    private func applyOrientationUpdate(to mask: UIInterfaceOrientationMask) {
        notifySupportedOrientationsChanged()
        guard let scene = activeWindowScene else { return }
        scene.requestGeometryUpdate(.iOS(interfaceOrientations: mask)) { _ in }
    }

    private func notifySupportedOrientationsChanged() {
        for scene in UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }) {
            for window in scene.windows {
                window.rootViewController?.setNeedsUpdateOfSupportedInterfaceOrientations()
                var presented = window.rootViewController?.presentedViewController
                while let controller = presented {
                    controller.setNeedsUpdateOfSupportedInterfaceOrientations()
                    presented = controller.presentedViewController
                }
            }
        }
    }
}

/// 轻量化 UIKit 代理，向系统报告当前允许的界面旋转方向。
@MainActor
final class DsmMobileAppDelegate: NSObject, UIApplicationDelegate {
    func application(
        _ application: UIApplication,
        supportedInterfaceOrientationsFor window: UIWindow?
    ) -> UIInterfaceOrientationMask {
        MobileOrientationController.shared.supportedOrientations
    }
}
