export type PublicState = "HEALTHY" | "CHECKING" | "ATTENTION" | "UNKNOWN";
export type CheckSourceKind = "SCHEDULED_BATCH" | "MONITOR_ROUND" | "MANUAL_BATCH" | "INDEPENDENT_CHECK" | "NONE" | "UNKNOWN";

export const AUTHENTICATED_BROWSER_RESULTS = [
  "Pass",
  "Fail",
  "Not configured",
  "Re-authentication required",
  "Not authorized",
  "Deferred by design",
] as const;

export type AuthenticatedBrowserResult = (typeof AUTHENTICATED_BROWSER_RESULTS)[number];
export type AuthenticatedBrowserSessionState =
  | "NOT_CHECKED"
  | "AUTHENTICATED"
  | "REAUTHENTICATION_REQUIRED"
  | "NOT_AUTHORIZED"
  | "ERROR";

export interface AuthenticatedBrowserStatus {
  session_verification?: { observed_at_utc: string; state: "HEALTHY" | "ATTENTION" | "UNKNOWN" } | null;
  result: AuthenticatedBrowserResult;
  observed_at_utc: string | null;
  target_accessed: boolean;
  profile_configured: boolean;
  session_state: AuthenticatedBrowserSessionState;
  surface: {
    unauthenticated_gate_checked: boolean;
    unauthenticated_gate_passed: boolean;
    authenticated_floating_checked: boolean;
    authenticated_floating_visible: boolean;
  };
  identity: {
    authenticated: boolean;
    account_present: boolean;
    device_present: boolean;
  };
  ai: {
    request_sent: boolean;
    sse_started: boolean;
    terminal_received: boolean;
    tool_call_detected: boolean;
    provider_or_key_input_required: boolean;
    conversation_restored: boolean;
  };
  failure_stage: string | null;
  summary: string;
}

export interface StatusHistoryDay {
  date: string;
  state: PublicState;
  total_runs: number;
  healthy_runs: number;
  attention_runs: number;
  checking_runs: number;
  unknown_runs: number;
}

export interface StatusHistoryRunCheck {
  key: CheckKey | "sso-authentication" | "batch-result";
  name: string;
  state: PublicState;
  models?: AiModelState[];
}

export const AI_MODELS = [
  { key: "gpt-5.6-sol", name: "GPT-5.6 Sol" },
  { key: "gpt-5.6-terra", name: "GPT-5.6 Terra" },
  { key: "gpt-5.6-luna", name: "GPT-5.6 Luna" },
  { key: "gpt-6-astra", name: "GPT-6 Astra" },
  { key: "gpt-6-sol", name: "GPT-6 Sol" },
  { key: "gpt-6-luna", name: "GPT-6 Luna" },
  { key: "gpt-6.1-sol", name: "GPT-6.1 Sol" },
  // Keep the public key stable for historical runs; the active probe uses
  // the API id deepseek-flash.
  { key: "deepseek-chat", name: "DeepSeek V4.1 Flash" },
] as const;

export type AiModelKey = (typeof AI_MODELS)[number]["key"];
export interface AiModelState {
  key: AiModelKey;
  name: string;
  state: PublicState;
}

export interface StatusHistoryRun {
  started_at_utc: string | null;
  ended_at_utc: string | null;
  state: PublicState;
  checks: StatusHistoryRunCheck[];
}

export interface StatusCheckAssertion {
  label: string;
  state: PublicState;
  explanation: string;
}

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
  source_kind?: CheckSourceKind;
  recent_states: PublicState[];
  history_days?: StatusHistoryDay[];
  models?: AiModelState[];
}

export interface QuickTestRun {
  run_id: string;
  scenario_id?: string;
  state?: string;
  started_at_utc?: string | null;
  ended_at_utc?: string | null;
  message?: string | null;
  [key: string]: unknown;
}

export interface QuickTestStatus {
  available: boolean;
  retry_after_seconds: number;
}

export class QuickTestApiError extends Error {
  readonly status: number;
  readonly code: string | null;
  readonly retryAfterSeconds: number | null;

  constructor(status: number, message: string, code: string | null = null, retryAfterSeconds: number | null = null) {
    super(message);
    this.name = "QuickTestApiError";
    this.status = status;
    this.code = code;
    this.retryAfterSeconds = retryAfterSeconds;
  }
}

