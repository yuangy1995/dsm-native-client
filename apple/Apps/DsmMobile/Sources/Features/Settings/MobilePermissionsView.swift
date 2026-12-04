import AVFAudio
import DsmLocalization
import Observation
import Photos
import SwiftUI
import UIKit
import UserNotifications

/// 权限类型：覆盖应用在 iOS 上用到的 4 项核心权限。
enum MobilePermissionKind: String, CaseIterable, Identifiable, Sendable {
    case notifications
    case microphone
    case localNetwork
    case photos

    var id: String { rawValue }

    var systemImage: String {
        switch self {
        case .notifications: "bell.badge"
        case .microphone: "mic"
        case .localNetwork: "wifi"
        case .photos: "photo.on.rectangle"
        }
    }

    var titleKey: String {
        switch self {
        case .notifications: "ios.settings.permissions.notifications.title"
        case .microphone: "ios.settings.permissions.microphone.title"
        case .localNetwork: "ios.settings.permissions.local_network.title"
        case .photos: "ios.settings.permissions.photos.title"
        }
    }

    var descriptionKey: String {
        switch self {
        case .notifications: "ios.settings.permissions.notifications.description"
        case .microphone: "ios.settings.permissions.microphone.description"
        case .localNetwork: "ios.settings.permissions.local_network.description"
        case .photos: "ios.settings.permissions.photos.description"
        }
    }
}

/// 权限操作语义：未申请时支持应用内一键申请，其余状态引导跳转系统设置开启、调整或撤销。
enum MobilePermissionAction: Equatable, Sendable {
    case requestInApp
    case openSystemSettings
}

/// 权限展示状态：将不同系统框架的权限枚举统一映射为清晰状态。
enum MobilePermissionStatus: Equatable, Sendable {
    case authorized
    case limited
    case denied
    case notDetermined
    case managedInSettings

    var action: MobilePermissionAction {
        switch self {
        case .notDetermined:
            return .requestInApp
        case .authorized, .limited, .denied, .managedInSettings:
            return .openSystemSettings
        }
    }

    var badgeTitleKey: String {
        switch self {
        case .authorized: "ios.settings.permissions.status.authorized"
        case .limited: "ios.settings.permissions.status.limited"
        case .denied: "ios.settings.permissions.status.denied"
        case .notDetermined: "ios.settings.permissions.status.not_determined"
        case .managedInSettings: "ios.settings.permissions.status.system_managed"
        }
    }

    var actionTitleKey: String {
        switch self {
        case .notDetermined: "ios.settings.permissions.action.request"
        case .authorized, .limited: "ios.settings.permissions.action.manage"
        case .denied, .managedInSettings: "ios.settings.permissions.action.open_settings"
        }
    }

    static func from(notificationStatus: UNAuthorizationStatus) -> MobilePermissionStatus {
        switch notificationStatus {
        case .authorized, .ephemeral:
            return .authorized
        case .provisional:
            return .limited
        case .denied:
            return .denied
        case .notDetermined:
            return .notDetermined
        @unknown default:
            return .managedInSettings
        }
    }

    static func from(microphonePermission: AVAudioApplication.recordPermission) -> MobilePermissionStatus {
        switch microphonePermission {
        case .granted:
            return .authorized
        case .denied:
            return .denied
        case .undetermined:
            return .notDetermined
        @unknown default:
            return .managedInSettings
        }
    }

    static func from(photoReadWrite: PHAuthorizationStatus, addOnly: PHAuthorizationStatus) -> MobilePermissionStatus {
        if photoReadWrite == .authorized {
            return .authorized
        }
        if photoReadWrite == .limited || addOnly == .authorized || addOnly == .limited {
            return .limited
        }
        if photoReadWrite == .denied || photoReadWrite == .restricted {
            return .denied
        }
        if addOnly == .denied || addOnly == .restricted {
            return .denied
        }
        if photoReadWrite == .notDetermined {
            return .notDetermined
        }
        return .managedInSettings
    }
}

