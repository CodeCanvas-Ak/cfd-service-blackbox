using CFDServiceBlackbox.Acceptance;
using CFDServiceBlackbox.Models;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CFDServiceBlackbox.Tests;

public sealed class AcceptanceBatchTests
{
    [Fact]
    public void Release_deployment_catalog_limits_scope_to_test_machine_evidence_and_declared_provenance()
    {
        var track = AcceptanceTrackCatalog.Find(AcceptanceTrackIds.ReleaseDeployment);

        Assert.NotNull(track);
        Assert.Equal(AcceptanceTrackKinds.Manual, track.Kind);
        Assert.Equal(
            "复核黑盒测试机可验证的 2.0.6 最终制品、release metadata、安装结果与外部部署行为；executor_source_commit 与 release_commit 仅作为提供方声明的 provenance 保留，测试机未独立验证。",
            track.Description);
        Assert.Equal(["P0-06", "P0-07", "P0-08", "P0-09"], track.RequirementIds);
        Assert.Null(track.ScenarioId);
    }

    [Fact]
    public async Task Create_persists_only_restricted_metadata_and_fixed_tracks_in_independent_state()
    {
        await WithServiceAsync(async (service, store, _, _) =>
        {
            var created = await service.CreateAsync(ValidCreateRequest());

            Assert.True(created.Succeeded);
            Assert.Equal(AcceptanceContract.CurrentSchemaVersion, created.Batch?.SchemaVersion);
            Assert.Equal(AcceptanceContract.CurrentId, created.Batch?.ContractId);
            Assert.False(created.Batch?.Legacy);
            Assert.False(created.Batch?.ReadOnly);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, created.Batch?.Status);
            Assert.Equal(AcceptanceTrackIds.All, created.Batch?.Tracks.Select(track => track.TrackId));
            Assert.DoesNotContain(created.Batch!.Tracks, track =>
                track.Kind == AcceptanceTrackKinds.Automated && string.IsNullOrWhiteSpace(track.ScenarioId));
            Assert.All(
                created.Batch.Tracks.Where(track => track.TrackId is
                    AcceptanceTrackIds.Executor or
                    AcceptanceTrackIds.Command or
                    AcceptanceTrackIds.Sse or
                    AcceptanceTrackIds.AiCommandOrchestration),
                track =>
                {
                    Assert.Equal(BlackboxExecutionSurfaces.AuthenticatedBrowser, track.ExecutionSurface);
                    Assert.True(track.RequiresAuthenticatedBrowserSession);
                });
            Assert.All(
                created.Batch.Tracks.Where(track => track.TrackId is
                    AcceptanceTrackIds.Foundation or
                    AcceptanceTrackIds.Release or
                    AcceptanceTrackIds.SkillPackage),
                track =>
                {
                    Assert.Equal(BlackboxExecutionSurfaces.StatelessHttp, track.ExecutionSurface);
                    Assert.False(track.RequiresAuthenticatedBrowserSession);
                });

            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            Assert.True(File.Exists(statePath));
            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(statePath)!, "*.tmp.*"));
            var state = await File.ReadAllTextAsync(statePath);
            using var stateDocument = JsonDocument.Parse(state);
            Assert.Equal(PersistenceSchema.CurrentVersion, stateDocument.RootElement.GetProperty("schema_version").GetInt32());
            var persistedExecutorTrack = stateDocument.RootElement
                .GetProperty("batches")[0]
                .GetProperty("tracks")
                .EnumerateArray()
                .Single(track => track.GetProperty("track_id").GetString() == AcceptanceTrackIds.Executor);
            Assert.Equal(
                BlackboxExecutionSurfaces.AuthenticatedBrowser,
                persistedExecutorTrack.GetProperty("execution_surface").GetString());
            Assert.True(persistedExecutorTrack.GetProperty("requires_authenticated_browser_session").GetBoolean());
            Assert.All(created.Batch.Tracks, track =>
            {
                Assert.False(string.IsNullOrWhiteSpace(track.Title));
                Assert.False(string.IsNullOrWhiteSpace(track.Description));
            });
            Assert.All(
                created.Batch.Tracks.Where(track => track.Kind == AcceptanceTrackKinds.Automated),
                track => Assert.Empty(track.AllowedStatuses));
            Assert.Equal(
                CommonManualStatuses,
                created.Batch.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.CommandOracle).AllowedStatuses);
            Assert.Equal(
                [.. CommonManualStatuses, AcceptanceManualTrackStatuses.NotApplicable],
                created.Batch.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.LegacyBootstrap).AllowedStatuses);
            Assert.Equal(
                [.. CommonManualStatuses, AcceptanceManualTrackStatuses.RiskAccepted],
                created.Batch.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.UpdateE2E).AllowedStatuses);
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
            Assert.Equal(PersistenceSchema.CurrentVersion, rewritten.RootElement.GetProperty("schema_version").GetInt32());
        });
    }

    [Fact]
    public async Task Current_v2_batch_with_previous_release_description_loads_without_rewrite()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var tracks = root["batches"]![0]!["tracks"]!.AsArray();
            var releaseDeployment = tracks.Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.ReleaseDeployment)!.AsObject();
            const string previousDescription = "复核 2.0.6 源码、发布提交、metadata 与部署证据。";
            releaseDeployment["description"] = previousDescription;
            var previousState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, previousState);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var preserved = await restarted.GetAsync(created.BatchId);

            Assert.Equal(
                previousDescription,
                preserved!.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.ReleaseDeployment).Description);
            Assert.Equal(previousState, await File.ReadAllTextAsync(statePath));

            releaseDeployment["description"] = "arbitrary replacement";
            var invalidState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, invalidState);
            var rejected = new AcceptanceBatchService(store, runs, clock);

            await Assert.ThrowsAsync<InvalidDataException>(() => rejected.InitializeAsync());
            Assert.Equal(invalidState, await File.ReadAllTextAsync(statePath));
        });
    }

    [Fact]
    public async Task Current_v2_batch_with_previous_foundation_definition_loads_without_rewrite()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var tracks = root["batches"]![0]!["tracks"]!.AsArray();
            var foundation = tracks.Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.Foundation)!.AsObject();
            foundation["title"] = "基础服务契约";
            foundation["description"] = "验证正式入口、健康状态、Agent、ping 与 JSON 404。";
            foundation["requirement_ids"] = new JsonArray("P0-01", "P0-02", "P0-03", "P0-04", "P0-05");
            var previousState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, previousState);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var preserved = await restarted.GetAsync(created.BatchId);

            Assert.Equal(
                "基础服务契约",
                preserved!.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.Foundation).Title);
            Assert.Equal(previousState, await File.ReadAllTextAsync(statePath));

            foundation["requirement_ids"] = new JsonArray("arbitrary-replacement");
            var invalidState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, invalidState);
            var rejected = new AcceptanceBatchService(store, runs, clock);

            await Assert.ThrowsAsync<InvalidDataException>(() => rejected.InitializeAsync());
            Assert.Equal(invalidState, await File.ReadAllTextAsync(statePath));
        });
    }

    [Fact]
    public async Task Current_v2_batch_with_retired_multi_device_loads_without_rewrite_and_migrates_on_next_write()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var tracks = root["batches"]![0]!["tracks"]!.AsArray();
            var exitRestart = tracks.Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.ExitRestart)!;
            var retired = JsonNode.Parse(exitRestart.ToJsonString())!.AsObject();
            retired["track_id"] = AcceptanceTrackIds.MultiDevice;
            retired["title"] = AcceptanceTrackCatalog.RetiredCurrentMultiDevice.Title;
            retired["description"] = AcceptanceTrackCatalog.RetiredCurrentMultiDevice.Description;
            retired["requirement_ids"] = new JsonArray();
            tracks.Insert(tracks.IndexOf(exitRestart), retired);
            var previousState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, previousState);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var migratedInMemory = await restarted.GetAsync(created.BatchId);

            Assert.DoesNotContain(migratedInMemory!.Tracks, track =>
                track.TrackId == AcceptanceTrackIds.MultiDevice);
            Assert.Equal(AcceptanceTrackIds.All, migratedInMemory.Tracks.Select(track => track.TrackId));
            Assert.Equal(previousState, await File.ReadAllTextAsync(statePath));

            var updated = await restarted.UpdateTrackAsync(
                created.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Passed));

            Assert.True(updated.Succeeded);
            var persisted = await File.ReadAllTextAsync(statePath);
            Assert.DoesNotContain("\"track_id\": \"multi_device\"", persisted, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Current_v2_batch_missing_new_automated_tracks_loads_with_unlinked_tracks()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var tracks = root["batches"]![0]!["tracks"]!.AsArray();
            for (var index = tracks.Count - 1; index >= 0; index--)
            {
                if (tracks[index]?["track_id"]?.GetValue<string>() is AcceptanceTrackIds.AiCommandOrchestration or AcceptanceTrackIds.SkillPackage)
                    tracks.RemoveAt(index);
            }
            var previousState = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, previousState);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var migrated = await restarted.GetAsync(created.BatchId);

            Assert.Equal(AcceptanceTrackIds.All, migrated!.Tracks.Select(track => track.TrackId));
            Assert.Equal(AcceptanceTrackStatuses.NotLinked,
                migrated.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.AiCommandOrchestration).Status);
            Assert.Equal(AcceptanceTrackStatuses.NotLinked,
                migrated.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.SkillPackage).Status);
            Assert.Equal(previousState, await File.ReadAllTextAsync(statePath));
        });
    }

    [Fact]
    public async Task Future_acceptance_state_schema_fails_closed_without_overwriting_source()
    {
        await WithServiceAsync(async (_, store, runs, clock) =>
        {
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            const string futureState = "{\"schema_version\":3,\"batches\":[]}";
            await File.WriteAllTextAsync(statePath, futureState);
            var restarted = new AcceptanceBatchService(store, runs, clock);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());

            Assert.Contains("schema_version 3", error.Message, StringComparison.Ordinal);
            Assert.Equal(futureState, await File.ReadAllTextAsync(statePath));
        });
    }

    [Theory]
    [InlineData(AcceptanceTrackIds.CommandOracle, "ai_command_orchestration_summary")]
    [InlineData(AcceptanceTrackIds.Foundation, "skill_package_summary")]
    public async Task Persisted_automated_summaries_on_unrelated_tracks_fail_closed(
        string trackId,
        string summaryProperty)
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            await service.CreateAsync(ValidCreateRequest());
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var track = root["batches"]![0]!["tracks"]!.AsArray().Single(item =>
                item!["track_id"]!.GetValue<string>() == trackId)!.AsObject();
            track[summaryProperty] = new JsonObject { ["http_status"] = 200 };
            var tampered = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, tampered);
            var restarted = new AcceptanceBatchService(store, runs, clock);

            await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());
            Assert.Equal(tampered, await File.ReadAllTextAsync(statePath));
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
                ExecutorVersion = "2.0.6",
                AuthorizationState = AcceptanceAuthorizationStates.Authorized,
                LastOnlineAtUtc = Utc("2026-08-26T15:45:00Z")
            };

            var created = await service.CreateAsync(request);

            Assert.True(created.Succeeded);
            Assert.Equal("device-01", created.Batch!.EnvironmentProfile?.DeviceAlias);
            Assert.Equal("2.0.6", created.Batch.EnvironmentProfile?.ExecutorVersion);
            Assert.Equal(AcceptanceAuthorizationStates.Authorized, created.Batch.EnvironmentProfile?.AuthorizationState);
            var state = await File.ReadAllTextAsync(Path.Combine(store.RootDirectory, "acceptance-batches", "state.json"));
            Assert.DoesNotContain("AUTH-secret-value", state, StringComparison.Ordinal);
            Assert.DoesNotContain("device_id", state, StringComparison.OrdinalIgnoreCase);

            var partial = await service.CreateAsync(ValidCreateRequest() with { ExecutorVersion = null });
            Assert.False(partial.Succeeded);
            Assert.Equal("ACCEPTANCE_BATCH_INPUT_INVALID", partial.ErrorCode);

            var legacyVersion = await service.CreateAsync(ValidCreateRequest() with { ExecutorVersion = "2.0.3" });
            Assert.False(legacyVersion.Succeeded);
            Assert.Equal("ACCEPTANCE_BATCH_INPUT_INVALID", legacyVersion.ErrorCode);

            var unsupportedRevit = await service.CreateAsync(ValidCreateRequest() with { RevitVersion = "2020" });
            Assert.False(unsupportedRevit.Succeeded);
            Assert.Equal("ACCEPTANCE_BATCH_INPUT_INVALID", unsupportedRevit.ErrorCode);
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
    public async Task Authenticated_browser_track_rejects_legacy_stateless_run_even_when_terminal_and_verified()
    {
        await WithServiceAsync(async (service, _, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var run = VerifiedRun("executor-stateless-run", BlackboxScenarioIds.ExecutorReadOnly, BlackboxRunState.PASSED);
            runs.Add(run);

            var result = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.Executor,
                new AcceptanceTrackUpdateRequest { RunId = run.RunId });

            Assert.False(result.Succeeded);
            Assert.Equal("ACCEPTANCE_AUTHENTICATED_BROWSER_EVIDENCE_REQUIRED", result.ErrorCode);
            var track = (await service.GetAsync(batch.BatchId))!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.Executor);
            Assert.Equal(AcceptanceTrackStatuses.NotLinked, track.Status);
            Assert.Null(track.RunId);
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
                AcceptanceTrackIds.CleanInstallEnrollment,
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
    public async Task Ai_session_pass_requires_fixed_redacted_summary_and_round_trips()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var missing = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.AiSession,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Passed));

            Assert.False(missing.Succeeded);
            Assert.Equal("ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING", missing.ErrorCode);

            var accepted = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.AiSession,
                ValidPassedAiSessionUpdate());

            Assert.True(accepted.Succeeded);
            var summary = accepted.Batch!.Tracks.Single(track =>
                track.TrackId == AcceptanceTrackIds.AiSession).AiSessionSummary;
            Assert.NotNull(summary);
            Assert.Equal(200, summary.HttpStatus);
            Assert.Equal("text/event-stream", summary.ContentType);
            Assert.Equal(2, summary.TextEventCount);
            Assert.Equal(1_250, summary.FirstBusinessEventMs);
            Assert.Equal("done", summary.TerminalEvent);
            Assert.Equal(4_800, summary.TerminalEventMs);
            Assert.Equal(0, summary.ToolEventCount);
            Assert.Equal(0, summary.RetryEventCount);
            Assert.True(summary.ConversationPersisted);
            Assert.True(summary.ProviderOrKeyInputNotRequired);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var reloaded = await restarted.GetAsync(batch.BatchId);
            Assert.NotNull(reloaded!.Tracks.Single(track =>
                track.TrackId == AcceptanceTrackIds.AiSession).AiSessionSummary);
        });
    }

    [Fact]
    public async Task Ai_session_pass_rejects_every_failed_sse_or_conversation_gate()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var invalid = new[]
            {
                (PassingAiSessionSummary(httpStatus: 201), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(contentType: "application/json"), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(textEventCount: 0), "ACCEPTANCE_AI_SESSION_SUMMARY_INVALID"),
                (PassingAiSessionSummary(firstBusinessEventMs: 30_001, terminalEventMs: 35_000), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(terminalEvent: "error"), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(terminalEventMs: 120_001), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(firstBusinessEventMs: 5_000, terminalEventMs: 4_999), "ACCEPTANCE_AI_SESSION_SUMMARY_INVALID"),
                (PassingAiSessionSummary(toolEventCount: 1), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(retryEventCount: 1), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(conversationPersisted: false), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING"),
                (PassingAiSessionSummary(providerOrKeyInputNotRequired: false), "ACCEPTANCE_AI_SESSION_SUMMARY_NOT_PASSING")
            };

            foreach (var (summary, expectedError) in invalid)
            {
                var rejected = await service.UpdateTrackAsync(
                    batch.BatchId,
                    AcceptanceTrackIds.AiSession,
                    ValidManualUpdate(AcceptanceManualTrackStatuses.Passed) with
                    {
                        AiSessionSummary = summary
                    });
                Assert.False(rejected.Succeeded);
                Assert.Equal(expectedError, rejected.ErrorCode);
            }
        });
    }

    [Fact]
    public async Task Ai_session_summary_is_rejected_by_other_manual_and_automated_tracks()
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var manual = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Passed) with
                {
                    AiSessionSummary = PassingAiSessionSummary()
                });
            var automated = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.Foundation,
                new AcceptanceTrackUpdateRequest
                {
                    RunId = "foundation-run",
                    AiSessionSummary = PassingAiSessionSummary()
                });

            Assert.Equal("ACCEPTANCE_AI_SESSION_SUMMARY_NOT_ALLOWED", manual.ErrorCode);
            Assert.Equal("ACCEPTANCE_AUTOMATED_TRACK_INPUT_INVALID", automated.ErrorCode);
        });
    }

    [Fact]
    public async Task Invalid_persisted_ai_session_summary_fails_closed_without_rewrite()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            Assert.True((await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.AiSession,
                ValidPassedAiSessionUpdate())).Succeeded);
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var aiTrack = root["batches"]![0]!["tracks"]!.AsArray().Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.AiSession)!;
            aiTrack["ai_session_summary"]!["terminal_event"] = "error";
            var tampered = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, tampered);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());
            Assert.Equal(tampered, await File.ReadAllTextAsync(statePath));
        });
    }

    [Fact]
    public async Task Existing_v2_ai_session_pass_without_summary_remains_readable()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            Assert.True((await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.AiSession,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Inconclusive))).Succeeded);
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var aiTrack = root["batches"]![0]!["tracks"]!.AsArray().Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.AiSession)!;
            aiTrack["status"] = AcceptanceManualTrackStatuses.Passed;
            aiTrack.AsObject().Remove("ai_session_summary");
            await File.WriteAllTextAsync(
                statePath,
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var reloaded = await restarted.GetAsync(batch.BatchId);
            var track = reloaded!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.AiSession);
            Assert.Equal(AcceptanceManualTrackStatuses.Passed, track.Status);
            Assert.Null(track.AiSessionSummary);
        });
    }

    [Fact]
    public async Task Existing_v2_ai_session_summary_without_provider_check_remains_readable_without_rewrite()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            Assert.True((await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.AiSession,
                ValidPassedAiSessionUpdate())).Succeeded);
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var aiTrack = root["batches"]![0]!["tracks"]!.AsArray().Single(track =>
                track!["track_id"]!.GetValue<string>() == AcceptanceTrackIds.AiSession)!;
            aiTrack["ai_session_summary"]!.AsObject().Remove("provider_or_key_input_not_required");
            var historical = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, historical);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var reloaded = await restarted.GetAsync(batch.BatchId);
            var summary = reloaded!.Tracks.Single(item => item.TrackId == AcceptanceTrackIds.AiSession).AiSessionSummary;

            Assert.NotNull(summary);
            Assert.Null(summary.ProviderOrKeyInputNotRequired);
            Assert.Equal(historical, await File.ReadAllTextAsync(statePath));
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
                AcceptanceTrackIds.CleanInstallEnrollment,
                ValidManualUpdate(AcceptanceManualTrackStatuses.Inconclusive) with
                {
                    AttributionCategory = "ARBITRARY_PLUGIN"
                });
            var rawReference = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CleanInstallEnrollment,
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
    public async Task Protected_automated_tracks_require_browser_evidence_and_keep_batch_incomplete_after_other_tracks_pass()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            foreach (var (trackId, scenarioId) in AcceptanceTrackIds.AutomatedScenarioIds)
            {
                var runId = trackId + "-run";
                runs.Add(VerifiedRun(runId, scenarioId, BlackboxRunState.PASSED));
                var linked = await service.UpdateTrackAsync(
                    batch.BatchId,
                    trackId,
                    new AcceptanceTrackUpdateRequest { RunId = runId });
                if (BlackboxCaseCatalog.FindScenario(scenarioId)?.RequiresAuthenticatedBrowserSession == true)
                {
                    Assert.False(linked.Succeeded);
                    Assert.Equal("ACCEPTANCE_AUTHENTICATED_BROWSER_EVIDENCE_REQUIRED", linked.ErrorCode);
                }
                else
                {
                    Assert.True(linked.Succeeded);
                }
            }

            foreach (var trackId in AcceptanceTrackIds.Manual)
            {
                Assert.True((await service.UpdateTrackAsync(
                    batch.BatchId,
                    trackId,
                    trackId == AcceptanceTrackIds.AiSession
                        ? ValidPassedAiSessionUpdate()
                        : ValidManualUpdate(AcceptanceManualTrackStatuses.Passed))).Succeeded);
            }

            var completed = await service.GetAsync(batch.BatchId);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, completed?.Status);
            Assert.All(
                completed!.Tracks.Where(track =>
                    track.Kind == AcceptanceTrackKinds.Automated &&
                    BlackboxCaseCatalog.FindScenario(track.ScenarioId)?.RequiresAuthenticatedBrowserSession == true),
                track => Assert.Equal(AcceptanceTrackStatuses.NotLinked, track.Status));

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, (await restarted.GetAsync(batch.BatchId))?.Status);
        });
    }

    [Theory]
    [InlineData(AcceptanceManualTrackStatuses.NotAuthorized)]
    [InlineData(AcceptanceManualTrackStatuses.DeferredByDesign)]
    [InlineData(AcceptanceManualTrackStatuses.Inconclusive)]
    public async Task Non_terminal_manual_review_statuses_keep_batch_incomplete(string status)
    {
        await WithServiceAsync(async (service, _, _, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var updated = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(status));

            Assert.True(updated.Succeeded);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, updated.Batch?.Status);
        });
    }

    [Fact]
    public async Task Not_applicable_and_risk_accepted_are_track_scoped_and_risk_reference_is_fingerprinted_while_browser_tracks_remain_incomplete()
    {
        await WithServiceAsync(async (service, store, runs, _) =>
        {
            var batch = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var invalidNotApplicable = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.NotApplicable));
            var invalidRisk = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.CommandOracle,
                ValidManualUpdate(AcceptanceManualTrackStatuses.RiskAccepted) with
                {
                    RiskAuthorizationReference = "direct-risk-approval-secret"
                });
            var missingRiskReference = await service.UpdateTrackAsync(
                batch.BatchId,
                AcceptanceTrackIds.UpdateE2E,
                ValidManualUpdate(AcceptanceManualTrackStatuses.RiskAccepted));

            Assert.Equal("ACCEPTANCE_MANUAL_STATUS_NOT_ALLOWED", invalidNotApplicable.ErrorCode);
            Assert.Equal("ACCEPTANCE_MANUAL_STATUS_NOT_ALLOWED", invalidRisk.ErrorCode);
            Assert.Equal("ACCEPTANCE_MANUAL_STATUS_NOT_ALLOWED", missingRiskReference.ErrorCode);

            foreach (var (trackId, scenarioId) in AcceptanceTrackIds.AutomatedScenarioIds)
            {
                var runId = trackId + "-exception-run";
                runs.Add(VerifiedRun(runId, scenarioId, BlackboxRunState.PASSED));
                var linked = await service.UpdateTrackAsync(
                    batch.BatchId,
                    trackId,
                    new AcceptanceTrackUpdateRequest { RunId = runId });
                if (BlackboxCaseCatalog.FindScenario(scenarioId)?.RequiresAuthenticatedBrowserSession == true)
                {
                    Assert.False(linked.Succeeded);
                    Assert.Equal("ACCEPTANCE_AUTHENTICATED_BROWSER_EVIDENCE_REQUIRED", linked.ErrorCode);
                }
                else
                {
                    Assert.True(linked.Succeeded);
                }
            }

            foreach (var trackId in AcceptanceTrackIds.Manual)
            {
                var update = trackId switch
                {
                    AcceptanceTrackIds.LegacyBootstrap => ValidManualUpdate(AcceptanceManualTrackStatuses.NotApplicable),
                    AcceptanceTrackIds.UpdateE2E => ValidManualUpdate(AcceptanceManualTrackStatuses.RiskAccepted) with
                    {
                        RiskAuthorizationReference = "direct-risk-approval-secret"
                    },
                    AcceptanceTrackIds.AiSession => ValidPassedAiSessionUpdate(),
                    _ => ValidManualUpdate(AcceptanceManualTrackStatuses.Passed)
                };
                Assert.True((await service.UpdateTrackAsync(batch.BatchId, trackId, update)).Succeeded);
            }

            var completed = await service.GetAsync(batch.BatchId);
            Assert.Equal(AcceptanceBatchStatuses.Incomplete, completed?.Status);
            Assert.True(completed?.HasExceptions);
            var riskTrack = completed!.Tracks.Single(track => track.TrackId == AcceptanceTrackIds.UpdateE2E);
            Assert.Matches("[a-f0-9]{16}", riskTrack.RiskAuthorizationReferenceFingerprint!);
            var persisted = await File.ReadAllTextAsync(Path.Combine(
                store.RootDirectory,
                "acceptance-batches",
                "state.json"));
            Assert.DoesNotContain("direct-risk-approval-secret", persisted, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Legacy_v1_batch_is_loaded_with_original_tracks_and_rejected_for_update()
    {
        await WithServiceAsync(async (service, store, runs, clock) =>
        {
            var created = (await service.CreateAsync(ValidCreateRequest())).Batch!;
            var statePath = Path.Combine(store.RootDirectory, "acceptance-batches", "state.json");
            var root = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!.AsObject();
            var batch = root["batches"]!.AsArray().Single()!.AsObject();
            batch["schema_version"] = AcceptanceContract.LegacySchemaVersion;
            batch["contract_id"] = AcceptanceContract.LegacyId;
            var tracks = batch["tracks"]!.AsArray();
            for (var index = tracks.Count - 1; index >= 0; index--)
            {
                var id = tracks[index]!["track_id"]!.GetValue<string>();
                if (!AcceptanceTrackIds.LegacyAll.Contains(id, StringComparer.Ordinal))
                    tracks.RemoveAt(index);
            }
            foreach (var track in tracks)
            {
                var item = track!.AsObject();
                var id = item["track_id"]!.GetValue<string>();
                if (AcceptanceTrackIds.LegacyAutomatedScenarioIds.TryGetValue(id, out var scenarioId))
                    item["scenario_id"] = scenarioId;
            }
            tracks.Insert(4, new JsonObject
            {
                ["track_id"] = AcceptanceTrackIds.LegacyClientRevit,
                ["kind"] = AcceptanceTrackKinds.Manual,
                ["status"] = AcceptanceTrackStatuses.NotReviewed,
                ["requirement_ids"] = new JsonArray()
            });
            tracks.Insert(tracks.Count - 1, new JsonObject
            {
                ["track_id"] = AcceptanceTrackIds.MultiDevice,
                ["kind"] = AcceptanceTrackKinds.Manual,
                ["status"] = AcceptanceTrackStatuses.NotReviewed,
                ["requirement_ids"] = new JsonArray()
            });
            var legacyJson = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(statePath, legacyJson);

            var restarted = new AcceptanceBatchService(store, runs, clock);
            await restarted.InitializeAsync();
            var legacy = await restarted.GetAsync(created.BatchId);

            Assert.True(legacy?.Legacy);
            Assert.True(legacy?.ReadOnly);
            Assert.Equal(AcceptanceContract.LegacyId, legacy?.ContractId);
            Assert.Equal(AcceptanceTrackIds.LegacyAll, legacy?.Tracks.Select(track => track.TrackId));
            var rejected = await restarted.UpdateTrackAsync(
                created.BatchId,
                AcceptanceTrackIds.Foundation,
                new AcceptanceTrackUpdateRequest { RunId = "legacy-run" });
            Assert.Equal("ACCEPTANCE_BATCH_READ_ONLY", rejected.ErrorCode);
            Assert.Equal(legacyJson, await File.ReadAllTextAsync(statePath));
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
        Utc("2026-08-26T17:00:00Z"))
    {
        RevitVersion = AcceptanceContract.CurrentRevitVersion,
        ExecutorVersion = AcceptanceContract.CurrentExecutorVersion,
        AuthorizationState = AcceptanceAuthorizationStates.Authorized,
        LastOnlineAtUtc = Utc("2026-08-26T15:45:00Z")
    };

    private static IReadOnlyList<string> CommonManualStatuses { get; } =
    [
        AcceptanceManualTrackStatuses.Passed,
        AcceptanceManualTrackStatuses.Failed,
        AcceptanceManualTrackStatuses.Blocked,
        AcceptanceManualTrackStatuses.Inconclusive,
        AcceptanceManualTrackStatuses.NotAuthorized,
        AcceptanceManualTrackStatuses.DeferredByDesign
    ];

    private static AcceptanceTrackUpdateRequest ValidManualUpdate(string status) => new()
    {
        Status = status,
        ReviewerAlias = "reviewer-01",
        EvidenceReference = "controlled-evidence:oracle-001",
        ObservedAtUtc = Utc("2026-08-26T16:00:00Z")
    };

    private static AcceptanceTrackUpdateRequest ValidPassedAiSessionUpdate() =>
        ValidManualUpdate(AcceptanceManualTrackStatuses.Passed) with
        {
            AiSessionSummary = PassingAiSessionSummary()
        };

    private static AcceptanceAiSessionSummary PassingAiSessionSummary(
        int httpStatus = 200,
        string contentType = "text/event-stream",
        int textEventCount = 2,
        long firstBusinessEventMs = 1_250,
        string terminalEvent = "done",
        long terminalEventMs = 4_800,
        int toolEventCount = 0,
        int retryEventCount = 0,
        bool conversationPersisted = true,
        bool providerOrKeyInputNotRequired = true) => new()
    {
        HttpStatus = httpStatus,
        ContentType = contentType,
        TextEventCount = textEventCount,
        FirstBusinessEventMs = firstBusinessEventMs,
        TerminalEvent = terminalEvent,
        TerminalEventMs = terminalEventMs,
        ToolEventCount = toolEventCount,
        RetryEventCount = retryEventCount,
        ConversationPersisted = conversationPersisted,
        ProviderOrKeyInputNotRequired = providerOrKeyInputNotRequired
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
            ExpectedExecutorVersion = "2.0.6"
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
