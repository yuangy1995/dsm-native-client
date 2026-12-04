import DsmCore
import DsmFileFeature
import DsmLocalization
import PDFKit
import SwiftUI
import UIKit
import UniformTypeIdentifiers

// MARK: - 全屏可滑动媒体预览（图片缩放 + 视频原生安全播放）

struct MobileFileMediaViewer: View {
    let context: MobileWorkspaceContext
    let mediaItems: [FileItem]
    let initialItem: FileItem
    let onDownload: (FileItem) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var currentID: String
    @State private var showChrome = true

    init(
        context: MobileWorkspaceContext,
        mediaItems: [FileItem],
        initialItem: FileItem,
        onDownload: @escaping (FileItem) -> Void
    ) {
        self.context = context
        self.mediaItems = mediaItems.isEmpty ? [initialItem] : mediaItems
        self.initialItem = initialItem
        self.onDownload = onDownload
        _currentID = State(initialValue: initialItem.id)
    }

    private var currentItem: FileItem {
        mediaItems.first { $0.id == currentID } ?? initialItem
    }

    private var currentIndex: Int {
        (mediaItems.firstIndex { $0.id == currentID } ?? 0) + 1
    }

    private var currentFooterSummary: String {
        var parts: [String] = []
        if let size = currentItem.sizeBytes {
            let formatted = MobileFilesHelpers.formatBytes(size)
            if !formatted.isEmpty { parts.append(formatted) }
        }
        let date = MobileFilesHelpers.formatDate(currentItem.times?.modifiedAt)
        if !date.isEmpty { parts.append(date) }
        return parts.joined(separator: " · ")
    }

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            TabView(selection: $currentID) {
                ForEach(mediaItems) { item in
                    MobileFileMediaSlide(
                        context: context,
                        item: item,
                        isSelected: item.id == currentID
                    ) {
                        withAnimation(.easeInOut(duration: 0.2)) {
                            showChrome.toggle()
                        }
                    }
                    .tag(item.id)
                }
            }
            .tabViewStyle(.page(indexDisplayMode: .never))
            .ignoresSafeArea()
        }
        .overlay(alignment: .top) {
            if showChrome {
                HStack(spacing: 12) {
                    Button { dismiss() } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 16, weight: .semibold))
                            .foregroundStyle(.white)
                            .frame(width: 36, height: 36)
                            .background(Color.black.opacity(0.55), in: Circle())
                    }
                    .accessibilityLabel(L10n.string("ios.files.action.close"))

                    VStack(alignment: .leading, spacing: 2) {
                        Text(currentItem.name)
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(.white)
                            .lineLimit(1)
                        if mediaItems.count > 1 {
                            Text("\(currentIndex) / \(mediaItems.count)")
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(.white.opacity(0.75))
                        }
                    }
                    Spacer(minLength: 8)
                    Button { onDownload(currentItem) } label: {
                        Image(systemName: "arrow.down.circle")
                            .font(.system(size: 18, weight: .semibold))
                            .foregroundStyle(.white)
                            .frame(width: 36, height: 36)
                            .background(Color.black.opacity(0.55), in: Circle())
                    }
                    .accessibilityLabel(L10n.string("ios.files.action.download"))
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .background(
                    LinearGradient(colors: [Color.black.opacity(0.65), Color.clear], startPoint: .top, endPoint: .bottom)
                        .ignoresSafeArea(edges: .top)
                )
                .transition(.opacity)
            }
        }
        .overlay(alignment: .bottom) {
            if showChrome && !currentFooterSummary.isEmpty {
                Text(currentFooterSummary)
                    .font(.caption)
                    .foregroundStyle(.white.opacity(0.85))
                    .frame(maxWidth: .infinity)
                    .padding(.horizontal, 16)
                    .padding(.vertical, 12)
                    .background(
                        LinearGradient(colors: [Color.clear, Color.black.opacity(0.65)], startPoint: .top, endPoint: .bottom)
                            .ignoresSafeArea(edges: .bottom)
                    )
                    .transition(.opacity)
            }
        }
    }
}

private struct MobileFileMediaSlide: View {
    let context: MobileWorkspaceContext
    let item: FileItem
    let isSelected: Bool
    let onToggleChrome: () -> Void

    @State private var image: UIImage?
    @State private var streamSource: MediaStreamSource?
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var scale: CGFloat = 1.0
    @State private var committedScale: CGFloat = 1.0
    @State private var offset: CGSize = .zero
    @State private var committedOffset: CGSize = .zero

    private var kind: PreviewKind { PreviewKind.classify(item) }

