# Revit Executor 系统测试与切流后验收方案



> 当前客户端：Revit 2019 / Executor `2.0.12` / production
>
> 状态更新时间：2026-09-29（Asia/Shanghai）
>
> 当前状态：本方案仍是正式接口、限制和切流标准；项目本机 Runner、证据服务和 43121 状态门户已实现并可验证。当前门户最近一批覆盖 8/8 项，但总体为 `ATTENTION`，AI 会话仍需关注。认证浏览器摘要最近一次观测为 `Pass`，但这只证明固定认证监测合同，不等于 Revit、业务 Oracle 或完整切流 PASS。真实服务器、Revit/Executor、WebSocket、只读 Command 和业务正确性仍须按本方案的独立轨道，以新的唯一证据记录确认。
>

## 1. 目标与通过原则

本方案验证测试人员能够从正式入口完成：

```text
访问和下载
→ 未登录门禁
→ SSO 登录
→ Floating 主界面
→ 固定安全 AI 对话
→ 会话恢复
→ 可选的 Revit Executor 安装和连接
→ 可选的固定只读 Command
→ Session/网络中断后的正确提示与恢复
```


## 2. 当前正式测试基线

### 2.1 网络拓扑

```text
测试人员 Windows 电脑或外部监测节点
    |
    v
XZA 入口主机（XZA000766616）
10.30.1.57:80
    |
    v
Formal Ubuntu Entry/Nginx
192.168.198.10:80
    ├── /、/floating.html、/health/、/ws/ → Gateway
    └── /api/                            → Agent Runtime
        → Coordinator / PostgreSQL / Redis
```

唯一 canonical 外部入口：

```text
http://xza000766616.lhwork.net
```

Executor WebSocket：

```text
ws://xza000766616.lhwork.net/ws/executor/
```

不得把以下地址写入客户端或正式监测配置：

- 短主机名；
- `10.30.1.57`；
- `192.168.198.10`；
- 历史 `:18000`；
- `localhost`；
- 其他临时代理地址。

只有 Entry 发布 `192.168.198.10:80`；宿主机不发布 `:18000`。

### 2.2 客户端与内置能力

```text
Autodesk Revit：2019
Executor：2.0.12
更新通道：production
内置 Addin：9
内置 Command：66
```

运行中工作站可能存在额外合法能力，因此在线/已注册总数可以高于 66；不得把运行时额外能力写回不可变安装包基线。实际内置能力少于 9/66 时判定失败。

### 2.3 批准的不可变产物

Setup：

```text
GET /downloads/revit/2.0.12/CopilotForDesign-Setup.exe
GET /downloads/revit/production/2.0.12/CopilotForDesign-Setup.exe
size:   805376
sha256: 7ed91951e7461b068c2a3a705dec45e3927d94cacdc19e3a5e3c9bef7a9911b4
```

Update：

```text
GET /downloads/revit/updates/production/2.0.12/CopilotForDesign-Update.zip
size:   793168
sha256: 33786ab5d28517261e119d73b27ea991080e499920d5b2a8c6f814c52f6f055d
```

Revit 命令开发技能包：

```text
GET /revit-command-template.zip
size:   20160
sha256: 8e640d66baca2fe0df80bae01f87994d0e5840fc857611bc3077820d61714a7b
```

固定下载路由的制品响应以 GET 为正式下载入口。其他方法由正式服务按具体路由和方法执行安全边界：HEAD/OPTIONS 等读方法可返回正式服务认可的探测响应，POST/PUT/PATCH/DELETE 等写方法不得被当作写入或更新入口；监测不再要求所有非 GET 统一返回 `405` 或 `Allow: GET`。Legacy `/static/revit-command-template.zip` 必须返回 404。

当前 SFX 未签名，只批准公司内网小范围使用。SmartScreen 或安全软件提示不能通过关闭安全软件、放宽 ACL 或跳过摘要校验解决。

AutoCAD 当前安装器为 `1.0.9`，执行器为 `1.0.2`，正式通道为 `production`：

```text
GET /downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe
size:   778240
sha256: b8fbce84cf6e743777500733eb7e9490a0bf3246de6c0a48ed6606a6138e50f0

GET /downloads/autocad/updates/production/1.0.9/CopilotForDesign.AutoCAD-Update.zip
size:   768122
sha256: e7a8ae8081f72addfb11e669dc618898ab02fe5fabfe8161cf5b93b55688bc83
```

### 2.4 历史不可变产物与已声明重定向

