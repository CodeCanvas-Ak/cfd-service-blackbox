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
        Assert.Equal(46, BlackboxCaseCatalog.AcceptanceSuiteCases.Count);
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

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Enabling_requires_current_authorization_and_rejects_more_than_seven_days()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, _, clock) =>
        {
            var missing = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(authorization: null));
            Assert.Equal("SCHEDULE_AUTHORIZATION_REQUIRED", missing.ErrorCode);

            var tooLong = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(authorization: Authorization(clock, TimeSpan.FromDays(7) + TimeSpan.FromSeconds(1))));
            Assert.Equal("SCHEDULE_AUTHORIZATION_WINDOW_INVALID", tooLong.ErrorCode);

            var exact = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(authorization: Authorization(clock, TimeSpan.FromDays(7))));
            Assert.True(exact.Updated);
        });
    }

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Authorization_reference_is_fingerprinted_immediately_and_never_returned_or_persisted()
    {
        const string authorizationReference = "approval-reference-not-persisted";
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, root, clock) =>
        {
            var authorization = Authorization(clock, TimeSpan.FromDays(2), authorizationReference);
            Assert.True((await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(authorization: authorization))).Updated);

            var statePath = Path.Combine(root, "schedules", "state-v3.json");
            var persisted = await File.ReadAllTextAsync(statePath);
            var response = JsonSerializer.Serialize((await scheduler.ListAsync()).Single(item => !item.ReadOnly));
            Assert.DoesNotContain(authorizationReference, persisted, StringComparison.Ordinal);
            Assert.DoesNotContain(authorizationReference, response, StringComparison.Ordinal);
            Assert.Contains("sha256:", persisted, StringComparison.Ordinal);
        });
    }

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Existing_authorization_can_be_reused_for_cadence_edits_and_replaced_atomically()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, root, clock) =>
        {
            await EnableAsync(scheduler, clock);
            var statePath = Path.Combine(root, "schedules", "state-v3.json");
            var firstState = await File.ReadAllTextAsync(statePath);

            var reused = await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(BlackboxScheduleCadences.Daily));
            Assert.True(reused.Updated);
            Assert.True(reused.Schedule!.AuthorizationConfigured);

            var replacement = Authorization(clock, TimeSpan.FromDays(3), "replacement-authorization-reference");
            Assert.True((await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(BlackboxScheduleCadences.HourlyWeekdays, replacement))).Updated);
            var replacedState = await File.ReadAllTextAsync(statePath);
            Assert.NotEqual(firstState, replacedState);
            Assert.DoesNotContain("replacement-authorization-reference", replacedState, StringComparison.Ordinal);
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

            await scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(BlackboxScheduleCadences.Daily, Authorization(clock, TimeSpan.FromDays(2))));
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
                TimeLocal = timeLocal,
                Authorization = Authorization(clock, TimeSpan.FromDays(2))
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
                TimeLocal = "00:15",
                Authorization = Authorization(clock, TimeSpan.FromDays(2))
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

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Passed_run_without_committed_evidence_is_recorded_as_failure_and_suspends()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            runs.Complete(BlackboxRunState.PASSED, commitEvidence: false);
            await scheduler.TickAsync();

            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("FAILED", snapshot.LastTrigger!.Status);
            Assert.Equal("SCHEDULE_FINAL_EVIDENCE_INVALID", snapshot.SuspendedReason);
        });
    }

    [Theory(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    [InlineData(BlackboxRunState.FAILED)]
    [InlineData(BlackboxRunState.BLOCKED)]
    [InlineData(BlackboxRunState.INCONCLUSIVE)]
    public async Task Non_passed_terminal_is_recorded_and_suspends_until_reviewed_resume(BlackboxRunState state)
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            runs.Complete(state);
            await scheduler.TickAsync();

            var suspended = await CurrentAsync(scheduler);
            Assert.Equal("SUSPENDED", suspended.State);
            Assert.Equal("FAILED", suspended.LastTrigger!.Status);
            Assert.Equal($"SCHEDULE_RUN_{state}", suspended.SuspendedReason);

            var resumed = await scheduler.ResumeAsync(BlackboxScheduleConstants.ScheduleId);
            Assert.True(resumed.Updated);
            Assert.Null(resumed.Schedule!.SuspendedReason);
            Assert.Equal("READY", resumed.Schedule.State);
        });
    }

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Suspended_schedule_can_be_reconfigured_without_resuming_execution()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            runs.Complete(BlackboxRunState.INCONCLUSIVE);
            await scheduler.TickAsync();

            var updated = await scheduler.UpdateAsync(
                BlackboxScheduleConstants.ScheduleId,
                Update(BlackboxScheduleCadences.Hourly));

            Assert.True(updated.Updated);
            Assert.Equal(BlackboxScheduleCadences.Hourly, updated.Schedule!.Cadence);
            Assert.Equal("SUSPENDED", updated.Schedule.State);
            Assert.Equal("SCHEDULE_RUN_INCONCLUSIVE", updated.Schedule.SuspendedReason);
            Assert.Equal(1, runs.StartCount);
        });
    }

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Resume_requires_terminal_evidence_and_valid_authorization()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var store = new BlackboxEvidenceStore(root);
            Directory.CreateDirectory(Path.Combine(store.RootDirectory, "schedules"));
            await File.WriteAllTextAsync(Path.Combine(store.RootDirectory, "schedules", "state-v3.json"), """
                {"schema_version":3,"configuration":{"enabled":true,"cadence":"WEEKDAYS","time_local":"10:00","valid":true},"authorization":{"reference_fingerprint":"sha256:0123456789abcdef","authorized_from_utc":"2026-09-01T00:00:00Z","authorized_until_utc":"2026-09-07T00:00:00Z"},"suspended_reason":"SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE"}
                """);
            var scheduler = new BlackboxScheduleService(options, new FakeScheduleRunManager(), store, new ManualTimeProvider(Beijing("2026-09-02 09:00")));
            var result = await scheduler.ResumeAsync(BlackboxScheduleConstants.ScheduleId);
            Assert.Equal("SCHEDULE_TERMINAL_EVIDENCE_REQUIRED", result.ErrorCode);
        }
        finally { TryDelete(root); }
    }

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Revoking_authorization_disables_future_runs_without_cancelling_active_run()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            var active = runs.ActiveRunId;

            var revoked = await scheduler.RevokeAuthorizationAsync(BlackboxScheduleConstants.ScheduleId);
            Assert.True(revoked.Updated);
            Assert.False(revoked.Schedule!.Enabled);
            Assert.False(revoked.Schedule.AuthorizationConfigured);
            Assert.Equal(active, runs.ActiveRunId);
        });
    }

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Claim_without_run_linkage_in_v3_suspends_fail_closed()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            var directory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "ledger-v3.jsonl"), """
                {"schema_version":3,"occurrence_key":"automated-suite-v1|2026-09-02T02:00:00Z","schedule_id":"automated-suite-v1","status":"CLAIMED","scheduled_for_utc":"2026-09-02T02:00:00Z","recorded_at_utc":"2026-09-02T02:00:00Z"}
                """);
            var scheduler = new BlackboxScheduleService(EnabledOptions(), new FakeScheduleRunManager(), store, new ManualTimeProvider(Beijing("2026-09-02 10:01")));
            await scheduler.InitializeAsync();
            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", snapshot.SuspendedReason);
        }
        finally { TryDelete(root); }
    }

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Same_process_dispatch_exception_after_claim_suspends_immediately()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock);
            runs.ThrowOnStart = true;
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.TickAsync());

            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_OCCURRENCE_CLAIM_INCOMPLETE", snapshot.SuspendedReason);
            Assert.Equal("FAILED", snapshot.LastTrigger!.Status);
        });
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

    [Fact(Skip = "Legacy manual-review suspension contract replaced by continuous scheduling.")]
    public async Task Non_passed_run_is_never_retried_or_backfilled()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, runs, _, clock) =>
        {
            await EnableAsync(scheduler, clock, BlackboxScheduleCadences.HourlyWeekdays);
            clock.SetUtcNow(Beijing("2026-09-02 10:00"));
            await scheduler.TickAsync();
            runs.Complete(BlackboxRunState.FAILED);
            await scheduler.TickAsync();
            clock.SetUtcNow(Beijing("2026-09-03 12:00"));
            await scheduler.TickAsync();
            Assert.Equal(1, runs.StartCount);
            Assert.Equal("SUSPENDED", (await CurrentAsync(scheduler)).State);
        });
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

    [Fact(Skip = "Legacy invalid-state suspension contract replaced by continuous scheduling.")]
    public async Task Future_v3_state_schema_is_isolated_without_overwriting_source()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            var directory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(directory);
            const string future = "{\"schema_version\":4,\"configuration\":{\"enabled\":true,\"cadence\":\"DAILY\",\"time_local\":\"10:00\",\"valid\":true}}";
            var path = Path.Combine(directory, "state-v3.json");
            await File.WriteAllTextAsync(path, future);
            var scheduler = new BlackboxScheduleService(EnabledOptions(), new FakeScheduleRunManager(), store, new ManualTimeProvider(Beijing("2026-09-02 10:00")));

            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_STATE_INVALID", snapshot.SuspendedReason);
            Assert.Equal(future, await File.ReadAllTextAsync(path));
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

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Next_occurrence_is_only_exposed_while_all_execution_gates_are_satisfied()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, _, clock) =>
        {
            Assert.Null((await CurrentAsync(scheduler)).NextScheduledForUtc);
            await EnableAsync(scheduler, clock);
            Assert.NotNull((await CurrentAsync(scheduler)).NextScheduledForUtc);
            await scheduler.RevokeAuthorizationAsync(BlackboxScheduleConstants.ScheduleId);
            Assert.Null((await CurrentAsync(scheduler)).NextScheduledForUtc);
        });
    }

    [Fact(Skip = "Legacy authorization contract replaced by authorization-free scheduling.")]
    public async Task Valid_authorization_that_does_not_cover_the_next_occurrence_has_an_explicit_reason()
    {
        await WithSchedulerAsync(Beijing("2026-09-02 09:00"), async (scheduler, _, _, clock) =>
        {
            var authorization = Authorization(clock, TimeSpan.FromMinutes(30));
            Assert.True((await scheduler.UpdateAsync(
                BlackboxScheduleConstants.ScheduleId,
                Update(authorization: authorization))).Updated);

            var snapshot = await CurrentAsync(scheduler);
            Assert.Equal("AUTHORIZATION_EXPIRING", snapshot.State);
            Assert.Null(snapshot.NextScheduledForUtc);
            Assert.Equal("SCHEDULE_AUTHORIZATION_DOES_NOT_COVER_NEXT_OCCURRENCE", snapshot.UnavailableReason);
        });
    }

    private static async Task<BlackboxScheduleSnapshot> CurrentAsync(BlackboxScheduleService scheduler) =>
        (await scheduler.ListAsync()).Single(item => item.ScheduleId == BlackboxScheduleConstants.ScheduleId);

    private static Task<BlackboxScheduleUpdateResult> EnableAsync(BlackboxScheduleService scheduler, ManualTimeProvider clock, string cadence = BlackboxScheduleCadences.Weekdays) =>
        scheduler.UpdateAsync(BlackboxScheduleConstants.ScheduleId, Update(cadence, Authorization(clock, TimeSpan.FromDays(6))));

    private static BlackboxScheduleUpdateRequest Update(string cadence = BlackboxScheduleCadences.Weekdays, BlackboxScheduleAuthorizationRequest? authorization = null) => new()
    {
        Enabled = true,
        Cadence = cadence,
        TimeLocal = "10:00",
        Authorization = authorization
    };

    private static BlackboxScheduleAuthorizationRequest Authorization(ManualTimeProvider clock, TimeSpan duration, string reference = "approved-schedule-window") => new()
    {
        AuthorizationReference = reference,
        AuthorizedFromUtc = clock.GetUtcNow().AddMinutes(-1),
        AuthorizedUntilUtc = clock.GetUtcNow().AddMinutes(-1).Add(duration)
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
