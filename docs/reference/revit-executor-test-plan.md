# Revit Executor 2.0.6 正式服务器系统测试与切流前验收方案

> 文档性质：正式服务器建设与测试阶段的综合验收文档。测试完成后归档；后续版本应复制并更新版本契约，不能直接沿用旧结论。
>
> 源码基线：提交 `20b44ad7d7137f224e98cd9cc43728c060208efe`（位于 2.0.6 release lineage；本轮没有单独的远端 fix 分支）。
>
> 发布产物基线：`origin/release/formal-auto-update-2.0.6`，提交 `dfa99de9395b866fb80c9384aa7dbde380433830`。
>
> 测试对象：正式服务器（Ubuntu）、XZA 内网入口、Revit Executor 2.0.6、正式内网流量的代理绕过策略、2.0.6 安装/更新产物以及 Floating/Agent 对外接口。
>
> 安全边界：未获得对应授权前，不执行 Command、不发送 AI Prompt、不写入 Provider Key、不测试破坏性操作、不修改正式服务器、Windows 代理配置或测试设备身份。

## 1. 测试目标与总验收标准

测试目标不是证明“容器健康”或“某个接口返回 200”，而是确认一个不了解内部实现的新用户能够通过最终入口完成真实链路：

1. 找到正式下载入口；
2. 下载并完成 2.0.6 首次安装；
3. 启动 Revit 2019 并连接正式服务器；
4. 在 Windows 存在用户、PAC 或系统 Internet 代理时，正式产品流量仍直接访问 XZA 内网入口；
5. 看到正确的 Executor、插件和 Command 状态；
6. 完成一次单独批准的只读 Command；
7. 看懂结构化结果和失败提示；
8. 经历断线并恢复；
9. 正常退出并再次启动；
10. 明确旧 2.0.4/2.0.5 客户端在受代理影响设备上的 bootstrap 边界；
11. 在后续批准的更高语义版本发布时，从 2.0.6 验证完整自动更新链路。

通过结论必须同时具备：

- 第三方或非开发人员的完整黑盒实操证据；
- 固定入口、HTTP、SSE 和 WebSocket 的外部行为证据；
- Windows 2.0.6 安装和正式流量代理绕过证据；
- 服务端部署与发布契约证据；
- 自动更新能力已通过后续更高语义版本验证，或该未验证边界已被明确记为阻塞/获得单独风险授权；
- 没有未关闭的 P0/P1；
- 正式切流的直接授权。

## 2. 最小背景与逻辑架构

Copilot for Design 是运行在设计软件旁侧的 AI 协作系统。Revit 是当前第一个 Executor：

- **Revit Executor** 在用户电脑中加载插件、上报 Command Registry、接收请求并回传结果；
- **Floating Web UI** 提供对话、Command、Skill、发现和设置入口；
- **正式服务器入口** 提供页面、下载、HTTP API、SSE 和 WebSocket；
- **Agent Runtime** 处理用户对话，并在获得授权时调用当前设备的 Command；
- **Command Runtime** 对请求进行排队、执行协调和终态处理；
- **Result Store** 保存成功 Command 的结果对象，供服务端保证终态一致性。

黑盒测试只验证公开入口、客户端行为和用户可观察结果，不要求第三方访问数据库、Redis、容器、Credential Registry、Docker API 或服务端日志。

### 2.1 外部逻辑拓扑

```text
测试人员的 Windows 电脑
  ├─ 浏览器 / Floating WebView
  │      HTTP / SSE
  └─ Revit 2019 + Executor 2.0.x
         WebSocket /ws/executor/
             |
             v
XZA 入口主机
  仅承担公司内网入口和 NAT 转发
             |
             v
正式服务器（Ubuntu）
  ├─ 页面、下载、health、HTTP API
  ├─ WebSocket Gateway
  ├─ Agent Runtime
  └─ Command Runtime
```

### 2.2 三条核心数据流

```text
下载：浏览器 → 正式入口 → 固定版本 Setup

Command：Floating/API → Command Runtime → Executor → Revit
                      ← 结构化终态与结果

AI：Floating → SSE → Agent Runtime →（必要时）Command Runtime
             ← text/tool/terminal 事件
```

Executor 和 Floating 必须使用同一台测试设备的身份。测试人员不得复制其他设备的 User 目录、Credential、Token 或 Device ID。

## 3. 当前正式拓扑与入口

```text
XZA 入口主机
  物理机地址：10.30.1.57
  对内提供默认 HTTP 80 入口
      |
      v
正式服务器（Ubuntu）
  实际处理地址：192.168.198.10:80
```

浏览器、下载审计和本文 curl 示例统一使用：

```text
http://XZA000766616.lhwork.net/
```

2.0.6 发布 payload 内固定的产品地址为：

```text
HTTP / WebView2：http://XZA000766616
Executor WebSocket：ws://XZA000766616/ws/executor/
```

