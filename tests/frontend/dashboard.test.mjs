import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import vm from "node:vm";
import { fileURLToPath } from "node:url";
import path from "node:path";

const appSource = readFileSync(
  path.join(path.dirname(fileURLToPath(import.meta.url)), "../../wwwroot/app.js"),
  "utf8"
);
const testableAppSource = `${appSource
  .replace(/const dashboardApi[\s\S]*$/, "")
  .replace(/byId\("refresh-button"\)\.addEventListener\("click", refresh\);\s*refresh\(\);\s*$/, "")}
this.__dashboardApi = { refresh, renderStatus, renderScenarios, renderRuns, renderLatestRun };`;

class FakeElement {
  constructor(tagName) {
    this.tagName = tagName.toUpperCase();
    this.children = [];
    this.attributes = new Map();
    this.className = "";
    this._text = "";
    this.hidden = false;
    this.open = false;
    this.disabled = false;
    this.listeners = new Map();
  }

  get textContent() {
    return this._text + this.children.map((child) => child.textContent).join("");
  }

  set textContent(value) {
    this._text = String(value ?? "");
    this.children = [];
  }

  append(...nodes) {
    this.children.push(...nodes.filter(Boolean));
  }

  replaceChildren(...nodes) {
    this._text = "";
    this.children = nodes.filter(Boolean);
  }

  setAttribute(name, value) {
    this.attributes.set(name, String(value));
    if (name === "aria-busy") this.ariaBusy = String(value);
  }

  removeAttribute(name) {
    this.attributes.delete(name);
    if (name === "aria-busy") delete this.ariaBusy;
  }

  addEventListener(name, handler) {
    this.listeners.set(name, handler);
  }

  querySelector(selector) {
    if (!selector.startsWith(".")) return null;
    const className = selector.slice(1);
    return findElement(this, (element) => element.className.split(/\s+/).includes(className));
  }
}

function findElement(root, predicate) {
  for (const child of root.children) {
    if (predicate(child)) return child;
    const nested = findElement(child, predicate);
    if (nested) return nested;
  }
  return null;
}

function elementsByTag(root, tagName) {
  const result = [];
  for (const child of root.children) {
    if (child.tagName === tagName.toUpperCase()) result.push(child);
    result.push(...elementsByTag(child, tagName));
  }
  return result;
}

function createDocument() {
  const ids = [
    "refresh-button", "refresh-feedback", "service-pill", "gate-banner", "runner-state",
    "service-state", "target-access", "target-config", "active-run", "active-run-note",
    "gate-message", "latest-run-panel", "latest-run-title", "latest-run-id",
    "latest-run-message", "latest-passed-count", "latest-failed-count", "latest-target-accessed",
    "latest-duration", "latest-run-badge", "step-results", "latest-run-json", "overview-latest",
    "overview-latest-note", "last-updated", "scenario-list", "run-list", "history-warning"
  ];
  const elements = new Map(ids.map((id) => [id, new FakeElement("div")]));
  elements.get("refresh-button").tagName = "BUTTON";
  elements.get("gate-banner").append(Object.assign(new FakeElement("p"), { className: "gate-title" }));
  return {
    getElementById(id) {
      const element = elements.get(id);
      if (!element) throw new Error(`missing test element: ${id}`);
      return element;
    },
    createElement(tagName) {
      return new FakeElement(tagName);
    }
  };
}

function response(json) {
  return { ok: true, status: 200, json: async () => structuredClone(json) };
}

function makeContext(payload) {
  const document = createDocument();
  const window = {};
  const context = {
    console,
    document,
    window,
    __CFD_DASHBOARD_TEST__: true,
    fetch: async (url) => {
      if (url === "/api/status") return response(payload.status);
      if (url === "/api/scenarios") return response(payload.scenarios);
      if (url === "/api/runs") return response(payload.runs);
      throw new Error(`unexpected URL: ${url}`);
    }
  };
  context.globalThis = context;
  vm.runInNewContext(testableAppSource, context, { filename: "wwwroot/app.js" });
  return { context, document, dashboard: context.__dashboardApi };
}

const status = {
  state: "READY",
  service: "online",
  target_access_enabled: false,
  target_service_configured: false,
  active_run_id: null,
  target_access_blocked_reason: "BLACKBOX_NOT_ENABLED"
};

