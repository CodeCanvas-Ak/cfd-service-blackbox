using CFDServiceBlackbox.Scheduling;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxExecutionTests
{
    [Fact]
    public async Task Acceptance_suite_runs_each_mainline_check_once_in_fixed_order()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(request => request.Path switch
            {
                var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                "/api/capabilities/list" => ExecutorResponseFor(request),
                _ when request.JsonBody?.Contains("command/list", StringComparison.Ordinal) == true => CommandResponseFor(request),
                _ when request.JsonBody?.Contains("command/schema", StringComparison.Ordinal) == true => CommandResponseFor(request),
                "/api/commands/execute" => CommandResponseFor(request),
                _ => FoundationResponseFor(request)
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal("ACCEPTANCE_SUITE_ALL_PASSED", outcome.ObservedCode);
            Assert.Equal(17, run.Steps.Count);
            Assert.Equal(17, transport.Requests.Count);
            var suite = Assert.Single(
                BlackboxCaseCatalog.Scenarios,
                scenario => scenario.Id == BlackboxScenarioIds.AcceptanceSuite);
            Assert.True(suite.IsSuite);
            Assert.Equal(
                [BlackboxScenarioIds.Foundation, BlackboxScenarioIds.ExecutorReadOnly, BlackboxScenarioIds.CommandReadOnly],
                suite.IncludedScenarioIds);
            Assert.Equal(17, suite.CaseIds.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(
                [.. BlackboxCaseCatalog.FoundationCases.Select(item => item.CaseId),
                 .. BlackboxCaseCatalog.CommandReadOnlyCases.Select(item => item.CaseId)],
                run.Steps.Select(step => step.CaseId).ToArray());
            Assert.Single(transport.Requests, request => request.Path == "/api/capabilities/list");
            Assert.DoesNotContain(run.Steps, step => step.CaseId.StartsWith("S1-", StringComparison.Ordinal));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Acceptance_suite_is_fully_blocked_when_readonly_gate_is_not_enabled()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal("EXECUTOR_OBSERVATION_NOT_ENABLED", outcome.ObservedCode);
            Assert.Equal(17, run.Steps.Count);
            Assert.Empty(transport.Requests);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Acceptance_suite_keeps_command_precondition_scoped_to_immediate_executor_checks()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(request => request.Path switch
            {
                "/" => TestResponses.Json(500, """{"error":"foundation contract mismatch"}"""),
                var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                "/api/capabilities/list" => ExecutorResponseFor(request),
                _ when request.JsonBody?.Contains("command/list", StringComparison.Ordinal) == true => CommandResponseFor(request),
                _ when request.JsonBody?.Contains("command/schema", StringComparison.Ordinal) == true => CommandResponseFor(request),
                "/api/commands/execute" => CommandResponseFor(request),
                _ => FoundationResponseFor(request)
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Equal(17, transport.Requests.Count);
            Assert.All(run.Steps.Where(step => step.CaseId.StartsWith("C2-", StringComparison.Ordinal)),
                step => Assert.Equal(BlackboxRunState.PASSED, step.State));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Foundation_v2_runs_twelve_fixed_cases_serially()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(FoundationResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(12, run.Steps.Count);
            Assert.Equal(12, transport.Requests.Count);
            Assert.Equal(
                ["GET", "GET", "GET", "GET", "GET", "GET", "POST", "POST", "POST", "POST", "POST", "POST"],
                transport.Requests.Select(request => request.Method.Method).ToArray());
            Assert.Equal(
                ["/", "/floating.html", "/downloads/revit/production-next/"],
                transport.Requests.Take(3).Select(request => request.Path).ToArray());
            Assert.Equal("{}", transport.Requests[8].JsonBody);
            Assert.Equal("""{"endpoint":"system/ping","params":{}}""", transport.Requests[9].JsonBody);
            Assert.Equal("""{"endpoint":"unknown/test","params":{}}""", transport.Requests[10].JsonBody);
            Assert.Equal("{bad-json", transport.Requests[11].JsonBody);
            Assert.All(transport.Requests.Take(8), request => Assert.False(request.IncludeDeviceIdentity));
            Assert.All(transport.Requests.Skip(8), request => Assert.True(request.IncludeDeviceIdentity));
            Assert.All(transport.Requests, request => Assert.False(request.IncludeFloatingClientHeader));
            Assert.False(transport.Requests[3].CaptureBody);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Disabled_foundation_v2_is_blocked_without_requests()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal(12, run.Steps.Count);
            Assert.Empty(transport.Requests);
            Assert.False(run.TargetAccessed);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Unknown_result_stops_the_remaining_scenario_requests()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => TestResponses.Timeout());
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.INCONCLUSIVE, outcome.State);
            Assert.Single(transport.Requests);
            Assert.Equal(12, run.Steps.Count);
            Assert.Equal(BlackboxRunState.INCONCLUSIVE, run.Steps[0].State);
            Assert.All(run.Steps.Skip(1), step =>
            {
                Assert.Equal(BlackboxRunState.BLOCKED, step.State);
                Assert.Equal("PREVIOUS_RESULT_UNKNOWN", step.ObservedCode);
            });
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Executor_v2_uses_device_and_floating_headers_and_fixed_registry_body()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            var transport = new FakeBlackboxTransport(ExecutorResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);

            var outcome = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.ExecutorReadOnly));

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(2, transport.Requests.Count);
            Assert.Equal("/api/status/device-for-test", transport.Requests[0].Path);
            Assert.Equal("/api/capabilities/list", transport.Requests[1].Path);
            Assert.Equal("""{"software":"Revit"}""", transport.Requests[1].JsonBody);
            Assert.All(transport.Requests, request => Assert.True(request.IncludeDeviceIdentity));
            Assert.All(transport.Requests, request => Assert.True(request.IncludeFloatingClientHeader));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Command_v2_does_not_send_command_requests_when_executor_precondition_fails()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(request => request.Path.StartsWith("/api/status", StringComparison.Ordinal)
                ? TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[],"software_version":"2019","executor_version":"2.0.3","last_seen_at":"2026-08-24T00:00:00Z","commands_version":3}""")
                : ExecutorResponseFor(request));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.CommandReadOnly);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Equal(2, transport.Requests.Count);
            Assert.Equal(5, run.Steps.Count);
            Assert.All(run.Steps.Skip(2), step => Assert.Equal(BlackboxRunState.BLOCKED, step.State));
            Assert.DoesNotContain(transport.Requests, request => request.Path == "/api/commands/execute");
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Command_v2_uses_fixed_software_command_id_and_empty_args()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(CommandResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);

            var outcome = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.CommandReadOnly));

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(5, transport.Requests.Count);
            Assert.Equal("""{"endpoint":"command/list","params":{"software":"Revit"}}""", transport.Requests[2].JsonBody);
            Assert.Contains(BlackboxScenarioIds.ReadOnlyCommandId, transport.Requests[3].JsonBody, StringComparison.Ordinal);
            Assert.Equal(
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}",
                transport.Requests[4].JsonBody);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Sse_negative_v1_sends_no_prompt_and_requires_explicit_gate()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);

            var blocked = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.SseNegative));

            Assert.Equal(BlackboxRunState.BLOCKED, blocked.State);
            Assert.Empty(transport.Requests);

            options.AllowSseNegativeTests = true;
            transport = new FakeBlackboxTransport(SseResponseFor);
            executor = new BlackboxScenarioExecutor(options, store, transport);
            var passed = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.SseNegative));

            Assert.Equal(BlackboxRunState.PASSED, passed.State);
            Assert.Equal(new string?[] { null, "{}", "{bad-json" }, transport.Requests.Select(request => request.JsonBody).ToArray());
            Assert.DoesNotContain(transport.Requests, request => request.JsonBody?.Contains("message", StringComparison.OrdinalIgnoreCase) == true);
            Assert.All(transport.Requests, request => Assert.False(request.IncludeDeviceIdentity));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Run_manager_commits_terminal_foundation_v2_result()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var store = new BlackboxEvidenceStore(testRoot);
            var executor = new BlackboxScenarioExecutor(options, store, new FakeBlackboxTransport(FoundationResponseFor));
            await using var manager = new BlackboxRunManager(store, executor);
            await manager.InitializeAsync();

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.Equal(BlackboxRunState.PASSED, terminal.State);
            Assert.False(string.IsNullOrWhiteSpace(terminal.FinalCommitId));
            Assert.True(File.Exists(Path.Combine(store.RootDirectory, "runs", terminal.RunId, "final.commit")));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Run_manager_freezes_sanitized_manual_provenance()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var store = new BlackboxEvidenceStore(testRoot);
            var executor = new BlackboxScenarioExecutor(options, store, new FakeBlackboxTransport(FoundationResponseFor));
            await using var manager = new BlackboxRunManager(store, executor, options);

            var started = await manager.StartAsync(BlackboxScenarioIds.Foundation);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.NotNull(terminal.Provenance);
            Assert.Equal("MANUAL", terminal.Provenance.RunOrigin);
            Assert.Equal(BlackboxScenarioIds.Foundation, terminal.Provenance.ScenarioContractId);
            Assert.Equal("approved-formal-server", terminal.Provenance.TargetAlias);
            Assert.Equal("2019", terminal.Provenance.ExpectedRevitVersion);
            Assert.Equal("2.0.3", terminal.Provenance.ExpectedExecutorVersion);
            Assert.False(string.IsNullOrWhiteSpace(terminal.Provenance.RunnerVersion));
            Assert.False(string.IsNullOrWhiteSpace(terminal.Provenance.DeviceFingerprint));
            Assert.DoesNotContain(options.TestDeviceId!, terminal.Provenance.DeviceFingerprint!, StringComparison.OrdinalIgnoreCase);
            Assert.Null(terminal.Provenance.AuthorizationReferenceFingerprint);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Run_manager_persists_only_fingerprints_for_scheduled_identity_and_authorization()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            const string authorizationReference = "internal-approval-secret-42";
            var store = new BlackboxEvidenceStore(testRoot);
            var executor = new BlackboxScenarioExecutor(options, store, new FakeBlackboxTransport(FoundationResponseFor));
            await using var manager = new BlackboxRunManager(store, executor, options);

            var started = await manager.StartAsync(
                BlackboxScenarioIds.Foundation,
                new BlackboxRunStartContext(
                    BlackboxRunOrigins.Scheduled,
                    BlackboxScheduleConstants.ScheduleId,
                    authorizationReference,
                    DateTimeOffset.Parse("2026-08-26T00:00:00Z"),
                    DateTimeOffset.Parse("2026-08-27T00:00:00Z")));
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.Equal(BlackboxRunOrigins.Scheduled, terminal.Provenance!.RunOrigin);
            Assert.Equal(BlackboxScheduleConstants.ScheduleId, terminal.Provenance.ScheduleId);
            Assert.StartsWith("sha256:", terminal.Provenance.AuthorizationReferenceFingerprint, StringComparison.Ordinal);
            Assert.StartsWith("sha256:", terminal.Provenance.DeviceFingerprint, StringComparison.Ordinal);

            var persisted = await File.ReadAllTextAsync(Path.Combine(store.RootDirectory, "runs", terminal.RunId, "result.json"));
            Assert.DoesNotContain(authorizationReference, persisted, StringComparison.Ordinal);
            Assert.DoesNotContain(options.TestDeviceId!, persisted, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(testRoot);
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

    private static BlackboxResponse FoundationResponseFor(BlackboxRequest request) => request.Path switch
    {
        "/downloads/revit/production-next/" when request.Method == HttpMethod.Post => TestResponses.Json(405, """{"error":"method not allowed"}"""),
        "/downloads/revit/production-next/" => TestResponses.Html(200, "<html>Revit 2019 Executor 2.0.3 CopilotForDesign-ProductionNext-Setup.exe</html>"),
        "/" or "/floating.html" => TestResponses.Html(200),
        "/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe" when request.Method == HttpMethod.Get => TestResponses.Installer(),
        "/downloads/revit/production-next/2.0.4/CopilotForDesign-ProductionNext-Setup.exe" => TestResponses.Json(404, """{"error":"not found"}"""),
        "/downloads/revit/production-next/2.0.3/other.exe" => TestResponses.Json(404, """{"error":"not found"}"""),
        "/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe" => TestResponses.Json(405, """{"error":"method not allowed"}"""),
        "/api/agent/state" => TestResponses.Json(200, """{"status":"running","active_agents":0}"""),
        "/api/agent/action" when request.JsonBody == "{bad-json" => TestResponses.Json(400, """{"error":"invalid JSON"}"""),
        "/api/agent/action" when request.JsonBody?.Contains("unknown/test", StringComparison.Ordinal) == true => TestResponses.Json(404, """{"ok":false,"error":"unknown endpoint"}"""),
        "/api/agent/action" => TestResponses.Json(200, """{"ok":true,"endpoint":"system/ping","result":{"status":"ok"}}"""),
        _ => TestResponses.Json(500, """{"error":"unexpected"}""")
    };

    private static BlackboxResponse ExecutorResponseFor(BlackboxRequest request) => request.Path switch
    {
        "/api/status/device-for-test" => TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2019","executor_version":"2.0.3","last_seen_at":"2026-08-24T00:00:00Z","commands_version":3}"""),
        "/api/capabilities/list" => TestResponses.Json(200, $"{{\"ok\":true,\"total\":1,\"commands\":[{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"name\":\"Get document info\",\"software\":\"Revit\",\"availability\":\"online\",\"plugin_name\":\"Copilot.Context\",\"plugin_display_name\":\"Context\",\"plugin_version\":\"2.0.3\",\"plugin_is_built_in\":true,\"registration_status\":\"registered\",\"is_destructive\":false,\"input_schema\":{{}},\"output_schema\":{{}}}}]}}"),
        _ => TestResponses.Json(500, """{"error":"unexpected"}""")
    };

    private static BlackboxResponse CommandResponseFor(BlackboxRequest request)
    {
        if (request.Path.StartsWith("/api/status/", StringComparison.Ordinal) || request.Path == "/api/capabilities/list")
            return ExecutorResponseFor(request);
        if (request.JsonBody?.Contains("command/list", StringComparison.Ordinal) == true)
            return TestResponses.Json(200, $"{{\"ok\":true,\"endpoint\":\"command/list\",\"result\":{{\"commands\":[{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"name\":\"Get document info\"}}]}}}}");
        if (request.JsonBody?.Contains("command/schema", StringComparison.Ordinal) == true)
            return TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"available":true,"input_schema":{},"output_schema":{}}}""");
        if (request.Path == "/api/commands/execute")
            return TestResponses.Json(200, """{"request_id":"request-1","status":"completed","result":{"document":{"title":"test"}}}""");
        return TestResponses.Json(500, """{"error":"unexpected"}""");
    }

    private static BlackboxResponse SseResponseFor(BlackboxRequest request) => request.Method == HttpMethod.Options
        ? new BlackboxResponse(true, 204, null, 0, string.Empty)
        : request.JsonBody == "{}"
            ? TestResponses.Json(400, """{"error":"validation required"}""")
            : new BlackboxResponse(true, 400, "text/event-stream", 32, "event:error\ndata:invalid json\n\nevent:done\n\n");

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "cfd-service-blackbox-tests", Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
