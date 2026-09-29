using System.Net;
using System.Net.Http.Json;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Execution;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Observability;
using CFDServiceBlackbox.Storage;
using CFDServiceBlackbox.Transport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CFDServiceBlackbox.Tests;

[Collection("Blackbox API integration")]
public sealed class MonitorRunProvenanceTests
{
    private const string MonitorRequestId = "mon_0123456789abcdef0123456789abcdef";
    private const string RetiredFoundationScenarioId = "service.blackbox.foundation.v2";

    [Fact]
    public async Task Run_manager_snapshots_and_persists_fixed_monitor_provenance()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "cfd-monitor-provenance-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testRoot);
        try
        {
            var options = new BlackboxOptions();
            options.Normalize();
            var store = new BlackboxEvidenceStore(testRoot);
            var transport = new FakeBlackboxTransport(_ =>
                throw new InvalidOperationException("A disabled monitor provenance test must not access the target."));
            var executor = new BlackboxScenarioExecutor(options, store, transport);
            await using var manager = new BlackboxRunManager(store, executor, options);

            var started = await manager.StartAsync(
                BlackboxScenarioIds.Foundation,
                new BlackboxRunStartContext(
                    BlackboxRunOrigins.Monitor,
                    MonitorProfileId: BlackboxMonitorProfileCatalog.ExternalCoreProfileId,
                    MonitorRequestId: MonitorRequestId));
            var terminal = await TestWait.UntilTerminalAsync(manager, started.Run!.RunId);

            Assert.Equal(BlackboxRunOrigins.Monitor, terminal.Provenance!.RunOrigin);
            Assert.Equal(BlackboxMonitorProfileCatalog.ExternalCoreProfileId, terminal.Provenance.MonitorProfileId);
            Assert.Equal(MonitorRequestId, terminal.Provenance.MonitorRequestId);
            Assert.Null(terminal.Provenance.ScheduleId);
            Assert.Empty(transport.Requests);

            var persisted = await File.ReadAllTextAsync(
                Path.Combine(store.RootDirectory, "runs", terminal.RunId, "result.json"));
            Assert.Contains("\"run_origin\": \"MONITOR\"", persisted, StringComparison.Ordinal);
            Assert.Contains("\"monitor_profile_id\": \"monitor-suite-v1\"", persisted, StringComparison.Ordinal);
            Assert.Contains($"\"monitor_request_id\": \"{MonitorRequestId}\"", persisted, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public void Provenance_factory_downgrades_unknown_origin_to_manual()
    {
        var options = new BlackboxOptions();
        options.Normalize();

        var provenance = BlackboxRunProvenanceFactory.Create(
            options,
            BlackboxScenarioIds.Foundation,
            new BlackboxRunStartContext("UNTRUSTED", MonitorProfileId: "untrusted", MonitorRequestId: "untrusted"));

        Assert.Equal(BlackboxRunOrigins.Manual, provenance.RunOrigin);
        Assert.Null(provenance.MonitorProfileId);
        Assert.Null(provenance.MonitorRequestId);
    }

    [Fact]
    public async Task Run_api_rejects_partial_invalid_or_out_of_profile_monitor_headers_without_starting()
    {
        await using var factory = new MonitorRunApiFactory();
        using var client = factory.CreateLocalClient();
        await AcquireWriteCapabilityAsync(client);

        var invalidRequests = new[]
        {
            NewRunRequest(BlackboxScenarioIds.Foundation,
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId)),
            NewRunRequest(BlackboxScenarioIds.Foundation,
                (BlackboxMonitorProfileCatalog.RequestIdHeaderName, MonitorRequestId)),
            NewRunRequest(BlackboxScenarioIds.Foundation,
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, "arbitrary-profile"),
                (BlackboxMonitorProfileCatalog.RequestIdHeaderName, MonitorRequestId)),
            NewRunRequest(BlackboxScenarioIds.Foundation,
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId),
                (BlackboxMonitorProfileCatalog.RequestIdHeaderName, "mon_ABCDEF0123456789abcdef0123456789")),
            NewRunRequest(RetiredFoundationScenarioId,
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId),
                (BlackboxMonitorProfileCatalog.RequestIdHeaderName, MonitorRequestId)),
            NewRunRequest(BlackboxScenarioIds.Foundation,
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId),
                (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId),
                (BlackboxMonitorProfileCatalog.RequestIdHeaderName, MonitorRequestId))
        };

        foreach (var request in invalidRequests)
        {
            using (request)
            using (var response = await client.SendAsync(request))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var error = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
                Assert.Equal("INVALID_MONITOR_RUN_CONTEXT", error!["code"].ToString());
            }
            Assert.Equal(0, factory.RunManager.StartCount);
        }
    }

    [Fact]
    public async Task Run_api_preserves_manual_default_and_passes_valid_monitor_context()
    {
        await using var factory = new MonitorRunApiFactory();
        using var client = factory.CreateLocalClient();
        await AcquireWriteCapabilityAsync(client);

        using (var manual = NewRunRequest(BlackboxScenarioIds.Foundation))
        using (var manualResponse = await client.SendAsync(manual))
            Assert.Equal(HttpStatusCode.Accepted, manualResponse.StatusCode);

        Assert.Equal(BlackboxRunOrigins.Manual, factory.RunManager.Contexts.Single().RunOrigin);

        using (var monitor = NewRunRequest(
                   BlackboxScenarioIds.Foundation,
                   (BlackboxMonitorProfileCatalog.ProfileHeaderName, BlackboxMonitorProfileCatalog.ExternalCoreProfileId),
                   (BlackboxMonitorProfileCatalog.RequestIdHeaderName, MonitorRequestId)))
        using (var monitorResponse = await client.SendAsync(monitor))
            Assert.Equal(HttpStatusCode.Accepted, monitorResponse.StatusCode);

        var monitorContext = factory.RunManager.Contexts.Last();
        Assert.Equal(BlackboxRunOrigins.Monitor, monitorContext.RunOrigin);
        Assert.Equal(BlackboxMonitorProfileCatalog.ExternalCoreProfileId, monitorContext.MonitorProfileId);
        Assert.Equal(MonitorRequestId, monitorContext.MonitorRequestId);
        Assert.Null(monitorContext.ScheduleId);
    }

    private static HttpRequestMessage NewRunRequest(
        string scenarioId,
        params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/runs")
        {
            Content = JsonContent.Create(new { scenario_id = scenarioId })
        };
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }

    private static async Task AcquireWriteCapabilityAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/control-capability");
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound);
    }
}

