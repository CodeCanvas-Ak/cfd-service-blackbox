# 下一会话交接

更新时间：2026-09-01（Asia/Shanghai）。

## 0. 当前结论

- 本轮已用用户提供的脱敏产品会话记录校正 AI 编排解析：真实流使用 data-only SSE，事件 envelope 的 `type`/`id` 字段承载 `run_command`，内部 `endpoint=command/run`，命令 ID 位于 `result.content[0].command_id`；JSON 可能跨多行。当前 validator 已兼容该结构，并继续严格要求恰好两个 `command/run`、固定顺序、`completed`、assistant、terminal、无 retry。
- 最新现场验证 run `9ac490df-0f57-491f-8b5a-5f303fc33ca7`：Executor/Registry 前置通过；AI 流实际识别到恰好两个命令、两个 `completed` 结果、固定顺序、assistant 和 terminal 均通过；仅因响应中尚未识别到可用于后续查询的 `conversation_id`，编排步骤为 `FAILED`，后续会话查询按零重试规则阻断。该结果证明自动化契约已对齐命令编排部分，但不构成完整编排 PASS。
- 用户提供的手工会话实际执行了三个 Command（文档、活动视图、可见类别），只能作为“真实 Agent 工具调用能力存在”的手工证明；不应写成严格两命令自动化 PASS。证据记录不得保存 Prompt、完整回复、用户名或完整模型路径。

- 正式基线仍固定为 Autodesk Revit 2019、Executor 2.0.6、正式 FQDN/短主机默认 HTTP 80；不验证或宣称 Revit 2020–2024。
- 旧批次 `ab_72f9a42d456142adbc07597a64ddd8e4` 与全部历史 run 原样保留，没有删除、覆盖或改绑。
- 今日 14:24 已完成新的 per-user 2.0.6 安装，manifest 指向 per-user `Main.dll`，machine-wide Revit 2019 Copilot manifest 不存在；14:25 生成新设备身份并完成 enrollment/online。
- 最终 schema v2 批次为 `ab_cd669a38c80449c587e6d26c363b5fb3`。新身份已安全同步到忽略的本地黑盒配置，43120 项目监听已重启。
- 最终批次五条自动轨道均为同一冻结环境下的 `PASSED` 且 `evidence_integrity=VERIFIED`：
  - Foundation：`4dbb3c4d-ebde-4cea-a09d-8b4bb9800e98`，9/9；
  - Release：`8ee5a58b-f78a-416e-a560-3a72e071d504`，34/34；
  - Executor：`b724453d-1c92-4de0-a477-f665afb93c2d`，2/2；
  - Command：`d58005f9-4b9e-4e89-b144-e4becd6925ea`，3/3；
  - SSE negative：`87b7d966-3a09-4db0-988f-a5d14e48ef32`，3/3。
- 已完成并关联受控人工证据：
  - `release_deployment=PASSED`；
  - `clean_install_enrollment=PASSED`；
  - `legacy_bootstrap=NOT_APPLICABLE`；
  - `update_e2e=DEFERRED_BY_DESIGN`，没有接受风险或伪造 PASS；
  - `command_safety_failure=PASSED`；
  - `command_oracle=PASSED`；
  - `exit_restart=PASSED`；
  - `ai_session=PASSED`，已补写固定 9 字段脱敏摘要并由前端展示。
- 既有现场批次仍按当时的 5 条自动轨道 + 11 条人工轨道记录，人工轨道已形成结论 8 条、剩余 3 条；本次代码目录已扩展为当前 schema v2 的 7 条自动轨道 + 11 条人工轨道。新增 AI→Command 编排与技能包轨道尚未进行正式现场 run，不能改写为历史 PASS；加载旧批次时会在内存补齐为未关联轨道。`multi_device` 已退休且不再出现在当前批次；代理恢复、WebSocket 恢复和最终 P0/P1 closure 尚未闭环，因此批次仍诚实保持 `INCOMPLETE`。

## 1. 本轮实际现场事实

- 安装日志确认 Copilot for Design 2.0.6 安装到 Revit 2019；`Main.dll` 文件版本为 2.0.6.0。
- 安装前 per-user Revit 状态已有本机备份；User 身份和 Credential 只留在产品目录，没有写入仓库或证据。
- Setup/Update 仍按已配置 release metadata 做流式大小、文件标记和 SHA-256 匹配；完整摘要和正文未写入交接。
- `command_safety_failure` 只执行三条不会进入 Revit 的固定负例：缺少 `command_id` 返回 400、`args` 非 object 返回 400、固定未知 Command 返回 404；没有破坏性 Command、没有重试。
- 正常 AI 测试使用产品“设置 → 模型设置”中已配置的 Key；直接调用正式 `/api/chat/stream`，HTTP 200 / SSE，9 个 text 事件，约 9.9 秒出现首业务事件、18 秒收到 `done`，没有 tool 或 retry 事件。随后会话列表和消息查询均确认 user/assistant 持久化。以上固定指标已写入 `controlled-evidence:ai_session-20260831T065346358Z-ee9d71e8b8b9` 并回填批次；Key、Prompt 和回复正文未写入证据。
- Command Oracle 在 `test_副本` 的 `楼层平面: 标高 1` 上复核固定只读 Command：文档、活动视图和 Revit 2019 均匹配，执行后几何画面不变、Undo 仍禁用且无可见未保存修改迹象；四项布尔检查全部为 true。
- 退出/重启轨道已正常关闭 Revit，未出现保存提示；正式状态接口直连观察到 Revit Executor offline。随后重启 Revit 2019、从最近项目重新打开 `test_副本`，正式状态恢复为一个在线的 Revit 2019 / Executor 2.0.6 实例。

