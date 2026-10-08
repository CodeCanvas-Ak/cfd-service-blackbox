import { beforeEach, describe, expect, it, vi } from "vitest";
import { historyFixture, runFixture } from "../test/fixtures";
import type { BlackboxHistoryQuery } from "./types";
import { blackboxApi } from "./blackboxApi";

const requestJsonMock = vi.hoisted(() => vi.fn());

vi.mock("./client", () => ({ requestJson: requestJsonMock }));

describe("blackboxApi quick-test", () => {
  beforeEach(() => requestJsonMock.mockReset());

  it("preserves a cooldown response from the start endpoint", async () => {
    requestJsonMock.mockRejectedValueOnce(Object.assign(new Error("冷却中"), { status: 429, payload: { code: "QUICK_TEST_COOLDOWN", retry_after_seconds: 42 } }));
    await expect(blackboxApi.startQuickTest()).rejects.toMatchObject({ status: 429, payload: { retry_after_seconds: 42 } });
  });

  it("rejects malformed start and run summaries", async () => {
    requestJsonMock.mockResolvedValueOnce({ available: true, retry_after_seconds: -1 });
    await expect(blackboxApi.getQuickTestStatus()).rejects.toThrow("一键测试状态不完整");
    requestJsonMock.mockResolvedValueOnce({ run: { state: "RUNNING" } });
    await expect(blackboxApi.startQuickTest()).rejects.toThrow("一键测试摘要不完整");
    requestJsonMock.mockResolvedValueOnce({ run_id: "run-1", scenario_id: "service.blackbox.foundation.v3" });
    await expect(blackboxApi.getRun("run-1")).resolves.toMatchObject({ run_id: "run-1" });
  });
});

