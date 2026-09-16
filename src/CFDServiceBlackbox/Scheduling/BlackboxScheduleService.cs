using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Scheduling;

public interface IBlackboxScheduleService
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task TickAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default);
    Task<BlackboxScheduleUpdateResult> UpdateAsync(string scheduleId, BlackboxScheduleUpdateRequest request, CancellationToken cancellationToken = default);
    Task<BlackboxScheduleActionResult> RevokeAuthorizationAsync(string scheduleId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BlackboxScheduleActionResult(false, null, "SCHEDULE_NOT_SUPPORTED", "计划不支持撤销授权。"));
    Task<BlackboxScheduleActionResult> ResumeAsync(string scheduleId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BlackboxScheduleActionResult(false, null, "SCHEDULE_NOT_SUPPORTED", "计划不支持恢复。"));
    Task<IReadOnlyList<BlackboxScheduleOccurrence>> GetOccurrencesAsync(string scheduleId, int limit = 20, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BlackboxScheduleOccurrence>>([]);
}

public sealed class BlackboxScheduleService : IBlackboxScheduleService
{
    private static readonly TimeSpan PollAllowance = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaximumAuthorization = TimeSpan.FromDays(7);
    private readonly BlackboxOptions _options;
    private readonly IBlackboxRunManager _runs;
    private readonly TimeProvider _clock;
    private readonly BlackboxScheduleStore _store;
    private readonly IAuthenticatedMonitorStatusReader? _authenticatedMonitor;
    private readonly IAuthenticatedMonitorRunner? _authenticatedMonitorRunner;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeZoneInfo _timeZone;
    private volatile bool _authenticatedSessionUsable;
    private int _initialized;

