import { describe, expect, it } from "vitest";
import { CHECK_NAMES, STATE_PRESENTATION, formatDuration } from "./statusPresentation";

describe("status presentation", () => {
  it.each([
    ["HEALTHY", "最近检查未发现异常"],
    ["CHECKING", "正在检查"],
    ["ATTENTION", "有项目需要关注"],
    ["UNKNOWN", "当前状态未知"],
  ] as const)("maps %s to plain language", (state, label) => {
    expect(STATE_PRESENTATION[state].label).toBe(label);
  });

  it("formats short and longer durations", () => {
    expect(formatDuration(420)).toBe("420 毫秒");
    expect(formatDuration(2_400)).toBe("2.4 秒");
    expect(formatDuration(65_000)).toBe("1 分 5 秒");
    expect(formatDuration(null)).toBe("暂无");
  });

  it("uses plain language for concurrent-operation isolation", () => {
    expect(CHECK_NAMES["command-isolation"]).toBe("操作结果彼此独立");
  });
});
