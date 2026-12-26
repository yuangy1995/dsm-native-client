import AVFoundation
import DsmCore
import DsmLocalization
import Observation
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// 播放器倍速档位与展示文案。
enum MobileMediaPlaybackSpeed {
    static let presets: [Float] = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0]
    static let defaultRate: Float = 1.0

    static func clamped(_ rate: Float) -> Float {
        guard rate.isFinite, rate > 0 else { return defaultRate }
        return min(max(rate, 0.5), 2.0)
    }

    static func label(for rate: Float) -> String {
        let normalized = clamped(rate)
        if normalized == floor(normalized) {
            return "\(Int(normalized)).0×"
        }
        let roundedTwo = (normalized * 100).rounded() / 100
        if (roundedTwo * 10).rounded() == roundedTwo * 10 {
            return String(format: "%.1f×", roundedTwo)
        }
        return String(format: "%.2f×", roundedTwo)
    }
}

/// Synology Photos 视频清晰度键到本地化标题的映射与默认匹配。
enum MobileMediaQualityLabel {
    static func localizationKey(for qualityKey: String) -> String {
        switch qualityKey {
        case "original": return "ios.media.quality.original"
        case "orig_h264": return "ios.media.quality.orig-h264"
        case "high": return "ios.media.quality.high"
        case "medium": return "ios.media.quality.medium"
        case "low": return "ios.media.quality.low"
        case "mobile": return "ios.media.quality.mobile"
        default: return "ios.media.quality.original"
        }
    }

    static func title(for qualityKey: String) -> String {
        L10n.string(localizationKey(for: qualityKey))
    }

    static func resolvedSelection(
        from options: [SynologyPhotoVideoQualityOption],
        selectedID: String?
    ) -> SynologyPhotoVideoQualityOption? {
        if let selectedID, let matched = options.first(where: { $0.id == selectedID }) {
            return matched
        }
        return options.first
    }
}

/// 播放器进度时间格式化（mm:ss 或 h:mm:ss）。
enum MobileMediaTimeFormatter {
    static func string(seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "0:00" }
        let total = Int(seconds.rounded(.down))
        let hours = total / 3600
        let minutes = (total % 3600) / 60
        let secs = total % 60
        if hours > 0 {
            return String(format: "%d:%02d:%02d", hours, minutes, secs)
        }
        return String(format: "%d:%02d", minutes, secs)
    }
}

private final class MobileMediaResourceLoader: NSObject,
    AVAssetResourceLoaderDelegate,
    @unchecked Sendable {
    static let maximumRangeLength = 4 * 1_024 * 1_024

    private let source: MediaStreamSource
    private let coordinator: MobileMediaRangeCoordinator
    private let onFailure: @Sendable () -> Void
    private let lock = NSLock()
    private var tasks: [ObjectIdentifier: Task<Void, Never>] = [:]

    init(
        source: MediaStreamSource,
        reader: any MobileSecureRangeReading = MobileSecureRangeReader(),
        onFailure: @escaping @Sendable () -> Void
    ) {
        self.source = source
        coordinator = MobileMediaRangeCoordinator(source: source, reader: reader)
        self.onFailure = onFailure
    }

    func resourceLoader(
        _ resourceLoader: AVAssetResourceLoader,
        shouldWaitForLoadingOfRequestedResource loadingRequest: AVAssetResourceLoadingRequest
    ) -> Bool {
        guard let dataRequest = loadingRequest.dataRequest else {
            if let information = loadingRequest.contentInformationRequest,
               let total = source.expectedContentLength,
               total > 0 {
                information.contentType = Self.typeIdentifier(
                    contentType: nil,
                    fileExtension: source.fileExtension
                )
                information.contentLength = total
                information.isByteRangeAccessSupported = true
                loadingRequest.finishLoading()
                return true
            }
            // 未预先提供内容长度时（例如 Synology Photos 视频与实况流），探测首部 2 字节读取真实类型与总长度。
            let identifier = ObjectIdentifier(loadingRequest)
            let task = Task { [weak self] in
                guard let self else { return }
                do {
                    let payload = try await coordinator.read(offset: 0, maximumLength: 2)
                    try Task.checkCancellation()
                    if let information = loadingRequest.contentInformationRequest {
                        information.contentType = Self.typeIdentifier(
                            contentType: payload.contentType,
                            fileExtension: source.fileExtension
                        )
                        information.contentLength = payload.totalLength
                        information.isByteRangeAccessSupported = payload.supportsByteRange
                    }
                    loadingRequest.finishLoading()
                } catch {
                    loadingRequest.finishLoading(with: error)
                    if !(error is CancellationError) { onFailure() }
                }
                removeTask(identifier)
            }
            lock.withLock { tasks[identifier] = task }
            return true
        }
        let offset = max(max(dataRequest.currentOffset, dataRequest.requestedOffset), 0)
        let length = min(max(dataRequest.requestedLength, 1), Self.maximumRangeLength)
        let identifier = ObjectIdentifier(loadingRequest)
        let task = Task { [weak self] in
            guard let self else { return }
            do {
                let payload = try await coordinator.read(
                    offset: offset,
                    maximumLength: length
                )
                try Task.checkCancellation()
                if let information = loadingRequest.contentInformationRequest {
                    information.contentType = Self.typeIdentifier(
                        contentType: payload.contentType,
                        fileExtension: source.fileExtension
                    )
                    information.contentLength = payload.totalLength
                    information.isByteRangeAccessSupported = payload.supportsByteRange
                }
                dataRequest.respond(with: payload.data)
                loadingRequest.finishLoading()
            } catch {
                loadingRequest.finishLoading(with: error)
                if !(error is CancellationError) { onFailure() }
            }
            removeTask(identifier)
        }
        lock.withLock { tasks[identifier] = task }
        return true
    }

    func resourceLoader(
        _ resourceLoader: AVAssetResourceLoader,
        didCancel loadingRequest: AVAssetResourceLoadingRequest
    ) {
        let identifier = ObjectIdentifier(loadingRequest)
        let task = lock.withLock { tasks.removeValue(forKey: identifier) }
        task?.cancel()
    }

    func cancelAll() {
        let values = lock.withLock {
            let values = Array(tasks.values)
            tasks.removeAll()
            return values
        }
        values.forEach { $0.cancel() }
    }

    private func removeTask(_ identifier: ObjectIdentifier) {
        _ = lock.withLock { tasks.removeValue(forKey: identifier) }
    }

    private static func typeIdentifier(
        contentType: String?,
        fileExtension: String?
    ) -> String? {
        if let contentType,
           let type = UTType(mimeType: contentType) {
            return type.identifier
        }
        if let fileExtension,
           let type = UTType(filenameExtension: fileExtension) {
            return type.identifier
        }
        return nil
    }
}

