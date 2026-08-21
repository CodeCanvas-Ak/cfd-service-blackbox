import type { BlackboxStatus } from "../../api/types";
import { blockedReasonLabels } from "../../constants/states";

export function ServiceStatus({ status }: { status?: BlackboxStatus }) {
  const ready = status?.state === "READY" && status.service === "online";
  const reason = status?.target_access_blocked_reason;
  return <section className={`gate-banner ${ready ? "ready" : "blocked"}`}><div className="gate-icon">●</div><div><p className="gate-title">{ready ? "本机服务已就绪" : "检查环境受到安全门阻断"}</p><p className="gate-message">{reason ? blockedReasonLabels[reason] || "当前目标访问未获授权。" : "状态、场景和历史均通过同源 API 读取。"}</p></div></section>;
}
