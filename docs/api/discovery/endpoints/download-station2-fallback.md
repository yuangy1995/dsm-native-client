# Download Station 2 内部降级接口

## 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `download-station2-fallback` |
| 项目组件标识 | `download-station` |
| 所属范围 | Download Station |
| 能力名称 | 官方接口不足时的任务、统计、位置和 RSS 降级 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |

## 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.DownloadStation2.Task`、`SYNO.DownloadStation2.Task.Statistic`、`SYNO.DownloadStation2.Settings.Location`、`SYNO.DownloadStation2.RSS.Feed` |
| 路径 | 由 `SYNO.API.Info` 在运行时返回，不固定拼接 |
| HTTP 方法 | `POST` |
| API 版本 | `Task` 为客户端范围 v1-v2；其余三个 API 为客户端范围 v1 |
| 鉴权机制 | DSM 会话 Cookie 与可选安全请求头；值不得进入 URL、日志或诊断导出 |
| 内容类型 | 由能力发现与当前 DSM 客户端适配器决定 |

当前记录只固化已有资料明确列出的方法，不补写尚无证据的参数：

| API | 已记录方法 | 用途与边界 |
| --- | --- | --- |
| `SYNO.DownloadStation2.Task` | `list`、`get`、`create` 以及动态动作方法 | 任务列表、详情、创建和控制；创建与控制没有形成真实目标行为验证结论 |
| `SYNO.DownloadStation2.Task.Statistic` | `get` | 速率统计读取 |
| `SYNO.DownloadStation2.Settings.Location` | `get` | 下载位置读取 |
| `SYNO.DownloadStation2.RSS.Feed` | 当前稳定证据未固化方法与参数 | 仅保留 v1 能力登记，不根据公开 RSS API 推断内部契约 |

既有静态目录还记录了 `Task.List`、`Task.List.Polling` 和 BT Tracker/Peer/File，但它们未进入本端点组的稳定兼容能力表，因此不属于本记录的发布契约。

## 响应与错误

当前只依赖 DSM 响应的稳定外层：

```json
{
  "success": true,
  "data": {}
}
```

- 任务、统计、位置和 RSS 的内部字段结构不得从公开 `SYNO.DownloadStation.*` 响应模型推断；两套模型必须隔离。
- 2026-12-25 DSM `7.2.1-69057 Update 13` 实机核验 `SYNO.DownloadStation2.Task.list` v2 返回 `{ offset, total, task: [{ id, title, size: int, status: int, type, username, additional }] }`（列表键为单数 `task`）；官方 `download.js` `TASK_STATUS_INT` 状态枚举映射：`1`=waiting、`2`=downloading、`3`=paused、`4`=finishing、`5`=finished、`6`=hash_checking、`7`=pre_seeding、`8`=seeding、`9`=filehosting_waiting、`10`=extracting、`11`=preprocessing、`12`=preprocesspass、`13`=downloaded、`14`=postprocessing、`15`=captcha_needed、`>=101`=error（`101`=error、`102`=broken_link、`103`=dest_not_exist、`108`..`112`=文件/路径大小超限等）。
- 同日核验 `SYNO.DownloadStation2.Task.Statistic.get` v1 返回 `{ download_rate: int, upload_rate: int }`；`SYNO.DownloadStation2.Settings.Location.get` v1 返回 `{ default_destination: string, enable_torrent_nzb_watch: bool, enable_delete_torrent_nzb_watch: bool, torrent_nzb_watch_folder: string }`。
- 能力未发现、版本不覆盖或字段无法解析时，关闭对应增强能力，不阻断可由公开 API 完成的主流程。
- 登录失效、证书变化和权限错误应保留其原始语义，不得降级为空列表或零速率。
- 写请求提交后断线、超时或取消时结果未知，不自动重放；只有回读最终状态后才能报告完成。

## 版本验证

