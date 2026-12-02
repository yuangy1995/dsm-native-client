<!-- doc-role: platform-guide -->
<!-- last-reviewed: 2026-12-02 -->

# Android 原生客户端开发指南

本文档是全新 Android 客户端的架构、视觉配色、移动端交互优化、API 对接与分阶段开发总指南。视觉气质与配色对齐 macOS 客户端（[MacAppearance.swift](../../apple/Apps/DsmMac/Sources/MacAppearance.swift)），业务语义与接口调用严格遵循 [API 实现参考](../api/README.md)，细粒度功能对齐、取舍与进度追踪见[跨端功能基准](../progress/FEATURE_BASELINE_ZH.md)，五端精简状态见[五端功能表](../progress/PLATFORM_MATRIX.md)。

---

## 1. 工程底座与垂直模块化架构

### 1.1 已有底座（直接复用）

Android 工程保留 Gradle 配置、包名（`io.github.qwertyuiop1995.dsmnativeclient`，`minSdk = 29`，`compileSdk / targetSdk = 37`）、签名配置、CI 工作流与以下核心基础层：

- `domain/CoreModels.kt`：核心连接（`NasProfile`）、会话（`DsmSession`）、能力（`ApiCapability`）、证书核对（`DsmCertificateReview`）与错误模型（`DsmFailure` / `DsmErrorKind`）。
- `network/`：统一 DSM WebAPI 传输（`DsmApiClient`）、自签名证书指纹钉扎与核对（`DsmCertificateTrust`）、QuickConnect 解析（`DsmQuickConnectResolver`）、连接候选回退（`DsmConnectionResolver`）、局域网访问保护（`LocalNetworkAccess`）、请求编码（`DsmRequestEncoding`）、流式上传（`InputStreamRequestBody` / `OneShotRequestBody`）与错误码映射（`DsmErrorMapping`）。
- `storage/`：Android Keystore 加密存储（`AppEncryptedPreferences`、`SecureProfileStore`）、多 NAS 与会话代次隔离（`WorkspaceIdentity` / `WorkspaceOwner` / `WorkspaceOwnerLease`）以及按身份隔离的缓存目录（`WorkspaceCacheDirectories`）。
- `localization/`：核心错误双语映射（`ErrorLocalization`）与精简双语资源（`values/strings.xml`、`values-zh-rCN/strings.xml`）。
- `ui/theme/Theme.kt`：与 macOS 同源的雾白／墨黑语义色板与 Material 3 主题。

### 1.2 新架构：按业务垂直分包，彻底解耦

禁止回到单一巨型 `AppViewModel` 与单一巨型 `DsmRepository` 的耦合结构。全部新代码按“轻量共享内核 + 独立垂直功能模块”组织：

```text
io.github.qwertyuiop1995.dsmnativeclient/
├── core/
│   ├── designsystem/   # 通用主题扩展、五态视图（加载/空/筛选空/错误/内容）、底部操作面板、确认框、顶部栏
│   ├── session/        # 当前活动 NAS 会话管理器、多连接隔离容器、能力与权限快照
│   └── tasks/          # 统一任务中心状态、前台传输服务与 WorkManager 调度入口
├── domain/             # 跨模块最小共享领域模型
├── network/            # 统一传输与安全原语
├── storage/            # 加密存储与缓存隔离
├── localization/       # 错误与公共文案本地化
└── feature/
    ├── auth/           # 多 NAS 登录、OTP、证书指纹核对、QuickConnect 连接过程、设备管理
    ├── shell/          # 手机底栏 / 平板侧栏自适应外壳、NAS 切换器、全局搜索入口
    ├── files/          # File Station：浏览、搜索、预览与文本编辑、上传下载、分享/压缩/权限/挂载/VFS/跨 NAS
    ├── photos/         # Synology Photos：时间轴、目录、相册、分享、预览与视频播放、上传、人物/主题/维护
    ├── chat/           # Synology Chat：会话、消息收发、附件/录音、线程/投票/提醒、前台实时通道
    ├── downloads/      # Download Station：任务、链接/种子创建、BT 搜索、RSS、设置
    ├── nas/            # NAS 健康监控、存储/SMART、日志、账号/群组、网络/安全/服务、计划任务、套件中心、电源
    ├── containers/     # Container Manager：容器、映像、网络、项目只读
    ├── vms/            # Virtual Machine Manager：虚拟机清单、电源/基础设置/创建、网络/映像、受限控制台
    └── settings/       # 本机外观（系统/雾白/墨黑）、应用语言、缓存与传输设置、系统权限状态
```