    public BlackboxScheduleService(BlackboxOptions options, IBlackboxRunManager runs, IBlackboxEvidenceStore evidence, TimeProvider? clock = null, IAuthenticatedMonitorStatusReader? authenticatedMonitor = null, IAuthenticatedMonitorRunner? authenticatedMonitorRunner = null)
    {
        _options = options;
        _runs = runs;
        _clock = clock ?? TimeProvider.System;
        _store = new BlackboxScheduleStore(evidence.RootDirectory);
        _authenticatedMonitor = authenticatedMonitor;
        _authenticatedMonitorRunner = authenticatedMonitorRunner;
        _timeZone = ResolveChinaTimeZone();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized != 0) return;
            await _store.InitializeAsync(cancellationToken).ConfigureAwait(false);
            var changed = false;
            if (_store.State.Configuration is null)
            {
                // v1/v2 options and authorization deliberately do not flow into v3.
                _store.State.Configuration = new BlackboxScheduleConfiguration
                {
                    Enabled = false,
                    Cadence = BlackboxScheduleCadences.Hourly,
                    TimeLocal = NormalizeInitialTime(_options.ScheduleTimeLocal, BlackboxScheduleCadences.Hourly),
                    Valid = true
                };
                changed = true;
            }
            else if (!NormalizePersistedConfiguration(_store.State.Configuration) || !NormalizePersistedAuthorization(_store.State.Authorization))
            {
                _store.State.Configuration.Valid = false;
                changed = true;
            }
            if (changed && _store.StateWritable) await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(_store.State.TrackedOccurrenceKey) && string.IsNullOrWhiteSpace(_store.State.TrackedRunId))
            {
                await SuspendAsync("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", cancellationToken).ConfigureAwait(false);
                _initialized = 1;
                return;
            }
            await ReconcileTrackedRunAsync(recovering: true, cancellationToken).ConfigureAwait(false);
            _initialized = 1;
        }
        finally { _gate.Release(); }
    }

    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        await RefreshAuthenticationAsync(cancellationToken).ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(_store.State.TrackedOccurrenceKey) && string.IsNullOrWhiteSpace(_store.State.TrackedRunId))
            {
                await SuspendAsync("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", cancellationToken).ConfigureAwait(false);
                return;
            }
            if (await ReconcileTrackedRunAsync(recovering: false, cancellationToken).ConfigureAwait(false)) return;
            if (!string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return;

            var configuration = CurrentConfiguration();
            if (!configuration.Enabled || !IsConfigurationValid(configuration)) return;
            var now = _clock.GetUtcNow();
            var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
            if (!IsEligibleDay(localNow.DayOfWeek, configuration.Cadence)) return;
            var scheduledLocal = ScheduledOccurrence(localNow, configuration);
            var scheduledUtc = TimeZoneInfo.ConvertTimeToUtc(scheduledLocal, _timeZone);
            if (now < scheduledUtc || configuration.ConfiguredAtUtc.HasValue && scheduledUtc <= configuration.ConfiguredAtUtc.Value) return;

            var key = OccurrenceKey(scheduledUtc);
            if (_store.HasOccurrence(key) || !await _store.TryClaimAsync(BlackboxScheduleConstants.ScheduleId, key, scheduledUtc, now, cancellationToken).ConfigureAwait(false)) return;
            try
            {
                _store.State.TrackedOccurrenceKey = key;
                await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
                var allDayHourly = configuration.Cadence == BlackboxScheduleCadences.Hourly;
                var windowStart = allDayHourly ? localNow.Date : AtLocalTime(localNow.Date, _options.ScheduleWindowStartLocal);
                var windowEnd = allDayHourly ? localNow.Date.AddDays(1).AddTicks(-1) : AtLocalTime(localNow.Date, _options.ScheduleWindowEndLocal);
                if (!allDayHourly && (scheduledLocal < windowStart || scheduledLocal > windowEnd))
                {
                    await RecordAsync("SKIPPED_OUTSIDE_WINDOW", key, scheduledUtc, now, null, null, null, "SCHEDULE_TIME_OUTSIDE_WINDOW", cancellationToken).ConfigureAwait(false);
                    return;
                }
                if (localNow.DateTime > windowEnd || now > scheduledUtc + PollAllowance)
                {
                    await RecordAsync("MISSED_DOWNTIME", key, scheduledUtc, now, null, null, null, "SCHEDULE_OCCURRENCE_MISSED", cancellationToken).ConfigureAwait(false);
                    return;
                }
                if (!IsAuthorizationValid(scheduledUtc, now))
                {
                    await RecordAsync("SKIPPED_AUTH_WINDOW", key, scheduledUtc, now, null, null, null, "SCHEDULE_AUTHORIZATION_MISSING_OR_EXPIRED", cancellationToken).ConfigureAwait(false);
                    return;
                }
                var blocked = ScenarioBlockedReason();
                if (blocked is not null)
                {
                    await RecordAsync("SKIPPED_GATE", key, scheduledUtc, now, null, null, null, blocked, cancellationToken).ConfigureAwait(false);
                    return;
                }
                if (_runs.ActiveRunId is not null)
                {
                    await RecordAsync("SKIPPED_ACTIVE_RUN", key, scheduledUtc, now, null, null, null, "RUN_ALREADY_ACTIVE", cancellationToken).ConfigureAwait(false);
                    return;
                }

                var authorization = _store.State.Authorization!;
                var started = await _runs.StartAsync(
                    BlackboxScheduleConstants.ScenarioId,
                    new BlackboxRunStartContext(
                        BlackboxRunOrigins.Scheduled,
                        BlackboxScheduleConstants.ScheduleId,
                        null,
                        authorization.AuthorizedFromUtc,
                        authorization.AuthorizedUntilUtc,
                        authorization.ReferenceFingerprint),
                    cancellationToken).ConfigureAwait(false);
                if (!started.Started)
                {
                    var active = string.Equals(started.ErrorCode, "RUN_ALREADY_ACTIVE", StringComparison.Ordinal);
                    await RecordAsync(active ? "SKIPPED_ACTIVE_RUN" : "SKIPPED_START_FAILED", key, scheduledUtc, now, null, null, null, started.ErrorCode ?? "RUN_CREATE_FAILED", cancellationToken).ConfigureAwait(false);
                    if (!active) await SuspendAsync("SCHEDULE_RUN_CREATE_FAILED", cancellationToken).ConfigureAwait(false);
                    return;
                }
                _store.State.TrackedRunId = started.Run!.RunId;
                await RecordAsync("STARTED", key, scheduledUtc, now, started.Run.RunId, null, null, null, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                await RecordAsync("FAILED", key, scheduledUtc, _clock.GetUtcNow(), null, null, null, "SCHEDULE_DISPATCH_INTERRUPTED", CancellationToken.None).ConfigureAwait(false);
                await SuspendAsync("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<BlackboxScheduleSnapshot>> ListAsync(CancellationToken cancellationToken = default)
    {
        await RefreshAuthenticationAsync(cancellationToken).ConfigureAwait(false);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = new List<BlackboxScheduleSnapshot> { BuildSnapshot(_clock.GetUtcNow()) };
            if (_store.HasHistoricalV2Artifacts) result.Add(BuildHistoricalSnapshot(_store.HistoricalV2State, BlackboxScheduleConstants.HistoricalV2ScheduleId, BlackboxScheduleConstants.HistoricalV2PlanId));
            if (_store.HasLegacyV1Artifacts) result.Add(BuildHistoricalSnapshot(_store.LegacyV1State, BlackboxScheduleConstants.LegacyScheduleId, BlackboxScheduleConstants.LegacyPlanId));
            return result;
        }
        finally { _gate.Release(); }
    }

    public async Task<BlackboxScheduleUpdateResult> UpdateAsync(string scheduleId, BlackboxScheduleUpdateRequest request, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsCurrentSchedule(scheduleId)) return UpdateError(IsHistoricalSchedule(scheduleId) ? "SCHEDULE_LEGACY_READ_ONLY" : "SCHEDULE_NOT_FOUND", IsHistoricalSchedule(scheduleId) ? "旧 Foundation 计划已冻结，只允许读取。" : "找不到指定固定计划。");
            if (!string.IsNullOrWhiteSpace(_store.State.TrackedRunId) &&
                string.Equals(_runs.ActiveRunId, _store.State.TrackedRunId, StringComparison.OrdinalIgnoreCase))
                return UpdateError("SCHEDULE_RUN_ACTIVE", "该计划已有运行正在执行；请等待运行形成终态后再修改配置。");
            if (request.AdditionalFields is { Count: > 0 } || request.Authorization?.AdditionalFields is { Count: > 0 } || request.ScenarioId is not null || request.Weekdays is not null)
                return UpdateError("SCHEDULE_UPDATE_FIELDS_NOT_ALLOWED", "计划只允许配置 enabled、cadence、time_local 和可选 authorization。");
            if (!request.Enabled.HasValue || request.Cadence is null || request.TimeLocal is null)
                return UpdateError("SCHEDULE_UPDATE_INCOMPLETE", "计划更新必须提供 enabled、cadence 和 time_local。");
            if (!BlackboxScheduleCadences.TryNormalize(request.Cadence, out var cadence)) return UpdateError("SCHEDULE_CADENCE_INVALID", "cadence 只能是 DAILY、WEEKDAYS、HOURLY 或 HOURLY_WEEKDAYS。");
            if (!TryNormalizeScheduleTime(request.TimeLocal, cadence, out var timeLocal))
                return UpdateError("SCHEDULE_TIME_INVALID", cadence == BlackboxScheduleCadences.Hourly
                    ? "HOURLY 的 time_local 必须是 HH:mm，其中分钟作为每小时的触发锚点。"
                    : $"time_local 必须是 {_options.ScheduleWindowStartLocal}～{_options.ScheduleWindowEndLocal} 内的 HH:mm 时间。");
            if (!TryBuildAuthorization(request.Authorization, out var newAuthorization, out var authorizationError)) return authorizationError!;
            var effectiveAuthorization = newAuthorization ?? _store.State.Authorization;
            if (request.Enabled.Value && !IsAuthorizationValid(effectiveAuthorization, _clock.GetUtcNow(), _clock.GetUtcNow()))
                return UpdateError("SCHEDULE_AUTHORIZATION_REQUIRED", "启用计划必须提供当前有效且不超过 7 天的授权。");

            var previousConfiguration = _store.State.Configuration;
            var previousAuthorization = _store.State.Authorization;
            _store.State.Configuration = new BlackboxScheduleConfiguration { Enabled = request.Enabled.Value, Cadence = cadence, TimeLocal = timeLocal, Valid = true, ConfiguredAtUtc = _clock.GetUtcNow() };
            if (newAuthorization is not null) _store.State.Authorization = newAuthorization;
            try { await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false); }
            catch
            {
                _store.State.Configuration = previousConfiguration;
                _store.State.Authorization = previousAuthorization;
                throw;
            }
            return new BlackboxScheduleUpdateResult(true, BuildSnapshot(_clock.GetUtcNow()));
        }
        finally { _gate.Release(); }
    }

    public async Task<BlackboxScheduleActionResult> RevokeAuthorizationAsync(string scheduleId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsCurrentSchedule(scheduleId)) return ActionError(IsHistoricalSchedule(scheduleId) ? "SCHEDULE_LEGACY_READ_ONLY" : "SCHEDULE_NOT_FOUND", "找不到可修改的固定计划。");
            var configuration = CurrentConfiguration();
            var previousEnabled = configuration.Enabled;
            var previousConfiguredAt = configuration.ConfiguredAtUtc;
            var previousAuthorization = _store.State.Authorization;
            configuration.Enabled = false;
            configuration.ConfiguredAtUtc = _clock.GetUtcNow();
            _store.State.Authorization = null;
            try { await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false); }
            catch
            {
                configuration.Enabled = previousEnabled;
                configuration.ConfiguredAtUtc = previousConfiguredAt;
                _store.State.Authorization = previousAuthorization;
                throw;
            }
            return new BlackboxScheduleActionResult(true, BuildSnapshot(_clock.GetUtcNow()));
        }
        finally { _gate.Release(); }
    }

    public async Task<BlackboxScheduleActionResult> ResumeAsync(string scheduleId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsCurrentSchedule(scheduleId)) return ActionError(IsHistoricalSchedule(scheduleId) ? "SCHEDULE_LEGACY_READ_ONLY" : "SCHEDULE_NOT_FOUND", "找不到可恢复的固定计划。");
            if (string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return ActionError("SCHEDULE_NOT_SUSPENDED", "计划当前没有暂停。");
            if (_runs.ActiveRunId is not null) return ActionError("SCHEDULE_RUN_ACTIVE", "存在活动运行，不能恢复计划。");
            var now = _clock.GetUtcNow();
            if (!IsAuthorizationValid(now, now)) return ActionError("SCHEDULE_AUTHORIZATION_REQUIRED", "授权无效或已到期，不能恢复计划。");
            var runId = _store.State.LastTrigger?.RunId ?? _store.State.TrackedRunId;
            if (string.IsNullOrWhiteSpace(runId)) return ActionError("SCHEDULE_TERMINAL_EVIDENCE_REQUIRED", "最近运行没有可复核的终态证据。");
            var run = await _runs.GetAsync(runId, cancellationToken).ConfigureAwait(false);
            if (run is null || !run.State.IsTerminal() || string.IsNullOrWhiteSpace(run.FinalCommitId)) return ActionError("SCHEDULE_TERMINAL_EVIDENCE_REQUIRED", "最近运行尚未形成终态证据。");
            var key = $"{BlackboxScheduleConstants.ScheduleId}|resume|{now.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'}";
            await _store.AppendAsync(new BlackboxScheduleLedgerEntry { OccurrenceKey = key, ScheduleId = BlackboxScheduleConstants.ScheduleId, Status = "RESUMED", ScheduledForUtc = now, RecordedAtUtc = now, RunId = runId, RunTerminalState = run.State.ToString(), EvidenceIntegrity = run.EvidenceIntegrity }, cancellationToken).ConfigureAwait(false);
            _store.State.SuspendedReason = null;
            _store.State.TrackedRunId = null;
            _store.State.TrackedOccurrenceKey = null;
            await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
            return new BlackboxScheduleActionResult(true, BuildSnapshot(now));
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<BlackboxScheduleOccurrence>> GetOccurrencesAsync(string scheduleId, int limit = 20, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (!IsCurrentSchedule(scheduleId)) return [];
        limit = Math.Clamp(limit, 1, 100);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _store.Occurrences
                .Where(entry => entry.ScheduleId == BlackboxScheduleConstants.ScheduleId && entry.Status != "RESUMED")
                .OrderByDescending(entry => entry.ScheduledForUtc)
                .ThenByDescending(entry => entry.RecordedAtUtc)
                .Take(limit)
                .Select(entry => new BlackboxScheduleOccurrence
                {
                    ScheduledForUtc = entry.ScheduledForUtc,
                    ScheduledForLocal = FormatLocal(entry.ScheduledForUtc),
                    Status = entry.Status,
                    RecordedAtUtc = entry.RecordedAtUtc,
                    RunId = entry.RunId,
                    RunTerminalState = entry.RunTerminalState,
                    EvidenceIntegrity = entry.EvidenceIntegrity,
                    Reason = entry.Reason
                }).ToArray();
        }
        finally { _gate.Release(); }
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
            var validPass = run.State == BlackboxRunState.PASSED && !string.IsNullOrWhiteSpace(run.FinalCommitId) && !string.Equals(run.EvidenceIntegrity, BlackboxEvidenceIntegrityStates.Failed, StringComparison.OrdinalIgnoreCase);
            var reason = validPass ? null : run.State == BlackboxRunState.PASSED || string.Equals(run.ObservedCode, "FINAL_EVIDENCE_NOT_COMMITTED", StringComparison.Ordinal) ? "SCHEDULE_FINAL_EVIDENCE_INVALID" : $"SCHEDULE_RUN_{run.State}";
            var key = _store.State.TrackedOccurrenceKey ?? OccurrenceKey(_store.State.LastTrigger?.ScheduledForUtc ?? _clock.GetUtcNow());
            var scheduled = _store.State.LastTrigger?.ScheduledForUtc ?? _clock.GetUtcNow();
            await RecordAsync(validPass ? "COMPLETED" : "FAILED", key, scheduled, _clock.GetUtcNow(), runId, run.State.ToString(), run.EvidenceIntegrity, reason, cancellationToken).ConfigureAwait(false);
            if (validPass)
            {
                _store.State.TrackedRunId = null;
                _store.State.TrackedOccurrenceKey = null;
                await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
                // The SSO check is an independent observation, but it should
                // not remain stuck on an old date after a successful scheduled
                // suite. A monitor issue must not change the suite result.
                if (_authenticatedMonitorRunner is not null)
                {
                    try { _ = await _authenticatedMonitorRunner.TryStartAsync(cancellationToken).ConfigureAwait(false); }
                    catch (Exception) { /* The next explicit/manual monitor can recover. */ }
                }
                return false;
            }
            await SuspendAsync(reason!, cancellationToken).ConfigureAwait(false);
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

    private async Task RecordAsync(string status, string key, DateTimeOffset scheduled, DateTimeOffset recorded, string? runId, string? terminalState, string? evidenceIntegrity, string? reason, CancellationToken cancellationToken)
    {
        var entry = new BlackboxScheduleLedgerEntry { OccurrenceKey = key, ScheduleId = BlackboxScheduleConstants.ScheduleId, Status = status, ScheduledForUtc = scheduled, RecordedAtUtc = recorded, RunId = runId, RunTerminalState = terminalState, EvidenceIntegrity = evidenceIntegrity, Reason = reason };
        await _store.AppendAsync(entry, cancellationToken).ConfigureAwait(false);
        _store.State.LastTrigger = BlackboxScheduleStore.ToTrigger(entry);
        if (runId is null)
        {
            _store.State.TrackedRunId = null;
            _store.State.TrackedOccurrenceKey = null;
        }
        await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SuspendAsync(string reason, CancellationToken cancellationToken)
    {
        _store.State.SuspendedReason = reason;
        await _store.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private BlackboxScheduleSnapshot BuildSnapshot(DateTimeOffset now)
    {
        var configuration = CurrentConfiguration();
        var state = ResolveState(configuration, now);
        var executable = state is "READY" or "AUTHORIZATION_EXPIRING";
        var next = executable ? NextOccurrence(configuration, now) : null;
        var authorizationDoesNotCoverNext = next.HasValue && !IsAuthorizationValid(next.Value, now);
        if (authorizationDoesNotCoverNext) next = null;
        var authorization = _store.State.Authorization;
        return new BlackboxScheduleSnapshot
        {
            ScheduleId = BlackboxScheduleConstants.ScheduleId,
            PlanId = BlackboxScheduleConstants.PlanId,
            ScenarioIds = [BlackboxScheduleConstants.ScenarioId],
            ScenarioId = BlackboxScheduleConstants.ScenarioId,
            AllowedScenarioIds = AllowedScenarioIds(),
            Enabled = configuration.Enabled,
            State = state,
            Cadence = configuration.Cadence,
            Weekdays = configuration.Cadence == BlackboxScheduleCadences.Daily || configuration.Cadence == BlackboxScheduleCadences.Hourly ? [1, 2, 3, 4, 5, 6, 7] : [1, 2, 3, 4, 5],
            TimeLocal = configuration.TimeLocal,
            WindowStartLocal = configuration.Cadence == BlackboxScheduleCadences.Hourly ? "00:00" : _options.ScheduleWindowStartLocal,
            WindowEndLocal = configuration.Cadence == BlackboxScheduleCadences.Hourly ? "23:59" : _options.ScheduleWindowEndLocal,
            RetryCount = 0,
            StopOnNonPassed = true,
            AuthorizationConfigured = authorization is not null,
            AuthorizationValidFromUtc = authorization?.AuthorizedFromUtc,
            AuthorizationValidUntilUtc = authorization?.AuthorizedUntilUtc,
            NextScheduledForUtc = next,
            NextScheduledForLocal = next.HasValue ? FormatLocal(next.Value) : null,
            LastTrigger = _store.State.LastTrigger,
            SuspendedReason = _store.State.SuspendedReason,
            UnavailableReason = authorizationDoesNotCoverNext
                ? "SCHEDULE_AUTHORIZATION_DOES_NOT_COVER_NEXT_OCCURRENCE"
                : executable ? null : ResolveUnavailableReason(configuration, now)
        };
    }

    private BlackboxScheduleSnapshot BuildHistoricalSnapshot(BlackboxSchedulePersistentState? state, string scheduleId, string planId)
    {
        var configuration = state?.Configuration;
        return new BlackboxScheduleSnapshot
        {
            ScheduleId = scheduleId,
            PlanId = planId,
            Legacy = true,
            ReadOnly = true,
            ScenarioIds = [configuration?.HistoricalScenarioId ?? BlackboxScenarioIds.Foundation],
            ScenarioId = configuration?.HistoricalScenarioId ?? BlackboxScenarioIds.Foundation,
            Enabled = false,
            State = "HISTORICAL_READ_ONLY",
            Cadence = BlackboxScheduleCadences.Weekdays,
            Weekdays = configuration?.HistoricalWeekdays ?? [1, 2, 3, 4, 5],
            TimeLocal = configuration?.TimeLocal ?? "10:00",
            WindowStartLocal = _options.ScheduleWindowStartLocal,
            WindowEndLocal = _options.ScheduleWindowEndLocal,
            RetryCount = 0,
            StopOnNonPassed = true,
            LastTrigger = state?.LastTrigger,
            SuspendedReason = state?.SuspendedReason ?? "HISTORICAL_READ_ONLY",
            UnavailableReason = "HISTORICAL_READ_ONLY"
        };
    }

    private string ResolveState(BlackboxScheduleConfiguration configuration, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(_store.State.SuspendedReason)) return "SUSPENDED";
        if (!configuration.Enabled) return "DISABLED";
        if (!IsConfigurationValid(configuration)) return "CONFIGURATION_INVALID";
        if (_store.State.Authorization is null) return "AUTHORIZATION_REQUIRED";
        if (now > _store.State.Authorization.AuthorizedUntilUtc) return "AUTHORIZATION_EXPIRED";
        if (now < _store.State.Authorization.AuthorizedFromUtc) return "AUTHORIZATION_REQUIRED";
        if (!string.IsNullOrWhiteSpace(_store.State.TrackedRunId)) return "RUNNING";
        if (ScenarioBlockedReason() is not null) return "GATE_BLOCKED";
        return _store.State.Authorization.AuthorizedUntilUtc - now <= TimeSpan.FromHours(24) ? "AUTHORIZATION_EXPIRING" : "READY";
    }

    private string? ResolveUnavailableReason(BlackboxScheduleConfiguration configuration, DateTimeOffset now) => ResolveState(configuration, now) switch
    {
        "SUSPENDED" => _store.State.SuspendedReason,
        "DISABLED" => "SCHEDULE_DISABLED",
        "CONFIGURATION_INVALID" => "SCHEDULE_CONFIGURATION_INVALID",
        "AUTHORIZATION_REQUIRED" => "SCHEDULE_AUTHORIZATION_REQUIRED",
        "AUTHORIZATION_EXPIRED" => "SCHEDULE_AUTHORIZATION_EXPIRED",
        "RUNNING" => "SCHEDULE_RUN_ACTIVE",
        "GATE_BLOCKED" => ScenarioBlockedReason(),
        _ => null
    };

    private IReadOnlyList<string> AllowedScenarioIds() => _runs.Scenarios.Any(item => string.Equals(item.Id, BlackboxScheduleConstants.ScenarioId, StringComparison.OrdinalIgnoreCase)) ? [BlackboxScheduleConstants.ScenarioId] : [];
    private string? ScenarioBlockedReason()
    {
        var scenario = _runs.Scenarios.SingleOrDefault(item =>
            string.Equals(item.Id, BlackboxScheduleConstants.ScenarioId, StringComparison.OrdinalIgnoreCase));
        if (scenario is null) return "SCHEDULE_SCENARIO_NOT_REGISTERED";
        if (scenario.RequiresAuthenticatedBrowserSession && !_authenticatedSessionUsable)
            return "AUTHENTICATED_BROWSER_SESSION_REQUIRED";
        return _options.ReadOnlyBlockedReason ?? _options.ReleaseBlockedReason;
    }

    private async Task RefreshAuthenticationAsync(CancellationToken cancellationToken)
    {
        _authenticatedSessionUsable = _authenticatedMonitor is not null &&
            (await _authenticatedMonitor.ReadAsync(cancellationToken).ConfigureAwait(false)).IsAuthenticatedSessionUsable;
    }

    private bool TryBuildAuthorization(BlackboxScheduleAuthorizationRequest? request, out BlackboxScheduleAuthorization? authorization, out BlackboxScheduleUpdateResult? error)
    {
        authorization = null;
        error = null;
        if (request is null) return true;
        if (string.IsNullOrWhiteSpace(request.AuthorizationReference) || request.AuthorizationReference.Length > 256 || request.AuthorizationReference.Any(char.IsControl) || !request.AuthorizedFromUtc.HasValue || !request.AuthorizedUntilUtc.HasValue)
        {
            error = UpdateError("SCHEDULE_AUTHORIZATION_INVALID", "authorization 必须包含安全的引用和完整 UTC 起止时间。");
            return false;
        }
        var from = request.AuthorizedFromUtc.Value.ToUniversalTime();
        var until = request.AuthorizedUntilUtc.Value.ToUniversalTime();
        if (from >= until || until - from > MaximumAuthorization)
        {
            error = UpdateError("SCHEDULE_AUTHORIZATION_WINDOW_INVALID", "授权区间必须前后有效且最长为 7 天。");
            return false;
        }
        authorization = new BlackboxScheduleAuthorization { ReferenceFingerprint = Fingerprint(request.AuthorizationReference), AuthorizedFromUtc = from, AuthorizedUntilUtc = until };
        return true;
    }

    private static string Fingerprint(string value) => $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim()))).ToLowerInvariant()[..16]}";
    private static bool IsAuthorizationValid(BlackboxScheduleAuthorization? authorization, DateTimeOffset scheduled, DateTimeOffset now) => authorization is not null && scheduled >= authorization.AuthorizedFromUtc && scheduled <= authorization.AuthorizedUntilUtc && now >= authorization.AuthorizedFromUtc && now <= authorization.AuthorizedUntilUtc;
    private bool IsAuthorizationValid(DateTimeOffset scheduled, DateTimeOffset now) => IsAuthorizationValid(_store.State.Authorization, scheduled, now);

    private bool NormalizePersistedConfiguration(BlackboxScheduleConfiguration configuration)
    {
        if (!configuration.Valid || !BlackboxScheduleCadences.TryNormalize(configuration.Cadence, out var cadence) || !TryNormalizeScheduleTime(configuration.TimeLocal, cadence, out var time)) return false;
        configuration.Cadence = cadence;
        configuration.TimeLocal = time;
        configuration.HistoricalScenarioId = null;
        configuration.HistoricalWeekdays = null;
        return true;
    }

    private static bool NormalizePersistedAuthorization(BlackboxScheduleAuthorization? authorization) => authorization is null || authorization.AuthorizedFromUtc < authorization.AuthorizedUntilUtc && authorization.AuthorizedUntilUtc - authorization.AuthorizedFromUtc <= MaximumAuthorization && authorization.ReferenceFingerprint.StartsWith("sha256:", StringComparison.Ordinal) && authorization.ReferenceFingerprint.Length == 23;

    private string NormalizeInitialTime(string value, string cadence) => TryNormalizeScheduleTime(value, cadence, out var normalized) ? normalized : "10:00";
    private bool TryNormalizeScheduleTime(string? value, string cadence, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || !TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
        if (cadence != BlackboxScheduleCadences.Hourly)
        {
            var start = TimeOnly.ParseExact(_options.ScheduleWindowStartLocal, "HH:mm", CultureInfo.InvariantCulture);
            var end = TimeOnly.ParseExact(_options.ScheduleWindowEndLocal, "HH:mm", CultureInfo.InvariantCulture);
            if (!_options.IsScheduleWindowConfigurationValid || time < start || time > end) return false;
        }
        normalized = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return true;
    }

    private DateTimeOffset? NextOccurrence(BlackboxScheduleConfiguration configuration, DateTimeOffset now)
    {
        var localNow = TimeZoneInfo.ConvertTime(now, _timeZone);
        for (var offset = 0; offset <= 14; offset++)
        {
            var date = localNow.Date.AddDays(offset);
            if (!IsEligibleDay(date.DayOfWeek, configuration.Cadence)) continue;
            var first = configuration.Cadence == BlackboxScheduleCadences.Hourly
                ? HourlyFirstOccurrence(date, configuration.TimeLocal)
                : AtLocalTime(date, configuration.TimeLocal);
            var allDayHourly = configuration.Cadence == BlackboxScheduleCadences.Hourly;
            var last = allDayHourly ? first.AddHours(23) : AtLocalTime(date, _options.ScheduleWindowEndLocal);
            if (configuration.Cadence != BlackboxScheduleCadences.Hourly && configuration.Cadence != BlackboxScheduleCadences.HourlyWeekdays)
            {
                var utc = TimeZoneInfo.ConvertTimeToUtc(first, _timeZone);
                if (utc > now && (!configuration.ConfiguredAtUtc.HasValue || utc > configuration.ConfiguredAtUtc)) return utc;
                continue;
            }
            for (var local = first; local <= last; local = local.AddHours(1))
            {
                var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
                if (utc > now && (!configuration.ConfiguredAtUtc.HasValue || utc > configuration.ConfiguredAtUtc)) return utc;
            }
        }
        return null;
    }

    private DateTime ScheduledOccurrence(DateTimeOffset localNow, BlackboxScheduleConfiguration configuration)
    {
        var first = configuration.Cadence == BlackboxScheduleCadences.Hourly
            ? HourlyFirstOccurrence(localNow.Date, configuration.TimeLocal)
            : AtLocalTime(localNow.Date, configuration.TimeLocal);
        if ((configuration.Cadence != BlackboxScheduleCadences.Hourly && configuration.Cadence != BlackboxScheduleCadences.HourlyWeekdays) || localNow.DateTime < first) return first;
        var periods = (localNow.DateTime - first).Ticks / TimeSpan.FromHours(1).Ticks;
        return first.AddHours(periods);
    }

    private BlackboxScheduleConfiguration CurrentConfiguration() => _store.State.Configuration ?? throw new InvalidOperationException("Schedule configuration is not initialized.");
    private bool IsConfigurationValid(BlackboxScheduleConfiguration configuration) =>
        configuration.Valid && (configuration.Cadence == BlackboxScheduleCadences.Hourly || _options.IsScheduleWindowConfigurationValid);
    private static bool IsEligibleDay(DayOfWeek day, string cadence) => cadence == BlackboxScheduleCadences.Daily || cadence == BlackboxScheduleCadences.Hourly || day is not DayOfWeek.Saturday and not DayOfWeek.Sunday;
    private static bool IsCurrentSchedule(string id) => string.Equals(id, BlackboxScheduleConstants.ScheduleId, StringComparison.OrdinalIgnoreCase);
    private static bool IsHistoricalSchedule(string id) => string.Equals(id, BlackboxScheduleConstants.HistoricalV2ScheduleId, StringComparison.OrdinalIgnoreCase) || string.Equals(id, BlackboxScheduleConstants.LegacyScheduleId, StringComparison.OrdinalIgnoreCase) || string.Equals(id, BlackboxScheduleConstants.HourlyScheduleId, StringComparison.OrdinalIgnoreCase);
    private static BlackboxScheduleUpdateResult UpdateError(string code, string message) => new(false, null, code, message);
    private static BlackboxScheduleActionResult ActionError(string code, string message) => new(false, null, code, message);
    private string FormatLocal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, _timeZone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    private static DateTime AtLocalTime(DateTime date, string time) => DateTime.SpecifyKind(date.Add(TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan()), DateTimeKind.Unspecified);
    private static DateTime HourlyFirstOccurrence(DateTime date, string time) =>
        DateTime.SpecifyKind(date.AddMinutes(TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture).Minute), DateTimeKind.Unspecified);
    private static string OccurrenceKey(DateTimeOffset scheduled) => $"{BlackboxScheduleConstants.ScheduleId}|{scheduled.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}";
    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
    }
}

public sealed class BlackboxScheduleWorker(IBlackboxScheduleService schedules, ILogger<BlackboxScheduleWorker> logger, OperationalMetrics? metrics = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await schedules.TickAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                metrics?.RecordOperationalError();
                logger.LogError(OperationalEventIds.ScheduleTickFailed, "Controlled blackbox scheduler tick failed. exception_type={ExceptionType} target_retry_count={TargetRetryCount}", BlackboxRedactor.FixedExceptionType(ex.GetType().Name), 0);
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
        }
    }
}
