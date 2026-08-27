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
  CANCELLED: "已停止",
  INTERRUPTED: "异常中断"
};

const stepTitles = {
  "F2-01": "正式入口页",
  "F2-02": "Floating 页面",
  "F2-03": "Executor 2.0.3 下载页",
  "F2-04": "固定安装包响应元数据",
  "F2-05": "未知版本拒绝",
  "F2-06": "未知文件拒绝",
  "F2-07": "下载页方法拒绝",
  "F2-08": "安装包方法拒绝",
  "F2-09": "Agent Runtime 状态",
  "F2-10": "系统连通性",
  "F2-11": "未知 endpoint 安全失败",
  "F2-12": "非法 JSON 安全失败",
  "E2-01": "Executor 与 Revit 状态",
  "E2-02": "在线 Command Registry",
  "C2-01": "Command 列表",
  "C2-02": "固定 Command schema",
  "C2-03": "固定只读 Command 执行",
  "S1-01": "SSE OPTIONS",
  "S1-02": "SSE 空请求",
  "S1-03": "SSE 非法 JSON"
};

const assertionLabels = {
  http_200: "服务返回 HTTP 200",
  http_204: "服务返回 HTTP 204",
  http_200_or_400: "服务按约定返回 HTTP 200 或 400",
  http_400: "服务返回 HTTP 400",
  http_404: "未知资源或操作返回 HTTP 404",
  http_405: "不允许的方法返回 HTTP 405",
  content_type_html: "返回有效网页内容",
  content_type_executable: "安装包类型正确",
  content_type_sse: "返回 SSE 事件流",
  body_non_empty: "页面内容不为空",
  error_page_heuristic_clear: "未识别为错误页面",
  revit_2019_present: "下载页说明 Revit 2019",
  executor_2_0_3_present: "下载页说明 Executor 2.0.3",
  setup_filename_present: "下载页包含固定安装包文件名",
  response_size_non_zero: "安装包大小有效",
  content_disposition_attachment: "安装包使用 attachment 响应",
  filename_expected: "安装包文件名正确",
  x_content_type_options_nosniff: "响应禁止类型嗅探",
  referrer_policy_no_referrer: "响应不发送 referrer",
  cache_control_immutable: "固定版本使用 immutable 缓存",
  runtime_status_present: "Agent Runtime 状态存在",
  active_agents_non_negative_integer: "活动 Agent 数量有效",
  sensitive_fields_empty: "响应不包含秘密值",
  ok_true: "请求结果成功",
  endpoint_system_ping: "系统连通性入口正确",
  status_ok: "连通性结果正常",
  ok_false_or_absent: "未知操作未被误判为成功",
  unknown_endpoint_error: "正确识别未知操作",
  invalid_json_error: "正确识别非法 JSON",
  error_sanitized: "错误信息已脱敏",
  software_revit: "软件列表包含 Revit",
  executors_array_non_empty: "Executor 列表不为空",
  revit_version_expected: "Revit 版本为 2019",
  executor_version_expected: "Executor 版本为 2.0.3",
  executor_online: "Executor 在线",
  last_seen_at_valid: "最后连接时间有效",
  commands_version_positive: "Command 版本号有效",
  total_positive: "Registry 总数大于零",
  commands_array_non_empty: "Command 列表不为空",
  online_revit_command_present: "存在在线 Revit Command",
  online_descriptors_complete: "Command 描述字段完整",
  fixed_readonly_command_online: "固定只读 Command 在线",
  fixed_readonly_command_registered: "固定只读 Command 已登记",
  fixed_readonly_command_non_destructive: "固定只读 Command 标记为非破坏性",
  endpoint_command_list: "Command 列表入口正确",
  commands_have_id_and_name: "Command 包含 ID 和名称",
  fixed_readonly_command_listed: "Command 列表包含固定只读 Command",
  endpoint_command_schema: "Command schema 入口正确",
  command_available: "固定只读 Command 可用",
  input_schema_object: "输入 schema 是对象",
  output_schema_object: "输出 schema 是对象",
  request_id_present: "返回 request_id",
  status_completed: "返回 completed 终态",
  result_structured_object: "结果是结构化对象",
  object_object_absent: "未出现 Object Object 渲染错误",
  validation_error: "返回 validation 错误",
  error_event: "返回错误事件",
  terminal_event: "返回终止事件",
  json_object: "响应是可解析的 JSON 对象"
};

