import Foundation

/// iPhone 底栏布局规则（严格不超过 5 项）：
/// - 可用模块（不含设置）不超过 4 个时全部固定，加设置，不显示“更多”；
/// - 超过 4 个时固定显示“更多”与“设置”，自定义固定项至少保留 1 项、上限为 3 项，自定义页的 `N / 3` 与底栏一致。
struct MobileTabBarLayout: Equatable, Sendable {
    static let minPinned = 1
    static let pinLimit = 3
    static let maxPinnedWithoutMore = 4
    static let defaultPins: [MobileModule] = [.files]

    let pinned: [MobileModule]
    let overflow: [MobileModule]

    var showsMore: Bool { !overflow.isEmpty }

    /// 底栏实际展示的项目数（固定项 + 可能的“更多” + 设置）。
    var itemCount: Int { pinned.count + (showsMore ? 1 : 0) + 1 }

    /// 用户是否可以自定义固定项。
    var isCustomizable: Bool { showsMore }

    init(available: [MobileModule], customPins: [MobileModule]?) {
        let modules = MobileModule.allCases.filter { $0 != .settings && available.contains($0) }
        guard modules.count > Self.maxPinnedWithoutMore else {
            pinned = modules
            overflow = []
            return
        }
        var pins: [MobileModule] = []
        for module in customPins ?? Self.defaultPins where modules.contains(module) && !pins.contains(module) {
            pins.append(module)
        }
        if pins.count < Self.minPinned {
            for fallback in Self.defaultPins where modules.contains(fallback) && !pins.contains(fallback) {
                pins.append(fallback)
                if pins.count >= Self.minPinned { break }
            }
            if pins.count < Self.minPinned, let first = modules.first {
                pins.append(first)
            }
        }
        let kept = Array(pins.prefix(Self.pinLimit))
        pinned = kept
        overflow = modules.filter { !kept.contains($0) }
    }

    /// 当前模块位于“更多”中时，“更多”槽位高亮并展示该模块。
    func moreSlotModule(current: MobileModule) -> MobileModule? {
        overflow.contains(current) ? current : nil
    }

    /// 切换固定状态；取消最后 1 项或超过上限时返回 `nil`。
    func toggling(_ module: MobileModule) -> [MobileModule]? {
        guard isCustomizable else { return nil }
        var pins = pinned
        if let index = pins.firstIndex(of: module) {
            guard pins.count > Self.minPinned else { return nil }
            pins.remove(at: index)
            return pins
        }
        guard pins.count < Self.pinLimit, overflow.contains(module) else { return nil }
        pins.append(module)
        return pins
    }

    /// 调整已固定项在底栏中的排列顺序；越界或未固定时返回 `nil`。
    func moving(_ module: MobileModule, by offset: Int) -> [MobileModule]? {
        guard isCustomizable, offset != 0, let index = pinned.firstIndex(of: module) else { return nil }
        let target = index + offset
        guard pinned.indices.contains(target) else { return nil }
        var pins = pinned
        let item = pins.remove(at: index)
        pins.insert(item, at: target)
        return pins
    }
}
