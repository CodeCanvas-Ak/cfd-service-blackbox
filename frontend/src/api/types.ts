export type BlackboxRunState =
  | "PENDING"
  | "RUNNING"
  | "PASSED"
  | "FAILED"
  | "BLOCKED"
  | "INCONCLUSIVE"
  | "ERROR"
  | "CANCELLED"
  | "INTERRUPTED";

export type BlackboxTerminalRunState = Exclude<BlackboxRunState, "PENDING" | "RUNNING">;

export type BlackboxStatusState = "READY" | "ERROR" | "UNKNOWN";

export interface BlackboxStatus {
  service?: string;
  state?: BlackboxStatusState | string;
  active_run_id?: string | null;
  listener?: string;
  target_access_enabled?: boolean;
  target_service_configured?: boolean;
  target_access_blocked_reason?: string | null;
  readonly_access_enabled?: boolean;
  readonly_access_blocked_reason?: string | null;
  expected_revit_version?: string | null;
  allow_executor_observation?: boolean;
  allow_command_tests?: boolean;
  allow_sse_negative_tests?: boolean;
  [key: string]: unknown;
}

export const AuthMonitorResults = [
  "Pass",
  "Fail",
  "Not configured",
  "Re-authentication required",
  "Not authorized",
  "Deferred by design",
] as const;
export type AuthMonitorResult = (typeof AuthMonitorResults)[number];

export const AuthMonitorName = "Copilot for Design 认证与固定文字 AI 监测" as const;

export type AuthMonitorSessionState =
  | "NOT_CHECKED"
  | "AUTHENTICATED"
  | "REAUTHENTICATION_REQUIRED"
  | "NOT_AUTHORIZED"
  | "ERROR";

export interface AuthMonitorIdentity {
  authenticated: boolean;
  account_present: boolean;
  device_present: boolean;
}

export interface AuthMonitorAiSummary {
  request_sent: boolean;
  sse_started: boolean;
  terminal_received: boolean;
  tool_call_detected: boolean;
  provider_or_key_input_required: boolean;
  conversation_restored: boolean;
}

export interface AuthMonitorStatus {
  schema_version: 1;
  monitor_name: typeof AuthMonitorName;
  result: AuthMonitorResult;
  observed_at_utc: string | null;
  target_accessed: boolean;
  profile_configured: boolean;
  session_state: AuthMonitorSessionState;
  surface: {
    unauthenticated_gate_checked: boolean;
    unauthenticated_gate_passed: boolean;
    authenticated_floating_checked: boolean;
    authenticated_floating_visible: boolean;
  };
  identity: AuthMonitorIdentity;
  ai: AuthMonitorAiSummary;
  failure_stage: string | null;
  redacted_summary: string;
}

export interface BlackboxScenario {
  id: string;
  contract_id?: string;
  requirement_ids?: string[];
  title?: string;
  short?: string;
  description?: string;
  detail?: string;
  case_ids?: string[];
  risk?: string;
  is_suite?: boolean;
  included_scenario_ids?: string[];
  enabled?: boolean;
  blocked_reason?: string | null;
  execution_surface?: "STATELESS_HTTP" | "AUTHENTICATED_BROWSER" | string;
  requires_authenticated_browser_session?: boolean;
  [key: string]: unknown;
}

/** Versioned scenario identifiers exposed by the current catalog. */
export const BlackboxScenarioIds = {
  AiCommandOrchestration: "service.blackbox.ai-command-orchestration.v1",
  AiServiceConnectivity: "service.blackbox.ai-service-connectivity.v1",
  RevitCommandSkillPackage: "service.blackbox.revit-command-skill-package.v1",
} as const;

export type BlackboxScenarioId = typeof BlackboxScenarioIds[keyof typeof BlackboxScenarioIds];

export interface BlackboxAssertion {
  name?: string;
  passed?: boolean;
  [key: string]: unknown;
}

export interface BlackboxRunStep {
  step_id?: string;
  case_id?: string;
  state?: BlackboxRunState | string;
  started_at_utc?: string | null;
  ended_at_utc?: string | null;
  duration_ms?: number | null;
  method?: string | null;
  path?: string | null;
  http_status?: number | null;
  content_type?: string | null;
  response_bytes?: number | null;
  observed_code?: string | null;
  message?: string | null;
  assertions?: BlackboxAssertion[];
  evidence?: string[];
  [key: string]: unknown;
}

export interface BlackboxEvidenceSummary {
  run_directory?: string | null;
  result_path?: string | null;
  events_path?: string | null;
  final_commit_path?: string | null;
  [key: string]: unknown;
}

