import type { BlackboxScenario } from "../../api/types";

export interface ScenarioPresentation {
  title: string;
  description: string;
  badge?: string;
}

const knownScenarios: Readonly<Record<string, ScenarioPresentation>> = {
  "service.blackbox.acceptance-suite.v2": {
    title: "完整自动检查",
    description: "一次检查基础连接、安装与更新、Revit 客户端连接和信息读取。",
  },
  "service.blackbox.foundation.v3": {
    title: "基础连接检查",
    description: "检查服务入口、运行状态和基础通信是否正常。",
  },
  "service.blackbox.release-contract.v1": {
    title: "安装与更新检查",
    description: "检查安装包、更新包和版本更新是否正常。",
  },
  "service.blackbox.executor-readonly.v3": {
    title: "Revit 客户端连接检查",
    description: "检查 Revit 客户端版本、在线状态和可用功能。",
  },
  "service.blackbox.command-readonly.v3": {
    title: "Revit 信息读取检查",
    description: "检查系统能否安全读取当前 Revit 文档的基本信息。",
  },
  "service.blackbox.sse-negative.v2": {
    title: "异常请求处理检查",
    description: "检查空请求和格式错误请求是否被安全处理。",
  },
  "service.blackbox.ai-command-orchestration.v1": {
    title: "AI 命令编排检查",
    description: "检查 AI 会话能否按登记顺序编排两个只读 Revit 命令并完成会话持久化。",
    badge: "AI · Command",
  },
  "service.blackbox.ai-service-connectivity.v1": {
    title: "AI 服务连通性",
    description: "检查登记的 AI 服务 Responses 接口是否可连通并返回可验证结果。",
    badge: "AI 服务",
  },
  "service.blackbox.command-concurrency.v1": {
    title: "同一设备命令隔离检查",
    description: "检查同一台设备上的只读命令是否保持独立、互不干扰。",
  },
  "service.blackbox.ai-command-orchestration.v2": {
    title: "AI 会话连续性检查",
    description: "检查 AI 命令执行后能否准确关联新会话，并读取对应消息。",
    badge: "AI 会话",
  },
  "service.blackbox.agent-command-surface.v1": {
    title: "命令接口安全检查",
    description: "检查外部命令接口的固定格式、下载入口和非法请求处理。",
  },
  "service.blackbox.revit-command-skill-package.v1": {
    title: "Revit 命令开发技能包检查",
    description: "检查固定下载接口是否返回符合契约的非空 Revit 命令开发技能包。",
    badge: "下载契约",
  },
};

type ScenarioPresentationSource = Pick<BlackboxScenario, "id" | "title" | "short" | "description">;

export function getScenarioPresentation(scenario: ScenarioPresentationSource): ScenarioPresentation {
  const known = knownScenarios[scenario.id];
  if (known) return known;

  const title = scenario.title?.trim() || scenario.short?.trim() || "未命名检查";
  const description = scenario.short?.trim() || scenario.description?.trim() || "暂无检查说明。";
  return { title, description };
}
