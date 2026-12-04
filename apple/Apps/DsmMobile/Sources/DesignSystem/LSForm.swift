import DsmLocalization
import SwiftUI

/// iOS Inset Grouped 风格分组：柔和分组标题 + 纯白大圆角卡片，行与行之间是带缩进的细分割线。
struct LSFormSection<Content: View>: View {
    var title: String?
    var footer: String?
    @ViewBuilder var content: () -> Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let title {
                Text(title)
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.secondary)
                    .textCase(.uppercase)
                    .padding(.horizontal, 16)
                    .accessibilityAddTraits(.isHeader)
            }
            VStack(spacing: 0) {
                _VariadicView.Tree(LSFormRowsLayout()) { content() }
            }
            .lsCard()
            if let footer {
                Text(footer).font(.footnote).foregroundStyle(.secondary).padding(.horizontal, 16)
            }
        }
    }
}

/// 在相邻行之间插入缩进分割线。
private struct LSFormRowsLayout: _VariadicView_MultiViewRoot {
    @Environment(\.lsPalette) private var palette

    func body(children: _VariadicView.Children) -> some View {
        let lastID = children.last?.id
        ForEach(children) { child in
            child
            if child.id != lastID {
                Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 52)
            }
        }
    }
}

enum LSFieldKind {
    case text, secure, number, oneTimeCode, username
}

/// 无硬边框的内嵌输入行：聚焦时图标与标签点亮为主题蓝，右侧提供显隐密码或一键清除。
struct LSTextFieldRow: View {
    let systemImage: String
    let label: String
    @Binding var text: String
    var placeholder = ""
    var kind: LSFieldKind = .text
    var identifier: String?
    var onSubmit: () -> Void = {}
    @FocusState private var focused: Bool
    @State private var revealed = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 17, weight: .medium))
                .foregroundStyle(focused ? palette.accent : .secondary)
                .frame(width: 24)
            VStack(alignment: .leading, spacing: 2) {
                Text(label)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(focused ? palette.accent : .secondary)
                field
                    .font(.body)
                    .focused($focused)
                    .submitLabel(.next)
                    .onSubmit(onSubmit)
                    .accessibilityLabel(label)
                    .accessibilityIdentifier(identifier ?? "")
            }
            if kind == .secure, !text.isEmpty {
                Button { revealed.toggle() } label: {
                    Image(systemName: revealed ? "eye.slash" : "eye")
                        .foregroundStyle(.secondary)
                        .frame(width: LSMetrics.touchTarget, height: LSMetrics.touchTarget)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string(revealed ? "ios.form.password.hide" : "ios.form.password.show"))
            } else if focused, !text.isEmpty {
                Button { text = "" } label: {
                    Image(systemName: "xmark.circle.fill")
                        .foregroundStyle(.tertiary)
                        .frame(width: LSMetrics.touchTarget, height: LSMetrics.touchTarget)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.form.clear"))
            }
        }
        .padding(.leading, 16)
        .padding(.trailing, 6)
        .padding(.vertical, 8)
        .frame(minHeight: 60)
        .contentShape(Rectangle())
        .onTapGesture { focused = true }
        .animation(.easeOut(duration: 0.15), value: focused)
    }

    @ViewBuilder private var field: some View {
        switch kind {
        case .secure where !revealed:
            SecureField(placeholder, text: $text).textContentType(.password)
        case .secure:
            TextField(placeholder, text: $text).textContentType(.password).plainInput()
        case .number:
            TextField(placeholder, text: $text).keyboardType(.numberPad)
        case .oneTimeCode:
            TextField(placeholder, text: $text).keyboardType(.numberPad).textContentType(.oneTimeCode)
        case .username:
            TextField(placeholder, text: $text).textContentType(.username).plainInput()
        case .text:
            TextField(placeholder, text: $text).plainInput()
        }
    }
}

/// 分组内的开关行。
struct LSToggleRow: View {
    let systemImage: String
    let label: String
    @Binding var isOn: Bool
    var identifier: String?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Toggle(isOn: $isOn) {
            HStack(spacing: 12) {
                Image(systemName: systemImage).font(.system(size: 17, weight: .medium))
                    .foregroundStyle(.secondary).frame(width: 24)
                Text(label)
            }
        }
        .tint(palette.accent)
        .padding(.horizontal, 16)
        .frame(minHeight: LSMetrics.rowHeight)
        .accessibilityIdentifier(identifier ?? "")
    }
}

/// 分组内可点击的导航或选择行：右侧展示当前值与箭头。
struct LSValueRow: View {
    let systemImage: String
    let label: String
    var value: String?
    var tint: Color?
    var showsChevron = true

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: systemImage).font(.system(size: 17, weight: .medium))
                .foregroundStyle(tint ?? .secondary).frame(width: 24)
            Text(label).foregroundStyle(tint ?? .primary)
            Spacer(minLength: 8)
            if let value { Text(value).foregroundStyle(.secondary).lineLimit(1) }
            if showsChevron {
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
            }
        }
        .padding(.horizontal, 16)
        .frame(minHeight: LSMetrics.rowHeight)
        .contentShape(Rectangle())
    }
}

/// 弹窗内独立输入框：柔和浅灰填充，聚焦时细边框点亮为主题蓝。
struct LSDialogTextField: View {
    let placeholder: String
    @Binding var text: String
    var isSecure = false
    @FocusState private var focused: Bool
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if isSecure { SecureField(placeholder, text: $text) } else { TextField(placeholder, text: $text).plainInput() }
        }
        .focused($focused)
        .padding(.horizontal, 14)
        .frame(minHeight: 46)
        .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous)
            .strokeBorder(focused ? palette.accent : .clear, lineWidth: 1))
        .animation(.easeOut(duration: 0.15), value: focused)
    }
}

private extension View {
    func plainInput() -> some View {
        textInputAutocapitalization(.never).autocorrectionDisabled()
    }
}