短主机名和 FQDN 必须都解析到同一个 XZA 入口并走默认 HTTP 80。不得为了通过测试手工改写已安装 `config.json` 或 `executor-production.json`，也不得给产品地址追加 `:18000`。`18000` 是历史部署/本机验收端口，不是当前正式用户入口。

### 3.1 当前固定发布路径

正式 Setup：

```text
/downloads/revit/2.0.6/CopilotForDesign-Setup.exe
```

正式自动更新包：

```text
/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip
```

兼容下载页和固定兼容 Setup 路径仍存在：

```text
/downloads/revit/production-next/
/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe
```

兼容页不在落地页或导航中导流；正式用户的主入口是落地页上的 canonical Setup 路径。两个 Setup URL 必须返回同一批准产物，仅下载文件名不同。`production-next` 只保留为兼容 URL/历史技术名，不代表另一台服务器。

### 3.2 当前版本契约

| 项目 | 当前契约 |
|---|---|
| Executor | 2.0.6 |
| 2.0.6 修复焦点 | 正式内网流量不继承用户、PAC 或系统 Internet 代理 |
| bootstrap 边界 | 受代理影响的旧 2.0.4/2.0.5 必须先运行 2.0.6 Setup |
| 完整自动更新验收起点 | 已正确安装的 2.0.6；目标必须是后续批准的更高语义版本 |
| 更新通道 | `production` |
| 正式验收 Revit | Autodesk Revit 2019 |
| 内置基线 | 9 个 Addin / 66 个 Command |
| Executor 根目录 | `%LOCALAPPDATA%\CopilotForDesign\Revit` |
| Updater 根目录 | `%LOCALAPPDATA%\CopilotForDesign\Updater` |
| Revit manifest | `%APPDATA%\Autodesk\Revit\Addins\2019\CopilotForDesign.addin` |
| manifest 加载目标 | per-user Executor 根目录下的 `Main.dll` |

Setup EXE 与 Update ZIP 是两个不同契约，不能相互替代。

## 4. 源码扫描后必须处理的当前差异

### 4.1 Revit 支持范围文案不一致

当前正式 release metadata 和安装器只接受 **Revit 2019**，但落地页写有 **Revit 2019–2024**。

切流前必须二选一并形成证据：

1. 将外部文案收敛到 Revit 2019；或
2. 补齐 2020–2024 的安装、构建和真实 Revit 验收矩阵。

在差异未关闭前，本方案只把 Revit 2019 作为可通过范围；2020–2024 不能依据落地页文案判定支持。

### 4.2 安装包未签名

当前 release metadata 标记 Setup 未签名。SmartScreen 处理只能作为受控内网测试例外，不能被记录为正式签名通过。

测试人员只有在以下条件同时满足时才能继续：

- 从 canonical 正式路径直接下载；
- 文件名正确；
- 发布负责人确认本轮版本；
- 下载身份与发布 metadata 一致。

### 4.3 破坏性 Command 测试边界

正式 2.0.6 Executor 不使用 blanket destructive allowlist 作为统一运行时拦截。Registry 会报告 `is_destructive`，但测试平台不能据此假设所有破坏性调用都会被 Executor 自动阻止。

因此本方案规定：

- 测试工具只允许固定的 `READ_ONLY_COMMAND_ID`；
- 不向 `/api/commands/execute` 或 Agent 提交任何其他 Command；
- 不用 `CloseDocument`、删除、保存、修改参数等 Command 测试“是否会被挡住”；
- 若产品要求面向用户的破坏性操作 fail-closed，需先完成独立授权模型，再增加专项验收。

### 4.4 2.0.6 代理绕过修复与 bootstrap 边界

2.0.4 和 2.0.5 的两个更新发现请求会继承 Windows 用户/PAC/系统 Internet 代理。在已知验收设备上，代理对正式内网主机返回 502；同一正式服务器被直接请求时返回了正确 metadata。旧客户端会受控吞掉更新检查网络失败，因此不会出现 banner、pending request、Updater 或 partial installation。

2.0.6 将正式运行时统一为 direct-intranet 策略：

- Production WebView2 使用 `--no-proxy-server`；
- Executor enrollment 的 `HttpClient` 禁用代理；
- 正式和旧兼容 Revit WebSocket 均将 `Proxy` 设为空；
- Floating 更新发现和 shutdown 有界更新检查使用共享的 direct request factory；
- Updater metadata/ZIP 请求禁用代理；
- 旧兼容插件上传/下载客户端也禁用代理。

安装器和发布包不得修改用户的 Windows 代理设置或 bypass list。

已经安装的 2.0.4/2.0.5 无法在受影响设备上通过其旧更新检查自动取得该修复。正确 bootstrap 是从 canonical 路径运行一次 2.0.6 Setup。不得修改本机代理来掩盖问题，不得伪造 pending state，也不得在已有语义版本下替换字节。

