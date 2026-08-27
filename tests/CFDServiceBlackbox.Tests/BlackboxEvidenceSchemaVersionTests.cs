using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxEvidenceSchemaVersionTests
{
    [Fact]
    public async Task New_evidence_writes_current_schema_on_result_each_event_and_marker()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var run = NewTerminalRun();
            await store.CreateRunAsync(run);
            Assert.True((await store.CommitFinalAsync(
                run,
                new BlackboxRunEvent(run.EndedAtUtc!.Value, "run.completed", State: run.State))).Committed);
            var directory = RunDirectory(store, run.RunId);

            using (var result = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "result.json"))))
            {
                Assert.Equal(PersistenceSchema.CurrentVersion, result.RootElement.GetProperty("schema_version").GetInt32());
                var provenance = result.RootElement.GetProperty("provenance");
                Assert.Equal(BlackboxScenarioIds.ContractId, provenance.GetProperty("contract_id").GetString());
                Assert.Equal("20b44ad7d7137f224e98cd9cc43728c060208efe", provenance.GetProperty("executor_source_commit").GetString());
                Assert.Equal("dfa99de9395b866fb80c9384aa7dbde380433830", provenance.GetProperty("release_commit").GetString());
            }
            foreach (var line in await File.ReadAllLinesAsync(Path.Combine(directory, "events.jsonl")))
            {
                using var runEvent = JsonDocument.Parse(line);
                Assert.Equal(PersistenceSchema.CurrentVersion, runEvent.RootElement.GetProperty("schema_version").GetInt32());
            }
            using (var marker = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "final.commit"))))
                Assert.Equal(PersistenceSchema.CurrentVersion, marker.RootElement.GetProperty("schema_version").GetInt32());
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Legacy_v1_golden_evidence_keeps_missing_current_provenance_explicitly_unknown_without_rewrite()
    {
        var root = NewTempRoot();
        try
        {
            var runId = Guid.NewGuid().ToString("D");
            var directory = Path.Combine(root, "runtime", "blackbox-runs", "runs", runId);
            Directory.CreateDirectory(directory);
            const string commitId = "legacy-commit";
            var result = $$"""
                {"schema_version":1,"run_id":"{{runId}}","scenario_id":"service.blackbox.foundation.v1","state":"PASSED","started_at_utc":"2026-08-20T00:00:00Z","ended_at_utc":"2026-08-20T00:00:01Z","duration_ms":1000,"observed_code":"LEGACY_GOLDEN_PASS","provenance":{"run_origin":"MANUAL","scenario_contract_id":"service.blackbox.foundation.v1","runner_version":"1.0.0","expected_revit_version":"2019","expected_executor_version":"2.0.3"},"final_commit_id":"{{commitId}}"}
                """;
            var events = $$"""
                {"timestamp_utc":"2026-08-20T00:00:01Z","type":"run.completed","state":"PASSED","code":"LEGACY_GOLDEN_PASS","final_commit_id":"{{commitId}}"}

                """;
            var resultPath = Path.Combine(directory, "result.json");
            var eventsPath = Path.Combine(directory, "events.jsonl");
            var markerPath = Path.Combine(directory, "final.commit");
            await File.WriteAllTextAsync(resultPath, result, new UTF8Encoding(false));
            await File.WriteAllTextAsync(eventsPath, events, new UTF8Encoding(false));
            var marker = $$"""
                {"id":"{{commitId}}","result_sha256":"{{Sha256(resultPath)}}","events_sha256":"{{Sha256(eventsPath)}}"}
                """;
            await File.WriteAllTextAsync(markerPath, marker, new UTF8Encoding(false));
            var before = await SnapshotFilesAsync(directory);

            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var read = await store.ReadRunAsync(runId);

            Assert.Equal(BlackboxRunState.PASSED, read!.State);
            Assert.Equal(1, read.SchemaVersion);
            Assert.Equal(BlackboxEvidenceIntegrityStates.Verified, read.EvidenceIntegrity);
            Assert.Equal("service.blackbox.foundation.v1", read.Provenance?.ScenarioContractId);
            Assert.Equal("2.0.3", read.Provenance?.ExpectedExecutorVersion);
            Assert.Equal(BlackboxRunProvenance.LegacyUnknownValue, read.Provenance?.ContractId);
            Assert.Equal(BlackboxRunProvenance.LegacyUnknownValue, read.Provenance?.ExecutorSourceCommit);
            Assert.Equal(BlackboxRunProvenance.LegacyUnknownValue, read.Provenance?.ReleaseCommit);
            Assert.Equal(before, await SnapshotFilesAsync(directory));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Theory]
    [InlineData("result.json")]
    [InlineData("events.jsonl")]
    [InlineData("final.commit")]
    public async Task Future_schema_in_any_evidence_file_is_isolated_without_rewrite(string fileName)
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var run = NewTerminalRun();
            await store.CreateRunAsync(run);
            Assert.True((await store.CommitFinalAsync(
                run,
                new BlackboxRunEvent(run.EndedAtUtc!.Value, "run.completed", State: run.State))).Committed);
            var directory = RunDirectory(store, run.RunId);
            await SetFutureSchemaAsync(Path.Combine(directory, fileName), fileName == "events.jsonl");
            if (fileName is "result.json" or "events.jsonl")
                await RewriteCurrentMarkerHashesAsync(directory, run.FinalCommitId!);
            var before = await SnapshotFilesAsync(directory);

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var read = await restarted.ReadRunAsync(run.RunId);
            var history = await restarted.ListRunsAsync();

            Assert.Equal(BlackboxRunState.ERROR, read!.State);
            Assert.Equal("PERSISTENCE_SCHEMA_UNSUPPORTED", read.ObservedCode);
            Assert.Empty(history.Runs);
            Assert.Contains(history.Warnings, warning =>
                warning.RunId == run.RunId && warning.Code == "RUN_PERSISTENCE_SCHEMA_UNSUPPORTED");
            Assert.Equal(before, await SnapshotFilesAsync(directory));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Recovery_does_not_rewrite_future_nonterminal_result()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var run = NewTerminalRun();
            run.State = BlackboxRunState.RUNNING;
            run.EndedAtUtc = null;
            await store.CreateRunAsync(run);
            var directory = RunDirectory(store, run.RunId);
            var resultPath = Path.Combine(directory, "result.json");
            await SetFutureSchemaAsync(resultPath, jsonLines: false);
            var before = await File.ReadAllBytesAsync(resultPath);

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var read = await restarted.ReadRunAsync(run.RunId);

            Assert.Equal("PERSISTENCE_SCHEMA_UNSUPPORTED", read!.ObservedCode);
            Assert.Equal(before, await File.ReadAllBytesAsync(resultPath));
            Assert.False(File.Exists(Path.Combine(directory, "final.commit")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static async Task SetFutureSchemaAsync(string path, bool jsonLines)
    {
        if (jsonLines)
        {
            var rewritten = new List<string>();
            foreach (var line in await File.ReadAllLinesAsync(path))
            {
                var root = JsonNode.Parse(line)!.AsObject();
                root["schema_version"] = PersistenceSchema.CurrentVersion + 1;
                rewritten.Add(root.ToJsonString());
            }
            await File.WriteAllTextAsync(path, string.Join('\n', rewritten) + "\n", new UTF8Encoding(false));
            return;
        }

        var node = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        node["schema_version"] = PersistenceSchema.CurrentVersion + 1;
        await File.WriteAllTextAsync(path, node.ToJsonString(), new UTF8Encoding(false));
    }

    private static async Task RewriteCurrentMarkerHashesAsync(string directory, string commitId)
    {
        var marker = new JsonObject
        {
            ["schema_version"] = PersistenceSchema.CurrentVersion,
            ["id"] = commitId,
            ["result_sha256"] = Sha256(Path.Combine(directory, "result.json")),
            ["events_sha256"] = Sha256(Path.Combine(directory, "events.jsonl"))
        };
        await File.WriteAllTextAsync(
            Path.Combine(directory, "final.commit"),
            marker.ToJsonString(),
            new UTF8Encoding(false));
    }

    private static async Task<string> SnapshotFilesAsync(string directory)
    {
        var result = Convert.ToBase64String(await File.ReadAllBytesAsync(Path.Combine(directory, "result.json")));
        var events = Convert.ToBase64String(await File.ReadAllBytesAsync(Path.Combine(directory, "events.jsonl")));
        var marker = Convert.ToBase64String(await File.ReadAllBytesAsync(Path.Combine(directory, "final.commit")));
        return $"{result}|{events}|{marker}";
    }

    private static BlackboxRunResult NewTerminalRun() => new()
    {
        RunId = Guid.NewGuid().ToString("D"),
        ScenarioId = BlackboxScenarioIds.Foundation,
        State = BlackboxRunState.PASSED,
        StartedAtUtc = DateTimeOffset.Parse("2026-08-26T00:00:00Z"),
        EndedAtUtc = DateTimeOffset.Parse("2026-08-26T00:00:01Z"),
        DurationMs = 1000,
        ObservedCode = "FOUNDATION_ALL_PASSED",
        Provenance = new BlackboxRunProvenance
        {
            ScenarioContractId = BlackboxScenarioIds.Foundation,
            ExpectedRevitVersion = "2019",
            ExpectedExecutorVersion = "2.0.6"
        }
    };

    private static string Sha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string RunDirectory(BlackboxEvidenceStore store, string runId) =>
        Path.Combine(store.RootDirectory, "runs", runId);

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-blackbox-evidence-schema-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
