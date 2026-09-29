import { useCallback, useMemo, useState } from "react";
import { useEffect } from "react";
import {
  Activity,
  CalendarClock,
  CheckCheck,
  ChevronDown,
  ChevronRight,
  History,
  RotateCcw,
  ShieldCheck,
} from "lucide-react";
import { AI_MODELS, CHECK_KEYS, getQuickTestRun, getQuickTestStatus, QuickTestApiError, startQuickTest, type AiModelKey, type CheckKey, type CheckSummary, type StatusHistoryDay, type StatusHistoryRun, type StatusOverview } from "./api";
import { latestModelResult, modelHistoryDays, modelHistoryRuns } from "./aiModelHistory";
import { CheckDetailDialog } from "./components/CheckDetailDialog";
import {
  AuthenticationDetailDialog,
  loginState,
} from "./components/AuthenticatedBrowserStatus";
import { DayHistoryDialog, type DayHistoryCheckKey } from "./components/DayHistoryDialog";
import { HistoryBar } from "./components/HistoryBar";
import { PortalSkeleton } from "./components/PortalSkeleton";
import { StateMark } from "./components/StateMark";
import { checkSourceLabel, CHECK_NAMES, formatDateTime, STATE_PRESENTATION, toShanghaiDateKey } from "./statusPresentation";
import { useStatusOverview } from "./useStatusOverview";

const QUICK_TEST_POLL_INTERVAL_MS = 1_000;
const QUICK_TEST_MAX_POLL_ATTEMPTS = 10 * 60;
const QUICK_TEST_TERMINAL_STATES = new Set([
  "PASSED",
  "FAILED",
  "BLOCKED",
  "INCONCLUSIVE",
  "ERROR",
  "CANCELLED",
  "INTERRUPTED",
]);

export function isTerminalQuickTestState(state: unknown): boolean {
  return QUICK_TEST_TERMINAL_STATES.has(String(state ?? "").trim().toUpperCase());
}

export async function waitForQuickTestTerminal(
  started: Awaited<ReturnType<typeof startQuickTest>>,
  readRun: (runId: string) => Promise<Awaited<ReturnType<typeof getQuickTestRun>>> = getQuickTestRun,
  wait: (delayMs: number) => Promise<void> = (delayMs) => new Promise((resolve) => window.setTimeout(resolve, delayMs)),
): Promise<{ run: Awaited<ReturnType<typeof getQuickTestRun>>; terminal: boolean }> {
  let current = started;
  for (let attempt = 0; attempt < QUICK_TEST_MAX_POLL_ATTEMPTS && !isTerminalQuickTestState(current.state); attempt += 1) {
    await wait(QUICK_TEST_POLL_INTERVAL_MS);
    current = await readRun(started.run_id);
  }
  return { run: current, terminal: isTerminalQuickTestState(current.state) };
}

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

export function canOpenLocalAiCredentials(locationLike: Pick<Location, "hostname" | "protocol"> = window.location): boolean {
  const localHost = locationLike.hostname === "127.0.0.1" ||
    locationLike.hostname === "localhost" ||
    locationLike.hostname === "[::1]" ||
    locationLike.hostname === "::1";
  return localHost && locationLike.protocol === "http:";
}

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

