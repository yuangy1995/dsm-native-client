import DsmCore
import DsmLocalization
import Foundation
import XCTest
@testable import DsmMobile

@MainActor
final class MobileNasAdminTests: XCTestCase {

    // MARK: - 存储健康状态与 RAID 本地化映射

    func test存储健康状态识别status_level_normal且不暴露原始标记() {
        let normal = MobileStorageStatusMapper.health(for: "status_level_normal")
        XCTAssertEqual(normal.level, .healthy)
        XCTAssertEqual(normal.titleKey, "ios.nas.storage.status.healthy")
        XCTAssertFalse(normal.title.contains("status_level_normal"))

        let degraded = MobileStorageStatusMapper.health(for: "degraded")
        XCTAssertEqual(degraded.level, .warning)
        XCTAssertEqual(degraded.titleKey, "ios.nas.storage.status.degraded")

        let crashed = MobileStorageStatusMapper.health(for: "crashed")
        XCTAssertEqual(crashed.level, .critical)
        XCTAssertEqual(crashed.titleKey, "ios.nas.storage.status.crashed")

        let scrubbing = MobileStorageStatusMapper.health(for: "expanding")
        XCTAssertEqual(scrubbing.level, .working)
        XCTAssertEqual(scrubbing.titleKey, "ios.nas.storage.status.working")

        let unknown = MobileStorageStatusMapper.health(for: "some_internal_raw_token")
        XCTAssertEqual(unknown.level, .unknown)
        XCTAssertFalse(unknown.title.contains("some_internal_raw_token"))
    }

