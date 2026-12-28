import AppKit
import DsmCore
import DsmLocalization
import Foundation
import SwiftUI

// MARK: - WorkspaceModel 文件管理扩展方法

extension WorkspaceModel {
    func computeFileMD5(for item: FileItem) async throws -> String {
        try await fileRepository.fileMD5(remotePath: item.path)
    }

    func loadFileCompressedDiskSize(for item: FileItem) async -> Int64? {
        try? await fileRepository.fileCompressedDiskSize(remotePath: item.path)
    }

    func calculateMultiPathSize(paths: [String]) async throws -> FileDirectorySizeSummary {
        try await fileRepository.calculateMultiPathSize(paths: paths)
    }

    func batchRenameItems(_ mappings: [FileBatchRenameItem]) async -> Bool {
        guard !mappings.isEmpty else { return false }
        do {
            _ = try await fileRepository.batchRename(items: mappings)
            showToast(L10n.string("files.batch_rename.completed", mappings.count), style: .success)
            await refresh()
            return true
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
            return false
        }
    }

    func renameFavorite(_ location: FavoriteLocation, to newName: String) async {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        do {
            try await fileRepository.renameFavorite(path: location.path, newName: trimmed)
            favorites = try await fileRepository.listFavorites()
            showToast(L10n.string("files.favorites.renamed"), style: .success)
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
        }
    }

    func clearBrokenFavorites() async {
        do {
            try await fileRepository.clearBrokenFavorites()
            favorites = try await fileRepository.listFavorites()
            showToast(L10n.string("files.favorites.cleaned"), style: .success)
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
        }
    }

    func moveFavorite(_ location: FavoriteLocation, direction: Int) async {
        guard let index = favorites.firstIndex(where: { $0.path == location.path }) else { return }
        let target = index + direction
        guard target >= 0, target < favorites.count else { return }
        var reordered = favorites
        reordered.swapAt(index, target)
        do {
            try await fileRepository.replaceFavorites(reordered)
            favorites = reordered
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
        }
    }

    func loadSearchHistory() async -> [FileSearchHistoryEntry] {
        (try? await fileRepository.listSearchHistory(offset: 0, limit: 12)) ?? []
    }

    func reconnectRemoteMount(mountPoint: String) async {
        do {
            try await fileRepository.reconnectRemoteMount(mountPoint: mountPoint)
            showToast(L10n.string("files.remote.reconnected"), style: .success)
            await refreshRemoteLocations()
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
        }
    }

