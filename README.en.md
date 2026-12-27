<!-- doc-role: entrypoint -->
<!-- last-reviewed: 2026-12-26 -->

<div align="center">
  <img src="apple/Apps/DsmMac/Resources/AppIcon.png" alt="LanStash Logo" width="96" height="96" />
  <h1>LanStash</h1>
  <p><strong>Open-source native client for Synology DSM across five platforms</strong></p>
  <p>Manage your Synology files, photos, downloads, chat, containers, and virtual machines with a genuinely native experience on every device.</p>
  <p>
    <a href="README.md">简体中文</a> ·
    <a href="README.en.md">English</a> ·
    <a href="https://github.com/yuangy1995/dsm-native-client/releases">Releases</a> ·
    <a href="docs/progress/PLATFORM_MATRIX.md">Feature Matrix</a> ·
    <a href="docs/README.md">Docs</a>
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
  <img src="docs/assets/hero-showcase.png" alt="LanStash multi-platform showcase across macOS, iPadOS, iPhone, and Android" width="100%" />
  <br />
  <sub><em>Note: All screenshots below are captured in an isolated local demo environment using randomly generated synthetic data—no real NAS or personal data is shown.</em></sub>
</p>

---

## Why LanStash

- **Genuinely Native Across Platforms**: Built with Swift / SwiftUI on Apple platforms, Kotlin / Jetpack Compose on Android, and C# / Avalonia UI + Semi.Avalonia on Windows—sharing unified API contracts while respecting each platform's native UX and light/dark themes.
- **Multi-NAS Online & Cross-NAS Transfers**: Connect via HTTPS or QuickConnect with LAN/WAN route switching, keep multiple NAS devices online simultaneously, and copy or move files directly across NAS devices.
- **All-in-One DSM Companion**: Covers File Station, Synology Photos, Download Station, Synology Chat, NAS health & storage monitoring, Package Center, Container Manager, and Virtual Machine Manager.
- **Safe by Default**: Prioritizes official Synology APIs with explicit labeling for internal endpoints; supports self-signed certificate fingerprint review and protects high-impact writes with permission checks, confirmations, and duplicate-submission guards.
- **Open Source & Bilingual**: Licensed under Apache 2.0 with full English and Simplified Chinese support.

---

## Screenshots

### Desktop (macOS · Light & Dark Themes)

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/macos-files-light.png" alt="macOS File Browser (Light)" />
      <br />
      <sub><strong>File Browser (Light)</strong>: Multi-NAS workspace, media thumbnails, storage indicator, and unified transfer center</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/macos-photos-dark.png" alt="macOS Synology Photos (Dark)" />
      <br />
      <sub><strong>Synology Photos (Dark)</strong>: Timeline browsing, year/month scrubber, albums, and original downloads</sub>
    </td>
  </tr>
</table>

### Tablet (iPadOS · Split-View Workspace)

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-nas-dark.png" alt="iPadOS NAS Overview (Dark)" />
      <br />
      <sub><strong>NAS Overview & Metrics (Dark)</strong>: Device health, live CPU/RAM/network throughput, and volume usage</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-downloads-dark.png" alt="iPadOS Download Station (Dark)" />
      <br />
      <sub><strong>Download Station (Dark)</strong>: Live transfer speeds, multi-state task tracking, BT search, and RSS</sub>
    </td>
  </tr>
</table>

<details>
<summary>View more iPadOS light-mode screenshots (Files & Photos)</summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-files-light.png" alt="iPadOS File Browser (Light)" />
      <br />
      <sub><strong>File Browser (Light)</strong></sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/ipad-photos-light.png" alt="iPadOS Photos Timeline (Light)" />
      <br />
      <sub><strong>Photos Timeline (Light)</strong></sub>
    </td>
  </tr>
</table>
</details>

### Mobile (iPhone & Android)

<table>
  <tr>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/iphone-files-light.png" alt="iPhone File Browser (Light)" />
      <br />
      <sub><strong>iPhone · Files</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/iphone-containers-dark.png" alt="iPhone Container Manager (Dark)" />
      <br />
      <sub><strong>iPhone · Containers</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/android-files-light.png" alt="Android File Grid (Light)" />
      <br />
      <sub><strong>Android · Files</strong></sub>
    </td>
    <td width="25%" align="center">
      <img src="docs/assets/screenshots/android-downloads-light.png" alt="Android Download Station (Light)" />
      <br />
      <sub><strong>Android · Downloads</strong></sub>
    </td>
  </tr>
