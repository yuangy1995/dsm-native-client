import DsmLocalization
import SwiftUI

/// 根视图：未登录显示设备列表，登录后显示当前工作区；添加另一台 NAS 时设备列表覆盖在工作区之上，
/// 工作区页面状态保持不变。连接遮罩、证书确认与悬浮提示全局共用。
struct MobileRootView: View {
    let model: MobileAppModel
    @Environment(\.colorScheme) private var scheme
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        @Bindable var session = model.session
        ZStack {
            if let context = session.activeContext {
                MobileWorkspaceShell(model: model, context: context)
                    .id(ObjectIdentifier(context))
            }
            if session.contexts.isEmpty || session.isAddingDevice {
                MobileDeviceListView(model: model)
                    .transition(.opacity)
            }
        }
        .animation(.easeOut(duration: 0.2), value: session.isAddingDevice)
        .overlay {
            if let progress = session.progress {
                MobileConnectingOverlay(progress: progress) { session.cancelConnection() }
                    .transition(.opacity)
            }
        }
        .animation(.easeOut(duration: 0.2), value: session.progress == nil)
        .lsDialog(item: $session.pendingCertificate, dismissesOnBackgroundTap: false) { prompt in
            MobileCertificateDialog(prompt: prompt, trust: session.trustPendingCertificate,
                                    cancel: session.dismissCertificate)
        }
        .lsToastHost(model.toasts)
        .tint(LSPalette(scheme: scheme).accent)
        .preferredColorScheme(model.settings.appearance.colorScheme)
        .onChange(of: scenePhase, initial: true) { _, phase in session.setForeground(phase != .background) }
        .task {
            model.network.start()
            await session.start()
        }
    }
}
