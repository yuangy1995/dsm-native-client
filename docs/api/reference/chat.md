# Synology Chat

分类：普通用户会话全部使用内部 `SYNO.Chat.*`（13 个 API，全部经真实 DSM 7.2.1 核验 `path = entry.cgi`、`requestFormat = JSON`）；公开 Bot/Webhook 的 `SYNO.Chat.External` 不能替代普通用户聊天权限。

主实现：[DsmChatRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmChatRepository.swift)、[DsmChatRealtimeClient.swift](../../../apple/Packages/DsmNetwork/Sources/DsmChatRealtimeClient.swift)；领域模型：[Chat.swift](../../../apple/Packages/DsmCore/Sources/Chat.swift)。先遵循[通用标准](common.md)，合成编码样例见[Chat 请求参数目录](requests.md#chat)。

## 1. 全量 13 个 Chat API 能力清单（DSM 7.2.1 实测核验）

| API 名称 | 实测版本区间 | macOS 选择/固定版本 | 路径 / 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- |
| `SYNO.Chat.User` | `1...2` | `1...3`（DSM 7.2.1 协商上限 `2`） | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Chat.User.Avatar` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Channel` | `1...5` | `list/get`: 协商至 `5`、`view`: 固定 `2`、`close`: 固定 `5` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Chat.Channel.Member` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Chat.Channel.Anonymous` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Channel.Named` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Post` | `1...8` | `list/search/create/pin/unpin/forward/delete`: 固定 `5`、`set`: 固定 `8` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Chat.Post.File` | `1...2` | 固定 `2`（`GET` 二进制，凭据仅走 Header） | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Post.Reminder` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Chat.Post.Schedule` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Chat.Post.Subscribe` | `1...2` | 固定 `2` | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Post.Vote` | `1...1` | 固定 `1` | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Chat.Admin.Setting` | `1...4` | 固定 `3` | `entry.cgi` / `JSON` | 内部 / `read-verified` |

## 2. 只读接口规范

| 领域操作 | API / Method / Version | HTTP / 请求参数 | 返回值核心 JSON 结构与容错规则 |
| --- | --- | --- | --- |
| 用户目录 | `Chat.User` / `list` / `1...2` | `POST`：`offset`, `limit`（可选） | `{ users: [{ user_id: int, dsm_uid: int, username: string, nickname: string, status: string, type: string, human_type: string, first_time_login: bool, deleted: bool, is_disabled: bool, avatar_version: int, user_props: { email, description, avatar_color, timezone, ... } }] }`；按 `user_id` 关联，禁止按昵称关联 |
| 用户头像 | `Chat.User.Avatar` / `get` / `1` | `GET`（凭据走 Header）：`user_id` | 二进制图片；先校验非 JSON 错误体 |
| 会话列表 / 详情 | `Chat.Channel` / `list` & `get` / `1...5` | `POST`：`list` 可选 `offset`, `limit`；`get` 传 `channel_id` | `list`→`{ channels: [...] }`；`get`/`list` v5→`{ channel_id: int, name, purpose, type, creator_id: int, create_at: int, encrypted: bool, is_joined: bool, is_star: bool, join_at, last_post_at: int, last_user_post_at, last_view_at: int, last_view_comment_at: int, last_hide_at: int, hide_global_at: int, total_member_count: int, unread: int, unread_comment: int, unread_mention: int, unread_mention_comment: int, unread_thread: object, channel_key_enc: string, preferences: object, subscribes: [] }`（注意 **`unread_thread` 为对象而非整数**，时间字段为 Unix 毫秒整数） |
| 会话成员 | `Chat.Channel.Member` / `get` / `1` | `POST`：`channel_id: string` | `{ user_ids: [int], broken_user_ids: [] }`，绑定原会话 ID |
| 历史与线程消息 | `Chat.Post` / `list` / `5` | `POST`：`channel_id: string`, `thread_id: string`（主会话传 `"0"`，线程传根消息 ID）, `prev_count: int`, `next_count: int`, 翻更早页传定位 `post_id: string` | `{ posts: [{ post_id, channel_id, creator_id, message, type: "normal"\|"file"\|"system"\|"vote", create_at: int, update_at?: int, delete_at, comment_count, last_comment_at, is_star, is_sticky, hashtags, hashtags_additional, thread_id?, reply_count?, file_props?: {}, ... }] }`；**v5 忽略 `offset/limit`**；编辑时间由 `update_at > create_at` 映射（无 `edit_at` 字段）；`file` 类型 `file_props` 为对象，`normal` 类型可能缺失该字段；线程初始页不传根 `post_id` |
| 全文搜索 / 置顶列表 | `Chat.Post` / `search` / `5` | `POST`：全文搜索传 `keyword: string`, `in: [int]`, `offset`, `limit`；置顶列表传 `in: [int]`, `has: ["pin"]`, `offset`, `limit`, `sort_by`, `sort_by_array` | `{ offset: int, limit: int, total: int, search_results: [...] }`；独立维护搜索游标 |
| 编辑与上传策略 | `Chat.Admin.Setting` / `get` / `3` | `POST`，无业务参数 | `{ allow_edit_message: bool, allow_edit_message_time_within_min: int, allow_read_status: bool, allow_encryption: bool, allow_pc_upload: bool, allow_drive_upload: bool, allow_ds_upload: bool, file_size_limit: int, ... }` |
| 投票选项与票数 | `Chat.Post.Vote` / `get_choices` / `1` | `POST`：`post_id: string` | 返回 `{ choices: [{ id: string, text: string, count: int, voters: [int] }] }`（选项键名为 `id`，客户端仅推导本人已选状态，不暴露投票者名单） |
| 提醒列表 | `Chat.Post.Reminder` / `list` / `1` | `POST`：`channel_id: string`（必填，缺参返回 `401`） | `{ posts: [...] }` |
| 定时消息列表 | `Chat.Post.Schedule` / `list` / `1` | `POST`：`channel_id: string`（必填，缺参返回 `401`） | `{ schedule_posts: [...] }`（含 `cronjob_id`、消息内容与 `send_at` 时间戳） |
| 附件缩略图与原文件 | `Chat.Post.File` / `thumbnail` & `get` / `2` | `GET`（凭据仅走 Header！）：`thumbnail` 传 `post_id`, `type: "sm"\|"lg"`；`get` 传 `post_id` | **二进制图片/文件流**；NAS 可能不为 HEIC/HEIF 附件生成缩略图，客户端对 ≤64 MB 图片附件做本机降采样兜底 |

## 3. 写操作接口规范

| 领域操作 | API / Method / Version | HTTP / 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 发送文字 / 线程回复 | `Chat.Post` / `create` / `5` | `POST`：`channel_id: string`, `message: string`；线程回复加 `type: "normal"`, `is_thread: false`, `thread_id: string`（根消息 ID） | 返回新消息 `post_id`；确认服务端 `post_id` 或精确回读匹配后才视为成功；丢回执绝不凭相似内容误判 |
| 发送附件（图片/语音/文件） | `Chat.Post` / `create` / `5` | `POST multipart/form-data`：`channel_id`, `type`, `message`, `is_thread: false`, 可选 `thread_id`, `file: binary`；凭据走 Header + multipart | 确认新消息 ID；超 `file_size_limit` 前置拦阻；未知结果禁止重传 |
| 编辑本人消息 | `Chat.Post` / `set` / `8` | `POST`：`channel_id: string`, `post_id: string`, `message: string` | 先调用 `Admin.Setting.get` v3 校验 `allow_edit_message` 与时限，校验作者与原文，写后精确回读 |
| 删除消息 | `Chat.Post` / `delete` / `5` | `POST`：`post_id: string` | 预检作者/原文，写后完整分页回读确认消失；列表报错不能伪装为空 |
| 置顶 / 取消置顶 | `Chat.Post` / `pin` & `unpin` / `5` | `POST`：`post_id: string`（仅未加密群聊，不传 `channel_id`） | 绑定目标消息与会话后回读置顶列表 |
| 转发消息 | `Chat.Post` / `forward` / `5` | `POST`：`post_id: string`, `channel_ids: [int]`（**数字数组，非字符串数组**） | 需成功回执且目标会话出现相对提交前新增的唯一匹配记录，丢回执不重放 |
| 发起单聊 | `Chat.Channel.Anonymous` / `initiate` / `2` | `POST`：`user_ids: [string]`, `encrypted: false`, `channel_key_encs: [string]` | 先核对是否已有同对端未加密双人会话；写入前固化本地恢复身份，丢回执仅通过 `Channel.list` 回读恢复 |
| 创建 / 加入 / 邀请私人群聊 | `Chat.Channel.Named` / `create`, `join`, `invite` / `1` | `create`: `name`, `type`；`join`: `channel_id`；`invite`: `channel_id`, `user_ids`, `channel_key_encs` | 三步独立核对，部分失败保留已创建群聊，不重跑已完成步骤 |
| 关闭/隐藏会话 | `Chat.Channel` / `close` / `5` | `POST`：`channel_id: string` | 仅隐藏会话，界面不得表述为删除全部历史消息 |
| 已读同步（主会话 / 线程） | `Chat.Channel` / `view` / `2`；`Chat.Post.Subscribe` / `view` / `2` | 主会话：`channel_id`, `last_view_at: int`；线程：`channel_id`, `thread_id` | 仅窗口实际可见活跃时发送；主会话传实际消息时间戳并回读 `last_view_at` |
| 创建投票 / 参与投票 | `Chat.Post.Vote` / `create` & `vote` / `1` | `create`: `channel_id`, `message`, `choices: [{text}]`, `options: { expire_at, ... }`（`expire_at=0` 无截止）；`vote`: `post_id`, `choice_ids: [string]` | 写入后回读 `get_choices` 确认本人选择与票数 |
| 设置 / 删除消息提醒 | `Chat.Post.Reminder` / `set` & `delete` / `1` | `set`: `post_id: string`, `remind_at: string`（Unix 毫秒时间戳字符串，FORM 模式下与整型表示一致）；`delete`: `post_id: string` | 写入/删除后回读 `Reminder.list` 核对目标消息与时间 |
| 创建 / 删除定时消息 | `Chat.Post.Schedule` / `create` & `delete` / `1` | `create`: `channel_id: string`, `message: string`, `send_at: string`（Unix 毫秒时间戳字符串，FORM 模式下与整型表示一致）；`delete`: `cronjob_id: string` | 绑定返回 `cronjob_id` 并回读 `Schedule.list` |

## 4. 实时事件通道（WebSocket / Engine.IO）

- **地址**：`wss://<host>:<port>/sc/socket.io/?EIO=4&transport=websocket`（失败可降级 EIO=3；仅限同源且严格遵循当前 NAS 的 TLS 证书策略）。
- **认证**：仅通过 WebSocket 握手请求头发送 `Cookie: id=<sid>` 与 `X-SYNO-TOKEN`，会话绝不入 URL。
- **帧与重连保护**：
  - 单帧文本/二进制上限 **1 MB（`1,048,576` 字节）**，超限立即断开（`oversizedFrame`）。
  - 仅响应 Engine.IO 握手、命名空间连接、服务端 Ping（回 Pong）与内容变更通知。
  - 指数退避重连，最大退避 **30 秒**；实时通道断开不得阻断 HTTP 列表读取与手动刷新。
  - **可信数据原则**：实时事件**只触发既有 HTTP API 回读**，绝不直接用事件载荷构造或覆写聊天记录。

更多字段级历史观察见：[消息交互契约](../discovery/endpoints/chat.md#chat-message-interaction)、[高级动作记录](../discovery/endpoints/chat.md#chat-advanced-actions)、[实时通道记录](../discovery/endpoints/chat.md#chat-realtime)。
