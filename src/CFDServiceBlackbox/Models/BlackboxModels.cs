using System.Text.Json.Serialization;

namespace CFDServiceBlackbox.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlackboxRunState
{
    PENDING,
    RUNNING,
    PASSED,
    FAILED,
    BLOCKED,
    INCONCLUSIVE,
    ERROR,
    CANCELLED,
    INTERRUPTED
}

public static class BlackboxRunStateExtensions
{
    public static bool IsTerminal(this BlackboxRunState state) => state is
        BlackboxRunState.PASSED or BlackboxRunState.FAILED or BlackboxRunState.BLOCKED or
        BlackboxRunState.INCONCLUSIVE or BlackboxRunState.ERROR or BlackboxRunState.CANCELLED or
        BlackboxRunState.INTERRUPTED;
}

public static class BlackboxScenarioIds
{
    // Historical v1 evidence keeps its original scenario_id in result.json,
    // but v1 is intentionally not registered for new execution.
    public const string HistoricalFoundationV1 = "service.blackbox.foundation.v1";
    public const string HistoricalFoundationV2 = "service.blackbox.foundation.v2";
    public const string HistoricalExecutorReadOnlyV2 = "service.blackbox.executor-readonly.v2";
    public const string HistoricalCommandReadOnlyV2 = "service.blackbox.command-readonly.v2";
    public const string HistoricalAcceptanceSuiteV1 = "service.blackbox.acceptance-suite.v1";
    public const string HistoricalSseNegativeV1 = "service.blackbox.sse-negative.v1";
    public const string Foundation = "service.blackbox.foundation.v3";
    public const string ReleaseContract = "service.blackbox.release-contract.v1";
    public const string ExecutorReadOnly = "service.blackbox.executor-readonly.v3";
    public const string CommandReadOnly = "service.blackbox.command-readonly.v3";
    public const string AcceptanceSuite = "service.blackbox.acceptance-suite.v2";
    public const string SseNegative = "service.blackbox.sse-negative.v2";
    public const string AiCommandOrchestration = "service.blackbox.ai-command-orchestration.v1";
    public const string AiCommandOrchestrationManaged = "service.blackbox.ai-command-orchestration.v2";
    public const string RevitCommandSkillPackage = "service.blackbox.revit-command-skill-package.v1";
    public const string CommandConcurrency = "service.blackbox.command-concurrency.v1";
    public const string AgentCommandSurface = "service.blackbox.agent-command-surface.v1";
    public const string AiConnectivity = "service.blackbox.ai-service-connectivity.v1";
    public const string ContractId = "revit-executor-formal-2.0.6";
    public const string ReadOnlyCommandId = "revit.Copilot.Context.GetCurrentDocumentInfoCommand";
}

public static class BlackboxExecutionSurfaces
{
    public const string StatelessHttp = "STATELESS_HTTP";
    public const string AuthenticatedBrowser = "AUTHENTICATED_BROWSER";
}

public sealed class BlackboxRunRequest
{
    [JsonPropertyName("scenario_id")]
    public string? ScenarioId { get; init; }
}

public sealed class AiApiKeyRequest
{
    [JsonPropertyName("api_key")]
    public string? ApiKey { get; init; }
}

public sealed class BlackboxScenarioDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("contract_id")]
    public string ContractId { get; init; } = BlackboxScenarioIds.ContractId;

    [JsonPropertyName("requirement_ids")]
    public IReadOnlyList<string> RequirementIds { get; init; } = [];

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("short")]
    public string Short { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("detail")]
    public string Detail { get; init; } = string.Empty;

    [JsonPropertyName("case_ids")]
    public IReadOnlyList<string> CaseIds { get; init; } = [];

    [JsonPropertyName("risk")]
    public string Risk { get; init; } = "P0_READ_ONLY";

    [JsonPropertyName("is_suite")]
    public bool IsSuite { get; init; }

    [JsonPropertyName("included_scenario_ids")]
    public IReadOnlyList<string> IncludedScenarioIds { get; init; } = [];

    [JsonPropertyName("execution_surface")]
    public string ExecutionSurface { get; init; } = BlackboxExecutionSurfaces.StatelessHttp;

    [JsonPropertyName("requires_authenticated_browser_session")]
    public bool RequiresAuthenticatedBrowserSession { get; init; }
}

