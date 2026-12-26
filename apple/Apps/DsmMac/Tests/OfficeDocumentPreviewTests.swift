import CryptoKit
import DsmCore
import DsmFileFeature
import Foundation
import XCTest
@testable import DsmMacExecutable

@MainActor
final class OfficeDocumentPreviewTests: XCTestCase {
    func testOffice分类只扩展Mac且不改变图片文本预览() {
        let profile = UUID()
        for ext in ["doc", "DOCX", "xls", "xlsx", "ppt", "PPTX"] {
            let item = FileItem(profileID: profile, name: "sample." + ext, path: "/synthetic/sample." + ext, kind: .file)
            XCTAssertTrue(OfficeDocumentFormat.supports(item))
            XCTAssertTrue(OfficeDocumentFormat.canPreview(item))
            XCTAssertEqual(PreviewKind.classify(item), .unsupported, "其他平台的共享分类保持原状")
        }
        XCTAssertFalse(OfficeDocumentFormat.supports(.init(profileID: profile, name: "folder.docx", path: "/folder.docx", kind: .directory)))
        for ext in ["pdf", "txt", "png"] {
            let item = FileItem(profileID: profile, name: "sample." + ext, path: "/synthetic/sample." + ext, kind: .file)
            XCTAssertFalse(OfficeDocumentFormat.supports(item)); XCTAssertTrue(OfficeDocumentFormat.canPreview(item))
        }
    }

    func test工作区预览只下载且关闭后删除临时副本() async throws {
        let repository = PreviewTestFileRepository()
        let item = await repository.currentItem()
        let profile = try NasProfile(id: repository.profileID, displayName: "Synthetic", host: "example.invalid", port: 5001)
        let model = WorkspaceModel(profile: profile, repository: repository, transferNotifier: NoopTransferNotifier(), preparePreviewCache: {})
        defer { model.cancelAllWork() }
        model.items = [item]; model.selection = [item.id]
        model.preparePreview()
        for _ in 0..<100 {
            if case .office = model.preview { break }
            try await Task.sleep(for: .milliseconds(5))
        }
        guard case .office(let url) = model.preview else { return XCTFail("必须进入 Office 原生预览") }
        XCTAssertTrue(FileManager.default.fileExists(atPath: url.path))
        model.dismissPreview()
        XCTAssertFalse(FileManager.default.fileExists(atPath: url.path))
        let writes = await repository.uploads; XCTAssertTrue(writes.isEmpty)
    }

    func test关闭预览后迟到下载不能重新打开且删除其副本() async throws {
        let repository = PreviewTestFileRepository()
        await repository.holdDownload()
        let item = await repository.currentItem()
        let profile = try NasProfile(id: repository.profileID, displayName: "Synthetic", host: "example.invalid", port: 5001)
        let model = WorkspaceModel(profile: profile, repository: repository, transferNotifier: NoopTransferNotifier(), preparePreviewCache: {})
        defer { model.cancelAllWork() }
        model.items = [item]; model.selection = [item.id]; model.preparePreview()
        for _ in 0..<100 {
            if await repository.isDownloadHeld { break }
            try await Task.sleep(for: .milliseconds(5))
        }
        let downloadedTo = await repository.downloadDestination
        let destination = try XCTUnwrap(downloadedTo)
        model.dismissPreview()
        await repository.releaseDownload()
        for _ in 0..<100 {
            if await repository.partialCleanupCount > 0 { break }
            try await Task.sleep(for: .milliseconds(5))
        }
        guard case .empty = model.preview else { return XCTFail("关闭后不能被迟到下载覆盖") }
        XCTAssertFalse(model.isPreviewPresented)
        XCTAssertFalse(FileManager.default.fileExists(atPath: destination.path))
    }
}

