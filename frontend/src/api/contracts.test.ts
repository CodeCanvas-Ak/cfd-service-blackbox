import { describe, expect, it } from "vitest";
import { isApiContractRegistry } from "./contracts";

const controlledRegistry = {
  schema_version: 1,
  api_version: "v1",
  canonical_prefix: "/api/v1",
  legacy_prefix: "/api",
  compatibility_policy: "Unversioned routes are compatibility aliases.",
  controlled_input_policy: {
    scenario_id_registry_only: true,
    arbitrary_target_url: false,
    arbitrary_headers: false,
    arbitrary_request_body: false,
    arbitrary_command_id: false,
    arbitrary_plugin_or_skill: false,
  },
  endpoints: [
    {
      method: "POST",
      path: "/api/v1/runs",
      legacy_alias: "/api/runs",
      write: true,
    },
  ],
  scenarios: [
    {
      scenario_id: "foundation",
      contract_id: "foundation.v1",
      case_ids: ["F2-01"],
      risk: "FIXED_HTTP_BLACKBOX",
      is_suite: false,
      included_scenario_ids: [],
    },
  ],
};

describe("API contract registry", () => {
  it("accepts the versioned fixed-scenario contract", () => {
    expect(isApiContractRegistry(controlledRegistry)).toBe(true);
  });

  it.each([
    ["target URL", { arbitrary_target_url: true }],
    ["headers", { arbitrary_headers: true }],
    ["request body", { arbitrary_request_body: true }],
    ["command ID", { arbitrary_command_id: true }],
    ["plugin", { arbitrary_plugin_or_skill: true }],
  ])("rejects a registry that enables arbitrary %s input", (_label, unsafePolicy) => {
    expect(
      isApiContractRegistry({
        ...controlledRegistry,
        controlled_input_policy: {
          ...controlledRegistry.controlled_input_policy,
          ...unsafePolicy,
        },
      }),
    ).toBe(false);
  });

  it("rejects a scenario whose contract identity drifts from its registered ID", () => {
    expect(
      isApiContractRegistry({
        ...controlledRegistry,
        scenarios: [
          {
            ...controlledRegistry.scenarios[0],
            contract_id: "other.v1",
          },
        ],
      }),
    ).toBe(false);
  });
});
