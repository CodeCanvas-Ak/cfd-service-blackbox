import { requestJson } from "./client";
import { AuthMonitorName, AuthMonitorResults } from "./types";
import type {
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
  getQuickTestStatus: async (): Promise<QuickTestStatus> => {
    const payload = await requestJson<unknown>("/api/quick-test/status");
    if (!isRecord(payload) || typeof payload.available !== "boolean" ||
        typeof payload.retry_after_seconds !== "number" || !Number.isInteger(payload.retry_after_seconds) || payload.retry_after_seconds < 0) {
      throw new Error("服务返回的一键测试状态不完整。");
    }
    return payload as unknown as QuickTestStatus;
  },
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
    ...(Object.hasOwn(value, "session_verification") ? ["session_verification"] : []),
  ];
  if (!hasExactKeys(value, expectedKeys)) return false;
  if (value.session_verification !== undefined && value.session_verification !== null) {
    const verification = value.session_verification;
    if (!isRecord(verification) || !hasExactKeys(verification, ["observed_at_utc", "state"]) ||
        typeof verification.observed_at_utc !== "string" || !isUtcTimestamp(verification.observed_at_utc) ||
        typeof verification.state !== "string" || !["HEALTHY", "ATTENTION", "UNKNOWN"].includes(verification.state)) return false;
  }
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
    && (value.authorization_configured === undefined || typeof value.authorization_configured === "boolean");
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
