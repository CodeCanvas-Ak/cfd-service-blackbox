import type { CheckKey, CheckSourceKind, CheckStep, PublicState } from "./api";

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

export function checkSourceLabel(source: CheckSourceKind | undefined): string | null {
  switch (source) {
    case "SCHEDULED_BATCH": return "本次定时批次";
    case "MONITOR_ROUND": return "同轮监测";
    case "MANUAL_BATCH":
    case "INDEPENDENT_CHECK":
      return null;
    default: return null;
  }
}

interface CheckChainDefinition {
  label: string;
  matches: (name: string) => boolean;
  contents: string[];
}

export interface CheckChainItem {
  label: string;
  state: PublicState;
  contents: string[];
}

const includesAny = (name: string, values: string[]) => values.some((value) => name.includes(value));
const isDownloadProtectionStep = (name: string) => includesAny(name, ["拒绝", "不接受", "错误安装包", "错误更新包", "仅允许下载"]);

const CHECK_CHAIN_DEFINITIONS: Record<CheckKey, CheckChainDefinition[]> = {
  "service-entry": [
    {
      label: "正式入口可访问",
      matches: (name) => includesAny(name, ["正式入口", "产品入口一致性", "入口可访问"]),
      contents: ["检查正式服务地址能否正常打开。", "检查其他产品入口是否仍指向当前正式地址。"],
    },
    { label: "客户端页面可访问", matches: (name) => name.includes("客户端页面"), contents: ["检查客户端页面能否正常打开。"] },
    {
      label: "服务状态与通信正常",
      matches: (name) => includesAny(name, ["服务在线", "服务就绪", "运行服务", "基础通信"]),
      contents: ["检查服务是否在线并已完成启动。", "检查 Agent 是否正常运行。", "检查客户端与服务之间能否正常通信。"],
    },
    {
      label: "异常请求已拦截",
      matches: (name) => includesAny(name, ["未知操作", "未知地址"]),
      contents: ["检查未登记的操作是否不会被执行。", "检查不存在的地址是否不会返回有效内容。"],
    },
  ],
  "install-update": [
    { label: "下载页面可访问", matches: (name) => name.includes("下载页面"), contents: ["检查兼容下载页面能否正常打开。"] },
    {
      label: "安装包可下载",
      matches: (name) => !isDownloadProtectionStep(name) &&
        includesAny(name, ["安装包下载", "历史安装包保持不变", "旧下载链接指向当前安装包"]),
      contents: ["检查正式入口和兼容入口能否下载登记的安装包。"],
    },
    {
      label: "更新包可下载",
      matches: (name) => !isDownloadProtectionStep(name) && includesAny(name, ["更新包下载", "历史更新包保持不变"]),
      contents: ["检查更新包能否正常下载。"],
    },
    {
      label: "版本检查与保护正常",
      matches: (name) => !isDownloadProtectionStep(name) &&
        includesAny(name, ["更新检查", "当前版本", "版本降级", "更新通道", "更新信息隔离", "旧版更新可用"]),
      contents: ["检查有更新时能否给出正确结果。", "检查当前版本不会重复提示、较新版本不会被降级。", "检查未知通道和其他软件的更新不会混入 Revit。"],
    },
    {
      label: "异常下载请求已拦截",
      matches: isDownloadProtectionStep,
      contents: ["检查旧版、未来版本、错误文件名和非公开路径是否不可用。", "检查下载地址是否不接受写入、修改或删除。"],
    },
  ],
  "agent-command": [
    {
      label: "Agent 服务与通信正常",
      matches: (name) => includesAny(name, ["运行服务", "基础通信"]),
      contents: ["检查 Agent 是否在线可用。", "检查客户端与 Agent 之间能否正常通信。"],
    },
    {
      label: "命令能力可读取",
      matches: (name) => includesAny(name, ["可用命令读取", "命令参数说明读取"]),
      contents: ["检查已登记的命令清单能否读取。", "检查命令所需的参数说明是否完整可用。"],
    },
    {
      label: "异常访问已拦截",
      matches: (name) => includesAny(name, ["未知操作", "异常请求处理", "写入拒绝", "文件名拒绝"]),
      contents: ["检查错误或未登记的请求是否不被接受。", "检查兼容下载入口是否拒绝写入和未知文件。"],
    },
  ],
  executor: [
    {
      label: "Revit 客户端已连接",
      matches: (name) => name.includes("客户端状态"),
      contents: ["检查已连接对象是否为 Revit。", "检查 Revit 与 Executor 版本是否符合当前要求。", "检查 Executor 是否在线可用。"],
    },
    {
      label: "可用功能已登记",
      matches: (name) => name.includes("可用功能"),
      contents: ["检查登记的只读命令是否在线可用。", "检查命令是否不包含破坏性能力。", "检查返回信息是否完整且未泄露敏感内容。"],
    },
  ],
  "command-isolation": [
    {
      label: "执行前条件已确认",
      matches: (name) => includesAny(name, ["运行前客户端状态", "运行前命令能力", "并发探测前 Executor 状态", "并发探测前冻结两个只读 Command"]),
      contents: ["检查 Revit 客户端是否在线。", "检查两项登记的只读操作是否均可用。"],
    },
    {
      label: "操作结果隔离检查",
      matches: (name) => includesAny(name, ["检查执行", "第一项只读操作", "第二项只读操作", "并发探测第一个固定只读 Command", "并发探测第二个已批准只读 Command", "并发探测第一个", "并发探测第二个"]),
      contents: ["检查第一项和第二项只读操作是否都能完成。", "检查每项操作是否返回自己的请求编号和结果。", "检查两项结果是否不会串用或互相覆盖。"],
    },
    {
      label: "只读操作已完成",
      matches: (name) => name.includes("检查结果"),
      contents: ["检查登记的只读操作能否完成并返回自身结果。"],
    },
  ],
  "ai-session": [
    {
      label: "AI 完成只读命令调用",
      matches: (name) => includesAny(name, ["AI 只读命令", "AI 编排启动"]),
      contents: [
        "检查 AI 请求能否进入处理流程。",
        "检查 AI 是否只调用已登记的只读命令。",
        "检查命令调用次数和先后顺序是否符合预期。",
        "检查是否形成助手文字和结束结果，且没有自动重试或敏感信息泄露。",
      ],
    },
    {
      label: "会话关联正确",
      matches: (name) => includesAny(name, ["运行前会话记录", "新会话绑定", "会话列表读取"]),
      contents: ["检查本次新会话是否能与已有记录区分并正确关联。"],
    },
    {
      label: "会话消息可确认",
      matches: (name) => name.includes("会话消息确认"),
      contents: ["检查会话中是否记录了用户请求和 AI 回复。"],
    },
  ],
  "ai-service-connectivity": [
    {
      label: "AI 服务连接并返回结果",
      matches: (name) => name.includes("AI 服务连通性"),
      contents: ["检查固定文字请求是否能送达 AI 服务。", "检查服务是否返回可读取、可验证的结果。"],
    },
  ],
  "skill-package": [
    {
      label: "技能包可下载",
      matches: (name) => name === "技能包下载",
      contents: ["检查技能包能否从正式入口正常下载。", "检查下载文件的名称、格式和完整性是否符合登记。"],
    },
    {
      label: "异常和旧入口已拦截",
      matches: (name) => includesAny(name, ["额外访问方式拒绝", "旧技能包入口拒绝"]),
      contents: ["检查下载入口是否只接受正常下载。", "检查旧版入口是否不可用。"],
    },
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

function unassignedCheckContent(checkKey: CheckKey, state: PublicState): string {
  if (checkKey === "command-isolation" && state === "ATTENTION") {
    return "两项只读操作的结果隔离检查未全部通过；请联系维护人员查看后台失败原因和对应请求结果。";
  }
  if (state === "ATTENTION") return "还有一项检查需要关注，请联系维护人员查看后台详情。";
  if (state === "CHECKING") return "还有一项检查仍在进行。";
  if (state === "UNKNOWN") return "还有一项检查暂时没有明确结果。";
  return "还有一项检查已经完成。";
}

function unassignedCheckLabel(checkKey: CheckKey): string {
  if (checkKey === "command-isolation") return "操作结果隔离检查";
  return `${CHECK_NAMES[checkKey]}检查`;
}

export function buildCheckChain(checkKey: CheckKey, steps: CheckStep[]): CheckChainItem[] {
  if (checkKey === "ai-service-connectivity" && steps.some((step) => step.name.startsWith("AI 服务连通性 · "))) {
    const models = steps
      .filter((step) => step.name.startsWith("AI 服务连通性 · "))
      .map((step) => ({
        label: step.name.split(" · ")[1],
        state: step.state,
        contents: ["检查固定文字请求能否送达该模型，并形成可验证的完成结果。"],
      }));
    const evidence = steps.find((step) => step.name === "证据校验" && step.state !== "HEALTHY");
    if (evidence) models.push({ label: "证据校验", state: evidence.state, contents: ["检查记录尚未通过完整性校验，不能据此判为正常。"] });
    return models;
  }
  const assigned = new Set<CheckStep>();
  const items = CHECK_CHAIN_DEFINITIONS[checkKey].flatMap((definition) => {
    const matched = steps.filter((step) => !assigned.has(step) && definition.matches(step.name));
    matched.forEach((step) => assigned.add(step));
    return matched.length > 0
      ? [{ label: definition.label, state: aggregateState(matched), contents: definition.contents }]
      : [];
  });

  const unassignedProblems = steps.filter((step) =>
    !assigned.has(step) && step.name !== "证据校验" && step.state !== "HEALTHY");
  if (unassignedProblems.length > 0) {
    const state = aggregateState(unassignedProblems);
    items.push({
      label: unassignedCheckLabel(checkKey),
      state,
      contents: [unassignedCheckContent(checkKey, state)],
    });
  }

  if (items.length > 0) return items;

  const relevantSteps = steps.filter((step) => step.name !== "证据校验");
  return relevantSteps.length > 0
    ? [{
        label: "主要检查结果",
        state: aggregateState(relevantSteps),
        contents: [CHECK_DESCRIPTIONS[checkKey]],
      }]
    : [];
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
