using System.Net;
using System.Text.Json;

namespace CFDServiceBlackbox.StatusPortal;

/// <summary>
/// Fixed-scope control bridge for the portal's single approved action.
/// It never accepts a scenario id, target URL, headers, or request body.
/// </summary>
public sealed class QuickTestProxy(HttpClient client)
{
    public async Task<ProxyResult> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("/api/quick-test/status", cancellationToken).ConfigureAwait(false);
        return await ProxyResult.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProxyResult> StartAsync(CancellationToken cancellationToken)
    {
        using var capability = await client.GetAsync("/api/control-capability", cancellationToken).ConfigureAwait(false);
        if (!capability.IsSuccessStatusCode)
            return await ProxyResult.FromResponseAsync(capability, cancellationToken).ConfigureAwait(false);

        using var response = await client.PostAsync("/api/quick-test", content: null, cancellationToken).ConfigureAwait(false);
        return await ProxyResult.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProxyResult> GetRunAsync(string runId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(runId, out _) || runId.Length > 64)
            return ProxyResult.Error(HttpStatusCode.NotFound, "RUN_NOT_FOUND", "找不到指定运行。");

        using var response = await client.GetAsync($"/api/runs/{Uri.EscapeDataString(runId)}", cancellationToken).ConfigureAwait(false);
        return await ProxyResult.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }
}

public sealed record ProxyResult(HttpStatusCode StatusCode, object? Body, string? RetryAfter)
{
    public static ProxyResult Error(HttpStatusCode statusCode, string code, string message) =>
        new(statusCode, new { code, error = code, message }, null);

    public static async Task<ProxyResult> FromResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds is double seconds
            ? Math.Max(1, (int)Math.Ceiling(seconds)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(payload))
        {
            return response.IsSuccessStatusCode
                ? new ProxyResult(response.StatusCode, new { }, retryAfter)
                : Error(response.StatusCode, "QUICK_TEST_FAILED", "一键测试暂时无法启动。") with { RetryAfter = retryAfter };
        }

        using var document = JsonDocument.Parse(payload);
        var body = response.IsSuccessStatusCode
            ? ReadSuccess(document.RootElement)
            : ReadError(document.RootElement);
        return new ProxyResult(response.StatusCode, body, retryAfter);
    }

    private static object ReadSuccess(JsonElement value)
    {
        if (value.TryGetProperty("run_id", out _))
            return new
            {
                run_id = String(value, "run_id") ?? string.Empty,
                scenario_id = String(value, "scenario_id"),
                state = String(value, "state"),
                started_at_utc = String(value, "started_at_utc"),
                ended_at_utc = String(value, "ended_at_utc"),
                message = String(value, "message")
            };

        return new
        {
            available = value.TryGetProperty("available", out var available) && available.ValueKind == JsonValueKind.True,
            retry_after_seconds = Number(value, "retry_after_seconds") ?? 0
        };
    }

    private static object ReadError(JsonElement value)
    {
        var code = String(value, "code") ?? "QUICK_TEST_FAILED";
        return new
        {
            code,
            error = String(value, "error") ?? code,
            message = String(value, "message") ?? "一键测试暂时无法启动。",
            retry_after_seconds = Number(value, "retry_after_seconds")
        };
    }

    private static string? String(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static int? Number(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number)
            ? number
            : null;
}