## 2. 当前实现与本地工程状态

- 当前唯一 worktree 分支为 `codex/complete-revit-manual-acceptance`；原 `codex/user-facing-acceptance-ui` 的两个提交已纯快进整合，独立 worktree 与冗余本地分支均已删除。远程 PR/push 暂缓，本轮继续以本地功能和验收闭环为先。
- `scripts/Set-LocalTestDeviceIdentity.ps1` 只接受固定 per-user 身份路径和仓库根本地配置路径，校验身份格式后原子替换 `test_device_id`，stdout 只返回状态常量。
- ProofBoard 验收批次页直接从后端 `tracks` 计算人工轨道完成/剩余数量，显示 AI 会话、AI→Command 编排、技能包、Command Oracle、退出重启里程碑及下一条待处理轨道；AI 详情展示 HTTP/SSE、text 数、首事件与 terminal 耗时、terminal、tool/retry 数和会话持久化，编排与技能包详情只展示脱敏计数/布尔结论，不保存 Key、Prompt、回复正文或完整包摘要。没有新增第二套前端状态源。
- 定时自动化现支持两个固定 Foundation 计划：工作日每日基线 `weekday.foundation.v2` 和经授权的一小时观察 `hourly.foundation.v1`；两者均默认关闭、串行、零重试、失败暂停且不补跑。另有默认关闭的本机可用性监控，启用后每 15 分钟写入与黑盒证据分离的脱敏摘要，不访问正式目标、不创建 run。
- 用户界面默认使用业务名称和用户文案；当前六类自动检查统一显示为“完整自动检查、基础连接检查、安装与更新检查、Revit 客户端连接检查、Revit 信息读取检查、异常请求处理检查”。`S2-P014-OPTIONS` 等检查项编号、场景编号、run ID、观察代码和批次契约只保留在按需展开的技术信息中。
- 质量总览、场景目录、定时计划、回归对比和验收批次已删除重复的契约/切流边界说明，默认层只保留当前对象、状态、动作和下一步；证据字段、授权门禁、运行契约及后端请求未改变。
- 原 `cfd-service-blackbox-user-ui` worktree 与分支已在本轮前快进整合并删除；`git worktree list` 只剩当前 checkout，无需再保留或清理独立 worktree。
- 本轮从仓库根受控重启确认属于本项目的 43120 监听；当前 `/api/status` 为 `READY / online`、无活动运行，`/api/scenarios` 返回 8 个场景。新 AI→Command 与技能包场景在默认本地配置下均为 `enabled=false`，阻断原因为 `AI_COMMAND_ORCHESTRATION_NOT_ENABLED` 与 `SKILL_PACKAGE_METADATA_NOT_CONFIGURED`；未访问正式目标。
- 用户决定暂不处理远程 push/PR/merge，以本地功能实现和验收闭环优先；不得据此直推受保护 `main`。
- `docs/reference/revit-executor-test-plan.md` 已整理为单一 Revit 2019 范围，修正阶段编号，并明确 `/api/user/settings`、`/api/chat/stop` 与会话 DELETE 仅为接口目录项，不扩展为本轮固定自动轨道。

## 3. 验证状态

- 人工证据脚本自测：11 条固定人工轨道、AI 固定脱敏摘要及 fail-closed 输入通过；
- 干净安装 fixture：4 个合成 payload，5 个 fail-closed 变异通过，`field_acceptance=NOT_EXECUTED`；
- 更新/回滚 fixture：5 个提交失败点、10 个安全变异及 2.0.6→2.0.7 离线门禁通过，`field_acceptance=NOT_EXECUTED`；
- 前端：typecheck、lint、111/111 Vitest、production build、10/10 Playwright 通过；
- .NET：restore、Release build 与 221/221 tests 通过；NuGet 漏洞数据源本轮不可达，产生 1 个 `NU1900` 警告，未将其误报为依赖安全已验证；
- 仓库卫生与 `git diff --check` 通过。

## 4. 仍未完成的轨道

- `proxy_bypass_restore`：仍缺受控测试代理下的完整 direct-intranet 与 shutdown、恢复证据；
- `websocket_recovery`：仍缺 Authority、offline、人工网络断开/恢复和自动重连证据；
- `multi_device`：已按当前单机 Revit 2019 范围从 schema v2 必需轨道退休，当前批次已通过一次正常写入持久化收敛为 16 条轨道；schema v1 历史轨道仍冻结只读。
- `p0_p1_closure`：不再要求 `multi_device_material_complete`，只能在其余必需材料及缺陷处置真正闭环后通过。

## 5. 下一阶段建议顺序

1. 在用户现场配合下做一次网络断开/恢复，完成 `websocket_recovery`；若受控测试代理方案仍有效，再完成 `proxy_bypass_restore`。
2. 汇总剩余材料和真实缺陷状态后再处理 `p0_p1_closure`；多设备不再属于当前验收范围。

## 6. 不变边界

- 串行、零自动重试；未知结果立即停止。
- 不执行破坏性 Command、Skill/Plugin 安装删除、Provider 配置改写、会话删除或服务器/XZA/VMware 修改。
- 不保存或公开完整响应正文、设备身份、Credential、Token、Prompt、Provider Key、授权正文或安装包完整摘要。
- `PASSED`、`VERIFIED`、HTTP 200、服务在线和 AI 回复都不能单独构成完整业务 PASS 或切流授权。
