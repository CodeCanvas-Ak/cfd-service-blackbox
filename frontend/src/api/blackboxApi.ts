import { requestJson } from "./client";
import { AuthMonitorName, AuthMonitorResults } from "./types";
import type {
  AcceptanceBatch,
  AcceptanceAiSessionSummary,
  AcceptanceBatchCreateRequest,
  AcceptanceBatchesResult,
  AcceptanceTrackUpdateRequest,
  BlackboxCancelResult,
  BlackboxHistoryResult,
  BlackboxHistoryQuery,
  BlackboxRun,
  BlackboxRunRequest,
  QuickTestStatus,
  BlackboxScenario,
  BlackboxSchedule,
  BlackboxScheduleOccurrence,
  BlackboxScheduleOccurrencesResult,
  BlackboxScheduleUpdateRequest,
  BlackboxSchedulesResult,
  BlackboxStatus,
  AuthMonitorStatus,
} from "./types";

export const blackboxApi = {
  getStatus: () => requestJson<BlackboxStatus>("/api/status"),
  getQuickTestStatus: () => requestJson<QuickTestStatus>("/api/quick-test/status"),
  getAuthMonitorStatus: async (): Promise<AuthMonitorStatus> => {
    const payload = await requestJson<unknown>("/api/auth-monitor/status");
    if (!isAuthMonitorStatus(payload)) throw new Error("服务返回的认证监测摘要不完整。");
    return payload;
  },
  runAuthMonitor: async (): Promise<void> => {
    await requestJson<unknown>("/api/auth-monitor/run", { method: "POST", body: "{}" });
  },
  getScenarios: () => requestJson<BlackboxScenario[]>("/api/scenarios"),
  getSchedules: async (): Promise<BlackboxSchedulesResult> => {
    const payload = await requestJson<unknown>("/api/schedules");
    if (!isRecord(payload) || !Array.isArray(payload.schedules) || !payload.schedules.every(isBlackboxSchedule))
      throw new Error("服务返回的定时计划列表不完整。");
    return { schedules: payload.schedules };
  },
  getAcceptanceBatches: async (): Promise<AcceptanceBatchesResult> => {
    const payload = await requestJson<unknown>("/api/acceptance-batches");
    if (!isRecord(payload) || !Array.isArray(payload.batches) || !payload.batches.every(isAcceptanceBatch))
      throw new Error("服务返回的验收批次列表不完整。");
    return { batches: payload.batches };
  },
  createAcceptanceBatch: async (request: AcceptanceBatchCreateRequest): Promise<AcceptanceBatch> => {
    const payload = await requestJson<unknown>("/api/acceptance-batches", { method: "POST", body: JSON.stringify(request) });
    if (!isAcceptanceBatch(payload)) throw new Error("服务返回的验收批次摘要不完整。");
    return payload;
  },
  updateAcceptanceTrack: async (batchId: string, trackId: string, request: AcceptanceTrackUpdateRequest): Promise<AcceptanceBatch> => {
    const payload = await requestJson<unknown>(`/api/acceptance-batches/${encodeURIComponent(batchId)}/tracks/${encodeURIComponent(trackId)}`, { method: "PUT", body: JSON.stringify(request) });
    if (!isAcceptanceBatch(payload)) throw new Error("服务返回的验收批次摘要不完整。");
    return payload;
  },
  updateSchedule: async (scheduleId: string, request: BlackboxScheduleUpdateRequest): Promise<BlackboxSchedule> => {
    const payload = await requestJson<unknown>(`/api/schedules/${encodeURIComponent(scheduleId)}`, {
      method: "PUT",
      body: JSON.stringify(request),
    });
    const schedule = isRecord(payload) && isRecord(payload.schedule) ? payload.schedule : payload;
    if (!isBlackboxSchedule(schedule)) {
      throw new Error("服务返回的定时计划摘要不完整。");
    }
    return schedule;
  },
  revokeScheduleAuthorization: async (scheduleId: string): Promise<BlackboxSchedule> => {
    const payload = await requestJson<unknown>(`/api/schedules/${encodeURIComponent(scheduleId)}/authorization`, { method: "DELETE" });
    return readSchedulePayload(payload);
  },
  resumeSchedule: async (scheduleId: string): Promise<BlackboxSchedule> => {
    const payload = await requestJson<unknown>(`/api/schedules/${encodeURIComponent(scheduleId)}/resume`, { method: "POST" });
    return readSchedulePayload(payload);
  },
  getScheduleOccurrences: async (scheduleId: string, limit = 20): Promise<BlackboxScheduleOccurrencesResult> => {
    const payload = await requestJson<unknown>(`/api/schedules/${encodeURIComponent(scheduleId)}/occurrences?limit=${limit}`);
    if (!isRecord(payload) || !Array.isArray(payload.occurrences) || !payload.occurrences.every(isBlackboxScheduleOccurrence)) {
      throw new Error("服务返回的定时记录列表不完整。");
    }
    return { occurrences: payload.occurrences };
  },
  getRuns: async (query: BlackboxHistoryQuery = {}): Promise<BlackboxHistoryResult> => {
    const values = new URLSearchParams();
    if (query.cursor) values.set("cursor", query.cursor);
    if (query.page_size) values.set("page_size", String(query.page_size));
    if (query.scenario_id) values.set("scenario_id", query.scenario_id);
    if (query.started_from_utc) values.set("started_from_utc", query.started_from_utc);
    if (query.started_to_utc) values.set("started_to_utc", query.started_to_utc);
    if (query.states?.length) values.set("state", query.states.join(","));
    const suffix = values.size ? `?${values.toString()}` : "";
    const payload = await requestJson<BlackboxHistoryResult | BlackboxRun[]>(`/api/runs${suffix}`);
    return Array.isArray(payload)
      ? { runs: payload, warnings: [], next_cursor: null, has_more: false }
      : {
          runs: payload.runs ?? [],
          warnings: payload.warnings ?? [],
          next_cursor: payload.next_cursor ?? null,
          has_more: payload.has_more ?? false,
        };
  },
  getRun: (runId: string) => requestJson<BlackboxRun>(`/api/runs/${encodeURIComponent(runId)}`),
  createRun: async (request: BlackboxRunRequest): Promise<BlackboxRun> => {
    const payload = await requestJson<unknown>("/api/runs", {
      method: "POST",
      body: JSON.stringify(request),
    });
    const run = isRecord(payload) && isRecord(payload.run) ? payload.run : payload;
    if (!isBlackboxRun(run)) {
      throw new Error("服务返回的运行摘要不完整。");
    }
    return run;
  },
  startQuickTest: async (): Promise<BlackboxRun> => {
    const payload = await requestJson<unknown>("/api/quick-test", { method: "POST" });
    const run = isRecord(payload) && isRecord(payload.run) ? payload.run : payload;
    if (!isBlackboxRun(run)) throw new Error("服务返回的一键测试摘要不完整。");
    return run;
  },
  cancelRun: (runId: string) => requestJson<BlackboxCancelResult>(`/api/runs/${encodeURIComponent(runId)}/cancel`, { method: "POST" }),
};

