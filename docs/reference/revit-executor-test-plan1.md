# Revit Executor 系统测试与切流前验收方案


>
> 测试对象：正式服务器（Ubuntu，建设与测试阶段）及 Revit Executor 用户链路。
>
> 测试目标：确认系统具备切入正式流量的完整可用性基础，并提供可由第三方持续执行的黑盒核心功能监测。

## 1. 总验收标准

一个完全不了解系统的新用户，在没有开发人员现场介入的情况下，能够：

1. 找到正确入口并下载客户端；
2. 完成安装和首次启动；
3. 连接正式服务器并看到可用状态；
4. 完成一次批准的安全只读操作；
5. 看懂操作结果；
6. 应对一次断线并恢复使用；
7. 安全退出并再次启动。

通过：

- 测试人员的完整黑盒实操；
- Agent 面向外部客户端的接口行为测试。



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
http://XZA000766616.lhwork.net/
```

当前客户端测试下载页：

```text
http://XZA000766616.lhwork.net/downloads/revit/production-next/
```

当前 canonical 安装包：

```text
http://XZA000766616.lhwork.net/downloads/revit/2.0.6/CopilotForDesign-Setup.exe
```

兼容安装包：

```text
http://XZA000766616.lhwork.net/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe
```

`production-next` 在上述地址中只是现有下载通道和兼容路径，不是服务器名称。

地址使用边界：浏览器和 curl 的外部验收入口使用上面的 FQDN；客户端内置的 HTTP/WebView2 地址和 Executor WebSocket 地址由发布包提供，分别为 `http://XZA000766616` 和 `ws://XZA000766616/ws/executor/`。测试人员不得手工改写客户端地址或把历史 `:18000` 端口写入配置。

测试版本：

- Autodesk Revit 2019；
- Executor 2.0.6；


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
- 能解析并访问 `XZA000766616.lhwork.net` 的默认 HTTP 入口；
- 使用非生产项目或项目副本；


如果浏览器或默认 HTTP 客户端返回带有 `Proxy-Connection` 的 502，先使用直连方式区分网络代理问题和正式服务问题：

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "HTTP %{http_code} remote=%{remote_ip}`n" "http://XZA000766616.lhwork.net/"
```

2.0.6 正式 Executor 自身的 WebView2、enrollment、WebSocket、更新发现和 Updater 请求应直接访问内网，不继承用户或系统 Internet 代理。测试人员不得修改 Windows 代理、PAC、代理例外、XZA 防火墙、VMware NAT 或正式服务器配置来掩盖产品行为；代理绕过专项应使用可回滚的专用测试环境。



## 5. 第一条主线：测试人员黑盒实操

### 5.1 访问与下载

1. 从另一台内网 Windows 电脑打开测试入口。
2. 打开 Floating 页面。
3. 打开客户端测试下载页。
4. 确认页面能够说明 Revit 2019 和 Executor 2.0.6。
5. 下载 Windows 安装包。
6. 确认 canonical 文件名为 `CopilotForDesign-Setup.exe`；兼容 URL 的文件名为 `CopilotForDesign-ProductionNext-Setup.exe`。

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
- “关于”页面显示 Revit 2019 和 Executor 2.0.6；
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

破坏性 Command，包括删除、关闭文档、覆盖保存等，本方案默认不执行。AI → Command 主链路可以通过第 6.4.2 节的专用、固定、只读监测执行；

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

### 5.9 2.0.6 安装、更新和回滚边界

本轮以 canonical 2.0.6 Setup 作为受代理影响设备的 bootstrap。2.0.4 或 2.0.5 设备如果无法正常检查更新，不得通过修改 Windows 代理、伪造 `pending-update.json`、手工替换 DLL 或复用旧版本号来“修复”；应运行批准的 2.0.6 Setup，并确认用户数据和设备身份保持不变。

如果本轮要验收自动更新：

- 更新包必须使用 production update URL 和与 release metadata 一致的版本、清单、文件大小及摘要；
- 更新过程必须先校验并在失败时保持旧版本可运行；
- `%LOCALAPPDATA%\\CopilotForDesign\\Revit`、`%LOCALAPPDATA%\\CopilotForDesign\\Updater` 和用户 Revit Addins manifest 的路径合同不得被改写为共享身份或机器级用户数据路径；
- 用户数据、Credential、Token、设备身份和配置不得被更新包覆盖；
- 2.0.6 → 更高语义版本的完整代理场景 E2E 只有在该更高版本已发布且获得单独授权后才执行；在目标版本未发布前记录为 `Deferred by design`，不把 2.0.5 → 2.0.6 当作代理修复的完整证明。

### 5.10 账户、SSO 和 AI Key 范围

本测试计划不验收新账户注册、SSO 登录流程、账户生命周期、Provider Key 写入或真实用户身份迁移。这些属于独立的账户与授权阶段，不能因为 Executor 在线或固定只读 Command 通过就视为已验收。



## 6. 第二条主线：Agent 外部接口测试

这一部分不是接口清单，而是一组可执行的黑盒测试。测试者只需要准备一个终端、`curl.exe` 和一个不会触发真实业务操作的测试设备；

以下测试只调用 Floating 和正式 Agent 实际使用的产品接口，不增加、也不允许使用测试专用状态接口或旁路数据源。测试的目标是验证 `Executor → 正式服务器 → 正式 API → Floating/Agent` 的真实信息管道。

下面的手工 HTTP 命令仅用于开发/验收人员定位问题。第三方持续监测应使用我方提供的固定监测程序，由程序封装会话 ID、SSE 解析、Header 和接口调用；对方只需要查看 Pass/Fail 和脱敏摘要。

手工 HTTP 命令默认使用 `--noproxy "*"`，避免本机代理把可用的内网请求变成代理 502。将以下变量设置为当前入口：

```powershell
$BASE = "http://XZA000766616.lhwork.net"
$DEVICE = "<由监测工具管理的专用测试设备身份，不写入报告>"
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

