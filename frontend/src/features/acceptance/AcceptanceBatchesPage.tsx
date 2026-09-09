import { useState } from "react";
import { AlertTriangle, CheckCircle2, ClipboardCheck } from "lucide-react";
import type { AcceptanceAiCommandOrchestrationSummary, AcceptanceAiSessionSummary, AcceptanceAttributionCategory, AcceptanceBatch, AcceptanceBatchCreateRequest, AcceptanceManualStatus, AcceptanceSkillPackageSummary, AcceptanceTrack, AcceptanceTrackUpdateRequest, BlackboxRun } from "../../api/types";
import { EmptyState } from "../../components/EmptyState";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import { formatDateTime, getStateLabel, isTerminalState } from "../../constants/states";
import "./AcceptanceBatchesPage.css";

interface AcceptanceBatchesPageProps {
  batches?: AcceptanceBatch[];
  runs: BlackboxRun[];
  loading?: boolean;
  refreshing?: boolean;
  error?: unknown;
  onRetry?: () => void;
  onCreate: (request: AcceptanceBatchCreateRequest) => Promise<AcceptanceBatch>;
  onUpdateTrack: (batchId: string, trackId: string, request: AcceptanceTrackUpdateRequest) => Promise<AcceptanceBatch>;
}

const batchLabels: Record<string, string> = {
  INCOMPLETE: "尚未完成",
  BLOCKED: "存在阻断",
  READY_FOR_OWNER_REVIEW: "待所有者复核",
};

const trackLabels: Record<string, string> = {
  NOT_LINKED: "未关联",
  NOT_REVIEWED: "未复核",
  PASSED: "通过",
  FAILED: "未通过",
  BLOCKED: "暂不可验收",
  INCONCLUSIVE: "待确认",
  ERROR: "读取异常",
  CANCELLED: "已停止",
  INTERRUPTED: "异常中断",
  INVALIDATED: "证据失效",
  NOT_AUTHORIZED: "未获授权",
  NOT_APPLICABLE: "不适用",
  DEFERRED_BY_DESIGN: "按设计延期",
  RISK_ACCEPTED: "风险例外已授权",
};

const authorizationLabels: Record<string, string> = {
  AUTHORIZED: "已授权",
  EXPIRED: "已过期",
  REVOKED: "已撤销",
  NOT_VERIFIED: "未核验",
};

const automatedTrackCopy: Record<string, { title: string; description: string }> = {
  foundation: { title: "基础连接检查", description: "确认服务地址、健康状态和基础通信可以正常使用。" },
  release: { title: "安装与更新检查", description: "确认安装包、更新包和下载接口符合当前版本要求。" },
  executor: { title: "客户端连接检查", description: "确认 Revit 客户端版本正确，并已完成只读命令登记。" },
  command: { title: "Revit 信息读取检查", description: "确认系统只执行已登记的只读信息查询。" },
  sse: { title: "异常请求安全检查", description: "确认空请求和格式错误请求会被安全拒绝。" },
  ai_command_orchestration: { title: "AI 命令编排检查", description: "确认 AI 会话按登记顺序编排两个只读 Revit 命令，并完成会话持久化。" },
  skill_package: { title: "Revit 命令开发技能包检查", description: "确认固定下载接口返回符合契约的非空技能包。" },
};

const completedManualStatuses = new Set(["PASSED", "NOT_APPLICABLE", "DEFERRED_BY_DESIGN", "RISK_ACCEPTED"]);

const milestoneTracks = [
  { trackId: "ai_session", label: "AI 会话" },
  { trackId: "command_oracle", label: "Command Oracle" },
  { trackId: "exit_restart", label: "退出与重启" },
] as const;

const attributionOptions: ReadonlyArray<{ value: AcceptanceAttributionCategory; label: string }> = [
  { value: "TARGET_SERVICE", label: "目标服务" },
  { value: "ENVIRONMENT", label: "环境" },
  { value: "EXECUTOR", label: "Executor" },
  { value: "CONTRACT", label: "契约" },
  { value: "RUNNER", label: "Runner" },
  { value: "EVIDENCE", label: "证据层" },
];

const emptyCreate = { label: "", device_alias: "", test_model_alias: "", authorization_reference: "", authorized_from_utc: "", authorized_until_utc: "", revit_version: "", executor_version: "", authorization_state: "NOT_VERIFIED" as const, last_online_at_utc: "" };
type AiSessionSummaryDraft = Omit<AcceptanceAiSessionSummary, "http_status" | "text_event_count" | "first_business_event_ms" | "terminal_event_ms" | "tool_event_count" | "retry_event_count"> & {
  http_status: string;
  text_event_count: string;
  first_business_event_ms: string;
  terminal_event_ms: string;
  tool_event_count: string;
  retry_event_count: string;
};
const emptyAiSummary: AiSessionSummaryDraft = { http_status: "", content_type: "", text_event_count: "", first_business_event_ms: "", terminal_event: "done", terminal_event_ms: "", tool_event_count: "", retry_event_count: "", conversation_persisted: false, provider_or_key_input_not_required: false };