function LatestCheckResults({ checks, authenticatedBrowser, stale, onOpen, onOpenAuthentication }: {
  checks: CheckSummary[];
  authenticatedBrowser: StatusOverview["authenticated_browser"];
  stale: boolean;
  onOpen: (key: CheckKey) => void;
  onOpenAuthentication: () => void;
}) {
  const authenticationState = stale || !authenticatedBrowser ? "UNKNOWN" : loginState(authenticatedBrowser);
  const hasIndependentResults = checks.some((check) => check.source_kind === "INDEPENDENT_CHECK");
  return (
    <section className="latest-checks-section" aria-labelledby="latest-checks-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow">各项最近有效结果</p>
          <h2 id="latest-checks-title">八项基础检查结果</h2>
          <p className="section-note">
            {hasIndependentResults
              ? "未纳入最近完整批次的项目保留真实时间。"
              : "八项检查来自同一完整批次，时间统一更新。"}
          </p>
        </div>
      </div>
      <ol className="latest-check-list">
        {checks.map((check) => (
          <li key={check.key}>
            <button type="button" onClick={() => onOpen(check.key)} aria-label={`查看${CHECK_NAMES[check.key]}详情`}>
              <span className="latest-check-copy">
                <strong>{CHECK_NAMES[check.key]}</strong>
              </span>
              <span className="latest-check-meta">
                <span>{formatDateTime(check.checked_at_utc)}{checkSourceLabel(check.source_kind) ? ` · ${checkSourceLabel(check.source_kind)}` : ""}</span>
              <StateMark state={stale ? "UNKNOWN" : check.state} compact labelOverride={!stale && !check.checked_at_utc ? "尚未测试" : undefined} />
              </span>
              <ChevronRight className="latest-check-chevron" aria-hidden="true" size={18} />
            </button>
          </li>
        ))}
        <li>
          <button type="button" onClick={onOpenAuthentication} aria-label="查看SSO 登录认证详情">
            <span className="latest-check-copy">
              <strong>SSO 登录认证</strong>
            </span>
            <span className="latest-check-meta">
              <span>{formatDateTime(authenticatedBrowser?.observed_at_utc)}</span>
              <StateMark state={authenticationState} compact />
            </span>
            <ChevronRight className="latest-check-chevron" aria-hidden="true" size={18} />
          </button>
        </li>
      </ol>
    </section>
  );
}

function AiConnectivitySummary({ check, stale }: { check: CheckSummary; stale: boolean }) {
  const state = stale ? "UNKNOWN" : check.state;
  const hasResult = Boolean(check.checked_at_utc) && !stale;
  return (
    <section className="ai-connectivity-summary" aria-labelledby="ai-summary-title">
      <div className="section-heading">
        <div>
          <h2 id="ai-summary-title">AI 服务连通性</h2>
        </div>
        <a className="text-link" href="#ai-status">查看详细</a>
      </div>
      <div className="ai-summary-card">
        <div className="ai-summary-copy">
          <strong>{hasResult ? check.reason || "最近一次检查已完成。" : "尚未获得有效检查结果。"}</strong>
          <span>{formatDateTime(check.checked_at_utc)}</span>
        </div>
        <StateMark state={state} labelOverride={!stale && !hasResult ? "尚未测试" : undefined} />
      </div>
    </section>
  );
}

