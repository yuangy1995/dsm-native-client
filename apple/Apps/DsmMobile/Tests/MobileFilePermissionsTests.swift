import DsmCore
import Foundation
import XCTest
@testable import DsmMobile

private actor StubFilePermissionsDriver: MobileFilePermissionsDriver {
    var snapshot: FilePermissionSnapshot
    var access = FileStationAdvancedAccess(isAdministrator: true, writesEnabled: true)
    var principals: [FileStationPrincipal] = [
        FileStationPrincipal(name: "alice", kind: .user),
        FileStationPrincipal(name: "bob", kind: .user),
        FileStationPrincipal(name: "staff", kind: .group)
    ]
    var nextChangeError: Error?
    var nextChangeResult: MutationResult
    var nextReviewResult: MutationResult
    var recordedChanges: [FilePermissionChange] = []
    var reviewCount = 0

    init(snapshot: FilePermissionSnapshot) throws {
        self.snapshot = snapshot
        self.nextChangeResult = try MutationResult(
            status: .confirmedSuccess,
            operation: "filePermissions",
            submitted: true,
            requiresRefresh: false,
            counts: .init(succeeded: 1, failed: 0, unknown: 0)
        )
        self.nextReviewResult = self.nextChangeResult
    }

    func setAccess(_ value: FileStationAdvancedAccess) { access = value }
    func setNextChangeError(_ error: Error?) { nextChangeError = error }
    func setNextChangeResult(_ result: MutationResult) { nextChangeResult = result }
    func setNextReviewResult(_ result: MutationResult) { nextReviewResult = result }

    func loadPermissions(for item: FileItem) async throws -> FilePermissionSnapshot { snapshot }
    func loadAccess() async throws -> FileStationAdvancedAccess { access }

    func listPrincipals(prefix: String, offset: Int, limit: Int) async throws -> FileStationPrincipalPage {
        let matched = principals.filter { prefix.isEmpty || $0.name.localizedCaseInsensitiveContains(prefix) }
        return FileStationPrincipalPage(items: matched, total: matched.count, nextOffset: matched.count)
    }

    func changePermissions(_ change: FilePermissionChange) async throws -> MutationResult {
        recordedChanges.append(change)
        if let nextChangeError { throw nextChangeError }
        return nextChangeResult
    }

    func reviewPermissions(_ change: FilePermissionChange) async throws -> MutationResult {
        reviewCount += 1
        return nextReviewResult
    }
}

@MainActor
final class MobileFilePermissionsTests: XCTestCase {
    private func makeACLItem(path: String = "/share/Docs", isDirectory: Bool = true) -> FileItem {
        FileItem(
            profileID: UUID(),
            name: (path as NSString).lastPathComponent,
            path: path,
            kind: isDirectory ? .directory : .file,
            owner: "admin",
            group: "users",
            mountPointType: "normal"
        )
    }

    func testACL显式规则增改删且继承规则严格只读隔离() async throws {
        let item = makeACLItem()
        let explicit = FileACLRule(
            ownerType: "user",
            ownerName: "alice",
            ownerID: 1026,
            effect: .allow,
            rights: [.readData, .writeData],
            inheritance: [.thisFolder],
            level: 0
        )
        let inherited = FileACLRule(
            ownerType: "group",
            ownerName: "administrators",
            ownerID: 101,
            effect: .allow,
            rights: [.readData, .changePermissions],
            inheritance: [.allDescendants],
            level: 1
        )
        let snapshot = FilePermissionSnapshot(
            target: item,
            resolvedPath: "/volume1/share/Docs",
            isACL: true,
            canChangePermissions: true,
            isInherited: true,
            rules: [explicit, inherited],
            owner: FilePermissionOwner(name: "admin", type: "user", value: "1024", canChange: true),
            posixMode: nil
        )
        let driver = try StubFilePermissionsDriver(snapshot: snapshot)
        let store = MobileFilePermissionsStore(item: item, driver: driver)

        await store.load()

        XCTAssertEqual(store.explicitRules.count, 1)
        XCTAssertEqual(store.inheritedRules.count, 1)
        XCTAssertFalse(store.hasChanges)
        XCTAssertFalse(store.mayRemoveAccess)

        // 新增显式账号（允许读）不会触发移除访问警告
        store.addPrincipals([FileStationPrincipal(name: "bob", kind: .user)])
        XCTAssertEqual(store.explicitRules.count, 2)
        XCTAssertTrue(store.hasChanges)
        XCTAssertFalse(store.mayRemoveAccess)

        // 将新增规则改为拒绝访问 -> 触发 mayRemoveAccess 风险提示
        var bobRule = store.explicitRules[1]
        bobRule.effect = .deny
        store.updateRule(at: 1, to: bobRule)
        XCTAssertTrue(store.mayRemoveAccess)

        // 修改所有者（ACL 允许用户或群组）
        XCTAssertTrue(store.selectOwner(FileStationPrincipal(name: "staff", kind: .group)))
        store.applyRecursively = true

        let change = try XCTUnwrap(store.buildChange())
        XCTAssertEqual(change.baseline.resolvedPath, "/volume1/share/Docs")
        XCTAssertEqual(change.explicitRules?.allSatisfy { $0.level == 0 }, true)
        XCTAssertEqual(change.owner, FileStationPrincipal(name: "staff", kind: .group))
        XCTAssertNil(change.group)
        XCTAssertTrue(change.recursive)
        XCTAssertTrue(change.confirmedScope)
        XCTAssertTrue(change.confirmedOwner)

        // 删除原有显式规则 -> removedRules 可见
        store.removeRule(at: 0)
        XCTAssertEqual(store.removedRules.map(\.ownerName), ["alice"])
    }

