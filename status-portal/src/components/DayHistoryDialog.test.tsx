import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AuthenticatedBrowserStatus, CheckSummary, StatusHistoryDay } from "../api";
import { DayHistoryDialog } from "./DayHistoryDialog";

const selectedDay: StatusHistoryDay = {
  date: "2026-09-07",
  state: "ATTENTION",
  total_runs: 3,
  healthy_runs: 2,
  attention_runs: 1,
  checking_runs: 0,
  unknown_runs: 0,
};

const checkHistory: StatusHistoryDay = {
  ...selectedDay,
  state: "HEALTHY",
  total_runs: 2,
  healthy_runs: 2,
  attention_runs: 0,
};

const checks: CheckSummary[] = [{
  key: "service-entry",
  name: "服务入口",
  state: "HEALTHY",
  checked_at_utc: "2026-09-07T01:58:00Z",
  duration_ms: 320,
  reason: "入口响应符合固定检查要求。",
  recent_states: ["HEALTHY"],
  history_days: [checkHistory],
}];

const aiCheckWithoutResult: CheckSummary = {
  key: "ai-service-connectivity",
  name: "AI 服务连通性",
  state: "UNKNOWN",
  checked_at_utc: null,
  duration_ms: null,
  reason: "尚未获得这项检查的有效结果。",
  recent_states: [],
  history_days: [],
};

const authenticatedBrowser: AuthenticatedBrowserStatus = {
  result: "Pass",
  observed_at_utc: "2026-09-07T01:59:00Z",
  target_accessed: true,
  profile_configured: true,
  session_state: "AUTHENTICATED",
  surface: {
    unauthenticated_gate_checked: true,
    unauthenticated_gate_passed: true,
    authenticated_floating_checked: true,
    authenticated_floating_visible: true,
  },
  identity: { authenticated: true, account_present: true, device_present: true },
  ai: {
    request_sent: true,
    sse_started: true,
    terminal_received: true,
    tool_call_detected: false,
    provider_or_key_input_required: false,
    conversation_restored: true,
  },
  failure_stage: null,
  summary: "登录认证检查正常。",
};

afterEach(cleanup);