因为 2.0.6 查询 2.0.6 时不会产生更新，完整“发现 → 下载 → apply”代理绕过链路只能用后续批准的更高语义版本验证；在此之前不能把自动更新代理修复记录为完整 E2E Pass。

## 5. 测试记录与问题等级

每项测试记录：

- 测试编号和 Run ID；
- 测试人员与设备；
- Windows 与 Revit 版本；
- 起始 Executor/Updater 版本；
- 测试入口；
- UTC 时间；
- 预期和实际结果；
- Pass / Fail / Blocked；
- HTTP 状态、SSE terminal 或 UI 终态；
- 脱敏截图、错误摘要或日志位置；
- 是否阻塞后续测试。

等级：

- **P0**：错误身份、错误执行、数据破坏、安装/更新破坏现有安装、错误 manifest 或安全边界失效；
- **P1**：无法下载安装、无法连接、核心 Command/AI 链路失败、自动更新失败、无法恢复或 Revit 无法正常退出；
- **P2**：非核心能力失败，但主线仍可继续；
- **P3**：文案、排版或轻微体验问题。

报告禁止包含完整 Prompt、完整 Command descriptor、完整结果正文、设备身份、Credential、Token、Provider Key、项目路径或完整摘要值。

## 6. 测试身份与通用请求约定

固定变量：

```powershell
$BASE = "http://XZA000766616.lhwork.net"
$PRODUCT_HOST = "XZA000766616"
$DEVICE = "<专用测试设备 ID，不写入报告>"
$READ_ONLY_COMMAND_ID = "revit.Copilot.Context.GetCurrentDocumentInfoCommand"
```

正式 API 请求统一携带：

```http
Content-Type: application/json
X-Device-MAC: <TEST_DEVICE_ID>
X-CFD-Client: floating-ui
```

执行完整链路前必须满足：

1. 使用独立测试设备和项目副本；
2. 测试身份不复用真实用户；
3. Executor 自行生成本地 Credential 并完成 enrollment；
4. 不手写、复制或输出 access token；
5. Registry 中确认只读 Command 为 registered、online、best tier、non-destructive；
6. AI 测试使用第三方自己的受支持 Provider Key；
7. Command 和 AI 分别获得单独授权。

未满足时，只执行无副作用的入口、health、下载、更新 metadata 和安全失败测试。

## 7. 对外服务和接口范围

### 7.1 页面、下载和 health

| 编号 | 方法 | 路径 | 用途 | 副作用 |
|---|---|---|---|---|
| API-01 | GET | `/` | 正式落地页 | 否 |
| API-02 | GET | `/floating.html?device_id=<DEVICE>` | Floating 页面 | 浏览器本地状态 |
| API-03 | GET | `/health/live` | 进程可达性 | 否 |
| API-04 | GET | `/health/ready` | PostgreSQL、Redis、Result Store 就绪性 | 临时 probe 自动删除 |
| API-05 | GET | `/downloads/revit/2.0.6/CopilotForDesign-Setup.exe` | 正式 Setup | 否 |
| API-06 | GET | `/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip` | 自动更新 ZIP | 否 |
| API-07 | GET | `/downloads/revit/production-next/` | 隐藏兼容下载页 | 否 |
| API-07A | GET | `/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe` | 固定兼容 Setup | 否 |

固定下载端点是 **GET-only**。HEAD、POST、PUT、PATCH、DELETE 和 OPTIONS 均应返回 405，并带 `Allow: GET`。

### 7.2 Agent、设备和设置

| 编号 | 方法 | 路径 | 用途 | 副作用 |
|---|---|---|---|---|
| API-08 | POST | `/api/agent/state` | Agent Runtime 状态 | 否 |
| API-09 | POST | `/api/agent/action` | Agent action 网关 | 视 endpoint |
| API-10 | GET | `/api/status/<DEVICE>` | Executor 在线和 Registry 版本 | 否 |
| API-11 | GET/POST | `/api/user/settings` | Provider 状态/配置 | POST 是 |
| API-12 | POST | `/api/executor/enroll` | Executor 首次 enrollment | 是；仅真实 Executor |

### 7.3 Command、SSE 和会话

| 编号 | 方法 | 路径 | 用途 | 副作用 |
|---|---|---|---|---|
| API-13 | POST | `/api/capabilities/list` | Command Registry | 首次身份可能建记录 |
| API-14 | POST | `/api/commands/execute` | Floating Command 执行 | 是 |
| API-15 | POST/SSE | `/api/chat/stream` | AI 流式对话 | 是 |
| API-16 | POST | `/api/chat/stop` | 停止当前 Agent 操作 | 是 |
| API-17 | GET | `/api/conversations` | 会话列表 | 否 |
| API-18 | GET | `/api/conversations/<id>/messages` | 会话消息 | 否 |
| API-19 | DELETE | `/api/conversations/<id>` | 删除会话 | 是；首轮禁用 |

