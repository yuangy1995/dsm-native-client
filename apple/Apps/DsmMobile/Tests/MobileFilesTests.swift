import DsmCore
import Foundation
import XCTest
@testable import DsmMobile

@MainActor
final class MobileFilesTests: XCTestCase {
    func test网格更多按钮尺寸按列数自适应() {
        XCTAssertEqual(MobileFilesLayout.grid2.gridMenuButtonSize, 24)
        XCTAssertEqual(MobileFilesLayout.grid3.gridMenuButtonSize, 20)
        XCTAssertEqual(MobileFilesLayout.grid4.gridMenuButtonSize, 18)
    }

    func test多选状态机点击仅切换且切目录自动清空退出() {
        var selection = MobileFilesSelectionState()
        XCTAssertFalse(selection.isActive)
        XCTAssertEqual(selection.count, 0)

        // 长按进入多选并选中第一项
        selection.enter(selecting: "/docs/a.txt")
        XCTAssertTrue(selection.isActive)
        XCTAssertEqual(selection.selectedPaths, ["/docs/a.txt"])

        // 多选态下点击切换勾选
        selection.toggle("/docs/b.txt")
        XCTAssertEqual(selection.selectedPaths, ["/docs/a.txt", "/docs/b.txt"])
        selection.toggle("/docs/a.txt")
        XCTAssertEqual(selection.selectedPaths, ["/docs/b.txt"])

        // 全选与全不选
        selection.toggleSelectAll(availablePaths: ["/docs/a.txt", "/docs/b.txt", "/docs/c.txt"])
        XCTAssertEqual(selection.count, 3)
        selection.toggleSelectAll(availablePaths: ["/docs/a.txt", "/docs/b.txt", "/docs/c.txt"])
        XCTAssertEqual(selection.count, 0)

        // 切目录自动退出多选，杜绝残留
        selection.enter(selecting: "/docs/a.txt")
        selection.resetForNavigation()
        XCTAssertFalse(selection.isActive)
        XCTAssertEqual(selection.count, 0)
    }

    func test页面保鲜窗口内零等待复用过期后静默刷新() throws {
        let profile = try NasProfile(displayName: "NAS", host: "192.168.1.20", port: 5001, usernameHint: "demo")
        let workspace = MobileWorkspace(
            profile: profile,
            connection: profile,
            capabilities: CapabilitySet([:]),
            session: AuthSession(sid: "sid", synoToken: nil, did: nil, isPortalPort: false),
            route: .lan
        )
        let context = try MobileWorkspaceContext(
            workspace: workspace,
            toasts: LSToastCenter(),
            network: MobileNetworkMonitor(),
            tasks: MobileTaskCenter(storageRoot: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)),
            session: nil
        )
        let key = "files./docs"
        let start = Date(timeIntervalSince1970: 1_000)

