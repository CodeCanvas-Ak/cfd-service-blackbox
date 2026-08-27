using System.Text.Json.Serialization;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Acceptance;

public static class AcceptanceBatchStatuses
{
    public const string Incomplete = "INCOMPLETE";
    public const string Blocked = "BLOCKED";
    public const string ReadyForOwnerReview = "READY_FOR_OWNER_REVIEW";
}

public static class AcceptanceTrackKinds
{
    public const string Automated = "AUTOMATED";
    public const string Manual = "MANUAL";
}

public static class AcceptanceTrackStatuses
{
    public const string NotLinked = "NOT_LINKED";
    public const string NotReviewed = "NOT_REVIEWED";
    public const string Invalidated = "INVALIDATED";
}

public static class AcceptanceManualTrackStatuses
{
    public const string Passed = "PASSED";
    public const string Failed = "FAILED";
    public const string Blocked = "BLOCKED";
    public const string Inconclusive = "INCONCLUSIVE";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Passed,
        Failed,
        Blocked,
        Inconclusive
    };
}

public static class AcceptanceAttributionCategories
{
    public const string TargetService = "TARGET_SERVICE";
    public const string Environment = "ENVIRONMENT";
    public const string Executor = "EXECUTOR";
    public const string Contract = "CONTRACT";
    public const string Runner = "RUNNER";
    public const string Evidence = "EVIDENCE";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        TargetService, Environment, Executor, Contract, Runner, Evidence
    };
}

public static class AcceptanceAuthorizationStates
{
    public const string Authorized = "AUTHORIZED";
    public const string Expired = "EXPIRED";
    public const string Revoked = "REVOKED";
    public const string NotVerified = "NOT_VERIFIED";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Authorized, Expired, Revoked, NotVerified
    };
}

public static class AcceptanceTrackIds
{
    public const string Foundation = "foundation";
    public const string Executor = "executor";
    public const string Command = "command";
    public const string Sse = "sse";
    public const string ClientRevit = "client_revit";
    public const string CommandOracle = "command_oracle";
    public const string WebsocketRecovery = "websocket_recovery";
    public const string MultiDevice = "multi_device";
    public const string ExitRestart = "exit_restart";

    public static IReadOnlyDictionary<string, string> AutomatedScenarioIds { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Foundation] = BlackboxScenarioIds.Foundation,
            [Executor] = BlackboxScenarioIds.ExecutorReadOnly,
            [Command] = BlackboxScenarioIds.CommandReadOnly,
            [Sse] = BlackboxScenarioIds.SseNegative
        };

    public static IReadOnlyList<string> Manual { get; } =
        [ClientRevit, CommandOracle, WebsocketRecovery, MultiDevice, ExitRestart];

    public static IReadOnlyList<string> All { get; } =
        [Foundation, Executor, Command, Sse, ClientRevit, CommandOracle, WebsocketRecovery, MultiDevice, ExitRestart];
}

public sealed record AcceptanceBatchCreateRequest(
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("device_alias")] string? DeviceAlias,
    [property: JsonPropertyName("test_model_alias")] string? TestModelAlias,
    [property: JsonPropertyName("authorization_reference")] string? AuthorizationReference,
    [property: JsonPropertyName("authorized_from_utc")] DateTimeOffset AuthorizedFromUtc,
    [property: JsonPropertyName("authorized_until_utc")] DateTimeOffset AuthorizedUntilUtc)
{
    [JsonPropertyName("revit_version")]
    public string? RevitVersion { get; init; }

    [JsonPropertyName("executor_version")]
    public string? ExecutorVersion { get; init; }

    [JsonPropertyName("authorization_state")]
    public string? AuthorizationState { get; init; }

    [JsonPropertyName("last_online_at_utc")]
    public DateTimeOffset? LastOnlineAtUtc { get; init; }
}

public sealed record AcceptanceTrackUpdateRequest
{
    [JsonPropertyName("run_id")]
    public string? RunId { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("reviewer_alias")]
    public string? ReviewerAlias { get; init; }

    [JsonPropertyName("evidence_reference")]
    public string? EvidenceReference { get; init; }

    [JsonPropertyName("observed_at_utc")]
    public DateTimeOffset? ObservedAtUtc { get; init; }

    [JsonPropertyName("attribution_category")]
    public string? AttributionCategory { get; init; }

    [JsonPropertyName("internal_defect_reference")]
    public string? InternalDefectReference { get; init; }
}

