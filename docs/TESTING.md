# 测试与切流验收规范

本文档规定离线质量门、分轨现场验收、停止规则和最终切流判断。当前接口与总验收标准来自 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md)；本项目的固定场景和证据字段见 [`BLACKBOX.md`](./BLACKBOX.md)；当前监听、Git 和迁移状态只写入 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)。

## 1. 总原则

- 新用户完整黑盒实操和 Agent 外部接口行为两条主线必须同时通过。
- 默认只执行离线回归。没有本次明确授权、批准目标和专用测试身份，不访问正式目标。
- 测试编排串行且零自动重试。产品按设计断线重连是被测行为，不等于测试者可以重新创建 run。
- 受控调度默认关闭；服务器在线、处于 `09:00–18:00` 窗口或存在旧授权都不能自动启用。调度触发状态与 run 终态分别验证。
- 每个自动化现场场景使用唯一 `run_id`；上一阶段出现 Sev-0/Sev-1、未知终态或证据不完整时停止后续阶段。
- HTTP 200、202、服务 healthy/online、`completed`、页面可见或开发人员能够操作，都不能单独形成完整 PASS。
- 不保存完整响应、完整设备身份、Credential、Token、Prompt、Provider Key、安装包完整 hash、完整 Registry 或内部堆栈。
- 正式方案中的 P0/P1/P2/P3 表示缺陷严重度。新自动化 case 使用 F2/E2/C2/S1 前缀，避免与旧环境的 P0-01/P1-01 混淆。

## 2. 测试分轨

| 轨道 | 执行方式 | 能证明 | 不能证明 |
| --- | --- | --- | --- |
| 离线代码回归 | 单元测试、假 Transport、前端模拟 API | allowlist、固定请求、门禁、断言、串行零重试和证据实现符合代码契约 | 正式目标可达或业务正确 |
| Foundation v2 HTTP | 本项目固定场景 | 入口、下载响应、Agent HTTP 成功/失败行为在本次 run 符合契约 | 安装包可正常安装、Executor 在线、切流可用 |
| Executor/Registry | 本项目固定场景 + 人工 UI 对照 | 正式 API 的版本、在线状态、Registry 摘要符合契约 | UI 汇总一致、Command 业务正确 |
| 固定只读 Command | 本项目固定场景 + 独立 Revit Oracle | 固定请求的外部生命周期和结构化结果符合契约 | 仅凭 completed 证明结果正确或模型未修改 |
| SSE 安全负例 | 本项目固定场景 | OPTIONS、空对象、非法 JSON 安全终止且不发送 Prompt | 正常 AI、模型回复或工具调用 |
| 人工客户端链路 | 测试人员在受控 Windows/Revit 2019 环境实操 | 下载、安装、首次连接、页面可理解、失败提示、退出重启 | 服务端全部接口长期稳定 |
| WebSocket 协议 | 真实 Executor/Floating 或固定协议工具 | 升级、认证、上下线和重连 | Command 业务结果正确 |
| 切流汇总 | 汇总上述全部轨道和问题关闭证据 | 是否具备切流基础 | 自动取得切流授权 |

各轨道不能互相替代。Runner 的 `PASSED` 只代表该固定场景，不代表完整切流 PASS。

## 3. 标准离线质量门

项目固定使用 .NET SDK `8.0.423`。源码、测试、安全边界或稳定文档变化后，从仓库根目录执行：

```powershell
npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend
npm run test:e2e --prefix .\frontend

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore

& .\scripts\Test-ReleaseVersion.ps1
& .\scripts\Test-CleanInstallFixture.ps1
& .\scripts\Test-UpdateRollbackFixture.ps1
& .\scripts\Test-RuntimeRecoveryTools.ps1
& .\scripts\New-SupplyChainInventory.ps1
& .\scripts\Test-SupplyChainPolicy.ps1
& .\scripts\Test-RepositoryHygiene.ps1
git diff --check
```

`npm ci` 和 `dotnet restore` 可能访问依赖源；仅在完整缓存可用且无需还原时跳过，并在验证记录中写明原因。质量门不得启动服务、读取本机秘密配置、访问正式目标或上传 `runtime/`。

每次验证记录至少写明：改动、原因、执行命令及结果、未测试内容、allowlist/门禁/证据影响，以及现场验收为“未执行”或具体唯一 `run_id`。

## 4. 变更验证矩阵