每个 `feature/<name>/` 内部保持清晰四层：`data/`（仅本模块 API 编解码与 Repository）、`model/`（本模块领域模型与 `MutationResult` 状态）、`ui/`（Compose 页面与组件）、`viewmodel/`（独立 StateHolder / ViewModel），并配套独立单元测试与 Compose UI 测试。

---

## 2. 视觉设计系统（对齐 macOS 配色与层次）

### 2.1 色彩映射（`MacAppearancePalette` → `LanStashPalette`）

视觉核心是克制的**雾白（浅色）／墨黑（深色）蓝灰层次**，不引入高饱和花哨主色。外观偏好仅保存在本机，支持**跟随系统**、**雾白**、**墨黑**三种模式：

| 语义角色 | 雾白（浅色） | 墨黑（深色） | 用途说明 |
| --- | --- | --- | --- |
| `content` | `#F9FAFC` | `#1B2026` | 页面主背景底色 |
| `surface` | `#FFFFFF` | `#212832` | 顶部栏、底部栏、对话框与高优先级浮层 |
| `glassTint` | `#E3EEFC` | `#1F2934` | 侧栏、导航底色、NAS 切换胶囊与轻蓝灰层次表面 |
| `card` | `#5C7A9E` @ 6% | `#5C7A9E` @ 10% | 列表分组卡片与摘要模块底色（不强行铺纯白块） |
| `separator` | `#DCE2EC` | `#2E3744` | 列表分割线与模块边界线 |
| `previewCanvas` | `#EBF0F7` | `#0F1318` | 图片、视频、PDF 全屏预览画布 |
| `selection` | `#5C7A9E` @ 16% | `#5C7A9E` @ 24% | 多选与当前导航项选中底色 |
| `selectionBorder` | `#5C7A9E` @ 50% | `#5C7A9E` @ 50% | 选中态细描边 |
| `folderIcon` | `#5C99F0` | `#5CA3FA` | 文件夹与目录类图标主色 |
| `accent` | `#007AFF` | `#4DA3FF` | 主按钮、开关、进度条、激活指示与链接色 |

### 2.2 形状、间距与排版

- **圆角体系**：常规卡片与内容容器 `16 dp`，大卡片 `20 dp`，输入框与按钮 `10 dp`，底部操作面板（ModalBottomSheet）`24 dp`，品牌图标 `18 dp`。
- **边距与触控**：手机主内容左右边距 `20 dp`（窄屏 `16 dp`），模块间距 `16 dp`，所有可点击控件有效热区不低于 `48 × 48 dp`。
- **桌面材质的移动端降级**：macOS 的窗口全屏毛玻璃与透明度滑块在 Android 上不强行模拟跨窗口实时模糊（省电且避免中低端设备掉帧），改用 `content` / `surface` / `glassTint` / `card` 四层柔和蓝灰色差还原同源视觉质感。

### 2.3 桌面到移动的通用交互转换

| macOS 交互 | Android 原生替代与优化 |
| --- | --- |
| `NavigationSplitView` 侧栏 + 详情 | 手机使用底部导航栏（4—5 个高频入口：文件、照片、消息、下载/更多或设备）；平板（宽度 `>= 600 dp`）切换 `NavigationRail` 或侧栏 + 列表/详情双栏 |
| 鼠标悬停操作与右键菜单 | 列表项右侧保留 `...` 更多按钮，点击拉起 `ModalBottomSheet` 展示上下文操作；长按条目进入多选模式并弹出底部批量操作栏 |
| 空白拖动框选与组合键多选 | 长按触发多选、顶部“全选/反选”快捷操作，照片网格支持滑动连选 |
| 独立悬浮预览窗 + 右侧 Inspector | 独立全屏预览页（支持手势双指缩放、左右滑动切换、双击还原），属性与 EXIF 信息通过底部面板拉起 |
| 窗口标题栏与多窗口切换 | 顶部应用栏集成“当前 NAS 切换胶囊 + 当前页操作 + 任务中心徽章”；多 NAS 保持各自内存/会话隔离，点击胶囊秒切 |
| 拖拽本地文件上传 | 接入系统 Android Photo Picker（照片/视频）与 SAF（单文件/多文件/整目录上传），并支持系统“分享到岚仓” |

