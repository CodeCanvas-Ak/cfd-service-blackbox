# 版本兼容矩阵

## 当前基线

| Runner | 前端 | .NET/OS | Revit / Executor 契约 | runtime | 支持状态 |
| --- | --- | --- | --- | --- | --- |
| `0.1.x`（首个发布基线，尚无正式 tag） | 与 Runner 同包同版本 | .NET 8，Windows x64；SDK 构建固定 `8.0.423` | Revit 2019 / Executor 2.0.11 | 新 run / 验收批次使用 `schema_version=2`；v1 与旧无版本格式只读兼容 | 发布流程已建立；正式版本和干净机演练仍需所有者执行 |
| 未打 tag 的任意 commit | 与候选 Runner 同包 | 仅开发/候选验证 | 不形成现场契约结论 | 只对 runtime 副本验证 | 不支持作为正式部署 |
| 未来更高的未知 runtime 格式 | 不适用 | 不适用 | 不适用 | 未知 `schema_version` | 必须 fail-closed，不猜测解析、不降级写回 |

前端不维护独立版本号；发布 manifest 中 `backend_version` 与 `frontend_version` 必须等于 `VERSION`，`runner_version` 再绑定 Git commit。Revit/Executor 是被测契约版本，不是 Runner SemVer，也不能用 Runner 升级替代现场兼容验收。

调度/验收的可变 `state.json` 支持对旧无版本格式显式 dry-run、备份后迁移和幂等重入；追加式调度 ledger 与最终 run 证据不做原地批量迁移，由 reader 只读兼容并让后续新写入使用 v1。显式未知版本拒绝加载且保留原文件。迁移没有 HTTP 或启动时自动入口；源码 checkout 使用 `scripts/Invoke-PersistenceMigration.ps1`，发布包使用 `tools/Invoke-PackagedPersistenceMigration.ps1`，两者默认 dry-run，实际迁移都要求 runtime 静止和已备份确认。

## 升级兼容规则

- patch：不得破坏已登记场景、证据读取或默认门禁；仍需 runtime 副本回归和本机默认阻断态冒烟。
- minor：可增加向后兼容能力；新增持久化字段必须可选或经过版本化迁移，旧证据不能被改写成假 PASS。
- major：允许明确破坏性变化，但必须提供支持窗口、迁移/回滚路径和独立批准；未知未来格式仍 fail-closed。
- 任意版本跨越都先备份、后 dry-run，再在并列目录升级；不原地覆盖二进制或 runtime。

## 发布前兼容检查

每个正式版本至少保留以下受控样本的副本：当前正常终态 run、失败/阻断/未知终态 run、没有 `final.commit` 的中断 run、调度 state/ledger、验收批次 state、一个受支持旧格式，以及一个未知高版本负例。验证最新版读取受支持样本、隔离损坏/未知样本、恢复后重新校验 `final.commit`，且不会访问正式目标。

当前仓库尚无正式 tag，因此不能声称 `0.1.0` 已在干净 Windows 或旧 runtime 副本上完成正式发布验收。完成结果应记录在内部发布记录和 `CHANGELOG.md`，易变的最近一次验证只写 `NEXT_SESSION_HANDOFF.md`。