| 变更 | 必做验证 | 文档同步 |
| --- | --- | --- |
| allowlist、Options、Transport、Header | 允许/拒绝目标、默认零请求、无代理/重定向、固定 Header、超时和不重试测试 | `AGENTS.md`、`BLACKBOX.md`、README、REPO_MAP |
| CaseCatalog、Validator、请求体或断言 | 每个正常/失败/边界 fixture、串行顺序、前置失败后续零请求、全量测试 | `BLACKBOX.md`、TESTING、handoff |
| 场景 ID | 新 ID 可运行、旧 ID 不再新建、历史旧 ID 仍可读取 | README、BLACKBOX、前端显示说明 |
| 固定主线 suite | Foundation→Release→Executor→Command 唯一顺序、Executor 前置不重复、SSE 不纳入、门禁缺失零请求、单 `run_id` 最终提交 | README、BLACKBOX、REPO_MAP、handoff |
| 证据格式或 EvidenceStore | 最终提交、两份 SHA 绑定、提交后不可写、篡改隔离、脱敏 | BLACKBOX、ADR、handoff |
| run provenance / `evidence_integrity` | MANUAL/SCHEDULED 来源、场景契约、Runner 版本、目标/设备/授权脱敏指纹、版本基线；目录 `run_id` 绑定、SHA/最终提交篡改后 fail-closed | BLACKBOX、REPO_MAP、handoff |
| 本机 API 或响应模型 | 允许/拒绝路由、只接受登记 `scenario_id`、查询和取消 | README、BLACKBOX、REPO_MAP |
| API 版本或机器合同 | `/api/v1` 与 legacy alias 同处理器、Location、严格未知字段、OpenAPI/Schema/Registry、构建后的 React 资产、Recording Transport 零目标请求 | API_COMPATIBILITY、REPO_MAP、handoff |
| 历史分页/索引 | 稳定 cursor 不重不漏、筛选绑定、坏索引回退且原证据字节不变、终态缓存/锁释放、1,000/10,000 容量基准 | BLACKBOX、HISTORY_CAPACITY、handoff |
| 健康、日志或本机身份 | liveness/readiness/metrics、结构化脱敏日志与 correlation、能力过期/恶意 Origin、第二实例写盘前退出、通知禁用和目标重试 0 | ARCHITECTURE、RUNBOOK、THREAT_MODEL、handoff |
| 验收批次 | schema v2 固定 7 自动+11 人工/外部轨道（共 18 条，含 AI→Command 编排和技能包下载）、legacy v1 冻结、新状态/风险例外、自动 run 完整性/授权窗/冻结环境校验、读取时重新校验；受控人工证据脚本的固定布尔键、拒绝秘密/自由文本、忽略目录与原子写；`READY_FOR_OWNER_REVIEW` 不映射为 PASS | README、BLACKBOX、REPO_MAP、handoff |
| 调度配置、计划或台账 | 默认零请求、受限字段保存不执行、固定计划/场景 allowlist、授权有效期、时区/窗口、单次触发、防重复、无排队/重试/补跑、非 PASS/坏证据暂停、重启恢复 | README、BLACKBOX、TESTING、REPO_MAP、handoff |
| React 前端 | typecheck、lint、Vitest、build；桌面网页端 hash 模块导航、单模块显示、刷新和浏览器历史；Playwright 只用模拟 API 或默认阻断态 | 不把页面测试写成现场 PASS |
| 回归趋势与基线对比 | 同场景终态筛选、默认上一次/切换旧基线、步骤新增异常与恢复、耗时差、证据完整性、单记录空态、浏览器流程 | 历史趋势不外推为当前现场 PASS |
| 启动脚本或工作目录 | 先核对 43120；验证根目录启动、loopback、配置/runtime 归属 | README、REPO_MAP、handoff |
| 纯 Markdown | 本地链接、命令、路径、术语、秘密与过期事实检查 | 当前状态变化只改 handoff |

## 5. 现场执行前提

每条现场轨道开始前同时满足：

- 负责人明确授权本次轨道、目标、时间和设备；
- 目标精确为 `http://XZA000766616.lhwork.net/`，默认 HTTP 80；短主机只能由固定场景选择；
- 使用 Windows 64 位、Revit 2019、WebView2、公司内网和非生产项目或副本；
- 安装轨道具有管理员权限，且 Revit/Revit.exe 已退出；
- 身份来自本设备首次安装或批准的一次性测试身份，不复制生产身份；
- 本地质量门已通过，或未执行项和风险已经书面记录；
- `43120` 监听进程归属已核对；未知进程不终止，本项目已有进程不重复启动；
- `/api/status` 和 `/api/scenarios` 与预期门禁、版本化场景一致；
- 上一阶段没有未解决 Sev-0/Sev-1，也没有未归属的未知结果。

