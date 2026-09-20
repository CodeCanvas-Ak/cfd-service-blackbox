# CFD Service Blackbox

这是独立的 Windows/.NET 8 本机黑盒与证据服务。ProofBoard 控制面固定监听 `127.0.0.1:43120`；独立的内网状态门户固定监听 `127.0.0.1:43121`，只能由同机企业反向代理发布，并仅提供固定的一键测试代理。项目承担 Revit Executor 正式服务器切流验收中的固定 HTTP 自动化，但状态门户、客户端安装、真实 Revit UI、WebSocket 协议、断线恢复或独立业务 Oracle 都不能单独替代完整验收。当前正式范围为单机 Revit 2019，多设备已从必需验收轨道退休。

当前唯一 canonical 正式入口是 `http://XZA000766616.lhwork.net/`，使用默认 HTTP 80；短主机、IP 和历史端口不进入当前客户端或监测配置。目标版本为 Autodesk Revit 2019、Executor 2.0.6。正式接口与总标准见唯一方案 [`docs/reference/revit-executor-test-plan2.0.md`](./docs/reference/revit-executor-test-plan2.0.md)，Runner 固定契约见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。无状态 HTTP Runner 仅覆盖公开入口/下载和本机固定契约，受保护 API 必须转到持久浏览器会话轨道；项目所有者的持续执行授权与仍保留的硬边界见 [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)。

项目默认 fail-closed：源码默认目标为空且 `blackbox_enabled=false`；未获得本次授权、未配置精确目标或缺少专用测试设备身份时，只返回 `BLOCKED`，不会访问正式服务器。

## 当前固定场景

当前场景 Registry 共登记 12 个版本化场景。`service.blackbox.acceptance-suite.v2` 保留固定 46 项历史兼容形状；新增 `service.blackbox.full-check-suite.v1` 将八项公开检查统一到同一 `run_id`，整体标记为 `AUTHENTICATED_BROWSER`。公开 `service.blackbox.foundation.v3` 已独立收敛为 4 项，不再把短主机或受保护 API 混入公开轨道。schema v2 验收批次仍兼容 7 条自动化轨道和 11 条人工/外部轨道，其中受保护轨道拒绝关联历史无状态 run。

- `service.blackbox.acceptance-suite.v2`：固定 46 项历史兼容合同（Foundation 兼容 9 + Release 34 + Executor 2 + Command 1）；仅供轨道展示、历史证据读取和离线验证器 fixture，不由生产无状态 Runner 执行。
- `service.blackbox.full-check-suite.v1`：完整 62 项公开检查批次，在同一 `run_id` 内覆盖主线、AI 连通性、技能包和 AI 编排；定时计划与“一并检查”均使用此场景。

“检查场景”页面会把该冻结 suite 和全部受保护场景显示为“持久浏览器认证轨道 / 当前不可运行”，不会提交无状态 run；仍可单独运行已启用的公开场景。
- `service.blackbox.foundation.v3`：4 项公开 canonical Landing、Floating、目标 live/ready 契约；Floating 还校验 `no-store/no-cache`，不再包含短主机、Agent、未知受保护 API 或登录态断言。
- `service.blackbox.release-contract.v1`：canonical/兼容 Setup、Update ZIP、GET-only、固定拒绝和 production update API；制品只做流式观察，不保存正文或完整摘要。
- `service.blackbox.executor-readonly.v3`：Revit 2019、Executor 2.0.6、9 Addin / 66 Command 和 `software=Revit` 在线 Registry。
- `service.blackbox.command-readonly.v3`：紧邻 Executor/Registry 前置和固定 `GetCurrentDocumentInfoCommand` 只读执行；需要独立 Oracle 才能判定业务正确。
- `service.blackbox.command-concurrency.v1`：冻结两个已批准只读 Command 后近同时提交，分别校验独立 `request_id`、成功终态和结果隔离；没有可靠服务端执行时间字段时，不把它写成产品侧“不重入 Revit”的证明。
- `service.blackbox.sse-negative.v2`：OPTIONS、空对象、非法 JSON；不发送真实 Prompt。
- `service.blackbox.ai-command-orchestration.v1`：验证固定对话按顺序调用两个登记的只读 Command；会话持久化/恢复不纳入自动化子步骤，改由认证浏览器人工轨道复核。
- `service.blackbox.revit-command-skill-package.v1`：只允许 `/revit-command-template.zip`，固定 20160 字节、文件名、`application/zip`、受控 SHA-256、ZIP 模板/README、安全头和方法矩阵；旧 `/static/revit-command-template.zip` 所有方法必须为 404。
- `service.blackbox.agent-command-surface.v1`：固定覆盖 Agent action 非法 JSON、`command/list`、`command/schema`、兼容下载页 POST 405 和兼容 Setup 未知文件名 404。

