import { useState } from "react";
import { AlertTriangle, CalendarClock, CheckCircle2, CirclePause, CircleSlash2, Clock3, History, KeyRound } from "lucide-react";
import type { BlackboxScenario, BlackboxSchedule, BlackboxScheduleTrigger, BlackboxScheduleUpdateRequest } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import "./ScheduleStatus.css";

interface ScheduleStatusProps {
  schedules?: BlackboxSchedule[];
  scenarios?: BlackboxScenario[];
  loading: boolean;
  error?: unknown;
  onRetry: () => void;
  savingScheduleId?: string | null;
  onSave: (scheduleId: string, request: BlackboxScheduleUpdateRequest) => Promise<BlackboxSchedule>;
}

type ScheduleSurfaceState = "legacy" | "disabled" | "authorization" | "blocked" | "ready" | "running" | "skipped" | "suspended";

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

const suspensionReasonLabels: Record<string, string> = {
  NON_PASSED_RUN: "上次检查需要人工复核",
};

function getSurfaceState(schedule: BlackboxSchedule): ScheduleSurfaceState {
  const state = schedule.state.toUpperCase();
  if (schedule.legacy || schedule.read_only) return "legacy";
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
    case "legacy":
      return { label: "历史契约计划", detail: "旧计划及 ledger 仅供追溯，已按旧契约冻结，不会执行、补跑或继承授权。", icon: <History size={17} /> };
    case "disabled":
      return { label: "计划未启用", detail: "定时执行默认关闭，当前不会自动创建运行。", icon: <CircleSlash2 size={17} /> };
    case "authorization":
      return { label: "等待调度授权", detail: "计划开关已开启，但长期授权或有效期尚未满足，当前不会自动运行。", icon: <KeyRound size={17} /> };
    case "skipped":
      return { label: "本次已跳过", detail: "本次计划时点未创建运行；跳过记录与黑盒运行结论相互独立。", icon: <CirclePause size={17} /> };
    case "running":
      return { label: "已触发检查", detail: "计划已创建检查记录，最终结论仍以完整证据为准。", icon: <Clock3 size={17} /> };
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

interface ScheduleDraft {
  enabled: boolean;
  scenarioId: string;
  weekdays: number[];
  timeLocal: string;
}

function createDraft(schedule: BlackboxSchedule): ScheduleDraft {
  const currentScenarioId = schedule.scenario_id || (schedule.scenario_ids.length === 1 ? schedule.scenario_ids[0] : "");
  return {
    enabled: schedule.enabled,
    scenarioId: schedule.allowed_scenario_ids?.includes(currentScenarioId) ? currentScenarioId : "",
    weekdays: [...new Set(schedule.weekdays)].sort((left, right) => left - right),
    timeLocal: schedule.time_local,
  };
}

function validateDraft(draft: ScheduleDraft): string | null {
  if (!draft.scenarioId) return "请选择一个服务端允许的固定场景。";
  if (!draft.weekdays.length) return "请至少选择一个星期。";
  if (!/^(?:[01]\d|2[0-3]):[0-5]\d$/.test(draft.timeLocal)) return "请输入有效的北京时间（HH:mm）。";
  return null;
}

function ScheduleEditor({ schedule, scenarioTitles, saving, onCancel, onSave }: {
  schedule: BlackboxSchedule;
  scenarioTitles: ReadonlyMap<string, string>;
  saving: boolean;
  onCancel: () => void;
  onSave: (request: BlackboxScheduleUpdateRequest) => Promise<void>;
}) {
  const [draft, setDraft] = useState(() => createDraft(schedule));
  const [saveError, setSaveError] = useState<string | null>(null);
  const allowedScenarioIds = schedule.allowed_scenario_ids ?? [];
  const validationError = validateDraft(draft);
  const toggleWeekday = (weekday: number) => setDraft((current) => ({
    ...current,
    weekdays: current.weekdays.includes(weekday)
      ? current.weekdays.filter((item) => item !== weekday)
      : [...current.weekdays, weekday].sort((left, right) => left - right),
  }));
  const save = async () => {
    const error = validateDraft(draft);
    if (error) {
      setSaveError(error);
      return;
    }
    setSaveError(null);
    try {
      await onSave({
        enabled: draft.enabled,
        scenario_id: draft.scenarioId,
        weekdays: draft.weekdays,
        time_local: draft.timeLocal,
      });
    } catch (reason) {
      setSaveError(reason instanceof Error ? reason.message : "定时计划保存失败，请检查输入后重试。");
    }
  };

  return <form className="schedule-editor" onSubmit={(event) => { event.preventDefault(); void save(); }}>
    <p className="schedule-editor-intro">本次修改会一次性保存场景、星期、北京时间和启停状态。工作窗口、零重试与授权门禁保持由服务端控制。</p>
    <div className="schedule-editor-grid">
      <label className="schedule-editor-field">
        <span>固定场景</span>
        <select value={draft.scenarioId} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, scenarioId: event.target.value }))}>
          <option value="">请选择已允许场景</option>
          {allowedScenarioIds.map((scenarioId) => <option key={scenarioId} value={scenarioId}>{scenarioTitles.get(scenarioId) || "未命名检查"}</option>)}
        </select>
      </label>
      <label className="schedule-editor-field">
        <span>触发时间 · 北京时间</span>
        <input type="time" step="60" value={draft.timeLocal} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, timeLocal: event.target.value }))} />
      </label>
    </div>
    <fieldset className="schedule-weekday-fieldset" disabled={saving}>
      <legend>重复星期</legend>
      <div className="schedule-weekday-options">
        {Object.entries(weekdayLabels).map(([weekday, label]) => {
          const value = Number(weekday);
          return <label key={weekday}><input type="checkbox" checked={draft.weekdays.includes(value)} onChange={() => toggleWeekday(value)} /><span>{label}</span></label>;
        })}
      </div>
    </fieldset>
    <label className="schedule-enabled-control"><input type="checkbox" checked={draft.enabled} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, enabled: event.target.checked }))} /><span><strong>启用定时计划</strong><small>关闭后仅保存配置，不会自动创建运行。</small></span></label>
    {saveError ? <p className="schedule-save-error" role="alert">{saveError}</p> : validationError ? <p className="schedule-validation-hint">{validationError}</p> : null}
    <div className="schedule-editor-actions">
      <button type="button" className="button-quiet" disabled={saving} onClick={onCancel}>取消</button>
      <button type="submit" className="schedule-save-button" disabled={saving || Boolean(validationError)} aria-busy={saving}>{saving ? "正在保存…" : "保存计划"}</button>
    </div>
  </form>;
}

