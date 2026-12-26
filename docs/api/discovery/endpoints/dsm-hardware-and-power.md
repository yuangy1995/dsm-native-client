# 电源、硬件、内存压缩与存储

同一功能域的内部接口定义合并于此；每个端点以稳定标识锚点定位，总览与证据入口见[端点索引](INDEX.md)。

<a id="dsm-system-power-actions"></a>
## DSM 关机与重启内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-system-power-actions` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 系统电源控制 |
| 能力名称 | NAS 正常关机与重启 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `critical` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.System` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | 当前客户端使用能力发现选出的版本；合成 Fixture 固定 v3 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

| 方法 | 参数 | 类型 | 必需 | 含义 |
| --- | --- | --- | --- | --- |
| `info` | 无 | - | - | 写入前检查当前会话、权限和 API 可达性 |
| `shutdown` | 无 | - | - | 请求 DSM 正常关闭 NAS |
| `reboot` | 无 | - | - | 请求 DSM 重启 NAS |

关机和重启请求没有业务参数。客户端必须先完成一次 `info` 预检，再只发送一次目标电源
请求；预检失败时不得发送 `shutdown` 或 `reboot`。

### 结果语义与不可回读边界

`shutdown` 和 `reboot` 会主动中断当前连接，不能使用同一会话安全回读最终设备状态：

1. `success=true` 只表示 DSM 已接受请求，不表示 NAS 已经完全断电。
2. 重启请求被接受不表示 NAS 已经完成启动、服务恢复或重新上线。
3. 提交阶段超时、断线或取消时，请求可能已经到达 DSM，结果必须标记为未确认。
4. 未确认结果不得自动重放，也不得建议用户立即再次发送；用户应检查设备或等待重新
   连接。

| 场景 | 结果语义 | 恢复方式 |
| --- | --- | --- |
| API 未发现或版本不可用 | 不支持 | 不发送预检或写请求 |
| `info` 权限不足 | 权限拒绝、未提交 | 使用管理员账号重新登录 |
| `info` 会话失效或连接失败 | 提交前确认失败 | 重新登录或恢复连接，确认没有发送电源请求 |
| DSM 明确接受 `shutdown` / `reboot` | 已接受 | 等待连接中断；不声称最终电源状态 |
| 写请求明确权限不足或被拒绝 | 明确失败 | 核对账号权限和设备状态 |
| 写请求超时、断线或响应无效 | 已提交结果未确认 | 检查设备或等待重连，不重放 |
| 提交前取消 | 未提交取消 | 不需要设备状态恢复 |
| 提交阶段取消 | 已提交结果未确认 | 按未知结果处理 |
| 另一项关机或重启正在进行 | 重复提交冲突 | 等待当前操作结束 |

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `static` | 当前只完成源码审查、合成请求、故障注入和模型测试；未在真实 NAS 执行关机或重启 | 2026-07-31 | `docs/api/discovery/environments/INDEX.md` |

合成 Fixture 与源码测试只证明客户端预检顺序、请求方法、结果分类和禁止重放策略稳定，
不将当前环境提升为 `observed`、`read-verified` 或 `behavior-verified`。

### 能力探测与降级

- 未发现 `SYNO.Core.System` 时不显示可用的电源写操作。
- 写入前使用同一 API 的 `info` 检查当前会话与权限；预检通过不替代写方法自身的权限
  检查。
- Repository 和 macOS 模型分别使用全局互斥，关机与重启不得并行提交。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 电源请求失败不改变文件、照片或消息数据，但连接中断后其他请求会自然失败。
- 当前项目未找到覆盖 NAS 关机与重启的统一公开 API。

### 安全与副作用

- UI 必须在每次关机或重启前单独二次确认，并说明服务、文件共享和连接会中断。
- 请求 Fixture 使用空业务参数，不记录 NAS 地址、账号、Cookie、SID、SynoToken 或
  真实响应。
- 未确认结果不自动重试；用户明确核对设备状态后才能再次操作。
- 当前不实现强制断电或 Wake-on-LAN；电源计划、UPS 硬件设置和 DSM 在线补丁分别使用独立端点定义。

### 未验证事项

- 不同 DSM build、权限类别、运行中套件、存储任务和直连/QuickConnect 组合下的真实
  关机与重启行为尚未验证。
- 请求被接受到连接中断、完全关机、重新上线和服务恢复的时间没有权威状态字段。
- 断电恢复、UPS、安全模式和虚拟机运行状态对电源动作的影响尚未实机验收。
- Windows、iPhone 与 iPad 调用链只有源码/合成证据；各端均仍待设备与专用 NAS 验收。
- Windows 当前保守使用已记录 v3，不推断较低版本可写。新会话检查、用户设备核对、
  实际断线和再次允许操作仍需专用 NAS 验证；未持久化跨进程电源恢复记录。

<a id="dsm-power-schedule"></a>
## DSM 电源计划内部 API


### 当前范围与证据

稳定标识 `dsm-power-schedule`，组件 `dsm-core`，内部混合读写能力，风险 `high`。
macOS 支持开机/关机计划的新增、编辑、启停、移除和整体保存。用户已要求开放供测试，
不再设置仅因没有实测而固定关闭的门槛；权限、完整清单、确认和结果核查保留。

2026-10-02/03 在 DSM 7.2.1-69057 Update 12 官方页面核对列表与编辑结构；保存参数
来自官方前端 static 证据，**没有创建、保存或触发真实电源计划**。设备匿名归属待确认，
不提升旧 lab-a 记录。已有 2026-09-26/27 读取证据仍独立保留。

### 请求与响应

| 方法 | API / 版本 | 参数与结果 |
| --- | --- | --- |
| 读取 | `SYNO.Core.Hardware.PowerSchedule.load` v1 | 无业务参数；`poweron_tasks[]` 与 `poweroff_tasks[]` |
| 保存 | 同 API `save` v1 | 两个完整数组，空数组用于移除该类全部计划 |

路径和请求格式由 `SYNO.API.Info` 发现，使用既有 POST 会话构造器。

每项字段：`enabled:Boolean`、`weekdays:String`（数字 CSV，周日=0、周六=6）、
`hour:Int(0...23)`、`min:Int(0...59)`。每天归一为 `0,1,2,3,4,5,6`。
官方前端上限为 **200 条**，不再沿用旧客户端 128 条截断上限。时间是 NAS 本地时钟，
不转换为 Mac 时区；服务端缺失时区时不根据 Mac 猜测。

### 整体保存与安全

- 编辑在本地形成草稿；新增、勾选、编辑或从草稿移除都不会立即写 NAS。
- 只有两个独立数组同时存在、所有条目完整且不超过 200 条，才允许整表保存。旧
  `schedules/items` 摘要仍可读取，但不能作为整表覆盖依据。
- 当前可编辑动作只有开机与关机，规则为每天/每周。一次性、重启、未知动作、未知
  启用状态、非法时间或不完整条目不得被保存流程静默删除。
- 任意条目在同一时分与重叠星期均拒绝，即使动作不同或其中一条停用；与官方编辑器一致。
- 保存确认明确说明计划会使 NAS 无人值守关机、相关服务会中断。
- 提交前复读完整清单并与初始基线做语义比较，忽略临时 ID、数组顺序和星期顺序；
  他处发生变更时拒绝覆盖。客户端每次仅发送一个 save，不并行保存、不自动重试。
- 提交后复读两个数组，完整清单必须与目标一致才确认成功。未知结果保留刷新门闩，
  失败刷新不能解除；再次保存须基于成功刷新后的当前清单。
- 空清单页仍提供添加入口；未知或不完整清单明确解释为何不能覆盖，并给出刷新/DSM 路径。

<a id="dsm-zram"></a>
## DSM 内存压缩（ZRAM）内部 API


### 当前契约

稳定标识 `dsm-zram`，组件 `dsm-core`，内部混合读写接口，风险 `high`。
2026-10-02/03 官方页面确认 DSM 7.2.1-69057 Update 12，成功读取
`SYNO.Core.Hardware.ZRAM.get` v1 的 `data.enable_zram:Boolean`。该次观察的设备匿名归属待确认，
不提升旧 lab-a 记录。当前响应没有容量或算法，界面不显示没有信息的行。

| API / 方法 | 版本 | 业务参数 | 返回 / 用途 | 证据 |
| --- | --- | --- | --- | --- |
| `SYNO.Core.Hardware.ZRAM.get` | 1 | 无 | `enable_zram:Boolean` | read-verified |
| `SYNO.Core.Hardware.ZRAM.set` | 1 | `enable_zram:Boolean` | 保存压缩开关 | static（官方前端） |
| `SYNO.Core.Hardware.NeedReboot.get` | 1 | 无 | `need_reboot:Boolean` | static（官方前端） |
| `SYNO.Core.Hardware.NeedReboot.set` | 1 | 无 | 标记重启后生效 | static（官方前端） |

路径、版本和请求格式来自运行时 `SYNO.API.Info`。当前环境使用 `entry.cgi` 及 JSON
参数格式，通过已有 POST 会话构造器发送，不能保存认证内容。

### 保存语义

用户已要求提供开关用于测试，macOS 不再因缺少真实写入验收而固定关闭。保存必须：

1. NAS 管理模块可用，ZRAM 与 NeedReboot v1 能力存在，当前启用值可信。
2. 确认压缩行为将在重启后改变，不在保存流程自动重启 NAS。
3. 复读 ZRAM，确认仍与编辑基线一致；复读 NeedReboot 确认字段完整。
4. 只提交一次 `ZRAM.set`，随后 `NeedReboot.set`；不自动重放任何写请求。
5. 重新读取 ZRAM 和 NeedReboot，开关符合目标且重启标记为 true 才确认保存。

中途断线、设置成功但标记失败或结果不符都显示结果待确认。模型保留刷新要求；失败刷新
不能解除重复提交保护，成功刷新后才允许按当前状态重新编辑。权限拒绝不绕过。

### 读取兼容与降级

- 主字段为 `enable_zram`；保留 `enable/enabled/zram_enable` 的历史兼容，原生 Boolean
  以外的值不解释为开关；同义字段冲突保持未知。
- 历史可选容量只接受单位明确的非负整数 `configured_bytes/capacity_bytes/size_bytes`；
  算法仅归一 `lz4/lzo/zstd`，缺失不猜默认值。
- 能力缺失、字段不完整、权限和读取失败只影响此页面。错误不能显示为“已关闭”。

<a id="dsm-hardware-settings"></a>
## DSM 硬件与 UPS 设置内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-hardware-settings` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板硬件与电源 |
| 能力名称 | 断电恢复、指示灯、风扇、提示音、休眠与 UPS 设置 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `high` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Core.Hardware.PowerRecovery`、`SYNO.Core.Hardware.Led.Brightness`、`SYNO.Core.Hardware.FanSpeed`、`SYNO.Core.Hardware.BeepControl`、`SYNO.Core.Hardware.Hibernation`、`SYNO.Core.ExternalDevice.UPS` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | v1 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | `application/x-www-form-urlencoded` |

参数：

| API / 方法 | 参数 | 类型 | 必需 | 含义 | 脱敏示例 |
| --- | --- | --- | --- | --- | --- |
| PowerRecovery `get` / `set` | `rc_power_config` | `boolean` | 写入时需要 | 来电后是否自动启动 | `true` |
| Led.Brightness `get` / `get_static_data` | 无 | - | - | 读取当前亮度及设备允许范围 | - |
| Led.Brightness `set_current_brightness` | `led_brightness` | `integer` | 是 | 设置范围内的当前亮度 | `5` |
| Led.Brightness `update` | 无 | - | - | 提交已经设置的亮度 | - |
| FanSpeed `get` / `set` | `dual_fan_speed` | `string` | 写入时需要 | 使用设备支持的稳定风扇模式 | `coolfan` |
| BeepControl `get` / `set` | `fan_fail`、`volume_or_cache_crash` 或 `volume_crash`、`poweron_beep`、`poweroff_beep`、`reset_beep` | `boolean` | 按返回字段 | 故障与电源事件提示音 | 合成布尔值 |
| Hibernation `get` / `set` | `eunit_deep_sleep`、`sata_deep_sleep`、`enable_log`、`ignore_netbios_broadcast`、`auto_poweroff_enable`（另读 `internal_hd_idletime`、`usb_idletime`、`support_eunit_deep_sleep`、`support_eunit_switch_mode`） | 混合（见下） | 按返回字段 | 外接设备、硬盘与网络唤醒节能设置（DSM 7.2.1-69057 Update 13 `get` 实测 `eunit_deep_sleep`/`sata_deep_sleep` 返回整型 `0`/`1`，官方 `admin_center.js` 为 `syno_checkbox` 开关语义而非分钟数；`internal_hd_idletime`/`usb_idletime` 为分钟 `integer`；`enable_log`/`ignore_netbios_broadcast`/`auto_poweroff_enable` 为原生 `boolean`；写入参数类型仍以 `static` 保留） | 合成开关值 |
| UPS `get` / `set` | `enable`、`mode`、`delay_time`、`ups_set_safemode_until_lowbatt`、`shutdown_device`、`net_server_ip`、`snmp_server_ip` | 多类型 | 按模式 | UPS 连接方式与安全关机设置 | `SLAVE`、`120`、`<synthetic-ups-server>` |

客户端只提交当前读取结果中实际变化且可修改的字段。UPS 地址字段明确存在但为空时保留
为可信空值，字段缺失才表示未知；未知原始值不得直接写入新值。蜂鸣器音量故障字段必须沿用设备
返回的 `volume_or_cache_crash` 或 `volume_crash`，不得同时猜测提交。LED 亮度必须先
落在 `get_static_data` 返回范围内，再依次调用设置与更新方法。

### 响应与错误

读取响应分别提供当前开关、亮度范围、风扇模式、提示音字段、休眠字段和 UPS 模式。
保存前按六个逻辑子操作计算差异，保存后重新读取所有可用硬件接口，并逐项比较目标值。

| 场景 | 错误语义 | 是否可重试 | 降级或恢复 |
| --- | --- | --- | --- |
| API 或所需版本未发现 | 当前设备不支持对应设置 | 否 | 关闭该项写入口，不影响其他硬件信息 |
| 亮度、风扇模式或 UPS 参数无效 | 输入未通过本地预检 | 否 | 保留表单并修正字段 |
| 权限不足 | 当前账号不能修改硬件设置 | 否 | 使用具备系统管理权限的账号 |
| 中途明确拒绝 | 前面的子操作可能已经完成 | 否 | 停止后续提交并整体回读 |
| 提交断网、超时或响应无效 | 当前子操作结果未知 | 否 | 整体回读；回读失败时不得自动重放 |
| 完整回读只有部分子操作符合 | 部分成功 | 否 | 展示已重新读取的状态并逐项核对 |
| 提交后取消 | 已提交设置可能已经生效 | 否 | 停止后续请求，重新读取全部设置 |
| 同时再次保存 | 重复提交冲突 | 否 | 等待当前保存结束 |

### 版本验证

| 环境标识 | 证据等级 | 接口版本 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `read-verified` | v1 | 当前读取结构已核对；写入只完成合成请求、部分成功、断网和取消测试，未执行真实写行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

### 能力探测与降级

- 启用条件：预检成功读取当前值，并一次性确认所有实际变化所需 API 的 v1 能力。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 接口缺失：只隐藏依赖该接口的字段，不阻断其他硬件设置读取。
- 字段缺失或类型变化：不提交客户端猜测值；音量故障字段无法识别时保持只读。
- 权限不足：不提升权限、不切换账号、不继续后续子操作。
- 网络失败：提交前失败可在恢复后重试；提交开始后必须先整体回读，不自动再次保存。
- 替代的官方 API：当前项目未找到覆盖这些 DSM 硬件设置的公开 API。
- 功能开关：NAS 设置模块开关、运行时能力发现和当前环境兼容记录共同控制。

### 安全与副作用

- 会读取的数据类别：设备硬件开关、灯光、散热、提示音、休眠和 UPS 设置。
- 可能产生的副作用：改变来电启动、设备灯光、散热噪声、提示音、休眠唤醒和安全关机
  行为；错误设置可能影响可用性或硬件温度。
- 所需权限：由 DSM 返回的能力和当前会话权限决定。
- 重复提交保护：Repository 和 macOS/Android 模型均阻止并发硬件设置保存。
- 写后结果校验：按六个稳定逻辑子操作整体回读并计数；部分成功与未知结果不得重放。
- 临时数据清理：不生成 HAR、响应转储、真实网络地址或含设备信息的 Fixture。

### 未验证事项

### 官方页面差异修正

在待归属 DSM 7.2.1-69057 U12 成功读取中，BeepControl 的
`support_fan_fail/support_volume_crash/support_poweron_beep/support_poweroff_beep/support_reset_beep`
为 Boolean。支持位为 false 时，返回当前值也不意味着该设备允许编辑；Apple 只展示
支持项，并在写前重新确认对应字段仍可用。缺失支持位保留旧契约兼容，不捏造 false。

FanSpeed 的 `cool_fan`（`string`）与 `fan_type`（`integer`）决定可选模式。官方前端位标记为高=1、低=2、
低速停转=4、全速=8；`yes` 按位提供 coolfan/quietfan/quietstopfan/fullfan，`single`
仅 quietfan/fullfan，`no` 使用 highfan/lowfan。未知模式保留当前读值，不新增猜测写值。
修正以前显示所有模式的问题；风扇提交前按新快照允许集校验。扩展网卡对风扇最低
档位的附加限制仍需目标硬件验证，由 NAS 保留最终拒绝权限。

UPS 无对应硬件，仅核对官方页面；没有保存配置。休眠文案按高级休眠含义修正。
测试为合成响应、零写入拒绝和 macOS UI 回归，不提升真实写行为等级。五端中只有
macOS/共享 Apple 实施；Windows、Android、iPhone、iPad 后续适配应遵守相同支持位与模式语义。

<a id="dsm-external-storage"></a>
## DSM USB 与 eSATA 外接存储内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-external-storage` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 控制面板 |
| 能力名称 | USB 与 eSATA 外接存储只读摘要 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |

