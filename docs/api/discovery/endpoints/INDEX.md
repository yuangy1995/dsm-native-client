# 内部 API 定义索引

本页只导航，不维护另一份启用状态、版本结论或平台进度。每个稳定标识的唯一正文如下；[通用标准](../../reference/common.md)、[证据索引](../environments/INDEX.md)及[平台矩阵](../../../progress/PLATFORM_MATRIX.md)分别维护通用行为、历史验证和实现状态。

| 稳定端点标识 | 定义 |
| --- | --- |
| `photos-similar-items` | [Synology Photos 相似照片分组](photos-library.md#photos-similar-items) |
| `photos-condition-albums` | [Photos 后续管理接口静态证据](photos-management.md#photos-condition-albums) |
| `photos-people-management` | [Photos 后续管理接口静态证据](photos-management.md#photos-people-management) |
| `photos-request-management` | [Photos 后续管理接口静态证据](photos-management.md#photos-request-management) |
| `photos-preview-regeneration` | [Photos 后续管理接口静态证据](photos-management.md#photos-preview-regeneration) |
| `photos-sharing-management` | [Photos 个人空间管理候选接口](photos-management.md#photos-sharing-management) |
| `photos-duplicate-settings` | [Photos 个人空间管理候选接口](photos-management.md#photos-duplicate-settings) |
| `photos-display-settings` | [Photos 个人空间管理候选接口](photos-management.md#photos-display-settings) |
| `photos-recognition-settings` | [Photos 个人空间管理候选接口](photos-management.md#photos-recognition-settings) |
| `photos-upload` | [Photos 个人空间管理候选接口](photos-management.md#photos-upload) |
| `photos-file-management` | [Photos 个人空间管理候选接口](photos-management.md#photos-file-management) |
| `photos-album-management` | [Photos 个人空间管理候选接口](photos-management.md#photos-album-management) |
| `photos-item-metadata` | [Photos 个人空间管理候选接口](photos-management.md#photos-item-metadata) |
| `photos-item-deletion` | [Photos 原件与目录删除](photos-management.md#photos-item-deletion) |
| `photos-library-read` | [Synology Photos 照片库只读接口](photos-library.md#photos-library-read) |
| `dsm-desktop-app-privileges` | [DSM 当前账号应用权限摘要（候选）](dsm-account-and-connection.md#dsm-desktop-app-privileges) |
| `quickconnect-relay-control` | [QuickConnect 控制面与区域转介](dsm-account-and-connection.md#quickconnect-relay-control) |
| `file-station-remote-mount` | [File Station 远程挂载内部接口](file-station.md#file-station-remote-mount) |
| `dsm-system-update-install` | [DSM 在线补丁下载与安装](dsm-system-monitoring.md#dsm-system-update-install) |
| `dsm-system-observability` | [DSM 基础读取接口](dsm-system-monitoring.md#dsm-system-observability) |
| `dsm-system-processes` | [DSM 系统进程与服务进程组内部 API](dsm-system-monitoring.md#dsm-system-processes) |
| `dsm-power-schedule` | [DSM 电源计划内部 API](dsm-hardware-and-power.md#dsm-power-schedule) |
| `dsm-external-storage` | [DSM USB 与 eSATA 外接存储内部 API](dsm-hardware-and-power.md#dsm-external-storage) |
| `dsm-zram` | [DSM 内存压缩（ZRAM）内部 API](dsm-hardware-and-power.md#dsm-zram) |
| `dsm-printer-bonjour-sharing` | [DSM 打印机 Bonjour 共享内部 API](dsm-network-and-security.md#dsm-printer-bonjour-sharing) |
| `dsm-storage-hardware` | [DSM 基础读取接口](dsm-system-monitoring.md#dsm-storage-hardware) |
| `dsm-account-directory` | [DSM 账号与群组目录内部 API](dsm-account-and-connection.md#dsm-account-directory) |
| `file-station-share-access` | [DSM 共享文件夹访问权限契约](file-station.md#file-station-share-access) |
| `dsm-share-permission-matrix` | [DSM 共享文件夹访问权限契约](file-station.md#dsm-share-permission-matrix) |
| `dsm-package-installation` | [DSM 套件中心内部 API](dsm-packages.md#dsm-package-installation) |
| `dsm-administration` | [DSM 基础读取接口](dsm-system-monitoring.md#dsm-administration) |
| `download-station2-fallback` | [Download Station 2 内部降级接口](download-station2-fallback.md) |
| `vmm-internal` | [Virtual Machine Manager 内部接口](vmm-internal.md) |
| `container-manager-internal` | [Container Manager 内部接口](container-manager-internal.md) |
| `chat-internal` | [Chat 会话基础接口](chat.md#chat-internal) |
| `chat-realtime` | [Chat 实时事件通道](chat.md#chat-realtime) |
| `photos-internal-candidate` | [Synology Photos 照片库只读接口](photos-library.md#photos-internal-candidate) |
| `photos-concept-visibility` | [Photos 后续管理接口静态证据](photos-management.md#photos-concept-visibility) |
| `photos-automatic-preview` | [Photos 后续管理接口静态证据](photos-management.md#photos-automatic-preview) |
| `photos-shared-space-settings` | [Photos 后续管理接口静态证据](photos-management.md#photos-shared-space-settings) |
| `photos-shared-space-members` | [Photos 后续管理接口静态证据](photos-management.md#photos-shared-space-members) |
| `photos-global-settings-cache` | [Photos 后续管理接口静态证据](photos-management.md#photos-global-settings-cache) |
| `photos-library-maintenance` | [Photos 后续管理接口静态证据](photos-management.md#photos-library-maintenance) |
| `photos-background-tasks` | [Synology Photos 后台任务中心](photos-library.md#photos-background-tasks) |
| `file-station-content-search` | [File Station 文件内容搜索](file-station.md#file-station-content-search) |
| `file-station-sharing-extended` | [File Station 具名分享与文件请求扩展](file-station.md#file-station-sharing-extended) |
| `file-station-file-permissions` | [File Station 所有者、POSIX 与 ACL](file-station.md#file-station-file-permissions) |
| `file-station-vfs-connections` | [File Station VFS 连接](file-station.md#file-station-vfs-connections) |
| `file-station-package-settings` | [File Station 套件设置与分享页面](file-station.md#file-station-package-settings) |
| `chat-message-interaction` | [Chat 消息搜索、编辑、线程、投票参与与已读](chat.md#chat-message-interaction) |
| `ai-console-internal` | [Synology AI Console 模型接入、权限、配额与审计内部 API](ai-console.md#ai-console-internal) |
| `audio-station-internal` | [Audio Station 音乐库、播放列表、歌词、电台与串流内部 API](audio-station.md#audio-station-internal) |
| `chat-extended` | [Chat 表情、贴纸、偏好、机器人与 Webhook 扩展内部 API](chat.md#chat-extended) |
| `container-manager-extended` | [Container Manager 配置档与迁移扩展内部 API](container-manager-internal.md#container-manager-extended) |
| `download-station2-extended` | [Download Station 2 任务、BT/eMule/NZB、RSS 与全局设置扩展内部 API](download-station2-fallback.md#download-station2-extended) |
| `dsm-account-directory-extended` | [DSM 账号策略、AD/LDAP/SSO 目录、Synology 账户与桌面配置扩展内部 API](dsm-account-and-connection.md#dsm-account-directory-extended) |
| `dsm-auth-and-otp-extended` | [DSM 登录认证扩展、OTP 与找回密码内部 API](dsm-account-and-connection.md#dsm-auth-and-otp-extended) |
| `dsm-desktop-and-entry` | [DSM 基础信息、推送、批量复合请求与 Socket.IO 入口内部 API](dsm-account-and-connection.md#dsm-desktop-and-entry) |
| `dsm-personal-and-mail` | [DSM 个人账户偏好、通知与个人邮件配置内部 API](dsm-account-and-connection.md#dsm-personal-and-mail) |
| `dsm-hardware-and-external-extended` | [DSM 硬件信息、外接蓝牙/打印机与电源扩展内部 API](dsm-hardware-and-power.md#dsm-hardware-and-external-extended) |
| `dsm-file-services-extended` | [DSM 文件服务（AFP/FTP/NFS/SMB/TFTP/共享）扩展内部 API](dsm-network-and-security.md#dsm-file-services-extended) |
| `dsm-network-extended` | [DSM 网络链路、端口转发、应用门户反代与服务网络扩展内部 API](dsm-network-and-security.md#dsm-network-extended) |
| `dsm-security-advisor` | [安全顾问检查清单、登录活动与报告内部 API](dsm-network-and-security.md#dsm-security-advisor) |
| `dsm-security-and-certificates` | [DSM 安全策略、证书/Let's Encrypt、OTP 强制与智能封锁内部 API](dsm-network-and-security.md#dsm-security-and-certificates) |
| `dsm-package-extended` | [DSM 套件自动更新、日志与关联扩展内部 API](dsm-packages.md#dsm-package-extended) |
| `dsm-core-system-extended` | [DSM 核心系统、更新、CMS、媒体索引与杂项维护内部 API](dsm-system-monitoring.md#dsm-core-system-extended) |
| `dsm-iscsi-and-san` | [DSM iSCSI Target、LUN 与光纤通道内部 API](dsm-system-monitoring.md#dsm-iscsi-and-san) |
| `dsm-log-center-extended` | [日志中心日志查询、接收规则与归档存储内部 API](dsm-system-monitoring.md#dsm-log-center-extended) |
| `dsm-notification-and-reports` | [DSM 通知规则、存储空间分析报告与系统日志扩展内部 API](dsm-system-monitoring.md#dsm-notification-and-reports) |
| `dsm-resource-monitor-extended` | [资源监控历史日志、事件规则与配置内部 API](dsm-system-monitoring.md#dsm-resource-monitor-extended) |
| `dsm-share-crypto-and-misc` | [DSM 共享文件夹加密、密钥管理与克隆扩展内部 API](dsm-system-monitoring.md#dsm-share-crypto-and-misc) |
| `dsm-storage-manager-extended` | [存储管理器存储池、卷、缓存、清理与密钥库扩展内部 API](dsm-system-monitoring.md#dsm-storage-manager-extended) |
| `active-insight-and-support` | [Active Insight 监控遥测与 Support Service 诊断支持内部 API](enterprise-and-cloud-packages.md#active-insight-and-support) |
| `ccc-internal` | [CCC 同步客户端、数据库与集中控制内部 API](enterprise-and-cloud-packages.md#ccc-internal) |
| `directory-server-internal` | [Directory Server 目录服务、策略与域管理内部 API](enterprise-and-cloud-packages.md#directory-server-internal) |
| `dsm-misc-packages` | [DSM 桌面服务、DHCP/网络扩展、应用服务及辅助套件内部 API](enterprise-and-cloud-packages.md#dsm-misc-packages) |
| `hybrid-share-and-cloudsync` | [Hybrid Share (C2FS) 与 Cloud Sync 云同步内部 API](enterprise-and-cloud-packages.md#hybrid-share-and-cloudsync) |
| `file-station-extended` | [File Station 快照、WORM、上传与属性扩展内部 API](file-station.md#file-station-extended) |
| `hyper-backup-internal` | [Hyper Backup 备份任务、目标存储、版本浏览与还原内部 API](hyper-backup.md#hyper-backup-internal) |
| `photos-1-9-extended` | [Synology Photos 1.9 扩展与增量内部 API](photos-management.md#photos-1-9-extended) |
| `secure-signin-internal` | [Secure SignIn 无密码/双重验证与 OAuth 服务内部 API](secure-signin-and-oauth.md#secure-signin-internal) |
| `snapshot-replication-internal` | [Snapshot Replication 快照、复制、故障转移与 Btrfs 管理内部 API](snapshot-and-replication.md#snapshot-replication-internal) |
| `synology-drive-internal` | [Synology Drive 文件同步、团队文件夹、共享、版本与 ShareSync 内部 API](synology-drive.md#synology-drive-internal) |
| `synology-office-internal` | [Synology Office 文档、表格、演示文稿协作与导出内部 API](synology-office.md#synology-office-internal) |
| `media-and-playback-internal` | [Media Server、Advanced Media Extensions、视频播放与 WebRTC 内部 API](universal-search-and-media.md#media-and-playback-internal) |
| `universal-search-internal` | [Universal Search 全文检索、索引任务与偏好内部 API](universal-search-and-media.md#universal-search-internal) |
| `vmm-extended` | [Virtual Machine Manager 保护策略、高可用、许可与 VNC 分享扩展内部 API](vmm-internal.md#vmm-extended) |
