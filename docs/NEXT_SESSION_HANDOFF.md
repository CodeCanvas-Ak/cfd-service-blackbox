# 下一会话交接

更新时间：2026-09-15（Asia/Shanghai）。

## 0. 项目所有者持续执行授权

- 项目所有者已明确确认：其与当前 Agent 是本项目当前开发维护主体；后续完成本项目任务时，对范围内、非破坏、可审计的开发、构建、启动、正式入口访问和受控测试具有持续执行授权，不必逐轮重复申请。
- 持续授权包含：访问方案登记的固定正式入口、运行公开只读合同、在原持久浏览器 Profile 中执行认证监测、发送方案固定的无工具文字 AI 请求，以及在已确认测试环境和非生产项目中执行 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 需要密码、MFA 或本人身份确认时，由项目所有者在原 Profile 中完成。Agent 不读取、导出、复制或持久化 Cookie、Token、Credential、`storageState` 或其他登录秘密；Youngala API Key 只通过本机 loopback 控制面配置，并由当前 Windows 用户 DPAPI 加密持久化，Agent 不读取或回显其明文。
- 授权不包含破坏性 Command、生产业务数据写入、服务器或虚拟机配置变更、关闭安全控制、向公共服务上传、替换批准 remote、force-push 或删除远端内容。
- 授权变化、实际执行状态和证据结论直接更新到本文件。授权本身不是执行证据，也不改变任何验收结论。

## 1. 当前开发状态