    func emptyRecycleBin(shareName: String?) async -> Bool {
        do {
            try await fileRepository.emptyRecycleBin(shareName: shareName)
            showToast(L10n.string("files.recycle.emptied"), style: .success)
            await refresh()
            return true
        } catch {
            showToast((error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f"), style: .error)
            return false
        }
    }

    func loadFileTransferLogs(offset: Int, limit: Int) async throws -> FileTransferLogPage {
        try await fileRepository.listFileTransferLogs(offset: offset, limit: limit)
    }

    func restoreMultipleFromRecycle(_ targets: [FileItem]) {
        for item in targets where item.isRecyclePath {
            restoreToOriginalLocation(item)
        }
    }
}

// MARK: - 文件属性 MD5 校验与磁盘占用扩展组件

struct FilePropertiesExtendedSection: View {
    let item: FileItem
    let model: WorkspaceModel

    @State private var diskSizeBytes: Int64?
    @State private var md5Value: String?
    @State private var isCalculatingMD5 = false
    @State private var md5Error: String?
    @State private var expectedMD5 = ""
    @State private var copiedHint: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Button(L10n.string("files.properties.copy_path")) {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(item.path, forType: .string)
                    copiedHint = L10n.string("files.properties.path_copied")
                }
                if let copiedHint {
                    Text(copiedHint).font(.caption).foregroundStyle(.green)
                }
            }

            if let diskSizeBytes {
                HStack(spacing: 16) {
                    Text(L10n.string("files.properties.disk_size"))
                        .foregroundStyle(.secondary)
                        .frame(width: 90, alignment: .leading)
                    Text(diskSizeBytes.formatted(.byteCount(style: .file).locale(L10n.locale)))
                        .monospacedDigit()
                }
            }

            if item.kind == .file {
                Divider()
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text(L10n.string("files.properties.md5")).font(.headline)
                        Spacer()
                        if isCalculatingMD5 {
                            ProgressView().controlSize(.small)
                            Text(L10n.string("files.properties.md5.calculating"))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        } else {
                            Button(L10n.string("files.properties.md5.calculate")) {
                                Task { await calculateMD5() }
                            }
                        }
                    }

                    if let md5Value {
                        HStack(spacing: 8) {
                            Text(md5Value)
                                .font(.caption.monospaced())
                                .textSelection(.enabled)
                            Spacer()
                            Button(L10n.string("files.properties.md5.copy")) {
                                NSPasteboard.general.clearContents()
                                NSPasteboard.general.setString(md5Value, forType: .string)
                                copiedHint = L10n.string("files.properties.md5.copied")
                            }
                            .controlSize(.small)
                        }
                        TextField(L10n.string("files.properties.md5.compare_placeholder"), text: $expectedMD5)
                            .textFieldStyle(.roundedBorder)
                            .font(.caption.monospaced())
                        let trimmedExpected = expectedMD5.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                        if !trimmedExpected.isEmpty {
                            let matched = trimmedExpected == md5Value.lowercased()
                            Label(
                                L10n.string(matched ? "files.properties.md5.matched" : "files.properties.md5.mismatch"),
                                systemImage: matched ? "checkmark.circle.fill" : "xmark.circle.fill"
                            )
                            .font(.caption.weight(.medium))
                            .foregroundStyle(matched ? .green : .red)
                        }
                    }

                    if let md5Error {
                        Text(md5Error).font(.caption).foregroundStyle(.red)
                    }
                }
            }
        }
        .task(id: item.id) {
            if item.kind == .file {
                diskSizeBytes = await model.loadFileCompressedDiskSize(for: item)
            }
        }
    }

    private func calculateMD5() async {
        isCalculatingMD5 = true
        md5Error = nil
        do {
            md5Value = try await model.computeFileMD5(for: item)
        } catch {
            md5Error = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isCalculatingMD5 = false
    }
}

// MARK: - 批量重命名弹窗

enum FileBatchRenameMode: String, CaseIterable, Identifiable {
    case prefix
    case suffix
    case replace
    case sequence

    var id: Self { self }

    var title: String {
        switch self {
        case .prefix: L10n.string("files.batch_rename.mode.prefix")
        case .suffix: L10n.string("files.batch_rename.mode.suffix")
        case .replace: L10n.string("files.batch_rename.mode.replace")
        case .sequence: L10n.string("files.batch_rename.mode.sequence")
        }
    }
}

struct FileBatchRenameSheet: View {
    let model: WorkspaceModel
    let targets: [FileItem]
    @Environment(\.dismiss) private var dismiss

    @State private var mode: FileBatchRenameMode = .prefix
    @State private var prefixText = ""
    @State private var suffixText = ""
    @State private var findText = ""
    @State private var replaceText = ""
    @State private var baseName = ""
    @State private var startNumber = 1
    @State private var isSubmitting = false

    private var previewItems: [FileBatchRenameItem] {
        targets.enumerated().map { idx, item in
            let generated = Self.renameName(
                item.name,
                isDirectory: item.isDirectory,
                mode: mode,
                prefix: prefixText,
                suffix: suffixText,
                find: findText,
                replace: replaceText,
                baseName: baseName,
                number: startNumber + idx
            )
            return FileBatchRenameItem(path: item.path, oldName: item.name, newName: generated)
        }
    }

