import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BlackboxRun } from "../../api/types";
import { ScenarioRunSummary } from "./ScenarioRunSummary";

afterEach(cleanup);

const makeRun = (overrides: Partial<BlackboxRun>): BlackboxRun => ({
  run_id: "run-default",
  scenario_id: "scenario-a",
  state: "BLOCKED",
  started_at_utc: "2026-08-21T00:00:00Z",
  steps: [],
  ...overrides,
});

describe("ScenarioRunSummary", () => {
  it("renders no summary for an empty history", () => {
    const { container } = render(<ScenarioRunSummary runs={[]} />);
    expect(container.firstChild).toBeNull();
  });

  it("groups history by scenario and counts terminal states", () => {
    render(
      <ScenarioRunSummary
        scenarios={[
          { id: "scenario-a", title: "基础检查" },
          { id: "scenario-b", title: "连接检查" },
        ]}
        runs={[
          makeRun({ run_id: "run-a-new", scenario_id: "scenario-a", state: "PASSED", steps: [{ state: "PASSED" }] }),
          makeRun({ run_id: "run-a-old", scenario_id: "scenario-a", state: "FAILED" }),
          makeRun({ run_id: "run-b", scenario_id: "scenario-b", state: "INCONCLUSIVE" }),
          makeRun({ run_id: "run-c", scenario_id: "scenario-c", state: "INTERRUPTED" }),
        ]}
      />,
    );

    expect(screen.getByLabelText("按场景汇总运行结果")).toBeInTheDocument();
    expect(screen.getByText("基础检查")).toBeInTheDocument();
    expect(screen.getByText("连接检查")).toBeInTheDocument();
    expect(screen.getByText("历史检查（名称未登记）")).toBeInTheDocument();
    expect(screen.queryByText("scenario-a")).not.toBeInTheDocument();
    expect(screen.getByText("步骤：1/1 通过 · 共 2 次")).toBeInTheDocument();
    expect(screen.getByText("通过 1 · 未通过 1 · 阻断 0 · 待确认 0")).toBeInTheDocument();
    expect(screen.getByText("通过 0 · 未通过 0 · 阻断 0 · 待确认 1")).toBeInTheDocument();
    expect(screen.getByText("异常 0 · 已停止 0 · 异常中断 1")).toBeInTheDocument();
  });
});
