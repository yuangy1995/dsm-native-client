import Foundation
import Network
import Observation

/// 传输与流量提醒使用的网络分级。
enum MobileNetworkKind: Equatable, Sendable {
    /// 不计费的 Wi‑Fi 或有线网络。
    case freeWiFi
    /// 系统标记为计费的 Wi‑Fi（例如手机热点）。
    case meteredHotspot
    case cellular
    case offline
    /// 当前 NAS 经 QuickConnect 中转，速度与流量受限。
    case relay

    var isMetered: Bool { self == .meteredHotspot || self == .cellular }
}

/// 网络路径快照。签名包含接口、网关、计费与低数据模式，确保切换不同 Wi‑Fi 或 Wi‑Fi ↔ 蜂窝都会被识别。
struct MobilePathSnapshot: Equatable, Sendable {
    var isSatisfied: Bool
    var interfaces: [String] = []
    var gateways: [String] = []
    var isExpensive = false
    var isConstrained = false
    var usesCellular = false

    var signature: String {
        guard isSatisfied else { return "unsatisfied" }
        return "satisfied|\(interfaces.sorted().joined(separator: ","))|\(gateways.sorted().joined(separator: ","))"
            + "|exp:\(isExpensive)|con:\(isConstrained)|cell:\(usesCellular)"
    }

    var kind: MobileNetworkKind {
        guard isSatisfied else { return .offline }
        if usesCellular { return .cellular }
        return isExpensive || isConstrained ? .meteredHotspot : .freeWiFi
    }

    nonisolated init(isSatisfied: Bool, interfaces: [String] = [], gateways: [String] = [], isExpensive: Bool = false,
                     isConstrained: Bool = false, usesCellular: Bool = false) {
        self.isSatisfied = isSatisfied
        self.interfaces = interfaces
        self.gateways = gateways
        self.isExpensive = isExpensive
        self.isConstrained = isConstrained
        self.usesCellular = usesCellular
    }

    nonisolated init(_ path: NWPath) {
        let satisfied = path.status == .satisfied
        self.init(isSatisfied: satisfied,
                  interfaces: path.availableInterfaces.map { "\($0.name):\(String(describing: $0.type))" },
                  gateways: path.gateways.map { String(describing: $0) },
                  isExpensive: path.isExpensive, isConstrained: path.isConstrained,
                  usesCellular: satisfied && path.usesInterfaceType(.cellular) && !path.usesInterfaceType(.wifi)
                      && !path.usesInterfaceType(.wiredEthernet))
    }
}

/// 经过防抖确认的网络变化。
struct MobileNetworkChange: Equatable, Sendable {
    let previous: MobilePathSnapshot
    let current: MobilePathSnapshot

    /// 从不计费网络切到计费网络，适合自动暂停传输。
    var becameMetered: Bool { !previous.kind.isMetered && current.kind.isMetered }
    /// 从计费网络回到不计费网络，适合恢复因流量保护暂停的传输。
    var becameUnmetered: Bool { previous.kind.isMetered && current.kind == .freeWiFi }
}

/// 监听系统网络路径。`kind` 立即更新供界面展示；变化通知按签名去重并防抖 1.5 秒后发给订阅者。
@MainActor
@Observable
final class MobileNetworkMonitor {
    typealias Handler = @MainActor (MobileNetworkChange) -> Void

    private(set) var path: MobilePathSnapshot?

    @ObservationIgnored private let debounce: Duration
    @ObservationIgnored private var delivered: MobilePathSnapshot?
    @ObservationIgnored private var pending: Task<Void, Never>?
    @ObservationIgnored private var handlers: [UUID: Handler] = [:]
    @ObservationIgnored private var monitor: NWPathMonitor?

    init(debounce: Duration = .milliseconds(1_500)) {
        self.debounce = debounce
    }

    /// 路径未知前按不计费网络处理，避免误报流量提醒。
    var kind: MobileNetworkKind { path?.kind ?? .freeWiFi }

    /// 某台 NAS 的传输分级：本机网络优先，其次为中转路线。
    func transferKind(for workspace: MobileWorkspace?) -> MobileNetworkKind {
        let local = kind
        if local == .freeWiFi, workspace?.route == .relay { return .relay }
        return local
    }

    func start() {
        guard monitor == nil else { return }
        let monitor = NWPathMonitor()
        monitor.pathUpdateHandler = { [weak self] path in
            let snapshot = MobilePathSnapshot(path)
            Task { @MainActor [weak self] in self?.receive(snapshot) }
        }
        monitor.start(queue: DispatchQueue(label: "lanstash.mobile.network-monitor"))
        self.monitor = monitor
    }

    @discardableResult
    func addHandler(_ handler: @escaping Handler) -> UUID {
        let id = UUID()
        handlers[id] = handler
        return id
    }

    func removeHandler(_ id: UUID) { handlers[id] = nil }

    func receive(_ snapshot: MobilePathSnapshot) {
        path = snapshot
        guard let delivered else {
            delivered = snapshot
            return
        }
        pending?.cancel()
        pending = nil
        guard snapshot.signature != delivered.signature else { return }
        pending = Task { [weak self, debounce] in
            do { try await Task.sleep(for: debounce) } catch { return }
            self?.deliver(snapshot)
        }
    }

    private func deliver(_ snapshot: MobilePathSnapshot) {
        guard let previous = delivered, previous.signature != snapshot.signature else { return }
        delivered = snapshot
        pending = nil
        let change = MobileNetworkChange(previous: previous, current: snapshot)
        for handler in handlers.values { handler(change) }
    }
}
