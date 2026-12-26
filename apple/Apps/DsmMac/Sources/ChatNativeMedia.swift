import AppKit
import AVFoundation
import AVKit
import DsmCore
import DsmLocalization
import Observation
import SwiftUI

@MainActor
@Observable
final class ChatVoiceRecorder: NSObject, AVAudioRecorderDelegate {
    private(set) var isRecording = false
    private(set) var isRequestingAccess = false
    private(set) var fileURL: URL?
    private(set) var duration: TimeInterval = 0
    private(set) var errorMessage: String?
    @ObservationIgnored private var recorder: AVAudioRecorder?
    @ObservationIgnored private var clockTask: Task<Void, Never>?
    @ObservationIgnored private var generation = UUID()
    @ObservationIgnored private let directory = FileManager.default.temporaryDirectory
        .appendingPathComponent("LanStashChatVoice-\(UUID().uuidString)", isDirectory: true)

    func start() async {
        guard !isRecording, !isRequestingAccess else { return }
        discard()
        let request = generation
        isRequestingAccess = true
        defer { isRequestingAccess = false }
        let allowed: Bool
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: allowed = true
        case .notDetermined: allowed = await AVCaptureDevice.requestAccess(for: .audio)
        default: allowed = false
        }
        guard request == generation else { return }
        guard allowed else { errorMessage = L10n.string("chat.voice.permission"); return }
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true,
                                                    attributes: [.posixPermissions: 0o700])
            let file = directory.appendingPathComponent("voice.aac")
            let recording = try AVAudioRecorder(url: file, settings: [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: 44_100,
                AVNumberOfChannelsKey: 1,
                AVEncoderBitRateKey: 64_000
            ])
            recording.delegate = self
            guard recording.prepareToRecord(), recording.record(forDuration: 300) else {
                throw CocoaError(.fileWriteUnknown)
            }
            recorder = recording
            fileURL = file
            isRecording = true
            clockTask = Task { [weak self] in
                while !Task.isCancelled {
                    try? await Task.sleep(for: .milliseconds(250))
                    guard let self, self.isRecording else { return }
                    self.duration = self.recorder?.currentTime ?? self.duration
                }
            }
        } catch {
            discard()
            errorMessage = L10n.string("chat.voice.failed")
        }
    }

    func stop() {
        duration = recorder?.currentTime ?? duration
        recorder?.stop()
        recorder = nil
        isRecording = false
        clockTask?.cancel()
        clockTask = nil
    }

    func discard() {
        generation = UUID()
        stop()
        fileURL = nil
        duration = 0
        errorMessage = nil
        try? FileManager.default.removeItem(at: directory)
    }

    nonisolated func audioRecorderDidFinishRecording(_ recorder: AVAudioRecorder, successfully flag: Bool) {
        Task { @MainActor [weak self] in
            guard let self, self.isRecording else { return }
            self.stop()
            if !flag { self.discard(); self.errorMessage = L10n.string("chat.voice.failed") }
        }
    }

    deinit {
        clockTask?.cancel()
        try? FileManager.default.removeItem(at: directory)
    }
}

struct ChatVoiceSheet: View {
    @Environment(\.dismiss) private var dismiss
    let model: ChatWorkspaceModel
    let conversation: ChatConversation
    @State private var recorder = ChatVoiceRecorder()
    @State private var player: AVPlayer?
    @State private var error: String?
    @State private var isSending = false

