import fs from "node:fs";
import path from "node:path";
import crypto from "node:crypto";
import { fileURLToPath } from "node:url";
import playwright from "../frontend/node_modules/playwright/index.js";
const { chromium } = playwright;

const BASE_URL = "http://xza000766616.lhwork.net";
const PROFILE_ENV = "CFD_MONITOR_PROFILE_DIR";
const ENABLE_ENV = "CFD_FORMAL_AUTH_MONITOR_ENABLED";
const DECISION_ENV = "CFD_FORMAL_AUTH_MONITOR_DECISION";
const HEADLESS_ENV = "CFD_MONITOR_HEADLESS";
const TIMEOUT_MS = 30_000;
const FIXED_PROMPT = "请用一句话说明你可以为设计师提供哪些帮助。本次只进行文字回答，不调用任何设计软件命令。";
const STATUS_PATH = path.resolve(import.meta.dirname, "..", "runtime", "auth-monitor", "status.json");
const HISTORY_PATH = path.resolve(import.meta.dirname, "..", "runtime", "auth-monitor", "history.json");
const MAX_HISTORY_ENTRIES = 336;
let monitorFacts = {};

function summary(result, failureStage, redactedSummary, facts = {}) {
  return {
    schema_version: 1,
    monitor_name: "Copilot for Design 认证与固定文字 AI 监测",
    result,
    utc_time: new Date().toISOString(),
    request_id: `auth_${crypto.randomUUID().replaceAll("-", "")}`,
    failure_stage: failureStage,
    redacted_summary: redactedSummary,
    target_accessed: false,
    profile_configured: false,
    session_state: "NOT_CHECKED",
    unauthenticated_gate_checked: false,
    unauthenticated_gate_passed: false,
    authenticated_floating_checked: false,
    authenticated_floating_visible: false,
    authenticated: false,
    account_present: false,
    device_present: false,
    ai_request_sent: false,
    sse_started: false,
    terminal_received: false,
    tool_call_detected: false,
    provider_or_key_input_required: false,
    conversation_restored: false,
    ...facts,
  };
}

function emit(value, exitCode = 0) {
  try {
    fs.mkdirSync(path.dirname(STATUS_PATH), { recursive: true });
    const temporaryPath = `${STATUS_PATH}.${process.pid}.${crypto.randomUUID()}.tmp`;
    fs.writeFileSync(temporaryPath, `${JSON.stringify(value)}\n`, { encoding: "utf8", flag: "wx" });
    fs.renameSync(temporaryPath, STATUS_PATH);
    appendHistory(value);
  } catch {
    value = summary("Fail", "认证监测证据", "认证监测结果未能写入本机受控状态文件。", monitorFacts);
  }
  process.stdout.write(`${JSON.stringify(value)}\n`);
  process.exitCode = exitCode;
}

function appendHistory(value) {
  try {
    const existing = fs.existsSync(HISTORY_PATH)
      ? JSON.parse(fs.readFileSync(HISTORY_PATH, "utf8"))
      : null;
    const entries = Array.isArray(existing?.entries) ? existing.entries : [];
    const result = typeof value?.result === "string" ? value.result : "";
    const state = result === "Pass" ? "HEALTHY"
      : ["Fail", "Re-authentication required"].includes(result) ? "ATTENTION"
      : "UNKNOWN";
    const entry = {
      observed_at_utc: typeof value?.utc_time === "string" ? value.utc_time : new Date().toISOString(),
      state,
      summary: typeof value?.redacted_summary === "string" ? value.redacted_summary : "认证监测结果已记录。",
    };
    const retained = entries
      .filter(item => item && typeof item.observed_at_utc === "string" &&
        ["HEALTHY", "ATTENTION", "UNKNOWN"].includes(item.state))
      .concat(entry)
      .slice(-MAX_HISTORY_ENTRIES);
    const temporaryPath = `${HISTORY_PATH}.${process.pid}.${crypto.randomUUID()}.tmp`;
    fs.writeFileSync(temporaryPath, `${JSON.stringify({ schema_version: 1, entries: retained })}\n`, { encoding: "utf8", flag: "wx" });
    fs.renameSync(temporaryPath, HISTORY_PATH);
  } catch {
    // The latest status remains authoritative; historical projection is best effort.
  }
}

