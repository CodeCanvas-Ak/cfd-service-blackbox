# Copilot 本机服务第三方黑盒测试基础清单 v0.1

> **历史资料：** 本文件描述旧 `10.30.1.106:8000`、Stable Executor 1.x 基线，已由 [`revit-executor-test-plan.md`](./revit-executor-test-plan.md) 取代。不得据此判断当前正式服务器接口、执行授权或切流状态。

> 用途：验证第三方测试平台能否把当前 Windows 本机服务当作真实产品入口，通过公司内网完成页面、更新、设备状态、Command Registry、AI SSE 和会话查询等基础链路。
>
> 范围：当前本机服务黑盒测试；不访问正式服务器，不使用 localhost、数据库、Docker API、服务端源码或服务端日志作为测试结论。
>
> 当前阶段：技术基线。未获得单独测试授权前，只执行无业务副作用的接口；不得执行 Command、发送 AI prompt、写入 Provider Key、删除会话、安装/删除 Skill 或 Plugin。

## 背景与黑盒视角

### 产品背景

Copilot for Design 是运行在设计软件旁侧的 AI 协作工具。当前测试对象以 Revit 为首个设计软件，通过以下几类能力组成用户链路：

- **Executor**：安装在 Revit 中，负责上报软件在线状态和可用 Command，并接收经过服务端路由的执行请求；
- **Floating Web UI**：用户在 Revit 中打开的操作界面，提供对话、Command、Skill、发现和设置等入口；
- **同源服务入口**：提供页面、安装包、HTTP API 和 Revit 连接通道；
- **Agent 能力**：通过流式对话接口返回文本，并可在获得授权时调用当前设备的 Command；
- **Command Registry**：面向当前设备提供 Command 的可用状态、schema 和描述信息。

第三方只验证公开入口的输入、输出和用户可观察行为，不需要了解或接触服务端存储、进程编排、部署脚本及内部运行日志。

### 逻辑架构

```text
第三方浏览器 / 测试平台
        |
        | HTTP / SSE
        v
本机同源服务  http://10.30.1.106:8000
        |-- 产品页、Floating 页面和安装包
        |-- 设备状态、设置、会话和更新 API
        |-- Agent 对话 API
        `-- Command Registry 与 Command 执行入口

测试 Revit + Stable Executor
        |
        | WebSocket（由 Executor 自行建立）
        v
本机同源服务 /ws/revit/
```

浏览器或测试平台不直接连接 Revit。Executor 与 API 请求必须使用同一个专用测试设备身份，服务才能把在线状态、Command 列表和执行请求关联到正确的测试设备。

### 主要黑盒链路

1. **获取链路**：产品页 → 下载 Stable Executor → 安装到测试 Revit；
2. **连接链路**：Revit 启动 Executor → 建立连接 → API 显示软件在线和 Command 版本；
3. **Command 链路**：查询 Registry → 校验只读 Command → 提交执行 → 等待结果；
4. **AI 链路**：配置第三方自己的 Provider → 发送消息 → 接收 SSE 事件 → 查询会话；
5. **扩展能力链路**：只读查询 Skill 和 Plugin；安装、删除、审核不属于首轮测试。

本机入口当前使用内网 HTTP，不提供公网或 TLS 边界。测试数据必须使用无敏感信息的专用身份、测试项目和测试 prompt。

## 1. 当前可观测服务

| 编号 | 服务 | 内网入口或协议 | 当前用途 | 第三方直接测试 |
|---|---|---|---|---|
| SVC-01 | 产品页与静态下载 | `http://10.30.1.106:8000/` | 落地页、Executor 安装包、版本化更新包 | 是 |
| SVC-02 | Floating Web UI | 同源 `/floating.html` | 对话、技能、命令、发现、设置 | 是 |
| SVC-03 | 同源 HTTP API | 同源 `/api/...` | 状态、设置、Command、Chat、会话、Skill、Plugin | 是 |
| SVC-04 | Agent 服务 | 仅通过 `/api/agent/*` 和 `/api/chat/*` 暴露 | Agent 状态、统一 action、AI 流式对话 | 是，仅公开 API |
| SVC-05 | Revit Connector Gateway | WebSocket `/ws/revit/` | Stable Executor 1.x 与本机服务连接 | 否；由真实 Executor 建连 |
| SVC-06 | Command Registry | `/api/capabilities/*`、`/api/commands/*` | Command 列表、注册状态、schema、执行 | 只读查询是；写入和执行需授权 |
| SVC-07 | Skill / Plugin 服务 | `/api/skills/*`、`/api/plugins/*` | 查询、安装、删除、审核和发布 | 首轮仅查询 |

