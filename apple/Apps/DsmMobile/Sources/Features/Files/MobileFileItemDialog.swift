import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

/// 单文件／文件夹 `···` 居中圆角卡片弹窗：
/// - 顶排 3–4 个高频快捷卡片（下载 / 复制 / 移动 / 重命名）
/// - 中部柔和分组列表卡（详细信息 / 分享链接 / 收藏 / 压缩或解压 / 权限 / Office 副本编辑 / 恢复）
/// - 底部独立淡红删除区
struct MobileFileItemActionDialog: View {
    let item: FileItem
    let isFavorited: Bool
    let isInsideRecycleBin: Bool
    let onDownload: () -> Void
    let onCopy: () -> Void
    let onMove: () -> Void
    let onRename: () -> Void
    let onDetails: () -> Void
    let onShare: () -> Void
    let onToggleFavorite: () -> Void
    let onCompress: () -> Void
    let onExtract: () -> Void
    let onPermissions: () -> Void
    let onOfficeCopy: () -> Void
    let onRestore: () -> Void
    let onDelete: () -> Void

    @Environment(\.lsPalette) private var palette
    @Environment(\.lsDialogDismiss) private var dismissDialog

    private var canWrite: Bool {
        item.permissions?.canWrite != false && !isInsideRecycleBin
    }

    private var canDelete: Bool {
        item.permissions?.canDelete != false && item.path.split(separator: "/").count >= 2
    }

    var body: some View {
        VStack(spacing: 16) {
            header
            quickActionsRow
            secondaryListCard
            if canDelete {
                deleteButton
            }
        }
        .padding(18)
    }

