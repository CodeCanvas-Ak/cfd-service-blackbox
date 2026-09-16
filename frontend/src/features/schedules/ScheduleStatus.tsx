import { useMemo, useState } from "react";
import { AlertTriangle, CalendarClock, CheckCircle2, Clock3, History, KeyRound, PauseCircle } from "lucide-react";
import { AutomatedSuiteScheduleId, type BlackboxScenario, type BlackboxSchedule, type BlackboxScheduleCadence, type BlackboxScheduleOccurrence, type BlackboxScheduleUpdateRequest } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import "./ScheduleStatus.css";

interface ScheduleStatusProps {
  schedules?: BlackboxSchedule[];
  scenarios?: BlackboxScenario[];
  occurrences?: BlackboxScheduleOccurrence[];
  occurrencesLoading?: boolean;
  occurrencesError?: unknown;
  loading: boolean;
  error?: unknown;
  visible?: boolean;
  onRetry: () => void;
  onRetryOccurrences?: () => void;
  savingScheduleId?: string | null;
  revokingScheduleId?: string | null;
  resumingScheduleId?: string | null;
  onSave: (scheduleId: string, request: BlackboxScheduleUpdateRequest) => Promise<BlackboxSchedule>;
  onRevokeAuthorization?: (scheduleId: string) => Promise<BlackboxSchedule>;
  onResume?: (scheduleId: string) => Promise<BlackboxSchedule>;
  onViewRun?: (runId: string) => void;
}

type SurfaceState = "disabled" | "authorization" | "ready" | "running" | "suspended" | "expiring" | "expired";

const cadenceOptions: ReadonlyArray<{ value: BlackboxScheduleCadence; label: string; detail: string }> = [
  { value: "HOURLY", label: "每天每小时", detail: "全天运行，所选时间的分钟作为每小时触发锚点" },
  { value: "DAILY", label: "每天一次", detail: "每天在所选时间执行" },
  { value: "WEEKDAYS", label: "工作日一次", detail: "周一至周五在所选时间执行" },
  { value: "HOURLY_WEEKDAYS", label: "工作日每小时", detail: "工作日从所选时间起至 18:00，每小时执行" },
];

const statusLabels: Record<string, string> = {
  STARTED: "已创建运行",
  COMPLETED: "自动检查已完成",
  FAILED: "检查失败，计划已暂停",
  SKIPPED_ACTIVE_RUN: "上一轮仍在运行，本次已跳过",
  RESUMED: "复核后已恢复",
};

const reasonLabels: Record<string, string> = {
  SCHEDULE_DISABLED: "计划尚未启用。",
  SCHEDULE_AUTHORIZATION_REQUIRED: "需要提供当前完整自动检查计划的授权。",
  SCHEDULE_AUTHORIZATION_EXPIRED: "授权已到期，请更换授权后再启用。",
  SCHEDULE_AUTHORIZATION_DOES_NOT_COVER_NEXT_OCCURRENCE: "当前授权无法覆盖下一次计划时点，请更换授权。",
  SCHEDULE_CONFIGURATION_INVALID: "计划配置无效，当前不会执行。",
  SCHEDULE_RUN_ACTIVE: "已有自动检查正在运行。",
  SCHEDULE_SCENARIO_NOT_REGISTERED: "完整自动检查场景尚未登记。",
  SCHEDULE_RUN_EVIDENCE_MISSING: "最近运行证据缺失，需人工复核。",
  SCHEDULE_RUN_INTERRUPTED_OR_UNCOMMITTED: "最近运行中断或终态证据未提交，需人工复核。",
  SCHEDULE_FINAL_EVIDENCE_INVALID: "最近运行的最终证据异常，需人工复核。",
  HISTORICAL_READ_ONLY: "历史计划已冻结，仅供追溯。",
};

function formatBeijingDateTime(value?: string | null) {
  if (!value) return "—";
  const timestamp = Date.parse(value);
  if (Number.isNaN(timestamp)) return value;
  return new Intl.DateTimeFormat("zh-CN", { timeZone: "Asia/Shanghai", year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false }).format(timestamp);
}

