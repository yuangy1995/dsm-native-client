# API 通用标准

适用于 macOS、iPhone、iPad、Android 和 Windows 的网络调用层。本页以 macOS 共享网络层（`apple/Packages/DsmNetwork`）为基准，定义跨端统一遵循的传输协议、能力发现、参数编码、会话认证、错误码映射与写操作结果规范。先读本页，再进入[功能目录](../README.md)。

## 分层与单一事实来源

原生 UI → 平台状态模型 → Repository → 请求/响应适配 → HTTPS/会话。跨端对齐输入、输出、权限和失败后的行为，不复制 SwiftUI/AppKit 或平台持久化格式。

| 事实 | 唯一维护位置 |
| --- | --- |
| 请求编码与会话注入 | [DsmRequest.swift](../../../apple/Packages/DsmNetwork/Sources/DsmRequest.swift) |
| HTTP/DSM 响应信封与大小保护 | [DsmAPIClient.swift](../../../apple/Packages/DsmNetwork/Sources/DsmAPIClient.swift) |
| 客户端能力清单与版本区间（207 项） | [DsmCapabilityDiscovery.swift](../../../apple/Packages/DsmNetwork/Sources/DsmCapabilityDiscovery.swift) |
| 错误分类与码表 | [DsmErrorMapper.swift](../../../apple/Packages/DsmNetwork/Sources/DsmErrorMapper.swift)、[DsmErrorMapping.kt](../../../android/app/src/main/java/io/github/qwertyuiop1995/dsmnativeclient/network/DsmErrorMapping.kt)、[DsmApiClient.Transport.cs](../../../windows/src/LanStash.Infrastructure/Transport/DsmApiClient.Transport.cs) |
| 写操作结果语义 | [MutationResult.swift](../../../apple/Packages/DsmCore/Sources/MutationResult.swift)、[Schema](../../../contracts/schemas/mutation-result.schema.json) |
| 合成请求快照目录（自动生成） | [请求参数目录](requests.md) |
| 私有接口真实观察与兼容索引 | [发现记录](../discovery/README.md)、[环境索引](../discovery/environments/INDEX.md)、[兼容索引](../../../contracts/private-api/compatibility.json) |

## 基础地址、能力发现与版本选择

1. **基础地址约束**：所有业务请求必须走 `https://<host>:<port>/webapi/<path>`；拒绝 `http://`（仅允许显式配置本地/测试外默认 HTTPS）、拒绝在基础地址中携带 `user/password/query/fragment`，拒绝 `path` 以 `/` 开头或包含空段、`.`、`..`。
2. **能力发现流程**：
   - 无凭据调用 `SYNO.API.Info` v1 `method=query`，`query=<逗号分隔的 API 名称或 all>`。
   - 优先请求 `/webapi/entry.cgi`；**仅在 HTTP 404/410 或 DSM 错误码 102/103 时回退 `/webapi/query.cgi`**，不得因 TLS 错误、认证失败或超时随意切入口。
   - 响应信封 `data` 是以 API 名称为键的对象：
     ```json
     {
       "SYNO.FileStation.List": {
         "path": "entry.cgi",
         "minVersion": 1,
         "maxVersion": 2,
         "requestFormat": "JSON"
       }
     }
     ```
   - `requestFormat` 缺失或非 `"JSON"` 时按 `form` 处理；`minVersion > maxVersion` 或 `path` 非法时丢弃该能力。
3. **版本协商规则**：
   - `selectedVersion = min(server.maxVersion, clientPreferred.upperBound)`，且必须 `>= max(server.minVersion, clientPreferred.lowerBound)`；无交集则 `selectedVersion = nil`（视为不支持）。
   - **固定版本操作**：当业务接口要求固定版本（如 `v2` / `v3` / `v4`）时，必须二次核对 `server.minVersion <= required && required <= server.maxVersion`，不可盲传 `maxVersion`。
4. **单点降级**：缺少某个 API 仅关闭依赖它的入口，不阻断其他模块，不得把能力缺失或权限拒绝伪装成空列表。

## 请求编码标准

默认使用 `POST` + `Content-Type: application/x-www-form-urlencoded; charset=utf-8`，请求头带 `Accept: application/json`。固定控制字段为 `api`、`version`、`method`，所有键按字典序排列后按 RFC 3986（仅保留 `A-Za-z0-9-._~`）进行 UTF-8 百分号编码。

> **关键坑点**：`requestFormat = "JSON"` **不是**把 HTTP Body 改为 `application/json`，而是仍以表单键发送，但**每个业务参数的值**必须是 JSON 编码后的文本（特别是字符串必须带双引号和转义）。

