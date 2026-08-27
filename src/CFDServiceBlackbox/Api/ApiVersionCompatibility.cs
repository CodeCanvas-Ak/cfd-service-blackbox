namespace CFDServiceBlackbox.Api;

public static class ApiVersionCompatibility
{
    public const string CurrentVersion = "v1";
    public const string CanonicalPrefix = "/api/v1";
    public const string LegacyPrefix = "/api";

    public static IApplicationBuilder UseApiVersionCompatibility(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var originalPath = context.Request.Path;
            var requestedVersionedApi = context.Request.Path.StartsWithSegments(
                CanonicalPrefix,
                out var remaining);
            if (requestedVersionedApi)
            {
                context.Request.Path = remaining.HasValue
                    ? LegacyPrefix + remaining.Value
                    : LegacyPrefix;
            }

            context.Response.OnStarting(() =>
            {
                if (context.Request.Path.StartsWithSegments(LegacyPrefix))
                {
                    context.Response.Headers["X-CFD-API-Version"] = CurrentVersion;
                    context.Response.Headers["X-CFD-API-Canonical-Prefix"] = CanonicalPrefix;
                    context.Response.Headers["X-CFD-API-Route"] = requestedVersionedApi
                        ? "canonical"
                        : "legacy-alias";
                    if (requestedVersionedApi &&
                        context.Response.Headers.Location.Count == 1 &&
                        context.Response.Headers.Location[0] is { } location &&
                        location.StartsWith(LegacyPrefix + "/", StringComparison.Ordinal) &&
                        !location.StartsWith(CanonicalPrefix + "/", StringComparison.Ordinal))
                    {
                        context.Response.Headers.Location = CanonicalPrefix + location[LegacyPrefix.Length..];
                    }
                }
                return Task.CompletedTask;
            });

            try
            {
                await next(context).ConfigureAwait(false);
            }
            finally
            {
                context.Request.Path = originalPath;
            }
        });
}
