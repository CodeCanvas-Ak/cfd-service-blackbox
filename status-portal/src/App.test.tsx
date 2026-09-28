import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CHECK_KEYS, type CheckDetail, type StatusOverview } from "./api";
import { App, canOpenLocalAiCredentials, isTerminalQuickTestState, waitForQuickTestTerminal } from "./App";

const historyDays = Array.from({ length: 14 }, (_, index) => ({
  date: `2026-09-${String(index + 1).padStart(2, "0")}`,
  state: index === 12 ? "ATTENTION" as const : "HEALTHY" as const,
  total_runs: 1,
  healthy_runs: index === 12 ? 0 : 1,
  attention_runs: index === 12 ? 1 : 0,
  checking_runs: 0,
  unknown_runs: 0,
}));

const overview: StatusOverview = {
  state: "HEALTHY",
  headline: "近期运行状态稳定",
  summary: "八项固定检查均已获得可信结果。",
  source_available: true,
  generated_at_utc: "2026-09-07T02:00:00Z",
  source_data_at_utc: "2026-09-07T01:58:00Z",
  valid_until_utc: "2026-09-07T03:30:00Z",
  last_complete_check_at_utc: "2026-09-07T01:58:00Z",
  covered_checks: 8,
  total_checks: 8,
  recent_passed_rounds: 4,
  recent_round_count: 5,
  environment_ready: true,
  evidence_healthy: true,
  recent_rounds: [
    {
      state: "HEALTHY",
      checked_at_utc: "2026-09-07T01:58:00Z",
      duration_ms: 12_400,
      covered_checks: 8,
      total_checks: 8,
    },
  ],
  authenticated_browser: {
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
    failure_stage: null,
    summary: "认证 Session 与固定文字 AI 流程满足脱敏监测合同。",
  },
  scheduled_plan: {
    state: "HEALTHY",
    checked_at_utc: "2026-09-07T01:58:00Z",
    evidence_verified: true,
    summary: "运行终态 PASSED，证据 VERIFIED。",
  },
  history_days: historyDays,
  checks: [
    {
      key: "service-entry",
      name: "服务入口",
      state: "HEALTHY",
      checked_at_utc: "2026-09-07T01:58:00Z",
      duration_ms: 320,
      reason: "入口响应符合固定检查要求。",
      source_kind: "SCHEDULED_BATCH",
      recent_states: ["HEALTHY", "HEALTHY"],
      history_days: historyDays,
    },
    {
      key: "ai-service-connectivity",
      name: "AI 服务连通性",
      state: "HEALTHY",
      checked_at_utc: "2026-09-07T01:58:00Z",
      duration_ms: 850,
      reason: "Responses 接口连通，模型路由返回可验证结果。",
      source_kind: "INDEPENDENT_CHECK",
      recent_states: ["HEALTHY", "HEALTHY"],
      history_days: historyDays,
    },
  ],
};

const detail: CheckDetail = {
  ...overview.checks[0],
  steps: [
    {
      name: "入口可访问",
      state: "HEALTHY",
      explanation: "最近一次检查获得了预期响应。",
      assertions: [
        { label: "HTTP 成功响应", state: "HEALTHY", explanation: "断言满足。" },
      ],
    },
  ],
};

describe("quick-test lifecycle", () => {
  it("only treats explicit backend terminal states as complete", () => {
    expect(isTerminalQuickTestState("RUNNING")).toBe(false);
    expect(isTerminalQuickTestState("PENDING")).toBe(false);
    expect(isTerminalQuickTestState("INCONCLUSIVE")).toBe(true);
    expect(isTerminalQuickTestState("FAILED")).toBe(true);
  });

  it("keeps polling beyond the previous three-minute cutoff", async () => {
    let readCount = 0;
    const result = await waitForQuickTestTerminal(
      { run_id: "run-1", state: "RUNNING" },
      async () => {
        readCount += 1;
        return { run_id: "run-1", state: readCount >= 181 ? "INCONCLUSIVE" : "RUNNING" };
      },
      async () => undefined,
    );

    expect(readCount).toBe(181);
    expect(result).toEqual({
      terminal: true,
      run: { run_id: "run-1", state: "INCONCLUSIVE" },
    });
  });
});

