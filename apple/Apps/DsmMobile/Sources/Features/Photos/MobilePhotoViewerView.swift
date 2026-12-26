import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

/// 全屏媒体查看器：支持左右滑动切换、双指缩放、Live Photo 动态播放、视频流播放、幻灯片与详情编辑。
struct MobilePhotoViewerView: View {
    let store: MobilePhotosStore
    let photos: [SynologyPhoto]
    let initialPhotoID: SynologyPhotoID
    let onDismiss: () -> Void
    let onRequestAddToAlbum: (SynologyPhoto) -> Void

    @State private var currentID: SynologyPhotoID
    @State private var showsChrome = true
    @State private var isSlideshowActive = false
    @State private var slideshowTask: Task<Void, Never>?
    @State private var autoHideChromeTask: Task<Void, Never>?
    @State private var isPlayingMotion = false
    @State private var isLoadingMotion = false
    @State private var activeVideoSource: MediaStreamSource?
    @State private var videoQualities: [SynologyPhotoVideoQualityOption] = []
    @State private var selectedVideoQualityID: String?
    @State private var isLoadingMedia = false
    @State private var detailedPhoto: SynologyPhoto?
    @State private var rotationRevision = 0
    @State private var showDetailsEditor = false
    @State private var showDeleteConfirm = false
    @State private var shareFileURL: URL?
    @State private var isExportingShare = false

    @Environment(\.lsPalette) private var palette

    init(
        store: MobilePhotosStore,
        photos: [SynologyPhoto],
        initialPhotoID: SynologyPhotoID,
        onDismiss: @escaping () -> Void,
        onRequestAddToAlbum: @escaping (SynologyPhoto) -> Void
    ) {
        self.store = store
        self.photos = photos
        self.initialPhotoID = initialPhotoID
        self.onDismiss = onDismiss
        self.onRequestAddToAlbum = onRequestAddToAlbum
        _currentID = State(initialValue: initialPhotoID)
    }

    private var currentPhoto: SynologyPhoto? {
        if let detailed = detailedPhoto, detailed.id == currentID {
            return detailed
        }
        return photos.first(where: { $0.id == currentID })
    }

    private var currentIndex: Int? {
        photos.firstIndex(where: { $0.id == currentID })
    }

