export type PublicState = "HEALTHY" | "CHECKING" | "ATTENTION" | "UNKNOWN";

export interface RecentRound {
  state: PublicState;
  checked_at_utc: string | null;
  duration_ms: number | null;
  covered_checks: number;
  total_checks: number;
}

export interface CheckSummary {
  key: CheckKey;
  name: string;
  state: PublicState;
  checked_at_utc: string | null;
  duration_ms: number | null;
  reason: string;
  recent_states: PublicState[];
}

export interface StatusOverview {
  state: PublicState;
  headline: string;
  summary: string;
  source_available: boolean;
  generated_at_utc: string;
  source_data_at_utc: string | null;
  valid_until_utc: string | null;
  last_complete_check_at_utc: string | null;
  covered_checks: number;
  total_checks: number;
  recent_passed_rounds: number;
  recent_round_count: number;
  environment_ready: boolean;
  evidence_healthy: boolean;
  recent_rounds: RecentRound[];
  checks: CheckSummary[];
}

export interface CheckStep {
  name: string;
  state: PublicState;
  explanation: string;
}

export interface CheckDetail extends CheckSummary {
  steps: CheckStep[];
}

export const CHECK_KEYS = [
  "service-entry",
  "install-update",
  "agent-command",
  "executor",
  "command-isolation",
  "ai-session",
  "skill-package",
] as const;

export type CheckKey = (typeof CHECK_KEYS)[number];

const CHECK_KEY_SET = new Set<string>(CHECK_KEYS);

function assertOk(response: Response): Response {
  if (!response.ok) {
    throw new Error(`请求失败（${response.status}）`);
  }
  return response;
}

const PUBLIC_STATES = new Set<PublicState>(["HEALTHY", "CHECKING", "ATTENTION", "UNKNOWN"]);

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isPublicState(value: unknown): value is PublicState {
  return typeof value === "string" && PUBLIC_STATES.has(value as PublicState);
}

function parseCheckSummary(value: unknown): CheckSummary {
  if (!isRecord(value) || typeof value.key !== "string" || !CHECK_KEY_SET.has(value.key) ||
      typeof value.name !== "string" || !isPublicState(value.state) ||
      (value.checked_at_utc !== null && typeof value.checked_at_utc !== "string") ||
      (value.duration_ms !== null && typeof value.duration_ms !== "number") ||
      typeof value.reason !== "string" || !Array.isArray(value.recent_states) ||
      !value.recent_states.every(isPublicState)) {
    throw new Error("状态接口返回格式无效");
  }
  return value as unknown as CheckSummary;
}

function parseOverview(value: unknown): StatusOverview {
  if (!isRecord(value) || !isPublicState(value.state) || typeof value.headline !== "string" ||
      typeof value.summary !== "string" || typeof value.source_available !== "boolean" ||
      typeof value.generated_at_utc !== "string" ||
      (value.source_data_at_utc !== null && typeof value.source_data_at_utc !== "string") ||
      (value.valid_until_utc !== null && typeof value.valid_until_utc !== "string") ||
      (value.last_complete_check_at_utc !== null && typeof value.last_complete_check_at_utc !== "string") ||
      typeof value.covered_checks !== "number" || typeof value.total_checks !== "number" ||
      typeof value.recent_passed_rounds !== "number" || typeof value.recent_round_count !== "number" ||
      typeof value.environment_ready !== "boolean" || typeof value.evidence_healthy !== "boolean" ||
      !Array.isArray(value.recent_rounds) || !value.recent_rounds.every((round) =>
        isRecord(round) && isPublicState(round.state) &&
        (round.checked_at_utc === null || typeof round.checked_at_utc === "string") &&
        (round.duration_ms === null || typeof round.duration_ms === "number") &&
        typeof round.covered_checks === "number" && typeof round.total_checks === "number") ||
      !Array.isArray(value.checks)) {
    throw new Error("状态接口返回格式无效");
  }
  return { ...value, checks: value.checks.map(parseCheckSummary) } as unknown as StatusOverview;
}

function parseCheckDetail(value: unknown): CheckDetail {
  if (!isRecord(value) || !Array.isArray(value.steps)) throw new Error("检查详情返回格式无效");
  const summary = parseCheckSummary(value);
  if (!value.steps.every((step) => isRecord(step) && typeof step.name === "string" &&
      isPublicState(step.state) && typeof step.explanation === "string")) {
    throw new Error("检查详情返回格式无效");
  }
  return { ...summary, steps: value.steps as CheckDetail["steps"] };
}

export async function getStatusOverview(signal?: AbortSignal): Promise<StatusOverview> {
  const response = assertOk(
    await fetch("/api/v1/status-overview", {
      method: "GET",
      credentials: "omit",
      headers: { Accept: "application/json" },
      signal,
    }),
  );
  return parseOverview(await response.json());
}

export async function getCheckDetail(key: CheckKey, signal?: AbortSignal): Promise<CheckDetail> {
  if (!CHECK_KEY_SET.has(key)) {
    throw new Error("未知检查项");
  }

  const response = assertOk(
    await fetch(`/api/v1/checks/${encodeURIComponent(key)}`, {
      method: "GET",
      credentials: "omit",
      headers: { Accept: "application/json" },
      signal,
    }),
  );
  return parseCheckDetail(await response.json());
}
