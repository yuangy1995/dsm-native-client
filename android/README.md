<!-- doc-role: platform-readme -->
<!-- last-reviewed: 2026-12-02 -->

# Android 原生客户端

Kotlin、Jetpack Compose、Coroutines、OkHttp 与 Android Keystore。包名为 `io.github.qwertyuiop1995.dsmnativeclient`，最低 API 29；Debug 使用 `.debug` 后缀。当前 compile/target API 37，JVM 输出 17，工具版本以[Gradle 配置](app/build.gradle.kts)、[插件](build.gradle.kts)、[Wrapper](gradle/wrapper/gradle-wrapper.properties)和[CI](../.github/workflows/android-build.yml)为准。

功能现状在[五端矩阵](../docs/progress/PLATFORM_MATRIX.md)与[跨端功能基准](../docs/progress/FEATURE_BASELINE_ZH.md)维护，限制与待办见[限制清单](../docs/progress/KNOWN_LIMITATIONS.md)。视觉与配色对齐 macOS 雾白／墨黑体系，开发与交互规范见[Android 开发指南](../docs/development/ANDROID_DEVELOPMENT_GUIDE_ZH.md)与[Android UI 规范](../docs/design/ANDROID_UI_SPEC_ZH.md)。

## 源码结构与系统边界

源码按“共享底座 + 垂直业务模块”组织，位于 `app/src/main/java/io/github/qwertyuiop1995/dsmnativeclient/`：

- `domain/`、`network/`、`storage/`、`localization/`、`ui/theme/`：核心模型、统一 DSM 传输与 TLS 证书钉扎/QuickConnect/局域网访问保护、Keystore 加密配置与身份隔离、双语错误映射及 macOS 同源雾白／墨黑主题。
- `core/`：通用五态组件库（`designsystem`）、`MutationResult` 与桌面权限白名单（`model`）、多 NAS 会话隔离容器（`session`）与统一任务中心/前台传输服务（`tasks`）。
- `feature/`：按业务解耦的独立模块——`auth`（登录与证书核对）、`shell`（手机底栏/平板侧栏自适应外壳）、`files`（File Station）、`photos`（Synology Photos）、`chat`（Synology Chat）、`downloads`（Download Station）、`containers`（Container Manager）、`nas`（NAS 系统与存储/套件管理）、`vms`（Virtual Machine Manager）及 `settings`（本机外观与语言设置）。

每个 NAS/账号保持独立会话、授权、页面与任务归属；后台资格、系统文件边界及未知结果不重放规则见[平台集成](../docs/development/PLATFORM_INTEGRATION.md)。

## 开发与验证

安装 [CI](../.github/workflows/android-build.yml) 使用的 Java 与 Android SDK；本机 `local.properties`、签名材料和真实配置不提交。在 `android` 目录运行：

```sh
./gradlew :app:testDebugUnitTest
./gradlew :app:assembleDebug :app:assembleRelease :app:minifyReleaseWithR8
./gradlew :app:assembleDebugAndroidTest :app:lintDebug
```

Windows 使用 `gradlew.bat`。完整 JVM、Release/R8、仪器包与 lint 同步由托管 Runner 验证；设备测试只使用专用模拟器/测试账号。Release 在未提供私有 keystore 时使用 debug 签名便于测试，不能据此称为正式发布。

仓库根目录的质量检查：

```sh
python3 tools/localization/check_localization.py
python3 tools/codex/check_documentation.py --strict-release
```

API 参数与恢复语义见[API 目录](../docs/api/README.md)，证据范围见[验证原则](../docs/quality/VERIFICATION_LEVELS_ZH.md)。系统权限、长期后台、真实 NAS 与物理 TalkBack 需要单独验收。
