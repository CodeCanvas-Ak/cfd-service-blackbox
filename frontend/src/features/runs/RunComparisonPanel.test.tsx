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
    evidence_integrity: "VERIFIED",
    final_commit_id: "commit-latest",
    evidence,
    steps: [
      { case_id: "F3-P001-SHORT-ENTRY", state: "PASSED", message: "入口正常" },
      { case_id: "F3-P001-LANDING", state: "FAILED", message: "状态码不符合契约" },
      { case_id: "F3-P001-FLOATING", state: "PASSED", message: "本轮新增检查" },
    ],
  },
  {
    run_id: "run-previous",
    scenario_id: "scenario.foundation",
    state: "PASSED",
    started_at_utc: "2026-08-25T02:00:00Z",
    duration_ms: 900,
    evidence_integrity: "VERIFIED",
    final_commit_id: "commit-previous",
    evidence,
    steps: [
      { case_id: "F3-P001-SHORT-ENTRY", state: "FAILED" },
      { case_id: "F3-P001-LANDING", state: "PASSED" },
    ],
  },
  {
    run_id: "run-older",
    scenario_id: "scenario.foundation",
    state: "FAILED",
    started_at_utc: "2026-08-24T02:00:00Z",
    duration_ms: 1100,
    evidence_integrity: "VERIFIED",
    final_commit_id: "commit-older",
    evidence,
    steps: [{ case_id: "F3-P001-SHORT-ENTRY", state: "FAILED" }],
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
    expect(within(table).getByRole("row", { name: /产品入口一致性/ })).toHaveTextContent("已恢复");
    expect(within(table).getByRole("row", { name: /正式入口访问/ })).toHaveTextContent("新增异常");
    expect(within(table).getByRole("row", { name: /客户端页面访问/ })).toHaveTextContent("新增检查项");
    expect(within(table).queryByText("F3-P001-LANDING")).not.toBeInTheDocument();
    expect(screen.getByText("+400 ms")).toBeInTheDocument();
    expect(screen.getByText("基线 → 本轮")).toBeInTheDocument();
    expect(screen.getAllByText("服务端已校验")).toHaveLength(2);
  });

  it("switches to an older baseline immediately without a save action", () => {
    render(<RunComparisonPanel runs={runs} scenarios={[{ id: "scenario.foundation", title: "Foundation v2" }]} />);

    fireEvent.change(screen.getByLabelText("对比基线"), { target: { value: "run-older" } });
    expect(screen.getByLabelText("对比基线")).toHaveValue("run-older");
    expect(screen.getByRole("row", { name: /正式入口访问/ })).toHaveTextContent("新增异常");
  });

  it("requires two terminal runs from the same scenario", () => {
    render(<RunComparisonPanel runs={[{ ...runs[0], state: "RUNNING" }, runs[1]]} scenarios={[]} />);

    expect(screen.getByText(/至少积累同一场景的两次终态运行/)).toBeInTheDocument();
    expect(screen.queryByLabelText("对比基线")).not.toBeInTheDocument();
  });

  it("does not publish loading, error, or refreshing history as an empty result", () => {
    const { rerender } = render(<RunComparisonPanel runs={[]} scenarios={[]} loading />);
    expect(screen.getByText("正在读取回归历史…")).toBeInTheDocument();
    expect(screen.queryByText(/至少积累同一场景/)).not.toBeInTheDocument();

    rerender(<RunComparisonPanel runs={[]} scenarios={[]} error={new Error("offline")} onRetry={() => undefined} />);
    expect(screen.getByText("回归历史读取失败。")).toBeInTheDocument();
    expect(screen.queryByText(/至少积累同一场景/)).not.toBeInTheDocument();

    rerender(<RunComparisonPanel runs={runs} scenarios={[]} refreshing />);
    expect(screen.getByText(/正在刷新，以下仍为上一次已校验结果/)).toBeInTheDocument();
    expect(screen.getByLabelText("对比基线")).toBeInTheDocument();
  });

  it("treats a newly added non-passed step as a new anomaly", () => {
    const latest = {
      ...runs[0],
      steps: [...(runs[0].steps || []), { case_id: "F3-P002-LIVE", state: "FAILED", message: "新增失败检查" }],
    };
    render(<RunComparisonPanel runs={[latest, runs[1]]} scenarios={[]} />);

    expect(screen.getByRole("row", { name: /服务在线状态/ })).toHaveTextContent("新增异常");
    expect(screen.getByText("2 项新增异常 · 1 项恢复")).toBeInTheDocument();
  });

  it("shows assertion-level newly failed and recovered differences", () => {
    const baseline = {
      ...runs[1],
      state: "FAILED",
      steps: [{ case_id: "F3-P002-READY", state: "FAILED", assertions: [{ name: "status", passed: false }, { name: "header", passed: true }] }],
    };
    const latest = {
      ...runs[0],
      steps: [{ case_id: "F3-P002-READY", state: "FAILED", assertions: [{ name: "status", passed: true }, { name: "header", passed: true }, { name: "schema", passed: false }] }],
    };
    render(<RunComparisonPanel runs={[latest, baseline]} scenarios={[]} />);

    const row = screen.getByRole("row", { name: /服务就绪状态/ });
    expect(row).toHaveTextContent("断言变化");
    expect(row).toHaveTextContent("新增失败：schema");
    expect(row).toHaveTextContent("恢复：status");
    expect(screen.getByText("1 项新增异常 · 1 项恢复")).toBeInTheDocument();
  });

  it("excludes runs whose server-owned evidence integrity is not verified", () => {
    render(<RunComparisonPanel runs={[runs[0], { ...runs[1], evidence_integrity: "FAILED" }, runs[2]]} scenarios={[]} />);

    expect(screen.getByLabelText("对比基线")).toHaveValue("run-older");
    expect(screen.queryByText("校验失败")).not.toBeInTheDocument();
    expect(screen.getAllByText("服务端已校验")).toHaveLength(2);
  });

  it("limits the visible trend to eight runs and marks missing duration without a valid bar", () => {
    const trendRuns = Array.from({ length: 9 }, (_, index): BlackboxRun => ({
      ...runs[1],
      run_id: `trend-${index + 1}`,
      started_at_utc: `2026-08-${String(17 + index).padStart(2, "0")}T02:00:00Z`,
      duration_ms: index === 8 ? null : 500 + index * 100,
    }));
    render(<RunComparisonPanel runs={trendRuns} scenarios={[]} />);

    expect(screen.getAllByTestId("trend-run")).toHaveLength(8);
    expect(screen.queryByText("08-17")).not.toBeInTheDocument();
    expect(screen.getByText("08-25")).toBeInTheDocument();
    expect(screen.getByLabelText(/08-25.*耗时未记录/).querySelector(".comparison-bar")).toBeNull();
    expect(screen.getByLabelText(/08-24.*1\.2 秒/)).toBeInTheDocument();
  });

  it("separates current registry scenarios from read-only historical contracts", () => {
    const historical = runs.slice(0, 2).map((run, index) => ({
      ...run,
      run_id: `historical-${index}`,
      scenario_id: "scenario.retired.v1",
    }));
    render(<RunComparisonPanel runs={[...runs, ...historical]} scenarios={[{ id: "scenario.foundation", title: "Foundation v2" }]} />);

    const select = screen.getByLabelText("场景");
    expect(select.querySelector('optgroup[label="当前登记场景"] option')?.textContent).toBe("Foundation v2");
    expect(select.querySelector('optgroup[label="历史契约（只读基线）"] option')?.textContent).toBe("历史检查（名称未登记）");
  });
});
