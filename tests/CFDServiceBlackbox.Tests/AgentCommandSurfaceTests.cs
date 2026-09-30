namespace CFDServiceBlackbox.Tests;

public sealed class AgentCommandSurfaceTests
{
    [Fact]
    public void Scenario_is_registered_with_plan2_requirements_and_fixed_requests()
    {
        var scenario = Assert.Single(
            BlackboxCaseCatalog.Scenarios,
            item => item.Id == BlackboxScenarioIds.AgentCommandSurface);

        Assert.Equal(
            ["PLAN2-6.3", "PLAN2-9.1"],
            scenario.RequirementIds);
        Assert.True(scenario.RequiresAuthenticatedBrowserSession);
        Assert.Equal(BlackboxExecutionSurfaces.AuthenticatedBrowser, scenario.ExecutionSurface);
        Assert.Equal(BlackboxCaseCatalog.AgentCommandSurfaceCases.Select(item => item.CaseId), scenario.CaseIds);
        Assert.Equal(5, scenario.CaseIds.Count);

        var options = EnabledOptions();
        var requests = BlackboxCaseCatalog.AgentCommandSurfaceCases.Select(item => item.BuildRequest(options)).ToArray();
        Assert.Equal("{bad-json", requests[0].JsonBody);
        Assert.Equal("""{"endpoint":"command/list","params":{"software":"Revit"}}""", requests[1].JsonBody);
        Assert.Contains(BlackboxScenarioIds.ReadOnlyCommandId, requests[2].JsonBody, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Post, requests[3].Method);
        Assert.Equal(BlackboxCaseCatalog.CompatibleDownloadPagePath, requests[3].Path);
        Assert.Equal(HttpMethod.Get, requests[4].Method);
        Assert.Equal(BlackboxCaseCatalog.CompatibleOtherSetupPath, requests[4].Path);
        Assert.All(requests.Take(3), request => Assert.True(request.IncludeDeviceIdentity));
        Assert.All(requests.Take(3), request => Assert.True(request.IncludeFloatingClientHeader));
        Assert.All(requests.Take(3), request => Assert.True(request.UseAuthenticatedBrowserSession));
    }

    [Fact]
    public void Protected_target_cases_use_the_authenticated_browser_transport()
    {
        var options = EnabledOptions();
        var requests = BlackboxCaseCatalog.CommandReadOnlyCases
            .Concat(BlackboxCaseCatalog.CommandConcurrencyCases)
            .Concat(BlackboxCaseCatalog.SseNegativeCases)
            .Concat([BlackboxCaseCatalog.AiCommandOrchestrationCases[^1]])
            .Select(item => item.BuildRequest(options))
            .ToArray();

        Assert.All(requests, request =>
        {
            Assert.True(request.IncludeFloatingClientHeader);
            Assert.True(request.UseAuthenticatedBrowserSession);
        });
    }