第三方必须使用内网地址 `10.30.1.106:8000`，不能把 `127.0.0.1`、`localhost` 或正式服务器地址作为通过证据。

### 当前明确不存在的接口

当前本机服务没有以下正式服务器健康检查接口：

- `GET /health/live`；
- `GET /health/ready`。

两者在当前本机服务上返回 HTTP 404。第三方不得把它们作为本机服务 P0 前置条件；本机可达性使用产品页和 `/api/agent/state` 验证。

## 2. 固定测试变量

| 变量 | 说明 |
|---|---|
| `LOCAL_BASE_URL` | 固定为 `http://10.30.1.106:8000`。 |
| `TEST_DEVICE_ID` | 第三方专用测试设备身份；不得使用真实用户设备 ID，具体值不写入报告。 |
| `TEST_CONVERSATION_ID` | 每次测试唯一，例如 `local-bbt-<run-id>`。 |
| `READ_ONLY_COMMAND_ID` | 首选 `revit.Copilot.Context.GetCurrentDocumentInfoCommand`；执行前必须从 Registry 确认实际存在、online、registered、non-destructive。 |
| `EXECUTOR_INSTALLER` | `/static/updates/CopilotForDesign-Setup.exe`。 |
| `EXPECTED_STABLE_VERSION` | 当前本机 Stable 更新通道为 `1.0.13`。 |

API 请求统一携带：

```http
Content-Type: application/json
X-Device-MAC: <TEST_DEVICE_ID>
X-CFD-Client: floating-ui
```

当前产品主要使用 `X-Device-MAC` 关联用户和设备。除缺失身份的安全失败用例外，第三方所有 API 请求都必须携带该 Header；`/api/user/settings` 缺少该 Header 时应明确返回 HTTP 400。

## 3. 完整链路前置条件

执行 Command 或 AI 链路前必须满足：

1. 测试端与 `10.30.1.106` 位于同一可达内网；
2. 使用第三方专用 `TEST_DEVICE_ID`，不复用开发者或真实用户身份；
3. 测试机安装当前 Stable Executor，并由 Revit 正常连接本机 `/ws/revit/`；
4. Revit 打开空白项目或项目副本，不使用正式项目原件；
5. 只读 Command 已在 `/api/capabilities/list` 中确认存在且在线；
6. destructive Command 不纳入本轮测试；
7. AI 测试使用第三方自己的受支持 Provider Key，我方不提供、不记录、不回显；
8. 每个写操作必须获得对应的测试授权，不通过脚本自动重试。

前置条件未满足时，只执行第 6 节中的 P0-01 至 P0-08，不执行 Command 和 AI 测试。

## 4. 当前公开 HTTP 接口

### 4.1 页面、下载与更新

| 编号 | 方法 | 路径 | 用途 | 业务写入 |
|---|---|---|---|---|
| API-01 | GET | `/` | 当前本机产品落地页 | 否 |
| API-02 | GET | `/floating.html?device_id=<TEST_DEVICE_ID>` | Floating 真实页面 | 浏览器 localStorage |
| API-03 | GET/HEAD | `/static/updates/CopilotForDesign-Setup.exe` | Stable Executor 安装包 | 否 |
| API-04 | GET | `/api/update/check?software=revit&current_version=<version>&channel=stable` | 更新检查、版本、包地址及完整性元数据 | 否 |
| API-05 | GET | `/revit-command-template.zip` | Revit Command 开发模板 | 否 |

更新接口当前仅识别 `stable` 和 `test`；未知 channel 会回退到 `stable`。黑盒报告应记录这一现状，不把未知 channel 当作独立发布通道。

### 4.2 Agent 与设备状态

