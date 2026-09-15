import type { CheckKey, CheckStep, PublicState } from "./api";

export const CHECK_NAMES: Record<CheckKey, string> = {
  "service-entry": "服务入口",
  "install-update": "安装与更新",
  "agent-command": "Agent 与命令",
  executor: "Executor 运行",
  "command-isolation": "操作结果彼此独立",
  "ai-session": "AI 会话链路",
  "ai-service-connectivity": "AI 服务连通性",
  "skill-package": "技能包可用性",
};

export const CHECK_DESCRIPTIONS: Record<CheckKey, string> = {
  "service-entry": "确认正式服务入口、客户端页面和基础接口能够正常访问。",
  "install-update": "确认安装包和更新包可以安全下载，版本检查与异常访问拦截符合预期。",
  "agent-command": "确认 Agent 保持在线，并能接收和识别已登记的只读命令。",
  executor: "确认 Revit Executor 已连接、完成注册，并能提供登记的可用功能。",
  "command-isolation": "确认并行执行的命令互不干扰，每个请求都能返回自己的结果。",
  "ai-session": "确认 AI 会话能够按预期完成只读命令调用并返回结果。",
  "ai-service-connectivity": "确认 AI 服务可以连接，并能返回可验证的文字结果。",
  "skill-package": "确认命令开发技能包可以下载，旧入口和异常访问会被安全拦截。",
};

interface CheckChainDefinition {
  label: string;
  matches: (name: string) => boolean;
}

export interface CheckChainItem {
  label: string;
  state: PublicState;
}

const includesAny = (name: string, values: string[]) => values.some((value) => name.includes(value));

const CHECK_CHAIN_DEFINITIONS: Record<CheckKey, CheckChainDefinition[]> = {
  "service-entry": [
    { label: "正式入口可访问", matches: (name) => includesAny(name, ["正式入口", "产品入口一致性", "入口可访问"]) },
    { label: "客户端页面可访问", matches: (name) => name.includes("客户端页面") },
    { label: "服务状态与通信正常", matches: (name) => includesAny(name, ["服务在线", "服务就绪", "运行服务", "基础通信"]) },
    { label: "异常请求已拦截", matches: (name) => includesAny(name, ["未知操作", "未知地址"]) },
  ],
  "install-update": [
    { label: "下载页面可访问", matches: (name) => name.includes("下载页面") },
    { label: "安装包可下载", matches: (name) => name.includes("安装包下载") && !name.includes("拒绝") },
    { label: "更新包可下载", matches: (name) => name === "更新包下载" },
    { label: "版本检查与保护正常", matches: (name) => includesAny(name, ["更新检查", "当前版本", "版本降级", "更新通道", "AutoCAD"]) },
    { label: "异常下载请求已拦截", matches: (name) => includesAny(name, ["拒绝", "不接受", "错误安装包", "错误更新包"]) },
  ],
  "agent-command": [
    { label: "Agent 服务在线", matches: (name) => name.includes("运行服务") },
    { label: "基础通信正常", matches: (name) => name.includes("基础通信") },
    { label: "未知操作已拦截", matches: (name) => name.includes("未知操作") },
  ],
  executor: [
    { label: "Revit 客户端已连接", matches: (name) => name.includes("客户端状态") },
    { label: "可用功能已登记", matches: (name) => name.includes("可用功能") },
  ],
  "command-isolation": [
    { label: "并行命令结果互不干扰", matches: (name) => name.includes("检查结果") },
  ],
  "ai-session": [
    { label: "AI 完成只读命令调用", matches: (name) => name.includes("AI 只读命令") },
  ],
  "ai-service-connectivity": [
    { label: "AI 服务连接并返回结果", matches: (name) => name.includes("AI 服务连通性") },
  ],
  "skill-package": [
    { label: "技能包可下载", matches: (name) => name === "技能包下载" },
    { label: "异常和旧入口已拦截", matches: (name) => includesAny(name, ["额外访问方式拒绝", "旧技能包入口拒绝"]) },
  ],
};

const STATE_PRIORITY: Record<PublicState, number> = {
  HEALTHY: 0,
  CHECKING: 1,
  UNKNOWN: 2,
  ATTENTION: 3,
};

function aggregateState(steps: CheckStep[]): PublicState {
  return steps.reduce<PublicState>(
    (current, step) => STATE_PRIORITY[step.state] > STATE_PRIORITY[current] ? step.state : current,
    "HEALTHY",
  );
}

export function buildCheckChain(checkKey: CheckKey, steps: CheckStep[]): CheckChainItem[] {
  const assigned = new Set<CheckStep>();
  const items = CHECK_CHAIN_DEFINITIONS[checkKey].flatMap((definition) => {
    const matched = steps.filter((step) => !assigned.has(step) && definition.matches(step.name));
    matched.forEach((step) => assigned.add(step));
    return matched.length > 0 ? [{ label: definition.label, state: aggregateState(matched) }] : [];
  });

  const unassignedProblems = steps.filter((step) =>
    !assigned.has(step) && step.name !== "证据校验" && step.state !== "HEALTHY");
  if (unassignedProblems.length > 0) {
    items.push({ label: "其他检查环节", state: aggregateState(unassignedProblems) });
  }

  if (items.length > 0) return items;

  return steps
    .filter((step) => step.name !== "证据校验")
    .slice(0, 3)
    .map((step) => ({ label: step.name, state: step.state }));
}

export const STATE_PRESENTATION: Record<
  PublicState,
  { label: string; shortLabel: string; tone: string }
> = {
  HEALTHY: { label: "最近检查未发现异常", shortLabel: "正常", tone: "healthy" },
  CHECKING: { label: "正在检查", shortLabel: "检查中", tone: "checking" },
  ATTENTION: { label: "有项目需要关注", shortLabel: "需关注", tone: "attention" },
  UNKNOWN: { label: "当前状态未知", shortLabel: "未知", tone: "unknown" },
};

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return "暂无";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "暂无";
  return new Intl.DateTimeFormat("zh-CN", {
    timeZone: "Asia/Shanghai",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false,
  }).format(date);
}

export function toShanghaiDateKey(value: string | null | undefined): string | null {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone: "Asia/Shanghai",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).formatToParts(date);
  const get = (type: Intl.DateTimeFormatPartTypes) => parts.find((part) => part.type === type)?.value;
  const year = get("year");
  const month = get("month");
  const day = get("day");
  return year && month && day ? `${year}-${month}-${day}` : null;
}

export function formatDuration(value: number | null | undefined): string {
  if (value == null || value < 0) return "暂无";
  if (value < 1000) return `${Math.round(value)} 毫秒`;
  if (value < 60_000) return `${(value / 1000).toFixed(value < 10_000 ? 1 : 0)} 秒`;
  const minutes = Math.floor(value / 60_000);
  const seconds = Math.round((value % 60_000) / 1000);
  return `${minutes} 分 ${seconds} 秒`;
}
