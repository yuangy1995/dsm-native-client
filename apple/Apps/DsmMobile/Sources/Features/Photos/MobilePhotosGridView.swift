import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

/// Apple Photos 质感边到边 2pt 间距网格：支持按日分组或平铺、长按多选与触底自动翻页。
struct MobilePhotosGridView: View {
    let store: MobilePhotosStore
    let photos: [SynologyPhoto]
    let groupedByDate: Bool
    let hasMore: Bool
    let isLoadingMore: Bool
    let onSelectPhoto: (SynologyPhoto) -> Void
    let onLoadMore: () async -> Void

    @Environment(\.lsPalette) private var palette

    private var gridColumns: [GridItem] {
        Array(repeating: GridItem(.flexible(), spacing: 2), count: store.columns)
    }

    var body: some View {
        LazyVStack(alignment: .leading, spacing: 0, pinnedViews: []) {
            if groupedByDate {
                let sections = MobilePhotoSection.group(photos: photos, locale: L10n.locale)
                ForEach(sections) { section in
                    sectionHeader(title: section.title)
                    photoGrid(section.photos)
                }
            } else {
                photoGrid(photos)
            }

            if hasMore {
                HStack {
                    Spacer()
                    if isLoadingMore {
                        ProgressView()
                            .padding(.vertical, 16)
                    } else {
                        Color.clear
                            .frame(height: 1)
                            .task { await onLoadMore() }
                    }
                    Spacer()
                }
                .padding(.vertical, 8)
            }
        }
    }

    private func sectionHeader(title: String) -> some View {
        HStack {
            Text(title)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.primary)
            Spacer()
        }
        .padding(.horizontal, 14)
        .padding(.top, 14)
        .padding(.bottom, 6)
        .accessibilityAddTraits(.isHeader)
    }

    private func photoGrid(_ items: [SynologyPhoto]) -> some View {
        LazyVGrid(columns: gridColumns, spacing: 2) {
            ForEach(items) { photo in
                MobilePhotoGridCell(
                    store: store,
                    photo: photo,
                    isSelecting: store.selection.isSelecting,
                    isSelected: store.selection.contains(photo.id),
                    onTap: {
                        if store.selection.isSelecting {
                            store.selection.toggle(photo.id)
                        } else {
                            onSelectPhoto(photo)
                        }
                    },
                    onLongPress: {
                        let generator = UIImpactFeedbackGenerator(style: .medium)
                        generator.impactOccurred()
                        store.selection.enter(with: photo.id)
                    }
                )
            }
        }
    }
}

/// 单个正方形照片格子：零裁切错位，严格区分实况同心圆与视频底部时长渐变。
private struct MobilePhotoGridCell: View {
    let store: MobilePhotosStore
    let photo: SynologyPhoto
    let isSelecting: Bool
    let isSelected: Bool
    let onTap: () -> Void
    let onLongPress: () -> Void

    @State private var image: UIImage?
    @Environment(\.lsPalette) private var palette

    private var badge: MobilePhotoBadge {
        MobilePhotoBadge.classify(photo)
    }

    private var loadTaskID: String {
        "\(store.context.connectionRevision)-\(photo.id.unitID)-\(photo.thumbnail?.revision ?? "")"
    }

    var body: some View {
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
                            Image(systemName: photo.mediaType == "video" ? "film" : "photo")
                                .font(.callout)
                                .foregroundStyle(.tertiary)
                        }
                }
            }
            .clipped()
            .overlay(alignment: .topLeading) {
                if case .livePhoto = badge {
                    Image(systemName: "livephoto")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(.white)
                        .shadow(color: .black.opacity(0.55), radius: 2, y: 1)
                        .padding(6)
                        .accessibilityHidden(true)
                }
            }
            .overlay(alignment: .bottom) {
                if case .video(let duration) = badge {
                    LinearGradient(
                        colors: [.clear, Color.black.opacity(0.58)],
                        startPoint: .top,
                        endPoint: .bottom
                    )
                    .frame(height: 28)
                    .overlay(alignment: .bottomTrailing) {
                        if !duration.isEmpty {
                            Text(duration)
                                .font(.caption2.weight(.semibold))
                                .monospacedDigit()
                                .foregroundStyle(.white)
                                .shadow(color: .black.opacity(0.4), radius: 1, y: 1)
                                .padding(.horizontal, 6)
                                .padding(.bottom, 4)
                        } else {
                            Image(systemName: "play.fill")
                                .font(.system(size: 11, weight: .semibold))
                                .foregroundStyle(.white)
                                .shadow(color: .black.opacity(0.45), radius: 2, y: 1)
                                .padding(.horizontal, 6)
                                .padding(.bottom, 5)
                        }
                    }
                    .accessibilityHidden(true)
                }
            }
            .overlay {
                if isSelecting && isSelected {
                    Color.black.opacity(0.18)
                }
            }
            .overlay(alignment: .topTrailing) {
                if isSelecting {
                    selectionBadge
                        .padding(6)
                }
            }
            .contentShape(Rectangle())
            .onTapGesture(perform: onTap)
            .onLongPressGesture(minimumDuration: 0.35, perform: onLongPress)
            .task(id: loadTaskID) {
                image = await store.thumbnailImage(for: photo)
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(accessibilityTitle)
            .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
    }

    private var selectionBadge: some View {
        ZStack {
            Circle()
                .fill(isSelected ? palette.accent : Color.black.opacity(0.28))
                .frame(width: 24, height: 24)
            Circle()
                .strokeBorder(.white, lineWidth: 1.5)
                .frame(width: 24, height: 24)
            if isSelected {
                Image(systemName: "checkmark")
                    .font(.system(size: 11, weight: .bold))
                    .foregroundStyle(.white)
            }
        }
    }

    private var accessibilityTitle: String {
        switch badge {
        case .livePhoto:
            return L10n.string("ios.photos.a11y.live-photo", photo.filename)
        case .video(let duration) where !duration.isEmpty:
            return L10n.string("ios.photos.a11y.video-duration", photo.filename, duration)
        case .video:
            return L10n.string("ios.photos.a11y.video", photo.filename)
        case .none:
            return photo.filename
        }
    }
}
