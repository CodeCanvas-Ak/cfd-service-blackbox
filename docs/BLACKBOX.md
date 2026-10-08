# 正式服务器黑盒自动化契约

本文档把唯一正式方案 [`reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md) 中适合本机固定 HTTP Runner 的部分转成可执行契约，并明确 SSO/Session 受保护浏览器轨道的边界。正式方案决定当前接口、版本和限制；当前源码和测试决定 Runner 实际已经实现的能力。人工安装、Revit UI、WebSocket 现场协议验收、认证浏览器会话和业务正确性 Oracle 仍是独立验收轨道，不能由本项目的单个 PASS 替代。

已删除的旧需求文档、Foundation v1/v2、Executor/Command v2、SSE v1、suite v1 及其历史 `run_id` 只描述旧目标或旧版本契约，不再是当前正式接口依据，也不允许重新执行。

## 当前目标

| 项目 | 当前契约 |
| --- | --- |
| 正式审计入口 | `http://XZA000766616.lhwork.net/`，默认 HTTP 80 |
| 历史短主机入口 | 仅兼容读取冻结的旧 suite 证据，不属于当前客户端或正式监测目标 |
| 服务拓扑 | XZA 内网入口/NAT → 已完成当前版本切流的 Ubuntu 正式服务器 |
| 客户端 | Autodesk Revit 2019、Executor 2.0.12 |
| 测试模型 | 非生产项目或项目副本 |
| canonical Setup | `/downloads/revit/2.0.12/CopilotForDesign-Setup.exe` |
| canonical Update | `/downloads/revit/updates/production/2.0.12/CopilotForDesign-Update.zip` |
| 兼容 Setup | `/downloads/revit/production/2.0.12/CopilotForDesign-Setup.exe` |

`production-next` 只是隐藏兼容路径，不是服务器名称或正式主下载入口。旧 `:18000` 和 `10.30.1.106:8000` 只允许出现在历史来源或历史证据说明中。

## 外部发布通告覆盖边界

批准产物、历史字节和迁移细则统一以正式方案 §2.3～2.5 为准，不在本文件另维护摘要表。

| 通告事项 | 本仓库实现 | 验证边界 |
| --- | --- | --- |
| 当前 Revit Setup / Update、技能包、非 GET 读写边界与旧静态入口拒绝 | 原有固定场景已覆盖 | 最终正式目标结论只认当前唯一 run 的终态证据 |
| Revit 2.0.6～2.0.11 历史 Setup / Update、AutoCAD 1.0.6 历史 Setup | Release 场景追加固定大小、摘要、头部及非 GET 制品保护检查 | 不修改、不重写旧 run；历史 metadata 不随当前版本漂移 |
| AutoCAD 1.0.9 当前 Setup / Update | Release 场景追加固定产物检查 | 不下载安装器、不执行真实更新 |
| AutoCAD 1.0.3 / 1.0.5 旧链接 | 仅接受到当前同 authority AutoCAD Setup 的 302 | 零跟随、单请求，证据不包含完整 Location |
| AutoCAD 更新启用 | 固定 production 更新查询覆盖 1.0.6 升级、1.0.9 当前、1.0.10 不降级 | 版本/产品隔离；升级 URL、大小和批准摘要必须匹配 |
| Provider / 模型展示 | 认证监测允许托管选择项、只读模型；仍阻断可编辑凭据输入 | 不配置 Provider，不读取或导出 Key |
| Executor 在线与连接建立时间 | 沿用在线布尔、Registry 一致性和可解析时间，不添加心跳或版本 freshness 门禁 | 旧连接建立时间本身不是离线证据 |
| 设备/Profile 迁移、UAC、用户插件保留、兼容命令、AutoCAD partial/版本矩阵 | 正式方案登记分轨验收要求 | 属于客户端/服务器现场验证，不冒充本仓库实现或完整业务 PASS |

新增公开下载检查加入既有 Release / 主线 / 完整检查场景，不新增任意 URL、Header、Command 或请求体入口。新 run 在创建时冻结 `case_ids`，门户按本批次清单判断检查是否完整，避免旧部分完成时提前变绿；没有该字段的历史 run 保持原兼容判定。原持久认证监测 Profile 不变，门户浏览/刷新只读既有结果，不触发正式目标访问。

附件要求附完整响应或实测摘要时仍遵守本项目脱敏边界：只记录大小、匹配布尔、固定错误分类和观测时间，不记录秘密、完整正文或实测完整摘要。

## 正式方案 P0 前三阶段的实现状态

正式方案第 8～10 节的前三阶段已经按“可自动化契约”和“必须现场复核”拆开：

| 阶段 | 方案编号 | 本仓库状态 | 结论边界 |
| --- | --- | --- | --- |
| 公开入口和健康 | PLAN2-7.1 | `service.blackbox.foundation.v3` 已实现 | 在已切流正式服务器上执行固定 HTTP 只读请求；本机测试和单场景 `PASSED` 只代表该 Runner 场景，不代表切流后的完整业务验收 PASS |
| 第二阶段：下载与发布契约 | P0-06～P0-09 | `service.blackbox.release-contract.v1` 已实现 | 需要未跟踪的批准 release metadata；缺失时 fail-closed 且目标请求数为零。自动检查核验最终制品字节与 metadata；安装结果和外部部署行为仍须独立现场部署复核，两个提交号只保留为提供方声明的 provenance |
| 第三阶段：2.0.6 干净安装 | 安装、首次启动、enrollment | `scripts/Test-CleanInstallFixture.ps1` 仅验证脱敏离线清单；HTTP Runner 不执行真实安装 | 必须在 Revit 2019 + WebView2 隔离设备上人工/安装器轨道验证；离线 fixture、下载成功或健康检查均不能替代现场证据 |

正式服务器已完成当前版本切流；前三阶段仍按“可自动化契约”和“必须现场复核”分开记录。第三阶段以及安装、WebSocket、Command、AI 编排和业务正确性仍须由对应现场复核或专用协议工具提供独立证据，不能把切流事实或单个自动化 PASS 写成完整业务验收 PASS。该拆分与正式方案的授权、证据和切流后复核门禁保持一致。

2026-08-28 所有者将本轮发布与现场验收范围明确固定为 Revit 2019。通用落地页中的更宽版本营销文案不再阻断页面可达性检查，也不能作为 Revit 2020–2024 已获得发布支持或现场验收 PASS 的证据；实际版本仍由 release metadata、安装轨道和 Executor 状态分别验证。

## 后续阶段的离线实现状态

正式方案第 11～15.3 节中，能够在不接触真实服务器、安装器或 Revit 的部分已补为隔离 fixture：`scripts/Test-UpdateRollbackFixture.ps1` 在 `%TEMP%` 下合成基础 2.0.5→2.0.6 更新回滚，以及当前 2.0.11→2.0.12 版本发现，覆盖 metadata、pending、partial、SHA/size、staging/apply 和 transient 清理，并注入 staged-tree、root commit、Updater commit、manifest repair、post-verify 五个失败点及摘要篡改、缺失/额外 payload、路径穿越、绝对路径、User 数据路径、重复 entry、symbolic-link/junction entry、Revit 运行中十个安全变异。所有失败都要求旧 Revit 树、Updater、manifest 和用户数据保持不变，输出固定为 `field_acceptance=NOT_EXECUTED`；这只能证明本地回滚/更新编排契约，不能替代真实版本 E2E。

WebSocket 认证/断线、退出与网络中断、安装/enrollment、代理恢复和正式部署仍必须由独立受控现场复核完成；正常 AI SSE/会话支持固定脱敏指标记录。多设备不属于当前单机 Revit 2019 验收范围。

## 隔离和授权边界

- CFDServiceBlackbox 独立监听 `http://127.0.0.1:43120`；客户端 UIA、安装和真实 Revit 操作属于独立的外部验收轨道，不构成本项目的源码或运行时依赖。
- 源码默认 `blackbox_enabled=false`、目标地址为空。配置示例不构成现场授权。
- 配置目标 allowlist 精确匹配唯一 canonical FQDN、HTTP 80 和根路径；外部不能提供 Host、短主机、IP、端口或 URL。
- 外部调用者只能提交代码登记的 `scenario_id`，不能提交任意 URL、endpoint、Header、正文或 Command ID。
- 请求串行，自动重试次数为 0。未知结果停止；不得用第二次运行掩盖第一次结果。
- HTTP Runner 禁止重定向、Cookie 和系统代理，也不会修改 Windows 代理或 bypass list；它保持无状态，只覆盖公开入口/下载和本机固定契约。
- 受保护 API 不接受 `X-Device-MAC`-only、Bearer、导出 Cookie 或 `storageState` 作为认证替代；必须在另行批准的 Playwright persistent browser context 中复用真实 Django Session。Profile 未配置时返回 `Not configured`，Session 失效时返回 `Re-authentication required`，并在目标访问前停止。
- 只读 Command、固定 AI 编排、SSE 安全负例、WebSocket、安装和人工 Revit 操作分别授权。破坏性 Command、调用者自定义 AI Prompt、Skill/Plugin 安装删除、会话删除、Provider 配置和服务器配置修改不执行。
- 完整设备身份、Credential、Token、Prompt、完整响应正文、完整 Registry descriptor 和安装包完整 hash 不写入仓库或公开证据。

## 配置门禁

复制 `blackbox.config.example.json` 为未跟踪的 `blackbox.config.local.json`，只能在一次具体现场任务获得授权后填写。应用从当前工作目录读取该文件；配置变化后必须重启已确认属于本项目的进程。

基础目标访问同时要求：

1. `blackbox_enabled=true`；
2. `target_service_base_url` 精确为 `http://XZA000766616.lhwork.net`；
3. `test_device_id` 来自批准的专用测试设备，非空、不超过 128 字符且不含控制字符。

分轨门禁：

| 配置 | 允许范围 |
| --- | --- |
| `allow_executor_observation=true` | 读取当前测试设备的 Revit/Executor 状态和 Registry |
| `allow_command_tests=true` | 在 Executor/Registry 前置通过后，查询并执行固定只读 Command |
| `allow_sse_negative_tests=true` | 只执行 OPTIONS、空对象和非法 JSON SSE 安全负例 |
| `allow_ai_command_orchestration=true` / `ai_orchestration_second_command_id` | 固定 AI 两 Command 编排及第二个已批准只读 Command；不接受任意 Prompt 或 Command ID |
| `expected_revit_version=2019` | Executor 状态的目标 Revit 版本；Executor 具体版本不固定，仅检查在线连通性 |
| `expected_*_size_bytes` / `expected_*_sha256` | 未跟踪配置中的 Setup/Update release metadata；缺失时发布场景阻断 |
| `skill_package_path` / `expected_skill_package_*` | 固定 `/revit-command-template.zip`、文件名、`application/zip`、20160 字节和受控 SHA-256；任一不符时技能包场景阻断 |

任一必要门禁缺失时，整个对应场景为 `BLOCKED`，目标请求数必须为零。

主线 suite 需要 Foundation、Release metadata、Executor 观察和固定只读 Command 门禁同时满足。它是一个固定登记场景，不是批量代理：外部仍只能提交单个 suite `scenario_id`，执行器在一个 `run_id` 内按 Foundation → Release → Executor/Registry → Command 严格串行。项目数由后端目录派生；SSE 不进入 suite。

## 本机 API

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/` | 本机 ProofBoard；加载本身不访问正式目标 |
| GET | `/api/status` | 本机监听、配置门禁和活动运行摘要 |
| GET | `/api/auth-monitor/status` | 读取认证浏览器轨道的严格脱敏摘要及已有 Session 重验结果；不访问目标、不读取 Profile |
| GET | `/api/scenarios` | 当前代码登记的固定场景和阻断原因 |
| GET | `/api/monitor-profiles` | 读取唯一固定 `monitor-suite-v1` 的场景顺序、失败阶段、零重试和禁止任意调度能力；不触发运行 |
| GET | `/api/schedules` | 读取固定计划、下次 occurrence、最后触发和认证门禁摘要；不触发执行 |
| PUT | `/api/schedules/{scheduleId}` | 为已登记计划一次性保存 `enabled`、固定 cadence、`time_local`；不立即执行 |
| GET | `/api/schedules/{scheduleId}/occurrences?limit=20` | 倒序读取该计划最近 occurrence；默认 20，最大 100，不读取完整响应正文 |
| DELETE/POST | `/api/schedules/{scheduleId}/authorization`、`/resume` | 旧授权/恢复入口仅保留兼容路由并返回不支持；不改变 v3 计划状态 |
| POST | `/api/runs` | 请求体只接受一个登记的 `scenario_id` |
| GET | `/api/runs/{run_id}` | 读取脱敏运行和步骤摘要 |
| GET | `/api/runs` | 读取已提交历史；旧 v1 记录保持原 ID |
| POST | `/api/runs/{run_id}/cancel` | 请求取消当前运行 |

`202 Accepted` 只代表本机已接受并异步启动该 run，不代表目标已响应或存在等待队列。只有运行进入明确终态并形成完整 `final.commit`，才能复核该 Runner 场景。

ProofBoard 的回归趋势和基线对比是 `/api/runs` 已提交历史的派生视图：只比较相同 `scenario_id` 的终态记录，不纳入活动运行或被证据仓库隔离的记录，也不改写原始证据。每个新 run 冻结来源、场景契约、Runner 版本、目标/设备脱敏指纹和 Revit/Executor 基线；后端以最终提交和两份 SHA 返回 `evidence_integrity`。趋势、耗时差、基线到本轮的证据完整性及步骤/断言级“新增异常/恢复”只用于定位退化；历史基线即使为 `PASSED`，也不能证明正式服务器当前状态或替代新的唯一 `run_id`。历史 API 使用稳定游标分页，并支持场景、UTC 时间和终态筛选；`history-index.v1.json` 只负责摘要定位，缺失、陈旧或损坏时从原证据重建，每个返回 run 仍逐条校验三件套。原始 `result.json`、`events.jsonl`、`final.commit` 始终是权威。

### 中断恢复与耐久提交

- 新写 `result.json`、`events.jsonl` 每一行和 `final.commit` 都包含 `schema_version=2`、`contract_id` 和需求映射。v1 与旧无版本证据按 legacy 只读兼容并只在内存中规范化；显式未知未来版本保持原文件、以 `PERSISTENCE_SCHEMA_UNSUPPORTED` 隔离，不能猜测迁移或恢复成 PASS。
- 启动时只扫描本机 `runtime_root/runs/`。没有 `final.commit` 的 `PENDING/RUNNING` 会收敛为终态 `INTERRUPTED / RUN_INTERRUPTED_BY_PROCESS_EXIT`；恢复不调用 Transport、不补跑、不重试目标，并保留原 `target_accessed` 事实。
- 恢复时若本机时钟早于 `started_at_utc`，`ended_at_utc` 固定为开始时间且 `duration_ms=0`，不制造负时长。恢复再次中断时，只允许继续提交同一个 `INTERRUPTED` 结果。
- `result.json` 和 `events.jsonl` 的每次更新都先写同目录临时文件、写穿并 `Flush(true)`，再替换目标文件。JSONL 仅允许丢弃进程终止遗留的最后半行；中间坏行会让恢复失败关闭。
- 最终提交严格按 `result.json` → `events.jsonl` 完整 completion event → `final.commit` 顺序落盘。marker 最后写并绑定前两份文件 SHA；缺失、截断、权限拒绝或容量失败都不能形成已提交 PASS。
- 进程在终态结果已写、marker 尚未写时退出，该 run 不会被猜测为 `INTERRUPTED`，而是保持 `FINAL_EVIDENCE_NOT_COMMITTED` 隔离。仅创建了目录但没有有效 `result.json` 的记录以 `RUN_EVIDENCE_INCOMPLETE` 告警隔离。

这里的写穿、flush 和同目录替换建立的是本机文件系统耐久协议，不等于不可否认审计签名；拥有目录写权限的人仍可能同时改写全部文件。

## 受控调度契约

调度器只复用现有 `/api/runs` 执行能力，不新增目标执行接口，也不改变固定场景的请求和断言。当前只有一个可新配置的计划；旧 Foundation 计划及其状态/ledger 全部冻结只读，不继承开关或授权：

| 项目 | 固定值 |
| --- | --- |
| `schedule_id` | `automated-suite-v1` |
| `plan_id` | `automated-suite.v1` |
| 场景 | `service.blackbox.full-check-suite.v1`，包含当前 Registry 登记的主线与独立检查；精确清单以本 run 的 `case_ids` 为准，要求认证浏览器 Session |
| 时区 | `Asia/Shanghai` |
| cadence | `DAILY`（每日）、`WEEKDAYS`（工作日）、`HOURLY_WEEKDAYS`（工作日窗口内每小时）或 `HOURLY`（每天全天每小时） |
| 默认 cadence / 触发时间 | `HOURLY` / `10:00`；两种小时 cadence 都以 `time_local` 的分钟为锚点，每 60 分钟一次；`10:00` 对 `HOURLY` 表示每个整点触发 |
| 固定工作窗口 | `09:00–18:00`；继续约束 `DAILY`、`WEEKDAYS` 和 `HOURLY_WEEKDAYS`，不约束 `HOURLY` |
| 配置字段 | 仅 `enabled`、`cadence`、`time_local`；旧授权字段仅作历史兼容读取，不进入 v3 状态 |
| 自动重试 | `0` |
| 非 PASS 策略 | 记录本次 occurrence 的失败，下一 cadence 仍可继续 |

新 v3 计划持久状态默认 `enabled=false`；旧配置中的 plan、weekdays、开关和授权不流入 v3，因此配置示例只保留初始北京时间和固定工作窗口。旧授权字段只为历史状态兼容读取，当前 PUT 不接受授权内容，也不会把授权写回 v3 状态。原有三种 cadence 的时间窗和去重合同继续兼容；新增 `HOURLY` 只解除星期和 `09:00–18:00` 窗口限制，仍按 `time_local` 的分钟位形成每小时 occurrence。固定 suite 现要求真实浏览器 Session；认证摘要不可用时生产 `StartAsync` 会在创建 `run_id` 前返回 `AUTHENTICATED_BROWSER_SESSION_REQUIRED`，可用时由执行器将受保护 API 请求交给 Session bridge。Bridge 不复制或导出 Session，不接受任意 interval/cron、URL、Header、正文、Command ID 或场景数组。

调度器维持单活动 run：若手工或其他受控入口已有活动运行，本次 occurrence 标记为跳过，不进入队列；停机期间错过的时间点不在重启后补跑；一次 run 的状态轮询不算重试。`schedule_id + scheduled_for_utc` 形成 occurrence key，持久台账阻止进程重启后重复触发。

调度触发状态与黑盒运行终态是两个契约。触发摘要可表达 `STARTED`、`SKIPPED_ACTIVE_RUN` 或 `MISSED_DOWNTIME`；不得把这些值映射成某个场景的 `BLOCKED`。只有 `STARTED` 才关联新 `run_id`；关联运行不是 `PASSED`、`final.commit` 不完整或证据校验异常时，只记录本次 occurrence 为失败并清理跟踪状态，下一 cadence 可继续。

调度配置、状态和追加台账位于 `runtime_root/schedules/`，与 `runtime_root/runs/<run_id>/` 分开。新 v3 状态和台账不覆盖旧 `weekday-foundation-v2`、`hourly-foundation-v1` 或更早 `weekday-foundation-v1` 文件；旧计划均以 `HISTORICAL_READ_ONLY` 只读返回，不继承开关或授权。保存计划不会立即创建 `run_id`、claim occurrence 或补跑；旧撤销/恢复入口若存在，仅返回不支持的兼容结果。

`GET /api/schedules/{scheduleId}/occurrences` 只读返回最近的计划时点、trigger 状态、关联 `run_id`、run 终态、证据完整性和脱敏原因；默认 20 条、最大 100 条。后续 occurrence 仍会重新检查认证浏览器 Session 和其他执行门禁，但不会检查授权窗口或暂停状态。

本机可用性监控不属于调度计划。启用 `local_availability_monitor_enabled` 后，独立 worker 默认每 `900` 秒读取本机健康摘要并写入与 `runtime_root` 并列的 `runtime/availability-monitor/snapshots.jsonl`；该文件不属于黑盒 run 证据，摘要固定标记 `target_accessed=false`、`run_created=false`、`business_pass_written=false`。

历史调度中 46 项 suite 的旧 `PASSED` 只证明对应旧 `run_id`，不能证明当前认证或切流；当前版本不会为该受保护 suite 创建新的无状态调度 run。

## 固定外部监测契约

`BlackboxMonitorProfileCatalog` 只登记 `monitor-suite-v1`，本机只读 `/api/monitor-profiles` 公开其固定顺序：Foundation、Release 下载合同、Agent/Command surface、Executor/Registry、Command concurrency、AI 编排、技能包。profile 固定 `retry_count=0`、`stop_on_non_passed=true`，并明确禁止任意场景、任意 Cron 和立即执行。它是外部 CLI 的 allowlist，不是第二套内建持久化定时计划，也不改变 `automated-suite-v1`。

`scripts/Invoke-CFDBlackboxMonitor.ps1` 只调用本机 Runner；脚本先逐字段核对服务端 profile，每个场景创建自己的 `run_id` 并只轮询该 run，首个非 `PASSED`、终态超时或最终证据未验证时立即停止，不重试提交。固定 monitor profile/request Header 成对传入，后端只接受合法随机编号和属于该 profile 的场景，并在子 run provenance 中保存 `MONITOR`、profile 与请求编号；非法组合在创建 run 前拒绝。对外文本/JSON和 `runtime/monitor-summaries/<request-id>.json` 都只有六个字段：监测名称、结果、UTC 时间、请求编号、失败阶段、脱敏摘要；Prompt、回复正文、Token、Provider/API key、设备 ID、代理地址、完整 hash 和内部 `run_id` 不进入摘要。无状态 Runner 与受保护浏览器监测分轨；后者把严格字段摘要原子写入 `runtime/auth-monitor/status.json`，本机 API、ProofBoard 和 43121 状态门户只读投影未登录门禁、认证后 Floating、Profile/Session、脱敏身份与固定文字 AI/SSE 布尔状态，页面刷新不会启动浏览器或目标请求。该轨道支持 `Pass`、`Fail`、`Not configured`、`Re-authentication required`、`Not authorized` 或 `Deferred by design`，其中 `Pass` 只说明固定流程及其证据满足合同，不是业务或切流 PASS。Agent、Executor、Command 或 AI 受保护场景在创建无状态 run 前停止，必须转认证浏览器轨道。

`scripts/Invoke-CFDWebSocketProbe.ps1` 是单独的固定协议工具，不属于 HTTP 场景或 monitor profile。它只允许 canonical `ws://XZA000766616.lhwork.net/ws/executor/` 与 `ws://XZA000766616.lhwork.net/ws/client/` 两个路径；可记录升级、受控认证、协议版本、关闭码/类别、服务端错误码、online/offline/reconnect 顺序、重复会话与状态串用。认证 JSON 只允许位于已忽略的 `runtime/websocket-auth/`，拒绝链接，正文只在内存中使用，发送和接收均受超时约束；认证成功但缺少安全协议版本不能判为通过。工具实现和假传输自测并不构成现场执行；当前仍无可据此宣称的现场 WebSocket 认证/恢复结论。

既有调度前置与用户显式启动场景的轻量 `/api/me` Session 重验会保留内存脱敏观察，只含 `observed_at_utc` 和 `state`。认证摘要 API 的可选 `session_verification` 字段只读返回该观察；门户 SSO 行优先使用较新的观察及其真实时间，不把完整监测摘要的 30 秒 freshness 当作真实登录失效。Session 观察的 90 秒有效期覆盖后台 30 秒观察周期、单次请求及门户缓存；真实 401 显示需要重新认证，超时、非法结果、未来或过期观察保持 `UNKNOWN`。目标访问未启用或目标不在固定 allowlist 时，后台不执行 Session 重验。该字段不改写固定文字 AI、完整监测 `Pass`、历史证据或八项总状态，状态读取和页面刷新仍不访问正式目标。

### Executor 在线状态与时间字段语义

正式 Executor HTTP 状态契约不提供 heartbeat、renew、ACK 或基于 TTL 的在线租约。当前在线事实只由连接状态的 `online` 布尔字段决定：连接存在且服务端报告 `online=true` 才可继续检查；连接断开或报告 `online=false` 时必须保持 fail-closed。`last_seen_at` 表示该 Executor 连接建立时间，仅用于展示和可解析性校验，不表示最后活动时间，也不能与当前时间比较来判断 freshness。Runner 不生成 `EXECUTOR_HEARTBEAT_STALE`，也不会因为连接建立时间较早而阻断后续步骤。

独立 WebSocket 探测器只观察登记的升级、认证、online/offline/reconnect、关闭和重复会话事件；它不是正式 Executor HTTP 状态的 renew/fencing 实现。除非服务端另行发布并登记协议，Runner 不伪造 heartbeat、ACK、TTL 或旧连接 fencing，也不修改官方客户端 DLL。

## 当前登记场景

除正式服务器场景外，`service.blackbox.ai-service-connectivity.v1` 登记了 Youngala
`https://sub.youngala.com/v1/responses` 的只读连通性探测。探测固定使用
`gpt-5.6-sol`、`gpt-5.6-terra`、`gpt-5.6-luna`、`gpt-6-astra`、`gpt-6-sol`、`gpt-6-luna`、`gpt-6.1-sol` 和 DeepSeek V4.1 Flash 的官方 Responses 模型 `deepseek-flash` 与短文本“回复 OK”，禁用工具、联网、文件、图像和存储，串行、零重试；GPT 模型使用 `reasoning.effort=low`，DeepSeek 使用 `reasoning.effort=none` 关闭默认思考，以免思考 token 占用短探测的输出上限。Sub2API 配置中的 `deepseek-v4-pro` 已作为兼容别名单独实测，当前固定探测使用官方 Flash ID。每个模型至少等待 90 秒（DeepSeek 仍走同一固定 Responses 轨道）；八个模型分别发送一次请求并分别记录终态，因此某个模型失败不会把其他模型伪造成 `PREVIOUS_STAGE_NOT_PASSED`，但该模型自身仍按 fail-closed 规则判定。`deepseek-chat` 仍属于 Chat Completions 名称，不属于当前探测目录。
GPT/OpenAI Key 与 DeepSeek Key 仅可通过本机 loopback 控制面配置，分别使用当前 Windows 用户 DPAPI 独立加密持久化在运行时目录，重启后由同一用户恢复；既不写入配置/运行证据，也不记录完整响应或 Prompt。该场景仍按模型串行、零重试处理；单个模型返回未知或失败时只停止该模型自己的判定，后续模型继续各自发送一次固定请求并记录终态。完整检查批次同样保留每个模型自己的结果，不因其他组件或模型失败而跳过本模型。清除接口同时清除内存值和两份持久化文件；无法解密或文件损坏时按未配置处理，结果通过既有运行状态映射为 `HEALTHY`、`ATTENTION` 或 `UNKNOWN`。

当前 Registry 共 12 个场景。主线保留原兼容 case 身份并追加正式方案登记的固定发布检查；历史 run 按原证据读取，不补写新增 case。公开 Foundation 按 2.0 方案独立为 4 项。增量统一映射到唯一 2.0 方案的 `PLAN2-*` requirement，并在 evidence v2 中保存 `requirement_id`。客户端不能创建 case、修改方法或替换路径。

ProofBoard 继续显示冻结 `acceptance-suite.v2` 的历史证据；认证摘要可用时，前端允许提交受保护场景，Runner 通过 Playwright Session bridge 发送其固定 `/api/*` 请求。认证缺失时 `/api/scenarios` 返回 `AUTHENTICATED_BROWSER_SESSION_REQUIRED`，前端不会提交无状态 run。公开 Foundation、Release 和技能包合同仍可按各自门禁独立运行。

### `service.blackbox.acceptance-suite.v2`

主线 suite 保留旧 Foundation 受保护兼容 case，以及受保护 Executor 和 Command，因此整个 suite 标记为认证浏览器轨道；认证摘要可用时，生产 RunManager 与 Executor 将受保护 API 请求路由到浏览器 bridge，认证缺失时在创建/发送前双层阻断并保持零目标请求。公开 Foundation 的生产执行路径只有 4 项。

### `service.blackbox.foundation.v3`

覆盖 PLAN2-7.1 的 4 项公开只读契约：canonical Landing、Floating、目标 `/health/live` 和 `/health/ready`；Floating 必须同时带 `no-store/no-cache`。它不访问短主机，不发送设备身份，不访问 Agent、Conversation 或其他受保护 API；所有 HTTP 请求禁用系统代理。主线 suite 中的旧入口 case 身份只为历史形状兼容保留，不改变当前唯一正式 authority。

### `service.blackbox.release-contract.v1`

覆盖 P0-06～P0-09：隐藏兼容下载页、canonical/兼容 Setup、canonical Update ZIP、未知版本/文件/旁路拒绝、三个固定制品端点的 HEAD/POST/PUT/PATCH/DELETE/OPTIONS 非 GET 读写边界，以及 production update 的当前 2.0.12 发布、旧版本升级、当前版本不重复更新、未知 channel 和非 Revit 产品隔离固定矩阵。非 GET 不再要求统一 `405 Allow: GET`：HEAD/OPTIONS 等读方法接受正式服务认可的探测响应，写方法仍必须保持安全拒绝；受控重定向必须仍指向批准入口。非 Revit 查询可以明确返回 `400 unsupported_production_software`；若同一服务已登记支持 AutoCAD，则 `200` 响应必须保持 `software=autocad`、production 通道、批准主机下的 AutoCAD ZIP 路径、完整包元数据和敏感字段为空，不能串用 Revit 制品。升级响应必须让 canonical URL、`size` / `package_size_bytes` / `package_size`、SHA-256 和版本结论与批准的实际制品字节一致；证据只保存匹配布尔值，不保存完整摘要。黑盒测试机仍须独立复核最终 Setup/ZIP、已配置 release metadata、实际安装结果和最终入口可观察的外部部署行为。现有 `executor_source_commit` 与 `release_commit` 字段为兼容历史 schema 继续保留，但其值只是提供方声明的 provenance，测试机未独立验证，不能将其写成测试机确认的源码/发布身份。direct-intranet 代理绕过和恢复行为继续由独立现场复核，不能由自动下载检查替代。

Setup/ZIP 只在内存中流式检查 PE/ZIP 标记、大小、SHA-256 和响应头，硬上限 512 MiB。完整正文和摘要不落盘、不写日志；双 Setup 只保存 `identity_match=true/false`。缺少未跟踪 release metadata 时整个 Release 场景为 `BLOCKED / RELEASE_METADATA_NOT_CONFIGURED`，目标请求数为零。服务端故障注入的 `503 production_update_unavailable` 只在隔离 fixture 验证，不在正式服务上篡改产物。

### `service.blackbox.executor-readonly.v3`

- `E3-P010-STATUS`：Revit 2019、online Executor、可解析的连接建立时间和非零 `commands_version`；`last_seen_at` 不参与 freshness 判定，Executor 具体版本只作观察，不作为通过条件；不假设顶层 `online` 字段。
- `E3-P011-REGISTRY`：9 个 Addin 分组 / 66 个 online Command，固定只读 Command 为 registered、online、non-destructive，并包含可校验的 input/output schema。当前 API 的 `plugin_is_built_in=false` 且不返回 tier，因此来源和 tier 不由该自动检查推断，仍由独立发布来源复核；显式返回非 `best` tier 时继续拒绝。

请求统一发送 `X-Device-MAC` 与 `X-CFD-Client: floating-ui`。Runner 只保存计数和字段断言，不保存完整 Registry descriptor。

### `service.blackbox.command-readonly.v3`

复用紧邻的 E3 前置；只有 Executor 最近心跳新鲜时才提交固定 `revit.Copilot.Context.GetCurrentDocumentInfoCommand` 与空 object args，等待上限 90 秒且不重试。响应必须满足 `ok=true`、`wait=true`、非空 request_id、`result.status=completed`、非空 `content[]`，并依据 Registry `output_schema` 验证字段直接位于 content item。模型是否未修改和字段业务值是否正确仍由独立 Revit Oracle 判定。

P0-13 未知 Command 等安全失败只由隔离 fixture 和外部受控证据覆盖；本 Runner 不新增任意 Command ID 或破坏性负例。

### `service.blackbox.command-concurrency.v1`

先读取 Executor 状态与 Registry，并要求 Executor 最近心跳不超过 5 分钟；冻结固定 `GetCurrentDocumentInfoCommand` 和第二个同时满足 online、registered、non-destructive、object schema、无必填输入的只读 Command；任一前置失败时两个执行请求均不发送。两个 `/api/commands/execute` 请求随后由同一个认证浏览器上下文在一次 page-side `Promise.all` 中近同时提交，避免两个 persistent-context 进程争用同一 Profile 后退化为串行；两个目标请求仍各自执行一次且不重试。响应分别要求 HTTP 200、`ok=true`、非空且不同的 `request_id`、`result.status=completed` 和非空 content。证据只保存请求号指纹和脱敏断言；任一请求失败不会把另一请求的终态改写为成功或失败。

该自动化能够证明 Runner 近同时发出了两个固定请求、各响应终态独立且 request ID 未串用。产品侧是否真正避免两个 Command 同时进入 Revit 执行区，只有服务端返回可靠的开始/完成时间或等价协议字段时才能自动断言；当前不得仅凭客户端任务重叠或总耗时宣称“不重入 Revit”。

### `service.blackbox.sse-negative.v2`

- `S2-P014-OPTIONS`：`OPTIONS /api/chat/stream` 返回 204，不创建会话。
- `S2-P015-EMPTY` 与 `S2-P015-INVALID-JSON`：POST 统一携带专用设备身份与 `X-CFD-Client: floating-ui`；进入 SSE 前允许受控 400，进入 SSE 后必须以 `done` 或 `error` 等明确 terminal 结束，且不泄露堆栈、Credential、Token 或 Prompt。

本 SSE 负例场景不发送正常 AI Prompt，不验证模型回复、会话查询、工具调用或 Provider；固定无工具文字 AI 仅在另行批准的真实浏览器 Session 轨道中验证，且不要求用户输入 Provider、Model 或 API key。

### `service.blackbox.ai-command-orchestration.v1`

本场景覆盖固定 AI → Command 编排：先通过 Executor/Registry 前置，再向固定 `/api/chat/stream` 发送测试消息。请求体与当前正式 Floating 实现一致，只发送 `message`，在已有会话时才附带 `conversation_id`，不注入历史版本的 `command_ids` 字段。真实 Agent 允许先产生 `ai_plan` 或 assistant 流式分片；随后必须恰好两次 `command/run`，按固定顺序携带两个 Command ID，均返回 `status=completed`；流中必须形成 assistant 文本和 terminal，且 terminal 位于第二个 Command 之后。第三个 Command、retry、静默断流或错误后无 terminal 均失败。会话持久化与恢复不在本自动化场景内，改由独立认证浏览器监测复核。第二个 Command 可由受控配置预先冻结；未配置时，执行器只从本次 Registry 响应中按完整条件筛选一个候选并冻结到当前 run，找不到候选时返回 `BLOCKED / SECOND_READONLY_COMMAND_NOT_APPROVED`，不得猜测或放宽条件。证据只保存顺序、计数、耗时、命令身份指纹和布尔结论，不保存 Prompt 或完整正文。

### `service.blackbox.revit-command-skill-package.v1`

canonical 路径固定为 `/revit-command-template.zip`。GET 必须返回 HTTP 200、`Content-Disposition` attachment 文件名 `revit-command-template.zip`、`application/zip`、声明和实收长度均为 20160 字节、受控 SHA-256 匹配，并同时满足 `nosniff`、`no-referrer`、`noindex`、`no-store`。Transport 只在内存中打开 ZIP，拒绝绝对/穿越 entry，并确认至少含命令开发模板和 README/使用说明；完整包和完整摘要不落盘。canonical 路径的 HEAD、POST、PUT、PATCH、DELETE、OPTIONS 均为 405；旧 `/static/revit-command-template.zip` 的 GET、HEAD、POST、PUT、PATCH、DELETE、OPTIONS 均为 404。缺少任一固定 metadata 时返回 `BLOCKED / SKILL_PACKAGE_METADATA_NOT_CONFIGURED` 且目标请求数为零，不执行 Skill 安装。

### `service.blackbox.agent-command-surface.v1`

固定五项改版接口合同：`POST /api/agent/action` 非法 JSON 必须 400 且错误明确、脱敏；`command/list` 必须返回 `commands[]`、`command_id`、`name` 并含固定只读 Command；`command/schema` 必须返回 `available`、`input_schema`、`output_schema`；兼容下载页 POST 必须 405；兼容 Setup 目录下固定未知文件名必须 404。方法、endpoint、Command ID 和请求体全部由目录登记，不提供任意代理能力。

## 不由当前 HTTP Runner 自动覆盖的轨道

以下内容仍属于正式方案的必测范围，但必须用人工验收、隔离 fixture、真实 Executor 或批准的专用协议工具完成：

- 最终制品、已配置 metadata、安装结果、外部部署行为、39 文件 manifest、签名边界和外部支持文案；`executor_source_commit` / `release_commit` 只记录提供方声明的 provenance，不是测试机独立验证；
- 2.0.6 干净安装/enrollment、旧 2.0.4/2.0.5 bootstrap、代理绕过/恢复和后续版本 update E2E；
- Revit 2019 首次启动、Floating、Commands 面板和插件/Command 汇总一致性；
- 错误输入提示、断线/重连、刷新后的结果持久化、正常退出和再次启动；
- 固定 WebSocket 探测器之外的真实 Executor/Floating 联合行为，以及尚未现场执行的 `/ws/executor/`、`/ws/client/` 认证、上下线和恢复结论；
- 只读 Command 的独立业务 Oracle；
- Command 安全失败 fixture、正常 AI SSE/会话和服务重建后的结果保持。

这些轨道未完成时，即使全部 Runner 场景为 `PASSED`，也不能写“具备切入正式流量的基础”。

## 状态和证据

- `PASSED`：当前固定场景的全部文档断言满足；
- `FAILED`：目标明确响应，但状态、类型或字段不符合契约；
- `BLOCKED`：配置、授权或前置步骤不满足，且受阻步骤未发送请求；
- `INCONCLUSIVE`：超时、连接中断、响应过大或没有明确终态；
- `ERROR`：Runner 自身异常；
- `CANCELLED`：调用者明确取消。

证据目录为 `runtime/blackbox-runs/runs/<run_id>/`，默认被 Git 忽略。公开文件只有：

- `result.json`；
- `events.jsonl`；
- `final.commit`。

最终提交先写结果，再追加 `run.completed`，最后用 `final.commit` 绑定前两份文件的 SHA-256。提交后不可写；marker 缺失、ID 或 SHA 不一致、提交后被改写时，读取必须 fail-closed 为 `ERROR / FINAL_EVIDENCE_NOT_COMMITTED`。

证据只记录脱敏方法/路径、HTTP 状态、Content-Type、响应大小、耗时、固定错误码和断言布尔值。历史旧目标证据继续原样保留，但不得改写、重跑或外推为新入口结果。
