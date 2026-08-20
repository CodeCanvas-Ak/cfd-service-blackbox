# CFD Service Blackbox 下一会话交接

更新时间：2026-08-20（Asia/Shanghai）。

## 当前结论

项目已从 `C:\Users\w_ankaieryasen\Desktop\cfd-proof-runner` 抽离到：

```text
C:\Users\w_ankaieryasen\Desktop\cfd-service-blackbox
```

源码、测试、启动脚本、配置示例、Foundation 契约文档、原始需求清单以及原有本机 `bin/obj/runtime` 生成物均已保留。新目录有独立解决方案 `CFDServiceBlackbox.sln`，与 `CFDProofRunner` 没有 C# 项目引用或运行时依赖。Git 已初始化为 `main`，唯一远端 `origin` 是私有 `https://github.com/CodeCanvas-Ak/cfd-service-blackbox.git`。

当前实现覆盖 Foundation P0-01～P0-08、固定 loopback API、精确目标 allowlist、单活动运行、取消、脱敏摘要以及 `result.json`/`events.jsonl`/`final.commit` 最终证据提交。默认未启用目标访问。

## 当前证据边界

- 2026-08-20 抽离后已完成独立 `dotnet restore`、Release 构建和测试：构建 0 warning / 0 error，离线测试 41/41 通过。
- 2026-08-20 初始项目内容已提交并上传到私有 `origin/main`；本地 `main` 跟踪 `origin/main`。
- 抽离时确认 `127.0.0.1:43120` 没有监听进程。
- 根目录已创建 Git 忽略的 `blackbox.config.local.json`；按用户明确授权，长期使用本机唯一活动物理网卡身份作为测试设备身份。实际值不得回显、提交或写入报告。
- `src/CFDServiceBlackbox/runtime/blackbox-runs/` 下保留了两个历史本机 run：`480a1d51-3491-433e-b5a7-197e0e8b1484` 与 `80cea280-296a-424a-a156-e8edc2680a12`。两者均为 `BLOCKED / BLACKBOX_NOT_ENABLED`、`target_accessed=false`，且存在 `final.commit`；它们证明默认门禁阻断，不是第三方服务业务 PASS，也不得提交或公开。
- 用户已明确授权使用本机及其设备身份长期做内部现场测试；这不构成自动重试、Command、AI、浏览器自动化或扩大 Foundation 范围的授权。
- 2026-08-20 增加了根目录 `wwwroot/` 只读验证首页，展示本机状态、能力边界、登记场景和历史运行；页面只调用同源 GET API，不创建运行或访问目标服务。
- 首页变更完成后重新通过 restore、Release build（0 warning / 0 error）和 41/41 xUnit；实际 `GET /` 返回 200 HTML，应用内浏览器可视检查通过。
- 已修正根启动脚本：`dotnet run --project` 会把应用 cwd 改到源码项目目录，导致根配置/runtime 归属错误；脚本现在先构建 Debug apphost，再从仓库根直接启动。
- 当前服务由根启动脚本在授权态后台运行，监听 PID 为 `5816`；`/api/status` 为 `READY`、`target_access_enabled=true`、`target_service_configured=true`、阻断原因为空。停止前仍须重新核对 PID、可执行路径和命令行，不能仅依赖本快照。
- 2026-08-20 只提交了一次现场 Foundation 运行：`run_id=27751010-5825-4a9e-95e6-4f19e986038a`。目标被访问，P0-01～P0-07 通过；P0-08 返回预期 HTTP 400 和 `missing X-Device-MAC`，但 `sensitive_key_fields_empty=false`，因此整体为 `FAILED / FOUNDATION_CONTRACT_FAILED`，不是业务 PASS。
- 该 run 的 `result.json`、`events.jsonl`、`final.commit`、两份 SHA-256 与 `run.completed.final_commit_id` 已完成一致性复核。完整响应正文未保存或输出。不得自动重试；再次运行前先明确 P0-08 是服务端仍返回非空敏感字段，还是当前字段名启发式需要按正式 schema 收窄。
- 首页已改为用户视角的“本机服务检查中心”：首屏直接显示最近结果、7/8 通过数、8 项中文检查名称和逐条断言；失败的 P0-08 默认展开。点击“获取最新结果”会持续显示“当前已是最新结果”或“发现新的检查结果”。首页静态资源已设置 `no-store/no-cache`，避免新旧页面缓存混用。

## 下一步

1. 从新项目根阅读 `AGENTS.md`、`REPO_MAP.md` 和 `docs/BLACKBOX.md`。
2. 重新核对 `43120`，不要停止未知进程。
3. 如源码有变化，重新运行独立解决方案的 restore、Release build 和 test。
4. 如果只做默认安全态烟测，使用 `Start-CFDServiceBlackbox.ps1`，只访问本机 `43120` 的 `/api/status` 与 `/api/scenarios`。
5. 保留未跟踪的 `blackbox.config.local.json`，不要打印、提交或替换其中的设备身份。
6. 在明确 P0-08 当前响应 schema 前不重跑；真实 Foundation 运行每次只创建一个唯一 `run_id`，未知结果时停止，不重试。

## 未完成和待确认

- 是否需要为新私有仓库增加分支保护、CI、Dependabot 和 CODEOWNERS。
- P0-08 的正式缺身份响应 schema，以及 `sensitive_key_fields_empty=false` 属于真实敏感字段风险还是字段名启发式误报。
- 修复或澄清 P0-08 后的下一次现场 Foundation 结果；当前只有一次 7/8、整体 FAILED 的可复盘证据。
- 是否需要独立质量门脚本、仓库卫生脚本和启动器身份自动测试。

Status: partial
