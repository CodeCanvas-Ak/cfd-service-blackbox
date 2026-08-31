import { useMemo, useState } from "react";
import { ArrowDownRight, ArrowRight, ArrowUpRight, GitCompareArrows, Minus } from "lucide-react";
import type { BlackboxAssertion, BlackboxRun, BlackboxRunStep, BlackboxScenario } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import { StateBadge } from "../../components/StateBadge";
import { formatDateTime, formatDuration, getStateLabel, isTerminalState, normalizeState, sortRuns } from "../../constants/states";
import { getScenarioPresentation } from "../scenarios/scenarioPresentation";
import { getStepPresentation, getStepTitle } from "./stepPresentation";
import "./RunComparisonPanel.css";

interface RunComparisonPanelProps {
  runs: BlackboxRun[];
  scenarios: BlackboxScenario[];
  loading?: boolean;
  refreshing?: boolean;
  error?: unknown;
  onRetry?: () => void;
}

type StepChange = "REGRESSED" | "RECOVERED" | "CHANGED" | "ASSERTIONS" | "UNCHANGED" | "ADDED" | "MISSING";

interface AssertionChanges {
  newlyFailed: string[];
  recovered: string[];
}

interface ComparedStep {
  id: string;
  baseline?: BlackboxRunStep;
  latest?: BlackboxRunStep;
  change: StepChange;
  assertions: AssertionChanges;
}

const changeLabels: Record<StepChange, string> = {
  REGRESSED: "新增异常",
  RECOVERED: "已恢复",
  CHANGED: "状态变化",
  ASSERTIONS: "断言变化",
  UNCHANGED: "未变化",
  ADDED: "新增检查项",
  MISSING: "本轮未返回",
};

function stepId(step: BlackboxRunStep) {
  return step.case_id || step.step_id || "UNKNOWN_STEP";
}

function assertionName(assertion: BlackboxAssertion, index: number) {
  return assertion.name?.trim() || `断言 ${index + 1}`;
}

function assertionStates(step?: BlackboxRunStep) {
  return new Map((step?.assertions || []).map((assertion, index) => [assertionName(assertion, index), assertion.passed]));
}

function compareAssertions(baseline?: BlackboxRunStep, latest?: BlackboxRunStep): AssertionChanges {
  const before = assertionStates(baseline);
  const after = assertionStates(latest);
  const newlyFailed: string[] = [];
  const recovered: string[] = [];
  for (const [name, passed] of after) {
    if (passed === false && before.get(name) !== false) newlyFailed.push(name);
    if (passed === true && before.get(name) === false) recovered.push(name);
  }
  return { newlyFailed, recovered };
}

function classifyStep(baseline: BlackboxRunStep | undefined, latest: BlackboxRunStep | undefined, assertions: AssertionChanges): StepChange {
  if (!baseline) return latest && normalizeState(latest.state) !== "PASSED" ? "REGRESSED" : "ADDED";
  if (!latest) return "MISSING";
  const before = normalizeState(baseline.state);
  const after = normalizeState(latest.state);
  if (before === "PASSED" && after !== "PASSED") return "REGRESSED";
  if (before !== "PASSED" && after === "PASSED") return "RECOVERED";
  if (before !== after) return "CHANGED";
  if (assertions.newlyFailed.length && !assertions.recovered.length) return "REGRESSED";
  if (!assertions.newlyFailed.length && assertions.recovered.length) return "RECOVERED";
  if (assertions.newlyFailed.length || assertions.recovered.length) return "ASSERTIONS";
  return "UNCHANGED";
}

function compareSteps(baseline: BlackboxRun, latest: BlackboxRun): ComparedStep[] {
  const before = new Map((baseline.steps || []).map((step) => [stepId(step), step]));
  const after = new Map((latest.steps || []).map((step) => [stepId(step), step]));
  return [...new Set([...before.keys(), ...after.keys()])].map((id) => {
    const baselineStep = before.get(id);
    const latestStep = after.get(id);
    const assertions = compareAssertions(baselineStep, latestStep);
    return { id, baseline: baselineStep, latest: latestStep, change: classifyStep(baselineStep, latestStep, assertions), assertions };
  });
}

function durationDelta(baseline: BlackboxRun, latest: BlackboxRun) {
  if (typeof baseline.duration_ms !== "number" || typeof latest.duration_ms !== "number") return null;
  return latest.duration_ms - baseline.duration_ms;
}

