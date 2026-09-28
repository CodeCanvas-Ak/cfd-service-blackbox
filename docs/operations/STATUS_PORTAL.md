# 内网状态门户运行手册

## 1. 边界

状态门户是现有 ProofBoard 控制面的业务状态投影，并通过固定代理提供“一键运行测试”入口；它不是第二个测试 Runner。现有后台继续固定监听 `127.0.0.1:43120`；门户固定监听 `127.0.0.1:43121`，只能由同机企业反向代理发布到批准的内网 HTTPS 地址。

门户只允许登记的一键测试：服务端在固定路径代理到 43120，自动取得短期本机能力后发起完整检查，并只返回运行摘要、冷却状态和脱敏错误。门户不接受 scenario、URL、Header、Command 或请求体，也不修改计划或验收材料、不读取本机配置。其余页面数据仍从 43120 的只读接口生成缓存 30 秒的脱敏摘要。浏览器不得直接访问 43120。

## 2. 构建、发布与启动

从仓库根目录执行：

```powershell
npm ci --prefix .\status-portal
npm run typecheck --prefix .\status-portal
npm run lint --prefix .\status-portal
npm run test --prefix .\status-portal
npm run build --prefix .\status-portal

dotnet restore .\CFDServiceBlackbox.sln
dotnet build .\CFDServiceBlackbox.sln -c Release --no-restore
```

启动前分别确认 43120 和 43121 的监听归属。未知进程不得停止。日常本机运行使用统一入口，它会先启动或安全复用后台，再启动或安全复用门户：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120,43121 -State Listen -ErrorAction SilentlyContinue
& .\Start-CFDServiceBlackbox.ps1
Invoke-RestMethod http://127.0.0.1:43121/api/v1/status-overview
```

统一入口只负责本机进程启动和健康读取，不会创建 `run_id` 或访问正式目标。需要单独调试后台时使用 `Start-CFDServiceBlackboxBackend.ps1`；只有验证门户失联表现时才单独使用 `Start-CFDStatusPortal.ps1`。后台不可达时门户必须返回 `UNKNOWN`，不能用缓存绿灯代替当前事实。

`Start-CFDStatusPortal.ps1` 仅用于仓库内开发预览，它会构建 Debug apphost，不是生产托管方案。交付给部署面的独立 Release 候选包使用：

```powershell
dotnet restore .\CFDServiceBlackbox.sln
dotnet restore .\src\CFDServiceBlackbox.StatusPortal\CFDServiceBlackbox.StatusPortal.csproj -r win-x64
& .\scripts\Publish-CFDStatusPortal.ps1
```

候选包写入已忽略的 `artifacts/status-portal-releases/`，包含独立 app、manifest、SHA-256 index、离线 SBOM/许可证清单、本文、威胁模型、IIS fail-closed 示例和只读部署验收工具；不包含 43120 控制面 apphost，manifest 固定 `field_acceptance=NOT_EXECUTED`。正式包还要求干净工作区、HEAD 上匹配 `v<version>` tag 和批准的漏洞报告：

```powershell
& .\scripts\Publish-CFDStatusPortal.ps1 `
  -FormalRelease `
  -VulnerabilityReportPath '<approved-redacted-report.json>'
