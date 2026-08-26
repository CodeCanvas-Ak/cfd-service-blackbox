export type BlackboxRunState =
  | "PENDING"
  | "RUNNING"
  | "PASSED"
  | "FAILED"
  | "BLOCKED"
  | "INCONCLUSIVE"
  | "ERROR"
  | "CANCELLED";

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
  expected_executor_version?: string | null;
  allow_executor_observation?: boolean;
  allow_command_tests?: boolean;
  allow_sse_negative_tests?: boolean;
  [key: string]: unknown;
}

export interface BlackboxScenario {
  id: string;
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
  [key: string]: unknown;
}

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
}

export interface BlackboxErrorPayload {
  code?: string;
  error?: string;
  message?: string;
  active_run_id?: string | null;
  run?: BlackboxRun | null;
  [key: string]: unknown;
}

export interface BlackboxCancelResult {
  run_id?: string;
  accepted?: boolean;
  state?: BlackboxRunState | string;
  run?: BlackboxRun | null;
  [key: string]: unknown;
}

export interface BlackboxScheduleTrigger {
  status?: string;
  scheduled_for_utc?: string | null;
  scheduled_for_local?: string | null;
  recorded_at_utc?: string | null;
  run_id?: string | null;
  reason?: string | null;
}

export interface BlackboxSchedule {
  schedule_id: string;
  plan_id: string;
  scenario_ids: string[];
  scenario_id?: string;
  allowed_scenario_ids?: string[];
  enabled: boolean;
  state: string;
  timezone: string;
  time_local: string;
  window_start_local: string;
  window_end_local: string;
  weekdays: number[];
  retry_count: number;
  stop_on_non_passed: boolean;
  authorization_configured: boolean;
  authorization_valid_from_utc?: string | null;
  authorization_valid_until_utc?: string | null;
  next_scheduled_for_utc?: string | null;
  next_scheduled_for_local?: string | null;
  suspended_reason?: string | null;
  last_trigger?: BlackboxScheduleTrigger | null;
}

export interface BlackboxSchedulesResult {
  schedules: BlackboxSchedule[];
}

export interface BlackboxScheduleUpdateRequest {
  enabled: boolean;
  scenario_id: string;
  weekdays: number[];
  time_local: string;
}