const blockedReasonLabels = {
  BLACKBOX_NOT_ENABLED: "目标访问开关未开启",
  TARGET_URL_NOT_ALLOWED: "目标地址不在批准范围内",
  TEST_DEVICE_ID_NOT_CONFIGURED: "专用测试设备身份未配置",
  TEST_DEVICE_ID_INVALID: "专用测试设备身份格式无效",
  EXECUTOR_OBSERVATION_NOT_ENABLED: "Executor 只读观察未授权",
  COMMAND_TESTS_NOT_ENABLED: "固定只读 Command 测试未授权",
  SSE_NEGATIVE_TESTS_NOT_ENABLED: "SSE 安全负例未授权",
  PRECONDITION_NOT_PASSED: "前置检查未通过，后续请求未发送",
  RUN_ALREADY_ACTIVE: "已有一项检查正在运行"
};

const diagnosticStates = new Set(["FAILED", "ERROR"]);
const pendingStates = new Set(["RUNNING", "PENDING"]);

const byId = (id) => document.getElementById(id);
const text = (value, fallback = "—") => value === null || value === undefined || value === "" ? fallback : String(value);
let lastResultFingerprint = null;
const hasRendered = { status: false, scenarios: false, runs: false };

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

function setRefreshFeedback(message, tone = "neutral") {
  const feedback = byId("refresh-feedback");
  feedback.className = `refresh-feedback ${tone}`;
  feedback.textContent = message;
}

function stateValue(value) {
  return text(value, "UNKNOWN").toUpperCase();
}

function targetAccessLabel(run) {
  if (run.target_accessed) return "已访问";
  const state = stateValue(run.state);
  if (state === "BLOCKED" || run.observed_code === "BLACKBOX_NOT_ENABLED") return "未访问 · 门禁阻断";
  if (state === "ERROR" || run.error_code) return "未访问 · 执行异常";
  return "未访问";
}

function blockedReasonText(code) {
  return blockedReasonLabels[text(code)] ?? "当前授权条件不完整";
}

function renderStatus(status) {
  const ready = status.state === "READY" && status.service === "online";
  const pill = byId("service-pill");
  pill.className = `pill ${ready ? "ok" : "error"}`;
  pill.textContent = ready ? "本机服务正常" : "本机服务异常";

  setText("runner-state", ready ? "正常" : "异常");
  setText("service-state", ready ? "页面数据连接正常" : "暂时无法读取服务状态");
  setText("target-access", status.target_access_enabled ? "已放行" : "受阻");
  setText("target-config", status.target_service_configured ? "批准目标已配置" : "批准目标尚未配置");
  setText("active-run", status.active_run_id ? "检查中" : "无");
  setText("active-run-note", status.active_run_id ? "有一项检查正在运行" : "当前没有活动检查");

  const banner = byId("gate-banner");
  const title = banner.querySelector(".gate-title");
  if (status.target_access_enabled) {
    banner.className = "gate-banner safe";
    title.textContent = "测试环境已就绪";
    setText("gate-message", status.active_run_id ? "当前有一项检查正在进行。" : "目标访问已开启，当前没有活动检查。");
  } else {
    banner.className = "gate-banner enabled";
    title.textContent = "测试环境暂未就绪";
    setText("gate-message", `${blockedReasonText(status.target_access_blocked_reason)}；本机状态与历史记录仍可读取。`);
  }
  hasRendered.status = true;
}