旧 Foundation v1/v2、Executor/Command v2、SSE v1 与主线 suite v1 只保留在历史证据中，不再登记为新运行。历史结果不能外推为 2.0.6/default-80 契约 PASS。

正式方案公开入口阶段的落地边界：PLAN2-7.1 已由 `foundation.v3` 固定 HTTP 场景覆盖，Setup/Update 与方法矩阵由 `release-contract.v1` 覆盖；两者都必须在配置批准目标和 release metadata 后才可形成现场证据。2.0.6 干净安装、首次 Revit 启动与 enrollment 不由本机 HTTP Runner 执行，`scripts/Test-CleanInstallFixture.ps1` 只验证脱敏离线清单，真实安装必须在 Revit 2019 + WebView2 隔离设备上人工复核。公开 Runner 的本地 `PASSED`、服务 `READY`、下载响应或离线 fixture 均不等于正式服务器切流 PASS。

后续可离线验证的更新门禁位于 `scripts/Test-UpdateRollbackFixture.ps1`：它仅使用 `%TEMP%` 合成目录覆盖 2.0.6→2.0.7 的版本发现、摘要/大小、pending/partial/staging 生命周期和更新失败回滚，并确保缺失/额外 payload、路径安全、旧文件与用户数据保留。脚本输出 `field_acceptance=NOT_EXECUTED`；真实代理绕过、WebSocket、正常 AI SSE、退出恢复、安装器和正式部署仍不在本机 Runner 范围内。

## 固定外部监测与 WebSocket 探测

`GET /api/monitor-profiles` 只公开一个代码登记 profile：`monitor-suite-v1`。`scripts/Invoke-CFDBlackboxMonitor.ps1` 按 Foundation → Release 下载合同 → Agent/Command surface → Executor/Registry → Command concurrency → AI 编排 → 技能包共七个场景严格串行运行；遇到第一个非 `PASSED` 或证据不完整即停止，提交重试为 0，也不接受任意场景数组、Cron、间隔或立即执行参数。脚本先逐字段校验服务端 profile，随后用固定 Header 将子 run 标为 `MONITOR` 并关联本次 profile/请求编号。文本和 JSON 都只含“监测名称、结果、UTC 时间、请求编号、失败阶段、脱敏摘要”六个字段；摘要原子写入已忽略的 `runtime/monitor-summaries/`，与 `runtime/blackbox-runs/` 分开。该请求编号不是可用于替代现场证据的 `run_id`；监测摘要也不是业务 PASS。

`scripts/Invoke-CFDWebSocketProbe.ps1` 是独立的固定协议探测器，只能使用 canonical FQDN 与 `/ws/executor/`、`/ws/client/`。它可记录升级、受控认证、协议版本、关闭码/类别、服务端错误码、online/offline/reconnect 事件顺序、重复会话和状态串用结论；认证 JSON 只允许放在已忽略的 `runtime/websocket-auth/`，正文只在内存读取且发送受超时约束，不写入输出。认证通过但未观察到安全协议版本仍判定失败。当前实现和离线假传输自测不等于已经执行现场 WebSocket 认证或恢复验收。

## 离线构建与测试

从项目根目录执行：

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'

npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend
npm run test:e2e --prefix .\frontend

npm ci --prefix .\status-portal
npm run typecheck --prefix .\status-portal
npm run lint --prefix .\status-portal
npm run test --prefix .\status-portal
npm run build --prefix .\status-portal

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore

