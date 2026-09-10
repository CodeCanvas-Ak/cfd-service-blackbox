import { test, expect } from "@playwright/test";

test.beforeEach(async ({ page }) => {
  await page.route("**/api/auth-monitor/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schema_version: 1, monitor_name: "Copilot for Design 认证与固定文字 AI 监测", result: "Not configured", observed_at_utc: null, target_accessed: false, profile_configured: false, session_state: "NOT_CHECKED", surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false }, identity: { authenticated: false, account_present: false, device_present: false }, ai: { request_sent: false, sse_started: false, terminal_received: false, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: false }, failure_stage: null, redacted_summary: "尚无可验证的认证监测脱敏摘要。" }) }));
  await page.route("**/api/schedules", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedules: [] }) }));
  await page.route("**/api/schedules/automated-suite-v1/occurrences?limit=20", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ occurrences: [] }) }));
  await page.route("**/api/acceptance-batches", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ batches: [] }) }));
});

test("dashboard renders only mocked same-origin data", async ({ page }) => {
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: false, target_service_configured: false, target_access_blocked_reason: "BLACKBOX_NOT_ENABLED" }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: "service.blackbox.foundation.v3", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-01"], title: "Foundation", description: "固定场景", case_ids: ["F3-01"], enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" }]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "质量总览" })).toBeVisible();
  await expect(page.getByText("完整切流仍需人工实操与协议验收")).toHaveCount(0);
  await expect(page.getByText("本机服务在线，目标访问仍受授权门控制")).toBeVisible();
  const authTrack = page.getByRole("article", { name: "浏览器认证轨道" });
  await expect(authTrack.getByText("尚未启用认证监测")).toBeVisible();
  await expect(authTrack.getByText("无需用户输入 Provider / Model / API key")).toContainText("未检查");
  await expect(authTrack.locator("input")).toHaveCount(0);
  await expect(page.locator("#scenarios h2")).toBeHidden();
  await page.getByRole("link", { name: "检查场景" }).click();
  await expect(page).toHaveURL(/#scenarios$/);
  await expect(page.getByRole("heading", { name: "基础连接检查" })).toBeVisible();
  await expect(page.getByText("检查服务入口、运行状态和基础通信是否正常。")).toBeVisible();
  await expect(page.getByText("当前不可运行")).toBeDisabled();
});

test("running a scenario opens the detail modal in the viewport", async ({ page }) => {
  const run = {
    run_id: "run-desktop-modal",
    scenario_id: "service.blackbox.foundation.v3",
    state: "RUNNING",
    started_at_utc: "2026-08-21T07:00:00Z",
    target_accessed: false,
    steps: [{ step_id: "F3-01", state: "RUNNING", message: "正在检查" }],
  };
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: run.scenario_id, contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-01"], title: "Foundation", description: "固定场景", case_ids: ["F3-01"], enabled: true }]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.request().method() === "POST"
    ? route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(run) })
    : route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));

  await page.goto("/");
  await page.getByRole("link", { name: "检查场景" }).click();
  const createResponse = page.waitForResponse((response) => response.url().endsWith("/api/runs") && response.request().method() === "POST");
  await page.getByRole("button", { name: "运行此场景" }).click();
  expect((await createResponse).status()).toBe(202);
  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole("heading", { name: "检查中 · 运行详情" })).toBeVisible();
  await expect(dialog.getByText("步骤断言")).toBeVisible();
  await expect(dialog.getByRole("button", { name: "关闭运行详情" })).toBeFocused();
  const box = await dialog.boundingBox();
  expect(box).not.toBeNull();
  expect(box!.y).toBeGreaterThanOrEqual(0);
  expect(box!.y + box!.height).toBeLessThanOrEqual(720);
  await expect(page.locator("dialog")).toHaveAttribute("open", "");
  await dialog.getByRole("button", { name: "关闭", exact: true }).click();
  await expect(dialog).toBeHidden();
});