actor MobileMediaRangeCoordinator {
    private struct Waiter {
        let id: UUID
        let continuation: CheckedContinuation<Bool, Never>
    }

    private let source: MediaStreamSource
    private let reader: any MobileSecureRangeReading
    private var strongETag: String?
    private var isReading = false
    private var waiters: [Waiter] = []
    private var pendingWaiterIDs: Set<UUID> = []
    private var cancelledWaiterIDs: Set<UUID> = []

    init(source: MediaStreamSource, reader: any MobileSecureRangeReading) {
        self.source = source
        self.reader = reader
    }

    func read(offset: Int64, maximumLength: Int) async throws -> MobileSecureRangePayload {
        try await acquire()
        defer { release() }
        let payload = try await reader.read(
            source: source,
            offset: offset,
            maximumLength: maximumLength,
            ifMatch: strongETag,
            requiresStrongETag: false
        )
        if let current = strongETag {
            guard payload.strongETag == current else { throw URLError(.resourceUnavailable) }
        } else if let value = payload.strongETag {
            strongETag = value
        }
        return payload
    }

    private func acquire() async throws {
        try Task.checkCancellation()
        if !isReading {
            isReading = true
            return
        }
        let id = UUID()
        pendingWaiterIDs.insert(id)
        let granted = await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
                pendingWaiterIDs.remove(id)
                if cancelledWaiterIDs.remove(id) != nil {
                    continuation.resume(returning: false)
                    return
                }
                waiters.append(Waiter(id: id, continuation: continuation))
            }
        } onCancel: {
            Task { await self.cancelWaiter(id) }
        }
        guard granted else { throw CancellationError() }
    }

    private func release() {
        if waiters.isEmpty {
            isReading = false
        } else {
            waiters.removeFirst().continuation.resume(returning: true)
        }
    }

    private func cancelWaiter(_ id: UUID) {
        guard let index = waiters.firstIndex(where: { $0.id == id }) else {
            if pendingWaiterIDs.contains(id) { cancelledWaiterIDs.insert(id) }
            return
        }
        waiters.remove(at: index).continuation.resume(returning: false)
    }
}

@MainActor
@Observable
final class MobileMediaPlaybackModel {
    private(set) var player: AVPlayer?
    private(set) var isPreparing = true
    private(set) var hasFailed = false
    private(set) var isCurrentlyPlaying = false
    private(set) var isMuted = false
    private(set) var playbackRate: Float = MobileMediaPlaybackSpeed.defaultRate
    private(set) var currentTime: Double = 0
    private(set) var duration: Double = 0
    private(set) var pendingResumeTime: CMTime?
    private(set) var shouldResumePlayingAfterSwitch: Bool?