### 7.4 WebSocket

| 路径 | 使用者 | 黑盒策略 |
|---|---|---|
| `/ws/executor/` | 正式 Executor | 主要通过真实 Revit 验证；不伪造 Credential |
| `/ws/client/` | Agent Client Gateway | 主要通过 Agent/Floating 链路验证 |
| `/ws/revit/` | 旧 Stable 兼容链路 | 不属于正式 2.0.6 主线；本版也显式禁用其系统代理 |

## 8. 第一阶段：正式服务器无副作用 P0

### P0-01 落地页与 Floating

```powershell
Resolve-DnsName $PRODUCT_HOST
Resolve-DnsName "XZA000766616.lhwork.net"
curl.exe --noproxy "*" -sS -o NUL -w "short=%{http_code} remote=%{remote_ip}`n" "http://$PRODUCT_HOST/"
curl.exe --noproxy "*" -sS -o NUL -w "landing=%{http_code} type=%{content_type}`n" "$BASE/"
curl.exe --noproxy "*" -sS -o NUL -w "floating=%{http_code} type=%{content_type}`n" "$BASE/floating.html"
```

预期：短主机名与 FQDN 指向批准的同一入口；页面请求均为 200 和 HTML；不是代理错误页。

### P0-02 Liveness 和 Readiness

```powershell
curl.exe --noproxy "*" -sS "$BASE/health/live"
curl.exe --noproxy "*" -sS "$BASE/health/ready"
```

预期：

- live：HTTP 200，`status=live`；
- ready：HTTP 200，`status=ready`；
- 公开 components 均为 true；
- 不返回内部连接串、路径或凭据。

### P0-03 Agent 状态

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/state" `
  -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{}'
```

预期：HTTP 200，`status=running`，`active_agents`为非负整数。

### P0-04 system/ping 与未知 action

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" `
  -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" `
  --data '{"endpoint":"system/ping","params":{}}'
```

预期：HTTP 200，`ok=true`，`result.status=ok`。

未知 endpoint 预期 HTTP 404、`ok=false`，不能产生状态变化。

### P0-05 未知 API JSON 404

```powershell
curl.exe --noproxy "*" -sS -i "$BASE/api/blackbox/unknown"
```

预期：HTTP 404；JSON `error=api_not_found`，不返回 HTML SPA 或堆栈。

## 9. 第二阶段：下载与发布契约

### P0-06 canonical Setup

必须使用 GET 下载，不能用 HEAD：

```powershell
$SETUP = "$BASE/downloads/revit/2.0.6/CopilotForDesign-Setup.exe"
curl.exe --noproxy "*" -sS -D "$env:TEMP\cfd-setup-headers.txt" `
  -o "$env:TEMP\CopilotForDesign-Setup.exe" "$SETUP"
```

预期：

- HTTP 200；
- PE/Windows executable 类型；
- `Content-Disposition` 文件名为 `CopilotForDesign-Setup.exe`；
- `nosniff`、`no-referrer`、`noindex` 和 immutable cache 响应头存在；
- 文件大小及 SHA-256 与批准的 release metadata 一致，但报告不输出完整值；
- 文件以 PE 标记开头；
- 固定兼容 Setup 路径也返回 200，文件名为 `CopilotForDesign-ProductionNext-Setup.exe`；
- canonical 与兼容 Setup 的字节身份相同，但报告只记录 `identity_match=true`，不输出完整摘要。

### P0-07 canonical Update ZIP

```powershell
$UPDATE = "$BASE/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip"
curl.exe --noproxy "*" -sS -D "$env:TEMP\cfd-update-headers.txt" `
  -o "$env:TEMP\CopilotForDesign-Update.zip" "$UPDATE"
```

预期：HTTP 200、ZIP 类型、canonical 文件名、安全响应头和 release metadata 全部一致。

### P0-08 固定路径和方法拒绝

以下应为 404：

- 2.0.5 或 2.0.7 的固定 Setup/Update 路径；
- `../release.json` 类路径；
- `/static/updates/revit/production/...` 旁路；
- 任意其他文件名。

对 Setup 和 Update 端点执行 HEAD/POST/PUT/PATCH/DELETE/OPTIONS 应为 405，`Allow: GET`。不得出现目录列表。

### P0-09 production 更新接口

```powershell
curl.exe --noproxy "*" -sS `
  "$BASE/api/update/check?software=revit&current_version=2.0.5&channel=production"
```

预期：

- HTTP 200；
- `channel=production`；
- `latest_version=2.0.6`；
- `update_available=true`；
- package URL 指向 canonical 2.0.6 Update ZIP；
- size、SHA-256、源码身份和 release notes 与发布 metadata 一致；
- release notes 指明正式内网更新检查不继承用户和系统 Internet 代理。

