import type {
  AuthenticatedBrowserResult,
  AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue,
} from "../api";
import { formatDateTime } from "../statusPresentation";

interface AuthenticatedBrowserStatusProps {
  status: AuthenticatedBrowserStatusValue | null;
  stale: boolean;
}

const RESULT_PRESENTATION: Record<AuthenticatedBrowserResult, { label: string; tone: string }> = {
  Pass: { label: "通过", tone: "healthy" },
  Fail: { label: "失败", tone: "attention" },
  "Not configured": { label: "未配置", tone: "unknown" },
  "Re-authentication required": { label: "需要重新认证", tone: "attention" },
  "Not authorized": { label: "未授权", tone: "attention" },
  "Deferred by design": { label: "按设计暂缓", tone: "unknown" },
};

const SESSION_LABELS: Record<AuthenticatedBrowserStatusValue["session_state"], string> = {
  NOT_CHECKED: "未检查",
  AUTHENTICATED: "已认证",
  REAUTHENTICATION_REQUIRED: "需要重新认证",
  NOT_AUTHORIZED: "未授权",
  ERROR: "读取异常",
};

function yesOrNo(value: boolean): string {
  return value ? "是" : "否";
}

function checkedValue(value: boolean, checked: boolean): string {
  return checked ? yesOrNo(value) : "未检查";
}

function passValue(value: boolean, checked: boolean): string {
  return checked ? value ? "通过" : "未通过" : "未检查";
}

function EvidenceFact({ label, value }: { label: string; value: string }) {
  return <div><dt>{label}</dt><dd>{value}</dd></div>;
}

export function AuthenticatedBrowserStatus({ status, stale }: AuthenticatedBrowserStatusProps) {
  if (!status) {
    return (
      <section className="auth-browser-panel auth-browser-panel--unknown" aria-labelledby="auth-browser-title">
        <div className="auth-browser-heading">
          <div><p className="eyebrow">认证浏览器轨道</p><h2 id="auth-browser-title">SSO 与固定文字 AI</h2></div>
          <span className="auth-browser-result auth-browser-result--unknown">状态未知</span>
        </div>
      <p className="auth-browser-summary">尚未获得可公开的认证监测脱敏摘要。认证浏览器轨道独立展示，不计入七项固定检查总状态。</p>
      </section>
    );
  }

  const result = RESULT_PRESENTATION[status.result];
  const visibleLabel = stale ? `上次记录：${result.label}` : result.label;
  const identityChecked = status.target_accessed && status.session_state !== "NOT_CHECKED";
  const aiRequestChecked = status.ai.request_sent;
  const aiPreflightChecked = status.ai.request_sent ||
    status.ai.provider_or_key_input_required ||
    status.result === "Pass";

  return (
    <section className={`auth-browser-panel auth-browser-panel--${stale ? "unknown" : result.tone}`} aria-labelledby="auth-browser-title">
      <div className="auth-browser-heading">
        <div><p className="eyebrow">认证浏览器轨道</p><h2 id="auth-browser-title">SSO 与固定文字 AI</h2></div>
        <span className={`auth-browser-result auth-browser-result--${stale ? "unknown" : result.tone}`}>{visibleLabel}</span>
      </div>
      <p className="auth-browser-summary">{status.summary} 认证浏览器轨道独立展示，不计入七项固定检查总状态。</p>
      <details className="auth-browser-details">
        <summary>查看 SSO 与固定文字 AI 详情</summary>
        <div className="auth-browser-details-body">
          <dl className="auth-browser-primary-facts">
            <EvidenceFact label="持久 Profile 已配置" value={yesOrNo(status.profile_configured)} />
            <EvidenceFact label="Session" value={SESSION_LABELS[status.session_state]} />
            <EvidenceFact label="目标已访问" value={yesOrNo(status.target_accessed)} />
            <EvidenceFact label="观察时间" value={formatDateTime(status.observed_at_utc)} />
          </dl>

          <div className="auth-browser-evidence-groups">
            <section aria-labelledby="auth-surface-title">
              <h3 id="auth-surface-title">页面门禁与 Floating</h3>
              <dl className="auth-browser-flags">
                <EvidenceFact label="未登录门禁" value={passValue(status.surface.unauthenticated_gate_passed, status.surface.unauthenticated_gate_checked)} />
                <EvidenceFact label="认证后 Floating 主界面" value={checkedValue(status.surface.authenticated_floating_visible, status.surface.authenticated_floating_checked)} />
              </dl>
            </section>
            <section aria-labelledby="auth-identity-title">
              <h3 id="auth-identity-title">/api/me 脱敏判断</h3>
              <dl className="auth-browser-flags">
                <EvidenceFact label="已认证" value={checkedValue(status.identity.authenticated, identityChecked)} />
                <EvidenceFact label="账号存在" value={checkedValue(status.identity.account_present, identityChecked)} />
                <EvidenceFact label="设备存在" value={checkedValue(status.identity.device_present, identityChecked)} />
              </dl>
            </section>
            <section aria-labelledby="auth-ai-title">
              <h3 id="auth-ai-title">固定文字 AI 流程</h3>
              <dl className="auth-browser-flags">
                <EvidenceFact label="请求已发送" value={checkedValue(status.ai.request_sent, aiPreflightChecked)} />
                <EvidenceFact label="SSE 已开始" value={checkedValue(status.ai.sse_started, aiRequestChecked)} />
                <EvidenceFact label="已收到正常终态" value={checkedValue(status.ai.terminal_received, aiRequestChecked)} />
                <EvidenceFact label="工具调用" value={aiRequestChecked ? status.ai.tool_call_detected ? "已检测到" : "未检测到" : "未检查"} />
                <EvidenceFact label="Provider / Model / API key 输入" value={aiPreflightChecked ? status.ai.provider_or_key_input_required ? "出现要求" : "无需输入" : "未检查"} />
                <EvidenceFact label="会话已恢复" value={checkedValue(status.ai.conversation_restored, aiRequestChecked)} />
              </dl>
            </section>
          </div>

          {status.failure_stage ? <p className="auth-browser-failure">首个失败阶段：{status.failure_stage}</p> : null}
          <p className="auth-browser-boundary">这里只显示固定结果和脱敏布尔证据，不显示 Cookie、Token、Prompt、回复、会话标识或 API key。</p>
        </div>
      </details>
    </section>
  );
}
