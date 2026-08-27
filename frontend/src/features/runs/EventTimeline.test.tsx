import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { EventTimeline } from "./EventTimeline";

afterEach(cleanup);

describe("EventTimeline", () => {
  it("renders a safe empty state when no events are available", () => {
    render(<EventTimeline events={[]} />);
    expect(screen.getByText("暂无事件时间线。")).toBeInTheDocument();
    expect(screen.queryByRole("list", { name: "运行事件时间线" })).not.toBeInTheDocument();
  });

  it("normalizes event states before rendering their localized labels", () => {
    render(
      <EventTimeline
        events={[
          {
            timestamp_utc: "2026-08-21T00:00:00Z",
            type: "step.started",
            state: " passed ",
            step_id: "F3-01",
            message: "完成",
          },
          {
            timestamp_utc: "2026-08-21T00:00:01Z",
            type: "run.blocked",
            state: "not-a-state",
            code: "BLACKBOX_NOT_ENABLED",
          },
        ]}
      />,
    );

    expect(screen.getByRole("list", { name: "运行事件时间线" })).toBeInTheDocument();
    expect(screen.getByText("通过")).toBeInTheDocument();
    expect(screen.getByText("状态未知")).toBeInTheDocument();
    expect(screen.getByText("完成")).toBeInTheDocument();
    expect(screen.getByText("BLACKBOX_NOT_ENABLED")).toBeInTheDocument();
    expect(screen.getByText(/F3-01/)).toBeInTheDocument();
  });

  it.each([
    ["PASSED", "通过"],
    ["FAILED", "未通过"],
    ["BLOCKED", "暂不可检查"],
    ["INCONCLUSIVE", "待确认"],
    ["ERROR", "读取异常"],
    ["INTERRUPTED", "异常中断"],
  ])("keeps %s distinct as %s", (state, label) => {
    render(<EventTimeline events={[{ type: "run.finished", state }]} />);
    expect(screen.getAllByText(label)).toHaveLength(2);
  });
});
