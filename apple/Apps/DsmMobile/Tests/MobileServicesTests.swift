import DsmCore
import Foundation
import XCTest
@testable import DsmMobile

@MainActor
final class MobileServicesTests: XCTestCase {
    // MARK: - 下载模块：剪贴板链接识别、筛选映射、路径与移除确认

    func test下载剪贴板链接识别支持常见协议并过滤无效文本() {
        XCTAssertEqual(
            MobileDownloadLinkDetector.detectDownloadLink(in: "  https://example.com/archive.iso  "),
            "https://example.com/archive.iso"
        )
        XCTAssertEqual(
            MobileDownloadLinkDetector.detectDownloadLink(in: "magnet:?xt=urn:btih:0123456789ABCDEF0123456789ABCDEF01234567"),
            "magnet:?xt=urn:btih:0123456789ABCDEF0123456789ABCDEF01234567"
        )
        XCTAssertEqual(
            MobileDownloadLinkDetector.detectDownloadLink(in: "ed2k://|file|demo.mkv|1024|ABCDEF0123456789|/"),
            "ed2k://|file|demo.mkv|1024|ABCDEF0123456789|/"
        )
        XCTAssertEqual(
            MobileDownloadLinkDetector.detectDownloadLink(in: "ftp://files.example.org/pub/image.bin"),
            "ftp://files.example.org/pub/image.bin"
        )
        XCTAssertEqual(
            MobileDownloadLinkDetector.detectDownloadLink(in: "复制的说明文本 https://cdn.example.com/pkg.tar.gz 请查收"),
            "https://cdn.example.com/pkg.tar.gz"
        )
        XCTAssertNil(MobileDownloadLinkDetector.detectDownloadLink(in: "只是一段普通聊天文字"))
        XCTAssertNil(MobileDownloadLinkDetector.detectDownloadLink(in: "javascript:alert(1)"))
        XCTAssertNil(MobileDownloadLinkDetector.detectDownloadLink(in: "   "))
    }

    func test下载任务状态筛选与操作资格映射() {
        let downloading = DownloadStationTask(id: "t1", title: "ISO", status: "downloading")
        let seeding = DownloadStationTask(id: "t2", title: "Torrent", status: "seeding")
        let paused = DownloadStationTask(id: "t3", title: "Paused", status: "paused")
        let finished = DownloadStationTask(id: "t4", title: "Done", status: "finished")
        let failed = DownloadStationTask(id: "t5", title: "Broken", status: "error")

        XCTAssertTrue(MobileDownloadTaskFilter.active.matches(downloading))
        XCTAssertTrue(MobileDownloadTaskFilter.active.matches(seeding))
        XCTAssertFalse(MobileDownloadTaskFilter.active.matches(paused))
        XCTAssertTrue(MobileDownloadTaskFilter.paused.matches(paused))
        XCTAssertTrue(MobileDownloadTaskFilter.finished.matches(finished))
        XCTAssertTrue(MobileDownloadTaskFilter.error.matches(failed))

        let downloadingStatus = MobileDownloadTaskStatus(rawStatus: downloading.status)
        XCTAssertTrue(downloadingStatus.canPause)
        XCTAssertFalse(downloadingStatus.canResume)
        XCTAssertFalse(downloadingStatus.canFinishSeeding)

        let seedingStatus = MobileDownloadTaskStatus(rawStatus: seeding.status)
        XCTAssertTrue(seedingStatus.canPause)
        XCTAssertTrue(seedingStatus.canFinishSeeding)

        let pausedStatus = MobileDownloadTaskStatus(rawStatus: paused.status)
        XCTAssertFalse(pausedStatus.canPause)
        XCTAssertTrue(pausedStatus.canResume)
    }

    func test下载目录路径归一化与校验() {
        XCTAssertEqual(
            MobileDownloadPathHelper.normalizeDestination(fromFileStationPath: "/downloads/movies/"),
            "downloads/movies"
        )
        XCTAssertTrue(MobileDownloadPathHelper.isValidDestination("downloads/movies"))
        XCTAssertFalse(MobileDownloadPathHelper.isValidDestination(""))
        XCTAssertFalse(MobileDownloadPathHelper.isValidDestination("../etc"))
    }

    func test下载移除确认明确区分仅移除任务与移出未完成文件() {
        let downloading = DownloadStationTask(id: "t1", title: "Movie", status: "downloading")
        var confirmation = MobileDownloadRemoveConfirmation(task: downloading)
        XCTAssertTrue(confirmation.isUnfinished)
        XCTAssertEqual(confirmation.mode, .removeTaskOnly)
        XCTAssertFalse(confirmation.mode.forceComplete)

        confirmation.mode = .moveUnfinishedFilesAndRemove
        XCTAssertTrue(confirmation.mode.forceComplete)

        let finished = DownloadStationTask(id: "t2", title: "Done", status: "finished")
        let finishedConfirmation = MobileDownloadRemoveConfirmation(task: finished)
        XCTAssertFalse(finishedConfirmation.isUnfinished)
    }

