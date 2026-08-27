# CFD Service Blackbox

这是独立的 Windows/.NET 8 本机黑盒与证据服务，监听 `127.0.0.1:43120`。它承担 Revit Executor 正式服务器切流验收中的固定 HTTP 自动化，不单独替代客户端安装、真实 Revit UI、WebSocket 协议、多设备、断线恢复或独立业务 Oracle。

当前迁移期批准入口是 `http://XZA000766616.lhwork.net:18000/`，目标版本为 Autodesk Revit 2019、Executor 2.0.3。正式接口与总标准见 [`docs/reference/revit-executor-test-plan.md`](./docs/reference/revit-executor-test-plan.md)，Runner 固定契约见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。

项目默认 fail-closed：源码默认目标为空且 `blackbox_enabled=false`；未获得本次授权、未配置精确目标或缺少专用测试设备身份时，只返回 `BLOCKED`，不会访问正式服务器。

## 当前固定场景

- `service.blackbox.acceptance-suite.v1`：一键主线验收；在同一 `run_id` 下依次执行 F2-01～F2-12、E2-01～E2-02、C2-01～C2-03，共 17 项。它复用 Command 的即时 E2 前置，因此不重复请求 Registry；SSE 仍保持独立授权。
- `service.blackbox.foundation.v2`：入口、Floating、2.0.3 下载路径、404/405、Agent state/ping/错误负例。
- `service.blackbox.executor-readonly.v2`：Revit 2019、Executor 2.0.3 和 `software=Revit` 在线 Registry。
- `service.blackbox.command-readonly.v2`：前置、Command list/schema 和固定 `GetCurrentDocumentInfoCommand` 只读执行；需要独立 Oracle 才能判定业务正确。
- `service.blackbox.sse-negative.v1`：OPTIONS、空对象、非法 JSON；不发送真实 Prompt。

旧 `service.blackbox.foundation.v1` 等场景 ID 只保留在历史证据中，不再登记为新运行。历史结果不能外推为新入口 PASS。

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

首页 `http://127.0.0.1:43120/` 默认只读取本机状态、固定场景、调度摘要、验收批次和历史。回归对比区会从同一 `scenario_id` 的已提交终态历史中选择最新结果和一条旧基线，展示最近 8 次趋势、结论/耗时、基线到本轮的证据完整性，以及步骤和断言级新增异常、恢复与结构差异；每个新 run 同时冻结非秘密 provenance，切换基线只改变页面比较，不写入证据。只有用户明确点击已登记场景后，才会向本机 `/api/runs` 提交固定 `scenario_id`；“顺序运行 17 项主线检查”提交的是服务器登记的固定 suite ID，不接受场景数组或目标参数。每张独立场景卡保留“查看最近结果”，不需要为了查看旧结果重新运行。`GET /api/schedules` 只读取调度状态；页面显式保存计划只更新未来配置，不会立即触发目标请求或创建 `run_id`。

“验收批次”模块汇总 4 条自动化轨道和 5 条独立人工轨道。自动化关联要求同场景终态、已校验最终证据、批次授权时间窗和冻结环境一致；读取批次时会重新验证已关联证据。`READY_FOR_OWNER_REVIEW` 只表示材料齐备、等待所有者复核，不是整体 PASS，也不是正式服务器切流授权。

公开合同路径为 `/api/v1`，现有 `/api` 是兼容别名；OpenAPI、JSON Schema 和固定场景 Registry 可从本机合同端点读取。写操作还要求 10 分钟本机会话能力，浏览器首页自动取得 HttpOnly cookie；CLI 可先 GET `/api/control-capability` 并复用返回 cookie。能力不会进入 URL、证据或日志。历史接口支持稳定游标及场景、UTC 时间、终态筛选；前端分页显式加载后续结果。`/health/live`、`/health/ready` 和 `/api/metrics` 只说明本机运行条件，不证明正式目标通过。

## 本机配置

只有在具体现场轨道获得授权后，才复制示例：

```powershell
Copy-Item .\blackbox.config.example.json .\blackbox.config.local.json
```

`blackbox.config.local.json` 和 `runtime/` 已被 Git 忽略，不得提交、回显或清理。配置变化后必须重启已确认属于本项目的进程，再读取 `/api/status` 和 `/api/scenarios`。

示例字段：

- `target_service_base_url`：只允许当前批准入口；
- `test_device_id`：合法专用测试设备身份，仅用于出站请求；
- `allow_executor_observation`：Executor/Registry 观察门禁；
- `allow_command_tests`：固定只读 Command 门禁；
- `allow_sse_negative_tests`：无 Prompt SSE 负例门禁；
- `expected_revit_version`、`expected_executor_version`：当前版本断言。

## 受控定时计划

定时执行是 Foundation v2 的受控入口，不是通用 Cron 或任意请求编排器。源码只登记 `weekday.foundation.v1`，初始配置是在 `Asia/Shanghai` 时区的周一至周五 `10:00` 触发 `service.blackbox.foundation.v2`，且触发点必须位于服务器约定的 `09:00–18:00` 开放窗口内。

调度器默认 `scheduler_enabled=false`。即使服务器在线，也只有在以下条件同时满足时才允许创建新的唯一 `run_id`：

- 基础黑盒目标、设备身份和 Foundation 门禁已经满足；
- 配置的是代码登记的固定计划；
- `schedule_authorization_reference` 非空；
- `schedule_authorized_from_utc` 与 `schedule_authorized_until_utc` 均存在，且当前 occurrence 位于该 UTC 授权有效期内。

固定计划串行、自动重试为 0。已有活动 run 时本次 occurrence 直接跳过，不排队；服务停机期间错过的 occurrence 不补跑。任一被调度运行不是 `PASSED`，或其最终证据缺失、校验失败，计划都会暂停等待人工复核。调度触发状态（例如已启动、跳过或暂停）与 `PASSED / FAILED / BLOCKED / INCONCLUSIVE / ERROR` 运行状态分离，跳过不等于运行失败。

调度配置、游标、最后触发摘要和防重复台账保存在 `runtime_root/schedules/`，与每个 run 的证据目录分开且默认不提交。ProofBoard 可显式编辑启停、星期、北京时间和服务端允许的单个固定场景；保存调用 `PUT /api/schedules/weekday-foundation-v1`，不会立即执行、补跑已到时 occurrence 或写运行台账。当前长期调度授权仍只覆盖 Foundation，因此 `allowed_scenario_ids` 只有 `service.blackbox.foundation.v2`；Executor、Command、SSE 和主线 suite 不继承该授权。接口不接受任意 Cron、URL、Header、正文、Command ID、场景数组或授权材料正文，也不提供“立即运行”。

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
8. [`docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md)：旧目标历史来源，不再是当前接口依据。

唯一批准远端是私有 [`CodeCanvas-Ak/cfd-service-blackbox`](https://github.com/CodeCanvas-Ak/cfd-service-blackbox)。未经明确授权，不新增/替换 remote、不改公开性、不 fork、不 force-push、不删除远端内容。
