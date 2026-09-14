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
