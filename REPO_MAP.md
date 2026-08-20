# 代码仓库地图

## 1. 项目总览

项目根目录：

```text
C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox
```

这是一个独立的 Windows/.NET 8 ASP.NET Core 本机黑盒验证服务。运行入口是 `src/CFDServiceBlackbox/Program.cs`，本机 API 固定监听 `127.0.0.1:43120`。当前唯一登记场景是 `service.blackbox.foundation.v1`，它串行执行 P0-01～P0-08。

本项目不是 CFD ProofRunner、UIA Runner、Copilot Executor 或任意 HTTP 代理。它没有引用同级 `cfd-proof-runner` 的源码或项目；不执行 Command、AI、插件安装、浏览器自动化或 Revit 模型操作。默认配置 fail-closed，不满足授权门禁时不访问目标服务。

运行主链：

```text
本机调用者
  -> wwwroot 只读验证首页 / Program.cs Minimal API
  -> BlackboxRunManager
  -> BlackboxScenarioExecutor
  -> BlackboxCaseCatalog + HttpBlackboxTransport
  -> BlackboxResponseValidator
  -> BlackboxEvidenceStore
  -> result.json + events.jsonl + final.commit
```

## 2. 仓库结构

以下树已过滤 `bin/`、`obj/`、`runtime/` 等生成物：

```text
cfd-service-blackbox/
├─ AGENTS.md
├─ README.md
├─ REPO_MAP.md
├─ NEXT_SESSION_HANDOFF.md
├─ LICENSE
├─ CFDServiceBlackbox.sln
├─ global.json
├─ .editorconfig
├─ .gitattributes
├─ .gitignore
├─ Start-CFDServiceBlackbox.ps1
├─ blackbox.config.example.json
├─ Copilot本机服务第三方黑盒测试基础清单-v0.1(1).md
├─ docs/
│  └─ BLACKBOX.md
├─ wwwroot/
│  ├─ index.html
│  ├─ styles.css
│  └─ app.js
├─ src/
│  └─ CFDServiceBlackbox/
│     ├─ Program.cs
│     ├─ CFDServiceBlackbox.csproj
│     ├─ Configuration/BlackboxOptions.cs
│     ├─ Execution/
│     │  ├─ BlackboxCaseCatalog.cs
│     │  ├─ BlackboxResponseValidator.cs
│     │  ├─ BlackboxRunManager.cs
│     │  └─ BlackboxScenarioExecutor.cs
│     ├─ Models/BlackboxModels.cs
│     ├─ Security/BlackboxRedactor.cs
│     ├─ Storage/
│     │  ├─ BlackboxEvidenceStore.cs
│     │  └─ BlackboxPublicEvidencePathPolicy.cs
│     └─ Transport/BlackboxTransport.cs
└─ tests/
   └─ CFDServiceBlackbox.Tests/
      ├─ CFDServiceBlackbox.Tests.csproj
      ├─ BlackboxEvidenceAndRedactionTests.cs
      ├─ BlackboxExecutionTests.cs
      ├─ BlackboxOptionsTests.cs
      ├─ BlackboxPathPolicyTests.cs
      ├─ BlackboxResponseValidatorTests.cs
      ├─ BlackboxTransportTests.cs
      ├─ TestDoubles.cs
      └─ Usings.cs
```

`src/CFDServiceBlackbox/runtime/`、两个项目下的 `bin/` 和 `obj/` 是抽离时原样保留的本机生成物，不是源码。它们被 `.gitignore` 排除，不能提交、公开或当作当前现场 PASS。

## 3. 模块与依赖关系

```text
Program
├─ Configuration.BlackboxOptions
├─ Execution.BlackboxRunManager
│  ├─ Execution.BlackboxScenarioExecutor
│  │  ├─ Execution.BlackboxCaseCatalog
│  │  ├─ Transport.IBlackboxTransport
│  │  └─ Execution.BlackboxResponseValidator
│  └─ Storage.IBlackboxEvidenceStore
├─ Storage.BlackboxPublicEvidencePathPolicy
└─ Models.*
```

