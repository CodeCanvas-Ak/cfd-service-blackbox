import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { BlackboxScenario } from "../api/types";

function ScenarioCard({ scenario }: { scenario: BlackboxScenario }) {
  return <article><h3>{scenario.title}</h3><button disabled={!scenario.enabled}>{scenario.enabled ? "运行此场景" : "当前不可运行"}</button></article>;
}

describe("ScenarioCard contract", () => {
  it("disables an unenabled scenario", () => {
    const scenario: BlackboxScenario = { id: "service.blackbox.foundation.v1", title: "Foundation", enabled: false };
    render(<ScenarioCard scenario={scenario} />);
    expect(screen.getByRole("button", { name: "当前不可运行" })).toBeDisabled();
    vi.restoreAllMocks();
  });
});