function AiStatusPage({ check, stale, onRefresh, refreshing, onQuickTest, quickTestDisabled, quickTestBusy, quickTestLabel, historyRuns }: {
  check: CheckSummary;
  stale: boolean;
  onRefresh: () => void;
  refreshing: boolean;
  onQuickTest: () => void;
  quickTestDisabled: boolean;
  quickTestBusy: boolean;
  quickTestLabel: string;
  historyRuns?: StatusHistoryRun[];
}) {
  const [selectedDay, setSelectedDay] = useState<StatusHistoryDay | null>(null);
  const [selectedModel, setSelectedModel] = useState<{ key: AiModelKey; day: StatusHistoryDay } | null>(null);
  const days = check.history_days ?? [];
  const closeDay = useCallback(() => setSelectedDay(null), []);
  const closeModelDay = useCallback(() => setSelectedModel(null), []);
  const models = AI_MODELS.map((definition) => ({
    ...definition,
    currentState: check.models?.find((model) => model.key === definition.key)?.state ?? "UNKNOWN",
    runs: modelHistoryRuns(historyRuns ?? [], definition.key),
    days: modelHistoryDays(days, historyRuns ?? [], definition.key),
  })).map((model) => ({
    ...model,
    latestResult: latestModelResult(historyRuns ?? [], model.key),
  })).map((model) => ({
    ...model,
    state: model.latestResult?.state ?? model.currentState,
  }));
  const selectedModelRow = models.find((model) => model.key === selectedModel?.key);
  const hasResult = Boolean(check.checked_at_utc);
  const localCredentialsAvailable = canOpenLocalAiCredentials();
  const openAiCredentials = useCallback(() => {
    if (!canOpenLocalAiCredentials()) return;
    const popup = window.open(
      "http://127.0.0.1:43120/ai-credentials.html",
      "cfd-ai-credentials",
      "popup,noopener,noreferrer,width=560,height=680,resizable=yes,scrollbars=yes",
    );
    popup?.focus();
  }, []);
  return (
    <div className="portal-shell">
      <SiteHeader
        refreshing={refreshing}
        onQuickTest={onQuickTest}
        quickTestDisabled={quickTestDisabled}
        quickTestBusy={quickTestBusy}
        quickTestLabel={quickTestLabel}
      />
      <main className="portal-main ai-status-page">
        <a className="back-link" href="/">← 返回服务状态</a>
        {stale ? (
          <div className="stale-notice" role="alert">
            <span>当前无法确认最新状态，页面正保留上一次记录。</span>
            <button type="button" onClick={onRefresh} disabled={refreshing}><RotateCcw aria-hidden="true" size={15} />{refreshing ? "正在重试" : "立即重试"}</button>
          </div>
        ) : null}
        <section className="latest-checks-section ai-latest-models-section" aria-labelledby="ai-latest-models-title">
          <div className="section-heading">
             <div><p className="eyebrow">各项最近有效结果</p><h2 id="ai-latest-models-title">各个模型最近一次测试情况</h2><p className="section-note">显示每个模型最近一次已形成终态的测试；未执行的新批次不会覆盖已有结果。</p></div>
             {localCredentialsAvailable ? (
               <button type="button" className="secondary-button ai-credentials-button" onClick={openAiCredentials}>配置 API Key</button>
             ) : (
               <span className="ai-credentials-local-only">API Key 配置请在本机打开状态门户</span>
             )}
          </div>
          <div className="latest-check-list ai-model-latest-list">
            {models.map((model) => (
              <div key={model.key} className="ai-model-latest-row">
                <span className="latest-check-copy"><strong>{model.name}</strong></span>
                <span className="latest-check-meta">
                  <span>{formatDateTime(model.latestResult?.ended_at_utc ?? model.latestResult?.started_at_utc)}</span>
                  <StateMark
                    state={stale ? "UNKNOWN" : model.latestResult?.state ?? model.currentState}
                    compact
                    labelOverride={!stale && !model.latestResult && !hasResult ? "尚未测试" : undefined}
                  />
                </span>
              </div>
            ))}
          </div>
        </section>
        <section className="ai-history-section" aria-labelledby="ai-model-history-title">
          <div className="section-heading">
             <div><p className="eyebrow">模型每日状态</p><h2 id="ai-model-history-title">各个模型的每日状态历史</h2><p className="section-note">每日状态按模型独立保留；每天内部按每次测试细分；点击日期查看当天记录。</p></div>
          </div>
          <ol className="ai-model-list">
            {models.map((model) => (
              <li key={model.key} aria-label={model.name}>
                <div className="ai-model-current">
                  <div className="ai-model-current-copy">
                    <strong>{model.name}</strong>
                    <span className="ai-model-latest">最近测试：{formatDateTime(model.latestResult?.ended_at_utc ?? model.latestResult?.started_at_utc)}</span>
                  </div>
                  <StateMark
                    state={stale ? "UNKNOWN" : model.latestResult?.state ?? model.currentState}
                    compact
                    labelOverride={!stale && !model.latestResult && !hasResult ? "尚未测试" : undefined}
                  />
                </div>
                <HistoryBar days={model.days} segments={model.runs} stale={stale} label={model.name} heading="状态历史" onDayClick={(day) => setSelectedModel({ key: model.key, day })} />
              </li>
            ))}
          </ol>
        </section>
        <section className="ai-history-section" aria-labelledby="ai-history-title">
          <div className="section-heading">
            <div><p className="eyebrow">整体状态</p><h2 id="ai-history-title">最近 14 天 AI 服务状态</h2><p className="section-note">整体验收结果与逐模型状态分开显示；点击日期查看当天记录。</p></div>
          </div>
          <div className="status-history-panel ai-history-panel">
            <HistoryBar days={days} stale={stale} label="AI 服务连通性" onDayClick={setSelectedDay} />
          </div>
        </section>
      </main>
      {selectedDay ? (
        <DayHistoryDialog
          day={selectedDay}
          checks={[check]}
          authenticatedBrowser={null}
          selectedCheckKey="ai-service-connectivity"
          stale={stale}
          includeAi
          historyRuns={historyRuns}
          onClose={closeDay}
        />
      ) : null}
      {selectedModel && selectedModelRow ? (
        <DayHistoryDialog
          day={selectedModel.day}
          checks={[{ ...check, name: selectedModelRow.name, state: selectedModelRow.state, history_days: selectedModelRow.days }]}
          authenticatedBrowser={null}
          selectedCheckKey="ai-service-connectivity"
          stale={stale}
          includeAi
          historyRuns={modelHistoryRuns(historyRuns ?? [], selectedModel.key)}
          onClose={closeModelDay}
        />
      ) : null}
    </div>
  );
}

