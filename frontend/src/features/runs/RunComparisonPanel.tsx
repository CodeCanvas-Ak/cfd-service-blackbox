import { useMemo, useState } from "react";
import { ArrowDownRight, ArrowUpRight, GitCompareArrows, Minus, ShieldCheck } from "lucide-react";
import type { BlackboxRun, BlackboxRunStep, BlackboxScenario } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { StateBadge } from "../../components/StateBadge";
import { formatDateTime, formatDuration, getStateLabel, isTerminalState, normalizeState, sortRuns } from "../../constants/states";
import "./RunComparisonPanel.css";

interface RunComparisonPanelProps {
  runs: BlackboxRun[];
  scenarios: BlackboxScenario[];
}

type StepChange = "REGRESSED" | "RECOVERED" | "CHANGED" | "UNCHANGED" | "ADDED" | "MISSING";

interface ComparedStep {
  id: string;
  baseline?: BlackboxRunStep;
  latest?: BlackboxRunStep;
  change: StepChange;
}

const changeLabels: Record<StepChange, string> = {
  REGRESSED: "新增异常",
  RECOVERED: "已恢复",
  CHANGED: "状态变化",
  UNCHANGED: "未变化",
  ADDED: "新增检查项",
  MISSING: "本轮未返回",
};

function stepId(step: BlackboxRunStep) {
  return step.case_id || step.step_id || "UNKNOWN_STEP";
}

function classifyStep(baseline?: BlackboxRunStep, latest?: BlackboxRunStep): StepChange {
  if (!baseline) return "ADDED";
  if (!latest) return "MISSING";
  const before = normalizeState(baseline.state);
  const after = normalizeState(latest.state);
  if (before === after) return "UNCHANGED";
  if (before === "PASSED" && after !== "PASSED") return "REGRESSED";
  if (before !== "PASSED" && after === "PASSED") return "RECOVERED";
  return "CHANGED";
}

function compareSteps(baseline: BlackboxRun, latest: BlackboxRun): ComparedStep[] {
  const before = new Map((baseline.steps || []).map((step) => [stepId(step), step]));
  const after = new Map((latest.steps || []).map((step) => [stepId(step), step]));
  return [...new Set([...before.keys(), ...after.keys()])].map((id) => {
    const baselineStep = before.get(id);
    const latestStep = after.get(id);
    return { id, baseline: baselineStep, latest: latestStep, change: classifyStep(baselineStep, latestStep) };
  });
}

function evidenceComplete(run: BlackboxRun) {
  return Boolean(run.final_commit_id && run.evidence?.result_path && run.evidence?.events_path && run.evidence?.final_commit_path);
}

function durationDelta(baseline: BlackboxRun, latest: BlackboxRun) {
  if (typeof baseline.duration_ms !== "number" || typeof latest.duration_ms !== "number") return null;
  return latest.duration_ms - baseline.duration_ms;
}