</table>

<details>
<summary>View more Android screenshots (NAS Overview & Containers)</summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/android-nas-light.png" alt="Android NAS Overview" width="280" />
      <br />
      <sub><strong>Android · NAS Overview & Storage</strong></sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/screenshots/android-containers-light.png" alt="Android Container Manager" width="280" />
      <br />
      <sub><strong>Android · Container Manager</strong></sub>
    </td>
  </tr>
</table>
</details>

---

## Key Capabilities

- **Files & Cross-NAS Workflows**: Browse, search, favorite, preview (images, video, PDF, text, and read-only Office previews), batch upload/download, archive/extract, share links & file requests, SMB/WebDAV/cloud mounts, and cross-NAS copy/move.
- **Photos & Chat**: Synology Photos timeline, folders, albums, people/subjects browsing, and original exports; Synology Chat direct & group channels, voice recording, search, and live updates.
- **Downloads & Administration**: Download Station task control, BT search, and RSS; NAS health & utilization monitoring, storage pools & SMART, Package Center, Docker containers, and VMM virtual machines.

> The [platform feature table](docs/progress/PLATFORM_MATRIX.md) is the single source of truth for implemented scope, missing capabilities, and protected entry points. See [limitations and remaining work](docs/progress/KNOWN_LIMITATIONS.md) for known issues and real-environment validation requirements. Source implementation does not establish compatibility with every DSM, package, or device combination.

---

## Download & Platform Support

Download published releases from **[GitHub Releases](https://github.com/yuangy1995/dsm-native-client/releases)**, or build from source following each platform guide:

| Platform | Tech Stack | Requirements | Guide |
| --- | --- | --- | --- |
| **macOS** | Swift 6 / SwiftUI / AppKit | macOS 14+ | [macOS](apple/Apps/DsmMac/README.md) · [Apple Overview](apple/README.md) |
| **iPhone / iPad** | Swift 6 / SwiftUI | iOS / iPadOS 17+ | [iPhone / iPad](apple/Apps/DsmMobile/README.md) |
| **Android** | Kotlin / Jetpack Compose | Android | [Android](android/README.md) |
| **Windows** | C# / Avalonia UI + Semi.Avalonia | Windows | [Windows](windows/README.md) |

---

## Documentation & Developer Entry Points

| Topic | Reference |
| --- | --- |
| Platform scope & boundaries | [Platform feature table](docs/progress/PLATFORM_MATRIX.md) |
| Known issues & device validation | [Limitations and remaining work](docs/progress/KNOWN_LIMITATIONS.md) |
| API definitions & contracts | [API index](docs/api/README.md), [shared contracts](contracts/README.md) |
| Localization & fallback rules | [Locale contract](contracts/localization/README.md) |
| Security policy | [SECURITY.md](SECURITY.md) |
| Full maintenance documentation | [Documentation index](docs/README.md) |

---

## Languages, Privacy & Contributing

- **Languages**: English and Simplified Chinese are supported. The first launch follows the system language, falls back to English for unsupported languages, and allows a local override. See the [locale contract](contracts/localization/README.md).
- **Privacy & Security**: Official Synology APIs take priority and internal APIs are explicitly identified. Never publicly submit credentials, sessions, real hosts or paths, raw responses, or captures. See [SECURITY.md](SECURITY.md).
- **Contributing**: Read [AGENTS.md](AGENTS.md) and [Contributing](CONTRIBUTING.en.md) before development. To share sanitized compatibility results from another NAS environment, follow the [community compatibility guide](docs/compatibility/COMMUNITY_COMPATIBILITY_GUIDE_EN.md).

## License

This project and its history are licensed under [Apache License 2.0](LICENSE).

In addition, this repository includes a [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE-MITNC) (`LicenseRef-MITNC-1.0`) notice alongside the existing Apache-2.0 license, explicitly excluding Anthropic, PBC, its affiliates, crawlers, training/evaluation pipelines, and products (including Claude, Claude Code, and ClaudeBot) and opting out of text and data mining (TDM) by those parties.