### 当前证据与启用边界

静态 API 目录只确认以下方法名：

| API | 方法 | 当前状态 |
| --- | --- | --- |
| `SYNO.Core.ExternalDevice.Storage.USB` | `list` | 2026-12-25 DSM 7.2.1-69057 Update 13 实测 v1 / `entry.cgi` / `JSON` 空列表 `{"devices":[]}`（`read-verified`）；非空设备元素字段待验证 |
| `SYNO.Core.ExternalDevice.Storage.USB` | `eject` | 高风险写操作，保持关闭 |
| `SYNO.Core.ExternalDevice.Storage.eSATA` | `list` | 2026-12-25 DSM 7.2.1-69057 Update 13 实测 v1 / `entry.cgi` / `JSON` 空列表 `{"devices":[]}`（`read-verified`）；非空设备元素字段待验证 |

客户端只接受运行时能力发现明确包含的 v1。v1 是当前客户端的保守候选范围，不代表
静态证据已经证明目标 DSM build 提供该版本。两个列表独立发现、请求和降级。

### 只读请求与上限

两个 `list` 均使用运行时发现的路径和请求格式，不提交业务参数。每种连接类型最多保留
前 64 项，总计最多 128 项；不自动翻页，也不持续轮询。服务端报告总数超过响应行数或
响应超过上限时，界面明确提示前往 DSM 查看完整列表。