    func testRAID与单盘模式本地化映射无原始内部键泄露() {
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "single"), "ios.nas.storage.raid.single")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "basic"), "ios.nas.storage.raid.basic")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "shr"), "ios.nas.storage.raid.shr")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "shr_2"), "ios.nas.storage.raid.shr2")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "raid_1"), "ios.nas.storage.raid.raid1")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "raid_5"), "ios.nas.storage.raid.raid5")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: "jbod"), "ios.nas.storage.raid.jbod")
        XCTAssertEqual(MobileStorageStatusMapper.raidTitleKey(for: nil), "ios.nas.storage.raid.unknown")

        let localizedSingle = MobileStorageStatusMapper.localizedRaidMode("single")
        XCTAssertFalse(localizedSingle.isEmpty)
        XCTAssertNotEqual(localizedSingle, "single")
    }

    // MARK: - 套件后台升级防假成功、生命周期保活与两阶段状态机

    func test套件升级后版本号未变化绝不报成功() async {
        let profileID = UUID()
        let driver = MockPackageOperationDriver(
            startPhase: .installing,
            advanceSequence: [
                .init(id: UUID(), packageName: "DemoPkg", completedCount: 0, totalCount: 1, phase: .installing, fraction: 0.6),
                .init(id: UUID(), packageName: "DemoPkg", completedCount: 1, totalCount: 1, phase: .completed, fraction: 1.0)
            ],
            // 服务端宣称 completed，但强制回读 loadPackages 依然返回旧版本 1.0.0！
            installedPackagesProvider: {
                [Self.makePackage(id: "DemoPkg", version: "1.0.0", status: "running")]
            }
        )
        let manager = MobilePackageOperationManager(
            pollInterval: .zero,
            verificationInterval: .zero,
            maxPollAttempts: 10,
            maxVerificationAttempts: 2,
            sleep: { _ in }
        )

        let key = manager.startOperation(
            profileID: profileID,
            packageID: "DemoPkg",
            packageName: "DemoPkg",
            catalogID: "DemoPkg:stable",
            previousVersion: "1.0.0",
            targetVersion: "2.0.0",
            driver: driver
        )
        await manager.waitForOperation(key)

        let state = manager.state(for: profileID, packageID: "DemoPkg")
        XCTAssertEqual(state?.phase, .failed)
        XCTAssertNotNil(state?.errorMessage)
        let loadCount = await driver.loadPackagesCallCount
        XCTAssertGreaterThanOrEqual(loadCount, 1)
    }

    func test快速升级版本号真实变更后报成功且步骤数为3() async {
        let profileID = UUID()
        let driver = MockPackageOperationDriver(
            startPhase: .installing,
            advanceSequence: [
                .init(id: UUID(), packageName: "QuickPkg", completedCount: 0, totalCount: 1, phase: .installing, fraction: 0.5),
                .init(id: UUID(), packageName: "QuickPkg", completedCount: 1, totalCount: 1, phase: .completed, fraction: 1.0)
            ],
            installedPackagesProvider: {
                [Self.makePackage(id: "QuickPkg", version: "2.0.0", status: "running")]
            }
        )
        let manager = MobilePackageOperationManager(
            pollInterval: .zero,
            verificationInterval: .zero,
            maxPollAttempts: 10,
            maxVerificationAttempts: 2,
            sleep: { _ in }
        )

        let key = manager.startOperation(
            profileID: profileID,
            packageID: "QuickPkg",
            packageName: "QuickPkg",
            catalogID: "QuickPkg:stable",
            previousVersion: "1.0.0",
            targetVersion: "2.0.0",
            driver: driver
        )
        await manager.waitForOperation(key)

        let state = manager.state(for: profileID, packageID: "QuickPkg")
        XCTAssertEqual(state?.phase, .succeeded)
        XCTAssertEqual(state?.isTwoPhase, false)
        XCTAssertEqual(state?.totalSteps, 3)
        XCTAssertEqual(state?.stepIndex, 3)
    }

    func test非快速两阶段升级完成下载校验自动安装并核验版本() async {
        let profileID = UUID()
        let jobID = UUID()
        let noPromptConfig = NasPackageInstallConfiguration(
            packageName: "ThirdPartyPkg",
            version: "3.1.0",
            license: nil,
            fields: [],
            volumes: [NasPackageInstallVolume(id: "/volume1", name: "Volume 1")],
            defaultVolumeID: "/volume1",
            canStart: true,
            requiresRestart: false
        )
        let driver = MockPackageOperationDriver(
            jobID: jobID,
            startPhase: .downloading,
            advanceSequence: [
                .init(id: jobID, packageName: "ThirdPartyPkg", completedCount: 0, totalCount: 1, phase: .downloading, fraction: 0.5),
                .init(id: jobID, packageName: "ThirdPartyPkg", completedCount: 0, totalCount: 1, phase: .needsOptions, fraction: 1.0, configuration: noPromptConfig),
                .init(id: jobID, packageName: "ThirdPartyPkg", completedCount: 1, totalCount: 1, phase: .completed, fraction: 1.0)
            ],
            installedPackagesProvider: {
                [Self.makePackage(id: "ThirdPartyPkg", version: "3.1.0", status: "running")]
            }
        )
        let manager = MobilePackageOperationManager(
            pollInterval: .zero,
            verificationInterval: .zero,
            maxPollAttempts: 10,
            maxVerificationAttempts: 2,
            sleep: { _ in }
        )

        let key = manager.startOperation(
            profileID: profileID,
            packageID: "ThirdPartyPkg",
            packageName: "ThirdPartyPkg",
            catalogID: "ThirdPartyPkg:stable",
            previousVersion: "3.0.0",
            targetVersion: "3.1.0",
            driver: driver
        )
        await manager.waitForOperation(key)

        let state = manager.state(for: profileID, packageID: "ThirdPartyPkg")
        XCTAssertEqual(state?.phase, .succeeded)
        XCTAssertEqual(state?.isTwoPhase, true)
        XCTAssertEqual(state?.totalSteps, 4)
        let configureCount = await driver.configureCallCount
        XCTAssertEqual(configureCount, 1)
    }

    func test含许可协议的非快速安装包暂停等待确认并在提交后继续核验() async {
        let profileID = UUID()
        let jobID = UUID()
        let configWithLicense = NasPackageInstallConfiguration(
            packageName: "LicensedPkg",
            version: "2.0.0",
            license: "End User License Agreement",
            fields: [],
            volumes: [NasPackageInstallVolume(id: "/volume1", name: "Volume 1")],
            defaultVolumeID: "/volume1",
            canStart: true,
            requiresRestart: false
        )
        let driver = MockPackageOperationDriver(
            jobID: jobID,
            startPhase: .downloading,
            advanceSequence: [
                .init(id: jobID, packageName: "LicensedPkg", completedCount: 0, totalCount: 1, phase: .needsOptions, fraction: 1.0, configuration: configWithLicense),
                .init(id: jobID, packageName: "LicensedPkg", completedCount: 1, totalCount: 1, phase: .completed, fraction: 1.0)
            ],
            installedPackagesProvider: {
                [Self.makePackage(id: "LicensedPkg", version: "2.0.0", status: "running")]
            }
        )
        let manager = MobilePackageOperationManager(
            pollInterval: .zero,
            verificationInterval: .zero,
            maxPollAttempts: 10,
            maxVerificationAttempts: 2,
            sleep: { _ in }
        )

        let key = manager.startOperation(
            profileID: profileID,
            packageID: "LicensedPkg",
            packageName: "LicensedPkg",
            catalogID: "LicensedPkg:stable",
            previousVersion: nil,
            targetVersion: "2.0.0",
            driver: driver
        )
        await manager.waitForOperation(key)

        // 停留在等待用户确认许可状态，未提前报成功
        let paused = manager.state(for: profileID, packageID: "LicensedPkg")
        XCTAssertEqual(paused?.phase, .awaitingOptions)
        XCTAssertEqual(paused?.isTwoPhase, true)
        XCTAssertNotNil(paused?.pendingConfiguration)

        // 模拟视图销毁重建后仍可通过全局管理器提交选项并完成安装
        manager.submitOptions(
            key: key,
            volumeID: "/volume1",
            startAfterInstall: true,
            licenseAccepted: true,
            values: [:]
        )
        await manager.waitForOperation(key)

        let finished = manager.state(for: profileID, packageID: "LicensedPkg")
        XCTAssertEqual(finished?.phase, .succeeded)
    }

    func test视图持有者释放后后台升级状态仍在全局管理器中保留() async {
        let profileID = UUID()
        let manager = MobilePackageOperationManager(
            pollInterval: .zero,
            verificationInterval: .zero,
            maxPollAttempts: 10,
            maxVerificationAttempts: 1,
            sleep: { _ in }
        )
        final class TransientViewHolder {
            var key: MobilePackageOperationKey?
        }

        let driver = MockPackageOperationDriver(
            startPhase: .installing,
            advanceSequence: [
                .init(id: UUID(), packageName: "PersistPkg", completedCount: 1, totalCount: 1, phase: .completed, fraction: 1.0)
            ],
            installedPackagesProvider: {
                [Self.makePackage(id: "PersistPkg", version: "1.2.0", status: "running")]
            }
        )

        var holder: TransientViewHolder? = TransientViewHolder()
        let key = manager.startOperation(
            profileID: profileID,
            packageID: "PersistPkg",
            packageName: "PersistPkg",
            catalogID: "PersistPkg:stable",
            previousVersion: "1.1.0",
            targetVersion: "1.2.0",
            driver: driver
        )
        holder?.key = key
        // 模拟离开页面销毁临时持有者
        holder = nil

        await manager.waitForOperation(key)
        XCTAssertEqual(manager.state(for: profileID, packageID: "PersistPkg")?.phase, .succeeded)
    }

    // MARK: - 计划任务启停逻辑（含已停用任务重新启用）

    func test计划任务支持停用已启用任务以及重新启用已停用任务() async throws {
        let enabledTask = NasScheduledTask(
            id: "12",
            name: "Nightly Backup",
            owner: "root",
            realOwner: "root",
            type: "script",
            action: nil,
            isEnabled: true,
            nextTriggerDescription: "2026-12-04 02:00",
            canRun: true,
            canEdit: true,
            isEnabledKnown: true
        )
        let disabledTask = NasScheduledTask(
            id: "15",
            name: "Weekly Clean",
            owner: "admin",
            realOwner: "admin",
            type: "recycle",
            action: nil,
            isEnabled: false,
            nextTriggerDescription: nil,
            canRun: true,
            canEdit: false,
            isEnabledKnown: true
        )
        let driver = MockScheduledTaskDriver(tasks: [enabledTask, disabledTask])

        // 1. 停用已启用任务
        let afterDisable = try await MobileScheduledTaskToggleCoordinator.setEnabled(
            task: enabledTask,
            enabled: false,
            driver: driver
        )
        XCTAssertEqual(afterDisable.first(where: { $0.id == "12" })?.isEnabled, false)

        // 2. 重新启用原本已停用的任务（哪怕不是 script 类型也能通过 set_enable 正常重新启用）
        let afterEnable = try await MobileScheduledTaskToggleCoordinator.setEnabled(
            task: disabledTask,
            enabled: true,
            driver: driver
        )
        XCTAssertEqual(afterEnable.first(where: { $0.id == "15" })?.isEnabled, true)

        let calls = await driver.recordedCalls
        XCTAssertEqual(calls.count, 2)
        XCTAssertEqual(calls[0].id, 12)
        XCTAssertEqual(calls[0].enabled, false)
        XCTAssertEqual(calls[1].id, 15)
        XCTAssertEqual(calls[1].enabled, true)
    }

    func test计划任务回读状态未翻转时绝不误报成功() async {
        let disabledTask = NasScheduledTask(
            id: "20",
            name: "Stubborn Task",
            owner: "root",
            realOwner: "root",
            type: "script",
            action: nil,
            isEnabled: false,
            nextTriggerDescription: nil,
            canRun: true,
            canEdit: true,
            isEnabledKnown: true
        )
        let driver = MockScheduledTaskDriver(tasks: [disabledTask], ignoreMutations: true)

        do {
            _ = try await MobileScheduledTaskToggleCoordinator.setEnabled(
                task: disabledTask,
                enabled: true,
                driver: driver
            )
            XCTFail("状态未变化时不应报告成功")
        } catch {
            // 预期报错
        }
    }

    // MARK: - 系统日志多维筛选（时间 × 级别 × 搜索）

    func test系统日志时间级别与搜索多维组合筛选() {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 0) ?? .gmt
        let now = Date(timeIntervalSince1970: 1_764_800_000) // 2025-12-03 22:13:20 UTC

        let entries: [NasLogEntry] = [
            NasLogEntry(id: "1", date: now.addingTimeInterval(-3_600), source: "System", level: "err", account: "admin", message: "Disk 1 I/O error detected"),
            NasLogEntry(id: "2", date: now.addingTimeInterval(-2 * 86_400), source: "System", level: "warn", account: "system", message: "Temperature warning on fan"),
            NasLogEntry(id: "3", date: now.addingTimeInterval(-10 * 86_400), source: "Connection", level: "info", account: "alice", message: "User signed in via SMB"),
            NasLogEntry(id: "4", date: now.addingTimeInterval(-45 * 86_400), source: "System", level: "crit", account: "root", message: "Volume crashed alert")
        ]

        // 严重级别归一
        XCTAssertEqual(MobileNasLogFilter.classifyLevel("err"), .error)
        XCTAssertEqual(MobileNasLogFilter.classifyLevel("crit"), .error)
        XCTAssertEqual(MobileNasLogFilter.classifyLevel("warn"), .warning)
        XCTAssertEqual(MobileNasLogFilter.classifyLevel("notice"), .info)

        // 今天 + 全部级别
        let todayOnly = MobileNasLogFilter.filter(entries: entries, timeRange: .today, severity: .all, query: "", now: now, calendar: calendar)
        XCTAssertEqual(todayOnly.map(\.id), ["1"])

        // 近 7 天 + 警告
        let weekWarnings = MobileNasLogFilter.filter(entries: entries, timeRange: .last7Days, severity: .warning, query: "", now: now, calendar: calendar)
        XCTAssertEqual(weekWarnings.map(\.id), ["2"])

        // 近 30 天 + 搜索账号 alice
        let monthAlice = MobileNasLogFilter.filter(entries: entries, timeRange: .last30Days, severity: .all, query: "alice", now: now, calendar: calendar)
        XCTAssertEqual(monthAlice.map(\.id), ["3"])

        // 全部时间 + 错误 + 搜索 "crash"
        let allErrorsCrash = MobileNasLogFilter.filter(entries: entries, timeRange: .all, severity: .error, query: "crash", now: now, calendar: calendar)
        XCTAssertEqual(allErrorsCrash.map(\.id), ["4"])

        // 严重级别实时计数随时间范围与搜索联动
        let allCounts = MobileNasLogFilter.severityCounts(entries: entries, timeRange: .all, now: now, calendar: calendar)
        XCTAssertEqual(allCounts.all, 4)
        XCTAssertEqual(allCounts.error, 2)
        XCTAssertEqual(allCounts.warning, 1)
        XCTAssertEqual(allCounts.info, 1)

        let weekCounts = MobileNasLogFilter.severityCounts(entries: entries, timeRange: .last7Days, now: now, calendar: calendar)
        XCTAssertEqual(weekCounts.all, 2)
        XCTAssertEqual(weekCounts.error, 1)
        XCTAssertEqual(weekCounts.warning, 1)
        XCTAssertEqual(weekCounts.info, 0)
    }

    // MARK: - 存储命名本地化、套件五分类筛选与危险任务识别

    func test存储池存储空间与硬盘名称本地化且原样保留自定义名称() {
        let pool1 = MobileStorageStatusMapper.localizedPoolName("storage_pool_1")
        XCTAssertTrue(pool1.contains("1"))
        XCTAssertFalse(pool1.contains("storage_pool_"))

        let reusePool2 = MobileStorageStatusMapper.localizedPoolName("reuse_2")
        XCTAssertTrue(reusePool2.contains("2"))
        XCTAssertFalse(reusePool2.contains("reuse_"))

        let vol1 = MobileStorageStatusMapper.localizedVolumeName("volume_1")
        XCTAssertTrue(vol1.contains("1"))
        XCTAssertFalse(vol1.contains("volume_"))

        let drive3 = MobileStorageStatusMapper.localizedDriveName("Drive 3")
        XCTAssertTrue(drive3.contains("3"))

        XCTAssertEqual(MobileStorageStatusMapper.localizedPoolName("MediaPool"), "MediaPool")
        XCTAssertEqual(MobileStorageStatusMapper.localizedVolumeName("FastNVMe"), "FastNVMe")
        XCTAssertFalse(MobileStorageStatusMapper.localizedDiskUsedBy("unused").isEmpty)
        XCTAssertFalse(MobileStorageStatusMapper.localizedDiskUsedBy("hot_spare").isEmpty)
        XCTAssertFalse(MobileStorageStatusMapper.localizedDiskUsedBy("ssd_cache").isEmpty)
        XCTAssertEqual(MobileStorageStatusMapper.localizedDiskUsedBy("storage_pool_1"), pool1)
    }

    func test套件中心五分类筛选精确区分已安装可更新官方社群与全部来源() {
        XCTAssertEqual(MobileNasPackageFilter.allCases, [.installed, .updatable, .official, .community, .allSources])

        let installedOfficial = MobileNasPackageRow(
            id: "PhotoStation",
            name: "Synology Photos",
            installed: Self.makePackage(id: "PhotoStation", version: "1.5.0", status: "running"),
            catalog: NasPackageCatalogEntry(packageID: "PhotoStation", name: "Synology Photos", version: "1.6.0", isOfficial: true, installedVersion: "1.5.0", isUpdateAvailable: true)
        )
        let installedNoCatalog = MobileNasPackageRow(
            id: "LocalTool",
            name: "Local Tool",
            installed: Self.makePackage(id: "LocalTool", version: "1.0.0", status: "stopped"),
            catalog: nil
        )
        let officialCatalogOnly = MobileNasPackageRow(
            id: "Docker",
            name: "Container Manager",
            installed: nil,
            catalog: NasPackageCatalogEntry(packageID: "Docker", name: "Container Manager", version: "24.0.2", isOfficial: true)
        )
        let communityCatalogOnly = MobileNasPackageRow(
            id: "SynoCommunityTool",
            name: "Community Tool",
            installed: nil,
            catalog: NasPackageCatalogEntry(packageID: "SynoCommunityTool", name: "Community Tool", version: "2.1.0", isOfficial: false)
        )
        let rows = [installedOfficial, installedNoCatalog, officialCatalogOnly, communityCatalogOnly]

        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .installed, query: "").map(\.id), ["PhotoStation", "LocalTool"])
        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .updatable, query: "").map(\.id), ["PhotoStation"])
        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .official, query: "").map(\.id), ["PhotoStation", "Docker"])
        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .community, query: "").map(\.id), ["SynoCommunityTool"])
        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .allSources, query: "").count, 4)
        XCTAssertEqual(MobileNasPackageFilter.filter(rows: rows, filter: .allSources, query: "container").map(\.id), ["Docker"])
    }

    func test计划任务电源危险操作与系统账号徽章识别() {
        let rebootTask = NasScheduledTask(
            id: "99", name: "Nightly Reboot", owner: "root", realOwner: "root",
            type: "reboot", action: nil, isEnabled: true, nextTriggerDescription: nil,
            canRun: true, canEdit: true, isEnabledKnown: true
        )
        let normalTask = NasScheduledTask(
            id: "100", name: "Sync Logs", owner: "admin", realOwner: "admin",
            type: "script", action: "echo hi", isEnabled: true, nextTriggerDescription: nil,
            canRun: true, canEdit: true, isEnabledKnown: true
        )
        XCTAssertTrue(MobileNasMetricFormatter.isPowerScheduledTask(rebootTask))
        XCTAssertFalse(MobileNasMetricFormatter.isPowerScheduledTask(normalTask))

        XCTAssertTrue(MobileNasMetricFormatter.isSystemAccount(
            NasAccount(id: "u1", name: "admin", kind: .user, numericID: 1024, description: nil)
        ))
        XCTAssertTrue(MobileNasMetricFormatter.isSystemAccount(
            NasAccount(id: "u2", name: "Guest", kind: .user, numericID: 1025, description: nil, isExpired: true)
        ))
        XCTAssertFalse(MobileNasMetricFormatter.isSystemAccount(
            NasAccount(id: "u3", name: "alice", kind: .user, numericID: 1026, description: nil)
        ))
    }

    // MARK: - 测试辅助

    private nonisolated static func makePackage(id: String, version: String, status: String) -> NasPackage {
        NasPackage(
            id: id,
            name: id,
            version: version,
            status: status,
            statusDescription: nil,
            packageDescription: nil,
            installType: "user",
            installedAt: nil
        )
    }
}

