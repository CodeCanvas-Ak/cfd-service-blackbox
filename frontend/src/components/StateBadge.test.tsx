import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { StateBadge } from "./StateBadge";

describe("StateBadge", () => {
  it("renders localized state text", () => {
    render(<StateBadge state="BLOCKED" />);
    expect(screen.getByText("暂不可检查")).toBeInTheDocument();
  });
});
