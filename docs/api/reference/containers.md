# Container Manager（Docker）

分类：核心 6 个 `SYNO.Docker.*` API 及 2 个详情候选（`SYNO.Docker.Container.Log`、`SYNO.Docker.Container.Resource`）均为 Synology 内部接口，经真实 DSM 7.2.1 核验 `path = entry.cgi`、`requestFormat = JSON`。

主实现：[DsmServiceManagementRepository.swift](../../../apple/Packages/DsmNetwork/Sources/DsmServiceManagementRepository.swift)；领域模型：[ServiceManagement.swift](../../../apple/Packages/DsmCore/Sources/ServiceManagement.swift)、[ContainerImagePull.swift](../../../apple/Packages/DsmCore/Sources/ContainerImagePull.swift)、[ContainerNetworkCreation.swift](../../../apple/Packages/DsmCore/Sources/ContainerNetworkCreation.swift)。先遵循[通用标准](common.md)，合成请求样例见[容器请求快照](requests.md#container-manager)，历史字段证据见[容器端点组](../discovery/endpoints/container-manager-internal.md)。

## 1. Container Manager API 能力清单（DSM 7.2.1 实测核验）

| API 名称 | 实测版本 | macOS 固定版本 | 实测路径 / 参数格式 | 分类 / 证据等级 |
| --- | --- | --- | --- | --- |
| `SYNO.Docker.Container` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Image` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Network` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Project` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Log` | `1...1` | `1` | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Registry` | `1...2` | **必须固定 `1`**（v2 实测返回 103） | `entry.cgi` / `JSON` | 内部 / `read-verified`（读） / `static`（写） |
| `SYNO.Docker.Container.Log` | `1...1` | 详情候选（当前未入默认探测） | `entry.cgi` / `JSON` | 内部 / `static` |
| `SYNO.Docker.Container.Resource` | `1...1` | 详情候选（默认关闭） | `entry.cgi` / `JSON` | 内部 / `static` |

## 2. 只读接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值核心 JSON 结构与容错规则 |
| --- | --- | --- | --- |
| 容器列表 / 详情 | `Docker.Container` / `list`, `get` / `1` | `list`: `offset: 0`, `limit: -1`, `type: "all"`, 可选 `details: true`；`get`: `name: string` | `list`→`{ offset: int, limit: int, total: int, containers: [{ id: string, name: string, image: string, Image: string, ImageID: string, cmd: string, created: int, status: string, up_status: string, is_package: bool, is_ddsm: bool, enable_service_portal: bool, exporting: bool, finish_time: null\|string, up_time: null\|string, services: null\|array, State: { Running: bool, Paused: bool, Restarting: bool, ExitCode: int, Status: string, StartedAt: string, FinishedAt: string }, Labels: {...}, NetworkSettings: {...} }] }`（**注意 `id`/`name`/`status`/`created`/`image`/`is_package` 为小写键，仅 `Image`/`ImageID`/`State`/`Labels`/`NetworkSettings` 为大写开头**）；`get`→`{ details: { Config, HostConfig, Mounts, NetworkSettings, State, ... }, profile: { name, image, env_variables, port_bindings, volume_bindings, network, ... } }`；以稳定 `id` 绑定身份，状态不得从本地化文案反推 |
| 映像列表 | `Docker.Image` / `list` / `1` | `offset: 0`, `limit: -1`, `show_dsm: false`（布尔值，不可编码为字符串） | `{ offset: int, limit: int, total: int, images: [{ id: string, repository: string, tags: [string], digest: string, remote_digest: string, size: int64, virtual_size: int64, created: int, upgradable: bool, description: string }] }`；原始条目数与展开标签数不同 |
| 网络列表 | `Docker.Network` / `list` / `1` | 无 | `{ network: [{ id: string, name: string, driver: string, subnet: string, gateway: string, iprange: string, enable_ipv6: bool, containers: [string] }] }` — **注意列表键为单数 `network`** |
| 项目列表 | `Docker.Project` / `list` / `1` | 无 | 有项目时返回数组/对象集合；**无项目时实测返回空对象 `{}`（部分版本或异常分支可为 `data: null`）**，客户端须容错为空列表（仅只读展示，不代表已支持 Compose 编辑部署） |
| 仓库配置 / 搜索 | `Docker.Registry` / `get`, `search` / 固定 `1` | `get`: 无；`search`: `q: string`, `offset: 0`, `limit: 50`, `page_size: 50` | `get`→`{ offset: int, total: int, using: string, registries: [{ name, url, syno: bool, enable_registry_mirror: bool, enable_trust_SSC: bool, mirror_urls: array }] }`；`search`→`{ data: [{ name, description, star_count, is_official, is_automated, is_trusted, registry }], offset, limit, page_size, total }`；`data.data` 严格要求数组，畸形不冒充空结果 |
| 仓库标签查询 | `Docker.Registry` / `tags` / 固定 `1` | `repo: string` | **直接返回顶层 JSON 数组 `[{ tag: string }]`**；保留原值，不凭空猜测 `latest` |
| 拉取映像进度 | `Docker.Image` / `pull_status` / `1` | `task_id: string` | 返回下载/解压状态与进度；DSM `1202` 视为明确 Docker 拉取失败终态，详见[2026-10-03 观察记录](../discovery/environments/INDEX.md#2026-10-03-container-image-pull-observation) |
| 套件事件日志 / 单容器日志 | `Docker.Log` / `list` / `1`（另：`Docker.Container.Log` / `get` / `1`） | **`Docker.Log.list` 必填全套参数**：`action: "load", offset, limit, sort_by: "time", sort_dir: "DESC", loglevel: "", filter_content: "", datefrom: 0, dateto: 0`（漏传返回 `114`/`401`）；`Container.Log.get` 传 `name, from, to, level, keyword, sort_dir, offset, limit` | `Docker.Log.list`→`{ total, offset, limit, info_count, warn_count, error_count, logs: [{ event, level, log_type, time, user }] }`；`Container.Log.get`→`{ total, offset, limit, logs: [{ created, docid, stream, text }] }`；分区失败不阻断其他读取 |

## 3. 写操作接口规范

| 领域操作 | API / Method / Version | 请求参数 | 返回值与安全/回读约束 |
| --- | --- | --- | --- |
| 启动 / 停止 / 重启容器 | `Docker.Container` / `start`, `stop`, `restart` / `1` | `name: string`（先按稳定 `Id` 核对当前名称与状态） | 同容器操作互斥；重启须核对同一身份的启动时间变化，不把 HTTP 200 当作转态完成 |
| 删除容器 | `Docker.Container` / `delete` / `1` | `name: string`, `force: false`, `preserve_profile: false` | 与保留配置的“重置”语义不同；写后回读确认消失 |
| 拉取映像 | `Docker.Image` / `pull_start` / `1` | `repository: string`, `tag: string` | 返回 `task_id`（保留原字符串/数字类型）；随后轮询 `pull_status` 并在完成后回读 `Image.list`，无回执不按名称猜测重发 |
| 删除映像 / 标签 | `Docker.Image` / `delete` / `1` | `images: [{ repository: string, tags: [string] }]` 或裸标识对象 | 先检查含已停止容器在内的占用；删除单个标签不要求底层映像 ID 消失；未知只回查 |
| 创建网络 | `Docker.Network` / `create` / `1` | `name`, `enable_ipv6: bool`, `disable_masquerade: bool`；手动 IPv4 加 `subnet`, `iprange`, `gateway`；启用 IPv6 加对应三字段 | 先校验输入模型与重名，写后回读配置；结果未知禁止重复创建 |
| 删除网络 | `Docker.Network` / `remove` / `1` | `networks: [object]`（精确结构见[容器请求快照](requests.md#container-manager)） | 绑定目标网络及关联容器基线，不扩大到未选网络 |
