import type { BlackboxRun } from "../../api/types";
import { StateBadge } from "../../components/StateBadge";
export function LatestRunPanel({ run }: { run?: BlackboxRun }) { return <article className="result-panel"><div className="section-heading"><h2>最近一次运行</h2>{run && <StateBadge state={run.state} />}</div><p>{run?.run_id || "暂无运行结果。"}</p></article>; }
