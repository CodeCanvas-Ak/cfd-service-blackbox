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
    }
}