& .\scripts\Test-CFDBlackboxMonitor.ps1
& .\scripts\Test-CFDAuthenticatedMonitor.ps1
& .\scripts\Test-CFDWebSocketProbe.ps1
```

认证浏览器监测默认关闭。准备好测试人员本人持久 Profile 后，可在 `frontend/` 下设置 `CFD_FORMAL_AUTH_MONITOR_ENABLED=1`、`CFD_FORMAL_AUTH_MONITOR_DECISION=AUTHORIZED` 和绝对路径 `CFD_MONITOR_PROFILE_DIR`，再运行 `npm run monitor:auth`；未启用返回 `Not configured`，决策为 `NOT_AUTHORIZED` 或 `DEFERRED_BY_DESIGN` 时分别返回对应结论，三者均不会访问目标。命令固定使用不继承系统代理的内网直连浏览器上下文，在真实 Floating UI 中检查完整未登录门禁、认证后主界面、固定文字输入/回复渲染并从 UI 历史恢复会话，再以原子方式更新 `runtime/auth-monitor/status.json` 的严格脱敏摘要；本机只读 API、ProofBoard 和 43121 状态门户只读取该摘要，不会从页面启动监测。两套页面均显示未登录门禁、认证后 Floating、Profile/Session、脱敏 `/api/me`、固定文字 AI/SSE、工具调用、无需用户输入 Provider/Model/API key 和会话恢复结果，不显示 Cookie、Token、Prompt、回复或 conversation ID。

前端源码位于 `frontend/`，使用 React、TypeScript 和 Vite。ProofBoard 按桌面网页端工作台组织，左侧栏依次通过 `#overview`、`#scenarios`、`#schedules`、`#runs`、`#comparison`、`#evidence` 切换模块；一次只显示一个模块，刷新和浏览器前进/后退会恢复当前模块。旧 `#acceptance` 书签会转到“证据索引”；人工验收材料作为按需展开的证据工作区，不再单独占用主导航。生产构建输出 `frontend/dist/`，由 ASP.NET Core 项目复制到输出目录的 `wwwroot/`；`node_modules/`、`dist/`、`bin/`、`obj/` 均不得提交。

这些命令只做离线质量验证，不启动服务、不创建 run、不访问正式入口，也不构成现场 PASS。

`status-portal/` 是独立的 React 构建，`src/CFDServiceBlackbox.StatusPortal/` 是独立的 43121 状态投影进程。它从同一份后台运行历史投影最近一次 `automated-suite-v1` 定时验收结果，并按登记映射回填七类细分状态；`monitor-suite-v1` 优先，未覆盖的细分再补充后台最近可验证场景结果，认证浏览器脱敏摘要仍以独立面板显示。页面只提供固定的一键测试，不接受任意场景、地址、Header 或正文；刷新只恢复状态和冷却，不会重复启动。`scripts/Publish-CFDStatusPortal.ps1` 生成不含控制面 apphost 的独立候选/正式包，`scripts/Test-CFDStatusPortalDeployment.ps1` 从本机或批准的内网机器验证公共 DTO、固定一键测试路径、其他写方法拒绝、敏感字段和端口隔离。部署、反向代理白名单和状态口径见 [`docs/operations/STATUS_PORTAL.md`](./docs/operations/STATUS_PORTAL.md)。

## 默认安全态启动

日常从根目录运行统一启动器，它会依次启动或安全复用 `43120` 后台和 `43121` 状态门户。启动前先检查两个端口；已有监听时必须核对 PID、可执行路径和命令行，未知进程不得终止，本项目已有健康进程不得重复启动。需要仅调试后台时，才单独运行 `Start-CFDServiceBlackboxBackend.ps1`。

如果要运行受保护的认证浏览器场景，请在启动后台时显式传入与认证监测相同的绝对 Profile 路径：

```powershell
& .\Start-CFDServiceBlackbox.ps1 -AuthenticatedBrowserProfileDir 'C:\Users\<user>\AppData\Local\CFDServiceBlackbox\AuthMonitorProfile'
```

统一启动器会把路径传给 43120 子进程；若后台已在运行且属于本项目，会安全重启一次以刷新进程环境。路径只用于本机进程继承，不写入 API、日志或证据。

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120,43121 -State Listen -ErrorAction SilentlyContinue
.\Start-CFDServiceBlackbox.ps1
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43121/api/v1/status-overview
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
Invoke-RestMethod http://127.0.0.1:43120/health/live
Invoke-RestMethod http://127.0.0.1:43120/health/ready
Invoke-RestMethod http://127.0.0.1:43120/api/v1/contracts
```

首页 `http://127.0.0.1:43120/` 默认只读取本机状态、固定场景、调度摘要、人工验收材料摘要和历史。回归对比区会从同一 `scenario_id` 的已提交终态历史中选择最新结果和一条旧基线，展示趋势、结论/耗时、证据完整性和步骤变化。每个新 run 冻结非秘密 contract/provenance；只有用户明确点击已登记场景后，才会向本机 `/api/runs` 提交固定 `scenario_id`。主线项目数和分组来自后端场景目录，不接受客户端场景数组或目标参数。`GET /api/schedules` 只读取调度状态；页面保存计划只更新未来配置，不立即触发目标请求或创建 `run_id`。