    var body: some View {
        ZStack {
            if kind == .video {
                if let streamSource {
                    MobileMediaPlayer(source: streamSource, title: item.name, isPlaying: isSelected)
                } else if isLoading {
                    ProgressView().tint(.white)
                } else {
                    mediaErrorView
                }
            } else {
                if let image {
                    GeometryReader { proxy in
                        let containerSize = proxy.size
                        let panGesture = DragGesture()
                            .onChanged { value in
                                let proposed = CGSize(
                                    width: committedOffset.width + value.translation.width,
                                    height: committedOffset.height + value.translation.height
                                )
                                offset = clampedOffset(proposed, in: containerSize, scale: scale)
                            }
                            .onEnded { _ in
                                committedOffset = offset
                            }

                        Image(uiImage: image)
                            .resizable()
                            .scaledToFit()
                            .frame(width: containerSize.width, height: containerSize.height)
                            .scaleEffect(scale)
                            .offset(offset)
                            .contentShape(Rectangle())
                            .gesture(
                                MagnificationGesture()
                                    .onChanged { value in
                                        let nextScale = min(max(committedScale * value, 1.0), 5.0)
                                        scale = nextScale
                                        if nextScale <= 1.01 {
                                            offset = .zero
                                        } else {
                                            offset = clampedOffset(offset, in: containerSize, scale: nextScale)
                                        }
                                    }
                                    .onEnded { _ in
                                        committedScale = scale
                                        if scale <= 1.01 {
                                            withAnimation(.spring(response: 0.25, dampingFraction: 0.85)) {
                                                scale = 1.0
                                                committedScale = 1.0
                                                offset = .zero
                                                committedOffset = .zero
                                            }
                                        } else {
                                            committedOffset = offset
                                        }
                                    }
                            )
                            .highPriorityGesture(panGesture, including: scale > 1.01 ? .all : .none)
                            .onTapGesture(count: 2) {
                                withAnimation(.spring(response: 0.28, dampingFraction: 0.8)) {
                                    if scale > 1.05 {
                                        scale = 1.0
                                        committedScale = 1.0
                                        offset = .zero
                                        committedOffset = .zero
                                    } else {
                                        scale = 2.5
                                        committedScale = 2.5
                                        offset = .zero
                                        committedOffset = .zero
                                    }
                                }
                            }
                            .onTapGesture(count: 1) {
                                onToggleChrome()
                            }
                    }
                } else if isLoading {
                    ProgressView().tint(.white)
                } else {
                    mediaErrorView
                }
            }
        }
        .task(id: item.id) {
            await loadMedia()
        }
        .onChange(of: isSelected) { _, selected in
            if !selected {
                scale = 1.0
                committedScale = 1.0
                offset = .zero
                committedOffset = .zero
            }
        }
    }

    private func clampedOffset(_ proposed: CGSize, in containerSize: CGSize, scale: CGFloat) -> CGSize {
        guard scale > 1.0 else { return .zero }
        let maxX = max(0, (containerSize.width * (scale - 1.0)) / 2.0)
        let maxY = max(0, (containerSize.height * (scale - 1.0)) / 2.0)
        return CGSize(
            width: min(max(proposed.width, -maxX), maxX),
            height: min(max(proposed.height, -maxY), maxY)
        )
    }

    private var mediaErrorView: some View {
        VStack(spacing: 12) {
            Image(systemName: "photo.badge.exclamationmark")
                .font(.system(size: 36))
                .foregroundStyle(.white.opacity(0.75))
            Text(errorMessage ?? L10n.string("ios.files.preview.load-failed"))
                .font(.subheadline)
                .foregroundStyle(.white.opacity(0.85))
                .multilineTextAlignment(.center)
            Button(L10n.string("ios.files.action.retry")) {
                Task { await loadMedia() }
            }
            .buttonStyle(.borderedProminent)
        }
        .padding(24)
    }

    private func loadMedia() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        do {
            if kind == .video {
                streamSource = try await context.files.mediaStreamSource(
                    remotePath: item.path,
                    fileExtension: item.fileExtension,
                    expectedContentLength: item.sizeBytes
                )
            } else {
                let tempURL = FileManager.default.temporaryDirectory
                    .appendingPathComponent("LanStashPreview-\(UUID().uuidString)-\(item.name)")
                defer { try? FileManager.default.removeItem(at: tempURL) }
                try await context.files.download(
                    remotePath: item.path,
                    to: tempURL,
                    expectedSize: item.sizeBytes
                ) { _, _ in }
                let data = try Data(contentsOf: tempURL)
                guard let decoded = UIImage(data: data) else {
                    errorMessage = L10n.string("ios.files.preview.load-failed")
                    return
                }
                image = decoded
            }
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }
}

// MARK: - PDF 预览

struct MobileFilePDFPreviewView: View {
    let context: MobileWorkspaceContext
    let item: FileItem

    @State private var localURL: URL?
    @State private var isLoading = true
    @State private var errorMessage: String?

