import DsmCore
import DsmFileFeature
import Foundation
import XCTest
@testable import DsmMobile

private actor StubStorageFileRepository: FileRepository {
    let profileID: UUID
    var shares: [FileItem]
    var searchResultsByRoot: [String: [FileItem]]
    var md5ByPath: [String: String]
    var foldersByPath: [String: [FileItem]] = [:]
    var searchedRoots: [String] = []
    var delayNanoseconds: UInt64 = 0

    init(
        profileID: UUID = UUID(),
        shares: [FileItem],
        searchResultsByRoot: [String: [FileItem]],
        md5ByPath: [String: String] = [:]
    ) {
        self.profileID = profileID
        self.shares = shares
        self.searchResultsByRoot = searchResultsByRoot
        self.md5ByPath = md5ByPath
    }

    func setDelayNanoseconds(_ value: UInt64) {
        delayNanoseconds = value
    }

    nonisolated var allowsVerifiedRestore: Bool { false }

    func listShares(offset: Int, limit: Int) async throws -> FilePage {
        FilePage(folderPath: "/", items: shares, offset: offset, total: shares.count, hasMore: false)
    }

    func listFolder(path: String, offset: Int, limit: Int) async throws -> FilePage {
        let items = foldersByPath[path] ?? []
        return FilePage(folderPath: path, items: items, offset: offset, total: items.count, hasMore: false)
    }

    func search(folderPath: String, query: String) async throws -> [FileItem] {
        searchedRoots.append(folderPath)
        if delayNanoseconds > 0 {
            try await Task.sleep(nanoseconds: delayNanoseconds)
        }
        try Task.checkCancellation()
        return searchResultsByRoot[folderPath] ?? []
    }

    func fileMD5(remotePath: String) async throws -> String {
        if let value = md5ByPath[remotePath] { return value }
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: "md5 unavailable")
    }

    // 其余接口在本测试中无需使用
    func getInfo(paths: [String]) async throws -> [FileItem] { [] }
    func getThumbnail(path: String, size: ThumbnailSize) async throws -> Data { Data() }
    func readPrefix(remotePath: String, maximumLength: Int) async throws -> Data { Data() }
    func checkWritePermission(folderPath: String, filename: String, createOnly: Bool) async throws {}
    func mediaStreamSource(remotePath: String, fileExtension: String?, expectedContentLength: Int64?) async throws -> MediaStreamSource {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: "unsupported")
    }
    func download(remotePath: String, to localURL: URL, expectedSize: Int64?, progress: @escaping FileTransferProgress) async throws {}
    func downloadArchive(remotePaths: [String], to localURL: URL, progress: @escaping FileTransferProgress) async throws {}
    func removePartialDownload(to localURL: URL) async {}
    func upload(localURL: URL, to folderPath: String, overwrite: Bool, progress: @escaping FileTransferProgress) async throws {}
    func delete(paths: [String], progress: @escaping FileTransferProgress) async throws {}
    func deleteResult(paths: [String], progress: @escaping FileTransferProgress) async throws -> MutationResult {
        try MutationResult(status: .unsupported, operation: "delete", submitted: false, requiresRefresh: false, counts: .init(succeeded: 0, failed: 0, unknown: 0))
    }
    func createFolder(parentPath: String, name: String) async throws {}
    func copy(paths: [String], to destinationFolder: String, overwrite: Bool, progress: @escaping FileTransferProgress) async throws {}
    func move(paths: [String], to destinationFolder: String, overwrite: Bool, progress: @escaping FileTransferProgress) async throws {}
    func listFavorites() async throws -> [FavoriteLocation] { [] }
    func addFavorite(path: String, name: String) async throws {}
    func addFavoriteResult(path: String, name: String) async throws -> MutationResult {
        try MutationResult(status: .unsupported, operation: "addFavorite", submitted: false, requiresRefresh: false, counts: .init(succeeded: 0, failed: 0, unknown: 0))
    }
    func removeFavorite(path: String) async throws {}
    func listShareLinks() async throws -> [FileShareLink] { [] }
    func createShareLink(paths: [String], password: String?, expiresAt: String?) async throws -> FileShareLink {
        throw AppError(category: .apiUnavailable, isRetryable: false, safeUserMessage: "unsupported")
    }
    func deleteShareLinks(ids: [String]) async throws {}
}