function utcIso(value: string) {
  return `${value.length === 16 ? `${value}:00` : value}Z`;
}

function formatUtc(value: string | null | undefined) {
  return value ? value.replace("T", " ").replace(/\.\d+Z$/, "Z") : "—";
}

function maskedFingerprint(value: string | null | undefined) {
  if (!value) return "—";
  return value.length <= 6 ? "已登记" : `${value.slice(0, 4)}…${value.slice(-4)}`;
}

function TrackDescription({ track }: { track: AcceptanceTrack }) {
  return <p className="acceptance-track-description">{track.description || "暂无检查说明。"}</p>;
}

function message(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function StatusTag({ status, batch = false }: { status: string; batch?: boolean }) {
  const label = batch ? batchLabels[status] || status : trackLabels[status] || status;
  return <span className={`acceptance-status status-${status.toLowerCase()}`}>{label}</span>;
}

function formatMetricDuration(milliseconds: number) {
  if (milliseconds < 1_000) return `${milliseconds} ms`;
  const seconds = milliseconds / 1_000;
  return `${Number.isInteger(seconds) ? seconds : seconds.toFixed(1)} s`;
}

function AiSessionSummary({ summary }: { summary: AcceptanceAiSessionSummary }) {
  return <section className="acceptance-ai-summary" aria-label="AI 会话脱敏指标">
    <div className="acceptance-ai-summary-heading"><strong>AI 请求指标</strong><span>仅保存协议、计数、耗时和持久化布尔值</span></div>
    <dl>
      <div><dt>HTTP / SSE</dt><dd>{summary.http_status} · {summary.content_type}</dd></div>
      <div><dt>Text 事件</dt><dd>{summary.text_event_count}</dd></div>
      <div><dt>首业务事件</dt><dd>{formatMetricDuration(summary.first_business_event_ms)}</dd></div>
      <div><dt>Terminal</dt><dd>{summary.terminal_event} · {formatMetricDuration(summary.terminal_event_ms)}</dd></div>
      <div><dt>Tool / Retry</dt><dd>{summary.tool_event_count} / {summary.retry_event_count}</dd></div>
      <div><dt>会话与消息</dt><dd>{summary.conversation_persisted ? "已确认持久化" : "未确认持久化"}</dd></div>
      <div><dt>Provider / Model / API key</dt><dd>{summary.provider_or_key_input_not_required == null ? "历史材料未记录" : summary.provider_or_key_input_not_required ? "无需用户输入" : "出现输入要求"}</dd></div>
    </dl>
  </section>;
}

function AiCommandOrchestrationSummary({ summary }: { summary: AcceptanceAiCommandOrchestrationSummary }) {
  return <section className="acceptance-ai-summary" aria-label="AI 命令编排脱敏指标">
    <div className="acceptance-ai-summary-heading"><strong>编排请求指标</strong><span>仅保存事件顺序、计数、耗时和持久化布尔值</span></div>
    <dl>
      <div><dt>HTTP / SSE</dt><dd>{summary.http_status} · {summary.content_type}</dd></div>
      <div><dt>事件顺序</dt><dd className="monospace">{summary.event_order.join(" → ") || "—"}</dd></div>
      <div><dt>Tool / Command 结果</dt><dd>{summary.tool_event_count} / {summary.command_result_count}</dd></div>
      <div><dt>首业务事件</dt><dd>{formatMetricDuration(summary.first_business_event_ms)}</dd></div>
      <div><dt>Terminal</dt><dd>{summary.terminal_event} · {formatMetricDuration(summary.terminal_event_ms)}</dd></div>
      <div><dt>Retry / 会话</dt><dd>{summary.retry_event_count} / {summary.conversation_persisted ? "已确认持久化" : "未确认持久化"}</dd></div>
      {summary.command_id_fingerprints?.length ? <div><dt>命令身份指纹</dt><dd className="monospace">{summary.command_id_fingerprints.join(" / ")}</dd></div> : null}
    </dl>
  </section>;
}

function SkillPackageSummary({ summary }: { summary: AcceptanceSkillPackageSummary }) {
  return <section className="acceptance-ai-summary" aria-label="Revit 技能包下载脱敏指标">
    <div className="acceptance-ai-summary-heading"><strong>技能包下载指标</strong><span>仅保存响应元数据，不保存完整包内容</span></div>
    <dl>
      <div><dt>HTTP / Content-Type</dt><dd>{summary.http_status} · {summary.content_type}</dd></div>
      <div><dt>响应大小</dt><dd>{summary.response_bytes.toLocaleString("zh-CN")} bytes</dd></div>
      <div><dt>ZIP 格式</dt><dd>{summary.is_zip ? "已确认" : "未确认"}</dd></div>
      {summary.file_name ? <div><dt>文件名</dt><dd className="monospace">{summary.file_name}</dd></div> : null}
      {summary.size_verified !== undefined ? <div><dt>大小契约</dt><dd>{summary.size_verified ? "已匹配" : "不匹配"}</dd></div> : null}
      {summary.hash_verified !== undefined && summary.hash_verified !== null ? <div><dt>SHA-256 契约</dt><dd>{summary.hash_verified ? "已匹配" : "不匹配"}</dd></div> : null}
    </dl>
  </section>;
}

function aiSummaryDraft(summary: AcceptanceAiSessionSummary | null | undefined): AiSessionSummaryDraft {
  if (!summary) return { ...emptyAiSummary };
  return {
    http_status: String(summary.http_status),
    content_type: summary.content_type,
    text_event_count: String(summary.text_event_count),
    first_business_event_ms: String(summary.first_business_event_ms),
    terminal_event: summary.terminal_event,
    terminal_event_ms: String(summary.terminal_event_ms),
    tool_event_count: String(summary.tool_event_count),
    retry_event_count: String(summary.retry_event_count),
    conversation_persisted: summary.conversation_persisted,
    provider_or_key_input_not_required: summary.provider_or_key_input_not_required === true,
  };
}

function AcceptanceProgress({ batch }: { batch: AcceptanceBatch }) {
  const manualTracks = batch.tracks.filter((track) => track.kind === "MANUAL");
  const completedTracks = manualTracks.filter((track) => completedManualStatuses.has(track.status));
  const remainingTracks = manualTracks.filter((track) => !completedManualStatuses.has(track.status));
  const nextTrack = remainingTracks.find((track) => track.allowed_statuses.length > 0);
  const milestones = milestoneTracks.flatMap((milestone) => {
    const track = manualTracks.find((item) => item.track_id === milestone.trackId);
    return track ? [{ ...milestone, track }] : [];
  });
  const completionPercentage = manualTracks.length ? Math.round((completedTracks.length / manualTracks.length) * 100) : 0;

  return <section className="acceptance-progress" aria-labelledby="acceptance-progress-title">
    <div className="acceptance-progress-heading">
      <div><span className="acceptance-track-kind">人工验收进度</span><h3 id="acceptance-progress-title">已完成 {completedTracks.length} / {manualTracks.length}</h3></div>
    </div>
    <div className="acceptance-progress-bar" role="progressbar" aria-label="人工验收轨道完成度" aria-valuemin={0} aria-valuemax={manualTracks.length} aria-valuenow={completedTracks.length}><span style={{ width: `${completionPercentage}%` }} /></div>
    {milestones.length ? <div className="acceptance-milestones" aria-label="当前验收里程碑">{milestones.map(({ trackId, label, track }) => <div key={trackId}><span>{label}</span><StatusTag status={track.status} /></div>)}</div> : null}
    <div className="acceptance-next-track" data-testid="acceptance-next-track"><span>下一项</span>{nextTrack ? <div><strong>{nextTrack.title || nextTrack.track_id}</strong><StatusTag status={nextTrack.status} /></div> : <strong>{remainingTracks.length ? "剩余项目暂时不能填写结论" : "人工复核已全部完成"}</strong>}<p>{batch.read_only ? "该批次仅供查看。" : nextTrack ? "完成这项复核后，可继续处理下一项。" : "当前没有需要继续填写的项目。"}</p></div>
  </section>;
}

function CreateBatchForm({ onCreate, onCreated, onCancel }: { onCreate: AcceptanceBatchesPageProps["onCreate"]; onCreated: (batch: AcceptanceBatch) => void; onCancel: () => void }) {
  const [draft, setDraft] = useState(emptyCreate);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (key: keyof typeof draft, value: string) => setDraft((current) => ({ ...current, [key]: value }));
  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setError(null);
    if (draft.authorized_from_utc >= draft.authorized_until_utc) { setError("授权失效时间必须晚于生效时间。"); return; }
    setSubmitting(true);
    try {
      const created = await onCreate({ ...draft, authorized_from_utc: utcIso(draft.authorized_from_utc), authorized_until_utc: utcIso(draft.authorized_until_utc), last_online_at_utc: utcIso(draft.last_online_at_utc) });
      setDraft(emptyCreate);
      onCreated(created);
    } catch (cause) { setError(message(cause, "验收批次创建失败。")); }
    finally { setSubmitting(false); }
  };
  return <form className="acceptance-create-form" onSubmit={submit}>
    <div className="acceptance-form-heading"><div><h3>新建材料组</h3><p>完整授权引用仅随本次请求提交；服务端只返回脱敏指纹。</p></div></div>
    <div className="acceptance-form-grid">
      <label>材料组名称<input required maxLength={80} value={draft.label} onChange={(event) => set("label", event.target.value)} /></label>
      <label>设备别名<input required pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={draft.device_alias} onChange={(event) => set("device_alias", event.target.value)} /></label>
      <label>Revit 测试模型副本别名<input required pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={draft.test_model_alias} onChange={(event) => set("test_model_alias", event.target.value)} /></label>
      <label>授权引用<input required type="password" autoComplete="off" maxLength={256} value={draft.authorization_reference} onChange={(event) => set("authorization_reference", event.target.value)} /></label>
      <label>授权生效时间（UTC）<input required type="datetime-local" step="1" value={draft.authorized_from_utc} onChange={(event) => set("authorized_from_utc", event.target.value)} /></label>
      <label>授权失效时间（UTC）<input required type="datetime-local" step="1" value={draft.authorized_until_utc} onChange={(event) => set("authorized_until_utc", event.target.value)} /></label>
      <label>Revit 版本<input required pattern="[A-Za-z0-9][A-Za-z0-9._+-]{0,31}" placeholder="2019" value={draft.revit_version} onChange={(event) => set("revit_version", event.target.value)} /></label>
      <label>Executor 版本<input required pattern="[A-Za-z0-9][A-Za-z0-9._+-]{0,31}" placeholder="2.0.6" value={draft.executor_version} onChange={(event) => set("executor_version", event.target.value)} /></label>
      <label>授权状态<select value={draft.authorization_state} onChange={(event) => set("authorization_state", event.target.value)}><option value="AUTHORIZED">已授权</option><option value="EXPIRED">已过期</option><option value="REVOKED">已撤销</option><option value="NOT_VERIFIED">未核验</option></select></label>
      <label>最后在线时间（UTC）<input required type="datetime-local" step="1" value={draft.last_online_at_utc} onChange={(event) => set("last_online_at_utc", event.target.value)} /></label>
    </div>
    {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
    <div className="acceptance-form-actions"><button type="button" className="button-quiet" disabled={submitting} onClick={onCancel}>取消</button><button type="submit" className="acceptance-primary" disabled={submitting}>{submitting ? "创建中…" : "创建材料组"}</button></div>
  </form>;
}

function isEligibleAutomatedRun(run: BlackboxRun, batch: AcceptanceBatch, scenarioId?: string | null) {
  const provenance = run.provenance;
  const environment = batch.automated_environment;
  const started = run.started_at_utc ? Date.parse(run.started_at_utc) : Number.NaN;
  const ended = run.ended_at_utc ? Date.parse(run.ended_at_utc) : Number.NaN;
  const insideWindow = Number.isFinite(started) && Number.isFinite(ended) &&
    started >= Date.parse(batch.authorized_from_utc) && ended <= Date.parse(batch.authorized_until_utc);
  const approvedEnvironment = provenance?.target_alias === "approved-formal-server" &&
    Boolean(provenance.target_endpoint_fingerprint && provenance.device_fingerprint && provenance.expected_revit_version && provenance.expected_executor_version);
  const matchesFrozenEnvironment = !environment || (
    provenance?.target_endpoint_fingerprint === environment.target_endpoint_fingerprint &&
    provenance?.device_fingerprint === environment.device_fingerprint &&
    provenance?.expected_revit_version === environment.expected_revit_version &&
    provenance?.expected_executor_version === environment.expected_executor_version
  );
  return run.scenario_id === scenarioId && isTerminalState(run.state) &&
    run.evidence_integrity?.toUpperCase() === "VERIFIED" && insideWindow &&
    approvedEnvironment && matchesFrozenEnvironment;
}

function AutomatedTrackCard({ batch, track, runs, onUpdate }: { batch: AcceptanceBatch; track: AcceptanceTrack; runs: BlackboxRun[]; onUpdate: AcceptanceBatchesPageProps["onUpdateTrack"] }) {
  const requiresAuthenticatedBrowserSession = track.requires_authenticated_browser_session === true;
  const candidates = runs.filter((run) => isEligibleAutomatedRun(run, batch, track?.scenario_id));
  const copy = automatedTrackCopy[track.track_id];
  const [runId, setRunId] = useState("");
  const [attribution, setAttribution] = useState<AcceptanceAttributionCategory | "">(track.attribution_category || "");
  const [defect, setDefect] = useState(track.internal_defect_reference || "");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = async () => {
    if (!runId || batch.read_only) return;
    setError(null); setSubmitting(true);
    try { await onUpdate(batch.batch_id, track.track_id, { run_id: runId, ...(attribution ? { attribution_category: attribution } : {}), ...(defect ? { internal_defect_reference: defect } : {}) }); }
    catch (cause) { setError(message(cause, "运行关联失败。")); }
    finally { setSubmitting(false); }
  };
  return <article className="acceptance-track-card" data-testid="acceptance-track" data-track-kind="AUTOMATED" data-track-id={track.track_id}>
    <div className="acceptance-track-heading"><h3>{copy?.title || track.title || "未命名检查"}</h3><StatusTag status={track.status} /></div>
    <p className="acceptance-track-description">{copy?.description || track.description || "暂无检查说明。"}</p>
    <details className="acceptance-disclosure">
      <summary>技术信息与关联设置</summary>
      <dl className="acceptance-review-summary acceptance-technical-summary"><div><dt>技术名称</dt><dd>{track.title || "—"}</dd></div><div><dt>检查类型编号</dt><dd className="monospace">{track.scenario_id || "未返回"}</dd></div><div><dt>记录编号</dt><dd className="monospace">{track.run_id || "尚未关联"}</dd></div><div><dt>验收要求</dt><dd>{track.requirement_ids.join(" / ") || "—"}</dd></div></dl>
      {!batch.read_only && requiresAuthenticatedBrowserSession ? <p className="acceptance-field-note" role="note">此轨道需要已登录的浏览器会话；旧的无状态 Runner 记录不能证明登录状态，请使用认证监测或对应的受控人工证据。</p> : null}
      {!batch.read_only && !requiresAuthenticatedBrowserSession ? <div className="acceptance-link-controls"><label htmlFor={`eligible-run-input-${track.track_id}`}>关联检查记录</label><input id={`eligible-run-input-${track.track_id}`} list={`eligible-runs-${track.track_id}`} maxLength={128} placeholder="选择候选记录或输入完整编号" value={runId} disabled={submitting} onChange={(event) => setRunId(event.target.value)} /><datalist id={`eligible-runs-${track.track_id}`}>{candidates.map((run) => <option key={run.run_id} value={run.run_id}>{formatDateTime(run.started_at_utc)} · {getStateLabel(run.state)}</option>)}</datalist><button type="button" className="button-quiet" disabled={!runId || submitting} onClick={() => void submit()}>{submitting ? "关联中…" : "保存关联"}</button><p className="acceptance-field-note">服务端会复核记录类型、最终状态、证据完整性、授权时间和测试环境。</p></div> : null}
      {batch.read_only ? <dl className="acceptance-review-summary"><div><dt>问题归因</dt><dd>{attributionOptions.find((option) => option.value === track.attribution_category)?.label || "—"}</dd></div><div><dt>内部缺陷</dt><dd>{track.internal_defect_reference || "—"}</dd></div></dl> : <div className="acceptance-attribution-controls"><label>问题归因（可选）<select value={attribution} disabled={submitting} onChange={(event) => { setAttribution(event.target.value as AcceptanceAttributionCategory | ""); if (!event.target.value) setDefect(""); }}><option value="">未归因</option>{attributionOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label><label>内部缺陷引用（可选）<input disabled={!attribution || submitting} pattern="internal-defect:[A-Za-z0-9][A-Za-z0-9._-]{0,63}" placeholder="internal-defect:CFD-123" value={defect} onChange={(event) => setDefect(event.target.value)} /></label></div>}
      {track.track_id === "ai_command_orchestration" && track.ai_command_orchestration_summary ? <AiCommandOrchestrationSummary summary={track.ai_command_orchestration_summary} /> : null}
      {track.track_id === "skill_package" && track.skill_package_summary ? <SkillPackageSummary summary={track.skill_package_summary} /> : null}
      {!batch.read_only && !requiresAuthenticatedBrowserSession && !candidates.length ? <p className="acceptance-field-note">当前没有可选择的已校验记录，也可以输入较早记录的完整编号。</p> : null}
      {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
    </details>
  </article>;
}

function ManualTrackCard({ batch, track, onUpdate }: { batch: AcceptanceBatch; track: AcceptanceTrack; onUpdate: AcceptanceBatchesPageProps["onUpdateTrack"] }) {
  const [editing, setEditing] = useState(false);
  const [status, setStatus] = useState<AcceptanceManualStatus>("PASSED");
  const [reviewer, setReviewer] = useState("");
  const [evidence, setEvidence] = useState("");
  const [observed, setObserved] = useState("");
  const [attribution, setAttribution] = useState<AcceptanceAttributionCategory | "">("");
  const [defect, setDefect] = useState("");
  const [riskAuthorization, setRiskAuthorization] = useState("");
  const [aiSummary, setAiSummary] = useState(emptyAiSummary);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const allowedStatuses = track.allowed_statuses;
  const hasConclusion = completedManualStatuses.has(track.status);
  const begin = () => { const currentStatus = track.status as AcceptanceManualStatus; setStatus(allowedStatuses.includes(currentStatus) ? currentStatus : allowedStatuses[0]); setReviewer(track.reviewer_alias || ""); setEvidence(track.evidence_reference || ""); setObserved(track.observed_at_utc?.slice(0, 19) || ""); setAttribution(track.attribution_category || ""); setDefect(track.internal_defect_reference || ""); setRiskAuthorization(""); setAiSummary(aiSummaryDraft(track.ai_session_summary)); setError(null); setEditing(true); };
  const submit = async (event: React.FormEvent) => {
    event.preventDefault(); if (batch.read_only) return;
    setError(null); setSubmitting(true);
    try { await onUpdate(batch.batch_id, track.track_id, { status, reviewer_alias: reviewer, evidence_reference: evidence, observed_at_utc: utcIso(observed), ...(status === "RISK_ACCEPTED" ? { risk_authorization_reference: riskAuthorization } : {}), ...(track.track_id === "ai_session" && status === "PASSED" ? { ai_session_summary: { http_status: Number(aiSummary.http_status), content_type: aiSummary.content_type, text_event_count: Number(aiSummary.text_event_count), first_business_event_ms: Number(aiSummary.first_business_event_ms), terminal_event: aiSummary.terminal_event, terminal_event_ms: Number(aiSummary.terminal_event_ms), tool_event_count: Number(aiSummary.tool_event_count), retry_event_count: Number(aiSummary.retry_event_count), conversation_persisted: aiSummary.conversation_persisted, provider_or_key_input_not_required: aiSummary.provider_or_key_input_not_required } } : {}), ...(attribution ? { attribution_category: attribution } : {}), ...(defect ? { internal_defect_reference: defect } : {}) }); setRiskAuthorization(""); setEditing(false); }
    catch (cause) { setError(message(cause, "人工复核保存失败。")); }
    finally { setSubmitting(false); }
  };
  return <article className="acceptance-track-card" data-testid="acceptance-track" data-track-kind="MANUAL" data-track-id={track.track_id}>
    <div className="acceptance-track-heading"><h3>{track.title || track.track_id}</h3><StatusTag status={track.status} /></div>
    <TrackDescription track={track} />
    {!editing ? <>{!hasConclusion && !batch.read_only && allowedStatuses.length ? <button type="button" className="button-quiet acceptance-review-action" onClick={begin}>填写复核结论</button> : null}<details className="acceptance-disclosure"><summary>查看复核记录</summary><dl className="acceptance-review-summary"><div><dt>复核人</dt><dd>{track.reviewer_alias || "—"}</dd></div><div><dt>受控证据</dt><dd>{track.evidence_reference || "—"}</dd></div><div><dt>观察时间（UTC）</dt><dd>{formatUtc(track.observed_at_utc)}</dd></div><div><dt>验收要求</dt><dd>{track.requirement_ids.join(" / ") || "—"}</dd></div><div><dt>问题归因</dt><dd>{attributionOptions.find((option) => option.value === track.attribution_category)?.label || "—"}</dd></div><div><dt>内部缺陷</dt><dd>{track.internal_defect_reference || "—"}</dd></div>{track.risk_authorization_reference_fingerprint ? <div><dt>风险授权</dt><dd>{maskedFingerprint(track.risk_authorization_reference_fingerprint)}</dd></div> : null}</dl>{track.track_id === "ai_session" && track.ai_session_summary ? <AiSessionSummary summary={track.ai_session_summary} /> : track.track_id === "ai_session" && track.status === "PASSED" ? <p className="acceptance-field-note">该历史 AI 结论未保存脱敏请求指标；重新复核时需补齐。</p> : null}{!batch.read_only && hasConclusion && allowedStatuses.length ? <button type="button" className="button-quiet" onClick={begin}>更新复核记录</button> : null}{!batch.read_only && !allowedStatuses.length ? <p className="acceptance-field-note">当前项目仅供查看，不能填写结论。</p> : null}</details></> : <form className="acceptance-manual-form" aria-busy={submitting} onSubmit={submit}>
      <label>人工结论<select disabled={submitting} value={status} onChange={(event) => { setStatus(event.target.value as AcceptanceManualStatus); if (event.target.value !== "RISK_ACCEPTED") setRiskAuthorization(""); }}>{allowedStatuses.map((value) => <option key={value} value={value}>{trackLabels[value] || value}</option>)}</select></label>
      <label>复核人别名<input required disabled={submitting} pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={reviewer} onChange={(event) => setReviewer(event.target.value)} /></label>
      <label>受控证据引用<input required disabled={submitting} pattern="controlled-evidence:[A-Za-z0-9][A-Za-z0-9._-]{0,95}" placeholder="controlled-evidence:oracle-001" value={evidence} onChange={(event) => setEvidence(event.target.value)} /></label>
      <label>观察时间（UTC）<input required disabled={submitting} type="datetime-local" step="1" value={observed} onChange={(event) => setObserved(event.target.value)} /></label>
      {status === "RISK_ACCEPTED" ? <label>风险授权引用<input required disabled={submitting} type="password" autoComplete="off" maxLength={256} value={riskAuthorization} onChange={(event) => setRiskAuthorization(event.target.value)} /></label> : null}
      <label>问题归因（可选）<select disabled={submitting} value={attribution} onChange={(event) => { setAttribution(event.target.value as AcceptanceAttributionCategory | ""); if (!event.target.value) setDefect(""); }}><option value="">未归因</option>{attributionOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label>
      <label>内部缺陷引用（可选）<input disabled={!attribution || submitting} pattern="internal-defect:[A-Za-z0-9][A-Za-z0-9._-]{0,63}" placeholder="internal-defect:CFD-123" value={defect} onChange={(event) => setDefect(event.target.value)} /></label>
      {track.track_id === "ai_session" && status === "PASSED" ? <section className="acceptance-ai-form" aria-labelledby={`ai-summary-form-${track.track_id}`}><div><h4 id={`ai-summary-form-${track.track_id}`}>AI 请求脱敏指标</h4><p>只提交协议、计数、毫秒耗时和会话持久化结论；通过条件包括页面无需用户输入 Provider、AI Model 或 API key，且不保存 Prompt 和回复正文。</p></div><div className="acceptance-ai-form-grid">
        <label>AI HTTP 状态<input required disabled={submitting} type="number" min="100" max="599" step="1" value={aiSummary.http_status} onChange={(event) => setAiSummary((current) => ({ ...current, http_status: event.target.value }))} /></label>
        <label>SSE Content-Type<input required disabled={submitting} maxLength={80} placeholder="text/event-stream" value={aiSummary.content_type} onChange={(event) => setAiSummary((current) => ({ ...current, content_type: event.target.value }))} /></label>
        <label>Text 事件数<input required disabled={submitting} type="number" min="1" max="100000" step="1" value={aiSummary.text_event_count} onChange={(event) => setAiSummary((current) => ({ ...current, text_event_count: event.target.value }))} /></label>
        <label>首业务事件耗时（ms）<input required disabled={submitting} type="number" min="0" max="30000" step="1" value={aiSummary.first_business_event_ms} onChange={(event) => setAiSummary((current) => ({ ...current, first_business_event_ms: event.target.value }))} /></label>
        <label>Terminal 事件<select required disabled={submitting} value={aiSummary.terminal_event} onChange={(event) => setAiSummary((current) => ({ ...current, terminal_event: event.target.value as "done" | "error" }))}><option value="done">done</option><option value="error">error</option></select></label>
        <label>Terminal 耗时（ms）<input required disabled={submitting} type="number" min="0" max="120000" step="1" value={aiSummary.terminal_event_ms} onChange={(event) => setAiSummary((current) => ({ ...current, terminal_event_ms: event.target.value }))} /></label>
        <label>Tool 事件数<input required disabled={submitting} type="number" min="0" max="100000" step="1" value={aiSummary.tool_event_count} onChange={(event) => setAiSummary((current) => ({ ...current, tool_event_count: event.target.value }))} /></label>
        <label>Retry 事件数<input required disabled={submitting} type="number" min="0" max="100000" step="1" value={aiSummary.retry_event_count} onChange={(event) => setAiSummary((current) => ({ ...current, retry_event_count: event.target.value }))} /></label>
        <label className="acceptance-ai-checkbox"><input required disabled={submitting} type="checkbox" checked={aiSummary.conversation_persisted} onChange={(event) => setAiSummary((current) => ({ ...current, conversation_persisted: event.target.checked }))} /><span>会话列表和消息均已确认持久化</span></label>
        <label className="acceptance-ai-checkbox"><input required disabled={submitting} type="checkbox" checked={aiSummary.provider_or_key_input_not_required === true} onChange={(event) => setAiSummary((current) => ({ ...current, provider_or_key_input_not_required: event.target.checked }))} /><span>页面未要求用户选择 Provider、Model 或填写 API key</span></label>
      </div></section> : null}
      {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
      <div className="acceptance-form-actions"><button type="button" className="button-quiet" disabled={submitting} onClick={() => setEditing(false)}>取消</button><button type="submit" className="acceptance-primary" disabled={submitting}>{submitting ? "保存中…" : "保存人工复核"}</button></div>
    </form>}
  </article>;
}

export function AcceptanceBatchesPage({ batches = [], runs, loading = false, refreshing = false, error, onRetry, onCreate, onUpdateTrack }: AcceptanceBatchesPageProps) {
  const [creating, setCreating] = useState(false);
  const [selectedId, setSelectedId] = useState("");
  const selected = batches.find((batch) => batch.batch_id === selectedId) || batches[0];
  const automatedTracks = selected?.tracks.filter((track) => track.kind === "AUTOMATED") || [];
  const manualTracks = selected?.tracks.filter((track) => track.kind === "MANUAL") || [];
  const completedManualCount = manualTracks.filter((track) => completedManualStatuses.has(track.status)).length;
  const nextManualTrack = manualTracks.find((track) => !completedManualStatuses.has(track.status) && track.allowed_statuses.length > 0);
  const linkedAutomatedCount = automatedTracks.filter((track) => track.status !== "NOT_LINKED" && track.status !== "INVALIDATED").length;

  return <section id="acceptance-materials" className="acceptance-page acceptance-evidence-panel">
    <div className="section-heading acceptance-page-heading"><div><span className="eyebrow">CONTROLLED EVIDENCE</span><h2>人工验收材料</h2><p>只在正式验收或补充外部材料时使用；自动检查结果仍以运行历史为准。</p></div></div>
    {loading && !batches.length ? <LoadingState message="正在读取人工验收材料…" /> : error && !batches.length ? <ErrorState message="人工验收材料读取失败。" onRetry={onRetry} /> : !batches.length ? <div className="acceptance-materials-empty"><EmptyState message="尚未建立人工验收材料组。" /><button type="button" className="button-quiet" onClick={() => setCreating(true)}>新建材料组</button>{creating ? <CreateBatchForm onCreate={onCreate} onCancel={() => setCreating(false)} onCreated={(batch) => { setSelectedId(batch.batch_id); setCreating(false); }} /> : null}</div> : <details className="acceptance-materials-workspace">
      <summary>
        <span><strong>{selected.label}</strong><small>{completedManualCount}/{manualTracks.length} 项人工材料完成{nextManualTrack ? ` · 下一项：${nextManualTrack.title}` : ""}</small></span>
        <StatusTag status={selected.status} batch />
      </summary>
      <div className="acceptance-materials-body">
        {refreshing ? <div className="query-stale-warning" role="status">人工验收材料正在刷新，以下仍为上一次已读取结果。</div> : error ? <div className="query-stale-warning" role="status">人工验收材料刷新失败，以下仍为上一次已读取结果。{onRetry ? <button type="button" className="button-quiet" onClick={onRetry}>重新读取</button> : null}</div> : null}
        <div className="acceptance-selector"><label>当前材料组<select value={selected.batch_id} onChange={(event) => setSelectedId(event.target.value)}>{batches.map((batch) => <option key={batch.batch_id} value={batch.batch_id}>{batch.label} · {batchLabels[batch.status] || batch.status}</option>)}</select></label><button type="button" className="button-quiet" onClick={() => setCreating(true)}>新建材料组</button></div>
        {creating ? <CreateBatchForm onCreate={onCreate} onCancel={() => setCreating(false)} onCreated={(batch) => { setSelectedId(batch.batch_id); setCreating(false); }} /> : null}
        {selected.read_only ? <div className="query-stale-warning" role="status">这是历史材料组，仅供追溯，不能关联新记录或修改人工结论。</div> : null}
        {selected.has_exceptions ? <div className="query-stale-warning" role="status">本材料组包含已登记的风险例外；材料齐备仍不代表完整 PASS，最终结论必须由所有者复核。</div> : null}
        <div className={`acceptance-boundary status-${selected.status.toLowerCase()}`}>{selected.status === "READY_FOR_OWNER_REVIEW" ? <CheckCircle2 size={18} /> : selected.status === "BLOCKED" ? <AlertTriangle size={18} /> : <ClipboardCheck size={18} />}<div><strong>{batchLabels[selected.status] || selected.status}</strong><p>{selected.status === "READY_FOR_OWNER_REVIEW" ? "材料已准备好，可以提交所有者复核。" : nextManualTrack ? `下一项需要补充：${nextManualTrack.title}。` : "查看尚未完成的人工材料。"}</p></div></div>
        <AcceptanceProgress batch={selected} />
        <div className="acceptance-meta"><div><span>测试设备</span><strong>{selected.device_alias}</strong></div><div><span>Revit 测试模型副本</span><strong>{selected.test_model_alias}</strong></div>{selected.environment_profile ? <><div><span>软件版本</span><strong>Revit {selected.environment_profile.revit_version} · Executor {selected.environment_profile.executor_version}</strong></div><div><span>授权状态</span><strong>{authorizationLabels[selected.environment_profile.authorization_state] || selected.environment_profile.authorization_state}</strong></div></> : null}</div>
        <details className="acceptance-disclosure acceptance-batch-disclosure"><summary>材料组技术信息</summary><dl className="acceptance-review-summary acceptance-technical-summary"><div><dt>正式契约</dt><dd className="monospace">{selected.contract_id}</dd></div><div><dt>授权指纹</dt><dd className="monospace">{maskedFingerprint(selected.authorization_reference_fingerprint)}</dd></div><div><dt>授权窗口（UTC）</dt><dd>{formatUtc(selected.authorized_from_utc)} → {formatUtc(selected.authorized_until_utc)}</dd></div>{selected.environment_profile ? <div><dt>最后在线（UTC）</dt><dd>{formatUtc(selected.environment_profile.last_online_at_utc)}</dd></div> : null}</dl>{!selected.environment_profile ? <p className="acceptance-field-note">该历史材料组未登记脱敏环境档案。</p> : null}</details>
        <details className="acceptance-automated-evidence"><summary>自动检查证据 {linkedAutomatedCount}/{automatedTracks.length} 已关联</summary><p>仅在正式材料需要指定运行证据时展开；日常查看和执行仍在“检查场景”与“运行历史”完成。</p><div className="acceptance-track-grid">{automatedTracks.map((track) => <AutomatedTrackCard key={track.track_id} batch={selected} track={track} runs={runs} onUpdate={onUpdateTrack} />)}</div></details>
        <section className="acceptance-track-group" aria-labelledby="manual-reviews-title"><div className="acceptance-group-heading"><div><h3 id="manual-reviews-title">人工复核</h3></div><span>{manualTracks.length} 项</span></div><div className="acceptance-track-grid">{manualTracks.map((track) => <ManualTrackCard key={track.track_id} batch={selected} track={track} onUpdate={onUpdateTrack} />)}</div></section>
      </div>
    </details>}
  </section>;
}