/// 可检测权限授权摘要（统计通知、麦克风、相册三项可读权限；本地网络由系统设置独立托管）。
struct MobilePermissionsSummary: Equatable, Sendable {
    static let checkableKinds: [MobilePermissionKind] = [.notifications, .microphone, .photos]

    let authorized: Int
    let total: Int

    var ratioText: String { "\(authorized) / \(total)" }

    static func summarize(_ statuses: [MobilePermissionKind: MobilePermissionStatus]) -> MobilePermissionsSummary {
        let granted = checkableKinds.filter { kind in
            guard let status = statuses[kind] else { return false }
            return status == .authorized || status == .limited
        }.count
        return MobilePermissionsSummary(authorized: granted, total: checkableKinds.count)
    }
}

/// 权限状态模型：按需读取并在应用回到前台时自动刷新。
@MainActor
@Observable
final class MobilePermissionsModel {
    private(set) var statuses: [MobilePermissionKind: MobilePermissionStatus] = [
        .notifications: .notDetermined,
        .microphone: .notDetermined,
        .localNetwork: .managedInSettings,
        .photos: .notDetermined,
    ]
    private(set) var requestingKind: MobilePermissionKind?

    var summary: MobilePermissionsSummary {
        MobilePermissionsSummary.summarize(statuses)
    }

    func refresh() async {
        let notificationSettings = await UNUserNotificationCenter.current().notificationSettings()
        let notificationStatus = MobilePermissionStatus.from(notificationStatus: notificationSettings.authorizationStatus)
        let microphoneStatus = MobilePermissionStatus.from(microphonePermission: AVAudioApplication.shared.recordPermission)
        let photoReadWrite = PHPhotoLibrary.authorizationStatus(for: .readWrite)
        let photoAddOnly = PHPhotoLibrary.authorizationStatus(for: .addOnly)
        let photoStatus = MobilePermissionStatus.from(photoReadWrite: photoReadWrite, addOnly: photoAddOnly)

        statuses = [
            .notifications: notificationStatus,
            .microphone: microphoneStatus,
            .localNetwork: .managedInSettings,
            .photos: photoStatus,
        ]
    }

    func request(_ kind: MobilePermissionKind) async {
        guard requestingKind == nil else { return }
        requestingKind = kind
        defer { requestingKind = nil }

        switch kind {
        case .notifications:
            _ = try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge])
        case .microphone:
            _ = await AVAudioApplication.requestRecordPermission()
        case .photos:
            _ = await PHPhotoLibrary.requestAuthorization(for: .readWrite)
        case .localNetwork:
            break
        }
        await refresh()
    }
}

/// 权限管理全屏子页面：通俗解释各项权限用途，展示状态，支持申请或前往系统设置调整。
struct MobilePermissionsView: View {
    let requestsSystemPermissions: Bool
    let toasts: LSToastCenter

    @State private var model = MobilePermissionsModel()
    @State private var revokeConfirmKind: MobilePermissionKind?
    @Environment(\.lsPalette) private var palette
    @Environment(\.openURL) private var openURL
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                summaryCard

                LSFormSection(footer: L10n.string("ios.settings.permissions.footer")) {
                    ForEach(MobilePermissionKind.allCases) { kind in
                        permissionRow(kind)
                    }
                }

