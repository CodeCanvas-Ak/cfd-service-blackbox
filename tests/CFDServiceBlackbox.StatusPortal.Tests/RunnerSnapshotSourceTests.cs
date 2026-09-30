using System.Net;
using System.Text.Json;
using CFDServiceBlackbox.StatusPortal;
using Xunit;

namespace CFDServiceBlackbox.StatusPortal.Tests;

public sealed class RunnerSnapshotSourceTests
{
    [Fact]
    public async Task Source_uses_only_the_fixed_loopback_get_endpoints()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:43120") };

        var snapshot = await new RunnerSnapshotSource(client).ReadAsync(default);

        Assert.Empty(snapshot.Runs);
        Assert.Equal(
            ["/api/auth-monitor/history", "/api/auth-monitor/status", "/api/metrics", "/api/runs?page_size=200", "/api/schedules", "/api/status"],
            handler.Requests.Order(StringComparer.Ordinal).ToArray());
        Assert.All(handler.Methods, method => Assert.Equal(HttpMethod.Get, method));
    }

    [Fact]
    public async Task Failed_read_is_not_retried()
    {
        var handler = new RecordingHandler(failMetrics: true);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:43120") };

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new RunnerSnapshotSource(client).ReadAsync(default));

        Assert.Equal(1, handler.Requests.Count(path => path == "/api/metrics"));
    }

    [Fact]
    public async Task Failed_authenticated_browser_read_does_not_invalidate_the_seven_checks()
    {
        var handler = new RecordingHandler(failAuthenticatedBrowser: true);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:43120") };

        var snapshot = await new RunnerSnapshotSource(client).ReadAsync(default);

        Assert.Null(snapshot.AuthenticatedBrowser);
        Assert.NotNull(snapshot.Status);
        Assert.NotNull(snapshot.Metrics);
        Assert.Empty(snapshot.Runs);
        Assert.Equal(1, handler.Requests.Count(path => path == "/api/auth-monitor/status"));
    }

    [Fact]
    public async Task Missing_required_backend_field_is_rejected_as_untrusted()
    {
        var handler = new RecordingHandler(omitEvidenceWarningCount: true);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:43120") };

        await Assert.ThrowsAsync<JsonException>(() =>
            new RunnerSnapshotSource(client).ReadAsync(default));
    }

    [Fact]
    public async Task History_is_read_through_the_fixed_cursor_until_complete()
    {
        var handler = new RecordingHandler(paginateHistory: true);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:43120") };

        var snapshot = await new RunnerSnapshotSource(client).ReadAsync(default);

        Assert.Equal(2, snapshot.Runs.Count);
        Assert.Contains("/api/runs?page_size=200&cursor=cursor-1", handler.Requests);
        Assert.Equal(2, handler.Requests.Count(path => path.StartsWith("/api/runs?", StringComparison.Ordinal)));
    }

    [Fact]
    public void Run_steps_deserialize_only_case_and_state()
    {
        const string json = """
            {
              "started_at_utc":"2026-09-07T00:00:00Z",
              "scenario_id":"service.blackbox.foundation.v3",
              "state":"FAILED",
              "provenance":{
                "run_origin":"MONITOR",
                "monitor_profile_id":"monitor-suite-v1",
                "monitor_request_id":"mon_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
              },
              "steps":[{
                "case_id":"F3-P001-LANDING",
                "state":"FAILED",
                "message":"SECRET_MESSAGE",
                "path":"/secret/path",
                "http_status":599,
                "observed_code":"SECRET_CODE",
                "response_body":"SECRET_BODY"
              }]
            }
            """;

        var run = JsonSerializer.Deserialize<RunnerRunSource>(json)!;
        var minimalJson = JsonSerializer.Serialize(run.Steps[0]);

        Assert.Equal("F3-P001-LANDING", run.Steps[0].CaseId);
        Assert.Equal("FAILED", run.Steps[0].State);
        Assert.DoesNotContain("SECRET_MESSAGE", minimalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("/secret/path", minimalJson, StringComparison.Ordinal);
        Assert.Contains("\"http_status\":599", minimalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET_CODE", minimalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET_BODY", minimalJson, StringComparison.Ordinal);
    }

    private sealed class RecordingHandler(
        bool failMetrics = false,
        bool omitEvidenceWarningCount = false,
        bool paginateHistory = false,
        bool failAuthenticatedBrowser = false) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public List<HttpMethod> Methods { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            Methods.Add(request.Method);
            if (failMetrics && path == "/api/metrics")
                return Task.FromResult(Json(HttpStatusCode.ServiceUnavailable, "{}"));
            if (failAuthenticatedBrowser && path == "/api/auth-monitor/status")
                return Task.FromResult(Json(HttpStatusCode.ServiceUnavailable, "{}"));

            var json = path switch
            {
                "/api/status" => "{\"service\":\"online\",\"state\":\"READY\",\"target_access_enabled\":false,\"target_service_configured\":false,\"readonly_access_enabled\":false,\"release_metadata_configured\":false,\"allow_executor_observation\":false,\"allow_command_tests\":false,\"ai_command_orchestration_enabled\":false,\"skill_package_enabled\":false}",
                "/api/auth-monitor/status" => "{\"result\":\"Not configured\",\"observed_at_utc\":null,\"target_accessed\":false,\"profile_configured\":false,\"session_state\":\"NOT_CHECKED\",\"surface\":{\"unauthenticated_gate_checked\":false,\"unauthenticated_gate_passed\":false,\"authenticated_floating_checked\":false,\"authenticated_floating_visible\":false},\"identity\":{\"authenticated\":false,\"account_present\":false,\"device_present\":false},\"ai\":{\"request_sent\":false,\"sse_started\":false,\"terminal_received\":false,\"tool_call_detected\":false,\"provider_or_key_input_required\":false,\"conversation_restored\":false},\"failure_stage\":null}",
                "/api/auth-monitor/history" => "{\"entries\":[]}",
                "/api/metrics" when omitEvidenceWarningCount => "{\"ready\":true,\"service_state\":\"READY\",\"schedule_suspended\":false}",
                "/api/metrics" => "{\"ready\":true,\"service_state\":\"READY\",\"evidence_warning_count\":0,\"schedule_suspended\":false}",
                "/api/runs?page_size=200" when paginateHistory => HistoryPage("run-page-1", "cursor-1", true),
                "/api/runs?page_size=200&cursor=cursor-1" when paginateHistory => HistoryPage("run-page-2", null, false),
                "/api/runs?page_size=200" => "{\"runs\":[],\"warnings\":[],\"next_cursor\":null,\"has_more\":false}",
                "/api/schedules" => "{\"schedules\":[]}",
                _ => throw new InvalidOperationException($"Unexpected request: {path}")
            };
            return Task.FromResult(Json(HttpStatusCode.OK, json));
        }

        private static string HistoryPage(string runId, string? nextCursor, bool hasMore) =>
            JsonSerializer.Serialize(new
            {
                runs = new[]
                {
                    new
                    {
                        run_id = runId,
                        scenario_id = "service.blackbox.foundation.v3",
                        state = "PASSED",
                        started_at_utc = "2026-09-07T00:00:00Z",
                        steps = Array.Empty<object>(),
                        provenance = (object?)null
                    }
                },
                warnings = Array.Empty<object>(),
                next_cursor = nextCursor,
                has_more = hasMore
            });

        private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
    }
}
