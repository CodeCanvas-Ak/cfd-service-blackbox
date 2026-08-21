# 代码仓库地图

## 1. 项目总览

项目根目录：

```text
C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox
```

这是一个独立的 Windows/.NET 8 ASP.NET Core 本机黑盒验证服务。运行入口是 `src/CFDServiceBlackbox/Program.cs`，本机 API 固定监听 `127.0.0.1:43120`。当前登记 Foundation、Executor/Registry、固定只读 Command、AI、会话、浏览器入口和 Agent Bridge 只读等固定场景；所有场景都由代码目录固定请求，不接受任意代理参数。

本项目不是 CFD ProofRunner、UIA Runner、Copilot Executor 或任意 HTTP 代理。它没有引用同级 `cfd-proof-runner` 的源码或项目；不执行 Command、AI、插件安装、浏览器自动化或 Revit 模型操作。默认配置 fail-closed，不满足授权门禁时不访问目标服务。

运行主链：

```text
本机调用者
  -> frontend React/Vite 用户验收工作区 -> 应用输出 wwwroot / Program.cs Minimal API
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
├─ CONTRIBUTING.md
├─ docs/
│  ├─ README.md
│  ├─ BLACKBOX.md
│  ├─ TESTING.md
│  ├─ NEXT_SESSION_HANDOFF.md
│  ├─ REPO_MAP.md
│  ├─ adr/
│  │  ├─ 0001-redact-full-responses.md
│  │  └─ 0002-no-automatic-retries.md
│  └─ reference/
│     └─ ORIGINAL_REQUIREMENTS_V0.1.md
├─ LICENSE
├─ CFDServiceBlackbox.sln
├─ global.json
├─ .editorconfig
├─ .gitattributes
├─ .gitignore
├─ Start-CFDServiceBlackbox.ps1
├─ scripts/
│  └─ Test-RepositoryHygiene.ps1
├─ .github/
│  ├─ dependabot.yml
│  ├─ PULL_REQUEST_TEMPLATE.md
│  └─ workflows/
│     └─ quality.yml
├─ blackbox.config.example.json
├─ frontend/
│  ├─ package.json
│  ├─ package-lock.json
│  ├─ vite.config.ts
│  └─ src/
│     ├─ api/
│     ├─ components/
│     ├─ features/
│     └─ test/
├─ wwwroot/ (由 frontend/dist 构建复制到应用输出，不作为前端源码)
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
   ├─ frontend/
   │  └─ dashboard.test.mjs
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

根目录 `runtime/blackbox-runs/` 保存通过根启动器创建的现场证据；`src/CFDServiceBlackbox/runtime/` 是抽离时保留的旧工作目录历史。两个项目下的 `bin/`、`obj/` 和两处 `runtime/` 都不是源码，均被 `.gitignore` 排除，不能提交、公开或直接当作当前现场 PASS。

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
- `frontend`：React + TypeScript + Vite 用户验收工作区源码；开发代理把 `/api` 和 `/runtime/blackbox-runs` 指向本机服务，生产构建输出 `frontend/dist`。通过同源 API 读取状态、场景和运行记录，显示最近结论、逐项断言及明确刷新反馈；运行按钮只向 `/api/runs` 提交已登记的 `scenario_id`，不提供任意请求代理。
- `wwwroot`：应用输出目录中的生产静态资源，由 `.csproj` 从 `frontend/dist` 复制；不要直接编辑或将构建产物提交到仓库。
- `BlackboxCaseCatalog`：唯一允许的请求目录，固定定义当前登记的 P0/P1 场景；外部 API 不能提交任意 URL、Header、Prompt、Command 或正文。
- `HttpBlackboxTransport`：构造固定目标请求，关闭重定向、Cookie、代理和自动重试，并限制响应大小和超时。
- `BlackboxResponseValidator`：把响应契约映射为 `PASSED/FAILED/INCONCLUSIVE` 等状态和脱敏断言摘要。
- `BlackboxScenarioExecutor`：按场景检查门禁并串行执行 Foundation 八个或 P1 五个 case，聚合步骤状态。
- `BlackboxRunManager`：管理单活动运行、取消、状态生命周期，并仅在最终证据提交成功后发布终态。
- `BlackboxEvidenceStore`：原子写入结果、追加事件、生成 SHA-256 marker、验证最终提交和隔离被篡改证据。
- `BlackboxRedactor`：掩码设备 query 和常见 secret 形态。
- `BlackboxModels`：集中定义 API DTO、运行状态、步骤、事件和证据模型。

生产项目使用 `Microsoft.NET.Sdk.Web` 和 .NET 8 共享框架，没有额外 `PackageReference`。测试项目引用生产项目，并依赖 `Microsoft.NET.Test.Sdk 17.11.1`、`xunit 2.9.2`、`xunit.runner.visualstudio 2.8.2`。

## 4. 关键文件索引

| 路径 | 用途 | 关键入口或符号 | 通常何时修改 | 注意事项 |
| --- | --- | --- | --- | --- |
| `src/CFDServiceBlackbox/Program.cs` | 进程入口、DI、API、证据静态路由和页面安全响应头 | `MapGet`、`MapPost`、`RunAsync` | 增加 API、服务依赖或页面资源策略 | 用当前工作目录决定配置和 runtime 根；静态资源保持 `no-store/no-cache`、CSP、Referrer Policy 和 `nosniff` |
| `frontend/` | React 用户视角的本机服务验收工作区 | `src/App.tsx`、`src/api/`、`src/features/` | 调整结果信息、场景运行、历史筛选和详情反馈 | 使用同源 API 和 TanStack Query；只允许固定场景 POST 和同源 GET，不新增任意 URL/请求体代理；`dist/` 与 `node_modules/` 不提交 |
| `src/CFDServiceBlackbox/CFDServiceBlackbox.csproj` | 生产静态资源接入 | `FrontendDistDir`、`EnsureFrontendProductionBuild` | 前端产物复制策略变化 | 构建前要求 `frontend/dist/index.html` 存在 |
| `wwwroot/` | 用户视角的本机服务检查中心 | `index.html`、`app.js`、`styles.css` | 调整结果信息、刷新反馈和样式 | 构建复制到输出 `wwwroot`；只 GET 同源状态、场景和运行数据，不新增执行入口或外部依赖 |
| `tests/frontend/dashboard.test.mjs` | 前端 DOM 状态回归 | 首页加载、刷新反馈、失败项展开、P0-08 中文说明 | 前端脚本变化 | 不启动服务，不替代真实浏览器布局和现场业务验收 |
| `src/CFDServiceBlackbox/Configuration/BlackboxOptions.cs` | 配置和访问门禁 | `Load`、`HasFoundationAccess`、`TryParseApprovedTarget` | 配置契约或授权规则变化 | 默认目标必须保持为空且 fail-closed |
| `src/CFDServiceBlackbox/Execution/BlackboxCaseCatalog.cs` | P0/P1 固定目录 | `FoundationCases`、`ReadOnlyCases`、`Scenarios` | 已批准的需求契约变化 | 不得扩展成任意请求代理 |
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
| `docs/TESTING.md` | 稳定测试与验收规范 | 测试分层、质量门、变更矩阵、现场 PASS 判定 | 测试策略、质量门或验收规则变化 | 不写当前 PID、固定测试数或某次现场结论 |
| `scripts/Test-RepositoryHygiene.ps1` | CI 仓库卫生检查 | 跟踪边界、默认安全值、allowlist、Markdown 链接和明显秘密模式 | 仓库结构、安全默认值或卫生规则变化 | 不读取本机配置，不访问目标，不上传 runtime |
| `CONTRIBUTING.md` | 分支、提交、质量门和 PR 规范 | 现场保护、文档同步、禁止提交项和 PR 检查清单 | 贡献流程或治理规则变化 | 不记录当前 PID、设备身份或现场结论 |
| `.github/PULL_REQUEST_TEMPLATE.md` | 默认 PR 模板 | 改动、风险、验证、未测试和现场验收字段 | PR 信息结构变化 | 不要求填写秘密或完整响应 |
| `.github/dependabot.yml` | 测试依赖更新范围 | 仅 `/tests/CFDServiceBlackbox.Tests` 的 NuGet 依赖 | 测试依赖策略变化 | 不监控生产或现场运行依赖 |
| `docs/adr/` | 已接受的架构决策 | 完整响应脱敏、现场无自动重试 | 重要架构决策变化 | ADR 不记录现场秘密或某次运行结论 |
| `tests/CFDServiceBlackbox.Tests/` | 离线契约、安全和证据回归 | 六个测试类 | 每次源码变更 | 离线测试通过不等于现场 PASS，实际通过数只写验证记录和 handoff |

## 5. 如何运行

所有命令都从项目根执行：

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'
```

