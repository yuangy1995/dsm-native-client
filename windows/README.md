<!-- doc-role: platform-readme -->
<!-- last-reviewed: 2026-12-06 -->

# Windows 原生客户端

C# / Avalonia UI + Semi.Avalonia 客户端，目标为 Windows 10 19041 及以上、x64/ARM64，使用 .NET 10。具体版本以[工程](src/LanStash.App/LanStash.App.csproj)和[Windows 工作流](../.github/workflows/windows-build.yml)为准。

功能现状只在[五端矩阵](../docs/progress/PLATFORM_MATRIX.md)维护，限制与待办见[限制清单](../docs/progress/KNOWN_LIMITATIONS.md)，架构、配色复刻与模块化规范见[Windows 开发指南](../docs/development/WINDOWS_DEVELOPMENT_GUIDE_ZH.md)，系统边界见[平台集成](../docs/development/PLATFORM_INTEGRATION.md)。

## 源码结构

按四层解耦与业务垂直模块组织，视觉配色对齐 macOS 雾白／墨黑双主题体系：

- [Domain](src/LanStash.Domain)：统一错误分类、显式 `MutationResult`、能力协商、`WorkspaceOwner` 会话租约、认证与证书模型，以及 Files / Photos / Chat / Downloads / Containers / NasAdmin / VirtualMachines 领域模型与接口。
- [Infrastructure](src/LanStash.Infrastructure)：`DsmApiClient` 统一传输、TLS 证书指纹核对与钉扎、原生 DPAPI 加密存储、QuickConnect 解析、Chat Engine.IO 实时通道与各垂直业务仓储。
- [Application](src/LanStash.Application)：多 NAS 会话协调器、外观偏好与透明度公式、统一传输中心、跨目录/跨 NAS 剪贴板、文件浏览与 Office/Cloud Files 协调器。
- [App](src/LanStash.App)：Avalonia UI + Semi.Avalonia 原生外壳（40px 自定义标题栏、241px 可拖拽侧边栏、16px 圆角主内容卡片、雾白／墨黑双主题）、独立悬浮预览窗、全部业务工作区与 `en-US`／`zh-CN` 双语资源。
- [Tests](tests/LanStash.Tests)：xUnit 核心安全、协议编解码与边界条件单元测试。

## 开发与验证

命令从 `windows` 目录执行：

```powershell
dotnet restore LanStash.slnx
dotnet test tests/LanStash.Tests/LanStash.Tests.csproj --configuration Release --no-restore
dotnet build src/LanStash.App/LanStash.App.csproj --configuration Release --runtime win-x64 -p:Platform=x64 --no-restore
dotnet build src/LanStash.App/LanStash.App.csproj --configuration Release --runtime win-arm64 -p:Platform=ARM64 --no-restore
```

本地生成便携包可执行 `./package.ps1`（支持 `LANSTASH_NON_INTERACTIVE=1` 非交互模式）。接口规范查[API 目录](../docs/api/README.md)，仓库检查与证据边界见[验证原则](../docs/quality/VERIFICATION_LEVELS_ZH.md)。
