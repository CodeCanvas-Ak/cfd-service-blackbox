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
    public async Task Readonly_p1_runs_fixed_cases_serially_when_explicit_gates_are_enabled()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(ReadOnlyResponseFor);
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.ReadOnly);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(5, run.Steps.Count);
            Assert.Equal(5, transport.Requests.Count);
            Assert.Equal("context", System.Text.Json.JsonDocument.Parse(transport.Requests[2].JsonBody!).RootElement.GetProperty("params").GetProperty("query").GetString());
            Assert.False(transport.Requests.Single(request => request.Path == "/revit-command-template.zip").CaptureBody);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Readonly_p1_without_explicit_gates_is_blocked_without_requests()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);

            var run = NewRun(BlackboxScenarioIds.ReadOnly);
            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal(5, run.Steps.Count);
            Assert.Empty(transport.Requests);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Readonly_template_request_discards_binary_body()
    {
        var options = EnabledOptions();
        options.AllowExecutorObservation = true;
        options.AllowCommandTests = true;
        var handler = new RecordingHandler(_ =>
        {
            var content = new ByteArrayContent(new byte[] { 0x50, 0x4b, 0x03, 0x04 });
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content };
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/revit-command-template.zip",
            null,
            false,
            3,
            CaptureBody: false));

        Assert.True(response.TransportSucceeded);
        Assert.Equal(string.Empty, response.Body);
        Assert.Equal(4, response.ResponseBytes);
        Assert.Single(handler.Requests);
        Assert.False(handler.Requests[0].Headers.Contains("X-Device-MAC"));
    }

    [Fact]
    public async Task Executor_readonly_runs_fixed_status_and_registry_cases()
    {
        var root = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(ExecutorReadOnlyResponseFor);
            var store = new BlackboxEvidenceStore(root);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.ExecutorReadOnly);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(2, run.Steps.Count);
            Assert.Equal("/api/status/device-for-test", transport.Requests[0].Path);
            Assert.Equal("/api/capabilities/list", transport.Requests[1].Path);
            Assert.False(transport.Requests[0].IncludeDeviceIdentity);
            Assert.True(transport.Requests[1].IncludeDeviceIdentity);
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

    private static BlackboxRunResult NewRun(string scenarioId = BlackboxScenarioIds.Foundation) => new()
    {
        RunId = Guid.NewGuid().ToString("D"),
        ScenarioId = scenarioId,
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

    private static BlackboxResponse ReadOnlyResponseFor(BlackboxRequest request) =>
        request.Path switch
        {
            "/api/agent/action" when request.JsonBody?.Contains("system/software", StringComparison.Ordinal) == true =>
                TestResponses.Json(200, """{"ok":true,"endpoint":"system/software","result":{"software":"Revit","version":"2026","commands_version":3}}"""),
            "/api/agent/action" when request.JsonBody?.Contains("command/list", StringComparison.Ordinal) == true =>
                TestResponses.Json(200, """{"ok":true,"endpoint":"command/list","result":{"total":1,"commands":[{"id":"read-only"}]}}"""),
            "/api/agent/action" when request.JsonBody?.Contains("command/search", StringComparison.Ordinal) == true =>
                TestResponses.Json(200, """{"ok":true,"endpoint":"command/search","result":{"total":0,"results":[]}}"""),
            "/api/agent/action" when request.JsonBody?.Contains("command/schema", StringComparison.Ordinal) == true =>
                TestResponses.Json(200, $"{{\"ok\":true,\"endpoint\":\"command/schema\",\"result\":{{\"schema\":{{\"type\":\"object\"}},\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\"}}}}"),
            "/revit-command-template.zip" => TestResponses.Installer(bytes: 4096),
            _ => TestResponses.Json(500, """{"error":"unexpected"}""")
        };

    private static BlackboxResponse ExecutorReadOnlyResponseFor(BlackboxRequest request) =>
        request.Path switch
        {
            "/api/status/device-for-test" => TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2026","executor_version":"1.0.13","commands_version":3}"""),
            "/api/capabilities/list" => TestResponses.Json(200, """{"ok":true,"total":1,"commands":[{"id":"read-only","online":true}]}"""),
            _ => TestResponses.Json(500, """{"error":"unexpected"}""")
        };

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
