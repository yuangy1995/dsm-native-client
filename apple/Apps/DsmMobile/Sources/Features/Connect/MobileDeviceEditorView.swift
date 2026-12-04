import DsmCore
import DsmLocalization
import SwiftUI

/// 添加或编辑 NAS 的全屏分组表单。右上角“连接”保存并登录，错误内联显示在表单中。
struct MobileDeviceEditorView: View {
    let session: MobileSessionModel
    let profile: NasProfile?
    @State private var draft = MobileConnectionDraft()
    @State private var loaded = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                if let error = session.formError {
                    Label(error, systemImage: "exclamationmark.circle.fill")
                        .font(.subheadline)
                        .foregroundStyle(palette.danger)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(14)
                        .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: LSMetrics.cardRadius, style: .continuous))
                        .accessibilityIdentifier("editor.error")
                }
                LSFormSection(title: L10n.string("ios.connect.section.device")) {
                    LSTextFieldRow(systemImage: "tag", label: L10n.string("ios.connect.field.name"), text: $draft.displayName,
                                   placeholder: L10n.string("ios.connect.field.name.placeholder"), identifier: "editor.name")
                    LSTextFieldRow(systemImage: "network", label: L10n.string("ios.connect.field.address"), text: $draft.address,
                                   placeholder: L10n.string("ios.connect.field.address.placeholder"), kind: .text,
                                   identifier: "editor.address")
                    LSTextFieldRow(systemImage: "number", label: L10n.string("ios.connect.field.port"), text: $draft.port,
                                   placeholder: L10n.string("ios.connect.field.port.placeholder"), kind: .number,
                                   identifier: "editor.port")
                }
                LSFormSection(title: L10n.string("ios.connect.section.account")) {
                    LSTextFieldRow(systemImage: "person", label: L10n.string("ios.connect.field.account"), text: $draft.username,
                                   kind: .username, identifier: "editor.username")
                    LSTextFieldRow(systemImage: "lock", label: L10n.string("ios.connect.field.password"), text: $draft.password,
                                   kind: .secure, identifier: "editor.password", onSubmit: submit)
                    if session.needsOTP {
                        LSTextFieldRow(systemImage: "checkmark.shield", label: L10n.string("ios.connect.field.otp"),
                                       text: $draft.otpCode, kind: .oneTimeCode, identifier: "editor.otp", onSubmit: submit)
                    }
                }
                LSFormSection(title: L10n.string("ios.connect.section.options")) {
                    LSToggleRow(systemImage: "key", label: L10n.string("ios.connect.remember-password"),
                                isOn: $draft.rememberPassword, identifier: "editor.remember")
                    LSToggleRow(systemImage: "bolt", label: L10n.string("ios.connect.auto-login"),
                                isOn: $draft.autoLogin, identifier: "editor.autologin")
                        .disabled(!draft.rememberPassword)
                }
                Button(L10n.string("ios.connect.connect"), action: submit)
                    .buttonStyle(LSPrimaryButtonStyle())
                    .disabled(!draft.canSubmit || session.isConnecting)
                    .accessibilityIdentifier("editor.connect.primary")
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .scrollDismissesKeyboard(.interactively)
        .lsPageBackground()
        .navigationTitle(L10n.string(profile == nil ? "ios.connect.add" : "ios.connect.edit.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button(L10n.string("ios.connect.connect"), action: submit)
                    .fontWeight(.semibold)
                    .disabled(!draft.canSubmit || session.isConnecting)
                    .accessibilityIdentifier("editor.connect")
            }
        }
        .onChange(of: draft.rememberPassword) { _, remember in if !remember { draft.autoLogin = false } }
        .task {
            guard !loaded else { return }
            loaded = true
            session.formError = nil
            if let profile {
                draft = MobileConnectionDraft(profile: profile, password: await session.savedPassword(for: profile),
                                              autoLogin: session.autoLogin(for: profile))
            }
        }
        .onDisappear {
            session.formError = nil
            session.needsOTP = false
        }
    }

    private func submit() {
        guard draft.canSubmit else { return }
        session.submit(draft)
    }
}