export function invalidProfile(profileDir) {
  const resolved = path.resolve(profileDir);
  const repoRoot = path.resolve(import.meta.dirname, "..");
  const runtimeRoot = path.join(repoRoot, "runtime");
  return !path.isAbsolute(profileDir) ||
    resolved === repoRoot || resolved.startsWith(`${repoRoot}${path.sep}`) ||
    resolved === runtimeRoot || resolved.startsWith(`${runtimeRoot}${path.sep}`) ||
    resolved === path.parse(resolved).root ||
    hasReparsePoint(resolved);
}

function hasReparsePoint(target) {
  let current = target;
  while (current && current !== path.dirname(current)) {
    try {
      if (fs.lstatSync(current).isSymbolicLink()) return true;
    } catch {
      // A not-yet-created external profile is valid; its existing ancestors
      // are still checked on the next iteration.
    }
    current = path.dirname(current);
  }
  return false;
}

export async function readAuth(page, timeoutMs = TIMEOUT_MS) {
  return page.evaluate(async (requestTimeoutMs) => {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), requestTimeoutMs);
    try {
      const response = await fetch("/api/me", {
        credentials: "same-origin",
        headers: { "X-CFD-Client": "black-box-monitor" },
        signal: controller.signal,
      });
      if (response.status === 401) return { ok: false, reauthenticationRequired: true, status: 401 };
      if (!response.ok) return { ok: false, status: response.status };
      const data = await response.json();
      return {
        ok: data?.authenticated === true,
        accountPresent: Boolean(data?.account),
        devicePresent: typeof data?.device_id === "string" && data.device_id.length > 0,
        status: response.status,
      };
    } catch {
      return { ok: false, status: 0 };
    } finally {
      clearTimeout(timeout);
    }
  }, timeoutMs);
}

export async function verifyUnauthenticatedGate(page) {
  const title = page.getByText("Copilot for Design", { exact: true });
  const instruction = page.getByText("请先使用统一账号登录，登录后才能使用设计助手功能。", { exact: true });
  const login = page.getByRole("button", { name: "使用 SSO 登录", exact: true });
  const protectedSelectors = [
    ".chat-header", ".chat-messages", ".input-bar", ".connection-bar", ".conv-panel", ".tab-item",
    "textarea", "[title='对话历史']", "[title='新建对话']", "[title='设置']",
  ].join(",");
  return await title.count() === 1 && await title.isVisible() &&
    await instruction.count() === 1 && await instruction.isVisible() &&
    await login.count() === 1 && await login.isVisible() &&
    await page.locator(protectedSelectors).filter({ visible: true }).count() === 0;
}

export async function verifyAuthenticatedFloatingSurface(page) {
  const title = page.getByText("Copilot for Design", { exact: true });
  const chat = page.locator(".chat-messages, .chat-scroll").first();
  const input = page.locator(".input-bar textarea");
  const history = page.getByRole("button", { name: "对话历史", exact: true });
  const newConversation = page.getByRole("button", { name: "新建对话", exact: true });
  return await title.count() === 1 && await title.isVisible() &&
    await chat.count() === 1 && await chat.isVisible() &&
    await input.count() === 1 && await input.isVisible() &&
    await history.count() === 1 && await history.isVisible() &&
    await newConversation.count() === 1 && await newConversation.isVisible();
}

export async function hasProviderOrKeyInput(page) {
  return page.evaluate(() => {
    const interactive = [...document.querySelectorAll("input,select,textarea,[contenteditable=true],[role=combobox],button")];
    return interactive.some((element) => {
      if (element.hasAttribute("hidden") || element.getClientRects().length === 0 ||
          element.disabled || element.readOnly || element.getAttribute("aria-disabled") === "true" ||
          element.getAttribute("aria-readonly") === "true") return false;
      const label = element.closest("label");
      const text = [
        element.getAttribute("aria-label"), element.getAttribute("placeholder"), element.getAttribute("name"),
        element.getAttribute("title"), label?.textContent,
      ].filter(Boolean).join(" ");
      if (/(?:API[_\s-]*Key|API[_\s-]*密钥)/i.test(text)) return true;
      const editable = element.matches("input:not([type=checkbox]):not([type=radio]):not([type=button]):not([type=submit]),textarea,[contenteditable=true]");
      return editable && /(?:Provider|Model|模型|服务器地址|server[_\s-]*(?:url|address)|base[_\s-]*url)/i.test(text);
    });
  });
}

