# Revit Executor 系统测试与切流前验收方案

> 文档性质：独立、临时的切流前测试文档。测试完成后归档，不作为项目长期基础文档。
>
> 测试对象：正式服务器（Ubuntu，建设与测试阶段）及 Revit Executor 用户链路。
>
> 测试目标：确认系统具备切入正式流量的完整可用性基础。

## 1. 总验收标准

一个完全不了解系统的新用户，在没有开发人员现场介入的情况下，能够：

1. 找到正确入口并下载客户端；
2. 完成安装和首次启动；
3. 连接正式服务器并看到可用状态；
4. 完成一次批准的安全只读操作；
5. 看懂操作结果；
6. 应对一次断线并恢复使用；
7. 安全退出并再次启动。

该标准必须同时通过：

- 测试人员的完整黑盒实操；
- Agent 面向外部客户端的接口行为测试。

服务器内部显示 healthy、某个接口返回 200 或开发人员可以完成操作，都不能单独作为系统通过依据。

## 2. 当前测试拓扑

```text
测试人员的 Windows 电脑
    |
    v
XZA 入口主机（XZA000766616）
10.30.1.57
仅接收内网流量并执行 VMware NAT 转发
    |
    v
正式服务器（Ubuntu）
192.168.198.10
实际处理 Web、API、WebSocket、SSE 和 Executor 请求
```

当前内网入口：

```text
http://XZA000766616.lhwork.net:18000/
```

当前客户端测试下载页：

```text
http://XZA000766616.lhwork.net:18000/downloads/revit/production-next/
```

当前安装包：

```text
http://XZA000766616.lhwork.net:18000/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe
```

`production-next` 在上述地址中只是现有下载通道和兼容路径，不是服务器名称。

测试版本：

- Autodesk Revit 2019；
- Executor 2.0.3；
- 使用非生产项目或项目副本。

## 3. 测试记录要求

每项测试记录：

- 测试编号；
- 测试人员和设备；
- Windows 与 Revit 版本；
- 操作时间；
- 预期结果；
- 实际结果；
- Pass / Fail；
- 截图、错误信息或日志位置；
- 是否阻塞后续测试。

问题等级：

- **P0**：无法安装、无法连接、身份混用或存在错误执行风险；
- **P1**：核心流程失败、结果错误、无法恢复或无法正常退出；
- **P2**：非核心功能失败，但主要流程可继续；
- **P3**：文案、界面或体验问题。

## 4. 测试前置条件

- Windows 64 位；
- Autodesk Revit 2019 已安装并能够启动；
- Microsoft Edge WebView2 Runtime 已安装；
- 测试电脑已连接公司内网；
- 能解析并访问 `XZA000766616.lhwork.net:18000`；
- 测试用户具有管理员安装权限；
- Revit 和 `Revit.exe` 均已退出；
- 使用非生产项目或项目副本；
- 测试人员不复制其他设备的 User、Credential、Token 或设备身份文件。

本机现网服务（CDJZCHENQIUYU）也是内网测试主机之一，不能因为它是当前现网主机就排除在测试之外。