function ScheduleCard({ schedule, scenarioTitles, saving, onSave }: { schedule: BlackboxSchedule; scenarioTitles: ReadonlyMap<string, string>; saving: boolean; onSave: (request: BlackboxScheduleUpdateRequest) => Promise<BlackboxSchedule> }) {
  const [editing, setEditing] = useState(false);
  const [saveNotice, setSaveNotice] = useState<string | null>(null);
  const surfaceState = getSurfaceState(schedule);
  const copy = getStateCopy(surfaceState);
  const nextOccurrence = schedule.next_scheduled_for_local || schedule.next_scheduled_for_utc;
  const lastTrigger = schedule.last_trigger;
  const canEdit = !schedule.legacy && !schedule.read_only && Boolean(schedule.allowed_scenario_ids?.length);
  const scenarioNames = schedule.scenario_ids.map((scenarioId) => scenarioTitles.get(scenarioId) || "未命名检查");
  const scheduleTitle = scenarioNames.length === 1 ? scenarioNames[0] : "定时检查计划";

  return <article className={`schedule-card schedule-${surfaceState}`}>
    <div className="schedule-card-head">
      <div>
        <span className="eyebrow">定时检查计划</span>
        <h3>{scheduleTitle}</h3>
      </div>
      <div className="schedule-card-actions"><span className={`schedule-state schedule-state-${surfaceState}`}>{copy.icon}{copy.label}</span>{!editing && canEdit ? <button type="button" className="button-quiet" onClick={() => { setSaveNotice(null); setEditing(true); }}>编辑计划</button> : null}</div>
    </div>
    <p className="schedule-state-detail">{copy.detail}</p>
    {schedule.suspended_reason ? <p className="schedule-reason"><strong>暂停原因</strong><span>{suspensionReasonLabels[schedule.suspended_reason] || "需要人工复核"}</span></p> : null}
    {editing ? <ScheduleEditor schedule={schedule} scenarioTitles={scenarioTitles} saving={saving} onCancel={() => setEditing(false)} onSave={async (request) => { await onSave(request); setEditing(false); setSaveNotice("计划已保存，未立即运行。"); }} /> : <><dl className="schedule-facts">
      <div><dt><Clock3 size={14} />工作窗口</dt><dd>{schedule.window_start_local}–{schedule.window_end_local} · 北京时间</dd></div>
      <div><dt><CalendarClock size={14} />固定触发</dt><dd>{schedule.time_local} · {formatWeekdays(schedule.weekdays)}</dd></div>
      <div><dt><CheckCircle2 size={14} />下次计划</dt><dd>{nextOccurrence ? formatBeijingDateTime(nextOccurrence) : "尚未安排"}</dd></div>
      <div><dt><KeyRound size={14} />调度授权</dt><dd>{schedule.authorization_configured ? schedule.authorization_valid_until_utc ? `已配置 · 有效期至 ${formatBeijingDateTime(schedule.authorization_valid_until_utc)}` : "已配置 · 有效期未完整记录" : "未配置"}</dd></div>
    </dl>
    <div className="schedule-policy">
      <span>检查内容 {scenarioNames.join("、") || "未登记"}</span>
      <span>自动重试 {schedule.retry_count} 次</span>
      <span>{schedule.stop_on_non_passed ? "任一非通过后暂停" : "按计划继续"}</span>
    </div></>}
    {saveNotice ? <p className="schedule-save-notice" role="status">{saveNotice}</p> : null}
    {!editing && !canEdit ? <p className="schedule-edit-boundary">{schedule.legacy || schedule.read_only ? "该计划属于旧契约，只读冻结，不会继承到新计划。" : "服务未提供本计划的可选场景清单，当前保持只读。"}</p> : null}
    <div className="schedule-last-trigger">
      <div className="schedule-last-trigger-title"><History size={14} /><strong>上次触发</strong></div>
      {lastTrigger ? <dl>
        <div><dt>结果</dt><dd>{getTriggerStatus(lastTrigger)}</dd></div>
        <div><dt>计划时点</dt><dd>{formatBeijingDateTime(lastTrigger.scheduled_for_local || lastTrigger.scheduled_for_utc)}</dd></div>
        <div><dt>记录时间</dt><dd>{formatBeijingDateTime(lastTrigger.recorded_at_utc)}</dd></div>
        {lastTrigger.reason ? <div><dt>说明</dt><dd>{lastTrigger.reason}</dd></div> : null}
      </dl> : <p>尚无触发记录。</p>}
    </div>
    <details className="schedule-technical-details"><summary>技术信息</summary><dl><div><dt>计划编号</dt><dd className="monospace">{schedule.schedule_id}</dd></div><div><dt>策略编号</dt><dd className="monospace">{schedule.plan_id}</dd></div><div><dt>场景编号</dt><dd className="monospace">{schedule.scenario_ids.join("、") || "未登记"}</dd></div>{lastTrigger?.run_id ? <div><dt>最近记录编号</dt><dd className="monospace">{lastTrigger.run_id}</dd></div> : null}{schedule.suspended_reason ? <div><dt>暂停代码</dt><dd className="monospace">{schedule.suspended_reason}</dd></div> : null}</dl></details>
  </article>;
}

