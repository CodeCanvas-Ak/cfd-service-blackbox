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
  expected_executor_version: "2.0.3",
  allow_sse_negative_tests: false,
};

export const scenariosFixture: BlackboxScenario[] = [
  { id: "service.blackbox.foundation.v2", title: "正式服务器 Foundation v2", description: "固定入口、下载与 Agent HTTP 安全基线。", case_ids: ["F2-01", "F2-12"], risk: "FOUNDATION_V2_READ_ONLY", enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" },
  { id: "service.blackbox.executor-readonly.v2", title: "Executor/Registry v2", description: "Revit 2019、Executor 2.0.3 与在线 Registry。", case_ids: ["E2-01", "E2-02"], risk: "EXECUTOR_V2_READ_ONLY", enabled: false, blocked_reason: "EXECUTOR_OBSERVATION_NOT_ENABLED" },
  { id: "service.blackbox.command-readonly.v2", title: "固定只读 Command v2", description: "前置、列表、schema 与固定只读执行。", case_ids: ["E2-01", "C2-03"], risk: "COMMAND_V2_FIXED_READ_ONLY", enabled: false, blocked_reason: "COMMAND_TESTS_NOT_ENABLED" },
  { id: "service.blackbox.sse-negative.v1", title: "SSE 安全负例", description: "不含 Prompt 的 OPTIONS、空对象和非法 JSON。", case_ids: ["S1-01", "S1-03"], risk: "SSE_NEGATIVE_NO_PROMPT", enabled: false, blocked_reason: "SSE_NEGATIVE_TESTS_NOT_ENABLED" },
];

export const runFixture: BlackboxRun = {
  run_id: "run-fixture-001",
  scenario_id: scenariosFixture[0].id,
  state: "BLOCKED",
  started_at_utc: "2026-08-21T00:00:00Z",
  ended_at_utc: "2026-08-21T00:00:01Z",
  duration_ms: 1000,
  target_accessed: false,
  steps: [{ step_id: "f2-01", case_id: "F2-01", state: "BLOCKED", assertions: [], message: "BLACKBOX_NOT_ENABLED" }],
  evidence: {},
  final_commit_id: null,
};

export const historyFixture: BlackboxHistoryResult = { runs: [runFixture], warnings: [] };
