import { AlertTriangle, CheckCircle2, LockKeyhole, RefreshCw, ShieldCheck } from "lucide-react";
import type { AuthMonitorResult, AuthMonitorStatus } from "../../api/types";
import { ErrorState } from "../../components/ErrorState";
import { LoadingState } from "../../components/LoadingState";
import { formatDateTime } from "../../constants/states";
import "./AuthenticatedMonitorStatus.css";

interface AuthenticatedMonitorStatusProps { status?: AuthMonitorStatus; loading: boolean; refreshing?: boolean; error?: unknown; onRetry: () => void; onRunMonitor?: () => void; monitorRunning?: boolean; }

const resultLabels: Record<AuthMonitorResult, string> = { Pass: "通过", Fail: "失败", "Not configured": "未配置", "Re-authentication required": "需要重新认证", "Not authorized": "未授权", "Deferred by design": "按设计延期" };
const sessionLabels: Record<AuthMonitorStatus["session_state"], string> = { NOT_CHECKED: "未检查", AUTHENTICATED: "已认证", REAUTHENTICATION_REQUIRED: "需要重新认证", NOT_AUTHORIZED: "未授权", ERROR: "读取异常" };
const nextActions: Record<AuthMonitorResult, string> = { Pass: "认证与固定文字 AI 流程已完成；需要现场验收时，请继续按该次受控证据复核。", Fail: "根据失败阶段修复后重新执行认证监测，不要连续重提请求。", "Not configured": "先为监测进程配置绝对路径 CFD_MONITOR_PROFILE_DIR 并显式启用目标；首次由本人在 headed 模式完成 SSO。", "Re-authentication required": "由本人在原测试 Profile 中重新登录，再重新执行认证监测；不要复制 Cookie 或更换账号。", "Not authorized": "先确认本轮目标访问授权，授权未就绪时不执行受保护流程。", "Deferred by design": "本轮按设计不执行该轨道；保留当前结论，不将它解释为失败或通过。" };

function boolLabel(value: boolean) { return value ? "是" : "否"; }
function checkedLabel(value: boolean, checked: boolean) { return checked ? boolLabel(value) : "未检查"; }
function passLabel(value: boolean, checked: boolean) { return checked ? value ? "通过" : "未通过" : "未检查"; }
function resultTone(status: AuthMonitorStatus) { if (status.failure_stage === "认证监测证据") return "neutral"; if (status.result === "Pass") return "success"; if (status.result === "Fail") return "error"; if (status.result === "Re-authentication required" || status.result === "Not authorized") return "warning"; return "neutral"; }
function resultLabel(status: AuthMonitorStatus) { return status.failure_stage === "认证监测证据" ? "状态未知" : resultLabels[status.result]; }
function sessionLabel(status: AuthMonitorStatus) { return status.failure_stage === "认证监测证据" ? "需要重新验证" : sessionLabels[status.session_state]; }
function nextActionLabel(status: AuthMonitorStatus) { return status.result === "Re-authentication required" && status.failure_stage === "认证监测证据" ? "点击“重新验证浏览器认证”确认当前 Session；只有重验返回 401 时才需要本人重新登录。" : nextActions[status.result]; }

