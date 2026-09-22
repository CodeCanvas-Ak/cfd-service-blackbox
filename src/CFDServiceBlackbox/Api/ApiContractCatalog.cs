using CFDServiceBlackbox.Execution;

namespace CFDServiceBlackbox.Api;

public static class ApiContractCatalog
{
    private static readonly object[] Endpoints =
    [
        Endpoint("GET", "/status", false),
        Endpoint("GET", "/scenarios", false),
        Endpoint("GET", "/monitor-profiles", false),
        Endpoint("GET", "/auth-monitor/status", false),
        Endpoint("GET", "/auth-monitor/history", false),
        Endpoint("GET", "/ai-credentials/status", false),
        Endpoint("PUT", "/ai-credentials", true),
        Endpoint("DELETE", "/ai-credentials", true),
        Endpoint("GET", "/runs", false),
        Endpoint("POST", "/runs", true),
        Endpoint("POST", "/quick-test", true),
        Endpoint("GET", "/quick-test/status", false),
        Endpoint("GET", "/runs/{runId}", false),
        Endpoint("POST", "/runs/{runId}/cancel", true),
        Endpoint("GET", "/schedules", false),
        Endpoint("PUT", "/schedules/{scheduleId}", true),
        Endpoint("DELETE", "/schedules/{scheduleId}/authorization", true),
        Endpoint("POST", "/schedules/{scheduleId}/resume", true),
        Endpoint("GET", "/schedules/{scheduleId}/occurrences", false),
        Endpoint("GET", "/acceptance-batches", false),
        Endpoint("POST", "/acceptance-batches", true),
        Endpoint("GET", "/acceptance-batches/{batchId}", false),
        Endpoint("PUT", "/acceptance-batches/{batchId}/tracks/{trackId}", true),
        Endpoint("GET", "/contracts", false),
        Endpoint("GET", "/openapi.json", false),
        Endpoint("GET", "/contracts/run-create.schema.json", false)
    ];

    public static object Registry() => new
    {
        schema_version = 2,
        api_version = ApiVersionCompatibility.CurrentVersion,
        canonical_prefix = ApiVersionCompatibility.CanonicalPrefix,
        legacy_prefix = ApiVersionCompatibility.LegacyPrefix,
        compatibility_policy = "The unversioned /api prefix is a compatibility alias for /api/v1. Both prefixes execute the same handlers. Breaking changes require a new versioned prefix.",
        controlled_input_policy = new
        {
            scenario_id_registry_only = true,
            arbitrary_target_url = false,
            arbitrary_headers = false,
            arbitrary_request_body = false,
            arbitrary_command_id = false,
            arbitrary_plugin_or_skill = false
        },
        endpoints = Endpoints,
        scenarios = BlackboxCaseCatalog.Scenarios.Select(scenario => new
        {
            scenario_id = scenario.Id,
            contract_id = scenario.ContractId,
            case_ids = scenario.CaseIds,
            requirement_ids = scenario.RequirementIds,
            risk = scenario.Risk,
            is_suite = scenario.IsSuite,
            execution_surface = scenario.ExecutionSurface,
            requires_authenticated_browser_session = scenario.RequiresAuthenticatedBrowserSession,
            included_scenario_ids = scenario.IncludedScenarioIds
        })
    };

    public static object RunCreateSchema() => new Dictionary<string, object?>
    {
        ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
        ["$id"] = "urn:cfd-service-blackbox:api:v1:run-create",
        ["title"] = "Controlled blackbox run creation request",
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new[] { "scenario_id" },
        ["properties"] = new Dictionary<string, object?>
        {
            ["scenario_id"] = new
            {
                type = "string",
                @enum = BlackboxCaseCatalog.Scenarios.Select(scenario => scenario.Id).ToArray()
            }
        }
    };

    public static object OpenApi() => new Dictionary<string, object?>
    {
        ["openapi"] = "3.1.0",
        ["info"] = new
        {
            title = "CFD Service Blackbox local control API",
            version = "1.0.0",
            description = "Loopback-only, fixed-registry API. Availability or a successful response is not formal-server or business acceptance."
        },
        ["servers"] = new[] { new { url = "http://127.0.0.1:43120/api/v1" } },
        ["paths"] = BuildOpenApiPaths(),
        ["components"] = new
        {
            schemas = new Dictionary<string, object?>
            {
                ["RunCreateRequest"] = RunCreateSchema(),
                ["ApiError"] = new
                {
                    type = "object",
                    required = new[] { "code", "error", "message" },
                    properties = new
                    {
                        code = new { type = "string" },
                        error = new { type = "string" },
                        message = new { type = "string" }
                    }
                }
            }
        },
        ["x-cfd-controlled-inputs"] = new
        {
            arbitrary_target_url = false,
            arbitrary_headers = false,
            arbitrary_request_body = false,
            arbitrary_command_id = false,
            arbitrary_plugin_or_skill = false
        }
    };

    public static IEndpointRouteBuilder MapApiContractEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/contracts", () => Results.Ok(Registry()))
            .WithName("GetApiContractRegistry");
        endpoints.MapGet("/api/openapi.json", () =>
                Results.Json(OpenApi(), contentType: "application/openapi+json"))
            .WithName("GetOpenApiContract");
        endpoints.MapGet("/api/contracts/run-create.schema.json", () =>
                Results.Json(RunCreateSchema(), contentType: "application/schema+json"))
            .WithName("GetRunCreateSchema");
        return endpoints;
    }

    private static object Endpoint(string method, string path, bool write) => new
    {
        method,
        path = ApiVersionCompatibility.CanonicalPrefix + path,
        legacy_alias = ApiVersionCompatibility.LegacyPrefix + path,
        write
    };

    private static Dictionary<string, object?> BuildOpenApiPaths()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var endpoint in Endpoints)
        {
            var type = endpoint.GetType();
            var method = (string)type.GetProperty("method")!.GetValue(endpoint)!;
            var canonicalPath = (string)type.GetProperty("path")!.GetValue(endpoint)!;
            var path = canonicalPath[ApiVersionCompatibility.CanonicalPrefix.Length..];
            if (!result.TryGetValue(path, out var existing))
            {
                existing = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                result[path] = existing;
            }

            var operations = (Dictionary<string, object?>)existing!;
            operations[method.ToLowerInvariant()] = new
            {
                operationId = OperationId(method, path),
                responses = new Dictionary<string, object?>
                {
                    ["200"] = new { description = "Handled by the local controlled API." },
                    ["400"] = new { description = "Invalid controlled input." },
                    ["403"] = new { description = "Rejected local write source." }
                }
            };
        }
        return result;
    }

    private static string OperationId(string method, string path) =>
        method.ToLowerInvariant() + "_" +
        string.Concat(path.Select(character => char.IsLetterOrDigit(character) ? character : '_')).Trim('_');
}
