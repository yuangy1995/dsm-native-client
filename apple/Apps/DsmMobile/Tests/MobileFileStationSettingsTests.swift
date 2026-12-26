import DsmCore
import Foundation
import SwiftUI
import XCTest
@testable import DsmMobile

private actor StubFileStationSettingsDriver: MobileFileStationSettingsDriver {
    var access = FileStationAdvancedAccess(isAdministrator: true, writesEnabled: true)
    var settings: FileStationSettings
    var theme: FileStationSharingTheme
    var bandwidthPages: [FileStationBandwidthEntry.OwnerType: [FileStationBandwidthEntry]] = [:]
    var nextChangeResult: MutationResult
    var nextReviewResult: MutationResult
    var recordedChanges: [FileStationSettingsChange] = []
    var reviewCallCount = 0

    init(profileID: UUID) throws {
        self.settings = FileStationSettings(
            profileID: profileID,
            recordsTransfers: false,
            usesDefaultPermissions: true,
            showsAccounts: true,
            sharing: .administrators,
            fileRequests: .administrators,
            remoteMounts: .administrators,
            isoMounts: .administrators,
            sharingAccounts: [],
            requestAccounts: [],
            defaultLinkLimit: 0,
            bandwidth: .disabled,
            schedule: "",
            usesCustomSharingPage: false
        )
        self.theme = FileStationSharingTheme(
            profileID: profileID,
            customLogo: false,
            customBackground: true,
            logoPosition: .topLeft,
            backgroundPosition: .fill,
            backgroundColor: "#FFFFFF",
            footer: "LanStash",
            footerUsesHTML: false
        )
        self.nextChangeResult = try MutationResult(
            status: .confirmedSuccess,
            operation: "fileStationSettings",
            submitted: true,
            requiresRefresh: false,
            counts: .init(succeeded: 1, failed: 0, unknown: 0)
        )
        self.nextReviewResult = self.nextChangeResult
    }

    func setAccess(_ value: FileStationAdvancedAccess) { access = value }
    func setNextChangeResult(_ value: MutationResult) { nextChangeResult = value }
    func setNextReviewResult(_ value: MutationResult) { nextReviewResult = value }
    func setBandwidth(_ ownerType: FileStationBandwidthEntry.OwnerType, entries: [FileStationBandwidthEntry]) {
        bandwidthPages[ownerType] = entries
    }

    func loadAccess() async throws -> FileStationAdvancedAccess { access }
    func loadSettings() async throws -> FileStationSettings { settings }

    func listPolicyAccounts(
        kind: FileStationPrincipal.Kind,
        query: String,
        offset: Int,
        limit: Int
    ) async throws -> FileStationPolicyAccountPage {
        FileStationPolicyAccountPage(items: [], total: 0, nextOffset: 0)
    }

    func listBandwidth(
        ownerType: FileStationBandwidthEntry.OwnerType,
        offset: Int,
        limit: Int
    ) async throws -> FileStationBandwidthPage {
        let items = bandwidthPages[ownerType] ?? []
        return FileStationBandwidthPage(items: items, total: items.count, nextOffset: items.count)
    }

    func loadSharingTheme() async throws -> FileStationSharingTheme { theme }

    func changeSettings(_ change: FileStationSettingsChange, confirmed: Bool) async throws -> MutationResult {
        recordedChanges.append(change)
        if nextChangeResult.status == .confirmedSuccess {
            switch change {
            case .general(_, let updated): settings = updated
            case .theme(_, let updated): theme = updated
            default: break
            }
        }
        return nextChangeResult
    }

    func reviewSettings(_ change: FileStationSettingsChange) async throws -> MutationResult {
        reviewCallCount += 1
        if nextReviewResult.status == .confirmedSuccess {
            switch change {
            case .general(_, let updated): settings = updated
            case .theme(_, let updated): theme = updated
            default: break
            }
        }
        return nextReviewResult
    }
}

