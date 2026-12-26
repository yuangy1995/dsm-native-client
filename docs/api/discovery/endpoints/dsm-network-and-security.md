# 网络、安全、时间与服务设置

同一功能域的内部接口定义合并于此；每个端点以稳定标识锚点定位，总览与证据入口见[端点索引](INDEX.md)。

<a id="dsm-ethernet-settings"></a>
## DSM 物理网卡设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-ethernet-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板网络设置 |
| 能力名称 | 物理网卡读取与配置 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Network.Ethernet` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | 列表 v2；详情与设置 v1 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

参数：

| 参数 | 类型 | 必需 | 含义 | 脱敏示例 |
| --- | --- | --- | --- | --- |
| `ifname` | `string` | 详情读取需要 | 稳定网卡标识 | `eth0` |
| `configs` | `object[]` | 设置需要 | 只包含目标网卡的一项配置 | 使用完全合成的 DHCP 配置 |
| `use_dhcp` | `boolean` | 设置需要 | 是否自动获取 IPv4 设置 | `true` |
| `ip`、`mask`、`gateway`、`dns` | `string` | 静态 IPv4 时需要 | 地址配置 | Fixture 不保存地址值 |
| `is_default_gateway` | `boolean` | 设置需要 | 是否作为默认网关 | `false` |
| `mtu` | `integer` | 设置需要 | MTU | `1500` |
| `enable_vlan`、`vlan_id` | 多类型 | 按 VLAN 状态 | VLAN 开关与标识 | `false` / 不提交 |

设置只发送用户正在编辑的单张网卡，不得把读取到的其他网卡配置整体回写。

### 响应与错误

成功响应结构：

```json
{
  "success": true,
  "data": {
    "ifname": "eth0",
    "use_dhcp": true,
    "mtu": 1500,
    "enable_vlan": false
  }
}
```

| 字段 | 类型 | 必需 | 版本差异 | 客户端处理 |
| --- | --- | --- | --- | --- |
| `interfaces` | `array` | 列表需要 | 部分响应直接返回数组 | 兼容两种容器后逐项读取 |
| `ifname` | `string` | 是 | 无已知差异 | 只接受 `eth` 开头的安全标识 |
| `use_dhcp` | `boolean` | 详情需要 | 无已知差异 | 决定是否读取静态 IPv4 字段 |
| `mtu` / `mtu_config` | `number` | 否 | 字段名可能不同 | 兼容读取，提交统一使用 `mtu` |

错误与权限：

| 场景 | 错误语义 | 是否可重试 | 降级或恢复 |
| --- | --- | --- | --- |
| API 或版本未发现 | 当前环境不支持 | 否 | 关闭网卡编辑入口 |
| 权限不足 | 当前账号不能修改网络 | 否 | 提示使用具备网络管理权限的账号 |
| 提交前读取失败 | 未发送设置 | 按错误类型 | 保留编辑内容，修复连接后重试 |
| 提交时断网或超时 | 可能已经应用 | 否 | 使用新地址或原地址重新连接并核对 |
| 提交后回读失败或不一致 | 最终状态未确认 | 否 | 重新连接并刷新，不自动再次提交 |

### 版本验证

| 环境标识 | 证据等级 | 接口版本 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | list v2；get/set v1 | 只读结构和网页请求已记录；未执行写行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

### 能力探测与降级

- 启用条件：运行时发现 `SYNO.Core.Network.Ethernet` 且版本范围可用。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 接口缺失：网卡页独立降级，不阻断文件浏览等主流程。
- 字段缺失或类型变化：无法构造完整网卡时忽略该项，不提交猜测字段。
- 权限不足：不提升权限，不尝试其他账号。
- 网络失败：提交前失败可以修复后重试；提交后失败必须先重新连接并回读。
- 替代的官方 API：当前项目未找到满足 DSM 物理网卡配置需求的公开 API。
- 功能开关：NAS 设置模块开关、运行时能力发现与网卡编辑入口共同控制。

### 安全与副作用

- 会读取的数据类别：网卡状态、地址配置、默认网关、MTU 与 VLAN 设置。
- 可能产生的副作用：当前连接中断、NAS 地址变化、默认路由或 VLAN 改变。
- 所需权限：由 DSM 返回的能力和当前会话权限决定。
- 重复提交保护：Android/Apple Repository 与 macOS 模型均按稳定网卡标识阻止并发保存。
- 写后结果校验：按 `ifname` 回读所有已提交字段；未知结果不得自动重放。
- 临时数据清理：不生成 HAR、响应转储或含地址的 Fixture。

### 未验证事项

<a id="dsm-proxy-settings"></a>
## DSM 互联网代理设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-proxy-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板网络代理 |
| 能力名称 | HTTP 代理开关、地址与端口 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `high` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Network.Proxy` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | v1 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

| 方法 | 参数 | 类型 | 必需 | 含义 | 合成示例 |
| --- | --- | --- | --- | --- | --- |
| `get` | 无 | - | - | 读取代理开关、地址与端口 | - |
| `set` | `enable` | `boolean` | 是 | 启用或停用互联网代理 | `true` |
| `set` | `http_host` | `string` | 启用时 | 不含协议和路径的代理主机 | `proxy.example.invalid` |
| `set` | `http_port` | `integer` | 启用时 | 代理端口 | `3128` |

启用代理时，客户端先去除地址两端空白，拒绝协议、路径、查询、用户信息和内部空白，
并验证端口位于 1 到 65535。客户端不读取、保存或提交代理密码。

### 响应、错误与恢复

读取响应必须包含 `enable`；2026-12-25 DSM 7.2.1-69057 Update 13 `Proxy.get` v1 实测无论启用或禁用态（`enable=false`），`http_port` 与 `https_port` 均返回十进制数字字符串 `string(digits)`（保留已保存端口号，非原生整数），解码须同时兼容数字字符串与整数。启用代理时，保存结果按开关、地址和端口三个实际变化字段
分别回读计数。停用代理时只校验开关，不把 DSM 保留的旧地址和端口误判为失败。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| 地址或端口无效 | 提交前确认失败 | 修正地址与端口 |
| API 未发现 | 不支持 | 不发送读取或写请求 |
| 权限不足 | 权限拒绝 | 使用具备网络管理权限的账号 |
| 提交后所有变化字段匹配 | 确认成功 | 使用回读值更新界面 |
| 只有部分变化字段匹配 | 部分成功 | 重新读取开关、地址和端口后逐项核对 |
| 提交断网、超时或响应无效 | 结果未知 | 不自动重放，先重新读取 |
| 回读失败或提交后取消 | 已提交结果未确认 | 恢复连接后重新读取 |
| 同时再次保存 | 重复提交冲突 | 等待当前保存结束 |

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | 能力范围、读取结构和网页请求已有记录；写入只完成合成请求、故障注入与模型测试，未执行真实行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明客户端请求和恢复语义稳定，不将当前环境提升为
`behavior-verified`。

### 能力探测与降级

- 未发现 `SYNO.Core.Network.Proxy` 时不读取或提交设置。
- 缺少 `enable` 时视为无效响应，不显示可能错误的状态。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 提交前失败可以在修正条件后重试；提交开始后的异常必须先回读。
- 代理设置失败不阻断文件、照片、消息或其他 NAS 设置。
- 当前项目未找到覆盖该控制面板设置的统一公开写 API。

### 安全与副作用

- 启用或修改代理可能中断 NAS 的更新、套件、通知及其他外网访问。
- Repository 与 macOS 模型共同阻止并发保存。
- 请求 Fixture 只使用 `.example.invalid` 合成地址，不记录真实代理、账号、密码、NAS
  地址、会话或完整 DSM 响应。
- 当前批次不安装代理 CA，不改变证书信任、防火墙、DNS 或默认网关。

### 未验证事项

