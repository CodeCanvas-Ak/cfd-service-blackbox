# ProofBoard 前端

该目录是 `cfd-service-blackbox` 同包交付的 React/TypeScript/Vite 桌面网页端。它用于浏览本机状态、固定场景、分页历史、证据、受控计划和九轨验收批次；不直接读取 runtime，不保存秘密，也不把本机 `READY`、HTTP 200 或材料齐备呈现成正式服务器 PASS。

## 数据与代码归属

- `src/api/`：唯一 API client 与公开 TypeScript 合同；
- `src/hooks/`：查询、轮询和已提交查询快照；
- `src/features/`：按 runs/scenarios/schedules/acceptance 业务对象组织页面、组件和测试；
- `src/components/`：稳定跨模块的加载、错误、空状态和状态徽标；
- `tests/`：Playwright 桌面端流程。

分页、筛选、busy/error 和过期响应保护应位于拥有查询的数据 Hook/API 层，不在多个页面复制。构建产物写入 `frontend/dist/`，由 .NET 项目复制到发布包；不要手改 `dist`。

## 本地命令

```powershell
npm ci --prefix .\frontend
npm run typecheck --prefix .\frontend
npm run lint --prefix .\frontend
npm run test --prefix .\frontend
npm run build --prefix .\frontend
npm run test:e2e --prefix .\frontend
```

测试默认使用模拟或本机阻断 API，不得加入正式目标地址、身份或真实场景调用。产品版本来自仓库根 `VERSION`，前端不维护独立发布版本。
