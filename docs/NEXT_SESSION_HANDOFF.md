# 下一会话交接

更新时间：2026-09-22 18:05（Asia/Shanghai）

本文件只保存下一次接手所需的当前现场、授权边界、未闭环事项和权威文档入口。历史过程、完整测试输出和旧 run 详情留在 Git、`runtime/` 证据及 rollout summary 中，不在这里重复堆积。

## 1. 项目所有者持续执行授权

- 项目所有者已确认其与当前 Agent 是本项目开发维护主体；范围内、非破坏、可审计的开发、构建、启动、固定正式入口访问和受控测试可持续执行，无需逐轮重复申请。
- 授权范围包含方案登记的固定正式入口、公开只读合同、原持久浏览器 Profile 的认证监测、固定无工具文字 AI，以及已确认测试环境中 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 不读取、导出或持久化 Cookie、Token、Credential、Prompt、完整响应、Provider/API Key 或完整设备身份；密码/MFA 由项目所有者在原 Profile 中完成。
- 授权不包含破坏性 Command、生产业务写入、服务器/虚拟机配置修改、关闭安全控制、公共服务上传、替换 remote、force-push 或删除远端内容。
- 正式服务器已完成当前版本切流；授权和现场事实仍不能替代唯一 `run_id` 证据，也不能单独构成切流后的完整业务验收 PASS。

## 2. 当前代码与本机运行态

- 当前分支：`codex/ai-multi-model-connectivity`（从本机已有的 `codex/fix-scheduled-component-status` 分支续接；当前 topic 基于 `main`，具体领先提交数以 Git 实测为准）。默认交付方式仍是本地验证和提交，未明确要求时不 push、建 PR 或合并。
- 工作区：五模型 AI 连通性检查已在本分支；本轮使 `#ai-status` 分别展示五模型的最近结果、逐次历史和整体结果，提交后以 `git status` 实测为准。保留现有 `runtime/` 和历史证据。
- `127.0.0.1:43120` 和 `127.0.0.1:43121` 当前均为本项目监听；后端 `/api/status` 为 `READY`，无 active run。搬动位置后发现两进程曾停止，统一根目录启动脚本已恢复；当前以太网 IPv4 为 `10.30.1.127/24`，网关为 `10.30.1.254`，门户 DNS A 记录已解析到该地址。
- 当前状态门户总览为 `ATTENTION`，覆盖 `8/8`；AI 连通性最近一次独立运行未形成完整终态，其余状态以实时接口为准。`ATTENTION` 不是代码构建失败，也不是正式切流结论。
- 43121 已从本项目进程重启为本轮版本；只读实测 2026-09-22 15:00:54 整批为 `ATTENTION`（AI 会话链路需关注），服务入口与 AI 连通性单项均为 `HEALTHY`，单项历史逐次行均显示正常。近 14 天八项历史的每日次数与逐次列表对账无差异；没有“整行需关注但展开全正常”的记录。整批失败且八项均正常时另列“本次运行结果”需关注，不放宽整批判定。
- 逐模型门户已重启并只读实测：最新批次 GPT-5.5、5.6 Sol/Terra/Luna 为 `HEALTHY`，GPT-6 Astra 为 `ATTENTION`；五条模型历史和 Astra 当日逐次弹窗均已在浏览器出现。往期缺项/前序阻断保持 `UNKNOWN`，不篡改历史模型名称或删除旧检测证据。
- 继续操作前重新核对监听 PID、可执行路径、命令行和 `/api/status`；未知监听不得停止。

## 3. 正式基线与权威入口

