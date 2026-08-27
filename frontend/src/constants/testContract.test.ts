import { describe, expect, it } from "vitest";
import { getAssertionLabel } from "./testContract";

describe("formal server assertion labels", () => {
  it("shows readable assertions and preserves unknown server-owned names", () => {
    expect(getAssertionLabel("software_revit")).toBe("软件列表包含 Revit");
    expect(getAssertionLabel("terminal_event")).toBe("返回终止事件");
    expect(getAssertionLabel("future_contract_assertion")).toBe("future_contract_assertion");
  });
});
