import AVFAudio
import Foundation
import Photos
import UserNotifications
import XCTest
@testable import DsmMobile

@MainActor
final class MobileSettingsTests: XCTestCase {
    func test缓存管理器精确统计并清理可重建缓存同时保留受保护目录与编辑副本() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent("MobileSettingsTests-\(UUID().uuidString)", isDirectory: true)
        let cachesDir = root.appendingPathComponent("Caches", isDirectory: true)
        let tempDir = root.appendingPathComponent("Temp", isDirectory: true)
        let outsideDir = root.appendingPathComponent("ApplicationSupport", isDirectory: true)
        try fm.createDirectory(at: cachesDir, withIntermediateDirectories: true)
        try fm.createDirectory(at: tempDir, withIntermediateDirectories: true)
        try fm.createDirectory(at: outsideDir, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: root) }

        // 1. 可重建缓存文件
        let thumbFile = try writeFile(cachesDir.appendingPathComponent("Thumbnails/photo.jpg"), byteCount: 1_024)
        let rootCacheFile = try writeFile(cachesDir.appendingPathComponent("preview.bin"), byteCount: 512)
        let photoPreview = try writeFile(tempDir.appendingPathComponent("LanStashPhotos/item.jpg"), byteCount: 256)
        let filePreview = try writeFile(tempDir.appendingPathComponent("LanStashPreview-abc-sample.png"), byteCount: 128)
        let pdfPreview = try writeFile(tempDir.appendingPathComponent("LanStashPDF-abc-doc.pdf"), byteCount: 64)

        // 2. 严禁清理的受保护目录、未保存编辑副本与外部目录
        let transferStaging = try writeFile(cachesDir.appendingPathComponent("TransferTasks/part.tmp"), byteCount: 4_096)
        let shareTransfer = try writeFile(cachesDir.appendingPathComponent("ShareTransfers/item.dat"), byteCount: 2_048)
        let nestedWriteback = try writeFile(cachesDir.appendingPathComponent("Nested/Writeback/local.bin"), byteCount: 1_024)
        let officeDraft = try writeFile(tempDir.appendingPathComponent("LanStashOffice-abc-report.docx"), byteCount: 8_192)
        let textSaveStaging = try writeFile(tempDir.appendingPathComponent("LanStashTextSave-abc/note.txt"), byteCount: 512)
        let unrelatedTemp = try writeFile(tempDir.appendingPathComponent("OtherFile.dat"), byteCount: 256)
        let outsideFile = try writeFile(outsideDir.appendingPathComponent("queue.json"), byteCount: 2_048)

        let manager = MobileCacheManager(
            cachesDirectories: [cachesDir],
            temporaryDirectory: tempDir,
            clearsSharedURLCache: false
        )

        let expectedBytes: Int64 = 1_024 + 512 + 256 + 128 + 64
        let initialSize = await manager.calculateCacheSize()
        XCTAssertEqual(initialSize, expectedBytes, "只应统计可重建缓存与白名单预览文件")

        let freed = await manager.clearCaches()
        XCTAssertEqual(freed, expectedBytes)
        let remaining = await manager.calculateCacheSize()
        XCTAssertEqual(remaining, 0)

        // 可重建缓存已删除
        XCTAssertFalse(fm.fileExists(atPath: thumbFile.path))
        XCTAssertFalse(fm.fileExists(atPath: rootCacheFile.path))
        XCTAssertFalse(fm.fileExists(atPath: photoPreview.path))
        XCTAssertFalse(fm.fileExists(atPath: filePreview.path))
        XCTAssertFalse(fm.fileExists(atPath: pdfPreview.path))

        // 受保护目录与非缓存文件完好保留
        XCTAssertTrue(fm.fileExists(atPath: transferStaging.path))
        XCTAssertTrue(fm.fileExists(atPath: shareTransfer.path))
        XCTAssertTrue(fm.fileExists(atPath: nestedWriteback.path))
        XCTAssertTrue(fm.fileExists(atPath: officeDraft.path))
        XCTAssertTrue(fm.fileExists(atPath: textSaveStaging.path))
        XCTAssertTrue(fm.fileExists(atPath: unrelatedTemp.path))
        XCTAssertTrue(fm.fileExists(atPath: outsideFile.path))
    }

    func test缓存体积格式化支持应用区域设置() {
        let zeroEn = MobileCacheManager.formatByteCount(0, locale: Locale(identifier: "en"))
        let zeroZh = MobileCacheManager.formatByteCount(0, locale: Locale(identifier: "zh-Hans"))
        let sized = MobileCacheManager.formatByteCount(1_500_000, locale: Locale(identifier: "en"))
        XCTAssertFalse(zeroEn.isEmpty)
        XCTAssertFalse(zeroZh.isEmpty)
        XCTAssertFalse(sized.isEmpty)
    }

    func test权限状态映射覆盖全部系统状态与操作语义() {
        // 通知权限映射
        XCTAssertEqual(MobilePermissionStatus.from(notificationStatus: .authorized), .authorized)
        XCTAssertEqual(MobilePermissionStatus.from(notificationStatus: .ephemeral), .authorized)
        XCTAssertEqual(MobilePermissionStatus.from(notificationStatus: .provisional), .limited)
        XCTAssertEqual(MobilePermissionStatus.from(notificationStatus: .denied), .denied)
        XCTAssertEqual(MobilePermissionStatus.from(notificationStatus: .notDetermined), .notDetermined)

        // 麦克风权限映射
        XCTAssertEqual(MobilePermissionStatus.from(microphonePermission: .granted), .authorized)
        XCTAssertEqual(MobilePermissionStatus.from(microphonePermission: .denied), .denied)
        XCTAssertEqual(MobilePermissionStatus.from(microphonePermission: .undetermined), .notDetermined)

        // 相册权限映射（读写与仅添加组合）
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .authorized, addOnly: .notDetermined), .authorized)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .limited, addOnly: .notDetermined), .limited)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .notDetermined, addOnly: .authorized), .limited)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .denied, addOnly: .authorized), .limited)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .denied, addOnly: .denied), .denied)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .restricted, addOnly: .notDetermined), .denied)
        XCTAssertEqual(MobilePermissionStatus.from(photoReadWrite: .notDetermined, addOnly: .notDetermined), .notDetermined)

        // 操作语义：仅未申请支持应用内触发，其余跳转系统设置
        XCTAssertEqual(MobilePermissionStatus.notDetermined.action, .requestInApp)
        XCTAssertEqual(MobilePermissionStatus.authorized.action, .openSystemSettings)
        XCTAssertEqual(MobilePermissionStatus.limited.action, .openSystemSettings)
        XCTAssertEqual(MobilePermissionStatus.denied.action, .openSystemSettings)
        XCTAssertEqual(MobilePermissionStatus.managedInSettings.action, .openSystemSettings)

        // 徽章与按钮文案键完整
        let allStatuses: [MobilePermissionStatus] = [.authorized, .limited, .denied, .notDetermined, .managedInSettings]
        for status in allStatuses {
            XCTAssertFalse(status.badgeTitleKey.isEmpty)
            XCTAssertFalse(status.actionTitleKey.isEmpty)
        }
    }

    func test权限授权摘要准确统计已授权与受限权限并排除系统托管项() {
        let empty = MobilePermissionsSummary.summarize([
            .notifications: .notDetermined,
            .microphone: .denied,
            .photos: .notDetermined,
            .localNetwork: .managedInSettings,
        ])
        XCTAssertEqual(empty.authorized, 0)
        XCTAssertEqual(empty.total, 3)
        XCTAssertEqual(empty.ratioText, "0 / 3")

        let partial = MobilePermissionsSummary.summarize([
            .notifications: .authorized,
            .microphone: .denied,
            .photos: .limited,
            .localNetwork: .managedInSettings,
        ])
        XCTAssertEqual(partial.authorized, 2)
        XCTAssertEqual(partial.total, 3)
        XCTAssertEqual(partial.ratioText, "2 / 3")

        let full = MobilePermissionsSummary.summarize([
            .notifications: .authorized,
            .microphone: .authorized,
            .photos: .authorized,
            .localNetwork: .managedInSettings,
        ])
        XCTAssertEqual(full.authorized, 3)
        XCTAssertEqual(full.total, 3)
        XCTAssertEqual(full.ratioText, "3 / 3")
    }

    func test移动网络流量提醒默认开启且持久化往返一致() throws {
        let suite = "MobileSettingsTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let initial = MobileAppSettings(defaults: defaults)
        XCTAssertTrue(initial.cellularTransferGuard, "移动网络流量提醒必须默认开启")

        initial.cellularTransferGuard = false
        let afterDisable = MobileAppSettings(defaults: defaults)
        XCTAssertFalse(afterDisable.cellularTransferGuard)

        afterDisable.cellularTransferGuard = true
        let afterReenable = MobileAppSettings(defaults: defaults)
        XCTAssertTrue(afterReenable.cellularTransferGuard)
    }

    private func writeFile(_ url: URL, byteCount: Int) throws -> URL {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(repeating: 0x5A, count: byteCount).write(to: url)
        return url
    }
}
