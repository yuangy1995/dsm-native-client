import SwiftUI

/// 居中圆角卡片弹窗。借助无动画的全屏展示覆盖导航栏与底栏，卡片自身做淡入与缩放，不出现底部拖拽条。
private struct LSDialogContainer<Content: View>: View {
    let dismissesOnBackgroundTap: Bool
    let dismiss: () -> Void
    @ViewBuilder let content: () -> Content
    @State private var visible = false
    @Environment(\.lsPalette) private var palette
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        ZStack {
            palette.scrim
                .opacity(visible ? 1 : 0)
                .ignoresSafeArea()
                .onTapGesture { if dismissesOnBackgroundTap { close() } }
                .accessibilityHidden(true)
            content()
                .frame(maxWidth: 400)
                .lsCard(radius: LSMetrics.dialogRadius, elevated: true)
                .padding(.horizontal, 28)
                .scaleEffect(visible || reduceMotion ? 1 : 0.92)
                .opacity(visible ? 1 : 0)
        }
        .presentationBackground(.clear)
        .onAppear { withAnimation(.spring(response: 0.3, dampingFraction: 0.82)) { visible = true } }
        .environment(\.lsDialogDismiss, LSDialogDismissAction(action: close))
    }

    private func close() {
        withAnimation(.easeOut(duration: 0.16)) { visible = false } completion: { dismiss() }
    }
}

/// 只在主线程的视图中调用。
struct LSDialogDismissAction: @unchecked Sendable {
    fileprivate let action: @MainActor () -> Void
    @MainActor func callAsFunction() { action() }
}

private struct LSDialogDismissKey: EnvironmentKey {
    static let defaultValue = LSDialogDismissAction {}
}

extension EnvironmentValues {
    /// 在弹窗内关闭当前弹窗（带淡出动画）。
    var lsDialogDismiss: LSDialogDismissAction {
        get { self[LSDialogDismissKey.self] }
        set { self[LSDialogDismissKey.self] = newValue }
    }
}

extension View {
    func lsDialog<Content: View>(isPresented: Binding<Bool>, dismissesOnBackgroundTap: Bool = true,
                                 @ViewBuilder content: @escaping () -> Content) -> some View {
        fullScreenCover(isPresented: isPresented.withoutAnimation) {
            LSDialogContainer(dismissesOnBackgroundTap: dismissesOnBackgroundTap,
                              dismiss: { isPresented.withoutAnimation.wrappedValue = false }, content: content)
        }
    }

    func lsDialog<Item: Identifiable, Content: View>(item: Binding<Item?>, dismissesOnBackgroundTap: Bool = true,
                                                     @ViewBuilder content: @escaping (Item) -> Content) -> some View {
        fullScreenCover(item: item.withoutAnimation) { value in
            LSDialogContainer(dismissesOnBackgroundTap: dismissesOnBackgroundTap,
                              dismiss: { item.withoutAnimation.wrappedValue = nil }) { content(value) }
        }
    }
}

private extension Binding {
    /// 全屏展示本身不做上滑动画，由弹窗内容自行过渡。
    var withoutAnimation: Binding<Value> {
        Binding(get: { wrappedValue }, set: { value in
            var transaction = Transaction()
            transaction.disablesAnimations = true
            withTransaction(transaction) { wrappedValue = value }
        })
    }
}

/// 标准弹窗内容：可选图标、标题、说明、自定义主体与竖排操作。
struct LSDialogCard<Body: View, Actions: View>: View {
    var systemImage: String?
    var tint: Color?
    let title: String
    var message: String?
    @ViewBuilder var content: () -> Body
    @ViewBuilder var actions: () -> Actions
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 18) {
            VStack(spacing: 10) {
                if let systemImage {
                    Image(systemName: systemImage)
                        .font(.system(size: 26, weight: .semibold))
                        .foregroundStyle(tint ?? palette.accent)
                        .frame(width: 56, height: 56)
                        .background((tint ?? palette.accent).opacity(0.12), in: Circle())
                }
                Text(title).font(.headline).multilineTextAlignment(.center)
                    .accessibilityAddTraits(.isHeader)
                if let message {
                    Text(message).font(.subheadline).foregroundStyle(.secondary).multilineTextAlignment(.center)
                }
            }
            content()
            VStack(spacing: 10) { actions() }
        }
        .padding(22)
    }
}

extension LSDialogCard where Body == EmptyView {
    init(systemImage: String? = nil, tint: Color? = nil, title: String, message: String? = nil,
         @ViewBuilder actions: @escaping () -> Actions) {
        self.init(systemImage: systemImage, tint: tint, title: title, message: message, content: { EmptyView() }, actions: actions)
    }
}
