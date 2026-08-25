import { requestJson } from "./client";
import type {
  BlackboxCancelResult,
  BlackboxHistoryResult,
  BlackboxRun,
  BlackboxRunRequest,
  BlackboxScenario,
  BlackboxSchedulesResult,
  BlackboxStatus,
} from "./types";

export const blackboxApi = {
  getStatus: () => requestJson<BlackboxStatus>("/api/status"),
  getScenarios: () => requestJson<BlackboxScenario[]>("/api/scenarios"),
  getSchedules: () => requestJson<BlackboxSchedulesResult>("/api/schedules"),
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
