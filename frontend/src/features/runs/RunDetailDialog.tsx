import { useEffect, useRef } from "react";
import { X } from "lucide-react";
import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { StateBadge } from "../../components/StateBadge";
import { formatDateTime, getStateLabel, normalizeState } from "../../constants/states";
import { EventTimeline } from "./EventTimeline";
import { EvidenceSummary } from "./EvidenceSummary";
import { StepResult } from "./StepResult";
import { getScenarioPresentation } from "../scenarios/scenarioPresentation";

interface RunDetailDialogProps {
  run: BlackboxRun | null;
  unknownRunId?: string | null;
  scenarios: BlackboxScenario[];
  onClose: () => void;
}

export function RunDetailDialog({ run, unknownRunId, scenarios, onClose }: RunDetailDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const closeButtonRef = useRef<HTMLButtonElement>(null);
  const returnFocusRef = useRef<HTMLElement | null>(null);
  const closeDetail = () => {
    onClose();
    window.requestAnimationFrame(() => returnFocusRef.current?.focus());
  };

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (run && !dialog.open) {
      returnFocusRef.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      closeButtonRef.current?.focus();
    }
    if (!run && dialog.open) dialog.close();
    return () => { if (dialog.open) dialog.close(); };
  }, [run]);

  if (!run) return unknownRunId ? <dialog open className="run-detail-dialog" aria-modal="true" aria-labelledby="run-detail-unknown-title">
    <div className="run-detail-head"><div><span className="eyebrow">RUN DETAIL</span><h2 id="run-detail-unknown-title">当前运行状态未知</h2><p className="monospace">run_id {unknownRunId}</p></div><button type="button" className="icon-button" onClick={onClose} aria-label="关闭运行详情"><X size={18} /></button></div>
    <div className="run-detail-body"><div className="unknown-run-state"><strong>暂时无法读取最新状态</strong><span>本页面不会用旧历史替代当前运行结果。请稍后重新读取本机服务。</span></div></div>
    <div className="run-detail-foot"><button type="button" className="button-quiet" onClick={onClose}>关闭</button></div>
  </dialog> : null;

  const state = normalizeState(run.state);
  const scenario = scenarios.find((item) => item.id === run.scenario_id);
  const scenarioTitle = scenario ? getScenarioPresentation(scenario).title : "历史检查（名称未登记）";
  return <dialog ref={dialogRef} className="run-detail-dialog" aria-modal="true" aria-labelledby="run-detail-title" onCancel={closeDetail}>
    <div className="run-detail-head"><div><span className="eyebrow">RUN DETAIL</span><h2 id="run-detail-title">{getStateLabel(state)} · 运行详情</h2><p className="monospace">run_id {run.run_id}</p></div><button ref={closeButtonRef} type="button" className="icon-button" onClick={closeDetail} aria-label="关闭运行详情"><X size={18} /></button></div>
    <div className="run-detail-body">
      <div className="run-detail-summary"><div className={`detail-summary-item state-${state.toLowerCase()}`}><span>场景</span><strong>{scenarioTitle}</strong></div><div className={`detail-summary-item state-${state.toLowerCase()}`}><span>状态</span><strong><StateBadge state={state} /></strong></div><div className="detail-summary-item"><span>开始时间</span><strong>{formatDateTime(run.started_at_utc)}</strong></div><div className="detail-summary-item"><span>目标访问</span><strong>{run.target_accessed === true ? "已访问" : run.target_accessed === false ? "未访问" : "未确认"}</strong></div></div>
      {run.message?.trim() ? <div className={`run-detail-message state-${state.toLowerCase()}`} role="status"><strong>运行说明</strong><span>{run.message.trim()}</span></div> : null}
      <section><span className="eyebrow">ASSERTIONS</span><h3>步骤断言</h3><div className="run-detail-steps">{run.steps?.length ? run.steps.map((step, index) => <StepResult key={`${step.step_id}-${index}`} step={step} />) : <EmptyState message="暂无步骤摘要。" />}</div></section>
      <section><span className="eyebrow">TIMELINE</span><h3>运行事件</h3><EventTimeline events={run.events} /></section>
      <section><span className="eyebrow">EVIDENCE</span><h3>证据完整性</h3><EvidenceSummary run={run} /></section>
    </div>
    <div className="run-detail-foot"><a className="secondary-link" href={`/api/runs/${encodeURIComponent(run.run_id)}`} target="_blank" rel="noreferrer">打开脱敏 API 摘要 ↗</a><button type="button" className="button-quiet" onClick={closeDetail}>关闭</button></div>
  </dialog>;
}
