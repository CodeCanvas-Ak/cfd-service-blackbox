# 测试与切流验收规范

本文档规定离线质量门、分轨现场验收、停止规则和最终切流判断。当前接口与总验收标准唯一来自 [`reference/revit-executor-test-plan2.0.md`](./reference/revit-executor-test-plan2.0.md)；本项目的固定场景和证据字段见 [`BLACKBOX.md`](./BLACKBOX.md)；当前监听、Git 和迁移状态只写入 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)。

## 1. 总原则

- 新用户完整黑盒实操和 Agent 外部接口行为两条主线必须同时通过。
- 默认只执行离线回归。没有本次明确授权、批准目标和专用测试身份，不访问正式目标。
- 测试编排串行且零自动重试。产品按设计断线重连是被测行为，不等于测试者可以重新创建 run。
- 受控调度默认关闭；服务器在线或处于所选 cadence 的可执行时段都不能绕过 `enabled=false` 和认证浏览器 Session 门禁。`09:00–18:00` 窗口继续约束原有三种 cadence，新增 `HOURLY` 不受该窗口限制。调度触发状态与 run 终态分别验证。
- 每个自动化现场场景使用唯一 `run_id`；上一阶段出现 Sev-0/Sev-1、未知终态或证据不完整时停止后续阶段。
- HTTP 200、202、服务 healthy/online、`completed`、页面可见或开发人员能够操作，都不能单独形成完整 PASS。
- 不保存完整响应、完整设备身份、Credential、Token、Prompt、安装包完整 hash、完整 Registry 或内部堆栈。Youngala API Key 仅可通过本机 loopback 控制面配置，并由当前 Windows 用户 DPAPI 加密持久化；不得进入日志、运行证据、API 响应或前端展示，且不使用个人 API key。
- 正式方案中的 P0/P1/P2/P3 表示缺陷严重度。新自动化 case 使用 F2/E2/C2/S1 前缀，避免与旧环境的 P0-01/P1-01 混淆。

## 2. 测试分轨

| 轨道 | 执行方式 | 能证明 | 不能证明 |
| --- | --- | --- | --- |
| 离线代码回归 | 单元测试、假 Transport、前端模拟 API | allowlist、固定请求、门禁、断言、串行零重试和证据实现符合代码契约 | 正式目标可达或业务正确 |
| 发布与历史产物 | 固定 Release HTTP 场景、Transport/validator 单元测试 | 当前/历史 Revit 与 AutoCAD 字节、非 GET 制品保护、受限 302、更新信息与产品隔离 | 安装成功、UAC 交互、身份迁移、插件保留或 AutoCAD Command 正确 |
| Foundation v3 HTTP | 本项目固定场景 | 入口、Agent HTTP 成功/失败行为在本次 run 符合契约 | 安装包可正常安装、Executor 在线、切流可用 |
| Executor/Registry | 本项目固定场景 + 人工 UI 对照 | 正式 API 的版本、在线状态、Registry 摘要符合契约 | UI 汇总一致、Command 业务正确 |
| 固定只读 Command | 本项目固定场景 + 独立 Revit Oracle | 固定请求的外部生命周期和结构化结果符合契约 | 仅凭 completed 证明结果正确或模型未修改 |
| SSE 安全负例 | 本项目固定场景 | OPTIONS、空对象、非法 JSON 安全终止且不发送 Prompt | 正常 AI、模型回复或工具调用 |
| SSO/受保护浏览器会话 | 受控 Playwright persistent context；首次由测试人员本人 headed 登录，后续复用同一 Profile | 未登录门禁、认证后 Floating 主界面、Django Session、脱敏 `/api/me`、固定无工具文字 AI、会话恢复和重新认证提示 | 无状态 HTTP、`X-Device-MAC` 或 HTTP 200 单独证明已认证 |
| 人工客户端链路 | 测试人员在受控 Windows/Revit 2019 环境实操 | 下载、安装、首次连接、页面可理解、失败提示、退出重启 | 服务端全部接口长期稳定 |
| WebSocket 协议 | 真实 Executor/Floating 或固定协议工具 | 升级、认证、上下线和重连 | Command 业务结果正确 |
| 切流汇总 | 汇总上述全部轨道和问题关闭证据 | 是否具备切流基础 | 自动取得切流授权 |

