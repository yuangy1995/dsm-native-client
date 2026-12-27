<!-- doc-role: platform-guide -->
<!-- last-reviewed: 2026-12-06 -->

# Windows 原生客户端开发指南

本文档是全新 Windows 原生客户端（C# / .NET 10 / Avalonia UI + Semi.Avalonia）的架构设计、视觉配色复刻、交互规范、系统能力映射、API 对接与分阶段开发总指南。

- **业务语义与视觉基准**：只读参考 macOS 客户端源码（[apple/Apps/DsmMac](../../apple/Apps/DsmMac/README.md) 与 [MacAppearance.swift](../../apple/Apps/DsmMac/Sources/MacAppearance.swift)），完整复刻桌面端功能闭环、雾白／墨黑双主题体系与交互体验。
- **协议与接口基准**：严格遵循 [API 目录](../api/README.md) 与 [API 通用标准](../api/reference/common.md)，私有接口遵循 [内部 API 发现与证据](../api/discovery/README.md)。
- **平台边界与进度**：平台差异见 [平台集成](PLATFORM_INTEGRATION.md)，五端现状见 [五端功能表](../progress/PLATFORM_MATRIX.md)，待办与实机验收见 [当前限制](../progress/KNOWN_LIMITATIONS.md)。
- **明确不做范围**（与 [五端功能表](../progress/PLATFORM_MATRIX.md) 一致）：DSM 在线补丁（`smallupdate`）、设备照片自动备份、Chat 加密收发／多附件发送／实时通话、外接存储弹出与进程终止、Storage Analyzer 历史报告与报告计划。

---

## 1. 工程底座与垂直模块化架构

### 1.1 工具链与四层解耦原则

Windows 解决方案 [LanStash.slnx](../../windows/LanStash.slnx) 目标为 **Windows 10 19041 及以上（x64 / ARM64）**、**.NET 10** 与 **Avalonia UI + Semi.Avalonia**，启用 `Nullable=enable` 与 `TreatWarningsAsErrors=true`。

新实现禁止回到单一巨型 `AppViewModel`、单一巨型 `DsmRepository` 或跨项目 `<Compile Include/Remove>` 链接文件模式，全部代码严格按“四层职责边界 + 垂直功能分包”组织：

```text
windows/
├── src/
│   ├── LanStash.Domain/                # 纯 net10.0，零 Windows/WinUI 依赖
│   │   ├── Auth/                       # NasProfile, AuthSession, ConnectionRoute, CertificateReview, ICertificatePinStore
│   │   ├── Common/                     # AppError, MutationResult<T>, ApiCapability, WorkspaceOwner, AppLanguageSelection
│   │   ├── Storage/                    # AtomicTextFile, IProtectedRecoveryStore
│   │   └── Features/                   # 按业务垂直拆分领域模型与 Repository 接口
│   │       ├── Files/                  # 浏览/搜索/预览/上传下载/分享/权限/压缩/挂载/VFS/跨NAS/Office/CloudDrive
│   │       ├── Photos/                 # 个人与共享空间模型、相册、人物/主题、上传恢复、维护
│   │       ├── Chat/                   # 会话、消息、线程/投票/提醒/转发、实时事件枚举
│   │       ├── Downloads/              # 任务、创建选项、BT 搜索、RSS、设置
│   │       ├── Containers/             # 容器、映像、拉取状态、网络、项目只读
│   │       ├── VirtualMachines/        # 虚拟机、电源、基础设置、创建、网络、映像、控制台会话
│   │       └── NasAdmin/               # 健康/性能、存储/SMART/空间分析、日志、账号/网络/安全/计划任务/电源/套件
│   ├── LanStash.Infrastructure/        # net10.0-windows10.0.19041.0
│   │   ├── Transport/                  # DsmApiClient（HTTP/HTTPS、JSON/Form 编码、流式上传下载、大小上限、重定向拦截）
│   │   ├── Security/                   # WindowsCertificateTrustHandler、FileCertificatePinStore、Credential/DPAPI 存储
│   │   ├── Discovery/                  # DsmCapabilityDiscovery、QuickConnect 解析、局域网/外网/QC 并发探测与路由切换
│   │   ├── Recovery/                   # CrossNas/Photos/Office/Download/NasManagement 受保护恢复记录存储
│   │   └── Features/                   # 每个业务域独立 Repository（禁止合并为巨型单类）
│   ├── LanStash.Application/           # net10.0-windows10.0.19041.0
│   │   ├── Session/                    # AppSessionCoordinator（多 NAS 同时在线、会话代次租约、路由自动切换）
│   │   ├── Transfers/                  # 统一任务中心、并发限流、事务性下载落盘、断点与取消协调
│   │   ├── Clipboard/                  # 跨目录/跨 NAS 文件剪贴板与同名冲突解决
│   │   └── Features/                   # 每个业务域独立 ViewModel / StateHolder
│   └── LanStash.App/                   # Avalonia UI + Semi.Avalonia WinExe（x64 / ARM64）
│       ├── Theme/                      # MacAppearanceStore、雾白/墨黑/高对比度语义色板、Acrylic/Mica 材质、样式字典
│       ├── Localization/               # LocalizationService 与 Strings/{en-US,zh-CN}/Resources.resw
│       ├── Shell/                      # MainWindow、自定义标题栏、Sidebar、多 NAS 切换 Flyout、Toast 浮层、系统托盘
│       ├── Platform/                   # Cloud Files（cldapi）、Office 副本编辑监控、WebView2 控制台桥、录音/通知/剪贴板
│       └── Features/                   # 各模块 XAML 页面、对话框、独立悬浮预览窗
└── tests/
    └── LanStash.Tests/                 # xUnit：协议编解码、状态机、安全不变量、恢复机制与资源边界单测
```

