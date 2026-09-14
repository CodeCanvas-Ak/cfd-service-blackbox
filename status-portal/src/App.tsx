import { useCallback, useMemo, useState } from "react";
import {
  Activity,
  CalendarClock,
  CheckCheck,
  ChevronRight,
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

function LatestCheckResults({ checks, stale, onOpen }: {
  checks: CheckSummary[];
  stale: boolean;
  onOpen: (key: CheckKey) => void;
}) {
  return (
    <section className="latest-checks-section" aria-labelledby="latest-checks-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow">最近一次运行结果</p>
          <h2 id="latest-checks-title">八项检查结果</h2>
        </div>
        <p>点击检查项查看测试内容与断言</p>
      </div>
      <ol className="latest-check-list">
        {checks.map((check) => (
          <li key={check.key}>
            <button type="button" onClick={() => onOpen(check.key)} aria-label={`查看${CHECK_NAMES[check.key]}详情`}>
              <span className="latest-check-copy">
                <strong>{CHECK_NAMES[check.key]}</strong>
                <span>{check.reason || "尚未获得这项检查的有效结果。"}</span>
              </span>
              <span className="latest-check-meta">
                <span>{formatDateTime(check.checked_at_utc)}</span>
                <StateMark state={stale ? "UNKNOWN" : check.state} compact />
              </span>
              <ChevronRight className="latest-check-chevron" aria-hidden="true" size={18} />
            </button>
          </li>
        ))}
      </ol>
    </section>
  );
}

function StatusHistorySection({ overviewDays, authenticatedBrowser, stale }: {
  overviewDays: StatusHistoryDay[];
  authenticatedBrowser: StatusOverview["authenticated_browser"];
  stale: boolean;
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
        {authenticatedBrowser ? <AuthenticationHistory status={authenticatedBrowser} stale={stale} /> : null}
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
  const terminalScheduledPlan = scheduledPlan?.state === "HEALTHY" || scheduledPlan?.state === "ATTENTION"
    ? scheduledPlan
    : null;
  // A terminal run is useful even when it needs attention or stopped early.
  const latestCheckAt = [terminalScheduledPlan?.checked_at_utc, data.last_complete_check_at_utc]
    .filter((value): value is string => Boolean(value))
    .sort((left, right) => new Date(right).getTime() - new Date(left).getTime())[0] ?? null;
  const latestCheckValue = formatDateTime(latestCheckAt);
  const latestCheckState = data.recent_rounds.find((round) => round.checked_at_utc === latestCheckAt)?.state ??
    (terminalScheduledPlan?.checked_at_utc === latestCheckAt ? terminalScheduledPlan.state : null);
  const latestCheckHint = latestCheckState
    ? `结果：${STATE_PRESENTATION[latestCheckState].shortLabel}`
    : latestCheckAt
      ? "最近一次检查"
      : undefined;
  const runtimeEvidence = stale || data.state === "UNKNOWN"
    ? "状态未知"
    : data.environment_ready && data.evidence_healthy
      ? "均就绪"
      : data.environment_ready || data.evidence_healthy
        ? "部分需关注"
      : "需关注";
  const recentThreeDays = (data.history_days ?? []).slice(-3);
  const recentThreeDayRuns = recentThreeDays.reduce((sum, day) => sum + day.total_runs, 0);
  const recentThreeDayHealthyRuns = recentThreeDays.reduce((sum, day) => sum + day.healthy_runs, 0);
  const recentRounds = (() => {
    const rounds = [...data.recent_rounds];
    // Scheduled runs are the canonical full-suite result. Older snapshots may
    // not include them in recent_rounds, so add the latest one for continuity.
    if (terminalScheduledPlan?.checked_at_utc && !rounds.some((round) => round.checked_at_utc === terminalScheduledPlan.checked_at_utc)) {
      rounds.push({
        state: terminalScheduledPlan.state,
        checked_at_utc: terminalScheduledPlan.checked_at_utc,
        duration_ms: null,
        covered_checks: data.covered_checks,
        total_checks: data.total_checks,
      });
    }
    return rounds
      .sort((left, right) => (right.checked_at_utc ?? "").localeCompare(left.checked_at_utc ?? ""))
      .slice(0, 5);
  })();
  const meaningfulRecentRounds = recentRounds.filter((round) => round.state !== "UNKNOWN");
  const recentRoundNameByTimestamp = new Map(
    checks
      .filter((check) => check.checked_at_utc)
      .map((check) => [check.checked_at_utc as string, CHECK_NAMES[check.key]]),
  );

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
              <dd>{data.valid_until_utc ? formatDateTime(data.valid_until_utc) : "需复核后确认"}</dd>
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

        <LatestCheckResults checks={checks} stale={stale} onOpen={setSelectedCheck} />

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
              label="最近一次检查"
              value={latestCheckValue}
              hint={latestCheckHint}
            />
            <MetricCard
              icon={History}
              label="近三天正常结果"
              value={`${recentThreeDayHealthyRuns} / ${recentThreeDayRuns}`}
              hint="正常结果 / 全部结果"
            />
            <MetricCard
              icon={ShieldCheck}
              label="运行与证据"
              value={runtimeEvidence}
            />
          </div>
          <StatusHistorySection overviewDays={data.history_days ?? []} authenticatedBrowser={data.authenticated_browser} stale={stale} />
        </section>

        <section className="recent-section" aria-labelledby="recent-title">
          <div className="section-heading">
            <div>
              <p className="eyebrow">近期记录</p>
              <h2 id="recent-title">最近完成的检查</h2>
            </div>
          </div>
          {meaningfulRecentRounds.length === 0 ? (
            <p className="empty-state">暂无已完成且结果明确的检查记录。</p>
          ) : (
            <ol className="round-list">
              {meaningfulRecentRounds.map((round, index) => (
                <li key={`${round.checked_at_utc ?? "unknown"}-${index}`}>
                  <span className="round-number">{index + 1}</span>
                  <div className="round-copy">
                    <strong>{recentRoundNameByTimestamp.get(round.checked_at_utc ?? "") ?? "综合检查"}</strong>
                    <span>{formatDateTime(round.checked_at_utc)} · {round.covered_checks} / {round.total_checks} 项 · {formatDuration(round.duration_ms)}</span>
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