| 编号 | 方法 | 路径 | 用途 | 业务写入 |
|---|---|---|---|---|
| API-06 | POST | `/api/agent/state` | Agent 池运行状态 | 否 |
| API-07 | POST | `/api/agent/action` | 统一 action 入口；P0 仅测试 `system/ping`、`system/software` | 视 endpoint 而定 |
| API-08 | GET | `/api/status/<TEST_DEVICE_ID>` | Executor 在线软件、版本和 commands version | 否 |
| API-09 | GET/POST | `/api/user/settings` | 查询 Provider 状态或保存第三方自己的配置 | POST 是 |

### 4.3 Command Registry

| 编号 | 方法 | 路径 | 用途 | 业务写入 |
|---|---|---|---|---|
| API-10 | POST | `/api/capabilities/list` | 获取当前设备 Command 列表和 schema | 首次身份可能创建用户记录 |
| API-11 | POST | `/api/commands/execute` | 从 Floating 链路执行 Command | 是 |
| API-12 | POST | `/api/agent/action`，endpoint=`command/list` | Agent Bridge 查询 Command | 否 |
| API-13 | POST | `/api/agent/action`，endpoint=`command/search` | 搜索 Command | 否 |
| API-14 | POST | `/api/agent/action`，endpoint=`command/schema` | 查询单个 Command schema | 否 |
| API-15 | POST | `/api/agent/action`，endpoint=`command/check` | 执行前检查 | 否 |
| API-16 | POST | `/api/agent/action`，endpoint=`command/run` | Agent Bridge 执行 Command | 是 |
| API-17 | POST | `/api/agent/action`，endpoint=`command/result` | 查询 Command 结果 | 否 |

以下 Registry 管理接口会修改状态，不纳入首轮 P0：

- `/api/capabilities/report`；
- `/api/capabilities/sync-local-mcp`；
- `/api/capabilities/generate-metadata`；
- `/api/capabilities/confirm-registration`；
- `/api/capabilities/remove`。

### 4.4 AI SSE 与会话

| 编号 | 方法 | 路径 | 用途 | 业务写入 |
|---|---|---|---|---|
| API-18 | POST/SSE | `/api/chat/stream` | AI 流式对话 | 是 |
| API-19 | POST | `/api/chat/stop` | 停止当前设备的 Agent 操作 | 是 |
| API-20 | GET | `/api/conversations` | 查询当前测试身份会话列表 | 首次身份可能创建用户记录 |
| API-21 | GET | `/api/conversations/<conversation_id>/messages` | 查询指定会话消息 | 否 |
| API-22 | DELETE | `/api/conversations/<conversation_id>` | 删除测试身份自己的会话 | 是；首轮禁用 |

SSE 当前可能出现的事件类型包括：

- `thinking`；
- `text`；
- `tool_start`；
- `tool_end`；
- `retrying`；
- `retry_success`；
- `retry_failed`；
- `error`；
- `done`。

### 4.5 Skill 与 Plugin

首轮只读范围：

| 编号 | 方法 | 路径 | 用途 |
|---|---|---|---|
| API-23 | GET | `/api/skills/` | 列出 shared/private Skills |
| API-24 | GET | `/api/skills/<skill_name>/detail` | 查询 Skill 详情 |
| API-25 | GET | `/api/plugins/` | 公共 Plugin 列表 |
| API-26 | GET | `/api/plugins/<plugin_id>` | 公共 Plugin 详情 |
| API-27 | GET | `/api/plugins/operations/<operation_id>` | Plugin 操作状态查询 |

Skill 安装、删除、上传、批准、拒绝以及 Plugin 安装、更新、投稿、取消操作均会产生业务状态，不纳入基础 P0。

## 5. WebSocket 边界

当前本机 Stable Executor 使用：

```text
ws://10.30.1.106:8000/ws/revit/
```

该接口是 Executor 内部连接通道，不是第三方业务 API。第三方不应伪造 Executor 消息、注册 Command 或提交 Command result。黑盒测试只通过以下外部现象验证连接：

- `/api/status/<TEST_DEVICE_ID>` 显示 Revit 在线；
- `executors` 返回软件版本和 Executor 版本；
- `commands_version > 0`；
- `/api/capabilities/list` 返回当前设备 Command。