function authenticationHistoryDays(
  overviewDays: StatusHistoryDay[],
  historyRuns: StatusHistoryRun[],
  authenticatedBrowser: StatusOverview["authenticated_browser"],
): StatusHistoryDay[] {
  const entries = historyRuns
    .flatMap((run) => run.checks.some((check) => check.key === "sso-authentication")
      ? [{ date: toShanghaiDateKey(run.ended_at_utc ?? run.started_at_utc), state: run.state }]
      : [])
    .filter((entry): entry is { date: string; state: StatusHistoryDay["state"] } => Boolean(entry.date));
  const currentDate = toShanghaiDateKey(authenticatedBrowser?.observed_at_utc);
  if (currentDate && !entries.some((entry) => entry.date === currentDate))
    entries.push({ date: currentDate, state: loginState(authenticatedBrowser!) });
  return overviewDays.slice(-14).map((day) => {
    const dayEntries = entries.filter((entry) => entry.date === day.date);
    const healthyRuns = dayEntries.filter((entry) => entry.state === "HEALTHY").length;
    const attentionRuns = dayEntries.filter((entry) => entry.state === "ATTENTION").length;
    const checkingRuns = dayEntries.filter((entry) => entry.state === "CHECKING").length;
    const unknownRuns = dayEntries.filter((entry) => entry.state === "UNKNOWN").length;
    const state = attentionRuns > 0 ? "ATTENTION"
      : checkingRuns > 0 ? "CHECKING"
        : healthyRuns > 0 && unknownRuns === 0 ? "HEALTHY"
          : "UNKNOWN";
    return {
      date: day.date,
      state,
      total_runs: dayEntries.length,
      healthy_runs: healthyRuns,
      attention_runs: attentionRuns,
      checking_runs: checkingRuns,
      unknown_runs: unknownRuns,
    };
  });
}

