using CFDServiceBlackbox.Scheduling;

using System.Text.Json;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxExecutionTests
{
    [Fact]
    public async Task Transport_permission_exception_is_recorded_as_error_step_instead_of_runner_exception()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new AsyncFakeBlackboxTransport((_, _) =>
                Task.FromException<BlackboxResponse>(new UnauthorizedAccessException("profile is temporarily locked")));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.Foundation);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.ERROR, outcome.State);
            Assert.Equal("FOUNDATION_RUNNER_ERROR", outcome.ObservedCode);
            Assert.Equal(BlackboxRunState.ERROR, run.Steps[0].State);
            Assert.Equal("TRANSPORT_UNHANDLED_EXCEPTION", run.Steps[0].ObservedCode);
            Assert.DoesNotContain("profile is temporarily locked", run.Steps[0].Message, StringComparison.Ordinal);
        }
        finally { TryDelete(testRoot); }
    }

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
                _ => ReleaseResponseFor(request) ?? FoundationResponseFor(request)
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal("ACCEPTANCE_SUITE_ALL_PASSED", outcome.ObservedCode);
            Assert.Equal(BlackboxCaseCatalog.AcceptanceSuiteCases.Count, run.Steps.Count);
            Assert.Equal(BlackboxCaseCatalog.AcceptanceSuiteCases.Count, transport.Requests.Count);
            var suite = Assert.Single(
                BlackboxCaseCatalog.Scenarios,
                scenario => scenario.Id == BlackboxScenarioIds.AcceptanceSuite);
            Assert.True(suite.IsSuite);
            Assert.Equal(
                [BlackboxScenarioIds.Foundation, BlackboxScenarioIds.ReleaseContract, BlackboxScenarioIds.ExecutorReadOnly, BlackboxScenarioIds.CommandReadOnly],
                suite.IncludedScenarioIds);
            Assert.Equal(BlackboxCaseCatalog.AcceptanceSuiteCases.Count, suite.CaseIds.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(
                [.. BlackboxCaseCatalog.FoundationCases.Select(item => item.CaseId),
                 "F3-P001-SHORT-ENTRY",
                 "F3-P003-AGENT-STATE",
                 "F3-P004-PING",
                 "F3-P004-UNKNOWN-ACTION",
                 "F3-P005-JSON-404",
                 .. BlackboxCaseCatalog.ReleaseContractCases.Select(item => item.CaseId),
                 .. BlackboxCaseCatalog.CommandReadOnlyCases.Select(item => item.CaseId)],
                run.Steps.Select(step => step.CaseId).ToArray());
            Assert.Single(transport.Requests, request => request.Path == "/api/capabilities/list");
            Assert.DoesNotContain(run.Steps, step => step.CaseId.StartsWith("S2-", StringComparison.Ordinal));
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
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal("EXECUTOR_OBSERVATION_NOT_ENABLED", outcome.ObservedCode);
            Assert.Equal(BlackboxCaseCatalog.AcceptanceSuiteCases.Count, run.Steps.Count);
            Assert.Empty(transport.Requests);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Full_check_suite_runs_command_isolation_block_through_concurrent_transport()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AllowAiCommandOrchestration = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.SkillPackagePath = BlackboxOptions.CanonicalSkillPackagePath;
            options.ExpectedSkillPackageFileName = BlackboxOptions.CanonicalSkillPackageFileName;
            options.ExpectedSkillPackageContentType = BlackboxOptions.CanonicalSkillPackageContentType;
            options.ExpectedSkillPackageSizeBytes = BlackboxOptions.CanonicalSkillPackageSizeBytes;
            options.ExpectedSkillPackageSha256 = new string('c', 64);
            options.Normalize();
            var transport = new ConcurrentFakeBlackboxTransport(
                request => FullSuiteResponseFor(request, options),
                _ =>
                [
                    TestResponses.Json(200, "{\"ok\":true,\"request_id\":\"request-one\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"one\"}]}}"),
                    TestResponses.Json(200, "{\"ok\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"two\"}]}}")
                ]);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var run = NewRun(BlackboxScenarioIds.FullCheckSuite);
            await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxCaseCatalog.FullCheckSuiteCases.Count, run.Steps.Count);
            Assert.Equal(1, transport.ConcurrentCalls);
            Assert.Equal(
                ["CC1-PRE-STATUS", "CC1-PRE-REGISTRY", "CC1-FIRST", "CC1-SECOND"],
                run.Steps.Skip(BlackboxCaseCatalog.AcceptanceSuiteCases.Count).Take(4).Select(step => step.CaseId).ToArray());
            Assert.All(run.Steps.Where(step => step.CaseId.StartsWith("CC1-", StringComparison.Ordinal)),
                step => Assert.Equal(BlackboxRunState.PASSED, step.State));
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Full_check_suite_keeps_later_components_independent_after_an_earlier_failure()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AllowAiCommandOrchestration = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.SkillPackagePath = BlackboxOptions.CanonicalSkillPackagePath;
            options.ExpectedSkillPackageFileName = BlackboxOptions.CanonicalSkillPackageFileName;
            options.ExpectedSkillPackageContentType = BlackboxOptions.CanonicalSkillPackageContentType;
            options.ExpectedSkillPackageSizeBytes = BlackboxOptions.CanonicalSkillPackageSizeBytes;
            options.ExpectedSkillPackageSha256 = new string('c', 64);
            options.Normalize();
            var transport = new ConcurrentFakeBlackboxTransport(
                request => request.Path == "/api/commands/execute"
                    ? TestResponses.Json(200, "{\"ok\":true,\"wait\":true,\"request_id\":\"request-single\",\"result\":{\"status\":\"running\",\"content\":[]}}")
                    : FullSuiteResponseFor(request, options),
                _ =>
                [
                    TestResponses.Json(200, "{\"ok\":true,\"wait\":true,\"request_id\":\"request-one\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"one\"}]}}"),
                    TestResponses.Json(200, "{\"ok\":true,\"wait\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"two\"}]}}")
                ]);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.FullCheckSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Equal(BlackboxRunState.FAILED, run.Steps.Single(step => step.CaseId == "C3-P012-EXECUTE").State);
            Assert.All(run.Steps.Where(step => step.CaseId.StartsWith("CC1-", StringComparison.Ordinal)),
                step => Assert.Equal(BlackboxRunState.PASSED, step.State));
            Assert.All(run.Steps.Where(step => step.CaseId.StartsWith("AI-", StringComparison.Ordinal)),
                step => Assert.Equal(BlackboxRunState.PASSED, step.State));
            Assert.DoesNotContain(run.Steps.Where(step => step.CaseId.StartsWith("R2-", StringComparison.Ordinal)),
                step => step.State == BlackboxRunState.BLOCKED && step.ObservedCode == "PREVIOUS_STAGE_NOT_PASSED");
            Assert.NotEqual(BlackboxRunState.BLOCKED,
                run.Steps.Single(step => step.CaseId == "A2-P016-ORCHESTRATION").State);
            Assert.DoesNotContain(run.Steps.SkipWhile(step => step.CaseId != "C3-P012-EXECUTE").Skip(1),
                step => step.State == BlackboxRunState.BLOCKED && step.ObservedCode == "PREVIOUS_STAGE_NOT_PASSED");
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Ai_connectivity_runs_eight_fixed_models_in_order_without_retry()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            using var keys = new InMemoryAiApiKeyStore();
            keys.Set("fixture-only");
            var transport = new FakeBlackboxTransport(request =>
            {
                using var payload = System.Text.Json.JsonDocument.Parse(request.JsonBody!);
                var model = payload.RootElement.GetProperty("model").GetString();
                return TestResponses.Json(200, $"{{\"id\":\"fixture\",\"model\":\"{model}\",\"status\":\"completed\",\"output\":[{{\"type\":\"message\",\"content\":[{{\"type\":\"output_text\",\"text\":\"OK\"}}]}}]}}");
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport, aiApiKeyStore: keys);
            var run = NewRun(BlackboxScenarioIds.AiConnectivity);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(BlackboxCaseCatalog.AiConnectivityCases.Select(item => item.CaseId), run.Steps.Select(step => step.CaseId));
            Assert.All(run.Steps, step => Assert.Equal(BlackboxRunState.PASSED, step.State));
            Assert.Equal(8, transport.Requests.Count);
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Ai_connectivity_probes_each_model_after_an_unknown_result()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            using var keys = new InMemoryAiApiKeyStore();
            keys.Set("fixture-only");
            var transport = new FakeBlackboxTransport(request =>
            {
                using var payload = System.Text.Json.JsonDocument.Parse(request.JsonBody!);
                var model = payload.RootElement.GetProperty("model").GetString();
                return model == "gpt-5.6-terra"
                    ? new BlackboxResponse(false, null, null, 0, string.Empty, FailureCode: "TARGET_TIMEOUT")
                    : TestResponses.Json(200, $"{{\"id\":\"fixture\",\"model\":\"{model}\",\"status\":\"completed\",\"output\":[{{\"type\":\"message\",\"content\":[{{\"type\":\"output_text\",\"text\":\"OK\"}}]}}]}}");
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport, aiApiKeyStore: keys);
            var run = NewRun(BlackboxScenarioIds.AiConnectivity);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.INCONCLUSIVE, outcome.State);
            Assert.Equal(8, transport.Requests.Count);
            Assert.Equal(BlackboxRunState.PASSED, run.Steps[0].State);
            Assert.Equal(BlackboxRunState.INCONCLUSIVE, run.Steps[1].State);
            Assert.All(run.Steps.Skip(2), step => Assert.Equal(BlackboxRunState.PASSED, step.State));
            Assert.DoesNotContain(run.Steps.Skip(2), step => step.ObservedCode == "PREVIOUS_RESULT_UNKNOWN");
            Assert.Equal("deepseek-flash", System.Text.Json.JsonDocument.Parse(transport.Requests[^1].JsonBody!).RootElement.GetProperty("model").GetString());
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Acceptance_suite_stops_after_a_failed_stage()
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
                _ => ReleaseResponseFor(request) ?? FoundationResponseFor(request)
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.AcceptanceSuite);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Single(transport.Requests);
            Assert.Equal(BlackboxRunState.FAILED, run.Steps[0].State);
            Assert.All(run.Steps.Skip(1), step =>
            {
                Assert.Equal(BlackboxRunState.BLOCKED, step.State);
                Assert.Equal("PREVIOUS_STAGE_NOT_PASSED", step.ObservedCode);
            });
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Foundation_v3_runs_fixed_cases_serially()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(FoundationResponseFor);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(4, run.Steps.Count);
            Assert.Equal(4, transport.Requests.Count);
            Assert.Equal(
                ["GET", "GET", "GET", "GET"],
                transport.Requests.Select(request => request.Method.Method).ToArray());
            Assert.Equal(
                ["/", "/floating.html", "/health/live", "/health/ready"],
                transport.Requests.Select(request => request.Path).ToArray());
            Assert.All(transport.Requests, request => Assert.False(request.IncludeDeviceIdentity));
            Assert.All(transport.Requests, request => Assert.False(request.IncludeFloatingClientHeader));
            Assert.All(transport.Requests, request => Assert.Equal(BlackboxAuthority.ApprovedFqdn, request.Authority));
            Assert.All(transport.Requests, request => Assert.False(request.ObserveDnsAlias));
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Public_executor_cannot_bypass_authenticated_browser_gate_or_send_transport_requests()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.ExecutorReadOnly);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.BLOCKED, outcome.State);
            Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", outcome.ObservedCode);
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
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun();

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.INCONCLUSIVE, outcome.State);
            Assert.Single(transport.Requests);
            Assert.Equal(4, run.Steps.Count);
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
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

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
                ? TestResponses.Json(200, $"{{\"ok\":true,\"software\":\"Revit\",\"executors\":[],\"software_version\":\"2019\",\"executor_version\":\"{RevitReleaseContract.CurrentVersion}\",\"last_seen_at\":\"2026-08-24T00:00:00Z\",\"commands_version\":3}}")
                : ExecutorResponseFor(request));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.CommandReadOnly);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Single(transport.Requests);
            Assert.Equal(3, run.Steps.Count);
            Assert.Equal(BlackboxRunState.BLOCKED, run.Steps[2].State);
            Assert.DoesNotContain(transport.Requests, request => request.Path == "/api/commands/execute");
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Command_v3_uses_fixed_client_software_command_id_and_empty_args()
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
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var outcome = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.CommandReadOnly));

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(3, transport.Requests.Count);
            Assert.All(transport.Requests, request => Assert.True(request.IncludeFloatingClientHeader));
            Assert.Equal(
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}",
                transport.Requests[2].JsonBody);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Ai_command_orchestration_runs_registry_and_chat_in_order()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowAiCommandOrchestration = true;
            options.Normalize();
            const string conversationId = "conv-test-01";
            var conversationReads = 0;
            var transport = new FakeBlackboxTransport(request => request.Path switch
            {
                var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                "/api/capabilities/list" => RegistryResponse(),
                "/api/chat/stream" => new BlackboxResponse(true, 200, "text/event-stream", 512,
                    string.Join("\n", new[]
                    {
                        "event:message",
                        $"data:{{\"type\":\"ai_plan\",\"steps\":[1,2]}}",
                        "",
                        "event:message",
                        $"data:{{\"tool\":\"command/run\",\"arguments\":{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}},\"status\":\"completed\"}}",
                        "",
                        "event:message",
                        "data:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.command.1\",\"args\":{}},\"status\":\"completed\"}",
                        "",
                        "event:assistant",
                        "data:text",
                        "",
                        "event:conversation_id",
                        $"data:{{\"conversation_id\":\"{conversationId}\"}}",
                        "",
                        "event:done",
                        "data:{}",
                        ""
                    })
                    ),
                "/api/conversations" => ++conversationReads == 1
                    ? TestResponses.Json(200, "{\"conversations\":[{\"conversation_id\":\"old\"}]}")
                    : TestResponses.Json(200, $"{{\"conversations\":[{{\"conversation_id\":\"old\"}},{{\"conversation_id\":\"{conversationId}\"}}]}}"),
                $"/api/conversations/{conversationId}/messages" => TestResponses.Json(200, $"{{\"conversation_id\":\"{conversationId}\",\"messages\":[{{\"role\":\"user\"}},{{\"role\":\"assistant\"}}]}}"),
                _ => TestResponses.Json(500, "{\"error\":\"unexpected\"}")
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var run = NewRun(BlackboxScenarioIds.AiCommandOrchestration);
            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(new[] { "/api/status/device-for-test", "/api/capabilities/list", "/api/chat/stream" }, transport.Requests.Select(item => item.Path).ToArray());
            using var requestBody = JsonDocument.Parse(transport.Requests.Single(item => item.Path == "/api/chat/stream").JsonBody!);
            Assert.True(requestBody.RootElement.TryGetProperty("message", out _));
            Assert.False(requestBody.RootElement.TryGetProperty("command_ids", out _));
            Assert.Single(requestBody.RootElement.EnumerateObject());
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Sse_negative_v2_sends_no_prompt_and_uses_fixed_api_headers()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            var transport = new FakeBlackboxTransport(_ => throw new InvalidOperationException("no request expected"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var blocked = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.SseNegative));

            Assert.Equal(BlackboxRunState.BLOCKED, blocked.State);
            Assert.Empty(transport.Requests);

            options.AllowSseNegativeTests = true;
            transport = new FakeBlackboxTransport(SseResponseFor);
            executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var passed = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.SseNegative));

            Assert.Equal(BlackboxRunState.PASSED, passed.State);
            Assert.Equal(new string?[] { null, "{}", "{bad-json" }, transport.Requests.Select(request => request.JsonBody).ToArray());
            Assert.DoesNotContain(transport.Requests, request => request.JsonBody?.Contains("message", StringComparison.OrdinalIgnoreCase) == true);
            Assert.False(transport.Requests[0].IncludeDeviceIdentity);
            Assert.True(transport.Requests[0].IncludeFloatingClientHeader);
            Assert.All(transport.Requests.Skip(1), request => Assert.True(request.IncludeDeviceIdentity));
            Assert.All(transport.Requests.Skip(1), request => Assert.True(request.IncludeFloatingClientHeader));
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
            Assert.Equal(BlackboxCaseCatalog.FoundationCases.Select(testCase => testCase.CaseId), started.Run.CaseIds);
            Assert.Equal(started.Run.CaseIds, terminal.CaseIds);
            var stored = await store.ReadRunAsync(terminal.RunId);
            Assert.Equal(terminal.CaseIds, stored!.CaseIds);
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
            Assert.Equal(RevitReleaseContract.CurrentVersion, terminal.Provenance.ExpectedExecutorVersion);
            Assert.Equal(BlackboxScenarioIds.ContractId, terminal.Provenance.ContractId);
            Assert.Contains("PLAN2-7.1", terminal.Provenance.RequirementIds);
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
        options.ExpectedSetupSizeBytes = 1234;
        options.ExpectedSetupSha256 = new string('a', 64);
        options.ExpectedUpdateSizeBytes = 2345;
        options.ExpectedUpdateSha256 = new string('b', 64);
        options.Normalize();
        return options;
    }

    private static BlackboxResponse FoundationResponseFor(BlackboxRequest request) => request.Path switch
    {
        "/downloads/revit/production/" when request.Method == HttpMethod.Post => TestResponses.Json(405, """{"error":"method not allowed"}"""),
        "/downloads/revit/production/" => TestResponses.Html(200, $"<html>Revit 2019 Executor {RevitReleaseContract.CurrentVersion} CopilotForDesign-Setup.exe</html>"),
        "/" when request.Authority == BlackboxAuthority.ApprovedShortHost => TestResponses.Html(200) with { SameApprovedEntry = true },
        "/" => TestResponses.Html(200),
        "/floating.html" => TestResponses.Html(200) with { HasNoStore = true, HasNoCache = true },
        "/health/live" => TestResponses.Json(200, """{"status":"live"}"""),
        "/health/ready" => TestResponses.Json(200, """{"status":"ready","components":{"postgres":true,"redis":true,"result_store":true}}"""),
        RevitReleaseContract.CompatibleSetupPath when request.Method == HttpMethod.Get => TestResponses.Installer(),
        "/downloads/revit/production/2.0.13/CopilotForDesign-Setup.exe" => TestResponses.Json(404, """{"error":"not found"}"""),
        RevitReleaseContract.CompatibleOtherSetupPath => TestResponses.Json(404, """{"error":"not found"}"""),
        RevitReleaseContract.CompatibleSetupPath => TestResponses.Json(405, """{"error":"method not allowed"}"""),
        "/api/agent/state" => TestResponses.Json(200, """{"status":"running","active_agents":0}"""),
        "/api/agent/action" when request.JsonBody == "{bad-json" => TestResponses.Json(400, """{"error":"invalid JSON"}"""),
        "/api/agent/action" when request.JsonBody?.Contains("unknown/test", StringComparison.Ordinal) == true => TestResponses.Json(404, """{"ok":false,"error":"unknown endpoint"}"""),
        "/api/agent/action" => TestResponses.Json(200, """{"ok":true,"endpoint":"system/ping","result":{"status":"ok"}}"""),
        "/api/blackbox/unknown" => TestResponses.Json(404, """{"error":"api_not_found"}"""),
        _ => TestResponses.Json(500, """{"error":"unexpected"}""")
    };

    private static BlackboxResponse ExecutorResponseFor(BlackboxRequest request) => request.Path switch
    {
        "/api/status/device-for-test" => TestResponses.Json(200, $"{{\"ok\":true,\"software\":\"Revit\",\"executors\":[{{\"online\":true}}],\"software_version\":\"2019\",\"executor_version\":\"{RevitReleaseContract.CurrentVersion}\",\"last_seen_at\":\"2026-08-24T00:00:00Z\",\"commands_version\":3}}"),
        "/api/capabilities/list" => RegistryResponse(),
        _ => TestResponses.Json(500, """{"error":"unexpected"}""")
    };

    private static BlackboxResponse CommandResponseFor(BlackboxRequest request)
    {
        if (request.Path.StartsWith("/api/status/", StringComparison.Ordinal) || request.Path == "/api/capabilities/list")
            return ExecutorResponseFor(request);
        if (request.Path == "/api/commands/execute")
            return TestResponses.Json(200, """{"ok":true,"wait":true,"request_id":"request-1","result":{"status":"completed","content":[{"document_title":"test","revit_version":"2019","active_view":"Level 1"}]}}""");
        return TestResponses.Json(500, """{"error":"unexpected"}""");
    }

    private static BlackboxResponse FullSuiteResponseFor(BlackboxRequest request, BlackboxOptions options)
    {
        if (request.Path.StartsWith("/api/status/", StringComparison.Ordinal) || request.Path == "/api/capabilities/list")
            return ExecutorResponseFor(request);
        if (request.Path == "/api/commands/execute")
            return TestResponses.Json(200, """{"ok":true,"wait":true,"request_id":"request-single","result":{"status":"completed","content":[{"document_title":"test","revit_version":"2019","active_view":"Level 1"}]}}""");
        if (request.Path == "/v1/responses")
        {
            using var payload = System.Text.Json.JsonDocument.Parse(request.JsonBody!);
            var model = payload.RootElement.GetProperty("model").GetString();
            return TestResponses.Json(200, $"{{\"id\":\"resp-fixture\",\"model\":\"{model}\",\"status\":\"completed\",\"output\":[{{\"type\":\"message\",\"content\":[{{\"type\":\"output_text\",\"text\":\"OK\"}}]}}]}}");
        }
        if (request.Path == "/api/chat/stream")
            return new BlackboxResponse(true, 200, "text/event-stream", 128,
                "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"GetCurrentDocumentInfoCommand\",\"args\":{}},\"status\":\"completed\"}\n\nevent:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.command.1\",\"args\":{}},\"status\":\"completed\"}\n\nevent:conversation_id\ndata:{\"conversation_id\":\"conv-suite\"}\n\nevent:done\ndata:{}\n\n");
        if (request.Path == BlackboxOptions.CanonicalSkillPackagePath)
            return ArtifactResponse(BlackboxOptions.CanonicalSkillPackageFileName, BlackboxOptions.CanonicalSkillPackageSizeBytes, options.ExpectedSkillPackageSha256!, BlackboxOptions.CanonicalSkillPackageContentType);
        var release = ReleaseResponseFor(request);
        return release ?? FoundationResponseFor(request);
    }

    private static BlackboxResponse? ReleaseResponseFor(BlackboxRequest request)
    {
        if (request.Path == BlackboxCaseCatalog.CompatibleDownloadPagePath && request.Method == HttpMethod.Get)
            return TestResponses.Html(200, $"<html>Revit 2019 Executor {RevitReleaseContract.CurrentVersion} CopilotForDesign-Setup.exe</html>");
        if (request.Path == BlackboxCaseCatalog.CanonicalSetupPath && request.Method == HttpMethod.Get)
            return ArtifactResponse("CopilotForDesign-Setup.exe", 1234, new string('a', 64));
        if (request.Path == BlackboxCaseCatalog.CompatibleSetupPath && request.Method == HttpMethod.Get)
            return ArtifactResponse("CopilotForDesign-Setup.exe", 1234, new string('a', 64));
        if (request.Path == BlackboxCaseCatalog.CanonicalUpdatePath && request.Method == HttpMethod.Get)
            return ArtifactResponse("CopilotForDesign-Update.zip", 2345, new string('b', 64), "application/zip");
        if (IsMethodRejection(request))
            return TestResponses.Json(405, """{"error":"method_not_allowed"}""") with { AllowMethods = ["GET"] };
        var published = ExternalReleaseContract.Artifacts.FirstOrDefault(artifact => artifact.Path == request.Path);
        if (published is not null)
            return request.Method == HttpMethod.Get
                ? ArtifactResponse(published.FileName, published.SizeBytes, published.Sha256,
                    published.Kind == BlackboxArtifactKind.UpdateZip ? "application/zip" : "application/octet-stream")
                : TestResponses.Json(405, """{"error":"method_not_allowed"}""") with { AllowMethods = ["GET"] };
        if (ExternalReleaseContract.AutocadRedirectVersions.Any(version =>
            request.Path == $"/downloads/autocad/{version}/CopilotForDesign-AutoCAD-Setup.exe"))
            return request.Method == HttpMethod.Get
                ? new BlackboxResponse(true, 302, null, 0, string.Empty, ApprovedAutocadSetupRedirect: true)
                : TestResponses.Json(405, """{"error":"method_not_allowed"}""") with { AllowMethods = ["GET"] };
        if (request.Path.StartsWith("/downloads/", StringComparison.Ordinal) || request.Path.StartsWith("/static/", StringComparison.Ordinal))
            return TestResponses.Json(404, """{"error":"not_found"}""");
        if (request.Path.StartsWith("/api/update/check", StringComparison.Ordinal))
        {
            if (request.Path.Contains("channel=unknown", StringComparison.Ordinal))
                return TestResponses.Json(400, """{"error":"unsupported_update_channel"}""");
            if (request.Path.Contains("software=autocad", StringComparison.Ordinal))
                return TestResponses.Json(200, System.Text.Json.JsonSerializer.Serialize(new
                {
                    software = "autocad", channel = "production", latest_version = ExternalReleaseContract.AutocadVersion,
                    update_available = request.Path.Contains($"current_version={ExternalReleaseContract.AutocadPreviousVersion}&", StringComparison.Ordinal),
                    package_url = $"http://XZA000766616.lhwork.net{ExternalReleaseContract.AutocadUpdatePath}",
                    package_size = ExternalReleaseContract.AutocadUpdateSizeBytes, sha256 = ExternalReleaseContract.AutocadUpdateSha256
                }));
            var available = request.Path.Contains("current_version=2.0.11", StringComparison.Ordinal);
            return TestResponses.Json(200, System.Text.Json.JsonSerializer.Serialize(new
            {
                channel = "production",
                latest_version = RevitReleaseContract.CurrentVersion,
                update_available = available,
                package_url = $"http://XZA000766616.lhwork.net{BlackboxCaseCatalog.CanonicalUpdatePath}",
                size = 2345,
                sha256 = new string('b', 64),
                executor_source_commit = "20b44ad7d7137f224e98cd9cc43728c060208efe",
                release_commit = "dfa99de9395b866fb80c9384aa7dbde380433830",
                release_notes = "Formal intranet traffic uses direct connections and does not inherit the Internet proxy."
            }));
        }
        return null;
    }

    private static bool IsMethodRejection(BlackboxRequest request) =>
        (request.Path == BlackboxCaseCatalog.CanonicalSetupPath ||
         request.Path == BlackboxCaseCatalog.CompatibleSetupPath ||
         request.Path == BlackboxCaseCatalog.CanonicalUpdatePath) &&
        request.Method != HttpMethod.Get;

    private static BlackboxResponse ArtifactResponse(string fileName, long bytes, string sha256, string contentType = "application/octet-stream") =>
        new(true, 200, contentType, bytes, string.Empty,
            ContentDispositionAttachment: true, ContentDispositionFileName: fileName,
            HasNoSniff: true, HasNoReferrer: true, HasImmutableCache: true, HasNoIndex: true,
            ArtifactMarkerValid: true, ArtifactSha256: sha256);

    private static BlackboxResponse RegistryResponse()
    {
        var commands = Enumerable.Range(0, 66).Select(index => new
        {
            command_id = index == 0 ? BlackboxScenarioIds.ReadOnlyCommandId : $"revit.command.{index}",
            name = $"Command {index}", software = "Revit", availability = "online",
            plugin_name = $"Copilot.Plugin{index % 9}", plugin_display_name = $"Plugin {index % 9}",
            plugin_version = RevitReleaseContract.CurrentVersion, plugin_is_built_in = true, registration_status = "registered",
            tier = "best", is_destructive = false,
            input_schema = new { type = "object", properties = new { }, required = Array.Empty<string>() },
            output_schema = new
            {
                type = "object",
                properties = new
                {
                    document_title = new { type = "string" },
                    revit_version = new { type = "string" },
                    active_view = new { type = "string" }
                },
                required = new[] { "document_title", "revit_version", "active_view" }
            }
        });
        return TestResponses.Json(200, System.Text.Json.JsonSerializer.Serialize(new { ok = true, total = 66, commands }));
    }

    private static BlackboxResponse SseResponseFor(BlackboxRequest request) => request.Method == HttpMethod.Options
        ? new BlackboxResponse(true, 204, null, 0, string.Empty)
        : request.JsonBody == "{}"
            ? TestResponses.Json(400, """{"error":"validation required"}""")
            : new BlackboxResponse(true, 400, "text/event-stream", 32, "event:error\ndata:invalid json\n\nevent:done\n\n");

    [Fact]
    public async Task Command_concurrency_dispatches_together_but_records_independent_client_and_serial_execution_windows()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.Normalize();
            var receivedAtUtc = new List<DateTimeOffset>();
            var receivedGate = new object();
            var receivedBoth = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var executionGate = new SemaphoreSlim(1, 1);
            var executing = 0;
            var maxExecuting = 0;
            var transport = new AsyncFakeBlackboxTransport(async (request, cancellationToken) =>
            {
                if (request.Path.StartsWith("/api/status/", StringComparison.Ordinal)) return ExecutorResponseFor(request);
                if (request.Path == "/api/capabilities/list") return RegistryResponse();

                lock (receivedGate)
                {
                    receivedAtUtc.Add(DateTimeOffset.UtcNow);
                    if (receivedAtUtc.Count == 2) receivedBoth.TrySetResult();
                }
                await receivedBoth.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                await executionGate.WaitAsync(cancellationToken);
                var first = request.JsonBody!.Contains(BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal);
                try
                {
                    var active = Interlocked.Increment(ref executing);
                    maxExecuting = Math.Max(maxExecuting, active);
                    await Task.Delay(first ? 35 : 15, cancellationToken);
                    var executionStarted = first
                        ? DateTimeOffset.Parse("2026-01-01T00:00:00Z")
                        : DateTimeOffset.Parse("2026-01-01T00:00:02Z");
                    var executionCompleted = executionStarted.AddSeconds(1);
                    return TestResponses.Json(200,
                        $"{{\"ok\":true,\"request_id\":\"{(first ? "request-one" : "request-two")}\",\"result\":{{\"status\":\"completed\",\"execution_started_at_utc\":\"{executionStarted:O}\",\"completed_at_utc\":\"{executionCompleted:O}\",\"content\":[{{\"value\":\"{(first ? "one" : "two")}\"}}]}}}}" );
                }
                finally
                {
                    Interlocked.Decrement(ref executing);
                    executionGate.Release();
                }
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var run = NewRun(BlackboxScenarioIds.CommandConcurrency);
            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(1, maxExecuting);
            Assert.Equal(4, transport.Requests.Count);
            Assert.Equal(new[] { "CC1-FIRST", "CC1-SECOND" }, run.Steps.Skip(2).Select(step => step.CaseId));
            Assert.Equal(2, receivedAtUtc.Count);
            Assert.True((receivedAtUtc.Max() - receivedAtUtc.Min()) < TimeSpan.FromMilliseconds(250));
            var commandSteps = run.Steps.Skip(2).ToArray();
            Assert.All(commandSteps, step =>
            {
                Assert.NotNull(step.EndedAtUtc);
                Assert.True(step.DurationMs > 0);
                Assert.True(step.EndedAtUtc >= step.StartedAtUtc);
                Assert.Contains(step.Evidence, item => item.StartsWith("request_id_fingerprint=", StringComparison.Ordinal));
                Assert.Contains(step.Evidence, item => item.StartsWith("result_content_fingerprint=", StringComparison.Ordinal));
                Assert.Contains("execution_timing_available=true", step.Evidence);
                Assert.DoesNotContain(step.Evidence, item => item.Contains("request-one", StringComparison.Ordinal) || item.Contains("request-two", StringComparison.Ordinal));
            });
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Command_concurrency_uses_one_authenticated_context_batch_when_transport_supports_it()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.Normalize();
            var transport = new ConcurrentFakeBlackboxTransport(
                request => request.Path switch
                {
                    var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                    "/api/capabilities/list" => RegistryResponse(),
                    _ => throw new InvalidOperationException("Concurrent commands must use the shared browser-context batch.")
                },
                requests =>
                [
                    TestResponses.Json(200, "{\"ok\":true,\"request_id\":\"request-one\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"one\"}]}}"),
                    TestResponses.Json(200, "{\"ok\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"two\"}]}}")
                ]);
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);

            var outcome = await executor.ExecuteAsync(NewRun(BlackboxScenarioIds.CommandConcurrency));

            Assert.Equal(BlackboxRunState.PASSED, outcome.State);
            Assert.Equal(1, transport.ConcurrentCalls);
            Assert.Equal(4, transport.Requests.Count);
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Command_concurrency_fails_when_distinct_requests_reuse_identical_result_content()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.Normalize();
            var transport = new AsyncFakeBlackboxTransport((request, _) => Task.FromResult(request.Path switch
            {
                var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                "/api/capabilities/list" => RegistryResponse(),
                _ => TestResponses.Json(200,
                    request.JsonBody!.Contains(BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal)
                        ? "{\"ok\":true,\"request_id\":\"request-one\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"same\"}]}}"
                        : "{\"ok\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"same\"}]}}")
            }));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.CommandConcurrency);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Equal("COMMAND_CONCURRENCY_CONTRACT_FAILED", outcome.ObservedCode);
            Assert.Equal(BlackboxRunState.PASSED, run.Steps.Single(step => step.CaseId == "CC1-FIRST").State);
            var second = run.Steps.Single(step => step.CaseId == "CC1-SECOND");
            Assert.Equal(BlackboxRunState.FAILED, second.State);
            Assert.Equal("COMMAND_RESULT_CONTENT_REUSED", second.ObservedCode);
            Assert.Equal(4, transport.Requests.Count);
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Command_concurrency_fails_when_reliable_same_device_execution_windows_overlap()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.Normalize();
            var transport = new AsyncFakeBlackboxTransport((request, _) => Task.FromResult(request.Path switch
            {
                var path when path.StartsWith("/api/status/", StringComparison.Ordinal) => ExecutorResponseFor(request),
                "/api/capabilities/list" => RegistryResponse(),
                _ => TestResponses.Json(200,
                    request.JsonBody!.Contains(BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal)
                        ? "{\"ok\":true,\"request_id\":\"request-one\",\"result\":{\"status\":\"completed\",\"execution_started_at_utc\":\"2026-01-01T00:00:00Z\",\"completed_at_utc\":\"2026-01-01T00:00:02Z\",\"content\":[{\"value\":\"one\"}]}}"
                        : "{\"ok\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"execution_started_at_utc\":\"2026-01-01T00:00:01Z\",\"completed_at_utc\":\"2026-01-01T00:00:03Z\",\"content\":[{\"value\":\"two\"}]}}")
            }));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.CommandConcurrency);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            var second = run.Steps.Single(step => step.CaseId == "CC1-SECOND");
            Assert.Equal("COMMAND_EXECUTION_WINDOWS_OVERLAP", second.ObservedCode);
            Assert.Contains(second.Assertions, assertion => assertion.Name == "same_device_execution_non_overlapping" && !assertion.Passed);
        }
        finally { TryDelete(testRoot); }
    }

    [Fact]
    public async Task Command_concurrency_waits_for_both_results_when_one_command_fails_without_overwriting_the_other()
    {
        var testRoot = NewTempRoot();
        try
        {
            var options = EnabledOptions();
            options.AllowExecutorObservation = true;
            options.AllowCommandTests = true;
            options.AiOrchestrationSecondCommandId = "revit.command.1";
            options.Normalize();
            var completed = 0;
            var transport = new AsyncFakeBlackboxTransport(async (request, cancellationToken) =>
            {
                if (request.Path.StartsWith("/api/status/", StringComparison.Ordinal)) return ExecutorResponseFor(request);
                if (request.Path == "/api/capabilities/list") return RegistryResponse();
                var first = request.JsonBody!.Contains(BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal);
                await Task.Delay(first ? 10 : 40, cancellationToken);
                Interlocked.Increment(ref completed);
                return first
                    ? TestResponses.Json(500, "{\"error\":\"command_failed\"}")
                    : TestResponses.Json(200, "{\"ok\":true,\"request_id\":\"request-two\",\"result\":{\"status\":\"completed\",\"content\":[{\"value\":\"two\"}]}}");
            });
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var executor = TestExecutors.CreateAuthenticated(options, store, transport);
            var run = NewRun(BlackboxScenarioIds.CommandConcurrency);

            var outcome = await executor.ExecuteAsync(run);

            Assert.Equal(BlackboxRunState.FAILED, outcome.State);
            Assert.Equal(2, completed);
            Assert.Equal(4, transport.Requests.Count);
            Assert.Equal(BlackboxRunState.FAILED, run.Steps.Single(step => step.CaseId == "CC1-FIRST").State);
            Assert.Equal(BlackboxRunState.PASSED, run.Steps.Single(step => step.CaseId == "CC1-SECOND").State);
        }
        finally { TryDelete(testRoot); }
    }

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
