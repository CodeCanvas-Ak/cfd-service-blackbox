# 正式服务器黑盒自动化契约

本文档把 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) 中适合本机固定 HTTP Runner 的部分转成可执行契约。正式方案决定当前接口、版本和限制；当前源码和测试决定 Runner 实际已经实现的能力。人工安装、Revit UI、WebSocket 协议和业务正确性 Oracle 仍是独立验收轨道，不能由本项目的单个 PASS 替代。

已删除的旧需求文档、Foundation v1/v2、Executor/Command v2、SSE v1、suite v1 及其历史 `run_id` 只描述旧目标或旧版本契约，不再是当前正式接口依据，也不允许重新执行。

## 当前目标

| 项目 | 当前契约 |
| --- | --- |
| 正式审计入口 | `http://XZA000766616.lhwork.net/`，默认 HTTP 80 |
| 产品短主机入口 | `http://XZA000766616/`，只由代码登记的固定 authority 使用 |
| 服务拓扑 | XZA 内网入口/NAT → 建设与测试阶段的 Ubuntu 正式服务器 |
| 客户端 | Autodesk Revit 2019、Executor 2.0.6 |
| 测试模型 | 非生产项目或项目副本 |
| canonical Setup | `/downloads/revit/2.0.6/CopilotForDesign-Setup.exe` |
| canonical Update | `/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip` |
| 兼容 Setup | `/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe` |

`production-next` 只是隐藏兼容路径，不是服务器名称或正式主下载入口。旧 `:18000` 和 `10.30.1.106:8000` 只允许出现在历史来源或历史证据说明中。

## 正式方案 P0 前三阶段的实现状态

正式方案第 8～10 节的前三阶段已经按“可自动化契约”和“必须现场复核”拆开：

| 阶段 | 方案编号 | 本仓库状态 | 结论边界 |
| --- | --- | --- | --- |
| 第一阶段：无副作用 P0 | P0-01～P0-05 | `service.blackbox.foundation.v3` 已实现 | 仅在配置批准目标后执行固定 HTTP 只读请求；本机测试和 `PASSED` 只代表 Runner 场景，不代表正式服务器 PASS |
| 第二阶段：下载与发布契约 | P0-06～P0-09 | `service.blackbox.release-contract.v1` 已实现 | 需要未跟踪的批准 release metadata；缺失时 fail-closed 且目标请求数为零。自动轨道核验最终制品字节与 metadata；安装结果和外部部署行为仍由 `release_deployment` 人工轨道复核，两个提交号只保留为提供方声明的 provenance |
| 第三阶段：2.0.6 干净安装 | 安装、首次启动、enrollment | `scripts/Test-CleanInstallFixture.ps1` 仅验证脱敏离线清单；HTTP Runner 不执行真实安装 | 必须在 Revit 2019 + WebView2 隔离设备上人工/安装器轨道验证；离线 fixture、下载成功或健康检查均不能替代现场证据 |

因此，前三阶段中的前两阶段已完成本机实现，但尚未形成正式服务器现场结论；第三阶段仍是外部设备验收，不应伪装为已完成的自动化阶段。该拆分与正式方案的授权、证据和切流门禁保持一致。

2026-08-28 所有者将本轮发布与现场验收范围明确固定为 Revit 2019。通用落地页中的更宽版本营销文案不再阻断页面可达性检查，也不能作为 Revit 2020–2024 已获得发布支持或现场验收 PASS 的证据；实际版本仍由 release metadata、安装轨道和 Executor 状态分别验证。

## 后续阶段的离线实现状态

正式方案第 11～15.3 节中，能够在不接触真实服务器、安装器或 Revit 的部分已补为隔离 fixture：`scripts/Test-UpdateRollbackFixture.ps1` 在 `%TEMP%` 下合成 2.0.6→2.0.7 的 metadata、pending、partial、SHA/size、staging/apply 和 transient 清理，并注入 staged-tree、root commit、Updater commit、manifest repair、post-verify 五个失败点及摘要篡改、缺失/额外 payload、路径穿越、绝对路径、User 数据路径、重复 entry、symbolic-link/junction entry、Revit 运行中十个安全变异。所有失败都要求旧 Revit 树、Updater、manifest 和用户数据保持不变，输出固定为 `field_acceptance=NOT_EXECUTED`；这只能证明本地回滚/更新编排契约，不能替代真实版本 E2E。

