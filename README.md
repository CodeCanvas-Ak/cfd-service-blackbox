# CFD Service Blackbox

这是独立的 Windows/.NET 8 本机黑盒与证据服务，监听 `127.0.0.1:43120`。它承担 Revit Executor 正式服务器切流验收中的固定 HTTP 自动化，不单独替代客户端安装、真实 Revit UI、WebSocket 协议、多设备、断线恢复或独立业务 Oracle。

当前正式审计入口是 `http://XZA000766616.lhwork.net/`，产品短主机入口是 `http://XZA000766616/`，均使用默认 HTTP 80；目标版本为 Autodesk Revit 2019、Executor 2.0.6。正式接口与总标准见 [`docs/reference/revit-executor-test-plan.md`](./docs/reference/revit-executor-test-plan.md)，Runner 固定契约见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。文档中的步骤不自动授权正式联网、安装、Command、AI、代理或协议测试。

项目默认 fail-closed：源码默认目标为空且 `blackbox_enabled=false`；未获得本次授权、未配置精确目标或缺少专用测试设备身份时，只返回 `BLOCKED`，不会访问正式服务器。

## 当前固定场景

- `service.blackbox.acceptance-suite.v2`：一键主线验收；在同一 `run_id` 下依次执行 Foundation、发布契约、Executor/Registry 和固定只读 Command。请求数由后端登记场景派生，不接受客户端场景数组；SSE 仍保持独立授权。
- `service.blackbox.foundation.v3`：固定 DNS/入口、Floating、目标 live/ready、Agent state/ping 和 JSON 404 等轻量只读契约。
- `service.blackbox.release-contract.v1`：canonical/兼容 Setup、Update ZIP、GET-only、固定拒绝和 production update API；制品只做流式观察，不保存正文或完整摘要。
- `service.blackbox.executor-readonly.v3`：Revit 2019、Executor 2.0.6、9 Addin / 66 Command 和 `software=Revit` 在线 Registry。
- `service.blackbox.command-readonly.v3`：紧邻 Executor/Registry 前置和固定 `GetCurrentDocumentInfoCommand` 只读执行；需要独立 Oracle 才能判定业务正确。
- `service.blackbox.sse-negative.v2`：OPTIONS、空对象、非法 JSON；不发送真实 Prompt。
- `service.blackbox.ai-command-orchestration.v1`：在 Executor/Registry 前置通过后，验证固定对话按顺序调用两个登记的只读 Command 并形成 SSE terminal；第二个 Command 未登记时阻断。
- `service.blackbox.revit-command-skill-package.v1`：验证登记的技能包 GET 接口返回非空 ZIP；缺少路径或包 metadata 时阻断，不安装 Skill。

旧 Foundation v1/v2、Executor/Command v2、SSE v1 与主线 suite v1 只保留在历史证据中，不再登记为新运行。历史结果不能外推为 2.0.6/default-80 契约 PASS。

正式方案 P0 前三阶段的落地边界：第一阶段 P0-01～P0-05 已由 `foundation.v3` 固定 HTTP 场景覆盖，第二阶段 P0-06～P0-09 已由 `release-contract.v1` 覆盖；两者都必须在配置批准目标和 release metadata 后才可形成现场证据。第三阶段 2.0.6 干净安装、首次 Revit 启动与 enrollment 不由本机 HTTP Runner 执行，`scripts/Test-CleanInstallFixture.ps1` 只验证脱敏离线清单，真实安装必须在 Revit 2019 + WebView2 隔离设备上人工复核。前两阶段的本地 `PASSED`、服务 `READY`、下载响应或离线 fixture 均不等于正式服务器切流 PASS。

后续可离线验证的更新门禁位于 `scripts/Test-UpdateRollbackFixture.ps1`：它仅使用 `%TEMP%` 合成目录覆盖 2.0.6→2.0.7 的版本发现、摘要/大小、pending/partial/staging 生命周期和更新失败回滚，并确保缺失/额外 payload、路径安全、旧文件与用户数据保留。脚本输出 `field_acceptance=NOT_EXECUTED`；真实代理绕过、WebSocket/多设备、正常 AI SSE、退出恢复、安装器和正式部署仍不在本机 Runner 范围内。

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

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

