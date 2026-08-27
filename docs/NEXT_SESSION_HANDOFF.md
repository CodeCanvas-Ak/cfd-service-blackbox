# 下一会话交接

更新时间：2026-08-27（Asia/Shanghai）。

## 1. 当前目标与事实边界

本仓库已采用开发人员提供的 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) 作为当前正式契约输入：Autodesk Revit 2019、Executor 2.0.6、正式审计入口 `http://XZA000766616.lhwork.net/`、产品短主机入口 `http://XZA000766616/`，均使用默认 HTTP 80。

方案中记录的 Executor 源码提交 `20b44ad7d7137f224e98cd9cc43728c060208efe` 和 release 提交 `dfa99de9395b866fb80c9384aa7dbde380433830` 均为开发方提供，本仓库尚未独立核验；后续只能通过正式 metadata、受控制品和发布证据闭环。采用该文档不等于授权正式联网、安装、Command、AI、代理、WebSocket 或切流。

旧 Executor 2.0.3、`:18000`、v1/v2 场景、`weekday.foundation.v1` 和既有 `run_id` 只属于历史契约与历史证据，不得改写或外推为 2.0.6/default-80 PASS。

## 2. 当前工作区快照

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`。
- 迁移已通过 [PR #29](https://github.com/CodeCanvas-Ak/cfd-service-blackbox/pull/29) 以 rebase 线性方式合并；两条 `quality` 均通过，review thread 为 0。
- 最终事实已通过 [PR #30](https://github.com/CodeCanvas-Ak/cfd-service-blackbox/pull/30) 同步；本地 `main` 随后已快进到当时最新的 `origin/main`。下一会话仍须重新 fetch 核对最新 HEAD，不把交接中的历史提交当成永远不变的远端状态。
- 迁移在 `main` 上的主提交为 `aba2d15`，卫生扫描夹具修正为 `d2cf065`；PR 来源分支按所有者边界保留在远端，未擅自删除。
- 批准的唯一远端仍为私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。
- 永久 Git 代理仍指向未监听的 `127.0.0.1:7890`；只能对本次 fetch/push 使用命令级空代理覆盖，不修改永久配置。
- `127.0.0.1:43120` 在本轮开始时无监听。本机验证前发现 PID 29416 是父进程已退出、无 TCP 连接但锁定 Debug apphost 的本项目孤儿进程；核对路径后已停止。迁移实现后的首次只读检查使用 PID 28380；最终收尾检查再次从根目录脚本启动并核对 PID 26064 的可执行路径和命令行属于本项目。两次临时进程均已停止；交接时 43120 已恢复无监听，其他旧 PID、旧分支和旧服务快照均已失效。
- 开发方新文档保留在工作区并随本分支纳入迁移；现有 `runtime/`、历史证据、`bin/`、`obj/` 和测试输出未清理、未重写。
- 未跟踪 `blackbox.config.local.json` 未被修改或回显。它当前不满足 2.0.6 新 allowlist/release metadata，因而会安全 fail-closed；本轮没有据此创建新 `run_id`。

## 3. 本轮已落地

### 3.1 固定黑盒契约

- 配置 allowlist 已迁移到 FQDN/default 80，默认版本为 Revit 2019 / Executor 2.0.6；源码仍保持 `blackbox_enabled=false`、目标为空。
- 新运行只登记以下版本化场景：
  - `service.blackbox.foundation.v3`；
  - `service.blackbox.release-contract.v1`；
  - `service.blackbox.executor-readonly.v3`；
  - `service.blackbox.command-readonly.v3`；
  - `service.blackbox.sse-negative.v2`；
  - `service.blackbox.acceptance-suite.v2`。
- 主线 suite 在一个 `run_id` 内按 Foundation → Release → Executor → Command 严格串行、零重试；SSE 继续独立。
- authority 只能从固定 FQDN 审计入口和短产品主机中选择，不接受调用方 URL、Host、Header 或路径模板。
- DNS 只持久化 `same_approved_entry=true/false`；IP 不写证据。
- Setup/ZIP 采用 512 MiB 上限的流式标记、大小和 SHA-256 比较，正文和完整制品摘要不落盘、不进日志或前端。release metadata 缺失时以 `RELEASE_METADATA_NOT_CONFIGURED` 阻断且不访问目标。
- Executor/Registry 固定验证 2.0.6、9 Addin、66 Command、best tier，以及只读 Command 的 registered/online/non-destructive 前置。
- Command 响应固定验证 `ok=true`、`wait=true`、非空 `request_id`、`result.status=completed`、非空 `content[]` 和 Registry `output_schema` 的直接字段位置；业务值与模型未修改仍由独立 Revit Oracle 判断。
- P0-13 未知 Command、正常 AI P0-16/P0-17 只保留隔离 fixture/外部证据轨道，没有扩展任意 Command、Prompt 或会话删除能力。

### 3.2 证据、验收批次与调度

- 新 run 使用 evidence schema v2，包含 `contract_id`、需求编号、开发方提供但未独立核验的源码/发布身份和脱敏制品一致性结论；schema v1 继续只读，未知未来版本 fail-closed。
- 验收批次 schema v2 固定为 5 条自动轨道和 12 条人工/外部轨道。新批次环境固定为 Revit 2019 / Executor 2.0.6；legacy schema v1 批次冻结只读，不自动换轨或链接新 run。
- 人工状态及允许范围由后端每条轨道的 `allowed_statuses` 提供。`NOT_APPLICABLE` 只允许 `legacy_bootstrap`，`RISK_ACCEPTED` 只允许 `update_e2e` 且必须带直接风险授权引用；二者都不等于 PASS 或切流授权。
- 新计划 `weekday.foundation.v2` 只允许轻量 `foundation.v3`，默认关闭，使用独立 `state-v2.json` / `ledger-v2.jsonl`，不继承旧计划授权、不补跑。旧 v1 计划和 ledger 标记 `LEGACY_CONTRACT_DISABLED` 并只读展示。

### 3.3 ProofBoard

- 场景、suite 分组、case/requirement、验收轨道、允许人工状态和数量均从后端契约派生；不再硬编码 2.0.3、旧 F2/E2/C2/S1 分组或 17 项产品文案。
- 主线中的 Command 场景虽复用 Executor 前置，但 ProofBoard 按服务端轨道顺序首次认领 case，当前 46 项互斥显示为 9 / 34 / 2 / 1，不重复计算两个 E3 步骤；Release 轨道包含隐藏兼容下载页、旧/未来固定路径、其他文件名和兼容 Setup 的 GET-only 方法矩阵；`/api/contracts` 前端守卫只接受当前 schema v2，继续拒绝 v1 和未知未来版本。
- 调度 UI 明确区分可编辑 v2 与 legacy 只读 v1；验收 UI 只显示脱敏指纹，不显示完整响应、完整制品摘要、设备身份或授权正文。
- 自动轨道可从已加载候选选择，也可输入更早历史的完整 `run_id`；后端仍重新校验场景、终态、证据完整性、授权窗口和冻结环境，避免最近 200 条视图成为错误的完整候选集。
- 页面持续明确：`READY`、局部 `PASSED`、`RISK_ACCEPTED` 和 `READY_FOR_OWNER_REVIEW` 均不是完整切流 PASS。

## 4. 本轮验证状态

已完成的前端门禁：

- TypeScript typecheck：通过；
- Oxlint：通过；
- Vitest：16 个文件，91/91 通过；
- Vite production build：通过；
- Playwright desktop flows：10/10 通过。

已完成的后端和仓库门禁：

- .NET restore：通过；
- Release build：0 warning / 0 error；
- xUnit：191/191 通过；
- 仓库卫生、Markdown 本地链接和明显秘密扫描：通过（tracked 181，Markdown 31）；
- `git diff --check`：通过。

GitHub 必需检查：PR #29 的两条 `quality` 均通过；首次 CI 曾因新测试夹具中的 secret-like 假值被卫生扫描正确阻断，改为明确 `redacted` 占位后，卫生扫描和对应敏感字段拒绝测试同时通过，未放宽任何扫描或验证规则。

本机只读端点检查已通过：`/health/live` 为 HTTP 200 / `status=live`，`/health/ready` 为 HTTP 200 / `status=ready`，`/api/status` 为本机 `READY`、Revit 2019 / Executor 2.0.6、`active_run_id=null`。`/api/scenarios` 返回 6 个新契约场景，均因未跟踪旧目标不在新 allowlist 而 `TARGET_URL_NOT_ALLOWED`；`release_metadata_configured=false`。该检查只证明本机服务与 fail-closed 门禁，未访问正式目标、未创建 `run_id`，也不是正式服务器 PASS。

## 5. 本轮明确未做

- 未访问 `XZA000766616` 的正式 HTTP、SSE 或 WebSocket 入口；
- 未下载或安装 Executor，未启动或操作 Revit；
- 未执行 Command、正常 AI、WebSocket 认证、代理绕过/恢复、多设备或 update E2E；
- 未修改代理、正式服务器、XZA、VMware、Skill/Plugin、Provider 或测试身份；
- 未修改未跟踪本地配置，未创建正式 `run_id`、验收批次、人工结论或调度 ledger；
- 未独立核验开发方提供的 Executor 源码提交、release 提交或正式制品摘要。

## 5.1 正式方案 P0 前三阶段状态

- 第一阶段 P0-01～P0-05 已由 `service.blackbox.foundation.v3` 实现，覆盖固定入口、health、Agent、ping 和 JSON 404；仅可在批准目标和专用设备身份配置后执行。
- 第二阶段 P0-06～P0-09 已由 `service.blackbox.release-contract.v1` 实现，覆盖固定 Setup/Update、拒绝矩阵和 production update；缺少批准 release metadata 时保持 fail-closed。
- 第三阶段 2.0.6 干净安装、首次 Revit 启动和 enrollment 仍未实现为本机 HTTP 自动化；`scripts/Test-CleanInstallFixture.ps1` 仅校验脱敏离线安装清单和 fail-closed 变异。真实安装必须在 Revit 2019 + WebView2 隔离设备上由安装器/人工轨道完成。前两阶段自动化结果、本机 `READY`、下载 HTTP 200 或离线 fixture 均不能替代第三阶段，也不能构成正式切流 PASS。
- 后续第 11～15.3 节中可在仓库内安全实现的部分已由 `scripts/Test-UpdateRollbackFixture.ps1` 覆盖：2.0.6→2.0.7 离线 metadata/pending/partial/apply 生命周期、同版本不重复、篡改摘要拒绝，以及五个更新阶段故障和八个 payload/路径/运行状态安全变异；脚本只操作 `%TEMP%`，结果明确为 `field_acceptance=NOT_EXECUTED`。这不是后续版本真实 E2E 或正式现场 PASS。
- 验收批次人工状态现在按服务端登记的 `allowed_statuses` 重新校验，前端同时拒绝越权人工状态和未知自动化终态。WebSocket 认证/断线/多设备、正常 AI SSE/会话、退出/网络中断、安装/enrollment、代理恢复和正式部署仍保持外部人工或受控协议轨道。

## 6. 后续现场门禁

只有在每条轨道获得独立明确授权、批准目标、专用测试设备身份和受控证据位置后，才可分轨执行：

1. Foundation v3；
2. Release contract v1（必须先配置批准的非公开大小/摘要 metadata）；
3. Executor/Registry v3；
4. 固定只读 Command v3，并由独立 Revit Oracle 复核；
5. SSE negative v2；
6. 安装/enrollment、legacy bootstrap、代理恢复、WebSocket、多设备、退出重启、正常 AI/会话、Command 安全失败和 P0/P1 closure 等外部轨道。

每次请求串行、自动重试为 0；未知结果立即停止。update E2E 在批准的更高语义版本出现前保持 `DEFERRED_BY_DESIGN`，除非取得直接风险授权。全部轨道证据齐备后仍须所有者独立复核与直接切流授权。

## 7. 不变安全边界

- 外部调用只接受服务端登记的 `scenario_id`，不得扩展成任意 URL、endpoint、Header、请求体、Command ID 或执行平台。
- 破坏性 Command 一律不执行；只读 Command 也必须满足独立门禁和 Registry 前置。
- 不发送真实 AI Prompt，不测试 Provider、Skill/Plugin 安装删除或会话删除。
- 不保存或公开完整响应正文、设备身份、Credential、Token、Prompt、Provider Key、授权正文或安装包完整摘要。
- `202 Accepted`、HTTP 200、服务在线、单步成功、`status=completed`、本地测试通过或历史 PASS 都不是完整业务 PASS。
- 不清理或重写 `runtime/`、历史证据、`bin/`、`obj/` 和用户未提交改动；不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。

## 8. 下一步

2.0.6 契约迁移的代码、ProofBoard、证据模型、文档、离线门禁、本机只读健康检查和 PR 合并均已完成。下一步不是继续扩大本机 Runner，而是在取得每条轨道的独立明确授权、批准目标、专用测试身份和受控证据位置后，按第 6 节分轨开展现场验收；不得把本轮 `quality`、本机 `READY` 或 fail-closed 结果写成正式服务器切流 PASS，也不得重新启用 `Dependency governance`。
