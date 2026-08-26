using CFDServiceBlackbox.Security;
using Microsoft.AspNetCore.Http;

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
        var result = await InvokeAsync(
            method,
            LocalHost,
            "http://127.0.0.1:43120",
            "same-origin");

        Assert.True(result.NextCalled);
        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Allows_non_browser_local_api_requests_without_browser_origin_headers(string method)
    {
        var result = await InvokeAsync(method, LocalHost);

        Assert.True(result.NextCalled);
        Assert.Equal(StatusCodes.Status200OK, result.Context.Response.StatusCode);
    }

    private static HostString LocalHost => new("127.0.0.1", 43120);

    private static async Task<InvocationResult> InvokeAsync(
        string method,
        HostString host,
        string? origin = null,
        string? fetchSite = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Host = host;
        context.Request.Path = "/api/status";
        if (origin is not null)
            context.Request.Headers.Origin = origin;
        if (fetchSite is not null)
            context.Request.Headers["Sec-Fetch-Site"] = fetchSite;

        var nextCalled = false;
        var middleware = new LocalControlPlaneSecurity(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        await middleware.InvokeAsync(context);

        return new InvocationResult(context, nextCalled);
    }

    private sealed record InvocationResult(DefaultHttpContext Context, bool NextCalled);
}
