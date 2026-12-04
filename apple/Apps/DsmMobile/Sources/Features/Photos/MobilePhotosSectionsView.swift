import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

// MARK: - 目录分类

struct MobilePhotosFoldersSectionView: View {
    let store: MobilePhotosStore
    let onSelectPhoto: (SynologyPhoto) -> Void
    let onCreateFolder: () -> Void
    let onRenameFolder: (SynologyPhotoCollection) -> Void

    @State private var showSortMenu = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.isLoadingFolders && store.subfolders.isEmpty && store.folderPhotos.isEmpty {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.folderErrorMessage, store.subfolders.isEmpty && store.folderPhotos.isEmpty {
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
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        folderToolbar
                        if store.subfolders.isEmpty && store.folderPhotos.isEmpty {
                            LSEmptyState(
                                systemImage: "folder",
                                title: L10n.string("ios.photos.folders.empty.title"),
                                message: L10n.string("ios.photos.folders.empty.message")
                            )
                            .padding(.top, 40)
                        } else {
                            if !store.subfolders.isEmpty {
                                subfolderGrid
                                    .padding(.horizontal, 14)
                                    .padding(.top, 10)
                                    .padding(.bottom, 14)
                            }
                            if !store.folderPhotos.isEmpty {
                                MobilePhotosGridView(
                                    store: store,
                                    photos: store.folderPhotos,
                                    groupedByDate: false,
                                    hasMore: store.folderHasMore,
                                    isLoadingMore: store.isLoadingMoreFolderPhotos,
                                    onSelectPhoto: onSelectPhoto,
                                    onLoadMore: { await store.loadMoreFolderPhotos() }
                                )
                            }
                        }
                    }
                    .padding(.bottom, store.selection.isSelecting ? 124 : 20)
                }
                .refreshable { await store.refreshActiveTab() }
            }
        }
    }

    private var folderToolbar: some View {
        HStack(spacing: 8) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 4) {
                    ForEach(Array(store.folderStack.enumerated()), id: \.offset) { index, folder in
                        if index > 0 {
                            Image(systemName: "chevron.right")
                                .font(.caption2.weight(.semibold))
                                .foregroundStyle(.tertiary)
                        }
                        Button {
                            Task { await store.navigateToFolder(at: index) }
                        } label: {
                            Text(index == 0 ? L10n.string("ios.photos.folders.root") : folder.name)
                                .font(.subheadline.weight(index == store.folderStack.count - 1 ? .semibold : .regular))
                                .foregroundStyle(index == store.folderStack.count - 1 ? .primary : .secondary)
                                .lineLimit(1)
                                .padding(.vertical, 6)
                                .padding(.horizontal, 4)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            Spacer(minLength: 4)

            if store.canCreateFolder {
                Button(action: onCreateFolder) {
                    Image(systemName: "folder.badge.plus")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(palette.accent)
                        .frame(width: 36, height: 36)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.photos.folder.create.title"))
            }

            Button {
                showSortMenu = true
            } label: {
                Image(systemName: "arrow.up.arrow.down")
                    .font(.system(size: 15, weight: .medium))
                    .foregroundStyle(.secondary)
                    .frame(width: 36, height: 36)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.photos.sort.title"))
            .lsPopover(isPresented: $showSortMenu, arrowEdge: .top) {
                VStack(alignment: .leading, spacing: 0) {
                    sortRow(field: .takenTime, titleKey: "ios.photos.sort.taken-time")
                    sortRow(field: .filename, titleKey: "ios.photos.sort.filename")
                    sortRow(field: .filesize, titleKey: "ios.photos.sort.filesize")
                    sortRow(field: .itemType, titleKey: "ios.photos.sort.type")
                    LSMenuDivider()
                    LSMenuRow(
                        title: L10n.string("ios.photos.sort.ascending"),
                        systemImage: "arrow.up",
                        isSelected: store.folderSort.direction == .ascending
                    ) {
                        showSortMenu = false
                        var next = store.folderSort
                        next.direction = .ascending
                        Task { await store.updateFolderSort(next) }
                    }
                    LSMenuRow(
                        title: L10n.string("ios.photos.sort.descending"),
                        systemImage: "arrow.down",
                        isSelected: store.folderSort.direction == .descending
                    ) {
                        showSortMenu = false
                        var next = store.folderSort
                        next.direction = .descending
                        Task { await store.updateFolderSort(next) }
                    }
                }
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 6)
        .background(palette.surface)
        .overlay(alignment: .bottom) {
            Rectangle().fill(palette.separator).frame(height: 1)
        }
    }

    private func sortRow(field: SynologyPhotoSort.Field, titleKey: String) -> some View {
        LSMenuRow(
            title: L10n.string(titleKey),
            systemImage: "line.3.horizontal.decrease",
            isSelected: store.folderSort.field == field
        ) {
            showSortMenu = false
            var next = store.folderSort
            next.field = field
            Task { await store.updateFolderSort(next) }
        }
    }

    private var subfolderGrid: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 150), spacing: 12)], spacing: 12) {
            ForEach(store.subfolders) { folder in
                MobilePhotoFolderCard(
                    folder: folder,
                    covers: store.folderCovers[folder.id] ?? [],
                    canRename: store.canCreateFolder,
                    onOpen: { Task { await store.openFolder(folder) } },
                    onRename: { onRenameFolder(folder) }
                )
            }
        }
    }
}

