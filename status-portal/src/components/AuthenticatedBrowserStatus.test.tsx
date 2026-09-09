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
    ["Pass", "通过"],
    ["Fail", "失败"],
    ["Not configured", "未配置"],
    ["Re-authentication required", "需要重新认证"],
    ["Not authorized", "未授权"],
    ["Deferred by design", "按设计暂缓"],
  ])("keeps %s distinct as %s", (result, label) => {
    render(<AuthenticatedBrowserStatus status={{ ...BASE_STATUS, result }} stale={false} />);

    expect(screen.getByText(label)).toBeInTheDocument();
  });

  it("shows only redacted identity and fixed-text AI evidence", () => {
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
    }} stale={false} />);

    expect(screen.getByRole("heading", { name: "/api/me 脱敏判断" })).toBeInTheDocument();
    expect(screen.getByText("已认证", { selector: "dt" }).nextElementSibling).toHaveTextContent("是");
    expect(screen.getByText("Provider / Model / API key 输入").nextElementSibling).toHaveTextContent("无需输入");
    expect(screen.getByText("工具调用").nextElementSibling).toHaveTextContent("未检测到");
    expect(screen.getByText("未登录门禁").nextElementSibling).toHaveTextContent("通过");
    expect(screen.getByText("认证后 Floating 主界面").nextElementSibling).toHaveTextContent("是");
    expect(screen.getByText(/认证浏览器轨道独立展示，不计入七项固定检查总状态/)).toBeInTheDocument();
    expect(screen.queryAllByRole("textbox")).toHaveLength(0);
    expect(document.body).not.toHaveTextContent(/Cookie=|Bearer |sk-[A-Za-z0-9]/);
  });

  it("keeps detailed prerequisite evidence collapsed until requested", () => {
    render(<AuthenticatedBrowserStatus status={{ ...BASE_STATUS, result: "Pass" }} stale={false} />);

    const details = screen.getByText("查看 SSO 与固定文字 AI 详情").closest("details");
    expect(details).toBeInTheDocument();
    expect(details).not.toHaveAttribute("open");
    screen.getByText("查看 SSO 与固定文字 AI 详情").click();
    expect(details).toHaveAttribute("open");
  });

  it("does not present unchecked false values as verified negative evidence", () => {
    render(<AuthenticatedBrowserStatus status={BASE_STATUS} stale={false} />);

    expect(screen.getByText("已认证", { selector: "dt" }).nextElementSibling).toHaveTextContent("未检查");
    expect(screen.getByText("工具调用").nextElementSibling).toHaveTextContent("未检查");
    expect(screen.getByText("Provider / Model / API key 输入").nextElementSibling).toHaveTextContent("未检查");
    expect(screen.getByText("已收到正常终态").nextElementSibling).toHaveTextContent("未检查");
  });

  it("marks a retained snapshot as a previous record after refresh failure", () => {
    render(<AuthenticatedBrowserStatus status={{ ...BASE_STATUS, result: "Pass" }} stale />);

    expect(screen.getByText("上次记录：通过")).toBeInTheDocument();
  });

  it("fails closed when the public projection is absent", () => {
    render(<AuthenticatedBrowserStatus status={null} stale={false} />);

    expect(screen.getByText("状态未知")).toBeInTheDocument();
    expect(screen.getByText(/尚未获得可公开的认证监测脱敏摘要/)).toBeInTheDocument();
    expect(screen.getByText(/不计入七项固定检查总状态/)).toBeInTheDocument();
  });
});
