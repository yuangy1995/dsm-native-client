import CryptoKit
import Foundation
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

/// 聊天操作记录在本机保存或读取失败。
enum MobileChatStoreError: Error, Equatable {
    case invalidRecord
}

/// 聊天各类操作记录共用的受保护 JSON 信封读写与 SHA-256 摘要校验。
enum MobileChatEnvelopeStore {
    struct Envelope<Entry: Codable>: Codable {
        let version: Int
        let entries: [Entry]
    }

    static func sha256Hex(_ value: String) -> String {
        SHA256.hash(data: Data(value.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    static func isSHA256Hex(_ value: String) -> Bool {
        value.count == 64 && value.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) }
    }

    static func save<Entry: Codable>(_ entries: [Entry], to root: URL, fileName: String, version: Int = 1) throws {
        try MobileExtensionStorage.prepareDirectory(root)
        let data = try JSONEncoder().encode(Envelope(version: version, entries: entries))
        try data.write(to: root.appendingPathComponent(fileName), options: [.atomic, .completeFileProtection])
    }
}

/// 页面在一次加载周期中的稳定状态，不携带文案或业务数据。
enum MobileChatPageState: String, Equatable, Sendable {
    case loading, empty, filteredEmpty, error, content
}

enum MobileChatFileName {
    /// 只保留文件名最后一段，去掉控制字符与冒号；空名回退为 `file`。
    static func safeLeaf(_ proposed: String) -> String {
        let leaf = (proposed as NSString).lastPathComponent
        let filtered = leaf.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) && $0 != ":" }
        let value = String(String.UnicodeScalarView(filtered)).trimmingCharacters(in: .whitespacesAndNewlines)
        return value.isEmpty || value == "." || value == ".." ? "file" : value
    }
}

enum MobileChatEnvironment {
    /// 界面测试使用合成数据，不建立真实实时连接。
    static var isUITesting: Bool {
#if DEBUG
        ProcessInfo.processInfo.arguments.contains("-ls-ui-testing")
#else
        false
#endif
    }
}

// MARK: - 系统照片选择

enum MobileChatPhotoFailure: Error, Equatable, Sendable {
    case itemUnavailable
}

/// 从系统照片复制出的临时文件；释放时删除自有目录。
final class MobileChatPhotoArtifact: @unchecked Sendable {
    let url: URL
    private let ownedDirectory: URL?
    private let lock = NSLock()
    private var released = false

    init(url: URL, ownedDirectory: URL? = nil) {
        self.url = url
        self.ownedDirectory = ownedDirectory
    }

    func release() {
        lock.lock()
        guard !released else { lock.unlock(); return }
        released = true
        let directory = ownedDirectory
        lock.unlock()
        if let directory { try? FileManager.default.removeItem(at: directory) }
    }

    deinit { release() }
}

protocol MobileChatPhotoItemServing: Sendable {
    var selectionID: String { get }
    func loadArtifact() async throws -> MobileChatPhotoArtifact
}

private final class MobileChatPhotoFile: Transferable, @unchecked Sendable {
    let artifact: MobileChatPhotoArtifact

    init(artifact: MobileChatPhotoArtifact) { self.artifact = artifact }

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .image) { received in try makeOwnedCopy(of: received.file) }
        FileRepresentation(importedContentType: .movie) { received in try makeOwnedCopy(of: received.file) }
    }

    private static func makeOwnedCopy(of source: URL) throws -> MobileChatPhotoFile {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("LanStashChatPhoto-\(UUID().uuidString)", isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let name = source.lastPathComponent
            guard !name.isEmpty, name != ".", name != "..", !name.contains("\\"),
                  !name.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains) else {
                throw MobileChatPhotoFailure.itemUnavailable
            }
            let destination = directory.appendingPathComponent(name, isDirectory: false)
            try FileManager.default.copyItem(at: source, to: destination)
            return MobileChatPhotoFile(artifact: MobileChatPhotoArtifact(url: destination, ownedDirectory: directory))
        } catch {
            try? FileManager.default.removeItem(at: directory)
            throw error
        }
    }
}

struct MobileChatSystemPhotoItem: MobileChatPhotoItemServing {
    let selectionID: String
    private let item: PhotosPickerItem

    init(_ item: PhotosPickerItem) {
        self.item = item
        selectionID = item.itemIdentifier ?? UUID().uuidString
    }

    func loadArtifact() async throws -> MobileChatPhotoArtifact {
        guard let file = try await item.loadTransferable(type: MobileChatPhotoFile.self) else {
            throw MobileChatPhotoFailure.itemUnavailable
        }
        return file.artifact
    }
}