function cadenceLabel(cadence: BlackboxScheduleCadence) {
  return cadenceOptions.find((item) => item.value === cadence)?.label ?? cadence;
}

function reasonLabel(reason?: string | null) {
  if (!reason) return null;
  return reasonLabels[reason] ?? (reason.startsWith("SCHEDULE_RUN_") ? "最近自动检查未通过，需人工复核。" : reason);
}

function getSurfaceState(schedule: BlackboxSchedule): SurfaceState {
  const state = schedule.state.toUpperCase();
  if (state === "AUTHORIZATION_EXPIRED") return "expired";
  if (state === "AUTHORIZATION_REQUIRED") return "authorization";
  if (state === "AUTHORIZATION_EXPIRING") return "expiring";
  if (state === "RUNNING") return "running";
  if (state === "SUSPENDED" || schedule.suspended_reason || state.includes("INVALID")) return "suspended";
  if (!schedule.enabled || state === "DISABLED") return "disabled";
  return "ready";
}

function statePresentation(state: SurfaceState) {
  switch (state) {
    case "disabled": return { label: "未启用", detail: "保存配置不会立即执行，也不会补跑过去的时点。", icon: <PauseCircle size={16} /> };
    case "authorization": return { label: "需要授权", detail: "启用前需要提供最长 7 天的独立授权。旧 Foundation 授权不会继承。", icon: <KeyRound size={16} /> };
    case "running": return { label: "运行中", detail: "本轮完整自动检查已创建，最终结果以该 run_id 的终态证据为准。", icon: <Clock3 size={16} /> };
    case "suspended": return { label: "已暂停", detail: "运行结论或证据需要人工复核；平台不会自动恢复或重试。", icon: <AlertTriangle size={16} /> };
    case "expiring": return { label: "授权即将到期", detail: "当前仍可按计划执行，请在到期前更换授权。", icon: <AlertTriangle size={16} /> };
    case "expired": return { label: "授权已到期", detail: "后续计划时点不会执行，请更换授权后再启用。", icon: <KeyRound size={16} /> };
    default: return { label: "等待执行", detail: "仅在固定工作窗口和门禁满足时创建一个完整自动检查 run。", icon: <CheckCircle2 size={16} /> };
  }
}

function toUtcIso(localValue: string) {
  const parsed = Date.parse(`${localValue}:00+08:00`);
  return Number.isNaN(parsed) ? null : new Date(parsed).toISOString();
}

interface ScheduleDraft {
  enabled: boolean;
  cadence: BlackboxScheduleCadence;
  timeLocal: string;
  replaceAuthorization: boolean;
  authorizationReference: string;
  authorizedFromLocal: string;
  authorizedUntilLocal: string;
}

function createDraft(schedule: BlackboxSchedule): ScheduleDraft {
  return { enabled: schedule.enabled, cadence: schedule.cadence, timeLocal: schedule.time_local, replaceAuthorization: false, authorizationReference: "", authorizedFromLocal: "", authorizedUntilLocal: "" };
}

function validateDraft(draft: ScheduleDraft, schedule: BlackboxSchedule) {
  const validTime = draft.cadence === "HOURLY"
    ? /^(?:[01]\d|2[0-3]):[0-5]\d$/.test(draft.timeLocal)
    : /^(?:09|1[0-8]):[0-5]\d$/.test(draft.timeLocal);
  if (!validTime) return draft.cadence === "HOURLY"
    ? "每小时计划的分钟锚点必须是有效的北京时间。"
    : "触发时间必须在北京时间 09:00–18:00 内。";
  const state = schedule.state.toUpperCase();
  const needsAuthorizationInput = draft.replaceAuthorization || (draft.enabled && !schedule.authorization_configured);
  if (!needsAuthorizationInput) {
    if (draft.enabled && (state === "AUTHORIZATION_EXPIRED" || state === "AUTHORIZATION_REQUIRED")) return "启用计划前必须更换当前有效授权。";
    return null;
  }
  if (!draft.authorizationReference.trim()) return "请输入授权引用。";
  const from = toUtcIso(draft.authorizedFromLocal);
  const until = toUtcIso(draft.authorizedUntilLocal);
  if (!from || !until) return "请选择完整的授权起止时间。";
  const duration = Date.parse(until) - Date.parse(from);
  if (duration <= 0) return "授权结束时间必须晚于开始时间。";
  if (duration > 7 * 24 * 60 * 60 * 1000) return "授权区间不能超过 7 天。";
  return null;
}

