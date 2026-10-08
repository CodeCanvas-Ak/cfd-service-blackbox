using System.Text.Json;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Execution;

namespace CFDServiceBlackbox.Tests;

public sealed class AuthenticatedMonitorStatusTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfd-auth-monitor-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Missing_status_is_not_configured_and_contains_no_external_data()
    {
        var reader = CreateReader();

        var status = await reader.ReadAsync();

        Assert.Equal(AuthenticatedMonitorResultNames.NotConfigured, status.Result);
        Assert.Null(status.ObservedAtUtc);
        Assert.Equal("尚无可验证的认证监测脱敏摘要。", status.RedactedSummary);
    }

    [Fact]
    public async Task Controlled_projection_round_trips_exactly()
    {
        WriteStatus(new
        {
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            schema_version = 1,
            result = AuthenticatedMonitorResultNames.Pass,
            utc_time = "2026-09-09T09:10:11.123Z",
            request_id = "auth_0123456789abcdef0123456789abcdef",
            failure_stage = "",
            redacted_summary = "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。",
            target_accessed = true,
            profile_configured = true,
            session_state = AuthenticatedMonitorSessionStates.Authenticated,
            unauthenticated_gate_checked = false,
            unauthenticated_gate_passed = false,
            authenticated_floating_checked = true,
            authenticated_floating_visible = true,
            authenticated = true,
            account_present = true,
            device_present = true,
            ai_request_sent = true,
            sse_started = true,
            terminal_received = true,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = true
        });

        var status = await CreateReader().ReadAsync();

        Assert.Equal(AuthenticatedMonitorResultNames.Pass, status.Result);
        Assert.Equal(DateTimeOffset.Parse("2026-09-09T09:10:11.123Z"), status.ObservedAtUtc);
        Assert.Null(status.FailureStage);
        Assert.True(status.TargetAccessed);
        Assert.True(status.ProfileConfigured);
        Assert.Equal(AuthenticatedMonitorSessionStates.Authenticated, status.SessionState);
        Assert.True(status.Surface.AuthenticatedFloatingChecked);
        Assert.True(status.Surface.AuthenticatedFloatingVisible);
        Assert.True(status.Identity.Authenticated);
        Assert.True(status.Identity.AccountPresent);
        Assert.True(status.Identity.DevicePresent);
        Assert.True(status.Ai.RequestSent);
        Assert.True(status.Ai.SseStarted);
        Assert.True(status.Ai.TerminalReceived);
        Assert.False(status.Ai.ToolCallDetected);
        Assert.False(status.Ai.ProviderOrKeyInputRequired);
        Assert.True(status.Ai.ConversationRestored);
    }

    [Fact]
    public async Task Authenticated_session_gate_remains_usable_when_floating_ui_is_only_supplementary()
    {
        WriteStatus(new
        {
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            schema_version = 1,
            result = AuthenticatedMonitorResultNames.Pass,
            utc_time = "2026-09-09T09:10:11.123Z",
            request_id = "auth_0123456789abcdef0123456789abcdef",
            failure_stage = "",
            redacted_summary = "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。",
            target_accessed = true,
            profile_configured = true,
            session_state = AuthenticatedMonitorSessionStates.Authenticated,
            unauthenticated_gate_checked = false,
            unauthenticated_gate_passed = false,
            authenticated_floating_checked = true,
            authenticated_floating_visible = false,
            authenticated = true,
            account_present = true,
            device_present = true,
            ai_request_sent = true,
            sse_started = true,
            terminal_received = true,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = true
        });

        var status = await CreateReader().ReadAsync();

        Assert.True(status.IsAuthenticatedSessionUsable);
        Assert.False(status.Surface.AuthenticatedFloatingVisible);
    }

    [Fact]
    public async Task Production_reader_rejects_an_expired_authenticated_summary()
    {
        WriteStatus(Document(utcTime: "2026-09-09T09:10:11.123Z"));
        var clock = new FixedTimeProvider(DateTimeOffset.Parse("2026-09-09T09:11:00Z"));

        var status = await new AuthenticatedMonitorStatusReader(
            _root,
            clock,
            TimeSpan.FromSeconds(30)).ReadAsync();

        Assert.Equal(AuthenticatedMonitorResultNames.ReauthenticationRequired, status.Result);
        Assert.Equal(AuthenticatedMonitorSessionStates.ReauthenticationRequired, status.SessionState);
        Assert.False(status.IsAuthenticatedSessionUsable);
        Assert.Equal("认证监测摘要已过期；需要重新验证当前 Session。", status.RedactedSummary);
    }

    [Fact]
    public async Task Reauthentication_projection_round_trips_without_ai_request()
    {
        WriteStatus(new
        {
            schema_version = 1,
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            result = AuthenticatedMonitorResultNames.ReauthenticationRequired,
            utc_time = "2026-09-09T10:20:09.107Z",
            request_id = "auth_519b5b1f46d34c49b7cfc46188ef1dff",
            failure_stage = "SSO Session",
            redacted_summary = "当前 Profile 未建立有效认证 Session；未执行受保护 AI 请求。",
            target_accessed = true,
            profile_configured = true,
            session_state = AuthenticatedMonitorSessionStates.ReauthenticationRequired,
            unauthenticated_gate_checked = true,
            unauthenticated_gate_passed = true,
            authenticated_floating_checked = false,
            authenticated_floating_visible = false,
            authenticated = false,
            account_present = false,
            device_present = false,
            ai_request_sent = false,
            sse_started = false,
            terminal_received = false,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = false
        });

        var status = await CreateReader().ReadAsync();

        Assert.Equal(AuthenticatedMonitorResultNames.ReauthenticationRequired, status.Result);
        Assert.Equal(AuthenticatedMonitorSessionStates.ReauthenticationRequired, status.SessionState);
        Assert.True(status.TargetAccessed);
        Assert.True(status.ProfileConfigured);
        Assert.False(status.Ai.RequestSent);
        Assert.True(status.Surface.UnauthenticatedGatePassed);
    }

    [Theory]
    [InlineData(0, "HEALTHY")]
    [InlineData(90, "HEALTHY")]
    [InlineData(91, "UNKNOWN")]
    [InlineData(-1, "UNKNOWN")]
    public async Task Session_verification_is_read_only_and_does_not_rewrite_expired_monitor_evidence(int ageSeconds, string expectedState)
    {
        var now = DateTimeOffset.Parse("2026-10-08T06:00:00Z");
        WriteStatus(Document(utcTime: now.AddHours(-1).ToString("O")));
        var transport = new FakeBlackboxTransport(_ => TestResponses.Json(200,
            "{\"authenticated\":true,\"account\":{},\"device_id\":\"test-device\"}"));
        var validator = new AuthenticatedBrowserSessionValidator(transport, new FixedTimeProvider(now.AddSeconds(-ageSeconds)));
        Assert.True(await validator.ValidateAsync());
        var reader = new AuthenticatedMonitorStatusReader(_root, new FixedTimeProvider(now), TimeSpan.FromSeconds(30), validator);

        var status = await reader.ReadAsync();

        Assert.Equal(expectedState, status.SessionVerification!.State);
        Assert.Equal(AuthenticatedMonitorResultNames.ReauthenticationRequired, status.Result);
        Assert.False(status.IsAuthenticatedSessionUsable);
        Assert.False(status.Ai.RequestSent);
        Assert.Single(transport.Requests);
        var json = JsonSerializer.Serialize(status);
        Assert.DoesNotContain("test-device", json);
        Assert.DoesNotContain("/api/me", json);
    }

    [Fact]
    public async Task Invalid_login_entry_uses_the_public_error_session_state()
    {
        WriteStatus(new
        {
            schema_version = 1,
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            result = AuthenticatedMonitorResultNames.Fail,
            utc_time = "2026-09-09T10:21:09.107Z",
            request_id = "auth_619b5b1f46d34c49b7cfc46188ef1dff",
            failure_stage = "SSO Session",
            redacted_summary = "登录入口不唯一或不可操作；未执行受保护 AI 请求。",
            target_accessed = true,
            profile_configured = true,
            session_state = AuthenticatedMonitorSessionStates.Error,
            unauthenticated_gate_checked = true,
            unauthenticated_gate_passed = true,
            authenticated_floating_checked = false,
            authenticated_floating_visible = false,
            authenticated = false,
            account_present = false,
            device_present = false,
            ai_request_sent = false,
            sse_started = false,
            terminal_received = false,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = false
        });

        var status = await CreateReader().ReadAsync();

        Assert.Equal(AuthenticatedMonitorResultNames.Fail, status.Result);
        Assert.Equal(AuthenticatedMonitorSessionStates.Error, status.SessionState);
        Assert.True(status.Surface.UnauthenticatedGatePassed);
    }

    [Theory]
    [InlineData("Not authorized", "认证监测授权", "本轮认证浏览器监测未获得显式本地授权；未访问目标。", "NOT_AUTHORIZED")]
    [InlineData("Deferred by design", "认证监测计划", "本轮认证浏览器监测按明确计划延期；未访问目标。", "NOT_CHECKED")]
    public async Task Explicit_local_gate_results_round_trip_without_target_access(
        string result,
        string stage,
        string summary,
        string sessionState)
    {
        WriteStatus(new
        {
            schema_version = 1,
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            result,
            utc_time = "2026-09-09T09:10:11.123Z",
            request_id = "auth_0123456789abcdef0123456789abcdef",
            failure_stage = stage,
            redacted_summary = summary,
            target_accessed = false,
            profile_configured = false,
            session_state = sessionState,
            unauthenticated_gate_checked = false,
            unauthenticated_gate_passed = false,
            authenticated_floating_checked = false,
            authenticated_floating_visible = false,
            authenticated = false,
            account_present = false,
            device_present = false,
            ai_request_sent = false,
            sse_started = false,
            terminal_received = false,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = false
        });

        var status = await CreateReader().ReadAsync();

        Assert.Equal(result, status.Result);
        Assert.Equal(stage, status.FailureStage);
        Assert.Equal(sessionState, status.SessionState);
        Assert.False(status.TargetAccessed);
        Assert.False(status.ProfileConfigured);
    }

    [Theory]
    [InlineData("extra-property")]
    [InlineData("arbitrary-summary")]
    [InlineData("redacted-shaped-summary")]
    [InlineData("bad-request-id")]
    [InlineData("non-utc-time")]
    public async Task Invalid_or_uncontrolled_documents_fail_closed_without_echoing_content(string variant)
    {
        var secret = "REDACTED-" + "session-value";
        object value = variant switch
        {
            "extra-property" => new
            {
                monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
                schema_version = 1,
                result = "Pass",
                utc_time = "2026-09-09T09:10:11.123Z",
                request_id = "auth_0123456789abcdef0123456789abcdef",
                failure_stage = "",
                redacted_summary = "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。",
                target_accessed = true,
                profile_configured = true,
                session_state = AuthenticatedMonitorSessionStates.Authenticated,
                unauthenticated_gate_checked = false,
                unauthenticated_gate_passed = false,
                authenticated_floating_checked = true,
                authenticated_floating_visible = true,
                authenticated = true,
                account_present = true,
                device_present = true,
                ai_request_sent = true,
                sse_started = true,
                terminal_received = true,
                tool_call_detected = false,
                provider_or_key_input_required = false,
                conversation_restored = true,
                raw_response = secret
            },
            "arbitrary-summary" => Document(redactedSummary: "unexpected diagnostic detail"),
            "redacted-shaped-summary" => Document(redactedSummary: secret),
            "bad-request-id" => Document(requestId: "conversation-" + "redacted-id"),
            "non-utc-time" => Document(utcTime: "2026-09-09T17:10:11.123+08:00"),
            _ => throw new InvalidOperationException()
        };
        WriteStatus(value);

        var status = await CreateReader().ReadAsync();
        var serialized = JsonSerializer.Serialize(status);

        Assert.Equal(AuthenticatedMonitorResultNames.Fail, status.Result);
        Assert.Null(status.ObservedAtUtc);
        Assert.DoesNotContain(secret, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("unexpected diagnostic detail", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("conversation-" + "redacted-id", serialized, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private AuthenticatedMonitorStatusReader CreateReader() =>
        new(_root);

    private void WriteStatus(object value)
    {
        var directory = Path.Combine(_root, "runtime", "auth-monitor");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "status.json"), JsonSerializer.Serialize(value));
    }

    private static object Document(
        string requestId = "auth_0123456789abcdef0123456789abcdef",
        string utcTime = "2026-09-09T09:10:11.123Z",
        string redactedSummary = "SSO Session、/api/me、固定文字 AI 和正常 SSE 终止满足脱敏监测合同。") => new
        {
            schema_version = 1,
            monitor_name = AuthenticatedMonitorStatus.FixedMonitorName,
            result = "Pass",
            utc_time = utcTime,
            request_id = requestId,
            failure_stage = "",
            redacted_summary = redactedSummary,
            target_accessed = true,
            profile_configured = true,
            session_state = AuthenticatedMonitorSessionStates.Authenticated,
            unauthenticated_gate_checked = false,
            unauthenticated_gate_passed = false,
            authenticated_floating_checked = true,
            authenticated_floating_visible = true,
            authenticated = true,
            account_present = true,
            device_present = true,
            ai_request_sent = true,
            sse_started = true,
            terminal_received = true,
            tool_call_detected = false,
            provider_or_key_input_required = false,
            conversation_restored = true
        };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
