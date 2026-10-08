import { describe, expect, it } from "vitest";
import type { StatusHistoryRun } from "./api";
import { latestModelResult, modelHistoryDays, modelHistoryRuns } from "./aiModelHistory";

const dates = ["2026-09-21", "2026-09-22"].map((date) => ({
  date, state: "UNKNOWN" as const, total_runs: 0, healthy_runs: 0,
  attention_runs: 0, checking_runs: 0, unknown_runs: 0,
}));
const runs: StatusHistoryRun[] = [
  {
    started_at_utc: "2026-09-22T06:00:00Z", ended_at_utc: "2026-09-22T07:00:00Z", state: "ATTENTION",
    checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "ATTENTION", models: [
      { key: "gpt-5.6-sol", name: "GPT-5.6 Sol", state: "HEALTHY" },
      { key: "gpt-5.6-terra", name: "GPT-5.6 Terra", state: "HEALTHY" },
      { key: "gpt-5.6-luna", name: "GPT-5.6 Luna", state: "HEALTHY" },
      { key: "gpt-6-astra", name: "GPT-6 Astra", state: "ATTENTION" },
      { key: "gpt-6-sol", name: "GPT-6 Sol", state: "HEALTHY" },
      { key: "gpt-6-luna", name: "GPT-6 Luna", state: "HEALTHY" },
      { key: "gpt-6.1-sol", name: "GPT-6.1 Sol", state: "HEALTHY" },
      { key: "deepseek-chat", name: "DeepSeek V4.1 Flash", state: "HEALTHY" },
    ] }],
  },
  {
    started_at_utc: "2026-09-22T05:00:00Z", ended_at_utc: "2026-09-22T05:01:00Z", state: "HEALTHY",
    checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "HEALTHY" }],
  },
];

describe("AI model history", () => {
  it("counts each model from concrete runs without copying the aggregate result", () => {
    const sol = modelHistoryDays(dates, runs, "gpt-5.6-sol")[1];
    const astra = modelHistoryDays(dates, runs, "gpt-6-astra")[1];
    expect(sol).toMatchObject({ total_runs: 2, healthy_runs: 1, unknown_runs: 1, attention_runs: 0 });
    expect(astra).toMatchObject({ total_runs: 2, attention_runs: 1, unknown_runs: 1 });
    expect(modelHistoryRuns(runs, "gpt-5.6-sol").map((run) => run.state)).toEqual(["HEALTHY", "UNKNOWN"]);
    expect(modelHistoryRuns(runs, "gpt-6-astra").map((run) => run.state)).toEqual(["ATTENTION", "UNKNOWN"]);
  });

  it("keeps untested days empty", () => {
    expect(modelHistoryDays(dates, runs, "gpt-6-sol")[0]).toMatchObject({ total_runs: 0, state: "UNKNOWN" });
  });

  it("finds the latest terminal model result without treating a skipped run as a new result", () => {
    expect(latestModelResult(runs, "gpt-5.6-sol")).toMatchObject({
      ended_at_utc: "2026-09-22T07:00:00Z",
      state: "HEALTHY",
    });
    expect(latestModelResult(runs, "gpt-6-astra")).toMatchObject({
      ended_at_utc: "2026-09-22T07:00:00Z",
      state: "ATTENTION",
    });
  });
});