用户已确认新入口可用于迁移测试，只确定 allowlist；这不自动授权安装、Command、WebSocket 认证或正式切流。

## 6. 分阶段执行顺序

1. **入口可用**：内网/DNS、页面、下载页、固定安装包响应和 404/405。
2. **客户端可用**：人工完整下载、签名/PE、安装、首次启动、连接、About、Commands。
3. **用户链路可用**：固定只读 Command、结构化结果、刷新后可读、独立 Oracle。
4. **异常可恢复**：错误输入、Executor 离线、断线、重连、再次启动。
5. **设备隔离**：两台独立 Windows 设备身份和状态不串联。
6. **外部接口可用**：HTTP、WebSocket、SSE 安全负例、结果持久化。
7. **切流前复核**：问题关闭、证据归档和直接切流授权。

对应正式方案前三个阶段时，步骤 1 的 P0-01～P0-05 使用 `foundation.v3`，下载/发布部分的 P0-06～P0-09 使用 `release-contract.v1`；步骤 2 中的 2.0.6 干净安装、首次 Revit 启动与 enrollment 属于人工/安装器轨道，不由 HTTP Runner 代执行。前两条 Runner 场景即使 `PASSED`，也不能跳过第三阶段或形成正式切流 PASS。

后续阶段中可离线执行的更新安全部分由 `scripts/Test-UpdateRollbackFixture.ps1` 覆盖：脚本在 `%TEMP%` 合成 2.0.6→2.0.7 的更新生命周期，并验证五个提交阶段故障、八个 payload/路径/摘要/运行状态变异、transient 清理及旧文件和用户数据保留。输出固定标记 `field_acceptance=NOT_EXECUTED`，不能替代真实代理、安装器、Revit、WebSocket 或正式服务器验收。

人工轨道使用 `scripts/New-ManualAcceptanceEvidence.ps1` 写入受控记录。参数为 `-BatchId`、`-TrackId`、`-Status`、`-ReviewerAlias`、`-ObservedAtUtc` 和 PowerShell hashtable `-Checklist`；脚本必须只接受 schema v2 的 11 条人工轨道及目录允许状态，并按轨道拒绝缺失、额外或非布尔检查项。它不接收自由文本和秘密字段，只原子写入已忽略的 `runtime/manual-evidence/<batch_id>/`，成功时只输出 `controlled-evidence:<slug>`。`scripts/Test-ManualAcceptanceEvidence.ps1` 至少覆盖每条轨道的合法固定键、非法轨道/状态/批次/UTC、路径逃逸、秘密样式或额外键、非布尔值和输出不泄露；测试使用唯一批次目录，结束时只清理自己创建的记录。记录生成成功不等于该轨道通过，也不替代批次 API 对状态、时间窗和证据引用的校验。

前一阶段出现 Sev-0/Sev-1、未知终态或证据归属不明时，立即停止，不进入下一阶段。

## 7. 固定场景执行规则

1. 配置变化后，只在确认监听属于本项目并获准后重启；重新读取本机 `/api/status` 和 `/api/scenarios`。
2. 一次只提交一个登记场景，例如 `{"scenario_id":"service.blackbox.foundation.v3"}`；一键主线也只提交固定 `service.blackbox.acceptance-suite.v2`，不得接受客户端自定义场景数组。
3. 一次现场场景只创建一个新 `run_id`；步骤由执行器串行运行，自动重试为 0。
4. `202 Accepted` 后只查询同一 run，不能用旧历史替代当前状态。
5. 任一前置失败时，Command 后续步骤必须 `BLOCKED` 且不发送请求。
6. 只审阅脱敏摘要和最终提交，不输出原始身份或正文。
7. 超时、断连、响应过大、没有终态、目标不符、证据不完整或执行器异常时停止。

主线 suite 固定覆盖 Foundation v3、Release v1、Executor v3 和 Command v3。Command 场景复用紧邻的 Executor 前置，不先额外运行独立 Executor 场景；case 数量和方案编号映射来自后端目录。SSE 继续单独运行和授权。

原因确认、契约或实现修复、离线回归和新的明确授权都完成后，才能在新的测试时点创建新的唯一 run。该规则不是自动重试。

## 8. 人工与协议轨道

### 受控定时计划

