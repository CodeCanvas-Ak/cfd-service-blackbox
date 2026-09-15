import { describe, expect, it } from "vitest";
import { buildCheckChain, CHECK_NAMES, STATE_PRESENTATION, formatDuration } from "./statusPresentation";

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

  it("condenses installation checks into a short business chain", () => {
    const steps = [
      "兼容下载页面",
      "正式安装包下载",
      "兼容安装包下载",
      "更新包下载",
      "可用更新检查",
      "当前版本检查",
      "版本降级保护",
      "旧版安装包拒绝",
      "正式安装包不接受提交内容",
      "更新包不接受删除内容",
      "证据校验",
    ].map((name) => ({ name, state: "HEALTHY" as const, explanation: "技术说明" }));

    expect(buildCheckChain("install-update", steps)).toEqual([
      { label: "下载页面可访问", state: "HEALTHY" },
      { label: "安装包可下载", state: "HEALTHY" },
      { label: "更新包可下载", state: "HEALTHY" },
      { label: "版本检查与保护正常", state: "HEALTHY" },
      { label: "异常下载请求已拦截", state: "HEALTHY" },
    ]);
  });

  it("keeps an unmapped problem visible after condensing the chain", () => {
    const steps = [
      { name: "正式安装包下载", state: "HEALTHY" as const, explanation: "" },
      { name: "新增安全环节", state: "ATTENTION" as const, explanation: "" },
    ];

    expect(buildCheckChain("install-update", steps)).toContainEqual({
      label: "其他检查环节",
      state: "ATTENTION",
    });
  });
});
