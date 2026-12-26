# 文件、传输、分享、权限与远程连接（File Station）

分类：`SYNO.FileStation.Info / List / Thumb / Download / Upload / CheckPermission / CreateFolder / Rename / CopyMove / Delete / Search / DirSize / MD5 / Favorite / Compress / Extract / BackgroundTask / VirtualFolder` 及 `Sharing` 基础能力为官方公开 API；`Sharing` 高级分享、`Mount / Mount.List`、`VFS.*`、`Property / Property.ACLOwner`、`Core.ACL`、`Settings`、`UserGrp`、`Core.BandwidthControl`、`Core.Theme.*`、`Core.Directory.*` 为内部 API。

主实现：[DsmFileRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmFileRepository.swift) 及 `+Advanced/+ISO/+PendingChanges/+Permissions/+Settings/+ThemeImages/+VFS`；领域入口：[FileStation.swift](../../../apple/Packages/DsmCore/Sources/FileStation.swift)。先遵循[通用标准](common.md)，合成编码样例见[文件请求快照](requests.md#file-station)。

## 1. 全量 API 能力清单（35 项，经真实 DSM 7.2.1 核验）

| API 名称 | 实测版本区间 | macOS 选择/固定版本 | 路径 / 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- |
| `SYNO.FileStation.Info` | `1...2` | `1...2` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.List` | `1...2` | `1...2`（`getinfo` 固定 `2`） | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.Thumb` | `1...3` | `1...2` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.Download` | `1...2` | `1...2` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.Upload` | `2...3` | `1...2`（与服务端协商为 `2`） | `entry.cgi` / `JSON`（上传正文 `multipart/form-data`） | 公开 / `behavior-verified` |
| `SYNO.FileStation.CheckPermission` | `1...3` | `1...3` | `entry.cgi` / `JSON` | 公开 / `static` |
| `SYNO.FileStation.CreateFolder` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `behavior-verified` |
| `SYNO.FileStation.Rename` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `behavior-verified` |
| `SYNO.FileStation.CopyMove` | `1...3` | `1...3`（回收站恢复固定 `3`） | `entry.cgi` / `JSON` | 公开 / `behavior-verified` |
| `SYNO.FileStation.Delete` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `behavior-verified` |
| `SYNO.FileStation.Search` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开+内部正文 / `read-verified` |
| `SYNO.FileStation.DirSize` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `static` |
| `SYNO.FileStation.MD5` | `1...2` | `1...2` | `entry.cgi` / `JSON` | 公开 / `static` |
| `SYNO.FileStation.Favorite` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.Compress` | `1...3` | 固定 `3` | `entry.cgi` / `JSON` | 公开 / `static` |
| `SYNO.FileStation.Extract` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `static` |
| `SYNO.FileStation.BackgroundTask` | `1...3` | 固定 `3` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.VirtualFolder` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 公开 / `read-verified` |
| `SYNO.FileStation.Sharing` | `1...3` | 固定 `3` | `entry.cgi` / `JSON` | 公开+内部扩展 / `read-verified` |
| `SYNO.FileStation.Mount`、`SYNO.FileStation.Mount.List` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `static`（写） / `read-verified`（读） |
| `SYNO.FileStation.VFS.Protocol`、`SYNO.FileStation.VFS.Profile`、`SYNO.FileStation.VFS.Connection`、`SYNO.FileStation.VFS.User` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.FileStation.Property`、`SYNO.FileStation.Property.ACLOwner` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `static`（写） / `read-verified`（读） |
| `SYNO.Core.ACL` | `1...2` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.FileStation.Settings`、`SYNO.FileStation.UserGrp` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Core.BandwidthControl` | `1...2` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Core.Directory.LDAP`、`SYNO.Core.Directory.Domain` | `1...2` / `1...3` | `1` / `1`（`get_domain_list`: `2`） | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Core.Theme.FileSharingLogin`、`SYNO.Core.Theme.Image` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |

## 2. 只读接口规范（浏览、详情、缩略图、搜索、任务）

| 领域操作 | API / Method / Version | HTTP / 请求参数 | 返回值核心 JSON 结构与容错规则 |
| --- | --- | --- | --- |
| 服务信息 `getServiceInfo` | `FileStation.Info` / `get` / `1...2` | `POST`，无业务参数 | `{ is_manager: bool, hostname: string, support_sharing: bool, support_vfs: bool, support_file_request: bool, support_virtual: { enable_iso_mount: bool, enable_remote_mount: bool }, support_virtual_protocol: [string], enable_list_usergrp: bool, enable_send_email_attachment: bool, enable_view_google: bool, enable_view_microsoft: bool, items: [{ gid: int }], system_codepage: string, uid: int }` |
| 共享列表 `listShares` | `FileStation.List` / `list_share` / `1...2` | `POST`：`offset: int`, `limit: int`, `sort_by: "name"`, `sort_direction: "asc"\|"desc"`, `additional: ["real_path","size","owner","time","perm","mount_point_type","volume_status"]` | `{ offset: int, total: int, shares: [FilePayload] }`；共享根只按名称排序，不套目录类型过滤 |
| 目录列表 `listFolder` | `FileStation.List` / `list` / `1...2` | `POST`：`folder_path: string`, `offset: int`, `limit: int`, `sort_by`, `sort_direction`, `filetype: "all"\|"file"\|"dir"`, `additional: ["real_path","size","owner","time","perm","type","mount_point_type"]` | `{ offset: int, total: int, files: [FilePayload] }`；分页以 NAS 返回 `offset + files.count` 推进 |
| 详情 `getInfo` | `FileStation.List` / `getinfo` / `2` | `POST`：`path: string[]`, `additional: ["real_path","size","owner","time","perm","type","mount_point_type"]` | `{ files: [FilePayload] }`；缺失 `perm` 时保留未知，不当作可写 |
| 缩略图 `getThumbnail` | `FileStation.Thumb` / `get` / `1...3` | `POST`：`path: string`, `size: "small"\|"medium"\|"large"`, `rotate: 0` | **二进制图片**；须检查非 JSON 错误体及可解码性。DSM 对部分 `.heic/.heif/.hif` 不生成缩略图时，客户端须做受限本机兜底解码 |
| 写权限预检 `checkWritePermission` | `FileStation.CheckPermission` / `write` / `1...3` | `POST`：`path: string`, `filename: string`, `create_only: bool` | 空成功即表示允许；仅作前置提示，不替代最终写入结果检查 |
| 远程挂载目录 `listVirtualFolders` | `FileStation.VirtualFolder` / `list` / `2` | `POST`：`type: "cifs"\|"nfs"\|"iso"`, `offset: int`, `limit: int`, `additional: ["real_path","owner","time","perm","volume_status"]` | `{ offset: int, total: int, folders: [FilePayload] }`；按类型分别请求，单类失败不吞掉其他类 |
| 下载 / 流媒体 `download` | `FileStation.Download` / `download` / `1...2` | `GET`（凭据仅走 Header！）：`path: string[]`, `mode: "download"\|"open"`；流媒体附 `Range: bytes=start-end` | **二进制流**；支持 HTTP `206` 与 `Content-Range` 校验；多路径或目录由 NAS 实时打 ZIP 流，大小未知时从头下载 |
| 搜索（4 步异步） | `FileStation.Search` / `start`→`list`→`stop`→`clean` / `2` | `start`: `folder_path: string[]`, `pattern: string`, `recursive: bool`, `filetype`, 可选 `extension/owner/group/size_from/size_to/mtime_from/mtime_to`, 正文搜索加 `search_content: true, search_type: "advance"`；`list`: `taskid, offset, limit, additional`；`stop`/`clean`: `taskid` | `start`→`{ taskid: string }`；`list`→`{ finished: bool, offset: int, total: int, files: [FilePayload], has_not_index_share?: bool }`；正文搜索缺 `has_not_index_share` 不能伪称无结果，见[正文搜索记录](../discovery/endpoints/file-station.md#file-station-content-search) |
| 目录大小 `dirSize` | `FileStation.DirSize` / `start`→`status`→`stop` / `2` | `start`: `path: string[]`；`status`/`stop`: `taskid: string` | `start`→`{ taskid }`；`status`→`{ finished: bool, num_dir: int, num_file: int, total_size: int64 }` |
| 文件校验 `fileMD5` | `FileStation.MD5` / `start`→`status`→`stop` / `1...2` | `start`: `file_path: string`；`status`/`stop`: `taskid: string` | `start`→`{ taskid }`；`status`→`{ finished: bool, md5?: string }` |
| 收藏列表 `listFavorites` | `FileStation.Favorite` / `list` / `2` | `POST`：`offset: int`, `limit: int`（默认上限 5000） | `{ offset: int, total: int, favorites: [{ path: string, name: string, status: string }] }` |
| 后台任务 `listBackgroundTasks` | `FileStation.BackgroundTask` / `list` / `3` | `POST`：`offset: int`, `limit: int`, `sort_by`, `sort_direction`, 可选 `api_filter` | `{ offset: int, total: int, tasks: [{ taskid: string, api: string, method: string, finished: bool, progress: float, ... }] }` |
| 归档内容列表 `listArchive` | `FileStation.Extract` / `list` / `2` | `POST`：`file_path: string`, 可选 `password`, `codepage`, `sort_by`, `sort_direction`, `item_id: int` | `{ items: [{ itemid: int, name: string, path: string, is_dir: bool, size: int64, ... }] }`（官方字段表用 `itemid`、示例用 `item_id`，解码须同时兼容） |
| 分享链接列表 `listSharingLinks` | `FileStation.Sharing` / `list` / `3` | `POST`：`offset: int`, `limit: int` | `{ offset: int, total: int, links: [{ id: string, name: string, path: string, url: string, qrcode: string, isFolder: bool, has_password: bool, date_expired: string, date_available: string, expire_times: int, enable_upload: bool, limit_size: int, link_owner: string, uid: int, project_name: string, status: string, protect_type: string, protect_users: [], protect_groups: [], request_name: string, request_info: string, app: object }] }` |

### `FilePayload` 通用字段结构与容错解码

```json
{
  "name": "IMG_6326.HEIC",
  "path": "/photos/IMG_6326.HEIC",
  "isdir": false,
  "additional": {
    "real_path": "/volume1/photos/IMG_6326.HEIC",
    "size": 2457600,
    "type": "heic",
    "mount_point_type": "",
    "owner": { "user": "alice", "group": "users", "uid": 1026, "gid": 100 },
    "time": { "atime": 1700000000, "mtime": 1700000000, "ctime": 1700000000, "crtime": 1700000000 },
    "perm": {
      "posix": 755,
      "is_acl_mode": true,
      "acl": { "append": true, "del": true, "exec": true, "read": true, "write": true },
      "adv_right": { "disable_download": false, "disable_list": false, "disable_modify": false }
    }
  }
}
```

- `size`、`posix`（实测为原生整数如 `777`/`700`）、时间戳字段可能以整数或数字字符串返回，须做宽松解码。
- `mount_point_type` 实测对普通共享和普通目录返回精确空串 `""`，目录的 `additional.type` 实测亦返回空串 `""`；客户端须把 `""` 归一化为 `nil`（禁止将空串视作畸形响应），非空挂载类型（如 `cifs`/`nfs`/`iso`）原样保留。
- 支持图片/视频缩略图扩展名：`jpg, jpeg, png, gif, heic, heif, hif, webp, tif, tiff, bmp, mp4, m4v, mov, avi, mkv, webm, mpeg, mpg`。

## 3. 写操作接口规范（文件变更、传输、分享、归档）

| 业务操作 | API / Method / Version | 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 创建目录 | `FileStation.CreateFolder` / `create` / `2` | `folder_path: string[]`, `name: string[]`, `force_parent: bool` | `{ folders: [FilePayload] }`；拒绝相对路径，回读确认目标目录存在 |
| 重命名 | `FileStation.Rename` / `rename` / `2` | `path: string[]`, `name: string[]` | `{ files: [FilePayload] }`；回读确认新路径存在且旧路径消失 |
| 复制 / 移动（及回收站恢复） | `FileStation.CopyMove` / `start`→`status`→`stop` / `3`（或 `1...3`） | `start`: `path: string[]`, `dest_folder_path: string`, `overwrite: bool`, `remove_src: bool`, `accurate_progress: true`；`status`/`stop`: `taskid: string` | `start`→`{ taskid }`；`status`→`{ finished: bool, progress: float, processed_size, total, ... }`；恢复回收站固定 v3 且 `remove_src=true, overwrite=false` |
| 删除 / 移入回收站 | `FileStation.Delete` / `start`→`status`→`stop` / `2` | `start`: `path: string[]`, `recursive: bool`, `accurate_progress: true`；`status`/`stop`: `taskid: string` | 严禁裁剪路径首尾空格；必须回读确认原路径消失；移入回收站须同时确认回收站目标出现 |
| 上传文件 | `FileStation.Upload` / `upload` / `2...3` | `POST multipart/form-data`（**`file` 必须在表单最后字段**！）：`api`, `version`, `method="upload"`, `path: destFolder`, `create_parents: bool`, `overwrite: "true"\|"false"\|"skip"`, 可选 `mtime/crtime/atime`, `file: binary`；凭据走 Header + 表单字段 | `{ blSkip?: bool, file?: string, pid?: int, progress?: float }`；无公开断点续传，未知结果禁止自动重传 |
| 压缩归档 | `FileStation.Compress` / `start`→`status`→`stop` / `3` | `start`: `path: string[]`, `dest_file_path: string`, `level: "moderate"\|"store"\|"fastest"\|"best"`, `mode: "add"\|"replace"`, `format: "zip"\|"7z"`, 可选 `password` | `start`→`{ taskid }`；任务完成后回读目标归档存在 |
| 解压归档 | `FileStation.Extract` / `start`→`status`→`stop` / `2` | `start`: `file_path: string`, `dest_folder_path: string`, `overwrite: bool`, `keep_dir: bool`, `create_subfolder: bool`, 可选 `password`, `codepage`, `item_id: string`（**逗号分隔的条目 ID 字符串，如 `"1,2,3"`，非 JSON 数组**） | 空选择不视作全部解压；覆盖前核对读写权限并回读输出 |
| 收藏增删 | `FileStation.Favorite` / `add` & `delete` / `2` | `add`: `path: string`, `name: string`；`delete`: `path: string` | 写入后回读完整收藏列表核对目标（保留 5000 项截断判定） |
| 分享创建 / 编辑 / 删除 | `FileStation.Sharing` / `create` & `edit` & `delete` / `3` | `create`/`edit`: `path: string[]`/`id: string[]`, `password`（保留/替换/清除独立意图）, `date_expired`, `date_available`, `expire_times`, 扩展参数见[分享扩展记录](../discovery/endpoints/file-station.md#file-station-sharing-extended)；`delete`: `id: string[]` | `create`→`{ links: [...] }`；批量逐项保留部分成功结果，不重复创建 |
| 停止运行中任务 / 清理已结束后台任务 | 停止：对应任务 API（`CopyMove` v3 / `Delete` v2 / `Compress` v3 / `Extract` v2）`/ stop`；清理：`FileStation.BackgroundTask` / `clear_finished` / `3` | 停止传 `taskid: string`；清理传 `taskid: string[]`（字符串数组） | 仅操作指定 `taskid`，不以列表消失推断业务成功 |

## 4. 权限、挂载、VFS 远程连接与 File Station 设置（内部 API）

### 4.1 文件权限（ACL / POSIX / 所有者）

| 操作 | API / Method / Version | 关键参数与返回结构 |
| --- | --- | --- |
| 读取权限与所有者 | `FileStation.Property.ACLOwner` / `get` / `1`、`Core.ACL` / `get` / `1` | **均必须传物理路径 `real_path`（如 `/volume1/...`，传虚拟路径返回 `403`/`408`）**！`ACLOwner.get` 传 `file: real_path` → `{ hasPrivilege: bool, name: string, type: string, value: string }`；`Core.ACL.get` 传 `file_path: real_path, type: "all", include_noname_rules: true` → `{ acl: [{ inherit: { all_descendants, child_files, child_folders, this_folder }, level, owner_id, owner_name, owner_type, permission: { append_data, change_perm, delete, delete_sub, exe_file, read_attr, read_data, read_ext_attr, read_perm, take_ownership, write_attr, write_data, write_ext_attr }, permission_type }], acl_editable: bool, change_permission: bool, is_acl: bool, is_inherited: bool }` |
| 自我拒绝预检 | `FileStation.Property` / `check_self_denied` / `1`、`Core.ACL` / `check_self_denied` / `1` | `file_path`, `files`, `dir_paths`, `mode`, `rules`, `inherited`, `change_acl`, `acl_recur`, `posix_mode_recur`, `posix_owner_recur`；防止管理员把自己锁出目录 |
| 保存权限 | `FileStation.Property` / `set`→`status`→`stop` / `1`、`Core.ACL` / `set`→`status`→`stop` / `1` | 异步任务 `task_id` 轮询至结束并回读核对（官方 `FileBrowser.js` 静态核验）；完整字段见[权限记录](../discovery/endpoints/file-station.md#file-station-file-permissions) |

### 4.2 SMB/NFS 与 ISO 挂载

| 操作 | API / Method / Version | 关键参数与返回结构 |
| --- | --- | --- |
| 查询挂载列表 | `FileStation.Mount.List` / `get` / `1` | `{ isoList: [], remoteList: [], mountConfig: { enable_iso_mount: bool, enable_remote_mount: bool } }`；同族写方法含 `reconnect`/`remount`/`unmount` |
| 挂载远程/ISO | `FileStation.Mount` / `mount_remote`, `mount_iso`, `start` / `1` | 传入协议类型、远端路径/ISO 路径、目标挂载点及凭据（敏感）；详见[挂载记录](../discovery/endpoints/file-station.md#file-station-remote-mount) |
| 卸载与重连 | `FileStation.Mount.List` / `unmount` & `reconnect` / `1`（另：`FileStation.Mount` / `unmount` / `1` 文件树变体） | `Mount.List.unmount`/`reconnect` 传 `mount_point: string[]`（路径数组）；`Mount.unmount` 传 `mount_type, is_mount_point, mount_point`；仅操作确认的挂载点 |

### 4.3 VFS 远程连接（FTP / SFTP / WebDAV / 云盘）

| 操作 | API / Method / Version | 请求参数 | 返回值与约束 |
| --- | --- | --- | --- |
| 支持的协议 | `FileStation.VFS.Protocol` / `list` / `1` | 无 | `{ protocols: [{ protocol: string, name: string, default_port: int, api: string, has_server: bool, enable_curl: string }] }` |
| 已保存配置列表/详情 | `FileStation.VFS.Profile` / `list` & `get` / `1` | `list` 无参数；`get` 传 `id: string` | `list`→`{ offset, total, profiles: [{ id, protocol, protocol_name, hostname, port, alias, account, codepage, uri, uri_path, connect_status: int, api: [string] }] }`；密码绝不回显 |
| 创建/编辑/删除配置 | `FileStation.VFS.Profile` / `create` & `set` & `delete` / `1` | `protocol, hostname, port, alias, account, password, codepage, uri_path, max_connection`；编辑/删除带 `id` | 密码未变更时不传占位密码；仅已断开的记录可删除 |
| 建立/编辑/断开连接 | `FileStation.VFS.Connection` / `create` & `set` & `delete` / `1` | `profile_id` 或完整配置 + `force: false`；断开传 `id` | 详见[VFS 连接记录](../discovery/endpoints/file-station.md#file-station-vfs-connections)；浏览远端目录直接复用 `FileStation.List.list` 传 NAS 返回的 `uri` |

### 4.4 File Station 套件设置、限速、目录账号与分享主题

| 功能 | API / Method / Version | 读写说明与返回结构 |
| --- | --- | --- |
| 常规与分享权限设置 | `FileStation.Settings` / `get` & `set` / `1` | `get` 实测返回 22 项：`sharing_allow`/`file_request_allow` 为枚举 `"admin"\|"everyone"\|"per_user"`（禁止发送 `"all"`/`"none"`）；`rf_allow`/`vd_allow` 为 `"admin"\|"everyone"`；`bandwidth_enable` 为 `"bandwidth_disable"\|"bandwidth_enable"\|"bandwidth_schedule"`；`sharing_default_limit` 实测为原生 `int`（兼容数字字符串）；`enable_sharing_custom_setting` 在 `get` 中实测为字符串 `"true"\|"false"`（解码须兼容字符串与布尔）；`sharing_disable_html`/`sharing_gofile_protocol`/`schedule_plan` 为 `string`；`transfer_log_enable`/`use_unix_default_perm`/`enable_list_usergrp`/`enable_send_email_attachment`/`enable_view_google`/`enable_view_microsoft`/`runpgsql` 为 `bool`；`sharing_privilege`/`sharing_group_privilege`/`file_request_privilege`/`file_request_group_privilege` 为 `{ items: [...] }`；`link_limit` 为数组。`set` 按差量提交 |
| 远程挂载账号列表 | `FileStation.VFS.User` / `get` & `set` / `1` | `get` 必填 `content`：`"user_enabled_type"` 返回 `{ user_enabled_type: string }`；`"user_settings"`/`"group_settings"` 另传 `type/usergroup/substr/offset/limit`，返回 `{ offset: int, total: int, usergrp_settings: [{ enabled: bool, is_modifiable: bool, name: string, uid\|gid: string(digits) }] }`（`uid`/`gid` 实测为十进制数字字符串，解码须兼容整数与数字字符串） |
| 传输限速策略 | `Core.BandwidthControl` / **`list`** & `set` / `1` | **注意读方法为 `list`（非 `get`），且 `protocol` 必须首字母大写传 `"FileStation"`**（传小写或 `get` 返回 `5300`）；另传 `owner_type: "local_user"\|"local_group"`, `offset`, `limit` → `{ bandwidths: [{ name, owner_type, protocol, policy: "notexist"\|"disabled"\|"enabled"\|"scheduled", schedule_plan, upload_limit_1, download_limit_1, upload_limit_2, download_limit_2, upload_result, download_result }], total: int }`（**`notexist` 表示未配置/继承群组策略，禁止归并为 `disabled` 或回写**） |
| 用户/群组与域/LDAP 检索 | `FileStation.UserGrp` / `list_all`, `list_user`, `list_group` / `1`、`Core.Directory.LDAP` / `get` / `1`、`Core.Directory.Domain` / **`get` & `test_dc` (v1)**, **`get_domain_list` (v2)** | `UserGrp.list_all`→`{ owners: [{ name: string, type: string }], total: int }`、`list_user`→`{ users: [{ uid: int, name: string, is_admin: bool }], total: int }`、`list_group`→`{ groups: [{ gid: int, name: string }], total: int }`；`LDAP.get`→`{ base_dn, enable_cifs, enable_cifs_pam, enable_client, enable_client_certificate, enable_idmap, encryption, error, host, ... }`；**`Domain.get` / `test_dc` 必须用 v1**（v2 返回 `103`），`get` 返回 `{ enable_domain: bool }` |
| 分享页面主题与图片 | `Core.Theme.FileSharingLogin` / `get` & `set` / `1`、`Core.Theme.Image` / `list`, `get`, `upload` / `1` | `FileSharingLogin.get`→`{ background_color, background_position, background_seq: string(digits), logo_seq: string(digits), enable_background_customize, enable_footer_html, enable_logo_customize, footer_msg, logo_position }`；`Image.list` 传 `type: "background"`→`{ list: [...] }`；`Image.get` 传 `type, index, is_thumbnail`；`Image.upload` 使用 `multipart` 仅加入图库，应用主题独立调用 `FileSharingLogin.set`；详见[设置记录](../discovery/endpoints/file-station.md#file-station-package-settings) |

## 5. 跨端不变量

- 文件夹上传与跨 NAS 传输均为客户端编排（复用已有下载/上传/权限检查），Office 仅保留只读预览（已下线编辑副本与回传），不虚构后端原子 API。
- 所有写操作均遵循[通用标准](common.md)的 `MutationResult` 状态机与回读验证规则。
