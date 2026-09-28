# 本机运行 Runbook

## 1. 启动前

从仓库根检查监听、进程归属、Git 和 runtime 状态：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120,43121 -State Listen -ErrorAction SilentlyContinue
git status --short --branch
git remote -v
```

端口已占用时，核对 PID、可执行路径和命令行；未知进程不得停止。确认没有活动/未提交 run、磁盘未达严重阈值、调度授权和暂停状态可解释。除非本次明确授权，不得访问目标服务。

## 2. 启动与健康

日常运行优先从根目录执行 `& .\Start-CFDServiceBlackbox.ps1`，统一启动或安全复用 `43120` 后台和 `43121` 只读状态门户；顺序固定为后台先就绪、门户后启动。仅调试后台时可运行 `& .\Start-CFDServiceBlackboxBackend.ps1`，仅调试门户失联表现时可运行 `& .\Start-CFDStatusPortal.ps1`。随后只读取本机存活、就绪、指标、状态、场景、计划、运行历史和门户总览接口。存活仅说明进程响应；就绪还要求存储可写、单实例成立且坏状态被安全隔离；两者都不证明正式目标已验证。指标中的磁盘、坏证据、活动 run、调度暂停和通知状态用于值守，不构成 PASS。

运行认证浏览器场景时，必须用 `-AuthenticatedBrowserProfileDir` 传入与 `CFD_MONITOR_PROFILE_DIR` 相同的绝对路径，例如 `& .\Start-CFDServiceBlackbox.ps1 -AuthenticatedBrowserProfileDir 'C:\Users\<user>\AppData\Local\CFDServiceBlackbox\AuthMonitorProfile'`。若 43120 已是本项目进程，启动器会先安全重启它，使 Runner 继承 Profile；路径不会写入 API、日志或证据。

## 3. 暂停与安全停止

发现未知终态、证据损坏、磁盘严重、授权过期或计划异常时：保持/切换调度暂停，不开始新 run，记录非秘密 event ID、相关 `run_id/scenario_id/case_id` 和本机时间。通知只允许企业批准的内部渠道；当前没有批准渠道时保持 `DISABLED`，不得临时发送到个人服务。

停止前确认活动 run。若有活动 run，优先通过受控取消使其落入明确终态；结果不明时保留进程和现场并升级。只有进程已确认属于本项目且授权允许停止时才结束该 PID。通知、健康检查或后台失败绝不能触发目标请求重试。

## 4. 恢复

异常退出后重新启动会把未提交的 `PENDING/RUNNING` 收敛为 `INTERRUPTED`，不会补跑。证据损坏、未知 schema 或缺 marker 的既有终态保持隔离。先读取就绪详情和历史 warnings，再按 [`INCIDENT_RESPONSE.md`](./INCIDENT_RESPONSE.md) 处置；不要手改原证据。

runtime 备份/恢复使用 [`RUNTIME_BACKUP_RESTORE.md`](./RUNTIME_BACKUP_RESTORE.md)，升级/回滚使用 [`RELEASE.md`](./RELEASE.md)。恢复文件校验、本机启动和 API 可读仍只是恢复技术验收，不是现场业务验收。

## 5. 值守记录最小字段

记录版本/commit、启动时间、PID 与可执行路径、runtime 根的脱敏引用、存活/就绪结论、磁盘余量、隔离证据数、活动 run、计划暂停原因、通知状态和处置引用。不得记录能力值、Token、完整设备身份、响应正文或完整安装包 hash。