actor PreviewTestFileRepository: FileRepository {
    let profileID = UUID()
    let allowsVerifiedRestore = false
    private(set) var uploads: [Data] = []
    private(set) var remoteData = Data("original".utf8)
    private var revision: Double = 0
    private var holdsDownload = false
    private var downloadContinuation: CheckedContinuation<Void, Never>?
    private(set) var downloadDestination: URL?
    private(set) var partialCleanupCount = 0
    var isDownloadHeld: Bool { downloadContinuation != nil }
    func holdDownload() { holdsDownload = true }
    func releaseDownload() { holdsDownload = false; downloadContinuation?.resume(); downloadContinuation = nil }
    func replaceRemote(_ data: Data, changeTime: Bool = true) { remoteData = data; if changeTime { revision += 1 } }
    func currentItem() -> FileItem {
        .init(profileID: profileID, name: "report.docx", path: "/synthetic/report.docx", kind: .file,
              sizeBytes: Int64(remoteData.count), times: .init(modifiedAt: Date(timeIntervalSince1970: 100 + revision), createdAt: nil, accessedAt: nil))
    }
    func getInfo(paths: [String]) -> [FileItem] { paths == ["/synthetic/report.docx"] ? [currentItem()] : [] }
    func fileMD5(remotePath: String) -> String { Insecure.MD5.hash(data: remoteData).map { String(format: "%02x", $0) }.joined() }
    func checkWritePermission(folderPath: String, filename: String, createOnly: Bool) throws { throw URLError(.noPermissionsToReadFile) }
    func download(remotePath: String, to localURL: URL, expectedSize: Int64?, progress: @escaping FileTransferProgress) async throws {
        downloadDestination = localURL
        if holdsDownload { await withCheckedContinuation { downloadContinuation = $0 } }
        try remoteData.write(to: localURL, options: .atomic)
    }
    func upload(localURL: URL, to folderPath: String, overwrite: Bool, progress: @escaping FileTransferProgress) async throws {
        uploads.append(try Data(contentsOf: localURL))
        throw URLError(.unsupportedURL)
    }
    func listShares(offset: Int, limit: Int) -> FilePage { .init(folderPath: "/", items: [], offset: 0, total: 0, hasMore: false) }
    func listFolder(path: String, offset: Int, limit: Int) -> FilePage { .init(folderPath: path, items: [currentItem()], offset: 0, total: 1, hasMore: false) }
    func getThumbnail(path: String, size: ThumbnailSize) throws -> Data { throw URLError(.unsupportedURL) }
    func mediaStreamSource(remotePath: String, fileExtension: String?, expectedContentLength: Int64?) throws -> MediaStreamSource { throw URLError(.unsupportedURL) }
    func downloadArchive(remotePaths: [String], to localURL: URL, progress: @escaping FileTransferProgress) throws { throw URLError(.unsupportedURL) }
    func removePartialDownload(to localURL: URL) { partialCleanupCount += 1 }
    func delete(paths: [String], progress: @escaping FileTransferProgress) throws { throw URLError(.unsupportedURL) }
    func deleteResult(paths: [String], progress: @escaping FileTransferProgress) throws -> MutationResult { throw URLError(.unsupportedURL) }
    func createFolder(parentPath: String, name: String) throws { throw URLError(.unsupportedURL) }
    func copy(paths: [String], to destinationFolder: String, overwrite: Bool, progress: @escaping FileTransferProgress) throws { throw URLError(.unsupportedURL) }
    func move(paths: [String], to destinationFolder: String, overwrite: Bool, progress: @escaping FileTransferProgress) throws { throw URLError(.unsupportedURL) }
    func search(folderPath: String, query: String) -> [FileItem] { [] }
    func listFavorites() -> [FavoriteLocation] { [] }
    func addFavorite(path: String, name: String) throws { throw URLError(.unsupportedURL) }
    func addFavoriteResult(path: String, name: String) throws -> MutationResult { throw URLError(.unsupportedURL) }
    func removeFavorite(path: String) throws { throw URLError(.unsupportedURL) }
    func listShareLinks() -> [FileShareLink] { [] }
    func createShareLink(paths: [String], password: String?, expiresAt: String?) throws -> FileShareLink { throw URLError(.unsupportedURL) }
    func deleteShareLinks(ids: [String]) throws { throw URLError(.unsupportedURL) }
}
