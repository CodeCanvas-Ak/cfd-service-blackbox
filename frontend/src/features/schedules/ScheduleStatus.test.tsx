import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxSchedule } from "../../api/types";
import { ScheduleStatus } from "./ScheduleStatus";

const baseSchedule: BlackboxSchedule = {
  schedule_id: "weekday-foundation-v1",
  plan_id: "weekday.foundation.v1",
  scenario_ids: ["service.blackbox.foundation.v2"],
  enabled: true,
  state: "READY",
  timezone: "Asia/Shanghai",
  time_local: "10:00",
  window_start_local: "09:00",
  window_end_local: "18:00",
  weekdays: [1, 2, 3, 4, 5],
  retry_count: 0,
  stop_on_non_passed: true,
  authorization_configured: true,
  authorization_valid_from_utc: "2026-08-25T01:00:00Z",
  authorization_valid_until_utc: "2026-09-25T10:00:00Z",
  next_scheduled_for_utc: "2026-08-26T02:00:00Z",
  next_scheduled_for_local: "2026-08-26T10:00:00+08:00",
  last_trigger: null,
};

afterEach(cleanup);

describe("ScheduleStatus", () => {
  it("renders loading and API error as mutually exclusive local states", () => {
    const { rerender } = render(<ScheduleStatus loading schedules={undefined} onRetry={vi.fn()} />);
    expect(screen.getByText("正在读取定时计划…")).toBeInTheDocument();
    expect(screen.queryByText("定时计划读取失败。")).not.toBeInTheDocument();

    const retry = vi.fn();
    rerender(<ScheduleStatus loading={false} schedules={undefined} error={new Error("offline")} onRetry={retry} />);
    expect(screen.getByText("定时计划读取失败。")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "重新读取" }));
    expect(retry).toHaveBeenCalledOnce();
  });

  it("keeps a disabled schedule distinct from an authorization block", () => {
    const { rerender } = render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, enabled: false, state: "DISABLED", authorization_configured: false }]} onRetry={vi.fn()} />);
    expect(screen.getByText("计划未启用")).toBeInTheDocument();
    expect(screen.getByText(/定时执行默认关闭/)).toBeInTheDocument();

    rerender(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, authorization_configured: false, state: "BLOCKED_AUTHORIZATION" }]} onRetry={vi.fn()} />);
    expect(screen.getByText("等待调度授权")).toBeInTheDocument();
    expect(screen.getByText(/长期授权或有效期尚未满足/)).toBeInTheDocument();
  });

  it("shows the fixed Beijing window, next occurrence, authorization expiry, and safety policy when ready", () => {
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} onRetry={vi.fn()} />);

    expect(screen.getByText("等待下一次触发")).toBeInTheDocument();
    expect(screen.getByText("09:00–18:00 · 北京时间")).toBeInTheDocument();
    expect(screen.getByText("10:00 · 周一至周五")).toBeInTheDocument();
    expect(screen.getByText(/2026\/08\/26 10:00/)).toBeInTheDocument();
    expect(screen.getByText(/有效期至 2026\/09\/25 18:00/)).toBeInTheDocument();
    expect(screen.getByText("自动重试 0 次")).toBeInTheDocument();
    expect(screen.getByText("任一非通过后暂停")).toBeInTheDocument();
    expect(screen.getByText(/局部通过，不等于系统或完整切流通过/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /启用|编辑/ })).not.toBeInTheDocument();
  });

  it("renders ISO weekday 7 as Sunday", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, weekdays: [6, 7] }]} onRetry={vi.fn()} />);

    expect(screen.getByText("10:00 · 周六、周日")).toBeInTheDocument();
  });

  it("renders a skipped occurrence separately and associates its run id", () => {
    render(<ScheduleStatus loading={false} schedules={[{
      ...baseSchedule,
      state: "SKIPPED_ACTIVE_RUN",
      last_trigger: {
        status: "SKIPPED_ACTIVE_RUN",
        scheduled_for_utc: "2026-08-25T02:00:00Z",
        scheduled_for_local: "2026-08-25T10:00:00+08:00",
        recorded_at_utc: "2026-08-25T02:00:03Z",
        run_id: "run-already-active",
        reason: "ACTIVE_RUN_EXISTS",
      },
    }]} onRetry={vi.fn()} />);

    expect(screen.getByText("本次已跳过")).toBeInTheDocument();
    expect(screen.getByText("已有活动运行，本次跳过")).toBeInTheDocument();
    expect(screen.getByText("run_id run-already-active")).toBeInTheDocument();
    expect(screen.queryByText("暂不可检查")).not.toBeInTheDocument();
  });

  it("surfaces suspension without presenting it as a blackbox run state", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, state: "SUSPENDED_REVIEW", suspended_reason: "NON_PASSED_RUN" }]} onRetry={vi.fn()} />);

    expect(screen.getByText("已暂停待复核")).toBeInTheDocument();
    expect(screen.getByText("NON_PASSED_RUN")).toBeInTheDocument();
    expect(screen.queryByText("未通过")).not.toBeInTheDocument();
  });

  it("keeps invalid schedule configuration fail-closed", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, state: "CONFIGURATION_INVALID" }]} onRetry={vi.fn()} />);

    expect(screen.getByText("计划门禁阻断")).toBeInTheDocument();
    expect(screen.getByText(/当前不会自动创建运行/)).toBeInTheDocument();
  });
});
