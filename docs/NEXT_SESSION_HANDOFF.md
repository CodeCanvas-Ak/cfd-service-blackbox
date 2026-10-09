# 下一会话交接

更新时间：2026-10-09（Asia/Shanghai）

本文件只保存下一次接手所需的当前现场、授权边界、未闭环事项和权威文档入口。历史过程、完整测试输出和旧 run 详情留在 Git、`runtime/` 证据及 rollout summary 中，不在这里重复堆积。

## 1. 项目所有者持续执行授权

- 项目所有者已确认其与当前 Agent 是本项目开发维护主体；范围内、非破坏、可审计的开发、构建、启动、固定正式入口访问和受控测试可持续执行，无需逐轮重复申请。
- 授权范围包含方案登记的固定正式入口、公开只读合同、原持久浏览器 Profile 的认证监测、固定无工具文字 AI，以及已确认测试环境中 Registry 标记为 `online + registered + non-destructive` 的固定只读 Command。
- 不读取、导出或持久化 Cookie、Token、Credential、Prompt、完整响应、Provider/API Key 或完整设备身份；密码/MFA 由项目所有者在原 Profile 中完成。
- 授权不包含破坏性 Command、生产业务写入、服务器/虚拟机配置修改、关闭安全控制、公共服务上传、替换 remote、force-push 或删除远端内容。
- 正式服务器已完成当前版本切流；授权和现场事实仍不能替代唯一 `run_id` 证据，也不能单独构成切流后的完整业务验收 PASS。

## 2. 当前代码与本机运行态

- 2026-10-09 项目所有者明确授权整合本地分支并经 PR 合并到 `main`；交付入口为私有仓库 PR #85、topic `codex/gpt-6-1-sol-connectivity`。新增 `gpt-6.1-sol` 使用已有 GPT/OpenAI Key、固定 low reasoning 探测和独立终态；Runner、门户模型卡片/历史和合同已同步为八模型，本轮没有向该模型发送真实请求。三份 `.tmp-*.json` 现场摘要仅留本地，不进入提交。失效 `127.0.0.1:7890` 代理采用命令级空代理绕开后 GitHub 认证正常，未修改永久配置。补正浏览器 E2E 对旧“未认证永久禁用”行为的断言，覆盖显式点击重验、服务端拒绝后无运行弹窗与无自动重发；所有未 mock 的 API 请求均阻断，不触及本机真实运行或正式目标。主前端 typecheck/lint/93 项测试/build、12 项认证 fixture 与仓库卫生已通过；沿用既有完整依赖缓存，未改锁文件，跳过重复 npm ci/restore。远端交付仍遵守 `quality` 必需检查、已解决讨论和 rebase-only 合并，最终提交与合并证据以 PR #85 / Git refs 为准；未重启或改变现场监听、调度和历史证据。
- 2026-10-08 18:47:03～18:47:12（Asia/Shanghai），修正正式下载监测的非 GET 断言后，固定 `service.blackbox.release-contract.v1` 新 run `87140c21-49e3-429c-b2ba-b1ca0e29eb04` 以 `PASSED/VERIFIED/RELEASE_V1_ALL_PASSED` 收尾，156/156 步通过。当前合同不再要求所有非 GET 统一 `405 + Allow: GET`：HEAD/OPTIONS 等读方法接受正式服务的成功/探测响应，POST/PUT/PATCH/DELETE 仍要求安全边界；未修改正式服务器。门户 `install-update` 已按该 run 显示 `HEALTHY`；总览仍为 `ATTENTION`，原因属于其他历史批次和认证/调度独立轨道，不能回写为下载失败。当前 `43120` PID `31012`、`43121` PID `40144` 均核对为本仓库 Debug apphost，后台 `/api/status=READY`，门户 readiness 为 HTTP 200。
- 2026-10-08 修复“安装与更新”详情第 4 项误报：前端原分组用任意 `AutoCAD` 名称匹配版本检查，新增下载/历史链接方法保护被错误归入该组，安装包分组也可能抢占方法保护。现在安装包、更新包、版本查询和异常下载保护互斥分类，当前/历史制品和旧链接按实际职责归组，`仅允许下载` 保护项不会污染下载/版本结果；真实版本失败仍显示需关注，未知失败仍保留兜底告警，不强制改绿或改写原证据。
- 本次同一原定时批次 `run_id=973a04b6-f35b-4b8e-828d-927964805dd2` 于 2026-10-08 17:00:32～17:03:51 执行并以 `FAILED/VERIFIED` 收尾；Revit/AutoCAD 版本查询实际全部通过，真正失败是 AutoCAD Update 与两个历史重定向 URL 的非 GET 方法保护，共 18 项。已在重启后的真实浏览器打开详情确认：下载页面、安装包、更新包、版本检查四组均正常，“异常下载请求已拦截”保留需关注，整体安装与更新仍按真实服务端缺陷为 ATTENTION。未重跑目标、未修改调度或服务器；原历史和缺陷证据保留。
- 本轮两套前端 typecheck/lint/build 通过，前端 93/93、门户前端 87/87，Release 构建零警告零错误，核心 .NET 302/302、门户 .NET 96/96；新回归测试先复现分组错误再通过，并验证真实版本失败不会被隐藏。依赖/锁文件未变，沿用完整缓存，跳过重复 npm ci/独立 restore；SDK 仍按原 latestPatch 使用 8.0.425。仅重建/重启确认归属本仓库的门户，当前 `43121` PID `40144`，后台 `43120` PID `30912` 未停止且 READY/无活动 run；状态与场景读取正常。修复截图仅保存在本机 Temp，未上传、提交、建分支或推送。