    var body: some View {
        VStack(spacing: 18) {
            HStack {
                Text(L10n.string("chat.voice.title")).font(.headline)
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            Text(conversation.title).foregroundStyle(.secondary)
            Image(systemName: recorder.isRecording ? "waveform" : "mic.fill")
                .font(.system(size: 44)).foregroundStyle(.tint).accessibilityHidden(true)
            Text(Duration.seconds(recorder.duration).formatted(.time(pattern: .minuteSecond)))
                .font(.title2.monospacedDigit())
                .accessibilityLabel(L10n.string("chat.voice.duration"))
            if let message = recorder.errorMessage ?? error {
                Text(message).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            if recorder.isRecording {
                Text(L10n.string("chat.voice.limit")).font(.caption).foregroundStyle(.secondary)
                Button(L10n.string("chat.voice.stop"), systemImage: "stop.fill") { recorder.stop() }
            } else if let file = recorder.fileURL {
                HStack {
                    Button(L10n.string("chat.voice.preview"), systemImage: "play.fill") {
                        player?.pause()
                        player = AVPlayer(url: file)
                        player?.play()
                    }
                    Button(L10n.string("chat.voice.discard"), systemImage: "trash") {
                        player?.pause(); player = nil; recorder.discard()
                    }
                    Spacer()
                    Button(L10n.string("chat.voice.send"), systemImage: "paperplane.fill") {
                        isSending = true
                        player?.pause()
                        Task {
                            guard model.canRecordVoice, model.selectedConversationID == conversation.id,
                                  !model.isPerformingAction else {
                                error = L10n.string("chat.feature.unavailable"); isSending = false; return
                            }
                            do {
                                let staged = try model.stageVoiceRecording(file)
                                // 交给现有发送状态保存；关闭录音窗口不会删除待恢复附件。
                                _ = await model.send(text: nil, attachmentURLs: [staged], conversationID: conversation.id)
                                dismiss()
                            } catch {
                                self.error = L10n.string("chat.voice.failed")
                                isSending = false
                            }
                        }
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(recorder.duration < 0.5 || !model.canRecordVoice || model.selectedConversationID != conversation.id)
                }
                .disabled(isSending || model.isPerformingAction)
            } else {
                Button(L10n.string("chat.voice.start"), systemImage: "record.circle") {
                    Task { await recorder.start() }
                }
                .disabled(recorder.isRequestingAccess)
                if recorder.isRequestingAccess { ProgressView() }
            }
        }
        .padding(24).frame(width: 480, alignment: .topLeading)
        .onDisappear { player?.pause(); player = nil; recorder.discard() }
    }
}

struct ChatMediaSelection: Identifiable {
    let message: ChatMessage
    let attachment: ChatAttachment
    var id: String { message.id + ":" + attachment.id }
}

/// 每个会话只播放一段语音；下载与播放始终留在应用内。
@MainActor
@Observable
final class ChatVoicePlayback: NSObject, AVAudioPlayerDelegate {
    private(set) var selectionID: String?
    private(set) var isLoading = false
    private(set) var isPlaying = false
    private(set) var currentTime: TimeInterval = 0
    private(set) var duration: TimeInterval = 0
    private(set) var knownDurations: [String: TimeInterval] = [:]
    private(set) var errorMessage: String?
    @ObservationIgnored private var player: AVAudioPlayer?
    @ObservationIgnored private var loadingTask: Task<URL, Error>?
    @ObservationIgnored private var progressTask: Task<Void, Never>?
    @ObservationIgnored private var localFile: URL?
    @ObservationIgnored private var generation = UUID()

    var progress: Double {
        guard duration > 0 else { return 0 }
        return min(max(currentTime / duration, 0), 1)
    }

    func resolvedDuration(for selection: ChatMediaSelection) -> TimeInterval? {
        if selectionID == selection.id, duration > 0 {
            return duration
        }
        if let cached = knownDurations[selection.id], cached > 0 {
            return cached
        }
        if let millis = selection.attachment.durationMilliseconds, millis > 0 {
            return Double(millis) / 1000
        }
        return nil
    }

    func toggle(_ selection: ChatMediaSelection, model: ChatWorkspaceModel) async {
        if selectionID == selection.id, let player {
            if player.isPlaying {
                player.pause()
                isPlaying = false
                currentTime = player.currentTime
                stopProgressTimer()
            } else {
                isPlaying = player.play()
                if isPlaying {
                    startProgressTimer()
                } else {
                    errorMessage = L10n.string("chat.media.recovery")
                }
            }
            return
        }
        guard selectionID != selection.id || !isLoading else { return }
        stop()
        selectionID = selection.id
        isLoading = true
        let request = generation
        let task = Task { try await model.prepareMedia(message: selection.message, attachment: selection.attachment) }
        loadingTask = task
        do {
            let file = try await task.value
            guard generation == request, !Task.isCancelled else {
                model.discardTemporaryMedia(file)
                if generation == request { stop() }
                return
            }
            localFile = file
            let audio = try AVAudioPlayer(contentsOf: file)
            audio.delegate = self
            guard audio.prepareToPlay(), audio.play() else { throw CocoaError(.fileReadCorruptFile) }
            player = audio
            duration = audio.duration
            currentTime = 0
            if audio.duration > 0 {
                knownDurations[selection.id] = audio.duration
            }
            isPlaying = true
            isLoading = false
            loadingTask = nil
            startProgressTimer()
        } catch {
            guard generation == request else { return }
            stop()
            if !(error is CancellationError) {
                selectionID = selection.id
                errorMessage = L10n.string("chat.media.recovery")
            }
        }
    }

    func seek(to fraction: Double, selection: ChatMediaSelection) {
        guard selectionID == selection.id, let player, player.duration > 0 else { return }
        let clamped = min(max(fraction, 0), 1)
        let targetTime = clamped * player.duration
        player.currentTime = targetTime
        currentTime = targetTime
    }

    func stop() {
        generation = UUID()
        loadingTask?.cancel()
        loadingTask = nil
        stopProgressTimer()
        player?.stop()
        player = nil
        if let localFile { try? FileManager.default.removeItem(at: localFile) }
        localFile = nil
        selectionID = nil
        isLoading = false
        isPlaying = false
        currentTime = 0
        duration = 0
        errorMessage = nil
    }

    private func startProgressTimer() {
        stopProgressTimer()
        let request = generation
        progressTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(50))
                guard let self, self.generation == request, self.isPlaying, let player = self.player else { return }
                self.currentTime = player.currentTime
            }
        }
    }