---

## 3. API 对接与安全不变量

开发任何功能模块前，必须先核对 [API 通用标准](../api/reference/common.md) 及对应模块参考文档：

| 业务域 | 权威参考文档 | 核心注意点 |
| --- | --- | --- |
| 通用协议与错误码 | [common.md](../api/reference/common.md) | 能力发现先 `entry.cgi`，仅 404/410 或 102/103 回退 `query.cgi`；`requestFormat=JSON` 仍走表单提交但字符串值带 JSON 引号；容错处理顶层数组与 `data: null` |
| 认证、会话与 QuickConnect | [authentication.md](../api/reference/authentication.md) | `SYNO.API.Auth` v3—7；凭据仅走 `Cookie` + `X-SYNO-TOKEN`（POST 附表单字段），严禁进 URL；证书变更阻断连接并要求指纹核对 |
| 文件、分享、权限、挂载、VFS | [files.md](../api/reference/files.md) | 权限接口（`ACLOwner`/`Core.ACL`）必须传 `real_path`；自我拒绝预检不可省略；删除与移动具备确认及原件校验 |
| Synology Photos | [photos.md](../api/reference/photos.md) | 个人空间 `SYNO.Foto.*` 与共享空间 `SYNO.FotoTeam.*` 分离；时间按 Unix 毫秒；共享空间未开启统一返回 `801`；删除走 `BackgroundTask.File.delete` v1；上传与入册分步 |
| Synology Chat | [chat.md](../api/reference/chat.md) | 独立会话与消息归属；无回执禁止凭正文相似度自动重发；WebSocket 实时通道仅前台运行 |
| Download Station | [download-station.md](../api/reference/download-station.md) | 任务位置编辑走 Task v2；支持链接与 `.torrent` 文件创建；移除任务与清理未完成文件显式区分 |
| Container Manager | [containers.md](../api/reference/containers.md) | 映像拉取区分暂失与错误码 `1202` 明确失败；`Docker.Project.list` 无项目可返回 `data: null` |
| Virtual Machine Manager | [virtual-machines.md](../api/reference/virtual-machines.md) | 按权限与能力开放电源/基础设置/创建/网络/映像；控制台使用隔离 WebView + 原生传输桥，网页零凭据 |
| 系统管理与套件中心 | [system-management.md](../api/reference/system-management.md) | 仅写已读取支持字段；套件安装/启停全局互斥；`Package.Setting.Volume.get` 返回 `4501` 视为未配置默认卷 |
| 存储监控与磁盘 | [storage.md](../api/reference/storage.md) | 卷/存储池/磁盘/SMART/外接存储只读及主动空间分析；区分逻辑占用与可释放空间 |

### 强制安全与可靠性底线

1. **会话与身份强隔离**：每个 NAS/账号绑定独立 `WorkspaceOwner` 与 `WorkspaceOwnerLease`；切换或退出账号后，旧请求回调、旧页面状态和旧任务不得覆盖新连接。
2. **写操作显式结果模型（`MutationResult`）**：禁止把写结果简化为布尔值。网络中断/超时/5xx 必须进入 `SubmittedButUnverified`，锁定重复提交并仅允许只读复查，禁止自动重放危险写操作。
3. **无版本白名单**：按实际 API 能力、参数语义和当前账号权限开放功能，不按 DSM/套件精确版本号硬编码禁用。
4. **面向用户的双语文案**：遵循[界面与文案指南](../design/UI_GUIDELINES_ZH.md)与[语言契约](../../contracts/localization/README.md)，严禁在 UI 中暴露 API 名称、错误码、SID、契约、能力发现等技术术语，所有界面文本必须进入中英双语 `strings.xml`。

---

## 4. 各业务模块移动端优化设计

