import { describe, expect, it } from "vitest";
import { getAssertionLabel, getRiskLabel, getStepTitle } from "./testContract";

describe("formal server test contract labels", () => {
  it("maps the current F2, E2, C2 and S1 contract", () => {
    expect(getStepTitle("F2-12")).toBe("非法 JSON 安全失败");
    expect(getStepTitle("E2-01")).toBe("Executor 与 Revit 状态");
    expect(getStepTitle("C2-03")).toBe("固定只读 Command 执行");
    expect(getStepTitle("S1-03")).toBe("SSE 非法 JSON");
  });

  it("shows readable assertions and hides internal risk enums", () => {
    expect(getAssertionLabel("software_revit")).toBe("软件列表包含 Revit");
    expect(getAssertionLabel("terminal_event")).toBe("返回终止事件");
    expect(getRiskLabel("COMMAND_V2_FIXED_READ_ONLY")).toBe("固定只读 Command");
    expect(getRiskLabel("future_internal_value")).toBe("固定场景");
  });
});