function renderScenarios(scenarios) {
  const container = byId("scenario-list");
  if (!Array.isArray(scenarios) || scenarios.length === 0) {
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "当前没有可用的检查方案。";
    container.replaceChildren(empty);
    hasRendered.scenarios = true;
    return;
  }

  container.replaceChildren(...scenarios.map((scenario) => {
    const card = document.createElement("article");
    card.className = "scenario-card";
    const top = document.createElement("div");
    top.className = "scenario-top";
    const titleGroup = document.createElement("div");
    const title = document.createElement("h3");
    title.textContent = text(scenario.title, "固定接口场景");
    title.title = text(scenario.id, "");
    const summary = document.createElement("p");
    summary.className = "scenario-id";
    summary.textContent = `${text(scenario.short, "当前自动化检查")} · 共 ${Array.isArray(scenario.case_ids) ? scenario.case_ids.length : 0} 项`;
    titleGroup.append(title, summary);
    top.append(titleGroup, badge(scenario.enabled ? "READY" : "BLOCKED"));

    const description = document.createElement("p");
    description.className = "scenario-description";
    description.textContent = text(scenario.description, "当前没有可显示的检查说明。");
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

    if (!scenario.enabled) {
      const reason = document.createElement("p");
      reason.className = "scenario-reason";
      reason.textContent = blockedReasonText(scenario.blocked_reason);
      card.append(reason);
    }
    return card;
  }));
  hasRendered.scenarios = true;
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
  const state = stateValue(step.state);
  const details = document.createElement("details");
  details.className = `step-item state-${state.toLowerCase()}`;
  details.open = diagnosticStates.has(state);

  const summary = document.createElement("summary");
  const identity = document.createElement("div");
  identity.className = "step-identity";
  const title = document.createElement("strong");
  title.textContent = `${text(step.case_id)} · ${stepTitles[step.case_id] ?? "检查项"}`;
  const meta = document.createElement("span");
  const statusPart = step.http_status ? `HTTP ${step.http_status}` : stateLabels[state] ?? "状态未知";
  const assertionPart = assertions.length ? `${passedAssertions}/${assertions.length} 项符合` : "暂无断言结果";
  meta.textContent = `${statusPart} · ${assertionPart} · ${formatDuration(step.duration_ms)}`;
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

function latestRunCopy(run, steps, passedCount, attentionCount) {
  const state = stateValue(run.state);
  if (state === "PASSED") return { title: "本场景全部步骤通过", message: `已完成 ${steps.length} 项自动化检查；该结果不代表完整切流通过。` };
  if (state === "FAILED") return { title: `${attentionCount} 项需要关注`, message: `已完成 ${steps.length} 项检查，其中 ${passedCount} 项通过，${attentionCount} 项未通过。` };
  if (state === "BLOCKED") return { title: "检查未执行", message: text(run.message, "当前授权条件不完整，未访问目标服务。") };
  if (state === "INCONCLUSIVE") return { title: "结果待确认", message: text(run.message, "现有证据不足以形成最终结论。") };
  if (state === "ERROR") return { title: "检查出现异常", message: text(run.error_message, text(run.message, "检查未能正常完成。")) };
  if (state === "CANCELLED") return { title: "检查已停止", message: text(run.message, "检查在完成前已停止。") };
  if (state === "INTERRUPTED") return { title: "检查异常中断", message: text(run.message, "进程退出导致检查中断，系统没有补跑或自动重试。") };
  if (pendingStates.has(state)) return { title: state === "RUNNING" ? "检查正在进行" : "检查等待开始", message: text(run.message, "结果尚未形成。") };
  return { title: "状态待确认", message: text(run.message, "当前结果状态无法识别。") };
}

function latestRunFeedback(run, steps, passedCount, attentionCount) {
  const state = stateValue(run.state);
  if (state === "PASSED") return `${passedCount}/${steps.length} 项通过`;
  if (state === "FAILED") return `${attentionCount} 项需要关注 · ${passedCount}/${steps.length} 项通过`;
  return latestRunCopy(run, steps, passedCount, attentionCount).title;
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
    setText("latest-target-accessed", "未访问");
    setText("latest-duration", "—");
    setText("overview-latest", "暂无");
    setText("overview-latest-note", "还没有检查记录");
    badgeContainer.replaceChildren();
    const empty = document.createElement("div");
    empty.className = "empty-state";
    empty.textContent = "暂无结果";
    byId("step-results").replaceChildren(empty);
    byId("latest-run-json").href = "/api/runs";
    return;
  }

  const run = runs[0];
  const steps = Array.isArray(run.steps) ? run.steps : [];
  const passedCount = steps.filter((step) => step.state === "PASSED").length;
  const attentionCount = steps.filter((step) => diagnosticStates.has(stateValue(step.state))).length;
  const copy = latestRunCopy(run, steps, passedCount, attentionCount);
  panel.className = `result-panel state-${text(run.state, "UNKNOWN").toLowerCase()}`;
  setText("latest-run-title", copy.title);
  setText("latest-run-id", `检查编号 ${text(run.run_id)}`);
  setText("latest-run-message", copy.message);
  setText("latest-passed-count", `${passedCount}/${steps.length}`);
  setText("latest-failed-count", attentionCount);
  setText("latest-target-accessed", targetAccessLabel(run));
  setText("latest-duration", formatDuration(run.duration_ms));
  setText("overview-latest", steps.length ? `${passedCount}/${steps.length}` : stateLabels[stateValue(run.state)] ?? "待确认");
  setText("overview-latest-note", copy.title);
  badgeContainer.replaceChildren(badge(run.state));
  byId("step-results").replaceChildren(...steps.map(createStepItem));
  byId("latest-run-json").href = `/api/runs/${encodeURIComponent(run.run_id)}`;
}

