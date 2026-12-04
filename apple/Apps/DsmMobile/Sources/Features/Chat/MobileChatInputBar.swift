import DsmCore
import DsmLocalization
import Observation
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

/// 微信风格语音输入状态机：必须由用户主动按住触发，支持上滑取消与松手试听后再确认发送。
@MainActor
@Observable
final class MobileChatVoiceComposer {
    enum Phase: Equatable, Sendable {
        case idle
        case recording(cancelling: Bool)
        case preview
    }

    static let cancelDragThreshold: CGFloat = 64

    private(set) var phase: Phase = .idle
    private var holdActive = false
    private var recordingTask: Task<Void, Never>?

    var isCancelling: Bool {
        if case .recording(let cancelling) = phase { return cancelling }
        return false
    }

    var isRecordingOverlayVisible: Bool {
        if case .recording = phase { return true }
        return false
    }

    func beginHold(audio: MobileChatAudioModel, ifAllowed: @escaping @MainActor () -> Bool) {
        guard phase == .idle, !holdActive, ifAllowed() else { return }
        holdActive = true
        phase = .recording(cancelling: false)
        recordingTask?.cancel()
        recordingTask = Task { [weak self] in
            await audio.startRecording { [weak self] in
                guard let self, self.holdActive else { return false }
                return ifAllowed()
            }
            guard let self else { return }
            if !audio.isRecording {
                self.holdActive = false
                self.phase = audio.canSendRecording ? .preview : .idle
            }
        }
    }

    func updateDrag(translationY: CGFloat) {
        guard holdActive, case .recording = phase else { return }
        phase = .recording(cancelling: translationY <= -Self.cancelDragThreshold)
    }

    func endHold(audio: MobileChatAudioModel) {
        guard holdActive else { return }
        let cancelling = isCancelling
        holdActive = false
        recordingTask?.cancel()
        recordingTask = nil
        if cancelling {
            audio.discardRecording()
            phase = .idle
            return
        }
        if audio.isRecording {
            audio.stopRecording()
        }
        phase = audio.canSendRecording ? .preview : .idle
    }

    func discardPreview(audio: MobileChatAudioModel) {
        holdActive = false
        recordingTask?.cancel()
        recordingTask = nil
        audio.discardRecording()
        phase = .idle
    }

    func sendPreview(send: () async -> Void, audio: MobileChatAudioModel) async {
        guard phase == .preview, audio.canSendRecording else { return }
        await send()
        sync(with: audio)
    }

    func sync(with audio: MobileChatAudioModel) {
        if holdActive, audio.isRecording {
            if case .recording = phase { return }
            phase = .recording(cancelling: false)
        } else if audio.canSendRecording {
            holdActive = false
            phase = .preview
        } else if !holdActive {
            phase = .idle
        }
    }

    func reset(audio: MobileChatAudioModel) {
        holdActive = false
        recordingTask?.cancel()
        recordingTask = nil
        audio.discardRecording()
        phase = .idle
    }
}

/// 微信风格底部输入栏：左语音/键盘切换、中自适应多行输入或按住说话、右表情与 `+` 更多面板。
struct MobileChatInputBar: View {
    enum ExpandedPanel: Equatable {
        case none, emoji, more
    }

    let model: MobileChatModel
    let voiceComposer: MobileChatVoiceComposer
    let conversation: ChatConversation
    let onOpenPoll: () -> Void
    let onOpenSchedule: () -> Void
    let onOpenAnnouncements: () -> Void
    let onToast: (String, LSToastKind) -> Void

    @State private var isVoiceMode = false
    @State private var expandedPanel: ExpandedPanel = .none
    @State private var selectedPhotoItem: PhotosPickerItem?
    @State private var showsPhotoPicker = false
    @State private var showsFileImporter = false
    @FocusState private var textFieldFocused: Bool
    @Environment(\.lsPalette) private var palette

    private static let commonEmojis: [String] = [
        "😀", "😄", "😁", "😂", "🤣", "😅", "😊",
        "😍", "🥰", "😘", "😉", "😋", "😎", "🤔",
        "😐", "🙄", "😏", "😌", "😔", "😢", "😭",
        "😱", "😡", "🤯", "🥳", "🥺", "😴", "🤧",
        "👍", "👎", "👌", "✌️", "👏", "🙌", "🙏",
        "🤝", "💪", "❤️", "💔", "🔥", "✨", "🎉"
    ]

