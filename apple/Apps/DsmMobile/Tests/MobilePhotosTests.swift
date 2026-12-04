import DsmCore
import UIKit
import XCTest
@testable import DsmMobile

@MainActor
final class MobilePhotosTests: XCTestCase {
    private let profileID = UUID()

    // MARK: - 列数偏好持久化与边界钳制

    func test列数偏好默认值与边界钳制() throws {
        let suite = "MobilePhotosTests.columns.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        XCTAssertEqual(MobilePhotosColumnPreference.load(defaults: defaults), 3)
        XCTAssertEqual(MobilePhotosColumnPreference.clamp(0), 2)
        XCTAssertEqual(MobilePhotosColumnPreference.clamp(1), 2)
        XCTAssertEqual(MobilePhotosColumnPreference.clamp(2), 2)
        XCTAssertEqual(MobilePhotosColumnPreference.clamp(5), 5)
        XCTAssertEqual(MobilePhotosColumnPreference.clamp(9), 5)

        MobilePhotosColumnPreference.save(4, defaults: defaults)
        XCTAssertEqual(MobilePhotosColumnPreference.load(defaults: defaults), 4)

        MobilePhotosColumnPreference.save(12, defaults: defaults)
        XCTAssertEqual(MobilePhotosColumnPreference.load(defaults: defaults), 5)

        MobilePhotosColumnPreference.save(1, defaults: defaults)
        XCTAssertEqual(MobilePhotosColumnPreference.load(defaults: defaults), 2)
    }

    // MARK: - Unix 毫秒解析与时间线按日分组

    func testUnix毫秒时间戳解析与边界值() {
        XCTAssertEqual(MobilePhotoTimestamp.date(fromUnixMilliseconds: Int64(0)).timeIntervalSince1970, 0, accuracy: 0.0001)
        XCTAssertEqual(
            MobilePhotoTimestamp.date(fromUnixMilliseconds: Int64(1_700_000_000_500)).timeIntervalSince1970,
            1_700_000_000.5,
            accuracy: 0.0001
        )
        XCTAssertEqual(
            MobilePhotoTimestamp.date(fromUnixMilliseconds: Int64(-1_500)).timeIntervalSince1970,
            -1.5,
            accuracy: 0.0001
        )
        XCTAssertEqual(
            MobilePhotoTimestamp.date(fromUnixMilliseconds: Double.nan).timeIntervalSince1970,
            0,
            accuracy: 0.0001
        )
    }

    func test时间线按Unix毫秒日期分组且按日期降序排列() {
        var gmt = Calendar(identifier: .gregorian)
        gmt.timeZone = TimeZone(secondsFromGMT: 0) ?? .gmt

        // 2025-05-10 08:00:00.250 UTC 与 2025-05-10 23:59:59.999 UTC 属同一天
        let day2MorningMs: Int64 = 1_746_864_000_250
        let day2NightMs: Int64 = 1_746_921_599_999
        // 2025-05-09 23:59:59.999 UTC 属前一天
        let day1NightMs: Int64 = 1_746_835_199_999
        // Unix 纪元 0 毫秒边界
        let epochMs: Int64 = 0

        let p1 = makePhoto(id: 1, takenAt: MobilePhotoTimestamp.date(fromUnixMilliseconds: day2NightMs))
        let p2 = makePhoto(id: 2, takenAt: MobilePhotoTimestamp.date(fromUnixMilliseconds: day2MorningMs))
        let p3 = makePhoto(id: 3, takenAt: MobilePhotoTimestamp.date(fromUnixMilliseconds: day1NightMs))
        let p4 = makePhoto(id: 4, takenAt: MobilePhotoTimestamp.date(fromUnixMilliseconds: epochMs))

        let now = MobilePhotoTimestamp.date(fromUnixMilliseconds: Int64(1_746_950_400_000)) // 2025-05-11 UTC
        let sections = MobilePhotoSection.group(
            photosWithMilliseconds: [
                (p1, day2NightMs),
                (p2, day2MorningMs),
                (p3, day1NightMs),
                (p4, epochMs)
            ],
            calendar: gmt,
            locale: Locale(identifier: "en"),
            now: now
        )

        XCTAssertEqual(sections.map(\.id), ["2025-05-10", "2025-05-09", "1970-01-01"])
        XCTAssertEqual(sections[0].photos.map(\.id.unitID), [1, 2])
        XCTAssertEqual(sections[1].photos.map(\.id.unitID), [3])
        XCTAssertEqual(sections[2].photos.map(\.id.unitID), [4])
    }

