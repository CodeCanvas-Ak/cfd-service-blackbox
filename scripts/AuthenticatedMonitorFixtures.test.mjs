import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import test, { after, before } from "node:test";
import playwright from "../frontend/node_modules/playwright/index.js";
import {
  hasProviderOrKeyInput,
  invalidProfile,
  protected401Watcher,
  readAuth,
  runFixedAi,
  verifyAuthenticatedFloatingSurface,
  verifyConversationUi,
  verifyUnauthenticatedGate,
} from "./Invoke-CFDAuthenticatedMonitor.mjs";

const { chromium } = playwright;
const authority = "http://xza000766616.lhwork.net";
const fixedPrompt = "请用一句话说明你可以为设计师提供哪些帮助。本次只进行文字回答，不调用任何设计软件命令。";
let browser;
let page;

before(async () => { browser = await chromium.launch({ channel: "msedge", headless: true }); });
after(async () => { await browser?.close(); });

async function withPage(handler) {
  page = await browser.newPage();
  await page.route(`${authority}/**`, handler);
  await page.goto(`${authority}/floating.html`);
  return page;
}
async function closePage() { await page?.close(); page = undefined; }

function authenticatedFloatingHtml({ providerInput = false, normalizeHistoryTitleAfterReload = false } = {}) {
  return `<!doctype html><html><body>
    <style>.chat-messages{min-height:20px}.input-bar{display:block}</style>
    <nav><button class="tab-item">对话</button><button class="tab-item">技能</button><button class="tab-item">命令</button></nav>
    <header class="chat-header"><button title="对话历史"></button><span class="chat-header-title">Copilot for Design</span><button title="新建对话"></button></header>
    <main id="messages" class="chat-messages"></main>
    <div class="input-bar"><textarea placeholder="输入问题或指令..."></textarea><button class="send-btn">发送</button></div>
    ${providerInput ? '<label>API Key<input name="api-key"></label>' : ''}
    <script>
      const messages = document.querySelector('#messages');
      const input = document.querySelector('textarea');
      const send = document.querySelector('.send-btn');
      const saved = () => JSON.parse(localStorage.getItem('fixture-conversation') || 'null');
      const render = (conversation) => {
        messages.innerHTML = '';
        if (!conversation) return;
        const user = document.createElement('div'); user.className = 'chat-msg chat-msg--user'; user.innerHTML = '<div class="chat-bubble"></div>'; user.firstChild.textContent = conversation.user; messages.appendChild(user);
        const assistant = document.createElement('div'); assistant.className = 'chat-msg chat-msg--assistant'; assistant.innerHTML = '<div class="chat-bubble"></div>'; assistant.firstChild.textContent = conversation.assistant; messages.appendChild(assistant);
      };
      document.querySelector('[title="新建对话"]').onclick = () => { messages.innerHTML = ''; document.querySelector('.chat-header-title').textContent = '新对话'; };
      document.querySelector('[title="对话历史"]').onclick = async () => {
        await fetch('/api/conversations');
        document.querySelector('.conv-panel')?.remove();
        const panel = document.createElement('div'); panel.className = 'conv-panel';
        const conversation = saved();
        panel.innerHTML = '<button class="conv-panel-close">✕</button>' + (conversation ? '<div class="conv-item conv-item--active"><span class="conv-item-title"></span><span class="conv-item-meta">2 条消息</span></div>' : '<div class="conv-panel-empty">暂无对话记录</div>');
        if (conversation) {
          const title = ${normalizeHistoryTitleAfterReload ? "performance.getEntriesByType('navigation')[0]?.type === 'reload' ? '规范化标题' : conversation.title" : "conversation.title"};
          panel.querySelector('.conv-item-title').textContent = title;
          panel.querySelector('.conv-item').onclick = () => { render(conversation); panel.remove(); };
        }
        panel.querySelector('.conv-panel-close').onclick = () => panel.remove(); document.body.appendChild(panel);
      };
      send.onclick = async () => {
        const prompt = input.value; input.value = '';
        const user = document.createElement('div'); user.className = 'chat-msg chat-msg--user'; user.innerHTML = '<div class="chat-bubble"></div>'; user.firstChild.textContent = prompt; messages.appendChild(user);
        const assistant = document.createElement('div'); assistant.className = 'chat-msg chat-msg--assistant'; assistant.innerHTML = '<div class="chat-bubble chat-bubble--typing"></div>'; messages.appendChild(assistant);
        send.className = 'send-btn send-btn--stop';
        const response = await fetch('/api/chat/stream', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ message: prompt }) });
        const body = await response.text(); let reply = '';
        for (const line of body.split(/\\r?\\n/)) if (line.startsWith('data:')) { try { const item = JSON.parse(line.slice(5)); if (item.type === 'text' && typeof item.delta === 'string') reply += item.delta; } catch {} }
        assistant.firstChild.className = 'chat-bubble'; assistant.firstChild.textContent = reply; send.className = 'send-btn';
        if (response.ok && reply) { const conversation = { title: '固定文字测试', user: prompt, assistant: reply }; localStorage.setItem('fixture-conversation', JSON.stringify(conversation)); document.querySelector('.chat-header-title').textContent = conversation.title; }
      };
    </script>
  </body></html>`;
}

