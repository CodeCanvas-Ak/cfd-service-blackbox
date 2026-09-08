# 下一会话交接

更新时间：2026-09-08（Asia/Shanghai）。

## 1. 当前结论

- 独立内网只读状态门户及部署工具已通过 PR #43 rebase merge，`main` 基线为 `ad64c09`。当前本机位于 topic branch `codex/start-both-local-services`，正在把日常根启动入口改为按顺序启动或安全复用后台与门户；本项尚未提交或创建 PR。
- 现有 ProofBoard 后台继续固定为 `127.0.0.1:43120`，不向内网发布；新门户固定为 `127.0.0.1:43121`，只能由同机企业 HTTPS 反向代理发布。
- 门户只读取后台已有的 GET 状态和 `monitor-suite-v1` 结果，不创建 run、不改变计划、不访问正式目标，也不提供后台跳转或写操作。
- “正常”只在最近一轮七类固定检查完整、全部 `PASSED`、全部 `evidence_integrity=VERIFIED`、运行门禁与计划健康，并且仍在下一预期检查时点加 30 分钟宽限内时成立；缺失、过期、连接失败或不可验证均 fail-closed 为 `UNKNOWN` 或 `ATTENTION`。
- 本轮没有访问正式服务器，没有执行 Revit、Command、SSE、WebSocket 或安装轨道，没有创建新 `run_id`，也没有改写或删除 `runtime/` 中的历史证据。因此当前结果不是正式服务器、Revit 业务或切流 PASS。

## 2. 当前监听与本机状态

- `127.0.0.1:43120`：由本项目 Debug apphost `src/CFDServiceBlackbox/bin/Debug/net8.0/CFDServiceBlackbox.exe` 监听，当前 PID 为 `29228`，本次读取 `/api/status` 为 `READY`。
- `127.0.0.1:43121`：由本项目 Debug apphost `src/CFDServiceBlackbox.StatusPortal/bin/Debug/net8.0/CFDServiceBlackbox.StatusPortal.exe` 监听，当前 PID 为 `40008`。
- 当前门户 API 可读，本次统一入口复核返回 `state=ATTENTION`；这是已有七类结果与运行门禁的保守投影，不是服务离线，也不构成业务 PASS。
- 停止或重启任一进程前必须再次核对监听进程的可执行路径；未知进程不得终止。日常优先从仓库根目录运行 `Start-CFDServiceBlackbox.ps1`，后台或门户单独启动器只用于受控调试。

## 3. 已实现范围

- `src/CFDServiceBlackbox.StatusPortal/`：独立 ASP.NET Core 进程、30 秒缓存、七类聚合、四态状态机、计划周期与过期规则、固定公共 DTO。
- 后台 Client 固定连接 `http://127.0.0.1:43120`，只发 GET，关闭 Cookie、系统代理和自动重定向。
- 公共 API 只有 `GET/HEAD/OPTIONS /api/v1/status-overview` 与 `GET/HEAD/OPTIONS /api/v1/checks/{checkKey}`；所有路径上的 `POST/PUT/PATCH/DELETE` 均返回 `405`。
- `/api/control-capability`、控制面 API、`/runtime/**` 和未知检查均不暴露；`/runtime/**` 不会被 SPA fallback 返回首页。
- 运行步骤只反序列化 `case_id + state`，并按“场景 + 固定 case 白名单”映射业务名称；未知或跨场景 case 被忽略。门户不透传 run/scenario/case ID、message、path、HTTP 状态、observed code、正文或授权信息。
- `status-portal/`：独立 React/Vite 页面，首屏总状态和更新时间、四项关键指标、七项检查、最近五轮、脱敏步骤详情、同构加载骨架、错误恢复和窄屏单列布局。
- 刷新失败时保留上次记录用于上下文，但总状态、检查卡、历史状态点和近期轮次全部中性化为“未知/上次记录”，不会继续显示缓存绿灯。
- `Start-CFDStatusPortal.ps1` 在启动前校验 43121 归属，构建前台与 apphost，后台不可达时仍以 `UNKNOWN` 启动，不代替后台启动。
- `Start-CFDServiceBlackbox.ps1` 现在是日常双进程统一入口：先调用 `Start-CFDServiceBlackboxBackend.ps1` 确保 43120 `READY`，再调用门户启动器确保 43121 在线；两个单独启动器都会校验监听归属并安全复用健康的本项目进程，不会重复启动或终止未知进程。
- 聚合器现在按内部 `run_id` 识别并用活动详情替换历史中的同一条 run，避免合法运行中状态因重复记录误报 `ATTENTION`；最近完整轮次从全部已读取轮次寻找，最近五轮仅用于展示。
- cadence 只作为预期复核周期，即使执行计划保持禁用也可计算有效期；这不会启用计划、创建 run 或暗示七类主线自动执行。后台状态、指标、历史或计划 DTO 缺少必需字段时整次读取视为不可信并转 `UNKNOWN`。
- 新增独立门户 Release 发布器、跨机部署验收脚本、PowerShell 5.1 离线自测与 fail-closed IIS/ARR 示例。候选/正式包不含 43120 apphost 或 IIS in-process 配置，固定记录 `field_acceptance=NOT_EXECUTED`。
- Solution、CI、Dependabot、仓库卫生、离线 SBOM/许可证清单及 README/架构/测试/威胁模型/运行手册已同步覆盖门户。

