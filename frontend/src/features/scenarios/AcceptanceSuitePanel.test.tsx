import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { AcceptanceSuitePanel } from "./AcceptanceSuitePanel";

const suite: BlackboxScenario = {
  id: "service.blackbox.acceptance-suite.v1",
  title: "正式服务器主线验收批次",
  enabled: true,
  is_suite: true,
  included_scenario_ids: [
    "service.blackbox.foundation.v2",
    "service.blackbox.executor-readonly.v2",
    "service.blackbox.command-readonly.v2",
  ],
  case_ids: [
    ...Array.from({ length: 12 }, (_, index) => `F2-${String(index + 1).padStart(2, "0")}`),
    "E2-01", "E2-02", "C2-01", "C2-02", "C2-03",
  ],
};

describe("AcceptanceSuitePanel", () => {
  afterEach(cleanup);

  it("shows the fixed scope and starts one server-owned suite run", () => {
    const onRun = vi.fn();
    render(<AcceptanceSuitePanel scenario={suite} onRun={onRun} />);

    expect(screen.getByText("Foundation v2")).toBeInTheDocument();
    expect(screen.getByText("Executor/Registry v2")).toBeInTheDocument();
    expect(screen.getByText("固定只读 Command v2")).toBeInTheDocument();
    expect(screen.getByText(/SSE 安全负例保持独立/)).toBeInTheDocument();
    screen.getByRole("button", { name: "顺序运行 17 项主线检查" }).click();
    expect(onRun).toHaveBeenCalledWith(suite.id);
  });

  it("keeps all track results visible and opens the committed suite detail", () => {
    const latest: BlackboxRun = {
      run_id: "suite-run-1",
      scenario_id: suite.id,
      state: "FAILED",
      started_at_utc: "2026-08-25T04:00:00Z",
      steps: [
        { case_id: "F2-01", state: "PASSED" },
        { case_id: "E2-01", state: "FAILED" },
        { case_id: "C2-01", state: "BLOCKED" },
      ],
    };
    const onViewRun = vi.fn();

    render(<AcceptanceSuitePanel scenario={suite} latest={latest} onRun={vi.fn()} onViewRun={onViewRun} />);

    expect(screen.getByText("1/12")).toBeInTheDocument();
    expect(screen.getByText("0/2")).toBeInTheDocument();
    expect(screen.getByText("0/3")).toBeInTheDocument();
    screen.getByRole("button", { name: "查看本批次结果" }).click();
    expect(onViewRun).toHaveBeenCalledWith(latest.run_id);
  });

  it("keeps the previous suite result available and marks a partial track as running", () => {
    const latest: BlackboxRun = {
      run_id: "suite-run-previous",
      scenario_id: suite.id,
      state: "PASSED",
      started_at_utc: "2026-08-25T03:00:00Z",
      steps: suite.case_ids?.map((caseId) => ({ case_id: caseId, state: "PASSED" })) || [],
    };
    const activeRun: BlackboxRun = {
      run_id: "suite-run-current",
      scenario_id: suite.id,
      state: "RUNNING",
      started_at_utc: "2026-08-25T04:00:00Z",
      steps: [{ case_id: "F2-01", state: "PASSED" }],
    };

    render(<AcceptanceSuitePanel scenario={suite} latest={latest} activeRun={activeRun} activeRunId={activeRun.run_id} onRun={vi.fn()} onViewRun={vi.fn()} />);

    expect(screen.getByText("检查中", { selector: ".suite-track-state" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "查看当前批次" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "查看上次批次结果" })).toBeEnabled();
  });

  it("opens the terminal current run instead of the previous run during the status handoff", () => {
    const latest: BlackboxRun = {
      run_id: "suite-run-previous",
      scenario_id: suite.id,
      state: "FAILED",
      started_at_utc: "2026-08-25T03:00:00Z",
      steps: [],
    };
    const current: BlackboxRun = {
      run_id: "suite-run-current-terminal",
      scenario_id: suite.id,
      state: "PASSED",
      started_at_utc: "2026-08-25T04:00:00Z",
      steps: suite.case_ids?.map((caseId) => ({ case_id: caseId, state: "PASSED" })) || [],
    };
    const onViewRun = vi.fn();

    render(<AcceptanceSuitePanel scenario={suite} latest={latest} activeRun={current} activeRunId={current.run_id} onRun={vi.fn()} onViewRun={onViewRun} />);

    screen.getByRole("button", { name: "查看本批次结果" }).click();
    expect(onViewRun).toHaveBeenCalledWith(current.run_id);
    expect(screen.getByRole("button", { name: "查看上次批次结果" })).toBeEnabled();
  });
});
