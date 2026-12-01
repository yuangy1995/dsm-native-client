# Contributing

[简体中文](CONTRIBUTING.md)

## Guidelines

- Repository rules and verification gates are defined in [AGENTS.md](AGENTS.md); security reporting is covered in [SECURITY.md](SECURITY.md).
- Keep each commit focused on a single objective, and update the relevant API docs, contracts, [Platform Matrix](docs/progress/PLATFORM_MATRIX.md), and [Known Limitations](docs/progress/KNOWN_LIMITATIONS.md) when behavior changes.
- Never commit passwords, OTP codes, SIDs, SynoTokens, cookies, DIDs, private keys, real host addresses, real file paths, or unredacted responses.
- Write code comments in Simplified Chinese and follow each platform language's naming conventions.

## Pull Requests

Describe the change, affected platforms, verification commands and results, security impact, and documentation updates. For API changes, specify whether the API is public or internal, the verified DSM build/package version, and the fallback behavior.

## Community Compatibility Reports

Please use the GitHub "Community compatibility report" issue form after reading the [Community Compatibility Guide](docs/compatibility/COMMUNITY_COMPATIBILITY_GUIDE_EN.md). Experienced contributors may submit a structured report PR based on [`example-report.json`](contracts/community-compatibility/examples/example-report.json) and verify it with `python3 tools/community-compatibility/validate.py` and `generate.py --check`.
