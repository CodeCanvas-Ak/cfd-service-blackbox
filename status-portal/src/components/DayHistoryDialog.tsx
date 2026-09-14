import { useEffect, useMemo, useRef } from "react";
import { X } from "lucide-react";
import {
  CHECK_KEYS,
  type AuthenticatedBrowserStatus,
  type CheckSummary,
  type PublicState,
  type StatusHistoryDay,
} from "../api";
import { CHECK_NAMES } from "../statusPresentation";
import { authenticationSummary, loginState } from "./AuthenticatedBrowserStatus";
import { formatHistoryDay } from "./HistoryBar";
import { StateMark } from "./StateMark";

interface DayHistoryDialogProps {
  day: StatusHistoryDay;
  checks: CheckSummary[];
  authenticatedBrowser: AuthenticatedBrowserStatus | null;
  stale: boolean;
  onClose: () => void;
}

interface DayCheckRow {
  key: string;
  name: string;
  state: PublicState;
  summary: string;
}

function localDate(value: string | null): string | null {
  if (!value) return null;
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return null;
  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: "Asia/Shanghai",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).formatToParts(parsed);
  const get = (type: Intl.DateTimeFormatPartTypes) => parts.find((part) => part.type === type)?.value;
  const year = get("year");
  const month = get("month");
  const day = get("day");
  return year && month && day ? `${year}-${month}-${day}` : null;
}

function dayRunSummary(day: StatusHistoryDay): string {
  if (day.total_runs === 0) return "当天没有这项检查的有效记录。";
  const parts = [
    day.healthy_runs > 0 ? `正常 ${day.healthy_runs} 次` : null,
    day.attention_runs > 0 ? `需关注 ${day.attention_runs} 次` : null,
    day.checking_runs > 0 ? `检查中 ${day.checking_runs} 次` : null,
    day.unknown_runs > 0 ? `未知 ${day.unknown_runs} 次` : null,
  ].filter((part): part is string => Boolean(part));
  return `${day.total_runs} 次记录：${parts.join("，")}。`;
}

function buildRows(
  selectedDay: StatusHistoryDay,
  checks: CheckSummary[],
  authenticatedBrowser: AuthenticatedBrowserStatus | null,
  stale: boolean,
): DayCheckRow[] {
  const byKey = new Map(checks.map((check) => [check.key, check]));
  const rows: DayCheckRow[] = CHECK_KEYS.map((key) => {
    const history = byKey.get(key)?.history_days?.find((item) => item.date === selectedDay.date);
    return {
      key,
      name: CHECK_NAMES[key],
      state: stale ? "UNKNOWN" as const : history?.state ?? "UNKNOWN" as const,
      summary: stale ? "当前无法确认这一天的最新状态。" : dayRunSummary(history ?? {
        date: selectedDay.date,
        state: "UNKNOWN",
        total_runs: 0,
        healthy_runs: 0,
        attention_runs: 0,
        checking_runs: 0,
        unknown_runs: 0,
      }),
    };
  });

  const authenticationMatchesDay = localDate(authenticatedBrowser?.observed_at_utc ?? null) === selectedDay.date;
  rows.push({
    key: "sso-authentication",
    name: "SSO 登录认证",
    state: stale || !authenticatedBrowser || !authenticationMatchesDay ? "UNKNOWN" : loginState(authenticatedBrowser),
    summary: stale
      ? "当前无法确认这一天的最新状态。"
      : authenticatedBrowser && authenticationMatchesDay
        ? authenticationSummary(authenticatedBrowser)
        : "当天没有可用的 SSO 登录认证记录。",
  });
  return rows;
}

export function DayHistoryDialog({ day, checks, authenticatedBrowser, stale, onClose }: DayHistoryDialogProps) {
  const closeButton = useRef<HTMLButtonElement>(null);
  const rows = useMemo(
    () => buildRows(day, checks, authenticatedBrowser, stale),
    [authenticatedBrowser, checks, day, stale],
  );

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

  const visibleDayState: PublicState = stale ? "UNKNOWN" : day.state;
  return (
    <div
      className="dialog-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <section
        aria-labelledby="day-history-title"
        aria-modal="true"
        className="detail-dialog"
        role="dialog"
      >
        <header className="dialog-header">
          <div>
            <p className="eyebrow">当天运行情况</p>
            <h2 id="day-history-title">{formatHistoryDay(day.date)}</h2>
          </div>
          <button ref={closeButton} className="icon-button" type="button" onClick={onClose} aria-label="关闭当天情况">
            <X aria-hidden="true" size={20} />
          </button>
        </header>

        <div className="dialog-body">
          <div className="day-history-summary">
            <StateMark state={visibleDayState} />
            <p>{stale ? "当前数据不可用，以下分项均按未知显示。" : dayRunSummary(day)}</p>
          </div>
          <div className="day-history-results">
            <h3>九项检查结果</h3>
            <ol className="day-history-list">
              {rows.map((row) => (
                <li key={row.key}>
                  <div>
                    <strong>{row.name}</strong>
                    <p>{row.summary}</p>
                  </div>
                  <StateMark state={row.state} compact />
                </li>
              ))}
            </ol>
          </div>
        </div>
      </section>
    </div>
  );
}
