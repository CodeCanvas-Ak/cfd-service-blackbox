import { beforeEach, describe, expect, it, vi } from "vitest";
import { historyFixture, runFixture } from "../test/fixtures";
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
    });
  });

  it("normalizes legacy array responses to an empty warning list", async () => {
    requestJsonMock.mockResolvedValueOnce(historyFixture.runs);
    await expect(blackboxApi.getRuns()).resolves.toEqual({ runs: historyFixture.runs, warnings: [] });
  });

  it("defaults missing runs and warnings fields without inventing a result", async () => {
    requestJsonMock.mockResolvedValueOnce({});
    await expect(blackboxApi.getRuns()).resolves.toEqual({ runs: [], warnings: [] });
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