如果浏览器或默认 HTTP 客户端返回带有 `Proxy-Connection` 的 502，先判断是否经过本机代理。直连验证使用：

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "HTTP %{http_code} remote=%{remote_ip}`n" "http://XZA000766616.lhwork.net:18000/"
```

如果直连为 200 而浏览器仍为 502，应将以下主机加入代理例外，而不是修改服务器：

```text
XZA000766616
XZA000766616.lhwork.net
10.30.1.57
```

测试人员不得自行修改 XZA 防火墙、VMware NAT 或正式服务器配置。

## 5. 第一条主线：测试人员黑盒实操

### 5.1 访问与下载

1. 从另一台内网 Windows 电脑打开测试入口。
2. 打开 Floating 页面。
3. 打开客户端测试下载页。
4. 确认页面能够说明 Revit 2019 和 Executor 2.0.3。
5. 下载 Windows 安装包。
6. 确认文件名为 `CopilotForDesign-ProductionNext-Setup.exe`。

通过标准：

- 新用户无需开发人员解释即可理解页面用途；
- 页面和下载地址可访问；
- 版本和文件名正确；
- 不需要使用开发人员转发的安装包；
- 固定下载地址以外的未知版本或文件路径不会被当作有效下载。

### 5.2 首次安装

1. 确认 Revit 完全退出。
2. 运行下载的安装包。
3. 接受 Windows 管理员权限提示。
4. 按安装程序提示完成安装。
5. 记录提示、等待时间和最终结果。

通过标准：

- 安装程序显示正确版本；
- 安装流程可理解；
- 安装完成提示明确；
- Stable 文件未被覆盖；
- 不需要手工复制程序文件或创建身份文件；
- 安装失败时明确说明原因并回滚，不留下半安装状态。

如果 SmartScreen 提示，只能在安装包直接从批准的内网下载页取得、文件名正确且测试负责人确认版本时继续。未满足条件时停止。

### 5.3 首次启动与连接

1. 启动 Revit 2019。
2. 打开测试项目。
3. 打开 Copilot/Floating 页面。
4. 等待首次连接和设备注册。
5. 打开“设置 → 关于”，查看设备、在线状态、版本和已加载插件摘要。
6. 记录设备 ID、Revit 版本、Executor 版本、插件数、在线 Command 数和 Registry 版本。
7. 打开 Commands 面板，逐组查看插件及其 Command 数量。

通过标准：

- Revit 正常启动；
- Floating 页面能够打开；
- 页面能明确显示在线或离线状态；
- “关于”页面显示 Revit 2019 和 Executor 2.0.3；
- “关于”页面列出当前在线 Executor 上报的已加载插件、插件版本和每个插件的 Command 数；
- “关于”页面的插件与 Command 汇总和 Commands 面板一致；
- Registry 版本和最后连接时间可见；
- Commands 列表能够加载；
- 用户不需要填写内部服务器地址、Credential 或 Device ID。

### 5.4 安全只读操作

推荐首个操作：`GetCurrentDocumentInfoCommand`。

1. 在 Commands 面板找到该只读 Command。
2. 使用合法参数执行。
3. 观察状态变化和最终结果。
4. 刷新页面或重新打开结果区域。

通过标准：

- 用户能够理解如何发起操作；
- 状态能够从提交到完成正常变化；
- 结果以结构化字段显示；
- 不出现 `[Object Object]` 或空白成功结果；
- 结果与当前项目相符；
- 操作不修改项目；
- 刷新或重新打开后仍能查看结果。

破坏性 Command，包括删除、关闭文档、覆盖保存等，本方案默认不执行。AI Prompt 也需要单独授权，不作为本方案的自由测试内容。

### 5.5 错误输入与失败提示

1. 提交缺少必要参数的请求。
2. 提交类型不正确的参数。
3. 在 Executor 离线时尝试发起只读操作。
4. 观察页面和错误提示。

通过标准：

- 请求不会被错误执行；
- 错误提示清晰且不泄露内部信息；
- 页面不会无限加载；
- 错误不会被显示为成功；
- 用户可以返回正常页面继续测试。

### 5.6 断线与恢复

1. 在线状态下记录页面状态。
2. 在测试负责人安排下暂时中断客户端网络或关闭 Revit。
3. 观察页面状态和提示。
4. 恢复网络并重新打开 Revit。
5. 等待连接恢复并重新打开 Commands 面板。

通过标准：

- 页面明确显示断线或离线；
- 未完成操作不会被伪装成成功；
- 恢复后状态能够重新变为在线；
- Commands 列表能够重新加载；
- 用户无需删除身份、重装程序或修改服务器配置。

### 5.7 多设备身份隔离

1. 在两台不同 Windows 设备上分别安装并启动 Executor 2.0.3。
2. 分别打开 Floating 页面。
3. 比较两台设备的连接和设备状态。
4. 在一台设备断开或退出，观察另一台设备。

通过标准：

- 两台设备被识别为不同设备；
- 一台设备的状态变化不会冒充另一台设备；
- 不需要复制或共享 User、Credential、Token 或设备身份文件。

### 5.8 正常退出与再次启动

1. 正常关闭 Revit。
2. 等待退出完成。
3. 确认没有残留的 Revit 进程。
4. 再次启动 Revit 并检查连接。
5. 最终正常关闭 Revit。

通过标准：

- 不需要强制结束进程；
- 再次启动不需要重新安装或重新生成身份；
- Floating 不会把已退出设备长期显示为在线。

## 6. 第二条主线：Agent 外部接口测试

这一部分不是接口清单，而是一组可执行的黑盒测试。测试者只需要准备一个终端、`curl.exe` 和一个不会触发真实业务操作的测试设备身份；不要使用生产 Credential、Token 或真实项目数据。

以下测试只调用 Floating 和正式 Agent 实际使用的产品接口，不增加、也不允许使用测试专用状态接口或旁路数据源。测试的目标是验证 `Executor → 正式服务器 → 正式 API → Floating/Agent` 的真实信息管道。

所有 HTTP 命令默认使用 `--noproxy "*"`，避免本机代理把可用的内网请求变成代理 502。将以下变量设置为当前入口：

```powershell
$BASE = "http://XZA000766616.lhwork.net:18000"
$DEVICE = "<从 Floating 设置 → 关于复制当前测试设备 ID>"
```

每项测试记录 HTTP 状态、响应头、响应体中的错误码或终态，以及是否符合预期。

### 6.1 入口、页面和下载接口

#### 6.1.1 页面返回

执行：

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "landing http=%{http_code} type=%{content_type}`n" "$BASE/"
curl.exe --noproxy "*" -sS -o NUL -w "floating http=%{http_code} type=%{content_type}`n" "$BASE/floating.html"
curl.exe --noproxy "*" -sS -o NUL -w "download_page http=%{http_code} type=%{content_type}`n" "$BASE/downloads/revit/production-next/"
```

预期：三个请求均为 `200`，页面类型为 HTML。

#### 6.1.2 固定安装包

执行：

```powershell
$SETUP = "$BASE/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe"
curl.exe --noproxy "*" -sS -D "$env:TEMP\executor-headers.txt" -o "$env:TEMP\executor-2.0.3.exe" -w "setup http=%{http_code} bytes=%{size_download} type=%{content_type}`n" "$SETUP"
Get-Content "$env:TEMP\executor-headers.txt"
Get-Item "$env:TEMP\executor-2.0.3.exe" | Select-Object Length
```

预期：

- HTTP `200`；
- Content-Type 为 PE/Windows executable；
- 文件名为 `CopilotForDesign-ProductionNext-Setup.exe`；
- 下载大小与页面发布的版本记录一致；
- 响应包含 attachment、nosniff、no-referrer 和 immutable cache；
- 本地文件能够被 Windows 识别为 PE 文件。

#### 6.1.3 固定路径和方法拒绝

执行：

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "unknown_version http=%{http_code}`n" "$BASE/downloads/revit/production-next/2.0.4/CopilotForDesign-ProductionNext-Setup.exe"
curl.exe --noproxy "*" -sS -o NUL -w "unknown_file http=%{http_code}`n" "$BASE/downloads/revit/production-next/2.0.3/other.exe"
curl.exe --noproxy "*" -sS -o NUL -w "post_page http=%{http_code}`n" -X POST "$BASE/downloads/revit/production-next/"
curl.exe --noproxy "*" -sS -o NUL -w "post_setup http=%{http_code}`n" -X POST "$SETUP"
```

预期：未知版本和未知文件为 `404`，两个 POST 为 `405`；不得出现目录列表或任意文件内容。

### 6.2 HTTP Agent API

#### 6.2.1 Agent Runtime 状态

执行：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/state" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{}'
```

