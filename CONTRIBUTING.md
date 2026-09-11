# 贡献与变更规范

`cfd-service-blackbox` 是企业内部私有项目。本文约束日常开发、文档和测试变更，即使由单人维护，也要让每次改动都能说明原因、验证范围和安全影响。

## 开始前：保护本机现场

从仓库根目录执行以下检查，并保留已有未提交改动、`runtime/`、构建输出和测试证据：

```powershell
Set-Location 'C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox'
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43121 -State Listen -ErrorAction SilentlyContinue
if (Test-Path -LiteralPath .git) {
    git status --short --branch
    git remote -v
}
```

端口被占用时，先核对监听 PID 的可执行路径和命令行。未知进程不得终止；只有确认属于本项目并取得本次任务所有者明确授权后，才可以停止已有进程。禁止使用 `git reset --hard`、`git checkout --` 或 `git clean` 清理现场。

## 分支与提交

`main` 是受保护分支，所有变更（包括小型文档修改）都必须通过 PR 合并。开始编辑或提交前，先同步 `main` 并创建短生命周期 topic branch；不要先在 `main` 上提交，也不要尝试直接推送 `main`：

日常开发协作默认只做到本地 topic branch：完成修改、验证和本地 Git commit 即可，不自动 push、创建 PR、等待 CI 或合并。只有项目所有者明确要求“更新远程”“发 PR”“合并”或同义操作时，才继续执行远端交付流程；届时仍必须遵守本文件的 origin、代理、quality 和受保护分支要求。

```powershell
git switch main
git fetch origin
git merge --ff-only origin/main
git switch -c docs/example-description
```

如果代理预检确认需要命令级空代理覆盖，则只给上面的 `fetch` 命令增加覆盖，具体见下一节。分支名使用以下前缀，并以简短英文描述结尾：

- `feat/<description>`：新增功能或契约能力
- `fix/<description>`：缺陷修复
- `docs/<description>`：只修改文档
- `test/<description>`：测试和测试夹具
- `chore/<description>`：不改变产品行为的仓库维护

提交消息使用 Conventional Commit 风格的小写类型：

- `feat:`、`fix:`、`test:`、`docs:`、`chore:`

每个提交聚焦一个可解释的改动。不要在提交中混入无关格式化、构建产物、现场运行结果或秘密。所有改动都通过 PR 合并到 `main`；不要使用管理员权限绕过、force-push 或删除受保护的 `main` 分支。

## 推送前的远端与代理预检

提交或推送前先确认当前不在 `main`、`origin` 仍是批准的私有仓库，并检查 Git 是否配置了代理：

```powershell
git status --short --branch
git remote get-url origin
git config --show-origin --get-regexp '^(http|https)\.proxy$'
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 7890 -State Listen -ErrorAction SilentlyContinue
```

若 Git 没有配置代理，或配置的代理正在监听，按正常命令执行。只有同时满足以下条件时，才使用一次性空代理覆盖：仓库配置指向 `http://127.0.0.1:7890`、该端口没有监听，并且当前网络允许直接访问已批准的 GitHub 私有仓库。不要为了推送修改仓库、全局或系统的永久代理配置。

```powershell
$topicBranch = (git branch --show-current).Trim()
git -c http.proxy= -c https.proxy= fetch origin
git -c http.proxy= -c https.proxy= push -u origin $topicBranch
```

如果直接访问也失败，应停止并报告网络阻塞，不要循环尝试不同代理、替换 remote 或改用其他外部服务。

## 质量门