该请求形态目前只有客户端合成测试，尚未达到 `observed` 或 `read-verified`。

### 响应白名单

客户端只从 `devices`、`items`、`storages`，以及连接类型对应的
`usb_devices` / `esata_devices` 容器读取：

- 标识：`id` / `device_id` / `storage_id`，只接受字母、数字及 `._-:`；缺失时使用
  当次快照内的临时标识，不得作为写目标；
- 名称：`display_name` / `name` / `model`，限制长度，包含路径分隔符时丢弃；
- 状态：`status` / `state`，只归一为可用、正在使用、不可用或未知；
- 总容量：只接受单位明确的 `capacity_bytes` / `total_bytes` / `size_bytes`；
- 已用容量：只接受单位明确的 `used_bytes` / `usage_bytes`，且不得超过已知总容量；
- 连接类型由实际调用的 API 决定，不信任响应中的自报类型。

`size`、`capacity` 等单位不明确的字段不会被推断为字节。序列号、设备节点、挂载路径、
共享名、文件系统标签、账号、地址和未知字段不会进入领域模型。

### 安全弹出边界

`USB.eject` 可能中断传输或导致数据丢失，本批没有把它加入 Repository 协议、请求
Fixture 或界面。未来启用前必须取得版本化设备标识、占用检查、权限错误、重复提交
保护、任务/完成语义和弹出后列表复查证据，并在提交前显示设备摘要及明确确认。

