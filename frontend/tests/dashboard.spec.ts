import { test, expect } from "@playwright/test";

test.beforeEach(async ({ page }) => {
  await page.route("**/api/schedules", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedules: [] }) }));
});

test("dashboard renders only mocked same-origin data", async ({ page }) => {
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: false, target_service_configured: false, target_access_blocked_reason: "BLACKBOX_NOT_ENABLED" }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: "service.blackbox.foundation.v2", title: "Foundation v2", description: "固定场景", case_ids: ["F2-01"], enabled: false, blocked_reason: "BLACKBOX_NOT_ENABLED" }]) }));
  await page.route("**/api/runs", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "质量总览" })).toBeVisible();
  await expect(page.getByText("完整切流仍需人工实操与协议验收")).toBeVisible();
  await expect(page.getByText("当前不可运行")).toBeDisabled();
  await expect(page.getByText("本机服务在线，目标访问仍受授权门控制")).toBeVisible();
});

test("running a scenario opens the detail modal in the viewport", async ({ page }) => {
  const run = {
    run_id: "run-desktop-modal",
    scenario_id: "service.blackbox.foundation.v2",
    state: "RUNNING",
    started_at_utc: "2026-08-21T07:00:00Z",
    target_accessed: false,
    steps: [{ step_id: "F2-01", state: "RUNNING", message: "正在检查" }],
  };
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([{ id: run.scenario_id, title: "Foundation v2", description: "固定场景", case_ids: ["F2-01"], enabled: true }]) }));
  await page.route("**/api/runs", (route) => route.request().method() === "POST"
    ? route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(run) })
    : route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) }));

  await page.goto("/");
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
  await page.route("**/api/runs", async (route) => {
    if (route.request().method() === "POST") {
      await postReleased;
      await route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(run) });
      return;
    }
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });
  await page.goto("/");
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
  await page.route("**/api/runs", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [newest, older], warnings: [] }) }));
  await page.route(`**/api/runs/${newest.run_id}`, (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(newest) }));
  await page.goto("/");
  const card = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "同一场景" }) });
  await expect(card.getByText("最近运行：检查中")).toBeVisible();
  await expect(card.getByRole("button", { name: "查看当前检查" })).toBeVisible();
});

test("regression comparison uses terminal runs from the same scenario", async ({ page }) => {
  const scenario = { id: "scenario.compare", title: "可比较场景", enabled: true };
  const evidence = { result_path: "/result.json", events_path: "/events.jsonl", final_commit_path: "/final.commit" };
  const latest = { run_id: "compare-latest", scenario_id: scenario.id, state: "FAILED", started_at_utc: "2026-08-26T02:00:00Z", duration_ms: 1500, final_commit_id: "commit-latest", evidence, steps: [{ case_id: "X-01", state: "FAILED", message: "本轮退化" }] };
  const baseline = { run_id: "compare-baseline", scenario_id: scenario.id, state: "PASSED", started_at_utc: "2026-08-25T02:00:00Z", duration_ms: 900, final_commit_id: "commit-baseline", evidence, steps: [{ case_id: "X-01", state: "PASSED" }] };
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([scenario]) }));
  await page.route("**/api/runs", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [latest, baseline], warnings: [] }) }));

  await page.goto("/");
  await expect(page.getByRole("heading", { name: "回归趋势与基线对比" })).toBeVisible();
  await expect(page.getByLabel("对比基线")).toHaveValue(baseline.run_id);
  await expect(page.getByRole("row", { name: /X-01/ })).toContainText("新增异常");
});