- `BlackboxOptions`：读取本机 JSON 配置，规范化监听地址，实施目标 allowlist、设备身份和 runtime 路径门禁。
- `wwwroot`：仓库根的只读验证首页源码；构建时复制到应用输出目录，只调用同源 GET API，不创建或取消运行。
- `BlackboxCaseCatalog`：唯一允许的请求目录，固定定义 P0-01～P0-08；外部 API 不能提交任意 URL、Header 或正文。
- `HttpBlackboxTransport`：构造固定目标请求，关闭重定向、Cookie、代理和自动重试，并限制响应大小和超时。
- `BlackboxResponseValidator`：把响应契约映射为 `PASSED/FAILED/INCONCLUSIVE` 等状态和脱敏断言摘要。
- `BlackboxScenarioExecutor`：检查门禁并串行执行八个 case，聚合步骤状态。
- `BlackboxRunManager`：管理单活动运行、取消、状态生命周期，并仅在最终证据提交成功后发布终态。
- `BlackboxEvidenceStore`：原子写入结果、追加事件、生成 SHA-256 marker、验证最终提交和隔离被篡改证据。
- `BlackboxRedactor`：掩码设备 query 和常见 secret 形态。
- `BlackboxModels`：集中定义 API DTO、运行状态、步骤、事件和证据模型。

生产项目使用 `Microsoft.NET.Sdk.Web` 和 .NET 8 共享框架，没有额外 `PackageReference`。测试项目引用生产项目，并依赖 `Microsoft.NET.Test.Sdk 17.11.1`、`xunit 2.9.2`、`xunit.runner.visualstudio 2.8.2`。

## 4. 关键文件索引

| 路径 | 用途 | 关键入口或符号 | 通常何时修改 | 注意事项 |
| --- | --- | --- | --- | --- |
| `src/CFDServiceBlackbox/Program.cs` | 进程入口、DI、API、证据静态路由 | `MapGet`、`MapPost`、`RunAsync` | 增加 API 或服务依赖 | 用当前工作目录决定配置和 runtime 根 |
| `wwwroot/` | 本机只读验证首页源码 | `index.html`、`app.js`、`styles.css` | 调整前期验证信息和样式 | 构建复制到输出 `wwwroot`；只读取同源 GET API，不新增执行入口或外部依赖 |
| `src/CFDServiceBlackbox/Configuration/BlackboxOptions.cs` | 配置和访问门禁 | `Load`、`HasFoundationAccess`、`TryParseApprovedTarget` | 配置契约或授权规则变化 | 默认目标必须保持为空且 fail-closed |
| `src/CFDServiceBlackbox/Execution/BlackboxCaseCatalog.cs` | P0-01～P0-08 固定目录 | `FoundationCases`、`Scenarios` | 已批准的需求契约变化 | 不得扩展成任意请求代理 |
| `src/CFDServiceBlackbox/Execution/BlackboxScenarioExecutor.cs` | 串行执行和步骤聚合 | `ExecuteAsync` | 生命周期或状态聚合变化 | 无自动重试；阻断时请求数必须为零 |
| `src/CFDServiceBlackbox/Execution/BlackboxResponseValidator.cs` | 响应断言 | `Validate` | 服务方响应契约明确更新 | P0-04 完整性字段仍为保守名称匹配 |
| `src/CFDServiceBlackbox/Execution/BlackboxRunManager.cs` | 单运行锁、取消、终态发布 | `StartAsync`、`CancelAsync`、`ExecuteLifecycleAsync` | 状态机变化 | 证据提交失败时不能释放成功终态 |
| `src/CFDServiceBlackbox/Transport/BlackboxTransport.cs` | 有界 HTTP 传输 | `SendAsync`、`TryBuildUri` | 请求策略变化 | 不保存完整正文或设备身份；无代理/跳转/Cookie |
| `src/CFDServiceBlackbox/Storage/BlackboxEvidenceStore.cs` | 证据和不可变提交 | `CommitFinalAsync`、`VerifyCommitAsync` | 证据 schema 变化 | marker 是本机一致性校验，不是签名 |
| `src/CFDServiceBlackbox/Storage/BlackboxPublicEvidencePathPolicy.cs` | 公开证据路径 allowlist | `IsAllowed` | 公共附件范围变化 | 只允许三种最终文件 |
| `src/CFDServiceBlackbox/Models/BlackboxModels.cs` | DTO、状态和事件模型 | `BlackboxRunState` | API/证据结构变化 | 必须同步测试和文档 |
| `Start-CFDServiceBlackbox.ps1` | Windows 安全启动 | 43120 listener 检查、Debug apphost 构建与根目录启动、ready 探测 | 启动方式变化 | 不用会改写 cwd 的 `dotnet run`；只停止自身启动且未 ready 的进程 |
| `blackbox.config.example.json` | 可审阅的安全配置示例 | 配置键全集 | 新增配置项 | 不是现场授权，不能填真实秘密后提交 |
| `docs/BLACKBOX.md` | Foundation 稳定契约 | P0 表、状态、证据、现场顺序 | 契约或安全边界变化 | 本地模拟结果不能替代现场结论 |
| `tests/CFDServiceBlackbox.Tests/` | 离线契约、安全和证据回归 | 六个测试类 | 每次源码变更 | 41/41 只证明离线自动测试 |

