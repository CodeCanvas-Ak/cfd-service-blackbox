import { afterEach, describe, expect, it, vi } from "vitest";
import { getCheckDetail, getQuickTestRun, getQuickTestStatus, getStatusOverview, startQuickTest } from "./api";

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

  it("accepts the registered AI service connectivity check key", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validDetail(),
        key: "ai-service-connectivity",
        name: "AI 服务连通性",
        state: "UNKNOWN",
      }),
    } as Response);

    await getCheckDetail("ai-service-connectivity");

    expect(fetchMock).toHaveBeenCalledWith(
      "/api/v1/checks/ai-service-connectivity",
      expect.objectContaining({ method: "GET", credentials: "omit" }),
    );
  });

  it("rejects malformed history day counts", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validOverview(),
        history_days: [{
          date: "2026-09-07",
          state: "HEALTHY",
          total_runs: -1,
          healthy_runs: 0,
          attention_runs: 0,
          checking_runs: 0,
          unknown_runs: 0,
        }],
      }),
    } as Response);

    await expect(getStatusOverview()).rejects.toThrow("状态接口返回格式无效");
  });

  it("accepts SSO authentication entries in hourly history runs", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validOverview(),
        history_runs: [{
          started_at_utc: "2026-09-07T01:00:00Z",
          ended_at_utc: "2026-09-07T01:01:00Z",
          state: "HEALTHY",
          checks: [{ key: "sso-authentication", name: "SSO 登录认证", state: "HEALTHY" }],
        }],
      }),
    } as Response);

    await expect(getStatusOverview()).resolves.toMatchObject({
      history_runs: [{ checks: [{ key: "sso-authentication" }] }],
    });
  });

  it("accepts a batch-level warning alongside public check results", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validOverview(),
        history_runs: [{
          started_at_utc: "2026-09-07T01:00:00Z",
          ended_at_utc: "2026-09-07T01:01:00Z",
          state: "ATTENTION",
          checks: [
            { key: "service-entry", name: "服务入口", state: "HEALTHY" },
            { key: "batch-result", name: "本次运行结果", state: "ATTENTION" },
          ],
        }],
      }),
    } as Response);

    await expect(getStatusOverview()).resolves.toMatchObject({
      history_runs: [{ checks: [expect.anything(), { key: "batch-result" }] }],
    });
  });

  it("accepts only the eight fixed AI model states in current and historical results", async () => {
    const models = [
      { key: "gpt-5.6-sol", name: "GPT-5.6 Sol", state: "HEALTHY" },
      { key: "gpt-5.6-terra", name: "GPT-5.6 Terra", state: "HEALTHY" },
      { key: "gpt-5.6-luna", name: "GPT-5.6 Luna", state: "HEALTHY" },
      { key: "gpt-6-astra", name: "GPT-6 Astra", state: "ATTENTION" },
      { key: "gpt-6-sol", name: "GPT-6 Sol", state: "HEALTHY" },
      { key: "gpt-6-luna", name: "GPT-6 Luna", state: "HEALTHY" },
      { key: "gpt-6.1-sol", name: "GPT-6.1 Sol", state: "HEALTHY" },
      { key: "deepseek-chat", name: "DeepSeek V4.1 Flash", state: "HEALTHY" },
    ];
    const payload = {
      ...validOverview(),
      checks: [{
        key: "ai-service-connectivity", name: "AI 服务连通性", state: "ATTENTION",
        checked_at_utc: "2026-09-07T01:01:00Z", duration_ms: null,
        reason: "需关注", recent_states: ["ATTENTION"], models,
      }],
      history_runs: [{
        started_at_utc: "2026-09-07T01:00:00Z", ended_at_utc: "2026-09-07T01:01:00Z",
        state: "ATTENTION", checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "ATTENTION", models }],
      }],
    };
    vi.spyOn(globalThis, "fetch").mockResolvedValue({ ok: true, json: async () => payload } as Response);
    await expect(getStatusOverview()).resolves.toMatchObject({ checks: [{ models }], history_runs: [{ checks: [{ models }] }] });

    vi.mocked(globalThis.fetch).mockResolvedValueOnce({
      ok: true,
      json: async () => ({ ...payload, checks: [{ ...payload.checks[0], models: [...models.slice(0, 4), { key: "custom-provider", name: "Secret", state: "HEALTHY" }] }] }),
    } as Response);
    await expect(getStatusOverview()).rejects.toThrow("状态接口返回格式无效");
  });

  it.each([
    "Pass",
    "Fail",
    "Not configured",
    "Re-authentication required",
    "Not authorized",
    "Deferred by design",
  ])("accepts the fixed authenticated browser result %s", async (result) => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validOverview(),
        authenticated_browser: { ...validAuthenticatedBrowser(), result },
      }),
    } as Response);

    await expect(getStatusOverview()).resolves.toMatchObject({ authenticated_browser: { result } });
  });

  it("rejects an authenticated browser projection with unexpected fields", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({
        ...validOverview(),
        authenticated_browser: { ...validAuthenticatedBrowser(), token: "must-not-be-projected" },
      }),
    } as Response);

    await expect(getStatusOverview()).rejects.toThrow("认证监测状态返回格式无效");
  });

  it.each([
    [{ observed_at_utc: "2026-10-08T06:00:00Z", state: "HEALTHY" }, true],
    [{ observed_at_utc: "not-a-time", state: "HEALTHY" }, false],
    [{ observed_at_utc: "2026-10-08T06:00:00Z", state: ["HEALTHY"] }, false],
    [{ observed_at_utc: "2026-10-08T06:00:00Z", state: "HEALTHY", token: "not-allowed" }, false],
  ])("validates the independent redacted session verification %#", async (verification, valid) => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({ ...validOverview(), authenticated_browser: { ...validAuthenticatedBrowser(), session_verification: verification } }),
    } as Response);

    if (valid) {
      await expect(getStatusOverview()).resolves.toMatchObject({ authenticated_browser: { session_verification: verification } });
    } else {
      await expect(getStatusOverview()).rejects.toThrow("认证监测状态返回格式无效");
    }
  });

  it("accepts a missing authenticated browser snapshot as an explicit null", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      json: async () => ({ ...validOverview(), authenticated_browser: null }),
    } as Response);

    await expect(getStatusOverview()).resolves.toMatchObject({ authenticated_browser: null });
  });
});