    @ObservationIgnored private var loader: MobileMediaResourceLoader?
    @ObservationIgnored private var preparationTask: Task<Void, Never>?
    @ObservationIgnored private var generation = UUID()
    @ObservationIgnored private var source: MediaStreamSource?
    @ObservationIgnored private var endObserver: NSObjectProtocol?
    @ObservationIgnored private var statusObserver: NSKeyValueObservation?
    @ObservationIgnored private var timeControlObserver: NSKeyValueObservation?
    @ObservationIgnored private var timeObserver: Any?
    @ObservationIgnored private var requestedPlayback: Bool?
    @ObservationIgnored private var onFinished: (() -> Void)?
    @ObservationIgnored private var onFailure: (() -> Void)?
    @ObservationIgnored private var hasEnded = false
    @ObservationIgnored private var isScrubbing = false
    @ObservationIgnored private let reader: any MobileSecureRangeReading

    init(reader: any MobileSecureRangeReading = MobileSecureRangeReader()) { self.reader = reader }

    func configurePlayback(isPlaying: Bool?, onFinished: (() -> Void)?, onFailure: (() -> Void)?) {
        requestedPlayback = isPlaying
        self.onFinished = onFinished
        self.onFailure = onFailure
    }

    func setPlaying(_ isPlaying: Bool?) {
        requestedPlayback = isPlaying
        guard !isPreparing, !hasFailed, let isPlaying else { return }
        applyPlayback(isPlaying)
    }

    func togglePlayPause() {
        guard !isPreparing, !hasFailed else { return }
        applyPlayback(!isCurrentlyPlaying)
    }

    func setPlaybackRate(_ rate: Float) {
        let normalized = MobileMediaPlaybackSpeed.clamped(rate)
        playbackRate = normalized
        guard let player else { return }
        player.defaultRate = normalized
        if isCurrentlyPlaying || player.timeControlStatus == .playing || player.rate > 0 {
            player.rate = normalized
        }
    }

    func toggleMute() {
        isMuted.toggle()
        player?.isMuted = isMuted
    }

    func setScrubbing(_ scrubbing: Bool) {
        isScrubbing = scrubbing
    }

