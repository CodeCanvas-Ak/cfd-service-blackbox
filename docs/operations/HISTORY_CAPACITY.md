# 历史容量基准

历史查询使用 `runtime_root/history-index.v1.json` 作为可重建的派生索引。索引不是验收证据，也不能替代每个 run 的 `result.json`、`events.jsonl` 与 `final.commit` 完整性校验；索引缺失、陈旧或损坏时，服务从原始证据安全重建，不重写 run 证据。

容量基准默认不进入常规测试。显式运行：

```powershell
& .\scripts\Test-HistoryCapacity.ps1
```

也可以只运行一档：

```powershell
& .\scripts\Test-HistoryCapacity.ps1 -Sizes 1000
& .\scripts\Test-HistoryCapacity.ps1 -Sizes 10000
```

基准在系统临时目录生成带有效 SHA-256 最终提交标记的模拟只读证据，测量数据准备、启动重建和首个 100 条分页查询，结束后删除临时数据；它不读取仓库现有 `runtime/`，不启动监听，不发送任何目标请求。

2026-08-26 本机工程基线：

| 模拟 run 数 | 数据准备 | 启动重建 | 首个 100 条分页 | 索引大小 |
| ---: | ---: | ---: | ---: | ---: |
| 1,000 | 4,538 ms | 4,743 ms | 487 ms | 211,655 bytes |
| 10,000 | 43,317 ms | 46,663 ms | 1,143 ms | 2,115,155 bytes |

这些数值用于发现数量级回退，不是跨机器 SLA，也不构成正式服务器、Revit 或业务验收结果。若数据格式、磁盘、杀毒策略或运行环境变化，应在同一机器重新建立对照基线。