describe("blackboxApi.getRuns", () => {
  beforeEach(() => requestJsonMock.mockReset());

  it("preserves server history warnings alongside runs", async () => {
    requestJsonMock.mockResolvedValueOnce({
      runs: [runFixture],
      warnings: [{ code: "EVIDENCE_ISOLATED", run_id: runFixture.run_id, reason: "final.commit missing" }],
    });

    await expect(blackboxApi.getRuns()).resolves.toEqual({
      runs: [runFixture],
      warnings: [{ code: "EVIDENCE_ISOLATED", run_id: runFixture.run_id, reason: "final.commit missing" }],
      next_cursor: null,
      has_more: false,
    });
  });

  it("normalizes legacy array responses to an empty warning list", async () => {
    requestJsonMock.mockResolvedValueOnce(historyFixture.runs);
    await expect(blackboxApi.getRuns()).resolves.toEqual({ runs: historyFixture.runs, warnings: [], next_cursor: null, has_more: false });
  });

  it("defaults missing runs and warnings fields without inventing a result", async () => {
    requestJsonMock.mockResolvedValueOnce({});
    await expect(blackboxApi.getRuns()).resolves.toEqual({ runs: [], warnings: [], next_cursor: null, has_more: false });
  });

  it("encodes controlled paging, scenario, time, and terminal-state filters", async () => {
    requestJsonMock.mockResolvedValueOnce({ runs: [], warnings: [], next_cursor: "next", has_more: true });

    await expect(blackboxApi.getRuns({
      cursor: "cursor-value",
      page_size: 25,
      scenario_id: "service.blackbox.foundation.v3",
      started_from_utc: "2026-08-26T00:00:00Z",
      started_to_utc: "2026-08-27T00:00:00Z",
      states: ["FAILED", "INTERRUPTED"],
    })).resolves.toMatchObject({ next_cursor: "next", has_more: true });

    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("page_size=25"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("cursor=cursor-value"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("scenario_id=service.blackbox.foundation.v3"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("started_from_utc=2026-08-26T00%3A00%3A00Z"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("started_to_utc=2026-08-27T00%3A00%3A00Z"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("state=FAILED%2CINTERRUPTED"));
  });

  it("keeps non-terminal states out of the history query type", () => {
    const terminalQuery: BlackboxHistoryQuery = { states: ["FAILED", "INTERRUPTED"] };
    // @ts-expect-error History filtering is a terminal-result contract.
    const runningQuery: BlackboxHistoryQuery = { states: ["RUNNING"] };

    expect(terminalQuery.states).toEqual(["FAILED", "INTERRUPTED"]);
    expect(runningQuery.states).toEqual(["RUNNING"]);
  });
});

describe("blackboxApi.getAuthMonitorStatus", () => {
  beforeEach(() => requestJsonMock.mockReset());

  const valid = {
    schema_version: 1,
    monitor_name: "Copilot for Design 认证与固定文字 AI 监测",
    result: "Not configured",
    observed_at_utc: null,
    target_accessed: false,
    profile_configured: false,
    session_state: "NOT_CHECKED",
    surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false },
    identity: { authenticated: false, account_present: false, device_present: false },
    ai: { request_sent: false, sse_started: false, terminal_received: false, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: false },
    failure_stage: null,
    redacted_summary: "尚未启用认证监测。",
  };

  it("reads the fixed local summary endpoint", async () => {
    requestJsonMock.mockResolvedValueOnce(valid);
    await expect(blackboxApi.getAuthMonitorStatus()).resolves.toEqual(valid);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/auth-monitor/status");
  });

  it("rejects malformed payloads and unexpected secret-shaped fields", async () => {
    requestJsonMock.mockResolvedValueOnce({ ...valid, ai: { ...valid.ai, tool_call_detected: "false" } });
    await expect(blackboxApi.getAuthMonitorStatus()).rejects.toThrow("认证监测摘要不完整");
    requestJsonMock.mockResolvedValueOnce({ ...valid, api_key: "<redacted>" });
    await expect(blackboxApi.getAuthMonitorStatus()).rejects.toThrow("认证监测摘要不完整");
  });

  it("accepts only the two redacted session verification fields", async () => {
    const verification = { observed_at_utc: "2026-10-08T06:00:00Z", state: "HEALTHY" };
    requestJsonMock.mockResolvedValueOnce({ ...valid, session_verification: verification });
    await expect(blackboxApi.getAuthMonitorStatus()).resolves.toMatchObject({ session_verification: verification });
    requestJsonMock.mockResolvedValueOnce({ ...valid, session_verification: { ...verification, token: "not-allowed" } });
    await expect(blackboxApi.getAuthMonitorStatus()).rejects.toThrow("认证监测摘要不完整");
  });

  it("rejects an unexpected monitor identity or a non-UTC observation time", async () => {
    requestJsonMock.mockResolvedValueOnce({ ...valid, monitor_name: "other-monitor" });
    await expect(blackboxApi.getAuthMonitorStatus()).rejects.toThrow("认证监测摘要不完整");
    requestJsonMock.mockResolvedValueOnce({ ...valid, observed_at_utc: "not-a-time" });
    await expect(blackboxApi.getAuthMonitorStatus()).rejects.toThrow("认证监测摘要不完整");
  });
});

describe("blackboxApi.getSchedules", () => {
  beforeEach(() => requestJsonMock.mockReset());

  it("reads the server-owned schedule snapshot", async () => {
    const payload = { schedules: [{
      contract_id: "revit-executor-formal-2.0.12", legacy: false, read_only: false,
      schedule_id: "automated-suite-v1", plan_id: "automated-suite.v1",
      scenario_ids: ["service.blackbox.acceptance-suite.v2"], allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      enabled: false, state: "DISABLED", cadence: "WEEKDAYS", timezone: "Asia/Shanghai", time_local: "10:00",
      window_start_local: "09:00", window_end_local: "18:00", weekdays: [1, 2, 3, 4, 5],
      retry_count: 0, stop_on_non_passed: true, authorization_configured: false,
    }] };
    requestJsonMock.mockResolvedValueOnce(payload);

    await expect(blackboxApi.getSchedules()).resolves.toEqual(payload);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules");
  });

  it("updates one fixed schedule without accepting arbitrary request fields", async () => {
    const updated = {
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
      cadence: "HOURLY",
      timezone: "Asia/Shanghai",
      time_local: "10:30",
      window_start_local: "09:00",
      window_end_local: "18:00",
      weekdays: [1, 2, 3, 4, 5],
      retry_count: 0,
      stop_on_non_passed: true,
      authorization_configured: true,
    };
    requestJsonMock.mockResolvedValueOnce({ schedule: updated });

    await expect(blackboxApi.updateSchedule("automated-suite-v1", {
      enabled: true,
      cadence: "HOURLY",
      time_local: "10:30",
    })).resolves.toBe(updated);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules/automated-suite-v1", {
      method: "PUT",
      body: JSON.stringify({
        enabled: true,
        cadence: "HOURLY",
        time_local: "10:30",
      }),
    });
  });

  it("rejects an incomplete update response instead of publishing a fake saved state", async () => {
    requestJsonMock.mockResolvedValueOnce({ schedule: { schedule_id: "weekday-foundation-v2" } });

    await expect(blackboxApi.updateSchedule("automated-suite-v1", {
      enabled: false,
      cadence: "DAILY",
      time_local: "10:00",
    })).rejects.toThrow("服务返回的定时计划摘要不完整。");
  });

  it("rejects a schedule response that echoes raw authorization input", async () => {
    requestJsonMock.mockResolvedValueOnce({ schedules: [{
      contract_id: "revit-executor-formal-2.0.12", legacy: false, read_only: false,
      schedule_id: "automated-suite-v1", plan_id: "automated-suite.v1",
      scenario_ids: ["service.blackbox.acceptance-suite.v2"], allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      enabled: true, state: "READY", cadence: "DAILY", timezone: "Asia/Shanghai", time_local: "10:00",
      window_start_local: "09:00", window_end_local: "18:00", weekdays: [1, 2, 3, 4, 5, 6, 7],
      retry_count: 0, stop_on_non_passed: true, authorization_configured: true,
      authorization_reference: "must-not-be-published",
    }] });
    await expect(blackboxApi.getSchedules()).rejects.toThrow("服务返回的定时计划列表不完整。");
  });

  it("reads validated occurrence history", async () => {
    const occurrences = [{ scheduled_for_utc: "2026-09-02T02:00:00Z", scheduled_for_local: "2026-09-02T10:00:00+08:00", status: "COMPLETED", recorded_at_utc: "2026-09-02T02:02:00Z", run_id: "run-1", run_terminal_state: "PASSED", evidence_integrity: "COMMITTED", reason: null }];
    requestJsonMock.mockResolvedValueOnce({ occurrences });
    await expect(blackboxApi.getScheduleOccurrences("automated-suite-v1")).resolves.toEqual({ occurrences });
    expect(requestJsonMock).toHaveBeenLastCalledWith("/api/schedules/automated-suite-v1/occurrences?limit=20");
  });

  it("rejects malformed occurrence history", async () => {
    requestJsonMock.mockResolvedValueOnce({ occurrences: [{ status: "COMPLETED" }] });
    await expect(blackboxApi.getScheduleOccurrences("automated-suite-v1")).rejects.toThrow("服务返回的定时记录列表不完整。");
  });
});
