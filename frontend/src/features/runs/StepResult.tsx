import type { BlackboxRunStep } from "../../api/types";
import { ChevronRight } from "lucide-react";
import { formatDuration, normalizeState } from "../../constants/states";
import { getStepTitle } from "../../constants/testContract";
import { StateBadge } from "../../components/StateBadge";
import { AssertionList } from "./AssertionList";
export function StepResult({ step }: { step: BlackboxRunStep }) { const state = normalizeState(step.state); const caseId = step.case_id || step.step_id; return <details className={`step-item state-${state.toLowerCase()}`} open={state !== "PASSED" && state !== "BLOCKED"}><summary><span className="step-summary-main"><ChevronRight className="step-chevron" size={14} aria-hidden="true" /><span><strong>{caseId ? `${caseId} · ${getStepTitle(caseId)}` : "未命名步骤"}</strong><small>{step.message || "暂无步骤说明"}</small></span></span><StateBadge state={state} /></summary><div className="step-body"><p>{step.observed_code || "未提供观察代码"} · {formatDuration(step.duration_ms)}</p><AssertionList assertions={step.assertions} /></div></details>; }