    func test时间线区间换算覆盖跨时区边界() {
        XCTAssertNil(MobilePhotoTimestamp.queryRange(for: []))
        let days = [
            SynologyPhotoDay(year: 2025, month: 5, day: 1, itemCount: 3),
            SynologyPhotoDay(year: 2025, month: 5, day: 10, itemCount: 5)
        ]
        let range = MobilePhotoTimestamp.queryRange(for: days)
        XCTAssertNotNil(range)
        if let range {
            XCTAssertGreaterThan(range.upperBound, range.lowerBound)
        }
    }

    // MARK: - Live Photo 与视频徽章分类

    func testLivePhoto与视频徽章分类() {
        let regular = makePhoto(id: 1, mediaType: "photo")
        let live = makePhoto(id: 2, mediaType: "live")
        let motion = makePhoto(id: 3, mediaType: "motion_photo")
        let shortVideo = makePhoto(id: 4, mediaType: "video", duration: 65.8)
        let longVideo = makePhoto(id: 5, mediaType: "video", duration: 3_661)
        let unknownDurationVideo = makePhoto(id: 6, mediaType: "video", duration: nil)

        XCTAssertEqual(MobilePhotoBadge.classify(regular), .none)
        XCTAssertEqual(MobilePhotoBadge.classify(live), .livePhoto)
        XCTAssertEqual(MobilePhotoBadge.classify(motion), .livePhoto)
        XCTAssertEqual(MobilePhotoBadge.classify(shortVideo), .video(durationText: "1:05"))
        XCTAssertEqual(MobilePhotoBadge.classify(longVideo), .video(durationText: "1:01:01"))
        XCTAssertEqual(MobilePhotoBadge.classify(unknownDurationVideo), .video(durationText: ""))
    }

    func test视频时长为零或缺失时启用播放图标兜底() {
        let zeroVideo = makePhoto(id: 10, mediaType: "video", duration: 0)
        let nilVideo = makePhoto(id: 11, mediaType: "video", duration: nil)
        let negativeVideo = makePhoto(id: 12, mediaType: "video", duration: -5)
        let subSecondVideo = makePhoto(id: 13, mediaType: "video", duration: 0.4)
        let normalVideo = makePhoto(id: 14, mediaType: "video", duration: 12)
        let photo = makePhoto(id: 15, mediaType: "photo")

        XCTAssertEqual(MobilePhotoBadge.classify(zeroVideo), .video(durationText: ""))
        XCTAssertTrue(MobilePhotoBadge.classify(zeroVideo).showsVideoPlayFallback)
        XCTAssertTrue(MobilePhotoBadge.classify(nilVideo).showsVideoPlayFallback)
        XCTAssertTrue(MobilePhotoBadge.classify(negativeVideo).showsVideoPlayFallback)
        XCTAssertEqual(MobilePhotoBadge.classify(subSecondVideo), .video(durationText: "0:01"))
        XCTAssertFalse(MobilePhotoBadge.classify(subSecondVideo).showsVideoPlayFallback)
        XCTAssertFalse(MobilePhotoBadge.classify(normalVideo).showsVideoPlayFallback)
        XCTAssertFalse(MobilePhotoBadge.classify(photo).showsVideoPlayFallback)
    }