describe("local AI credential entry", () => {
  it("allows the credential window only for a local HTTP portal", () => {
    expect(canOpenLocalAiCredentials({ hostname: "127.0.0.1", protocol: "http:" })).toBe(true);
    expect(canOpenLocalAiCredentials({ hostname: "localhost", protocol: "http:" })).toBe(true);
    expect(canOpenLocalAiCredentials({ hostname: "portal.example", protocol: "http:" })).toBe(false);
    expect(canOpenLocalAiCredentials({ hostname: "127.0.0.1", protocol: "https:" })).toBe(false);
  });
});

const installUpdateDetail: CheckDetail = {
  key: "install-update",
  name: "安装与更新",
  state: "HEALTHY",
  checked_at_utc: "2026-09-07T01:58:00Z",
  duration_ms: 1_250,
  reason: "安装包和更新包检查正常。",
  recent_states: ["HEALTHY", "HEALTHY"],
  history_days: historyDays,
  steps: [
    {
      name: "兼容下载页面",
      state: "HEALTHY",
      explanation: "GET /downloads/revit-executor 返回 HTTP 200。",
      assertions: [
        { label: "Content-Type 断言", state: "HEALTHY", explanation: "响应头与方案登记值一致。" },
      ],
    },
  ],
};

function jsonResponse(value: unknown): Response {
  return { ok: true, status: 200, json: async () => value } as Response;
}

