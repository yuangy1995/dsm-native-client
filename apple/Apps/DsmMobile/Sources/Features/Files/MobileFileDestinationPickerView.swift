import DsmCore
import DsmLocalization
import DsmNetwork
import SwiftUI

/// 统一复制／移动目标选择器：顶部提供横向多 NAS 切换条（当前设备、其他在线设备、已保存离线设备）。
/// 点击离线设备时静默连接并拉取目录；失败时内联展示“目标 NAS 不可用”。
struct MobileFileDestinationPickerView: View {
    let sourceContext: MobileWorkspaceContext
    let operation: FileCopyMoveOperation
    let items: [FileItem]
    let onConfirm: (_ targetProfileID: UUID, _ targetProfileName: String, _ destinationFolder: String) -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    @State private var selectedProfileID: UUID
    @State private var activeTargetContext: MobileWorkspaceContext?
    @State private var currentPath = "/"
    @State private var folders: [FileItem] = []
    @State private var isLoading = false
    @State private var isConnectingTarget = false
    @State private var inlineError: String?
    @State private var isNewFolderPresented = false
    @State private var newFolderName = ""
    @State private var isCreatingFolder = false

    init(
        sourceContext: MobileWorkspaceContext,
        operation: FileCopyMoveOperation,
        items: [FileItem],
        onConfirm: @escaping (_ targetProfileID: UUID, _ targetProfileName: String, _ destinationFolder: String) -> Void
    ) {
        self.sourceContext = sourceContext
        self.operation = operation
        self.items = items
        self.onConfirm = onConfirm
        _selectedProfileID = State(initialValue: sourceContext.id)
        _activeTargetContext = State(initialValue: sourceContext)
    }

    private var allProfiles: [NasProfile] {
        guard let session = sourceContext.session else { return [sourceContext.profile] }
        let profiles = session.profiles
        if profiles.contains(where: { $0.id == sourceContext.id }) {
            return profiles.sorted { lhs, rhs in
                if lhs.id == sourceContext.id { return true }
                if rhs.id == sourceContext.id { return false }
                let lhsOnline = session.isOnline(lhs)
                let rhsOnline = session.isOnline(rhs)
                if lhsOnline != rhsOnline { return lhsOnline }
                return lhs.displayName.localizedStandardCompare(rhs.displayName) == .orderedAscending
            }
        }
        return [sourceContext.profile] + profiles
    }

    private var selectedProfileName: String {
        activeTargetContext?.profile.displayName
            ?? allProfiles.first(where: { $0.id == selectedProfileID })?.displayName
            ?? sourceContext.profile.displayName
    }

    private var isCrossNas: Bool {
        selectedProfileID != sourceContext.id
    }

    static func isCrossNasBlockedForFoldersOnly(isCrossNas: Bool, items: [FileItem]) -> Bool {
        isCrossNas && !items.isEmpty && items.allSatisfy(\.isDirectory)
    }

    private var isCrossNasFoldersOnlyBlocked: Bool {
        Self.isCrossNasBlockedForFoldersOnly(isCrossNas: isCrossNas, items: items)
    }

