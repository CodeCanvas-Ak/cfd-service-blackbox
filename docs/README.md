# 文档索引

本目录集中维护项目文档，按职责分开，避免把当前现场状态写进稳定契约或代码地图。

| 文档 | 用途 | 是否易变 |
| --- | --- | --- |
| [`BLACKBOX.md`](./BLACKBOX.md) | Foundation P0-01～P0-08 与只读 P1-01～P1-05 的场景、安全、API、证据和验收契约 | 否，契约变化时更新 |
| [`TESTING.md`](./TESTING.md) | 测试分层、标准质量门、变更验证和现场验收规则 | 否，测试或质量门变化时更新 |
| 根目录 [`CONTRIBUTING.md`](../CONTRIBUTING.md) | 分支、提交、质量门、文档同步和 PR 检查清单 | 否，协作流程变化时更新 |
| [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) | 当前 PID、配置门禁、唯一 run、阻塞点和下一步 | 是，每次会话/现场变化时更新 |
| [`REPO_MAP.md`](./REPO_MAP.md) | 稳定的目录、模块、依赖、命令和调试路线 | 低频，结构变化时更新 |
| [`reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./reference/ORIGINAL_REQUIREMENTS_V0.1.md) | 原始需求背景和范围溯源 | 历史参考，不是执行授权 |

根目录的 [`AGENTS.md`](../AGENTS.md) 是操作和安全边界入口；根目录的 [`README.md`](../README.md) 是安装、启动和常用命令入口。
根目录的 [`CONTRIBUTING.md`](../CONTRIBUTING.md) 约束分支、提交、质量门和 PR；[`.github/PULL_REQUEST_TEMPLATE.md`](../.github/PULL_REQUEST_TEMPLATE.md) 是默认 PR 模板。
`.github/dependabot.yml` 只监控测试项目的 NuGet 依赖；[`adr/`](./adr/) 保存已接受的重要架构决策。
