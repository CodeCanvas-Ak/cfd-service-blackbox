import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AcceptanceBatch, BlackboxRun } from "../../api/types";
import { AcceptanceBatchesPage } from "./AcceptanceBatchesPage";

const commonManualStatuses = ["PASSED", "FAILED", "BLOCKED", "INCONCLUSIVE", "NOT_AUTHORIZED", "DEFERRED_BY_DESIGN"] as const;

const batch: AcceptanceBatch = {
  schema_version: 2,
  contract_id: "revit-executor-formal-2.0.11",
  legacy: false,
  read_only: false,
  has_exceptions: false,
  batch_id: "ab_0123456789abcdef0123456789abcdef",
  label: "Executor 2.0.11 验收",
  device_alias: "device-01",
  test_model_alias: "model-copy-01",
  authorization_reference_fingerprint: "0123456789abcdef",
  authorized_from_utc: "2026-08-26T00:00:00Z",
  authorized_until_utc: "2026-08-27T00:00:00Z",
  created_at_utc: "2026-08-26T00:00:00Z",
  updated_at_utc: "2026-08-26T00:00:00Z",
  environment_profile: {
    device_alias: "device-01",
    test_model_alias: "model-copy-01",
    revit_version: "2019",
    executor_version: "2.0.11",
    authorization_state: "AUTHORIZED",
    last_online_at_utc: "2026-08-26T01:30:00Z",
  },
  status: "INCOMPLETE",
  tracks: [
    ...[
      ["foundation", "service.blackbox.foundation.v3", ["P0-01", "P0-05"]],
      ["release", "service.blackbox.release-contract.v1", ["P0-06", "P0-09"]],
      ["executor", "service.blackbox.executor-readonly.v3", ["P0-10", "P0-11"]],
      ["command", "service.blackbox.command-readonly.v3", ["P0-12"]],
      ["sse", "service.blackbox.sse-negative.v2", ["P0-14", "P0-15"]],
      ["ai_command_orchestration", "service.blackbox.ai-command-orchestration.v1", ["P0-18"]],
      ["skill_package", "service.blackbox.revit-command-skill-package.v1", ["P0-20"]],
    ].map(([track_id, scenario_id, requirement_ids]) => ({
      track_id: track_id as string,
      title: `${track_id} 自动化`,
      description: "服务端登记的自动化轨道",
      requirement_ids: requirement_ids as string[],
      allowed_statuses: [],
      kind: "AUTOMATED",
      scenario_id: scenario_id as string,
      execution_surface: ["executor", "command", "sse", "ai_command_orchestration"].includes(track_id as string) ? "AUTHENTICATED_BROWSER" : "STATELESS_HTTP",
      requires_authenticated_browser_session: ["executor", "command", "sse", "ai_command_orchestration"].includes(track_id as string),
      status: "NOT_LINKED",
    })),
    ...[
      "release_deployment", "clean_install_enrollment", "legacy_bootstrap", "proxy_bypass_restore", "update_e2e", "command_safety_failure",
      "command_oracle", "websocket_recovery", "exit_restart", "ai_session", "p0_p1_closure",
    ].map((track_id) => ({
      track_id,
      title: `${track_id} 人工验收`,
      description: "服务端登记的人工轨道",
      requirement_ids: [],
      allowed_statuses: [
        ...commonManualStatuses,
        ...(track_id === "legacy_bootstrap" ? ["NOT_APPLICABLE" as const] : []),
        ...(track_id === "update_e2e" ? ["RISK_ACCEPTED" as const] : []),
      ],
      kind: "MANUAL",
      status: "NOT_REVIEWED",
    })),
  ],
};

const verifiedRun: BlackboxRun = {
  run_id: "run-verified",
  scenario_id: "service.blackbox.foundation.v3",
  state: "PASSED",
  evidence_integrity: "VERIFIED",
  started_at_utc: "2026-08-26T01:00:00Z",
  ended_at_utc: "2026-08-26T01:01:00Z",
  provenance: {
    target_alias: "approved-formal-server",
    target_endpoint_fingerprint: "sha256:aaaaaaaaaaaaaaaa",
    device_fingerprint: "sha256:1111111111111111",
    expected_revit_version: "2019",
    expected_executor_version: "2.0.11",
  },
};

