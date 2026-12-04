import DsmCore
import Foundation

/// 设备配置与自动登录开关的本机持久化，沿用既有存储键。
struct MobileProfileStore {
    static let profilesKey = "lanstash.mobile.profiles.v1"
    static let lastProfileKey = "lanstash.mobile.last-profile.v1"
    static let autoLoginPrefix = "lanstash.mobile.auto-login.v1."

    let defaults: UserDefaults

    func load() -> [NasProfile] {
        guard let data = defaults.data(forKey: Self.profilesKey),
              let profiles = try? JSONDecoder().decode([NasProfile].self, from: data) else { return [] }
        return profiles
    }

    func save(_ profiles: [NasProfile]) {
        guard let data = try? JSONEncoder().encode(profiles) else { return }
        defaults.set(data, forKey: Self.profilesKey)
    }

    var lastProfileID: UUID? {
        get { defaults.string(forKey: Self.lastProfileKey).flatMap(UUID.init(uuidString:)) }
        nonmutating set { defaults.set(newValue?.uuidString, forKey: Self.lastProfileKey) }
    }

    func autoLogin(for id: UUID) -> Bool { defaults.bool(forKey: Self.autoLoginPrefix + id.uuidString) }

    func setAutoLogin(_ enabled: Bool, for id: UUID) {
        defaults.set(enabled, forKey: Self.autoLoginPrefix + id.uuidString)
    }

    func removeAutoLogin(for id: UUID) { defaults.removeObject(forKey: Self.autoLoginPrefix + id.uuidString) }
}