const authMonitorResultSet = new Set<string>(AuthMonitorResults);
const authMonitorSessionStateSet = new Set<string>([
  "NOT_CHECKED",
  "AUTHENTICATED",
  "REAUTHENTICATION_REQUIRED",
  "NOT_AUTHORIZED",
  "ERROR",
]);

/** Strict, fail-closed validation for the redacted local authentication summary. */
export function isAuthMonitorStatus(value: unknown): value is AuthMonitorStatus {
  if (!isRecord(value)) return false;
  const expectedKeys = [
    "schema_version",
    "monitor_name",
    "result",
    "observed_at_utc",
    "target_accessed",
    "profile_configured",
    "session_state",
    "surface",
    "identity",
    "ai",
    "failure_stage",
    "redacted_summary",
  ];
  if (!hasExactKeys(value, expectedKeys)) return false;
  if (value.schema_version !== 1
    || value.monitor_name !== AuthMonitorName
    || typeof value.result !== "string"
    || !authMonitorResultSet.has(value.result)
    || (value.observed_at_utc !== null && (typeof value.observed_at_utc !== "string" || !isUtcTimestamp(value.observed_at_utc)))
    || typeof value.target_accessed !== "boolean"
    || typeof value.profile_configured !== "boolean"
    || typeof value.session_state !== "string"
    || !authMonitorSessionStateSet.has(value.session_state)
    || !isAuthMonitorSurface(value.surface)
    || !isAuthMonitorIdentity(value.identity)
    || !isAuthMonitorAiSummary(value.ai)
    || (value.failure_stage !== null && (typeof value.failure_stage !== "string" || !isBoundedSafeText(value.failure_stage, 120)))
    || typeof value.redacted_summary !== "string"
    || !isBoundedSafeText(value.redacted_summary, 500)) return false;
  return true;
}

