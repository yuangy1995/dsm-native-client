# 参与开发

[English](CONTRIBUTING.en.md)

## 基本要求

- 仓库协作门禁与代码规范见 [AGENTS.md](AGENTS.md)，安全披露见 [SECURITY.md](SECURITY.md)。
- 每次提交聚焦单一明确目标；修改功能或协议时同步更新 API 文档、契约、[功能表](docs/progress/PLATFORM_MATRIX.md)与[已知限制](docs/progress/KNOWN_LIMITATIONS.md)。
- 严禁提交任何密码、OTP、SID、SynoToken、Cookie、DID、证书私钥、真实主机地址、真实路径或未脱敏响应。
- 代码注释使用简体中文，公共类型与方法命名遵循各平台语言习惯。

## Pull Request 说明

Pull Request 应包含变更内容、影响平台、验证命令与结果、安全影响及文档更新；涉及 API 变更时须注明接口类别（公开/内部）、验证过的 DSM build 与套件版本及降级行为。

## 社区兼容性报告

普通用户请使用 GitHub Issue 的“社区兼容性报告”模板，提交前阅读[社区兼容性指南](docs/compatibility/COMMUNITY_COMPATIBILITY_GUIDE_ZH.md)。熟悉 GitHub 的贡献者也可参照 [`example-report.json`](contracts/community-compatibility/examples/example-report.json) 提交结构化报告 PR，并确保通过 `python3 tools/community-compatibility/validate.py` 与 `generate.py --check`。