export interface BlackboxRunProvenance {
  run_origin?: string;
  scenario_contract_id?: string;
  runner_version?: string;
  target_alias?: string | null;
  target_endpoint_fingerprint?: string | null;
  device_fingerprint?: string | null;
  expected_revit_version?: string;
  expected_executor_version?: string;
  schedule_id?: string | null;
  authorization_reference_fingerprint?: string | null;
  authorized_from_utc?: string | null;
  authorized_until_utc?: string | null;
  [key: string]: unknown;
}

export interface BlackboxRun {
  run_id: string;
  scenario_id: string;
  state?: BlackboxRunState | string;
  started_at_utc?: string | null;
  ended_at_utc?: string | null;
  duration_ms?: number | null;
  target_accessed?: boolean;
  steps?: BlackboxRunStep[];
  evidence?: BlackboxEvidenceSummary;
  provenance?: BlackboxRunProvenance | null;
  evidence_integrity?: string | null;
  observed_code?: string | null;
  message?: string | null;
  error_code?: string | null;
  error_message?: string | null;
  final_commit_id?: string | null;
  events?: BlackboxRunEvent[];
  [key: string]: unknown;
}

export interface BlackboxRunEvent {
  timestamp_utc?: string | null;
  type?: string;
  step_id?: string | null;
  state?: BlackboxRunState | string | null;
  code?: string | null;
  message?: string | null;
  final_commit_id?: string | null;
  [key: string]: unknown;
}

export interface BlackboxRunRequest {
  scenario_id: string;
}

export interface QuickTestStatus {
  available: boolean;
  retry_after_seconds: number;
}

export interface BlackboxHistoryWarning {
  code?: string;
  run_id?: string;
  reason?: string;
  message?: string;
  [key: string]: unknown;
}

export interface BlackboxHistoryResult {
  runs: BlackboxRun[];
  warnings?: BlackboxHistoryWarning[];
  next_cursor?: string | null;
  has_more?: boolean;
}

export interface BlackboxHistoryQuery {
  cursor?: string;
  page_size?: number;
  scenario_id?: string;
  started_from_utc?: string;
  started_to_utc?: string;
  states?: BlackboxTerminalRunState[];
}

export interface BlackboxErrorPayload {
  code?: string;
  error?: string;
  message?: string;
  active_run_id?: string | null;
  run?: BlackboxRun | null;
  [key: string]: unknown;
}

export interface BlackboxScheduleTrigger {
  status?: string;
  scheduled_for_utc?: string | null;
  scheduled_for_local?: string | null;
  recorded_at_utc?: string | null;
  run_id?: string | null;
  run_terminal_state?: string | null;
  evidence_integrity?: string | null;
  reason?: string | null;
}

export const AutomatedSuiteScheduleId = "automated-suite-v1" as const;

export type BlackboxScheduleCadence = "DAILY" | "WEEKDAYS" | "HOURLY" | "HOURLY_WEEKDAYS";

export interface BlackboxSchedule {
  contract_id: string;
  legacy: boolean;
  read_only: boolean;
  schedule_id: string;
  plan_id: string;
  scenario_ids: string[];
  scenario_id?: string;
  allowed_scenario_ids?: string[];
  enabled: boolean;
  state: string;
  cadence: BlackboxScheduleCadence;
  timezone: string;
  time_local: string;
  window_start_local: string;
  window_end_local: string;
  weekdays: number[];
  retry_count: number;
  stop_on_non_passed: boolean;
  /** Legacy read-only metadata; v3 updates never accept authorization fields. */
  authorization_configured?: boolean;
  authorization_valid_from_utc?: string | null;
  authorization_valid_until_utc?: string | null;
  next_scheduled_for_utc?: string | null;
  next_scheduled_for_local?: string | null;
  suspended_reason?: string | null;
  unavailable_reason?: string | null;
  last_trigger?: BlackboxScheduleTrigger | null;
}

export interface BlackboxSchedulesResult {
  schedules: BlackboxSchedule[];
}

export interface BlackboxScheduleUpdateRequest {
  enabled: boolean;
  cadence: BlackboxScheduleCadence;
  time_local: string;
}

export interface BlackboxScheduleOccurrence {
  scheduled_for_utc: string;
  scheduled_for_local: string;
  status: string;
  recorded_at_utc: string;
  run_id?: string | null;
  run_terminal_state?: string | null;
  evidence_integrity?: string | null;
  reason?: string | null;
}

export interface BlackboxScheduleOccurrencesResult {
  occurrences: BlackboxScheduleOccurrence[];
}