当前本机服务没有 `/ws/executor/` Production Next Authority 通道；该路径属于新架构，不属于本清单。

## 6. 基础 P0 用例

### P0-01 产品页可达

- 请求：`GET <LOCAL_BASE_URL>/`
- 预期：HTTP 200；`Content-Type` 为 HTML；页面不是错误页。
- 建议超时：5 秒。

### P0-02 Floating 页面可达

- 请求：`GET <LOCAL_BASE_URL>/floating.html?device_id=<TEST_DEVICE_ID>`
- 预期：HTTP 200；返回 Floating HTML；不是空响应。
- 说明：页面可能把设备 ID 写入浏览器 localStorage，并从地址栏移除查询参数。

### P0-03 Executor 安装包可下载

- 请求：`HEAD` 或受控 `GET <LOCAL_BASE_URL>/static/updates/CopilotForDesign-Setup.exe`
- 预期：HTTP 200；响应类型为 Windows 可执行文件；文件大小大于 0。
- 报告中不要输出安装包完整摘要值。

### P0-04 Stable 更新元数据

- 请求：

```http
GET /api/update/check?software=revit&current_version=1.0.12&channel=stable
```

- 预期：HTTP 200；`latest_version = "1.0.13"`；`update_available = true`；`package_url`、`package_size`和完整性元数据非空。
- 不输出完整摘要或完整 release notes。

### P0-05 Agent 状态

- 请求：

```http
POST /api/agent/state
{}
```

- 预期：HTTP 200；`status = "running"`；`active_agents`为非负整数。
- 建议超时：3 秒。

### P0-06 system/ping

- 请求：

```json
{
  "endpoint": "system/ping",
  "params": {}
}
```

- 预期：HTTP 200；`ok = true`；`endpoint = "system/ping"`；`result.status = "ok"`。

### P0-07 未知 action 安全失败

- 请求：

```json
{
  "endpoint": "blackbox/unknown",
  "params": {}
}
```

- 预期：HTTP 404；`ok = false`；错误指出 unknown endpoint；不能产生业务状态。

### P0-08 Settings 缺少设备身份

- 请求：不带 `X-Device-MAC` 执行 `GET /api/user/settings`。
- 预期：HTTP 400；`error = "missing X-Device-MAC"`；所有 Key 字段为空；不能读取任何其他身份的设置。

### P0-09 Executor 在线状态

- 前置：专用测试 Revit / Stable Executor 已启动并连接本机服务。
- 请求：`GET /api/status/<TEST_DEVICE_ID>`。
- 预期：
  - HTTP 200，`ok = true`；
  - `software`包含 Revit；
  - `executors`至少一项且`online = true`；
  - `software_version`和`executor_version`非空；
  - `commands_version > 0`。

### P0-10 Command Registry

- 请求：

```http
POST /api/capabilities/list
{}
```

- 预期：
  - HTTP 200，`ok = true`；
  - `total > 0`；
  - `commands`为数组；
  - 至少一个 Command 为 online；
  - 不要求保存或输出完整 descriptor。

### P0-11 只读 Command 端到端执行

- 授权要求：仅在第三方本轮已获 Command 测试授权时执行。
- 前置：P0-09、P0-10 通过；Registry 中确认 `READ_ONLY_COMMAND_ID` 为 online、registered、non-destructive；Revit 打开空白项目或项目副本。
- 请求：

```json
{
  "command_id": "revit.Copilot.Context.GetCurrentDocumentInfoCommand",
  "args": {}
}
```

- 预期：
  - HTTP 200，`ok = true`；
  - `request_id`非空，`wait = true`；
  - `result.status = "completed"`；
  - 返回可识别的文档、Revit 版本和活动视图信息；
  - 不修改、保存或关闭项目。
- 外部等待上限：90 秒；首轮不自动重试。
- 如果 Registry 中不存在该 Command，本项记为 blocked，不替换成其他可写 Command。

### P0-12 AI SSE 基础链路

- 授权要求：仅在第三方本轮已获 AI 测试授权时执行。
- 前置：第三方已为 `TEST_DEVICE_ID` 配置自己的 Provider Key；使用固定、无工具、无敏感信息 prompt。
- 请求：

