# Universal Search 与媒体服务内部 API

Universal Search、Media Server、Advanced Media Extensions 与视频/WebRTC 组件的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="media-and-playback-internal"></a>
## Media Server、Advanced Media Extensions、视频播放与 WebRTC 内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `media-and-playback-internal` |
| 项目组件标识 | `media-services` |
| 所属范围 | 媒体服务与播放组件 |
| 能力名称 | Media Server DLNA/DMA 设置、Advanced Media Extensions 编解码许可、视频播放与 WebRTC 信令接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（14 个 API；12 个已提取方法候选、8 个含参数候选、8 个含响应字段/骨架，其中 4 个完成脱敏只读响应骨架核验，2 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.AME.Config` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AME.License` | `v1` / `entry.cgi` (JSON) | `activate_free_license` (v1)、`check` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `CodecPack/CodecPackVueBundle.js` |
| `SYNO.AME.Pack` | `v1` / `entry.cgi` (JSON) | `check_activation` (v1)、`get_info` (v1)、`get_plugin_app_id` (v1)、`manual_update` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get_info` v1）：`{"current_version":"string","download_progress":{"download_size_now":"number","download_size_total":"number"},"has_aac":"boolean","has_hevc":"boolean","install_progress":{"...` | `CodecPack/CodecPackVueBundle.js` |
| `SYNO.AME.Payment` | `v1` / `entry.cgi` (JSON) | `get_myds_info` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get_myds_info` v1）：`{"auth_key":"string","ds_build":"string","ds_major":"string","ds_minor":"string","ds_timezone":"string","ds_token":"string","ds_unique":"string","licenseType":"string","myd...` | `CodecPack/CodecPackVueBundle.js` |
| `SYNO.MediaServer.ClientList` | `v1` / `entry.cgi` (JSON) | `clear_client` (v1)、`list_client` (v1)、`list_profile` (v1)、`save_client` (v1) | `modifiedInfo` | `read-verified`（`list_profile` v1）：`{"ProfileList":["object"]}`；静态补充：`macAddr`、`profileName`、`isAccess` | `MediaServer/dms.js` |
| `SYNO.MediaServer.IndexedFolder` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `media_type` | 静态调用未提取显式字段（待实机观察） | `MediaServer/dms.js` |
| `SYNO.MediaServer.Log` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`download` (v1)、`get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"dmslog":"boolean"}` | `MediaServer/dms.js` |
| `SYNO.MediaServer.Menu` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `MediaServer/dms.js` |
| `SYNO.MediaServer.Setting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `section` | `findField` | `MediaServer/dms.js` |
| `SYNO.MediaServer.VideoCollection` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `exposed_collections` | `code`、`exp`、`exposed`、`id`、`collections` | `MediaServer/dms.js` |
| `SYNO.VideoPlayer.Subtitle` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `path`、`responseFormat` | `file_id`、`path` | `modules/VideoPlayer2/VideoPlayer2.js` |
| `SYNO.VideoPlayer.SynologyDrive.Subtitle` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `path`、`responseFormat` | `file_id`、`path` | `modules/VideoPlayer2/VideoPlayer2.js` |
| `SYNO.WebRTC.Proxy` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`signal` (v1) | `sid` | 静态调用未提取显式字段（待实机观察） | `SynologyPhotos/react_bundle.js` |
| `SYNO.WebRTC.Proxy.Sharing` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`signal` (v1) | `sid` | 静态调用未提取显式字段（待实机观察） | `SynologyPhotos/react_bundle.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="universal-search-internal"></a>
## Universal Search 全文检索、索引任务与偏好内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `universal-search-internal` |
| 项目组件标识 | `universal-search` |
| 所属范围 | Universal Search |
| 能力名称 | Universal Search 文件与内容索引管理、搜索查询、缩略图预览与搜索偏好接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（17 个 API；15 个已提取方法候选、13 个含参数候选、8 个含响应字段/骨架，其中 7 个完成脱敏只读响应骨架核验，2 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Finder.AppIndexing.Search` | `v1` / `entry.cgi` (JSON) | `search` (v1)、`uisearch` (v1) | `lang`、`query`、`search_weight_list`、`weight` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Finder.Bookmark` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`del` (v1)、`get` (v1) | `name` | `read-verified`（`get` v1）：`{"bookmarks":"array","total":"number"}`；静态补充：`bookmarks`、`criteria`、`keyword`、`name` | `SynoFinder/Finder.js` |
| `SYNO.Finder.Elastic.SearchHistory` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1) | `id`、`limit`、`mapping`、`offset`、`sort_by`、`sort_direction` | `read-verified`（`get` v1）：`{"historys":"array","total":"number"}`；静态补充：`create_time`、`enabled`、`historys`、`id`、`keyword` | `SynoFinder/Finder.js` |
| `SYNO.Finder.Elastic.Spotlight` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Finder.Elastic.Term` | `v1` / `entry.cgi` (JSON) | `suggest` (v1) | `suggester`、`terms` | `suggestions` | `SynoFinder/Finder.js` |
| `SYNO.Finder.File` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `path` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.File.Cover` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `animate`、`full_path`、`size`、`path` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.File.Thumbnail` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `animate`、`full_path`、`size`、`path` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Folder` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`delete` (v1)、`list` (v1)、`list_group` (v1)、`reindex` (v1)、`stop_check` (v1)、`summary` (v1) | `clear`、`path`、`additional`、`direction`、`group`、`limit`、`offset`、`sortType`、`sort_by` | `read-verified`（`list` v1）：`{"folder":["object"],"offset":"number","total":"number"}`；静态补充：`asNaturalUCString`、`audio`、`document`、`folder`、`group`、`name` | `SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Highlight` | `v1` / `entry.cgi` (JSON) | `highlight` (v1) | `doc_id`、`highlight`、`keyword`、`num_fragments`、`offset` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Indicate` | `v1` / `entry.cgi` (JSON) | `indicate` (v1) | `criteria_list`、`keyword`、`search_weight_list` | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Search` | `v1` / `entry.cgi` (JSON) | `search` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Status` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`pause` (v1)、`resume` (v1) | `length` | `read-verified`（`get` v1）：`{"status":{"index":"string","term":"string"}}`；静态补充：`status` | `SynoFinder/FileIndexTask.js`、`SynoFinder/Finder.js` |
| `SYNO.Finder.FileIndexing.Term` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Finder.Preference` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`set` (v1) | `additional`、`direction`、`offset`、`sort_by` | `read-verified`（`get` v1）：`{"enable_history":"boolean","max_fragment_num":"number","max_history_num":"number"}`；静态补充：`folder`、`has_fail`、`hide_searchnow_index_prompt`、`result` | `SynoFinder/Finder.js` |
| `SYNO.Finder.Settings` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"db_reading_method":"string","display_vmtouch_option":"boolean","enable_cppjieba_dict":"boolean","enable_keyword_filter":"boolean","enable_mlock":"boolean","enable_preload...` | `SynoFinder/Finder.js` |
| `SYNO.Finder.UserGrp` | `v1` / `entry.cgi` (JSON) | `list_group` (v1)、`list_user` (v1) | `name_only` | `read-verified`（`list_user` v1）：`{"total":"number","users":["object"]}`；静态补充：`display`、`gid`、`groups`、`name`、`uid`、`users` | `SynoFinder/Finder.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