再验证：

- 2.0.6 → 2.0.6：`update_available=false`；
- 2.0.7 → 2.0.6：`update_available=false`，不得降级；
- 未知 channel：HTTP 400，`unsupported_update_channel`；
- production + 非 Revit software：HTTP 400，`unsupported_production_software`。

若发布 ZIP、release metadata 或源码身份不一致，接口必须 HTTP 503、`production_update_unavailable`。不要在运行中的正式服务器上人为破坏文件验证此项；该失败分支由隔离测试完成。

## 10. 第三阶段：2.0.6 干净安装

此阶段验证新用户首次安装，以及受旧版代理继承问题影响设备的唯一批准 bootstrap；它不能替代后续更高语义版本的自动更新测试。

### 10.1 前置检查

- Revit 2019 已安装；
- WebView2 Runtime 已安装；
- 所有 Revit 进程已退出；
- 当前用户可接受 UAC；
- 使用干净测试用户或已完成单 manifest 检查；
- 不存在同时启用的旧 machine-wide Stable 和 per-user 正式 manifest。

注意：正式安装器不会迁移或删除 machine-wide Stable。测试负责人必须在启动 Revit 前保证单 manifest；双 manifest 状态按 P0 处理。

### 10.2 安装行为

1. 运行 canonical 2.0.6 Setup；
2. 记录 UAC、耗时、提示和退出状态；
3. 安装期间不启动 Revit；
4. 安装完成后先做只读文件检查，再启动 Revit。

通过标准：

- 安装器确认 2.0.6 和 Revit 2019；
- 缺少 Revit 2019、WebView2 或存在 Revit 进程时安全停止；
- 包清单、文件大小和文件摘要校验通过后才提交安装；
- 安装根、Updater 根和 manifest 使用正式 per-user 路径；
- manifest 只指向 per-user `Main.dll`；
- `config.json` 固定为 `http://XZA000766616`、version 2.0.6、channel production；
- `executor-production.json` 固定为 `ws://XZA000766616/ws/executor/`，不含旧 `:18000`；
- User 数据不由安装包提供，新设备在本地生成独立身份；
- 失败时恢复旧 Revit 根、Updater 和 manifest；
- 安装日志位于 per-user InstallerLogs；
- 不修改 machine-wide Stable 文件。

### 10.3 首次启动与 enrollment

1. 启动 Revit 2019；
2. 打开空白测试项目或项目副本；
3. 打开 Floating；
4. 等待本地 Credential 生成、enrollment 和 Executor 连接；
5. 查看设置 → 关于；
6. 打开 Commands 面板。

通过标准：

- Revit 正常加载且只加载一个 Copilot Application；
- 用户无需填写服务器、Credential 或 Device ID；
- Executor 显示 2.0.6 / Revit 2019 / online；
- `commands_version > 0`；
- 9 个内置 Addin 分组和 66 个 Command 与 Registry 一致；
- 插件显示名称、版本和 Command 数可读；
- 本地 Credential 不出现在页面、响应或日志摘要中。

## 11. 第四阶段：正式内网代理绕过与自动更新边界

这是 2.0.6 的核心变更验收。测试不得修改 XZA NAT、防火墙或正式服务器网络；Windows 代理场景只能在可回滚的隔离 VM/专用测试账户中，经单独授权后执行。

### 11.1 建立代理对照组

在隔离 Windows 测试机中：

1. 确认短主机名 `XZA000766616` 与 FQDN 都解析到批准的 XZA 入口；
2. 记录原始用户、PAC 和系统代理状态，但不把完整内部代理地址写入报告；
3. 经授权后配置不可达或受控的测试 Internet 代理；
4. 确认普通“继承系统代理”的请求会失败或进入测试代理；
5. 使用 `curl.exe --noproxy "*"` 确认同一 XZA 地址可直接返回 200；
6. 测试完成后恢复原状态，并再次核验。

若不能安全恢复代理状态，本阶段记为 Blocked。不得在真实用户工作站上临时修改代理来制造证据。

### 11.2 旧客户端的已知 bootstrap 结果

在受代理影响的完整 2.0.4 或 2.0.5 客户端上，允许做一次无修改观察：

- 正式服务器直接接口提供正确 2.0.6 metadata；
- 旧客户端可能因代理返回 502 而没有更新 banner；
- 不应产生 pending request、Updater 进程或 partial installation；
- Revit shutdown 仍需有界结束。

这证明旧二进制的 bootstrap 限制，不是 2.0.6 服务端发布无效。不得通过更改代理、手写 `pending-update.json`、手工替换 DLL 或复用 2.0.5 版本号绕过限制。

随后从 canonical GET 路径下载并运行一次 2.0.6 Setup。该操作是受影响设备取得修复的批准路径。

