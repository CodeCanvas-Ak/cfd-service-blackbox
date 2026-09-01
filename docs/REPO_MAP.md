# 代码仓库地图

## 1. 项目定位

`cfd-service-blackbox` 是独立的 Windows/.NET 8 ASP.NET Core 本机服务，固定监听 `127.0.0.1:43120`。它把正式服务器切流方案中适合固定 HTTP 自动化的部分转成版本化场景，并保存脱敏、不可变的本机证据。

当前正式审计目标是 `http://XZA000766616.lhwork.net/`（默认 HTTP 80），产品短主机由固定 authority 使用，版本基线为 Revit 2019 / Executor 2.0.6。正式接口权威见 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md)。人工安装、代理、真实 Revit UI、WebSocket 认证、正常 AI 和独立业务 Oracle 不由本服务单独完成；多设备已从当前单机 Revit 2019 验收范围退休。

同级 `cfd-proof-runner` 是独立 UIA 项目，监听 `43119`；本项目不引用它的源码、解决方案或运行时。

## 2. 目录结构

```text
cfd-service-blackbox/
├─ AGENTS.md                         操作和安全边界
├─ README.md                         安装、构建、启动入口
├─ CONTRIBUTING.md                   Git、CI 和变更规范
├─ VERSION / Directory.Build.props   唯一 SemVer 与 .NET 版本绑定
├─ CHANGELOG.md / SECURITY.md        版本记录与私密安全报告边界
├─ Start-CFDServiceBlackbox.ps1      根目录启动器
├─ blackbox.config.example.json      fail-closed 配置示例
├─ global.json                       .NET SDK 8.0.423
├─ frontend/                         React/TypeScript/Vite ProofBoard
├─ src/CFDServiceBlackbox/
│  ├─ Program.cs                     本机 API、DI、静态文件与安全响应头
│  ├─ Acceptance/                    schema v2 固定验收批次、legacy 冻结、重新校验与原子状态
│  ├─ Configuration/BlackboxOptions.cs
│  ├─ Execution/
│  │  ├─ BlackboxCaseCatalog.cs      唯一固定目标请求目录
│  │  ├─ BlackboxScenarioExecutor.cs 门禁、串行、前置阻断与聚合
│  │  ├─ BlackboxRunManager.cs       单活动 run、取消、最终提交
│  │  ├─ BlackboxRunProvenanceFactory.cs 非秘密运行来源与环境指纹
│  │  └─ BlackboxResponseValidator.cs
│  ├─ Scheduling/
│  │  ├─ BlackboxScheduleModels.cs   固定计划、受限配置、摘要和触发/台账模型
│  │  ├─ BlackboxScheduleStore.cs    occurrence 去重、追加台账与原子状态
│  │  └─ BlackboxScheduleService.cs  可控时钟、授权/窗口门禁和运行跟踪
│  ├─ Models/BlackboxModels.cs       场景 ID、状态、provenance、运行与证据 DTO
│  ├─ Transport/BlackboxTransport.cs 固定 allowlist HTTP 传输
│  ├─ Security/                      本机 Host/写来源防护、路径和秘密脱敏
│  └─ Storage/                       证据存储和公开路径策略
├─ tests/CFDServiceBlackbox.Tests/   xUnit 离线测试
├─ tests/frontend/                   旧静态页面回归
├─ scripts/                          卫生、版本/发布、runtime 备份校验与恢复，以及受控人工证据记录工具
├─ docs/
│  ├─ BLACKBOX.md                    当前自动化契约
│  ├─ TESTING.md                     分轨测试和切流判定
│  ├─ NEXT_SESSION_HANDOFF.md         当前易变状态
│  ├─ REPO_MAP.md                    本文件
│  ├─ operations/                    发布回滚、兼容矩阵、备份恢复和事件 Runbook
│  ├─ security/                      威胁模型
│  ├─ adr/                            架构决策
│  └─ reference/
│     └─ revit-executor-test-plan.md 当前唯一正式方案输入
└─ runtime/                          未跟踪现场证据，禁止清理/提交
```

`frontend/node_modules/`、`frontend/dist/`、`bin/`、`obj/`、`runtime/` 和本机配置都不提交。`frontend/dist` 由构建生成并复制进应用输出，不是手工源文件。

## 3. 请求生命周期

