# Hyper Backup 内部 API

Hyper Backup 备份、版本浏览与还原的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="hyper-backup-internal"></a>
## Hyper Backup 备份任务、目标存储、版本浏览与还原内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `hyper-backup-internal` |
| 项目组件标识 | `hyper-backup` |
| 所属范围 | Hyper Backup |
| 能力名称 | Hyper Backup 备份任务调度、云/本地目标管理、多版本探索、完整性检查与数据还原接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（36 个 API；33 个已提取方法候选、28 个含参数候选、30 个含响应字段/骨架，其中 8 个完成脱敏只读响应骨架核验，3 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Backup.App` | `v1` / `entry.cgi` (JSON) | `get_icon` (v1) | `app_name`、`app_version` | `display`、`value` | `HyperBackup/util.js` |
| `SYNO.Backup.App.Backup` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Backup.App.Restore` | `v1` / `entry.cgi` (JSON) | `mysql_check` (v1)、`surveillance_check` (v1) | `mysql_pwd` | 静态调用未提取显式字段（待实机观察） | `HyperBackup/backup.js` |
| `SYNO.Backup.App2.Backup` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`list` (v2) | `app_config`、`app_name`、`support_app_share`、`detailed_app_info` | `read-verified`（`list` v2）：`[{"id":"string","is_beta":"boolean","name":"string","version":"string"}]`；静态补充：`code`、`depend`、`items`、`online_backup`、`summary_disp`、`summary_disp_tip` | `HyperBackup/backup.js` |
| `SYNO.Backup.App2.Restore` | `v1–v2` / `entry.cgi` (JSON) | `list` (v2)、`list_install` (v1) | 静态调用未提取显式键名（待实机观察） | `app_list`、`behavior`、`depend`、`error_code`、`id`、`is_beta`、`name`、`summary_disp`、`summary_disp_tip`、`code` | `HyperBackup/backup.js` |
| `SYNO.Backup.Config.AutoBackup` | `v1–v2` / `entry.cgi` (JSON) | `backup` (v1)、`download_private_key` (v1)、`get_meta` (v1)、`list` (v1)、`restore` (v1)、`set` (v1)、`status` (v1)、`upload_private_key` (v1) | `instant`、`prikey_session_id`、`checksum`、`dss_name`、`additional`、`direction`、`hasMultiSort`、`multiSortInfo`、`pwd`、`backup_time_status`、`enable`、`enc_method`、`fast_support`、`overwrite` 等 | `read-verified`（`status` v1）：`{"last_check_time":"string","last_status":"string","last_success_time":"string"}`；静态补充：`code`、`findField`、`enc_type`、`backup_time`、`checksum`、`dsm_version` | `StorageManager/storage.js`、`modules/AdminCenter/admin_center.js`、`modules/ConfigBackup/config_backup.js` |
| `SYNO.Backup.Config.Backup` | `v1–v2` / `entry.cgi` (JSON) | `download` (v1)、`get` (v1)、`list` (v1)、`start` (v1)、`status` (v1) | `task_id` | `read-verified`（`list` v1）：`{"services":["object"]}`；静态补充：`services`、`task_id` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Backup.Config.Restore` | `v1–v2` / `entry.cgi` (JSON) | `check` (v1)、`delete` (v1)、`list` (v2)、`list_conflict` (v1)、`start` (v1)、`status` (v1)、`upload` (v1) | `category_or_service_ids`、`dss_id`、`dss_path`、`overwrite`、`types`、`task_id`、`dss_file`、`restore_type` | `code`、`group`、`share`、`user`、`network`、`open`、`task_id`、`dss_file`、`restore_type` | `modules/AdminCenter/admin_center.js`、`modules/ConfigBackup/config_backup.js` |
| `SYNO.Backup.Lunbackup` | `v1–v2` / `entry.cgi` (JSON) | `apply_lun` (v1)、`check_dir` (v1)、`check_lun` (v1)、`do_cksum` (v1)、`enum_local_bkp_dest` (v1)、`enum_local_lun_dir` (v1)、`enum_local_restore_lun_name` (v1)、`enum_local_share` (v1)、`enum_lun` (v1)、`enum_net_lun_dir` (v1)、`enum_net_restore_lun_name` (v1)、`enum_remote_share` (v1)、`enum_volume` (v1)、`get_local_dest_dir` (v1) 等（共 27 项） | `bkpset`、`bkptype`、`directory`、`ip`、`lunname`、`password`、`server`、`share`、`user`、`uuid`、`taskName`、`comboServer`、`destDirectory`、`lunSource` 等 | `read-verified`（`get_self_host` v1）：`{"selfHostName":"string","selfIPs":"string"}`；静态补充：`err_type`、`errors`、`defaultDirectory`、`display`、`value`、`code` | `HyperBackup/backup.js` |
| `SYNO.Backup.Repository` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`find` (v1)、`get` (v1)、`mount_fireball` (v1)、`set` (v1) | `comboBoxId`、`convert`、`transfer_type`、`account_meta`、`additional`、`repo_id`、`task_id` | `result_list`、`value`、`backup_params`、`desterror`、`deststatus`、`server`、`clientEncrypt`、`code`、`isDestEncShare` | `HyperBackup/addon.js`、`HyperBackup/backup.js` |
| `SYNO.Backup.Repository.Certificate` | `v1–v2` / `entry.cgi` (JSON) | `ignore` (v1)、`verify` (v1) | `ignore_cert`、`repo_id`、`account`、`action`、`dest`、`port`、`pwd`、`target_type`、`transfer_type`、`trust_cert`、`verify_cert` | `err_cert`、`verify_err_reason`、`verify_success` | `HyperBackup/addon.js` |
| `SYNO.Backup.Repository.LoginPort` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1) | `appWin`、`forceLegacyMode`、`redirect_uri`、`session` | `code`、`markInvalid`、`port` | `HyperBackup/addon.js` |
| `SYNO.Backup.Restore` | `v1–v2` / `entry.cgi` (JSON) | `cancel` (v1)、`restore` (v2)、`status` (v1) | `owner`、`restore_id` | `read-verified`（`status` v1）：`{"current_stage":"string","finish":"boolean","issue_stage":"array","processing_stage":"array","restore_id":"number","success_stage":"array"}`；静态补充：`code`、`current_stage`、`restore_id`、`items`、`stage`、`status` | `HyperBackup/backup.js` |
| `SYNO.Backup.Service.NetworkBackup` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `protocol`、`enable`、`enable_rsync_account`、`rsync_account_desc`、`rsync_sshd_port`、`set` | `read-verified`（`get` v1）：`{"enable":"boolean","enable_custom_config":"boolean","enable_rsync_account":"boolean","rsync_sshd_port":"string"}`；静态补充：`result`、`enable`、`enable_rsync_account`、`rsync_account_desc`、`rsync_sshd_port` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Backup.Share.Restore` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | `limit`、`offset` | 静态调用未提取显式字段（待实机观察） | `HyperBackup/backup.js` |
| `SYNO.Backup.Source.Folder` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | `node`、`checked`、`encryptedVolume`、`expanded`、`leaf`、`loader`、`lockedVolume`、`uiProvider`、`volume` | `code`、`folder`、`volume` | `HyperBackup/backup.js` |
| `SYNO.Backup.Storage.AmazonCloudDrive.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`conflict_repo`、`container`、`container_list`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Azure.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`bucket`、`bucket_list`、`conflict_repo`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Connect.Network` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `conflict_repo`、`connect_list`、`share`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Dropbox.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`conflict_repo`、`container`、`container_list`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.GoogleDrive.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`conflict_repo`、`container`、`container_list`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.HiDrive.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`bucket`、`bucket_list`、`conflict_repo`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.OpenStack.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`bucket`、`bucket_list`、`conflict_repo`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.OpenStack.Region` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `bucket`、`conflict_repo`、`display`、`region_list`、`status`、`value` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.S3.Bucket` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`bucket`、`bucket_list`、`conflict_repo`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Share.Local` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | `additional` | `read-verified`（`list` v1）：`{"share_list":["array"]}`；静态补充：`conflict_repo`、`is_data_enc`、`share`、`share_list`、`status`、`volume` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Share.Network` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `capabilities`、`code`、`verify_success` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.Share.Rsync` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `conflict_repo`、`server`、`share`、`share_list`、`status`、`value` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.WebDAV.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`bucket`、`bucket_list`、`conflict_repo`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Storage.hubiC.Container` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `conflict_repo`、`status` | `code`、`conflict_repo`、`container`、`container_list`、`status` | `HyperBackup/addon.js` |
| `SYNO.Backup.Target` | `v1–v2` / `entry.cgi` (JSON) | `create_cache` (v1)、`damage_report_download` (v1)、`error_detect` (v1)、`error_detect_cancel` (v1)、`get` (v1)、`get_candidate_dir` (v1)、`ip_lookup` (v1)、`list` (v1)、`private_key_download_by_password` (v1)、`reauth` (v1)、`status` (v1) | `detect_data`、`sessId`、`sessKey`、`task_id`、`additional`、`share`、`target_type`、`transfer_type`、`ip_or_addr`、`backup_data_type`、`file_name`、`password`、`support_utf8_name`、`update_last_result` 等 | `cache_sess_id`、`clearValue`、`code`、`getComponent`、`account_meta`、`is_usb_share`、`support_app_share`、`support_compression`、`support_detect_time_limit`、`support_error_detect`、`support_version_`、`support_version_file_log` 等 | `HyperBackup/addon.js`、`HyperBackup/backup.js`、`HyperBackup/module.js` |
| `SYNO.Backup.Target.Config` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1) | `is_show_shared_folder` | 静态调用未提取显式字段（待实机观察） | `HyperBackup/backup.js` |
| `SYNO.Backup.Task` | `v1–v2` / `entry.cgi` (JSON) | `backup` (v1)、`cancel` (v1)、`cancel_and_discard` (v1)、`correct_synorbd` (v1)、`create` (v1)、`delete` (v1)、`discard` (v1)、`get` (v1)、`get_support_cloud` (v1)、`import` (v1)、`list` (v1)、`mark` (v1)、`reauth` (v1)、`relink` (v1) 等（共 18 项） | `task_id`、`task_state`、`additional`、`sort_by`、`is_remove_data`、`repo_id`、`sess_id`、`target_id`、`task_id_list`、`version_id_list`、`account_meta`、`blOnline`、`fixTasks`、`markedShareList` 等 | `read-verified`（`list` v1）：`{"is_data_restoring":"boolean","is_downloading":"boolean","is_lun_restoring":"boolean","is_restoring":"boolean","is_snapshot_restoring":"boolean","task_list":"array","total...`；静态补充：`code`、`itemAt`、`repo_id`、`status`、`target_id`、`task_id` | `HyperBackup/backup.js`、`HyperBackup/backupwidget.js`、`HyperBackup/common.js` |
| `SYNO.Backup.Version` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1,v2)、`list_folder` (v1)、`rotate` (v1) | `limit`、`apiClass`、`getBaseParams`、`loadAfterRender`、`methodVersionMap`、`owner`、`summary` | `modify`、`name`、`status`、`timestamp`、`total`、`version_id`、`version_info_list`、`code`、`errors` | `HyperBackup/backup.js`、`HyperBackup/common.js` |
| `SYNO.Backup.Version.History` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Lunbackup` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
