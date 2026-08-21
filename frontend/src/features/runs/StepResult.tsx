import type { BlackboxRunStep } from "../../api/types";
import { formatDuration, normalizeState } from "../../constants/states";
import { StateBadge } from "../../components/StateBadge";
import { AssertionList } from "./AssertionList";
export function StepResult({ step }: { step: BlackboxRunStep }) { const state = normalizeState(step.state); return <details className={`step-item state-${state.toLowerCase()}`} open={state !== "PASSED" && state !== "BLOCKED"}><summary><span><strong>{step.step_id || step.case_id || "未命名步骤"}</strong><small>{step.message || "暂无步骤说明"}</small></span><StateBadge state={state} /></summary><div className="step-body"><p>{step.observed_code || "未提供观察代码"} · {formatDuration(step.duration_ms)}</p><AssertionList assertions={step.assertions} /></div></details>; }