新运行的 `case_ids` 是创建时冻结的执行清单；核心测试验证启动快照/最终证据保持该清单，门户测试验证新增 Release case 未完成时仍为 CHECKING 且公开明细脱敏。历史缺少清单时保留旧兼容投影，不用当前新增清单追溯否定历史记录。托管 Provider 下拉框与只读模型、可编辑 Key/模型/地址的可见性边界由认证监测浏览器 fixture 验证。

各轨道不能互相替代。Runner 的 `PASSED` 只代表该固定场景，不代表完整切流 PASS。

### 2.1 去重与测试归属

新增或调整测试前，先检索同一行为在单元、组件、集成、E2E、脚本和文档中的现有覆盖，再选择一个主归属：

| 行为 | 主归属 | 其他层何时保留 |
| --- | --- | --- |
| 纯函数、状态映射、请求/响应 schema、allowlist | 纯单元或 API 合同测试 | 只有在另一层验证了不同的边界（例如真实 HTTP 或脱敏展示）时保留代表性检查 |
| 组件状态、分页、历史投影和父子数据流 | 组件/集成测试 | E2E 只验证浏览器特有的导航、视口、焦点或真实请求编排 |
| 登录门禁、秘密不泄露、来源/`run_id`/证据绑定、默认阻断 | 最接近边界的安全/后端测试 | 上层可保留一条用户可见回归，但不重复整套断言 |
| 安装、恢复、发布和现场协议 | 对应离线 fixture 或独立现场轨道 | 不在普通单测、E2E 和文档中各复制一套流程 |

每个新增用例至少要能指出一个现有用例没有覆盖的分支、失败模式或边界；相同 setup 和相同断言优先合并或参数化。不要为了覆盖率数字、测试数量或“看起来完整”而增加例行 loading/empty/标题快照。删除或合并前检查 `rg` 引用、CI/发布清单、兼容路径、回滚用途和安全覆盖；无法证明没有独有职责时保留并记录原因。文档和脚本同样遵循单一权威来源，兼容入口只有在真实外部调用或回滚需要时保留。

### 2.2 生产可达性与删除闭包

历史教训：不可达功能可能由模块内部文件、专属 API/类型、专属测试和过时文档互相引用，形成“仍有很多引用且测试通过”的假象。只做全仓引用计数会漏掉整座代码孤岛；文档也可能落后于实现，不能作为保留代码的唯一依据。

审查冗余代码时按以下顺序执行：

1. 列出真实生产根入口：React 的 `main`、`App`、路由和已注册导航；.NET 的 `Program`、DI 注册、endpoint、hosted service、序列化/反射入口；PowerShell 的启动器、CI、发布/部署清单和运维入口。对外映射的 endpoint、CLI 或运维脚本本身就是根入口，不能因为仓库内没有调用方就判定为死代码。
2. 从根入口正向确认候选是否可达，并把反向引用分成生产代码、测试、文档、生成物和候选模块内部自引用。审查粒度必须下沉到文件内 export、对象成员和分支；文件本身可达不代表其所有符号都可达。生产程序集中的 `ForTests`、fixture 或绕门禁入口若只被测试调用，也属于测试引用，应把替身迁回测试项目后删除，不能因此算作生产可达。排除测试、文档、生成物及模块自引用后没有入口的代码岛，才进入删除候选。
3. 静态 import 之外必须再检查动态 import、反射/`Activator`、DI/配置绑定、JSON 序列化、MSBuild 项、PowerShell 字符串调用、CI、发布包、安装/回滚和外部兼容合同。配置字段仅被加载、归一化和测试断言，并不等于业务代码会消费它；必须继续追到读取结果的生产调用方。真实外部调用或历史数据读取仍存在时，保留最小兼容入口并写明退出条件。
4. 删除按闭包处理：入口组件不可达时，一并检查只服务它的 Hook、API 方法、DTO/类型、校验器、样式、资源、fixture 和测试；不能只删页面留下其专属支撑层。CSS 必须核对完整 selector 组合、动态 `className` 模板和媒体规则；两个类名各自存在，不代表从未生成的组合 selector 仍有用途。
5. 代码事实优先于可能过时的说明。确认生产入口已不存在后同步修正文档、仓库卫生规则和测试清单；不能因为旧文档仍声明某项人工职责就反向保留死实现。
6. 最终用入口级构建、相关测试、仓库卫生和全文残留搜索验证；“测试仍通过”只证明剩余代码自洽，不单独证明被删模块此前可达或应当保留。

