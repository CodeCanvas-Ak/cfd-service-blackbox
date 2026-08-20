# 任务交接文档

更新时间：2026-08-20（Asia/Shanghai）。

## 1. 任务目标

维护从 `cfd-proof-runner` 抽离出的独立本机服务黑盒项目 `cfd-service-blackbox`，用固定场景 `service.blackbox.foundation.v1` 串行验证 Foundation P0-01～P0-08，并以脱敏、可复核的本机证据判断整体结果。

当前阶段的直接目标不是扩大测试范围，而是先澄清唯一一次现场运行中 P0-08 的失败口径：确认目标服务的正式缺身份响应 schema，再判断应修复服务端响应还是收窄本项目的敏感字段检测器。

## 2. 工作环境

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`
- 来源项目：`C:\Users\w_ankaieryasen\Desktop\cfd-proof-runner`，两者现已独立；本项目没有对来源项目的 C# 引用或运行时依赖。
- 系统与工具：Windows、PowerShell、.NET SDK `8.0.423`。
- 解决方案：`CFDServiceBlackbox.sln`。
- 本机入口：`http://127.0.0.1:43120/`。
- Git：`main` 跟踪私有 `origin/main`；本次审计开始时 `HEAD = origin/main = 1a9a8a5`，工作区干净。
- 当前监听快照：PID `5816`，可执行文件为 `C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox\src\CFDServiceBlackbox\bin\Debug\net8.0\CFDServiceBlackbox.exe`。PID 和进程状态易变，每次操作前必须重新核对路径与命令行。
- 根目录存在被 Git 忽略的 `blackbox.config.local.json`。用户已授权长期使用本机设备身份进行内部现场测试；身份值不得回显、提交或写入报告。

## 3. 已完成内容

- 完成独立项目抽离：源码、测试、启动脚本、配置示例、Foundation 契约文档、原始清单和本机生成物均已保留。
- Git 已初始化并同步到批准的私有远端；最新同步提交为 `1a9a8a5 feat: make dashboard results user-focused`。
- 实现固定 loopback API、精确目标 allowlist、单活动运行、取消、脱敏摘要，以及 `result.json`、`events.jsonl`、`final.commit` 最终证据提交。
- 根启动器已从会改写工作目录的 `dotnet run --project` 改为：先构建 Debug apphost，再以仓库根为工作目录直接启动，保证本机配置和 `runtime_root` 归属正确。
- 已实现用户视角的“本机服务检查中心”：首屏显示最近一次结论、`7/8` 通过数、8 项中文检查名和逐条断言；P0-08 默认展开；“获取最新结果”会明确反馈加载中、当前已是最新、发现新结果或读取失败。页面只读取同源 GET API，不创建或取消运行。
- `Program.cs` 已为首页资源设置 `no-store/no-cache`，并加入 CSP、`Referrer-Policy` 和 `X-Content-Type-Options` 等响应头。
- 最近一次自动化质量验证为 Release 构建 0 warning / 0 error、xUnit `41/41` 通过。复现命令：

  ```powershell
  dotnet restore .\CFDServiceBlackbox.sln
  dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
  dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
  ```

- 只提交过一次授权态现场 Foundation 运行：`run_id=27751010-5825-4a9e-95e6-4f19e986038a`。证据目录：

  ```text
  C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox\runtime\blackbox-runs\runs\27751010-5825-4a9e-95e6-4f19e986038a\
  ```

  该目录内 `result.json`、`events.jsonl`、`final.commit`、两份 SHA-256 与 `run.completed.final_commit_id` 已完成一致性复核；完整响应正文未保存或输出。

## 4. 当前状态

- 服务当前为 `READY`，`target_access_enabled=true`、`target_service_configured=true`、`active_run_id=null`、阻断原因为空。
- 现场运行整体为 `FAILED / FOUNDATION_CONTRACT_FAILED`，`target_accessed=true`，不是业务 PASS。
- P0-01～P0-07：`PASSED`。
- P0-08：`FAILED`；`http_400=true`、`missing_device_error=true`、`sensitive_key_fields_empty=false`。
- 根 `runtime/blackbox-runs/` 有上述唯一现场运行。`src/CFDServiceBlackbox/runtime/blackbox-runs/` 还保留两个旧的默认阻断历史运行；它们只证明 `BLACKBOX_NOT_ENABLED` 门禁有效，不能当作第三方服务 PASS。
- 当前没有活动运行，且失败后没有自动重试。
- 本轮只更新文档，不修改源码、配置、运行证据或服务状态。

## 5. 当前阻塞点

症状：P0-08 的 HTTP 400 和缺少设备身份错误均符合预期，但 `sensitive_key_fields_empty=false`，导致整体仅通过 7/8。

已做检查：已复核最终证据提交链和脱敏摘要，确认该失败属于当前唯一现场 run；没有保存或输出完整响应正文，也没有再次运行。

可能原因：