private struct MobilePhotoFolderCard: View {
    let folder: SynologyPhotoCollection
    let covers: [UIImage]
    let canRename: Bool
    let onOpen: () -> Void
    let onRename: () -> Void

    @State private var showMenu = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Color.clear
                .aspectRatio(1.3, contentMode: .fit)
                .overlay {
                    folderCoverView
                }
                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))

            HStack(spacing: 6) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(folder.name)
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    if let count = folder.itemCount {
                        Text(L10n.string("ios.photos.item-count", count))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                Spacer(minLength: 2)
                if canRename {
                    Button {
                        showMenu = true
                    } label: {
                        Image(systemName: "ellipsis")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.secondary)
                            .frame(width: 28, height: 28)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.common.more"))
                    .lsPopover(isPresented: $showMenu, arrowEdge: .top) {
                        LSMenuRow(title: L10n.string("ios.photos.action.rename"), systemImage: "pencil") {
                            showMenu = false
                            onRename()
                        }
                    }
                }
            }
            .padding(.horizontal, 4)
        }
        .padding(8)
        .lsCard(radius: 14)
        .contentShape(Rectangle())
        .onTapGesture(perform: onOpen)
    }

    @ViewBuilder
    private var folderCoverView: some View {
        if covers.count >= 4 {
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 1), GridItem(.flexible(), spacing: 1)], spacing: 1) {
                ForEach(0..<4, id: \.self) { index in
                    Color.clear
                        .aspectRatio(1, contentMode: .fit)
                        .overlay {
                            Image(uiImage: covers[index])
                                .resizable()
                                .scaledToFill()
                        }
                        .clipped()
                }
            }
        } else if let first = covers.first {
            Image(uiImage: first)
                .resizable()
                .scaledToFill()
        } else {
            palette.fill
                .overlay {
                    Image(systemName: "folder.fill")
                        .font(.system(size: 28))
                        .foregroundStyle(palette.accent.opacity(0.65))
                }
        }
    }
}

// MARK: - 相册分类

struct MobilePhotosAlbumsSectionView: View {
    let store: MobilePhotosStore
    let onSelectPhoto: (SynologyPhoto) -> Void
    let onCreateAlbum: () -> Void
    let onRenameAlbum: (SynologyPhotoCollection) -> Void
    let onDeleteAlbum: (SynologyPhotoCollection) -> Void

    @Environment(\.lsPalette) private var palette

    var body: some View {
        if let album = store.selectedAlbum {
            albumDetailView(album)
        } else {
            albumListView
        }
    }