private actor MockPackageOperationDriver: MobilePackageOperationDriver {
    private let jobID: UUID
    private let startPhase: NasPackageInstallProgress.Phase
    private var advanceQueue: [NasPackageInstallProgress]
    private let installedPackagesProvider: @Sendable () -> [NasPackage]
    private(set) var loadPackagesCallCount = 0
    private(set) var configureCallCount = 0

    init(
        jobID: UUID = UUID(),
        startPhase: NasPackageInstallProgress.Phase,
        advanceSequence: [NasPackageInstallProgress],
        installedPackagesProvider: @escaping @Sendable () -> [NasPackage]
    ) {
        self.jobID = jobID
        self.startPhase = startPhase
        self.advanceQueue = advanceSequence
        self.installedPackagesProvider = installedPackagesProvider
    }

    func preparePackageInstallation(catalogIDs: [String]) async throws -> NasPackageInstallPlan {
        let id = catalogIDs.first ?? "Demo:stable"
        let pkgID = id.split(separator: ":").first.map(String.init) ?? id
        let entry = NasPackageCatalogEntry(packageID: pkgID, name: pkgID, version: "2.0.0")
        let item = NasPackageInstallItem(
            package: entry,
            volumes: [NasPackageInstallVolume(id: "/volume1", name: "Volume 1")],
            defaultVolumeID: "/volume1"
        )
        return NasPackageInstallPlan(items: [item])
    }

    func startPackageInstallation(planID: UUID, volumes: [String: String], startAfterInstall: Bool) async throws -> NasPackageInstallProgress {
        NasPackageInstallProgress(
            id: jobID,
            packageName: "Mock",
            completedCount: 0,
            totalCount: 1,
            phase: startPhase,
            fraction: 0.1
        )
    }

    func advancePackageInstallation(id: UUID) async throws -> NasPackageInstallProgress {
        if !advanceQueue.isEmpty {
            return advanceQueue.removeFirst()
        }
        return NasPackageInstallProgress(
            id: jobID,
            packageName: "Mock",
            completedCount: 1,
            totalCount: 1,
            phase: .completed,
            fraction: 1.0
        )
    }

    func configurePackageInstallation(
        id: UUID,
        volumeID: String,
        startAfterInstall: Bool,
        licenseAccepted: Bool,
        values: [String: NasPackageOptionValue]
    ) async throws -> NasPackageInstallProgress {
        configureCallCount += 1
        return NasPackageInstallProgress(
            id: jobID,
            packageName: "Mock",
            completedCount: 0,
            totalCount: 1,
            phase: .installing,
            fraction: 0.8
        )
    }

    func cancelPackageInstallation(id: UUID) async throws -> NasPackageInstallProgress {
        NasPackageInstallProgress(
            id: jobID,
            packageName: "Mock",
            completedCount: 0,
            totalCount: 1,
            phase: .cancelled
        )
    }

    func loadPackages() async throws -> [NasPackage] {
        loadPackagesCallCount += 1
        return installedPackagesProvider()
    }
}

