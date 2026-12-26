# Audio Station 内部 API

Audio Station 与音频播放组件的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="audio-station-internal"></a>
## Audio Station 音乐库、播放列表、歌词、电台与串流内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `audio-station-internal` |
| 项目组件标识 | `audio-station` |
| 所属范围 | Audio Station |
| 能力名称 | Audio Station 专辑/艺术家/文件夹浏览、播放列表、歌词、封面、标签编辑、远程播放器与音频串流接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（29 个 API；21 个已提取方法候选、19 个含参数候选、18 个含响应字段/骨架，其中 13 个完成脱敏只读响应骨架核验，8 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/AudioStation/album.cgi`, `/webapi/AudioStation/artist.cgi`, `/webapi/AudioStation/composer.cgi`, `/webapi/AudioStation/cover.cgi`, `/webapi/AudioStation/download.cgi`, `/webapi/AudioStation/folder.cgi`, `/webapi/AudioStation/genre.cgi`, `/webapi/AudioStation/info.cgi`, `/webapi/AudioStation/lyrics.cgi`, `/webapi/AudioStation/lyrics_search.cgi`, `/webapi/AudioStation/media_server.cgi`, `/webapi/AudioStation/playlist.cgi`, `/webapi/AudioStation/proxy.cgi`, `/webapi/AudioStation/radio.cgi`, `/webapi/AudioStation/remote_player.cgi`, `/webapi/AudioStation/remote_player_status.cgi`, `/webapi/AudioStation/search.cgi`, `/webapi/AudioStation/song.cgi`, `/webapi/AudioStation/stream.cgi`, `/webapi/AudioStation/web_player.cgi`, `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.AudioPlayer` | `v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AudioPlayer.Stream` | `v2` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SynoFinder/Finder.js`、`modules/AudioPlayer/AudioPlayer.js` |
| `SYNO.AudioStation.Album` | `v1–v3` / `AudioStation/album.cgi` (form) | `getcover`、`list` | `album_artist_name`、`album_name`、`library`、`view`、`additional`、`artist`、`composer`、`field`、`limit`、`sort_by`、`sort_direction` | `read-verified`（`list` v1）：`{"albums":["object"],"offset":"number","total":"number"}`；静态补充：`albums`、`data.albums`、`data.items`、`items`、`playlists` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Artist` | `v1–v4` / `AudioStation/artist.cgi` (form) | `getcover`、`list` | `album_artist_name`、`album_name`、`artist_name`、`view`、`additional`、`genre_filter`、`field`、`genre` | `read-verified`（`list` v1）：`{"artists":["object"],"offset":"number","total":"number"}`；静态补充：`album`、`artist`、`path`、`albums`、`artists`、`data.albums` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Browse.Playlist` | `v1` / `entry.cgi` (JSON) | `add_track` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `AudioStation/audio-common.js` |
| `SYNO.AudioStation.Composer` | `v1–v2` / `AudioStation/composer.cgi` (form) | `getcover`、`list` | `artist_name`、`composer_name`、`view`、`additional`、`field` | `read-verified`（`list` v1）：`{"composers":["object"],"offset":"number","total":"number"}`；静态补充：`artists`、`composers`、`data.artists`、`data.composers` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Cover` | `v1–v3` / `AudioStation/cover.cgi` (form) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | `is_hr`、`library`、`output_default` | 未知（不猜测） | `AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Download` | `v1` / `AudioStation/download.cgi` (form) | `download` | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Folder` | `v1–v3` / `AudioStation/folder.cgi` (form) | `list` | `additional`、`field`、`id` | `read-verified`（`list` v1）：`{"folder_total":"number","id":"string","items":["object"],"offset":"number","total":"number"}`；静态补充：`data.items`、`data.songs`、`items`、`songs` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Genre` | `v1–v3` / `AudioStation/genre.cgi` (form) | `getcover`、`getfoldercover`、`getsongcover`、`list`、`list_default_genre` | `composer_name`、`default_genre_name`、`genre_name`、`id`、`view`、`additional`、`field`、`genre_filter` | `read-verified`（`list` v1）：`{"genres":["object"],"offset":"number","total":"number"}`；静态补充：`data.default_genres`、`data.total`、`default_genres`、`total`、`avg_rating`、`composers` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Info` | `v1–v6` / `AudioStation/info.cgi` (form) | `getinfo` | 静态调用未提取显式键名（待实机观察） | `read-verified`（`getinfo` v1）：`{"path":"string","version":{"build":"string","major":"string","minor":"string"}}` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Lyrics` | `v1–v2` / `AudioStation/lyrics.cgi` (form) | `getlyrics` | `id` | `lyrics` | `AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.LyricsSearch` | `v1–v2` / `AudioStation/lyrics_search.cgi` (form) | `searchlyrics` | `additional`、`artist`、`limit` | `lyrics` | `AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.MediaServer` | `v1` / `AudioStation/media_server.cgi` (form) | `list` | `additional` | `read-verified`（`list` v1）：`{"list":["object"],"offset":"number","total":"number"}`；静态补充：`data.list`、`data.radios`、`list`、`radios` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Pin` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`pin` (v1)、`rename` (v1)、`reorder` (v1)、`unpin` (v1) | `limit`、`offset`、`id`、`name` | `read-verified`（`list` v1）：`{"items":"array","offset":"number","total":"number"}`；静态补充：`items`、`total` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Playlist` | `v1–v3` / `AudioStation/playlist.cgi` (form) | `copytolibrary`、`create`、`createsmart` (v2)、`delete`、`editsharing`、`getinfo` (v2)、`getsharing`、`list`、`removemissing`、`rename`、`saveplaying`、`savesearch`、`updatesmart` (v2)、`updatesongs` | `id`、`library`、`name`、`songs`、`date_available`、`date_expired`、`enable_sharing`、`additional`、`limit`、`new_name`、`offset`、`conditions_json`、`force_reload`、`field` 等 | `read-verified`（`list` v1）：`{"offset":"number","playlists":["object"],"total":"number"}`；静态补充：`song_rating`、`id`、`items`、`sharing_info`、`playlists`、`data.playlists` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Proxy` | `v1–v2` / `AudioStation/proxy.cgi` (form) | `deletesonginfo`、`getsonginfo`、`getstreamid` | `stream_id`、`format`、`id`、`position`、`action`、`chktype`、`current`、`sharing_id`、`target` | `title`、`format`、`stream_id` | `AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Radio` | `v1–v2` / `AudioStation/radio.cgi` (form) | `getinfo`、`list`、`search`、`updateradios` | `container`、`library`、`offset`、`keyword`、`limit`、`radios_json` | `read-verified`（`list` v1）：`{"offset":"number","radios":["object"],"total":"number"}`；静态补充：`data.playlists`、`data.radios`、`playlists`、`radios` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.RemotePlayer` | `v1–v3` / `AudioStation/remote_player.cgi` (form) | `control`、`getstatus`、`list`、`setmultiple`、`setpassword`、`testpassword` | `id`、`additional`、`subplayer_id`、`password` | `read-verified`（`list` v1）：`{"players":"array"}`；静态补充：`subplayer_volume`、`volume`、`data.players`、`each`、`total`、`code` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.RemotePlayerStatus` | `v1–v2` / `AudioStation/remote_player_status.cgi` (form) | `getstatus` | `additional`、`id` | 静态调用未提取显式字段（待实机观察） | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Search` | `v1` / `AudioStation/search.cgi` (form) | `list`、`search` | `field` | `read-verified`（`list` v1）：`{"albumTotal":"number","albums":["object"],"artistTotal":"number","artists":["object"],"songTotal":"number","songs":["object"]}`；静态补充：`data.list`、`list`、`playlists`、`total` | `AudioStation/audio-common.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Song` | `v1–v3` / `AudioStation/song.cgi` (form) | `getfoldercover`、`getinfo`、`getsharing`、`getsongcover`、`list`、`search`、`setrating`、`setsharing` | `id`、`view`、`additional`、`limit`、`sort_by`、`rating`、`album`、`album_artist`、`field`、`song_rating_leq`、`song_rating_meq` | `read-verified`（`list` v1）：`{"offset":"number","songs":["object"],"total":"number"}`；静态补充：`enable_sharing`、`items`、`data.songs`、`songs` | `AudioStation/audio-common.js`、`AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Stream` | `v1–v2` / `AudioStation/stream.cgi` (form) | `stream`、`transcode` | `format`、`id`、`position`、`sharing_id`、`sid` | `id` | `AudioStation/audio-core.js`、`AudioStation/audio-utils.js` |
| `SYNO.AudioStation.Tag` | `v1` / `entry.cgi` (JSON) | `getinfo` (v1)、`list` (v1) | `id`、`album`、`album_artist` | `artist`、`items`、`total` | `AudioStation/audio-common.js` |
| `SYNO.AudioStation.VoiceAssistant.Browse` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AudioStation.VoiceAssistant.Challenge` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AudioStation.VoiceAssistant.Info` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AudioStation.VoiceAssistant.Stream` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.AudioStation.WebPlayer` | `v1` / `AudioStation/web_player.cgi` (form) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `AudioStation/audio-utils.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
