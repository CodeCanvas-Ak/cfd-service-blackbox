import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "./App";
import { blackboxApi } from "./api/blackboxApi";

const hookMocks = vi.hoisted(() => ({
  status: vi.fn(),
  authMonitor: vi.fn(),
  scenarios: vi.fn(),
  runs: vi.fn(),
  runHistory: vi.fn(),
  createRun: vi.fn(),
  activeRun: vi.fn(),
  schedules: vi.fn(),
  scheduleOccurrences: vi.fn(),
  updateSchedule: vi.fn(),
  revokeScheduleAuthorization: vi.fn(),
  resumeSchedule: vi.fn(),
  acceptanceBatches: vi.fn(),
  createAcceptanceBatch: vi.fn(),
  updateAcceptanceTrack: vi.fn(),
}));

vi.mock("./hooks/useBlackboxStatus", () => ({ useBlackboxStatus: hookMocks.status }));
vi.mock("./hooks/useAuthMonitorStatus", () => ({ useAuthMonitorStatus: hookMocks.authMonitor }));
vi.mock("./hooks/useScenarios", () => ({ useScenarios: hookMocks.scenarios }));
vi.mock("./hooks/useRuns", () => ({ useRuns: hookMocks.runs, useRunHistory: hookMocks.runHistory, useCreateRun: hookMocks.createRun }));
vi.mock("./hooks/useActiveRunPolling", () => ({ useActiveRunPolling: hookMocks.activeRun }));
vi.mock("./features/schedules/useSchedules", () => ({ useSchedules: hookMocks.schedules, useScheduleOccurrences: hookMocks.scheduleOccurrences, useUpdateSchedule: hookMocks.updateSchedule, useRevokeScheduleAuthorization: hookMocks.revokeScheduleAuthorization, useResumeSchedule: hookMocks.resumeSchedule }));
vi.mock("./features/acceptance/useAcceptanceBatches", () => ({ useAcceptanceBatches: hookMocks.acceptanceBatches, useCreateAcceptanceBatch: hookMocks.createAcceptanceBatch, useUpdateAcceptanceTrack: hookMocks.updateAcceptanceTrack }));

const queryResult = (data: unknown) => ({
  data,
  error: null,
  isError: false,
  isLoading: false,
  isFetching: false,
  refetch: vi.fn().mockResolvedValue({ data, error: null, isError: false }),
});

beforeEach(() => {
  window.history.replaceState(null, "", "/#overview");
  vi.stubGlobal("scrollTo", vi.fn());
  vi.stubGlobal(
    "IntersectionObserver",
    class IntersectionObserver {
      observe() {}
      disconnect() {}
    },
  );
  hookMocks.status.mockReturnValue(queryResult({ service: "online", state: "READY", active_run_id: null }));
  hookMocks.authMonitor.mockReturnValue(queryResult({ schema_version: 1, monitor_name: "Copilot for Design 认证与固定文字 AI 监测", result: "Not configured", observed_at_utc: null, target_accessed: false, profile_configured: false, session_state: "NOT_CHECKED", surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false }, identity: { authenticated: false, account_present: false, device_present: false }, ai: { request_sent: false, sse_started: false, terminal_received: false, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: false }, failure_stage: null, redacted_summary: "尚未启用认证监测。" }));
  hookMocks.scenarios.mockReturnValue(queryResult([]));
  hookMocks.runs.mockReturnValue(queryResult({ runs: [], warnings: [] }));
  hookMocks.runHistory.mockReturnValue({ ...queryResult({ pages: [{ runs: [], warnings: [], next_cursor: null, has_more: false }] }), runs: [], committedQuery: {}, isShowingPreviousData: false, hasNextPage: false, isFetchingNextPage: false, fetchNextPage: vi.fn() });
  hookMocks.createRun.mockReturnValue({ isPending: false, mutateAsync: vi.fn() });
  hookMocks.activeRun.mockReturnValue(queryResult(undefined));
  hookMocks.schedules.mockReturnValue(queryResult({ schedules: [] }));
  hookMocks.scheduleOccurrences.mockReturnValue(queryResult({ occurrences: [] }));
  hookMocks.updateSchedule.mockReturnValue({ isPending: false, variables: undefined, mutateAsync: vi.fn() });
  hookMocks.revokeScheduleAuthorization.mockReturnValue({ isPending: false, variables: undefined, mutateAsync: vi.fn() });
  hookMocks.resumeSchedule.mockReturnValue({ isPending: false, variables: undefined, mutateAsync: vi.fn() });
  hookMocks.acceptanceBatches.mockReturnValue(queryResult({ batches: [] }));
  hookMocks.createAcceptanceBatch.mockReturnValue({ mutateAsync: vi.fn() });
  hookMocks.updateAcceptanceTrack.mockReturnValue({ mutateAsync: vi.fn() });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
});

