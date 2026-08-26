import { requestJson } from "./client";
import type {
  BlackboxCancelResult,
  BlackboxHistoryResult,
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
  getRuns: async (): Promise<BlackboxHistoryResult> => {
    const payload = await requestJson<BlackboxHistoryResult | BlackboxRun[]>("/api/runs");
    return Array.isArray(payload) ? { runs: payload, warnings: [] } : { runs: payload.runs ?? [], warnings: payload.warnings ?? [] };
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