历史 Revit Setup 使用 `/downloads/revit/{version}/CopilotForDesign-Setup.exe`，Update 使用 `/downloads/revit/updates/production/{version}/CopilotForDesign-Update.zip`。下表 URL 必须返回 `200` 并永久保持批准字节，不得用当前版本覆盖旧路径；历史基线不随当前 `expected_*` 配置更新。

| Revit 版本 | Setup 大小 / 批准 SHA-256 | Update 大小 / 批准 SHA-256 |
| --- | --- | --- |
| 2.0.11 | 804864 / `f7c14e8dd32a07ffa3f7196040f0a015a2f73ad056a03d6eeff4bf0412f4e4cb` | 792917 / `7a7a7ebb62817d54370ea4915803ce23501db44b0f01f102821cb098489e5e08` |
| 2.0.10 | 798720 / `2061f06673f6c2985e2f515db1abc38292b7091052a4152ff335d75b98dfa21c` | 786633 / `2858b393349b870c521181e4dbf71beae6b695dcd582adc8fb959e2989441d42` |
| 2.0.9 | 797184 / `be90ba9e22829dfc77178b6e70f87a9b3c90ed7d42c4bb1fb0dbdb60b8174213` | 785862 / `d8601ecffc21a31f08ca1dfe3bde7a13ba88ecce7e8411bcc4a6b1a23b54536a` |
| 2.0.8 | 797184 / `5aa4de3bfe6587ad6fbc2a628aa4077a9efd7e919c9f3f3672dbcd9013bb0a44` | 785811 / `517ae2026d18cf2d707ab69f977803a9ce0f68cabe2d5f1de57936c0d6a1d2c2` |
| 2.0.7 | 795648 / `d32c6b107c4fc7689f300822ef412117f1c56c41dce21f0f1f331c76079613d1` | 784141 / `5bfe83640647032cec13e972a9bf784c6bdbf05db0b3b1657d4b43b368e2bf2c` |
| 2.0.6 | 795648 / `4ba4c4ffc13b01c781e088e9430d43b0c940a6ae1b789eef42cc54b1e6c2f0bd` | 784114 / `4dd030a816b65b2a0b8a7ab3fcd0cb1bab79921a5b4039385655e9dc364bbd36` |

AutoCAD 历史 `/downloads/autocad/1.0.6/CopilotForDesign-AutoCAD-Setup.exe` 同样为不可变 `200` 产物：大小 `775680`，批准 SHA-256 为 `4708a3337ae41e79d3808a8d62a0da619770a9f00d22999d5b6c69bb93da0b54`。

只有 `/downloads/autocad/1.0.3/CopilotForDesign-AutoCAD-Setup.exe` 和 `/downloads/autocad/1.0.5/CopilotForDesign-AutoCAD-Setup.exe` 是有意的 `302`：必须指向同一 canonical authority 下 §2.3 当前 AutoCAD Setup，不得指向其他主机、端口、产品或携带身份/查询串。监测只核对目的地布尔结论，不跟随重定向、不保存 `Location`。这些 URL 的非 GET 请求同样按方法和路由执行安全边界；若返回重定向，目的地必须仍是批准入口。

### 2.5 当前发布的可见变化与分轨边界

本节按所有者提供的 `external-blackbox-contract-sync.md` 同步当前外部契约。附件是契约输入，不是修改服务器、安装客户端、扩展 Command 或公开原始响应的独立授权。

| 变化 | 监测或验收规则 |
| --- | --- |
| Revit 2.0.11 → 2.0.12，AutoCAD 安装器 1.0.6 → 1.0.9 | 两个执行器应同批升级；当前产物 metadata 按 §2.3 维护，历史产物按 §2.4 固定 |
| 共用设备身份 | 本次迁移会重新生成 `%LOCALAPPDATA%\CopilotForDesign\device_id.txt` 并要求本人重新登录一次；旧 `DEV-XXXXXXXX` 不继续有效。不得把批准的一次迁移判成身份异常，也不得复制旧身份规避登录 |
| 更新默认提权 | 一次 Windows UAC 提示属预期；本人取消时应以可读错误中止并保留可用旧版本，不得绕过提权或仅因出现提示判失败 |
| 客户端共享 WebView2 | 新路径为 `%LOCALAPPDATA%\CopilotForDesign\WebView2`，旧 `Revit\WebView2` 不再是客户端基线；普通黑盒监测的独立持久 Profile 不变 |
| 平台托管 Provider | Floating 的 JEZ-AI / DeepSeek 选择项及只读当前模型展示合法；要求手工输入 Key、模型名或服务器地址仍失败 |
| 兼容/适配命令 | `/api/commands/execute` 的 `200 + wait=false + status=dispatched` 仅代表派发，不改变已注册固定只读 Command 的结构化完成判据，也不新增自动执行授权 |
| AutoCAD 图层容错 | 成功响应可带 `partial=true` / `skipped_count`；不能仅因 partial 判失败，仍须人工比对成功部分与跳过原因。本仓库不新增 AutoCAD Command |
| 用户自有插件 | 更新后应保留导入插件和 `User` 状态；仍在目录内不是异常，真实安装/更新后需独立复核 |