- 当前 canonical 正式目标、版本和切流后复核标准以 [`docs/reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md) 为准：正式服务器已完成当前版本切流，客户端基线为 Revit 2019、Executor 2.0.6，canonical HTTP 入口为 `http://XZA000766616.lhwork.net/`。
- Runner 自动化契约见 [`docs/BLACKBOX.md`](./BLACKBOX.md)；测试分层和切流门禁见 [`docs/TESTING.md`](./TESTING.md)；代码入口见 [`docs/REPO_MAP.md`](./REPO_MAP.md)。
- 状态门户运行、IIS/ARR 白名单和公共 DTO 口径见 [`docs/operations/STATUS_PORTAL.md`](./operations/STATUS_PORTAL.md)。
- 43120 是本机控制面，43121 是只读状态门户；公网/内网代理不得直接发布 43120、runtime 或通用控制能力。

## 4. 当前企业门户现场

- 企业入口：`https://CDJXZA000766573.lhwork.net:8443/`，IIS 站点为 `CFD Status Dev`，upstream 为本机 `127.0.0.1:43121`。
- 本机复核：企业入口首页和 `/api/quick-test/status` 均返回 `200`；未登记的 `/api/status` 返回 `404`；从网卡地址直连 `10.30.1.127:43120/43121` 失败，回环控制面仍未对内网暴露。
- 2026-09-21 已修复该站点 `C:\inetpub\cfd-status-dev\web.config`：补齐 `GET /api/quick-test/status`、空请求体 `POST /api/quick-test` 和 GUID `GET /api/runs/{runId}` 三条固定代理规则，并保持未知路径/其他写方法拒绝。
- 现场复核：`GET /api/quick-test/status` 返回 `200`；带请求体的 `POST /api/quick-test` 进入应用并返回合同规定的 `400`，未创建运行；未登记的其他 POST 仍为 `405`。
- 本轮没有发送零请求体 POST，因此没有因修复动作新建完整检查。用户刷新页面后可使用“一键测试”。
- 仓库中的 IIS 示例已包含上述规则；实际企业站点配置属于部署现场，变更后仍需按批准的远端验收流程复核。

## 5. 最新事实与未闭环

- 公开状态门户当前可读取 8 项检查。AI 连通性现固定检查 `gpt-5.5`、`gpt-5.6-sol`、`gpt-5.6-terra`、`gpt-5.6-luna`、`gpt-6-astra`，新增四模型按所有型号共同支持的 `reasoning.effort=low` 探测；完整批次由 66 变为 70 项。Sub2API 部署端是否有自定义思考档位映射尚未核实，不得仅凭公开源码推断当前部署。
- 2026-09-22 最新独立 AI run `a38fca73-b6d5-4242-93aa-55db2746863e` 为 `FAILED + VERIFIED`：5.5、5.6 Sol/Terra/Luna 均 `PASSED`；Astra 收到 HTTP 200 与 SSE 完成事件，但完成帧的脱敏模型标识为 `gpt-5.6-luna`，与固定请求的 `gpt-6-astra` 不一致（`AI_RESPONSES_SCHEMA_INVALID`）。前一 run `8f894ae0-5273-43e3-9b6f-3d00f6f8fb51` 也在 Astra 模型校验处失败；更早的 `d540c5d5-c1d7-4368-a88c-a791fda76476` 在 Sol 30 秒窗口超时。不能把其他模型的完成响应写成 Astra 连通；当前代码新模型至少等待 90 秒、`low`，只保存限定格式的模型标识而非完整响应。
- 完整检查、认证浏览器、AI 编排、WebSocket、Revit/Executor、只读 Command、业务 Oracle 和切流后持续验收仍按各自门禁分轨；一条轨道通过不能替代其他轨道。
- 任何新的正式检查都必须使用唯一 `run_id`，串行、零自动重试、未知即停止；不得用历史 run 覆盖当前现场。
- 本轮仅读取既有历史并重启状态门户，没有为历史修复发起新的正式目标检测；前端与 .NET 全量质量门通过，浏览器只读复核了服务入口和 AI 连通性 15:00:54 的历史行与展开结果。
- 本轮逐模型展示也只使用既有 run 的脱敏步骤，未发起新的目标探测；前后端质量门通过，浏览器只读复核了五模型与 Astra 的当日逐次详情。
- SSE 连通性校验已补齐同一完成事件内 `response.model` 的精确读取，嵌套 `metadata.model` 不再能冒充目标模型；本轮只用构造响应回归测试，未据此改写旧 run 或触发新检测。
- 认证 Profile、目标访问、Prompt/响应、设备身份和凭据继续按固定脱敏合同处理；需要密码或 MFA 时由项目所有者接管。

## 6. 下一步

1. 本轮所有者允许为此问题调整 Sub2API/Provider 路由，但当前本机只有受控探测 Key，未取得 `sub.youngala.com` 的管理会话/配置入口；浏览器控制工具也报告授权令牌不可用。由有权限的管理者核对 `gpt-6-astra` 的模型路由/回退规则，为何完成帧返回 `gpt-5.6-luna`；获得实际管理入口和明确映射目标后才能修改。在上游修正并给出可验证的路由后再执行新的唯一 `run_id`，串行、零自动重试；不把 `light` 或放宽模型校验当作替代修复。
2. 若验收企业 HTTPS 入口，从批准的内网机器复核 8 项公共接口、固定一键测试三条路径、其他写方法 405、控制面/runtime 404，以及 43120/43121 不可直连。
3. 若点击一键测试，记录该次唯一 `run_id` 的最终状态；不要把页面按钮可用或 HTTP 202 写成业务 PASS。
4. 现场事实更新只改本文件的“当前”章节；历史详情留在对应证据和 rollout summary，不再新增逐日流水账。

## 7. 历史索引

- 历史实现、测试、部署和远端治理过程：Git 提交记录及 `.codex` rollout summaries。
- 原始现场证据权威文件：`runtime/blackbox-runs/` 下对应 run 的 `result.json`、`events.jsonl`、`final.commit`。
- 运行数据默认不自动删除；任何 runtime 清理、迁移或归档都必须遵循 [`docs/DATA_RETENTION.md`](./DATA_RETENTION.md) 和 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./operations/RUNTIME_BACKUP_RESTORE.md)。
