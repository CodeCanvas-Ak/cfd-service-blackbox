import type { AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue, PublicState } from "../api";
import { formatDateTime, STATE_PRESENTATION } from "../statusPresentation";

interface AuthenticatedBrowserStatusProps {
  status: AuthenticatedBrowserStatusValue | null;
  stale: boolean;
}

type LoginPresentation = { label: string; tone: "healthy" | "attention" | "unknown" };

function loginState(status: AuthenticatedBrowserStatusValue): PublicState {
  const presentation = loginPresentation(status);
  return presentation.tone === "healthy" ? "HEALTHY" : presentation.tone === "attention" ? "ATTENTION" : "UNKNOWN";
}

function authenticationSummary(status: AuthenticatedBrowserStatusValue): string {
  if (loginState(status) === "HEALTHY" && status.result === "Fail") {
    return `登录状态正常，但“${status.failure_stage || "后续认证浏览器检查"}”仍需要关注。`;
  }
  return status.summary;
}

export function AuthenticationHistory({ status, stale }: AuthenticatedBrowserStatusProps) {
  const presentation = status ? loginPresentation(status) : { label: "未检查", tone: "unknown" };
  const state: PublicState = stale || !status ? "UNKNOWN" : loginState(status);
  return <div className="authentication-summary">
    <div>
      <strong>SSO 登录认证</strong>
      <p>{status ? authenticationSummary(status) : "尚未获得认证浏览器监测结果。"}</p>
    </div>
    <div className="authentication-summary-meta">
      <span>{formatDateTime(status?.observed_at_utc)}</span>
      <span className={`state-mark state-mark--${STATE_PRESENTATION[state].tone}`}>{stale ? "状态未知" : presentation.label}</span>
    </div>
  </div>;
}

function loginPresentation(status: AuthenticatedBrowserStatusValue): LoginPresentation {
  if (status.result === "Not configured") return { label: "未配置", tone: "unknown" };
  if (status.session_state === "AUTHENTICATED" && status.identity.authenticated) return { label: "登录认证正常", tone: "healthy" };
  if (status.result === "Fail") return { label: "登录认证失败", tone: "attention" };
  if (status.result === "Re-authentication required" || status.session_state === "REAUTHENTICATION_REQUIRED") {
    return { label: "需要重新认证", tone: "attention" };
  }
  if (status.result === "Not authorized" || status.session_state === "NOT_AUTHORIZED") return { label: "未授权", tone: "attention" };
  if (status.session_state === "ERROR") return { label: "登录认证失败", tone: "attention" };
  if (status.result === "Deferred by design") return { label: "按设计暂缓", tone: "unknown" };
  if (status.session_state === "NOT_CHECKED") return { label: "未检查", tone: "unknown" };
  return { label: "登录认证失败", tone: "attention" };
}

export function AuthenticatedBrowserStatus({ status, stale }: AuthenticatedBrowserStatusProps) {
  return <AuthenticationHistory status={status} stale={stale} />;
}