- 不同 DSM build、权限、认证代理和直连/QuickConnect 组合下的真实写入副作用尚未验证。
- DSM 对无效域名、IPv6、认证代理和不可达代理的具体错误码尚未收集。
- 各端源码与合成结果不能证明真实设置写入；当前状态与专用目标验收见平台矩阵及已知限制。
- Windows 实机读取为 `PENDING_USER_VALIDATION`：在已记录版本、具备对应读取权限的
  测试环境核对开关和可用端口；读取失败应提示恢复，不应变为关闭。仅回传版本类别、
  操作和脱敏错误分类，不回传地址、账号或原始响应。写入口继续关闭，不做真实写探测。

<a id="dsm-ddns-settings"></a>
## DSM DDNS 设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-ddns-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板外部访问与 DDNS |
| 能力名称 | 服务商列表、连接测试、记录保存、地址更新与删除 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.DDNS.Provider`、`SYNO.Core.DDNS.Record` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | v1 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

| API 与方法 | 参数 | 类型 | 必需 | 含义 | 合成示例 |
| --- | --- | --- | --- | --- | --- |
| `Provider.list` | 无 | - | - | 读取可用服务商和字段要求 | - |
| `Record.list` | 无 | - | - | 读取已有 DDNS 记录 | - |
| `Record.test` | 记录字段 | 混合 | 是 | 仅测试当前服务商、主机名和凭据组合 | 合成域名与脱敏凭据 |
| `Record.create` | 记录字段 | 混合 | 新建时 | 新建记录 | 合成域名与脱敏凭据 |
| `Record.set` | 记录字段 | 混合 | 编辑时 | 更新已有记录 | 合成域名与脱敏凭据 |
| `Record.update_ip_address` | 无 | - | - | 请求 DSM 立即更新当前记录地址 | - |
| `Record.delete` | `id` | `stringArray` | 是 | 删除指定服务商记录 | `["Example"]` |

记录字段包括 `provider`、`hostname`、`username`、`passwd`、`enable`、`heartbeat`、
`net`、`ip`、`ipv6`、`interface_v4` 和 `interface_v6`。客户端只在当前连接测试或保存
请求中持有密码或密钥；请求 Fixture 只记录字段存在且标记为脱敏，不保存凭据值。

### 独立操作、结果与恢复

连接测试、记录保存、立即更新和删除是四个独立副作用边界：

1. 连接测试只调用 `Record.test`，不会创建、编辑、立即更新或删除记录。
2. 保存只调用一次 `Record.create` 或 `Record.set`，随后重新列出记录并按服务商、
   主机名、账号、启用状态和心跳设置逐字段核对。
3. 立即更新只调用一次 `Record.update_ip_address`，随后确认记录列表仍可重新读取。
4. 删除只调用一次 `Record.delete`，随后确认目标服务商记录已经从列表消失。

测试成功只说明 DSM 接受当前测试请求，不代表记录已经保存。立即更新返回成功并重新
载入列表，只说明 DSM 接受更新请求且列表仍可读取，不证明公网 DNS 已完成传播，也不
证明公共解析器已经收敛到 NAS 当前地址。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| 服务商、主机名、账号或必需密码无效 | 提交前确认失败 | 修正输入 |
| API 未发现或版本不足 | 不支持 | 不发送读取或写请求 |
| 权限不足 | 权限拒绝 | 使用具备外部访问设置权限的账号 |
| 同服务商正在测试、保存或删除 | 重复提交冲突 | 等待当前操作结束 |
| 立即更新与其他 DDNS 写操作重叠 | 重复提交冲突 | 等待当前操作结束 |
| 测试明确成功或失败 | 仅报告测试结果 | 用户另行决定是否保存 |
| 保存后记录逐字段匹配 | 确认成功 | 使用回读列表刷新界面 |
| 删除后目标记录消失 | 确认成功 | 使用回读列表刷新界面 |
| 保存或删除超时，但单次回读确认目标状态 | 确认成功 | 不重放请求 |
| 保存、删除或立即更新结果无法确认 | 已提交结果未确认 | 恢复连接后重新读取，不自动重放 |
| 提交后取消 | 已提交结果未确认 | 重新读取记录后再决定 |

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | 能力范围、读取结构和网页请求已有记录；写入只完成源码审查、合成请求、故障注入与模型测试，未执行真实 DDNS 写行为 | 2026-07-31 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明客户端请求参数、操作隔离和恢复语义稳定，不将当前环境
提升为 `behavior-verified`。

### 能力探测与降级

- `Provider` 或 `Record` v1 未发现时，不读取或提交 DDNS 设置。
- 服务商不存在、编辑目标不存在或新建时目标已存在均在提交前拒绝。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 保存和删除遇到可能已经提交的超时或断线时只回读一次，不重放写请求。
- 立即更新没有可证明公网 DNS 传播结果的状态字段，未知结果不得自动重放。
- DDNS 操作失败不阻断文件、照片、消息或其他 NAS 设置。
- 当前项目未找到覆盖这些控制面板能力的统一公开写 API。

### 安全与副作用

- 保存凭据可能改变 DSM 与外部 DDNS 服务商的认证状态；删除会停止对应记录更新。
- 2026-09-17 Windows 合成复核及 Apple 源码修正：明确拒绝不得被恰好匹配的旧配置
  或其他来源的删除覆盖为成功。仅换凭据且丢失接受响应时，列表不能证明新密码已保存，
  必须报告未确认；不得自动重新测试或重放保存。Windows 此情形维持同会话协调器的
  挂起状态，需通过官方界面人工核对；客户端不提供未经验证的强制解锁入口。
- 测试或立即更新响应丢失时，Windows 缓存该请求的未知结果而不重发；这类瞬时动作
  无法从列表恢复，不占用永久挂起锁。后续新动作必须是用户重新确认的新请求。
- 用户名和密码只用于当前请求，不写入日志、Fixture 或客户端持久化。
- 合成测试请求只使用 `.example.invalid` 域名与合成服务商；Fixture 仍将主机名和凭据
  标记为脱敏，不记录真实域名、公网地址、账号、NAS 地址、会话或完整 DSM 响应。
- 本批次不修改 DNS 服务器、默认网关、防火墙、证书信任或 QuickConnect 设置。

### 未验证事项

- 不同 DSM build、套件版本、权限、服务商和直连/QuickConnect 组合下的真实写入副作用
  尚未验证。
- 服务商特定错误码、频率限制、双因素认证、IPv6 和外部地址探测差异尚未收集。
- `update_ip_address` 被接受后的公网 DNS 传播时间与公共解析器收敛没有权威状态字段。
- Android 调用链已迁移，但尚未做设备及真实 DSM/服务商写行为验收；Windows 已有
  读取、四操作核心及原生调用链合成证据；iPhone 与 iPad 的真实服务商写行为仍未验证。
- Apple 共享层先前新增明确拒绝与仅换密码超时回归时，Windows 环境无 Swift，测试未运行；
  Mac 界面层也移除凭旧列表把拒绝/未知转为成功的覆盖，并补对应模型回归。
  2026-10-05 已完成 Apple 共享回归、Mac 双架构构建与两端移动回归，真实行为仍待用户验证。Android 不修改源码，需后续
  核查相同错误映射；该次修正没有改变请求字段或现有真实环境证据等级。

<a id="dsm-printer-bonjour-sharing"></a>
## DSM 打印机 Bonjour 共享内部 API

端点标识：`dsm-printer-bonjour-sharing`（组件 `dsm-core`，分类 `internal`，风险 `medium`）。

历史基线 `lab-a-dsm-7-2-1-69057-u12-20260729`（2026-08-03）仅保留静态候选 `SYNO.Core.ExternalDevice.Printer.BonjourSharing` 与 `get`（`static`）。2026-12-25 待归属观察（DSM `7.2.1-69057 Update 13`，见[环境索引](../environments/INDEX.md#2026-12-25-full-api-static-discovery)）在 `SYNO.API.Info` 核实该接口注册为 `v1`、`entry.cgi`、`JSON`，只读调用 `get` v1 返回 `{"enable_bonjour_support": bool}`（`read-verified`）。写入参数、权限与错误码仍未验证；五端均保持关闭且不得将其与通用文件服务 Bonjour/Avahi 设置混用。

<a id="dsm-security-settings"></a>
## DSM 安全防护与防火墙设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-security-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板安全性与防火墙 |
| 能力名称 | 自动封锁、拒绝服务防护、防火墙通知与防火墙开关 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Security.AutoBlock`、`SYNO.Core.Security.DoS`、`SYNO.Core.Security.Firewall`、`SYNO.Core.Security.Firewall.Conf`、`SYNO.Core.Security.Firewall.Profile.Apply` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | DoS 读写 v2；其余 v1 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

