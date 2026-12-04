import SwiftUI

/// App 外观偏好；雾白、深墨与 macOS 同名主题保持一致。原始值沿用既有偏好存储。
enum LSAppearance: String, CaseIterable, Identifiable {
    case system
    case fog = "light"
    case ink = "dark"

    var id: String { rawValue }

    var colorScheme: ColorScheme? {
        switch self {
        case .system: nil
        case .fog: .light
        case .ink: .dark
        }
    }

    var titleKey: String {
        switch self {
        case .system: "appearance.system"
        case .fog: "appearance.fog"
        case .ink: "appearance.ink"
        }
    }

    var systemImage: String {
        switch self {
        case .system: "circle.lefthalf.filled"
        case .fog: "sun.max"
        case .ink: "moon"
        }
    }
}

/// 统一色板：卡片、弹窗、菜单与底栏只使用纯白或深墨表面，不使用系统材质染色。
struct LSPalette {
    let scheme: ColorScheme

    private var isDark: Bool { scheme == .dark }

    /// 页面底色：浅色为柔和雾灰，暗色为深墨。
    var page: Color { isDark ? Color(red: 0.067, green: 0.078, blue: 0.094) : Color(red: 0.949, green: 0.957, blue: 0.969) }
    /// 卡片与弹窗表面。
    var surface: Color { isDark ? Color(red: 0.118, green: 0.137, blue: 0.161) : .white }
    /// 表面上的次级填充，例如弹窗内输入框。
    var fill: Color { isDark ? Color.white.opacity(0.07) : Color(red: 0.945, green: 0.953, blue: 0.965) }
    var stroke: Color { isDark ? Color.white.opacity(0.09) : Color.black.opacity(0.06) }
    var separator: Color { isDark ? Color.white.opacity(0.08) : Color.black.opacity(0.07) }
    var shadow: Color { isDark ? Color.black.opacity(0.45) : Color(red: 0.12, green: 0.18, blue: 0.28).opacity(0.10) }
    var scrim: Color { Color.black.opacity(isDark ? 0.5 : 0.28) }
    var accent: Color { isDark ? Color(red: 0.36, green: 0.64, blue: 0.98) : Color(red: 0.16, green: 0.45, blue: 0.93) }
    var success: Color { Color(red: 0.20, green: 0.70, blue: 0.40) }
    var danger: Color { Color(red: 0.90, green: 0.27, blue: 0.27) }
    var dangerFill: Color { danger.opacity(isDark ? 0.16 : 0.08) }
}

enum LSMetrics {
    static let cardRadius: CGFloat = 16
    static let dialogRadius: CGFloat = 22
    static let fieldRadius: CGFloat = 12
    static let rowHeight: CGFloat = 50
    static let pagePadding: CGFloat = 16
    static let touchTarget: CGFloat = 44
}

extension EnvironmentValues {
    var lsPalette: LSPalette { LSPalette(scheme: colorScheme) }
}
