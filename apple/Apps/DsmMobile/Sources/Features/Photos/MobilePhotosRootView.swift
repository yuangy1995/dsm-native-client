import DsmCore
import DsmLocalization
import PhotosUI
import SwiftUI

/// 照片模块根视图：对齐 Apple Photos 质感，包含下划线顶部分类栏、按需搜索、2–5 列直选、长按多选与居中弹窗。
struct MobilePhotosRootView: View {
    let context: MobileWorkspaceContext

    @State private var store: MobilePhotosStore
    @State private var showGridMenu = false
    @State private var showSpaceMenu = false
    @State private var pickerItems: [PhotosPickerItem] = []

    @State private var viewerSession: MobilePhotoViewerSession?
    @State private var addToAlbumTargets: [SynologyPhoto] = []
    @State private var showAddToAlbumDialog = false
    @State private var newAlbumInPickerName = ""

    @State private var showBatchDeleteConfirm = false
    @State private var showCreateFolderDialog = false
    @State private var createFolderName = ""
    @State private var showCreateAlbumDialog = false
    @State private var createAlbumName = ""

    @State private var renameTarget: MobilePhotoRenameTarget?
    @State private var renameDraft = ""
    @State private var deleteAlbumTarget: SynologyPhotoCollection?

    @State private var transferSession: MobilePhotoTransferSession?
    @State private var showMaintenanceDialog = false