```text
浏览器/调用者
  -> 127.0.0.1:43120/api/runs
  -> 只提交已登记 scenario_id
  -> BlackboxRunManager 创建唯一 run_id
  -> BlackboxScenarioExecutor 检查全局和分轨门禁
  -> BlackboxCaseCatalog 生成固定请求
  -> HttpBlackboxTransport 精确 allowlist、无代理/重定向/Cookie
  -> BlackboxResponseValidator 只生成脱敏断言
  -> EvidenceStore 写 result.json / events.jsonl / final.commit
  -> ProofBoard 读取同源摘要
```

前置失败的 Command 场景不会继续发送后续请求。请求串行且无自动重试；`202 Accepted` 不等于 PASS。

固定调度走同一执行链，不绕过 `BlackboxRunManager`：

```text
BackgroundService
  -> 固定 weekday.foundation.v2（工作日 10:00）或 hourly.foundation.v1（固定 60 分钟）
  -> 检查 09:00–18:00 窗口、显式 UTC 授权和 Foundation 门禁
  -> occurrence 台账声明，防止重启后重复触发
  -> 已有 active run 则跳过，不排队
  -> BlackboxRunManager 创建唯一 run_id
  -> 跟踪同一 run 的终态和 final.commit
  -> 非 PASSED 或证据异常则暂停人工复核
```

停机错过的 occurrence 不补跑，自动重试为 0。调度 trigger 与 run 终态分别建模，调度跳过不等于场景 `BLOCKED`。

## 4. 当前固定场景

| 场景 ID | Case | 作用 |
| --- | --- | --- |
| `service.blackbox.acceptance-suite.v2` | Foundation v3、Release v1、Executor v3、Command v3 | 单 `run_id` 严格串行；SSE 独立 |
| `service.blackbox.foundation.v3` | P0-01～P0-05 固定映射 | DNS/入口、Floating、目标 health、Agent 和 JSON 404 |
| `service.blackbox.release-contract.v1` | P0-06～P0-09 固定映射 | canonical/兼容制品、GET-only、固定拒绝和 production update |
| `service.blackbox.executor-readonly.v3` | P0-10～P0-11 | Revit 2019 / Executor 2.0.6、9 Addin / 66 Command Registry |
| `service.blackbox.command-readonly.v3` | E3 前置、P0-12 | 固定只读执行与新响应 shape |
| `service.blackbox.sse-negative.v2` | P0-14～P0-15 | OPTIONS、空对象、非法 JSON；不发送 Prompt |
| `service.blackbox.ai-command-orchestration.v1` | P0-18 | 固定 AI SSE 工具编排、会话列表与消息持久化（P0-16/P0-17 仍由 `ai_session` 人工轨道复核） |
| `service.blackbox.revit-command-skill-package.v1` | P0-20 | 固定技能包 GET、非空 ZIP 与 GET-only 方法矩阵 |

旧 v1 场景 ID 只存在于历史证据，不再由目录登记为新运行。完整请求和断言见 [`BLACKBOX.md`](./BLACKBOX.md)。

## 5. 关键模块

| 文件 | 职责 | 调试入口 |
| --- | --- | --- |
| `Program.cs` | 读取配置、固定 loopback、注册服务、公开状态/场景/run API | `/api/status`、`/api/scenarios` |
| `BlackboxOptions.cs` | 默认关闭、精确新入口、版本和分轨门禁、runtime 路径约束 | `TryParseApprovedTarget`、各 `BlockedReason` |
| `BlackboxCaseCatalog.cs` | 唯一固定 URL/method/body/Command ID | 对照正式方案和离线 fixture |
| `BlackboxScenarioExecutor.cs` | 解析场景、串行运行、前置 fail-closed、总体状态 | `ResolveCases`、`Summarize` |
| `BlackboxResponseValidator.cs` | HTTP/JSON/header/schema 断言，只输出布尔摘要 | 按 F2/E2/C2/S1 case 分派 |
| `BlackboxTransport.cs` | 新目标 allowlist、Header、限时/限流、正文丢弃 | `TryBuildUri`、`SendAsync` |
| `BlackboxRunManager.cs` | 单活动运行、取消、历史读取与最终提交 | `StartAsync`、`GetAsync` |
| `BlackboxEvidenceStore.cs` | 追加事件、结果、SHA 绑定和提交后不可写 | `CommitAsync`、读取隔离 |
| `Scheduling/` | 固定工作日计划、受限配置保存、授权/时间门禁、单 active run 协调、持久化触发台账和暂停 | `/api/schedules`、`runtime_root/schedules/` |
| `scripts/New-ManualAcceptanceEvidence.ps1` | 校验批次/11 条人工轨道/目录状态/复核人/UTC 和每轨固定布尔项，原子写入忽略目录 | `runtime/manual-evidence/<batch_id>/<slug>.json`、`controlled-evidence:<slug>` |
| `scripts/Set-LocalTestDeviceIdentity.ps1` | 从批准的 per-user Revit 2019 身份文件同步本地测试身份；固定路径、原子写、stdout 不回显身份 | 已忽略的 `blackbox.config.local.json` |
| `scripts/Test-ManualAcceptanceEvidence.ps1` | 用唯一测试批次验证 11 条人工轨道及 fail-closed 分支 | 结束时只删除自己创建的忽略目录，不碰既有现场证据 |
| `frontend/` | 动态读取场景、状态和历史；展示并编辑受控计划，展示固定主线 suite、按轨道结果和每场景最近结果；不构造目标请求 | `src/api/`、`src/features/schedules/`、`src/features/scenarios/`、`src/features/runs/` |

