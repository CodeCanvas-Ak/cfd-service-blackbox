namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxResponseValidatorTests
{
    [Fact]
    public void Formal_server_fixture_set_passes_registered_contracts()
    {
        var responses = new Dictionary<string, BlackboxResponse>
        {
            ["F2-01"] = TestResponses.Html(200),
            ["F2-02"] = TestResponses.Html(200),
            ["F2-03"] = TestResponses.Html(200, "<html>Revit 2019 Executor 2.0.3 CopilotForDesign-ProductionNext-Setup.exe</html>"),
            ["F2-04"] = TestResponses.Installer(),
            ["F2-05"] = TestResponses.Json(404, """{"error":"not found"}"""),
            ["F2-06"] = TestResponses.Json(404, """{"error":"not found"}"""),
            ["F2-07"] = TestResponses.Json(405, """{"error":"method not allowed"}"""),
            ["F2-08"] = TestResponses.Json(405, """{"error":"method not allowed"}"""),
            ["F2-09"] = TestResponses.Json(200, """{"status":"running","active_agents":0}"""),
            ["F2-10"] = TestResponses.Json(200, """{"ok":true,"endpoint":"system/ping","result":{"status":"ok"}}"""),
            ["F2-11"] = TestResponses.Json(404, """{"ok":false,"error":"unknown endpoint"}"""),
            ["F2-12"] = TestResponses.Json(400, """{"error":"invalid JSON"}"""),
            ["E2-01"] = StatusResponse(),
            ["E2-02"] = RegistryResponse(),
            ["C2-01"] = TestResponses.Json(200, $"{{\"ok\":true,\"endpoint\":\"command/list\",\"result\":{{\"commands\":[{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"name\":\"Get document info\"}}]}}}}"),
            ["C2-02"] = TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"available":true,"input_schema":{},"output_schema":{}}}"""),
            ["C2-03"] = TestResponses.Json(200, """{"request_id":"request-1","status":"completed","result":{"document":{"title":"test"}}}"""),
            ["S1-01"] = new BlackboxResponse(true, 204, null, 0, string.Empty),
            ["S1-02"] = TestResponses.Json(400, """{"error":"validation required"}"""),
            ["S1-03"] = new BlackboxResponse(true, 400, "text/event-stream", 32, "event:error\ndata:invalid json\n\nevent:done\n\n")
        };

        foreach (var item in responses)
        {
            var result = BlackboxResponseValidator.Validate(item.Key, item.Value, "2019", "2.0.3");
            Assert.True(result.State == BlackboxRunState.PASSED, $"{item.Key}: {result.Code}");
            Assert.All(result.Assertions, assertion => Assert.True(assertion.Passed, $"{item.Key}: {assertion.Name}"));
        }
    }

    [Fact]
    public void Setup_requires_fixed_filename_and_security_headers()
    {
        var response = new BlackboxResponse(
            true,
            200,
            "application/octet-stream",
            1234,
            string.Empty,
            ContentDispositionAttachment: true,
            ContentDispositionFileName: "other.exe",
            HasNoSniff: true,
            HasNoReferrer: true,
            HasImmutableCache: true);

        var result = BlackboxResponseValidator.Validate("F2-04", response);

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "filename_expected" && !assertion.Passed);
    }

    [Fact]
    public void Download_page_requires_formal_revit_executor_and_filename_copy()
    {
        var result = BlackboxResponseValidator.Validate("F2-03", TestResponses.Html(200, "<html>download</html>"));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "revit_2019_present" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "executor_2_0_3_present" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "setup_filename_present" && !assertion.Passed);
    }

    [Fact]
    public void Executor_requires_revit_2019_executor_203_last_seen_and_online_state()
    {
        var wrongVersion = TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2024","executor_version":"2.0.2","last_seen_at":"not-a-time","commands_version":3}""");

        var result = BlackboxResponseValidator.Validate("E2-01", wrongVersion, "2019", "2.0.3");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "revit_version_expected" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "executor_version_expected" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "last_seen_at_valid" && !assertion.Passed);
    }

    [Fact]
    public void Executor_accepts_software_array_when_it_contains_revit()
    {
        var response = TestResponses.Json(200, """{"ok":true,"software":["AutoCAD","Revit"],"executors":[{"online":true}],"software_version":"2019","executor_version":"2.0.3","last_seen_at":"2026-08-24T00:00:00Z","commands_version":3}""");

        var result = BlackboxResponseValidator.Validate("E2-01", response, "2019", "2.0.3");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Registry_rejects_offline_or_incomplete_command_descriptors()
    {
        var response = TestResponses.Json(200, """{"ok":true,"total":1,"commands":[{"software":"Revit","availability":"offline"}]}""");

        var result = BlackboxResponseValidator.Validate("E2-02", response);

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "online_revit_command_present" && !assertion.Passed);
    }

    [Theory]
    [InlineData("other.command", "registered", false, "fixed_readonly_command_online")]
    [InlineData("revit.Copilot.Context.GetCurrentDocumentInfoCommand", "unregistered", false, "fixed_readonly_command_registered")]
    [InlineData("revit.Copilot.Context.GetCurrentDocumentInfoCommand", "registered", true, "fixed_readonly_command_non_destructive")]
    public void Registry_requires_the_fixed_command_to_be_online_registered_and_non_destructive(
        string commandId,
        string registrationStatus,
        bool isDestructive,
        string failedAssertion)
    {
        var response = RegistryResponse(commandId, registrationStatus, isDestructive);

        var result = BlackboxResponseValidator.Validate("E2-02", response);

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == failedAssertion && !assertion.Passed);
    }

    [Fact]
    public void Command_list_must_contain_the_fixed_readonly_command()
    {
        var response = TestResponses.Json(
            200,
            """{"ok":true,"endpoint":"command/list","result":{"commands":[{"command_id":"other.command","name":"Other"}]}}""");

        var result = BlackboxResponseValidator.Validate("C2-01", response);

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "fixed_readonly_command_listed" && !assertion.Passed);
    }

    [Fact]
    public void Agent_state_and_sse_errors_reject_nonempty_secret_fields_or_stack_traces()
    {
        var tokenField = "access_" + "token";
        var state = BlackboxResponseValidator.Validate(
            "F2-09",
            TestResponses.Json(200, $"{{\"status\":\"running\",\"active_agents\":0,\"{tokenField}\":\"not-allowed\"}}"));
        var sse = BlackboxResponseValidator.Validate(
            "S1-02",
            TestResponses.Json(400, """{"error":"validation required","detail":"System.Exception stack trace"}"""));

        Assert.Equal(BlackboxRunState.FAILED, state.State);
        Assert.Equal(BlackboxRunState.FAILED, sse.State);
    }

    [Fact]
    public void Command_schema_unavailable_and_unstructured_execution_do_not_pass()
    {
        var schema = BlackboxResponseValidator.Validate(
            "C2-02",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"available":false}}"""));
        var execution = BlackboxResponseValidator.Validate(
            "C2-03",
            TestResponses.Json(200, """{"request_id":"request-1","status":"completed","result":"[Object Object]"}"""));

        Assert.Equal(BlackboxRunState.FAILED, schema.State);
        Assert.Equal(BlackboxRunState.FAILED, execution.State);
    }

    [Theory]
    [InlineData("application/json", "{\"error\":\"invalid json\",\"event\":\"done\"}")]
    [InlineData("text/event-stream", "event:error\ndata:endpoint invalid json\n\n")]
    [InlineData("text/event-stream", "event:error\ndata:access_token leaked\n\nevent:done\n\n")]
    public void Sse_invalid_json_requires_sse_terminal_event_and_sanitized_body(string contentType, string body)
    {
        var response = new BlackboxResponse(true, 400, contentType, body.Length, body);

        var result = BlackboxResponseValidator.Validate("S1-03", response);

        Assert.Equal(BlackboxRunState.FAILED, result.State);
    }

    [Fact]
    public void Timeout_is_inconclusive_and_unknown_case_is_runner_error()
    {
        Assert.Equal(
            BlackboxRunState.INCONCLUSIVE,
            BlackboxResponseValidator.Validate("F2-01", TestResponses.Timeout()).State);
        Assert.Equal(
            BlackboxRunState.ERROR,
            BlackboxResponseValidator.Validate("legacy-case", TestResponses.Html(200)).State);
    }

    private static BlackboxResponse StatusResponse() =>
        TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2019","executor_version":"2.0.3","last_seen_at":"2026-08-24T00:00:00Z","commands_version":3}""");

    private static BlackboxResponse RegistryResponse(
        string commandId = BlackboxScenarioIds.ReadOnlyCommandId,
        string registrationStatus = "registered",
        bool isDestructive = false) =>
        TestResponses.Json(
            200,
            $"{{\"ok\":true,\"total\":1,\"commands\":[{{\"command_id\":\"{commandId}\",\"name\":\"Get document info\",\"software\":\"Revit\",\"availability\":\"online\",\"plugin_name\":\"Copilot.Context\",\"plugin_display_name\":\"Context\",\"plugin_version\":\"2.0.3\",\"plugin_is_built_in\":true,\"registration_status\":\"{registrationStatus}\",\"is_destructive\":{isDestructive.ToString().ToLowerInvariant()},\"input_schema\":{{}},\"output_schema\":{{}}}}]}}");
}