describe("DayHistoryDialog", () => {
  it("shows individual run times and their check states for the selected day", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={null}
      historyRuns={[
        {
          started_at_utc: "2026-09-07T01:00:00Z",
          ended_at_utc: "2026-09-07T01:05:00Z",
          state: "HEALTHY",
          checks: [{ key: "service-entry", name: "服务入口", state: "HEALTHY" }],
        },
        {
          started_at_utc: "2026-09-07T07:00:00Z",
          ended_at_utc: "2026-09-07T07:05:00Z",
          state: "ATTENTION",
          checks: [{ key: "service-entry", name: "服务入口", state: "ATTENTION" }],
        },
      ]}
      stale={false}
      onClose={() => undefined}
    />);

    expect(screen.getByRole("heading", { name: "按运行时间查看" })).toBeInTheDocument();
    expect(screen.getByText("2 次运行")).toBeInTheDocument();
    expect(screen.getAllByText(/09:05|15:05/)).toHaveLength(2);
    const runs = document.querySelectorAll(".day-history-run");
    expect(runs).toHaveLength(2);
    fireEvent.click((runs[0] as HTMLElement).querySelector("summary") as HTMLElement);
    expect(within(runs[0] as HTMLElement).getAllByText("需关注")).toHaveLength(2);
  });

  it("shows the eight fixed checks and the SSO login result for the selected day", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={authenticatedBrowser}
      stale={false}
      onClose={() => undefined}
    />);

    expect(screen.getByRole("heading", { name: /9月7日/ })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "八项检查结果" })).toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(8);
    const serviceRow = screen.getByText("服务入口").closest("li");
    expect(within(serviceRow as HTMLElement).getByText("2 次记录：正常 2 次。")).toBeInTheDocument();
    expect(within(serviceRow as HTMLElement).getByText("正常")).toBeInTheDocument();
    const authRow = screen.getByText("SSO 登录认证").closest("li");
    expect(within(authRow as HTMLElement).getByText("登录认证已完成。")).toBeInTheDocument();
    expect(within(authRow as HTMLElement).queryByText("SSO 登录身份已确认，固定文字 AI 会话探测通过。")).not.toBeInTheDocument();
    expect(within(authRow as HTMLElement).getByText("正常")).toBeInTheDocument();
  });

  it("shows hourly SSO authentication runs for the selected day", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={authenticatedBrowser}
      selectedCheckKey="sso-authentication"
      historyRuns={[
        {
          started_at_utc: "2026-09-07T01:00:00Z",
          ended_at_utc: "2026-09-07T01:01:00Z",
          state: "HEALTHY",
          checks: [{ key: "sso-authentication", name: "SSO 登录认证", state: "HEALTHY" }],
        },
        {
          started_at_utc: "2026-09-07T02:00:00Z",
          ended_at_utc: "2026-09-07T02:01:00Z",
          state: "ATTENTION",
          checks: [{ key: "sso-authentication", name: "SSO 登录认证", state: "ATTENTION" }],
        },
      ]}
      stale={false}
      onClose={() => undefined}
    />);

    expect(screen.getByRole("heading", { name: "SSO 登录认证检查结果" })).toBeInTheDocument();
    expect(screen.getByText("2 次运行")).toBeInTheDocument();
    expect(screen.getAllByText(/09:01|10:01/)).toHaveLength(2);
  });

  it("does not backfill the latest SSO result into a different day", () => {
    render(<DayHistoryDialog
      day={{ ...selectedDay, date: "2026-09-06" }}
      checks={checks}
      authenticatedBrowser={authenticatedBrowser}
      stale={false}
      onClose={() => undefined}
    />);

    const authRow = screen.getByText("SSO 登录认证").closest("li");
    expect(within(authRow as HTMLElement).getByText("当日未测试。")).toBeInTheDocument();
    expect(within(authRow as HTMLElement).getByText("当日未测试")).toBeInTheDocument();
  });

  it("limits a component history dialog to the selected check", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={authenticatedBrowser}
      selectedCheckKey="service-entry"
      stale={false}
      onClose={() => undefined}
    />);

    expect(screen.getByRole("heading", { name: "服务入口检查结果" })).toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(1);
    expect(screen.getByText("服务入口")).toBeInTheDocument();
    expect(screen.queryByText("SSO 登录认证")).not.toBeInTheDocument();
  });

  it.each(["service-entry", "ai-service-connectivity"] as const)(
    "uses the %s result, not the whole batch result, for a selected check run",
    (selectedCheckKey) => {
      const name = selectedCheckKey === "service-entry" ? "服务入口" : "AI 服务连通性";
      render(<DayHistoryDialog
        day={selectedDay}
        checks={checks}
        authenticatedBrowser={null}
        selectedCheckKey={selectedCheckKey}
        includeAi
        historyRuns={[{
          started_at_utc: "2026-09-07T07:00:00Z",
          ended_at_utc: "2026-09-07T07:05:00Z",
          state: "ATTENTION",
          checks: [
            { key: selectedCheckKey, name, state: "HEALTHY" },
            { key: "ai-session", name: "Agent 与命令", state: "ATTENTION" },
          ],
        }]}
        stale={false}
        onClose={() => undefined}
      />);

      const run = document.querySelector(".day-history-run") as HTMLElement;
      expect(within(run.querySelector("summary") as HTMLElement).getByText("正常")).toBeInTheDocument();
      fireEvent.click(run.querySelector("summary") as HTMLElement);
      expect(within(run).getAllByText("正常")).toHaveLength(2);
      expect(within(run).queryByText("需关注")).not.toBeInTheDocument();
    },
  );

  it("keeps a selected failing check visible when the whole batch passed", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={null}
      selectedCheckKey="service-entry"
      historyRuns={[{
        started_at_utc: "2026-09-07T07:00:00Z",
        ended_at_utc: "2026-09-07T07:05:00Z",
        state: "HEALTHY",
        checks: [{ key: "service-entry", name: "服务入口", state: "ATTENTION" }],
      }]}
      stale={false}
      onClose={() => undefined}
    />);

    const run = document.querySelector(".day-history-run") as HTMLElement;
    expect(within(run.querySelector("summary") as HTMLElement).getByText("需关注")).toBeInTheDocument();
  });

  it("explains a batch warning when all component checks are healthy", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={null}
      historyRuns={[{
        started_at_utc: "2026-09-07T07:00:00Z",
        ended_at_utc: "2026-09-07T07:05:00Z",
        state: "ATTENTION",
        checks: [
          { key: "service-entry", name: "服务入口", state: "HEALTHY" },
          { key: "batch-result", name: "本次运行结果", state: "ATTENTION" },
        ],
      }]}
      stale={false}
      onClose={() => undefined}
    />);

    const run = document.querySelector(".day-history-run") as HTMLElement;
    fireEvent.click(run.querySelector("summary") as HTMLElement);
    expect(within(run).getByText("本次运行结果")).toBeInTheDocument();
    expect(within(run).getAllByText("需关注")).toHaveLength(2);
  });

  it("labels an untested selected check as untested instead of unknown", () => {
    render(<DayHistoryDialog
      day={selectedDay}
      checks={[aiCheckWithoutResult]}
      authenticatedBrowser={null}
      selectedCheckKey="ai-service-connectivity"
      stale={false}
      includeAi
      onClose={() => undefined}
    />);

    expect(screen.getByRole("heading", { name: "AI 服务连通性检查结果" })).toBeInTheDocument();
    expect(document.querySelector(".day-history-summary .state-mark")).toHaveTextContent("当日未测试");
    expect(screen.queryByText("当前状态未知")).not.toBeInTheDocument();
    expect(screen.getAllByText("当日未测试。")).toHaveLength(2);
  });

  it("fails closed when the retained snapshot is stale and closes with Escape", () => {
    const onClose = vi.fn();
    render(<DayHistoryDialog
      day={selectedDay}
      checks={checks}
      authenticatedBrowser={authenticatedBrowser}
      stale
      onClose={onClose}
    />);

    const serviceRow = screen.getByText("服务入口").closest("li");
    expect(within(serviceRow as HTMLElement).getByText("当前无法确认这一天的最新状态。")).toBeInTheDocument();
    expect(within(serviceRow as HTMLElement).getByText("未知")).toBeInTheDocument();
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
