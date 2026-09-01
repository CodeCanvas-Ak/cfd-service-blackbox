using System.Text.Json.Serialization;
using System.Text.Json;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Scheduling;

public static class BlackboxScheduleConstants
{
    public const string ScheduleId = "weekday-foundation-v2";
    public const string PlanId = "weekday.foundation.v2";
    public const string HourlyScheduleId = "hourly-foundation-v1";
    public const string HourlyPlanId = "hourly.foundation.v1";
    public const string LegacyScheduleId = "weekday-foundation-v1";
    public const string LegacyPlanId = "weekday.foundation.v1";
    public const string TimeZone = "Asia/Shanghai";
}

public sealed class BlackboxScheduleUpdateRequest
{
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    [JsonPropertyName("scenario_id")]
    public string? ScenarioId { get; init; }

    [JsonPropertyName("weekdays")]
    public List<int>? Weekdays { get; init; }

    [JsonPropertyName("time_local")]
    public string? TimeLocal { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed record BlackboxScheduleUpdateResult(
    bool Updated,
    BlackboxScheduleSnapshot? Schedule,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record BlackboxSchedulePlan(
    string ScheduleId,
    string PlanId,
    IReadOnlyList<string> ScenarioIds,
    bool StopOnNonPassed = true,
    int RetryCount = 0,
    int IntervalMinutes = 0);

public static class BlackboxScheduleCatalog
{
    private static readonly BlackboxSchedulePlan Foundation = new(
        BlackboxScheduleConstants.ScheduleId,
        BlackboxScheduleConstants.PlanId,
        [BlackboxScenarioIds.Foundation]);

    private static readonly BlackboxSchedulePlan HourlyFoundation = new(
        BlackboxScheduleConstants.HourlyScheduleId,
        BlackboxScheduleConstants.HourlyPlanId,
        [BlackboxScenarioIds.Foundation],
        IntervalMinutes: 60);

    private static readonly BlackboxSchedulePlan LegacyFoundation = new(
        BlackboxScheduleConstants.LegacyScheduleId,
        BlackboxScheduleConstants.LegacyPlanId,
        [BlackboxScenarioIds.HistoricalFoundationV2]);

    public static BlackboxSchedulePlan Current => Foundation;
    public static BlackboxSchedulePlan Legacy => LegacyFoundation;

    public static BlackboxSchedulePlan? Find(string? planId) =>
        string.Equals(planId, Foundation.PlanId, StringComparison.OrdinalIgnoreCase) ? Foundation :
        string.Equals(planId, HourlyFoundation.PlanId, StringComparison.OrdinalIgnoreCase) ? HourlyFoundation :
        string.Equals(planId, LegacyFoundation.PlanId, StringComparison.OrdinalIgnoreCase) ? LegacyFoundation :
        null;
}

public sealed class BlackboxScheduleTrigger
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("scheduled_for_utc")]
    public DateTimeOffset ScheduledForUtc { get; set; }

    [JsonPropertyName("scheduled_for_local")]
    public string ScheduledForLocal { get; set; } = string.Empty;

    [JsonPropertyName("recorded_at_utc")]
    public DateTimeOffset RecordedAtUtc { get; set; }

    [JsonPropertyName("run_id")]
    public string? RunId { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}

public sealed class BlackboxScheduleSnapshot
{
    [JsonPropertyName("contract_id")]
    public string ContractId { get; init; } = BlackboxScenarioIds.ContractId;

    [JsonPropertyName("legacy")]
    public bool Legacy { get; init; }

    [JsonPropertyName("read_only")]
    public bool ReadOnly { get; init; }

    [JsonPropertyName("schedule_id")]
    public string ScheduleId { get; init; } = string.Empty;

    [JsonPropertyName("plan_id")]
    public string PlanId { get; init; } = string.Empty;

    [JsonPropertyName("scenario_ids")]
    public IReadOnlyList<string> ScenarioIds { get; init; } = [];

    [JsonPropertyName("scenario_id")]
    public string ScenarioId { get; init; } = string.Empty;

    [JsonPropertyName("allowed_scenario_ids")]
    public IReadOnlyList<string> AllowedScenarioIds { get; init; } = [];

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; }

    [JsonPropertyName("state")]
    public string State { get; init; } = string.Empty;

    [JsonPropertyName("timezone")]
    public string TimeZone { get; init; } = BlackboxScheduleConstants.TimeZone;

    [JsonPropertyName("weekdays")]
    public IReadOnlyList<int> Weekdays { get; init; } = [];

    [JsonPropertyName("time_local")]
    public string TimeLocal { get; init; } = string.Empty;

    [JsonPropertyName("window_start_local")]
    public string WindowStartLocal { get; init; } = string.Empty;

    [JsonPropertyName("window_end_local")]
    public string WindowEndLocal { get; init; } = string.Empty;

    [JsonPropertyName("retry_count")]
    public int RetryCount { get; init; }

    [JsonPropertyName("stop_on_non_passed")]
    public bool StopOnNonPassed { get; init; }

    [JsonPropertyName("authorization_configured")]
    public bool AuthorizationConfigured { get; init; }

    [JsonPropertyName("authorization_valid_from_utc")]
    public DateTimeOffset? AuthorizationValidFromUtc { get; init; }

    [JsonPropertyName("authorization_valid_until_utc")]
    public DateTimeOffset? AuthorizationValidUntilUtc { get; init; }

    [JsonPropertyName("next_scheduled_for_utc")]
    public DateTimeOffset? NextScheduledForUtc { get; init; }

    [JsonPropertyName("next_scheduled_for_local")]
    public string? NextScheduledForLocal { get; init; }

    [JsonPropertyName("last_trigger")]
    public BlackboxScheduleTrigger? LastTrigger { get; init; }

    [JsonPropertyName("suspended_reason")]
    public string? SuspendedReason { get; init; }
}

internal sealed class BlackboxSchedulePersistentState
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = PersistenceSchema.CurrentVersion;

