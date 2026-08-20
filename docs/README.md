# 文档索引

本目录集中维护项目文档，按职责分开，避免把当前现场状态写进稳定契约或代码地图。

| 文档 | 用途 | 是否易变 |
| --- | --- | --- |
| [`BLACKBOX.md`](./BLACKBOX.md) | Foundation P0-01～P0-08 的场景、安全、API、证据和验收契约 | 否，契约变化时更新 |
| [`TESTING.md`](./TESTING.md) | 测试分层、标准质量门、变更验证和现场验收规则 | 否，测试或质量门变化时更新 |
| [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) | 当前 PID、配置门禁、唯一 run、阻塞点和下一步 | 是，每次会话/现场变化时更新 |
| [`REPO_MAP.md`](./REPO_MAP.md) | 稳定的目录、模块、依赖、命令和调试路线 | 低频，结构变化时更新 |
| [`reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./reference/ORIGINAL_REQUIREMENTS_V0.1.md) | 原始需求背景和范围溯源 | 历史参考，不是执行授权 |

根目录的 [`AGENTS.md`](../AGENTS.md) 是操作和安全边界入口；根目录的 [`README.md`](../README.md) 是安装、启动和常用命令入口。