如果候选项本身是已暴露的生产入口，其删除属于产品退役而非纯冗余清理。必须由项目所有者明确决定，在 changelog/运维文档中说明破坏性变更、历史数据的保留或迁移方式以及回滚路径，再按同样的删除闭包和质量门处理。

## 3. 标准离线质量门

项目固定使用 .NET SDK `8.0.423`。源码、测试、安全边界或稳定文档变化后，从仓库根目录执行：

```powershell
npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend
npm run test:e2e --prefix .\frontend

npm ci --prefix .\status-portal
npm run typecheck --prefix .\status-portal
npm run lint --prefix .\status-portal
npm run test --prefix .\status-portal
npm run build --prefix .\status-portal

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore

& .\scripts\Test-ReleaseVersion.ps1
& .\scripts\Test-CleanInstallFixture.ps1
& .\scripts\Test-UpdateRollbackFixture.ps1
& .\scripts\Test-RuntimeRecoveryTools.ps1
& .\scripts\New-SupplyChainInventory.ps1
& .\scripts\Test-SupplyChainPolicy.ps1
& .\scripts\Test-RepositoryHygiene.ps1
& .\scripts\Test-StatusPortalDeploymentTools.ps1
& .\scripts\Test-CFDBlackboxMonitor.ps1
& .\scripts\Test-CFDAuthenticatedMonitor.ps1
& .\scripts\Test-CFDWebSocketProbe.ps1
git diff --check
```

`npm ci` 和 `dotnet restore` 可能访问依赖源；仅在完整缓存可用且无需还原时跳过，并在验证记录中写明原因。质量门不得启动服务、读取本机秘密配置、访问正式目标或上传 `runtime/`。

每次验证记录至少写明：改动、原因、执行命令及结果、未测试内容、allowlist/门禁/证据影响，以及现场验收为“未执行”或具体唯一 `run_id`。

## 4. 变更验证矩阵

