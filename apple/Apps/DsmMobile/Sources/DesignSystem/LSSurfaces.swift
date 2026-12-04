import SwiftUI

/// 纯白／深墨卡片：1px 细描边与轻柔阴影。
struct LSCardSurface: ViewModifier {
    var radius: CGFloat = LSMetrics.cardRadius
    var elevated = false
    @Environment(\.lsPalette) private var palette

    func body(content: Content) -> some View {
        content
            .background(palette.surface, in: RoundedRectangle(cornerRadius: radius, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(palette.stroke, lineWidth: 1))
            .shadow(color: palette.shadow, radius: elevated ? 24 : 8, y: elevated ? 10 : 2)
    }
}

/// 页面底色铺满安全区，列表和滚动区不再透出系统灰蓝背景。
struct LSPageBackground: ViewModifier {
    @Environment(\.lsPalette) private var palette

    func body(content: Content) -> some View {
        content
            .scrollContentBackground(.hidden)
            .background(palette.page.ignoresSafeArea())
            .toolbarBackground(palette.page, for: .navigationBar)
    }
}

extension View {
    func lsCard(radius: CGFloat = LSMetrics.cardRadius, elevated: Bool = false) -> some View {
        modifier(LSCardSurface(radius: radius, elevated: elevated))
    }

    func lsPageBackground() -> some View { modifier(LSPageBackground()) }
}

/// 主操作按钮：主题蓝实底，按下轻微缩放。
struct LSPrimaryButtonStyle: ButtonStyle {
    var role: ButtonRole?
    @Environment(\.isEnabled) private var isEnabled
    @Environment(\.lsPalette) private var palette

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.semibold))
            .foregroundStyle(.white)
            .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
            .background(role == .destructive ? palette.danger : palette.accent,
                        in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius + 2, style: .continuous))
            .opacity(isEnabled ? (configuration.isPressed ? 0.85 : 1) : 0.45)
            .scaleEffect(configuration.isPressed ? 0.98 : 1)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

/// 次要按钮：表面内的浅灰填充。
struct LSSecondaryButtonStyle: ButtonStyle {
    @Environment(\.lsPalette) private var palette

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.medium))
            .foregroundStyle(.primary)
            .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius + 2, style: .continuous))
            .opacity(configuration.isPressed ? 0.75 : 1)
    }
}

/// 统一空状态：图标、原因与可选的下一步操作。
struct LSEmptyState<Action: View>: View {
    let systemImage: String
    let title: String
    var message: String?
    @ViewBuilder var action: () -> Action
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 14) {
            Image(systemName: systemImage)
                .font(.system(size: 40, weight: .light))
                .foregroundStyle(palette.accent)
                .frame(width: 84, height: 84)
                .background(palette.accent.opacity(0.1), in: Circle())
            Text(title).font(.title3.weight(.semibold)).multilineTextAlignment(.center)
            if let message {
                Text(message).font(.subheadline).foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
            action().padding(.top, 6)
        }
        .padding(32)
        .frame(maxWidth: 420)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

extension LSEmptyState where Action == EmptyView {
    init(systemImage: String, title: String, message: String? = nil) {
        self.init(systemImage: systemImage, title: title, message: message) { EmptyView() }
    }
}
