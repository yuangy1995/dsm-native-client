# Synology Photos

分类：本项目使用的 61 个 `SYNO.Foto.*`（个人空间/公共入口）与 `SYNO.FotoTeam.*`（共享空间）接口均为 Synology 内部 API，全部经真实 DSM 7.2.1-69057 Update 13 / Photos `1.9.1-10928` 核验 `path = entry.cgi`、`requestFormat = JSON`（缩略图另走同源 REST 路径）。

主实现：[SynologyPhotosRepository.swift](../../../apple/Packages/DsmNetwork/Sources/SynologyPhotosRepository.swift)；领域模型：[SynologyPhotos.swift](../../../apple/Packages/DsmCore/Sources/SynologyPhotos.swift)、[SynologyPhotosManagement.swift](../../../apple/Packages/DsmCore/Sources/SynologyPhotosManagement.swift)、[SynologyPhotosUploadRecovery.swift](../../../apple/Packages/DsmCore/Sources/SynologyPhotosUploadRecovery.swift)。先遵循[通用标准](common.md)。

## 1. 命名空间映射与身份不变量

- **个人空间前缀**：`SYNO.Foto.*`；**共享空间前缀**：`SYNO.FotoTeam.*`（下表以 `<NS>` 简写双空间成对接口，并逐一列出全名）。
- **统一入口（仅 `SYNO.Foto.*`）**：用户信息、设置、相册、分享与收集请求、后台任务信息均走 `SYNO.Foto.*`。
- **照片身份三元组**：`(profileID, space: .personal|.shared, unitID: Int)`，禁止仅用整数 `id` 作为跨空间唯一键。
- **相册原件归属**：读取相册项目时逐项检查 `owner_user_id`（`0` 为共享空间 `SYNO.FotoTeam`，非 `0` 为个人空间 `SYNO.Foto`）；`provider_user_id` 仅代表相册贡献者，不可与系统 `uid` 混用。
- **关键时间与时长单位（五端强制）**：`Item.list` 中的 `time` 为 **10 位 Unix 秒**，`indexed_time` 为 **13 位 Unix 毫秒**（保留非整秒精度），`additional.video_meta.duration` 为 **整数毫秒**（例如 `2000` 表示 2 秒，`27400` 表示 27.4 秒），绝不可按数值大小猜测单位。
- **`additional` 可选字段实测形态**：无 GPS 时服务端**不返回 `gps` 键**，有 GPS 时为 `{ latitude, longitude }`；`additional.exif` 全部 6 项（`aperture`/`camera`/`exposure_time`/`focal_length`/`iso`/`lens`）实测均为 **`string`**（`iso` 为 `""` 或数字字符串，非整型）。
- **共享空间未启用错误码**：NAS 未启用共享空间时，全部 `SYNO.FotoTeam.*` 接口统一返回 DSM 错误码 **`801`**；客户端须据此区分“未开启”与“空库”。

## 2. 全量 61 个 Photos API 能力清单（DSM 7.2.1 / Photos 1.9.1-10928 实测 + 官方 `react_bundle.js` 核验）

> 下表实测版本区间来自 DSM 7.2.1-69057 Update 13 / Photos `1.9.1-10928` 注册表（Photos `1.8.2` 中部分接口版本上限较低，例如 `Browse.Item` 为 `1...6`、`Browse.Timeline`/`RecentlyAdded` 为 `1...5`、`Search.Search` 为 `1...6`、`Upload.Item` 为 `1...7`、`ConditionAlbum`/`Category`/`Search.Filter` 为 `1...3`、`GeneralTag`/`SimilarItem`/`SimilarTimeline` 为 `1...1`）；客户端按右列固定调用版本请求，禁止盲目传 `maxVersion`。