预期：三个请求均为 `200`，页面类型为 HTML；入口使用默认 HTTP 80，不使用历史 `:18000` 端口。

#### 6.1.2 固定安装包

执行：

```powershell
$SETUP = "$BASE/downloads/revit/2.0.6/CopilotForDesign-Setup.exe"
curl.exe --noproxy "*" -sS -D "$env:TEMP\executor-headers.txt" -o "$env:TEMP\executor-2.0.6.exe" -w "setup http=%{http_code} bytes=%{size_download} type=%{content_type}`n" "$SETUP"
Get-Content "$env:TEMP\executor-headers.txt"
Get-Item "$env:TEMP\executor-2.0.6.exe" | Select-Object Length
```

预期：

- HTTP `200`；
- Content-Type 为 PE/Windows executable；
- 文件名为 `CopilotForDesign-Setup.exe`；
- 下载大小与 2.0.6 release metadata 一致；
- 响应包含 attachment、nosniff、no-referrer 和 immutable cache；
- 本地文件能够被 Windows 识别为 PE 文件。

#### 6.1.3 固定路径和方法拒绝

执行：

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "unknown_version http=%{http_code}`n" "$BASE/downloads/revit/production-next/2.0.5/CopilotForDesign-ProductionNext-Setup.exe"
curl.exe --noproxy "*" -sS -o NUL -w "unknown_file http=%{http_code}`n" "$BASE/downloads/revit/production-next/2.0.6/other.exe"
$UPDATE = "$BASE/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip"
$COMPAT_SETUP = "$BASE/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe"
curl.exe --noproxy "*" -sS -o NUL -w "post_page http=%{http_code}`n" -X POST "$BASE/downloads/revit/production-next/"
curl.exe --noproxy "*" -sS -o NUL -w "post_setup http=%{http_code}`n" -X POST "$SETUP"
curl.exe --noproxy "*" -sS -o NUL -w "post_update http=%{http_code}`n" -X POST "$UPDATE"
curl.exe --noproxy "*" -sS -o NUL -w "post_compat_setup http=%{http_code}`n" -X POST "$COMPAT_SETUP"
```

预期：未知版本和未知文件为 `404`，所有 POST 为 `405` 并带 `Allow: GET`；不得出现目录列表或任意文件内容。对 canonical Setup、production Update ZIP 和兼容 Setup 还应分别执行 HEAD、PUT、PATCH、DELETE、OPTIONS，均为 `405` 并带 `Allow: GET`。

#### 6.1.4 Revit 命令开发技能包

该项只验证下载行为，不执行安装、解压、插件提交或 Command 开发。

固定入口：

```text
GET $BASE/revit-command-template.zip
```

执行：

```powershell
$TEMPLATE = "$BASE/revit-command-template.zip"
curl.exe --noproxy "*" -sS -D "$env:TEMP\revit-template-headers.txt" `
  -o "$env:TEMP\revit-command-template.zip" `
  -w "template http=%{http_code} bytes=%{size_download} type=%{content_type}`n" "$TEMPLATE"