### 11.3 2.0.6 direct-intranet 行为

保持测试 Internet 代理生效，启动已正确安装的 2.0.6：

1. Production WebView2 能加载 Floating，不能显示代理 502 页面；
2. 首次 enrollment 能直接完成；
3. `/ws/executor/` 能建立 Authority，Executor 最终 online；
4. Registry 能同步 9 个 Addin / 66 个 Command；
5. Floating 更新发现请求不继承测试代理；
6. 正常关闭 Revit 时，有界更新检查不继承测试代理；
7. Updater、Executor 或安装器不修改 Windows 代理设置和 bypass list；
8. 经单独 Command 授权后，只读 Command 在该代理场景下仍能完成；
9. 若另行批准插件专项，旧兼容插件上传/下载也必须直连；首轮不得用插件安装产生副作用。

可接受证据为 UI 状态、外部状态 API、测试代理未收到产品请求的摘要和脱敏客户端日志摘要。不得输出 Credential、完整 URL query、完整 Command 结果或内部代理信息。

### 11.4 当前 2.0.6 更新产物的可验证范围

服务端和产物层必须证明：

- 2.0.5 查询 production 通道时得到 2.0.6；
- canonical 2.0.6 ZIP 与 release metadata、源码身份和 per-file manifest 一致；
- 2.0.6 查询自身时不重复更新；
- 在**没有代理继承故障**的隔离对照机上，可选执行 2.0.5 → 2.0.6，以验证安全 apply、manifest repair 和 Updater 自更新仍未回归。

最后一项不能证明 2.0.6 的更新发现代理修复，因为“发现 2.0.6”的代码仍运行在旧 2.0.5 进程中。

### 11.5 完整自动更新 E2E 的后续门禁

必须在发布一个经过单独批准、版本号高于 2.0.6 的语义版本后，以完整 2.0.6 为起点执行：

1. 保持测试 Internet 代理生效；
2. 不运行目标版本 Setup；
3. 不手工启动 Updater；
4. 不编辑 pending state；
5. 在 Revit 运行期间观察目标版本 metadata；
6. 正常关闭 Revit。

预期顺序：

1. Floating 或 shutdown 更新检查直接获取 production metadata；
2. pending 请求写入 per-user Updater 根；
3. Updater 直接下载 immutable ZIP 到 partial 文件；
4. 校验大小和 SHA-256；
5. 等待所有 Revit 进程退出和 Executor 文件解除占用；
6. 从临时 Updater 副本运行 apply；
7. 拒绝绝对路径、路径穿越、重复、特殊/链接、未声明和用户数据文件；
8. 构建并校验完整 staged Revit 树；
9. 备份旧 Revit 树、Updater 和 manifest；
10. 提交新树、自更新 Updater 并修复 per-user manifest；
11. 校验全部安装文件；
12. 成功后删除 pending state、下载 ZIP 和临时 apply 目录。

更新过程中关闭 Updater，应提示稍后重试，而不是假装成功。

更新后必须确认 User 数据、设备身份、`window-position.txt` 和 manifest 正确保留；版本提升到批准目标；9/66 Registry 重新上线；再次查询不重复更新。

在该后续语义版本尚未发布前，本项只能记为 `Deferred by design`，不能写成 Pass。若仍要切流，必须对这一未完成 E2E 门禁取得单独、直接的风险授权。

## 12. 第五阶段：状态、Registry 和只读 Command

### P0-10 Executor 状态

```powershell
$statusJson = curl.exe --noproxy "*" -sS "$BASE/api/status/$DEVICE" `
  -H "X-Device-MAC: $DEVICE" -H "X-CFD-Client: floating-ui"
```

预期：

- HTTP 200、`ok=true`；
- software 包含 Revit；
- executors 中 Revit 项 online；
- software_version 为 2019；
- executor_version 为 2.0.6；
- last_seen_at 有效；
- commands_version 非零。

该接口没有顶层 `online` 契约；不能自行增加预期字段。

### P0-11 Command Registry

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/capabilities/list" `
  -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" `
  -H "X-CFD-Client: floating-ui" --data '{"software":"Revit"}'
```

预期：

- HTTP 200、`ok=true`；
- 当前 online Command 可按插件分组；
- 内置基线为 9/66；
- 每个 Command 可识别 registration、availability、tier、is_destructive、input/output schema；
- 只读文档信息 Command 为 registered、online、best、non-destructive；
- Revit 断开后 Command 不继续报告为 online；
- 不输出完整 descriptor。

### P0-12 批准的只读 Command

仅在获得 Command 授权后执行：

```powershell
$body = @{
  command_id = $READ_ONLY_COMMAND_ID
  args = @{}
} | ConvertTo-Json -Compress