    // MARK: - 容器模块：操作资格、拉取终态与网络校验

    func test容器操作资格依据原生控制状态判定() {
        let runningContainer = ContainerInstance(id: "c1", name: "web", image: "nginx:latest", status: "running")
        let runningControl = ContainerControlState(
            id: "c1", name: "web", running: true, paused: false, restarting: false,
            startedAt: Date(timeIntervalSince1970: 1_700_000_000), managedByPackage: false
        )
        let runningEligibility = MobileContainerActionEligibility(container: runningContainer, controlState: runningControl)
        XCTAssertFalse(runningEligibility.canStart)
        XCTAssertTrue(runningEligibility.canStop)
        XCTAssertTrue(runningEligibility.canRestart)
        XCTAssertFalse(runningEligibility.canDelete)

        let stoppedControl = ContainerControlState(
            id: "c2", name: "db", running: false, paused: false, restarting: false,
            startedAt: nil, managedByPackage: false
        )
        let stoppedEligibility = MobileContainerActionEligibility(
            container: ContainerInstance(id: "c2", name: "db", image: "postgres:16", status: "exited"),
            controlState: stoppedControl
        )
        XCTAssertTrue(stoppedEligibility.canStart)
        XCTAssertFalse(stoppedEligibility.canStop)
        XCTAssertFalse(stoppedEligibility.canRestart)
        XCTAssertTrue(stoppedEligibility.canDelete)

        let managedControl = ContainerControlState(
            id: "c3", name: "pkg", running: false, paused: false, restarting: false,
            startedAt: nil, managedByPackage: true
        )
        let managedEligibility = MobileContainerActionEligibility(
            container: ContainerInstance(id: "c3", name: "pkg", image: "pkg:1", status: "exited"),
            controlState: managedControl
        )
        XCTAssertTrue(managedEligibility.isManagedByPackage)
        XCTAssertFalse(managedEligibility.canStart)
        XCTAssertFalse(managedEligibility.canDelete)
    }

    func test容器映像拉取终态与进行态分类() throws {
        let downloading = try ContainerImagePullProgress(
            id: UUID(),
            repository: "nginx",
            tag: "latest",
            stage: .downloading,
            percentage: 42,
            outcome: MutationResult(
                status: .submittedButUnverified,
                operation: "containerImagePull",
                submitted: true,
                requiresRefresh: true,
                counts: MutationResultCounts(succeeded: 0, failed: 0, unknown: 1)
            )
        )
        let downloadingDisplay = MobileContainerPullDisplayState(progress: downloading)
        XCTAssertFalse(downloadingDisplay.isTerminal)
        XCTAssertFalse(downloadingDisplay.isSuccess)
        XCTAssertEqual(downloadingDisplay.tone, .active)

        let ready = try ContainerImagePullProgress(
            id: UUID(),
            repository: "nginx",
            tag: "latest",
            stage: .ready,
            percentage: 100,
            outcome: MutationResult(
                status: .confirmedSuccess,
                operation: "containerImagePull",
                submitted: true,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 1, failed: 0, unknown: 0)
            )
        )
        let readyDisplay = MobileContainerPullDisplayState(progress: ready)
        XCTAssertTrue(readyDisplay.isTerminal)
        XCTAssertTrue(readyDisplay.isSuccess)
        XCTAssertEqual(readyDisplay.tone, .success)

