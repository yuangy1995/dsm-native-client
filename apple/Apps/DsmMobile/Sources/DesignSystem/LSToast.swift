import DsmLocalization
import Observation
import SwiftUI

enum LSToastKind: Equatable {
    case success, error, info

    /// 成功 2.2 秒、错误 3.4 秒、提示与成功相同。
    var duration: Duration { self == .error ? .milliseconds(3_400) : .milliseconds(2_200) }

    var systemImage: String {
        switch self {
        case .success: "checkmark.circle.fill"
        case .error: "exclamationmark.circle.fill"
        case .info: "info.circle.fill"
        }
    }
}

struct LSToast: Equatable, Identifiable {
    let id: UUID
    let kind: LSToastKind
    let message: String
}

/// 全局悬浮提示：同一时间只显示一条；相同文案再次出现时只刷新计时。
@MainActor
@Observable
final class LSToastCenter {
    private(set) var current: LSToast?
    @ObservationIgnored private var dismissTask: Task<Void, Never>?
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void

    init(sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }) {
        self.sleep = sleep
    }

    func show(_ message: String, kind: LSToastKind = .success) {
        if let current, current.message == message, current.kind == kind {
            scheduleDismiss(id: current.id, after: kind.duration)
            return
        }
        let toast = LSToast(id: UUID(), kind: kind, message: message)
        current = toast
        scheduleDismiss(id: toast.id, after: kind.duration)
    }

    func dismiss() {
        dismissTask?.cancel()
        dismissTask = nil
        current = nil
    }

    private func scheduleDismiss(id: UUID, after duration: Duration) {
        dismissTask?.cancel()
        dismissTask = Task { [weak self, sleep] in
            do { try await sleep(duration) } catch { return }
            // 同文案刷新会取消旧计时；旧计时即使已等完也不能提前关闭提示。
            guard !Task.isCancelled, let self, self.current?.id == id else { return }
            self.current = nil
        }
    }
}

private struct LSToastOverlay: ViewModifier {
    let center: LSToastCenter
    @Environment(\.lsPalette) private var palette
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        content.overlay(alignment: .top) {
            ZStack {
                if let toast = center.current {
                    Button { center.dismiss() } label: {
                        HStack(spacing: 10) {
                            Image(systemName: toast.kind.systemImage)
                                .font(.system(size: 18, weight: .semibold))
                                .foregroundStyle(tint(toast.kind))
                            Text(toast.message)
                                .font(.subheadline.weight(.medium))
                                .foregroundStyle(.primary)
                                .multilineTextAlignment(.leading)
                                .lineLimit(3)
                        }
                        .padding(.horizontal, 18)
                        .padding(.vertical, 12)
                        .lsCard(radius: 26, elevated: true)
                    }
                    .buttonStyle(.plain)
                    .padding(.horizontal, 24)
                    .padding(.top, 6)
                    .accessibilityHint(L10n.string("ios.toast.dismiss"))
                    .accessibilityIdentifier("ls.toast")
                    .id(toast.id)
                    .transition(reduceMotion ? .opacity : .move(edge: .top).combined(with: .opacity))
                }
            }
            .animation(reduceMotion ? .easeOut(duration: 0.2) : .spring(response: 0.38, dampingFraction: 0.72), value: center.current)
        }
    }

    private func tint(_ kind: LSToastKind) -> Color {
        switch kind {
        case .success: palette.success
        case .error: palette.danger
        case .info: palette.accent
        }
    }
}

extension View {
    func lsToastHost(_ center: LSToastCenter) -> some View { modifier(LSToastOverlay(center: center)) }
}
