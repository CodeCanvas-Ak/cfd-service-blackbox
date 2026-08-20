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
- 未发现根目录 `blackbox.config.local.json`。
- `src/CFDServiceBlackbox/runtime/blackbox-runs/` 下保留了两个历史本机 run：`480a1d51-3491-433e-b5a7-197e0e8b1484` 与 `80cea280-296a-424a-a156-e8edc2680a12`。两者均为 `BLOCKED / BLACKBOX_NOT_ENABLED`、`target_accessed=false`，且存在 `final.commit`；它们证明默认门禁阻断，不是第三方服务业务 PASS，也不得提交或公开。
- 当前没有第三方服务现场授权、专用测试设备身份或可复盘的当前现场业务 PASS。
- 2026-08-20 增加了根目录 `wwwroot/` 只读验证首页，展示本机状态、能力边界、登记场景和历史运行；页面只调用同源 GET API，不创建运行或访问目标服务。
- 首页变更完成后重新通过 restore、Release build（0 warning / 0 error）和 41/41 xUnit；实际 `GET /` 返回 200 HTML，应用内浏览器可视检查通过。
- 当前服务由根启动脚本在默认安全态后台运行，监听 PID 为 `16700`；`/api/status` 为 `READY`、`target_access_enabled=false`、`target_service_configured=false`、`BLACKBOX_NOT_ENABLED`。停止前仍须重新核对 PID、可执行路径和命令行，不能仅依赖本快照。

## 下一步

1. 从新项目根阅读 `AGENTS.md`、`REPO_MAP.md` 和 `docs/BLACKBOX.md`。
2. 重新核对 `43120`，不要停止未知进程。
3. 如源码有变化，重新运行独立解决方案的 restore、Release build 和 test。
4. 如果只做默认安全态烟测，使用 `Start-CFDServiceBlackbox.ps1`，只访问本机 `43120` 的 `/api/status` 与 `/api/scenarios`。
5. 只有获得明确现场授权、批准目标和合法专用测试设备身份后，才创建未跟踪的 `blackbox.config.local.json`。
6. 真实 Foundation 运行每次只创建一个唯一 `run_id`；未知结果时停止，不重试。

## 未完成和待确认

- 是否需要为新私有仓库增加分支保护、CI、Dependabot 和 CODEOWNERS。
- 第三方目标服务当前是否在线并符合 P0 契约。
- 现场 Foundation 的真实业务结果。
- 是否需要独立质量门脚本、仓库卫生脚本和启动器身份自动测试。

Status: partial
