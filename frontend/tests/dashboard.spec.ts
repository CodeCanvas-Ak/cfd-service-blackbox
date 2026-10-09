import { test, expect } from "@playwright/test";

test.beforeEach(async ({ page }) => {
  await page.route((url) => url.pathname.startsWith("/api/"), (route) => route.abort("blockedbyclient"));
  await page.route("**/api/quick-test/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ available: true, retry_after_seconds: 0 }) }));
  await page.route("**/api/auth-monitor/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schema_version: 1, monitor_name: "Copilot for Design 认证与固定文字 AI 监测", result: "Not configured", observed_at_utc: null, target_accessed: false, profile_configured: false, session_state: "NOT_CHECKED", surface: { unauthenticated_gate_checked: false, unauthenticated_gate_passed: false, authenticated_floating_checked: false, authenticated_floating_visible: false }, identity: { authenticated: false, account_present: false, device_present: false }, ai: { request_sent: false, sse_started: false, terminal_received: false, tool_call_detected: false, provider_or_key_input_required: false, conversation_restored: false }, failure_stage: null, redacted_summary: "尚无可验证的认证监测脱敏摘要。" }) }));
  await page.route("**/api/schedules", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedules: [] }) }));
  await page.route("**/api/schedules/automated-suite-v1/occurrences?limit=20", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ occurrences: [] }) }));
});

test("dashboard renders only mocked same-origin data", async ({ page }) => {
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: false, target_service_configured: false, target_access_blocked_reason: "BLACKBOX_NOT_ENABLED" }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: "service.blackbox.foundation.v3", contract_id: "revit-executor-formal-2.0.12", requirement_ids: ["P0-01"], title: "Foundation", description: "固定场景", case_ids: ["F3-01"], enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" }]) }));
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
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: run.scenario_id, contract_id: "revit-executor-formal-2.0.12", requirement_ids: ["P0-01"], title: "Foundation", description: "固定场景", case_ids: ["F3-01"], enabled: true }]) }));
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

test("the frozen suite permits explicit session revalidation but shows the authentication rejection without a run", async ({ page }) => {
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
  const suite = { id: "service.blackbox.acceptance-suite.v2", contract_id: "revit-executor-formal-2.0.12", requirement_ids: ["P0-01", "P0-12"], title: "正式服务器主线验收批次", is_suite: true, included_scenario_ids: childScenarios.map((item) => item.id), case_ids: caseIds, enabled: false, execution_surface: "AUTHENTICATED_BROWSER", requires_authenticated_browser_session: true, blocked_reason: "AUTHENTICATED_BROWSER_SESSION_REQUIRED" };
  const authenticationMessage = "浏览器认证重验未通过，请先完成登录。";
  let runPosts = 0;
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true, readonly_access_enabled: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([suite, ...childScenarios]) }));
  await page.route(/\/api\/runs(?:\?.*)?$/, (route) => {
    if (route.request().method() === "POST") {
      runPosts += 1;
      return route.fulfill({ status: 403, contentType: "application/json", body: JSON.stringify({ code: "AUTHENTICATED_BROWSER_SESSION_REQUIRED", message: authenticationMessage }) });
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
  const runButton = suitePanel.getByRole("button", { name: "运行全部 46 项检查" });
  await expect(runButton).toBeEnabled();
  expect(runPosts).toBe(0);
  await runButton.click();
  await expect(page.getByRole("alert").filter({ hasText: authenticationMessage })).toBeVisible();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(runButton).toBeEnabled();
  expect(runPosts).toBe(1);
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

test("scheduled complete suite is configured once, discovered in the background, and opened", async ({ page }) => {
  const suiteId = "service.blackbox.full-check-suite.v1";
  const scheduledRun = { run_id: "scheduled-suite-run", scenario_id: suiteId, state: "RUNNING", started_at_utc: "2026-09-02T02:00:02Z", target_accessed: true, steps: [] };
  let schedule = {
    contract_id: "revit-executor-formal-2.0.12",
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
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: suiteId, title: "完整自动检查", is_suite: true, case_ids: Array.from({ length: 66 }, (_, index) => `case-${index + 1}`), enabled: true }]) }));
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
  await expect(page.getByText("固定完整自动检查 · 北京时间 09:00–18:00 · 零重试 · 不排队 · 不补跑 · 失败记录后继续下一次")).toBeVisible();
  await page.getByRole("button", { name: "配置计划" }).click();
  await page.getByLabel(/工作日每小时/).check();
  await page.getByLabel("起始时间 · 北京时间").fill("09:00");
  await page.getByRole("checkbox", { name: /启用完整自动检查定时运行/ }).check();
  await page.getByRole("button", { name: "保存计划" }).click();

  await expect(page.getByText("计划已保存，未立即运行。")).toBeVisible();
  expect(savedBody).toEqual({ enabled: true, cadence: "HOURLY_WEEKDAYS", time_local: "09:00" });
  expect(runPosts).toBe(0);
  await expect(page.getByRole("button", { name: "查看运行结果" })).toBeVisible({ timeout: 15_000 });
  await page.getByRole("button", { name: "查看运行结果" }).click();
  await expect(page.getByRole("dialog")).toContainText("scheduled-suite-run");
});
