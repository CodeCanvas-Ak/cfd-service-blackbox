# 架构与扩展边界

## 1. 形态与依赖方向

本项目保持单机、单 Runner 的模块化结构：ASP.NET Core 本机控制面、固定场景 Runner、文件证据存储和 ProofBoard 共同发布；独立的 Status Portal 进程提供内网状态投影和固定的一键测试代理。当前规模不引入数据库、Redis、Kafka、Kubernetes、多 Runner 协调或动态插件。

依赖方向固定为：控制面 API/后台服务调用应用服务；应用服务调用固定场景契约、Transport 和存储抽象；Transport 不反向依赖 API 或前端；ProofBoard 只消费控制面 API。Status Portal 通过 loopback 读取控制面的只读状态，并仅在固定一键测试路径上代理一次受控启动；公共 React 只消费门户投影，不读取 runtime 或控制面 API。`runtime_root` 中的原始证据是现场事实来源，历史索引、趋势、指标和页面汇总都只是可重建派生视图。

## 2. 核心模块

| 模块 | 职责 | 禁止扩展 |
| --- | --- | --- |
| `Execution/` | 固定场景 Registry、串行执行、终态收敛 | 任意 URL/Header/正文/Command/插件代理 |
| `Transport/` | 执行登记后的 HTTP 请求并产生脱敏观察 | 自动重试、Prompt、生产身份复用 |
| `Storage/` | marker-last 最终证据、派生历史索引、隔离损坏输入 | 用索引替代原证据、静默修复未知格式 |
| `Scheduling/` | 四种固定 cadence、授权窗、防重复台账 | 通用 Cron、任意 interval、补跑和多场景动态编排 |
| `Acceptance/` | 版本化固定轨道目录、人工 Oracle 引用、受控归因与环境档案；当前目录以 [`BLACKBOX.md`](./BLACKBOX.md) 为准 | 把材料齐备写成 PASS、扩成 UI 自动化 |
| `Observability/` | 本机健康、指标、脱敏结构化日志 | 输出秘密、把在线状态外推成现场通过 |
| `Security/` | Host/Origin、写能力、单实例和脱敏 | URL 中能力值、共享生产 Credential |
| `CFDServiceBlackbox.StatusPortal` | 43121 状态投影、固定八项映射、新鲜度、字段脱敏和一键测试代理 | 任意控制面代理、任意输入转发、持久化第二份证据 |
| `status-portal/` | 内网查看页、四态、最近五轮、脱敏详情和固定一键测试按钮 | 任意 mutation、scenario/URL/Header/正文代理、技术 ID 和原始证据链接 |

## 3. 状态机与并发

run 状态从 `PENDING` 到 `RUNNING`，再进入 `PASSED/FAILED/BLOCKED/INCONCLUSIVE/ERROR/CANCELLED/INTERRUPTED` 之一。终态不可回退；进程恢复只把无 marker 的 `PENDING/RUNNING` 收敛成 `INTERRUPTED`，绝不补跑或访问目标。

同一进程一次只允许一个活动 run，请求串行且自动重试为 0。进程启动先取得 `runtime_root` 跨进程互斥；未取得互斥的第二实例必须在初始化存储、创建目录或绑定服务前退出。本机写 API 还需要 Host/Origin 与短期能力同时成立。

## 4. 原子写与事实边界

`result.json` 和每次事件落盘使用同目录临时文件、WriteThrough 与 durable flush；`final.commit` 最后写入，逻辑提交点只由 marker 表示。调度和验收可变 state 使用版本化、原子替换；追加 ledger 不原地重写。未知 schema、损坏证据或损坏派生索引都 fail-closed；派生索引可从已校验证据重建，不能改变原始结论。

以下关系不可混用：源码/测试说明实现；唯一 `run_id` 说明一次现场事实；本机健康说明进程和存储；正式方案说明验收标准；所有者授权说明能否执行。HTTP 200、`READY`、索引成功或 `READY_FOR_OWNER_REVIEW` 都不是业务 PASS。

## 5. 版本与扩展规则

公开 API 使用版本化路径或显式兼容别名，规则见 [`API_COMPATIBILITY.md`](./API_COMPATIBILITY.md)。场景只能通过代码内受控 Registry 增加，并同时提供固定请求、门禁、验证、摘要和测试；不得加载运行时插件。持久化字段新增必须保持旧格式可读或提供显式、可备份、可回滚迁移。破坏性变更必须新主版本、弃用窗口和 ADR。

架构决策索引见 [`adr/README.md`](./adr/README.md)，调试入口见 [`REPO_MAP.md`](./REPO_MAP.md)。
