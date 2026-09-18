import { useEffect, useRef } from "react";
import { X } from "lucide-react";
import type { AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue, PublicState } from "../api";
import { formatDateTime, STATE_PRESENTATION } from "../statusPresentation";
import { StateMark } from "./StateMark";

interface AuthenticatedBrowserStatusProps {
  status: AuthenticatedBrowserStatusValue | null;
  stale: boolean;
}

type LoginPresentation = { label: string; tone: "healthy" | "attention" | "unknown" };

export function loginState(status: AuthenticatedBrowserStatusValue): PublicState {
  const presentation = loginPresentation(status);
  return presentation.tone === "healthy" ? "HEALTHY" : presentation.tone === "attention" ? "ATTENTION" : "UNKNOWN";
}

export function authenticationSummary(status: AuthenticatedBrowserStatusValue): string {
  if (loginState(status) === "HEALTHY") {
    if (status.result === "Fail" || status.failure_stage) return "SSO 登录身份已确认；固定文字 AI 会话探测需关注。";
    return "SSO 登录身份已确认，固定文字 AI 会话探测通过。";
  }
  if (status.result === "Re-authentication required" || status.session_state === "REAUTHENTICATION_REQUIRED") {
    return "登录会话需要重新认证，当前不能确认受保护入口已可用。";
  }
  if (status.result === "Not authorized" || status.session_state === "NOT_AUTHORIZED") {
    return "当前登录身份无权访问受保护入口。";
  }
  if (status.result === "Fail" || status.session_state === "ERROR") return "SSO 登录认证未通过。";
  return "尚未获得可确认的 SSO 登录认证结果。";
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

export function loginPresentation(status: AuthenticatedBrowserStatusValue): LoginPresentation {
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

interface AuthenticationDetailDialogProps extends AuthenticatedBrowserStatusProps {
  onClose: () => void;
}

function factState(value: boolean, status: AuthenticatedBrowserStatusValue | null): PublicState {
  if (value) return "HEALTHY";
  return status && loginState(status) !== "UNKNOWN" ? "ATTENTION" : "UNKNOWN";
}

export function AuthenticationDetailDialog({ status, stale, onClose }: AuthenticationDetailDialogProps) {
  const closeButton = useRef<HTMLButtonElement>(null);
  const state: PublicState = stale || !status ? "UNKNOWN" : loginState(status);
  const presentation = status ? loginPresentation(status) : { label: "未检查", tone: "unknown" };

  useEffect(() => {
    const previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    closeButton.current?.focus();
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") onClose();
    };
    document.body.classList.add("dialog-open");
    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.body.classList.remove("dialog-open");
      document.removeEventListener("keydown", onKeyDown);
      previousFocus?.focus();
    };
  }, [onClose]);

  const facts = [
    {
      label: "认证环境已配置",
      passed: Boolean(status?.profile_configured),
      explanation: status?.profile_configured ? "认证监测使用的浏览器环境已就绪。" : "尚未确认认证监测使用的浏览器环境。",
    },
    {
      label: "受保护入口可访问",
      passed: Boolean(status?.target_accessed),
      explanation: status?.target_accessed ? "本次认证监测已访问受保护入口。" : "本次尚未确认受保护入口可访问。",
    },
    {
      label: "登录身份已认证",
      passed: Boolean(status?.session_state === "AUTHENTICATED" && status.identity.authenticated),
      explanation: status?.session_state === "AUTHENTICATED" && status.identity.authenticated
        ? "当前会话已识别登录身份。"
        : "当前会话尚未获得有效的登录身份。",
    },
  ];

  return (
    <div
      className="dialog-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <section aria-labelledby="authentication-detail-title" aria-modal="true" className="detail-dialog" role="dialog">
        <header className="dialog-header">
          <div>
            <p className="eyebrow">检查详情</p>
            <h2 id="authentication-detail-title">SSO 登录认证</h2>
            <p className="check-description">确认受保护入口可访问、登录身份有效，并验证固定文字 AI 会话链路。</p>
          </div>
          <button ref={closeButton} className="icon-button" type="button" onClick={onClose} aria-label="关闭详情">
            <X aria-hidden="true" size={20} />
          </button>
        </header>

        <div className="dialog-body">
          <div className="detail-summary">
            <StateMark state={state} />
            <p>{stale ? "当前无法确认最新的登录认证状态。" : status ? authenticationSummary(status) : "尚未获得认证浏览器监测结果。"}</p>
            <dl className="detail-facts">
              <div>
                <dt>检查时间</dt>
                <dd>{formatDateTime(status?.observed_at_utc)}</dd>
              </div>
              <div>
                <dt>认证结果</dt>
                <dd>{stale ? "状态未知" : presentation.label}</dd>
              </div>
            </dl>
          </div>

          <div className="detail-steps">
            <h3>测试项与结果</h3>
            <ol>
              {facts.map((fact) => (
                <li key={fact.label}>
                  <div className="step-heading">
                    <span>{fact.label}</span>
                    <StateMark state={stale ? "UNKNOWN" : factState(fact.passed, status)} compact />
                  </div>
                  <p>{fact.explanation}</p>
                </li>
              ))}
            </ol>
          </div>
        </div>
      </section>
    </div>
  );
}