    [Fact]
    public async Task Scenario_executes_five_fixed_cases_serially_and_passes_contract()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "cfd-blackbox-agent-command-surface-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            var transport = new FakeBlackboxTransport(ResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = new BlackboxRunResult
            {
                RunId = Guid.NewGuid().ToString("D"),
                ScenarioId = BlackboxScenarioIds.AgentCommandSurface,
                StartedAtUtc = DateTimeOffset.UtcNow,
                State = BlackboxRunState.RUNNING
            };

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal("AGENT_COMMAND_SURFACE_ALL_PASSED", outcome.ObservedCode);
            Assert.Equal(BlackboxCaseCatalog.AgentCommandSurfaceCases.Select(item => item.CaseId), run.Steps.Select(item => item.CaseId));
            Assert.Equal(5, transport.Requests.Count);
            Assert.DoesNotContain(transport.Requests, request => request.Path == "/api/commands/execute");
            Assert.All(run.Steps, step => Assert.Equal(BlackboxRunState.PASSED, step.State));
        }
        finally
        {
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Scenario_blocks_every_case_without_executor_and_command_permissions()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "cfd-blackbox-agent-command-surface-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(ResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = new BlackboxRunResult
            {
                RunId = Guid.NewGuid().ToString("D"),
                ScenarioId = BlackboxScenarioIds.AgentCommandSurface,
                StartedAtUtc = DateTimeOffset.UtcNow,
                State = BlackboxRunState.RUNNING
            };

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal("COMMAND_TESTS_NOT_ENABLED", outcome.ObservedCode);
            Assert.Empty(transport.Requests);
            Assert.All(run.Steps, step => Assert.Equal(BlackboxRunState.BLOCKED, step.State));
        }
        finally
        {
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public void Validators_reject_unsafe_or_incomplete_surface_responses()
    {
        var leaked = BlackboxResponseValidator.Validate(
            "ACS1-INVALID-JSON",
            TestResponses.Json(400, """{"error":"invalid JSON","access_token":"<redacted>"}"""));
        var acceptedInvalidJson = BlackboxResponseValidator.Validate(
            "ACS1-INVALID-JSON",
            TestResponses.Json(400, """{"error":"invalid JSON","ok":true,"result":{"status":"completed"}}"""));
        var missingCommand = BlackboxResponseValidator.Validate(
            "ACS1-COMMAND-LIST",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/list","result":{"commands":[{"command_id":"other.command","name":"Other"}]}}"""));
        var unavailableSchema = BlackboxResponseValidator.Validate(
            "ACS1-COMMAND-SCHEMA",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"available":false}}"""));
        var implicitSchemaAvailability = BlackboxResponseValidator.Validate(
            "ACS1-COMMAND-SCHEMA",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"input_schema":{},"output_schema":{}}}"""));
        var registeredOnlineSchema = BlackboxResponseValidator.Validate(
            "ACS1-COMMAND-SCHEMA",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"availability":"online","registration_status":"registered","is_destructive":false,"input_schema":{},"output_schema":{}}}"""));
        var missingAllow = BlackboxResponseValidator.Validate(
            "ACS1-COMPAT-PAGE-POST",
            TestResponses.Json(405, """{"error":"method_not_allowed"}"""));
        var unexpectedFile = BlackboxResponseValidator.Validate(
            "ACS1-COMPAT-OTHER-FILE-404",
            TestResponses.Json(200, """{"ok":true}"""));

        Assert.Equal(BlackboxRunState.PASSED, registeredOnlineSchema.State);
        Assert.All([leaked, acceptedInvalidJson, missingCommand, unavailableSchema, implicitSchemaAvailability, missingAllow, unexpectedFile],
            result => Assert.Equal(BlackboxRunState.FAILED, result.State));
    }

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

    private static BlackboxResponse ResponseFor(BlackboxRequest request)
    {
        if (request.Path == "/api/agent/action" && request.JsonBody == "{bad-json")
            return TestResponses.Json(400, """{"error":"invalid JSON"}""");
        if (request.Path == "/api/agent/action" && request.JsonBody?.Contains("command/list", StringComparison.Ordinal) == true)
            return TestResponses.Json(200,
                $"{{\"ok\":true,\"endpoint\":\"command/list\",\"result\":{{\"commands\":[{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"name\":\"Get document info\"}}]}}}}");
        if (request.Path == "/api/agent/action" && request.JsonBody?.Contains("command/schema", StringComparison.Ordinal) == true)
            return TestResponses.Json(200,
                """{"ok":true,"endpoint":"command/schema","result":{"available":true,"input_schema":{},"output_schema":{}}}""");
        if (request.Path == BlackboxCaseCatalog.CompatibleDownloadPagePath && request.Method == HttpMethod.Post)
            return TestResponses.Json(405, """{"error":"method_not_allowed"}""") with { AllowMethods = ["GET"] };
        if (request.Path == BlackboxCaseCatalog.CompatibleOtherSetupPath && request.Method == HttpMethod.Get)
            return TestResponses.Json(404, """{"error":"not_found"}""");
        return TestResponses.Json(500, """{"error":"unexpected"}""");
    }
}