参数：

| API / 方法 | 参数 | 类型 | 必需 | 含义 | 脱敏示例 |
| --- | --- | --- | --- | --- | --- |
| AutoBlock `set` | `enable`、`attempts`、`within_mins`、`expire_day` | 多类型 | 是 | 自动封锁开关、失败次数、统计时间与到期天数 | `true`、`5`、`10`、`7` |
| DoS `get` / `set` | `configs` | `object[]` | 是 | 按网卡标识读取或设置拒绝服务防护 | `eth-synthetic` |
| Firewall.Conf `set` | `enable_port_check` | `boolean` | 是 | 防火墙通知开关 | `true` |
| Firewall `set` | `set_type` | `string` | 关闭时需要 | 使用专用动作关闭防火墙 | `disable` |
| Firewall.Profile.Apply `start` | `name`、`profile_applying` | 多类型 | 开启时需要 | 应用 NAS 已返回的当前防火墙配置档 | `synthetic-profile`、`false` |
| Firewall.Profile.Apply `status` | `task_id` | `string` | 任务轮询需要 | 查询配置档应用任务 | 仅使用运行时返回值，不保存 Fixture |

客户端只提交实际变化的子操作。防火墙配置档名称必须来自同一次预检读取，不能由用户
输入、翻译文案或客户端猜测。

### 响应与错误

读取响应按各接口分别返回自动封锁字段、网卡防护列表、防火墙开关、当前配置档名称和
防火墙通知开关。配置档应用由 `start` 返回任务标识，随后轮询 `status`，最终调用
`stop` 清理已完成的任务上下文。

| 场景 | 错误语义 | 是否可重试 | 降级或恢复 |
| --- | --- | --- | --- |
| API 或所需版本未发现 | 当前环境不支持对应设置 | 否 | 保持该项只读或隐藏写入口 |
| 权限不足 | 当前账号不能修改安全设置 | 否 | 提示使用具备安全管理权限的账号 |
| 预检失败 | 尚未提交任何设置 | 按错误类型 | 保留编辑内容，恢复连接后重新读取 |
| 中途明确拒绝 | 先前子操作可能已经完成 | 否 | 停止后续提交并回读全部目标字段 |
| 提交断网、超时或响应无效 | 当前子操作结果未知 | 否 | 回读当前状态；回读失败时禁止自动重放 |
| 配置档任务超时或提交后取消 | 防火墙开关结果未知 | 否 | 停止自动轮询，刷新并核对当前状态 |
| 完整回读只有部分字段符合 | 部分成功 | 否 | 显示已重新读取的状态，要求逐项核对 |

### 版本验证

| 环境标识 | 证据等级 | 接口版本 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | DoS v2；其余 v1 | 只读结构和网页请求已有记录；本批次只完成合成请求与故障注入测试，未执行写行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

### 能力探测与降级

- 启用条件：预检一次性确认所有实际变化所需的 API 与版本，并成功读取当前设置。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 接口缺失：只关闭依赖该接口的设置，不阻断文件浏览等主流程。
- 字段缺失或类型变化：不能构造完整当前状态时不提交猜测值。
- 权限不足：不提升权限、不切换账号、不继续后续子操作。
- 网络失败：提交前失败可在恢复后重试；提交开始后必须先回读，不自动再次保存。
- 替代的官方 API：当前项目未找到覆盖这些 DSM 安全设置的公开 API。
- 功能开关：NAS 设置模块开关、运行时能力发现和当前环境兼容记录共同控制。

### 安全与副作用

- 会读取的数据类别：安全开关、失败次数策略、网卡标识、防火墙状态和配置档显示名称。
- 可能产生的副作用：登录封锁策略改变、网络防护改变、已有连接或新连接被防火墙阻止。
- 所需权限：由 DSM 返回的能力和当前会话权限决定。
- 重复提交保护：Repository 与 macOS/Android 模型均阻止并发安全设置保存。
- 写后结果校验：按四个稳定子操作整体回读并计数；部分成功和未知结果不得自动重放。
- 临时数据清理：不生成 HAR、响应转储、任务标识或含设备信息的 Fixture。

### 未验证事项

### 字段语义修正

官方控件 `name=enable_port_check` 绑定 `firewall_enable_port_detect`，当前中文为
“启用防火墙通知”：服务或应用被防火墙阻挡时通知用户并提供解锁选项。该字段不是
防端口扫描。macOS 双语文案已修正；共享模型的历史属性名为保持源码兼容暂不重命名，
不得以属性名推断安全功能。Windows/Android 需在后续 UI 切片同步含义，未修改。
旧 `security/set-port-scan` 样本路径保留作为稳定标识，仅解释更新，不修改传输字段。
macOS 按用户授权保留现有可用写入口，去除仅实测证据不足的产品禁用含义；实际
权限、预检、确认、重复提交与回读不变。没有新增真实安全设置写入证据。

<a id="dsm-terminal-settings"></a>
## DSM 远程终端设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-terminal-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板远程终端 |
| 能力名称 | SSH、Telnet 与 SSH 端口 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Terminal` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | 客户端范围 v1-v3，使用运行时共同支持的版本 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

| 方法 | 参数 | 类型 | 必需 | 含义 | 合成示例 |
| --- | --- | --- | --- | --- | --- |
| `get` | 无 | - | - | 读取 SSH、Telnet 与 SSH 端口 | - |
| `set` | `enable_ssh` | `boolean` | 是 | 启用或停用 SSH | `true` |
| `set` | `enable_telnet` | `boolean` | 是 | 启用或停用 Telnet | `true` |
| `set` | `ssh_port` | `integer` | 设备返回端口时 | SSH 监听端口 | `2222` |

保存前验证端口位于 1 到 65535，并确认 API 能力。一次 `set` 请求包含当前表单中的
完整 SSH、Telnet 与可用端口值；结果按实际变化字段分别回读计数。

### 响应、错误与恢复

读取响应必须包含 `enable_ssh` 与 `enable_telnet`，`ssh_port` 仅在 DSM 返回有效值时
允许修改。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| 端口无效 | 提交前确认失败 | 修正为 1 到 65535 |
| API 未发现 | 不支持 | 不发送写请求并关闭设置入口 |
| 权限不足 | 权限拒绝 | 使用具备系统服务管理权限的账号 |
| 提交后所有变化字段匹配 | 确认成功 | 使用回读值更新界面 |
| 只有部分变化字段匹配 | 部分成功 | 重新读取 SSH、Telnet 与端口后逐项核对 |
| 提交断网、超时或响应无效 | 结果未知 | 不自动重放，先重新读取 |
| 回读失败或提交后取消 | 已提交结果未确认 | 恢复连接后重新读取 |
| 同时再次保存 | 重复提交冲突 | 等待当前保存结束 |

LanStash 的 DSM 会话使用 HTTP/HTTPS，不把它误判为 SSH 或 Telnet 会话；客户端无法
证明 SSH/Telnet 是否是用户的唯一外部管理入口，因此通过高风险确认和明确恢复说明提示
影响，不虚构“当前终端连接保护”。

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | 能力范围、读取结构和网页请求已有记录；写入只完成合成请求、故障注入与模型测试，未执行真实行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明客户端请求和恢复语义稳定，不将当前环境提升为
`behavior-verified`。

### 能力探测与降级

- 未发现 `SYNO.Core.Terminal` 时不读取或提交设置。
- 缺少 SSH/Telnet 必需字段时视为无效响应，不显示可能错误的开关。
- 未返回 SSH 端口时隐藏端口输入，不提交猜测值。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 提交前失败可以在修正条件后重试；提交开始后的异常必须先回读。
- 终端设置失败不阻断文件、照片、消息或其他 NAS 设置。
- 当前项目未找到覆盖该控制面板设置的统一公开写 API。

### 安全与副作用

- 开启 SSH/Telnet 会增加远程管理入口，关闭服务或修改端口会中断使用该协议的客户端。
- Telnet 不提供 SSH 等价的传输保护；界面沿用高风险说明，不自动启用。
- Repository 与 macOS 模型共同阻止并发保存。
- 不记录终端账号、密码、命令、连接来源、主机、会话或完整 DSM 响应。
- 当前批次不修改防火墙、路由器端口映射、账号权限或证书。

### 未验证事项

- 不同 DSM build、权限、SSH 活跃会话和防火墙组合下的真实写入副作用尚未验证。
- DSM 对已占用端口、保留端口和 Telnet 策略的具体错误码尚未收集。
- 各端源码与合成结果不能证明真实设置写入；当前状态与专用目标验收见平台矩阵及已知限制。
- Windows 实机读取为 `PENDING_USER_VALIDATION`：在已记录版本、具备对应读取权限的
  测试环境核对开关和可用端口；读取失败应提示恢复，不应变为关闭。仅回传版本类别、
  操作和脱敏错误分类，不回传地址、账号或原始响应。写入口继续关闭，不做真实写探测。

<a id="dsm-region-time-settings"></a>
## DSM 区域与时间设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-region-time-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板区域与时间 |
| 能力名称 | 日期格式、时间格式、时区、手动时间与网络校时 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Region.NTP` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | `get/set` v3、`listzone` v1、`sync` v2 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