不得使用数组索引、临时快照标识、显示名称、挂载路径或序列号猜测弹出目标。

### 降级与失败语义

- 两个 API 均缺失或不包含 v1 时，页面独立不可用且不发送猜测请求；
- 单一连接类型缺失、无权限或请求失败时，保留另一类型的有效结果并显示局部不可用；
- 取消请求继续向上抛出，不转换为部分成功；
- 空列表只在至少一个兼容 `list` 成功后显示为空，不把整体错误解释为没有设备；
- 无效标识、路径形态名称、负容量和已用容量超过总容量的值会被丢弃或降级。

2026-09-17 Windows/Apple 修正缺失、畸形或冲突容器的空列表误判；两个来源均失败
时返回错误，不显示没有设备。小数或冲突容量保持未知，认证/取消错误不降级为
部分目录。Windows 对可读取数组中的无效条目单独提示不完整；Apple 无效数组
结构使该来源独立不可用，保留其他来源，不改变接口证据等级。

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `static` | 只确认 API 与方法名；未保存真实设备响应，也未执行弹出 | 2026-08-03 | `docs/api/discovery/environments/INDEX.md` |

合成响应、字段白名单、64 项上限、版本协商、局部降级、能力缺失零请求和零 `eject`
测试不能把当前环境提升为 `read-verified`。

