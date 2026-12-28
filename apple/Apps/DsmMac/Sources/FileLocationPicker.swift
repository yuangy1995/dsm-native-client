import DsmCore
import DsmLocalization
import SwiftUI

struct FileLocationPicker: View {
    let model: WorkspaceModel
    let onSelect: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var path: String?
    @State private var folders: [FileItem] = []
    @State private var isLoading = false
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.string("files.location.title")).font(.title2.bold())
            HStack {
                Button {
                    guard let path else { return }
                    let parent = (path as NSString).deletingLastPathComponent
                    self.path = parent == "/" ? nil : parent
                } label: { Label(L10n.string("ui.8e7847be62b68c2b"), systemImage: "arrow.up") }
                    .disabled(path == nil || isLoading)
                Text(path ?? model.profile.displayName).lineLimit(2)
            }
            Group {
                if isLoading { ProgressView().fillsAvailableContentArea() }
                else if let error {
                    ContentUnavailableView {
                        Label(L10n.string("files.location.failed"), systemImage: "exclamationmark.triangle")
                    } description: { Text(error) } actions: {
                        Button(L10n.string("files.common.retry")) { Task { await load() } }
                    }.fillsAvailableContentArea()
                } else if folders.isEmpty {
                    ContentUnavailableView(L10n.string("files.location.empty"), systemImage: "folder",
                        description: Text(L10n.string("files.location.selectCurrent"))).fillsAvailableContentArea()
                } else {
                    List(folders) { folder in
                        Button { path = folder.path } label: {
                            HStack { Image(systemName: "folder"); Text(folder.name); Spacer(); Image(systemName: "chevron.right") }
                        }.buttonStyle(.plain)
                    }
                }
            }
            HStack {
                Spacer()
                Button(L10n.string("files.common.close"), role: .cancel) { dismiss() }
                Button(L10n.string("files.location.select")) {
                    if let path { onSelect(path); dismiss() }
                }.buttonStyle(.borderedProminent).disabled(path == nil || isLoading || error != nil)
            }
        }.padding(24).frame(width: 520, height: 420)
            .task(id: path) { await load() }
    }

    private func load() async {
        let requestedPath = path
        isLoading = true; error = nil
        do {
            let result = try await model.loadFileFolders(requestedPath)
            guard path == requestedPath, !Task.isCancelled else { return }
            folders = result
        } catch {
            guard path == requestedPath, !Task.isCancelled else { return }
            self.error = L10n.string("files.location.failed")
        }
        isLoading = false
    }
}

// MARK: - 通用 NAS 文件/目录浏览选择器

enum NasPathSelectionMode: Equatable {
    case folder
    case file(allowedExtensions: Set<String> = [])
    case folderOrFile

    var foldersOnly: Bool {
        if case .folder = self { return true }
        return false
    }

    var allowedExtensions: Set<String> {
        if case .file(let extensions) = self { return extensions }
        return []
    }

    var titleKey: String {
        switch self {
        case .folder: "nas.picker.title.folder"
        case .file: "nas.picker.title.file"
        case .folderOrFile: "nas.picker.title.any"
        }
    }

    var unselectedKey: String {
        switch self {
        case .folder: "nas.picker.unselected.folder"
        case .file: "nas.picker.unselected.file"
        case .folderOrFile: "nas.picker.unselected.any"
        }
    }

    var iconName: String {
        switch self {
        case .folder: "folder"
        case .file: "doc"
        case .folderOrFile: "folder"
        }
    }
}

/// 表单与弹窗共用的只读路径选择行：点击浏览按钮在 NAS 目录树中点选，无需手动输入路径。
struct NasPathPickerField: View {
    let label: String?
    @Binding var path: String
    let mode: NasPathSelectionMode
    var allowClear: Bool = false
    var compact: Bool = false
    var transformPath: (String) -> String = { $0 }
    let loadItems: (String?) async throws -> [FileItem]
    var onSelected: ((String) -> Void)? = nil

    @State private var showsPicker = false

