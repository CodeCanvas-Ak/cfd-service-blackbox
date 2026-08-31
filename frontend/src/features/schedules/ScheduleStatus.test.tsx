import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BlackboxSchedule } from "../../api/types";
import { ScheduleStatus } from "./ScheduleStatus";

const baseSchedule: BlackboxSchedule = {
  contract_id: "revit-executor-formal-2.0.6",
  legacy: false,
  read_only: false,
  schedule_id: "weekday-foundation-v2",
  plan_id: "weekday.foundation.v2",
  scenario_ids: ["service.blackbox.foundation.v3"],
  allowed_scenario_ids: ["service.blackbox.foundation.v3"],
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

const noopSave = () => Promise.resolve(baseSchedule);

afterEach(cleanup);

describe("ScheduleStatus", () => {
  it("renders loading and API error as mutually exclusive local states", () => {
    const { rerender } = render(<ScheduleStatus loading schedules={undefined} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("正在读取定时计划…")).toBeInTheDocument();
    expect(screen.queryByText("定时计划读取失败。")).not.toBeInTheDocument();

    const retry = vi.fn();
    rerender(<ScheduleStatus loading={false} schedules={undefined} error={new Error("offline")} onRetry={retry} onSave={noopSave} />);
    expect(screen.getByText("定时计划读取失败。")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "重新读取" }));
    expect(retry).toHaveBeenCalledOnce();
  });

  it("keeps a disabled schedule distinct from an authorization block", () => {
    const { rerender } = render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, enabled: false, state: "DISABLED", authorization_configured: false }]} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("计划未启用")).toBeInTheDocument();
    expect(screen.getByText(/定时执行默认关闭/)).toBeInTheDocument();

    rerender(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, authorization_configured: false, state: "BLOCKED_AUTHORIZATION" }]} onRetry={vi.fn()} onSave={noopSave} />);
    expect(screen.getByText("等待调度授权")).toBeInTheDocument();
    expect(screen.getByText(/长期授权或有效期尚未满足/)).toBeInTheDocument();
  });

  it("shows the fixed Beijing window, next occurrence, authorization expiry, and safety policy when ready", () => {
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.getByText("等待下一次触发")).toBeInTheDocument();
    expect(screen.getByText("09:00–18:00 · 北京时间")).toBeInTheDocument();
    expect(screen.getByText("10:00 · 周一至周五")).toBeInTheDocument();
    expect(screen.getByText(/2026\/08\/26 10:00/)).toBeInTheDocument();
    expect(screen.getByText(/有效期至 2026\/09\/25 18:00/)).toBeInTheDocument();
    expect(screen.getByText("自动重试 0 次")).toBeInTheDocument();
    expect(screen.getByText("任一非通过后暂停")).toBeInTheDocument();
    expect(screen.getByText(/局部通过，不等于系统或完整切流通过/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "编辑计划" })).toBeEnabled();
  });

  it("renders ISO weekday 7 as Sunday", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, weekdays: [6, 7] }]} onRetry={vi.fn()} onSave={noopSave} />);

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
    }]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.getByText("本次已跳过")).toBeInTheDocument();
    expect(screen.getByText("已有活动运行，本次跳过")).toBeInTheDocument();
    expect(screen.getByText("run-already-active")).not.toBeVisible();
    expect(screen.getByText("技术信息")).toBeVisible();
    expect(screen.queryByText("暂不可检查")).not.toBeInTheDocument();
  });

  it("surfaces suspension without presenting it as a blackbox run state", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, state: "SUSPENDED_REVIEW", suspended_reason: "NON_PASSED_RUN" }]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.getByText("已暂停待复核")).toBeInTheDocument();
    expect(screen.getByText("上次检查需要人工复核")).toBeInTheDocument();
    expect(screen.getByText("NON_PASSED_RUN")).not.toBeVisible();
    expect(screen.queryByText("未通过")).not.toBeInTheDocument();
  });

  it("keeps invalid schedule configuration fail-closed", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, state: "CONFIGURATION_INVALID" }]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.getByText("计划门禁阻断")).toBeInTheDocument();
    expect(screen.getByText(/当前不会自动创建运行/)).toBeInTheDocument();
  });

  it("saves only the fixed scenario, weekdays, Beijing time, and enabled state in one request", async () => {
    const onSave = vi.fn().mockResolvedValue({
      ...baseSchedule,
      scenario_ids: ["service.blackbox.foundation.v3"],
      weekdays: [2, 4],
      time_local: "14:30",
      enabled: false,
    });
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} scenarios={[
      { id: "service.blackbox.foundation.v3", title: "正式服务器 Foundation 黑盒基线" },
      { id: "service.blackbox.executor-readonly.v3", title: "正式服务器 Executor/Registry 前置验收" },
      { id: "service.blackbox.sse-negative.v2", title: "不在计划允许范围" },
    ]} onRetry={vi.fn()} onSave={onSave} />);

    fireEvent.click(screen.getByRole("button", { name: "编辑计划" }));
    expect(screen.getByRole("option", { name: /正式服务器 Foundation 黑盒基线/ })).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: /正式服务器 Executor\/Registry 前置验收/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("option", { name: /不在计划允许范围/ })).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("触发时间 · 北京时间"), { target: { value: "14:30" } });
    fireEvent.click(screen.getByLabelText("周一"));
    fireEvent.click(screen.getByLabelText("周三"));
    fireEvent.click(screen.getByLabelText("周五"));
    fireEvent.click(screen.getByRole("checkbox", { name: /启用定时计划/ }));
    fireEvent.click(screen.getByRole("button", { name: "保存计划" }));

    expect(onSave).toHaveBeenCalledWith("weekday-foundation-v2", {
      enabled: false,
      scenario_id: "service.blackbox.foundation.v3",
      weekdays: [2, 4],
      time_local: "14:30",
    });
    expect(await screen.findByRole("button", { name: "编辑计划" })).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("计划已保存，未立即运行。");
    expect(screen.queryByLabelText("固定场景")).not.toBeInTheDocument();
  });

  it("keeps the draft open and unchanged when the explicit save fails", async () => {
    const onSave = vi.fn().mockRejectedValue(new Error("计划版本已变化，请重新确认。"));
    render(<ScheduleStatus loading={false} schedules={[baseSchedule]} onRetry={vi.fn()} onSave={onSave} />);

    fireEvent.click(screen.getByRole("button", { name: "编辑计划" }));
    fireEvent.change(screen.getByLabelText("触发时间 · 北京时间"), { target: { value: "16:45" } });
    fireEvent.click(screen.getByRole("button", { name: "保存计划" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("计划版本已变化，请重新确认。");
    expect(screen.getByLabelText("触发时间 · 北京时间")).toHaveValue("16:45");
    expect(screen.getByRole("button", { name: "保存计划" })).toBeEnabled();
  });

  it("stays read-only when the server does not publish an allowed scenario snapshot", () => {
    render(<ScheduleStatus loading={false} schedules={[{ ...baseSchedule, allowed_scenario_ids: undefined }]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.queryByRole("button", { name: "编辑计划" })).not.toBeInTheDocument();
    expect(screen.getByText("服务未提供本计划的可选场景清单，当前保持只读。")).toBeInTheDocument();
  });

  it("shows a legacy plan as frozen even when historical artifacts contain allowed scenarios and a suspension reason", () => {
    render(<ScheduleStatus loading={false} schedules={[{
      ...baseSchedule,
      contract_id: "revit-executor-formal-2.0.3",
      legacy: true,
      read_only: true,
      schedule_id: "weekday-foundation-v1",
      plan_id: "weekday.foundation.v1",
      state: "LEGACY_CONTRACT_DISABLED",
      suspended_reason: "NON_PASSED_RUN",
    }]} onRetry={vi.fn()} onSave={noopSave} />);

    expect(screen.getByText("历史契约计划")).toBeInTheDocument();
    expect(screen.getByText(/旧计划及 ledger 仅供追溯/)).toBeInTheDocument();
    expect(screen.getByText(/只读冻结，不会继承到新计划/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "编辑计划" })).not.toBeInTheDocument();
    expect(screen.queryByText("已暂停待复核")).not.toBeInTheDocument();
  });
});