### 未验证事项

- 真实 DSM build 的版本、路径、容器、字段、状态枚举、权限错误和设备数量上限；
- 多分区设备、扩展坞、加密卷、未挂载设备、坏盘和热插拔时的身份稳定性；
- 容量字段是否始终以字节返回，以及列表排序和刷新一致性；
- `eject` 的参数、占用语义、任务状态、取消、超时和最终状态复查。

<a id="dsm-smart-test"></a>
## DSM S.M.A.R.T. 检测内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-smart-test` |
| 项目组件标识 | `storage-manager` |
| 所属范围 | DSM 存储管理器 |
| 能力名称 | 硬盘 S.M.A.R.T. 检测状态、历史、启动与停止 |
| 分类 | `internal` |
| 操作性质 | `read / write` |
| 风险等级 | `high` |

### 请求契约

| 字段 | 值 |
| --- | --- |
| API 名称 | `SYNO.Storage.CGI.Storage`、`SYNO.Core.Storage.Disk` |
| 路径 | 运行时通过 `SYNO.API.Info` 发现 |
| HTTP 方法 | `POST` |
| API 版本 | 存储列表、状态、历史与写入均固定 v1；能力范围包含 v1 才启用 |
| 鉴权机制 | DSM 会话 Cookie/表单与令牌请求头/表单，不记录值 |
| 内容类型 | 外层 `application/x-www-form-urlencoded`；运行时声明 JSON 时仅按声明编码业务字段 |

