import { describe, expect, it } from "vitest";
import type { AuthenticatedBrowserResult, AuthenticatedBrowserStatus as StatusValue } from "../api";
import { authenticationSummary, loginPresentation, loginState } from "./AuthenticatedBrowserStatus";

const BASE_STATUS: StatusValue = {
  result: "Not configured",
  observed_at_utc: null,
  target_accessed: false,
  profile_configured: false,
  session_state: "NOT_CHECKED",
  surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false },
  identity: { authenticated: false, account_present: false, device_present: false },
  ai: {
    request_sent: false,
    sse_started: false,
    terminal_received: false,
    tool_call_detected: false,
    provider_or_key_input_required: false,
    conversation_restored: false,
  },
  failure_stage: null,
  summary: "认证浏览器 Profile 或监测门禁尚未配置。",
};

describe("authentication presentation", () => {
  it("keeps every public result distinct", () => {
    const cases: [AuthenticatedBrowserResult, string][] = [
      ["Pass", "登录认证正常"],
      ["Fail", "登录认证失败"],
      ["Not configured", "未配置"],
      ["Re-authentication required", "需要重新认证"],
      ["Not authorized", "未授权"],
      ["Deferred by design", "按设计暂缓"],
    ];

    for (const [result, label] of cases) {
      const status = result === "Pass"
        ? { ...BASE_STATUS, result, session_state: "AUTHENTICATED" as const, identity: { authenticated: true, account_present: true, device_present: true } }
        : { ...BASE_STATUS, result };
      expect(loginPresentation(status).label).toBe(label);
    }
  });

  it("summarizes a healthy login without leaking later browser-check details", () => {
    const status: StatusValue = {
      ...BASE_STATUS,
      result: "Pass",
      observed_at_utc: "2026-09-07T01:59:00Z",
      target_accessed: true,
      profile_configured: true,
      session_state: "AUTHENTICATED",
      surface: { unauthenticated_gate_checked: true, unauthenticated_gate_passed: true, authenticated_floating_checked: true, authenticated_floating_visible: true },
      identity: { authenticated: true, account_present: true, device_present: true },
      ai: {
        request_sent: true,
        sse_started: true,
        terminal_received: true,
        tool_call_detected: false,
        provider_or_key_input_required: false,
        conversation_restored: true,
      },
      summary: "认证 Session 与固定文字 AI 流程满足脱敏监测合同。",
    };

    expect(loginState(status)).toBe("HEALTHY");
    expect(authenticationSummary(status)).toBe("登录认证已完成。");
  });

  it("keeps login healthy when only a later browser check failed", () => {
    const status: StatusValue = {
      ...BASE_STATUS,
      result: "Fail",
      session_state: "AUTHENTICATED",
      identity: { authenticated: true, account_present: true, device_present: true },
      failure_stage: "固定文字 AI",
    };

    expect(loginState(status)).toBe("HEALTHY");
    expect(authenticationSummary(status)).toBe("登录认证已完成。");
  });

  it("distinguishes stale monitor evidence from a real reauthentication failure", () => {
    const status: StatusValue = {
      ...BASE_STATUS,
      result: "Re-authentication required",
      session_state: "REAUTHENTICATION_REQUIRED",
      failure_stage: "认证监测证据",
      summary: "认证监测摘要已过期；需要重新验证当前 Session。",
    };

    expect(loginPresentation(status).label).toBe("状态未知");
    expect(loginState(status)).toBe("UNKNOWN");
    expect(authenticationSummary(status)).toBe("认证摘要已过期，请重新验证当前 Session。");
  });

  it.each([
    ["HEALTHY", "登录认证正常", "登录认证已完成。"],
    ["ATTENTION", "需要重新认证", "需要重新认证。"],
    ["UNKNOWN", "状态未知", "尚未获得可确认的 SSO 登录认证结果。"],
  ] as const)("uses the independently verified session result %s instead of an expired full monitor", (state, label, summary) => {
    const status: StatusValue = {
      ...BASE_STATUS,
      result: "Re-authentication required",
      session_state: "REAUTHENTICATION_REQUIRED",
      failure_stage: "认证监测证据",
      session_verification: { observed_at_utc: "2026-10-08T06:00:00Z", state },
    };

    expect(loginPresentation(status).label).toBe(label);
    expect(loginState(status)).toBe(state);
    expect(authenticationSummary(status)).toBe(summary);
    expect(status.ai.request_sent).toBe(false);
  });
});