预期：HTTP `200`，返回 Agent Runtime 状态和活动 Agent 数；响应不得包含 Credential 或 Token。该接口不表示 Executor 是否在线，不得用它替代下面的 Executor 状态接口。

#### 6.2.2 Executor、Revit 和 Registry 状态

该接口就是 Floating“设置 → 关于”读取版本和连接状态所使用的正式接口。

执行：

```powershell
$statusJson = curl.exe --noproxy "*" -sS "$BASE/api/status/$DEVICE" -H "X-Device-MAC: $DEVICE" -H "X-CFD-Client: floating-ui"
$status = $statusJson | ConvertFrom-Json
$status | ConvertTo-Json -Depth 6
```

预期：

- `ok=true`；
- `software` 包含 `Revit`；
- `executors` 中存在 Revit；
- `software_version` 为当前真实 Revit 版本；
- `executor_version` 为当前 Executor 版本；
- `online=true`；
- `last_seen_at` 是有效时间；
- `commands_version` 非零。

关闭 Revit 后再次执行，预期 Revit 不再出现在在线 executors 中；重新启动并连接后恢复。接口结果必须与 Floating“关于”页面一致。

#### 6.2.3 已加载插件与 Command Registry

该接口就是 Floating Commands 面板读取插件和 Command 信息所使用的正式接口。

执行：

