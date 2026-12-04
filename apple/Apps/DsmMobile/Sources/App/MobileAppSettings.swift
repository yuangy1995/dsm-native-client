import Foundation
import Observation

/// 仅保存在本机的 App 偏好，与 NAS 配置和账号无关。
@MainActor
@Observable
final class MobileAppSettings {
    static let appearanceKey = "lanstash.mobile.settings.appearance.v1"
    static let tabBarPinsKey = "lanstash.mobile.settings.tab-bar-pins.v1"
    static let cellularTransferGuardKey = "lanstash.mobile.settings.cellular-transfer-guard.v1"

    private let defaults: UserDefaults

    var appearance: LSAppearance {
        didSet { defaults.set(appearance.rawValue, forKey: Self.appearanceKey) }
    }

    /// 底栏自定义固定项；`nil` 表示使用默认（文件）。
    var tabBarPins: [MobileModule]? {
        didSet { defaults.set(tabBarPins?.map(\.rawValue), forKey: Self.tabBarPinsKey) }
    }

    /// 移动网络流量提醒与自动暂停保护；默认开启。
    var cellularTransferGuard: Bool {
        didSet { defaults.set(cellularTransferGuard, forKey: Self.cellularTransferGuardKey) }
    }

    init(defaults: UserDefaults) {
        self.defaults = defaults
        appearance = defaults.string(forKey: Self.appearanceKey).flatMap(LSAppearance.init(rawValue:)) ?? .system
        tabBarPins = defaults.stringArray(forKey: Self.tabBarPinsKey)?.compactMap(MobileModule.init(rawValue:))
        if defaults.object(forKey: Self.cellularTransferGuardKey) != nil {
            cellularTransferGuard = defaults.bool(forKey: Self.cellularTransferGuardKey)
        } else {
            cellularTransferGuard = true
        }
    }
}
