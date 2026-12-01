import DsmCore
import Foundation

/// 临时分享的后续阶段与操作回执分开保存；不包含链接、口令或访问凭据。
struct PhotoTemporarySharingRecovery: Codable, Sendable {
    enum Phase: String, Codable { case creating, configure, copy, stop, delete }
    struct Album: Codable, Sendable {
        let id: Int
        let name: String
        init(_ album: SynologyPhotoCollection) { id = album.id; name = album.name }
        var collection: SynologyPhotoCollection { .init(id: id, name: name) }
    }
    let version: Int
    let id: UUID
    let identity: String
    var phase: Phase
    var album: Album?
    var preservedCopy: Album?
    var cancelled = false

    init(id: UUID, identity: String, phase: Phase, album: SynologyPhotoCollection? = nil) {
        version = 1; self.id = id; self.identity = identity; self.phase = phase
        self.album = album.map(Album.init)
    }
    func validate() throws {
        guard version == 1, !identity.isEmpty, phase == .creating || album != nil,
              album.map({ $0.id > 0 && !$0.name.isEmpty }) ?? true,
              preservedCopy.map({ $0.id > 0 && $0.id != album?.id && !$0.name.isEmpty }) ?? true else { throw CocoaError(.coderReadCorrupt) }
    }
}

/// 原子保存一个在途相册操作；只有明确终态才能移除，旧会话不能覆盖新记录。
public final class PhotoAlbumRecoveryStore: @unchecked Sendable {
    public let url: URL
    private let lock = NSLock()
    private var acceptsWrites = true

    public init(url: URL) { self.url = url }
    public func suspendWrites() { lock.withLock { acceptsWrites = false } }

    public func load() throws -> SynologyPhotosAlbumCheckpoint? {
        try lock.withLock {
            guard let checkpoint = try ProtectedJSONFileStore.read(SynologyPhotosAlbumCheckpoint.self, from: url) else { return nil }
            _ = try checkpoint.reviewMutation()
            return checkpoint
        }
    }

    public func save(_ checkpoint: SynologyPhotosAlbumCheckpoint) throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            _ = try checkpoint.reviewMutation()
            try ProtectedJSONFileStore.write(checkpoint, to: url)
        }
    }

    private var codecURL: URL { url.deletingLastPathComponent().appendingPathComponent("codec-v12.json") }
    func loadCodecContinuation() throws -> SynologyPhotosAlbumCheckpoint? {
        try lock.withLock {
            guard let value = try ProtectedJSONFileStore.read(SynologyPhotosAlbumCheckpoint.self, from: codecURL) else { return nil }
            _ = try value.reviewMutation()
            guard case .codec(_, true, true, true) = value.previewMaintenanceDetails else { throw CocoaError(.coderReadCorrupt) }
            return value
        }
    }
    func retainCodecContinuation(operationID: UUID) throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            guard let value = try ProtectedJSONFileStore.read(SynologyPhotosAlbumCheckpoint.self, from: url) else { throw CocoaError(.fileReadNoSuchFile) }
            _ = try value.reviewMutation()
            guard value.operationID == operationID, case .codec(_, true, true, true) = value.previewMaintenanceDetails else { throw CocoaError(.coderReadCorrupt) }
            try ProtectedJSONFileStore.write(value, to: codecURL)
        }
    }
    func clearCodecContinuation() throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            try ProtectedJSONFileStore.removeIfExists(at: codecURL)
        }
    }

    private var temporaryURL: URL { url.deletingLastPathComponent().appendingPathComponent("temporary-v1.json") }
    func loadTemporarySharing() throws -> PhotoTemporarySharingRecovery? {
        try lock.withLock {
            guard let value = try ProtectedJSONFileStore.read(PhotoTemporarySharingRecovery.self, from: temporaryURL) else { return nil }
            try value.validate(); return value
        }
    }
    func saveTemporarySharing(_ value: PhotoTemporarySharingRecovery) throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            try value.validate(); try ProtectedJSONFileStore.write(value, to: temporaryURL)
        }
    }
    func clearTemporarySharing(id: UUID) throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            guard let value = try ProtectedJSONFileStore.read(PhotoTemporarySharingRecovery.self, from: temporaryURL) else { return }
            guard value.id == id else { throw CocoaError(.fileWriteNoPermission) }
            try ProtectedJSONFileStore.removeIfExists(at: temporaryURL)
        }
    }

    public func clear(operationID: UUID) throws {
        try lock.withLock {
            guard acceptsWrites else { throw CocoaError(.fileWriteNoPermission) }
            guard let checkpoint = try ProtectedJSONFileStore.read(SynologyPhotosAlbumCheckpoint.self, from: url) else { return }
            guard checkpoint.operationID == operationID else { throw CocoaError(.fileWriteNoPermission) }
            try ProtectedJSONFileStore.removeIfExists(at: url)
        }
    }
}
