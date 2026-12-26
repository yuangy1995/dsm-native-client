# Secure SignIn 与 OAuth 内部 API

Secure SignIn 无密码/双重验证与 OAuth 服务的内部接口静态发现记录合并于此；总览与证据入口见[端点索引](INDEX.md)。

<a id="secure-signin-internal"></a>
## Secure SignIn 无密码/双重验证与 OAuth 服务内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `secure-signin-internal` |
| 项目组件标识 | `secure-signin` |
| 所属范围 | Secure SignIn 与 OAuth |
| 能力名称 | Secure SignIn FIDO2/硬件密钥/批准登录/OTP 验证及 OAuth 客户端与令牌管理接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（24 个 API；19 个已提取方法候选、16 个含参数候选、9 个含响应字段/骨架，其中 9 个完成脱敏只读响应骨架核验，5 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.OAUTH.Client` | `v1` / `entry.cgi` (JSON) | `disable` (v1)、`enable` (v1)、`list` (v1) | `id`、`limit`、`offset` | `read-verified`（`list` v1）：`{"client":["object"],"total":"number"}`；静态补充：`client`、`display_name`、`enable`、`id`、`redirect_uri`、`total` | `OAuthService/OAuthService.js` |
| `SYNO.OAUTH.Common` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"token_expired":"number"}` | `OAuthService/OAuthService.js` |
| `SYNO.OAUTH.Log` | `v1` / `entry.cgi` (JSON) | `del` (v1)、`export` (v1)、`list` (v1) | `limit`、`offset` | `read-verified`（`list` v1）：`{"log":["object"],"total":"number"}`；静态补充：`log`、`msg`、`timestamp`、`total` | `OAuthService/OAuthService.js` |
| `SYNO.OAUTH.Token` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`revoke` (v1) | `limit`、`offset`、`id` | `read-verified`（`list` v1）：`{"token":"array","total":"number"}`；静态补充：`display_name`、`expired_time`、`id`、`ip`、`token`、`total` | `OAuthService/OAuthService.js` |
| `SYNO.SecureSignIn.AMFA.Mail.Ex` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SecureSignIn.AMFA.Policy` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `enable_amfa`、`set`、`trust_lock`、`otp_enforce_option` | `read-verified`（`get` v1）：`{"group_list":"string","type":"string","user_list":"string"}`；静态补充：`type`、`enable_amfa`、`trust_lock` | `modules/AdminCenter/admin_center.js` |
| `SYNO.SecureSignIn.AMFA.SuggestConn` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SecureSignIn.Authenticator` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`revoke` (v1)、`revokeAll` (v1) | `authenticator_id`、`authenticators` | `read-verified`（`list` v1）：`{"authenticators":"array"}` | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Authenticator.Ex` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`revokeAll` (v1) | `password`、`username`、`authenticators` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Authenticator.Info` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SecureSignIn.Authenticator.Registration` | `v1–v2` / `entry.cgi` (JSON) | `available` (v1)、`invite` (v2)、`register` (v1) | `password`、`username`、`SynoConfirmPWToken` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Authenticator.Registration.Ex` | `v1–v2` / `entry.cgi` (JSON) | `available` (v1)、`invite` (v2) | `password`、`username`、`SynoConfirmPWToken`、`rs` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Authenticator.Request` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SecureSignIn.Authenticator.Verdict` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.SecureSignIn.Fido.Manage` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`deleteAll` (v1)、`list` (v1)、`update` (v1) | `uid`、`fidos`、`password`、`username`、`keyname` | `read-verified`（`list` v1）：`{"fidos":"array"}` | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Fido.Manage.Ex` | `v1` / `entry.cgi` (JSON) | `deleteAll` (v1)、`list` (v1)、`update` (v1) | `fidos`、`password`、`username`、`keyname`、`uid` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Fido.Register` | `v1` / `entry.cgi` (JSON) | `get_attest` (v1)、`register` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Fido.Register.Ex` | `v1` / `entry.cgi` (JSON) | `get_attest` (v1)、`register` (v1) | `password`、`username` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Method` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`set` (v1) | `password`、`username`、`SynoConfirmPWToken`、`mode`、`status` | `read-verified`（`get` v1）：`{"auth_type":"array","mode":"string","status":"string","time":"number"}` | `SecureSignIn/SecureSignIn.js`、`SecureSignIn/login-dist/SecureSignInLogin.js` |
| `SYNO.SecureSignIn.Method.Admin` | `v1` / `entry.cgi` (JSON) | `disable` (v1)、`get` (v1)、`reset` (v1) | `account`、`keep_amfa_settings` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js`、`modules/ResetAdminApp/ResetAdminApp.js` |
| `SYNO.SecureSignIn.Method.Ex` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `password`、`username`、`SynoConfirmPWToken`、`mode`、`status` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Package` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_one` (v1)、`set` (v1) | `enabled` | `read-verified`（`get` v1）：`{"account_status":"boolean","enabled":"boolean"}` | `SecureSignIn/SecureSignIn.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.SecureSignIn.Package.Ex` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `password`、`username` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.SecureSignIn.Package.Request` | `v1` / `entry.cgi` (JSON) | `available` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
