import type { AuthenticatedBrowserStatus as AuthenticatedBrowserStatusValue, PublicState, StatusHistoryDay } from "../api";
import { formatDateTime, STATE_PRESENTATION } from "../statusPresentation";
import { HistoryBar } from "./HistoryBar";

interface AuthenticatedBrowserStatusProps {
  status: AuthenticatedBrowserStatusValue | null;
  stale: boolean;
}

type LoginPresentation = { label: string; tone: "healthy" | "attention" | "unknown" };

function loginState(status: AuthenticatedBrowserStatusValue): PublicState {
  const presentation = loginPresentation(status);
  return presentation.tone === "healthy" ? "HEALTHY" : presentation.tone === "attention" ? "ATTENTION" : "UNKNOWN";
}

function observedDate(value: string | null): string | null {
  if (!value) return null;
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return null;
  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: "Asia/Shanghai", year: "numeric", month: "2-digit", day: "2-digit",
  }).formatToParts(parsed);
  const date = Object.fromEntries(parts.map((part) => [part.type, part.value]));
  return date.year && date.month && date.day ? `${date.year}-${date.month}-${date.day}` : null;
}

function authenticationHistory(status: AuthenticatedBrowserStatusValue | null): StatusHistoryDay[] {
  if (!status) return [];
  const date = observedDate(status.observed_at_utc);
  if (!date) return [];
  const state = loginState(status);
  const observed = new Date(`${date}T00:00:00+08:00`);
  return Array.from({ length: 14 }, (_, index) => {
    const day = new Date(observed);
    day.setUTCDate(day.getUTCDate() - (13 - index));
    const dayDate = day.toISOString().slice(0, 10);
    const isObserved = index === 13;
    return {
      date: dayDate,
      state: isObserved ? state : "UNKNOWN",
      total_runs: isObserved ? 1 : 0,
      healthy_runs: isObserved && state === "HEALTHY" ? 1 : 0,
      attention_runs: isObserved && state === "ATTENTION" ? 1 : 0,
      checking_runs: 0,
      unknown_runs: isObserved && state === "UNKNOWN" ? 1 : 0,
    };
  });
}

export function AuthenticationHistory({ status, stale }: AuthenticatedBrowserStatusProps) {
  const presentation = status ? loginPresentation(status) : { label: "未检查", tone: "unknown" };
  const state: PublicState = stale || !status ? "UNKNOWN" : loginState(status);
  return <details className="component-history">
    <summary>
      <span className="component-history-name">SSO 登录认证</span>
      <span className={`state-mark state-mark--${STATE_PRESENTATION[state].tone}`}>{stale ? "状态未知" : presentation.label}</span>
      <span className="component-history-count">{status?.observed_at_utc ? "1 次" : "暂无"}</span>
    </summary>
    <div className="component-history-body">
      <HistoryBar days={authenticationHistory(status)} stale={stale} compact label="SSO 登录认证历史" />
      <p>最近：{formatDateTime(status?.observed_at_utc)}</p>
    </div>
  </details>;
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
