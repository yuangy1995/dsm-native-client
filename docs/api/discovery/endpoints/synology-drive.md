# Synology Drive 内部 API

Synology Drive 与 ShareSync 的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="synology-drive-internal"></a>
## Synology Drive 文件同步、团队文件夹、共享、版本与 ShareSync 内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `synology-drive-internal` |
| 项目组件标识 | `synology-drive` |
| 所属范围 | Synology Drive |
| 能力名称 | Synology Drive 文件浏览、团队文件夹、共享链接、标签、版本历史、管理控制台与 ShareSync 同步接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（55 个 API；36 个已提取方法候选、22 个含参数候选、25 个含响应字段/骨架，其中 21 个完成脱敏只读响应骨架核验，19 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.SynologyDrive` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Activation` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `activate`、`activated`、`activation_code`、`request_id` | `read-verified`（`get` v1）：`{"activated":"boolean","activation_time":"number","serial_number":"string"}`；静态补充：`activated` | `SynologyDrive/admin_bundle.js` |
| `SYNO.SynologyDrive.AdvanceSharing` | `v1` / `entry.cgi` (JSON) | `auth` (v1)、`create` (v1)、`delete` (v1)、`get` (v1)、`get_migrate_index_home_config` (v1)、`list` (v1)、`list_backup_tasks` (v1)、`update` (v1) | `path` | `base_url`、`code` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.AdvanceSharing.Public` | `v1` / `entry.cgi` (JSON) | `auth` (v1)、`empty` (v1) | `path`、`sharing_link` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.SynologyDrive.AppIntegration` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Authentication` | `v1–v3` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Config` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Connection` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.DBUsage` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`start` (v1)、`status` (v1)、`stop` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"database_size":"number","office_size":"number","repo_size":"number","update_time":"number"}` | `SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.DSM` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`update` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{}` (空对象) | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Dashboard` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Files` | `v1–v10` / `entry.cgi` (JSON) | `bind` (v1,v2,v6)、`convert_office` (v1,v2,v6)、`copy` (v1,v2,v3)、`create` (v1,v2,v6)、`create_link` (v1,v2,v3)、`delete` (v1,v2,v3)、`download` (v1,v2)、`extract` (v1,v2)、`get` (v1,v2,v3,v6)、`get_base_url` (v1,v2,v3)、`get_metadata` (v1,v2,v6)、`get_thumbnail` (v1,v2,v6)、`label` (v1,v2)、`list` (v1,v2,v3) 等（共 33 项） | `conflict_action`、`mute`、`path`、`uploadAttr`、`c2_offload`、`download_type`、`files`、`force_download`、`is_preview`、`json_error`、`task_id`、`link_id`、`sort_by`、`sort_direction` 等 | `code`、`file_id`、`chunks`、`file`、`tmp_newly_created` | `Chat/synochat-common.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js` |
| `SYNO.SynologyDrive.HybridShare.Privilege` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`update` (v1) | `limit`、`offset`、`onRequestAPI`、`share_name`、`settings` | `read-verified`（`list` v1）：`{"enabled_count":"number","list":["object"],"offset":"number","quota":"number","total":"number"}`；静态补充：`enabled`、`enabled_count`、`id`、`list`、`markInvalid`、`name` | `SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.Index` | `v1` / `entry.cgi` (JSON) | `get_native_client_status` (v1)、`set_native_client_index_pause` (v1) | `pause_duration` | `read-verified`（`get_native_client_status` v1）：`{"num_of_event":"number","time_to_resume":"number"}`；静态补充：`code` | `SynologyDrive/desktop_index_tray.js` |
| `SYNO.SynologyDrive.Info` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1,v2)、`delete` (v1,v2)、`get` (v1,v2)、`list` (v1,v2)、`quota` (v1,v2)、`update` (v1,v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`quota` v2）：`{"share_list":["object"]}` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.KeyManagement` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Labels` | `v1–v2` / `entry.cgi` (JSON) | `bind` (v1,v2)、`convert_office` (v1,v2)、`create` (v1,v2)、`delete` (v1,v2)、`get` (v1,v2)、`get_metadata` (v1,v2)、`get_thumbnail` (v1,v2)、`label` (v1,v2)、`list` (v1,v2)、`list_members` (v1)、`update` (v1,v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"items":"array","total":"number"}`；静态补充：`items`、`share_list` | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.SynologyDrive.Log` | `v1` / `entry.cgi` (JSON) | `export` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.Metrics` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Metrics.Token` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Migration` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Migration.UserHome` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Mobile.Notification` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Node` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Node.Delete` | `v1` / `entry.cgi` (JSON) | `start` (v1)、`status` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`status` v1）：`{"current":"number","total":"number"}` | `SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.Node.Download` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Node.Restore` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Notifications` | `v1–v2` / `entry.cgi` (JSON) | `bind` (v1,v2)、`create` (v1,v2)、`delete` (v1,v2)、`get` (v1,v2)、`label` (v1,v2)、`list` (v1,v2)、`update` (v1,v2) | `content` | `read-verified`（`list` v1）：`{"items":"array","total":"number"}` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Office` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`status` (v1)、`sync_to_device` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`status` v1）：`{"migration":"boolean","start":"boolean"}` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Photos` | `v1–v3` / `entry.cgi` (JSON) | `get` (v1)、`get_metadata` (v1)、`get_thumbnail` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Privilege` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `id` | `read-verified`（`list` v1）：`{"offset":"number","total":"number","users":["object"]}`；静态补充：`total`、`users` | `SynologyDrive/cloudstation_explorer.js` |
| `SYNO.SynologyDrive.Profiles` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.Revisions` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1,v2)、`download` (v1,v2)、`list` (v1,v2)、`restore` (v1,v2)、`upload` (v1,v2)、`upload_from_dsm` (v1,v2) | `download_type`、`files`、`force_download` | `conflict_action`、`result` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.SCIM.Photo` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `retina`、`size`、`uid`、`user` | `share_list`、`users` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.SCIM.User` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1) | `limit`、`offset`、`path`、`query` | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Services.DocumentViewer` | `v1` / `entry.cgi` (JSON) | `create` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Services.SynologyChat` | `v1` / `entry.cgi` (JSON) | `bind` (v1)、`convert_office` (v1)、`create` (v1)、`delete` (v1)、`get` (v1)、`get_metadata` (v1)、`get_thumbnail` (v1)、`list` (v1)、`update` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Services.VideoStation` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`get` (v1)、`get_metadata` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Settings` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1,v2)、`delete` (v1,v2)、`get` (v1,v2)、`get_schedule` (v1,v2)、`label` (v1,v2)、`list` (v1,v2)、`list_targets` (v2)、`quota` (v1,v2)、`set` (v1,v2)、`set_schedule` (v1,v2)、`update` (v1,v2) | `content_type`、`domain_name`、`limit`、`offset`、`substr`、`db_volume`、`default_displayname`、`default_enable_full_content_indexing`、`enable_c2share_offload`、`enable_non_admin_user_sync`、`enable_vmtouch`、`enabled`、`vmtouch_reserve_mem`、`enable_sharing_link_customization` 等 | `read-verified`（`list` v1）：`{"default_displayname":"string","default_enable_full_content_indexing":"boolean","enable_c2share_offload":"boolean","enable_normal_user_sharing":"boolean","enable_public_sh...`；静态补充：`content_type`、`display`、`index`、`list`、`total`、`value` | `Chat/synochat-common.js`、`SynologyDrive-Drive/synodrive_common.js`、`SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.Shard` | `v1` / `entry.cgi` (JSON) | `init` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/public_share.js` |
| `SYNO.SynologyDrive.Share` | `v1–v2` / `entry.cgi` (JSON) | `get_migrate_index_home_config` (v1)、`list_backup_tasks` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Share.Priv` | `v1` / `entry.cgi` (JSON) | `download` (v1)、`list` (v1)、`search` (v1) | `additional`、`attributes`、`limit`、`offset`、`query` | `read-verified`（`list` v1）：`{"list":["object"],"offset":"number","total":"number"}` | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.SynologyDrive.Sharing` | `v1–v2` / `entry.cgi` (JSON) | `copy` (v1,v2)、`create` (v1)、`create_link` (v1,v2)、`delete` (v1,v2)、`get` (v1,v2)、`get_base_url` (v1,v2)、`list` (v1,v2)、`list_labelled` (v1,v2)、`list_starred` (v1,v2)、`move` (v1,v2)、`recent` (v1,v2)、`set` (v1,v2)、`shared_with_me` (v1,v2)、`shared_with_others` (v1,v2) 等（共 17 项） | `path` | `read-verified`（`get_base_url` v2）：`{"base_url":"string"}`；静态补充：`bottom`、`stack`、`base_url`、`acl`、`group`、`id` | `Chat/synochat-common.js`、`Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js` |
| `SYNO.SynologyDrive.Sharing.Report` | `v1` / `entry.cgi` (JSON) | `list_target` (v1)、`start` (v1)、`status` (v1)、`stop` (v1) | `path`、`files`、`format`、`save_path` | `read-verified`（`status` v1）：`{"status":"string"}`；静态补充：`code`、`items`、`task_id` | `SynologyDrive/cloudstation.js` |
| `SYNO.SynologyDrive.Statistics` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDrive.String` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`status` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Tasks` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`list` (v1)、`quota` (v1)、`search` (v1)、`update` (v1) | `task_id` | `read-verified`（`list` v1）：`{"items":"array","total":"number"}` | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.TeamFolders` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1)、`list_ancestor` (v1)、`list_members` (v1)、`list_starred` (v1)、`restore` (v1) | `sort_by`、`sort_direction` | `read-verified`（`list` v1）：`{"items":"array","total":"number"}` | `SynologyDrive-Drive/synodrive_common.js`、`SynologyDrive/admin_bundle.js` |
| `SYNO.SynologyDrive.Trash` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1,v2)、`download` (v1,v2)、`empty` (v1)、`get` (v1)、`list` (v1,v2)、`list_ancestor` (v1,v2)、`list_members` (v1,v2)、`restore` (v1,v2) | `path` | 静态调用未提取显式字段（待实机观察） | `SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Users` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get` (v1)、`label` (v1)、`list` (v1)、`update` (v1) | `search` | `read-verified`（`get` v1）：`{"archive_codepage":"string","displayname_result":"string","displayname_setting":"string","enable_chat_notification":"boolean","enable_email_notification":"boolean","enable...`；静态补充：`name` | `SynologyDrive-Drive/drive_bundle.js`、`SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.SynologyDrive.Webhooks` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SynologyDriveShareSync.Config` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list_syncfolder` (v1)、`set` (v1) | `conflict_policy`、`conn_id`、`rename_conflict`、`repo_loc`、`sess_id`、`synchronization_mode` | `read-verified`（`get` v1）：`{"conflict_policy":"string","rename_conflict":"boolean","repo_loc":"string","synchronization_mode":"string"}` | `SynologyDrive-ShareSync/core.js` |
| `SYNO.SynologyDriveShareSync.Connection` | `v1` / `entry.cgi` (JSON) | `auth` (v1)、`create` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`pause` (v1)、`resume` (v1)、`set` (v1)、`test` (v1)、`unlink` (v1) | `address`、`assume_connection_exist`、`c_mode`、`do_verify_ssl`、`domain_name`、`otp`、`password`、`proxy_ip`、`proxy_password`、`proxy_port`、`proxy_username`、`server_ip`、`server_name`、`server_port` 等 | `read-verified`（`list` v1）：`{"conn":"array","is_pause":"boolean","total":"number"}`；静态补充：`conn`、`id`、`newest_change`、`total`、`update_count`、`result` | `SynologyDrive-ShareSync/app.js`、`SynologyDrive-ShareSync/app_tray.js`、`SynologyDrive-ShareSync/core.js` |
| `SYNO.SynologyDriveShareSync.Session` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`disable` (v1)、`enable` (v1)、`get` (v1)、`list` (v1)、`list_subfolder` (v1)、`list_sync_history` (v1)、`list_syncfolder` (v1)、`refresh` (v1)、`set` (v1)、`test` (v1) | `address`、`assume_connection_exist`、`sess_id`、`sess_list`、`use_ssl`、`conflict_policy`、`conn_id`、`rename_conflict`、`repo_loc`、`synchronization_mode`、`dir`、`limit`、`offset`、`paramNames` 等 | `read-verified`（`list_subfolder` v1）：`{"children":"array"}`；静态补充：`filtered_paths`、`has_fail`、`result`、`user_is_admin`、`ver_build_no`、`session` | `SynologyDrive-ShareSync/app.js`、`SynologyDrive-ShareSync/app_tray.js`、`SynologyDrive-ShareSync/core.js` |
| `SYNO.SynologyDriveShareSync.Session.Set` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SynologyDrive-ShareSync/core.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