function inspectSse(raw) {
  let eventName = "";
  let dataLines = [];
  let terminalEvent = "";
  let textEventCount = 0;
  let toolCallDetected = false;
  const inspectValue = (value, inheritedType = "") => {
    if (!value || typeof value !== "object") return;
    const eventType = [inheritedType, value.type, value.event, value.name]
      .filter((item) => typeof item === "string").join(" ");
    if (/(?:tool|command)[_.:/-]?(?:call|run|result|execute|start|end)/i.test(eventType) ||
        value.tool_call || value.toolCall || value.command_id || value.commandId) toolCallDetected = true;
    const text = [value.delta, value.text, value.message]
      .find((item) => typeof item === "string" && item.trim().length > 0);
    if ((/(?:^|\s)text(?:\s|$)/i.test(eventType) || typeof value.delta === "string") && text) textEventCount += 1;
    if (/(?:^|\s)done(?:\s|$)/i.test(eventType)) terminalEvent = "done";
    if (/(?:^|\s)error(?:\s|$)/i.test(eventType)) terminalEvent = "error";
  };
  const dispatch = () => {
    const payload = dataLines.join("\n").trim();
    if (payload === "[DONE]") terminalEvent = "done";
    else if (payload) {
      try { inspectValue(JSON.parse(payload), eventName); }
      catch {
        if (eventName === "text" && payload.trim()) textEventCount += 1;
        if (eventName === "done") terminalEvent = "done";
        if (eventName === "error") terminalEvent = "error";
        if (/(?:tool|command)/i.test(eventName)) toolCallDetected = true;
      }
    } else {
      if (eventName === "done") terminalEvent = "done";
      if (eventName === "error") terminalEvent = "error";
      if (/(?:tool|command)/i.test(eventName)) toolCallDetected = true;
    }
    eventName = "";
    dataLines = [];
  };
  for (const line of `${raw}\n\n`.split(/\r?\n/)) {
    if (line === "") { dispatch(); continue; }
    if (line.startsWith("event:")) eventName = line.slice(6).trim();
    else if (line.startsWith("data:")) dataLines.push(line.slice(5).trimStart());
  }
  return {
    textEventCount,
    terminalReceived: terminalEvent === "done",
    errorTerminal: terminalEvent === "error",
    toolCallDetected,
  };
}

export function protected401Watcher(page) {
  let required = false;
  const listener = (response) => {
    try {
      const url = new URL(response.url());
      if (url.origin === BASE_URL && response.status() === 401) required = true;
    } catch { /* Ignore browser-internal URLs. */ }
  };
  page.on("response", listener);
  return {
    get required() { return required; },
    reset() { required = false; },
    dispose() { page.off("response", listener); },
  };
}

async function waitForRenderedConversation(page, timeoutMs) {
  await page.waitForFunction((prompt) => {
    const userMessages = [...document.querySelectorAll(".chat-msg--user .chat-bubble")];
    const assistantMessages = [...document.querySelectorAll(".chat-msg--assistant .chat-bubble")];
    const hasUser = userMessages.some((item) => item.textContent?.trim() === prompt);
    const assistant = assistantMessages.at(-1);
    const hasAssistant = Boolean(assistant?.textContent?.trim());
    const stillRunning = Boolean(document.querySelector(".send-btn--stop")) ||
      [...document.querySelectorAll(".chat-bubble--typing")].some((item) => item.getClientRects().length > 0);
    return hasUser && hasAssistant && !stillRunning;
  }, FIXED_PROMPT, { timeout: timeoutMs });
  return true;
}

async function openHistory(page, timeoutMs) {
  await page.getByRole("button", { name: "对话历史", exact: true }).click();
  await page.locator(".conv-panel").waitFor({ state: "visible", timeout: timeoutMs });
}

