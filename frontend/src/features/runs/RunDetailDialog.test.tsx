import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeAll, describe, expect, it } from "vitest";
import type { BlackboxRun } from "../../api/types";
import { RunDetailDialog } from "./RunDetailDialog";

beforeAll(() => {
  Object.defineProperty(HTMLDialogElement.prototype, "showModal", { configurable: true, value(this: HTMLDialogElement) { this.setAttribute("open", ""); } });
  Object.defineProperty(HTMLDialogElement.prototype, "close", { configurable: true, value(this: HTMLDialogElement) { this.removeAttribute("open"); } });
});

afterEach(cleanup);

describe("RunDetailDialog", () => {
  it("shows the server-provided run explanation without exposing technical codes", async () => {
    const run: BlackboxRun = {
      run_id: "run-error",
      scenario_id: "service.blackbox.ai-command-orchestration.v1",
      state: "ERROR",
      started_at_utc: "2026-09-03T05:52:18Z",
      message: "黑盒执行器自身发生异常。",
      observed_code: "BLACKBOX_RUNNER_EXCEPTION",
      steps: [],
    };

    render(<RunDetailDialog run={run} scenarios={[{ id: run.scenario_id, title: "AI v2" }]} onClose={() => undefined} />);

    expect(await screen.findByRole("status")).toHaveTextContent("运行说明黑盒执行器自身发生异常。");
    expect(screen.queryByText("BLACKBOX_RUNNER_EXCEPTION")).not.toBeInTheDocument();
  });
});
