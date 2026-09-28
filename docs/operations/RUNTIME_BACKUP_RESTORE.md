# Runtime 备份、保留与恢复

## 1. 数据分类与安全默认

`runtime/blackbox-runs` 包含 run 证据、调度状态/台账和验收批次，全部视为企业内部受控数据，禁止提交 Git 或转移到公共/个人服务。当前生效的 fail-safe 默认是“不自动删除”；在企业记录政策、负责人和删除审批链补齐前，任何自动清理都未获授权。

下表是待企业记录负责人批准的建议下限，不是已获企业授权的删除计划。在批准完成前，实际策略仍是无限期保留且不自动删除。

| 数据 | 建议最低保留线（待批准） | 删除前保护条件 | 负责角色 |
| --- | --- | --- | --- |
| 已提交 run 与 `final.commit` | 365 天；企业/合同/调查要求更长者优先 | 不在活动 run、未复核批次、事故/缺陷/审计引用或 legal hold 中 | 项目所有者 + 企业记录/安全负责人（具体人员 TODO） |
| FAILED/BLOCKED/INCONCLUSIVE/ERROR run | 问题关闭后至少 365 天 | 根因、处置和替代证据已关联；不得删除来“改善”通过率 | 项目所有者 + 测试负责人 |
| 验收批次及人工引用 | 批次最终复核后至少 365 天 | 所有引用可追溯且无开放 Sev-0/Sev-1 | 项目所有者 + 测试负责人 |
| 调度 state/ledger | 最后一次相关计划停用后至少 365 天 | 防重复、授权和事故调查不再依赖 | 项目所有者 |
| 未提交/中断 run、临时恢复副本 | 30 天后才可评估 | 已确认无活动写入、已调查、已做批准备份且不被批次引用 | 项目所有者；删除仍需审批 |

当前仓库没有企业记录负责人姓名、批准备份根或删除工单队列，均为 TODO；不得用猜测值代替。删除必须是单独审批任务，本项目现有脚本不提供保留期自动删除。

归因、内部缺陷引用和环境档案属于受控验收元数据，沿用对应批次的保留与 legal hold。只保存受控分类、内部引用和脱敏别名/版本/授权状态/最后在线时间，不保存完整设备身份、Credential、Token 或响应正文。派生历史索引、缓存和进程锁不属于原始证据，可在确认无活动写入后重建或释放；其删除不得触及 `result.json`、`events.jsonl`、`final.commit`、调度 ledger 或验收 state。

## 2. 容量与 fail-safe

- 可用空间低于 20% 或 20 GiB（取先达到者）进入预警：停止非必要候选构建和备份副本扩张，通知负责人并制定批准归档。
- 可用空间低于 10% 或 10 GiB 进入严重：保持调度关闭，不开始新现场 run；先保护活动/未复核/事故相关数据，不自动清理。
- 可用空间低于 5% 或 5 GiB 进入临界：停止所有新写入尝试，保留现场并升级；不得通过删除证据临时恢复空间。

应用已通过本机 readiness/metrics 暴露磁盘余量和严重级别，但不会自动删除、归档或访问目标；企业通知渠道仍未批准并固定显示 `DISABLED`。启动/值守人员仍需按上述阈值处置，不得描述成系统已自动完成企业告警闭环。归档只能到企业批准、加密且访问受控的内部位置；普通 ZIP 或 SHA 不是加密或签名。

## 3. 备份

先确认当前监听进程归属、没有活动 run/调度写入，并取得停止或静止数据的授权。脚本不会停止服务，也不会读取目标服务。

```powershell
& .\scripts\New-CFDRuntimeBackup.ps1 `
  -DestinationRoot '<approved-encrypted-internal-root>' `
  -ApprovalReference '<non-secret-ticket-reference>' `
  -ConfirmSourceQuiesced `
  -ConfirmEncryptedApprovedDestination
```

备份目录包含只读复制的 `payload/` 和 `manifest.json`。清单记录相对路径、长度、UTC 修改时间和 SHA-256，只保存审批引用的短指纹。脚本拒绝仓库内目的地，并在清单和已有 `final.commit` 全部通过后才把 `.partial-*` 改成正式备份名；源 runtime 不被修改。

脚本无法技术上证明远端存储已经加密，确认开关是操作者对企业审批的声明。审批引用不能包含秘密。

## 4. 独立校验与恢复演练

```powershell
& .\scripts\Test-CFDRuntimeBackup.ps1 -BackupDirectory '<backup-directory>'

& .\scripts\Restore-CFDRuntimeBackup.ps1 `
  -BackupDirectory '<backup-directory>' `
  -DestinationRuntimeRoot '<empty-restore-parent>\runtime\blackbox-runs'
```

第二条命令默认 `DRY_RUN`，只校验 manifest、文件集合/长度/SHA、run 目录身份和已有 `final.commit` 的 result/events 绑定，不写恢复目标。中断 run 可以没有 `final.commit`，但存在 marker 的 run 必须完整自洽。

实际恢复必须使用全新目录，或显式隔离已有目录：

```powershell
& .\scripts\Restore-CFDRuntimeBackup.ps1 `
  -BackupDirectory '<backup-directory>' `
  -DestinationRuntimeRoot '<restore-parent>\runtime\blackbox-runs' `
  -Apply `
  -ConfirmDestinationQuiesced `
  -ApprovalReference '<non-secret-ticket-reference>' `
  -QuarantineExisting
```

脚本先复制到 staging 并校验，再把已有目录移动到 `.pre-restore-<UTC>`，不会覆盖或删除；恢复后再次校验。失败恢复被移动到 `.failed-restore-<UTC>`，旧目录尽力原位恢复。隔离目录的最终处置仍需单独审批。

## 5. 应用级恢复验收

文件校验通过后仍需在 43120 无未知监听、外部轨道关闭的状态下从正确工作目录启动对应版本，读取本机 `/api/status`、`/api/scenarios`、`/api/schedules`、`/api/acceptance-batches` 和历史列表，确认：受支持历史可读；未知/损坏证据隔离；没有补跑、自动重试或新 `run_id`；所有 `final.commit` 仍为 verified。

定期恢复演练建议至少每季度一次，并在每个正式版本前使用 runtime 副本执行。实际周期、批准存储、负责人和企业通知渠道仍需所有者确认；没有这些字段时不能宣称企业级灾备制度已完整验收。

SHA-256 只能证明当前读取的文件与清单/marker 自洽。拥有目录写权限的人可能同时改写数据和普通 SHA；需要不可否认审计时，必须另行采用企业批准的分离密钥签名或不可变归档。

## 6. 可变状态格式迁移

调度 `state.json` 和验收批次 `state.json` 的显式迁移是离线维护动作，不在服务启动时自动改写。默认命令只做 dry-run，不启动 Web 服务、不访问正式目标，也不迁移追加式 `ledger.jsonl` 或任何已最终提交 run：

```powershell
& .\scripts\Invoke-PersistenceMigration.ps1
```

只有 dry-run 全部可解释、runtime 已静止且已经按本文件完成外部批准备份后，才可应用：

```powershell
& .\scripts\Invoke-PersistenceMigration.ps1 `
  -Apply `
  -ConfirmRuntimeQuiesced `
  -ConfirmBackupCreated
```

迁移为每个 legacy state 保留同目录 `.schema-v0.backup`，再以同目录临时文件替换；重复执行为幂等。未知未来版本、坏 JSON 或已有备份与当前 legacy 文件不一致时 fail-closed。已提交证据永不原地迁移，旧无版本证据只由 Reader 兼容并在内存中规范化。
