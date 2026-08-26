import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "./App";

const hookMocks = vi.hoisted(() => ({
  status: vi.fn(),
  scenarios: vi.fn(),
  runs: vi.fn(),
  createRun: vi.fn(),
  activeRun: vi.fn(),
  schedules: vi.fn(),
  updateSchedule: vi.fn(),
  acceptanceBatches: vi.fn(),
  createAcceptanceBatch: vi.fn(),
  updateAcceptanceTrack: vi.fn(),
}));

vi.mock("./hooks/useBlackboxStatus", () => ({ useBlackboxStatus: hookMocks.status }));
vi.mock("./hooks/useScenarios", () => ({ useScenarios: hookMocks.scenarios }));
vi.mock("./hooks/useRuns", () => ({ useRuns: hookMocks.runs, useCreateRun: hookMocks.createRun }));
vi.mock("./hooks/useActiveRunPolling", () => ({ useActiveRunPolling: hookMocks.activeRun }));
vi.mock("./features/schedules/useSchedules", () => ({ useSchedules: hookMocks.schedules, useUpdateSchedule: hookMocks.updateSchedule }));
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
  hookMocks.scenarios.mockReturnValue(queryResult([]));
  hookMocks.runs.mockReturnValue(queryResult({ runs: [], warnings: [] }));
  hookMocks.createRun.mockReturnValue({ isPending: false, mutateAsync: vi.fn() });
  hookMocks.activeRun.mockReturnValue(queryResult(undefined));
  hookMocks.schedules.mockReturnValue(queryResult({ schedules: [] }));
  hookMocks.updateSchedule.mockReturnValue({ isPending: false, variables: undefined, mutateAsync: vi.fn() });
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
    expect(screen.getByText("run_id run-isolated · final.commit missing")).toBeInTheDocument();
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
    expect(screen.getByText(/无法读取 run_id run-active 的最新状态/)).toBeInTheDocument();
    expect(screen.queryByText("scenario-old · 通过")).not.toBeInTheDocument();
  });

  it("uses the sidebar as hash-backed module navigation", () => {
    render(<App />);

    expect(screen.getByRole("heading", { name: "质量总览" })).toBeInTheDocument();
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
});
