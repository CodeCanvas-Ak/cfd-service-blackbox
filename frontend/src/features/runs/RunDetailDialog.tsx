import type { BlackboxRun } from "../../api/types";
import { getStateLabel, normalizeState } from "../../constants/states";
import { StateBadge } from "../../components/StateBadge";
import { StepResult } from "./StepResult";
export function RunDetailDialog({ run, onClose }: { run: BlackboxRun | null; onClose: () => void }) { if (!run) return null; return <dialog open className="run-detail-dialog"><h2>{getStateLabel(normalizeState(run.state))} · 运行详情</h2><p className="monospace">run_id {run.run_id}</p>{run.steps?.map((step, index) => <StepResult key={`${step.step_id}-${index}`} step={step} />)}<button type="button" className="button-quiet" onClick={onClose}>关闭</button><StateBadge state={run.state} /></dialog>; }