function shortDate(value: string | null | undefined) {
  if (!value) return "—";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return `${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}

function AssertionDiff({ changes }: { changes: AssertionChanges }) {
  if (!changes.newlyFailed.length && !changes.recovered.length) return null;
  return <div className="comparison-assertion-diff">
    {changes.newlyFailed.length ? <span className="assertion-regressed">新增失败：{changes.newlyFailed.join("、")}</span> : null}
    {changes.recovered.length ? <span className="assertion-recovered">恢复：{changes.recovered.join("、")}</span> : null}
  </div>;
}

function evidenceIntegrity(run: BlackboxRun) {
  const integrity = run.evidence_integrity?.trim().toUpperCase();
  if (integrity === "VERIFIED") return { label: "服务端已校验", valid: true };
  if (integrity === "FAILED") return { label: "校验失败", valid: false };
  return { label: "校验状态未声明", valid: false };
}

export function RunComparisonPanel({ runs, scenarios, loading = false, refreshing = false, error, onRetry }: RunComparisonPanelProps) {
  const terminalRuns = useMemo(() => sortRuns(runs.filter((run) =>
    isTerminalState(run.state) && run.evidence_integrity?.trim().toUpperCase() === "VERIFIED")), [runs]);
  const groups = useMemo(() => {
    const result = new Map<string, BlackboxRun[]>();
    for (const run of terminalRuns) result.set(run.scenario_id, [...(result.get(run.scenario_id) || []), run]);
    return result;
  }, [terminalRuns]);
  const comparableIds = useMemo(() => [...groups.entries()].filter(([, items]) => items.length >= 2).map(([id]) => id), [groups]);
  const registeredScenarioIds = useMemo(() => new Set(scenarios.map((scenario) => scenario.id)), [scenarios]);
  const currentComparableIds = comparableIds.filter((id) => registeredScenarioIds.has(id));
  const historicalComparableIds = comparableIds.filter((id) => !registeredScenarioIds.has(id));
  const defaultScenarioId = currentComparableIds[0] || historicalComparableIds[0] || "";
  const [selectedScenarioId, setSelectedScenarioId] = useState(defaultScenarioId);
  const scenarioId = comparableIds.includes(selectedScenarioId) ? selectedScenarioId : defaultScenarioId;
  const scenarioRuns = groups.get(scenarioId) || [];
  const latest = scenarioRuns[0];
  const baselines = scenarioRuns.slice(1);
  const [selectedBaselineRunId, setSelectedBaselineRunId] = useState("");
  const baseline = baselines.find((run) => run.run_id === selectedBaselineRunId) || baselines[0];

  const compared = latest && baseline ? compareSteps(baseline, latest) : [];
  const assertionRegressed = compared.reduce((total, item) => total + item.assertions.newlyFailed.length, 0);
  const assertionRecovered = compared.reduce((total, item) => total + item.assertions.recovered.length, 0);
  const regressed = compared.filter((item) => (item.change === "REGRESSED" || item.change === "MISSING") && !item.assertions.newlyFailed.length).length + assertionRegressed;
  const recovered = compared.filter((item) => item.change === "RECOVERED" && !item.assertions.recovered.length).length + assertionRecovered;
  const changed = compared.filter((item) => item.change !== "UNCHANGED").length;
  const delta = latest && baseline ? durationDelta(baseline, latest) : null;
  const scenarioTitle = (id: string) => {
    const scenario = scenarios.find((item) => item.id === id);
    return scenario ? getScenarioPresentation(scenario).title : "历史检查（名称未登记）";
  };
  const trendRuns = scenarioRuns.slice(0, 8).reverse();
  const durations = trendRuns.flatMap((run) => typeof run.duration_ms === "number" ? [run.duration_ms] : []);
  const maxDuration = Math.max(...durations, 1);
  const noComparableData = !comparableIds.length;
  const baselineIntegrity = baseline ? evidenceIntegrity(baseline) : null;
  const latestIntegrity = latest ? evidenceIntegrity(latest) : null;

  let content;
  if ((loading || refreshing) && noComparableData) {
    content = <LoadingState message={loading ? "正在读取回归历史…" : "正在刷新回归历史…"} />;
  } else if (error && noComparableData) {
    content = <ErrorState message="回归历史读取失败。" onRetry={onRetry} />;
  } else if (noComparableData) {
    content = <EmptyState message="至少积累同一场景的两次终态运行后，才能生成基线对比。" />;
  } else if (latest && baseline) {
    content = <>
      {refreshing ? <div className="query-stale-warning" role="status">回归历史正在刷新，以下仍为上一次已校验结果。</div> : error ? <div className="query-stale-warning" role="status">回归历史刷新失败，以下仍为上一次已校验结果。{onRetry ? <button type="button" className="button-quiet" onClick={onRetry}>重新读取</button> : null}</div> : null}
      <div className="comparison-selectors">
        <label>场景<select value={scenarioId} onChange={(event) => { setSelectedScenarioId(event.target.value); setSelectedBaselineRunId(""); }}>{currentComparableIds.length ? <optgroup label="当前登记场景">{currentComparableIds.map((id) => <option key={id} value={id}>{scenarioTitle(id)}</option>)}</optgroup> : null}{historicalComparableIds.length ? <optgroup label="历史契约（只读基线）">{historicalComparableIds.map((id) => <option key={id} value={id}>{scenarioTitle(id)}</option>)}</optgroup> : null}</select></label>
        <label>对比基线<select value={baseline.run_id} onChange={(event) => setSelectedBaselineRunId(event.target.value)}>{baselines.map((run, index) => <option key={run.run_id} value={run.run_id}>{index === 0 ? "上一次" : formatDateTime(run.started_at_utc)} · {getStateLabel(run.state)}</option>)}</select></label>
        <div className="comparison-latest"><span>当前结果</span><strong>{formatDateTime(latest.started_at_utc)}</strong></div>
      </div>
      <div className="comparison-summary">
        <article><span>结论变化</span><div><StateBadge state={baseline.state} /><GitCompareArrows size={14} /><StateBadge state={latest.state} /></div><small>{normalizeState(baseline.state) === normalizeState(latest.state) ? "结论未变化" : "结论发生变化"}</small></article>
        <article className={regressed ? "comparison-attention" : undefined}><span>检查项与断言变化</span><strong>{changed}</strong><small>{regressed} 项新增异常 · {recovered} 项恢复</small></article>
        <article><span>耗时变化</span><strong>{delta === null ? "—" : `${delta > 0 ? "+" : ""}${formatDuration(delta)}`}</strong><small>{delta === null ? "缺少可比较耗时" : delta > 0 ? "本轮更慢" : delta < 0 ? "本轮更快" : "耗时相同"}</small></article>
        <article className={baselineIntegrity?.valid && latestIntegrity?.valid ? undefined : "comparison-attention"}><span>证据完整性</span><div className="comparison-evidence-flow"><span><small>基线</small><strong>{baselineIntegrity?.label}</strong></span><ArrowRight size={13} aria-label="到" /><span><small>本轮</small><strong>{latestIntegrity?.label}</strong></span></div><small>基线 → 本轮</small></article>
      </div>
      <div className="comparison-trend" role="region" aria-label={`${scenarioTitle(scenarioId)} 最近 ${trendRuns.length} 次终态运行趋势`}><div className="comparison-trend-head"><h3>最近运行趋势</h3><span>柱高表示耗时，颜色表示结论；无耗时记录时不绘制柱</span></div><div className="comparison-bars">{trendRuns.map((run) => {
        const duration = typeof run.duration_ms === "number" ? run.duration_ms : null;
        const height = duration === null ? null : Math.max(12, Math.round((duration / maxDuration) * 100));
        const state = normalizeState(run.state).toLowerCase();
        const date = shortDate(run.started_at_utc);
        const durationLabel = duration === null ? "耗时未记录" : formatDuration(duration);
        return <div className={`comparison-bar-item ${duration === null ? "duration-missing" : ""}`} key={run.run_id} data-testid="trend-run" aria-label={`${date}，${getStateLabel(run.state)}，${durationLabel}`}>
          <span className="comparison-bar-slot">{height === null ? <span className="comparison-missing-marker">—</span> : <span className={`comparison-bar state-${state}`} style={{ height: `${height}%` }} />}</span>
          <small className="comparison-trend-date">{date}</small><small className="comparison-trend-duration">{duration === null ? "—" : formatDuration(duration)}</small><small className="comparison-trend-state">{getStateLabel(run.state)}</small>
        </div>;
      })}</div></div>
      <div className="comparison-step-table"><div className="comparison-table-heading"><div><h3>检查项差异</h3><span>{scenarioTitle(scenarioId)}</span></div><div className="comparison-legend"><span><ArrowUpRight size={13} />新增异常 {regressed}</span><span><ArrowDownRight size={13} />恢复 {recovered}</span><span><Minus size={13} />未变化 {compared.length - changed}</span></div></div><div className="table-wrap"><table><caption className="sr-only">两次运行的检查项状态差异</caption><thead><tr><th>检查项</th><th>基线</th><th>本轮</th><th>变化</th><th>本轮说明与断言差异</th></tr></thead><tbody>{compared.map((item) => {
        const visibleStep = item.latest || item.baseline;
        const title = visibleStep ? getStepPresentation(visibleStep).title : getStepTitle(item.id);
        const summary = item.latest ? getStepPresentation(item.latest).summary : "本轮未返回此检查项。";
        return <tr key={item.id} className={`comparison-row-${item.change.toLowerCase()}`}><td>{title}</td><td>{item.baseline ? <StateBadge state={item.baseline.state} /> : "—"}</td><td>{item.latest ? <StateBadge state={item.latest.state} /> : "—"}</td><td><span className={`comparison-change comparison-change-${item.change.toLowerCase()}`}>{changeLabels[item.change]}</span></td><td><span>{summary}</span><AssertionDiff changes={item.assertions} /></td></tr>;
      })}</tbody></table></div></div>
    </>;
  }

  return <section id="comparison" className="run-comparison-section">
    <div className="section-heading section-heading-spaced comparison-heading"><div><span className="eyebrow">REGRESSION ANALYSIS</span><h2>回归趋势与基线对比</h2></div><span className="timestamp">{comparableIds.length} 个场景可比较</span></div>
    {content}
  </section>;
}
