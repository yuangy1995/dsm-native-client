import DsmCore
import DsmLocalization
import SwiftUI

extension LSPalette {
    /// 连接方式指示点：局域网绿色、外网主题蓝、中转橙色。
    func routeTint(_ route: MobileRoute) -> Color {
        switch route {
        case .lan: success
        case .internet: accent
        case .relay: Color(red: 0.96, green: 0.58, blue: 0.16)
        }
    }
}

/// 一级页面全宽自定义顶栏：左侧完整展示当前 NAS 与连接方式，右侧展示任务中心入口。
/// 仅用于根模块视图，推入的子页面继续使用系统原生导航栏与返回按钮。
struct MobileTopHeaderBar: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let openTaskCenter: () -> Void
    @Environment(\.lsPalette) private var palette

    var body: some View {
        HStack(spacing: 12) {
            MobileNasSwitcher(model: model, context: context)
                .layoutPriority(1)
            Spacer(minLength: 8)
            MobileTaskCenterButton(count: model.tasks.activeCount, action: openTaskCenter)
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .frame(height: 52)
        .frame(maxWidth: .infinity)
        .background(palette.surface.ignoresSafeArea(edges: .top))
        .overlay(alignment: .bottom) { Rectangle().fill(palette.separator).frame(height: 1) }
    }
}