---

## 2. 1:1 复刻 macOS 视觉与交互设计系统

完整对齐 [MacAppearance.swift](../../apple/Apps/DsmMac/Sources/MacAppearance.swift)、[LoginView.swift](../../apple/Apps/DsmMac/Sources/LoginView.swift) 与 [WorkspaceView.swift](../../apple/Apps/DsmMac/Sources/WorkspaceView.swift)。

### 2.1 外观模式与语义色板（雾白／墨黑／高对比度）

外观偏好仅保存在本机（不绑定 NAS 配置或账号），支持**跟随系统**、**雾白（浅色）**、**墨黑（深色）**三种模式，以及独立可调的**窗口透明度滑块**（雾白默认 `0.72`，墨黑默认 `0.60`，支持一键重置）。

| 语义键 | 雾白（浅色） | 墨黑（深色） | 高对比度调整 | 用途说明 |
| --- | --- | --- | --- | --- |
| `LanStashContentBrush` | `#F9FAFC` | `#1B2026` | 保持高对比实色 | 右侧圆角主内容区底色 |
| `LanStashGlassTintBrush` | `#E3EEFC` | `#1F2934` | 降透明为实色 | 窗口与侧边栏蓝灰玻璃基底着色 |
| `LanStashEdgeBrush` | `#C7FFFFFF`（白 78%） | `#1FFFFFFF`（白 12%） | 系统分割线色 | 右侧主内容卡片 `1px` 细描边 |
| `LanStashSeparatorBrush` | 系统分割线 @ 55% | 系统分割线 @ 55% | 系统分割线 @ 100% | 工具栏与区域分割线 |
| `LanStashSearchFieldBrush` | `#6BFFFFFF`（白 42%） | `#42000000`（黑 26%） | 增强边框对比 | 搜索框填充底色 |
| `LanStashCardBrush` | `#0E5C7A9E`（`#5C7A9E` @ 5.5%） | `#1A5C7A9E`（`#5C7A9E` @ 10%） | `#245C7A9E`（14%） | 分组卡片与摘要模块底色（不铺纯白块） |
| `LanStashPreviewCanvasBrush` | `#EBF0F7` | `#0F1318` | 保持纯色 | 图片、视频、PDF、Office 独立预览画布 |
| `LanStashSelectionBrush` | `#295C7A9E`（16%） | `#3D5C7A9E`（24%） | `#4D5C7A9E`（30%） | 侧边栏与常规列表选中底色 |
| `LanStashFileSelectionBrush` | Accent @ 28% | Accent @ 42% | Accent @ 50% | 文件网格／列表条目选中高亮 |
| `LanStashSelectionBorderBrush` | `#805C7A9E`（50%） | `#805C7A9E`（50%） | `#E65C7A9E`（90%） | 选中项 `1px` 描边 |
| `LanStashHoverBrush` | 前景色 @ 3.5% | 前景色 @ 5.5% | 提高透明度档位 | 鼠标悬停反馈 |
| `LanStashFolderIconBrush` | `#5C99F0` | `#5CA3FA` | 保持高辨识度 | 文件夹与目录图标主色 |
| `LanStashAccentBrush` | `#007AFF` | `#4DA3FF` | 跟随系统高对比强调 | 主按钮、开关、进度条、选中指示 |

