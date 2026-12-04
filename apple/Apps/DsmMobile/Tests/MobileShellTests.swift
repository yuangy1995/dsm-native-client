import DsmCore
import DsmNetwork
import XCTest
@testable import DsmMobile

@MainActor
final class MobileShellTests: XCTestCase {
    private let all: [MobileModule] = MobileModule.allCases

    func test默认只显示文件更多和设置() {
        let layout = MobileTabBarLayout(available: all, customPins: nil)
        XCTAssertEqual(layout.pinned, [.files])
        XCTAssertTrue(layout.showsMore)
        XCTAssertEqual(layout.overflow, [.photos, .chat, .nas, .downloads, .containers, .virtualMachines])
        XCTAssertEqual(layout.itemCount, 3)
    }

    func test可用模块不超过四个时全部固定且不显示更多() {
        let layout = MobileTabBarLayout(available: [.files, .photos, .chat, .nas, .settings], customPins: [.chat])
        XCTAssertEqual(layout.pinned, [.files, .photos, .chat, .nas])
        XCTAssertFalse(layout.showsMore)
        XCTAssertFalse(layout.isCustomizable)
        XCTAssertEqual(layout.itemCount, 5)

        let minimal = MobileTabBarLayout(available: [.files, .settings], customPins: nil)
        XCTAssertEqual(minimal.pinned, [.files])
        XCTAssertEqual(minimal.itemCount, 2)
    }

    func test超过四个时自定义上限严格为三项且底栏不超过五项() {
        let layout = MobileTabBarLayout(available: all, customPins: [.photos, .chat, .nas, .downloads])
        XCTAssertEqual(layout.pinned, [.photos, .chat, .nas], "第 4 项不得被静默隐藏，只保留前 3 项")
        XCTAssertEqual(layout.pinned.count, MobileTabBarLayout.pinLimit)
        XCTAssertEqual(layout.itemCount, 5)
        XCTAssertEqual(layout.overflow, [.files, .downloads, .containers, .virtualMachines])
    }

    func test自定义项中不可用的模块被过滤() {
        let available: [MobileModule] = [.files, .photos, .chat, .downloads, .containers, .settings]
        let layout = MobileTabBarLayout(available: available, customPins: [.virtualMachines, .chat, .chat])
        XCTAssertEqual(layout.pinned, [.chat])
        XCTAssertFalse(layout.overflow.contains(.virtualMachines))
    }

    func test当前模块在更多中时更多槽位高亮该模块() {
        let layout = MobileTabBarLayout(available: all, customPins: nil)
        XCTAssertEqual(layout.moreSlotModule(current: .containers), .containers)
        XCTAssertNil(layout.moreSlotModule(current: .files))
        XCTAssertNil(layout.moreSlotModule(current: .settings))
    }

    func test底栏自定义持久化在本机() throws {
        let suite = "MobileShellTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let settings = MobileAppSettings(defaults: defaults)
        XCTAssertNil(settings.tabBarPins)
        settings.tabBarPins = [.photos, .chat]
        XCTAssertEqual(MobileAppSettings(defaults: defaults).tabBarPins, [.photos, .chat])
    }

    func test底栏至少保留一项固定且禁止取消最后一项() {
        let emptyFallback = MobileTabBarLayout(available: all, customPins: [])
        XCTAssertEqual(emptyFallback.pinned, [.files], "空自定义列表须兜底保留默认固定项")

        let unavailableFallback = MobileTabBarLayout(
            available: [.photos, .chat, .nas, .downloads, .containers, .settings],
            customPins: [.virtualMachines]
        )
        XCTAssertEqual(unavailableFallback.pinned, [.photos], "自定义项全部不可用时回退至首个可用模块")

        let single = MobileTabBarLayout(available: all, customPins: [.files])
        XCTAssertNil(single.toggling(.files), "仅剩 1 项固定时禁止取消")

        let pair = MobileTabBarLayout(available: all, customPins: [.files, .photos])
        XCTAssertEqual(pair.toggling(.photos), [.files])
    }

