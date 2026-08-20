using System.Net;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxTransportTests
{
    [Fact]
    public async Task Requests_use_fixed_host_path_and_required_headers_without_retry()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
            };
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Post,
            "/api/agent/state",
            "{}",
            true,
            3));

        Assert.True(response.TransportSucceeded);
        Assert.Single(handler.Requests);
        var request = handler.Requests[0];
        Assert.Equal("10.30.1.106", request.RequestUri!.Host);
        Assert.Equal(8000, request.RequestUri.Port);
        Assert.Equal("/api/agent/state", request.RequestUri.AbsolutePath);
        Assert.Equal("floating-ui", request.Headers.GetValues("X-CFD-Client").Single());
        Assert.Equal("device-for-test", request.Headers.GetValues("X-Device-MAC").Single());
    }

    [Fact]
    public async Task Missing_device_case_never_sends_device_header()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"missing X-Device-MAC"}""", System.Text.Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/api/user/settings",
            null,
            false,
            3));

        Assert.Single(handler.Requests);
        Assert.False(handler.Requests[0].Headers.Contains("X-Device-MAC"));
        Assert.True(handler.Requests[0].Headers.Contains("X-CFD-Client"));
    }

    [Fact]
    public async Task Disabled_configuration_returns_blocked_without_calling_handler()
    {
        var options = new BlackboxOptions();
        options.Normalize();
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("handler must not be called"));
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(HttpMethod.Get, "/", null, false, 3));

        Assert.False(response.TransportSucceeded);
        Assert.Equal("TARGET_ACCESS_NOT_ENABLED", response.FailureCode);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Head_uses_declared_content_length_when_body_is_empty()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ =>
        {
            var content = new ByteArrayContent([]);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            content.Headers.ContentLength = 4096;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Head,
            "/static/updates/CopilotForDesign-Setup.exe",
            null,
            false,
            3));

        Assert.Equal(4096, response.ResponseBytes);
    }

    private static BlackboxOptions EnabledOptions()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "device-for-test"
        };
        options.Normalize();
        return options;
    }
}
