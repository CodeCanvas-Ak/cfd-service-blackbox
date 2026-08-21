# CFD Service Blackbox Agent 指南

本目录是从 `cfd-proof-runner` 抽离出的独立本机服务黑盒测试项目。先保护本机现场，再从本文件路由到权威文档。易变状态只写入 [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)。

项目为企业内部私有、专有软件，必须遵守 [`LICENSE`](./LICENSE)、企业政策和适用的保密及知识产权协议。不得上传到公共服务、个人仓库、个人网盘或未经企业批准的服务。

当前批准的唯一远端是私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。新增或替换 remote、改为公开仓库、fork、force-push 或删除远端内容仍需所有者明确授权。

## 修改前保护现场

从项目根目录执行：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
if (Test-Path -LiteralPath .git) {
    git status --short --branch
    git remote -v
}
```

端口被占用时先核对监听进程的可执行路径和命令行。只有在已确认进程属于本项目且得到本任务所有者明确授权后，才可停止该进程；未知进程不得终止。保留现有 `runtime/`、`bin/`、`obj/`、测试输出和未提交改动，除非用户明确要求清理。不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。

## 固定安全边界

- 本机 API 固定监听 `127.0.0.1:43120`。
- 当前实现支持 `service.blackbox.foundation.v1` 的 P0-01～P0-08，以及单独的 `service.blackbox.readonly.v1` 首批 P1-01～P1-05；Skills/Plugins 查询仍未登记。
- 默认 `blackbox_enabled=false`，且源码默认目标地址为空；没有明确现场授权、批准目标和合法专用测试设备身份时不得访问目标服务。
- 外部 API 只接受登记过的 `scenario_id`，不得扩展成任意 URL、endpoint、Header 或请求体代理。
- 不执行 WebSocket、Command 运行/执行、AI、Skill/Plugin 安装删除、会话删除、Provider 配置或浏览器自动化；P1 仅登记只读 Registry 查询。
- 请求串行、无自动重试。未知结果时停止，不得把重试当作恢复手段。
- `202 Accepted`、HTTP 200、服务在线、单个步骤成功或 `status=completed` 都不是业务 PASS。
- 本地模拟测试和默认阻断烟测不能写成第三方服务现场 PASS。
- 不记录或公开完整响应正文、设备身份、Prompt、Token、Provider Key、安装包完整 hash 或其他秘密。

## 事实优先级与文档路由

冲突时依次核对：当前源码和测试、本次唯一 `run_id` 证据、[`docs/BLACKBOX.md`](./docs/BLACKBOX.md)、[`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)、[`README.md`](./README.md)。

| 任务 | 先读 |
| --- | --- |
| 当前状态与阻塞 | [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md) |
| 安装、启动和常用命令 | [`README.md`](./README.md) |
| 场景、安全、API 和证据契约 | [`docs/BLACKBOX.md`](./docs/BLACKBOX.md) |
| 测试分层、质量门和现场验收 | [`docs/TESTING.md`](./docs/TESTING.md) |
| 代码入口、模块关系和调试路线 | [`docs/REPO_MAP.md`](./docs/REPO_MAP.md) |
| 原始需求边界 | [`docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md`](./docs/reference/ORIGINAL_REQUIREMENTS_V0.1.md) |

原始清单和交接文档只提供需求背景，不构成现场联网、配置写入或真实运行授权。

## 验证底线

项目固定使用 .NET SDK `8.0.423`。源码或安全边界变化后至少执行：

```powershell
dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

`dotnet restore` 可能访问 NuGet；已具备缓存且无需还原时可跳过。运行服务前必须再次确认 `43120` 无未知监听。配置变化后重启进程，并重新读取 `/api/status` 和 `/api/scenarios`。

应用以当前工作目录决定 `blackbox.config.local.json` 和相对 `runtime_root` 的位置；优先用根目录下的 [`Start-CFDServiceBlackbox.ps1`](./Start-CFDServiceBlackbox.ps1)，不要从 `bin/` 或其他目录随意直接启动并混淆证据归属。
