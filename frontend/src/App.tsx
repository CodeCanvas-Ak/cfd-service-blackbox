import { useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { QueryClient, QueryClientProvider, useQueryClient } from "@tanstack/react-query";
import { Activity, AlertTriangle, CheckCircle2, CircleAlert, Clock3, Gauge, LockKeyhole, RefreshCw, ShieldCheck } from "lucide-react";
import type { BlackboxHistoryWarning, BlackboxRun, BlackboxTerminalRunState } from "./api/types";
import { AppShell } from "./components/AppShell";
import { EmptyState } from "./components/EmptyState";
import { ErrorState } from "./components/ErrorState";
import { LoadingState } from "./components/LoadingState";
import { StateBadge } from "./components/StateBadge";
import { ScenarioCard } from "./features/scenarios/ScenarioCard";
import { AcceptanceSuitePanel } from "./features/scenarios/AcceptanceSuitePanel";
import { getScenarioPresentation } from "./features/scenarios/scenarioPresentation";
import { RunDetailDialog } from "./features/runs/RunDetailDialog";
import { ScenarioRunSummary } from "./features/runs/ScenarioRunSummary";
import { RunComparisonPanel } from "./features/runs/RunComparisonPanel";
import { StepResult } from "./features/runs/StepResult";
import { ScheduleStatus } from "./features/schedules/ScheduleStatus";
import { useResumeSchedule, useRevokeScheduleAuthorization, useScheduleOccurrences, useSchedules, useUpdateSchedule } from "./features/schedules/useSchedules";
import { AcceptanceBatchesPage } from "./features/acceptance/AcceptanceBatchesPage";
import { useAcceptanceBatches, useCreateAcceptanceBatch, useUpdateAcceptanceTrack } from "./features/acceptance/useAcceptanceBatches";
import { useBlackboxStatus } from "./hooks/useBlackboxStatus";
import { useAuthMonitorStatus } from "./hooks/useAuthMonitorStatus";
import { useScenarios } from "./hooks/useScenarios";
import { useRuns, useRunHistory, useCreateRun } from "./hooks/useRuns";
import { useActiveRunPolling } from "./hooks/useActiveRunPolling";
import { blockedReasonLabels, countStepStates, formatDateTime, formatDuration, getStateLabel, isTerminalState, normalizeState, sortRuns } from "./constants/states";
import { AutomatedSuiteScheduleId } from "./api/types";
import { blackboxApi } from "./api/blackboxApi";
import { ApiError } from "./api/client";
import { AuthenticatedMonitorStatus } from "./features/authentication/AuthenticatedMonitorStatus";
import { isAuthenticatedBrowserSessionReady, isScenarioEnabledForSession } from "./features/authentication/authenticationGate";

const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 2_000 } } });
const dashboardSections = ["overview", "scenarios", "schedules", "runs", "comparison", "evidence"] as const;
type DashboardSection = (typeof dashboardSections)[number];

