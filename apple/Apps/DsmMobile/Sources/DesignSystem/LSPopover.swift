import SwiftUI

/// 贴靠触发点的纯白／深墨气泡菜单；iPhone 上同样保持气泡形态，不退化为半屏面板。
private struct LSPopoverModifier<Menu: View>: ViewModifier {
    @Binding var isPresented: Bool
    let arrowEdge: Edge
    @ViewBuilder let menu: () -> Menu
    @Environment(\.lsPalette) private var palette

    func body(content: Content) -> some View {
        content.popover(isPresented: $isPresented, arrowEdge: arrowEdge) {
            ViewThatFits(in: .vertical) {
                menuContent
                ScrollView {
                    menuContent
                }
                .scrollBounceBehavior(.basedOnSize)
            }
            .frame(minWidth: 210, maxHeight: 380)
            .presentationCompactAdaptation(.popover)
            .presentationBackground(palette.surface)
        }
    }

    private var menuContent: some View {
        VStack(spacing: 0) {
            menu()
        }
        .padding(.vertical, 6)
        .fixedSize(horizontal: false, vertical: true)
    }
}

extension View {
    func lsPopover<Menu: View>(isPresented: Binding<Bool>, arrowEdge: Edge = .top,
                               @ViewBuilder menu: @escaping () -> Menu) -> some View {
        modifier(LSPopoverModifier(isPresented: isPresented, arrowEdge: arrowEdge, menu: menu))
    }
}

/// 气泡菜单中的一行操作。
struct LSMenuRow: View {
    let title: String
    let systemImage: String
    var role: ButtonRole?
    var isSelected = false
    let action: () -> Void
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Button(role: role, action: action) {
            HStack(spacing: 12) {
                Image(systemName: systemImage)
                    .font(.system(size: 16, weight: .medium))
                    .frame(width: 24)
                    .foregroundStyle(role == .destructive ? palette.danger : (isSelected ? palette.accent : .secondary))
                Text(title)
                    .foregroundStyle(role == .destructive ? palette.danger : (isSelected ? palette.accent : .primary))
                Spacer(minLength: 12)
                if isSelected {
                    Image(systemName: "checkmark").font(.footnote.weight(.bold)).foregroundStyle(palette.accent)
                }
            }
            .font(.body)
            .padding(.horizontal, 16)
            .frame(minHeight: LSMetrics.touchTarget)
            .contentShape(Rectangle())
        }
        .buttonStyle(LSMenuRowStyle())
        .accessibilityAddTraits(isSelected ? .isSelected : [])
    }
}

private struct LSMenuRowStyle: ButtonStyle {
    @Environment(\.lsPalette) private var palette
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.background(configuration.isPressed ? palette.fill : .clear)
    }
}

struct LSMenuDivider: View {
    @Environment(\.lsPalette) private var palette
    var body: some View { Rectangle().fill(palette.separator).frame(height: 1).padding(.vertical, 4) }
}
