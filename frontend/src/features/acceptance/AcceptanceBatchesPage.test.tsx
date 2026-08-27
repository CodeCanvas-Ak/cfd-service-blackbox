import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AcceptanceBatch, BlackboxRun } from "../../api/types";
import { AcceptanceBatchesPage } from "./AcceptanceBatchesPage";

const batch: AcceptanceBatch = {
  batch_id: "ab_0123456789abcdef0123456789abcdef",
  label: "Executor 2.0.3 验收",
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
    executor_version: "2.0.3",
    authorization_state: "AUTHORIZED",
    last_online_at_utc: "2026-08-26T01:30:00Z",
  },
  status: "INCOMPLETE",
  tracks: [
    { track_id: "foundation", kind: "AUTOMATED", scenario_id: "service.blackbox.foundation.v2", status: "NOT_LINKED" },
    { track_id: "executor", kind: "AUTOMATED", scenario_id: "service.blackbox.executor-readonly.v2", status: "NOT_LINKED" },
    { track_id: "command", kind: "AUTOMATED", scenario_id: "service.blackbox.command-readonly.v2", status: "NOT_LINKED" },
    { track_id: "sse", kind: "AUTOMATED", scenario_id: "service.blackbox.sse-negative.v1", status: "NOT_LINKED" },
    { track_id: "client_revit", kind: "MANUAL", status: "NOT_REVIEWED" },
    { track_id: "command_oracle", kind: "MANUAL", status: "NOT_REVIEWED" },
    { track_id: "websocket_recovery", kind: "MANUAL", status: "NOT_REVIEWED" },
    { track_id: "multi_device", kind: "MANUAL", status: "NOT_REVIEWED" },
    { track_id: "exit_restart", kind: "MANUAL", status: "NOT_REVIEWED" },
  ],
};

const verifiedRun: BlackboxRun = {
  run_id: "run-verified",
  scenario_id: "service.blackbox.foundation.v2",
  state: "PASSED",
  evidence_integrity: "VERIFIED",
  started_at_utc: "2026-08-26T01:00:00Z",
  ended_at_utc: "2026-08-26T01:01:00Z",
  provenance: {
    target_alias: "approved-formal-server",
    target_endpoint_fingerprint: "sha256:aaaaaaaaaaaaaaaa",
    device_fingerprint: "sha256:1111111111111111",
    expected_revit_version: "2019",
    expected_executor_version: "2.0.3",
  },
};

afterEach(cleanup);