test("profile path must be absolute, external to the repository, and not a drive root", () => {
  const external = path.join(os.tmpdir(), "cfd-auth-profile-fixture");
  assert.equal(invalidProfile(external), false);
  assert.equal(invalidProfile("relative-profile"), true);
  assert.equal(invalidProfile(path.resolve(import.meta.dirname, "..")), true);
  assert.equal(invalidProfile(path.parse(external).root), true);
});

test("complete unauthenticated gate exposes no protected Floating controls", async () => {
  try {
    await withPage((route) => route.fulfill({ contentType: "text/html; charset=utf-8", body: '<h1>Copilot for Design</h1><p>请先使用统一账号登录，登录后才能使用设计助手功能。</p><button>使用 SSO 登录</button>' }));
    assert.equal(await verifyUnauthenticatedGate(page), true);
    await page.evaluate(() => document.body.insertAdjacentHTML("beforeend", '<textarea placeholder="输入问题或指令..."></textarea>'));
    assert.equal(await verifyUnauthenticatedGate(page), false);
  } finally { await closePage(); }
});

test("authenticated Floating surface requires the protected conversation controls", async () => {
  try {
    await withPage((route) => route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml() }));
    assert.equal(await verifyAuthenticatedFloatingSurface(page), true);
    await page.locator(".input-bar").evaluate((element) => element.remove());
    assert.equal(await verifyAuthenticatedFloatingSurface(page), false);
  } finally { await closePage(); }
});

test("delayed SPA login gate is awaited before unauthenticated classification", async () => {
  try {
    await withPage((route) => route.fulfill({
      contentType: "text/html; charset=utf-8",
      body: `<div id="root"></div><script>setTimeout(() => { document.getElementById('root').innerHTML = '<h1>Copilot for Design</h1><p>请先使用统一账号登录，登录后才能使用设计助手功能。</p><button>使用 SSO 登录</button>'; }, 50);</script>`,
    }));
    const login = page.getByRole("button", { name: "使用 SSO 登录", exact: true });
    await login.waitFor({ state: "visible", timeout: 500 });
    assert.equal(await verifyUnauthenticatedGate(page), true);
  } finally { await closePage(); }
});

test("api me accepts only an authenticated account and device projection", async () => {
  try {
    await withPage(async (route) => {
      if (route.request().url().endsWith("/floating.html")) return route.fulfill({ contentType: "text/html; charset=utf-8", body: "<main>fixture</main>" });
      return route.fulfill({ contentType: "application/json", body: JSON.stringify({ authenticated: true, account: { present: true }, device_id: ["fixture", "-device"].join("") }) });
    });
    assert.deepEqual(await readAuth(page, 250), { ok: true, accountPresent: true, devicePresent: true, status: 200 });
  } finally { await closePage(); }
});

test("api me 401 requests re-authentication and malformed payload fails closed", async () => {
  try {
    let malformed = false;
    await withPage(async (route) => {
      if (route.request().url().endsWith("/floating.html")) return route.fulfill({ contentType: "text/html; charset=utf-8", body: "<main>fixture</main>" });
      return malformed ? route.fulfill({ contentType: "application/json", body: "{" }) : route.fulfill({ status: 401, contentType: "application/json", body: "{}" });
    });
    assert.deepEqual(await readAuth(page, 250), { ok: false, reauthenticationRequired: true, status: 401 });
    malformed = true;
    assert.deepEqual(await readAuth(page, 250), { ok: false, status: 0 });
  } finally { await closePage(); }
});