| 变更 | 必做验证 | 文档同步 |
| --- | --- | --- |
| allowlist、Options、Transport、Header | 允许/拒绝目标、默认零请求、无代理/重定向、固定 Header、超时和不重试测试 | `AGENTS.md`、`BLACKBOX.md`、README、REPO_MAP |
| CaseCatalog、Validator、请求体或断言 | 每个正常/失败/边界 fixture、串行顺序、前置失败后续零请求、全量测试 | `BLACKBOX.md`、TESTING、handoff |
| 场景 ID | 新 ID 可运行、旧 ID 不再新建、历史旧 ID 仍可读取 | README、BLACKBOX、前端显示说明 |
| 固定主线 suite | Foundation→Release→Executor→Command 唯一顺序、Executor 前置不重复、SSE 不纳入、门禁缺失零请求、单 `run_id` 最终提交 | README、BLACKBOX、REPO_MAP、handoff |
| Agent/Command surface | Agent action 非法 JSON 400、`command/list` / `command/schema` 固定结构、兼容页 POST 405、未知兼容文件 404、任意 endpoint/Command/body 拒绝 | BLACKBOX、REPO_MAP、handoff |
| Command concurrency | 两个批准只读 Command 近同时发出、独立 request ID/终态、单请求失败不覆盖另一结果；无服务端可靠时间字段时不宣称产品侧不重入 | BLACKBOX、REPO_MAP、handoff |
| AI 编排/会话绑定 | v1 兼容回归；v2 多行/转义 SSE ID、会话列表唯一差集、缺失/歧义时不查询旧历史、第三个 Command/retry/断流/错误后无 terminal | BLACKBOX、REPO_MAP、handoff |
| 技能包合同 | canonical 路径、20160 字节/Content-Length、文件名、类型、SHA、内存 ZIP 条目、四项安全头、canonical 405 与旧别名全方法 404 | BLACKBOX、REPO_MAP、handoff |
| 固定监测与 WebSocket 脚本 | 唯一 profile、认证监测严格脱敏摘要/原子写入/非法摘要 fail-closed、完整未登录门禁、Floating UI 固定输入/非空回复/正常 terminal/UI 历史恢复、任一同源 401 重新认证、未授权与明确延期零访问、秘密扫描、非零退出码；两个固定 endpoint 的升级/认证/关闭/事件/隔离 fake fixture | README、BLACKBOX、REPO_MAP、handoff |
| 证据格式或 EvidenceStore | 最终提交、两份 SHA 绑定、提交后不可写、篡改隔离、脱敏 | BLACKBOX、ADR、handoff |
| run provenance / `evidence_integrity` | MANUAL/SCHEDULED/MONITOR 来源、场景契约、Runner 版本、目标/设备/授权脱敏指纹、监测 profile/请求编号、版本基线；目录 `run_id` 绑定、SHA/最终提交篡改后 fail-closed | BLACKBOX、REPO_MAP、handoff |
| 本机 API 或响应模型 | 允许/拒绝路由、只接受登记 `scenario_id`、查询和取消 | README、BLACKBOX、REPO_MAP |
| API 版本或机器合同 | `/api/v1` 与 legacy alias 同处理器、Location、严格未知字段、OpenAPI/Schema/Registry、构建后的 React 资产、Recording Transport 零目标请求 | API_COMPATIBILITY、REPO_MAP、handoff |
| 历史分页/索引 | 稳定 cursor 不重不漏、筛选绑定、坏索引回退且原证据字节不变、终态缓存/锁释放、1,000/10,000 容量基准 | BLACKBOX、HISTORY_CAPACITY、handoff |
| 健康、日志或本机身份 | liveness/readiness/metrics、结构化脱敏日志与 correlation、能力过期/恶意 Origin、第二实例写盘前退出、通知禁用和目标重试 0 | ARCHITECTURE、RUNBOOK、THREAT_MODEL、handoff |
| 调度配置、计划或台账 | 固定 `automated-suite-v1`/完整 72 项 suite、认证浏览器门禁、四种 cadence、仅 `enabled/cadence/time_local` 配置、occurrence、防重复、无排队/重试/补跑；旧授权字段和旧计划只读兼容 | README、BLACKBOX、TESTING、REPO_MAP、handoff |
| React 前端 | typecheck、lint、Vitest、build；认证摘要 Not configured/重新认证/通过/失败、秘密字段拒绝和刷新失败保留旧快照；桌面网页端 hash 模块导航、单模块显示、刷新和浏览器历史；Playwright 只用模拟 API 或默认阻断态 | 不把页面测试写成现场 PASS |
| 内网状态门户 | 独立 bundle 只调用固定公共 GET 和一键测试代理；四态、八项历史覆盖、独立认证浏览器脱敏投影、最近五轮、数据过期；任意控制面/capability/runtime/其他写方法不可达 | ARCHITECTURE、THREAT_MODEL、REPO_MAP、handoff |
| 状态门户部署工具 | 离线 fake portal 验证公共字段白名单、八项键、认证摘要、写方法/控制面/runtime 拒绝及失联 UNKNOWN；Release 包与 43120 apphost 保持分离 | STATUS_PORTAL、THREAT_MODEL、发布 manifest；不构成现场 PASS |
| 回归趋势与基线对比 | 同场景终态筛选、默认上一次/切换旧基线、步骤新增异常与恢复、耗时差、证据完整性、单记录空态、浏览器流程 | 历史趋势不外推为当前现场 PASS |
| 启动脚本或工作目录 | 先核对 43120；验证根目录启动、loopback、配置/runtime 归属 | README、REPO_MAP、handoff |
| 纯 Markdown | 本地链接、命令、路径、术语、秘密与过期事实检查 | 当前状态变化只改 handoff |

## 5. 现场执行前提

每条现场轨道开始前同时满足：

- 负责人明确授权本次轨道、目标、时间和设备；
- 目标精确为 `http://XZA000766616.lhwork.net/`，默认 HTTP 80；当前场景和监测不得选择短主机、IP 或其他 authority；
- 使用 Windows 64 位、Revit 2019、WebView2、公司内网和非生产项目或副本；
- 安装轨道具有管理员权限，且 Revit/Revit.exe 已退出；
- 身份来自本设备首次安装或批准的一次性测试身份，不复制生产身份；
- 本地质量门已通过，或未执行项和风险已经书面记录；
- `43120` 监听进程归属已核对；未知进程不终止，本项目已有进程不重复启动；
- `/api/status` 和 `/api/scenarios` 与预期门禁、版本化场景一致；
- 上一阶段没有未解决 Sev-0/Sev-1，也没有未归属的未知结果。