    private func stopProgressTimer() {
        progressTask?.cancel()
        progressTask = nil
    }

    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        let identity = ObjectIdentifier(player)
        Task { @MainActor [weak self] in
            guard let self, let currentPlayer = self.player, ObjectIdentifier(currentPlayer) == identity else { return }
            self.stopProgressTimer()
            self.isPlaying = false
            self.currentTime = 0
            currentPlayer.currentTime = 0
            if !flag { self.errorMessage = L10n.string("chat.media.recovery") }
        }
    }

    deinit {
        loadingTask?.cancel()
        progressTask?.cancel()
        if let localFile { try? FileManager.default.removeItem(at: localFile) }
    }
}

/// 现代聊天风格语音波形条：圆形播控按钮 + 有机声纹波形（支持进度着色与点击跳转）+ 精简时长/时间。
struct ChatVoiceWaveformBar: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast
    let selection: ChatMediaSelection
    let playback: ChatVoicePlayback?
    var isCurrentUser = false
    var fallbackTimeLabel: String? = nil
    let onPlay: () -> Void

    private var palette: MacAppearancePalette {
        MacAppearancePalette(scheme: scheme, increasedContrast: contrast == .increased)
    }

    private var isActive: Bool {
        playback?.selectionID == selection.id
    }

    private var isLoading: Bool {
        isActive && playback?.isLoading == true
    }

    private var isPlaying: Bool {
        isActive && playback?.isPlaying == true
    }

    private var resolvedDuration: TimeInterval? {
        playback?.resolvedDuration(for: selection)
    }

    private var progress: Double {
        guard isActive, let playback else { return 0 }
        return playback.progress
    }

    private var barCount: Int {
        guard let seconds = resolvedDuration else { return 22 }
        if seconds < 4 { return 18 }
        if seconds < 15 { return 24 }
        return 28
    }

    private var barHeights: [CGFloat] {
        Self.deterministicWaveform(seed: selection.attachment.id, count: barCount)
    }

    private var trailingLabel: String {
        if isActive, let playback, playback.isPlaying || playback.currentTime > 0 {
            return Self.formatDuration(playback.currentTime)
        }
        if let total = resolvedDuration {
            return Self.formatDuration(total)
        }
        if let fallbackTimeLabel, !fallbackTimeLabel.isEmpty {
            return fallbackTimeLabel
        }
        return L10n.string("ios.chat.voice.label")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 10) {
                Button(action: onPlay) {
                    ZStack {
                        Circle()
                            .fill(isCurrentUser ? Color.white.opacity(0.96) : palette.accentFill)
                        if isLoading {
                            ProgressView()
                                .controlSize(.small)
                                .tint(isCurrentUser ? palette.accentFill : Color.white)
                                .scaleEffect(0.72)
                        } else {
                            Image(systemName: isPlaying ? "pause.fill" : "play.fill")
                                .font(.system(size: 12.5, weight: .bold))
                                .foregroundStyle(isCurrentUser ? palette.accentFill : Color.white)
                                .offset(x: isPlaying ? 0 : 1)
                        }
                    }
                    .frame(width: 34, height: 34)
                    .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .disabled(isLoading)
                .accessibilityIdentifier("chat.media.playback")
                .accessibilityLabel(
                    L10n.string(isLoading ? "chat.media.loading" : isPlaying ? "chat.media.pause" : "chat.media.play")
                )

                waveformTrack
                    .frame(height: 26)
                    .padding(.trailing, 4)
                    .layoutPriority(1)

                Text(trailingLabel)
                    .font(.system(size: 11.5, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(
                        isCurrentUser
                            ? Color.white.opacity(resolvedDuration != nil || isActive ? 0.92 : 0.78)
                            : Color.secondary
                    )
                    .lineLimit(1)
                    .fixedSize()
            }

            if isActive, let error = playback?.errorMessage {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(isCurrentUser ? Color.white.opacity(0.90) : Color.red)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private var waveformTrack: some View {
        GeometryReader { geometry in
            let heights = barHeights
            let count = max(heights.count, 1)
            let activeColor = isCurrentUser ? Color.white : (scheme == .dark ? palette.accentText : palette.accentFill)
            let inactiveColor = isCurrentUser
                ? Color.white.opacity(0.48)
                : (scheme == .dark ? palette.accentText.opacity(0.46) : palette.accentFill.opacity(0.34))
            let showProgress = isActive && (isPlaying || progress > 0)

            HStack(alignment: .center, spacing: 2.8) {
                ForEach(Array(heights.enumerated()), id: \.offset) { index, normalized in
                    let barPosition = (Double(index) + 0.5) / Double(count)
                    let filled = showProgress && barPosition <= progress
                    let isPlayhead = isPlaying && abs(barPosition - progress) < (1.0 / Double(count))
                    Capsule(style: .continuous)
                        .fill(filled ? activeColor : inactiveColor)
                        .frame(
                            maxWidth: 2.8,
                            minHeight: 4,
                            idealHeight: max(4, normalized * 23 * (isPlayhead ? 1.12 : 1.0)),
                            maxHeight: max(4, normalized * 23 * (isPlayhead ? 1.12 : 1.0))
                        )
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onEnded { value in
                        guard !isLoading else { return }
                        if isActive, let playback, playback.duration > 0 {
                            let fraction = value.location.x / max(geometry.size.width, 1)
                            playback.seek(to: fraction, selection: selection)
                        } else {
                            onPlay()
                        }
                    }
            )
            .animation(.linear(duration: 0.06), value: progress)
        }
    }

    private static func formatDuration(_ seconds: TimeInterval) -> String {
        let totalSeconds = max(1, Int(seconds.rounded()))
        let minutes = totalSeconds / 60
        let remaining = totalSeconds % 60
        return String(format: "%d:%02d", minutes, remaining)
    }

    /// 由附件 ID 确定性生成非对称类人声多音节包络，避免单调或左右对称的机械感。
    private static func deterministicWaveform(seed: String, count: Int) -> [CGFloat] {
        var hash: UInt64 = 14_695_981_039_346_656_037
        for byte in seed.utf8 {
            hash ^= UInt64(byte)
            hash &*= 1_099_511_628_211
        }
        func nextUnit() -> Double {
            hash ^= hash >> 12
            hash ^= hash << 25
            hash ^= hash >> 27
            return Double((hash &* 2_685_821_657_736_338_717) >> 40) / Double(1 << 24)
        }
        let peak1 = 0.22 + nextUnit() * 0.14
        let peak2 = 0.56 + nextUnit() * 0.16
        let peak3 = 0.80 + nextUnit() * 0.10
        return (0..<count).map { index in
            let p = Double(index) / Double(max(count - 1, 1))
            let burst1 = exp(-pow((p - peak1) / 0.15, 2))
            let burst2 = 0.92 * exp(-pow((p - peak2) / 0.18, 2))
            let burst3 = 0.68 * exp(-pow((p - peak3) / 0.13, 2))
            let envelope = min(1.0, 0.22 + 0.85 * max(burst1, max(burst2, burst3)))
            let detail = 0.42 + 0.58 * nextUnit()
            let amplitude = 0.16 + 0.84 * envelope * detail
            return CGFloat(min(max(amplitude, 0.16), 1.0))
        }
    }
}

struct ChatMediaPlaybackButton: View {
    let selection: ChatMediaSelection
    let playback: ChatVoicePlayback?
    var isCurrentUser = false
    let onPlay: () -> Void

    var body: some View {
        if selection.attachment.kind == .voice {
            ChatVoiceWaveformBar(
                selection: selection,
                playback: playback,
                isCurrentUser: isCurrentUser,
                onPlay: onPlay
            )
        } else {
            let active = playback?.selectionID == selection.id
            let loading = active && playback?.isLoading == true
            let playing = active && playback?.isPlaying == true
            VStack(alignment: .leading, spacing: 6) {
                Button(action: onPlay) {
                    HStack(spacing: 8) {
                        if loading { ProgressView().controlSize(.small) }
                        Label(L10n.string(loading ? "chat.media.loading" : playing ? "chat.media.pause" : "chat.media.play"),
                              systemImage: playing ? "pause.circle.fill" : "play.circle.fill")
                    }
                    .padding(.horizontal, 10).frame(minHeight: 32)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(isCurrentUser ? Color.white : MacAppearancePalette.adaptiveAccentText)
                .background(isCurrentUser ? Color.white.opacity(0.14) : MacAppearancePalette.adaptiveAccentText.opacity(0.10),
                            in: RoundedRectangle(cornerRadius: 8))
                .disabled(loading)
                .accessibilityIdentifier("chat.media.playback")
                if active, let error = playback?.errorMessage {
                    Text(error).font(.caption).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }
}

struct ChatMediaSheet: View {
    @Environment(\.dismiss) private var dismiss
    let model: ChatWorkspaceModel
    let selection: ChatMediaSelection
    @State private var player: AVPlayer?
    @State private var localFile: URL?
    @State private var error: String?
    @State private var attempt = 0

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(selection.attachment.fileName).font(.headline).lineLimit(2)
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }.keyboardShortcut(.cancelAction)
            }.padding(16)
            Divider()
            if let player {
                VideoPlayer(player: player)
                    .accessibilityLabel(L10n.string("chat.media.player"))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error {
                ContentUnavailableView {
                    Label(L10n.string("chat.media.failed"), systemImage: "play.slash")
                } description: { Text(error) } actions: {
                    Button(L10n.string("ui.b8784c8dd5636ff2")) { attempt += 1 }
                }.fillsAvailableContentArea()
            } else {
                VStack {
                    ProgressView(value: model.attachmentDownloadProgress(for: selection.message.id))
                    Text(L10n.string("chat.media.loading"))
                }.padding(30).fillsAvailableContentArea()
            }
        }
        .frame(width: 680, height: selection.attachment.kind == .video ? 480 : 260)
        .task(id: attempt) {
            error = nil
            do {
                let file = try await model.prepareMedia(message: selection.message, attachment: selection.attachment)
                localFile = file
                let asset = AVURLAsset(url: file)
                guard try await asset.load(.isPlayable) else { throw CocoaError(.fileReadCorruptFile) }
                try Task.checkCancellation()
                player = AVPlayer(playerItem: AVPlayerItem(asset: asset))
            } catch is CancellationError {
                cleanUp()
            } catch {
                cleanUp()
                self.error = L10n.string("chat.media.recovery")
            }
        }
        .onDisappear { cleanUp() }
    }

    private func cleanUp() {
        player?.pause()
        player?.replaceCurrentItem(with: nil)
        player = nil
        if let file = localFile { model.discardTemporaryMedia(file) }
        localFile = nil
    }
}