验收批次服务与前端解析器也会对人工轨道的 `allowed_statuses` 和自动化终态做 fail-closed 校验，避免未知状态被解释为通过。WebSocket 认证/断线、退出与网络中断、安装/enrollment、代理恢复和正式部署仍必须由外部受控证据轨道完成；正常 AI SSE/会话已支持固定脱敏指标记录和前端展示。多设备不属于当前单机 Revit 2019 验收范围。

## 隔离和授权边界

- CFDServiceBlackbox 独立监听 `http://127.0.0.1:43120`；同级 `cfd-proof-runner` 使用 `43119`，两者没有源码、解决方案或运行时依赖。
- 源码默认 `blackbox_enabled=false`、目标地址为空。配置示例不构成现场授权。
- 配置目标 allowlist 精确匹配 FQDN、HTTP 80 和根路径；产品短主机只能由固定 authority 枚举选择，外部不能提供 Host、IP、端口或 URL。
- 外部调用者只能提交代码登记的 `scenario_id`，不能提交任意 URL、endpoint、Header、正文或 Command ID。
- 请求串行，自动重试次数为 0。未知结果停止；不得用第二次运行掩盖第一次结果。
- HTTP Runner 禁止重定向、Cookie 和系统代理，也不会修改 Windows 代理或 bypass list。
- 只读 Command、SSE 安全负例、WebSocket、安装和人工 Revit 操作分别授权。破坏性 Command、真实 AI Prompt、Skill/Plugin 安装删除、会话删除、Provider 配置和服务器配置修改不执行。
- 完整设备身份、Credential、Token、Prompt、完整响应正文、完整 Registry descriptor 和安装包完整 hash 不写入仓库或公开证据。

## 配置门禁

复制 `blackbox.config.example.json` 为未跟踪的 `blackbox.config.local.json`，只能在一次具体现场任务获得授权后填写。应用从当前工作目录读取该文件；配置变化后必须重启已确认属于本项目的进程。

基础目标访问同时要求：

1. `blackbox_enabled=true`；
2. `target_service_base_url` 精确为 `http://XZA000766616.lhwork.net`；
3. `test_device_id` 来自批准的专用测试设备，非空、不超过 128 字符且不含控制字符。

分轨门禁：

| 配置 | 允许范围 |
| --- | --- |
| `allow_executor_observation=true` | 读取当前测试设备的 Revit/Executor 状态和 Registry |
| `allow_command_tests=true` | 在 Executor/Registry 前置通过后，查询并执行固定只读 Command |
| `allow_sse_negative_tests=true` | 只执行 OPTIONS、空对象和非法 JSON SSE 安全负例 |
| `expected_revit_version=2019` | Executor 状态的目标 Revit 版本 |
| `expected_executor_version=2.0.6` | Executor 状态的目标客户端版本 |
| `expected_*_size_bytes` / `expected_*_sha256` | 未跟踪配置中的 Setup/Update release metadata；缺失时发布场景阻断 |

任一必要门禁缺失时，整个对应场景为 `BLOCKED`，目标请求数必须为零。

主线 suite 需要 Foundation、Release metadata、Executor 观察和固定只读 Command 门禁同时满足。它是一个固定登记场景，不是批量代理：外部仍只能提交单个 suite `scenario_id`，执行器在一个 `run_id` 内按 Foundation → Release → Executor/Registry → Command 严格串行。项目数由后端目录派生；SSE 不进入 suite。

