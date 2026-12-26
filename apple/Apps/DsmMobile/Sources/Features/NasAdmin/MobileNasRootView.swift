import DsmCore
import DsmLocalization
import SwiftUI

/// 设备管理（NAS Admin）一级页面：
/// - 单层下划线顶部分类栏（概览 / 存储 / 套件 / 计划任务 / 用户 / 日志）
/// - 按需展开搜索栏（套件 / 用户 / 日志）
/// - 页签保鲜（45 秒窗口 0ms 复用，超时后台静默刷新）与可见性控制（隐藏时暂停概览轮询）
struct MobileNasRootView: View {
    let context: MobileWorkspaceContext

    @State private var store: MobileNasAdminStore
    @State private var userEditorRoute: MobileNasUserEditorRoute?
    @State private var isStorageAnalysisPresented = false
    @Environment(\.lsPalette) private var palette

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobileNasAdminStore(context: context))
    }

    var body: some View {
        VStack(spacing: 0) {
            topTabHeader
            if store.isSearchExpanded && store.selectedTab.supportsSearch {
                searchBar
                    .transition(.move(edge: .top).combined(with: .opacity))
            }
            contentArea
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .animation(.easeOut(duration: 0.18), value: store.isSearchExpanded)
        .lsPageBackground()
        .task {
            await store.handleAppear()
        }
        .onChange(of: context.isVisible(.nas)) { _, visible in
            Task { await store.handleVisibilityChanged(visible) }
        }
        .onChange(of: context.connectionRevision) { _, _ in
            Task { await store.refreshCurrentTab() }
        }
        .navigationDestination(item: $userEditorRoute) { route in
            MobileNasUserEditorView(store: store, route: route)
        }
        .navigationDestination(isPresented: $isStorageAnalysisPresented) {
            MobileNasStorageAnalysisView(context: context)
        }
    }

    // MARK: - 顶部单层下划线页签栏

    private var topTabHeader: some View {
        HStack(spacing: 4) {
            ScrollViewReader { proxy in
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 18) {
                        ForEach(MobileNasTab.allCases) { tab in
                            let selected = store.selectedTab == tab
                            Button {
                                Task { await store.switchTab(tab) }
                            } label: {
                                VStack(spacing: 8) {
                                    Text(L10n.string(tab.titleKey))
                                        .font(.subheadline.weight(selected ? .semibold : .regular))
                                        .foregroundStyle(selected ? palette.accent : .secondary)
                                        .lineLimit(1)
                                    Rectangle()
                                        .fill(selected ? palette.accent : .clear)
                                        .frame(height: 2.5)
                                        .clipShape(Capsule())
                                }
                                .padding(.top, 10)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .id(tab)
                            .accessibilityAddTraits(selected ? .isSelected : [])
                            .accessibilityIdentifier("nas.tab.\(tab.rawValue)")
                        }
                    }
                    .padding(.leading, 16)
                    .padding(.trailing, 8)
                }
                .onChange(of: store.selectedTab) { _, tab in
                    withAnimation(.easeOut(duration: 0.2)) {
                        proxy.scrollTo(tab, anchor: .center)
                    }
                }
            }

            HStack(spacing: 2) {
                if store.selectedTab.supportsSearch {
                    Button {
                        withAnimation(.easeOut(duration: 0.18)) {
                            store.toggleSearch()
                        }
                    } label: {
                        Image(systemName: store.isSearchExpanded ? "xmark" : "magnifyingglass")
                            .font(.system(size: 16, weight: .medium))
                            .foregroundStyle(
                                store.isSearchExpanded || !store.currentSearchQuery.isEmpty
                                    ? palette.accent
                                    : .secondary
                            )
                            .frame(width: 36, height: 36)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.nas.search.toggle"))
                    .accessibilityIdentifier("nas.search.toggle")
                }

                if store.selectedTab == .users {
                    Button {
                        userEditorRoute = .create
                    } label: {
                        Image(systemName: "person.badge.plus")
                            .font(.system(size: 16, weight: .medium))
                            .foregroundStyle(palette.accent)
                            .frame(width: 36, height: 36)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.nas.users.create.title"))
                    .accessibilityIdentifier("nas.users.add")
                }

                Button {
                    Task { await store.refreshCurrentTab() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 15, weight: .medium))
                        .foregroundStyle(.secondary)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.nas.refresh"))
                .accessibilityIdentifier("nas.refresh")
            }
            .padding(.trailing, 10)
        }
        .background(palette.page)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private var searchBar: some View {
        let placeholderKey: String = {
            switch store.selectedTab {
            case .packages: "ios.nas.packages.search.placeholder"
            case .users: "ios.nas.users.search.placeholder"
            case .logs: "ios.nas.logs.search.placeholder"
            case .overview, .storage, .tasks: "ios.nas.search.placeholder"
            }
        }()
        return HStack(spacing: 10) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 15, weight: .medium))
                .foregroundStyle(.secondary)
            TextField(
                L10n.string(placeholderKey),
                text: Binding(
                    get: { store.currentSearchQuery },
                    set: { store.currentSearchQuery = $0 }
                )
            )
            .font(.subheadline)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            if !store.currentSearchQuery.isEmpty {
                Button {
                    store.currentSearchQuery = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .foregroundStyle(.tertiary)
                        .frame(width: 28, height: 28)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.form.clear"))
            }
        }
        .padding(.horizontal, 12)
        .frame(height: 40)
        .lsCard(radius: LSMetrics.fieldRadius)
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.vertical, 8)
    }

    @ViewBuilder
    private var contentArea: some View {
        switch store.selectedTab {
        case .overview:
            MobileNasOverviewView(store: store)
        case .storage:
            MobileNasStorageView(store: store) {
                isStorageAnalysisPresented = true
            }
        case .packages:
            MobileNasPackagesView(store: store)
        case .tasks:
            MobileNasTasksView(store: store)
        case .users:
            MobileNasUsersView(store: store, onEditUser: { userEditorRoute = .edit(username: $0) }, onCreateUser: { userEditorRoute = .create })
        case .logs:
            MobileNasLogsView(store: store)
        }
    }
}