function ScheduleEditor({ schedule, saving, onCancel, onSave }: { schedule: BlackboxSchedule; saving: boolean; onCancel: () => void; onSave: (request: BlackboxScheduleUpdateRequest) => Promise<void> }) {
  const [draft, setDraft] = useState(() => createDraft(schedule));
  const [saveError, setSaveError] = useState<string | null>(null);
  const validationError = validateDraft(draft, schedule);
  const showAuthorizationFields = draft.replaceAuthorization || (draft.enabled && !schedule.authorization_configured);
  const save = async () => {
    const error = validateDraft(draft, schedule);
    if (error) return setSaveError(error);
    const request: BlackboxScheduleUpdateRequest = { enabled: draft.enabled, cadence: draft.cadence, time_local: draft.timeLocal };
    if (showAuthorizationFields) request.authorization = { authorization_reference: draft.authorizationReference.trim(), authorized_from_utc: toUtcIso(draft.authorizedFromLocal)!, authorized_until_utc: toUtcIso(draft.authorizedUntilLocal)! };
    setSaveError(null);
    try { await onSave(request); setDraft((current) => ({ ...current, authorizationReference: "" })); }
    catch (reason) { setSaveError(reason instanceof Error ? reason.message : "定时计划保存失败，请检查输入后重试。"); }
  };
  return <form className="schedule-editor" onSubmit={(event) => { event.preventDefault(); void save(); }}>
    <fieldset className="schedule-cadence-fieldset" disabled={saving}><legend>运行频率</legend><div className="schedule-cadence-options">{cadenceOptions.map((option) => <label key={option.value}><input type="radio" name="schedule-cadence" value={option.value} checked={draft.cadence === option.value} onChange={() => setDraft((current) => ({ ...current, cadence: option.value }))} /><span><strong>{option.label}</strong><small>{option.detail}</small></span></label>)}</div></fieldset>
    <label className="schedule-editor-field schedule-time-field"><span>{draft.cadence === "HOURLY" ? "每小时分钟锚点 · 北京时间" : "起始时间 · 北京时间"}</span><input type="time" min={draft.cadence === "HOURLY" ? "00:00" : "09:00"} max={draft.cadence === "HOURLY" ? "23:59" : "18:00"} step="60" value={draft.timeLocal} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, timeLocal: event.target.value }))} /></label>
    <label className="schedule-enabled-control"><input type="checkbox" checked={draft.enabled} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, enabled: event.target.checked }))} /><span><strong>启用完整自动检查定时运行</strong><small>保存不会立即运行，也不会补跑过去时点。</small></span></label>
    {schedule.authorization_configured ? <label className="schedule-replace-control"><input type="checkbox" checked={draft.replaceAuthorization} disabled={saving} onChange={(event) => setDraft((current) => ({ ...current, replaceAuthorization: event.target.checked, authorizationReference: "", authorizedFromLocal: "", authorizedUntilLocal: "" }))} /><span>更换授权</span></label> : null}
    {showAuthorizationFields ? <fieldset className="schedule-authorization-fields" disabled={saving}><legend>{schedule.authorization_configured ? "新授权" : "计划授权"}</legend><p>授权引用仅随本次请求提交，保存后页面立即清空；服务端只保留脱敏指纹。</p><label className="schedule-editor-field"><span>授权引用</span><input type="password" autoComplete="off" value={draft.authorizationReference} onChange={(event) => setDraft((current) => ({ ...current, authorizationReference: event.target.value }))} /></label><div className="schedule-editor-grid"><label className="schedule-editor-field"><span>授权开始 · 北京时间</span><input type="datetime-local" value={draft.authorizedFromLocal} onChange={(event) => setDraft((current) => ({ ...current, authorizedFromLocal: event.target.value }))} /></label><label className="schedule-editor-field"><span>授权到期 · 北京时间</span><input type="datetime-local" value={draft.authorizedUntilLocal} onChange={(event) => setDraft((current) => ({ ...current, authorizedUntilLocal: event.target.value }))} /></label></div></fieldset> : schedule.authorization_configured ? <p className="schedule-authorization-retained">保留当前有效授权；修改频率不需要再次输入引用。</p> : null}
    {saveError ? <p className="schedule-save-error" role="alert">{saveError}</p> : validationError ? <p className="schedule-validation-hint">{validationError}</p> : null}
    <div className="schedule-editor-actions"><button type="button" className="button-quiet" disabled={saving} onClick={onCancel}>取消</button><button type="submit" className="schedule-save-button" disabled={saving || Boolean(validationError)} aria-busy={saving}>{saving ? "正在保存…" : "保存计划"}</button></div>
  </form>;
}