test("one click starts the fixed mainline suite as a single run", async ({ page }) => {
  const caseIds = [
    ...Array.from({ length: 12 }, (_, index) => `F2-${String(index + 1).padStart(2, "0")}`),
    "E2-01", "E2-02", "C2-01", "C2-02", "C2-03",
  ];
  const suite = { id: "service.blackbox.acceptance-suite.v1", title: "正式服务器主线验收批次 v1", is_suite: true, included_scenario_ids: ["foundation", "executor", "command"], case_ids: caseIds, enabled: true };
  const accepted = { run_id: "suite-run", scenario_id: suite.id, state: "PENDING", started_at_utc: "2026-08-25T04:00:00Z", target_accessed: false, steps: [] };
  let submittedBody = "";
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null, target_access_enabled: true, target_service_configured: true, readonly_access_enabled: true }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([suite]) }));
  await page.route("**/api/runs", (route) => {
    if (route.request().method() === "POST") {
      submittedBody = route.request().postData() || "";
      return route.fulfill({ status: 202, contentType: "application/json", body: JSON.stringify(accepted) });
    }
    return route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });

  await page.goto("/");
  await page.getByRole("button", { name: "顺序运行 17 项主线检查" }).click();

  await expect(page.getByRole("dialog")).toBeVisible();
  expect(JSON.parse(submittedBody)).toEqual({ scenario_id: suite.id });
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
  await page.route("**/api/runs", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs, warnings: [] }) }));

  await page.goto("/");
  const foundationCard = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "Foundation" }) });
  const executorCard = page.getByRole("article").filter({ has: page.getByRole("heading", { name: "Executor" }) });
  await expect(foundationCard.getByRole("button", { name: "查看最近结果" })).toBeVisible();
  await expect(executorCard.getByRole("button", { name: "查看最近结果" })).toBeVisible();

  await foundationCard.getByRole("button", { name: "查看最近结果" }).click();
  await expect(page.getByRole("dialog")).toContainText("run-foundation");
});

test("schedule editing saves one allowlisted Foundation configuration without running it", async ({ page }) => {
  const foundationId = "service.blackbox.foundation.v2";
  const schedule = {
    schedule_id: "weekday-foundation-v1",
    plan_id: "weekday.foundation.v1",
    scenario_ids: [foundationId],
    scenario_id: foundationId,
    allowed_scenario_ids: [foundationId],
    enabled: false,
    state: "DISABLED",
    timezone: "Asia/Shanghai",
    time_local: "10:00",
    window_start_local: "09:00",
    window_end_local: "18:00",
    weekdays: [1, 2, 3, 4, 5],
    retry_count: 0,
    stop_on_non_passed: true,
    authorization_configured: false,
    last_trigger: null,
  };
  let savedBody: unknown;
  let runPosts = 0;
  await page.route("**/api/status", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ service: "online", state: "READY", active_run_id: null }) }));
  await page.route("**/api/scenarios", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify([
    { id: foundationId, title: "正式服务器 Foundation v2 黑盒基线", enabled: false },
    { id: "service.blackbox.executor-readonly.v2", title: "Executor 不应成为选项", enabled: false },
  ]) }));
  await page.route("**/api/runs", (route) => {
    if (route.request().method() === "POST") runPosts += 1;
    return route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ runs: [], warnings: [] }) });
  });
  await page.route("**/api/schedules", (route) => route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedules: [schedule] }) }));
  await page.route("**/api/schedules/weekday-foundation-v1", async (route) => {
    savedBody = route.request().postDataJSON();
    const updated = { ...schedule, enabled: true, state: "BLOCKED_AUTHORIZATION", time_local: "14:30", weekdays: [2, 4] };
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ schedule: updated }) });
  });

  await page.goto("/");
  await page.getByRole("button", { name: "编辑计划" }).click();
  const scheduleScenarioSelect = page.getByLabel("固定场景");
  await expect(scheduleScenarioSelect.getByRole("option", { name: /正式服务器 Foundation v2 黑盒基线/ })).toBeAttached();
  await expect(scheduleScenarioSelect.getByRole("option", { name: /Executor 不应成为选项/ })).toHaveCount(0);
  await page.getByLabel("触发时间 · 北京时间").fill("14:30");
  await page.getByLabel("周一").uncheck();
  await page.getByLabel("周三").uncheck();
  await page.getByLabel("周五").uncheck();
  await page.getByRole("checkbox", { name: /启用定时计划/ }).check();
  await page.getByRole("button", { name: "保存计划" }).click();

  await expect(page.getByText("计划已保存，未立即运行。")).toBeVisible();
  expect(savedBody).toEqual({ enabled: true, scenario_id: foundationId, weekdays: [2, 4], time_local: "14:30" });
  expect(runPosts).toBe(0);
});