    private var draftBinding: Binding<String> {
        Binding(
            get: { model.state.selectedDraft },
            set: { model.setDraft($0) }
        )
    }

    private var canShowSendButton: Bool {
        !model.state.selectedDraft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            || model.selectedAttachment != nil
    }

    var body: some View {
        VStack(spacing: 0) {
            Rectangle().fill(palette.separator).frame(height: 1)
            if model.selectedAttachment != nil || model.state.isPreparingAttachment || model.state.isSendingAttachment {
                attachmentPreviewStrip
            }
            if voiceComposer.phase == .preview, model.audio.canSendRecording {
                voicePreviewBar
            } else {
                mainInputRow
            }
            if expandedPanel == .emoji {
                emojiPanel
            } else if expandedPanel == .more {
                morePanel
            }
        }
        .background(palette.surface)
        .photosPicker(
            isPresented: $showsPhotoPicker,
            selection: $selectedPhotoItem,
            matching: .any(of: [.images, .videos]),
            photoLibrary: .shared()
        )
        .onChange(of: selectedPhotoItem) { _, item in
            guard let item else { return }
            selectedPhotoItem = nil
            expandedPanel = .none
            model.preparePhotoAttachment(MobileChatSystemPhotoItem(item))
        }
        .fileImporter(
            isPresented: $showsFileImporter,
            allowedContentTypes: [.item],
            allowsMultipleSelection: false
        ) { result in
            expandedPanel = .none
            switch result {
            case .success(let urls):
                if let url = urls.first {
                    model.prepareFileAttachment(url)
                } else {
                    model.rejectAttachmentSelection()
                }
            case .failure:
                onToast(L10n.string("ios.chat.attachment.pick-failed"), .error)
            }
        }
        .onChange(of: textFieldFocused) { _, focused in
            if focused { expandedPanel = .none }
        }
        .onChange(of: model.audio.canSendRecording) { _, _ in
            voiceComposer.sync(with: model.audio)
        }
        .onChange(of: model.audio.recordingErrorKey) { _, key in
            guard let key else { return }
            onToast(L10n.string(key), .error)
        }
    }

