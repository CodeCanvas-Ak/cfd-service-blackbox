# 正式服务器黑盒自动化契约

本文档把 [`reference/revit-executor-test-plan.md`](./reference/revit-executor-test-plan.md) 中适合本机固定 HTTP Runner 的部分转成可执行契约。正式方案决定当前接口、版本和限制；当前源码和测试决定 Runner 实际已经实现的能力。人工安装、Revit UI、WebSocket 协议和业务正确性 Oracle 仍是独立验收轨道，不能由本项目的单个 PASS 替代。

旧 [`reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./reference/ORIGINAL_REQUIREMENTS_V0.1.md)、`service.blackbox.foundation.v1` 及其历史 `run_id` 只描述旧目标和 Stable 1.x，不再是当前正式接口依据，也不允许重新执行。

## 当前目标

| 项目 | 当前契约 |
| --- | --- |
| 批准入口 | `http://XZA000766616.lhwork.net:18000/` |
| 服务拓扑 | XZA 内网入口/NAT → 建设与测试阶段的 Ubuntu 正式服务器 |
| 客户端 | Autodesk Revit 2019、Executor 2.0.3 |
| 测试模型 | 非生产项目或项目副本 |
| 下载页 | `/downloads/revit/production-next/` |
| 固定安装包 | `/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe` |

`production-next` 只是下载通道和兼容路径，不是服务器名称。旧 `10.30.1.106:8000` 只允许出现在历史来源或历史证据说明中。

## 隔离和授权边界

- CFDServiceBlackbox 独立监听 `http://127.0.0.1:43120`；同级 `cfd-proof-runner` 使用 `43119`，两者没有源码、解决方案或运行时依赖。
- 源码默认 `blackbox_enabled=false`、目标地址为空。配置示例不构成现场授权。
- 目标 allowlist 精确匹配协议、主机、端口和根路径；查询串、片段、其他主机、IP 或端口均拒绝。
- 外部调用者只能提交代码登记的 `scenario_id`，不能提交任意 URL、endpoint、Header、正文或 Command ID。
- 请求串行，自动重试次数为 0。未知结果停止；不得用第二次运行掩盖第一次结果。
- HTTP Runner 禁止重定向、Cookie 和系统代理。内网代理例外属于人工环境准备，不由 Runner 修改。
- 只读 Command、SSE 安全负例、WebSocket、安装和人工 Revit 操作分别授权。破坏性 Command、真实 AI Prompt、Skill/Plugin 安装删除、会话删除、Provider 配置和服务器配置修改不执行。
- 完整设备身份、Credential、Token、Prompt、完整响应正文、完整 Registry descriptor 和安装包完整 hash 不写入仓库或公开证据。

## 配置门禁

复制 `blackbox.config.example.json` 为未跟踪的 `blackbox.config.local.json`，只能在一次具体现场任务获得授权后填写。应用从当前工作目录读取该文件；配置变化后必须重启已确认属于本项目的进程。

基础目标访问同时要求：

1. `blackbox_enabled=true`；
2. `target_service_base_url` 精确为 `http://XZA000766616.lhwork.net:18000`；
3. `test_device_id` 来自批准的专用测试设备，非空、不超过 128 字符且不含控制字符。

分轨门禁：

| 配置 | 允许范围 |
| --- | --- |
| `allow_executor_observation=true` | 读取当前测试设备的 Revit/Executor 状态和 Registry |
| `allow_command_tests=true` | 在 Executor/Registry 前置通过后，查询并执行固定只读 Command |
| `allow_sse_negative_tests=true` | 只执行 OPTIONS、空对象和非法 JSON SSE 安全负例 |
| `expected_revit_version=2019` | Executor 状态的目标 Revit 版本 |
| `expected_executor_version=2.0.3` | Executor 状态的目标客户端版本 |

任一必要门禁缺失时，整个对应场景为 `BLOCKED`，目标请求数必须为零。

主线 suite 需要 Foundation、Executor 观察和固定只读 Command 三项门禁同时满足。它是一个固定登记场景，不是批量代理：外部仍只能提交单个 suite `scenario_id`，执行器在一个 `run_id` 内按 F2→E2→C2 严格串行执行 17 项。E2 紧邻 C2，既形成 Executor/Registry 轨道结果，也作为 Command 的即时前置；SSE 不进入 suite。

## 本机 API

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/` | 本机 ProofBoard；加载本身不访问正式目标 |
| GET | `/api/status` | 本机监听、配置门禁和活动运行摘要 |
| GET | `/api/scenarios` | 当前代码登记的固定场景和阻断原因 |
| GET | `/api/schedules` | 读取固定计划、授权、下次 occurrence、最后触发和暂停摘要；不触发执行 |
| PUT | `/api/schedules/weekday-foundation-v1` | 一次性保存 `enabled`、单个允许的 `scenario_id`、`weekdays` 和 `time_local`；不立即执行 |
| POST | `/api/runs` | 请求体只接受一个登记的 `scenario_id` |
| GET | `/api/runs/{run_id}` | 读取脱敏运行和步骤摘要 |
| GET | `/api/runs` | 读取已提交历史；旧 v1 记录保持原 ID |
| POST | `/api/runs/{run_id}/cancel` | 请求取消当前运行 |
| POST / GET | `/api/acceptance-batches` | 创建或列出受控验收批次；创建只保存授权引用指纹 |
| GET | `/api/acceptance-batches/{batch_id}` | 读取批次并重新校验已关联自动化证据 |
| PUT | `/api/acceptance-batches/{batch_id}/tracks/{track_id}` | 关联固定自动化轨道或保存受控人工复核 |

`202 Accepted` 只代表本机已接受并异步启动该 run，不代表目标已响应或存在等待队列。只有运行进入明确终态并形成完整 `final.commit`，才能复核该 Runner 场景。

ProofBoard 的回归趋势和基线对比是 `/api/runs` 已提交历史的派生视图：只比较相同 `scenario_id` 的终态记录，不纳入活动运行或被证据仓库隔离的记录，也不改写原始证据。每个新 run 冻结来源、场景契约、Runner 版本、目标/设备脱敏指纹和 Revit/Executor 基线；后端以最终提交和两份 SHA 返回 `evidence_integrity`。趋势、耗时差、基线到本轮的证据完整性及步骤/断言级“新增异常/恢复”只用于定位退化；历史基线即使为 `PASSED`，也不能证明正式服务器当前状态或替代新的唯一 `run_id`。历史 API 使用稳定游标分页，并支持场景、UTC 时间和终态筛选；`history-index.v1.json` 只负责摘要定位，缺失、陈旧或损坏时从原证据重建，每个返回 run 仍逐条校验三件套。原始 `result.json`、`events.jsonl`、`final.commit` 始终是权威。

### 中断恢复与耐久提交

- 新写 `result.json`、`events.jsonl` 每一行和 `final.commit` 都包含 `schema_version=1`。旧无版本证据按 legacy 只读兼容并只在内存中规范化；显式未知未来版本保持原文件、以 `PERSISTENCE_SCHEMA_UNSUPPORTED` 隔离，不能猜测迁移或恢复成 PASS。
- 启动时只扫描本机 `runtime_root/runs/`。没有 `final.commit` 的 `PENDING/RUNNING` 会收敛为终态 `INTERRUPTED / RUN_INTERRUPTED_BY_PROCESS_EXIT`；恢复不调用 Transport、不补跑、不重试目标，并保留原 `target_accessed` 事实。
- 恢复时若本机时钟早于 `started_at_utc`，`ended_at_utc` 固定为开始时间且 `duration_ms=0`，不制造负时长。恢复再次中断时，只允许继续提交同一个 `INTERRUPTED` 结果。
- `result.json` 和 `events.jsonl` 的每次更新都先写同目录临时文件、写穿并 `Flush(true)`，再替换目标文件。JSONL 仅允许丢弃进程终止遗留的最后半行；中间坏行会让恢复失败关闭。
- 最终提交严格按 `result.json` → `events.jsonl` 完整 completion event → `final.commit` 顺序落盘。marker 最后写并绑定前两份文件 SHA；缺失、截断、权限拒绝或容量失败都不能形成已提交 PASS。
- 进程在终态结果已写、marker 尚未写时退出，该 run 不会被猜测为 `INTERRUPTED`，而是保持 `FINAL_EVIDENCE_NOT_COMMITTED` 隔离。仅创建了目录但没有有效 `result.json` 的记录以 `RUN_EVIDENCE_INCOMPLETE` 告警隔离。

这里的写穿、flush 和同目录替换建立的是本机文件系统耐久协议，不等于不可否认审计签名；拥有目录写权限的人仍可能同时改写全部文件。

## 验收批次契约

验收批次固定包含 4 条自动化轨道（Foundation、Executor、只读 Command、SSE 安全负例）和 5 条人工轨道（客户端/Revit、Command Oracle、WebSocket 恢复、多设备、退出重启），不得新增任意轨道。自动轨道只接受同场景、终态、`evidence_integrity=VERIFIED` 且完整落在批次授权 UTC 窗口内的 `run_id`；首条自动化证据冻结目标、设备脱敏指纹及 Revit/Executor 版本，后续轨道必须一致。批次每次读取都会重新校验证据，证据失效时状态改为阻断。人工轨道只接受登记状态、复核人别名、`controlled-evidence:` 引用和授权窗口内的 UTC 观察时间。

批次状态只可能是 `INCOMPLETE`、`BLOCKED` 或 `READY_FOR_OWNER_REVIEW`。最后一种只表示九条轨道材料齐备，仍需所有者独立复核；它不是整体 PASS，也不构成切流授权。可变汇总保存在 `runtime_root/acceptance-batches/state.json`，不替代 `runs/<run_id>/` 的不可变原始证据。

## 受控调度契约

调度器只复用现有 `/api/runs` 执行能力，不新增目标执行接口，也不改变固定场景的请求和断言。当前代码目录只登记一个计划：

| 项目 | 固定值 |
| --- | --- |
| `schedule_id` | `weekday-foundation-v1` |
| `plan_id` | `weekday.foundation.v1` |
| 场景 | `service.blackbox.foundation.v2` |
| 时区 | `Asia/Shanghai` |
| 默认工作日 | 周一至周五；页面可选择星期一至星期日中的任意非空组合 |
| 默认触发时间 | `10:00`；页面可调整为服务器窗口内的任意 `HH:mm` |
| 可编辑时间窗口 | `09:00–18:00` |
| 自动重试 | `0` |
| 非 PASS 策略 | 暂停并等待人工复核 |

源码和配置示例默认 `scheduler_enabled=false`。一次 occurrence 只有在下列条件同时成立时才能创建唯一 `run_id`：时间、窗口和工作日配置有效，计划 ID 已登记、Foundation 目标门禁已满足、`schedule_authorization_reference` 有效、`schedule_authorized_from_utc` 和 `schedule_authorized_until_utc` 均已配置，且该 occurrence 位于授权有效期和服务器窗口内。无效时间或工作日配置保持 `CONFIGURATION_INVALID` 且不创建 run；服务器在线或处于上班时间本身不构成授权。

调度器维持单活动 run：若手工或其他受控入口已有活动运行，本次 occurrence 标记为跳过，不进入队列；停机期间错过的时间点不在重启后补跑；一次 run 的状态轮询不算重试。`schedule_id + scheduled_for_utc` 形成 occurrence key，持久台账阻止进程重启后重复触发。

调度触发状态与黑盒运行终态是两个契约。触发摘要可表达 `STARTED`、`SKIPPED_ACTIVE_RUN`、授权窗口外跳过或 `MISSED_DOWNTIME`；复核状态由独立的 `SUSPENDED` 和暂停原因表达，不得把这些值映射成某个场景的 `BLOCKED`。只有 `STARTED` 才关联新 `run_id`；关联运行不是 `PASSED`、`final.commit` 不完整或证据校验异常时，计划必须暂停，不能重新发送请求。

调度配置、状态和追加台账位于 `runtime_root/schedules/`，与 `runtime_root/runs/<run_id>/` 分开。公开摘要不包含完整设备身份、Token、响应正文或授权材料正文。页面和 `PUT /api/schedules/weekday-foundation-v1` 只允许一次性保存 `enabled`、单个 `scenario_id`、`weekdays`、`time_local`；未知字段和不在服务器 `allowed_scenario_ids` 中的场景一律拒绝。保存不会调用调度 tick、创建 `run_id`、claim occurrence、追加运行台账或补跑当前已经到时的 occurrence。当前长期授权只覆盖 Foundation；其他轨道必须先建立各自的调度授权契约。接口仍不提供任意 Cron、URL、endpoint、Header、正文、Command ID、场景数组、立即运行或外部通知。

被调度的 Foundation v2 即使为 `PASSED`，仍只证明该固定场景的局部自动化结论，不是系统或正式切流 PASS。

## 当前登记场景

### `service.blackbox.acceptance-suite.v1`

ProofBoard 的一键主线入口。固定执行顺序如下：

1. F2-01～F2-12：Foundation v2；
2. E2-01～E2-02：Executor/Registry v2，同时作为随后 Command 的即时前置；
3. C2-01～C2-03：固定只读 Command v2。

整个 suite 只创建一个 `run_id` 和一份最终提交证据，自动重试为 0。任一 `INCONCLUSIVE` 或 Runner `ERROR` 会阻止后续请求；C2 之前任一前置不是 `PASSED` 时，C2 保持 `BLOCKED`。suite `PASSED` 仍只是这 17 项自动化的局部结论，不替代客户端、协议、Revit Oracle 或正式切流授权。

### `service.blackbox.foundation.v2`

安全 HTTP 基线，不安装客户端、不执行 Command、不发送 Prompt：

| Case | 固定请求 | 主要断言 |
| --- | --- | --- |
| F2-01 | `GET /` | 200、HTML、非空、不是常见错误页 |
| F2-02 | `GET /floating.html` | 200、HTML、非空 |
| F2-03 | `GET /downloads/revit/production-next/` | 200、HTML、非空 |
| F2-04 | `GET` 固定 2.0.3 安装包 | 200、允许的 Windows executable 类型、非零大小、attachment、nosniff、no-referrer、immutable cache；不保存二进制正文 |
| F2-05 | `GET` 未知 2.0.4 固定路径 | 404 |
| F2-06 | `GET` 2.0.3 下未知文件 | 404 |
| F2-07 | `POST` 下载页 | 405 |
| F2-08 | `POST` 固定安装包 | 405 |
| F2-09 | `POST /api/agent/state`，`{}` | 200、Agent Runtime 状态和活动 Agent 数，且无秘密字段 |
| F2-10 | `POST /api/agent/action`，`system/ping` | 200、`ok=true`、endpoint 正确、结果状态为 ok |
| F2-11 | `POST /api/agent/action`，`unknown/test` | 404、明确 unknown endpoint、不得伪装成功 |
| F2-12 | `POST /api/agent/action`，非法 JSON | 400、明确 invalid JSON、安全失败 |

页面和下载请求不携带设备身份；需要身份的 Agent API 才携带 `X-Device-MAC`。Runner 的 HTTP 客户端不使用系统代理，因此不会把本机代理 502 写成目标服务结论。

F2-04 是下载响应元数据验证，不代替人工完整下载、PE 识别、签名检查、SmartScreen 决策和安装回滚验收。

### `service.blackbox.executor-readonly.v2`

| Case | 固定请求 | 主要断言 |
| --- | --- | --- |
| E2-01 | `GET /api/status/<TEST_DEVICE_ID>` | 200、`ok=true`、Revit 2019、Executor 2.0.3、在线 Executor、有效 `last_seen_at`、`commands_version>0` |
| E2-02 | `POST /api/capabilities/list`，`{"software":"Revit"}` | 200、`ok=true`、在线 Command 非空；固定只读 Command 必须在线、registered、non-destructive，且 descriptor 含插件、schema 等必需摘要 |

两项都发送 `X-Device-MAC` 和 `X-CFD-Client: floating-ui`。这里的“已加载插件”只统计当前在线 Executor 同步且至少有一个 `availability=online` Command 的插件，不把历史 offline Registry 项计入。

Runner 只保存字段存在性、版本匹配、计数和在线状态摘要；Floating“关于”页与 Commands 面板的一致性仍由人工轨道核对。

### `service.blackbox.command-readonly.v2`

执行顺序固定，任一前置失败时后续步骤不发送请求并标记为 `BLOCKED / PRECONDITION_NOT_PASSED`：

| Case | 固定请求 | 主要断言 |
| --- | --- | --- |
| E2-01 | Executor 状态 | Revit 2019 / Executor 2.0.3 在线 |
| E2-02 | 当前 Registry | 固定 Command 在线、registered、non-destructive |
| C2-01 | Agent `command/list`，`params.software=Revit` | 返回当前 Revit Command 列表并包含固定 ID |
| C2-02 | Agent `command/schema`，固定 Command ID | 返回 input/output schema 或明确不可用；不可用时不能继续执行 |
| C2-03 | `POST /api/commands/execute`，固定 `GetCurrentDocumentInfoCommand` 与空 object 参数 | 返回 request_id 和明确 completed 结构化结果，不接受替换 Command |

该场景只证明固定外部行为契约。结果是否与当前 Revit 项目相符、执行前后模型是否未修改，必须由固定测试模型和独立 Revit Oracle 判断；没有 Oracle 不能写成业务正确性 PASS。

### `service.blackbox.sse-negative.v1`

| Case | 固定请求 | 主要断言 |
| --- | --- | --- |
| S1-01 | `OPTIONS /api/chat/stream` | 当前 Runner 固定要求 204，不发送 Prompt |
| S1-02 | `POST /api/chat/stream`，`{}` | 400、明确 validation 错误并终止，不创建正常会话 |
| S1-03 | `POST /api/chat/stream`，非法 JSON | 400 或约定的 sanitized error + terminal 事件后结束；无内部堆栈或秘密 |

本场景不发送正常 AI Prompt，不验证模型回复、工具调用或 Provider。

## 不由当前 HTTP Runner 自动覆盖的轨道

以下内容仍属于正式方案的必测范围，但必须用人工验收、真实 Executor 或批准的专用协议工具完成：

- 从另一台内网 Windows 电脑访问、完整下载安装包、签名/PE 识别、首次安装和失败回滚；
- Revit 2019 首次启动、Floating“设置 → 关于”、Commands 面板和插件/Command 汇总一致性；
- 错误输入提示、断线/重连、刷新后的结果持久化、正常退出和再次启动；
- 两台独立设备身份隔离；
- `/ws/executor/` 与 `/ws/client/` 的升级、认证、关闭码、上下线事件和重复身份策略；
- 只读 Command 的独立业务 Oracle；
- 服务重建后的结果保持。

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