describe("quick-test API client", () => {
  it("preserves the server cooldown details for a rate-limited start", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: false,
      status: 429,
      json: async () => ({ code: "QUICK_TEST_COOLDOWN", message: "请稍后再试。", retry_after_seconds: 37 }),
    } as Response);

    await expect(startQuickTest()).rejects.toMatchObject({
      status: 429,
      code: "QUICK_TEST_COOLDOWN",
      retryAfterSeconds: 37,
      message: "请稍后再试。",
    });
  });

  it("rejects malformed status and run payloads instead of exposing partial data", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue({ ok: true, status: 200, json: async () => ({ available: true }) } as Response);
    await expect(getQuickTestStatus()).rejects.toThrow("一键测试状态不完整");

    vi.restoreAllMocks();
    vi.spyOn(globalThis, "fetch").mockResolvedValue({ ok: true, status: 200, json: async () => ({ run: { state: "RUNNING" } }) } as Response);
    await expect(startQuickTest()).rejects.toThrow("一键测试摘要不完整");
  });

  it("fails closed on an invalid run id before issuing a request", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    await expect(getQuickTestRun("../secret")).rejects.toThrow("无效的一键测试 run_id");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("encodes a validated run id and parses the run summary", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch").mockResolvedValue({
      ok: true,
      status: 200,
      json: async () => ({ run_id: "run-2026.09:1", state: "PASSED" }),
    } as Response);

    await expect(getQuickTestRun("run-2026.09:1")).resolves.toMatchObject({ run_id: "run-2026.09:1", state: "PASSED" });
    expect(fetchMock).toHaveBeenCalledWith("/api/runs/run-2026.09%3A1", expect.objectContaining({ credentials: "same-origin" }));
  });
});

function validOverview() {
  return {
    state: "UNKNOWN", headline: "状态未知", summary: "暂无", source_available: false,
    generated_at_utc: "2026-09-07T00:00:00Z", source_data_at_utc: null, valid_until_utc: null,
    last_complete_check_at_utc: null, covered_checks: 0, total_checks: 8,
    recent_passed_rounds: 0, recent_round_count: 0, environment_ready: false,
    evidence_healthy: false, recent_rounds: [], checks: [],
    authenticated_browser: validAuthenticatedBrowser(),
  };
}

function validAuthenticatedBrowser() {
  return {
    result: "Not configured", observed_at_utc: null, target_accessed: false,
    profile_configured: false, session_state: "NOT_CHECKED",
    surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false },
    identity: { authenticated: false, account_present: false, device_present: false },
    ai: {
      request_sent: false, sse_started: false, terminal_received: false,
      tool_call_detected: false, provider_or_key_input_required: false,
      conversation_restored: false,
    },
    failure_stage: null, summary: "认证浏览器 Profile 或监测门禁尚未配置。",
  };
}

function validDetail() {
  return {
    ...validOverview(), key: "service-entry", name: "服务入口", checked_at_utc: null,
    duration_ms: null, reason: "暂无", recent_states: [], steps: [],
  };
}
