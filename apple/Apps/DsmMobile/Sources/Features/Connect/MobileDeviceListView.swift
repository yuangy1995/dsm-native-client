import DsmCore
import DsmLocalization
import SwiftUI

private struct MobileConnectingOverlay: View {
    let profileName: String
    let stageTitle: String
    let onCancel: () -> Void
    @State private var pulse = false
    @Environment(\.lsPalette) private var palette
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        ZStack {
            Color(red: 0.04, green: 0.06, blue: 0.10)
                .opacity(0.48)
                .ignoresSafeArea()
                .contentShape(Rectangle())

            VStack(spacing: 14) {
                ZStack {
                    if !reduceMotion {
                        Circle()
                            .fill(palette.accent.opacity(pulse ? 0.0 : 0.14))
                            .overlay(Circle().stroke(palette.accent.opacity(pulse ? 0.0 : 0.55), lineWidth: 2))
                            .frame(width: 68, height: 68)
                            .scaleEffect(pulse ? 1.8 : 0.85)
                            .animation(.easeOut(duration: 1.8).repeatForever(autoreverses: false), value: pulse)

                        Circle()
                            .fill(palette.accent.opacity(pulse ? 0.0 : 0.10))
                            .overlay(Circle().stroke(palette.accent.opacity(pulse ? 0.0 : 0.42), lineWidth: 2))
                            .frame(width: 68, height: 68)
                            .scaleEffect(pulse ? 1.8 : 0.85)
                            .animation(.easeOut(duration: 1.8).delay(0.9).repeatForever(autoreverses: false), value: pulse)
                    }

                    ProgressView()
                        .controlSize(.large)
                        .tint(palette.accent)
                        .scaleEffect(1.3)

                    Image(systemName: "externaldrive.connected.to.line.below")
                        .font(.system(size: 24, weight: .semibold))
                        .foregroundStyle(palette.accent)
                }
                .frame(width: 112, height: 112)

                if !profileName.isEmpty {
                    Text(profileName)
                        .font(.headline)
                        .multilineTextAlignment(.center)
                        .lineLimit(2)
                }

                Text(stageTitle)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)

                Button(L10n.string("ios.common.cancel"), role: .cancel, action: onCancel)
                    .buttonStyle(.bordered)
                    .padding(.top, 4)
            }
            .padding(.horizontal, 26)
            .padding(.vertical, 26)
            .frame(maxWidth: 320)
            .background(palette.surface, in: RoundedRectangle(cornerRadius: 24, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 24, style: .continuous).strokeBorder(palette.separator, lineWidth: 1))
            .shadow(color: .black.opacity(0.24), radius: 22, y: 10)
            .padding(.horizontal, 32)
        }
        .onAppear { pulse = true }
    }
}

enum MobileDeviceRoute: Hashable {
    case add
    case edit(UUID)
}

/// 已保存的 NAS 设备列表。有已保存密码时点击“连接”即可直接重连。
struct MobileDeviceListView: View {
    let model: MobileAppModel
    @State private var path: [MobileDeviceRoute] = []
    @State private var pendingRemoval: NasProfile?
    @State private var showsAppearance = false
    @State private var showsLanguage = false
    @State private var listError: String?
    @State private var trackingListConnect = false
    @Environment(AppLanguageStore.self) private var language
    @Environment(\.lsPalette) private var palette

    private var session: MobileSessionModel { model.session }