## 5. 如何运行

所有命令都从项目根执行：

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'
```

### 安装依赖

```powershell
dotnet restore .\CFDServiceBlackbox.sln
```

还原测试包时可能访问 NuGet。`global.json` 固定 SDK `8.0.423`；先用 `dotnet --version` 确认环境。

### 本地启动

先检查端口：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
.\Start-CFDServiceBlackbox.ps1 -StartupTimeoutSeconds 30
```

默认配置只允许本机查询状态，不访问目标：

```powershell
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
```

浏览器只读验证首页：

```text
http://127.0.0.1:43120/
```

### 构建

```powershell
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
```

### 测试

```powershell
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

只运行测试项目：

```powershell
dotnet test .\tests\CFDServiceBlackbox.Tests\CFDServiceBlackbox.Tests.csproj -c Release
```

### 停止与清理

当前没有独立停止脚本。停止前先读取监听 PID，再核对其可执行路径和命令行；只有确认属于本项目且由当前执行流启动，才可 `Stop-Process -Id <已确认PID>`。未知监听者不得终止。

默认不清理。`runtime/`、`bin/`、`obj/` 和历史证据均需保留。只有用户明确授权清理构建输出时，才在项目根执行作用域明确的：

```powershell
dotnet clean .\CFDServiceBlackbox.sln -c Release
```

该命令也不能作为删除 `runtime/` 的授权。

## 6. 配置与环境变量

实现没有读取环境变量。可选配置文件按以下顺序查找：

1. 启动工作目录下的 `blackbox.config.local.json`；
2. 应用基目录下的 `blackbox.config.local.json`。

支持的配置名：

- `server_url`
- `blackbox_enabled`
- `target_service_base_url`
- `test_device_id`
- `allow_executor_observation`
- `allow_command_tests`
- `allow_ai_tests`
- `allow_browser_tests`
- `expected_stable_version`
- `request_timeout_seconds`
- `agent_state_timeout_seconds`
- `max_response_bytes`
- `runtime_root`

`server_url` 只能规范化到固定 loopback 端口；目标地址必须精确命中源码 allowlist；设备身份必须非空、不超过 128 字符且不含控制字符；`runtime_root` 不能逃出启动内容根。配置变化后必须重启。

真实设备身份、Token、Key 和其他秘密不得写入 README、repo-map、日志、测试输出或受版本控制文件。`blackbox.config.local.json` 已被忽略。

## 7. 代码规范与约定

- `.editorconfig` 规定 UTF-8、LF、文件末尾换行和去除行尾空白；C# 使用 4 空格，项目/JSON/Markdown 使用 2 空格。
- `net8.0`、nullable 和 implicit usings 已启用。
- 依赖通过接口注入：`IBlackboxTransport` 和 `IBlackboxEvidenceStore` 便于离线替身测试。
- 固定状态和错误码使用大写英文；用户可见说明使用不包含现场原文的中文固定消息。
- 所有网络动作必须由 `BlackboxCaseCatalog` 生成，不能接受调用者拼装目标。
- 异常只保留稳定错误码和异常类型，不输出原始异常正文。
- 最终终态必须与 `final.commit`、结果 SHA 和事件 SHA 绑定；提交后证据不可变。
- 修改安全边界时同步生产代码、测试、`AGENTS.md`、`docs/BLACKBOX.md` 和本地图。
- 第一版优先使用标准库；引入第三方组件前要核对必要性、许可证、日志、重试、代理和数据外发行为。

## 8. 测试与质量证据

2026-08-20 抽离后当前验证：

| 层级 | 当前结果 | 能证明 | 不能证明 |
| --- | --- | --- | --- |
| `dotnet restore` | 成功 | 独立解决方案依赖可还原 | 目标服务可用 |
| Release build | 0 warning / 0 error | 当前独立源码可编译 | API 已现场启动 |
| xUnit 离线测试 | 41/41 通过 | 固定请求、门禁、响应断言、脱敏、路径和证据逻辑通过模拟回归 | 第三方服务契约或业务 PASS |
| 默认历史 run | 2 个 `BLOCKED / BLACKBOX_NOT_ENABLED`，`target_accessed=false` | 默认门禁确实阻断目标访问 | 目标服务在线或 P0 通过 |
| 现场 Foundation | 未执行 | 无 | 任何第三方服务业务结论 |

历史 run 位于 `src/CFDServiceBlackbox/runtime/blackbox-runs/runs/`。它们的路径说明旧运行使用过不同工作目录；今后优先通过根启动脚本，把配置和新证据稳定落在项目根语义下。

首页初版完成后，已通过根脚本在默认安全态启动服务：`GET /` 返回 200 HTML，`/api/status` 为 `READY / BLACKBOX_NOT_ENABLED`，目标访问与目标配置均为 false。该启动没有访问目标地址，也没有创建真实 Foundation 运行；编译成功、模拟测试和默认阻断必须与现场验收分开表述。

## 9. 当前 Git 与未完成工作

新目录已初始化独立 Git 仓库，默认分支是 `main`，本地 `main` 跟踪已发布的 `origin/main`。唯一批准远端是私有 `origin = https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。未经用户明确要求，不得新增或替换 remote、改为公开仓库、force-push、删除远端内容或创建对外发布。

