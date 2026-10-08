using CFDServiceBlackbox.Execution;

namespace CFDServiceBlackbox.Tests;

public sealed class AuthenticatedBrowserSessionValidatorTests
{
    [Theory]
    [InlineData(200, "{\"authenticated\":true,\"account\":{},\"device_id\":\"test-device\"}", "HEALTHY")]
    [InlineData(401, "{}", "ATTENTION")]
    [InlineData(503, "{}", "UNKNOWN")]
    [InlineData(200, "not-json", "UNKNOWN")]
    [InlineData(200, "{\"authenticated\":true,\"account\":{}}", "UNKNOWN")]
    public async Task Terminal_session_result_replaces_previous_success_without_retry(int statusCode, string body, string expectedState)
    {
        var response = TestResponses.Json(200, "{\"authenticated\":true,\"account\":{},\"device_id\":\"test-device\"}");
        var transport = new FakeBlackboxTransport(_ => response);
        var validator = new AuthenticatedBrowserSessionValidator(transport);
        Assert.True(await validator.ValidateAsync());
        response = TestResponses.Json(statusCode, body);

        Assert.Equal(expectedState == "HEALTHY", await validator.ValidateAsync());
        Assert.Equal(expectedState, validator.LatestVerification!.State);
        Assert.Equal(2, transport.Requests.Count);
        Assert.All(transport.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/me", request.Path);
            Assert.True(request.UseAuthenticatedBrowserSession);
            Assert.False(request.IncludeDeviceIdentity);
        });
    }
}
