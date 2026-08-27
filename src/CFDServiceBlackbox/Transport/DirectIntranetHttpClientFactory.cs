namespace CFDServiceBlackbox.Transport;

/// <summary>
/// Creates the HTTP stack used for approved intranet traffic.
/// Keeping this policy in one factory prevents update/enrollment/shutdown
/// callers from accidentally inheriting the process-wide Internet proxy.
/// </summary>
internal static class DirectIntranetHttpClientFactory
{
    internal static HttpClientHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        // Explicitly clear any inherited process/default proxy. Keeping this
        // null is part of the direct-intranet contract, even when a machine's
        // default proxy points at an unavailable endpoint.
        Proxy = null
    };

    internal static HttpClient CreateClient() =>
        new(CreateHandler(), disposeHandler: true);
}
