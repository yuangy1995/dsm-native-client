# Download Station

分类：优先使用 7 个官方公开 `SYNO.DownloadStation.*` API（走 `DownloadStation/*.cgi`、`requestFormat = form`）；在对应公开能力不可用时回退 4 个内部 `SYNO.DownloadStation2.*` API，结束做种专用 `SYNO.DownloadStation2.Task.Complete`（共 5 个内部接口，走 `entry.cgi`、`requestFormat = JSON`）。

主实现：[DsmServiceManagementRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmServiceManagementRepository.swift)；领域模型：[ServiceManagement.swift](../../../apple/Packages/DsmCore/Sources/ServiceManagement.swift)。先遵循[通用标准](common.md)，合成编码样例见[下载管理请求快照](requests.md#download-station)。

## 1. 全量 12 个 Download Station API 能力清单（DSM 7.2.1 实测核验）

| API 名称 | 实测版本 | macOS 选择/固定版本 | 实测路径 | 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.DownloadStation.Info` | `1...2` | 优先 `2`（仅 `1` 时禁用默认目录编辑） | `DownloadStation/info.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.Statistic` | `1...1` | `1` | `DownloadStation/statistic.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.Schedule` | `1...1` | `1` | `DownloadStation/schedule.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.Task` | `1...3` | `list/getinfo/delete`: `1`、`edit`: 固定 `2`、`create(uri)`: 固定 `3` | `DownloadStation/task.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.BTSearch` | `1...1` | `1` | `DownloadStation/btsearch.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.RSS.Site` | `1...1` | `1` | `DownloadStation/RSSsite.cgi` | `form` | 公开 / `read-verified` |
| `SYNO.DownloadStation.RSS.Feed` | `1...1` | `1` | `DownloadStation/RSSfeed.cgi` | `form` | 公开 / `official-doc` |
| `SYNO.DownloadStation2.Task` | `1...2` | `1...2`（仅公开不可用时备用） | `entry.cgi` | `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.DownloadStation2.Task.Complete` | `1...1` | `1`（结束做种专用） | `entry.cgi` | `JSON` | 内部 / `static`（待真实 NAS 写验收） |
| `SYNO.DownloadStation2.Task.Statistic` | `1...1` | `1`（备用） | `entry.cgi` | `JSON` | 内部 / `read-verified` |
| `SYNO.DownloadStation2.Settings.Location` | `1...1` | `1`（备用） | `entry.cgi` | `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.DownloadStation2.RSS.Feed` | `1...1` | `1`（备用） | `entry.cgi` | `JSON` | 内部 / `static` |

## 2. 只读接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值核心 JSON 结构与容错规则 |
| --- | --- | --- | --- |
| 服务信息 | `DownloadStation.Info` / `getinfo` / `1...2` | 无 | `{ is_manager: bool, version: int, version_string: string }` |
| 全局设置 | `DownloadStation.Info` / `getconfig` / `1...2` | 无 | `{ bt_max_download: int, bt_max_upload: int, default_destination: string, emule_default_destination: string, emule_enabled: bool, emule_max_download: int, emule_max_upload: int, ftp_max_download: int, http_max_download: int, nzb_max_download: int, unzip_service_enabled: bool }` |
| 速度统计 | `DownloadStation.Statistic` / `getinfo` / `1` | 无 | `{ speed_download: int, speed_upload: int, emule_speed_download: int, emule_speed_upload: int }`（字节/秒；允许数字字符串/空值容错） |
| 计划开关 | `DownloadStation.Schedule` / `getconfig` / `1` | 无 | `{ enabled: bool, emule_enabled: bool }` |
| 任务列表（公开） | `DownloadStation.Task` / `list` / `1` | `offset: int`, `limit: int`（快照 1000 / 完整目录每页 500）, `additional: "detail,transfer"`（逗号分隔字符串！） | `{ offset: int, total: int, tasks: [{ id: string, title: string, size: int64, status: string, type: string, username: string, additional: { detail: {...}, transfer: { size_downloaded, size_uploaded, speed_download, speed_upload } } }] }` |
| 单项任务详情 | `DownloadStation.Task` / `getinfo` / `1` | `id: string`, `additional: "detail,transfer,file,tracker,peer"` | `{ tasks: [TaskPayload] }`（含 `file/tracker/peer`）；文件名不视作 NAS 绝对路径 |
| 任务列表（内部备用） | `DownloadStation2.Task` / `list` / `2` | `offset: int`, `limit: int`, `type: []`, `type_inverse: true`（全类型筛选推荐写法，枚举未知类型会返回 `120`）, `additional: ["detail","transfer"]`（JSON 数组！） | `{ offset: int, total: int, task: [{ id: string, title: string, size: int64, status: int, type: string, username: string, additional: { detail, transfer } }] }` — **注意列表键为单数 `task`，且 `status` 为整数**（官方 `download.js` `TASK_STATUS_INT`：`1`=waiting、`2`=downloading、`3`=paused、`4`=finishing、`5`=finished、`6`=hash_checking、`7`=pre_seeding、`8`=seeding、`9`=filehosting_waiting、`10`=extracting、`11`=preprocessing、`12`=preprocesspass、`13`=downloaded、`14`=postprocessing、`15`=captcha_needed、`>=101`=error 含 `101` error/`102` broken_link/`103` dest_not_exist/`108`..`112` 超限）！详见[备用接口记录](../discovery/endpoints/download-station2-fallback.md) |
| 速度统计与默认位置（内部备用） | `DownloadStation2.Task.Statistic` / `get` / `1`、`Settings.Location` / `get` / `1` | 无 | `Statistic.get`→`{ download_rate: int, upload_rate: int }`（**字段名与公开接口 `speed_download`/`speed_upload` 不同**）；`Settings.Location.get`→`{ default_destination, enable_torrent_nzb_watch, enable_delete_torrent_nzb_watch, torrent_nzb_watch_folder }` |
| RSS 站点与条目 | `DownloadStation.RSS.Site` / `list` v1、`RSS.Feed` / `list` v1 | `Site`: `offset, limit`；`Feed`: **`id: int\|string`（必填）**, `offset, limit` | `Site` 仅接受 `sites` 或 `site` 容器（`is_updating: bool`）；`Feed` 大小为十进制字节字符串 |
| BT 搜索选项与结果 | `DownloadStation.BTSearch` / `getModule`, `getCategory`, `list` / `1` | `list`: `taskid, offset, limit, sort_by, sort_direction, filter_category, filter_title` | `getModule`→`{ modules: [{ id, title, enabled }] }`；无 BT 搜索分类/任务时 `getCategory` 实测返回 `403`；仅操作当前 `taskid`，结束后须调 `clean` |

## 3. 写操作接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 链接创建任务 | `DownloadStation.Task` / `create` / 固定 `3` | `uri: string`, 可选 `destination: string`（去掉首个 `/` 后的共享相对路径；默认目录时省略） | 不得降级 v1/v2 静默丢失 `destination`；未知回执禁止重发制造重复任务 |
| 种子/文件创建任务 | `DownloadStation.Task` / `create` / `1...2`（multipart） | `.torrent/.nzb/.txt` 二进制 `file`、可选 `destination`、可选 `unzip_password`（仅当次内存发送，原值保留空格、拒绝换行/空字符） | 上传成功不等于下载完成；目录与密码不写入持久化恢复记录 |
| 暂停 / 继续任务 | `DownloadStation.Task` / `pause` & `resume` / `1` | `id: string`（逗号分隔） | 返回 `[{ id: string, error: int }]`；逐项校验回执并回读状态 |
| 编辑保存位置 | `DownloadStation.Task` / `edit` / 固定 `2` | `id: string`, `destination: string` | 要求同时具备 `list` v1 与 `edit` v2；返回须含唯一同 ID `error == 0`，随后回读目标位置确认 |
| 删除任务 / 移出未完成文件 | `DownloadStation.Task` / `delete` / `1` | `id: string`, `force_complete: bool` | **`force_complete` 不是删除下载数据，也不用于结束做种**：`false` 移除任务，`true` 请求把未完成文件移入目标目录。须逐项核对 `error` 并回读完整列表确认任务消失 |
| 结束做种 | `DownloadStation2.Task.Complete` / `start`, `status`, `stop` / 固定 `1` | `start`: `id: string[]`（JSON 数组）；`status`、`stop`: `task_id: string`（按 `JSON` 格式编码） | 三步异步流程：`start` 获取 `task_id` → 轮询 `status` 至 `finish == true` → 无论成功/失败/超时均调 `stop` 清理句柄。前置要求任务处于 `seeding`（`8`）且已下载字节 `> 0`；提交前须弹用户确认框并防重锁定，写后回读列表核实变为 `finished`（`5`）。证据等级 `static`（待真实 NAS 写验收） |
| 刷新 RSS 站点 | `DownloadStation.RSS.Site` / `refresh` / `1` | `id: int\|string` | 仅触发站点刷新 |
| BT 搜索启停 | `DownloadStation.BTSearch` / `start`, `clean` / `1` | `start`: `keyword`, `module`；`clean`: `taskid` | `start`→`{ taskid }`；离开或取消时清理当前 `taskid` |
| 保存下载与计划设置 | `DownloadStation.Info` / `setserverconfig` / `2`（或 `1`）、`Schedule` / `setconfig` / `1` | 差量传递 `bt_max_download`, `bt_max_upload`, `http_max_download`, `default_destination`（仅 v2）, `emule_enabled`, `unzip_service_enabled`；计划传 `enabled`, `emule_enabled` | 需管理员权限，写前核对原值，写后分区回读验证 |
