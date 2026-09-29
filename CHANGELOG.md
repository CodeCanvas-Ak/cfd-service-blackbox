# Changelog

本项目按 [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) 记录面向维护者的变化，版本号遵循 [Semantic Versioning](https://semver.org/spec/v2.0.0.html)。正式版本以仓库根目录 [`VERSION`](./VERSION)、匹配的 `v<version>` Git tag 和内部发布清单三者共同识别；构建或发布完成不代表正式服务器现场 PASS。

## [Unreleased]

### Added

- `schema_version=1` 持久化契约、legacy 只读兼容、未来版本隔离和受控离线迁移入口。
- 进程异常退出后的 `INTERRUPTED` 收敛，以及 result/event/final marker 的写穿、flush 和 marker-last 耐久协议。
- 单一 SemVer 来源、受控内部离线发布包和 SHA-256 制品清单。
- runtime 备份、完整性校验、恢复 dry-run/应用工具及保留策略。
- `SECURITY.md`、威胁模型和安全事件响应 Runbook。
- 独立的内网只读状态门户、fail-closed IIS/ARR 示例、独立 Release 包和跨机只读部署验收工具。

### Changed

- 前端不再维护独立的 `0.0.0` 产品版本；前后端随同一 Runner 发布包使用 `VERSION`。
- 贡献指南的标准前端质量门包含 Playwright E2E。
- handoff 只保留当前统一质量门快照，不再并列陈旧测试计数。

### Removed

- 按项目所有者的退役决定，删除后台人工验收记录子系统、`/api/acceptance-batches*` 契约和配套 PowerShell 记录脚本。这是破坏性 API 退役，不影响自动 `acceptance-suite.v2` / `full-check-suite.v1`；旧 `runtime/acceptance-batches` 与 `runtime/manual-evidence` 不自动删除，只随完整 runtime 备份保留并可由旧版本回滚读取。

## [0.1.0] - Unreleased baseline

`0.1.0` 是建立正式发布流程时选定的首个版本基线，目前没有对应正式 tag 或批准的发布记录。只有完成 [`docs/operations/RELEASE.md`](./docs/operations/RELEASE.md) 中的发布门禁后，才能把本节日期改为实际发布日期并作为正式版本发布。

[Unreleased]: https://github.com/CodeCanvas-Ak/cfd-service-blackbox/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/CodeCanvas-Ak/cfd-service-blackbox/releases/tag/v0.1.0
