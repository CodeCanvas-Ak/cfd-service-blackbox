import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { StepResult } from "./StepResult";

afterEach(cleanup);

describe("StepResult", () => {
  it("shows a user-facing check name by default and keeps the internal id in technical details", () => {
    render(<StepResult step={{
      case_id: "S2-P014-OPTIONS",
      state: "PASSED",
      message: "SSE OPTIONS 预检通过",
      observed_code: "HTTP_204",
      duration_ms: 24,
    }} />);

    expect(screen.getByText("请求通道预检")).toBeVisible();
    expect(screen.getByText("未发现问题。")).toBeVisible();
    expect(screen.getByText("S2-P014-OPTIONS")).not.toBeVisible();
    expect(screen.getByText("SSE OPTIONS 预检通过")).not.toBeVisible();

    fireEvent.click(screen.getByText("请求通道预检").closest("summary") as HTMLElement);

    expect(screen.getByText("S2-P014-OPTIONS")).toBeVisible();
    expect(screen.getByText("SSE OPTIONS 预检通过")).toBeVisible();
    expect(screen.getByText("HTTP_204")).toBeVisible();
  });
});