function StatusHistorySection({ overviewDays, checks, authenticatedBrowser, historyRuns, stale, onDayClick }: {
  overviewDays: StatusHistoryDay[];
  checks: CheckSummary[];
  authenticatedBrowser: StatusOverview["authenticated_browser"];
  historyRuns: StatusHistoryRun[];
  stale: boolean;
  onDayClick: (day: StatusHistoryDay, selectedCheckKey: DayHistoryCheckKey | null) => void;
}) {
  const authDays = authenticationHistoryDays(overviewDays, historyRuns, authenticatedBrowser);
  const histories = [
    ...checks.map((check) => ({
      key: check.key,
      name: CHECK_NAMES[check.key],
      state: check.state,
      days: check.history_days ?? [],
      hint: null,
    })),
    {
      key: "sso-authentication",
      name: "SSO 登录认证",
      state: authenticatedBrowser ? loginState(authenticatedBrowser) : "UNKNOWN" as const,
      days: authDays,
      hint: "点击日期查看每小时认证记录；没有可验证结果的小时显示未知。",
    },
  ];
  return (
    <section className="status-history-section" aria-labelledby="history-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow">状态历史</p>
          <h2 id="history-title">近期每日运行情况</h2>
        </div>
      </div>
      <div className="status-history-panel">
        <HistoryBar days={overviewDays} stale={stale} onDayClick={(day) => onDayClick(day, null)} />
        <div className="component-history-list" aria-label="各测试项状态历史">
          {histories.map((history) => (
            <details className="component-history" key={history.key}>
              <summary>
                <span className="component-history-name">{history.name}</span>
                <StateMark
                  state={stale ? "UNKNOWN" : history.state}
                  compact
                  labelOverride={!stale && history.days.length > 0 && history.days.every((day) => day.total_runs === 0) ? "尚未测试" : undefined}
                />
                <span className="component-history-count">
                  {history.days.reduce((count, day) => count + day.total_runs, 0)} 次
                </span>
                <ChevronDown className="component-history-chevron" aria-hidden="true" size={18} />
              </summary>
              <div className="component-history-body">
                <HistoryBar
                  days={history.days}
                  stale={stale}
                  compact
                  label={`${history.name}历史`}
                  onDayClick={(day) => onDayClick(day, history.key as DayHistoryCheckKey)}
                />
                {history.hint ? <p className="component-history-hint">{history.hint}</p> : null}
              </div>
            </details>
          ))}
        </div>
      </div>
    </section>
  );
}