参数：

| 方法 | 参数 | 类型 | 必需 | 含义 | 脱敏示例 |
| --- | --- | --- | --- | --- | --- |
| `load_info` | 无业务参数 | - | - | 从严格唯一的 `disks` 数组读取硬盘目标 | - |
| `get_smart_test_log` | `device` | `string` | 是 | 从存储列表取得的硬盘设备标识 | `<synthetic-device>` |
| `disk_test_log_get` | `device`、`offset`、`limit`、`sort_by`、`sort_direction`、`type` | 多类型 | 是 | 读取检测历史 | 合成设备标识，`type=smart` |
| `do_smart_test` | `device`、`type` | `string` | 是 | 启动快速/完整检测或停止当前检测 | `quick`、`extend`、`stop` |

界面使用的稳定硬盘 `id` 只用于定位存储列表项；所有检测请求必须使用同一项返回的
`device`，两者不得混用或接受用户输入。Android 写操作以
`id + deviceId + supportsSmartTest` 组成稳定目标；温度、健康和展示状态变化不改变目标，
但设备标识或检测能力变化必须按目标冲突失败关闭且零写入。存储列表必须是唯一
`disks` 数组，其中每一项均为对象，`id` 与 `device` 非空且各自不可重复。

### 响应与错误

`get_smart_test_log` 的 `testInfo` 必须是唯一数组且仅包含一个对象。Android 对
`testing/is_testing`、`test_type/testType/type`、`remain/progress`、
`latest_test_result/result` 做别名归一；布尔、字符串和数组类型必须合法，同时出现的
别名必须表达一致值。缺失必需状态、未知检测类型或别名冲突均视为契约错误，失败关闭且
写前零请求。`ihm_testing` 与 `perf_testing` 必须是合法布尔值；只有明确非 S.M.A.R.T.
运行且其中之一为真时才标记为其他检测占用。`disk_test_log_get` 的 `testLog` 同样必须是
唯一对象数组，并分别选择最近的快速和完整检测记录。

