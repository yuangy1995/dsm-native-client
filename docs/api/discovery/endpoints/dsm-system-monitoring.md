# 系统读取、进程、日志、更新与计划任务

同一功能域的内部接口定义合并于此；每个端点以稳定标识锚点定位，总览与证据入口见[端点索引](INDEX.md)。

<a id="dsm-system-read"></a>
## DSM 基础读取接口


本页保留聚合端点标识，具体设置不重复定义；均为内部 API。

<a id="dsm-system-observability"></a>

### `dsm-system-observability`

`SYNO.Core.System.info` v3、`SYNO.Core.System.Utilization.get` v1 提供系统与性能摘要；进程、连接、日志和更新分别见 [进程](dsm-system-monitoring.md#dsm-system-processes)、[连接](dsm-account-and-connection.md#dsm-current-connection)、[日志](dsm-system-monitoring.md#dsm-system-log)、[更新检查](dsm-system-monitoring.md#dsm-system-update-check)。各分区独立失败，不以空数据替代权限或解析错误。

<a id="dsm-storage-hardware"></a>

### `dsm-storage-hardware`

`SYNO.Storage.CGI.Storage.load_info` v1 为存储读取基线。`SYNO.Core.Storage.Volume.list` v1 无参数时返回 `101`，传入 `offset=0`、`limit=10`、`location="internal"` 时在 DSM 7.2.1-69057 Update 13 实测成功；不覆盖有效的 `load_info` 结果。`SYNO.Storage.CGI.Smart`、`SYNO.Core.Storage.Disk` 的具体调用由 [SMART](dsm-hardware-and-power.md#dsm-smart-test)和[存储入口](../../reference/storage.md)说明。硬件、UPS、电源计划、ZRAM、外接存储见各自记录，不在聚合索引复制写入口状态。

<a id="dsm-administration"></a>

### `dsm-administration`

套件列表 `SYNO.Core.Package.list` v2；详情与控制见 [套件控制](dsm-packages.md#dsm-package-control)和[安装](dsm-packages.md#dsm-package-installation)。计划任务详情/创建/修改 v4、列表/运行 v3 见[任务计划](dsm-system-monitoring.md#dsm-task-scheduler)。其余网络、账号、文件服务、安全与时间设置由[系统管理入口](../../reference/system-management.md)链接到独立参数定义。

### 证据

[环境记录](../environments/INDEX.md)保留版本、权限和方法级结果。聚合端点有读取证据不代表其全部写方法已验证。

### 名称与定位

完整API名为 `SYNO.Core.TaskScheduler`、`SYNO.Core.EventScheduler`（计划与结果）、`SYNO.Core.SyslogClient.Log` 和 `SYNO.LogCenter.History`（日志）；请求细节由上述独立记录维护。`SYNO.Core.Storage.Volume` 的list历史返回101，保持已有降级。`SYNO.Core.Package.Thumb` v1的现行二进制读取见[套件图标](dsm-packages.md#套件图标读取)；源码形态与真实版本证据分别记录。

<a id="dsm-system-processes"></a>
## DSM 系统进程与服务进程组内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-system-processes` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 资源监控 |
| 能力名称 | 系统进程与服务进程组只读摘要 |
| 分类 | `internal` |
| 操作性质 | `read` |
| 风险等级 | `medium` |

### 当前证据与启用边界

静态 API 目录只确认以下方法名：

| API | 方法 | 当前状态 |
| --- | --- | --- |
| `SYNO.Core.System.Process` | `list` | 客户端只读适配已实现，等待真实脱敏响应验证 |
| `SYNO.Core.System.ProcessGroup` | `list` | 可选只读补充，失败时降级 |
| `SYNO.Core.System.ProcessGroup` | `service_info` | 参数、响应与隐私边界未知，保持关闭 |

客户端仅接受运行时 `SYNO.API.Info` 明确返回且包含 v1 的能力。v1 是当前客户端的保守
支持范围，不代表静态证据已经证明所有 DSM build 都提供该版本。能力缺失、仅提供其他
版本或请求失败时，不猜测路径、版本或替代方法。

### 请求契约

进程列表与服务组列表均使用运行时发现的路径和请求格式：

| API / 方法 | 版本 | 参数 |
| --- | ---: | --- |
| `System.Process.list` | v1 | `start=max(0, start)`、`limit=1...500` |
| `System.ProcessGroup.list` | v1 | `start=0`、`limit=1...500` |

macOS 当前从 `start=0` 读取单个最多 500 项的快照，不持续轮询，也不为取得完整列表自动
追加请求。服务端报告总数超过已读取数量，或正好返回 500 项且没有可信总数时，界面明确
提示列表已截断，引导用户使用 DSM 资源监控查看完整信息。

该参数形态目前只有客户端合成请求测试，尚未达到 `observed` 或 `read-verified`。

### 响应白名单

客户端只从 `processes` 或 `items` 容器读取：

- 数字进程编号：`pid` / `process_id`；
- 进程名称：`name` / `process_name`，若值含路径只保留最后一个名称片段；
- 可选状态：`status`；
- 可选服务组标识：`group_id` / `group` / `service`，仅接受字母、数字及 `._-:`。

服务组只从 `groups` 或 `items` 容器读取：

- 稳定标识：`id` / `group_id` / `service`；
- 显示名称：`display_name` / `name` / `service`，若值含路径只保留最后一个片段；
- 可选状态：`status`；
- 非负且有上限的进程数量：`process_count` / `count`。

未知字段一律丢弃。重复进程编号和服务组标识只保留第一项。名称、状态与标识均限制长度，
换行会被折叠，非法标识会被忽略。

### 隐私与写操作边界

领域模型没有命令行、可执行文件路径、工作目录、账号、环境变量、打开文件、监听端口、
来源地址或目标地址字段。即使服务器返回这些内容，Adapter 也不会复制、缓存或展示。
自动化测试使用合成敏感字段确认它们不会出现在结果模型中。

本页面不提供结束进程、发送信号、重启服务、调整优先级或导出原始响应。静态目录也没有
形成任何相关写方法的稳定契约；未来如发现写候选，必须建立独立高风险端点记录、确认、
权限检查、防重复与最终状态复查，不得扩展当前只读接口完成。

### 降级与失败语义

- `System.Process` 缺失或 v1 不在发现范围时，页面显示当前 NAS 不提供该只读能力，且
  不发送猜测请求。
- `System.Process.list` 权限、网络、格式或服务错误只影响系统活动页，不阻断系统概况、
  文件、照片或其他设置。
- `System.ProcessGroup.list` 缺失或失败时保留进程列表，并提示服务组暂不可用。
- 取消请求会继续向上抛出，不转换为部分成功。
- 空列表只在请求成功后显示为空，不把错误解释为“没有进程”。

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `static` | 仅确认 API 与方法名；未保存或提交真实进程响应 | 2026-07-31 | `docs/api/discovery/environments/INDEX.md` |

合成响应、能力协商、字段白名单、截断、零猜测请求和服务组降级测试不能把当前环境提升为
`read-verified`。

### 未验证事项

- 真实 DSM build 的版本、路径、参数名、分页容器、总数字段和权限错误尚未核对。
- 进程与服务组名称、状态枚举、重启瞬间的重复编号和排序稳定性尚未实机验证。
- `service_info` 的必需参数、返回字段、权限与隐私影响未知，保持关闭。
- 当前页面是单次快照，不宣称实时监控；也不展示尚无单位证据的 CPU 与内存数值。

### macOS 兼容候选修复

根据原始开源 Schema 补充 `process[]` 与 `slices[]` 容器；进程的 `command` 仅提取
首个空白前片段的末级名称，参数和目录不进入模型；服务组使用 `unit_name` 标识，
数量可从嵌套 `process[]` 计算。既有 `processes/items` 与 `groups/items` 继续兼容。
读取结果在客户端仍限制最多 500 项，缺失容器报错，服务组异常不阻断进程列表。
来源及当前环境限制见 [2026-09-26 观察](../environments/INDEX.md#2026-09-26-nas-settings-read-observation)；
仅有静态结构线索与合成验证，当前 NAS 读取仍为 `PENDING_USER_VALIDATION`。

### 当前响应核对

在 DSM 7.2.1-69057 Update 12 与 Update 13 官方资源监控中，Process.list v1 成功返回
`process[]` 与 `command/pid/status`，ProcessGroup.list v1 成功返回
`slices[]` 与 `unit_name/name/process[]`。前述兼容候选已得到实机只读响应支持，
未执行进程控制。见 [2026-09-27 实测记录](../environments/INDEX.md#2026-09-27-nas-settings-live-validation)与[2026-12-25 发现记录](../environments/INDEX.md#2026-12-25-full-api-static-discovery)。

<a id="dsm-system-log"></a>
## DSM 系统日志读取内部 API


本页细化既有 `dsm-system-observability` 端点组中的日志能力，来源是已有 API 参考、兼容索引和 Apple 读取适配；不构成新的现场发现、真实日志读取或环境证据等级提升。

### 标识与请求

| 字段 | 值 |
| --- | --- |
| 稳定端点组 | `dsm-system-observability` |
| 组件 / 分类 | `dsm-core` / `internal` |
| API / 方法 | `SYNO.Core.SyslogClient.Log.list` |
| 客户端版本 | v1；`DsmCapabilityDiscovery.supportedRanges` 限制为 1...1 |
| 路径与格式 | 运行时 `SYNO.API.Info` 返回的路径和请求格式，既有 POST 会话构造器 |
| 参数 | `offset` 为非负整数，`limit` 为 1...500 |
| 性质 / 风险 | 只读 / 日志可能包含个人或环境信息 |
| 权限 | 当前会话实际权限；移动 NAS 管理入口另要求明确管理员身份，不据此绕过接口拒绝 |

移动界面每页可选 50、100 或 200 条；按实际偏移读取，不把本页搜索冒充 NAS 全局搜索。排序保持既有接口行为，不添加未记录的查询或排序参数。没有清空、导出或写入日志的请求。

### 响应与客户端解释

- `data.items` 必须为对象数组，行数不超过请求上限；缺失、畸形或没有可读正文的行返回读取错误，不能静默丢行后显示为空。
- 正文沿用既有 `descr` / `message` / `msg` 候选，必须有可读值；不把未识别对象或原始响应直接展示。
- 时间沿用 `time`；来源沿用 `logtype` / `orginalLogType`，后者拼写保持既有适配；等级为 `level`，账号为 `who`。缺失的可选值保持未知或省略，不填造账号、来源或日期。
- `total` 缺失或为 null 时，`NasLogPage.isTotalKnown=false`；数值不完整不能显示成总共零条。当前页面恰好填满时可继续读取，空页和不足一页时停止继续；页面本身保留实际请求偏移。
- 已提供的 `total` 必须是非负整数；`infoCount` / `warnCount` / `errorCount` 是可选计数，未知或无效时不补零。
- 日志随时间增长或轮转，不承诺多次分页属于同一快照。下一页读取失败保留原页及原页码，并显示刷新失败；数量减少后的空页允许返回之前的页。
- 级别使用稳定枚举，本地化文本不进入请求或筛选状态。正文、账号和来源为 NAS 返回的用户数据，保留原文；时间按 App 当前语言显示。

### 失败、取消与隐私

缺能力、版本不支持、权限拒绝、认证或网络错误仅影响日志页面。请求按页面及会话代次隔离，迟到页不能覆盖更新的翻页或新账号。重新绑定同一配置也会清除正文和已打开的详情。

日志只在当前会话的页面内存中保存，不进入恢复记录、诊断日志、分析报告、截图提交或远端问题追踪。自动化使用合成账号、正文和日期。Agent 不读取或导出用户 NAS 的日志正文。

### 环境证据与待验

既有 `lab-a-dsm-7-2-1-69057-u12-20260729` 基线索引记录 SyslogClient.Log.list v1 的 `read-verified` 读取证据（核对日期 2026-07-27），参见 [API 参考](../../README.md)及[兼容索引](../../../../contracts/private-api/compatibility.json)。该历史等级不扩张为移动客户端、其他设备或 DSM 版本的实测结论。

`PENDING_USER_VALIDATION`：两种移动真机及具备日志查看权限的测试账号，分别读取多页、切换页大小、查看长正文、等级筛选、断网重试、日志轮转及切换账号。预期空/失败/未知总数分别表达，详情不串账号、不产生 NAS 写入。只回传版本、权限类别、数量及脱敏步骤/错误；不回传正文、账号、路径、地址、原始响应或凭据。

<a id="dsm-system-update-check"></a>
## DSM 系统更新检查内部 API


### 标识

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-system-update-check` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 系统更新 |
| 能力名称 | 当前版本与可用更新只读检查 |
| 分类 | `internal` |
| 操作性质 | `read` |
| 风险等级 | `medium` |

### 请求契约

检查由两个只读请求组成：

| API / 方法 | 版本 | 参数 | 用途 |
| --- | ---: | --- | --- |
| `SYNO.Core.System.info` | 能力发现范围内版本 | 无业务参数 | 读取当前 DSM 版本 |
| `SYNO.Core.Upgrade.Server.check` | v3 | `user_reading=true`、`need_auto_smallupdate=true`、`need_promotion=false` | 读取当前账号可见的更新候选 |

路径和请求格式必须由 `SYNO.API.Info` 运行时发现。任一能力缺失、v3 不在服务器声明范围
或检查失败时，客户端只显示检查失败，不尝试其他版本、下载或安装方法。

### 响应解释

- 当前版本优先读取 `System.info` 的 `firmware_ver`，兼容 `version`（2026-12-25 实测 `System.info` v3 的 `cpu_cores` 为数字字符串、`up_time` 为时长字符串）。
- 更新可用性与目标版本位于 `Upgrade.Server.check` 的 `update` 对象内（`update.available: bool`、`update.version: string`，而非顶层 `available`）。
- 更新说明只在候选更新中读取 `release_note`、`release_notes`、`whats_new` 或
  `description` 的第一个非空值。
- 版本和说明只清理首尾空白，服务器返回的用户可见正文保持原文。
- 候选版本为空，或与当前版本完全相同时，不宣告存在更新。
- 客户端不根据版本字符串自行计算升级路径，也不把 `promotion` 当作系统更新。
- `update.rss_result` 存在且不是 `success` 时显示读取失败，不以空候选宣告最新。

macOS 将检查结果用于[补丁更新流程](#dsm-system-update-install)；其他端保持只读检查。

### 安装边界

下载安装与最终版本核验由独立端点组定义。检查接口本身不授权安装，也不把候选消失当作安装成功。

### 版本验证

| 环境标识 | 证据等级 | 结果 | 日期 | 证据路径 |
| --- | --- | --- | --- | --- |
| `lab-a-dsm-7-2-1-69057-u12-20260729` | `read-verified` | `System.info` 与 `Upgrade.Server.check` v3 只读结构已核对；未执行下载或安装 | 2026-07-31 | `docs/api/discovery/environments/INDEX.md` |

合成测试覆盖候选更新、无候选、相同版本、空白规范化和请求参数；这些测试不提升下载或
安装行为的证据等级。

### 能力探测与降级

- `System` 与 `Upgrade.Server` 必须分别存在，v3 必须落在更新服务的发现范围内。
- 更新检查失败只影响当次检查，不阻断系统概况、文件或其他设置页面。
- 不自动重试检查，不把网络错误解释为“已是最新版本”。
- 当前版本缺失时仍可展示服务器明确返回的候选版本，但不自行比较版本号。
- 新 DSM build 上继续允许只读检查；安装是否可用由补丁更新端点组的实际能力与预检结果决定。

### 未验证事项

- 无更新、分阶段更新、重大版本、回退版本、区域限制、代理离线和更新服务维护时的所有
  真实响应形态尚未覆盖。
- 发布说明可能包含富文本；当前仅按普通文字展示。
- 原生客户端的实际安装与异常恢复验收见[当前限制](../../../progress/KNOWN_LIMITATIONS.md)。

<a id="dsm-task-scheduler"></a>
## DSM 任务计划与运行结果内部 API


### 标识与证据范围

端点组：`dsm-administration` 的任务计划切片，组件 `dsm-core`，分类 `internal`，
管理风险 `critical`。本文整理自[系统管理参考](../../reference/system-management.md)、
`DsmNasAdministrationRepository` 及其合成测试，不是新的真实 NAS 验证。

### 已记录的只读契约

路径由 SYNO.API.Info 发现；使用 POST 表单封装和既有会话/令牌机制，不记录凭据。

| API / 方法 | 固定版本 | 参数 | 响应 |
| --- | --- | --- | --- |
| SYNO.Core.TaskScheduler.list | 3 | start、limit 整数 | tasks 对象数组；id、name、owner、real_owner、type、action、enable、next_trigger_time、can_run、can_edit |
| SYNO.Core.TaskScheduler.get | 4 | id 整数；可选 real_owner 字符串 | name、owner、real_owner、enable、schedule 对象、extra 对象 |
| TaskScheduler.get 创建模板 | 4 | id=-1、type=script；可选 real_owner | 同详情，使用服务器明确返回的默认值 |
| SYNO.Core.EventScheduler.result_list | 1 | task_name 字符串 | data 直接数组，或 data.results 数组 |
| SYNO.Core.EventScheduler.result_get_file | 1 | task_name、result_id 字符串 | script_in、script_out 可选字符串 |

schedule 白名单为 date_type、week_day、date、repeat_date、monthly_week、hour、minute、
repeat_hour、repeat_min、last_work_hour。extra 白名单为 script、notify_if_error、
notify_mail；不执行返回脚本。运行记录保留 result_id/id、task_name、start_time、
stop_time、exit_info.exit_type/exit_code（或同名顶层字段）、trigger_event。

任务以数字 id 与 real_owner 定位，不能按名称或列表行号伪造身份；结果 ID 必须非空且
属于所选 task_name。未知许可默认关闭，缺失时间不得自动变成零点或每天运行。
缺失/畸形根与真实空列表不同，字段冲突或类型不符不能悄悄丢弃条目。

### 管理操作边界

2026-12-25 官方 `admin_center.js` 核对确认真实 DSM 写命令版本与参数形态：

| API / 方法 | 官方前端版本 | 参数 | 结果边界 |
| --- | --- | --- | --- |
| `SYNO.Core.TaskScheduler.run` | **v2** | `tasks: [{ id, real_owner }]`（对象数组） | 接受只表示开始请求，不代表脚本成功；不能以最新历史记录推断结果 |
| `SYNO.Core.TaskScheduler.set_enable` | **v2** | `status: [{ id, real_owner, enable }]`（对象数组） | 回读相同身份的启用状态，不代表终止正在运行的脚本 |
| `SYNO.Core.TaskScheduler.delete` | **v2** | `tasks: [{ id, real_owner }]`（对象数组） | 完整列表中原数字身份消失才确认；所有者变化不当作删除 |
| `SYNO.Core.TaskScheduler.create` / `set` | **v4** | `name`、`owner`、`enable`、`type=script`、`schedule`、`extra`（root 任务走 `SYNO.Core.TaskScheduler.Root`） | 完整配置回读确认 |
| `SYNO.Core.EventScheduler.run` / `delete` | **v1** | `task_name` 字符串 | 仅事件触发任务使用 |

> 注：`contracts/request-fixtures/task-scheduler/` 中的 `run`/`set-enable`/`delete` 请求快照已按上述官方 `admin_center.js` v2 对象数组契约固化（未在真实 NAS 执行写验收）；旧版客户端存在按 v3 单项 `id` + `real_owner` 构造的历史形态，各端实现须以 v2 对象数组契约为准，且不得将整个 `TaskScheduler` 一律升级到 v4（`list` v4 实测返回 `103`，固定用 v3）。

Windows 四命令核心已接入确认基线、明确管理员与许可检查、固定版本、同目标互斥
及不重放恢复。脚本任务启用/运行还要比对用户预览的 get v4 详情，防止列表不变但
执行代码、用户或计划已变化；启用要求关键计划字段完整。恢复只保存必要任务身份
和结果，不持有脚本或通知内容。运行明确接受后缓存结果；模糊运行不能靠历史记录
自动解除未知状态，需用户在 DSM 核查，客户端不提供强制重放。

create/set v4 保存 name、owner、enable、type=script、schedule 与 extra；编辑额外
发送 id，可选 real_owner 只沿用确认时选择器。schedule 保留服务器既有日期/重复
策略，只编辑 Mac 已提供的 hour/minute/week_day，保留固定 repeat_min_store_config
和 repeat_hour_store_config；未知的可选 date/monthly_week 不补造。extra 为 script、
notify_enable、notify_if_error、notify_mail，通知开关按已记录逻辑由错误通知或邮件
非空推导。脚本和通知值只在当次请求中使用。

保存使用服务器模板与双基线，固定管理员/许可、原身份和执行用户；同目标跨命令互斥。创建候选必须通过get v4完整配置回读，ID/名称存在不能代替脚本、计划、执行用户和通知字段匹配。恢复只保留必要身份及摘要，不存原始脚本；未知只读，不重发。入口按实际能力、参数、权限与安全规则，未实测不产生精确版本白名单，也不宣称真实兼容。

### 安全与未验证事项

Mac 命令模型现先重读列表比对确认任务、许可及执行用户，不再以 owner 代替缺失的
real_owner；启停/删除核对当次成功加载的新列表，失败不使用旧缓存。模糊命令错误
不建议立即重试，运行调用仅表示接受。真实执行结果需按环境记录验证。

Mac 编辑窗口将原始详情快照传回模型；保存前重新核对，保存后用当次列表和详情
逐字段确认，不再凭 ID/名称判断成功。保存开始时复制草稿，保存期间禁用启用开关，
避免界面变化影响已提交值。

脚本、通知地址、命令和输出可能含秘密，只在当前读取/窗口使用，不自动执行、不
写入磁盘、日志、遥测或默认 JSON。结果输出只能在用户选择记录后读取，不随列表
预取。失败只影响任务页，不阻断文件、照片或其他 NAS 页面。

尚未验证真实任务、权限、长输出、计划类型和系统管理任务；不因合成读取成功开放
创建、启停、运行或删除。真实写验收必须另行授权专用、可恢复任务，结果仅回传脱敏
步骤与错误；不提供脚本、邮箱、主机、账号、凭据或原始响应。
<a id="dsm-system-update-install"></a>
## DSM 在线系统与补丁更新

端点组 `dsm-system-update-install`，组件 `dsm-core`，内部 `mixed` 操作，风险 `critical`。安装会中断服务并可能重启 NAS；支持在线单机 `smallupdate` 与具备 `PreCheck` v2 能力的 `dsm` 跨版本更新，不上传本地固件，不执行降级、取消或猜测迁移步骤。路径及参数编码由 `SYNO.API.Info` 发现；`requestFormat=json` 表示参数值 JSON 编码，不改变 HTTP 表单正文。

### 请求与状态

| API / 方法 | 版本 | 参数 | 结果与用途 |
| --- | ---: | --- | --- |
| `SYNO.Core.Upgrade.basic_status` | 1 | 无 | `status`、`allow_upgrade:Boolean`、`target`，准备完成时有 `patch_info` |
| `SYNO.Core.Upgrade.Server.Download.start` | 2 | `target="update"`、`need_auto_smallupdate=true` | 开始服务器提供的在线更新下载；成功响应不表示下载完成 |
| `SYNO.Core.Upgrade.Server.Download.progress` | 2 | `need_download_target=true` | `percent:Number`、`status`、`target`、`version` |
| `SYNO.Core.Upgrade.status` | 1 | `feasibility_check=true` | 安装许可与可行性；`check_type=hard/soft` 分别有阻断/额外确认提示 |
| `SYNO.Core.Upgrade.check_having_upgradeable_drives` | 1 | `upgrade_to={base:buildnumber,nano:smallfixnumber}` | 官方安装前驱动检查；返回布尔值，失败停止，客户端统一明确提示可能重启 |
| `SYNO.Core.Upgrade.PreCheck.start` | 2 | `lang="chs"\|"enu"`、`type="server"` | 仅 `upgradetype="dsm"` 调用；返回 `eulacheck`、`eulacheck_content`、`precheck`、`precheck_info:{can_continue,leading_note,message}` |
| `SYNO.Core.Upgrade.start` | 1 | `force=true`、`type="server"` | 明确成功仅表示接受安装；提交阶段断线或 HTTP 5xx 保留结果未知且不重放 |
| `SYNO.Core.Upgrade.progress` | 1 | 无 | `percent:Number`、`type`、`step`；`step` 具体值尚未形成稳定映射，不由它猜测迁移/重启阶段 |

已观察 `basic_status` 的 `none`、`downloading`、`ready_upgrade`；官方脚本静态确认 `upgrading` 表示安装中、`system_busy` 表示系统忙。安装中可只读读取进度，未知或非 `update` 下载目标不冒充当前更新。`patch_info` 包含 `buildnumber`、`smallfixnumber`、`upgradetype`（`"smallupdate"` 或 `"dsm"`）、`reboot`（补丁可为 `"now"`，大版本观察为布尔 `true`）、`restart_all`、`restart_some`、`restart_pkgs`、`restart_servs`。不保存机型唯一标识或私有地址。百分比仅接受 0–100 的有效数字，缺失时显示不定进度，不自行计时填充。

### 许可、确认与恢复

- 下载前重新检查相同候选及 `status=none / allow_upgrade=true`；安装前及用户确认后均重新检查相同候选、已下载版本的 build/Update、实际许可、可行性、驱动检查及（大版本时）`PreCheck.start` v2。
- 安装确认绑定一次性计划。任何 `status(feasibility_check=true)` 的 `hard`、`soft` 或未知可行性警告均转到 DSM；发现 `SYNO.SHA.Upgrade` 时保留集群专用流程，普通安装入口关闭。大版本 `dsm` 必须完成 `PreCheck.start` v2：`precheck_info.can_continue != true` 为硬阻断，清洗 HTML 后向用户展示具体原因并禁止安装；`can_continue == true` 且存在警告或存在服务条款（`eulacheck`）时须向用户完整展示并确认，缺少条款正文或确认期间预检结果变化均停止提交。
- 重复安装和电源操作互斥；可能提交后只读查询。带 DSM 错误码的明确拒绝或提交前证书错误可以释放安装保护，HTTP 5xx 等没有明确拒绝证据的响应保留结果未知。关闭弹窗不取消 NAS 工作；再打开继续读取同一内存状态。不新增持久化记录、不保存会话或凭据。重新登录或重启 App 后重新检查 NAS 当前版本，不自动认领或重放旧安装。
- 安装期间只读取 NAS 本机版本和进度，不依赖外部更新服务器再次返回候选。安装 100% 只进入等待恢复；只有 `basic_status` 返回 `none`、`System.info.firmware_ver` 的完整版本与已确认目标一致，且含目标 build/Update，才能报告更新完成。需要重启的更新（含全部 `dsm` 跨版本更新）还须用 `System.info.up_time` 核对启动发生在安装提交后；运行时间缺失时保留未确认状态。缺少补丁号、旧版本、候选消失或网络恢复均不足以确认成功。
- 网络不可达/超时显示等待恢复；认证、权限和证书错误停止自动读取并给出恢复动作。轮询每 5 秒，最长 40 分钟，超时后保留未确认状态并允许用户手动回读。

### 证据与五端影响

[2026-10-22 官方升级观察](../environments/INDEX.md#2026-10-22-dsm-update-observation)覆盖 DSM 7.2.1-69057 Update 12 到 Update 13 的下载、安装接受、进度与重启后版本回读；[2026-12-01 跨版本前置检查观察](../environments/INDEX.md#2026-12-01-dsm-major-update-precheck)覆盖 DSM 7.2.1-69057 Update 13 面向 DSM 7.2.2-72806 Update 11 的 `basic_status`、`status`、`PreCheck.start` v2（硬阻断形态）与 `check_having_upgradeable_drives` 布尔返回只读结构。以上均不是原生客户端实际提交安装的验收；大版本实际安装、EULA/软警告确认后提交与重启回读仍未验证。

macOS 使用向后兼容的增量共享领域类型与 Repository 实现；iPhone/iPad 不新增安装入口，Windows/Android 代码与安装范围不变。合成回归检查许可、版本变化、可行性警告、大版本 `PreCheck` 硬阻断/软警告/EULA、重复提交、断线未知与阶段展示；未完成的真实环境项只见[当前限制](../../../progress/KNOWN_LIMITATIONS.md)。

<a id="dsm-core-system-extended"></a>
## DSM 核心系统、更新、CMS、媒体索引与杂项维护内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-core-system-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 核心系统管理 |
| 能力名称 | DSM 自动更新/集群更新、CMS 集中管理、媒体索引与转码、配置备份、任务/事件调度与系统维护扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `high` |
| 证据等级 | `static` + 部分 `read-verified`（72 个 API；49 个已提取方法候选、37 个含参数候选、37 个含响应字段/骨架，其中 26 个完成脱敏只读响应骨架核验，23 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.ActionPriv` | `v1` / `entry.cgi` (JSON) | `export` (v1)、`get` (v1)、`preview` (v1)、`set` (v1) | `name`、`directory`、`local`、`roles`、`add_roles`、`delete_roles` | `display`、`id`、`group`、`roles`、`user`、`code`、`privileges` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ActionPriv.Role` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `htmlEncode`、`itemCls` | `read-verified`（`list` v1）：`{"roles":["object"]}`；静态补充：`roles` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.BackgroundTask` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `custom` | `read-verified`（`get` v1）：`{"task_conf_time":{"nsec":"number","sec":"number"},"task_data_time":{"nsec":"number","sec":"number"},"task_groups":{"ActiveInsight":"object","SynoFinder":"object","hybrid_s...` | `webman/taskbar/dist/dsm.taskbar.bundle.js` |
| `SYNO.Core.Backup.ED` | `v1` / `entry.cgi` (JSON) | `ensure_package_installed_and_started` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.CMS` | `v1–v2` / `entry.cgi` (JSON) | `disjoin` (v2) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.CMS.Cache` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.CMS.Identity` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.CMS.Info` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `additional` | `read-verified`（`get` v1）：`{"joined":"boolean"}`；静态补充：`additional`、`joined`、`enable_ovs` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.CMS.Policy` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.CMS.ServerInfo` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.CMS.Task` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.CMS.Token` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.DataCollect` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`request` (v1)、`set` (v1) | `after`、`enable`、`password`、`required_rules` | `read-verified`（`get` v1）：`{"enable":"boolean"}`；静态补充：`enable`、`result` | `SynologyDrive/admin_bundle.js`、`SynologyDrive/cloudstation.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.DataCollect.Application` | `v1` / `entry.cgi` (JSON) | `record` (v1) | `app` | 静态调用未提取显式字段（待实机观察） | `synoSDSjslib/dist/extjs-patch.bundle.js` |
| `SYNO.Core.DisableAdmin` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"notify_disable_admin":"boolean"}` | `modules/DisableAdminNotification/DisableAdminNotification.js` |
| `SYNO.Core.EW.Info` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `use_extended_cache` | `read-verified`（`get` v1）：`{"have_applied_eunit":"boolean","info":{"sn":"string","status":"string"},"mail":"string","show_welcome_page":"boolean"}`；静态补充：`have_applied_eunit`、`info`、`is_logged_in`、`mail` | `modules/AdminCenter/admin_center.js`、`modules/WelcomeApp/PromotionApp.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.EventScheduler.Root` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`set` (v1) | `clear` | `errors` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Factory.Config` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Factory.Manutild` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.FileHandle` | `v1` / `entry.cgi` (JSON) | `delete_db` (v1)、`export` (v1)、`get` (v1)、`kick` (v1)、`kickable_list` (v1) | `filter`、`forceReload`、`sort_by`、`sort_direction`、`deleteConfirm`、`direction`、`limit`、`offset`、`pids` | `read-verified`（`get` v1）：`{"OpenedFiles":["object"],"total":"number"}`；静态补充：`total`、`kickable` | `modules/ResourceMonitor/resource.js` |
| `SYNO.Core.Findhost` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `key`、`mode` | `display`、`hostname`、`http`、`https`、`ip`、`osname`、`status` | `HyperBackup/util.js`、`SMBService/smb-tab.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.Core.GroupSettings` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Help` | `v1` / `entry.cgi` (JSON) | `get_online_help_url` (v1)、`get_search_result` (v1)、`get_tree` (v1)、`request` (v1) | `rand`、`dsm`、`lang`、`query`、`treeNode`、`unique`、`node`、`offline`、`topic` | `read-verified`（`get_tree` v1）：`{"online":"boolean","onlineURL":"string","tree":["object"]}` | `modules/HelpBrowser/HelpBrowser.js`、`modules/HelpBrowser/HelpUtils.js` |
| `SYNO.Core.MediaIndexing` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`reindex` (v1)、`status` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`status` v1）：`{"reindexing":"boolean"}`；静态补充：`has_fail`、`result` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.MediaIndexing.IndexFolder` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1)、`status` (v1) | `folders` | `read-verified`（`get` v1）：`{"folders":["object"]}`；静态补充：`default`、`exist`、`folders`、`music`、`name`、`path` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.MediaIndexing.MediaConverter` | `v1–v2` / `entry.cgi` (JSON) | `dummy` (v1,v2)、`pause` (v2)、`resume` (v1,v2)、`status` (v1,v2) | `delay_hours` | `read-verified`（`status` v1）：`{"photo_remain":"number","photo_total":"number","resume_time":"number","status":"string","thumb_remain":"number","thumb_total":"number","video_remain":"number","video_total...` | `modules/ThumbConvertProgress/ThumbConvertProgressVue.js` |
| `SYNO.Core.MediaIndexing.Scheduler` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `end`、`scheduler_enabled`、`set`、`start`、`week` | `display`、`duration`、`end`、`mode`、`scheduler_enabled`、`start`、`value`、`week` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.MediaIndexing.ThumbnailQuality` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `set`、`thumbnail_quality` | `read-verified`（`get` v1）：`{"packages":["object"],"thumbnail_quality":"string"}`；静态补充：`display`、`thumbnail_quality`、`value` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.NormalUser` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1,v2)、`request` (v1)、`reset` (v1,v2)、`set` (v1,v2) | `SynoConfirmPWToken`、`email`、`name`、`new_pwd`、`old_password`、`old_pwd`、`password` | `read-verified`（`get` v1）：`{"OTP_enable":"boolean","OTP_enforced":"boolean","disallowchpasswd":"boolean","editable":"boolean","email":"string","fullname":"string","password_last_change":"number","use...`；静态补充：`email`、`has_fail`、`ldapServerAddr`、`userDN` | `SecureSignIn/SecureSignIn.js`、`modules/AdminCenter/admin_center.js`、`modules/HelpBrowser/HelpBrowser.js` |
| `SYNO.Core.NormalUser.LoginNotify` | `v1` / `entry.cgi` (JSON) | `check` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/LoginNotify/LoginNotify.js` |
| `SYNO.Core.PhotoViewer` | `v1` / `entry.cgi` (JSON) | `info` (v1)、`list` (v1) | `get_ame_info_only`、`path`、`share`、`sort_by`、`sort_dir`、`seq` | `has_ame_v2`、`has_license`、`seq`、`support_hevc` | `modules/PhotoViewer/PhotoViewer.js` |
| `SYNO.Core.Polling.Data` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `action`、`interval`、`load_disabled_port`、`port` | `read-verified`（`get` v1）：`{"diskList":"array"}`；静态补充：`diskList` | `StorageManager/storage_panel.js`、`modules/PollingTask/PollingTask.js` |
| `SYNO.Core.Promotion.Info` | `v1` / `entry.cgi` (JSON) | `get_install_confirm` (v1)、`get_old_patch` (v1)、`is_2FA_enabled` (v1)、`is_AMFA_enabled` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get_old_patch` v1）：`{"buildnumber":"string","productversion":"string","smallfixnumber":"string"}` | `modules/WelcomeApp/PromotionApp.js` |
| `SYNO.Core.Promotion.PreInstall` | `v1` / `entry.cgi` (JSON) | `enable_preinstall` (v1)、`get_install_confirm` (v1)、`get_never_show` (v1)、`get_old_patch` (v1)、`info` (v1)、`set_installing_pkg` (v1)、`set_never_show` (v1)、`set_not_install` (v1)、`set_preinstall_cnt` (v1)、`start_preinstall` (v1) | `installDrive`、`installOffice`、`installPhoto` | `read-verified`（`get_never_show` v1）：`{"never_show":"string"}` | `modules/WelcomeApp/PromotionApp.js` |
| `SYNO.Core.QuickStart.Info` | `v1–v3` / `entry.cgi` (JSON) | `check_permission` (v1)、`hide_welcome` (v1,v3)、`load_ds_info` (v3)、`request` (v1,v2,v3)、`set` (v1,v2,v3)、`set_confautobkp` (v1,v2,v3)、`set_mib` (v1,v2,v3)、`set_udc` (v1,v2,v3)、`set_wizard_step` (v1,v2,v3) | `date_format`、`time_format`、`welcome_upgrade_step`、`hide_first_admin`、`quickstart_wizard_step`、`confautobkp_value`、`enable`、`mib_value`、`monitoring_service`、`udc_value`、`enable_mail`、`mail` | `read-verified`（`load_ds_info` v3）：`{"admin_configured":"boolean","ew20_website_url":"string","first_admin_login":"boolean","privacy_agreement":"string","promote_ew":"boolean","udc_check_state":"string","udc_...`；静态补充：`ew20_website_url` | `modules/WelcomeApp/PromotionApp.js`、`modules/WelcomeApp/UDC.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.QuickStart.Install` | `v1` / `entry.cgi` (JSON) | `install_sur` (v1)、`quick_create` (v1) | `path` | 静态调用未提取显式字段（待实机观察） | `modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.Quota` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`inspect` (v1)、`set` (v1) | `groups`、`name`、`owner_type`、`subject_type`、`support_share_quota`、`group_quota`、`user_quota`、`additional`、`share_type`、`user_group_type` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.ResetAdmin` | `v1` / `entry.cgi` (JSON) | `disable` (v1)、`get` (v1)、`set` (v1) | `expired`、`name`、`password` | 静态调用未提取显式字段（待实机观察） | `modules/ResetAdminApp/ResetAdminApp.js` |
| `SYNO.Core.SecurityScan.Conf` | `v1` / `entry.cgi` (JSON) | `first_get` (v1)、`get` (v1)、`group_enum` (v1)、`group_set` (v1)、`set` (v1)、`time_get` (v1) | `argGroup`、`Input`、`enableSchedule`、`hour`、`minute`、`scheduleTaskId`、`weekday` | `read-verified`（`get` v1）：`{"defaultGroup":"string","enableSchedule":"boolean","hour":"number","minute":"number","scheduleTaskId":"number","success":"boolean","updateBeforeScan":"boolean","weekday":"...`；静态补充：`has_fail`、`id`、`open`、`result`、`scheduleTaskId`、`status` | `modules/HelpBrowser/HelpBrowser.js`、`modules/SecurityScan/synosecurityscan.js` |
| `SYNO.Core.SecurityScan.Operation` | `v1` / `entry.cgi` (JSON) | `stop` (v1)、`update` (v1) | `lang` | 静态调用未提取显式字段（待实机观察） | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.Core.SecurityScan.Status` | `v1` / `entry.cgi` (JSON) | `rule_get` (v1)、`system_get` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/SecurityScan/synosecurityscan.js` |
| `SYNO.Core.Service` | `v1–v3` / `entry.cgi` (JSON) | `add` (v1)、`control` (v1)、`get` (v1,v2,v3)、`set` (v1) | `action`、`group`、`name`、`additional`、`service_id` | `service`、`enable`、`register_ip` | `modules/AdminCenter/admin_center.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.Service.Conf` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Service.PortInfo` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1)、`load` (v1)、`policy_check` (v1) | `name`、`adapter`、`service_id`、`target` | `read-verified`（`load` v1）：`{"port_info":["object"]}`；静态补充：`result` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Storage.Disk.FWUpgrade` | `v1` / `entry.cgi` (JSON) | `get_summary` (v1)、`poll` (v1)、`request` (v1) | `source` | `drives`、`status` | `StorageManager/storage_notification.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Core.Storage.Pool` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `limit`、`offset` | `read-verified`（`list` v1）：`{"pools":["object"]}` | `HybridShare/C2FS.js`、`ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.Core.Storage.iSCSILUN` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | `spaceID` | 未知（不猜测） | `StorageManager/storage_panel.js` |
| `SYNO.Core.SupportForm.Form` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`query` (v1)、`upload` (v1) | `tid`、`dsm_user`、`support_form_key` | `read-verified`（`get` v1）：`{"buildphase":"string","model":"string","server_baseurl":"string","sn":"string","tid":"string","timestamp":"number","version":"string"}` | `SupportForm/SupportForm.js`、`modules/SupportForm/SupportForm.js` |
| `SYNO.Core.SupportForm.Log` | `v1` / `entry.cgi` (JSON) | `collect`、`download` (v1)、`polling` (v1)、`status` (v1) | `app_list`、`path`、`task_id` | `app_list`、`fan_num`、`result` | `SupportForm/SupportForm.js`、`modules/SupportForm/SupportForm.js` |
| `SYNO.Core.SupportForm.Service` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `enable_support_channel`、`expiredate`、`remote_fieldset`、`sns_identifier_key` | `enable_support_channel`、`expiredate`、`remote_fieldset`、`sns_identifier_key`、`app_list`、`enable`、`fan_num`、`id`、`name` | `SupportForm/SupportForm.js`、`modules/SupportForm/SupportForm.js` |
| `SYNO.Core.Synohdpack` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.System.ResetButton` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `set` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.System.Status` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"ext_nic_is_incompatible":"boolean","is_system_crashed":"boolean","upgrade_ready":"boolean"}`；静态补充：`ext_nic_is_incompatible`、`ext_nic_names`、`is_system_crashed`、`show_beep_panel`、`upgrade_ready` | `modules/SystemStatusChecker/SystemStatusChecker.js` |
| `SYNO.Core.System.SystemHealth` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"hostname":"string","interfaces":["object"],"rule":{"description":"object","id":"string","priority":"number","type":"number"},"uptime":"string"}` | `modules/SystemInfoApp/SystemHealthWidget.js` |
| `SYNO.Core.TaskScheduler.Root` | `v1–v4` / `entry.cgi` (JSON) | `create` (v4)、`set` (v4) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/TaskSchedulerUtils/TaskSchedulerUtils.js` |
| `SYNO.Core.Tuned` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.UISearch` | `v1` / `entry.cgi` (JSON) | `uisearch` (v1) | `dsm`、`lang`、`query`、`treeNode`、`unique` | `it`、`items` | `synoSDSjslib/dist/extjs-patch.bundle.js`、`SynoFinder/Finder.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Upgrade.AutoUpgrade` | `v1` / `entry.cgi` (JSON) | `cancel` (v1)、`status` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`status` v1）：`{"autoupdate_status":"string"}`；静态补充：`code`、`autoupdate_status` | `modules/AdminCenter/admin_center.js`、`modules/DSMUpdateNotify/DSMUpdateAction.js` |
| `SYNO.Core.Upgrade.Cluster.Patch` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Cluster.Server` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Cluster.Server.Download` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Group` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Group.Download` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Group.Setting` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.GroupInstall` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.GroupInstall.Network` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.JuniorModeData` | `v1` / `entry.cgi` (JSON) | `cleanup` (v1)、`get_info` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/DesktopProgress/DesktopProgress.js`、`modules/JuniorModeDataCleanup/JuniorModeDataCleanup.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.Upgrade.Patch` | `v1–v2` / `entry.cgi` (JSON) | `clean` (v1)、`send_remote_webapi` (v1)、`upload` (v1) | `remote_api`、`remote_method`、`remote_version`、`file`、`formData`、`target` | `file`、`target` | `modules/AdminCenter/admin_center.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.Upgrade.RemoteAction` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Upgrade.Setting` | `v1–v4` / `entry.cgi` (JSON) | `get` (v1,v2,v3,v4)、`is_upgraded_from_dsm_62` (v1,v4)、`progress` (v1,v2,v3)、`request` (v1,v4)、`set` (v1,v4) | `need_download_target`、`autoupdate_type` | `read-verified`（`get` v1）：`{"auto_download":"boolean","upgrade_type":"string"}`；静态补充：`has_fail`、`promotion`、`result`、`update` | `modules/AdminCenter/admin_center.js`、`modules/EnableNewUpdateSetting/EnableNewUpdateSetting.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.UserSettings` | `v1` / `entry.cgi` (JSON) | `apply` (v1)、`get` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"<key>":{}}` | `synoSDSjslib/dist/sds.bundle.js`、`FileBrowser/FolderSharingBase.js`、`Spreadsheet/dist/ui.basic_app.js` |
| `SYNO.Core.Virtualization.Host.Capability` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `Virtualization/virtualization.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含配置修改、任务控制、文件/数据写入或同步策略变更候选；禁止仅凭静态提取结果直接放开写操作，调用前须先完成能力发现、账号权限检查、用户确认与结果复查。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-iscsi-and-san"></a>
## DSM iSCSI Target、LUN 与光纤通道内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-iscsi-and-san` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM SAN 与 iSCSI |
| 能力名称 | DSM iSCSI LUN、Target、主机映射、LUN 备份与光纤通道管理接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（8 个 API；6 个已提取方法候选、6 个含参数候选、6 个含响应字段/骨架，其中 6 个完成脱敏只读响应骨架核验，2 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.ISCSI.FCTarget` | `v1` / `entry.cgi` (JSON) | `disable` (v1)、`enable` (v1)、`get` (v1)、`list` (v1) | `target_id`、`additional` | `read-verified`（`list` v1）：`{"targets":"array"}`；静态补充：`connected_sessions`、`enabled`、`error_frames`、`port`、`rx_frames`、`speed` | `ScsiTarget/iscsi.js` |
| `SYNO.Core.ISCSI.Host` | `v1` / `entry.cgi` (JSON) | `acl_masks_add` (v1)、`create` (v1)、`delete` (v1)、`list` (v1)、`lun_acl_masks_set` (v1)、`map_initiator` (v1)、`set` (v1)、`unmap_initiator` (v1) | `acls`、`host_id`、`initiator_ids`、`uuid`、`additional`、`description`、`name`、`protocol` | `read-verified`（`list` v1）：`{"hosts":"array"}`；静态补充：`gridpanel`、`has_fail`、`getLunPrivilege`、`getSelectedInitiators`、`host_id`、`uuid` | `ScsiTarget/iscsi.js` |
| `SYNO.Core.ISCSI.LUN` | `v1` / `entry.cgi` (JSON) | `acl_masks_add` (v1)、`acl_masks_set` (v1)、`clone` (v1)、`clone_snapshot` (v1)、`create` (v1)、`create_feasibility_check` (v1)、`defrag` (v1)、`delete` (v1)、`delete_snapshot` (v1)、`get_sched_frequency` (v1)、`get_worm_lock` (v1)、`host_acl_masks_set` (v1)、`list` (v1)、`list_snapshot` (v1) 等（共 27 项） | `acls`、`permission`、`target_ids`、`uuid`、`is_count_only`、`src_lun_uuid`、`deleted_by`、`snapshot_uuid`、`snapshot_uuids`、`additional`、`mode`、`interval`、`limit`、`location` 等 | `read-verified`（`list` v1）：`{"luns":["object"]}`；静态补充：`result`、`sendWebAPI`、`view`、`errors`、`name`、`has_fail` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js`、`StorageManager/storage.js` |
| `SYNO.Core.ISCSI.Lunbkp` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.ISCSI.Node` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`log_clear` (v1)、`log_export` (v1)、`log_list` (v1)、`set` (v1)、`welcome_set` (v1) | `additional`、`date_from`、`keyword`、`limit`、`mapping`、`promote_storage_console` | `read-verified`（`get` v1）：`{"chap_info":{"auth_type":"number","mutual_password":"string","mutual_user":"string","password":"string","user":"string"},"rod_key":"string","show_welcome_page":"boolean","...`；静态补充：`display`、`value`、`event`、`id`、`items`、`log_level` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.Core.ISCSI.Replication` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `lun_uuid` | `read-verified`（`list` v1）：`{"tasks":"array"}`；静态补充：`tasks` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.Core.ISCSI.Target` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`create_default_target` (v1)、`delete` (v1)、`list` (v1)、`map_lun` (v1)、`network_portals_add` (v1)、`network_portals_remove` (v1)、`set` (v1)、`unmap_lun` (v1) | `target_id`、`additional`、`is_soft_feas_ignored` | `read-verified`（`list` v1）：`{"targets":["object"]}`；静态补充：`has_fail`、`result`、`target_id`、`uuid`、`targets`、`luns` | `ScsiTarget/iscsi.js`、`SnapshotReplication/disaster_recovery.js` |
| `SYNO.Core.ISCSI.VMware` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-log-center-extended"></a>
## 日志中心日志查询、接收规则与归档存储内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-log-center-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 日志中心 |
| 能力名称 | 日志中心日志检索、Syslog 客户端/证书、接收规则与归档存储配置接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（5 个 API；5 个已提取方法候选、5 个含参数候选、5 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，0 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.LogCenter.Client` | `v1–v2` / `entry.cgi` (JSON) | `set` (v2)、`test` (v1) | `set`、`enable`、`format`、`port`、`protocol`、`server`、`server_type`、`ssl` | `clients`、`display`、`value` | `LogCenter/LogCenterExt.js` |
| `SYNO.LogCenter.Client.CA` | `v1` / `entry.cgi` (JSON) | `download` (v1)、`upload` (v1) | `_syno_fsdn`、`upload_crt` | `_syno_fsdn`、`upload_crt` | `LogCenter/LogCenterExt.js` |
| `SYNO.LogCenter.Log` | `v1–v2` / `entry.cgi` (JSON) | `attr_enum` (v1)、`clear` (v1)、`export` (v1)、`get_remotearch_subfolder` (v1)、`list` (v2) | `attr`、`db_path`、`logtype`、`path`、`category`、`date_from`、`date_to`、`dir`、`format`、`hostname`、`keyword`、`level`、`program`、`sort` 等 | `read-verified`（`list` v2）：`{"items":"array","total":"number"}`；静态补充：`items`、`total`、`host_list` | `LogCenter/LogCenterExt.js`、`modules/LogCenter/synosyslog.js` |
| `SYNO.LogCenter.RecvRule` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`disable` (v1)、`enable` (v1)、`list` (v1)、`set` (v1) | `format`、`name`、`origin_name`、`port`、`protocol`、`ssl`、`clear` | `read-verified`（`list` v1）：`{"items":"array","total":"number"}`；静态补充：`enable`、`name`、`items`、`total` | `LogCenter/LogCenterExt.js`、`modules/LogCenter/synosyslog.js` |
| `SYNO.LogCenter.Setting.Storage` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `by_device`、`set` | `read-verified`（`get` v1）：`{"archive":"number","by_device":"number","compress":"number","count":"number","enable_count":"number","enable_time":"number","format":"boolean","path":"string","path_error_...`；静态补充：`display`、`value`、`by_device` | `LogCenter/LogCenterExt.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-notification-and-reports"></a>
## DSM 通知规则、存储空间分析报告与系统日志扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-notification-and-reports` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 通知与存储分析 |
| 能力名称 | DSM 邮件/推送/Webhook 通知渠道与规则模板、存储空间分析器报告及系统通知接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（39 个 API；32 个已提取方法候选、23 个含参数候选、22 个含响应字段/骨架，其中 13 个完成脱敏只读响应骨架核验，7 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.DSMNotify` | `v1` / `entry.cgi` (JSON) | `notify` (v1) | `action`、`clean`、`notifyIds` | `deleting`、`expanded`、`firstItem`、`items`、`remainItems` | `modules/DSMNotify/DSMNotify.js`、`modules/DSMNotify/DSMNotifyVueBundle.js` |
| `SYNO.Core.DSMNotify.MailContent` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/DSMNotify/DSMNotifyVueBundle.js` |
| `SYNO.Core.DSMNotify.Strings` | `v1` / `entry.cgi` (JSON) | `get` (v1) | `lang`、`pkgName` | `read-verified`（`get` v1）：`{}` (空对象) | `modules/DSMNotify/DSMNotify.js` |
| `SYNO.Core.Notification.Advance.CustomizedData` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`reset` (v1)、`set` (v1) | `tag` | `read-verified`（`get` v1）：`{"content":"string","default_content":"string","default_subject":"string","subject":"string"}` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Advance.FilterSettings` | `v1–v2` / `entry.cgi` (JSON) | `list` (v2) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v2）：`{"All":["object"]}` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Advance.FilterSettings.Profile` | `v1` / `entry.cgi` (JSON) | `list` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`list` v1）：`{"profiles":["object"]}` | `modules/DSMNotify/CheckMailIsEnabledTray.js` |
| `SYNO.Core.Notification.Advance.FilterSettings.Template` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `settings`、`template_id`、`template_name` | `read-verified`（`list` v1）：`{"templates":["object"]}` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Advance.Variables` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"company_name":"string","http_url":"string"}` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Advance.WarningPercentage` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `warn_percent`、`warn_type` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.CMS` | `v1` / `entry.cgi` (JSON) | `send_test` (v1) | 静态调用未提取显式键名（待实机观察） | `__esModule`、`default` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Notification.CMS.Conf` | `v1–v2` / `entry.cgi` (JSON) | `set` (v2) | `set` | `button` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Notification.Line` | `v1` / `entry.cgi` (JSON) | `get_bot_info` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Mail` | `v1` / `entry.cgi` (JSON) | `refresh_token` (v1)、`send_test` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Mail.Auth` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Notification.Mail.Conf` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1,v2)、`getEnable` (v1)、`query` (v2)、`refresh_permission` (v1,v2)、`request` (v1)、`set` (v1,v2) | `callbacks`、`mail_enabled` | `read-verified`（`get` v1）：`{"enable_mail":"boolean","enable_oauth":"boolean","in_use":"array","mail":"array","send_welcome_mail":"boolean","sender_mail":"string","sender_name":"string","smtp_auth":{"...`；静态补充：`code`、`display`、`enable_mail`、`has_fail`、`send_welcome_mail`、`value` | `Chat/synochat-common.js`、`DirectoryServer/synoldap.js`、`SecureSignIn/SecureSignIn.js` |
| `SYNO.Core.Notification.Mail.Oauth` | `v1` / `entry.cgi` (JSON) | `gmail` (v1)、`outlook` (v1) | `code`、`code_challenge` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Mail.Profile.Conf` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`get` (v1)、`request` (v1)、`set` (v1) | `profile_id` | `account`、`enable_mail`、`is_logged_in`、`template_id` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Push` | `v1` / `entry.cgi` (JSON) | `send_test` (v1) | `target_id_list` | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Push.AuthToken` | `v1` / `entry.cgi` (JSON) | `get` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.Push.Conf` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Notification.Push.Mail` | `v1–v2` / `entry.cgi` (JSON) | `get` (v2)、`send_test` (v1)、`set` (v1,v2) | `enable`、`enable_mail`、`enc_method`、`mail`、`overwrite` | `read-verified`（`get` v2）：`{"enable_mail":"boolean","mail":["string"],"subject_prefix":"string","template_id":"number"}` | `modules/AdminCenter/NotificationVueBundle.js`、`modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Core.Notification.Push.Mobile` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1)、`list` (v1,v2)、`set` (v1,v2)、`unpair` (v2) | `settings`、`target_id_list` | `read-verified`（`list` v1）：`{"count":"number","list":"array","success":"boolean"}` | `modules/AdminCenter/NotificationVueBundle.js`、`modules/HelpBrowser/HelpBrowser.js` |
| `SYNO.Core.Notification.Push.Webhook.Provider` | `v1–v2` / `entry.cgi` (JSON) | `create` (v2)、`delete` (v2)、`list` (v2)、`send_test` (v2)、`set` (v2) | `profile_id` | `read-verified`（`list` v2）：`{"count":"number","list":"array"}` | `modules/AdminCenter/NotificationVueBundle.js` |
| `SYNO.Core.Notification.SMS` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Notification.SMS.Conf` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Notification.SMS.Provider` | `v1–v2` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Notification.Sysnotify` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Report` | `v1` / `entry.cgi` (JSON) | `create` (v1)、`delete` (v1)、`export` (v1)、`get` (v1)、`list` (v1)、`set` (v1) | `id`、`clear` | `read-verified`（`list` v1）：`{"reports":["object"],"total":"number"}`；静态补充：`code`、`errors`、`summary`、`status`、`is_confirm_duplicate_running`、`reports` | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.Analyzer` | `v1` / `entry.cgi` (JSON) | `confirmduplicate` (v1)、`getdata` (v1) | `id`、`filter`、`folder_id`、`limit`、`offset`、`profile`、`source`、`time` | `code`、`analyses`、`choose`、`confirm_duplicate_group_id`、`confirm_duplicate_group_id_order`、`count`、`duplicate_group_id`、`duplicate_group_id_order`、`exists`、`full_path`、`group_name`、`in_worm_share` 等 | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.Analyzer.File` | `v1–v2` / `entry.cgi` (JSON) | `duplicate` (v2)、`getdata` (v1,v2)、`status` (v1) | `profile`、`filter` | 静态调用未提取显式字段（待实机观察） | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.Analyzer.Share` | `v1` / `entry.cgi` (JSON) | `file_type` (v1)、`getdata` (v1)、`usage` (v1)、`user_quota` | `time`、`profile` | `code`、`each` | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.Config` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"default_audio":"string","default_document":"string","default_exe":"string","default_image":"string","default_iso":"string","default_video":"string","default_web":"string"...`；静态补充：`reports`、`code` | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.History` | `v1–v2` / `entry.cgi` (JSON) | `get` (v1) | `id` | `consumed_time`、`histories`、`link`、`profile_name`、`time` | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.Report.Redirect` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Core.Report.Util` | `v1` / `entry.cgi` (JSON) | `delete_file` (v1)、`list_share` (v1) | `path`、`profile_name`、`time` | `code`、`analyses`、`each` | `StorageAnalyzer/storageanalyzer.js` |
| `SYNO.Core.SyslogClient.FileTransfer` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`get_level` (v1)、`list_ftp_share` (v1)、`set` (v1)、`set_level` (v1) | `loglevel`、`protocol`、`afp`、`cifs`、`ftp`、`webdav` | `read-verified`（`get` v1）：`{"afp":"boolean","cifs":"boolean","filestation":"boolean","ftp":"boolean","tftp":"boolean","webdav":"boolean"}`；静态补充：`enable`、`enable_domain`、`enable_ldap`、`ftp`、`share` | `SMBService/smb-tab.js`、`WebDAVServer/webdavserver.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Core.SyslogClient.PersonalActivity` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`get` (v1)、`loginhistory` (v1) | `http_conn`、`record_id`、`service_conn`、`db_path` | 静态调用未提取显式字段（待实机观察） | `modules/PersonalSettings/PersonalSettingsBundle.js` |
| `SYNO.Core.SyslogClient.Setting.Notify` | `v1` / `entry.cgi` (JSON) | `set` (v1) | `set` | 静态调用未提取显式字段（待实机观察） | `modules/LogCenter/synosyslog.js` |
| `SYNO.Core.SyslogClient.Status` | `v1` / `entry.cgi` (JSON) | `attr_enum` (v1)、`cnt_get` (v1)、`device_enum` (v1)、`eps_get` (v1)、`latestlog_get` (v1) | `attr`、`db_path`、`date_from`、`dev_1`、`dev_2`、`dev_3`、`scale`、`action`、`dir`、`limit`、`start`、`widget` | `items`、`total`、`logs`、`ltime`、`msg`、`prio`、`utcsec` | `modules/LogCenter/synosyslog.js`、`modules/SystemInfoApp/SystemInfoWidget.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-resource-monitor-extended"></a>
## 资源监控历史日志、事件规则与配置内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-resource-monitor-extended` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 资源监控 |
| 能力名称 | 资源监控性能历史记录、事件告警规则与监控设置接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `medium` |
| 证据等级 | `static` + 部分 `read-verified`（3 个 API；3 个已提取方法候选、2 个含参数候选、3 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，0 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.ResourceMonitor.EventRule` | `v1` / `entry.cgi` (JSON) | `delete` (v1)、`list` (v1)、`onoff` (v1)、`set` (v1) | `id_list`、`display`、`id`、`service_name`、`system` | `read-verified`（`list` v1）：`{"rules":"array","support_internal":"number","total":"number"}`；静态补充：`id`、`rules`、`asNaturalUCString`、`display`、`service_name`、`system` | `modules/ResourceMonitor/resource.js` |
| `SYNO.ResourceMonitor.Log` | `v1` / `entry.cgi` (JSON) | `clear` (v1)、`export` (v1)、`list` (v1) | `filter`、`limit`、`offset` | `read-verified`（`list` v1）：`{"logs":"array","total":"number"}`；静态补充：`code`、`event`、`level`、`logs`、`time` | `modules/ResourceMonitor/resource.js` |
| `SYNO.ResourceMonitor.Setting` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"enable_history":"boolean"}` | `modules/ResourceMonitor/resource.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：以读取、查询、通知、偏好或媒体播放为主，部分接口含偏好/规则写入；只读接口失败须局部降级，不阻断无关主流程，写操作须经明确核验后启用。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-share-crypto-and-misc"></a>
## DSM 共享文件夹加密、密钥管理与克隆扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-share-crypto-and-misc` |
| 项目组件标识 | `dsm-core` |
| 所属范围 | DSM 共享文件夹加密与管理 |
| 能力名称 | DSM 共享文件夹加密挂载、密钥管理器、自动解密与共享克隆扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（12 个 API；12 个已提取方法候选、11 个含参数候选、12 个含响应字段/骨架，其中 3 个完成脱敏只读响应骨架核验，0 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Core.Share` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`validate_set` (v1) | `offset`、`limit`、`additional` | `read-verified`（`list` v1）：`{"shares":[{"desc":"string","enable_recycle_bin":"bool","enc_auto_mount":"bool","encryption":"int","hidden":"bool","is_usb_share":"bool","name":"string","recycle_bin_admin_only":"bool","uuid":"string","vol_path":"string"}],"total":"int"}` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.Crypto` | `v1` / `entry.cgi` (JSON) | `decrypt` (v1)、`encrypt` (v1)、`validate_encrypt` (v1) | `name`、`password` | `warning_pause_service` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.Crypto.Key` | `v1` / `entry.cgi` (JSON) | `export` (v1)、`verify` (v1) | `name`、`password` | `is_custom`、`is_deny`、`is_readonly`、`is_writable` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.CryptoFile` | `v1` / `entry.cgi` (JSON) | `decrypt` (v1) | `decrypt_method`、`name`、`passphrase`、`passwd`、`password_file` | `decrypt_method`、`name`、`passphrase`、`passwd`、`password_file` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.KeyManager.AutoKey` | `v1` / `entry.cgi` (JSON) | `list` (v1)、`migrate` (v1) | `overwrite` | `read-verified`（`list` v1）：`{"keys":"array"}`；静态补充：`display`、`share_name`、`share_status`、`value` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.KeyManager.Key` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`add_by_file` (v1)、`explore` (v1)、`export` (v1)、`list` (v1)、`mount` (v1)、`set` (v1) | `passphrase`、`share_cypher`、`share_name`、`share_password`、`uuid_array`、`key_array` | `read-verified`（`list` v1）：`{"keys":"array"}`；静态补充：`display`、`size_total_mb`、`tooltip`、`value`、`vol_name`、`volume_quota_status` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.KeyManager.MachineKey` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`send_remote_webapi` (v1) | 静态调用未提取显式键名（待实机观察） | `machine_uuid`、`public_key` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.KeyManager.Store` | `v1–v2` / `entry.cgi` (JSON) | `change_location`、`change_passphrase`、`clone` (v1)、`explore` (v1)、`get` (v1)、`init` (v2)、`set` (v1)、`verify` (v1) | `eject_after_boot`、`new_location`、`new_passphrase`、`old_location`、`old_passphrase`、`dst_machine_uuid`、`dst_public_key`、`dst_share_name`、`passphrase`、`src_share_name`、`share_path`、`set` | `has_fail`、`items`、`stores`、`store_share`、`submitCreateSh` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.Migration` | `v1` / `entry.cgi` (JSON) | `check` (v1)、`start` (v1)、`status` (v1)、`stop` (v1) | `shares`、`migrate_method`、`polling`、`progress_bar`、`task_id` | `errors`、`admin`、`progress_bar`、`suggestion`、`task_id` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.Migration.Task` | `v1` / `entry.cgi` (JSON) | `list` (v1) | `polling` | `admin`、`shares` | `modules/AdminCenter/admin_center.js` |
| `SYNO.Core.Share.PermissionReport` | `v1` / `entry.cgi` (JSON) | `export` (v1)、`export_bg_status` (v1)、`export_status` (v1)、`export_stop` (v1)、`get_config` (v1) | `folders`、`save_path`、`bg_taskid`、`task_id` | `bg_taskid`、`filename`、`task_id`、`output`、`last_save_path` | `modules/AdminCenter/admin_center.js`、`modules/Share/Backgroundtask.js` |
| `SYNO.Core.Share.Snapshot` | `v1–v2` / `entry.cgi` (JSON) | `check_shareconf` (v1)、`create` (v1)、`delete` (v1)、`get` (v1)、`get_schedule` (v1)、`get_share_conf` (v1)、`get_worm_lock` (v1,v2)、`list` (v1,v2)、`set` (v1)、`set_schedule` (v1)、`set_share_conf` (v1) | `name`、`snapshot`、`snapshots`、`sharesnapinfo`、`filter`、`limit`、`offset`、`worm_lock`、`appOwner`、`enable_snapshot_schedule`、`schedule`、`task_id`、`enable_snapshot_browsing` | `need_update_quota`、`result`、`code`、`task_id`、`enable_snapshot_browsing`、`lock`、`schedule_snapshot`、`share`、`snapshots`、`time`、`worm_lock`、`worm_lock_day` 等 | `SnapshotReplication/disaster_recovery.js`、`modules/AdminCenter/admin_center.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
<a id="dsm-storage-manager-extended"></a>
## 存储管理器存储池、卷、缓存、清理与密钥库扩展内部 API

### 标识与范围

| 字段 | 值 |
| --- | --- |
| 端点或端点组标识 | `dsm-storage-manager-extended` |
| 项目组件标识 | `storage-manager` |
| 所属范围 | DSM 与存储管理器 |
| 能力名称 | 存储管理器存储池、卷管理、SSD 缓存、数据清理、SMART 计划、加密密钥库、KMIP 与热备盘扩展接口 |
| 分类 | `internal` |
| 操作性质 | `mixed` |
| 风险等级 | `critical` |
| 证据等级 | `static` + 部分 `read-verified`（20 个 API；17 个已提取方法候选、14 个含参数候选、13 个含响应字段/骨架，其中 6 个完成脱敏只读响应骨架核验，3 个未提取方法） |
| 覆盖环境 | 待归属观察（DSM `7.2.1-69057 Update 13`，见 [2026-12-25 全量只读能力与前端静态发现](../environments/INDEX.md#2026-12-25-full-api-static-discovery)） |

### 请求契约与静态提取明细

- **路径与编码**：运行时统一经 `SYNO.API.Info` 发现真实路径（本快照涉及 `/webapi/entry.cgi`）与 `requestFormat`（`JSON` 格式须对表单值逐字段做 JSON 编码）。
- **HTTP 方法与鉴权**：默认 `POST`（只读查询部分支持 `GET`），使用现有 DSM 会话 Cookie 与 `X-SYNO-TOKEN` 请求头；不记录或拼接会话凭据到 URL。
- **静态边界**：下表参数键与响应字段键提取自官方前端脚本静态调用上下文，不代表字段完整列表、必填性或运行时成功响应；标记为“未知（不猜测）”的项不得凭空构造请求。

| API 名称 | 注册版本 / 路径与格式 | 静态提取方法（及调用版本） | 请求参数候选键 | 响应字段候选键 | 静态来源 |
| --- | --- | --- | --- | --- | --- |
| `SYNO.Storage.CGI.BtrfsDedupe` | `v1` / `entry.cgi` (JSON) | `check_quota` (v1)、`dry_run` (v1)、`get_schedule_plan` (v1)、`get_space_reclaim_status` (v1)、`get_status` (v1)、`get_volume_info` (v1)、`manual_dedupe` (v1)、`request` (v1)、`rescan_quota_v2` (v1)、`set_reclaim_type` (v1)、`set_schedule_plan` (v1)、`set_volume_schedule_config` (v1)、`stop` (v1) | `vol_path`、`vol_paths`、`schedule_plan`、`reclaim_type`、`enable` | `progress`、`volumes` | `StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.Cache.Protection` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Storage.CGI.Check` | `v1` / `entry.cgi` (JSON) | `do_disk_scan` (v1)、`is_building` (v1)、`pause_data_scrubbing` (v1)、`reboot_after_rebuild` (v1)、`remove_ask_for_remap_scan` (v1)、`remove_ask_for_wcache_lost_data_scrubbing` (v1)、`request` (v1) | `pool_path` | `isBuilding` | `StorageManager/storage_panel.js`、`modules/DiskMessageHandler/DiskMessageApp.js` |
| `SYNO.Storage.CGI.DetectedPool` | `v1` / `entry.cgi` (JSON) | `assemble` (v1) | 静态调用未提取显式键名（待实机观察） | 静态调用未提取显式字段（待实机观察） | `StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Storage.CGI.DualEnclosure` | `v1` / `entry.cgi` (JSON) | 前端仅见名称引用，未提取静态 `method`（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.Enclosure` | `v1` / `entry.cgi` (JSON) | `exp_fw_fail_get` (v1)、`exp_fw_update` (v1)、`exp_fw_update_cancel_notify` (v1)、`exp_fw_update_list_get` (v1)、`exp_fw_update_status_get` (v1)、`is_exp_connected` (v1)、`load` (v1)、`sha_exp_fw_fail_get` (v1)、`sha_exp_fw_update` (v1)、`sha_exp_fw_update_cancel_notify` (v1)、`sha_exp_fw_update_list_get` (v1)、`sha_exp_fw_update_status_get` (v1)、`sha_is_exp_connected` (v1) | `cancelable`、`detected_pools`、`disks`、`env`、`missing_pools`、`overview_data`、`sharedCaches`、`ssdCaches`、`storagePools`、`volumes` | `enclosures`、`finished`、`has_enc_exp`、`lnode`、`progress`、`result`、`rnode`、`code`、`update_sec`、`all_rollback_error`、`is_firm_updating` | `StorageManager/storage_panel.js`、`modules/AdminCenter/admin_center.js`、`modules/DiskMessageHandler/SASExpFWFail.js` |
| `SYNO.Storage.CGI.EncryptionKeyVault` | `v1` / `entry.cgi` (JSON) | `disable` (v1)、`enable` (v1)、`get_info` (v1)、`get_volume_info` (v1)、`repair` (v1)、`reset` (v1)、`set_resync_speed` (v1)、`verify_passwd` (v1) | `loc_type`、`vault_passwd` | `read-verified`（`get_info` v1）：`{"has_encrypted_volume":"boolean","has_locked_volume":"boolean","is_connected":"boolean","is_enabled":"boolean","is_encvol_acting":"boolean","key_vault_action":"string","lo...` | `StorageManager/storage_panel.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Storage.CGI.EncryptionKeyVault.UnlockMode` | `v1` / `entry.cgi` (JSON) | 仅 `SYNO.API.Info` 注册表发现（未知方法不猜测） | 未知（不猜测） | 未知（不猜测） | `SYNO.API.Info` |
| `SYNO.Storage.CGI.Flashcache` | `v1` / `entry.cgi` (JSON) | `advisor_history_get` (v1)、`advisor_poll` (v1)、`advisor_start` (v1)、`advisor_stop` (v1)、`check_can_create` (v1)、`check_can_lock_space` (v1)、`check_pin_metadata_and_rec_size` (v1)、`check_system_raid` (v1)、`check_volume_abnormal_cant_create_cache` (v1)、`configure` (v1)、`create_feasibility_hard_check` (v1)、`enable` (v1)、`estimate_mem_size` (v1)、`estimate_raid_size` (v1) 等（共 21 项） | `interval`、`reference_path`、`volume_id`、`lock_pool`、`lock_shared_cache`、`space_ids`、`pin_metadata`、`set_cache_size_gb`、`cache_devices`、`volume_ids`、`maxDegradeFlush`、`metadataCache`、`mountSpaceId`、`skipSeqIO` 等 | `failure_reasons` | `StorageManager/background_task.js`、`StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Storage.CGI.HddMan` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`send_health_report` (v1)、`set` (v1) | 静态调用未提取显式键名（待实机观察） | `read-verified`（`get` v1）：`{"BadSctrThrEn":"boolean","RemainLifeThrEn":"boolean","RemainLifeThrVal":"number","SBMonthLeftThrEn":"boolean","SBMonthLeftThrVal":"number","WddaEn":"boolean","chkMailSetti...` | `StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.KMIP` | `v1` / `entry.cgi` (JSON) | `check_loop` (v1)、`erase_all_data` (v1)、`get` (v1)、`get_info` (v1)、`get_server_hostname` (v1)、`get_version_info` (v1)、`import_cert` (v1)、`import_server_ca` (v1)、`list` (v1)、`list_cert` (v1)、`remove_cert` (v1)、`renew_cert` (v1)、`set` (v1)、`set_cert` (v1) 等（共 16 项） | `ca_file`、`cert_desc`、`cert_file`、`cert_grant_status`、`client_conn_server_ip`、`kmip_conn_server_port_text`、`server_description`、`convert`、`defaultSortable`、`cert_id`、`param`、`client_enable`、`client_has_import_ca`、`kmip_conn_server_desc` 等 | `read-verified`（`get` v1）：`{"client_cert_info":"null","client_enable":"boolean","conn_success":"boolean","conn_time":"string","kmip_conn_server_desc":"string","kmip_conn_server_port":"string","kmip_d...`；静态补充：`result`、`kmip_server`、`server_cert_info`、`auth_version`、`kmip_version`、`ca_file` | `StorageManager/storage_panel.js`、`modules/AdminCenter/admin_center.js` |
| `SYNO.Storage.CGI.Pool` | `v1` / `entry.cgi` (JSON) | `assemble` (v1)、`cancel_data_scrubbing` (v1)、`check_fast_repair` (v1)、`create` (v1)、`data_scrubbing` (v1)、`enum_resource`、`estimate_size` (v1)、`get_setting` (v1)、`is_disk_detected_old_info` (v1)、`pause_data_scrubbing` (v1)、`reassemble` (v1)、`set_data_scrubbing_schedule_status` (v1)、`set_setting` (v1) | `force`、`schedule_status`、`space_id`、`pool_path`、`device_type`、`disk_id`、`estimate_for`、`space_uuid`、`delete_space`、`spaceID` | `size` | `StorageManager/background_task.js`、`StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Storage.CGI.Scrubbing` | `v1` / `entry.cgi` (JSON) | `get_state` (v1) | `space_id` | 静态调用未提取显式字段（待实机观察） | `StorageManager/background_task.js` |
| `SYNO.Storage.CGI.Smart.Scheduler` | `v1` / `entry.cgi` (JSON) | `change_state` (v1)、`delete` (v1)、`get` (v1)、`list` (v1)、`run` (v1)、`set` (v1) | `tasks`、`id` | `read-verified`（`list` v1）：`{"items":["object"],"total":"number"}`；静态补充：`enabled`、`id`、`task_name`、`timezone`、`zonedata`、`app` | `StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Storage.CGI.Spare` | `v1` / `entry.cgi` (JSON) | `add` (v1)、`delete` (v1)、`edit` (v1)、`list` (v1) | `force`、`spaces`、`spares` | `read-verified`（`list` v1）：`{"hotSpares":"array"}`；静态补充：`hotSpares` | `StorageManager/storage.js`、`StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.Spare.Conf` | `v1` / `entry.cgi` (JSON) | `get` (v1)、`set` (v1) | `auto_replacement`、`disable_repair` | `read-verified`（`get` v1）：`{"auto_replacement":"boolean"}` | `StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.TaipeiEnclosure` | `v1` / `entry.cgi` (JSON) | `load` (v1) | 静态调用未提取显式键名（待实机观察） | `enclosures` | `StorageManager/storage.js`、`StorageManager/storage_panel.js` |
| `SYNO.Storage.CGI.Volume` | `v1` / `entry.cgi` (JSON) | `cancel_defrag` (v1)、`change_recovery_key` (v1)、`conf_get` (v1)、`create` (v1)、`defrag` (v1)、`disable_space_usage` (v1)、`enable_space_usage` (v1)、`enum_resource` (v1)、`estimate_size` (v1)、`expand_pool_child` (v1)、`expand_unallocated` (v1)、`export_recovery_key` (v1)、`get_recovery_key` (v1)、`get_recovery_key_info` (v1) 等（共 24 项） | `space_id`、`vol_path`、`recovery_key`、`volume_path`、`device_type`、`disk_id`、`estimate_for`、`pool_path`、`space_path`、`force`、`enable`、`is_pool_child`、`num_id`、`schedule` 等 | `clearStatusBusy`、`getMsgBox`、`setStatusBusy`、`volumeIds`、`size`、`next_trigger_time` | `HybridShare/C2FS.js`、`StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |
| `SYNO.Storage.CGI.Volume.Installer` | `v1` / `entry.cgi` (JSON) | `install_sur` (v1)、`list` (v1)、`quick_create` (v1)、`quick_create_precheck` (v1) | `limit`、`location`、`offset`、`path` | 静态调用未提取显式字段（待实机观察） | `modules/WelcomeApp/WelcomeApp.js` |
| `SYNO.Storage.CGI.Volume.OfflineOp` | `v1` / `entry.cgi` (JSON) | `execute` (v1)、`pre_estimate` (v1)、`stop` (v1) | `op_type`、`space_id` | 静态调用未提取显式字段（待实机观察） | `StorageManager/storage_panel.js`、`StorageManager/storage_wizard.js` |

### 权限、副作用与降级

- **权限与能力探测**：调用前必须先通过 `SYNO.API.Info` 确认目标 API 名称与版本在当前 NAS 注册范围内，并结合当前账号角色与套件授权判定可用性；不得按 DSM 或套件精确版本号白名单禁用。
- **副作用与安全约束**：包含系统认证、证书、密钥库、存储池/卷、备份还原、快照/灾备或高权限目录等高危写操作候选；未经过授权测试环境 `behavior-verified` 前，所有写入口必须保持关闭或受显式确认、权限核查、重复提交保护与写后回读约束。
- **失败语义与降级**：目标 API 缺失、版本不支持、套件未运行或返回 `101`/`102`/`103`/`105`/`106` 等通用错误时，按[通用标准](../../reference/common.md)局部降级对应功能分区，不阻断无关页面；结果未知的写操作仅查询状态，不盲目重放。