function OccurrenceList({ occurrences, loading, error, onRetry, onViewRun }: { occurrences?: BlackboxScheduleOccurrence[]; loading?: boolean; error?: unknown; onRetry?: () => void; onViewRun?: (runId: string) => void }) {
  if (loading && !occurrences) return <LoadingState message="正在读取最近定时记录…" />;
  if (error && !occurrences) return <ErrorState message="最近定时记录读取失败。" onRetry={onRetry ?? (() => undefined)} />;
  const latest = occurrences?.slice(0, 5) ?? [];
  return <section className="schedule-occurrences" aria-label="最近定时记录"><div className="schedule-subheading"><div><History size={15} /><h3>最近 5 次定时记录</h3></div>{error ? <button type="button" className="button-quiet" onClick={onRetry}>刷新失败，重试</button> : null}</div>{latest.length ? <div className="schedule-occurrence-list">{latest.map((item) => <article key={`${item.scheduled_for_utc}-${item.status}`}><div><strong>{formatBeijingDateTime(item.scheduled_for_local || item.scheduled_for_utc)}</strong><span>{statusLabels[item.status] ?? item.status}</span></div><p>{item.run_terminal_state ? `运行终态 ${item.run_terminal_state}` : reasonLabel(item.reason) ?? "未创建运行"}{item.evidence_integrity ? ` · 证据 ${item.evidence_integrity}` : ""}</p>{item.run_id && onViewRun ? <button type="button" className="button-quiet" onClick={() => onViewRun(item.run_id!)}>查看运行结果</button> : null}</article>)}</div> : <p className="schedule-occurrences-empty">尚无定时记录。保存计划不会立即运行或补跑。</p>}</section>;
}

