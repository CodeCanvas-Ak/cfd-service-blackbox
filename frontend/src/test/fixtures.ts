import type { BlackboxHistoryResult, BlackboxRun, BlackboxScenario, BlackboxStatus } from "../api/types";

export const statusFixture: BlackboxStatus = {
  service: "online",
  state: "READY",
  active_run_id: null,
  listener: "127.0.0.1:43120",
  target_access_enabled: false,
  target_service_configured: false,
  target_access_blocked_reason: "BLACKBOX_NOT_ENABLED",
  readonly_access_enabled: false,
  readonly_access_blocked_reason: "COMMAND_TESTS_NOT_ENABLED",
  expected_revit_version: "2019",
  expected_executor_version: "2.0.6",
  allow_sse_negative_tests: false,
};

export const scenariosFixture: BlackboxScenario[] = [
  { id: "service.blackbox.foundation.v3", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-01", "P0-05"], title: "正式服务器 Foundation", description: "固定入口、health 与 Agent HTTP 安全基线。", case_ids: ["F3-01", "F3-05"], risk: "FOUNDATION_READ_ONLY", enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" },
  { id: "service.blackbox.release-contract.v1", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-06", "P0-09"], title: "发布契约", description: "固定下载与更新契约。", case_ids: ["R1-01", "R1-04"], risk: "RELEASE_READ_ONLY", enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" },
  { id: "service.blackbox.executor-readonly.v3", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-10", "P0-11"], title: "Executor/Registry", description: "Revit 2019、Executor 2.0.6 与在线 Registry。", case_ids: ["E3-01", "E3-02"], risk: "EXECUTOR_READ_ONLY", enabled: false, blocked_reason: "EXECUTOR_OBSERVATION_NOT_ENABLED" },
  { id: "service.blackbox.command-readonly.v3", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-12"], title: "固定只读 Command", description: "前置与固定只读执行。", case_ids: ["C3-01"], risk: "COMMAND_FIXED_READ_ONLY", enabled: false, blocked_reason: "COMMAND_TESTS_NOT_ENABLED" },
  { id: "service.blackbox.sse-negative.v2", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-14", "P0-15"], title: "SSE 安全负例", description: "不含 Prompt 的 OPTIONS、空对象和非法 JSON。", case_ids: ["S2-01", "S2-03"], risk: "SSE_NEGATIVE_NO_PROMPT", enabled: false, blocked_reason: "SSE_NEGATIVE_TESTS_NOT_ENABLED" },
];

export const runFixture: BlackboxRun = {
  run_id: "run-fixture-001",
  scenario_id: scenariosFixture[0].id,
  state: "BLOCKED",
  started_at_utc: "2026-08-21T00:00:00Z",
  ended_at_utc: "2026-08-21T00:00:01Z",
  duration_ms: 1000,
  target_accessed: false,
  steps: [{ step_id: "f3-01", case_id: "F3-01", state: "BLOCKED", assertions: [], message: "BLACKBOX_NOT_ENABLED" }],
  evidence: {},
  final_commit_id: null,
};

export const historyFixture: BlackboxHistoryResult = { runs: [runFixture], warnings: [] };