describe("AcceptanceBatchesPage", () => {
  it("distinguishes loading, error, and a real empty batch list", () => {
    const common = { runs: [], onCreate: vi.fn(), onUpdateTrack: vi.fn() };
    const { rerender } = render(<AcceptanceBatchesPage {...common} loading />);
    expect(screen.getByText("正在读取验收批次…")).toBeInTheDocument();
    expect(screen.queryByText("尚未创建验收批次")).not.toBeInTheDocument();

    rerender(<AcceptanceBatchesPage {...common} error={new Error("offline")} onRetry={vi.fn()} />);
    expect(screen.getByText("验收批次读取失败。")).toBeInTheDocument();

    rerender(<AcceptanceBatchesPage {...common} batches={[]} />);
    expect(screen.getByText(/尚未创建验收批次/)).toBeInTheDocument();
  });

  it("creates a batch explicitly and never renders the full authorization reference", async () => {
    const user = userEvent.setup();
    const onCreate = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[]} runs={[]} onCreate={onCreate} onUpdateTrack={vi.fn()} />);

    await user.click(screen.getByRole("button", { name: "新建验收批次" }));
    await user.type(screen.getByLabelText("批次名称"), batch.label);
    await user.type(screen.getByLabelText("设备别名"), batch.device_alias);
    await user.type(screen.getByLabelText("测试模型别名"), batch.test_model_alias);
    await user.type(screen.getByLabelText("授权引用"), "approval-ticket-secret-value");
    fireEvent.change(screen.getByLabelText("授权生效时间（UTC）"), { target: { value: "2026-08-26T00:00" } });
    fireEvent.change(screen.getByLabelText("授权失效时间（UTC）"), { target: { value: "2026-08-27T00:00" } });
    await user.type(screen.getByLabelText("Revit 版本"), "2019");
    await user.type(screen.getByLabelText("Executor 版本"), "2.0.3");
    await user.selectOptions(screen.getByLabelText("授权状态"), "AUTHORIZED");
    fireEvent.change(screen.getByLabelText("最后在线时间（UTC）"), { target: { value: "2026-08-26T01:30" } });
    await user.click(screen.getByRole("button", { name: "创建批次" }));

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

  it("shows all nine tracks and only offers matching terminal verified runs", () => {
    const runs: BlackboxRun[] = [
      verifiedRun,
      { ...verifiedRun, run_id: "run-running", state: "RUNNING" },
      { ...verifiedRun, run_id: "run-unverified", evidence_integrity: "FAILED" },
      { ...verifiedRun, run_id: "run-wrong-scenario", scenario_id: "service.blackbox.executor-readonly.v2" },
    ];
    render(<AcceptanceBatchesPage batches={[batch]} runs={runs} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);

    expect(screen.getAllByTestId("acceptance-track")).toHaveLength(9);
    const foundation = document.querySelector<HTMLElement>('[data-track-id="foundation"]')!;
    const options = within(foundation).getByLabelText("可关联运行").querySelectorAll("option");
    expect([...options].map((option) => option.value)).toContain("run-verified");
    expect([...options].map((option) => option.value)).not.toContain("run-running");
    expect([...options].map((option) => option.value)).not.toContain("run-unverified");
    expect([...options].map((option) => option.value)).not.toContain("run-wrong-scenario");
  });

  it("preserves a manual review form when submission fails and locks only that track", async () => {
    const user = userEvent.setup();
    let rejectUpdate!: (reason: Error) => void;
    const onUpdateTrack = vi.fn().mockImplementation(() => new Promise<AcceptanceBatch>((_, reject) => { rejectUpdate = reject; }));
    render(<AcceptanceBatchesPage batches={[batch]} runs={[verifiedRun]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const oracle = document.querySelector<HTMLElement>('[data-track-id="command_oracle"]')!;
    await user.click(within(oracle).getByRole("button", { name: "填写人工复核" }));
    await user.selectOptions(within(oracle).getByLabelText("人工结论"), "PASSED");
    await user.type(within(oracle).getByLabelText("复核人别名"), "reviewer-01");
    await user.type(within(oracle).getByLabelText("受控证据引用"), "controlled-evidence:oracle-001");
    fireEvent.change(within(oracle).getByLabelText("观察时间（UTC）"), { target: { value: "2026-08-26T03:00" } });
    await user.click(within(oracle).getByRole("button", { name: "保存人工复核" }));

    expect(within(oracle).getByRole("button", { name: "保存中…" })).toBeDisabled();
    expect(within(document.querySelector<HTMLElement>('[data-track-id="client_revit"]')!).getByRole("button", { name: "填写人工复核" })).toBeEnabled();
    rejectUpdate(new Error("保存失败"));
    expect(await within(oracle).findByText("保存失败")).toBeInTheDocument();
    expect(within(oracle).getByLabelText("复核人别名")).toHaveValue("reviewer-01");
  });

  it("submits only controlled attribution categories and internal defect references", async () => {
    const user = userEvent.setup();
    const onUpdateTrack = vi.fn().mockResolvedValue(batch);
    render(<AcceptanceBatchesPage batches={[batch]} runs={[]} onCreate={vi.fn()} onUpdateTrack={onUpdateTrack} />);

    const oracle = document.querySelector<HTMLElement>('[data-track-id="command_oracle"]')!;
    await user.click(within(oracle).getByRole("button", { name: "填写人工复核" }));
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
    expect(screen.getByText("2019 / 2.0.3")).toBeInTheDocument();
  });

  it("states that owner review readiness is not an overall pass or cutover authorization", () => {
    render(<AcceptanceBatchesPage batches={[{ ...batch, status: "READY_FOR_OWNER_REVIEW" }]} runs={[]} onCreate={vi.fn()} onUpdateTrack={vi.fn()} />);
    expect(screen.getAllByText("待所有者复核").length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText(/仍不是整体 PASS，也不构成切流授权/)).toBeInTheDocument();
  });
});