- 2026-10-08 外部契约核对已补齐本仓库可实现部分：既有 Release 场景新增 Revit 2.0.6～2.0.11 历史 Setup/Update、AutoCAD 1.0.9 Setup/Update 与 1.0.6 历史 Setup、全部登记下载的 GET-only、1.0.3/1.0.5 受限 302、AutoCAD 升级/当前/不降级查询；Provider 选择项和只读模型展示不再误判为手工凭据输入，可编辑 Key/模型/地址仍阻断。新 run 冻结 `case_ids`，门户按本批次清单保持新增检查未完成时 CHECKING，历史无清单兼容读取，不重写旧证据。批准制品、迁移与现场验收边界已同步到唯一正式方案 §2.3～2.5；附件不作为额外安装、Command 或服务器操作授权。
- 本轮最终本地质量门通过：认证监测浏览器 fixture 12/12；核心 .NET 302/302、门户 .NET 96/96；前端 93/93、门户前端 83/83；两套 typecheck/lint/build 通过，Release/启动器 Debug 构建均零警告零错误。依赖及锁文件未变，现有 node_modules 和 NuGet assets 缓存完整，因此跳过重复 `npm ci` 与独立 restore；启动器自身的构建还原也成功。SDK 8.0.423 仍未安装，按现有 global.json latestPatch 使用 8.0.425，未改变 SDK 配置。已从实际编译产物核对新增 15 份固定制品大小/批准摘要与附件一致，现有当前 Revit/技能包本地 metadata 也匹配；核对仅输出布尔结论。
- 2026-10-08 16:51:50（Asia/Shanghai），唯一 Release 实测 `run_id=cd02b1e6-6fa9-4e55-ae45-84663d46fcbb` 以 `FAILED/VERIFIED/RELEASE_CONTRACT_FAILED` 终态结束。当前 Revit 原检查及 AutoCAD 1.0.9 Setup/Update GET 字节检查通过；AutoCAD Setup 的六种额外方法均按 GET-only 拒绝。失败点为 `R1-P008-AUTOCAD-UPDATE-HEAD`：正式目标返回 HTTP 200，而通告要求 405 与 `Allow: GET`。156 步中 42 步通过、1 步失败、113 步按串行失败即停止未执行；后续历史制品、重定向与 AutoCAD 更新查询不能写成正式目标 PASS。没有重试目标或放宽判据，下一步由服务器维护方修复 AutoCAD Update 方法保护后再受控复核。
- 截至 2026-10-08 16:59:27，最新监听为 `43120` PID `30912`、`43121` PID `36108`，均核对为本仓库根目录 Debug apphost；由统一启动器重建/重启。无更新/不降级响应也必须隔离已返回的包 URL、大小和摘要，不能携带 Revit 包；补强后再次通过全部 .NET 门并重启加载，未重跑失败目标。`/api/status=READY` 且无活动 run，`/api/scenarios` 中 Release=156、主线=168、完整检查=194。门户公开 API 已按新增独立 Release 证据展示“安装与更新=ATTENTION”，时间绑定到 16:51:50，AutoCAD 安装/更新检查明细可见。原持久认证监测 Profile、DPAPI Key、HOURLY 已启用调度和 runtime 历史保留，未修改调度、提交、建分支或推送远端。真实客户端同批升级、一次身份/Profile 迁移后重登录、UAC/取消、用户插件保留、兼容派发及 AutoCAD partial/2019～2024 矩阵仍是独立现场验收，本轮未执行。

- 2026-09-23 16:00 已重建并重启状态门户，确认最新批次的八项卡片统一使用批次时间；前序失败导致的未执行项显示同批次时间并标记需关注，不再回落到旧独立结果时间。