- 当前工作基线：`main` 已包含 PR #55 的认证监测后续合并结果；后续改动继续从最新 `main` 创建 topic branch。
- 协作默认：日常开发完成本地修改、验证和 Git commit 后停止，不自动 push、创建 PR 或合并；只有项目所有者明确要求更新远程或发起 PR 时才执行远端交付。
- PR #52、#54、#55 均已通过 `quality` 并按 `--rebase` 合并；本地 `main` 与 `origin/main` 当前均为合并后的提交。
- 当前唯一正式输入是 [`reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md)。两份 2.0 之前的旧方案已删除，仓库文档、目录树和事实路由均已迁移到 2.0。
- .NET Runner 对公开入口继续使用无状态 HTTP；受保护 `/api/*` 请求经独立 Node Playwright persistent-context bridge 复用人工登录的 Django Session。Bridge 只通过 stdin/stdout 传递脱敏请求/响应，不导出 Cookie、`storageState` 或 Token；不能把 `X-Device-MAC` 单独视为认证成功。
- 认证流程使用独立 Playwright 持久浏览器轨道；只接受绝对路径 `CFD_MONITOR_PROFILE_DIR` 和显式启用开关，目标、未登录门禁、SSO、`/api/me`、Floating 页面和固定无工具文字 AI 流程均为固定合同。

## 2. 前后台与页面同步

- 后台新增 `GET /api/auth-monitor/status`，只返回脱敏状态、布尔值和固定枚举；不会输出账号、设备值、Prompt、回复正文、Cookie、Token 或 Provider Key。
- ProofBoard 已显示认证结果、Profile、Session、未登录门禁、认证后 Floating、`/api/me` 脱敏判断、固定文字 AI、SSE 终态、工具调用、无需 Provider/Model/API key、会话恢复、失败阶段和下一步。
- 受保护场景卡明确区分无状态 HTTP Runner 与持久浏览器认证轨道；未具备认证 Session 时不能创建目标请求。
- AI 人工证据已用 `provider_or_key_input_not_required` 替代旧 Key 语义。新 `PASSED` 材料必须为 `true`；历史材料的 `null` 只读兼容并显示“历史材料未记录”，不会回写历史证据。
- 状态门户独立显示同一认证摘要，并明确说明认证浏览器轨道不计入八项固定检查总状态。
- 页面当前真实展示已通过 Chromium 复核，截图位于 `output/playwright/final-proofboard.png`、`output/playwright/final-proofboard-evidence.png` 和 `output/playwright/final-status-portal.png`。

## 3. 当前本机运行态

- `127.0.0.1:43120`：本项目 `CFDServiceBlackbox.exe`，PID `12436`；`GET /api/status` 返回 `READY`，无 active run。已通过统一启动器显式注入 `C:\Users\w_ankaieryasen\AppData\Local\CFDServiceBlackbox\AuthMonitorProfile`。
- `127.0.0.1:43121`：本项目 `CFDServiceBlackbox.StatusPortal.exe`，PID `30588`；总状态仍以门户实时读取为准。
- 后台当前配置允许已登记目标和各受控轨道；执行事实仍以对应 run 或脱敏监测记录为准。
- PID、监听和状态均属易变事实；继续操作前重新确认进程路径和 API 响应。

## 4. 已执行的正式入口事实

- 最新公开 Foundation：`run_id=751dd891-6a90-486c-9b9d-bb71f39c29c8`，`service.blackbox.foundation.v3`，`PASSED`，`evidence_integrity=VERIFIED`，4/4，`target_accessed=true`。
- 当前 `runtime/blackbox-runs/runs/` 共保留 132 个历史 run 目录；继续取证时按唯一 `run_id` 读取，不把总数当作通过数量。
- 上述 Foundation 只证明该次固定公开合同通过，不代表认证、AI、Revit、WebSocket、Command、业务 Oracle 或完整切流通过。
- 最新认证监测时间：`2026-09-09T19:54:48.433+08:00`；结果为 `Re-authentication required`。
- 该次监测已配置持久 Profile、已访问固定正式入口、未登录门禁已检查且通过；`/api/me` 未确认身份，认证后 Floating 未检查，AI 请求未发送，也没有创建 .NET run。
- 下一步需要项目所有者在原 Profile 中完成密码或 MFA；之后可复用同一 Profile 重跑固定认证与 AI 监测。

## 5. 已完成验证

- .NET 主项目：273/273。
- .NET 状态门户：56/56（含认证摘要单独失败不拖累八项主状态的回归测试）。
- ProofBoard Vitest：132/132；Playwright E2E：10/10。
- 状态门户 Vitest：38/38。
- 认证 Playwright fixture：10/10。
- Repository hygiene 与 `git diff --check` 通过。
- 最终扫描确认两份旧 test 文档、旧 Key 证据字段、旧 Key 通过条件以及不受支持的 Session 失败状态字面量均无残留。
- NuGet 仅有无法读取漏洞源的 `NU1900` 警告；没有构建或测试失败。上述本地结果不是现场业务 PASS。

## 6. 尚未闭环

- 当前认证 Session 仍需本人重新认证，因此固定 AI 回复、SSE 终态、无工具调用和会话恢复还没有新的正式现场证据。
- Revit 2019 安装/启动、Executor enrollment、专用测试身份 WebSocket Authority、断线恢复、唯一 conversation 绑定、只读 Command、独立 Revit Oracle 和 P0/P1 最终闭环仍需继续执行或取证。
- 状态门户八项细分覆盖与认证摘要是两条独立投影；任何一项页面显示、HTTP 200、`READY` 或单轨 `PASSED` 都不能单独写成正式切流 PASS。

## 7. 下一步

1. 后续改动从最新 `main` 创建 topic branch，本地提交并完成验证；只有项目所有者明确要求更新远程时，才推送、创建 PR、等待 `quality` 并按线性历史合并。
2. 由项目所有者在原 `CFD_MONITOR_PROFILE_DIR` Profile 中完成 SSO/MFA 后，重跑固定认证监测，保存新的脱敏状态并复核 ProofBoard 与状态门户。
3. 认证通过后继续固定无工具文字 AI、SSE 终态与会话恢复；再按独立门禁推进 WebSocket、Revit、只读 Command 和业务 Oracle。
4. 每项继续使用唯一证据记录；不得用历史结果或其他轨道结果补写未执行步骤。

## 8. 2026-09-11 本轮执行更新

- 状态门户前台已将 SSO 区域收敛为单一“SSO 登录认证”结果；八项检查默认折叠到状态历史下，展开后各历史竖条可直接打开对应检查详情。
- 修复 `AuthenticatedBrowserTransport` 对同一 Edge Profile 的并发竞争：按规范化 Profile 路径使用进程内 `SemaphoreSlim`，避免两个 bridge 同时占用 persistent context 导致 `AUTHENTICATED_BROWSER_TRANSPORT_FAILED`。
- Agent `command/schema` 验证器兼容正式响应的 `availability=online`、`registration_status=registered`、`is_destructive=false` 组合，同时保留旧 `available=true` 合同并继续拒绝离线或破坏性响应。
- Node bridge 与 .NET 之间的响应正文改用受控 Base64 字段传输，避免 SSE/Unicode 内容在进程边界造成 JSON 解析错误；Cookie、Token 和完整响应仍不写入证据。
- 自动化 `service.blackbox.ai-command-orchestration.v1` 现仅保留两个只读 Command 的确定性编排检查；目标服务未保证本轮创建可枚举的新会话，因此会话持久化/恢复子步骤已删除，改由认证浏览器人工轨道复核。`conversation_id_present`、`conversation_present` 及独立 v2 监测入口均已退休。
- 完整主线 run `f46d8df0-9e17-462c-80b6-2d3df3550e23` 因目标端 `F3-P003-AGENT-STATE` 一次连接失败按零重试规则停止；随后 run `d27e0948-1498-4ce2-bee7-c5e70df97ab6` 的 46 项全部 `PASSED`、证据完整性已验证。
- 认证浏览器轨道的 Agent/Command 与 Command concurrency 新 run 已通过；AI 编排新 run 的两个 Command 顺序校验已通过。目标服务未创建可枚举的新会话，自动化会话持久化子步骤已删除，改由认证浏览器人工轨道复核。
- 本轮验证：.NET `276 + 56`、ProofBoard `134`、状态门户 `38`、认证 fixture `10` 全部通过；前端 typecheck/lint/build 与 Repository hygiene 通过。NuGet 仍有 `NU1900` 漏洞源不可达警告。

## 9. 2026-09-11 分支整合与远端交付

- PR #54（认证监测主线）已通过 `quality` 并按 `--rebase` 合并，远端合并提交为 `17c80dd`。
- 发现原本地分支仍有 4 个未推送提交，已从最新 `main` 建立 `codex/auth-gated-followup`，按原顺序 cherry-pick 并通过 PR #55 的全部 `quality` 检查；PR #55 已按 `--rebase` 合并，远端合并提交为 `912f690`。
- 本地 `main` 已 `fetch --prune` 并 `merge --ff-only origin/main`，当前与远端一致且工作区干净。
- 已删除 9 个已整合的本地 topic/feature 分支；对应远端分支保留，未执行远端分支删除。

## 10. 2026-09-11 状态门户定时批次统一投影

- 状态门户现从同一份 `/api/runs` 历史读取最新 `automated-suite-v1` 定时批次；`PASSED + VERIFIED` 时，“最近完整检查”使用该批次完成时间，不再只依赖 `monitor-suite-v1` 子 run。
- 46 项批次按登记的 `F3/R1/E3/C3` 步骤前缀安全映射到七类细分；本机复核结果为定时批次直接覆盖 `5/7`，再用后台最近可验证的 AI 与技能包场景结果补齐到 `7/7`。历史条按日保留绿色、黄色和灰色：当前日存在正常、需关注和未覆盖记录时显示黄色，不再把整条历史压成灰色。
- 2026-09-11 17:01:03（北京时间）接口复核：定时计划 `HEALTHY`，摘要“运行终态 PASSED，证据 VERIFIED。”，`last_complete_check_at_utc=2026-09-11T09:01:03Z`，门户 43121 已重启并确认运行文件属于本项目。
- 状态门户回归：.NET `58/58`、Vitest `38/38`、typecheck/lint/build 通过；NuGet 仍有 `NU1900` 漏洞源不可达警告。上述结果和定时批次均不是正式切流 PASS。

## 2026-09-14 SSO 历史展示修复（侧会话）
- 门户认证历史原先将整体 result=Fail 当作登录失败；现复用 session_state 与 identity 的登录判定。9 月 11 日记录为已认证、失败阶段为固定文字 AI，显示“上次登录认证正常”并保留检查时间，不宣称当前会话仍有效。
- 认证相关前端测试 12/12 通过，production build 通过；已将静态产物部署到当前门户 wwwroot，HTTP 200 返回的新 JS 已确认包含修复，无需中断后台。
- 当前定时测试授权为 2026-09-11 13:36 至 2026-09-17 13:36（北京时间），不是 SSO Cookie 有效期。认证请求继续使用原 persistent Profile，未修改 SSO 服务端过期策略、未复制 Cookie、未扩大测试授权。

## 2026-09-14 分支整合与远端交付
- 本地状态门户与 AI 连通性改动从整合 topic 分支提交 PR #57；两条 `quality` 检查均通过，PR 按 rebase 线性合并。
- 远端 `main` 当前提交为 `eb269f6`，本地 `main` 已 fetch 并与 `origin/main` 祖先一致（0 ahead / 0 behind）。
- 本次未删除远端 topic 分支；本地已删除整合分支，其他历史 topic 分支保留以便追溯。

## 2026-09-14 AutoCAD 合同与 76 项自动验收修复

- 正式服务器的 production 更新查询已新增 AutoCAD 信息。冻结 case ID `R1-P009-UNSUPPORTED-SOFTWARE` 与 46 项主线形状保持不变；HTTP 200 时改为严格校验 `software=autocad`、`channel=production`、canonical 主机下独立 AutoCAD production ZIP 路径、正数包大小、64 位 SHA-256 和敏感字段为空，同时继续兼容旧服务器的 `400 unsupported_production_software`。
- Command concurrency 失败根因是认证 Transport 按 Profile 锁串行启动两个 persistent-context 进程，导致两个目标请求没有近同时进入服务器。现由一个认证浏览器上下文在一次 page-side `Promise.all` 中提交两个冻结只读请求；仍保持零重试、独立 request ID/终态/content 校验和原目标超时。
- 修复后的现场并发 run `143cf30a-3ecf-4330-94de-45d7692590ab` 为 `PASSED + VERIFIED`，4/4；先前诊断 run `a62c1de0-93ea-4c6c-b3e6-7a12717d0f1f` 与桥脚本回归诊断 run `cc88b401-9596-46dc-bb2e-3a452087661c` 保留为失败事实，不覆盖、不删除。
- 新 76 项组合已全部 `PASSED + VERIFIED`：主线 46 项 `b73bbec6-806f-425f-b7d2-938ef203c7e7`；并发 4 项见上一条；SSE 3 项 `b141489f-b58c-4b29-b3f4-cd52d3eb28e5`；AI→Command 3 项 `57f81ca9-4dbe-4400-9b55-9eaf94611436`；技能包 14 项 `093952a6-bd94-46f5-a113-c368d3cc175b`；Agent/Command 5 项 `9a30f48f-df5e-4365-bbe2-34d3201531d8`；AI 连通性 1 项 `4a7b86b0-eaf3-4f42-afb0-6786c2074f7e`。
- 本地质量门：ProofBoard 134/134、状态门户前端 42/42、.NET 主测试 279 通过及 4 个既有显式跳过、.NET 门户 58/58、认证 fixture 10/10；两个前端 typecheck/lint/build、Release restore/build、Repository hygiene 和 `git diff --check` 均通过，build 为 0 warning/0 error，本轮 NuGet restore 未出现 `NU1900`。
- `Start-CFDServiceBlackboxBackend.ps1` 修复了已确认本项目监听并停止后仍落入“未知进程”异常分支的问题。上述 76 项只构成本次登记自动化轨道通过，不替代 Revit 模型业务 Oracle、WebSocket 专用身份、客户端安装/升级、断线恢复或正式切流总验收。

## 2026-09-14 状态门户最近结果与交互修复

- 门户首屏在总体状态后直接展示八项最新检查结果；每行显示最新可映射结果、时间和原因，整行点击打开只读测试步骤、断言与该项近 14 天历史。
- 聚合器不再固定优先旧 monitor 或定时结果，而是在 monitor、`automated-suite-v1` 定时批次和独立 `MANUAL` 结果中按实际时间选择每项最新记录；近期记录同时纳入已结束的独立检查，并过滤不完整且结论未知的旧轮次。
- 原“最近完整检查”改为“最近一次检查”，时间取上述三类已结束记录的最新值；本机当前显示 `2026-09-14 15:07:15`、结果正常。原“近三天检查次数”改为正常结果/全部结果比值；当前为 `9 / 26`。
- `2026-09-14 12:00:07` 来自已结束但结果为 `ERROR + VERIFIED` 的定时批次，不是“暂无”；其可映射的服务入口和安装更新项仍如实显示需关注。当前整体状态仍为 `ATTENTION`，本次状态有效期显示“需复核后确认”。
- 已确认 `127.0.0.1:43121` 监听属于本项目后完成重启；状态门户 Vitest `45/45`、.NET 状态门户 `60/60`、主项目 `279` 通过且 `4` 项既有显式跳过、ProofBoard `134/134`，两个前端 typecheck/lint/build、解决方案 restore/build/test 和 `git diff --check` 均通过。浏览器已实测首屏双列结果、关键指标、近期记录及详情弹窗；本轮未创建新的正式 run。

## 2026-09-14 状态门户九项首屏与按日历史

- 已删除“当前概览”大卡，门户进入后直接以“最近一次运行结果 / 九项检查结果”为首屏主体；八项固定检查与独立 `SSO 登录认证` 同列展示，SSO 不计入后端固定套件 `total_checks=8` 或总体状态。
- SSO 行可打开只读登录认证详情，只展示认证环境、受保护入口和登录身份；不展示固定文字 AI、Provider、Key 或敏感身份值。覆盖指标显示九项结果覆盖，并明确其构成为八项固定检查加一项独立 SSO。
- 状态历史 14 个日期条均可点击；日期弹窗展示当天八项固定检查的聚合次数和状态，并仅在 SSO 观测时间确实落在所选上海日期时显示登录结果，其他日期明确显示当天无 SSO 记录，不用当前结果倒填历史。
- 单项“最近一次结果”详情已移除近 14 天趋势，只保留本次检查时间、用时、测试项和断言；所有多日信息统一归属状态历史。
- 已确认 `127.0.0.1:43121` 监听属于本项目后重启并返回 HTTP 200；状态门户 Vitest `50/50`、ProofBoard `134/134`、.NET 状态门户 `60/60`、主项目 `279` 通过且 `4` 项既有显式跳过，两个前端 `npm ci`、typecheck/lint/test/build、解决方案 restore/build/test 与 `git diff --check` 均通过。真实浏览器已验证九项首屏、9 月 14 日当天九项弹窗，以及单项详情不再出现 14 天趋势；本轮未创建正式 run。

## 2026-09-14 状态门户分项历史折叠与首屏顺序

- 页面顺序固定为“关键指标 / 一眼判断运行情况”→“最近一次运行结果 / 九项检查结果”→“状态历史”→“近期记录”；加载骨架与正式页面保持同一顺序。
- 状态历史保留总体 14 天竖条，并在其下增加九个默认收起的测试项历史行；每行显示测试项名称、当前状态和近 14 天记录数，展开后展示该项自己的 14 根日期竖条，点击日期仍打开当天九项情况。
- 八项固定检查直接使用各自 `history_days`，不再把多日趋势放回最新结果详情。SSO 仅在 `observed_at_utc` 对应的上海自然日显示一次真实认证观测，其他日期保持未知且 0 次，不倒填历史。
- 状态门户前端 typecheck、lint、Vitest `52/52`、生产构建与 `git diff --check` 均通过；Debug 状态门户构建 0 warning/0 error，已核对监听进程归属后重启 43121 并返回 HTTP 200。真实浏览器已验证上述页面顺序、九项默认收起以及展开后的单项 14 天竖条；本轮未创建正式 run。

## 2026-09-14 状态门户完整验收批次同步修复

- 修复 `StatusSnapshotAggregator` 对手动 `service.blackbox.acceptance-suite.v2` 完整批次的投影：按 F3/R1/E3/C3 步骤映射到服务入口、安装更新、Agent、Executor、命令隔离五项，并以步骤状态和证据完整性计算分项结果；不再回退到旧定时批次。
- 43121 已核对为本项目进程并重启加载新程序集。当前接口显示服务入口、安装与更新、Agent、Executor 均为 `HEALTHY @ 17:46:10`；命令隔离为 `HEALTHY @ 17:46:18`；AI 编排为 `ATTENTION @ 17:46:29`，与后台失败 run 一致。AI 连通性与技能包仍显示 15:07，因本次完整批次未覆盖这两条独立轨道。
- 验证：状态门户 .NET 测试 `61/61`、Vitest `52/52`、typecheck/lint、解决方案 Release build（0 warning/0 error）均通过；本轮未创建新正式 run。

## 2026-09-15 完整检查后认证同步与 AI 详情修复

- 完整自动检查 run 进入终态后，前台自动刷新运行历史、场景、状态、验收记录和认证摘要；不再需要手动刷新页面才能看到最新数据。
- 新增受本机控制能力保护的固定 `POST /api/auth-monitor/run` 入口。前台完整检查结束后串行触发一次认证浏览器监测，SSO 仍作为独立轨道展示，不计入 46 项 suite 总数；认证结果写入原子脱敏摘要后由前台轮询更新。
- 状态门户读取受控错误字段并为无 steps 的 AI 编排异常生成“AI 编排启动”失败步骤，明确是否访问目标及为何没有后续断言，不公开异常类型、响应正文或凭据。
- 验证：状态门户 .NET 测试 `62/62`、前端 `134/134`、状态门户 Vitest `52/52`、前端生产构建、解决方案 Release build（0 warning/0 error）通过；43120 已按认证 Profile 重启，AI 会话详情 API 可显示具体失败阶段。

## 11. 2026-09-15 AI 会话链路失败取证

- 手动固定场景 `service.blackbox.ai-command-orchestration.v1` 的 run `abb14b2f-68d9-4583-b6ea-4408a0648b81` 在 `E3-P010-STATUS`、`E3-P011-REGISTRY` 通过后，于 `A2-P016-ORCHESTRATION` 失败；HTTP 200 和 SSE 终止帧存在，但两个 `command/run`、assistant 文本和固定命令顺序均未形成。
- 使用原持久认证 Profile 对同一冻结请求做脱敏桥接复核，`/api/me` 为 `authenticated=true`；SSE 原始形状稳定为 2 帧：`type=error`（“AI 服务初始化失败，请稍后重试”）和 `type=done`。因此本次根因是正式目标 AI 服务初始化失败，尚未进入 Command 编排，不是本地 SSE 解析或登录态误判。
- 本轮未修改代码；为确认根因仅通过原认证桥接重复发送一次同一冻结请求，结果相同。该失败仅记录为目标端事实，不能用此前 AI 编排通过 run 覆盖。

## 12. 2026-09-15 SSO 时间同步与前台文案

- 状态门户已移除“8 项固定检查 + 1 项独立 SSO 登录认证”重复提示；“九项检查结果”与 SSO 独立行仍保留，避免丢失结果入口。
- 定时完整检查成功收尾后，后台现在自动启动一次独立认证监测；监测失败不会改变已记录的套件终态。这样下一次门户轮询会读取新的 `observed_at_utc`，SSO 历史竖条落在真实观测日期，不回填旧日期。
- 本轮通过本地控制能力手动触发一次认证监测，结果为 `Fail / 固定文字 AI`，时间已更新至 `2026-09-15`；门户接口的 SSO 时间与当天历史范围已同步。失败原因仍是目标 AI 初始化问题，不能写成认证通过。

## 13. 2026-09-15 状态门户分项历史按项查看修复

- 总体状态历史与分项历史的日期点击已分流：总体竖条继续展示当天九项汇总；八项固定检查各自的竖条只展示所点击测试项；SSO 竖条只展示当天 SSO 登录认证结果。
- 状态门户 Vitest `53/53`、ProofBoard `134/134`、.NET 状态门户 `62/62`、主项目 `280` 通过且 `4` 项既有显式跳过；两个前端 `npm ci`、typecheck、lint、test、build，解决方案 restore、Release build、test 与 `git diff --check` 均通过。
- 已核对 `127.0.0.1:43121` 监听属于本项目后重启。真实浏览器确认服务入口分项弹窗仅有一项、SSO 分项弹窗仅有一项、总体弹窗仍有九项，控制台 0 error；本轮未创建新的正式 run。

## 14. 2026-09-15 检查详情业务化精简

- 状态门户普通检查详情已将“测试项与断言”收敛为“本次检查链路”：不再展示底层步骤说明和逐条技术断言，而是按检查类型汇总为少量业务节点；未被既有分组识别的异常状态仍以“其他检查环节”保留，避免精简展示掩盖问题。
- 八项固定检查与独立 SSO 登录认证的详情标题下均新增一句测试目的说明。“安装与更新”从现场 35 个底层步骤汇总为下载页面、安装包、更新包、版本保护、异常拦截 5 个节点。
- 已核对并重启本项目 `127.0.0.1:43121` 进程，HTTP 200。真实 Chromium 在 `711 × 887` 视口确认说明文字可见、5 个链路节点正常、技术详情为 0、控制台 0 error；截图为 `output/playwright/status-portal-install-update-detail.png`。
- 完整质量门通过：ProofBoard Vitest `134/134`、状态门户 Vitest `56/56`；两个前端 `npm ci`、typecheck、lint、build 全部通过；解决方案 Release restore/build/test 通过，build 为 0 warning/0 error，测试 `342` 通过、`4` 项既有显式跳过。本轮未创建正式 run，上述结果不是现场业务 PASS。

## 15. 2026-09-15 检查链路按需展开

- “本次检查链路”的每个一级业务节点现为默认收起的整行点击区域，带展开箭头；点击后只显示该节点的“主要检查内容”，再次点击收起。子项只解释检查范围，不单独标记通过，节点状态仍是该组结果的唯一状态表达。
- 八项检查均使用固定业务文案；补齐 Agent 独立检查、Command 隔离和历史 AI 会话步骤的来源映射。旧验收批次中的单项 Command 结果不会再被描述成“两项并行执行”，未知步骤也不会回显原始技术名称。
- 已核对并重启本项目 `127.0.0.1:43121`。真实 Chromium 在 AI 会话详情中确认节点可展开与收起、4 条业务检查内容可见、原始技术断言为 0、控制台 0 error；截图为 `output/playwright/status-portal-ai-chain-expanded.png`。
- 完整质量门通过：ProofBoard Vitest `134/134`、状态门户 Vitest `63/63`；两个前端 `npm ci`、typecheck、lint、test、build 全部通过；解决方案 Release restore/build/test 通过，build 为 0 warning/0 error，测试 `342` 通过、`4` 项既有显式跳过。本轮未创建正式 run，上述结果不是现场业务 PASS。

## 16. 2026-09-16 全天每小时调度

- 固定计划新增 `HOURLY`：每天全天、包括周末，以 `time_local` 的分钟位为锚点每 60 分钟一次，不受旧 `09:00–18:00` 工作窗口限制；`DAILY` / `WEEKDAYS` / `HOURLY_WEEKDAYS` 保持兼容，仍不接受任意 Cron 或自定义 interval。
- 当前 `automated-suite-v1` 已保存为 `enabled=true / cadence=HOURLY / time_local=00:00 / weekdays=1–7 / window=00:00–23:59`。上一轮 run `2b053066-1f78-4da4-8b34-d41386d31510` 因 `F3-P003-AGENT-STATE / TARGET_TIMEOUT` 以 `INCONCLUSIVE + VERIFIED` 结束；复核该终态证据后已通过固定 resume 入口恢复未来触发，当前为 `READY`，下一次计划时间是 `2026-09-16 12:00 +08:00`。恢复未立即运行、未补跑，本轮未新建正式 run。
- 43120/43121 已核对为本项目进程并重启加载新实现；实时复核为后端 `READY / HTTP 200`、门户 `ATTENTION / HTTP 200`，门户需关注与上述历史暂停一致，不是正式切流 PASS。
- 验证：ProofBoard Vitest `134/134`、状态门户 Vitest `63/63`、.NET 主项目 `283` 通过及 `4` 项既有显式跳过、.NET 门户 `63/63`；两个前端 typecheck/lint/build、解决方案 Release build（0 warning/0 error）和 `git diff --check` 通过。

## 17. 2026-09-16 认证监测恢复与 SSE 超时修复

- 原认证 Profile 之前的 `AUTHENTICATED_BROWSER_SESSION_REQUIRED` 是因当时摘要中 `authenticated=false / account_present=false / device_present=false`；用原 Profile 重新执行后已恢复为 `session_state=AUTHENTICATED`，且手动全量验收 run `f953a368-e6dd-473f-af9a-e4e657fce9ce` 和随后 15:00 定时 run `548064e3-2d1c-4c5b-b4c1-37ffc7e0efc2` 均为 46/46 `PASSED + VERIFIED`。
- 修复 `scripts/Invoke-CFDAuthenticatedMonitor.mjs`：SSE response body 增加硬超时，防止目标流不结束时监测进程无限等待；同时兼容当前 Floating 页的 `.chat-scroll` 并从对话历史中避开 `0 条消息` 占位会话。固定认证监测 fixture `10/10` 通过。
- 当前独立监测可确认登录身份与 SSE `200/done`，但目标页会话恢复仍返回失败；这不再影响调度认证门禁，因为门禁只依赖已确认的身份、账户、设备与 Session。门户整体 `ATTENTION` 仍是这条独立证据需复核，不是 46 项主线失败。

## 18. 2026-09-18 完整检查统一批次

- 新增 `service.blackbox.full-check-suite.v1`，把主线 46 项、AI 连通性 1 项、技能包 14 项和 AI 编排 1 项合并为同一 `run_id` 的 62 项完整检查；`automated-suite-v1` 已切换到该场景，门户按同一批次时间展示八项公开检查，历史 `acceptance-suite.v2` 保持只读兼容。
- 为门户检查摘要增加来源标识：`SCHEDULED_BATCH`、`MANUAL_BATCH`、`INDEPENDENT_CHECK` 等；未被完整批次覆盖时保留真实独立时间，不伪造时间。完整批次覆盖时前台显示“时间统一更新”。
- 现场完整 run `9e46426d-e8c8-4363-af89-7caff47a7c9c` 实际执行 62/62，61 项 `PASSED`，`A2-P016-ORCHESTRATION` 因目标响应超时为 `INCONCLUSIVE + VERIFIED`；门户已显示八项同一批次时间 `2026-09-18 10:09:02 +08:00`。该结果不是完整 PASS。
- 之前因认证 Profile 环境未传入导致的 `ProfileNotConfigured` 已通过项目启动器传入原 Profile 路径修复；当前剩余阻塞是目标 AI 编排超时，调度上一条 10:00 occurrence 因旧认证错误保持 `SUSPENDED`，不能在未形成明确 PASS 前强行 resume。
- 本轮验证：.NET `283` 通过、`4` 项既有显式跳过；状态门户 .NET `64/64`；状态门户 Vitest `63/63`；typecheck/lint/build 和 `git diff --check` 通过。

## 19. 2026-09-18 远程仓库治理

- 已确认远程 `main` 为 `8c60174`，本地 `main` 与 `origin/main` 同步且工作区干净。
- 已删除 13 条已合并或已被合并提交等价覆盖的旧远程 topic 分支；保留 10 条仍对应开放 Dependabot PR 的分支，不把待评估的依赖升级当作垃圾清理。
- 仓库设置已调整为仅允许 rebase 合并、禁止 merge commit 和 squash merge，并开启合并后自动删除 topic 分支；`main` 原有 `quality` 必需检查、线性历史、conversation resolution、管理员强制保护、禁止 force-push/删除保持不变。
- 依赖治理仍按仓库既有策略保持 `disabled_manually`，未擅自重新启用；开放 Dependabot PR 需后续逐项 rebase、验证后合并或明确关闭。

## 20. 2026-09-18 定时完整检查 Profile 继承与 SSE 终止帧修复

- 最近一次定时完整 run `5e36f7f8-75e4-4219-8a20-3607c7f6fbe4`（15:00）曾在 `F3-P003-AGENT-STATE` 因 `AUTHENTICATED_BROWSER_SESSION_REQUIRED / ProfileNotConfigured` 失败；根因是新 Shell 启动后台时没有传入 `CFD_MONITOR_PROFILE_DIR`，而启动器复用了旧 READY 进程。
- `Start-CFDServiceBlackboxBackend.ps1` 现保持显式参数/环境变量优先；两者为空时，仅当固定外部目录 `%LOCALAPPDATA%\CFDServiceBlackbox\AuthMonitorProfile` 存在且 `runtime/auth-monitor/status.json` 的脱敏 `profile_configured=true` 时自动采用该 Profile。并已加入 Repository hygiene 静态回归断言。
- `BlackboxResponseValidator` 现允许无 `data` 行的 SSE `event:done` 终止帧，只要终止标记位于第二个固定 Command 之后；新增回归测试，未放宽 Command 数量、顺序或敏感字段门禁。
- 重启后的后端 `READY` 且完整检查 `blocked_reason=null`。现场完整 run `92a3b58b-f4a6-4736-b971-f5d2e9857d38` 实测 `62/62 PASSED + VERIFIED`，`FULL_CHECK_SUITE_ALL_PASSED`；`F3-P003`、AI 连通性、技能包和 AI 编排均通过。此前手动 run `be955984-604b-41c3-9cd9-70e86b269fc1` 的唯一失败为本地终止帧解析过严，已由后一轮验证覆盖。

## 21. 2026-09-18 SSO 时间与完整批次同步收尾

- 状态门户的 SSO 展示时间现在始终跟随最近一个终态 `service.blackbox.full-check-suite.v1` 批次；认证事实仍来自脱敏认证摘要。即使完整批次后又产生独立浏览器探测，也不会把 SSO 行时间推迟而造成与其他八项不同步。
- 已删除旧的浏览器检查排除说明；真实 Chromium 页面核对显示九项均为最新完整批次 `2026/09/18 16:01:34`，SSO 行与八项完整批次时间一致。
- 回归与现场验证：状态门户聚合器 `67/67`、前端 `64/64`，主项目 `269` 通过及 `18` 项既有显式跳过；两个前端 typecheck/lint/test/build、解决方案 restore/Release build/test、Repository hygiene 和 `git diff --check` 均通过。

## 22. 2026-09-18 认证会话恢复与门户文案收尾

- 认证监测失败根因是外部 Floating 页面在 reload 后会规范化会话标题，旧逻辑用标题相等判断恢复，导致 `conversation_restored=false`；现改为选择有消息的最新历史项，并以固定请求在页面中重新渲染作为恢复证据。真实固定 Profile 复核返回 `Pass`、SSE 正常终止、会话恢复成立。
- 状态门户聚合器不再把补充性的 Floating 可见性误当成认证通过硬条件；认证身份、受保护入口、SSE 和会话恢复通过即可投影 `Pass`。SSO 文案改为明确区分“登录身份已确认”和“固定文字 AI 会话探测”两部分，详情目的说明同步更新。
- 验证：认证监测 fixture `11/11`、状态门户前端 `64/64`、状态门户聚合器 `68/68`、主项目 `269` 通过及 `18` 项既有显式跳过；真实后端重启后 `READY` 且认证摘要 `Pass`，真实 Chromium 控制台 0 错误。

## 23. 2026-09-20 完整批次现场复核

- 已在正式服务器切流后的环境中按前台“运行全部检查”对应的本机控制链路触发完整批次。10:00 定时 run `a546e173-abe6-4716-9c66-968e9445bbe6` 与 10:07 手动 run `880c7f82-f7b4-4e3e-b490-01936748adea` 均实际访问目标并执行 62 项：61 项 `PASSED`，唯一失败为 `A2-P016-ORCHESTRATION / CONTRACT_ASSERTION_FAILED`；两次终态均 `FAILED + VERIFIED`。
- 手动批次结束后已按前台收尾流程触发认证监测；认证摘要为 `Pass`，观测时间 `2026-09-20 10:08:41 +08:00`。状态门户聚合已更新到完整批次时间 `2026-09-20 10:07:37 +08:00`，覆盖 8 项，整体仍为 `ATTENTION`，原因是 AI 编排失败，不是前台缓存未刷新。
- 前台按钮实际使用本机控制能力后调用固定 `POST /api/runs`，批次结束再调用固定 `POST /api/auth-monitor/run`；本轮按同一受控链路执行，未扩展任意 URL、Prompt 或 Command。
- 之后通过 ProofBoard “运行全部 76 项检查”按钮实测串行流程：主线 `31a406c9-672b-4702-b60f-a67fcd334ff4`、Command concurrency `15041fc3-c83d-4737-904f-fc2054932d5a`、SSE 负例 `54f6565f-0567-4b6a-9205-c176cfb4763c` 均通过；AI 编排 `f7cda81d-754a-42bc-a52f-23334f8fc54e` 在 `A2-P016-ORCHESTRATION` 失败。页面按首个非通过停止，已将卡片时间更新为 `2026-09-20 10:18:31 +08:00` 并展示失败提示；Agent/Command 外部接口、AI 连通性和技能包等后续项未启动。

## 24. 2026-09-20 状态门户固定一键测试代理

- 43121 顶部“一键运行测试”已改为同页按钮：点击后由状态门户固定代理启动 43120 的 `POST /api/quick-test`，轮询 GUID 运行摘要并在完成后刷新门户；不再跳转到 43120 ProofBoard。
- 允许的门户控制路径仅为 `GET /api/quick-test/status`、空请求体 `POST /api/quick-test` 和 GUID `GET /api/runs/{runId}`；不接受 scenario、URL、Header、Command 或请求体，其他写方法仍返回 405。IIS/ARR 示例与部署自测已同步该白名单。
- 前台刷新会读取后台冷却状态并恢复“冷却中（N 秒）”；本轮未通过门户实际启动新的完整 run，仅验证了 43121 状态代理、请求体拒绝、其他写方法拒绝和新构建资源。
- 验证：状态门户 Vitest `66/66`、前端 typecheck/lint/build、状态门户部署工具离线自测、解决方案 Release build（0 warning/0 error）与 test（主项目 `273` 通过、`18` 项既有显式跳过；状态门户 `69` 通过）均通过；43121 已核对为本项目 Debug 进程并重启加载新资源。实现提交 `a056687`，随后补齐 AI 状态页同样保留一键测试按钮。

## 25. 2026-09-20 最近批次状态卡口径修正

- 发现“运行与证据”卡片把后台全局 `environment_ready` / 运行环境 `DEGRADED` 直接展示成“部分需关注”，即使最近一次 8 项公开检查全部 `HEALTHY` 且 `evidence_healthy=true`。根因是旧调度/运行条件与最新手动批次共用一个展示结论。
- 前端现在优先按最近 8 项公开检查的状态和证据判断该卡片：全部正常且证据有效显示“均就绪”；仍保留状态未知、部分结果和证据异常的提示。后台整体状态字段不被篡改，详情与历史仍可继续显示旧调度需复核事实。
- 新增回归测试覆盖“旧运行环境降级 + 最新批次全部正常”的场景；状态门户 Vitest `67/67`、typecheck/lint/build 通过。当前实机接口核对为 `latest_checks_healthy=true`、`evidence_healthy=true`，页面卡片预期“均就绪”。提交 `b864d05`。
