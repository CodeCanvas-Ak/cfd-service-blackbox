import { useState } from "react";
import { AlertTriangle, CheckCircle2, ClipboardCheck, LockKeyhole } from "lucide-react";
import type { AcceptanceAttributionCategory, AcceptanceBatch, AcceptanceBatchCreateRequest, AcceptanceManualStatus, AcceptanceTrack, AcceptanceTrackUpdateRequest, BlackboxRun } from "../../api/types";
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

const tracks = [
  { id: "foundation", title: "Foundation 自动化", kind: "AUTOMATED" },
  { id: "executor", title: "Executor / Registry 自动化", kind: "AUTOMATED" },
  { id: "command", title: "固定只读 Command 自动化", kind: "AUTOMATED" },
  { id: "sse", title: "SSE 安全负例自动化", kind: "AUTOMATED" },
  { id: "client_revit", title: "客户端安装与 Revit 人工验收", kind: "MANUAL" },
  { id: "command_oracle", title: "Command 人工 Oracle", kind: "MANUAL" },
  { id: "websocket_recovery", title: "WebSocket 恢复", kind: "MANUAL" },
  { id: "multi_device", title: "多设备", kind: "MANUAL" },
  { id: "exit_restart", title: "退出与重启", kind: "MANUAL" },
] as const;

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
};

const attributionOptions: ReadonlyArray<{ value: AcceptanceAttributionCategory; label: string }> = [
  { value: "TARGET_SERVICE", label: "目标服务" },
  { value: "ENVIRONMENT", label: "环境" },
  { value: "EXECUTOR", label: "Executor" },
  { value: "CONTRACT", label: "契约" },
  { value: "RUNNER", label: "Runner" },
  { value: "EVIDENCE", label: "证据层" },
];

const emptyCreate = { label: "", device_alias: "", test_model_alias: "", authorization_reference: "", authorized_from_utc: "", authorized_until_utc: "", revit_version: "", executor_version: "", authorization_state: "NOT_VERIFIED" as const, last_online_at_utc: "" };

function utcIso(value: string) {
  return `${value.length === 16 ? `${value}:00` : value}Z`;
}

function formatUtc(value: string | null | undefined) {
  return value ? value.replace("T", " ").replace(/\.\d+Z$/, "Z") : "—";
}

