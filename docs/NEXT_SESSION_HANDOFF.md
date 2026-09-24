# 下一会话交接

更新时间：2026-09-24（Asia/Shanghai）

本文件只保存下一次接手所需的当前现场、授权边界、未闭环事项和权威文档入口。历史过程、完整测试输出和旧 run 详情留在 Git、`runtime/` 证据及 rollout summary 中，不在这里重复堆积。

## 1. 项目所有者持续执行授权

- 项目所有者已确认其与当前 Agent 是本项目开发维护主体；范围内、非破坏、可审计的开发、构建、启动、固定正式入口访问和受控测试可持续执行，无需逐轮重复申请。
- 授权范围包含方案登记的固定正式入口、公开只读合同、原持久浏览器 Profile 的认证监测、固定无工具文字 AI，以及已确认测试环境中 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 不读取、导出或持久化 Cookie、Token、Credential、Prompt、完整响应、Provider/API Key 或完整设备身份；密码/MFA 由项目所有者在原 Profile 中完成。
- 授权不包含破坏性 Command、生产业务写入、服务器/虚拟机配置修改、关闭安全控制、公共服务上传、替换 remote、force-push 或删除远端内容。
- 正式服务器已完成当前版本切流；授权和现场事实仍不能替代唯一 `run_id` 证据，也不能单独构成切流后的完整业务验收 PASS。

## 2. 当前代码与本机运行态

- 2026-09-23 16:00 已重建并重启状态门户，确认最新批次的八项卡片统一使用批次时间；前序失败导致的未执行项显示同批次时间并标记需关注，不再回落到旧独立结果时间。

- 当前工作树仍有本地未提交改动；本轮开始时 `main` 相对 `origin/main` 为 ahead 5，已有改动均按现场保护规则保留。继续操作前以 `git status --short --branch` 实测为准；默认交付方式仍是本地验证和提交，未明确要求时不 push、建 PR 或合并。
- 工作区：五模型 AI 连通性检查与 ProofBoard 总览精简等既有改动均保留；浏览器认证轨道默认收起诊断，“证据索引”入口已移除，运行详情仍保留证据完整性。保留现有 `runtime/` 和历史证据。
- 本次代码验证结束后 `127.0.0.1:43120` 和 `127.0.0.1:43121` 当前均未监听；本轮没有启动服务或访问正式目标，因此没有生成新的 run，也没有改写已有门户现场结果。
- 最近一次已保存的状态门户总览仍为 `ATTENTION`，覆盖 `8/8`；历史一键测试 `run_id=a74eaefb-10d7-40e6-97ae-0b7f7f93ca49` 为 `FAILED + VERIFIED`，首个失败是当时的正式 Executor 版本断言。现行代码已移除该断言，待下一次正式服务器复跑后以新的唯一 `run_id` 重新判定；旧证据不能直接改写为通过。
- 43121 已从本项目进程重启为本轮版本；只读实测 2026-09-22 15:00:54 整批为 `ATTENTION`（AI 会话链路需关注），服务入口与 AI 连通性单项均为 `HEALTHY`，单项历史逐次行均显示正常。近 14 天八项历史的每日次数与逐次列表对账无差异；没有“整行需关注但展开全正常”的记录。整批失败且八项均正常时另列“本次运行结果”需关注，不放宽整批判定。
- 逐模型门户已重启并只读实测：最新批次 GPT-5.5、5.6 Sol/Terra/Luna 为 `HEALTHY`，GPT-6 Astra 为 `ATTENTION`；五条模型历史和 Astra 当日逐次弹窗均已在浏览器出现。往期缺项/前序阻断保持 `UNKNOWN`，不篡改历史模型名称或删除旧检测证据。
- 继续操作前重新核对监听 PID、可执行路径、命令行和 `/api/status`；未知监听不得停止。

## 3. 正式基线与权威入口

