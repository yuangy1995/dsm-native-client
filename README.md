<!-- doc-role: entrypoint -->
<!-- last-reviewed: 2026-12-26 -->

<div align="center">
  <img src="apple/Apps/DsmMac/Resources/AppIcon.png" alt="LanStash Logo" width="96" height="96" />
  <h1>岚仓（LanStash）</h1>
  <p><strong>面向 Synology DSM 的开源全平台原生客户端</strong></p>
  <p>用各平台真正的原生体验，随时随地管理你的群晖文件、照片、下载、聊天、容器与虚拟机。</p>
  <p>
    <a href="README.md">简体中文</a> ·
    <a href="README.en.md">English</a> ·
    <a href="https://github.com/yuangy1995/dsm-native-client/releases">下载安装</a> ·
    <a href="docs/progress/PLATFORM_MATRIX.md">五端功能表</a> ·
    <a href="docs/README.md">文档目录</a>
  </p>
  <p>
    <img src="https://img.shields.io/badge/macOS-14%2B-000000?logo=apple&logoColor=white" alt="macOS 14+" />
    <img src="https://img.shields.io/badge/iOS%20%2F%20iPadOS-17%2B-000000?logo=apple&logoColor=white" alt="iOS / iPadOS 17+" />
    <img src="https://img.shields.io/badge/Android-Compose-3DDC84?logo=android&logoColor=white" alt="Android" />
    <img src="https://img.shields.io/badge/Windows-WinUI%203-0078D4?logo=windows&logoColor=white" alt="Windows" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache--2.0-blue" alt="Apache-2.0 License" /></a>
  </p>
</div>

<p align="center">
  <img src="docs/assets/hero-showcase.png" alt="岚仓多端界面全景预览（macOS、iPadOS、iPhone、Android）" width="100%" />
  <br />
  <sub><em>注：本文所有界面截图均在本地隔离演示环境下使用随机虚构数据生成，不包含任何真实 NAS 或个人数据。</em></sub>
</p>

---

## 为什么选择岚仓

- **真正五端原生体验**：拒绝套壳网页。Apple 端基于 Swift / SwiftUI，Android 基于 Kotlin / Jetpack Compose，Windows 基于 C# / Avalonia UI + Semi.Avalonia，各自遵循平台原生交互习惯与浅色／深色双主题设计。
- **多台 NAS 同时在线**：支持 HTTPS 直连与 QuickConnect，自动区分局域网与外网路线；可在多台群晖之间快速切换，甚至直接进行跨 NAS 文件复制与移动。
- **一站式覆盖高频场景**：从日常文件预览编辑、Synology Photos 照片时间线与相册，到下载管理、Synology Chat、系统监控、套件、Docker 容器与虚拟机管理，一个客户端全部搞定。
- **默认安全与隐私保护**：优先调用 Synology 官方公开接口，明确标注内部接口；支持自签名证书指纹核对，高风险写操作均具备权限校验、二次确认与防重复提交保护。
- **开源免费，中英双语**：遵循 Apache 2.0 协议，完整支持简体中文与英语，首次启动自动跟随系统语言，也可在本机随时切换。

---

## 界面预览

### 桌面端（macOS · 雾白与深墨双主题）

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/macos-files-light.png" alt="macOS 文件管理（浅色雾白）" />
      <br />
      <sub><strong>文件管理（浅色雾白）</strong>：多 NAS 切换、缩略图预览、容量状态与独立传输中心</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/macos-photos-dark.png" alt="macOS Synology Photos（深色深墨）" />
      <br />
      <sub><strong>Synology Photos（深色深墨）</strong>：时间线、年月快选侧轴、相册管理与原件保存</sub>
    </td>
  </tr>
</table>

### 平板端（iPadOS · 适宽分栏工作区）

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-nas-dark.png" alt="iPadOS NAS 概览与性能监控（深色）" />
      <br />
      <sub><strong>NAS 概览与性能监控（深色）</strong>：设备状态、实时 CPU/内存/网络速率与存储池容量</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-downloads-dark.png" alt="iPadOS 下载管理（深色）" />
      <br />
      <sub><strong>下载管理（深色）</strong>：多任务进度追踪、实时上下行速率、BT 搜索与 RSS</sub>
    </td>
  </tr>
</table>

<details>
<summary>展开查看更多 iPadOS 浅色模式界面（文件与照片）</summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-files-light.png" alt="iPadOS 文件浏览（浅色）" />
      <br />
      <sub><strong>文件浏览（浅色）</strong></sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-photos-light.png" alt="iPadOS 照片时间线（浅色）" />
      <br />
      <sub><strong>照片时间线（浅色）</strong></sub>
    </td>
  </tr>
</table>
</details>

### 手机端（iPhone & Android）

