import DsmLocalization
import SwiftUI

/// 全屏阻塞式连接遮罩：显示目标设备、实时阶段与取消按钮，防止连点误操作。
struct MobileConnectingOverlay: View {
    let progress: MobileConnectProgress
    let cancel: () -> Void
    @Environment(\.lsPalette) private var palette

    var body: some View {
        ZStack {
            palette.scrim.ignoresSafeArea()
            VStack(spacing: 18) {
                ProgressView().controlSize(.large).tint(palette.accent)
                VStack(spacing: 6) {
                    Text(L10n.string("ios.connect.overlay.title", progress.profileName))
                        .font(.headline).multilineTextAlignment(.center)
                    Text(progress.stage.title)
                        .font(.subheadline).foregroundStyle(.secondary).multilineTextAlignment(.center)
                        .contentTransition(.opacity)
                        .animation(.easeOut(duration: 0.2), value: progress.stage)
                }
                Button(L10n.string("ios.common.cancel"), action: cancel)
                    .buttonStyle(LSSecondaryButtonStyle())
                    .accessibilityIdentifier("connect.cancel")
            }
            .padding(24)
            .frame(maxWidth: 320)
            .lsCard(radius: LSMetrics.dialogRadius, elevated: true)
            .padding(32)
        }
        .accessibilityElement(children: .contain)
        .accessibilityAddTraits(.isModal)
    }
}

/// 证书确认：先用通俗说明风险，指纹作为次级信息供用户对照。
struct MobileCertificateDialog: View {
    let prompt: MobileCertificatePrompt
    let trust: () -> Void
    let cancel: () -> Void
    @Environment(\.lsPalette) private var palette
    @Environment(\.lsDialogDismiss) private var dismiss

    var body: some View {
        LSDialogCard(systemImage: prompt.allowsTrust ? "lock.shield" : "exclamationmark.shield",
                     tint: prompt.allowsTrust && !prompt.isChange ? nil : palette.danger,
                     title: L10n.string(titleKey), message: L10n.string(messageKey)) {
            VStack(alignment: .leading, spacing: 10) {
                fingerprint(L10n.string("ios.cert.fingerprint"), prompt.review.formattedFingerprint)
                if prompt.isChange, let previous = prompt.formattedPreviousFingerprint {
                    fingerprint(L10n.string("ios.cert.previous"), previous)
                }
            }
        } actions: {
            if prompt.allowsTrust {
                Button(L10n.string("ios.cert.trust")) { dismiss(); trust() }
                    .buttonStyle(LSPrimaryButtonStyle(role: prompt.isChange ? .destructive : nil))
            }
            Button(L10n.string("ios.common.cancel")) { dismiss(); cancel() }
                .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private var titleKey: String {
        if !prompt.allowsTrust { return "ios.cert.title.invalid" }
        return prompt.isChange ? "ios.cert.title.changed" : "ios.cert.title.untrusted"
    }

    private var messageKey: String {
        if !prompt.allowsTrust { return "ios.cert.message.invalid" }
        return prompt.isChange ? "ios.cert.message.changed" : "ios.cert.message.untrusted"
    }

    private func fingerprint(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label).font(.caption.weight(.medium)).foregroundStyle(.secondary)
            Text(value).font(.caption.monospaced()).textSelection(.enabled)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(12)
        .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous))
    }
}
