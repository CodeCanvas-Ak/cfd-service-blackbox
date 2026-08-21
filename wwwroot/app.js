const endpoints = {
  status: "/api/status",
  scenarios: "/api/scenarios",
  runs: "/api/runs"
};

const stateLabels = {
  READY: "已就绪",
  PASSED: "通过",
  FAILED: "未通过",
  BLOCKED: "暂不可检查",
  INCONCLUSIVE: "待确认",
  ERROR: "读取异常",
  RUNNING: "检查中",
  PENDING: "等待中",
  CANCELLED: "已停止"
};

const stepTitles = {
  "P0-01": "产品首页",
  "P0-02": "Floating 页面",
  "P0-03": "安装包可用性",
  "P0-04": "稳定版更新信息",
  "P0-05": "Agent 运行状态",
  "P0-06": "系统连通性",
  "P0-07": "未知操作安全处理",
  "P0-08": "用户设置身份保护",
  "P1-01": "Executor 软件状态",
  "P1-02": "Command 列表",
  "P1-03": "Command 搜索",
  "P1-04": "Command schema",
  "P1-05": "Revit Command 模板"
};

const assertionLabels = {
  http_200: "服务返回 HTTP 200",
  http_400: "缺少身份时返回 HTTP 400",
  http_404: "未知操作返回 HTTP 404",
  content_type_html: "返回有效网页内容",
  content_type_executable: "安装包类型正确",
  body_non_empty: "页面内容不为空",
  error_page_heuristic_clear: "未识别为错误页面",
  response_size_non_zero: "安装包大小有效",
  latest_version_expected: "稳定版版本符合预期",
  update_available_true: "更新状态正确",
  package_url_present: "安装包地址存在",
  package_size_positive: "安装包大小大于零",
  integrity_metadata_present: "完整性信息存在",
  status_running: "Agent 服务处于运行状态",
  active_agents_non_negative_integer: "活动 Agent 数量有效",
  ok_true: "请求结果成功",
  endpoint_system_ping: "系统连通性入口正确",
  result_status_ok: "连通性结果正常",
  ok_false_or_absent: "未知操作未被误判为成功",
  unknown_endpoint_error: "正确识别未知操作",
  missing_device_error: "正确识别缺少设备身份",
  sensitive_key_fields_empty: "敏感配置字段必须为空",
  content_type_zip_or_binary: "模板类型为 ZIP 或二进制",
  commands_version_positive: "Command 版本号有效",
  software_present: "软件标识存在",
  version_present: "软件版本存在",
  results_array: "返回结果数组",
  total_non_negative: "结果总数有效",
  results_non_empty: "至少返回一项结果",
  schema_object: "schema 对象存在",
  command_id_matches_fixed: "Command ID 符合登记值"
};

const blockedReasonLabels = {
  EXECUTOR_OBSERVATION_NOT_ENABLED: "P1 代码已登记；当前未授权读取 Executor 软件状态。",
  COMMAND_TESTS_NOT_ENABLED: "P1 代码已登记；当前未授权读取 Command Registry。",
  BLACKBOX_NOT_ENABLED: "代码已登记，但黑盒总开关未开启。",
  TARGET_URL_NOT_ALLOWED: "代码已登记，但目标地址未命中固定 allowlist。",
  TEST_DEVICE_ID_NOT_CONFIGURED: "代码已登记，但尚未配置专用测试设备身份。",
  TEST_DEVICE_ID_INVALID: "代码已登记，但专用测试设备身份格式不符合门禁。"
};