@MainActor
final class MobileStorageAnalysisTests: XCTestCase {
    func test空间分析支持指定目录汇总大目录大小并去重嵌套范围() async throws {
        let profileID = UUID()
        let mediaShare = FileItem(profileID: profileID, name: "Media", path: "/Media", kind: .directory, mountPointType: "normal")
        let backupShare = FileItem(profileID: profileID, name: "Backup", path: "/Backup", kind: .directory, mountPointType: "normal")

        let movieA = FileItem(profileID: profileID, name: "a.mkv", path: "/Media/Movies/4K/a.mkv", kind: .file, sizeBytes: 5_000, fileExtension: "mkv")
        let movieB = FileItem(profileID: profileID, name: "b.mkv", path: "/Media/Movies/b.mkv", kind: .file, sizeBytes: 3_000, fileExtension: "mkv")
        let dupA = FileItem(profileID: profileID, name: "dup1.jpg", path: "/Media/Photos/dup1.jpg", kind: .file, sizeBytes: 1_000, fileExtension: "jpg")
        let dupB = FileItem(profileID: profileID, name: "dup2.jpg", path: "/Media/Photos/dup2.jpg", kind: .file, sizeBytes: 1_000, fileExtension: "jpg")
        let recycleFile = FileItem(profileID: profileID, name: "old.zip", path: "/Media/#recycle/old.zip", kind: .file, sizeBytes: 9_999, fileExtension: "zip")

        let repo = StubStorageFileRepository(
            profileID: profileID,
            shares: [mediaShare, backupShare],
            searchResultsByRoot: [
                "/Media": [movieA, movieB, dupA, dupB, recycleFile],
                "/Backup": []
            ],
            md5ByPath: [
                "/Media/Photos/dup1.jpg": "samehash",
                "/Media/Photos/dup2.jpg": "samehash"
            ]
        )

        let engine = StorageAnalysisEngine(repository: repo)
        // 同时传入 /Media、被父目录覆盖的 /Media/Movies 以及回收站目录 -> 只应扫描 /Media 一次
        let snapshot = try await engine.analyze(targets: [
            StorageAnalysisTarget(name: "Media", path: "/Media"),
            StorageAnalysisTarget(name: "Movies", path: "/Media/Movies"),
            StorageAnalysisTarget(name: "#recycle", path: "/Media/#recycle")
        ]) { _ in }

        let searched = await repo.searchedRoots
        XCTAssertEqual(searched, ["/Media"])
        XCTAssertEqual(snapshot.scannedFileCount, 4)
        XCTAssertEqual(snapshot.scannedBytes, 10_000)

        // 大目录应按累计占用降序排列：/Media/Movies (8000) > /Media/Movies/4K (5000) > /Media/Photos (2000)
        XCTAssertEqual(snapshot.largeDirectories.map(\.path), [
            "/Media/Movies",
            "/Media/Movies/4K",
            "/Media/Photos"
        ])
        XCTAssertEqual(snapshot.largeDirectories.map(\.usedBytes), [8_000, 5_000, 2_000])

        // 重复文件可节省 1_000
        XCTAssertEqual(snapshot.duplicateGroups.count, 1)
        XCTAssertEqual(snapshot.duplicateGroups.first?.reclaimableBytes, 1_000)
    }

    func test空间分析状态机支持范围切换进度与随时取消() async throws {
        let profileID = UUID()
        let share = FileItem(profileID: profileID, name: "Docs", path: "/Docs", kind: .directory, mountPointType: "normal")
        let file = FileItem(profileID: profileID, name: "report.pdf", path: "/Docs/2026/report.pdf", kind: .file, sizeBytes: 4096, fileExtension: "pdf")
        let repo = StubStorageFileRepository(
            profileID: profileID,
            shares: [share],
            searchResultsByRoot: ["/Docs": [file], "/Docs/2026": [file]]
        )

        let store = MobileStorageAnalysisStore { repo }
        XCTAssertTrue(store.canStartAnalysis)

        // 切换到指定位置但未选目录时不可开始
        store.scopeMode = .selectedLocations
        XCTAssertFalse(store.canStartAnalysis)

        store.setSingleFolderTarget(StorageAnalysisTarget(name: "2026", path: "/Docs/2026"))
        XCTAssertTrue(store.canStartAnalysis)
        XCTAssertEqual(store.activeTargetsForScan?.map(\.path), ["/Docs/2026"])

        // 模拟长时间扫描并立即取消
        await repo.setDelayNanoseconds(5_000_000_000)
        store.beginAnalysis()
        XCTAssertTrue(store.isAnalyzing)
        try await Task.sleep(for: .milliseconds(30))
        store.cancelAnalysis()
        XCTAssertFalse(store.isAnalyzing)
        XCTAssertNil(store.progress)
        XCTAssertNil(store.errorMessage)

        // 取消延迟后正常完成扫描
        await repo.setDelayNanoseconds(0)
        store.beginAnalysis()
        for _ in 0..<40 where store.isAnalyzing {
            try await Task.sleep(for: .milliseconds(25))
        }
        XCTAssertFalse(store.isAnalyzing)
        XCTAssertEqual(store.snapshot?.scannedFileCount, 1)
        XCTAssertEqual(store.snapshot?.scannedBytes, 4096)
    }
}
