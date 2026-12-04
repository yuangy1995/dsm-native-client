import Observation
import SwiftUI

/// 外壳级子页面，可从任一一级页面推入。
enum MobileShellRoute: Hashable {
    case taskCenter
    case customizeTabBar
}

/// 工作区外壳导航状态：当前一级页面、已访问（保活）页面与各页面的导航路径。随工作区一起创建与释放。
@MainActor
@Observable
final class MobileShellState {
    private(set) var current: MobileModule = .files
    /// 已访问过的一级页面保持存活，切回时保留列表、路径与滚动位置。
    private(set) var visited: [MobileModule] = [.files]
    var paths: [MobileModule: NavigationPath] = [:]

    /// 选择一级页面；再次点击当前页面时返回该页根部。
    func select(_ module: MobileModule) {
        if current == module {
            paths[module] = NavigationPath()
            return
        }
        current = module
        if !visited.contains(module) { visited.append(module) }
    }

    func push(_ route: MobileShellRoute) {
        paths[current, default: NavigationPath()].append(route)
    }

    /// 权限刷新后只过滤入口；当前页面不再可用时回到文件。
    func retain(available: [MobileModule]) {
        visited.removeAll { !available.contains($0) }
        for module in paths.keys where !available.contains(module) { paths[module] = nil }
        if !available.contains(current) { current = .files }
        if !visited.contains(current) { visited.append(current) }
    }
}
