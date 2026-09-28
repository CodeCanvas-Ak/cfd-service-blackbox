using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CFDServiceBlackbox.Acceptance;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Scheduling;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CFDServiceBlackbox.Tests;

[Collection("Blackbox API integration")]
public sealed class BlackboxApiIntegrationTests
{
    [Fact]
    public async Task Versioned_and_legacy_read_routes_share_handlers_and_declare_compatibility()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var canonical = await client.GetAsync("/api/v1/status");
        using var legacy = await client.GetAsync("/api/status");

        Assert.Equal(HttpStatusCode.OK, canonical.StatusCode);
        Assert.Equal(await canonical.Content.ReadAsStringAsync(), await legacy.Content.ReadAsStringAsync());
        Assert.Equal("v1", canonical.Headers.GetValues("X-CFD-API-Version").Single());
        Assert.Equal("/api/v1", canonical.Headers.GetValues("X-CFD-API-Canonical-Prefix").Single());
        Assert.Equal("canonical", canonical.Headers.GetValues("X-CFD-API-Route").Single());
        Assert.Equal("legacy-alias", legacy.Headers.GetValues("X-CFD-API-Route").Single());
    }

    [Fact]
    public async Task Authenticated_monitor_status_is_local_read_only_and_fails_closed_without_a_summary()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var canonical = await client.GetAsync("/api/v1/auth-monitor/status");
        using var legacy = await client.GetAsync("/api/auth-monitor/status");

        Assert.Equal(HttpStatusCode.OK, canonical.StatusCode);
        Assert.Equal(await canonical.Content.ReadAsStringAsync(), await legacy.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await canonical.Content.ReadAsStringAsync());
        Assert.Equal(AuthenticatedMonitorResultNames.NotConfigured, body.RootElement.GetProperty("result").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("schema_version").GetInt32());
        Assert.False(body.RootElement.GetProperty("target_accessed").GetBoolean());
        Assert.Equal(AuthenticatedMonitorSessionStates.NotChecked, body.RootElement.GetProperty("session_state").GetString());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("observed_at_utc").ValueKind);
        Assert.Empty(factory.Transport.Requests);
    }

    [Fact]
    public async Task Protected_scenarios_are_visible_as_browser_only_and_cannot_create_stateless_runs()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();
        await AcquireWriteCapabilityIfAvailableAsync(client);

        using var scenarios = await GetJsonAsync(client, "/api/v1/scenarios");
        var protectedScenario = scenarios.RootElement.EnumerateArray().Single(item =>
            item.GetProperty("id").GetString() == BlackboxScenarioIds.ExecutorReadOnly);
        Assert.False(protectedScenario.GetProperty("enabled").GetBoolean());
        Assert.True(protectedScenario.GetProperty("requires_authenticated_browser_session").GetBoolean());
        Assert.Equal(BlackboxExecutionSurfaces.AuthenticatedBrowser, protectedScenario.GetProperty("execution_surface").GetString());
        Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", protectedScenario.GetProperty("blocked_reason").GetString());

        using var response = await client.PostAsJsonAsync("/api/v1/runs", new
        {
            scenario_id = BlackboxScenarioIds.ExecutorReadOnly
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", body.RootElement.GetProperty("code").GetString());

        using var history = await GetJsonAsync(client, "/api/v1/runs");
        Assert.Empty(history.RootElement.GetProperty("runs").EnumerateArray());
        Assert.Empty(factory.Transport.Requests);
    }

    [Fact]
    public async Task Quick_test_uses_only_the_fixed_full_suite_and_fails_closed_without_auth_session()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();
        await AcquireWriteCapabilityIfAvailableAsync(client);

        using var response = await client.PostAsync("/api/v1/quick-test", content: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("AUTHENTICATED_BROWSER_SESSION_REQUIRED", body.RootElement.GetProperty("code").GetString());
        Assert.Empty(factory.Transport.Requests);
    }

    [Fact]
    public async Task Unknown_api_paths_return_sanitized_json_404_instead_of_spa_html()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync("/api/blackbox/unknown");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("api_not_found", body.RootElement.GetProperty("error").GetString());
        Assert.Equal("api_not_found", body.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("<html", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Core_read_apis_use_real_isolated_stores_and_quarantine_bad_history()
    {
        await using var factory = new IsolatedBlackboxApiFactory(seedBadHistory: true);
        using var client = factory.CreateLocalClient();

        using var scenarios = await GetJsonAsync(client, "/api/v1/scenarios");
        using var history = await GetJsonAsync(client, "/api/v1/runs");
        using var schedules = await GetJsonAsync(client, "/api/v1/schedules");
        using var batches = await GetJsonAsync(client, "/api/v1/acceptance-batches");

        Assert.NotEmpty(scenarios.RootElement.EnumerateArray());
        Assert.All(scenarios.RootElement.EnumerateArray(), scenario =>
        {
            Assert.Equal(BlackboxScenarioIds.ContractId, scenario.GetProperty("contract_id").GetString());
            Assert.NotEmpty(scenario.GetProperty("requirement_ids").EnumerateArray());
        });
        Assert.Empty(history.RootElement.GetProperty("runs").EnumerateArray());
        var historyWarnings = history.RootElement.GetProperty("warnings").EnumerateArray().ToArray();
        Assert.Equal(2, historyWarnings.Length);
        Assert.All(historyWarnings, warning =>
        {
            Assert.StartsWith("RUN_", warning.GetProperty("code").GetString(), StringComparison.Ordinal);
            Assert.Contains(
                warning.GetProperty("run_id").GetString(),
                new[] { "corrupt-run", "future-run" });
        });
        Assert.Single(schedules.RootElement.GetProperty("schedules").EnumerateArray());
        Assert.Empty(batches.RootElement.GetProperty("batches").EnumerateArray());
    }

    [Fact]
    public async Task Controlled_writes_validate_serialization_and_make_zero_target_requests()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();
        await AcquireWriteCapabilityIfAvailableAsync(client);

        using var batchResponse = await client.PostAsJsonAsync("/api/v1/acceptance-batches", new
        {
            label = "local-api-integration",
            device_alias = "TEST-DEVICE",
            test_model_alias = "NON-PRODUCTION-COPY",
            authorization_reference = "approved-local-test-reference",
            authorized_from_utc = DateTimeOffset.UtcNow.AddMinutes(-5),
            authorized_until_utc = DateTimeOffset.UtcNow.AddMinutes(30),
            revit_version = AcceptanceContract.CurrentRevitVersion,
            executor_version = "2.0.3",
            authorization_state = AcceptanceAuthorizationStates.Authorized,
            last_online_at_utc = DateTimeOffset.UtcNow
        });
        Assert.Equal(HttpStatusCode.Created, batchResponse.StatusCode);
        Assert.StartsWith("/api/v1/acceptance-batches/", batchResponse.Headers.Location?.OriginalString, StringComparison.Ordinal);
        using var batchDocument = JsonDocument.Parse(await batchResponse.Content.ReadAsStringAsync());
        var tracks = batchDocument.RootElement.GetProperty("tracks").EnumerateArray().ToArray();
        Assert.All(
            tracks.Where(track => track.GetProperty("kind").GetString() == AcceptanceTrackKinds.Automated),
            track => Assert.Empty(track.GetProperty("allowed_statuses").EnumerateArray()));

        var commonManualStatuses = new[]
        {
            AcceptanceManualTrackStatuses.Passed,
            AcceptanceManualTrackStatuses.Failed,
            AcceptanceManualTrackStatuses.Blocked,
            AcceptanceManualTrackStatuses.Inconclusive,
            AcceptanceManualTrackStatuses.NotAuthorized,
            AcceptanceManualTrackStatuses.DeferredByDesign
        };
        Assert.Equal(
            commonManualStatuses,
            AllowedStatuses(tracks, AcceptanceTrackIds.CommandOracle));
        Assert.Equal(
            [.. commonManualStatuses, AcceptanceManualTrackStatuses.NotApplicable],
            AllowedStatuses(tracks, AcceptanceTrackIds.LegacyBootstrap));
        Assert.Equal(
            [.. commonManualStatuses, AcceptanceManualTrackStatuses.RiskAccepted],
            AllowedStatuses(tracks, AcceptanceTrackIds.UpdateE2E));

        using var runResponse = await client.PostAsJsonAsync("/api/v1/runs", new
        {
            scenario_id = BlackboxScenarioIds.Foundation
        });
        Assert.Equal(HttpStatusCode.Accepted, runResponse.StatusCode);
        Assert.StartsWith("/api/v1/runs/", runResponse.Headers.Location?.OriginalString, StringComparison.Ordinal);
        using var runDocument = JsonDocument.Parse(await runResponse.Content.ReadAsStringAsync());
        var runId = runDocument.RootElement.GetProperty("run_id").GetString()!;
        var terminal = await WaitForTerminalAsync(client, runId);
        Assert.Equal("BLOCKED", terminal.RootElement.GetProperty("state").GetString());

        using var arbitraryInput = await client.PostAsync(
            "/api/v1/runs",
            new StringContent(
                "{\"scenario_id\":\"foundation\",\"target_url\":\"http://attacker.example\",\"headers\":{\"x\":\"y\"}}",
                Encoding.UTF8,
                "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, arbitraryInput.StatusCode);

        using var malformedInput = await client.PostAsync(
            "/api/v1/runs",
            new StringContent("{\"scenario_id\":", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformedInput.StatusCode);
        Assert.Empty(factory.Transport.Requests);
    }

    [Fact]
    public async Task Middleware_rejects_hostile_host_and_cross_origin_write_in_the_real_pipeline()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var hostileHostRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/status");
        hostileHostRequest.Headers.Host = "attacker.example:43120";
        using var hostileHost = await client.SendAsync(hostileHostRequest);
        Assert.Equal(HttpStatusCode.BadRequest, hostileHost.StatusCode);

        await AcquireWriteCapabilityIfAvailableAsync(client);
        using var hostileOriginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs")
        {
            Content = JsonContent.Create(new { scenario_id = BlackboxScenarioIds.Foundation })
        };
        hostileOriginRequest.Headers.Add("Origin", "http://attacker.example");
        hostileOriginRequest.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var hostileOrigin = await client.SendAsync(hostileOriginRequest);
        Assert.Equal(HttpStatusCode.Forbidden, hostileOrigin.StatusCode);
        Assert.Empty(factory.Transport.Requests);
    }

    [Fact]
    public async Task Unexpected_handler_failure_is_redacted_by_exception_middleware()
    {
        await using var factory = new IsolatedBlackboxApiFactory(throwWhenListingRuns: true);
        using var client = factory.CreateLocalClient();

        using var response = await client.GetAsync("/api/v1/runs");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("BLACKBOX_RUNNER_ERROR", error.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("integration-test-secret", error.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Built_react_entry_and_hashed_asset_are_served_by_the_application()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        var html = await client.GetStringAsync("/");
        Assert.Contains("<div id=\"root\"></div>", html, StringComparison.Ordinal);
        var assetPath = Regex.Match(html, "(?:src|href)=\"(?<path>/assets/[^\"]+)\"").Groups["path"].Value;
        Assert.False(string.IsNullOrWhiteSpace(assetPath));
        using var asset = await client.GetAsync(assetPath);
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.True((await asset.Content.ReadAsByteArrayAsync()).Length > 100);
        Assert.True(asset.Headers.CacheControl?.NoStore);
        Assert.True(asset.Headers.CacheControl?.NoCache);
        Assert.True(asset.Headers.CacheControl?.MustRevalidate);
    }

    [Fact]
    public async Task Credential_page_uses_external_script_and_key_round_trip_never_echoes_the_value()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var page = await client.GetAsync("/ai-credentials.html");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<script src=\"/ai-credentials.js\" defer></script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("script-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        using var script = await client.GetAsync("/ai-credentials.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        var scriptText = await script.Content.ReadAsStringAsync();
        Assert.Contains("/api/control-capability", scriptText, StringComparison.Ordinal);
        Assert.Contains("/api/ai-credentials", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("localStorage", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("sessionStorage", scriptText, StringComparison.Ordinal);
        Assert.DoesNotContain("postMessage", scriptText, StringComparison.Ordinal);

        await AcquireWriteCapabilityIfAvailableAsync(client);
        using var initial = await client.GetAsync("/api/ai-credentials/status");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        using var initialBody = JsonDocument.Parse(await initial.Content.ReadAsStringAsync());
        Assert.False(initialBody.RootElement.GetProperty("configured").GetBoolean());

        const string fixtureKey = "fixture-key-never-echoed";
        using var save = await client.PutAsJsonAsync("/api/ai-credentials", new { api_key = fixtureKey });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var saveBody = await save.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fixtureKey, saveBody, StringComparison.Ordinal);

        using var configured = await client.GetAsync("/api/ai-credentials/status");
        using var configuredBody = JsonDocument.Parse(await configured.Content.ReadAsStringAsync());
        Assert.True(configuredBody.RootElement.GetProperty("configured").GetBoolean());

        using var clear = await client.DeleteAsync("/api/ai-credentials");
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        using var cleared = await client.GetAsync("/api/ai-credentials/status");
        using var clearedBody = JsonDocument.Parse(await cleared.Content.ReadAsStringAsync());
        Assert.False(clearedBody.RootElement.GetProperty("configured").GetBoolean());
    }

    [Fact]
    public async Task Machine_readable_registry_openapi_and_schema_match_the_fixed_scenarios()
    {
        await using var factory = new IsolatedBlackboxApiFactory();
        using var client = factory.CreateLocalClient();

        using var registry = await GetJsonAsync(client, "/api/v1/contracts");
        using var openApi = await GetJsonAsync(client, "/api/v1/openapi.json");
        using var schema = await GetJsonAsync(client, "/api/v1/contracts/run-create.schema.json");
        using var scenarios = await GetJsonAsync(client, "/api/v1/scenarios");

        var registeredIds = registry.RootElement.GetProperty("scenarios").EnumerateArray()
            .Select(item => item.GetProperty("scenario_id").GetString())
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        var exposedIds = scenarios.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("id").GetString())
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        var schemaIds = schema.RootElement.GetProperty("properties").GetProperty("scenario_id")
            .GetProperty("enum").EnumerateArray()
            .Select(item => item.GetString())
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(exposedIds, registeredIds);
        Assert.Equal(exposedIds, schemaIds);
        Assert.Equal(2, registry.RootElement.GetProperty("schema_version").GetInt32());
        Assert.All(registry.RootElement.GetProperty("scenarios").EnumerateArray(), scenario =>
        {
            Assert.Equal(BlackboxScenarioIds.ContractId, scenario.GetProperty("contract_id").GetString());
            Assert.NotEmpty(scenario.GetProperty("requirement_ids").EnumerateArray());
            var requiresBrowser = scenario.GetProperty("requires_authenticated_browser_session").GetBoolean();
            Assert.Equal(
                requiresBrowser ? "AUTHENTICATED_BROWSER" : "STATELESS_HTTP",
                scenario.GetProperty("execution_surface").GetString());
        });
        Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal("3.1.0", openApi.RootElement.GetProperty("openapi").GetString());
        Assert.True(openApi.RootElement.GetProperty("paths").TryGetProperty("/runs", out var runsPath));
        Assert.True(runsPath.TryGetProperty("post", out _));
        Assert.True(openApi.RootElement.GetProperty("paths").TryGetProperty("/quick-test", out var quickTestPath));
        Assert.True(quickTestPath.TryGetProperty("post", out _));

        var policy = registry.RootElement.GetProperty("controlled_input_policy");
        Assert.True(policy.GetProperty("scenario_id_registry_only").GetBoolean());
        Assert.False(policy.GetProperty("arbitrary_target_url").GetBoolean());
        Assert.False(policy.GetProperty("arbitrary_headers").GetBoolean());
        Assert.False(policy.GetProperty("arbitrary_request_body").GetBoolean());
        Assert.False(policy.GetProperty("arbitrary_command_id").GetBoolean());
        Assert.False(policy.GetProperty("arbitrary_plugin_or_skill").GetBoolean());

        using var monitorProfiles = await GetJsonAsync(client, "/api/v1/monitor-profiles");
        var profile = Assert.Single(monitorProfiles.RootElement.GetProperty("profiles").EnumerateArray());
        Assert.Equal(BlackboxMonitorProfileCatalog.ExternalCoreProfileId, profile.GetProperty("profile_id").GetString());
        Assert.Equal(0, profile.GetProperty("retry_count").GetInt32());
        Assert.True(profile.GetProperty("stop_on_non_passed").GetBoolean());
        Assert.False(profile.GetProperty("arbitrary_scenarios_allowed").GetBoolean());
        Assert.Contains(BlackboxScenarioIds.ReleaseContract,
            profile.GetProperty("scenario_ids").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains(BlackboxScenarioIds.CommandConcurrency,
            profile.GetProperty("scenario_ids").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains(BlackboxScenarioIds.AiCommandOrchestration,
            profile.GetProperty("scenario_ids").EnumerateArray().Select(item => item.GetString()));
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static string[] AllowedStatuses(JsonElement[] tracks, string trackId) =>
        tracks.Single(track => track.GetProperty("track_id").GetString() == trackId)
            .GetProperty("allowed_statuses")
            .EnumerateArray()
            .Select(status => status.GetString()!)
            .ToArray();

    private static async Task AcquireWriteCapabilityIfAvailableAsync(HttpClient client)
    {
        // B5 may require a short-lived loopback capability. Older compatibility
        // builds return 404 here and continue to rely on Host/Origin protection.
        using var response = await client.GetAsync("/api/control-capability");
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound);
    }

    private static async Task<JsonDocument> WaitForTerminalAsync(HttpClient client, string runId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var document = await GetJsonAsync(client, $"/api/v1/runs/{Uri.EscapeDataString(runId)}");
            var state = document.RootElement.GetProperty("state").GetString();
            if (state is "PASSED" or "FAILED" or "BLOCKED" or "INCONCLUSIVE" or "ERROR" or "CANCELLED" or "INTERRUPTED")
                return document;
            document.Dispose();
            await Task.Delay(20);
        }
        throw new TimeoutException("Local API run did not reach a terminal state.");
    }
}

internal sealed class IsolatedBlackboxApiFactory : WebApplicationFactory<Program>
{
    private readonly string _testRoot;
    private readonly bool _throwWhenListingRuns;

    public IsolatedBlackboxApiFactory(bool seedBadHistory = false, bool throwWhenListingRuns = false)
    {
        _testRoot = Path.Combine(Path.GetTempPath(), "cfd-blackbox-api-tests", Guid.NewGuid().ToString("N"));
        _throwWhenListingRuns = throwWhenListingRuns;
        Directory.CreateDirectory(_testRoot);
        if (seedBadHistory) SeedBadHistory();
    }

    public FakeBlackboxTransport Transport { get; } = new(_ =>
        throw new InvalidOperationException("Integration tests must never issue a target request."));

    public HttpClient CreateLocalClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("http://127.0.0.1:43120", UriKind.Absolute),
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureServices(services =>
        {
            var options = new BlackboxOptions
            {
                BlackboxEnabled = false,
                TargetServiceBaseUrl = string.Empty,
                RuntimeRoot = Path.Combine(_testRoot, "runtime"),
                SchedulerEnabled = false
            };
            options.Normalize();

            services.RemoveAll<BlackboxOptions>();
            services.AddSingleton(options);
            services.RemoveAll<IBlackboxEvidenceStore>();
            services.AddSingleton<IBlackboxEvidenceStore>(
                new BlackboxEvidenceStore(_testRoot, "runtime"));
            services.RemoveAll<IBlackboxTransport>();
            services.AddSingleton<IBlackboxTransport>(Transport);
            services.RemoveAll<IAuthenticatedMonitorStatusReader>();
            services.AddSingleton<IAuthenticatedMonitorStatusReader>(new AuthenticatedMonitorStatusReader(_testRoot));

            if (_throwWhenListingRuns)
            {
                services.RemoveAll<IBlackboxRunManager>();
                services.AddSingleton<IBlackboxRunManager, ThrowingListRunManager>();
            }
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(_testRoot))
            Directory.Delete(_testRoot, recursive: true);
        GC.SuppressFinalize(this);
    }

    private void SeedBadHistory()
    {
        var corrupt = Path.Combine(_testRoot, "runtime", "runs", "corrupt-run");
        Directory.CreateDirectory(corrupt);
        File.WriteAllText(Path.Combine(corrupt, "result.json"), "{not-json", Encoding.UTF8);

        var future = Path.Combine(_testRoot, "runtime", "runs", "future-run");
        Directory.CreateDirectory(future);
        File.WriteAllText(
            Path.Combine(future, "result.json"),
            "{\"schema_version\":999,\"run_id\":\"future-run\",\"scenario_id\":\"foundation\",\"state\":\"PASSED\"}",
            Encoding.UTF8);
    }

    private sealed class ThrowingListRunManager : IBlackboxRunManager
    {
        public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios => BlackboxCaseCatalog.Scenarios;
        public string? ActiveRunId => null;
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxStartRunResult(false, null, "NOT_AVAILABLE", "Not available."));
        public Task<BlackboxStartRunResult> StartAsync(string? scenarioId, BlackboxRunStartContext startContext, CancellationToken cancellationToken = default) =>
            StartAsync(scenarioId, cancellationToken);
        public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BlackboxRunResult?>(null);
        public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("integration-test-secret");
        public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BlackboxCancelResult(false, false, null));
    }
}
