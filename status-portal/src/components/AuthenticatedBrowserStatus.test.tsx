import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { AuthenticatedBrowserResult, AuthenticatedBrowserStatus as StatusValue } from "../api";
import { AuthenticatedBrowserStatus } from "./AuthenticatedBrowserStatus";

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

afterEach(cleanup);

describe("AuthenticatedBrowserStatus", () => {
  it.each<[AuthenticatedBrowserResult, string]>([
    ["Pass", "登录认证正常"],
    ["Fail", "登录认证失败"],
    ["Not configured", "未配置"],
    ["Re-authentication required", "需要重新认证"],
    ["Not authorized", "未授权"],
    ["Deferred by design", "按设计暂缓"],
  ])("keeps %s distinct as %s", (result, label) => {
    const status = result === "Pass"
      ? { ...BASE_STATUS, result, session_state: "AUTHENTICATED" as const, identity: { authenticated: true, account_present: true, device_present: true } }
      : { ...BASE_STATUS, result };
    render(<AuthenticatedBrowserStatus status={status} stale={false} />);

    expect(screen.getByText(label)).toBeInTheDocument();
  });

  it("shows only the login authentication result in the summary", () => {
    render(<AuthenticatedBrowserStatus status={{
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
    }} stale={false} />);

    expect(screen.getByText("登录认证正常")).toBeInTheDocument();
    expect(screen.getByText("SSO 登录认证")).toBeInTheDocument();
    expect(screen.getByText("登录认证已完成。")).toBeInTheDocument();
    expect(screen.queryByText("SSO 登录身份已确认，固定文字 AI 会话探测通过。")).not.toBeInTheDocument();
    expect(screen.queryByText(/固定文字 AI 流程/)).not.toBeInTheDocument();
    expect(screen.queryByText("Provider / Model / API key 输入")).not.toBeInTheDocument();
  });

  it("explains when login is healthy but a later browser check needs attention", () => {
    render(<AuthenticatedBrowserStatus status={{
      ...BASE_STATUS,
      result: "Fail",
      session_state: "AUTHENTICATED",
      identity: { authenticated: true, account_present: true, device_present: true },
      failure_stage: "固定文字 AI",
    }} stale={false} />);

    expect(screen.getByText("登录认证正常")).toBeInTheDocument();
    expect(screen.getByText("登录认证已完成。")).toBeInTheDocument();
    expect(screen.queryByText("SSO 登录身份已确认；固定文字 AI 会话探测需关注。")).not.toBeInTheDocument();
  });

  it("shows an unknown result when authentication is not configured", () => {
    render(<AuthenticatedBrowserStatus status={BASE_STATUS} stale={false} />);
    expect(screen.getByText("未配置")).toBeInTheDocument();
    expect(screen.getByText("SSO 登录认证")).toBeInTheDocument();
  });

  it("marks a retained snapshot as unknown after refresh failure", () => {
    render(<AuthenticatedBrowserStatus status={{ ...BASE_STATUS, result: "Pass" }} stale />);

    expect(screen.getByText("状态未知")).toBeInTheDocument();
  });

  it("fails closed when the public projection is absent", () => {
    render(<AuthenticatedBrowserStatus status={null} stale={false} />);

    expect(screen.getByText("未检查")).toBeInTheDocument();
    expect(screen.getByText("SSO 登录认证")).toBeInTheDocument();
  });
});