### 2.2 桌面玻璃材质与透明度公式

- 窗口启用 Avalonia `TransparencyLevelHint="AcrylicBlur,Mica,None"`（Windows 10/11 均支持，不支持或系统开启“降低透明度”时自动回退不透明实色）。
- 仅调节背景遮罩层不透明度，**绝不降低文字与控件的不透明度**，遮罩浓度与 macOS `MacAppearanceStore.glassOverlayOpacity` 保持一致：
  - 系统开启“降低透明度”：`overlayOpacity = 1.0`
  - 正常模式：`overlayOpacity = 0.96 - transparency * 0.80`（`transparency ∈ [0.0, 1.0]`）
- 窗口标题栏设置 `ExtendsContentIntoTitleBar = true`，隐藏原生分割线并保留右侧系统最小化／最大化／关闭按钮，按钮背景透明并随雾白／墨黑同步前景色。

### 2.3 窗口骨架与空间度量（严格对齐 `MacAppearanceMetrics`）

| 区域 / 参数 | 精确值 | 说明 |
| --- | --- | --- |
| 窗口最小尺寸 | `980 × 640` DIP | 对应 macOS `RootView` 的最小窗口约束 |
| 顶部标题栏拖动区 | 高 `40px` | 登录页居中显示应用名；工作区与侧边栏材质无缝衔接 |
| 左侧边栏宽度 | 默认 `241px`，可拖拽 `210px ~ 280px` | 右侧 `4px` 透明拖拽条改变鼠标为左右箭头；支持按钮折叠隐藏 |
| 右侧主内容卡片 | 圆角 `16px`（`surfaceRadius`），`1px` `Edge` 描边 | 右边距与底边距均为 `12px`（`workspaceInset`） |
| 控件与输入框圆角 | `8px`（`controlRadius`） | 按钮、输入框、选中胶囊、弹出菜单统一圆角 |
| 文件右侧检查器（Inspector） | 宽 `210px` | 仅在窗口宽度 `>= 800px`（`inspectorMinimumWidth`）时展开 |
| 底部应用内 Toast | 距底 `24px` 居中悬浮 | 非阻断式操作结果提示，支持淡入上移过渡 |

### 2.4 主框架与侧边栏导航结构

完全复刻 `LoginView` 与 `WorkspaceView` / `SidebarView` 的双态布局：

1. **未连接／添加设备态（`LoginView`）**：
   - 左侧 `241px` 已保存设备列表（显示设备图标、名称、地址，支持选中、删除确认与新增按钮）。
   - 右侧 `16px` 圆角主内容卡片承载连接表单：显示名称、主机／QuickConnect ID、端口（折叠高级连接设置）、账号、密码、OTP 动态口令、记住密码选项及分步连接状态指示；遇到自签名证书或指纹变更时弹出独立证书核对对话框。
2. **工作区态（`WorkspaceView`）**：
   - **侧边栏顶部设备切换器**：`48 × 50` 圆角图标槽（内置微型 NAS 绿灯图示）+ 设备名称 + 绿色在线状态与连接路由标识（局域网直连／外网直连／QuickConnect）+ 右箭头。点击弹出设备切换 Flyout，展示全部已保存 NAS，支持一键切换（多 NAS 同时在线保活）、右键上移／下移排序与添加新 NAS。
   - **侧边栏导航分区**（对应 `WorkspaceSection`，可折叠分组持久化展开状态）：
     - **文件管理**（可折叠）：共享文件夹列表（`files(path)`）、回收站（`recycle(path)`）、收藏夹（`favorites`）、最近使用（`recent`）、远程与挂载位置（`remoteLocations`）、分享链接管理（`sharedLinks`）。
     - **照片管理**（可折叠，按 Photos 套件能力显隐）：时间轴、目录、相册、分享、人物／主题等子页（`photos(page)`）。
     - **消息**（`chat`）：Synology Chat 工作区。
     - **下载管理**（`downloadStation`）：Download Station 工作区。
     - **容器管理**（可折叠，`containerManager(pane)`）：容器、映像、网络、项目（只读）。
     - **虚拟机管理**（可折叠，`virtualMachineManager(pane)`）：虚拟机、网络、映像、保护、事件。
     - **NAS 管理**（`nasSettings`）：健康监控、存储、套件中心、账号／网络／安全／计划任务／电源等。
     - **底部固定区**：传输中心（`transfers`，带活跃任务徽章）、应用设置（`settings`）、退出登录（带确认弹窗）。
