# 文档索引

本目录按事实类型维护文档，避免把正式接口、Runner 实现、某次运行和当前机器状态混为一谈。

| 文档 | 用途 | 维护方式 |
| --- | --- | --- |
| [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) | 当前迁移期正式服务器接口、限制、双主线测试和切流标准的权威输入 | 临时有效；测试完成后归档，不直接记录某次运行 |
| [`BLACKBOX.md`](./BLACKBOX.md) | 从正式方案派生出的本项目固定自动化场景、安全门禁和证据契约 | 源码契约变化时同步 |
| [`TESTING.md`](./TESTING.md) | 离线质量门、分轨现场验收、停止规则和完整切流判定 | 测试流程变化时同步 |
| [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) | 当前监听、Git、迁移状态、阻塞和下一步 | 易变；每次会话更新 |
| [`REPO_MAP.md`](./REPO_MAP.md) | 实际目录、模块、依赖、命令和调试路线 | 结构或入口变化时更新 |
| 根目录 [`CONTRIBUTING.md`](../CONTRIBUTING.md) | 分支、提交、质量门、文档同步和 PR 检查 | 协作流程变化时更新 |
| [`reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./reference/ORIGINAL_REQUIREMENTS_V0.1.md) | 旧目标与 Stable 1.x 需求来源 | 历史参考；不再是当前接口依据 |

根目录 [`AGENTS.md`](../AGENTS.md) 是操作和安全边界入口；根目录 [`README.md`](../README.md) 是安装、启动和常用命令入口。`.github/PULL_REQUEST_TEMPLATE.md`、`.github/dependabot.yml` 和 [`adr/`](./adr/) 分别保存 PR、依赖治理和已接受的架构决策。

正式方案描述“应该测试什么”；源码和测试描述“Runner 已实现什么”；唯一 `run_id` 证据描述“某次现场发生了什么”。三者不得互相替代。
