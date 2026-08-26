namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxEvidenceAndRedactionTests
{
    [Fact]
    public async Task Final_commit_binds_result_and_events_sha()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var run = new BlackboxRunResult
            {
                RunId = Guid.NewGuid().ToString("D"),
                ScenarioId = BlackboxScenarioIds.Foundation,
                State = BlackboxRunState.PASSED,
                StartedAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1),
                EndedAtUtc = DateTimeOffset.UtcNow,
                ObservedCode = "FOUNDATION_ALL_PASSED",
                Message = "pass"
            };
            await store.CreateRunAsync(run);

            var committed = await store.CommitFinalAsync(
                run,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.completed", State: run.State, Code: run.ObservedCode));

            Assert.True(committed.Committed);
            var read = await store.ReadRunAsync(run.RunId);
            Assert.NotNull(read);
            Assert.Equal(BlackboxRunState.PASSED, read!.State);
            Assert.False(string.IsNullOrWhiteSpace(read.FinalCommitId));
            Assert.Equal(BlackboxEvidenceIntegrityStates.Verified, read.EvidenceIntegrity);

            var resultPath = Path.Combine(store.RootDirectory, "runs", run.RunId, "result.json");
            var eventsPath = Path.Combine(store.RootDirectory, "runs", run.RunId, "events.jsonl");
            var resultBeforeMutation = await File.ReadAllBytesAsync(resultPath);
            var eventsBeforeMutation = await File.ReadAllBytesAsync(eventsPath);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteResultAsync(run));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendEventAsync(
                run.RunId,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.after_commit", State: BlackboxRunState.PASSED)));
            Assert.Equal(resultBeforeMutation, await File.ReadAllBytesAsync(resultPath));
            Assert.Equal(eventsBeforeMutation, await File.ReadAllBytesAsync(eventsPath));

            var duplicate = await store.CommitFinalAsync(
                run,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.completed", State: run.State, Code: run.ObservedCode));
            Assert.False(duplicate.Committed);
            Assert.Equal("FINAL_EVIDENCE_ALREADY_COMMITTED", duplicate.FailureReason);

            await File.AppendAllTextAsync(resultPath, Environment.NewLine);
            var tampered = await store.ReadRunAsync(run.RunId);
            Assert.Equal(BlackboxRunState.ERROR, tampered!.State);
            Assert.Equal("FINAL_EVIDENCE_NOT_COMMITTED", tampered.ObservedCode);
            Assert.Equal(BlackboxEvidenceIntegrityStates.Failed, tampered.EvidenceIntegrity);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Redactor_masks_device_query_and_inline_secrets()
    {
        var path = BlackboxRedactor.RedactPath(
            "/floating.html?device_id=AA-BB-CC",
            "AA-BB-CC");
        var message = BlackboxRedactor.RedactInline("provider_key=abc123 token:xyz");

        Assert.Equal("/floating.html?device_id=<TEST_DEVICE_ID>", path);
        Assert.DoesNotContain("abc123", message, StringComparison.Ordinal);
        Assert.DoesNotContain("xyz", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_run_rejects_result_identity_from_another_committed_directory()
    {
        var root = NewTempRoot();
        try
        {
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var first = NewTerminalRun();
            var second = NewTerminalRun();
            await store.CreateRunAsync(first);
            await store.CreateRunAsync(second);
            Assert.True((await store.CommitFinalAsync(
                first,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.completed", State: first.State))).Committed);
            Assert.True((await store.CommitFinalAsync(
                second,
                new BlackboxRunEvent(DateTimeOffset.UtcNow, "run.completed", State: second.State))).Committed);

            var firstResultPath = Path.Combine(store.RootDirectory, "runs", first.RunId, "result.json");
            var secondResultPath = Path.Combine(store.RootDirectory, "runs", second.RunId, "result.json");
            File.Copy(secondResultPath, firstResultPath, overwrite: true);

            var read = await store.ReadRunAsync(first.RunId);

            Assert.NotNull(read);
            Assert.Equal(first.RunId, read!.RunId);
            Assert.Equal(BlackboxRunState.ERROR, read.State);
            Assert.Equal(BlackboxEvidenceIntegrityStates.Failed, read.EvidenceIntegrity);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BlackboxRunResult NewTerminalRun() => new()
    {
        RunId = Guid.NewGuid().ToString("D"),
        ScenarioId = BlackboxScenarioIds.Foundation,
        State = BlackboxRunState.PASSED,
        StartedAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1),
        EndedAtUtc = DateTimeOffset.UtcNow,
        ObservedCode = "FOUNDATION_ALL_PASSED",
        Message = "pass"
    };

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-proof-runner-blackbox-evidence-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
