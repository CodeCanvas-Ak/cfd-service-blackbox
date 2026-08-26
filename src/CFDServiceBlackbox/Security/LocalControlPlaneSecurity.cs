using Microsoft.Extensions.Primitives;

namespace CFDServiceBlackbox.Security;

public sealed class LocalControlPlaneSecurity
{
    private const string AllowedHost = "127.0.0.1";
    private const int AllowedPort = 43120;
    private const string AllowedOrigin = "http://127.0.0.1:43120";
    private const string SameOriginFetchSite = "same-origin";

    private readonly RequestDelegate _next;

    public LocalControlPlaneSecurity(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsAllowedHost(context.Request.Host))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (IsUnsafeMethod(context.Request.Method) && !IsAllowedWriteSource(context.Request.Headers))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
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
}