export interface ScheduledPlanStatus {
  state: PublicState;
  checked_at_utc: string | null;
  evidence_verified: boolean;
  summary: string;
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
  history_runs?: StatusHistoryRun[];
  checks: CheckSummary[];
  history_days?: StatusHistoryDay[];
  authenticated_browser: AuthenticatedBrowserStatus | null;
  scheduled_plan?: ScheduledPlanStatus | null;
}

export interface CheckStep {
  name: string;
  state: PublicState;
  explanation: string;
  assertions?: StatusCheckAssertion[];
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
  "ai-service-connectivity",
  "skill-package",
] as const;

export type CheckKey = (typeof CHECK_KEYS)[number];

const CHECK_KEY_SET = new Set<string>(CHECK_KEYS);
const HISTORY_CHECK_KEY_SET = new Set<string>([...CHECK_KEYS, "sso-authentication", "batch-result"]);

function assertOk(response: Response): Response {
  if (!response.ok) {
    throw new Error(`请求失败（${response.status}）`);
  }
  return response;
}

function parseQuickTestRun(value: unknown): QuickTestRun {
  const candidate = isRecord(value) && isRecord(value.run) ? value.run : value;
  if (!isRecord(candidate) || typeof candidate.run_id !== "string" || candidate.run_id.length === 0)
    throw new Error("状态服务返回的一键测试摘要不完整。");
  return candidate as QuickTestRun;
}

async function requestQuickTest<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, {
    ...init,
    credentials: "same-origin",
    headers: { Accept: "application/json", ...init?.headers },
  });
  if (!response.ok) {
    let payload: unknown = null;
    try { payload = await response.json(); } catch { /* keep status-only message */ }
    const record = isRecord(payload) ? payload : null;
    const code = typeof record?.code === "string" ? record.code : null;
    const retryAfter = typeof record?.retry_after_seconds === "number" ? record.retry_after_seconds : null;
    const message = typeof record?.message === "string" ? record.message : `一键测试请求失败（${response.status}）`;
    throw new QuickTestApiError(response.status, message, code, retryAfter);
  }
  return await response.json() as T;
}

const PUBLIC_STATES = new Set<PublicState>(["HEALTHY", "CHECKING", "ATTENTION", "UNKNOWN"]);
const AUTHENTICATED_BROWSER_RESULT_SET = new Set<string>(AUTHENTICATED_BROWSER_RESULTS);
const AUTHENTICATED_BROWSER_SESSION_STATE_SET = new Set<string>([
  "NOT_CHECKED",
  "AUTHENTICATED",
  "REAUTHENTICATION_REQUIRED",
  "NOT_AUTHORIZED",
  "ERROR",
]);

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isPublicState(value: unknown): value is PublicState {
  return typeof value === "string" && PUBLIC_STATES.has(value as PublicState);
}

function hasExactKeys(value: Record<string, unknown>, expectedKeys: string[]): boolean {
  const actualKeys = Object.keys(value).sort();
  return actualKeys.length === expectedKeys.length &&
    actualKeys.every((key, index) => key === [...expectedKeys].sort()[index]);
}

function isBoundedText(value: unknown, maximumLength: number): value is string {
  return typeof value === "string" && value.length > 0 && value.length <= maximumLength;
}