## 本机 API

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/` | 本机 ProofBoard；加载本身不访问正式目标 |
| GET | `/api/status` | 本机监听、配置门禁和活动运行摘要 |
| GET | `/api/scenarios` | 当前代码登记的固定场景和阻断原因 |
| GET | `/api/schedules` | 读取固定计划、授权、下次 occurrence、最后触发和暂停摘要；不触发执行 |
| PUT | `/api/schedules/{scheduleId}` | 为已登记计划一次性保存 `enabled`、单个允许的 `scenario_id`、`weekdays` 和 `time_local`；不立即执行 |
| POST | `/api/runs` | 请求体只接受一个登记的 `scenario_id` |
| GET | `/api/runs/{run_id}` | 读取脱敏运行和步骤摘要 |
| GET | `/api/runs` | 读取已提交历史；旧 v1 记录保持原 ID |
| POST | `/api/runs/{run_id}/cancel` | 请求取消当前运行 |
| POST / GET | `/api/acceptance-batches` | 创建或列出受控验收批次；创建只保存授权引用指纹 |
| GET | `/api/acceptance-batches/{batch_id}` | 读取批次并重新校验已关联自动化证据 |
| PUT | `/api/acceptance-batches/{batch_id}/tracks/{track_id}` | 关联固定自动化轨道或保存受控人工复核 |

`202 Accepted` 只代表本机已接受并异步启动该 run，不代表目标已响应或存在等待队列。只有运行进入明确终态并形成完整 `final.commit`，才能复核该 Runner 场景。

ProofBoard 的回归趋势和基线对比是 `/api/runs` 已提交历史的派生视图：只比较相同 `scenario_id` 的终态记录，不纳入活动运行或被证据仓库隔离的记录，也不改写原始证据。每个新 run 冻结来源、场景契约、Runner 版本、目标/设备脱敏指纹和 Revit/Executor 基线；后端以最终提交和两份 SHA 返回 `evidence_integrity`。趋势、耗时差、基线到本轮的证据完整性及步骤/断言级“新增异常/恢复”只用于定位退化；历史基线即使为 `PASSED`，也不能证明正式服务器当前状态或替代新的唯一 `run_id`。历史 API 使用稳定游标分页，并支持场景、UTC 时间和终态筛选；`history-index.v1.json` 只负责摘要定位，缺失、陈旧或损坏时从原证据重建，每个返回 run 仍逐条校验三件套。原始 `result.json`、`events.jsonl`、`final.commit` 始终是权威。

### 中断恢复与耐久提交

- 新写 `result.json`、`events.jsonl` 每一行和 `final.commit` 都包含 `schema_version=2`、`contract_id` 和需求映射。v1 与旧无版本证据按 legacy 只读兼容并只在内存中规范化；显式未知未来版本保持原文件、以 `PERSISTENCE_SCHEMA_UNSUPPORTED` 隔离，不能猜测迁移或恢复成 PASS。
- 启动时只扫描本机 `runtime_root/runs/`。没有 `final.commit` 的 `PENDING/RUNNING` 会收敛为终态 `INTERRUPTED / RUN_INTERRUPTED_BY_PROCESS_EXIT`；恢复不调用 Transport、不补跑、不重试目标，并保留原 `target_accessed` 事实。
- 恢复时若本机时钟早于 `started_at_utc`，`ended_at_utc` 固定为开始时间且 `duration_ms=0`，不制造负时长。恢复再次中断时，只允许继续提交同一个 `INTERRUPTED` 结果。
- `result.json` 和 `events.jsonl` 的每次更新都先写同目录临时文件、写穿并 `Flush(true)`，再替换目标文件。JSONL 仅允许丢弃进程终止遗留的最后半行；中间坏行会让恢复失败关闭。
- 最终提交严格按 `result.json` → `events.jsonl` 完整 completion event → `final.commit` 顺序落盘。marker 最后写并绑定前两份文件 SHA；缺失、截断、权限拒绝或容量失败都不能形成已提交 PASS。
- 进程在终态结果已写、marker 尚未写时退出，该 run 不会被猜测为 `INTERRUPTED`，而是保持 `FINAL_EVIDENCE_NOT_COMMITTED` 隔离。仅创建了目录但没有有效 `result.json` 的记录以 `RUN_EVIDENCE_INCOMPLETE` 告警隔离。

这里的写穿、flush 和同目录替换建立的是本机文件系统耐久协议，不等于不可否认审计签名；拥有目录写权限的人仍可能同时改写全部文件。

## 验收批次契约

当前 schema v2 批次固定包含 7 条自动化轨道（Foundation、Release、Executor、只读 Command、SSE 安全负例、AI→Command 编排、Revit 命令开发技能包）和 11 条人工/外部证据轨道（release/deployment、clean install/enrollment、legacy bootstrap、proxy bypass/restore、update E2E、Command 安全失败、Command Oracle、WebSocket recovery、exit/restart、AI session、P0/P1 closure），共 18 条。AI→Command 编排与技能包下载均独立计分，不改变 `ai_session` 普通无工具会话或 `command_oracle` 业务轨道含义。本轮范围固定为单台测试机上的 Revit 2019，`multi_device` 已从当前必需轨道和 P0/P1 闭环材料中退休。此前持久化的 schema v2 批次仍可校验加载，并在内存中移除该退休轨道；schema v1 中的历史多设备轨道继续冻结只读。自动轨道只接受同场景、终态、`evidence_integrity=VERIFIED` 且完整落在批次授权 UTC 窗口内的 `run_id`；后续轨道必须匹配冻结环境。人工轨道只接受登记状态、复核人别名、`controlled-evidence:` 引用和授权窗口内 UTC。v1 批次标为 legacy 2.0.3 并冻结只读，不自动换轨或链接新 run。

人工状态除原有值外还包括 `NOT_AUTHORIZED`、`NOT_APPLICABLE`、`DEFERRED_BY_DESIGN` 和 `RISK_ACCEPTED`。`NOT_APPLICABLE` 只允许 legacy bootstrap；`RISK_ACCEPTED` 只允许 update E2E，二者都要求受控证据。未授权、deferred 和 inconclusive 保持 `INCOMPLETE`；失败、阻断或证据失效形成 `BLOCKED`。`READY_FOR_OWNER_REVIEW` 只表示固定材料齐备，可能仍含已明确标出的更新风险例外；它不是整体 PASS，也不构成切流授权。


## 受控调度契约

调度器只复用现有 `/api/runs` 执行能力，不新增目标执行接口，也不改变固定场景的请求和断言。当前代码目录登记两个固定计划：

| 项目 | 固定值 |
| --- | --- |
| `schedule_id` | `weekday-foundation-v2`（每日基线）或 `hourly-foundation-v1`（一小时观察） |
| `plan_id` | `weekday.foundation.v2` 或 `hourly.foundation.v1` |
| 场景 | `service.blackbox.foundation.v3` |
| 时区 | `Asia/Shanghai` |
| 默认工作日 | 周一至周五；页面可选择星期一至星期日中的任意非空组合 |
| 默认触发时间 | 每日计划 `10:00`；小时计划以配置的 `time_local` 为锚点，每 `60` 分钟一次 |
| 可编辑时间窗口 | `09:00–18:00` |
| 自动重试 | `0` |
| 非 PASS 策略 | 暂停并等待人工复核 |

源码和配置示例默认 `scheduler_enabled=false`。一次 occurrence 只有在下列条件同时成立时才能创建唯一 `run_id`：时间、窗口和工作日配置有效，计划 ID 已登记、Foundation 目标门禁已满足、`schedule_authorization_reference` 有效、`schedule_authorized_from_utc` 和 `schedule_authorized_until_utc` 均已配置，且该 occurrence 位于授权有效期和服务器窗口内。`hourly.foundation.v1` 的间隔固定为 `60` 分钟，不接受任意 interval/cron。无效时间或工作日配置保持 `CONFIGURATION_INVALID` 且不创建 run；服务器在线或处于上班时间本身不构成授权。

调度器维持单活动 run：若手工或其他受控入口已有活动运行，本次 occurrence 标记为跳过，不进入队列；停机期间错过的时间点不在重启后补跑；一次 run 的状态轮询不算重试。`schedule_id + scheduled_for_utc` 形成 occurrence key，持久台账阻止进程重启后重复触发。

调度触发状态与黑盒运行终态是两个契约。触发摘要可表达 `STARTED`、`SKIPPED_ACTIVE_RUN`、授权窗口外跳过或 `MISSED_DOWNTIME`；复核状态由独立的 `SUSPENDED` 和暂停原因表达，不得把这些值映射成某个场景的 `BLOCKED`。只有 `STARTED` 才关联新 `run_id`；关联运行不是 `PASSED`、`final.commit` 不完整或证据校验异常时，计划必须暂停，不能重新发送请求。

调度配置、状态和追加台账位于 `runtime_root/schedules/`，与 `runtime_root/runs/<run_id>/` 分开。页面和固定计划更新接口只允许一次性保存受限字段。旧 v1 计划和 ledger 原样保留并标记 `LEGACY_CONTRACT_DISABLED`，旧启用状态和授权不继承到新计划。保存不会调用 tick、创建 `run_id`、claim occurrence、追加运行台账或补跑。当前长期授权只覆盖轻量 Foundation；Release、Executor、Command、SSE 和 suite 均不继承。

本机可用性监控不属于调度计划。启用 `local_availability_monitor_enabled` 后，独立 worker 默认每 `900` 秒读取本机健康摘要并写入与 `runtime_root` 并列的 `runtime/availability-monitor/snapshots.jsonl`；该文件不属于黑盒 run 证据，摘要固定标记 `target_accessed=false`、`run_created=false`、`business_pass_written=false`。

被调度的 Foundation v3 即使为 `PASSED`，仍只证明该固定轻量场景的局部自动化结论，不是系统或正式切流 PASS。

## 当前登记场景

每个 case 使用 `<轨道>-P<正式方案编号>-<固定动作>`，并在 evidence v2 中保存 `requirement_id`。客户端不能创建 case、修改方法或替换路径。

### `service.blackbox.acceptance-suite.v2`

ProofBoard 的一键主线入口，按 Foundation v3 → Release v1 → Executor v3 → Command v3 严格串行；Executor 前置只执行一次并紧邻 Command。整个 suite 只创建一个 `run_id` 和一份最终提交证据，自动重试为 0。SSE v2 仍独立授权和运行。

### `service.blackbox.foundation.v3`

覆盖 P0-01～P0-05 的轻量只读契约：固定短主机/FQDN DNS 同源（只保存布尔结论）、两种入口与 Floating、目标 `/health/live` 和 `/health/ready`、Agent state、system/ping、未知 action 及未知 API JSON 404。请求不安装客户端、不写 Provider、不执行 Command；所有 HTTP 请求禁用系统代理。

### `service.blackbox.release-contract.v1`

覆盖 P0-06～P0-09：隐藏兼容下载页、canonical/兼容 Setup、canonical Update ZIP、未知版本/文件/旁路拒绝、三个固定制品端点的 HEAD/POST/PUT/PATCH/DELETE/OPTIONS `405 Allow: GET`，以及 production update 的 2.0.5、2.0.6、2.0.7、未知 channel/software 固定矩阵。2.0.5 升级响应必须让 canonical URL、`size` / `package_size_bytes` / `package_size`、SHA-256 和版本结论与批准的实际制品字节一致；证据只保存匹配布尔值，不保存完整摘要。`release_deployment` 在黑盒测试机上复核最终 Setup/ZIP、已配置 release metadata、实际安装结果和最终入口可观察的外部部署行为。现有 `executor_source_commit` 与 `release_commit` 字段为兼容历史 schema 继续保留，但其值只是提供方声明的 provenance，测试机未独立验证，不能将其写成测试机确认的源码/发布身份。direct-intranet 现场行为继续由 `proxy_bypass_restore` 人工轨道复核，不能由自动下载轨道替代。

Setup/ZIP 只在内存中流式检查 PE/ZIP 标记、大小、SHA-256 和响应头，硬上限 512 MiB。完整正文和摘要不落盘、不写日志；双 Setup 只保存 `identity_match=true/false`。缺少未跟踪 release metadata 时整个 Release 场景为 `BLOCKED / RELEASE_METADATA_NOT_CONFIGURED`，目标请求数为零。服务端故障注入的 `503 production_update_unavailable` 只在隔离 fixture 验证，不在正式服务上篡改产物。

### `service.blackbox.executor-readonly.v3`

- `E3-P010-STATUS`：Revit 2019、Executor 2.0.6、online Executor、有效 `last_seen_at` 和非零 `commands_version`；不假设顶层 `online` 字段。
- `E3-P011-REGISTRY`：9 个 Addin 分组 / 66 个 online Command，固定只读 Command 为 registered、online、non-destructive，并包含可校验的 input/output schema。当前 API 的 `plugin_is_built_in=false` 且不返回 tier，因此来源和 tier 不由该自动轨道推断，仍由独立发布/人工轨道复核；显式返回非 `best` tier 时继续拒绝。

请求统一发送 `X-Device-MAC` 与 `X-CFD-Client: floating-ui`。Runner 只保存计数和字段断言，不保存完整 Registry descriptor。

### `service.blackbox.command-readonly.v3`

复用紧邻的 E3 前置；`C3-P012-EXECUTE` 只提交固定 `revit.Copilot.Context.GetCurrentDocumentInfoCommand` 与空 object args，等待上限 90 秒且不重试。响应必须满足 `ok=true`、`wait=true`、非空 request_id、`result.status=completed`、非空 `content[]`，并依据 Registry `output_schema` 验证字段直接位于 content item。模型是否未修改和字段业务值是否正确仍由独立 Revit Oracle 判定。

P0-13 未知 Command 等安全失败只由隔离 fixture 和外部受控证据覆盖；本 Runner 不新增任意 Command ID 或破坏性负例。

### `service.blackbox.sse-negative.v2`

- `S2-P014-OPTIONS`：`OPTIONS /api/chat/stream` 返回 204，不创建会话。
- `S2-P015-EMPTY` 与 `S2-P015-INVALID-JSON`：POST 统一携带专用设备身份与 `X-CFD-Client: floating-ui`；进入 SSE 前允许受控 400，进入 SSE 后必须以 `done` 或 `error` 等明确 terminal 结束，且不泄露堆栈、Credential、Token 或 Prompt。

本场景不发送正常 AI Prompt，不验证模型回复、会话查询、工具调用或 Provider。

### `service.blackbox.ai-command-orchestration.v1`

在 Executor/Registry 前置通过且已登记第二个只读 Command 后，向固定 `/api/chat/stream` 请求发送固定测试消息。真实 Agent 允许先产生 `ai_plan`；随后必须恰好两次 `command/run`，按固定顺序携带两个 Command ID，并均返回 `status=completed`，最后形成 assistant 文本、conversation ID 和 terminal。第三个 `command/run`、retry 或缺少 terminal 均失败。随后固定查询 `/api/conversations` 与 `/api/conversations/<conversation_id>/messages`，验证本次 user/assistant 消息持久化。第二个 Command 可由受控配置预先冻结；未配置时，执行器只从本次 Registry 响应中按完整条件筛选一个候选并冻结到当前 run，找不到候选时返回 `BLOCKED / SECOND_READONLY_COMMAND_NOT_APPROVED`，不得猜测或放宽条件。证据只保存顺序、计数、耗时、命令身份指纹和布尔结论，不保存 Prompt 或完整正文。

### `service.blackbox.revit-command-skill-package.v1`

验证受控配置登记的技能包 canonical 路径。GET 必须返回 HTTP 200、非零响应、固定 Content-Type/文件名和有效 ZIP 标记；如配置大小或 SHA-256，则必须匹配。HEAD、POST、PUT、PATCH、DELETE、OPTIONS 均固定返回 405。缺少路径、文件名或类型 metadata 时返回 `BLOCKED / SKILL_PACKAGE_METADATA_NOT_CONFIGURED`，目标请求数为零；完整包不落盘、不写入证据，也不执行 Skill 安装。

## 不由当前 HTTP Runner 自动覆盖的轨道

以下内容仍属于正式方案的必测范围，但必须用人工验收、隔离 fixture、真实 Executor 或批准的专用协议工具完成：

- 最终制品、已配置 metadata、安装结果、外部部署行为、39 文件 manifest、签名边界和外部支持文案；`executor_source_commit` / `release_commit` 只记录提供方声明的 provenance，不是测试机独立验证；
- 2.0.6 干净安装/enrollment、旧 2.0.4/2.0.5 bootstrap、代理绕过/恢复和后续版本 update E2E；
- Revit 2019 首次启动、Floating、Commands 面板和插件/Command 汇总一致性；
- 错误输入提示、断线/重连、刷新后的结果持久化、正常退出和再次启动；
- 两台独立设备身份隔离；
- `/ws/executor/` 与 `/ws/client/` 的升级、认证、关闭码、上下线事件和重复身份策略；
- 只读 Command 的独立业务 Oracle；
- Command 安全失败 fixture、正常 AI SSE/会话和服务重建后的结果保持。

这些轨道未完成时，即使全部 Runner 场景为 `PASSED`，也不能写“具备切入正式流量的基础”。

## 状态和证据

- `PASSED`：当前固定场景的全部文档断言满足；
- `FAILED`：目标明确响应，但状态、类型或字段不符合契约；
- `BLOCKED`：配置、授权或前置步骤不满足，且受阻步骤未发送请求；
- `INCONCLUSIVE`：超时、连接中断、响应过大或没有明确终态；
- `ERROR`：Runner 自身异常；
- `CANCELLED`：调用者明确取消。

证据目录为 `runtime/blackbox-runs/runs/<run_id>/`，默认被 Git 忽略。公开文件只有：

- `result.json`；
- `events.jsonl`；
- `final.commit`。

最终提交先写结果，再追加 `run.completed`，最后用 `final.commit` 绑定前两份文件的 SHA-256。提交后不可写；marker 缺失、ID 或 SHA 不一致、提交后被改写时，读取必须 fail-closed 为 `ERROR / FINAL_EVIDENCE_NOT_COMMITTED`。

证据只记录脱敏方法/路径、HTTP 状态、Content-Type、响应大小、耗时、固定错误码和断言布尔值。历史旧目标证据继续原样保留，但不得改写、重跑或外推为新入口结果。
