import { describe, expect, it } from "vitest";
import { countStepStates, formatDuration, getBlockedReasonLabel, getStateLabel, isTerminalState, sortRuns } from "./states";

describe("state helpers", () => {
  it("maps known and unknown states", () => {
    expect(getStateLabel("PASSED")).toBe("通过");
    expect(getStateLabel("INTERRUPTED")).toBe("异常中断");
    expect(getStateLabel("future_state")).toBe("状态未知");
    expect(getBlockedReasonLabel("BLACKBOX_NOT_ENABLED")).toContain("目标访问开关");
    expect(getBlockedReasonLabel("SSE_NEGATIVE_TESTS_NOT_ENABLED")).toContain("SSE");
    expect(getBlockedReasonLabel("SECOND_READONLY_COMMAND_NOT_APPROVED")).toContain("第二个只读");
    expect(getBlockedReasonLabel("SKILL_PACKAGE_METADATA_NOT_CONFIGURED")).toContain("技能包");
    expect(getBlockedReasonLabel("PRECONDITION_NOT_PASSED")).toContain("前置检查");
    expect(getBlockedReasonLabel("AUTHENTICATED_BROWSER_SESSION_REQUIRED")).toContain("持久浏览器");
  });
  it("identifies terminal states and formats duration", () => {
    expect(isTerminalState("FAILED")).toBe(true);
    expect(isTerminalState("INTERRUPTED")).toBe(true);
    expect(isTerminalState("RUNNING")).toBe(false);
    expect(formatDuration(250)).toBe("250 ms");
    expect(formatDuration(1200)).toBe("1.2 秒");
  });
  it("sorts runs and counts steps", () => {
    const runs = [{ run_id: "old", scenario_id: "x", started_at_utc: "2026-01-01T00:00:00Z" }, { run_id: "new", scenario_id: "x", started_at_utc: "2026-01-02T00:00:00Z" }];
    expect(sortRuns(runs).map((run) => run.run_id)).toEqual(["new", "old"]);
    expect(countStepStates([{ state: "PASSED" }, { state: "FAILED" }, { state: "PASSED" }])).toEqual({ PASSED: 2, FAILED: 1 });
  });
});
