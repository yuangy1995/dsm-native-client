#if DEBUG
import DsmCore
import Foundation

extension MobileAppModel {
    /// 界面测试专用（`-ls-ui-workspace`）：注入两台示例 NAS 的已登录工作区并授权全部模块，不发起登录请求。
    func installUITestWorkspaces() {
        let arguments = ProcessInfo.processInfo.arguments
        guard arguments.contains("-ls-ui-testing"), arguments.contains("-ls-ui-workspace") else { return }
        let samples = [("Alpha", "alpha.example.com"), ("Beta", "192.168.50.2")]
        for (name, host) in samples {
            guard let profile = try? NasProfile(displayName: name, host: host, port: 5001, usernameHint: "tester") else { continue }
            let workspace = MobileWorkspace(profile: profile, connection: profile, capabilities: CapabilitySet([:]),
                                            session: AuthSession(sid: "ui-test", synoToken: nil, did: nil, isPortalPort: false))
            guard let context = try? session.makeContext(workspace) else { continue }
            context.grantModulesForUITesting(Set(MobileModule.allCases))
            session.attach(context)
        }
        if let first = session.contexts.first { session.activate(first.id) }
    }
}
#endif