Get-Content "$env:TEMP\revit-template-headers.txt"
Get-Item "$env:TEMP\revit-command-template.zip" | Select-Object Length
```

通过标准：

- HTTP `200`；
- 响应体非空；
- `Content-Type` 为 `application/zip`；
- `Content-Length` 为 `20160`；
- `Content-Disposition` 文件名为 `revit-command-template.zip`；
- 文件可被 ZIP 工具读取；
- 包含命令开发模板和使用说明；
- SHA-256 与受控监测配置中的批准摘要一致；
- 响应包含 `nosniff`、`no-referrer`、`noindex` 和 `no-store` 等安全头。

逐一执行 HEAD、POST、PUT、PATCH、DELETE、OPTIONS，预期全部为 HTTP `405`，并带 `Allow: GET`。访问旧 `/static/revit-command-template.zip` 别名时，所有方法均应为 `404`。

该项失败只表示技能包下载或发布异常，不推断安装、解压或插件开发功能异常。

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
- `executors` 中的 Revit 项 `online=true`；
- `last_seen_at` 是有效时间；
- 注意：该接口没有顶层 `online` 字段；Floating 通过请求成功、`executors` 和 `executors[].online` 判断状态；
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
- 2.0.6 发布基线为 9 个 Addin、66 个 Revit Command；实际数量少于基线时记为 Fail，并保留脱敏的数量摘要；
- 当前 2.0.6 内置基线应与发布记录一致；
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
websocat "ws://XZA000766616.lhwork.net/ws/executor/"
websocat "ws://XZA000766616.lhwork.net/ws/client/"
```

也可以使用任何能显示 HTTP upgrade 状态的 WebSocket 检查工具。

预期：服务返回 WebSocket `101 Switching Protocols`。建立后不发送真实注册信息时，按服务端协议关闭连接属于预期；这一步只验证入口和升级，不证明身份认证成功。

#### 6.3.2 Executor 协议认证



通过真实 Executor 连接后验证：

1. Executor 能完成注册；
2. 服务返回 authority granted 或等价在线确认；
3. Floating 能看到该设备在线；
4. Executor 断开后，Floating 变为离线；
5. Executor 重连后，状态恢复在线；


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

#### 6.4.2 AI → Command 核心功能监测

该项是主动黑盒监测，不属于自由探索。只使用预先批准的固定安全场景和测试项目；禁止保存、修改、删除、关闭文档或其他破坏性操作。

监测程序负责：

1. 创建本次测试的独立会话；
2. 发送固定的安全测试请求；
3. 监听 SSE 直到正常结束；
4. 判断 AI 是否完成计划并调用预定的只读 Revit Command；
5. 判断每次 Command 是否成功完成；
6. 判断是否返回 assistant 文本；
7. 判断是否收到正常终止事件；
8. 使用本次测试会话检查历史记录是否仍可恢复。

通过标准只依据外部可观察行为：

- SSE HTTP 状态正常；
- 出现计划阶段，并按固定用例编排预期数量的只读 Command 调用；当前批准用例预期为两次只读调用；
- 每次预期的只读 Command 均返回成功终态；当前批准用例预期为两个成功终态；
- 有 assistant 文本；
- 收到 `done` 或产品约定的正常 `terminal` 终止事件；
- 没有未结束的 `error`、静默断流或无限等待；
- 页面或监测结果能够显示本次测试的成功摘要。

不把 Agent 内部具体推理、工具调用实现或固定事件顺序作为唯一判定依据。监测报告不保存完整 Prompt、完整回复或完整 Command 结果。

#### 6.4.3 AI 会话历史恢复

AI → Command 测试成功后，监测程序使用本次测试会话重新打开历史记录，验证用户可观察的持久化行为：

1. 会话能够出现在历史会话列表；
2. 会话能够被重新打开；
3. 本轮 user 消息存在；
4. assistant 回复存在；
5. Command 调用及结果摘要能够恢复；
6. 刷新或重新连接后结果不被错误显示为进行中；


会话标识由监测程序在测试开始时自动管理，测试人员不需要从 SSE 文本中猜测或提取内部标识。查询失败、会话缺失或刷新后内容丢失，均记为会话恢复失败。

#### 6.4.4 查询只读 schema

