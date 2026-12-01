import CryptoKit
import Foundation

/// 为移动端各功能操作记录提供统一的受保护 JSON 信封读写、SHA-256 摘要与校验基座。
enum MobileProtectedEnvelopeStore {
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

    static func load<Entry: Codable>(
        _ type: Entry.Type,
        from root: URL,
        fileName: String,
        version: Int = 1,
        requireFileIfProtected: Bool = false
    ) throws -> [Entry] {
        var isDirectory: ObjCBool = false
        if FileManager.default.fileExists(atPath: root.path, isDirectory: &isDirectory), !isDirectory.boolValue {
            throw MobileTransferRecoveryStore.StoreError.invalidRecord
        }
        let url = root.appendingPathComponent(fileName)
        guard FileManager.default.fileExists(atPath: url.path) else {
            if requireFileIfProtected {
                throw MobileTransferRecoveryStore.StoreError.invalidRecord
            }
            return []
        }
        let envelope = try JSONDecoder().decode(Envelope<Entry>.self, from: Data(contentsOf: url))
        guard envelope.version == version else {
            throw MobileTransferRecoveryStore.StoreError.invalidRecord
        }
        return envelope.entries
    }

    static func save<Entry: Codable>(
        _ entries: [Entry],
        to root: URL,
        fileName: String,
        version: Int = 1
    ) throws {
        try MobileTransferRecoveryStore.prepareDirectory(root)
        let data = try JSONEncoder().encode(Envelope(version: version, entries: entries))
        try data.write(to: root.appendingPathComponent(fileName), options: [.atomic, .completeFileProtection])
    }
}