const scenarios = [{
  id: "service.blackbox.foundation.v2",
  title: "正式服务器 Foundation v2 黑盒基线",
  short: "入口、下载与 Agent HTTP 安全基线",
  description: "固定范围",
  detail: "默认关闭目标访问。",
  case_ids: ["F2-01", "F2-12"],
  enabled: false,
  blocked_reason: "BLACKBOX_NOT_ENABLED"
}];

function failedInvalidJsonRun(runId = "run-invalid-json") {
  return {
    run_id: runId,
    state: "FAILED",
    target_accessed: true,
    started_at_utc: "2026-08-20T10:00:00Z",
    final_commit_id: "commit-1",
    steps: [{
      case_id: "F2-12",
      state: "FAILED",
      http_status: 400,
      duration_ms: 4,
      assertions: [
        { name: "http_400", passed: true },
        { name: "invalid_json_error", passed: true },
        { name: "error_sanitized", passed: false }
      ]
    }]
  };
}

function passedFoundationRun() {
  return {
    run_id: "run-foundation-passed",
    scenario_id: "service.blackbox.foundation.v2",
    state: "PASSED",
    target_accessed: true,
    started_at_utc: "2026-08-24T10:00:00Z",
    final_commit_id: "commit-passed",
    steps: [{ case_id: "F2-01", state: "PASSED", assertions: [{ name: "http_200", passed: true }] }],
  };
}

test("首页加载会展示服务状态、检查范围和空历史", async () => {
  const { document, dashboard } = makeContext({ status, scenarios, runs: [] });
  await dashboard.refresh();

  assert.equal(document.getElementById("service-pill").textContent, "本机服务正常");
  assert.match(document.getElementById("scenario-list").textContent, /入口、下载与 Agent HTTP 安全基线/);
  assert.equal(document.getElementById("run-list").textContent, "暂无检查历史。");
  assert.match(document.getElementById("refresh-feedback").textContent, /已获取最新数据/);
});

test("刷新反馈能区分首次加载、无变化和新结果", async () => {
  let runs = [];
  const harness = makeContext({ status, scenarios, runs });
  await harness.dashboard.refresh();
  assert.match(harness.document.getElementById("refresh-feedback").textContent, /已获取最新数据/);

  await harness.dashboard.refresh();
  assert.match(harness.document.getElementById("refresh-feedback").textContent, /当前已是最新数据/);

  runs = [failedInvalidJsonRun("run-new")];
  harness.context.fetch = async (url) => {
    if (url === "/api/status") return response(status);
    if (url === "/api/scenarios") return response(scenarios);
    if (url === "/api/runs") return response(runs);
    throw new Error(`unexpected URL: ${url}`);
  };
  await harness.dashboard.refresh();
  assert.match(harness.document.getElementById("refresh-feedback").textContent, /发现新的检查结果/);
});

test("失败项默认展开并显示当前 F2 断言", async () => {
  const harness = makeContext({ status, scenarios, runs: [failedInvalidJsonRun()] });
  await harness.dashboard.refresh();

  const details = harness.document.getElementById("step-results").children[0];
  assert.equal(details.tagName, "DETAILS");
  assert.equal(details.open, true);
  assert.match(details.textContent, /F2-12/);
  assert.match(details.textContent, /错误信息已脱敏/);
});

test("场景通过不会显示为完整切流通过", () => {
  const harness = makeContext({ status, scenarios, runs: [] });
  harness.dashboard.renderLatestRun([passedFoundationRun()]);

  assert.equal(harness.document.getElementById("latest-run-title").textContent, "本场景全部步骤通过");
  assert.match(harness.document.getElementById("latest-run-message").textContent, /不代表完整切流通过/);
});

test("异常退出后的运行显示为中断且不暗示自动重试", () => {
  const harness = makeContext({ status, scenarios, runs: [] });
  harness.dashboard.renderLatestRun([{
    run_id: "run-interrupted",
    scenario_id: "service.blackbox.foundation.v2",
    state: "INTERRUPTED",
    target_accessed: false,
    started_at_utc: "2026-08-26T00:00:00Z",
    ended_at_utc: "2026-08-26T00:00:01Z",
    final_commit_id: "commit-interrupted",
    steps: [],
  }]);

  assert.equal(harness.document.getElementById("latest-run-title").textContent, "检查异常中断");
  assert.match(harness.document.getElementById("latest-run-message").textContent, /没有补跑或自动重试/);
});
