using System.Text;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxExecutionTests
{
    [Fact]
    public async Task Foundation_executor_runs_eight_cases_serially_and_persists_only_summaries()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(ResponseFor);
            var store = new BlackboxEvidenceStore(root, "runtime/blackbox-runs");
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(8, run.Steps.Count);
            Assert.Equal(8, transport.Requests.Count);
            Assert.All(run.Steps, step => Assert.Equal(BlackboxRunState.PASSED, step.State));
            Assert.True(run.TargetAccessed);
            Assert.False(transport.Requests.Single(request => request.Path == "/").IncludeDeviceIdentity);
            Assert.False(transport.Requests.Single(request => request.Path.StartsWith("/floating.html", StringComparison.Ordinal)).IncludeDeviceIdentity);
            Assert.False(transport.Requests.Single(request => request.Path.EndsWith("CopilotForDesign-Setup.exe", StringComparison.Ordinal)).IncludeDeviceIdentity);
            Assert.False(transport.Requests.Single(request => request.Path == "/api/user/settings").IncludeDeviceIdentity);
            Assert.All(
                transport.Requests.Where(request => request.Path is "/api/update/check?software=revit&current_version=1.0.12&channel=stable" or "/api/agent/state" or "/api/agent/action"),
                request => Assert.True(request.IncludeDeviceIdentity));

            var resultText = await File.ReadAllTextAsync(Path.Combine(store.RootDirectory, "runs", run.RunId, "result.json"));
            var eventsText = await File.ReadAllTextAsync(Path.Combine(store.RootDirectory, "runs", run.RunId, "events.jsonl"));
            Assert.DoesNotContain("provider-secret", resultText, StringComparison.Ordinal);
            Assert.DoesNotContain("provider-secret", eventsText, StringComparison.Ordinal);
            Assert.DoesNotContain("<html>", resultText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Foundation_requests_use_configured_timeouts()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.RequestTimeoutSeconds = 17;
            options.AgentStateTimeoutSeconds = 9;
            var transport = new FakeBlackboxTransport(ResponseFor);
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);

            await executor.ExecuteAsync(NewRun());

            Assert.Equal(9, transport.Requests.Single(request => request.Path == "/api/agent/state").TimeoutSeconds);
            Assert.All(
                transport.Requests.Where(request => request.Path != "/api/agent/state"),
                request => Assert.Equal(17, request.TimeoutSeconds));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Disabled_foundation_is_blocked_and_makes_zero_requests()
    {
        var root = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal(8, run.Steps.Count);
            Assert.All(run.Steps, step => Assert.Equal(BlackboxRunState.BLOCKED, step.State));
            Assert.Empty(transport.Requests);
            Assert.False(run.TargetAccessed);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Run_manager_commits_terminal_result_and_exposes_public_evidence_paths()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(ResponseFor);
            var store = new BlackboxEvidenceStore(root);
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            await using var manager = new BlackboxRunManager(store, executor);
            await manager.InitializeAsync();

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            Assert.True(started.Started);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.Equal(BlackboxRunState.PASSED, terminal.State);
            Assert.False(string.IsNullOrWhiteSpace(terminal.FinalCommitId));
            Assert.Contains("/runtime/blackbox-runs/runs/", terminal.Evidence.ResultPath, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(store.RootDirectory, "runs", terminal.RunId, "final.commit")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static BlackboxRunResult NewRun() => new()
    {
        RunId = Guid.NewGuid().ToString("D"),
        ScenarioId = BlackboxScenarioIds.Foundation,
        StartedAtUtc = DateTimeOffset.UtcNow,
        State = BlackboxRunState.RUNNING
    };

    private static BlackboxOptions EnabledOptions()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "device-for-test"
        };
        options.Normalize();
        return options;
    }

    private static BlackboxResponse ResponseFor(BlackboxRequest request) =>
        request.Path switch
        {
            "/" => TestResponses.Html(200, "<html><body>Copilot provider-secret</body></html>"),
            var p when p.StartsWith("/floating.html", StringComparison.Ordinal) =>
                TestResponses.Html(200, "<html><body>Floating</body></html>"),
            "/static/updates/CopilotForDesign-Setup.exe" => TestResponses.Installer(),
            "/api/update/check?software=revit&current_version=1.0.12&channel=stable" =>
                TestResponses.Json(200, """{"latest_version":"1.0.13","update_available":true,"package_url":"/static/setup.exe","package_size":100,"integrity":{"sha256":"not-persisted"}}"""),
            "/api/agent/state" => TestResponses.Json(200, """{"status":"running","active_agents":0}"""),
            "/api/agent/action" when request.JsonBody?.Contains("blackbox/unknown", StringComparison.Ordinal) == true =>
                TestResponses.Json(404, """{"ok":false,"error":"unknown endpoint"}"""),
            "/api/agent/action" => TestResponses.Json(200, """{"ok":true,"endpoint":"system/ping","result":{"status":"ok"}}"""),
            "/api/user/settings" => TestResponses.Json(400, """{"error":"missing X-Device-MAC","provider_key":null}"""),
            _ => TestResponses.Json(500, """{"error":"unexpected"}""")
        };

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-proof-runner-blackbox-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
