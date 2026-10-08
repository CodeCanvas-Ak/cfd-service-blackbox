namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxResponseValidatorTests
{
    [Fact]
    public void New_scenarios_are_registered_and_skill_package_defaults_fail_closed()
    {
        Assert.Contains(BlackboxScenarioIds.AiCommandOrchestration, BlackboxCaseCatalog.Scenarios.Select(s => s.Id));
        Assert.Contains(BlackboxScenarioIds.RevitCommandSkillPackage, BlackboxCaseCatalog.Scenarios.Select(s => s.Id));
        var options = new BlackboxOptions();
        options.Normalize();
        Assert.False(options.HasSkillPackageMetadata);
        Assert.Equal("SKILL_PACKAGE_METADATA_NOT_CONFIGURED", options.SkillPackageBlockedReason);
        Assert.Contains(BlackboxScenarioIds.AiConnectivity, BlackboxCaseCatalog.Scenarios.Select(s => s.Id));
        Assert.True(BlackboxOptions.TryParseApprovedAiService("https://sub.youngala.com", out _));
        Assert.False(BlackboxOptions.TryParseApprovedAiService("https://sub.youngala.com.evil", out _));
    }

    [Fact]
    public void Ai_connectivity_validator_is_redacted_and_requires_responses_shape()
    {
        const string body = "{\"id\":\"resp_123\",\"model\":\"gpt-6-sol\",\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"OK\"}]}]}";
        var result = BlackboxResponseValidator.Validate("AI-P021-GPT-6-SOL",
            new BlackboxResponse(true, 200, "application/json", body.Length, body));
        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.DoesNotContain(result.Message, "resp_123", StringComparison.Ordinal);
        Assert.DoesNotContain(result.Evidence ?? [], item => item.Contains("回复", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("AI-P021-GPT-5-6-SOL", "gpt-5.6-sol", "low", 64)]
    [InlineData("AI-P021-GPT-5-6-TERRA", "gpt-5.6-terra", "low", 64)]
    [InlineData("AI-P021-GPT-5-6-LUNA", "gpt-5.6-luna", "low", 64)]
    [InlineData("AI-P021-GPT-6-ASTRA", "gpt-6-astra", "low", 64)]
    [InlineData("AI-P021-GPT-6-SOL", "gpt-6-sol", "low", 64)]
    [InlineData("AI-P021-GPT-6-LUNA", "gpt-6-luna", "low", 64)]
    [InlineData("AI-P021-GPT-6-1-SOL", "gpt-6.1-sol", "low", 64)]
    [InlineData("AI-P021-DEEPSEEK", "deepseek-flash", "none", 32)]
    public void Ai_connectivity_models_use_fixed_effort_requests_and_exact_model_validation(
        string caseId, string model, string? effort, int maxTokens)
    {
        var item = Assert.Single(BlackboxCaseCatalog.AiConnectivityCases, item => item.CaseId == caseId);
        var request = item.BuildRequest(new BlackboxOptions());
        using var payload = System.Text.Json.JsonDocument.Parse(request.JsonBody!);
        Assert.Equal(model, payload.RootElement.GetProperty("model").GetString());
        Assert.Equal("回复 OK", payload.RootElement.GetProperty("input").GetString());
        Assert.Equal(maxTokens, payload.RootElement.GetProperty("max_output_tokens").GetInt32());
        Assert.False(payload.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal(BlackboxAuthority.ApprovedAiService, request.Authority);
        Assert.Equal(model == "deepseek-flash" ? AiApiKeyProvider.DeepSeek : AiApiKeyProvider.OpenAi,
            request.CredentialProvider);
        Assert.True(request.TimeoutSeconds >= (effort is null ? 30 : 90));
        if (effort is null) Assert.False(payload.RootElement.TryGetProperty("reasoning", out _));
        else Assert.Equal(effort, payload.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());

        var json = $"{{\"id\":\"resp_secret\",\"model\":\"{model}\",\"status\":\"completed\",\"output\":[{{\"type\":\"message\",\"content\":[{{\"type\":\"output_text\",\"text\":\"OK\"}}]}}]}}";
        var passed = BlackboxResponseValidator.Validate(caseId, new BlackboxResponse(true, 200, "application/json", json.Length, json));
        Assert.Equal(BlackboxRunState.PASSED, passed.State);
        Assert.Contains($"model={model}", passed.Evidence ?? []);
        Assert.DoesNotContain("resp_secret", string.Join(" ", passed.Evidence ?? []));

        var wrongModel = json.Replace(model, "gpt-other", StringComparison.Ordinal);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            new BlackboxResponse(true, 200, "application/json", wrongModel.Length, wrongModel)).State);

        var sse = $"event: response.completed\ndata: {{\"response\":{{\"model\":\"{model}\"}}}}\n\n";
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(caseId,
            new BlackboxResponse(true, 200, "text/event-stream", sse.Length, sse)).State);
        var echoed = $"event: response.completed\ndata: {{\"output_text\":\"{model}\",\"model\":\"gpt-other\"}}\n\n";
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            new BlackboxResponse(true, 200, "text/event-stream", echoed.Length, echoed)).State);
        var crossed = $"event: response.created\ndata: {{\"model\":\"{model}\"}}\n\nevent: response.completed\ndata: {{\"response\":{{\"model\":\"gpt-other\"}}}}\n\n";
        var crossedResult = BlackboxResponseValidator.Validate(caseId,
            new BlackboxResponse(true, 200, "text/event-stream", crossed.Length, crossed));
        Assert.Equal(BlackboxRunState.FAILED, crossedResult.State);
        Assert.Contains("completion_model=gpt-other", crossedResult.Evidence ?? []);
        Assert.DoesNotContain(model, string.Join(" ", crossedResult.Evidence ?? []));

        var nestedDecoy = $"event: response.completed\ndata: {{\"response\":{{\"model\":\"gpt-other\"}},\"metadata\":{{\"model\":\"{model}\"}}}}\n\n";
        var nestedDecoyResult = BlackboxResponseValidator.Validate(caseId,
            new BlackboxResponse(true, 200, "text/event-stream", nestedDecoy.Length, nestedDecoy));
        Assert.Equal(BlackboxRunState.FAILED, nestedDecoyResult.State);
        Assert.Contains("completion_model=gpt-other", nestedDecoyResult.Evidence ?? []);
    }

    [Fact]
    public void Deepseek_connectivity_uses_the_official_responses_model_not_chat_completions_name()
    {
        var item = Assert.Single(BlackboxCaseCatalog.AiConnectivityCases,
            candidate => candidate.CaseId == "AI-P021-DEEPSEEK");
        var request = item.BuildRequest(new BlackboxOptions());

        Assert.Equal("deepseek-flash", BlackboxCaseCatalog.AiConnectivityModels[item.CaseId].Model);
        Assert.DoesNotContain("deepseek-chat", request.JsonBody!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Non_streaming_ai_response_requires_completed_message_output()
    {
        const string body = "{\"id\":\"resp_123\",\"model\":\"deepseek-flash\",\"status\":\"incomplete\",\"output\":[{\"type\":\"reasoning\"}]}";
        var result = BlackboxResponseValidator.Validate("AI-P021-DEEPSEEK",
            new BlackboxResponse(true, 200, "application/json", body.Length, body));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, item => item.Name == "response_status_completed" && !item.Passed);
        Assert.Contains(result.Assertions, item => item.Name == "output_message_present" && !item.Passed);
    }

    [Fact]
    public void Astra_completion_routed_to_luna_is_not_counted_as_astra_connectivity()
    {
        const string body = "event: response.completed\ndata: {\"response\":{\"model\":\"gpt-5.6-luna\"}}\n\n";
        var result = BlackboxResponseValidator.Validate("AI-P021-GPT-6-ASTRA",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains("completion_model=gpt-5.6-luna", result.Evidence ?? []);
    }

    [Fact]
    public void Deepseek_completion_model_is_safe_to_expose_in_failure_evidence()
    {
        const string body = "event: response.completed\ndata: {\"response\":{\"model\":\"deepseek-reasoner\"}}\n\n";
        var result = BlackboxResponseValidator.Validate("AI-P021-DEEPSEEK",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains("completion_model=deepseek-reasoner", result.Evidence ?? []);
    }

    [Fact]
    public void Ai_completion_model_must_belong_to_completed_response_not_metadata()
    {
        const string body = "event: response.completed\ndata: {\"response\":{\"model\":\"gpt-5.6-luna\",\"status\":\"completed\"},\"metadata\":{\"model\":\"gpt-6-astra\"}}\n\n";
        var result = BlackboxResponseValidator.Validate("AI-P021-GPT-6-ASTRA",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains("completion_model=gpt-5.6-luna", result.Evidence ?? []);
    }

    [Fact]
    public void Ai_completion_rejects_response_with_conflicting_nonterminal_status()
    {
        const string body = "event: response.completed\ndata: {\"response\":{\"model\":\"gpt-6-astra\",\"status\":\"in_progress\"}}\n\n";
        var result = BlackboxResponseValidator.Validate("AI-P021-GPT-6-ASTRA",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body));

        Assert.Equal(BlackboxRunState.FAILED, result.State);
    }

    [Fact]
    public void Skill_package_validator_checks_zip_size_hash_and_filename()
    {
        var hash = new string('a', 64);
        var response = new BlackboxResponse(true, 200, "application/zip", 12, string.Empty,
            ContentDispositionAttachment: true, ContentDispositionFileName: "Revit-Command-Skill.zip",
            HasNoSniff: true, HasNoReferrer: true, HasNoIndex: true, HasNoStore: true,
            DeclaredContentLength: 12, ArtifactMarkerValid: true, ZipReadable: true,
            ZipEntriesSafe: true, ZipContainsTemplate: true, ZipContainsReadme: true,
            ArtifactSha256: hash);
        var result = BlackboxResponseValidator.Validate("R2-P020-SKILL-PACKAGE", response,
            expectedSkillPackageSizeBytes: 12, expectedSkillPackageSha256: hash,
            expectedSkillPackageFileName: "Revit-Command-Skill.zip", expectedSkillPackageContentType: "application/zip");
        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Ai_orchestration_validator_requires_exact_two_ordered_calls()
    {
        var body = "event:message\ndata:{\"type\":\"ai_plan\",\"steps\":[1,2]}\n\n" +
                   "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"args\":{}},\"status\":\"completed\"}\n\n" +
                   "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"args\":{}},\"status\":\"completed\"}\n\n" +
                   "event:assistant\ndata:{\"text\":\"summary\"}\n\n" + "event:conversation_id\ndata:{\"conversation_id\":\"conv-test-01\"}\n\n" + "event:done\ndata:{}\n";
        var response = new BlackboxResponse(true, 200, "text/event-stream", body.Length, body);
        var result = BlackboxResponseValidator.Validate("A1-P016-ORCHESTRATION", response,
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");
        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Ai_orchestration_rejects_retry_events()
    {
        const string body = "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\"},\"status\":\"completed\"}\n\n" +
                            "event:retry\ndata:{}\n\n" +
                            "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\"},\"status\":\"completed\"}\n\n" +
                            "event:assistant\ndata:{\"text\":\"summary\"}\n\n" +
                            "event:conversation_id\ndata:{\"conversation_id\":\"conv-test-01\"}\n\n" +
                            "event:done\ndata:{}\n";
        var result = BlackboxResponseValidator.Validate(
            "A1-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "retry_absent" && !assertion.Passed);
    }

    [Fact]
    public void Ai_orchestration_accepts_event_named_command_run_with_nested_result()
    {
        const string body = "event:ai_plan\ndata:{\"steps\":[\"command/run\"]}\n\n" +
            "event:command/run\ndata:{\"result\":{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"status\":\"completed\"}}\n\n" +
            "event:command/run\ndata:{\"result\":{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"status\":\"completed\"}}\n\n" +
            "event:assistant\ndata:{\"role\":\"assistant\",\"text\":\"summary\"}\n\n" +
            "event:done\ndata:{\"conversation_id\":\"conv-real-01\"}\n";

        var result = BlackboxResponseValidator.Validate("A1-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.True(result.State == BlackboxRunState.PASSED, string.Join(",", result.Assertions.Select(item => $"{item.Name}={item.Passed}")));
        Assert.Contains(result.Assertions, assertion => assertion.Name == "exactly_two_command_run_calls" && assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "command_run_completed_results" && assertion.Passed);
    }

    [Fact]
    public void Ai_orchestration_accepts_product_run_command_envelope_and_text_events()
    {
        const string body = "event:ai_plan\ndata:{\"ok\":true,\"endpoint\":\"command/ai_plan\",\"result\":{\"commands\":[{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\"},{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\"}]}}\n\n" +
            "event:run_command\ndata:{\"ok\":true,\"endpoint\":\"command/run\",\"result\":{\"status\":\"completed\",\"content\":[{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\"}]}}\n\n" +
            "event:run_command\ndata:{\"ok\":true,\"endpoint\":\"command/run\",\"result\":{\"status\":\"completed\",\"content\":[{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\"}]}}\n\n" +
            "event:text\ndata:{\"text\":\"完成\"}\n\n" +
            "event:done\ndata:{\"conversation\":{\"id\":\"conv-product-01\"}}\n";

        var result = BlackboxResponseValidator.Validate("A1-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Ai_orchestration_allows_assistant_stream_before_command_calls()
    {
        const string body = "event:assistant\ndata:{\"text\":\"准备执行\"}\n\n" +
            "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:assistant\ndata:{\"text\":\"完成\"}\n\n" +
            "event:done\ndata:{}\n";

        var result = BlackboxResponseValidator.Validate(
            "A2-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "approved_command_order" && assertion.Passed);
    }

    [Fact]
    public void Ai_orchestration_does_not_require_conversation_id_in_sse()
    {
        const string body = "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:assistant\ndata:{\"text\":\"完成\"}\n\n" +
            "event:done\ndata:{}\n";

        var result = BlackboxResponseValidator.Validate(
            "A2-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.DoesNotContain(result.Assertions, assertion =>
            assertion.Name is "conversation_id_present" or "conversation_present");
    }

    [Fact]
    public void Ai_orchestration_accepts_terminal_event_without_data_frame()
    {
        const string body = "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:command/run\ndata:{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"status\":\"completed\"}\n\n" +
            "event:assistant\ndata:{\"text\":\"完成\"}\n\n" +
            "event:done\n";

        var result = BlackboxResponseValidator.Validate(
            "A2-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "approved_command_order" && assertion.Passed);
    }

    [Fact]
    public void Ai_orchestration_uses_raw_wire_order_when_data_only_frames_hide_terminal_index()
    {
        const string body = "data: {\"type\":\"command/run\",\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"status\":\"completed\"}\n\n" +
                            "data: {\"type\":\"command/run\",\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\",\"status\":\"completed\"}\n\n" +
                            "data: {\"type\":\"assistant\",\"text\":\"完成\"}\n\n" +
                            "event:done\n";

        var result = BlackboxResponseValidator.Validate(
            "A2-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "approved_command_order" && assertion.Passed);
    }

    [Fact]
    public void Ai_orchestration_rejects_third_command_run()
    {
        const string body = "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\"},\"status\":\"completed\"}\n\n" +
            "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetCurrentViewInfoCommand\"},\"status\":\"completed\"}\n\n" +
            "event:message\ndata:{\"tool\":\"command/run\",\"arguments\":{\"command_id\":\"revit.Copilot.Context.GetViewVisibleCategoriesCommand\"},\"status\":\"completed\"}\n\n" +
            "event:assistant\ndata:{\"text\":\"summary\"}\n\n" +
            "event:done\ndata:{\"conversation_id\":\"conv-real-02\"}\n";

        var result = BlackboxResponseValidator.Validate("A1-P016-ORCHESTRATION",
            new BlackboxResponse(true, 200, "text/event-stream", body.Length, body),
            expectedSecondCommandId: "revit.Copilot.Context.GetCurrentViewInfoCommand");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "exactly_two_command_run_calls" && !assertion.Passed);
    }

    [Fact]
    public void Registry_rejects_second_command_with_required_input_or_non_object_output()
    {
        var body = "{\"ok\":true,\"total\":2,\"commands\":[" +
                   "{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"name\":\"Document\",\"software\":\"Revit\",\"availability\":\"online\",\"plugin_name\":\"p\",\"plugin_display_name\":\"p\",\"plugin_version\":\"1\",\"plugin_is_built_in\":true,\"registration_status\":\"registered\",\"is_destructive\":false,\"input_schema\":{\"type\":\"object\"},\"output_schema\":{\"type\":\"object\",\"properties\":{\"document_title\":{\"type\":\"string\"},\"revit_version\":{\"type\":\"string\"},\"active_view\":{\"type\":\"string\"}},\"required\":[\"document_title\",\"revit_version\",\"active_view\"]}}," +
                   "{\"command_id\":\"revit.command.1\",\"name\":\"Write\",\"software\":\"Revit\",\"availability\":\"online\",\"plugin_name\":\"p\",\"plugin_display_name\":\"p\",\"plugin_version\":\"1\",\"plugin_is_built_in\":true,\"registration_status\":\"registered\",\"is_destructive\":false,\"input_schema\":{\"type\":\"object\",\"required\":[\"id\"]},\"output_schema\":{\"type\":\"string\"}}]}";
        var result = BlackboxResponseValidator.Validate("E3-P011-REGISTRY", TestResponses.Json(200, body), expectedSecondCommandId: "revit.command.1");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "second_readonly_command_approved" && !assertion.Passed);
    }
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
            var result = BlackboxResponseValidator.Validate(item.Key, item.Value, "2019");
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
    public void Executor_requires_revit_2019_last_seen_and_online_state_but_not_a_fixed_executor_version()
    {
        var wrongVersion = TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2024","executor_version":"2.0.2","last_seen_at":"not-a-time","commands_version":3}""");

        var result = BlackboxResponseValidator.Validate("E2-01", wrongVersion, "2019");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "revit_version_expected" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "last_seen_at_valid" && !assertion.Passed);
    }

    [Fact]
    public void Executor_accepts_software_array_and_any_observed_executor_version()
    {
        var response = TestResponses.Json(200, """{"ok":true,"software":["AutoCAD","Revit"],"executors":[{"online":true}],"software_version":"2019","executor_version":"2.0.3","last_seen_at":"2026-08-24T00:00:00Z","commands_version":3}""");

        var result = BlackboxResponseValidator.Validate("E2-01", response, "2019");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Executor_status_uses_online_boolean_and_does_not_treat_connection_time_as_freshness()
    {
        var response = TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2019","executor_version":"2.0.11","last_seen_at":"2026-09-24T10:46:38+08:00","commands_version":1790217998}""");

        var result = BlackboxResponseValidator.Validate(
            "E3-P010-STATUS",
            response,
            "2019");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.DoesNotContain(result.Assertions, assertion => assertion.Name == "last_seen_at_fresh");
        Assert.Contains(result.Assertions, assertion => assertion.Name == "executor_online" && assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "last_seen_at_valid" && assertion.Passed);
    }

    [Fact]
    public void Executor_status_rejects_offline_executor_even_when_connection_time_is_valid()
    {
        var response = TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":false}],"software_version":"2019","executor_version":"2.0.12","last_seen_at":"2026-09-28T09:00:00Z","commands_version":3}""");

        var result = BlackboxResponseValidator.Validate("E3-P010-STATUS", response, "2019");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "executor_online" && !assertion.Passed);
        Assert.Contains(result.Assertions, assertion => assertion.Name == "last_seen_at_valid" && assertion.Passed);
        Assert.DoesNotContain(result.Assertions, assertion => assertion.Name == "last_seen_at_fresh");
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

    [Fact]
    public void Conversation_messages_require_structured_user_and_assistant_roles()
    {
        var misleading = TestResponses.Json(200,
            "{\"messages\":[{\"text\":\"user and assistant are words, not roles\"}]}");
        var structured = TestResponses.Json(200,
            "{\"messages\":[{\"role\":\"user\"},{\"role\":\"assistant\"}]}");

        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("A2-P018-MESSAGES", misleading, expectedConversationId: "conv-new").State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("A2-P018-MESSAGES", structured, expectedConversationId: "conv-new").State);
    }

    [Fact]
    public void Conversation_list_and_messages_do_not_duplicate_binding_assertions()
    {
        var list = BlackboxResponseValidator.Validate("A2-P017-CONVERSATIONS-AFTER",
            TestResponses.Json(200, "{\"conversations\":[]}"));
        var messages = BlackboxResponseValidator.Validate("A2-P018-MESSAGES",
            TestResponses.Json(200, "{\"messages\":[{\"role\":\"user\"},{\"role\":\"assistant\"}]}"));

        Assert.DoesNotContain(list.Assertions, assertion => assertion.Name == "conversation_present");
        Assert.DoesNotContain(messages.Assertions, assertion => assertion.Name == "conversation_present");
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