test("creating one scenario visibly blocks other run actions", async ({ page }) => {
  const run = { run_id: "run-scope", scenario_id: "scenario.one", state: "RUNNING", started_at_utc: "2026-08-21T07:00:00Z", target_accessed: false, steps: [] };
  let releasePost!: () => void;
  const postReleased = new Promise<void>((resolve) => { releasePost = resolve; });
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: "scenario.one", title: "场景一", enabled: true }, { id: "scenario.two", title: "场景二", enabled: true }]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, async (route) => {
    if (route.request().method() === "POST") {
      await postReleased;
      await route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(run) });
      return;
    }
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });
  await page.goto("/");
  await page.getByRole("link", { name: "检查场景" }).click();
  const scenarioButtons = page.locator(".scenario-run-button");
  await scenarioButtons.nth(0).click();
  await expect(scenarioButtons.nth(1)).toBeDisabled();
  await expect(scenarioButtons.nth(1)).toHaveText("等待运行创建");
  releasePost();
  await expect(page.getByRole("dialog")).toBeVisible();
});

test("scenario cards keep the newest run for the same scenario", async ({ page }) => {
  const newest = { run_id: "new-run", scenario_id: "scenario.same", state: "RUNNING", started_at_utc: "2026-08-21T08:00:00Z", target_accessed: false, steps: [] };
  const older = { run_id: "old-run", scenario_id: "scenario.same", state: "FAILED", started_at_utc: "2026-08-20T08:00:00Z", target_accessed: false, steps: [] };
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: newest.run_id, target_access_enabled: true, target_service_configured: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: newest.scenario_id, title: "同一场景", enabled: true }]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [newest, older], warnings: [] }) }));
  await page.route(`**/api/runs/${newest.run_id}`, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(newest) }));
  await page.goto("/");
  await page.getByRole("link", { name: "检查场景" }).click();
  const card = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "同一场景" }) });
  await expect(card.getByText("最近运行：检查中")).toBeVisible();
  await expect(card.getByRole("button", { name: "查看当前检查" })).toBeVisible();
});

test("regression comparison uses terminal runs from the same scenario", async ({ page }) => {
  const scenario = { id: "scenario.compare", title: "可比较场景", enabled: true };
  const evidence = { result_path: "/result.json", events_path: "/events.jsonl", final_commit_path: "/final.commit" };
  const latest = { run_id: "compare-latest", scenario_id: scenario.id, state: "FAILED", started_at_utc: "2026-08-26T02:00:00Z", duration_ms: 1500, final_commit_id: "commit-latest", evidence_integrity: "VERIFIED", evidence, steps: [{ case_id: "F3-P001-LANDING", state: "FAILED", message: "本轮退化" }] };
  const baseline = { run_id: "compare-baseline", scenario_id: scenario.id, state: "PASSED", started_at_utc: "2026-08-25T02:00:00Z", duration_ms: 900, final_commit_id: "commit-baseline", evidence_integrity: "VERIFIED", evidence, steps: [{ case_id: "F3-P001-LANDING", state: "PASSED" }] };
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([scenario]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [latest, baseline], warnings: [] }) }));

  await page.goto("/");
  await page.getByRole("link", { name: "回归对比" }).click();
  await expect(page.getByRole("heading", { name: "回归趋势与基线对比" })).toBeVisible();
  await expect(page.getByLabel("对比基线")).toHaveValue(baseline.run_id);
  const comparisonTable = page.getByRole("table", { name: "两次运行的检查项状态差异" });
  await expect(comparisonTable.getByRole("row", { name: /正式入口访问/ })).toContainText("新增异常");
  await expect(comparisonTable.getByText("F3-P001-LANDING")).toHaveCount(0);
});

