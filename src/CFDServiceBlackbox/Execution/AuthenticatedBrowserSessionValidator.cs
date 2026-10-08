using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Transport;

namespace CFDServiceBlackbox.Execution;

public interface IAuthenticatedBrowserSessionValidator
{
    Task<bool> ValidateAsync(CancellationToken cancellationToken = default);
}

public sealed record AuthenticatedSessionVerification(
    [property: JsonPropertyName("observed_at_utc")] DateTimeOffset ObservedAtUtc,
    [property: JsonPropertyName("state")] string State);

public sealed class AuthenticatedBrowserSessionValidator : IAuthenticatedBrowserSessionValidator
{
    private readonly IBlackboxTransport _transport;
    private readonly TimeProvider _clock;
    private AuthenticatedSessionVerification? _latestVerification;

    public AuthenticatedBrowserSessionValidator(IBlackboxTransport transport, TimeProvider? clock = null)
    {
        _transport = transport;
        _clock = clock ?? TimeProvider.System;
    }

    public AuthenticatedSessionVerification? LatestVerification => Volatile.Read(ref _latestVerification);

    public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _transport.SendAsync(
                new BlackboxRequest(
                    HttpMethod.Get,
                    "/api/me",
                    null,
                    IncludeDeviceIdentity: false,
                    TimeoutSeconds: 10,
                    CaptureBody: true,
                    Authority: BlackboxAuthority.ApprovedFqdn,
                    UseAuthenticatedBrowserSession: true),
                cancellationToken).ConfigureAwait(false);
            var authenticated = IsAuthenticatedResponse(response);
            var state = authenticated ? "HEALTHY" : response.TransportSucceeded && response.StatusCode == 401
                ? "ATTENTION"
                : "UNKNOWN";
            Volatile.Write(ref _latestVerification, new AuthenticatedSessionVerification(_clock.GetUtcNow(), state));
            return authenticated;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            Volatile.Write(ref _latestVerification, new AuthenticatedSessionVerification(_clock.GetUtcNow(), "UNKNOWN"));
            return false;
        }
    }

    private static bool IsAuthenticatedResponse(BlackboxResponse response)
    {
        if (!response.TransportSucceeded || response.StatusCode != 200 || response.BodyTruncated)
            return false;

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("authenticated", out var authenticated) && authenticated.ValueKind == JsonValueKind.True &&
                root.TryGetProperty("account", out var account) && (account.ValueKind is JsonValueKind.Object or JsonValueKind.String) &&
                root.TryGetProperty("device_id", out var deviceId) && deviceId.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(deviceId.GetString());
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