internal sealed class MonitorRunApiFactory : WebApplicationFactory<Program>
{
    private readonly string _testRoot = Path.Combine(
        Path.GetTempPath(),
        "cfd-monitor-api-tests",
        Guid.NewGuid().ToString("N"));

    public RecordingMonitorRunManager RunManager { get; } = new();

    public HttpClient CreateLocalClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("http://127.0.0.1:43120", UriKind.Absolute),
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_testRoot);
        builder.UseEnvironment("Production");
        builder.ConfigureServices(services =>
        {
            var options = new BlackboxOptions
            {
                RuntimeRoot = Path.Combine(_testRoot, "runtime")
            };
            options.Normalize();

            services.RemoveAll<BlackboxOptions>();
            services.AddSingleton(options);
            services.RemoveAll<IBlackboxEvidenceStore>();
            services.AddSingleton<IBlackboxEvidenceStore>(new BlackboxEvidenceStore(_testRoot, "runtime"));
            services.RemoveAll<IBlackboxRunManager>();
            services.AddSingleton<IBlackboxRunManager>(RunManager);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(_testRoot)) Directory.Delete(_testRoot, recursive: true);
        GC.SuppressFinalize(this);
    }
}

internal sealed class RecordingMonitorRunManager : IBlackboxRunManager
{
    public List<BlackboxRunStartContext> Contexts { get; } = [];
    public int StartCount => Contexts.Count;
    public IReadOnlyCollection<BlackboxScenarioDefinition> Scenarios => BlackboxCaseCatalog.Scenarios;
    public string? ActiveRunId => null;

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<BlackboxStartRunResult> StartAsync(
        string? scenarioId,
        CancellationToken cancellationToken = default) =>
        StartAsync(scenarioId, BlackboxRunStartContext.Manual, cancellationToken);

    public Task<BlackboxStartRunResult> StartAsync(
        string? scenarioId,
        BlackboxRunStartContext startContext,
        CancellationToken cancellationToken = default)
    {
        Contexts.Add(startContext);
        var run = new BlackboxRunResult
        {
            RunId = Guid.NewGuid().ToString("D"),
            ScenarioId = scenarioId ?? string.Empty,
            StartedAtUtc = DateTimeOffset.UtcNow,
            State = BlackboxRunState.PENDING
        };
        return Task.FromResult(new BlackboxStartRunResult(true, run));
    }

    public Task<BlackboxRunResult?> GetAsync(string runId, CancellationToken cancellationToken = default) =>
        Task.FromResult<BlackboxRunResult?>(null);

    public Task<BlackboxHistoryResult> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new BlackboxHistoryResult([], []));

    public Task<BlackboxCancelResult> CancelAsync(string runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new BlackboxCancelResult(false, false, null));
}