// MARK: - 共享轻视觉组件

struct MobileNasSectionTitle: View {
    let title: String
    var trailing: String?

    var body: some View {
        HStack {
            Text(title)
                .font(.footnote.weight(.semibold))
                .foregroundStyle(.secondary)
                .accessibilityAddTraits(.isHeader)
            Spacer()
            if let trailing {
                Text(trailing)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
        }
        .padding(.horizontal, 4)
    }
}

struct MobileNasStatusBadge: View {
    let title: String
    let level: MobileStorageHealthLevel
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let tint = badgeColor
        Text(title)
            .font(.caption.weight(.semibold))
            .foregroundStyle(tint)
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .background(tint.opacity(0.12), in: Capsule())
    }

    private var badgeColor: Color {
        switch level {
        case .healthy: palette.success
        case .warning: Color(red: 0.90, green: 0.56, blue: 0.14)
        case .critical: palette.danger
        case .working: palette.accent
        case .unknown: .secondary
        }
    }
}

struct MobileNasSoftProgressBar: View {
    let fraction: Double
    var tint: Color?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let clamped = min(max(fraction, 0), 1)
        let resolvedTint: Color = tint ?? (clamped >= 0.9 ? palette.danger : (clamped >= 0.78 ? Color(red: 0.90, green: 0.56, blue: 0.14) : palette.accent))
        GeometryReader { proxy in
            ZStack(alignment: .leading) {
                Capsule().fill(palette.fill)
                Capsule()
                    .fill(resolvedTint)
                    .frame(width: max(clamped > 0 ? 6 : 0, proxy.size.width * clamped))
            }
        }
        .frame(height: 7)
    }
}

struct MobileNasLoadingState: View {
    let message: String

    var body: some View {
        VStack(spacing: 12) {
            ProgressView()
                .controlSize(.regular)
            Text(message)
                .font(.subheadline)
                .foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