用户已确认新入口用于正式服务器切流后的持续复核，只确定 allowlist；这不自动授权安装、Command、WebSocket 认证或其他未登记写操作。

## 6. 分阶段执行顺序

1. **入口可用**：内网/DNS、页面、下载页、固定安装包响应和 404/405。
2. **客户端可用**：人工完整下载、签名/PE、安装、首次启动、连接、About、Commands。
3. **用户链路可用**：固定只读 Command、结构化结果、刷新后可读、独立 Oracle。
4. **异常可恢复**：错误输入、Executor 离线、断线、重连、再次启动。
5. **环境一致性**：当前单机 Revit 2019 范围内，专用测试身份、设备别名、模型副本和冻结版本在同一次获批现场复核中不串换。
6. **外部接口可用**：HTTP、WebSocket、SSE 安全负例、结果持久化。
7. **切流后复核**：问题关闭、证据归档和持续验收授权。

对应正式方案公开入口阶段时，PLAN2-7.1 使用 `foundation.v3`，下载/发布部分使用 `release-contract.v1`；2.0.6 干净安装、首次 Revit 启动与 enrollment 属于人工/安装器轨道，不由 HTTP Runner 代执行。正式服务器已完成切流，但公开 Runner 场景即使 `PASSED`，也不能跳过切流后的现场轨道或形成完整业务验收 PASS。

后续阶段中可离线执行的更新安全部分由 `scripts/Test-UpdateRollbackFixture.ps1` 覆盖：脚本在 `%TEMP%` 合成基础 2.0.5→2.0.6 回滚生命周期，并单独验证当前 2.0.11→2.0.12 版本发现、五个提交阶段故障、十个 payload/路径/摘要/运行状态变异、transient 清理及旧文件和用户数据保留。输出固定标记 `field_acceptance=NOT_EXECUTED`，不能替代真实代理、安装器、Revit、WebSocket 或正式服务器验收。

前一阶段出现 Sev-0/Sev-1、未知终态或证据归属不明时，立即停止，不进入下一阶段。

## 7. 固定场景执行规则

1. 配置变化后，只在确认监听属于本项目并获准后重启；重新读取本机 `/api/status` 和 `/api/scenarios`。
2. 一次只提交一个登记场景，例如 `{"scenario_id":"service.blackbox.foundation.v3"}`；一键完整检查提交固定 `service.blackbox.full-check-suite.v1`，不得接受客户端自定义场景数组。
3. 一次现场场景只创建一个新 `run_id`；步骤由执行器串行运行，自动重试为 0。
4. `202 Accepted` 后只查询同一 run，不能用旧历史替代当前状态。
5. 任一前置失败时，Command 后续步骤必须 `BLOCKED` 且不发送请求。
6. 只审阅脱敏摘要和最终提交，不输出原始身份或正文。
7. 超时、断连、响应过大、没有终态、目标不符、证据不完整或执行器异常时停止。

场景 Registry 当前共 12 个版本化场景。历史 46 项兼容 suite 与完整 72 项 suite 及所有 Agent、Executor、Command、SSE、AI 场景均要求认证浏览器 Session；生产 `/api/runs`、RunManager 与 Executor 必须在目标请求前 fail-closed。公开 Foundation 为 PLAN2-7.1 的 4 项，Release 和技能包下载仍属于公开无状态轨道；历史 46 项运行只读兼容。

ProofBoard 对认证浏览器轨道显示固定阻断原因和执行轨道，不提供无状态运行按钮；历史 run 仍可查看。浏览器认证摘要卡片只读本机脱敏文件，不通过页面触发真实监测。

原因确认、契约或实现修复、离线回归和新的明确授权都完成后，才能在新的测试时点创建新的唯一 run。该规则不是自动重试。

## 8. 人工与协议轨道

### 受控定时计划

定时配置只引用代码登记的 `automated-suite-v1` / `automated-suite.v1` 与完整 72 项 `service.blackbox.full-check-suite.v1`。由于目标场景要求认证浏览器 Session，认证不可用时状态为 `GATE_BLOCKED`，调度不得创建 run 或访问目标；四种固定 cadence、适用的时间窗和旧台账仍按合同解析，不能改成任意场景、Cron 或自定义间隔。