“证据索引”中的“人工验收材料”工作区汇总 7 条自动化轨道和 11 条独立人工/外部轨道（共 18 条），日常运行与回归不需要进入该工作区。自动化关联要求同场景终态、已校验最终证据、批次授权时间窗和冻结环境一致；读取批次时会重新验证已关联证据。人工检查可用 `scripts/New-ManualAcceptanceEvidence.ps1` 按轨道固定布尔 `Checklist` 写入已忽略的 `runtime/manual-evidence/<batch_id>/`；脚本只返回 `controlled-evidence:<slug>` 引用，不接收自由文本或秘密，也不自行判定 PASS。`release_deployment` 复核测试机可见的最终制品、已配置 metadata、安装结果和外部部署行为；现有 `executor_source_commit` / `release_commit` 只保留为提供方声明的 provenance，测试机未独立验证。`READY_FOR_OWNER_REVIEW` 只表示材料齐备、等待所有者复核，不是整体 PASS，也不是正式服务器切流授权。

公开合同路径为 `/api/v1`，现有 `/api` 是兼容别名；OpenAPI、JSON Schema 和固定场景 Registry 可从本机合同端点读取。写操作还要求 10 分钟本机会话能力，浏览器首页自动取得 HttpOnly cookie；CLI 可先 GET `/api/control-capability` 并复用返回 cookie。能力不会进入 URL、证据或日志。历史接口支持稳定游标及场景、UTC 时间、终态筛选；前端分页显式加载后续结果。`/health/live`、`/health/ready` 和 `/api/metrics` 只说明本机运行条件，不证明正式目标通过。

## 本机配置

只有在具体现场轨道获得授权后，才复制示例：

```powershell
Copy-Item .\blackbox.config.example.json .\blackbox.config.local.json
```

`blackbox.config.local.json` 和 `runtime/` 已被 Git 忽略，不得提交、回显或清理。配置变化后必须重启已确认属于本项目的进程，再读取 `/api/status` 和 `/api/scenarios`。

完成 Revit 2019 per-user 干净安装并生成新身份后，可运行 `scripts/Set-LocalTestDeviceIdentity.ps1`，将固定身份文件安全同步到本地黑盒配置。脚本只接受批准的固定路径并原子替换已忽略配置，stdout 不输出设备身份；同步后仍必须按监听归属规则重启本项目服务。

示例字段：

- `target_service_base_url`：只允许当前批准入口；
- `test_device_id`：合法专用测试设备身份，仅用于出站请求；
- `allow_executor_observation`：Executor/Registry 观察门禁；
- `allow_command_tests`：固定只读 Command 门禁；
- `allow_sse_negative_tests`：无 Prompt SSE 负例门禁；
- `allow_ai_command_orchestration`、`ai_orchestration_second_command_id`：固定 AI 两 Command 编排门禁与第二个已批准只读 Command；
- `skill_package_path`、`expected_skill_package_*`：必须登记 canonical 路径、固定文件名/类型/20160 字节和受控 SHA-256；
- `expected_revit_version`、`expected_executor_version`：当前版本断言；
- `schedule_time_local`、`schedule_window_start_local`、`schedule_window_end_local`：v3 计划首次初始时间、小时 cadence 的分钟锚点和原有 cadence 的固定工作窗口；计划开关、cadence 和独立授权由固定 API 写入独立 v3 状态；
- `local_availability_monitor_enabled`、`local_availability_monitor_interval_seconds`：默认关闭的本机可用性观察。

## 受控定时计划

定时配置仍只引用固定 `automated-suite-v1` / `automated-suite.v1` 与登记的完整检查 suite `service.blackbox.full-check-suite.v1`，不是通用 Cron 或任意请求编排器。完整 suite 在一个 `run_id` 内串行覆盖八项公开检查，要求真实浏览器 Session；历史 46 项主线 suite 与旧计划/ledger 继续只读保留。

新 v3 计划首次以 `cadence=HOURLY`、`enabled=false` 初始化；旧配置中的 plan、weekdays、开关和授权不会流入 v3。即使服务器在线，也只有在以下条件同时满足时才允许创建新的唯一 `run_id`：

- 计划 ID、cadence 和北京时间合法；`DAILY`、`WEEKDAYS`、`HOURLY_WEEKDAYS` 还要求 `09:00–18:00` 窗口合法；
- 正式目标、专用设备身份、release metadata、Executor 只读观察和 Command 门禁已满足；
- 独立授权引用非空，UTC 起始早于结束，区间最长不超过 7 天；这是上限，不是默认授权时长；
- 当前 occurrence 位于 UTC 授权有效期内；原有三种 cadence 还必须位于固定工作窗口内。

