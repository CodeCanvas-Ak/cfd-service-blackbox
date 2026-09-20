using System.Net;
using System.Text.Json;

namespace CFDServiceBlackbox.StatusPortal;

public sealed class QuickTestProxy(HttpClient client)
{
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
        if (!IsSafeRunId(runId))
            return ProxyResult.Error(HttpStatusCode.NotFound, "RUN_NOT_FOUND", "找不到指定运行。");

        using var response = await client.GetAsync($"/api/runs/{Uri.EscapeDataString(runId)}", cancellationToken).ConfigureAwait(false);
        return await ProxyResult.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsSafeRunId(string value) =>
        Guid.TryParse(value, out _) && value.Length <= 64;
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
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var body = response.IsSuccessStatusCode
            ? ReadRunSummary(document.RootElement)
            : ReadError(document.RootElement);
        return new ProxyResult(response.StatusCode, body, retryAfter);
    }

    private static object ReadRunSummary(JsonElement value)
    {
        string? String(string name) => value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
        return new
        {
            run_id = String("run_id") ?? string.Empty,
            scenario_id = String("scenario_id"),
            state = String("state"),
            started_at_utc = String("started_at_utc"),
            ended_at_utc = String("ended_at_utc"),
            message = String("message")
        };
    }

    private static object ReadError(JsonElement value)
    {
        string? String(string name) => value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
        int? Number(string name) => value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number) ? number : null;
        var code = String("code") ?? "QUICK_TEST_FAILED";
        return new { code, error = String("error") ?? code, message = String("message") ?? "一键测试暂时无法启动。", retry_after_seconds = Number("retry_after_seconds") };
    }
}