function isAuthMonitorSurface(value: unknown): value is AuthMonitorStatus["surface"] {
  return isRecord(value)
    && hasExactKeys(value, ["unauthenticated_gate_checked", "unauthenticated_gate_passed", "authenticated_floating_checked", "authenticated_floating_visible"])
    && typeof value.unauthenticated_gate_checked === "boolean"
    && typeof value.unauthenticated_gate_passed === "boolean"
    && typeof value.authenticated_floating_checked === "boolean"
    && typeof value.authenticated_floating_visible === "boolean";
}

function isAuthMonitorIdentity(value: unknown): value is AuthMonitorStatus["identity"] {
  return isRecord(value)
    && hasExactKeys(value, ["authenticated", "account_present", "device_present"])
    && typeof value.authenticated === "boolean"
    && typeof value.account_present === "boolean"
    && typeof value.device_present === "boolean";
}

function isAuthMonitorAiSummary(value: unknown): value is AuthMonitorStatus["ai"] {
  return isRecord(value)
    && hasExactKeys(value, ["request_sent", "sse_started", "terminal_received", "tool_call_detected", "provider_or_key_input_required", "conversation_restored"])
    && typeof value.request_sent === "boolean"
    && typeof value.sse_started === "boolean"
    && typeof value.terminal_received === "boolean"
    && typeof value.tool_call_detected === "boolean"
    && typeof value.provider_or_key_input_required === "boolean"
    && typeof value.conversation_restored === "boolean";
}

function hasExactKeys(value: Record<string, unknown>, keys: string[]) {
  const actual = Object.keys(value).sort();
  return actual.length === keys.length && actual.every((key, index) => key === [...keys].sort()[index]);
}

function isBoundedSafeText(value: string, maxLength: number) {
  return value.length > 0 && value.length <= maxLength && !/\p{Cc}/u.test(value);
}

