import DsmLocalization
import Foundation

/// 批量重命名单项映射。
public struct FileBatchRenameItem: Identifiable, Equatable, Sendable {
    public var id: String { path }
    public let path: String
    public let oldName: String
    public let newName: String

    public init(path: String, oldName: String, newName: String) {
        self.path = path
        self.oldName = oldName
        self.newName = newName
    }
}

/// File Station 服务端搜索历史记录。
public struct FileSearchHistoryEntry: Identifiable, Equatable, Sendable {
    public var id: String { "\(timestamp)-\(pattern)-\(folderPaths.joined(separator: ","))" }
    public let pattern: String
    public let folderPaths: [String]
    public let recursive: Bool
    public let timestamp: Int64

    public init(pattern: String, folderPaths: [String], recursive: Bool, timestamp: Int64) {
        self.pattern = pattern
        self.folderPaths = folderPaths
        self.recursive = recursive
        self.timestamp = timestamp
    }
}

/// File Station 传输日志条目。
public struct FileTransferLogEntry: Identifiable, Equatable, Sendable {
    public let id: String
    public let timestamp: String
    public let level: String
    public let user: String
    public let ipAddress: String
    public let command: String
    public let message: String

    public init(
        id: String,
        timestamp: String,
        level: String,
        user: String,
        ipAddress: String,
        command: String,
        message: String
    ) {
        self.id = id
        self.timestamp = timestamp
        self.level = level
        self.user = user
        self.ipAddress = ipAddress
        self.command = command
        self.message = message
    }
}

/// File Station 传输日志分页结果。
public struct FileTransferLogPage: Equatable, Sendable {
    public let total: Int
    public let offset: Int
    public let entries: [FileTransferLogEntry]

    public init(total: Int, offset: Int, entries: [FileTransferLogEntry]) {
        self.total = total
        self.offset = offset
        self.entries = entries
    }
}

/// 回收站清理状态。
public struct FileRecycleBinStatus: Equatable, Sendable {
    public let isCleaning: Bool

    public init(isCleaning: Bool) {
        self.isCleaning = isCleaning
    }
}

public extension FileRepository {
    private static func fileExtendedUnavailable() -> AppError {
        AppError(
            category: .versionUnsupported,
            isRetryable: false,
            safeUserMessage: L10n.string("files.advanced.unavailable")
        )
    }

    func batchRename(items: [FileBatchRenameItem]) async throws -> [FileItem] {
        throw Self.fileExtendedUnavailable()
    }

    func calculateMultiPathSize(paths: [String]) async throws -> FileDirectorySizeSummary {
        throw Self.fileExtendedUnavailable()
    }

    func fileCompressedDiskSize(remotePath: String) async throws -> Int64? {
        nil
    }

    func renameFavorite(path: String, newName: String) async throws {
        throw Self.fileExtendedUnavailable()
    }

    func clearBrokenFavorites() async throws {
        throw Self.fileExtendedUnavailable()
    }

    func replaceFavorites(_ items: [FavoriteLocation]) async throws {
        throw Self.fileExtendedUnavailable()
    }

    func listSearchHistory(offset: Int, limit: Int) async throws -> [FileSearchHistoryEntry] {
        []
    }

    func deleteSearchHistory(pattern: String) async throws {
        throw Self.fileExtendedUnavailable()
    }

    func reconnectRemoteMount(mountPoint: String) async throws {
        throw Self.fileExtendedUnavailable()
    }

    func loadRecycleBinStatus() async throws -> FileRecycleBinStatus {
        FileRecycleBinStatus(isCleaning: false)
    }

    func emptyRecycleBin(shareName: String?) async throws {
        throw Self.fileExtendedUnavailable()
    }

    func listFileTransferLogs(offset: Int, limit: Int) async throws -> FileTransferLogPage {
        FileTransferLogPage(total: 0, offset: offset, entries: [])
    }
}