抽离来源 `cfd-proof-runner` 仍有大量 UIA/chat 的既有未提交改动。此次只移动 Blackbox 白名单内容，并精确移除了原仓 `.gitignore`、`CFDProofRunner.sln`、`README.md`、`NEXT_SESSION_HANDOFF.md` 中的 Blackbox 嵌入；没有回退其他修改。原 ProofRunner 在拆分后重新通过完整质量门：Release 构建 0 warning / 0 error、170/170 .NET 测试、18/18 前端契约测试和启动器身份测试。

未完成工作：

- 决定是否增加分支保护、CI、Dependabot、CODEOWNERS 和私有仓库治理规则；
- 为 Blackbox 增加独立仓库卫生、专属质量门和启动器身份自动测试；
- 获得现场授权和合法专用测试设备身份后，执行一次可复盘 Foundation 运行；
- 服务方明确 P0-04 完整性字段 schema 后，替换当前保守字段名匹配。

## 10. 常见陷阱

- `Program.cs` 使用 `Directory.GetCurrentDirectory()`；从 `src/`、`bin/` 或其他 cwd 启动会改变配置与 runtime 落点。优先使用根启动脚本。
- 网页根固定为应用输出目录的 `wwwroot`，项目文件负责从仓库根复制页面源码；新增页面资源时需保持该内容规则有效。
- `Start-CFDServiceBlackbox.ps1` 先构建 Debug apphost，再以仓库根为工作目录直接启动；成功返回后服务进程仍在后台，不要忘记核对和善后本次启动的进程。
- 示例配置包含允许值，但示例文件本身不构成联网授权。
- `blackbox_enabled=true` 单独不足以放行；批准目标和合法专用设备身份也必须同时满足。
- P0-02 页面请求和 P0-08 缺身份负例不得携带设备 Header；P0-03 静态 HEAD 也不携带设备身份。
- 传输超时和连接失败是 `INCONCLUSIVE`，不是产品失败；Runner 自身异常才是 `ERROR`。
- `202 Accepted`、HTTP 200、online、某个 step PASS 或八个离线测试通过都不是整体业务 PASS。
- `final.commit` 的 SHA 用于本机完整性复核，不是密码学身份认证或外部签名。
- 历史 `runtime/` 已保留但属于本机生成物；不要清理、提交、公开或套用到新源码。
- 测试中的 `43119` 是“错误 loopback 地址应被拒绝”的负面样例，不是对 ProofRunner 的运行依赖。

