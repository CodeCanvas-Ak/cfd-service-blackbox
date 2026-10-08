import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AuthMonitorStatus } from "../../api/types";
import { AuthenticatedMonitorStatus } from "./AuthenticatedMonitorStatus";

const base: AuthMonitorStatus = {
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

const props = (status: AuthMonitorStatus = base) => ({ status, loading: false, error: null, onRetry: vi.fn() });

describe("AuthenticatedMonitorStatus", () => {
  afterEach(() => cleanup());
  it("shows not configured gate without any input controls", () => {
    render(<AuthenticatedMonitorStatus {...props()} />);
    expect(screen.getByText("未配置")).toBeInTheDocument();
    expect(screen.getByRole("article", { name: "浏览器认证轨道" }).querySelector("details")).not.toHaveAttribute("open");
    expect(screen.getByText("查看认证检查详情")).toBeInTheDocument();
    expect(screen.getByText("Profile 已配置").nextElementSibling).toHaveTextContent("否");
    expect(screen.getByText("无需用户输入 Provider / Model / API key")).toHaveTextContent("未检查");
    expect(screen.getByText("未登录门禁")).toHaveTextContent("未检查");
    expect(screen.getByText(/CFD_MONITOR_PROFILE_DIR/)).toBeInTheDocument();
    expect(screen.getByText(/默认只展示最近一次/)).toBeInTheDocument();
    expect(screen.queryAllByRole("textbox")).toHaveLength(0);
    expect(screen.queryByText(/sk-[A-Za-z0-9]/)).not.toBeInTheDocument();
  });

  it("renders re-authentication and AI failure details", () => {
    render(<AuthenticatedMonitorStatus {...props({ ...base, result: "Re-authentication required", session_state: "REAUTHENTICATION_REQUIRED", profile_configured: true, surface: { ...base.surface, unauthenticated_gate_checked: true, unauthenticated_gate_passed: true }, ai: { ...base.ai, request_sent: true, sse_started: true, terminal_received: false }, failure_stage: "session", redacted_summary: "Session 已失效。" })} />);
    expect(screen.getAllByText("需要重新认证").length).toBeGreaterThan(0);
    expect(screen.getByText("Session 已失效。")).toBeInTheDocument();
    expect(screen.getByText("失败阶段：session")).toBeInTheDocument();
    expect(screen.getByText("已收到正常终态")).toHaveTextContent("否");
    expect(screen.getByText(/原测试 Profile 中重新登录/)).toBeInTheDocument();
    expect(screen.getByText("未登录门禁")).toHaveTextContent("通过");
  });

  it("renders a passing fixed-text flow and recovery booleans", () => {
    render(<AuthenticatedMonitorStatus {...props({ ...base, result: "Pass", profile_configured: true, session_state: "AUTHENTICATED", surface: { ...base.surface, authenticated_floating_checked: true, authenticated_floating_visible: true }, identity: { authenticated: true, account_present: true, device_present: true }, ai: { request_sent: true, sse_started: true, terminal_received: true, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: true }, redacted_summary: "固定文字 AI 流程完成。" })} />);
    expect(screen.getAllByText("通过").length).toBeGreaterThan(0);
    expect(screen.getByText("固定文字 AI 流程完成。")).toBeInTheDocument();
    expect(screen.getByText("会话已恢复")).toHaveTextContent("是");
    expect(screen.getByText("无需用户输入 Provider / Model / API key")).toHaveTextContent("是");
    expect(screen.getByText("未检测到工具调用")).toHaveTextContent("是");
    expect(screen.getByText(/仅显示脱敏状态/)).toBeInTheDocument();
    expect(screen.getByText("认证后 Floating 主界面")).toHaveTextContent("是");
  });

  it.each([
    ["Fail", "失败"],
    ["Not authorized", "未授权"],
    ["Deferred by design", "按设计延期"],
  ] as const)("renders the supported %s result", (result, label) => {
    render(<AuthenticatedMonitorStatus {...props({ ...base, result, redacted_summary: `${label}摘要。` })} />);
    expect(screen.getAllByText(label).length).toBeGreaterThan(0);
    expect(screen.getByText("下一步")).toBeInTheDocument();
  });

  it("keeps the previous snapshot visible while a refresh fails", () => {
    render(<AuthenticatedMonitorStatus {...props({ ...base, result: "Pass" })} error={new Error("offline")} />);
    expect(screen.getByText(/认证摘要刷新失败/)).toBeInTheDocument();
    expect(screen.getByText("上次记录：通过")).toBeInTheDocument();
    expect(screen.getByText("上一次认证监测")).toBeInTheDocument();
    expect(screen.getByText(/不代表当前 Session 状态/)).toBeInTheDocument();
  });
});