curl.exe --noproxy "*" -sS -X POST "$BASE/api/commands/execute" `
  -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" `
  -H "X-CFD-Client: floating-ui" --data "$body"
```

预期：

- HTTP 200、`ok=true`、`wait=true`；
- request_id 非空；
- result.status 为 completed；
- content 为非空数组；
- 文档标题、Revit 版本和活动视图等字段直接位于 content item；
- output_schema 为 object；
- 不出现 `[Object Object]`、空白成功或不兼容的整体 output wrapper；
- 项目没有被修改、保存或关闭。

外部等待上限 90 秒；首轮不自动重试。

### P0-13 Command 安全失败

只提交不会进入 Revit 的参数/状态错误：

- 缺少 command_id：HTTP 400；
- args 非 object：HTTP 400；
- 未知 Command：HTTP 404；
- 未注册、offline 或非 best tier：HTTP 409；
- 运行依赖不可用：HTTP 503。

不得用破坏性 Command 作为负向用例。

## 13. 第六阶段：WebSocket、断线和多设备

### 13.1 入口升级

可用 WebSocket 工具只验证：

```text
ws://XZA000766616.lhwork.net/ws/executor/
ws://XZA000766616.lhwork.net/ws/client/
```

入口应完成 HTTP 101 upgrade；未发送合法认证消息后被协议关闭属于预期。此测试不证明认证成功。

### 13.2 真实 Executor 认证和 Authority

必须通过真实测试 Executor 验证：

1. 首次本地生成 Credential；
2. enrollment 成功；
3. Authority granted；
4. Floating 显示 online；
5. Registry 同步完成；
6. 断线后变 offline；
7. 重连后恢复；
8. 同一设备的第二个 Executor 不得形成双重执行权；
9. 不同设备状态不串联。

不得把协议 Credential、token 或完整注册消息交给第三方报告。

### 13.3 两台设备隔离

- 两台设备各自生成身份和 Credential；
- 两台均可独立上线；
- 一台断开不影响另一台；
- Command 列表和会话按身份隔离；
- 不复制 User 或 Credential 验证隔离。

## 14. 第七阶段：SSE 与会话

### P0-14 OPTIONS

```powershell
curl.exe --noproxy "*" -i -X OPTIONS "$BASE/api/chat/stream"
```

预期：HTTP 204；不创建会话、不发送 Prompt。

### P0-15 空消息与非法 JSON

空消息应 HTTP 400 并结束；非法 JSON 应返回受控错误，不泄露堆栈、Credential、Token 或 Prompt。

如果响应已进入 SSE 模式，则每条流必须以 `done` 或 `error` 等明确 terminal 行为结束；不能静默断流或无限等待。

### P0-16 正常 AI SSE

仅在获得 AI 授权并配置第三方自己的 Key 后执行固定无工具 Prompt。

预期：

- HTTP 200、`text/event-stream`；
- 至少一个 text 事件；
- 最终 done；
- 不能无 terminal 静默结束；
- 30 秒内有首业务事件，120 秒内 terminal；
- 首轮不并发、不重试、不调用工具。

### P0-17 会话查询

正常 SSE 成功后：

- `/api/conversations` 中存在测试 conversation_id；
- `/api/conversations/<id>/messages` 至少包含本次 user/assistant；
- 不在报告中保留完整内容；
- DELETE 不纳入首轮。

## 15. 第八阶段：退出、恢复和更新失败

### 15.1 正常退出

- 正常关闭 Revit；
- Executor 通道有界停止；
- Revit 进程在合理时间内退出；
- 不需要 Task Manager 强杀；
- Floating 最终显示 offline；
- 再启动可以恢复 online。

### 15.2 网络中断

在测试负责人安排下中断测试机网络：

- 页面和状态明确变离线；
- 未完成 Command 不显示 completed；
- 恢复网络后 Executor 自动重连；
- 不需要删除身份或重装。

### 15.3 更新失败与 rollback

以下破坏性故障注入只在隔离 fixture/VM 中执行，不在正式服务器或真实测试安装上篡改包：

- 摘要不匹配；
- 额外/缺失 payload；
- 路径穿越或绝对路径；
- 重复 entry；
- User 数据路径；
- Revit 仍在运行；
- staged tree、root commit、Updater commit、manifest repair 或 post-verify 阶段失败。

预期：失败返回非零，不把新版本显示为成功，旧 Revit 树、Updater 和 manifest 恢复，staging 清理，User 数据不变。

## 16. 自动化和部署门禁

正式人工验收前必须完成：

1. Executor protocol、adapter、configuration、lifecycle、formal update 和 intranet network fixtures；
2. 下载/发布、production channel、GET-only、固定路径和镜像输入测试；
3. `IntranetUpdateNetworkFixture` 在默认代理指向不可达地址时仍确认正式 update request 的 `Proxy=null`；
4. 完整 Architecture Runner；
5. 干净 Windows 构建和 release artifact 审计；
6. Setup 与 Update ZIP 的版本、大小、摘要、源码身份和 39 个 payload 文件的 manifest 一致性；
7. 干净 Windows/Revit 2019 的 2.0.6 安装验收；
8. 隔离 Windows 代理场景下的 Floating、enrollment、WebSocket、Registry 和 shutdown 检查；
9. 用后续批准的更高语义版本完成 2.0.6 起点的自动更新，或为 `Deferred by design` 取得直接风险授权；
10. 正式服务器部署后，通过最终 XZA 入口重新下载并验证字节身份；
11. 测试结束后恢复 Windows 代理，并确认没有临时端口、容器、网络或测试 Credential 残留。

测试通过不等于自动获得部署或切流授权。

## 17. 建议执行顺序

```text
2.0.6 源码与产物固定
  → 隔离自动化与代理策略 fixture
  → 正式服务器部署与 health
  → canonical 下载和 update API
  → 2.0.6 干净安装 / 旧版受影响设备 bootstrap
  → 隔离代理场景下的 enrollment / online / Registry
  → 单独批准的只读 Command
  → 断线、重连、多设备和正常退出
  → 后续更高语义版本的 2.0.6 起点自动更新，或单独风险授权
  → 单独批准的 AI SSE 和会话
  → 恢复代理、问题关闭与证据归档
  → 直接切流授权