    private var albumListView: some View {
        Group {
            if store.isLoadingAlbums && store.albums.isEmpty {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.albumsErrorMessage, store.albums.isEmpty {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.photos.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.photos.action.retry")) {
                        Task { await store.loadAlbums(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 200)
                }
            } else if store.albums.isEmpty {
                LSEmptyState(
                    systemImage: "rectangle.stack",
                    title: L10n.string("ios.photos.albums.empty.title"),
                    message: L10n.string("ios.photos.albums.empty.message")
                ) {
                    if store.canManageAlbums {
                        Button(L10n.string("ios.photos.album.create.title"), action: onCreateAlbum)
                            .buttonStyle(LSPrimaryButtonStyle())
                            .frame(maxWidth: 220)
                    }
                }
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        if store.canManageAlbums {
                            HStack {
                                Spacer()
                                Button(action: onCreateAlbum) {
                                    Label(L10n.string("ios.photos.album.create.title"), systemImage: "plus")
                                        .font(.subheadline.weight(.medium))
                                        .foregroundStyle(palette.accent)
                                        .padding(.horizontal, 12)
                                        .padding(.vertical, 6)
                                        .background(palette.surface, in: Capsule())
                                        .overlay(Capsule().strokeBorder(palette.stroke, lineWidth: 1))
                                }
                                .buttonStyle(.plain)
                            }
                            .padding(.horizontal, 14)
                            .padding(.top, 10)
                        }

                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 155), spacing: 12)], spacing: 14) {
                            ForEach(store.albums) { album in
                                MobilePhotoAlbumCard(
                                    store: store,
                                    album: album,
                                    isShared: store.isAlbumShared(album),
                                    canManage: store.canManageAlbums,
                                    onOpen: { Task { await store.openAlbum(album) } },
                                    onRename: { onRenameAlbum(album) },
                                    onDelete: { onDeleteAlbum(album) }
                                )
                            }
                        }
                        .padding(.horizontal, 14)
                        .padding(.top, store.canManageAlbums ? 0 : 12)
                        .padding(.bottom, 24)
                    }
                }
                .refreshable { await store.loadAlbums(silent: false) }
            }
        }
    }

    private func albumDetailView(_ album: SynologyPhotoCollection) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Button {
                    store.closeAlbum()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                            .font(.subheadline.weight(.semibold))
                        Text(L10n.string("ios.photos.tab.albums"))
                            .font(.subheadline)
                    }
                    .foregroundStyle(palette.accent)
                }
                .buttonStyle(.plain)

                Text(album.name)
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)

                Spacer()

                albumTypeBadge(album)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)
            .background(palette.surface)
            .overlay(alignment: .bottom) {
                Rectangle().fill(palette.separator).frame(height: 1)
            }

            if let sharing = store.albumSharing, sharing.access != .disabled {
                HStack(spacing: 8) {
                    Image(systemName: "link")
                        .font(.caption)
                        .foregroundStyle(palette.accent)
                    Text(sharingSummaryText(sharing))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    if let url = sharing.url {
                        Button {
                            UIPasteboard.general.string = url.absoluteString
                            store.context.toasts.show(L10n.string("ios.photos.toast.link-copied"), kind: .success)
                        } label: {
                            Text(L10n.string("ios.photos.shared.copy-link"))
                                .font(.caption.weight(.medium))
                                .foregroundStyle(palette.accent)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 8)
                .background(palette.surface)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(palette.separator).frame(height: 1)
                }
            }

            if let frozen = store.albumFrozen {
                HStack(spacing: 10) {
                    Image(systemName: "snowflake")
                        .foregroundStyle(palette.accent)
                    Text(L10n.string("ios.photos.album.frozen-notice"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button(L10n.string("ios.photos.album.unfreeze")) {
                        Task { await store.unfreezeAlbum(frozen) }
                    }
                    .font(.caption.weight(.semibold))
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

            if store.isLoadingAlbumPhotos && store.albumPhotos.isEmpty {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if store.albumPhotos.isEmpty {
                LSEmptyState(
                    systemImage: "photo.on.rectangle",
                    title: L10n.string("ios.photos.album.empty.title"),
                    message: L10n.string("ios.photos.album.empty.message")
                )
            } else {
                ScrollView {
                    MobilePhotosGridView(
                        store: store,
                        photos: store.albumPhotos,
                        groupedByDate: false,
                        hasMore: store.albumHasMore,
                        isLoadingMore: store.isLoadingAlbumPhotos,
                        onSelectPhoto: onSelectPhoto,
                        onLoadMore: { await store.loadMoreAlbumPhotos() }
                    )
                    .padding(.bottom, store.selection.isSelecting ? 124 : 20)
                }
                .refreshable { await store.loadAlbumItems(album, silent: false) }
            }
        }
    }

    @ViewBuilder
    private func albumTypeBadge(_ album: SynologyPhotoCollection) -> some View {
        if album.isFrozen {
            Text(L10n.string("ios.photos.album.badge.frozen"))
                .font(.caption2.weight(.medium))
                .foregroundStyle(.secondary)
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(palette.fill, in: Capsule())
        } else if album.isConditional {
            Text(L10n.string("ios.photos.album.badge.conditional"))
                .font(.caption2.weight(.medium))
                .foregroundStyle(palette.accent)
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(palette.accent.opacity(0.12), in: Capsule())
        }
    }

    private func sharingSummaryText(_ sharing: SynologyPhotoSharingState) -> String {
        let memberCount = sharing.members?.count ?? 0
        if memberCount > 0 {
            return L10n.string("ios.photos.album.sharing.members", memberCount)
        }
        return L10n.string("ios.photos.album.sharing.active")
    }
}

private struct MobilePhotoAlbumCard: View {
    let store: MobilePhotosStore
    let album: SynologyPhotoCollection
    let isShared: Bool
    let canManage: Bool
    let onOpen: () -> Void
    let onRename: () -> Void
    let onDelete: () -> Void

    @State private var cover: UIImage?
    @State private var showMenu = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Color.clear
                .aspectRatio(1, contentMode: .fit)
                .overlay {
                    if let cover {
                        Image(uiImage: cover)
                            .resizable()
                            .scaledToFill()
                    } else {
                        palette.fill
                            .overlay {
                                Image(systemName: "rectangle.stack")
                                    .font(.system(size: 28))
                                    .foregroundStyle(.tertiary)
                            }
                    }
                }
                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(alignment: .topLeading) {
                    if album.isFrozen || album.isConditional {
                        Text(L10n.string(album.isFrozen ? "ios.photos.album.badge.frozen" : "ios.photos.album.badge.conditional"))
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 3)
                            .background(Color.black.opacity(0.55), in: Capsule())
                            .padding(6)
                    }
                }
                .overlay(alignment: .topTrailing) {
                    if isShared {
                        HStack(spacing: 3) {
                            Image(systemName: "person.2.fill")
                                .font(.system(size: 9, weight: .semibold))
                            Text(L10n.string("ios.photos.album.badge.shared"))
                                .font(.caption2.weight(.semibold))
                        }
                        .foregroundStyle(.white)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 3)
                        .background(Color.black.opacity(0.55), in: Capsule())
                        .padding(6)
                    }
                }

            HStack(alignment: .top, spacing: 4) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(album.name)
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    if let count = album.itemCount {
                        Text(L10n.string("ios.photos.item-count", count))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                Spacer(minLength: 2)
                if canManage {
                    Button {
                        showMenu = true
                    } label: {
                        Image(systemName: "ellipsis")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.secondary)
                            .frame(width: 28, height: 28)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.common.more"))
                    .lsPopover(isPresented: $showMenu, arrowEdge: .top) {
                        VStack(alignment: .leading, spacing: 0) {
                            LSMenuRow(title: L10n.string("ios.photos.action.rename"), systemImage: "pencil") {
                                showMenu = false
                                onRename()
                            }
                            LSMenuDivider()
                            LSMenuRow(title: L10n.string("ios.photos.action.delete"), systemImage: "trash", role: .destructive) {
                                showMenu = false
                                onDelete()
                            }
                        }
                    }
                }
            }
            .padding(.horizontal, 2)
        }
        .padding(8)
        .lsCard(radius: 14)
        .contentShape(Rectangle())
        .onTapGesture(perform: onOpen)
        .task(id: "\(store.context.connectionRevision)-album-\(album.id)-\(album.thumbnail?.revision ?? "")") {
            cover = await store.albumThumbnailImage(for: album)
        }
    }
}

