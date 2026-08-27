using System.Text.Json;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxRecoveryAndDurabilityTests
{
    [Theory]
    [InlineData("after_create")]
    [InlineData("after_event")]
    [InlineData("after_result")]
    public async Task Startup_converges_nonterminal_run_without_transport_request(string crashPoint)
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.PENDING);
            await seed.CreateRunAsync(run);
            if (crashPoint is "after_event" or "after_result")
            {
                await seed.AppendEventAsync(
                    run.RunId,
                    new BlackboxRunEvent(run.StartedAtUtc, "run.started", State: BlackboxRunState.RUNNING));
            }
            if (crashPoint == "after_result")
            {
                run.State = BlackboxRunState.RUNNING;
                await seed.WriteResultAsync(run);
            }

            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("Recovery must not access target."));
            var restarted = new BlackboxEvidenceStore(root);
            var executor = new BlackboxScenarioExecutor(new BlackboxOptions(), restarted, transport);
            await using var manager = new BlackboxRunManager(restarted, executor);
            await manager.InitializeAsync();

            var recovered = await manager.GetAsync(run.RunId);
            Assert.NotNull(recovered);
            Assert.Equal(BlackboxRunState.INTERRUPTED, recovered!.State);
            Assert.Equal("RUN_INTERRUPTED_BY_PROCESS_EXIT", recovered.ObservedCode);
            Assert.Equal(BlackboxEvidenceIntegrityStates.Verified, recovered.EvidenceIntegrity);
            Assert.False(string.IsNullOrWhiteSpace(recovered.FinalCommitId));
            Assert.Empty(transport.Requests);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Startup_quarantines_terminal_result_when_process_stopped_before_final_marker()
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.PENDING);
            await seed.CreateRunAsync(run);
            run.State = BlackboxRunState.PASSED;
            run.EndedAtUtc = run.StartedAtUtc.AddSeconds(1);
            run.FinalCommitId = Guid.NewGuid().ToString("N");
            await seed.WriteResultAsync(run);
            await seed.AppendEventAsync(
                run.RunId,
                new BlackboxRunEvent(
                    run.EndedAtUtc.Value,
                    "run.completed",
                    State: run.State,
                    FinalCommitId: run.FinalCommitId));

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var history = await restarted.ListRunsAsync();
            var read = await restarted.ReadRunAsync(run.RunId);

            Assert.Empty(history.Runs);
            Assert.Contains(history.Warnings, warning =>
                warning.RunId == run.RunId && warning.Code == "RUN_FINAL_EVIDENCE_NOT_COMMITTED");
            Assert.Equal(BlackboxRunState.ERROR, read!.State);
            Assert.Equal("FINAL_EVIDENCE_NOT_COMMITTED", read.ObservedCode);
            Assert.False(File.Exists(Path.Combine(RunDirectory(restarted, run.RunId), "final.commit")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Startup_reports_directory_left_before_result_write_as_incomplete()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var runId = Guid.NewGuid().ToString("D");
            Directory.CreateDirectory(RunDirectory(store, runId));

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var history = await restarted.ListRunsAsync();

            Assert.Empty(history.Runs);
            Assert.Contains(history.Warnings, warning =>
                warning.RunId == runId && warning.Code == "RUN_EVIDENCE_INCOMPLETE");
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Recovery_discards_only_trailing_jsonl_half_line_before_commit()
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.RUNNING);
            await seed.CreateRunAsync(run);
            await seed.AppendEventAsync(run.RunId, new BlackboxRunEvent(run.StartedAtUtc, "run.started", State: run.State));
            var eventsPath = Path.Combine(RunDirectory(seed, run.RunId), "events.jsonl");
            await File.AppendAllTextAsync(eventsPath, "{\"timestamp_utc\":\"partial");

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var recovered = await restarted.ReadRunAsync(run.RunId);
            var lines = await File.ReadAllLinesAsync(eventsPath);

            Assert.Equal(BlackboxRunState.INTERRUPTED, recovered!.State);
            Assert.DoesNotContain(lines, line => line.Contains("partial", StringComparison.Ordinal));
            Assert.All(lines.Where(line => !string.IsNullOrWhiteSpace(line)), line =>
            {
                using var _ = JsonDocument.Parse(line);
            });
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Truncated_result_is_isolated_and_never_reconstructed()
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.RUNNING);
            await seed.CreateRunAsync(run);
            var resultPath = Path.Combine(RunDirectory(seed, run.RunId), "result.json");
            await File.WriteAllTextAsync(resultPath, "{\"run_id\":");
            var before = await File.ReadAllBytesAsync(resultPath);

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var history = await restarted.ListRunsAsync();

            Assert.Empty(history.Runs);
            Assert.Contains(history.Warnings, warning => warning.RunId == run.RunId);
            Assert.Equal(before, await File.ReadAllBytesAsync(resultPath));
            Assert.False(File.Exists(Path.Combine(RunDirectory(restarted, run.RunId), "final.commit")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Malformed_nonfinal_jsonl_record_stops_recovery_fail_closed()
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.RUNNING);
            await seed.CreateRunAsync(run);
            var eventsPath = Path.Combine(RunDirectory(seed, run.RunId), "events.jsonl");
            await File.WriteAllTextAsync(
                eventsPath,
                "{not-json}\n{\"timestamp_utc\":\"2026-08-26T00:00:00Z\",\"type\":\"run.started\"}\n");

            var restarted = new BlackboxEvidenceStore(root);
            await Assert.ThrowsAsync<InvalidDataException>(() => restarted.InitializeAsync());

            Assert.False(File.Exists(Path.Combine(RunDirectory(restarted, run.RunId), "final.commit")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Recovery_clamps_end_time_when_wall_clock_is_before_start()
    {
        var root = NewTempRoot();
        try
        {
            var seed = new BlackboxEvidenceStore(root);
            await seed.InitializeAsync();
            var run = NewRun(BlackboxRunState.RUNNING);
            run.StartedAtUtc = DateTimeOffset.UtcNow.AddDays(1);
            await seed.CreateRunAsync(run);

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var recovered = await restarted.ReadRunAsync(run.RunId);

            Assert.Equal(run.StartedAtUtc, recovered!.EndedAtUtc);
            Assert.Equal(0, recovered.DurationMs);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Theory]
    [InlineData("disk_full")]
    [InlineData("permission_denied")]
    public async Task Final_marker_write_failure_never_creates_committed_pass(string fault)
    {
        var root = NewTempRoot();
        try
        {
            var writer = new FinalMarkerFaultWriter(fault);
            var store = new BlackboxEvidenceStore(root, "runtime/blackbox-runs", writer);
            await store.InitializeAsync();
            var run = NewRun(BlackboxRunState.PASSED);
            run.EndedAtUtc = run.StartedAtUtc.AddSeconds(1);
            await store.CreateRunAsync(run);

            var commit = await store.CommitFinalAsync(
                run,
                new BlackboxRunEvent(run.EndedAtUtc.Value, "run.completed", State: run.State));

            Assert.False(commit.Committed);
            Assert.Equal(fault == "disk_full" ? nameof(IOException) : nameof(UnauthorizedAccessException), commit.FailureReason);
            Assert.False(File.Exists(Path.Combine(RunDirectory(store, run.RunId), "final.commit")));

            var restarted = new BlackboxEvidenceStore(root);
            await restarted.InitializeAsync();
            var history = await restarted.ListRunsAsync();
            Assert.Empty(history.Runs);
            Assert.Contains(history.Warnings, warning => warning.RunId == run.RunId);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BlackboxRunResult NewRun(BlackboxRunState state) => new()
    {
        RunId = Guid.NewGuid().ToString("D"),
        ScenarioId = BlackboxScenarioIds.Foundation,
        State = state,
        StartedAtUtc = DateTimeOffset.UtcNow
    };

    private static string RunDirectory(BlackboxEvidenceStore store, string runId) =>
        Path.Combine(store.RootDirectory, "runs", runId);

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-blackbox-recovery-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }

    private sealed class FinalMarkerFaultWriter(string fault) : IDurableEvidenceFileWriter
    {
        private readonly DurableEvidenceFileWriter _inner = new();

        public Task WriteAtomicAsync(string destination, string content, CancellationToken cancellationToken)
        {
            if (destination.EndsWith("final.commit", StringComparison.OrdinalIgnoreCase))
                throw fault == "disk_full"
                    ? new IOException("Simulated disk full.")
                    : new UnauthorizedAccessException("Simulated permission denial.");
            return _inner.WriteAtomicAsync(destination, content, cancellationToken);
        }

        public Task WriteAtomicBytesAsync(string destination, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            if (destination.EndsWith("final.commit", StringComparison.OrdinalIgnoreCase))
                throw fault == "disk_full"
                    ? new IOException("Simulated disk full.")
                    : new UnauthorizedAccessException("Simulated permission denial.");
            return _inner.WriteAtomicBytesAsync(destination, content, cancellationToken);
        }

        public Task AppendJsonLineAtomicAsync(string destination, string jsonLine, CancellationToken cancellationToken) =>
            _inner.AppendJsonLineAtomicAsync(destination, jsonLine, cancellationToken);
    }
}
