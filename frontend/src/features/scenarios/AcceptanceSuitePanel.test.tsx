import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxRun, BlackboxScenario } from "../../api/types";
import { AcceptanceSuitePanel } from "./AcceptanceSuitePanel";

const suite: BlackboxScenario = {
  id: "service.blackbox.acceptance-suite.v2",
  title: "正式服务器主线验收批次",
  contract_id: "revit-executor-formal-2.0.6",
  requirement_ids: ["P0-01", "P0-12"],
  enabled: true,
  is_suite: true,
  included_scenario_ids: [
    "service.blackbox.foundation.v3",
    "service.blackbox.release-contract.v1",
    "service.blackbox.executor-readonly.v3",
    "service.blackbox.command-readonly.v3",
  ],
  case_ids: ["F3-01", "F3-02", "R1-01", "R1-02", "E3-01", "E3-02", "C3-01", "C3-02"],
};

const scenarios: BlackboxScenario[] = [
  { id: "service.blackbox.foundation.v3", title: "Foundation", requirement_ids: ["P0-01", "P0-05"], case_ids: ["F3-01", "F3-02"] },
  { id: "service.blackbox.release-contract.v1", title: "发布契约", requirement_ids: ["P0-06", "P0-09"], case_ids: ["R1-01", "R1-02"] },
  { id: "service.blackbox.executor-readonly.v3", title: "Executor / Registry", requirement_ids: ["P0-10", "P0-11"], case_ids: ["E3-01", "E3-02"] },
  {
    id: "service.blackbox.command-readonly.v3",
    title: "固定只读 Command",
    requirement_ids: ["P0-10", "P0-11", "P0-12"],
    case_ids: ["E3-01", "E3-02", "C3-01", "C3-02"],
  },
];

describe("AcceptanceSuitePanel", () => {
  afterEach(cleanup);

  it("shows the fixed scope and starts one server-owned suite run", () => {
    const onRun = vi.fn();
    render(<AcceptanceSuitePanel scenario={suite} scenarios={scenarios} onRun={onRun} />);

    expect(screen.getByRole("heading", { name: "完整自动检查" })).toBeInTheDocument();
    expect(screen.getByText("基础连接检查")).toBeInTheDocument();
    expect(screen.getByText("安装与更新检查")).toBeInTheDocument();
    expect(screen.getByText("Revit 客户端连接检查")).toBeInTheDocument();
    const commandTrack = screen.getByText("Revit 信息读取检查").closest(".suite-track-item");
    expect(commandTrack).not.toBeNull();
    expect(within(commandTrack as HTMLElement).getByText("2 项检查")).toBeInTheDocument();
    expect(screen.getByText("P0-01 / P0-12")).not.toBeVisible();
    expect(within(commandTrack as HTMLElement).getByText("0/2")).toBeInTheDocument();
    expect(within(commandTrack as HTMLElement).queryByRole("button", { name: "查看Revit 信息读取检查详情" })).not.toBeInTheDocument();
    expect(screen.queryByText(/完整切流/)).not.toBeInTheDocument();
    screen.getByRole("button", { name: "运行全部 8 项检查" }).click();
    expect(onRun).toHaveBeenCalledWith(suite.id);
  });

  it("keeps compatibility-only suite cases visible in the foundation track", () => {
    render(<AcceptanceSuitePanel
      scenario={{ ...suite, case_ids: [...(suite.case_ids ?? []), "F3-COMPAT-01"] }}
      scenarios={scenarios}
      onRun={vi.fn()}
    />);

    const foundationTrack = screen.getByText("基础连接检查").closest(".suite-track-item");
    expect(foundationTrack).not.toBeNull();
    expect(within(foundationTrack as HTMLElement).getByText("3 项检查")).toBeInTheDocument();
    expect(within(foundationTrack as HTMLElement).getByText("0/3")).toBeInTheDocument();
  });

  it("enables an authenticated protected suite from the SSO gate summary", () => {
    const onRun = vi.fn();
    render(<AcceptanceSuitePanel
      scenario={{ ...suite, enabled: false, requires_authenticated_browser_session: true, execution_surface: "AUTHENTICATED_BROWSER", blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED" }}
      scenarios={scenarios}
      authenticatedBrowserSessionReady
      onRun={onRun}
    />);

    const button = screen.getByRole("button", { name: "运行全部 8 项检查" });
    expect(button).toBeEnabled();
    button.click();
    expect(onRun).toHaveBeenCalledWith(suite.id);
    expect(screen.queryByText(/持久浏览器 SSO\/Django Session/)).not.toBeInTheDocument();
  });

  it("includes later registered scenarios in the run-all scope without changing the fixed suite run", () => {
    const onRunAll = vi.fn();
    const additional: BlackboxScenario = {
      id: "service.blackbox.ai-command-orchestration.v1",
      title: "AI → Command 编排 v1",
      requirement_ids: ["P0-18"],
      enabled: true,
      case_ids: ["E3-P010-STATUS", "E3-P011-REGISTRY", "A1-P016-ORCHESTRATION", "A1-P017-CONVERSATIONS", "A1-P018-MESSAGES"],
    };
    render(<AcceptanceSuitePanel scenario={suite} scenarios={[...scenarios, additional]} onRun={vi.fn()} onRunAll={onRunAll} />);

    expect(screen.getByText("AI 命令编排检查")).toBeInTheDocument();
    expect(screen.getByText("5 项检查")).toBeInTheDocument();
    screen.getByRole("button", { name: "运行全部 13 项检查" }).click();
    expect(onRunAll).toHaveBeenCalledOnce();
  });

  it("keeps all track results visible and opens the committed suite detail", () => {
    const latest: BlackboxRun = {
      run_id: "suite-run-1",
      scenario_id: suite.id,
      state: "FAILED",
      started_at_utc: "2026-08-25T04:00:00Z",
      steps: [
        { case_id: "F3-01", state: "PASSED" },
        { case_id: "E3-01", state: "FAILED" },
        { case_id: "C3-01", state: "BLOCKED" },
      ],
    };
    const onViewRun = vi.fn();

    render(<AcceptanceSuitePanel scenario={suite} scenarios={scenarios} latest={latest} onRun={vi.fn()} onViewRun={onViewRun} />);

    expect(screen.getByText("1/2")).toBeInTheDocument();
    expect(screen.getAllByText("0/2")).toHaveLength(3);
    screen.getByRole("button", { name: "查看本次结果" }).click();
    expect(onViewRun).toHaveBeenCalledWith(latest.run_id);
    screen.getByRole("button", { name: "查看基础连接检查详情" }).click();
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
      steps: [{ case_id: "F3-01", state: "PASSED" }],
    };

    render(<AcceptanceSuitePanel scenario={suite} scenarios={scenarios} latest={latest} activeRun={activeRun} activeRunId={activeRun.run_id} onRun={vi.fn()} onViewRun={vi.fn()} />);

    expect(screen.getByText("检查中", { selector: ".suite-track-state" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "查看当前检查" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "查看上次结果" })).toBeEnabled();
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

    render(<AcceptanceSuitePanel scenario={suite} scenarios={scenarios} latest={latest} activeRun={current} activeRunId={current.run_id} onRun={vi.fn()} onViewRun={onViewRun} />);

    screen.getByRole("button", { name: "查看本次结果" }).click();
    expect(onViewRun).toHaveBeenCalledWith(current.run_id);
    expect(screen.getByRole("button", { name: "查看上次结果" })).toBeEnabled();
  });
});
