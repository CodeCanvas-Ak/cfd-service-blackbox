# 代码仓库地图

## 1. 项目定位

`cfd-service-blackbox` 包含固定监听 `127.0.0.1:43120` 的 Windows/.NET 8 本机控制面，以及固定监听 `127.0.0.1:43121` 的独立状态门户。控制面把正式服务器切流方案中适合固定 HTTP 自动化的部分转成版本化场景并保存脱敏、不可变证据；门户投影已有结果，并只代理固定的一键测试启动/状态路径。

当前唯一 canonical 正式审计目标是 `http://XZA000766616.lhwork.net/`（默认 HTTP 80）；短主机只存在于冻结历史证据，不用于当前客户端或监测。版本基线为 Revit 2019 / Executor 2.0.6。正式接口权威见唯一方案 [`reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md)。人工安装、代理、真实 Revit UI、WebSocket 认证、SSO/受保护浏览器会话、正常 AI 和独立业务 Oracle 不由无状态 HTTP Runner 单独完成；多设备已从当前单机 Revit 2019 验收范围退休。

客户端 UIA、安装和真实 Revit 操作属于独立的外部验收轨道；本项目不依赖其他 checkout 的源码、解决方案或运行时。

## 2. 目录结构

```text
cfd-service-blackbox/
├─ AGENTS.md                         操作和安全边界
├─ README.md                         安装、构建、启动入口
├─ CONTRIBUTING.md                   Git、CI 和变更规范
├─ VERSION / Directory.Build.props   唯一 SemVer 与 .NET 版本绑定
├─ CHANGELOG.md / SECURITY.md        版本记录与私密安全报告边界
├─ Start-CFDServiceBlackbox.ps1      日常双进程统一启动器
├─ Start-CFDServiceBlackboxBackend.ps1 后台单独启动器
├─ Start-CFDStatusPortal.ps1          只读门户单独启动器
├─ blackbox.config.example.json      fail-closed 配置示例
├─ deploy/iis/                       只读门户 IIS/ARR fail-closed 示例；真实部署值不入库
├─ global.json                       .NET SDK 8.0.423
├─ frontend/                         React/TypeScript/Vite ProofBoard
├─ status-portal/                    独立只读 React/TypeScript/Vite 页面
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
│  ├─ Observability/
│  │  └─ BlackboxMonitorProfiles.cs  唯一 monitor-suite-v1 场景顺序和零重试合同
│  ├─ Models/BlackboxModels.cs       场景 ID、状态、provenance、运行与证据 DTO
│  ├─ Transport/BlackboxTransport.cs 固定 allowlist HTTP 传输
│  ├─ Security/                      本机 Host/写来源防护、路径和秘密脱敏
│  └─ Storage/                       证据存储和公开路径策略
├─ src/CFDServiceBlackbox.StatusPortal/
│  ├─ Program.cs                     43121、固定门户路由和安全响应头
│  ├─ QuickTestProxy.cs               固定一键测试代理和响应脱敏
│  ├─ RunnerSnapshotSource.cs        从 43120 读取固定 GET
│  └─ StatusSnapshotAggregator.cs    七类投影、四态、新鲜度和脱敏
├─ tests/CFDServiceBlackbox.Tests/   xUnit 离线测试
├─ tests/frontend/                   旧静态页面回归
├─ scripts/                          卫生、发布/runtime、受控证据、固定监测与 WebSocket 探测工具
│  ├─ Publish-CFDStatusPortal.ps1    独立 Release 门户包、manifest 与 SHA index
│  ├─ Test-CFDStatusPortalDeployment.ps1  本机/内网只读部署验收
│  └─ Test-StatusPortalDeploymentTools.ps1 离线 fake portal 与工具合同自测
├─ docs/
│  ├─ BLACKBOX.md                    当前自动化契约
│  ├─ TESTING.md                     分轨测试和切流判定
│  ├─ NEXT_SESSION_HANDOFF.md         当前易变状态
│  ├─ REPO_MAP.md                    本文件
│  ├─ operations/                    发布回滚、兼容矩阵、备份恢复和事件 Runbook
│  ├─ security/                      威胁模型
│  ├─ adr/                            架构决策
│  └─ reference/
│     └─ revit-executor-test-plan2.0.md 当前唯一正式方案输入
└─ runtime/                          未跟踪现场证据，禁止清理/提交
```

两个前端的 `node_modules/`、`dist/`，以及 `bin/`、`obj/`、`runtime/` 和本机配置都不提交。构建生成的 `dist` 会复制进各自 ASP.NET Core 输出，不是手工源文件。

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
  -> 固定 automated-suite.v1 / service.blackbox.full-check-suite.v1（完整 62 项公开检查批次，认证浏览器门禁）
  -> DAILY / WEEKDAYS / HOURLY_WEEKDAYS / HOURLY 四种固定 cadence
  -> HOURLY 按 time_local 分钟锚点每天全天执行；其余 cadence 继续检查 09:00–18:00 窗口
  -> 检查最长 7 天独立 UTC 授权和 suite 全部门禁
  -> occurrence 台账声明，防止重启后重复触发
  -> 已有 active run 则跳过，不排队
  -> BlackboxRunManager 创建唯一 run_id
  -> 跟踪同一 run 的终态和 final.commit
  -> 非 PASSED 或证据异常则暂停人工复核
```

停机错过的 occurrence 不补跑，自动重试为 0。调度 trigger 与 run 终态分别建模，调度跳过不等于场景 `BLOCKED`。旧 `weekday.foundation.v2`、`hourly.foundation.v1` 和 `weekday.foundation.v1` 文件只读冻结，不迁移、不覆盖、不继承授权。

固定外部监测不经过调度状态机：

```text
Invoke-CFDBlackboxMonitor.ps1
  -> 读取 /api/monitor-profiles 与 /api/scenarios
  -> 只选择 monitor-suite-v1 的七个固定场景
  -> 每场景 POST /api/runs 并只轮询返回的同一 run_id
  -> 首个非 PASSED / 超时 / 坏证据即停止，提交重试为 0
  -> 六字段摘要原子写入 runtime/monitor-summaries/
```

该摘要目录与 run 证据和 `runtime_root/schedules/` 分开，既不改写 `automated-suite-v1`，也不产生业务 PASS。WebSocket 探测器则直接使用两个固定 authority/path 的独立协议连接，不进入 HTTP Runner 的 `/api/runs` 生命周期。

内网查看和固定一键测试走完全独立的门户链路：

```text
内网浏览器 -> 企业 HTTPS 反向代理 -> 127.0.0.1:43121
  -> GET /api/v1/status-overview、固定 checkKey 详情或一键测试状态
  -> 30 秒缓存的 StatusSnapshotAggregator
  -> loopback GET 读取 43120 的状态、指标、历史和计划
  -> 只返回业务名称、四态、时间、最近五轮和脱敏原因
```

43121 只提供固定 `POST /api/quick-test`、`GET /api/quick-test/status` 和 GUID 运行详情代理，不提供通用控制能力、运行列表、计划/验收写入或 runtime 文件；浏览器不直接访问 43120。完整发布约束见 [`operations/STATUS_PORTAL.md`](./operations/STATUS_PORTAL.md)。

IIS/ARR 示例位于 [`deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example`](../deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example)。它只登记唯一 loopback upstream、固定状态/一键测试 API 形态、七个固定 `checkKey` 和构建静态资源；Host、网段和证书仍由企业部署面提供，未替换占位符时不得启用站点。

## 4. 当前固定场景

| 场景 ID | Case | 作用 |
| --- | --- | --- |
| `service.blackbox.acceptance-suite.v2` | Foundation 兼容 9 + Release 34 + Executor 2 + Command 1，共 46 项 | 冻结兼容形状；认证浏览器轨道；生产无状态 Runner 拒绝创建新 run |
| `service.blackbox.foundation.v3` | PLAN2-7.1，4 项 | canonical Landing、带 no-store/no-cache 的 Floating 与目标 health；不包含短主机、Agent/受保护 API |
| `service.blackbox.release-contract.v1` | P0-06～P0-09 固定映射 | canonical/兼容制品、GET-only、固定拒绝和 production update |
| `service.blackbox.executor-readonly.v3` | P0-10～P0-11 | Revit 2019 / Executor 2.0.6、9 Addin / 66 Command Registry |
| `service.blackbox.command-readonly.v3` | E3 前置、P0-12 | 固定只读执行与新响应 shape |
| `service.blackbox.command-concurrency.v1` | PLAN2-6.5，4 项 | 冻结两个只读 Command、近同时发送、独立 request ID 和终态；可靠服务端时间缺失时不宣称产品侧不重入 |
| `service.blackbox.sse-negative.v2` | P0-14～P0-15 | OPTIONS、空对象、非法 JSON；不发送 Prompt |
| `service.blackbox.ai-command-orchestration.v1` | PLAN2-6.4/9.1 | 固定 AI SSE 工具编排两个只读 Command；会话持久化/恢复转认证浏览器人工轨道 |
| `service.blackbox.revit-command-skill-package.v1` | P0-20，14 项 | canonical 20160 字节 ZIP/安全头/内容，非 GET 405，旧 static 别名全方法 404 |
| `service.blackbox.agent-command-surface.v1` | PLAN2-6.3/9.1，5 项 | 非法 JSON、command list/schema、兼容页 POST 与未知文件拒绝；受保护 Agent 调用只允许认证浏览器轨道 |

Registry 共 12 个场景。`acceptance-suite.v2` 与 schema v2 验收批次保留旧形状用于历史读取，但 suite 与 Executor、Command、SSE、AI、Agent 场景均标记为 `AUTHENTICATED_BROWSER`；认证摘要可用时，RunManager/Executor 将受保护 `/api/*` 请求路由到 Playwright Session bridge，公开 landing/download 仍走无状态 HTTP；认证缺失时保持双层阻断并零目标请求。ProofBoard 仍显示历史结果和轨道归属。完整请求和断言见 [`BLACKBOX.md`](./BLACKBOX.md)。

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
| `Scheduling/` | 完整 62 项 suite、四种固定 cadence、授权与台账；认证 Session 门禁下零 run | `/api/schedules`、`runtime_root/schedules/` |
| `Observability/BlackboxMonitorProfiles.cs` | 只登记 `monitor-suite-v1`、七场景顺序、失败阶段、零重试/首错停止 | `/api/monitor-profiles` |
| `scripts/Invoke-CFDBlackboxMonitor.ps1` | 固定 profile 的本机公开/无状态 Runner 编排与六字段脱敏摘要；受保护场景在目标 run 前返回 `Not configured` | `runtime/monitor-summaries/` |
| `scripts/Invoke-CFDAuthenticatedMonitor.mjs` | 固定正式 authority 的 Playwright persistent-context SSO/Session 与无工具文字 AI 监测；真实操作 Floating UI 的门禁、输入、回复和会话历史；未启用、未授权或明确延期时零目标请求 | `Test-CFDAuthenticatedMonitor.ps1` 离线 fail-closed UI fixture 自测 |
| `scripts/Invoke-CFDWebSocketProbe.ps1` | canonical FQDN、两个固定 WebSocket endpoint 的升级/认证/关闭/事件/隔离探测 | `Test-CFDWebSocketProbe.ps1` 假传输 fixture |
| `scripts/New-ManualAcceptanceEvidence.ps1` | 校验批次/11 条人工轨道/目录状态/复核人/UTC 和每轨固定布尔项，原子写入忽略目录 | `runtime/manual-evidence/<batch_id>/<slug>.json`、`controlled-evidence:<slug>` |
| `scripts/Set-LocalTestDeviceIdentity.ps1` | 从批准的 per-user Revit 2019 身份文件同步本地测试身份；固定路径、原子写、stdout 不回显身份 | 已忽略的 `blackbox.config.local.json` |
| `scripts/Test-ManualAcceptanceEvidence.ps1` | 用唯一测试批次验证 11 条人工轨道及 fail-closed 分支 | 结束时只删除自己创建的忽略目录，不碰既有现场证据 |
| `frontend/` | 动态读取场景、状态和历史；展示并编辑受控计划，展示固定主线 suite、按轨道结果和每场景最近结果；不构造目标请求 | `src/api/`、`src/features/schedules/`、`src/features/scenarios/`、`src/features/runs/` |
| `CFDServiceBlackbox.StatusPortal/` | 固定读取控制面 GET，聚合七类历史结果并附带认证浏览器脱敏投影 | `/api/v1/status-overview`、`/api/v1/checks/{checkKey}` |
| `status-portal/` | 只读总览、认证浏览器状态、最近五轮和脱敏步骤详情；无 mutation | `src/api.ts`、`src/App.tsx` |

## 6. 配置

当前示例键：

- `server_url`：只接受 `http://127.0.0.1:43120`；
- `blackbox_enabled`：默认 false；
- `target_service_base_url`：源码默认空，授权配置只接受新入口；
- `test_device_id`：专用测试身份，永不写入公开证据；
- `allow_executor_observation`；
- `allow_command_tests`；
- `allow_sse_negative_tests`；
- `allow_ai_command_orchestration`、`ai_orchestration_second_command_id`：固定 AI 编排门禁和第二个批准只读 Command；
- `expected_revit_version`：默认 `2019`；
- `expected_executor_version`：默认 `2.0.6`；
- `expected_setup_*`、`expected_update_*`：未跟踪 release metadata，完整摘要不进入公开状态或证据；
- `skill_package_path`、`expected_skill_package_file_name`、`expected_skill_package_content_type`、`expected_skill_package_size_bytes`、`expected_skill_package_sha256`：canonical 路径、文件名、`application/zip`、20160 字节和受控摘要必须全部匹配；
- `request_timeout_seconds`、`agent_state_timeout_seconds`；
- `max_response_bytes`；
- `runtime_root`：只能位于仓库内容根内。
- `schedule_time_local`、`schedule_window_start_local`、`schedule_window_end_local`：默认 `10:00`、`09:00`、`18:00`，时区固定 `Asia/Shanghai`；前者只是首次初始化时间，也是小时 cadence 的分钟锚点；工作窗口继续约束 `DAILY`、`WEEKDAYS` 和 `HOURLY_WEEKDAYS`，不约束 `HOURLY`。
- v3 计划首次初始化为 `cadence=HOURLY`、`enabled=false`；cadence、开关和独立授权由固定计划 API 保存到 `state-v3.json`；授权引用立即指纹化，原文不返回、不持久化；旧配置中的 plan、weekdays、开关和授权不流入 v3。
- `local_availability_monitor_enabled`：默认 false；启用后只记录本机健康摘要，不创建 run 或访问正式目标；
- `local_availability_monitor_interval_seconds`：默认 900（15 分钟），限制在 60～86400 秒。

根目录本机配置若存在也不得读取、回显、删除或擅自改写。当前是否授权只以本次 `/api/status` 实测和任务授权为准，不从旧 handoff 推断。

## 7. 本机 API

| API | 行为 |
| --- | --- |
| `GET /api/status` | 当前本机服务、门禁、版本和 active run 摘要；不访问目标 |
| `GET /api/auth-monitor/status` | 严格读取 `runtime/auth-monitor/status.json` 并返回认证浏览器轨道脱敏投影；不读取 Profile、不触发监测或目标请求 |
| `GET /api/scenarios` | 动态读取当前目录和阻断原因 |
| `GET /api/monitor-profiles` | 只读唯一 `monitor-suite-v1`、固定场景/失败阶段和禁止任意调度声明；不创建 run |
| `GET /api/schedules` | 只读固定计划、授权有效期、下次 occurrence、最后 trigger 和暂停原因；不访问目标 |
| `PUT /api/schedules/{scheduleId}` | 只保存已登记计划的启停、cadence、北京时间和可选的最长 7 天独立授权；不立即执行或补跑 |
| `GET /api/schedules/{scheduleId}/occurrences?limit=20` | 倒序读取最近 occurrence，默认 20、最大 100；关联脱敏 trigger/run 摘要 |
| `DELETE /api/schedules/{scheduleId}/authorization` | 撤销独立调度授权，阻止未来触发；不删台账、不默认取消已启动 run |
| `POST /api/schedules/{scheduleId}/resume` | 有效授权、无活动 run 且最近 run 已有提交终态证据时解除暂停；不立即运行或补跑 |
| `POST /api/runs` | 仅登记 `scenario_id`；单活动运行 |
| `GET /api/runs` | 读取已提交历史并隔离坏证据 |
| `GET /api/runs/{run_id}` | 读取单次脱敏证据 |
| `POST /api/runs/{run_id}/cancel` | 请求取消当前 run |
| `POST / GET /api/acceptance-batches` | 创建或列出 schema v2 固定 18 轨验收批次（7 自动化 + 11 人工/外部）；legacy v1 只读 |
| `GET /api/acceptance-batches/{batch_id}` | 读取批次并重新校验自动化证据 |
| `PUT /api/acceptance-batches/{batch_id}/tracks/{track_id}` | 关联受控 run 或保存人工复核 |

ProofBoard 使用同源相对路径和动态场景，不需要为新场景硬编码任意目标参数。质量总览的 `AuthenticatedMonitorStatus` 只读认证摘要，显示 `Not configured`、`Re-authentication required`、`Pass`、`Fail` 等结果以及未登录门禁、认证后 Floating、Profile、Session、脱敏 `/api/me` 和固定文字 AI/SSE/会话恢复布尔状态；它没有登录、Prompt、API key 或启动监测控件。桌面网页端左侧栏使用 hash 导航，一次只显示一个模块；刷新和浏览器历史会恢复模块。`RunComparisonPanel` 在前端对同一 `scenario_id` 的已提交终态历史做派生比较，默认以最新一轮对比上一次，也可切换更早基线；选择只影响当前视图，不写回运行或证据。运行模型同时携带非秘密 provenance 和后端校验的 `evidence_integrity`。

验收批次将 7 条自动化轨道与 11 条人工/外部轨道汇总为 `INCOMPLETE`、`BLOCKED` 或 `READY_FOR_OWNER_REVIEW`。自动证据必须满足场景、终态、完整性、授权窗口和冻结环境，并在读取时重新校验；最后一种状态不是 PASS 或切流授权。批次还可保存受控问题归因、内部缺陷引用，以及设备/模型别名、Revit/Executor 版本、授权状态和最后在线时间组成的脱敏环境档案；不保存完整身份或 Credential。批次状态位于 `runtime_root/acceptance-batches/state.json`，不替代 run 原始证据。

人工轨道的文件记录由 `scripts/New-ManualAcceptanceEvidence.ps1` 单向生成：它不调用目标服务，不修改批次状态，只接受固定字段、schema v2 的 11 条人工轨道、目录允许状态和每轨完整布尔键集合，并把记录原子写入 `runtime/manual-evidence/`。调用者再将 stdout 返回的 `controlled-evidence:<slug>` 作为人工轨道引用提交给批次 API；引用仍需接受 API 的登记状态和授权时间窗校验。`release_deployment` 在这里表示测试机对最终制品、已配置 metadata、安装结果和外部部署行为的复核；`executor_source_commit` / `release_commit` 只是提供方声明的 provenance，测试机未独立验证。

`/api/runs` 使用 `started_at_utc DESC, run_id DESC` 稳定游标，支持场景、UTC 时间、终态和页大小筛选。`runtime_root/history-index.v1.json` 是可重建派生索引；损坏时从原证据回扫，每个返回 run 仍校验 `final.commit` 和 SHA。终态完成后释放内存句柄和锁。容量基准与预算见 [`operations/HISTORY_CAPACITY.md`](./operations/HISTORY_CAPACITY.md)。

新调度配置和状态保存在 `runtime_root/schedules/state-v3.json`，追加 occurrence 台账保存在 `runtime_root/schedules/ledger-v3.jsonl`；它们不代替 `runs/<run_id>/` 下的最终证据。旧 v2/v1 状态与 ledger 保持原文件只读。配置写入口拒绝任意 Cron、URL、Header、正文、Command ID、场景 ID/数组和未知字段；完整 62 项 suite 要求认证浏览器 Session，因此生产调度在创建 run 前 fail-closed。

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
& .\scripts\Test-CFDBlackboxMonitor.ps1
& .\scripts\Test-CFDAuthenticatedMonitor.ps1
& .\scripts\Test-CFDWebSocketProbe.ps1
git diff --check
```

这些命令不启动本机服务、不访问正式目标。具体变更矩阵见 [`TESTING.md`](./TESTING.md)。

## 9. 启动和调试

1. 先检查 `43120` 和 `43121`；有监听则核对 PID、路径和命令行。
2. 从仓库根运行 `Start-CFDServiceBlackbox.ps1`，按后台后门户的顺序启动或安全复用两个进程。
3. 读取本机 43120 的 `/api/status`、`/api/scenarios` 和 43121 的 `/api/v1/status-overview`。
4. 场景阻断先检查 Option/门禁，不读取或输出身份值。
5. 请求不符先对照 `BlackboxCaseCatalog`、Transport 记录器和对应 validator fixture。
6. 证据异常检查同一 run 的 `result.json`、`events.jsonl`、`final.commit`，不得手工修复历史文件。

不要从 `bin/` 直接启动；工作目录会决定本机配置和相对 runtime 归属。未知监听进程不得终止。

## 10. 当前边界和后续轨道

当前 HTTP Runner 不提供：

- 通用 Cron、任意请求计划、超出固定字段/allowlist 的调度编辑、立即执行或外部通知；
- 内建 WebSocket 场景、Credential 管理或现场认证结论；仓库只有两个固定 endpoint 的独立探测脚本，尚未形成现场执行证据；
- Windows 安装器执行、卸载或回滚检查；
- 真实 Revit/Floating UI 自动化；
- 受控网络断开/恢复；
- 独立 Revit 业务 Oracle；
- 调用者自定义 AI Prompt、通用模型质量或 Provider 测试；v1/v2 只发送代码登记的固定两 Command 测试消息。

`scripts/Test-CleanInstallFixture.ps1` 与 `scripts/Test-UpdateRollbackFixture.ps1` 是仅离线的安装清单和更新回滚 fixture；它们只在临时目录中运行，并以 `field_acceptance=NOT_EXECUTED` 标记，不能被当作上述人工/现场轨道的通过证据。`scripts/New-ManualAcceptanceEvidence.ps1` 则只记录已经发生的人工复核检查项，不执行安装、Revit、协议或目标请求，也不会自行产生 PASS；其隔离自测入口是 `scripts/Test-ManualAcceptanceEvidence.ps1`。

这些是完整切流方案的一部分，但必须用人工验收、真实 Executor 或专用协议工具完成。实现新轨道前先确定协议 schema、身份、设备、模型和证据边界，不能扩展现有接口为任意代理。
