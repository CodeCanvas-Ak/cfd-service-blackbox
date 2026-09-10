import type { BlackboxRun, BlackboxRunStep, BlackboxScenario } from "../../api/types";
import { StateBadge } from "../../components/StateBadge";
import { formatDateTime, getBlockedReasonLabel, getStateLabel, isTerminalState, normalizeState } from "../../constants/states";
import { getScenarioPresentation } from "./scenarioPresentation";
import { isScenarioEnabledForSession } from "../authentication/authenticationGate";
import "./AcceptanceSuitePanel.css";

interface AcceptanceSuitePanelProps {
  scenario: BlackboxScenario;
  scenarios: BlackboxScenario[];
  latest?: BlackboxRun;
  latestByScenario?: ReadonlyMap<string, BlackboxRun>;
  activeRun?: BlackboxRun | null;
  activeRunId?: string | null;
  pendingScenarioId?: string | null;
  runAllActive?: boolean;
  authenticatedBrowserSessionReady?: boolean;
  onRun: (scenarioId: string) => void;
  onRunAll?: () => void;
  onViewRun?: (runId: string) => void;
}

export function AcceptanceSuitePanel({ scenario, scenarios, latest, latestByScenario, activeRun, activeRunId, pendingScenarioId, runAllActive = false, authenticatedBrowserSessionReady = false, onRun, onRunAll, onViewRun }: AcceptanceSuitePanelProps) {
  const presentation = getScenarioPresentation(scenario);
  const enabled = isScenarioEnabledForSession(scenario, authenticatedBrowserSessionReady);
  const pending = pendingScenarioId === scenario.id;
  const current = activeRun?.scenario_id === scenario.id ? activeRun : null;
  const result = current ?? latest;
  const currentIsActive = Boolean(current && !isTerminalState(current.state));
  const busy = Boolean(activeRunId || pendingScenarioId || runAllActive);
  const total = scenario.case_ids?.length || 0;
  const includedScenarios = (scenario.included_scenario_ids || []).map((id) => scenarios.find((item) => item.id === id) || { id, title: "未命名检查", case_ids: [] });
  const suiteCaseIds = new Set(scenario.case_ids || []);
  const assignedCaseIds = new Set<string>();
  let tracks = includedScenarios.map((includedScenario) => {
    const caseIds = (includedScenario.case_ids || []).filter((caseId) => suiteCaseIds.has(caseId) && !assignedCaseIds.has(caseId));
    caseIds.forEach((caseId) => assignedCaseIds.add(caseId));
    return { scenario: includedScenario, caseIds };
  });
  const compatibilityCaseIds = (scenario.case_ids || []).filter((caseId) => !assignedCaseIds.has(caseId));
  if (compatibilityCaseIds.length > 0 && tracks.length > 0) {
    tracks = tracks.map((track, index) => index === 0
      ? { ...track, caseIds: [...track.caseIds, ...compatibilityCaseIds] }
      : track);
  }
  const includedIds = new Set(scenario.included_scenario_ids || []);
  const additionalScenarios = scenarios.filter((item) => isScenarioEnabledForSession(item, authenticatedBrowserSessionReady) && !item.is_suite && !includedIds.has(item.id));
  const additionalCaseCount = additionalScenarios.reduce((count, item) => count + (item.case_ids?.length || 0), 0);
  const allCaseCount = total + additionalCaseCount;
  const buttonLabel = pending
    ? "正在创建完整检查…"
      : runAllActive || currentIsActive
        ? "完整检查进行中"
      : busy
        ? "等待当前运行完成"
        : enabled
          ? allCaseCount > 0 ? `运行全部 ${allCaseCount} 项检查` : "运行完整检查"
          : "完整检查当前不可运行";

  return <article className="acceptance-suite-panel" aria-label="完整自动检查">
    <div className="suite-header">
      <div><span className="eyebrow">AUTOMATED CHECKS</span><h3>{presentation.title}</h3><p>{onRunAll ? "按登记顺序串行执行主线及新增自动场景；每个场景独立记录，首个非通过即停止。" : presentation.description}</p></div>
      {result ? <StateBadge state={result.state} /> : <span className="suite-scope-count">{total > 0 ? `${total} 项` : "范围由服务端登记"}</span>}
    </div>
    <div className="suite-track-list">
      {tracks.map((track) => <SuiteTrack key={track.scenario.id} scenario={track.scenario} caseIds={track.caseIds} steps={result?.steps || []} runState={result?.state} runId={result?.run_id} onViewRun={onViewRun} />)}
      {additionalScenarios.map((additionalScenario) => {
        const additionalRun = activeRun?.scenario_id === additionalScenario.id ? activeRun : latestByScenario?.get(additionalScenario.id);
        return <SuiteTrack key={additionalScenario.id} scenario={additionalScenario} caseIds={additionalScenario.case_ids || []} steps={additionalRun?.steps || []} runState={additionalRun?.state} runId={additionalRun?.run_id} onViewRun={onViewRun} />;
      })}
    </div>
    <div className="suite-footer">
      <div className="suite-policy">
        <strong>{result ? `${getStateLabel(result.state)} · ${formatDateTime(result.started_at_utc)}` : "尚未运行完整检查"}</strong>
        {!enabled ? <span className="suite-blocked-reason">{getBlockedReasonLabel(scenario.blocked_reason)}</span> : null}
      </div>
      <div className="suite-actions">
        {current && onViewRun ? <button type="button" className="button-quiet" onClick={() => onViewRun(current.run_id)}>{currentIsActive ? "查看当前检查" : "查看本次结果"}</button> : null}
        {latest && isTerminalState(latest.state) && latest.run_id !== current?.run_id && onViewRun ? <button type="button" className="button-quiet" onClick={() => onViewRun(latest.run_id)}>{current ? "查看上次结果" : "查看本次结果"}</button> : null}
        <button type="button" className="scenario-run-button suite-run-button" disabled={!enabled || busy} aria-busy={pending || runAllActive} onClick={() => onRunAll ? onRunAll() : onRun(scenario.id)}>{buttonLabel}</button>
      </div>
    </div>
    <details className="suite-technical-details"><summary>技术信息</summary><dl><div><dt>场景编号</dt><dd className="monospace">{scenario.id}</dd></div>{scenario.contract_id ? <div><dt>契约编号</dt><dd className="monospace">{scenario.contract_id}</dd></div> : null}{scenario.requirement_ids?.length ? <div><dt>验收要求</dt><dd>{scenario.requirement_ids.join(" / ")}</dd></div> : null}</dl></details>
  </article>;
}

