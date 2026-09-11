import fs from "node:fs";
import path from "node:path";
import playwright from "../frontend/node_modules/playwright/index.js";

const { chromium } = playwright;
const BASE_URL = "http://xza000766616.lhwork.net";
const PROFILE_ENV = "CFD_MONITOR_PROFILE_DIR";

function fail(code, type) {
  return { transport_succeeded: false, status_code: null, content_type: null, response_bytes: 0,
    body: "", failure_code: code, failure_type: type, body_truncated: false };
}

function validPath(value) {
  if (typeof value !== "string" || !value.startsWith("/") || value.includes("\\") || value.includes("..") || value.includes("://") || value.includes("#")) return false;
  try {
    const decoded = decodeURIComponent(value);
    return !decoded.includes("\\") && !decoded.includes("..") && !decoded.includes("://");
  } catch { return false; }
}

async function readBody(response, maxBytes, captureBody) {
  const reader = response.body?.getReader();
  if (!reader) return { bytes: 0, body: "", truncated: false };
  const chunks = [];
  let bytes = 0;
  let truncated = false;
  while (true) {
    const next = await reader.read();
    if (next.done) break;
    const value = next.value || new Uint8Array();
    bytes += value.byteLength;
    if (captureBody && !truncated) {
      const remaining = Math.max(0, maxBytes - chunks.reduce((sum, item) => sum + item.byteLength, 0));
      if (value.byteLength <= remaining) chunks.push(value);
      else {
        if (remaining > 0) chunks.push(value.slice(0, remaining));
        truncated = true;
      }
    } else if (!captureBody && bytes > maxBytes) {
      truncated = true;
    }
  }
  const body = captureBody ? new TextDecoder().decode(merge(chunks)) : "";
  return { bytes, body, truncated };
}

function merge(chunks) {
  const total = chunks.reduce((sum, item) => sum + item.byteLength, 0);
  const result = new Uint8Array(total);
  let offset = 0;
  for (const chunk of chunks) { result.set(chunk, offset); offset += chunk.byteLength; }
  return result;
}