async function selectConversationWithRenderedPrompt(page, timeoutMs) {
  const withMessages = page.locator(".conv-item").filter({ hasText: /[1-9]\d*\s*条消息/ });
  if (await withMessages.count() < 1) return false;
  await withMessages.first().click();
  try {
    await waitForRenderedConversation(page, timeoutMs);
    return true;
  } catch {
    return false;
  }
}

export async function verifyConversationUi(page, timeoutMs = TIMEOUT_MS) {
  await openHistory(page, timeoutMs);
  const active = page.locator(".conv-item--active");
  const withMessages = page.locator(".conv-item").filter({ hasText: /[1-9]\d*\s*条消息/ });
  const selected = await active.count() === 1
    ? active
    : await withMessages.count() > 0
      ? withMessages.first()
      : page.locator(".conv-item").first();
  if (await selected.count() !== 1) return false;
  await selected.click();
  await waitForRenderedConversation(page, timeoutMs);

  await page.reload({ waitUntil: "domcontentloaded" });
  await page.locator("textarea[placeholder='输入问题或指令...']").waitFor({ state: "visible", timeout: timeoutMs });
  await openHistory(page, timeoutMs);
  // The product may normalize or regenerate display titles after a reload.
  // Title equality is therefore not a stable conversation identity. The
  // fixed prompt rendered in the selected history item is the stronger,
  // user-visible restoration proof.
  return selectConversationWithRenderedPrompt(page, timeoutMs);
}

async function readResponseBodyWithin(response, timeoutMs) {
  let timer;
  try {
    return await Promise.race([
      response.body().then((body) => body.toString("utf8")),
      new Promise((_, reject) => {
        timer = setTimeout(() => reject(new Error("SSE_RESPONSE_TIMEOUT")), timeoutMs);
      }),
    ]);
  } finally {
    if (timer) clearTimeout(timer);
  }
}

export async function runFixedAi(page, timeoutMs = TIMEOUT_MS) {
  let requestSent = false;
  try {
    const newConversation = page.getByRole("button", { name: "新建对话", exact: true });
    if (await newConversation.count() !== 1) return { ok: false, requestSent: false, status: 0, sseStarted: false, terminalReceived: false, toolCallDetected: false };
    await newConversation.click();
    const input = page.locator("textarea[placeholder='输入问题或指令...']");
    await input.waitFor({ state: "visible", timeout: timeoutMs });
    await input.fill(FIXED_PROMPT);
    const responsePromise = page.waitForResponse((response) => {
      const url = new URL(response.url());
      return url.origin === BASE_URL && url.pathname === "/api/chat/stream" && response.request().method() === "POST";
    }, { timeout: timeoutMs });
    await page.locator("button.send-btn:not(.send-btn--stop)").click();
    requestSent = true;
    const response = await responsePromise;
    if (response.status() === 401) return { ok: false, reauthenticationRequired: true, requestSent: true, status: 401, sseStarted: false, terminalReceived: false, toolCallDetected: false };
    const contentType = (await response.headerValue("content-type") ?? "").toLowerCase();
    const sseStarted = contentType.startsWith("text/event-stream");
    if (!response.ok() || !sseStarted) return { ok: false, requestSent: true, status: response.status(), sseStarted, terminalReceived: false, toolCallDetected: false };
    let rendered = false;
    try { rendered = await waitForRenderedConversation(page, timeoutMs); } catch { /* Classified below. */ }
    const raw = await readResponseBodyWithin(response, timeoutMs);
    const sse = inspectSse(raw);
    return {
      ok: response.status() === 200 && rendered && sse.textEventCount > 0 && sse.terminalReceived && !sse.toolCallDetected,
      requestSent: true,
      status: response.status(),
      sseStarted,
      terminalReceived: sse.terminalReceived,
      toolCallDetected: sse.toolCallDetected,
    };
  } catch {
    return { ok: false, requestSent, status: 0, sseStarted: false, terminalReceived: false, toolCallDetected: false };
  }
}