## 4. 本轮验证

- 原 ProofBoard：`npm ci`、typecheck、lint、117/117 Vitest、production build、10/10 Playwright 通过。
- 新门户前端：`npm ci`、typecheck、lint、16/16 Vitest、production build 通过。
- .NET SDK：`8.0.423`；Solution Release build 通过，原项目 253/253 测试、门户 47/47 测试通过。
- 门户 API 测试覆盖公共字段白名单、无 Cookie、四种写方法在四类路径上的 405、runtime 404、根页面和生产 JS 资产可读取。
- 恢复工具、干净安装 fixture、更新/回滚 fixture、人工材料 fixture、供应链 inventory/policy、仓库卫生和状态门户部署工具离线自测全部通过；`git diff --check` 通过。
- 独立 `win-x64` framework-dependent candidate 包已真实生成并复核：包含生产前端、门户 apphost、部署模板/文档/验收工具、manifest 和 SHA index；不含 43120 apphost，正式漏洞报告门禁未执行，因此不能称为正式发布包。
- Chromium 实测桌面 1280×800 与窄屏 390×844：首屏先显示总状态和更新时间，七项检查可见，详情弹窗可打开；窄屏 `scrollWidth=clientWidth=390`，无横向溢出。
- 浏览器资源请求仅同源 GET（状态总览与检查详情），没有外部资源、写请求、Cookie、console error 或 warning。
- NuGet restore/build 仅出现 `NU1900`：当前无法读取 `https://api.nuget.org/v3/index.json` 漏洞数据；构建和测试未失败，离线供应链候选门禁已通过，但这不等于正式漏洞审查完成。

## 5. 远端与 PR 状态

- 当前唯一远端仍为批准的私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。
- 仓库 Git `http.proxy`/`https.proxy` 仍指向未监听的 `127.0.0.1:7890`；未修改永久配置。
- 本轮使用命令级空代理已成功 fetch，远端 `main` 仍为 `36b6b95030fa873deb6e9aa04aee00598614c78b`，当前 topic branch 比它领先；没有修改永久代理配置。
- 完成提交后按 `CONTRIBUTING.md` push topic branch、创建 PR、等待必需 `quality`，解决讨论后 rebase merge；不得直推 `main`、force-push 或删除远端内容。

## 6. 保留的现场验收状态

- 本轮没有读取或重算 `runtime/`，以下只沿用 2026-09-03 交接事实，可能晚于实际现场：schema v2 批次 `ab_cd669a38c80449c587e6d26c363b5fb3` 仍为 `INCOMPLETE`，不能因本门户完成而改变结论。
- 既有五条自动轨道和已关联人工材料保持原样；新增 AI→Command 编排与技能包轨道仍没有正式现场 run，AI 编排此前仍缺可绑定的 `conversation_id`。
- `proxy_bypass_restore`、`websocket_recovery` 与最终 `p0_p1_closure` 尚未闭环；多设备已从当前单机 Revit 2019 必需轨道退休。
- 如需继续现场验收，必须先重新读取当前唯一批次和证据，而不能直接把本节的历史记录当成当前确认结果。

## 7. 尚未完成的部署条件

- 尚未配置或验证企业 HTTPS 反向代理、TLS 证书、批准网段/IP allowlist、防火墙、DNS 和代理日志脱敏。
- 尚未从另一台批准内网机器验证“只能访问门户地址，不能直接访问 43120/43121”。
- 前台免登录的前提是上述网络边界由企业网络负责人确认；在此前不能把 43121 直接绑定到非 loopback，也不能称为已完成内网发布。
- 当前后台无监听，所以门户只可预览 fail-closed 的 `UNKNOWN` 状态；真实七类数据展示需在所有者授权下安全启动 43120，并只读取已有结果。

## 8. 下一步

1. 完成日常双进程统一启动入口的验证，审阅完整 diff 后创建 Conventional Commit；随后按受保护分支流程 push、建 PR、等待 `quality` 并 rebase merge。
2. 由企业网络负责人提供批准的内网域名/证书/网段、最小权限 supervisor 和代理方案后，使用独立 Release 包及 `docs/operations/STATUS_PORTAL.md` 部署，只代理 43121。
3. 从另一台批准内网机器运行 `Test-CFDStatusPortalDeployment.ps1`，验证 HTTPS 公共接口、写方法拒绝及 43120/43121 直连阻断。
4. 在单独授权窗口内启动/停止 43120，验证门户对已有七类结果的四态投影与 30 秒内失联 UNKNOWN；不得为页面演示新建 run 或访问正式目标。