AutoCAD 的 `supported_autocad` 仍为 2019–2024 声明范围，不等于该矩阵已现场通过。公开入口、API 前缀、WebSocket 路径、技能包及固定 `GetCurrentDocumentInfoCommand` 行为保持原契约。

## 3. 测试身份与临时 SSO 方案

### 3.1 当前临时决策

持久化机器监测身份尚未实现。当前外部黑盒测试允许：

```text
测试人员本人公司 SSO 身份
+ 独立持久浏览器 Profile
+ 首次人工登录
+ 后续复用 Django Session
```

暂不要求专用 Synthetic Account。

### 3.2 使用本人身份产生的数据

测试人员首次登录后，系统可能建立并保留：

- 本人的 Copilot Account；
- 当前测试浏览器或 Revit 设备的 AccountDevice 使用关联；
- 测试 Conversation 和会话历史；
- Agent `(account_id, device_id)` 范围的数据；
- AI 调用状态和 Token 用量记录；
- 登录、退出和受保护接口调用的安全审计信息。

当前 Conversation、Agent、Memory、private Skills 和用户文件至少按 `(account_id, device_id)` 隔离。即使使用同一个本人账号，另一个浏览器 Profile 或另一台设备也不保证看到本轮测试会话；会话恢复必须在原测试 Profile 中验证。

`/auth/logout` 只清除当前 Copilot Django Session，不会删除上述数据，也不保证退出 Identity Server。

### 3.3 身份和数据安全要求

- 不导出或共享浏览器 Cookie、Session、Profile 或 Playwright `storageState`；
- 不在报告中记录姓名、邮箱、Identity Provider subject、raw device ID 或完整 `/api/me`；
- 不输入真实项目、客户、员工、图纸、合同或其他敏感内容；
- 不在同一个浏览器 Profile 中切换成其他人员账号；
- 测试人员使用独立 Profile，后续每轮复用，不持续创建新设备上下文。

## 4. 测试记录与分级

每项测试记录：

- 测试编号；
- 测试时间；
- Windows、浏览器和可选 Revit 版本；
- 测试入口；
- 预期结果；
- 实际结果的脱敏摘要；
- `Pass / Fail / Re-authentication required / Not configured / Not authorized / Deferred by design`；
- 首个失败阶段；
- 是否阻塞后续测试。


问题等级：

- **P0**：认证绕过、账户/设备身份混用、错误设备执行、Credential/Token 泄漏、破坏性误执行；
- **P1**：无法登录、无法安装、核心链路失败、结果错误、无法恢复或无法正常退出；
- **P2**：非核心功能失败，但主要测试可继续；
- **P3**：文案、界面或体验问题。

## 5. 外部测试人员最短操作流程

### 5.1 前置条件

浏览器测试至少需要：

- Windows 64 位；
- 最新 Microsoft Edge 或 Google Chrome；
- 公司内网访问；
- 可以访问：
  - `http://xza000766616.lhwork.net`；
  - `https://account.youngala.com`；


### 5.2 创建独立浏览器 Profile

建议在 Edge 中：

1. 点击右上角头像；
2. 选择“添加配置文件”；
3. 建立不启用浏览器同步的本地 Profile；
4. 命名为 `Copilot Monitor Temporary`；
5. 后续测试始终使用该 Profile；
6. 不使用 InPrivate/无痕模式；
7. 不启用“退出时清除 Cookie 和站点数据”。

也可以用独立目录启动 Edge：

```powershell
& "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe" `
  --user-data-dir="$env:LOCALAPPDATA\CopilotForDesignMonitor\EdgeProfile" `
  "http://xza000766616.lhwork.net/floating.html"
```

Profile 包含登录 Session，必须按登录凭据保护，不得上传、压缩分享、提交 Git 或附加到报告。

### 5.3 验证未登录门禁

使用新建的独立 Profile 打开：

```text
http://xza000766616.lhwork.net/floating.html
```

预期只显示：

```text
Copilot for Design
请先使用统一账号登录，登录后才能使用设计助手功能。
使用 SSO 登录
```