public sealed class BlackboxAssertionSummary
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("passed")]
    public bool Passed { get; init; }
}

public sealed class BlackboxStepResult
{
    [JsonPropertyName("step_id")]
    public string StepId { get; set; } = string.Empty;

    [JsonPropertyName("case_id")]
    public string CaseId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public BlackboxRunState State { get; set; } = BlackboxRunState.PENDING;

    [JsonPropertyName("started_at_utc")]
    public DateTimeOffset StartedAtUtc { get; set; }

    [JsonPropertyName("ended_at_utc")]
    public DateTimeOffset? EndedAtUtc { get; set; }

    [JsonPropertyName("duration_ms")]
    public long? DurationMs { get; set; }

    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("http_status")]
    public int? HttpStatus { get; set; }

    [JsonPropertyName("content_type")]
    public string? ContentType { get; set; }

    [JsonPropertyName("response_bytes")]
    public long? ResponseBytes { get; set; }

    [JsonPropertyName("observed_code")]
    public string? ObservedCode { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("assertions")]
    public List<BlackboxAssertionSummary> Assertions { get; set; } = [];

    [JsonPropertyName("evidence")]
    public List<string> Evidence { get; set; } = [];
}

public sealed class BlackboxEvidenceSummary
{
    [JsonPropertyName("run_directory")]
    public string? RunDirectory { get; set; }

    [JsonPropertyName("result_path")]
    public string? ResultPath { get; set; }

    [JsonPropertyName("events_path")]
    public string? EventsPath { get; set; }

    [JsonPropertyName("final_commit_path")]
    public string? FinalCommitPath { get; set; }
}

public static class BlackboxRunOrigins
{
    public const string Manual = "MANUAL";
    public const string Scheduled = "SCHEDULED";
    public const string Monitor = "MONITOR";
}

public static class BlackboxEvidenceIntegrityStates
{
    public const string Verified = "VERIFIED";
    public const string Failed = "FAILED";
}

public sealed record BlackboxRunStartContext(
    string RunOrigin,
    string? ScheduleId = null,
    string? AuthorizationReference = null,
    DateTimeOffset? AuthorizedFromUtc = null,
    DateTimeOffset? AuthorizedUntilUtc = null,
    string? AuthorizationReferenceFingerprint = null,
    string? MonitorProfileId = null,
    string? MonitorRequestId = null)
{
    public static BlackboxRunStartContext Manual { get; } = new(BlackboxRunOrigins.Manual);
}

public sealed class BlackboxRunProvenance
{
    public const string LegacyUnknownValue = "legacy-unknown";

    [JsonPropertyName("run_origin")]
    public string RunOrigin { get; set; } = BlackboxRunOrigins.Manual;

    [JsonPropertyName("scenario_contract_id")]
    public string ScenarioContractId { get; set; } = string.Empty;

    [JsonPropertyName("contract_id")]
    public string ContractId { get; set; } = BlackboxScenarioIds.ContractId;

    [JsonPropertyName("requirement_ids")]
    public IReadOnlyList<string> RequirementIds { get; set; } = [];

    [JsonPropertyName("executor_source_commit")]
    public string ExecutorSourceCommit { get; set; } = "20b44ad7d7137f224e98cd9cc43728c060208efe";

    [JsonPropertyName("release_commit")]
    public string ReleaseCommit { get; set; } = "dfa99de9395b866fb80c9384aa7dbde380433830";

    [JsonPropertyName("runner_version")]
    public string RunnerVersion { get; set; } = string.Empty;

    [JsonPropertyName("target_alias")]
    public string? TargetAlias { get; set; }