    private var mainInputRow: some View {
        HStack(alignment: .bottom, spacing: 8) {
            if model.state.availability.supportedFeatures.contains(.voiceMessage) {
                Button {
                    isVoiceMode.toggle()
                    if isVoiceMode {
                        textFieldFocused = false
                        expandedPanel = .none
                    } else {
                        textFieldFocused = true
                    }
                } label: {
                    Image(systemName: isVoiceMode ? "keyboard" : "waveform.circle")
                        .font(.system(size: 24, weight: .regular))
                        .foregroundStyle(.primary)
                        .frame(width: 38, height: 38)
                }
                .buttonStyle(.plain)
                .disabled(!model.canComposeMessage)
                .accessibilityLabel(L10n.string(isVoiceMode ? "ios.chat.input.keyboard-mode" : "ios.chat.input.voice-mode"))
            }

            if isVoiceMode {
                holdToRecordButton
            } else {
                TextField(L10n.string("ios.chat.input.placeholder"), text: draftBinding, axis: .vertical)
                    .lineLimit(1...5)
                    .font(.body)
                    .focused($textFieldFocused)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                    .frame(minHeight: 38)
                    .background(palette.fill, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 18, style: .continuous)
                            .strokeBorder(textFieldFocused ? palette.accent : palette.stroke, lineWidth: 1)
                    )
                    .disabled(!model.canComposeMessage)
                    .accessibilityLabel(L10n.string("ios.chat.input.placeholder"))
            }

            Button {
                isVoiceMode = false
                textFieldFocused = false
                withAnimation(.easeOut(duration: 0.18)) {
                    expandedPanel = expandedPanel == .emoji ? .none : .emoji
                }
            } label: {
                Image(systemName: expandedPanel == .emoji ? "keyboard" : "face.smiling")
                    .font(.system(size: 23, weight: .regular))
                    .foregroundStyle(expandedPanel == .emoji ? palette.accent : .primary)
                    .frame(width: 36, height: 38)
            }
            .buttonStyle(.plain)
            .disabled(!model.canComposeMessage)
            .accessibilityLabel(L10n.string("ios.chat.input.emoji"))

            if canShowSendButton && !isVoiceMode {
                Button {
                    Task { await model.sendSelectedMessage() }
                } label: {
                    Group {
                        if model.state.isSendingMessage || model.state.isSendingAttachment {
                            ProgressView().tint(.white).controlSize(.small)
                        } else {
                            Image(systemName: "arrow.up")
                                .font(.system(size: 16, weight: .bold))
                                .foregroundStyle(.white)
                        }
                    }
                    .frame(width: 36, height: 36)
                    .background(model.canSendSelectedDraft ? palette.accent : palette.accent.opacity(0.4), in: Circle())
                }
                .buttonStyle(.plain)
                .disabled(!model.canSendSelectedDraft)
                .accessibilityLabel(L10n.string("ios.chat.input.send"))
            } else {
                Button {
                    isVoiceMode = false
                    textFieldFocused = false
                    withAnimation(.easeOut(duration: 0.18)) {
                        expandedPanel = expandedPanel == .more ? .none : .more
                    }
                } label: {
                    Image(systemName: expandedPanel == .more ? "xmark.circle" : "plus.circle")
                        .font(.system(size: 24, weight: .regular))
                        .foregroundStyle(expandedPanel == .more ? palette.accent : .primary)
                        .frame(width: 36, height: 38)
                }
                .buttonStyle(.plain)
                .disabled(!model.canComposeMessage)
                .accessibilityLabel(L10n.string("ios.chat.input.more"))
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    private var holdToRecordButton: some View {
        let active = voiceComposer.isRecordingOverlayVisible
        let cancelling = voiceComposer.isCancelling
        return Text(L10n.string(
            cancelling ? "ios.chat.voice.release-cancel"
                : (active ? "ios.chat.voice.release-preview" : "ios.chat.voice.hold-to-talk")
        ))
        .font(.subheadline.weight(.semibold))
        .foregroundStyle(cancelling ? palette.danger : .primary)
        .frame(maxWidth: .infinity, minHeight: 38)
        .background(
            cancelling ? palette.dangerFill : (active ? palette.accent.opacity(0.14) : palette.fill),
            in: RoundedRectangle(cornerRadius: 18, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 18, style: .continuous)
                .strokeBorder(cancelling ? palette.danger : palette.stroke, lineWidth: 1)
        )
        .contentShape(Rectangle())
        .gesture(
            DragGesture(minimumDistance: 0)
                .onChanged { value in
                    if voiceComposer.phase == .idle {
                        voiceComposer.beginHold(audio: model.audio) { model.canRecordVoice }
                    } else {
                        voiceComposer.updateDrag(translationY: value.translation.height)
                    }
                }
                .onEnded { _ in
                    voiceComposer.endHold(audio: model.audio)
                }
        )
        .accessibilityAddTraits(.isButton)
        .accessibilityLabel(L10n.string("ios.chat.voice.hold-to-talk"))
    }

    private var voicePreviewBar: some View {
        let isPlayingPreview = model.audio.playbackID == "recording" && model.audio.isPlaying
        return HStack(spacing: 10) {
            Button {
                voiceComposer.discardPreview(audio: model.audio)
            } label: {
                Image(systemName: "trash")
                    .font(.system(size: 17, weight: .medium))
                    .foregroundStyle(palette.danger)
                    .frame(width: 40, height: 40)
                    .background(palette.dangerFill, in: Circle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.chat.voice.discard"))

            Button {
                model.audio.previewRecording()
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: isPlayingPreview ? "pause.fill" : "play.fill")
                        .font(.system(size: 14, weight: .bold))
                        .foregroundStyle(palette.accent)
                    Text(L10n.string(
                        isPlayingPreview ? "ios.chat.voice.preview-playing" : "ios.chat.voice.preview-ready",
                        MobileChatFormatters.duration(model.audio.duration)
                    ))
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(.primary)
                    Spacer(minLength: 4)
                    Image(systemName: "waveform")
                        .font(.subheadline)
                        .foregroundStyle(palette.accent)
                }
                .padding(.horizontal, 14)
                .frame(maxWidth: .infinity, minHeight: 40)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 20, style: .continuous))
            }
            .buttonStyle(.plain)

            Button {
                Task {
                    await voiceComposer.sendPreview(
                        send: { await model.sendVoiceRecording() },
                        audio: model.audio
                    )
                }
            } label: {
                Text(L10n.string("ios.chat.input.send"))
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 16)
                    .frame(minHeight: 40)
                    .background(palette.accent, in: Capsule())
            }
            .buttonStyle(.plain)
            .disabled(!model.canRecordVoice || !model.audio.canSendRecording)
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    private var attachmentPreviewStrip: some View {
        HStack(spacing: 10) {
            Image(systemName: attachmentSymbol)
                .font(.system(size: 18, weight: .medium))
                .foregroundStyle(palette.accent)
                .frame(width: 34, height: 34)
                .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 8, style: .continuous))

            VStack(alignment: .leading, spacing: 2) {
                if let selected = model.selectedAttachment {
                    Text(selected.fileName)
                        .font(.subheadline.weight(.medium))
                        .lineLimit(1)
                    if let bytes = selected.byteCount {
                        Text(ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                } else if model.state.isSendingAttachment {
                    Text(L10n.string("ios.chat.attachment.uploading"))
                        .font(.subheadline.weight(.medium))
                    if let fraction = model.state.attachmentProgressFraction {
                        ProgressView(value: fraction)
                            .tint(palette.accent)
                    }
                } else {
                    Text(L10n.string("ios.chat.attachment.preparing"))
                        .font(.subheadline.weight(.medium))
                }
            }
            Spacer(minLength: 8)
            if model.state.isSendingAttachment {
                Button {
                    model.cancelSelectedAttachmentSend()
                } label: {
                    Text(L10n.string("ios.chat.action.cancel"))
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.danger)
                }
                .buttonStyle(.plain)
            } else if model.selectedAttachment != nil {
                Button {
                    model.removeSelectedAttachment()
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 20))
                        .foregroundStyle(.secondary)
                        .frame(width: 32, height: 32)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.chat.attachment.remove"))
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(palette.fill.opacity(0.6))
    }

    private var attachmentSymbol: String {
        switch model.selectedAttachment?.kind {
        case .image: "photo"
        case .video: "video"
        case .voice: "waveform"
        case .file, nil: "doc"
        }
    }

    private var emojiPanel: some View {
        VStack(spacing: 0) {
            ScrollView {
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 4), count: 7), spacing: 8) {
                    ForEach(Self.commonEmojis, id: \.self) { emoji in
                        Button {
                            model.setDraft(model.state.selectedDraft + emoji)
                        } label: {
                            Text(emoji)
                                .font(.system(size: 26))
                                .frame(maxWidth: .infinity, minHeight: 38)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 12)
                .padding(.top, 12)
                .padding(.bottom, 6)
            }
            .frame(height: 184)

            HStack {
                Spacer()
                Button {
                    var draft = model.state.selectedDraft
                    if !draft.isEmpty {
                        draft.removeLast()
                        model.setDraft(draft)
                    }
                } label: {
                    Image(systemName: "delete.left")
                        .font(.system(size: 18, weight: .medium))
                        .foregroundStyle(model.state.selectedDraft.isEmpty ? .tertiary : .primary)
                        .frame(width: 44, height: 34)
                        .background(palette.surface, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(palette.stroke, lineWidth: 1))
                }
                .buttonStyle(.plain)
                .disabled(model.state.selectedDraft.isEmpty)
                .accessibilityLabel(L10n.string("ios.chat.emoji.backspace"))
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 10)
        }
        .background(palette.page)
    }