describe("ProofBoard enhancement regressions", () => {
  it("shows quarantined history warnings without publishing those runs as results", () => {
    hookMocks.runs.mockReturnValue(
      queryResult({
        runs: [],
        warnings: [{ code: "FINAL_EVIDENCE_NOT_COMMITTED", run_id: "run-isolated", reason: "final.commit missing" }],
      }),
    );

    render(<App />);

    expect(screen.getByText("1 条历史运行未纳入可复核列表")).toBeInTheDocument();
    expect(screen.getByText("final.commit missing")).toBeInTheDocument();
    expect(screen.queryByText(/run-isolated/)).not.toBeInTheDocument();
    expect(screen.getByText(/这些记录因最终证据缺失或完整性校验失败已被隔离/)).toBeInTheDocument();
    expect(screen.getByText("暂无运行结果。")).toBeInTheDocument();
  });

  it("does not substitute an older PASS when the active run cannot be read", () => {
    hookMocks.status.mockReturnValue(queryResult({ service: "online", state: "READY", active_run_id: "run-active" }));
    hookMocks.runs.mockReturnValue(
      queryResult({
        runs: [{ run_id: "run-old", scenario_id: "scenario-old", state: "PASSED", started_at_utc: "2026-08-20T00:00:00Z" }],
        warnings: [],
      }),
    );
    hookMocks.activeRun.mockReturnValue({ ...queryResult(undefined), error: new Error("offline") });

    render(<App />);

    expect(screen.getByText("当前运行状态未知")).toBeInTheDocument();
    expect(screen.getByText(/暂时无法读取当前检查的最新状态/)).toBeInTheDocument();
    expect(screen.queryByText(/run-active/)).not.toBeInTheDocument();
    expect(screen.queryByText("scenario-old · 通过")).not.toBeInTheDocument();
  });

  it("shows user-facing scenario titles while keeping technical ids in details and search", () => {
    const scenario = { id: "service.blackbox.sse-negative.v2", title: "SSE 安全负例", enabled: true };
    const run = {
      run_id: "run-searchable-201",
      scenario_id: scenario.id,
      state: "PASSED",
      started_at_utc: "2026-08-31T02:00:00Z",
      steps: [],
    };
    hookMocks.scenarios.mockReturnValue(queryResult([scenario]));
    hookMocks.runs.mockReturnValue(queryResult({ runs: [run], warnings: [] }));
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [run], warnings: [], next_cursor: null, has_more: false }] }),
      runs: [run],
      committedQuery: {},
      isShowingPreviousData: false,
      hasNextPage: false,
      isFetchingNextPage: false,
      fetchNextPage: vi.fn(),
    });

    render(<App />);

    expect(screen.getByText("异常请求处理检查 · 通过")).toBeInTheDocument();
    expect(screen.queryByText("SSE 安全负例 · 通过")).not.toBeInTheDocument();
    expect(screen.queryByText("检查编号 run-searchable-201")).not.toBeInTheDocument();
    expect(screen.queryByText("service.blackbox.sse-negative.v2 · 通过")).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("link", { name: "运行历史" }));
    expect(screen.getByRole("cell", { name: "异常请求处理检查" })).toBeInTheDocument();
    expect(screen.queryByRole("columnheader", { name: "运行编号" })).not.toBeInTheDocument();
    expect(screen.queryByText("run-searchable-201")).not.toBeInTheDocument();
  });

  it("keeps run ids searchable without displaying them in the history table", () => {
    window.history.replaceState(null, "", "/#runs");
    const run = { run_id: "run-hidden-search-key", scenario_id: "scenario-history", state: "PASSED", started_at_utc: "2026-08-31T02:00:00Z", steps: [] };
    hookMocks.scenarios.mockReturnValue(queryResult([{ id: "scenario-history", title: "正式服务器基础检查" }]));
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [run], warnings: [], next_cursor: null, has_more: false }] }),
      runs: [run],
      committedQuery: {},
      isShowingPreviousData: false,
      hasNextPage: false,
      isFetchingNextPage: false,
      fetchNextPage: vi.fn(),
    });

    render(<App />);
    fireEvent.change(screen.getByLabelText("当前已加载内容搜索"), { target: { value: "run-hidden-search-key" } });

    expect(screen.getByRole("cell", { name: "正式服务器基础检查" })).toBeInTheDocument();
    expect(screen.queryByText("run-hidden-search-key")).not.toBeInTheDocument();
  });

  it("uses the sidebar as hash-backed module navigation", () => {
    render(<App />);

    expect(screen.getByRole("heading", { name: "质量总览" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "验收批次" })).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "回归趋势与基线对比" })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("link", { name: "回归对比" }));
    expect(window.location.hash).toBe("#comparison");
    expect(document.title).toBe("CFD ProofBoard · 回归对比");
    expect(screen.getByRole("heading", { name: "回归趋势与基线对比" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "质量总览" })).not.toBeInTheDocument();

    window.location.hash = "#unknown-module";
    fireEvent(window, new HashChangeEvent("hashchange"));
    expect(window.location.hash).toBe("#overview");
    expect(screen.getByRole("heading", { name: "质量总览" })).toBeInTheDocument();
  });

  it("redirects the retired acceptance hash to the evidence index", () => {
    window.history.replaceState(null, "", "/#acceptance");

    render(<App />);

    expect(window.location.hash).toBe("#evidence");
    expect(screen.getByRole("heading", { name: "证据索引" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "人工验收材料" })).toBeInTheDocument();
  });

  it("does not publish a successful refresh timestamp when one query reports an error", async () => {
    hookMocks.acceptanceBatches.mockReturnValue({
      ...queryResult({ batches: [] }),
      refetch: vi.fn().mockResolvedValue({ data: undefined, error: new Error("offline"), isError: true }),
    });
    render(<App />);

    fireEvent.click(screen.getByRole("button", { name: "刷新数据" }));

    expect(await screen.findByText("最新数据读取失败，请稍后重试。")).toBeInTheDocument();
    expect(screen.queryByText(/^更新时间 /)).not.toBeInTheDocument();
  });

  it("includes the committed history query in the global refresh result", async () => {
    const historyRefetch = vi.fn().mockResolvedValue({ data: undefined, error: new Error("history offline"), isError: true });
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [], warnings: [], next_cursor: null, has_more: false }] }),
      runs: [],
      committedQuery: {},
      isShowingPreviousData: false,
      hasNextPage: false,
      isFetchingNextPage: false,
      fetchNextPage: vi.fn(),
      refetch: historyRefetch,
    });
    render(<App />);

    fireEvent.click(screen.getByRole("button", { name: "刷新数据" }));

    expect(historyRefetch).toHaveBeenCalledOnce();
    expect(await screen.findByText("最新数据读取失败，请稍后重试。")).toBeInTheDocument();
    expect(screen.queryByText(/^更新时间 /)).not.toBeInTheDocument();
  });

  it("includes the read-only authentication summary in global refresh", async () => {
    const authRefetch = vi.fn().mockResolvedValue({ data: undefined, error: new Error("auth summary offline"), isError: true });
    hookMocks.authMonitor.mockReturnValue({ ...queryResult(undefined), refetch: authRefetch });
    render(<App />);

    fireEvent.click(screen.getByRole("button", { name: "刷新数据" }));

    expect(authRefetch).toHaveBeenCalledOnce();
    expect(await screen.findByText("最新数据读取失败，请稍后重试。")).toBeInTheDocument();
  });

  it("keeps a filtered empty snapshot distinct from an empty history", () => {
    window.history.replaceState(null, "", "/#runs");
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [], warnings: [], next_cursor: null, has_more: false }] }),
      runs: [],
      committedQuery: { states: ["FAILED"] },
      isShowingPreviousData: false,
      hasNextPage: false,
      isFetchingNextPage: false,
      fetchNextPage: vi.fn(),
    });

    render(<App />);

    expect(screen.getByText("当前筛选条件下没有运行记录。")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "清除筛选" })).toHaveLength(2);
    expect(screen.queryByText("暂无检查历史。")).not.toBeInTheDocument();
  });

  it("opens details for a run that exists only in paginated history", () => {
    window.history.replaceState(null, "", "/#runs");
    const pagedRun = { run_id: "run-page-201", scenario_id: "scenario-paged", state: "PASSED", started_at_utc: "2026-08-01T00:00:00Z", steps: [] };
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [pagedRun], warnings: [], next_cursor: null, has_more: false }] }),
      runs: [pagedRun],
      committedQuery: {},
      isShowingPreviousData: false,
      hasNextPage: false,
      isFetchingNextPage: false,
      fetchNextPage: vi.fn(),
    });
    Object.defineProperty(HTMLDialogElement.prototype, "showModal", { configurable: true, value(this: HTMLDialogElement) { this.setAttribute("open", ""); } });
    Object.defineProperty(HTMLDialogElement.prototype, "close", { configurable: true, value(this: HTMLDialogElement) { this.removeAttribute("open"); } });

    render(<App />);
    fireEvent.click(screen.getByRole("button", { name: "查看详情" }));

    expect(screen.getByRole("heading", { name: "通过 · 运行详情" })).toBeInTheDocument();
    expect(screen.getByText("run_id run-page-201")).toBeInTheDocument();
  });

  it("loads the next page once and disables that action while it is pending", () => {
    window.history.replaceState(null, "", "/#runs");
    const fetchNextPage = vi.fn();
    hookMocks.runHistory.mockReturnValue({
      ...queryResult({ pages: [{ runs: [], warnings: [], next_cursor: "cursor-next", has_more: true }] }),
      runs: [],
      committedQuery: {},
      isShowingPreviousData: false,
      hasNextPage: true,
      isFetchingNextPage: true,
      fetchNextPage,
    });

    render(<App />);

    const pendingButton = screen.getByRole("button", { name: "读取中…" });
    expect(pendingButton).toBeDisabled();
    fireEvent.click(pendingButton);
    expect(fetchNextPage).not.toHaveBeenCalled();
  });

  it("submits the full selected UTC minute including its millisecond boundary", () => {
    window.history.replaceState(null, "", "/#runs");
    render(<App />);

    fireEvent.change(screen.getByLabelText("开始时间到（UTC）"), { target: { value: "2026-08-26T12:34" } });

    expect(hookMocks.runHistory).toHaveBeenLastCalledWith(expect.objectContaining({
      started_to_utc: "2026-08-26T12:34:59.999Z",
    }));
  });

  it("starts the fixed full-check suite from the top-bar quick test action", async () => {
    const suite = { id: "service.blackbox.full-check-suite.v1", title: "完整检查", is_suite: true, enabled: true, case_ids: [] };
    const started = { run_id: "quick-run-1", scenario_id: suite.id, state: "PENDING", steps: [] } as const;
    hookMocks.scenarios.mockReturnValue(queryResult([suite]));
    const startQuickTest = vi.spyOn(blackboxApi, "startQuickTest").mockResolvedValue(started as never);
    vi.spyOn(blackboxApi, "getRun").mockResolvedValue({ ...started, state: "PASSED" } as never);
    vi.spyOn(blackboxApi, "runAuthMonitor").mockResolvedValue();

    render(<App />);

    fireEvent.click(screen.getByRole("button", { name: "运行一键测试" }));
    await waitFor(() => expect(startQuickTest).toHaveBeenCalledOnce());
    await waitFor(() => expect(screen.getByRole("button", { name: /冷却中/ })).toBeDisabled(), { timeout: 2_000 });
  });
});
