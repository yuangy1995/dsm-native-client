## macOS 1.0.21

- 全面补齐七大模块细节能力：
  - **文件管理**：新增批量重命名、多选属性汇总、文件 MD5 校验与实际磁盘占用查看、搜索历史、一键清空回收站与传输日志查看。
  - **相册（Synology Photos）**：新增动态照片播放、视频多清晰度切换、右侧栏直接编辑评分/描述/标签/人物与地图位置、相册状态徽章、幻灯片播放间隔与随机播放及实时搜索建议。
  - **消息（Synology Chat）**：新增公开频道发现与创建加入、频道设置与成员管理、消息星标收藏、聊天偏好设置、投票截止时间与补充选项及多文件顺序发送队列；修复部分历史会话因系统事件残留未读提示的问题。
  - **下载管理**：新增 BT 子文件优先级与 Tracker 管理、批量添加下载链接、RSS 订阅增删与自动下载筛选规则、6 项高级下载设置及 7×24 速度计划表。
  - **容器管理**：新增容器创建/编辑/复制、实时进程与日志、交互式终端、网络成员管理、Compose 项目新建与在线部署、镜像仓库与映像导入导出。
  - **虚拟机管理**：新增快照管理、完整硬件编辑、克隆、导出 OVA、新建私有/外部虚拟网络与从 NAS 导入映像；修复正常关机时的误报提示并完善中文状态显示。
  - **NAS 设置**：新增共享文件夹管理、反向代理与登录门户、证书与安全明细、文件句柄与健康监控、开关机事件任务、硬盘健康检测计划及多源日志导出。
- 全面优化桌面交互手感：
  - 文件网格与相册改为更贴近 macOS 原生的焦点选中与拖拽框选体验，取消单击强制多选与顶部跳动，支持相册悬停角标自由勾选与文件多选右键批量删除。
  - 全应用涉及 NAS 路径的表单统一升级为可视化的 NAS 文件/文件夹浏览选择器与存储空间下拉选择，无需再手动输入路径。
  - 优化登录连接过程中的全屏加载动效体验。

## English — macOS 1.0.21

- Expanded desktop capabilities across all seven modules:
  - **Files**: Added batch rename, multi-item properties summary, MD5 checksum and disk usage inspection, search history, one-click recycle bin emptying, and transfer logs.
  - **Synology Photos**: Added Motion Photo playback, video quality switching, inline rating/description/tag/people editing and map preview, album badges, slideshow interval/shuffle options, and live search suggestions.
  - **Synology Chat**: Added public channel discovery and creation, channel settings and member management, starred messages, user preferences, poll deadlines and extra options, and sequential multi-file sending; fixed stale unread counts caused by empty system events.
  - **Download Station**: Added BT file priority and tracker controls, batch URL creation, RSS feed and auto-download filter rule management, full 6-tab advanced settings, and a 7×24 speed schedule grid.
  - **Container Manager**: Added container creation/editing/duplication, live processes and logs, interactive terminal, network member assignment, Compose project creation and deployment, registry management, and image import/export.
  - **Virtual Machine Manager**: Added snapshots, full hardware editing, cloning, OVA export, private/external network creation, and NAS image import; fixed false error alerts during graceful shutdown and localized VM status labels.
  - **NAS Settings**: Added shared folder management, reverse proxy and login portal settings, certificates and security details, open file handles and system health, boot/shutdown event tasks, drive health schedules, and multi-source log export.
- Refined native macOS usability:
  - Redesigned file grid and photo selection to follow native macOS focus and marquee selection ergonomics without jarring single-click multi-select chrome, adding hover corner checkboxes for effortless multi-photo selection and fixing multi-item right-click deletion.
  - Replaced manual NAS path inputs across the app with an interactive NAS file/folder browser and volume picker.
  - Polished the full-screen connecting animation during login.
