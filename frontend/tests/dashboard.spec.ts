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

test("creating one scenario does not block unrelated scenario actions", async ({ page }) => {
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
  await expect(scenarioButtons.nth(1)).toBeEnabled();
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