未登录时不得显示聊天、Skills、Commands、账户数据或其他受保护业务内容。若未登录直接进入主界面，立即停止并按 P0 报告。

### 5.4 使用本人 SSO 身份登录

1. 点击“使用 SSO 登录”；
2. 确认进入 `https://account.youngala.com`；
3. 使用测试人员本人账号完成密码、MFA 或其他认证；
4. 等待自动返回 `http://xza000766616.lhwork.net/floating.html`；
5. 确认出现聊天输入框、技能、命令、设置和服务器状态。

预期链路：

```text
/auth/login
→ OIDC Authorization Code + PKCE S256
→ Identity Server
→ /auth/callback
→ Django Session
→ /api/me
→ authenticated Floating
```

登录失败时不连续反复提交，不手工构造 callback，不复制其他浏览器 Cookie。记录首个失败阶段后停止受保护测试。

### 5.5 检查当前 Session

最简单的判断是 Floating 直接进入产品主界面。

可选地，在同一 Profile 的新标签页访问：

```text
http://xza000766616.lhwork.net/api/me
```

预期：

```text
HTTP 200
认证状态为 true
账户信息存在
设备信息存在
```

只允许报告：

```text
authenticated=true
account_present=true
device_present=true
```

不得截图、复制或保存完整响应。检查后关闭该标签页。

### 5.6 固定安全 AI 对话

新建对话并发送：

```text
请用一句话说明你可以为设计师提供哪些帮助。本次只进行文字回答，不调用任何设计软件命令。
```

通过标准：

- 请求成功提交；
- 页面出现回复过程；
- 最终有非空文字；
- 收到正常结束，页面不永久加载；
- 不要求用户选择 Provider、Model 或填写 API Key；
- 未调用设计软件 Command；
- 失败时有明确提示且不泄露内部信息。

该请求会产生真实产品 AI 调用和本人账户下的用量记录，但不得使用真实业务内容。

### 5.7 会话恢复

1. 打开历史会话；
2. 找到刚才的测试会话；
3. 重新打开；
4. 确认 user 消息和 assistant 回复存在；
5. 刷新 Floating；
6. 再次确认会话可以打开且不被错误显示为进行中。

报告只记录是否成功，不记录完整消息或内部会话标识。当前不要求同一账号在另一浏览器 Profile 或另一台设备看到本会话。

### 5.8 Session 失效与重新认证

出现以下任一情况时：

```text
重新显示“使用 SSO 登录”
/api/me 返回 401
统一认证后未返回产品页面
登录检查超时
```

本轮标记：

```text
Re-authentication required
```

停止受保护测试，由测试人员本人在原浏览器 Profile 中重新登录。不得自动创建新 Profile、改用他人账号或从其他浏览器复制 Cookie。

### 5.9 临时退出

只有明确测试退出时，才在当前 Profile 访问：

```text
http://xza000766616.lhwork.net/auth/logout
```

预期：

```text
Copilot Session 清除
→ 返回 Floating 登录门禁
→ /api/me 返回 401
```

该操作不保证退出 Identity Server；再次点击 SSO 登录时可能自动登录回本人账号。退出不会删除账户、会话、用量或 AccountDevice 关联。

## 6. Revit Executor 黑盒实操

本节只有在测试方具备批准的 Revit 2019 环境时执行。没有 Revit 环境时统一标记 `Not configured`，不能据此判定 SSO、Floating 或 AI 失败。

普通 Edge/Chrome 监测 Profile 与 Revit 内嵌 Floating 的 WebView2 Profile 是两个独立设备上下文。浏览器登录不会自动继承或控制 Revit Executor。要验证 AI → Revit，必须在 Revit Floating 中完成本人 SSO 登录并从该界面发起，

### 6.1 下载和安装

1. 从 canonical 入口下载 Setup；
2. 核对文件名、大小和批准摘要；

通过标准：

- 安装程序显示 2.0.12；
- 安装完成提示明确；
- 不需要手工复制 DLL、Credential 或 device identity；
- 安装失败时 fail closed 并恢复旧版本；
- 不留下 `Revit.installing-*` 半安装目录；
- 按 §2.5 处理本次批准的一次设备身份/Profile 迁移及重新登录；迁移以外不得无故重建身份、重复 enrollment 或覆盖凭据、会话与用户数据；
- 用户导入插件、`User` 状态和用户文件在安装/更新后保留；
- Stable 独立安装不被覆盖。

如果安装失败，只保留最新 `%LOCALAPPDATA%\CopilotForDesign\RevitInstallerLogs\install-*.log`，不要连续重试、关闭安全软件、降低 ACL 或手工替换 DLL。

