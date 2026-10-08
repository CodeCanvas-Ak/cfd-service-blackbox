using System.Text.Json;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Scheduling;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxScheduleTests
{
    [Fact]
    public void Current_schedule_is_the_fixed_acceptance_suite()
    {
        Assert.Equal("automated-suite-v1", BlackboxScheduleConstants.ScheduleId);
        Assert.Equal("automated-suite.v1", BlackboxScheduleConstants.PlanId);
        Assert.Equal(BlackboxScenarioIds.FullCheckSuite, BlackboxScheduleConstants.ScenarioId);
        Assert.Contains(BlackboxCaseCatalog.AcceptanceSuiteCases, item => item.CaseId == "R1-HISTORY-REVIT-2-0-11-SETUP");
        Assert.Contains(BlackboxCaseCatalog.FullCheckSuiteCases, item => item.CaseId == "R1-AUTOCAD-CHECK-UPGRADE");
        Assert.Contains(BlackboxCaseCatalog.FullCheckSuiteCases, item => item.CaseId == "CC1-FIRST");
        Assert.Contains(BlackboxCaseCatalog.FullCheckSuiteCases, item => item.CaseId == "R2-P020-SKILL-PACKAGE");
    }

    [Theory]
    [InlineData(BlackboxScheduleCadences.Daily)]
    [InlineData(BlackboxScheduleCadences.Weekdays)]
    [InlineData(BlackboxScheduleCadences.HourlyWeekdays)]
    [InlineData(BlackboxScheduleCadences.Hourly)]
    public async Task Update_accepts_all_registered_cadences(string cadence)
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, _, clock) =>
        {
            var result = await EnableAsync(scheduler, clock, cadence);
            Assert.True(result.Updated);
            Assert.Equal(cadence, result.Schedule!.Cadence);
        Assert.Equal(BlackboxScenarioIds.FullCheckSuite, result.Schedule.ScenarioId);
        Assert.Equal([BlackboxScenarioIds.FullCheckSuite], result.Schedule.AllowedScenarioIds);
            Assert.Equal(0, result.Schedule.RetryCount);
        });
    }

    [Fact]
    public async Task Daily_runs_on_weekend_but_weekdays_does_not()
    {
        await WithSchedulerAsync(Beijing("2026-09-05 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock, BlackboxScheduleCadences.Weekdays);
            clock.SetUtcNow(Beijing("2026-09-05 10:00"));
            await scheduler.TickAsync();
            Assert.Equal(0, runs.StartCount);

            await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(BlackboxScheduleCadences.Daily));
            clock.SetUtcNow(Beijing("2026-09-06 10:00"));
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);
        });
    }

    [Fact]
    public async Task Saving_at_the_due_time_does_not_backfill_that_occurrence()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 10:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            await scheduler.TickAsync();
            Assert.Equal(0, runs.StartCount);

            clock.SetUtcNow(Beijing("2026-09-03 10:00"));
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);
        });
    }

    [Fact]
    public async Task Authenticated_browser_gate_prevents_scheduled_suite_run_without_retry()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            runs.RequiresAuthenticatedBrowserSession = true;
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));

            await scheduler.TickAsync();
            await scheduler.TickAsync();

            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal(0, runs.StartCount);
            Assert.Equal("GATE_BLOCKED", snapshot.State);
            Assert.Equal("SKIPPED_GATE", snapshot.LastTrigger!.Status);
            Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", snapshot.LastTrigger.Reason);
            Assert.Null(snapshot.SuspendedReason);
            Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", snapshot.UnavailableReason);
        });
    }

    [Fact]
    public async Task Scheduled_suite_revalidates_the_browser_session_when_monitor_evidence_is_stale()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var clock = new ManualTimeProvider(Beijing("2026-09-02 09:00"));
            var runs = new FakeScheduleRunManager { RequiresAuthenticatedBrowserSession = true };
            var store = new BlackboxEvidenceStore(root);
            var validator = new FakeAuthenticatedBrowserSessionValidator(true);
            var scheduler = new BlackboxScheduleService(
                options,
                runs,
                store,
                clock,
                authenticatedSessionValidator: validator);

            await scheduler.InitializeAsync();
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));

            await scheduler.TickAsync();

            Assert.Equal(1, runs.StartCount);
            Assert.Equal(1, validator.CallCount);
            Assert.Equal("RUNNING", (await CurrentAsync(scheduler)).State);
        }
        finally { TryDelete(root); }
    }

    [Theory]
    [InlineData(false, "http://XZA000766616.lhwork.net/")]
    [InlineData(true, "")]
    public async Task Background_session_observation_respects_target_access_gates(bool enabled, string target)
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.BlackboxEnabled = enabled;
            options.TargetServiceBaseUrl = target;
            var validator = new FakeAuthenticatedBrowserSessionValidator(true);
            var scheduler = new BlackboxScheduleService(options, new FakeScheduleRunManager(), new BlackboxEvidenceStore(root),
                authenticatedSessionValidator: validator);

            await scheduler.TickAsync();

            Assert.Equal(0, validator.CallCount);
        }
        finally { TryDelete(root); }
    }

    [Theory]
    [InlineData("09:00")]
    [InlineData("18:00")]
    public async Task Schedule_time_accepts_both_work_window_boundaries(string timeLocal)
    {
        await WithSchedulerAsync(Beijing("2026-09-02 08:00"), async (scheduler, _, _, clock) =>
        {
            var result = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, new BlackboxScheduleUpdateRequest
            {
                Enabled = true,
                Cadence = BlackboxScheduleCadences.Weekdays,
                TimeLocal = timeLocal
            });
            Assert.True(result.Updated);
            Assert.Equal(timeLocal, result.Schedule!.TimeLocal);
        });
    }

    [Fact]
    public async Task Hourly_weekdays_runs_each_hour_once_and_skips_an_active_run_without_queueing()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock, BlackboxScheduleCadences.HourlyWeekdays);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);

            runs.Complete(BlackboxRunState.PASSED);
            await scheduler.TickAsync();
            Assert.Equal("COMPLETED", (await CurrentAsync(scheduler)).LastTrigger!.Status);

            runs.SetExternalActive("manual-run");
            clock.SetUtcNow(Beijing("2026-09-02 11:00"));
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);
            Assert.Equal("SKIPPED_ACTIVE_RUN", (await CurrentAsync(scheduler)).LastTrigger!.Status);

            runs.SetExternalActive(null);
            clock.SetUtcNow(Beijing("2026-09-02 12:00"));
            await scheduler.TickAsync();
            Assert.Equal(2, runs.StartCount);
        });
    }

    [Fact]
    public async Task Hourly_runs_around_the_clock_on_weekends_and_uses_time_local_as_the_minute_anchor()
    {
        await WithSchedulerAsync(Beijing("2026-09-05 23:14"), async (scheduler, runs, _, clock) =>
        {
            var updated = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, new BlackboxScheduleUpdateRequest
            {
                Enabled = true,
                Cadence = BlackboxScheduleCadences.Hourly,
                TimeLocal = "00:15"
            });

            Assert.True(updated.Updated);
            Assert.Equal(Beijing("2026-09-05 23:15").ToUniversalTime(), updated.Schedule!.NextScheduledForUtc);
            Assert.Equal([1, 2, 3, 4, 5, 6, 7], updated.Schedule.Weekdays);

            clock.SetUtcNow(Beijing("2026-09-05 23:15"));
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);

            runs.Complete(BlackboxRunState.PASSED);
            await scheduler.TickAsync();
            clock.SetUtcNow(Beijing("2026-09-06 00:15"));
            await scheduler.TickAsync();
            Assert.Equal(2, runs.StartCount);
        });
    }

    [Fact]
    public async Task Successful_terminal_updates_last_trigger_and_occurrence_to_completed()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            Assert.Equal(BlackboxScenarioIds.FullCheckSuite, runs.StartedScenarioIds.Single());
            runs.Complete(BlackboxRunState.PASSED);
            await scheduler.TickAsync();

            var snapshot = await CurrentAsync(scheduler);
            var occurrence = Assert.Single(await scheduler.GetOccurrencesAsync(BlackboxScheduleConstants.ScheduleId));
            Assert.Equal("COMPLETED", snapshot.LastTrigger!.Status);
            Assert.Equal("COMPLETED", occurrence.Status);
            Assert.Equal(nameof(BlackboxRunState.PASSED), occurrence.RunTerminalState);
            Assert.Equal(BlackboxEvidenceIntegrityStates.Verified, occurrence.EvidenceIntegrity);
        });
    }

    [Fact]
    public async Task Scheduled_terminal_starts_the_independent_authentication_monitor()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var clock = new ManualTimeProvider(Beijing("2026-09-02 09:00"));
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root);
            var monitor = new FakeAuthenticatedMonitorRunner();
            var scheduler = new BlackboxScheduleService(options, runs, store, clock, authenticatedMonitorRunner: monitor);
            await scheduler.InitializeAsync();
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            runs.Complete(BlackboxRunState.PASSED);
            await scheduler.TickAsync();

            Assert.Equal(1, monitor.StartCount);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task Restart_reconciles_terminal_run_without_repeating_the_occurrence()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var clock = new ManualTimeProvider(Beijing("2026-09-02 09:00"));
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root);
            var first = new BlackboxScheduleService(options, runs, store, clock);
            await first.InitializeAsync();
            await EnableAsync(first, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await first.TickAsync();
            runs.Complete(BlackboxRunState.PASSED);

            var restarted = new BlackboxScheduleService(options, runs, store, clock);
            await restarted.InitializeAsync();
            await restarted.TickAsync();
            Assert.Equal(1, runs.StartCount);
            Assert.Equal("COMPLETED", (await CurrentAsync(restarted)).LastTrigger!.Status);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task V1_and_v2_foundation_artifacts_remain_byte_for_byte_frozen_and_read_only()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            var directory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(directory);
            const string v2 = "{\"schema_version\":2,\"configuration\":{\"enabled\":true,\"scenario_id\":\"service.blackbox.foundation.v3\",\"weekdays\":[1],\"time_local\":\"10:00\",\"valid\":true}}";
            const string v1 = "{\"configuration\":{\"enabled\":true,\"scenario_id\":\"service.blackbox.foundation.v2\",\"weekdays\":[1],\"time_local\":\"10:00\",\"valid\":true}}";
            await File.WriteAllTextAsync(Path.Combine(directory, "state-v2.json"), v2);
            await File.WriteAllTextAsync(Path.Combine(directory, "state.json"), v1);
            var scheduler = new BlackboxScheduleService(EnabledOptions(), new FakeScheduleRunManager(), store, new ManualTimeProvider(Beijing("2026-09-02 09:00")));

            var snapshots = await scheduler.ListAsync();
            Assert.Equal(3, snapshots.Count);
            Assert.All(snapshots.Where(item => item.ScheduleId != BlackboxScheduleConstants.ScheduleId), item => Assert.True(item.ReadOnly));
            Assert.Equal(v2, await File.ReadAllTextAsync(Path.Combine(directory, "state-v2.json")));
            Assert.Equal(v1, await File.ReadAllTextAsync(Path.Combine(directory, "state.json")));
            Assert.Equal("SCHEDULE_LEGACY_READ_ONLY", (await scheduler.UpdateAsync(BlackboxScheduleConstants.HistoricalV2ScheduleId, Update())).ErrorCode);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task Occurrences_are_newest_first_with_default_and_hard_max_limits()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            var directory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(directory);
            var start = DateTimeOffset.Parse("2026-09-01T00:00:00Z");
            var lines = Enumerable.Range(0, 105).Select(index => JsonSerializer.Serialize(new
            {
                schema_version = 3,
                occurrence_key = $"automated-suite-v1|{start.AddHours(index):yyyy-MM-dd'T'HH:mm:ss'Z'}",
                schedule_id = BlackboxScheduleConstants.ScheduleId,
                status = "COMPLETED",
                scheduled_for_utc = start.AddHours(index),
                recorded_at_utc = start.AddHours(index).AddMinutes(1),
                run_id = $"run-{index}"
            }));
            await File.WriteAllLinesAsync(Path.Combine(directory, "ledger-v3.jsonl"), lines);
            var scheduler = new BlackboxScheduleService(EnabledOptions(), new FakeScheduleRunManager(), store, new ManualTimeProvider(Beijing("2026-09-02 09:00")));

            var defaults = await scheduler.GetOccurrencesAsync(BlackboxScheduleConstants.ScheduleId);
            var capped = await scheduler.GetOccurrencesAsync(BlackboxScheduleConstants.ScheduleId, 1000);
            Assert.Equal(20, defaults.Count);
            Assert.Equal(100, capped.Count);
            Assert.Equal("run-104", defaults[0].RunId);
            Assert.True(defaults.Zip(defaults.Skip(1)).All(pair => pair.First.ScheduledForUtc > pair.Second.ScheduledForUtc));
        }
        finally { TryDelete(root); }
    }

    private static async Task<BlackboxScheduleSnapshot> CurrentAsync(BlackboxScheduleService scheduler) =>
        (await scheduler.ListAsync()).Single(item => item.ScheduleId == BlackboxScheduleConstants.ScheduleId);

    private static Task<BlackboxScheduleUpdateResult> EnableAsync(BlackboxScheduleService scheduler, ManualTimeProvider clock, string cadence = BlackboxScheduleCadences.Weekdays) =>
        scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(cadence));

    private static BlackboxScheduleUpdateRequest Update(string cadence = BlackboxScheduleCadences.Weekdays) => new()
    {
        Enabled = true,
        Cadence = cadence,
        TimeLocal = "10:00"
    };

    private static async Task WithSchedulerAsync(DateTimeOffset now, Func<BlackboxScheduleService, FakeScheduleRunManager, string, ManualTimeProvider, Task> assertion)
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var clock = new ManualTimeProvider(now);
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root);
            var scheduler = new BlackboxScheduleService(options, runs, store, clock);
            await scheduler.InitializeAsync();
            await assertion(scheduler, runs, store.RootDirectory, clock);
        }
        finally { TryDelete(root); }
    }

    private static BlackboxOptions EnabledOptions()
    {
        var sha = new string('a', 64);
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "scheduled-test-device",
            AllowExecutorObservation = true,
            AllowCommandTests = true,
            ExpectedSetupSizeBytes = 1,
            ExpectedSetupSha256 = sha,
            ExpectedUpdateSizeBytes = 1,
            ExpectedUpdateSha256 = sha
        };
        options.Normalize();
        return options;
    }

    private static DateTimeOffset Beijing(string value) => new(DateTime.ParseExact(value, "yyyy-MM-dd HH:mm", null), TimeSpan.FromHours(8));
    private static string NewTempRoot() => Path.Combine(Path.GetTempPath(), "cfd-service-blackbox-schedule-v3-tests", Guid.NewGuid().ToString("N"));
    private static void TryDelete(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now.ToUniversalTime();
        public override DateTimeOffset GetUtcNow() => _now;
        public void SetUtcNow(DateTimeOffset value) => _now = value.ToUniversalTime();
    }

    private sealed class FakeAuthenticatedMonitorRunner : IAuthenticatedMonitorRunner
    {
        public int StartCount { get; private set; }
        public Task<bool> TryStartAsync(CancellationToken cancellationToken = default)
        {
            StartCount++;
            return Task.FromResult(true);
        }

    }

    private sealed class FakeAuthenticatedBrowserSessionValidator(bool result) : IAuthenticatedBrowserSessionValidator
    {
        public int CallCount { get; private set; }

        public Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(result);
        }
    }

    private sealed class FakeScheduleRunManager : IBlackboxRunManager
    {
        private readonly Dictionary<string, BlackboxRunResult> _runs = new(StringComparer.OrdinalIgnoreCase);
        private string? _externalActive;
        public bool ThrowOnStart { get; set; }
        public bool RequiresAuthenticatedBrowserSession { get; set; }
        public int StartCount { get; private set; }
        public List<string> StartedScenarioIds { get; } = [];
        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios =>
            [new() { Id = BlackboxScenarioIds.FullCheckSuite, RequiresAuthenticatedBrowserSession = RequiresAuthenticatedBrowserSession }];
        public string? ActiveRunId => _externalActive ?? _runs.Values.FirstOrDefault(item => !item.State.IsTerminal())?.RunId;

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default) => StartAsync(scenarioId, BlackboxRunStartContext.Manual, cancellationToken);
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, BlackboxRunStartContext startContext, CancellationToken cancellationToken = default)
        {
            if (ThrowOnStart) throw new InvalidOperationException("simulated dispatch failure");
            if (ActiveRunId is not null) return Task.FromResult(new BlackboxStartRunResult(false, null, "RUN_ALREADY_ACTIVE"));
            var run = new BlackboxRunResult { RunId = $"run-{++StartCount}", ScenarioId = scenarioId!, State = BlackboxRunState.RUNNING };
            _runs[run.RunId] = run;
            StartedScenarioIds.Add(scenarioId!);
            return Task.FromResult(new BlackboxStartRunResult(true, run));
        }
        public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult(_runs.GetValueOrDefault(runId));
        public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void SetExternalActive(string? runId) => _externalActive = runId;
        public void Complete(BlackboxRunState state, bool commitEvidence = true)
        {
            var run = _runs.Values.Single(item => !item.State.IsTerminal());
            run.State = state;
            run.FinalCommitId = commitEvidence ? "commit-1" : null;
            run.EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Verified;
        }
    }
}