    var body: some View {
        GeometryReader { proxy in
            let isLandscape = proxy.size.width > proxy.size.height
            let isCurrentVideo = currentPhoto.map { MobilePhotoBadge.isVideoMediaType($0.mediaType) } ?? false
            let showsBottomActionBar = showsChrome && !(isCurrentVideo && isLandscape)

            ZStack {
                Color.black.ignoresSafeArea()

                if photos.isEmpty {
                    LSEmptyState(
                        systemImage: "photo",
                        title: L10n.string("ios.photos.empty.title")
                    )
                } else {
                    TabView(selection: $currentID) {
                        ForEach(photos) { photo in
                            let resolvedPhoto = (detailedPhoto?.id == photo.id ? detailedPhoto : nil) ?? photo
                            MobilePhotoViewerPage(
                                store: store,
                                photo: resolvedPhoto,
                                isCurrent: photo.id == currentID,
                                reloadToken: photo.id == currentID ? rotationRevision : 0,
                                videoSource: photo.id == currentID ? activeVideoSource : nil,
                                qualityOptions: photo.id == currentID ? videoQualities : [],
                                selectedQualityID: photo.id == currentID ? selectedVideoQualityID : nil,
                                bottomChromeInset: showsBottomActionBar ? 78 : 0,
                                isPlayingMotion: photo.id == currentID && isPlayingMotion,
                                isSlideshowActive: isSlideshowActive,
                                onToggleChrome: {
                                    withAnimation(.easeInOut(duration: 0.2)) {
                                        showsChrome.toggle()
                                    }
                                },
                                onControlsVisibilityChanged: { visible in
                                    withAnimation(.easeInOut(duration: 0.2)) {
                                        showsChrome = visible
                                    }
                                },
                                onSelectQuality: { option in
                                    selectedVideoQualityID = option.id
                                    activeVideoSource = option.source
                                },
                                onVideoFinished: {
                                    if isPlayingMotion {
                                        stopMotionPlayback()
                                    } else if isSlideshowActive {
                                        advanceSlideshow()
                                    }
                                },
                                onVideoFailed: {
                                    if isPlayingMotion {
                                        stopMotionPlayback()
                                        store.context.toasts.show(L10n.string("ios.photos.viewer.live-failed"), kind: .error)
                                    }
                                    if isSlideshowActive {
                                        stopSlideshow()
                                    }
                                }
                            )
                            .tag(photo.id)
                        }
                    }
                    .tabViewStyle(.page(indexDisplayMode: .never))
                }

                VStack(spacing: 0) {
                    if showsChrome {
                        topBar
                            .transition(.opacity)
                    }
                    Spacer()
                    if let photo = currentPhoto, photo.canPlayMotion, (showsChrome || isPlayingMotion) {
                        livePhotoPill(for: photo)
                            .padding(.bottom, showsBottomActionBar ? 12 : 28)
                            .transition(.opacity)
                    }
                    if showsBottomActionBar {
                        bottomBar
                            .transition(.opacity)
                    }
                }
                .animation(.easeInOut(duration: 0.2), value: showsChrome)
                .animation(.easeInOut(duration: 0.2), value: showsBottomActionBar)
                .animation(.easeInOut(duration: 0.2), value: isPlayingMotion)
            }
            .frame(width: proxy.size.width, height: proxy.size.height)
        }
        .statusBarHidden(!showsChrome)
        .onChange(of: currentID, initial: true) { _, _ in
            handlePhotoChanged()
            scheduleAutoHideChromeIfNeeded()
        }
        .onChange(of: showsChrome) { _, _ in
            scheduleAutoHideChromeIfNeeded()
        }
        .onChange(of: showDetailsEditor) { _, _ in
            scheduleAutoHideChromeIfNeeded()
        }
        .onChange(of: showDeleteConfirm) { _, _ in
            scheduleAutoHideChromeIfNeeded()
        }
        .onDisappear {
            stopSlideshow()
            autoHideChromeTask?.cancel()
            autoHideChromeTask = nil
            cleanupShareFile()
            MobileOrientationController.shared.resetToDefault()
        }
        .fullScreenCover(isPresented: $showDetailsEditor) {
            if let photo = currentPhoto {
                MobilePhotoDetailEditorView(
                    store: store,
                    photo: photo,
                    onUpdated: { updated in
                        detailedPhoto = updated
                        rotationRevision &+= 1
                    },
                    onClose: {
                        showDetailsEditor = false
                    }
                )
            }
        }
        .fullScreenCover(item: Binding(
            get: { shareFileURL.map(MobileShareFileItem.init(url:)) },
            set: { item in
                if item == nil { cleanupShareFile() }
            }
        )) { item in
            MobilePhotoActivityView(url: item.url) {
                cleanupShareFile()
            }
            .ignoresSafeArea()
        }
        .lsDialog(isPresented: $showDeleteConfirm) {
            deleteConfirmDialog
        }
    }