| 环境标识 | 证据等级 | 接口版本 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | `Task` 客户端范围 v1-v2；`Task.Statistic`、`Settings.Location`、`RSS.Feed` 客户端范围 v1 | `degraded`；Download Station `4.1.2-5012`，文件上传和设置写入尚未在真实目标执行 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md`、`docs/compatibility/DSM_COMPATIBILITY_MATRIX.md` |

`observed` 只表示当前证据中观察到了接口或请求形态，不等同于读取或写入已经通过行为验证。

## 能力探测与降级

- 默认优先使用公开 `SYNO.DownloadStation.*`。
- 只有运行时能力发现明确返回目标 `DownloadStation2` API，且公开 API 缺少必要能力时，才启用相应内部降级能力。
- 内部 API 缺失或不兼容时关闭对应增强能力，不使用猜测路径、版本、参数或公开 API 响应模型替代。
- 内部降级必须有明确的请求契约和实际接口能力，不按DSM或Download Station精确版本禁用。
- 公开接口可以满足的任务、统计和 RSS 能力继续走公开适配器。

## 安全与副作用

- 下载地址、磁力链接、任务名称、目标目录、Tracker 和 RSS 内容可能包含隐私，不得写入日志、诊断导出或文档。
- `Task.create` 与动态动作方法可能创建、暂停、恢复或删除任务；未形成行为验证前不得作为兼容写能力开放。
- 设置写入和文件上传尚未在真实目标执行，不得由读取证据推断其方法、参数或成功语义。
- 后续开放写能力时必须具备确认、权限检查、防重复提交和写后回读；结果未知时禁止自动重试。

## 未验证事项

- 四个稳定登记 API 的完整参数、响应 Schema、权限与错误码。
- `SYNO.DownloadStation2.RSS.Feed` 的方法与参数。
- 文件上传、设置写入、任务创建和动态动作在真实专用目标上的行为。
- 不同 DSM build、Download Station 版本、账号权限与连接方式下的兼容性。

<a id="download-station2-extended"></a>
## Download Station 2 任务、BT/eMule/NZB、RSS 与全局设置扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `download-station2-extended` |
| 项目组件标识 | `download-station` |
| 所属范围 | Download Station |
| 能力名称 | Download Station 2 完整任务轮询、结束做种、BT/eMule/NZB 详情与搜索、验证码、RSS 过滤及全局设置扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（32 个 API；31 个已提取方法候选、22 个含参数候选、29 个含响应字段/骨架，其中 7 个完成脱敏只读响应骨架核验，1 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.DownloadStation2.BTSearch` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`list_category` (v1)、`list_plugin_status` (v1)、`request` (v1)、`start` (v1)、`stop` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Captcha` | `v1–v2` / `entry.cgi` (JSON) | `download` (v2)、`get` (v2)、`list` (v2)、`set` (v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v2）：`{"task_ids":"array"}` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Package.Info` | `v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.DownloadStation2.Package.Module` | `v2` / `entry.cgi` (JSON) | `get` (v2)、`list` (v2)、`request` (v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v2）：`{"listItems":["object"]}` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Package.Service` | `v2` / `entry.cgi` (JSON) | `get` (v2)、`list` (v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v2）：`{"enable_bt_preview":"boolean","enable_emule":"boolean","enable_unzip":"boolean","is_unzip_service_enable":"boolean"}` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.RSS.Filter` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`list` (v1)、`test` (v1) | `id`、`limit`、`sort_by` | `code`、`destination`、`enable`、`feed_id`、`id`、`is_regex`、`items`、`name`、`not_match`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.RSS.Item` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`list` (v1) | `feed_id`、`limit` | `code`、`feed_id`、`id`、`is_new`、`items`、`link`、`size`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.AutoExtraction` | `v1` / `entry.cgi` (JSON) | `set` | `create_subfolder`、`delete_archive`、`enable_unzip`、`passwords`、`unzip_location`、`unzip_overwrite`、`unzip_to_path` | `create_subfolder`、`delete_archive`、`enable_unzip`、`passwords`、`unzip_location`、`unzip_overwrite`、`unzip_to_path` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.BT` | `v1` / `entry.cgi` (JSON) | `set` | `dht_port`、`enable_dht`、`enable_port_forwarding`、`enable_preview`、`enable_seeding_auto_remove`、`encrypt`、`max_download_rate`、`max_peer`、`max_upload_rate`、`seeding_interval`、`seeding_ratio`、`tcp_port` | `dht_port`、`enable_dht`、`enable_port_forwarding`、`enable_preview`、`enable_seeding_auto_remove`、`encrypt`、`max_download_rate`、`max_peer`、`max_upload_rate`、`seeding_interval`、`seeding_ratio`、`tcp_port` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.BTSearch` | `v1` / `entry.cgi` (JSON) | `set` (v1)、`test_connection` (v1)、`toggle_plugins` (v1) | 静态调用未提取显式键名（待实机观察） | `code`、`site` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Emule` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `share_folders` | `read-verified`（`get` v1）：`{"download_rate":"number","enable_emule":"boolean","enable_obfuscation":"boolean","enable_obfuscation_only":"boolean","enable_outgoing_obfuscation":"boolean","enable_schedu...`；静态补充：`default_destination`、`share_folders` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Emule.Location` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `default_destination`、`share_folders` | `read-verified`（`get` v1）：`{"default_destination":"string"}`；静态补充：`default_destination`、`share_folders` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.FileHosting` | `v2` / `entry.cgi` (JSON) | `delete` (v2)、`list` (v2)、`set` (v2)、`verify` (v2) | `autoDestory`、`direction`、`enabled`、`hostname` | `read-verified`（`list` v2）：`[{"auth_needed":"boolean","description":"string","displayname":"string","enabled":"boolean","experimental":"boolean","name":"string","removable":"boolean","type":"string","...`；静态补充：`auth_needed`、`can_be_disabled`、`description`、`displayname`、`enabled`、`experimental` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.FtpHttp` | `v1` / `entry.cgi` (JSON) | `set` | `enable_ftp_max_conn`、`ftp_http_max_download_rate`、`ftp_max_conn` | `enable_ftp_max_conn`、`ftp_http_max_download_rate`、`ftp_max_conn` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Global` | `v2` / `entry.cgi` (JSON) | `read_progress` (v2)、`set` | `download_volume`、`enable_emule` | `download_volume`、`enable_emule` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Nzb` | `v1` / `entry.cgi` (JSON) | `set` | `conn_per_download`、`enable_auth`、`enable_encryption`、`enable_parchive`、`enable_remove_parfiles`、`max_download_rate`、`password`、`port`、`server`、`username` | `conn_per_download`、`enable_auth`、`enable_encryption`、`enable_parchive`、`enable_remove_parfiles`、`max_download_rate`、`password`、`port`、`server`、`username` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Rss` | `v1` / `entry.cgi` (JSON) | `set` | `update_interval` | `update_interval` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Settings.Scheduler` | `v1` / `entry.cgi` (JSON) | `set` | `dl_when_type`、`download_rate`、`max_tasks`、`order`、`schedule`、`upload_rate` | `dl_when_type`、`download_rate`、`max_tasks`、`order`、`schedule`、`upload_rate` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.BT` | `v1–v2` / `entry.cgi` (JSON) | `get` (v2)、`set` (v2) | `task_id` | `is_active_torrent`、`code` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.BT.File` | `v1–v2` / `entry.cgi` (JSON) | `copy` (v2)、`list` (v2)、`set` (v2) | `destination`、`index`、`task_id`、`autoJsonDecode`、`beforestart`、`id`、`interval`、`limit`、`offset`、`order`、`query`、`sort_by` | `code`、`copy_failed`、`name`、`index`、`items`、`priority`、`progress`、`size`、`size_downloaded`、`total`、`wanted` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.BT.Peer` | `v2` / `entry.cgi` (JSON) | `list` (v2) | `limit` | `client`、`ip`、`items`、`progress`、`speed_download`、`speed_upload`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.BT.Tracker` | `v2` / `entry.cgi` (JSON) | `add` (v2)、`delete` (v2)、`list` (v2) | `task_id`、`tracker`、`autoJsonDecode`、`beforestart`、`id`、`interval`、`limit`、`offset` | `code`、`items`、`peers`、`seeds`、`status`、`total`、`update` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.Complete` | `v1` / `entry.cgi` (JSON) | `start` (v1)、`status` (v1)、`stop` (v1) | `id`、`task_id` | `task_id`、`finish`、`params`、`success`、`error` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.List` | `v1–v2` / `entry.cgi` (JSON) | `delete` (v2)、`get` (v2) | `list_id`、`pruneModifiedRecords`、`sortType` | `asNaturalUCString`、`download_url`、`enable`、`files`、`index`、`name`、`size` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.List.Polling` | `v2` / `entry.cgi` (JSON) | `download` (v2)、`download_status` (v2)、`download_stop` (v2) | `task_id` | `task_id`、`enable`、`finish`、`index` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.NZB.File` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `limit` | `items`、`name`、`size`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.NZB.Log` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `task_id` | `code`、`nzblog` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.Source` | `v2` / `entry.cgi` (JSON) | `download` (v2) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Task.eMule` | `v1` / `entry.cgi` (JSON) | `list_upload` (v1) | `direction`、`pruneModifiedRecords` | `task`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.Thumbnail` | `v2` / `entry.cgi` (JSON) | `download` (v2)、`get` (v2) | 静态调用未提取显式键名（待实机观察） | `name`、`show_first_url` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.eMule.Search` | `v1` / `entry.cgi` (JSON) | `download` (v1)、`list` (v1)、`start` (v1)、`stop` (v1) | 静态调用未提取显式键名（待实机观察） | `results`、`total` | `DownloadStation/download.js` |
| `SYNO.DownloadStation2.eMule.Server` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`connect` (v1)、`connect_kad` (v1)、`delete` (v1)、`disconnect` (v1)、`get_status` (v1)、`list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"results":["object"],"total":"number"}`；静态补充：`results`、`total` | `DownloadStation/download.js` |

### `SYNO.DownloadStation2.Task.Complete`（v1 结束做种三步异步契约）

- **能力发现与格式**：仅在 `SYNO.API.Info` 确认存在 `SYNO.DownloadStation2.Task.Complete`（覆盖 `v1`，`path` 通常为 `entry.cgi`，`requestFormat = "JSON"`）时开放“结束做种”入口；缺失时禁用或隐藏，返回不可用错误。
- **前置条件与写保护**：客户端仅对处于 `seeding`（`TASK_SEEDING = 8`）且已下载字节 `> 0` 的任务开放提交；点击操作后须先弹出用户确认框（不暴露内部接口术语），提交中按任务 ID 防重锁定，不得重放结果未知的请求。
- **三步异步执行流**：
  1. `method = "start"`：`params = { id: ["<task_id>", ...] }`（`string[]` JSON 数组）→ 读取返回的后台任务句柄 `data.task_id`。
  2. `method = "status"`：`params = { task_id: "<async_task_id>" }`（按 `JSON` 格式编码）→ 周期轮询直至 `finish == true`（若 `success == false` 或返回 `error.code` 则判定失败）。
  3. `method = "stop"`：`params = { task_id: "<async_task_id>" }` → 无论 `status` 成功、报错还是超时取消，均须清理后台任务句柄；若 `status` 已完成但 `stop` 失败则不得直接报成功。
- **写后回读与证据等级**：`stop` 完成后必须重新拉取任务列表/详情回读核实状态已离开 `seeding` 并变为 `finished`（`TASK_FINISHED = 5`），未确认变更时保持未核实状态。当前依据 2026-12-25 DSM `7.2.1-69057 Update 13` `SYNO.API.Info` 注册信息与官方 `DownloadStation/download.js` 源码实证，证据等级为 `static`，真实 NAS 写操作与状态回读验收标记为 `PENDING_USER_VALIDATION`。

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
