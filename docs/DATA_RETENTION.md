# 数据保留政策入口

runtime 分类、建议保留线、磁盘阈值、备份、恢复和迁移的唯一现行细则见 [`operations/RUNTIME_BACKUP_RESTORE.md`](./operations/RUNTIME_BACKUP_RESTORE.md)。

当前生效默认是不自动删除。企业记录负责人、批准备份根、删除审批链和 legal hold 流程仍为外部治理 TODO；在这些信息闭环前，不得启用基于时间、容量或状态的自动清理。派生历史索引、缓存和进程锁不属于原始证据，可在确认无活动写入后重建或释放；其删除不得触及 `result.json`、`events.jsonl`、`final.commit`、调度 ledger 或验收 state。

归因、内部缺陷引用和环境档案属于受控验收元数据，沿用对应批次的保留与 legal hold。只保存受控分类、内部引用和脱敏别名/版本/授权状态/最后在线时间，不保存完整设备身份、Credential、Token 或响应正文。