该计划只保存 `enabled`、`cadence` 和 `time_local`。旧 `weekday.foundation.v2`、`hourly.foundation.v1` 及更早 `weekday.foundation.v1` 状态和 ledger 全部以 `HISTORICAL_READ_ONLY` 只读保留，旧授权字段不继承到 v3。

离线测试必须用可控时钟和假执行入口覆盖：

- 新 v3 计划首次以 `cadence=HOURLY`、`enabled=false` 初始化时不创建 run、不访问目标，旧 plan/weekdays/开关/授权配置不继承；
- 认证浏览器 Session 不可用时不创建 run、不访问目标，并记录 `GATE_BLOCKED`；
- `WEEKDAYS` / `HOURLY_WEEKDAYS` 在周末不执行；`DAILY` / `WEEKDAYS` / `HOURLY_WEEKDAYS` 在 `09:00–18:00` 窗口外不执行；
- `HOURLY` 在周末和工作日均全天执行，不受 `09:00–18:00` 窗口限制；它以 `time_local` 的分钟位为锚点，每 60 分钟形成一次 occurrence；
- `HOURLY` 不得解释为任意间隔；
- 定时计划只登记完整 72 项 suite，认证浏览器 Session 门禁下不能创建无状态 run；任意场景、场景数组、Cron 或自定义间隔都 fail-closed；
- 同一个 `schedule_id + scheduled_for_utc` occurrence 最多启动一次；
- 已有活动 run 时标记 `SKIPPED_ACTIVE_RUN`，不排队；
- 服务停机错过的 occurrence 不补跑；
- 自动重试始终为 0，对同一个 `run_id` 的只读轮询不算重试；
- 被调度 run 的任一非 `PASSED` 终态，或 `final.commit` 缺失、篡改、SHA/ID 不一致，都会记录本次 occurrence 失败并允许下一 cadence 继续；
- 重启能恢复 `runtime_root/schedules/` 下的状态和 occurrence 台账，但不会重复发送请求；
- `GET /api/schedules` 仅返回脱敏摘要；`PUT /api/schedules/{scheduleId}` 必须提供完整的 `enabled`、`cadence`、`time_local`，并拒绝 `scenario_id`、`weekdays`、未知字段和授权正文；
- 保存计划不调用 `TickAsync` / `StartAsync`，不创建 `run_id`、claim occurrence 或写启动台账，且不会补跑保存时已经到时的 occurrence；写盘失败保持旧配置；
- `GET /api/schedules/{scheduleId}/occurrences?limit=20` 默认返回最近 20 条、最大 100 条，正确关联 trigger、`run_id`、run 终态和证据完整性，非法 limit fail-closed；
- 旧的 `DELETE /authorization` 与 `POST /resume` 入口若保留，仅返回不支持的兼容错误，不改变 v3 配置；
- ProofBoard 分开显示调度 trigger 和 run 状态，不把 `SKIPPED` 写成 `BLOCKED`，不把局部 PASS 汇总成系统 PASS。

所有调度测试都使用固定场景和假 Transport，不使用真实设备身份，也不访问正式目标。现场观察若获授权，仍以实际创建的唯一 `run_id` 和完整 `final.commit` 为证据；调度台账本身不能证明场景 PASS。

本机可用性监控独立于正式目标调度：`local_availability_monitor_enabled=false` 时不启动探测；启用后默认每 `15` 分钟读取本机 liveness/readiness/status，写入独立的 `availability-monitor` 摘要，不创建 `run_id`、不访问正式目标、不写业务 PASS。它用于进程、证据目录和调度状态的运维观察，不替代 Foundation 或完整切流验收。

### 固定外部监测程序

外部连续监测只允许 `monitor-suite-v1`；其唯一来源为 `BlackboxMonitorProfileCatalog` 和只读 `/api/monitor-profiles`。固定顺序为 Foundation、Release 下载合同、Agent/Command surface、Executor/Registry、Command concurrency、AI 编排、技能包。它不接受任意场景数组、Cron、间隔或立即执行，也不复用或修改 `automated-suite-v1` 调度状态。每个子 run 必须使用成对固定 Header 形成 `MONITOR` provenance，并关联同一 profile/请求编号；非法或漂移组合在 `StartAsync` 前零运行拒绝。

