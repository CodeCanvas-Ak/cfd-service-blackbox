using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CFDServiceBlackbox.StatusPortal;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CFDServiceBlackbox.StatusPortal.Tests;

public sealed class StatusPortalApiTests
{
    [Fact]
    public async Task Public_api_exposes_only_whitelisted_business_fields_without_cookies()
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/status-overview");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains("\"state\":\"HEALTHY\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"service-entry\"", json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(14, document.RootElement.GetProperty("history_days").GetArrayLength());
        Assert.Equal(14, document.RootElement.GetProperty("checks")[0].GetProperty("history_days").GetArrayLength());
        Assert.DoesNotContain("run_id", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scenario_id", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("monitor_request_id", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http_status", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fingerprint", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("authorization", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/api/", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Fixed_check_supports_get_head_and_options()
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();

        using var get = await client.GetAsync("/api/v1/checks/service-entry");
        using var headRequest = new HttpRequestMessage(HttpMethod.Head, "/api/v1/checks/service-entry");
        using var head = await client.SendAsync(headRequest);
        using var optionsRequest = new HttpRequestMessage(HttpMethod.Options, "/api/v1/checks/service-entry");
        using var options = await client.SendAsync(optionsRequest);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var detailDocument = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        Assert.Equal(14, detailDocument.RootElement.GetProperty("history_days").GetArrayLength());
        Assert.All(detailDocument.RootElement.GetProperty("steps").EnumerateArray(), step =>
            Assert.True(step.TryGetProperty("assertions", out _)));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        var allowed = string.Join(",", options.Content.Headers.Allow);
        Assert.Contains("GET", allowed, StringComparison.Ordinal);
        Assert.Contains("HEAD", allowed, StringComparison.Ordinal);
        Assert.Contains("OPTIONS", allowed, StringComparison.Ordinal);
        Assert.False(get.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("/api/control-capability")]
    [InlineData("/api/runs")]
    [InlineData("/api/status")]
    [InlineData("/runtime/blackbox-runs/secret/result.json")]
    [InlineData("/api/v1/checks/not-fixed")]
    public async Task Unknown_control_and_runtime_routes_are_not_exposed(string path)
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));

        if (path.StartsWith("/runtime", StringComparison.Ordinal))
        {
            Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain("<!doctype html", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [MemberData(nameof(WriteRequests))]
    public async Task Every_write_method_is_rejected_on_every_route_surface(string method, string path)
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("GET", response.Content.Headers.Allow);
        Assert.Contains("HEAD", response.Content.Headers.Allow);
        Assert.Contains("OPTIONS", response.Content.Headers.Allow);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Quick_test_rejects_a_request_body_without_reaching_the_control_plane()
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quick-test")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("REQUEST_BODY_NOT_ALLOWED", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Quick_test_run_lookup_rejects_an_invalid_run_id()
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/runs/not-a-guid");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    public static IEnumerable<object[]> WriteRequests()
    {
        string[] methods = ["POST", "PUT", "PATCH", "DELETE"];
        string[] paths =
        [
            "/api/v1/status-overview",
            "/",
            "/assets/not-found.js",
            "/runtime/blackbox-runs/secret/result.json"
        ];

        return methods.SelectMany(method => paths.Select(path => new object[] { method, path }));
    }

    [Fact]
    public async Task Root_page_and_its_built_script_remain_available()
    {
        await using var factory = new StatusPortalApiFactory();
        using var client = factory.CreateClient();

        using var root = await client.GetAsync("/");
        var html = await root.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.Equal("text/html", root.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<!doctype html", html, StringComparison.OrdinalIgnoreCase);

        var scriptPath = Regex.Match(html, "src=\"(?<path>/assets/[^\"]+\\.js)\"").Groups["path"].Value;
        Assert.False(string.IsNullOrWhiteSpace(scriptPath));

        using var script = await client.GetAsync(scriptPath);

        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    private sealed class StatusPortalApiFactory : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IRunnerSnapshotSource>();
                services.AddSingleton<IRunnerSnapshotSource>(new FixedSource());
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedClock(DateTimeOffset.Parse("2026-09-07T01:00:00Z")));
            });
        }
    }

    private sealed class FixedSource : IRunnerSnapshotSource
    {
        public Task<RunnerSourceSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(TestSource.Create());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

internal static class TestSource
{
    public static RunnerSourceSnapshot Create()
    {
        var started = DateTimeOffset.Parse("2026-09-07T00:00:00Z");
        var runs = PublicCheckCatalog.All.Select((definition, index) => new RunnerRunSource
        {
            ScenarioId = definition.ScenarioId,
            State = "PASSED",
            StartedAtUtc = started.AddMinutes(index),
            EndedAtUtc = started.AddMinutes(index + 1),
            DurationMs = 60_000,
            EvidenceIntegrity = "VERIFIED",
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "MONITOR",
                MonitorProfileId = "monitor-suite-v1",
                MonitorRequestId = "mon_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            }
        }).ToArray();
        return new RunnerSourceSnapshot(
            new RunnerStatusSource
            {
                Service = "online",
                State = "READY",
                TargetAccessEnabled = true,
                TargetServiceConfigured = true,
                ReadOnlyAccessEnabled = true,
                ReleaseMetadataConfigured = true,
                AllowExecutorObservation = true,
                AllowCommandTests = true,
                AiCommandOrchestrationEnabled = true,
                SkillPackageEnabled = true
            },
            new RunnerMetricsSource { Ready = true, ServiceState = "READY" },
            runs,
            0,
            [new RunnerScheduleSource
            {
                ScheduleId = "automated-suite-v1", Enabled = true, State = "READY",
                Cadence = "DAILY", TimeZone = "Asia/Shanghai", TimeLocal = "10:00",
                WindowStartLocal = "09:00", WindowEndLocal = "18:00"
            }],
            null);
    }
}