- 2026-09-29 已按精简主线完成本地整合：唯一本地分支为 `main`，代码整合基线为 `825340b`，当前 main 相对 `origin/main` ahead 16；其余 7 个本地 topic 分支及冗余 linked worktree 已删除。原 `cfd-service-blackbox-test-trim` 工作树已完整移到同级 `cfd-service-blackbox-test-trim-archive-20260929` 归档目录，运行时和构建产物保留；当前 Git 只登记根目录这一份 `main` 工作树。两处未提交现场已分别保存到 stash，并另存为桌面本地 bundle。未 push、未创建 PR，也未改动远端分支。
- 工作区：七模型 AI 连通性检查与 ProofBoard 总览精简等既有改动均保留；浏览器认证轨道默认收起诊断，“证据索引”入口已移除，运行详情仍保留证据完整性。保留现有 `runtime/` 和历史证据。
- 本轮已按项目启动脚本停止并重启 `43120`/`43121`；当前进程分别为 `52172`/`37740`，均来自根目录 Debug apphost。重启后 `/api/status` 返回 `READY`，`/api/scenarios` 可读，状态门户返回 `HTTP 200`；新实例已加载 Executor `2.0.12` 活动契约。旧批次 `run_id=66525358-081a-4c39-a9ac-33bb8611cf11` 在重启时收敛为 `INTERRUPTED/RUN_INTERRUPTED_BY_PROCESS_EXIT`，其中的 `EXECUTOR_HEARTBEAT_STALE` 只属于旧 Runner 历史证据，不代表当前代码。
- 2026-09-29 重启后用本机 capability cookie 和固定 `monitor-suite-v1` 来源单独启动 `service.blackbox.release-contract.v1`，唯一 `run_id=a6ba6505-1865-40c4-abf8-2a4ed599361c` 以 `PASSED` 终态结束，34/34 步通过；这条新证据确认 2.0.12 的 Setup、Update、升级与拒绝矩阵已按当前正式制品完成。Cookie、Key、完整响应和完整摘要未写入交接文档。
- API Key 已由本机控制面保存并在本次重启后仍报告 `configured=true`；43121 状态门户已移除配置按钮和提示，普通启动不弹出输入页，只有显式 `Start-CFDServiceBlackbox.ps1 -ConfigureAiKey` 才打开独立 Key 页面用于更换。
- 2026-09-30 已修复 AI 连通性场景的模型间误阻断：七个模型现在各自发送一次固定 Responses 请求并分别记录终态；其他场景仍保持失败即停止。当前进程为 43120 PID `22684`、43121 PID `1796`，均来自本仓库 Debug apphost，`/api/status` 为 `READY`、门户为 `HTTP 200`。
- 2026-09-30 用本机 capability cookie 启动独立 AI 场景，唯一 `run_id=3d1b3136-4df9-4d57-a95a-59fccc9a955e` 以 `FAILED` 终态结束，7/7 模型均实际收到请求并均返回 HTTP 503 `AI_RESPONSES_HTTP_INVALID`，包括 `AI-P021-DEEPSEEK`；门户详情现在逐项显示 HTTP 503，DeepSeek 显示为 `DeepSeek V4.1 Flash`。这证明本轮 DeepSeek 已按新请求轨道实际执行，但 Youngala 上游仍不可用，不能写成通过。
- 2026-09-30 本次再次启动独立 AI 场景，唯一 `run_id=a8573321-face-41c5-9090-8283f1ad9730` 以 `FAILED`/`VERIFIED` 终态结束；7/7 模型均独立发出请求，7/7 均返回 HTTP 503 `AI_RESPONSES_HTTP_INVALID`，没有模型被 `PREVIOUS_STAGE_NOT_PASSED` 阻断。43120 仍为 `READY`，43121 返回 `HTTP 200`；当前门户 AI 检查和七个模型均为 `ATTENTION`，不能写成通过。
- 2026-10-08 已通过本机 Key 页面分别保存 GPT/OpenAI Key 与 DeepSeek Key；双 Key 均报告已配置，唯一 `run_id=0c54c844-33a9-47bd-abbb-a9f52b2ae472` 以 `FAILED`/`VERIFIED` 终态结束。六个 GPT 模型均 HTTP 200/PASSED，DeepSeek 独立使用自己的 Key 后返回 HTTP 404 `AI_RESPONSES_HTTP_INVALID`。此前七模型统一 503 的 Key 混用问题已修复；剩余问题属于当前固定 Youngala Responses 路由未提供 DeepSeek 请求对应的路径或模型映射，不能写成 DeepSeek Key 失效，也不能继续猜测模型名。
- 2026-10-08 根据 Sub2API 配置先将 DeepSeek 模型切换为 `deepseek-v4-pro`，独立 run `ef43cb38-dce2-49e4-b214-411138da1341` 仍为六个 GPT HTTP 200/PASSED、DeepSeek HTTP 404；随后切换官方 V4.1 Flash ID `deepseek-flash`，独立 run `cbc03651-6c72-434c-a7c0-4ca232d28c19` 结果仍完全相同。两个模型 ID 均在独立 DeepSeek Key 下得到 404，当前证据指向 Youngala/Sub2API 的 DeepSeek 路由或 Key 组权限/映射，不再是本地模型名称猜测问题。
- 2026-10-08 用户更换 DeepSeek Key 后重新启动独立 AI 场景，唯一 `run_id=e6eb66fe-0746-454f-84de-0f7f40f9be19` 以 `PASSED`/`VERIFIED` 终态结束；七个模型均 HTTP 200/PASSED，包括 `AI-P021-DEEPSEEK` 的 `deepseek-flash`。此前 DeepSeek 的 404 已由新 Key 消除，当前七模型 AI 连通性可写成通过。
- 2026-10-08 修复认证摘要 30 秒 freshness 与实际 Django Session 生命周期脱节的问题：`GET` 状态/场景读取仍只读；用户显式启动受保护场景时，若摘要过期或不可用，运行创建前会用同一持久浏览器 Profile 通过固定 `/api/me` 做一次轻量 Session 重验，不重复固定 AI 探针，也不创建失败运行。页面新增“重新验证浏览器认证”入口；真实过期摘要下的只读场景运行 `run_id=e93b03da-1437-4ac3-87c6-02d6f13510c3` 已 `PASSED`，`EXECUTOR_V3_ALL_PASSED`，2/2 步骤通过。
- 2026-10-08 修复状态门户 SSO 登录认证刷新后变成“未知”：既有后台 Session 重验的脱敏结果现通过可选 `session_verification` 传给门户，只包含真实观察时间和状态；登录认证与过期的完整 AI 监测摘要分开，90 秒内较新的 Session 观察优先，401/未知/过期保持 fail-closed，不改写 AI 或历史证据。目标未启用或未登记时后台不会重验。已确认原有 43120/43121 项目监听、无活动 run 后重建重启，15:55 至 15:56 的真实 `/api/me` 观察均 `HEALTHY`，浏览器 SSO 行显示“正常”及真实重验时间。两前端 typecheck/lint/test/build 通过，Release 构建零警告零错误，.NET 全部 275+95 项通过；依赖未变且 `npm ls`/缓存完整，跳过 `npm ci` 和独立 restore。机器未安装 SDK 8.0.423，本次依照现有 global.json 的 latestPatch 使用 8.0.425，未修改 SDK 配置。未推送、提交或覆盖既有未提交改动。
- 2026-09-30 修复了 Windows 本地证据收尾的短暂文件占用竞争：`DurableEvidenceFileWriter` 对本地原子移动增加有限退避重试，不涉及外部请求重试。唯一完整复测 `run_id=3b321127-2795-4f4f-a7ca-b92b20a281f0` 已以 `FAILED`、`evidence_integrity=VERIFIED`、`final_commit_id` 存在的终态结束，72 步中 65 步通过、7 个 AI 模型各自实际请求且全部 HTTP 503；之前 `bb98c34f-9a54-41d0-96ea-556c9709e40e`、`c697decc-6abd-4f34-9eb2-40a3cc3e1e4f` 仅因旧进程收尾证据失败而在重启时安全收敛为 `INTERRUPTED/VERIFIED`，没有补跑或改写目标结果。
- 2026-09-29 通过门户唯一一键入口启动新批次 `run_id=6720c81d-b0c5-4816-bfdb-26c8a141bb57`。新 Runner 的 `E3-P010-STATUS`、`C3-P012-EXECUTE`、`CC1-PRE-STATUS`、`CC1-PRE-REGISTRY`、`CC1-FIRST`、`CC1-SECOND` 和 `A2-P016-ORCHESTRATION` 均形成 `PASSED` 步骤；运行收尾时证据写入暂报 `UnauthorizedAccessException`，随后重启恢复逻辑生成匹配 `final.commit` 并将该 run 安全收敛为 `INTERRUPTED`，未改写原始步骤或自动重试。当前门户按已验证组件步骤显示 Executor、操作结果彼此独立和 AI 会话链路为 `HEALTHY`；安装与更新、AI 服务连通性仍有各自独立的制品/DeepSeek 失败。
- 本轮随后在 Revit/Executor 心跳新鲜、无活动运行的条件下单独执行 `service.blackbox.command-readonly.v3`，唯一 `run_id=09ec0022-b9de-49fb-bd2a-98706d0bee57` 于 2026-09-24 16:42:58 至 16:43:22 形成 `FAILED/COMMAND_CONTRACT_FAILED`。`E3-P010-STATUS`、`E3-P011-REGISTRY` 和 `last_seen_at_fresh` 均通过；`C3-P012-EXECUTE` 仍收到 HTTP 200、`ok=true`、`wait=true`、request_id，但 `result.status=completed` 与非空 `content[]` 均未形成。该结果再次证明请求已到达正式目标，失败发生在目标 Executor/Revit 结果回传边界，不是门户聚合、旧 `command_ids` 请求体或本地 validator 门禁。
- 2026-09-24 已修复门户一键测试过早结束显示的问题：真实批次 `a5c43000-f401-4837-a7bc-c52f9272cc90` 从 11:24:48 运行到 11:29:24（276 秒），前端此前 180 秒就把仍为 `RUNNING` 的运行误报为完成；现在只接受明确终态并最多轮询 10 分钟，最新静态资源已由当前 checkout 的 `43121` 进程 `21476` 重新加载。
- 当前状态门户总览为 `ATTENTION`、覆盖 `8/8`；最新定时批次 `run_id=0021b29b-36e5-4cbb-933a-c9ea5b1ec20e` 于 `2026-09-29 12:02:44` 结束。服务入口、Agent/Command、Executor、操作结果彼此独立、AI 会话链路和技能包为 `HEALTHY`；安装与更新、AI 服务连通性按各自真实证据为 `ATTENTION`。总体仍不是完整业务 PASS，不能把独立失败改写成通过。
- 模型目录调整前，逐模型门户曾显示五个模型均为 `2026-09-24 14:00:30` 的最近一次终态且为 `HEALTHY`；新增投影不会用完整批次未执行的 `UNKNOWN` 覆盖模型历史终态。每日状态历史保持按模型独立记录，不篡改历史模型名称或删除旧检测证据。
- 2026-09-24 已按正式 Floating 页面同步 AI 编排请求体：只发送 `message`，不再注入旧版 `command_ids`；对应单元测试和 .NET 全量质量门已通过。后台已重启加载该修复，但未因此改写历史 run。
- 2026-09-24 的一次脱敏现场 Command 探测仍返回 HTTP 200、`ok=true`、`wait=true` 和请求标识，但 `result.status=error`，错误为目标在 10 秒内未收到 Command 结果；没有把该响应写成成功，也没有保存完整正文。随后使用新请求体的一次 AI 编排探测在 180 秒内超时。当前认证 Profile 已确认可认证，但其 `/api/me` 设备身份与固定 Executor 身份不一致；按 Profile 身份读取的状态/Registry 为 0 个 Executor/Command，而固定身份仍返回在线 Revit 2019 Executor 和 69 个 Registry Command。当前 Revit 实际加载用户目录 `Main.dll` 版本为 2.0.11，固定 Executor 设备文件与本地登记值一致，Revit/Worker 进程响应正常且目标 WebSocket TCP 连接已建立；因此不能通过替换身份、修改 localStorage 或放宽终态来掩盖问题，现场需要恢复与固定 Executor 配对的认证会话或修复目标 Executor 的 Command 回调。
- 现场 Revit `Copilot` 窗口检测到用户正在输入；本轮没有激活、点击、关闭或重启 Revit。下一次 Command/AI 复跑前应先确认 Revit/Executor 的实际工作状态和未保存工作边界。
- 继续操作前重新核对监听 PID、可执行路径、命令行和 `/api/status`；未知监听不得停止。

