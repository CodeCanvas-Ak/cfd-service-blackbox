import type { BlackboxRun } from "../../api/types";
import { StateBadge } from "../../components/StateBadge";
export function RunHistory({ runs, onSelect }: { runs: BlackboxRun[]; onSelect?: (run: BlackboxRun) => void }) { return <div className="table-wrap"><table><tbody>{runs.map((run) => <tr key={run.run_id} onClick={() => onSelect?.(run)}><td><StateBadge state={run.state} /></td><td className="monospace">{run.run_id}</td></tr>)}</tbody></table></div>; }