    func test底栏固定项支持上下排序并持久化顺序() throws {
        let suite = "MobileShellTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let settings = MobileAppSettings(defaults: defaults)
        settings.tabBarPins = [.files, .photos, .chat]
        let initial = MobileTabBarLayout(available: all, customPins: settings.tabBarPins)
        XCTAssertNil(initial.moving(.files, by: -1), "首项不能再上移")
        XCTAssertNil(initial.moving(.chat, by: 1), "末项不能再下移")

        let movedUp = try XCTUnwrap(initial.moving(.chat, by: -1))
        XCTAssertEqual(movedUp, [.files, .chat, .photos])
        settings.tabBarPins = movedUp

        let reloaded = MobileAppSettings(defaults: defaults)
        XCTAssertEqual(reloaded.tabBarPins, [.files, .chat, .photos])
        let reloadedLayout = MobileTabBarLayout(available: all, customPins: reloaded.tabBarPins)
        XCTAssertEqual(reloadedLayout.pinned, [.files, .chat, .photos])

        let movedDown = try XCTUnwrap(reloadedLayout.moving(.files, by: 1))
        XCTAssertEqual(movedDown, [.chat, .files, .photos])
    }

    func test底栏自定义重置默认恢复为文件() throws {
        let suite = "MobileShellTests.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }

        let settings = MobileAppSettings(defaults: defaults)
        settings.tabBarPins = [.chat, .photos]
        XCTAssertEqual(MobileTabBarLayout(available: all, customPins: settings.tabBarPins).pinned, [.chat, .photos])

        settings.tabBarPins = nil
        let reloaded = MobileAppSettings(defaults: defaults)
        XCTAssertNil(reloaded.tabBarPins)
        XCTAssertEqual(MobileTabBarLayout(available: all, customPins: reloaded.tabBarPins).pinned, [.files])
    }

    func test页签保活记录已访问页面且再次点击回到根部() {
        let state = MobileShellState()
        state.select(.photos)
        state.select(.settings)
        XCTAssertEqual(state.visited, [.files, .photos, .settings])
        state.push(.taskCenter)
        XCTAssertEqual(state.paths[.settings]?.count, 1)
        state.select(.settings)
        XCTAssertEqual(state.paths[.settings]?.count, 0)
        state.retain(available: [.files, .settings])
        XCTAssertEqual(state.visited, [.files, .settings])
        XCTAssertEqual(state.current, .settings)
        state.select(.photos)
        state.retain(available: [.files, .settings])
        XCTAssertEqual(state.current, .files, "权限收回后回到文件")
    }

    func test任务角标超过九十九显示九十九加() {
        XCTAssertEqual(MobileTaskCenterButton.badgeText(7), 7.formatted())
        XCTAssertEqual(MobileTaskCenterButton.badgeText(99), 99.formatted())
        XCTAssertTrue(MobileTaskCenterButton.badgeText(120).hasPrefix("99"))
    }

    func test保鲜窗口内复用超过后静默刷新() {
        let start = Date(timeIntervalSince1970: 1_000)
        var freshness = MobileFreshness()
        XCTAssertEqual(freshness.action(now: start), .load)
        freshness.markLoaded(now: start)
        XCTAssertEqual(freshness.action(now: start.addingTimeInterval(44)), .reuse)
        XCTAssertEqual(freshness.action(now: start.addingTimeInterval(46)), .refreshInBackground)
        XCTAssertEqual(freshness.action(window: MobileFreshness.chatWindow, now: start.addingTimeInterval(14)), .reuse)
        XCTAssertEqual(freshness.action(window: MobileFreshness.chatWindow, now: start.addingTimeInterval(16)), .refreshInBackground)
        freshness.invalidate()
        XCTAssertEqual(freshness.action(now: start), .load)
    }