源码、安全边界或测试变化后，从仓库根目录执行：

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
& .\scripts\Test-StatusPortalDeploymentTools.ps1

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
```

React 前端变化还要进行只读首页加载检查。Markdown 或链接变化要检查仓库内本地链接。仓库卫生检查由 `scripts/Test-RepositoryHygiene.ps1` 执行，CI 也会执行同一脚本。

版本或发布流程变化还要执行 `& .\scripts\Test-ReleaseVersion.ps1`；runtime 备份/校验/恢复工具变化还要执行 `& .\scripts\Test-RuntimeRecoveryTools.ps1`。正式发布、升级、runtime 备份/恢复分别遵循 [`docs/operations/RELEASE.md`](./docs/operations/RELEASE.md) 和 [`docs/operations/RUNTIME_BACKUP_RESTORE.md`](./docs/operations/RUNTIME_BACKUP_RESTORE.md)；发布包与备份只能进入企业批准的内部位置，不提交仓库。

质量门只证明本地构建、测试和安全检查结果。它不启动 Foundation、不访问内网目标、不创建现场运行，也不构成业务 PASS。现场验收必须遵循 [`docs/TESTING.md`](./docs/TESTING.md) 的授权、唯一 `run_id`、串行和无自动重试规则。

## 文档同步

改动时按职责同步文档，避免把易变状态写进稳定规范：

- 正式服务器当前接口、版本、限制或切流标准变化：先核对开发人员提供的 [`docs/reference/revit-executor-test-plan2.0.md`](./docs/reference/revit-executor-test-plan2.0.md)，再同步派生契约；该来源文档应保留原文和来源边界，不用旧现场结果反向改写。
- 场景、API、安全、证据字段变化：同步 [`docs/BLACKBOX.md`](./docs/BLACKBOX.md)；必要时同步 [`AGENTS.md`](./AGENTS.md)。
- 测试分层、质量门和验收规则变化：同步 [`docs/TESTING.md`](./docs/TESTING.md)。
- 入口、命令、路径或模块变化：同步 [`README.md`](./README.md) 和 [`docs/REPO_MAP.md`](./docs/REPO_MAP.md)。
- 当前 PID、最近运行、阻塞和未完成事项：只写 [`docs/NEXT_SESSION_HANDOFF.md`](./docs/NEXT_SESSION_HANDOFF.md)。

## 不得提交的内容

以下内容必须保持本地或使用受控的内部存储，不得提交到 Git、PR、Issue 或未经批准的外部服务：

- `blackbox.config.local.json`、设备身份、Token、Provider Key、Prompt 和完整响应正文；
- `runtime/` 下的现场运行证据、日志、缓存和本机状态；
- `frontend/node_modules/`、`frontend/dist/` 等前端依赖和构建产物；
- `bin/`、`obj/`、临时测试输出、用户目录绝对路径和安装包完整 hash；
- 私钥、证书、连接字符串、个人数据或其他企业秘密。

只记录脱敏摘要、必要的状态和受控证据路径。发现秘密泄露时立即停止传播，按企业内部流程轮换或撤销，并在 handoff 中记录不含秘密的处置状态。

## PR 检查清单

提交 PR 前请确认：

- 改动范围和动机清楚，未混入无关文件；
- 提交与推送发生在 topic branch，而不是 `main`，且 `origin` 仍是批准远端；
- 已完成代理预检；如使用空代理覆盖，只作用于本次命令，未修改永久配置；
- 已执行适用的 Release build、全量离线测试、网页语法或 Markdown 链接检查；
- 未访问未经授权目标，未启动现场 Foundation，未创建或重试现场运行；
- 未提交本机配置、`runtime/`、构建产物或秘密；
- 已同步相关契约、README、REPO_MAP 或 handoff；
- PR 描述填写风险、安全边界、验证结果，以及现场验收为“未执行”或唯一 `run_id`；
- CI `quality` 检查通过，讨论已解决。

PR 模板见 [`.github/PULL_REQUEST_TEMPLATE.md`](./.github/PULL_REQUEST_TEMPLATE.md)。推送 topic branch 后创建 PR，并等待检查完成：

```powershell
$topicBranch = (git branch --show-current).Trim()
gh pr create --base main --head $topicBranch
gh pr checks <PR_NUMBER> --watch
gh pr view <PR_NUMBER> --json mergeable,mergeStateStatus,statusCheckRollup
gh run view <FAILED_RUN_ID> --log-failed
```

最后一条命令只在检查失败时执行，`FAILED_RUN_ID` 可从 `gh pr checks` 输出链接或 GitHub Actions 页面取得。当前 `main` 的必需检查是 `quality`。

`Dependency governance` 当前在 GitHub 上保持 `disabled_manually`：个人私有仓库尚未启用其所需的付费 Dependency Graph / GitHub Advanced Security 能力，因此 PR 不应等待该检查，也不应反复重跑历史失败。工作流 YAML 保留为可恢复模板；只有所有者明确授权且仓库能力已可用时才允许重新启用。停用在线 Dependency Review 不等于依赖安全已通过，依赖变更仍必须经过 Dependabot、锁文件、`quality`、离线 SBOM/许可证清单，以及正式发布时的批准漏洞报告门禁，具体见 [`docs/security/SUPPLY_CHAIN.md`](./docs/security/SUPPLY_CHAIN.md)。

确认 PR 目标为 `main`、`quality` 通过、讨论已解决后，按线性历史合并。不要给 `gh pr merge` 添加 `--delete-branch`；远端分支删除仍需所有者明确授权。

```powershell
gh pr merge <PR_NUMBER> --rebase
git switch main
git fetch --prune origin
git merge --ff-only origin/main
git status --short --branch
```

如果预检确认本次必须使用空代理覆盖，只给上述 `fetch` 命令增加同样的 `-c http.proxy= -c https.proxy=`。合并完成后保留 CI、评审记录和干净工作区。远端 workflow 状态只能按所有者授权调整；查看当前状态使用 `gh workflow list --all`，不要根据仓库中的 YAML 文件推断它一定处于启用状态。