    var body: some View {
        Group {
            if let localURL {
                MobilePDFKitRepresentable(url: localURL)
                    .ignoresSafeArea(edges: .bottom)
            } else if isLoading {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.files.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                LSEmptyState(
                    systemImage: "doc.text.magnifyingglass",
                    title: L10n.string("ios.files.preview.load-failed"),
                    message: errorMessage
                ) {
                    Button(L10n.string("ios.files.action.retry")) {
                        Task { await loadPDF() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(item.name)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if let localURL {
                ToolbarItem(placement: .topBarTrailing) {
                    ShareLink(item: localURL) {
                        Image(systemName: "square.and.arrow.up")
                    }
                }
            }
        }
        .task { await loadPDF() }
        .onDisappear {
            if let localURL { try? FileManager.default.removeItem(at: localURL) }
        }
    }

    private func loadPDF() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        let targetURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashPDF-\(UUID().uuidString)-\(item.name)")
        do {
            try await context.files.download(remotePath: item.path, to: targetURL, expectedSize: item.sizeBytes) { _, _ in }
            localURL = targetURL
        } catch {
            try? FileManager.default.removeItem(at: targetURL)
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }
}

private struct MobilePDFKitRepresentable: UIViewRepresentable {
    let url: URL

    func makeUIView(context: Context) -> PDFView {
        let view = PDFView()
        view.autoScales = true
        view.displayMode = .singlePageContinuous
        view.document = PDFDocument(url: url)
        return view
    }

    func updateUIView(_ uiView: PDFView, context: Context) {
        if uiView.document?.documentURL != url {
            uiView.document = PDFDocument(url: url)
        }
    }
}

// MARK: - 文本预览与编辑（保存后回读确认）

struct MobileFileTextEditorView: View {
    let context: MobileWorkspaceContext
    let item: FileItem
    let onSaved: () -> Void

    @Environment(\.lsPalette) private var palette
    @State private var text = ""
    @State private var originalText = ""
    @State private var isEditing = false
    @State private var isLoading = true
    @State private var isSaving = false
    @State private var errorMessage: String?

    private var canEdit: Bool {
        item.permissions?.canWrite != false && !item.isRecyclePath
    }

    private var hasUnsavedChanges: Bool {
        text != originalText
    }

    var body: some View {
        Group {
            if isLoading {
                VStack(spacing: 12) {
                    ProgressView()
                    Text(L10n.string("ios.files.loading"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let errorMessage {
                LSEmptyState(
                    systemImage: "doc.plaintext",
                    title: L10n.string("ios.files.preview.load-failed"),
                    message: errorMessage
                ) {
                    Button(L10n.string("ios.files.action.retry")) {
                        Task { await loadText() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
            } else if isEditing {
                TextEditor(text: $text)
                    .font(.system(.body, design: .monospaced))
                    .scrollContentBackground(.hidden)
                    .padding(12)
                    .lsCard()
                    .padding(LSMetrics.pagePadding)
            } else {
                ScrollView {
                    Text(text.isEmpty ? L10n.string("ios.files.text.empty") : text)
                        .font(.system(.body, design: .monospaced))
                        .foregroundStyle(text.isEmpty ? .secondary : .primary)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .textSelection(.enabled)
                        .padding(16)
                        .lsCard()
                        .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(item.name)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if !isLoading && errorMessage == nil && canEdit {
                ToolbarItem(placement: .topBarTrailing) {
                    if isEditing {
                        Button {
                            Task { await saveText() }
                        } label: {
                            if isSaving {
                                ProgressView()
                            } else {
                                Text(L10n.string("ios.files.action.save-changes"))
                                    .fontWeight(.semibold)
                            }
                        }
                        .disabled(isSaving || !hasUnsavedChanges)
                    } else {
                        Button(L10n.string("ios.files.action.edit")) {
                            isEditing = true
                        }
                    }
                }
            }
        }
        .task { await loadText() }
    }

    private func loadText() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        let tempURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashText-\(UUID().uuidString)-\(item.name)")
        defer { try? FileManager.default.removeItem(at: tempURL) }
        do {
            try await context.files.download(remotePath: item.path, to: tempURL, expectedSize: item.sizeBytes) { _, _ in }
            let data = try Data(contentsOf: tempURL)
            guard let decoded = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .utf16) else {
                errorMessage = L10n.string("ios.files.text.unsupported-encoding")
                return
            }
            text = decoded
            originalText = decoded
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }

    private func saveText() async {
        isSaving = true
        defer { isSaving = false }
        let parent = MobileFilesHelpers.parentPath(of: item.path)
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashTextSave-\(UUID().uuidString)", isDirectory: true)
        let uploadURL = dir.appendingPathComponent(item.name)
        let verifyURL = dir.appendingPathComponent("readback-\(item.name)")
        defer { try? FileManager.default.removeItem(at: dir) }
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let payload = Data(text.utf8)
            try payload.write(to: uploadURL, options: .atomic)
            try await context.files.upload(localURL: uploadURL, to: parent, overwrite: true) { _, _ in }
            // 保存后回读确认文件内容完整一致
            try await context.files.download(
                remotePath: item.path,
                to: verifyURL,
                expectedSize: Int64(payload.count)
            ) { _, _ in }
            let readback = try Data(contentsOf: verifyURL)
            guard readback == payload else {
                context.toasts.show(L10n.string("ios.files.text.save-failed"), kind: .error)
                return
            }
            originalText = text
            isEditing = false
            onSaved()
            context.toasts.show(L10n.string("ios.files.toast.text-saved"))
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }
}

// MARK: - Office 文档副本下载／导出与回传

struct MobileFileOfficeCopyView: View {
    let context: MobileWorkspaceContext
    let item: FileItem
    let onUploaded: () -> Void

    @Environment(\.lsPalette) private var palette
    @State private var localCopyURL: URL?
    @State private var isDownloading = false
    @State private var isUploading = false
    @State private var isImporterPresented = false
    @State private var errorMessage: String?

    var body: some View {
        ScrollView {
            VStack(spacing: 16) {
                VStack(spacing: 12) {
                    Image(systemName: "doc.richtext.fill")
                        .font(.system(size: 36))
                        .foregroundStyle(palette.accent)
                        .frame(width: 72, height: 72)
                        .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 18, style: .continuous))
                    Text(item.name)
                        .font(.headline)
                        .multilineTextAlignment(.center)
                    Text(L10n.string("ios.files.office.description"))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                }
                .padding(20)
                .frame(maxWidth: .infinity)
                .lsCard()

                if let errorMessage {
                    Text(errorMessage)
                        .font(.footnote)
                        .foregroundStyle(palette.danger)
                        .padding(.horizontal, 6)
                }

                VStack(spacing: 12) {
                    if let localCopyURL {
                        ShareLink(item: localCopyURL) {
                            Label(L10n.string("ios.files.office.export-copy"), systemImage: "square.and.arrow.up")
                                .font(.body.weight(.semibold))
                                .foregroundStyle(.white)
                                .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                                .background(palette.accent, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius + 2, style: .continuous))
                        }
                    } else {
                        Button {
                            Task { await downloadCopy() }
                        } label: {
                            if isDownloading {
                                ProgressView().tint(.white)
                            } else {
                                Text(L10n.string("ios.files.office.download-copy"))
                            }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(isDownloading)
                    }

                    Button {
                        isImporterPresented = true
                    } label: {
                        if isUploading {
                            ProgressView()
                        } else {
                            Text(L10n.string("ios.files.office.reupload-copy"))
                        }
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                    .disabled(isUploading || item.permissions?.canWrite == false)
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.files.office.title"))
        .navigationBarTitleDisplayMode(.inline)
        .fileImporter(isPresented: $isImporterPresented, allowedContentTypes: [.data], allowsMultipleSelection: false) { result in
            switch result {
            case .success(let urls):
                if let url = urls.first {
                    Task { await uploadModifiedCopy(from: url) }
                }
            case .failure:
                context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            }
        }
        .onDisappear {
            if let localCopyURL { try? FileManager.default.removeItem(at: localCopyURL) }
        }
    }

    private func downloadCopy() async {
        isDownloading = true
        errorMessage = nil
        defer { isDownloading = false }
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashOffice-\(UUID().uuidString)-\(item.name)")
        do {
            try await context.files.download(remotePath: item.path, to: url, expectedSize: item.sizeBytes) { _, _ in }
            localCopyURL = url
            context.toasts.show(L10n.string("ios.files.office.toast.downloaded"))
        } catch {
            try? FileManager.default.removeItem(at: url)
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }

    private func uploadModifiedCopy(from url: URL) async {
        isUploading = true
        errorMessage = nil
        defer { isUploading = false }
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        let parent = MobileFilesHelpers.parentPath(of: item.path)
        do {
            let snapshot = try OfficeUploadSnapshot.create(from: url, remoteName: item.name)
            defer { try? FileManager.default.removeItem(at: snapshot.directory) }
            try await context.files.upload(localURL: snapshot.url, to: parent, overwrite: true) { _, _ in }
            let info = try await context.files.getInfo(paths: [item.path])
            guard let updated = info.first(where: { $0.path == item.path }),
                  updated.sizeBytes == nil || updated.sizeBytes == snapshot.fingerprint.size else {
                errorMessage = L10n.string("ios.files.office.reupload-failed")
                return
            }
            onUploaded()
            context.toasts.show(L10n.string("ios.files.office.toast.reuploaded"))
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }
}
