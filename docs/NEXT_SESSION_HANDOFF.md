# 下一会话交接

更新时间：2026-08-26（Asia/Shanghai）。

## 1. 当前目标

本项目正在按 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) 对齐 Revit Executor 正式服务器迁移期测试。迁移期当前批准入口为：

```text
http://XZA000766616.lhwork.net:18000/
```

当前验收基线是 Autodesk Revit 2019、Executor 2.0.3、非生产项目或项目副本。`production-next` 只是下载通道和兼容路径，不是服务器名称。

正式测试方案已经纳入仓库，并作为当前正式服务器接口、限制和切流标准的权威输入。它不自动代表现场测试已经执行，也不自动授予安装、只读 Command、WebSocket 认证或正式切流权限。

## 2. 2026-08-26 当前快照

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`。
- 当前分支：`codex/align-formal-server-contract`。
- `127.0.0.1:43120` 当前由本仓库最新 Debug apphost 监听，PID 为 `35612`；路径已核对为 `src/CFDServiceBlackbox/bin/Debug/net8.0/CFDServiceBlackbox.exe`。
- 用户已明确授权：完成本项目代码修改后，确认监听属于本仓库即可自行重启并做本机健康检查，不必逐次请求；该授权不扩展到正式服务器访问、真实场景、未知进程或远端操作。本轮已按该授权重启并重新读取本机接口。
- 当前工作区已完成第一轮 ProofBoard 结果中心增强、固定主线套件、可编辑受控工作日计划、回归趋势与历史基线对比，以及桌面网页端模块导航。左侧栏一次只显示质量总览、回归对比、验收批次、定时计划、检查场景、运行历史或证据索引中的一个模块，hash 可恢复当前模块。
- `scheduler_enabled` 源码和示例仍为 `false`；有效计划配置现持久化在 `runtime_root/schedules/state.json`。当前页面配置为工作日北京时间 `09:35`，但没有长期调度授权引用和 UTC 有效期，因此计划状态为 `AUTHORIZATION_REQUIRED`；最近一次计划时点记录为 `SKIPPED_AUTH_WINDOW` 且 `run_id=null`，不会自动补跑。
- 当前 `/api/runs` 可见 33 条已提交运行证据，`/api/status` 为 `READY`、`active_run_id=null`，登记场景 5 个、固定计划 1 个、验收批次 0 个；此次平台开发与页面验收没有创建新 `run_id`、验收批次或人工复核，也没有访问正式服务器。
- 已定位并修复场景全部不可运行的本机配置根因：未跟踪的 `blackbox.config.local.json` 仍使用旧目标 `http://10.30.1.106:8000`，与新 allowlist 冲突。只把该字段迁移为批准入口 `http://XZA000766616.lhwork.net:18000`，设备身份和其他门禁原样保留且未回显。
- 重启已确认属于本项目的旧 PID `8988` 后，本机 `/api/status` 为 `READY`，`target_access_enabled=true`、`target_service_configured=true`。Foundation v2、Executor/Registry v2、固定只读 Command v2 均为可运行；SSE 安全负例仍因 `allow_sse_negative_tests=false` 保持不可运行，未擅自扩大授权。
- 本轮未访问正式服务器，未下载或安装 Executor，未启动 Revit，未执行 Command，未建立 WebSocket/SSE 会话。
- 新入口尚无本轮 `run_id`，也没有任何可写成新正式服务器现场 PASS 的证据。
- 正式服务器迁移、ProofBoard、受控调度、回归对比、provenance、证据完整性、桌面模块导航、本机控制面防护和验收批次均已整理到当前分支；远端同步状态以实时 `git status --short --branch` 和 `git log` 为准。
- `docs/reference/revit-executor-test-plan.md` 已纳入，内容与开发人员提供的原文件一致。
- `runtime/`、`bin/`、`obj/` 和测试输出均保留；本轮没有删除或清理。

## 3. 当前分支已落地的迁移

以下内容已经在当前分支中落地，并已通过本轮统一离线质量门、代码审查和本机重启验收：

- 唯一目标 allowlist 已从旧入口迁移为 `http://XZA000766616.lhwork.net:18000/`；源码默认仍保持目标为空、`blackbox_enabled=false`。
- 版本断言已迁移为 Revit 2019、Executor 2.0.3。
- 新运行使用版本化场景：
  - `service.blackbox.foundation.v2`；
  - `service.blackbox.executor-readonly.v2`；
  - `service.blackbox.command-readonly.v2`；
  - `service.blackbox.sse-negative.v1`；
  - `service.blackbox.acceptance-suite.v1`：固定 F2 12 项 + E2 2 项 + C2 3 项，共 17 项，单 `run_id`，SSE 不纳入。
