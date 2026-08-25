import type { BlackboxRun } from "../../api/types";

interface EvidenceItemProps {
  label: string;
  present: boolean;
  detail: string;
}

function EvidenceItem({ label, present, detail }: EvidenceItemProps) {
  return <div className={present ? "evidence-ok" : "evidence-pending"}>
    <span>{label}</span>
    <strong>{present ? "已记录" : "未确认"}</strong>
    <small>{detail}</small>
  </div>;
}

export function EvidenceSummary({ run }: { run: BlackboxRun }) {
  const resultPresent = Boolean(run.evidence?.result_path);
  const eventsPresent = Boolean(run.evidence?.events_path);
  const commitPresent = Boolean(run.evidence?.final_commit_path && run.final_commit_id);
  const complete = resultPresent && eventsPresent && commitPresent;

  return <div className="run-detail-evidence" role="group" aria-label="证据完整性摘要">
    <EvidenceItem label="result.json" present={resultPresent} detail="脱敏运行结果" />
    <EvidenceItem label="events.jsonl" present={eventsPresent} detail="运行事件记录" />
    <EvidenceItem label="final.commit" present={commitPresent} detail={run.final_commit_id ? `提交编号 ${run.final_commit_id}` : "尚未形成最终提交"} />
    <div className={complete ? "evidence-ok" : "evidence-pending"}>
      <span>完整性</span>
      <strong>{complete ? "索引齐全" : "待确认"}</strong>
      <small>权威结论仍以服务端最终提交校验为准</small>
    </div>
  </div>;
}
