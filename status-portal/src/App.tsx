import { useCallback, useMemo, useState } from "react";
import {
  Activity,
  CalendarClock,
  CheckCheck,
  History,
  RotateCcw,
  ShieldCheck,
} from "lucide-react";
import { CHECK_KEYS, type CheckKey, type CheckSummary, type PublicState, type StatusHistoryDay, type StatusOverview } from "./api";
import { CheckDetailDialog } from "./components/CheckDetailDialog";
import { AuthenticationHistory } from "./components/AuthenticatedBrowserStatus";
import { HistoryBar } from "./components/HistoryBar";
import { PortalSkeleton } from "./components/PortalSkeleton";
import { StateMark } from "./components/StateMark";
import { CHECK_NAMES, formatDateTime, formatDuration, STATE_PRESENTATION } from "./statusPresentation";
import { useStatusOverview } from "./useStatusOverview";

const UNKNOWN_CHECK = (key: CheckKey): CheckSummary => ({
  key,
  name: CHECK_NAMES[key],
  state: "UNKNOWN",
  checked_at_utc: null,
  duration_ms: null,
  reason: "尚未获得这项检查的有效结果。",
  recent_states: [],
  history_days: [],
});

function MetricCard({ icon: Icon, label, value, hint }: {
  icon: typeof Activity;
  label: string;
  value: string;
  hint?: string;
}) {
  return (
    <article className="metric-card">
      <div className="metric-label">
        <Icon aria-hidden="true" size={17} />
        {label}
      </div>
      <strong>{value}</strong>
      {hint ? <p>{hint}</p> : null}
    </article>
  );
}

function StatusHistorySection({ checks, overviewDays, authenticatedBrowser, stale, onOpen }: {
  checks: CheckSummary[];
  overviewDays: StatusHistoryDay[];
  authenticatedBrowser: StatusOverview["authenticated_browser"];
  stale: boolean;
  onOpen: (key: CheckKey) => void;
}) {
  return (
    <section className="status-history-section" aria-labelledby="history-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow">状态历史</p>
          <h2 id="history-title">近期每日运行情况</h2>
        </div>
      </div>
      <div className="status-history-panel">
        <HistoryBar days={overviewDays} stale={stale} />
        <div className="component-history-list">
          {checks.map((check) => (
            <details className="component-history" key={check.key}>
              <summary>
                <span className="component-history-name">{CHECK_NAMES[check.key]}</span>
                <StateMark state={stale ? "UNKNOWN" : check.state} compact />
                <span className="component-history-count">{(check.history_days ?? []).reduce((count, day) => count + day.total_runs, 0)} 次</span>
              </summary>
              <div className="component-history-body">
                <HistoryBar
                  days={check.history_days ?? []}
                  stale={stale}
                  compact
                  label={`${CHECK_NAMES[check.key]}历史`}
                  onDayClick={() => onOpen(check.key)}
                />
              </div>
            </details>
          ))}
          {authenticatedBrowser ? <AuthenticationHistory status={authenticatedBrowser} stale={stale} /> : null}
        </div>
      </div>
    </section>
  );
}