// MARK: - 人物与主题分类

struct MobilePhotosPeopleSectionView: View {
    let store: MobilePhotosStore
    let onSelectPhoto: (SynologyPhoto) -> Void

    @Environment(\.lsPalette) private var palette

    var body: some View {
        if let collection = store.selectedCategoryCollection {
            VStack(spacing: 0) {
                HStack(spacing: 10) {
                    Button {
                        store.closeCategoryCollection()
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: "chevron.left")
                                .font(.subheadline.weight(.semibold))
                            Text(L10n.string("ios.photos.tab.people"))
                                .font(.subheadline)
                        }
                        .foregroundStyle(palette.accent)
                    }
                    .buttonStyle(.plain)

                    Text(collection.name.isEmpty ? L10n.string("ios.photos.people.unnamed") : collection.name)
                        .font(.subheadline.weight(.semibold))
                        .lineLimit(1)

                    Spacer()
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 10)
                .background(palette.surface)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(palette.separator).frame(height: 1)
                }

                if store.isLoadingCategoryPhotos && store.categoryPhotos.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if store.categoryPhotos.isEmpty {
                    LSEmptyState(
                        systemImage: "person.crop.circle",
                        title: L10n.string("ios.photos.empty.title"),
                        message: L10n.string("ios.photos.empty.message")
                    )
                } else {
                    ScrollView {
                        MobilePhotosGridView(
                            store: store,
                            photos: store.categoryPhotos,
                            groupedByDate: true,
                            hasMore: store.categoryHasMore,
                            isLoadingMore: store.isLoadingCategoryPhotos,
                            onSelectPhoto: onSelectPhoto,
                            onLoadMore: { await store.loadMoreCategoryPhotos() }
                        )
                        .padding(.bottom, store.selection.isSelecting ? 124 : 20)
                    }
                }
            }
        } else {
            peopleAndThemesList
        }
    }

    private var peopleAndThemesList: some View {
        VStack(spacing: 0) {
            if store.availableCategories.contains(.person) && store.availableCategories.contains(.concept) {
                HStack(spacing: 8) {
                    ForEach(MobilePhotosPeopleSubtab.allCases) { subtab in
                        let selected = store.peopleSubtab == subtab
                        Button {
                            store.peopleSubtab = subtab
                        } label: {
                            Text(L10n.string(subtab.titleKey))
                                .font(.subheadline.weight(selected ? .semibold : .regular))
                                .foregroundStyle(selected ? .white : .primary)
                                .padding(.horizontal, 14)
                                .padding(.vertical, 7)
                                .background(selected ? palette.accent : palette.surface, in: Capsule())
                                .overlay(Capsule().strokeBorder(selected ? .clear : palette.stroke, lineWidth: 1))
                        }
                        .buttonStyle(.plain)
                    }
                    Spacer()
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 10)
            }

            let items = store.peopleSubtab == .people ? store.peopleItems : store.themeItems
            if store.isLoadingPeople && items.isEmpty {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.peopleErrorMessage, items.isEmpty {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.photos.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.photos.action.retry")) {
                        Task { await store.loadPeopleAndThemes(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 200)
                }
            } else if items.isEmpty {
                LSEmptyState(
                    systemImage: store.peopleSubtab == .people ? "person.2" : "sparkles.rectangle.stack",
                    title: L10n.string(store.peopleSubtab == .people ? "ios.photos.people.empty.title" : "ios.photos.themes.empty.title"),
                    message: L10n.string(store.peopleSubtab == .people ? "ios.photos.people.empty.message" : "ios.photos.themes.empty.message")
                )
            } else {
                ScrollView {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 108), spacing: 14)], spacing: 16) {
                        ForEach(items) { item in
                            MobilePhotoCategoryTile(
                                store: store,
                                item: item,
                                category: store.peopleSubtab.category,
                                isCircular: store.peopleSubtab == .people
                            ) {
                                Task { await store.openCategoryCollection(item, category: store.peopleSubtab.category) }
                            }
                        }
                    }
                    .padding(16)
                }
                .refreshable { await store.loadPeopleAndThemes(silent: false) }
            }
        }
    }
}

