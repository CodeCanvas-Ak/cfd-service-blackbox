# 下一会话交接

更新时间：2026-08-28（Asia/Shanghai）。

## 0. 当前结论

- 当前正式基线固定为 Autodesk Revit 2019、Executor 2.0.6、正式 FQDN/短主机默认 HTTP 80。所有者明确决定只按实际 Revit 2019 验收；下载页中的 2020–2024 宣传范围不作为本轮自动化阻断，也不能据此宣称这些版本已验收。
- 已在当前安装包生成的专用 Revit 身份下创建 schema v2 批次 `ab_72f9a42d456142adbc07597a64ddd8e4`。五条自动轨道均已关联同一环境、终态 `PASSED`、`evidence_integrity=VERIFIED` 的唯一 run：
  - Foundation：`3cbaac7a-1403-43e3-a58a-a9825992278f`，9/9；
  - Release：`8c36637e-51d1-4943-85c5-35684b596860`，34/34；
  - Executor：`ce8794d7-e6b2-4a4c-aebf-7e7275439923`，2/2；
  - Command：`d92c18f3-79be-4135-b096-70b898869e86`，3/3；
  - SSE negative：`88c46ac1-ecae-422c-9532-5da2ef2d24cb`，3/3。
- 批次状态仍为 `INCOMPLETE`，不是完整业务 PASS，也不是切流授权。12 条人工/外部轨道尚未以受控证据闭环；尤其自动 Command PASS 只证明固定只读协议和输出 schema，不替代活动文档/视图值与模型未修改的独立 Revit Oracle。
- Setup/Update 已按批准的大小和 SHA-256 在内存中流式核验；canonical Setup 与兼容 Setup 字节一致，Setup 为 PE/MZ、Update 为 ZIP。制品未长期保存，完整摘要未写入仓库或交接。

## 1. 现场历史与不可改写边界

- 旧批次 `ab_080c427ba37342748cd98fe5be27bcd9` 冻结的是更换 Revit 注册身份前的设备指纹。新身份的 Executor run `2795bb7e-64c1-4e24-a3dc-050d9778e14f` 虽为 `PASSED/VERIFIED`，但关联被 `ACCEPTANCE_RUN_ENVIRONMENT_MISMATCH` 正确拒绝；Command run `b20f3ac9-5997-4975-a09b-2456eb243b91` 同样保留为通过但未关联的历史证据。未绕过环境门禁，因此创建了当前新批次并从 Foundation 重新开始。
- SSE 诊断 run `4a51874e-1951-45b7-b5cd-813387302a0e` 为 `FAILED/VERIFIED`：服务返回 pre-stream 400，本地 v2 validator 错误地无条件要求英文 validation 关键词或 SSE terminal。该 run 不覆盖、不重试。
- SSE 诊断 run `26697531-d914-4d54-a40f-f15cd5ae7f20` 为 `FAILED/VERIFIED`：三个固定请求均收到 HTTP 502。该 run 保留为服务端当时状态的历史证据，不关联批次。
- v2 SSE 已修正为：P0-15 POST 携带专用设备身份和 `X-CFD-Client: floating-ui`；未进入 SSE 时接受脱敏受控 400，进入 SSE 后必须以 `done`、`error` 等明确 terminal 结束。旧 S1 validator 语义保持不变。
- 更早的 Foundation、Release、Executor 失败与修复 run 继续保存在 `runtime/`；任何失败或旧身份证据都没有被改写为 PASS。

## 2. 当前实现状态

- Foundation 落地页只验证固定入口、HTML 和错误页启发式；自动证据固定写 Revit 2019，不把营销页更宽版本文案外推为当前验收范围。
- Release 自动轨道验证版本、固定 URL、`package_size`、流式大小和 SHA-256；源码提交、部署来源、反向代理归属由独立发布/人工轨道闭环。
- Executor 状态支持当前真实响应：`software=["Revit"]`，版本、online 和 `last_seen_at` 位于 `executors[]`。
- Registry 以 9 个 distinct `plugin_name` 分组、66 个唯一 online Command 为基线。当前 API 的 `plugin_is_built_in=false`、tier 缺失和 output schema 无 `required[]` 不再产生假阴性；显式非 `best` tier 仍拒绝，固定 Command 仍须 registered/online/non-destructive，输出必须包含 `document_title:string`、`revit_version:string` 和 `active_view:string` 或 `active_view_name:string`。
- Command 仍只允许 `revit.Copilot.Context.GetCurrentDocumentInfoCommand`，90 秒上限、串行、零自动重试。没有扩展任意 Command、URL、Header 或请求体代理。
- SSE 仍只执行 OPTIONS、空对象和非法 JSON，不发送真实 AI Prompt，不创建正常 AI 会话。