| API 名称（个人 / 共享成对列出） | 实测版本（1.9.1） | 常用版本（与官方 `react_bundle.js` 对齐） | 分类 / 证据等级 |
| --- | --- | --- | --- |
| `SYNO.Foto.UserInfo` | `1...1` | `me: 1`, `get: 1` | 个人 / `read-verified` |
| `SYNO.Foto.Setting.User`、`SYNO.Foto.Setting.Admin`、`SYNO.Foto.Setting.TeamSpace`、`SYNO.Foto.Setting.Wizard` | `1...1` | `1` | 设置 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Timeline` / `SYNO.FotoTeam.Browse.Timeline` | `1...6` | `get/get_geocoding: 5`, `*_with_filter: 3` | 双空间 / `read-verified` |
| `SYNO.Foto.Browse.Item` / `SYNO.FotoTeam.Browse.Item` | `1...7` | `list/count: 4`, `get: 5`, `set/list_with_filter: 2`, `list_face: 6`, `copy/move/delete/add_tag/remove_tag: 1` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Folder` / `SYNO.FotoTeam.Browse.Folder` | `1...2` | `list/get/set_cover: 2`, `create/rename/move/copy/delete/set_order/list_parents: 1` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Album` | `1...5` | `list/get: 4`, `count/get_album_list_display/set_album_list_display: 3`, `download/get_album_list_order/set_album_list_order: 2`, `delete/set_name/set_cover/set_order: 1` | 统一 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.NormalAlbum`、`SYNO.Foto.Browse.ConditionAlbum` | `1...4` / `1...4` | `Normal`: `list: 2`（v1 亦可用）, 其余 `1`；`Condition`: `count: 1`, 其余 `3` | 统一 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Category` | `1...4` | `get: 3`（v2 亦可用） | 统一 / `read-verified` |
| `SYNO.Foto.Browse.Person` / `SYNO.FotoTeam.Browse.Person` | `1...3` | `list/get/set/set_cover/show/separate/delete_face: 1`（`list` v2 亦可用）, `merge: 2`, `add_face/suggest: 3` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Concept` / `SYNO.FotoTeam.Browse.Concept` | `1...2` | `list/get/count/set_visibility: 2`（`list` v1 亦可用）, `set_cover/hide_item: 1` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Geocoding` / `SYNO.FotoTeam.Browse.Geocoding` | `1...1` | `1` | 双空间 / `read-verified` |
| `SYNO.Foto.Browse.GeneralTag` / `SYNO.FotoTeam.Browse.GeneralTag` | `1...2` | `1` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.RecentlyAdded` / `SYNO.FotoTeam.Browse.RecentlyAdded` | `1...6` | `list/count: 1`（服务端兼容至更高版本）, `get_timeline: 2` | 双空间 / `read-verified` |
| `SYNO.Foto.Browse.Similar` / `SYNO.FotoTeam.Browse.Similar`、`SYNO.Foto.Browse.SimilarItem` / `SYNO.FotoTeam.Browse.SimilarItem`、`SYNO.Foto.Browse.SimilarTimeline` / `SYNO.FotoTeam.Browse.SimilarTimeline` | `1...1` / `1...2` / `1...2` | `1`（注：`Browse.Similar` 无 `list` 方法，调 `list` 返回 `103`） | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Browse.Unit` / `SYNO.FotoTeam.Browse.Unit` | `1...3` | `get/count: 1` | 双空间 / `read-verified` |
| `SYNO.Foto.Search.Search` / `SYNO.FotoTeam.Search.Search` | `1...7` | `suggest: 6`, `get_search_timeline: 2`, `list_item/list_album/count_item: 1` | 双空间 / `read-verified` |
| `SYNO.Foto.Search.Filter` / `SYNO.FotoTeam.Search.Filter` | `1...4` | `list/list_in_similar: 3` | 双空间 / `read-verified` |
| `SYNO.Foto.Thumbnail` / `SYNO.FotoTeam.Thumbnail` | `1...2` | `2`（同源 `/synofoto/api/v2/p\|t/Thumbnail/get`） | 双空间 / `read-verified` |
| `SYNO.Foto.Download` / `SYNO.FotoTeam.Download` | `1...2` | `2` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Streaming` / `SYNO.FotoTeam.Streaming` | `1...2` | `2` | 双空间 / `static` |
| `SYNO.Foto.Upload.Item` / `SYNO.FotoTeam.Upload.Item` | `1...8` | `upload/upload_check/upload_to_folder/copy_to: 1`（`multipart`） | 双空间 / `static` |
| `SYNO.Foto.Upload.ConvertedFile` / `SYNO.FotoTeam.Upload.ConvertedFile` | `1...5` | `list_convert_needed/set_broken/upload: 3` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Upload.Face` / `SYNO.FotoTeam.Upload.Face` | `1...1` | `upload: 1` | 双空间 / `static` |
| `SYNO.Foto.RegeneratePreview` / `SYNO.FotoTeam.RegeneratePreview` | `1...1` | `1` | 双空间 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.BackgroundTask.File` / `SYNO.FotoTeam.BackgroundTask.File` | `1...1` | `move/copy/delete: 1` | 双空间 / `static` |
| `SYNO.Foto.BackgroundTask.Info` | `1...1` | `1`（注：无 `list` 方法，列表调用 `list_user_task`；调 `list` 返回 `103`） | 统一 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Sharing.Misc`、`SYNO.Foto.Sharing.Passphrase` | `1...2` / `1...1` | `Misc`: `list_shared_with_me_album: 2`, `list_user_group: 1`；`Passphrase`: `1` | 统一 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.PhotoRequest` | `1...1` | `create/delete/get/list/update: 1` | 统一 / `read-verified`（读） / `static`（写） |
| `SYNO.Foto.Index` / `SYNO.FotoTeam.Index` | `1...1` | `get/reindex: 1`（个人另含 `reindex_all_user: 1`） | 双空间 / `static` |
| `SYNO.FotoTeam.Sharing.FolderPermission`、`SYNO.FotoTeam.Sharing.FolderBatchPermission` | `1...1` | `1` | 共享 / `static` |

