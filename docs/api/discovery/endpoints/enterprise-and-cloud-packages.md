# 其余套件与企业云服务内部 API

CCC、Directory Server、Hybrid Share、Cloud Sync、Active Insight、Support Service 与其余 DSM 公共套件的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="active-insight-and-support"></a>
## Active Insight 监控遥测与 Support Service 诊断支持内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `active-insight-and-support` |
| 项目组件标识 | `active-insight` |
| 所属范围 | Active Insight 与技术支持 |
| 能力名称 | Active Insight 主机健康遥测绑定与 Support Service 远程诊断日志收集接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（9 个 API；7 个已提取方法候选、4 个含参数候选、6 个含响应字段/骨架，其中 6 个完成脱敏只读响应骨架核验，2 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.ActiveInsight.CompleteCollection` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `enabled` | `read-verified`（`get` v1）：`{"enabled":"boolean"}` | `ActiveInsight/Bundle.js` |
| `SYNO.ActiveInsight.FileActivity` | `v1–v2` / `entry.cgi` (JSON) | `delete_database` (v1)、`get_truncate_state` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `ActiveInsight/Bundle.js` |
| `SYNO.ActiveInsight.License` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"license_free":"boolean","license_premium":"boolean"}` | `ActiveInsight/Bundle.js` |
| `SYNO.ActiveInsight.Package` | `v1–v2` / `entry.cgi` (JSON) | `get_status` (v2)、`start_mib` (v2) | `advance_opt`、`basic_opt` | `read-verified`（`get_status` v2）：`{"advance_opt":"boolean","basic_opt":"boolean","enabled":"boolean","reason":["string"],"status":"string"}` | `modules/WelcomeApp/PromotionApp.js` |
| `SYNO.ActiveInsight.RelationManager` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"address":"string"}` | `ActiveInsight/Bundle.js` |
| `SYNO.ActiveInsight.Setting` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`request` (v1)、`set` (v1) | `monitoring_service` | `read-verified`（`get` v1）：`{"monitoring_service":"boolean"}` | `ActiveInsight/Bundle.js`、`modules/HelpBrowser/HelpBrowser.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.SupportService.Registration` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SupportService.RemoteActionFramework` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SupportService.Setting` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `fast_support`、`htmlEncode`、`id`、`indent`、`mountId`、`name`、`owner`、`paddingLeft`、`selectable` | `read-verified`（`get` v1）：`{"fast_support":"boolean"}`；静态补充：`display`、`value` | `SupportForm/SupportForm.js`、`SupportService/Bundle.js`、`modules/SupportForm/SupportForm.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="ccc-internal"></a>
## CCC 同步客户端、数据库与集中控制内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `ccc-internal` |
| 项目组件标识 | `synology-drive` |
| 所属范围 | Synology Drive / CCC 管理组件 |
| 能力名称 | Synology Drive / Cloud Station 底层同步客户端、索引数据库与连接控制接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static`（22 个 API；1 个已提取方法候选、0 个含参数候选、0 个含响应字段线索，21 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.CCC.CLog` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Cluster` | `v1` / `entry.cgi` (JSON) | `force_new_cluster` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Virtualization/virtualization.js` |
| `SYNO.CCC.Cluster.Member` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Guest` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Guest.Image` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Guest.VNC` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.GuestReplica` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.GuestSnap` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.GuestSnap.Policy` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.HA` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.License` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.License.Pro` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.License.VDSM` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Network` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Network.SRIOV` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Notify` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Package` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Repo` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Resource` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.Utils` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.VDisk` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.CCC.VNic` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="directory-server-internal"></a>
## Directory Server 目录服务、策略与域管理内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `directory-server-internal` |
| 项目组件标识 | `directory-server` |
| 所属范围 | LDAP / Directory Server |
| 能力名称 | LDAP / Directory Server 域控、用户群组目录同步、密码策略与服务状态接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（10 个 API；10 个已提取方法候选、7 个含参数候选、10 个含响应字段/骨架，其中 9 个完成脱敏只读响应骨架核验，0 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.DirectoryServer.DB` | `v1` / `entry.cgi` (JSON) | `restore_start` (v1)、`upload` (v1) | `select_ds_file`、`select_source`、`backup_dest`、`backup_last_time`、`backup_schedule`、`backup_select_desc`、`status` | `result`、`backup_dest`、`backup_last_time`、`backup_schedule`、`backup_select_desc`、`status` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.DB.Backup` | `v1` / `entry.cgi` (JSON) | `get_status` (v1)、`start` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get_status` v1）：`{"backup_dest_valid":"boolean","backup_last_time":"string","basic_weekday":"number","dest_readonly":"boolean","hour":"number","max_backup_file":"number","minute":"number","...`；静态补充：`lastIndexOf`、`server_db_empty`、`substring` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.DB.Backup.Config` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list_dest` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list_dest` v1）：`{"items":["object"]}`；静态补充：`backup_dest`、`backup_dest_valid`、`dest_readonly`、`display`、`lastQuery`、`value` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.GSuite` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"google_apps_domain":"string","sso_enable":"boolean","sso_host_url":"string"}` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.Group` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `group`、`name`、`limit` | `read-verified`（`list` v1）：`{"items":["object"],"total":"number","total_entry":"number"}`；静态补充：`descr`、`dn`、`items`、`name`、`errors` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.Group.Member` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`list` (v1)、`list_not_member` (v1)、`remove` (v1) | `dn`、`groupname`、`owner`、`singleSelect`、`users`、`limit` | `read-verified`（`list_not_member` v1）：`{"items":["object"],"total":"number"}`；静态补充：`dn`、`items` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.Log` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`export` (v1)、`get` (v1) | `format`、`password`、`limit`、`offset` | `read-verified`（`get` v1）：`{"log":["object"],"total":"number"}`；静态补充：`password`、`level`、`log`、`msg`、`time`、`total` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.PwdPolicy` | `v1` / `entry.cgi` (JSON) | `check_pwd` (v1)、`check_user_uid` (v1)、`get` (v1)、`get_expiration_msg` (v1)、`reset_expiration_msg` (v1)、`set_expiration_msg` (v1) | `desc`、`dn`、`name`、`pwd`、`useruid`、`tag` | `read-verified`（`get` v1）：`{"autolock_enable":"boolean","change_pwd_only":"boolean","exclude_common_password":"boolean","exclude_username":"boolean","expiration_enable":"boolean","expiration_notifica...`；静态补充：`has_fail`、`isModify` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.Server` | `v1` / `entry.cgi` (JSON) | `check_group_cn` (v1)、`check_user_uid` (v1)、`get` (v1)、`get_suggest_user` (v1)、`set` (v1) | `groupcn`、`useruid`、`enable_ssl`、`idle_timeout_enable`、`idle_timeout_seconds`、`require_secure_conn` | `read-verified`（`get_suggest_user` v1）：`{"users":"array"}`；静态补充：`errors`、`client_status`、`disallow_bind_anon`、`idle_timeout_enable`、`idle_timeout_seconds`、`server_enable` | `DirectoryServer/synoldap.js` |
| `SYNO.DirectoryServer.User` | `v1` / `entry.cgi` (JSON) | `activate` (v1)、`check_pwd` (v1)、`delete` (v1)、`get` (v1)、`get_status_must_chg_pwd` (v1)、`import` (v1)、`import_status` (v1)、`import_stop` (v1)、`list` (v1)、`parse_import_file` (v1)、`set` (v1)、`start_all_must_chg_pwd` (v1) | `desc`、`dn`、`info`、`name`、`pwd`、`userdn`、`username`、`limit`、`start`、`task_id`、`new_user_mail`、`overwrite`、`password_must_change`、`send_password` 等 | `read-verified`（`list` v1）：`{"items":["object"],"total":"number","total_entry":"number"}`；静态补充：`has_fail`、`errinfo`、`accountStatus`、`descr`、`dn`、`email` | `DirectoryServer/synoldap.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-misc-packages"></a>
## DSM 桌面服务、DHCP/网络扩展、应用服务及辅助套件内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-misc-packages` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 其余套件与公共组件 |
| 能力名称 | DSM 桌面应用服务 (SDS)、DHCP/网络扩展、Synology Application Service (SAS)、共享文件夹辅助及公共工具接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（37 个 API；19 个已提取方法候选、14 个含参数候选、12 个含响应字段/骨架，其中 4 个完成脱敏只读响应骨架核验，18 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Default.API` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.FolderSharing.Download` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.FolderSharing.List` | `v1–v2` / `entry.cgi` (JSON) | `list` (v2) | `_sharing_id`、`user` | `path` | `FileBrowser/FileBrowser.js` |
| `SYNO.FolderSharing.Thumb` | `v1–v2` / `entry.cgi` (JSON) | `get` (v2) | `_sharing_id`、`mt`、`path` | 静态调用未提取显式字段（返回缩略图资源） | `FileBrowser/FileBrowser.js`、`FileBrowser/FolderSharingBase.js` |
| `SYNO.HCI.Cluster` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.HCI.Guest` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.HCI.Host` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.HCI.Utils` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.License.HA` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Network.DHCPServer` | `v1–v4` / `entry.cgi` (JSON) | `get` (v3,v4)、`set` (v1,v3,v4) | `enable`、`ifname` | `code`、`errors` | `DhcpServer/dhcp.js` |
| `SYNO.Network.DHCPServer.ClientList` | `v1–v2` / `entry.cgi` (JSON) | `delete_devices` (v1,v2)、`list` (v1,v2)、`set` (v2) | `clear`、`ifname`、`reservationData` | `code`、`allocated`、`clientList`、`endip`、`startip`、`total` | `DhcpServer/dhcp.js` |
| `SYNO.Network.DHCPServer.PXE` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `bootloader_tip`、`composite`、`enable`、`is_remote_tftp`、`local_bootloader`、`remote_bootloader`、`remote_tftp_server_ip`、`set` | `read-verified`（`get` v1）：`{"enable":"boolean","is_remote_tftp":"string","local_bootloader":"string","remote_bootloader":"string","remote_tftp_server_ip":"string"}`；静态补充：`bootloader_tip`、`composite`、`enable`、`is_remote_tftp`、`local_bootloader`、`remote_bootloader` | `DhcpServer/dhcp.js` |
| `SYNO.Network.DHCPServer.Reservation` | `v1–v3` / `entry.cgi` (JSON) | `get` (v2,v3)、`list` (v2,v3)、`set` (v2) | `ifname`、`reservationData` | 静态调用未提取显式字段（待实机观察） | `DhcpServer/dhcp.js` |
| `SYNO.Network.DHCPServer.Vendor` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `vendorList` | `read-verified`（`get` v1）：`{"vendorList":"array"}`；静态补充：`code` | `DhcpServer/dhcp.js` |
| `SYNO.Network.DHCPServer.WPAD` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `ifname`、`enable` | 静态调用未提取显式字段（待实机观察） | `DhcpServer/dhcp.js` |
| `SYNO.Package` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Remote.Credential` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Remote.Credential.Challenge` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`outlook` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js`、`modules/AdminCenter/NotificationVueBundle.js`、`modules/PersonalSettings/PersonalSettingsBundle.js` |
| `SYNO.Remote.Credential.Info` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Remote.Credential.Verifier` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.APIRunner` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.APIRunner.Chatbot` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.Encryption` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.Group` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.Group.Members` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SAS.Guest` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SDS.Backup.Client.Common.Log` | `v1` / `entry.cgi` (JSON) | `export` (v1)、`list` (v1) | `filter_date_from`、`filter_date_to`、`filter_keyword`、`filter_level`、`filter_target_id`、`format`、`mapping` | `read-verified`（`list` v1）：`{"error_count":"number","info_count":"number","log_list":"array","offset":"number","total":"number","warn_count":"number"}`；静态补充：`datetimesec`、`event`、`id`、`level`、`log_list`、`time` | `HyperBackup/common.js` |
| `SYNO.SDS.Backup.Client.Common.Statistic` | `v1` / `entry.cgi` (JSON) | `config_get` (v1)、`config_set` (v1)、`get` (v1) | `additional`、`end_time`、`start_time`、`task_id`、`statistic_params` | `backup_data_type`、`statistic_params` | `HyperBackup/common.js` |
| `SYNO.SDS.Backup.Client.Common.Target` | `v1` / `entry.cgi` (JSON) | `password_verify` (v1)、`private_key_verify` (v1) | `connect_params`、`decrypt_method`、`is_relink`、`password`、`private_key`、`repo_id`、`target_id`、`task_id`、`uni_key`、`verify_hint` | `code`、`connect_params`、`decrypt_method`、`is_relink`、`password`、`private_key`、`repo_id`、`target_id`、`task_id`、`uni_key`、`verify_hint` | `HyperBackup/common.js` |
| `SYNO.SDS.Backup.Client.Common.Version` | `v1` / `entry.cgi` (JSON) | `check_file_log` (v1)、`download_file_log` (v1) | `task_id`、`version_id` | 静态调用未提取显式字段（待实机观察） | `HyperBackup/common.js` |
| `SYNO.SDS.Backup.Client.Explore.File` | `v1–v2` / `entry.cgi` (JSON) | `copy` (v1)、`download` (v1)、`list` (v1)、`restore` (v1) | 静态调用未提取显式键名（待实机观察） | `code`、`path`、`enc_share_state`、`files`、`is_bad`、`mtime`、`name`、`size`、`total`、`errors` | `HyperBackup/explore.js` |
| `SYNO.SDS.Backup.Client.Explore.Folder` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `HyperBackup/explore.js` |
| `SYNO.SDS.Backup.Client.Explore.Job` | `v1–v2` / `entry.cgi` (JSON) | `cancel` (v1)、`list` (v1) | `backend`、`unique`、`download_ids` | `read-verified`（`list` v1）：`{"job_list":"array"}`；静态补充：`can_cancel`、`id`、`job_list`、`name`、`processed_size`、`status` | `HyperBackup/jobtray.js` |
| `SYNO.SDS.Backup.Client.Explore.Target` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `account_meta`、`code`、`data_enc`、`host_name`、`is_entire_dsm_task`、`support_filter`、`uni_key` | `HyperBackup/explore.js` |
| `SYNO.SDS.Backup.Client.Explore.Version` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1)、`summary` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `HyperBackup/explore.js` |
| `SYNO.SDS.Backup.Client.Fuse.Target` | `v1` / `entry.cgi` (JSON) | `get_avail_mountpoint` (v1)、`mount_by_password` (v1)、`mount_by_private` (v1)、`umount` (v1) | `abs_path`、`mount_point_parent`、`target_id`、`notice_message`、`private_key`、`mount_point_real_path` | `is_enc`、`notice_message`、`private_key` | `HyperBackup/fuse.js` |
| `SYNO.Utils` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="hybrid-share-and-cloudsync"></a>
## Hybrid Share (C2FS) 与 Cloud Sync 云同步内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `hybrid-share-and-cloudsync` |
| 项目组件标识 | `cloud-sync-packages` |
| 所属范围 | Hybrid Share 与 Cloud Sync |
| 能力名称 | Hybrid Share (C2FS) 云端挂载缓存管理与 Cloud Sync 多云同步任务接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（9 个 API；7 个已提取方法候选、6 个含参数候选、5 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，2 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.C2FS.Account` | `v1` / `entry.cgi` (JSON) | `fetch_info` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `HybridShare/C2FS.js` |
| `SYNO.C2FS.Bucket` | `v1` / `entry.cgi` (JSON) | `decrypt` (v1)、`encrypt` (v1)、`get_account_mount` (v1)、`password_key_export` (v1) | `decrypt_key_in_base64`、`decrypt_password`、`share_id`、`share_key`、`bucket_name`、`encrypt_password`、`server_info`、`synology_account` | 静态调用未提取显式字段（待实机观察） | `HybridShare/C2FS.js` |
| `SYNO.C2FS.Conf` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.C2FS.File` | `v1–v2` / `entry.cgi` (JSON) | `evict` (v2)、`get_local_status` (v1)、`pin` (v1) | `paths`、`interval`、`action` | `real_path` | `FileBrowser/FileBrowser.js`、`HybridShare/C2FS.js` |
| `SYNO.C2FS.Share` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`fetch_info` (v1)、`list` (v1)、`list_accessible` (v1)、`mount` (v1)、`reauth` (v1)、`set` (v1)、`set_permission` (v1)、`validate_delete` (v1)、`validate_set` (v1) | `description`、`is_browsable`、`is_enable_immediately`、`is_enable_recycle_bin`、`is_hide_unreadable`、`reservation_size_mb`、`server_info`、`share_attribute`、`volume_path`、`name`、`interval`、`limit`、`location`、`offset` 等 | `read-verified`（`list` v1）：`{}`；静态补充：`config`、`has_mount_point`、`home_service_enabled`、`to_migrate_count`、`pkg_name`、`access_tokens` | `HybridShare/C2FS.js`、`SynologyDrive/cloudstation.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.C2FS.Share.Status` | `v1` / `entry.cgi` (JSON) | `is_connected_to_server` (v1) | `share_name` | `description`、`is_connected` | `FileBrowser/FileBrowser.js` |
| `SYNO.C2FS.Transform` | `v1` / `entry.cgi` (JSON) | `cancel` (v1)、`export_invalid_files` (v1)、`get_progress` (v1)、`get_share_space_usage` (v1)、`list_progress` (v1)、`transform_to_c2share` (v1)、`validate_for_service` (v1) | `share_name`、`task_id`、`reservation_size_gb`、`server_info` | `read-verified`（`list_progress` v1）：`{}`；静态补充：`name`、`account` | `HybridShare/C2FS.js` |
| `SYNO.C2FS.Utils` | `v1` / `entry.cgi` (JSON) | `check_ntp_enable` (v1)、`get` (v1)、`get_account_mount` (v1)、`get_ds_info` (v1)、`get_share_quota_status` (v1)、`get_share_space_usage` (v1)、`load_global_config` (v1) | `share_name`、`volume_path`、`synology_account` | `read-verified`（`get_ds_info` v1）：`{"host_name":"string","model_name":"string","serial_number":"string"}`；静态补充：`pkg_name`、`name` | `HybridShare/C2FS.js` |
| `SYNO.CloudSync` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