private struct MobilePhotoCategoryTile: View {
    let store: MobilePhotosStore
    let item: SynologyPhotoCollection
    let category: SynologyPhotoCategory
    let isCircular: Bool
    let onOpen: () -> Void

    @State private var image: UIImage?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Button(action: onOpen) {
            VStack(spacing: 8) {
                Color.clear
                    .aspectRatio(1, contentMode: .fit)
                    .overlay {
                        if let image {
                            Image(uiImage: image)
                                .resizable()
                                .scaledToFill()
                        } else {
                            palette.fill
                                .overlay {
                                    Image(systemName: isCircular ? "person.fill" : "tag.fill")
                                        .font(.title2)
                                        .foregroundStyle(.tertiary)
                                }
                        }
                    }
                    .clipShape(isCircular ? AnyShape(Circle()) : AnyShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))
                    .overlay {
                        if isCircular {
                            Circle().strokeBorder(palette.stroke, lineWidth: 1)
                        } else {
                            RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(palette.stroke, lineWidth: 1)
                        }
                    }

                VStack(spacing: 2) {
                    Text(item.name.isEmpty ? L10n.string("ios.photos.people.unnamed") : item.name)
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    if let count = item.itemCount {
                        Text(L10n.string("ios.photos.item-count", count))
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
            }
        }
        .buttonStyle(.plain)
        .task(id: "\(store.context.connectionRevision)-cat-\(category.rawValue)-\(item.id)-\(item.thumbnail?.revision ?? "")") {
            image = await store.categoryThumbnailImage(for: item, category: category)
        }
    }
}

