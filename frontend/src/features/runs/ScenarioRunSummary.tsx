import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { countStepStates, formatDateTime, normalizeState, sortRuns } from "../../constants/states";
import { StateBadge } from "../../components/StateBadge";
import { getScenarioPresentation } from "../scenarios/scenarioPresentation";

export function ScenarioRunSummary({ runs, scenarios = [] }: { runs: BlackboxRun[]; scenarios?: BlackboxScenario[] }) {
  const grouped = new Map<string, BlackboxRun[]>();
  const scenarioTitles = new Map(scenarios.map((scenario) => [scenario.id, getScenarioPresentation(scenario).title]));
  for (const run of sortRuns(runs)) grouped.set(run.scenario_id, [...(grouped.get(run.scenario_id) ?? []), run]);
  if (!grouped.size) return null;

  return <div className="scenario-run-summary" role="region" aria-label="按场景汇总运行结果">
    {[...grouped.entries()].map(([scenarioId, scenarioRuns]) => {
      const latest = scenarioRuns[0];
      const counts = scenarioRuns.reduce<Record<string, number>>((result, run) => {
        const state = normalizeState(run.state);
        result[state] = (result[state] ?? 0) + 1;
        return result;
      }, {});
      const passedSteps = countStepStates(latest.steps || []).PASSED || 0;
      return <article className="scenario-summary-item" key={scenarioId}>
        <div className="scenario-summary-head"><strong>{scenarioTitles.get(scenarioId) || "历史检查（名称未登记）"}</strong><StateBadge state={latest.state} /></div>
        <p>最近运行：{formatDateTime(latest.started_at_utc)}</p>
        <p>步骤：{passedSteps}/{latest.steps?.length || 0} 通过 · 共 {scenarioRuns.length} 次</p>
        <small>通过 {counts.PASSED || 0} · 未通过 {counts.FAILED || 0} · 阻断 {counts.BLOCKED || 0} · 待确认 {counts.INCONCLUSIVE || 0}</small>
        {(counts.ERROR || counts.CANCELLED || counts.INTERRUPTED) ? <small>异常 {counts.ERROR || 0} · 已停止 {counts.CANCELLED || 0} · 异常中断 {counts.INTERRUPTED || 0}</small> : null}
      </article>;
    })}
  </div>;
}
