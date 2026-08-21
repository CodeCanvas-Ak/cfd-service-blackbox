# CFDServiceBlackbox Foundation v0.1

本文档把 [`ORIGINAL_REQUIREMENTS_V0.1.md`](./reference/ORIGINAL_REQUIREMENTS_V0.1.md) 转成当前独立项目目录内可执行的第一版契约。原始清单和附带开发计划是需求参考，不会覆盖项目安全规则；它们不能授权现场联网、Prompt、Command、安装、配置写入或任意桌面操作。

## 隔离边界

- 同级 `cfd-proof-runner` 是独立 UIA 项目；本项目没有对它的源码、解决方案或运行时依赖，也不使用其 `43119` 端口。
- CFDServiceBlackbox 独立监听 http://127.0.0.1:43120。
- 黑盒目标只允许 http://10.30.1.106:8000；协议、主机、端口、查询串和片段都必须匹配固定 allowlist。
- 黑盒默认关闭目标访问。/api/status、/api/scenarios、启动和查询运行都不会因为配置存在而访问目标。
- 外部请求只有 scenario_id；没有任意 URL、endpoint、请求体或 Header 代理。
- Foundation 只执行 P0-01～P0-08。`service.blackbox.executor-readonly.v1` 执行正式 Executor/Registry 前置只读 P0-09～P0-10；独立只读场景 `service.blackbox.readonly.v1` 执行 P1-01～P1-05。AI、Skill/Plugin 安装删除、会话删除、Provider 配置仍不属于这些固定场景。
- `service.blackbox.command-e2e.v1` 先执行固定 P0-09/P0-10，再尝试固定只读 Command P0-11；本轮授权允许继续观察 P0-11，前置结果与执行结果分别记录，不能把 P0-11 单步成功外推为前置通过。
- 请求串行发送，自动重试次数为 0；跳转、Cookie、代理和完整响应输出均被禁用或不持久化。

## 配置

复制 blackbox.config.example.json 为本机未跟踪的 blackbox.config.local.json，仅在获得现场授权后填写专用 test_device_id 并把 blackbox_enabled 改为 true。修改后必须重启黑盒进程。代码默认把目标地址留空；缺少显式 target_service_base_url 时不会继承批准地址。

配置门禁：

1. blackbox_enabled=true；
2. target_service_base_url 精确为 http://10.30.1.106:8000；
3. test_device_id 非空，长度不超过 128，且不含控制字符。

缺一项时 Foundation 场景返回 BLOCKED，8 个用例步骤都标记为阻断，且目标请求数为零。Executor/Registry 与 P1 场景还要求 `allow_executor_observation=true` 和 `allow_command_tests=true`；任一缺失则对应步骤全部 BLOCKED 且目标请求数为零。设备身份不会出现在 API、result.json、events.jsonl、异常摘要或测试报告中。`request_timeout_seconds` 和 `agent_state_timeout_seconds` 分别控制普通请求与 Agent 状态请求，都会被限制在 1～300 秒；`runtime_root` 只能解析到仓库内容根目录以内，越界配置回退到默认目录。

## 本机 API

黑盒 API 与当前 Runner 保持同样的最小生命周期：

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | / | 本机只读验证首页，不创建运行或访问目标服务 |
| GET | /api/status | 只读服务、监听端口和配置门禁状态 |
| GET | /api/scenarios | 场景目录及 blocked_reason |
| POST | /api/runs | 请求体仅允许 { "scenario_id": "service.blackbox.foundation.v1" } |
| GET | /api/runs/{run_id} | 读取运行和步骤摘要 |
| GET | /api/runs | 读取已提交运行历史 |
| POST | /api/runs/{run_id}/cancel | 请求取消一个运行 |

202 Accepted 只代表运行已排队；只有终态、final_commit_id、final.commit、结果文件和事件文件的 SHA 绑定完整时，才可复盘该运行。

## Foundation 用例