    func seek(to seconds: Double) {
        let upper = duration > 0 ? duration : max(seconds, 0)
        let clamped = min(max(seconds, 0), upper)
        currentTime = clamped
        if duration > 0, clamped < duration - 0.1 {
            hasEnded = false
        }
        guard let player, !hasFailed else {
            if clamped > 0 {
                pendingResumeTime = CMTime(seconds: clamped, preferredTimescale: 600)
            }
            return
        }
        let target = CMTime(seconds: clamped, preferredTimescale: 600)
        let shouldKeepPlaying = isCurrentlyPlaying
        let requestGeneration = generation
        player.defaultRate = playbackRate
        player.seek(to: target, toleranceBefore: .zero, toleranceAfter: .zero) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.generation == requestGeneration, let currentPlayer = self.player else { return }
                currentPlayer.defaultRate = self.playbackRate
                if shouldKeepPlaying && self.isCurrentlyPlaying {
                    currentPlayer.rate = self.playbackRate
                }
            }
        }
    }

    func seekBy(deltaSeconds: Double) {
        seek(to: currentTime + deltaSeconds)
    }

    /// 切换清晰度或恢复流前保存当前进度与播放状态，待新流就绪后无感续播。
    func captureStateForSourceSwitch(explicitTime: CMTime? = nil) {
        let candidate: CMTime?
        if let explicitTime {
            candidate = explicitTime
        } else if let player {
            let playerTime = player.currentTime()
            if playerTime.isValid, !playerTime.isIndefinite, CMTimeGetSeconds(playerTime) > 0 {
                candidate = playerTime
            } else if currentTime > 0 {
                candidate = CMTime(seconds: currentTime, preferredTimescale: 600)
            } else {
                candidate = nil
            }
        } else if currentTime > 0 {
            candidate = CMTime(seconds: currentTime, preferredTimescale: 600)
        } else {
            candidate = nil
        }
        if let clamped = Self.clampedResumeTime(candidate, duration: 0) {
            pendingResumeTime = clamped
        }
        shouldResumePlayingAfterSwitch = isCurrentlyPlaying || (requestedPlayback == true)
    }

    /// 将待恢复时间钳制到目标媒体有效时长范围内，避免越界定位。
    static func clampedResumeTime(_ time: CMTime?, duration: Double) -> CMTime? {
        guard let time, time.isValid, !time.isIndefinite else { return nil }
        let seconds = CMTimeGetSeconds(time)
        guard seconds.isFinite, seconds > 0 else { return nil }
        if duration.isFinite, duration > 0 {
            let safeUpper = max(0, duration - 0.1)
            let clamped = min(seconds, safeUpper)
            guard clamped > 0 else { return nil }
            return CMTime(seconds: clamped, preferredTimescale: 600)
        }
        return time
    }

    static func activatePlaybackAudioSession() {
        let session = AVAudioSession.sharedInstance()
        try? session.setCategory(.playback, mode: .moviePlayback, options: [])
        try? session.setActive(true)
    }

    func prepare(_ source: MediaStreamSource, resumeAt: CMTime? = nil) {
        let targetResume = resumeAt ?? pendingResumeTime
        let resumePlaying = shouldResumePlayingAfterSwitch
        close(preservingResumeState: true)
        pendingResumeTime = targetResume
        shouldResumePlayingAfterSwitch = resumePlaying
        self.source = source
        isPreparing = true
        hasFailed = false
        let requestGeneration = UUID()
        generation = requestGeneration
        guard let assetURL = URL(
            string: "lanstash-media://stream/\(UUID().uuidString).\(source.fileExtension ?? "media")"
        ) else {
            fail(requestGeneration)
            return
        }
        let loader = MobileMediaResourceLoader(source: source, reader: reader) { [weak self] in
            Task { @MainActor in self?.fail(requestGeneration) }
        }
        self.loader = loader
        let asset = AVURLAsset(url: assetURL)
        asset.resourceLoader.setDelegate(
            loader,
            queue: DispatchQueue(label: "io.github.qwertyuiop1995.lanstash.mobile-media")
        )
        let item = AVPlayerItem(asset: asset)
        let player = AVPlayer(playerItem: item)
        player.defaultRate = playbackRate
        player.isMuted = isMuted
        self.player = player
        endObserver = NotificationCenter.default.addObserver(forName: .AVPlayerItemDidPlayToEndTime, object: item, queue: .main) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.generation == requestGeneration, !self.hasEnded, !self.hasFailed else { return }
                self.hasEnded = true
                self.isCurrentlyPlaying = false
                if self.duration > 0 {
                    self.currentTime = self.duration
                }
                self.onFinished?()
            }
        }
        statusObserver = item.observe(\.status) { [weak self] item, _ in
            guard item.status == .failed else { return }
            Task { @MainActor in self?.fail(requestGeneration) }
        }
        timeControlObserver = player.observe(\.timeControlStatus) { [weak self] observedPlayer, _ in
            let isPlayingNow = observedPlayer.timeControlStatus == .playing
                || observedPlayer.timeControlStatus == .waitingToPlayAtSpecifiedRate
                || observedPlayer.rate > 0
            Task { @MainActor in
                guard let self, self.generation == requestGeneration else { return }
                self.isCurrentlyPlaying = isPlayingNow
            }
        }
        timeObserver = player.addPeriodicTimeObserver(
            forInterval: CMTime(seconds: 0.25, preferredTimescale: 600),
            queue: .main
        ) { [weak self] time in
            let seconds = CMTimeGetSeconds(time)
            Task { @MainActor in
                guard let self, self.generation == requestGeneration else { return }
                if !self.isScrubbing, seconds.isFinite, seconds >= 0 {
                    self.currentTime = seconds
                }
                if let itemDuration = self.player?.currentItem?.duration,
                   itemDuration.isValid, !itemDuration.isIndefinite {
                    let total = CMTimeGetSeconds(itemDuration)
                    if total.isFinite, total > 0 {
                        self.duration = total
                    }
                }
            }
        }
        preparationTask = Task { [weak self] in
            do {
                let playable = try await asset.load(.isPlayable)
                let loadedDuration = try? await asset.load(.duration)
                try Task.checkCancellation()
                guard playable else { throw URLError(.cannotDecodeContentData) }
                guard let self, generation == requestGeneration else { return }
                if let loadedDuration, loadedDuration.isValid, !loadedDuration.isIndefinite {
                    let total = CMTimeGetSeconds(loadedDuration)
                    if total.isFinite, total > 0 {
                        duration = total
                    }
                }
                if let resumeTime = Self.clampedResumeTime(pendingResumeTime, duration: duration),
                   let currentPlayer = self.player {
                    await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
                        currentPlayer.seek(to: resumeTime, toleranceBefore: .zero, toleranceAfter: .zero) { _ in
                            continuation.resume()
                        }
                    }
                    try Task.checkCancellation()
                    guard generation == requestGeneration else { return }
                    currentTime = CMTimeGetSeconds(resumeTime)
                }
                pendingResumeTime = nil
                isPreparing = false
                let shouldPlay = shouldResumePlayingAfterSwitch ?? (requestedPlayback ?? false)
                shouldResumePlayingAfterSwitch = nil
                applyPlayback(shouldPlay)
            } catch is CancellationError {
            } catch {
                self?.fail(requestGeneration)
            }
        }
    }

    func retry() {
        guard let source else { return }
        prepare(source)
    }

    func suspend() {
        captureStateForSourceSwitch()
        player?.pause()
        isCurrentlyPlaying = false
        loader?.cancelAll()
        preparationTask?.cancel()
        preparationTask = nil
    }

    func resumeAfterSuspend() {
        guard let source else { return }
        prepare(source)
    }

    func close(preservingResumeState: Bool = false) {
        generation = UUID()
        if let endObserver { NotificationCenter.default.removeObserver(endObserver) }
        endObserver = nil
        statusObserver?.invalidate()
        statusObserver = nil
        timeControlObserver?.invalidate()
        timeControlObserver = nil
        if let timeObserver, let player {
            player.removeTimeObserver(timeObserver)
        }
        timeObserver = nil
        hasEnded = false
        isCurrentlyPlaying = false
        preparationTask?.cancel()
        preparationTask = nil
        player?.pause()
        player = nil
        loader?.cancelAll()
        loader = nil
        isPreparing = true
        hasFailed = false
        if !preservingResumeState {
            pendingResumeTime = nil
            shouldResumePlayingAfterSwitch = nil
            currentTime = 0
            duration = 0
        }
    }

    private func applyPlayback(_ shouldPlay: Bool) {
        guard !isPreparing, !hasFailed, let player else { return }
        player.defaultRate = playbackRate
        player.isMuted = isMuted
        if shouldPlay {
            if hasEnded {
                hasEnded = false
                player.seek(to: .zero)
                currentTime = 0
            }
            Self.activatePlaybackAudioSession()
            player.play()
            if player.timeControlStatus == .playing {
                player.rate = playbackRate
            }
            isCurrentlyPlaying = true
        } else {
            player.pause()
            isCurrentlyPlaying = false
        }
    }

    private func fail(_ requestGeneration: UUID) {
        guard generation == requestGeneration, !hasFailed else { return }
        isPreparing = false
        hasFailed = true
        isCurrentlyPlaying = false
        player?.pause()
        onFailure?()
    }
}