### 6.2 首次启动、SSO 和连接

1. 启动 Revit 2019；
2. 打开非生产测试项目；
3. 打开 Copilot Floating；
4. 在 Floating 使用测试人员本人 SSO 身份登录；
5. 等待 Executor 自动 enrollment 和 WebSocket 连接；
6. 打开“设置 → 关于”；
7. 检查 Revit、Executor 版本、已加载插件和在线 Command 摘要；
8. 打开 Commands 面板检查分组。

通过标准：

- Revit 正常启动；
- Floating 使用 `%LOCALAPPDATA%\CopilotForDesign\WebView2` persistent Profile；该路径不替换普通黑盒监测的原 Profile；
- 本次批准迁移后重新登录一次，随后再次打开 Floating 不要求无故重复登录；
- HTTP 为 `http://xza000766616.lhwork.net`；
- WebSocket 为 `ws://xza000766616.lhwork.net/ws/executor/`；
- Executor 2.0.12 online；
- WebSocket connected 且 Authority granted；
- 内置能力至少为 9/66；
- Settings、Commands 和服务端状态一致；
- 用户不需要输入服务器地址、Credential、device ID 或个人 AI Key；平台托管 Provider 选择和只读模型展示不算手工凭据输入。

### 6.3 固定安全只读 Command

推荐：

```text
GetCurrentDocumentInfoCommand
```

1. 从 Commands 面板打开；
2. 使用合法参数执行；
3. 观察提交、执行和完成状态；
4. 核对结果与当前测试项目相符；
5. 刷新或重新打开结果区域。

通过标准：

- 最终状态为 completed；
- 结果为可理解的结构化信息；
- 不出现空白成功或 `[Object Object]`；
- 不修改项目；
- 刷新后结果不退回 running；
- 不出现另一个设备或请求的结果。

禁止执行删除、保存、关闭文档、覆盖、移动或其他修改模型的 Command。

### 6.4 AI → Command 核心功能监测

只有满足以下条件时执行：

- 测试人员已使用本人 SSO 身份登录；
- 测试从 Revit Floating 的已认证 WebView2 上下文发起，
- 批准的 Revit 2019 测试环境和非生产项目已打开；
- Executor online 且 Authority granted；
- 业务方已授权主动 AI → Command 监测；
- 用例只包含预先批准的只读 Command。

监测程序应完成：

1. 为本轮生成独立 Conversation；
2. 发送固定的安全测试请求；
3. 监听 SSE 直到正常终止；
4. 判断 AI 是否进入计划和工具调用阶段；
5. 判断是否按批准用例调用预期的两个只读 Command；
6. 判断两个 Command 是否分别进入成功终态；
7. 判断是否返回非空 assistant 文字；
8. 判断是否收到 `done` 或产品约定的正常 terminal；
9. 重新打开本次 Conversation，检查消息、工具调用和结果摘要可以恢复。

通过标准：

- SSE 请求正常建立；
- 预期两个只读调用均实际完成，不以“计划调用”代替执行结果；
- 不出现未授权或破坏性 Command；
- assistant 回复非空；
- 有明确正常终止，不静默断流或无限等待；
- 刷新后结果不从 completed 退回 running；
- 历史会话能够恢复；
- 报告不保存完整 Prompt、回复或 Command 结果。


### 6.5 同一设备 Command 串行

在同一批准的测试设备、同一 Revit 实例和同一非生产项目上，由认证后的监测程序近乎同时提交两个批准的只读 Command。

通过标准：

- 两个请求分别被接受或排队；
- 同一 `(device, software)` 不会有两个 Command 同时进入 Revit 执行阶段；
- 两个请求分别进入正确终态；
- 第一个结果不会进入第二个请求；
- 一个请求失败时，另一个不会被错误标记为成功或永久卡住；
- 报告不输出 request ID、device ID 或完整结果。



### 6.6 错误输入和 SSE 终止

仅在批准的只读范围内测试：

- 缺少必要参数；
- 参数类型错误；
- Executor 离线时提交；
- 不存在或未注册的 Command；
- chat 请求为空或 JSON 非法；
- SSE 中途返回业务错误。

通过标准：

- 非法请求被明确拒绝，不进入 Revit；
- 错误不会显示为成功；
- SSE 在错误事件和正常清理后结束，不无限等待；
- 不泄露内部堆栈、Credential、Token、完整 Prompt 或敏感路径；
- 测试人员可以返回正常页面继续使用。

