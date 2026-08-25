import { AlertTriangle, CalendarClock, CheckCircle2, CirclePause, CircleSlash2, Clock3, History, KeyRound } from "lucide-react";
import type { BlackboxSchedule, BlackboxScheduleTrigger } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import "./ScheduleStatus.css";

interface ScheduleStatusProps {
  schedules?: BlackboxSchedule[];
  loading: boolean;
  error?: unknown;
  onRetry: () => void;
}

type ScheduleSurfaceState = "disabled" | "authorization" | "blocked" | "ready" | "running" | "skipped" | "suspended";

const weekdayLabels: Record<number, string> = {
  1: "周一",
  2: "周二",
  3: "周三",
  4: "周四",
  5: "周五",
  6: "周六",
  7: "周日",
};

const triggerStatusLabels: Record<string, string> = {
  STARTED: "已启动运行",
  SKIPPED_ACTIVE_RUN: "已有活动运行，本次跳过",
  SKIPPED_AUTH_WINDOW: "授权窗口不满足，本次跳过",
  SKIPPED_DISABLED: "计划未启用，本次跳过",
  SKIPPED_GATE: "目标或场景门禁不满足，本次跳过",
  SKIPPED_OUTSIDE_WINDOW: "计划时点超出工作窗口，本次跳过",
  SKIPPED_START_FAILED: "运行未能创建，本次已停止",
  MISSED_DOWNTIME: "服务停机期间错过，未补跑",
  SUSPENDED_REVIEW: "已暂停待复核",
};

function getSurfaceState(schedule: BlackboxSchedule): ScheduleSurfaceState {
  const state = schedule.state.toUpperCase();
  if (schedule.suspended_reason || state.startsWith("SUSPENDED")) return "suspended";
  if (!schedule.enabled || state.includes("DISABLED")) return "disabled";
  if (!schedule.authorization_configured || state.includes("AUTH")) return "authorization";
  if (state.startsWith("SKIPPED") || state.startsWith("MISSED")) return "skipped";
  if (state === "RUNNING") return "running";
  if (state.includes("BLOCKED") || state.includes("INVALID") || state === "PLAN_NOT_REGISTERED") return "blocked";
  return "ready";
}

function getStateCopy(state: ScheduleSurfaceState) {
  switch (state) {
    case "disabled":
      return { label: "计划未启用", detail: "定时执行默认关闭，当前不会自动创建运行。", icon: <CircleSlash2 size={17} /> };
    case "authorization":
      return { label: "等待调度授权", detail: "计划开关已开启，但长期授权或有效期尚未满足，当前不会自动运行。", icon: <KeyRound size={17} /> };
    case "skipped":
      return { label: "本次已跳过", detail: "本次计划时点未创建运行；跳过记录与黑盒运行结论相互独立。", icon: <CirclePause size={17} /> };
    case "running":
      return { label: "已触发运行", detail: "计划已创建关联运行，最终结论仍以该 run_id 的完整证据为准。", icon: <Clock3 size={17} /> };
    case "blocked":
      return { label: "计划门禁阻断", detail: "固定计划或目标门禁尚未满足，当前不会自动创建运行。", icon: <AlertTriangle size={17} /> };
    case "suspended":
      return { label: "已暂停待复核", detail: "计划因运行结论或证据状态需要复核，恢复前不会继续触发。", icon: <AlertTriangle size={17} /> };
    default:
      return { label: "等待下一次触发", detail: "门禁满足后，仅在固定工作时段触发已登记场景。", icon: <CheckCircle2 size={17} /> };
  }
}

function formatWeekdays(weekdays: number[]) {
  const normalized = [...new Set(weekdays)].sort((left, right) => left - right);
  if (normalized.join(",") === "1,2,3,4,5") return "周一至周五";
  return normalized.map((day) => weekdayLabels[day] ?? `星期 ${day}`).join("、") || "未配置";
}

function formatBeijingDateTime(value?: string | null) {
  if (!value) return "—";
  const timestamp = Date.parse(value);
  if (Number.isNaN(timestamp)) return value;
  return new Intl.DateTimeFormat("zh-CN", {
    timeZone: "Asia/Shanghai",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    hour12: false,
  }).format(timestamp);
}

function getTriggerStatus(trigger: BlackboxScheduleTrigger) {
  const status = trigger.status?.toUpperCase() || "UNKNOWN";
  return triggerStatusLabels[status] || trigger.status || "状态未记录";
}

