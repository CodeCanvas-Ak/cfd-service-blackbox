# 任务交接文档

更新时间：2026-08-21（Asia/Shanghai）。

## 1. 任务目标

维护从 `cfd-proof-runner` 抽离出的独立本机服务黑盒项目 `cfd-service-blackbox`，用固定场景 `service.blackbox.foundation.v1` 串行验证 Foundation P0-01～P0-08，并以脱敏、可复核的本机证据判断整体结果。

当前阶段已完成 P0-08 误判修复和现场复验；最新 Foundation run 已通过。P1 首批只读场景 `service.blackbox.readonly.v1`（P1-01～P1-05）已完成第一次授权态现场运行，但结果为 FAILED，尚未重试。

## 2. 工作环境

- 项目根：`C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`
- 来源项目：`C:\Users\w_ankaieryasen\Desktop\cfd-proof-runner`，两者现已独立；本项目没有对来源项目的 C# 引用或运行时依赖。
- 系统与工具：Windows、PowerShell、.NET SDK `8.0.423`。
- 解决方案：`CFDServiceBlackbox.sln`。
- 本机入口：`http://127.0.0.1:43120/`。
- Git：`main` 跟踪私有 `origin/main`；当前 `HEAD = origin/main = 6fde59c`，工作区包含本轮尚未提交的源码、网页和文档整理改动，必须以实时 `git status --short --branch` 为准。
- 当前监听快照：PID `3928`，可执行文件为 `C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox\src\CFDServiceBlackbox\bin\Debug\net8.0\CFDServiceBlackbox.exe`。旧 PID `5816` 已在确认属于本项目并获得用户授权后停止；当前进程属于本项目。PID 易变，每次操作前仍需重新核对路径与命令行。
- 根目录存在被 Git 忽略的 `blackbox.config.local.json`。用户已授权长期使用本机设备身份进行内部现场测试；身份值不得回显、提交或写入报告。

## 3. 已完成内容

- 完成独立项目抽离：源码、测试、启动脚本、配置示例、Foundation 契约文档、原始清单和本机生成物均已保留。
- Git 已初始化并同步到批准的私有远端；最新同步提交为 `6fde59c docs: refresh handoff and repository map`。
- 实现固定 loopback API、精确目标 allowlist、单活动运行、取消、脱敏摘要，以及 `result.json`、`events.jsonl`、`final.commit` 最终证据提交。
- 根启动器已从会改写工作目录的 `dotnet run --project` 改为：先构建 Debug apphost，再以仓库根为工作目录直接启动，保证本机配置和 `runtime_root` 归属正确。
- 已实现用户视角的“本机服务检查中心”：首屏显示最近一次结论、逐项通过数、8 项中文检查名和逐条断言；P0-08 默认展开；“获取最新结果”会明确反馈加载中、当前已是最新、发现新结果或读取失败。页面只读取同源 GET API，不创建或取消运行。
- `Program.cs` 已为首页资源设置 `no-store/no-cache`，并加入 CSP、`Referrer-Policy` 和 `X-Content-Type-Options` 等响应头。
- 已把 P0-08 敏感字段检查收窄到明确敏感字段名和 `*_key`、`*_token`、`*_secret`、`*_password`、`*_credential` 后缀，并递归检查嵌套对象/数组；普通 `provider` 元数据和三个登记的布尔状态字段不再误报。网页失败项已明确说明不需要用户提供 Key、Token 或设备身份。
- 文档已集中到 `docs/`：稳定契约、当前 handoff、repo map 和 `reference/` 原始需求分开管理；根目录只保留 `AGENTS.md`、`README.md`、`LICENSE` 等标准入口和运行文件。`docs/README.md` 是统一索引，偏离稳定契约职责的第三方组件调研清单已删除。
- 已新增 `docs/TESTING.md`，统一测试分层、标准质量门、变更验证矩阵、默认阻断烟测、网页检查和现场 PASS/未知结果规则；稳定文档不固化当前 PID、测试数量或某次 `run_id`。
- 最近一次自动化质量验证为 Release 构建 0 warning / 0 error、xUnit `45/45` 通过。复现命令：

  ```powershell
  dotnet restore .\CFDServiceBlackbox.sln
  dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
  dotnet test .\CFDServiceBlackbox.sln -c Release --no-build --no-restore
  ```