function renderRuns(history) {
  const runs = sortedRuns(history);
  const warnings = Array.isArray(history?.warnings) ? history.warnings : [];
  renderLatestRun(runs);
  const body = byId("run-list");

  if (runs.length === 0) {
    const row = document.createElement("tr");
    const cell = document.createElement("td");
    cell.colSpan = 5;
    cell.className = "empty-cell";
    cell.textContent = "暂无检查历史。";
    row.append(cell);
    body.replaceChildren(row);
  } else {
    body.replaceChildren(...runs.map((run) => {
      const steps = Array.isArray(run.steps) ? run.steps : [];
      const passedCount = steps.filter((step) => step.state === "PASSED").length;
      const row = document.createElement("tr");
      const stateCell = document.createElement("td");
      stateCell.append(badge(run.state));
      const idCell = document.createElement("td");
      const link = document.createElement("a");
      link.className = "run-link";
      link.href = `/api/runs/${encodeURIComponent(run.run_id)}`;
      link.target = "_blank";
      link.rel = "noreferrer";
      const runId = text(run.run_id);
      link.textContent = runId.length > 16 ? `${runId.slice(0, 8)}…${runId.slice(-4)}` : runId;
      link.title = runId;
      link.setAttribute("aria-label", `查看检查 ${runId}`);
      idCell.append(link);
      const scoreCell = document.createElement("td");
      scoreCell.textContent = steps.length ? `${passedCount}/${steps.length}` : "—";
      const dateCell = document.createElement("td");
      dateCell.textContent = formatDate(run.started_at_utc);
      const targetCell = document.createElement("td");
      targetCell.textContent = targetAccessLabel(run);
      row.append(stateCell, idCell, scoreCell, dateCell, targetCell);
      return row;
    }));
  }

  const warning = byId("history-warning");
  warning.hidden = warnings.length === 0;
  warning.textContent = warnings.length ? `有 ${warnings.length} 条历史记录需要检查数据完整性。` : "";
  hasRendered.runs = true;
  return runs;
}

function renderScenarioFailure() {
  if (hasRendered.scenarios) return;
  const message = document.createElement("div");
  message.className = "error-state";
  message.textContent = "暂时无法读取检查范围。";
  byId("scenario-list").replaceChildren(message);
}

function renderRunsFailure() {
  if (hasRendered.runs) return;
  const panel = byId("latest-run-panel");
  panel.className = "result-panel state-error";
  setText("latest-run-title", "暂时无法读取最近结果");
  setText("latest-run-message", "本机服务恢复后可重新获取结果。");
  byId("step-results").replaceChildren();
  const row = document.createElement("tr");
  const cell = document.createElement("td");
  cell.colSpan = 5;
  cell.className = "error-cell";
  cell.textContent = "暂时无法读取检查历史。";
  row.append(cell);
  byId("run-list").replaceChildren(row);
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
  setRefreshFeedback("正在获取最新状态和检查结果…", "neutral");
  const results = await Promise.allSettled([
      getJson(endpoints.status),
      getJson(endpoints.scenarios),
      getJson(endpoints.runs)
  ]);
  const [statusResult, scenariosResult, historyResult] = results;
  const failures = results.filter((result) => result.status === "rejected");
  let runs = null;
  if (statusResult.status === "fulfilled") renderStatus(statusResult.value);
  else if (!hasRendered.status) renderFailure(statusResult.reason);
  if (scenariosResult.status === "fulfilled") renderScenarios(scenariosResult.value);
  else renderScenarioFailure();
  if (historyResult.status === "fulfilled") runs = renderRuns(historyResult.value);
  else renderRunsFailure();

  try {
    const time = new Date().toLocaleTimeString("zh-CN", { hour12: false });
    byId("last-updated").textContent = failures.length ? `部分更新 ${time}` : `更新时间 ${time}`;
    if (failures.length > 0) {
      setRefreshFeedback(`部分数据未更新 · 已保留可用结果 · ${time}`, "warning");
      return;
    }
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
      const attentionCount = steps.filter((step) => diagnosticStates.has(stateValue(step.state))).length;
      const tone = stateValue(latest.state) === "PASSED" ? "success" : "warning";
      const prefix = !hadPreviousResult ? "已加载最近结果" : resultChanged ? "发现新的检查结果" : "当前已是最新结果";
      setRefreshFeedback(`${prefix} · ${latestRunFeedback(latest, steps, passedCount, attentionCount)} · ${time}`, tone);
    }
  } catch (error) {
    renderFailure(error);
  } finally {
    button.disabled = false;
    button.removeAttribute("aria-busy");
  }
}

byId("refresh-button").addEventListener("click", refresh);
refresh();