| 方法 | 参数 | 类型 | 必需 | 含义 | 合成示例 |
| --- | --- | --- | --- | --- | --- |
| `get` | 无 | - | - | 读取格式、时区、校时模式、服务器和 NAS 当前时间 | - |
| `listzone` | 无 | - | - | 读取可选时区 `zonedata` | - |
| `set` | `date_format` | `string` | 是 | 日期显示格式 | `Y/m/d` |
| `set` | `time_format` | `string` | 是 | 时间显示格式 | `H:i` |
| `set` | `timezone` | `string` | 是 | `listzone` 返回的稳定时区值 | `UTC` |
| `set` | `enable_ntp` | `string` | 是 | `ntp` 或 `manual` | `ntp` |
| `set` | `server` | `string` | 是 | 逗号分隔的时间服务器，最多三个 | `time.example.invalid` |
| `set` | `date/hour/minute/second` | 混合 | 手动模式 | 用户明确选择的 NAS 日期与时间 | 合成日期和数字 |
| `sync` | `servers` | `stringArray` | 网络校时变化时 | 使用已保存的时间服务器立即校时 | `["time.example.invalid"]` |

客户端先规范化格式和服务器，验证目标时区来自刚读取的 `listzone`，并一次性检查 v3
能力。用户没有编辑手动时间时，客户端使用当次预检刚从 NAS 读取的时间，不使用 Mac
当前时间，也不回写页面打开时已经变旧的秒数。

### 提交顺序、结果与恢复

配置保存和立即校时是两个副作用边界：

1. 读取当前配置和时区列表，计算实际变化。
2. 只提交一次 v3 `set`，随后使用 `get` 和 `listzone` 逐字段回读。
3. 只有网络校时模式或服务器发生变化、且配置已经完整确认时，才调用 v2 `sync`。
4. `sync` 返回成功后再次回读配置，确认校时请求没有破坏已保存设置。

`sync` 成功只证明 DSM 接受了立即校时请求且配置仍然存在，不证明 NAS 时钟已经达到
权威时间精度。当前契约没有独立的校时任务标识或权威偏差字段，因此不得把配置回读
冒充时钟精度验证。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| 格式、时区或服务器无效 | 提交前确认失败 | 修正输入 |
| API 未发现或版本不足 | 不支持 | 不发送读取或写请求 |
| 权限不足 | 权限拒绝 | 使用具备区域设置权限的账号 |
| 配置逐字段匹配且无需校时 | 确认成功 | 使用回读值刷新界面 |
| 配置确认且 `sync` 被接受 | 确认成功 | 刷新配置；不声称时钟精度已验证 |
| 只有部分配置字段匹配 | 部分成功或明确失败 | 重新读取全部区域与时间设置 |
| `set` 断网、超时或响应无效 | 结果未知 | 不继续校时，不自动重放，先重新读取 |
| 配置确认后 `sync` 失败或超时 | 部分成功 | 保留已确认配置，重新连接后核对时间 |
| 回读失败或提交后取消 | 已提交结果未确认 | 恢复连接后重新读取 |
| 同时再次保存 | 重复提交冲突 | 等待当前保存结束 |

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | 能力范围、读取结构和网页请求已有记录；写入只完成源码审查、合成请求、故障注入与模型测试，未执行真实改时 | 2026-07-31 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明客户端请求顺序、参数编码和恢复语义稳定，不将当前环境
提升为 `behavior-verified`。

### 能力探测与降级

- 未发现 `SYNO.Core.Region.NTP` v3 时不读取或提交设置。
- `get` 缺少格式、时区或模式，或 `listzone` 缺少目标时区时视为无效响应。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- `set` 开始后的异常必须先回读，禁止自动重放；配置未确认时不得继续 `sync`。
- 区域与时间设置失败不阻断文件、照片、消息或其他 NAS 设置。
- 当前项目未找到覆盖这些控制面板设置的统一公开写 API。

### 安全与副作用

- 修改时区或时间可能使当前会话、OTP、证书判断、计划任务和日志时间发生变化。
- macOS 与 Android 在保存前使用高风险确认；Repository 与模型共同阻止并发保存。
- 请求 Fixture 只使用 `.example.invalid` 合成服务器，不记录真实服务器、NAS 地址、
  会话、时间响应或用户数据。
- 本批次不修改 NTP 服务实现、证书信任、账号、计划任务或网络配置。

### 未验证事项

- 不同 DSM build、权限、直连与 QuickConnect 下的真实写入、会话续期和证书行为未验证。
- 不可达服务器、多个服务器、IPv6 字面值和 DSM 特定错误码尚未收集。
- `sync` 接受后实际时钟收敛时间与偏差没有权威字段，仍需专用测试环境独立测量。
- Windows 读取、set/sync 核心及原生表单有合成证据，生产行为门仍关闭；iPhone 与 iPad 调用链已接，
  真实 NAS 改时和系统影响仍待验。Apple 共享与 Mac 回归另列实际结果；Android 未改且仍待设备、真实 DSM 和权限矩阵验收。

<a id="dsm-file-service-settings"></a>
## DSM 文件服务设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-file-service-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板文件服务 |
| 能力名称 | SMB、NFS、FTP/FTPS、SFTP、局域网发现与 Time Machine |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| API | 版本 | 读取方法 | 写入方法 | 写入参数 |
| --- | --- | --- | --- | --- |
| `SYNO.Core.FileServ.SMB` | v1-v3 | `get` | `set` | `enable_samba` |
| `SYNO.Core.FileServ.NFS` | v1-v3 | `get` | `set` | `enable_nfs` |
| `SYNO.Core.FileServ.FTP` | v1 | `get` | `set` | `enable_ftp`、`enable_ftps`、`portnum` |
| `SYNO.Core.FileServ.FTP.SFTP` | v1 | `get` | `set` | `enable`、`portnum` |
| `SYNO.Core.Web.DSM` | v2 | `get` | `set` | `enable_ssdp`、`enable_avahi` |
| `SYNO.Core.FileServ.ServiceDiscovery` | v1 | `get` | `set` | `enable_smb_time_machine` |