function parseAuthenticatedBrowserStatus(value: unknown): AuthenticatedBrowserStatus | null {
  if (value === null) return null;
  if (!isRecord(value) || !hasExactKeys(value, [
    "result", "observed_at_utc", "target_accessed", "profile_configured", "session_state",
    "surface", "identity", "ai", "failure_stage", "summary",
    ...(isRecord(value) && Object.hasOwn(value, "session_verification") ? ["session_verification"] : []),
  ]) || typeof value.result !== "string" || !AUTHENTICATED_BROWSER_RESULT_SET.has(value.result) ||
      (value.observed_at_utc !== null && !isBoundedText(value.observed_at_utc, 80)) ||
      typeof value.target_accessed !== "boolean" || typeof value.profile_configured !== "boolean" ||
      typeof value.session_state !== "string" || !AUTHENTICATED_BROWSER_SESSION_STATE_SET.has(value.session_state) ||
      !isRecord(value.surface) || !hasExactKeys(value.surface, [
        "unauthenticated_gate_checked", "unauthenticated_gate_passed",
        "authenticated_floating_checked", "authenticated_floating_visible",
      ]) || typeof value.surface.unauthenticated_gate_checked !== "boolean" ||
      typeof value.surface.unauthenticated_gate_passed !== "boolean" ||
      typeof value.surface.authenticated_floating_checked !== "boolean" ||
      typeof value.surface.authenticated_floating_visible !== "boolean" ||
      !isRecord(value.identity) || !hasExactKeys(value.identity, ["authenticated", "account_present", "device_present"]) ||
      typeof value.identity.authenticated !== "boolean" || typeof value.identity.account_present !== "boolean" ||
      typeof value.identity.device_present !== "boolean" ||
      !isRecord(value.ai) || !hasExactKeys(value.ai, [
        "request_sent", "sse_started", "terminal_received", "tool_call_detected",
        "provider_or_key_input_required", "conversation_restored",
      ]) || typeof value.ai.request_sent !== "boolean" || typeof value.ai.sse_started !== "boolean" ||
      typeof value.ai.terminal_received !== "boolean" || typeof value.ai.tool_call_detected !== "boolean" ||
      typeof value.ai.provider_or_key_input_required !== "boolean" || typeof value.ai.conversation_restored !== "boolean" ||
      (value.failure_stage !== null && !isBoundedText(value.failure_stage, 80)) ||
      !isBoundedText(value.summary, 300)) {
    throw new Error("认证监测状态返回格式无效");
  }
  if (value.session_verification !== undefined && value.session_verification !== null) {
    const verification = value.session_verification;
    if (!isRecord(verification) || !hasExactKeys(verification, ["observed_at_utc", "state"]) ||
        !isBoundedText(verification.observed_at_utc, 80) || !Number.isFinite(Date.parse(verification.observed_at_utc)) ||
        typeof verification.state !== "string" || !["HEALTHY", "ATTENTION", "UNKNOWN"].includes(verification.state)) {
      throw new Error("认证监测状态返回格式无效");
    }
  }
  return value as unknown as AuthenticatedBrowserStatus;
}

function parseHistoryDays(value: unknown): StatusHistoryDay[] {
  if (value === undefined) return [];
  if (!Array.isArray(value)) throw new Error("状态接口返回格式无效");
  const isCount = (count: unknown): count is number => typeof count === "number" && Number.isFinite(count) && count >= 0;
  if (!value.every((day) => isRecord(day) && typeof day.date === "string" &&
      /^\d{4}-\d{2}-\d{2}$/.test(day.date) && isPublicState(day.state) &&
      isCount(day.total_runs) && isCount(day.healthy_runs) && isCount(day.attention_runs) &&
      isCount(day.checking_runs) && isCount(day.unknown_runs))) {
    throw new Error("状态接口返回格式无效");
  }
  return value as StatusHistoryDay[];
}

function parseHistoryRuns(value: unknown): StatusHistoryRun[] {
  if (value === undefined) return [];
  if (!Array.isArray(value)) throw new Error("状态接口返回格式无效");
  if (!value.every((run) => isRecord(run) &&
      (run.started_at_utc === null || typeof run.started_at_utc === "string") &&
      (run.ended_at_utc === null || typeof run.ended_at_utc === "string") &&
      isPublicState(run.state) && Array.isArray(run.checks) &&
      run.checks.every((check) => isRecord(check) && typeof check.key === "string" && HISTORY_CHECK_KEY_SET.has(check.key) &&
        typeof check.name === "string" && isPublicState(check.state) &&
        (check.models === undefined || (check.key === "ai-service-connectivity" && validAiModels(check.models)))))) {
    throw new Error("状态接口返回格式无效");
  }
  return value as StatusHistoryRun[];
}

function validAiModels(value: unknown): value is AiModelState[] {
  return Array.isArray(value) && value.length === AI_MODELS.length &&
    value.every((model, index) => isRecord(model) &&
      model.key === AI_MODELS[index].key && model.name === AI_MODELS[index].name && isPublicState(model.state));
}