        XCTAssertEqual(context.freshnessAction(for: key, now: start), .load)
        context.markFresh(key, now: start)
        XCTAssertEqual(context.freshnessAction(for: key, now: start.addingTimeInterval(30)), .reuse)
        XCTAssertEqual(context.freshnessAction(for: key, now: start.addingTimeInterval(46)), .refreshInBackground)
    }

    func test压缩包路径逃逸拦截() {
        XCTAssertTrue(MobileFilesHelpers.isSafeArchiveExtractPath("docs/report.pdf"))
        XCTAssertTrue(MobileFilesHelpers.isSafeArchiveExtractPath("photo.jpg"))

        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("../secret.txt"))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("docs/../../etc/passwd"))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("/etc/passwd"))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("folder\\evil.txt"))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("C:evil.txt"))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath(""))
        XCTAssertFalse(MobileFilesHelpers.isSafeArchiveExtractPath("bad\u{0000}name.txt"))
    }

    func test跨NAS仅文件夹拦截判定() {
        let profileID = UUID()
        let folderA = FileItem(profileID: profileID, name: "Docs", path: "/share/Docs", kind: .directory)
        let folderB = FileItem(profileID: profileID, name: "Photos", path: "/share/Photos", kind: .directory)
        let fileA = FileItem(profileID: profileID, name: "note.txt", path: "/share/note.txt", kind: .file, sizeBytes: 128)

        // 同 NAS 允许任意文件夹
        XCTAssertFalse(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: false, items: [folderA]))
        // 跨 NAS 仅含文件夹必须立即拦截
        XCTAssertTrue(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: true, items: [folderA]))
        XCTAssertTrue(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: true, items: [folderA, folderB]))
        // 跨 NAS 含文件或纯文件允许继续
        XCTAssertFalse(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: true, items: [folderA, fileA]))
        XCTAssertFalse(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: true, items: [fileA]))
        XCTAssertFalse(MobileFileDestinationPickerView.isCrossNasBlockedForFoldersOnly(isCrossNas: true, items: []))
    }

    func test文件分区与全局分享链接位置映射() {
        XCTAssertTrue(MobileFilesSection.allCases.contains(.shareLinks))
        XCTAssertEqual(MobileFilesBrowserLocation.shareLinksList.activeSection, .shareLinks)
        XCTAssertEqual(MobileFilesBrowserLocation.shareLinksList.freshnessKey, "files.share-links")
        XCTAssertNil(MobileFilesBrowserLocation.shareLinksList.writableFolderPath)
        XCTAssertNotNil(MobileShareLinkQRCodeDialog.generateQRCode(from: "https://example.synology.me/sharing/demo"))
        XCTAssertEqual(MobileFileSecondaryRoute.fileStationSettings.id, "file-station-settings")
        XCTAssertEqual(MobileFileSecondaryRoute.backgroundTasks.id, "background-tasks")
    }

    func test多选与目录ZIP下载计划判定() {
        let profileID = UUID()
        let fileA = FileItem(profileID: profileID, name: "a.txt", path: "/share/a.txt", kind: .file, sizeBytes: 1_024)
        let fileB = FileItem(profileID: profileID, name: "b.txt", path: "/share/b.txt", kind: .file, sizeBytes: 2_048)
        let folder = FileItem(profileID: profileID, name: "Projects", path: "/share/Projects", kind: .directory)
        let recycleDir = FileItem(profileID: profileID, name: "#recycle", path: "/share/#recycle", kind: .directory)

        // 单文件直接下载
        XCTAssertEqual(MobileFilesModel.downloadPlan(for: [fileA]), .singleFile(fileA))

        // 单目录走 ZIP 归档下载，体积未知（0）以触发移动网络保守提醒
        XCTAssertEqual(
            MobileFilesModel.downloadPlan(for: [folder]),
            .archive(remotePaths: ["/share/Projects"], archiveFileName: "Projects.zip", estimatedBytes: 0, itemCount: 1)
        )

        // 多文件打包 ZIP，汇总已知文件体积
        if case .archive(let paths, let name, let bytes, let count) = MobileFilesModel.downloadPlan(for: [fileA, fileB]) {
            XCTAssertEqual(paths, ["/share/a.txt", "/share/b.txt"])
            XCTAssertTrue(name.hasSuffix(".zip"))
            XCTAssertEqual(bytes, 3_072)
            XCTAssertEqual(count, 2)
        } else {
            XCTFail("多文件应生成 ZIP 归档下载计划")
        }

        // 文件与目录混选打包 ZIP，含目录时预估体积归零
        if case .archive(let paths, _, let bytes, let count) = MobileFilesModel.downloadPlan(for: [fileA, folder]) {
            XCTAssertEqual(paths, ["/share/a.txt", "/share/Projects"])
            XCTAssertEqual(bytes, 0)
            XCTAssertEqual(count, 2)
        } else {
            XCTFail("文件与目录混选应生成 ZIP 归档下载计划")
        }

        // 仅回收站目录不可打包下载
        XCTAssertEqual(MobileFilesModel.downloadPlan(for: [recycleDir]), .empty)
    }
}