## 6. 配置

当前示例键：

- `server_url`：只接受 `http://127.0.0.1:43120`；
- `blackbox_enabled`：默认 false；
- `target_service_base_url`：源码默认空，授权配置只接受新入口；
- `test_device_id`：专用测试身份，永不写入公开证据；
- `allow_executor_observation`；
- `allow_command_tests`；
- `allow_sse_negative_tests`；
- `expected_revit_version`：默认 `2019`；
- `expected_executor_version`：默认 `2.0.6`；
- `expected_setup_*`、`expected_update_*`：未跟踪 release metadata，完整摘要不进入公开状态或证据；
- `request_timeout_seconds`、`agent_state_timeout_seconds`；
- `max_response_bytes`；
- `runtime_root`：只能位于仓库内容根内。
- `scheduler_enabled`：默认 false；服务器在线不会自动启用；
- `schedule_plan_id`：只接受代码登记的 `weekday.foundation.v2` 或 `hourly.foundation.v1`；
- `schedule_time_local`、`schedule_window_start_local`、`schedule_window_end_local`：默认 `10:00`、`09:00`、`18:00`，时区固定 `Asia/Shanghai`；
- `schedule_weekdays`：默认 `[1,2,3,4,5]`；
- `schedule_authorization_reference`、`schedule_authorized_from_utc`、`schedule_authorized_until_utc`：三者都需要有效配置后才可调度执行。
- `local_availability_monitor_enabled`：默认 false；启用后只记录本机健康摘要，不创建 run 或访问正式目标；
- `local_availability_monitor_interval_seconds`：默认 900（15 分钟），限制在 60～86400 秒。

根目录本机配置若存在也不得读取、回显、删除或擅自改写。当前是否授权只以本次 `/api/status` 实测和任务授权为准，不从旧 handoff 推断。

## 7. 本机 API

| API | 行为 |
| --- | --- |
| `GET /api/status` | 当前本机服务、门禁、版本和 active run 摘要；不访问目标 |
| `GET /api/scenarios` | 动态读取当前目录和阻断原因 |
| `GET /api/schedules` | 只读固定计划、授权有效期、下次 occurrence、最后 trigger 和暂停原因；不访问目标 |
| `PUT /api/schedules/{scheduleId}` | 只保存已登记计划的启停、一个允许场景、星期和北京时间；不立即执行或补跑 |
| `POST /api/runs` | 仅登记 `scenario_id`；单活动运行 |
| `GET /api/runs` | 读取已提交历史并隔离坏证据 |
| `GET /api/runs/{run_id}` | 读取单次脱敏证据 |
| `POST /api/runs/{run_id}/cancel` | 请求取消当前 run |
| `POST / GET /api/acceptance-batches` | 创建或列出 schema v2 固定 18 轨验收批次（7 自动化 + 11 人工/外部）；legacy v1 只读 |
| `GET /api/acceptance-batches/{batch_id}` | 读取批次并重新校验自动化证据 |
| `PUT /api/acceptance-batches/{batch_id}/tracks/{track_id}` | 关联受控 run 或保存人工复核 |

ProofBoard 使用同源相对路径和动态场景，不需要为新场景硬编码任意目标参数。桌面网页端左侧栏使用 hash 导航，一次只显示一个模块；刷新和浏览器历史会恢复模块。`RunComparisonPanel` 在前端对同一 `scenario_id` 的已提交终态历史做派生比较，默认以最新一轮对比上一次，也可切换更早基线；选择只影响当前视图，不写回运行或证据。运行模型同时携带非秘密 provenance 和后端校验的 `evidence_integrity`。