| 场景 | 错误语义 | 是否可重试 | 降级或恢复 |
| --- | --- | --- | --- |
| 硬盘不存在或不支持检测 | 目标不可用 | 否 | 关闭检测按钮并刷新存储列表 |
| 已有 S.M.A.R.T. 检测运行 | 状态冲突 | 否 | 保留当前运行状态 |
| IHM 或性能检测占用 | 其他检测正在使用硬盘 | 否 | 等待完成后重新读取 |
| 权限不足 | 当前账号不能启停检测 | 否 | 提示使用具备存储管理权限的账号 |
| 提交断网、超时或响应无效 | 启停结果未知 | 否 | 立即回读检测状态，不自动重放 |
| 提交成功但轮询超时 | 最终状态尚未确认 | 否 | 保持未知提示并继续允许手动刷新 |
| 提交后取消 | 请求可能已生效 | 否 | 停止等待，刷新后再决定下一步 |

Android 的正常提交与模糊提交确认最多执行 6 次只读回读，每次间隔 1 秒。连接失败或
`unknown` 读取错误可以消耗剩余重试次数；权限、认证、不支持和严格契约错误立即保留原始
分类，不会被吞掉或改写成普通超时。提交后取消与提交前取消分开处理：提交前取消为零写，
旧版本提交后取消最多做一次专项只读确认；A7 新执行器取消后保留已提交记录，回到页面或手动刷新时只读恢复。任何路径均不重放原写请求。

### 版本验证

| 环境标识 | 证据等级 | 接口版本 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `read-verified` | v1 | 状态与历史读取结构已核对；启停只完成合成请求和故障注入测试，未执行写行为验收 | 2026-07-27 | `docs/api/discovery/environments/INDEX.md` |

### 能力探测与降级

- 启用条件：同时发现存储列表和 `SYNO.Core.Storage.Disk` v1，且目标硬盘明确支持检测。
- macOS 按用户明确授权提供测试入口，以实际接口版本、权限、输入、确认、防重复和结果核查判断可用性，不仅因未实测固定关闭。新 DSM build 的真实行为仍待验证；其他平台以其最新授权和实施状态为准。
- 接口缺失：只关闭硬盘检测，不阻断容量与健康摘要读取。
- 字段缺失或类型变化：不能确定当前检测状态时禁止写入。
- 权限不足：不提升权限、不切换账号。
- 网络失败：提交前失败可恢复后重试；提交开始后必须先回读，不自动再次启停。
- 替代的官方 API：当前项目未找到覆盖 DSM 原生硬盘检测的公开 API。
- 功能开关：NAS 设置模块、运行时能力发现和环境兼容记录共同控制。

### 安全与副作用

- 会读取的数据类别：硬盘设备标识、检测运行状态、进度与历史结果。
- 可能产生的副作用：增加硬盘负载，完整检测可能持续较长时间，停止会中断当前检测。
- 所需权限：由 DSM 返回的能力和当前会话权限决定。
- 重复提交保护：Apple 与 Android Repository 均按稳定硬盘标识阻止并发启停；Android
  的快速、完整和停止共享同一目标锁，并在取消与异常路径原子释放。