## 3. 只读接口规范（授权、浏览、筛选、缩略图、流媒体）

| 领域操作 | API / Method / Version | 关键请求参数 | 返回值核心 JSON 结构 |
| --- | --- | --- | --- |
| 当前用户与按 ID 查用户 | `SYNO.Foto.UserInfo` / `me` & `get` / `1` | `me` 无参数；**`get` 必填 `id: [int]`**（漏传返回 `120: id required`） | `me`: `{ enabled: bool, id: int, uid: int, is_admin: bool, is_migration_finished: bool, name: string, profile: { email, nickName, timezone, ... } }`；`get`: `{ list: [{ enabled, id, uid, name, is_migration_finished, profile }] }` |
| 用户 / 管理员 / 共享空间设置 | `Setting.User.get` / `Setting.Admin.get` / `Setting.TeamSpace.get` / `1` | 无 | `User`: `{ enable_home_service, team_space_permission, ame_status: { has_hevc, has_h264, has_vc1, has_license, is_ame_install, is_ame_v2, is_ame_v4, need_vc1 }, auto_generate_thumbnail, enable_regenerate_previews_by_nas, is_ge_dsm71, is_ge_dsm72, time_format: string(digits), date_format, item_sort_by, sort_direction, show_item_info_in_lightbox, ... }`；`Admin`: `{ enable_converted_original_jpeg, enable_person, enable_concept, enable_similar, enable_user_sharing, package_version, ... }`；`TeamSpace`: `{ enabled: bool, team_space_disabled_by_share_folder_disabled: bool }` |
| 向导与提示状态 | `SYNO.Foto.Setting.Wizard` / `get` / `1` | 无 | `{ info: { enable_home_service, first_install, team_space_permission, ... }, hint: [{ name, show }], prompt: [], tip: [], wizard: [] }` |
| 时间线日/月索引 | `<NS>.Browse.Timeline` / `get` / `5`（筛选用 `get_with_filter` v3） | `timeline_group_unit: "day"\|"month"`（筛选另附条件） | `{ section: [{ offset: int, limit: int, list: [{ year: int, month: int, day: int, item_count: int }] }] }` |
| 照片项目分页 | `<NS>.Browse.Item` / `list` / `4`（筛选 `list_with_filter` v2） | `offset: int`, `limit: int`, 可选 `folder_id` / `album_id` / `start_time` / `end_time` / `sort_by` / `sort_direction`, `additional: ["thumbnail","resolution","orientation","video_convert","video_meta","provider_user_id","exif","tag","description","address","gps"]` | `{ list: [PhotoItemPayload] }`；无 `total`，按原始 `list.count` 推进 `offset`（满页继续，短页/空页结束） |
| 单项详情 / 人脸 / 单元 | `<NS>.Browse.Item` / `get` v5、`list_face` v6、`Browse.Unit.get` v1 | `Item.get`: `id: [int]`, `additional`；**`Browse.Unit.get` 必填 `id_item: [int]`**（传 `id` 返回 `120: id_item required`） | `Item.get`→`{ list: [PhotoItemPayload] }`（含 EXIF/坐标/标签/`orientation_original`）；`Browse.Unit.get`→`{ list: [{ id_item: int, type: string, unit: [...] }] }` |
| 目录列表 / 详情 | `<NS>.Browse.Folder` / `list` & `get` / `2` | `id: int`（根目录不传或 0）, `offset`, `limit`, `sort_by`, `sort_direction`, `additional` | `list`→`{ list: [{ id, name, parent, owner_user_id, shared, passphrase, sort_by, sort_direction }] }`；**注意 `get` 返回单对象 `{ folder: { ... } }`（非 `list`）** |
| 相册列表 / 详情 / 排序设置 | `SYNO.Foto.Browse.Album` / `list` v4, `get` v4, `get_album_list_display` v3, `get_album_list_order` v2；`Browse.NormalAlbum.list` v1/v2 | `offset`, `limit`, `additional: ["thumbnail","sharing_info"]` | `list/get`→`{ list: [{ id, name, item_count, shared, passphrase, owner_user_id, type, create_time, start_time, end_time, sort_by, sort_direction, freeze_album, temporary_shared, condition: { is_valid }, cant_migrate_condition, version }] }`；`get_album_list_display`→`{ album_display_type }`；`get_album_list_order`→`{ album_list_sort_by, album_list_sort_direction, shared_with_me_sort_by, shared_with_me_sort_direction, shared_with_others_sort_by, shared_with_others_sort_direction }` |
| 分类 / 人物 / 主题 / 地点 / 标签 / 最近添加 | `Browse.Category.get` v3；`<NS>.Browse.Person/Geocoding/GeneralTag.list` v1、`Concept.list` v2、`RecentlyAdded.list` v1 | `offset`, `limit`, `additional`（`Concept.list` 含 `show_hidden`） | `Category`→`{ list: [{ id }] }`；`Person`→`{ list: [{ id: int, name: string, cover: int, item_count: int, show: bool }] }`；`Concept`→`{ list: [{ id, name, item_count, display_threshold, sort_index, visibility }] }`；`Geocoding`→`{ list: [{ id, name, country, country_id, first_level, second_level, item_count }] }`；`RecentlyAdded`→`{ list: [{ id, filename, filesize, folder_id, owner_user_id, time, indexed_time, type }] }` |
| 相似照片状态 / 组 / 时间线 | `<NS>.Browse.Similar` / `get_status`, `get` v1；`SimilarItem.get` v1；`SimilarTimeline.get_similar` v1 | `id` 或 `timeline_group_unit: "day"` | `get_status`→`{ is_similar_hash_migration_done: bool, similar_clustering_stage: string, waiting_count: int }`；`SimilarTimeline.get_similar`→`{ section: [...] }` |
| 搜索与筛选选项 | `<NS>.Search.Search` / `get_search_timeline` v2, `list_item` v1, `suggest` v6；`<NS>.Search.Filter.list` v3 | `keyword`, `start_time`, `end_time`, 筛选维度 | `Search.Filter.list`→`{ aperture: [{id,name}], camera: [{id,name}], exposure_time_group: [{start:{num,den}, end:{num,den}}], flash: [int], focal_length_group: [...], ... }` |
| 共享与收集读取 | `Sharing.Misc.list_shared_with_me_album` v2, `list_user_group` v1；`Sharing.Passphrase.get_permission` v1；`PhotoRequest.list` v1；`Setting.TeamSpace.list_permission` v1；`FotoTeam.Sharing.FolderPermission.get_config/get_folder_link` v1 | `offset/limit` 或 `passphrase` / `folder_id` / `id` | `TeamSpace.list_permission` 返回**顶层数组** `[]`；`list_user_group`→`{ list: [{ id, name, type }] }`；其余返回 `{ list: [...] }` 或权限配置对象 |
| 后台任务与缓存/转码状态 | `BackgroundTask.Info` (`list_user_task/get_status/get_error_detail` v1)；`SYNO.Foto.Download` / `get_cache_status` v2；`<NS>.RegeneratePreview.list_regenerating` v1；`<NS>.Upload.ConvertedFile.list_convert_needed` v3 | **`list_convert_needed` 必填 `type: ["photo","video","live_video"]`（数组）+ `preset: "macos"\|"windows"\|"windows2"`**（缺参返回 `120`） | `list_user_task`→`{ list: [...] }`；`get_cache_status`→`{ status: string }`；`list_regenerating`→`{ list: [...] }`；`list_convert_needed`→`{ list: [{ unit_id: int, filename: string, type: int, need_thumbnail: bool }] }` |
| 缩略图（二进制） | 同源 `GET /synofoto/api/v2/p\|t/Thumbnail/get`（`p`=个人，`t`=共享） | Query: `id`, `cache_key`（JSON 串）, `type: "unit"\|"album"\|"person"\|"concept"`, `size: "sm"\|"m"\|"xl"`；**会话仅走 Header** | 二进制 JPEG/WebP 缩略图 |
| 原件下载 / 转原尺寸 JPEG | `<NS>.Download` / `download` v2, `convert` v2 | `item_id: [int]` 或 `unit_id`, `download_type`, `force_download` | 二进制文件流（单张原件 / 多项或目录 ZIP / 服务端转换 JPEG） |
| 视频与 Live Photo 流媒体 | `<NS>.Streaming` / `streaming` / `2` | `GET`（凭据走 Header，支持 `Range`）：`id: int`, `type: "unit"`, `quality`, `use_mov: bool` | 二进制视频流（HTTP 206） |

