import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { BlackboxScenario } from "../api/types";
import { ScenarioCard } from "../features/scenarios/ScenarioCard";

describe("ScenarioCard contract", () => {
  it("disables an unenabled scenario", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v1", title: "Foundation", enabled: false };
    render(<ScenarioCard scenario={scenario} onRun={vi.fn()} />);
    expect(screen.getByRole("button", { name: "当前不可运行" })).toBeDisabled();
    vi.restoreAllMocks();
  });

  it("keeps an enabled scenario actionable", async () => {
    const onRun = vi.fn();
    const scenario: BlackboxScenario = { id: "service.blackbox.readonly.v1", title: "只读检查", enabled: true };
    render(<ScenarioCard scenario={scenario} onRun={onRun} />);
    const button = screen.getByRole("button", { name: "运行此场景" });
    expect(button).toBeEnabled();
    button.click();
    expect(onRun).toHaveBeenCalledWith(scenario.id);
  });

  it("keeps the current-run entry visible before polling returns", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.readonly.v1", title: "只读检查", enabled: true };
    render(<ScenarioCard scenario={scenario} activeRunId="run-pending" onRun={vi.fn()} onViewActive={vi.fn()} />);
    expect(screen.getByRole("button", { name: "查看当前检查" })).toBeEnabled();
  });
});