// MARK: - 共享分类

struct MobilePhotosSharedSectionView: View {
    let store: MobilePhotosStore
    let onSelectPhoto: (SynologyPhoto) -> Void

    @Environment(\.lsPalette) private var palette

    var body: some View {
        if let entry = store.selectedSharedEntry {
            sharedDetailView(entry)
        } else {
            sharedListView
        }
    }

    private var sharedListView: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                sharedScopeChip(.withMe, titleKey: "ios.photos.shared.with-me")
                sharedScopeChip(.withOthers, titleKey: "ios.photos.shared.with-others")
                sharedScopeChip(.requests, titleKey: "ios.photos.shared.requests")
                Spacer()
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            if store.isLoadingShared && store.sharedEntries.isEmpty {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let error = store.sharedErrorMessage, store.sharedEntries.isEmpty {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.photos.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.photos.action.retry")) {
                        Task { await store.loadSharedEntries(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 200)
                }
            } else if store.sharedEntries.isEmpty {
                LSEmptyState(
                    systemImage: "person.2.wave.2",
                    title: L10n.string("ios.photos.shared.empty.title"),
                    message: L10n.string("ios.photos.shared.empty.message")
                )
            } else {
                ScrollView {
                    VStack(spacing: 10) {
                        ForEach(store.sharedEntries) { entry in
                            Button {
                                Task { await store.openSharedEntry(entry) }
                            } label: {
                                HStack(spacing: 12) {
                                    Image(systemName: entry.albumID != nil ? "rectangle.stack.person.crop" : "tray.and.arrow.down")
                                        .font(.system(size: 18, weight: .medium))
                                        .foregroundStyle(palette.accent)
                                        .frame(width: 40, height: 40)
                                        .background(palette.accent.opacity(0.1), in: RoundedRectangle(cornerRadius: 10, style: .continuous))

                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(entry.title)
                                            .font(.body.weight(.medium))
                                            .foregroundStyle(.primary)
                                            .lineLimit(1)
                                        if entry.url != nil {
                                            Text(L10n.string("ios.photos.shared.link-available"))
                                                .font(.caption)
                                                .foregroundStyle(.secondary)
                                        }
                                    }

                                    Spacer()

                                    if let url = entry.url {
                                        Button {
                                            UIPasteboard.general.string = url.absoluteString
                                            store.context.toasts.show(L10n.string("ios.photos.toast.link-copied"), kind: .success)
                                        } label: {
                                            Image(systemName: "doc.on.doc")
                                                .font(.subheadline)
                                                .foregroundStyle(palette.accent)
                                                .frame(width: 34, height: 34)
                                        }
                                        .buttonStyle(.plain)
                                        .accessibilityLabel(L10n.string("ios.photos.shared.copy-link"))
                                    }

                                    Image(systemName: "chevron.right")
                                        .font(.footnote.weight(.semibold))
                                        .foregroundStyle(.tertiary)
                                }
                                .padding(14)
                                .lsCard(radius: 14)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.horizontal, 14)
                    .padding(.bottom, 24)
                }
                .refreshable { await store.loadSharedEntries(silent: false) }
            }
        }
    }

