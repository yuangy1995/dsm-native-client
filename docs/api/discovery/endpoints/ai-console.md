# Synology AI Console 内部 API

Synology AI Console 的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="ai-console-internal"></a>
## Synology AI Console 模型接入、权限、配额与审计内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `ai-console-internal` |
| 项目组件标识 | `ai-console` |
| 所属范围 | Synology AI Console |
| 能力名称 | Synology AI Console 模型供应商凭据、用户/套件授权、调用配额、内容匿名化与审计日志接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（34 个 API；31 个已提取方法候选、24 个含参数候选、21 个含响应字段/骨架，其中 21 个完成脱敏只读响应骨架核验，3 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.AI.Activation` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"activated":"boolean","activation_time":"number","serial_number":"string"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.App.String` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AI.Completion` | `v1` / `entry.cgi` (JSON) | `create` (v1) | `namespace`、`parent_request_id`、`prompt`、`stream`、`thread_id`、`tool_choice`、`tool_results`、`vars` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.AI.Config` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`get` (v1) | `namespace` | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.AI.Deid.Matcher` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`list` (v1)、`validate` (v1) | `regex` | `read-verified`（`list` v1）：`{"matchers":["object"]}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Deid.Recognizer` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`edit` (v1)、`get` (v1)、`list` (v1)、`update` (v1)、`validate` (v1) | `statuses`、`regex` | `read-verified`（`list` v1）：`{"recognizers":["object"]}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Deid.Recognizer.Status` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`update` (v1) | `statuses` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Deid.Regex` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`validate` (v1) | `regex` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Deid.Status` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`update` (v1) | `statuses` | `read-verified`（`get` v1）：`{"enabled_recognizers_count":"number"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Metrics` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AI.Permission` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`enable` (v1)、`list` (v1) | `namespace`、`group`、`user` | `read-verified`（`list` v1）：`"array"` | `AIConsole/dist/bundle.iife.js`、`Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js` |
| `SYNO.AI.Policy.Application` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`download` (v1)、`enable` (v1)、`get` (v1)、`list` (v1)、`update` (v1) | `group`、`user`、`applications` | `read-verified`（`list` v1）：`{"applications":["object"]}`；静态补充：`can_run`、`free_mem_in_kb` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Presidio` | `v1` / `entry.cgi` (JSON) | `anonymize` (v1) | `content` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Presidio.Memory.Info` | `v1` / `entry.cgi` (JSON) | `cancel` (v1)、`get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"can_run":"boolean","free_mem_in_kb":"number"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Presidio.Setting` | `v1` / `entry.cgi` (JSON) | `cancel` (v1)、`enable` (v1)、`get` (v1)、`list` (v1)、`set` (v1)、`update` (v1) | `enable`、`languages` | `read-verified`（`get` v1）：`{"settings":{"dan":"number","enu":"number","fre":"number","ger":"number","ita":"number","jpn":"number","krn":"number","nld":"number","nor":"number","plk":"number","ptg":"nu...`；静态补充：`progress`、`status` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Presidio.Status` | `v1` / `entry.cgi` (JSON) | `anonymize` (v1)、`get` (v1) | `content` | `read-verified`（`get` v1）：`{"progress":"number","status":"number"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Proxy.Provider` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`delete` (v1)、`list` (v1)、`rename` (v1)、`update` (v1)、`validate` (v1) | `ids`、`use_tool`、`id`、`name` | `read-verified`（`list` v1）：`{"providers":"array"}`；静态补充：`id` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Proxy.Provider.Azure.Deployment` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`validate` (v1) | `api_key`、`endpoint`、`id`、`use_tool`、`ids` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Proxy.Provider.Bedrock.Model` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `api_key`、`endpoint`、`id`、`use_tool` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Proxy.Provider.OpenAICompat.Model` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `api_key`、`base_url`、`id`、`secret_key` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Resource.Config` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"AIConsole":{"app-id":"string","templates":"array","user-prompts":"array","version":"number"},"Spreadsheet":{"app-id":"string","system-prompts":"array","templates":"array"...` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Admin.Log` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `filter_options`、`action`、`end_time`、`start_time` | `read-verified`（`list` v1）：`{"logs":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Admin.Log.User` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"users":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`download` (v1)、`get` (v1)、`list` (v1) | `group`、`user`、`limit`、`offset` | `read-verified`（`list` v1）：`{"logs":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.APIIntegration` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"api_integrations":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.Action` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"actions":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.Count` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `filter_options` | `read-verified`（`get` v1）：`{"count":"number"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.Image` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `id` | 静态调用未提取显式字段（待实机观察） | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.RetentionRate` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AI.Statistics.Request.Log.Setting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`set` (v1) | `end_time`、`filter_options`、`start_time` | `read-verified`（`get` v1）：`{"max_size":"number","retention_days":"number","save_content_output":"boolean"}`；静态补充：`max_size`、`retention_days`、`save_content_output` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.Tokens` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `filter_options` | `read-verified`（`get` v1）：`{"total_tokens":"number"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Statistics.Request.Log.User` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`set` (v1) | `setting` | `read-verified`（`list` v1）：`{"users":"array"}` | `AIConsole/dist/bundle.iife.js` |
| `SYNO.AI.Thread` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `Spreadsheet/dist/ui.doc.js`、`Spreadsheet/dist/ui.presentation.js`、`Spreadsheet/dist/ui.sheet.js` |
| `SYNO.AI.Welcome.Wizard` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `activated`、`auth_token` | `read-verified`（`get` v1）：`{"type":"number"}`；静态补充：`activated` | `AIConsole/dist/bundle.iife.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
