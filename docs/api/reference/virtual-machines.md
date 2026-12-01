# Virtual Machine Manager（VMM）

分类：7 个 `SYNO.Virtualization.API.*` 为官方公开 API（固定 v1，优先使用）；10 个 `SYNO.Virtualization.*` 为内部 API（读取多为 v2，写入多为 v1）。公开与内部端点契约独立，**禁止去掉名称中的 `API` 后复用参数或解码器**。全部 17 个 API 均经真实 DSM 7.2.1 核验 `path = entry.cgi`、`requestFormat = JSON`。

主实现：[DsmServiceManagementRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmServiceManagementRepository.swift)、[DsmVirtualMachineConsoleTransport.swift](../../../apple/Packages/DsmNetwork/Sources/DsmVirtualMachineConsoleTransport.swift)；领域模型：[ServiceManagement.swift](../../../apple/Packages/DsmCore/Sources/ServiceManagement.swift)。先遵循[通用标准](common.md)，完整内部字段与枚举见[VMM 内部定义](../discovery/endpoints/vmm-internal.md)，请求样例见[VMM 请求快照](requests.md#vmm)。

## 1. 全量 17 个 VMM API 能力清单（DSM 7.2.1 实测核验）

| API 名称 | 实测版本 | macOS 使用版本 | 分类 / 证据等级 |
| --- | --- | --- | --- |
| `SYNO.Virtualization.API.Guest` | `1...1` | `1`（公开优先） | 公开 / `read-verified` |
| `SYNO.Virtualization.API.Guest.Action` | `1...1` | `1`（公开优先） | 公开 / `official-doc` |
| `SYNO.Virtualization.API.Guest.Image` | `1...1` | `1`（公开优先） | 公开 / `read-verified` |
| `SYNO.Virtualization.API.Host` | `1...1` | `1`（公开优先） | 公开 / `read-verified` |
| `SYNO.Virtualization.API.Storage` | `1...1` | `1`（公开优先） | 公开 / `read-verified` |
| `SYNO.Virtualization.API.Network` | `1...1` | `1`（公开优先） | 公开 / `read-verified` |
| `SYNO.Virtualization.API.Task.Info` | `1...1` | `1` | 公开 / `read-verified` |
| `SYNO.Virtualization.Cluster` | `1...2` | `get: 1`, `get_total_progress: 1` | 内部 / `read-verified` |
| `SYNO.Virtualization.Guest` | `1...2` | `list/get: 2`, **`get_setting: 固定 1`**（v2 返回 `103`）, `create/set/delete: 1` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Virtualization.Guest.Action` | `1...1` | `1` | 内部 / `static` |
| `SYNO.Virtualization.Guest.Image` | `1...2` | `list: 2`, `delete: 1` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Virtualization.GuestProtect.Plan` | `1...2` | `list: 2` | 内部 / `read-verified` |
| `SYNO.Virtualization.Host` | `1...2` | `2` | 内部 / `read-verified` |
| `SYNO.Virtualization.Network` | `1...2` | `list/get: 2`, 写入 `1` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Virtualization.Repo` | `1...2` | `list: 2` | 内部 / `read-verified` |
| `SYNO.Virtualization.Setting.General` | `1...1` | `get: 1` | 内部 / `read-verified` |
| `SYNO.Virtualization.Log` | `1...1` | `1` | 内部 / `read-verified` |

## 2. 只读接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值核心 JSON 结构与单位规则 |
| --- | --- | --- | --- |
| 虚拟机清单（公开） | `Virtualization.API.Guest` / `list`, `get` / `1` | `list`: `additional: true`；`get`: `guest_id` | `list`→`{ guests: [...] }`；`get`→`{ autorun, description, guest_id, guest_name, status, storage_id, storage_name, vcpu_num, vdisks: [{ controller, unmap, vdisk_id, vdisk_size }], vnics: [{ mac, model, network_id, network_name, vnic_id }], vram_size }` |
| 主机 / 存储 / 网络 / 映像（公开） | `API.Host/Storage/Network/Guest.Image` / `list` / `1` | 无 | `Host`: `{ hosts: [{ host_id, host_name, status, total_cpu_core, free_cpu_core, total_ram_size, free_ram_size }] }`；`Storage`: `{ storages: [{ storage_id, storage_name, host_id, host_name, size, used, status, volume_path }] }`；`Network`: `{ networks: [{ network_id, network_name }] }`；`Image`: `{ images: [{ image_id, image_name, type, storages: [...] }] }` |
| 保护计划（内部） | `Virtualization.GuestProtect.Plan` / `list` / `2` | 无 | `{ protect_ids: [string] }`（空数组 `[]` 为合法空清单，非空编号须按对应计划定义解析） |
| 集群与全局设置（内部） | `Virtualization.Cluster` / `get` v1、`Setting.General` / `get` v1 | 无 | `Cluster`: `{ cluster_status, guest_summ, host_summ, repo_summ, license_summ, reasons }`；`Setting`: `{ auto_map_vdsm_license, auto_sel_host, host_shutdown_behavior, kb_layout, ... }` |
| 虚拟机与主机/网络/存储/映像详情（内部） | `Guest` (`list/get` v2, **`get_setting` 固定 v1**)、`Host.list` v2、`Network.list/get` v2、`Repo.list` v2、`Guest.Image.list` v2 | `guest_id` / `network_id` | **`get_setting` 必须用 v1（v2 返回 `103`）**，返回 `{ autorun, boot_from, cpu_passthru, cpu_pin_num, cpu_weight, desc, hyperv_enlighten, is_general_vm, is_ha_enabled, iso_images, kb_layout, name, networks_on_host, repo_id, usb_version, usbs, use_ovmf, vcpu_num, vdisks, video_card, vnics, vram_size }`；`Guest.list`→`{ canHA, canMove, guests: [...] }`；`Host.list`→`{ hosts: [...] }`；`Network.list`→`{ is_freeze, networks: [...] }`；`Repo.list`→`{ is_freeze, repos: [...] }`；`Guest.Image.list`→`{ images: [...] }`；**关键单位差异：内部接口读取内存单位为 KiB，写入单位为 MiB** |
| 异步任务与日志查询 | 公开 `API.Task.Info` / `list`, `get` v1；内部 `Cluster.get_total_progress` v1、`Virtualization.Log` / `list` v1 | `API.Task.Info.list` 无参；**`Log.list` 必填全套参数** `action: "load", offset, limit, sort_by: "time", sort_dir: "DESC", loglevel: "", filter_content: "", datefrom: 0, dateto: 0` | `API.Task.Info.list`→`{ task_ids: [] }`；`Log.list`→`{ total: int, logs: [{ event, level, time, user }] }`；公开与内部任务结构独立，禁止复用解码 |

## 3. 写操作接口规范与控制台边界

| 领域操作 | API / Method / Version | 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 电源控制 | 公开 `API.Guest.Action` v1（`poweron/shutdown/poweroff/reboot`）；内部 `Guest.Action` v1 (`pwr_ctl`) | `guest_id: string`（内部带控制动作枚举） | 逐项绑定原 `guest_id`；重启请求被接受不等于重启完成，需回读状态 |
| 创建虚拟机 | 公开 `API.Guest.create` v1；内部 `Guest.create` v1 | 公开传标准 CPU/内存/存储/网络/磁盘参数；内部另含系统预设、固件、ISO（内存按 MiB） | 返回 `task_id`；轮询任务获取最终 `guest_id` 并按编号回读配置，无回执绝不认领同名 VM；创建与可选开机分步记录 |
| 编辑虚拟机 | `Virtualization.Guest` / `set` / `1` | 绑定原基线差量，含 `autorun` / CPU 权重 / 内存（MiB）等 | 单次提交，禁止在公开/内部接口之间自动重试切换 |
| 删除虚拟机 / 映像 | `Virtualization.Guest` / `delete` v1、`Guest.Image` / `delete` v1 | 目标 `guest_id` / `image_id` | 先检查保护冻结状态与占用；核对回执与完整列表消失 |
| 导入 NAS 文件为映像 | `Virtualization.API.Guest.Image` / `create` / `1` | 原文件 URI、目标存储、映像类型 | 绑定 `task_id` 与新 `image_id` 回读，不以同名映像认领导入 |
| 管理虚拟网络 | `Virtualization.Network` / `create`, `set`, `delete` / `1` | 改名保留拓扑；external 网卡增删、private 主机与 VLAN 按差量提交 | 删除不影响未选网络 |
| 清理任务记录 | `Virtualization.API.Task.Info` / `clear` / `1` | 所选终态 `task_id` | 清理前重读；未完成创建/导入依赖的任务禁止清除 |
| VNC 控制台 | `DsmVirtualMachineConsoleTransport`（同源 WebSocket/代理会话） | 绑定目标 `guest_id`、窗口来源与证书策略 | 凭据仅走受保护 Header，不进入 URL；宿主约束见[平台集成](../../development/PLATFORM_INTEGRATION.md) |