function ScheduleCard({ schedule }: { schedule: BlackboxSchedule }) {
  const surfaceState = getSurfaceState(schedule);
  const copy = getStateCopy(surfaceState);
  const nextOccurrence = schedule.next_scheduled_for_local || schedule.next_scheduled_for_utc;
  const lastTrigger = schedule.last_trigger;

  return <article className={`schedule-card schedule-${surfaceState}`}>
    <div className="schedule-card-head">
      <div>
        <span className="eyebrow">{schedule.schedule_id}</span>
        <h3>{schedule.plan_id}</h3>
      </div>
      <span className={`schedule-state schedule-state-${surfaceState}`}>{copy.icon}{copy.label}</span>
    </div>
    <p className="schedule-state-detail">{copy.detail}</p>
    {schedule.suspended_reason ? <p className="schedule-reason"><strong>暂停原因</strong><span className="monospace">{schedule.suspended_reason}</span></p> : null}
    <dl className="schedule-facts">
      <div><dt><Clock3 size={14} />工作窗口</dt><dd>{schedule.window_start_local}–{schedule.window_end_local} · 北京时间</dd></div>
      <div><dt><CalendarClock size={14} />固定触发</dt><dd>{schedule.time_local} · {formatWeekdays(schedule.weekdays)}</dd></div>
      <div><dt><CheckCircle2 size={14} />下次计划</dt><dd>{nextOccurrence ? formatBeijingDateTime(nextOccurrence) : "尚未安排"}</dd></div>
      <div><dt><KeyRound size={14} />调度授权</dt><dd>{schedule.authorization_configured ? schedule.authorization_valid_until_utc ? `已配置 · 有效期至 ${formatBeijingDateTime(schedule.authorization_valid_until_utc)}` : "已配置 · 有效期未完整记录" : "未配置"}</dd></div>
    </dl>
    <div className="schedule-policy">
      <span>固定场景 {schedule.scenario_ids.join("、") || "未登记"}</span>
      <span>自动重试 {schedule.retry_count} 次</span>
      <span>{schedule.stop_on_non_passed ? "任一非通过后暂停" : "按计划继续"}</span>
    </div>
    <div className="schedule-last-trigger">
      <div className="schedule-last-trigger-title"><History size={14} /><strong>上次触发</strong></div>
      {lastTrigger ? <dl>
        <div><dt>结果</dt><dd>{getTriggerStatus(lastTrigger)}</dd></div>
        <div><dt>计划时点</dt><dd>{formatBeijingDateTime(lastTrigger.scheduled_for_local || lastTrigger.scheduled_for_utc)}</dd></div>
        <div><dt>记录时间</dt><dd>{formatBeijingDateTime(lastTrigger.recorded_at_utc)}</dd></div>
        {lastTrigger.run_id ? <div><dt>关联运行</dt><dd className="monospace">run_id {lastTrigger.run_id}</dd></div> : null}
        {lastTrigger.reason ? <div><dt>说明</dt><dd>{lastTrigger.reason}</dd></div> : null}
      </dl> : <p>尚无触发记录。</p>}
    </div>
  </article>;
}

export function ScheduleStatus({ schedules, loading, error, onRetry }: ScheduleStatusProps) {
  return <section id="schedules" className="schedule-section" aria-label="定时计划状态">
    <div className="section-heading section-heading-spaced">
      <div><span className="eyebrow">CONTROLLED SCHEDULE</span><h2>定时计划</h2></div>
      <span className="timestamp">只读 · 固定计划</span>
    </div>
    {error && schedules ? <div className="query-stale-warning" role="status">调度状态刷新失败，仍显示上次读取结果。<button type="button" className="button-quiet" onClick={onRetry}>重新读取</button></div> : null}
    {loading && !schedules ? <LoadingState message="正在读取定时计划…" /> : error && !schedules ? <ErrorState message="定时计划读取失败。" onRetry={onRetry} /> : schedules?.length ? <div className="schedule-list">{schedules.map((schedule) => <ScheduleCard key={schedule.schedule_id} schedule={schedule} />)}</div> : <EmptyState message="本机服务尚未返回固定定时计划。" />}
    <p className="schedule-boundary-note">调度状态不属于黑盒运行状态；定时运行中的局部通过，不等于系统或完整切流通过。</p>
  </section>;
}
