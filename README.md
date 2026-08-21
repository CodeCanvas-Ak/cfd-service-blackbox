# CFD Service Blackbox

这是从 `cfd-proof-runner` 抽离出的独立 Windows/.NET 8 本机服务黑盒测试项目。它在 `127.0.0.1:43120` 提供最小 API，当前登记 Foundation P0-01～P0-08、Executor/Registry 前置只读 P0-09～P0-10、固定只读 Command 端到端 P0-09～P0-11 和 Agent Bridge 只读 P1-01～P1-05 四个固定场景。

项目默认 fail-closed：未创建本机配置、未启用开关或缺少授权的专用测试设备身份时，只能得到 `BLOCKED`，不会访问目标服务。完整安全、API、证据和现场顺序见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。

## 最短开始路径

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'

npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

前端源码位于 `frontend/`，使用 React、TypeScript 和 Vite。开发时可在 `frontend/` 执行 `npm run dev`，Vite 会把 `/api` 和 `/runtime/blackbox-runs` 代理到本机 `127.0.0.1:43120`；前端代码始终使用同源相对路径。生产构建输出到 `frontend/dist/`，由 ASP.NET Core 项目复制到应用输出目录的 `wwwroot/`。`frontend/node_modules/` 和 `frontend/dist/` 是构建产物，不得提交。

`.NET` 构建要求先存在 `frontend/dist/index.html`；缺少产物时会明确提示先执行上述前端安装和构建命令，不会静默发布空白页面。

未创建或未启用 `blackbox.config.local.json` 时，以默认安全态启动：

```powershell
.\Start-CFDServiceBlackbox.ps1
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
```

启动后也可在浏览器打开 `http://127.0.0.1:43120/`。首页由 React 生产构建提供，是本机验收工作区：默认只读取状态、场景和历史；用户明确点击已登记场景的“运行此场景”后，才会通过固定 `scenario_id` 创建一次运行，不接受任意 URL、Header 或请求体。

启动脚本会拒绝接管已占用的 `43120`。它不会覆盖现有本机配置；如果配置已处于授权态，启动后也会处于授权态。进程启动成功后会继续运行；停止前必须核对监听 PID、可执行路径和命令行属于本项目，并取得任务所有者明确授权。不要终止未知进程。

## 配置

只有在获得现场负责人明确授权后，才复制示例并填写本机未跟踪配置：

```powershell
Copy-Item .\blackbox.config.example.json .\blackbox.config.local.json
```

`blackbox.config.local.json` 和 `runtime/` 已被忽略，不得提交。配置键和门禁说明见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。不要把示例配置视为授权。

当前场景：

- `service.blackbox.foundation.v1`：P0-01～P0-08 Foundation 基线。
- `service.blackbox.readonly.v1`：P1-01～P1-05，只读查询软件状态、Command Registry 和模板元数据；需要显式只读权限，Skills/Plugins 尚未登记。
- `service.blackbox.executor-readonly.v1`：P0-09～P0-10，读取正式 Executor 在线状态和 `/api/capabilities/list` 的在线 Command 摘要；需要显式只读权限，不执行 Command。
- `service.blackbox.command-e2e.v1`：先读取 P0-09/P0-10，再尝试固定 `revit.Copilot.Context.GetCurrentDocumentInfoCommand`；请求不接受替换 Command，前置结果和执行结果分别记录。

## 阅读路线

1. [`AGENTS.md`](./AGENTS.md)：稳定安全和操作边界。
2. [`CONTRIBUTING.md`](./CONTRIBUTING.md)：分支、提交、质量门和 PR 规范。
3. [`docs/README.md`](./docs/README.md)：文档职责和统一索引。
4. [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)：当前状态和未完成事项。
5. [`docs/REPO_MAP.md`](./docs/REPO_MAP.md)：代码地图、入口、依赖和调试路线。
6. [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)：Foundation 契约和证据规则。
7. [`docs/TESTING.md`](./docs/TESTING.md)：测试分层、质量门和现场验收规则。
8. [`CONTRIBUTING.md`](./CONTRIBUTING.md)：分支、提交、质量门、文档同步和 PR 检查清单。
9. [`docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md)：原始需求参考，不是执行授权。

本目录已初始化独立 Git 仓库，默认分支为 `main`，唯一批准远端是私有 [`CodeCanvas-Ak/cfd-service-blackbox`](https://github.com/CodeCanvas-Ak/cfd-service-blackbox)。未经用户明确要求，不要新增或替换 remote、改为公开仓库、force-push、删除远端内容或创建对外发布。