### 4.1 认证、多 NAS 管理与主框架
- **登录页**：保留简洁品牌区（圆角 Logo + 标题）、已保存设备卡片列表、独立“添加 NAS”表单；输入地址自动识别 QuickConnect ID / IP / 域名 / HTTPS 地址，连接过程分步展示通俗状态（查找设备 → 局域网直连 → 安全连接）。
- **证书指纹核对**：当遇到自签名证书或已信任证书变更时，弹出明确风险说明页，将 SHA-256 指纹格式化分组展示在次级区块，用户明确确认后才写入钉扎存储。
- **移动端优化**：支持系统密码自动填充（Autofill）；在应用设置中可选开启生物识别保护本地保存的登录入口；支持多 NAS 一键切换且顶部清晰标识当前连接与账号。

### 4.2 文件中心（File Station）
- **浏览与导航**：顶部可横向滚动的面包屑条（点击任一层级直达、合并搜索与排序/筛选图标）；支持列表视图与网格视图切换、按名称/大小/修改时间/类型排序与下拉刷新。
- **预览与编辑**：独立预览页使用 `previewCanvas` 背景，支持图片（含 HEIC/WebP/PNG/JPEG）、视频流式播放、PDF 原生渲染（`PdfRenderer`）、纯文本阅读与编辑（保存前核对原件变化，保存后回读确认）。
- **移动端优化**：
  - 接收系统分享（`ACTION_SEND` / `ACTION_SEND_MULTIPLE`）直接选择目标 NAS 和目录上传。
  - 上传/下载接入统一任务中心与 Android 进度通知，前台切换后台通过前台服务平滑承接。
  - 分享链接生成后提供系统一键分享与二维码展示（复用工程已引入的 `zxing-core`）。
  - 权限编辑、SMB/NFS/ISO 挂载、VFS 远程连接、File Station 设置均拆分为清晰的分步表单与列表页；限速周表在移动端改为**按星期分组 + 时段快捷模板**，避免桌面 7×24 网格难以点按。
  - **跨 NAS 传输**：清晰的双端向导（源 NAS/对象 → 目标 NAS 独立账号与可写目录），跨 NAS 移动在全部传输核对完成后由用户分步确认删源。
  - **外部 Office 编辑与系统文件入口**：按需提供 `DocumentsProvider`（默认只读，显式授权编辑后接收外部 Office 修改副本，回到应用由原账号主动确认并校验原件后回传）。

### 4.3 Synology Photos
- **结构与切换**：顶部标签切换“照片（时间轴）／目录／相册／分享”，仅当账号同时具备个人与共享空间权限时显示简洁的“我的照片／共享照片”切换器。
- **移动端优化**：
  - 时间轴按日期分组，支持双指捏合切换网格密度（3/4/5 列）及右侧快速时间滑块。
  - 预览页支持左右滑动切图、双指缩放、Live Photo/视频类型角标与原生硬件解码流畅播放（严格遵循证书信任与重定向拦截，不泄露凭据给系统外部播放器）。
  - 上传接入系统 Android Photo Picker，支持多选与按目录/入册分步执行（入册失败不重传原件），并记录本地中断恢复状态。
  - 完整保留评分、描述、日期调整（客户端换算固定绝对时间戳）、标签、旋转、普通/条件/冻结相册、分享与照片收集、人物/人脸/主题/相似组整理及原件删除确认。

### 4.4 Synology Chat
- **原生 IM 体验**：会话列表显示未读角标、置顶与最近时间；聊天页采用标准移动 IM 布局，底部集成输入栏、附件选择面板与语音录制面板（主动点击或按住录音、支持试听后再发送，绝不自动开启麦克风）。
- **能力闭环**：单聊/私人群聊、文字与单附件发送、消息搜索、编辑、线程回复、表情回应、投票、提醒/定时、公告、转发、删除/关闭会话；前台保持实时事件通道与已同步本地消息通知。

### 4.5 Download Station
- **移动端优化**：新建任务入口支持自动识别剪切板中的磁力链接或下载 URL 一键填充，并支持系统选择或分享 `.torrent` / 任务文件。
- **完整控制**：任务列表按状态筛选（全部/下载中/做种/已完成/已暂停）、实时速率摘要、详情页、暂停/继续/编辑保存目录（Task v2）、移除任务（显式区分是否清理未完成文件）、BT 搜索、RSS 查看/刷新/条目创建与下载设置。