function SuiteTrack({ scenario, caseIds, steps, runState, runId, onViewRun }: { scenario: BlackboxScenario; caseIds: string[]; steps: BlackboxRunStep[]; runState?: string; runId?: string; onViewRun?: (runId: string) => void }) {
  const presentation = getScenarioPresentation(scenario);
  const caseIdSet = new Set(caseIds);
  const total = caseIdSet.size;
  const trackSteps = steps.filter((step) => step.case_id && caseIdSet.has(step.case_id));
  const passed = trackSteps.filter((step) => normalizeState(step.state) === "PASSED").length;
  const state = getTrackState(trackSteps, total, runState);
  const canView = Boolean(runId && onViewRun);
  const content = <><div><strong>{presentation.title}</strong><span>{total} 项检查</span></div><span className="suite-track-state">{state ? getStateLabel(state) : "等待检查"}</span><strong className="suite-track-count">{passed}/{total}</strong></>;
  if (!canView) return <div className="suite-track-item">{content}</div>;
  return <button type="button" className="suite-track-item suite-track-item-button" aria-label={`查看${presentation.title}详情`} onClick={() => onViewRun?.(runId as string)}>{content}</button>;
}

function getTrackState(steps: BlackboxRunStep[], total: number, runState?: string): string | null {
  const normalizedRunState = runState ? normalizeState(runState) : null;
  if (!steps.length || total === 0) {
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
