import type { BlackboxRunStep } from "../../api/types";
import { ChevronRight } from "lucide-react";
import { formatDuration, normalizeState } from "../../constants/states";
import { StateBadge } from "../../components/StateBadge";
import { AssertionList } from "./AssertionList";
import { getStepPresentation } from "./stepPresentation";

export function StepResult({ step }: { step: BlackboxRunStep }) {
  const state = normalizeState(step.state);
  const caseId = step.case_id || step.step_id;
  const presentation = getStepPresentation(step);
  return <details className={`step-item state-${state.toLowerCase()}`}>
    <summary><span className="step-summary-main"><ChevronRight className="step-chevron" size={14} aria-hidden="true" /><span><strong>{presentation.title}</strong><small>{presentation.summary}</small></span></span><StateBadge state={state} /></summary>
    <div className="step-body">
      <dl className="step-technical-meta">
        {step.message ? <div><dt>检查说明</dt><dd>{step.message}</dd></div> : null}
        {caseId ? <div><dt>检查项编号</dt><dd className="monospace">{caseId}</dd></div> : null}
        <div><dt>观察代码</dt><dd className="monospace">{step.observed_code || "未提供"}</dd></div>
        <div><dt>耗时</dt><dd>{formatDuration(step.duration_ms)}</dd></div>
      </dl>
      <AssertionList assertions={step.assertions} />
    </div>
  </details>;
}