| 参数类型 | `requestFormat = form` 编码结果 | `requestFormat = JSON` 编码结果 | 示例 |
| --- | --- | --- | --- |
| `string` | 原始字符串 | JSON 字符串（带引号） | `form`: `hello`；`JSON`: `"hello"` |
| `integer` | 十进制整数 | 十进制整数 | `100` |
| `boolean` | `true` / `false` | `true` / `false` | `true` |
| `stringArray` | JSON 字符串数组 | JSON 字符串数组 | `["a","b"]` |
| `integerArray` | JSON 整数数组 | JSON 整数数组 | `[1,2,3]` |
| `object` | JSON 对象文本 | JSON 对象文本 | `{"base":72806,"nano":11}` |
| `objectArray` | JSON 对象数组文本 | JSON 对象数组文本 | `[{"id":1}]` |

特殊传输（`multipart/form-data` 文件上传、二进制缩略图/原文件下载、`Range` 流媒体、WebSocket 实时通道）由对应模块单独规定；下载二进制前必须先检测是否返回了 JSON 错误体（如 `{"success":false,"error":{"code":...}}`），防止把 JSON 报错写入本地文件。

## 会话认证与隐私边界

| HTTP 方法 | Cookie 请求头 | CSRF 请求头 | 表单正文凭据 | URL Query 凭据 |
| --- | --- | --- | --- | --- |
| `POST`（默认） | `Cookie: id=<sid>` | `X-SYNO-TOKEN: <synoToken>`（存在时） | `_sid=<sid>` 及 `SynoToken=<synoToken>`（存在时） | 禁止 |
| `GET`（下载/缩略图/Initdata） | `Cookie: id=<sid>` | `X-SYNO-TOKEN: <synoToken>`（存在时） | 无 | **严格禁止** |
| `POST multipart`（上传） | `Cookie: id=<sid>` | `X-SYNO-TOKEN: <synoToken>`（存在时） | `_sid` / `SynoToken` 表单字段（视接口） | **严格禁止** |

- `sid` 仅允许字符集 `A-Za-z0-9-_.~`，校验不通过时拒绝构造 `Cookie` 头。
- 凭据严格绑定 `profileID`、源站与证书；跨重定向、流媒体、外部下载和控制台绝不能将 NAS 会话泄露给第三方域。
- 平台安全存储实现见[安全基线](../../security/SECURITY_BASELINE.md)。

## 响应信封与统一错误码表

### 1. 标准 JSON 响应信封

```json
// 成功
{ "success": true, "data": { ... } }
// 或无返回体写操作
{ "success": true }

// 失败
{ "success": false, "error": { "code": 105, "errors": [ ... ] } }
```

> **通用容错解码规则（五端统一）**：
> - 未知 JSON 字段必须忽略，不得导致解码失败。
> - DSM 不同版本间同一数值字段偶尔会以数字、数字字符串（如 `"1024"`）或 `null` 返回，适配器应对易变字段做宽松标量解码。
> - **顶层数组与空对象 / `data: null` 特例**：少量 DSM 接口直接把 `data` 返回为顶层 JSON 数组（实测已确认：`Core.Network.Ethernet.list` v1/v2、`Core.Security.DoS.get` v2、`Core.EventScheduler.list` v1、`Core.TaskScheduler.get_history_status_list` v1、`Docker.Registry.tags` v1、`Foto.Setting.TeamSpace.list_permission` v1）；`Docker.Project.list` 无项目时实测返回空对象 `{}`（部分版本或异常分支可为 `data: null`）。解析器须按各接口规范解码，不可假设 `data` 恒为非空 JSON 对象。
> - 批量操作与异步任务即使外层 `success: true`，仍必须检查内层 `errors` / `finished` / `status` 与最终回读结果。

### 2. HTTP 状态码与通用 DSM 错误码映射

| 来源与错误码 | 公共错误分类 (`AppErrorCategory`) | `isRetryable` | 客户端处理策略 |
| --- | --- | --- | --- |
| HTTP `401` | `authenticationRequired` | `false` | 失效旧会话，引导重新登录 |
| HTTP `403`（认证上下文） | `authenticationRequired` | `false` | 视作认证失败 |
| HTTP `403`（业务上下文） | `permissionDenied` | `false` | 提示无权限，不自动提权或换号 |
| HTTP `5xx` | `serverBusy` | `true` | 只读可受控重试；写操作视作结果未知，禁止盲目重发 |
| HTTP 其他 `4xx` / 响应超限 / 解码失败 | `invalidResponse` | `false` | 保留错误，不补空列表或默认值 |
| DSM `102`、`103` | `apiUnavailable` | `false` | 接口或方法不存在，关闭对应入口 |
| DSM `104` | `versionUnsupported` | `false` | 版本不支持，降级或关闭入口 |
| DSM `105` | `permissionDenied` | `false` | 当前会话无权执行该操作 |
| DSM `106`、`107`、`119` | `authenticationRequired` | `false` | 会话超时/被踢/SID 失效，需重新登录 |
| DSM `109`、`110`、`111`、`117`、`118` | `serverBusy` | `true` | 系统忙/网络内部错误；写操作先查状态再决策 |
| DSM `150` | `networkUnavailable` | `false` | 源 IP 切换导致会话校验不通过，提示重连 |
| DSM `404`、`408`、`900`（通用） | `notFound` | `false` | 目标不存在 |
| DSM `1300` / `1400` | `unknown` | `true` | 临时性内部错误 |
| DSM `1301`、`1401`–`1405` | `invalidResponse` | `false` | 参数或状态不合法 |