public sealed class AcceptanceTrack
{
    [JsonPropertyName("track_id")]
    public string TrackId { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("scenario_id")]
    public string? ScenarioId { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("run_id")]
    public string? RunId { get; set; }

    [JsonPropertyName("reviewer_alias")]
    public string? ReviewerAlias { get; set; }

    [JsonPropertyName("evidence_reference")]
    public string? EvidenceReference { get; set; }

    [JsonPropertyName("observed_at_utc")]
    public DateTimeOffset? ObservedAtUtc { get; set; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonPropertyName("attribution_category")]
    public string? AttributionCategory { get; set; }

    [JsonPropertyName("internal_defect_reference")]
    public string? InternalDefectReference { get; set; }
}

public sealed class AcceptanceBatch
{
    [JsonPropertyName("batch_id")]
    public string BatchId { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("device_alias")]
    public string DeviceAlias { get; set; } = string.Empty;

    [JsonPropertyName("test_model_alias")]
    public string TestModelAlias { get; set; } = string.Empty;

    [JsonPropertyName("authorization_reference_fingerprint")]
    public string AuthorizationReferenceFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("authorized_from_utc")]
    public DateTimeOffset AuthorizedFromUtc { get; set; }

    [JsonPropertyName("authorized_until_utc")]
    public DateTimeOffset AuthorizedUntilUtc { get; set; }

    [JsonPropertyName("created_at_utc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonPropertyName("updated_at_utc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonPropertyName("automated_environment")]
    public AcceptanceAutomatedEnvironment? AutomatedEnvironment { get; set; }

    [JsonPropertyName("environment_profile")]
    public AcceptanceEnvironmentProfile? EnvironmentProfile { get; set; }

    [JsonPropertyName("status")]
    public string Status => AcceptanceStatusDeriver.Derive(Tracks);

    [JsonPropertyName("tracks")]
    public List<AcceptanceTrack> Tracks { get; set; } = [];
}

public sealed class AcceptanceAutomatedEnvironment
{
    [JsonPropertyName("target_endpoint_fingerprint")]
    public string TargetEndpointFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("device_fingerprint")]
    public string DeviceFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("expected_revit_version")]
    public string ExpectedRevitVersion { get; set; } = string.Empty;

    [JsonPropertyName("expected_executor_version")]
    public string ExpectedExecutorVersion { get; set; } = string.Empty;
}

public sealed class AcceptanceEnvironmentProfile
{
    [JsonPropertyName("device_alias")]
    public string DeviceAlias { get; set; } = string.Empty;

    [JsonPropertyName("test_model_alias")]
    public string TestModelAlias { get; set; } = string.Empty;

    [JsonPropertyName("revit_version")]
    public string RevitVersion { get; set; } = string.Empty;

    [JsonPropertyName("executor_version")]
    public string ExecutorVersion { get; set; } = string.Empty;

    [JsonPropertyName("authorization_state")]
    public string AuthorizationState { get; set; } = string.Empty;

    [JsonPropertyName("last_online_at_utc")]
    public DateTimeOffset LastOnlineAtUtc { get; set; }
}

public sealed record AcceptanceBatchOperationResult(
    bool Succeeded,
    AcceptanceBatch? Batch,
    string? ErrorCode = null,
    string? ErrorMessage = null);

internal static class AcceptanceStatusDeriver
{
    private static readonly HashSet<string> BlockingStatuses = new(StringComparer.Ordinal)
    {
        BlackboxRunState.FAILED.ToString(),
        BlackboxRunState.BLOCKED.ToString(),
        BlackboxRunState.ERROR.ToString(),
        BlackboxRunState.CANCELLED.ToString(),
        AcceptanceTrackStatuses.Invalidated
    };

    public static string Derive(IReadOnlyCollection<AcceptanceTrack> tracks)
    {
        if (tracks.Any(track => BlockingStatuses.Contains(track.Status)))
            return AcceptanceBatchStatuses.Blocked;

        var complete = AcceptanceTrackIds.All.All(trackId =>
        {
            var track = tracks.SingleOrDefault(item => string.Equals(item.TrackId, trackId, StringComparison.Ordinal));
            if (track is null) return false;
            return string.Equals(track.Status, AcceptanceManualTrackStatuses.Passed, StringComparison.Ordinal);
        });

        return complete
            ? AcceptanceBatchStatuses.ReadyForOwnerReview
            : AcceptanceBatchStatuses.Incomplete;
    }
}
