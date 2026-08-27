using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Xunit.Abstractions;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxHistoryTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions IndentedJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly JsonSerializerOptions CompactJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task History_cursor_is_stable_and_bound_to_scenario_time_and_terminal_state_filters()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var anchor = DateTimeOffset.Parse("2026-08-26T04:00:00Z");
            await CommitAsync(store, "run-a", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED, anchor);
            await CommitAsync(store, "run-b", BlackboxScenarioIds.Foundation, BlackboxRunState.FAILED, anchor);
            await CommitAsync(store, "run-c", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED, anchor.AddMinutes(-1));
            await CommitAsync(store, "run-d", BlackboxScenarioIds.ExecutorReadOnly, BlackboxRunState.PASSED, anchor.AddMinutes(-2));
            await CommitAsync(store, "run-e", BlackboxScenarioIds.Foundation, BlackboxRunState.BLOCKED, anchor.AddMinutes(-3));

            var query = new BlackboxHistoryQuery(
                BlackboxScenarioIds.Foundation,
                anchor.AddMinutes(-2),
                anchor,
                [BlackboxRunState.PASSED, BlackboxRunState.FAILED],
                PageSize: 2);
            var first = await store.ListRunsAsync(query);
            var repeated = await store.ListRunsAsync(query);

            Assert.Equal(["run-b", "run-a"], first.Runs.Select(run => run.RunId).ToArray());
            Assert.Equal(first.Runs.Select(run => run.RunId), repeated.Runs.Select(run => run.RunId));
            Assert.True(first.HasMore);
            Assert.False(string.IsNullOrWhiteSpace(first.NextCursor));

            await CommitAsync(store, "run-z", BlackboxScenarioIds.Foundation, BlackboxRunState.PASSED, anchor);
            var second = await store.ListRunsAsync(query with { Cursor = first.NextCursor });
            Assert.Equal(["run-c"], second.Runs.Select(run => run.RunId).ToArray());
            Assert.False(second.HasMore);
            Assert.Null(second.NextCursor);
            Assert.Empty(first.Runs.Select(run => run.RunId).Intersect(second.Runs.Select(run => run.RunId)));

            await Assert.ThrowsAsync<ArgumentException>(() => store.ListRunsAsync(
                query with { ScenarioId = BlackboxScenarioIds.ExecutorReadOnly, Cursor = first.NextCursor }));
            await Assert.ThrowsAsync<ArgumentException>(() => store.ListRunsAsync(
                query with { TerminalStates = [BlackboxRunState.RUNNING], Cursor = null }));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Corrupt_derived_index_falls_back_to_evidence_and_does_not_modify_evidence()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            await CommitAsync(
                store,
                "run-index-recovery",
                BlackboxScenarioIds.Foundation,
                BlackboxRunState.PASSED,
                DateTimeOffset.Parse("2026-08-26T04:00:00Z"));
            var runDirectory = Path.Combine(store.RootDirectory, "runs", "run-index-recovery");
            var evidenceBefore = Directory.EnumerateFiles(runDirectory)
                .ToDictionary(path => Path.GetFileName(path)!, File.ReadAllBytes, StringComparer.Ordinal);

            var indexPath = Path.Combine(store.RootDirectory, "history-index.v1.json");
            await File.WriteAllTextAsync(indexPath, "{broken-index");

            var history = await store.ListRunsAsync(new BlackboxHistoryQuery(PageSize: 10));

            Assert.Equal("run-index-recovery", Assert.Single(history.Runs).RunId);
            Assert.Contains(history.Warnings, warning => warning.Code == "HISTORY_INDEX_REBUILT");
            using (JsonDocument.Parse(await File.ReadAllTextAsync(indexPath))) { }
            foreach (var evidence in evidenceBefore)
                Assert.Equal(evidence.Value, await File.ReadAllBytesAsync(Path.Combine(runDirectory, evidence.Key!)));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Terminal_runs_release_store_locks_and_manager_handles()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var store = new BlackboxEvidenceStore(root);
            var executor = new BlackboxScenarioExecutor(
                options,
                store,
                new FakeBlackboxTransport(_ => throw new InvalidOperationException("target request not expected")));
            await using var manager = new BlackboxRunManager(store, executor, options);

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.True(terminal.State.IsTerminal());
            Assert.Equal(0, manager.TrackedRunCount);
            Assert.Equal(0, store.RunLockCount);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Http_query_parser_accepts_documented_filters_and_rejects_nonterminal_states()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(
            "?scenario_id=service.blackbox.foundation.v3&started_from_utc=2026-08-26T00%3A00%3A00Z" +
            "&started_to_utc=2026-08-27T00%3A00%3A00Z&state=passed,failed&page_size=25");

        Assert.True(BlackboxHistoryQueryParser.TryParse(context.Request.Query, out var parsed, out var error), error);
        Assert.Equal(BlackboxScenarioIds.Foundation, parsed.ScenarioId);
        Assert.Equal(25, parsed.PageSize);
        Assert.Equal([BlackboxRunState.PASSED, BlackboxRunState.FAILED], parsed.TerminalStates);

        context.Request.QueryString = new QueryString("?state=running");
        Assert.False(BlackboxHistoryQueryParser.TryParse(context.Request.Query, out _, out error));
        Assert.Contains("terminal", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task History_capacity_benchmark_is_opt_in_and_repeatable()
    {
        var rawSizes = Environment.GetEnvironmentVariable("CFD_HISTORY_CAPACITY_SIZES");
        if (string.IsNullOrWhiteSpace(rawSizes)) return;

        var sizes = rawSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToArray();
        Assert.All(sizes, size => Assert.Contains(size, new[] { 1_000, 10_000 }));

        foreach (var size in sizes)
        {
            var root = NewTempRoot();
            try
            {
                var runtimeRoot = Path.Combine(root, "runtime", "blackbox-runs");
                var setup = Stopwatch.StartNew();
                CreateCapacityEvidence(runtimeRoot, size);
                setup.Stop();

                var store = new BlackboxEvidenceStore(root);
                var rebuild = Stopwatch.StartNew();
                await store.InitializeAsync();
                rebuild.Stop();

                var page = Stopwatch.StartNew();
                var history = await store.ListRunsAsync(new BlackboxHistoryQuery(
                    TerminalStates: [BlackboxRunState.PASSED],
                    PageSize: 100));
                page.Stop();

                Assert.Equal(100, history.Runs.Count);
                Assert.True(history.HasMore);
                Assert.NotNull(history.NextCursor);
                Assert.Empty(history.Warnings);
                output.WriteLine(
                    "runs={0}; setup_ms={1}; rebuild_ms={2}; first_page_ms={3}; index_bytes={4}",
                    size,
                    setup.ElapsedMilliseconds,
                    rebuild.ElapsedMilliseconds,
                    page.ElapsedMilliseconds,
                    new FileInfo(Path.Combine(store.RootDirectory, "history-index.v1.json")).Length);
            }
            finally
            {
                TryDelete(root);
            }
        }
    }

    private static async Task CommitAsync(
        BlackboxEvidenceStore store,
        string runId,
        string scenarioId,
        BlackboxRunState state,
        DateTimeOffset startedAt)
    {
        var run = new BlackboxRunResult
        {
            RunId = runId,
            ScenarioId = scenarioId,
            State = state,
            StartedAtUtc = startedAt,
            EndedAtUtc = startedAt.AddSeconds(1),
            ObservedCode = "TEST_TERMINAL"
        };
        await store.CreateRunAsync(run);
        Assert.True((await store.CommitFinalAsync(
            run,
            new BlackboxRunEvent(run.EndedAtUtc.Value, "run.completed", State: state, Code: run.ObservedCode))).Committed);
    }

    private static void CreateCapacityEvidence(string runtimeRoot, int count)
    {
        var runsRoot = Path.Combine(runtimeRoot, "runs");
        Directory.CreateDirectory(runsRoot);
        var anchor = DateTimeOffset.Parse("2026-08-26T04:00:00Z");
        for (var index = 0; index < count; index++)
        {
            var runId = $"capacity-{index:D5}";
            var commitId = $"commit-{index:D5}";
            var runDirectory = Path.Combine(runsRoot, runId);
            Directory.CreateDirectory(runDirectory);
            var run = new BlackboxRunResult
            {
                SchemaVersion = 1,
                RunId = runId,
                ScenarioId = index % 2 == 0 ? BlackboxScenarioIds.Foundation : BlackboxScenarioIds.ExecutorReadOnly,
                State = BlackboxRunState.PASSED,
                StartedAtUtc = anchor.AddSeconds(-index),
                EndedAtUtc = anchor.AddSeconds(-index + 1),
                FinalCommitId = commitId,
                ObservedCode = "CAPACITY_FIXTURE"
            };
            var resultPath = Path.Combine(runDirectory, "result.json");
            var eventsPath = Path.Combine(runDirectory, "events.jsonl");
            File.WriteAllText(resultPath, JsonSerializer.Serialize(run, IndentedJson));
            File.WriteAllText(
                eventsPath,
                JsonSerializer.Serialize(
                    new BlackboxRunEvent(
                        run.EndedAtUtc.Value,
                        "run.completed",
                        State: run.State,
                        Code: run.ObservedCode,
                        FinalCommitId: commitId),
                    CompactJson) + "\n");
            var marker = new
            {
                schema_version = 1,
                id = commitId,
                result_sha256 = Sha256(resultPath),
                events_sha256 = Sha256(eventsPath)
            };
            File.WriteAllText(Path.Combine(runDirectory, "final.commit"), JsonSerializer.Serialize(marker, IndentedJson));
        }
    }

    private static string Sha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-service-blackbox-history-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