    [JsonPropertyName("configuration")]
    public BlackboxScheduleConfiguration? Configuration { get; set; }

    [JsonPropertyName("suspended_reason")]
    public string? SuspendedReason { get; set; }

    [JsonPropertyName("tracked_run_id")]
    public string? TrackedRunId { get; set; }

    [JsonPropertyName("tracked_occurrence_key")]
    public string? TrackedOccurrenceKey { get; set; }

    [JsonPropertyName("last_trigger")]
    public BlackboxScheduleTrigger? LastTrigger { get; set; }
}

internal sealed class BlackboxScheduleConfiguration
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("scenario_id")]
    public string ScenarioId { get; set; } = BlackboxScenarioIds.Foundation;

    [JsonPropertyName("weekdays")]
    public List<int> Weekdays { get; set; } = [1, 2, 3, 4, 5];

    [JsonPropertyName("time_local")]
    public string TimeLocal { get; set; } = "10:00";

    [JsonPropertyName("valid")]
    public bool Valid { get; set; } = true;

    [JsonPropertyName("configured_at_utc")]
    public DateTimeOffset? ConfiguredAtUtc { get; set; }
}

internal sealed class BlackboxScheduleLedgerEntry
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = PersistenceSchema.CurrentVersion;

    [JsonPropertyName("occurrence_key")]
    public string OccurrenceKey { get; init; } = string.Empty;

    [JsonPropertyName("schedule_id")]
    public string ScheduleId { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("scheduled_for_utc")]
    public DateTimeOffset ScheduledForUtc { get; init; }

    [JsonPropertyName("recorded_at_utc")]
    public DateTimeOffset RecordedAtUtc { get; init; }

    [JsonPropertyName("run_id")]
    public string? RunId { get; init; }

    [JsonPropertyName("reason")]
    public string? Reason { get; init; }
}