    func test离开工作区释放页面状态并暂停可见性() throws {
        let context = try makeContext()
        let now = Date()
        context.activate()
        context.setVisibleModule(.chat)
        context.markFresh("chat", now: now)
        XCTAssertTrue(context.isVisible(.chat))
        XCTAssertEqual(context.freshnessAction(for: "chat", window: MobileFreshness.chatWindow, now: now), .reuse)
        context.setForeground(false)
        XCTAssertFalse(context.isVisible(.chat), "后台时暂停轮询")
        context.setForeground(true)
        context.deactivate()
        XCTAssertFalse(context.isVisible(.chat))
        XCTAssertEqual(context.freshnessAction(for: "chat", now: now), .load)
        XCTAssertEqual(context.availableModules, [.files, .settings])
    }

    func test真实DSM能力下照片无需selectedVersion且管理员允许容器() async throws {
        // 真实 DSM 上 SYNO.Foto.* 不参与全局自动选版，selectedVersion 为 nil；必须按 min<=1<=max 与 json 判定。
        let photoAPIs = ["SYNO.Foto.UserInfo", "SYNO.Foto.Setting.User", "SYNO.Foto.Setting.Admin", "SYNO.Foto.Setting.TeamSpace"]
        var caps: [String: ApiCapability] = [:]
        for name in photoAPIs {
            caps[name] = ApiCapability(name: name, path: "entry.cgi", minVersion: 1, maxVersion: 2,
                                       requestFormat: .json, selectedVersion: nil)
        }
        caps[DsmAPIName.dockerContainer] = ApiCapability(name: DsmAPIName.dockerContainer, path: "entry.cgi",
                                                         minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1)
        caps[DsmAPIName.downloadStation2Task] = ApiCapability(name: DsmAPIName.downloadStation2Task, path: "entry.cgi",
                                                              minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2)
        caps[DsmAPIName.virtualizationGuest] = ApiCapability(name: DsmAPIName.virtualizationGuest, path: "entry.cgi",
                                                             minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1)
        let set = CapabilitySet(caps)

        XCTAssertTrue(MobileModule.photos.isAvailable(in: set))
        XCTAssertTrue(MobileModule.downloads.isAvailable(in: set))
        XCTAssertTrue(MobileModule.virtualMachines.isAvailable(in: set))

        // 管理员在 AppPrivilege 未显式列出容器键时仍允许进入容器；显式 false 时仍拦截。
        let adminOmitted = DsmDesktopAppPrivileges(applications: [.downloads: true, .virtualMachines: true], isAdministrator: true)
        let reader = MobileModuleAccessReader(capabilities: set, readPrivileges: { adminOmitted }, readPhotoAccess: {})
        let snapshot = await reader.read()
        XCTAssertTrue(snapshot.allowed.contains(.photos))
        XCTAssertTrue(snapshot.allowed.contains(.containers))
        XCTAssertTrue(snapshot.allowed.contains(.downloads))
        XCTAssertTrue(snapshot.allowed.contains(.virtualMachines))

        let adminDeniedContainer = DsmDesktopAppPrivileges(applications: [.containers: false], isAdministrator: true)
        XCTAssertFalse(MobileModuleAccessReader.resolve(adminDeniedContainer, capabilities: set).contains(.containers))

        // 兼容旧版 DSM Docker 键 SYNO.SDS.Docker.Application
        let legacyJSON = #"{"Session":{"is_admin":false,"isLogined":true},"AppPrivilege":{"SYNO.SDS.Docker.Application":true}}"#
        let decoded = try JSONDecoder().decode(DsmDesktopAppPrivileges.self, from: Data(legacyJSON.utf8))
        XCTAssertEqual(decoded.applications[.containers], true)
    }

    private func makeContext() throws -> MobileWorkspaceContext {
        let profile = try NasProfile(displayName: "NAS", host: "nas.example.com", port: 5001, usernameHint: "alice")
        let workspace = MobileWorkspace(profile: profile, connection: profile, capabilities: CapabilitySet([:]),
                                        session: AuthSession(sid: "sid", synoToken: nil, did: nil, isPortalPort: false))
        return try MobileWorkspaceContext(workspace: workspace, toasts: LSToastCenter(), network: MobileNetworkMonitor(),
                                          tasks: MobileTaskCenter(), session: nil)
    }
}