export function App() {
  const { data, error, initialLoading, refreshing, refresh } = useStatusOverview();
  const [quickTestState, setQuickTestState] = useState<"idle" | "starting" | "running">("idle");
  const [quickTestStatusLoading, setQuickTestStatusLoading] = useState(true);
  const [quickTestCooldownUntil, setQuickTestCooldownUntil] = useState<number | null>(null);
  const [quickTestNow, setQuickTestNow] = useState(() => Date.now());
  const [quickTestMessage, setQuickTestMessage] = useState<string | null>(null);
  const [aiPage, setAiPage] = useState(() => window.location.hash === "#ai-status");
  const [selectedCheck, setSelectedCheck] = useState<CheckKey | null>(null);
  const [selectedHistory, setSelectedHistory] = useState<{
    day: StatusHistoryDay;
    selectedCheckKey: DayHistoryCheckKey | null;
  } | null>(null);
  const [authenticationOpen, setAuthenticationOpen] = useState(false);
  const closeDialog = useCallback(() => setSelectedCheck(null), []);
  const closeHistoryDay = useCallback(() => setSelectedHistory(null), []);
  const closeAuthenticationDialog = useCallback(() => setAuthenticationOpen(false), []);

  useEffect(() => {
    let cancelled = false;
    void getQuickTestStatus().then((status) => {
      if (!cancelled && status.retry_after_seconds > 0)
        setQuickTestCooldownUntil(Date.now() + status.retry_after_seconds * 1000);
    }).catch(() => {
      // The POST endpoint remains authoritative if the advisory status read fails.
    }).finally(() => {
      if (!cancelled) setQuickTestStatusLoading(false);
    });
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
    if (!quickTestCooldownUntil) return;
    const timer = window.setInterval(() => {
      const now = Date.now();
      setQuickTestNow(now);
      if (now >= quickTestCooldownUntil) setQuickTestCooldownUntil(null);
    }, 1000);
    return () => window.clearInterval(timer);
  }, [quickTestCooldownUntil]);

  const quickTestCooldownSeconds = quickTestCooldownUntil
    ? Math.max(0, Math.ceil((quickTestCooldownUntil - quickTestNow) / 1000))
    : 0;
  const quickTestLabel = quickTestStatusLoading
    ? "正在读取…"
    : quickTestState === "starting"
      ? "正在启动…"
      : quickTestState === "running"
        ? "检查进行中…"
        : quickTestCooldownSeconds > 0
          ? `冷却中（${quickTestCooldownSeconds} 秒）`
          : "运行一键测试";
  const quickTestDisabled = quickTestStatusLoading || quickTestState !== "idle" || quickTestCooldownSeconds > 0;

  const runQuickTest = useCallback(async () => {
    if (quickTestDisabled) return;
    setQuickTestMessage(null);
    setQuickTestState("starting");
    try {
      const started = await startQuickTest();
      setQuickTestCooldownUntil(Date.now() + 5 * 60 * 1000);
      setQuickTestState("running");
      const result = await waitForQuickTestTerminal(started);
      if (result.terminal) {
        setQuickTestMessage(result.run.state === "PASSED" ? "一键测试已完成，最近状态已更新。" : "一键测试已完成，请查看最新状态。" );
      } else {
        setQuickTestMessage("一键测试仍在后台进行，当前结果尚未形成终态；页面会继续更新状态。" );
      }
      await refresh();
    } catch (requestError) {
      if (requestError instanceof QuickTestApiError && requestError.status === 429) {
        const seconds = Math.max(1, requestError.retryAfterSeconds ?? 300);
        setQuickTestCooldownUntil(Date.now() + seconds * 1000);
      }
      setQuickTestMessage(requestError instanceof Error ? requestError.message : "一键测试启动失败，请稍后重试。");
    } finally {
      setQuickTestState("idle");
    }
  }, [quickTestDisabled, refresh]);

  useEffect(() => {
    const onHashChange = () => setAiPage(window.location.hash === "#ai-status");
    window.addEventListener("hashchange", onHashChange);
    return () => window.removeEventListener("hashchange", onHashChange);
  }, []);

  const allChecks = useMemo(() => {
    const byKey = new Map(data?.checks.map((check) => [check.key, check]));
    return CHECK_KEYS.map((key) => byKey.get(key) ?? UNKNOWN_CHECK(key));
  }, [data]);
  const aiCheck = allChecks.find((check) => check.key === "ai-service-connectivity") ?? UNKNOWN_CHECK("ai-service-connectivity");
  const checks = allChecks.filter((check) => check.key !== "ai-service-connectivity");
  if (initialLoading && !data) {
    return (
      <div className="portal-shell">
        <SiteHeader refreshing={refreshing} onQuickTest={() => void runQuickTest()} quickTestDisabled={quickTestDisabled} quickTestLabel={quickTestLabel} quickTestBusy={quickTestState !== "idle"} />
        <PortalSkeleton />
      </div>
    );
  }

  if (!data) {
    return (
      <div className="portal-shell">
        <SiteHeader refreshing={refreshing} onQuickTest={() => void runQuickTest()} quickTestDisabled={quickTestDisabled} quickTestLabel={quickTestLabel} quickTestBusy={quickTestState !== "idle"} />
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
  if (aiPage) {
    return (
      <AiStatusPage
        check={aiCheck}
        stale={stale}
        onRefresh={() => void refresh()}
        refreshing={refreshing}
        onQuickTest={() => void runQuickTest()}
        quickTestDisabled={quickTestDisabled}
        quickTestBusy={quickTestState !== "idle"}
        quickTestLabel={quickTestLabel}
        historyRuns={data.history_runs}
      />
    );
  }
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
  // The environment flags describe current service/schedule readiness, which
  // can remain degraded because of an older suspended schedule even after a
  // newer manual batch has completed cleanly. For this user-facing card, the
  // latest public check results and their evidence are the more useful truth.
  const latestChecksHealthy = allChecks.length === CHECK_KEYS.length &&
    allChecks.every((check) => check.state === "HEALTHY" && Boolean(check.checked_at_utc));
  const runtimeReady = latestChecksHealthy
    ? data.evidence_healthy
    : data.environment_ready && data.evidence_healthy;
  const runtimeEvidence = stale || data.state === "UNKNOWN"
    ? "状态未知"
    : runtimeReady
      ? "均就绪"
      : latestChecksHealthy || data.environment_ready || data.evidence_healthy
        ? "部分需关注"
      : "需关注";
  const recentThreeDays = (data.history_days ?? []).slice(-3);
  const recentThreeDayRuns = recentThreeDays.reduce((sum, day) => sum + day.total_runs, 0);
  const recentThreeDayHealthyRuns = recentThreeDays.reduce((sum, day) => sum + day.healthy_runs, 0);
  const authenticatedResultCount = data.authenticated_browser && loginState(data.authenticated_browser) !== "UNKNOWN" ? 1 : 0;
  const resultCoverage = data.covered_checks + authenticatedResultCount;
  const totalResultCount = data.total_checks + 1;
  return (
    <div className="portal-shell">
      <SiteHeader onQuickTest={() => void runQuickTest()} quickTestDisabled={quickTestDisabled} quickTestLabel={quickTestLabel} quickTestBusy={quickTestState !== "idle"} refreshing={refreshing} />
      <main className="portal-main">
        {quickTestMessage ? <div className="quick-test-notice" role="status">{quickTestMessage}<button type="button" onClick={() => setQuickTestMessage(null)}>关闭</button></div> : null}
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
              <h1 id="metrics-title">一眼判断运行情况</h1>
            </div>
          </div>
          <div className="metrics-grid">
            <MetricCard
              icon={CheckCheck}
              label="已获得结果"
              value={`${resultCoverage} 项 / 共 ${totalResultCount} 项`}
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
        </section>

        <LatestCheckResults
          checks={checks}
          authenticatedBrowser={data.authenticated_browser}
          stale={stale}
          onOpen={setSelectedCheck}
          onOpenAuthentication={() => setAuthenticationOpen(true)}
        />

        <AiConnectivitySummary check={aiCheck} stale={stale} />

        <StatusHistorySection
          overviewDays={data.history_days ?? []}
          checks={checks}
          authenticatedBrowser={data.authenticated_browser}
          historyRuns={data.history_runs ?? []}
          stale={stale}
          onDayClick={(day, selectedCheckKey) => setSelectedHistory({ day, selectedCheckKey })}
        />

      </main>

      {selectedCheck ? <CheckDetailDialog checkKey={selectedCheck} onClose={closeDialog} /> : null}
      {authenticationOpen ? (
        <AuthenticationDetailDialog status={data.authenticated_browser} stale={stale} onClose={closeAuthenticationDialog} />
      ) : null}
      {selectedHistory ? (
        <DayHistoryDialog
          day={selectedHistory.day}
          checks={checks}
          authenticatedBrowser={data.authenticated_browser}
          selectedCheckKey={selectedHistory.selectedCheckKey}
          stale={stale}
          onClose={closeHistoryDay}
          includeAi={false}
          historyRuns={data.history_runs}
        />
      ) : null}
    </div>
  );
}

function SiteHeader({ refreshing, onQuickTest, quickTestDisabled = false, quickTestBusy = false, quickTestLabel = "运行一键测试" }: {
  refreshing: boolean;
  onQuickTest?: () => void;
  quickTestDisabled?: boolean;
  quickTestBusy?: boolean;
  quickTestLabel?: string;
}) {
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
          {onQuickTest ? <button type="button" className="header-quick-test-button" onClick={onQuickTest} disabled={quickTestDisabled} aria-busy={quickTestBusy}>{quickTestLabel}</button> : null}
          <span className={`refresh-indicator${refreshing ? " is-active" : ""}`} aria-live="polite">
            <span aria-hidden="true" />
            {refreshing ? "正在更新" : "每 30 秒更新"}
          </span>
        </div>
      </div>
    </header>
  );
}