    private var hasValidChanges: Bool {
        let names = previewItems.map(\.newName)
        guard names.allSatisfy({ !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && !$0.contains("/") }) else {
            return false
        }
        guard Set(names).count == names.count else { return false }
        return previewItems.contains { $0.oldName != $0.newName }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(L10n.string("files.batch_rename.title")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.2cd0f3be8738a86c")) { dismiss() }
                Button(L10n.string("files.batch_rename.submit")) {
                    Task {
                        isSubmitting = true
                        let changed = previewItems.filter { $0.oldName != $0.newName }
                        let ok = await model.batchRenameItems(changed)
                        isSubmitting = false
                        if ok { dismiss() }
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(isSubmitting || !hasValidChanges)
            }

            Picker("", selection: $mode) {
                ForEach(FileBatchRenameMode.allCases) { item in
                    Text(item.title).tag(item)
                }
            }
            .pickerStyle(.segmented)

            Group {
                switch mode {
                case .prefix:
                    TextField(L10n.string("files.batch_rename.prefix"), text: $prefixText)
                case .suffix:
                    TextField(L10n.string("files.batch_rename.suffix"), text: $suffixText)
                case .replace:
                    HStack {
                        TextField(L10n.string("files.batch_rename.find"), text: $findText)
                        TextField(L10n.string("files.batch_rename.replace_with"), text: $replaceText)
                    }
                case .sequence:
                    HStack {
                        TextField(L10n.string("files.batch_rename.base_name"), text: $baseName)
                        TextField(L10n.string("files.batch_rename.start_index"), value: $startNumber, format: .number)
                            .frame(width: 120)
                    }
                }
            }
            .textFieldStyle(.roundedBorder)

            Text(L10n.string("files.batch_rename.preview")).font(.headline)
            List(previewItems) { entry in
                HStack {
                    Text(entry.oldName).foregroundStyle(.secondary).lineLimit(1)
                    Image(systemName: "arrow.right").foregroundStyle(.secondary)
                    Text(entry.newName)
                        .fontWeight(entry.oldName == entry.newName ? .regular : .medium)
                        .lineLimit(1)
                }
                .font(.callout)
            }
            .listStyle(.inset)
        }
        .padding(20)
        .frame(width: 620, height: 460)
    }

    private static func renameName(
        _ original: String,
        isDirectory: Bool,
        mode: FileBatchRenameMode,
        prefix: String,
        suffix: String,
        find: String,
        replace: String,
        baseName: String,
        number: Int
    ) -> String {
        let ns = original as NSString
        let ext = isDirectory ? "" : ns.pathExtension
        let stem = (!ext.isEmpty) ? ns.deletingPathExtension : original
        let dotExt = ext.isEmpty ? "" : ".\(ext)"
        switch mode {
        case .prefix:
            return prefix + original
        case .suffix:
            return stem + suffix + dotExt
        case .replace:
            guard !find.isEmpty else { return original }
            return original.replacingOccurrences(of: find, with: replace)
        case .sequence:
            let base = baseName.trimmingCharacters(in: .whitespacesAndNewlines)
            let formattedNumber = String(format: "%02d", number)
            return "\(base.isEmpty ? stem : base)_\(formattedNumber)\(dotExt)"
        }
    }
}

// MARK: - 多选汇总简介弹窗

struct FileMultiPropertiesSheet: View {
    let model: WorkspaceModel
    let targets: [FileItem]
    @Environment(\.dismiss) private var dismiss

