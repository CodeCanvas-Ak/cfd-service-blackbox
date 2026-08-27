using CFDServiceBlackbox.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace CFDServiceBlackbox.Tests;

public sealed class LocalControlPlaneSecurityTests
{
    [Theory]
    [InlineData("attacker.example", 43120)]
    [InlineData("127.0.0.1", 5000)]
    [InlineData("localhost", 43120)]
    public async Task Rejects_requests_when_host_is_not_the_fixed_loopback_listener(string host, int port)
    {
        var result = await InvokeAsync(HttpMethods.Get, new HostString(host, port));

        Assert.False(result.NextCalled);
        Assert.Equal(StatusCodes.Status400BadRequest, result.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "http://attacker.example", null)]
    [InlineData("POST", "null", null)]
    [InlineData("PUT", null, "cross-site")]
    [InlineData("POST", "http://127.0.0.1:43120", "same-site")]
    public async Task Rejects_unsafe_browser_requests_from_non_same_origin_sources(
        string method,
        string? origin,
        string? fetchSite)
    {
        var result = await InvokeAsync(method, LocalHost, origin, fetchSite);

        Assert.False(result.NextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, result.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Allows_same_origin_spa_requests(string method)
    {
        var capabilityService = new LocalWriteCapabilityService(TimeProvider.System);
        var capability = capabilityService.Issue();
        var result = await InvokeAsync(
            method,
            LocalHost,
            "http://127.0.0.1:43120",
            "same-origin",
            capabilityService: capabilityService,
            capability: capability.Value);

        Assert.True(result.NextCalled);
        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
    }

    [Fact]
    public async Task Allows_non_browser_local_reads_without_browser_origin_headers()
    {
        var result = await InvokeAsync(HttpMethods.Get, LocalHost);

        Assert.True(result.NextCalled);
        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Rejects_local_writes_without_short_lived_capability(string method)
    {
        var result = await InvokeAsync(method, LocalHost);

        Assert.False(result.NextCalled);
        Assert.Equal(StatusCodes.Status401Unauthorized, result.Context.Response.StatusCode);
    }

    [Fact]
    public async Task Issues_http_only_strict_capability_without_returning_token_in_body_or_url()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Host = LocalHost;
        context.Request.Path = "/api/control-capability";
        context.Request.Headers.Origin = "http://127.0.0.1:43120";
        context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        context.Response.Body = new MemoryStream();
        var middleware = NewMiddleware(_ => Task.CompletedTask, new LocalWriteCapabilityService(TimeProvider.System));

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        var cookie = Assert.Single(context.Response.Headers.SetCookie);
        Assert.Contains($"{LocalWriteCapabilityService.CookieName}=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, context.Response.Body.Length);
        Assert.DoesNotContain(LocalWriteCapabilityService.HeaderName, context.Response.Headers.Keys);
    }

    [Fact]
    public async Task Spa_document_bootstrap_receives_capability_but_cross_site_navigation_does_not()
    {
        var local = new DefaultHttpContext();
        local.Request.Method = HttpMethods.Get;
        local.Request.Host = LocalHost;
        local.Request.Path = "/";
        local.Request.Headers["Sec-Fetch-Site"] = "none";
        var localNext = false;
        var middleware = NewMiddleware(_ =>
        {
            localNext = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(local);

        Assert.True(localNext);
        Assert.Single(local.Response.Headers.SetCookie);

        var crossSite = new DefaultHttpContext();
        crossSite.Request.Method = HttpMethods.Get;
        crossSite.Request.Host = LocalHost;
        crossSite.Request.Path = "/";
        crossSite.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        await middleware.InvokeAsync(crossSite);
        Assert.False(crossSite.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public void Capability_is_random_and_expires_without_being_persisted()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-08-26T00:00:00Z"));
        var service = new LocalWriteCapabilityService(clock);
        var first = service.Issue();
        var second = service.Issue();

        Assert.NotEqual(first.Value, second.Value);
        Assert.True(service.IsValid(first.Value));
        clock.Advance(LocalWriteCapabilityService.Lifetime);
        Assert.False(service.IsValid(first.Value));
        Assert.False(service.IsValid(second.Value));
    }

    private static HostString LocalHost => new("127.0.0.1", 43120);

    private static async Task<InvocationResult> InvokeAsync(
        string method,
        HostString host,
        string? origin = null,
        string? fetchSite = null,
        LocalWriteCapabilityService? capabilityService = null,
        string? capability = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Host = host;
        context.Request.Path = "/api/status";
        if (origin is not null)
            context.Request.Headers.Origin = origin;
        if (fetchSite is not null)
            context.Request.Headers["Sec-Fetch-Site"] = fetchSite;
        if (capability is not null)
            context.Request.Headers[LocalWriteCapabilityService.HeaderName] = capability;

        var nextCalled = false;
        var middleware = NewMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, capabilityService);
        await middleware.InvokeAsync(context);

        return new InvocationResult(context, nextCalled);
    }

    private static LocalControlPlaneSecurity NewMiddleware(
        RequestDelegate next,
        LocalWriteCapabilityService? capabilities = null) =>
        new(
            next,
            capabilities ?? new LocalWriteCapabilityService(TimeProvider.System),
            NullLogger<LocalControlPlaneSecurity>.Instance);

    private sealed record InvocationResult(DefaultHttpContext Context, bool NextCalled);

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now = _now.Add(duration);
    }
}
