import { requestJson } from "./client";
import type {
  AcceptanceBatch,
  AcceptanceBatchCreateRequest,
  AcceptanceBatchesResult,
  AcceptanceTrackUpdateRequest,
  BlackboxCancelResult,
  BlackboxHistoryResult,
  BlackboxHistoryQuery,
  BlackboxRun,
  BlackboxRunRequest,
  BlackboxScenario,
  BlackboxSchedule,
  BlackboxScheduleUpdateRequest,
  BlackboxSchedulesResult,
  BlackboxStatus,
} from "./types";

export const blackboxApi = {
  getStatus: () => requestJson<BlackboxStatus>("/api/status"),
  getScenarios: () => requestJson<BlackboxScenario[]>("/api/scenarios"),
  getSchedules: () => requestJson<BlackboxSchedulesResult>("/api/schedules"),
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
  cancelRun: (runId: string) => requestJson<BlackboxCancelResult>(`/api/runs/${encodeURIComponent(runId)}/cancel`, { method: "POST" }),
};

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isBlackboxRun(value: unknown): value is BlackboxRun {
  return isRecord(value) && typeof value.run_id === "string" && typeof value.scenario_id === "string";
}

function isBlackboxSchedule(value: unknown): value is BlackboxSchedule {
  return isRecord(value)
    && typeof value.schedule_id === "string"
    && typeof value.plan_id === "string"
    && Array.isArray(value.scenario_ids)
    && value.scenario_ids.every((item) => typeof item === "string")
    && Array.isArray(value.allowed_scenario_ids)
    && value.allowed_scenario_ids.every((item) => typeof item === "string")
    && typeof value.enabled === "boolean"
    && typeof value.state === "string"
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

function isAcceptanceBatch(value: unknown): value is AcceptanceBatch {
  const expectedTrackIds = ["foundation", "executor", "command", "sse", "client_revit", "command_oracle", "websocket_recovery", "multi_device", "exit_restart"];
  if (!isRecord(value) || !Array.isArray(value.tracks)) return false;
  const tracks: unknown[] = value.tracks;
  return typeof value.batch_id === "string"
    && typeof value.label === "string"
    && typeof value.device_alias === "string"
    && typeof value.test_model_alias === "string"
    && typeof value.authorization_reference_fingerprint === "string"
    && typeof value.authorized_from_utc === "string"
    && typeof value.authorized_until_utc === "string"
    && typeof value.created_at_utc === "string"
    && typeof value.updated_at_utc === "string"
    && ["INCOMPLETE", "BLOCKED", "READY_FOR_OWNER_REVIEW"].includes(String(value.status))
    && tracks.length === expectedTrackIds.length
    && tracks.every(isAcceptanceTrack)
    && expectedTrackIds.every((id) => tracks.some((track) => isRecord(track) && track.track_id === id));
}

function isAcceptanceTrack(value: unknown) {
  return isRecord(value)
    && typeof value.track_id === "string"
    && (value.kind === "AUTOMATED" || value.kind === "MANUAL")
    && typeof value.status === "string"
    && (value.kind !== "AUTOMATED" || typeof value.scenario_id === "string");
}