function CurrentScheduleCard({ schedule, occurrences, occurrencesLoading, occurrencesError, saving, revoking, resuming, onSave, onRevoke, onResume, onRetryOccurrences, onViewRun }: { schedule: BlackboxSchedule; occurrences?: BlackboxScheduleOccurrence[]; occurrencesLoading?: boolean; occurrencesError?: unknown; saving: boolean; revoking: boolean; resuming: boolean; onSave: (request: BlackboxScheduleUpdateRequest) => Promise<BlackboxSchedule>; onRevoke?: () => Promise<BlackboxSchedule>; onResume?: () => Promise<BlackboxSchedule>; onRetryOccurrences?: () => void; onViewRun?: (runId: string) => void }) {
  const [editing, setEditing] = useState(false);
  const [confirmingRevoke, setConfirmingRevoke] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const surface = getSurfaceState(schedule);
  const copy = statePresentation(surface);
  const unavailable = reasonLabel(schedule.unavailable_reason || schedule.suspended_reason);
  const last = schedule.last_trigger;
  const act = async (action: () => Promise<BlackboxSchedule>, success: string) => { setActionError(null); try { await action(); setNotice(success); setConfirmingRevoke(false); } catch (reason) { setActionError(reason instanceof Error ? reason.message : "操作失败，请稍后重试。"); } };
  return <article className={`schedule-card schedule-${surface}`}><div className="schedule-card-head"><div><span className="eyebrow">冻结 46 项兼容检查 · 一个 run_id</span><h3>完整自动检查定时运行</h3></div><div className="schedule-card-actions"><span className={`schedule-state schedule-state-${surface}`}>{copy.icon}{copy.label}</span>{!editing ? <button type="button" className="button-quiet" onClick={() => { setNotice(null); setActionError(null); setEditing(true); }}>配置计划</button> : null}</div></div><p className="schedule-state-detail">{copy.detail}</p>{unavailable ? <p className="schedule-unavailable"><strong>当前不可执行原因</strong><span>{unavailable}</span></p> : null}
    {editing ? <ScheduleEditor schedule={schedule} saving={saving} onCancel={() => setEditing(false)} onSave={async (request) => { await onSave(request); setEditing(false); setNotice("计划已保存，未立即运行。"); }} /> : <><dl className="schedule-facts"><div><dt><CalendarClock size={14} />频率</dt><dd>{cadenceLabel(schedule.cadence)} · {schedule.time_local}</dd></div><div><dt><Clock3 size={14} />下次实际可执行</dt><dd>{schedule.next_scheduled_for_local || schedule.next_scheduled_for_utc ? formatBeijingDateTime(schedule.next_scheduled_for_local || schedule.next_scheduled_for_utc) : unavailable ?? "尚未安排"}</dd></div><div><dt><KeyRound size={14} />授权到期</dt><dd>{schedule.authorization_configured ? formatBeijingDateTime(schedule.authorization_valid_until_utc) : "未配置"}</dd></div><div><dt><History size={14} />最近结果</dt><dd>{last ? `${statusLabels[last.status?.toUpperCase() ?? ""] ?? last.status ?? "已记录"}${last.run_terminal_state ? ` · ${last.run_terminal_state}` : ""}` : "尚无定时记录"}</dd></div></dl><p className="schedule-policy">固定完整自动检查 · 北京时间 {schedule.window_start_local}–{schedule.window_end_local} · 零重试 · 不排队 · 不补跑 · 非通过或证据异常后暂停</p></>}
    {notice ? <p className="schedule-save-notice" role="status">{notice}</p> : null}{actionError ? <p className="schedule-save-error" role="alert">{actionError}</p> : null}{!editing ? <div className="schedule-secondary-actions">{surface === "suspended" && onResume ? <button type="button" className="button-quiet" disabled={resuming} onClick={() => void act(onResume, "计划已复核恢复；不会立即重跑。")} aria-busy={resuming}>{resuming ? "正在恢复…" : "复核后恢复"}</button> : null}{schedule.authorization_configured && onRevoke && !confirmingRevoke ? <button type="button" className="button-quiet button-danger-quiet" onClick={() => setConfirmingRevoke(true)}>撤销授权</button> : null}{confirmingRevoke && onRevoke ? <div className="schedule-revoke-confirm" role="group" aria-label="确认撤销授权"><span>撤销会同时停用后续运行，不取消已开始的 run。</span><button type="button" className="button-quiet" disabled={revoking} onClick={() => setConfirmingRevoke(false)}>取消</button><button type="button" className="button-danger-quiet" disabled={revoking} onClick={() => void act(onRevoke, "授权已撤销，后续运行已停用。")} aria-busy={revoking}>{revoking ? "正在撤销…" : "确认撤销"}</button></div> : null}</div> : null}
    <OccurrenceList occurrences={occurrences} loading={occurrencesLoading} error={occurrencesError} onRetry={onRetryOccurrences} onViewRun={onViewRun} /><details className="schedule-technical-details"><summary>技术信息</summary><dl><div><dt>计划编号</dt><dd className="monospace">{schedule.schedule_id}</dd></div><div><dt>策略编号</dt><dd className="monospace">{schedule.plan_id}</dd></div><div><dt>固定场景</dt><dd className="monospace">{schedule.scenario_id || schedule.scenario_ids.join("、")}</dd></div>{last?.run_id ? <div><dt>最近 run_id</dt><dd className="monospace">{last.run_id}</dd></div> : null}{schedule.suspended_reason ? <div><dt>暂停代码</dt><dd className="monospace">{schedule.suspended_reason}</dd></div> : null}</dl></details></article>;
}

