using System.Globalization;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Scheduling;

public interface IBlackboxScheduleService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task TickAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default);
    Task<BlackboxScheduleUpdateResult> UpdateAsync(
        string scheduleId,
        BlackboxScheduleUpdateRequest request,
        CancellationToken cancellationToken = default);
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
            var configurationChanged = false;
            if (_store.State.Configuration is null)
            {
                _store.State.Configuration = new BlackboxScheduleConfiguration
                {
                    Enabled = _options.SchedulerEnabled && IsCurrentPlanConfigured(),
                    ScenarioId = BlackboxScenarioIds.Foundation,
                    Weekdays = _options.ScheduleWeekdays.ToList(),
                    TimeLocal = _options.ScheduleTimeLocal,
                    Valid = _options.IsScheduleConfigurationValid
                };
                configurationChanged = true;
            }
            else if (!NormalizePersistedConfiguration(_store.State.Configuration))
            {
                _store.State.Configuration.Valid = false;
                configurationChanged = true;
            }
            if (configurationChanged)
                await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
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

            var plan = CurrentPlan();
            var configuration = CurrentConfiguration();
            if (plan is null || !configuration.Enabled || !configuration.Valid || !_options.IsScheduleWindowConfigurationValid) return;

            var now = _clock.GetUtcNow();
            var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
            if (!configuration.Weekdays.Contains(ToIsoWeekday(localNow.DayOfWeek))) return;

            var scheduledLocal = ScheduledOccurrence(localNow, configuration, plan);
            var scheduledUtc = TimeZoneInfo.ConvertTimeToUtc(scheduledLocal, _timeZone);
            if (now < scheduledUtc) return;
            if (configuration.ConfiguredAtUtc.HasValue && scheduledUtc <= configuration.ConfiguredAtUtc.Value)
                return;

            var occurrenceKey = OccurrenceKey(plan.ScheduleId, scheduledUtc);
            if (_store.HasOccurrence(occurrenceKey)) return;
            if (!await _store.TryClaimAsync(plan.ScheduleId, occurrenceKey, scheduledUtc, now, cancellationToken).ConfigureAwait(false)) return;
            _store.State.TrackedOccurrenceKey = occurrenceKey;
            await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);

            var windowStart = AtLocalTime(localNow.Date, _options.ScheduleWindowStartLocal);
            var windowEnd = AtLocalTime(localNow.Date, _options.ScheduleWindowEndLocal);
            if (scheduledLocal < windowStart || scheduledLocal > windowEnd)
            {
                await RecordAsync(plan.ScheduleId, "SKIPPED_OUTSIDE_WINDOW", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_TIME_OUTSIDE_WINDOW", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (localNow.DateTime > windowEnd || now > scheduledUtc + PollAllowance)
            {
                await RecordAsync(plan.ScheduleId, "MISSED_DOWNTIME", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_OCCURRENCE_MISSED", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!HasConfiguredAuthorization() || !IsAuthorizationValid(scheduledUtc, now))
            {
                await RecordAsync(plan.ScheduleId, "SKIPPED_AUTH_WINDOW", occurrenceKey, scheduledUtc, now, null, "SCHEDULE_AUTHORIZATION_MISSING_OR_EXPIRED", cancellationToken).ConfigureAwait(false);
                return;
            }

            var scenarioBlockedReason = ScenarioBlockedReason(configuration.ScenarioId);
            if (scenarioBlockedReason is not null)
            {
                await RecordAsync(plan.ScheduleId, "SKIPPED_GATE", occurrenceKey, scheduledUtc, now, null, scenarioBlockedReason, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (_runs.ActiveRunId is not null)
            {
                await RecordAsync(plan.ScheduleId, "SKIPPED_ACTIVE_RUN", occurrenceKey, scheduledUtc, now, null, "RUN_ALREADY_ACTIVE", cancellationToken).ConfigureAwait(false);
                return;
            }

            var started = await _runs.StartAsync(
                configuration.ScenarioId,
                new BlackboxRunStartContext(
                    BlackboxRunOrigins.Scheduled,
                    plan.ScheduleId,
                    _options.ScheduleAuthorizationReference,
                    _options.ScheduleAuthorizedFromUtc,
                    _options.ScheduleAuthorizedUntilUtc),
                cancellationToken).ConfigureAwait(false);
            if (!started.Started)
            {
                var status = string.Equals(started.ErrorCode, "RUN_ALREADY_ACTIVE", StringComparison.Ordinal)
                    ? "SKIPPED_ACTIVE_RUN"
                    : "SKIPPED_START_FAILED";
                await RecordAsync(plan.ScheduleId, status, occurrenceKey, scheduledUtc, now, null, started.ErrorCode ?? "RUN_CREATE_FAILED", cancellationToken).ConfigureAwait(false);
                return;
            }

            _store.State.TrackedRunId = started.Run!.RunId;
            _store.State.TrackedOccurrenceKey = occurrenceKey;
            await RecordAsync(plan.ScheduleId, "STARTED", occurrenceKey, scheduledUtc, now, started.Run.RunId, null, cancellationToken).ConfigureAwait(false);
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
            var plan = CurrentPlan();
            var now = _clock.GetUtcNow();
            var snapshots = new List<BlackboxScheduleSnapshot> { BuildSnapshot(plan, now) };
            if (_store.HasLegacyArtifacts)
                snapshots.Add(BuildLegacySnapshot());
            return snapshots;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<BlackboxScheduleUpdateResult> UpdateAsync(
        string scheduleId,
        BlackboxScheduleUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plan = CurrentPlan();
            if (string.Equals(scheduleId, BlackboxScheduleConstants.LegacyScheduleId, StringComparison.OrdinalIgnoreCase))
                return UpdateError("SCHEDULE_LEGACY_READ_ONLY", "旧 weekday.foundation.v1 计划已冻结，只允许读取。请配置新的 weekday.foundation.v2。");
            if (plan is null || !string.Equals(scheduleId, plan.ScheduleId, StringComparison.OrdinalIgnoreCase))
                return UpdateError("SCHEDULE_NOT_FOUND", "找不到指定固定计划。");
            if (!string.IsNullOrWhiteSpace(_store.State.TrackedRunId))
                return UpdateError("SCHEDULE_RUN_ACTIVE", "该计划已有运行正在执行；请等待运行形成终态后再修改配置。");
            if (request.AdditionalFields is { Count: > 0 })
                return UpdateError("SCHEDULE_UPDATE_FIELDS_NOT_ALLOWED", "计划只允许配置 enabled、scenario_id、weekdays 和 time_local。");
            if (!request.Enabled.HasValue || request.ScenarioId is null || request.Weekdays is null || request.TimeLocal is null)
                return UpdateError("SCHEDULE_UPDATE_INCOMPLETE", "计划更新必须同时提供 enabled、scenario_id、weekdays 和 time_local。");

            var allowedScenarioIds = AllowedScenarioIds();
            var scenarioId = allowedScenarioIds.FirstOrDefault(id =>
                string.Equals(id, request.ScenarioId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (scenarioId is null)
                return UpdateError("SCHEDULE_SCENARIO_NOT_ALLOWED", "只能选择服务端登记且允许调度的固定场景。");
            if (!TryNormalizeWeekdays(request.Weekdays, out var weekdays))
                return UpdateError("SCHEDULE_WEEKDAYS_INVALID", "weekdays 必须是不重复的 1～7，且至少选择一天。");
            if (!TryNormalizeScheduleTime(request.TimeLocal, out var timeLocal))
                return UpdateError("SCHEDULE_TIME_INVALID", $"time_local 必须是 {_options.ScheduleWindowStartLocal}～{_options.ScheduleWindowEndLocal} 内的 HH:mm 时间。");

            var previous = _store.State.Configuration;
            _store.State.Configuration = new BlackboxScheduleConfiguration
            {
                Enabled = request.Enabled.Value,
                ScenarioId = scenarioId,
                Weekdays = weekdays,
                TimeLocal = timeLocal,
                Valid = true,
                ConfiguredAtUtc = _clock.GetUtcNow()
            };
            try
            {
                await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _store.State.Configuration = previous;
                throw;
            }
            return new BlackboxScheduleUpdateResult(true, BuildSnapshot(plan, _clock.GetUtcNow()));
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
                        ScheduleId = CurrentPlan()?.ScheduleId ?? BlackboxScheduleConstants.ScheduleId,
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
        string scheduleId,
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
            ScheduleId = scheduleId,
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

    private BlackboxScheduleSnapshot BuildSnapshot(BlackboxSchedulePlan? plan, DateTimeOffset now)
    {
        var configuration = CurrentConfiguration();
        var next = plan is null || !configuration.Valid || !_options.IsScheduleWindowConfigurationValid
            ? null
            : NextOccurrence(plan, configuration, now);
        return new BlackboxScheduleSnapshot
        {
            ScheduleId = plan?.ScheduleId ?? BlackboxScheduleConstants.ScheduleId,
            PlanId = plan?.PlanId ?? BlackboxScheduleConstants.PlanId,
            ContractId = BlackboxScenarioIds.ContractId,
            Legacy = false,
            ReadOnly = false,
            ScenarioIds = [configuration.ScenarioId],
            ScenarioId = configuration.ScenarioId,
            AllowedScenarioIds = AllowedScenarioIds(),
            Enabled = configuration.Enabled,
            State = ResolveState(plan, configuration, now),
            Weekdays = configuration.Weekdays.ToArray(),
            TimeLocal = configuration.TimeLocal,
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
        };
    }

    private BlackboxScheduleSnapshot BuildLegacySnapshot()
    {
        var configuration = _store.LegacyState?.Configuration;
        return new BlackboxScheduleSnapshot
        {
            ScheduleId = BlackboxScheduleConstants.LegacyScheduleId,
            PlanId = BlackboxScheduleConstants.LegacyPlanId,
            ContractId = CFDServiceBlackbox.Acceptance.AcceptanceContract.LegacyId,
            Legacy = true,
            ReadOnly = true,
            ScenarioIds = [configuration?.ScenarioId ?? BlackboxScenarioIds.HistoricalFoundationV2],
            ScenarioId = configuration?.ScenarioId ?? BlackboxScenarioIds.HistoricalFoundationV2,
            AllowedScenarioIds = [],
            Enabled = false,
            State = "LEGACY_CONTRACT_DISABLED",
            Weekdays = configuration?.Weekdays?.ToArray() ?? [1, 2, 3, 4, 5],
            TimeLocal = configuration?.TimeLocal ?? "10:00",
            WindowStartLocal = _options.ScheduleWindowStartLocal,
            WindowEndLocal = _options.ScheduleWindowEndLocal,
            RetryCount = 0,
            StopOnNonPassed = true,
            AuthorizationConfigured = false,
            LastTrigger = _store.LegacyState?.LastTrigger,
            SuspendedReason = _store.LegacyState?.SuspendedReason ?? "LEGACY_CONTRACT_DISABLED"
        };
    }

    private string ResolveState(
        BlackboxSchedulePlan? plan,
        BlackboxScheduleConfiguration configuration,
        DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return "SUSPENDED";
        if (!configuration.Enabled) return "DISABLED";
        if (!configuration.Valid || !_options.IsScheduleWindowConfigurationValid) return "CONFIGURATION_INVALID";
        if (plan is null) return "PLAN_NOT_REGISTERED";
        if (!HasConfiguredAuthorization() || !IsAuthorizationValid(now, now)) return "AUTHORIZATION_REQUIRED";
        if (!string.IsNullOrWhiteSpace(_store.State.TrackedRunId)) return "RUNNING";
        var lastStatus = _store.State.LastTrigger?.Status;
        if (!string.IsNullOrWhiteSpace(lastStatus) &&
            (lastStatus.StartsWith("SKIPPED", StringComparison.Ordinal) ||
             lastStatus.StartsWith("MISSED", StringComparison.Ordinal)) &&
            IsToday(_store.State.LastTrigger!.ScheduledForUtc, now))
            return lastStatus;
        if (ScenarioBlockedReason(configuration.ScenarioId) is not null) return "GATE_BLOCKED";
        return "READY";
    }

    private bool IsToday(DateTimeOffset occurrence, DateTimeOffset now) =>
        TimeZoneInfo.ConvertTime(occurrence, _timeZone).Date ==
        TimeZoneInfo.ConvertTime(now, _timeZone).Date;

    private bool HasConfiguredAuthorization() =>
        IsCurrentPlanConfigured() &&
        !string.IsNullOrWhiteSpace(_options.ScheduleAuthorizationReference) &&
        _options.ScheduleAuthorizedFromUtc.HasValue &&
        _options.ScheduleAuthorizedUntilUtc.HasValue &&
        _options.ScheduleAuthorizedFromUtc < _options.ScheduleAuthorizedUntilUtc;

    private bool IsAuthorizationValid(DateTimeOffset scheduledForUtc, DateTimeOffset now) =>
        HasConfiguredAuthorization() &&
        scheduledForUtc >= _options.ScheduleAuthorizedFromUtc &&
        scheduledForUtc <= _options.ScheduleAuthorizedUntilUtc &&
        now <= _options.ScheduleAuthorizedUntilUtc;

    private BlackboxSchedulePlan CurrentPlan() =>
        BlackboxScheduleCatalog.Find(_options.SchedulePlanId) is { } plan &&
        !string.Equals(plan.PlanId, BlackboxScheduleConstants.LegacyPlanId, StringComparison.OrdinalIgnoreCase)
            ? plan
            : BlackboxScheduleCatalog.Find(BlackboxScheduleConstants.PlanId)!;

    private bool IsCurrentPlanConfigured() =>
        string.Equals(_options.SchedulePlanId, BlackboxScheduleConstants.PlanId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_options.SchedulePlanId, BlackboxScheduleConstants.HourlyPlanId, StringComparison.OrdinalIgnoreCase);

    private DateTimeOffset? NextOccurrence(
        BlackboxSchedulePlan plan,
        BlackboxScheduleConfiguration configuration,
        DateTimeOffset now)
    {
        var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
        for (var offset = 0; offset <= 14; offset++)
        {
            var date = localNow.Date.AddDays(offset);
            if (!configuration.Weekdays.Contains(ToIsoWeekday(date.DayOfWeek))) continue;
            var first = AtLocalTime(date, configuration.TimeLocal);
            var last = AtLocalTime(date, _options.ScheduleWindowEndLocal);
            var interval = plan.IntervalMinutes > 0
                ? TimeSpan.FromMinutes(plan.IntervalMinutes)
                : TimeSpan.Zero;
            for (var local = first; local <= last; local = interval == TimeSpan.Zero ? last.AddTicks(1) : local.Add(interval))
            {
                var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
                if (utc > now) return utc;
            }
        }
        return null;
    }

    private DateTime ScheduledOccurrence(
        DateTimeOffset localNowUtc,
        BlackboxScheduleConfiguration configuration,
        BlackboxSchedulePlan plan)
    {
        var localNow = TimeZoneInfo.ConvertTime(localNowUtc, _timeZone);
        var first = AtLocalTime(localNow.Date, configuration.TimeLocal);
        if (plan.IntervalMinutes <= 0 || localNow.DateTime < first)
            return first;

        var interval = TimeSpan.FromMinutes(plan.IntervalMinutes);
        var elapsed = localNow.DateTime - first;
        var periods = elapsed.Ticks / interval.Ticks;
        return first.AddTicks(periods * interval.Ticks);
    }

    private BlackboxScheduleConfiguration CurrentConfiguration() =>
        _store.State.Configuration ?? throw new InvalidOperationException("Schedule configuration is not initialized.");

    private IReadOnlyList<string> AllowedScenarioIds()
    {
        var registered = _runs.Scenarios.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The current long-lived schedule authorization contract is scoped to
        // weekday.foundation.v2 only. Other registered tracks keep separate
        // authorization and must not inherit the Foundation approval.
        return new[] { BlackboxScenarioIds.Foundation }
            .Where(registered.Contains)
            .ToArray();
    }

    private string? ScenarioBlockedReason(string scenarioId)
    {
        if (!AllowedScenarioIds().Contains(scenarioId, StringComparer.OrdinalIgnoreCase))
            return "SCHEDULE_SCENARIO_NOT_REGISTERED";
        return _options.FoundationBlockedReason;
    }

    private bool NormalizePersistedConfiguration(BlackboxScheduleConfiguration configuration)
    {
        var scenarioId = AllowedScenarioIds().FirstOrDefault(id =>
            string.Equals(id, configuration.ScenarioId, StringComparison.OrdinalIgnoreCase));
        if (!configuration.Valid || scenarioId is null ||
            !TryNormalizeWeekdays(configuration.Weekdays, out var weekdays) ||
            !TryNormalizeScheduleTime(configuration.TimeLocal, out var timeLocal))
            return false;
        configuration.ScenarioId = scenarioId;
        configuration.Weekdays = weekdays;
        configuration.TimeLocal = timeLocal;
        return true;
    }

    private bool TryNormalizeScheduleTime(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) ||
            !TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return false;
        var windowStart = TimeOnly.ParseExact(_options.ScheduleWindowStartLocal, "HH:mm", CultureInfo.InvariantCulture);
        var windowEnd = TimeOnly.ParseExact(_options.ScheduleWindowEndLocal, "HH:mm", CultureInfo.InvariantCulture);
        if (!_options.IsScheduleWindowConfigurationValid || time < windowStart || time > windowEnd)
            return false;
        normalized = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return true;
    }

    private static bool TryNormalizeWeekdays(IReadOnlyList<int>? requested, out List<int> normalized)
    {
        if (requested is null)
        {
            normalized = [];
            return false;
        }
        normalized = requested.Distinct().OrderBy(day => day).ToList();
        return requested.Count > 0 &&
               requested.All(day => day is >= 1 and <= 7) &&
               normalized.Count == requested.Count;
    }

    private static BlackboxScheduleUpdateResult UpdateError(string code, string message) =>
        new(false, null, code, message);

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
    ILogger<BlackboxScheduleWorker> logger,
    OperationalMetrics? metrics = null) : BackgroundService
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
                metrics?.RecordOperationalError();
                logger.LogError(
                    OperationalEventIds.ScheduleTickFailed,
                    "Controlled blackbox scheduler tick failed. exception_type={ExceptionType} target_retry_count={TargetRetryCount}",
                    BlackboxRedactor.FixedExceptionType(ex.GetType().Name),
                    0);
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
        }
    }
}
