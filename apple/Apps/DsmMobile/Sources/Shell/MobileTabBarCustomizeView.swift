import DsmLocalization
import SwiftUI

/// 自定义底栏：可用功能超过 4 项时最少保留 1 项、最多固定 3 项，支持上下排序与重置默认，“更多”与“设置”始终显示。
struct MobileTabBarCustomizeView: View {
    let settings: MobileAppSettings
    let available: [MobileModule]
    var toasts: LSToastCenter? = nil
    @Environment(\.lsPalette) private var palette

    private var modules: [MobileModule] { MobileModule.allCases.filter { $0 != .settings && available.contains($0) } }

    var body: some View {
        let layout = MobileTabBarLayout(available: available, customPins: settings.tabBarPins)
        ScrollView {
            VStack(spacing: 24) {
                if layout.isCustomizable {
                    LSFormSection(title: L10n.string("ios.tabbar.customize.count", layout.pinned.count, MobileTabBarLayout.pinLimit),
                                  footer: L10n.string("ios.tabbar.customize.footer")) {
                        ForEach(Array(layout.pinned.enumerated()), id: \.element.id) { index, module in
                            pinnedRow(module, index: index, layout: layout)
                        }
                    }
                    if !layout.overflow.isEmpty {
                        LSFormSection(title: L10n.string("ios.tabbar.customize.more-section")) {
                            ForEach(layout.overflow) { module in
                                row(module, pinned: false) { toggle(module, layout: layout) }
                                    .disabled(layout.pinned.count >= MobileTabBarLayout.pinLimit)
                            }
                        }
                    }
                } else {
                    LSFormSection(footer: L10n.string("ios.tabbar.customize.all-pinned")) {
                        ForEach(modules) { module in
                            row(module, pinned: true) {}.allowsHitTesting(false)
                        }
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.tabbar.customize"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if layout.isCustomizable {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.tabbar.customize.reset")) {
                        settings.tabBarPins = nil
                    }
                    .disabled(settings.tabBarPins == nil)
                    .accessibilityIdentifier("customize.reset")
                }
            }
        }
    }

    private func pinnedRow(_ module: MobileModule, index: Int, layout: MobileTabBarLayout) -> some View {
        let canUnpin = layout.pinned.count > MobileTabBarLayout.minPinned
        let canMoveUp = index > 0
        let canMoveDown = index < layout.pinned.count - 1
        return HStack(spacing: 4) {
            Button { toggle(module, layout: layout) } label: {
                HStack(spacing: 12) {
                    Image(systemName: module.systemImage)
                        .font(.system(size: 17, weight: .medium))
                        .foregroundStyle(palette.accent)
                        .frame(width: 24)
                    Text(module.title)
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    Spacer(minLength: 8)
                    Image(systemName: "checkmark.circle.fill")
                        .font(.system(size: 20))
                        .foregroundStyle(palette.accent.opacity(canUnpin ? 1 : 0.4))
                }
                .padding(.leading, 16)
                .padding(.trailing, 6)
                .frame(minHeight: LSMetrics.rowHeight)
                .contentShape(Rectangle())
            }
            .buttonStyle(MobileCustomizeRowStyle())
            .accessibilityAddTraits(.isSelected)
            .accessibilityIdentifier("customize.\(module.rawValue)")

            HStack(spacing: 2) {
                Button { move(module, by: -1, layout: layout) } label: {
                    Image(systemName: "chevron.up")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(canMoveUp ? .primary : Color.secondary.opacity(0.35))
                        .frame(width: 34, height: LSMetrics.touchTarget)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(!canMoveUp)
                .accessibilityLabel(L10n.string("ios.tabbar.customize.move-up"))
                .accessibilityIdentifier("customize.up.\(module.rawValue)")

                Button { move(module, by: 1, layout: layout) } label: {
                    Image(systemName: "chevron.down")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(canMoveDown ? .primary : Color.secondary.opacity(0.35))
                        .frame(width: 34, height: LSMetrics.touchTarget)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(!canMoveDown)
                .accessibilityLabel(L10n.string("ios.tabbar.customize.move-down"))
                .accessibilityIdentifier("customize.down.\(module.rawValue)")
            }
            .padding(.trailing, 8)
        }
    }

    private func row(_ module: MobileModule, pinned: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                Image(systemName: module.systemImage).font(.system(size: 17, weight: .medium))
                    .foregroundStyle(.secondary).frame(width: 24)
                Text(module.title).foregroundStyle(.primary)
                Spacer(minLength: 8)
                Image(systemName: pinned ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 20))
                    .foregroundStyle(pinned ? palette.accent : Color.secondary.opacity(0.5))
            }
            .padding(.horizontal, 16)
            .frame(minHeight: LSMetrics.rowHeight)
            .contentShape(Rectangle())
        }
        .buttonStyle(MobileCustomizeRowStyle())
        .accessibilityAddTraits(pinned ? .isSelected : [])
        .accessibilityIdentifier("customize.\(module.rawValue)")
    }

    private func toggle(_ module: MobileModule, layout: MobileTabBarLayout) {
        if let updated = layout.toggling(module) {
            settings.tabBarPins = updated
        } else if layout.pinned.contains(module), layout.pinned.count <= MobileTabBarLayout.minPinned {
            toasts?.show(L10n.string("ios.tabbar.customize.min-one"), kind: .info)
        }
    }

    private func move(_ module: MobileModule, by offset: Int, layout: MobileTabBarLayout) {
        guard let updated = layout.moving(module, by: offset) else { return }
        settings.tabBarPins = updated
    }
}

private struct MobileCustomizeRowStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled
    @Environment(\.lsPalette) private var palette

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(configuration.isPressed ? palette.fill : .clear)
            .opacity(isEnabled ? 1 : 0.45)
    }
}