test("the frozen suite stays visible but cannot start without an authenticated browser session", async ({ page }) => {
  const foundationCaseIds = Array.from({ length: 4 }, (_, index) => `F3-${index + 1}`);
  const compatibilityCaseIds = Array.from({ length: 5 }, (_, index) => `F3-COMPAT-${index + 1}`);
  const releaseCaseIds = Array.from({ length: 34 }, (_, index) => `R1-${index + 1}`);
  const executorCaseIds = ["E3-P010-STATUS", "E3-P011-REGISTRY"];
  const childScenarios = [
    { id: "service.blackbox.foundation.v3", title: "Foundation", case_ids: foundationCaseIds },
    { id: "service.blackbox.release-contract.v1", title: "发布契约", case_ids: releaseCaseIds },
    { id: "service.blackbox.executor-readonly.v3", title: "Executor", case_ids: executorCaseIds },
    { id: "service.blackbox.command-readonly.v3", title: "Command", case_ids: [...executorCaseIds, "C3-P012-EXECUTE"] },
  ];
  const caseIds = [...foundationCaseIds, ...compatibilityCaseIds, ...releaseCaseIds, ...childScenarios[3].case_ids];
  const suite = { id: "service.blackbox.acceptance-suite.v2", contract_id: "revit-executor-formal-2.0.6", requirement_ids: ["P0-01", "P0-12"], title: "正式服务器主线验收批次", is_suite: true, included_scenario_ids: childScenarios.map((item) => item.id), case_ids: caseIds, enabled: false, execution_surface: "AUTHENTICATED_BROWSER", requires_authenticated_browser_session: true, blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED" };
  let runPosts = 0;
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true, readonly_access_enabled: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([suite, ...childScenarios]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => {
    if (route.request().method() === "POST") {
      runPosts += 1;
      return route.fulfill({ status: 500 });
    }
    return route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });

  await page.goto("/");
  await page.getByRole("link", { name: "检查场景" }).click();
  await expect(page.locator(".suite-track-count")).toHaveText(["0/9", "0/34", "0/2", "0/1"]);
  const suitePanel = page.getByRole("article", { name: "完整自动检查" });
  await expect(suitePanel.getByText("基础连接检查")).toBeVisible();
  await expect(suitePanel.getByText("安装与更新检查")).toBeVisible();
  await expect(suitePanel.getByText("Revit 客户端连接检查")).toBeVisible();
  await expect(suitePanel.getByText("Revit 信息读取检查")).toBeVisible();
  await expect(page.getByText("此受保护场景必须转到持久浏览器 SSO/Django Session 轨道，本机无状态 Runner 不会发送请求。")).toBeVisible();
  await expect(page.getByRole("button", { name: "完整检查当前不可运行" })).toBeDisabled();
  expect(runPosts).toBe(0);
});

test("the protected suite becomes actionable when the auth monitor confirms the SSO session", async ({ page }) => {
  const suiteId = "service.blackbox.acceptance-suite.v2";
  const suite = { id: suiteId, title: "正式服务器主线验收批次", is_suite: true, case_ids: ["F3-01"], enabled: false, execution_surface: "AUTHENTICATED_BROWSER", requires_authenticated_browser_session: true, blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED" };
  const run = { run_id: "auth-suite-run", scenario_id: suiteId, state: "RUNNING", started_at_utc: "2026-09-10T05:00:00Z", steps: [] };
  await page.route("**/api/auth-monitor/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schema_version: 1, monitor_name: "Copilot for Design 认证与固定文字 AI 监测", result: "Fail", observed_at_utc: "2026-09-10T05:00:00Z", target_accessed: true, profile_configured: true, session_state: "AUTHENTICATED", surface: { unauthenticated_gate_checked: true, unauthenticated_gate_passed: true, authenticated_floating_checked: true, authenticated_floating_visible: false }, identity: { authenticated: true, account_present: true, device_present: true }, ai: { request_sent: false, sse_started: false, terminal_received: false, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: false }, failure_stage: "Floating 主界面（专项提示）", redacted_summary: "SSO Session 已认证。" }) }));
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true, readonly_access_enabled: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([suite]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.request().method() === "POST"
    ? route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(run) })
    : route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));

  await page.goto("/#scenarios");
  const button = page.getByRole("button", { name: "运行全部 1 项检查" });
  await expect(button).toBeEnabled();
  await button.click();
  await expect(page.getByRole("dialog")).toContainText("auth-suite-run");
});

test("terminal results remain reachable from both scenario cards", async ({ page }) => {
  const scenarios = [
    { id: "scenario.foundation", title: "Foundation", enabled: true },
    { id: "scenario.executor", title: "Executor", enabled: true },
  ];
  const runs = [
    { run_id: "run-executor", scenario_id: scenarios[1].id, state: "FAILED", started_at_utc: "2026-08-25T04:01:00Z", target_accessed: true, steps: [] },
    { run_id: "run-foundation", scenario_id: scenarios[0].id, state: "FAILED", started_at_utc: "2026-08-25T04:00:00Z", target_accessed: true, steps: [] },
  ];
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(scenarios) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs, warnings: [] }) }));

  await page.goto("/");
  await page.getByRole("link", { name: "检查场景" }).click();
  const foundationCard = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "Foundation" }) });
  const executorCard = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "Executor" }) });
  await expect(foundationCard.getByRole("button", { name: "查看最近结果" })).toBeVisible();
  await expect(executorCard.getByRole("button", { name: "查看最近结果" })).toBeVisible();

  await foundationCard.getByRole("button", { name: "查看最近结果" }).click();
  await expect(page.getByRole("dialog")).toContainText("run-foundation");
});