```

包只能进入企业批准的内部制品位置。解压到独立版本目录后，由企业批准的 Windows 服务托管器或等效 supervisor 以最小权限运行 `app/CFDServiceBlackbox.StatusPortal.exe`，工作目录固定为该版本目录；不得把源码树 Debug 启动器当成长期服务，也不得用 IIS in-process 托管该 app。启动顺序为 43120 控制面、43121 门户进程、最后启用 HTTPS 站点；每一步都先核对端口归属，再读取门户总览。supervisor 的自动恢复只能重启门户进程，不能启动后台、创建 run 或触发目标访问。

门户版本升级使用并列的新目录，不覆盖旧版本。新进程在 43121 启动并通过本机 GET 后才能切换代理；失败时停止已确认归属的新进程并切回旧版本，保留失败目录供诊断。日志只记录启动/停止、脱敏错误类别和请求状态元数据，不记录后台响应正文、公共 DTO 正文、内部 ID、路径、客户端完整地址或秘密；日志位置、访问权限、保留期和磁盘上限由企业部署策略设置。

## 3. 反向代理要求

反向代理仅允许门户静态资源和以下接口：

- `GET` / `HEAD` / `OPTIONS /api/v1/status-overview`；
- `GET` / `HEAD` / `OPTIONS /api/v1/checks/{checkKey}`，其中 `checkKey` 由代码固定登记；
- `GET` / `HEAD` / `OPTIONS /api/quick-test/status`；
- `POST /api/quick-test`（空请求体）；
- `GET /api/runs/{runId}`（GUID 格式）。

代理必须：

- 只发布批准的内网 HTTPS 地址，并通过企业网络或防火墙限制批准网段；
- 不代理 43120、`/api/control-capability`、`/api/runs` 列表、`/api/schedules`、`/api/acceptance-batches` 或 `/runtime/**`；
- 一键测试只代理固定的状态、启动和 GUID 运行详情路径；不把任意请求路径、Header、正文或目标地址转发给后台；
- 不加载公网 CDN、字体、统计或告警脚本；
- 记录必要的访问元数据，但不得记录响应正文、设备身份、能力值或其他秘密。

一期按已批准边界为内网免登录。若以后开放远程后台，必须另建不同域名的 Operator 入口并接入企业身份、角色、CSRF 与用户审计；不得复用本门户或将 43120 直接反代。

### 3.1 IIS/ARR fail-closed 示例

仓库提供 [`deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example`](../../deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example) 作为 IIS URL Rewrite/ARR 的最小示例。它不是可直接部署的配置，所有真实域名、CIDR、证书和私钥都必须留在企业批准的部署系统中，不得回填并提交仓库。

示例有意保留 `__APPROVED_PORTAL_HOST_REGEX__`、`__APPROVED_IPV4_NETWORK__` 和 `__APPROVED_IPV4_MASK__` 占位符；Host 值必须按正则表达式转义，例如把域名中的 `.` 写成 `[.]`。未替换占位符时站点必须保持不可用；不得把 `allowUnlisted` 改为 `true`、删除 Host 条件或临时绑定到 `0.0.0.0:43121` 来绕过部署前置条件。部署副本启用前，由企业网络负责人确认：

1. IIS 只建立批准域名的 HTTPS 绑定，不建立公开 HTTP 绑定；证书私钥不进入仓库或应用目录；
2. 已安装 URL Rewrite、Application Request Routing 与 IP and Domain Restrictions，并只在服务器范围为该受控代理用途启用 ARR；
3. ARR 的 `preserveHostHeader` 保持关闭，upstream 只能是 `http://127.0.0.1:43121`；不得增加 43120、任意目标或第二个 upstream；
4. Windows 防火墙和企业网络同时禁止远程直连 43120/43121，批准网段只访问 IIS 的 443；
5. IIS/ARR 输出缓存和内核缓存保持关闭，不得让代理缓存延长应用的 30 秒快照；
6. 部署副本中不再存在任何 `__[A-Z0-9_]+__` 占位符，且 IIS 配置校验通过后才启用站点。

示例只转发以下路径，查询字符串不会继续传给 upstream：

| 类型 | 允许路径 |
| --- | --- |
| 总览 | `/api/v1/status-overview` |
| 固定详情 | `/api/v1/checks/service-entry`、`install-update`、`agent-command`、`executor`、`command-isolation`、`ai-session`、`skill-package` |
| 一键测试 | `/api/quick-test/status`、`POST /api/quick-test`、`GET /api/runs/<GUID>` |
| 静态资源 | `/`、`/index.html`、`/favicon.svg`、`/assets/<构建文件名>` |

其他 `/api/**`、`/runtime/**` 和未登记路径在代理层返回 404；除 `GET`、`HEAD`、`OPTIONS` 外的方法在代理层返回 405。应用自身仍保留相同的二次拒绝边界，代理规则不能替代应用测试。

代理访问日志只记录批准的最小元数据，例如时间、脱敏客户端网段、方法、固定路径类别、状态码和耗时。不得记录查询字符串、请求/响应正文、Cookie、Authorization、完整客户端地址或转发 Header；日志位置、访问权限、保留期和删除流程由企业日志政策确定。Status Portal 的应用日志同样不得增加后台响应正文或内部标识。

## 4. 状态口径

门户从后台运行历史读取同一份权威数据，不在前端拼接第二套状态。最近一次 `automated-suite-v1` 完整检查批次（`service.blackbox.full-check-suite.v1`）作为八项检查共同的时间和终态来源；其中能安全映射到八类细分的步骤会直接回填对应卡片。前台首页把 AI 服务连通性从基础检查列表中单独展示；`#ai-status` 除整体历史外，按固定七模型分别展示当前状态和最近 14 天逐次结果。逐模型字段只包含白名单名称与公开状态，历史缺项、未执行和前序阻断显示未知；步骤通过仍须该次证据已验证，才显示正常。这只是展示分组变化，自动化批次仍照常执行并记录 AI 检查。历史主线或独立场景结果仅在完整批次尚未覆盖时补充，并保留其真实时间。`monitor-suite-v1` 与认证浏览器摘要仍是独立只读轨道，不会由页面刷新触发。API Key 配置入口只在本机 HTTP 状态门户启用，远端反向代理页面不代理或提交 Key；Key 页面仍只由 43120 控制面同源提供。`HEALTHY` 只表示相应结果有 `PASSED + VERIFIED` 证据，不能写成系统、业务或切流 PASS。

完整检查批次必须逐项映射到八项公开检查；门户不会把缺少步骤的历史 46 项批次无条件折算成全部通过，并在覆盖计数中如实反映已获得结论的细分数量。

有效期按照后台固定计划的 cadence 和北京时间计算到下一预期检查时点，再宽限 30 分钟。`HOURLY` 的下一时点按 `time_local` 分钟锚点、每天全天每 60 分钟计算，不受工作日或 `09:00–18:00` 窗口限制。计划不可用、结果缺失、证据不可验证、后台不可达或数据过期时 fail-closed 为 `UNKNOWN`；明确失败或运行条件异常为 `ATTENTION`；新一轮执行中为 `CHECKING`。

cadence 在一期只作为“预期复核周期”；即使该计划保持禁用，合法的 cadence 和时间点仍可计算有效期。这不会启用计划、创建 run 或暗示八项主线会自动执行。`HOURLY` 是第四种固定 cadence，不代表接受任意 Cron 或 interval；缺少合法 cadence 时仍为 `UNKNOWN`。

一期不新增完整八项主线的自动调度。维护人员可通过页面固定的一键测试入口产生一次完整检查；门户刷新只读取状态和冷却信息，不会触发测试。

## 5. 发布前验收

- 从另一台内网机器只能访问门户地址，不能访问 43120 或 43121；
- 只有 `POST /api/quick-test` 可用于登记的一键测试，其他 `POST`、`PUT`、`PATCH`、`DELETE` 均返回 405；带请求体的一键测试返回 400，且后台没有新运行；
- `/api/control-capability`、`/runtime/**`、运行列表及其他后台 API 均不可经门户访问；仅固定一键测试三条路径例外；
- 公共响应不含运行/场景/批次 ID、内部路径、指纹、授权、目标主机、Prompt、Token、完整错误正文或 Hash；
- 停止后台或使数据过期后，门户显示“状态未知”，不沿用旧绿色结论；
- 页面与 API 验收只证明只读门户工程边界，不是正式目标或 Revit 业务验收。

部署前先在测试机本机执行只读自检；该命令允许 loopback HTTP 只是因为 TLS 在反向代理终止：

```powershell
& .\scripts\Test-CFDStatusPortalDeployment.ps1 `
  -PortalBaseUri 'http://127.0.0.1:43121/' `
  -AllowLoopbackHttp
```

再从另一台批准的内网机器执行 HTTPS 验收，并显式检查测试机的 43120/43121 不能直连：

```powershell
& .\Test-CFDStatusPortalDeployment.ps1 `
  -PortalBaseUri 'https://<approved-portal-host>/' `
  -TestMachineHost '<approved-test-machine-host>'
```

验证后台失联表现时，先由已获授权的维护人员停止 43120，再单独运行 `-ExpectSourceUnavailable`；验收脚本本身不会停止进程。它在最多 30 秒内轮询到 `UNKNOWN + source_available=false`，只读取公共接口，不访问正式目标，也不创建 run。

验收前还应保存一份不含真实域名、CIDR、证书信息或完整客户端地址的配置复核记录，至少说明 HTTPS-only、Host 限制、网段限制、唯一 upstream、固定路径表、写方法拒绝和日志脱敏均已由企业网络负责人确认。该记录属于批准的内部部署材料，不提交仓库。
