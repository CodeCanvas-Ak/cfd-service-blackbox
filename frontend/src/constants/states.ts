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
  INTERRUPTED: "异常中断",
  UNKNOWN: "状态未知",
};

export const blockedReasonLabels: Record<string, string> = {
  AUTHENTICATED_BROWSER_SESSION_REQUIRED: "此受保护场景必须转到持久浏览器 SSO/Django Session 轨道，本机无状态 Runner 不会发送请求。",
  EXECUTOR_OBSERVATION_NOT_ENABLED: "Executor 只读观察未授权。",
  COMMAND_TESTS_NOT_ENABLED: "固定只读 Command 测试未授权。",
  SSE_NEGATIVE_TESTS_NOT_ENABLED: "不含 Prompt 的 SSE 安全负例未授权。",
  AI_COMMAND_ORCHESTRATION_NOT_ENABLED: "AI 命令编排测试未授权。",
  SECOND_READONLY_COMMAND_NOT_APPROVED: "第二个只读 Revit Command 尚未登记批准。",
  SKILL_PACKAGE_METADATA_NOT_CONFIGURED: "Revit 技能包下载契约尚未登记。",
  BLACKBOX_NOT_ENABLED: "目标访问开关未开启。",
  TARGET_URL_NOT_ALLOWED: "目标地址不在批准范围内。",
  TEST_DEVICE_ID_NOT_CONFIGURED: "专用测试设备身份未配置。",
  TEST_DEVICE_ID_INVALID: "专用测试设备身份格式无效。",
  PRECONDITION_NOT_PASSED: "前置检查未通过，后续请求未发送。",
  RUN_ALREADY_ACTIVE: "已有一项检查正在运行。",
};

export const terminalStates = new Set<BlackboxRunState>([
  "PASSED",
  "FAILED",
  "BLOCKED",
  "INCONCLUSIVE",
  "ERROR",
  "CANCELLED",
  "INTERRUPTED",
]);

export function normalizeState(state: string | null | undefined): string {
  return state?.trim().toUpperCase() || "UNKNOWN";
}

export function getStateLabel(state: string | null | undefined): string {
  const normalized = normalizeState(state);
  return stateLabels[normalized] ?? stateLabels.UNKNOWN;
}

export function getBlockedReasonLabel(reason: string | null | undefined): string {
  if (!reason) return "当前现场门禁未满足。";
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