export function RunComparisonPanel({ runs, scenarios }: RunComparisonPanelProps) {
  const terminalRuns = useMemo(() => sortRuns(runs.filter((run) => isTerminalState(run.state))), [runs]);
  const groups = useMemo(() => {
    const result = new Map<string, BlackboxRun[]>();
    for (const run of terminalRuns) result.set(run.scenario_id, [...(result.get(run.scenario_id) || []), run]);
    return result;
  }, [terminalRuns]);
  const comparableIds = useMemo(() => [...groups.entries()].filter(([, items]) => items.length >= 2).map(([id]) => id), [groups]);
  const [selectedScenarioId, setSelectedScenarioId] = useState(comparableIds[0] || "");
  const scenarioId = comparableIds.includes(selectedScenarioId) ? selectedScenarioId : comparableIds[0] || "";
  const scenarioRuns = groups.get(scenarioId) || [];
  const latest = scenarioRuns[0];
  const baselines = scenarioRuns.slice(1);
  const [selectedBaselineRunId, setSelectedBaselineRunId] = useState("");
  const baseline = baselines.find((run) => run.run_id === selectedBaselineRunId) || baselines[0];

  const compared = latest && baseline ? compareSteps(baseline, latest) : [];
  const regressed = compared.filter((item) => item.change === "REGRESSED" || item.change === "MISSING").length;
  const recovered = compared.filter((item) => item.change === "RECOVERED").length;
  const changed = compared.filter((item) => item.change !== "UNCHANGED").length;
  const delta = latest && baseline ? durationDelta(baseline, latest) : null;
  const scenarioTitle = (id: string) => scenarios.find((scenario) => scenario.id === id)?.title || id;
  const trendRuns = scenarioRuns.slice(0, 8).reverse();
  const maxDuration = Math.max(...trendRuns.map((run) => run.duration_ms || 0), 1);

  return <section id="comparison" className="run-comparison-section">
    <div className="section-heading section-heading-spaced comparison-heading"><div><span className="eyebrow">REGRESSION ANALYSIS</span><h2>回归趋势与基线对比</h2><p>用同一场景的已提交终态结果做横向比较；历史趋势帮助定位退化，但不替代当前现场结论。</p></div><span className="timestamp">{comparableIds.length} 个场景可比较</span></div>
    {!comparableIds.length ? <EmptyState message="至少积累同一场景的两次终态运行后，才能生成基线对比。" /> : latest && baseline ? <>
      <div className="comparison-selectors">
        <label>场景<select value={scenarioId} onChange={(event) => { setSelectedScenarioId(event.target.value); setSelectedBaselineRunId(""); }}>{comparableIds.map((id) => <option key={id} value={id}>{scenarioTitle(id)}</option>)}</select></label>
        <label>对比基线<select value={baseline.run_id} onChange={(event) => setSelectedBaselineRunId(event.target.value)}>{baselines.map((run, index) => <option key={run.run_id} value={run.run_id}>{index === 0 ? "上一次" : formatDateTime(run.started_at_utc)} · {getStateLabel(run.state)} · {run.run_id}</option>)}</select></label>
        <div className="comparison-latest"><span>当前结果</span><strong>{formatDateTime(latest.started_at_utc)}</strong><small className="monospace">{latest.run_id}</small></div>
      </div>
      <div className="comparison-summary">
        <article><span>结论变化</span><div><StateBadge state={baseline.state} /><GitCompareArrows size={14} /><StateBadge state={latest.state} /></div><small>{normalizeState(baseline.state) === normalizeState(latest.state) ? "结论未变化" : "结论发生变化"}</small></article>
        <article className={regressed ? "comparison-attention" : undefined}><span>步骤变化</span><strong>{changed}</strong><small>{regressed} 项新增异常 · {recovered} 项恢复</small></article>
        <article><span>耗时变化</span><strong>{delta === null ? "—" : `${delta > 0 ? "+" : ""}${formatDuration(delta)}`}</strong><small>{delta === null ? "缺少可比较耗时" : delta > 0 ? "本轮更慢" : delta < 0 ? "本轮更快" : "耗时相同"}</small></article>
        <article className={evidenceComplete(latest) ? undefined : "comparison-attention"}><span>本轮证据</span><strong>{evidenceComplete(latest) ? "完整" : "待确认"}</strong><small>{evidenceComplete(latest) ? "result + events + final.commit" : "不能作为可复核结论"}</small></article>
      </div>
      <div className="comparison-trend" role="img" aria-label={`${scenarioTitle(scenarioId)} 最近 ${trendRuns.length} 次终态运行趋势`}><div className="comparison-trend-head"><h3>最近运行趋势</h3><span>柱高表示耗时，颜色表示结论</span></div><div className="comparison-bars">{trendRuns.map((run) => { const height = Math.max(18, Math.round(((run.duration_ms || 0) / maxDuration) * 100)); const state = normalizeState(run.state).toLowerCase(); return <div className="comparison-bar-item" key={run.run_id} aria-label={`${formatDateTime(run.started_at_utc)}，${getStateLabel(run.state)}，${formatDuration(run.duration_ms)}`}><span className={`comparison-bar state-${state}`} style={{ height: `${height}%` }} /><small>{getStateLabel(run.state)}</small></div>; })}</div></div>
      <div className="comparison-step-table"><div className="comparison-table-heading"><div><h3>检查项差异</h3><span>{scenarioTitle(scenarioId)}</span></div><div className="comparison-legend"><span><ArrowUpRight size={13} />新增异常 {regressed}</span><span><ArrowDownRight size={13} />恢复 {recovered}</span><span><Minus size={13} />未变化 {compared.length - changed}</span></div></div><div className="table-wrap"><table><caption className="sr-only">两次运行的检查项状态差异</caption><thead><tr><th>检查项</th><th>基线</th><th>本轮</th><th>变化</th><th>本轮说明</th></tr></thead><tbody>{compared.map((item) => <tr key={item.id} className={`comparison-row-${item.change.toLowerCase()}`}><td className="monospace">{item.id}</td><td>{item.baseline ? <StateBadge state={item.baseline.state} /> : "—"}</td><td>{item.latest ? <StateBadge state={item.latest.state} /> : "—"}</td><td><span className={`comparison-change comparison-change-${item.change.toLowerCase()}`}>{changeLabels[item.change]}</span></td><td>{item.latest?.message || item.latest?.observed_code || "—"}</td></tr>)}</tbody></table></div></div>
      <p className="comparison-boundary"><ShieldCheck size={14} />只比较同一 `scenario_id` 的既有已提交终态；未提交或被隔离证据不会被当作基线。</p>
    </> : null}
  </section>;
}