```powershell
$registryJson = curl.exe --noproxy "*" -sS -X POST "$BASE/api/capabilities/list" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" -H "X-CFD-Client: floating-ui" --data '{"software":"Revit"}'
$registry = $registryJson | ConvertFrom-Json
$onlineCommands = @($registry.commands | Where-Object { $_.software -eq "Revit" -and $_.availability -eq "online" })
$plugins = @($onlineCommands | Group-Object plugin_name | ForEach-Object {
  $first = $_.Group[0]
  [PSCustomObject]@{
    plugin_name = $_.Name
    display_name = $first.plugin_display_name
    version = $first.plugin_version
    built_in = $first.plugin_is_built_in
    command_count = $_.Count
  }
})
$plugins | Sort-Object plugin_name | Format-Table -AutoSize
"plugins=$($plugins.Count) online_commands=$($onlineCommands.Count) registry_total=$($registry.total)"
```

预期：

- HTTP `200`，`ok=true`；
- 当前已加载插件能够按 `plugin_name` 分组；
- 每组包含显示名称、插件版本、是否内置和 Command 数；
- 当前 2.0.3 内置基线应与发布记录一致；
- 在线插件和 Command 数应与 Floating“关于”及 Commands 面板一致；
- Command 详情包含 `registration_status`、`is_destructive`、`input_schema` 和 `output_schema`；
- 关闭 Revit 后，原在线 Command 不得继续被报告为 online；
- 不得输出 Credential、Token 或本地敏感路径。

这里的“已加载”定义为：Executor 在线，且该插件至少有一个由当前 Executor 同步、`availability=online` 的 Command。不要把历史 offline Registry 条目计入当前已加载插件。

#### 6.2.4 通用 Agent action

执行：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{"endpoint":"system/ping","params":{}}'
```

预期：HTTP `200`，返回 `ok=true`、`endpoint=system/ping` 和 `status=ok`。

再执行非法 endpoint：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{"endpoint":"unknown/test","params":{}}'
```

预期：HTTP `404`，返回明确的 unknown endpoint 错误；不得返回成功。

