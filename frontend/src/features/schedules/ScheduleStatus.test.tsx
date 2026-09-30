import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxSchedule } from "../../api/types";
import { ScheduleStatus } from "./ScheduleStatus";

const baseSchedule: BlackboxSchedule = {
  contract_id: "revit-executor-formal-2.0.12",
  legacy: false,
  read_only: false,
  schedule_id: "automated-suite-v1",
  plan_id: "automated-suite.v1",
  scenario_ids: ["service.blackbox.acceptance-suite.v2"],
  scenario_id: "service.blackbox.acceptance-suite.v2",
  allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
  enabled: true,
  state: "READY",
  cadence: "WEEKDAYS",
  timezone: "Asia/Shanghai",
  time_local: "10:00",
  window_start_local: "09:00",
  window_end_local: "18:00",
  weekdays: [1, 2, 3, 4, 5],
  retry_count: 0,
  stop_on_non_passed: false,
  next_scheduled_for_utc: "2026-09-03T02:00:00Z",
  next_scheduled_for_local: "2026-09-03T10:00:00+08:00",
  last_trigger: null,
};

const noopSave = () => Promise.resolve(baseSchedule);

afterEach(cleanup);

describe("ScheduleStatus", () => {
  it("renders loading and API error as mutually exclusive local states", () => {
    const { rerender } = render(<ScheduleStatus loading schedules={undefined} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("正在读取定时计划…")).toBeInTheDocument();
    expect(screen.queryByText("定时计划读取失败。")).not.toBeInTheDocument();
    const retry = vi.fn();
    rerender(<ScheduleStatus loading={false} schedules={undefined} error={new Error("offline")} onRetry={retry} onSave={noopSave} />);
    fireEvent.click(screen.getByRole("button", { name: "重新读取" }));
    expect(retry).toHaveBeenCalledOnce();
  });

  it("shows one complete-suite card and hides legacy Foundation plans in a disclosure", () => {
    const legacy = { ...baseSchedule, legacy: true, read_only: true, schedule_id: "weekday-foundation-v2", plan_id: "weekday.foundation.v2", scenario_ids: ["service.blackbox.foundation.v3"], scenario_id: "service.blackbox.foundation.v3", enabled: false, state: "HISTORICAL_READ_ONLY" };
    render(<ScheduleStatus loading={false} schedules={[baseSchedule, legacy]} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByRole("heading", { name: "完整自动检查定时运行" })).toBeVisible();
    expect(screen.getByText("完整自动检查")).toBeVisible();
    expect(screen.getByText("历史计划（1）")).toBeVisible();
    expect(screen.getByText("Foundation 历史计划")).not.toBeVisible();
    expect(screen.queryByText("立即运行")).not.toBeInTheDocument();
  });

  it("shows disabled and suspended states with their unavailable reason", () => {
    const { rerender } = render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, enabled: false, state: "DISABLED", unavailable_reason: "SCHEDULE_DISABLED" }]} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("未启用")).toBeVisible();
    expect(screen.getAllByText("计划尚未启用。").length).toBeGreaterThan(0);
    rerender(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, state: "SUSPENDED", suspended_reason: "SCHEDULE_RUN_FAILED" }]} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("运行记录异常")).toBeVisible();
  });

  it("offers four fixed cadence presets and saves only the v3 schedule fields", async () => {
    const onSave = vi.fn().mockResolvedValue({ ...baseSchedule, cadence: "HOURLY", time_local: "00:30" });
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} onRetry={vi.fn()} onSave={onSave} />);
    fireEvent.click(screen.getByRole("button", { name: "配置计划" }));
    expect(screen.getAllByRole("radio")).toHaveLength(4);
    expect(screen.getByLabelText(/每天每小时/)).toBeInTheDocument();
    expect(screen.getByLabelText(/每天一次/)).toBeInTheDocument();
    expect(screen.getByLabelText(/工作日一次/)).toBeInTheDocument();
    expect(screen.getByLabelText(/工作日每小时/)).toBeInTheDocument();
    expect(screen.queryByLabelText("周一")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("固定场景")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("授权引用")).not.toBeInTheDocument();
    expect(screen.queryByText("授权到期")).not.toBeInTheDocument();
    fireEvent.click(screen.getByLabelText(/每天每小时/));
    fireEvent.change(screen.getByLabelText("每小时分钟锚点 · 北京时间"), { target: { value: "00:30" } });
    fireEvent.click(screen.getByRole("button", { name: "保存计划" }));
    expect(onSave).toHaveBeenCalledWith("automated-suite-v1", { enabled: true, cadence: "HOURLY", time_local: "00:30" });
    expect(await screen.findByText("计划已保存，未立即运行。")).toBeVisible();
  });

  it("saves a disabled plan without extra fields", () => {
    const onSave = vi.fn().mockResolvedValue(baseSchedule);
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, enabled: false, state: "DISABLED" }]} onRetry={vi.fn()} onSave={onSave} />);
    fireEvent.click(screen.getByRole("button", { name: "配置计划" }));
    fireEvent.click(screen.getByRole("button", { name: "保存计划" }));
    expect(onSave).toHaveBeenCalledWith("automated-suite-v1", { enabled: false, cadence: "WEEKDAYS", time_local: "10:00" });
  });

  it("shows five newest occurrences and opens the associated run", () => {
    const onViewRun = vi.fn();
    const occurrences = Array.from({ length: 6 }, (_, index) => ({ scheduled_for_utc: `2026-09-0${index + 1}T02:00:00Z`, scheduled_for_local: `2026-09-0${index + 1}T10:00:00+08:00`, recorded_at_utc: `2026-09-0${index + 1}T02:00:02Z`, status: index === 1 ? "SKIPPED_ACTIVE_RUN" : "COMPLETED", run_id: index === 1 ? null : `run-${index}`, run_terminal_state: index === 1 ? null : "PASSED", evidence_integrity: index === 1 ? null : "COMMITTED", reason: index === 1 ? "ACTIVE_RUN_EXISTS" : null }));
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} occurrences={occurrences} onRetry={vi.fn()} onSave={noopSave} onViewRun={onViewRun} />);
    expect(screen.getAllByRole("article")).toHaveLength(6);
    expect(screen.getAllByRole("button", { name: "查看运行结果" })).toHaveLength(4);
    fireEvent.click(screen.getAllByRole("button", { name: "查看运行结果" })[0]);
    expect(onViewRun).toHaveBeenCalledWith("run-0");
    expect(screen.getByText("上一轮仍在运行，本次已跳过")).toBeVisible();
  });

});
