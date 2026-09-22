import type { StatusHistoryDay, PublicState } from "../api";
import { STATE_PRESENTATION } from "../statusPresentation";

interface HistoryBarProps {
  days: StatusHistoryDay[];
  stale?: boolean;
  compact?: boolean;
  label?: string;
  heading?: string;
  onDayClick?: (day: StatusHistoryDay) => void;
}

const EMPTY_DAY = (date: string): StatusHistoryDay => ({
  date,
  state: "UNKNOWN",
  total_runs: 0,
  healthy_runs: 0,
  attention_runs: 0,
  checking_runs: 0,
  unknown_runs: 0,
});

export function formatHistoryDay(date: string): string {
  const parsed = new Date(`${date}T00:00:00+08:00`);
  return Number.isNaN(parsed.getTime()) ? date : new Intl.DateTimeFormat("zh-CN", {
    timeZone: "Asia/Shanghai", month: "short", day: "numeric", weekday: "short",
  }).format(parsed);
}

function stateFor(day: StatusHistoryDay, stale: boolean): PublicState {
  return stale ? "UNKNOWN" : day.state;
}

export function HistoryBar({ days, stale = false, compact = false, label = "状态历史", heading, onDayClick }: HistoryBarProps) {
  const normalized = days.length > 0 ? days.slice(-14) : [];
  const bars = normalized.length >= 14
    ? normalized
    : [...Array.from({ length: 14 - normalized.length }, (_, index) => EMPTY_DAY(`unknown-${index}`)), ...normalized];
  const totals = normalized.reduce((result, day) => ({
    total: result.total + day.total_runs,
    healthy: result.healthy + day.healthy_runs,
    attention: result.attention + day.attention_runs,
    checking: result.checking + day.checking_runs,
    unknown: result.unknown + day.unknown_runs,
  }), { total: 0, healthy: 0, attention: 0, checking: 0, unknown: 0 });
  const untestedDays = normalized.filter((day) => day.total_runs === 0).length;
  const visibleTotals = stale
    ? { ...totals, healthy: 0, attention: 0, checking: 0, unknown: totals.total }
    : totals;
  const summaryParts = [
    `正常 ${visibleTotals.healthy} 次`,
    `需关注 ${visibleTotals.attention} 次`,
    visibleTotals.checking > 0 ? `检查中 ${visibleTotals.checking} 次` : null,
    visibleTotals.unknown > 0 ? `未知 ${visibleTotals.unknown} 次` : null,
    !stale && untestedDays > 0 ? `未测试 ${untestedDays} 天` : null,
  ].filter((part): part is string => Boolean(part));

  return (
    <div className={`history-bar${compact ? " history-bar--compact" : ""}`}>
      <div className="history-bar-heading">
        <span>{heading ?? label}</span>
        <span className="history-bar-summary">{summaryParts.join(" · ")}</span>
      </div>
      <div className="history-bar-track" role="list" aria-label={`${label}，最近 ${normalized.length || 14} 天`}>
        {bars.map((day, index) => {
          const state = stateFor(day, stale);
          const presentation = STATE_PRESENTATION[state];
          const isPlaceholder = day.date.startsWith("unknown-");
          const dayLabel = day.total_runs === 0 ? "当日未测试" : presentation.shortLabel;
          const labelText = isPlaceholder ? "暂无记录" : `${formatHistoryDay(day.date)}：${dayLabel}，${day.total_runs} 次`;
          const className = `history-bar-day history-bar-day--${presentation.tone}${isPlaceholder ? " is-placeholder" : ""}${onDayClick && !isPlaceholder ? " is-clickable" : ""}`;
          return onDayClick && !isPlaceholder ? (
            <button
              className={className}
              key={`${day.date}-${index}`}
              type="button"
              title={`${labelText}，点击查看当天情况`}
              aria-label={`${labelText}，点击查看当天情况`}
              onClick={() => onDayClick(day)}
            />
          ) : (
            <span
              className={className}
              key={`${day.date}-${index}`}
              role="listitem"
              tabIndex={isPlaceholder ? -1 : 0}
              title={labelText}
              aria-label={labelText}
            />
          );
        })}
      </div>
      {normalized.length > 0 ? (
        <div className="history-bar-range"><span>{formatHistoryDay(normalized[0].date)}</span><span>{formatHistoryDay(normalized[normalized.length - 1].date)}</span></div>
      ) : <p className="history-bar-empty">暂无可展示的历史记录</p>}
    </div>
  );
}
