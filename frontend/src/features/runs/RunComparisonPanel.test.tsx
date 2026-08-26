import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BlackboxRun } from "../../api/types";
import { RunComparisonPanel } from "./RunComparisonPanel";

const evidence = { result_path: "/result.json", events_path: "/events.jsonl", final_commit_path: "/final.commit" };
const runs: BlackboxRun[] = [
  {
    run_id: "run-latest",
    scenario_id: "scenario.foundation",
    state: "FAILED",
    started_at_utc: "2026-08-26T02:00:00Z",
    duration_ms: 1300,
    final_commit_id: "commit-latest",
    evidence,
    steps: [
      { case_id: "F2-01", state: "PASSED", message: "入口正常" },
      { case_id: "F2-02", state: "FAILED", message: "状态码不符合契约" },
      { case_id: "F2-03", state: "PASSED", message: "本轮新增检查" },
    ],
  },
  {
    run_id: "run-previous",
    scenario_id: "scenario.foundation",
    state: "PASSED",
    started_at_utc: "2026-08-25T02:00:00Z",
    duration_ms: 900,
    final_commit_id: "commit-previous",
    evidence,
    steps: [
      { case_id: "F2-01", state: "FAILED" },
      { case_id: "F2-02", state: "PASSED" },
    ],
  },
  {
    run_id: "run-older",
    scenario_id: "scenario.foundation",
    state: "FAILED",
    started_at_utc: "2026-08-24T02:00:00Z",
    duration_ms: 1100,
    final_commit_id: "commit-older",
    evidence,
    steps: [{ case_id: "F2-01", state: "FAILED" }],
  },
];

afterEach(cleanup);

describe("RunComparisonPanel", () => {
  it("compares the newest terminal result with the immediate previous baseline", () => {
    render(<RunComparisonPanel runs={runs} scenarios={[{ id: "scenario.foundation", title: "Foundation v2" }]} />);

    expect(screen.getByRole("heading", { name: "回归趋势与基线对比" })).toBeInTheDocument();
    expect(screen.getByLabelText("场景")).toHaveValue("scenario.foundation");
    expect(screen.getByLabelText("对比基线")).toHaveValue("run-previous");
    const table = screen.getByRole("table", { name: "两次运行的检查项状态差异" });
    expect(within(table).getByRole("row", { name: /F2-01/ })).toHaveTextContent("已恢复");
    expect(within(table).getByRole("row", { name: /F2-02/ })).toHaveTextContent("新增异常");
    expect(within(table).getByRole("row", { name: /F2-03/ })).toHaveTextContent("新增检查项");
    expect(screen.getByText("+400 ms")).toBeInTheDocument();
  });

  it("switches to an older baseline immediately without a save action", () => {
    render(<RunComparisonPanel runs={runs} scenarios={[{ id: "scenario.foundation", title: "Foundation v2" }]} />);

    fireEvent.change(screen.getByLabelText("对比基线"), { target: { value: "run-older" } });
    expect(screen.getByLabelText("对比基线")).toHaveValue("run-older");
    expect(screen.getByRole("row", { name: /F2-02/ })).toHaveTextContent("新增检查项");
  });

  it("requires two terminal runs from the same scenario", () => {
    render(<RunComparisonPanel runs={[{ ...runs[0], state: "RUNNING" }, runs[1]]} scenarios={[]} />);

    expect(screen.getByText(/至少积累同一场景的两次终态运行/)).toBeInTheDocument();
    expect(screen.queryByLabelText("对比基线")).not.toBeInTheDocument();
  });
});
