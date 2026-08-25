using System.Globalization;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Scheduling;

public interface IBlackboxScheduleService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task TickAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default);
}

public sealed class BlackboxScheduleService : IBlackboxScheduleService
{
    private static readonly TimeSpan PollAllowance = TimeSpan.FromMinutes(2);
    private readonly BlackboxOptions _options;
    private readonly IBlackboxRunManager _runs;
    private readonly TimeProvider _clock;
    private readonly BlackboxScheduleStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeZoneInfo _timeZone;
    private int _initialized;

    public BlackboxScheduleService(
        BlackboxOptions options,
        IBlackboxRunManager runs,
        IBlackboxEvidenceStore evidence,
        TimeProvider? clock = null)
    {
        _options = options;
        _runs = runs;
        _clock = clock ?? TimeProvider.System;
        _store = new BlackboxScheduleStore(evidence.RootDirectory);
        _timeZone = ResolveChinaTimeZone();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized != 0) return;
            await _store.InitializeAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(_store.State.TrackedOccurrenceKey) &&
                string.IsNullOrWhiteSpace(_store.State.TrackedRunId))
            {
                await SuspendAsync("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", cancellationToken).ConfigureAwait(false);
                _initialized = 1;
                return;
            }
            await ReconcileTrackedRunAsync(recovering: true, cancellationToken).ConfigureAwait(false);
            _initialized = 1;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await ReconcileTrackedRunAsync(recovering: false, cancellationToken).ConfigureAwait(false))
                return;
            if (!string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return;

            var plan = BlackboxScheduleCatalog.Find(_options.SchedulePlanId);
            if (plan is null || !_options.SchedulerEnabled || !_options.IsScheduleConfigurationValid) return;

            var now = _clock.GetUtcNow();
            var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
            if (!_options.ScheduleWeekdays.Contains(ToIsoWeekday(localNow.DayOfWeek))) return;

            var scheduledLocal = AtLocalTime(localNow.Date, _options.ScheduleTimeLocal);
            var scheduledUtc = TimeZoneInfo.ConvertTimeToUtc(scheduledLocal, _timeZone);
            if (now < scheduledUtc) return;

            var occurrenceKey = OccurrenceKey(plan.ScheduleId, scheduledUtc);
            if (_store.HasOccurrence(occurrenceKey)) return;
            if (!await _store.TryClaimAsync(occurrenceKey, scheduledUtc, now, cancellationToken).ConfigureAwait(false)) return;
            _store.State.TrackedOccurrenceKey = occurrenceKey;
            await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);

            var windowStart = AtLocalTime(localNow.Date, _options.ScheduleWindowStartLocal);
            var windowEnd = AtLocalTime(localNow.Date, _options.ScheduleWindowEndLocal);
            if (scheduledLocal < windowStart || scheduledLocal > windowEnd)
            {
                await RecordAsync("SKIPPED_OUTSIDE_WINDOW", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_TIME_OUTSIDE_WINDOW", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (localNow.DateTime > windowEnd || now > scheduledUtc + PollAllowance)
            {
                await RecordAsync("MISSED_DOWNTIME", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_OCCURRENCE_MISSED", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!HasConfiguredAuthorization() || !IsAuthorizationValid(scheduledUtc, now))
            {
                await RecordAsync("SKIPPED_AUTH_WINDOW", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_AUTHORIZATION_MISSING_OR_EXPIRED", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (_options.FoundationBlockedReason is not null ||
                !plan.ScenarioIds.All(id => _runs.Scenarios.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))))
            {
                await RecordAsync("SKIPPED_GATE", occurrenceKey, scheduledUtc, now, null, _options.FoundationBlockedReason ?? "SCHEDULE_SCENARIO_NOT_REGISTERED", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (_runs.ActiveRunId is not null)
            {
                await RecordAsync("SKIPPED_ACTIVE_RUN", occurrenceKey, scheduledUtc, now, null, "RUN_ALREADY_ACTIVE", cancellationToken).ConfigureAwait(false);
                return;
            }

            var started = await _runs.StartAsync(plan.ScenarioIds[0], cancellationToken).ConfigureAwait(false);
            if (!started.Started)
            {
                var status = string.Equals(started.ErrorCode, "RUN_ALREADY_ACTIVE", StringComparison.Ordinal)
                    ? "SKIPPED_ACTIVE_RUN"
                    : "SKIPPED_START_FAILED";
                await RecordAsync(status, occurrenceKey, scheduledUtc, now, null, started.ErrorCode ?? "RUN_CREATE_FAILED", cancellationToken).ConfigureAwait(false);
                return;
            }

            _store.State.TrackedRunId = started.Run!.RunId;
            _store.State.TrackedOccurrenceKey = occurrenceKey;
            await RecordAsync("STARTED", occurrenceKey, scheduledUtc, now, started.Run.RunId, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plan = BlackboxScheduleCatalog.Find(_options.SchedulePlanId);
            var now = _clock.GetUtcNow();
            var next = plan is null ? null : NextOccurrence(now);
            var state = ResolveState(plan, now);
            return
            [
                new BlackboxScheduleSnapshot
                {
                    ScheduleId = plan?.ScheduleId ?? BlackboxScheduleConstants.ScheduleId,
                    PlanId = _options.SchedulePlanId,
                    ScenarioIds = plan?.ScenarioIds ?? [],
                    Enabled = _options.SchedulerEnabled,
                    State = state,
                    Weekdays = _options.ScheduleWeekdays.ToArray(),
                    TimeLocal = _options.ScheduleTimeLocal,
                    WindowStartLocal = _options.ScheduleWindowStartLocal,
                    WindowEndLocal = _options.ScheduleWindowEndLocal,
                    RetryCount = plan?.RetryCount ?? 0,
                    StopOnNonPassed = plan?.StopOnNonPassed ?? true,
                    AuthorizationConfigured = HasConfiguredAuthorization(),
                    AuthorizationValidFromUtc = _options.ScheduleAuthorizedFromUtc,
                    AuthorizationValidUntilUtc = _options.ScheduleAuthorizedUntilUtc,
                    NextScheduledForUtc = next,
                    NextScheduledForLocal = next is null ? null : FormatLocal(next.Value),
                    LastTrigger = _store.State.LastTrigger,
                    SuspendedReason = _store.State.SuspendedReason
                }
            ];
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> ReconcileTrackedRunAsync(bool recovering, CancellationToken cancellationToken)
    {
        var runId = _store.State.TrackedRunId;
        if (string.IsNullOrWhiteSpace(runId)) return false;
        var run = await _runs.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            await SuspendAsync("SCHEDULE_RUN_EVIDENCE_MISSING", cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (run.State.IsTerminal())
        {
            if (run.State == BlackboxRunState.PASSED && !string.IsNullOrWhiteSpace(run.FinalCommitId))
            {
                if (!string.IsNullOrWhiteSpace(_store.State.TrackedOccurrenceKey))
                {
                    await _store.AppendAsync(new BlackboxScheduleLedgerEntry
                    {
                        OccurrenceKey = _store.State.TrackedOccurrenceKey,
                        ScheduleId = BlackboxScheduleConstants.ScheduleId,
                        Status = "COMPLETED",
                        ScheduledForUtc = _store.State.LastTrigger?.ScheduledForUtc ?? _clock.GetUtcNow(),
                        RecordedAtUtc = _clock.GetUtcNow(),
                        RunId = runId
                    }, cancellationToken).ConfigureAwait(false);
                }
                _store.State.TrackedRunId = null;
                _store.State.TrackedOccurrenceKey = null;
                await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }
            await SuspendAsync(
                run.State == BlackboxRunState.PASSED ||
                run.ObservedCode == "FINAL_EVIDENCE_NOT_COMMITTED"
                    ? "SCHEDULE_FINAL_EVIDENCE_INVALID"
                    : $"SCHEDULE_RUN_{run.State}",
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (string.Equals(run.ObservedCode, "FINAL_EVIDENCE_PERSIST_FAILED", StringComparison.Ordinal))
        {
            await SuspendAsync("SCHEDULE_FINAL_EVIDENCE_INVALID", cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (recovering && !string.Equals(_runs.ActiveRunId, runId, StringComparison.OrdinalIgnoreCase))
        {
            await SuspendAsync("SCHEDULE_RUN_INTERRUPTED_OR_UNCOMMITTED", cancellationToken).ConfigureAwait(false);
            return true;
        }
        return true;
    }

    private async Task SuspendAsync(string reason, CancellationToken cancellationToken)
    {
        _store.State.SuspendedReason = reason;
        await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordAsync(
        string status,
        string occurrenceKey,
        DateTimeOffset scheduledForUtc,
        DateTimeOffset now,
        string? runId,
        string? reason,
        CancellationToken cancellationToken)
    {
        await _store.AppendAsync(new BlackboxScheduleLedgerEntry
        {
            OccurrenceKey = occurrenceKey,
            ScheduleId = BlackboxScheduleConstants.ScheduleId,
            Status = status,
            ScheduledForUtc = scheduledForUtc,
            RecordedAtUtc = now,
            RunId = runId,
            Reason = reason
        }, cancellationToken).ConfigureAwait(false);
        _store.State.LastTrigger = new BlackboxScheduleTrigger
        {
            Status = status,
            ScheduledForUtc = scheduledForUtc,
            ScheduledForLocal = FormatLocal(scheduledForUtc),
            RecordedAtUtc = now,
            RunId = runId,
            Reason = reason
        };
        if (runId is null)
        {
            _store.State.TrackedRunId = null;
            _store.State.TrackedOccurrenceKey = null;
        }
        await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private string ResolveState(BlackboxSchedulePlan? plan, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return "SUSPENDED";
        if (!_options.SchedulerEnabled) return "DISABLED";
        if (!_options.IsScheduleConfigurationValid) return "CONFIGURATION_INVALID";
        if (plan is null) return "PLAN_NOT_REGISTERED";
        if (!HasConfiguredAuthorization() || !IsAuthorizationValid(now, now)) return "AUTHORIZATION_REQUIRED";
        if (!string.IsNullOrWhiteSpace(_store.State.TrackedRunId)) return "RUNNING";
        var lastStatus = _store.State.LastTrigger?.Status;
        if (!string.IsNullOrWhiteSpace(lastStatus) &&
            (lastStatus.StartsWith("SKIPPED", StringComparison.Ordinal) ||
             lastStatus.StartsWith("MISSED", StringComparison.Ordinal)) &&
            IsToday(_store.State.LastTrigger!.ScheduledForUtc, now))
            return lastStatus;
        if (_options.FoundationBlockedReason is not null) return "GATE_BLOCKED";
        return "READY";
    }

    private bool IsToday(DateTimeOffset occurrence, DateTimeOffset now) =>
        TimeZoneInfo.ConvertTime(occurrence, _timeZone).Date ==
        TimeZoneInfo.ConvertTime(now, _timeZone).Date;

    private bool HasConfiguredAuthorization() =>
        !string.IsNullOrWhiteSpace(_options.ScheduleAuthorizationReference) &&
        _options.ScheduleAuthorizedFromUtc.HasValue &&
        _options.ScheduleAuthorizedUntilUtc.HasValue &&
        _options.ScheduleAuthorizedFromUtc < _options.ScheduleAuthorizedUntilUtc;

    private bool IsAuthorizationValid(DateTimeOffset scheduledForUtc, DateTimeOffset now) =>
        HasConfiguredAuthorization() &&
        scheduledForUtc >= _options.ScheduleAuthorizedFromUtc &&
        scheduledForUtc <= _options.ScheduleAuthorizedUntilUtc &&
        now <= _options.ScheduleAuthorizedUntilUtc;

    private DateTimeOffset? NextOccurrence(DateTimeOffset now)
    {
        var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
        for (var offset = 0; offset <= 14; offset++)
        {
            var date = localNow.Date.AddDays(offset);
            if (!_options.ScheduleWeekdays.Contains(ToIsoWeekday(date.DayOfWeek))) continue;
            var local = AtLocalTime(date, _options.ScheduleTimeLocal);
            var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
            if (utc > now) return utc;
        }
        return null;
    }

    private string FormatLocal(DateTimeOffset utc) =>
        TimeZoneInfo.ConvertTime(utc, _timeZone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static DateTime AtLocalTime(DateTime date, string time)
    {
        var parsed = TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture);
        return DateTime.SpecifyKind(date.Add(parsed.ToTimeSpan()), DateTimeKind.Unspecified);
    }

    private static int ToIsoWeekday(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    private static string OccurrenceKey(string scheduleId, DateTimeOffset scheduledForUtc) =>
        $"{scheduleId}|{scheduledForUtc.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}";

    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
    }
}

public sealed class BlackboxScheduleWorker(
    IBlackboxScheduleService schedules,
    ILogger<BlackboxScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await schedules.TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Controlled blackbox scheduler tick failed.");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
        }
    }
}
