<!-- doc-role: platform-readme -->
<!-- last-reviewed: 2026-12-03 -->

# iPhone / iPad 客户端

岚仓的通用 SwiftUI App，最低 iOS/iPadOS 17。业务语义以 macOS 为基准，交互遵循 iPhone 与 iPad 原生规范；功能状态以[功能矩阵](../../../docs/progress/PLATFORM_MATRIX.md)为准。

## 结构

| 目录 | 内容 |
| --- | --- |
| `Sources/App` | 入口、组合根、本机偏好与启动环境 |
| `Sources/DesignSystem` | 雾白／深墨双主题色板、卡片表面、居中卡片弹窗、贴靠气泡菜单、分组表单与全局悬浮提示 |
| `Sources/Session` | 设备配置、登录连接、证书确认、安全存储、会话校验、多 NAS 工作区上下文、并发探测与网络路线切换 |
| `Sources/Shell` | 根视图、模块权限、iPhone 底栏与“更多”菜单、iPad 侧栏、页签保活与自定义底栏 |
| `Sources/Features` | 按模块划分的页面；各模块根视图以 `MobileWorkspaceContext` 为唯一入口 |
| `ExtensionShared`、`ShareExtension` | 系统分享扩展及其与主 App 共用的账号快照 |
| `FilesShared`、`FileProviderExtension` | 系统“文件”扩展，共用 `DsmFileProviderRuntime` |

## 界面约定

- 复杂表单与管理页使用导航栈推入的全屏子页面；快捷操作与轻量选择使用居中卡片弹窗或贴靠气泡菜单，不使用底部半屏面板。
- 卡片、弹窗、菜单与提示只使用纯白（雾白）或深墨表面，配 1px 描边与轻柔阴影。
- 操作结果统一使用顶部悬浮提示：成功与提示 2.2 秒、错误 3.4 秒后消失，轻点可关闭；只有表单错误等需要对照处理的内容内联显示。
- 自动登录只在冷启动时触发；退出登录只清除会话，不改变自动登录与已保存密码。
- iPhone 底栏不超过 5 项：可用模块（不含设置）不超过 4 个时全部固定；超过时固定“更多”与“设置”，自定义固定项最多 3 个。iPad 使用侧栏列出全部已授权模块。
- 已访问的一级页面按工作区保活；页面数据 45 秒（消息 15 秒）内直接复用，过期后先展示旧内容再后台刷新；隐藏页面暂停轮询。切换 NAS 时释放旧工作区的页面状态。
- 多台 NAS 可同时在线，前台每 4 分钟做一次只读保活。QuickConnect 候选地址并发探测（局域网约 2.5 秒、外网约 5 秒上限）；网络变化经 1.5 秒防抖后，切到蜂窝或计费网络时从局域网回落到外网或中转，回到同局域网时校验会话后原地切回局域网，不重新登录。

## 构建与测试

使用 [Apple 工作流](../../../.github/workflows/apple-build.yml)锁定的 Xcode/XcodeGen，从仓库根目录运行：

```sh
xcodegen generate --spec apple/Apps/DsmMobile/project.yml
xcodebuild test -project apple/Apps/DsmMobile/DsmMobile.xcodeproj -scheme DsmMobile -destination 'platform=iOS Simulator,id=<测试设备ID>' -parallel-testing-enabled NO CODE_SIGNING_ALLOWED=YES CODE_SIGN_IDENTITY=-
```

分别选择 iPhone 与 iPad 模拟器。界面测试以仅 Debug 可用的 `-ls-ui-testing` 启动参数运行，使用隔离偏好与仅存在于内存的登录信息；另加 `-ls-ui-workspace` 时注入两台示例 NAS 的工作区以检查导航外壳。Release 不包含这些入口。修改共享包时另运行 `swift test --package-path apple`。

正式 App/Share/Files 的团队、App Group 与共享会话权限须一致，见[签名配置](../../../docs/releases/MACOS_GITHUB_RELEASE_ZH.md)。真机与真实 NAS 条件见[限制清单](../../../docs/progress/KNOWN_LIMITATIONS.md)；模拟器通过不表示系统文件、后台调度或正式分发完成。