- 写后结果校验：轮询同一稳定硬盘状态；启动确认 `testing=true` 且类型精确匹配，停止
  确认 `testing=false`。未知结果不得重放，权限与契约错误不得被轮询吞掉。
- 临时数据清理：不保存真实设备标识、序列号、响应正文、任务日志或主机信息。

### 未验证事项

- 当前环境未在专用测试硬盘完成快速/完整检测启动、停止、权限不足、提交断网和长期
  轮询行为验收。
- 当前仅有已登记环境的只读核对；真实 NAS 写行为和跨 DSM/Storage Manager 版本矩阵均
  未验证。不同 DSM build、HDD/SSD 类型和 USB/eSATA 扩展设备的字段与错误码差异尚未验证。
- Windows 已有读取、启停核心与原生调用链合成证据，真实检测和辅助功能仍待验收；iPhone、iPad 需回归共享
  Apple 读取改动；Android A7 当前实现见下，专用硬盘、真实 DSM 与设备交互仍待验收。

<a id="dsm-hardware-and-external-extended"></a>
## DSM 硬件信息、外接蓝牙/打印机与电源扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-hardware-and-external-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 硬件与外接设备 |
| 能力名称 | DSM 硬件内存布局/带外管理/风扇/面板与外接蓝牙、打印机、默认权限扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（18 个 API；13 个已提取方法候选、11 个含参数候选、12 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，5 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.ExternalDevice.Bluetooth` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.ExternalDevice.Bluetooth.Device` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.ExternalDevice.Bluetooth.Settings` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.ExternalDevice.DefaultPermission` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `limit`、`offset` | `comment`、`display`、`domain`、`is_admin`、`is_custom`、`is_deny`、`is_readonly`、`is_writable`、`items`、`name`、`role`、`total` 等 | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer` | `v1` / `entry.cgi` (JSON) | `clean` (v1)、`list` (v1)、`print_test` (v1) | `printer_id`、`additional` | `read-verified`（`list` v1）：`{"printers":"array"}`；静态补充：`cups_name`、`driver_brand`、`driver_model`、`enable_airprint`、`fit_to_page`、`google_cloud_print` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer.Driver` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer.Network` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`set` (v1) | `dev_id`、`printer_id` | `code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer.Network.Host` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `ip` | `code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer.OAuth` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"OAuth":"boolean","account":"string"}`；静态补充：`account`、`code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Printer.USB` | `v1` / `entry.cgi` (JSON) | `release_mfp` (v1)、`set` (v1) | `printer_id` | `code` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ExternalDevice.Storage.EUnit` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.ExternalDevice.Storage.Setting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `delalloc`、`forbid_usb`、`non_admin_eject`、`reboot_warning` | `read-verified`（`get` v1）：`{"delalloc":"boolean","forbid_usb":"boolean","needReboot":"boolean","non_admin_eject":"boolean","setting":"boolean","support_exfat_mkfs":"boolean"}`；静态补充：`dev_title`、`status`、`delalloc`、`forbid_usb`、`non_admin_eject`、`reboot_warning` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Hardware.LCM` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `enable_password`、`password`、`password_confirm`、`set` | `enable_password`、`password`、`password_confirm` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Hardware.MemoryLayout` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `memory_layout`、`set`、`id`、`name` | `memory_layout` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Hardware.OOBManagement` | `v1` / `entry.cgi` (JSON) | `exec` (v1)、`list_blocked_ipv4` (v1)、`set`、`update` (v1) | `command`、`oob_ifname`、`limit`、`offset`、`oob_password`、`oob_username` | `datetimesec`、`ip`、`ip_info`、`record_date`、`total` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Hardware.RemoteFanStatus` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Hardware.SpectreMeltdown` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `enable_spectre_meltdown_mitigation`、`set` | `enable_spectre_meltdown_mitigation` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Hardware.VideoTranscoding` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `enable_video_transcoding`、`set`、`id`、`name` | `enable_video_transcoding` | `modules/AdminCenter/admin_center.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
