# 认证、会话与连接

分类：`SYNO.API.Info`、`SYNO.API.Auth` 为官方公开接口；`SYNO.Core.Desktop.Initdata` 与 QuickConnect 中继解析属于内部适配。先遵循[通用标准](common.md)。

主实现：[DsmCapabilityDiscovery.swift](../../../apple/Packages/DsmNetwork/Sources/DsmCapabilityDiscovery.swift)、[DsmAuthenticationService.swift](../../../apple/Packages/DsmNetwork/Sources/DsmAuthenticationService.swift)、[DsmAuthRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmAuthRepository.swift)、[DsmDesktopAppPrivileges.swift](../../../apple/Packages/DsmNetwork/Sources/DsmDesktopAppPrivileges.swift)、[DsmQuickConnectResolver.swift](../../../apple/Packages/DsmNetwork/Sources/DsmQuickConnectResolver.swift)；领域模型：[Authentication.swift](../../../apple/Packages/DsmCore/Sources/Authentication.swift)。

## 1. API 能力清单

| API 名称 | 实测路径 | 实测版本区间 (DSM 7.2.1) | macOS 选择区间 | 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.API.Info` | `entry.cgi` / `query.cgi` | `1...1` | `1...1` | `JSON`（首次发现以 `form` 调用兼容旧版） | 公开 / `read-verified` |
| `SYNO.API.Auth` | `entry.cgi` | `1...7` | `3...7` | `form` | 公开 / `behavior-verified` |
| `SYNO.Core.Desktop.Initdata` | `entry.cgi` | `1...1` | `1...1` | `JSON` | 内部 / `read-verified` |
| QuickConnect `Serv.php` | `https://global.quickconnect.to/Serv.php`（及区域 `control_host`） | `version=1` | `1` | `application/json` | 内部 / `observed` |

## 2. 全量读写接口规范

### 2.1 能力发现（读）

- **领域入口**：`AuthRepository.discover`
- **接口**：`POST /webapi/entry.cgi`（HTTP 404/410 或 DSM 102/103 时回退 `/webapi/query.cgi`），无会话
- **API / Method / Version**：`SYNO.API.Info` / `query` / `1`

**请求参数**

| 参数 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `query` | `string` | 是 | 逗号分隔的 API 名称列表（或 `all`） |

**响应结构（`data`）**

```json
{
  "SYNO.API.Auth": {
    "path": "entry.cgi",
    "minVersion": 1,
    "maxVersion": 7
  },
  "SYNO.Core.Desktop.Initdata": {
    "path": "entry.cgi",
    "minVersion": 1,
    "maxVersion": 1,
    "requestFormat": "JSON"
  }
}
```

- 每个条目包含 `path: String`、`minVersion: Int`、`maxVersion: Int`、`requestFormat: String?`（仅 `"JSON"` 视为 JSON 参数编码，其余视为 `form`）。

### 2.2 登录（写）

- **领域入口**：`AuthRepository.login` / `DsmAuthenticationService.login`
- **接口**：`POST /webapi/<Auth.path>`，无旧会话
- **API / Method / Version**：`SYNO.API.Auth` / `login` / `min(maxVersion, 7)`（区间 `3...7`）

**请求参数**

| 参数 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `account` | `string` | 是 | 登录用户名（非空） |
| `passwd` | `string` | 是 | 登录密码（非空，敏感，禁止写入日志） |
| `session` | `string` | 是 | 固定 `"FileStation"` |
| `format` | `string` | 是 | 固定 `"sid"` |
| `enable_syno_token` | `string` | 条件必填 | 当 `selectedVersion >= 6` 时必传 `"yes"` |
| `otp_code` | `string` | 可选 | 二次验证 6 位动态码（首尾去空白后非空才传；绝不自动重试） |

**响应结构（`data` → `AuthSession`）**

```json
{
  "sid": "<non-empty-string>",
  "synotoken": "<optional-string>",
  "did": "<optional-string>",
  "is_portal_port": false
}
```

- **解码容错**：
  - `sid` 必须非空，否则抛 `invalidResponse`。
  - `is_portal_port` 兼容 `Bool`、`Int`（`!= 0`）和 `String`（`"1"` / `"true"`），缺失默认 `false`。