    func test受保护根目录保持只读禁止修改规则与所有者() async throws {
        let shareRoot = makeACLItem(path: "/share", isDirectory: true)
        let snapshot = FilePermissionSnapshot(
            target: shareRoot,
            resolvedPath: "/volume1/share",
            isACL: true,
            canChangePermissions: false,
            isInherited: false,
            rules: [],
            owner: FilePermissionOwner(name: "root", type: "user", value: "0", canChange: false),
            posixMode: nil
        )
        let driver = try StubFilePermissionsDriver(snapshot: snapshot)
        let store = MobileFilePermissionsStore(item: shareRoot, driver: driver)

        await store.load()

        XCTAssertFalse(store.permitsChanges)
        XCTAssertFalse(store.editable)
        XCTAssertFalse(store.canEditRules)
        XCTAssertFalse(store.canChangeOwner)
        XCTAssertFalse(store.selectOwner(FileStationPrincipal(name: "alice", kind: .user)))
        XCTAssertNil(store.buildChange())
    }

    func testPOSIX所有者与群组类型限制及降权检测() async throws {
        let item = makeACLItem(path: "/share/script.sh", isDirectory: false)
        let snapshot = FilePermissionSnapshot(
            target: item,
            resolvedPath: "/volume1/share/script.sh",
            isACL: false,
            canChangePermissions: true,
            isInherited: false,
            rules: [],
            owner: nil,
            posixMode: "755"
        )
        let driver = try StubFilePermissionsDriver(snapshot: snapshot)
        let store = MobileFilePermissionsStore(item: item, driver: driver)

        await store.load()

        XCTAssertTrue(store.canChangeOwner)
        XCTAssertTrue(store.canChangeGroup)
        // POSIX 所有者不能选群组，群组不能选用户
        XCTAssertFalse(store.selectOwner(FileStationPrincipal(name: "staff", kind: .group)))
        XCTAssertTrue(store.selectOwner(FileStationPrincipal(name: "alice", kind: .user)))
        XCTAssertFalse(store.selectGroup(FileStationPrincipal(name: "bob", kind: .user)))
        XCTAssertTrue(store.selectGroup(FileStationPrincipal(name: "staff", kind: .group)))

        // 755 -> 750 去掉其他人权限 -> mayRemoveAccess 为真
        store.posixDigits = [7, 5, 0]
        XCTAssertTrue(store.mayRemoveAccess)

        let change = try XCTUnwrap(store.buildChange())
        XCTAssertEqual(change.posixMode, "750")
        XCTAssertEqual(change.owner?.name, "alice")
        XCTAssertEqual(change.group?.name, "staff")
        XCTAssertFalse(change.recursive)
    }

    func test自我拒绝预检失败保持可修正且未确认提交进入回读刷新态() async throws {
        let item = makeACLItem()
        let snapshot = FilePermissionSnapshot(
            target: item,
            resolvedPath: "/volume1/share/Docs",
            isACL: true,
            canChangePermissions: true,
            isInherited: false,
            rules: [],
            owner: FilePermissionOwner(name: "admin", type: "user", value: "1024", canChange: true),
            posixMode: nil
        )
        let driver = try StubFilePermissionsDriver(snapshot: snapshot)
        await driver.setNextChangeError(
            AppError(category: .permissionDenied, isRetryable: false, safeUserMessage: "self denied")
        )
        let store = MobileFilePermissionsStore(item: item, driver: driver)
        await store.load()

        store.addPrincipals([FileStationPrincipal(name: "alice", kind: .user)])
        let deniedResult = await store.saveConfirmed()
        XCTAssertNil(deniedResult)
        // 提交前被自我拒绝预检拦截后，编辑器仍保持解锁可修正
        XCTAssertNil(store.submittedChange)
        XCTAssertTrue(store.editable)
        XCTAssertEqual(store.saveErrorMessage, "self denied")

        // 改为返回 submittedButUnverified -> 锁定编辑器等待回读刷新
        await driver.setNextChangeError(nil)
        await driver.setNextChangeResult(
            try MutationResult(
                status: .submittedButUnverified,
                operation: "filePermissions",
                submitted: true,
                requiresRefresh: true,
                counts: .init(succeeded: 0, failed: 0, unknown: 1)
            )
        )
        await driver.setNextReviewResult(
            try MutationResult(
                status: .confirmedSuccess,
                operation: "filePermissions",
                submitted: true,
                requiresRefresh: false,
                counts: .init(succeeded: 1, failed: 0, unknown: 0)
            )
        )

        let pendingResult = await store.saveConfirmed()
        XCTAssertEqual(pendingResult?.status, .submittedButUnverified)
        XCTAssertNotNil(store.submittedChange)
        XCTAssertFalse(store.editable)

        let refreshed = await store.refreshPendingReview()
        XCTAssertEqual(refreshed?.status, .confirmedSuccess)
        XCTAssertNil(store.submittedChange)
        let reviews = await driver.reviewCount
        XCTAssertEqual(reviews, 1)
    }
}
