# 下一会话交接

更新时间：2026-08-25（Asia/Shanghai）。

## 1. 当前目标

本项目正在按 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) 对齐 Revit Executor 正式服务器迁移期测试。迁移期当前批准入口为：

```text
http://XZA000766616.lhwork.net:18000/
```

当前验收基线是 Autodesk Revit 2019、Executor 2.0.3、非生产项目或项目副本。`production-next` 只是下载通道和兼容路径，不是服务器名称。

正式测试方案已经纳入仓库，并作为当前正式服务器接口、限制和切流标准的权威输入。它不自动代表现场测试已经执行，也不自动授予安装、只读 Command、WebSocket 认证或正式切流权限。

## 2. 2026-08-25 当前快照

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`。
- 当前分支：`codex/align-formal-server-contract`。
- `127.0.0.1:43120` 当前由本仓库 Debug apphost 监听，PID 为 `29448`；路径已核对为 `src/CFDServiceBlackbox/bin/Debug/net8.0/CFDServiceBlackbox.exe`。
- 所有者已在本轮明确授权重启。旧 PID `28140` 经路径和命令行核对后停止，并通过根目录 `Start-CFDServiceBlackbox.ps1` 启动当前代码；本机 `/api/status` 为 `READY`，`/api/scenarios` 返回 4 个固定场景，`/api/schedules` 返回一个 `DISABLED` 固定计划，首页实际加载包含定时计划面板的新构建资源。
- 当前工作区已完成第一轮 ProofBoard 结果中心增强，并新增默认关闭的受控工作日计划：北京时间周一至周五 `10:00`、服务器窗口 `09:00–18:00`、固定 `service.blackbox.foundation.v2`、零重试、活动运行跳过、停机错过不补跑、非 PASS 或坏证据后暂停。
- `scheduler_enabled` 源码和示例仍为 `false`；本轮没有获得长期调度授权引用和 UTC 有效期，因此没有启用自动运行，也没有创建新的 `run_id`。
- 已定位并修复场景全部不可运行的本机配置根因：未跟踪的 `blackbox.config.local.json` 仍使用旧目标 `http://10.30.1.106:8000`，与新 allowlist 冲突。只把该字段迁移为批准入口 `http://XZA000766616.lhwork.net:18000`，设备身份和其他门禁原样保留且未回显。
- 重启已确认属于本项目的旧 PID `8988` 后，本机 `/api/status` 为 `READY`，`target_access_enabled=true`、`target_service_configured=true`。Foundation v2、Executor/Registry v2、固定只读 Command v2 均为可运行；SSE 安全负例仍因 `allow_sse_negative_tests=false` 保持不可运行，未擅自扩大授权。
- 本轮未访问正式服务器，未下载或安装 Executor，未启动 Revit，未执行 Command，未建立 WebSocket/SSE 会话。
- 新入口尚无本轮 `run_id`，也没有任何可写成新正式服务器现场 PASS 的证据。
- 正式服务器迁移、ProofBoard 和受控调度改动已完成离线与本机只读验证，并由本轮提交到当前分支；远端同步状态仍以实时 `git status --short --branch` 和 `git log` 为准。
- `docs/reference/revit-executor-test-plan.md` 已纳入，内容与开发人员提供的原文件一致。
- `runtime/`、`bin/`、`obj/`、测试输出和未跟踪的 `self-media/` 均保留；本轮没有删除或清理。

## 3. 当前工作区已落地的迁移

以下内容已经在当前未提交工作区中落地，并已通过本轮统一离线质量门和代码审查：

- 唯一目标 allowlist 已从旧入口迁移为 `http://XZA000766616.lhwork.net:18000/`；源码默认仍保持目标为空、`blackbox_enabled=false`。
- 版本断言已迁移为 Revit 2019、Executor 2.0.3。
- 新运行使用版本化场景：
  - `service.blackbox.foundation.v2`；
  - `service.blackbox.executor-readonly.v2`；
  - `service.blackbox.command-readonly.v2`；
  - `service.blackbox.sse-negative.v1`。
- Foundation v2 已按正式方案登记入口、Floating、`production-next` 下载页、固定 2.0.3 安装包、未知版本/文件 404、错误方法 405、Agent state、ping、未知 endpoint 和非法 JSON 等固定 HTTP 行为。
- Executor/Registry 场景已固定使用 `/api/status/<TEST_DEVICE_ID>`，并向 `/api/capabilities/list` 发送 `{"software":"Revit"}`。
- Command 场景已固定 `software=Revit` 的列表查询、固定只读 schema 查询和 `GetCurrentDocumentInfoCommand`，不接受外部替换 Command ID。
- SSE 场景仅登记 `OPTIONS`、空对象和非法 JSON 安全负例，不发送真实 AI Prompt。
- ProofBoard 已展示历史证据隔离告警、`result.json` / `events.jsonl` / `final.commit` 状态、只读事件时间线和按场景最近运行聚合；运行详情权威实现归入 `features/runs/`，旧重复组件已删除。
- 新 `Scheduling/` 模块只登记 `weekday.foundation.v1`，使用持久 occurrence 台账和原子状态文件防重复；只读 `GET /api/schedules` 与 ProofBoard 调度面板不提供启用、编辑、Cron 或立即运行操作。
- 文档、配置示例、源码、测试和本机 ProofBoard 已同步到上述新契约；旧 v1 场景不再作为新运行入口。

本轮离线结果：`npm ci` 完成且依赖审计为 0 个漏洞；TypeScript typecheck、Oxlint、10 个 Vitest 文件（33 项）、Vite build、Playwright 4/4、静态页 Node 语法和 4 项旧 dashboard 回归均通过；.NET restore 无需更新，Release build 为 0 warning/0 error，xUnit 76/76 通过；仓库卫生、Markdown 本地链接和 `git diff --check` 通过。这些结果仍不等于接口现场通过、调度现场已启用或系统具备切流条件。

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

结果均通过；`npm ci` 完成且审计 0 个漏洞，Vitest 33/33、Playwright 4/4、旧 dashboard 4/4、xUnit 76/76 通过，Release build 为 0 warning/0 error，`dotnet restore` 未发现需更新的项目依赖。上述命令只证明本地构建与离线契约，本轮没有访问正式服务器、没有启用调度，也没有形成现场 PASS。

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

1. 保护当前未提交工作区；离线质量门已经通过，不要为现场准备清理现有证据或用户文件。
2. 再次检查 `43120`；若有监听，先核对 PID、可执行路径和命令行，未知进程不得终止。
3. 如需真正启用工作日计划，先取得长期调度授权引用和明确 UTC 生效/失效时间，再把未跟踪本机配置中的 `scheduler_enabled` 设为 true；服务器开放时间本身不是授权。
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

正式服务器契约、ProofBoard 证据索引和默认关闭的受控工作日调度已完成并通过离线质量门；当前 Debug 实例已受控重启且本机只读 API 验证正常，调度仍为 `DISABLED`，新入口和调度均未执行现场 run。