```json
{
  "message": "<固定无工具测试 prompt>",
  "conversation_id": "<TEST_CONVERSATION_ID>"
}
```

- 预期：
  - HTTP 200；`Content-Type`为`text/event-stream`；
  - 至少收到一个 `text` 事件；
  - 最终收到 `done`；
  - 连接不能在没有 terminal 事件时静默结束。
- 建议上限：30 秒内收到首个业务事件，120 秒内收到 terminal 事件。
- 首轮不并发、不自动重试、不调用工具。

### P0-13 会话查询

- 前置：P0-12 成功。
- `GET /api/conversations`：预期 HTTP 200，列表中存在测试会话。
- `GET /api/conversations/<TEST_CONVERSATION_ID>/messages`：预期 HTTP 200，至少包含本次 user 和 assistant 消息。
- 报告不保存完整 prompt 或 response 正文。

### P0-14 Floating 黑盒验证

- 工具：真实浏览器或 Playwright。
- 入口：`/floating.html?device_id=<TEST_DEVICE_ID>`。
- 预期：
  - 页面无白屏；
  - 对话、技能、命令、发现和设置入口可见；
  - 专用 Executor 在线时能够显示 Revit 和 Command；
  - 只读 Command 成功后结果可读；
  - 页面不会因一次接口失败永久卡住。

## 7. P1 只读接口

在 P0 稳定后可追加：

- `POST /api/agent/action`，endpoint=`system/software`；
- `POST /api/agent/action`，endpoint=`command/list`；
- `POST /api/agent/action`，endpoint=`command/search`；
- `POST /api/agent/action`，endpoint=`command/schema`；
- `GET /api/skills/`；
- `GET /api/skills/<skill_name>/detail`；
- `GET /api/plugins/`；
- `GET /api/plugins/<plugin_id>`；
- `GET /revit-command-template.zip`。

P1 仍不包含安装、删除、注册、审核、投稿和取消操作。

## 8. 首轮禁止范围

第三方首轮不得调用：

- destructive Command；
- `/api/capabilities/report`、`confirm-registration`、`remove`；
- Skill 安装、删除、上传、批准或拒绝接口；
- Plugin 安装、更新、提交、审核或取消接口；
- `DELETE /api/conversations/<conversation_id>`；
- `/ws/revit/`协议伪造；
- 管理后台、数据库、Docker API、服务端日志；
- 正式服务器及其内部地址；
- localhost、容器地址或其他临时端口。

## 9. 建议执行顺序

```text
P0-01 → P0-02 → P0-03 → P0-04
→ P0-05 → P0-06 → P0-07 → P0-08
→ 人工确认专用 Stable Executor 已连接本机服务
→ P0-09 → P0-10
→ 单独授权只读 Command 后执行 P0-11
→ 单独授权 AI 与测试 Key 后执行 P0-12 → P0-13
→ P0-14
```

任一前置步骤失败即停止依赖它的后续用例，不通过高频重试掩盖问题。

## 10. 第三方报告最小格式

每条用例仅返回：

- 用例编号；
- UTC 时间；
- pass / fail / blocked；
- HTTP 状态或 SSE terminal 类型；
- 总耗时与首事件耗时；
- 脱敏错误摘要；
- 测试运行 ID。

禁止报告：

- 完整 prompt / response；
- 完整 Command descriptor 或结果正文；
- `TEST_DEVICE_ID`实际值；
- Provider Key、Token、Credential；
- 安装包完整摘要；
- 项目路径、项目文件或服务端内部信息。

## 11. 当前结论

当前本机服务已经具备供第三方进行黑盒基础验证的同源入口：页面、静态下载、更新检查、Agent 状态、设备状态、Command Registry、AI SSE、会话、Skill 和 Plugin 查询均通过 `http://10.30.1.106:8000` 暴露。

第三方不需要新增测试业务接口。完整 P0 试跑仍需准备：

1. 专用 `TEST_DEVICE_ID`；
2. 连接本机 `/ws/revit/` 的 Stable Executor 和测试 Revit 项目；
3. Command 测试的单独授权；
4. AI 测试的单独授权和第三方自己的 Provider Key。
