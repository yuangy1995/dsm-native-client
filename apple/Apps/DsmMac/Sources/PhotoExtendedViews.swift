import AppKit
import DsmCore
import DsmLocalization
import DsmPhotosFeature
import SwiftUI

/// 照片预览右侧详情侧栏：支持实时星级评分、描述编辑、标签与人物展示以及地理位置复制与地图跳转。
struct PhotoPreviewInfoSidebar: View {
    @Bindable var model: SynologyPhotosModel
    let photo: SynologyPhoto
    let onManageTags: () -> Void

    @State private var descriptionDraft = ""
    @State private var isEditingDescription = false

    private var canEditMetadata: Bool {
        model.managementFeatures.contains(.metadata)
            && model.canEditPhoto(photo)
            && !model.isManaging
            && model.pendingMutationID == nil
    }

    private var canEditTags: Bool {
        model.managementFeatures.contains(.tags)
            && model.canEditPhoto(photo)
            && !model.isManaging
            && model.pendingMutationID == nil
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text(photo.filename)
                    .font(.headline)
                    .textSelection(.enabled)

                ratingSection
                descriptionSection
                tagsSection
                peopleSection

                Divider()

                detailRow("photos.detail.taken", model.formattedPhotoDate(photo.takenAt, includesTime: true))
                detailRow("photos.detail.added", model.formattedPhotoDate(photo.indexedAt, includesTime: true))
                detailRow("photos.detail.size", photo.sizeBytes.formatted(.byteCount(style: .file).locale(L10n.locale)))
                detailRow("photos.detail.format", (photo.filename as NSString).pathExtension.uppercased())
                if let width = photo.width, let height = photo.height {
                    detailRow("photos.detail.resolution", L10n.string("photos.media.dimensions", width, height))
                }
                if let duration = photo.duration {
                    detailRow(
                        "photos.detail.duration",
                        L10n.string("photos.seconds", duration.formatted(.number.precision(.fractionLength(1)).locale(L10n.locale)))
                    )
                }

                if hasCameraInfo {
                    Divider()
                    detailRow("photos.detail.camera", photo.camera)
                    detailRow("photos.detail.lens", photo.lens)
                    detailRow("photos.detail.aperture", photo.aperture)
                    detailRow("photos.detail.shutter", photo.exposureTime)
                    detailRow("photos.detail.focal", photo.focalLength)
                    detailRow("photos.detail.iso", photo.iso)
                }

                locationSection
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding()
        }
        .frame(width: 296)
        .background(MacGlassSurface(role: .content))
        .onChange(of: photo.id, initial: true) { _, _ in
            descriptionDraft = photo.description ?? ""
            isEditingDescription = false
        }
        .onChange(of: photo.description) { _, updated in
            if !isEditingDescription {
                descriptionDraft = updated ?? ""
            }
        }
    }

    private var hasCameraInfo: Bool {
        [photo.camera, photo.lens, photo.aperture, photo.exposureTime, photo.focalLength, photo.iso]
            .contains { $0?.isEmpty == false }
    }

    private var ratingSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(L10n.string("photos.detail.rating"))
                .font(.caption)
                .foregroundStyle(.secondary)
            HStack(spacing: 4) {
                let currentRating = photo.rating ?? 0
                ForEach(1...5, id: \.self) { star in
                    Button {
                        let nextRating = (currentRating == star) ? 0 : star
                        model.submitMutation(.edit([photo], .rating(nextRating)))
                    } label: {
                        Image(systemName: star <= currentRating ? "star.fill" : "star")
                            .font(.system(size: 15))
                            .foregroundStyle(star <= currentRating ? Color.orange : Color.secondary)
                    }
                    .buttonStyle(.plain)
                    .disabled(!canEditMetadata)
                    .help(L10n.string("photos.stars", star))
                }
                if (photo.rating ?? 0) > 0, canEditMetadata {
                    Button {
                        model.submitMutation(.edit([photo], .rating(0)))
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .padding(.leading, 4)
                    .help(L10n.string("photos.detail.clearRating"))
                }
            }
        }
    }

    private var descriptionSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(L10n.string("photos.detail.description"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                if canEditMetadata && !isEditingDescription {
                    Button(L10n.string("photos.detail.edit")) {
                        descriptionDraft = photo.description ?? ""
                        isEditingDescription = true
                    }
                    .buttonStyle(.link)
                    .font(.caption)
                }
            }
            if isEditingDescription {
                TextField(L10n.string("photos.detail.descriptionPlaceholder"), text: $descriptionDraft, axis: .vertical)
                    .textFieldStyle(.roundedBorder)
                    .lineLimit(2...5)
                HStack(spacing: 8) {
                    Button(L10n.string("photos.detail.save")) {
                        model.submitMutation(.edit([photo], .description(descriptionDraft)))
                        isEditingDescription = false
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.small)
                    .disabled(!canEditMetadata)
                    Button(L10n.string("photos.delete.cancel")) {
                        descriptionDraft = photo.description ?? ""
                        isEditingDescription = false
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                }
            } else if let text = photo.description, !text.isEmpty {
                Text(text)
                    .font(.callout)
                    .textSelection(.enabled)
            } else {
                Text(L10n.string("photos.detail.descriptionEmpty"))
                    .font(.caption)
                    .foregroundStyle(.tertiary)
            }
        }
    }

    private var tagsSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(L10n.string("photos.detail.tags"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                if canEditTags {
                    Button(L10n.string("photos.detail.manageTags"), action: onManageTags)
                        .buttonStyle(.link)
                        .font(.caption)
                }
            }
            let tags = photo.tags ?? []
            if tags.isEmpty {
                Text(L10n.string("photos.detail.tagsEmpty"))
                    .font(.caption)
                    .foregroundStyle(.tertiary)
            } else {
                PhotoChipFlowLayout(spacing: 6) {
                    ForEach(tags) { tag in
                        HStack(spacing: 4) {
                            Image(systemName: "tag.fill")
                                .font(.system(size: 9))
                            Text(tag.name)
                                .font(.caption)
                                .lineLimit(1)
                        }
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(Color.accentColor.opacity(0.12), in: Capsule())
                    }
                }
            }
        }
    }

    @ViewBuilder
    private var peopleSection: some View {
        if let people = photo.people, !people.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Text(L10n.string("photos.detail.people"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                PhotoChipFlowLayout(spacing: 6) {
                    ForEach(people) { person in
                        let display = person.name.isEmpty ? L10n.string("photos.people.unnamed") : person.name
                        HStack(spacing: 4) {
                            Image(systemName: "person.fill")
                                .font(.system(size: 9))
                            Text(display)
                                .font(.caption)
                                .lineLimit(1)
                        }
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(Color.primary.opacity(0.08), in: Capsule())
                    }
                }
            }
        }
    }

    @ViewBuilder
    private var locationSection: some View {
        if !photo.addressComponents.isEmpty || (photo.latitude != nil && photo.longitude != nil) {
            Divider()
            if !photo.addressComponents.isEmpty {
                detailRow("photos.detail.location", locationText(photo.addressComponents))
            }
            if let latitude = photo.latitude, let longitude = photo.longitude {
                let coords = L10n.string(
                    "photos.coordinates",
                    latitude.formatted(.number.precision(.fractionLength(5)).locale(L10n.locale)),
                    longitude.formatted(.number.precision(.fractionLength(5)).locale(L10n.locale))
                )
                detailRow("photos.detail.coordinates", coords)
                HStack(spacing: 8) {
                    Button {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString("\(latitude), \(longitude)", forType: .string)
                    } label: {
                        Label(L10n.string("photos.detail.copyCoordinates"), systemImage: "doc.on.doc")
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)

                    Button {
                        if let url = URL(string: "https://maps.apple.com/?ll=\(latitude),\(longitude)&q=\(latitude),\(longitude)") {
                            NSWorkspace.shared.open(url)
                        }
                    } label: {
                        Label(L10n.string("photos.detail.openInMaps"), systemImage: "map")
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                }
            }
        }
    }

    @ViewBuilder
    private func detailRow(_ key: String, _ value: String?) -> some View {
        if let value, !value.isEmpty {
            VStack(alignment: .leading, spacing: 3) {
                Text(L10n.string(key))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Text(value)
                    .font(.callout)
                    .textSelection(.enabled)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func locationText(_ components: [String]) -> String {
        let formatter = ListFormatter()
        formatter.locale = L10n.locale
        return formatter.string(from: components) ?? components.joined(separator: " · ")
    }
}

/// 视频预览顶部画质切换菜单。
struct PhotoVideoQualityMenu: View {
    @Bindable var model: SynologyPhotosModel

    var body: some View {
        if model.previewVideoQualities.count > 1 {
            Menu {
                ForEach(model.previewVideoQualities) { option in
                    Button {
                        model.selectVideoQuality(option.qualityKey)
                    } label: {
                        HStack {
                            Text(qualityTitle(for: option.qualityKey))
                            if option.qualityKey == model.selectedVideoQualityKey {
                                Image(systemName: "checkmark")
                            }
                        }
                    }
                }
            } label: {
                Text(qualityTitle(for: model.selectedVideoQualityKey ?? "original"))
                    .font(.system(size: 11, weight: .semibold))
                    .padding(.horizontal, 8)
                    .frame(height: 28)
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help(L10n.string("photos.video.quality"))
        }
    }

    private func qualityTitle(for key: String) -> String {
        switch key {
        case "original", "raw": L10n.string("photos.video.quality.original")
        case "orig_h264", "high": L10n.string("photos.video.quality.high")
        case "medium": L10n.string("photos.video.quality.medium")
        case "low": L10n.string("photos.video.quality.low")
        case "mobile": L10n.string("photos.video.quality.mobile")
        default: key.uppercased()
        }
    }
}

/// 照片搜索实时建议弹窗，独立拆分以降低主视图类型检查复杂度。
struct PhotoSearchSuggestionsPopover: View {
    @Bindable var model: SynologyPhotosModel

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            ForEach(model.searchSuggestions.prefix(8)) { suggestion in
                Button {
                    model.searchText = suggestion.name
                    model.clearSearchSuggestions()
                    Task { await model.refresh() }
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "magnifyingglass")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        Text(suggestion.name)
                            .lineLimit(1)
                        Spacer()
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 5)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(8)
        .frame(minWidth: 220)
    }
}

/// 相册卡片底部标题与徽章组件。
struct PhotoCollectionCardFooter: View {
    let collection: SynologyPhotoCollection
    let isPersonCategory: Bool
    let showsAlbumBadges: Bool

    var body: some View {
        VStack(spacing: 2) {
            Text(collection.name.isEmpty && isPersonCategory ? L10n.string("photos.people.unnamed") : collection.name)
                .lineLimit(1)
                .truncationMode(.middle)
            if showsAlbumBadges {
                HStack(spacing: 4) {
                    if let count = collection.itemCount {
                        Text(L10n.string("ios.photos.item-count", count))
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                    }
                    if collection.isConditional {
                        Image(systemName: "sparkles")
                            .font(.caption2)
                            .foregroundStyle(Color.accentColor)
                            .help(L10n.string("ios.photos.album.badge.conditional"))
                    }
                    if collection.isFrozen {
                        Image(systemName: "snowflake")
                            .font(.caption2)
                            .foregroundStyle(.blue)
                            .help(L10n.string("ios.photos.album.badge.frozen"))
                    }
                }
            }
        }
        .padding(.horizontal, 6)
    }
}

/// 简单的自适应流式标签布局，用于照片标签与人物徽章展示。
struct PhotoChipFlowLayout: Layout {
    var spacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxWidth = proposal.width ?? 260
        var x: CGFloat = 0
        var y: CGFloat = 0
        var rowHeight: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x + size.width > maxWidth, x > 0 {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
        return CGSize(width: maxWidth, height: y + rowHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX
        var y = bounds.minY
        var rowHeight: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x + size.width > bounds.maxX, x > bounds.minX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            subview.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(size))
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}