定时回归只能使用代码登记的两个轻量计划：`weekday.foundation.v2`（工作日每日 `10:00` 基线）或 `hourly.foundation.v1`（以配置时间为锚点、固定每 `60` 分钟）。旧 v1 计划和 ledger 只读保留为 `LEGACY_CONTRACT_DISABLED`，启用状态和授权不得继承。计划均使用 `Asia/Shanghai`，开放窗口只是一项时间门禁，不是长期或单次测试授权。

离线测试必须用可控时钟和假执行入口覆盖：

- `scheduler_enabled=false` 时不创建 run、不访问目标；
- 缺少授权引用、UTC 生效时间或 UTC 失效时间时不执行；
- 周末、`09:00–18:00` 窗口外或授权有效期外不执行；
- 同一个 `schedule_id + scheduled_for_utc` occurrence 最多启动一次；
- 已有活动 run 时标记 `SKIPPED_ACTIVE_RUN`，不排队；
- 服务停机错过的 occurrence 不补跑；
- 自动重试始终为 0，对同一个 `run_id` 的只读轮询不算重试；
- 被调度 run 的任一非 `PASSED` 终态，或 `final.commit` 缺失、篡改、SHA/ID 不一致，都会进入 `SUSPENDED` 并给出复核原因；
- 重启能恢复 `runtime_root/schedules/` 下的状态和 occurrence 台账，但不会重复发送请求；
- `GET /api/schedules` 仅返回脱敏摘要；`PUT /api/schedules/{scheduleId}` 对已登记计划只接受完整的 `enabled`、单个 `scenario_id`、`weekdays`、`time_local`，拒绝未知字段、场景数组和非 allowlist 场景；
- 保存计划不调用 `TickAsync` / `StartAsync`，不创建 `run_id`、claim occurrence 或写启动台账，且不会补跑保存时已经到时的 occurrence；写盘失败保持旧配置；
- 当前 `allowed_scenario_ids` 只有 Foundation，Executor、Command、SSE 和主线 suite 不得继承 Foundation 的长期调度授权；
- ProofBoard 分开显示调度 trigger 和 run 状态，不把 `SKIPPED` 写成 `BLOCKED`，不把局部 PASS 汇总成系统 PASS。

所有调度测试都使用固定场景和假 Transport，不使用真实设备身份，也不访问正式目标。现场观察若获授权，仍以实际创建的唯一 `run_id` 和完整 `final.commit` 为证据；调度台账本身不能证明场景 PASS。

本机可用性监控独立于正式目标调度：`local_availability_monitor_enabled=false` 时不启动探测；启用后默认每 `15` 分钟读取本机 liveness/readiness/status，写入独立的 `availability-monitor` 摘要，不创建 `run_id`、不访问正式目标、不写业务 PASS。它用于进程、证据目录和调度状态的运维观察，不替代 Foundation 或完整切流验收。

### 客户端和 Revit

- 完整下载和安装包验证由人工完成；Runner 的 F2-04 不保存 EXE，也不证明签名或安装成功。
- About 页面记录 Revit/Executor 版本、Registry 版本、插件数和在线 Command 数；仓库报告只写设备别名或脱敏指纹。
- About、Commands 面板和 `/api/capabilities/list` 三方计数必须一致。
- 错误输入需要选择一个确有必填参数且仍为只读的已批准 Command；如果当前固定 Command 仅接受空对象，不能伪造该负例。
- 正常退出不得强制结束 Revit；再次启动不重装、不重新生成身份。

### 固定只读 Command

- Command ID 必须来自当前在线 Registry，并为 registered、online、non-destructive。
- 只使用 `revit.Copilot.Context.GetCurrentDocumentInfoCommand`；若不可用，当前场景失败/阻断，不替换其他 Command。
- 使用固定测试模型；执行前后由独立 Revit Oracle 读取预期字段和模型指纹。
- 返回 request_id、200 或 completed 只证明生命周期片段；结果字段正确、刷新可读且模型未修改后才可形成业务 PASS。

### WebSocket

- `/ws/executor/` 和 `/ws/client/` 分开验证入口升级与协议认证。
- 不发送真实身份时，101 后按协议关闭只证明入口可升级。
- 认证只能使用批准测试身份；重复设备连接测试必须由负责人安排，避免干扰现网 Executor。
- 固定记录 protocol version、关闭码、错误码、事件顺序和恢复时限；这些字段未确认前不能编写宽松自动化断言。

### SSE

