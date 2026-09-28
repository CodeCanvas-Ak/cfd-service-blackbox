# CFD Service Blackbox Agent 指南

本目录是独立的本机服务黑盒测试项目，也是 Revit Executor 正式服务器切流验收中的自动化与证据组件。先保护本机现场，再按事实类型路由到权威文档。易变状态只写入 [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)。

项目为企业内部私有、专有软件，必须遵守 [`LICENSE`](./LICENSE)、企业政策和适用的保密及知识产权协议。不得上传到公共服务、个人仓库、个人网盘或未经企业批准的服务。

当前批准的唯一远端是私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。新增或替换 remote、改为公开仓库、fork、force-push 或删除远端内容仍需所有者明确授权。

## 修改前保护现场

从项目根目录执行：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43121 -State Listen -ErrorAction SilentlyContinue
if (Test-Path -LiteralPath .git) {
    git status --short --branch
    git remote -v
}
```

端口被占用时先核对监听进程的可执行路径和命令行。已确认属于本项目的进程可按持续执行授权为构建、重启和运行态复核而停止；未知进程不得终止。保留现有 `runtime/`、`bin/`、`obj/`、测试输出和未提交改动，除非用户明确要求清理。不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。

## 受保护分支与 PR

- 日常开发默认只进行本地 topic branch、验证和 Git commit；除非项目所有者明确要求更新远程、创建 PR 或合并，否则不要自动 push、建 PR、等待 CI 或合并。明确要求远端交付后，以下受保护分支与 PR 门禁全部生效。
- `main` 禁止直接推送；所有变更都必须先从最新 `main` 创建短生命周期 topic branch，再通过 PR 合并。
- PR 的必需检查是 `quality`；必须等待检查通过并解决讨论，按线性历史合并，不得用管理员权限绕过、force-push 或删除受保护分支。
- 推送前先核对 `origin`、当前分支和 Git 代理。若仓库配置仍指向未监听的 `127.0.0.1:7890`，只能对本次 `fetch` / `push` 使用命令级空代理覆盖，不得擅自修改永久 Git 配置。
- `Dependency governance` 当前因私有仓库未启用所需的付费 Dependency Graph / GitHub Advanced Security 能力而在 GitHub 上保持 `disabled_manually`；不得自行重新启用。恢复前必须由所有者明确授权，并确认仓库能力可用。停用期间仍必须通过 `quality`、Dependabot、锁文件、离线 SBOM/许可证清单和正式发布漏洞报告门禁。

完整的分支、代理预检、PR、检查和合并命令见 [`CONTRIBUTING.md`](./CONTRIBUTING.md)。不要先尝试直接推送 `main` 再根据报错补建 PR。

## 当前正式目标与版本

- 当前唯一 canonical 正式入口是 `http://XZA000766616.lhwork.net/`，固定使用默认 HTTP 80。短主机、IP、旧 `:18000` 与 `http://10.30.1.106:8000/` 只属于历史部署或历史证据，不得进入当前客户端或正式监测配置。
- 正式服务器已完成当前版本切流；现场操作限定在批准的非生产项目或项目副本内。
- [`docs/reference/revit-executor-test-plan2.0.md`](./docs/reference/revit-executor-test-plan2.0.md) 是当前客户端与 Executor 验证基线、正式服务器接口、限制和切流标准的唯一权威输入；本文件不复制易变版本号。项目所有者与当前 Agent 是本项目当前开发维护主体；所有者 2026-09-09 授予的持续执行授权及其边界记录在 [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)，在所有者明确撤销或替代前持续有效。后续会话先读取该记录，不为同类安全动作重复请求确认，并把新的实际执行状态直接更新到交接文档。
- `production-next` 只保留为兼容下载路径，不是服务器名称或正式主下载入口；正式 Setup 与 Update ZIP 使用方案登记的 canonical 路径。

## 固定安全边界

