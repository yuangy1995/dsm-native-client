import DsmCore
import Foundation
import XCTest
@testable import DsmMobile

private actor StubTransferBackend: MobileTransferBackend {
    var existingItems: [String: FileItem] = [:]
    var downloadPayload: Data = Data(repeating: 0x41, count: 1024)
    var downloadCallCount = 0
    var archiveDownloadCalls: [[String]] = []
    var removedPartialURLs: [URL] = []
    var archiveDelayNanoseconds: UInt64 = 0
    var uploadCallCount = 0
    var deletedPaths: [String] = []
    var profileID: UUID

    init(profileID: UUID) {
        self.profileID = profileID
    }

    func setExistingItem(_ item: FileItem) {
        existingItems[item.path] = item
    }

    func getInfo(paths: [String]) async throws -> [FileItem] {
        paths.compactMap { existingItems[$0] }
    }

    func setArchiveDelayNanoseconds(_ value: UInt64) {
        archiveDelayNanoseconds = value
    }

    func download(
        remotePath: String,
        to localURL: URL,
        expectedSize: Int64?,
        progress: @escaping FileTransferProgress
    ) async throws {
        downloadCallCount += 1
        try FileManager.default.createDirectory(at: localURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        try downloadPayload.write(to: localURL, options: .atomic)
        progress(Int64(downloadPayload.count), Int64(downloadPayload.count))
    }

    func downloadArchive(
        remotePaths: [String],
        to localURL: URL,
        progress: @escaping FileTransferProgress
    ) async throws {
        archiveDownloadCalls.append(remotePaths)
        try FileManager.default.createDirectory(at: localURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        progress(Int64(downloadPayload.count / 2), nil)
        if archiveDelayNanoseconds > 0 {
            try await Task.sleep(nanoseconds: archiveDelayNanoseconds)
        }
        try Task.checkCancellation()
        try downloadPayload.write(to: localURL, options: .atomic)
        progress(Int64(downloadPayload.count), nil)
    }

    func removePartialDownload(to localURL: URL) async {
        removedPartialURLs.append(localURL)
    }

    func upload(
        localURL: URL,
        to folderPath: String,
        overwrite: Bool,
        progress: @escaping FileTransferProgress
    ) async throws {
        uploadCallCount += 1
        let data = try Data(contentsOf: localURL)
        let size = Int64(data.count)
        let targetPath = folderPath.hasSuffix("/") ? "\(folderPath)\(localURL.lastPathComponent)" : "\(folderPath)/\(localURL.lastPathComponent)"
        existingItems[targetPath] = FileItem(
            profileID: profileID,
            name: localURL.lastPathComponent,
            path: targetPath,
            kind: .file,
            sizeBytes: size
        )
        progress(size, size)
    }

    func deleteResult(
        paths: [String],
        progress: @escaping FileTransferProgress
    ) async throws -> MutationResult {
        deletedPaths.append(contentsOf: paths)
        for path in paths { existingItems.removeValue(forKey: path) }
        return try MutationResult(
            status: .confirmedSuccess,
            operation: "fileDelete",
            submitted: true,
            requiresRefresh: false,
            counts: MutationResultCounts(succeeded: paths.count, failed: 0, unknown: 0)
        )
    }
}

@MainActor
final class MobileTaskCenterTests: XCTestCase {
    private var tempRoot: URL!
    private var suiteName: String!
    private var defaults: UserDefaults!

    override func setUp() async throws {
        tempRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashTaskTests-\(UUID().uuidString)", isDirectory: true)
        suiteName = "lanstash.tests.tasks.\(UUID().uuidString)"
        defaults = UserDefaults(suiteName: suiteName)!
    }

    override func tearDown() async throws {
        try? FileManager.default.removeItem(at: tempRoot)
        UserDefaults().removePersistentDomain(forName: suiteName)
    }

    func test分级流量提醒矩阵() {
        // 离线始终阻止
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .offline, isCrossNas: false, estimatedBytes: 100, guardEnabled: false),
            .offlineBlocked
        )
        // 蜂窝/计费热点下跨 NAS 无论多小均须确认
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .cellular, isCrossNas: true, estimatedBytes: 512, guardEnabled: true),
            .cellularCrossNasConfirm
        )
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .meteredHotspot, isCrossNas: true, estimatedBytes: 128, guardEnabled: false),
            .cellularCrossNasConfirm
        )
        // 蜂窝下普通大文件确认、小文件放行
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .cellular, isCrossNas: false, estimatedBytes: 25 * 1_024 * 1_024, guardEnabled: true),
            .cellularLargeConfirm
        )
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .cellular, isCrossNas: false, estimatedBytes: 2 * 1_024 * 1_024, guardEnabled: true),
            .none
        )
        // 中转路线跨 NAS 或大文件确认
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .relay, isCrossNas: true, estimatedBytes: 1_024, guardEnabled: true),
            .relayConfirm
        )
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .relay, isCrossNas: false, estimatedBytes: 60 * 1_024 * 1_024, guardEnabled: true),
            .relayConfirm
        )
        // 免费 Wi-Fi 直接放行
        XCTAssertEqual(
            MobileTransferGuard.warningKind(for: .freeWiFi, isCrossNas: true, estimatedBytes: 500 * 1_024 * 1_024, guardEnabled: true),
            .none
        )
    }

    func test重启恢复规则复制任务自动排队且不自动删除移动源文件() throws {
        let sourceID = UUID()
        let targetID = UUID()
        let copyTask = MobileTransferTask(
            kind: .crossNasCopy,
            fileName: "report.pdf",
            sourceProfileID: sourceID,
            sourceProfileName: "NAS A",
            sourcePath: "/docs/report.pdf",
            targetProfileID: targetID,
            targetProfileName: "NAS B",
            targetFolderPath: "/backup",
            totalBytes: 2048,
            phase: .downloading,
            status: .running
        )
        let moveAwaitingDelete = MobileTransferTask(
            kind: .crossNasMove,
            fileName: "archive.zip",
            sourceProfileID: sourceID,
            sourceProfileName: "NAS A",
            sourcePath: "/docs/archive.zip",
            targetProfileID: targetID,
            targetProfileName: "NAS B",
            targetFolderPath: "/backup",
            totalBytes: 4096,
            transferredBytes: 4096,
            phase: .finalizing,
            status: .awaitingSourceDeleteConfirm
        )
        try writeManifest([copyTask, moveAwaitingDelete])

        // Wi-Fi 重启：复制类自动恢复为 queued，跨 NAS 移动待删源保持 awaitingSourceDeleteConfirm
        let wifiMonitor = MobileNetworkMonitor()
        wifiMonitor.receive(MobilePathSnapshot(isSatisfied: true, interfaces: ["en0:wifi"]))
        let settings = MobileAppSettings(defaults: defaults)
        let centerWiFi = MobileTaskCenter(
            storageRoot: tempRoot,
            network: wifiMonitor,
            settings: settings,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        XCTAssertEqual(centerWiFi.tasks.first(where: { $0.id == copyTask.id })?.status, .queued)
        XCTAssertEqual(centerWiFi.tasks.first(where: { $0.id == moveAwaitingDelete.id })?.status, .awaitingSourceDeleteConfirm)

        // 蜂窝网重启且流量保护开启：自动恢复为 pausedByCellular
        let cellMonitor = MobileNetworkMonitor()
        cellMonitor.receive(MobilePathSnapshot(isSatisfied: true, interfaces: ["pdp_ip0:cellular"], isExpensive: true, usesCellular: true))
        let centerCellular = MobileTaskCenter(
            storageRoot: tempRoot,
            network: cellMonitor,
            settings: settings,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        XCTAssertEqual(centerCellular.tasks.first(where: { $0.id == copyTask.id })?.status, .pausedByCellular)
        XCTAssertEqual(centerCellular.tasks.first(where: { $0.id == moveAwaitingDelete.id })?.status, .awaitingSourceDeleteConfirm)
    }

    func test切移动网络自动暂停切回免费网络自动恢复() {
        let wifi = MobilePathSnapshot(isSatisfied: true, interfaces: ["en0:wifi"])
        let cellular = MobilePathSnapshot(isSatisfied: true, interfaces: ["pdp_ip0:cellular"], isExpensive: true, usesCellular: true)
        let monitor = MobileNetworkMonitor()
        monitor.receive(wifi)
        let settings = MobileAppSettings(defaults: defaults)
        settings.cellularTransferGuard = true
        let toasts = LSToastCenter()

        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            network: monitor,
            settings: settings,
            toasts: toasts,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        let task = center.enqueueDownload(
            profileID: UUID(),
            profileName: "NAS",
            remotePath: "/share/video.mp4",
            fileName: "video.mp4",
            expectedSize: 100_000
        )
        XCTAssertEqual(center.tasks.first(where: { $0.id == task.id })?.status, .queued)

        center.handleNetworkChange(MobileNetworkChange(previous: wifi, current: cellular))
        XCTAssertEqual(center.tasks.first(where: { $0.id == task.id })?.status, .pausedByCellular)
        XCTAssertNotNil(toasts.current)

        center.handleNetworkChange(MobileNetworkChange(previous: cellular, current: wifi))
        XCTAssertEqual(center.tasks.first(where: { $0.id == task.id })?.status, .queued)
    }

    func test跨NAS两阶段进度与防重复上传与移动删源确认() async throws {
        // 1. 两阶段进度计算
        var sample = MobileTransferTask(
            kind: .crossNasCopy,
            fileName: "movie.mkv",
            sourceProfileID: UUID(),
            sourceProfileName: "A",
            sourcePath: "/a/movie.mkv",
            targetProfileID: UUID(),
            targetProfileName: "B",
            targetFolderPath: "/b",
            totalBytes: 1000,
            transferredBytes: 500,
            phase: .downloading,
            status: .running
        )
        XCTAssertEqual(sample.progressFraction, 0.25, accuracy: 0.001)
        sample.phase = .uploading
        sample.transferredBytes = 500
        XCTAssertEqual(sample.progressFraction, 0.75, accuracy: 0.001)

        // 2. 首次上传不得误跳过已有同名同大小文件，且跨 NAS 移动完成后仍须显式确认删源
        let sourceID = UUID()
        let targetID = UUID()
        let sourceBackend = StubTransferBackend(profileID: sourceID)
        let targetBackend = StubTransferBackend(profileID: targetID)
        await targetBackend.setExistingItem(FileItem(
            profileID: targetID,
            name: "same.bin",
            path: "/dest/same.bin",
            kind: .file,
            sizeBytes: 1024
        ))

        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            backendResolver: { id in id == sourceID ? sourceBackend : targetBackend },
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: true
        )
        let moveTask = center.enqueueCrossNasTransfer(
            kind: .crossNasMove,
            sourceProfileID: sourceID,
            sourceProfileName: "SourceNAS",
            sourcePath: "/src/same.bin",
            fileName: "same.bin",
            expectedSize: 1024,
            targetProfileID: targetID,
            targetProfileName: "TargetNAS",
            targetFolderPath: "/dest",
            overwrite: false
        )

        try await waitUntil {
            center.tasks.first(where: { $0.id == moveTask.id })?.status == .awaitingSourceDeleteConfirm
        }
        // 首次传输必须真正上传，绝不能因目标恰有同名同大小无关文件而静默跳过；且尚未自动删源
        let uploadsFirst = await targetBackend.uploadCallCount
        let deletedBeforeConfirm = await sourceBackend.deletedPaths
        XCTAssertEqual(uploadsFirst, 1)
        XCTAssertTrue(deletedBeforeConfirm.isEmpty)

        // 显式确认删除源文件后才真正删除并完成任务
        await center.confirmDeleteSource(taskID: moveTask.id)
        let deletedAfterConfirm = await sourceBackend.deletedPaths
        XCTAssertEqual(deletedAfterConfirm, ["/src/same.bin"])
        XCTAssertEqual(center.tasks.first(where: { $0.id == moveTask.id })?.status, .completed)

        // 3. 重启恢复已发起上传的任务（uploadAttempted == true）时，目标已完整存在应跳过重复上传
        let resumeRoot = FileManager.default.temporaryDirectory
            .appendingPathComponent("MobileTaskCenterResume-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: resumeRoot) }
        let resumedID = UUID()
        let stagingRel = "Staging/\(resumedID.uuidString)/same.bin"
        let stagingFile = resumeRoot.appendingPathComponent(stagingRel)
        try FileManager.default.createDirectory(at: stagingFile.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(repeating: 0x41, count: 1024).write(to: stagingFile)
        let resumedTask = MobileTransferTask(
            id: resumedID,
            kind: .crossNasCopy,
            fileName: "same.bin",
            sourceProfileID: sourceID,
            sourceProfileName: "SourceNAS",
            sourcePath: "/src/same.bin",
            targetProfileID: targetID,
            targetProfileName: "TargetNAS",
            targetFolderPath: "/dest",
            relativeLocalPath: stagingRel,
            overwrite: false,
            uploadAttempted: true,
            totalBytes: 1024,
            phase: .uploading,
            status: .running
        )
        struct ResumeEnvelope: Codable { let version: Int; let tasks: [MobileTransferTask] }
        let manifestData = try JSONEncoder().encode(ResumeEnvelope(version: 1, tasks: [resumedTask]))
        try manifestData.write(to: resumeRoot.appendingPathComponent("tasks-v1.json"), options: .atomic)

        let resumeCenter = MobileTaskCenter(
            storageRoot: resumeRoot,
            backendResolver: { id in id == sourceID ? sourceBackend : targetBackend },
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: true
        )
        try await waitUntil {
            resumeCenter.tasks.first(where: { $0.id == resumedID })?.status == .completed
        }
        let uploadsAfterResume = await targetBackend.uploadCallCount
        XCTAssertEqual(uploadsAfterResume, 1, "已发起过上传的任务在重启恢复后发现目标完整应跳过重复上传")
    }

    func test蜂窝二次确认后立即入队不暂停且拦截路径逃逸() {
        let defaults = UserDefaults(suiteName: suiteName)!
        let settings = MobileAppSettings(defaults: defaults)
        settings.cellularTransferGuard = true
        let cellMonitor = MobileNetworkMonitor()
        cellMonitor.receive(MobilePathSnapshot(isSatisfied: true, interfaces: ["pdp_ip0:cellular"], isExpensive: true, usesCellular: true))

        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            network: cellMonitor,
            settings: settings,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        let confirmedTask = center.enqueueDownload(
            profileID: UUID(),
            profileName: "NAS",
            remotePath: "/share/video.mp4",
            fileName: "video.mp4",
            expectedSize: 50 * 1_024 * 1_024,
            bypassInitialCellularPause: true
        )
        XCTAssertEqual(confirmedTask.status, .queued)

        let escaped = MobileTransferTask(
            kind: .download,
            fileName: "evil.txt",
            sourceProfileID: UUID(),
            sourceProfileName: "NAS",
            sourcePath: "/share/evil.txt",
            relativeLocalPath: "../escape.txt"
        )
        XCTAssertNil(center.localURL(for: escaped), "损坏记录中的越界相对路径必须被拦截")
    }

    func test任务状态筛选与NAS范围过滤() throws {
        let nasA = UUID()
        let nasB = UUID()
        let activeTask = MobileTransferTask(
            kind: .download,
            fileName: "a.bin",
            sourceProfileID: nasA,
            sourceProfileName: "NAS A",
            sourcePath: "/a/a.bin",
            status: .running
        )
        let pausedTask = MobileTransferTask(
            kind: .download,
            fileName: "b.bin",
            sourceProfileID: nasA,
            sourceProfileName: "NAS A",
            sourcePath: "/a/b.bin",
            status: .paused
        )
        let completedTask = MobileTransferTask(
            kind: .upload,
            fileName: "c.bin",
            sourceProfileID: nasB,
            sourceProfileName: "NAS B",
            sourcePath: "/b/c.bin",
            status: .completed
        )
        let failedTask = MobileTransferTask(
            kind: .crossNasCopy,
            fileName: "d.bin",
            sourceProfileID: nasA,
            sourceProfileName: "NAS A",
            sourcePath: "/a/d.bin",
            targetProfileID: nasB,
            targetProfileName: "NAS B",
            targetFolderPath: "/b",
            status: .failed
        )
        try writeManifest([activeTask, pausedTask, completedTask, failedTask])

        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )

        XCTAssertEqual(center.filteredTasks(filter: .all).count, 4)
        XCTAssertEqual(center.filteredTasks(filter: .active).map(\.id), [activeTask.id])
        XCTAssertEqual(center.filteredTasks(filter: .paused).map(\.id), [pausedTask.id])
        XCTAssertEqual(center.filteredTasks(filter: .completed).map(\.id), [completedTask.id])
        XCTAssertEqual(center.filteredTasks(filter: .failed).map(\.id), [failedTask.id])

        // 范围过滤：跨 NAS 任务归属源与目标双方 NAS
        XCTAssertEqual(Set(center.filteredTasks(filter: .all, scopeProfileID: nasA).map(\.id)), [activeTask.id, pausedTask.id, failedTask.id])
        XCTAssertEqual(Set(center.filteredTasks(filter: .all, scopeProfileID: nasB).map(\.id)), [completedTask.id, failedTask.id])

        // 批量删除权限：仅允许已完成/失败/取消/已暂停任务
        XCTAssertFalse(activeTask.canBatchDelete)
        XCTAssertTrue(pausedTask.canBatchDelete)
        XCTAssertTrue(completedTask.canBatchDelete)
        XCTAssertTrue(failedTask.canBatchDelete)
    }

    func test全部暂停与全部继续及批量删除() throws {
        let nasA = UUID()
        let nasB = UUID()
        let queuedA = MobileTransferTask(
            kind: .download,
            fileName: "a.bin",
            sourceProfileID: nasA,
            sourceProfileName: "NAS A",
            sourcePath: "/a/a.bin",
            status: .queued
        )
        let queuedB = MobileTransferTask(
            kind: .download,
            fileName: "b.bin",
            sourceProfileID: nasB,
            sourceProfileName: "NAS B",
            sourcePath: "/b/b.bin",
            status: .queued
        )
        let doneA = MobileTransferTask(
            kind: .download,
            fileName: "done.bin",
            sourceProfileID: nasA,
            sourceProfileName: "NAS A",
            sourcePath: "/a/done.bin",
            status: .completed
        )
        try writeManifest([queuedA, queuedB, doneA])

        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )

        // 仅暂停 NAS A
        center.pauseAll(profileID: nasA)
        XCTAssertEqual(center.tasks.first(where: { $0.id == queuedA.id })?.status, .paused)
        XCTAssertEqual(center.tasks.first(where: { $0.id == queuedB.id })?.status, .queued)

        // 全部暂停
        center.pauseAll()
        XCTAssertEqual(center.tasks.first(where: { $0.id == queuedB.id })?.status, .paused)

        // 全部继续
        center.resumeAll()
        XCTAssertEqual(center.tasks.first(where: { $0.id == queuedA.id })?.status, .queued)
        XCTAssertEqual(center.tasks.first(where: { $0.id == queuedB.id })?.status, .queued)

        // 批量删除
        center.removeTasks(ids: [queuedB.id, doneA.id])
        XCTAssertEqual(center.tasks.map(\.id), [queuedA.id])
    }

    func test传输速率统计与ETA格式化() {
        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        let taskID = UUID()
        let t0 = Date(timeIntervalSince1970: 10_000)

        // 首个采样只建立基线，速率为 0
        center.recordProgressSample(taskID: taskID, completed: 0, phase: .downloading, now: t0)
        XCTAssertEqual(center.speedBytesPerSec(for: taskID), 0, accuracy: 0.1)

        // 1 秒后推进 2 MB -> 2 MB/s
        center.recordProgressSample(taskID: taskID, completed: 2_000_000, phase: .downloading, now: t0.addingTimeInterval(1.0))
        XCTAssertEqual(center.speedBytesPerSec(for: taskID), 2_000_000, accuracy: 1.0)

        // 再 1 秒推进 4 MB -> 平滑速度 = 0.4 * 2M + 0.6 * 4M = 3.2 MB/s
        center.recordProgressSample(taskID: taskID, completed: 6_000_000, phase: .downloading, now: t0.addingTimeInterval(2.0))
        XCTAssertEqual(center.speedBytesPerSec(for: taskID), 3_200_000, accuracy: 1.0)

        // 格式化输出与 ETA 边界
        XCTAssertTrue(MobileTransferMetricsFormatter.formatSpeed(2_000_000).hasSuffix("/s"))
        XCTAssertNil(MobileTransferMetricsFormatter.formatETA(remainingBytes: 0, bytesPerSecond: 1_000_000))
        XCTAssertNil(MobileTransferMetricsFormatter.formatETA(remainingBytes: 1_000_000, bytesPerSecond: 0))
        XCTAssertNotNil(MobileTransferMetricsFormatter.formatETA(remainingBytes: 45_000, bytesPerSecond: 1_000))
        XCTAssertNotNil(MobileTransferMetricsFormatter.formatETA(remainingBytes: 125_000, bytesPerSecond: 1_000))
        XCTAssertNotNil(MobileTransferMetricsFormatter.formatETA(remainingBytes: 4_000_000, bytesPerSecond: 1_000))

        // 跨 NAS 下载阶段剩余字节包含后续上传阶段
        let crossNas = MobileTransferTask(
            kind: .crossNasCopy,
            fileName: "video.mp4",
            sourceProfileID: UUID(),
            sourceProfileName: "A",
            sourcePath: "/a/video.mp4",
            targetProfileID: UUID(),
            targetProfileName: "B",
            targetFolderPath: "/b",
            totalBytes: 1_000,
            transferredBytes: 400,
            phase: .downloading,
            status: .running
        )
        XCTAssertEqual(MobileTransferMetricsFormatter.remainingBytes(for: crossNas), 1_600)
    }

    func test多选与目录ZIP下载走归档接口完成后支持导出且取消清理临时文件() async throws {
        let profileID = UUID()
        let backend = StubTransferBackend(profileID: profileID)
        let center = MobileTaskCenter(
            storageRoot: tempRoot,
            backendResolver: { _ in backend },
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: true
        )

        let task = center.enqueueArchiveDownload(
            profileID: profileID,
            profileName: "NAS",
            remotePaths: ["/Docs/Project", "/Docs/readme.md"],
            archiveFileName: "ProjectBatch"
        )
        XCTAssertTrue(task.isArchiveDownload)
        XCTAssertEqual(task.fileName, "ProjectBatch.zip")
        XCTAssertEqual(task.archiveRemotePaths, ["/Docs/Project", "/Docs/readme.md"])
        XCTAssertEqual(task.iconSystemImage, "doc.zipper")

        try await waitUntil {
            center.tasks.first(where: { $0.id == task.id })?.status == .completed
        }

        let archiveCalls = await backend.archiveDownloadCalls
        XCTAssertEqual(archiveCalls, [["/Docs/Project", "/Docs/readme.md"]])
        let finished = try XCTUnwrap(center.tasks.first(where: { $0.id == task.id }))
        XCTAssertEqual(finished.totalBytes, 1024)
        let exportedURL = try XCTUnwrap(center.completedDownloadURL(for: finished))
        XCTAssertTrue(FileManager.default.fileExists(atPath: exportedURL.path))

        // 测试取消正在运行的 ZIP 下载并验证临时文件清理
        await backend.setArchiveDelayNanoseconds(5_000_000_000)
        let cancelledTask = center.enqueueArchiveDownload(
            profileID: profileID,
            profileName: "NAS",
            remotePaths: ["/Media/Videos"],
            archiveFileName: "Videos.zip"
        )
        try await waitUntil {
            center.tasks.first(where: { $0.id == cancelledTask.id })?.status == .running
        }
        let runningSnapshot = try XCTUnwrap(center.tasks.first(where: { $0.id == cancelledTask.id }))
        XCTAssertTrue(runningSnapshot.hasIndeterminateProgress)
        center.cancel(taskID: cancelledTask.id)
        let afterCancel = try XCTUnwrap(center.tasks.first(where: { $0.id == cancelledTask.id }))
        XCTAssertEqual(afterCancel.status, .cancelled)
        XCTAssertNil(center.completedDownloadURL(for: afterCancel))
        if let localURL = center.localURL(for: afterCancel) {
            XCTAssertFalse(FileManager.default.fileExists(atPath: localURL.deletingLastPathComponent().path))
        }
    }

    func testZIP下载持久化重启后保留路径集合() {
        let profileID = UUID()
        let first = MobileTaskCenter(
            storageRoot: tempRoot,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        let queued = first.enqueueArchiveDownload(
            profileID: profileID,
            profileName: "NAS",
            remotePaths: ["/Share/A", "/Share/B"],
            archiveFileName: "Bundle.zip"
        )

        let reloaded = MobileTaskCenter(
            storageRoot: tempRoot,
            notificationPoster: { _, _, _, _ in },
            autoRunEnabled: false
        )
        let restored = reloaded.tasks.first(where: { $0.id == queued.id })
        XCTAssertEqual(restored?.archiveRemotePaths, ["/Share/A", "/Share/B"])
        XCTAssertEqual(restored?.isArchiveDownload, true)
    }

    private func writeManifest(_ tasks: [MobileTransferTask]) throws {
        struct Envelope: Codable { let version: Int; let tasks: [MobileTransferTask] }
        try FileManager.default.createDirectory(at: tempRoot, withIntermediateDirectories: true)
        let data = try JSONEncoder().encode(Envelope(version: 1, tasks: tasks))
        try data.write(to: tempRoot.appendingPathComponent("tasks-v1.json"), options: .atomic)
    }

    private func waitUntil(_ condition: @MainActor () -> Bool) async throws {
        for _ in 0..<200 {
            if condition() { return }
            try await Task.sleep(for: .milliseconds(15))
        }
        XCTFail("等待异步任务完成超时")
    }
}