- **错误语义**：见[通用标准 — 登录上下文错误码](common.md#3-上下文专用错误码)（如 `403/406` 触发 OTP 输入，`404` 表示 OTP 错误，`407` 表示 IP 封锁）。

### 2.3 退出登录（写）

- **领域入口**：`AuthRepository.logout` / `DsmAuthenticationService.logout`
- **接口**：`POST /webapi/<Auth.path>`，携带当前会话 `Cookie` / `_sid` / `SynoToken`
- **API / Method / Version**：`SYNO.API.Auth` / `logout` / 同登录 `selectedVersion`

**请求参数**

| 参数 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `session` | `string` | 是 | 固定 `"FileStation"` |

**响应与容错**：返回空 `success: true`。即使远端退出请求失败，客户端也必须清除本机该 `profileID` 的会话记录，再向调用方返回错误。

### 2.4 获取当前账号模块授权（读，内部）

- **领域入口**：`DsmDesktopAppPrivilegesService.read`
- **接口**：`GET /webapi/<Initdata.path>`，会话**仅通过请求头**（`Cookie` + `X-SYNO-TOKEN`）发送，绝不写入 URL
- **API / Method / Version**：`SYNO.Core.Desktop.Initdata` / `get_user_service` / 固定 `1`（`SYNO.API.Info` 声明 `requestFormat = JSON`；实测 `GET` 传 `launch_app="\"null\""`、`launch_app=null` 或省略 `launch_app` 均可返回 `AppPrivilege` 与 `Session.isLogined`）

**请求参数**

| 参数 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `launch_app` | `string` | 是 | 固定 `"null"` |

**响应结构（`data` → `DsmDesktopAppPrivileges`）**

```json
{
  "Session": {
    "is_admin": true,
    "isLogined": true
  },
  "AppPrivilege": {
    "SYNO.SDS.App.FileStation3.Instance": true,
    "SYNO.SDS.Chat.Application": true,
    "SYNO.SDS.DownloadStation.Application": true,
    "SYNO.SDS.ContainerManager.Application": true,
    "SYNO.SDS.Virtualization.Application": true,
    "SYNO.SDS.AdminCenter.Application": true
  }
}
```

- **安全门禁**：
  - 若 `Session.isLogined == false`，即使外层 `success: true` 也必须视为未认证错误并拒绝使用该授权摘要。
  - 仅解码白名单内的 6 个内置模块键，不保留响应中的其他敏感会话/个人设置数据。
  - 管理员身份 (`is_admin == true`) 不能替代某个具体套件的 `AppPrivilege` 布尔值；某键缺失或为 `false` 时默认无权限。

### 2.5 QuickConnect 路由解析与中继请求（内部）

- **领域入口**：`DsmQuickConnectResolver.resolve(id:)` / `requestRelay(id:)`
- **接口**：`POST https://global.quickconnect.to/Serv.php`（若响应 `env.control_host` 返回区域控制主机，按白名单域名后缀向该主机重试），`Content-Type: application/json`，**绝不携带 NAS 账号、密码、SID 或文件内容**。

**请求 JSON（数组包裹的批量命令）**

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `version` | `int` | 固定 `1` |
| `command` | `string` | 直连解析传 `"get_server_info"`；请求中继传 `"request_tunnel"` |
| `stop_when_error` | `bool` | 固定 `false` |
| `stop_when_success` | `bool` | `get_server_info` 传 `false`，`request_tunnel` 传 `true` |
| `id` | `string` | 固定 `"mainapp_https"` |
| `serverID` | `string` | 用户输入的 QuickConnect ID |
| `is_gofile` | `bool` | 固定 `false` |
| `path` | `string` | 固定 `""` |

**响应 JSON 关键字段**

```json
{
  "errno": 0,
  "server": { "ds_state": "online", "serverID": "...", "pingpong_path": "..." },
  "service": { "port": 5001, "relay_ip": "...", "relay_port": 443 },
  "smartdns": { "host": "...", "lan": ["..."] },
  "sites": ["..."],
  "env": { "control_host": "...", "relay_region": "..." }
}
```

- **安全约束**：
  - 优先探测直连候选（局域网/外网 SmartDNS），全部失败后才调用 `request_tunnel` 获取中继入口。
  - 中继入口必须通过系统 CA 证书信任校验，不允许自签名跳过，且连接后须验证 NAS 身份一致性（`relayIdentityMismatch` 时中止）。
  - 详细域名白名单与版本证据见[中继控制记录](../discovery/endpoints/dsm-account-and-connection.md#quickconnect-relay-control)。

## 3. 跨端不变量与验证入口

- `profile`、账号、会话、证书与异步任务上下文严格隔离；切换 NAS 后迟到响应不得写入新工作区。
- 记住密码与自动登录为两个独立开关；OTP 仅存内存。
- 详细证据与测试入口：[权限摘要证据](../discovery/endpoints/dsm-account-and-connection.md#dsm-desktop-app-privileges)、[网络与认证测试目录](../../../apple/Packages/DsmNetwork/Tests/)、[macOS 测试目录](../../../apple/Apps/DsmMac/Tests/)。