    private func sharedScopeChip(_ scope: SynologyPhotoShareScope, titleKey: String) -> some View {
        let selected = store.sharedScope == scope
        return Button {
            Task { await store.switchSharedScope(scope) }
        } label: {
            Text(L10n.string(titleKey))
                .font(.subheadline.weight(selected ? .semibold : .regular))
                .foregroundStyle(selected ? .white : .primary)
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(selected ? palette.accent : palette.surface, in: Capsule())
                .overlay(Capsule().strokeBorder(selected ? .clear : palette.stroke, lineWidth: 1))
        }
        .buttonStyle(.plain)
    }

    private func sharedDetailView(_ entry: SynologyPhotoSharedEntry) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Button {
                    store.closeSharedEntry()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                            .font(.subheadline.weight(.semibold))
                        Text(L10n.string("ios.photos.tab.shared"))
                            .font(.subheadline)
                    }
                    .foregroundStyle(palette.accent)
                }
                .buttonStyle(.plain)

                Text(entry.title)
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)

                Spacer()
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)
            .background(palette.surface)
            .overlay(alignment: .bottom) {
                Rectangle().fill(palette.separator).frame(height: 1)
            }

            if entry.albumID != nil {
                if store.isLoadingSharedAlbum && store.sharedAlbumPhotos.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if store.sharedAlbumPhotos.isEmpty {
                    LSEmptyState(
                        systemImage: "photo.on.rectangle",
                        title: L10n.string("ios.photos.empty.title"),
                        message: L10n.string("ios.photos.empty.message")
                    )
                } else {
                    ScrollView {
                        MobilePhotosGridView(
                            store: store,
                            photos: store.sharedAlbumPhotos,
                            groupedByDate: false,
                            hasMore: store.sharedAlbumHasMore,
                            isLoadingMore: store.isLoadingSharedAlbum,
                            onSelectPhoto: onSelectPhoto,
                            onLoadMore: { await store.loadMoreSharedAlbumPhotos() }
                        )
                        .padding(.bottom, store.selection.isSelecting ? 124 : 20)
                    }
                }
            } else {
                ScrollView {
                    VStack(spacing: 16) {
                        LSFormSection(title: L10n.string("ios.photos.shared.request.detail")) {
                            LSValueRow(
                                systemImage: "text.alignleft",
                                label: L10n.string("ios.photos.shared.request.subject"),
                                value: store.selectedPhotoRequest?.settings.subject ?? entry.title,
                                showsChevron: false
                            )
                            if let path = store.selectedPhotoRequest?.settings.folderPath, !path.isEmpty {
                                LSValueRow(
                                    systemImage: "folder",
                                    label: L10n.string("ios.photos.shared.request.folder"),
                                    value: path,
                                    showsChevron: false
                                )
                            }
                            if let albumName = store.selectedPhotoRequest?.albumName, !albumName.isEmpty {
                                LSValueRow(
                                    systemImage: "rectangle.stack",
                                    label: L10n.string("ios.photos.tab.albums"),
                                    value: albumName,
                                    showsChevron: false
                                )
                            }
                        }

                        if let url = store.selectedPhotoRequest?.url ?? entry.url {
                            Button {
                                UIPasteboard.general.string = url.absoluteString
                                store.context.toasts.show(L10n.string("ios.photos.toast.link-copied"), kind: .success)
                            } label: {
                                Label(L10n.string("ios.photos.shared.copy-link"), systemImage: "link")
                            }
                            .buttonStyle(LSPrimaryButtonStyle())
                        }
                    }
                    .padding(16)
                }
            }
        }
    }
}
