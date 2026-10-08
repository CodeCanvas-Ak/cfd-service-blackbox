import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxScenario } from "../api/types";
import { ScenarioCard } from "../features/scenarios/ScenarioCard";

describe("ScenarioCard contract", () => {
  afterEach(cleanup);

  it("disables an unenabled scenario", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v3", contract_id: "revit-executor-formal-2.0.12", requirement_ids: ["P0-01"], title: "Foundation", case_ids: ["F3-01"], risk: "FOUNDATION_READ_ONLY", enabled: false };
    render(<ScenarioCard scenario={scenario} onRun={vi.fn()} />);
    expect(screen.getByRole("heading", { name: "基础连接检查" })).toBeInTheDocument();
    expect(screen.getByText("检查服务入口、运行状态和基础通信是否正常。")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Foundation" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "当前不可运行" })).toBeDisabled();
    expect(screen.getByText("FOUNDATION_READ_ONLY")).not.toBeVisible();
    expect(screen.getByText("P0-01")).not.toBeVisible();
    expect(screen.getByText("F3-01")).not.toBeVisible();
    expect(screen.getByText("技术信息")).toBeVisible();
    vi.restoreAllMocks();
  });

  it("keeps an enabled scenario actionable", async () => {
    const onRun = vi.fn();
    const scenario: BlackboxScenario = { id: "service.blackbox.executor-readonly.v3", title: "只读检查", enabled: true };
    render(<ScenarioCard scenario={scenario} onRun={onRun} />);
    const button = screen.getByRole("button", { name: "运行此场景" });
    expect(button).toBeEnabled();
    button.click();
    expect(onRun).toHaveBeenCalledWith(scenario.id);
  });

  it("offers an explicit revalidation attempt for an authentication-blocked browser scenario", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.executor-readonly.v3", enabled: false, blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED", execution_surface: "AUTHENTICATED_BROWSER", requires_authenticated_browser_session: true };
    render(<ScenarioCard scenario={scenario} onRun={vi.fn()} />);
    expect(screen.queryByText(/持久浏览器 SSO\/Django Session/)).not.toBeInTheDocument();
    const details = screen.getByText("技术信息").closest("details");
    details?.setAttribute("open", "");
    expect(screen.getByText("持久浏览器认证轨道")).toBeVisible();
    expect(screen.getByRole("button", { name: "重新验证后运行" })).toBeEnabled();
  });

  it("makes a protected scenario actionable after the SSO gate is ready", () => {
    const onRun = vi.fn();
    const scenario: BlackboxScenario = { id: "service.blackbox.executor-readonly.v3", enabled: false, blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED", execution_surface: "AUTHENTICATED_BROWSER", requires_authenticated_browser_session: true };
    render(<ScenarioCard scenario={scenario} authenticatedBrowserSessionReady onRun={onRun} />);
    const button = screen.getByRole("button", { name: "运行此场景" });
    expect(button).toBeEnabled();
    expect(screen.queryByText(/持久浏览器 SSO\/Django Session/)).not.toBeInTheDocument();
    button.click();
    expect(onRun).toHaveBeenCalledWith(scenario.id);
  });

  it("keeps the current-run entry visible before polling returns", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.executor-readonly.v3", title: "只读检查", enabled: true };
    render(<ScenarioCard scenario={scenario} activeRunId="run-pending" activeScenarioId={scenario.id} onRun={vi.fn()} onViewActive={vi.fn()} />);
    expect(screen.getByRole("button", { name: "查看当前检查" })).toBeEnabled();
  });

  it("keeps a terminal scenario result directly reachable without rerunning", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v3", title: "Foundation", enabled: true };
    const latest = {
      run_id: "run-foundation",
      scenario_id: scenario.id,
      state: "FAILED" as const,
      started_at_utc: "2026-08-25T03:31:29Z",
      steps: [],
    };
    const onViewLatest = vi.fn();

    render(<ScenarioCard scenario={scenario} latest={latest} onRun={vi.fn()} onViewLatest={onViewLatest} />);

    screen.getByRole("button", { name: "查看最近结果" }).click();
    expect(onViewLatest).toHaveBeenCalledWith(latest.run_id);
    expect(screen.getByRole("button", { name: "运行此场景" })).toBeEnabled();
  });

  it("keeps the previous terminal result reachable while the same scenario runs again", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v3", title: "Foundation", enabled: true };
    const latest = {
      run_id: "run-foundation-previous",
      scenario_id: scenario.id,
      state: "PASSED" as const,
      started_at_utc: "2026-08-25T03:31:29Z",
      steps: [],
    };

    render(<ScenarioCard scenario={scenario} activeRunId="run-foundation-current" activeScenarioId={scenario.id} latest={latest} onRun={vi.fn()} onViewActive={vi.fn()} onViewLatest={vi.fn()} />);

    expect(screen.getByRole("button", { name: "查看当前检查" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "查看最近结果" })).toBeEnabled();
  });

  it("shows a sanitized failure reason next to a non-passing result", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.ai-command-orchestration.v1", enabled: true };
    render(<ScenarioCard scenario={scenario} latest={{ run_id: "run-error", scenario_id: scenario.id, state: "ERROR", started_at_utc: "2026-09-03T05:52:18Z", message: "黑盒执行器自身发生异常。", steps: [] }} onRun={vi.fn()} />);

    expect(screen.getByText("原因：黑盒执行器自身发生异常。")).toBeVisible();
  });

  it("shows a compact recent-result history without inventing uptime metrics", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v3", enabled: true };
    const recentRuns = [
      { run_id: "run-1", scenario_id: scenario.id, state: "PASSED" as const, started_at_utc: "2026-09-03T05:52:18Z", steps: [] },
      { run_id: "run-2", scenario_id: scenario.id, state: "FAILED" as const, started_at_utc: "2026-09-02T05:52:18Z", steps: [] },
    ];
    render(<ScenarioCard scenario={scenario} recentRuns={recentRuns} onRun={vi.fn()} />);
    expect(screen.getByLabelText("基础连接检查最近2次记录")).toBeInTheDocument();
    expect(screen.getByText("1/2 通过")).toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(2);
  });
});
