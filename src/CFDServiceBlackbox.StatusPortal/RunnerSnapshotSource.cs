using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CFDServiceBlackbox.StatusPortal;

public interface IRunnerSnapshotSource
{
    Task<RunnerSourceSnapshot> ReadAsync(CancellationToken cancellationToken);
}

public sealed class RunnerSnapshotSource(HttpClient client) : IRunnerSnapshotSource
{
    private const int MaximumHistoryPages = 50;

    public async Task<RunnerSourceSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var statusTask = ReadRequiredAsync<RunnerStatusSource>("/api/status", cancellationToken);
        var metricsTask = ReadRequiredAsync<RunnerMetricsSource>("/api/metrics", cancellationToken);
        var historyTask = ReadHistoryAsync(cancellationToken);
        var schedulesTask = ReadRequiredAsync<RunnerSchedulesSource>("/api/schedules", cancellationToken);
        var authenticatedBrowserTask = ReadOptionalAuthenticatedBrowserAsync(cancellationToken);
        var authenticatedBrowserHistoryTask = ReadOptionalAuthenticatedBrowserHistoryAsync(cancellationToken);

        await Task.WhenAll(statusTask, metricsTask, historyTask, schedulesTask, authenticatedBrowserTask, authenticatedBrowserHistoryTask).ConfigureAwait(false);

        var status = await statusTask.ConfigureAwait(false);
        var metrics = await metricsTask.ConfigureAwait(false);
        var history = await historyTask.ConfigureAwait(false);
        var schedules = await schedulesTask.ConfigureAwait(false);
        var authenticatedBrowser = await authenticatedBrowserTask.ConfigureAwait(false);
        var authenticatedBrowserHistory = await authenticatedBrowserHistoryTask.ConfigureAwait(false);
        RunnerRunSource? activeRun = null;
        if (!string.IsNullOrWhiteSpace(status.ActiveRunId))
            activeRun = await ReadOptionalRunAsync(status.ActiveRunId, cancellationToken).ConfigureAwait(false);

