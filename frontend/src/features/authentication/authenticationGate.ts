import type { AuthMonitorStatus, BlackboxScenario } from "../../api/types";

/**
 * A protected scenario can use the authenticated browser track once the
 * monitor has confirmed a live Django session and the redacted identity facts.
 * The overall monitor result may still be Fail when a supplementary UI/AI
 * check failed; that must not hide the fact that the SSO prerequisite exists.
 */
export function isAuthenticatedBrowserSessionReady(status?: AuthMonitorStatus | null): boolean {
  return Boolean(
    status?.target_accessed === true &&
    status.profile_configured === true &&
    status?.session_state === "AUTHENTICATED" &&
    status.identity.authenticated &&
    status.identity.account_present &&
    status.identity.device_present,
  );
}

export function isScenarioEnabledForSession(scenario: BlackboxScenario, authenticatedBrowserSessionReady: boolean): boolean {
  const protectedScenario = scenario.requires_authenticated_browser_session === true || scenario.execution_surface === "AUTHENTICATED_BROWSER";
  if (protectedScenario) {
    return authenticatedBrowserSessionReady
      ? scenario.enabled === true || scenario.blocked_reason === "AUTHENTICATED_BROWSER_SESSION_REQUIRED"
      : scenario.blocked_reason === "AUTHENTICATED_BROWSER_SESSION_REQUIRED";
  }
  return scenario.enabled === true;
}

export function needsAuthenticatedBrowserRevalidation(scenario: BlackboxScenario, authenticatedBrowserSessionReady: boolean): boolean {
  return !authenticatedBrowserSessionReady &&
    (scenario.requires_authenticated_browser_session === true || scenario.execution_surface === "AUTHENTICATED_BROWSER") &&
    scenario.blocked_reason === "AUTHENTICATED_BROWSER_SESSION_REQUIRED";
}
