import type { BlackboxErrorPayload } from "./types";

export class ApiError extends Error {
  readonly status: number;
  readonly payload: BlackboxErrorPayload | null;

  constructor(message: string, status: number, payload: BlackboxErrorPayload | null = null) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.payload = payload;
  }
}

export async function requestJson<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await fetch(path, {
    ...init,
    headers: {
      Accept: "application/json",
      ...(init.body ? { "Content-Type": "application/json" } : {}),
      ...init.headers,
    },
    cache: "no-store",
  });

  const raw = await response.text();
  let payload: unknown = null;
  if (raw) {
    try {
      payload = JSON.parse(raw) as unknown;
    } catch {
      payload = null;
    }
  }

  if (!response.ok) {
    const errorPayload = isRecord(payload) ? (payload as BlackboxErrorPayload) : null;
    const message = errorPayload?.message ?? `请求失败（HTTP ${response.status}）。`;
    throw new ApiError(message, response.status, errorPayload);
  }

  return payload as T;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}