const byId = (id) => document.getElementById(id);
const text = (value, fallback = "—") => value === null || value === undefined || value === "" ? fallback : String(value);
let lastResultFingerprint = null;
let scenarioCatalog = new Map();
let latestRunsByScenario = new Map();
let historySnapshot = [];
let currentStatus = null;
let activePollTimer = null;
const terminalStates = new Set(["PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "ERROR", "CANCELLED"]);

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
  element.textContent = stateLabels[value] ?? "状态未知";
  return element;
}

function scenarioBadge(scenario) {
  if (scenario.enabled) return badge("READY");
  if (scenario.id === "service.blackbox.readonly.v1") {
    const element = document.createElement("span");
    element.className = "state-badge state-pending";
    element.textContent = "已实现 · 待授权";
    return element;
  }
  return badge("BLOCKED");
}

function setRefreshFeedback(message, tone = "neutral") {
  const feedback = byId("refresh-feedback");
  feedback.className = `refresh-feedback ${tone}`;
  feedback.textContent = message;
}

function renderStatus(status) {
  currentStatus = status;
  const ready = status.state === "READY" && status.service === "online";
  const pill = byId("service-pill");
  pill.className = `pill ${ready ? "ok" : "error"}`;
  pill.textContent = ready ? "本机服务正常" : "本机服务异常";

  setText("runner-state", ready ? "正常" : "异常");
  setText("service-state", ready ? "页面数据连接正常" : "暂时无法读取服务状态");
  setText("target-access", status.target_access_enabled ? "已就绪" : "未就绪");
  setText("target-config", status.target_service_configured ? "测试环境连接正常" : "测试环境尚未配置");
  setText("active-run", status.active_run_id ? "检查中" : "无");
  setText("active-run-note", status.active_run_id ? `run_id ${status.active_run_id}` : "当前没有活动检查");

  const banner = byId("gate-banner");
  const title = banner.querySelector(".gate-title");
  if (status.target_access_enabled && status.readonly_access_enabled) {
    banner.className = "gate-banner safe";
    title.textContent = "测试环境已就绪";
    setText("gate-message", status.active_run_id ? "当前有一项检查正在进行。" : "可以查看最近结果和历史检查记录。");
  } else if (status.target_access_enabled) {
    banner.className = "gate-banner enabled";
    title.textContent = "P1 已实现，现场检查暂未授权";
    setText("gate-message", blockedReasonLabels[status.readonly_access_blocked_reason] ?? "P1 首批代码已登记并可做离线验证；当前现场权限未开启，不会访问目标服务。");
  } else {
    banner.className = "gate-banner enabled";
    title.textContent = "测试环境暂未就绪";
    setText("gate-message", "当前可以查看本机服务状态，但暂时不能完成服务检查。");
  }
}

function renderScenarios(scenarios) {
  const container = byId("scenario-list");
  if (!Array.isArray(scenarios) || scenarios.length === 0) {
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "当前没有可用的检查方案。";
    container.replaceChildren(empty);
    return;
  }

  scenarioCatalog = new Map(scenarios.map((scenario) => [scenario.id, scenario]));

  container.replaceChildren(...scenarios.map((scenario) => {
    const card = document.createElement("article");
    card.className = "scenario-card";
    const top = document.createElement("div");
    top.className = "scenario-top";
    const titleGroup = document.createElement("div");
    const title = document.createElement("h3");
    title.textContent = text(scenario.title, "未命名检查场景");
    const summary = document.createElement("p");
    summary.className = "scenario-id";
    const caseCount = Array.isArray(scenario.case_ids) ? scenario.case_ids.length : 0;
    summary.textContent = `${text(scenario.id)} · ${caseCount} 项 · ${text(scenario.risk, "未标注风险")}`;
    titleGroup.append(title, summary);
    top.append(titleGroup, scenarioBadge(scenario));

    const description = document.createElement("p");
    description.className = "scenario-description";
    description.textContent = text(scenario.description, "当前没有提供场景说明。");
    card.append(top, description);

    if (scenario.detail) {
      const detail = document.createElement("p");
      detail.className = "scenario-detail";
      detail.textContent = scenario.detail;
      card.append(detail);
    }

    if (Array.isArray(scenario.case_ids)) {
      const cases = document.createElement("div");
      cases.className = "case-list";
      for (const caseId of scenario.case_ids) {
        const item = document.createElement("span");
        item.className = "case-id";
        item.textContent = `${text(caseId)} ${stepTitles[caseId] ?? "检查项"}`;
        cases.append(item);
      }
      card.append(cases);
    }

    const latest = latestRunsByScenario.get(scenario.id);
    const latestMeta = document.createElement("p");
    latestMeta.className = "scenario-latest-meta";
    latestMeta.textContent = latest
      ? `最近运行：${stateLabels[text(latest.state, "UNKNOWN").toUpperCase()] ?? "状态未知"} · ${formatDate(latest.started_at_utc)}`
      : "尚未有运行记录";
    card.append(latestMeta);

    const actionRow = document.createElement("div");
    actionRow.className = "scenario-action-row";
    const runButton = document.createElement("button");
    runButton.type = "button";
    runButton.className = "scenario-run-button";
    runButton.textContent = scenario.enabled ? "运行此场景" : "当前不可运行";
    runButton.disabled = !scenario.enabled || Boolean(currentStatus?.active_run_id);
    if (currentStatus?.active_run_id && scenario.enabled) runButton.title = `已有活动运行：${currentStatus.active_run_id}`;
    if (!scenario.enabled) runButton.title = blockedReasonLabels[scenario.blocked_reason] ?? "当前场景被安全门阻断。";
    if (scenario.enabled) runButton.addEventListener("click", () => startScenario(scenario.id, runButton));
    actionRow.append(runButton);
    card.append(actionRow);

    if (!scenario.enabled) {
      const reason = document.createElement("p");
      reason.className = "scenario-reason";
      reason.textContent = blockedReasonLabels[scenario.blocked_reason] ?? "代码已登记；现场门禁满足后即可进行目标服务检查。";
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

function formatDuration(value) {
  if (!Number.isFinite(Number(value))) return "—";
  const milliseconds = Number(value);
  return milliseconds < 1000 ? `${milliseconds} ms` : `${(milliseconds / 1000).toFixed(1)} 秒`;
}

function sortedRuns(history) {
  const runs = Array.isArray(history) ? history : (history?.runs ?? []);
  return [...runs].sort((left, right) => {
    const leftTime = new Date(left.started_at_utc ?? 0).getTime();
    const rightTime = new Date(right.started_at_utc ?? 0).getTime();
    return rightTime - leftTime;
  });
}

function createAssertionItem(assertion) {
  const item = document.createElement("li");
  item.className = assertion.passed ? "assertion passed" : "assertion failed";
  const icon = document.createElement("span");
  icon.className = "assertion-icon";
  icon.textContent = assertion.passed ? "✓" : "!";
  const content = document.createElement("div");
  const label = document.createElement("span");
  label.textContent = assertionLabels[assertion.name] ?? text(assertion.name, "未命名检查");
  content.append(label);
  if (!assertion.passed) {
    const code = document.createElement("code");
    code.textContent = text(assertion.name);
    content.append(code);
  }
  item.append(icon, content);
  return item;
}

function createStepItem(step) {
  const assertions = Array.isArray(step.assertions) ? step.assertions : [];
  const passedAssertions = assertions.filter((item) => item.passed).length;
  const normalizedState = text(step.state, "UNKNOWN").toUpperCase();
  const passed = normalizedState === "PASSED";
  const details = document.createElement("details");
  details.className = `step-item state-${normalizedState.toLowerCase()}`;
  details.open = !passed && normalizedState !== "BLOCKED";

  const summary = document.createElement("summary");
  const identity = document.createElement("div");
  identity.className = "step-identity";
  const title = document.createElement("strong");
  title.textContent = `${text(step.case_id)} · ${stepTitles[step.case_id] ?? "检查项"}`;
  const meta = document.createElement("span");
  const statusPart = step.http_status ? `HTTP ${step.http_status}` : "无 HTTP 状态";
  meta.textContent = `${statusPart} · ${passedAssertions}/${assertions.length} 项符合 · ${formatDuration(step.duration_ms)}`;
  identity.append(title, meta);
  summary.append(identity, badge(step.state));
  details.append(summary);

  if (assertions.length > 0) {
    const list = document.createElement("ul");
    list.className = "assertion-list";
    list.append(...assertions.map(createAssertionItem));
    details.append(list);
  } else {
    const message = document.createElement("p");
    message.className = "step-message";
    message.textContent = text(step.message, "该检查没有可显示的详细结果。");
    details.append(message);
  }
  return details;
}

function renderLatestRun(runs) {
  const panel = byId("latest-run-panel");
  const badgeContainer = byId("latest-run-badge");
  if (runs.length === 0) {
    panel.className = "result-panel state-empty";
    setText("latest-run-title", "还没有检查记录");
    setText("latest-run-id", "—");
    setText("latest-run-message", "完成一次检查后，这里会显示每一项的结果。");
    setText("latest-passed-count", "0");
    setText("latest-failed-count", "0");
    setText("latest-target-accessed", "未连接");
    setText("latest-duration", "—");
    setText("overview-latest", "暂无");
    setText("overview-latest-note", "还没有检查记录");
    badgeContainer.replaceChildren();
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "暂无结果";
    byId("step-results").replaceChildren(empty);
    byId("latest-run-json").href = "/api/runs";
    byId("latest-run-json").onclick = null;
    return;
  }

  const run = runs[0];
  const scenario = scenarioCatalog.get(run.scenario_id);
  const scenarioTitle = text(scenario?.title, text(run.scenario_id, "未命名场景"));
  const steps = Array.isArray(run.steps) ? run.steps : [];
  const counts = steps.reduce((result, step) => {
    const state = text(step.state, "UNKNOWN").toUpperCase();
    result[state] = (result[state] ?? 0) + 1;
    return result;
  }, {});
  const passedCount = counts.PASSED ?? 0;
  const failedCount = counts.FAILED ?? 0;
  const blockedCount = counts.BLOCKED ?? 0;
  const inconclusiveCount = counts.INCONCLUSIVE ?? 0;
  const errorCount = counts.ERROR ?? 0;
  const nonPassedCount = steps.length - passedCount;
  const runState = text(run.state, "UNKNOWN").toUpperCase();
  const stateSummary = [
    failedCount ? `${failedCount} 项失败` : "",
    blockedCount ? `${blockedCount} 项被阻断` : "",
    inconclusiveCount ? `${inconclusiveCount} 项待确认` : "",
    errorCount ? `${errorCount} 项执行异常` : ""
  ].filter(Boolean).join("、");
  panel.className = `result-panel state-${runState.toLowerCase()}`;
  setText("latest-run-title", `${scenarioTitle} · ${runState === "PASSED" ? "全部检查通过" : stateSummary || `${nonPassedCount} 项未形成通过结论`}`);
  setText("latest-run-id", `检查编号 ${text(run.run_id)}`);
  setText(
    "latest-run-message",
    runState === "PASSED"
      ? `已完成 ${steps.length} 项检查，所有结果均符合预期。`
      : `已完成 ${steps.length} 项检查，其中 ${passedCount} 项通过${stateSummary ? `；${stateSummary}` : ""}。展开对应状态项目查看原因。`
  );
  setText("latest-passed-count", `${passedCount}/${steps.length}`);
  setText("latest-failed-count", nonPassedCount);
  setText("latest-target-accessed", run.target_accessed ? "已连接" : "未连接");
  setText("latest-duration", formatDuration(run.duration_ms));
  setText("overview-latest", `${passedCount}/${steps.length}`);
  setText("overview-latest-note", runState === "PASSED" ? "全部通过" : stateSummary || `${nonPassedCount} 项未通过`);
  badgeContainer.replaceChildren(badge(run.state));
  byId("step-results").replaceChildren(...steps.map(createStepItem));
  const latestLink = byId("latest-run-json");
  latestLink.href = `/api/runs/${encodeURIComponent(run.run_id)}`;
  latestLink.onclick = (event) => { event.preventDefault(); openRunDetails(run); };
}

function renderScenarioLatestResults(runs) {
  const container = byId("scenario-latest-results");
  if (!container) return;
  const scenarios = [...scenarioCatalog.values()];
  if (scenarios.length === 0) {
    container.replaceChildren();
    return;
  }

  const latestByScenario = new Map();
  for (const run of runs) {
    if (!latestByScenario.has(run.scenario_id)) latestByScenario.set(run.scenario_id, run);
  }

  container.replaceChildren(...scenarios.map((scenario) => {
    const run = latestByScenario.get(scenario.id);
    const card = document.createElement("article");
    card.className = "scenario-latest-card";
    const header = document.createElement("div");
    header.className = "scenario-latest-header";
    const titleGroup = document.createElement("div");
    const title = document.createElement("h3");
    title.textContent = text(scenario.title, "未命名场景");
    const id = document.createElement("p");
    id.className = "scenario-id monospace";
    id.textContent = text(scenario.id);
    titleGroup.append(title, id);
    header.append(titleGroup, run ? badge(run.state) : scenarioBadge(scenario));
    card.append(header);

    if (!run) {
      const empty = document.createElement("p");
      empty.className = "scenario-latest-empty";
      empty.textContent = "该场景还没有现场运行结果；代码和检查范围仍保留在上方。";
      card.append(empty);
      return card;
    }

    const steps = Array.isArray(run.steps) ? run.steps : [];
    const passedCount = steps.filter((step) => step.state === "PASSED").length;
    const summary = document.createElement("p");
    summary.className = "scenario-latest-summary";
    summary.textContent = `${passedCount}/${steps.length} 项通过 · ${run.target_accessed ? "已访问目标" : "未访问目标"} · run_id ${text(run.run_id)}`;
    card.append(summary);

    const stepList = document.createElement("div");
    stepList.className = "scenario-latest-steps";
    stepList.append(...steps.map(createStepItem));
    card.append(stepList);
    return card;
  }));
}

function renderRuns(history) {
  const runs = sortedRuns(history);
  historySnapshot = runs;
  latestRunsByScenario = new Map();
  for (const run of runs) if (!latestRunsByScenario.has(run.scenario_id)) latestRunsByScenario.set(run.scenario_id, run);
  const warnings = Array.isArray(history?.warnings) ? history.warnings : [];
  renderLatestRun(runs);
  const body = byId("run-list");
  const filteredRuns = applyHistoryFilters(runs);
  setText("history-count", `${filteredRuns.length}/${runs.length} 条运行记录`);

  if (filteredRuns.length === 0) {
    const row = document.createElement("tr");
    const cell = document.createElement("td");
    cell.colSpan = 6;
    cell.className = "empty-cell";
    cell.textContent = runs.length === 0 ? "暂无检查历史。" : "当前筛选条件下没有运行记录。";
    row.append(cell);
    body.replaceChildren(row);
  } else {
    body.replaceChildren(...filteredRuns.map((run) => {
      const steps = Array.isArray(run.steps) ? run.steps : [];
      const passedCount = steps.filter((step) => step.state === "PASSED").length;
      const row = document.createElement("tr");
      const stateCell = document.createElement("td");
      stateCell.append(badge(run.state));
      const scenarioCell = document.createElement("td");
      scenarioCell.textContent = text(scenarioCatalog.get(run.scenario_id)?.title, text(run.scenario_id, "未命名场景"));
      const idCell = document.createElement("td");
      const link = document.createElement("a");
      link.className = "run-link";
      link.href = `/api/runs/${encodeURIComponent(run.run_id)}`;
      link.textContent = text(run.run_id);
      link.addEventListener("click", (event) => { event.preventDefault(); openRunDetails(run); });
      idCell.append(link);
      const scoreCell = document.createElement("td");
      scoreCell.textContent = steps.length ? `${passedCount}/${steps.length}` : "—";
      const dateCell = document.createElement("td");
      dateCell.textContent = formatDate(run.started_at_utc);
      const targetCell = document.createElement("td");
      targetCell.textContent = run.target_accessed ? "已连接" : "未连接";
      row.append(stateCell, scenarioCell, idCell, scoreCell, dateCell, targetCell);
      return row;
    }));
  }

  const warning = byId("history-warning");
  warning.hidden = warnings.length === 0;
  warning.textContent = warnings.length ? `有 ${warnings.length} 条历史记录需要检查数据完整性。` : "";
  return runs;
}

function applyHistoryFilters(runs) {
  const scenario = byId("history-scenario-filter")?.value ?? "ALL";
  const state = byId("history-state-filter")?.value ?? "ALL";
  const search = (byId("history-run-search")?.value ?? "").trim().toLowerCase();
  return runs.filter((run) => {
    if (scenario !== "ALL" && run.scenario_id !== scenario) return false;
    if (state !== "ALL" && text(run.state, "UNKNOWN").toUpperCase() !== state) return false;
    return !search || text(run.run_id, "").toLowerCase().includes(search);
  });
}

function populateHistoryScenarioFilter() {
  const select = byId("history-scenario-filter");
  if (!select) return;
  const selected = select.value || "ALL";
  const options = [new Option("全部场景", "ALL")];
  for (const scenario of scenarioCatalog.values()) options.push(new Option(text(scenario.title, scenario.id), scenario.id));
  select.replaceChildren(...options);
  select.value = [...options].some((option) => option.value === selected) ? selected : "ALL";
}

function refreshHistoryTable() {
  renderRuns({ runs: historySnapshot });
}

function detailSummaryItem(label, value, extraClass = "") {
  const item = document.createElement("div");
  item.className = `detail-summary-item ${extraClass}`;
  const name = document.createElement("span");
  name.textContent = label;
  const content = document.createElement("strong");
  content.textContent = text(value);
  item.append(name, content);
  return item;
}

function openRunDetails(run) {
  const dialog = byId("run-detail-dialog");
  if (!dialog) return;
  const state = text(run.state, "UNKNOWN").toUpperCase();
  const steps = Array.isArray(run.steps) ? run.steps : [];
  setText("run-detail-title", stateLabels[state] ? `${stateLabels[state]} · 运行详情` : "运行详情");
  setText("run-detail-id", `run_id ${text(run.run_id)}`);
  byId("run-detail-summary").replaceChildren(
    detailSummaryItem("场景", scenarioCatalog.get(run.scenario_id)?.title ?? run.scenario_id),
    detailSummaryItem("状态", stateLabels[state] ?? state, `state-${state.toLowerCase()}`),
    detailSummaryItem("开始时间", formatDate(run.started_at_utc)),
    detailSummaryItem("结束时间", formatDate(run.ended_at_utc)),
    detailSummaryItem("目标访问", run.target_accessed ? "已访问" : "未访问")
  );

  const timeline = byId("run-detail-timeline");
  timeline.replaceChildren();
  const timelineItems = [
    [run.started_at_utc, "运行已创建", "已进入串行执行队列"],
    [run.ended_at_utc, stateLabels[state] ?? state, text(run.message, "当前运行已形成状态摘要")]
  ].filter(([time]) => time);
  timeline.append(...timelineItems.map(([time, title, message]) => {
    const item = document.createElement("li");
    item.innerHTML = `<span class="timeline-time"></span><div><strong></strong><p></p></div>`;
    item.querySelector(".timeline-time").textContent = formatDate(time);
    item.querySelector("strong").textContent = title;
    item.querySelector("p").textContent = message;
    return item;
  }));

  const stepContainer = byId("run-detail-steps");
  stepContainer.replaceChildren(...(steps.length ? steps.map(createStepItem) : [Object.assign(document.createElement("p"), { className: "step-message", textContent: "暂无步骤摘要。" })]));
  const evidence = byId("run-detail-evidence");
  const evidenceStatus = run.final_commit_id ? "最终证据已提交" : "尚未形成最终证据提交";
  evidence.replaceChildren(
    detailSummaryItem("提交状态", evidenceStatus, run.final_commit_id ? "evidence-ok" : "evidence-pending"),
    detailSummaryItem("提交编号", run.final_commit_id ?? "—", "monospace"),
    detailSummaryItem("响应正文", "不在页面展示"),
    detailSummaryItem("秘密字段", "已脱敏/不记录")
  );
  byId("run-detail-raw").href = `/api/runs/${encodeURIComponent(run.run_id)}`;
  if (!dialog.open) dialog.showModal();
}

async function getRun(runId) {
  return getJson(`/api/runs/${encodeURIComponent(runId)}`);
}

function stopRunPolling() {
  if (activePollTimer) window.clearTimeout(activePollTimer);
  activePollTimer = null;
}

function pollRun(runId, startedAt = Date.now()) {
  stopRunPolling();
  const poll = async () => {
    try {
      const run = await getRun(runId);
      openRunDetails(run);
      if (terminalStates.has(text(run.state, "UNKNOWN").toUpperCase())) {
        await refresh();
        return;
      }
      if (Date.now() - startedAt > 120000) {
        setRefreshFeedback("运行仍在处理中 · 页面停止轮询，未创建新的运行", "warning");
        return;
      }
      activePollTimer = window.setTimeout(poll, 800);
    } catch (error) {
      setRefreshFeedback("运行状态暂时无法读取 · 未创建新的运行", "warning");
    }
  };
  activePollTimer = window.setTimeout(poll, 350);
}

async function startScenario(scenarioId, button) {
  if (!scenarioCatalog.has(scenarioId) || currentStatus?.active_run_id) return;
  let started = false;
  button.disabled = true;
  button.setAttribute("aria-busy", "true");
  button.textContent = "正在创建运行…";
  setRefreshFeedback("正在提交固定场景，未发送自定义请求…", "neutral");
  try {
    const response = await fetch("/api/runs", {
      method: "POST",
      headers: { Accept: "application/json", "Content-Type": "application/json" },
      body: JSON.stringify({ scenario_id: scenarioId })
    });
    const payload = await response.json().catch(() => ({}));
    if (!response.ok) {
      const message = response.status === 409 ? "已有活动运行，请等待它形成终态。" : text(payload.message, `创建运行失败（HTTP ${response.status}）。`);
      throw new Error(message);
    }
    const run = payload.run ?? payload;
    started = true;
    currentStatus = { ...(currentStatus ?? {}), active_run_id: run.run_id };
    renderScenarios([...scenarioCatalog.values()]);
    openRunDetails(run);
    setRefreshFeedback("运行已排队 · 正在读取同一 run 的状态…", "success");
    pollRun(run.run_id);
  } catch (error) {
    setRefreshFeedback(error instanceof Error ? error.message : "创建运行失败。", "error");
  } finally {
    button.removeAttribute("aria-busy");
    button.textContent = "运行此场景";
    if (!started && !currentStatus?.active_run_id) button.disabled = false;
  }
}

function renderFailure(error) {
  const pill = byId("service-pill");
  pill.className = "pill error";
  pill.textContent = "本机服务连接失败";
  const banner = byId("gate-banner");
  banner.className = "gate-banner error";
  banner.querySelector(".gate-title").textContent = "暂时无法获取最新数据";
  setText("gate-message", "请确认本机服务仍在运行，然后再次刷新页面。");
  setRefreshFeedback(`获取失败 · ${error instanceof Error ? error.message : String(error)}`, "error");
}

async function refresh() {
  const button = byId("refresh-button");
  button.disabled = true;
  button.setAttribute("aria-busy", "true");
  button.textContent = "获取中…";
  setRefreshFeedback("正在获取最新状态和检查结果…", "neutral");
  try {
    const [status, scenarios, history] = await Promise.all([
      getJson(endpoints.status),
      getJson(endpoints.scenarios),
      getJson(endpoints.runs)
    ]);
    renderStatus(status);
    renderScenarios(scenarios);
    const runs = renderRuns(history);
    populateHistoryScenarioFilter();
    renderScenarios(scenarios);
    const time = new Date().toLocaleTimeString("zh-CN", { hour12: false });
    byId("last-updated").textContent = `更新时间 ${time}`;
    const latest = runs[0];
    const fingerprint = latest
      ? `${text(latest.run_id)}|${text(latest.state)}|${text(latest.final_commit_id)}`
      : "NO_RESULTS";
    const hadPreviousResult = lastResultFingerprint !== null;
    const resultChanged = hadPreviousResult && lastResultFingerprint !== fingerprint;
    lastResultFingerprint = fingerprint;
    if (runs.length === 0) {
      setRefreshFeedback(`${hadPreviousResult ? "当前已是最新数据" : "已获取最新数据"} · ${time}`, "success");
    } else {
      const steps = Array.isArray(latest.steps) ? latest.steps : [];
      const passedCount = steps.filter((step) => step.state === "PASSED").length;
      const tone = latest.state === "PASSED" ? "success" : "warning";
      const prefix = !hadPreviousResult ? "已加载最近结果" : resultChanged ? "发现新的检查结果" : "当前已是最新结果";
      setRefreshFeedback(`${prefix} · ${passedCount}/${steps.length} 项通过 · ${time}`, tone);
    }
  } catch (error) {
    renderFailure(error);
  } finally {
    button.disabled = false;
    button.removeAttribute("aria-busy");
    button.textContent = "获取最新结果";
  }
}

function setupHistoryFilters() {
  for (const id of ["history-scenario-filter", "history-state-filter", "history-run-search"]) {
    byId(id)?.addEventListener("input", refreshHistoryTable);
    byId(id)?.addEventListener("change", refreshHistoryTable);
  }
  byId("clear-history-filters")?.addEventListener("click", () => {
    byId("history-scenario-filter").value = "ALL";
    byId("history-state-filter").value = "ALL";
    byId("history-run-search").value = "";
    refreshHistoryTable();
  });
  for (const id of ["close-run-detail", "close-run-detail-bottom"]) byId(id)?.addEventListener("click", () => byId("run-detail-dialog")?.close());
  byId("run-detail-dialog")?.addEventListener("close", stopRunPolling);
}

setupHistoryFilters();
byId("refresh-button").addEventListener("click", refresh);
refresh();