验收批次将 7 条自动化轨道与 11 条人工/外部轨道汇总为 `INCOMPLETE`、`BLOCKED` 或 `READY_FOR_OWNER_REVIEW`。自动证据必须满足场景、终态、完整性、授权窗口和冻结环境，并在读取时重新校验；最后一种状态不是 PASS 或切流授权。批次还可保存受控问题归因、内部缺陷引用，以及设备/模型别名、Revit/Executor 版本、授权状态和最后在线时间组成的脱敏环境档案；不保存完整身份或 Credential。批次状态位于 `runtime_root/acceptance-batches/state.json`，不替代 run 原始证据。

人工轨道的文件记录由 `scripts/New-ManualAcceptanceEvidence.ps1` 单向生成：它不调用目标服务，不修改批次状态，只接受固定字段、schema v2 的 11 条人工轨道、目录允许状态和每轨完整布尔键集合，并把记录原子写入 `runtime/manual-evidence/`。调用者再将 stdout 返回的 `controlled-evidence:<slug>` 作为人工轨道引用提交给批次 API；引用仍需接受 API 的登记状态和授权时间窗校验。`release_deployment` 在这里表示测试机对最终制品、已配置 metadata、安装结果和外部部署行为的复核；`executor_source_commit` / `release_commit` 只是提供方声明的 provenance，测试机未独立验证。

`/api/runs` 使用 `started_at_utc DESC, run_id DESC` 稳定游标，支持场景、UTC 时间、终态和页大小筛选。`runtime_root/history-index.v1.json` 是可重建派生索引；损坏时从原证据回扫，每个返回 run 仍校验 `final.commit` 和 SHA。终态完成后释放内存句柄和锁。容量基准与预算见 [`operations/HISTORY_CAPACITY.md`](./operations/HISTORY_CAPACITY.md)。

调度配置和状态保存在 `runtime_root/schedules/state.json`，追加 occurrence 台账保存在 `runtime_root/schedules/ledger.jsonl`；它们不代替 `runs/<run_id>/` 下的最终证据。配置写入口拒绝任意 Cron、URL、Header、正文、Command ID、场景数组和未知字段，当前只允许 Foundation，保存不等于立即运行。

## 8. 构建和测试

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

& .\scripts\Test-RepositoryHygiene.ps1
& .\scripts\Test-CleanInstallFixture.ps1
& .\scripts\Test-UpdateRollbackFixture.ps1
git diff --check
```

这些命令不启动本机服务、不访问正式目标。具体变更矩阵见 [`TESTING.md`](./TESTING.md)。

## 9. 启动和调试

1. 先检查 `43120`；有监听则核对 PID、路径和命令行。
2. 无监听时从仓库根运行 `Start-CFDServiceBlackbox.ps1`。
3. 读取本机 `/api/status` 和 `/api/scenarios`。
4. 场景阻断先检查 Option/门禁，不读取或输出身份值。
5. 请求不符先对照 `BlackboxCaseCatalog`、Transport 记录器和对应 validator fixture。
6. 证据异常检查同一 run 的 `result.json`、`events.jsonl`、`final.commit`，不得手工修复历史文件。

不要从 `bin/` 直接启动；工作目录会决定本机配置和相对 runtime 归属。未知监听进程不得终止。

## 10. 当前边界和后续轨道

当前 HTTP Runner 不提供：

- 通用 Cron、任意请求计划、超出固定字段/allowlist 的调度编辑、立即执行或外部通知；
- WebSocket 客户端或认证模拟；
- Windows 安装器执行、卸载或回滚检查；
- 真实 Revit/Floating UI 自动化；
- 两台设备编排或网络断开；
- 独立 Revit 业务 Oracle；
- 正常 AI Prompt、模型回复、会话或 Provider 测试。

`scripts/Test-CleanInstallFixture.ps1` 与 `scripts/Test-UpdateRollbackFixture.ps1` 是仅离线的安装清单和更新回滚 fixture；它们只在临时目录中运行，并以 `field_acceptance=NOT_EXECUTED` 标记，不能被当作上述人工/现场轨道的通过证据。`scripts/New-ManualAcceptanceEvidence.ps1` 则只记录已经发生的人工复核检查项，不执行安装、Revit、协议或目标请求，也不会自行产生 PASS；其隔离自测入口是 `scripts/Test-ManualAcceptanceEvidence.ps1`。

这些是完整切流方案的一部分，但必须用人工验收、`cfd-proof-runner` 或另行批准的专用协议工具完成。实现新轨道前先确定协议 schema、身份、设备、模型和证据边界，不能扩展现有接口为任意代理。
