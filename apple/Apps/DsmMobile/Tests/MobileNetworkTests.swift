import DsmCore
import XCTest
@testable import DsmMobile

@MainActor
final class MobileNetworkTests: XCTestCase {
    private let wifiA = MobilePathSnapshot(isSatisfied: true, interfaces: ["en0:wifi"], gateways: ["192.168.1.1:0"])
    private let wifiB = MobilePathSnapshot(isSatisfied: true, interfaces: ["en0:wifi"], gateways: ["10.0.0.1:0"])
    private let cellular = MobilePathSnapshot(isSatisfied: true, interfaces: ["pdp_ip0:cellular"], gateways: ["0.0.0.0:0"],
                                              isExpensive: true, usesCellular: true)
    private let offline = MobilePathSnapshot(isSatisfied: false)

    func test签名覆盖网关计费与断网恢复() {
        XCTAssertNotEqual(wifiA.signature, wifiB.signature, "切换不同 Wi-Fi 必须被识别")
        var hotspot = wifiA
        hotspot.isExpensive = true
        XCTAssertNotEqual(wifiA.signature, hotspot.signature)
        var constrained = wifiA
        constrained.isConstrained = true
        XCTAssertNotEqual(wifiA.signature, constrained.signature)
        XCTAssertEqual(offline.signature, MobilePathSnapshot(isSatisfied: false, interfaces: ["en0:wifi"]).signature)
        XCTAssertNotEqual(offline.signature, wifiA.signature)
    }

    func test网络分级() {
        XCTAssertEqual(wifiA.kind, .freeWiFi)
        var hotspot = wifiA
        hotspot.isExpensive = true
        XCTAssertEqual(hotspot.kind, .meteredHotspot)
        XCTAssertEqual(cellular.kind, .cellular)
        XCTAssertEqual(offline.kind, .offline)
        let change = MobileNetworkChange(previous: wifiA, current: cellular)
        XCTAssertTrue(change.becameMetered)
        XCTAssertTrue(MobileNetworkChange(previous: cellular, current: wifiB).becameUnmetered)
    }

    func test中转路线在免费网络下单独分级() throws {
        let monitor = MobileNetworkMonitor()
        monitor.receive(wifiA)
        let profile = try NasProfile(displayName: "NAS", host: "mynas", port: 5001, usernameHint: "a")
        let relay = MobileWorkspace(profile: profile, connection: profile, capabilities: CapabilitySet([:]),
                                    session: AuthSession(sid: "s", synoToken: nil, did: nil, isPortalPort: false), route: .relay)
        XCTAssertEqual(monitor.transferKind(for: relay), .relay)
        monitor.receive(cellular)
        XCTAssertEqual(monitor.transferKind(for: relay), .cellular)
    }

    func test防抖后只通知最后一次有效变化() async throws {
        let monitor = MobileNetworkMonitor(debounce: .milliseconds(80))
        var changes: [MobileNetworkChange] = []
        monitor.addHandler { changes.append($0) }
        monitor.receive(wifiA)
        monitor.receive(wifiB)
        monitor.receive(cellular)
        XCTAssertEqual(monitor.kind, .cellular, "界面状态立即更新")
        try await waitUntil { changes.count == 1 }
        XCTAssertEqual(changes.first, MobileNetworkChange(previous: wifiA, current: cellular))
        monitor.receive(cellular)
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertEqual(changes.count, 1, "签名未变不重复通知")
        monitor.receive(offline)
        try await waitUntil { changes.count == 2 }
        monitor.receive(wifiA)
        try await waitUntil { changes.count == 3 }
        XCTAssertEqual(changes.last?.previous.isSatisfied, false, "断网恢复同样触发")
    }

    func test并发快探最先成功者胜出且不被慢候选拖住() async throws {
        let prober = MobileRouteProber(lanTimeout: .milliseconds(300), internetTimeout: .milliseconds(600))
        let candidates = [
            MobileRouteProber.Candidate(profile: try profile("192.168.1.9"), route: .lan),
            MobileRouteProber.Candidate(profile: try profile("192.168.1.10"), route: .lan),
            MobileRouteProber.Candidate(profile: try profile("203.0.113.5"), route: .internet)
        ]
        let behaviors: [String: Int?] = ["192.168.1.9": nil, "192.168.1.10": 40, "203.0.113.5": 150]
        let started = Date()
        let result = try await prober.firstReachable(candidates) { profile in
            guard let delay = behaviors[profile.host] ?? nil else {
                try await Task.sleep(for: .seconds(30))
                throw CancellationError()
            }
            try await Task.sleep(for: .milliseconds(delay))
            return CapabilitySet([:])
        }
        XCTAssertEqual(result?.profile.host, "192.168.1.10")
        XCTAssertEqual(result?.route, .lan)
        XCTAssertLessThan(Date().timeIntervalSince(started), 1.0)
    }

    func test全部候选超时返回空() async throws {
        let prober = MobileRouteProber(lanTimeout: .milliseconds(100), internetTimeout: .milliseconds(200))
        let candidates = [
            MobileRouteProber.Candidate(profile: try profile("192.168.1.9"), route: .lan),
            MobileRouteProber.Candidate(profile: try profile("203.0.113.5"), route: .internet)
        ]
        let started = Date()
        let result = try await prober.firstReachable(candidates) { _ in
            try await Task.sleep(for: .seconds(30))
            return CapabilitySet([:])
        }
        XCTAssertNil(result)
        XCTAssertLessThan(Date().timeIntervalSince(started), 1.5)
    }

    func test直接地址按主机识别局域网() {
        XCTAssertEqual(MobileRoute.classify(host: "192.168.0.8"), .lan)
        XCTAssertEqual(MobileRoute.classify(host: "172.20.1.1"), .lan)
        XCTAssertEqual(MobileRoute.classify(host: "172.40.1.1"), .internet)
        XCTAssertEqual(MobileRoute.classify(host: "nas.local"), .lan)
        XCTAssertEqual(MobileRoute.classify(host: "fd00::5"), .lan)
        XCTAssertEqual(MobileRoute.classify(host: "nas.example.com"), .internet)
    }

    private func profile(_ host: String) throws -> NasProfile {
        try NasProfile(displayName: host, host: host, port: 5001, usernameHint: "a")
    }

    private func waitUntil(_ condition: @MainActor () -> Bool) async throws {
        for _ in 0..<300 {
            if condition() { return }
            try await Task.sleep(for: .milliseconds(10))
        }
        XCTFail("等待条件超时")
    }
}
