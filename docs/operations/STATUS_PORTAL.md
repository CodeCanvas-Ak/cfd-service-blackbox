# 内网只读状态门户运行手册

## 1. 边界

状态门户是现有 ProofBoard 控制面的只读投影，不是第二个测试 Runner。现有后台继续固定监听 `127.0.0.1:43120`；门户固定监听 `127.0.0.1:43121`，只能由同机企业反向代理发布到批准的内网 HTTPS 地址。

门户不执行测试、不修改计划或验收材料、不读取本机配置，也不签发控制能力。它只从 43120 的只读接口生成缓存 30 秒的脱敏摘要。浏览器不得直接访问 43120。

## 2. 构建与启动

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

启动前分别确认 43120 和 43121 的监听归属。未知进程不得停止；门户不能代替后台启动。后台已由项目根目录脚本安全启动后，再运行门户：

```powershell
Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120,43121 -State Listen -ErrorAction SilentlyContinue
& .\Start-CFDStatusPortal.ps1
Invoke-RestMethod http://127.0.0.1:43121/api/v1/status-overview
```

门户启动或页面访问不会创建 `run_id`，也不会访问正式目标。后台不可达时门户必须返回 `UNKNOWN`，不能用缓存绿灯代替当前事实。

## 3. 反向代理要求

反向代理仅允许门户静态资源和以下接口：

- `GET` / `HEAD` / `OPTIONS /api/v1/status-overview`；
- `GET` / `HEAD` / `OPTIONS /api/v1/checks/{checkKey}`，其中 `checkKey` 由代码固定登记。

代理必须：

- 只发布批准的内网 HTTPS 地址，并通过企业网络或防火墙限制批准网段；
- 不代理 43120、`/api/control-capability`、`/api/runs`、`/api/schedules`、`/api/acceptance-batches` 或 `/runtime/**`；
- 不把任意请求路径、Header、正文或目标地址转发给后台；
- 不加载公网 CDN、字体、统计或告警脚本；
- 记录必要的访问元数据，但不得记录响应正文、设备身份、能力值或其他秘密。

一期按已批准边界为内网免登录。若以后开放远程后台，必须另建不同域名的 Operator 入口并接入企业身份、角色、CSRF 与用户审计；不得复用本门户或将 43120 直接反代。

## 4. 状态口径

门户只使用 `monitor-suite-v1` 的七类固定检查。`HEALTHY` 表示最近一轮完整自动检查均有 `PASSED + VERIFIED` 证据，后台运行条件就绪，且数据仍在有效期内；文案固定为“最近检查未发现异常”，不能写成系统、业务或切流 PASS。

有效期按照后台固定计划的 cadence 和北京时间计算到下一预期检查时点，再宽限 30 分钟。计划不可用、结果缺失、证据不可验证、后台不可达或数据过期时 fail-closed 为 `UNKNOWN`；明确失败或运行条件异常为 `ATTENTION`；新一轮执行中为 `CHECKING`。

一期不新增完整七类主线的自动调度。维护人员仍通过已有受控入口产生结果；门户刷新永远不会触发测试。

## 5. 发布前验收

- 从另一台内网机器只能访问门户地址，不能访问 43120 或 43121；
- 对门户发出 `POST`、`PUT`、`PATCH`、`DELETE` 均返回 405，且后台没有新运行或状态修改；
- `/api/control-capability`、`/runtime/**` 和全部后台 API 均不可经门户访问；
- 公共响应不含运行/场景/批次 ID、内部路径、指纹、授权、目标主机、Prompt、Token、完整错误正文或 Hash；
- 停止后台或使数据过期后，门户显示“状态未知”，不沿用旧绿色结论；
- 页面与 API 验收只证明只读门户工程边界，不是正式目标或 Revit 业务验收。