test("scheduled complete suite is configured once, discovered in the background, and opened", async ({ page }) => {
  const suiteId = "service.blackbox.acceptance-suite.v2";
  const scheduledRun = { run_id: "scheduled-suite-run", scenario_id: suiteId, state: "RUNNING", started_at_utc: "2026-09-02T02:00:02Z", target_accessed: true, steps: [] };
  let schedule = {
    contract_id: "revit-executor-formal-2.0.6",
    legacy: false,
    read_only: false,
    schedule_id: "automated-suite-v1",
    plan_id: "automated-suite.v1",
    scenario_ids: [suiteId],
    scenario_id: suiteId,
    allowed_scenario_ids: [suiteId],
    enabled: false,
    state: "DISABLED",
    cadence: "WEEKDAYS",
    timezone: "Asia/Shanghai",
    time_local: "10:00",
    window_start_local: "09:00",
    window_end_local: "18:00",
    weekdays: [1, 2, 3, 4, 5],
    retry_count: 0,
    stop_on_non_passed: true,
    authorization_configured: false,
    unavailable_reason: "SCHEDULE_DISABLED",
    last_trigger: null,
  };
  let savedBody: unknown;
  let runPosts = 0;
  let backgroundRunVisible = false;
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: backgroundRunVisible ? scheduledRun.run_id : null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: suiteId, title: "完整自动检查", is_suite: true, case_ids: Array.from({ length: 43 }, (_, index) => `case-${index + 1}`), enabled: true }]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => {
    if (route.request().method() === "POST") runPosts += 1;
    return route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });
  await page.route(`**/api/runs/${scheduledRun.run_id}`, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(scheduledRun) }));
  await page.route("**/api/schedules", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedules: [schedule] }) }));
  await page.route("**/api/schedules/automated-suite-v1", async (route) => {
    savedBody = route.request().postDataJSON();
    schedule = { ...schedule, enabled: true, state: "READY", cadence: "HOURLY_WEEKDAYS", time_local: "09:00", authorization_configured: true, authorization_valid_from_utc: "2026-09-02T01:00:00Z", authorization_valid_until_utc: "2026-09-05T01:00:00Z", next_scheduled_for_utc: "2026-09-02T02:00:00Z", next_scheduled_for_local: "2026-09-02T10:00:00+08:00", unavailable_reason: null };
    backgroundRunVisible = true;
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedule }) });
  });
  await page.route("**/api/schedules/automated-suite-v1/occurrences?limit=20", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ occurrences: backgroundRunVisible ? [{ scheduled_for_utc: "2026-09-02T02:00:00Z", scheduled_for_local: "2026-09-02T10:00:00+08:00", recorded_at_utc: "2026-09-02T02:00:02Z", status: "STARTED", run_id: scheduledRun.run_id }] : [] }) }));

  await page.goto("/");
  await page.getByRole("link", { name: "定时计划" }).click();
  await expect(page.getByRole("heading", { name: "完整自动检查定时运行" })).toBeVisible();
  await expect(page.getByText("冻结 46 项兼容检查 · 一个 run_id")).toBeVisible();
  await page.getByRole("button", { name: "配置计划" }).click();
  await page.getByLabel(/工作日每小时/).check();
  await page.getByLabel("起始时间 · 北京时间").fill("09:00");
  await page.getByRole("checkbox", { name: /启用完整自动检查定时运行/ }).check();
  await page.getByLabel("授权引用").fill("schedule-secret-reference");
  await page.getByLabel("授权开始 · 北京时间").fill("2026-09-02T09:00");
  await page.getByLabel("授权到期 · 北京时间").fill("2026-09-05T09:00");
  await page.getByRole("button", { name: "保存计划" }).click();

  await expect(page.getByText("计划已保存，未立即运行。")).toBeVisible();
  expect(savedBody).toEqual({ enabled: true, cadence: "HOURLY_WEEKDAYS", time_local: "09:00", authorization: { authorization_reference: "schedule-secret-reference", authorized_from_utc: "2026-09-02T01:00:00.000Z", authorized_until_utc: "2026-09-05T01:00:00.000Z" } });
  await expect(page.getByLabel("授权引用")).toHaveCount(0);
  expect(runPosts).toBe(0);
  await expect(page.getByRole("button", { name: "查看运行结果" })).toBeVisible({ timeout: 15_000 });
  await page.getByRole("button", { name: "查看运行结果" }).click();
  await expect(page.getByRole("dialog")).toContainText("scheduled-suite-run");
});