/// 顶栏左侧：当前 NAS 胶囊（完整名称、在线数量与路线状态），轻点切换、一键连接离线设备、断开或添加 NAS。
struct MobileNasSwitcher: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    @State private var showsMenu = false
    @Environment(\.lsPalette) private var palette

    private var session: MobileSessionModel { model.session }
    private var offlineProfiles: [NasProfile] {
        session.profiles.filter { !session.isOnline($0) }
    }

    var body: some View {
        Button { showsMenu = true } label: {
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 6) {
                        Text(context.profile.displayName)
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                            .truncationMode(.tail)
                        if session.contexts.count > 1 {
                            Text(session.contexts.count, format: .number)
                                .font(.caption2.weight(.bold))
                                .monospacedDigit()
                                .foregroundStyle(.white)
                                .padding(.horizontal, 5)
                                .frame(minWidth: 18, minHeight: 16)
                                .background(palette.accent, in: Capsule())
                                .fixedSize()
                        }
                    }
                    HStack(spacing: 5) {
                        Circle()
                            .fill(palette.routeTint(context.workspace.route))
                            .frame(width: 7, height: 7)
                        Text(context.workspace.route.title)
                            .font(.caption2.weight(.medium))
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                }
                Image(systemName: "chevron.down")
                    .font(.caption2.weight(.bold))
                    .foregroundStyle(.secondary)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .frame(minHeight: 40)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
        .accessibilityLabel(L10n.string("ios.shell.nas.label", context.profile.displayName, context.workspace.route.title))
        .accessibilityValue(session.contexts.count > 1 ? L10n.string("ios.shell.nas.online-count", session.contexts.count) : "")
        .accessibilityIdentifier("shell.nas")
        .lsPopover(isPresented: $showsMenu, arrowEdge: .top) {
            ForEach(session.contexts) { item in
                onlineRow(item)
            }
            if !offlineProfiles.isEmpty {
                LSMenuDivider()
                ForEach(offlineProfiles) { profile in
                    offlineRow(profile)
                }
            }
            LSMenuDivider()
            LSMenuRow(title: L10n.string("ios.shell.nas.add"), systemImage: "plus.circle") {
                showsMenu = false
                session.isAddingDevice = true
            }
            .accessibilityIdentifier("shell.nas.add")
        }
    }

    private func onlineRow(_ item: MobileWorkspaceContext) -> some View {
        let isCurrent = item.id == context.id
        return HStack(spacing: 6) {
            Button {
                showsMenu = false
                session.activate(item.id)
            } label: {
                HStack(spacing: 12) {
                    Circle()
                        .fill(palette.routeTint(item.workspace.route))
                        .frame(width: 8, height: 8)
                        .frame(width: 20)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(item.profile.displayName)
                            .font(.body.weight(isCurrent ? .semibold : .regular))
                            .foregroundStyle(isCurrent ? palette.accent : .primary)
                            .lineLimit(1)
                        Text(item.workspace.route.title)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                    Spacer(minLength: 8)
                    if isCurrent {
                        Image(systemName: "checkmark")
                            .font(.footnote.weight(.bold))
                            .foregroundStyle(palette.accent)
                    }
                }
                .padding(.leading, 14)
                .frame(minHeight: 52)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityAddTraits(isCurrent ? .isSelected : [])
            .accessibilityIdentifier("shell.nas.item")
            Button {
                showsMenu = false
                session.disconnect(item.id)
            } label: {
                Text(L10n.string("ios.shell.nas.disconnect.short"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(palette.danger)
                    .padding(.horizontal, 10)
                    .frame(minHeight: 30)
                    .background(palette.dangerFill, in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.shell.nas.disconnect", item.profile.displayName))
            .accessibilityIdentifier("shell.nas.disconnect")
        }
        .padding(.trailing, 12)
        .frame(minWidth: 270)
    }

    private func offlineRow(_ profile: NasProfile) -> some View {
        HStack(spacing: 6) {
            Button {
                showsMenu = false
                session.connect(profile)
            } label: {
                HStack(spacing: 12) {
                    Circle()
                        .fill(Color.secondary.opacity(0.45))
                        .frame(width: 8, height: 8)
                        .frame(width: 20)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(profile.displayName)
                            .font(.body)
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                        Text(L10n.string("ios.shell.nas.offline"))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                    }
                    Spacer(minLength: 8)
                }
                .padding(.leading, 14)
                .frame(minHeight: 52)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("shell.nas.offline-item")
            Button {
                showsMenu = false
                session.connect(profile)
            } label: {
                Text(L10n.string("ios.connect.connect"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 10)
                    .frame(minHeight: 30)
                    .background(palette.accent, in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("shell.nas.connect")
        }
        .padding(.trailing, 12)
        .frame(minWidth: 270)
    }
}

/// 顶栏右侧：任务中心入口。角标位于按钮外缘，不被裁切，超过 99 显示“99+”。
struct MobileTaskCenterButton: View {
    let count: Int
    let action: () -> Void
    @Environment(\.lsPalette) private var palette

    static func badgeText(_ count: Int) -> String {
        count > 99 ? L10n.string("ios.tasks.badge.overflow") : count.formatted()
    }

    var body: some View {
        Button(action: action) {
            ZStack(alignment: .topTrailing) {
                Image(systemName: "arrow.up.arrow.down.circle")
                    .font(.system(size: 20, weight: .medium))
                    .foregroundStyle(count > 0 ? palette.accent : .primary)
                    .frame(width: 36, height: 36)
                    .background(count > 0 ? palette.accent.opacity(0.12) : palette.fill, in: Circle())
                    .frame(width: LSMetrics.touchTarget, height: LSMetrics.touchTarget)
                if count > 0 {
                    Text(Self.badgeText(count))
                        .font(.system(size: 11, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(.white)
                        .padding(.horizontal, 5)
                        .frame(minWidth: 18, minHeight: 18)
                        .background(palette.danger, in: Capsule())
                        .overlay(Capsule().strokeBorder(palette.surface, lineWidth: 1.5))
                        .fixedSize()
                        .offset(x: 2, y: 0)
                }
            }
            .frame(minWidth: LSMetrics.touchTarget, minHeight: LSMetrics.touchTarget)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(L10n.string("ios.tasks.title"))
        .accessibilityValue(count > 0 ? L10n.string("ios.tasks.active-count", count) : "")
        .accessibilityIdentifier("shell.tasks")
    }
}

/// iPhone 底栏：纯白／深墨表面，严格不超过 5 项。
struct MobileTabBar: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let state: MobileShellState
    @State private var showsMore = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let layout = MobileTabBarLayout(available: context.availableModules, customPins: model.settings.tabBarPins)
        HStack(spacing: 0) {
            ForEach(layout.pinned) { module in
                item(module)
            }
            if layout.showsMore {
                moreItem(layout)
            }
            item(.settings)
        }
        .padding(.top, 4)
        .frame(maxWidth: .infinity)
        .background(palette.surface.ignoresSafeArea(edges: .bottom))
        .overlay(alignment: .top) { Rectangle().fill(palette.separator).frame(height: 1) }
    }

    private func item(_ module: MobileModule) -> some View {
        Button { state.select(module) } label: {
            MobileTabItemLabel(systemImage: module.systemImage, title: module.title, selected: state.current == module)
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("tab.\(module.rawValue)")
    }

    private func moreItem(_ layout: MobileTabBarLayout) -> some View {
        let shown = layout.moreSlotModule(current: state.current)
        return Button { showsMore = true } label: {
            MobileTabItemLabel(systemImage: shown?.systemImage ?? "ellipsis.circle",
                               title: shown?.title ?? L10n.string("ios.common.more"), selected: shown != nil)
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("tab.more")
        .lsPopover(isPresented: $showsMore, arrowEdge: .bottom) {
            ForEach(layout.overflow) { module in
                LSMenuRow(title: module.title, systemImage: module.systemImage, isSelected: state.current == module) {
                    showsMore = false
                    state.select(module)
                }
                .accessibilityIdentifier("more.\(module.rawValue)")
            }
            LSMenuDivider()
            LSMenuRow(title: L10n.string("ios.tabbar.customize"), systemImage: "slider.horizontal.3") {
                showsMore = false
                state.push(.customizeTabBar)
            }
            .accessibilityIdentifier("more.customize")
        }
    }
}

private struct MobileTabItemLabel: View {
    let systemImage: String
    let title: String
    let selected: Bool
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 3) {
            Image(systemName: systemImage)
                .font(.system(size: 20, weight: selected ? .semibold : .regular))
                .symbolVariant(selected ? .fill : .none)
                .frame(height: 24)
            Text(title).font(.caption2.weight(.medium)).lineLimit(1)
        }
        .foregroundStyle(selected ? palette.accent : .secondary)
        .frame(maxWidth: .infinity, minHeight: 49)
        .contentShape(Rectangle())
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(selected ? [.isSelected, .isButton] : .isButton)
    }
}
