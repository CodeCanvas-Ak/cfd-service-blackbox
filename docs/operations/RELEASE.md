# 内部发布、升级与回滚

## 1. 版本与制品不变量

- 仓库根目录 [`VERSION`](../../VERSION) 是唯一产品 SemVer 来源；.NET 构建从 `Directory.Build.props` 读取它，前端没有独立产品版本，前后端只随同一个发布包交付。
- 正式发布必须同时具备：干净工作区、HEAD 上匹配的 `v<version>` tag、内部发布包、sidecar manifest 和 SHA-256 index。tag 的创建和推送仍是所有者显式动作，脚本不会代办。
- `runner_version` 在发布构建中为 `<SemVer>+git.<12位commit>`（已有 build metadata 时追加 `.git.<commit>`），并与 manifest 的 commit、构建时间和包 SHA 对应。
- 候选包必须显式使用 `-AllowUnreleasedCandidate`，manifest 标记 `release_status=candidate`；候选包不得冒充正式版本。
- 发布、安装、本机启动或健康检查都不等于正式服务器现场 PASS，manifest 固定写 `field_acceptance=NOT_EXECUTED`。

## 2. 发布前门禁

1. 按 `CONTRIBUTING.md` 完成全量离线质量门；不得启动现场场景或读取本机秘密配置。生成锁定依赖清单/SBOM，并按 [`../security/SUPPLY_CHAIN.md`](../security/SUPPLY_CHAIN.md) 提供批准的漏洞报告；未豁免 high/critical 默认阻断正式发布。
2. 更新 `CHANGELOG.md` 的 `[Unreleased]`，确认兼容矩阵、升级说明和安全影响。
3. 执行 `& .\scripts\Test-ReleaseVersion.ps1`。
4. 在 runtime 已静止并取得批准存储位置后完成升级前备份，见 [`RUNTIME_BACKUP_RESTORE.md`](./RUNTIME_BACKUP_RESTORE.md)。
5. 在干净 Windows x64 环境验证默认无本机配置时保持阻断；不得为安装冒烟测试填入真实身份或访问正式目标。
6. 由所有者在代码/文档审阅后创建匹配 tag；新增/推送 tag 属于远端变更，不由本指南自动授权。

## 3. 构建内部包

脚本默认不还原依赖，以避免隐式访问依赖源。先在批准的依赖源或完整缓存下显式完成 `npm ci`、标准质量门，以及发布 RID 专用还原：

```powershell
dotnet restore .\src\CFDServiceBlackbox\CFDServiceBlackbox.csproj -r win-x64
```

普通解决方案 `dotnet restore` 只生成 `net8.0` assets，不能替代上面的 `net8.0/win-x64` 发布 assets；脚本会在构建前给出明确阻断，不生成半包。

开发阶段可生成候选包；没有批准漏洞报告时只允许 candidate：

```powershell
& .\scripts\Publish-InternalRelease.ps1 -AllowUnreleasedCandidate
```

正式 tag、干净工作区和审阅均完成后：

```powershell
& .\scripts\Publish-InternalRelease.ps1 -VulnerabilityReportPath '<approved-redacted-report.json>'
```

如确需在发布脚本中还原依赖，只有在内部依赖源访问已获批准时显式增加 `-Restore`。产物默认写入被 Git 忽略的 `artifacts/releases/`：ZIP、`release-manifest.json` 和 `sha256.json`。它们只能转移到企业批准的内部制品位置，不提交 Git，也不把完整安装包 hash 写入公开材料。

校验 index 示例：

```powershell
$index = Get-Content .\artifacts\releases\<package>.sha256.json -Raw | ConvertFrom-Json
foreach ($item in $index.artifacts) {
    $actual = (Get-FileHash (Join-Path .\artifacts\releases $item.file) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $item.sha256) { throw "SHA mismatch: $($item.file)" }
}
```

## 4. 新装与默认阻断态检查

1. 在批准的安装根目录创建新的版本目录，解压 ZIP；不要覆盖旧版本目录。
2. 从版本目录作为当前工作目录启动 `app/CFDServiceBlackbox.exe`。先确认 43120 没有未知监听；未知进程不得终止。
3. 不复制任何现场配置时，只验证进程、本机 loopback、静态页面和默认门禁；目标访问必须保持关闭、目标地址为空，不创建 `run_id`。
4. 停止该已确认归属的测试进程。只有得到具体环境和轨道授权后，才进入配置或现场步骤。

## 5. 升级流程

1. 核对旧版本目录、进程和实际 runtime 根；停止写入需要本次明确授权。
2. 将旧 runtime 备份到批准的加密内部位置，并通过清单/`final.commit` 校验。
3. 解压新版本到并列的新目录，核对发布 index；不得覆盖旧二进制。
4. 对备份执行恢复 dry-run。为新版本创建空的 `runtime` 父目录，再把备份实际恢复到新版本的 `runtime/blackbox-runs`；旧 runtime 保持原样。
5. 复制本机配置只能在受控终端内进行，不回显秘密；先保持所有外部轨道关闭。然后在新版本目录对恢复副本执行 `& .\tools\Invoke-PackagedPersistenceMigration.ps1` dry-run；只有结果、备份和回滚路径经复核后，才显式增加 `-Apply -ConfirmRuntimeQuiesced -ConfirmBackupCreated`。迁移只处理登记的可变 state，不改写 ledger 或最终 run 证据。
6. 启动新版本，重新读取本机 `/api/status`、`/api/scenarios`、`/api/schedules` 和 `/api/acceptance-batches`，验证旧历史可读、未知格式 fail-closed、没有自动运行或补跑。
7. 只有离线/本机兼容检查通过且取得新授权后，才按 `TESTING.md` 运行某一现场轨道。升级成功本身不形成 PASS。

## 6. 故障注入与回滚演练

演练只对 runtime 副本和候选版本进行，不修改现场原件。可在启动前故意移除候选目录中的一个非秘密应用文件或使用不受支持的 runtime 格式副本，使启动/预检失败；预期是旧版本和原 runtime 均未被覆盖。

回滚步骤：

1. 保持失败的新版本停止且其 runtime 静止；必要时先备份该失败副本用于诊断。
2. 不删除失败目录；重命名/隔离它并保留 manifest、日志摘要和原因。
3. 对升级前备份做 dry-run；如果旧 runtime 原件仍完整且未被新版本写入，可直接重新启用旧版本。否则把备份恢复到新的回滚目录，不能覆盖原件。
4. 从旧已知良好版本目录启动，验证本机状态和证据完整性；现场轨道仍保持关闭。
5. 记录回滚版本、commit、备份目录引用和验证范围。回滚成功不代表历史失败结果变为 PASS。

## 7. 正式发布记录最小字段

产品版本、Git tag、完整 commit、UTC 构建时间、`runner_version`、RID、发布状态、制品受控位置引用、SHA index 受控位置引用、兼容矩阵结论、升级/回滚演练结论、批准人角色，以及现场验收 `NOT_EXECUTED` 或具体唯一 `run_id`。不得记录秘密、完整设备身份或未经批准公开的完整安装包 hash。