struct MobileMediaPlayer: View {
    let source: MediaStreamSource
    let title: String
    var isPlaying: Bool? = nil
    var showsControls: Bool = true
    var isAudioOnly: Bool = false
    var allowsFullscreenToggle: Bool = true
    var qualityOptions: [SynologyPhotoVideoQualityOption] = []
    var selectedQualityID: String? = nil
    var bottomChromeInset: CGFloat = 0
    var onSelectQuality: ((SynologyPhotoVideoQualityOption) -> Void)? = nil
    var onControlsVisibilityChanged: ((Bool) -> Void)? = nil
    var onFinished: (() -> Void)? = nil
    var onFailure: (() -> Void)? = nil

    @Environment(\.scenePhase) private var scenePhase
    @State private var model = MobileMediaPlaybackModel()
    @State private var wasSuspended = false
    @State private var areControlsVisible = true
    @State private var autoHideTask: Task<Void, Never>?
    @State private var isScrubbing = false
    @State private var scrubbingTime: Double = 0
    @State private var showSpeedPopover = false
    @State private var showQualityPopover = false

    private var activeQuality: SynologyPhotoVideoQualityOption? {
        MobileMediaQualityLabel.resolvedSelection(from: qualityOptions, selectedID: selectedQualityID)
    }

    private var displayedTime: Double {
        isScrubbing ? scrubbingTime : model.currentTime
    }