### 4.6 NAS 监控、系统管理、容器与虚拟机
- **NAS 概览与存储**：卡片化呈现 CPU/内存/网络实时趋势与健康摘要；存储池/卷/磁盘/SMART/外接存储只读清单、主动空间分析、系统与连接日志分页筛选。
- **系统管理与套件中心**：账号/群组、服务、网络（含 DDNS/网卡）、安全与区域时间、计划任务、内存压缩、电源计划、套件中心（启停/安装/更新/SPK 上传/套件来源）；关机/重启等高危操作采用独立风险确认对话框。
- **Container Manager**：容器卡片支持快速启停/重启/删除与日志查看，支持映像搜索/拉取/删除、网络管理与项目只读查看。
- **Virtual Machine Manager**：虚拟机清单、电源控制、删除、基础设置、创建、网络与映像管理；**移动端控制台优化**：进入受限 WebView 控制台默认支持横屏切换，底部提供可折叠虚拟快捷键条（`Ctrl+Alt+Del`、`Esc`、`Tab`、方向键、组合键）及触控板光标映射模式，严守原生桥安全与内存边界（详见[平台集成](../development/PLATFORM_INTEGRATION.md#虚拟机控制台)）。

---

## 5. 分阶段开发路线与验收标准

严格按阶段垂直交付，每完成一阶段即可独立编译、测试、模拟器验收并更新功能状态：

| 阶段 | 目标范围 | 关键交付与验证 |
| --- | --- | --- |
| **阶段 0（已完成）** | 清理旧代码、保留底座、建立 macOS 配色主题与最小外壳 | 核心单测、Debug/Release(R8)、仪器包、Lint、双语与文档检查全绿 |
| **阶段 1** | 认证（HTTPS/QuickConnect/OTP/证书指纹）、多 NAS 管理、自适应主框架、本机设置（外观/语言） | 登录/重登/证书变更/多账号隔离单测与 UI 测试；手机与平板模拟验收 |
| **阶段 2** | 文件中心核心：浏览/排序筛选/搜索/收藏、图片视频 PDF 文本预览与编辑、上传下载与任务中心 | 协议编解码与回读校验单测；上传下载取消与未知结果恢复测试 |
| **阶段 3** | 文件进阶：复制移动/删除回收站、分享/收集、压缩解压、权限 ACL、SMB/NFS/ISO/VFS、File Station 设置、跨 NAS、外部 Office 与 `DocumentsProvider` | 自我拒绝预检、路径逃逸防护、跨 NAS 分步删源、Office 冲突保护专项测试 |
| **阶段 4** | Synology Photos 全功能闭环（浏览/播放/上传/编辑/相册/分享/人物主题/导出/维护） | 个人/共享空间隔离、Unix 毫秒解析、上传入册分步、删除回读测试 |
| **阶段 5** | Synology Chat 全功能闭环（会话/收发/附件/录音/线程投票提醒/前台实时与通知） | 无回执防重发、音频权限拒绝、切换账号停实时通道测试 |
| **阶段 6** | Download Station + Container Manager | Task v2 位置编辑、BT/RSS、映像拉取 `1202` 终态与 `data: null` 兼容测试 |
| **阶段 7** | NAS 监控与系统管理、套件中心、VMM 及移动端受限控制台 | 写后核验、套件互斥锁、VMM 原生桥凭据隔离与无障碍终验 |

### 每阶段完成定义（DoD）

1. **代码与测试**：模块核心 Repository/编解码/状态机具备聚焦单元测试；关键用户流程具备 Compose UI 测试。
2. **质量与门禁**：本机通过 `:app:testDebugUnitTest`、`:app:assembleDebug`、`:app:lintDebug`、`python3 tools/localization/check_localization.py` 与 `python3 tools/codex/check_documentation.py --strict-release`。
3. **视觉与五态**：在模拟器核验浅色（雾白）／深色（墨黑）、中英文、大字号以及加载／空内容／筛选空／错误／正常五态。
4. **文档同步**：同步更新[五端功能表](../progress/PLATFORM_MATRIX.md)与[跨端功能基准](../progress/FEATURE_BASELINE_ZH.md)。
