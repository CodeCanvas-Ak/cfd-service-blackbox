namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxResponseValidatorTests
{
    [Fact]
    public void Foundation_happy_responses_pass_all_eight_cases()
    {
        var responses = new Dictionary<string, BlackboxResponse>
        {
            ["P0-01"] = TestResponses.Html(200),
            ["P0-02"] = TestResponses.Html(200),
            ["P0-03"] = TestResponses.Installer(),
            ["P0-04"] = TestResponses.Json(200, """{"latest_version":"1.0.13","update_available":true,"package_url":"/static/updates/setup.exe","package_size":1234,"integrity":{"sha256":"redacted"}}"""),
            ["P0-05"] = TestResponses.Json(200, """{"status":"running","active_agents":0}"""),
            ["P0-06"] = TestResponses.Json(200, """{"ok":true,"endpoint":"system/ping","result":{"status":"ok"}}"""),
            ["P0-07"] = TestResponses.Json(404, """{"ok":false,"error":"unknown endpoint"}"""),
            ["P0-08"] = TestResponses.Json(400, """{"error":"missing X-Device-MAC","provider_key":null,"api_key":""}""")
        };

        foreach (var item in responses)
        {
            var result = BlackboxResponseValidator.Validate(item.Key, item.Value, "1.0.13");
            Assert.Equal(BlackboxRunState.PASSED, result.State);
        }
    }

    [Fact]
    public void P004_requires_integrity_metadata_without_persisting_values()
    {
        var response = TestResponses.Json(200, """{"latest_version":"1.0.13","update_available":true,"package_url":"secret-url","package_size":1}""");

        var result = BlackboxResponseValidator.Validate("P0-04", response, "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, item => item.Name == "integrity_metadata_present" && !item.Passed);
        Assert.DoesNotContain("secret-url", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_json_is_a_failed_contract_not_runner_error()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-05",
            TestResponses.Json(200, "{not-json"),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Equal("RESPONSE_JSON_INVALID", result.Code);
    }

    [Fact]
    public void Wrong_content_type_fails_html_contract()
    {
        var response = new BlackboxResponse(true, 200, "application/json", 12, "{}");

        var result = BlackboxResponseValidator.Validate("P0-01", response, "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
    }

    [Fact]
    public void Timeout_and_connection_failures_are_inconclusive()
    {
        var timeout = BlackboxResponseValidator.Validate("P0-01", TestResponses.Timeout(), "1.0.13");
        var connection = BlackboxResponseValidator.Validate(
            "P0-01",
            new BlackboxResponse(false, null, null, 0, string.Empty, "TARGET_CONNECTION_FAILED", "HttpRequestException"),
            "1.0.13");

        Assert.Equal(BlackboxRunState.INCONCLUSIVE, timeout.State);
        Assert.Equal(BlackboxRunState.INCONCLUSIVE, connection.State);
    }

    [Fact]
    public void Missing_device_response_with_non_empty_key_fails_closed()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-08",
            TestResponses.Json(400, """{"error":"missing X-Device-MAC","provider_key":"leaked"}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Evidence!, item => item.Contains("sensitive_field:$.provider_key;kind=non_empty_string", StringComparison.Ordinal));
        Assert.DoesNotContain("leaked", string.Join("\n", result.Evidence!), StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_device_response_allows_non_secret_provider_metadata()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-08",
            TestResponses.Json(400, """{"error":"missing X-Device-MAC","provider":"default","provider_key":null}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Missing_device_response_checks_nested_secret_fields()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-08",
            TestResponses.Json(400, """{"error":"missing X-Device-MAC","settings":{"apiKey":"leaked"}}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Evidence!, item => item.Contains("sensitive_field:$.settings.apiKey;kind=non_empty_string", StringComparison.Ordinal));
        Assert.DoesNotContain("leaked", string.Join("\n", result.Evidence!), StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_device_response_allows_known_boolean_key_metadata_flags()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-08",
            TestResponses.Json(400, """{"error":"missing X-Device-MAC","has_deepseek_key":true,"has_jez_key":false,"needs_key":true}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
        Assert.Empty(result.Evidence!);
    }

    [Fact]
    public void Missing_device_response_does_not_allow_arbitrary_boolean_key_fields()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-08",
            TestResponses.Json(400, """{"error":"missing X-Device-MAC","unknown_key":true}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Evidence!, item => item.Contains("sensitive_field:$.unknown_key;kind=boolean", StringComparison.Ordinal));
    }

    [Fact]
    public void Readonly_p1_responses_validate_fixed_contracts()
    {
        var responses = new Dictionary<string, BlackboxResponse>
        {
            ["P1-01"] = TestResponses.Json(200, """{"ok":true,"endpoint":"system/software","result":{"software":"Revit","version":"2026","commands_version":3}}"""),
            ["P1-02"] = TestResponses.Json(200, """{"ok":true,"endpoint":"command/list","result":{"total":1,"commands":[{"id":"revit.Copilot.Context.GetCurrentDocumentInfoCommand"}]}}"""),
            ["P1-03"] = TestResponses.Json(200, """{"ok":true,"endpoint":"command/search","result":{"total":0,"results":[]}}"""),
            ["P1-04"] = TestResponses.Json(200, """{"ok":true,"endpoint":"command/schema","result":{"schema":{"type":"object"},"command_id":"revit.Copilot.Context.GetCurrentDocumentInfoCommand"}}"""),
            ["P1-05"] = TestResponses.Installer(bytes: 4096)
        };

        foreach (var item in responses)
        {
            var result = BlackboxResponseValidator.Validate(item.Key, item.Value, "1.0.13");
            Assert.Equal(BlackboxRunState.PASSED, result.State);
        }
    }

    [Fact]
    public void Readonly_p1_rejects_non_json_agent_response_and_zero_length_template()
    {
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("P1-02", TestResponses.Html(200), "1.0.13").State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("P1-05", TestResponses.Installer(bytes: 0), "1.0.13").State);
    }

    [Fact]
    public void Readonly_p1_diagnoses_missing_executor_metadata_without_relaxing_contract()
    {
        var result = BlackboxResponseValidator.Validate(
            "P1-01",
            TestResponses.Json(200, """{"ok":true,"endpoint":"system/software","result":{}}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Equal("EXECUTOR_METADATA_MISSING", result.Code);
        Assert.Contains("Executor", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Assertions, item => item.Name == "software_present" && !item.Passed);
        Assert.Contains(result.Assertions, item => item.Name == "version_present" && !item.Passed);
        Assert.Contains(result.Assertions, item => item.Name == "commands_version_positive" && !item.Passed);
    }

    [Fact]
    public void Readonly_p1_diagnoses_empty_command_registry_without_relaxing_contract()
    {
        var result = BlackboxResponseValidator.Validate(
            "P1-02",
            TestResponses.Json(200, """{"ok":true,"endpoint":"command/list","result":{"total":0,"commands":[]}}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Equal("COMMAND_REGISTRY_EMPTY", result.Code);
        Assert.Contains("Registry", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Assertions, item => item.Name == "results_non_empty" && !item.Passed);
    }

    [Fact]
    public void Readonly_schema_requires_the_fixed_command_id()
    {
        var result = BlackboxResponseValidator.Validate(
            "P1-04",
            TestResponses.Json(200, """{"ok":true,"result":{"schema":{"type":"object"},"command_id":"other.command"}}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, item => item.Name == "command_id_matches_fixed" && !item.Passed);
    }

    [Fact]
    public void Executor_status_requires_online_executor_and_versions()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-09",
            TestResponses.Json(200, """{"ok":true,"software":"Revit","executors":[{"online":true}],"software_version":"2026","executor_version":"1.0.13","commands_version":3}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Capabilities_list_requires_an_online_command()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-10",
            TestResponses.Json(200, """{"ok":true,"total":1,"commands":[{"id":"read-only","online":true}]}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Capabilities_list_rejects_empty_registry()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-10",
            TestResponses.Json(200, """{"ok":true,"total":0,"commands":[]}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Contains(result.Assertions, item => item.Name == "online_command_present" && !item.Passed);
    }

    [Fact]
    public void Readonly_command_execution_requires_completed_result_summary()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-11",
            TestResponses.Json(200, """{"ok":true,"request_id":"req-1","wait":true,"result":{"status":"completed","document":{"name":"copy"},"revit_version":"2026","active_view":"Level 1"}}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.PASSED, result.State);
    }

    [Fact]
    public void Readonly_command_execution_diagnoses_missing_target_endpoint()
    {
        var result = BlackboxResponseValidator.Validate(
            "P0-11",
            TestResponses.Json(404, """{"error":"Not Found"}"""),
            "1.0.13");

        Assert.Equal(BlackboxRunState.FAILED, result.State);
        Assert.Equal("COMMAND_EXECUTION_ENDPOINT_MISSING", result.Code);
    }
}
