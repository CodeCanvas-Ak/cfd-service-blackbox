using CFDServiceBlackbox.Observability;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxRunManagerAuthenticationTests
{
    [Fact]
    public async Task Protected_run_revalidates_expired_monitor_evidence_before_creating_run()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "cfd-auth-refresh-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var options = new BlackboxOptions
            {
                BlackboxEnabled = true,
                TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
                AllowExecutorObservation = true,
                TestDeviceId = "device-for-test"
            };
            options.Normalize();
            var transport = new FakeBlackboxTransport(request => request.Path == "/api/me"
                ? TestResponses.Json(200, "{\"authenticated\":true,\"account\":{\"id\":\"account\"},\"device_id\":\"device\"}")
                : ExecutorResponseFor(request));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var statusReader = new SwitchingAuthMonitorStatusReader();
            var validator = new AuthenticatedBrowserSessionValidator(transport);
            var executor = new BlackboxScenarioExecutor(options, store, transport, authenticatedMonitor: statusReader, authenticatedSessionValidator: validator);
            await using var manager = new BlackboxRunManager(
                store,
                executor,
                options,
                authenticatedMonitor: statusReader,
                authenticatedSessionValidator: validator);

            var started = await manager.StartAsync(BlackboxScenarioIds.ExecutorReadOnly);

            Assert.True(started.Started);
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);
            Assert.NotEqual(BlackboxRunState.BLOCKED, terminal.State);
            Assert.NotEmpty(transport.Requests);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    [Fact]
    public async Task Protected_run_stays_fail_closed_when_revalidation_does_not_confirm_session()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "cfd-auth-refresh-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var options = new BlackboxOptions
            {
                BlackboxEnabled = true,
                TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
                AllowExecutorObservation = true,
                TestDeviceId = "device-for-test"
            };
            options.Normalize();
            var transport = new FakeBlackboxTransport(_ => TestResponses.Json(401, "{\"authenticated\":false}"));
            var store = new BlackboxEvidenceStore(testRoot);
            await store.InitializeAsync();
            var statusReader = new SwitchingAuthMonitorStatusReader();
            var validator = new AuthenticatedBrowserSessionValidator(transport);
            var executor = new BlackboxScenarioExecutor(options, store, transport, authenticatedMonitor: statusReader, authenticatedSessionValidator: validator);
            await using var manager = new BlackboxRunManager(
                store,
                executor,
                options,
                authenticatedMonitor: statusReader,
                authenticatedSessionValidator: validator);

            var started = await manager.StartAsync(BlackboxScenarioIds.ExecutorReadOnly);

            Assert.False(started.Started);
            Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", started.ErrorCode);
            Assert.Null(started.Run);
            Assert.Single(transport.Requests);
            Assert.Equal("/api/me", transport.Requests[0].Path);
            Assert.Null(manager.ActiveRunId);
            Assert.Empty((await manager.ListAsync()).Runs);
        }
        finally
        {
            TryDelete(testRoot);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private static BlackboxResponse ExecutorResponseFor(BlackboxRequest request) => request.Path switch
    {
        "/api/status/device-for-test" => TestResponses.Json(200, $"{{\"ok\":true,\"software\":\"Revit\",\"executors\":[{{\"online\":true}}],\"software_version\":\"2019\",\"executor_version\":\"{RevitReleaseContract.CurrentVersion}\",\"last_seen_at\":\"2026-10-08T00:00:00Z\",\"commands_version\":3}}"),
        "/api/capabilities/list" => TestResponses.Json(200, "{\"ok\":true,\"total\":1,\"commands\":[{\"command_id\":\"revit.Copilot.Context.GetCurrentDocumentInfoCommand\",\"name\":\"Document\",\"software\":\"Revit\",\"availability\":\"online\",\"plugin_name\":\"Copilot\",\"plugin_display_name\":\"Copilot\",\"plugin_version\":\"2.0.12\",\"plugin_is_built_in\":true,\"registration_status\":\"registered\",\"is_destructive\":false,\"input_schema\":{\"type\":\"object\"},\"output_schema\":{\"type\":\"object\",\"required\":[\"document_title\",\"revit_version\",\"active_view\"]}}]}"),
        _ => TestResponses.Json(500, "{\"error\":\"unexpected\"}")
    };

    private sealed class SwitchingAuthMonitorStatusReader : IAuthenticatedMonitorStatusReader
    {
        private int _authenticated;

        public bool IsAuthenticated => Volatile.Read(ref _authenticated) != 0;

        public Task<AuthenticatedMonitorStatus> ReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(IsAuthenticated ? Authenticated() : Expired());
        }

        public void ConfirmSession() => Volatile.Write(ref _authenticated, 1);

        private static AuthenticatedMonitorStatus Expired() => new()
        {
            Result = AuthenticatedMonitorResultNames.ReauthenticationRequired,
            TargetAccessed = true,
            ProfileConfigured = true,
            SessionState = AuthenticatedMonitorSessionStates.ReauthenticationRequired
        };

        private static AuthenticatedMonitorStatus Authenticated() => new()
        {
            Result = AuthenticatedMonitorResultNames.Pass,
            TargetAccessed = true,
            ProfileConfigured = true,
            SessionState = AuthenticatedMonitorSessionStates.Authenticated,
            Identity = new AuthenticatedMonitorIdentity
            {
                Authenticated = true,
                AccountPresent = true,
                DevicePresent = true
            }
        };
    }

}
