using Microsoft.Extensions.Primitives;
using CFDServiceBlackbox.Observability;

namespace CFDServiceBlackbox.Security;

public sealed class LocalControlPlaneSecurity
{
    private const string AllowedHost = "127.0.0.1";
    private const int AllowedPort = 43120;
    private const string AllowedOrigin = "http://127.0.0.1:43120";
    private const string SameOriginFetchSite = "same-origin";
    private const string CapabilityPath = "/api/control-capability";

    private readonly RequestDelegate _next;
    private readonly LocalWriteCapabilityService _capabilities;
    private readonly ILogger<LocalControlPlaneSecurity> _logger;

    public LocalControlPlaneSecurity(
        RequestDelegate next,
        LocalWriteCapabilityService capabilities,
        ILogger<LocalControlPlaneSecurity> logger)
    {
        _next = next;
        _capabilities = capabilities;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsAllowedHost(context.Request.Host))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (HttpMethods.IsGet(context.Request.Method) &&
            IsCapabilityIssuePath(context.Request.Path) &&
            IsAllowedCapabilitySource(context.Request.Headers))
        {
            AppendCapabilityCookie(context);
            if (context.Request.Path.Equals(CapabilityPath))
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
        }

        if (IsUnsafeMethod(context.Request.Method) &&
            (!IsAllowedWriteSource(context.Request.Headers) || !HasValidCapability(context.Request)))
        {
            context.Response.StatusCode = IsAllowedWriteSource(context.Request.Headers)
                ? StatusCodes.Status401Unauthorized
                : StatusCodes.Status403Forbidden;
            _logger.LogWarning(
                OperationalEventIds.WriteCapabilityRejected,
                "Local write rejected. method={Method} status_code={StatusCode}",
                context.Request.Method,
                context.Response.StatusCode);
            return;
        }

        await _next(context).ConfigureAwait(false);
    }

    private static bool IsAllowedHost(HostString host) =>
        string.Equals(host.Host, AllowedHost, StringComparison.Ordinal) &&
        host.Port == AllowedPort;

    private static bool IsUnsafeMethod(string method) =>
        !HttpMethods.IsGet(method) &&
        !HttpMethods.IsHead(method) &&
        !HttpMethods.IsOptions(method);

    private static bool IsAllowedWriteSource(IHeaderDictionary headers)
    {
        var origin = headers.Origin;
        if (!StringValues.IsNullOrEmpty(origin) &&
            (origin.Count != 1 || !string.Equals(origin[0], AllowedOrigin, StringComparison.Ordinal)))
        {
            return false;
        }

        var fetchSite = headers["Sec-Fetch-Site"];
        if (!StringValues.IsNullOrEmpty(fetchSite) &&
            (fetchSite.Count != 1 ||
             !string.Equals(fetchSite[0], SameOriginFetchSite, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Non-browser clients do not send browser provenance headers. The fixed
        // loopback Host check remains mandatory for those local API requests.
        return true;
    }

    private static bool IsAllowedCapabilitySource(IHeaderDictionary headers)
    {
        var origin = headers.Origin;
        if (!StringValues.IsNullOrEmpty(origin) &&
            (origin.Count != 1 || !string.Equals(origin[0], AllowedOrigin, StringComparison.Ordinal)))
            return false;

        var fetchSite = headers["Sec-Fetch-Site"];
        return StringValues.IsNullOrEmpty(fetchSite) ||
               fetchSite.Count == 1 &&
               (string.Equals(fetchSite[0], SameOriginFetchSite, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fetchSite[0], "none", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsCapabilityIssuePath(PathString path) =>
        path.Equals(CapabilityPath) || path.Equals("/") || path.Equals("/index.html");

    private bool HasValidCapability(HttpRequest request)
    {
        var header = request.Headers[LocalWriteCapabilityService.HeaderName];
        if (header.Count == 1 && _capabilities.IsValid(header[0])) return true;
        return request.Cookies.TryGetValue(LocalWriteCapabilityService.CookieName, out var cookie) &&
               _capabilities.IsValid(cookie);
    }

    private void AppendCapabilityCookie(HttpContext context)
    {
        var capability = _capabilities.Issue();
        context.Response.Cookies.Append(
            LocalWriteCapabilityService.CookieName,
            capability.Value,
            new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Strict,
                Secure = false,
                Path = "/api",
                Expires = capability.ExpiresAtUtc
            });
        context.Response.Headers.CacheControl = "no-store";
    }
}
