import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { formatDateTime, getBlockedReasonLabel, getStateLabel, isTerminalState } from "../../constants/states";
import "./ScenarioCard.css";

interface ScenarioCardProps {
  scenario: BlackboxScenario;
  activeRunId?: string | null;
  latest?: BlackboxRun;
  onRun: (id: string) => void;
  pendingScenarioId?: string | null;
  activeScenarioId?: string | null;
  onViewActive?: () => void;
  onViewLatest?: (runId: string) => void;
}

export function ScenarioCard({ scenario, activeRunId, latest, onRun, pendingScenarioId, activeScenarioId, onViewActive, onViewLatest }: ScenarioCardProps) {
  const enabled = scenario.enabled === true;
  const pending = pendingScenarioId === scenario.id;
  const creatingRun = Boolean(pendingScenarioId);
  const active = Boolean(activeRunId && activeScenarioId === scenario.id);
  const disabled = !enabled || Boolean(activeRunId) || creatingRun;
  const label = pending ? "正在创建运行…" : creatingRun ? "等待运行创建" : activeRunId ? "等待当前运行完成" : enabled ? "运行此场景" : "当前不可运行";

  return <article className="scenario-card">
    <div className="scenario-top"><div><h3>{scenario.title || scenario.id}</h3><p className="scenario-id monospace">{scenario.id}</p></div><span className="risk-tag">{scenario.risk || "固定场景"}</span></div>
    <p className="scenario-description">{scenario.description || scenario.short || "暂无场景说明。"}</p>
    {scenario.detail ? <p className="scenario-detail">{scenario.detail}</p> : null}
    {scenario.contract_id ? <p className="scenario-detail">契约：<span className="monospace">{scenario.contract_id}</span></p> : null}
    <div className="case-list">{(scenario.requirement_ids || []).map((id) => <span className="case-id" key={`requirement-${id}`}>{id}</span>)}{(scenario.case_ids || []).map((id) => <span className="case-id" key={id}>{id}</span>)}</div>
    <p className="scenario-latest-meta">{latest ? `最近运行：${getStateLabel(latest.state)} · ${formatDateTime(latest.started_at_utc)}` : "尚未有运行记录"}</p>
    <div className="scenario-action-row">
      {active ? <button type="button" className="button-quiet" onClick={onViewActive}>查看当前检查</button> : null}
      {latest && isTerminalState(latest.state) && onViewLatest ? <button type="button" className="button-quiet" onClick={() => onViewLatest(latest.run_id)}>查看最近结果</button> : null}
      <button type="button" className="scenario-run-button" disabled={disabled} aria-busy={pending} aria-describedby={!enabled ? `${scenario.id}-reason` : undefined} onClick={() => onRun(scenario.id)}>{label}</button>
    </div>
    {!enabled && <p id={`${scenario.id}-reason`} className="scenario-reason">{getBlockedReasonLabel(scenario.blocked_reason)}</p>}
  </article>;
}
