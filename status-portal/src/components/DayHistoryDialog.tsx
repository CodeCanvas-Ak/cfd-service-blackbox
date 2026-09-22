import { useEffect, useMemo, useRef, useState } from "react";
import { X } from "lucide-react";
import {
  CHECK_KEYS,
  type AuthenticatedBrowserStatus,
  type CheckSummary,
  type PublicState,
  type StatusHistoryDay,
  type StatusHistoryRun,
} from "../api";
import { CHECK_NAMES, formatDateTime, toShanghaiDateKey } from "../statusPresentation";
import { authenticationSummary, loginState } from "./AuthenticatedBrowserStatus";
import { formatHistoryDay } from "./HistoryBar";
import { StateMark } from "./StateMark";

interface DayHistoryDialogProps {
  day: StatusHistoryDay;
  checks: CheckSummary[];
  authenticatedBrowser: AuthenticatedBrowserStatus | null;
  selectedCheckKey?: DayHistoryCheckKey | null;
  stale: boolean;
  onClose: () => void;
  includeAi?: boolean;
  historyRuns?: StatusHistoryRun[];
}

export type DayHistoryCheckKey = CheckSummary["key"] | "sso-authentication";

interface DayCheckRow {
  key: string;
  name: string;
  state: PublicState;
  summary: string;
  history: StatusHistoryDay;
}

type DayHistoryFilter = "ALL" | "HEALTHY" | "ATTENTION";

function dayRunSummary(day: StatusHistoryDay): string {
  if (day.total_runs === 0) return "当日未测试。";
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
  selectedCheckKey: DayHistoryCheckKey | null,
  includeAi: boolean,
): DayCheckRow[] {
  const byKey = new Map(checks.map((check) => [check.key, check]));
  const keys = CHECK_KEYS.filter((key) => includeAi || key !== "ai-service-connectivity" || selectedCheckKey === key);
  const rows: DayCheckRow[] = keys.map((key) => {
    const history = byKey.get(key)?.history_days?.find((item) => item.date === selectedDay.date);
    return {
      key,
      name: selectedCheckKey === key ? byKey.get(key)?.name ?? CHECK_NAMES[key] : CHECK_NAMES[key],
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
      history: history ?? {
        date: selectedDay.date,
        state: "UNKNOWN",
        total_runs: 0,
        healthy_runs: 0,
        attention_runs: 0,
        checking_runs: 0,
        unknown_runs: 0,
      },
    };
  });

  const authenticationMatchesDay = toShanghaiDateKey(authenticatedBrowser?.observed_at_utc) === selectedDay.date;
  rows.push({
    key: "sso-authentication",
    name: "SSO 登录认证",
    state: stale || !authenticatedBrowser || !authenticationMatchesDay ? "UNKNOWN" : loginState(authenticatedBrowser),
    summary: stale
      ? "当前无法确认这一天的最新状态。"
      : authenticatedBrowser && authenticationMatchesDay
        ? authenticationSummary(authenticatedBrowser)
        : "当日未测试。",
    history: {
      date: selectedDay.date,
      state: stale || !authenticatedBrowser || !authenticationMatchesDay ? "UNKNOWN" : loginState(authenticatedBrowser),
      total_runs: authenticationMatchesDay && authenticatedBrowser ? 1 : 0,
      healthy_runs: authenticationMatchesDay && authenticatedBrowser && loginState(authenticatedBrowser) === "HEALTHY" ? 1 : 0,
      attention_runs: authenticationMatchesDay && authenticatedBrowser && loginState(authenticatedBrowser) === "ATTENTION" ? 1 : 0,
      checking_runs: 0,
      unknown_runs: stale || !authenticatedBrowser || !authenticationMatchesDay || loginState(authenticatedBrowser) === "UNKNOWN" ? (authenticationMatchesDay && authenticatedBrowser ? 1 : 0) : 0,
    },
  });
  return selectedCheckKey ? rows.filter((row) => row.key === selectedCheckKey) : rows;
}

