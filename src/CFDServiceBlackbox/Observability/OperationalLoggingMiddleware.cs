using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Security;
using System.Diagnostics;

namespace CFDServiceBlackbox.Observability;

public sealed class OperationalLoggingMiddleware(
    RequestDelegate next,
    ILogger<OperationalLoggingMiddleware> logger,
    BlackboxOptions options,
    OperationalMetrics? metrics = null)
{
    public const string CorrelationHeader = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext context)
    {
        metrics ??= new OperationalMetrics();
        var startedTimestamp = Stopwatch.GetTimestamp();
        var correlationId = NormalizeCorrelationId(context.Request.Headers[CorrelationHeader].FirstOrDefault());
        context.TraceIdentifier = correlationId;
        context.Response.Headers[CorrelationHeader] = correlationId;
        var path = BlackboxRedactor.RedactPath(context.Request.Path.Value ?? "/", options.TestDeviceId);

        using (logger.BeginScope(new Dictionary<string, object>
        {
            ["correlation_id"] = correlationId,
            ["request_method"] = context.Request.Method,
            ["request_path"] = path
        }))
        {
            logger.LogInformation(
                OperationalEventIds.RequestStarted,
                "Local control-plane request started. method={Method} path={Path}",
                context.Request.Method,
                path);
            try
            {
                await next(context).ConfigureAwait(false);
            }
            finally
            {
                var durationMs = Math.Max(0, (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds);
                var counters = metrics.RecordRequest(context.Response.StatusCode);
                logger.LogInformation(
                    OperationalEventIds.RequestCompleted,
                    "Local control-plane request completed. method={Method} path={Path} status_code={StatusCode} duration_ms={DurationMs} request_error_count={RequestErrorCount}",
                    context.Request.Method,
                    path,
                    context.Response.StatusCode,
                    durationMs,
                    counters.RequestErrorCount);
            }
        }
    }

    internal static string NormalizeCorrelationId(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate) &&
            candidate.Length <= 64 &&
            candidate.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
            return candidate;
        return Guid.NewGuid().ToString("N");
    }
}
