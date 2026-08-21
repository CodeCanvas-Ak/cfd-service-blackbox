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
};

export const scenariosFixture: BlackboxScenario[] = [
  { id: "service.blackbox.foundation.v1", title: "Foundation 黑盒检查", description: "固定的 P0 检查范围。", case_ids: ["P0-01", "P0-08"], risk: "P0_READ_ONLY", enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" },
  { id: "service.blackbox.readonly.v1", title: "只读 Registry 查询", description: "固定的 P1 只读查询范围。", case_ids: ["P1-01", "P1-05"], risk: "P1_READ_ONLY", enabled: false, blocked_reason: "COMMAND_TESTS_NOT_ENABLED" },
];

export const runFixture: BlackboxRun = {
  run_id: "run-fixture-001",
  scenario_id: scenariosFixture[0].id,
  state: "BLOCKED",
  started_at_utc: "2026-08-21T00:00:00Z",
  ended_at_utc: "2026-08-21T00:00:01Z",
  duration_ms: 1000,
  target_accessed: false,
  steps: [{ step_id: "P0-01", case_id: "P0-01", state: "BLOCKED", assertions: [], message: "BLACKBOX_NOT_ENABLED" }],
  evidence: {},
  final_commit_id: null,
};

export const historyFixture: BlackboxHistoryResult = { runs: [runFixture], warnings: [] };
