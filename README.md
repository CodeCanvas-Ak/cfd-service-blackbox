# CFD Service Blackbox

这是从 `cfd-proof-runner` 抽离出的独立 Windows/.NET 8 本机服务黑盒测试项目。它在 `127.0.0.1:43120` 提供最小 API，当前登记 Foundation P0-01～P0-08 和只读 P1-01～P1-05 两个固定场景。

项目默认 fail-closed：未创建本机配置、未启用开关或缺少授权的专用测试设备身份时，只能得到 `BLOCKED`，不会访问目标服务。完整安全、API、证据和现场顺序见 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)。

## 最短开始路径

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

未创建或未启用 `blackbox.config.local.json` 时，以默认安全态启动：

```powershell
.\Start-CFDServiceBlackbox.ps1
Invoke-RestMethod http://127.0.0.1:43120/api/status
Invoke-RestMethod http://127.0.0.1:43120/api/scenarios
```

启动后也可在浏览器打开 `http://127.0.0.1:43120/`。首页是只读验证面板，只展示本机状态、检查范围和历史运行；它不会自动创建运行或访问目标服务。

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