再执行非法 JSON：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{bad-json'
```

预期：HTTP `400`，返回 invalid JSON 错误。

### 6.3 WebSocket 连接测试

WebSocket 测试分为“入口可升级”和“协议可认证”两层。

#### 6.3.1 入口升级

使用 `websocat` 或等价 WebSocket 客户端执行：

```powershell
websocat "ws://XZA000766616.lhwork.net:18000/ws/executor/"
websocat "ws://XZA000766616.lhwork.net:18000/ws/client/"
```

也可以使用任何能显示 HTTP upgrade 状态的 WebSocket 检查工具。

预期：服务返回 WebSocket `101 Switching Protocols`。建立后不发送真实注册信息时，按服务端协议关闭连接属于预期；这一步只验证入口和升级，不证明身份认证成功。

#### 6.3.2 Executor 协议认证

这一项必须使用测试安装包首次启动后生成的测试设备身份，或由服务器 agent 提供的一次性测试身份；不得手写或复用生产 Credential。

通过真实 Executor 连接后验证：

1. Executor 能完成注册；
2. 服务返回 authority granted 或等价在线确认；
3. Floating 能看到该设备在线；
4. Executor 断开后，Floating 变为离线；
5. Executor 重连后，状态恢复在线；
6. 第二个相同设备连接被明确拒绝，不产生双重执行；
7. 不同设备之间状态不串联。

若使用协议测试工具，注册消息至少包含 `protocol_version`、`device_id`、`software`、`software_version`、`executor_id`、`executor_version`、`capabilities_digest`、`capabilities` 和 `access_token`；实际值必须来自批准的测试身份。认证失败、身份不匹配和不支持协议应被拒绝并返回明确 error code。

#### 6.3.3 Client 协议认证

使用 Floating 页面或批准的 Client 测试工具连接 `/ws/client/`，验证：

1. 合法测试身份可以建立 Client 会话；
2. 未连接 Executor 时返回离线状态；
3. Executor 上线后收到 online 和 Command Registry 更新；
4. Executor 下线后收到 offline；
5. 刷新或重连不会创建重复会话或串用其他设备状态。

### 6.4 Command 外部行为

这部分只执行批准的只读 Command。

#### 6.4.1 查询 Command 列表

使用已注册且在线的测试设备身份：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{"endpoint":"command/list","params":{"software":"Revit"}}'
```

预期：HTTP `200`，返回 commands 数组；每项至少包含 command_id 和 name；列表与当前 Executor 注册结果一致。

#### 6.4.2 查询只读 schema

将 `<READ_ONLY_COMMAND_ID>` 替换为列表中实际存在的只读 Command：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{"endpoint":"command/schema","params":{"command_id":"<READ_ONLY_COMMAND_ID>"}}'
```

预期：HTTP `200`，返回 input_schema、output_schema 或明确的 available=false；不得将未注册 Command 显示为可执行。

#### 6.4.3 提交安全只读操作

使用 Floating UI 或已批准的接口工具执行 `GetCurrentDocumentInfoCommand`。若通过 HTTP 提交，格式为：

```powershell
$body = @{
  command_id = "<READ_ONLY_COMMAND_ID>"
  args = @{}
} | ConvertTo-Json -Compress
curl.exe --noproxy "*" -sS -X POST "$BASE/api/commands/execute" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data "$body"
```

预期：

- HTTP `200`；
- 返回 request_id；
- 终态为 completed；
- result 是可解析的结构化对象；
- 结果与 Revit 当前测试项目相符；
- 结果能够在页面刷新或重新打开后读取；
- 不出现 `[Object Object]`；
- 不执行任何破坏性操作。

非法 Command、离线设备、非 object 参数和未注册 Command 必须返回明确拒绝，不得进入 Revit。

### 6.5 SSE 与错误终止

#### 6.5.1 OPTIONS

```powershell
curl.exe --noproxy "*" -i -X OPTIONS "$BASE/api/chat/stream"
```

预期：HTTP `204` 或服务端约定的成功预检状态；不发送 Prompt。

#### 6.5.2 空请求

```powershell
curl.exe --noproxy "*" -i -N -X POST "$BASE/api/chat/stream" -H "Content-Type: application/json" --data '{}'
```

预期：HTTP `400`，返回明确 validation 错误并结束连接；不得创建会话、执行 Prompt 或无限等待。

#### 6.5.3 非法 JSON

```powershell
curl.exe --noproxy "*" -i -N -X POST "$BASE/api/chat/stream" -H "Content-Type: application/json" --data '{bad-json'
```

预期：返回 sanitized error 和终止事件后关闭 SSE；不得返回内部堆栈、Credential、Token 或完整 Prompt。

本方案不发送真实 AI Prompt。正常 SSE 内容、模型回复和工具调用属于另行授权的 AI 验收。

### 6.6 结果与恢复

在一次批准的只读操作完成后：

1. 保存 request_id；
2. 刷新 Floating 页面；
3. 重新查询或打开结果；
4. 临时断开 Client，再重新连接；
5. 确认结果仍可读取且状态没有从 completed 退回 running；
6. 若测试负责人安排服务重建，再确认已完成结果不会无故消失。

预期：成功结果、失败结果和超时结果分别保持正确终态；结果保存失败不得伪装成 completed；连接结束但没有终态时客户端不得无限等待。

## 7. 测试管道与顺序

按以下顺序执行，前一阶段出现 P0/P1 时停止进入下一阶段：

1. **入口可用**：内网访问、页面、下载；
2. **客户端可用**：安装、启动、连接、Command 列表；
3. **用户链路可用**：只读操作、结果显示、刷新；
4. **异常可恢复**：错误输入、断线、重连、再次启动；
5. **设备隔离**：两台设备身份和状态互不影响；
6. **接口可用**：HTTP、WebSocket、SSE、Command 和结果行为；
7. **切流前复核**：问题关闭、证据归档、获得直接切流授权。

## 8. 切流前通过标准

以下条件必须全部满足：

- 新用户能够独立完成下载、安装、启动和连接；
- 至少一个批准的只读操作能够完成并正确显示结果；
- 用户能够理解失败提示并从断线中恢复；
- 至少两台设备身份互相隔离；
- Revit 能够正常退出并再次启动；
- Agent 外部接口的成功、失败、断线和重连行为符合预期；
- 破坏性操作保持 fail-closed；
- 没有未解决的 P0 或 P1 问题；
- 测试证据完整；
- 已取得正式切流所需的直接授权。

通过后不是创建新的服务器，而是将：

```text
正式服务器（建设与测试阶段）
    -> 正式服务器（已切入正式流量）
```

## 9. 测试结论模板

```text
测试版本：
正式服务器部署提交：
测试环境与入口：
测试时间：
测试人员与设备：

入口与下载：Pass / Fail
客户端安装与连接：Pass / Fail
用户只读链路：Pass / Fail
错误与断线恢复：Pass / Fail
多设备身份隔离：Pass / Fail
正常退出与再次启动：Pass / Fail
Agent 外部接口：Pass / Fail

P0 问题：
P1 问题：
P2/P3 问题：

最终结论：
是否具备切入正式流量的基础：是 / 否
```