    var body: some View {
        NavigationStack(path: $path) {
            content
                .navigationTitle(L10n.string("ios.connect.devices.title"))
                .toolbar {
                    if !session.contexts.isEmpty {
                        ToolbarItem(placement: .topBarLeading) {
                            Button(L10n.string("ios.connect.back-to-workspace")) { session.isAddingDevice = false }
                                .accessibilityIdentifier("devices.close")
                        }
                    }
                    ToolbarItemGroup(placement: .topBarTrailing) {
                        Button { showsAppearance = true } label: {
                            Image(systemName: "paintpalette")
                        }
                        .accessibilityLabel(L10n.string("ios.settings.appearance"))
                        .accessibilityIdentifier("devices.appearance")
                        .lsPopover(isPresented: $showsAppearance, arrowEdge: .top) {
                            ForEach(LSAppearance.allCases) { option in
                                LSMenuRow(
                                    title: L10n.string(option.titleKey),
                                    systemImage: option.systemImage,
                                    isSelected: model.settings.appearance == option
                                ) {
                                    model.settings.appearance = option
                                    showsAppearance = false
                                }
                            }
                        }

                        Button { showsLanguage = true } label: {
                            Image(systemName: "globe")
                        }
                        .accessibilityLabel(L10n.string("ios.settings.language"))
                        .accessibilityIdentifier("devices.language")
                        .lsPopover(isPresented: $showsLanguage, arrowEdge: .top) {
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

                        if !session.profiles.isEmpty {
                            Button { path.append(.add) } label: {
                                Label(L10n.string("ios.connect.add"), systemImage: "plus")
                            }
                            .accessibilityIdentifier("devices.add")
                        }
                    }
                }
                .lsPageBackground()
                .navigationDestination(for: MobileDeviceRoute.self) { route in
                    switch route {
                    case .add: MobileDeviceEditorView(session: session, profile: nil)
                    case .edit(let id): MobileDeviceEditorView(session: session, profile: session.profiles.first { $0.id == id })
                    }
                }
        }
        .onChange(of: session.credentialRequest, initial: true) { _, profile in
            guard let profile else { return }
            session.credentialRequest = nil
            listError = nil
            trackingListConnect = false
            path = [.edit(profile.id)]
        }
        .onChange(of: session.isConnecting) { _, connecting in
            if connecting, path.isEmpty {
                trackingListConnect = true
                listError = nil
            }
        }
        .onChange(of: model.toasts.current, initial: true) { _, toast in
            guard path.isEmpty, let toast, toast.kind == .error else { return }
            guard trackingListConnect || session.contexts.isEmpty || session.isAddingDevice else { return }
            listError = toast.message
            trackingListConnect = false
        }
        .onChange(of: path) { _, newPath in
            if !newPath.isEmpty {
                listError = nil
                trackingListConnect = false
            }
        }
        .lsDialog(item: $pendingRemoval) { profile in
            MobileRemoveDeviceDialog(profile: profile) { session.remove(profile) }
        }
        .overlay {
            if session.isConnecting, let progress = session.progress {
                MobileConnectingOverlay(
                    profileName: progress.profileName,
                    stageTitle: progress.stage.title,
                    onCancel: { session.cancelConnection() }
                )
                .transition(.opacity.combined(with: .scale(scale: 0.96)))
            }
        }
        .animation(.easeOut(duration: 0.22), value: session.isConnecting)
    }

    @ViewBuilder private var content: some View {
        if session.profiles.isEmpty {
            VStack(spacing: 0) {
                if let listError {
                    errorBanner(listError)
                        .padding([.horizontal, .top], LSMetrics.pagePadding)
                        .frame(maxWidth: 640)
                }
                LSEmptyState(systemImage: "externaldrive.badge.plus", title: L10n.string("ios.connect.devices.empty.title"),
                             message: L10n.string("ios.connect.devices.empty.message")) {
                    Button(L10n.string("ios.connect.add")) { path.append(.add) }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 260)
                        .accessibilityIdentifier("devices.add")
                }
            }
        } else {
            ScrollView {
                LazyVStack(spacing: 12) {
                    if let listError {
                        errorBanner(listError)
                    }
                    ForEach(session.profiles) { profile in
                        MobileDeviceCard(profile: profile, hasSavedPassword: session.savedPasswordIDs.contains(profile.id),
                                         isOnline: session.isOnline(profile),
                                         connect: {
                                             listError = nil
                                             trackingListConnect = true
                                             session.connect(profile)
                                         },
                                         edit: { path.append(.edit(profile.id)) },
                                         remove: { pendingRemoval = profile })
                    }
                }
                .padding(LSMetrics.pagePadding)
                .frame(maxWidth: 640)
                .frame(maxWidth: .infinity)
            }
        }
    }