    var body: some View {
        GeometryReader { proxy in
            let isLandscape = proxy.size.width > proxy.size.height
            ZStack {
                if showsControls {
                    Color.black.ignoresSafeArea()
                }

                if let player = model.player, !model.hasFailed {
                    MobileBorderlessPlayerView(player: player)
                        .opacity(showsControls ? 1 : (model.isPreparing ? 0 : 1))
                        .animation(showsControls ? nil : .easeOut(duration: 0.18), value: model.isPreparing)
                }

                if showsControls, isAudioOnly, !model.isPreparing, !model.hasFailed {
                    Image(systemName: "waveform")
                        .font(.system(size: 44, weight: .light))
                        .foregroundStyle(.white.opacity(0.65))
                        .frame(width: 112, height: 112)
                        .background(Color.white.opacity(0.08), in: Circle())
                        .overlay(Circle().strokeBorder(Color.white.opacity(0.14), lineWidth: 1))
                        .allowsHitTesting(false)
                }

                if showsControls, !model.hasFailed {
                    Color.clear
                        .contentShape(Rectangle())
                        .onTapGesture {
                            toggleControlsVisibility()
                        }
                }

                if showsControls, model.isPreparing, !model.hasFailed {
                    ProgressView(L10n.string("ios.media.loading"))
                        .tint(.white)
                        .foregroundStyle(.white)
                        .padding(.horizontal, 18)
                        .padding(.vertical, 12)
                        .background(Color.black.opacity(0.55), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
                        .accessibilityElement(children: .combine)
                }

                if showsControls, areControlsVisible, !model.isPreparing, !model.hasFailed {
                    centerControlsCluster
                        .offset(y: bottomChromeInset > 0 ? -bottomChromeInset * 0.25 : 0)
                        .transition(.opacity)

                    VStack(spacing: 0) {
                        Spacer()
                        bottomControlBar(isLandscape: isLandscape)
                            .padding(.bottom, bottomChromeInset)
                    }
                    .transition(.opacity)
                }

                if showsControls, model.hasFailed {
                    ContentUnavailableView {
                        Label(
                            L10n.string("ios.media.failed.title"),
                            systemImage: "play.slash"
                        )
                    } description: {
                        Text(L10n.string("ios.media.failed.message"))
                    } actions: {
                        Button(L10n.string("ios.media.retry")) { model.retry() }
                            .buttonStyle(.borderedProminent)
                            .frame(minWidth: 44, minHeight: 44)
                    }
                    .foregroundStyle(.white)
                }
            }
            .frame(width: proxy.size.width, height: proxy.size.height)
            .animation(.easeInOut(duration: 0.2), value: areControlsVisible)
        }
        .accessibilityLabel(L10n.string("ios.media.accessibility.player", title))
        .task(id: source.request.url) {
            model.configurePlayback(isPlaying: isPlaying, onFinished: onFinished, onFailure: onFailure)
            model.prepare(source)
            if showsControls {
                areControlsVisible = true
                onControlsVisibilityChanged?(true)
                scheduleAutoHideControls()
            }
        }
        .onChange(of: isPlaying) { _, value in model.setPlaying(value) }
        .onChange(of: model.isCurrentlyPlaying) { _, playing in
            if playing {
                scheduleAutoHideControls()
            } else {
                cancelAutoHideControls()
            }
        }
        .onChange(of: model.isPreparing) { _, preparing in
            if !preparing {
                scheduleAutoHideControls()
            }
        }
        .onChange(of: showSpeedPopover) { _, open in
            if open { cancelAutoHideControls() } else { scheduleAutoHideControls() }
        }
        .onChange(of: showQualityPopover) { _, open in
            if open { cancelAutoHideControls() } else { scheduleAutoHideControls() }
        }
        .onDisappear {
            cancelAutoHideControls()
            model.close()
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .active where wasSuspended:
                wasSuspended = false
                model.resumeAfterSuspend()
            case .inactive, .background:
                wasSuspended = true
                model.suspend()
            default:
                break
            }
        }
    }

    // MARK: - 中央播放与快进退控制区

