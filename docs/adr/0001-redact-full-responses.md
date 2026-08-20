# ADR-0001：不保存完整目标响应

- 状态：Accepted
- 日期：2026-08-20
- 范围：`service.blackbox.foundation.v1` 的现场和离线证据

## 背景

Foundation P0-01～P0-08 的目标响应可能包含设备身份、Token、Provider Key、Prompt、配置或其他企业敏感信息。测试需要判断状态码、Content-Type、响应大小和有限的契约字段，但不需要把完整 HTML/JSON 正文写入运行证据。

## 决策

Transport、Validator 和 EvidenceStore 只保留脱敏方法/路径、HTTP 状态、Content-Type、响应大小、耗时、固定错误码和关键断言摘要。完整响应正文不写入 `result.json`、`events.jsonl`、日志、PR、Issue 或网页；P0-08 只记录敏感字段路径和类型等诊断信息，不记录字段值。

## 后果

- 现场证据更适合在企业内部复核，降低秘密外泄和误提交风险。
- 出现契约失败时，定位依赖稳定字段摘要、状态码和受控的本地复现，不能直接依赖原文排查。
- 若未来必须增加字段，必须先定义脱敏 schema、最小字段 allowlist、回归测试和证据兼容策略，再修改契约。

## 验证

`BlackboxResponseValidatorTests`、`BlackboxEvidenceAndRedactionTests` 和 `BlackboxTransportTests` 验证响应正文不进入证据，敏感字段只产生脱敏诊断，证据提交仍通过 SHA-256 绑定复核。