function isUtcTimestamp(value: string) {
  return value.length <= 80
    && !/\p{Cc}/u.test(value)
    && /(?:Z|\+00:00)$/.test(value)
    && Number.isFinite(Date.parse(value));
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isBlackboxRun(value: unknown): value is BlackboxRun {
  return isRecord(value) && typeof value.run_id === "string" && typeof value.scenario_id === "string";
}

function isBlackboxSchedule(value: unknown): value is BlackboxSchedule {
  return isRecord(value)
    && !("authorization_reference" in value)
    && !("authorization" in value)
    && typeof value.contract_id === "string"
    && typeof value.legacy === "boolean"
    && typeof value.read_only === "boolean"
    && typeof value.schedule_id === "string"
    && typeof value.plan_id === "string"
    && Array.isArray(value.scenario_ids)
    && value.scenario_ids.every((item) => typeof item === "string")
    && Array.isArray(value.allowed_scenario_ids)
    && value.allowed_scenario_ids.every((item) => typeof item === "string")
    && typeof value.enabled === "boolean"
    && typeof value.state === "string"
    && ["DAILY", "WEEKDAYS", "HOURLY", "HOURLY_WEEKDAYS"].includes(String(value.cadence))
    && typeof value.timezone === "string"
    && typeof value.time_local === "string"
    && typeof value.window_start_local === "string"
    && typeof value.window_end_local === "string"
    && Array.isArray(value.weekdays)
    && value.weekdays.every((item) => typeof item === "number")
    && typeof value.retry_count === "number"
    && typeof value.stop_on_non_passed === "boolean"
    && typeof value.authorization_configured === "boolean";
}

function readSchedulePayload(payload: unknown): BlackboxSchedule {
  const schedule = isRecord(payload) && isRecord(payload.schedule) ? payload.schedule : payload;
  if (!isBlackboxSchedule(schedule)) throw new Error("服务返回的定时计划摘要不完整。");
  return schedule;
}

function isBlackboxScheduleOccurrence(value: unknown): value is BlackboxScheduleOccurrence {
  return isRecord(value)
    && typeof value.scheduled_for_utc === "string"
    && typeof value.scheduled_for_local === "string"
    && typeof value.status === "string"
    && typeof value.recorded_at_utc === "string"
    && (value.run_id == null || typeof value.run_id === "string")
    && (value.run_terminal_state == null || typeof value.run_terminal_state === "string")
    && (value.evidence_integrity == null || typeof value.evidence_integrity === "string")
    && (value.reason == null || typeof value.reason === "string");
}

function isAcceptanceBatch(value: unknown): value is AcceptanceBatch {
  if (!isRecord(value) || !Array.isArray(value.tracks)) return false;
  const tracks: unknown[] = value.tracks;
  return typeof value.schema_version === "number"
    && typeof value.contract_id === "string"
    && typeof value.legacy === "boolean"
    && typeof value.read_only === "boolean"
    && typeof value.has_exceptions === "boolean"
    && typeof value.batch_id === "string"
    && typeof value.label === "string"
    && typeof value.device_alias === "string"
    && typeof value.test_model_alias === "string"
    && typeof value.authorization_reference_fingerprint === "string"
    && typeof value.authorized_from_utc === "string"
    && typeof value.authorized_until_utc === "string"
    && typeof value.created_at_utc === "string"
    && typeof value.updated_at_utc === "string"
    && ["INCOMPLETE", "BLOCKED", "READY_FOR_OWNER_REVIEW"].includes(String(value.status))
    && tracks.length > 0
    && tracks.every(isAcceptanceTrack)
    && new Set(tracks.map((track) => isRecord(track) ? track.track_id : null)).size === tracks.length;
}

function isAcceptanceTrack(value: unknown) {
  if (!isRecord(value) || !Array.isArray(value.allowed_statuses)) return false;
  const knownManualStatuses = new Set(["PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "NOT_AUTHORIZED", "NOT_APPLICABLE", "DEFERRED_BY_DESIGN", "RISK_ACCEPTED"]);
  const knownAutomatedStatuses = new Set(["NOT_LINKED", "INVALIDATED", "PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "ERROR", "CANCELLED", "INTERRUPTED"]);
  const allowedStatuses = value.allowed_statuses;
  const statusesAreValid = allowedStatuses.every((item) => typeof item === "string" && knownManualStatuses.has(item))
    && new Set(allowedStatuses).size === allowedStatuses.length;
  const statusScopeIsValid = !allowedStatuses.includes("NOT_APPLICABLE") || value.track_id === "legacy_bootstrap";
  const riskScopeIsValid = !allowedStatuses.includes("RISK_ACCEPTED") || value.track_id === "update_e2e";
  const currentStatusIsValid = typeof value.status === "string"
    && (value.kind === "AUTOMATED"
      ? knownAutomatedStatuses.has(value.status)
      : value.status === "NOT_REVIEWED" || (knownManualStatuses.has(value.status) && allowedStatuses.includes(value.status)));
  const aiSummary = value.ai_session_summary;
  const aiSummaryScopeIsValid = aiSummary == null || (
    value.kind === "MANUAL"
    && value.track_id === "ai_session"
    && isAcceptanceAiSessionSummary(aiSummary)
    && (value.status !== "PASSED" || isPassingAiSessionSummary(aiSummary))
  );
  const orchestrationSummary = value.ai_command_orchestration_summary;
  const orchestrationSummaryScopeIsValid = orchestrationSummary == null || (
    value.kind === "AUTOMATED"
    && value.track_id === "ai_command_orchestration"
    && isAcceptanceAiCommandOrchestrationSummary(orchestrationSummary)
  );
  const skillPackageSummary = value.skill_package_summary;
  const skillPackageSummaryScopeIsValid = skillPackageSummary == null || (
    value.kind === "AUTOMATED"
    && value.track_id === "skill_package"
    && isAcceptanceSkillPackageSummary(skillPackageSummary)
  );
  return statusesAreValid
    && statusScopeIsValid
    && riskScopeIsValid
    && typeof value.track_id === "string"
    && (value.kind === "AUTOMATED" || value.kind === "MANUAL")
    && typeof value.title === "string"
    && typeof value.description === "string"
    && Array.isArray(value.requirement_ids)
    && value.requirement_ids.every((item) => typeof item === "string")
    && aiSummaryScopeIsValid
    && orchestrationSummaryScopeIsValid
    && skillPackageSummaryScopeIsValid
    && currentStatusIsValid
    && (value.kind !== "AUTOMATED" || typeof value.scenario_id === "string")
    && (value.kind !== "AUTOMATED" || allowedStatuses.length === 0)
    && (value.kind !== "MANUAL" || allowedStatuses.length > 0);
}

function isAcceptanceAiCommandOrchestrationSummary(value: unknown): value is import("./types").AcceptanceAiCommandOrchestrationSummary {
  if (!isRecord(value) || !Array.isArray(value.event_order)) return false;
  return Number.isInteger(value.http_status)
    && Number(value.http_status) >= 100
    && Number(value.http_status) <= 599
    && typeof value.content_type === "string"
    && value.content_type.trim().length > 0
    && value.content_type.length <= 80
    && value.event_order.every((item) => typeof item === "string" && item.length <= 80)
    && isBoundedInteger(value.tool_event_count, 100_000)
    && isBoundedInteger(value.command_result_count, 100_000)
    && isBoundedInteger(value.retry_event_count, 100_000)
    && isBoundedInteger(value.first_business_event_ms, 86_400_000)
    && (value.terminal_event === "done" || value.terminal_event === "error")
    && isBoundedInteger(value.terminal_event_ms, 86_400_000)
    && value.terminal_event_ms >= value.first_business_event_ms
    && typeof value.conversation_persisted === "boolean"
    && (value.command_id_fingerprints === undefined || (Array.isArray(value.command_id_fingerprints) && value.command_id_fingerprints.every((item) => typeof item === "string" && item.length <= 128)));
}

function isAcceptanceSkillPackageSummary(value: unknown): value is import("./types").AcceptanceSkillPackageSummary {
  if (!isRecord(value)) return false;
  return Number.isInteger(value.http_status)
    && Number(value.http_status) >= 100
    && Number(value.http_status) <= 599
    && typeof value.content_type === "string"
    && value.content_type.trim().length > 0
    && value.content_type.length <= 120
    && isBoundedInteger(value.response_bytes, 536_870_912)
    && typeof value.is_zip === "boolean"
    && (value.file_name === undefined || value.file_name === null || (typeof value.file_name === "string" && value.file_name.length <= 255 && !Array.from(value.file_name).some((character) => character === "\\" || character === "/" || character.charCodeAt(0) < 0x20)))
    && (value.size_verified === undefined || typeof value.size_verified === "boolean")
    && (value.hash_verified === undefined || value.hash_verified === null || typeof value.hash_verified === "boolean");
}

function isBoundedInteger(value: unknown, maximum: number): value is number {
  return typeof value === "number" && Number.isInteger(value) && value >= 0 && value <= maximum;
}

function isAcceptanceAiSessionSummary(value: unknown): value is AcceptanceAiSessionSummary {
  if (!isRecord(value)) return false;
  const contentType = typeof value.content_type === "string" ? value.content_type.trim() : "";
  const textEventCount = value.text_event_count;
  const firstBusinessEventMs = value.first_business_event_ms;
  const terminalEventMs = value.terminal_event_ms;
  return Number.isInteger(value.http_status)
    && Number(value.http_status) >= 100
    && Number(value.http_status) <= 599
    && contentType.length > 0
    && contentType.length <= 80
    && !/\p{Cc}/u.test(contentType)
    && (value.terminal_event === "done" || value.terminal_event === "error")
    && isBoundedInteger(textEventCount, 100_000)
    && isBoundedInteger(value.tool_event_count, 100_000)
    && isBoundedInteger(value.retry_event_count, 100_000)
    && isBoundedInteger(firstBusinessEventMs, 86_400_000)
    && isBoundedInteger(terminalEventMs, 86_400_000)
    && (textEventCount > 0 || firstBusinessEventMs === 0)
    && (textEventCount === 0 || terminalEventMs >= firstBusinessEventMs)
    && typeof value.conversation_persisted === "boolean"
    && (value.provider_or_key_input_not_required == null || typeof value.provider_or_key_input_not_required === "boolean");
}

function isPassingAiSessionSummary(summary: AcceptanceAiSessionSummary) {
  return summary.http_status === 200
    && summary.content_type.trim().toLowerCase() === "text/event-stream"
    && summary.text_event_count >= 1
    && summary.first_business_event_ms <= 30_000
    && summary.terminal_event === "done"
    && summary.terminal_event_ms >= summary.first_business_event_ms
    && summary.terminal_event_ms <= 120_000
    && summary.tool_event_count === 0
    && summary.retry_event_count === 0
    && summary.conversation_persisted
    && summary.provider_or_key_input_not_required !== false;
}
