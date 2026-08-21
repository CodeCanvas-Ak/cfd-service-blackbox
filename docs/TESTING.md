# 测试规范

本文档规定 `cfd-service-blackbox` 的测试分层、标准质量门、变更验证范围和现场黑盒验收规则。场景、安全、API 与证据字段的权威契约见 [`BLACKBOX.md`](./BLACKBOX.md)；当前 PID、配置门禁、最近一次运行和现场阻塞只记录在 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)。

本项目当前登记 Foundation `service.blackbox.foundation.v1`（P0-01～P0-08）、Executor/Registry 前置 `service.blackbox.executor-readonly.v1`（P0-09～P0-10）、固定只读 Command `service.blackbox.command-e2e.v1`（P0-09～P0-11）、AI `service.blackbox.ai-readonly.v1`（P0-12）、会话 `service.blackbox.conversation-readonly.v1`（P0-13）、浏览器入口 `service.blackbox.browser-readonly.v1`（P0-14）和 Agent Bridge 只读 `service.blackbox.readonly.v1`（P1-01～P1-05）。Skills/Plugins 查询仍未登记。测试结论必须写清楚“本次检查能证明什么、不能证明什么”，不得把本地测试、默认阻断、页面可见或历史运行外推为当前目标服务业务 PASS。

## 1. 基本原则

- 从仓库根目录执行构建、测试和启动命令，避免相对 `runtime_root`、本机配置和证据归属发生偏移。
- 默认离线验证。单元测试和集成测试使用假 `HttpMessageHandler` 或假 Transport，不访问内网目标。
- 未获得明确现场授权、批准目标和合法专用测试设备身份时，不得启用目标访问或创建现场运行。
- 现场请求必须串行，自动重试次数为 0。出现未知结果时停止，不通过再次运行掩盖第一次结果。
- 每次现场验收只以本次唯一 `run_id` 及其最终提交证据形成结论；历史 PASS 只能作为历史基线。
- 不记录或输出完整响应正文、设备身份、Prompt、Token、Provider Key、安装包完整 hash 或其他秘密。

## 2. 测试分层

| 层级 | 当前示例 | 能证明 | 不能证明 |
| --- | --- | --- | --- |
| 单元测试 | `BlackboxResponseValidator`、`BlackboxOptions`、`BlackboxRedactor`、证据路径策略 | 单个本地规则、边界值和脱敏逻辑符合代码契约 | 目标服务实现正确、内网可达或业务长期稳定 |
| 集成测试 | `BlackboxScenarioExecutor`、`BlackboxRunManager`、`BlackboxEvidenceStore`、假 Transport | 已登记 P0/P1 场景的串行生命周期、状态映射、零自动重试、证据写入与读取链路正确 | 真实目标响应符合契约或现场网络可靠 |
| 默认阻断烟测 | `blackbox_enabled=false`、目标地址为空或设备身份缺失 | 门禁 fail-closed，Foundation 8 个或 P1 5 个步骤均为 `BLOCKED`，且目标请求数为 0 | 目标服务业务 PASS、授权态配置正确或现场接口可用 |
| 现场黑盒验收 | 固定场景、唯一 `run_id`、P0 或 P1 首批用例 | 本次批准目标的实际响应符合对应契约，并形成可复核的最终证据 | 长期稳定性、未登记接口、WebSocket、AI、Skills/Plugins 或其他场景正确 |
| 人工网页检查 | 本机首页、结果面板、刷新反馈、失败项展开和中文说明 | 页面能够加载、读取同源 API 并正确展示已有结果 | 后端业务正确、目标服务正确或现场运行已经执行 |

测试层级不能互相替代。尤其是：

- Release 构建和全量离线测试通过，不等于现场 PASS；
- 默认阻断烟测通过，只证明目标没有被访问；
- HTTP 200、`202 Accepted`、服务在线、单个步骤成功或 `status=completed`，都不能单独形成整体 PASS；
- 页面展示 `PASSED`，只代表页面读取到了该结果，最终仍应回到同一 `run_id` 的不可变证据复核。

## 3. 标准质量门

`global.json` 声明 .NET SDK `8.0.423`，并允许同一功能带的最新 patch。先执行 `dotnet --version` 确认当前解析出的 SDK。源码、测试或稳定安全边界发生变化后，至少从仓库根目录执行：

