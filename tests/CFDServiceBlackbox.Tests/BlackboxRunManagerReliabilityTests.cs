using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Security;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxRunManagerReliabilityTests
{
    [Fact]
    public async Task Initialize_failure_does_not_poison_future_retry()
    {
        var evidence = new FlakyEvidenceStore();
        var options = new BlackboxOptions();
        options.Normalize();
        var executor = new BlackboxScenarioExecutor(options, evidence, new FakeBlackboxTransport(_ => TestResponses.Html(200)));
        await using var manager = new BlackboxRunManager(evidence, executor, options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.InitializeAsync());
        await manager.InitializeAsync();

        Assert.Equal(2, evidence.InitializeCount);
    }

    [Fact]
    public async Task Dispose_cancels_and_waits_for_active_run_lifecycle()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions
            {
                BlackboxEnabled = true,
                TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
                TestDeviceId = "device-for-test"
            };
            options.Normalize();
            var evidence = new BlackboxEvidenceStore(root);
            await evidence.InitializeAsync();
            var transport = new AsyncFakeBlackboxTransport(async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return TestResponses.Html(200);
            });
            var executor = BlackboxScenarioExecutor.CreateAuthenticatedFixtureForTests(options, evidence, transport);
            var manager = new BlackboxRunManager(evidence, executor, options);

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            Assert.True(started.Started);
            var runId = started.Run!.RunId;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
            while (transport.Requests.Count == 0 && DateTimeOffset.UtcNow < deadline)
                await Task.Delay(10);
            Assert.NotEmpty(transport.Requests);

            await manager.DisposeAsync();

            var terminal = await evidence.ReadRunAsync(runId);
            Assert.NotNull(terminal);
            Assert.True(terminal!.State.IsTerminal());
            Assert.Null(manager.ActiveRunId);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Full_check_suite_blocking_path_materializes_every_registered_case_without_target_access()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var evidence = new BlackboxEvidenceStore(root);
            await evidence.InitializeAsync();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("target request not expected"));
            var executor = BlackboxScenarioExecutor.CreateAuthenticatedFixtureForTests(options, evidence, transport);
            var run = new BlackboxRunResult
            {
                RunId = Guid.NewGuid().ToString("D"),
                ScenarioId = BlackboxScenarioIds.FullCheckSuite,
                State = BlackboxRunState.PENDING,
                StartedAtUtc = DateTimeOffset.UtcNow,
                Message = "test"
            };
            await evidence.CreateRunAsync(run);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal(BlackboxCaseCatalog.FullCheckSuiteCases.Count, run.Steps.Count);
            Assert.Empty(transport.Requests);
            Assert.Equal(
                BlackboxCaseCatalog.FullCheckSuiteCases.Count,
                run.Steps.Select(step => step.CaseId).Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string NewTempRoot() => Path.Combine(Path.GetTempPath(), "cfd-blackbox-manager-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { }
    }

    private sealed class FlakyEvidenceStore : IBlackboxEvidenceStore
    {
        private int _remainingFailures = 1;
        public string RootDirectory => Path.GetTempPath();
        public int InitializeCount { get; private set; }

        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            InitializeCount++;
            if (Interlocked.Exchange(ref _remainingFailures, 0) == 1)
                throw new InvalidOperationException("synthetic initialization failure");
            return Task.CompletedTask;
        }

        public Task CreateRunAsync(BlackboxRunResult result, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task WriteResultAsync(BlackboxRunResult result, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AppendEventAsync(string runId, BlackboxRunEvent runEvent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxFinalCommitResult> CommitFinalAsync(BlackboxRunResult result, BlackboxRunEvent completionEvent, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxRunResult?> ReadRunAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxHistoryResult> ListRunsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlackboxHistoryResult> ListRunsAsync(BlackboxHistoryQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public string GetPublicPath(string runId, string fileName) => throw new NotSupportedException();
    }
}
