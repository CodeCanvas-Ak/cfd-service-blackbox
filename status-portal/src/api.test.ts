import { afterEach, describe, expect, it, vi } from "vitest";
import { getCheckDetail, getStatusOverview } from "./api";

afterEach(() => vi.restoreAllMocks());

describe("public API client", () => {
  it("only reads the status overview without credentials", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => validOverview(),
    } as Response);

    await getStatusOverview();

    expect(fetchMock).toHaveBeenCalledWith(
      "/api/v1/status-overview",
      expect.objectContaining({ method: "GET", credentials: "omit" }),
    );
  });

  it("rejects a truncated overview instead of returning an unsafe object", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({ ok: true, json: async () => ({ state: "UNKNOWN" }) } as Response);

    await expect(getStatusOverview()).rejects.toThrow("状态接口返回格式无效");
  });

  it("rejects a detail response without steps", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({ key: "service-entry", state: "UNKNOWN" }),
    } as Response);

    await expect(getCheckDetail("service-entry")).rejects.toThrow("检查详情返回格式无效");
  });

  it("only accepts a fixed public check key", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => validDetail(),
    } as Response);

    await getCheckDetail("service-entry");

    expect(fetchMock).toHaveBeenCalledWith(
      "/api/v1/checks/service-entry",
      expect.objectContaining({ method: "GET", credentials: "omit" }),
    );
  });
});

function validOverview() {
  return {
    state: "UNKNOWN", headline: "状态未知", summary: "暂无", source_available: false,
    generated_at_utc: "2026-09-07T00:00:00Z", source_data_at_utc: null, valid_until_utc: null,
    last_complete_check_at_utc: null, covered_checks: 0, total_checks: 7,
    recent_passed_rounds: 0, recent_round_count: 0, environment_ready: false,
    evidence_healthy: false, recent_rounds: [], checks: [],
  };
}

function validDetail() {
  return {
    ...validOverview(), key: "service-entry", name: "服务入口", checked_at_utc: null,
    duration_ms: null, reason: "暂无", recent_states: [], steps: [],
  };
}