    private var morePanel: some View {
        let features = model.state.availability.supportedFeatures
        let canPickMedia = model.canSelectAttachment
            && (features.contains(.imageAttachment) || features.contains(.videoAttachment))
        let canPickFile = model.canSelectAttachment && features.contains(.fileAttachment)
        let canCreatePoll = model.polls?.canCreate(in: conversation) == true
        let canCreateSchedule = model.timedActions?.canCreateSchedule(in: conversation) == true
        let canAnnouncements = model.canViewAnnouncements(for: conversation)

        return LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 4), spacing: 16) {
            if canPickMedia {
                moreTile(title: L10n.string("ios.chat.more.photo"), systemImage: "photo.on.rectangle") {
                    showsPhotoPicker = true
                }
            }
            if canPickFile {
                moreTile(title: L10n.string("ios.chat.more.file"), systemImage: "doc.badge.plus") {
                    showsFileImporter = true
                }
            }
            if canCreatePoll {
                moreTile(title: L10n.string("ios.chat.more.poll"), systemImage: "chart.bar.doc.horizontal") {
                    expandedPanel = .none
                    onOpenPoll()
                }
            }
            if canCreateSchedule {
                moreTile(title: L10n.string("ios.chat.more.schedule"), systemImage: "clock.badge.checkmark") {
                    expandedPanel = .none
                    onOpenSchedule()
                }
            }
            if canAnnouncements {
                moreTile(title: L10n.string("ios.chat.more.announcements"), systemImage: "pin") {
                    expandedPanel = .none
                    onOpenAnnouncements()
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 18)
        .background(palette.page)
    }

    private func moreTile(title: String, systemImage: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            VStack(spacing: 8) {
                Image(systemName: systemImage)
                    .font(.system(size: 22, weight: .medium))
                    .foregroundStyle(palette.accent)
                    .frame(width: 54, height: 54)
                    .lsCard(radius: 14)
                Text(title)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
        }
        .buttonStyle(.plain)
    }
}