function HistoricalSchedules({ schedules }: { schedules: BlackboxSchedule[] }) {
  if (!schedules.length) return null;
  return <details className="schedule-history-disclosure"><summary>历史计划（{schedules.length}）</summary><p>旧 Foundation 状态与台账保持只读冻结；旧授权不会继承到完整自动检查计划。</p><div>{schedules.map((schedule) => <article key={schedule.schedule_id}><strong>Foundation 历史计划</strong><span>{cadenceLabel(schedule.cadence)} · {schedule.time_local} · {schedule.last_trigger ? statusLabels[schedule.last_trigger.status?.toUpperCase() ?? ""] ?? schedule.last_trigger.status : "无记录"}</span><details className="schedule-technical-details"><summary>技术信息</summary><dl><div><dt>计划编号</dt><dd className="monospace">{schedule.schedule_id}</dd></div><div><dt>策略编号</dt><dd className="monospace">{schedule.plan_id}</dd></div></dl></details></article>)}</div></details>;
}

export function ScheduleStatus({ schedules, occurrences, occurrencesLoading, occurrencesError, loading, error, visible = true, onRetry, onRetryOccurrences, savingScheduleId, revokingScheduleId, resumingScheduleId, onSave, onRevokeAuthorization, onResume, onViewRun }: ScheduleStatusProps) {
  const current = schedules?.find((schedule) => schedule.schedule_id === AutomatedSuiteScheduleId);
  const historical = useMemo(() => schedules?.filter((schedule) => schedule.schedule_id !== AutomatedSuiteScheduleId) ?? [], [schedules]);
  return <section id="schedules" className="schedule-section" aria-label="定时计划状态" data-visible={visible}><div className="section-heading section-heading-spaced"><div><span className="eyebrow">CONTROLLED SCHEDULE</span><h2>定时计划</h2></div><span className="timestamp">固定完整检查 · 最长 7 天授权</span></div>{error && schedules ? <div className="query-stale-warning" role="status">调度状态刷新失败，仍显示上次读取结果。<button type="button" className="button-quiet" onClick={onRetry}>重新读取</button></div> : null}{loading && !schedules ? <LoadingState message="正在读取定时计划…" /> : error && !schedules ? <ErrorState message="定时计划读取失败。" onRetry={onRetry} /> : current ? <div className="schedule-list"><CurrentScheduleCard schedule={current} occurrences={occurrences} occurrencesLoading={occurrencesLoading} occurrencesError={occurrencesError} saving={savingScheduleId === current.schedule_id} revoking={revokingScheduleId === current.schedule_id} resuming={resumingScheduleId === current.schedule_id} onSave={(request) => onSave(current.schedule_id, request)} onRevoke={onRevokeAuthorization ? () => onRevokeAuthorization(current.schedule_id) : undefined} onResume={onResume ? () => onResume(current.schedule_id) : undefined} onRetryOccurrences={onRetryOccurrences} onViewRun={onViewRun} /><HistoricalSchedules schedules={historical} /></div> : <><EmptyState message="本机服务尚未返回完整自动检查定时计划。" /><HistoricalSchedules schedules={historical} /></>}</section>;
}
