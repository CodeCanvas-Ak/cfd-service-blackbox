using System.Net;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Transport;

namespace CFDServiceBlackbox.Tests;

/// <summary>
/// Offline fixture for the current 2.0.12 direct-intranet update contract.
/// It never changes Windows proxy settings and does not contact the formal
/// server; the handler policy and request paths are asserted in-process.
/// </summary>
public sealed class IntranetUpdateNetworkFixture : IDisposable
{
    internal HttpClientHandler Handler { get; } = DirectIntranetHttpClientFactory.CreateHandler();

    public void Dispose() => Handler.Dispose();
}

public sealed class IntranetUpdateNetworkFixtureTests : IClassFixture<IntranetUpdateNetworkFixture>
{
    private readonly IntranetUpdateNetworkFixture _fixture;

    public IntranetUpdateNetworkFixtureTests(IntranetUpdateNetworkFixture fixture) => _fixture = fixture;

    [Fact]
    public void Direct_intranet_handler_does_not_inherit_default_proxy_or_redirects()
    {
        Assert.False(_fixture.Handler.UseProxy);
        Assert.Null(_fixture.Handler.Proxy);
        Assert.False(_fixture.Handler.AllowAutoRedirect);
        Assert.False(_fixture.Handler.UseCookies);
    }

    [Theory]
    [InlineData("/api/update/check?software=revit&current_version=2.0.5&channel=production")]
    [InlineData("/downloads/revit/updates/production/2.0.12/CopilotForDesign-Update.zip")]
    public async Task Floating_and_updater_update_requests_use_fixed_direct_transport(string path)
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "fixture-device"
        };
        options.Normalize();

        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(path.StartsWith("/api/update/check", StringComparison.Ordinal)
                ? "{\"update_available\":false}"
                : "PK\u0003\u0004", System.Text.Encoding.UTF8, "application/octet-stream")
        });
        using var client = new HttpClient(handler, disposeHandler: true);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            path,
            null,
            IncludeDeviceIdentity: false,
            TimeoutSeconds: 3,
            CaptureBody: true,
            IncludeFloatingClientHeader: path.StartsWith("/api/update/check", StringComparison.Ordinal)));

        Assert.True(response.TransportSucceeded);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(path, request.RequestUri!.PathAndQuery);
        Assert.Equal("http", request.RequestUri.Scheme);
        Assert.Equal(80, request.RequestUri.Port);
        Assert.False(request.Headers.Contains("Proxy-Authorization"));
    }
}