计划只提供 `DAILY`、`WEEKDAYS`、`HOURLY_WEEKDAYS` 和 `HOURLY` 四种固定 cadence。新增 `HOURLY` 在周末和工作日均全天执行，以 `time_local` 的分钟位为锚点每 60 分钟形成一次 occurrence，不受 `09:00–18:00` 工作窗口限制；它不是任意 interval。固定计划串行、自动重试为 0。已有活动 run 时本次 occurrence 直接跳过，不排队；服务停机期间错过的 occurrence 不补跑。任一被调度运行不是 `PASSED`，或其最终证据缺失、校验失败，计划都会暂停等待人工复核。调度触发状态（例如已启动、跳过或暂停）与 `PASSED / FAILED / BLOCKED / INCONCLUSIVE / ERROR` 运行状态分离，跳过不等于运行失败。

调度配置、游标、最后触发摘要和防重复台账保存在 `runtime_root/schedules/`，与每个 run 的证据目录分开且默认不提交。ProofBoard 可显式保存启停、cadence、北京时间和最长 7 天独立授权；保存不会立即执行、补跑已到时 occurrence 或写运行台账。`GET /api/schedules/{scheduleId}/occurrences?limit=20` 默认返回最近 20 条、最大 100 条 trigger/run 脱敏摘要；`DELETE /api/schedules/{scheduleId}/authorization` 会关闭计划并撤销未来调度授权，但不默认取消已启动 run；`POST /api/schedules/{scheduleId}/resume` 只在授权有效、无活动 run 且最近 run 已有提交终态证据时解除暂停，不立即运行或补跑；后续 occurrence 仍会重新检查全部执行门禁。接口不接受任意 Cron、自定义间隔、URL、Header、正文、Command ID、场景 ID/数组或授权材料正文，也不提供“立即运行”。

本机可用性监控是另一条独立的本地观察链路。`local_availability_monitor_enabled=false` 默认关闭；启用后默认每 `900` 秒（15 分钟）读取本机 liveness/readiness/status，并把脱敏摘要写入 `runtime/availability-monitor/`（与 `runtime/blackbox-runs/` 并列）。它不访问正式目标、不创建黑盒 run、不写入 `PASSED` 或切流证据。需要更高频率时只能在 `60–86400` 秒范围内配置，并仍应由负责人确认本机资源和告警策略。

历史 46 项 suite 的旧 `PASSED` 只代表对应旧 `run_id`，不证明当前 Django Session 或正式现场；新结论必须来自公开无状态轨道与受保护浏览器/人工轨道各自的新证据。

## 版本、发布与 runtime 生命周期

[`VERSION`](./VERSION) 是唯一产品 SemVer 来源，前后端随同一 Runner 包交付。内部候选/正式发布、SHA-256 制品清单、升级和回滚见 [`docs/operations/RELEASE.md`](./docs/operations/RELEASE.md)；runtime 保留、批准备份、独立校验和默认 dry-run 恢复见 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./docs/operations/RUNTIME_BACKUP_RESTORE.md)；依赖清单、SBOM、高危门禁和例外见 [`docs/security/SUPPLY_CHAIN.md`](./docs/security/SUPPLY_CHAIN.md)。发布和恢复都不会自动授权正式目标访问，也不能形成现场 PASS。

安全问题不得公开报告；当前企业私密报告渠道仍是明确 TODO，边界与临时升级方式见 [`SECURITY.md`](./SECURITY.md)，处置和威胁登记见 [`docs/operations/INCIDENT_RESPONSE.md`](./docs/operations/INCIDENT_RESPONSE.md) 与 [`docs/security/THREAT_MODEL.md`](./docs/security/THREAT_MODEL.md)。

## 阅读路线

1. [`AGENTS.md`](./AGENTS.md)：现场保护、当前目标和安全边界。
2. [`docs/reference/revit-executor-test-plan2.0.md`](./docs/reference/revit-executor-test-plan2.0.md)：当前正式接口、限制和切流标准。
3. [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)：当前迁移状态和未完成事项。
4. [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)：固定场景、请求、断言和证据契约。
5. [`docs/TESTING.md`](./docs/TESTING.md)：离线质量门、分轨现场验收和切流判定。
6. [`docs/REPO_MAP.md`](./docs/REPO_MAP.md)：代码入口、模块和调试路线。
7. [`CONTRIBUTING.md`](./CONTRIBUTING.md)：分支、提交、CI 和 PR 规范。

唯一批准远端是私有 [`CodeCanvas-Ak/cfd-service-blackbox`](https://github.com/CodeCanvas-Ak/cfd-service-blackbox)。未经明确授权，不新增/替换 remote、不改公开性、不 fork、不 force-push、不删除远端内容。
