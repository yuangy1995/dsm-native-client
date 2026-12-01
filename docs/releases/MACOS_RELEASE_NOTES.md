## macOS 1.0.19

- 重构照片模块的视频播放界面：沉浸式纯黑画布与自动隐藏悬浮播控栏，支持点击画布播放暂停、进度条悬停时间预览、倍速、音量、循环播放、画面适应/填充切换与全套快捷键，保留全部照片管理与详情功能。
- 简化照片网格的媒体类型标识：普通静态照片不再叠加角标，实况照片与视频等仅保留简洁图标及纯数字时长，不再显示多余文字。
- 文件模块完整支持 HEIC/HEIF/HIF 图片的网格缩略图与大图预览，当 NAS 未生成缩略图时自动在本地安全解码展示。
- 扩展 DSM 在线更新流程，支持具备前置检查能力的跨版本 DSM 更新，在安装前清晰展示阻断原因、注意事项与服务条款确认，再执行安装与重启后版本核验。
- 修复下载管理任务列表缺少进度与传输信息、以及无容器项目时项目区域误报加载失败的问题。

## English — macOS 1.0.19

- Redesigned the Photos video player with an immersive canvas, auto-hiding floating controls, hover time preview on the scrubber, playback speed, volume, loop, fit/fill toggle, and full keyboard shortcuts while keeping all photo management and detail actions.
- Simplified Photos grid badges: regular photos no longer display a badge, and Live Photos, videos, and other special media show compact icons and numeric duration without redundant text labels.
- Added full HEIC/HEIF/HIF thumbnail and preview support in Files, automatically decoding locally when the NAS does not provide a thumbnail.
- Extended DSM online updates to support major version upgrades with pre-update compatibility checks, showing clear blocking reasons, notices, and Terms of Service confirmation before installation and post-restart verification.
- Fixed missing task progress and transfer details in Download Station lists and false load errors when no Container Manager projects exist.