afterEach(() => {
  cleanup();
  window.location.hash = "";
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("status portal", () => {
  it("starts with metrics before the nine-result skeleton and no overview hero", () => {
    vi.spyOn(globalThis, "fetch").mockImplementation(() => new Promise<Response>(() => undefined));

    const { container } = render(<App />);

    expect(container.querySelector(".status-hero")).not.toBeInTheDocument();
    expect(container.querySelectorAll(".latest-check-list > li")).toHaveLength(9);
    const metrics = container.querySelector(".metrics-grid");
    const latest = container.querySelector(".latest-checks-section");
    expect(Boolean(metrics?.compareDocumentPosition(latest as Node) &&
      metrics.compareDocumentPosition(latest as Node) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true);
  });

  it("puts key metrics before eight directly accessible latest results and isolates AI connectivity", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);

    const latestHeading = await screen.findByRole("heading", { name: "八项基础检查结果" });
    expect(screen.queryByText("当前概览")).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "近期运行状态稳定" })).not.toBeInTheDocument();
    expect(screen.getByText("9 项 / 共 9 项", { selector: "strong" })).toBeInTheDocument();
    expect(screen.queryByText("8 项固定检查 + 1 项独立 SSO 登录认证")).not.toBeInTheDocument();
    const latestCompleteCard = screen.getByText("最近一次检查").closest("article");
    expect(within(latestCompleteCard as HTMLElement).getByText("2026/09/07 09:58:00", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getByText("结果：正常")).toBeInTheDocument();
    expect(screen.getByText("2 / 3", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getByText("正常结果 / 全部结果")).toBeInTheDocument();
    expect(screen.getByText("均就绪", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /运行一键测试|正在读取/ })).toBeInTheDocument();
    expect(screen.getAllByText("SSO 登录认证")).toHaveLength(2);
    expect(within(screen.getByRole("button", { name: "查看SSO 登录认证详情" })).getByText("正常")).toBeInTheDocument();
    expect(screen.queryByText("无需输入")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "查看服务入口详情" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "查看AI 服务连通性详情" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "查看技能包可用性详情" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "查看SSO 登录认证详情" })).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: /^查看.+详情$/ })).toHaveLength(8);
    expect(screen.queryByText("入口响应符合固定检查要求。")).not.toBeInTheDocument();
    expect(screen.queryByText("登录认证已完成。")).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "AI 服务连通性" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "查看详细" })).toHaveAttribute("href", "#ai-status");
    expect(screen.getByText("八项检查来自同一完整批次，时间统一更新。")).toBeInTheDocument();
    expect(screen.getByText("2026/09/07 09:58:00 · 本次定时批次")).toBeInTheDocument();
    const metricsHeading = screen.getByRole("heading", { name: "一眼判断运行情况" });
    expect(Boolean(metricsHeading.compareDocumentPosition(latestHeading) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true);
    expect(screen.queryByRole("link", { name: "进入验收中心" })).not.toBeInTheDocument();
    expect(screen.queryByText(/不代表完整业务验收或正式切流通过/)).not.toBeInTheDocument();
    expect(screen.queryByText(/内网只读页面/)).not.toBeInTheDocument();
    expect(document.body).not.toHaveTextContent("service-entry");
  });

  it("opens a read-only SSO login detail without exposing later AI checks", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);

    fireEvent.click(await screen.findByRole("button", { name: "查看SSO 登录认证详情" }));

    const dialog = screen.getByRole("dialog", { name: "SSO 登录认证" });
    expect(within(dialog).getByText("确认受保护入口可访问、登录身份有效，并验证固定文字 AI 会话链路。")).toBeInTheDocument();
    expect(within(dialog).getByText("登录认证正常")).toBeInTheDocument();
    expect(within(dialog).getByText("本次检查链路")).toBeInTheDocument();
    expect(within(dialog).getByText("认证环境已配置")).toBeInTheDocument();
    expect(within(dialog).getByText("受保护入口可访问")).toBeInTheDocument();
    expect(within(dialog).getByText("登录身份已认证")).toBeInTheDocument();
    expect(within(dialog).getByText("固定文字 AI 会话探测")).toBeInTheDocument();
    expect(dialog).not.toHaveTextContent("SSO 登录身份已确认，固定文字 AI 会话探测通过。");
    expect(dialog).not.toHaveTextContent("验收批次中本项检查已通过，且证据已验证。");
    expect(dialog).toHaveTextContent("固定文字 AI 会话链路");
    expect(dialog).not.toHaveTextContent(/Provider|API key/i);
    expect(within(dialog).queryByRole("button", { name: /执行|保存|编辑/ })).not.toBeInTheDocument();
  });

  it("renders AI connectivity on its standalone status page", async () => {
    window.location.hash = "#ai-status";
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);

    expect(await screen.findByRole("heading", { name: "最近 14 天 AI 服务状态" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "各个模型最近一次测试情况" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "八项基础检查结果" })).not.toBeInTheDocument();
    expect(screen.queryByText("这项检查只验证登记的 AI 服务是否能够返回可验证的文字结果，不代表其他 AI 功能或外部服务的整体可用性。")).not.toBeInTheDocument();
    const history = screen.getByRole("list", { name: "AI 服务连通性，最近 14 天" });
    expect(history.querySelectorAll(".history-bar-day")).toHaveLength(14);
    fireEvent.click(within(history).getByRole("button", { name: /9月13日/ }));
    expect(screen.getByRole("heading", { name: "AI 服务连通性检查结果" })).toBeInTheDocument();
  });

  it("opens the loopback credential page from an explicit click", async () => {
    window.location.hash = "#ai-status";
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));
    const focus = vi.fn();
    const open = vi.spyOn(window, "open").mockReturnValue({ focus } as unknown as Window);

    render(<App />);

    fireEvent.click(await screen.findByRole("button", { name: "配置 API Key" }));

    expect(open).toHaveBeenCalledWith(
      "http://127.0.0.1:43120/ai-credentials.html",
      "cfd-ai-credentials",
      expect.stringContaining("noopener"),
    );
    expect(open.mock.calls[0]?.[2]).toEqual(expect.stringContaining("noreferrer"));
    expect(focus).toHaveBeenCalledTimes(1);
  });

  it("shows each fixed AI model and its own timestamped history on the AI page", async () => {
    window.location.hash = "#ai-status";
    const models = [
      { key: "gpt-5.6-sol" as const, name: "GPT-5.6 Sol", state: "HEALTHY" as const },
      { key: "gpt-5.6-terra" as const, name: "GPT-5.6 Terra", state: "HEALTHY" as const },
      { key: "gpt-5.6-luna" as const, name: "GPT-5.6 Luna", state: "HEALTHY" as const },
      { key: "gpt-6-astra" as const, name: "GPT-6 Astra", state: "ATTENTION" as const },
      { key: "gpt-6-sol" as const, name: "GPT-6 Sol", state: "HEALTHY" as const },
      { key: "gpt-6-luna" as const, name: "GPT-6 Luna", state: "HEALTHY" as const },
      { key: "deepseek-chat" as const, name: "DeepSeek Chat", state: "HEALTHY" as const },
    ];
    const aiOverview: StatusOverview = {
      ...overview,
      checks: overview.checks.map((check) => check.key === "ai-service-connectivity"
        ? { ...check, state: "ATTENTION", models } : check),
      history_runs: [{
        started_at_utc: "2026-09-07T01:00:00Z", ended_at_utc: "2026-09-07T01:01:00Z",
        state: "ATTENTION",
        checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "ATTENTION", models }],
      }],
    };
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(aiOverview));
    render(<App />);

    expect(await screen.findByRole("heading", { name: "各个模型最近一次测试情况" })).toBeInTheDocument();
    for (const model of models) {
      const row = screen.getByRole("listitem", { name: model.name });
      expect(within(row).getByText(model.name)).toBeInTheDocument();
      expect(within(row).getByRole("list", { name: `${model.name}，最近 14 天` })).toBeInTheDocument();
    }
    const astra = screen.getByRole("listitem", { name: "GPT-6 Astra" });
    expect(within(astra).getByText("需关注")).toBeInTheDocument();
    const sol = screen.getByRole("listitem", { name: "GPT-5.6 Sol" });
    expect(within(sol).getByText("正常")).toBeInTheDocument();
    fireEvent.click(within(astra).getByRole("button", { name: /9月7日.*需关注/ }));
    const dialog = screen.getByRole("dialog", { name: /9月7日/ });
    expect(within(dialog).getByRole("heading", { name: "GPT-6 Astra检查结果" })).toBeInTheDocument();
    expect(within(dialog).getByText("1 次运行")).toBeInTheDocument();
  });

  it("shows each model's latest terminal result when the newest batch skipped AI", async () => {
    window.location.hash = "#ai-status";
    const unknownModels = [
      { key: "gpt-5.6-sol" as const, name: "GPT-5.6 Sol", state: "UNKNOWN" as const },
      { key: "gpt-5.6-terra" as const, name: "GPT-5.6 Terra", state: "UNKNOWN" as const },
      { key: "gpt-5.6-luna" as const, name: "GPT-5.6 Luna", state: "UNKNOWN" as const },
      { key: "gpt-6-astra" as const, name: "GPT-6 Astra", state: "UNKNOWN" as const },
      { key: "gpt-6-sol" as const, name: "GPT-6 Sol", state: "UNKNOWN" as const },
      { key: "gpt-6-luna" as const, name: "GPT-6 Luna", state: "UNKNOWN" as const },
      { key: "deepseek-chat" as const, name: "DeepSeek Chat", state: "UNKNOWN" as const },
    ];
    const healthyModels = unknownModels.map((model) => ({ ...model, state: "HEALTHY" as const }));
    const aiOverview: StatusOverview = {
      ...overview,
      checks: overview.checks.map((check) => check.key === "ai-service-connectivity"
        ? { ...check, state: "ATTENTION", checked_at_utc: "2026-09-07T02:00:00Z", models: unknownModels } : check),
      history_runs: [
        {
          started_at_utc: "2026-09-07T01:59:00Z", ended_at_utc: "2026-09-07T02:00:00Z", state: "ATTENTION",
          checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "UNKNOWN", models: unknownModels }],
        },
        {
          started_at_utc: "2026-09-06T10:00:00Z", ended_at_utc: "2026-09-06T10:01:00Z", state: "HEALTHY",
          checks: [{ key: "ai-service-connectivity", name: "AI 服务连通性", state: "HEALTHY", models: healthyModels }],
        },
      ],
    };
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(aiOverview));

    render(<App />);

    const sol = await screen.findByRole("listitem", { name: "GPT-5.6 Sol" });
    expect(within(sol).getByText("正常")).toBeInTheDocument();
    expect(within(sol).getByText(/最近测试：2026\/09\/06/)).toBeInTheDocument();
    const astra = screen.getByRole("listitem", { name: "GPT-6 Astra" });
    expect(within(astra).getByText("正常")).toBeInTheDocument();
  });

  it("reveals business check contents from a compact chain without exposing technical assertions", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    fetchMock.mockResolvedValueOnce(jsonResponse(overview));
    fetchMock.mockResolvedValueOnce(jsonResponse({ available: true, retry_after_seconds: 0 }));
    fetchMock.mockResolvedValueOnce(jsonResponse(detail));

    render(<App />);
    fireEvent.click(await screen.findByRole("button", { name: "查看服务入口详情" }));

    const dialog = await screen.findByRole("dialog", { name: "服务入口" });
    expect(within(dialog).getByText("本次检查链路")).toBeInTheDocument();
    expect(within(dialog).getByText("320 毫秒")).toBeInTheDocument();
    const chainItem = within(dialog).getByText("正式入口可访问").closest("li");
    expect(chainItem).not.toBeNull();
    expect(within(chainItem as HTMLElement).getByText("正常")).toBeInTheDocument();
    const checkContent = within(chainItem as HTMLElement).getByText("检查正式服务地址能否正常打开。");
    expect(checkContent).not.toBeVisible();
    fireEvent.click(within(chainItem as HTMLElement).getByText("正式入口可访问"));
    expect(checkContent).toBeVisible();
    expect(within(chainItem as HTMLElement).getByText("检查说明")).toBeVisible();
    fireEvent.click(within(chainItem as HTMLElement).getByText("正式入口可访问"));
    expect(checkContent).not.toBeVisible();
    expect(within(dialog).queryByText("最近一次检查获得了预期响应。")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("入口响应符合固定检查要求。")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("HTTP 成功响应")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("断言满足。")).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/run|scenario|token/i)).not.toBeInTheDocument();
    expect(within(dialog).queryByRole("button", { name: /执行|保存|编辑/ })).not.toBeInTheDocument();
  });

  it("explains installation and update checks below the detail title", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    fetchMock.mockResolvedValueOnce(jsonResponse(overview));
    fetchMock.mockResolvedValueOnce(jsonResponse({ available: true, retry_after_seconds: 0 }));
    fetchMock.mockResolvedValueOnce(jsonResponse(installUpdateDetail));

    render(<App />);
    fireEvent.click(await screen.findByRole("button", { name: "查看安装与更新详情" }));

    const dialog = await screen.findByRole("dialog", { name: "安装与更新" });
    const title = within(dialog).getByRole("heading", { name: "安装与更新" });
    const description = within(dialog).getByText("确认安装包和更新包可以安全下载，版本检查与异常访问拦截符合预期。");
    expect(title.nextElementSibling).toBe(description);
    expect(within(dialog).getByText("本次检查链路")).toBeInTheDocument();
    const chainItems = dialog.querySelectorAll(".check-chain > li");
    expect(chainItems).toHaveLength(1);
    expect(within(chainItems[0] as HTMLElement).getByText("正常")).toBeInTheDocument();
    fireEvent.click(within(dialog).getByText("下载页面可访问"));
    expect(within(dialog).getByText("检查兼容下载页面能否正常打开。")).toBeVisible();
    expect(within(dialog).queryByText("GET /downloads/revit-executor 返回 HTTP 200。")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("Content-Type 断言")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("响应头与方案登记值一致。")).not.toBeInTheDocument();
  });

  it("keeps history on the page and leaves the latest-result detail focused on this run", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    fetchMock.mockResolvedValueOnce(jsonResponse(overview));
    fetchMock.mockResolvedValueOnce(jsonResponse({ available: true, retry_after_seconds: 0 }));
    fetchMock.mockResolvedValueOnce(jsonResponse(detail));

    const { container } = render(<App />);

    expect(await screen.findByRole("heading", { name: "八项基础检查结果" })).toBeInTheDocument();
    expect(container.querySelectorAll(".status-history-panel > .history-bar .history-bar-track")).toHaveLength(1);
    expect(container.querySelectorAll(".status-history-panel > .history-bar .history-bar-day")).toHaveLength(14);
    expect(container.querySelectorAll(".component-history")).toHaveLength(8);
    expect(container.querySelectorAll(".component-history[open]")).toHaveLength(0);

    fireEvent.click(screen.getByText("服务入口", { selector: ".component-history-name" }));
    expect(container.querySelectorAll(".component-history[open]")).toHaveLength(1);
    const serviceHistory = screen.getByText("服务入口", { selector: ".component-history-name" }).closest("details");
    expect(serviceHistory?.querySelectorAll(".history-bar-day")).toHaveLength(14);

    fireEvent.click(screen.getByRole("button", { name: "查看服务入口详情" }));
    const dialog = await screen.findByRole("dialog", { name: "服务入口" });
    expect(within(dialog).queryByText("近 14 天运行情况")).not.toBeInTheDocument();
    expect(within(dialog).queryByText("服务入口历史")).not.toBeInTheDocument();
    expect(within(dialog).getByText("本次检查链路")).toBeInTheDocument();
    expect(within(dialog).queryByText("测试项与断言")).not.toBeInTheDocument();
  });

  it("opens the selected calendar day from an individual check history bar", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);
    await screen.findByRole("heading", { name: "近期每日运行情况" });
    fireEvent.click(screen.getByText("服务入口", { selector: ".component-history-name" }));

    const serviceHistory = screen.getByText("服务入口", { selector: ".component-history-name" }).closest("details");
    const day = within(serviceHistory as HTMLElement).getByRole("button", { name: /9月13日.*点击查看当天情况/ });
    fireEvent.click(day);

    const dialog = screen.getByRole("dialog", { name: /9月13日/ });
    expect(within(dialog).getByRole("heading", { name: "服务入口检查结果" })).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem")).toHaveLength(1);
    expect(within(dialog).getByText("服务入口")).toBeInTheDocument();
    expect(within(dialog).queryByText("安装与更新")).not.toBeInTheDocument();
  });

  it("shows SSO as a collapsible history without backfilling other days", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);
    await screen.findByRole("heading", { name: "近期每日运行情况" });
    fireEvent.click(screen.getByText("SSO 登录认证", { selector: ".component-history-name" }));

    const authHistory = screen.getByText("SSO 登录认证", { selector: ".component-history-name" }).closest("details");
    expect(within(authHistory as HTMLElement).getByText("正常 1 次 · 需关注 0 次 · 未测试 13 天")).toBeInTheDocument();
    const observedDay = within(authHistory as HTMLElement).getByRole("button", { name: /9月7日.*正常，1 次/ });
    expect(observedDay).toBeInTheDocument();
    expect(within(authHistory as HTMLElement).getByRole("button", { name: /9月6日.*当日未测试，0 次/ })).toBeInTheDocument();
    fireEvent.click(observedDay);
    const dialog = screen.getByRole("dialog", { name: /9月7日/ });
    expect(within(dialog).getByRole("heading", { name: "SSO 登录认证检查结果" })).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem")).toHaveLength(1);
    expect(within(dialog).queryByText("服务入口")).not.toBeInTheDocument();
  });

  it("distinguishes mixed history from a completely untested day", async () => {
    const mixedHistory = historyDays.map((day, index) => index === 10
      ? { ...day, state: "UNKNOWN" as const, total_runs: 1, healthy_runs: 0, unknown_runs: 1 }
      : day);
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse({ ...overview, history_days: mixedHistory }));

    const { container } = render(<App />);
    await screen.findByRole("heading", { name: "八项基础检查结果" });

    const overviewBar = container.querySelector(".status-history-panel > .history-bar");
    expect(overviewBar?.querySelector(".history-bar-day--attention")).toBeInTheDocument();
    expect(overviewBar?.querySelector(".history-bar-day--unknown")).toBeInTheDocument();
  });

  it("opens the eight-result history for the selected day", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse(overview));

    render(<App />);

    await screen.findByRole("heading", { name: "近期每日运行情况" });
    const overviewHistory = document.querySelector(".status-history-panel > .history-bar");
    fireEvent.click(within(overviewHistory as HTMLElement).getByRole("button", { name: /9月13日.*点击查看当天情况/ }));

    const dialog = screen.getByRole("dialog", { name: /9月13日/ });
    expect(within(dialog).getByRole("heading", { name: "八项检查结果" })).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem")).toHaveLength(8);
    const ssoRow = within(dialog).getByText("SSO 登录认证").closest("li");
    expect(ssoRow).not.toBeNull();
    expect(within(ssoRow as HTMLElement).getByText("当日未测试。")).toBeInTheDocument();
    expect(within(dialog).queryByText("近 14 天运行情况")).not.toBeInTheDocument();
  });

  it("keeps the last snapshot but immediately marks it unknown after a refresh fails", async () => {
    vi.useFakeTimers();
    const fetchMock = vi.spyOn(globalThis, "fetch");
    fetchMock.mockResolvedValueOnce(jsonResponse(overview));
    fetchMock.mockRejectedValueOnce(new Error("offline"));

    render(<App />);
    await act(async () => Promise.resolve());
    expect(screen.getByRole("heading", { name: "八项基础检查结果" })).toBeInTheDocument();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000);
    });

    expect(screen.getByRole("heading", { name: "八项基础检查结果" })).toBeInTheDocument();
    expect(screen.getByText(/保留上一次记录/)).toBeInTheDocument();
    expect(screen.getByText("9 项 / 共 9 项", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getByText("状态未知", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getAllByText("状态未知").length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText("未知").length).toBeGreaterThanOrEqual(7);
  });

  it("shows a recoverable error when no snapshot is available", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    fetchMock.mockRejectedValueOnce(new Error("offline"));
    fetchMock.mockImplementationOnce(() => new Promise<Response>(() => undefined));

    render(<App />);

    expect(await screen.findByRole("heading", { name: "暂时无法获取运行状态" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "重新加载" }));
    expect(screen.getByRole("button", { name: "正在重新加载" })).toBeDisabled();
    expect(screen.getByText("正在更新")).toBeInTheDocument();
  });

  it("does not render the redundant recent-completion section", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse({ ...overview, recent_rounds: [], scheduled_plan: null }));

    render(<App />);

    expect(await screen.findByRole("heading", { name: "八项基础检查结果" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "最近完成的检查" })).not.toBeInTheDocument();
    expect(screen.queryByText("近期记录")).not.toBeInTheDocument();
  });

  it("keeps a completed scheduled run visible when it needs attention", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse({
      ...overview,
      last_complete_check_at_utc: null,
      recent_rounds: [],
      scheduled_plan: {
        state: "ATTENTION",
        checked_at_utc: "2026-09-14T04:00:07Z",
        evidence_verified: true,
        summary: "定时计划终态为 ERROR。",
      },
    }));

    render(<App />);

    await screen.findByText("结果：需关注");
    const latestCompleteCard = screen.getByText("最近一次检查").closest("article");
    expect(within(latestCompleteCard as HTMLElement).getByText("2026/09/14 12:00:07", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getByText("结果：需关注")).toBeInTheDocument();
    expect(screen.queryByText("2026/09/14 12:00:07 · 8 / 8 项 · 暂无")).not.toBeInTheDocument();
  });

  it("does not turn unavailable runtime and evidence into an attention conclusion", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse({
      ...overview,
      state: "UNKNOWN",
      headline: "状态未知",
      source_available: false,
      environment_ready: false,
      evidence_healthy: false,
    }));

    render(<App />);

    expect(await screen.findByRole("heading", { name: "八项基础检查结果" })).toBeInTheDocument();
    expect(screen.getByText("状态未知", { selector: "strong" })).toBeInTheDocument();
    expect(screen.getAllByText("状态未知").length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByText("需关注", { selector: "strong" })).not.toBeInTheDocument();
  });

  it("shows the latest healthy check batch as ready even when an older runtime flag is degraded", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(jsonResponse({
      ...overview,
      state: "ATTENTION",
      environment_ready: false,
      evidence_healthy: true,
      checks: CHECK_KEYS.map((key, index) => ({
        ...overview.checks[index % overview.checks.length],
        key,
        name: key,
        state: "HEALTHY" as const,
        checked_at_utc: "2026-09-20T09:00:00Z",
      })),
      scheduled_plan: {
        state: "ATTENTION",
        checked_at_utc: "2026-09-20T09:00:00Z",
        evidence_verified: true,
        summary: "较早的定时计划需要复核。",
      },
    }));

    render(<App />);

    await screen.findByRole("heading", { name: "八项基础检查结果" });
    expect(screen.getByText("均就绪", { selector: "strong" })).toBeInTheDocument();
    expect(screen.queryByText("部分需关注", { selector: "strong" })).not.toBeInTheDocument();
  });
});