所有路径均通过 `SYNO.API.Info` 运行时发现，请求使用 `POST` 和表单编码。会话与令牌只
按客户端既有鉴权位置发送，不记录具体值。客户端将同一保存动作拆成六个稳定逻辑子操作；
同一 API 组内只提交一次请求，只有实际变化的 API 组会进入提交序列。

保存前必须完成：

- 读取当前全部可用设置并计算实际差异；
- 验证 FTP 与 SFTP 端口位于 1 到 65535；
- 启用中的 FTP/FTPS 与 SFTP 不得使用相同端口；
- 已知 SMB 为关闭时不得开启 Time Machine 共享；
- 一次性确认全部待提交子操作的 API 与所需版本，避免先写后发现后续能力缺失。

### 响应、错误与恢复

读取响应分别返回上述字段。写请求只接受 DSM 明确成功响应；提交开始后无论中途失败
还是全部请求已接受，都整体重新读取所有可用文件服务设置。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| 输入或依赖校验失败 | 提交前确认失败 | 修正端口、SMB 或 Time Machine 设置 |
| 任一所需 API 或版本缺失 | 不支持 | 不发送任何写请求，隐藏或只读降级 |
| 权限不足 | 权限拒绝 | 使用具备系统服务管理权限的账号 |
| 前序子操作已生效、后续失败 | 部分成功 | 重新读取全部设置并逐项核对 |
| 提交断网、超时或响应无效 | 当前子操作结果未知 | 不自动重放，先重新读取 |
| 回读失败或提交后取消 | 已提交结果未确认 | 等待连接恢复后重新读取 |
| 同时再次保存 | 重复提交冲突 | 等待当前保存结束 |

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `observed` | 读取结构、网页请求和能力范围已有记录；写入只完成合成请求、故障注入与模型测试，未执行真实行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明当前客户端序列化和恢复语义稳定，不将当前环境提升为
`behavior-verified`。

### 能力探测与降级

- 未发现任一文件服务 API 时，整个页面按不可用处理。
- 单个 API 缺失时，其字段保持 `nil`，界面不显示对应控件，也不提交猜测值。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 提交前读取失败不发送写请求；提交后读取失败返回未确认，不自动再次保存。
- 文件服务设置失败不阻断文件浏览、照片、消息或其他 NAS 设置。
- 当前项目未找到覆盖这些 DSM 控制面板设置的统一公开写 API。

### 安全与副作用

- 开启服务会增加可连接入口，关闭服务会中断使用该协议的客户端。
- 不记录共享目录、账号、密码、主机、端口扫描结果、会话或完整 DSM 响应。
- Repository 与 macOS 模型共同阻止并发保存。
- 所有提交后异常均要求先回读，不允许自动重试写请求。
- 当前批次不改变共享权限、防火墙规则、路由器端口映射或 NAS 账号。

### 未验证事项