    private var centerControlsCluster: some View {
        HStack(spacing: 34) {
            Button {
                model.seekBy(deltaSeconds: -10)
                scheduleAutoHideControls()
            } label: {
                Image(systemName: "gobackward.10")
                    .font(.system(size: 22, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 48, height: 48)
                    .background(Color.black.opacity(0.45), in: Circle())
                    .overlay(Circle().strokeBorder(Color.white.opacity(0.18), lineWidth: 1))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.media.control.skip-backward"))

            Button {
                model.togglePlayPause()
                scheduleAutoHideControls()
            } label: {
                Image(systemName: model.isCurrentlyPlaying ? "pause.fill" : "play.fill")
                    .font(.system(size: 28, weight: .bold))
                    .foregroundStyle(.white)
                    .offset(x: model.isCurrentlyPlaying ? 0 : 2)
                    .frame(width: 64, height: 64)
                    .background(.ultraThinMaterial, in: Circle())
                    .background(Color.black.opacity(0.38), in: Circle())
                    .overlay(Circle().strokeBorder(Color.white.opacity(0.28), lineWidth: 1))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string(model.isCurrentlyPlaying ? "ios.media.control.pause" : "ios.media.control.play"))

            Button {
                model.seekBy(deltaSeconds: 10)
                scheduleAutoHideControls()
            } label: {
                Image(systemName: "goforward.10")
                    .font(.system(size: 22, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 48, height: 48)
                    .background(Color.black.opacity(0.45), in: Circle())
                    .overlay(Circle().strokeBorder(Color.white.opacity(0.18), lineWidth: 1))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.media.control.skip-forward"))
        }
    }

    // MARK: - 底部毛玻璃渐变控制条

    @ViewBuilder
    private func bottomControlBar(isLandscape: Bool) -> some View {
        let content = VStack(spacing: 10) {
            progressBarRow
            compactControlsRow(isLandscape: isLandscape)
        }

        if bottomChromeInset > 0 {
            content
                .padding(.horizontal, 14)
                .padding(.vertical, 10)
                .background(
                    ZStack {
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .fill(.ultraThinMaterial)
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .fill(
                                LinearGradient(
                                    colors: [
                                        Color(red: 0.09, green: 0.10, blue: 0.13).opacity(0.72),
                                        Color.black.opacity(0.84)
                                    ],
                                    startPoint: .top,
                                    endPoint: .bottom
                                )
                            )
                    }
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 16, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.16), lineWidth: 1)
                )
                .padding(.horizontal, 12)
                .padding(.bottom, 6)
        } else {
            content
                .padding(.horizontal, 16)
                .padding(.top, 18)
                .padding(.bottom, 10)
                .background(
                    LinearGradient(
                        colors: [.clear, Color.black.opacity(0.58), Color.black.opacity(0.84)],
                        startPoint: .top,
                        endPoint: .bottom
                    )
                    .ignoresSafeArea(edges: .bottom)
                )
        }
    }

    private var progressBarRow: some View {
        HStack(spacing: 10) {
            Text(MobileMediaTimeFormatter.string(seconds: displayedTime))
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.white.opacity(0.92))
                .frame(minWidth: 38, alignment: .leading)

            MobileMediaScrubber(
                currentTime: displayedTime,
                duration: model.duration,
                isScrubbing: isScrubbing,
                onScrubChanged: { target in
                    if !isScrubbing {
                        isScrubbing = true
                        model.setScrubbing(true)
                        cancelAutoHideControls()
                    }
                    scrubbingTime = target
                },
                onScrubEnded: { target in
                    scrubbingTime = target
                    isScrubbing = false
                    model.setScrubbing(false)
                    model.seek(to: target)
                    scheduleAutoHideControls()
                }
            )
            .accessibilityLabel(L10n.string("ios.media.control.progress"))

            Text(MobileMediaTimeFormatter.string(seconds: model.duration))
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.white.opacity(0.75))
                .frame(minWidth: 38, alignment: .trailing)
        }
    }

    private func compactControlsRow(isLandscape: Bool) -> some View {
        HStack(spacing: 8) {
            Button {
                model.togglePlayPause()
                scheduleAutoHideControls()
            } label: {
                Image(systemName: model.isCurrentlyPlaying ? "pause.fill" : "play.fill")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 36, height: 36)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string(model.isCurrentlyPlaying ? "ios.media.control.pause" : "ios.media.control.play"))

            Spacer(minLength: 4)

            // 倍速胶囊按钮
            let speedText = MobileMediaPlaybackSpeed.label(for: model.playbackRate)
            Button {
                showSpeedPopover = true
            } label: {
                Text(speedText)
                    .font(.caption.weight(.semibold).monospacedDigit())
                    .foregroundStyle(.white)
                    .padding(.horizontal, 10)
                    .frame(minHeight: 30)
                    .background(Color.white.opacity(0.16), in: Capsule())
                    .overlay(Capsule().strokeBorder(Color.white.opacity(0.22), lineWidth: 0.75))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.media.control.speed.accessibility", speedText))
            .lsPopover(isPresented: $showSpeedPopover, arrowEdge: .bottom) {
                ForEach(MobileMediaPlaybackSpeed.presets, id: \.self) { rate in
                    LSMenuRow(
                        title: MobileMediaPlaybackSpeed.label(for: rate),
                        systemImage: "gauge.with.needle",
                        isSelected: abs(model.playbackRate - rate) < 0.01
                    ) {
                        model.setPlaybackRate(rate)
                        showSpeedPopover = false
                    }
                }
            }

            // 清晰度胶囊按钮（仅在存在多个可选版本时显示）
            if qualityOptions.count > 1, let activeQuality {
                let qualityTitle = MobileMediaQualityLabel.title(for: activeQuality.qualityKey)
                Button {
                    showQualityPopover = true
                } label: {
                    Text(qualityTitle)
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(.white)
                        .lineLimit(1)
                        .padding(.horizontal, 10)
                        .frame(minHeight: 30)
                        .background(Color.white.opacity(0.16), in: Capsule())
                        .overlay(Capsule().strokeBorder(Color.white.opacity(0.22), lineWidth: 0.75))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.media.control.quality.accessibility", qualityTitle))
                .lsPopover(isPresented: $showQualityPopover, arrowEdge: .bottom) {
                    ForEach(qualityOptions) { option in
                        LSMenuRow(
                            title: MobileMediaQualityLabel.title(for: option.qualityKey),
                            systemImage: option.qualityKey == "original" ? "sparkles.tv" : "slider.horizontal.3",
                            isSelected: option.id == activeQuality.id
                        ) {
                            showQualityPopover = false
                            if option.id != activeQuality.id {
                                model.captureStateForSourceSwitch()
                                onSelectQuality?(option)
                            }
                        }
                    }
                }
            }

            Button {
                model.toggleMute()
                scheduleAutoHideControls()
            } label: {
                Image(systemName: model.isMuted ? "speaker.slash.fill" : "speaker.wave.2.fill")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 36, height: 36)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string(model.isMuted ? "ios.media.control.unmute" : "ios.media.control.mute"))

            if allowsFullscreenToggle {
                Button {
                    MobileOrientationController.shared.toggleLandscape()
                    scheduleAutoHideControls()
                } label: {
                    Image(systemName: isLandscape ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 36, height: 36)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string(isLandscape ? "ios.media.control.fullscreen-exit" : "ios.media.control.fullscreen-enter"))
            }
        }
    }

