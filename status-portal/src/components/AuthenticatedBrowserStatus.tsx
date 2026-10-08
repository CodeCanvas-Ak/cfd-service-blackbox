import { useEffect, useRef } from "react";
import { ChevronDown, X } from "lucide-react";
import type { AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue, PublicState } from "../api";
import { formatDateTime } from "../statusPresentation";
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
    return "登录认证已完成。";
  }
  if (status.session_verification?.state === "ATTENTION") return "需要重新认证。";
  if (status.session_verification?.state === "UNKNOWN") return "尚未获得可确认的 SSO 登录认证结果。";
  if (status.failure_stage === "认证监测证据") {
    return "认证摘要已过期，请重新验证当前 Session。";
  }
  if (status.result === "Re-authentication required" || status.session_state === "REAUTHENTICATION_REQUIRED") {
    return "需要重新认证。";
  }
  if (status.result === "Not authorized" || status.session_state === "NOT_AUTHORIZED") {
    return "当前登录身份无权访问受保护入口。";
  }
  if (status.result === "Fail" || status.session_state === "ERROR") return "SSO 登录认证未通过。";
  return "尚未获得可确认的 SSO 登录认证结果。";
}

interface AuthenticationChainItem {
  label: string;
  state: PublicState;
  contents: string[];
}

function authenticationChain(status: AuthenticatedBrowserStatusValue | null, stale: boolean): AuthenticationChainItem[] {
  const verificationState = status?.session_verification?.state;
  const aiPassed = Boolean(status?.ai.request_sent && status.ai.sse_started && status.ai.terminal_received &&
    status.ai.conversation_restored && !status.ai.tool_call_detected && !status.ai.provider_or_key_input_required);
  return [
    {
      label: "认证环境已配置",
      state: stale ? "UNKNOWN" : factState(Boolean(status?.profile_configured), status),
      contents: [status?.profile_configured ? "认证监测使用的浏览器环境已就绪。" : "尚未确认认证监测使用的浏览器环境。"],
    },
    {
      label: "受保护入口可访问",
      state: stale ? "UNKNOWN" : verificationState ?? factState(Boolean(status?.target_accessed), status),
      contents: [verificationState === "HEALTHY" || status?.target_accessed ? "本次认证监测已访问受保护入口。" : "本次尚未确认受保护入口可访问。"],
    },
    {
      label: "登录身份已认证",
      state: stale ? "UNKNOWN" : verificationState ?? factState(Boolean(status?.session_state === "AUTHENTICATED" && status.identity.authenticated), status),
      contents: [verificationState === "HEALTHY" || status?.session_state === "AUTHENTICATED" && status.identity.authenticated
        ? "当前会话已识别登录身份。"
        : "当前会话尚未获得有效的登录身份。"],
    },
    {
      label: "固定文字 AI 会话探测",
      state: stale || status?.failure_stage === "认证监测证据" ? "UNKNOWN" : aiPassed ? "HEALTHY" : factState(false, status),
      contents: [aiPassed ? "固定文字 AI 会话已完成并返回可验证结果。" : "固定文字 AI 会话探测未完成或需要复核。"],
    },
  ];
}

export function loginPresentation(status: AuthenticatedBrowserStatusValue): LoginPresentation {
  if (status.session_verification) {
    return status.session_verification.state === "HEALTHY" ? { label: "登录认证正常", tone: "healthy" }
      : status.session_verification.state === "ATTENTION" ? { label: "需要重新认证", tone: "attention" }
      : { label: "状态未知", tone: "unknown" };
  }
  if (status.result === "Not configured") return { label: "未配置", tone: "unknown" };
  if (status.session_state === "AUTHENTICATED" && status.identity.authenticated) return { label: "登录认证正常", tone: "healthy" };
  if (status.result === "Fail") return { label: "登录认证失败", tone: "attention" };
  if (status.failure_stage === "认证监测证据") {
    return { label: "状态未知", tone: "unknown" };
  }
  if (status.result === "Re-authentication required" || status.session_state === "REAUTHENTICATION_REQUIRED") {
    return { label: "需要重新认证", tone: "attention" };
  }
  if (status.result === "Not authorized" || status.session_state === "NOT_AUTHORIZED") return { label: "未授权", tone: "attention" };
  if (status.session_state === "ERROR") return { label: "登录认证失败", tone: "attention" };
  if (status.result === "Deferred by design") return { label: "按设计暂缓", tone: "unknown" };
  if (status.session_state === "NOT_CHECKED") return { label: "未检查", tone: "unknown" };
  return { label: "登录认证失败", tone: "attention" };
}

export function authenticationObservedAt(status: AuthenticatedBrowserStatusValue | null): string | null {
  return status?.session_verification?.observed_at_utc ?? status?.observed_at_utc ?? null;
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
            <dl className="detail-facts">
              <div>
                <dt>检查时间</dt>
                <dd>{formatDateTime(authenticationObservedAt(status))}</dd>
              </div>
              <div>
                <dt>认证结果</dt>
                <dd>{stale ? "状态未知" : presentation.label}</dd>
              </div>
            </dl>
          </div>

          <div className="detail-steps">
            <h3>本次检查链路</h3>
            <ol className="check-chain">
              {authenticationChain(status, stale).map((item, index) => (
                <li key={item.label}>
                  <details className="check-chain-item">
                    <summary>
                      <span className="check-chain-index" aria-hidden="true">{index + 1}</span>
                      <span className="check-chain-name">{item.label}</span>
                      <StateMark state={item.state} compact />
                      <ChevronDown aria-hidden="true" className="check-chain-chevron" size={18} />
                    </summary>
                    <div className="check-chain-content">
                      <p>检查说明</p>
                      <ul>{item.contents.map((content) => <li key={content}>{content}</li>)}</ul>
                    </div>
                  </details>
                </li>
              ))}
            </ol>
          </div>
        </div>
      </section>
    </div>
  );
}