将 `<READ_ONLY_COMMAND_ID>` 替换为列表中实际存在的只读 Command：

```powershell
curl.exe --noproxy "*" -sS -X POST "$BASE/api/agent/action" -H "Content-Type: application/json" -H "X-Device-MAC: $DEVICE" --data '{"endpoint":"command/schema","params":{"command_id":"<READ_ONLY_COMMAND_ID>"}}'
```

预期：HTTP `200`，返回 input_schema、output_schema 或明确的 available=false；不得将未注册 Command 显示为可执行。

#### 6.4.5 提交安全只读操作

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

#### 6.4.6 同一设备 Command 串行

在同一个专用测试设备和同一个 Revit 项目上，由监测程序近乎同时提交两个已批准的只读 Command。两个请求只允许由程序关联，不在报告中暴露 request ID 或设备身份。

通过标准：

- 两个请求都被接受或按服务合同进入排队；
- 同一设备同一软件不会同时进入 Revit 执行阶段；
- 两个请求最终分别进入正确终态；
- 第一个结果不会出现在第二个请求中，且不会发生状态串联；
- 任一请求失败时，另一个请求不会被错误标记为成功或永久卡住；
- 不同设备之间仍保持身份隔离。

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

本方案的非法输入测试不发送真实 AI Prompt。正常 AI → Command 监测只能使用专用测试账号、设备、Revit 项目和固定只读场景，并须取得业务方主动监测授权；不得使用真实用户数据或 Provider Key。

#### 6.5.4 固定黑盒监测程序及输出合同

正式持续监测由我方提供并维护固定入口或脚本，不要求第三方自行拼接 API 请求、选择 `conversation_id`、解析 SSE 字段、设置 Header、访问数据库或理解 Agent session。监测程序内部至少封装：

- AI → Command 固定只读用例；
- 唯一会话标识的生成、保存和后续历史查询；
- `/api/chat/stream` 的 SSE 读取、超时和断流处理；
- 计划阶段、只读 `run_command`、Command 成功终态、assistant 回复和正常终止的判定；
- `GET /api/conversations` 和 `GET /api/conversations/{conversation_id}/messages` 的恢复校验；
- `/revit-command-template.zip` 的下载、ZIP 完整性、固定文件名、大小和受控摘要校验。

每次执行只输出以下信息：

```text
监测名称：
结果：Pass / Fail / Not authorized / Deferred by design
UTC 时间：
请求编号：
失败阶段：入口 | AI 计划 | Command 执行 | SSE 终止 | 会话恢复 | 技能包下载 | 其他
脱敏摘要：
```

请求编号用于关联告警和报告，不是 Credential、Token、设备身份或内部对象 ID。脱敏摘要不得包含完整 Prompt、assistant 回复、Command 结果、Credential、Token、Provider Key、设备 ID、内部代理地址、数据库内容或完整 artifact hash。失败时必须指出首个失败阶段；超时、静默断流、错误后未收到终止、Command 未达成功终态和历史无法恢复均为 Fail，不得以 HTTP 200 单独判定 Pass。

业务方只需确认以下运行事项：是否覆盖入口/下载、Executor 在线与只读 Command、AI → Command 与会话恢复三类功能；是否允许专用测试身份执行定时主动监测；运行频率、连续失败阈值、维护窗口、报警接收人和报告形式。不得要求其选择协议字段或实现方式。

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
- AI → Command 主链路、SSE 正常结束和会话历史恢复均通过；
- 命令开发技能包能够下载、校验且非空；
- 用户能够理解失败提示并从断线中恢复；
- Revit 能够正常退出并再次启动；
- Agent 外部接口的成功、失败、断线和重连行为符合预期；
- 破坏性操作保持 fail-closed；
- 没有未解决的 P0 或 P1 问题；
- 测试证据完整；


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
2.0.6 安装与版本身份：Pass / Fail
客户端安装与连接：Pass / Fail
用户只读链路：Pass / Fail
AI → Command 主链路：Pass / Fail /
SSE 正常结束与错误终止：Pass / Fail
会话历史恢复：Pass / Fail /
命令开发技能包下载与校验：Pass / Fail
错误与断线恢复：Pass / Fail
同设备 Command 串行：Pass / Fail
正常退出与再次启动：Pass / Fail
Agent 外部接口：Pass / Fail

P0 问题：
P1 问题：
P2/P3 问题：

最终结论：
是否具备切入正式流量的基础：是 / 否
```
