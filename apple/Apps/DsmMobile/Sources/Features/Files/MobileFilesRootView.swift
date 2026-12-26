import DsmCore
import DsmLocalization
import PhotosUI
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// 文件管理一级页面：
/// - 列表与 2/3/4 列网格直选菜单、名称/大小/时间/类型排序、按需展开搜索
/// - 长按进入多选（多选态点击仅切换勾选；切目录自动退出多选）+ 底部批量操作栏
/// - 网格卡片右上角 `···` 按钮按列数自适应尺寸（24/20/18pt）
/// - 统一跨 NAS 复制/移动选择器、全屏预览与编辑、分享/压缩/解压/权限子页面
struct MobileFilesRootView: View {
    let context: MobileWorkspaceContext

    @Environment(\.lsPalette) private var palette
    @State private var model: MobileFilesModel

    // 气泡菜单与弹窗状态
    @State private var isSectionMenuPresented = false
    @State private var isViewMenuPresented = false
    @State private var isMoreMenuPresented = false
    @State private var isAddMenuPresented = false
    @State private var actionDialogItem: FileItem?
    @State private var detailDialogItem: FileItem?
    @State private var isNewFolderPresented = false
    @State private var newFolderName = ""
    @State private var renamingItem: FileItem?
    @State private var renameText = ""
    @State private var deletingItems: [FileItem]?
    @State private var compressingItems: [FileItem]?
    @State private var compressName = ""
    @State private var compressPassword = ""
    @State private var disconnectingVFSProfile: FileVFSProfile?
    @State private var unmountingConnection: RemoteMountConnection?
    @State private var qrCodeShareLink: FileShareLink?
    @State private var editingShareLink: FileShareLink?
    @State private var editSharePassword = ""
    @State private var editShareRemovePassword = false
    @State private var editShareHasExpiry = false
    @State private var editShareExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
    @State private var isSubmittingShareEdit = false
    @State private var deletingShareLink: FileShareLink?

    // 全屏子页面、目标选择器、媒体预览与上传选择器
    @State private var secondaryRoute: MobileFileSecondaryRoute?
    @State private var destinationRequest: MobileFilesDestinationRequest?
    @State private var mediaViewerInitialItem: FileItem?
    @State private var isFileImporterPresented = false
    @State private var isPhotosPickerPresented = false
    @State private var selectedPhotoItems: [PhotosPickerItem] = []

    init(context: MobileWorkspaceContext) {
        self.context = context
        _model = State(initialValue: MobileFilesModel(context: context))
    }

    private var gridColumns: [GridItem] {
        Array(repeating: GridItem(.flexible(), spacing: 10), count: model.layout.columnCount)
    }

    private var showsFloatingAddButton: Bool {
        model.location.writableFolderPath != nil && !model.selection.isActive && !model.isShowingSearchResults
    }