    private var topBar: some View {
        HStack(spacing: 12) {
            Button {
                stopSlideshow()
                MobileOrientationController.shared.resetToDefault()
                onDismiss()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 40, height: 40)
                    .background(Color.black.opacity(0.45), in: Circle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.photos.viewer.close"))

            if let photo = currentPhoto {
                VStack(alignment: .leading, spacing: 2) {
                    Text(formattedDateTime(photo.takenAt))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.white)
                        .lineLimit(1)
                    if let index = currentIndex {
                        Text(L10n.string("ios.photos.viewer.index", index + 1, photos.count))
                            .font(.caption)
                            .foregroundStyle(.white.opacity(0.75))
                    }
                }
            }

            Spacer()

            if let photo = currentPhoto, store.canRotate, photo.supportsRotation {
                Button {
                    Task {
                        if let updated = await store.rotatePhoto(photo) {
                            detailedPhoto = updated
                            rotationRevision &+= 1
                        }
                    }
                } label: {
                    Image(systemName: "rotate.left")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(.white)
                        .frame(width: 40, height: 40)
                        .background(Color.black.opacity(0.45), in: Circle())
                }
                .buttonStyle(.plain)
                .disabled(store.isMutating)
                .accessibilityLabel(L10n.string("ios.photos.viewer.rotate"))
            }

            if photos.count > 1 {
                Button {
                    if isSlideshowActive {
                        stopSlideshow()
                    } else {
                        startSlideshow()
                    }
                } label: {
                    Image(systemName: isSlideshowActive ? "pause.fill" : "play.rectangle")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(isSlideshowActive ? palette.accent : .white)
                        .frame(width: 40, height: 40)
                        .background(Color.black.opacity(0.45), in: Circle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string(isSlideshowActive ? "ios.photos.viewer.slideshow.stop" : "ios.photos.viewer.slideshow.start"))
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, 10)
        .padding(.bottom, 14)
        .background(
            LinearGradient(
                colors: [Color.black.opacity(0.68), .clear],
                startPoint: .top,
                endPoint: .bottom
            )
            .ignoresSafeArea(edges: .top)
        )
    }

    private func livePhotoPill(for photo: SynologyPhoto) -> some View {
        Button {
            if isPlayingMotion {
                stopMotionPlayback()
            } else {
                startMotionPlayback(for: photo)
            }
        } label: {
            HStack(spacing: 8) {
                if isLoadingMotion {
                    ProgressView()
                        .controlSize(.mini)
                        .tint(.white)
                } else {
                    Image(systemName: isPlayingMotion ? "stop.fill" : "livephoto")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(.white)
                }
                Text(L10n.string(isPlayingMotion ? "ios.photos.viewer.stop-live" : "ios.photos.viewer.play-live-short"))
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.white)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 9)
            .background(Color(red: 0.12, green: 0.14, blue: 0.17).opacity(0.86), in: Capsule())
            .overlay(Capsule().strokeBorder(Color.white.opacity(0.35), lineWidth: 1))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(L10n.string(isPlayingMotion ? "ios.photos.viewer.stop-live" : "ios.photos.viewer.play-live-short"))
    }

    private var bottomBar: some View {
        HStack(spacing: 0) {
            if let photo = currentPhoto {
                viewerActionButton(
                    icon: "square.and.arrow.down",
                    title: L10n.string("ios.photos.action.save")
                ) {
                    Task { await store.saveToSystemPhotoLibrary([photo]) }
                }

                viewerActionButton(
                    icon: isExportingShare ? "hourglass" : "square.and.arrow.up",
                    title: L10n.string("ios.photos.action.share")
                ) {
                    guard !isExportingShare else { return }
                    Task {
                        isExportingShare = true
                        defer { isExportingShare = false }
                        if let url = await store.exportOriginalForSharing(photo) {
                            shareFileURL = url
                        }
                    }
                }

                if store.canManageAlbums {
                    viewerActionButton(
                        icon: "rectangle.stack.badge.plus",
                        title: L10n.string("ios.photos.action.add-to-album")
                    ) {
                        onRequestAddToAlbum(photo)
                    }
                }

                viewerActionButton(
                    icon: "info.circle",
                    title: L10n.string("ios.photos.viewer.info")
                ) {
                    showDetailsEditor = true
                }

                viewerActionButton(
                    icon: "trash",
                    title: L10n.string("ios.photos.action.delete"),
                    tint: palette.danger
                ) {
                    showDeleteConfirm = true
                }
            }
        }
        .padding(.horizontal, 12)
        .padding(.top, 14)
        .padding(.bottom, 10)
        .background(
            LinearGradient(
                colors: [.clear, Color.black.opacity(0.72)],
                startPoint: .top,
                endPoint: .bottom
            )
            .ignoresSafeArea(edges: .bottom)
        )
    }

    private func viewerActionButton(
        icon: String,
        title: String,
        tint: Color = .white,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            VStack(spacing: 4) {
                Image(systemName: icon)
                    .font(.system(size: 19, weight: .medium))
                Text(title)
                    .font(.caption2)
                    .lineLimit(1)
            }
            .foregroundStyle(tint)
            .frame(maxWidth: .infinity, minHeight: 48)
        }
        .buttonStyle(.plain)
    }

    private var deleteConfirmDialog: some View {
        LSDialogCard(
            systemImage: "trash",
            tint: palette.danger,
            title: L10n.string("ios.photos.delete.confirm.title"),
            message: L10n.string("ios.photos.delete.confirm.single-message")
        ) {
            Button(role: .destructive) {
                showDeleteConfirm = false
                guard let photo = currentPhoto else { return }
                let nextCandidate = nextPhotoAfterDeleting(photo.id)
                Task {
                    let removed = await store.deletePhotos([photo])
                    if removed {
                        if let nextCandidate {
                            currentID = nextCandidate
                        } else {
                            onDismiss()
                        }
                    }
                }
            } label: {
                Text(L10n.string("ios.photos.action.delete"))
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                showDeleteConfirm = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    // MARK: - 媒体与幻灯片调度

    private func handlePhotoChanged() {
        stopMotionPlayback()
        activeVideoSource = nil
        videoQualities = []
        selectedVideoQualityID = nil
        detailedPhoto = nil
        showsChrome = true
        guard let photo = photos.first(where: { $0.id == currentID }) else { return }
        let targetID = photo.id
        Task {
            if let loaded = try? await store.fetchDetails(for: photo), currentID == targetID {
                detailedPhoto = loaded
            }
        }
        if MobilePhotoBadge.isVideoMediaType(photo.mediaType) {
            isLoadingMedia = true
            Task {
                defer { if currentID == targetID { isLoadingMedia = false } }
                if let options = try? await store.videoQualities(for: photo),
                   !options.isEmpty,
                   currentID == targetID {
                    videoQualities = options
                    if let initial = options.first {
                        selectedVideoQualityID = initial.id
                        activeVideoSource = initial.source
                    }
                } else if let source = try? await store.videoSource(for: photo), currentID == targetID {
                    let fallbackOption = SynologyPhotoVideoQualityOption(qualityKey: "original", source: source)
                    videoQualities = [fallbackOption]
                    selectedVideoQualityID = fallbackOption.id
                    activeVideoSource = source
                }
            }
        }
        if isSlideshowActive {
            scheduleNextSlide(for: photo)
        }
    }

    private func startMotionPlayback(for photo: SynologyPhoto) {
        let targetID = photo.id
        isPlayingMotion = true
        isLoadingMotion = true
        Task {
            defer { if currentID == targetID { isLoadingMotion = false } }
            do {
                let source = try await store.videoSource(for: photo)
                guard currentID == targetID, isPlayingMotion else { return }
                activeVideoSource = source
            } catch {
                guard currentID == targetID else { return }
                stopMotionPlayback()
                store.context.toasts.show(L10n.string("ios.photos.viewer.live-failed"), kind: .error)
            }
        }
    }

    private func stopMotionPlayback() {
        isPlayingMotion = false
        isLoadingMotion = false
        if let mediaType = currentPhoto?.mediaType, !MobilePhotoBadge.isVideoMediaType(mediaType) {
            activeVideoSource = nil
        }
    }

    private func scheduleAutoHideChromeIfNeeded() {
        autoHideChromeTask?.cancel()
        autoHideChromeTask = nil
    }

    private func startSlideshow() {
        guard photos.count > 1 else { return }
        isSlideshowActive = true
        if let photo = currentPhoto {
            scheduleNextSlide(for: photo)
        }
    }

    private func stopSlideshow() {
        isSlideshowActive = false
        slideshowTask?.cancel()
        slideshowTask = nil
    }

    private func scheduleNextSlide(for photo: SynologyPhoto) {
        slideshowTask?.cancel()
        guard isSlideshowActive else { return }
        if photo.mediaType == "video" {
            // 视频由播放器播完回调触发下一张。
            return
        }
        slideshowTask = Task {
            do {
                try await Task.sleep(for: .milliseconds(3_500))
            } catch {
                return
            }
            guard !Task.isCancelled, isSlideshowActive else { return }
            advanceSlideshow()
        }
    }

    private func advanceSlideshow() {
        guard let index = currentIndex, !photos.isEmpty else {
            stopSlideshow()
            return
        }
        let nextIndex = (index + 1) % photos.count
        withAnimation(.easeInOut(duration: 0.3)) {
            currentID = photos[nextIndex].id
        }
    }

    private func nextPhotoAfterDeleting(_ id: SynologyPhotoID) -> SynologyPhotoID? {
        guard let idx = photos.firstIndex(where: { $0.id == id }) else { return nil }
        if idx + 1 < photos.count { return photos[idx + 1].id }
        if idx > 0 { return photos[idx - 1].id }
        return nil
    }

    private func cleanupShareFile() {
        if let url = shareFileURL {
            try? FileManager.default.removeItem(at: url)
        }
        shareFileURL = nil
    }

    private func formattedDateTime(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter.string(from: date)
    }
}

// MARK: - 单页内容（图片缩放 / 视频播放 / 实况动态）

private struct MobilePhotoViewerPage: View {
    let store: MobilePhotosStore
    let photo: SynologyPhoto
    let isCurrent: Bool
    let reloadToken: Int
    let videoSource: MediaStreamSource?
    let qualityOptions: [SynologyPhotoVideoQualityOption]
    let selectedQualityID: String?
    let bottomChromeInset: CGFloat
    let isPlayingMotion: Bool
    let isSlideshowActive: Bool
    let onToggleChrome: () -> Void
    let onControlsVisibilityChanged: (Bool) -> Void
    let onSelectQuality: (SynologyPhotoVideoQualityOption) -> Void
    let onVideoFinished: () -> Void
    let onVideoFailed: () -> Void

    @State private var image: UIImage?
    @State private var isLoadingImage = true
    @State private var scale: CGFloat = 1
    @State private var lastScale: CGFloat = 1
    @State private var offset: CGSize = .zero
    @State private var lastOffset: CGSize = .zero

    var body: some View {
        let isVideo = MobilePhotoBadge.isVideoMediaType(photo.mediaType)
        ZStack {
            if isVideo, let videoSource, isCurrent {
                MobileMediaPlayer(
                    source: videoSource,
                    title: photo.filename,
                    isPlaying: isCurrent,
                    showsControls: true,
                    qualityOptions: qualityOptions,
                    selectedQualityID: selectedQualityID,
                    bottomChromeInset: bottomChromeInset,
                    onSelectQuality: onSelectQuality,
                    onControlsVisibilityChanged: onControlsVisibilityChanged,
                    onFinished: onVideoFinished,
                    onFailure: onVideoFailed
                )
            } else if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFit()
                    .scaleEffect(scale)
                    .offset(offset)
                    .gesture(magnificationGesture)
                    .gesture(scale > 1.02 ? dragGesture : nil)
                    .onTapGesture(count: 2) {
                        withAnimation(.spring(response: 0.28, dampingFraction: 0.85)) {
                            if scale > 1.05 {
                                resetZoom()
                            } else {
                                scale = 2.5
                                lastScale = 2.5
                            }
                        }
                    }
                    .onTapGesture(count: 1, perform: onToggleChrome)
                // 实况照片在静态图上方无缝叠加无控制条视频层，加载期间保持静态画面不黑屏。
                if !isVideo, isPlayingMotion, let videoSource, isCurrent {
                    MobileMediaPlayer(
                        source: videoSource,
                        title: photo.filename,
                        isPlaying: true,
                        showsControls: false,
                        onFinished: onVideoFinished,
                        onFailure: onVideoFailed
                    )
                    .allowsHitTesting(false)
                }
            } else if isLoadingImage {
                ProgressView()
                    .tint(.white)
            } else {
                VStack(spacing: 12) {
                    Image(systemName: "photo")
                        .font(.largeTitle)
                        .foregroundStyle(.white.opacity(0.6))
                    Text(L10n.string("ios.photos.viewer.load-failed"))
                        .font(.subheadline)
                        .foregroundStyle(.white.opacity(0.75))
                }
                .onTapGesture(perform: onToggleChrome)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .task(id: "\(store.context.connectionRevision)-preview-\(photo.id.unitID)-\(photo.thumbnail?.revision ?? "")-\(photo.orientation ?? 0)-\(reloadToken)") {
            isLoadingImage = true
            if let thumb = await store.thumbnailImage(for: photo) {
                image = thumb
            }
            if let preview = await store.previewImage(for: photo) {
                image = preview
            }
            isLoadingImage = false
        }
        .onChange(of: isCurrent) { _, active in
            if !active { resetZoom() }
        }
    }

    private var magnificationGesture: some Gesture {
        MagnificationGesture()
            .onChanged { value in
                let next = min(max(lastScale * value, 1), 4)
                scale = next
                if next <= 1.01 { offset = .zero; lastOffset = .zero }
            }
            .onEnded { _ in
                lastScale = scale
                if scale <= 1.02 {
                    withAnimation(.easeOut(duration: 0.2)) { resetZoom() }
                }
            }
    }

    private var dragGesture: some Gesture {
        DragGesture()
            .onChanged { value in
                offset = CGSize(
                    width: lastOffset.width + value.translation.width,
                    height: lastOffset.height + value.translation.height
                )
            }
            .onEnded { _ in
                lastOffset = offset
            }
    }

    private func resetZoom() {
        scale = 1
        lastScale = 1
        offset = .zero
        lastOffset = .zero
    }
}

// MARK: - 详细信息与编辑全屏子页面

private struct MobilePhotoDetailEditorView: View {
    let store: MobilePhotosStore
    let photo: SynologyPhoto
    let onUpdated: (SynologyPhoto) -> Void
    let onClose: () -> Void

    @State private var current: SynologyPhoto
    @State private var descriptionText: String
    @State private var rating: Int
    @State private var takenDate: Date
    @State private var newTagText = ""
    @State private var isEditingDate = false

    @Environment(\.lsPalette) private var palette

    init(
        store: MobilePhotosStore,
        photo: SynologyPhoto,
        onUpdated: @escaping (SynologyPhoto) -> Void,
        onClose: @escaping () -> Void
    ) {
        self.store = store
        self.photo = photo
        self.onUpdated = onUpdated
        self.onClose = onClose
        _current = State(initialValue: photo)
        _descriptionText = State(initialValue: photo.description ?? "")
        _rating = State(initialValue: photo.rating ?? 0)
        _takenDate = State(initialValue: photo.takenAt)
    }

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 18) {
                    basicInfoSection
                    if hasExifInfo { exifInfoSection }
                    if store.canEditMetadata { metadataEditSection }
                    if store.canEditTags || store.canCreateTags { tagsSection }
                    if store.canRotate && current.supportsRotation { rotateSection }
                }
                .padding(16)
            }
            .lsPageBackground()
            .navigationTitle(L10n.string("ios.photos.viewer.info"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.photos.action.done"), action: onClose)
                        .fontWeight(.semibold)
                }
            }
        }
        .task {
            if let loaded = try? await store.fetchDetails(for: current) {
                apply(loaded)
            }
        }
    }

    private var basicInfoSection: some View {
        LSFormSection(title: L10n.string("ios.photos.detail.section.basic")) {
            LSValueRow(
                systemImage: "doc",
                label: L10n.string("ios.photos.detail.filename"),
                value: current.filename,
                showsChevron: false
            )
            LSValueRow(
                systemImage: "calendar",
                label: L10n.string("ios.photos.detail.taken-at"),
                value: formattedDateTime(current.takenAt),
                showsChevron: false
            )
            LSValueRow(
                systemImage: "internaldrive",
                label: L10n.string("ios.photos.detail.size"),
                value: formattedSize(current.sizeBytes),
                showsChevron: false
            )
            if let width = current.width, let height = current.height, width > 0, height > 0 {
                LSValueRow(
                    systemImage: "aspectratio",
                    label: L10n.string("ios.photos.detail.resolution"),
                    value: L10n.string("ios.photos.detail.dimensions", width, height),
                    showsChevron: false
                )
            }
            let durationText = MobilePhotoBadge.formatDuration(current.duration)
            if !durationText.isEmpty {
                LSValueRow(
                    systemImage: "timer",
                    label: L10n.string("photos.detail.duration"),
                    value: durationText,
                    showsChevron: false
                )
            }
            if !current.addressComponents.isEmpty {
                LSValueRow(
                    systemImage: "mappin.and.ellipse",
                    label: L10n.string("ios.photos.detail.location"),
                    value: current.addressComponents.joined(separator: " "),
                    showsChevron: false
                )
            }
        }
    }

    private var hasExifInfo: Bool {
        current.camera != nil || current.lens != nil || current.aperture != nil
            || current.exposureTime != nil || current.focalLength != nil || current.iso != nil
    }

    private var exifInfoSection: some View {
        LSFormSection(title: L10n.string("ios.photos.detail.section.camera")) {
            if let camera = current.camera, !camera.isEmpty {
                LSValueRow(systemImage: "camera", label: L10n.string("ios.photos.detail.camera"), value: camera, showsChevron: false)
            }
            if let lens = current.lens, !lens.isEmpty {
                LSValueRow(systemImage: "camera.aperture", label: L10n.string("ios.photos.detail.lens"), value: lens, showsChevron: false)
            }
            if let aperture = current.aperture, !aperture.isEmpty {
                LSValueRow(systemImage: "f.cursive.circle", label: L10n.string("ios.photos.detail.aperture"), value: aperture, showsChevron: false)
            }
            if let exposure = current.exposureTime, !exposure.isEmpty {
                LSValueRow(systemImage: "timer", label: L10n.string("ios.photos.detail.exposure"), value: exposure, showsChevron: false)
            }
            if let focal = current.focalLength, !focal.isEmpty {
                LSValueRow(systemImage: "scope", label: L10n.string("ios.photos.detail.focal"), value: focal, showsChevron: false)
            }
            if let iso = current.iso, !iso.isEmpty {
                LSValueRow(systemImage: "dial.low", label: L10n.string("ios.photos.detail.iso"), value: iso, showsChevron: false)
            }
        }
    }

    private var metadataEditSection: some View {
        LSFormSection(title: L10n.string("ios.photos.detail.section.edit")) {
            HStack(spacing: 12) {
                Image(systemName: "star")
                    .font(.system(size: 17, weight: .medium))
                    .foregroundStyle(.secondary)
                    .frame(width: 24)
                Text(L10n.string("ios.photos.detail.rating"))
                Spacer()
                HStack(spacing: 6) {
                    ForEach(1...5, id: \.self) { star in
                        Button {
                            let next = rating == star ? 0 : star
                            rating = next
                            Task {
                                if let updated = await store.updatePhotoMetadata(current, edit: .rating(next)) {
                                    apply(updated)
                                }
                            }
                        } label: {
                            Image(systemName: star <= rating ? "star.fill" : "star")
                                .font(.system(size: 18))
                                .foregroundStyle(star <= rating ? Color.orange : .secondary)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L10n.string("ios.photos.detail.rating-value", star))
                    }
                }
            }
            .padding(.horizontal, 16)
            .frame(minHeight: LSMetrics.rowHeight)

            VStack(alignment: .leading, spacing: 10) {
                LSTextFieldRow(
                    systemImage: "text.alignleft",
                    label: L10n.string("ios.photos.detail.description"),
                    text: $descriptionText,
                    placeholder: L10n.string("ios.photos.detail.description.placeholder")
                ) {
                    saveDescription()
                }
                if descriptionText != (current.description ?? "") {
                    Button(L10n.string("ios.photos.detail.save-description")) {
                        saveDescription()
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .padding(.horizontal, 16)
                    .padding(.bottom, 12)
                }
            }

            VStack(alignment: .leading, spacing: 8) {
                Button {
                    withAnimation { isEditingDate.toggle() }
                } label: {
                    LSValueRow(
                        systemImage: "clock",
                        label: L10n.string("ios.photos.detail.edit-date"),
                        value: formattedDateTime(takenDate),
                        showsChevron: true
                    )
                }
                .buttonStyle(.plain)

                if isEditingDate {
                    DatePicker(
                        L10n.string("ios.photos.detail.taken-at"),
                        selection: $takenDate,
                        displayedComponents: [.date, .hourAndMinute]
                    )
                    .datePickerStyle(.graphical)
                    .environment(\.locale, L10n.locale)
                    .padding(.horizontal, 14)

                    Button(L10n.string("ios.photos.detail.save-date")) {
                        Task {
                            if let updated = await store.updatePhotoMetadata(current, edit: .takenAt(takenDate)) {
                                apply(updated)
                                isEditingDate = false
                            }
                        }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .padding(.horizontal, 16)
                    .padding(.bottom, 12)
                }
            }
        }
    }

    private var tagsSection: some View {
        LSFormSection(title: L10n.string("ios.photos.detail.section.tags")) {
            VStack(alignment: .leading, spacing: 12) {
                let tags = current.tags ?? []
                if tags.isEmpty {
                    Text(L10n.string("ios.photos.detail.tags.empty"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 16)
                        .padding(.top, 12)
                } else {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            ForEach(tags) { tag in
                                HStack(spacing: 6) {
                                    Text(tag.name)
                                        .font(.subheadline)
                                    Button {
                                        Task {
                                            if let updated = await store.removeTag(tag, from: current) {
                                                apply(updated)
                                            }
                                        }
                                    } label: {
                                        Image(systemName: "xmark.circle.fill")
                                            .font(.caption)
                                            .foregroundStyle(.secondary)
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel(L10n.string("ios.photos.detail.tags.remove", tag.name))
                                }
                                .padding(.horizontal, 10)
                                .padding(.vertical, 6)
                                .background(palette.fill, in: Capsule())
                            }
                        }
                        .padding(.horizontal, 16)
                        .padding(.top, 12)
                    }
                }

                HStack(spacing: 10) {
                    LSDialogTextField(
                        placeholder: L10n.string("ios.photos.detail.tags.placeholder"),
                        text: $newTagText
                    )
                    Button(L10n.string("ios.photos.action.add")) {
                        let value = newTagText
                        newTagText = ""
                        Task {
                            if let updated = await store.addTag(named: value, to: current) {
                                apply(updated)
                            }
                        }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(width: 76)
                    .disabled(newTagText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 14)
            }
        }
    }

    private var rotateSection: some View {
        LSFormSection(title: L10n.string("ios.photos.detail.section.transform")) {
            Button {
                Task {
                    if let updated = await store.rotatePhoto(current) {
                        apply(updated)
                    }
                }
            } label: {
                LSValueRow(
                    systemImage: "rotate.left",
                    label: L10n.string("ios.photos.detail.rotate-left"),
                    tint: palette.accent,
                    showsChevron: false
                )
            }
            .buttonStyle(.plain)
        }
    }

    private func saveDescription() {
        Task {
            if let updated = await store.updatePhotoMetadata(current, edit: .description(descriptionText)) {
                apply(updated)
            }
        }
    }

    private func apply(_ updated: SynologyPhoto) {
        current = updated
        descriptionText = updated.description ?? ""
        rating = updated.rating ?? 0
        takenDate = updated.takenAt
        onUpdated(updated)
    }

    private func formattedDateTime(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = L10n.locale
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        return formatter.string(from: date)
    }

    private func formattedSize(_ bytes: Int64) -> String {
        let formatter = ByteCountFormatter()
        formatter.countStyle = .file
        return formatter.string(fromByteCount: bytes)
    }
}

private struct MobileShareFileItem: Identifiable {
    let id = UUID()
    let url: URL
}

private struct MobilePhotoActivityView: UIViewControllerRepresentable {
    let url: URL
    let onFinish: @MainActor @Sendable () -> Void

    func makeUIViewController(context: Context) -> UIActivityViewController {
        let controller = UIActivityViewController(activityItems: [url], applicationActivities: nil)
        let finish = onFinish
        controller.completionWithItemsHandler = { _, _, _, _ in
            Task { @MainActor in
                finish()
            }
        }
        return controller
    }

    func updateUIViewController(_ uiViewController: UIActivityViewController, context: Context) {}
}