前端源码位于 `frontend/`，使用 React、TypeScript 和 Vite。ProofBoard 按桌面网页端工作台组织，左侧栏通过 `#overview`、`#comparison`、`#acceptance`、`#schedules`、`#scenarios`、`#runs`、`#evidence` 切换模块；一次只显示一个模块，刷新和浏览器前进/后退会恢复当前模块。生产构建输出 `frontend/dist/`，由 ASP.NET Core 项目复制到输出目录的 `wwwroot/`；`node_modules/`、`dist/`、`bin/`、`obj/` 均不得提交。

这些命令只做离线质量验证，不启动服务、不创建 run、不访问正式入口，也不构成现场 PASS。

## 默认安全态启动

启动前先检查 `43120`。已有监听时必须核对 PID、可执行路径和命令行；未知进程不得终止，本项目已有进程不得重复启动。

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
.\Start-CFDServiceBlackbox.ps1
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
Invoke-RestMethod http://127.0.0.1:43120/health/live
Invoke-RestMethod http://127.0.0.1:43120/health/ready
Invoke-RestMethod http://127.0.0.1:43120/api/v1/contracts
```

首页 `http://127.0.0.1:43120/` 默认只读取本机状态、固定场景、调度摘要、验收批次和历史。回归对比区会从同一 `scenario_id` 的已提交终态历史中选择最新结果和一条旧基线，展示趋势、结论/耗时、证据完整性和步骤变化。每个新 run 冻结非秘密 contract/provenance；只有用户明确点击已登记场景后，才会向本机 `/api/runs` 提交固定 `scenario_id`。主线项目数和分组来自后端场景目录，不接受客户端场景数组或目标参数。`GET /api/schedules` 只读取调度状态；页面保存计划只更新未来配置，不立即触发目标请求或创建 `run_id`。

“验收批次”模块汇总 7 条自动化轨道和 11 条独立人工/外部轨道（共 18 条）。自动化关联要求同场景终态、已校验最终证据、批次授权时间窗和冻结环境一致；读取批次时会重新验证已关联证据。人工检查可用 `scripts/New-ManualAcceptanceEvidence.ps1` 按轨道固定布尔 `Checklist` 写入已忽略的 `runtime/manual-evidence/<batch_id>/`；脚本只返回 `controlled-evidence:<slug>` 引用，不接收自由文本或秘密，也不自行判定 PASS。`release_deployment` 复核测试机可见的最终制品、已配置 metadata、安装结果和外部部署行为；现有 `executor_source_commit` / `release_commit` 只保留为提供方声明的 provenance，测试机未独立验证。`READY_FOR_OWNER_REVIEW` 只表示材料齐备、等待所有者复核，不是整体 PASS，也不是正式服务器切流授权。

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
- `expected_revit_version`、`expected_executor_version`：当前版本断言。

## 受控定时计划

定时执行是轻量 Foundation v3 的受控入口，不是通用 Cron 或任意请求编排器。源码登记两个固定计划：`weekday.foundation.v2` 用于工作日 `10:00` 的低噪声基线，`hourly.foundation.v1` 用于经批准的 `60` 分钟观察窗口；二者都在 `Asia/Shanghai` 时区、服务器约定的 `09:00–18:00` 开放窗口内运行。旧 v1 计划及 ledger 只读保留并标记 `LEGACY_CONTRACT_DISABLED`，授权不会继承到新计划。

调度器默认 `scheduler_enabled=false`。即使服务器在线，也只有在以下条件同时满足时才允许创建新的唯一 `run_id`：

- 基础黑盒目标、设备身份和 Foundation 门禁已经满足；
- 配置的是代码登记的固定计划；
- `schedule_authorization_reference` 非空；
- `schedule_authorized_from_utc` 与 `schedule_authorized_until_utc` 均存在，且当前 occurrence 位于该 UTC 授权有效期内。

