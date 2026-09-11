import type {
  AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue,
} from "../api";

interface AuthenticatedBrowserStatusProps {
  status: AuthenticatedBrowserStatusValue | null;
  stale: boolean;
}

type LoginPresentation = { label: string; tone: "healthy" | "attention" | "unknown" };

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

function loginSummary(status: AuthenticatedBrowserStatusValue, presentation: LoginPresentation): string {
  if (presentation.label === "登录认证正常") return "已检测到可用的 SSO 登录认证。";
  if (presentation.label === "需要重新认证") return "当前登录状态已失效，请重新完成 SSO 认证。";
  if (presentation.label === "未配置") return "尚未配置可用的认证监测。";
  if (presentation.label === "未检查") return "当前没有可验证的登录认证结果。";
  return status.result === "Fail" ? "最近一次 SSO 登录认证未通过。" : "当前无法确认登录认证状态。";
}

export function AuthenticatedBrowserStatus({ status, stale }: AuthenticatedBrowserStatusProps) {
  if (!status) {
    return (
      <section className="auth-browser-panel auth-browser-panel--unknown" aria-labelledby="auth-browser-title">
        <div className="auth-browser-heading">
          <div><p className="eyebrow">认证浏览器轨道</p><h2 id="auth-browser-title">SSO 登录认证</h2></div>
          <span className="auth-browser-result auth-browser-result--unknown">状态未知</span>
        </div>
      <p className="auth-browser-summary">尚未获得可公开的登录认证结果。</p>
      </section>
    );
  }

  const presentation = loginPresentation(status);
  const visibleLabel = stale ? `上次记录：${presentation.label}` : presentation.label;

  return (
    <section className={`auth-browser-panel auth-browser-panel--${stale ? "unknown" : presentation.tone}`} aria-labelledby="auth-browser-title">
      <div className="auth-browser-heading">
        <div><p className="eyebrow">认证浏览器轨道</p><h2 id="auth-browser-title">SSO 登录认证</h2></div>
        <span className={`auth-browser-result auth-browser-result--${stale ? "unknown" : presentation.tone}`}>{visibleLabel}</span>
      </div>
      <p className="auth-browser-summary">{loginSummary(status, presentation)}</p>
    </section>
  );
}