```powershell
npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

前端质量门使用 Vitest/React Testing Library 覆盖纯函数和组件行为；Playwright（如启用）必须使用固定模拟 API 或默认阻断态，不得访问真实目标。前端生产构建输出 `frontend/dist/`，该目录和 `frontend/node_modules/` 不提交。ASP.NET Core 构建会检查 `frontend/dist/index.html`，避免静默发布空白页面。前端自动化通过不等于现场业务验收，API 和安全边界保持不变。

`dotnet restore` 可能访问 NuGet。已具备完整缓存且本次无需还原时可以跳过，但验证记录必须明确写出“未执行 restore”及原因。构建成功、测试通过和现场业务结论必须分别记录，不得合并成一句“全部通过”。

标准质量门不得启动 Foundation、创建现场运行、访问内网目标、上传 `runtime/`，也不得读取或输出 `blackbox.config.local.json` 中的设备身份和现场值。

每次验证记录至少包含：

- 改了什么，以及为什么改；
- 执行了哪些命令，结果是通过、失败还是未执行；
- 哪些内容没有测试，以及原因；
- 是否影响目标访问、设备身份、场景 allowlist、重试和证据边界；
- 若执行现场验收，唯一 `run_id`、终态和证据目录是什么。

## 4. 变更与必做验证

| 变更类型 | 必做验证 | 还需同步 |
| --- | --- | --- |
| 修改 Validator 或 P0 断言 | 增加或更新对应正常、失败和边界单元测试；执行全量离线测试 | 契约变化时同步 [`BLACKBOX.md`](./BLACKBOX.md)；易变现场状态只同步 handoff |
| 修改 Options、allowlist、监听地址、门禁、Transport 或 Execution | 执行 Options、Transport、Execution 相关测试；验证禁用态零目标请求、固定目标、固定 Header、串行和无自动重试；执行全量离线测试 | 同步 [`AGENTS.md`](../AGENTS.md)、[`BLACKBOX.md`](./BLACKBOX.md) 和相关启动说明 |
| 修改 `BlackboxRunManager` 或运行状态映射 | 覆盖单活动运行、取消、各终态及最终提交；执行全量离线测试 | 状态或 API 契约变化时同步 [`BLACKBOX.md`](./BLACKBOX.md) |
| 修改证据格式、EvidenceStore、路径或脱敏 | 覆盖创建、追加、最终写入、读取、两份 SHA-256 绑定、提交后不可写、重复提交、篡改隔离、秘密脱敏；执行全量离线测试 | 同步证据字段、目录和 fail-closed 规则 |
| 修改旧 `wwwroot` 页面（仅迁移对照） | 保留现有未提交修改并与 React 页面逐项对照；生产质量门以 `frontend/` 类型检查、Lint、测试和构建为准 | 旧页面不再作为生产构建输入；页面检查不能写成后端 PASS |
| 修改 `frontend/` React 页面、API 类型或查询逻辑 | 执行 `npm run typecheck --prefix .\frontend`、`npm run lint --prefix .\frontend`、`npm run test --prefix .\frontend`、`npm run build --prefix .\frontend`；必要时执行使用模拟数据的 Playwright 测试 | 不访问真实目标，不把前端测试或页面显示写成现场业务 PASS；API 路径和字段语义不得改变 |
| 修改本机 API 路由或响应模型 | 覆盖允许与拒绝路径、请求体只接受登记 `scenario_id`、查询和取消行为；执行全量离线测试 | 同步 [`README.md`](../README.md)、[`BLACKBOX.md`](./BLACKBOX.md) 和 [`REPO_MAP.md`](./REPO_MAP.md) |
| 修改配置示例、配置键或 `runtime_root` | 执行 Options 和路径策略测试；确认源码默认 `blackbox_enabled=false`、默认目标地址为空、越界路径回退或拒绝 | 配置变化后必须重启已确认属于本项目且获准重启的进程，再读取 `/api/status` 和 `/api/scenarios`；不得输出本机秘密 |
| 修改启动脚本、工作目录或监听方式 | 先检查 `43120` 监听进程归属；验证从仓库根启动、工作目录、`127.0.0.1:43120`、配置读取和 runtime 归属 | 同步 [`README.md`](../README.md)、[`REPO_MAP.md`](./REPO_MAP.md) 和 handoff |
| 只修改文档 | 检查 Markdown 本地链接、命令、路径、术语和事实优先级；确认没有写入秘密或把历史结果写成当前结论 | 若当前状态变化，只改 handoff；稳定规则变化才改稳定文档 |

仓库卫生脚本为 `scripts/Test-RepositoryHygiene.ps1`，CI 会执行它。脚本只检查 Git 跟踪文件、源码默认值、登记场景、批准 remote、SDK 声明、Markdown 本地链接和明显秘密模式；不会读取 `blackbox.config.local.json`，不会访问目标服务，也不会扫描或上传 `runtime/`。

网页加载检查必须保持只读，不创建或取消运行。浏览器自动化不属于当前 Foundation 范围；人工页面检查或同源 GET 检查也不能替代后端证据复核。

测试数量会随覆盖变化。验证记录应写实际通过、失败和跳过数，不把某个固定数字当作永久质量门。

`.github/workflows/quality.yml` 在每次 `push` 和 `pull_request` 上执行同一质量门，并把 `quality` 作为合并前检查名。工作流只申请 `contents: read`，不读取本机配置、不启动服务、不访问目标、不上传 `runtime/`，Actions 依赖使用完整 commit SHA 固定。

前端回归测试使用 Node 内置 `node:test` 和本地 DOM 测试替身，不启动服务或浏览器，不访问目标：

```powershell
node --test .\tests\frontend\dashboard.test.mjs
```

当前覆盖首页加载、刷新反馈的首次/无变化/新结果状态、失败项默认展开，以及 P0-08 中文安全说明。它证明页面脚本的 DOM 状态流，不替代真实浏览器的布局、字体、网络或后端业务验收。

## 5. 默认阻断烟测

默认阻断烟测用于证明安全门禁有效，不是现场验收。它至少应确认：

1. `blackbox_enabled=false`，或其他必要门禁不满足；
2. Foundation 的 8 个步骤或 P1 只读场景的 5 个步骤全部为 `BLOCKED`；
3. `target_accessed=false`；
4. Transport 或记录器观察到的目标请求数为 0；
5. 阻断原因明确且不包含设备身份或其他秘密。

如果本机现有 `blackbox.config.local.json` 已处于授权态，不得为了执行默认阻断烟测擅自改写、删除或回显该文件。优先通过离线测试中的临时 Options 实例验证默认门禁。

## 6. 现场黑盒验收

### 6.1 授权前提

开始前必须同时满足：

- 任务所有者或现场负责人已明确授权本次目标访问；
- 目标仍为 [`BLACKBOX.md`](./BLACKBOX.md) 登记的唯一批准地址；
- 已提供合法、专用且不得外泄的测试设备身份；
- 场景必须是当前代码已登记的固定场景；外部调用者只能提交 `scenario_id`，不能提交任意 URL、Header、Prompt、Command 或请求体；
- Release 质量门已通过，或验证记录已明确说明未执行项及风险；
- `43120` 的监听进程已核对可执行路径和命令行。未知进程不得终止，已有本项目进程不得重复启动；
- `/api/status`、`/api/scenarios` 显示的门禁、场景和当前活动运行符合预期。

配置文件、原始需求清单、历史 run、服务在线或之前的授权都不能自动构成本次执行授权。

### 6.2 执行规则

1. 配置变化后，按授权重启已确认属于本项目的进程，并重新读取 `/api/status` 和 `/api/scenarios`。
2. 只提交登记场景 `{ "scenario_id": "service.blackbox.foundation.v1" }`，不得扩展成任意 URL、endpoint、Header 或请求体代理。
3. 本次只创建一个新的 `run_id`。P0-01～P0-08 由执行器串行运行，自动重试次数保持为 0。
4. `202 Accepted` 只表示已入队。等待并读取终态，但不得用轮询结果覆盖或改写最终证据。
5. 只审阅脱敏摘要和最终提交文件，不输出完整响应正文、设备身份或秘密。
6. 任何未知结果、目标地址不符、运行归属不明或证据链不完整都必须停止，不得自动或手工重试。

### 6.3 PASS 判定

一次现场 Foundation 运行只有同时满足以下条件，才可记录为本次业务 PASS：

- 场景 ID 是 `service.blackbox.foundation.v1`；
- 运行已进入明确终态 `PASSED`，并有完整结束时间和非空 `final_commit_id`；
- P0-01～P0-08 八个步骤全部为 `PASSED`，每个登记断言均满足；
- `target_accessed=true`，证明该结论不是默认阻断或纯本地模拟结果；
- `result.json`、`events.jsonl` 和 `final.commit` 都属于同一 `run_id`；
- `final.commit` 绑定的 `result.json` 与 `events.jsonl` SHA-256 与实际文件一致；
- `run.completed` 的 `final_commit_id` 与最终提交一致，读取时没有篡改或隔离告警；
- 证据中没有完整响应正文、设备身份或其他秘密。

P0-08 是故意不带 `X-Device-MAC` 的安全负例。它收到 HTTP 400 是预期现象，但只有“HTTP 400”“明确缺少设备身份错误”“敏感配置字段为空”三项断言全部满足时，P0-08 才应为 `PASSED`。

任一 P0 步骤为 `FAILED`、`BLOCKED`、`INCONCLUSIVE`、`ERROR` 或 `CANCELLED` 时，整体不得写成 PASS。单个 HTTP 200、预期的 HTTP 400、页面显示、服务 `READY` 或历史 PASS 均不足以改变这一规则。

### 6.4 证据路径

从仓库根启动时，默认物理证据目录为：

```text
runtime/blackbox-runs/runs/<run_id>/
```

一次最终提交公开的文件只有：

- `result.json`：运行、步骤、断言和脱敏观察摘要；
- `events.jsonl`：按时间追加的脱敏生命周期事件；
- `final.commit`：绑定前两份文件 SHA-256 的最终提交 marker。

最终提交顺序是先写结果，再追加 `run.completed`，最后写 `final.commit`。最终提交完成后文件不可变；缺少 marker、ID 不匹配、SHA 不匹配或提交后被篡改时，应 fail-closed 为 `ERROR / FINAL_EVIDENCE_NOT_COMMITTED`，不能继续沿用原 PASS。

当前或最近一次现场 `run_id`、绝对证据路径和复核结果写入 [`NEXT_SESSION_HANDOFF.md`](./NEXT_SESSION_HANDOFF.md)，不要固化在本文档中。`runtime/` 必须保留在本机且不得提交到 Git。

### 6.5 未知结果处理

下列情况至少属于未知或不可接受结果：超时、连接中断、响应过大、没有明确终态、目标地址不符、运行归属不明、缺少最终提交、SHA 不一致、读取被隔离或执行器异常。

处理顺序：

1. 立即停止本次验收，不创建第二个运行；
2. 保留当前 `run_id`、现有证据文件和服务日志，不清理或改写；
3. 按契约记录实际终态：通常为 `INCONCLUSIVE` 或 `ERROR`，目标明确响应但断言不符时为 `FAILED`；
4. 在 handoff 中记录已知事实、未确认事项、证据路径和解除条件，不把推测写成根因；
5. 完成原因确认、契约或实现修复、离线回归并获得新的现场授权后，才允许创建新的唯一运行。

无自动重试是证据边界的一部分。重复运行可能掩盖瞬时失败、改变服务状态或造成证据归属混乱，不能被当作恢复手段。

## 7. 本地验证与现场结论分离

验证报告应把结果至少分成以下两栏：

| 结论类别 | 推荐写法 | 禁止写法 |
| --- | --- | --- |
| 本地质量门 | “Release 构建通过；全量离线测试通过；假 Transport 未访问目标。” | “系统已验收通过。” |
| 默认阻断烟测 | “禁用态 8 个步骤均 BLOCKED，目标请求数为 0。” | “Foundation 接口正常。” |
| 人工网页检查 | “首页可加载并能展示已有运行摘要。” | “后端业务 PASS。” |
| 现场黑盒验收 | “唯一 `run_id=<id>` 为 PASSED，P0-01～P0-08 全部满足，最终证据链一致。” | “之前跑通过，所以当前仍然通过。” |

现场 PASS 只描述该 `run_id`、该时间、该批准目标和当前契约下的结果，不承诺长期稳定性。服务契约、目标版本、配置、校验器或证据规则发生变化后，应先更新离线回归，再根据授权决定是否执行新的现场验收。

推荐记录模板：

```text
改动：
原因：
离线验证：Release build <结果>；xUnit <通过>/<总数>
网页检查：已执行 / 未执行（原因）
默认阻断烟测：已执行 / 未执行（原因）
现场验收：未执行 / run_id=<唯一 ID>，状态=<终态>
证据：<本机相对路径或受控内部位置>
未测试：
安全边界影响：无 / <说明>
```