每个用例对应一个 steps 条目。证据只保留脱敏方法/路径、HTTP 状态、Content-Type、响应大小、耗时、关键断言是否满足和固定错误码，不保存 HTML、JSON、安装包摘要、Key、Token、Prompt 或回复正文。

| 用例 | 请求 | 主要断言 |
|---|---|---|
| P0-01 | GET / | 200、HTML、非空、错误页启发式未命中 |
| P0-02 | GET /floating.html?device_id=<TEST_DEVICE_ID> | 200、HTML、非空 |
| P0-03 | HEAD /static/updates/CopilotForDesign-Setup.exe | 200、Windows 可执行文件 Content-Type、大小大于 0 |
| P0-04 | GET /api/update/check?software=revit&current_version=1.0.12&channel=stable | 200、期望 Stable 版本、update_available=true、包地址/大小非空、完整性元数据存在 |
| P0-05 | POST /api/agent/state，{} | 200、status=running、active_agents 非负整数 |
| P0-06 | POST /api/agent/action，system/ping | 200、ok=true、endpoint 正确、result.status=ok |
| P0-07 | POST /api/agent/action，未知 action | 404、ok=false 或缺失、错误摘要指出 unknown endpoint |
| P0-08 | 不带 X-Device-MAC 的 GET /api/user/settings | 400、错误为缺失设备身份、敏感配置字段为空 |

API JSON 请求带 Content-Type: application/json 和 X-CFD-Client: floating-ui；除 P0-08 外，需要设备身份的请求才带 X-Device-MAC。页面和静态 HEAD 请求不携带设备身份。

P0-08 是故意不带设备身份的安全负例，调用者不需要提供 `X-Device-MAC`、Key、Token 或 Provider Key。当前离线验证器只把明确的 `*_key`、`*_token`、`*_secret`、`*_password`、`*_credential` 及固定敏感字段名视为敏感字段，并递归检查 JSON 对象/数组；普通的 `provider` 元数据以及已登记的布尔状态字段 `has_deepseek_key`、`has_jez_key`、`needs_key` 不按秘密值处理。其他未登记的 `*_key` 字段仍保持严格失败。若现场响应确实返回非空敏感值，应修复目标服务，而不是填入本机配置。

其中“收到 HTTP 400 和缺身份错误”是预期现象，但 P0-08 的最终状态仍应为 `PASSED`；只有三项断言全部满足才算验收通过。历史 run 显示 `FAILED` 是旧证据的真实结果，不是该用例应长期保持的正确终态。

P0-04 的完整性字段名在交接清单中尚未固定，当前实现只检查根对象中名称包含 integrity、hash、sha 或 checksum 的非空字段/对象，并在断言中记录存在性；不会猜测或输出具体摘要值。P0-01 的“错误页”是保守启发式，不替代服务方明确页面契约。

## P1 只读场景（首批）

| 用例 | 固定请求 | 主要断言 |
|---|---|---|
| P1-01 | POST `/api/agent/action`，`system/software` | 200、`ok=true`、软件标识和版本非空、`commands_version>0` |
| P1-02 | POST `/api/agent/action`，`command/list` | 200、`ok=true`、commands/results 数组存在、total 非负且至少一项 |
| P1-03 | POST `/api/agent/action`，`command/search`，固定 query=`context` | 200、`ok=true`、results/commands 数组存在、total 非负 |
| P1-04 | POST `/api/agent/action`，固定只读 Command schema 查询 | 200、`ok=true`、schema/result 为非空对象；不执行 Command |
| P1-05 | GET `/revit-command-template.zip` | 200、ZIP/二进制 Content-Type、大小大于 0；只读取元数据，不保存包正文 |

P1-01 若响应外层 `200/ok/endpoint` 均正确但三项 Executor 元数据全部缺失，结果码为 `EXECUTOR_METADATA_MISSING`；P1-02 若返回合法但空的 Command Registry，结果码为 `COMMAND_REGISTRY_EMPTY`。这两种结果仍是 FAILED，不会把目标端前置状态问题误判为 PASS。