- Foundation v2 已按正式方案登记入口、Floating、`production-next` 下载页、固定 2.0.3 安装包、未知版本/文件 404、错误方法 405、Agent state、ping、未知 endpoint 和非法 JSON 等固定 HTTP 行为。
- Executor/Registry 场景已固定使用 `/api/status/<TEST_DEVICE_ID>`，并向 `/api/capabilities/list` 发送 `{"software":"Revit"}`。
- Command 场景已固定 `software=Revit` 的列表查询、固定只读 schema 查询和 `GetCurrentDocumentInfoCommand`，不接受外部替换 Command ID。
- SSE 场景仅登记 `OPTIONS`、空对象和非法 JSON 安全负例，不发送真实 AI Prompt。
- ProofBoard 已展示历史证据隔离告警、`result.json` / `events.jsonl` / `final.commit` 状态、只读事件时间线和按场景最近运行聚合；本次新增固定主线 suite 面板、F2/E2/C2 持续并列结果和每张场景卡的“查看最近结果”，无需重跑旧场景才能查看详情。
- ProofBoard 新增“回归趋势与基线对比”：按同一 `scenario_id` 比较最新终态与任一旧基线，展示最近 8 次结论/耗时、步骤和断言级新增异常/恢复、结构变化，以及“基线 → 本轮”的证据完整性；趋势标出可见日期和耗时。新 run 冻结来源、场景契约、Runner 版本、目标/设备脱敏指纹和版本基线；这是只读派生视图，不改写证据，也不把历史结果外推为当前现场 PASS。
- ProofBoard 桌面网页端改为 hash 模块导航，不再把全部功能纵向堆在同一个长页面；验收批次成为独立模块。本轮明确不把移动端作为设计或验收目标。
- 新增固定九轨验收批次：4 条自动化轨道只接受同场景、终态、完整性已校验、授权时间窗内且冻结环境一致的 run；5 条人工轨道只接受受控别名、证据引用和授权窗内 UTC 观察时间。每次读取重新校验自动证据，失效时 fail-closed；`READY_FOR_OWNER_REVIEW` 不是整体 PASS，也不构成切流授权。
- 本机控制面新增精确 `Host: 127.0.0.1:43120` 和浏览器同源写请求防护；证据读取将目录和反序列化 `run_id` 严格绑定，避免跨目录校验。
- `Scheduling/` 模块只登记 `weekday.foundation.v1`，使用持久配置、occurrence 台账和原子状态文件防重复；ProofBoard 可显式保存启停、星期、北京时间和后端允许的单个场景。当前 allowlist 只有 Foundation；保存不立即运行，不接受 Cron、URL、请求体、Command ID 或场景数组，也不把 Foundation 调度授权外推到其他轨道。
- 文档、配置示例、源码、测试和本机 ProofBoard 已同步到上述新契约；旧 v1 场景不再作为新运行入口。

本轮最新统一质量门：前端 typecheck、Oxlint、13 个 Vitest 文件 64/64、Vite build、桌面 Playwright 10/10 均通过；旧静态页 Node 回归 4/4 通过；.NET restore 无更新，Release build 为 0 warning/0 error，xUnit 122/122 通过；仓库卫生、Markdown 本地链接和 `git diff --check` 通过。最新 Debug PID `35612` 启动后，本机 `/api/status` 为 `READY`、`active_run_id=null`，`/api/scenarios`、`/api/schedules`、`/api/acceptance-batches` 均可读，恶意 Host 返回 400；桌面真实浏览器检查无控制台错误。以上仍不等于接口现场通过、调度现场已启用或系统具备切流条件。

## 4. 历史证据边界

旧入口 `http://10.30.1.106:8000/` 已退出当前运行目标，只允许出现在历史来源和历史证据说明中。

现有 `runtime/` 下的全部旧 `run_id`，无论终态是 `PASSED`、`FAILED`、`BLOCKED` 还是其他状态，都只属于旧入口、旧场景和当时契约下的历史基线：

- 旧 Foundation PASS 不能外推为新入口可用；
- 旧 Executor 元数据缺失、空 Registry 和 `/api/commands/execute` 404 不能外推为新入口仍然失败；
- 旧浏览器入口可见、AI/会话被阻断或任何单步成功都不能替代新方案的完整现场验收。

历史证据必须原样保留，不删除、不重写、不重新解释为当前结论。需要追溯时，以对应 `run_id` 的 `result.json`、`events.jsonl` 和 `final.commit` 为准；本文件不再重复列出易造成“最新结果”歧义的旧 PID、旧配置快照和旧 run 清单。

## 5. 验证状态

### 5.1 离线质量门（已通过）

当前迁移涉及安全边界、配置、Transport、场景、验证器、前端和文档。本轮已从仓库根执行：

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