export function App() {
  const { data, error, initialLoading, refreshing, refresh } = useStatusOverview();
  const [selectedCheck, setSelectedCheck] = useState<CheckKey | null>(null);
  const closeDialog = useCallback(() => setSelectedCheck(null), []);

  const checks = useMemo(() => {
    const byKey = new Map(data?.checks.map((check) => [check.key, check]));
    return CHECK_KEYS.map((key) => byKey.get(key) ?? UNKNOWN_CHECK(key));
  }, [data]);
  if (initialLoading && !data) {
    return (
      <div className="portal-shell">
        <SiteHeader refreshing={refreshing} />
        <PortalSkeleton />
      </div>
    );
  }

  if (!data) {
    return (
      <div className="portal-shell">
        <SiteHeader refreshing={refreshing} />
        <main className="portal-main error-page">
          <div className="error-panel" role="alert">
            <span className="error-icon"><Activity aria-hidden="true" size={25} /></span>
            <h1>暂时无法获取运行状态</h1>
            <p>状态服务当前不可用。这不表示被检查系统发生故障，请稍后重新查看。</p>
            <button type="button" className="primary-button" onClick={() => void refresh()} disabled={refreshing}>
              <RotateCcw aria-hidden="true" size={17} />
              {refreshing ? "正在重新加载" : "重新加载"}
            </button>
          </div>
        </main>
      </div>
    );
  }

  const stale = Boolean(error) || !data.source_available;
  const visibleState: PublicState = stale ? "UNKNOWN" : data.state;
  const presentation = STATE_PRESENTATION[visibleState];
  const scheduledPlan = data.scheduled_plan;
  const latestCompleteValue = scheduledPlan?.state === "HEALTHY" && scheduledPlan.evidence_verified
    ? "正常"
      : formatDateTime(data.last_complete_check_at_utc);
  const runtimeEvidence = stale || data.state === "UNKNOWN"
    ? "状态未知"
    : data.environment_ready && data.evidence_healthy
      ? "均就绪"
      : data.environment_ready || data.evidence_healthy
        ? "部分需关注"
      : "需关注";
  const recentThreeDays = (data.history_days ?? []).slice(-3);
  const recentThreeDayRuns = recentThreeDays.reduce((sum, day) => sum + day.total_runs, 0);

  return (
    <div className="portal-shell">
      <SiteHeader refreshing={refreshing} />
      <main className="portal-main">
        <section className={`status-hero status-hero--${presentation.tone}`} aria-labelledby="overall-status-title">
          <div className="hero-copy">
            <p className="eyebrow">当前概览</p>
            <StateMark state={visibleState} />
            <h1 id="overall-status-title">{stale ? presentation.label : data.headline || presentation.label}</h1>
            <p>
              {stale
                ? "状态数据刷新失败，以下内容来自上一次成功获取的记录。请勿将其视为当前结论。"
                : data.summary}
            </p>
          </div>
          <dl className="freshness-panel">
            <div>
              <dt>数据更新时间</dt>
              <dd>{formatDateTime(data.source_data_at_utc ?? data.generated_at_utc)}</dd>
            </div>
            <div>
              <dt>本次状态有效至</dt>
              <dd>{formatDateTime(data.valid_until_utc)}</dd>
            </div>
          </dl>
        </section>

        {stale ? (
          <div className="stale-notice" role="alert">
            <span>当前无法确认最新状态，页面正保留上一次记录。</span>
            <button type="button" onClick={() => void refresh()} disabled={refreshing}>
              <RotateCcw aria-hidden="true" size={15} />
              {refreshing ? "正在重试" : "立即重试"}
            </button>
          </div>
        ) : null}

        <section aria-labelledby="metrics-title">
          <div className="section-heading">
            <div>
              <p className="eyebrow">关键指标</p>
              <h2 id="metrics-title">一眼判断运行情况</h2>
            </div>
          </div>
          <div className="metrics-grid">
            <MetricCard
              icon={CheckCheck}
              label="已确认的检查项"
              value={`${data.covered_checks} 项 / 共 ${data.total_checks} 项`}
            />
            <MetricCard
              icon={CalendarClock}
              label="最近完整检查"
              value={latestCompleteValue}
              hint={scheduledPlan?.checked_at_utc ? `完成：${formatDateTime(scheduledPlan.checked_at_utc)}` : undefined}
            />
            <MetricCard
              icon={History}
              label="近三天检查次数"
              value={`${recentThreeDayRuns} 次`}
              hint="最近三天所有检查轮次"
            />
            <MetricCard
              icon={ShieldCheck}
              label="运行与证据"
              value={runtimeEvidence}
            />
          </div>
          <StatusHistorySection checks={checks} overviewDays={data.history_days ?? []} authenticatedBrowser={data.authenticated_browser} stale={stale} onOpen={setSelectedCheck} />
        </section>

        <section className="recent-section" aria-labelledby="recent-title">
          <div className="section-heading">
            <div>
              <p className="eyebrow">近期记录</p>
              <h2 id="recent-title">最近检查轮次</h2>
            </div>
          </div>
          {data.recent_rounds.length === 0 ? (
            <p className="empty-state">尚无可展示的近期检查记录。</p>
          ) : (
            <ol className="round-list">
              {data.recent_rounds.slice(0, 5).map((round, index) => (
                <li key={`${round.checked_at_utc ?? "unknown"}-${index}`}>
                  <span className="round-number">{index + 1}</span>
                  <div className="round-copy">
                    <strong>{formatDateTime(round.checked_at_utc)}</strong>
                    <span>{round.covered_checks} / {round.total_checks} 项 · {formatDuration(round.duration_ms)}</span>
                  </div>
                  <StateMark state={stale ? "UNKNOWN" : round.state} compact />
                </li>
              ))}
            </ol>
          )}
        </section>

      </main>

      {selectedCheck ? <CheckDetailDialog checkKey={selectedCheck} onClose={closeDialog} /> : null}
    </div>
  );
}

function SiteHeader({ refreshing }: { refreshing: boolean }) {
  return (
    <header className="site-header">
      <div className="site-header-inner">
        <a className="brand" href="/" aria-label="CFD 服务运行状态首页">
          <span className="brand-mark"><Activity aria-hidden="true" size={20} /></span>
          <span>
            <strong>CFD 服务</strong>
            <small>运行状态</small>
          </span>
        </a>
        <div className="site-header-actions">
          <span className={`refresh-indicator${refreshing ? " is-active" : ""}`} aria-live="polite">
            <span aria-hidden="true" />
            {refreshing ? "正在更新" : "每 30 秒更新"}
          </span>
        </div>
      </div>
    </header>
  );
}