    private var trimmedPath: String {
        path.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    var body: some View {
        Group {
            if let label, !compact {
                LabeledContent(label) {
                    controlRow
                }
            } else {
                controlRow
            }
        }
        .sheet(isPresented: $showsPicker) {
            NasPathPickerSheet(
                mode: mode,
                initialPath: trimmedPath,
                loadItems: loadItems
            ) { chosen in
                let finalPath = transformPath(chosen)
                path = finalPath
                onSelected?(finalPath)
            }
        }
    }

    private var controlRow: some View {
        HStack(spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: trimmedPath.isEmpty ? mode.iconName : (mode == .folder ? "folder.fill" : "doc.fill"))
                    .foregroundStyle(trimmedPath.isEmpty ? Color.secondary : Color.accentColor)
                    .font(.system(size: 13))
                Text(trimmedPath.isEmpty ? L10n.string(mode.unselectedKey) : trimmedPath)
                    .font(.callout)
                    .foregroundStyle(trimmedPath.isEmpty ? .secondary : .primary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .textSelection(.enabled)
                    .help(trimmedPath)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, compact ? 5 : 6)
            .frame(minWidth: compact ? 150 : 200, maxWidth: .infinity, alignment: .leading)
            .background(Color.primary.opacity(0.05), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.12), lineWidth: 1)
            )
            .contentShape(Rectangle())
            .onTapGesture { showsPicker = true }

            if allowClear && !trimmedPath.isEmpty {
                Button {
                    path = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .foregroundStyle(.secondary)
                }
                .buttonStyle(.plain)
                .help(L10n.string("nas.picker.clear"))
            }

            Button(L10n.string(trimmedPath.isEmpty ? "nas.picker.choose" : "nas.picker.change")) {
                showsPicker = true
            }
            .controlSize(compact ? .small : .regular)
        }
    }
}

/// 通用 NAS 目录与文件浏览弹窗：单击选中，双击目录进入，双击文件直接确认。
struct NasPathPickerSheet: View {
    let mode: NasPathSelectionMode
    let initialPath: String
    let loadItems: (String?) async throws -> [FileItem]
    let onSelect: (String) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var currentPath: String?
    @State private var items: [FileItem] = []
    @State private var selectedItemID: FileItem.ID?
    @State private var filterText = ""
    @State private var showAllFiles = false
    @State private var isLoading = false
    @State private var errorMessage: String?

    init(
        mode: NasPathSelectionMode,
        initialPath: String = "",
        loadItems: @escaping (String?) async throws -> [FileItem],
        onSelect: @escaping (String) -> Void
    ) {
        self.mode = mode
        self.initialPath = initialPath
        self.loadItems = loadItems
        self.onSelect = onSelect
        _currentPath = State(initialValue: Self.initialBrowseDirectory(from: initialPath, mode: mode))
    }

    private var selectedItem: FileItem? {
        guard let selectedItemID else { return nil }
        return visibleItems.first { $0.id == selectedItemID }
    }

    private var visibleItems: [FileItem] {
        let query = filterText.trimmingCharacters(in: .whitespacesAndNewlines)
        let exts = mode.allowedExtensions
        return items.filter { item in
            if mode.foldersOnly && !item.isDirectory { return false }
            if !item.isDirectory, !exts.isEmpty, !showAllFiles {
                let ext = item.fileExtension?.lowercased() ?? ""
                if !exts.contains(ext) { return false }
            }
            guard !query.isEmpty else { return true }
            return item.name.localizedCaseInsensitiveContains(query)
        }
    }

    private var resolvedSelectionPath: String? {
        switch mode {
        case .folder:
            if let selectedItem, selectedItem.isDirectory { return selectedItem.path }
            return currentPath
        case .file:
            if let selectedItem, !selectedItem.isDirectory { return selectedItem.path }
            return nil
        case .folderOrFile:
            if let selectedItem { return selectedItem.path }
            return currentPath
        }
    }