function sectionFromHash(): DashboardSection {
  const candidate = window.location.hash.replace(/^#/, "");
  if (candidate === "acceptance") return "evidence";
  return dashboardSections.includes(candidate as DashboardSection) ? candidate as DashboardSection : "overview";
}

function HistoryWarnings({ warnings }: { warnings?: BlackboxHistoryWarning[] }) {
  if (!warnings?.length) return null;
  return <section className="history-warning" role="status"><CircleAlert size={16} aria-hidden="true" /><div><strong>{warnings.length} 条历史运行未纳入可复核列表</strong><p>这些记录因最终证据缺失或完整性校验失败已被隔离，不能作为当前结论。</p><ul>{warnings.slice(0, 3).map((warning, index) => <li key={`${warning.run_id || warning.code}-${index}`}>{warning.message || warning.reason || warning.code || "证据不可复核"}</li>)}</ul></div></section>;
}

function Dashboard() {
  const [activeSection, setActiveSection] = useState<DashboardSection>(sectionFromHash);
  const status = useBlackboxStatus();
  const authMonitor = useAuthMonitorStatus();
  const scenarios = useScenarios();
  const runsQuery = useRuns();
  const schedules = useSchedules(activeSection === "schedules");
  const scheduleOccurrences = useScheduleOccurrences(AutomatedSuiteScheduleId, activeSection === "schedules");
  const acceptanceBatches = useAcceptanceBatches();
  const createAcceptanceBatch = useCreateAcceptanceBatch();
  const updateAcceptanceTrack = useUpdateAcceptanceTrack();
  const updateSchedule = useUpdateSchedule();
  const revokeScheduleAuthorization = useRevokeScheduleAuthorization();
  const resumeSchedule = useResumeSchedule();
  const createRun = useCreateRun();
  const queryClient = useQueryClient();
  const [selectedRunId, setSelectedRunId] = useState<string | null>(null);
  const [selectedRunSnapshot, setSelectedRunSnapshot] = useState<BlackboxRun | null>(null);
  const [scenarioFilter, setScenarioFilter] = useState("ALL");
  const [stateFilter, setStateFilter] = useState("ALL");
  const [search, setSearch] = useState("");
  const [startedFrom, setStartedFrom] = useState("");
  const [startedTo, setStartedTo] = useState("");
  const [pendingScenarioId, setPendingScenarioId] = useState<string | null>(null);
  const [runAllActive, setRunAllActive] = useState(false);
  const [quickTestState, setQuickTestState] = useState<"idle" | "starting" | "running">("idle");
  const [quickTestStatusLoading, setQuickTestStatusLoading] = useState(true);
  const [quickTestCooldownUntil, setQuickTestCooldownUntil] = useState<number | null>(null);
  const [quickTestNow, setQuickTestNow] = useState(() => Date.now());
  const [actionError, setActionError] = useState<string | null>(null);
  const [refreshedAt, setRefreshedAt] = useState<string | null>(null);
  const activeId = status.data?.active_run_id;
  const activeQuery = useActiveRunPolling(activeId);
  const scenarioItems = scenarios.data || [];
  const scenarioTitles = useMemo(() => new Map((scenarios.data || []).map((scenario) => [scenario.id, getScenarioPresentation(scenario).title])), [scenarios.data]);
  const suiteScenario = scenarioItems.find((scenario) => scenario.is_suite === true);
  const individualScenarioItems = scenarioItems.filter((scenario) => scenario.is_suite !== true);
  const runs = useMemo(() => sortRuns(runsQuery.data?.runs || []), [runsQuery.data?.runs]);
  const historyQuery = useRunHistory({
    page_size: 50,
    scenario_id: scenarioFilter === "ALL" ? undefined : scenarioFilter,
    states: stateFilter === "ALL" ? undefined : [stateFilter as BlackboxTerminalRunState],
    started_from_utc: startedFrom ? `${startedFrom}:00.000Z` : undefined,
    started_to_utc: startedTo ? `${startedTo}:59.999Z` : undefined,
  });
  const historyRuns = useMemo(() => sortRuns(historyQuery.runs), [historyQuery.runs]);
  const latest = activeId ? activeQuery.data : runs[0];
  const latestByScenario = useMemo(() => { const map = new Map<string, BlackboxRun>(); for (const run of runs) if (!map.has(run.scenario_id)) map.set(run.scenario_id, run); return map; }, [runs]);
  const recentRunsByScenario = useMemo(() => { const map = new Map<string, BlackboxRun[]>(); for (const run of runs) { const recent = map.get(run.scenario_id) || []; if (recent.length < 5) { recent.push(run); map.set(run.scenario_id, recent); } } return map; }, [runs]);
  const activeRun = activeQuery.data ?? (selectedRunSnapshot?.run_id === activeId ? selectedRunSnapshot : null);
  const selected = selectedRunId ? (activeQuery.data?.run_id === selectedRunId ? activeQuery.data : historyRuns.find((run) => run.run_id === selectedRunId) || runs.find((run) => run.run_id === selectedRunId) || (selectedRunSnapshot?.run_id === selectedRunId ? selectedRunSnapshot : null)) : null;
  const unknownRunId = activeId && selectedRunId === activeId && !selected ? activeId : null;
  const filtered = historyRuns.filter((run) => { const haystack = `${run.run_id} ${run.scenario_id} ${scenarioTitles.get(run.scenario_id) || ""} ${run.message || ""} ${run.observed_code || ""}`.toLowerCase(); return !search || haystack.includes(search.toLowerCase()); });
  const committedHistoryIsFiltered = Boolean(historyQuery.committedQuery?.scenario_id || historyQuery.committedQuery?.states?.length || historyQuery.committedQuery?.started_from_utc || historyQuery.committedQuery?.started_to_utc);
  const historyIsFiltered = committedHistoryIsFiltered || Boolean(search.trim());
  const counts = countStepStates(latest?.steps || []);
  const localReady = status.data?.state === "READY" && status.data?.service === "online";
  const gateMode = status.isLoading ? "loading" : status.error ? "error" : localReady ? "ready" : "blocked";
  const targetAccessAuthorized = status.data?.target_access_enabled === true;
  const targetServiceConfigured = status.data?.target_service_configured === true;
  const readonlyAccessAuthorized = status.data?.readonly_access_enabled === true;
  const authenticatedBrowserSessionReady = isAuthenticatedBrowserSessionReady(authMonitor.data);
  const targetReady = targetAccessAuthorized && targetServiceConfigured;
  const gateReason = status.data?.readonly_access_blocked_reason ? blockedReasonLabels[status.data.readonly_access_blocked_reason] || "Executor/Command 场景当前未获授权。" : status.data?.target_access_blocked_reason ? blockedReasonLabels[status.data.target_access_blocked_reason] || "当前目标访问未获授权。" : null;
  const statusMessage = status.error ? (status.data ? "本次读取失败，以下指标保留上次已读取状态。" : status.error instanceof Error ? status.error.message : "本机服务状态读取失败。") : gateReason || "状态、场景和历史均通过同源 API 读取。";
  const quickTestCooldownSeconds = quickTestCooldownUntil ? Math.max(0, Math.ceil((quickTestCooldownUntil - quickTestNow) / 1000)) : 0;

  useEffect(() => {
    let cancelled = false;
    void blackboxApi.getQuickTestStatus().then((quickStatus) => {
      if (!cancelled && quickStatus.retry_after_seconds > 0) {
        setQuickTestCooldownUntil(Date.now() + quickStatus.retry_after_seconds * 1000);
      }
    }).catch(() => {
      // The status endpoint is advisory; the POST endpoint remains authoritative.
    }).finally(() => {
      if (!cancelled) setQuickTestStatusLoading(false);
    });
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
    if (!quickTestCooldownUntil) return;
    const timer = window.setInterval(() => setQuickTestNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [quickTestCooldownUntil]);
  useEffect(() => {
    if (activeQuery.data && isTerminalState(activeQuery.data.state)) {
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "runs"] });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "status"] });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "scenarios"] });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "schedules"] });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "acceptance-batches"] });
      void queryClient.invalidateQueries({ queryKey: ["blackbox", "auth-monitor-status"] });
    }
  }, [activeQuery.data, queryClient]);
  useEffect(() => {
    const syncSection = () => {
      const legacyAcceptanceHash = window.location.hash === "#acceptance";
      const section = sectionFromHash();
      const expectedHash = `#${section}`;
      if (window.location.hash !== expectedHash) window.history.replaceState(null, "", `${window.location.pathname}${window.location.search}${expectedHash}`);
      setActiveSection(section);
      if (legacyAcceptanceHash) window.requestAnimationFrame(() => {
        const materials = document.getElementById("acceptance-materials");
        if (typeof materials?.scrollIntoView === "function") materials.scrollIntoView({ block: "start", behavior: "auto" });
      });
      else window.scrollTo({ top: 0, behavior: "auto" });
    };
    syncSection();
    window.addEventListener("hashchange", syncSection);
    window.addEventListener("popstate", syncSection);
    return () => { window.removeEventListener("hashchange", syncSection); window.removeEventListener("popstate", syncSection); };
  }, []);

  const refresh = async () => { setActionError(null); const results = await Promise.allSettled([status.refetch(), authMonitor.refetch(), scenarios.refetch(), runsQuery.refetch(), historyQuery.refetch(), schedules.refetch(), acceptanceBatches.refetch()]); if (results.some((result) => result.status === "rejected" || result.value.isError)) setActionError("最新数据读取失败，请稍后重试。"); else setRefreshedAt(new Date().toLocaleTimeString("zh-CN", { hour12: false })); };
  const runScenario = (id: string) => { if (activeId || pendingScenarioId || runAllActive || createRun.isPending) return; setActionError(null); setPendingScenarioId(id); void createRun.mutateAsync({ scenario_id: id }).then((run) => { setSelectedRunSnapshot(run); setSelectedRunId(run.run_id); }).catch((error: unknown) => setActionError(error instanceof Error ? error.message : "创建运行失败，请稍后重试。")).finally(() => setPendingScenarioId(null)); };
  const runQuickTest = async () => {
    if (quickTestStatusLoading || activeId || pendingScenarioId || runAllActive || createRun.isPending || quickTestState !== "idle" || quickTestCooldownSeconds > 0 || !suiteScenario) return;
    setActionError(null);
    setQuickTestState("starting");
    try {
      const started = await blackboxApi.startQuickTest();
      setQuickTestCooldownUntil(Date.now() + 5 * 60 * 1000);
      setSelectedRunSnapshot(started);
      setSelectedRunId(started.run_id);
      setQuickTestState("running");
      let current = started;
      while (!isTerminalState(current.state)) {
        await new Promise((resolve) => window.setTimeout(resolve, 800));
        current = await blackboxApi.getRun(started.run_id);
        setSelectedRunSnapshot(current);
      }
      if (normalizeState(current.state) !== "PASSED") setActionError(`一键测试已结束：${current.message || "本次完整检查需要关注。"}`);
      try {
        await blackboxApi.runAuthMonitor();
      } catch (error: unknown) {
        setActionError((message) => message || (error instanceof Error ? `完整检查已结束，但 SSO 登录认证检测未启动：${error.message}` : "完整检查已结束，但 SSO 登录认证检测未启动。"));
      }
    } catch (error: unknown) {
      if (error instanceof ApiError && error.status === 429) {
        const retryAfter = typeof error.payload?.retry_after_seconds === "number" ? error.payload.retry_after_seconds : 300;
        setQuickTestCooldownUntil(Date.now() + Math.max(1, retryAfter) * 1000);
      }
      setActionError(error instanceof Error ? error.message : "一键测试启动失败，请稍后重试。");
    } finally {
      setQuickTestState("idle");
      await Promise.all([runsQuery.refetch(), historyQuery.refetch(), status.refetch(), authMonitor.refetch(), scenarios.refetch(), acceptanceBatches.refetch()]);
    }
  };
  const runAllScenarios = async () => {
    if (activeId || pendingScenarioId || runAllActive || createRun.isPending || !suiteScenario) return;
    const includedIds = new Set(suiteScenario.included_scenario_ids || []);
    if (!isScenarioEnabledForSession(suiteScenario, authenticatedBrowserSessionReady)) return;
    const scenarioIds = [suiteScenario.id, ...individualScenarioItems.filter((scenario) => isScenarioEnabledForSession(scenario, authenticatedBrowserSessionReady) && !includedIds.has(scenario.id)).map((scenario) => scenario.id)];
    setActionError(null);
    setRunAllActive(true);
    let suiteStarted = false;
    try {
      for (const scenarioId of scenarioIds) {
        if (scenarioId === suiteScenario.id) suiteStarted = true;
        setPendingScenarioId(scenarioId);
        const started = await createRun.mutateAsync({ scenario_id: scenarioId });
        setSelectedRunSnapshot(started);
        setSelectedRunId(started.run_id);
        let current = started;
        while (!isTerminalState(current.state)) {
          await new Promise((resolve) => window.setTimeout(resolve, 800));
          const refreshed = await blackboxApi.getRun(started.run_id);
          if (!refreshed) throw new Error("运行结果暂时无法读取，完整检查已停止。");
          current = refreshed;
          setSelectedRunSnapshot(current);
        }
        if (normalizeState(current.state) !== "PASSED") {
          setActionError(`完整检查已在“${scenarioTitles.get(scenarioId) || scenarioId}”停止：${current.message || "该检查未通过，后续场景未启动。"}`);
          break;
        }
        let activeCleared = false;
        for (let attempt = 0; attempt < 20; attempt += 1) {
          const statusResult = await status.refetch();
          if (!statusResult.data?.active_run_id) { activeCleared = true; break; }
          await new Promise((resolve) => window.setTimeout(resolve, 200));
        }
        if (!activeCleared) throw new Error("上一项检查仍在收尾，完整检查已停止。");
      }
    } catch (error: unknown) {
      setActionError(error instanceof Error ? error.message : "完整检查创建失败，后续场景未启动。");
    } finally {
      setPendingScenarioId(null);
      setRunAllActive(false);
      if (suiteStarted) {
        try {
          await blackboxApi.runAuthMonitor();
        } catch (error: unknown) {
          setActionError((current) => current || (error instanceof Error ? `完整检查已结束，但 SSO 登录认证检测未启动：${error.message}` : "完整检查已结束，但 SSO 登录认证检测未启动。"));
        }
      }
      await Promise.all([
        runsQuery.refetch(),
        historyQuery.refetch(),
        status.refetch(),
        authMonitor.refetch(),
        scenarios.refetch(),
        acceptanceBatches.refetch(),
      ]);
    }
  };
  const viewRun = (runId: string) => {
    const loaded = historyRuns.find((run) => run.run_id === runId) || runs.find((run) => run.run_id === runId) || (activeQuery.data?.run_id === runId ? activeQuery.data : null);
    if (loaded) { setSelectedRunSnapshot(loaded); setSelectedRunId(runId); return; }
    setActionError(null);
    void blackboxApi.getRun(runId).then((run) => { setSelectedRunSnapshot(run); setSelectedRunId(runId); }).catch((reason: unknown) => setActionError(reason instanceof Error ? reason.message : "运行结果读取失败，请稍后重试。"));
  };
  const clearFilters = () => { setScenarioFilter("ALL"); setStateFilter("ALL"); setSearch(""); setStartedFrom(""); setStartedTo(""); };
  const passedCount = counts.PASSED || 0;
  const attentionCount = Math.max((latest?.steps?.length || 0) - passedCount, 0);
  const latestScenarioTitle = latest ? scenarioTitles.get(latest.scenario_id) || "未识别的检查场景" : null;
  const activeScenarioTitle = activeRun ? scenarioTitles.get(activeRun.scenario_id) || "未识别的检查场景" : null;
  const navigateSection = (section: string) => {
    const next = dashboardSections.includes(section as DashboardSection) ? section as DashboardSection : "overview";
    window.history.pushState(null, "", `${window.location.pathname}${window.location.search}#${next}`);
    setActiveSection(next);
    window.scrollTo({ top: 0, behavior: "auto" });
  };

  const quickTestLabel = quickTestStatusLoading ? "正在读取…" : quickTestState === "starting" ? "正在启动…" : quickTestState === "running" ? "一键测试进行中" : quickTestCooldownSeconds > 0 ? `冷却中（${quickTestCooldownSeconds} 秒）` : "运行一键测试";
  const quickTestDisabled = Boolean(quickTestStatusLoading || activeId || pendingScenarioId || runAllActive || createRun.isPending || quickTestState !== "idle" || quickTestCooldownSeconds > 0 || !suiteScenario);
  return <AppShell activeSection={activeSection} onNavigate={navigateSection} onQuickTest={() => void runQuickTest()} quickTestDisabled={quickTestDisabled} quickTestBusy={quickTestState !== "idle"} quickTestLabel={quickTestLabel} onRefresh={refresh} refreshing={status.isFetching || authMonitor.isFetching || scenarios.isFetching || runsQuery.isFetching || historyQuery.isFetching || schedules.isFetching || acceptanceBatches.isFetching} lastUpdated={refreshedAt ? `更新时间 ${refreshedAt}` : undefined}>
    {actionError && <div className="inline-alert" role="alert"><CircleAlert size={16} /><span>{actionError}</span><button type="button" className="button-quiet" onClick={() => setActionError(null)}>关闭</button></div>}
    <div className="module-page" hidden={activeSection !== "overview"}>
    <section id="overview" className="page-intro"><div><span className="eyebrow">QUALITY OVERVIEW</span><h1>质量总览</h1></div></section>
    <HistoryWarnings warnings={runsQuery.data?.warnings} />
    <section className={`gate-banner ${gateMode}`}><div className="gate-icon">{gateMode === "error" ? <AlertTriangle size={19} /> : gateMode === "loading" ? <RefreshCw size={18} className="spin" /> : localReady ? <ShieldCheck size={19} /> : <LockKeyhole size={19} />}</div><div><p className="gate-title">{gateMode === "loading" ? "正在读取本机服务状态" : gateMode === "error" ? "本机服务状态读取失败" : localReady ? "本机服务在线，目标访问仍受授权门控制" : "检查环境未满足运行条件"}</p><p className="gate-message">{statusMessage}</p></div><span className="gate-meta">{status.data?.listener || "127.0.0.1:43120"}</span></section>
    <section className="metric-grid"><Metric label="服务状态" value={getStateLabel(status.data?.state)} note={status.data?.service === "online" ? "本机服务在线" : "等待连接"} icon={<Activity size={16} />} tone={localReady ? "success" : "neutral"} /><Metric label="环境门禁" value={targetReady ? "基础已就绪" : "待处理"} note={`${targetAccessAuthorized ? "访问已授权" : "访问未授权"} · ${targetServiceConfigured ? "测试服务已配置" : "测试服务未配置"} · Executor/Command ${readonlyAccessAuthorized ? "已授权" : "未授权"}`} icon={<ShieldCheck size={16} />} tone={targetReady && readonlyAccessAuthorized ? "success" : "warning"} /><Metric label="当前运行" value={activeId ? "检查中" : "无"} note={activeId ? activeScenarioTitle || "正在读取当前检查状态" : "当前没有活动检查"} icon={<Clock3 size={16} />} tone={activeId ? "accent" : "neutral"} /><Metric label="最近结论" value={latest ? `${passedCount}/${latest.steps?.length || 0}` : "—"} note={latest ? getStateLabel(latest.state) : activeId ? "当前运行状态待确认" : "等待检查记录"} icon={<CheckCircle2 size={16} />} tone={latest?.state === "PASSED" ? "success" : latest ? "warning" : "neutral"} /></section>
    <section className="workspace-grid"><article className="result-panel result-panel-main"><div className="section-heading"><div><span className="eyebrow">LATEST RUN</span><h2>最近一次运行</h2></div>{latest && <StateBadge state={latest.state} />}</div>{activeQuery.error && activeQuery.data && <div className="query-stale-warning" role="status">当前运行状态暂时无法刷新，以下为最近一次已读取状态。<button type="button" className="button-quiet" onClick={() => void activeQuery.refetch()}>重新读取</button></div>}{activeId && activeQuery.error && !activeQuery.data ? <div className="unknown-run-state" role="status"><strong>当前运行状态未知</strong><span>暂时无法读取当前检查的最新状态，页面不会用旧历史替代当前结果。</span><button type="button" className="button-quiet" onClick={() => void activeQuery.refetch()}>重新读取</button></div> : activeId && activeQuery.isLoading && !activeQuery.data ? <LoadingState message="正在读取当前运行状态…" /> : latest ? <><div className="result-header"><div><p className="result-title">{latestScenarioTitle} · {getStateLabel(latest.state)}</p><p className="result-message">{latest.message || "展开对应状态项目查看原因。"}</p></div><button type="button" className="secondary-link-button" onClick={() => setSelectedRunId(latest.run_id)}>查看技术详情 ↗</button></div><div className="result-metrics"><div><strong>{passedCount}/{latest.steps?.length || 0}</strong><span>通过项目</span></div><div><strong>{attentionCount}</strong><span>需关注</span></div><div><strong>{formatDuration(latest.duration_ms)}</strong><span>总耗时</span></div></div><div className="progress-track" aria-label={`步骤通过率 ${passedCount} / ${latest.steps?.length || 0}`}><span style={{ width: `${latest.steps?.length ? Math.round((passedCount / latest.steps.length) * 100) : 0}%` }} /></div><div className="progress-caption"><span>步骤通过率</span><strong>{latest.steps?.length ? Math.round((passedCount / latest.steps.length) * 100) : 0}%</strong></div><div className="step-results">{latest.steps?.map((step, index) => <StepResult key={`${step.step_id}-${index}`} step={step} />)}</div></> : runsQuery.isLoading && !runsQuery.data ? <LoadingState message="正在读取运行结果…" /> : runsQuery.error && !runsQuery.data ? <ErrorState message="最近运行读取失败。" onRetry={() => void runsQuery.refetch()} /> : <EmptyState message="暂无运行结果。" />}</article></section>
    <AuthenticatedMonitorStatus status={authMonitor.data} loading={authMonitor.isLoading} refreshing={authMonitor.isFetching && Boolean(authMonitor.data)} error={authMonitor.error} onRetry={() => void authMonitor.refetch()} />
    </div>
    <div className="module-page" hidden={activeSection !== "comparison"}>
    <RunComparisonPanel runs={runs} scenarios={scenarioItems} loading={runsQuery.isLoading && !runsQuery.data} refreshing={runsQuery.isFetching && Boolean(runsQuery.data)} error={runsQuery.error} onRetry={() => void runsQuery.refetch()} />
    </div>
    <div className="module-page" hidden={activeSection !== "schedules"}>
    <ScheduleStatus schedules={schedules.data?.schedules} scenarios={scenarioItems} occurrences={scheduleOccurrences.data?.occurrences} occurrencesLoading={scheduleOccurrences.isLoading} occurrencesError={scheduleOccurrences.error} loading={schedules.isLoading} error={schedules.error} visible={activeSection === "schedules"} onRetry={() => void schedules.refetch()} onRetryOccurrences={() => void scheduleOccurrences.refetch()} savingScheduleId={updateSchedule.isPending ? updateSchedule.variables?.scheduleId : null} revokingScheduleId={revokeScheduleAuthorization.isPending ? revokeScheduleAuthorization.variables : null} resumingScheduleId={resumeSchedule.isPending ? resumeSchedule.variables : null} onSave={(scheduleId, request) => updateSchedule.mutateAsync({ scheduleId, request })} onRevokeAuthorization={(scheduleId) => revokeScheduleAuthorization.mutateAsync(scheduleId)} onResume={(scheduleId) => resumeSchedule.mutateAsync(scheduleId)} onViewRun={viewRun} />
    </div>
    <div className="module-page" hidden={activeSection !== "scenarios"}>
    <section id="scenarios"><div className="section-heading section-heading-spaced"><div><span className="eyebrow">TEST CATALOG</span><h2>检查场景</h2></div></div>{scenarios.isLoading && !scenarios.data ? <LoadingState message="正在读取检查范围…" /> : scenarios.error && !scenarios.data ? <ErrorState message="检查场景读取失败。" onRetry={() => void scenarios.refetch()} /> : <>{scenarios.error && <div className="query-stale-warning" role="status">检查场景刷新失败，仍显示上次读取结果。<button type="button" className="button-quiet" onClick={() => void scenarios.refetch()}>重新读取</button></div>}{suiteScenario ? <AcceptanceSuitePanel scenario={suiteScenario} scenarios={scenarioItems} latestByScenario={latestByScenario} activeRun={activeRun} activeRunId={activeId} latest={latestByScenario.get(suiteScenario.id)} pendingScenarioId={pendingScenarioId} runAllActive={runAllActive} authenticatedBrowserSessionReady={authenticatedBrowserSessionReady} onRun={runScenario} onRunAll={() => void runAllScenarios()} onViewRun={setSelectedRunId} /> : null}<div className="scenario-list">{individualScenarioItems.map((scenario) => <ScenarioCard key={scenario.id} scenario={scenario} activeRunId={activeId || (runAllActive ? "run-all" : null)} activeScenarioId={activeRun?.scenario_id} latest={latestByScenario.get(scenario.id)} recentRuns={recentRunsByScenario.get(scenario.id)} onRun={runScenario} pendingScenarioId={pendingScenarioId} onViewActive={() => activeId && setSelectedRunId(activeId)} onViewLatest={setSelectedRunId} authenticatedBrowserSessionReady={authenticatedBrowserSessionReady} />)}</div></>}</section>
    </div>
    <div className="module-page" hidden={activeSection !== "runs"}>
    <section id="runs">
      <div className="section-heading section-heading-spaced"><div><span className="eyebrow">EXECUTION HISTORY</span><h2>运行历史</h2></div><span className="timestamp">已加载 {historyRuns.length} 条 · 当前匹配 {filtered.length} 条</span></div>
      <ScenarioRunSummary runs={runs} scenarios={scenarioItems} />
      {historyQuery.error && historyQuery.data ? <div className="query-stale-warning" role="status">当前历史查询刷新失败，仍显示上一次已提交查询快照。<button type="button" className="button-quiet" onClick={() => void historyQuery.refetch()}>重新读取</button></div> : null}
      <div className="history-filters"><label>场景<select value={scenarioFilter} onChange={(e) => setScenarioFilter(e.target.value)}><option value="ALL">全部场景</option>{scenarioItems.map((item) => <option key={item.id} value={item.id}>{getScenarioPresentation(item).title}</option>)}</select></label><label>结论<select value={stateFilter} onChange={(e) => setStateFilter(e.target.value)}><option value="ALL">全部状态</option><option value="PASSED">通过</option><option value="FAILED">未通过</option><option value="BLOCKED">暂不可检查</option><option value="INCONCLUSIVE">待确认</option><option value="ERROR">读取异常</option><option value="CANCELLED">已停止</option><option value="INTERRUPTED">异常中断</option></select></label><label>开始时间从（UTC）<input type="datetime-local" value={startedFrom} onChange={(e) => setStartedFrom(e.target.value)} /></label><label>开始时间到（UTC）<input type="datetime-local" value={startedTo} onChange={(e) => setStartedTo(e.target.value)} /></label><label>当前已加载内容搜索<input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="搜索检查名称或状态说明" /></label><button type="button" className="button-quiet" onClick={clearFilters}>清除筛选</button></div>
      {historyQuery.isFetching && historyQuery.data && !historyQuery.isFetchingNextPage ? <div className="query-stale-warning" role="status">正在读取新的历史查询，以下仍为上一次已提交结果。</div> : null}
      <div className="table-wrap"><table><caption className="sr-only">运行历史记录</caption><thead><tr><th>结论</th><th>场景</th><th>通过情况</th><th>开始时间</th><th>目标访问</th><th>操作</th></tr></thead><tbody>{historyQuery.isLoading && !historyQuery.data ? <tr><td colSpan={6}><LoadingState message="正在读取运行历史…" /></td></tr> : historyQuery.error && !historyQuery.data ? <tr><td colSpan={6}><ErrorState message="运行历史读取失败。" onRetry={() => void historyQuery.refetch()} /></td></tr> : filtered.length ? filtered.map((run) => <tr key={run.run_id}><td><StateBadge state={run.state} /></td><td>{scenarioTitles.get(run.scenario_id) || "未识别的检查场景"}</td><td>{countStepStates(run.steps || []).PASSED || 0}/{run.steps?.length || 0}</td><td>{formatDateTime(run.started_at_utc)}</td><td>{run.target_accessed === true ? "已访问" : run.target_accessed === false ? "未访问" : "未确认"}</td><td><button type="button" className="table-action" onClick={() => setSelectedRunId(run.run_id)}>查看详情</button></td></tr>) : <tr><td colSpan={6}><EmptyState message={historyIsFiltered ? "当前筛选条件下没有运行记录。" : "暂无检查历史。"} actionLabel={historyIsFiltered ? "清除筛选" : undefined} onAction={historyIsFiltered ? clearFilters : undefined} /></td></tr>}</tbody></table></div>
      {historyQuery.hasNextPage && !historyQuery.isShowingPreviousData ? <div className="history-page-actions"><button type="button" className="button-quiet" disabled={historyQuery.isFetchingNextPage} onClick={() => void historyQuery.fetchNextPage()}>{historyQuery.isFetchingNextPage ? "读取中…" : "加载下一页"}</button></div> : null}
    </section>
    </div>
    <div className="module-page" hidden={activeSection !== "evidence"}>
    <section id="evidence" className="evidence-strip"><div><span className="eyebrow">EVIDENCE</span><h2>证据索引</h2><p>结果、事件和最终提交文件由本机黑盒服务管理；本页面不展示完整响应正文或秘密。</p></div><a className="secondary-link" href="/api/runs" target="_blank" rel="noreferrer">打开运行 API ↗</a></section>
    <AcceptanceBatchesPage batches={acceptanceBatches.data?.batches} runs={runs} loading={acceptanceBatches.isLoading && !acceptanceBatches.data} refreshing={acceptanceBatches.isFetching && Boolean(acceptanceBatches.data)} error={acceptanceBatches.error} onRetry={() => void acceptanceBatches.refetch()} onCreate={(request) => createAcceptanceBatch.mutateAsync(request)} onUpdateTrack={(batchId, trackId, request) => updateAcceptanceTrack.mutateAsync({ batchId, trackId, request })} />
    </div>
    <RunDetailDialog run={selected} unknownRunId={unknownRunId} scenarios={scenarioItems} onClose={() => setSelectedRunId(null)} />
  </AppShell>;
}

function Metric({ label, value, note, icon, tone = "neutral" }: { label: string; value: string; note: string; icon?: ReactNode; tone?: "neutral" | "success" | "warning" | "accent" }) { return <article className={`metric-card tone-${tone}`}><div className="metric-card-head"><span className="metric-icon">{icon || <Gauge size={16} />}</span><span className="metric-label">{label}</span></div><strong className="metric-value">{value}</strong><span className="metric-note">{note}</span></article>; }
export default function App() { return <QueryClientProvider client={client}><Dashboard /></QueryClientProvider>; }