function message(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function StatusTag({ status, batch = false }: { status: string; batch?: boolean }) {
  const label = batch ? batchLabels[status] || status : trackLabels[status] || status;
  return <span className={`acceptance-status status-${status.toLowerCase()}`}>{label}</span>;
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
    <div className="acceptance-form-heading"><div><h3>新建验收批次</h3><p>完整授权引用仅随本次请求提交；服务端只返回脱敏指纹。</p></div></div>
    <div className="acceptance-form-grid">
      <label>批次名称<input required maxLength={80} value={draft.label} onChange={(event) => set("label", event.target.value)} /></label>
      <label>设备别名<input required pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={draft.device_alias} onChange={(event) => set("device_alias", event.target.value)} /></label>
      <label>测试模型别名<input required pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={draft.test_model_alias} onChange={(event) => set("test_model_alias", event.target.value)} /></label>
      <label>授权引用<input required type="password" autoComplete="off" maxLength={256} value={draft.authorization_reference} onChange={(event) => set("authorization_reference", event.target.value)} /></label>
      <label>授权生效时间（UTC）<input required type="datetime-local" step="1" value={draft.authorized_from_utc} onChange={(event) => set("authorized_from_utc", event.target.value)} /></label>
      <label>授权失效时间（UTC）<input required type="datetime-local" step="1" value={draft.authorized_until_utc} onChange={(event) => set("authorized_until_utc", event.target.value)} /></label>
      <label>Revit 版本<input required pattern="[A-Za-z0-9][A-Za-z0-9._+-]{0,31}" placeholder="2019" value={draft.revit_version} onChange={(event) => set("revit_version", event.target.value)} /></label>
      <label>Executor 版本<input required pattern="[A-Za-z0-9][A-Za-z0-9._+-]{0,31}" placeholder="2.0.3" value={draft.executor_version} onChange={(event) => set("executor_version", event.target.value)} /></label>
      <label>授权状态<select value={draft.authorization_state} onChange={(event) => set("authorization_state", event.target.value)}><option value="AUTHORIZED">已授权</option><option value="EXPIRED">已过期</option><option value="REVOKED">已撤销</option><option value="NOT_VERIFIED">未核验</option></select></label>
      <label>最后在线时间（UTC）<input required type="datetime-local" step="1" value={draft.last_online_at_utc} onChange={(event) => set("last_online_at_utc", event.target.value)} /></label>
    </div>
    {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
    <div className="acceptance-form-actions"><button type="button" className="button-quiet" disabled={submitting} onClick={onCancel}>取消</button><button type="submit" className="acceptance-primary" disabled={submitting}>{submitting ? "创建中…" : "创建批次"}</button></div>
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

function AutomatedTrackCard({ batch, title, track, runs, onUpdate }: { batch: AcceptanceBatch; title: string; track?: AcceptanceTrack; runs: BlackboxRun[]; onUpdate: AcceptanceBatchesPageProps["onUpdateTrack"] }) {
  const candidates = runs.filter((run) => isEligibleAutomatedRun(run, batch, track?.scenario_id));
  const [runId, setRunId] = useState("");
  const [attribution, setAttribution] = useState<AcceptanceAttributionCategory | "">("");
  const [defect, setDefect] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = async () => {
    if (!track || !runId) return;
    setError(null); setSubmitting(true);
    try { await onUpdate(batch.batch_id, track.track_id, { run_id: runId, ...(attribution ? { attribution_category: attribution } : {}), ...(defect ? { internal_defect_reference: defect } : {}) }); }
    catch (cause) { setError(message(cause, "运行关联失败。")); }
    finally { setSubmitting(false); }
  };
  return <article className="acceptance-track-card" data-testid="acceptance-track" data-track-kind="AUTOMATED" data-track-id={track?.track_id || "missing"}>
    <div className="acceptance-track-heading"><div><span className="acceptance-track-kind">自动轨道</span><h3>{title}</h3><small className="monospace">{track?.scenario_id || "API 未返回固定场景"}</small></div><StatusTag status={track?.status || "MISSING"} /></div>
    <p className="acceptance-track-current">{track?.run_id ? `已关联 run_id ${track.run_id}` : "尚未关联运行证据"}</p>
    <div className="acceptance-link-controls"><label>可关联运行<select value={runId} onChange={(event) => setRunId(event.target.value)}><option value="">请选择同场景终态且证据已校验的运行</option>{candidates.map((run) => <option key={run.run_id} value={run.run_id}>{formatDateTime(run.started_at_utc)} · {getStateLabel(run.state)} · {run.run_id}</option>)}</select></label><button type="button" className="button-quiet" disabled={!runId || submitting} onClick={() => void submit()}>{submitting ? "关联中…" : "关联运行"}</button></div>
    <div className="acceptance-attribution-controls"><label>问题归因（可选）<select value={attribution} onChange={(event) => { setAttribution(event.target.value as AcceptanceAttributionCategory | ""); if (!event.target.value) setDefect(""); }}><option value="">未归因</option>{attributionOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label><label>内部缺陷引用（可选）<input disabled={!attribution} pattern="internal-defect:[A-Za-z0-9][A-Za-z0-9._-]{0,63}" placeholder="internal-defect:CFD-123" value={defect} onChange={(event) => setDefect(event.target.value)} /></label></div>
    {!candidates.length ? <p className="acceptance-field-note">当前历史中没有可关联的已校验运行。</p> : null}
    {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
  </article>;
}

function ManualTrackCard({ batchId, title, track, onUpdate }: { batchId: string; title: string; track?: AcceptanceTrack; onUpdate: AcceptanceBatchesPageProps["onUpdateTrack"] }) {
  const [editing, setEditing] = useState(false);
  const [status, setStatus] = useState<AcceptanceManualStatus>("PASSED");
  const [reviewer, setReviewer] = useState("");
  const [evidence, setEvidence] = useState("");
  const [observed, setObserved] = useState("");
  const [attribution, setAttribution] = useState<AcceptanceAttributionCategory | "">("");
  const [defect, setDefect] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const begin = () => { setStatus((track?.status === "FAILED" || track?.status === "BLOCKED" || track?.status === "INCONCLUSIVE" ? track.status : "PASSED") as AcceptanceManualStatus); setReviewer(track?.reviewer_alias || ""); setEvidence(track?.evidence_reference || ""); setObserved(track?.observed_at_utc?.slice(0, 19) || ""); setAttribution(track?.attribution_category || ""); setDefect(track?.internal_defect_reference || ""); setError(null); setEditing(true); };
  const submit = async (event: React.FormEvent) => {
    event.preventDefault(); if (!track) return;
    setError(null); setSubmitting(true);
    try { await onUpdate(batchId, track.track_id, { status, reviewer_alias: reviewer, evidence_reference: evidence, observed_at_utc: utcIso(observed), ...(attribution ? { attribution_category: attribution } : {}), ...(defect ? { internal_defect_reference: defect } : {}) }); setEditing(false); }
    catch (cause) { setError(message(cause, "人工复核保存失败。")); }
    finally { setSubmitting(false); }
  };
  return <article className="acceptance-track-card" data-testid="acceptance-track" data-track-kind="MANUAL" data-track-id={track?.track_id || "missing"}>
    <div className="acceptance-track-heading"><div><span className="acceptance-track-kind">人工轨道</span><h3>{title}</h3></div><StatusTag status={track?.status || "MISSING"} /></div>
    {!editing ? <><dl className="acceptance-review-summary"><div><dt>复核人</dt><dd>{track?.reviewer_alias || "—"}</dd></div><div><dt>受控证据</dt><dd>{track?.evidence_reference || "—"}</dd></div><div><dt>观察时间（UTC）</dt><dd>{formatUtc(track?.observed_at_utc)}</dd></div><div><dt>问题归因</dt><dd>{attributionOptions.find((option) => option.value === track?.attribution_category)?.label || "—"}</dd></div><div><dt>内部缺陷</dt><dd>{track?.internal_defect_reference || "—"}</dd></div></dl><button type="button" className="button-quiet" disabled={!track} onClick={begin}>填写人工复核</button></> : <form className="acceptance-manual-form" onSubmit={submit}>
      <label>人工结论<select value={status} onChange={(event) => setStatus(event.target.value as AcceptanceManualStatus)}><option value="PASSED">通过</option><option value="FAILED">未通过</option><option value="BLOCKED">暂不可验收</option><option value="INCONCLUSIVE">待确认</option></select></label>
      <label>复核人别名<input required pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,63}" value={reviewer} onChange={(event) => setReviewer(event.target.value)} /></label>
      <label>受控证据引用<input required pattern="controlled-evidence:[A-Za-z0-9][A-Za-z0-9._-]{0,95}" placeholder="controlled-evidence:oracle-001" value={evidence} onChange={(event) => setEvidence(event.target.value)} /></label>
      <label>观察时间（UTC）<input required type="datetime-local" step="1" value={observed} onChange={(event) => setObserved(event.target.value)} /></label>
      <label>问题归因（可选）<select value={attribution} onChange={(event) => { setAttribution(event.target.value as AcceptanceAttributionCategory | ""); if (!event.target.value) setDefect(""); }}><option value="">未归因</option>{attributionOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}</select></label>
      <label>内部缺陷引用（可选）<input disabled={!attribution} pattern="internal-defect:[A-Za-z0-9][A-Za-z0-9._-]{0,63}" placeholder="internal-defect:CFD-123" value={defect} onChange={(event) => setDefect(event.target.value)} /></label>
      {error ? <p className="acceptance-form-error" role="alert">{error}</p> : null}
      <div className="acceptance-form-actions"><button type="button" className="button-quiet" disabled={submitting} onClick={() => setEditing(false)}>取消</button><button type="submit" className="acceptance-primary" disabled={submitting}>{submitting ? "保存中…" : "保存人工复核"}</button></div>
    </form>}
  </article>;
}

export function AcceptanceBatchesPage({ batches = [], runs, loading = false, refreshing = false, error, onRetry, onCreate, onUpdateTrack }: AcceptanceBatchesPageProps) {
  const [creating, setCreating] = useState(false);
  const [selectedId, setSelectedId] = useState("");
  const selected = batches.find((batch) => batch.batch_id === selectedId) || batches[0];
  return <section id="acceptance" className="acceptance-page">
    <div className="section-heading section-heading-spaced acceptance-page-heading"><div><span className="eyebrow">ACCEPTANCE BATCH</span><h2>验收批次</h2><p>把自动化证据和独立人工轨道汇总到同一个受控批次中。</p></div><button type="button" className="acceptance-primary" onClick={() => setCreating(true)}>新建验收批次</button></div>
    {creating ? <CreateBatchForm onCreate={onCreate} onCancel={() => setCreating(false)} onCreated={(batch) => { setSelectedId(batch.batch_id); setCreating(false); }} /> : null}
    {loading && !batches.length ? <LoadingState message="正在读取验收批次…" /> : error && !batches.length ? <ErrorState message="验收批次读取失败。" onRetry={onRetry} /> : !batches.length ? <EmptyState message="尚未创建验收批次。新建后才能关联自动化运行与人工复核证据。" /> : <>
      {refreshing ? <div className="query-stale-warning" role="status">验收批次正在刷新，以下仍为上一次已读取结果。</div> : error ? <div className="query-stale-warning" role="status">验收批次刷新失败，以下仍为上一次已读取结果。{onRetry ? <button type="button" className="button-quiet" onClick={onRetry}>重新读取</button> : null}</div> : null}
      <div className="acceptance-selector"><label>当前批次<select value={selected?.batch_id} onChange={(event) => setSelectedId(event.target.value)}>{batches.map((batch) => <option key={batch.batch_id} value={batch.batch_id}>{batch.label} · {batchLabels[batch.status] || batch.status}</option>)}</select></label><StatusTag status={selected.status} batch /></div>
      <div className={`acceptance-boundary status-${selected.status.toLowerCase()}`}>{selected.status === "READY_FOR_OWNER_REVIEW" ? <CheckCircle2 size={18} /> : selected.status === "BLOCKED" ? <AlertTriangle size={18} /> : <ClipboardCheck size={18} />}<div><strong>{batchLabels[selected.status] || selected.status}</strong><p>{selected.status === "READY_FOR_OWNER_REVIEW" ? "九条固定轨道已形成复核材料，但仍不是整体 PASS，也不构成切流授权。" : "批次状态只汇总证据准备度；整体 PASS 与切流授权仍由所有者独立决定。"}</p></div></div>
      <div className="acceptance-meta"><div><span>设备别名</span><strong>{selected.device_alias}</strong></div><div><span>测试模型</span><strong>{selected.test_model_alias}</strong></div><div><span>授权指纹</span><strong className="monospace">{selected.authorization_reference_fingerprint}</strong></div><div><span>授权窗口（UTC）</span><strong>{formatUtc(selected.authorized_from_utc)} → {formatUtc(selected.authorized_until_utc)}</strong></div></div>
      {selected.environment_profile ? <div className="acceptance-environment-profile"><div><span>Revit / Executor</span><strong>{selected.environment_profile.revit_version} / {selected.environment_profile.executor_version}</strong></div><div><span>授权状态</span><strong>{selected.environment_profile.authorization_state}</strong></div><div><span>最后在线（UTC）</span><strong>{formatUtc(selected.environment_profile.last_online_at_utc)}</strong></div></div> : <p className="acceptance-field-note">该批次由旧版客户端创建，未登记脱敏环境档案。</p>}
      <div className="acceptance-track-grid">{tracks.map((definition) => { const track = selected.tracks.find((item) => item.track_id === definition.id); return definition.kind === "AUTOMATED" ? <AutomatedTrackCard key={definition.id} batch={selected} title={definition.title} track={track} runs={runs} onUpdate={onUpdateTrack} /> : <ManualTrackCard key={definition.id} batchId={selected.batch_id} title={definition.title} track={track} onUpdate={onUpdateTrack} />; })}</div>
      <p className="acceptance-final-note"><LockKeyhole size={14} />READY_FOR_OWNER_REVIEW 只表示材料齐备待复核，不是完整业务 PASS，也不是正式服务器切流授权。</p>
    </>}
  </section>;
}
