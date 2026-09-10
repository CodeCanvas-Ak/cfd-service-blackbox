# 下一会话交接

更新时间：2026-09-09（Asia/Shanghai）。

## 0. 项目所有者持续执行授权

- 项目所有者已明确确认：其与当前 Agent 是本项目当前开发维护主体；后续完成本项目任务时，对范围内、非破坏、可审计的开发、构建、启动、正式入口访问和受控测试具有持续执行授权，不必逐轮重复申请。
- 持续授权包含：访问方案登记的固定正式入口、运行公开只读合同、在原持久浏览器 Profile 中执行认证监测、发送方案固定的无工具文字 AI 请求，以及在已确认测试环境和非生产项目中执行 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 需要密码、MFA 或本人身份确认时，由项目所有者在原 Profile 中完成。Agent 不读取、导出、复制或持久化 Cookie、Token、Credential、`storageState`、Provider Key 或其他登录秘密，也不切换账号。
- 授权不包含破坏性 Command、生产业务数据写入、服务器或虚拟机配置变更、关闭安全控制、向公共服务上传、替换批准 remote、force-push 或删除远端内容。
- 授权变化、实际执行状态和证据结论直接更新到本文件。授权本身不是执行证据，也不改变任何验收结论。

## 1. 当前开发状态

- 当前工作基线：`main` 已包含 PR #52 的认证适配合并结果；后续改动继续从最新 `main` 创建 topic branch。
- PR #52 已通过 `quality` 并按 `--rebase` 合并；本地与 `origin/main` 当前均为合并后的提交。
- 当前唯一正式输入是 [`reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md)。两份 2.0 之前的旧方案已删除，仓库文档、目录树和事实路由均已迁移到 2.0。
- .NET Runner 对公开入口继续使用无状态 HTTP；受保护 `/api/*` 请求经独立 Node Playwright persistent-context bridge 复用人工登录的 Django Session。Bridge 只通过 stdin/stdout 传递脱敏请求/响应，不导出 Cookie、`storageState` 或 Token；不能把 `X-Device-MAC` 单独视为认证成功。
- 认证流程使用独立 Playwright 持久浏览器轨道；只接受绝对路径 `CFD_MONITOR_PROFILE_DIR` 和显式启用开关，目标、未登录门禁、SSO、`/api/me`、Floating 页面和固定无工具文字 AI 流程均为固定合同。

## 2. 前后台与页面同步

- 后台新增 `GET /api/auth-monitor/status`，只返回脱敏状态、布尔值和固定枚举；不会输出账号、设备值、Prompt、回复正文、Cookie、Token 或 Provider Key。
- ProofBoard 已显示认证结果、Profile、Session、未登录门禁、认证后 Floating、`/api/me` 脱敏判断、固定文字 AI、SSE 终态、工具调用、无需 Provider/Model/API key、会话恢复、失败阶段和下一步。
- 受保护场景卡明确区分无状态 HTTP Runner 与持久浏览器认证轨道；未具备认证 Session 时不能创建目标请求。
- AI 人工证据已用 `provider_or_key_input_not_required` 替代旧 Key 语义。新 `PASSED` 材料必须为 `true`；历史材料的 `null` 只读兼容并显示“历史材料未记录”，不会回写历史证据。
- 状态门户独立显示同一认证摘要，并明确说明认证浏览器轨道不计入七项固定检查总状态。
- 页面当前真实展示已通过 Chromium 复核，截图位于 `output/playwright/final-proofboard.png`、`output/playwright/final-proofboard-evidence.png` 和 `output/playwright/final-status-portal.png`。

## 3. 当前本机运行态

- `127.0.0.1:43120`：本项目 `CFDServiceBlackbox.exe`，PID `34392`；`GET /api/status` 返回 `READY`，无 active run。
- `127.0.0.1:43121`：本项目 `CFDServiceBlackbox.StatusPortal.exe`，PID `7596`；总状态为 `ATTENTION`，七项固定检查当前覆盖 `0/7`。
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
- .NET 状态门户：56/56（含认证摘要单独失败不拖累七项主状态的回归测试）。
- ProofBoard Vitest：132/132；Playwright E2E：10/10。
- 状态门户 Vitest：38/38。
- 认证 Playwright fixture：10/10。
- Repository hygiene 与 `git diff --check` 通过。
- 最终扫描确认两份旧 test 文档、旧 Key 证据字段、旧 Key 通过条件以及不受支持的 Session 失败状态字面量均无残留。
- NuGet 仅有无法读取漏洞源的 `NU1900` 警告；没有构建或测试失败。上述本地结果不是现场业务 PASS。

## 6. 尚未闭环

- 当前认证 Session 仍需本人重新认证，因此固定 AI 回复、SSE 终态、无工具调用和会话恢复还没有新的正式现场证据。
- Revit 2019 安装/启动、Executor enrollment、专用测试身份 WebSocket Authority、断线恢复、唯一 conversation 绑定、只读 Command、独立 Revit Oracle 和 P0/P1 最终闭环仍需继续执行或取证。
- 状态门户七项 `0/7` 与认证摘要是两条独立投影；任何一项页面显示、HTTP 200、`READY` 或单轨 `PASSED` 都不能单独写成正式切流 PASS。

## 7. 下一步

1. 审阅完整 diff，提交当前 topic branch，推送后创建 PR，等待必需 `quality`，解决讨论并按线性历史 rebase merge。
2. 由项目所有者在原 `CFD_MONITOR_PROFILE_DIR` Profile 中完成 SSO/MFA 后，重跑固定认证监测，保存新的脱敏状态并复核 ProofBoard 与状态门户。
3. 认证通过后继续固定无工具文字 AI、SSE 终态与会话恢复；再按独立门禁推进 WebSocket、Revit、只读 Command 和业务 Oracle。
4. 每项继续使用唯一证据记录；不得用历史结果或其他轨道结果补写未执行步骤。
