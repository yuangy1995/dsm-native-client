import XCTest
@testable import DsmMobile

@MainActor
final class LSToastCenterTests: XCTestCase {
    func test成功提示在计时结束后自动消失() async {
        let clock = ManualSleep()
        let center = LSToastCenter(sleep: clock.sleep)
        center.show("已完成")
        XCTAssertEqual(center.current?.message, "已完成")
        await clock.waitForSleepers(1)
        XCTAssertEqual(clock.requested, [.milliseconds(2_200)])
        clock.fireAll()
        await Task.yield(); await Task.yield()
        XCTAssertNil(center.current)
    }

    func test错误提示停留更久() async {
        let clock = ManualSleep()
        let center = LSToastCenter(sleep: clock.sleep)
        center.show("失败", kind: .error)
        await clock.waitForSleepers(1)
        XCTAssertEqual(clock.requested, [.milliseconds(3_400)])
    }

    func test相同文案只刷新计时不替换提示() async {
        let clock = ManualSleep()
        let center = LSToastCenter(sleep: clock.sleep)
        center.show("已复制")
        let first = center.current?.id
        await clock.waitForSleepers(1)
        center.show("已复制")
        XCTAssertEqual(center.current?.id, first)
        await clock.waitForSleepers(2)
        // 旧计时已取消，只有最新计时生效。
        clock.fire(at: 0)
        await Task.yield(); await Task.yield()
        XCTAssertNotNil(center.current)
        clock.fire(at: 1)
        await Task.yield(); await Task.yield()
        XCTAssertNil(center.current)
    }

    func test不同文案立即替换且点击可关闭() {
        let center = LSToastCenter(sleep: { _ in try await Task.sleep(for: .seconds(60)) })
        center.show("第一条")
        center.show("第二条", kind: .info)
        XCTAssertEqual(center.current?.message, "第二条")
        center.dismiss()
        XCTAssertNil(center.current)
    }
}

/// 可手动推进的等待，避免测试依赖真实时间。
final class ManualSleep: @unchecked Sendable {
    private let lock = NSLock()
    private var continuations: [CheckedContinuation<Void, Error>?] = []
    private(set) var requested: [Duration] = []

    var sleep: @Sendable (Duration) async throws -> Void {
        { [self] duration in
            try await withCheckedThrowingContinuation { continuation in
                lock.withLock {
                    requested.append(duration)
                    continuations.append(continuation)
                }
            }
        }
    }

    func waitForSleepers(_ count: Int) async {
        while lock.withLock({ continuations.count }) < count { await Task.yield() }
    }

    func fire(at index: Int) {
        let continuation = lock.withLock { () -> CheckedContinuation<Void, Error>? in
            defer { continuations[index] = nil }
            return continuations[index]
        }
        continuation?.resume()
    }

    func fireAll() {
        for index in 0..<lock.withLock({ continuations.count }) { fire(at: index) }
    }
}