    [JsonPropertyName("target_endpoint_fingerprint")]
    public string? TargetEndpointFingerprint { get; set; }

    [JsonPropertyName("device_fingerprint")]
    public string? DeviceFingerprint { get; set; }

    [JsonPropertyName("expected_revit_version")]
    public string ExpectedRevitVersion { get; set; } = string.Empty;

    [JsonPropertyName("expected_executor_version")]
    public string ExpectedExecutorVersion { get; set; } = string.Empty;

    [JsonPropertyName("schedule_id")]
    public string? ScheduleId { get; set; }

    [JsonPropertyName("monitor_profile_id")]
    public string? MonitorProfileId { get; set; }

    [JsonPropertyName("monitor_request_id")]
    public string? MonitorRequestId { get; set; }

    [JsonPropertyName("authorization_reference_fingerprint")]
    public string? AuthorizationReferenceFingerprint { get; set; }

    [JsonPropertyName("authorized_from_utc")]
    public DateTimeOffset? AuthorizedFromUtc { get; set; }

    [JsonPropertyName("authorized_until_utc")]
    public DateTimeOffset? AuthorizedUntilUtc { get; set; }
}

public sealed class BlackboxRunResult
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 2;

    [JsonPropertyName("run_id")]
    public string RunId { get; set; } = string.Empty;

    [JsonPropertyName("scenario_id")]
    public string ScenarioId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public BlackboxRunState State { get; set; } = BlackboxRunState.PENDING;

    [JsonPropertyName("started_at_utc")]
    public DateTimeOffset StartedAtUtc { get; set; }

    [JsonPropertyName("ended_at_utc")]
    public DateTimeOffset? EndedAtUtc { get; set; }

    [JsonPropertyName("duration_ms")]
    public long? DurationMs { get; set; }

    [JsonPropertyName("target_accessed")]
    public bool TargetAccessed { get; set; }

    [JsonPropertyName("steps")]
    public List<BlackboxStepResult> Steps { get; set; } = [];

    [JsonPropertyName("evidence")]
    public BlackboxEvidenceSummary Evidence { get; set; } = new();

    [JsonPropertyName("provenance")]
    public BlackboxRunProvenance? Provenance { get; set; }

    [JsonPropertyName("evidence_integrity")]
    public string? EvidenceIntegrity { get; set; }

    [JsonPropertyName("observed_code")]
    public string? ObservedCode { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("error_message")]
    public string? ErrorMessage { get; set; }

    [JsonPropertyName("final_commit_id")]
    public string? FinalCommitId { get; set; }
}

public sealed record BlackboxExecutionOutcome(
    BlackboxRunState State,
    string? ObservedCode = null,
    string? Message = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record BlackboxRunEvent(
    DateTimeOffset TimestampUtc,
    string Type,
    string? StepId = null,
    BlackboxRunState? State = null,
    string? Code = null,
    string? Message = null,
    [property: JsonPropertyName("final_commit_id")] string? FinalCommitId = null,
    [property: JsonPropertyName("schema_version")] int SchemaVersion = 2);

public sealed record BlackboxStartRunResult(
    bool Started,
    BlackboxRunResult? Run,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record BlackboxCancelResult(
    bool Found,
    bool Accepted,
    BlackboxRunResult? Run);

public sealed record BlackboxHistoryWarning(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("message")] string Message);

public sealed record BlackboxHistoryQuery(
    string? ScenarioId = null,
    DateTimeOffset? StartedFromUtc = null,
    DateTimeOffset? StartedToUtc = null,
    IReadOnlyCollection<BlackboxRunState>? TerminalStates = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record BlackboxHistoryResult(
    [property: JsonPropertyName("runs")] IReadOnlyList<BlackboxRunResult> Runs,
    [property: JsonPropertyName("warnings")] IReadOnlyList<BlackboxHistoryWarning> Warnings,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("has_more")] bool HasMore = false);