- 当前 canonical 正式目标、版本和切流后复核标准以 [`docs/reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md) 为准：正式服务器已完成当前版本切流，客户端基线为 Revit 2019、Executor 2.0.11，canonical HTTP 入口为 `http://XZA000766616.lhwork.net/`。本次再次直接读取正式下载页确认页面说明文字为 Executor 2.0.11，并据此完成本地契约迁移。
- Runner 自动化契约见 [`docs/BLACKBOX.md`](./BLACKBOX.md)；测试分层和切流门禁见 [`docs/TESTING.md`](./TESTING.md)；代码入口见 [`docs/REPO_MAP.md`](./REPO_MAP.md)。
- 状态门户运行、IIS/ARR 白名单和公共 DTO 口径见 [`docs/operations/STATUS_PORTAL.md`](./operations/STATUS_PORTAL.md)。
- 43120 是本机控制面，43121 是只读状态门户；公网/内网代理不得直接发布 43120、runtime 或通用控制能力。

## 4. 当前企业门户现场

- 企业入口：`https://CDJXZA000766573.lhwork.net:8443/`，IIS 站点为 `CFD Status Dev`，upstream 为本机 `127.0.0.1:43121`。
- 本机复核：企业入口首页和 `/api/quick-test/status` 均返回 `200`；未登记的 `/api/status` 返回 `404`；从网卡地址直连 `10.30.1.127:43120/43121` 失败，回环控制面仍未对内网暴露。
- 2026-09-21 已修复该站点 `C:\inetpub\cfd-status-dev\web.config`：补齐 `GET /api/quick-test/status`、空请求体 `POST /api/quick-test` 和 GUID `GET /api/runs/{runId}` 三条固定代理规则，并保持未知路径/其他写方法拒绝。
- 现场复核：`GET /api/quick-test/status` 返回 `200`；带请求体的 `POST /api/quick-test` 进入应用并返回合同规定的 `400`，未创建运行；未登记的其他 POST 仍为 `405`。
- 本轮已通过本机 capability cookie 发送一次零请求体一键测试，完成后冷却状态正常；用户刷新页面后可继续使用“一键测试”。
- 仓库中的 IIS 示例已包含上述规则；实际企业站点配置属于部署现场，变更后仍需按批准的远端验收流程复核。

## 5. 最新事实与未闭环

- 本轮修复状态门户聚合器：最新手动 full-check-suite 批次现在与定时批次一样作为八项时间同步点；统一批次在前序阶段失败时，后续未执行卡片沿用本次批次时间并标记 ATTENTION，不再显示更早的独立检查时间。状态门户聚合器测试 83/83、核心测试 291/291、前端 125/125、状态门户前端 84/84，Release 构建 0 警告/0 错误；真实 status-overview 已复核本轮批次的服务入口、安装更新、Agent/Command 为 HEALTHY，Executor 为 ATTENTION，其余为前序阻断关注项。

- 公开状态门户当前可读取 8 项检查。AI 连通性现固定检查 `gpt-5.5`、`gpt-5.6-sol`、`gpt-5.6-terra`、`gpt-5.6-luna`、`gpt-6-astra`，新增四模型按所有型号共同支持的 `reasoning.effort=low` 探测；完整批次由 66 变为 70 项。Sub2API 部署端是否有自定义思考档位映射尚未核实，不得仅凭公开源码推断当前部署。
- 2026-09-22 最新独立 AI run `a38fca73-b6d5-4242-93aa-55db2746863e` 为 `FAILED + VERIFIED`：5.5、5.6 Sol/Terra/Luna 均 `PASSED`；Astra 收到 HTTP 200 与 SSE 完成事件，但完成帧的脱敏模型标识为 `gpt-5.6-luna`，与固定请求的 `gpt-6-astra` 不一致（`AI_RESPONSES_SCHEMA_INVALID`）。前一 run `8f894ae0-5273-43e3-9b6f-3d00f6f8fb51` 也在 Astra 模型校验处失败；更早的 `d540c5d5-c1d7-4368-a88c-a791fda76476` 在 Sol 30 秒窗口超时。不能把其他模型的完成响应写成 Astra 连通；当前代码新模型至少等待 90 秒、`low`，只保存限定格式的模型标识而非完整响应。
- 完整检查、认证浏览器、AI 编排、WebSocket、Revit/Executor、只读 Command、业务 Oracle 和切流后持续验收仍按各自门禁分轨；一条轨道通过不能替代其他轨道。
- 任何新的正式检查都必须使用唯一 `run_id`，串行、零自动重试、未知即停止；不得用历史 run 覆盖当前现场。
- 本轮已直接读取正式下载页说明文字确认 `Executor 2.0.11`，同步更新本机未跟踪 release metadata（Setup `804864` 字节、Update `792917` 字节），发布契约专项 `run_id=76d04c5c-a65e-4121-ab68-045016150289` 为 `PASSED + VERIFIED`（34/34）；随后复跑完整一键测试并保留上述唯一 run 证据。前端与 .NET 全量质量门通过。
- 本轮将本地当前契约从 Executor 2.0.8 迁移到 2.0.11：更新 canonical Setup/Update、升级与未来版本拒绝、状态页版本断言、验收批次新建契约、前端夹具和离线安装脚本；2.0.6、2.0.8、2.0.9 schema-v2 批次保留为历史只读。正式下载页通过无代理直连返回 HTTP 200，并明确显示 Executor 2.0.11。
- 2026-09-24 已将在线 Executor 检查改为版本无关：保留 Revit 基线、在线状态、最后连接时间、Command 版本和 Registry 能力检查，移除 `expected_executor_version` 配置及在线版本相等断言；验收材料仍可记录现场版本，但不再要求匹配某个固定版本。历史证据中的版本字段继续只读兼容。
- 本次质量门全部通过：前端 `125/125`、状态门户前端 `84/84`、核心 .NET `291/291`、状态门户 .NET `83/83`；Release `.NET` 构建 `0` 警告/`0` 错误，两个前端生产构建成功。
- 本轮逐模型展示也只使用既有 run 的脱敏步骤，未发起新的目标探测；前后端质量门通过，浏览器只读复核了五模型与 Astra 的当日逐次详情。
- SSE 连通性校验已补齐同一完成事件内 `response.model` 的精确读取，嵌套 `metadata.model` 不再能冒充目标模型；本轮只用构造响应回归测试，未据此改写旧 run 或触发新检测。
- 认证 Profile、目标访问、Prompt/响应、设备身份和凭据继续按固定脱敏合同处理；需要密码或 MFA 时由项目所有者接管。

## 6. 下一步

1. 本轮所有者允许为此问题调整 Sub2API/Provider 路由，但当前本机只有受控探测 Key，未取得 `sub.youngala.com` 的管理会话/配置入口；浏览器控制工具也报告授权令牌不可用。由有权限的管理者核对 `gpt-6-astra` 的模型路由/回退规则，为何完成帧返回 `gpt-5.6-luna`；获得实际管理入口和明确映射目标后才能修改。在上游修正并给出可验证的路由后再执行新的唯一 `run_id`，串行、零自动重试；不把 `light` 或放宽模型校验当作替代修复。
2. Executor 在线检查已不再要求与下载页版本一致；下一次正式服务器复跑只需验证在线连通性、Registry 和固定只读能力，不能因为现场版本变化单独判失败。
3. 若验收企业 HTTPS 入口，从批准的内网机器复核 8 项公共接口、固定一键测试三条路径、其他写方法 405、控制面/runtime 404，以及 43120/43121 不可直连。
4. 若点击一键测试，记录该次唯一 `run_id` 的最终状态；不要把页面按钮可用或 HTTP 202 写成业务 PASS。
5. 现场事实更新只改本文件的“当前”章节；历史详情留在对应证据和 rollout summary，不再新增逐日流水账。

## 7. 历史索引

- 历史实现、测试、部署和远端治理过程：Git 提交记录及 `.codex` rollout summaries。
- 原始现场证据权威文件：`runtime/blackbox-runs/` 下对应 run 的 `result.json`、`events.jsonl`、`final.commit`。
- 运行数据默认不自动删除；任何 runtime 清理、迁移或归档都必须遵循 [`docs/DATA_RETENTION.md`](./DATA_RETENTION.md) 和 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./operations/RUNTIME_BACKUP_RESTORE.md)。