private actor MockScheduledTaskDriver: MobileScheduledTaskControlDriver {
    struct ToggleCall: Sendable {
        let id: Int
        let realOwner: String?
        let enabled: Bool
    }

    private var tasks: [NasScheduledTask]
    private let ignoreMutations: Bool
    private(set) var recordedCalls: [ToggleCall] = []

    init(tasks: [NasScheduledTask], ignoreMutations: Bool = false) {
        self.tasks = tasks
        self.ignoreMutations = ignoreMutations
    }

    func setScheduledTaskEnabled(id: Int, realOwner: String?, enabled: Bool) async throws {
        recordedCalls.append(ToggleCall(id: id, realOwner: realOwner, enabled: enabled))
        guard !ignoreMutations else { return }
        tasks = tasks.map { task in
            guard task.id == String(id) else { return task }
            return NasScheduledTask(
                id: task.id,
                name: task.name,
                owner: task.owner,
                realOwner: task.realOwner,
                type: task.type,
                action: task.action,
                isEnabled: enabled,
                nextTriggerDescription: task.nextTriggerDescription,
                canRun: task.canRun,
                canEdit: task.canEdit,
                isEnabledKnown: task.isEnabledKnown
            )
        }
    }

    func loadScheduledTasks() async throws -> [NasScheduledTask] {
        tasks
    }
}