    @Environment(\.lsPalette) private var palette

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobilePhotosStore(context: context))
    }

    var body: some View {
        VStack(spacing: 0) {
            topControlHeader
            if store.isSearchExpanded {
                searchBar
            }
            if let pending = store.pendingAlbumAttach {
                pendingAlbumAttachBanner(pending)
            }
            if store.isUploading, let progress = store.uploadProgressText {
                uploadProgressBar(progress)
            }

            contentArea
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .overlay(alignment: .bottom) {
            if store.selection.isSelecting {
                batchActionBar
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.easeOut(duration: 0.2), value: store.selection.isSelecting)
        .lsPageBackground()
        .task {
            await store.handleAppear()
        }
        .onChange(of: context.isVisible(.photos)) { _, visible in
            if visible {
                Task { await store.handleAppear() }
            }
        }
        .onChange(of: pickerItems) { _, items in
            guard !items.isEmpty else { return }
            let chosen = items
            pickerItems = []
            Task { await store.uploadPickerItems(chosen) }
        }
        .fullScreenCover(item: $viewerSession) { session in
            MobilePhotoViewerView(
                store: store,
                photos: store.activePhotos.isEmpty ? session.photos : store.activePhotos,
                initialPhotoID: session.initialID,
                onDismiss: { viewerSession = nil },
                onRequestAddToAlbum: { photo in
                    addToAlbumTargets = [photo]
                    newAlbumInPickerName = ""
                    showAddToAlbumDialog = true
                    Task { await store.loadAddableAlbums() }
                }
            )
        }
        .lsDialog(isPresented: $showAddToAlbumDialog) {
            addToAlbumDialog
        }
        .lsDialog(isPresented: $showBatchDeleteConfirm) {
            batchDeleteDialog
        }
        .lsDialog(isPresented: $showCreateFolderDialog) {
            createFolderDialog
        }
        .lsDialog(isPresented: $showCreateAlbumDialog) {
            createAlbumDialog
        }
        .lsDialog(item: $renameTarget) { target in
            renameDialog(target)
        }
        .lsDialog(item: $deleteAlbumTarget) { album in
            deleteAlbumDialog(album)
        }
        .lsDialog(item: $transferSession) { session in
            MobilePhotoFolderTransferDialog(
                store: store,
                session: session,
                onClose: { transferSession = nil }
            )
        }
        .lsDialog(isPresented: $showMaintenanceDialog) {
            maintenanceDialog
        }
    }

    // MARK: - 顶部下划线分类栏与右侧工具按钮

    private var topControlHeader: some View {
        HStack(spacing: 6) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 18) {
                    ForEach(MobilePhotosTab.allCases) { tab in
                        let selected = store.selectedTab == tab
                        Button {
                            Task { await store.switchTab(tab) }
                        } label: {
                            VStack(spacing: 8) {
                                Text(L10n.string(tab.titleKey))
                                    .font(.subheadline.weight(selected ? .semibold : .regular))
                                    .foregroundStyle(selected ? palette.accent : .secondary)
                                    .lineLimit(1)
                                Rectangle()
                                    .fill(selected ? palette.accent : .clear)
                                    .frame(height: 2.5)
                                    .clipShape(Capsule())
                            }
                            .padding(.top, 10)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(selected ? .isSelected : [])
                        .accessibilityIdentifier("photos.tab.\(tab.rawValue)")
                    }
                }
                .padding(.leading, 16)
                .padding(.trailing, 8)
            }

            HStack(spacing: 2) {
                if store.showsSpaceSwitcher {
                    Button {
                        showSpaceMenu = true
                    } label: {
                        HStack(spacing: 3) {
                            Text(L10n.string(store.selectedSpace == .personal ? "ios.photos.space.mine" : "ios.photos.space.shared"))
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                                .fixedSize()
                            Image(systemName: "chevron.down")
                                .font(.system(size: 9, weight: .bold))
                                .foregroundStyle(.secondary)
                        }
                        .padding(.horizontal, 9)
                        .frame(height: 28)
                        .background(palette.fill, in: Capsule())
                    }
                    .buttonStyle(.plain)
                    .padding(.trailing, 2)
                    .lsPopover(isPresented: $showSpaceMenu, arrowEdge: .top) {
                        VStack(alignment: .leading, spacing: 0) {
                            ForEach(store.availableSpaces, id: \.self) { space in
                                LSMenuRow(
                                    title: L10n.string(space == .personal ? "ios.photos.space.mine" : "ios.photos.space.shared"),
                                    systemImage: space == .personal ? "person" : "person.2",
                                    isSelected: store.selectedSpace == space
                                ) {
                                    showSpaceMenu = false
                                    Task { await store.switchSpace(space) }
                                }
                            }
                        }
                    }
                }

                Button {
                    withAnimation(.easeOut(duration: 0.2)) {
                        if store.isSearchExpanded {
                            Task { await store.clearSearch() }
                        } else {
                            store.isSearchExpanded = true
                        }
                    }
                } label: {
                    Image(systemName: store.isSearchExpanded ? "xmark" : "magnifyingglass")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(store.isSearchExpanded || !store.activeSearchKeyword.isEmpty ? palette.accent : .secondary)
                        .frame(width: 34, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.photos.search.toggle"))

                if store.canUpload {
                    PhotosPicker(
                        selection: $pickerItems,
                        maxSelectionCount: 50,
                        matching: .any(of: [.images, .videos]),
                        photoLibrary: .shared()
                    ) {
                        Image(systemName: "arrow.up.circle")
                            .font(.system(size: 17, weight: .medium))
                            .foregroundStyle(store.isUploading ? palette.accent : .secondary)
                            .frame(width: 34, height: 36)
                    }
                    .disabled(store.isUploading)
                    .accessibilityLabel(L10n.string("ios.photos.upload.title"))
                }

                Button {
                    showGridMenu = true
                } label: {
                    Image(systemName: "square.grid.2x2")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(.secondary)
                        .frame(width: 34, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.photos.grid.menu"))
                .lsPopover(isPresented: $showGridMenu, arrowEdge: .top) {
                    gridAndSettingsPopover
                }
            }
            .padding(.trailing, 10)
        }
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private var gridAndSettingsPopover: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(MobilePhotosColumnPreference.supportedColumns, id: \.self) { count in
                LSMenuRow(
                    title: L10n.string("ios.photos.grid.columns", count),
                    systemImage: gridIcon(for: count),
                    isSelected: store.columns == count
                ) {
                    store.columns = count
                    showGridMenu = false
                }
            }
            LSMenuDivider()
            LSMenuRow(
                title: L10n.string("ios.photos.maintenance.entry"),
                systemImage: "slider.horizontal.3"
            ) {
                showGridMenu = false
                showMaintenanceDialog = true
                Task { await store.loadMaintenanceInfo() }
            }
        }
    }

    private func gridIcon(for columns: Int) -> String {
        switch columns {
        case 2: "square.grid.2x2"
        case 3: "square.grid.3x3"
        case 4: "square.grid.4x3.fill"
        default: "rectangle.grid.3x2"
        }
    }

    private var searchBar: some View {
        HStack(spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                TextField(L10n.string("ios.photos.search.placeholder"), text: $store.searchText)
                    .font(.subheadline)
                    .submitLabel(.search)
                    .onSubmit {
                        Task { await store.submitSearch() }
                    }
                if !store.searchText.isEmpty {
                    Button {
                        store.searchText = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(.tertiary)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.form.clear"))
                }
            }
            .padding(.horizontal, 12)
            .frame(height: 38)
            .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))

            Button(L10n.string("ios.photos.search.submit")) {
                Task { await store.submitSearch() }
            }
            .font(.subheadline.weight(.medium))
            .foregroundStyle(palette.accent)
            .buttonStyle(.plain)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func pendingAlbumAttachBanner(_ pending: MobilePhotosPendingAlbumAttach) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "exclamationmark.circle.fill")
                .foregroundStyle(palette.accent)
            Text(L10n.string("ios.photos.upload.retry-attach.message", pending.uploadedPhotos.count, pending.albumName))
                .font(.caption)
                .foregroundStyle(.primary)
                .lineLimit(2)
            Spacer()
            Button(L10n.string("ios.photos.upload.retry-attach.action")) {
                Task { await store.retryPendingAlbumAttach() }
            }
            .font(.caption.weight(.semibold))
            .foregroundStyle(palette.accent)
            .buttonStyle(.plain)
            Button {
                store.pendingAlbumAttach = nil
            } label: {
                Image(systemName: "xmark")
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(.secondary)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.photos.viewer.close"))
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func uploadProgressBar(_ progress: String) -> some View {
        HStack(spacing: 10) {
            ProgressView()
                .controlSize(.small)
            Text(progress)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer()
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 8)
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    // MARK: - 主内容区

    @ViewBuilder
    private var contentArea: some View {
        if store.isInitialLoading && !store.accessLoaded {
            ProgressView()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.errorMessage, !store.accessLoaded {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.photos.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.photos.action.retry")) {
                    Task { await store.refreshActiveTab() }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else {
            switch store.selectedTab {
            case .timeline:
                timelineContent
            case .folders:
                MobilePhotosFoldersSectionView(
                    store: store,
                    onSelectPhoto: openViewer,
                    onCreateFolder: {
                        createFolderName = ""
                        showCreateFolderDialog = true
                    },
                    onRenameFolder: { folder in
                        renameDraft = folder.name
                        renameTarget = .folder(folder)
                    }
                )
            case .albums:
                MobilePhotosAlbumsSectionView(
                    store: store,
                    onSelectPhoto: openViewer,
                    onCreateAlbum: {
                        createAlbumName = ""
                        showCreateAlbumDialog = true
                    },
                    onRenameAlbum: { album in
                        renameDraft = album.name
                        renameTarget = .album(album)
                    },
                    onDeleteAlbum: { album in
                        deleteAlbumTarget = album
                    }
                )
            case .people:
                MobilePhotosPeopleSectionView(
                    store: store,
                    onSelectPhoto: openViewer
                )
            case .shared:
                MobilePhotosSharedSectionView(
                    store: store,
                    onSelectPhoto: openViewer
                )
            }
        }
    }

    @ViewBuilder
    private var timelineContent: some View {
        if store.isInitialLoading && store.timelinePhotos.isEmpty {
            ProgressView()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let error = store.errorMessage, store.timelinePhotos.isEmpty {
            LSEmptyState(
                systemImage: "exclamationmark.triangle",
                title: L10n.string("ios.photos.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.photos.action.retry")) {
                    Task { await store.refreshActiveTab() }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 200)
            }
        } else if store.timelinePhotos.isEmpty {
            LSEmptyState(
                systemImage: store.activeSearchKeyword.isEmpty ? "photo.on.rectangle" : "magnifyingglass",
                title: L10n.string(store.activeSearchKeyword.isEmpty ? "ios.photos.empty.title" : "ios.photos.search.empty.title"),
                message: L10n.string(store.activeSearchKeyword.isEmpty ? "ios.photos.empty.message" : "ios.photos.search.empty.message")
            ) {
                if !store.activeSearchKeyword.isEmpty {
                    Button(L10n.string("ios.photos.search.clear")) {
                        Task { await store.clearSearch() }
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            }
        } else {
            ScrollView {
                MobilePhotosGridView(
                    store: store,
                    photos: store.timelinePhotos,
                    groupedByDate: true,
                    hasMore: store.timelineHasMore,
                    isLoadingMore: store.isLoadingMoreTimeline,
                    onSelectPhoto: openViewer,
                    onLoadMore: { await store.loadMoreTimeline() }
                )
                .padding(.bottom, store.selection.isSelecting ? 124 : 20)
            }
            .refreshable { await store.refreshActiveTab() }
        }
    }

    // MARK: - 底部两行多选批量操作栏

    private var batchActionBar: some View {
        let allIDs = store.activePhotos.map(\.id)
        let barState = MobilePhotoBatchBarState(
            selection: store.selection,
            allPhotoIDs: allIDs,
            canManageAlbums: store.canManageAlbums,
            isFoldersTab: store.selectedTab == .folders,
            canTransferFiles: store.canTransferFiles,
            supportsRemoveFromAlbum: store.supportsCurrentTabRemoveFromAlbum,
            isMutating: store.isMutating
        )

        return VStack(spacing: 0) {
            Rectangle().fill(palette.separator).frame(height: 1)

            // 第一行：全选/全不选、已选数量、完成按钮
            HStack(spacing: 10) {
                Button {
                    if barState.allSelected {
                        store.selection.deselectAll()
                    } else {
                        store.selection.selectAll(allIDs)
                    }
                } label: {
                    Text(L10n.string(barState.selectToggleTitleKey))
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(palette.accent)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)

                Text(L10n.string("ios.photos.select.count", barState.selectedCount))
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.primary)
                    .lineLimit(1)

                Spacer()

                Button {
                    store.selection.exit()
                } label: {
                    Text(L10n.string("ios.photos.action.done"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(palette.accent)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                }
                .buttonStyle(.plain)
            }
            .padding(.horizontal, 14)
            .padding(.top, 8)
            .padding(.bottom, 6)

            // 第二行：等宽图标+文字批量操作按钮
            HStack(spacing: 6) {
                batchActionTile(
                    icon: "square.and.arrow.down",
                    title: L10n.string("ios.photos.action.save"),
                    isEnabled: barState.canSave
                ) {
                    let targets = store.selectedPhotos
                    Task { await store.saveToSystemPhotoLibrary(targets) }
                }

                if store.canManageAlbums {
                    batchActionTile(
                        icon: "rectangle.stack.badge.plus",
                        title: L10n.string("ios.photos.action.add-to-album"),
                        isEnabled: barState.canAddToAlbum
                    ) {
                        addToAlbumTargets = store.selectedPhotos
                        newAlbumInPickerName = ""
                        showAddToAlbumDialog = true
                        Task { await store.loadAddableAlbums() }
                    }
                }

                if store.selectedTab == .folders && store.canTransferFiles {
                    batchActionTile(
                        icon: "folder.badge.gearshape",
                        title: L10n.string("ios.photos.transfer.title"),
                        isEnabled: barState.canTransfer
                    ) {
                        transferSession = MobilePhotoTransferSession(photos: store.selectedPhotos, move: false)
                    }
                }

                if store.supportsCurrentTabRemoveFromAlbum {
                    batchActionTile(
                        icon: "minus.circle",
                        title: L10n.string("ios.photos.album.remove-items"),
                        isEnabled: barState.canRemoveFromAlbum
                    ) {
                        let targets = store.selectedPhotos
                        Task { await store.removePhotosFromCurrentAlbum(targets) }
                    }
                }

                batchActionTile(
                    icon: "trash",
                    title: L10n.string("ios.photos.action.delete"),
                    destructive: true,
                    isEnabled: barState.canDelete
                ) {
                    showBatchDeleteConfirm = true
                }
            }
            .padding(.horizontal, 10)
            .padding(.bottom, 10)
        }
        .background(palette.surface)
        .shadow(color: palette.shadow, radius: 12, y: -2)
    }

    private func batchActionTile(
        icon: String,
        title: String,
        destructive: Bool = false,
        isEnabled: Bool,
        action: @escaping () -> Void
    ) -> some View {
        let iconTint: Color = isEnabled ? (destructive ? palette.danger : palette.accent) : .secondary.opacity(0.5)
        let textTint: Color = isEnabled ? (destructive ? palette.danger : .primary) : .secondary.opacity(0.5)
        return Button(action: action) {
            VStack(spacing: 4) {
                Image(systemName: icon)
                    .font(.system(size: 19, weight: .medium))
                    .foregroundStyle(iconTint)
                Text(title)
                    .font(.caption2.weight(.medium))
                    .foregroundStyle(textTint)
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)
            }
            .frame(maxWidth: .infinity, minHeight: 46)
            .padding(.vertical, 4)
            .contentShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(!isEnabled)
        .accessibilityLabel(title)
    }

    // MARK: - 居中圆角弹窗

    private var addToAlbumDialog: some View {
        LSDialogCard(
            systemImage: "rectangle.stack.badge.plus",
            title: L10n.string("ios.photos.album.picker.title"),
            message: L10n.string("ios.photos.album.picker.message", addToAlbumTargets.count)
        ) {
            VStack(spacing: 12) {
                HStack(spacing: 8) {
                    LSDialogTextField(
                        placeholder: L10n.string("ios.photos.album.create.placeholder"),
                        text: $newAlbumInPickerName
                    )
                    Button(L10n.string("ios.photos.action.create")) {
                        let name = newAlbumInPickerName
                        let targets = addToAlbumTargets
                        Task {
                            if await store.createAlbum(named: name, photos: targets) != nil {
                                showAddToAlbumDialog = false
                                store.selection.exit()
                            }
                        }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(width: 72)
                    .disabled(newAlbumInPickerName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || store.isMutating)
                }

                if store.isLoadingAddableAlbums {
                    ProgressView()
                        .padding(.vertical, 16)
                } else if store.addableAlbums.isEmpty {
                    Text(L10n.string("ios.photos.album.picker.empty"))
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                        .padding(.vertical, 12)
                } else {
                    ScrollView {
                        VStack(spacing: 6) {
                            ForEach(store.addableAlbums) { album in
                                Button {
                                    let targets = addToAlbumTargets
                                    Task {
                                        if await store.addPhotos(targets, toAlbum: album) {
                                            showAddToAlbumDialog = false
                                        }
                                    }
                                } label: {
                                    HStack {
                                        Image(systemName: "rectangle.stack")
                                            .foregroundStyle(palette.accent)
                                        Text(album.name)
                                            .foregroundStyle(.primary)
                                            .lineLimit(1)
                                        Spacer()
                                        if let count = album.itemCount {
                                            Text(count.formatted())
                                                .font(.caption)
                                                .foregroundStyle(.secondary)
                                        }
                                    }
                                    .padding(.horizontal, 12)
                                    .frame(minHeight: 44)
                                    .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                    .frame(maxHeight: 220)
                }
            }
        } actions: {
            Button(L10n.string("ios.common.cancel")) {
                showAddToAlbumDialog = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private var batchDeleteDialog: some View {
        let targets = store.selectedPhotos
        return LSDialogCard(
            systemImage: "trash",
            tint: palette.danger,
            title: L10n.string("ios.photos.delete.confirm.title"),
            message: L10n.string("ios.photos.delete.confirm.batch-message", targets.count)
        ) {
            Button(role: .destructive) {
                showBatchDeleteConfirm = false
                Task { _ = await store.deletePhotos(targets) }
            } label: {
                Text(L10n.string("ios.photos.action.delete"))
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                showBatchDeleteConfirm = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private var createFolderDialog: some View {
        LSDialogCard(
            systemImage: "folder.badge.plus",
            title: L10n.string("ios.photos.folder.create.title")
        ) {
            LSDialogTextField(
                placeholder: L10n.string("ios.photos.folder.create.placeholder"),
                text: $createFolderName
            )
        } actions: {
            Button(L10n.string("ios.photos.action.create")) {
                let name = createFolderName
                Task {
                    if await store.createFolder(named: name) {
                        showCreateFolderDialog = false
                    }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(createFolderName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || store.isMutating)

            Button(L10n.string("ios.common.cancel")) {
                showCreateFolderDialog = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private var createAlbumDialog: some View {
        LSDialogCard(
            systemImage: "rectangle.stack.badge.plus",
            title: L10n.string("ios.photos.album.create.title")
        ) {
            LSDialogTextField(
                placeholder: L10n.string("ios.photos.album.create.placeholder"),
                text: $createAlbumName
            )
        } actions: {
            Button(L10n.string("ios.photos.action.create")) {
                let name = createAlbumName
                Task {
                    if await store.createAlbum(named: name) != nil {
                        showCreateAlbumDialog = false
                    }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(createAlbumName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || store.isMutating)

            Button(L10n.string("ios.common.cancel")) {
                showCreateAlbumDialog = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func renameDialog(_ target: MobilePhotoRenameTarget) -> some View {
        LSDialogCard(
            systemImage: "pencil",
            title: L10n.string("ios.photos.action.rename")
        ) {
            LSDialogTextField(
                placeholder: L10n.string("ios.photos.rename.placeholder"),
                text: $renameDraft
            )
        } actions: {
            Button(L10n.string("ios.photos.action.save-changes")) {
                let draft = renameDraft
                Task {
                    let ok: Bool
                    switch target {
                    case .folder(let folder):
                        ok = await store.renameFolder(folder, to: draft)
                    case .album(let album):
                        ok = await store.renameAlbum(album, to: draft)
                    }
                    if ok { renameTarget = nil }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(renameDraft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || store.isMutating)

            Button(L10n.string("ios.common.cancel")) {
                renameTarget = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func deleteAlbumDialog(_ album: SynologyPhotoCollection) -> some View {
        LSDialogCard(
            systemImage: "trash",
            tint: palette.danger,
            title: L10n.string("ios.photos.album.delete.title", album.name),
            message: L10n.string("ios.photos.album.delete.message")
        ) {
            Button(role: .destructive) {
                Task {
                    if await store.deleteAlbum(album) {
                        deleteAlbumTarget = nil
                    }
                }
            } label: {
                Text(L10n.string("ios.photos.action.delete"))
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                deleteAlbumTarget = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private var maintenanceDialog: some View {
        let localSize = ByteCountFormatter.string(fromByteCount: store.thumbnailCache.estimatedByteCount, countStyle: .file)
        return LSDialogCard(
            systemImage: "slider.horizontal.3",
            title: L10n.string("ios.photos.maintenance.title")
        ) {
            VStack(spacing: 10) {
                HStack {
                    Text(L10n.string("ios.photos.maintenance.local-cache"))
                        .font(.subheadline)
                    Spacer()
                    Text(localSize)
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                .padding(.horizontal, 12)
                .frame(minHeight: 42)
                .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))

                if store.isLoadingMaintenance {
                    ProgressView()
                        .padding(.vertical, 6)
                } else {
                    if let status = store.maintenanceStatus {
                        HStack {
                            Text(L10n.string("ios.photos.maintenance.reindex"))
                                .font(.subheadline)
                            Spacer()
                            if status.indexingCount > 0 {
                                Text(L10n.string("ios.photos.maintenance.pending", status.indexingCount))
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            } else {
                                Button(L10n.string("ios.photos.maintenance.start")) {
                                    Task { await store.startLibraryMaintenance(.reindex) }
                                }
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(palette.accent)
                                .buttonStyle(.plain)
                                .disabled(!status.canStart(.reindex) || store.isMutating)
                            }
                        }
                        .padding(.horizontal, 12)
                        .frame(minHeight: 42)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                    }

                    if let cache = store.conversionCache {
                        let serverSize = ByteCountFormatter.string(fromByteCount: cache.sizeBytes, countStyle: .file)
                        HStack {
                            Text(L10n.string("ios.photos.maintenance.server-cache"))
                                .font(.subheadline)
                            Spacer()
                            Text(serverSize)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            if cache.canClear {
                                Button(L10n.string("ios.photos.maintenance.clear")) {
                                    Task { await store.clearServerConversionCache() }
                                }
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(palette.accent)
                                .buttonStyle(.plain)
                                .disabled(store.isMutating)
                            }
                        }
                        .padding(.horizontal, 12)
                        .frame(minHeight: 42)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                    }
                }
            }
        } actions: {
            Button(L10n.string("ios.photos.maintenance.clear-local")) {
                store.clearLocalThumbnailCache()
            }
            .buttonStyle(LSPrimaryButtonStyle())

            Button(L10n.string("ios.photos.action.done")) {
                showMaintenanceDialog = false
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func openViewer(photo: SynologyPhoto) {
        let list = store.activePhotos
        viewerSession = MobilePhotoViewerSession(
            initialID: photo.id,
            photos: list.isEmpty ? [photo] : list
        )
    }
}

// MARK: - 辅助弹窗数据结构与目录移动/复制选择器

private struct MobilePhotoViewerSession: Identifiable {
    let id = UUID()
    let initialID: SynologyPhotoID
    let photos: [SynologyPhoto]
}

private enum MobilePhotoRenameTarget: Identifiable {
    case folder(SynologyPhotoCollection)
    case album(SynologyPhotoCollection)

    var id: String {
        switch self {
        case .folder(let folder): "folder-\(folder.id)"
        case .album(let album): "album-\(album.id)"
        }
    }
}

private struct MobilePhotoTransferSession: Identifiable {
    let id = UUID()
    let photos: [SynologyPhoto]
    let move: Bool
}

private struct MobilePhotoFolderTransferDialog: View {
    let store: MobilePhotosStore
    let session: MobilePhotoTransferSession
    let onClose: () -> Void

    @State private var isMove: Bool
    @State private var targetSpace: SynologyPhotoSpace
    @State private var stack: [SynologyPhotoCollection] = []
    @State private var children: [SynologyPhotoCollection] = []
    @State private var isLoading = true

    @Environment(\.lsPalette) private var palette

    init(store: MobilePhotosStore, session: MobilePhotoTransferSession, onClose: @escaping () -> Void) {
        self.store = store
        self.session = session
        self.onClose = onClose
        _isMove = State(initialValue: session.move)
        _targetSpace = State(initialValue: store.selectedSpace)
    }

    var body: some View {
        LSDialogCard(
            systemImage: "folder",
            title: L10n.string("ios.photos.transfer.title"),
            message: L10n.string("ios.photos.transfer.message", session.photos.count)
        ) {
            VStack(spacing: 12) {
                HStack(spacing: 8) {
                    modeButton(title: L10n.string("ios.photos.transfer.copy"), selected: !isMove) {
                        isMove = false
                    }
                    modeButton(title: L10n.string("ios.photos.transfer.move"), selected: isMove) {
                        isMove = true
                    }
                }

                if store.availableSpaces.count > 1 {
                    HStack(spacing: 8) {
                        ForEach(store.availableSpaces, id: \.self) { space in
                            modeButton(
                                title: L10n.string(space == .personal ? "ios.photos.space.mine" : "ios.photos.space.shared"),
                                selected: targetSpace == space
                            ) {
                                targetSpace = space
                                stack = []
                                Task { await loadFolder(parentID: nil) }
                            }
                        }
                    }
                }

                if stack.count > 1 {
                    HStack {
                        Button {
                            stack.removeLast()
                            Task { await loadFolder(parentID: stack.last?.id) }
                        } label: {
                            HStack(spacing: 4) {
                                Image(systemName: "chevron.left")
                                Text(stack.last?.name ?? L10n.string("ios.photos.folders.root"))
                                    .lineLimit(1)
                            }
                            .font(.caption.weight(.medium))
                            .foregroundStyle(palette.accent)
                        }
                        .buttonStyle(.plain)
                        Spacer()
                    }
                }

                if isLoading {
                    ProgressView()
                        .padding(.vertical, 16)
                } else if children.isEmpty {
                    Text(L10n.string("ios.photos.transfer.no-subfolders"))
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                        .padding(.vertical, 12)
                } else {
                    ScrollView {
                        VStack(spacing: 6) {
                            ForEach(children) { folder in
                                Button {
                                    Task { await loadFolder(parentID: folder.id) }
                                } label: {
                                    HStack {
                                        Image(systemName: "folder.fill")
                                            .foregroundStyle(palette.accent)
                                        Text(folder.name)
                                            .foregroundStyle(.primary)
                                            .lineLimit(1)
                                        Spacer()
                                        Image(systemName: "chevron.right")
                                            .font(.caption)
                                            .foregroundStyle(.tertiary)
                                    }
                                    .padding(.horizontal, 12)
                                    .frame(minHeight: 42)
                                    .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }
                    .frame(maxHeight: 190)
                }
            }
        } actions: {
            Button(L10n.string(isMove ? "ios.photos.transfer.move-here" : "ios.photos.transfer.copy-here")) {
                guard let destination = stack.last else { return }
                Task {
                    if await store.transferPhotos(session.photos, to: destination, move: isMove) {
                        onClose()
                    }
                }
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(stack.last == nil || store.isMutating)

            Button(L10n.string("ios.common.cancel"), action: onClose)
                .buttonStyle(LSSecondaryButtonStyle())
        }
        .task {
            await loadFolder(parentID: nil)
        }
    }

    private func modeButton(title: String, selected: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .font(.subheadline.weight(selected ? .semibold : .regular))
                .foregroundStyle(selected ? .white : .primary)
                .frame(maxWidth: .infinity, minHeight: 36)
                .background(selected ? palette.accent : palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private func loadFolder(parentID: Int?) async {
        isLoading = true
        defer { isLoading = false }
        do {
            let result = try await store.listFolders(in: targetSpace, parentID: parentID)
            if let existingIdx = stack.firstIndex(where: { $0.id == result.parent.id }) {
                stack = Array(stack.prefix(existingIdx + 1))
            } else {
                stack.append(result.parent)
            }
            children = result.children
        } catch {
            children = []
        }
    }
}