/// 录音悬浮提示卡片：展示实时时长，上滑达到取消阈值时高亮红底提醒。
struct MobileChatVoiceRecordingHUD: View {
    let isCancelling: Bool
    let duration: TimeInterval
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: isCancelling ? "xmark.circle.fill" : "mic.fill")
                .font(.system(size: 36, weight: .semibold))
                .foregroundStyle(isCancelling ? palette.danger : palette.accent)
                .frame(width: 68, height: 68)
                .background((isCancelling ? palette.danger : palette.accent).opacity(0.14), in: Circle())
            Text(MobileChatFormatters.duration(duration))
                .font(.title3.monospacedDigit().weight(.semibold))
                .foregroundStyle(.primary)
            Text(L10n.string(isCancelling ? "ios.chat.voice.release-cancel" : "ios.chat.voice.slide-cancel"))
                .font(.footnote.weight(.medium))
                .foregroundStyle(isCancelling ? palette.danger : .secondary)
        }
        .padding(.horizontal, 26)
        .padding(.vertical, 22)
        .lsCard(radius: LSMetrics.dialogRadius, elevated: true)
        .allowsHitTesting(false)
    }
}

/// 聊天界面通用的时间与时长格式化工具（遵循 App 当前语言环境）。
enum MobileChatFormatters {
    static func duration(_ seconds: TimeInterval) -> String {
        let clamped = max(0, Int(seconds.rounded()))
        let minutes = clamped / 60
        let remaining = clamped % 60
        return String(format: "%d:%02d", minutes, remaining)
    }

    static func timestamp(_ date: Date, now: Date = Date()) -> String {
        let calendar = Calendar.current
        let locale = L10n.locale
        if calendar.isDateInToday(date) {
            return date.formatted(Date.FormatStyle(date: .omitted, time: .shortened).locale(locale))
        }
        if calendar.isDate(date, equalTo: now, toGranularity: .year) {
            return date.formatted(Date.FormatStyle().month(.abbreviated).day().locale(locale))
        }
        return date.formatted(Date.FormatStyle(date: .numeric, time: .omitted).locale(locale))
    }

    static func fullTimestamp(_ date: Date) -> String {
        date.formatted(Date.FormatStyle(date: .abbreviated, time: .shortened).locale(L10n.locale))
    }

    static func dividerTimestamp(_ date: Date, now: Date = Date()) -> String {
        let calendar = Calendar.current
        let locale = L10n.locale
        if calendar.isDateInToday(date) {
            return date.formatted(Date.FormatStyle(date: .omitted, time: .shortened).locale(locale))
        }
        if calendar.isDate(date, equalTo: now, toGranularity: .year) {
            return date.formatted(Date.FormatStyle().month(.abbreviated).day().hour().minute().locale(locale))
        }
        return fullTimestamp(date)
    }

    static func badgeText(_ count: Int) -> String {
        count > 99 ? "99+" : count.formatted()
    }
}
