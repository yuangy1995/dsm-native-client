<!-- doc-role: platform-readme -->
<!-- last-reviewed: 2026-12-02 -->

# Android 原生客户端

Kotlin、Jetpack Compose、Coroutines、OkHttp 与 Android Keystore。包名为 `io.github.qwertyuiop1995.dsmnativeclient`，最低 API 29；Debug 使用 `.debug` 后缀。当前 compile/target API 37，JVM 输出 17，工具版本以[Gradle 配置](app/build.gradle.kts)、[插件](build.gradle.kts)、[Wrapper](gradle/wrapper/gradle-wrapper.properties)和[CI](../.github/workflows/android-build.yml)为准。

功能现状只在[五端矩阵](../docs/progress/PLATFORM_MATRIX.md)维护，限制与待办见[限制清单](../docs/progress/KNOWN_LIMITATIONS.md)。视觉与配色对齐 macOS 雾白／墨黑体系，交互规范见[Android UI 规范](../docs/design/ANDROID_UI_SPEC_ZH.md)。

## 源码结构与系统边界

当前源码保留工程配置、安全/网络/存储底座及对齐 macOS 配色的最小外壳，按垂直模块分阶段重建业务功能：

- `domain/`：核心连接、会话、能力与错误模型。
- `network/`：统一 DSM WebAPI 传输、TLS 证书指纹校验、QuickConnect 解析、局域网访问保护与错误码映射。
- `storage/`：Android Keystore 加密存储、多 NAS 配置与会话归属隔离、按账号隔离的缓存目录。
- `localization/`：核心错误本地化映射与双语字符串资源。
- `ui/theme/`：对齐 macOS `MacAppearancePalette` 的浅色（雾白）／深色（墨黑）主题与形状体系。

每个 NAS/账号保持独立会话、授权、页面与任务归属；DocumentsProvider、WorkManager 与系统后台资格等差异，以及未知结果不重放的规则，统一见[平台集成](../docs/development/PLATFORM_INTEGRATION.md)。

## 开发与验证

安装 [CI](../.github/workflows/android-build.yml) 使用的 Java 与 Android SDK；本机 `local.properties`、签名材料和真实配置不提交。在 `android` 目录运行：

```sh
./gradlew :app:compileDebugKotlin
./gradlew :app:testDebugUnitTest
./gradlew :app:assembleDebug :app:assembleDebugAndroidTest
```

Windows 使用 `gradlew.bat`。完整 JVM、Release/R8、仪器包与 lint 优先交托管 Runner；设备测试只使用专用模拟器/测试账号。Release 在未提供私有 keystore 时使用 debug 签名便于测试，不能据此称为正式发布。

仓库根目录的质量检查：

```sh
python3 tools/localization/check_localization.py
python3 tools/codex/check_documentation.py --strict-release
```

API 参数与恢复语义见[API 目录](../docs/api/README.md)，证据范围见[验证原则](../docs/quality/VERIFICATION_LEVELS_ZH.md)。系统权限、长期后台、真实 NAS、第三方编辑器和物理 TalkBack 需要单独验收。
