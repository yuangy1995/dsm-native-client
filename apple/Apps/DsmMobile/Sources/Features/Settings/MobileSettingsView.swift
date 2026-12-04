import DsmLocalization
import SwiftUI

/// App 设置：顶部清爽不重复放置设备摘要，按分组收拢，底部是独立的退出登录卡片。
struct MobileSettingsView: View {
    let model: MobileAppModel
    let context: MobileWorkspaceContext

    @Environment(AppLanguageStore.self) private var language
    @Environment(\.lsPalette) private var palette
    @Environment(\.scenePhase) private var scenePhase
    @State private var showsAppearance = false
    @State private var showsLanguage = false
    @State private var confirmsClearCache = false
    @State private var confirmsLogout = false
    @State private var cacheBytes: Int64?
    @State private var isClearingCache = false
    @State private var permissionsModel = MobilePermissionsModel()

    private let cacheManager = MobileCacheManager.live

    var body: some View {
        @Bindable var settings = model.settings
        let tabLayout = MobileTabBarLayout(available: context.availableModules, customPins: settings.tabBarPins)

        ScrollView {
            VStack(spacing: 24) {
                LSFormSection(title: L10n.string("ios.settings.section.display_navigation")) {
                    Button { showsAppearance = true } label: {
                        LSValueRow(
                            systemImage: "paintpalette",
                            label: L10n.string("ios.settings.appearance"),
                            value: L10n.string(settings.appearance.titleKey)
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.appearance")

                    Button { showsLanguage = true } label: {
                        LSValueRow(
                            systemImage: "globe",
                            label: L10n.string("ios.settings.language"),
                            value: L10n.string(languageKey(language.selection))
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.language")
                    .lsPopover(isPresented: $showsLanguage) {
                        ForEach(AppLanguageSelection.allCases) { option in
                            LSMenuRow(
                                title: L10n.string(languageKey(option)),
                                systemImage: "character.bubble",
                                isSelected: language.selection == option
                            ) {
                                language.selection = option
                                showsLanguage = false
                            }
                        }
                    }

                    NavigationLink(value: MobileShellRoute.customizeTabBar) {
                        LSValueRow(
                            systemImage: "square.grid.2x2",
                            label: L10n.string("ios.tabbar.customize"),
                            value: "\(tabLayout.pinned.count) / \(MobileTabBarLayout.pinLimit)"
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.customizeTabBar")
                }

                LSFormSection(
                    title: L10n.string("ios.settings.section.network_storage"),
                    footer: L10n.string("ios.settings.cellular_guard.footer")
                ) {
                    LSToggleRow(
                        systemImage: "antenna.radiowaves.left.and.right",
                        label: L10n.string("ios.settings.cellular_guard"),
                        isOn: $settings.cellularTransferGuard,
                        identifier: "settings.cellularGuard"
                    )

                    Button { handleClearCacheTap() } label: {
                        LSValueRow(
                            systemImage: "trash",
                            label: L10n.string("ios.settings.cache.clear"),
                            value: cacheValueText,
                            showsChevron: false
                        )
                    }
                    .buttonStyle(.plain)
                    .disabled(isClearingCache)
                    .accessibilityIdentifier("settings.clearCache")
                }

                LSFormSection(
                    title: L10n.string("ios.settings.section.files_integration"),
                    footer: L10n.string("ios.settings.files_integration.footer")
                ) {
                    NavigationLink {
                        MobileFilesIntegrationView(model: model, context: context)
                    } label: {
                        LSValueRow(
                            systemImage: "folder.badge.gearshape",
                            label: L10n.string("ios.settings.files_integration")
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.filesIntegration")
                }

                LSFormSection(title: L10n.string("ios.settings.section.app_info")) {
                    NavigationLink {
                        MobilePermissionsView(
                            requestsSystemPermissions: model.requestsSystemPermissions,
                            toasts: model.toasts
                        )
                    } label: {
                        LSValueRow(
                            systemImage: "hand.raised",
                            label: L10n.string("ios.settings.permissions"),
                            value: permissionsModel.summary.ratioText
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.permissions")

                    NavigationLink {
                        MobileAboutView()
                    } label: {
                        LSValueRow(
                            systemImage: "info.circle",
                            label: L10n.string("ios.settings.about"),
                            value: MobileAboutView.shortVersion
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("settings.about")
                }

                Button { confirmsLogout = true } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "rectangle.portrait.and.arrow.right")
                            .font(.body.weight(.semibold))
                        Text(L10n.string("ios.settings.logout"))
                            .font(.body.weight(.semibold))
                    }
                    .foregroundStyle(palette.danger)
                    .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                    .lsCard()
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("settings.logout")
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.module.settings"))
        .task {
            await refreshCacheSize()
            await permissionsModel.refresh()
        }
        .onAppear {
            Task {
                await refreshCacheSize()
                await permissionsModel.refresh()
            }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                Task { await permissionsModel.refresh() }
            }
        }
        .lsDialog(isPresented: $showsAppearance) {
            MobileAppearanceDialog(selection: $settings.appearance)
        }
        .lsDialog(isPresented: $confirmsClearCache) {
            SettingsConfirmDialog(
                systemImage: "trash",
                tint: palette.accent,
                title: L10n.string("ios.settings.cache.confirm.title"),
                message: L10n.string(
                    "ios.settings.cache.confirm.message",
                    MobileCacheManager.formatByteCount(cacheBytes ?? 0, locale: language.locale)
                ),
                confirmTitle: L10n.string("ios.settings.cache.confirm.action"),
                role: nil,
                confirmIdentifier: "settings.clearCache.confirm"
            ) {
                Task { await clearCaches() }
            }
        }
        .lsDialog(isPresented: $confirmsLogout) {
            MobileLogoutDialog(deviceName: context.profile.displayName) {
                model.session.disconnect(context.id, toast: L10n.string("ios.toast.signed-out"))
            }
        }
    }

    private var cacheValueText: String {
        if isClearingCache {
            return L10n.string("ios.settings.cache.clearing")
        }
        guard let cacheBytes else {
            return L10n.string("ios.settings.cache.calculating")
        }
        return MobileCacheManager.formatByteCount(cacheBytes, locale: language.locale)
    }

    private func handleClearCacheTap() {
        guard !isClearingCache else { return }
        if let cacheBytes, cacheBytes == 0 {
            model.toasts.show(L10n.string("ios.settings.cache.empty"), kind: .info)
            return
        }
        confirmsClearCache = true
    }

    private func refreshCacheSize() async {
        cacheBytes = await cacheManager.calculateCacheSize()
    }

    private func clearCaches() async {
        guard !isClearingCache else { return }
        isClearingCache = true
        let freed = await cacheManager.clearCaches()
        cacheBytes = await cacheManager.calculateCacheSize()
        isClearingCache = false

        if freed > 0 {
            let formatted = MobileCacheManager.formatByteCount(freed, locale: language.locale)
            model.toasts.show(L10n.string("ios.settings.cache.cleared", formatted), kind: .success)
        } else {
            model.toasts.show(L10n.string("ios.settings.cache.empty"), kind: .info)
        }
    }

    private func languageKey(_ selection: AppLanguageSelection) -> String {
        switch selection {
        case .system: "language.follow_system"
        case .english: "language.english"
        case .simplifiedChinese: "language.simplified_chinese"
        }
    }
}

private struct MobileLogoutDialog: View {
    let deviceName: String
    let confirm: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: "rectangle.portrait.and.arrow.right",
            tint: palette.danger,
            title: L10n.string("ios.settings.logout.title", deviceName),
            message: L10n.string("ios.settings.logout.message")
        ) {
            Button(L10n.string("ios.settings.logout"), role: .destructive) {
                dismiss()
                confirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
            .accessibilityIdentifier("settings.logout.confirm")

            Button(L10n.string("ios.common.cancel")) { dismiss() }
                .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

private struct MobileAppearanceDialog: View {
    @Binding var selection: LSAppearance
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private static let fogSwatch = Color(red: 0.949, green: 0.957, blue: 0.969)
    private static let inkSwatch = Color(red: 0.118, green: 0.137, blue: 0.161)

    var body: some View {
        LSDialogCard(
            title: L10n.string("ios.settings.appearance.dialog.title"),
            message: L10n.string("ios.settings.appearance.dialog.message")
        ) {
            HStack(spacing: 10) {
                swatchCard(
                    option: .system,
                    primaryColor: Self.fogSwatch,
                    splitDarkColor: Self.inkSwatch
                )
                swatchCard(
                    option: .fog,
                    primaryColor: Self.fogSwatch,
                    splitDarkColor: nil
                )
                swatchCard(
                    option: .ink,
                    primaryColor: Self.inkSwatch,
                    splitDarkColor: nil
                )
            }
        } actions: {
            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func swatchCard(option: LSAppearance, primaryColor: Color, splitDarkColor: Color?) -> some View {
        let isSelected = selection == option
        return Button {
            selection = option
            dismiss()
        } label: {
            VStack(spacing: 9) {
                ZStack {
                    if let splitDarkColor {
                        HStack(spacing: 0) {
                            primaryColor
                            splitDarkColor
                        }
                        .frame(width: 36, height: 36)
                        .clipShape(Circle())
                    } else {
                        Circle()
                            .fill(primaryColor)
                            .frame(width: 36, height: 36)
                    }
                    Circle()
                        .strokeBorder(isSelected ? palette.accent : palette.stroke, lineWidth: isSelected ? 2 : 1)
                        .frame(width: 36, height: 36)
                }

                Text(L10n.string(option.titleKey))
                    .font(.caption.weight(isSelected ? .semibold : .medium))
                    .foregroundStyle(isSelected ? palette.accent : .primary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, 12)
            .padding(.horizontal, 6)
            .background(
                isSelected ? palette.accent.opacity(0.10) : palette.fill,
                in: RoundedRectangle(cornerRadius: 14, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 14, style: .continuous)
                    .strokeBorder(isSelected ? palette.accent : palette.stroke, lineWidth: isSelected ? 1.5 : 1)
            )
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(isSelected ? .isSelected : [])
        .accessibilityIdentifier("settings.appearance.\(option.rawValue)")
    }
}