export function DayHistoryDialog({ day, checks, authenticatedBrowser, selectedCheckKey = null, stale, onClose, includeAi = false, historyRuns = [] }: DayHistoryDialogProps) {
  const closeButton = useRef<HTMLButtonElement>(null);
  const [filter, setFilter] = useState<DayHistoryFilter>("ALL");
  const rows = useMemo(
    () => buildRows(day, checks, authenticatedBrowser, stale, selectedCheckKey, includeAi),
    [authenticatedBrowser, checks, day, includeAi, selectedCheckKey, stale],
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

  const selectedRow = selectedCheckKey ? rows[0] : null;
  const filterCounts = {
    all: rows.length,
    healthy: rows.filter((row) => row.history.healthy_runs > 0).length,
    attention: rows.filter((row) => row.history.attention_runs > 0).length,
  };
  const filteredRows = selectedCheckKey || filter === "ALL"
    ? rows
    : rows.filter((row) => filter === "HEALTHY" ? row.history.healthy_runs > 0 : row.history.attention_runs > 0);
  const dayRuns = historyRuns
    .filter((run) => toShanghaiDateKey(run.ended_at_utc ?? run.started_at_utc) === day.date)
    .filter((run) => !selectedCheckKey || run.checks.some((check) => check.key === selectedCheckKey))
    .sort((left, right) => (right.ended_at_utc ?? right.started_at_utc ?? "").localeCompare(left.ended_at_utc ?? left.started_at_utc ?? ""));
  const visibleDayState: PublicState = stale ? "UNKNOWN" : selectedRow?.state ?? day.state;
  const isUntestedDay = !stale && (selectedRow ? selectedRow.summary === "当日未测试。" : day.total_runs === 0);
  const resultHeading = selectedRow ? `${selectedRow.name}检查结果` : `${includeAi ? "九" : "八"}项检查结果`;
  const summary = stale
    ? selectedRow ? "当前无法确认这项检查在当天的状态。" : "当前数据不可用，以下分项均按未知显示。"
    : selectedRow?.summary ?? dayRunSummary(day);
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
            <StateMark state={visibleDayState} labelOverride={isUntestedDay ? "当日未测试" : undefined} />
            <p>{summary}</p>
          </div>
          {!stale && dayRuns.length > 0 ? (
            <div className="day-history-runs">
              <div className="day-history-runs-heading">
                <h3>按运行时间查看</h3>
                <span>{dayRuns.length} 次运行</span>
              </div>
              <div className="day-history-run-list">
                {dayRuns.map((run, index) => {
                  const runChecks = selectedCheckKey
                    ? run.checks.filter((check) => check.key === selectedCheckKey)
                    : run.checks;
                  const runState = selectedCheckKey ? runChecks[0]?.state ?? "UNKNOWN" : run.state;
                  return (
                    <details className="day-history-run" key={`${run.ended_at_utc ?? run.started_at_utc ?? "unknown"}-${index}`}>
                      <summary>
                        <span className="day-history-run-time">{formatDateTime(run.ended_at_utc ?? run.started_at_utc)}</span>
                        <span className="day-history-run-count">{runChecks.filter((check) => check.key !== "batch-result").length} 项检查</span>
                        <StateMark state={runState} compact />
                      </summary>
                      <div className="day-history-run-checks">
                        {runChecks.length > 0 ? runChecks.map((check) => (
                          <div className="day-history-run-check" key={check.key}>
                            <span>{check.name}</span>
                            <StateMark state={check.state} compact />
                          </div>
                        )) : <p>这次运行没有可展示的分项结果。</p>}
                      </div>
                    </details>
                  );
                })}
              </div>
            </div>
          ) : null}
          <div className="day-history-results">
            <div className="day-history-results-heading">
              <h3>{resultHeading}</h3>
              {!selectedCheckKey ? (
                <div className="day-history-filters" role="group" aria-label="按检查结果筛选">
                  <button type="button" className={filter === "ALL" ? "is-selected" : ""} aria-pressed={filter === "ALL"} onClick={() => setFilter("ALL")}>全部 <span>{filterCounts.all}</span></button>
                  <button type="button" className={filter === "HEALTHY" ? "is-selected" : ""} aria-pressed={filter === "HEALTHY"} onClick={() => setFilter("HEALTHY")}>正常 <span>{filterCounts.healthy}</span></button>
                  <button type="button" className={filter === "ATTENTION" ? "is-selected" : ""} aria-pressed={filter === "ATTENTION"} onClick={() => setFilter("ATTENTION")}>需关注 <span>{filterCounts.attention}</span></button>
                </div>
              ) : null}
            </div>
            {filteredRows.length > 0 ? <ol className="day-history-list">
              {filteredRows.map((row) => (
                <li key={row.key}>
                  <div>
                    <strong>{row.name}</strong>
                    <p>{row.summary}</p>
                  </div>
                  <StateMark state={row.state} compact labelOverride={!stale && row.summary === "当日未测试。" ? "当日未测试" : undefined} />
                </li>
              ))}
            </ol> : <p className="day-history-filter-empty">当天没有符合条件的检查。</p>}
          </div>
        </div>
      </section>
    </div>
  );
}
