# Security policy

`cfd-service-blackbox` 是企业内部私有、专有软件。安全问题、疑似秘密泄露、证据损坏或未经授权的目标访问，不得提交到公共 Issue、公开讨论区、个人仓库、个人网盘或未经批准的服务。

## 私密报告渠道

仓库目前没有来自企业权威来源的安全邮箱、工单队列、值班电话或加密证据交付位置。该前置因此明确阻塞，不能用虚构地址代替：

```text
SECURITY_CONTACT_TODO：项目所有者填写并批准企业内部私密报告渠道、值班角色和受控证据位置。
```

在该 TODO 关闭前，报告者应停止继续传播敏感内容，通过现有且已获企业批准的内部沟通方式联系项目所有者，只发送“不含秘密的事件摘要”；原始秘密、完整响应、设备身份和现场证据留在批准的受控位置。若无法确认任何批准渠道，不要把材料转移到新平台，立即向直属负责人升级此渠道阻塞。

报告摘要至少包括：发现时间、受影响版本或 commit、影响类型、是否可能发生目标访问、是否涉及 Credential/设备身份、证据受控位置的引用，以及已经采取的隔离动作。不要在摘要中粘贴秘密或完整响应。

## 支持范围与响应

- 当前维护线与支持矩阵见 [`docs/operations/COMPATIBILITY_MATRIX.md`](./docs/operations/COMPATIBILITY_MATRIX.md)。没有正式 tag 的构建均按候选版本处理。
- 未知格式、证据 SHA/ID 不一致、身份可能泄露或授权边界不清时一律 fail-closed，不得把结果写成 PASS。
- 处置流程见 [`docs/operations/INCIDENT_RESPONSE.md`](./docs/operations/INCIDENT_RESPONSE.md)，威胁与残余风险见 [`docs/security/THREAT_MODEL.md`](./docs/security/THREAT_MODEL.md)。

## 禁止事项

- 不索取或回显 Token、Provider Key、完整设备身份、Prompt、完整响应正文或生产 Credential。
- 不为复现问题扩大 scenario allowlist、改成任意 URL/Header/正文代理或自动重试。
- 不删除、覆写或“修好”可疑 `runtime/`；先隔离、备份、校验，再由负责人决定恢复。
- 不把 HTTP 200、`READY`、构建、发布或单项测试通过描述成正式服务器现场或业务 PASS。