    // MARK: - 控制条显隐与自动渐隐

    private func toggleControlsVisibility() {
        let next = !areControlsVisible
        withAnimation(.easeInOut(duration: 0.2)) {
            areControlsVisible = next
        }
        onControlsVisibilityChanged?(next)
        if next {
            scheduleAutoHideControls()
        } else {
            cancelAutoHideControls()
        }
    }

    private func scheduleAutoHideControls() {
        cancelAutoHideControls()
        guard showsControls,
              areControlsVisible,
              model.isCurrentlyPlaying,
              !model.isPreparing,
              !model.hasFailed,
              !isScrubbing,
              !showSpeedPopover,
              !showQualityPopover else { return }
        autoHideTask = Task {
            do {
                try await Task.sleep(for: .milliseconds(3_500))
            } catch {
                return
            }
            guard !Task.isCancelled else { return }
            withAnimation(.easeInOut(duration: 0.22)) {
                areControlsVisible = false
            }
            onControlsVisibilityChanged?(false)
        }
    }

    private func cancelAutoHideControls() {
        autoHideTask?.cancel()
        autoHideTask = nil
    }
}

/// 3pt 细线可拖拽播放进度条，拖拽手势优先于翻页容器以避免误切页。
private struct MobileMediaScrubber: View {
    let currentTime: Double
    let duration: Double
    let isScrubbing: Bool
    let onScrubChanged: (Double) -> Void
    let onScrubEnded: (Double) -> Void

    private var progress: Double {
        guard duration.isFinite, duration > 0 else { return 0 }
        return min(max(currentTime / duration, 0), 1)
    }

    var body: some View {
        GeometryReader { proxy in
            let width = max(proxy.size.width, 1)
            let thumbSize: CGFloat = isScrubbing ? 14 : 10
            let filledWidth = width * progress
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(Color.white.opacity(0.28))
                    .frame(height: 3)
                Capsule()
                    .fill(Color.white)
                    .frame(width: max(0, min(width, filledWidth)), height: 3)
                Circle()
                    .fill(Color.white)
                    .frame(width: thumbSize, height: thumbSize)
                    .shadow(color: Color.black.opacity(0.45), radius: 2, y: 1)
                    .offset(x: max(0, min(width - thumbSize, filledWidth - thumbSize / 2)))
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .contentShape(Rectangle())
            .highPriorityGesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        guard duration.isFinite, duration > 0 else { return }
                        let fraction = min(max(value.location.x / width, 0), 1)
                        onScrubChanged(fraction * duration)
                    }
                    .onEnded { value in
                        guard duration.isFinite, duration > 0 else { return }
                        let fraction = min(max(value.location.x / width, 0), 1)
                        onScrubEnded(fraction * duration)
                    }
            )
        }
        .frame(height: 28)
    }
}

/// 原生无控制条 AVPlayerLayer 视图，同时供视频自定义控制层与实况照片无缝播放复用。
private struct MobileBorderlessPlayerView: UIViewRepresentable {
    let player: AVPlayer

    func makeUIView(context: Context) -> PlayerLayerView {
        let view = PlayerLayerView()
        view.backgroundColor = .clear
        view.playerLayer.videoGravity = .resizeAspect
        view.playerLayer.player = player
        return view
    }

    func updateUIView(_ uiView: PlayerLayerView, context: Context) {
        if uiView.playerLayer.player !== player {
            uiView.playerLayer.player = player
        }
    }

    final class PlayerLayerView: UIView {
        override static var layerClass: AnyClass { AVPlayerLayer.self }
        var playerLayer: AVPlayerLayer { layer as! AVPlayerLayer }
    }
}