```

任一前置出现 P0/P1 时停止依赖它的后续阶段。

## 18. 切流前通过标准

必须全部满足：

- 正式入口使用默认 HTTP 80，旧 `:18000` 不再出现在用户测试步骤中；
- canonical Setup 和 Update ZIP 可从最终入口下载；
- production update channel fail-closed 且 metadata 与产物一致；
- Revit 支持范围文案与实际发布范围一致；
- 新用户可独立完成 Revit 2019 的 2.0.6 安装和首次连接；
- 受代理影响的旧 2.0.4/2.0.5 已通过 canonical 2.0.6 Setup 完成一次性 bootstrap，未伪造 pending state 或修改代理掩盖问题；
- 测试 Internet 代理生效时，2.0.6 WebView2、enrollment、Executor WebSocket、Floating 更新发现和 shutdown 更新检查仍直接访问正式内网入口；
- Updater metadata/ZIP 的禁用代理契约已通过自动化 fixture，并在后续语义版本 E2E 中验证或获得单独风险授权；
- 安装器、Executor 和 Updater 没有修改 Windows 代理设置或 bypass list；
- 从 2.0.6 到后续批准语义版本的完整自动更新已通过；若尚未发布后续版本，则明确记录 `Deferred by design` 并取得单独风险授权；
- User、设备身份、窗口位置和 manifest 在安装/更新后正确保留；
- 9 个 Addin / 66 个 Command 正确上线；
- 批准的只读 Command 正确完成并结构化显示；
- 错误输入、offline、断线和更新失败不会显示为成功；
- 两台设备身份、Authority、Registry 和会话互相隔离；
- Revit 可正常退出并再次启动；
- 未执行任何破坏性 Command；
- 若产品要求破坏性操作 fail-closed，相关授权模型已另行验收；
- 没有未关闭的 P0/P1；
- 证据完整且已取得直接切流授权。

通过后执行的是：

```text
正式服务器（建设与测试阶段）
    → 正式服务器（已切入正式流量）
```

不是创建另一台 Production Next 服务器。

## 19. 测试结论模板

```text
测试版本：Executor 2.0.6
源码提交：20b44ad7d7137f224e98cd9cc43728c060208efe
发布分支：origin/release/formal-auto-update-2.0.6
发布提交：dfa99de9395b866fb80c9384aa7dbde380433830
正式服务器部署身份：<由负责人在受控记录中填写>
测试入口：http://XZA000766616.lhwork.net/
测试时间：
测试人员与设备：
Revit：2019

服务器 health：Pass / Fail
页面与 canonical 下载：Pass / Fail
production update API：Pass / Fail
2.0.6 干净安装：Pass / Fail
旧版受影响设备 2.0.6 bootstrap：Pass / Fail / Not Applicable
代理绕过运行时链路：Pass / Fail / Blocked
Windows 代理状态未被产品修改：Pass / Fail
首次 enrollment 与连接：Pass / Fail
Registry 9/66：Pass / Fail
用户只读 Command：Pass / Fail / Not Authorized
断线与恢复：Pass / Fail
多设备隔离：Pass / Fail
正常退出：Pass / Fail
2.0.6 → 后续语义版本自动更新：Pass / Fail / Deferred by design
AI SSE 与会话：Pass / Fail / Not Authorized
Revit 支持范围文案一致性：Pass / Fail

P0：
P1：
P2/P3：

最终结论：
是否具备切入正式流量的基础：是 / 否
授权记录：
```
