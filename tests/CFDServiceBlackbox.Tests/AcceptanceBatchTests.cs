using CFDServiceBlackbox.Acceptance;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CFDServiceBlackbox.Tests;

public sealed class AcceptanceBatchTests
{
    [Fact]
    public async Task Create_persists_only_restricted_metadata_and_fixed_tracks_in_independent_state()
    {
        await WithServiceAsync(async (service, store, _, _) =>
        {
            var created = await service.CreateAsync(ValidCreateRequest());

            Assert.True(created.Succeeded);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, created.Batch?.Status);
            Assert.Equal(AcceptanceTrackIds.All, created.Batch?.Tracks.Select(track => track.TrackId));
            Assert.DoesNotContain(created.Batch!.Tracks, track =>
                track.Kind == AcceptanceTrackKinds.Automated && string.IsNullOrWhiteSpace(track.ScenarioId));

            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            Assert.True(File.Exists(statePath));
            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(statePath)!, "*.tmp.*"));
            var state = await File.ReadAllTextAsync(statePath);
            using var stateDocument = JsonDocument.Parse(state);
            Assert.Equal(1, stateDocument.RootElement.GetProperty("schema_version").GetInt32());
            Assert.DoesNotContain("AUTH-secret-value", state, StringComparison.Ordinal);
            Assert.Contains("authorization_reference_fingerprint", state, StringComparison.Ordinal);
            Assert.Matches("[a-f0-9]{16}", created.Batch.AuthorizationReferenceFingerprint);
        });
    }

    [Fact]
    public async Task Legacy_unversioned_acceptance_state_is_read_without_rewrite_then_saved_as_current()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = await service.CreateAsync(ValidCreateRequest());
            Assert.True(created.Succeeded);
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            root.Remove("schema_version");
            var legacyState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, legacyState);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();

            Assert.Single(await restarted.ListAsync());
            Assert.Equal(legacyState, await File.ReadAllTextAsync(statePath));

            var second = await restarted.CreateAsync(ValidCreateRequest() with { Label = "正式切流验收 02" });
            Assert.True(second.Succeeded);
            using var rewritten = JsonDocument.Parse(await File.ReadAllTextAsync(statePath));
            Assert.Equal(1, rewritten.RootElement.GetProperty("schema_version").GetInt32());
        });
    }

    [Fact]
    public async Task Future_acceptance_state_schema_fails_closed_without_overwriting_source()
    {
        await WithServiceAsync(async (_, store, runs, clock) =>
        {
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            const string futureState = "{\"schema_version\":2,\"batches\":[]}";
            await File.WriteAllTextAsync(statePath, futureState);
            var restarted = new AcceptanceBatchService(store, runs, clock);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());

            Assert.Contains("schema_version 2", error.Message, StringComparison.Ordinal);
            Assert.Equal(futureState, await File.ReadAllTextAsync(statePath));
        });
    }

    [Theory]
    [InlineData("../escape", "device-01", "model-copy-01")]
    [InlineData("<script>", "device-01", "model-copy-01")]
    [InlineData("safe", "device/01", "model-copy-01")]
    [InlineData("safe", "device-01", "model\\copy")]
    public async Task Create_rejects_unrestricted_labels_and_aliases(
        string label,
        string deviceAlias,
        string modelAlias)
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var request = ValidCreateRequest() with
            {
                Label = label,
                DeviceAlias = deviceAlias,
                TestModelAlias = modelAlias
            };

            var result = await service.CreateAsync(request);

            Assert.False(result.Succeeded);
            Assert.Equal("ACCEPTANCE_BATCH_INPUT_INVALID", result.ErrorCode);
        });
    }

    [Fact]
    public async Task Create_rejects_non_utc_or_reversed_authorization_windows()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var nonUtc = ValidCreateRequest() with
            {
                AuthorizedFromUtc = new DateTimeOffset(2026, 8, 26, 15, 0, 0, TimeSpan.FromHours(8))
            };
            var reversed = ValidCreateRequest() with
            {
                AuthorizedFromUtc = Utc("2026-08-26T18:00:00Z"),
                AuthorizedUntilUtc = Utc("2026-08-26T17:00:00Z")
            };

            Assert.False((await service.CreateAsync(nonUtc)).Succeeded);
            Assert.False((await service.CreateAsync(reversed)).Succeeded);
        });
    }

    [Fact]
    public async Task Create_persists_only_redacted_controlled_environment_profile()
    {
        await WithServiceAsync(async (service, store, _, _) =>
        {
            var request = ValidCreateRequest() with
            {
                RevitVersion = "2019",
                ExecutorVersion = "2.0.3",
                AuthorizationState = AcceptanceAuthorizationStates.Authorized,
                LastOnlineAtUtc = Utc("2026-08-26T15:45:00Z")
            };

            var created = await service.CreateAsync(request);

            Assert.True(created.Succeeded);
            Assert.Equal("device-01", created.Batch!.EnvironmentProfile?.DeviceAlias);
            Assert.Equal("2.0.3", created.Batch.EnvironmentProfile?.ExecutorVersion);
            Assert.Equal(AcceptanceAuthorizationStates.Authorized, created.Batch.EnvironmentProfile?.AuthorizationState);
            var state = await File.ReadAllTextAsync(Path.Combine(store.RootDirectory, "acceptance-batches", "state.json"));
            Assert.DoesNotContain("AUTH-secret-value", state, StringComparison.Ordinal);
            Assert.DoesNotContain("device_id", state, StringComparison.OrdinalIgnoreCase);

            var partial = await service.CreateAsync(ValidCreateRequest() with { RevitVersion = "2019" });
            Assert.False(partial.Succeeded);
            Assert.Equal("ACCEPTANCE_BATCH_INPUT_INVALID", partial.ErrorCode);
        });
    }

    [Fact]
    public async Task Automatic_track_links_only_verified_terminal_matching_run()
    {
        await WithServiceAsync(async (service, _, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            runs.Add(VerifiedRun("foundation-run", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED));

            var updated = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.Foundation,
                new AcceptanceTrackUpdateRequest { RunId = "foundation-run" });

            Assert.True(updated.Succeeded);
            var track = updated.Batch!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.Foundation);
            Assert.Equal("foundation-run", track.RunId);
            Assert.Equal(BlackboxRunState.PASSED.ToString(), track.Status);
        });
    }

    [Fact]
    public async Task Automatic_track_rejects_wrong_scenario_and_uncommitted_or_running_evidence()
    {
        await WithServiceAsync(async (service, _, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            runs.Add(VerifiedRun("wrong", BlackboxScenarioIds.CommandReadOnly, BlackboxRunState.PASSED));
            runs.Add(VerifiedRun("running", BlackboxScenarioIds.Foundation, BlackboxRunState.RUNNING));
            runs.Add(VerifiedRun(
                "uncommitted",
                BlackboxScenarioIds.Foundation,
                BlackboxRunState.PASSED,
                BlackboxEvidenceIntegrityStates.Failed));

            var wrong = await LinkFoundationAsync(service, batch.BatchId, "wrong");
            var running = await LinkFoundationAsync(service, batch.BatchId, "running");
            var uncommitted = await LinkFoundationAsync(service, batch.BatchId, "uncommitted");

            Assert.Equal("ACCEPTANCE_RUN_SCENARIO_MISMATCH", wrong.ErrorCode);
            Assert.Equal("ACCEPTANCE_RUN_NOT_TERMINAL", running.ErrorCode);
            Assert.Equal("ACCEPTANCE_RUN_EVIDENCE_NOT_VERIFIED", uncommitted.ErrorCode);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, (await service.GetAsync(batch.BatchId))?.Status);
        });
    }

    [Fact]
    public async Task Automatic_track_rejects_runs_outside_window_or_from_another_environment()
    {
        await WithServiceAsync(async (service, _, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var foundation = VerifiedRun("foundation-run", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED);
            runs.Add(foundation);
            Assert.True((await LinkFoundationAsync(service, batch.BatchId, foundation.RunId)).Succeeded);

            var outside = VerifiedRun("outside", BlackboxScenarioIds.ExecutorReadOnly, BlackboxRunState.PASSED);
            outside.StartedAtUtc = Utc("2026-08-26T14:00:00Z");
            outside.EndedAtUtc = Utc("2026-08-26T14:01:00Z");
            runs.Add(outside);
            var outsideResult = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.Executor,
                new AcceptanceTrackUpdateRequest { RunId = outside.RunId });

            var otherEnvironment = VerifiedRun("other-environment", BlackboxScenarioIds.ExecutorReadOnly, BlackboxRunState.PASSED);
            otherEnvironment.Provenance!.DeviceFingerprint = "sha256:bbbbbbbbbbbbbbbb";
            runs.Add(otherEnvironment);
            var environmentResult = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.Executor,
                new AcceptanceTrackUpdateRequest { RunId = otherEnvironment.RunId });

            Assert.Equal("ACCEPTANCE_RUN_OUTSIDE_AUTHORIZATION_WINDOW", outsideResult.ErrorCode);
            Assert.Equal("ACCEPTANCE_RUN_ENVIRONMENT_MISMATCH", environmentResult.ErrorCode);
        });
    }

    [Fact]
    public async Task Read_revalidates_linked_evidence_and_blocks_stale_ready_state()
    {
        await WithServiceAsync(async (service, _, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var run = VerifiedRun("foundation-run", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED);
            runs.Add(run);
            Assert.True((await LinkFoundationAsync(service, batch.BatchId, run.RunId)).Succeeded);

            run.EvidenceIntegrity = BlackboxEvidenceIntegrityStates.Failed;
            runs.Add(run);
            var refreshed = await service.GetAsync(batch.BatchId);
            var track = refreshed!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.Foundation);

            Assert.Equal(AcceptanceTrackStatuses.Invalidated, track.Status);
            Assert.Equal(AcceptanceBatchStatuses.Blocked, refreshed.Status);
        });
    }

    [Fact]
    public async Task Unknown_or_path_like_batch_and_track_ids_are_rejected_without_new_paths()
    {
        await WithServiceAsync(async (service, store, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var pathLikeBatch = await service.UpdateTrackAsync(
                "../runs/secret",
                AcceptanceTrackIds.Foundation,
                new AcceptanceTrackUpdateRequest { RunId = "missing" });
            var unknownTrack = await service.UpdateTrackAsync(
                batch.BatchId,
                "custom/arbitrary-track",
                new AcceptanceTrackUpdateRequest { Status = AcceptanceManualTrackStatuses.Passed });

            Assert.Equal("ACCEPTANCE_BATCH_NOT_FOUND", pathLikeBatch.ErrorCode);
            Assert.Equal("ACCEPTANCE_TRACK_NOT_FOUND", unknownTrack.ErrorCode);
            Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, "acceptance-batches", "runs")));
        });
    }

    [Theory]
    [InlineData("PASS")]
    [InlineData("READY")]
    [InlineData("AUTHORIZED")]
    public async Task Manual_track_rejects_statuses_that_could_imply_overall_acceptance(string status)
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var result = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(status));

            Assert.False(result.Succeeded);
            Assert.Equal("ACCEPTANCE_MANUAL_TRACK_INPUT_INVALID", result.ErrorCode);
        });
    }

    [Fact]
    public async Task Manual_track_requires_reviewer_controlled_reference_and_utc_observation()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var valid = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Inconclusive));
            var rawPath = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.ClientRevit,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Passed) with
                {
                    EvidenceReference = "C:\\secret\\oracle.log"
                });

            Assert.True(valid.Succeeded);
            var track = valid.Batch!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.CommandOracle);
            Assert.Equal("reviewer-01", track.ReviewerAlias);
            Assert.Equal("controlled-evidence:oracle-001", track.EvidenceReference);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, valid.Batch.Status);
            Assert.Equal("ACCEPTANCE_MANUAL_TRACK_INPUT_INVALID", rawPath.ErrorCode);
        });
    }

    [Fact]
    public async Task Track_attribution_uses_fixed_categories_and_controlled_internal_defect_references()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var attributed = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Failed) with
                {
                    AttributionCategory = AcceptanceAttributionCategories.Executor,
                    InternalDefectReference = "internal-defect:CFD-123"
                });
            var invalidCategory = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.ClientRevit,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Inconclusive) with
                {
                    AttributionCategory = "ARBITRARY_PLUGIN"
                });
            var rawReference = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.ClientRevit,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Inconclusive) with
                {
                    AttributionCategory = AcceptanceAttributionCategories.Evidence,
                    InternalDefectReference = "https://defect.example/secret"
                });

            var track = attributed.Batch!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.CommandOracle);
            Assert.Equal(AcceptanceAttributionCategories.Executor, track.AttributionCategory);
            Assert.Equal("internal-defect:CFD-123", track.InternalDefectReference);
            Assert.Equal("ACCEPTANCE_MANUAL_TRACK_INPUT_INVALID", invalidCategory.ErrorCode);
            Assert.Equal("ACCEPTANCE_MANUAL_TRACK_INPUT_INVALID", rawReference.ErrorCode);
        });
    }

    [Fact]
    public async Task Derived_status_is_blocked_by_failed_track_and_never_uses_overall_pass_wording()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var blocked = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Failed));

            Assert.Equal(AcceptanceBatchStatuses.Blocked, blocked.Batch?.Status);
            Assert.DoesNotContain("PASS", blocked.Batch!.Status, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("AUTH", blocked.Batch.Status, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task All_tracks_passed_derive_only_ready_for_owner_review_and_reload_cleanly()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            foreach (var (trackId, scenarioId) in AcceptanceTrackIds.AutomatedScenarioIds)
            {
                var runId = trackId + "-run";
                runs.Add(VerifiedRun(runId, scenarioId, BlackboxRunState.PASSED));
                Assert.True((await service.UpdateTrackAsync(
                    batch.BatchId,
                    trackId,
                    new AcceptanceTrackUpdateRequest { RunId = runId })).Succeeded);
            }

            foreach (var trackId in AcceptanceTrackIds.Manual)
            {
                Assert.True((await service.UpdateTrackAsync(
                    batch.BatchId,
                    trackId,
                    ValidManualUpdate(AcceptanceManualTrackStatuses.Passed))).Succeeded);
            }

            var completed = await service.GetAsync(batch.BatchId);
            Assert.Equal(AcceptanceBatchStatuses.ReadyForOwnerReview, completed?.Status);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            Assert.Equal(AcceptanceBatchStatuses.ReadyForOwnerReview, (await restarted.GetAsync(batch.BatchId))?.Status);
        });
    }

    [Fact]
    public async Task Acceptance_updates_do_not_modify_existing_run_evidence()
    {
        await WithServiceAsync(async (service, store, _, _) =>
        {
            var runDirectory = Path.Combine(store.RootDirectory, "runs", "preserved");
            Directory.CreateDirectory(runDirectory);
            var resultPath = Path.Combine(runDirectory, "result.json");
            var eventsPath = Path.Combine(runDirectory, "events.jsonl");
            var commitPath = Path.Combine(runDirectory, "final.commit");
            await File.WriteAllTextAsync(resultPath, "immutable-result");
            await File.WriteAllTextAsync(eventsPath, "immutable-events");
            await File.WriteAllTextAsync(commitPath, "immutable-commit");

            await service.CreateAsync(ValidCreateRequest());

            Assert.Equal("immutable-result", await File.ReadAllTextAsync(resultPath));
            Assert.Equal("immutable-events", await File.ReadAllTextAsync(eventsPath));
            Assert.Equal("immutable-commit", await File.ReadAllTextAsync(commitPath));
        });
    }

    [Fact]
    public async Task Invalid_persisted_track_registry_fails_closed_without_overwriting_state()
    {
        await WithServiceAsync(async (_, store, runs, clock) =>
        {
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            const string invalidState = "{\"batches\":[{\"batch_id\":\"ab_00000000000000000000000000000000\",\"tracks\":[{\"track_id\":\"arbitrary\",\"kind\":\"AUTOMATED\",\"status\":\"PASSED\"}]}]}";
            await File.WriteAllTextAsync(statePath, invalidState);
            var restarted = new AcceptanceBatchService(store, runs, clock);

            await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());

            Assert.Equal(invalidState, await File.ReadAllTextAsync(statePath));
        });
    }

    private static AcceptanceBatchCreateRequest ValidCreateRequest() => new(
        "正式切流验收 01",
        "device-01",
        "model-copy-01",
        "AUTH-secret-value",
        Utc("2026-08-26T15:00:00Z"),
        Utc("2026-08-26T17:00:00Z"));

    private static AcceptanceTrackUpdateRequest ValidManualUpdate(string status) => new()
    {
        Status = status,
        ReviewerAlias = "reviewer-01",
        EvidenceReference = "controlled-evidence:oracle-001",
        ObservedAtUtc = Utc("2026-08-26T16:00:00Z")
    };

    private static Task<AcceptanceBatchOperationResult> LinkFoundationAsync(
        IAcceptanceBatchService service,
        string batchId,
        string runId) =>
        service.UpdateTrackAsync(
            batchId,
            AcceptanceTrackIds.Foundation,
            new AcceptanceTrackUpdateRequest { RunId = runId });

    private static BlackboxRunResult VerifiedRun(
        string runId,
        string scenarioId,
        BlackboxRunState state,
        string evidenceIntegrity = BlackboxEvidenceIntegrityStates.Verified) => new()
    {
        RunId = runId,
        ScenarioId = scenarioId,
        State = state,
        StartedAtUtc = Utc("2026-08-26T15:30:00Z"),
        EndedAtUtc = state.IsTerminal() ? Utc("2026-08-26T15:31:00Z") : null,
        EvidenceIntegrity = evidenceIntegrity,
        FinalCommitId = "commit-" + runId,
        Provenance = new BlackboxRunProvenance
        {
            RunOrigin = BlackboxRunOrigins.Manual,
            ScenarioContractId = scenarioId,
            RunnerVersion = "1.0.0",
            TargetAlias = "approved-formal-server",
            TargetEndpointFingerprint = "sha256:aaaaaaaaaaaaaaaa",
            DeviceFingerprint = "sha256:1111111111111111",
            ExpectedRevitVersion = "2019",
            ExpectedExecutorVersion = "2.0.3"
        }
    };

    private static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value);

    private static async Task WithServiceAsync(
        Func<AcceptanceBatchService, BlackboxEvidenceStore, AcceptanceRunManager, FixedTimeProvider, Task> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-acceptance-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var runs = new AcceptanceRunManager();
            var clock = new FixedTimeProvider(Utc("2026-08-26T16:00:00Z"));
            var service = new AcceptanceBatchService(store, runs, clock);
            await service.InitializeAsync();
            await action(service, store, runs, clock);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AcceptanceRunManager : IBlackboxRunManager
    {
        private readonly Dictionary<string, BlackboxRunResult> _runs = new(StringComparer.Ordinal);

        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios => [];
        public string? ActiveRunId => null;
        public void Add(BlackboxRunResult run) => _runs[run.RunId] = run;
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<BlackboxStartRunResult> StartAsync(
            string? scenarioId,
            BlackboxRunStartContext startContext,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_runs.GetValueOrDefault(runId));
        public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxHistoryResult(_runs.Values.ToArray(), []));
        public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
