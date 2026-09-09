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
      contract_id: "revit-executor-formal-2.0.6", legacy: false, read_only: false,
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
      contract_id: "revit-executor-formal-2.0.6",
      legacy: false,
      read_only: false,
      schedule_id: "automated-suite-v1",
      plan_id: "automated-suite.v1",
      scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      scenario_id: "service.blackbox.acceptance-suite.v2",
      allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      enabled: true,
      state: "READY",
      cadence: "HOURLY_WEEKDAYS",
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
      cadence: "HOURLY_WEEKDAYS",
      time_local: "10:30",
      authorization: {
        authorization_reference: "secret-ticket",
        authorized_from_utc: "2026-09-02T01:00:00Z",
        authorized_until_utc: "2026-09-09T01:00:00Z",
      },
    })).resolves.toBe(updated);
    expect(requestJsonMock).toHaveBeenCalledWith("/api/schedules/automated-suite-v1", {
      method: "PUT",
      body: JSON.stringify({
        enabled: true,
        cadence: "HOURLY_WEEKDAYS",
        time_local: "10:30",
        authorization: {
          authorization_reference: "secret-ticket",
          authorized_from_utc: "2026-09-02T01:00:00Z",
          authorized_until_utc: "2026-09-09T01:00:00Z",
        },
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
      contract_id: "revit-executor-formal-2.0.6", legacy: false, read_only: false,
      schedule_id: "automated-suite-v1", plan_id: "automated-suite.v1",
      scenario_ids: ["service.blackbox.acceptance-suite.v2"], allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      enabled: true, state: "READY", cadence: "DAILY", timezone: "Asia/Shanghai", time_local: "10:00",
      window_start_local: "09:00", window_end_local: "18:00", weekdays: [1, 2, 3, 4, 5, 6, 7],
      retry_count: 0, stop_on_non_passed: true, authorization_configured: true,
      authorization_reference: "must-not-be-published",
    }] });
    await expect(blackboxApi.getSchedules()).rejects.toThrow("服务返回的定时计划列表不完整。");
  });

  it("revokes authorization, resumes, and reads validated occurrences", async () => {
    const schedule = {
      contract_id: "revit-executor-formal-2.0.6", legacy: false, read_only: false,
      schedule_id: "automated-suite-v1", plan_id: "automated-suite.v1",
      scenario_ids: ["service.blackbox.acceptance-suite.v2"], allowed_scenario_ids: ["service.blackbox.acceptance-suite.v2"],
      enabled: false, state: "DISABLED", cadence: "DAILY", timezone: "Asia/Shanghai", time_local: "10:00",
      window_start_local: "09:00", window_end_local: "18:00", weekdays: [1, 2, 3, 4, 5, 6, 7],
      retry_count: 0, stop_on_non_passed: true, authorization_configured: false,
    };
    requestJsonMock.mockResolvedValueOnce({ schedule });
    await expect(blackboxApi.revokeScheduleAuthorization("automated-suite-v1")).resolves.toBe(schedule);
    expect(requestJsonMock).toHaveBeenLastCalledWith("/api/schedules/automated-suite-v1/authorization", { method: "DELETE" });

    requestJsonMock.mockResolvedValueOnce({ schedule });
    await expect(blackboxApi.resumeSchedule("automated-suite-v1")).resolves.toBe(schedule);
    expect(requestJsonMock).toHaveBeenLastCalledWith("/api/schedules/automated-suite-v1/resume", { method: "POST" });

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

describe("blackboxApi acceptance batches", () => {
  beforeEach(() => requestJsonMock.mockReset());

  const commonManualStatuses = ["PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "NOT_AUTHORIZED", "DEFERRED_BY_DESIGN"];

  const batch = {
    batch_id: "ab_0123456789abcdef0123456789abcdef",
    schema_version: 2,
    contract_id: "revit-executor-formal-2.0.6",
    legacy: false,
    read_only: false,
    has_exceptions: false,
    label: "Executor 2.0.6 验收",
    device_alias: "device-01",
    test_model_alias: "model-copy-01",
    authorization_reference_fingerprint: "0123456789abcdef",
    authorized_from_utc: "2026-08-26T00:00:00Z",
    authorized_until_utc: "2026-08-27T00:00:00Z",
    created_at_utc: "2026-08-26T00:00:00Z",
    updated_at_utc: "2026-08-26T00:00:00Z",
    status: "INCOMPLETE",
    tracks: [
      { track_id: "foundation", title: "Foundation", description: "固定入口", requirement_ids: ["P0-01"], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.foundation.v3", status: "NOT_LINKED" },
      { track_id: "release", title: "发布契约", description: "固定产物", requirement_ids: ["P0-06"], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.release-contract.v1", status: "NOT_LINKED" },
      { track_id: "executor", title: "Executor", description: "在线状态", requirement_ids: ["P0-10"], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.executor-readonly.v3", status: "NOT_LINKED" },
      { track_id: "command", title: "Command", description: "固定只读命令", requirement_ids: ["P0-12"], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.command-readonly.v3", status: "NOT_LINKED" },
      { track_id: "sse", title: "SSE", description: "安全负例", requirement_ids: ["P0-14"], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.sse-negative.v2", status: "NOT_LINKED" },
      ...["release_deployment", "clean_install_enrollment", "legacy_bootstrap", "proxy_bypass_restore", "update_e2e", "command_safety_failure", "command_oracle", "websocket_recovery", "exit_restart", "ai_session", "p0_p1_closure"].map((track_id) => ({
        track_id,
        title: track_id,
        description: "人工轨道",
        requirement_ids: [],
        allowed_statuses: [
          ...commonManualStatuses,
          ...(track_id === "legacy_bootstrap" ? ["NOT_APPLICABLE"] : []),
          ...(track_id === "update_e2e" ? ["RISK_ACCEPTED"] : []),
        ],
        kind: "MANUAL",
        status: "NOT_REVIEWED",
      })),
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

  it("rejects a manual current status that is outside the server-declared scope", async () => {
    const malformed = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "command_oracle"
        ? { ...track, status: "RISK_ACCEPTED" }
        : track),
    };
    requestJsonMock.mockResolvedValueOnce({ batches: [malformed] });

    await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");
  });

  it("rejects unknown automated terminal statuses from the server", async () => {
    const malformed = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "foundation"
        ? { ...track, status: "READY_FOR_OWNER_REVIEW" }
        : track),
    };
    requestJsonMock.mockResolvedValueOnce({ batches: [malformed] });

    await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");
  });

  it("strictly validates the AI session summary and keeps it scoped to ai_session", async () => {
    const summary = {
      http_status: 200,
      content_type: "text/event-stream",
      text_event_count: 9,
      first_business_event_ms: 9_900,
      terminal_event: "done",
      terminal_event_ms: 18_000,
      tool_event_count: 0,
      retry_event_count: 0,
      conversation_persisted: true,
      provider_or_key_input_not_required: true,
    };
    const withSummary = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "ai_session"
        ? { ...track, status: "PASSED", ai_session_summary: summary }
        : track),
    };
    requestJsonMock.mockResolvedValueOnce({ batches: [withSummary] });
    await expect(blackboxApi.getAcceptanceBatches()).resolves.toEqual({ batches: [withSummary] });

    const historical = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "ai_session"
        ? { ...track, status: "PASSED", ai_session_summary: { ...summary, provider_or_key_input_not_required: null } }
        : track),
    };
    requestJsonMock.mockResolvedValueOnce({ batches: [historical] });
    await expect(blackboxApi.getAcceptanceBatches()).resolves.toEqual({ batches: [historical] });

    for (const malformedSummary of [
      { ...summary, text_event_count: -1 },
      { ...summary, terminal_event: "closed" },
      { ...summary, conversation_persisted: "yes" },
      { ...summary, first_business_event_ms: 30_001 },
      { ...summary, retry_event_count: 1 },
      { ...summary, provider_or_key_input_not_required: false },
    ]) {
      requestJsonMock.mockResolvedValueOnce({
        batches: [{
          ...batch,
          tracks: batch.tracks.map((track) => track.track_id === "ai_session"
            ? { ...track, status: "PASSED", ai_session_summary: malformedSummary }
            : track),
        }],
      });
      await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");
    }

    requestJsonMock.mockResolvedValueOnce({
      batches: [{
        ...batch,
        tracks: batch.tracks.map((track) => track.track_id === "command_oracle"
          ? { ...track, ai_session_summary: summary }
          : track),
      }],
    });
    await expect(blackboxApi.getAcceptanceBatches()).rejects.toThrow("服务返回的验收批次列表不完整。");
  });

  it("validates redacted orchestration and skill package summaries in their automated tracks", async () => {
    const orchestrationSummary = {
      http_status: 200,
      content_type: "text/event-stream",
      event_order: ["tool_call", "command_result", "tool_call", "command_result", "assistant", "done"],
      tool_event_count: 2,
      command_result_count: 2,
      retry_event_count: 0,
      first_business_event_ms: 120,
      terminal_event: "done",
      terminal_event_ms: 1_200,
      conversation_persisted: true,
      command_id_fingerprints: ["fp-a", "fp-b"],
    };
    const skillPackageSummary = {
      http_status: 200,
      content_type: "application/zip",
      response_bytes: 12_345,
      file_name: "revit-command-skill.zip",
      is_zip: true,
      size_verified: true,
      hash_verified: null,
    };
    const withTracks = {
      ...batch,
      tracks: [
        ...batch.tracks,
        { track_id: "ai_command_orchestration", title: "AI", description: "编排", requirement_ids: [], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.ai-command-orchestration.v1", status: "PASSED", ai_command_orchestration_summary: orchestrationSummary },
        { track_id: "skill_package", title: "Skill", description: "下载", requirement_ids: [], allowed_statuses: [], kind: "AUTOMATED", scenario_id: "service.blackbox.revit-command-skill-package.v1", status: "PASSED", skill_package_summary: skillPackageSummary },
      ],
    };
    requestJsonMock.mockResolvedValueOnce({ batches: [withTracks] });
    await expect(blackboxApi.getAcceptanceBatches()).resolves.toEqual({ batches: [withTracks] });

    requestJsonMock.mockResolvedValueOnce({ batches: [{ ...withTracks, tracks: withTracks.tracks.map((track) => track.track_id === "skill_package" ? { ...track, skill_package_summary: { ...skillPackageSummary, response_bytes: -1 } } : track) }] });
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
