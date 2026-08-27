# 架构决策记录

ADR 只记录已接受且会长期约束实现的决策，不记录当前 PID、某次 run 结果或待办。现有决策：

- [`0001-redact-full-responses.md`](./0001-redact-full-responses.md)：不保存完整响应正文；
- [`0002-no-automatic-retries.md`](./0002-no-automatic-retries.md)：测试编排不自动重试目标请求。

新增 ADR 从 [`TEMPLATE.md`](./TEMPLATE.md) 复制，编号四位递增。状态使用 `Proposed/Accepted/Superseded/Rejected`；被替代时双向链接。安全边界、事实来源、回滚/迁移和验证方法必须写清，不得把阶段性本机结果写成永久架构事实。
