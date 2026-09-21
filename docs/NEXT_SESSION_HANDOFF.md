# 下一会话交接

更新时间：2026-09-21（Asia/Shanghai）

本文件只保存下一次接手所需的当前现场、授权边界、未闭环事项和权威文档入口。历史过程、完整测试输出和旧 run 详情留在 Git、`runtime/` 证据及 rollout summary 中，不在这里重复堆积。

## 1. 项目所有者持续执行授权

- 项目所有者已确认其与当前 Agent 是本项目开发维护主体；范围内、非破坏、可审计的开发、构建、启动、固定正式入口访问和受控测试可持续执行，无需逐轮重复申请。
- 授权范围包含方案登记的固定正式入口、公开只读合同、原持久浏览器 Profile 的认证监测、固定无工具文字 AI，以及已确认测试环境中 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 不读取、导出或持久化 Cookie、Token、Credential、Prompt、完整响应、Provider/API Key 或完整设备身份；密码/MFA 由项目所有者在原 Profile 中完成。
- 授权不包含破坏性 Command、生产业务写入、服务器/虚拟机配置修改、关闭安全控制、公共服务上传、替换 remote、force-push 或删除远端内容。
- 正式服务器已完成当前版本切流；授权和现场事实仍不能替代唯一 `run_id` 证据，也不能单独构成切流后的完整业务验收 PASS。

## 2. 当前代码与本机运行态

- 当前分支：`main`；当前 HEAD：`2ca9c45`；默认交付方式仍是本地验证和提交，未明确要求时不 push、建 PR 或合并。
- 工作区：本文件有本轮整理改动；根目录已有用户未跟踪文件 `启动CFD服务.cmd`，不得删除或覆盖。
- `127.0.0.1:43120` 和 `127.0.0.1:43121` 当前均为本项目监听；后端 `/api/status` 为 `READY`，无 active run。
- 当前状态门户总览为 `ATTENTION`，覆盖 `8/8`；最近一批中 AI 会话为需关注，其余状态以实时接口为准。`ATTENTION` 不是代码构建失败，也不是正式切流结论。
- 继续操作前重新核对监听 PID、可执行路径、命令行和 `/api/status`；未知监听不得停止。

## 3. 正式基线与权威入口

- 当前 canonical 正式目标、版本和切流后复核标准以 [`docs/reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md) 为准：正式服务器已完成当前版本切流，客户端基线为 Revit 2019、Executor 2.0.6，canonical HTTP 入口为 `http://XZA000766616.lhwork.net/`。
- Runner 自动化契约见 [`docs/BLACKBOX.md`](./BLACKBOX.md)；测试分层和切流门禁见 [`docs/TESTING.md`](./TESTING.md)；代码入口见 [`docs/REPO_MAP.md`](./REPO_MAP.md)。
- 状态门户运行、IIS/ARR 白名单和公共 DTO 口径见 [`docs/operations/STATUS_PORTAL.md`](./operations/STATUS_PORTAL.md)。
- 43120 是本机控制面，43121 是只读状态门户；公网/内网代理不得直接发布 43120、runtime 或通用控制能力。

## 4. 当前企业门户现场

- 企业入口：`https://CDJXZA000766573.lhwork.net:8443/`，IIS 站点为 `CFD Status Dev`，upstream 为本机 `127.0.0.1:43121`。
- 2026-09-21 已修复该站点 `C:\inetpub\cfd-status-dev\web.config`：补齐 `GET /api/quick-test/status`、空请求体 `POST /api/quick-test` 和 GUID `GET /api/runs/{runId}` 三条固定代理规则，并保持未知路径/其他写方法拒绝。
- 现场复核：`GET /api/quick-test/status` 返回 `200`；带请求体的 `POST /api/quick-test` 进入应用并返回合同规定的 `400`，未创建运行；未登记的其他 POST 仍为 `405`。
- 本轮没有发送零请求体 POST，因此没有因修复动作新建完整检查。用户刷新页面后可使用“一键测试”。
- 仓库中的 IIS 示例已包含上述规则；实际企业站点配置属于部署现场，变更后仍需按批准的远端验收流程复核。

## 5. 最新事实与未闭环

- 公开状态门户当前可读取 8 项检查；AI 会话结果仍可能为 `ATTENTION`，必须以最新终态证据解释，不能把入口修复写成 AI 或业务 PASS。
- 完整检查、认证浏览器、AI 编排、WebSocket、Revit/Executor、只读 Command、业务 Oracle 和切流后持续验收仍按各自门禁分轨；一条轨道通过不能替代其他轨道。
- 任何新的正式检查都必须使用唯一 `run_id`，串行、零自动重试、未知即停止；不得用历史 run 覆盖当前现场。
- 认证 Profile、目标访问、Prompt/响应、设备身份和凭据继续按固定脱敏合同处理；需要密码或 MFA 时由项目所有者接管。

## 6. 下一步

1. 若继续维护代码，从最新 `main` 创建短生命周期 `codex/` topic branch；完成本地质量门后再提交。
2. 若验收企业 HTTPS 入口，从批准的内网机器复核 8 项公共接口、固定一键测试三条路径、其他写方法 405、控制面/runtime 404，以及 43120/43121 不可直连。
3. 若点击一键测试，记录该次唯一 `run_id` 的最终状态；不要把页面按钮可用或 HTTP 202 写成业务 PASS。
4. 现场事实更新只改本文件的“当前”章节；历史详情留在对应证据和 rollout summary，不再新增逐日流水账。

## 7. 历史索引

- 历史实现、测试、部署和远端治理过程：Git 提交记录及 `.codex` rollout summaries。
- 原始现场证据权威文件：`runtime/blackbox-runs/` 下对应 run 的 `result.json`、`events.jsonl`、`final.commit`。
- 运行数据默认不自动删除；任何 runtime 清理、迁移或归档都必须遵循 [`docs/DATA_RETENTION.md`](./DATA_RETENTION.md) 和 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./operations/RUNTIME_BACKUP_RESTORE.md)。