3. **桌面原生交互复刻**：
   - 完整支持右键上下文菜单、鼠标悬停操作按钮、双击打开／预览、空格键唤起独立悬浮预览窗、多选（`Ctrl`、`Shift`、空白框选）、外部资源管理器拖放上传。
   - 完整支持 `Ctrl+C` / `Ctrl+X` / `Ctrl+V` 同 NAS 与跨 NAS 复制移动；粘贴遇同名文件弹出三选一冲突对话框（取消／跳过／替换）。

---

## 3. macOS → Windows 系统能力等价映射

| macOS 能力 / 框架 | Windows 等价实现 | 关键行为约束 |
| --- | --- | --- |
| SwiftUI / AppKit | Avalonia UI + Semi.Avalonia | 纯原生 AXAML + C# + Semi Design 主题，禁止 Web 套壳 |
| `NSVisualEffectView` | `TransparencyLevelHint="AcrylicBlur,Mica,None"` + 语义着色遮罩 | 遵循系统“降低透明度”设置；不改变控件不透明度 |
| Keychain | Windows Credential Manager + DPAPI（`ProtectedData`） | 凭据、会话与密码按 `NasProfile` 身份隔离存储，严禁明文落盘 |
| `URLSession` + 自定义 TLS Delegate | `SocketsHttpHandler` + `RemoteCertificateValidationCallback` | 禁用自动重定向防凭据泄露；证书变更立即阻断并展示 SHA-256 指纹分组核对 |
| 局域网/外网/QC 自动路由切换 | `NetworkChange` 监听 + 并发探测协调器 | 切回同局域网时自动热升级直连；外网/QC 失败时按优先级平滑回退 |
| Quick Look / AVKit / PDFKit | 独立悬浮 `Window` + `MediaPlayerElement` / `Windows.Data.Pdf` / 进程外 Office 宿主 | 预览流复用原生受信任通道与重定向拦截，不向系统外部播放器暴露会话 Cookie |
| Office 副本编辑与监控 | 本机隔离临时目录 + `FileSystemWatcher` 去抖稳定检测 + 写前原件校验 | 副本禁止放入 Cloud Files 同步根；退出 App 停止自动回传并保留未保存副本；冲突停止覆盖 |
| Finder `NSFileProviderReplicatedExtension` | Windows Cloud Files API（`cldapi.dll`） | 首次使用须在设置中显式启用；逐映射分别授权编辑与删除；保留 v10 日志语义（见 [平台集成](PLATFORM_INTEGRATION.md#office文件入口与缓存)） |
| 菜单栏 `NSStatusItem` | 系统托盘图标（`Shell_NotifyIcon`） | 右键菜单提供打开主窗口、暂停/继续当前 NAS 云盘、云盘待处理计数与彻底退出 |
| `UNUserNotificationCenter` | `AppNotificationManager`（Windows Toast） | 传输完成／失败与 Chat 新消息通知，点击通知激活主窗口并定位对应 NAS 与会话 |
| 非持久 `WKWebView`（VMM 控制台） | 隔离目录 `WebView2` + 原生 HTTP/WSS 桥 | 固定指纹连接全程走原生资源与 WSS 桥，严禁向网页写入 Cookie；关闭后待进程退出删除临时目录（见 [平台集成](PLATFORM_INTEGRATION.md#虚拟机控制台)） |
| `AVFoundation` 录音／播放 | `MediaCapture` + `MediaPlayer` | 绝不自动开启麦克风；录音完成后支持试听再确认发送 |

---

## 4. 全模块功能复刻与 API 对齐清单

开发任意模块前，必须先核对对应 `docs/api/reference/` 文档与 macOS 源码逻辑，确保参数编码、错误处理、权限判断与回读校验一致。

| 模块 | macOS 参考源码 | API 权威文档 | 核心功能与关键不变量 |
| --- | --- | --- | --- |
| **认证、多 NAS 与路由** | `LoginViewModel.swift`、`LoginView.swift` | [authentication.md](../api/reference/authentication.md)、[common.md](../api/reference/common.md) | `SYNO.API.Auth` v3–7、OTP、QuickConnect 解析、局域网/外网/QC 并发探测与热切换、多 NAS 同时在线保活、自签名证书 SHA-256 指纹核对；凭据仅走 `Cookie` + `X-SYNO-TOKEN`，严禁拼入 URL |
| **文件核心与预览编辑** | `WorkspaceModel.swift`、`WorkspaceView.swift`、`FilePreviewView.swift`、`FileUploadViews.swift`、`FileAdvancedSearchView.swift` | [files.md](../api/reference/files.md) | 列表/网格视图、分组（无/类型/日期/大小）、排序、面包屑、名称/高级/正文搜索、收藏、最近、图片（含 HEIC/WebP）/视频/音频/PDF/文本预览与文本编辑（含 JSON 等格式化与保存回读校验）、多文件/目录上传与单项/ZIP 下载、统一任务中心进度与取消 |
| **文件进阶、跨 NAS、Office 与 Cloud Files** | `FileShare*`、`FilePermissionEditor.swift`、`ArchiveExtractionView.swift`、`FileISOMountView.swift`、`FileVFS*`、`FileStationSettingsView.swift`、`OfficeDocumentEditing.swift`、`DesktopCloudDrive*` | [files.md](../api/reference/files.md)、[PLATFORM_INTEGRATION.md](PLATFORM_INTEGRATION.md) | 同 NAS 复制移动/删除/回收站恢复、分享与文件收集、压缩/包内浏览/选择解压（防路径逃逸）、所有者与 ACL 权限（必传 `real_path` 与自我拒绝预检）、SMB/NFS/ISO/VFS 连接、File Station 设置/限速周表/分享外观/后台任务管理、跨 NAS 复制与分步确认删源、本机 Office 编辑回传、Windows Cloud Files 云盘 |
| **Synology Photos** | `SynologyPhotosView.swift`、`PhotoManagementPanel.swift`、`PhotoMetadataExtractor.swift`、`PhotoUploadRecoveryStore.swift` | [photos.md](../api/reference/photos.md) | 个人空间 `SYNO.Foto.*` 与共享空间 `SYNO.FotoTeam.*` 分离（未开启返回 `801`）；时间按 Unix 毫秒解析；时间轴/目录/相册/分享浏览、搜索、独立预览与视频/Live Photo 播放、多选/目录/相册分步上传与断点恢复、评分/描述/日期/标签/旋转/封面、普通/条件/冻结相册与成员、分享/临时分享/收集、人物/人脸/主题/相似组整理与撤销、原件移动复制与批量删除（`BackgroundTask.File.delete` v1）、幻灯片、JPEG/原件/ZIP 导出、预览生成与图库维护 |
| **Synology Chat** | `ChatWorkspaceModel.swift`、`ChatWorkspaceView.swift`、`ChatDetailsViews.swift`、`ChatNativeMedia.swift`、`ChatNotificationService.swift` | [chat.md](../api/reference/chat.md)、[endpoints/chat.md](../api/discovery/endpoints/chat.md) | 单聊/私人群聊、文字与单附件发送、搜索、编辑、线程、表情回应、投票、提醒/定时、公告、转发、删除/关闭、主动录音试听发送与音视频播放、EIO 4/3 实时通道（事件队列上限 8 项、250ms 合并回读、30s 校准 / 5s 降级轮询）、已读同步与桌面通知；无回执绝不凭相似正文认领或自动重发 |
| **Download Station** | `ServiceManagementModel.swift`、`ServiceManagementView.swift` | [download-station.md](../api/reference/download-station.md) | 任务列表/筛选/详情、链接与 `.torrent` 文件创建、暂停/继续、保存位置编辑（Task v2）、移除任务与清理未完成文件显式区分、BT 搜索、RSS 查看/更新/条目创建、下载设置 |
| **Container Manager** | `ServiceManagementModel.swift`、`ContainerImagePullModel.swift` | [containers.md](../api/reference/containers.md) | 容器列表/详情/日志/启停重启/删除、映像搜索/拉取/删除（兼容 `Registry v1` 与 `1202` 拉取终态）、网络管理（兼容单数键 `network`）、项目只读（兼容 `data: null`） |
| **Virtual Machine Manager** | `ServiceManagementModel.swift`、`ServiceManagementView.swift` | [virtual-machines.md](../api/reference/virtual-machines.md)、[PLATFORM_INTEGRATION.md](PLATFORM_INTEGRATION.md#虚拟机控制台) | 虚拟机清单、电源控制、删除、基础设置、创建向导、网络/映像管理、保护清单（兼容 `protect_ids=[]`）与事件只读、隔离 WebView2 + 原生桥控制台 |
| **NAS 监控、系统管理与套件中心** | `NasAdministrationModel.swift`、`NasAdministrationView.swift`、`PackageCenter*`、`PowerScheduleEntryEditor.swift` | [system-management.md](../api/reference/system-management.md)、[storage.md](../api/reference/storage.md) | 健康与实时性能曲线、存储池/卷/磁盘/SMART（使用原始 `device`）/外接存储只读、主动空间分析、系统与连接日志、账号/群组、服务/网络（网卡/DDNS）/安全/区域时间、计划任务、内存压缩、电源计划、关机/重启二次确认、套件中心（启停/安装/更新/SPK 上传/来源与全局互斥锁，`4501` 视为未配置默认卷） |
| **应用设置与托盘** | `MacAppearance.swift`、`DsmMacApp.swift` | [UI_GUIDELINES_ZH.md](../design/UI_GUIDELINES_ZH.md)、[语言契约](../../contracts/localization/README.md) | 外观模式（跟随系统/雾白/墨黑）与透明度调节、应用语言切换（跟随系统/English/简体中文）、Cloud Files 显式启用与映射管理、缓存清理、关闭窗口行为与系统托盘 |

---

## 5. 强制安全、可靠性与本地化底线

1. **会话与身份强隔离**：每个已连接 NAS 持有独立 `WorkspaceOwner` 与 `WorkspaceOwnerLease`；切换设备、重新登录或注销后，旧代次的网络回调、实时事件、任务进度与托盘操作不得污染新连接状态。
2. **显式写操作结果模型（`MutationResult<T>`）**：写接口不得返回简单布尔值。网络断开、超时或 5xx 必须落入 `SubmittedButUnverified`，锁定重复提交并仅允许只读复查，严禁自动重放危险写操作。
3. **受保护恢复记录**：CrossNas、PhotosUpload/PhotosManagement、OfficeEditing、DownloadActions 与 NasManagement 各自维护独立的受保护恢复记录；写入失败时禁止发起下一步操作，遇到损坏或无法识别的记录必须保留并拒绝重放，不得清空覆盖。
4. **无版本白名单**：严格依据 `SYNO.API.Info` 能力发现结果、参数语义与当前账号权限决定入口可见性与可用性，禁止按 DSM 或套件版本号硬编码禁用。
5. **零硬编码双语界面**：所有用户可见文案必须同时维护于 [en-US/Resources.resw](../../windows/src/LanStash.App/Strings/en-US/Resources.resw) 与 [zh-CN/Resources.resw](../../windows/src/LanStash.App/Strings/zh-CN/Resources.resw)，XAML 统一通过 `x:Uid` 绑定；严禁在界面文案中暴露 API 名称、错误码、SID、契约等技术术语。

---

## 6. 分阶段开发路线与完成定义（DoD）

按以下 8 个垂直阶段推进，每完成一阶段均可独立编译、运行聚焦单测、通过 CI 与门禁检查，并同步更新 [五端功能表](../progress/PLATFORM_MATRIX.md)：

| 阶段 | 目标范围 | 关键交付与聚焦验证 |
| --- | --- | --- |
| **阶段 0（已完成）** | 清理旧 UI、旧业务代码、旧测试与冗余 CI，恢复最小 WinUI 3 空壳骨架 | 解决方案四层骨架、双语资源框架、基础冒烟单测、精简 CI 与文档一致 |
| **阶段 1：核心底座、主题与主框架** | `DsmApiClient` 通用传输与能力发现、TLS 指纹钉扎与核对、QuickConnect/局域网/外网并发路由与自动切换、Credential/DPAPI 存储、认证与 OTP、多 NAS 同时在线保活、雾白／墨黑双主题与透明度系统、自定义标题栏、`LoginView`、`WorkspaceView`、侧边栏与应用设置（外观/语言） | 能力发现回退、请求编码、错误码映射、证书变更阻断、多账号租约隔离、透明度公式单测；x64/ARM64 构建与双语/浅深色外观验收 |
| **阶段 2：文件中心核心与预览编辑** | File Station 列表/网格/分组/排序、面包屑、名称/高级/正文搜索、收藏与最近、独立悬浮预览窗（图片/视频/音频/PDF/文本）、文本编辑与回读校验、上传下载与统一任务中心、Toast 通知与 `Ctrl+C/X/V` 剪贴板冲突弹窗 | 列表/搜索/回读校验/事务性下载落盘/并发限流与取消单测；五态与大字号/高 DPI 布局验证 |
| **阶段 3：文件进阶、跨 NAS、Office 与 Cloud Files** | 同 NAS 复制移动/删除/回收站、分享/文件收集、压缩/包内浏览/选择解压、所有者与 ACL 权限（`real_path` 与自我拒绝预检）、SMB/NFS/ISO/VFS 远程位置、File Station 设置/限速周表/分享外观/后台任务、跨 NAS 复制与分步删源、本机 Office 副本编辑监控与回传、Windows Cloud Files（`cldapi`）与系统托盘 | 路径逃逸防护、自我拒绝预检、跨 NAS 分步删源恢复、Office 冲突保护、Cloud Files 双授权与 v10 日志单测 |
| **阶段 4：Synology Photos 全功能闭环** | 个人/共享空间切换、时间轴/目录/相册/分享浏览、搜索、独立预览与视频/Live Photo 播放、多选/目录/相册分步上传与恢复、元数据编辑/旋转、普通/条件/冻结相册与成员、分享/临时分享/收集、人物/人脸/主题/相似组整理与撤销、移动复制/批量删除、幻灯片、导出、预览生成与图库维护 | 个人/共享空间隔离、`801` 降级、Unix 毫秒解析、上传入册分步恢复、删除回读单测 |
| **阶段 5：Synology Chat 全功能闭环** | 单聊/私人群聊、文字与单附件收发、消息搜索/编辑/线程/表情回应、投票/提醒/定时/公告/转发/删除关闭、主动录音试听发送与音视频播放、EIO 4/3 实时通道、已读同步与桌面 Toast 跳转 | 无回执防重发、实时通道退避与 250ms 合并回读、切账号停止实时通道单测 |
| **阶段 6：Download Station 与 Container Manager** | 下载任务列表/筛选/详情、链接与 `.torrent` 创建、Task v2 位置编辑、移出任务与清理未完成文件区分、BT 搜索、RSS 与设置；容器启停重启/删除/日志、映像搜索/拉取/删除、网络管理、项目只读 | Task v2 参数校验、下载移除区分、容器 `Registry v1` / `1202` 拉取终态 / `data: null` 兼容单测 |
| **阶段 7：NAS 监控、系统管理与套件中心** | 概览与实时性能、存储池/卷/磁盘/SMART/外接存储、主动空间分析、日志、账号/群组、服务/网络/DDNS/安全/时间、计划任务、内存压缩、电源计划、关机/重启二次确认、套件中心启停/安装/更新/SPK/来源 | 仅写已读字段校验、套件全局互斥与 `4501` 兼容、关机重启二次确认与恢复记录单测 |
| **阶段 8：VMM、隔离控制台与发布打包恢复** | VMM 清单/电源/删除/基础设置/创建/网络/映像/保护与事件只读、隔离 WebView2 + 原生桥控制台；恢复 CI 便携包打包校验与全模块回归收尾 | VMM 桥接 CSP/大小上限/零 Cookie 隔离单测；`package.ps1` 便携包构建与真机待验清单更新 |

### 每阶段完成定义（DoD）

1. **编译与单测**：在 `windows` 目录通过 `dotnet restore LanStash.slnx`、`dotnet test tests/LanStash.Tests/LanStash.Tests.csproj --configuration Release --no-restore` 以及 `win-x64` / `win-arm64` 双架构 `dotnet build`。
2. **仓库门禁**：在仓库根目录通过 `python tools/localization/check_localization.py` 与 `python tools/codex/check_documentation.py --strict-release`。
3. **五态与无障碍**：核对中英文双语、雾白／墨黑／高对比度、高 DPI 与缩放下的**加载、空内容、筛选空、错误、正常内容**五种状态，以及键盘导航与焦点可达性。
4. **文档同步**：仅在代码与测试完成后更新 [五端功能表](../progress/PLATFORM_MATRIX.md)；需真机、物理 ARM64、WebView2、Office、Cloud Files 或真实 NAS 验证的项统一记入 [当前限制](../progress/KNOWN_LIMITATIONS.md)。