- 本机 API 固定监听 `127.0.0.1:43120`。
- 内网只读状态门户固定监听 `127.0.0.1:43121`，只能由同机企业反向代理发布；不得直接代理 43120、控制能力、runtime 或任何写接口。
- 源码默认 `blackbox_enabled=false` 且目标地址为空。持续执行授权已覆盖方案登记的固定正式入口、公开只读合同、原持久浏览器 Profile 的认证监测、固定无工具文字 AI，以及批准测试项目/副本中的固定只读 Command；仍须满足对应门禁并生成脱敏证据。任意新目标、身份、Prompt、接口、写操作或越出登记轨道的访问不在该授权内。
- 外部 API 只接受登记过的 `scenario_id`，不得扩展成任意 URL、endpoint、Header、Command ID 或请求体代理。
- 请求串行、无自动重试。未知结果时停止；产品按协议重连不等于测试编排可以重试。
- 只读 Command、SSE 安全负例、SSO/受保护浏览器会话、WebSocket 入口或认证、客户端安装和 Revit 人工操作必须分轨、分门禁、分授权。某一轨道通过不能替代其他轨道。
- Command 只允许方案登记且在当前 Registry 中确认 `online`、`registered`、`non-destructive` 的 `GetCurrentDocumentInfoCommand`；破坏性 Command 一律不执行。
- SSE 安全负例只允许 `OPTIONS`、空对象和非法 JSON；固定无工具文字 AI 仅属于持久浏览器 Session 轨道，可按持续执行授权发送方案登记的固定文字，不接受任意 Prompt，也不把该轨道扩展为工具调用或 Revit Command。
- WebSocket 认证只使用安装包生成的专用测试身份或批准的一次性身份；不得手写、复制或复用生产 Credential、Token 或设备身份。
- 不执行 Skill/Plugin 安装删除、会话删除、Provider 配置、任意真实 AI 或服务器/XZA/VMware 配置修改；方案登记的固定无工具文字 AI 仅按上述认证轨道执行。
- `202 Accepted`、HTTP 200、服务在线、单个步骤成功或 `status=completed` 都不是完整业务 PASS。
- 本地模拟、默认阻断、单个 Runner 场景或历史 PASS 不能写成正式服务器切流后的完整业务验收 PASS。
- 不记录或公开完整响应正文、完整设备身份、Prompt、Token、安装包完整 hash 或其他秘密。Provider/API Key 只允许通过本机 loopback 控制面配置，并由当前 Windows 用户 DPAPI 加密持久化在运行时目录；不得进入日志、仓库证据、API 响应或前端展示。仓库证据只保存设备别名或脱敏指纹；完整现场值只能留在批准的受控位置。
- 状态门户只展示 `monitor-suite-v1` 已有结果和独立认证浏览器脱敏摘要，不得因浏览、刷新或启动门户而创建 run、访问正式目标或改变调度；认证摘要不计入八项总状态，数据缺失、过期或不可验证时必须显示 `UNKNOWN` 或未配置。

## 事实路由

不要把接口契约、实现状态、现场结果和当前机器状态混为一谈：

| 事实类型 | 权威来源 |
| --- | --- |
| 正式服务器当前接口、版本、限制和切流标准 | [`docs/reference/revit-executor-test-plan2.0.md`](./docs/reference/revit-executor-test-plan2.0.md) |
| Runner 已经实现的场景、请求和断言 | 当前源码和测试 |
| 某次现场实际发生的结果 | 该次唯一 `run_id` 的最终证据 |
| 当前监听、Git、阻塞和下一步 | [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md) |
| 本项目从正式方案派生的自动化契约 | [`docs/BLACKBOX.md`](./docs/BLACKBOX.md) |
| 测试分层、质量门和完整切流判定 | [`docs/TESTING.md`](./docs/TESTING.md) |
| 代码入口、模块关系和调试路线 | [`docs/REPO_MAP.md`](./docs/REPO_MAP.md) |

除 `docs/NEXT_SESSION_HANDOFF.md` 的“项目所有者持续执行授权”专节外，历史清单、普通配置和其他交接状态都不能单独构成本次现场执行授权；任何授权记录和单次结果也都不能直接构成切流后的完整业务验收 PASS。