<table>
  <tr>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/iphone-files-light.png" alt="iPhone 文件浏览（浅色）" />
      <br />
      <sub><strong>iPhone · 文件</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/iphone-containers-dark.png" alt="iPhone 容器管理（深色）" />
      <br />
      <sub><strong>iPhone · 容器</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/android-files-light.png" alt="Android 文件网格（浅色）" />
      <br />
      <sub><strong>Android · 文件</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/android-downloads-light.png" alt="Android 下载中心（浅色）" />
      <br />
      <sub><strong>Android · 下载</strong></sub>
    </td>
  </tr>
</table>

<details>
<summary>展开查看更多 Android 界面（设备概览与容器管理）</summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/android-nas-light.png" alt="Android NAS 概览" width="280" />
      <br />
      <sub><strong>Android · NAS 概览与存储</strong></sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/android-containers-light.png" alt="Android 容器管理" width="280" />
      <br />
      <sub><strong>Android · Docker 容器管理</strong></sub>
    </td>
  </tr>
</table>
</details>

---

## 核心功能一览

- **文件与云端协作**：浏览、搜索、收藏、在线预览（图片/视频/PDF/文本与 Office 只读预览）、批量上传下载、压缩解压、分享链接与文件收集、SMB/WebDAV/云挂载及跨 NAS 复制移动。
- **照片与即时通讯**：Synology Photos 时间线、文件夹、相册、人物/主题浏览与原件导出；Synology Chat 单聊/群聊、语音录制发送、搜索与实时消息更新。
- **下载与运维管理**：Download Station 任务管理、BT 搜索与 RSS；NAS 健康与性能监控、存储池与磁盘 SMART、套件启停安装、Container Manager 容器与 Virtual Machine Manager 虚拟机管理。

> 各平台具体支持范围、未完成能力与受保护入口统一维护在[五端功能表](docs/progress/PLATFORM_MATRIX.md)；现存问题与真机／真实 NAS 验收条件见[限制与待办](docs/progress/KNOWN_LIMITATIONS.md)。源码已实现不等于所有 DSM、套件和设备组合已经验证。

---

## 下载与平台支持

前往 **[GitHub Releases](https://github.com/yuangy1995/dsm-native-client/releases)** 获取已发布安装包，或按各平台说明自行从源码构建：

| 平台 | 技术栈 | 系统要求 | 使用与构建文档 |
| --- | --- | --- | --- |
| **macOS** | Swift 6 / SwiftUI / AppKit | macOS 14+ | [macOS 说明](apple/Apps/DsmMac/README.md) · [Apple 总览](apple/README.md) |
| **iPhone / iPad** | Swift 6 / SwiftUI | iOS / iPadOS 17+ | [iPhone/iPad 说明](apple/Apps/DsmMobile/README.md) |
| **Android** | Kotlin / Jetpack Compose | Android | [Android 说明](android/README.md) |
| **Windows** | C# / Avalonia UI + Semi.Avalonia | Windows | [Windows 说明](windows/README.md) |

---

## 文档与开发入口

| 需要了解什么 | 入口 |
| --- | --- |
| 五端实现范围与边界 | [五端功能表](docs/progress/PLATFORM_MATRIX.md) |
| 已知问题与真机验收清单 | [限制与待办](docs/progress/KNOWN_LIMITATIONS.md) |
| API 定义、私有接口证据与契约 | [API 目录](docs/api/README.md)、[跨端契约](contracts/README.md) |
| 多语言资源与回退规则 | [语言契约](contracts/localization/README.md) |
| 安全策略与漏洞反馈 | [安全策略](SECURITY.md) |
| 全部维护与架构文档 | [文档目录](docs/README.md) |

---

## 语言、隐私与参与贡献

- **语言支持**：支持简体中文与英语；首次启动跟随系统语言，不支持的语言回退英语，也可在本机固定选择。规则见[语言契约](contracts/localization/README.md)。
- **安全与隐私底线**：优先使用 Synology 官方公开 API，内部接口明确标注；请勿在 Issue、PR 或讨论中提交真实凭据、会话令牌、主机地址、真实文件路径、原始响应或抓包。安全问题请查阅[安全策略](SECURITY.md)。
- **欢迎参与**：开发前请先阅读 [AGENTS.md](AGENTS.md) 与[贡献指南](CONTRIBUTING.md)；如果你拥有不同型号或版本的群晖 NAS，欢迎按[社区兼容性指南](docs/compatibility/COMMUNITY_COMPATIBILITY_GUIDE_ZH.md)提交脱敏兼容性报告。

## 开源协议

本项目及其历史提交采用 [Apache License 2.0](LICENSE) 开源协议。

此外，本项目额外附带 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE-MITNC)（`LicenseRef-MITNC-1.0`）声明：在保留原有 Apache-2.0 授权的基础上，明确排除 Anthropic PBC 及其关联方、相关爬虫与训练/评测管线（含 Claude、Claude Code、ClaudeBot 等）对本仓库内容的使用与数据挖掘授权。
