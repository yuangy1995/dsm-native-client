# Snapshot Replication 与 Btrfs 内部 API

Snapshot Replication、灾备复制与 Btrfs 管理的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="snapshot-replication-internal"></a>
## Snapshot Replication 快照、复制、故障转移与 Btrfs 管理内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `snapshot-replication-internal` |
| 项目组件标识 | `snapshot-replication` |
| 所属范围 | Snapshot Replication |
| 能力名称 | Snapshot Replication 共享/LUN/VM 快照计划、异地复制、演练与故障转移及 Btrfs 扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（27 个 API；13 个已提取方法候选、13 个含参数候选、10 个含响应字段/骨架，其中 10 个完成脱敏只读响应骨架核验，14 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Btrfs.Replica` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Btrfs.Replica.Core` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.DR.Credential` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.DR.Node` | `v1` / `entry.cgi` (JSON) | `check_and_reset` (v1)、`info` (v1)、`list` (v1)、`relay` (v1)、`test_sync_speed` (v1) | `cred_id`、`additional` | `read-verified`（`info` v1）：`{"hostname":"string","node_id":"string","serial":"string"}`；静态补充：`code`、`local`、`new_node_id`、`additional`、`node_id`、`speed` | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Node.Credential` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`info` (v1)、`list` (v1)、`relay` (v1)、`temp_create` (v1) | `cred_id` | `read-verified`（`list` v1）：`{"creds":"null"}`；静态补充：`code`、`cred_id`、`http_port`、`https_port`、`node` | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Node.Session` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.DR.Plan` | `v1–v3` / `entry.cgi` (JSON) | `check_remote_conn` (v1,v2)、`cleanup_testfailover` (v1)、`create` (v3)、`delete` (v1)、`edit` (v1)、`export` (v1)、`failback` (v1)、`failover` (v1,v2)、`get` (v1)、`get_op_profile` (v1,v2)、`get_poll_task` (v1,v2)、`import` (v1)、`info` (v1,v2)、`list` (v1,v2) 等（共 24 项） | `src_to_dst_conns`、`auto_remove`、`nowait`、`deleted_by`、`is_data_deleted`、`is_remote_site_deleted`、`plan_id`、`is_send_encrypted`、`path`、`sync_description`、`new_main_site`、`sync_after_finish`、`forced`、`mode` 等 | `read-verified`（`list` v1）：`{"plans":"array"}`；静态补充：`has_fail`、`op_compatible_ver`、`result`、`additional`、`plan_id`、`location_hostnam` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Plan.DRSite` | `v1` / `entry.cgi` (JSON) | `edit` (v1)、`relay` (v1) | `plan_id`、`retention_policy` | 静态调用未提取显式字段（待实机观察） | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Plan.MainSite` | `v1` / `entry.cgi` (JSON) | `request` (v1)、`unsync_size` (v1) | `auto_remove`、`mode`、`nowait`、`plan_id` | 静态调用未提取显式字段（待实机观察） | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Plan.Site` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_setting` (v1)、`info` (v1)、`list_snapshot` (v1)、`set_setting` (v1) | `target_type`、`additional`、`settings`、`plan_id` | `read-verified`（`get_setting` v1）：`{"max_sending_size":"number","window_sched_id":"number"}`；静态补充：`additional`、`adv_features`、`adv_replica_support`、`max_snapshot`、`result` | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DR.Topology` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.DisasterRecovery.Log` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`export` (v1)、`list` (v1) | `datefrom`、`dateto`、`exporttype`、`filename`、`keyword`、`loglevel`、`limit`、`offset` | `read-verified`（`list` v1）：`{"error_count":"number","info_count":"number","log_list":"array","offset":"number","total":"number","warn_count":"number"}`；静态补充：`controller_id`、`event`、`id`、`level`、`log_list`、`log_type` | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.DisasterRecovery.Retention` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_schedule` (v1)、`get_worm_lock` (v1)、`info` (v1)、`list` (v1)、`load_sched_snapshot` (v1)、`set` (v1)、`set_sched_snapshot` (v1)、`set_schedule` (v1)、`set_share_conf` (v1)、`set_worm_lock` (v1) | `name`、`advDaily`、`advHourly`、`advMinimum`、`advMonthly`、`advRetainDay`、`advWeekly`、`advYearly`、`policyType`、`recently`、`retainDay`、`worm_lock_day`、`worm_lock_enable` | `read-verified`（`info` v1）：`{"adv_features":["string"],"compatible_versions":["number"],"version":"number"}`；静态补充：`has_fail`、`name`、`result`、`policyType` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Replica.Share` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Replica.Volume` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.S2S.Client` | `v1` / `entry.cgi` (JSON) | `list_server` (v1)、`set` (v1) | `sort_by` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.S2S.Client.Job` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`export_log` (v1)、`get` (v1)、`info` (v1)、`list` (v1)、`list_server` (v1)、`set` (v1)、`start` (v1)、`stop` (v1)、`test_connection` (v1) | `additional`、`sort_by`、`id`、`shareType`、`sync_mode` | `read-verified`（`list` v1）：`{"jobs":"array","offset":"number","total":"number"}` | `modules/AdminCenter/admin_center.js` |
| `SYNO.S2S.Server` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list_server` (v1)、`set` (v1) | `sort_by`、`enable` | `read-verified`（`get` v1）：`{"enable":"boolean","is_multi_client":"boolean"}` | `modules/AdminCenter/admin_center.js`、`modules/Utils/S2S.js` |
| `SYNO.S2S.Server.Pair` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`list` (v1) | `additional`、`limit`、`location`、`offset`、`option` | `read-verified`（`list` v1）：`{"clients":"array","offset":"number","total":"number"}`；静态补充：`has_fail`、`clients` | `modules/AdminCenter/admin_center.js`、`modules/Utils/S2S.js` |
| `SYNO.Snap.Usage.Share` | `v1` / `entry.cgi` (JSON) | `get_conf` (v1)、`get_report` (v1)、`list` (v1)、`request` (v1)、`set_conf` (v1)、`start` (v1)、`status` (v1) | `additional`、`share_name`、`mode`、`range`、`range_end`、`reminder` | `read-verified`（`status` v1）：`{"share_list":"array"}`；静态补充：`clearTime`、`code`、`result` | `SnapshotReplication/disaster_recovery.js` |
| `SYNO.VMMDR.Btrfs.Replica` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Credential` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Plan` | `v1–v3` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Plan.DRSite` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Plan.MainSite` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Plan.Site` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.VMMDR.Topology` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