        return new RunnerSourceSnapshot(
            status,
            metrics,
            history.Runs,
            history.Warnings.Count,
            schedules.Schedules,
            activeRun,
            authenticatedBrowser,
            authenticatedBrowserHistory);
    }

    private async Task<RunnerHistorySource> ReadHistoryAsync(CancellationToken cancellationToken)
    {
        var runs = new List<RunnerRunSource>();
        var warnings = new List<object>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;

        for (var pageNumber = 0; pageNumber < MaximumHistoryPages; pageNumber++)
        {
            var path = "/api/runs?page_size=200";
            if (!string.IsNullOrWhiteSpace(cursor))
                path += $"&cursor={Uri.EscapeDataString(cursor)}";

            var page = await ReadRequiredAsync<RunnerHistorySource>(path, cancellationToken).ConfigureAwait(false);
            runs.AddRange(page.Runs ?? throw new InvalidDataException("后台运行历史缺少结果列表。"));
            warnings.AddRange(page.Warnings ?? throw new InvalidDataException("后台运行历史缺少告警列表。"));
            if (!page.HasMore) return page with { Runs = runs, Warnings = warnings };
            if (string.IsNullOrWhiteSpace(page.NextCursor) || !seenCursors.Add(page.NextCursor))
                throw new InvalidDataException("后台运行历史分页游标无效。");
            cursor = page.NextCursor;
        }

        throw new InvalidDataException("后台运行历史超过状态门户的安全分页上限。");
    }

    private async Task<T> ReadRequiredAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("后台只读接口返回了空响应。");
    }

    private async Task<RunnerAuthenticatedBrowserSource?> ReadOptionalAuthenticatedBrowserAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth-monitor/status");
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadFromJsonAsync<RunnerAuthenticatedBrowserSource>(
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                           NotSupportedException or InvalidDataException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<RunnerAuthenticatedHistoryEntry>> ReadOptionalAuthenticatedBrowserHistoryAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth-monitor/history");
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return [];
            var history = await response.Content.ReadFromJsonAsync<RunnerAuthenticatedHistorySource>(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return history?.Entries ?? [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                           NotSupportedException or InvalidDataException or OperationCanceledException)
        {
            return [];
        }
    }

    private async Task<RunnerRunSource?> ReadOptionalRunAsync(string runId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/runs/{Uri.EscapeDataString(runId)}");
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RunnerRunSource>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

public sealed record RunnerSourceSnapshot(
    RunnerStatusSource Status,
    RunnerMetricsSource Metrics,
    IReadOnlyList<RunnerRunSource> Runs,
    int HistoryWarningCount,
    IReadOnlyList<RunnerScheduleSource> Schedules,
    RunnerRunSource? ActiveRun,
    RunnerAuthenticatedBrowserSource? AuthenticatedBrowser = null,
    IReadOnlyList<RunnerAuthenticatedHistoryEntry>? AuthenticatedBrowserHistory = null);

public sealed record RunnerAuthenticatedHistorySource
{
    [JsonRequired, JsonPropertyName("entries")] public IReadOnlyList<RunnerAuthenticatedHistoryEntry> Entries { get; init; } = [];
}

public sealed record RunnerAuthenticatedHistoryEntry
{
    [JsonRequired, JsonPropertyName("observed_at_utc")] public DateTimeOffset ObservedAtUtc { get; init; }
    [JsonRequired, JsonPropertyName("state")] public string State { get; init; } = "UNKNOWN";
    [JsonRequired, JsonPropertyName("summary")] public string Summary { get; init; } = string.Empty;
}

public sealed record RunnerAuthenticatedBrowserSource
{
    [JsonPropertyName("session_verification")] public RunnerSessionVerificationSource? SessionVerification { get; init; }
    [JsonRequired, JsonPropertyName("result")] public string Result { get; init; } = string.Empty;
    [JsonRequired, JsonPropertyName("observed_at_utc")] public DateTimeOffset? ObservedAtUtc { get; init; }
    [JsonRequired, JsonPropertyName("target_accessed")] public bool TargetAccessed { get; init; }
    [JsonRequired, JsonPropertyName("profile_configured")] public bool ProfileConfigured { get; init; }
    [JsonRequired, JsonPropertyName("session_state")] public string SessionState { get; init; } = string.Empty;
    [JsonRequired, JsonPropertyName("surface")] public RunnerAuthenticatedSurfaceSource Surface { get; init; } = new();
    [JsonRequired, JsonPropertyName("identity")] public RunnerAuthenticatedIdentitySource Identity { get; init; } = new();
    [JsonRequired, JsonPropertyName("ai")] public RunnerAuthenticatedAiSource Ai { get; init; } = new();
    [JsonRequired, JsonPropertyName("failure_stage")] public string? FailureStage { get; init; }
}

public sealed record RunnerSessionVerificationSource
{
    [JsonRequired, JsonPropertyName("observed_at_utc")] public DateTimeOffset ObservedAtUtc { get; init; }
    [JsonRequired, JsonPropertyName("state")] public string State { get; init; } = string.Empty;
}

public sealed record RunnerAuthenticatedSurfaceSource
{
    [JsonRequired, JsonPropertyName("unauthenticated_gate_checked")] public bool UnauthenticatedGateChecked { get; init; }
    [JsonRequired, JsonPropertyName("unauthenticated_gate_passed")] public bool UnauthenticatedGatePassed { get; init; }
    [JsonRequired, JsonPropertyName("authenticated_floating_checked")] public bool AuthenticatedFloatingChecked { get; init; }
    [JsonRequired, JsonPropertyName("authenticated_floating_visible")] public bool AuthenticatedFloatingVisible { get; init; }
}

public sealed record RunnerAuthenticatedIdentitySource
{
    [JsonRequired, JsonPropertyName("authenticated")] public bool Authenticated { get; init; }
    [JsonRequired, JsonPropertyName("account_present")] public bool AccountPresent { get; init; }
    [JsonRequired, JsonPropertyName("device_present")] public bool DevicePresent { get; init; }
}

public sealed record RunnerAuthenticatedAiSource
{
    [JsonRequired, JsonPropertyName("request_sent")] public bool RequestSent { get; init; }
    [JsonRequired, JsonPropertyName("sse_started")] public bool SseStarted { get; init; }
    [JsonRequired, JsonPropertyName("terminal_received")] public bool TerminalReceived { get; init; }
    [JsonRequired, JsonPropertyName("tool_call_detected")] public bool ToolCallDetected { get; init; }
    [JsonRequired, JsonPropertyName("provider_or_key_input_required")] public bool ProviderOrKeyInputRequired { get; init; }
    [JsonRequired, JsonPropertyName("conversation_restored")] public bool ConversationRestored { get; init; }
}

public sealed record RunnerStatusSource
{
    [JsonRequired, JsonPropertyName("service")] public string? Service { get; init; }
    [JsonRequired, JsonPropertyName("state")] public string? State { get; init; }
    [JsonPropertyName("active_run_id")] public string? ActiveRunId { get; init; }
    [JsonRequired, JsonPropertyName("target_access_enabled")] public bool TargetAccessEnabled { get; init; }
    [JsonRequired, JsonPropertyName("target_service_configured")] public bool TargetServiceConfigured { get; init; }
    [JsonRequired, JsonPropertyName("readonly_access_enabled")] public bool ReadOnlyAccessEnabled { get; init; }
    [JsonRequired, JsonPropertyName("release_metadata_configured")] public bool ReleaseMetadataConfigured { get; init; }
    [JsonRequired, JsonPropertyName("allow_executor_observation")] public bool AllowExecutorObservation { get; init; }
    [JsonRequired, JsonPropertyName("allow_command_tests")] public bool AllowCommandTests { get; init; }
    [JsonRequired, JsonPropertyName("ai_command_orchestration_enabled")] public bool AiCommandOrchestrationEnabled { get; init; }
    [JsonRequired, JsonPropertyName("skill_package_enabled")] public bool SkillPackageEnabled { get; init; }

    public bool IsEnvironmentReady =>
        string.Equals(Service, "online", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(State, "READY", StringComparison.OrdinalIgnoreCase) &&
        TargetAccessEnabled && TargetServiceConfigured && ReadOnlyAccessEnabled &&
        ReleaseMetadataConfigured && AllowExecutorObservation && AllowCommandTests &&
        AiCommandOrchestrationEnabled && SkillPackageEnabled;
}

public sealed record RunnerMetricsSource
{
    [JsonRequired, JsonPropertyName("ready")] public bool Ready { get; init; }
    [JsonRequired, JsonPropertyName("service_state")] public string ServiceState { get; init; } = string.Empty;
    [JsonRequired, JsonPropertyName("evidence_warning_count")] public int EvidenceWarningCount { get; init; }
    [JsonRequired, JsonPropertyName("schedule_suspended")] public bool ScheduleSuspended { get; init; }
}

public sealed record RunnerHistorySource
{
    [JsonRequired, JsonPropertyName("runs")] public IReadOnlyList<RunnerRunSource> Runs { get; init; } = [];
    [JsonRequired, JsonPropertyName("warnings")] public IReadOnlyList<object> Warnings { get; init; } = [];
    [JsonRequired, JsonPropertyName("next_cursor")] public string? NextCursor { get; init; }
    [JsonRequired, JsonPropertyName("has_more")] public bool HasMore { get; init; }
}

public sealed record RunnerSchedulesSource
{
    [JsonRequired, JsonPropertyName("schedules")] public IReadOnlyList<RunnerScheduleSource> Schedules { get; init; } = [];
}

public sealed record RunnerRunSource
{
    [JsonPropertyName("run_id")] public string? RunId { get; init; }
    [JsonRequired, JsonPropertyName("scenario_id")] public string ScenarioId { get; init; } = string.Empty;
    [JsonPropertyName("case_ids")] public IReadOnlyList<string>? CaseIds { get; init; }
    [JsonRequired, JsonPropertyName("state")] public string State { get; init; } = string.Empty;
    [JsonPropertyName("target_accessed")] public bool TargetAccessed { get; init; }
    [JsonRequired, JsonPropertyName("started_at_utc")] public DateTimeOffset StartedAtUtc { get; init; }
    [JsonPropertyName("ended_at_utc")] public DateTimeOffset? EndedAtUtc { get; init; }
    [JsonPropertyName("duration_ms")] public long? DurationMs { get; init; }
    [JsonPropertyName("evidence_integrity")] public string? EvidenceIntegrity { get; init; }
    [JsonIgnore] public string? ObservedCode { get; private set; }
    [JsonPropertyName("observed_code")] private string? ObservedCodeWire { set => ObservedCode = value; }
    [JsonPropertyName("message")] public string? Message { get; init; }
    [JsonPropertyName("error_code")] public string? ErrorCode { get; init; }
    [JsonPropertyName("error_message")] public string? ErrorMessage { get; init; }
    [JsonRequired, JsonPropertyName("provenance")] public RunnerProvenanceSource? Provenance { get; init; }
    [JsonRequired, JsonPropertyName("steps")] public IReadOnlyList<RunnerStepSource> Steps { get; init; } = [];
}

public sealed record RunnerStepSource
{
    private string? observedCode;
    [JsonPropertyName("case_id")] public string? CaseId { get; init; }
    [JsonPropertyName("state")] public string? State { get; init; }
    [JsonIgnore] public string? ObservedCode { get => observedCode; init => observedCode = value; }
    [JsonInclude, JsonPropertyName("observed_code")] private string? ObservedCodeWire { set => observedCode = value; }
    [JsonPropertyName("http_status")] public int? HttpStatus { get; init; }
    [JsonPropertyName("started_at_utc")] public DateTimeOffset? StartedAtUtc { get; init; }
    [JsonPropertyName("ended_at_utc")] public DateTimeOffset? EndedAtUtc { get; init; }
    [JsonPropertyName("duration_ms")] public long? DurationMs { get; init; }
    [JsonPropertyName("assertions")] public IReadOnlyList<RunnerAssertionSource> Assertions { get; init; } = [];
}

public sealed record RunnerAssertionSource
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("passed")] public bool Passed { get; init; }
}

public sealed record RunnerProvenanceSource
{
    [JsonRequired, JsonPropertyName("run_origin")] public string? RunOrigin { get; init; }
    [JsonPropertyName("schedule_id")] public string? ScheduleId { get; init; }
    [JsonRequired, JsonPropertyName("monitor_profile_id")] public string? MonitorProfileId { get; init; }
    [JsonRequired, JsonPropertyName("monitor_request_id")] public string? MonitorRequestId { get; init; }
}

public sealed record RunnerScheduleSource
{
    [JsonPropertyName("legacy")] public bool Legacy { get; init; }
    [JsonPropertyName("read_only")] public bool ReadOnly { get; init; }
    [JsonPropertyName("schedule_id")] public string ScheduleId { get; init; } = string.Empty;
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }
    [JsonPropertyName("state")] public string State { get; init; } = string.Empty;
    [JsonPropertyName("cadence")] public string Cadence { get; init; } = string.Empty;
    [JsonPropertyName("timezone")] public string TimeZone { get; init; } = string.Empty;
    [JsonPropertyName("time_local")] public string TimeLocal { get; init; } = string.Empty;
    [JsonPropertyName("window_start_local")] public string WindowStartLocal { get; init; } = string.Empty;
    [JsonPropertyName("window_end_local")] public string WindowEndLocal { get; init; } = string.Empty;
    [JsonPropertyName("suspended_reason")] public string? SuspendedReason { get; init; }
    [JsonPropertyName("unavailable_reason")] public string? UnavailableReason { get; init; }
}
