using System.Text.Json.Serialization;

namespace CFDServiceBlackbox.StatusPortal;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PublicStatusState
{
    HEALTHY,
    CHECKING,
    ATTENTION,
    UNKNOWN
}

public sealed record PublicApiError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

public sealed record StatusRecentRound(
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("duration_ms")] long? DurationMs,
    [property: JsonPropertyName("covered_checks")] int CoveredChecks,
    [property: JsonPropertyName("total_checks")] int TotalChecks);

public sealed record StatusCheckStep(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("explanation")] string Explanation);

public sealed record StatusCheckSummary(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("duration_ms")] long? DurationMs,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("recent_states")] IReadOnlyList<PublicStatusState> RecentStates,
    [property: JsonIgnore] IReadOnlyList<StatusCheckStep> Steps);

public sealed record StatusOverview(
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("headline")] string Headline,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("source_available")] bool SourceAvailable,
    [property: JsonPropertyName("generated_at_utc")] DateTimeOffset GeneratedAtUtc,
    [property: JsonPropertyName("source_data_at_utc")] DateTimeOffset? SourceDataAtUtc,
    [property: JsonPropertyName("valid_until_utc")] DateTimeOffset? ValidUntilUtc,
    [property: JsonPropertyName("last_complete_check_at_utc")] DateTimeOffset? LastCompleteCheckAtUtc,
    [property: JsonPropertyName("covered_checks")] int CoveredChecks,
    [property: JsonPropertyName("total_checks")] int TotalChecks,
    [property: JsonPropertyName("recent_passed_rounds")] int RecentPassedRounds,
    [property: JsonPropertyName("recent_round_count")] int RecentRoundCount,
    [property: JsonPropertyName("environment_ready")] bool EnvironmentReady,
    [property: JsonPropertyName("evidence_healthy")] bool EvidenceHealthy,
    [property: JsonPropertyName("recent_rounds")] IReadOnlyList<StatusRecentRound> RecentRounds,
    [property: JsonPropertyName("checks")] IReadOnlyList<StatusCheckSummary> Checks);

public sealed record StatusCheckDetail(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("duration_ms")] long? DurationMs,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("recent_states")] IReadOnlyList<PublicStatusState> RecentStates,
    [property: JsonPropertyName("steps")] IReadOnlyList<StatusCheckStep> Steps)
{
    public static StatusCheckDetail From(StatusCheckSummary summary) => new(
        summary.Key,
        summary.Name,
        summary.State,
        summary.CheckedAtUtc,
        summary.DurationMs,
        summary.Reason,
        summary.RecentStates,
        summary.Steps);
}