export function ScheduleStatus({ schedules, scenarios = [], loading, error, onRetry, savingScheduleId, onSave }: ScheduleStatusProps) {
  const scenarioTitles = new Map(scenarios.map((scenario) => [scenario.id, scenario.title || scenario.short || scenario.id]));
  return <section id="schedules" className="schedule-section" aria-label="定时计划状态">
    <div className="section-heading section-heading-spaced">
      <div><span className="eyebrow">CONTROLLED SCHEDULE</span><h2>定时计划</h2></div>
      <span className="timestamp">固定登记场景 · 显式保存</span>
    </div>
    {error && schedules ? <div className="query-stale-warning" role="status">调度状态刷新失败，仍显示上次读取结果。<button type="button" className="button-quiet" onClick={onRetry}>重新读取</button></div> : null}
    {loading && !schedules ? <LoadingState message="正在读取定时计划…" /> : error && !schedules ? <ErrorState message="定时计划读取失败。" onRetry={onRetry} /> : schedules?.length ? <div className="schedule-list">{schedules.map((schedule) => <ScheduleCard key={schedule.schedule_id} schedule={schedule} scenarioTitles={scenarioTitles} saving={savingScheduleId === schedule.schedule_id} onSave={(request) => onSave(schedule.schedule_id, request)} />)}</div> : <EmptyState message="本机服务尚未返回固定定时计划。" />}
    <p className="schedule-boundary-note">调度状态不属于黑盒运行状态；定时运行中的局部通过，不等于系统或完整切流通过。</p>
  </section>;
}
