export const CURRENT_API_VERSION = "v1" as const;
export const CURRENT_CONTRACT_SCHEMA_VERSION = 2 as const;
export const CANONICAL_API_PREFIX = "/api/v1" as const;
export const LEGACY_API_PREFIX = "/api" as const;

export interface ControlledInputPolicy {
  scenario_id_registry_only: true;
  arbitrary_target_url: false;
  arbitrary_headers: false;
  arbitrary_request_body: false;
  arbitrary_command_id: false;
  arbitrary_plugin_or_skill: false;
}

export interface ApiContractEndpoint {
  method: "GET" | "POST" | "PUT";
  path: string;
  legacy_alias: string;
  write: boolean;
}

export interface ScenarioContract {
  scenario_id: string;
  contract_id: string;
  requirement_ids?: string[];
  case_ids: string[];
  risk?: string | null;
  is_suite: boolean;
  included_scenario_ids: string[];
}

export interface ApiContractRegistry {
  schema_version: typeof CURRENT_CONTRACT_SCHEMA_VERSION;
  api_version: typeof CURRENT_API_VERSION;
  canonical_prefix: typeof CANONICAL_API_PREFIX;
  legacy_prefix: typeof LEGACY_API_PREFIX;
  compatibility_policy: string;
  controlled_input_policy: ControlledInputPolicy;
  endpoints: ApiContractEndpoint[];
  scenarios: ScenarioContract[];
}

export function isApiContractRegistry(value: unknown): value is ApiContractRegistry {
  const registry = asRecord(value);
  if (
    registry === null ||
    registry.schema_version !== CURRENT_CONTRACT_SCHEMA_VERSION ||
    registry.api_version !== CURRENT_API_VERSION ||
    registry.canonical_prefix !== CANONICAL_API_PREFIX ||
    registry.legacy_prefix !== LEGACY_API_PREFIX ||
    typeof registry.compatibility_policy !== "string"
  ) {
    return false;
  }

  const policy = asRecord(registry.controlled_input_policy);
  if (
    policy === null ||
    policy.scenario_id_registry_only !== true ||
    policy.arbitrary_target_url !== false ||
    policy.arbitrary_headers !== false ||
    policy.arbitrary_request_body !== false ||
    policy.arbitrary_command_id !== false ||
    policy.arbitrary_plugin_or_skill !== false
  ) {
    return false;
  }

  return (
    Array.isArray(registry.endpoints) &&
    registry.endpoints.every(isControlledEndpoint) &&
    Array.isArray(registry.scenarios) &&
    registry.scenarios.every(isScenarioContract)
  );
}

function isControlledEndpoint(value: unknown): boolean {
  const endpoint = asRecord(value);
  return (
    endpoint !== null &&
    (endpoint.method === "GET" || endpoint.method === "POST" || endpoint.method === "PUT") &&
    typeof endpoint.path === "string" &&
    endpoint.path.startsWith(`${CANONICAL_API_PREFIX}/`) &&
    typeof endpoint.legacy_alias === "string" &&
    endpoint.legacy_alias.startsWith(`${LEGACY_API_PREFIX}/`) &&
    typeof endpoint.write === "boolean"
  );
}

function isScenarioContract(value: unknown): boolean {
  const scenario = asRecord(value);
  return (
    scenario !== null &&
    isNonEmptyString(scenario.scenario_id) &&
    isNonEmptyString(scenario.contract_id) &&
    (scenario.requirement_ids === undefined || isStringArray(scenario.requirement_ids)) &&
    isStringArray(scenario.case_ids) &&
    typeof scenario.is_suite === "boolean" &&
    isStringArray(scenario.included_scenario_ids)
  );
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return typeof value === "object" && value !== null && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === "string" && value.trim().length > 0;
}

function isStringArray(value: unknown): value is string[] {
  return Array.isArray(value) && value.every(isNonEmptyString);
}