- 已执行四次授权态现场 Foundation 运行；最新修复后 run 为 `run_id=05854f6f-cec5-4a90-9e49-3c8d5c4b2bb6`。证据目录：

  ```text
  C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox\runtime\blackbox-runs\runs\05854f6f-cec5-4a90-9e49-3c8d5c4b2bb6\
  ```

  该目录内 `result.json`、`events.jsonl`、`final.commit`、两份 SHA-256 与 `run.completed.final_commit_id` 已完成一致性复核；完整响应正文未保存或输出。前三次失败/诊断 run 仍作为历史证据保留。

- P1 首批已完成离线实现和回归：P1-01～P1-05 固定请求、独立场景、只读权限门禁、二进制模板正文丢弃；Skills/Plugins 尚未登记。当前只证明本地契约和安全边界，不构成 P1 目标服务业务 PASS。

- 已执行一次授权态 P1 现场运行：`run_id=d623e423-1b93-4e34-a71f-7a4fe7942a6f`，状态 `FAILED / P1_CONTRACT_FAILED`，`target_accessed=true`，最终提交 `e247afa4bbc5410c87b278b70674a261`。证据目录：`runtime/blackbox-runs/runs/d623e423-1b93-4e34-a71f-7a4fe7942a6f/`。P1-03、P1-04、P1-05 通过；P1-01 缺少软件/版本/Command 版本字段；P1-02 返回空 Command 列表。未保存或输出完整响应正文。

## 4. 当前状态

- 服务当前 PID `3928`；`/api/status` 为 `READY`，`target_access_enabled=true`、`target_service_configured=true`、`active_run_id=null`、阻断原因为空。
- 最新现场运行整体为 `PASSED / FOUNDATION_ALL_PASSED`，`target_accessed=true`。
- P0-01～P0-08：`PASSED`；P0-08 的 `http_400`、`missing_device_error`、`sensitive_key_fields_empty` 均为 `true`。
- 根 `runtime/blackbox-runs/` 有四次授权态现场运行；前三次失败/诊断 run 和本次通过 run 均保留。`src/CFDServiceBlackbox/runtime/blackbox-runs/` 还保留两个旧的默认阻断历史运行；阻断历史只证明 `BLACKBOX_NOT_ENABLED` 门禁有效，不能当作第三方服务 PASS。
- 当前没有活动运行，且失败后没有自动重试。
- P1 现场运行后当前服务为 `READY`，P1 权限门禁仍为启用状态；失败后没有自动重试。
- 本轮修改了 P0-08 校验器、四项离线回归、网页断言说明和文档结构，并增加了只记录字段路径/类型的 P0-08 脱敏诊断；没有修改配置或运行证据。已明确放行三个登记的布尔状态字段后，最新现场 run 通过。

## 5. 当前阻塞点

此前症状：P0-08 的 HTTP 400 和缺少设备身份错误符合预期，但三个布尔状态字段被旧规则误判，导致 `sensitive_key_fields_empty=false`。修复并重跑后已通过。

已做检查：已复核新 run `05854f6f-cec5-4a90-9e49-3c8d5c4b2bb6` 的最终证据提交链和脱敏摘要；P0-01～P0-08 全部通过，没有保存或输出完整响应正文。

可能原因：

1. 已确认并修复：`has_deepseek_key`、`has_jez_key`、`needs_key` 是布尔状态字段，不能按凭据值处理；
2. 其他未登记的 `*_key`、`*_token`、`*_secret` 等字段仍保持严格失败。

缺失前提：目标服务正式的 P0-08 缺身份响应 schema，以及“敏感字段必须为空”的精确字段清单和嵌套规则。

解除条件：P1-01 的正式响应字段口径、P1-02 空列表是否允许，以及对应目标服务连接/Executor 前置状态需由服务契约负责人确认；完成契约更新和离线回归后，才允许新的唯一 P1 run。

## 6. 下一步计划

### 立即执行

1. 保留 P1 唯一失败 run，不创建第二个运行；先确认 P1-01/P1-02 正式契约和现场前置状态。
2. 将本次通过 run 作为当前 Foundation 现场基线；不修改其最终证据。
3. 若服务契约变化，更新字段清单和离线回归后再执行新的唯一现场 run。
4. 若继续修改源码，执行 restore、Release build 和当前测试项目报告的全部测试，并把自动化结果与现场业务结论分开记录。

### 需要用户确认