node --check .\wwwroot\app.js
node --test .\tests\frontend\dashboard.test.mjs
& .\scripts\Test-RepositoryHygiene.ps1
git diff --check
```

结果均通过；`npm ci` 完成且审计 0 个漏洞，Vitest 47/47、Playwright 8/8、旧 dashboard 4/4、xUnit 87/87 通过，Release build 为 0 warning/0 error，`dotnet restore` 未发现需更新的项目依赖。上述命令只证明本地构建与离线契约，本轮没有访问正式服务器、没有启用调度，也没有形成现场 PASS。

### 5.2 正式服务器固定 HTTP 轨道

获得本次明确现场授权、合法专用测试设备身份并确认 `43120` 无未知监听后，按阶段分别运行并审阅唯一 `run_id`：

1. Foundation v2：入口、Floating、下载页、固定安装包元数据、404/405、Agent state/action 成功和安全负例；
2. Executor/Registry：Revit 2019、Executor 2.0.3 在线状态、`last_seen_at`、`commands_version`、当前在线插件和 Command 摘要；
3. 固定只读 Command：Registry 前置通过后才允许执行；结果还必须由独立 Revit Oracle 验证正确且模型未修改；
4. SSE 安全负例：只执行 OPTIONS、空对象和非法 JSON，不发送 Prompt。

每个轨道独立形成结论。一次只创建一个新 `run_id`，请求串行、自动重试次数为 0；未知结果立即停止。

### 5.3 人工客户端与 Revit 轨道

本机 HTTP Runner 不能替代以下正式方案项目，仍需在批准的测试电脑和非生产项目上人工验收并保留受控证据：

1. 新用户访问、下载和理解版本信息；
2. 首次安装、失败回滚和 Stable 文件不被覆盖；
3. Revit 2019 首次启动、Floating 连接和“设置 → 关于”；
4. About、Commands 面板和正式 Registry 的插件/Command 汇总一致；
5. `GetCurrentDocumentInfoCommand` 的结构化展示、刷新后可读和独立业务 Oracle；
6. 缺参、错误类型、离线设备和未注册 Command 的失败提示；
7. 断线、重连和结果恢复；
8. 两台设备身份与状态隔离；
9. 正常退出、无残留 Revit 进程和再次启动。

### 5.4 WebSocket 与结果恢复轨道

WebSocket 尚未由本机 Runner 自动化，需独立验收：

- `/ws/executor/` 与 `/ws/client/` 的 101 升级；
- 使用安装包生成的专用测试身份或批准的一次性身份完成协议认证；
- Executor/Client online、offline、Registry 更新和重连；
- 相同设备的第二连接被明确拒绝，不产生双重执行；
- 不同设备不串状态；
- 已完成、失败和未知结果在刷新、重连及批准的服务恢复后保持正确终态。

不得手写、复制或复用生产 Credential、Token 或设备身份。

## 6. 下一步顺序

1. 保护当前已提交分支和本机证据；离线质量门已经通过，不要为现场准备清理现有证据或用户文件。
2. 再次检查 `43120`；若有监听，先核对 PID、可执行路径和命令行，未知进程不得终止。
3. 如需真正启用工作日计划，先取得 Foundation 长期调度授权引用和明确 UTC 生效/失效时间，再从 ProofBoard 保存启用状态、星期和时间；服务器开放时间和页面开关本身都不是授权。其他轨道必须另建独立调度授权契约后才能进入 allowlist。
4. 取得每个现场轨道所需的明确授权和测试前置，不把“新入口已批准”扩大解释成所有操作均已授权。
5. 按 Foundation → Executor/Registry → 固定只读 Command → SSE 安全负例的顺序创建新入口证据；前置失败时停止后续轨道。
6. 独立完成人工安装/Revit、WebSocket、断线恢复、多设备和正常退出验收。
7. 汇总全部自动化与人工证据；只有没有未解决的 P0/P1 且获得直接切流授权时，才能写“具备切入正式流量的基础”。

## 7. 不变安全边界

- 外部调用只接受登记的 `scenario_id`，不得扩展成任意 URL、endpoint、Header、请求体或 Command ID 代理。
- 破坏性 Command 一律不执行；只读 Command 也必须分门禁、分授权并满足在线 Registry 前置。
- 不发送真实 AI Prompt，不测试模型回复、工具调用、Provider 配置或 Skill/Plugin 安装删除。
- 不修改 XZA、防火墙、VMware NAT 或正式服务器配置。
- 不保存或公开完整响应正文、完整设备身份、Credential、Token、Prompt、Provider Key、安装包完整 hash 或其他秘密。
- `202 Accepted`、HTTP 200、服务在线、单步成功、`status=completed`、本地测试通过或历史 PASS 都不是完整切流 PASS。
- 不删除或清理 `runtime/`、`self-media/`、`bin/`、`obj/` 和未提交现场；不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。

## 8. 一句话交接

正式服务器契约、固定主线套件、ProofBoard 桌面模块导航、受控工作日调度、回归趋势/基线对比和固定九轨验收批次已在当前分支落地并通过离线与本机验收；`READY_FOR_OWNER_REVIEW` 不是 PASS 或切流授权，本轮未访问正式服务器、未执行真实场景、未创建现场 run 或验收批次。
