using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Scheduling;

public static class BlackboxScheduleConstants
{
    public const string ScheduleId = "automated-suite-v1";
    public const string PlanId = "automated-suite.v1";
    public const string ScenarioId = BlackboxScenarioIds.FullCheckSuite;
    public const string HistoricalV2ScheduleId = "weekday-foundation-v2";
    public const string HistoricalV2PlanId = "weekday.foundation.v2";
    public const string HourlyScheduleId = "hourly-foundation-v1";
    public const string HourlyPlanId = "hourly.foundation.v1";
    public const string LegacyScheduleId = "weekday-foundation-v1";
    public const string LegacyPlanId = "weekday.foundation.v1";
    public const string TimeZone = "Asia/Shanghai";
    public const int ScheduleSchemaVersion = 3;
}

public static class BlackboxScheduleCadences
{
    public const string Daily = "DAILY";
    public const string Weekdays = "WEEKDAYS";
    public const string Hourly = "HOURLY";
    public const string HourlyWeekdays = "HOURLY_WEEKDAYS";

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = value?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalized is Daily or Weekdays or Hourly or HourlyWeekdays;
    }
}

public sealed class BlackboxScheduleAuthorizationRequest
{
    [JsonPropertyName("authorization_reference")] public string? AuthorizationReference { get; init; }
    [JsonPropertyName("authorized_from_utc")] public DateTimeOffset? AuthorizedFromUtc { get; init; }
    [JsonPropertyName("authorized_until_utc")] public DateTimeOffset? AuthorizedUntilUtc { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class BlackboxScheduleUpdateRequest
{
    [JsonPropertyName("enabled")] public bool? Enabled { get; init; }
    [JsonPropertyName("cadence")] public string? Cadence { get; init; }
    [JsonPropertyName("time_local")] public string? TimeLocal { get; init; }
    [JsonPropertyName("authorization")] public BlackboxScheduleAuthorizationRequest? Authorization { get; init; }
    // Compatibility-only: presence is rejected because the v3 plan is fixed.
    [JsonPropertyName("scenario_id")] public string? ScenarioId { get; init; }
    [JsonPropertyName("weekdays")] public List<int>? Weekdays { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed record BlackboxScheduleUpdateResult(bool Updated, BlackboxScheduleSnapshot? Schedule, string? ErrorCode = null, string? ErrorMessage = null);
public sealed record BlackboxScheduleActionResult(bool Updated, BlackboxScheduleSnapshot? Schedule, string? ErrorCode = null, string? ErrorMessage = null);
public sealed record BlackboxSchedulePlan(string ScheduleId, string PlanId, string ScenarioId, bool StopOnNonPassed = false, int RetryCount = 0);

public static class BlackboxScheduleCatalog
{
    public static BlackboxSchedulePlan Current { get; } = new(BlackboxScheduleConstants.ScheduleId, BlackboxScheduleConstants.PlanId, BlackboxScheduleConstants.ScenarioId, StopOnNonPassed: false);
}

public sealed class BlackboxScheduleTrigger
{
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("scheduled_for_utc")] public DateTimeOffset ScheduledForUtc { get; set; }
    [JsonPropertyName("scheduled_for_local")] public string ScheduledForLocal { get; set; } = string.Empty;
    [JsonPropertyName("recorded_at_utc")] public DateTimeOffset RecordedAtUtc { get; set; }
    [JsonPropertyName("run_id")] public string? RunId { get; set; }
    [JsonPropertyName("run_terminal_state")] public string? RunTerminalState { get; set; }
    [JsonPropertyName("evidence_integrity")] public string? EvidenceIntegrity { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed class BlackboxScheduleOccurrence
{
    [JsonPropertyName("scheduled_for_utc")] public DateTimeOffset ScheduledForUtc { get; init; }
    [JsonPropertyName("scheduled_for_local")] public string ScheduledForLocal { get; init; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("recorded_at_utc")] public DateTimeOffset RecordedAtUtc { get; init; }
    [JsonPropertyName("run_id")] public string? RunId { get; init; }
    [JsonPropertyName("run_terminal_state")] public string? RunTerminalState { get; init; }
    [JsonPropertyName("evidence_integrity")] public string? EvidenceIntegrity { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

public sealed class BlackboxScheduleSnapshot
{
    [JsonPropertyName("contract_id")] public string ContractId { get; init; } = BlackboxScenarioIds.ContractId;
    [JsonPropertyName("legacy")] public bool Legacy { get; init; }
    [JsonPropertyName("read_only")] public bool ReadOnly { get; init; }
    [JsonPropertyName("schedule_id")] public string ScheduleId { get; init; } = string.Empty;
    [JsonPropertyName("plan_id")] public string PlanId { get; init; } = string.Empty;
    [JsonPropertyName("scenario_ids")] public IReadOnlyList<string> ScenarioIds { get; init; } = [];
    [JsonPropertyName("scenario_id")] public string ScenarioId { get; init; } = string.Empty;
    [JsonPropertyName("allowed_scenario_ids")] public IReadOnlyList<string> AllowedScenarioIds { get; init; } = [];
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }
    [JsonPropertyName("state")] public string State { get; init; } = string.Empty;
    [JsonPropertyName("cadence")] public string Cadence { get; init; } = BlackboxScheduleCadences.Weekdays;
    [JsonPropertyName("timezone")] public string TimeZone { get; init; } = BlackboxScheduleConstants.TimeZone;
    [JsonPropertyName("weekdays")] public IReadOnlyList<int> Weekdays { get; init; } = [];
    [JsonPropertyName("time_local")] public string TimeLocal { get; init; } = string.Empty;
    [JsonPropertyName("window_start_local")] public string WindowStartLocal { get; init; } = string.Empty;
    [JsonPropertyName("window_end_local")] public string WindowEndLocal { get; init; } = string.Empty;
    [JsonPropertyName("retry_count")] public int RetryCount { get; init; }
    [JsonPropertyName("stop_on_non_passed")] public bool StopOnNonPassed { get; init; }
    [JsonPropertyName("authorization_configured")] public bool AuthorizationConfigured { get; init; }
    [JsonPropertyName("authorization_valid_from_utc")] public DateTimeOffset? AuthorizationValidFromUtc { get; init; }
    [JsonPropertyName("authorization_valid_until_utc")] public DateTimeOffset? AuthorizationValidUntilUtc { get; init; }
    [JsonPropertyName("next_scheduled_for_utc")] public DateTimeOffset? NextScheduledForUtc { get; init; }
    [JsonPropertyName("next_scheduled_for_local")] public string? NextScheduledForLocal { get; init; }
    [JsonPropertyName("last_trigger")] public BlackboxScheduleTrigger? LastTrigger { get; init; }
    [JsonPropertyName("suspended_reason")] public string? SuspendedReason { get; init; }
    [JsonPropertyName("unavailable_reason")] public string? UnavailableReason { get; init; }
}

internal sealed class BlackboxSchedulePersistentState
{
    [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; } = BlackboxScheduleConstants.ScheduleSchemaVersion;
    [JsonPropertyName("configuration")] public BlackboxScheduleConfiguration? Configuration { get; set; }
    [JsonPropertyName("authorization")] public BlackboxScheduleAuthorization? Authorization { get; set; }
    [JsonPropertyName("suspended_reason")] public string? SuspendedReason { get; set; }
    [JsonPropertyName("tracked_run_id")] public string? TrackedRunId { get; set; }
    [JsonPropertyName("tracked_occurrence_key")] public string? TrackedOccurrenceKey { get; set; }
    [JsonPropertyName("last_trigger")] public BlackboxScheduleTrigger? LastTrigger { get; set; }
}

internal sealed class BlackboxScheduleConfiguration
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("cadence")] public string Cadence { get; set; } = BlackboxScheduleCadences.Weekdays;
    [JsonPropertyName("time_local")] public string TimeLocal { get; set; } = "10:00";
    [JsonPropertyName("valid")] public bool Valid { get; set; } = true;
    [JsonPropertyName("configured_at_utc")] public DateTimeOffset? ConfiguredAtUtc { get; set; }
    [JsonPropertyName("scenario_id")] public string? HistoricalScenarioId { get; set; }
    [JsonPropertyName("weekdays")] public List<int>? HistoricalWeekdays { get; set; }
}

internal sealed class BlackboxScheduleAuthorization
{
    [JsonPropertyName("reference_fingerprint")] public string ReferenceFingerprint { get; set; } = string.Empty;
    [JsonPropertyName("authorized_from_utc")] public DateTimeOffset AuthorizedFromUtc { get; set; }
    [JsonPropertyName("authorized_until_utc")] public DateTimeOffset AuthorizedUntilUtc { get; set; }
}

internal sealed class BlackboxScheduleLedgerEntry
{
    [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; } = BlackboxScheduleConstants.ScheduleSchemaVersion;
    [JsonPropertyName("occurrence_key")] public string OccurrenceKey { get; init; } = string.Empty;
    [JsonPropertyName("schedule_id")] public string ScheduleId { get; init; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("scheduled_for_utc")] public DateTimeOffset ScheduledForUtc { get; init; }
    [JsonPropertyName("recorded_at_utc")] public DateTimeOffset RecordedAtUtc { get; init; }
    [JsonPropertyName("run_id")] public string? RunId { get; init; }
    [JsonPropertyName("run_terminal_state")] public string? RunTerminalState { get; init; }
    [JsonPropertyName("evidence_integrity")] public string? EvidenceIntegrity { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}