离线脚本测试必须覆盖：只接受该 profile、场景 Registry 缺失/禁用时零运行、每次提交独立固定 `scenario_id`、只轮询返回的同一 `run_id`、首个非 PASS/超时/证据不完整后停止、提交零重试、失败非零退出码，以及秘密异常不会进入输出。文本/JSON和 `runtime/monitor-summaries/` 文件都必须只有监测名称、结果、UTC 时间、请求编号、失败阶段、脱敏摘要六字段。`Pass` 不能映射为完整业务 PASS 或切流结论。

### 客户端和 Revit

- 完整下载和安装包验证由人工完成；Runner 的 F2-04 不保存 EXE，也不证明签名或安装成功。
- About 页面记录 Revit/Executor 版本、Registry 版本、插件数和在线 Command 数；仓库报告只写设备别名或脱敏指纹。
- About、Commands 面板和 `/api/capabilities/list` 三方计数必须一致。
- 错误输入需要选择一个确有必填参数且仍为只读的已批准 Command；如果当前固定 Command 仅接受空对象，不能伪造该负例。
- 正常退出不得强制结束 Revit；再次启动不重装、不重新生成身份。

### 固定只读 Command

- Command ID 必须来自当前在线 Registry，并为 registered、online、non-destructive。
- 只使用 `revit.Copilot.Context.GetCurrentDocumentInfoCommand`；若不可用，当前场景失败/阻断，不替换其他 Command。
- 使用固定测试模型；执行前后由独立 Revit Oracle 读取预期字段和模型指纹。
- 返回 request_id、200 或 completed 只证明生命周期片段；结果字段正确、刷新可读且模型未修改后才可形成业务 PASS。
- `service.blackbox.command-concurrency.v1` 仅冻结两个已批准只读 Command 后近同时提交，并校验独立 request ID、成功终态和不串用；一个失败不得覆盖另一个实际终态。
- fake Transport 可以证明 Runner 的两个发送任务存在重叠窗口；只有产品返回可靠的服务端开始/完成时间或等价协议字段后，才允许自动判定同设备没有同时进入 Revit 执行区。

### WebSocket

- `scripts/Invoke-CFDWebSocketProbe.ps1` 只允许 canonical FQDN 和 `/ws/executor/`、`/ws/client/`，两个 endpoint 分开验证入口升级与协议认证；任意 URL、短主机、旧端口和未知路径必须在联网前拒绝。
- 不发送真实身份时，101 后按协议关闭只证明入口可升级。
- 认证只能从已忽略的 `runtime/websocket-auth/` 中读取批准的一次性测试身份，拒绝目录外文件和链接；正文只在内存中使用且发送受超时约束，不得进入文本/JSON输出、日志或证据。认证成功还必须观察到安全协议版本。
- 固定记录 protocol version、认证成功/失败、关闭码/类别、服务端错误码、online/offline/reconnect 事件顺序、重复会话和状态串用；这些字段未确认前不能编写宽松自动化断言。
- 当前脚本实现与 `Test-CFDWebSocketProbe.ps1` 假传输通过只证明探测器合同，不能写成现场认证、上下线或恢复已执行。

### SSE

- 只执行 OPTIONS、空对象和非法 JSON，不发送 Prompt。
- 空请求不得创建正常会话或无限等待；非法 JSON 不得泄露内部堆栈、Token 或 Credential。
- 普通无工具正常 SSE 仍由 `ai_session` 外部轨道复核；固定工具调用只接受代码登记的测试消息和两个只读 Command，不接受调用者提供任意 Prompt 或 Command。
- `service.blackbox.ai-command-orchestration.v1` 仅覆盖 AI 编排与两个固定只读 Command：必须按顺序调用、返回完成结果并形成 assistant/terminal。会话持久化与恢复不纳入自动化子步骤，改由独立认证浏览器监测复核；历史 v2 运行仅作兼容读取，不迁移或改写既有证据。
- AI 编排场景不能替代独立 Revit Oracle。
- `service.blackbox.revit-command-skill-package.v1` 只访问 `/revit-command-template.zip`：验证 20160 字节及 Content-Length、固定文件名/`application/zip`、受控 SHA-256、内存 ZIP 可读/路径安全/模板与 README、`nosniff`/`no-referrer`/`noindex`/`no-store`，canonical 非 GET 方法为 405，旧 `/static/revit-command-template.zip` 全方法为 404。metadata 缺失时零请求阻断，不安装 Skill。

