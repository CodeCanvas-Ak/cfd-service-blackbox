import type { BlackboxRun, BlackboxRunState, BlackboxRunStep } from "../api/types";

export const stateLabels: Record<string, string> = {
  READY: "已就绪",
  PASSED: "通过",
  FAILED: "未通过",
  BLOCKED: "暂不可检查",
  INCONCLUSIVE: "待确认",
  ERROR: "读取异常",
  RUNNING: "检查中",
  PENDING: "等待中",
  CANCELLED: "已停止",
  UNKNOWN: "状态未知",
};

export const blockedReasonLabels: Record<string, string> = {
  EXECUTOR_OBSERVATION_NOT_ENABLED: "P1 代码已登记；当前未授权读取 Executor 软件状态。",
  COMMAND_TESTS_NOT_ENABLED: "P1 代码已登记；当前未授权读取 Command Registry。",
  BLACKBOX_NOT_ENABLED: "代码已登记，但黑盒总开关未开启。",
  TARGET_URL_NOT_ALLOWED: "代码已登记，但目标地址未命中固定 allowlist。",
  TEST_DEVICE_ID_NOT_CONFIGURED: "代码已登记，但尚未配置专用测试设备身份。",
  TEST_DEVICE_ID_INVALID: "代码已登记，但专用测试设备身份格式不符合门禁。",
  AI_TESTS_NOT_ENABLED: "AI 场景测试未授权。",
  TEST_CONVERSATION_ID_NOT_CONFIGURED: "尚未配置固定测试会话。",
  BROWSER_TESTS_NOT_ENABLED: "浏览器场景测试未授权。",
};

export const terminalStates = new Set<BlackboxRunState>([
  "PASSED",
  "FAILED",
  "BLOCKED",
  "INCONCLUSIVE",
  "ERROR",
  "CANCELLED",
]);

export function normalizeState(state: string | null | undefined): string {
  return state?.trim().toUpperCase() || "UNKNOWN";
}

export function getStateLabel(state: string | null | undefined): string {
  const normalized = normalizeState(state);
  return stateLabels[normalized] ?? stateLabels.UNKNOWN;
}

export function getBlockedReasonLabel(reason: string | null | undefined): string {
  if (!reason) return "代码已登记；当前现场门禁未满足。";
  return blockedReasonLabels[reason] ?? "当前场景被安全门阻断。";
}

export function isTerminalState(state: string | null | undefined): boolean {
  return terminalStates.has(normalizeState(state) as BlackboxRunState);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString("zh-CN", { hour12: false });
}

export function formatDuration(value: number | null | undefined): string {
  if (value == null || !Number.isFinite(value)) return "—";
  return value < 1000 ? `${value} ms` : `${(value / 1000).toFixed(1)} 秒`;
}

export function sortRuns(runs: BlackboxRun[]): BlackboxRun[] {
  return [...runs].sort((left, right) => {
    const leftTime = Date.parse(left.started_at_utc ?? "");
    const rightTime = Date.parse(right.started_at_utc ?? "");
    return (Number.isNaN(rightTime) ? 0 : rightTime) - (Number.isNaN(leftTime) ? 0 : leftTime);
  });
}

export function countStepStates(steps: BlackboxRunStep[] = []): Record<string, number> {
  return steps.reduce<Record<string, number>>((counts, step) => {
    const state = normalizeState(step.state);
    counts[state] = (counts[state] ?? 0) + 1;
    return counts;
  }, {});
}
