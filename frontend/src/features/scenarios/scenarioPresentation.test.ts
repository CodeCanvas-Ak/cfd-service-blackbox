import { describe, expect, it } from "vitest";
import { getScenarioPresentation } from "./scenarioPresentation";

const expectedKnownScenarios = {
  "service.blackbox.acceptance-suite.v2": "完整自动检查",
  "service.blackbox.foundation.v3": "基础连接检查",
  "service.blackbox.release-contract.v1": "安装与更新检查",
  "service.blackbox.executor-readonly.v3": "Revit 客户端连接检查",
  "service.blackbox.command-readonly.v3": "Revit 信息读取检查",
  "service.blackbox.sse-negative.v2": "异常请求处理检查",
  "service.blackbox.ai-command-orchestration.v1": "AI 命令编排检查",
  "service.blackbox.ai-service-connectivity.v1": "AI 服务连通性",
  "service.blackbox.command-concurrency.v1": "同一设备命令隔离检查",
  "service.blackbox.ai-command-orchestration.v2": "AI 会话连续性检查",
  "service.blackbox.agent-command-surface.v1": "命令接口安全检查",
  "service.blackbox.revit-command-skill-package.v1": "Revit 命令开发技能包检查",
} as const;

describe("scenario presentation", () => {
  it("uses user-facing copy for every current registered scenario", () => {
    for (const [id, expectedTitle] of Object.entries(expectedKnownScenarios)) {
      const presentation = getScenarioPresentation({
        id,
        title: "服务端技术标题",
        short: "服务端技术短说明",
        description: "服务端技术详情",
      });

      expect(presentation.title).toBe(expectedTitle);
      expect(presentation.description).not.toContain("技术");
    }
  });

  it("falls back to server-owned copy for an unknown scenario", () => {
    expect(getScenarioPresentation({
      id: "service.blackbox.future.v1",
      title: "未来检查",
      short: "面向用户的短说明",
      description: "更长的技术说明",
    })).toEqual({
      title: "未来检查",
      description: "面向用户的短说明",
    });
  });

  it("provides stable fallback copy when an unknown scenario has no usable text", () => {
    expect(getScenarioPresentation({ id: "service.blackbox.unknown", title: "  ", short: "" })).toEqual({
      title: "未命名检查",
      description: "暂无检查说明。",
    });
  });

  it("marks the AI orchestration and skill package scenarios with stable badges", () => {
    expect(getScenarioPresentation({ id: "service.blackbox.ai-command-orchestration.v1" }).badge).toBe("AI · Command");
    expect(getScenarioPresentation({ id: "service.blackbox.ai-service-connectivity.v1" }).badge).toBe("AI 服务");
    expect(getScenarioPresentation({ id: "service.blackbox.revit-command-skill-package.v1" }).badge).toBe("下载契约");
  });
});
