# 下一会话交接

更新时间：2026-08-31（Asia/Shanghai）。

## 0. 当前结论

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
  - `ai_session=PASSED`。
- 批次仍为 `INCOMPLETE`。Command Oracle、代理恢复、WebSocket 恢复、多设备、退出重启和最终 P0/P1 closure 尚未闭环，因此不是完整业务 PASS，也不是切流授权。

## 1. 本轮实际现场事实

- 安装日志确认 Copilot for Design 2.0.6 安装到 Revit 2019；`Main.dll` 文件版本为 2.0.6.0。
- 安装前 per-user Revit 状态已有本机备份；User 身份和 Credential 只留在产品目录，没有写入仓库或证据。
- Setup/Update 仍按已配置 release metadata 做流式大小、文件标记和 SHA-256 匹配；完整摘要和正文未写入交接。
- `command_safety_failure` 只执行三条不会进入 Revit 的固定负例：缺少 `command_id` 返回 400、`args` 非 object 返回 400、固定未知 Command 返回 404；没有破坏性 Command、没有重试。
- 正常 AI 测试使用产品“设置 → 模型设置”中已配置的 Key；直接调用正式 `/api/chat/stream`，HTTP 200 / SSE，9 个 text 事件，约 9.9 秒出现首业务事件、18 秒收到 `done`，没有 tool 或 retry 事件。随后会话列表和消息查询均确认 user/assistant 持久化；Key、Prompt 和回复正文未写入证据。

## 2. 当前实现与本地工程状态

- `codex/complete-revit-manual-acceptance` 上的本地检查点 `05c56bb` 已包含 AcceptanceTrackCatalog、受控人工证据脚本、后端兼容与文档修正。
- `scripts/Set-LocalTestDeviceIdentity.ps1` 只接受固定 per-user 身份路径和仓库根本地配置路径，校验身份格式后原子替换 `test_device_id`，stdout 只返回状态常量。
- 用户决定暂不处理远程 push/PR/merge，以本地功能实现和验收闭环优先；不得据此直推受保护 `main`。
- 用户另有 `docs/reference/revit-executor-test-plan.md` 未提交修改；本轮不覆盖、不回退，也不纳入本地功能提交。

## 3. 验证状态

- 人工证据脚本自测：12 条固定人工轨道及 fail-closed 输入通过；
- 前端：typecheck、lint、93/93 Vitest、production build 通过；
- .NET：restore、Release build 0 warning / 0 error、208/208 tests 通过；
- 仓库卫生与 `git diff --check` 通过。

## 4. 仍未完成的轨道

- `proxy_bypass_restore`：仍缺受控测试代理下的完整 direct-intranet 与 shutdown、恢复证据；
- `command_oracle`：仍缺独立 Revit Oracle 对文档、活动视图、Revit 版本和模型未修改的前后对照；
- `websocket_recovery`：仍缺 Authority、offline、人工网络断开/恢复和自动重连证据；
- `multi_device`：仍缺第二台独立设备或隔离 VM 及独立身份；
- `exit_restart`：仍缺正常退出、offline、再次启动和 online 恢复证据；
- `p0_p1_closure`：只能在上述材料及缺陷处置真正闭环后通过。

## 5. 下一阶段建议顺序

1. 先做独立 Command Oracle，整个过程只保存四个匹配布尔值。
2. 正常退出 Revit，观察 Executor offline；重新启动后确认 online，完成 `exit_restart`。
3. 在用户现场配合下做一次网络断开/恢复，完成 `websocket_recovery`；若受控测试代理方案仍有效，再完成 `proxy_bypass_restore`。
4. 在第二台设备或隔离 VM 上生成独立身份，完成 `multi_device`，禁止复制 User/Credential。
5. 汇总剩余材料和真实缺陷状态后再处理 `p0_p1_closure`。

## 6. 不变边界

- 串行、零自动重试；未知结果立即停止。
- 不执行破坏性 Command、Skill/Plugin 安装删除、Provider 配置改写、会话删除或服务器/XZA/VMware 修改。
- 不保存或公开完整响应正文、设备身份、Credential、Token、Prompt、Provider Key、授权正文或安装包完整摘要。
- `PASSED`、`VERIFIED`、HTTP 200、服务在线和 AI 回复都不能单独构成完整业务 PASS 或切流授权。
