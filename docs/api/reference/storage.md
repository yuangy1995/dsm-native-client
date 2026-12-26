# 存储、硬盘检测与客户端挂载

分类：存储总览、SMART 检测与外接存储接口均为 Synology 内部 API（经真实 DSM 7.2.1 核验 `path = entry.cgi`、`requestFormat = JSON`）。先遵循[通用标准](common.md)。

主实现：[DsmNasAdministrationRepository+Storage.swift](../../../apple/Packages/DsmNetwork/Sources/DsmNasAdministrationRepository+Storage.swift)、[DsmNasAdministrationRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmNasAdministrationRepository.swift)、[DsmNasAdministrationRepository+HardwareEditing.swift](../../../apple/Packages/DsmNetwork/Sources/DsmNasAdministrationRepository+HardwareEditing.swift)；领域模型：[NasAdministration.swift](../../../apple/Packages/DsmCore/Sources/NasAdministration.swift)。

## 1. 存储与外接设备 API 能力清单（DSM 7.2.1 实测核验）

| API 名称 | 实测版本 | macOS 固定版本 | 实测路径 / 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- |
| `SYNO.Storage.CGI.Storage` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Storage.CGI.Smart` | `1...1` | `1`（仅能力探测，Smart 检测主流程走 `Core.Storage.Disk`） | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Core.Storage.Disk` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Core.Storage.Volume` | `1...1` | `1`（仅能力探测；`list` v1 须传 `offset`/`limit`/`location:"internal"`，无参返回 `101`） | `entry.cgi` / `JSON` | 内部 / `read-verified`（有参 `list`） |
| `SYNO.Core.ExternalDevice.Storage.USB` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified` |
| `SYNO.Core.ExternalDevice.Storage.eSATA` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified` |

## 2. 只读接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值核心 JSON 结构与容错规则 |
| --- | --- | --- | --- |
| 存储总览（卷/存储池/硬盘） | `Storage.CGI.Storage` / `load_info` / `1` | 无业务参数 | `{ storagePools: [{ ..., data_scrubbing: object, next_schedule_time: int, maximal_disk_size: string(digits), minimal_disk_size: string(digits), minimal_spare_size: string(digits), ... }], volumes: [{ ..., max_fs_size: string, ... }], disks: [{ id, device, name, model, vendor, size_total, temp, status, smart_status, ihm_testing: bool, ... }], detected_pools: [], missing_pools: [], env: { bay_number: string(digits), ... }, overview_data: {...}, ports: [...] }`（**注意 `storagePools[].data_scrubbing` 为对象而非布尔，`next_schedule_time == 0` 表示未排程而非 1970 年**）；磁盘 `id` 与 `device` 必须非空且唯一；同族 `Core.Storage.Disk` / `list` v1 亦已实测返回 `{ disks: [...] }` |
| SMART 当前状态 | `Core.Storage.Disk` / `get_smart_test_log` / `1` | `device: string`（必须取自当前存储列表的原始 `device`，不可用 UI 磁盘 `id` 替代） | `{ latest_test_time: int, testInfo: [{ device, quickTime, extendTime, remain, latest_test_result, latest_test_type, ihm_testing: bool, perf_testing: bool }] }` |
| SMART 检测历史 | `Core.Storage.Disk` / `disk_test_log_get` / `1` | `device: string`, `offset: int`, `limit: int`, `sort_by`, `sort_direction`, `type` | `{ total: int, testLog: [{ type, test_type, result, test_code, time }] }`，保留检测类型与实际结果 |
| 外接 USB 存储列表 | `Core.ExternalDevice.Storage.USB` / `list` / `1` | 无（或标准附加参数） | `{ devices: [...] }`（DSM 7.2.1-69057 Update 13 空列表 `[]` 已实测 `read-verified`，非空元素字段待验证）；只读展示，当前不开放弹出写操作；见[外接存储记录](../discovery/endpoints/dsm-hardware-and-power.md#dsm-external-storage) |
| 外接 eSATA 存储列表 | `Core.ExternalDevice.Storage.eSATA` / `list` / `1` | 无（或标准附加参数） | `{ devices: [...] }`（DSM 7.2.1-69057 Update 13 空列表 `[]` 已实测 `read-verified`，非空元素字段待验证），与 USB 独立保留可用性 |

## 3. 写操作接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 启动 / 停止 SMART 检测 | `Core.Storage.Disk` / `do_smart_test` / `1` | `device: string`, `type: "quick"\|"extend"\|"stop"` | 写前核对磁盘身份、支持检测能力与当前未占用状态；权限/读取错误/换盘/不支持均不得解释为“空闲可启动”；单次发送，未知时只读查询 `get_smart_test_log`，禁止重复启动。详见[硬盘检测记录](../discovery/endpoints/dsm-hardware-and-power.md#dsm-smart-test)与[存储参数快照](requests.md#storage) |

## 4. 客户端编排能力与边界（非独立 NAS API）

### 4.1 文件空间分析

空间分析复用公开 File Station 的 `List` / `Search` / `MD5`，并非固化的 Storage Analyzer API：
- 仅统计当前账号可见范围，排除回收站、远程挂载及系统目录；先按大小筛选重复候选再校验内容。
- 逻辑文件大小不等于文件系统实际占用或可释放空间。Storage Analyzer 套件报告/配置尚无固化契约，禁止猜测方法。

### 4.2 Finder / Explorer 本地磁盘挂载

macOS File Provider 与 Windows Cloud Files 复用[文件 API](files.md)，不存在专用的“本地磁盘挂载”NAS Web API：
- **NAS `FileStation.Mount`**：把另一台服务器/ISO 挂载进 NAS 内部目录。
- **客户端系统挂载**：在 Finder / Explorer 中按需展示并写回当前 NAS 文件，系统注册、工作集缓存与写回恢复日志由客户端实现。
- 领域模型与验收边界见：[DesktopCloudDrive.swift](../../../apple/Packages/DsmCore/Sources/DesktopCloudDrive.swift)、[DesktopDriveWriteback.swift](../../../apple/Packages/DsmCore/Sources/DesktopDriveWriteback.swift)、[平台集成](../../development/PLATFORM_INTEGRATION.md)、[发布验收](../../compatibility/DESKTOP_CLOUD_DRIVE_RELEASE_ACCEPTANCE_ZH.md)。