## 3. 正式基线与权威入口

- 当前 canonical 正式目标、版本和切流后复核标准以 [`docs/reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md) 为准：正式服务器已完成当前版本切流，客户端基线为 Revit 2019、Executor 2.0.12，canonical HTTP 入口为 `http://XZA000766616.lhwork.net/`。当前活动契约、release metadata 和现场复跑均以 2.0.12 为准；下方旧 2.0.11 安装、Main.dll、升级和回归记录保留为历史事实，不作当前版本结论。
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

- 本轮修复状态门户聚合器和刷新链路：活动 full-check-suite 会纳入状态投影，按固定组件步骤即时显示 `HEALTHY`/`CHECKING`/`ATTENTION`；活动检查不使用 30 秒快照缓存，前端在存在 `CHECKING` 时每秒刷新。完整组件仍需覆盖全部固定步骤，未到达项继续检查中，未放宽正式 Command/AI 终态契约。状态门户聚合器测试 `89/89`、核心测试 `255/255`、前端 `92/92`、状态门户前端 `74/74`，Release 构建 `0` 警告/`0` 错误；2026-09-29 12:02:44 定时批次和真实浏览器页面均复核 Executor、命令隔离和 AI 会话链路为 `HEALTHY`，旧 freshness 结果不再传播到这三项。

- 公开状态门户当前可读取 8 项检查。AI 连通性当前固定检查 `gpt-5.6-sol`、`gpt-5.6-terra`、`gpt-5.6-luna`、`gpt-6-astra`、`gpt-6-sol`、`gpt-6-luna` 和 DeepSeek V4.1 Flash 的官方模型 ID `deepseek-flash`；GPT 型号按 `reasoning.effort=low` 探测，DeepSeek 明确发送 `reasoning.effort=none` 并使用短 `max_output_tokens`。GPT/OpenAI Key 与 DeepSeek Key 分别通过 loopback 控制面配置并由当前 Windows 用户 DPAPI 独立持久化；`deepseek-v4-pro` 与 `deepseek-flash` 均已实测 HTTP 404，门户不得提前改写成全量通过。
- 2026-09-22 最新独立 AI run `a38fca73-b6d5-4242-93aa-55db2746863e` 为 `FAILED + VERIFIED`：5.5、5.6 Sol/Terra/Luna 均 `PASSED`；Astra 收到 HTTP 200 与 SSE 完成事件，但完成帧的脱敏模型标识为 `gpt-5.6-luna`，与固定请求的 `gpt-6-astra` 不一致（`AI_RESPONSES_SCHEMA_INVALID`）。前一 run `8f894ae0-5273-43e3-9b6f-3d00f6f8fb51` 也在 Astra 模型校验处失败；更早的 `d540c5d5-c1d7-4368-a88c-a791fda76476` 在 Sol 30 秒窗口超时。不能把其他模型的完成响应写成 Astra 连通；当前代码新模型至少等待 90 秒、`low`，只保存限定格式的模型标识而非完整响应。
- 完整检查、认证浏览器、AI 编排、WebSocket、Revit/Executor、只读 Command、业务 Oracle 和切流后持续验收仍按各自门禁分轨；一条轨道通过不能替代其他轨道。
- 任何新的正式检查都必须使用唯一 `run_id`，串行、零自动重试、未知即停止；不得用历史 run 覆盖当前现场。
- 本轮之前直接读取正式下载页确认 `Executor 2.0.11`，同步更新本机未跟踪 release metadata（Setup `804864` 字节、Update `792917` 字节），发布契约专项 `run_id=76d04c5c-a65e-4121-ab68-045016150289` 为 `PASSED + VERIFIED`（34/34）；这些 2.0.11 结果保留为历史证据，不代表当前活动契约。
- 本轮将本地当前契约从 Executor 2.0.11 迁移到 2.0.12：更新 canonical Setup/Update、升级与未来版本拒绝、状态页版本断言、前端夹具和离线安装脚本；新的 release metadata 与 2.0.12 现场批次见第 2 节。原后台人工验收记录子系统虽曾作为生产 API 暴露，但当前前端、状态门户、启动器、发布包和运维均无调用方；项目所有者已明确人工记录能力不再需要，因此于 2026-09-28 作为破坏性 API 变更正式退役，而非作为纯静态死代码删除。旧 `runtime/acceptance-batches` 与 `runtime/manual-evidence` 只作为惰性历史数据随完整备份保留，当前程序不再读取或迁移；如需回滚读取，使用已备份的旧版本。
- 2026-09-24 已将在线 Executor 检查改为版本无关：保留 Revit 基线、在线状态、最后连接时间、Command 版本和 Registry 能力检查；`expected_executor_version` 仅作为当前 release baseline 的 provenance 字段，不参与在线版本相等断言或通过门禁。验收材料仍可记录现场版本，但不再要求匹配某个固定版本。历史证据中的版本字段继续只读兼容。
- 2026-09-28 已按生产入口可达图重做冗余审查：人工验收记录子系统按上述明确退役决定删除；其余纯冗余项包括只被测试读取的旧配置/类型成员、永不会由 JSX 生成的 CSS 组合和编译进生产程序集的测试绕门入口。审查规则已写入 `AGENTS.md` 和 `docs/TESTING.md`；自动 `acceptance-suite.v2` / `full-check-suite.v1` 及现场验收安全边界保持不变。
- 2026-09-28 本地质量门全部通过：前端 `92/92`、状态门户前端 `73/73`、核心 .NET `251/251`、状态门户 .NET `88/88`，Playwright `6/6`；两个前端类型检查、Lint 和生产构建通过，Release `.NET` 构建 `0` 错误。仅保留 NuGet 漏洞源不可达的 `NU1900` 外部警告；仓库卫生、供应链、运行时恢复/篡改拒绝、安装/回滚 fixture、发布版本、状态门户部署工具、监测与 WebSocket 离线自测均通过。
- 模型目录调整前，本轮通过门户一键入口完成了新的唯一批次；逐模型展示使用该批次的脱敏步骤，浏览器只读复核了五个模型的最新时间、状态和每日历史，未保存完整响应正文。
- SSE 连通性校验已补齐同一完成事件内 `response.model` 的精确读取，嵌套 `metadata.model` 不再能冒充目标模型；本轮只用构造响应回归测试，未据此改写旧 run 或触发新检测。
- 认证 Profile、目标访问、Prompt/响应、设备身份和凭据继续按固定脱敏合同处理；需要密码或 MFA 时由项目所有者接管。
- 服务端答复已确认正式 Executor 连接没有 heartbeat/renew/ACK/TTL 语义，在线事实由连接状态决定，`last_seen_at` 仅表示连接建立时间。Runner 已移除把该字段与当前时间比较的本地 freshness 分类，不再生成 `EXECUTOR_HEARTBEAT_STALE`，历史 run 中的该标签不应作为服务端根因或现场能力结论。
- 独立 WebSocket 探测器继续只观察登记的认证、online/offline/reconnect 和关闭事件；没有已登记的服务端 renew handler、客户端 ACK 看门狗或可供本仓库实现的 authority fencing 入口，不应臆造或添加。
- 门户的下游阻断语义仍保持 fail-closed：只有 `online=false`、缺失/不可解析状态或真实 Command/AI 终态失败才阻断；前置未通过的下游继续标记为未执行，不得改判为 PASS。

## 6. 下一步

1. 正式目标当前仍能报告固定 Executor 在线，但固定只读 Command 没有形成结果；现场下一步必须确认认证会话是否与固定 Executor 配对，并在不丢失未保存工作的前提下恢复 Revit/Executor 的 Command 回调。完成现场修复后再用门户或单场景入口创建新的唯一 `run_id` 复跑；不要通过放宽 `completed`、非空结果或 terminal 条件来伪装通过，也不要自动重试。
2. 先只读比较 `Backups\Revit\20260923-094055-...-pre-2.0.8` 与当前 `AppData\Local\CopilotForDesign\Revit` 的 `Main.dll`、配置、Addins 清单和日志。当前证据只支持“2.0.11 版本切换后出现回归嫌疑”，尚未证明根因；不要把本地新增 Command 与主动升级混成同一事件。
3. 设备身份和 Command 集合要分开记录：当前现场相对旧现场的变化是“服务器默认 Command + 用户本地上传的三个 Command”，不是更新器触发条件。不要删除、覆盖或复制身份来排查；如需对照，使用可恢复、可审计的固定只读方案。
4. Executor 在线检查已不再要求与下载页版本一致；下一次正式服务器复跑只需验证 `online=true`、可解析的连接建立时间、Registry 和固定只读能力，不能因为 `last_seen_at` 较早或现场版本变化单独判失败。
5. 若验收企业 HTTPS 入口，从批准的内网机器复核 8 项公共接口、固定一键测试三条路径、其他写方法 405、控制面/runtime 404，以及 43120/43121 不可直连。
6. 若点击一键测试，记录该次唯一 `run_id` 的最终状态；不要把页面按钮可用、HTTP 200、HTTP 202、request ID 或历史 PASS 写成业务 PASS。
7. 现场事实更新只改本文件的“当前”章节；历史详情留在对应证据和 rollout summary，不再新增逐日流水账。

## 7. 本会话踩坑与可复用经验（2026-09-24）

### 7.1 先分清用户请求、附件说明和现场事实

- 用户的核心请求有两条：门户按每个模型展示最近一次已形成终态的结果并保留每日独立历史；修复 `C3-P012-EXECUTE`、`CC1-FIRST/SECOND` 和 `A2-P016-ORCHESTRATION` 的真实失败。
- 附件中的截图只用于理解界面目标，不能代替 `run_id`、`result.json`、`events.jsonl` 或当前源码契约；下一会话不要把截图中的状态当作现场验收证据。
- “正式目标的实际契约失败”可以作为修复目标，但不能通过删除 `completed`、非空结果、SSE terminal 或超时门禁把失败改写成通过。只有先证明正式服务契约已经改变，才能基于新事实修改规约。
- 每次正式检测都使用唯一 `run_id`，串行、零自动重试、未知即停止；历史成功不能覆盖当前失败。

### 7.2 Command 和 AI 的真实判定

- `C3-P012-EXECUTE` 的 HTTP 200、`ok=true`、`wait=true` 和 request ID 只证明请求被目标接收，不能证明 Command 完成。
- 固定只读 Command 的成功仍要求真实 `result.status=completed` 和非空 `content[]`；当前 run `09ec0022-b9de-49fb-bd2a-98706d0bee57` 没有形成这两项，因此应保持 `FAILED/COMMAND_CONTRACT_FAILED`。
- `CC1-FIRST/SECOND` 要分别保存真实结果；不能因为并发入口返回 200 就把两个步骤映射成成功，也不能错误地套用单 Command 的 `C3-P012-EXECUTE` 结果。
- `A2-P016-ORCHESTRATION` 的固定 180 秒窗口必须形成明确终态；`RUNNING`、未知结果或只有部分 SSE 事件都不是 PASS。门户轮询最多等待 10 分钟，但这不改变目标编排本身的 180 秒契约。
- 当前 Floating 请求体只发送 `message`，只有已有会话才发送 `conversation_id`；不要重新加入旧版 `command_ids`。这次调整解决了本地请求契约偏差，但不能掩盖目标 Executor 不回传 Command 结果。
- 已确认没有可依赖的异步 `/api/commands/result` 或 `/api/commands/status` 查询接口；因此不能用“稍后查询”解释当前空结果，也不能自动重试。

### 7.3 门户聚合与历史展示

- 当前登记模型必须按模型分别取最近一次“已形成终态且证据可验证”的结果；不能用一个全局批次状态覆盖所有模型，也不能用某个模型的结果冒充另一个模型。
- 每日历史按模型独立保存，保留旧模型名称和旧证据；新增模型或未执行项不能删除、改写或覆盖既有历史。
- 一键批次的八张卡片要共用同一批次时间，但“同一时间”不等于“全部通过”；前置阻断、未执行、旧结果和当前失败必须分开表达。
- 前端轮询只接受明确终态；不能在固定 180 秒时把仍为 `RUNNING` 的批次显示成已完成。重建前端后必须重启项目自有 `43121` 监听并确认加载了新静态资源，否则会误以为代码未生效。
- Executor、AI 连通性、AI 会话链路、命令隔离和技能包属于独立组件；一个组件通过不能替代另一个组件的正式验收。

### 7.4 版本升级与三个本地 Command 的边界

- 用户已明确：2026-09-24 的 2.0.11 升级是主动执行的；“三个本地上传 Command”只是相对于旧现场新增的 Command 集合，不是升级触发原因。后续记录必须保持这两个事实独立。
- 更新器日志 `Updater\Logs\updater-20260924-093257.log` 显示它以 `current_version=2.0.8` 检查生产更新、下载并校验包；随后更新应用返回 `-1073741205`。独立安装日志 `RevitInstallerLogs\install-20260924-093515.log` 明确记录已安装 `Copilot for Design 2.0.11`。
- 当前 `Main.dll` 为 `2.0.11.0`、197120 字节；2.0.8 备份中的 `Main.dll` 为 192000 字节。二者不同只能证明版本文件确实切换，不能单凭文件差异宣布根因已证实。
- 当前最强假设是 2.0.11 的 Command 回调/服务端兼容出现回归，因为 2.0.8 在 2026-09-23 的历史 run 通过，而 2.0.11 切换后固定 Command 连续得到空结果或错误终态；下一会话必须用备份文件、Executor 日志和受控对照验证这个假设。
- 当前 Addins/Registry 中同时存在服务器默认 Command 和本地上传 Command；排查时要记录 Command 来源、版本、注册状态和执行结果，不能把“Command 数量增加”误报为安装损坏，也不能为方便而删除本地上传内容。
- Executor 在线版本检查已改为版本无关；以后不要重新加回“在线版本必须等于下载页版本”的断言。版本作为现场证据记录，但不单独决定在线能力 PASS/FAIL。

### 7.5 身份、现场和安全边界

- Profile 身份与固定 Revit Executor 身份不一致是已知事实；Profile 的 Executor/Command 数量为 0，固定测试身份才有在线 Revit 2019 Executor 和 Registry。不能把 Profile 身份复制到固定测试身份，也不能修改 `localStorage`、手写设备身份或复用生产 Token。
- 只读检查认证会话、设备别名和脱敏指纹即可；不读取、导出或写入 Cookie、Token、Credential、Prompt、完整响应、Provider/API Key 或完整设备身份。
- 重启或停止进程前必须核对监听端口、PID、可执行路径和命令行；未知进程不能终止。不要因为一次 `Get-Process -Name` 没有结果就假设 Revit 已关闭，下一会话要用 PID/路径再次确认。
- 当前项目端口仍是 `127.0.0.1:43120`（API）和 `127.0.0.1:43121`（状态门户）；只允许重启确认属于本项目的监听，不能把 43120 直接暴露给内网或代理。
- 保留 `runtime/`、`bin/`、`obj/`、测试输出和未提交改动；不要执行 `git reset --hard`、`git checkout --` 或 `git clean`。

### 7.6 验证与工具使用陷阱

- 质量门全通过不等于正式目标通过：本会话已通过主前端 `125/125`、状态门户前端 `88/88`、核心 .NET `293/293`、状态门户 .NET `87/87` 和 Release 构建，但现场 Command 回调仍失败。
- 运行态修复后必须重新读取 `/api/status`、`/api/scenarios`，检查监听归属，并创建新的唯一 `run_id`；不能只看编译成功或旧页面截图。
- `AGENTS.md` 中列出的 `r0`、`r1` 是技能根目录别名，不是实际路径片段。实际调试技能路径是 `C:\Users\w_ankaieryasen\.agents\skills\systematic-debugging\SKILL.md`，前端技能路径是 `C:\Users\w_ankaieryasen\.codex\skills\oil-frontend\SKILL.md`。
- 当前本地分支只剩干净的 `main`，且根目录就是唯一登记的工作树。下一会话开始仍要先执行 `git status --short --branch`、端口检查和 `git remote -v`，不自动 push、建 PR 或切分支。
- 只读比较安装文件时输出文件名、大小、版本和哈希即可；不要把完整日志、响应正文或身份文件内容复制到交接文档。

### 7.7 推荐接手顺序

1. 重新确认当前 `43120`、`43121` 监听归属，以及 Revit/Executor 是否运行；不使用上一会话的 PID 作为当前事实。
2. 读取本节和第 5、6 节，再只读比较 2.0.8 备份与当前 2.0.11 的 `Main.dll`、配置、Addins、Executor 日志和安装包清单。
3. 沿着“请求到达 → Executor 接收 → Revit 调度 → Command 完成 → 结果回传 → Runner 断言”逐边界定位，不先改 validator。
4. 若确认 2.0.11 回归，先保留现有证据，再按授权选择官方修复/重新安装或受控回滚到 2.0.8；任何安装切换都要记录前后版本和唯一验证批次。
5. 现场修复后单独复跑 `C3-P012-EXECUTE`、`CC1-FIRST/SECOND` 和 `A2-P016-ORCHESTRATION`，核对真实终态、非空结果、180 秒窗口和 `run_id`；最后再复核门户最近结果与每日历史。

## 8. 历史索引

- 历史实现、测试、部署和远端治理过程：Git 提交记录及 `.codex` rollout summaries。
- 原始现场证据权威文件：`runtime/blackbox-runs/` 下对应 run 的 `result.json`、`events.jsonl`、`final.commit`。
- 运行数据默认不自动删除；任何 runtime 清理、迁移或归档都必须遵循 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./operations/RUNTIME_BACKUP_RESTORE.md)。