    private func errorBanner(_ message: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "exclamationmark.circle.fill")
                .font(.system(size: 17, weight: .medium))
                .foregroundStyle(palette.danger)
                .padding(.top, 1)
            Text(message)
                .font(.subheadline)
                .foregroundStyle(palette.danger)
                .frame(maxWidth: .infinity, alignment: .leading)
            Button { listError = nil } label: {
                Image(systemName: "xmark")
                    .font(.caption.weight(.bold))
                    .foregroundStyle(palette.danger)
                    .frame(width: 28, height: 28)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.connect.error.dismiss"))
            .accessibilityIdentifier("devices.error.dismiss")
        }
        .padding(14)
        .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: LSMetrics.cardRadius, style: .continuous))
        .accessibilityIdentifier("devices.error")
    }

    private func languageKey(_ selection: AppLanguageSelection) -> String {
        switch selection {
        case .system: "language.follow_system"
        case .english: "language.english"
        case .simplifiedChinese: "language.simplified_chinese"
        }
    }
}

private struct MobileDeviceCard: View {
    let profile: NasProfile
    let hasSavedPassword: Bool
    let isOnline: Bool
    let connect: () -> Void
    let edit: () -> Void
    let remove: () -> Void
    @State private var showsMenu = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        HStack(spacing: 14) {
            Image(systemName: "externaldrive.connected.to.line.below")
                .font(.system(size: 20, weight: .medium))
                .foregroundStyle(palette.accent)
                .frame(width: 44, height: 44)
                .background(palette.accent.opacity(0.1), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
            VStack(alignment: .leading, spacing: 3) {
                Text(profile.displayName).font(.body.weight(.semibold)).lineLimit(1)
                Text(subtitle).font(.footnote).foregroundStyle(.secondary).lineLimit(1)
                if isOnline {
                    Label(L10n.string("ios.connect.online"), systemImage: "checkmark.circle.fill")
                        .font(.caption2.weight(.medium))
                        .foregroundStyle(palette.success)
                } else if hasSavedPassword {
                    Label(L10n.string("ios.connect.saved-password"), systemImage: "key.fill")
                        .font(.caption2.weight(.medium))
                        .foregroundStyle(palette.success)
                }
            }
            Spacer(minLength: 8)
            Button(L10n.string(isOnline ? "ios.connect.switch" : "ios.connect.connect"), action: connect)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.white)
                .padding(.horizontal, 14)
                .frame(minHeight: 34)
                .background(palette.accent, in: Capsule())
                .buttonStyle(.plain)
                .accessibilityIdentifier("devices.connect")
            Button { showsMenu = true } label: {
                Image(systemName: "ellipsis")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .frame(width: 32, height: LSMetrics.touchTarget)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.common.more"))
            .lsPopover(isPresented: $showsMenu) {
                LSMenuRow(title: L10n.string("ios.connect.edit"), systemImage: "pencil") { showsMenu = false; edit() }
                LSMenuDivider()
                LSMenuRow(title: L10n.string("ios.connect.remove"), systemImage: "trash", role: .destructive) {
                    showsMenu = false
                    remove()
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    private var subtitle: String {
        [profile.usernameHint, profile.host].compactMap { $0 }.joined(separator: " @ ")
    }
}

private struct MobileRemoveDeviceDialog: View {
    let profile: NasProfile
    let confirm: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(systemImage: "trash", tint: palette.danger,
                     title: L10n.string("ios.connect.remove.title", profile.displayName),
                     message: L10n.string("ios.connect.remove.message")) {
            Button(L10n.string("ios.connect.remove"), role: .destructive) { dismiss(); confirm() }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
            Button(L10n.string("ios.common.cancel")) { dismiss() }
                .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}