    private var confirmTitle: String {
        switch mode {
        case .file:
            return L10n.string("nas.picker.confirm.file")
        case .folder:
            return selectedItem?.isDirectory == true
                ? L10n.string("nas.picker.confirm.folder")
                : L10n.string("nas.picker.confirm.currentFolder")
        case .folderOrFile:
            if let selectedItem {
                return L10n.string(selectedItem.isDirectory ? "nas.picker.confirm.folder" : "nas.picker.confirm.file")
            }
            return L10n.string("nas.picker.confirm.currentFolder")
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.string(mode.titleKey))
                    .font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 12)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            HStack(spacing: 10) {
                Button {
                    navigateUp()
                } label: {
                    Label(L10n.string("ui.8e7847be62b68c2b"), systemImage: "arrow.up")
                }
                .disabled(currentPath == nil || isLoading)

                Text(currentPath ?? L10n.string("nas.picker.root"))
                    .font(.subheadline)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .help(currentPath ?? L10n.string("nas.picker.root"))

                Spacer(minLength: 8)

                TextField(L10n.string("nas.picker.filterPlaceholder"), text: $filterText)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 170)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 10)
            .background(MacGlassSurface(role: .toolbar))

            Divider()

            Group {
                if isLoading && items.isEmpty {
                    ProgressView().fillsAvailableContentArea()
                } else if let errorMessage {
                    ContentUnavailableView {
                        Label(L10n.string("files.location.failed"), systemImage: "exclamationmark.triangle")
                    } description: {
                        Text(errorMessage)
                    } actions: {
                        Button(L10n.string("files.common.retry")) { Task { await load() } }
                    }
                    .fillsAvailableContentArea()
                } else if visibleItems.isEmpty {
                    ContentUnavailableView(
                        L10n.string(mode == .folder ? "files.location.empty" : "nas.picker.empty.files"),
                        systemImage: mode == .folder ? "folder" : "doc",
                        description: Text(mode == .folder ? L10n.string("files.location.selectCurrent") : "")
                    )
                    .fillsAvailableContentArea()
                } else {
                    List(visibleItems, selection: $selectedItemID) { item in
                        HStack(spacing: 10) {
                            Image(systemName: icon(for: item))
                                .foregroundStyle(item.isDirectory ? MacAppearancePalette.adaptiveAccentText : .secondary)
                                .frame(width: 18)
                            Text(item.name)
                                .lineLimit(1)
                                .truncationMode(.middle)
                            Spacer(minLength: 8)
                            if !item.isDirectory, let size = item.sizeBytes {
                                Text(ByteCountFormatter.string(fromByteCount: size, countStyle: .file))
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                    .monospacedDigit()
                            }
                            if item.isDirectory {
                                Button {
                                    openFolder(item.path)
                                } label: {
                                    Image(systemName: "chevron.right")
                                        .font(.caption.weight(.semibold))
                                        .foregroundStyle(.secondary)
                                        .frame(width: 24, height: 24)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .help(L10n.string("nas.picker.openFolder"))
                            }
                        }
                        .padding(.vertical, 2)
                        .contentShape(Rectangle())
                        .tag(item.id)
                    }
                    .listStyle(.inset)
                    .contextMenu(forSelectionType: FileItem.ID.self) { _ in } primaryAction: { ids in
                        guard let id = ids.first,
                              let item = visibleItems.first(where: { $0.id == id }) else { return }
                        if item.isDirectory {
                            openFolder(item.path)
                        } else if mode != .folder {
                            onSelect(item.path)
                            dismiss()
                        }
                    }
                }
            }

            Divider()

            HStack(spacing: 12) {
                if !mode.allowedExtensions.isEmpty {
                    Toggle(L10n.string("nas.picker.showAllFiles"), isOn: $showAllFiles)
                        .toggleStyle(.checkbox)
                        .font(.callout)
                } else if let preview = resolvedSelectionPath {
                    Text(preview)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(confirmTitle) {
                    if let target = resolvedSelectionPath {
                        onSelect(target)
                        dismiss()
                    }
                }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
                .disabled(resolvedSelectionPath == nil || isLoading || errorMessage != nil)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 12)
            .background(MacGlassSurface(role: .toolbar))
        }
        .frame(width: 580, height: 450)
        .task(id: currentPath) { await load() }
    }

    private func openFolder(_ path: String) {
        selectedItemID = nil
        filterText = ""
        currentPath = path
    }

    private func navigateUp() {
        guard let path = currentPath else { return }
        selectedItemID = nil
        filterText = ""
        let parent = (path as NSString).deletingLastPathComponent
        currentPath = (parent.isEmpty || parent == "/") ? nil : parent
    }

    private func icon(for item: FileItem) -> String {
        if item.isDirectory { return "folder.fill" }
        switch item.fileExtension?.lowercased() {
        case "iso", "img", "ova", "vmdk", "vdi", "qcow2", "vhd", "vhdx":
            return "opticaldisc"
        case "tar", "gz", "tgz", "txz", "zip", "7z", "rar":
            return "archivebox"
        default:
            return "doc"
        }
    }

    private func load() async {
        let requested = currentPath
        isLoading = true
        errorMessage = nil
        do {
            let loaded = try await loadItems(requested)
            guard currentPath == requested, !Task.isCancelled else { return }
            items = loaded
            selectedItemID = nil
        } catch {
            guard currentPath == requested, !Task.isCancelled else { return }
            if requested != nil {
                // 若预设路径已不存在，自动回退到共享根目录，避免用户卡在报错页。
                currentPath = nil
                return
            }
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("files.location.failed")
        }
        isLoading = false
    }

    private static func initialBrowseDirectory(from raw: String, mode: NasPathSelectionMode) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed != "/" else { return nil }
        let normalized = trimmed.hasPrefix("/") ? trimmed : "/\(trimmed)"
        if case .file = mode {
            let parent = (normalized as NSString).deletingLastPathComponent
            return (parent.isEmpty || parent == "/") ? nil : parent
        }
        return normalized
    }
}