## 3. 当前机器与 Git

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`。
- 批准的唯一远端：私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。
- 正式实现与现场事实已通过 [PR #32](https://github.com/CodeCanvas-Ak/cfd-service-blackbox/pull/32) rebase/线性合并，merge commit 为 `e3e90ea`；两条 `quality` 均通过。
- 已确认 PR #26～#31 全部合并后，清理其 6 条历史远端分支和 5 条残留本地分支；PR #32 的 topic branch 也已删除。收口时本地和远端只保留 `main`。
- 本地配置 `blackbox.config.local.json` 继续忽略，不提交。它已启用正式 FQDN/default 80、Revit 2019 / Executor 2.0.6、五条固定现场门禁和批准 release metadata；设备身份及完整摘要不回显。
- 所有者已决定以更新后的 `docs/reference/revit-executor-test-plan.md` 为唯一正式方案，并删除 `docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md`；两项均纳入本轮 PR，仓库索引和事实路由已同步。
- `runtime/`、历史证据、`bin/`、`obj/` 和测试输出未清理、未重写。
- 本轮收口时 `127.0.0.1:43120` 由 PID 37744 监听，命令行已确认是本项目 Release DLL；`/api/status` 为 `READY`、无活动 run、release metadata 已配置，`/api/scenarios` 为 6 个当前场景。Revit 2019 进程 PID 31380 仍在运行。PID 与进程状态易变，下一会话必须重新核对，不能直接信任历史值。

## 4. 验证状态

- Release build：0 warning / 0 error；
- xUnit：206/206 通过；
- `git diff --check`：通过；
- 前端门禁：`npm ci`、typecheck、lint、93/93 Vitest、production build 通过；较早的 10/10 Playwright 仍通过，本轮后续没有修改前端。
- 仓库卫生：通过；旧需求文档删除后的索引、目录树和本地链接已同步更新。

## 5. 仍未完成的正式轨道

以下轨道没有因为五条自动化 PASS 而自动通过：

- release/deployment 来源与反向代理归属；
- clean install / enrollment；
- legacy bootstrap；
- proxy bypass / restore；
- update E2E（无批准的更高语义版本时继续 `DEFERRED_BY_DESIGN`）；
- Command 安全失败；
- Command 独立 Revit Oracle；
- WebSocket 认证、断线与恢复；
- multi-device 隔离；
- Revit/Executor 正常退出与重启；
- 正常 AI SSE / 会话；
- P0/P1 closure 与所有者最终切流授权。

这些轨道只能使用受控证据引用和登记状态，不能凭 Copilot 可访问、HTTP 200、自动 run `PASSED`、本机 `READY` 或用户口头描述伪造 PASS。

## 6. 下一会话第一批动作

1. 按 `AGENTS.md` 先检查 43120 监听进程路径/命令行、`git status --short --branch`、`git remote -v`。
2. 读取本地 `/api/status`，确认无活动 run；不要再重复五条已完成自动轨道。
3. fetch/prune 后核对远端 `main`；不要重新创建或恢复已经清理的 PR #26～#32 topic branch。
4. 若继续人工轨道，先为每条轨道准备合法 `controlled-evidence:` 引用、复核人别名、UTC 时间和独立门禁；正常 AI、WebSocket、多设备、网络中断或更新 E2E 不继承本轮自动化授权。

## 7. 不变安全边界

- 外部 API 只接受登记过的 `scenario_id`，不得扩展为任意目标执行平台。
- 串行、零自动重试；超时、断线或未知结果立即停止。
- 破坏性 Command、Skill/Plugin 安装删除、Provider 配置、会话删除、服务器/XZA/VMware 修改均未授权为本项目自动化动作。
- 不保存或公开完整响应正文、设备身份、Credential、Token、Prompt、Provider Key、授权正文或安装包完整摘要。
- `PASSED`、`VERIFIED`、HTTP 200、服务在线和 `status=completed` 都不能单独构成完整业务 PASS 或切流授权。