<a id="dsm-file-services-extended"></a>
## DSM 文件服务（AFP/FTP/NFS/SMB/TFTP/共享）扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-file-services-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 文件服务 |
| 能力名称 | DSM AFP、FTP 安全/Chroot、NFS 高级配置、SMB 扩展及回收站/共享基础服务接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（22 个 API；16 个已提取方法候选、15 个含参数候选、14 个含响应字段/骨架，其中 12 个完成脱敏只读响应骨架核验，6 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.File` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1,v2) | `dest`、`name`、`superuser`、`additional`、`checked`、`clearOnLoad`、`createNode`、`filetype`、`fm_root`、`folder_path`、`needrw`、`node`、`pattern`、`requestMethod` 等 | `code`、`favorites`、`files`、`fm_root`、`is_recycle_bin`、`is_snapshot`、`items` | `HyperBackup/explore.js`、`StorageAnalyzer/storageanalyzer.js`、`SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.Core.File.Thumbnail` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_thumbnail` (v1)、`login` (v1)、`logout` (v1) | `path`、`size` | 静态调用未提取显式字段（待实机观察） | `AudioStation/MusicTagEditor.js`、`Chat/synochat-common.js`、`SynologyDrive-Drive/synodrive_common.js` |
| `SYNO.Core.FileServ.AFP` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `afp_transfer_log_enable`、`enable_afp`、`set` | `read-verified`（`get` v1）：`{"enable_afp":"boolean","enable_disconnect_quick":"boolean","enable_umask":"boolean","time_machine":"string"}`；静态补充：`afp_transfer_log_enable`、`enable_afp` | `modules/AdminCenter/admin_center.js`、`modules/DSMNotify/CheckAFPIsEnabledTray.js` |
| `SYNO.Core.FileServ.FTP.ChrootUser` | `v2` / `entry.cgi` (JSON) | `add`、`delete`、`get` (v2)、`list`、`load` (v2)、`save` (v2) | `id`、`chroot`、`defaultSortable`、`rules`、`domainUserHomeEnabled`、`ldapUserHomeEnabled`、`name`、`owner`、`userHomeEnabled` | `read-verified`（`load` v2）：`{"rules":"array","total":"number"}`；静态补充：`total`、`user`、`descr`、`id`、`name`、`path` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.FTP.Security` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`list_ftp_share` (v1)、`load` (v1)、`set` (v1) | `additional`、`anonymous_chroot`、`anonymous_chroot_share`、`ftp` | `read-verified`（`get` v1）：`{"anonymous":"boolean","anonymous_chroot":"boolean","anonymous_chroot_share":"string","enable_umask":"boolean","user_chroot":"boolean"}`；静态补充：`enable`、`enable_domain`、`enable_ldap`、`ftp`、`has_fail`、`share` | `modules/AdminCenter/admin_center.js`、`modules/Share/PermissionDialog.js` |
| `SYNO.Core.FileServ.NFS.AdvancedSetting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"custom_port_enable":"number","nfs_v4_domain":"string","nlm_port":"number","read_size":"number","statd_port":"number","unix_pri_enable":"boolean","write_size":"number"}`；静态补充：`code`、`isDirty` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.NFS.ConfBackup` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.FileServ.NFS.IDMap` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`list` (v1) | `idmap`、`id`、`defaultSortable`、`exception`、`limit`、`load`、`offset`、`suggestion`、`clear` | `read-verified`（`list` v1）：`{"idmap":"array","total":"number"}`；静态补充：`code`、`deselectRow`、`errors`、`id`、`idmap`、`isSelected` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.NFS.Kerberos` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`upload_key` (v1) | `enable_nfs_v4`、`enabled_minor_ver`、`defaultSortable`、`exception`、`load`、`keytab_file` | `read-verified`（`list` v1）：`{"keytab":"array"}`；静态补充：`display`、`enable_nfs_v4`、`enabled_minor_ver`、`kerberos_principal`、`kerberos_support`、`support_major_ver` | `SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.NFS.SharePrivilege` | `v1` / `entry.cgi` (JSON) | `load` (v1)、`save` (v1) | `share_name`、`rule` | `client`、`crossmnt`、`insecure`、`privilege`、`root_squash`、`rule`、`security_flavor` | `SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.ReflinkCopy` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1)、`set_bypass_traverse` (v1) | `enable`、`reflink_copy_enable` | `read-verified`（`get` v1）：`{"reflink_copy_enable":"boolean"}` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.Rsync.Account` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`list` (v1)、`set` (v1) | `name`、`password`、`name_list` | `read-verified`（`list` v1）：`{"account_list":"array"}` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.FileServ.SMB.ConfBackup` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.FileServ.SMB.Control` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.FileServ.SMB.MSDFS` | `v1` / `entry.cgi` (JSON) | `dirsrv_auth` (v1)、`get` (v1)、`get_url` (v1)、`probe` (v1)、`set` (v1)、`test_start` (v1)、`test_status` (v1)、`test_stop` (v1) | `password`、`username`、`task_id`、`appWin`、`forceLegacyMode`、`mustHaveCredential`、`redirect_uri`、`session`、`cred_id`、`rules` | `read-verified`（`get` v1）：`{"max_rules":"number","rules":"array"}`；静态补充：`code`、`fullname`、`rules`、`findField`、`shares`、`finish` | `SMBService/smb-tab.js` |
| `SYNO.Core.FileServ.ServiceDiscovery.WSTransfer` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `enable_wstransfer` | `read-verified`（`get` v1）：`{"enable_wstransfer":"boolean"}`；静态补充：`cifs`、`enable_domain`、`enable_msdfs`、`enable_smb_time_machine`、`enable_wstransfer`、`server_name` | `SMBService/smb-tab.js` |
| `SYNO.Core.RecycleBin` | `v1` / `entry.cgi` (JSON) | `finish` (v1)、`get` (v1)、`start` (v1)、`stop` (v1) | `id`、`prams`、`share`、`task_id` | `read-verified`（`get` v1）：`{"is_cleaning":"boolean"}`；静态补充：`is_cleaning` | `FileBrowser/FileBrowser.js`、`FileBrowser/RecycleBin.js`、`HybridShare/C2FS.js` |
| `SYNO.Core.RecycleBin.User` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Sharing` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`set` (v1)、`trigger_gc` (v1)、`upload` (v1) | `project_name`、`all_entry`、`sharing_id`、`limit`、`offset`、`share_with_me` | `read-verified`（`list` v1）：`{"limit":"number","offset":"number","sharings":["object"],"total":"number"}`；静态补充：`hash`、`sharings` | `AIConsole/dist/bundle.iife.js`、`FileBrowser/FileBrowser.js`、`Virtualization/virtualization.js` |
| `SYNO.Core.Sharing.Initdata` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Sharing.Login` | `v1` / `entry.cgi` (JSON) | `login` (v1) | `password`、`sharing_id` | 静态调用未提取显式字段（待实机观察） | `SynologyPhotos/react_bundle.js` |
| `SYNO.Core.Sharing.Session` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-network-extended"></a>
## DSM 网络链路、端口转发、应用门户反代与服务网络扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-network-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 网络与门户 |
| 能力名称 | DSM 链路聚合/VLAN/桥接、DDNS 扩展、路由器端口转发、应用门户与反向代理及流控扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（52 个 API；47 个已提取方法候选、40 个含参数候选、40 个含响应字段/骨架，其中 27 个完成脱敏只读响应骨架核验，5 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.AppPortal` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1,v2)、`list` (v1,v2)、`set` (v2) | `additional`、`fqdn`、`id`、`port` | `read-verified`（`list` v1）：`{"portal":["object"]}`；静态补充：`portal` | `modules/AdminCenter/LoginStyleVueBundle.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.AppPortal.AccessControl` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`list` (v1)、`update` (v1) | `uuids` | `read-verified`（`list` v1）：`{"entries":"array"}` | `modules/AdminCenter/LoginStyleVueBundle.js` |
| `SYNO.Core.AppPortal.Config` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `autoJsonDecode`、`interval` | `read-verified`（`get` v1）：`{"show_titlebar":"boolean"}` | `modules/AdminCenter/LoginStyleVueBundle.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.AppPortal.ReverseProxy` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`update` (v1) | `entry`、`uuids`、`fqdn`、`port` | `read-verified`（`list` v1）：`{"entries":"array"}`；静态补充：`hosts` | `modules/AdminCenter/LoginStyleVueBundle.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.BandwidthControl.Protocol` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `protocol`、`bandwidth_user_btn`、`policy`、`schedule_plan`、`set`、`webdav` | `bandwidth_user_btn`、`enable`、`policy`、`protocol` | `WebDAVServer/webdavserver.js`、`modules/AdminCenter/admin_center.js`、`modules/BandwidthControl/BandwidthControl.js` |
| `SYNO.Core.BandwidthControl.Status` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`list` (v1) | `pid`、`single`、`limit`、`offset` | `read-verified`（`list` v1）：`{"status":"array"}`；静态补充：`status`、`total` | `modules/BandwidthControl/BandwidthControl.js` |
| `SYNO.Core.DDNS.Ethernet` | `v1` / `entry.cgi` (JSON) | `get_myds_account` (v1)、`list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`[{"ifname":"string","ip":"string","ipv6":"array"}]` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.DDNS.ExtIP` | `v1–v2` / `entry.cgi` (JSON) | `list` (v1,v2) | `retry` | `read-verified`（`list` v1）：`[{"ip":"string","ipv6":"string","type":"string"}]`；静态补充：`display` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.DDNS.Synology` | `v1` / `entry.cgi` (JSON) | `get_myds_account` (v1)、`list` (v1)、`register_hostname` (v1) | `forced_update`、`heartbeat`、`hostname`、`ip`、`ipv6` | `read-verified`（`get_myds_account` v1）：`{"email":"string"}`；静态补充：`email`、`errors` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.DDNS.TWNIC` | `v1` / `entry.cgi` (JSON) | `register_hostname` (v1) | 静态调用未提取显式键名（待实机观察） | `errors`、`status` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1,v2)、`request` (v1)、`set` (v1,v2) | `attempts`、`enable`、`enable_expire`、`server_name`、`within_mins`、`set` | `read-verified`（`get` v1）：`{"arp_ignore":"boolean","dns_manual":"boolean","dns_primary":"string","dns_secondary":"string","enable_windomain":"boolean","gateway":"string","gateway_info":{"ifname":"str...`；静态补充：`dns_primary`、`dns_secondary`、`has_fail`、`ip`、`items`、`result` | `SMBService/smb-tab.js`、`Virtualization/virtualization.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Authentication` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1)、`test` (v1) | `ifname`、`clear` | `code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Authentication.Cert` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`upload` (v1) | `ifname`、`upload_type`、`ca_cert`、`key`、`pac`、`user_cert` | `code`、`ca_cert`、`ifname`、`key`、`pac`、`upload_type`、`user_cert` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Bond` | `v1–v2` / `entry.cgi` (JSON) | `create` (v1)、`create_check` (v1)、`delete` (v1)、`delete_check` (v1)、`get` (v1,v2)、`list` (v1,v2)、`set` (v1) | `ipconfig`、`mode`、`slaves`、`ifname` | `read-verified`（`list` v1）：`"array"`；静态补充：`code`、`errors`、`max_supported_speed`、`has_fail`、`ifname` | `DhcpServer/dhcp.js`、`SMBService/smb-tab.js`、`Virtualization/virtualization.js` |
| `SYNO.Core.Network.Ethernet.External` | `v1` / `entry.cgi` (JSON) | `check` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.IPv6` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `config`、`ifname` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.IPv6.Router` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `config`、`ifname`、`wan`、`ipv6_dns`、`ipv6_ip`、`ipv6_prefix_length`、`ipv6_router`、`ipv6_type` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.IPv6.Router.Prefix` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `DhcpServer/dhcp.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Interface` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`list` (v1)、`load` (v1)、`log_list` (v1) | `service_id` | `read-verified`（`list` v1）：`[{"ifname":"string","ip":"string","mask":"string","speed":"number","status":"string","type":"string","use_dhcp":"boolean"}]`；静态补充：`display`、`id`、`status`、`result` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.MACClone` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Network.OVS` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `enable`、`if_list`、`stopwhenerror` | `read-verified`（`list` v1）：`{"services":["string"]}`；静态补充：`enable_ovs`、`result`、`additional` | `Virtualization/virtualization.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.PPPoE` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`set` (v1) | `ifname`、`is_default_gateway`、`mtu_config`、`password`、`real_ifname`、`username` | `read-verified`（`list` v1）：`[{"devs":"array","guest_enabled":"boolean","ifname":"string","ip":"string","is_default_gateway":"number","mask":"string","mtu_config":"string","password":"string","real_ifn...`；静态补充：`ifname`、`ifstring` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.PPPoE.Relay` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `ifname`、`enabled`、`server_interface` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Router.Gateway.List` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `iptype`、`ifnames` | `class`、`configs`、`gateway`、`ifname`、`v6gateway` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.Router.Static.Route` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1)、`tablesget` (v1)、`test` (v1) | `rules`、`rule` | `rules` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.TrafficControl.RouterRules` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Network.TrafficControl.Rules` | `v1` / `entry.cgi` (JSON) | `load` (v1)、`save` (v1) | `adapter`、`rules` | `display`、`enabled`、`id`、`maxrate`、`minrate`、`port_direction`、`port_num`、`port_type`、`protocol`、`rules` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.UPnPServer` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `ifname`、`enabled`、`server_interface` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`connect` (v1)、`disconnect` (v1) | `confname`、`id` | `confname`、`real_status`、`type` | `SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.L2TP` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1)、`set` | `additional` | `read-verified`（`list` v1）：`"array"` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.OpenVPN` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1)、`set` | `confname`、`ovpn_file`、`pass`、`port`、`preshared_key`、`protocol`、`server`、`user`、`additional` | `read-verified`（`list` v1）：`"array"`；静态补充：`confname`、`ovpn_file`、`pass`、`port`、`preshared_key`、`protocol` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.OpenVPN.CA` | `v1` / `entry.cgi` (JSON) | `upload` (v1) | `ca_file`、`client_crt_file`、`client_key_file`、`id`、`pem_file`、`ta_file` | `ca_file`、`client_crt_file`、`client_key_file`、`id`、`pem_file`、`ta_file` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.OpenVPNWithConf` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`list` (v1)、`set` (v1) | `id`、`additional` | `read-verified`（`list` v1）：`"array"` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.OpenVPNWithConf.Certs` | `v1` / `entry.cgi` (JSON) | `upload` (v1) | `ca_file`、`client_crt_file`、`client_key_file`、`id`、`pem_file`、`ta_file` | `ca_file`、`client_crt_file`、`client_key_file`、`id`、`pem_file`、`ta_file` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.VPN.PPTP` | `v1` / `entry.cgi` (JSON) | `create`、`list` (v1)、`set` | `additional` | `read-verified`（`list` v1）：`"array"` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Network.WOL` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.PortForwarding` | `v1` / `entry.cgi` (JSON) | `detect` (v1)、`detect_pre_check` (v1)、`detect_status` (v1)、`get_current_process` (v1) | `auto_save`、`task_id` | `read-verified`（`get_current_process` v1）：`{"process":"string"}`；静态补充：`task_id`、`is_avahi_alive` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.Compatibility` | `v1` / `entry.cgi` (JSON) | `stop` (v1)、`test` (v1)、`test_status` (v1)、`upload` (v1) | `task_id` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.RouterConf` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"limit_upnp_portmap_number":"boolean","router_brand":"string","router_max_rule":"string","router_model":"string","router_port":"string","router_protocol":"string","router_...`；静态补充：`code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.RouterInfo` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"otherDeviceUsed":"number","otherDeviceUsedTCPPorts":"array","otherDeviceUsedUDPPorts":["number"]}`；静态补充：`otherDeviceUsed`、`otherDeviceUsedTCPPorts`、`otherDeviceUsedUDPPorts` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.RouterList` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`update` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"routers":["object"]}`；静态补充：`generic`、`name`、`port`、`router_brand`、`router_model`、`router_version` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.Rules` | `v1` / `entry.cgi` (JSON) | `force_save` (v1)、`load` (v1)、`save` (v1)、`save_status` (v1)、`test` (v1)、`test_status` (v1) | `rules`、`task_id_suffix`、`task_id`、`selection`、`success_callback` | `read-verified`（`load` v1）：`[{"ds_port":"string","enable":"boolean","router_port":"string","router_protocol":"string","rule_id":"string","service_name":"string","serviceid":"string"}]`；静态补充：`code`、`task_id`、`status`、`router_port`、`router_protocol` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.PortForwarding.Rules.Serv` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`load` (v1) | `service_id` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.QuickConnect.Hostname` | `v1` / `entry.cgi` (JSON) | `get_ip` (v1)、`list` (v1)、`set` | `additional`、`hostname` | `ddns_domain`、`domain`、`enabled`、`ipv4`、`ipv6`、`myds_account`、`server_alias`、`server_id` | `QuickConnect/QuickConnect.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.QuickConnect.Permission` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_misc_config` (v1)、`set` (v1)、`set_misc_config` (v1)、`status` (v1) | `services`、`relay_enabled`、`enabled` | `read-verified`（`get` v1）：`{"services":["object"]}`；静态补充：`enable`、`available`、`code`、`country` | `QuickConnect/QuickConnect.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.QuickConnect.RegisterSite` | `v1` / `entry.cgi` (JSON) | `check_availability`、`get` (v1)、`request` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"command":"string","errno":"number","host":"string","version":"number"}` | `modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.QuickConnect.SNI` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.SNMP` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `auth_type`、`enable_privacy`、`enable_snmp`、`enable_snmp_v1v2`、`enable_snmp_v3`、`password`、`privacy_type`、`rocommunity`、`rouser`、`set` | `auth_type`、`display`、`enable_privacy`、`enable_snmp`、`enable_snmp_v1v2`、`enable_snmp_v3`、`password`、`privacy_type`、`rocommunity`、`rouser`、`value` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.TFTP` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `enable`、`enable_log`、`root_path`、`set` | `read-verified`（`get` v1）：`{"enable":"boolean","enable_log":"boolean","endip":"string","permission":"string","root_path":"string","startip":"string","timeout":"number"}`；静态补充：`enable`、`root_path`、`enable_log` | `DhcpServer/dhcp.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Web.DSM.External` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `set`、`hostname`、`http_port`、`https_port` | `read-verified`（`get` v1）：`{"hostname":"string"}`；静态补充：`http_`、`http_port`、`https_port`、`hostname` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Web.Security.HTTPCompression` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `http_compression`、`set` | `http_compression` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Web.Security.TLSProfile` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`set` (v1) | `module`、`protocol`、`services`、`set`、`enable_spectre_meltdown_mitigation` | `read-verified`（`get` v1）：`{"default-level":"number","services":{"LogCenter":"object","dsm":"object","openldap":"object","smbftpd":"object","synowebdavserver_httpd":"object","system_quickconnect":"ob...`；静态补充：`services`、`enable_spectre_meltdown_mitigation` | `AIConsole/dist/bundle.iife.js`、`WebDAVServer/webdavserver.js`、`modules/AdminCenter/admin_center.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-security-advisor"></a>
## 安全顾问检查清单、登录活动与报告内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-security-advisor` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 安全顾问 |
| 能力名称 | 安全顾问安全扫描配置、基线清单、登录活动分析与 HTML 报告接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（8 个 API；7 个已提取方法候选、4 个含参数候选、7 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，1 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.SecurityAdvisor.Conf` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`init` (v1)、`set` (v1) | `argGroup`、`rules`、`Input` | `read-verified`（`get` v1）：`{"enable_daily_report":"boolean","enable_monthly_report":"boolean","location":"string"}`；静态补充：`has_fail`、`scheduleTaskId` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.Conf.Checklist` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`group_enum` (v1)、`group_set` (v1)、`list` (v1)、`set` (v1) | `group`、`argGroup` | `defaultGroup`、`has_fail` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.Conf.Checklist.Alert` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `analyzer`、`config`、`label` | `code` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.Conf.Location` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `code` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.LoginActivity` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `defaultSortable`、`limit`、`offset` | `read-verified`（`list` v1）：`{"items":["object"],"total":"number"}`；静态补充：`country`、`create_time`、`items`、`protocol`、`severity`、`str_args` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.LoginActivity.User` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list_by_user` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"items":["object"],"total":"number"}` | `modules/PersonalSettings/PersonalSettingsBundle.js` |
| `SYNO.SecurityAdvisor.Report` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`list` (v1) | 静态调用未提取显式键名（待实机观察） | `path`、`datatime`、`items`、`path_real` | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.SecurityAdvisor.Report.HTML` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-security-and-certificates"></a>
## DSM 安全策略、证书/Let's Encrypt、OTP 强制与智能封锁内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-security-and-certificates` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 安全与证书 |
| 能力名称 | DSM 证书与 Let's Encrypt 管理、OTP 强制策略、智能封锁、信任设备、防火墙与 DSM 安全扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（30 个 API；27 个已提取方法候选、25 个含参数候选、22 个含响应字段/骨架，其中 13 个完成脱敏只读响应骨架核验，3 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.AppPriv` | `v1–v2` / `entry.cgi` (JSON) | `list` (v2) | `app_id`、`filter_type`、`limit`、`offset`、`rule_type` | `allow`、`custom`、`deny`、`has_fail`、`name`、`total` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.AppPriv.App` | `v1–v3` / `entry.cgi` (JSON) | `get` (v1,v2)、`list` (v1,v2,v3)、`preview` (v2) | `entity_name`、`entity_type`、`limit`、`offset` | `read-verified`（`list` v3）：`{"applications":["object"],"offset":"number","total":"number"}`；静态补充：`applications`、`name`、`code`、`has_fail` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.AppPriv.Rule` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `rules`、`entity_name`、`entity_type`、`app_id` | `allow`、`custom`、`deny`、`inherit`、`rules` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate` | `v1` / `entry.cgi` (JSON) | `export` (v1)、`import` (v1)、`reset` (v1) | `file`、`id`、`as_default`、`cert`、`desc`、`inter_cert`、`key` | `id`、`as_default`、`cert`、`desc`、`inter_cert`、`key`、`restart_httpd` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.CRT` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get_myds_account` (v1)、`list` (v1)、`recreate` (v1)、`renew` (v1)、`set` (v1) | `ids`、`convert`、`defaultSortable`、`id`、`force`、`as_default`、`desc` | `read-verified`（`list` v1）：`{"certificates":["object"]}`；静态补充：`restart_httpd`、`certificates`、`id`、`cert_status`、`commonName`、`displayDesc` | `AudioStation/audio-common.js`、`QuickConnect/QuickConnect.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.CSR` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`renew` (v1)、`sign` (v1) | `country`、`id`、`alias`、`csr`、`days` | `alias`、`csr`、`days`、`id` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.LetsEncrypt` | `v1` / `entry.cgi` (JSON) | `create` (v1) | `name` | `id`、`restart_httpd`、`status` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.LetsEncrypt.Account` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `alias` | `read-verified`（`list` v1）：`{"email":"array"}`；静态补充：`alias`、`contact`、`getValues` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.Service` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `settings` | `restart_httpd` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Certificate.Tencent` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`export` (v1) | `file`、`id`、`name` | `id` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.OTP` | `v1–v3` / `entry.cgi` (JSON) | `auth_tmp_code` (v3)、`edit_secret_key` (v1,v2)、`get_one` (v2)、`get_qrcode` (v3)、`reset` (v1,v2)、`save_mail` (v1,v2)、`set` (v1,v2) | `SynoConfirmPWToken`、`code`、`account`、`enable_margin`、`name`、`passwd`、`secretKey`、`username`、`bind_dn`、`bind_pwd`、`mail`、`mode`、`password`、`server_addr` 等 | `read-verified`（`get_one` v2）：`{"otp_set":"boolean"}`；静态补充：`code`、`appAccount`、`img`、`key` | `SecureSignIn/SecureSignIn.js`、`modules/AdminCenter/admin_center.js`、`modules/OTPWizard/OTPWizard.js` |
| `SYNO.Core.OTP.Admin` | `v1` / `entry.cgi` (JSON) | `get_otp_status` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get_otp_status` v1）：`{"is_enabled":"boolean"}` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.OTP.EnforcePolicy` | `v1` / `entry.cgi` (JSON) | `custom_set` (v1)、`list` (v1)、`set` (v1) | `settings`、`limit`、`offset`、`enable_otp_enforcement`、`otp_enforce_option`、`set` | `code`、`id`、`is_enforced`、`name`、`enable_otp_enforcement`、`otp_enforce_option`、`has_fail`、`result` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.OTP.Ex` | `v1` / `entry.cgi` (JSON) | `edit_secret_key` (v1)、`get_qrcode` (v1)、`save_mail` (v1) | `SynoConfirmPWToken`、`account`、`enable_margin`、`passwd`、`secretKey`、`username`、`bind_dn`、`bind_pwd`、`mail`、`server_addr` | 静态调用未提取显式字段（待实机观察） | `SecureSignIn/SecureSignIn.js` |
| `SYNO.Core.OTP.Mail` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Security.AutoBlock.Rules` | `v1` / `entry.cgi` (JSON) | `allow` (v1)、`create` (v1)、`delete` (v1)、`download` (v1)、`get` (v1)、`list` (v1)、`upload` (v1)、`upload_deny_list` (v1) | `expire_day`、`expire_time`、`ip`、`overwrite`、`upload_file`、`limit`、`offset` | `expire_day`、`expire_time`、`ip`、`ip_info`、`overwrite`、`total`、`upload_file`、`autoblock`、`datetimesec`、`expire_date`、`forever`、`geoip_lookup_failed` 等 | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.DSM` | `v1–v5` / `entry.cgi` (JSON) | `set` (v5) | `set` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.DSM.Embed` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `set` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.DSM.Proxy` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `proxylist` | `read-verified`（`get` v1）：`{"proxylist":"array"}`；静态补充：`proxylist`、`errors` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.Firewall.Adapter` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Security.Firewall.Geoip` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1) | `country_code`、`is_ipv6`、`direction` | `read-verified`（`list` v1）：`{"countries":["object"]}`；静态补充：`country_ip_list`、`display`、`id`、`ip_begin`、`ip_end`、`countries` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.Firewall.Profile` | `v1` / `entry.cgi` (JSON) | `clone` (v1)、`create` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`load` (v1)、`rename` (v1)、`set` (v1) | `clone_name`、`name`、`new_name`、`convert`、`profile`、`profile_applying` | `read-verified`（`list` v1）：`{"profile_names":["string"]}`；静态补充：`enable`、`log`、`name`、`policy`、`port_direction`、`port_group` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.Firewall.Rules` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Security.Firewall.Rules.Serv` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`policy_check` (v1) | `adapter`、`additional`、`service_id` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.SmartBlock` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `enabled`、`set`、`untrust_lock`、`untrust_minute`、`untrust_try` | `read-verified`（`get` v1）：`{"enabled":"boolean","trust_lock":"number","trust_minute":"number","trust_try":"number","untrust_lock":"number","untrust_minute":"number","untrust_try":"number"}`；静态补充：`enabled`、`untrust_lock`、`untrust_minute`、`untrust_try` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.SmartBlock.Device` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"agent":"string","atime":"number","ctime":"number","id":"string","ip":"string"}` | `modules/PersonalSettings/PersonalSettingsBundle.js` |
| `SYNO.Core.SmartBlock.Trusted` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`pardon` (v1) | `exception`、`limit`、`offset`、`sort_by`、`sort_direction`、`devices` | `read-verified`（`list` v1）：`{"devices":"array","total":"number"}`；静态补充：`agent`、`asNaturalUCString`、`devices`、`id`、`ip`、`name` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.SmartBlock.Untrusted` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`pardon` (v1) | `exception`、`limit`、`offset`、`sort_by`、`sort_direction`、`users` | `read-verified`（`list` v1）：`{"total":"number","users":"array"}`；静态补充：`agent`、`asNaturalUCString`、`ip`、`name`、`time`、`total` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.SmartBlock.User` | `v1` / `entry.cgi` (JSON) | `distrust` (v1)、`enabled` (v1)、`get` (v1)、`list` (v1)、`locked` (v1)、`pardon` (v1)、`trust` (v1) | `devices` | `read-verified`（`list` v1）：`{"devices":["object"],"total":"number"}` | `modules/PersonalSettings/PersonalSettingsBundle.js` |
| `SYNO.Core.TrustDevice` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`delete_others` (v1)、`get` (v1) | `name` | 静态调用未提取显式字段（待实机观察） | `modules/PersonalSettings/PersonalSettingsBundle.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
