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
    [property: JsonPropertyName("explanation")] string Explanation)
{
    [JsonPropertyName("assertions")] public IReadOnlyList<StatusCheckAssertion> Assertions { get; init; } = [];
}

public sealed record StatusCheckAssertion(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("explanation")] string Explanation);

public sealed record PublicAuthenticatedBrowserIdentity(
    [property: JsonPropertyName("authenticated")] bool Authenticated,
    [property: JsonPropertyName("account_present")] bool AccountPresent,
    [property: JsonPropertyName("device_present")] bool DevicePresent);

public sealed record PublicAuthenticatedBrowserSurface(
    [property: JsonPropertyName("unauthenticated_gate_checked")] bool UnauthenticatedGateChecked,
    [property: JsonPropertyName("unauthenticated_gate_passed")] bool UnauthenticatedGatePassed,
    [property: JsonPropertyName("authenticated_floating_checked")] bool AuthenticatedFloatingChecked,
    [property: JsonPropertyName("authenticated_floating_visible")] bool AuthenticatedFloatingVisible);

public sealed record PublicAuthenticatedBrowserAi(
    [property: JsonPropertyName("request_sent")] bool RequestSent,
    [property: JsonPropertyName("sse_started")] bool SseStarted,
    [property: JsonPropertyName("terminal_received")] bool TerminalReceived,
    [property: JsonPropertyName("tool_call_detected")] bool ToolCallDetected,
    [property: JsonPropertyName("provider_or_key_input_required")] bool ProviderOrKeyInputRequired,
    [property: JsonPropertyName("conversation_restored")] bool ConversationRestored);

public sealed record PublicAuthenticatedBrowserStatus(
    [property: JsonPropertyName("result")] string Result,
    [property: JsonPropertyName("observed_at_utc")] DateTimeOffset? ObservedAtUtc,
    [property: JsonPropertyName("target_accessed")] bool TargetAccessed,
    [property: JsonPropertyName("profile_configured")] bool ProfileConfigured,
    [property: JsonPropertyName("session_state")] string SessionState,
    [property: JsonPropertyName("surface")] PublicAuthenticatedBrowserSurface Surface,
    [property: JsonPropertyName("identity")] PublicAuthenticatedBrowserIdentity Identity,
    [property: JsonPropertyName("ai")] PublicAuthenticatedBrowserAi Ai,
    [property: JsonPropertyName("failure_stage")] string? FailureStage,
    [property: JsonPropertyName("summary")] string Summary)
{
    [JsonPropertyName("session_verification"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublicSessionVerification? SessionVerification { get; init; }
}

public sealed record PublicSessionVerification(
    [property: JsonPropertyName("observed_at_utc")] DateTimeOffset ObservedAtUtc,
    [property: JsonPropertyName("state")] PublicStatusState State);

public sealed record StatusHistoryDay(
    [property: JsonPropertyName("date")] string Date,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("total_runs")] int TotalRuns,
    [property: JsonPropertyName("healthy_runs")] int HealthyRuns,
    [property: JsonPropertyName("attention_runs")] int AttentionRuns,
    [property: JsonPropertyName("checking_runs")] int CheckingRuns,
    [property: JsonPropertyName("unknown_runs")] int UnknownRuns);

/// <summary>
/// A safe, read-only projection of one concrete execution shown in a day
/// history dialog.  It intentionally contains only public check names and
/// states; run ids, scenario ids, and backend evidence are not exposed.
/// </summary>
public sealed record StatusHistoryRunCheck(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State)
{
    [JsonPropertyName("models"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StatusAiModelState>? Models { get; init; }
}

public sealed record StatusAiModelState(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State);

public sealed record StatusHistoryRun(
    [property: JsonPropertyName("started_at_utc")] DateTimeOffset? StartedAtUtc,
    [property: JsonPropertyName("ended_at_utc")] DateTimeOffset? EndedAtUtc,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checks")] IReadOnlyList<StatusHistoryRunCheck> Checks);

public sealed record StatusCheckSummary(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("duration_ms")] long? DurationMs,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("source_kind")] string SourceKind,
    [property: JsonPropertyName("recent_states")] IReadOnlyList<PublicStatusState> RecentStates,
    [property: JsonIgnore] IReadOnlyList<StatusCheckStep> Steps)
{
    [JsonPropertyName("history_days")] public IReadOnlyList<StatusHistoryDay> HistoryDays { get; init; } = [];
    [JsonPropertyName("models"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StatusAiModelState>? Models { get; init; }
}

public sealed record PublicScheduledPlanStatus(
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("evidence_verified")] bool EvidenceVerified,
    [property: JsonPropertyName("summary")] string Summary);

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
    [property: JsonPropertyName("checks")] IReadOnlyList<StatusCheckSummary> Checks)
{
    [JsonPropertyName("history_days")] public IReadOnlyList<StatusHistoryDay> HistoryDays { get; init; } = [];
    [JsonPropertyName("history_runs")] public IReadOnlyList<StatusHistoryRun> HistoryRuns { get; init; } = [];
    [JsonPropertyName("authenticated_browser")] public PublicAuthenticatedBrowserStatus? AuthenticatedBrowser { get; init; }
    [JsonPropertyName("scheduled_plan")] public PublicScheduledPlanStatus? ScheduledPlan { get; init; }
}

public sealed record StatusCheckDetail(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("state")] PublicStatusState State,
    [property: JsonPropertyName("checked_at_utc")] DateTimeOffset? CheckedAtUtc,
    [property: JsonPropertyName("duration_ms")] long? DurationMs,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("source_kind")] string SourceKind,
    [property: JsonPropertyName("recent_states")] IReadOnlyList<PublicStatusState> RecentStates,
    [property: JsonPropertyName("steps")] IReadOnlyList<StatusCheckStep> Steps)
{
    [JsonPropertyName("history_days")] public IReadOnlyList<StatusHistoryDay> HistoryDays { get; init; } = [];

    public static StatusCheckDetail From(StatusCheckSummary summary) => new(
        summary.Key,
        summary.Name,
        summary.State,
        summary.CheckedAtUtc,
        summary.DurationMs,
        summary.Reason,
        summary.SourceKind,
        summary.RecentStates,
        summary.Steps)
    {
        HistoryDays = summary.HistoryDays
    };
}