    @State private var summary: FileDirectorySizeSummary?
    @State private var isLoading = true
    @State private var errorMessage: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(L10n.string("files.properties.multi.title", targets.count))
                    .font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("files.common.close")) { dismiss() }
            }
            Divider()
            if isLoading {
                ProgressView().frame(maxWidth: .infinity, minHeight: 100)
            } else if let summary {
                Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 10) {
                    GridRow {
                        Text(L10n.string("ui.50db7447b966f5ef")).foregroundStyle(.secondary)
                        Text(summary.totalBytes.formatted(.byteCount(style: .file).locale(L10n.locale)))
                            .monospacedDigit()
                    }
                    GridRow {
                        Text(L10n.string("ui.7a688306423bec17")).foregroundStyle(.secondary)
                        Text(L10n.string(
                            "ui.1455e4d7dd9068d4",
                            summary.fileCount.formatted(.number.locale(L10n.locale)),
                            summary.directoryCount.formatted(.number.locale(L10n.locale))
                        ))
                    }
                }
            } else if let errorMessage {
                Text(errorMessage).foregroundStyle(.red)
            }
            List(targets) { item in
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.name).fontWeight(.medium)
                    Text(item.path).font(.caption).foregroundStyle(.secondary)
                }
            }
            .listStyle(.inset)
            HStack {
                Button(L10n.string("files.properties.multi.copy_paths")) {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(targets.map(\.path).joined(separator: "\n"), forType: .string)
                    model.showToast(L10n.string("files.properties.path_copied"), style: .success)
                }
                Spacer()
            }
        }
        .padding(20)
        .frame(width: 520, height: 380)
        .task {
            isLoading = true
            do {
                summary = try await model.calculateMultiPathSize(paths: targets.map(\.path))
            } catch {
                errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
            }
            isLoading = false
        }
    }
}

// MARK: - File Station 传输日志弹窗

struct FileTransferLogsSheet: View {
    let model: WorkspaceModel
    @Environment(\.dismiss) private var dismiss

    @State private var page: FileTransferLogPage?
    @State private var offset = 0
    @State private var isLoading = true
    @State private var errorMessage: String?
    private let pageSize = 50

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(L10n.string("files.transfer_logs.title")).font(.title3.weight(.semibold))
                Spacer()
                Button(L10n.string("ui.7bdd5ce1e298a972")) { Task { await load() } }
                    .disabled(isLoading)
                Button(L10n.string("files.common.close")) { dismiss() }
            }
            Divider()
            if let errorMessage {
                Text(errorMessage).foregroundStyle(.red).font(.callout)
            }
            if isLoading, page == nil {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let page, !page.entries.isEmpty {
                List(page.entries) { entry in
                    VStack(alignment: .leading, spacing: 4) {
                        HStack {
                            Text(entry.timestamp).font(.caption.monospaced()).foregroundStyle(.secondary)
                            if !entry.user.isEmpty { Text(entry.user).font(.caption.weight(.medium)) }
                            if !entry.command.isEmpty { Text(entry.command).font(.caption).foregroundStyle(.secondary) }
                            Spacer()
                            if !entry.ipAddress.isEmpty { Text(entry.ipAddress).font(.caption.monospaced()).foregroundStyle(.secondary) }
                        }
                        Text(entry.message).font(.callout).textSelection(.enabled)
                    }
                }
                .listStyle(.inset)
                HStack {
                    Spacer()
                    Button(L10n.string("container.logs.prev")) {
                        offset = max(0, offset - pageSize)
                        Task { await load() }
                    }
                    .disabled(offset == 0 || isLoading)
                    Button(L10n.string("container.logs.next")) {
                        offset += pageSize
                        Task { await load() }
                    }
                    .disabled(offset + page.entries.count >= page.total || isLoading)
                }
            } else {
                ContentUnavailableView(
                    L10n.string("files.transfer_logs.empty"),
                    systemImage: "doc.text"
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .padding(20)
        .frame(width: 680, height: 480)
        .task { await load() }
    }

    private func load() async {
        isLoading = true
        errorMessage = nil
        do {
            page = try await model.loadFileTransferLogs(offset: offset, limit: pageSize)
        } catch {
            errorMessage = (error as? AppError)?.safeUserMessage ?? L10n.string("ui.07c3ca42af19db4f")
        }
        isLoading = false
    }
}
