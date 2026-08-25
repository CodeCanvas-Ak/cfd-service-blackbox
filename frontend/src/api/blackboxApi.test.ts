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

  it("reads the server-owned schedule snapshot without adding editable fields", async () => {
    const payload = { schedules: [{ schedule_id: "weekday-foundation-v1", plan_id: "weekday.foundation.v1", enabled: false }] };
    requestJsonMock.mockResolvedValueOnce(payload);

    await expect(blackboxApi.getSchedules()).resolves.toBe(payload);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules");
  });
});