async function main() {
  if (process.env[ENABLE_ENV] !== "1") {
    emit(summary("Not configured", "认证监测门禁", "未显式启用正式认证监测；未访问目标。"), 0);
    return;
  }
  const decision = (process.env[DECISION_ENV] ?? "NOT_AUTHORIZED").trim().toUpperCase();
  if (decision === "DEFERRED_BY_DESIGN") {
    emit(summary("Deferred by design", "认证监测计划", "本轮认证浏览器监测按明确计划延期；未访问目标。"), 0);
    return;
  }
  if (decision !== "AUTHORIZED") {
    emit(summary("Not authorized", "认证监测授权", "本轮认证浏览器监测未获得显式本地授权；未访问目标。", {
      session_state: "NOT_AUTHORIZED",
    }), 0);
    return;
  }

  const profileDir = process.env[PROFILE_ENV];
  if (!profileDir || !path.isAbsolute(profileDir) || invalidProfile(profileDir)) {
    emit(summary("Not configured", "认证监测前置", "持久浏览器 Profile 未配置或路径不符合固定安全边界；未访问目标。"), 0);
    return;
  }
  if (!fs.existsSync(profileDir)) {
    if (process.env[HEADLESS_ENV] === "true") {
      emit(summary("Not configured", "认证监测前置", "持久浏览器 Profile 未配置或路径不符合固定安全边界；未访问目标。"), 0);
      return;
    }
    fs.mkdirSync(profileDir, { recursive: true });
  }
  monitorFacts = { profile_configured: true };

  const context = await chromium.launchPersistentContext(profileDir, {
    channel: "msedge",
    headless: process.env[HEADLESS_ENV] === "true",
    args: ["--no-proxy-server"],
  });
  try {
    let page = context.pages()[0] || await context.newPage();
    let protected401 = protected401Watcher(page);
    page.setDefaultTimeout(TIMEOUT_MS);
    await page.goto(`${BASE_URL}/floating.html`, { waitUntil: "domcontentloaded" });
    monitorFacts = { ...monitorFacts, target_accessed: true };
    let auth = await readAuth(page);
    const loginButton = page.getByRole("button", { name: "使用 SSO 登录", exact: true });
    let authButtonVisible = false;
    let unauthenticatedGateChecked = false;
    let unauthenticatedGatePassed = false;
    if (!auth.ok) {
      unauthenticatedGateChecked = true;
      try {
        await loginButton.waitFor({ state: "visible", timeout: TIMEOUT_MS });
        authButtonVisible = true;
      } catch { /* Classified as an incomplete unauthenticated gate below. */ }
      if (authButtonVisible) unauthenticatedGatePassed = await verifyUnauthenticatedGate(page);
    }
    if (!auth.ok && (!authButtonVisible || !unauthenticatedGatePassed)) {
      emit(summary("Fail", "未登录门禁", "未登录页面未满足固定门禁或暴露了受保护内容；未执行登录和 AI 请求。", {
        target_accessed: true, profile_configured: true,
        unauthenticated_gate_checked: unauthenticatedGateChecked,
        unauthenticated_gate_passed: false,
      }), 1);
      return;
    }
    if (!auth.ok && authButtonVisible && process.env[HEADLESS_ENV] !== "true") {
      if (await loginButton.count() !== 1) {
        emit(summary("Fail", "SSO Session", "登录入口不唯一或不可操作；未执行受保护 AI 请求。", {
          target_accessed: true, profile_configured: true, session_state: "ERROR",
        }), 1);
        return;
      }
      await loginButton.click();
      const deadline = Date.now() + TIMEOUT_MS * 10;
      while (Date.now() < deadline && !auth.ok) {
        await page.waitForTimeout(1_000);
        for (const candidate of context.pages()) {
          if (new URL(candidate.url()).origin !== BASE_URL) continue;
          const candidateAuth = await readAuth(candidate);
          if (candidateAuth.ok) {
            protected401.dispose();
            page = candidate;
            protected401 = protected401Watcher(page);
            auth = candidateAuth;
            break;
          }
        }
      }
    }
    const baseFacts = {
      target_accessed: true,
      profile_configured: true,
      unauthenticated_gate_checked: unauthenticatedGateChecked,
      unauthenticated_gate_passed: unauthenticatedGatePassed,
    };
    monitorFacts = baseFacts;
    if (auth.reauthenticationRequired || (!auth.ok && authButtonVisible)) {
      emit(summary("Re-authentication required", "SSO Session", "当前 Profile 未建立有效认证 Session；未执行受保护 AI 请求。", {
        ...baseFacts, session_state: "REAUTHENTICATION_REQUIRED",
      }), 0);
      return;
    }
    if (!auth.ok) {
      emit(summary("Fail", "身份状态", "无法从受保护会话确认认证状态；未执行受保护 AI 请求。", {
        ...baseFacts, session_state: "ERROR",
      }), 1);
      return;
    }
    protected401.reset();
    const identityFacts = {
      ...baseFacts,
      session_state: "AUTHENTICATED",
      authenticated: true,
      account_present: Boolean(auth.accountPresent),
      device_present: Boolean(auth.devicePresent),
    };
    monitorFacts = identityFacts;
    if (!auth.accountPresent || !auth.devicePresent) {
      emit(summary("Fail", "身份状态", "认证状态已返回，但账户或设备信息不完整。", identityFacts), 1);
      return;
    }

    const floatingVisible = await verifyAuthenticatedFloatingSurface(page);
    const authenticatedFacts = {
      ...identityFacts,
      authenticated_floating_checked: true,
      authenticated_floating_visible: floatingVisible,
    };
    monitorFacts = authenticatedFacts;
    if (!floatingVisible) {
      // UI shape is supplementary evidence; authenticated /api/me is the
      // gate for the original external protected test chain.
      monitorFacts = { ...authenticatedFacts, failure_stage: "Floating 主界面（专项提示）" };
    }

    const credentialInputVisible = await hasProviderOrKeyInput(page);
    if (credentialInputVisible) {
      emit(summary("Fail", "固定文字 AI 前置", "页面出现不应要求用户输入的 Provider、Model 或 API key 提示。", {
        ...authenticatedFacts, provider_or_key_input_required: true,
      }), 1);
      return;
    }
    const ai = await runFixedAi(page);
    if (ai.reauthenticationRequired || protected401.required) {
      monitorFacts = {
        ...baseFacts,
        session_state: "REAUTHENTICATION_REQUIRED",
        ai_request_sent: true,
      };
      emit(summary("Re-authentication required", "SSO Session", "受保护 AI 请求返回 401；需要本人在原 Profile 中重新认证。", monitorFacts), 0);
      return;
    }
    let conversationRestored = false;
    if (ai.ok) {
      try { conversationRestored = await verifyConversationUi(page); }
      catch { conversationRestored = false; }
    }
    if (protected401.required) {
      monitorFacts = {
        ...baseFacts,
        session_state: "REAUTHENTICATION_REQUIRED",
        ai_request_sent: ai.requestSent === true,
        sse_started: ai.sseStarted === true,
        terminal_received: ai.terminalReceived === true,
        tool_call_detected: ai.toolCallDetected === true,
      };
      emit(summary("Re-authentication required", "SSO Session", "受保护页面或请求返回 401；需要本人在原 Profile 中重新认证。", monitorFacts), 0);
      return;
    }
    const credentialRequiredAfterSubmit = await hasProviderOrKeyInput(page);
    const aiFacts = {
      ...authenticatedFacts,
      ai_request_sent: ai.requestSent === true,
      sse_started: ai.sseStarted === true,
      terminal_received: ai.terminalReceived === true,
      tool_call_detected: ai.toolCallDetected === true,
      provider_or_key_input_required: credentialRequiredAfterSubmit,
      conversation_restored: conversationRestored,
    };
    monitorFacts = aiFacts;
    if (!ai.ok || !conversationRestored || credentialRequiredAfterSubmit) {
      emit(summary("Fail", "固定文字 AI", "固定无工具文字 AI 未正常建立并结束 SSE。", aiFacts), 1);
      return;
    }
    emit(summary("Pass", "", "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。", aiFacts), 0);
    protected401.dispose();
  } finally {
    await context.close();
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(() => {
    emit(summary("Fail", "认证监测执行", "认证监测未完成；未输出原始异常或响应正文。", {
      ...monitorFacts,
      session_state: monitorFacts.authenticated ? "AUTHENTICATED" : "ERROR",
    }), 1);
  });
}