const aiSessionSummary = {
  http_status: 200,
  content_type: "text/event-stream",
  text_event_count: 9,
  first_business_event_ms: 9_900,
  terminal_event: "done" as const,
  terminal_event_ms: 18_000,
  tool_event_count: 0,
  retry_event_count: 0,
  conversation_persisted: true,
  provider_or_key_input_not_required: true,
};

afterEach(cleanup);

describe("AcceptanceBatchesPage", () => {
  it("distinguishes loading, error, and a real empty batch list", () => {
    const common = { runs: [], onCreate: vi.fn(), onUpdateTrack: vi.fn() };
    const { rerender } = render(<AcceptanceBatchesPage {...common} loading />);
    expect(screen.getByText("正在读取人工验收材料…")).toBeInTheDocument();
    expect(screen.queryByText("尚未建立人工验收材料组。")).not.toBeInTheDocument();

    rerender(<AcceptanceBatchesPage {...common} error={new Error("offline")} onRetry={vi.fn()} />);
    expect(screen.getByText("人工验收材料读取失败。")).toBeInTheDocument();

    rerender(<AcceptanceBatchesPage {...common} batches={[]} />);
    expect(screen.getByText("尚未建立人工验收材料组。")).toBeInTheDocument();
  });

  it("creates a batch explicitly and never renders the full authorization reference", async () => {
    const user = userEvent.setup();
    const onCreate = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[]} runs={[]} onCreate={onCreate} onUpdateTrack={vi.fn()} />);

    await user.click(screen.getByRole("button", { name: "新建材料组" }));
    await user.type(screen.getByLabelText("材料组名称"), batch.label);
    await user.type(screen.getByLabelText("设备别名"), batch.device_alias);
    await user.type(screen.getByLabelText("Revit 测试模型副本别名"), batch.test_model_alias);
    await user.type(screen.getByLabelText("授权引用"), "approval-ticket-secret-value");
    fireEvent.change(screen.getByLabelText("授权生效时间（UTC）"), { target: { value: "2026-08-26T00:00" } });
    fireEvent.change(screen.getByLabelText("授权失效时间（UTC）"), { target: { value: "2026-08-27T00:00" } });
    await user.type(screen.getByLabelText("Revit 版本"), "2019");
    await user.type(screen.getByLabelText("Executor 版本（现场记录）"), "2.0.3");
    await user.selectOptions(screen.getByLabelText("授权状态"), "AUTHORIZED");
    fireEvent.change(screen.getByLabelText("最后在线时间（UTC）"), { target: { value: "2026-08-26T01:30" } });
    await user.click(screen.getByRole("button", { name: "创建材料组" }));

    expect(onCreate).toHaveBeenCalledWith({
      label: batch.label,
      device_alias: batch.device_alias,
      test_model_alias: batch.test_model_alias,
      authorization_reference: "approval-ticket-secret-value",
      authorized_from_utc: "2026-08-26T00:00:00Z",
      authorized_until_utc: "2026-08-27T00:00:00Z",
      revit_version: "2019",
      executor_version: "2.0.3",
      authorization_state: "AUTHORIZED",
      last_online_at_utc: "2026-08-26T01:30:00Z",
    });
    expect(screen.queryByDisplayValue("approval-ticket-secret-value")).not.toBeInTheDocument();
  });

  it("renders every server-owned track and only offers matching terminal verified runs", () => {
    const runs: BlackboxRun[] = [
      verifiedRun,
      { ...verifiedRun, run_id: "run-running", state: "RUNNING" },
      { ...verifiedRun, run_id: "run-unverified", evidence_integrity: "FAILED" },
      { ...verifiedRun, run_id: "run-wrong-scenario", scenario_id: "service.blackbox.executor-readonly.v3" },
    ];
    render(<AcceptanceBatchesPage batches={[batch]} runs={runs} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    expect(screen.getAllByTestId("acceptance-track")).toHaveLength(18);
    const foundation = document.querySelector<HTMLElement>('[data-track-id="foundation"]')!;
    expect(foundation.querySelector("details")).not.toHaveAttribute("open");
    expect(foundation.querySelector<HTMLInputElement>("#eligible-run-input-foundation")).toHaveAttribute("list", "eligible-runs-foundation");
    const options = foundation.querySelectorAll<HTMLOptionElement>("datalist option");
    expect([...options].map((option) => option.value)).toContain("run-verified");
    expect([...options].map((option) => option.value)).not.toContain("run-running");
    expect([...options].map((option) => option.value)).not.toContain("run-unverified");
    expect([...options].map((option) => option.value)).not.toContain("run-wrong-scenario");
  });

  it("replaces stateless run linking with an authenticated-browser evidence gate", () => {
    render(<AcceptanceBatchesPage batches={[batch]} runs={[verifiedRun]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    for (const trackId of ["executor", "command", "sse", "ai_command_orchestration"]) {
      const protectedTrack = document.querySelector<HTMLElement>(`[data-track-id="${trackId}"]`)!;
      expect(within(protectedTrack).queryByLabelText("关联检查记录")).not.toBeInTheDocument();
      expect(within(protectedTrack).getByText(/旧的无状态 Runner 记录不能证明登录状态/)).toBeInTheDocument();
    }

    for (const trackId of ["foundation", "release", "skill_package"]) {
      const publicTrack = document.querySelector<HTMLElement>(`[data-track-id="${trackId}"]`)!;
      expect(within(publicTrack).getByLabelText("关联检查记录")).toBeInTheDocument();
    }
  });

  it("keeps internal scenario and run identifiers out of the default user layer", () => {
    const linkedBatch: AcceptanceBatch = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "foundation" ? { ...track, status: "PASSED", run_id: verifiedRun.run_id } : track),
    };
    render(<AcceptanceBatchesPage batches={[linkedBatch]} runs={[verifiedRun]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    const workspace = document.querySelector<HTMLDetailsElement>(".acceptance-materials-workspace")!;
    const automatedEvidence = document.querySelector<HTMLDetailsElement>(".acceptance-automated-evidence")!;
    expect(workspace).not.toHaveAttribute("open");
    expect(screen.getByText("自动检查证据 1/7 已关联")).not.toBeVisible();
    fireEvent.click(workspace.querySelector("summary")!);
    expect(screen.getByText("自动检查证据 1/7 已关联")).toBeVisible();
    expect(automatedEvidence).not.toHaveAttribute("open");
    fireEvent.click(automatedEvidence.querySelector("summary")!);
    const foundation = document.querySelector<HTMLElement>('[data-track-id="foundation"]')!;
    expect(within(foundation).getByRole("heading", { name: "基础连接检查" })).toBeVisible();
    expect(within(foundation).getByText("service.blackbox.foundation.v3")).not.toBeVisible();
    expect(within(foundation).getByText("run-verified")).not.toBeVisible();
    expect(within(foundation).getByText("技术信息与关联设置")).toBeVisible();
  });

  it("summarizes manual completion, milestones, and the next actionable server track", () => {
    const completedStatuses: Record<string, string> = {
      release_deployment: "PASSED",
      clean_install_enrollment: "PASSED",
      legacy_bootstrap: "NOT_APPLICABLE",
      update_e2e: "DEFERRED_BY_DESIGN",
      command_safety_failure: "PASSED",
      ai_session: "PASSED",
    };
    const progressedBatch: AcceptanceBatch = {
      ...batch,
      tracks: batch.tracks.map((track) => ({ ...track, status: completedStatuses[track.track_id] || track.status })),
    };

    render(<AcceptanceBatchesPage batches={[progressedBatch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    expect(screen.getByRole("progressbar", { name: "人工验收轨道完成度" })).toHaveAttribute("aria-valuenow", "6");
    expect(screen.getByText("已完成 6 / 11")).toBeInTheDocument();
    const milestones = screen.getByLabelText("当前验收里程碑");
    expect(within(milestones).getByText("AI 会话")).toBeInTheDocument();
    expect(within(milestones).getByText("Command Oracle")).toBeInTheDocument();
    expect(within(milestones).getByText("退出与重启")).toBeInTheDocument();
    const nextTrack = screen.getByTestId("acceptance-next-track");
    expect(within(nextTrack).getByText("proxy_bypass_restore 人工验收")).toBeInTheDocument();
    expect(within(nextTrack).getByText("未复核")).toBeInTheDocument();
  });

  it("shows the server-owned AI request summary as track details", () => {
    const batchWithSummary: AcceptanceBatch = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "ai_session"
        ? { ...track, status: "PASSED", reviewer_alias: "reviewer-01", ai_session_summary: aiSessionSummary }
        : track),
    };

    render(<AcceptanceBatchesPage batches={[batchWithSummary]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    const aiTrack = document.querySelector<HTMLElement>('[data-track-id="ai_session"]')!;
    const summary = within(aiTrack).getByLabelText("AI 会话脱敏指标");
    expect(within(summary).getByText("200 · text/event-stream")).toBeInTheDocument();
    expect(within(summary).getByText("9")).toBeInTheDocument();
    expect(within(summary).getByText("9.9 s")).toBeInTheDocument();
    expect(within(summary).getByText("done · 18 s")).toBeInTheDocument();
    expect(within(summary).getByText("0 / 0")).toBeInTheDocument();
    expect(within(summary).getByText("已确认持久化")).toBeInTheDocument();
    expect(within(summary).getByText("无需用户输入")).toBeInTheDocument();
  });

  it("labels a historical AI summary without the new no-key fact as unrecorded", () => {
    const historicalBatch: AcceptanceBatch = {
      ...batch,
      tracks: batch.tracks.map((track) => track.track_id === "ai_session"
        ? { ...track, status: "PASSED", ai_session_summary: { ...aiSessionSummary, provider_or_key_input_not_required: null } }
        : track),
    };

    render(<AcceptanceBatchesPage batches={[historicalBatch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    const aiTrack = document.querySelector<HTMLElement>('[data-track-id="ai_session"]')!;
    expect(within(aiTrack).getByLabelText("AI 会话脱敏指标")).toHaveTextContent("历史材料未记录");
  });

  it("submits fixed redacted AI metrics only with a passed AI review", async () => {
    const user = userEvent.setup();
    const onUpdateTrack = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const aiTrack = document.querySelector<HTMLElement>('[data-track-id="ai_session"]')!;
    await user.click(within(aiTrack).getByRole("button", { name: "填写复核结论" }));
    expect(within(aiTrack).getByText(/无需用户输入 Provider、AI Model 或 API key/)).toBeInTheDocument();
    await user.type(within(aiTrack).getByLabelText("复核人别名"), "reviewer-01");
    await user.type(within(aiTrack).getByLabelText("受控证据引用"), "controlled-evidence:ai-001");
    fireEvent.change(within(aiTrack).getByLabelText("观察时间（UTC）"), { target: { value: "2026-08-26T03:00" } });
    await user.type(within(aiTrack).getByLabelText("AI HTTP 状态"), "200");
    await user.type(within(aiTrack).getByLabelText("SSE Content-Type"), "text/event-stream");
    await user.type(within(aiTrack).getByLabelText("Text 事件数"), "9");
    await user.type(within(aiTrack).getByLabelText("首业务事件耗时（ms）"), "9900");
    await user.type(within(aiTrack).getByLabelText("Terminal 耗时（ms）"), "18000");
    await user.type(within(aiTrack).getByLabelText("Tool 事件数"), "0");
    await user.type(within(aiTrack).getByLabelText("Retry 事件数"), "0");
    await user.click(within(aiTrack).getByLabelText("会话列表和消息均已确认持久化"));
    await user.click(within(aiTrack).getByLabelText("页面未要求用户选择 Provider、Model 或填写 API key"));
    await user.click(within(aiTrack).getByRole("button", { name: "保存人工复核" }));

    expect(onUpdateTrack).toHaveBeenCalledWith(batch.batch_id, "ai_session", {
      status: "PASSED",
      reviewer_alias: "reviewer-01",
      evidence_reference: "controlled-evidence:ai-001",
      observed_at_utc: "2026-08-26T03:00:00Z",
      ai_session_summary: aiSessionSummary,
    });
  });

  it("allows an older run id outside the loaded history page while leaving eligibility checks to the server", async () => {
    const user = userEvent.setup();
    const onUpdateTrack = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const foundation = document.querySelector<HTMLElement>('[data-track-id="foundation"]')!;
    await user.click(within(foundation).getByText("技术信息与关联设置"));
    await user.type(within(foundation).getByLabelText("关联检查记录"), "run-from-older-page");
    await user.click(within(foundation).getByRole("button", { name: "保存关联" }));

    expect(onUpdateTrack).toHaveBeenCalledWith(batch.batch_id, "foundation", { run_id: "run-from-older-page" });
    expect(within(foundation).getByText(/服务端会复核记录类型、最终状态、证据完整性、授权时间和测试环境/)).toBeInTheDocument();
  });

  it("preserves a manual review form when submission fails and locks only that track", async () => {
    const user = userEvent.setup();
    let rejectUpdate!: (reason: Error) => void;
    const onUpdateTrack = vi.fn().mockImplementation(() => new Promise<AcceptanceBatch>((_, reject) => { rejectUpdate = reject; }));
    render(<AcceptanceBatchesPage batches={[batch]} runs={[verifiedRun]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const oracle = document.querySelector<HTMLElement>('[data-track-id="command_oracle"]')!;
    await user.click(within(oracle).getByRole("button", { name: "填写复核结论" }));
    await user.selectOptions(within(oracle).getByLabelText("人工结论"), "PASSED");
    await user.type(within(oracle).getByLabelText("复核人别名"), "reviewer-01");
    await user.type(within(oracle).getByLabelText("受控证据引用"), "controlled-evidence:oracle-001");
    fireEvent.change(within(oracle).getByLabelText("观察时间（UTC）"), { target: { value: "2026-08-26T03:00" } });
    await user.click(within(oracle).getByRole("button", { name: "保存人工复核" }));

    expect(within(oracle).getByRole("button", { name: "保存中…" })).toBeDisabled();
    expect(within(document.querySelector<HTMLElement>('[data-track-id="clean_install_enrollment"]')!).getByRole("button", { name: "填写复核结论" })).toBeEnabled();
    rejectUpdate(new Error("保存失败"));
    expect(await within(oracle).findByText("保存失败")).toBeInTheDocument();
    expect(within(oracle).getByLabelText("复核人别名")).toHaveValue("reviewer-01");
  });

  it("offers only the statuses registered by the server for each manual track", async () => {
    const user = userEvent.setup();
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    const ordinary = document.querySelector<HTMLElement>('[data-track-id="command_oracle"]')!;
    await user.click(within(ordinary).getByRole("button", { name: "填写复核结论" }));
    const ordinaryValues = within(ordinary).getAllByRole("option").map((option) => (option as HTMLOptionElement).value);
    expect(ordinaryValues).not.toContain("NOT_APPLICABLE");
    expect(ordinaryValues).not.toContain("RISK_ACCEPTED");

    const legacyBootstrap = document.querySelector<HTMLElement>('[data-track-id="legacy_bootstrap"]')!;
    await user.click(within(legacyBootstrap).getByRole("button", { name: "填写复核结论" }));
    expect(within(legacyBootstrap).getByRole("option", { name: "不适用" })).toHaveValue("NOT_APPLICABLE");
    expect(within(legacyBootstrap).queryByRole("option", { name: "风险例外已授权" })).not.toBeInTheDocument();

    const update = document.querySelector<HTMLElement>('[data-track-id="update_e2e"]')!;
    await user.click(within(update).getByRole("button", { name: "填写复核结论" }));
    expect(within(update).getByRole("option", { name: "风险例外已授权" })).toHaveValue("RISK_ACCEPTED");
    expect(within(update).queryByRole("option", { name: "不适用" })).not.toBeInTheDocument();
  });

  it("submits only controlled attribution categories and internal defect references", async () => {
    const user = userEvent.setup();
    const onUpdateTrack = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const oracle = document.querySelector<HTMLElement>('[data-track-id="command_oracle"]')!;
    await user.click(within(oracle).getByRole("button", { name: "填写复核结论" }));
    await user.selectOptions(within(oracle).getByLabelText("人工结论"), "FAILED");
    await user.type(within(oracle).getByLabelText("复核人别名"), "reviewer-01");
    await user.type(within(oracle).getByLabelText("受控证据引用"), "controlled-evidence:oracle-001");
    fireEvent.change(within(oracle).getByLabelText("观察时间（UTC）"), { target: { value: "2026-08-26T03:00" } });
    await user.selectOptions(within(oracle).getByLabelText("问题归因（可选）"), "EXECUTOR");
    await user.type(within(oracle).getByLabelText("内部缺陷引用（可选）"), "internal-defect:CFD-123");
    await user.click(within(oracle).getByRole("button", { name: "保存人工复核" }));

    expect(onUpdateTrack).toHaveBeenCalledWith(batch.batch_id, "command_oracle", {
      status: "FAILED",
      reviewer_alias: "reviewer-01",
      evidence_reference: "controlled-evidence:oracle-001",
      observed_at_utc: "2026-08-26T03:00:00Z",
      attribution_category: "EXECUTOR",
      internal_defect_reference: "internal-defect:CFD-123",
    });
    expect(screen.getByText("Revit 2019 · Executor 2.0.11")).toBeInTheDocument();
  });

  it("shows a concise next step when owner review materials are ready", () => {
    render(<AcceptanceBatchesPage batches={[{ ...batch, status: "READY_FOR_OWNER_REVIEW" }]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);
    expect(screen.getAllByText("待所有者复核").length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText("材料已准备好，可以提交所有者复核。")).toBeInTheDocument();
    expect(screen.queryByText(/整体 PASS|切流授权/)).not.toBeInTheDocument();
  });

  it("keeps legacy batches read-only and masks authorization fingerprints", () => {
    const legacy = { ...batch, schema_version: 1, contract_id: "legacy-contract", legacy: true, read_only: true };
    render(<AcceptanceBatchesPage batches={[legacy]} runs={[verifiedRun]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);
    expect(screen.getByText(/历史材料组，仅供追溯/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "填写复核结论" })).not.toBeInTheDocument();
    expect(screen.queryByText(batch.authorization_reference_fingerprint)).not.toBeInTheDocument();
  });

  it("submits a risk authorization only for a risk-accepted manual track", async () => {
    const user = userEvent.setup();
    const onUpdateTrack = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);
    const update = document.querySelector<HTMLElement>('[data-track-id="update_e2e"]')!;
    await user.click(within(update).getByRole("button", { name: "填写复核结论" }));
    await user.selectOptions(within(update).getByLabelText("人工结论"), "RISK_ACCEPTED");
    await user.type(within(update).getByLabelText("复核人别名"), "reviewer-01");
    await user.type(within(update).getByLabelText("受控证据引用"), "controlled-evidence:update-001");
    fireEvent.change(within(update).getByLabelText("观察时间（UTC）"), { target: { value: "2026-08-26T03:00" } });
    await user.type(within(update).getByLabelText("风险授权引用"), "risk-approval-secret");
    await user.click(within(update).getByRole("button", { name: "保存人工复核" }));
    expect(onUpdateTrack).toHaveBeenCalledWith(batch.batch_id, "update_e2e", expect.objectContaining({ status: "RISK_ACCEPTED", risk_authorization_reference: "risk-approval-secret" }));
    expect(screen.queryByDisplayValue("risk-approval-secret")).not.toBeInTheDocument();
  });
});