## 避免重复和无谓膨胀

- 新增测试、脚本或文档入口前，先用 `rg` 搜索已有职责、名称、路径和调用方；已有权威来源优先更新原文件，不复制第二份入口、包装脚本或事实清单。
- 冗余审查不能只数 `rg` 命中或确认“有人 import”。先从真实生产根入口建立可达图：React 从 `main` / `App` / 路由和已注册导航开始，.NET 从 `Program` / DI / endpoint / hosted service 开始，脚本从启动器、CI、发布和运维调用开始。引用必须分为生产入口、测试、文档和候选模块内部自引用；只有后三类引用的自成代码岛，即使拥有专属测试，也仍是删除候选。文件可达不代表其中每个 export 或对象成员可达；CSS 还要核对完整 selector 组合、动态 `className` 和媒体规则，不能只搜单个类名。
- 已对外映射的 API endpoint、CLI 命令或运维脚本本身就是生产入口；“仓库内没有调用方”不能单独证明它是死代码。移除这类入口必须有项目所有者明确的退役决定，并同步记录破坏性变更、历史数据处置和回滚路径；不得把产品退役冒充成静态不可达清理。
- 文档描述不能单独证明实现仍在使用。源码和当前生产入口确认功能不可达后，应同步修正文档，而不是因旧文档仍写着该职责就保留死代码。
- 测试按边界分工：纯函数/解析和 API 契约放单元或客户端合同测试；跨组件数据流放组件/集成测试；真实浏览器的导航、视口、焦点和请求编排才放少量 E2E。不同层只有在验证不同边界时才重复同一主题。
- 每个新增测试必须说明一个现有测试没有覆盖的行为、失败模式或安全边界；只重复标题、文案、状态映射、loading/empty 快照或同一 mock 请求的测试应合并、参数化或删除，不以测试数量作为质量目标。
- `fail-closed`、秘密脱敏、来源/`run_id` 绑定和权限边界即使在多个层出现，也要写清各层独有的边界；不能用“同样返回 PASS/失败”作为重复或保留的唯一理由。
- 文档只保留一个现行细则；稳定兼容入口只有在外部调用方、发布包或回滚确实需要时才保留，并明确指向权威文件。脚本只有在拥有独立安全边界、执行环境或离线验证价值时才新增。
- 删除或合并前必须检查动态 import、反射、DI、配置绑定、MSBuild、PowerShell 字符串调用、仓库引用、CI/发布清单、兼容读取、回滚路径和安全覆盖；删除一个不可达模块时同步计算其专属 Hook、API 客户端、类型、校验器、样式、资源和测试的删除闭包。完成迁移后再删旧入口，并运行受影响的最小质量门。没有证据证明“无调用、无兼容、无独有风险”时只记录候选，不直接清理。
- 详细测试分层和去重规则见 [`docs/TESTING.md`](./docs/TESTING.md) 的“去重与测试归属”小节；本文件不再复制测试清单或易变数量。

## 验证底线

项目固定使用 .NET SDK `8.0.423`。源码或安全边界变化后至少执行：

```powershell
npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend

npm ci --prefix .\status-portal
npm run typecheck --prefix .\status-portal
npm run lint --prefix .\status-portal
npm run test --prefix .\status-portal
npm run build --prefix .\status-portal

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

`restore` 和 `npm ci` 可能访问依赖源；已有完整缓存且无需还原时可按 [`docs/TESTING.md`](./docs/TESTING.md) 记录跳过原因。运行服务前必须再次确认 `43120` 无未知监听。配置变化后重启进程，并重新读取 `/api/status` 和 `/api/scenarios`。

应用以当前工作目录决定 `blackbox.config.local.json` 和相对 `runtime_root` 的位置；优先用根目录下的 [`Start-CFDServiceBlackbox.ps1`](./Start-CFDServiceBlackbox.ps1)，不要从 `bin/` 或其他目录直接启动并混淆证据归属。