## 9. 证据和问题等级

自动化证据目录：

```text
runtime/blackbox-runs/runs/<run_id>/
```

`result.json`、`events.jsonl`、`final.commit` 必须属于同一 run；最终 marker 绑定前两份文件 SHA-256，提交后不可写。任何缺失、ID/SHA 不一致或篡改均为 `ERROR / FINAL_EVIDENCE_NOT_COMMITTED`。

外部固定监测摘要另存于 `runtime/monitor-summaries/<request-id>.json`，只含六个脱敏字段，不复制原始响应或 `run_id`，也不并入或改写上述 run 三件套。它用于快速定位首个失败阶段，不能单独作为自动 run 证据或完整业务 PASS。

离线恢复回归还必须覆盖：创建 run 后、写事件后、写运行中结果后和写最终 marker 前四个终止点；启动只做本机收敛且 Fake Transport 请求数为 0。`PENDING/RUNNING` 收敛为已提交的 `INTERRUPTED`，终态但未提交的结果保持隔离，不能转成 PASS。测试同时覆盖 JSONL 最后半行、未来开始时间造成的时钟回拨、磁盘满和权限拒绝故障注入；任一耐久写失败都不得留下 `final.commit`。中间 JSONL 坏行或恢复落盘失败应阻止安全初始化，不能静默启动后继续调度。

人工/协议记录至少包含测试编号、人员和设备别名、Windows/Revit/Executor 版本、时间、预期、实际、登记状态、固定布尔检查项、受控截图或日志引用以及是否阻塞后续测试。完整身份、原始响应和需人工阅读的详细材料只能保存在批准的企业内部证据区。

现场部署复核的可验证对象限于黑盒测试机实际取得的最终 Setup/ZIP、已配置 release metadata、安装结果和最终入口可观察的外部部署行为。`executor_source_commit` 与 `release_commit` 继续保留在 run provenance 中，但报告必须明确标为“提供方声明的 provenance，测试机未独立验证”，不能仅凭这两个字段宣布源码或发布身份已被独立复核。

问题等级：

- **Sev-0（方案 P0）**：无法安装/连接、身份混用或错误执行风险；
- **Sev-1（方案 P1）**：核心流程失败、结果错误、无法恢复或无法正常退出；
- **Sev-2（方案 P2）**：非核心功能失败，主要流程可继续；
- **Sev-3（方案 P3）**：文案、界面或体验问题。

## 10. 切流后完整业务验收 PASS

以下条件全部满足时，才能写“切流后完整业务验收通过”；这些条件也继续适用于后续版本或重大变更的切流复核：

- 新用户独立完成下载、安装、首次启动和连接；
- 至少一个批准的只读操作完成、结果正确、可重新读取且模型未修改；
- 失败提示可理解，断线后可恢复；
- 当前单机 Revit 2019 范围内的专用测试身份、设备/模型别名和冻结版本一致；
- Revit 正常退出并再次启动；
- HTTP、WebSocket、SSE 安全负例、Command 和结果恢复符合正式契约；
- 破坏性操作保持 fail-closed；
- 没有未解决 Sev-0/Sev-1；
- 自动化和人工证据完整；
- 已取得本次切流后验收或后续变更的明确授权。

推荐结论模板：

```text
正式方案版本/来源：
提供方声明的 executor/release 提交（测试机未独立验证）：
测试入口：
Revit / Executor 版本：
测试时间、人员和设备别名：

离线质量门：Pass / Fail / 未执行
Foundation v3 HTTP：Pass / Fail / 未执行；run_id=
Executor / Registry：Pass / Fail / 未执行；run_id=
固定只读 Command：Pass / Fail / 未执行；run_id=
SSE 安全负例：Pass / Fail / 未执行；run_id=
客户端安装与连接：Pass / Fail / 未执行
错误与断线恢复：Pass / Fail / 未执行
WebSocket：Pass / Fail / 未执行
正常退出与再次启动：Pass / Fail / 未执行

Sev-0 / Sev-1：
Sev-2 / Sev-3：
受控证据位置：
最终结论：
是否具备切入正式流量的基础：是 / 否
切流直接授权：已取得 / 未取得
```
