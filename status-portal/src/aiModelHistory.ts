import type { AiModelKey, PublicState, StatusHistoryDay, StatusHistoryRun } from "./api";
import { toShanghaiDateKey } from "./statusPresentation";

export function modelHistoryRuns(runs: StatusHistoryRun[], key: AiModelKey): StatusHistoryRun[] {
  return runs.flatMap((run) => {
    const ai = run.checks.find((check) => check.key === "ai-service-connectivity");
    if (!ai) return [];
    const model = ai.models?.find((item) => item.key === key);
    const state = model?.state ?? "UNKNOWN";
    return [{
      started_at_utc: run.started_at_utc,
      ended_at_utc: run.ended_at_utc,
      state,
      checks: [{ key: "ai-service-connectivity" as const, name: model?.name ?? key, state }],
    }];
  });
}

export function latestModelResult(runs: StatusHistoryRun[], key: AiModelKey): StatusHistoryRun | null {
  return modelHistoryRuns(runs, key)
    .filter((run) => run.state === "HEALTHY" || run.state === "ATTENTION")
    .sort((first, second) => {
      const firstTime = Date.parse(first.ended_at_utc ?? first.started_at_utc ?? "");
      const secondTime = Date.parse(second.ended_at_utc ?? second.started_at_utc ?? "");
      return secondTime - firstTime;
    })[0] ?? null;
}

function dayState(states: PublicState[]): PublicState {
  if (states.includes("ATTENTION") || (states.includes("HEALTHY") && states.includes("UNKNOWN"))) return "ATTENTION";
  if (states.includes("CHECKING")) return "CHECKING";
  if (states.includes("HEALTHY")) return "HEALTHY";
  return "UNKNOWN";
}

export function modelHistoryDays(dates: StatusHistoryDay[], runs: StatusHistoryRun[], key: AiModelKey): StatusHistoryDay[] {
  const modelRuns = modelHistoryRuns(runs, key);
  return dates.map(({ date }) => {
    const states = modelRuns
      .filter((run) => toShanghaiDateKey(run.ended_at_utc ?? run.started_at_utc) === date)
      .map((run) => run.state);
    return {
      date,
      state: dayState(states),
      total_runs: states.length,
      healthy_runs: states.filter((state) => state === "HEALTHY").length,
      attention_runs: states.filter((state) => state === "ATTENTION").length,
      checking_runs: states.filter((state) => state === "CHECKING").length,
      unknown_runs: states.filter((state) => state === "UNKNOWN").length,
    };
  });
}