固定计划串行、自动重试为 0。已有活动 run 时本次 occurrence 直接跳过，不排队；服务停机期间错过的 occurrence 不补跑。任一被调度运行不是 `PASSED`，或其最终证据缺失、校验失败，计划都会暂停等待人工复核。调度触发状态（例如已启动、跳过或暂停）与 `PASSED / FAILED / BLOCKED / INCONCLUSIVE / ERROR` 运行状态分离，跳过不等于运行失败。

调度配置、游标、最后触发摘要和防重复台账保存在 `runtime_root/schedules/`，与每个 run 的证据目录分开且默认不提交。ProofBoard 可显式编辑启停、星期、北京时间和服务端允许的单个固定场景；保存调用对应的固定计划接口，不会立即执行、补跑已到时 occurrence 或写运行台账。计划不接受任意 Cron 或客户端自定义间隔；小时计划固定为 `60` 分钟，后台 `30` 秒 tick 只是轮询精度。当前长期调度授权仍只覆盖轻量 Foundation，因此 `allowed_scenario_ids` 只有 `service.blackbox.foundation.v3`；Release、Executor、Command、SSE 和主线 suite 不继承该授权。接口不接受任意 URL、Header、正文、Command ID、场景数组或授权材料正文，也不提供“立即运行”。

本机可用性监控是另一条独立的本地观察链路。`local_availability_monitor_enabled=false` 默认关闭；启用后默认每 `900` 秒（15 分钟）读取本机 liveness/readiness/status，并把脱敏摘要写入 `runtime/availability-monitor/`（与 `runtime/blackbox-runs/` 并列）。它不访问正式目标、不创建黑盒 run、不写入 `PASSED` 或切流证据。需要更高频率时只能在 `60–86400` 秒范围内配置，并仍应由负责人确认本机资源和告警策略。

定时 Foundation v2 的 `PASSED` 仍只代表该固定场景在该次 `run_id` 下通过，不能汇总为系统 PASS，也不能替代人工、Revit Oracle、协议轨道或直接切流授权。

## 版本、发布与 runtime 生命周期

[`VERSION`](./VERSION) 是唯一产品 SemVer 来源，前后端随同一 Runner 包交付。内部候选/正式发布、SHA-256 制品清单、升级和回滚见 [`docs/operations/RELEASE.md`](./docs/operations/RELEASE.md)；runtime 保留、批准备份、独立校验和默认 dry-run 恢复见 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./docs/operations/RUNTIME_BACKUP_RESTORE.md)；依赖清单、SBOM、高危门禁和例外见 [`docs/security/SUPPLY_CHAIN.md`](./docs/security/SUPPLY_CHAIN.md)。发布和恢复都不会自动授权正式目标访问，也不能形成现场 PASS。

安全问题不得公开报告；当前企业私密报告渠道仍是明确 TODO，边界与临时升级方式见 [`SECURITY.md`](./SECURITY.md)，处置和威胁登记见 [`docs/operations/INCIDENT_RESPONSE.md`](./docs/operations/INCIDENT_RESPONSE.md) 与 [`docs/security/THREAT_MODEL.md`](./docs/security/THREAT_MODEL.md)。

## 阅读路线

1. [`AGENTS.md`](./AGENTS.md)：现场保护、当前目标和安全边界。
2. [`docs/reference/revit-executor-test-plan.md`](./docs/reference/revit-executor-test-plan.md)：当前正式接口、限制和切流标准。
3. [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)：当前迁移状态和未完成事项。
4. [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)：固定场景、请求、断言和证据契约。
5. [`docs/TESTING.md`](./docs/TESTING.md)：离线质量门、分轨现场验收和切流判定。
6. [`docs/REPO_MAP.md`](./docs/REPO_MAP.md)：代码入口、模块和调试路线。
7. [`CONTRIBUTING.md`](./CONTRIBUTING.md)：分支、提交、CI 和 PR 规范。

唯一批准远端是私有 [`CodeCanvas-Ak/cfd-service-blackbox`](https://github.com/CodeCanvas-Ak/cfd-service-blackbox)。未经明确授权，不新增/替换 remote、不改公开性、不 fork、不 force-push、不删除远端内容。
