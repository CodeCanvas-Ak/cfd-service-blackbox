import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { formatDateTime, getBlockedReasonLabel, getStateLabel, isTerminalState, normalizeState } from "../../constants/states";
import { getScenarioPresentation } from "./scenarioPresentation";
import { isScenarioEnabledForSession, needsAuthenticatedBrowserRevalidation } from "../authentication/authenticationGate";
import "./ScenarioCard.css";

interface ScenarioCardProps {
  scenario: BlackboxScenario;
  activeRunId?: string | null;
  latest?: BlackboxRun;
  recentRuns?: BlackboxRun[];
  onRun: (id: string) => void;
  pendingScenarioId?: string | null;
  activeScenarioId?: string | null;
  onViewActive?: () => void;
  onViewLatest?: (runId: string) => void;
  authenticatedBrowserSessionReady?: boolean;
}

export function ScenarioCard({ scenario, activeRunId, latest, recentRuns = [], onRun, pendingScenarioId, activeScenarioId, onViewActive, onViewLatest, authenticatedBrowserSessionReady = false }: ScenarioCardProps) {
  const presentation = getScenarioPresentation(scenario);
  const enabled = isScenarioEnabledForSession(scenario, authenticatedBrowserSessionReady);
  const revalidating = needsAuthenticatedBrowserRevalidation(scenario, authenticatedBrowserSessionReady);
  const pending = pendingScenarioId === scenario.id;
  const creatingRun = Boolean(pendingScenarioId);
  const active = Boolean(activeRunId && activeScenarioId === scenario.id);
  const disabled = !enabled || Boolean(activeRunId) || creatingRun;
  const label = pending ? "正在创建运行…" : creatingRun ? "等待运行创建" : activeRunId ? "等待当前运行完成" : revalidating ? "重新验证后运行" : enabled ? "运行此场景" : "当前不可运行";
  const recentPassed = recentRuns.filter((run) => normalizeState(run.state) === "PASSED").length;

  return <article className="scenario-card">
    <div className="scenario-top"><h3>{presentation.title}</h3>{presentation.badge ? <span className="scenario-badge">{presentation.badge}</span> : null}</div>
    <p className="scenario-description">{presentation.description}</p>
    <p className="scenario-latest-meta">{latest ? `最近运行：${getStateLabel(latest.state)} · ${formatDateTime(latest.started_at_utc)}` : "尚未有运行记录"}</p>
    {recentRuns.length ? <div className="scenario-history" aria-label={`${presentation.title}最近${recentRuns.length}次记录`}><div className="scenario-history-header"><span>最近 {recentRuns.length} 次记录</span><strong>{recentPassed}/{recentRuns.length} 通过</strong></div><div className="scenario-history-dots" role="list">{recentRuns.map((run, index) => { const state = normalizeState(run.state); return <span key={run.run_id} role="listitem" className={`scenario-history-dot state-${state.toLowerCase()}`} aria-label={`第${index + 1}次：${getStateLabel(state)} · ${formatDateTime(run.started_at_utc)}`} title={`${getStateLabel(state)} · ${formatDateTime(run.started_at_utc)}`} />; })}</div>{recentPassed < recentRuns.length ? <span className="scenario-history-attention">有 {recentRuns.length - recentPassed} 次需要关注</span> : <span className="scenario-history-ok">最近记录全部通过</span>}</div> : null}
    {latest && normalizeState(latest.state) !== "PASSED" && latest.message?.trim() ? <p className="scenario-latest-reason">原因：{latest.message.trim()}</p> : null}
    <div className="scenario-action-row">
      {active ? <button type="button" className="button-quiet" onClick={onViewActive}>查看当前检查</button> : null}
      {latest && isTerminalState(latest.state) && onViewLatest ? <button type="button" className="button-quiet" onClick={() => onViewLatest(latest.run_id)}>查看最近结果</button> : null}
      <button type="button" className="scenario-run-button" disabled={disabled} aria-busy={pending} aria-describedby={!enabled ? `${scenario.id}-reason` : undefined} onClick={() => onRun(scenario.id)}>{label}</button>
    </div>
    {!enabled && <p id={`${scenario.id}-reason`} className="scenario-reason">{getBlockedReasonLabel(scenario.blocked_reason)}</p>}
    <details className="scenario-technical-details"><summary>技术信息</summary><dl><div><dt>场景编号</dt><dd className="monospace">{scenario.id}</dd></div>{scenario.execution_surface ? <div><dt>执行轨道</dt><dd>{scenario.execution_surface === "AUTHENTICATED_BROWSER" ? "持久浏览器认证轨道" : "无状态 HTTP Runner"}</dd></div> : null}{scenario.risk ? <div><dt>安全策略</dt><dd className="monospace">{scenario.risk}</dd></div> : null}{scenario.contract_id ? <div><dt>契约编号</dt><dd className="monospace">{scenario.contract_id}</dd></div> : null}{scenario.requirement_ids?.length ? <div><dt>验收要求</dt><dd>{scenario.requirement_ids.join(" / ")}</dd></div> : null}{scenario.case_ids?.length ? <div><dt>检查项</dt><dd>{scenario.case_ids.join(" / ")}</dd></div> : null}</dl></details>
  </article>;
}
