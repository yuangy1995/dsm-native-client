import XCTest

final class MobileLaunchUITests: XCTestCase {
    override func setUp() {
        continueAfterFailure = false
    }

    @MainActor func test首次启动显示空设备列表并可进入全屏添加表单() {
        let app = XCUIApplication()
        app.launchArguments = ["-ls-ui-testing"]
        app.launch()

        let add = app.buttons["devices.add"].firstMatch
        XCTAssertTrue(add.waitForExistence(timeout: 10))
        add.tap()

        let connect = app.buttons["editor.connect"]
        XCTAssertTrue(connect.waitForExistence(timeout: 5))
        XCTAssertFalse(connect.isEnabled, "必填项为空时不能提交")
        XCTAssertTrue(app.textFields["editor.address"].exists)
        XCTAssertTrue(app.secureTextFields["editor.password"].exists)
        XCTAssertTrue(app.navigationBars.buttons.element(boundBy: 0).exists, "全屏子页提供标准返回按钮")
    }

    @MainActor func test工作区自适应导航与多台NAS切换() {
        let app = XCUIApplication()
        app.launchArguments = ["-ls-ui-testing", "-ls-ui-workspace"]
        app.launch()

        let nas = app.buttons["shell.nas"].firstMatch
        XCTAssertTrue(nas.waitForExistence(timeout: 10))
        let isPhone = app.buttons["tab.more"].waitForExistence(timeout: 3)

        if isPhone {
            XCTAssertTrue(app.buttons["tab.files"].exists)
            XCTAssertTrue(app.buttons["tab.settings"].exists)
            XCTAssertFalse(app.buttons["tab.photos"].exists, "默认只固定文件")

            app.buttons["tab.more"].tap()
            let containers = app.buttons["more.containers"]
            XCTAssertTrue(containers.waitForExistence(timeout: 5))
            XCTAssertFalse(app.buttons["more.files"].exists, "更多菜单不重复底栏已有项目")
            containers.tap()
            XCTAssertTrue(app.buttons["tab.more"].waitForExistence(timeout: 5))

            app.buttons["tab.more"].tap()
            let customize = app.buttons["more.customize"]
            XCTAssertTrue(customize.waitForExistence(timeout: 5))
            customize.tap()
            let photos = app.buttons["customize.photos"]
            XCTAssertTrue(photos.waitForExistence(timeout: 5))
            photos.tap()
            app.buttons["customize.chat"].tap()
            XCTAssertFalse(app.buttons["customize.nas"].isEnabled, "达到 3 项上限后不能再选")
            XCTAssertTrue(app.buttons["tab.photos"].exists)
            XCTAssertTrue(app.buttons["tab.chat"].exists)
            app.navigationBars.buttons.element(boundBy: 0).tap()
        } else {
            let sidebarItem = app.descendants(matching: .any)["sidebar.containers"].firstMatch
            XCTAssertTrue(sidebarItem.waitForExistence(timeout: 5))
            sidebarItem.tap()
            XCTAssertTrue(app.descendants(matching: .any)["sidebar.settings"].exists)
        }

        app.buttons["shell.tasks"].firstMatch.tap()
        let home = isPhone ? app.buttons["tab.files"].firstMatch : app.descendants(matching: .any)["sidebar.files"].firstMatch
        XCTAssertTrue(home.waitForExistence(timeout: 5))
        home.tap()

        XCTAssertTrue(nas.waitForExistence(timeout: 5))
        nas.tap()
        let items = app.buttons.matching(identifier: "shell.nas.item")
        XCTAssertTrue(items.firstMatch.waitForExistence(timeout: 5))
        XCTAssertEqual(items.count, 2)
        app.buttons["shell.nas.add"].tap()
        let close = app.buttons["devices.close"]
        XCTAssertTrue(close.waitForExistence(timeout: 5))
        close.tap()
        XCTAssertTrue(app.buttons["shell.nas"].firstMatch.waitForExistence(timeout: 5))
    }
}
