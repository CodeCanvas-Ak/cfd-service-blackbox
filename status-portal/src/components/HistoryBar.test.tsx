import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import type { StatusHistoryDay } from "../api";
import { HistoryBar } from "./HistoryBar";

afterEach(cleanup);

it("opens the selected calendar day when an onDayClick handler is provided", () => {
  const day: StatusHistoryDay = {
    date: "2026-09-07",
    state: "HEALTHY",
    total_runs: 2,
    healthy_runs: 2,
    attention_runs: 0,
    checking_runs: 0,
    unknown_runs: 0,
  };
  const onDayClick = vi.fn();
  render(<HistoryBar days={[day]} onDayClick={onDayClick} />);

  fireEvent.click(screen.getByRole("button", { name: /9月7日.+点击查看当天情况/ }));
  expect(onDayClick).toHaveBeenCalledWith(day);
});

it("keeps the calendar day as the outer cell and splits it by individual runs", () => {
  const day: StatusHistoryDay = {
    date: "2026-09-07",
    state: "ATTENTION",
    total_runs: 3,
    healthy_runs: 2,
    attention_runs: 1,
    checking_runs: 0,
    unknown_runs: 0,
  };
  render(<HistoryBar
    days={[day]}
    segments={[
      { started_at_utc: "2026-09-07T01:00:00Z", ended_at_utc: "2026-09-07T01:01:00Z", state: "HEALTHY" },
      { started_at_utc: "2026-09-07T02:00:00Z", ended_at_utc: "2026-09-07T02:01:00Z", state: "ATTENTION" },
      { started_at_utc: "2026-09-07T03:00:00Z", ended_at_utc: "2026-09-07T03:01:00Z", state: "HEALTHY" },
    ]}
  />);

  const dayCell = screen.getByTitle(/9月7日.+已细分 3 次/);
  expect(dayCell).toHaveClass("has-segments");
  expect(dayCell.querySelectorAll(".history-bar-segment")).toHaveLength(3);
});