外部平台必须在真实浏览器 Session 中执行受保护错误场景；不能用未认证 401 代替参数和 SSE 错误测试。

### 6.7 结果与会话恢复

完成批准的只读操作后：

1. 在监测程序内部关联本轮请求，不把内部 ID 写入报告；
2. 刷新 Floating；
3. 重新打开本轮 Conversation 或结果区域；
4. 临时断开并恢复 Client 页面连接；
5. 确认 completed 不退回 running；
6. 确认失败、超时和成功保持各自真实终态；
7. 确认结果持久化失败不会被伪装成 completed。

### 6.8 断线与恢复


1. 记录在线状态；
2. 中断客户端网络或正常关闭 Revit；
3. 确认 Floating 显示离线；
4. 恢复网络并重新启动 Revit；
5. 等待自动重连；
6. 确认 Executor online、Authority granted 和 Commands 恢复。

### 6.9 正常退出和再次启动

1. 正常关闭 Revit；
2. 确认无残留 Revit 进程；
3. 再次启动 Revit；
4. 打开 Floating；
5. 确认身份、Session 和 Executor 自动恢复；
6. 最终正常关闭。



## 7. 公开入口和下载监测

本节无需登录，可以用 `curl.exe` 自动执行。

```powershell
$BASE = "http://xza000766616.lhwork.net"
```

### 7.1 页面和健康

```powershell
curl.exe --noproxy "*" -sS -o NUL -w "landing=%{http_code}`n" "$BASE/"
curl.exe --noproxy "*" -sS -o NUL -w "floating=%{http_code}`n" "$BASE/floating.html"
curl.exe --noproxy "*" -sS -o NUL -w "live=%{http_code}`n" "$BASE/health/live"
curl.exe --noproxy "*" -sS -o NUL -w "ready=%{http_code}`n" "$BASE/health/ready"
```

预期全部为 HTTP 200。`/floating.html` 还必须带 no-store/no-cache 边界，避免 WebView2 复用旧入口。

### 7.2 Setup 和 Update

```powershell
$SETUP = "$BASE/downloads/revit/2.0.12/CopilotForDesign-Setup.exe"
$UPDATE = "$BASE/downloads/revit/updates/production/2.0.12/CopilotForDesign-Update.zip"

curl.exe --noproxy "*" -sS -o "$env:TEMP\CopilotForDesign-Setup.exe" "$SETUP"
curl.exe --noproxy "*" -sS -o "$env:TEMP\CopilotForDesign-Update.zip" "$UPDATE"

Get-FileHash "$env:TEMP\CopilotForDesign-Setup.exe" -Algorithm SHA256
Get-FileHash "$env:TEMP\CopilotForDesign-Update.zip" -Algorithm SHA256
```

大小与 SHA-256 必须和第 2.3 节一致。测试结束后只删除本轮临时下载，不删除正式安装或用户数据。

AutoCAD 更新信息使用固定 `/api/update/check?software=autocad&current_version={version}&channel=production`：`1.0.6` 必须发现 §2.3 的 `1.0.9`；`1.0.9` 不需更新；`1.0.10` 不得降级。返回的产品、通道、最新版本必须隔离于 Revit；升级 URL、大小和摘要与批准的 AutoCAD Update 一致。旧 `1.0.1` 冻结通道不能继续作为当前无更新判据。

### 7.3 方法和未知路径拒绝

对 §2.3 / §2.4 登记的 Revit、AutoCAD 当前/历史产物、兼容 Setup 和两个已声明重定向链接执行 HEAD、POST、PUT、PATCH、DELETE、OPTIONS。非 GET 结果按具体路由和方法判断：HEAD/OPTIONS 可是正式服务认可的成功或受控重定向，写方法必须被客户端错误或等价安全边界拒绝；不再要求统一 `HTTP 405` 或 `Allow: GET`。监测仍校验状态、读/写方法边界、响应是否截断和重定向目的地。

未知版本、未知文件、相似路径和 legacy static alias 必须返回 404，不得目录浏览或返回任意宿主机文件。

### 7.4 命令开发技能包

下载 `/revit-command-template.zip` 并核对：

- HTTP 200；
- `application/zip`；
- 固定文件名；
- 第 2.3 节大小和摘要；
- ZIP 可以读取；
- 响应含安全头；
- 非 GET 请求符合对应路由的读/写方法安全边界；
- `/static/revit-command-template.zip` 返回 404。


## 8. 外部自动化平台的当前登录方式

### 8.1 必须使用 persistent browser context

外部平台不能只用无状态 HTTP 客户端调用受保护 API。当前临时实现必须复用测试人员人工登录后的持久浏览器 Profile。

Playwright 示例：

```javascript
import { chromium } from 'playwright';