## 11. 新 Agent 最短上手路径

最短路线是先读稳定边界和当前快照，再沿 `Program -> Options -> Case/Transport/Validator -> RunManager/EvidenceStore` 阅读，最后只做离线验证。没有现场授权时停在默认安全态，不创建真实 Foundation 运行。

## 12. 事实来源与不确定性

### 已验证信息

- 项目根、独立解决方案、两个 csproj、11 个生产源码文件和 8 个测试辅助/测试源码文件。
- `Program.cs` 的 Minimal API、DI、工作目录和证据静态路由。
- `BlackboxOptions.cs` 的配置查找、固定 loopback、目标 allowlist、设备身份和 runtime 路径门禁。
- `BlackboxCaseCatalog.cs` 的 P0-01～P0-08；Transport、Validator、RunManager 和 EvidenceStore 的主要安全语义。
- `Start-CFDServiceBlackbox.ps1` 的端口占用检查、自启动进程和 bounded readiness 行为；首页初版已实际启动并返回 200 HTML。
- 抽离后的 restore、Release build、41/41 测试，以及 ProofRunner 拆分后的完整质量门。
- 独立 Git 仓库的私有 `origin/main`；首页启动前 `43120` 无监听；根目录无 `blackbox.config.local.json`。
- 两个历史 run 的 ID、`BLOCKED / BLACKBOX_NOT_ENABLED`、`target_accessed=false` 和 `final.commit` 存在性。

### 推断信息

- 历史证据落在源码子目录，推断由旧运行使用了不同工作目录造成；源码工作目录语义和启动脚本行为支持该判断，但本次没有恢复旧进程命令行。
- 将 `docs/BLACKBOX.md` 继续作为 Foundation 的综合稳定契约；项目扩大后可再拆分独立 API、安全和测试文档。

### 待确认信息

- 分支保护、CI、Dependabot、CODEOWNERS 和私有仓库治理规则。
- 目标服务当前是否在线、现场是否已授权、专用测试设备身份是什么。
- Foundation 对真实第三方服务的 P0-01～P0-08 结果。
- P0-04 正式完整性字段 schema。
- 是否需要独立 stop 脚本、质量门、仓库卫生和 launcher identity 测试。

Status: complete

Coverage: 已检查并映射项目入口、目录、源码模块、项目依赖、配置、启动脚本、测试、生成物、拆分边界和当前验证；未启动服务、未访问目标服务、未执行真实 Foundation、未读取或输出任何现场秘密。

### 新 Agent 执行清单

1. 进入 `C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`，先读 `AGENTS.md`、`NEXT_SESSION_HANDOFF.md`、`REPO_MAP.md`。
2. 检查 `127.0.0.1:43120`，若存在监听则核对 PID、路径和命令行，不终止未知进程。
3. 阅读 `docs/BLACKBOX.md` 和原始需求清单，区分稳定契约与执行授权。
4. 按 `Program.cs`、`Configuration/BlackboxOptions.cs` 理解入口和门禁。
5. 按 `BlackboxCaseCatalog.cs`、`BlackboxTransport.cs`、`BlackboxResponseValidator.cs` 理解固定请求链。
6. 阅读 `BlackboxRunManager.cs`、`BlackboxEvidenceStore.cs`，核对锁、取消和最终证据提交。
7. 执行 restore、Release build 和 41 项离线测试；把结果与现场业务结论分开记录。
8. 没有明确现场授权、批准目标和合法专用测试设备身份时，在默认安全态停止。
