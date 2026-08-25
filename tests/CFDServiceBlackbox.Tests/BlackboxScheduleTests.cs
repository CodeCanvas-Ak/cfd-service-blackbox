using CFDServiceBlackbox.Scheduling;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxScheduleTests
{
    [Fact]
    public async Task Default_disabled_scheduler_never_creates_a_run()
    {
        await WithSchedulerAsync(
            new BlackboxOptions(),
            Beijing("2026-08-24 10:00"),
            async (scheduler, runs, root, _) =>
            {
                await scheduler.TickAsync();

                Assert.Equal(0, runs.StartCount);
                Assert.False(Directory.Exists(Path.Combine(root, "runtime", "blackbox-runs", "runs")));
                Assert.Equal("DISABLED", (await scheduler.ListAsync()).Single().State);
            });
    }

    [Fact]
    public async Task Invalid_schedule_time_configuration_never_creates_a_run()
    {
        var options = EnabledOptions();
        options.ScheduleTimeLocal = "25:00";
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-24 10:00"),
            async (scheduler, runs, _, _) =>
            {
                await scheduler.TickAsync();

                Assert.Equal(0, runs.StartCount);
                Assert.Equal("CONFIGURATION_INVALID", (await scheduler.ListAsync()).Single().State);
            });
    }

    [Fact]
    public async Task Missing_authorization_is_consumed_without_execution()
    {
        var options = EnabledOptions(includeAuthorization: false);
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("SKIPPED_AUTH_WINDOW", snapshot.LastTrigger?.Status);
                Assert.False(snapshot.AuthorizationConfigured);
            });
    }

    [Fact]
    public async Task Only_weekday_occurrence_inside_Beijing_window_starts()
    {
        var options = EnabledOptions();
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-23 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-23 10:00")); // Sunday
                await scheduler.TickAsync();
                Assert.Equal(0, runs.StartCount);

                clock.SetUtcNow(Beijing("2026-08-24 10:00")); // Monday
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);
                Assert.Equal(BlackboxScenarioIds.Foundation, runs.StartedScenarioIds.Single());
            });
    }

    [Fact]
    public async Task One_occurrence_starts_at_most_once()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                await scheduler.TickAsync();

                Assert.Equal(1, runs.StartCount);
            });
    }

    [Fact]
    public async Task Active_run_skips_occurrence_without_queueing()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                runs.SetExternalActiveRun("manual-run");
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                runs.ClearExternalActiveRun();
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("SKIPPED_ACTIVE_RUN", snapshot.LastTrigger?.Status);
            });
    }

    [Fact]
    public async Task Startup_after_occurrence_does_not_backfill()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 11:00"),
            async (scheduler, runs, _, _) =>
            {
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("MISSED_DOWNTIME", snapshot.LastTrigger?.Status);
            });
    }

    [Fact]
    public async Task Long_running_worker_stall_does_not_late_start_inside_open_window()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 17:00"));
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("MISSED_DOWNTIME", snapshot.State);
                Assert.Equal("MISSED_DOWNTIME", snapshot.LastTrigger?.Status);
            });
    }

    [Theory]
    [InlineData(BlackboxRunState.FAILED)]
    [InlineData(BlackboxRunState.BLOCKED)]
    [InlineData(BlackboxRunState.INCONCLUSIVE)]
    [InlineData(BlackboxRunState.ERROR)]
    [InlineData(BlackboxRunState.CANCELLED)]
    public async Task Every_non_passed_scheduled_terminal_persistently_suspends_schedule(BlackboxRunState terminalState)
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, root, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                runs.CompleteScheduledRun(terminalState);
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal("SUSPENDED", snapshot.State);
                Assert.Equal($"SCHEDULE_RUN_{terminalState}", snapshot.SuspendedReason);
                Assert.Contains($"SCHEDULE_RUN_{terminalState}", await File.ReadAllTextAsync(
                    Path.Combine(root, "runtime", "blackbox-runs", "schedules", "state.json")));
            });
    }

    [Fact]
    public async Task Passed_run_without_final_commit_suspends_as_invalid_evidence()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                runs.CompleteScheduledRun(BlackboxRunState.PASSED, commitPassed: false);
                await scheduler.TickAsync();

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.Equal("SUSPENDED", snapshot.State);
                Assert.Equal("SCHEDULE_FINAL_EVIDENCE_INVALID", snapshot.SuspendedReason);
            });
    }

    [Fact]
    public async Task Restart_recovers_ledger_and_does_not_repeat_occurrence()
    {
        var root = NewTempRoot();
        try
        {
            var clock = new ManualTimeProvider(Beijing("2026-08-24 09:00"));
            var options = EnabledOptions(includeAuthorization: false);
            var firstRuns = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root);
            var first = new BlackboxScheduleService(options, firstRuns, store, clock);
            await first.InitializeAsync();
            clock.SetUtcNow(Beijing("2026-08-24 10:00"));
            await first.TickAsync();

            options.ScheduleAuthorizationReference = "approved-window";
            options.ScheduleAuthorizedFromUtc = Beijing("2026-08-24 09:00");
            options.ScheduleAuthorizedUntilUtc = Beijing("2026-08-24 18:00");
            var restartedRuns = new FakeScheduleRunManager();
            var restarted = new BlackboxScheduleService(options, restartedRuns, store, clock);
            await restarted.InitializeAsync();
            await restarted.TickAsync();

            Assert.Equal(0, restartedRuns.StartCount);
            Assert.Equal("SKIPPED_AUTH_WINDOW", (await restarted.ListAsync()).Single().LastTrigger?.Status);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Restart_with_claim_but_no_run_linkage_suspends_fail_closed()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.Normalize();
            var clock = new ManualTimeProvider(Beijing("2026-08-24 10:01"));
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root);
            var schedulesDirectory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(schedulesDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(schedulesDirectory, "ledger.jsonl"),
                """
                {"occurrence_key":"weekday-foundation-v1|2026-08-24T02:00:00Z","schedule_id":"weekday-foundation-v1","status":"CLAIMED","scheduled_for_utc":"2026-08-24T02:00:00Z","recorded_at_utc":"2026-08-24T02:00:00Z"}
                """);

            var restarted = new BlackboxScheduleService(options, runs, store, clock);
            await restarted.InitializeAsync();
            await restarted.TickAsync();

            var snapshot = (await restarted.ListAsync()).Single();
            Assert.Equal(0, runs.StartCount);
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", snapshot.SuspendedReason);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Completed_pass_is_not_mistaken_for_incomplete_start_after_restart()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.Normalize();
            var clock = new ManualTimeProvider(Beijing("2026-08-24 09:00"));
            var store = new BlackboxEvidenceStore(root);
            var firstRuns = new FakeScheduleRunManager();
            var first = new BlackboxScheduleService(options, firstRuns, store, clock);
            await first.InitializeAsync();
            clock.SetUtcNow(Beijing("2026-08-24 10:00"));
            await first.TickAsync();
            firstRuns.CompleteScheduledRun(BlackboxRunState.PASSED);
            await first.TickAsync();

            var restartedRuns = new FakeScheduleRunManager();
            var restarted = new BlackboxScheduleService(options, restartedRuns, store, clock);
            await restarted.InitializeAsync();

            var snapshot = (await restarted.ListAsync()).Single();
            Assert.Equal("READY", snapshot.State);
            Assert.Null(snapshot.SuspendedReason);
            Assert.Equal(0, restartedRuns.StartCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static async Task WithSchedulerAsync(
        BlackboxOptions options,
        DateTimeOffset initialNow,
        Func<BlackboxScheduleService, FakeScheduleRunManager, string, ManualTimeProvider, Task> assertion)
    {
        var root = NewTempRoot();
        try
        {
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var clock = new ManualTimeProvider(initialNow);
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var scheduler = new BlackboxScheduleService(options, runs, store, clock);
            await scheduler.InitializeAsync();
            await assertion(scheduler, runs, root, clock);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BlackboxOptions EnabledOptions(bool includeAuthorization = true)
    {
        var options = new BlackboxOptions
        {
            SchedulerEnabled = true,
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "scheduled-test-device"
        };
        if (includeAuthorization)
        {
            options.ScheduleAuthorizationReference = "approved-window";
            options.ScheduleAuthorizedFromUtc = Beijing("2026-08-20 09:00");
            options.ScheduleAuthorizedUntilUtc = Beijing("2026-08-31 18:00");
        }
        return options;
    }

    private static DateTimeOffset Beijing(string value) =>
        new(DateTime.ParseExact(value, "yyyy-MM-dd HH:mm", null), TimeSpan.FromHours(8));

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-service-blackbox-schedule-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { }
    }

    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow.ToUniversalTime();
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void SetUtcNow(DateTimeOffset value) => _utcNow = value.ToUniversalTime();
    }

    private sealed class FakeScheduleRunManager : IBlackboxRunManager
    {
        private readonly Dictionary<string, BlackboxRunResult> _runs = new(StringComparer.OrdinalIgnoreCase);
        private string? _externalActiveRun;
        public int StartCount { get; private set; }
        public List<string> StartedScenarioIds { get; } = [];
        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios { get; } =
        [new BlackboxScenarioDefinition { Id = BlackboxScenarioIds.Foundation }];
        public string? ActiveRunId => _externalActiveRun ?? _runs.Values.FirstOrDefault(run => !run.State.IsTerminal())?.RunId;

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default)
        {
            if (ActiveRunId is not null)
                return Task.FromResult(new BlackboxStartRunResult(false, null, "RUN_ALREADY_ACTIVE", "active"));
            StartCount++;
            StartedScenarioIds.Add(scenarioId!);
            var run = new BlackboxRunResult
            {
                RunId = $"scheduled-{StartCount}",
                ScenarioId = scenarioId!,
                State = BlackboxRunState.RUNNING,
                StartedAtUtc = DateTimeOffset.UtcNow
            };
            _runs.Add(run.RunId, run);
            return Task.FromResult(new BlackboxStartRunResult(true, run));
        }

        public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_runs.GetValueOrDefault(runId));

        public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxHistoryResult(_runs.Values.ToArray(), []));

        public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxCancelResult(false, false, null));

        public void CompleteScheduledRun(BlackboxRunState state, bool commitPassed = true)
        {
            var run = _runs.Values.Single();
            run.State = state;
            run.EndedAtUtc = DateTimeOffset.UtcNow;
            if (state == BlackboxRunState.PASSED && commitPassed) run.FinalCommitId = "commit";
        }

        public void SetExternalActiveRun(string runId) => _externalActiveRun = runId;
        public void ClearExternalActiveRun() => _externalActiveRun = null;
    }
}