P1 请求路径、endpoint、query 和 command id 均由代码目录固定，外部调用者只能提交登记的场景 ID。P1-03 不接受任意搜索词，P1-04 不接受任意 command id。P1-05 使用丢弃正文的受控读取，超过响应上限时记为 `INCONCLUSIVE`。原始清单中的 Skills/Plugins 列表和详情尚未登记，需先取得稳定名称、ID 和响应 schema。

## Executor/Registry 前置只读场景

| 用例 | 固定请求 | 主要断言 |
|---|---|---|
| P0-09 | GET `/api/status/<TEST_DEVICE_ID>` | 200、`ok=true`、软件包含 Revit、至少一个 Executor 在线、软件/Executor 版本非空、`commands_version>0` |
| P0-10 | POST `/api/capabilities/list`，`{}` | 200、`ok=true`、`total>0`、commands 数组非空、至少一个 Command 在线；不保存完整 descriptor |

该场景只读取正式在线状态和 Registry 摘要，不执行 Command。P0-11 必须在 P0-09/P0-10 通过且固定只读 Command 被确认 online、registered、non-destructive 后另行登记；不能因为 P1-03 搜索有结果而跳过正式 Registry 前置。

## P0-11 只读 Command 端到端

`service.blackbox.command-e2e.v1` 的 P0-11 固定 POST `/api/commands/execute`，请求体只包含登记的 `revit.Copilot.Context.GetCurrentDocumentInfoCommand` 和空 `args`。验证器只保留 HTTP/状态、非空 request_id、`wait=true`、`result.status=completed` 以及文档/Revit 版本/活动视图字段是否存在；不记录完整结果正文。外部等待上限为 90 秒，不自动重试，不替换 Command。

## 状态映射

- PASSED：当前用例全部文档断言满足；
- FAILED：目标明确响应，但状态码、类型或字段不符合契约；
- BLOCKED：配置/授权门禁不满足，且未发送请求；
- INCONCLUSIVE：超时、连接中断、响应过大或没有明确终态；
- ERROR：黑盒执行器自身异常；
- CANCELLED：调用者明确取消。

HTTP 200、页面可见、online、status=completed 或单个 done 事件都不能单独形成业务 PASS。

## 证据目录

默认物理目录为 runtime/blackbox-runs/runs/<run_id>/，默认被 Git 忽略。最终提交完成后，result.json、events.jsonl 和 final.commit 视为不可变；任何后续写入都会失败并保持原始 SHA。公开文件只有：

- result.json；
- events.jsonl；
- final.commit。

最终提交先写结果，再追加 run.completed，最后写入包含两份 SHA-256 的 marker。缺少 marker、ID 不匹配或文件被篡改时，读取 fail-closed 为 ERROR / FINAL_EVIDENCE_NOT_COMMITTED，历史列表会隔离该运行。

## 离线验证与现场验收

离线测试使用假的 HttpMessageHandler/Transport，不触碰内网目标，覆盖请求路径和 Header、P0 正常/负面响应、错误 JSON、错误 Content-Type、超时/连接失败映射、无自动重试、脱敏和最终证据完整性。

现场前必须通过 [`TESTING.md`](./TESTING.md) 定义的标准质量门：

```powershell
dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

现场步骤：

1. 启动 .\Start-CFDServiceBlackbox.ps1；
2. 读取 /api/status 与 /api/scenarios，确认默认或当前门禁状态；
3. 仅在授权、专用设备身份和固定目标地址已配置后重启；
4. 发起唯一的 service.blackbox.foundation.v1 运行；
5. 按唯一 run_id 审阅每个 P0 步骤、result.json、events.jsonl 和 final.commit；
6. 发现未知结果、目标地址不符或证据归属不明时停止，不重试。

现场运行属于易变状态，只记录在 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)；任何本地模拟 PASS、历史结果或单步成功都不能替代当前第三方服务业务结论。

本版契约不规定外部测试组件、远程报告器或代理工具。若未来引入依赖，必须按 `AGENTS.md` 的安全边界、许可证和数据外发要求单独评审，并同步源码、测试和本契约。
