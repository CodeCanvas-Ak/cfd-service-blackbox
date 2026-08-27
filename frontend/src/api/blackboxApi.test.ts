import { beforeEach, describe, expect, it, vi } from "vitest";
import { historyFixture, runFixture } from "../test/fixtures";
import type { BlackboxHistoryQuery } from "./types";
import { blackboxApi } from "./blackboxApi";

const requestJsonMock = vi.hoisted(() => vi.fn());

vi.mock("./client", () => ({ requestJson: requestJsonMock }));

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
      scenario_id: "service.blackbox.foundation.v2",
      started_from_utc: "2026-08-26T00:00:00Z",
      started_to_utc: "2026-08-27T00:00:00Z",
      states: ["FAILED", "INTERRUPTED"],
    })).resolves.toMatchObject({ next_cursor: "next", has_more: true });

    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("page_size=25"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("cursor=cursor-value"));
    expect(requestJsonMock).toHaveBeenCalledWith(expect.stringContaining("scenario_id=service.blackbox.foundation.v2"));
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

describe("blackboxApi.getSchedules", () => {
  beforeEach(() => requestJsonMock.mockReset());

  it("reads the server-owned schedule snapshot", async () => {
    const payload = { schedules: [{ schedule_id: "weekday-foundation-v1", plan_id: "weekday.foundation.v1", enabled: false }] };
    requestJsonMock.mockResolvedValueOnce(payload);

    await expect(blackboxApi.getSchedules()).resolves.toBe(payload);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules");
  });

  it("updates one fixed schedule without accepting arbitrary request fields", async () => {
    const updated = {
      schedule_id: "weekday-foundation-v1",
      plan_id: "weekday.foundation.v1",
      scenario_ids: ["service.blackbox.foundation.v2"],
      scenario_id: "service.blackbox.foundation.v2",
      allowed_scenario_ids: ["service.blackbox.foundation.v2"],
      enabled: true,
      state: "READY",
      timezone: "Asia/Shanghai",
      time_local: "10:30",
      window_start_local: "09:00",
      window_end_local: "18:00",
      weekdays: [1, 3, 5],
      retry_count: 0,
      stop_on_non_passed: true,
      authorization_configured: true,
    };
    requestJsonMock.mockResolvedValueOnce({ schedule: updated });

    await expect(blackboxApi.updateSchedule("weekday-foundation-v1", {
      enabled: true,
      scenario_id: "service.blackbox.foundation.v2",
      weekdays: [1, 3, 5],
      time_local: "10:30",
    })).resolves.toBe(updated);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules/weekday-foundation-v1", {
      method: "PUT",
      body: JSON.stringify({
        enabled: true,
        scenario_id: "service.blackbox.foundation.v2",
        weekdays: [1, 3, 5],
        time_local: "10:30",
      }),
    });
  });

  it("rejects an incomplete update response instead of publishing a fake saved state", async () => {
    requestJsonMock.mockResolvedValueOnce({ schedule: { schedule_id: "weekday-foundation-v1" } });

    await expect(blackboxApi.updateSchedule("weekday-foundation-v1", {
      enabled: false,
      scenario_id: "service.blackbox.foundation.v2",
      weekdays: [1],
      time_local: "10:00",
    })).rejects.toThrow("服务返回的定时计划摘要不完整。");
  });
});

describe("blackboxApi acceptance batches", () => {
  beforeEach(() => requestJsonMock.mockReset());

  const batch = {
    batch_id: "ab_0123456789abcdef0123456789abcdef",
    label: "Executor 2.0.3 验收",
    device_alias: "device-01",
    test_model_alias: "model-copy-01",
    authorization_reference_fingerprint: "0123456789abcdef",
    authorized_from_utc: "2026-08-26T00:00:00Z",
    authorized_until_utc: "2026-08-27T00:00:00Z",
    created_at_utc: "2026-08-26T00:00:00Z",
    updated_at_utc: "2026-08-26T00:00:00Z",
    status: "INCOMPLETE",
    tracks: [
      { track_id: "foundation", kind: "AUTOMATED", scenario_id: "service.blackbox.foundation.v2", status: "NOT_LINKED" },
      { track_id: "executor", kind: "AUTOMATED", scenario_id: "service.blackbox.executor-readonly.v2", status: "NOT_LINKED" },
      { track_id: "command", kind: "AUTOMATED", scenario_id: "service.blackbox.command-readonly.v2", status: "NOT_LINKED" },
      { track_id: "sse", kind: "AUTOMATED", scenario_id: "service.blackbox.sse-negative.v1", status: "NOT_LINKED" },
      { track_id: "client_revit", kind: "MANUAL", status: "NOT_REVIEWED" },
      { track_id: "command_oracle", kind: "MANUAL", status: "NOT_REVIEWED" },
      { track_id: "websocket_recovery", kind: "MANUAL", status: "NOT_REVIEWED" },
      { track_id: "multi_device", kind: "MANUAL", status: "NOT_REVIEWED" },
      { track_id: "exit_restart", kind: "MANUAL", status: "NOT_REVIEWED" },
    ],
  };

  it("reads the server-owned batch list", async () => {
    requestJsonMock.mockResolvedValueOnce({ batches: [batch] });
    await expect(blackboxApi.getAcceptanceBatches()).resolves.toEqual({ batches: [batch] });
    expect(requestJsonMock).toHaveBeenCalledWith("/api/acceptance-batches");
  });

  it("rejects a missing list or an incomplete batch instead of publishing an empty state", async () => {
    requestJsonMock.mockResolvedValueOnce({});
    await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");

    requestJsonMock.mockResolvedValueOnce({ batches: [{ batch_id: batch.batch_id, label: batch.label, status: "INCOMPLETE", tracks: [] }] });
    await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");
  });

  it("submits the full authorization reference only in the create request", async () => {
    const request = {
      label: batch.label,
      device_alias: batch.device_alias,
      test_model_alias: batch.test_model_alias,
      authorization_reference: "approval-ticket-secret-value",
      authorized_from_utc: batch.authorized_from_utc,
      authorized_until_utc: batch.authorized_until_utc,
    };
    requestJsonMock.mockResolvedValueOnce(batch);

    await expect(blackboxApi.createAcceptanceBatch(request)).resolves.toBe(batch);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/acceptance-batches", { method: "POST", body: JSON.stringify(request) });
    expect(JSON.stringify(batch)).not.toContain(request.authorization_reference);
  });

  it("updates one fixed track without widening the request", async () => {
    const request = { run_id: "run-verified" };
    requestJsonMock.mockResolvedValueOnce(batch);

    await expect(blackboxApi.updateAcceptanceTrack(batch.batch_id, "foundation", request)).resolves.toBe(batch);
    expect(requestJsonMock).toHaveBeenCalledWith(`/api/acceptance-batches/${batch.batch_id}/tracks/foundation`, {
      method: "PUT",
      body: JSON.stringify(request),
    });
  });
});
