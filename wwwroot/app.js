const endpoints = {
  status: "/api/status",
  scenarios: "/api/scenarios",
  runs: "/api/runs"
};

const byId = (id) => document.getElementById(id);
const text = (value, fallback = "—") => value === null || value === undefined || value === "" ? fallback : String(value);

async function getJson(url) {
  const response = await fetch(url, { headers: { Accept: "application/json" }, cache: "no-store" });
  if (!response.ok) throw new Error(`${url} 返回 HTTP ${response.status}`);
  return response.json();
}

function setText(id, value, fallback) {
  byId(id).textContent = text(value, fallback);
}

function badge(state) {
  const value = text(state, "UNKNOWN").toUpperCase();
  const element = document.createElement("span");
  element.className = `state-badge state-${value.toLowerCase()}`;
  element.textContent = value;
  return element;
}

function renderStatus(status) {
  const ready = status.state === "READY" && status.service === "online";
  const pill = byId("service-pill");
  pill.className = `pill ${ready ? "ok" : "error"}`;
  pill.textContent = ready ? "本机服务在线" : "服务状态异常";

  setText("runner-state", status.state);
  setText("service-state", status.service === "online" ? "API 可读取" : status.service, "状态未知");
  setText("target-access", status.target_access_enabled ? "已启用" : "已阻断");
  setText("target-config", status.target_service_configured ? "批准目标已配置" : "批准目标未配置");
  setText("active-run", status.active_run_id, "无");
  setText("listener", status.listener);

  const banner = byId("gate-banner");
  const gateTitle = banner.querySelector(".gate-title");
  if (status.target_access_enabled) {
    banner.className = "gate-banner enabled";
    gateTitle.textContent = "目标访问门禁已启用";
    setText("gate-message", "当前配置允许 Foundation 访问批准目标。仍需现场明确授权，页面本身不会创建运行。", "");
  } else {
    banner.className = "gate-banner safe";
    gateTitle.textContent = "默认安全态：目标访问已阻断";
    setText("gate-message", status.target_access_blocked_reason, "BLACKBOX_NOT_ENABLED");
  }

  const capabilities = [
    ["目标服务访问", status.target_access_enabled],
    ["执行器观察", status.allow_executor_observation],
    ["Command 测试", status.allow_command_tests],
    ["AI 测试", status.allow_ai_tests],
    ["浏览器测试", status.allow_browser_tests]
  ];
  const container = byId("capabilities");
  container.replaceChildren(...capabilities.map(([label, enabled]) => {
    const item = document.createElement("span");
    item.className = `capability ${enabled ? "on" : "off"}`;
    item.textContent = `${enabled ? "●" : "○"} ${label} · ${enabled ? "允许" : "关闭"}`;
    return item;
  }));
}

function renderScenarios(scenarios) {
  const container = byId("scenario-list");
  if (!Array.isArray(scenarios) || scenarios.length === 0) {
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "当前没有登记场景。";
    container.replaceChildren(empty);
    return;
  }

  container.replaceChildren(...scenarios.map((scenario) => {
    const card = document.createElement("article");
    card.className = "scenario-card";
    const top = document.createElement("div");
    top.className = "scenario-top";
    const titleGroup = document.createElement("div");
    const title = document.createElement("h3");
    title.textContent = text(scenario.title, "未命名场景");
    const id = document.createElement("p");
    id.className = "scenario-id monospace";
    id.textContent = text(scenario.id);
    titleGroup.append(title, id);
    top.append(titleGroup, badge(scenario.enabled ? "READY" : "BLOCKED"));

    const description = document.createElement("p");
    description.className = "scenario-description";
    description.textContent = text(scenario.description, scenario.detail);
    card.append(top, description);

    if (Array.isArray(scenario.case_ids)) {
      const cases = document.createElement("div");
      cases.className = "case-list";
      for (const caseId of scenario.case_ids) {
        const item = document.createElement("span");
        item.className = "case-id monospace";
        item.textContent = text(caseId);
        cases.append(item);
      }
      card.append(cases);
    }

    if (!scenario.enabled) {
      const reason = document.createElement("p");
      reason.className = "scenario-reason monospace";
      reason.textContent = `阻断原因：${text(scenario.blocked_reason, "BLACKBOX_NOT_ENABLED")}`;
      card.append(reason);
    }
    return card;
  }));
}

function formatDate(value) {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? text(value) : date.toLocaleString("zh-CN", { hour12: false });
}

function renderRuns(history) {
  const runs = Array.isArray(history) ? history : (history.runs ?? []);
  const warnings = Array.isArray(history?.warnings) ? history.warnings : [];
  const body = byId("run-list");

  if (runs.length === 0) {
    const row = document.createElement("tr");
    const cell = document.createElement("td");
    cell.colSpan = 5;
    cell.className = "empty-cell";
    cell.textContent = "暂无可读取的本机运行记录。";
    row.append(cell);
    body.replaceChildren(row);
  } else {
    body.replaceChildren(...runs.map((run) => {
      const row = document.createElement("tr");
      const stateCell = document.createElement("td");
      stateCell.append(badge(run.state));
      const idCell = document.createElement("td");
      const link = document.createElement("a");
      link.className = "run-link";
      link.href = `/api/runs/${encodeURIComponent(run.run_id)}`;
      link.target = "_blank";
      link.rel = "noreferrer";
      link.textContent = text(run.run_id);
      idCell.append(link);
      const scenarioCell = document.createElement("td");
      scenarioCell.textContent = text(run.scenario_id);
      const dateCell = document.createElement("td");
      dateCell.textContent = formatDate(run.started_at_utc);
      const targetCell = document.createElement("td");
      targetCell.textContent = run.target_accessed ? "是" : "否";
      row.append(stateCell, idCell, scenarioCell, dateCell, targetCell);
      return row;
    }));
  }

  const warning = byId("history-warning");
  warning.hidden = warnings.length === 0;
  warning.textContent = warnings.length ? `有 ${warnings.length} 条历史证据警告，请查看原始 JSON。` : "";
}

function renderFailure(error) {
  const pill = byId("service-pill");
  pill.className = "pill error";
  pill.textContent = "本机 API 读取失败";
  const banner = byId("gate-banner");
  banner.className = "gate-banner error";
  banner.querySelector(".gate-title").textContent = "无法确认安全门禁状态";
  setText("gate-message", error instanceof Error ? error.message : String(error));
}

async function refresh() {
  const button = byId("refresh-button");
  button.disabled = true;
  button.textContent = "刷新中…";
  try {
    const [status, scenarios, runs] = await Promise.all([
      getJson(endpoints.status),
      getJson(endpoints.scenarios),
      getJson(endpoints.runs)
    ]);
    renderStatus(status);
    renderScenarios(scenarios);
    renderRuns(runs);
    byId("last-updated").textContent = `更新于 ${new Date().toLocaleTimeString("zh-CN", { hour12: false })}`;
  } catch (error) {
    renderFailure(error);
  } finally {
    button.disabled = false;
    button.textContent = "刷新数据";
  }
}

byId("refresh-button").addEventListener("click", refresh);
refresh();