function parseAssertions(value: unknown): StatusCheckAssertion[] {
  if (value === undefined) return [];
  if (!Array.isArray(value) || !value.every((assertion) => isRecord(assertion) &&
      typeof assertion.label === "string" && isPublicState(assertion.state) &&
      typeof assertion.explanation === "string")) {
    throw new Error("检查详情返回格式无效");
  }
  return value as StatusCheckAssertion[];
}

function parseCheckSummary(value: unknown): CheckSummary {
  if (!isRecord(value) || typeof value.key !== "string" || !CHECK_KEY_SET.has(value.key) ||
      typeof value.name !== "string" || !isPublicState(value.state) ||
      (value.checked_at_utc !== null && typeof value.checked_at_utc !== "string") ||
      (value.duration_ms !== null && typeof value.duration_ms !== "number") ||
      typeof value.reason !== "string" ||
      (value.source_kind !== undefined && (typeof value.source_kind !== "string" ||
        !["SCHEDULED_BATCH", "MONITOR_ROUND", "MANUAL_BATCH", "INDEPENDENT_CHECK", "NONE"].includes(value.source_kind))) ||
      !Array.isArray(value.recent_states) ||
      !value.recent_states.every(isPublicState) ||
      (value.models !== undefined && (value.key !== "ai-service-connectivity" || !validAiModels(value.models)))) {
    throw new Error("状态接口返回格式无效");
  }
  return {
    ...value,
    source_kind: value.source_kind === undefined ? "UNKNOWN" : value.source_kind,
    history_days: parseHistoryDays(value.history_days),
  } as unknown as CheckSummary;
}

function parseScheduledPlan(value: unknown): ScheduledPlanStatus | null {
  if (value === undefined || value === null) return null;
  if (!isRecord(value) || !isPublicState(value.state) ||
      (value.checked_at_utc !== null && typeof value.checked_at_utc !== "string") ||
      typeof value.evidence_verified !== "boolean" || typeof value.summary !== "string") {
    throw new Error("定时计划状态格式无效");
  }
  return value as unknown as ScheduledPlanStatus;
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
  return {
    ...value,
    checks: value.checks.map(parseCheckSummary),
    history_days: parseHistoryDays(value.history_days),
    history_runs: parseHistoryRuns(value.history_runs),
    authenticated_browser: parseAuthenticatedBrowserStatus(value.authenticated_browser),
    scheduled_plan: parseScheduledPlan(value.scheduled_plan),
  } as unknown as StatusOverview;
}

function parseCheckDetail(value: unknown): CheckDetail {
  if (!isRecord(value) || !Array.isArray(value.steps)) throw new Error("检查详情返回格式无效");
  const summary = parseCheckSummary(value);
  if (!value.steps.every((step) => isRecord(step) && typeof step.name === "string" &&
      isPublicState(step.state) && typeof step.explanation === "string")) {
    throw new Error("检查详情返回格式无效");
  }
  return {
    ...summary,
    steps: value.steps.map((step) => ({
      ...(step as object),
      assertions: parseAssertions((step as Record<string, unknown>).assertions),
    })) as CheckDetail["steps"],
  };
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

export async function getQuickTestStatus(): Promise<QuickTestStatus> {
  const value = await requestQuickTest<unknown>("/api/quick-test/status");
  if (!isRecord(value) || typeof value.available !== "boolean" ||
      typeof value.retry_after_seconds !== "number" || !Number.isInteger(value.retry_after_seconds) || value.retry_after_seconds < 0) {
    throw new Error("状态服务返回的一键测试状态不完整。");
  }
  return value as unknown as QuickTestStatus;
}

export async function startQuickTest(): Promise<QuickTestRun> {
  return parseQuickTestRun(await requestQuickTest<unknown>("/api/quick-test", { method: "POST" }));
}

export async function getQuickTestRun(runId: string): Promise<QuickTestRun> {
  if (!/^[A-Za-z0-9._:-]{1,128}$/.test(runId)) {
    throw new Error("无效的一键测试 run_id");
  }
  return parseQuickTestRun(await requestQuickTest<unknown>(`/api/runs/${encodeURIComponent(runId)}`));
}