    var body: some View {
        ZStack(alignment: .bottomTrailing) {
            VStack(spacing: 0) {
                topControlsBar
                if model.isSearchExpanded {
                    searchBar
                }
                if !breadcrumbs.isEmpty && !model.isShowingSearchResults {
                    breadcrumbBar
                }
                mainContentArea
                if model.selection.isActive {
                    batchActionBar
                }
            }

            if showsFloatingAddButton {
                floatingAddButton
                    .padding(.trailing, 18)
                    .padding(.bottom, 18)
            }
        }
        .lsPageBackground()
        .onAppear {
            model.onAppear()
        }
        .navigationDestination(item: $secondaryRoute) { route in
            secondaryDestinationView(route)
        }
        .fullScreenCover(item: $destinationRequest) { request in
            MobileFileDestinationPickerView(
                sourceContext: context,
                operation: request.operation,
                items: request.items
            ) { targetID, targetName, folder in
                model.performCopyOrMove(
                    items: request.items,
                    operation: request.operation,
                    targetProfileID: targetID,
                    targetProfileName: targetName,
                    destinationFolder: folder
                )
            }
        }
        .fullScreenCover(item: $mediaViewerInitialItem) { initial in
            let siblings = model.displayedItems.filter {
                let kind = PreviewKind.classify($0)
                return !$0.isDirectory && (kind == .image || kind == .video || kind == .audio)
            }
            MobileFileMediaViewer(
                context: context,
                mediaItems: siblings,
                initialItem: initial
            ) { item in
                model.enqueueDownloads(for: [item])
            }
        }
        .fileImporter(
            isPresented: $isFileImporterPresented,
            allowedContentTypes: [.item],
            allowsMultipleSelection: true
        ) { result in
            switch result {
            case .success(let urls):
                model.enqueueUploads(from: urls)
            case .failure:
                context.toasts.show(L10n.string("ios.files.error.upload-read"), kind: .error)
            }
        }
        .photosPicker(
            isPresented: $isPhotosPickerPresented,
            selection: $selectedPhotoItems,
            maxSelectionCount: 20,
            matching: .any(of: [.images, .videos])
        )
        .onChange(of: selectedPhotoItems) { _, picked in
            guard !picked.isEmpty else { return }
            let itemsToImport = picked
            selectedPhotoItems = []
            Task { await importSelectedPhotos(itemsToImport) }
        }
        .lsDialog(item: $actionDialogItem) { item in
            MobileFileItemActionDialog(
                item: item,
                isFavorited: model.isFavorited(item.path),
                isInsideRecycleBin: model.isInsideRecycleBin,
                onDownload: { model.enqueueDownloads(for: [item]) },
                onCopy: { destinationRequest = MobileFilesDestinationRequest(operation: .copy, items: [item]) },
                onMove: { destinationRequest = MobileFilesDestinationRequest(operation: .move, items: [item]) },
                onRename: {
                    renameText = item.name
                    renamingItem = item
                },
                onDetails: { detailDialogItem = item },
                onShare: { secondaryRoute = .shareLinks(item) },
                onToggleFavorite: { Task { await model.toggleFavorite(item: item) } },
                onCompress: {
                    compressName = "\(item.name).zip"
                    compressPassword = ""
                    compressingItems = [item]
                },
                onExtract: { secondaryRoute = .archiveBrowser(item) },
                onPermissions: { secondaryRoute = .permissions(item) },
                onRestore: { Task { await model.restoreFromRecycle(item: item) } },
                onDelete: { deletingItems = [item] }
            )
        }
        .lsDialog(item: $detailDialogItem) { item in
            MobileFileDetailsDialog(context: context, item: item)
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
                    let name = newFolderName
                    isNewFolderPresented = false
                    Task { _ = await model.createFolder(name: name) }
                } label: {
                    Text(L10n.string("ios.files.action.create"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(newFolderName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                Button {
                    isNewFolderPresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $renamingItem) { item in
            LSDialogCard(
                systemImage: "pencil",
                title: L10n.string("ios.files.rename.title")
            ) {
                LSDialogTextField(
                    placeholder: L10n.string("ios.files.rename.placeholder"),
                    text: $renameText
                )
            } actions: {
                Button {
                    let nextName = renameText
                    renamingItem = nil
                    Task { _ = await model.rename(item: item, newName: nextName) }
                } label: {
                    Text(L10n.string("ios.files.action.rename"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(renameText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || renameText == item.name)

                Button {
                    renamingItem = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(isPresented: Binding(get: { deletingItems != nil }, set: { if !$0 { deletingItems = nil } })) {
            if let targets = deletingItems {
                LSDialogCard(
                    systemImage: "trash",
                    tint: palette.danger,
                    title: L10n.string("ios.files.delete.title"),
                    message: targets.count == 1
                        ? L10n.string("ios.files.delete.message-one", targets[0].name)
                        : L10n.string("ios.files.delete.message-many", targets.count)
                ) {
                    Button(role: .destructive) {
                        deletingItems = nil
                        Task { await model.delete(items: targets) }
                    } label: {
                        Text(L10n.string("ios.files.action.delete"))
                    }
                    .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                    Button {
                        deletingItems = nil
                    } label: {
                        Text(L10n.string("ios.common.cancel"))
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                }
            }
        }
        .lsDialog(isPresented: Binding(get: { compressingItems != nil }, set: { if !$0 { compressingItems = nil } })) {
            if let targets = compressingItems {
                LSDialogCard(
                    systemImage: "doc.zipper",
                    title: L10n.string("ios.files.compress.title")
                ) {
                    VStack(spacing: 10) {
                        LSDialogTextField(
                            placeholder: L10n.string("ios.files.compress.name-placeholder"),
                            text: $compressName
                        )
                        LSDialogTextField(
                            placeholder: L10n.string("ios.files.compress.password-placeholder"),
                            text: $compressPassword,
                            isSecure: true
                        )
                    }
                } actions: {
                    Button {
                        let name = compressName
                        let pwd = compressPassword
                        compressingItems = nil
                        Task { _ = await model.compress(items: targets, archiveName: name, password: pwd) }
                    } label: {
                        Text(L10n.string("ios.files.action.compress"))
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .disabled(compressName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                    Button {
                        compressingItems = nil
                    } label: {
                        Text(L10n.string("ios.common.cancel"))
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                }
            }
        }
        .lsDialog(item: $model.transferPrompt) { prompt in
            LSDialogCard(
                systemImage: "antenna.radiowaves.left.and.right",
                tint: .orange,
                title: prompt.warning.title,
                message: prompt.warning.message
            ) {
                Button {
                    let confirm = prompt.onConfirm
                    model.transferPrompt = nil
                    confirm()
                } label: {
                    Text(prompt.warning.confirmButtonTitle)
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button {
                    let cancel = prompt.onCancel
                    model.transferPrompt = nil
                    cancel?()
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $disconnectingVFSProfile) { profile in
            LSDialogCard(
                systemImage: "cloud.slash",
                tint: palette.danger,
                title: L10n.string("ios.files.remote.disconnect.title"),
                message: L10n.string("ios.files.remote.disconnect.message", profile.alias)
            ) {
                Button(role: .destructive) {
                    disconnectingVFSProfile = nil
                    Task { await model.disconnectVFSProfile(profile) }
                } label: {
                    Text(L10n.string("ios.files.remote.disconnect"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    disconnectingVFSProfile = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $unmountingConnection) { connection in
            LSDialogCard(
                systemImage: "eject",
                tint: palette.danger,
                title: L10n.string("ios.files.remote.unmount.title"),
                message: L10n.string("ios.files.remote.unmount.message", connection.mountPoint)
            ) {
                Button(role: .destructive) {
                    unmountingConnection = nil
                    Task { await model.unmountRemoteMount(connection) }
                } label: {
                    Text(L10n.string("ios.files.remote.unmount"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    unmountingConnection = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $qrCodeShareLink) { link in
            MobileShareLinkQRCodeDialog(link: link) {
                UIPasteboard.general.string = link.url
                context.toasts.show(L10n.string("ios.files.share.toast.copied"))
            }
        }
        .lsDialog(item: $editingShareLink) { link in
            LSDialogCard(
                systemImage: "pencil",
                title: L10n.string("ios.files.share.edit.title"),
                message: link.name
            ) {
                VStack(spacing: 12) {
                    if link.hasPassword {
                        Toggle(L10n.string("ios.files.share.password.remove"), isOn: $editShareRemovePassword)
                            .tint(palette.accent)
                    }
                    if !editShareRemovePassword {
                        LSDialogTextField(
                            placeholder: L10n.string("ios.files.share.password.new-placeholder"),
                            text: $editSharePassword,
                            isSecure: true
                        )
                    }
                    Toggle(L10n.string("ios.files.share.expiry.toggle"), isOn: $editShareHasExpiry)
                        .tint(palette.accent)
                    if editShareHasExpiry {
                        DatePicker(
                            L10n.string("ios.files.share.expiry.date"),
                            selection: $editShareExpiryDate,
                            in: Date()...,
                            displayedComponents: .date
                        )
                    }
                }
            } actions: {
                Button {
                    Task { await submitGlobalShareEdit(link) }
                } label: {
                    Text(L10n.string("ios.files.action.save-changes"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isSubmittingShareEdit)

                Button {
                    editingShareLink = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deletingShareLink) { link in
            LSDialogCard(
                systemImage: "link.badge.minus",
                tint: palette.danger,
                title: L10n.string("ios.files.share.cancel.title"),
                message: L10n.string("ios.files.share.cancel.message")
            ) {
                Button(role: .destructive) {
                    deletingShareLink = nil
                    Task { _ = await model.deleteShareLink(link) }
                } label: {
                    Text(L10n.string("ios.files.share.cancel.confirm"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    deletingShareLink = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    // MARK: - 顶部紧凑控制栏

    private var topControlsBar: some View {
        let currentSection = model.location.activeSection
        return HStack(spacing: 8) {
            Button {
                isSectionMenuPresented = true
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: currentSection.systemImage)
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(palette.accent)
                    Text(currentSection.title)
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    Image(systemName: "chevron.down")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.secondary)
                }
                .padding(.horizontal, 12)
                .frame(height: 34)
                .background(palette.surface, in: Capsule())
                .overlay(Capsule().strokeBorder(palette.stroke, lineWidth: 1))
            }
            .buttonStyle(.plain)
            .lsPopover(isPresented: $isSectionMenuPresented, arrowEdge: .top) {
                sectionPopoverMenu
            }

            Spacer(minLength: 8)

            HStack(spacing: 8) {
                toolbarIconButton(
                    systemImage: model.isSearchExpanded ? "xmark" : "magnifyingglass",
                    label: L10n.string("ios.files.action.search"),
                    isActive: model.isSearchExpanded
                ) {
                    withAnimation(.easeOut(duration: 0.2)) {
                        model.toggleSearch()
                    }
                }

                toolbarIconButton(
                    systemImage: model.layout.systemImage,
                    label: L10n.string("ios.files.action.view-options")
                ) {
                    isViewMenuPresented = true
                }
                .lsPopover(isPresented: $isViewMenuPresented, arrowEdge: .top) {
                    viewAndSortPopoverMenu
                }

                toolbarIconButton(
                    systemImage: "ellipsis",
                    label: L10n.string("ios.common.more")
                ) {
                    isMoreMenuPresented = true
                }
                .lsPopover(isPresented: $isMoreMenuPresented, arrowEdge: .top) {
                    moreOptionsPopoverMenu
                }
            }
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.vertical, 8)
    }

    private var moreOptionsPopoverMenu: some View {
        VStack(spacing: 0) {
            LSMenuRow(
                title: L10n.string("ios.files.bg-tasks.title"),
                systemImage: "server.rack"
            ) {
                isMoreMenuPresented = false
                secondaryRoute = .backgroundTasks
            }
            LSMenuDivider()
            LSMenuRow(
                title: L10n.string("files.settings.title"),
                systemImage: "gearshape"
            ) {
                isMoreMenuPresented = false
                secondaryRoute = .fileStationSettings
            }
        }
    }

    private var sectionPopoverMenu: some View {
        VStack(spacing: 0) {
            ForEach(MobileFilesSection.allCases) { section in
                LSMenuRow(
                    title: section.title,
                    systemImage: section.systemImage,
                    isSelected: model.location.activeSection == section
                ) {
                    isSectionMenuPresented = false
                    model.selectSection(section)
                }
            }
        }
    }

    private var floatingAddButton: some View {
        Button {
            isAddMenuPresented = true
        } label: {
            Image(systemName: "plus")
                .font(.system(size: 22, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: 54, height: 54)
                .background(palette.accent, in: Circle())
                .shadow(color: palette.accent.opacity(0.32), radius: 10, y: 4)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(L10n.string("ios.files.action.add"))
        .lsPopover(isPresented: $isAddMenuPresented, arrowEdge: .bottom) {
            addPopoverMenu
        }
    }

    private func toolbarIconButton(
        systemImage: String,
        label: String,
        isActive: Bool = false,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            Image(systemName: systemImage)
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(isActive ? palette.accent : .primary)
                .frame(width: 34, height: 34)
                .background(palette.surface, in: Circle())
                .overlay(Circle().strokeBorder(isActive ? palette.accent : palette.stroke, lineWidth: 1))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(label)
    }

    private var viewAndSortPopoverMenu: some View {
        VStack(spacing: 0) {
            ForEach(MobileFilesLayout.allCases) { option in
                LSMenuRow(
                    title: option.title,
                    systemImage: option.systemImage,
                    isSelected: model.layout == option
                ) {
                    model.layout = option
                    isViewMenuPresented = false
                }
            }
            LSMenuDivider()
            ForEach(MobileFilesSortField.allCases) { field in
                LSMenuRow(
                    title: field.title,
                    systemImage: field.systemImage,
                    isSelected: model.sortField == field
                ) {
                    model.setSort(field: field)
                    isViewMenuPresented = false
                }
            }
            LSMenuDivider()
            LSMenuRow(
                title: L10n.string("ios.files.sort.ascending"),
                systemImage: "arrow.up",
                isSelected: model.sortDirection == .ascending
            ) {
                model.setSortDirection(.ascending)
                isViewMenuPresented = false
            }
            LSMenuRow(
                title: L10n.string("ios.files.sort.descending"),
                systemImage: "arrow.down",
                isSelected: model.sortDirection == .descending
            ) {
                model.setSortDirection(.descending)
                isViewMenuPresented = false
            }
        }
    }

    private var addPopoverMenu: some View {
        VStack(spacing: 0) {
            LSMenuRow(
                title: L10n.string("ios.files.action.new-folder"),
                systemImage: "folder.badge.plus"
            ) {
                isAddMenuPresented = false
                newFolderName = ""
                isNewFolderPresented = true
            }
            LSMenuDivider()
            LSMenuRow(
                title: L10n.string("ios.files.action.upload-files"),
                systemImage: "doc.badge.arrow.up"
            ) {
                isAddMenuPresented = false
                isFileImporterPresented = true
            }
            LSMenuRow(
                title: L10n.string("ios.files.action.upload-photos"),
                systemImage: "photo.badge.plus"
            ) {
                isAddMenuPresented = false
                isPhotosPickerPresented = true
            }
        }
    }

    // MARK: - 按需展开搜索栏

    private var searchBar: some View {
        VStack(spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .foregroundStyle(.secondary)
                TextField(L10n.string("ios.files.search.placeholder"), text: $model.searchText)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .submitLabel(.search)
                    .onSubmit { model.runSearch() }
                if !model.searchText.isEmpty {
                    Button {
                        model.searchText = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(.tertiary)
                    }
                    .buttonStyle(.plain)
                }
                Button(L10n.string("ios.files.action.search")) {
                    model.runSearch()
                }
                .font(.footnote.weight(.semibold))
                .foregroundStyle(palette.accent)
                .disabled(model.searchText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
            .padding(.horizontal, 12)
            .frame(minHeight: 42)
            .lsCard(radius: 12)

            HStack(spacing: 8) {
                Button {
                    model.searchContents.toggle()
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: model.searchContents ? "checkmark.circle.fill" : "circle")
                            .font(.caption)
                        Text(L10n.string("ios.files.search.include-contents"))
                            .font(.caption.weight(.medium))
                    }
                    .foregroundStyle(model.searchContents ? palette.accent : .secondary)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(palette.surface, in: Capsule())
                    .overlay(Capsule().strokeBorder(model.searchContents ? palette.accent : palette.stroke, lineWidth: 1))
                }
                .buttonStyle(.plain)
                Spacer()
                if model.searchIndexIncomplete {
                    Text(L10n.string("ios.files.search.index-incomplete"))
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                }
            }
        }
        .padding(.horizontal, LSMetrics.pagePadding)
        .padding(.bottom, 8)
    }

    // MARK: - 面包屑导航

    private var breadcrumbs: [MobileFilesBreadcrumb] {
        switch model.location {
        case .folder(let path):
            return MobileFilesHelpers.breadcrumbs(for: path)
        case .vfsFolder(let profile, let path):
            return MobileFilesHelpers.vfsBreadcrumbs(profile: profile, path: path)
        default:
            return []
        }
    }

    private var breadcrumbBar: some View {
        HStack(spacing: 8) {
            Button {
                model.navigateUp()
            } label: {
                Image(systemName: "arrow.up")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(palette.accent)
                    .frame(width: 26, height: 26)
                    .background(palette.surface, in: Circle())
                    .overlay(Circle().strokeBorder(palette.stroke, lineWidth: 1))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.files.action.parent-folder"))

            ScrollViewReader { proxy in
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        Button {
                            if case .vfsFolder = model.location {
                                model.selectSection(.remoteMounts)
                            } else {
                                model.selectSection(.shares)
                            }
                        } label: {
                            Text(
                                L10n.string(
                                    model.location.activeSection == .remoteMounts
                                        ? "ios.files.section.remote"
                                        : "ios.files.section.shares"
                                )
                            )
                            .font(.caption.weight(.medium))
                            .foregroundStyle(palette.accent)
                        }
                        .buttonStyle(.plain)

                        ForEach(breadcrumbs) { crumb in
                            let isLast = crumb.id == breadcrumbs.last?.id
                            Image(systemName: "chevron.right")
                                .font(.caption2)
                                .foregroundStyle(.tertiary)
                            Button {
                                if case .vfsFolder = model.location {
                                    model.openVFSFolder(crumb.path)
                                } else {
                                    model.openFolder(crumb.path, name: crumb.title)
                                }
                            } label: {
                                Text(crumb.title)
                                    .font(.caption.weight(isLast ? .semibold : .medium))
                                    .foregroundStyle(isLast ? .primary : palette.accent)
                                    .lineLimit(1)
                            }
                            .buttonStyle(.plain)
                            .disabled(isLast)
                            .id(crumb.id)
                        }
                    }
                    .padding(.trailing, LSMetrics.pagePadding)
                }
                .onAppear {
                    if let lastID = breadcrumbs.last?.id {
                        proxy.scrollTo(lastID, anchor: .trailing)
                    }
                }
                .onChange(of: breadcrumbs.map(\.id)) { _, ids in
                    if let lastID = ids.last {
                        withAnimation(.easeOut(duration: 0.2)) {
                            proxy.scrollTo(lastID, anchor: .trailing)
                        }
                    }
                }
            }
        }
        .padding(.leading, LSMetrics.pagePadding)
        .padding(.bottom, 8)
    }

    // MARK: - 主内容区（五态完备）

    @ViewBuilder
    private var mainContentArea: some View {
        if model.isSearching {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string("ios.files.search.searching"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if model.isShowingSearchResults {
            if let error = model.searchError {
                LSEmptyState(
                    systemImage: "magnifyingglass",
                    title: L10n.string("ios.files.search.failed"),
                    message: error
                ) {
                    Button(L10n.string("ios.files.action.retry")) { model.runSearch() }
                        .buttonStyle(LSPrimaryButtonStyle())
                }
            } else if model.displayedItems.isEmpty {
                LSEmptyState(
                    systemImage: "magnifyingglass",
                    title: L10n.string("ios.files.search.empty.title"),
                    message: L10n.string("ios.files.search.empty.message")
                )
            } else {
                fileCollectionView(model.displayedItems)
            }
        } else if model.isLoading && !hasAnyVisibleContent {
            VStack(spacing: 12) {
                ProgressView()
                Text(L10n.string("ios.files.loading"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = model.errorMessage, !hasAnyVisibleContent {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.files.load-failed.title"),
                message: error
            ) {
                Button(L10n.string("ios.files.action.retry")) {
                    model.loadCurrentLocation(forceReload: true)
                }
                .buttonStyle(LSPrimaryButtonStyle())
            }
        } else {
            switch model.location {
            case .favoritesList:
                favoritesContentView
            case .recentList:
                recentContentView
            case .remoteMountsList:
                remoteMountsContentView
            case .shareLinksList:
                shareLinksContentView
            case .recycleBinsList:
                recycleBinsContentView
            case .sharesRoot, .folder, .vfsFolder:
                if model.displayedItems.isEmpty {
                    LSEmptyState(
                        systemImage: "folder",
                        title: L10n.string("ios.files.empty.title"),
                        message: L10n.string("ios.files.empty.message")
                    )
                } else {
                    fileCollectionView(model.displayedItems)
                }
            }
        }
    }

    private var hasAnyVisibleContent: Bool {
        switch model.location {
        case .favoritesList: !model.favorites.isEmpty
        case .recentList: !model.recentLocations.isEmpty
        case .remoteMountsList: !model.remoteVirtualFolders.isEmpty || !model.remoteMountConnections.isEmpty || !model.vfsProfiles.isEmpty
        case .shareLinksList: !model.shareLinks.isEmpty
        case .recycleBinsList: !model.recycleLocations.isEmpty
        case .sharesRoot, .folder, .vfsFolder: !model.items.isEmpty
        }
    }

    // MARK: - 文件列表与 2/3/4 列网格

    private func fileCollectionView(_ items: [FileItem]) -> some View {
        ScrollView {
            if model.layout.isGrid {
                LazyVGrid(columns: gridColumns, spacing: 10) {
                    ForEach(items) { item in
                        gridCard(for: item)
                            .onAppear {
                                model.loadThumbnailIfNeeded(for: item)
                                model.loadMoreIfNeeded(currentItem: item)
                            }
                    }
                }
                .padding(.horizontal, LSMetrics.pagePadding)
                .padding(.vertical, 8)
            } else {
                LazyVStack(spacing: 0) {
                    ForEach(Array(items.enumerated()), id: \.element.id) { index, item in
                        listRow(for: item)
                            .onAppear {
                                model.loadThumbnailIfNeeded(for: item)
                                model.loadMoreIfNeeded(currentItem: item)
                            }
                        if index < items.count - 1 {
                            Rectangle()
                                .fill(palette.separator)
                                .frame(height: 1)
                                .padding(.leading, 64)
                        }
                    }
                }
                .lsCard()
                .padding(.horizontal, LSMetrics.pagePadding)
                .padding(.vertical, 8)
            }

            if model.isLoadingMore {
                ProgressView()
                    .padding(.vertical, 14)
            }

            if showsFloatingAddButton {
                Color.clear.frame(height: 82)
            }
        }
        .refreshable {
            await model.pullToRefresh()
        }
    }

    private func listRow(for item: FileItem) -> some View {
        let isSelected = model.selection.selectedPaths.contains(item.path)
        return HStack(spacing: 12) {
            if model.selection.isActive {
                Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 20))
                    .foregroundStyle(isSelected ? palette.accent : .secondary)
            }

            itemThumbnail(for: item, size: 40, radius: 9)

            VStack(alignment: .leading, spacing: 3) {
                Text(item.name)
                    .font(.body)
                    .foregroundStyle(.primary)
                    .lineLimit(1)
                Text(itemMetaSubtitle(for: item))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }

            Spacer(minLength: 8)

            if !model.selection.isActive {
                Button {
                    actionDialogItem = item
                } label: {
                    Image(systemName: "ellipsis")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(.secondary)
                        .frame(width: 34, height: 34)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.common.more"))
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(isSelected ? palette.accent.opacity(0.08) : .clear)
        .contentShape(Rectangle())
        .onTapGesture { handleItemTap(item) }
        .onLongPressGesture(minimumDuration: 0.4) {
            enterMultiSelect(item)
        }
    }

    private func gridCard(for item: FileItem) -> some View {
        let isSelected = model.selection.selectedPaths.contains(item.path)
        let menuSize = model.layout.gridMenuButtonSize
        let iconSize = model.layout.gridMenuIconSize

        return VStack(spacing: 6) {
            ZStack(alignment: .topTrailing) {
                GeometryReader { proxy in
                    let side = proxy.size.width
                    Group {
                        if let image = model.thumbnails[item.path] {
                            Image(uiImage: image)
                                .resizable()
                                .scaledToFill()
                                .frame(width: side, height: side)
                                .clipped()
                        } else {
                            ZStack {
                                palette.fill
                                Image(systemName: MobileFilesHelpers.iconName(for: item))
                                    .font(.system(size: max(22, side * 0.34), weight: .regular))
                                    .foregroundStyle(item.isDirectory ? palette.accent : .secondary)
                            }
                            .frame(width: side, height: side)
                        }
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .aspectRatio(1, contentMode: .fit)

                if model.selection.isActive {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: menuSize * 0.85, weight: .semibold))
                        .foregroundStyle(isSelected ? palette.accent : .white)
                        .background(
                            Circle()
                                .fill(isSelected ? palette.surface : Color.black.opacity(0.32))
                                .padding(2)
                        )
                        .padding(5)
                } else {
                    Button {
                        actionDialogItem = item
                    } label: {
                        Image(systemName: "ellipsis")
                            .font(.system(size: iconSize, weight: .bold))
                            .foregroundStyle(.primary)
                            .frame(width: menuSize, height: menuSize)
                            .background(palette.surface.opacity(0.92), in: Circle())
                            .overlay(Circle().strokeBorder(palette.stroke, lineWidth: 0.75))
                    }
                    .buttonStyle(.plain)
                    .padding(5)
                    .accessibilityLabel(L10n.string("ios.common.more"))
                }
            }

            Text(item.name)
                .font(model.layout == .grid4 ? .caption2.weight(.medium) : .caption.weight(.medium))
                .foregroundStyle(.primary)
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 2)
        }
        .padding(6)
        .background(
            isSelected ? palette.accent.opacity(0.10) : palette.surface,
            in: RoundedRectangle(cornerRadius: 14, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
                .strokeBorder(isSelected ? palette.accent : palette.stroke, lineWidth: isSelected ? 1.5 : 1)
        )
        .contentShape(Rectangle())
        .onTapGesture { handleItemTap(item) }
        .onLongPressGesture(minimumDuration: 0.4) {
            enterMultiSelect(item)
        }
    }

    @ViewBuilder
    private func itemThumbnail(for item: FileItem, size: CGFloat, radius: CGFloat) -> some View {
        if let image = model.thumbnails[item.path] {
            Image(uiImage: image)
                .resizable()
                .scaledToFill()
                .frame(width: size, height: size)
                .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
        } else {
            Image(systemName: MobileFilesHelpers.iconName(for: item))
                .font(.system(size: size * 0.48, weight: .medium))
                .foregroundStyle(item.isDirectory ? palette.accent : .secondary)
                .frame(width: size, height: size)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: radius, style: .continuous))
        }
    }

    private func itemMetaSubtitle(for item: FileItem) -> String {
        var parts: [String] = []
        if !item.isDirectory, let size = item.sizeBytes {
            parts.append(MobileFilesHelpers.formatBytes(size))
        }
        let date = MobileFilesHelpers.formatDate(item.times?.modifiedAt)
        if !date.isEmpty { parts.append(date) }
        return parts.isEmpty ? item.path : parts.joined(separator: " · ")
    }

    // MARK: - 收藏 / 最近 / 远程挂载 / 回收站视图

    private var favoritesContentView: some View {
        Group {
            if model.favorites.isEmpty {
                LSEmptyState(
                    systemImage: "star",
                    title: L10n.string("ios.files.favorites.empty.title"),
                    message: L10n.string("ios.files.favorites.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(Array(model.favorites.enumerated()), id: \.element.id) { index, fav in
                            HStack(spacing: 12) {
                                Button {
                                    model.openFolder(fav.path, name: fav.name)
                                } label: {
                                    HStack(spacing: 12) {
                                        Image(systemName: "folder.fill")
                                            .font(.system(size: 18, weight: .medium))
                                            .foregroundStyle(palette.accent)
                                            .frame(width: 34, height: 34)
                                            .background(palette.fill, in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                                        VStack(alignment: .leading, spacing: 2) {
                                            Text(fav.name)
                                                .font(.body)
                                                .foregroundStyle(.primary)
                                                .lineLimit(1)
                                            Text(fav.path)
                                                .font(.caption)
                                                .foregroundStyle(.secondary)
                                                .lineLimit(1)
                                                .truncationMode(.middle)
                                        }
                                        Spacer(minLength: 4)
                                    }
                                    .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)

                                Button {
                                    Task { await model.removeFavorite(fav) }
                                } label: {
                                    Image(systemName: "star.fill")
                                        .font(.system(size: 16, weight: .semibold))
                                        .foregroundStyle(.orange)
                                        .frame(width: 36, height: 36)
                                        .background(Color.orange.opacity(0.12), in: Circle())
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel(L10n.string("ios.files.action.unfavorite"))
                            }
                            .padding(.horizontal, 14)
                            .padding(.vertical, 10)
                            if index < model.favorites.count - 1 {
                                Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 60)
                            }
                        }
                    }
                    .lsCard()
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await model.pullToRefresh()
                }
            }
        }
    }

    private var recentContentView: some View {
        Group {
            if model.recentLocations.isEmpty {
                LSEmptyState(
                    systemImage: "clock.arrow.circlepath",
                    title: L10n.string("ios.files.recent.empty.title"),
                    message: L10n.string("ios.files.recent.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(Array(model.recentLocations.enumerated()), id: \.element.id) { index, recent in
                            Button {
                                model.openFolder(recent.path, name: recent.name)
                            } label: {
                                LSValueRow(systemImage: "folder", label: recent.name, value: recent.path)
                            }
                            .buttonStyle(.plain)
                            if index < model.recentLocations.count - 1 {
                                Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 52)
                            }
                        }
                    }
                    .lsCard()
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
    }

    private var remoteMountsContentView: some View {
        let managedMountPoints = Set(model.remoteMountConnections.map(\.mountPoint))
        let extraVirtualFolders = model.remoteVirtualFolders.filter { !managedMountPoints.contains($0.item.path) }
        return Group {
            if model.remoteMountConnections.isEmpty && extraVirtualFolders.isEmpty && model.vfsProfiles.isEmpty {
                LSEmptyState(
                    systemImage: "externaldrive.connected.to.line.below",
                    title: L10n.string("ios.files.remote.empty.title"),
                    message: L10n.string("ios.files.remote.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 16) {
                        if !model.remoteMountConnections.isEmpty || !extraVirtualFolders.isEmpty {
                            LSFormSection(title: L10n.string("ios.files.remote.mounted-folders")) {
                                ForEach(model.remoteMountConnections) { connection in
                                    remoteMountConnectionRow(connection)
                                }
                                ForEach(extraVirtualFolders) { folder in
                                    Button {
                                        model.openFolder(folder.item.path, name: folder.item.name)
                                    } label: {
                                        LSValueRow(
                                            systemImage: "externaldrive.fill",
                                            label: folder.item.name,
                                            value: folder.protocolType.rawValue.uppercased()
                                        )
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                        }
                        if !model.vfsProfiles.isEmpty {
                            LSFormSection(title: L10n.string("ios.files.remote.connections")) {
                                ForEach(model.vfsProfiles) { profile in
                                    vfsProfileRow(profile)
                                }
                            }
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await model.pullToRefresh()
                }
            }
        }
    }

    private func remoteMountConnectionRow(_ connection: RemoteMountConnection) -> some View {
        let displayName = (connection.mountPoint as NSString).lastPathComponent
        let isBusy = model.busyUnmountPoint == connection.mountPoint
        return HStack(spacing: 12) {
            Button {
                model.openFolder(connection.mountPoint, name: displayName.isEmpty ? connection.mountPoint : displayName)
            } label: {
                HStack(spacing: 12) {
                    Image(systemName: "externaldrive.fill")
                        .font(.system(size: 18, weight: .medium))
                        .foregroundStyle(palette.accent)
                        .frame(width: 28)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(displayName.isEmpty ? connection.mountPoint : displayName)
                            .font(.body)
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                        Text("\(connection.protocolType.rawValue.uppercased()) · \(connection.mountPoint)")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                    Spacer(minLength: 4)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if isBusy {
                ProgressView().controlSize(.small)
            } else {
                Button {
                    unmountingConnection = connection
                } label: {
                    Text(L10n.string("ios.files.remote.unmount"))
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 6)
                        .background(palette.dangerFill, in: Capsule())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
    }

    private func vfsProfileRow(_ profile: FileVFSProfile) -> some View {
        let isConnected = profile.state == .connected
        let isBusy = model.busyVFSProfileID == profile.id
        return HStack(spacing: 12) {
            Button {
                model.openVFSProfile(profile)
            } label: {
                HStack(spacing: 12) {
                    Image(systemName: isConnected ? "cloud.fill" : "cloud")
                        .font(.system(size: 18, weight: .medium))
                        .foregroundStyle(isConnected ? palette.accent : .secondary)
                        .frame(width: 28)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(profile.alias)
                            .font(.body)
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                        HStack(spacing: 6) {
                            Text(profile.protocolName)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            Text("·")
                                .font(.caption)
                                .foregroundStyle(.tertiary)
                            Text(
                                L10n.string(
                                    isConnected
                                        ? "ios.files.remote.status-connected"
                                        : "ios.files.remote.status-offline"
                                )
                            )
                            .font(.caption.weight(.medium))
                            .foregroundStyle(isConnected ? palette.success : .secondary)
                        }
                    }
                    Spacer(minLength: 4)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if isBusy {
                ProgressView().controlSize(.small)
            } else if profile.state == .connected {
                Button {
                    disconnectingVFSProfile = profile
                } label: {
                    Text(L10n.string("ios.files.remote.disconnect"))
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 6)
                        .background(palette.dangerFill, in: Capsule())
                }
                .buttonStyle(.plain)
            } else if profile.state == .disconnected {
                Button {
                    Task { await model.connectVFSProfile(profile) }
                } label: {
                    Text(L10n.string("ios.files.remote.connect"))
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(palette.accent)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 6)
                        .background(palette.accent.opacity(0.12), in: Capsule())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
    }

    private var shareLinksContentView: some View {
        Group {
            if model.shareLinks.isEmpty {
                LSEmptyState(
                    systemImage: "link",
                    title: L10n.string("ios.files.share.global.empty.title"),
                    message: L10n.string("ios.files.share.global.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 12) {
                        ForEach(model.shareLinks) { link in
                            MobileShareLinkCard(
                                link: link,
                                showPathHeader: true,
                                onCopy: {
                                    UIPasteboard.general.string = link.url
                                    context.toasts.show(L10n.string("ios.files.share.toast.copied"))
                                },
                                onShowQRCode: { qrCodeShareLink = link },
                                onEdit: { prepareGlobalShareEdit(link) },
                                onDelete: { deletingShareLink = link }
                            )
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await model.pullToRefresh()
                }
            }
        }
    }

    private func prepareGlobalShareEdit(_ link: FileShareLink) {
        editSharePassword = ""
        editShareRemovePassword = false
        editShareHasExpiry = link.expiresAt != nil
        editShareExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
        editingShareLink = link
    }

    private func submitGlobalShareEdit(_ link: FileShareLink) async {
        isSubmittingShareEdit = true
        defer { isSubmittingShareEdit = false }
        let passwordChange: FileShareLinkPasswordChange
        if editShareRemovePassword {
            passwordChange = .remove
        } else if !editSharePassword.isEmpty {
            passwordChange = .set(editSharePassword)
        } else {
            passwordChange = .keep
        }
        do {
            let expiry = editShareHasExpiry ? try MobileFileShareLinksView.calendarDate(from: editShareExpiryDate) : nil
            if await model.editShareLink(link, password: passwordChange, expiresOn: expiry) {
                editingShareLink = nil
            }
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    private var recycleBinsContentView: some View {
        Group {
            if model.recycleLocations.isEmpty {
                LSEmptyState(
                    systemImage: "trash",
                    title: L10n.string("ios.files.recycle.empty.title"),
                    message: L10n.string("ios.files.recycle.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(Array(model.recycleLocations.enumerated()), id: \.element.recyclePath) { index, loc in
                            Button {
                                model.openFolder(loc.recyclePath, name: loc.shareName)
                            } label: {
                                LSValueRow(systemImage: "trash", label: loc.shareName, value: loc.recyclePath)
                            }
                            .buttonStyle(.plain)
                            if index < model.recycleLocations.count - 1 {
                                Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 52)
                            }
                        }
                    }
                    .lsCard()
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
    }

    // MARK: - 底部多选批量操作栏

    private var batchActionBar: some View {
        let allPaths = model.displayedItems.map(\.path)
        let isAllSelected = !allPaths.isEmpty && Set(allPaths).isSubset(of: model.selection.selectedPaths)
        let selected = model.selectedItems
        let hasSelection = !selected.isEmpty

        return VStack(spacing: 10) {
            HStack {
                Button(L10n.string(isAllSelected ? "ios.files.selection.deselect-all" : "ios.files.selection.select-all")) {
                    model.selection.toggleSelectAll(availablePaths: allPaths)
                }
                .font(.subheadline.weight(.medium))
                .foregroundStyle(palette.accent)

                Spacer()

                Text(L10n.string("ios.files.selection.count", model.selection.count))
                    .font(.subheadline.weight(.semibold))

                Spacer()

                Button(L10n.string("ios.files.selection.done")) {
                    model.selection.exit()
                }
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(palette.accent)
            }

            HStack(spacing: 6) {
                batchButton(
                    title: L10n.string("ios.files.action.copy"),
                    systemImage: "doc.on.doc",
                    enabled: hasSelection && !model.isInsideRecycleBin
                ) {
                    destinationRequest = MobileFilesDestinationRequest(operation: .copy, items: selected)
                }
                batchButton(
                    title: L10n.string("ios.files.action.move"),
                    systemImage: "folder.badge.gearshape",
                    enabled: hasSelection && !model.isInsideRecycleBin
                ) {
                    destinationRequest = MobileFilesDestinationRequest(operation: .move, items: selected)
                }
                batchButton(
                    title: L10n.string("ios.files.action.compress"),
                    systemImage: "doc.zipper",
                    enabled: hasSelection && model.location.writableFolderPath != nil
                ) {
                    compressName = selected.count == 1 ? "\(selected[0].name).zip" : "Archive.zip"
                    compressPassword = ""
                    compressingItems = selected
                }
                batchButton(
                    title: L10n.string("ios.files.action.download"),
                    systemImage: "arrow.down.circle",
                    enabled: hasSelection && selected.contains { !($0.isDirectory && $0.isRecyclePath) }
                ) {
                    model.enqueueDownloads(for: selected)
                }
                batchButton(
                    title: L10n.string("ios.files.action.delete"),
                    systemImage: "trash",
                    tint: palette.danger,
                    enabled: hasSelection
                ) {
                    deletingItems = selected
                }
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(palette.surface)
        .overlay(alignment: .top) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func batchButton(
        title: String,
        systemImage: String,
        tint: Color? = nil,
        enabled: Bool,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            VStack(spacing: 4) {
                Image(systemName: systemImage)
                    .font(.system(size: 16, weight: .medium))
                Text(title)
                    .font(.caption2.weight(.medium))
                    .lineLimit(1)
            }
            .foregroundStyle(tint ?? palette.accent)
            .frame(maxWidth: .infinity, minHeight: 46)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            .opacity(enabled ? 1 : 0.4)
        }
        .buttonStyle(.plain)
        .disabled(!enabled)
    }

    // MARK: - 交互分派

    private func enterMultiSelect(_ item: FileItem) {
        let generator = UIImpactFeedbackGenerator(style: .medium)
        generator.impactOccurred()
        model.selection.enter(selecting: item.path)
    }

    private func handleItemTap(_ item: FileItem) {
        // 多选态下点击任何项只切换勾选，绝不进入文件夹或打开预览
        if model.selection.isActive {
            model.selection.toggle(item.path)
            return
        }
        if item.isDirectory {
            if case .vfsFolder = model.location {
                model.openVFSFolder(item.path)
            } else {
                model.openFolder(item.path, name: item.name)
            }
            return
        }
        openFilePreview(item)
    }

    private func openFilePreview(_ item: FileItem) {
        if MobileFilesHelpers.isArchive(item) {
            secondaryRoute = .archiveBrowser(item)
            return
        }
        if MobileFilesHelpers.isOfficeDocument(item) {
            secondaryRoute = .officePreview(item)
            return
        }
        switch PreviewKind.classify(item) {
        case .image, .video, .audio:
            mediaViewerInitialItem = item
        case .pdf:
            secondaryRoute = .pdfPreview(item)
        case .text:
            secondaryRoute = .textEditor(item)
        case .unsupported:
            actionDialogItem = item
        }
    }

    @ViewBuilder
    private func secondaryDestinationView(_ route: MobileFileSecondaryRoute) -> some View {
        switch route {
        case .shareLinks(let item):
            MobileFileShareLinksView(context: context, item: item)
        case .archiveBrowser(let item):
            MobileFileArchiveBrowserView(context: context, item: item) {
                context.invalidateFreshness(model.location.freshnessKey)
                model.loadCurrentLocation(forceReload: true)
            }
        case .permissions(let item):
            MobileFilePermissionsView(context: context, item: item)
        case .textEditor(let item):
            MobileFileTextEditorView(context: context, item: item) {
                context.invalidateFreshness(model.location.freshnessKey)
                model.loadCurrentLocation(forceReload: true)
            }
        case .pdfPreview(let item):
            MobileFilePDFPreviewView(context: context, item: item)
        case .officePreview(let item):
            MobileFileOfficePreviewView(context: context, item: item)
        case .fileStationSettings:
            MobileFileStationSettingsView(context: context)
        case .backgroundTasks:
            MobileFileBackgroundTasksView(context: context)
        }
    }

    private func importSelectedPhotos(_ items: [PhotosPickerItem]) async {
        let timestamp = Int(Date().timeIntervalSince1970)
        for (index, pickerItem) in items.enumerated() {
            guard let data = try? await pickerItem.loadTransferable(type: Data.self) else { continue }
            let ext = pickerItem.supportedContentTypes.first?.preferredFilenameExtension ?? "jpg"
            let name = "IMG_\(timestamp)_\(index + 1).\(ext)"
            model.enqueueUploadData(data, fileName: name)
        }
    }
}