    private var header: some View {
        HStack(spacing: 12) {
            Image(systemName: MobileFilesHelpers.iconName(for: item))
                .font(.system(size: 22, weight: .semibold))
                .foregroundStyle(item.isDirectory ? palette.accent : .secondary)
                .frame(width: 42, height: 42)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
            VStack(alignment: .leading, spacing: 3) {
                Text(item.name)
                    .font(.headline)
                    .lineLimit(2)
                Text(headerSubtitle)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
            Button {
                dismissDialog()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 13, weight: .bold))
                    .foregroundStyle(.secondary)
                    .frame(width: 30, height: 30)
                    .background(palette.fill, in: Circle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.files.action.close"))
        }
    }

    private var headerSubtitle: String {
        var parts: [String] = []
        if !item.isDirectory, let size = item.sizeBytes {
            parts.append(MobileFilesHelpers.formatBytes(size))
        }
        let date = MobileFilesHelpers.formatDate(item.times?.modifiedAt)
        if !date.isEmpty { parts.append(date) }
        return parts.isEmpty ? item.path : parts.joined(separator: " · ")
    }

    private var quickActionsRow: some View {
        HStack(spacing: 10) {
            if !item.isDirectory {
                quickActionCard(title: L10n.string("ios.files.action.download"), systemImage: "arrow.down.circle") {
                    dismissDialog()
                    onDownload()
                }
            }
            if !isInsideRecycleBin {
                quickActionCard(title: L10n.string("ios.files.action.copy"), systemImage: "doc.on.doc") {
                    dismissDialog()
                    onCopy()
                }
                if canWrite {
                    quickActionCard(title: L10n.string("ios.files.action.move"), systemImage: "folder.badge.gearshape") {
                        dismissDialog()
                        onMove()
                    }
                    quickActionCard(title: L10n.string("ios.files.action.rename"), systemImage: "pencil") {
                        dismissDialog()
                        onRename()
                    }
                }
            }
        }
    }

    private func quickActionCard(title: String, systemImage: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            VStack(spacing: 6) {
                Image(systemName: systemImage)
                    .font(.system(size: 18, weight: .medium))
                    .foregroundStyle(palette.accent)
                Text(title)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.primary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, minHeight: 62)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private var secondaryListCard: some View {
        VStack(spacing: 0) {
            if isInsideRecycleBin && !item.isDirectory {
                dialogRow(title: L10n.string("ios.files.action.restore"), systemImage: "arrow.uturn.backward") {
                    dismissDialog()
                    onRestore()
                }
                rowDivider
            }

            dialogRow(title: L10n.string("ios.files.action.details"), systemImage: "info.circle") {
                dismissDialog()
                onDetails()
            }

            if !isInsideRecycleBin {
                rowDivider
                dialogRow(title: L10n.string("ios.files.action.share-link"), systemImage: "link") {
                    dismissDialog()
                    onShare()
                }
            }

            if item.isDirectory && !isInsideRecycleBin {
                rowDivider
                dialogRow(
                    title: L10n.string(isFavorited ? "ios.files.action.unfavorite" : "ios.files.action.favorite"),
                    systemImage: isFavorited ? "star.slash" : "star"
                ) {
                    dismissDialog()
                    onToggleFavorite()
                }
            }

            if MobileFilesHelpers.isArchive(item) && !isInsideRecycleBin {
                rowDivider
                dialogRow(title: L10n.string("ios.files.action.browse-extract"), systemImage: "archivebox") {
                    dismissDialog()
                    onExtract()
                }
            } else if canWrite {
                rowDivider
                dialogRow(title: L10n.string("ios.files.action.compress"), systemImage: "doc.zipper") {
                    dismissDialog()
                    onCompress()
                }
            }

            if MobileFilesHelpers.isOfficeDocument(item) && !isInsideRecycleBin {
                rowDivider
                dialogRow(title: L10n.string("ios.files.action.office-copy"), systemImage: "doc.richtext") {
                    dismissDialog()
                    onOfficeCopy()
                }
            }

            rowDivider
            dialogRow(title: L10n.string("ios.files.action.permissions"), systemImage: "lock.shield") {
                dismissDialog()
                onPermissions()
            }
        }
        .background(palette.fill, in: RoundedRectangle(cornerRadius: 14, style: .continuous))
    }

    private func dialogRow(title: String, systemImage: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                Image(systemName: systemImage)
                    .font(.system(size: 16, weight: .medium))
                    .foregroundStyle(.secondary)
                    .frame(width: 22)
                Text(title)
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(.primary)
                Spacer()
                Image(systemName: "chevron.right")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.tertiary)
            }
            .padding(.horizontal, 14)
            .frame(minHeight: 44)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private var rowDivider: some View {
        Rectangle()
            .fill(palette.separator)
            .frame(height: 1)
            .padding(.leading, 48)
    }

    private var deleteButton: some View {
        Button(role: .destructive) {
            dismissDialog()
            onDelete()
        } label: {
            Label(L10n.string("ios.files.action.delete"), systemImage: "trash")
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(palette.danger)
                .frame(maxWidth: .infinity, minHeight: 46)
                .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
    }
}

/// 文件详细信息居中卡片弹窗（自动计算文件夹大小与小文件 MD5，支持权限摘要与一键复制路径）。
struct MobileFileDetailsDialog: View {
    private static let autoMD5MaxBytes: Int64 = 100 * 1_024 * 1_024

    let context: MobileWorkspaceContext
    let item: FileItem

    @Environment(\.lsPalette) private var palette
    @Environment(\.lsDialogDismiss) private var dismissDialog
    @State private var directorySummary: FileDirectorySizeSummary?
    @State private var isCalculatingSize = false
    @State private var sizeCalculationFailed = false
    @State private var md5Hash: String?
    @State private var isCalculatingMD5 = false
    @State private var md5CalculationFailed = false

    private var ownerDisplay: String? {
        let owner = item.owner?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let group = item.group?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !owner.isEmpty && !group.isEmpty && group != owner {
            return "\(owner) / \(group)"
        }
        return owner.isEmpty ? (group.isEmpty ? nil : group) : owner
    }

    private var permissionSummary: String? {
        guard let perm = item.permissions else { return nil }
        var capabilities: [String] = []
        if perm.canRead { capabilities.append(L10n.string("ios.files.details.perm.read")) }
        if perm.canWrite { capabilities.append(L10n.string("ios.files.details.perm.write")) }
        if perm.canDelete { capabilities.append(L10n.string("ios.files.details.perm.delete")) }
        var text = capabilities.joined(separator: " / ")
        if let mode = perm.posixMode {
            let octal = String(format: "%04o", mode)
            text = text.isEmpty ? octal : "\(text) (\(octal))"
        }
        return text.isEmpty ? nil : text
    }

    var body: some View {
        LSDialogCard(
            systemImage: MobileFilesHelpers.iconName(for: item),
            title: item.name
        ) {
            VStack(spacing: 10) {
                detailLine(label: L10n.string("ios.files.details.path"), value: item.path)
                if item.isDirectory {
                    if let summary = directorySummary {
                        detailLine(
                            label: L10n.string("ios.files.details.size"),
                            value: L10n.string(
                                "ios.files.details.folder-size-value",
                                MobileFilesHelpers.formatBytes(summary.totalBytes),
                                summary.fileCount,
                                summary.directoryCount
                            )
                        )
                    } else {
                        HStack {
                            Text(L10n.string("ios.files.details.size"))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            Spacer()
                            if isCalculatingSize {
                                ProgressView().controlSize(.small)
                            } else {
                                Button(L10n.string(sizeCalculationFailed ? "ios.files.action.retry" : "ios.files.details.calculate-size")) {
                                    Task { await calculateSize() }
                                }
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(palette.accent)
                            }
                        }
                    }
                } else {
                    detailLine(
                        label: L10n.string("ios.files.details.size"),
                        value: MobileFilesHelpers.formatBytes(item.sizeBytes)
                    )
                }
                if let modified = item.times?.modifiedAt {
                    detailLine(
                        label: L10n.string("ios.files.details.modified"),
                        value: MobileFilesHelpers.formatDate(modified)
                    )
                }
                if let ownerDisplay {
                    detailLine(label: L10n.string("ios.files.details.owner"), value: ownerDisplay)
                }
                if let permissionSummary {
                    detailLine(label: L10n.string("ios.files.details.permissions"), value: permissionSummary)
                }
                if !item.isDirectory {
                    md5Row
                }
            }
            .padding(14)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        } actions: {
            Button {
                UIPasteboard.general.string = item.path
                context.toasts.show(L10n.string("ios.files.details.toast.path-copied"))
            } label: {
                Label(L10n.string("ios.files.details.copy-path"), systemImage: "doc.on.doc")
            }
            .buttonStyle(LSPrimaryButtonStyle())

            Button {
                dismissDialog()
            } label: {
                Text(L10n.string("ios.files.action.close"))
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
        .task(id: item.id) {
            if item.isDirectory {
                await calculateSize()
            } else if let size = item.sizeBytes, size >= 0, size <= Self.autoMD5MaxBytes {
                await calculateMD5()
            }
        }
    }

    private var md5Row: some View {
        HStack(alignment: .top, spacing: 10) {
            Text(L10n.string("ios.files.details.md5"))
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            if let md5Hash {
                Button {
                    UIPasteboard.general.string = md5Hash
                    context.toasts.show(L10n.string("ios.files.details.toast.md5-copied"))
                } label: {
                    Text(md5Hash)
                        .font(.caption2.monospaced())
                        .foregroundStyle(.primary)
                        .multilineTextAlignment(.trailing)
                        .lineLimit(2)
                }
                .buttonStyle(.plain)
            } else if isCalculatingMD5 {
                ProgressView().controlSize(.small)
            } else {
                Button(L10n.string(md5CalculationFailed ? "ios.files.action.retry" : "ios.files.details.calculate-md5")) {
                    Task { await calculateMD5() }
                }
                .font(.caption.weight(.semibold))
                .foregroundStyle(palette.accent)
            }
        }
    }

    private func detailLine(label: String, value: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Text(value)
                .font(.caption.weight(.medium))
                .foregroundStyle(.primary)
                .multilineTextAlignment(.trailing)
        }
    }

    private func calculateSize() async {
        guard !isCalculatingSize else { return }
        isCalculatingSize = true
        sizeCalculationFailed = false
        defer { isCalculatingSize = false }
        do {
            directorySummary = try await context.files.calculateDirectorySize(path: item.path)
        } catch {
            if !(error is CancellationError) {
                sizeCalculationFailed = true
            }
        }
    }

    private func calculateMD5() async {
        guard !isCalculatingMD5 else { return }
        isCalculatingMD5 = true
        md5CalculationFailed = false
        defer { isCalculatingMD5 = false }
        do {
            md5Hash = try await context.files.fileMD5(remotePath: item.path)
        } catch {
            if !(error is CancellationError) {
                md5CalculationFailed = true
            }
        }
    }
}