test("sidebar navigation restores modules across refresh and browser history", async ({ page }) => {
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: "[]" }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));

  await page.goto("/#runs");
  await expect(page.getByRole("heading", { name: "运行历史" })).toBeVisible();
  await page.reload();
  await expect(page.getByRole("heading", { name: "运行历史" })).toBeVisible();

  await page.getByRole("link", { name: "证据索引" }).click();
  await expect(page.getByRole("heading", { name: "证据索引" })).toBeVisible();
  await page.goBack();
  await expect(page.getByRole("heading", { name: "运行历史" })).toBeVisible();
  await page.goForward();
  await expect(page.getByRole("heading", { name: "证据索引" })).toBeVisible();

  await page.goto("/#unknown-module");
  await expect(page).toHaveURL(/#overview$/);
  await expect(page.getByRole("heading", { name: "质量总览" })).toBeVisible();

});

test("acceptance batch workspace uses only mocked controlled APIs", async ({ page }) => {
  const tracks = [
    ["foundation", "AUTOMATED", "service.blackbox.foundation.v3"],
    ["release", "AUTOMATED", "service.blackbox.release-contract.v1"],
    ["executor", "AUTOMATED", "service.blackbox.executor-readonly.v3"],
    ["command", "AUTOMATED", "service.blackbox.command-readonly.v3"],
    ["sse", "AUTOMATED", "service.blackbox.sse-negative.v2"],
    ...["release_deployment", "clean_install_enrollment", "legacy_bootstrap", "proxy_bypass_restore", "update_e2e", "command_safety_failure", "command_oracle", "websocket_recovery", "exit_restart", "ai_session", "p0_p1_closure"].map((trackId) => [trackId, "MANUAL", null]),
  ].map(([track_id, kind, scenario_id]) => ({
    track_id,
    title: `${track_id}`,
    description: "服务端登记轨道",
    requirement_ids: [],
    allowed_statuses: kind === "AUTOMATED" ? [] : [
      "PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "NOT_AUTHORIZED", "DEFERRED_BY_DESIGN",
      ...(track_id === "legacy_bootstrap" ? ["NOT_APPLICABLE"] : []),
      ...(track_id === "update_e2e" ? ["RISK_ACCEPTED"] : []),
    ],
    kind,
    scenario_id,
    status: kind === "AUTOMATED" ? "NOT_LINKED" : "NOT_REVIEWED",
  }));
  const batch = {
    schema_version: 2, contract_id: "revit-executor-formal-2.0.6", legacy: false, read_only: false, has_exceptions: false,
    batch_id: "ab_0123456789abcdef0123456789abcdef", label: "Executor 2.0.6 验收", device_alias: "device-01", test_model_alias: "model-copy-01",
    authorization_reference_fingerprint: "0123456789abcdef", authorized_from_utc: "2026-08-26T00:00:00Z", authorized_until_utc: "2026-08-27T00:00:00Z",
    created_at_utc: "2026-08-26T00:00:00Z", updated_at_utc: "2026-08-26T00:00:00Z", status: "INCOMPLETE", tracks,
  };
  const verifiedRun = { run_id: "run-verified", scenario_id: "service.blackbox.foundation.v3", state: "PASSED", evidence_integrity: "VERIFIED", started_at_utc: "2026-08-26T01:00:00Z", ended_at_utc: "2026-08-26T01:01:00Z", provenance: { target_alias: "approved-formal-server", target_endpoint_fingerprint: "sha256:aaaaaaaaaaaaaaaa", device_fingerprint: "sha256:1111111111111111", expected_revit_version: "2019", expected_executor_version: "2.0.6" } };
  let batches: typeof batch[] = [];
  let createPayload: Record<string, unknown> | null = null;
  const updatePayloads: Array<{ url: string; body: Record<string, unknown> }> = [];

  await page.unroute("**/api/acceptance-batches");
  await page.route("**/api/acceptance-batches", async (route) => {
    if (route.request().method() === "POST") { createPayload = route.request().postDataJSON(); batches = [batch]; return route.fulfill({ status: 201, contentType: "application/json", body: JSON.stringify(batch) }); }
    return route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ batches }) });
  });
  await page.route("**/api/acceptance-batches/**", async (route) => {
    const body = route.request().postDataJSON();
    updatePayloads.push({ url: route.request().url(), body });
    const trackId = route.request().url().split("/").pop()!;
    const track = batch.tracks.find((item) => item.track_id === trackId)!;
    if (body.run_id) { track.run_id = body.run_id; track.status = "PASSED"; }
    else { Object.assign(track, body); }
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(batch) });
  });
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: "[]" }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [verifiedRun, { ...verifiedRun, run_id: "run-unverified", evidence_integrity: "FAILED" }], warnings: [] }) }));

  await page.goto("/#acceptance");
  await expect(page).toHaveURL(/#evidence$/);
  await expect(page.getByText("尚未建立人工验收材料组。")).toBeVisible();
  await page.getByRole("button", { name: "新建材料组" }).click();
  await page.getByLabel("材料组名称").fill(batch.label);
  await page.getByLabel("设备别名").fill(batch.device_alias);
  await page.getByLabel("Revit 测试模型副本别名").fill(batch.test_model_alias);
  await page.getByLabel("授权引用").fill("approval-ticket-secret-value");
  await page.getByLabel("授权生效时间（UTC）").fill("2026-08-26T00:00");
  await page.getByLabel("授权失效时间（UTC）").fill("2026-08-27T00:00");
  await page.getByLabel("Revit 版本").fill("2019");
  await page.getByLabel("Executor 版本").fill("2.0.6");
  await page.getByLabel("授权状态").selectOption("AUTHORIZED");
  await page.getByLabel("最后在线时间（UTC）").fill("2026-08-26T01:30");
  await page.getByRole("button", { name: "创建材料组" }).click();
  await expect(page.locator(".acceptance-materials-workspace")).not.toHaveAttribute("open", "");
  await page.locator(".acceptance-materials-workspace > summary").click();
  await expect(page.getByLabel("当前材料组")).toHaveValue(batch.batch_id);
  expect(createPayload).toMatchObject({ authorization_reference: "approval-ticket-secret-value", authorized_from_utc: "2026-08-26T00:00:00Z", revit_version: "2019", executor_version: "2.0.6", authorization_state: "AUTHORIZED", last_online_at_utc: "2026-08-26T01:30:00Z" });
  await expect(page.getByLabel("授权引用")).toHaveCount(0);
  await expect(page.getByText("自动检查证据 0/5 已关联")).toBeVisible();
  await page.locator(".acceptance-automated-evidence > summary").click();
  await expect(page.locator('[data-testid="acceptance-track"]')).toHaveCount(16);

  const foundation = page.locator('[data-track-id="foundation"]');
  await expect(foundation.locator("datalist option")).toHaveCount(1);
  await foundation.getByText("技术信息与关联设置").click();
  await foundation.getByLabel("关联检查记录").fill(verifiedRun.run_id);
  await foundation.getByRole("button", { name: "保存关联" }).click();
  expect(updatePayloads[0].body).toEqual({ run_id: verifiedRun.run_id });

  const oracle = page.locator('[data-track-id="command_oracle"]');
  await oracle.getByRole("button", { name: "填写复核结论" }).click();
  await oracle.getByLabel("人工结论").selectOption("PASSED");
  await oracle.getByLabel("复核人别名").fill("reviewer-01");
  await oracle.getByLabel("受控证据引用").fill("controlled-evidence:oracle-001");
  await oracle.getByLabel("观察时间（UTC）").fill("2026-08-26T03:00");
  await oracle.getByRole("button", { name: "保存人工复核" }).click();
  expect(updatePayloads[1].body).toEqual({ status: "PASSED", reviewer_alias: "reviewer-01", evidence_reference: "controlled-evidence:oracle-001", observed_at_utc: "2026-08-26T03:00:00Z" });
  await expect(oracle.getByText("通过", { exact: true })).toBeVisible();
  await expect(page.getByText(/整体 PASS 与切流授权仍由所有者独立决定/)).toHaveCount(0);
  await page.reload();
  await expect(page).toHaveURL(/#evidence$/);
  await page.locator(".acceptance-materials-workspace > summary").click();
  await expect(page.getByLabel("当前材料组")).toHaveValue(batch.batch_id);
});