- 目标服务负责人提供的 P0-08 正式响应 schema 和敏感字段路径清单。
- 是否启动私有仓库治理工作：分支保护、CI、Dependabot、CODEOWNERS。
- P1 现场授权前需确认 system/software、Command Registry 固定响应 schema，以及固定只读 Command ID 在目标服务中已登记。
- 本次 P1 失败后，必须先确认 P1-01 返回字段和 P1-02 空列表语义，再决定是否收窄断言或修复目标服务。

### 后续优化

- 增加独立质量门、仓库卫生检查和启动器身份自动测试。
- 为首页的刷新反馈、失败项展开和中文状态映射增加前端自动化测试；当前 45 项 xUnit 不覆盖浏览器交互。
- P1 首批只读场景已完成离线验证；Skills/Plugins 列表和详情仍未登记，不能写成已验收能力。
- 当前 P1 现场结论是 FAILED，不得写成 P1 已验收通过。

## 7. 绝对不要踩的坑

- 不得输出、提交、替换或删除 `blackbox.config.local.json` 中的设备身份和其他现场值。
- 当前本机配置是授权态；运行启动脚本不会自动变回默认安全态。不得为了“默认烟测”擅自改写或删除配置。
- 不得重复启动已在监听的服务；不得仅凭端口或旧 PID 停止进程。必须先核对可执行路径和命令行，并取得任务所有者明确授权；未知进程绝不终止。
- 未发生服务契约变化或新的明确授权时，不重复创建现场 run；项目无自动重试，未知结果必须停止。
- 不得把 HTTP 200、`202 Accepted`、服务在线、单步通过、`status=completed`、单个 P0/P1 通过或离线测试通过写成整体业务 PASS。
- 不得扩展成任意 URL、endpoint、Header 或请求体代理，也不得加入 WebSocket、Command 执行、AI、Skill/Plugin、Provider 或浏览器自动化测试。
- 不得清理或提交 `runtime/`、`bin/`、`obj/` 和历史证据；不得执行 `git reset --hard`、`git checkout --` 或 `git clean`。
- 不得从 `bin/` 或其他目录随意直接启动；应用工作目录会决定本机配置与相对 runtime 的归属。

## 8. 新 Agent 的启动步骤

1. 进入 `C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox`，依次阅读 `AGENTS.md`、本文件、`REPO_MAP.md`、`BLACKBOX.md`。
2. 执行 `git status --short --branch` 和 `git remote -v`，保留所有未提交内容。
3. 执行 `Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue`；有监听时继续核对 PID、可执行路径和命令行。
4. 只有确认没有监听时，才从仓库根运行 `.\Start-CFDServiceBlackbox.ps1 -StartupTimeoutSeconds 30`；已有本项目服务时不要重复启动。
5. 只读获取 `Invoke-RestMethod http://127.0.0.1:43120/api/status`、`/api/scenarios` 和 `/api/runs`，确认快照是否变化。
6. 第一项最有用的工作：定位 P0-08 当前敏感字段判定代码与契约缺口，形成不包含原始响应和秘密的 schema 问题清单；未明确口径前停止在这里，不创建新 run。

## 9. 事实与不确定性

### 已确认事实

- 项目已独立抽离，Git 私有远端、本地分支与最新提交同步。
- 根目录存在被忽略的授权态本机配置，但本文件没有读取或记录其设备身份值。
- 旧 PID `5816` 已按用户授权停止；当前 PID `3928` 属于本项目并返回 `READY`。该快照随进程生命周期变化。
- 最新修复后 run `05854f6f-cec5-4a90-9e49-3c8d5c4b2bb6` 访问了目标服务，P0-01～P0-08 全部通过，整体为 `PASSED`。
- 最新 run 的最终证据链一致；本次只执行一次，没有自动重试。
- 页面已改为用户结果面板，并有明确刷新反馈和禁止缓存策略。

### 未确认事项

- P0-08 正式缺身份响应 schema 和敏感字段精确清单仍可由目标服务负责人补充，当前已用显式字段规则和脱敏诊断完成可复核验收。
- P1-01 正式返回字段及 P1-02 空列表语义尚未确认；P1 最新现场 run 为 FAILED，不能据此判定目标服务整体正常。
- 私有仓库是否需要增加分支保护、CI、Dependabot、CODEOWNERS，以及独立质量门和停止脚本。

## 10. 一句话交接摘要

项目已完成 P0-08 脱敏诊断、规则修复、文档归档和修复后现场验证；Foundation 最新基线通过，P1 首次现场 run 失败。下一 Agent 应保留 P1 唯一失败证据，先确认 P1-01/P1-02 契约，不得重试。

Status: complete
