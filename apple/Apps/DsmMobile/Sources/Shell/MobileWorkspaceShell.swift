import DsmLocalization
import SwiftUI
import UIKit

/// 工作区自适应外壳：iPhone（紧凑宽度）使用自绘底栏，iPad（常规宽度）使用侧栏分栏。
/// 已访问的一级页面按工作区保活；切换 NAS 时整个外壳随工作区重建，旧页面状态全部释放。
struct MobileWorkspaceShell: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    @State private var state = MobileShellState()
    @Environment(\.horizontalSizeClass) private var sizeClass

    var body: some View {
        Group {
            if sizeClass == .regular {
                MobileSplitShell(model: model, context: context, state: state)
            } else {
                MobileCompactShell(model: model, context: context, state: state)
            }
        }
        .onChange(of: state.current, initial: true) { _, module in context.setVisibleModule(module) }
        .onChange(of: context.availableModules) { _, modules in state.retain(available: modules) }
        .onChange(of: model.notifications.pending, initial: true) { _, destination in
            guard let destination else { return }
            handleNotification(destination)
        }
        .task {
            if model.requestsSystemPermissions { MobileNotificationPermission.requestOnce(defaults: model.defaults) }
        }
    }

    private func handleNotification(_ destination: MobileNotificationRouter.Destination) {
        switch destination {
        case .taskCenter(let profileID):
            if let profileID, profileID != context.id, model.session.context(for: profileID) != nil {
                model.session.activate(profileID)
                return
            }
            _ = model.notifications.consume()
            state.push(.taskCenter)
        case .chat(let profileID, _):
            if profileID != context.id {
                if model.session.context(for: profileID) != nil {
                    model.session.activate(profileID)
                } else {
                    _ = model.notifications.consume()
                }
                return
            }
            if context.isAvailable(.chat) {
                state.select(.chat)
            }
            _ = model.notifications.consume()
        }
    }
}

private struct MobileCompactShell: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let state: MobileShellState
    @State private var keyboardVisible = false

    var body: some View {
        VStack(spacing: 0) {
            MobileModuleHost(model: model, context: context, state: state)
            if !keyboardVisible {
                MobileTabBar(model: model, context: context, state: state)
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: UIResponder.keyboardWillShowNotification)) { _ in
            keyboardVisible = true
        }
        .onReceive(NotificationCenter.default.publisher(for: UIResponder.keyboardWillHideNotification)) { _ in
            keyboardVisible = false
        }
    }
}

private struct MobileSplitShell: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let state: MobileShellState
    @State private var columns = NavigationSplitViewVisibility.all
    @Environment(\.lsPalette) private var palette

    var body: some View {
        NavigationSplitView(columnVisibility: $columns) {
            List(selection: Binding(get: { state.current }, set: { module in if let module { state.select(module) } })) {
                Section {
                    ForEach(context.availableModules.filter { $0 != .settings }) { module in
                        Label(module.title, systemImage: module.systemImage)
                            .accessibilityElement(children: .combine)
                            .tag(module)
                            .accessibilityIdentifier("sidebar.\(module.rawValue)")
                    }
                }
                Section {
                    Label(MobileModule.settings.title, systemImage: MobileModule.settings.systemImage)
                        .accessibilityElement(children: .combine)
                        .tag(MobileModule.settings)
                        .accessibilityIdentifier("sidebar.settings")
                }
            }
            .scrollContentBackground(.hidden)
            .background(palette.page.ignoresSafeArea())
            .navigationTitle(context.profile.displayName)
        } detail: {
            MobileModuleHost(model: model, context: context, state: state)
        }
        .navigationSplitViewStyle(.balanced)
        .tint(palette.accent)
    }
}

/// 保活容器：已访问页面全部保留，仅当前页可见；隐藏页不接收触摸与返回手势，也不参与无障碍。
private struct MobileModuleHost: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let state: MobileShellState

    var body: some View {
        ZStack {
            ForEach(state.visited) { module in
                let selected = module == state.current
                MobileModuleStack(model: model, context: context, state: state, module: module)
                    .opacity(selected ? 1 : 0)
                    .allowsHitTesting(selected)
                    .accessibilityHidden(!selected)
                    .zIndex(selected ? 1 : 0)
            }
        }
    }
}

private struct MobileModuleStack: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext
    let state: MobileShellState
    let module: MobileModule

    var body: some View {
        NavigationStack(path: Binding(get: { state.paths[module] ?? NavigationPath() },
                                      set: { state.paths[module] = $0 })) {
            VStack(spacing: 0) {
                MobileTopHeaderBar(model: model, context: context) {
                    state.push(.taskCenter)
                }
                root
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .navigationTitle(module.title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar(.hidden, for: .navigationBar)
            .navigationDestination(for: MobileShellRoute.self) { route in
                switch route {
                case .taskCenter:
                    MobileTaskCenterView(model: model)
                case .customizeTabBar:
                    MobileTabBarCustomizeView(settings: model.settings, available: context.availableModules,
                                              toasts: model.toasts)
                }
            }
        }
    }

    @ViewBuilder private var root: some View {
        switch module {
        case .files: MobileFilesRootView(context: context)
        case .photos: MobilePhotosRootView(context: context)
        case .chat: MobileChatRootView(context: context)
        case .nas: MobileNasRootView(context: context)
        case .downloads: MobileDownloadsRootView(context: context)
        case .containers: MobileContainersRootView(context: context)
        case .virtualMachines: MobileVirtualMachinesRootView(context: context)
        case .settings: MobileSettingsView(model: model, context: context)
        }
    }
}