1. 目标服务的缺身份响应确实包含不应返回的非空敏感字段；
2. 当前验证器对 `key`、`token`、`provider` 等字段名的启发式过宽，把合法非秘密字段误判为敏感值。

缺失前提：目标服务正式的 P0-08 缺身份响应 schema，以及“敏感字段必须为空”的精确字段清单和嵌套规则。

解除条件：先取得或确认正式 schema；若服务响应越界则修复服务端，若验证器误报则用明确字段清单收窄检测并补离线回归。完成后只发起一次新的唯一 `run_id` 现场运行，未知结果时停止，不重试。

## 6. 下一步计划

### 立即执行

1. 先对照 `docs/BLACKBOX.md`、`BlackboxResponseValidator.cs` 和现有脱敏断言，整理 P0-08 当前判定规则，不读取或打印本机设备身份。
2. 向服务契约负责人确认缺身份响应的正式 schema；在得到口径前不重跑 Foundation。
3. 若修改源码，执行 restore、Release build 和 41 项测试，并把自动化结果与现场业务结论分开记录。

### 需要用户确认

- P0-08 的正式敏感字段清单由目标服务契约提供，还是由本项目维护者在 `docs/BLACKBOX.md` 中先形成内部版本化口径。
- 是否启动私有仓库治理工作：分支保护、CI、Dependabot、CODEOWNERS。

### 后续优化

- 增加独立质量门、仓库卫生检查和启动器身份自动测试。
- 为首页的刷新反馈、失败项展开和中文状态映射增加前端自动化测试；当前 41 项 xUnit 不覆盖浏览器交互。
- 评估是否需要安全停止脚本；任何实现都必须保留“不停止未知进程”的边界。

## 7. 绝对不要踩的坑

- 不得输出、提交、替换或删除 `blackbox.config.local.json` 中的设备身份和其他现场值。
- 当前本机配置是授权态；运行启动脚本不会自动变回默认安全态。不得为了“默认烟测”擅自改写或删除配置。
- 不得重复启动已在监听的服务；不得仅凭端口或旧 PID 停止进程。必须先核对可执行路径和命令行，未知进程绝不终止。
- P0-08 未澄清前不得重跑；项目无自动重试，未知结果必须停止。
- 不得把 HTTP 200、`202 Accepted`、服务在线、单步通过、`status=completed`、7/8 或 41/41 离线测试写成整体业务 PASS。
- 不得扩展成任意 URL、endpoint、Header 或请求体代理，也不得加入 WebSocket、Command、AI、Skill/Plugin、Provider 或浏览器自动化测试。
- 不得清理或提交 `runtime/`、`bin/`、`obj/` 和历史证据；不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。
- 不得从 `bin/` 或其他目录随意直接启动；应用工作目录会决定本机配置与相对 runtime 的归属。

## 8. 新 Agent 的启动步骤

1. 进入 `C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`，依次阅读 `AGENTS.md`、本文件、`REPO_MAP.md`、`docs/BLACKBOX.md`。
2. 执行 `git status --short --branch` 和 `git remote -v`，保留所有未提交内容。
3. 执行 `Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue`；有监听时继续核对 PID、可执行路径和命令行。
4. 只有确认没有监听时，才从仓库根运行 `.\Start-CFDServiceBlackbox.ps1 -StartupTimeoutSeconds 30`；已有本项目服务时不要重复启动。
5. 只读获取 `Invoke-RestMethod http://127.0.0.1:43120/api/status`、`/api/scenarios` 和 `/api/runs`，确认快照是否变化。
6. 第一项最有用的工作：定位 P0-08 当前敏感字段判定代码与契约缺口，形成不包含原始响应和秘密的 schema 问题清单；未明确口径前停止在这里，不创建新 run。

## 9. 事实与不确定性

### 已确认事实

- 项目已独立抽离，Git 私有远端、本地分支与最新提交同步。
- 根目录存在被忽略的授权态本机配置，但本文件没有读取或记录其设备身份值。
- PID `5816` 在本次审计时属于本仓库 Debug apphost，服务状态为 `READY`；该快照随进程生命周期变化。
- 唯一现场运行访问了目标服务，P0-01～P0-07 通过，P0-08 失败，整体为 `FAILED`。
- 该 run 的最终证据链一致，失败后未重试。
- 页面已改为用户结果面板，并有明确刷新反馈和禁止缓存策略。

### 未确认事项

- P0-08 正式缺身份响应 schema 和敏感字段精确清单。
- `sensitive_key_fields_empty=false` 是目标服务真实泄露风险，还是验证器字段名启发式误报。
- 澄清或修复后的下一次现场 Foundation 结果。
- 私有仓库是否需要增加分支保护、CI、Dependabot、CODEOWNERS，以及独立质量门和停止脚本。

## 10. 一句话交接摘要

项目已独立运行并完成一次授权态 Foundation，当前 7/8、整体 FAILED；下一 Agent 应先澄清 P0-08 正式 schema，未澄清前不要重跑或改动本机秘密配置。

Status: partial