    func test两行多选批量操作栏状态与全选切换() {
        let id1 = SynologyPhotoID(profileID: profileID, space: .personal, unitID: 1)
        let id2 = SynologyPhotoID(profileID: profileID, space: .personal, unitID: 2)
        let allIDs = [id1, id2]

        var selection = MobilePhotoSelectionState()
        let emptyBar = MobilePhotoBatchBarState(
            selection: selection,
            allPhotoIDs: allIDs,
            canManageAlbums: true,
            isFoldersTab: false,
            canTransferFiles: false,
            supportsRemoveFromAlbum: false,
            isMutating: false
        )
        XCTAssertEqual(emptyBar.selectedCount, 0)
        XCTAssertFalse(emptyBar.hasSelection)
        XCTAssertFalse(emptyBar.allSelected)
        XCTAssertEqual(emptyBar.selectToggleTitleKey, "ios.photos.select.all")
        XCTAssertFalse(emptyBar.canSave)
        XCTAssertFalse(emptyBar.canAddToAlbum)
        XCTAssertFalse(emptyBar.canDelete)

        selection.enter(with: id1)
        let partialBar = MobilePhotoBatchBarState(
            selection: selection,
            allPhotoIDs: allIDs,
            canManageAlbums: true,
            isFoldersTab: false,
            canTransferFiles: true,
            supportsRemoveFromAlbum: false,
            isMutating: false
        )
        XCTAssertEqual(partialBar.selectedCount, 1)
        XCTAssertTrue(partialBar.hasSelection)
        XCTAssertFalse(partialBar.allSelected)
        XCTAssertEqual(partialBar.selectToggleTitleKey, "ios.photos.select.all")
        XCTAssertTrue(partialBar.canSave)
        XCTAssertTrue(partialBar.canAddToAlbum)
        XCTAssertFalse(partialBar.canTransfer)
        XCTAssertTrue(partialBar.canDelete)

        selection.selectAll(allIDs)
        let fullFoldersBar = MobilePhotoBatchBarState(
            selection: selection,
            allPhotoIDs: allIDs,
            canManageAlbums: true,
            isFoldersTab: true,
            canTransferFiles: true,
            supportsRemoveFromAlbum: false,
            isMutating: false
        )
        XCTAssertEqual(fullFoldersBar.selectedCount, 2)
        XCTAssertTrue(fullFoldersBar.allSelected)
        XCTAssertEqual(fullFoldersBar.selectToggleTitleKey, "ios.photos.select.none")
        XCTAssertTrue(fullFoldersBar.canTransfer)

        let mutatingBar = MobilePhotoBatchBarState(
            selection: selection,
            allPhotoIDs: allIDs,
            canManageAlbums: true,
            isFoldersTab: true,
            canTransferFiles: true,
            supportsRemoveFromAlbum: true,
            isMutating: true
        )
        XCTAssertFalse(mutatingBar.canSave)
        XCTAssertFalse(mutatingBar.canAddToAlbum)
        XCTAssertFalse(mutatingBar.canTransfer)
        XCTAssertFalse(mutatingBar.canRemoveFromAlbum)
        XCTAssertFalse(mutatingBar.canDelete)
    }

    // MARK: - 多选状态机与切分类退出

    func test多选状态进入切换全选与退出() {
        let id1 = SynologyPhotoID(profileID: profileID, space: .personal, unitID: 1)
        let id2 = SynologyPhotoID(profileID: profileID, space: .personal, unitID: 2)
        let id3 = SynologyPhotoID(profileID: profileID, space: .personal, unitID: 3)

        var state = MobilePhotoSelectionState()
        XCTAssertFalse(state.isSelecting)
        state.toggle(id1)
        XCTAssertFalse(state.isSelecting, "未进入多选时直接切换无效")

        state.enter(with: id1)
        XCTAssertTrue(state.isSelecting)
        XCTAssertEqual(state.selectedIDs, [id1])

        state.toggle(id2)
        XCTAssertEqual(state.selectedIDs, [id1, id2])
        state.toggle(id1)
        XCTAssertEqual(state.selectedIDs, [id2])

        state.selectAll([id1, id2, id3])
        XCTAssertTrue(state.isAllSelected(in: [id1, id2, id3]))
        XCTAssertEqual(state.count, 3)

        state.prune(validIDs: [id1, id3])
        XCTAssertEqual(state.selectedIDs, [id1, id3])

        state.deselectAll()
        XCTAssertTrue(state.isSelecting)
        XCTAssertTrue(state.isEmpty)

        state.exit()
        XCTAssertFalse(state.isSelecting)
        XCTAssertTrue(state.isEmpty)
    }

