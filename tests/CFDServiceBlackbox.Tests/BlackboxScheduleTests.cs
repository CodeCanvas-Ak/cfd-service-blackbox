using System.Net;
using System.Text.Json;
using CFDServiceBlackbox.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxScheduleTests
{
    [Fact]
    public async Task New_schedule_state_and_ledger_entries_write_current_schema_version()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, _, root, clock) =>
            {
                var schedulesDirectory = Path.Combine(root, "runtime", "blackbox-runs", "schedules");
                using (var state = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(schedulesDirectory, "state-v2.json"))))
                    Assert.Equal(PersistenceSchema.CurrentVersion, state.RootElement.GetProperty("schema_version").GetInt32());

                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();

                var lines = await File.ReadAllLinesAsync(Path.Combine(schedulesDirectory, "ledger-v2.jsonl"));
                Assert.NotEmpty(lines);
                foreach (var line in lines)
                {
                    using var entry = JsonDocument.Parse(line);
                    Assert.Equal(PersistenceSchema.CurrentVersion, entry.RootElement.GetProperty("schema_version").GetInt32());
                }
            });
    }

    [Fact]
    public async Task Legacy_unversioned_schedule_state_is_normalized_in_memory_and_not_rewritten_on_read()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions
            {
                SchedulerEnabled = true,
                SchedulePlanId = BlackboxScheduleConstants.LegacyPlanId,
                ScheduleAuthorizationReference = "legacy-authorization",
                ScheduleAuthorizedFromUtc = Beijing("2026-08-20 09:00"),
                ScheduleAuthorizedUntilUtc = Beijing("2026-08-31 18:00")
            };
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var schedulesDirectory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(schedulesDirectory);
            const string legacyState = """
                {
                  "configuration": {
                    "enabled": false,
                    "scenario_id": "service.blackbox.foundation.v2",
                    "weekdays": [1, 2, 3, 4, 5],
                    "time_local": "10:00",
                    "valid": true
                  }
                }
                """;
            var statePath = Path.Combine(schedulesDirectory, "state.json");
            await File.WriteAllTextAsync(statePath, legacyState);
            const string legacyLedger =
                "{\"occurrence_key\":\"weekday-foundation-v1:legacy\"," +
                "\"schedule_id\":\"weekday-foundation-v1\",\"status\":\"COMPLETED\"," +
                "\"scheduled_for_utc\":\"2026-08-17T02:00:00Z\"," +
                "\"recorded_at_utc\":\"2026-08-17T02:01:00Z\",\"run_id\":\"legacy-run\"}";
            var ledgerPath = Path.Combine(schedulesDirectory, "ledger.jsonl");
            await File.WriteAllTextAsync(ledgerPath, legacyLedger + Environment.NewLine);
            var scheduler = new BlackboxScheduleService(
                options,
                new FakeScheduleRunManager(),
                store,
                new ManualTimeProvider(Beijing("2026-08-24 09:00")));

            await scheduler.InitializeAsync();

            var snapshots = await scheduler.ListAsync();
            var current = snapshots.Single(item => !item.Legacy);
            Assert.Equal("DISABLED", current.State);
            Assert.False(current.AuthorizationConfigured);
            var legacy = snapshots.Single(item => item.Legacy);
            Assert.Equal("LEGACY_CONTRACT_DISABLED", legacy.State);
            Assert.True(legacy.ReadOnly);
            Assert.Equal(legacyState, await File.ReadAllTextAsync(statePath));
            Assert.Equal(legacyLedger + Environment.NewLine, await File.ReadAllTextAsync(ledgerPath));

            var updated = await scheduler.UpdateAsync(
                BlackboxScheduleConstants.ScheduleId,
                ValidUpdate());
            Assert.True(updated.Updated);
            Assert.Equal(legacyState, await File.ReadAllTextAsync(statePath));
            using var currentState = JsonDocument.Parse(await File.ReadAllTextAsync(
                Path.Combine(schedulesDirectory, "state-v2.json")));
            Assert.Equal(PersistenceSchema.CurrentVersion, currentState.RootElement.GetProperty("schema_version").GetInt32());

            var legacyUpdate = await scheduler.UpdateAsync(
                BlackboxScheduleConstants.LegacyScheduleId,
                ValidUpdate());
            Assert.Equal("SCHEDULE_LEGACY_READ_ONLY", legacyUpdate.ErrorCode);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Future_schedule_state_schema_is_suspended_without_overwriting_source()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var schedulesDirectory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(schedulesDirectory);
            const string futureState = "{\"schema_version\":3,\"configuration\":{\"enabled\":true}}";
            var statePath = Path.Combine(schedulesDirectory, "state-v2.json");
            await File.WriteAllTextAsync(statePath, futureState);
            var runs = new FakeScheduleRunManager();
            var scheduler = new BlackboxScheduleService(
                options,
                runs,
                store,
                new ManualTimeProvider(Beijing("2026-08-24 10:00")));

            await scheduler.InitializeAsync();
            await scheduler.TickAsync();

            var snapshot = (await scheduler.ListAsync()).Single();
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_STATE_SCHEMA_UNSUPPORTED", snapshot.SuspendedReason);
            Assert.Equal(0, runs.StartCount);
            Assert.Equal(futureState, await File.ReadAllTextAsync(statePath));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Future_schedule_ledger_schema_is_ignored_and_suspends_execution()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var schedulesDirectory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(schedulesDirectory);
            const string futureLedger = "{\"schema_version\":3,\"occurrence_key\":\"future\",\"schedule_id\":\"weekday-foundation-v2\",\"status\":\"CLAIMED\"}";
            var ledgerPath = Path.Combine(schedulesDirectory, "ledger-v2.jsonl");
            await File.WriteAllTextAsync(ledgerPath, futureLedger + Environment.NewLine);
            var runs = new FakeScheduleRunManager();
            var scheduler = new BlackboxScheduleService(
                options,
                runs,
                store,
                new ManualTimeProvider(Beijing("2026-08-24 10:00")));

            await scheduler.InitializeAsync();
            await scheduler.TickAsync();

            var snapshot = (await scheduler.ListAsync()).Single();
            Assert.Equal("SUSPENDED", snapshot.State);
            Assert.Equal("SCHEDULE_LEDGER_SCHEMA_UNSUPPORTED", snapshot.SuspendedReason);
            Assert.Equal(0, runs.StartCount);
            Assert.Equal(futureLedger + Environment.NewLine, await File.ReadAllTextAsync(ledgerPath));
        }
        finally
        {
            TryDelete(root);
        }
    }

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
            async (scheduler, runs, root, clock) =>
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
            async (scheduler, runs, root, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-23 10:00")); // Sunday
                await scheduler.TickAsync();
                Assert.Equal(0, runs.StartCount);

                clock.SetUtcNow(Beijing("2026-08-24 10:00")); // Monday
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);
                Assert.Equal(BlackboxScenarioIds.Foundation, runs.StartedScenarioIds.Single());
                Assert.NotNull(runs.LastStartContext);
                Assert.Equal(BlackboxRunOrigins.Scheduled, runs.LastStartContext.RunOrigin);
                Assert.Equal(BlackboxScheduleConstants.ScheduleId, runs.LastStartContext.ScheduleId);
                Assert.Equal(options.ScheduleAuthorizationReference, runs.LastStartContext.AuthorizationReference);
                Assert.Equal(options.ScheduleAuthorizedFromUtc, runs.LastStartContext.AuthorizedFromUtc);
                Assert.Equal(options.ScheduleAuthorizedUntilUtc, runs.LastStartContext.AuthorizedUntilUtc);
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
    public async Task Hourly_plan_starts_each_hourly_occurrence_without_duplicate_runs()
    {
        var options = EnabledOptions();
        options.SchedulePlanId = BlackboxScheduleConstants.HourlyPlanId;
        options.ScheduleTimeLocal = "10:00";
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, root, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);
                Assert.Equal(BlackboxScheduleConstants.HourlyScheduleId, runs.LastStartContext?.ScheduleId);

                runs.CompleteScheduledRun(BlackboxRunState.PASSED);
                clock.SetUtcNow(Beijing("2026-08-24 11:00"));
                await scheduler.TickAsync();
                await scheduler.TickAsync();

                Assert.Equal(2, runs.StartCount);
                Assert.All(runs.StartedScenarioIds, id => Assert.Equal(BlackboxScenarioIds.Foundation, id));
                var ledgerPath = Path.Combine(root, "runtime", "blackbox-runs", "schedules", "ledger-v2.jsonl");
                Assert.All(await File.ReadAllLinesAsync(ledgerPath), line =>
                {
                    using var entry = JsonDocument.Parse(line);
                    Assert.Equal(BlackboxScheduleConstants.HourlyScheduleId, entry.RootElement.GetProperty("schedule_id").GetString());
                });
            });
    }

    [Fact]
    public async Task Hourly_plan_does_not_backfill_a_missed_hour()
    {
        var options = EnabledOptions();
        options.SchedulePlanId = BlackboxScheduleConstants.HourlyPlanId;
        options.ScheduleTimeLocal = "10:00";
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:03"));
                await scheduler.TickAsync();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("MISSED_DOWNTIME", (await scheduler.ListAsync()).Single().LastTrigger?.Status);

                clock.SetUtcNow(Beijing("2026-08-24 11:00"));
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);
            });
    }

    [Fact]
    public async Task Hourly_plan_is_disabled_by_default()
    {
        var options = new BlackboxOptions
        {
            SchedulePlanId = BlackboxScheduleConstants.HourlyPlanId,
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "scheduled-test-device"
        };
        await WithSchedulerAsync(
            options,
            Beijing("2026-08-24 10:00"),
            async (scheduler, runs, _, _) =>
            {
                await scheduler.TickAsync();
                Assert.Equal(0, runs.StartCount);
                Assert.Equal("DISABLED", (await scheduler.ListAsync()).Single().State);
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
                    Path.Combine(root, "runtime", "blackbox-runs", "schedules", "state-v2.json")));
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
                Path.Combine(schedulesDirectory, "ledger-v2.jsonl"),
                """
                {"occurrence_key":"weekday-foundation-v2|2026-08-24T02:00:00Z","schedule_id":"weekday-foundation-v2","status":"CLAIMED","scheduled_for_utc":"2026-08-24T02:00:00Z","recorded_at_utc":"2026-08-24T02:00:00Z"}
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

    [Fact]
    public async Task Schedule_update_persists_only_fixed_fields_without_starting_or_claiming_an_occurrence()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.SchedulerEnabled = false;
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var clock = new ManualTimeProvider(Beijing("2026-08-24 09:00"));
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var runs = new FakeScheduleRunManager();
            var scheduler = new BlackboxScheduleService(options, runs, store, clock);
            await scheduler.InitializeAsync();

            var updated = await scheduler.UpdateAsync(
                BlackboxScheduleConstants.ScheduleId,
                new BlackboxScheduleUpdateRequest
                {
                    Enabled = true,
                    ScenarioId = BlackboxScenarioIds.Foundation,
                    Weekdays = [3, 1],
                    TimeLocal = "11:00"
                });

            Assert.True(updated.Updated);
            Assert.Equal(0, runs.StartCount);
            Assert.Equal(BlackboxScenarioIds.Foundation, updated.Schedule?.ScenarioId);
            Assert.Equal(new[] { 1, 3 }, updated.Schedule!.Weekdays);
            Assert.Equal(new[] { BlackboxScenarioIds.Foundation }, updated.Schedule.AllowedScenarioIds);
            Assert.False(File.Exists(Path.Combine(store.RootDirectory, "schedules", "ledger-v2.jsonl")));

            var restarted = new BlackboxScheduleService(options, new FakeScheduleRunManager(), store, clock);
            await restarted.InitializeAsync();
            var persisted = (await restarted.ListAsync()).Single();
            Assert.True(persisted.Enabled);
            Assert.Equal(BlackboxScenarioIds.Foundation, persisted.ScenarioId);
            Assert.Equal(new[] { 1, 3 }, persisted.Weekdays);
            Assert.Equal("11:00", persisted.TimeLocal);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Schedule_update_rejects_unknown_fields_scenarios_weekdays_and_times()
    {
        await WithSchedulerAsync(
            new BlackboxOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, _) =>
            {
                var unknownField = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    WithAdditionalField(ValidUpdate(), "target_url"));
                Assert.Equal("SCHEDULE_UPDATE_FIELDS_NOT_ALLOWED", unknownField.ErrorCode);

                var unknownSchedule = await scheduler.UpdateAsync("arbitrary", ValidUpdate());
                Assert.Equal("SCHEDULE_NOT_FOUND", unknownSchedule.ErrorCode);

                var unknownScenario = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(scenarioId: BlackboxScenarioIds.CommandReadOnly));
                Assert.Equal("SCHEDULE_SCENARIO_NOT_ALLOWED", unknownScenario.ErrorCode);

                var duplicateWeekday = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(weekdays: [1, 1]));
                Assert.Equal("SCHEDULE_WEEKDAYS_INVALID", duplicateWeekday.ErrorCode);

                var outsideWindow = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(timeLocal: "08:59"));
                Assert.Equal("SCHEDULE_TIME_INVALID", outsideWindow.ErrorCode);
                Assert.Equal(0, runs.StartCount);
            });
    }

    [Fact]
    public async Task Schedule_put_rejects_array_and_arbitrary_request_fields_without_changing_state_or_starting()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var clock = new ManualTimeProvider(Beijing("2026-08-24 09:00"));
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var runs = new FakeScheduleRunManager();
            var scheduler = new BlackboxScheduleService(options, runs, store, clock);
            await scheduler.InitializeAsync();

            var statePath = Path.Combine(store.RootDirectory, "schedules", "state-v2.json");
            var ledgerPath = Path.Combine(store.RootDirectory, "schedules", "ledger-v2.jsonl");
            var previousState = await File.ReadAllTextAsync(statePath);

            await using var endpoint = await ScheduleEndpoint.StartAsync(scheduler);
            var invalidBodies = new[]
            {
                """{"enabled":true,"scenario_id":[],"weekdays":[1],"time_local":"10:00"}""",
                """{"enabled":true,"scenario_id":"service.blackbox.foundation.v3","scenario_ids":["service.blackbox.foundation.v3"],"weekdays":[1],"time_local":"10:00"}""",
                """{"enabled":true,"scenario_id":"service.blackbox.foundation.v3","weekdays":[1],"time_local":"10:00","request":{"url":"http://example.invalid/","method":"POST"}}""",
                """{"enabled":true,"scenario_id":"service.blackbox.foundation.v3","weekdays":[1],"time_local":"10:00","target_url":"http://example.invalid/"}"""
            };

            foreach (var body in invalidBodies)
            {
                using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                using var response = await endpoint.Client.PutAsync(
                    "/api/schedules/weekday-foundation-v2",
                    content);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }

            var snapshot = (await scheduler.ListAsync()).Single();
            Assert.False(snapshot.Enabled);
            Assert.Equal(BlackboxScenarioIds.Foundation, snapshot.ScenarioId);
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, snapshot.Weekdays);
            Assert.Equal("10:00", snapshot.TimeLocal);
            Assert.Equal(0, runs.StartCount);
            Assert.Equal(previousState, await File.ReadAllTextAsync(statePath));
            Assert.False(File.Exists(ledgerPath));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Enabling_at_the_due_time_does_not_backfill_that_occurrence()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 10:00"),
            async (scheduler, runs, _, clock) =>
            {
                var updated = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate());
                Assert.True(updated.Updated);

                await scheduler.TickAsync();
                Assert.Equal(0, runs.StartCount);

                clock.SetUtcNow(Beijing("2026-08-31 10:00"));
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);
            });
    }

    [Fact]
    public async Task Registered_non_foundation_tracks_do_not_inherit_foundation_schedule_authorization()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, _) =>
            {
                var updated = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(scenarioId: BlackboxScenarioIds.SseNegative));

                var snapshot = (await scheduler.ListAsync()).Single();
                Assert.False(updated.Updated);
                Assert.Equal("SCHEDULE_SCENARIO_NOT_ALLOWED", updated.ErrorCode);
                Assert.Equal(0, runs.StartCount);
                Assert.Equal(new[] { BlackboxScenarioIds.Foundation }, snapshot.AllowedScenarioIds);
            });
    }

    [Fact]
    public async Task Schedule_update_is_rejected_while_its_run_is_active()
    {
        await WithSchedulerAsync(
            EnabledOptions(),
            Beijing("2026-08-24 09:00"),
            async (scheduler, runs, _, clock) =>
            {
                clock.SetUtcNow(Beijing("2026-08-24 10:00"));
                await scheduler.TickAsync();
                Assert.Equal(1, runs.StartCount);

                var result = await scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(timeLocal: "11:00"));
                Assert.False(result.Updated);
                Assert.Equal("SCHEDULE_RUN_ACTIVE", result.ErrorCode);
            });
    }

    [Fact]
    public async Task Failed_schedule_state_write_keeps_the_previous_in_memory_configuration()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var clock = new ManualTimeProvider(Beijing("2026-08-24 09:00"));
            var runs = new FakeScheduleRunManager();
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var scheduler = new BlackboxScheduleService(options, runs, store, clock);
            await scheduler.InitializeAsync();
            var statePath = Path.Combine(store.RootDirectory, "schedules", "state-v2.json");

            await using (File.Open(statePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scheduler.UpdateAsync(
                    BlackboxScheduleConstants.ScheduleId,
                    ValidUpdate(timeLocal: "11:00")));
            }

            var snapshot = (await scheduler.ListAsync()).Single();
            Assert.False(snapshot.Enabled);
            Assert.Equal("10:00", snapshot.TimeLocal);
            Assert.Equal(0, runs.StartCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Tampered_persisted_scenario_is_configuration_invalid_and_never_runs()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.Normalize();
            options.RuntimeRoot = BlackboxOptions.ResolveRuntimeRoot(root, options.RuntimeRoot);
            var store = new BlackboxEvidenceStore(root, options.RuntimeRoot);
            var schedulesDirectory = Path.Combine(store.RootDirectory, "schedules");
            Directory.CreateDirectory(schedulesDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(schedulesDirectory, "state-v2.json"),
                $$"""
                {
                  "configuration": {
                    "enabled": true,
                    "scenario_id": "{{BlackboxScenarioIds.CommandReadOnly}}",
                    "weekdays": [1],
                    "time_local": "10:00",
                    "valid": true
                  }
                }
                """);
            var runs = new FakeScheduleRunManager();
            var scheduler = new BlackboxScheduleService(
                options,
                runs,
                store,
                new ManualTimeProvider(Beijing("2026-08-24 10:00")));

            await scheduler.InitializeAsync();
            await scheduler.TickAsync();

            Assert.Equal(0, runs.StartCount);
            Assert.Equal("CONFIGURATION_INVALID", (await scheduler.ListAsync()).Single().State);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BlackboxScheduleUpdateRequest ValidUpdate(
        string scenarioId = BlackboxScenarioIds.Foundation,
        List<int>? weekdays = null,
        string timeLocal = "10:00") => new()
        {
            Enabled = true,
            ScenarioId = scenarioId,
            Weekdays = weekdays ?? [1],
            TimeLocal = timeLocal
        };

    private static BlackboxScheduleUpdateRequest WithAdditionalField(
        BlackboxScheduleUpdateRequest request,
        string field)
    {
        return new BlackboxScheduleUpdateRequest
        {
            Enabled = request.Enabled,
            ScenarioId = request.ScenarioId,
            Weekdays = request.Weekdays,
            TimeLocal = request.TimeLocal,
            AdditionalFields = new Dictionary<string, System.Text.Json.JsonElement> { [field] = default }
        };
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
            SchedulePlanId = BlackboxScheduleConstants.PlanId,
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
        public BlackboxRunStartContext? LastStartContext { get; private set; }
        public List<string> StartedScenarioIds { get; } = [];
        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios { get; } =
        [
            new BlackboxScenarioDefinition { Id = BlackboxScenarioIds.Foundation },
            new BlackboxScenarioDefinition { Id = BlackboxScenarioIds.ExecutorReadOnly },
            new BlackboxScenarioDefinition { Id = BlackboxScenarioIds.CommandReadOnly },
            new BlackboxScenarioDefinition { Id = BlackboxScenarioIds.SseNegative }
        ];
        public string? ActiveRunId => _externalActiveRun ?? _runs.Values.FirstOrDefault(run => !run.State.IsTerminal())?.RunId;

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default)
            => StartAsync(scenarioId, BlackboxRunStartContext.Manual, cancellationToken);

        public Task<BlackboxStartRunResult> StartAsync(
            string? scenarioId,
            BlackboxRunStartContext startContext,
            CancellationToken cancellationToken = default)
        {
            if (ActiveRunId is not null)
                return Task.FromResult(new BlackboxStartRunResult(false, null, "RUN_ALREADY_ACTIVE", "active"));
            LastStartContext = startContext;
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

    private sealed class ScheduleEndpoint(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public static async Task<ScheduleEndpoint> StartAsync(IBlackboxScheduleService scheduler)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options =>
                options.ThrowOnBadRequest = false);
            builder.Services.AddSingleton(scheduler);
            var app = builder.Build();
            app.MapPut("/api/schedules/{scheduleId}", async (
                string scheduleId,
                BlackboxScheduleUpdateRequest request,
                IBlackboxScheduleService scheduleService,
                CancellationToken cancellationToken) =>
            {
                var updated = await scheduleService.UpdateAsync(scheduleId, request, cancellationToken);
                return updated.Updated
                    ? Results.Ok(new { schedule = updated.Schedule })
                    : Results.BadRequest(new
                    {
                        code = updated.ErrorCode ?? "SCHEDULE_UPDATE_FAILED",
                        error = updated.ErrorCode ?? "SCHEDULE_UPDATE_FAILED",
                        message = updated.ErrorMessage ?? "无法更新固定计划。"
                    });
            });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses.Single();
            return new ScheduleEndpoint(app, new HttpClient { BaseAddress = new Uri(address) });
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
        }
    }
}