- 只执行 OPTIONS、空对象和非法 JSON，不发送 Prompt。
- 空请求不得创建正常会话或无限等待；非法 JSON 不得泄露内部堆栈、Token 或 Credential。
- 普通无工具正常 SSE 仍由 `ai_session` 外部轨道复核；固定工具调用自动化统一走 `service.blackbox.ai-command-orchestration.v1`，不接受任意 Prompt 或 Command。
- `service.blackbox.ai-command-orchestration.v1` 是独立自动轨道：只发送固定测试消息，要求两个已登记只读 Command 串行完成，并验证 conversation/message 持久化；它不能替代独立 Revit Oracle。
- `service.blackbox.revit-command-skill-package.v1` 只验证受控 canonical GET 下载的非空 ZIP 元数据；未配置固定路径或 metadata 时必须阻断，不探测未知 URL、不安装 Skill。

## 9. 证据和问题等级

自动化证据目录：

```text
runtime/blackbox-runs/runs/<run_id>/
```

`result.json`、`events.jsonl`、`final.commit` 必须属于同一 run；最终 marker 绑定前两份文件 SHA-256，提交后不可写。任何缺失、ID/SHA 不一致或篡改均为 `ERROR / FINAL_EVIDENCE_NOT_COMMITTED`。

离线恢复回归还必须覆盖：创建 run 后、写事件后、写运行中结果后和写最终 marker 前四个终止点；启动只做本机收敛且 Fake Transport 请求数为 0。`PENDING/RUNNING` 收敛为已提交的 `INTERRUPTED`，终态但未提交的结果保持隔离，不能转成 PASS。测试同时覆盖 JSONL 最后半行、未来开始时间造成的时钟回拨、磁盘满和权限拒绝故障注入；任一耐久写失败都不得留下 `final.commit`。中间 JSONL 坏行或恢复落盘失败应阻止安全初始化，不能静默启动后继续调度。

人工/协议记录至少包含测试编号、人员和设备别名、Windows/Revit/Executor 版本、时间、预期、实际、登记状态、固定布尔检查项、受控截图或日志引用以及是否阻塞后续测试。可由 `scripts/New-ManualAcceptanceEvidence.ps1` 保存的批次内记录仅含批次、轨道、状态、UTC、复核人别名和该轨道固定布尔项；完整身份、原始响应和需人工阅读的详细材料只能保存在批准的企业内部证据区。

`release_deployment` 的可验证对象限于黑盒测试机实际取得的最终 Setup/ZIP、已配置 release metadata、安装结果和最终入口可观察的外部部署行为。`executor_source_commit` 与 `release_commit` 继续保留在现有 schema 中，但报告必须明确标为“提供方声明的 provenance，测试机未独立验证”，不能仅凭这两个字段宣布源码或发布身份已被独立复核。

问题等级：

- **Sev-0（方案 P0）**：无法安装/连接、身份混用或错误执行风险；
- **Sev-1（方案 P1）**：核心流程失败、结果错误、无法恢复或无法正常退出；
- **Sev-2（方案 P2）**：非核心功能失败，主要流程可继续；
- **Sev-3（方案 P3）**：文案、界面或体验问题。

## 10. 完整切流 PASS

只有以下条件全部满足，才能写“具备切入正式流量的基础”：

- 新用户独立完成下载、安装、首次启动和连接；
- 至少一个批准的只读操作完成、结果正确、可重新读取且模型未修改；
- 失败提示可理解，断线后可恢复；
- 至少两台设备身份隔离；
- Revit 正常退出并再次启动；
- HTTP、WebSocket、SSE 安全负例、Command 和结果恢复符合正式契约；
- 破坏性操作保持 fail-closed；
- 没有未解决 Sev-0/Sev-1；
- 自动化和人工证据完整；
- 已取得直接切流授权。

推荐结论模板：

```text
正式方案版本/来源：
提供方声明的 executor/release 提交（测试机未独立验证）：
测试入口：
Revit / Executor 版本：
测试时间、人员和设备别名：

离线质量门：Pass / Fail / 未执行
Foundation v2 HTTP：Pass / Fail / 未执行；run_id=
Executor / Registry：Pass / Fail / 未执行；run_id=
固定只读 Command：Pass / Fail / 未执行；run_id=
SSE 安全负例：Pass / Fail / 未执行；run_id=
客户端安装与连接：Pass / Fail / 未执行
错误与断线恢复：Pass / Fail / 未执行
WebSocket：Pass / Fail / 未执行
正常退出与再次启动：Pass / Fail / 未执行

Sev-0 / Sev-1：
Sev-2 / Sev-3：
受控证据位置：
最终结论：
是否具备切入正式流量的基础：是 / 否
切流直接授权：已取得 / 未取得
```
