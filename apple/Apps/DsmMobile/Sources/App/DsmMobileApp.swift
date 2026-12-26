import DsmLocalization
import SwiftUI

@main
struct DsmMobileApp: App {
    @UIApplicationDelegateAdaptor(DsmMobileAppDelegate.self) private var appDelegate
    @State private var model = MobileAppModel.live()
    @State private var language = AppLanguageStore.shared

    var body: some Scene {
        WindowGroup {
            MobileRootView(model: model)
                .environment(language)
                .environment(\.locale, language.locale)
                .onChange(of: language.selection, initial: true) { _, selection in
                    // 分享与“文件”扩展跟随 App 语言。
                    MobileExtensionStorage.preferences?.set(selection.rawValue, forKey: AppLanguageStore.preferenceKey)
                }
        }
    }
}
