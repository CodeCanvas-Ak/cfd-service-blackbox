import type { BlackboxRun, BlackboxRunStep, BlackboxScenario } from "../../api/types";
import { StateBadge } from "../../components/StateBadge";
import { formatDateTime, getBlockedReasonLabel, getStateLabel, isTerminalState, normalizeState } from "../../constants/states";
import "./AcceptanceSuitePanel.css";

interface AcceptanceSuitePanelProps {
  scenario: BlackboxScenario;
  latest?: BlackboxRun;
  activeRun?: BlackboxRun | null;
  activeRunId?: string | null;
  pendingScenarioId?: string | null;
  onRun: (scenarioId: string) => void;
  onViewRun?: (runId: string) => void;
}

const tracks = [
  { prefix: "F2-", title: "Foundation v2", total: 12 },
  { prefix: "E2-", title: "Executor/Registry v2", total: 2 },
  { prefix: "C2-", title: "固定只读 Command v2", total: 3 },
] as const;

export function AcceptanceSuitePanel({ scenario, latest, activeRun, activeRunId, pendingScenarioId, onRun, onViewRun }: AcceptanceSuitePanelProps) {
  const enabled = scenario.enabled === true;
  const pending = pendingScenarioId === scenario.id;
  const current = activeRun?.scenario_id === scenario.id ? activeRun : null;
  const result = current ?? latest;
  const currentIsActive = Boolean(current && !isTerminalState(current.state));
  const busy = Boolean(activeRunId || pendingScenarioId);
  const total = scenario.case_ids?.length || 17;
  const buttonLabel = pending
    ? "正在创建主线批次…"
    : currentIsActive
      ? "主线批次检查中"
      : busy
        ? "等待当前运行完成"
        : enabled
          ? `顺序运行 ${total} 项主线检查`
          : "主线批次当前不可运行";

  return <article className="acceptance-suite-panel" aria-label="主线验收批次">
    <div className="suite-header">
      <div><span className="eyebrow">MAINLINE SUITE</span><h3>{scenario.title || "正式服务器主线验收批次"}</h3><p>{scenario.description}</p></div>
      {result ? <StateBadge state={result.state} /> : <span className="suite-scope-count">{total} 项</span>}
    </div>
    <div className="suite-track-list">
      {tracks.map((track) => <SuiteTrack key={track.prefix} {...track} steps={result?.steps || []} runState={result?.state} />)}
    </div>
    <div className="suite-footer">
      <div className="suite-policy">
        <strong>{result ? `${getStateLabel(result.state)} · ${formatDateTime(result.started_at_utc)}` : "尚未运行主线批次"}</strong>
        <span>固定顺序 · 严格串行 · 零重试；SSE 安全负例保持独立授权和独立运行。</span>
        {!enabled ? <span className="suite-blocked-reason">{getBlockedReasonLabel(scenario.blocked_reason)}</span> : null}
      </div>
      <div className="suite-actions">
        {current && onViewRun ? <button type="button" className="button-quiet" onClick={() => onViewRun(current.run_id)}>{currentIsActive ? "查看当前批次" : "查看本批次结果"}</button> : null}
        {latest && isTerminalState(latest.state) && latest.run_id !== current?.run_id && onViewRun ? <button type="button" className="button-quiet" onClick={() => onViewRun(latest.run_id)}>{current ? "查看上次批次结果" : "查看本批次结果"}</button> : null}
        <button type="button" className="scenario-run-button suite-run-button" disabled={!enabled || busy} aria-busy={pending} onClick={() => onRun(scenario.id)}>{buttonLabel}</button>
      </div>
    </div>
  </article>;
}

function SuiteTrack({ prefix, title, total, steps, runState }: { prefix: string; title: string; total: number; steps: BlackboxRunStep[]; runState?: string }) {
  const trackSteps = steps.filter((step) => step.case_id?.startsWith(prefix));
  const passed = trackSteps.filter((step) => normalizeState(step.state) === "PASSED").length;
  const state = getTrackState(trackSteps, total, runState);
  return <div className="suite-track-item"><div><strong>{title}</strong><span>{prefix.slice(0, 2)} · {total} 项</span></div><span className="suite-track-state">{state ? getStateLabel(state) : "等待检查"}</span><strong className="suite-track-count">{passed}/{total}</strong></div>;
}

function getTrackState(steps: BlackboxRunStep[], total: number, runState?: string): string | null {
  const normalizedRunState = runState ? normalizeState(runState) : null;
  if (!steps.length) {
    if (!normalizedRunState) return null;
    return isTerminalState(normalizedRunState) ? normalizedRunState : "PENDING";
  }
  const states = steps.map((step) => normalizeState(step.state));
  for (const state of ["ERROR", "INTERRUPTED", "INCONCLUSIVE", "FAILED", "BLOCKED", "CANCELLED", "RUNNING", "PENDING", "UNKNOWN"])
    if (states.includes(state)) return state;
  if (steps.length < total)
    return normalizedRunState && isTerminalState(normalizedRunState) ? normalizedRunState : "RUNNING";
  return "PASSED";
}