private actor StubBackgroundTasksDriver: MobileFileBackgroundTasksDriver {
    var tasks: [FileBackgroundTaskSummary] = []
    nonisolated let stoppableIDs: Set<String>
    var controlResults: [String: MutationResult] = [:]
    var controlCalls: [(id: String, clearFinished: Bool)] = []
    var holdControlContinuation = false
    private var controlGate: CheckedContinuation<Void, Never>?

    init(tasks: [FileBackgroundTaskSummary], stoppableIDs: Set<String>) {
        self.tasks = tasks
        self.stoppableIDs = stoppableIDs
    }

    func setResult(for id: String, _ result: MutationResult) {
        controlResults[id] = result
    }

    func enableControlGate() {
        holdControlContinuation = true
    }

    func releaseControlGate() {
        holdControlContinuation = false
        controlGate?.resume()
        controlGate = nil
    }

    func listBackgroundTasks(offset: Int, limit: Int) async throws -> FileBackgroundTaskPage {
        FileBackgroundTaskPage(
            tasks: tasks,
            offset: offset,
            nextOffset: offset + tasks.count,
            total: tasks.count,
            hasMore: false
        )
    }

    @MainActor
    func canStopBackgroundTask(_ task: FileBackgroundTaskSummary) -> Bool {
        task.state == .active && stoppableIDs.contains(task.id)
    }

    func controlBackgroundTask(_ task: FileBackgroundTaskSummary, clearFinished: Bool) async throws -> MutationResult {
        controlCalls.append((task.id, clearFinished))
        if holdControlContinuation {
            await withCheckedContinuation { continuation in
                controlGate = continuation
            }
        }
        let result = try controlResults[task.id] ?? MutationResult(
            status: .confirmedSuccess,
            operation: clearFinished ? "backgroundTaskClear" : "backgroundTaskStop",
            submitted: true,
            requiresRefresh: false,
            counts: .init(succeeded: 1, failed: 0, unknown: 0)
        )
        if result.status == .confirmedSuccess {
            if clearFinished {
                tasks.removeAll { $0.id == task.id }
            } else if let idx = tasks.firstIndex(where: { $0.id == task.id }) {
                let old = tasks[idx]
                tasks[idx] = FileBackgroundTaskSummary(
                    id: old.id,
                    kind: old.kind,
                    state: .finished,
                    progress: 1.0,
                    createdAt: old.createdAt,
                    processedItemCount: old.processedItemCount,
                    totalItemCount: old.totalItemCount,
                    processedBytes: old.processedBytes,
                    totalBytes: old.totalBytes,
                    apiVersion: old.apiVersion,
                    method: old.method
                )
            }
        }
        return result
    }
}

@MainActor
final class MobileFileStationSettingsTests: XCTestCase {
    func test非管理员降级只读且禁止保存常规与分享页设置() async throws {
        let profileID = UUID()
        let driver = try StubFileStationSettingsDriver(profileID: profileID)
        await driver.setAccess(FileStationAdvancedAccess(isAdministrator: false, writesEnabled: true))
        let store = MobileFileStationSettingsStore(driver: driver)

        await store.loadInitial()
        await store.loadTheme(force: true)

        XCTAssertFalse(store.isAdminWritable)
        XCTAssertEqual(store.readOnlyNoticeKey, "files.advanced.adminRequired")
        store.generalDraft?.recordsTransfers = true
        XCTAssertTrue(store.generalHasChanges)
        XCTAssertFalse(store.canSaveGeneral)

        store.themeDraft?.footer = "Updated"
        XCTAssertTrue(store.themeHasChanges)
        XCTAssertFalse(store.canSaveTheme)

        let result = await store.saveGeneral()
        XCTAssertNil(result)
        let recorded = await driver.recordedChanges
        XCTAssertTrue(recorded.isEmpty)
    }

    func test常规设置差量提交与未确认回读刷新闭环() async throws {
        let profileID = UUID()
        let driver = try StubFileStationSettingsDriver(profileID: profileID)
        let unverified = try MutationResult(
            status: .submittedButUnverified,
            operation: "fileStationSettings",
            submitted: true,
            requiresRefresh: true,
            counts: .init(succeeded: 0, failed: 0, unknown: 1)
        )
        let confirmed = try MutationResult(
            status: .confirmedSuccess,
            operation: "fileStationSettings",
            submitted: true,
            requiresRefresh: false,
            counts: .init(succeeded: 1, failed: 0, unknown: 0)
        )
        await driver.setNextChangeResult(unverified)
        await driver.setNextReviewResult(confirmed)

        let store = MobileFileStationSettingsStore(driver: driver)
        await store.loadInitial()
        XCTAssertFalse(store.generalHasChanges)

        store.generalDraft?.recordsTransfers = true
        store.generalDraft?.defaultLinkLimit = 25
        XCTAssertTrue(store.canSaveGeneral)

        let firstResult = await store.saveGeneral()
        XCTAssertEqual(firstResult?.status, .submittedButUnverified)
        XCTAssertNotNil(store.pendingGeneralChange)
        XCTAssertFalse(store.canSaveGeneral)

        let reviewResult = await store.refreshGeneralPending()
        XCTAssertEqual(reviewResult?.status, .confirmedSuccess)
        XCTAssertNil(store.pendingGeneralChange)
        XCTAssertEqual(store.generalBaseline?.recordsTransfers, true)
        XCTAssertEqual(store.generalBaseline?.defaultLinkLimit, 25)
        let reviews = await driver.reviewCallCount
        XCTAssertEqual(reviews, 1)
    }

    func test限速校验拦截未配置回写与非法速率() {
        let profileID = UUID()
        let inherited = FileStationBandwidthEntry(
            profileID: profileID,
            name: "alice",
            ownerType: .localUser,
            policy: .notConfigured,
            schedule: "",
            uploadLimit: 0,
            downloadLimit: 0,
            alternateUploadLimit: 0,
            alternateDownloadLimit: 0
        )
        XCTAssertFalse(MobileFileStationSettingsStore.isValidBandwidth(inherited))

        var tooLow = inherited
        tooLow.policy = .enabled
        tooLow.uploadLimit = 5
        XCTAssertFalse(MobileFileStationSettingsStore.isValidBandwidth(tooLow))

        var validEnabled = inherited
        validEnabled.policy = .enabled
        validEnabled.uploadLimit = 0
        validEnabled.downloadLimit = 500
        XCTAssertTrue(MobileFileStationSettingsStore.isValidBandwidth(validEnabled))

        var invalidSchedule = validEnabled
        invalidSchedule.policy = .scheduled
        invalidSchedule.schedule = "111"
        XCTAssertFalse(MobileFileStationSettingsStore.isValidBandwidth(invalidSchedule))

        invalidSchedule.schedule = String(repeating: "2", count: 168)
        XCTAssertTrue(MobileFileStationSettingsStore.isValidBandwidth(invalidSchedule))
    }