                Button {
                    openSystemSettings()
                } label: {
                    Label(L10n.string("ios.settings.permissions.open_system_settings"), systemImage: "gearshape")
                }
                .buttonStyle(LSSecondaryButtonStyle())
                .accessibilityIdentifier("settings.permissions.openSystemSettings")
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.settings.permissions"))
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.refresh() }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                Task { await model.refresh() }
            }
        }
        .lsDialog(item: $revokeConfirmKind) { kind in
            PermissionRevokeConfirmDialog(permissionTitle: L10n.string(kind.titleKey)) {
                openSystemSettings()
            }
        }
    }

    private var summaryCard: some View {
        let summary = model.summary
        return HStack(spacing: 14) {
            Image(systemName: "checkmark.shield.fill")
                .font(.system(size: 22, weight: .semibold))
                .foregroundStyle(palette.accent)
                .frame(width: 44, height: 44)
                .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 12, style: .continuous))

            VStack(alignment: .leading, spacing: 3) {
                Text(L10n.string("ios.settings.permissions.summary.count", summary.authorized, summary.total))
                    .font(.headline)
                    .foregroundStyle(.primary)
                Text(L10n.string("ios.settings.permissions.summary.hint"))
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(16)
        .lsCard()
        .accessibilityIdentifier("settings.permissions.summary")
    }

    private func permissionRow(_ kind: MobilePermissionKind) -> some View {
        let status = model.statuses[kind] ?? .managedInSettings
        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .center, spacing: 12) {
                Image(systemName: kind.systemImage)
                    .font(.system(size: 17, weight: .medium))
                    .foregroundStyle(palette.accent)
                    .frame(width: 24)

                Text(L10n.string(kind.titleKey))
                    .font(.body.weight(.semibold))
                    .foregroundStyle(.primary)

                Spacer(minLength: 8)

                statusBadge(status)
            }

            Text(L10n.string(kind.descriptionKey))
                .font(.footnote)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.leading, 36)

            HStack {
                Spacer(minLength: 0)
                Button {
                    handleAction(kind: kind, status: status)
                } label: {
                    HStack(spacing: 6) {
                        if model.requestingKind == kind {
                            ProgressView().controlSize(.mini)
                        }
                        Text(L10n.string(status.actionTitleKey))
                            .font(.subheadline.weight(.medium))
                    }
                    .foregroundStyle(status.action == .requestInApp ? .white : palette.accent)
                    .padding(.horizontal, 14)
                    .frame(minHeight: 34)
                    .background(
                        status.action == .requestInApp ? palette.accent : palette.accent.opacity(0.12),
                        in: Capsule()
                    )
                }
                .buttonStyle(.plain)
                .disabled(model.requestingKind != nil)
                .accessibilityIdentifier("settings.permissions.\(kind.rawValue).action")
            }
            .padding(.leading, 36)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 14)
        .accessibilityIdentifier("settings.permissions.\(kind.rawValue)")
    }

    private func statusBadge(_ status: MobilePermissionStatus) -> some View {
        let color = badgeColor(for: status)
        return Text(L10n.string(status.badgeTitleKey))
            .font(.caption.weight(.semibold))
            .foregroundStyle(color)
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(color.opacity(0.12), in: Capsule())
    }

    private func badgeColor(for status: MobilePermissionStatus) -> Color {
        switch status {
        case .authorized: palette.success
        case .limited: .orange
        case .denied: palette.danger
        case .notDetermined: .secondary
        case .managedInSettings: palette.accent
        }
    }

    private func handleAction(kind: MobilePermissionKind, status: MobilePermissionStatus) {
        switch status.action {
        case .requestInApp:
            guard requestsSystemPermissions else {
                toasts.show(L10n.string("ios.settings.permissions.test_mode"), kind: .info)
                return
            }
            Task { await model.request(kind) }
        case .openSystemSettings:
            if status == .authorized || status == .limited {
                revokeConfirmKind = kind
            } else {
                openSystemSettings()
            }
        }
    }

    private func openSystemSettings() {
        if let url = URL(string: UIApplication.openSettingsURLString) {
            openURL(url)
        }
    }
}

private struct PermissionRevokeConfirmDialog: View {
    let permissionTitle: String
    let onOpenSettings: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: "gearshape.fill",
            tint: palette.accent,
            title: L10n.string("ios.settings.permissions.revoke.title", permissionTitle),
            message: L10n.string("ios.settings.permissions.revoke.message")
        ) {
            Button(L10n.string("ios.settings.permissions.revoke.confirm")) {
                dismiss()
                onOpenSettings()
            }
            .buttonStyle(LSPrimaryButtonStyle())

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}