test("fixed AI is submitted through Floating UI, renders non-empty text, and restores from UI history", async () => {
  try {
    let postedBody;
    await withPage(async (route) => {
      const url = new URL(route.request().url());
      if (url.pathname === "/floating.html") return route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml() });
      if (url.pathname === "/api/conversations") return route.fulfill({ contentType: "application/json", body: '{"ok":true}' });
      postedBody = route.request().postDataJSON();
      return route.fulfill({ status: 200, contentType: "text/event-stream", body: 'data: {"type":"text","delta":"fixture reply"}\n\ndata: {"type":"done"}\n\n' });
    });
    const result = await runFixedAi(page, 1000);
    assert.equal(result.ok, true);
    assert.deepEqual(Object.keys(postedBody), ["message"]);
    assert.equal(postedBody.message, fixedPrompt);
    assert.equal(await verifyConversationUi(page, 1000), true);
  } finally { await closePage(); }
});

test("conversation restoration does not depend on a title that changes after reload", async () => {
  try {
    await withPage(async (route) => {
      const url = new URL(route.request().url());
      if (url.pathname === "/floating.html") return route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml({ normalizeHistoryTitleAfterReload: true }) });
      return route.fulfill({ status: 200, contentType: "text/event-stream", body: 'data: {"type":"text","delta":"fixture reply"}\n\ndata: {"type":"done"}\n\n' });
    });
    const result = await runFixedAi(page, 1000);
    assert.equal(result.ok, true);
    assert.equal(await verifyConversationUi(page, 1000), true);
  } finally { await closePage(); }
});

test("empty text, error terminal, named tool event, and visible provider input cannot pass", async () => {
  for (const fixture of [
    { body: 'data: {"type":"text","delta":""}\n\ndata: {"type":"done"}\n\n', terminal: true, tool: false },
    { body: 'data: {"type":"text","delta":"partial"}\n\nevent: error\ndata: {}\n\n', terminal: false, tool: false },
    { body: 'data: {"type":"text","delta":"partial"}\n\nevent: tool_call\ndata: {}\n\ndata: {"type":"done"}\n\n', terminal: true, tool: true },
  ]) {
    try {
      await withPage(async (route) => {
        if (new URL(route.request().url()).pathname === "/floating.html") return route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml() });
        return route.fulfill({ status: 200, contentType: "text/event-stream", body: fixture.body });
      });
      const result = await runFixedAi(page, 300);
      assert.equal(result.ok, false);
      assert.equal(result.terminalReceived, fixture.terminal);
      assert.equal(result.toolCallDetected, fixture.tool);
    } finally { await closePage(); }
  }
  try {
    await withPage((route) => route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml({ providerInput: true }) }));
    assert.equal(await hasProviderOrKeyInput(page), true);
  } finally { await closePage(); }
});

test("managed provider selection and model display are allowed but editable credentials remain blocked", async () => {
  for (const fixture of [
    { html: '<label>Provider<select name="provider"><option>JEZ-AI</option><option>DeepSeek</option></select></label><span>当前模型</span>', blocked: false },
    { html: '<button role="combobox" aria-label="Provider">DeepSeek</button><input name="model" readonly value="托管模型">', blocked: false },
    { html: '<label>Provider<input name="provider"></label>', blocked: true },
    { html: '<input aria-label="Model">', blocked: true },
    { html: '<input placeholder="服务器地址">', blocked: true },
    { html: '<input name="api-key">', blocked: true },
    { html: '<input name="api_key">', blocked: true },
    { html: '<input name="api-key" hidden>', blocked: false },
  ]) {
    try {
      await withPage(route => route.fulfill({ contentType: "text/html; charset=utf-8", body: `<!doctype html><html><body>${fixture.html}</body></html>` }));
      assert.equal(await hasProviderOrKeyInput(page), fixture.blocked, fixture.html);
    } finally { await closePage(); }
  }
});

test("a 401 from any protected UI request is classified as re-authentication required", async () => {
  try {
    await withPage(async (route) => {
      if (new URL(route.request().url()).pathname === "/floating.html") return route.fulfill({ contentType: "text/html; charset=utf-8", body: authenticatedFloatingHtml() });
      return route.fulfill({ status: 401, contentType: "application/json", body: "{}" });
    });
    const watcher = protected401Watcher(page);
    await page.getByRole("button", { name: "对话历史", exact: true }).click();
    await page.waitForTimeout(20);
    assert.equal(watcher.required, true);
    watcher.dispose();
  } finally { await closePage(); }
});

test("monitor source contains no enrollment, command execution, credential import, or user API key contract", () => {
  const source = fs.readFileSync(new URL("./Invoke-CFDAuthenticatedMonitor.mjs", import.meta.url), "utf8");
  for (const forbidden of ["/api/executor/enroll", "storageState", "Authorization: Bearer", "api_key", "/api/command/run"]) assert.equal(source.includes(forbidden), false, forbidden);
  assert.equal(source.includes(['session_state: "', 'FAILED"'].join("")), false);
});