    func test分享页主题校验页脚长度换行颜色与图片前置约束() {
        let profileID = UUID()
        let baseline = FileStationSharingTheme(
            profileID: profileID,
            customLogo: false,
            customBackground: true,
            logoPosition: .topLeft,
            backgroundPosition: .fill,
            backgroundColor: "#112233",
            footer: "Hello",
            footerUsesHTML: false
        )

        var enableLogoWithoutImage = baseline
        enableLogoWithoutImage.customLogo = true
        XCTAssertTrue(MobileFileStationSettingsStore.needsNewThemeImage(baseline: baseline, updated: enableLogoWithoutImage))
        XCTAssertFalse(MobileFileStationSettingsStore.isValidTheme(baseline: baseline, updated: enableLogoWithoutImage))

        var multilineFooter = baseline
        multilineFooter.footer = "line1\nline2"
        XCTAssertFalse(MobileFileStationSettingsStore.isValidTheme(baseline: baseline, updated: multilineFooter))

        var disableExistingBg = baseline
        disableExistingBg.customBackground = false
        disableExistingBg.backgroundColor = "#336699"
        disableExistingBg.footer = "Updated Footer"
        XCTAssertTrue(MobileFileStationSettingsStore.isValidTheme(baseline: baseline, updated: disableExistingBg))

        let color = MobileFileStationSettingsStore.color(fromHex: "#336699")
        XCTAssertEqual(MobileFileStationSettingsStore.hexString(from: color), "#336699")
    }

    func test后台任务停止清理门禁与防重复提交() async throws {
        let now = Date()
        let activeTask = FileBackgroundTaskSummary(
            id: "task-active",
            kind: .copyOrMove,
            state: .active,
            progress: 0.45,
            createdAt: now,
            processedItemCount: 4,
            totalItemCount: 10,
            processedBytes: 2048,
            totalBytes: 4096,
            apiVersion: 3,
            method: "start"
        )
        let finishedTask = FileBackgroundTaskSummary(
            id: "task-finished",
            kind: .compress,
            state: .finished,
            progress: 1.0,
            createdAt: now,
            processedItemCount: 3,
            totalItemCount: 3,
            processedBytes: 1024,
            totalBytes: 1024,
            apiVersion: 3,
            method: "start"
        )
        let legacyFinished = FileBackgroundTaskSummary(
            id: "task-no-time",
            kind: .delete,
            state: .finished,
            progress: 1.0,
            createdAt: nil,
            processedItemCount: nil,
            totalItemCount: nil,
            processedBytes: nil,
            totalBytes: nil,
            apiVersion: 2,
            method: "start"
        )
        let driver = StubBackgroundTasksDriver(
            tasks: [activeTask, finishedTask, legacyFinished],
            stoppableIDs: ["task-active"]
        )
        let store = MobileFileBackgroundTasksStore(driver: driver)
        await store.refresh()

        XCTAssertTrue(store.canStopTask(activeTask))
        XCTAssertFalse(MobileFileBackgroundTasksStore.canClearTask(activeTask))
        XCTAssertTrue(MobileFileBackgroundTasksStore.canClearTask(finishedTask))
        XCTAssertFalse(MobileFileBackgroundTasksStore.canClearTask(legacyFinished))
        XCTAssertEqual(store.clearableFinishedTasks.map(\.id), ["task-finished"])

        // 并发重复点击同一停止任务时必须拦截第二次提交
        await driver.enableControlGate()
        let firstCall = Task { await store.controlTask(activeTask, clearFinished: false) }
        try await Task.sleep(for: .milliseconds(40))
        XCTAssertTrue(store.controllingTaskIDs.contains("task-active"))
        let duplicateResult = await store.controlTask(activeTask, clearFinished: false)
        XCTAssertNil(duplicateResult)
        await driver.releaseControlGate()
        let firstResult = await firstCall.value
        XCTAssertEqual(firstResult?.status, .confirmedSuccess)

        let calls = await driver.controlCalls
        XCTAssertEqual(calls.count, 1)
        XCTAssertEqual(calls[0].id, "task-active")
        XCTAssertFalse(calls[0].clearFinished)

        // 批量清理已完成任务仅操作满足条件的 finished 任务
        await store.clearAllFinishedTasks()
        XCTAssertFalse(store.tasks.contains { $0.id == "task-finished" })
        XCTAssertTrue(store.tasks.contains { $0.id == "task-no-time" })
    }
}
