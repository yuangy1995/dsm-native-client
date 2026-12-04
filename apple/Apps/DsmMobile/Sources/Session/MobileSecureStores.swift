import DsmCore
import DsmLocalization
import DsmNetwork
import Foundation
import Security

/// 真机使用钥匙串保存会话与密码；模拟器使用沙盒内加密存储。
enum MobileSecureStores {
    static func sessions() -> any SessionSecureStoring {
#if targetEnvironment(simulator)
        SimulatorSessionStore(base: LocalFileSecureStore())
#else
        KeychainItemStore(service: "io.github.qwertyuiop1995.dsmnativeclient.session")
#endif
    }

    static func passwords() -> any PasswordSecureStoring {
#if targetEnvironment(simulator)
        SimulatorPasswordStore(base: LocalFileSecureStore())
#else
        KeychainItemStore(service: "io.github.qwertyuiop1995.dsmnativeclient.password")
#endif
    }
}

#if targetEnvironment(simulator)
/// 本地加密存储的删除会同时清除会话与密码；退出登录只应删除会话，因此删除后写回另一项。
struct SimulatorSessionStore: SessionSecureStoring {
    let base: LocalFileSecureStore
    func save(_ session: AuthSession, for profileID: UUID) async throws { try await base.save(session, for: profileID) }
    func load(for profileID: UUID) async throws -> AuthSession? { try await base.load(for: profileID) }
    func remove(for profileID: UUID) async throws {
        let password: String? = try? await base.load(for: profileID)
        try await base.remove(for: profileID)
        if let password { try await base.save(password, for: profileID) }
    }
}

struct SimulatorPasswordStore: PasswordSecureStoring {
    let base: LocalFileSecureStore
    func save(_ password: String, for profileID: UUID) async throws { try await base.save(password, for: profileID) }
    func load(for profileID: UUID) async throws -> String? { try await base.load(for: profileID) }
    func remove(for profileID: UUID) async throws {
        let session: AuthSession? = try? await base.load(for: profileID)
        try await base.remove(for: profileID)
        if let session { try await base.save(session, for: profileID) }
    }
}
#endif

/// 按设备配置编号保存一项钥匙串数据，仅本机解锁后可读。
actor KeychainItemStore: SessionSecureStoring, PasswordSecureStoring {
    private let service: String

    init(service: String) { self.service = service }

    func save(_ session: AuthSession, for profileID: UUID) async throws {
        try write(JSONEncoder().encode(session), for: profileID)
    }

    func load(for profileID: UUID) async throws -> AuthSession? {
        try read(profileID).map { try JSONDecoder().decode(AuthSession.self, from: $0) }
    }

    func save(_ password: String, for profileID: UUID) async throws {
        try write(Data(password.utf8), for: profileID)
    }

    func load(for profileID: UUID) async throws -> String? {
        guard let data = try read(profileID) else { return nil }
        guard let password = String(data: data, encoding: .utf8) else { throw Self.failure }
        return password
    }

    func remove(for profileID: UUID) async throws {
        let status = SecItemDelete(query(profileID) as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw Self.failure }
    }

    private func write(_ data: Data, for profileID: UUID) throws {
        let base = query(profileID)
        SecItemDelete(base as CFDictionary)
        var values = base
        values[kSecValueData as String] = data
        values[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        guard SecItemAdd(values as CFDictionary, nil) == errSecSuccess else { throw Self.failure }
    }

    private func read(_ profileID: UUID) throws -> Data? {
        var values = query(profileID)
        values[kSecReturnData as String] = true
        values[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(values as CFDictionary, &result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = result as? Data else { throw Self.failure }
        return data
    }

    private func query(_ profileID: UUID) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: service,
         kSecAttrAccount as String: profileID.uuidString]
    }

    private static var failure: AppError {
        AppError(category: .unknown, isRetryable: false, safeUserMessage: L10n.string("ios.connect.error.secure-storage"))
    }
}