export function AuthenticatedMonitorStatus({ status, loading, refreshing = false, error, onRetry, onRunMonitor, monitorRunning = false }: AuthenticatedMonitorStatusProps) {
  const hasSnapshot = Boolean(status);
  const stale = Boolean(error && hasSnapshot);
  const tone = status && !stale ? resultTone(status) : "neutral";
  const identityChecked = Boolean(status?.target_accessed && status.session_state !== "NOT_CHECKED");
  const aiRequestChecked = Boolean(status?.ai.request_sent);
  const aiPreflightChecked = Boolean(status && (status.ai.request_sent || status.ai.provider_or_key_input_required || status.result === "Pass"));
  const detailsId = "auth-monitor-details";

  return <article className={`result-panel auth-monitor-panel auth-monitor-${tone}`} aria-labelledby="auth-monitor-title">
    <div className="section-heading">
      <div><span className="eyebrow">AUTHENTICATED BROWSER TRACK</span><h2 id="auth-monitor-title">浏览器认证轨道</h2></div>
      {status ? <span className={`auth-monitor-result auth-monitor-result-${tone}`}><span className="auth-monitor-result-icon">{tone === "success" ? <CheckCircle2 size={15} /> : tone === "error" ? <AlertTriangle size={15} /> : tone === "warning" ? <LockKeyhole size={15} /> : <ShieldCheck size={15} />}</span>{stale ? `上次记录：${resultLabel(status)}` : resultLabel(status)}</span> : null}
    </div>
    <p className="auth-monitor-contract">默认只展示最近一次受保护浏览器认证结果；只有点击“重新验证浏览器认证”才会启动监测、登录或目标请求。</p>
    {loading && !hasSnapshot ? <LoadingState message="正在读取认证摘要…" /> : error && !hasSnapshot ? <ErrorState message="认证摘要读取失败。" onRetry={onRetry} /> : status ? <>
      {error ? <div className="query-stale-warning" role="status">认证摘要刷新失败，以下内容仅为上一次记录，不代表当前 Session 状态。<button type="button" className="button-quiet" onClick={onRetry}>重新读取</button></div> : null}
      {refreshing && !error ? <div className="auth-monitor-refreshing" role="status"><RefreshCw size={13} className="spin" />正在同步本机摘要…</div> : null}
      <div className="auth-monitor-summary"><strong>{stale ? "上一次认证监测" : status.result === "Not configured" ? "尚未启用认证监测" : resultLabel(status)}</strong><span>{status.redacted_summary}</span></div>
      {onRunMonitor ? <div className="auth-monitor-actions"><button type="button" className="button-quiet" disabled={monitorRunning} onClick={onRunMonitor}>{monitorRunning ? "正在重新验证…" : "重新验证浏览器认证"}</button><span>{monitorRunning ? "认证监测会复用原 Profile；如出现 SSO 页面，请本人完成登录。" : "仅在你明确点击后执行，不会因刷新页面自动访问目标。"}</span></div> : null}
      <div className="auth-monitor-grid">
        <div><span>Session</span><strong>{sessionLabel(status)}</strong></div>
        <div><span>目标访问</span><strong>{boolLabel(status.target_accessed)}</strong></div>
        <div><span>观察时间</span><strong>{formatDateTime(status.observed_at_utc)}</strong></div>
      </div>
      {status.failure_stage ? <p className="auth-monitor-failure">失败阶段：{status.failure_stage}</p> : null}
      {status.result !== "Pass" ? <p className="auth-monitor-next-action"><strong>下一步</strong><span>{nextActionLabel(status)}</span></p> : null}
      <details className="auth-monitor-details">
        <summary aria-controls={detailsId}>查看认证检查详情</summary>
          <div id={detailsId} className="auth-monitor-details-body">
           <div className="auth-monitor-detail-grid"><div><span>Profile 已配置</span><strong>{boolLabel(status.profile_configured)}</strong></div><div><span>Session</span><strong>{sessionLabel(status)}</strong></div><div><span>目标已访问</span><strong>{boolLabel(status.target_accessed)}</strong></div></div>
          <div className="auth-monitor-section"><h3>页面门禁与 Floating</h3><div className="auth-monitor-flags"><span>未登录门禁 <b>{passLabel(status.surface.unauthenticated_gate_passed, status.surface.unauthenticated_gate_checked)}</b></span><span>认证后 Floating 主界面 <b>{checkedLabel(status.surface.authenticated_floating_visible, status.surface.authenticated_floating_checked)}</b></span></div></div>
          <div className="auth-monitor-section"><h3>/api/me 脱敏判断</h3><div className="auth-monitor-flags"><span>已认证 <b>{checkedLabel(status.identity.authenticated, identityChecked)}</b></span><span>账号存在 <b>{checkedLabel(status.identity.account_present, identityChecked)}</b></span><span>设备存在 <b>{checkedLabel(status.identity.device_present, identityChecked)}</b></span></div></div>
          <div className="auth-monitor-section"><h3>固定文字 AI 流程</h3><div className="auth-monitor-flags"><span>请求已发送 <b>{checkedLabel(status.ai.request_sent, aiPreflightChecked)}</b></span><span>SSE 已开始 <b>{checkedLabel(status.ai.sse_started, aiRequestChecked)}</b></span><span>已收到正常终态 <b>{checkedLabel(status.ai.terminal_received, aiRequestChecked)}</b></span><span>未检测到工具调用 <b>{checkedLabel(!status.ai.tool_call_detected, aiRequestChecked)}</b></span><span>无需用户输入 Provider / Model / API key <b>{checkedLabel(!status.ai.provider_or_key_input_required, aiPreflightChecked)}</b></span><span>会话已恢复 <b>{checkedLabel(status.ai.conversation_restored, aiRequestChecked)}</b></span></div></div>
        </div>
      </details>
      <p className="auth-monitor-note">仅显示脱敏状态，不包含 Cookie、Token、Prompt、回复、conversation ID 或 API key。</p>
    </> : <div className="auth-monitor-empty" role="status">暂无认证摘要。</div>}
  </article>;
}