async function execute(request) {
  const profile = process.env[PROFILE_ENV];
  if (!profile || !path.isAbsolute(profile) || path.parse(path.resolve(profile)).root === path.resolve(profile)) return fail("AUTHENTICATED_BROWSER_SESSION_REQUIRED", "ProfileNotConfigured");
  if (!validPath(request.path)) return fail("TARGET_PATH_NOT_ALLOWED", "InvalidPath");
  const method = typeof request.method === "string" ? request.method.toUpperCase() : "";
  if (!["GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS", "HEAD"].includes(method)) return fail("TARGET_METHOD_NOT_ALLOWED", "InvalidMethod");
  const target = new URL(request.path, BASE_URL);
  if (target.origin !== BASE_URL) return fail("TARGET_PATH_NOT_ALLOWED", "InvalidAuthority");
  let context;
  let stage = "launch";
  try {
    context = await chromium.launchPersistentContext(profile, {
      channel: "msedge", headless: true, args: ["--no-proxy-server"],
    });
    stage = "navigate";
    const page = context.pages()[0] || await context.newPage();
    await page.goto(`${BASE_URL}/floating.html`, { waitUntil: "domcontentloaded", timeout: Math.max(5_000, (request.timeout_seconds || 30) * 1_000) });
    stage = "fetch";
    const result = await page.evaluate(async ({ url, method, body, includeDeviceIdentity, deviceIdentity, includeFloatingClientHeader, timeoutSeconds, maxResponseBytes, captureBody }) => {
      const headers = {};
      if (body != null) headers["Content-Type"] = "application/json";
      if (includeFloatingClientHeader) headers["X-CFD-Client"] = "floating-ui";
      if (includeDeviceIdentity && typeof deviceIdentity === "string" && deviceIdentity) headers["X-Device-MAC"] = deviceIdentity;
      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), Math.max(1, timeoutSeconds || 30) * 1_000);
      try {
        const response = await fetch(url, { method, body: body ?? undefined, credentials: "same-origin", headers, signal: controller.signal });
        const reader = response.body?.getReader();
        const chunks = [];
        let bytes = 0;
        let truncated = false;
        while (reader) {
          const next = await reader.read();
          if (next.done) break;
          const value = next.value || new Uint8Array();
          bytes += value.byteLength;
          if (captureBody && !truncated) {
            const used = chunks.reduce((sum, item) => sum + item.byteLength, 0);
            const remaining = Math.max(0, maxResponseBytes - used);
            if (value.byteLength <= remaining) chunks.push(value);
            else { if (remaining > 0) chunks.push(value.slice(0, remaining)); truncated = true; }
          } else if (!captureBody && bytes > maxResponseBytes) truncated = true;
        }
        const bodyBytes = chunks.reduce((sum, item) => sum + item.byteLength, 0);
        const merged = new Uint8Array(bodyBytes);
        let offset = 0;
        for (const chunk of chunks) { merged.set(chunk, offset); offset += chunk.byteLength; }
        return {
          transport_succeeded: true, status_code: response.status,
          content_type: response.headers.get("content-type"), response_bytes: bytes,
          body: captureBody ? new TextDecoder().decode(merged) : "", body_truncated: truncated,
          declared_content_length: Number.isFinite(Number(response.headers.get("content-length"))) ? Number(response.headers.get("content-length")) : null,
          allow_methods: (response.headers.get("allow") || "").split(",").map(item => item.trim().toUpperCase()).filter(Boolean),
          has_no_sniff: (response.headers.get("x-content-type-options") || "").toLowerCase().includes("nosniff"),
          has_no_referrer: (response.headers.get("referrer-policy") || "").toLowerCase().includes("no-referrer"),
          has_immutable_cache: (response.headers.get("cache-control") || "").toLowerCase().includes("immutable"),
          has_no_index: (response.headers.get("x-robots-tag") || "").toLowerCase().includes("noindex"),
          has_no_store: (response.headers.get("cache-control") || "").toLowerCase().includes("no-store"),
          has_no_cache: (response.headers.get("cache-control") || "").toLowerCase().includes("no-cache"),
        };
      } catch (error) {
        return { transport_succeeded: false, status_code: null, content_type: null, response_bytes: 0, body: "", failure_code: error?.name === "AbortError" ? "TARGET_TIMEOUT" : "TARGET_CONNECTION_FAILED", failure_type: error?.name || "FetchError", body_truncated: false };
      } finally { clearTimeout(timer); }
    }, {
      url: target.toString(), method, body: request.json_body ?? null,
      includeDeviceIdentity: request.include_device_identity === true, deviceIdentity: request.device_identity ?? null,
      includeFloatingClientHeader: request.include_floating_client_header === true,
      timeoutSeconds: request.timeout_seconds || 30, maxResponseBytes: Math.max(1, request.max_response_bytes || 1024 * 1024),
      captureBody: request.capture_body !== false,
    });
    if (result?.transport_succeeded && typeof result.body === "string" && result.body.length > 0) {
      result.body_base64 = Buffer.from(result.body, "utf8").toString("base64");
      result.body = "";
    }
    return result;
  } catch (error) {
    return fail("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", `${stage}:${error?.name || "BrowserError"}`);
  } finally {
    if (context) await context.close().catch(() => {});
  }
}

let input = "";
process.stdin.setEncoding("utf8");
for await (const chunk of process.stdin) input += chunk;
try {
  const request = JSON.parse(input);
  process.stdout.write(`${JSON.stringify(await execute(request))}\n`);
} catch (error) {
  process.stdout.write(`${JSON.stringify(fail("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", error?.name || "InvalidRequest"))}\n`);
  process.exitCode = 1;
}