    func test切换照片分类自动退出多选() async throws {
        let context = try makeContext()
        let suite = "MobilePhotosTests.store.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let store = MobilePhotosStore(context: context, defaults: defaults)
        let photoID = SynologyPhotoID(profileID: context.id, space: .personal, unitID: 10)
        store.selection.enter(with: photoID)
        XCTAssertTrue(store.selection.isSelecting)

        // 预先标记目标页签新鲜，避免触发真实网络请求，验证切换时必然退出多选。
        context.markFresh("photos.albums.personal")
        await store.switchTab(.albums)
        XCTAssertEqual(store.selectedTab, .albums)
        XCTAssertFalse(store.selection.isSelecting)
        XCTAssertTrue(store.selection.isEmpty)
    }

    // MARK: - 保鲜窗口与缩略图缓存

    func test保鲜窗口四十五秒内复用超期静默刷新() throws {
        let context = try makeContext()
        let key = "photos.timeline.personal"
        let t0 = Date(timeIntervalSince1970: 10_000)

        XCTAssertEqual(context.freshnessAction(for: key, now: t0), .load)
        context.markFresh(key, now: t0)
        XCTAssertEqual(context.freshnessAction(for: key, now: t0.addingTimeInterval(44)), .reuse)
        XCTAssertEqual(context.freshnessAction(for: key, now: t0.addingTimeInterval(45)), .refreshInBackground)
        context.invalidateFreshness(key)
        XCTAssertEqual(context.freshnessAction(for: key, now: t0.addingTimeInterval(1)), .load)
    }

    func test缩略图缓存按连接版本隔离并可清理() {
        let cache = MobilePhotosThumbnailCache()
        let keyV0 = MobilePhotosThumbnailCache.key(
            connectionRevision: 0,
            variant: .thumbnail,
            space: .personal,
            id: 42,
            revision: "rev-1"
        )
        let keyV1 = MobilePhotosThumbnailCache.key(
            connectionRevision: 1,
            variant: .thumbnail,
            space: .personal,
            id: 42,
            revision: "rev-1"
        )
        XCTAssertNotEqual(keyV0, keyV1)

        let renderer = UIGraphicsImageRenderer(size: CGSize(width: 8, height: 8))
        let image = renderer.image { ctx in
            UIColor.systemBlue.setFill()
            ctx.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
        }
        cache.store(image, forKey: keyV0, byteCost: 1_024)
        XCTAssertNotNil(cache.image(forKey: keyV0))
        XCTAssertNil(cache.image(forKey: keyV1))
        XCTAssertEqual(cache.estimatedByteCount, 1_024)

        cache.clearAll()
        XCTAssertNil(cache.image(forKey: keyV0))
        XCTAssertEqual(cache.estimatedByteCount, 0)
    }

    // MARK: - 测试数据构造

    private func makePhoto(
        id: Int,
        mediaType: String = "photo",
        takenAt: Date = Date(timeIntervalSince1970: 1_700_000_000),
        duration: Double? = nil
    ) -> SynologyPhoto {
        var photo = SynologyPhoto(
            id: SynologyPhotoID(profileID: profileID, space: .personal, unitID: id),
            filename: "IMG_\(id).jpg",
            sizeBytes: 2_048,
            takenAt: takenAt,
            indexedAt: takenAt,
            folderID: 1,
            mediaType: mediaType
        )
        photo.duration = duration
        return photo
    }

    private func makeContext() throws -> MobileWorkspaceContext {
        let profile = try NasProfile(displayName: "NAS", host: "nas.example.com", port: 5001, usernameHint: "alice")
        let workspace = MobileWorkspace(
            profile: profile,
            connection: profile,
            capabilities: CapabilitySet([:]),
            session: AuthSession(sid: "sid", synoToken: nil, did: nil, isPortalPort: false)
        )
        return try MobileWorkspaceContext(
            workspace: workspace,
            toasts: LSToastCenter(),
            network: MobileNetworkMonitor(),
            tasks: MobileTaskCenter(),
            session: nil
        )
    }
}
