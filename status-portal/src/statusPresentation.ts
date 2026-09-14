import type { CheckKey, PublicState } from "./api";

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