### 3. 上下文专用错误码

- **登录上下文（`SYNO.API.Auth`）**：
  - `400`：账号或密码错误（`authenticationRequired`）
  - `401`：账号已停用（`authenticationRequired`）
  - `402`：账号无登录权限（`permissionDenied`）
  - `403`、`406`：要求输入二次验证 OTP（`otpRequired`）
  - `404`（已提交 OTP 时）：OTP 验证码无效（`otpRequired`）
  - `407`：IP 被自动封锁（`permissionDenied`）
  - `408`：密码已过期（`authenticationRequired`）
  - `409`、`410`：密码需修改/受策略限制（`authenticationRequired`）
- **File Station 上下文**：`407`、`411` 映射为 `permissionDenied`。
- **模块专用已实测错误码**：
  - `114` / `120`：缺少必填参数或参数校验不通过（`error.errors` 常给出缺失字段名与原因）。
  - `801`（Synology Photos 共享空间）：NAS 未启用共享空间时，全部 `SYNO.FotoTeam.*` 接口统一返回 `801`。
  - `1202`（Container Manager）：Docker 映像拉取明确失败终态。
  - `4501`（套件中心 `Package.Setting.Volume.get`）：未配置或无可选默认安装卷（`volume_status: "unknown"`）。
- **传输层错误（`URLError`）**：超时 → `timeout (retryable)`；断网/找不到主机 → `networkUnavailable (retryable)`；证书不可信/过期/未知根 → `tlsUntrusted (non-retryable)`；任务取消 → `cancelled (non-retryable)`。

> `isRetryable = true` 仅描述错误性质，**绝不授权对结果未知或危险写操作自动重试**。

## 写操作结果规范 (`MutationResult`)

所有写操作保留显式结果状态，禁止简化为 `Bool`：

| 状态 | 含义 | 客户端下一步 |
| --- | --- | --- |
| `confirmedSuccess` | 已通过最终回读确认远端生效 | 刷新界面并结束操作 |
| `confirmedFailure` / `permissionDenied` / `unsupported` | 明确失败或被拒，未生效 | 显示清晰原因与恢复入口 |
| `submittedButUnverified` | 请求可能已达 NAS，但断线/超时/5xx 致最终状态未知 | 锁定重复提交，仅允许按原目标只读复查 |
| `partialSuccess` | 批量操作部分成功、部分失败 | 保留逐项结果，仅重试未完成项 |
| `cancelledBeforeSubmission` | 发送前取消 | 无远端副作用 |
| `cancellationRequestedAfterSubmission` | 提交后请求停止/取消 | 继续只读查询已完成部分，不自动回滚或重放 |

## 证据等级约定

本目录各模块接口表均标注证据等级，严格区分事实边界：
- `official-doc`：Synology 官方公开 API 指南定义；
- `behavior-verified`：已在真实 DSM 上观察完整写入与最终结果回读；
- `read-verified`：已在真实 DSM 上只读调用核验响应字段名与类型；
- `static`：已对照 DSM 官方前端 JS 脚本静态核对方法与参数；
- `macOS-client`：以 macOS 共享网络层实现为基准，尚未在当前实机完成全部写路径验证。

## 跨端迁移与回归要求

新增或修改共享模型/Repository 签名必须评估五端影响。每个写操作至少覆盖：提交前失败、提交并回读成功、提交后网络中断（`submittedButUnverified`）、回读失败、部分成功、提交后取消及同身份重复提交保护。

### 认证位置与候选边界

File Station GET/上传的会话秘密不得进入 URL。旧请求样例可能保留历史认证位置，仅用于既有测试快照，不覆盖本页安全规则。静态资料仅含 API 名称而缺版本、路径或方法时保持零猜测请求（例如仅在 `SYNO.API.Info` 注册表发现但未知方法的后台接口；`SYNO.Core.ExternalDevice.Printer.BonjourSharing` 已在 DSM 7.2.1-69057 Update 13 完成 `get` v1 只读核验，写契约仍未确认）。平台适配缺口见[已知限制](../../progress/KNOWN_LIMITATIONS.md)。