        let rejected = try ContainerImagePullProgress(
            id: UUID(),
            repository: "nginx",
            tag: "bad",
            stage: .rejected,
            outcome: MutationResult(
                status: .confirmedFailure,
                operation: "containerImagePull",
                submitted: true,
                requiresRefresh: false,
                counts: MutationResultCounts(succeeded: 0, failed: 1, unknown: 0)
            )
        )
        let rejectedDisplay = MobileContainerPullDisplayState(progress: rejected)
        XCTAssertTrue(rejectedDisplay.isTerminal)
        XCTAssertFalse(rejectedDisplay.isSuccess)
        XCTAssertEqual(rejectedDisplay.tone, .error)
    }

    func test容器模块包含五个一级标签页且文案键完整() {
        XCTAssertEqual(MobileContainersTab.allCases, [.containers, .images, .networks, .projects, .logs])
        for tab in MobileContainersTab.allCases {
            XCTAssertFalse(tab.titleKey.isEmpty)
        }
    }

    // MARK: - 虚拟机模块：电源资格、空保护清单与控制台快捷键编码

    func test虚拟机电源操作与删除资格判定() {
        let runningVM = VirtualMachine(id: "vm-1", name: "Ubuntu", status: "running", cpuCount: 2, memoryBytes: 2_147_483_648)
        let runningState = VirtualMachineControlState(
            id: "vm-1",
            name: "Ubuntu",
            status: "running",
            availableActions: [.shutdown, .powerOff, .restart],
            allowsDeletion: true
        )
        let runningEligibility = MobileVirtualMachineEligibility(
            machine: runningVM,
            controlState: runningState,
            supportsConsole: true,
            supportsSettings: true
        )
        XCTAssertFalse(runningEligibility.canPowerOn)
        XCTAssertTrue(runningEligibility.canShutdown)
        XCTAssertTrue(runningEligibility.canForcePowerOff)
        XCTAssertTrue(runningEligibility.canRestart)
        XCTAssertFalse(runningEligibility.canDelete)
        XCTAssertTrue(runningEligibility.canOpenConsole)
        XCTAssertTrue(runningEligibility.canEditBasicSettings)

        let stoppedVM = VirtualMachine(id: "vm-2", name: "Debian", status: "shutdown")
        let stoppedState = VirtualMachineControlState(
            id: "vm-2",
            name: "Debian",
            status: "shutdown",
            availableActions: [.powerOn],
            allowsDeletion: true
        )
        let stoppedEligibility = MobileVirtualMachineEligibility(
            machine: stoppedVM,
            controlState: stoppedState,
            supportsConsole: true,
            supportsSettings: true
        )
        XCTAssertTrue(stoppedEligibility.canPowerOn)
        XCTAssertFalse(stoppedEligibility.canShutdown)
        XCTAssertFalse(stoppedEligibility.canOpenConsole)
        XCTAssertTrue(stoppedEligibility.canDelete)
    }

    func test虚拟机空保护清单正常呈现且不误报错误() {
        let snapshot = VirtualMachineManagerSnapshot(
            source: .official,
            machines: [],
            hosts: [],
            storages: [],
            networks: [],
            images: [],
            protectionPlans: [],
            protectionSchedulePolicies: [],
            protectionRetentionPolicies: [],
            events: [],
            unavailableSections: [],
            failedSections: []
        )
        let summary = MobileVirtualMachineProtectionSummary(snapshot: snapshot)
        XCTAssertTrue(summary.isEmpty)
        XCTAssertFalse(summary.isUnavailable)
        XCTAssertFalse(summary.hasReadError)
    }

    func test虚拟机控制台快捷键RFB字节编码顺序正确() {
        let frames = MobileRFBKeyEncoder.frames(for: .ctrlAltDel)
        // 按下 Ctrl, Alt, Del 后逆序抬起 Del, Alt, Ctrl，共 6 帧，每帧 8 字节
        XCTAssertEqual(frames.count, 6)
        XCTAssertTrue(frames.allSatisfy { $0.count == 8 && $0[0] == 4 })
        XCTAssertEqual(frames[0][1], 1) // Ctrl down
        XCTAssertEqual(frames[1][1], 1) // Alt down
        XCTAssertEqual(frames[2][1], 1) // Del down
        XCTAssertEqual(frames[3][1], 0) // Del up
        XCTAssertEqual(frames[4][1], 0) // Alt up
        XCTAssertEqual(frames[5][1], 0) // Ctrl up
        XCTAssertEqual(Array(frames[2][4...7]), [0x00, 0x00, 0xFF, 0xFF])
        XCTAssertEqual(Array(frames[3][4...7]), [0x00, 0x00, 0xFF, 0xFF])
    }

    // MARK: - 保鲜窗口与页面可见性暂停

    func test三大服务页遵循四十五秒保鲜与隐藏不可见判定() throws {
        let context = try makeContext()
        let t0 = Date(timeIntervalSince1970: 20_000)

        for key in ["downloads.tasks", "containers.overview", "vms.overview"] {
            XCTAssertEqual(context.freshnessAction(for: key, now: t0), .load)
            context.markFresh(key, now: t0)
            XCTAssertEqual(context.freshnessAction(for: key, now: t0.addingTimeInterval(44)), .reuse)
            XCTAssertEqual(context.freshnessAction(for: key, now: t0.addingTimeInterval(45)), .refreshInBackground)
        }

        context.activate()
        context.setForeground(true)
        context.setVisibleModule(.downloads)
        XCTAssertTrue(context.isVisible(.downloads))
        XCTAssertFalse(context.isVisible(.containers))
        XCTAssertFalse(context.isVisible(.virtualMachines))

        context.setForeground(false)
        XCTAssertFalse(context.isVisible(.downloads))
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