    private var canConfirm: Bool {
        activeTargetContext != nil && !isConnectingTarget && inlineError == nil && currentPath != "/" && !isCrossNasFoldersOnlyBlocked
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                nasStrip
                if isCrossNasFoldersOnlyBlocked {
                    crossNasFoldersBlockedBanner
                }
                if currentPath != "/" {
                    breadcrumbBar
                }
                if let inlineError {
                    inlineErrorBanner(inlineError)
                }
                folderListArea
                bottomActionBar
            }
            .lsPageBackground()
            .navigationTitle(
                L10n.string(operation == .move ? "ios.files.picker.move.title" : "ios.files.picker.copy.title")
            )
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    Button(L10n.string("ios.common.cancel")) { dismiss() }
                }
                if canConfirm {
                    ToolbarItem(placement: .topBarTrailing) {
                        Button {
                            newFolderName = ""
                            isNewFolderPresented = true
                        } label: {
                            Image(systemName: "folder.badge.plus")
                        }
                        .accessibilityLabel(L10n.string("ios.files.action.new-folder"))
                    }
                }
            }
            .task {
                await loadFolders(path: "/")
            }
            .lsDialog(isPresented: $isNewFolderPresented) {
                LSDialogCard(
                    systemImage: "folder.badge.plus",
                    title: L10n.string("ios.files.new-folder.title")
                ) {
                    LSDialogTextField(
                        placeholder: L10n.string("ios.files.new-folder.placeholder"),
                        text: $newFolderName
                    )
                } actions: {
                    Button {
                        Task { await createFolderHere() }
                    } label: {
                        Text(L10n.string("ios.files.action.create"))
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .disabled(newFolderName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isCreatingFolder)

                    Button {
                        isNewFolderPresented = false
                    } label: {
                        Text(L10n.string("ios.common.cancel"))
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                }
            }
        }
    }

    private var nasStrip: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 10) {
                ForEach(allProfiles) { profile in
                    let isSelected = profile.id == selectedProfileID
                    let isOnline = profile.id == sourceContext.id || (sourceContext.session?.isOnline(profile) == true)
                    Button {
                        selectDevice(profile)
                    } label: {
                        HStack(spacing: 7) {
                            Circle()
                                .fill(isOnline ? palette.success : Color.secondary.opacity(0.45))
                                .frame(width: 8, height: 8)
                            Text(profile.displayName)
                                .font(.subheadline.weight(isSelected ? .semibold : .medium))
                                .lineLimit(1)
                            if profile.id == sourceContext.id {
                                Text(L10n.string("ios.files.picker.current-badge"))
                                    .font(.caption2.weight(.medium))
                                    .foregroundStyle(isSelected ? palette.accent : .secondary)
                            }
                        }
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .background(
                            isSelected ? palette.accent.opacity(0.14) : palette.surface,
                            in: Capsule()
                        )
                        .overlay(
                            Capsule().strokeBorder(isSelected ? palette.accent : palette.stroke, lineWidth: 1)
                        )
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.vertical, 10)
        }
        .background(palette.page)
    }

    private var breadcrumbBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                Button {
                    Task { await loadFolders(path: "/") }
                } label: {
                    Text(L10n.string("ios.files.section.shares"))
                        .font(.caption.weight(.medium))
                        .foregroundStyle(palette.accent)
                }
                .buttonStyle(.plain)

                ForEach(MobileFilesHelpers.breadcrumbs(for: currentPath)) { crumb in
                    Image(systemName: "chevron.right")
                        .font(.caption2)
                        .foregroundStyle(.tertiary)
                    Button {
                        Task { await loadFolders(path: crumb.path) }
                    } label: {
                        Text(crumb.title)
                            .font(.caption.weight(crumb.path == currentPath ? .semibold : .medium))
                            .foregroundStyle(crumb.path == currentPath ? .primary : palette.accent)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.bottom, 8)
        }
    }

    private var crossNasFoldersBlockedBanner: some View {
        HStack(spacing: 10) {
            Image(systemName: "info.circle.fill")
                .foregroundStyle(.orange)
            Text(L10n.string("ios.files.picker.cross-nas-folders-only-blocked"))
                .font(.footnote)
                .foregroundStyle(.primary)
            Spacer(minLength: 0)
        }
        .padding(12)
        .lsCard(radius: 12)
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.bottom, 8)
    }

    private func inlineErrorBanner(_ message: String) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "exclamationmark.triangle.fill")
                .foregroundStyle(palette.danger)
            Text(message)
                .font(.footnote)
                .foregroundStyle(.primary)
            Spacer(minLength: 8)
            Button(L10n.string("ios.files.action.retry")) {
                if let profile = allProfiles.first(where: { $0.id == selectedProfileID }) {
                    selectDevice(profile)
                }
            }
            .font(.footnote.weight(.semibold))
            .foregroundStyle(palette.accent)
        }
        .padding(12)
        .lsCard(radius: 12)
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.bottom, 8)
    }

    @ViewBuilder
    private var folderListArea: some View {
        if isConnectingTarget || isLoading {
            VStack(spacing: 12) {
                ProgressView()
                Text(
                    L10n.string(isConnectingTarget ? "ios.files.picker.connecting" : "ios.files.loading")
                )
                .font(.subheadline)
                .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if inlineError != nil && folders.isEmpty {
            LSEmptyState(
                systemImage: "externaldrive.badge.xmark",
                title: L10n.string("ios.files.picker.unavailable.title"),
                message: inlineError
            )
        } else if folders.isEmpty {
            LSEmptyState(
                systemImage: "folder",
                title: L10n.string("ios.files.picker.empty.title"),
                message: L10n.string("ios.files.picker.empty.message")
            )
        } else {
            ScrollView {
                VStack(spacing: 0) {
                    ForEach(Array(folders.enumerated()), id: \.element.id) { index, folder in
                        Button {
                            Task { await loadFolders(path: folder.path) }
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: "folder.fill")
                                    .font(.system(size: 20))
                                    .foregroundStyle(palette.accent)
                                    .frame(width: 28)
                                Text(folder.name)
                                    .font(.body)
                                    .foregroundStyle(.primary)
                                    .lineLimit(1)
                                Spacer(minLength: 8)
                                Image(systemName: "chevron.right")
                                    .font(.footnote.weight(.semibold))
                                    .foregroundStyle(.tertiary)
                            }
                            .padding(.horizontal, 16)
                            .frame(minHeight: LSMetrics.rowHeight)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        if index < folders.count - 1 {
                            Rectangle()
                                .fill(palette.separator)
                                .frame(height: 1)
                                .padding(.leading, 56)
                        }
                    }
                }
                .lsCard()
                .padding(.horizontal, LSMetrics.pagePadding)
                .padding(.vertical, 8)
            }
        }
    }

    private var bottomActionBar: some View {
        VStack(spacing: 8) {
            if isCrossNas && canConfirm {
                Text(L10n.string(operation == .move ? "ios.files.picker.cross-nas-move-hint" : "ios.files.picker.cross-nas-copy-hint"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
            }
            Button {
                onConfirm(selectedProfileID, selectedProfileName, currentPath)
                dismiss()
            } label: {
                Text(
                    canConfirm
                        ? L10n.string(
                            operation == .move ? "ios.files.picker.move.here" : "ios.files.picker.copy.here",
                            selectedProfileName,
                            currentPath
                        )
                        : L10n.string("ios.files.picker.choose-folder-first")
                )
                .lineLimit(1)
                .truncationMode(.middle)
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(!canConfirm)
        }
        .padding(LSMetrics.pagePadding)
        .background(palette.surface)
        .overlay(alignment: .top) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func selectDevice(_ profile: NasProfile) {
        selectedProfileID = profile.id
        currentPath = "/"
        folders = []
        inlineError = nil
        if profile.id == sourceContext.id {
            activeTargetContext = sourceContext
            Task { await loadFolders(path: "/") }
            return
        }
        if let online = sourceContext.session?.context(for: profile.id) {
            activeTargetContext = online
            Task { await loadFolders(path: "/") }
            return
        }
        activeTargetContext = nil
        isConnectingTarget = true
        Task {
            defer { isConnectingTarget = false }
            guard let session = sourceContext.session else {
                inlineError = L10n.string("ios.session.target-unavailable")
                return
            }
            do {
                let connected = try await session.connectSilently(profile.id)
                guard selectedProfileID == profile.id else { return }
                activeTargetContext = connected
                await loadFolders(path: "/")
            } catch {
                guard selectedProfileID == profile.id else { return }
                inlineError = L10n.string("ios.session.target-unavailable")
            }
        }
    }

    private func loadFolders(path: String) async {
        guard let target = activeTargetContext else { return }
        isLoading = true
        inlineError = nil
        defer { isLoading = false }
        do {
            let page: FilePage
            if path == "/" {
                page = try await target.files.listShares(offset: 0, limit: 200)
            } else {
                page = try await target.files.listFolder(
                    path: path,
                    offset: 0,
                    limit: 200,
                    options: FileListOptions(sortField: .name, sortDirection: .ascending, typeFilter: .folders)
                )
            }
            currentPath = path
            folders = page.items.filter { $0.isDirectory && !$0.isRecyclePath }
        } catch {
            inlineError = MobileFilesModel.userMessage(for: error)
        }
    }

    private func createFolderHere() async {
        guard let target = activeTargetContext, currentPath != "/" else { return }
        let name = newFolderName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        isCreatingFolder = true
        defer { isCreatingFolder = false }
        do {
            let outcome = try await target.files.createFolderResult(parentPath: currentPath, name: name)
            if outcome.result.status == .confirmedSuccess {
                isNewFolderPresented = false
                await loadFolders(path: currentPath)
            } else {
                inlineError = L10n.string("ios.files.error.create-folder")
            }
        } catch {
            inlineError = MobileFilesModel.userMessage(for: error)
        }
    }
}