### 安装依赖

```powershell
npm ci --prefix .\frontend
dotnet restore .\CFDServiceBlackbox.sln
```

还原测试包时可能访问 NuGet。`global.json` 固定 SDK `8.0.423`；先用 `dotnet --version` 确认环境。

### 本地启动

先检查端口：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
.\Start-CFDServiceBlackbox.ps1 -StartupTimeoutSeconds 30
```

没有根目录本机配置时，源码默认值只允许查询本机状态，不访问目标。当前是否存在授权态 `blackbox.config.local.json` 属于易变现场状态，必须先读 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) 并以 `/api/status` 实测为准；启动脚本不会自动把授权态改回默认态。

状态查询：

```powershell
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
```

浏览器结果面板：

```text
http://127.0.0.1:43120/
```

### 构建

```powershell
npm run build --prefix .\frontend
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
```

前端开发服务器：

```powershell
npm run dev --prefix .\frontend
```

Vite 仅代理 `/api` 和 `/runtime/blackbox-runs` 到 `http://127.0.0.1:43120`；生产环境不使用代理，ASP.NET Core 通过同源路径提供 API 和静态页面。

### 测试

```powershell
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

只运行测试项目：

```powershell
dotnet test .\tests\CFDServiceBlackbox.Tests\CFDServiceBlackbox.Tests.csproj -c Release
```

### 停止与清理

当前没有独立停止脚本。停止前先读取监听 PID，再核对其可执行路径和命令行；确认属于本项目并取得任务所有者明确授权后，才可 `Stop-Process -Id <已确认PID>`。未知监听者不得终止。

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

自动化验证与现场运行必须分层记录。易变的最新 PID、配置门禁、Git HEAD 和 `run_id` 只写入 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)；本节只描述证据类型和验证边界。

| 层级 | 已完成基线 | 能证明 | 不能证明 |
| --- | --- | --- | --- |
| `dotnet restore` | 成功 | 独立解决方案依赖可还原 | 目标服务可用 |
| Release build | 0 warning / 0 error | 当前独立源码可编译 | API 已现场启动 |
| xUnit 离线测试 | 45/45 通过（本轮验证） | 固定请求、门禁、响应断言、脱敏、路径和证据逻辑通过模拟回归 | 网页交互或未来第三方服务契约变化 |
| 页面实测 | 首页返回 200，并已可视检查最近结果、失败展开和刷新反馈 | 当前浏览器可读取同源状态与运行数据 | 前端自动化回归或 Foundation 业务 PASS |
| 默认门禁历史 run | 运行目录中的阻断证据 | 默认门禁确实阻断目标访问 | 目标服务在线或 P0 通过 |
| 授权态现场 Foundation | 现场证据目录中的唯一/最新 run | 目标访问和最终证据链可复核 | 整体业务 PASS；具体结论以 handoff 和 run_id 为准 |

旧默认阻断 run 位于 `src/CFDServiceBlackbox/runtime/blackbox-runs/runs/`；根启动器创建的新证据位于根 `runtime/blackbox-runs/runs/`。路径差异来自应用以当前工作目录解析相对 runtime，因此必须从仓库根启动。

现场 run 的具体状态、run_id 和阻塞以 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) 为准；历史证据不能由新验证器追溯改写。

## 9. 当前 Git 与未完成工作

Git 远端、当前分支、未提交改动和未完成工作以实时 `git status`、`git remote -v` 和 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md) 为准；不要在仓库地图复制易变快照。

## 10. 常见陷阱

- `Program.cs` 使用 `Directory.GetCurrentDirectory()`；从 `src/`、`bin/` 或其他 cwd 启动会改变配置与 runtime 落点。优先使用根启动脚本。
- 网页根固定为应用输出目录的 `wwwroot`，项目文件负责从 `frontend/dist` 复制生产资源；前端源码只在 `frontend/` 修改。缺少 `frontend/dist/index.html` 时 .NET 构建必须失败并提示前端构建命令。
- 页面资源必须继续禁用缓存，并保留 CSP、Referrer Policy 和 `nosniff`；否则浏览器可能混用新旧 HTML/JS，造成“点击刷新没有反馈”的假象。
- `Start-CFDServiceBlackbox.ps1` 先构建 Debug apphost，再以仓库根为工作目录直接启动；成功返回后服务进程仍在后台，不要忘记核对和善后本次启动的进程。
- 示例配置包含允许值，但示例文件本身不构成联网授权。
- 本机配置一旦处于授权态，启动脚本仍会按授权态运行；不得把“使用启动脚本”误写成“默认阻断烟测”，也不得擅自删除或改写本机配置。
- `blackbox_enabled=true` 单独不足以放行；批准目标和合法专用设备身份也必须同时满足。
- P0-02 页面请求和 P0-08 缺身份负例不得携带设备 Header；P0-03 静态 HEAD 也不携带设备身份。
- 传输超时和连接失败是 `INCONCLUSIVE`，不是产品失败；Runner 自身异常才是 `ERROR`。
- `202 Accepted`、HTTP 200、online、某个 step PASS 或八个离线测试通过都不是整体业务 PASS。
- `final.commit` 的 SHA 用于本机完整性复核，不是密码学身份认证或外部签名。
- 历史 `runtime/` 已保留但属于本机生成物；不要清理、提交、公开或套用到新源码。
- 测试中的 `43119` 是“错误 loopback 地址应被拒绝”的负面样例，不是对 ProofRunner 的运行依赖。

## 11. 新 Agent 最短上手路径

1. 进入项目根，先读 `AGENTS.md`、`docs/NEXT_SESSION_HANDOFF.md`、本文件和 `docs/BLACKBOX.md`；交接文档提供当前授权态、运行和 Git 快照。
2. 执行 `git status --short --branch`、`git remote -v`，保留未提交内容。
3. 检查 `127.0.0.1:43120`；若存在监听，核对 PID、可执行路径和命令行，不重复启动或终止未知进程。
4. 沿 `Program -> Options -> CaseCatalog/Transport/Validator -> RunManager/EvidenceStore` 阅读主链。
5. 用同源 GET API 读取 `/api/status`、`/api/scenarios`、`/api/runs`；不要把 GET“刷新数据”理解成新建运行。
6. 执行 restore、Release build 和当前测试项目报告的离线测试，把编译、模拟测试、页面检查与现场业务结论分开记录。
7. 当前 P0-08 已按显式敏感字段规则完成修复和现场复验；若目标服务契约变化，再先更新正式 schema 与离线回归，不读取或输出现场秘密。

## 12. 事实来源与不确定性

### 已验证信息

- 项目根、独立解决方案、两个 csproj、11 个生产源码文件和 8 个测试辅助/测试源码文件。
- `Program.cs` 的 Minimal API、DI、工作目录、证据静态路由、页面安全头和禁止缓存策略。
- `BlackboxOptions.cs` 的配置查找、固定 loopback、目标 allowlist、设备身份和 runtime 路径门禁。
- `BlackboxCaseCatalog.cs` 的 P0-01～P0-08 与 P1-01～P1-05；Transport、Validator、RunManager 和 EvidenceStore 的主要安全语义。
- `Start-CFDServiceBlackbox.ps1` 的端口占用检查、Debug apphost 根目录启动和 bounded readiness 行为；用户验收工作区已实际启动并返回 200 HTML。
- 解决方案的 restore、Release build 和离线测试命令；具体最近结果以 handoff 中的验证记录为准。
- 独立 Git 仓库的私有 `origin/main`；根目录本机配置存在且被 Git 忽略，具体身份值未读取或记录。
- 两个历史 run 的 ID、`BLOCKED / BLACKBOX_NOT_ENABLED`、`target_accessed=false` 和 `final.commit` 存在性。
- 最新授权态现场 Foundation 已访问目标服务，P0-01～P0-08 通过、整体 `PASSED`，最终证据链一致；历史失败 run 仍保留，不可追溯改写。

### 推断信息

- 历史证据落在源码子目录，推断由旧运行使用了不同工作目录造成；源码工作目录语义和启动脚本行为支持该判断，但本次没有恢复旧进程命令行。
- 将 `docs/BLACKBOX.md` 继续作为 Foundation 的综合稳定契约；项目扩大后可再拆分独立 API、安全和测试文档。

### 待确认信息

- Dependabot、CODEOWNERS 和其他尚未批准的私有仓库治理规则。
- P0-08 正式缺身份响应 schema 和敏感字段精确清单，后续可由目标服务负责人补充。
- 下一次服务契约变化后的现场 Foundation 结果。
- P0-04 正式完整性字段 schema。
- 是否需要独立 stop 脚本、launcher identity 和前端自动化测试；质量门、仓库卫生、CI 和分支保护已经落地。

Status: complete

Coverage: 已检查并映射项目入口、目录、源码模块、依赖、启动脚本、用户结果面板、测试和证据边界；易变运行快照集中在 `NEXT_SESSION_HANDOFF.md`，未读取或输出现场秘密。