### `PhotoItemPayload` 关键响应字段

```json
{
  "id": 12345,
  "filename": "IMG_5609.MOV",
  "filesize": 18432000,
  "time": 1760688000,
  "indexed_time": 1760688001500,
  "owner_user_id": 1026,
  "folder_id": 42,
  "type": "video",
  "additional": {
    "description": "",
    "orientation": 1,
    "orientation_original": 1,
    "resolution": { "width": 1920, "height": 1080 },
    "thumbnail": { "unit_id": 12345, "cache_key": "12345_1760688001", "sm": "ready", "m": "ready", "xl": "ready" },
    "video_meta": { "duration": 27400, "video_codec": "hevc" },
    "exif": { "camera": "...", "lens": "...", "aperture": "...", "exposure_time": "...", "focal_length": "...", "iso": "..." },
    "tag": [{ "id": 1, "name": "..." }],
    "address": { "country": "...", "city": "..." },
    "gps": { "latitude": 0.0, "longitude": 0.0 }
  }
}
```

## 4. 写操作接口规范（上传、编辑、相册、分享、删除、维护）

| 业务分组 | API / Method / Version | 核心请求参数 | 关键安全与结果规则 |
| --- | --- | --- | --- |
| 上传原件 | `<NS>.Upload.Item` / `upload` / `1...3`（multipart） | 目标 `folder_id`, `name`, `mtime`, `duplicate` 策略, `file` 二进制 | 先确认上传落盘，再单独调用 `NormalAlbum.add_item`；加入相册失败不重传文件 |
| 资料、评分、日期、标签、旋转 | `<NS>.Browse.Item` / `set` v2, `add_tag`；`<NS>.Browse.GeneralTag.create` v1 | `id: [int]`, 变更字段（评分/描述/固定绝对时间戳/旋转后方向值 `1...8`） | 相对日期由客户端转为固定绝对时间戳，防重复累加；详见[基础管理](../discovery/endpoints/photos-management.md#photos-management) |
| 普通 / 条件 / 冻结相册 | `Browse.Album` (`delete/set_name/set_cover/set_order` v1, `set_album_list_order` v2, `set_album_list_display` v3)；`Browse.NormalAlbum` (`create/copy/add_item/delete_item/set_unfreeze` v1)；`Browse.ConditionAlbum` (`create/set_condition/peek_item_count/suggest` v3) | `id`, `name`, `item: [int]`, `condition` 对象, `sort_by/sort_direction` | 区分所有者与贡献者权限；详见[高级管理](../discovery/endpoints/photos-management.md#photos-advanced-management) |
| 目录改名、封面、移动/复制、删除 | `<NS>.Browse.Folder` (`create/rename/move/copy/delete/set_order` v1, `set_cover` v2)；`<NS>.BackgroundTask.File` (`delete/move/copy` v1) | `item_id: [int]`, `folder_id: [int]`, `target_folder_id` | **删除主流程必须走 `BackgroundTask.File.delete` v1**；权限拒绝不能当作已消失；详见[删除记录](../discovery/endpoints/photos-management.md#photos-item-deletion) |
| 分享链接、权限与照片收集 | `Sharing.Passphrase` (`set_shared/update` v1)；`PhotoRequest` (`create/update/delete` v1)；`FotoTeam.Sharing.FolderPermission` (`update/set_config` v1)；`FolderBatchPermission` (`update_by_member/update_all_by_member` v1) | `album_id`, `passphrase`, `enabled`, `policy`, `folder_id`, `member`, `role`, `permission` | 读取现状不创建链接；临时分享确认后才停止原分享 |
| 人物、主题与手工人脸 | `<NS>.Browse.Person` (`set/show/separate/set_cover/delete_face` v1, `merge` v2, `add_face/suggest` v3)；`<NS>.Browse.Concept` (`set_cover/hide_item` v1, `set_visibility` v2)；`<NS>.Upload.Face` (`upload` v1) | `id`, `target_id`, `merged_id`, `face_id`, `photo_id`, `face` 坐标框 | 固定原件与人物组快照，不把公开相册当共享原件管理权 |
| 预览重建与客户端辅助转换 | `<NS>.RegeneratePreview` (`set_regenerating/regenerate_preview_by_nas/restore_from_regenerating` v1)；`<NS>.Upload.ConvertedFile` (`upload`, `set_broken` v3) | `item_id` / `unit_id` / 转换后二进制 | 候选消失不等于上传完成；未知上传禁止自动重传 |
| 后台任务控制与整库维护 | `BackgroundTask.Info` (`abort_task/clear_completed_task` v1)；`SYNO.Foto.Download` (`calculate_cache_size/clear_cache/set_enable` v2)；`SYNO.Foto.Index` (`reindex`)；`Setting.User/TeamSpace/Wizard` (`set/update_permission/reindex`) | 任务 `id` 或设置差量 | 停止任务保留已完成部分；清理不删除仍用于证明结果的任务；详见[后台记录](../discovery/endpoints/photos-library.md#photos-background-tasks) |

## 5. 五端统一策略与实现边界

- 五端均按实际 API 能力、当前账号/对象权限、确认、防重复提交与回读开放写入，**不设 DSM/build/套件精确版本白名单**。
- Apple 移动端相册检查点本地格式版本固定为 `SynologyPhotosAlbumCheckpoint.currentVersion = 16`（本地持久化格式，非 NAS API 版本），见 [SynologyPhotosAlbumRecovery.swift](../../../apple/Packages/DsmCore/Sources/SynologyPhotosAlbumRecovery.swift)。
- 更多字段级静态/行为证据索引见：[读取字段记录](../discovery/endpoints/photos-library.md#photos-library-read)、[相似组记录](../discovery/endpoints/photos-library.md#photos-similar-items)、[管理记录](../discovery/endpoints/photos-management.md#photos-management)。
