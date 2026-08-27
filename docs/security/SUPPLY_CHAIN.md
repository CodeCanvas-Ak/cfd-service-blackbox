# 供应链治理

## 1. 更新与离线质量门

Dependabot 每月检查测试项目 NuGet、`frontend/` npm 和 GitHub Actions。所有依赖 PR 与普通 PR 使用同一完整质量门：前端 typecheck/lint/unit/build/Playwright、.NET restore/build/test、旧静态页、恢复工具、仓库卫生和空白检查。测试配置默认阻断目标访问，不得在依赖 PR 中填入本机身份或正式目标配置。

依赖变更的 GitHub dependency review 对 high/critical 默认失败，并拒绝 AGPL 系列许可证。该检查依赖企业 GitHub/私有仓库可用性；本机离线门不能把“未查询到在线漏洞库”解释成无漏洞。

## 2. 许可证清单与 SBOM

完成锁文件安装和 .NET restore 后运行：

```powershell
& .\scripts\New-SupplyChainInventory.ps1
```

脚本只读取 `frontend/package-lock.json` 与两个 `obj/project.assets.json`，不联网，生成 Git 忽略的 `artifacts/supply-chain/third-party-licenses.json` 和 CycloneDX 1.5 `bom.cdx.json`。npm 锁文件没有许可证或 NuGet assets 不携带许可证时写 `NOASSERTION`；正式发布前必须由批准的许可证审查流程补齐，不能猜测。

## 3. 高危门禁与例外

候选构建可以在没有批准漏洞报告时运行，但会明确输出 candidate-only。正式发布必须给 `Publish-InternalRelease.ps1 -VulnerabilityReportPath <approved-report>`；报告中未豁免的 high/critical 会阻断。

例外只记录在 [`dependency-exceptions.json`](./dependency-exceptions.json)，必须包含 advisory、组件、影响、补偿措施、负责人和 UTC 到期时间；过期或字段不全立即失败。报告和例外只能保存非秘密引用，不得把内部扫描凭据或完整私密报告提交仓库。

企业批准的漏洞扫描器、报告落点和许可证责任人当前仍为 TODO；在其闭环前不能声称供应链治理已完成企业审批。
