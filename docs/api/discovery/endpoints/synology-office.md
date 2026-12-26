# Synology Office 内部 API

Synology Office（文档、表格与演示文稿）的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="synology-office-internal"></a>
## Synology Office 文档、表格、演示文稿协作与导出内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `synology-office-internal` |
| 项目组件标识 | `synology-office` |
| 所属范围 | Synology Office |
| 能力名称 | Synology Office 文档/表格/演示文稿在线协作、批注、修订历史、导入导出与加密文档接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（49 个 API；33 个已提取方法候选、22 个含参数候选、18 个含响应字段/骨架，其中 11 个完成脱敏只读响应骨架核验，16 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Office.Dictionary` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`set` (v1) | `add_words`、`remove_words` | `read-verified`（`list` v1）：`{"words":"array"}`；静态补充：`words` | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js` |
| `SYNO.Office.Doc.Snapshot` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Export` | `v1` / `entry.cgi` (JSON) | `download` (v1) | `filename`、`onError` | `component`、`window`、`overwrite` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.File` | `v1` / `entry.cgi` (JSON) | `extract` (v1) | `link_id` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Group` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Import` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`convert` (v1)、`download` (v1)、`start` (v1)、`status` (v1)、`stop` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Info` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"ai_feedback_url":"null","gids":["number"],"is_manager":"boolean","is_user_event_enabled":"boolean","mobile_compatibility":{"major":"string","minor":"string"},"schema_doc"...`；静态补充：`gids`、`uid` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Info.Constants` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"sheet_max_cell_count":"number","sheet_pivot_table_enabled":"boolean"}` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Locale` | `v1` / `entry.cgi` (JSON) | `get_default` (v1)、`list` (v1)、`list_currency` (v1)、`list_datetime` (v1) | `locale` | `read-verified`（`list` v1）：`{"locales":["array"],"offset":"number","total":"number"}`；静态补充：`default`、`locales`、`currencies`、`locale`、`name`、`symbol` | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js`、`Spreadsheet/dist/ui.presentation.js` |
| `SYNO.Office.Log` | `v1` / `entry.cgi` (JSON) | `create` (v1) | `event`、`msg`、`ntype`、`object_id` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Metrics` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Node` | `v1–v2` / `entry.cgi` (JSON) | `copy` (v1,v2)、`create` (v1)、`get` (v1)、`set` (v1) | `password`、`commit_msg`、`content`、`encrypt`、`path`、`tab_color`、`tab_name` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Node.Attachment` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`get` (v1)、`grant`、`list` (v1) | `file_id`、`object_id`、`allow_api`、`allow_methods` | `tid` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Node.Delete` | `v1` / `entry.cgi` (JSON) | `start` (v1)、`stop` (v1) | `task_id_postfix` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Node.Encrypt` | `v1` / `entry.cgi` (JSON) | `check` (v1) | `password`、`path` | `permanent_link` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Node.Owner` | `v1` / `entry.cgi` (JSON) | `set` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Node.Version` | `v1` / `entry.cgi` (JSON) | `download` (v1)、`list` (v1)、`rename` (v1)、`restore` (v1)、`search` (v1)、`start` (v1)、`upload` (v1)、`upload_from_dsm` (v1) | `sort_direction` | `versions` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Notification` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.OFile` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Permission` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Permission.User` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Presentation.Snapshot` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Resource` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Setting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`make` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"ai_helper_languages":"array","ai_translator_language":"string","default_locale":"string","focus_mode":{},"formatting_marks":{},"formula_panel_expanded":"boolean","formula...`；静态补充：`has_fail`、`result` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Setting.Font` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`list` (v1) | `fonts` | `read-verified`（`list` v1）：`{"<key>":{}}` | `Spreadsheet/dist/ui.drive_admin_console.js` |
| `SYNO.Office.Setting.Person` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Setting.System` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `history_prune` | `read-verified`（`get` v1）：`{"history_prune":"boolean"}` | `Spreadsheet/dist/ui.drive_admin_console.js` |
| `SYNO.Office.Setting.UI` | `v1` / `entry.cgi` (JSON) | `download` (v1)、`get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Shard` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Def` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Framework` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Info` | `v1` / `entry.cgi` (JSON) | `auth` (v1)、`get` (v1) | `additional`、`sharing_link` | `read-verified`（`get` v1）：`{}` (空对象) | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Shard.JSConfig` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Session` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Token` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Shard.Type` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Office.Sheet.MruFc` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | `fc` | `read-verified`（`list` v1）：`"array"` | `Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Sheet.Snapshot` | `v1–v2` / `entry.cgi` (JSON) | `copy_images` (v1)、`get` (v1) | `file_ids`、`object_id`、`sharing_token`、`to_object_id`、`to_password` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Sheet.Snapshot.History` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `object_id`、`ver` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Snapshot` | `v1–v4` / `entry.cgi` (JSON) | `create` (v2,v3)、`get` (v2,v3) | `link_id` | `content`、`object_id`、`json`、`main`、`ok`、`theme_data` | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Template` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`get_base_url` (v1)、`list` (v1)、`make` (v1)、`publish` (v1)、`request` (v1)、`save` (v1)、`set` (v1) | `acl`、`atime`、`isUpload`、`link_id`、`owner`、`sort_order`、`thumb` | `read-verified`（`list` v1）：`{"items":["object"],"offset":"number","total":"number"}`；静态补充：`link_id`、`params` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Template.Permission` | `v1` / `entry.cgi` (JSON) | `save` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Template.Sharing.Group` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`request` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"group":"array"}` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Template.Thumb` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js`、`Spreadsheet/dist/ui.presentation.js` |
| `SYNO.Office.Theme` | `v1` / `entry.cgi` (JSON) | `apply` (v1)、`list` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `params` | `Spreadsheet/dist/ui.basic_app.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.drive.js` |
| `SYNO.Office.Theme.Thumb` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `id`、`ntype`、`retina` | `theme_data` | `Spreadsheet/dist/ui.presentation.js` |
| `SYNO.Office.UserStatistics.Event` | `v1` / `entry.cgi` (JSON) | `create` (v1) | `events` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.Office.Video` | `v1` / `entry.cgi` (JSON) | `download` (v1) | `path` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.presentation.js` |
| `SYNO.Office.Video.Thumb` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `path` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.presentation.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