const profileDir = process.env.CFD_MONITOR_PROFILE_DIR;
if (!profileDir) throw new Error('CFD_MONITOR_PROFILE_DIR is required');

const context = await chromium.launchPersistentContext(
  profileDir,
  { channel: 'msedge', headless: true }
);

const page = context.pages()[0] || await context.newPage();
await page.goto('http://xza000766616.lhwork.net/floating.html', {
  waitUntil: 'domcontentloaded'
});
```

首次登录时使用 `headless: false`，由测试人员本人完成认证；后续可以使用 `headless: true`，

### 8.2 登录状态判定

监测程序先检查登录按钮或在当前页面上下文调用 `/api/me`：

```javascript
const auth = await page.evaluate(async () => {
  const response = await fetch('/api/me', {
    credentials: 'same-origin',
    headers: { 'X-CFD-Client': 'black-box-monitor' }
  });

  if (response.status === 401) {
    return { ok: false, reauthenticationRequired: true };
  }
  if (!response.ok) {
    return { ok: false, status: response.status };
  }

  const data = await response.json();
  return {
    ok: data?.authenticated === true,
    accountPresent: Boolean(data?.account),
    devicePresent: typeof data?.device_id === 'string' && data.device_id.length > 0
  };
});
```

只输出布尔结果和 HTTP 状态，不输出原始响应。若 `reauthenticationRequired=true`，停止后续受保护测试并通知本人重新登录。



## 9. 受保护接口和协议边界

### 9.1 认证要求

增加 SSO 后，旧的“只传 `X-Device-MAC` 再用 curl 调受保护 API”不再是合法黑盒测试。受保护请求必须携带由真实 OIDC 登录建立的 Django Session。

未认证调用以下能力应返回 401 或明确认证拒绝：

- `/api/me`；
- Agent state/action；
- status/capabilities；
- Conversations；
- chat stream；
- Command execute；
- Skills、插件和其他保护能力。

`X-Device-MAC` 只能表达设备上下文，不能替代 Account Session。

### 9.2 WebSocket

WebSocket 测试分两层：

1. TCP/HTTP upgrade 可达：入口能返回 101；
2. 协议认证和 Authority：必须由批准的真实 Executor 或 Client 完成。

只验证 101 不能证明身份认证、Command Registry、Authority 或执行路径成功。不得手写、复制或复用生产 Credential 来模拟 Executor。

### 9.3 Enrollment 不是探针

禁止外部监测主动调用：

```text
POST /api/executor/enroll
```

该接口会写 Credential Registry。真实 Revit Executor 首次启动或恢复时自行调用；监测方只能观察最终外部行为和脱敏状态。

## 10. 已知路由故障判定：Entry stale Docker DNS

曾出现以下真实症状：

```text
健康检查全部 200
无 502
Revit 本地插件和配置正常
/api/executor/enroll 持续返回 503
Floating 看不到 Executor
```

根因是 Entry/Nginx worker 缓存旧 `agent-runtime` Docker IP，旧 IP 被重新分配给 Gateway，导致 `/api/` 静默落到错误服务。Gateway registry 按设计为只读，因此 enrollment 写临时文件时返回 503。

诊断规则：

- 不以“没有 502”排除错误路由；
- 磁盘 `nginx.conf` 和 `nginx -T` 不能证明运行中 worker 的 cached peer 正确；
- 结合 Entry、Gateway、Agent Runtime 的脱敏 access 轨迹确认请求落点；
- 不把 Gateway registry 改为可写；
- 不改 owner/mode 掩盖路由问题；
- 不主动提交模拟 enrollment；
- 只要 recreate 任一 Entry upstream，upstream 稳定后必须 reload/restart Entry。

该次（2026-09-07）真实恢复仅 restart Entry。随后真实客户端按其连接恢复机制重新建立连接，enrollment 返回 200，Executor WebSocket connected，Authority granted，DeviceSession 和 CommandCapabilities 恢复在线。

## 11. 历史真实验收基线（截至 2026-09-07）

本节保留 2026-09-07 的现场记录，作为历史基线和方案背景；它不自动代表 2026-09-21 的当前状态，也不能替代新的唯一 `run_id`、认证摘要或现场验收证据。

截至 2026-09-07 已确认：

- Ubuntu Production exact `8eb9a85` detached clean；
- 五个主要服务 healthy，Coordinator running；
- direct/physical/FQDN live、ready、landing 全部 200；
- Executor/Client WebSocket 入口 6/6 返回 101；
- 只有 Entry 发布 `192.168.198.10:80`，`:18000` 未发布；
- Setup/Update 在 checkout、镜像、容器和三种入口的大小与 SHA-256 一致；
- Setup 在目标 Windows/Revit 2019 工作站安装成功；
- `Main.dll` FileVersion `2.0.11.0`；
- 用户级 Revit 2019 manifest 指向正式安装根；
- canonical HTTP/WS 配置正确；
- 设备身份、Credential 和 WebView2 Profile 保留；
- 9 个内置 Addin、66 个内置 Command 成功扫描；
- 真实 enrollment 成功；
- Executor channel connected；
- Target Executor authority granted；
- 服务端观察到 DeviceSession online 和 CommandCapabilities online/registered；
- 用户确认 Floating、Commands 和整体状态正常；
- SSO → Session → `/api/me` → Agent → JEZ-AI Gateway → Conversation 的真实链路已通过。

当前工作站当时在线/已注册 Command 总数为 67，其中可能包含额外运行时能力；发布包内置基线仍为 9/66。



## 12. 测试顺序



1. **公开入口**：Landing、Floating shell、health、下载；
2. **未登录门禁**：未认证不能进入受保护能力；
3. **本人 SSO 登录**：授权、callback、Session、`/api/me`；
4. **浏览器业务链路**：Floating、固定文字 AI、正常结束、会话恢复；
5. **Session 恢复**：Profile 复用、失效提示、人工重新认证；
6. **可选 Revit 安装**：Setup、manifest、Main.dll、配置；
7. **可选 Executor 链路**：enrollment、WebSocket、Authority、Registry；
8. **可选只读 Command**：执行、结果、刷新；
9. **可选 AI → Command**：两个固定只读调用、SSE 终止、会话恢复；
10. **可选串行与异常恢复**：同设备串行、错误终止、断线、重连、再次启动；
11. **切流复核**：问题关闭、证据归档和直接授权。

未配置 Revit 环境时，第 6～10 项标记 `Not configured`，不影响对 SSO、Floating 和文字 AI 的独立结论。

## 13. 切流与切流后复核通过标准

当前版本正式服务器已完成切流。本节标准保留用于切流后的完整业务验收，以及后续版本或重大变更的切流复核。

切流或切流后完整复核至少满足：

- 新用户可以从 canonical 入口完成下载、安装、登录、启动和连接；
- 未登录门禁和受保护接口认证符合预期；
- 测试人员本人 SSO 临时流程至少完成一轮；
- 固定安全 AI 对话有回复且正常结束；
- 会话可以重新打开；
- 已配置 Revit 环境时，至少一个批准的只读 Command 完成并正确显示；
- 获得主动监测授权时，AI → Command 的两个固定只读调用、SSE 正常结束和会话恢复通过；
- 获得串行测试授权时，同一设备的两个只读 Command 不并发进入 Revit 且结果不串联；
- Executor 断线与恢复不需要删除身份或重装；
- 破坏性操作保持 fail closed；
- 固定下载和技能包合同通过；
- 没有未解决 P0/P1；



## 14. 测试结论模板

```text
监测名称：Copilot for Design 外部黑盒监测
测试时间：
测试人员：仅记录内部授权编号
浏览器/Revit 版本：
正式入口：http://xza000766616.lhwork.net

公开入口和健康：Pass / Fail
固定下载和摘要：Pass / Fail
未登录门禁：Pass / Fail / Not tested
本人 SSO 登录：Pass / Fail / Re-authentication required
Copilot Session：Pass / Fail
/api/me 脱敏判断：Pass / Fail
Floating 主界面：Pass / Fail
固定文字 AI：Pass / Fail / Not tested
SSE/回复正常结束：Pass / Fail / Not tested
会话恢复：Pass / Fail / Not tested
Revit 安装：Pass / Fail / Not configured
Executor 连接和 Authority：Pass / Fail / Not configured
Command Registry：Pass / Fail / Not configured
固定只读 Command：Pass / Fail / Not configured / Not authorized
AI → Command 主链路：Pass / Fail / Not configured / Not authorized
SSE 正常结束与错误终止：Pass / Fail / Not tested
同设备 Command 串行：Pass / Fail / Not configured / Not authorized
结果与会话恢复：Pass / Fail / Not tested
断线与恢复：Pass / Fail / Not configured


首个失败阶段：
P0：
P1：
P2/P3：
脱敏摘要：

最终结论：
是否具备进入下一阶段的基础：是 / 否
```
