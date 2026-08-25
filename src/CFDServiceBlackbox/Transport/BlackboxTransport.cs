using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CFDServiceBlackbox.Configuration;

namespace CFDServiceBlackbox.Transport;

public sealed record BlackboxRequest(
    HttpMethod Method,
    string Path,
    string? JsonBody,
    bool IncludeDeviceIdentity,
    int TimeoutSeconds,
    bool CaptureBody = true,
    bool IncludeFloatingClientHeader = false);

public sealed record BlackboxResponse(
    bool TransportSucceeded,
    int? StatusCode,
    string? ContentType,
    long ResponseBytes,
    string Body,
    string? FailureCode = null,
    string? FailureType = null,
    bool BodyTruncated = false,
    bool ContentDispositionAttachment = false,
    string? ContentDispositionFileName = null,
    bool HasNoSniff = false,
    bool HasNoReferrer = false,
    bool HasImmutableCache = false)
{
    public bool IsTimeout => string.Equals(FailureCode, "TARGET_TIMEOUT", StringComparison.Ordinal);
    public bool IsConnectionFailure => string.Equals(FailureCode, "TARGET_CONNECTION_FAILED", StringComparison.Ordinal);
}

public interface IBlackboxTransport
{
    Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default);
}

public sealed class HttpBlackboxTransport : IBlackboxTransport
{
    private readonly BlackboxOptions _options;
    private readonly HttpClient _httpClient;

    public HttpBlackboxTransport(BlackboxOptions options, HttpClient? httpClient = null)
    {
        _options = options;
        _httpClient = httpClient ?? CreateClient();
    }

    public async Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        if (!_options.HasFoundationAccess)
            return Failure("TARGET_ACCESS_NOT_ENABLED", "ConfigurationBlocked");

        if (!TryBuildUri(request.Path, out var uri))
            return Failure("TARGET_PATH_NOT_ALLOWED", "InvalidPath");

        using var message = new HttpRequestMessage(request.Method, uri);
        if (request.IncludeFloatingClientHeader)
            message.Headers.TryAddWithoutValidation("X-CFD-Client", "floating-ui");
        if (request.IncludeDeviceIdentity)
        {
            // This value is used only for the outbound call and is never copied
            // to a result, event, exception, or log message.
            message.Headers.TryAddWithoutValidation("X-Device-MAC", _options.TestDeviceId!);
        }

        if (request.JsonBody is not null)
        {
            message.Content = new StringContent(request.JsonBody, Encoding.UTF8, "application/json");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 1, 300)));
        try
        {
            using var response = await _httpClient.SendAsync(
                message,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            var body = await ReadBodyWithLimitAsync(response, _options.MaxResponseBytes, timeout.Token, request.CaptureBody).ConfigureAwait(false);
            var observedBytes = body.Bytes;
            if (observedBytes == 0 &&
                response.Content.Headers.ContentLength is long declaredLength &&
                declaredLength > 0)
            {
                observedBytes = declaredLength;
            }
            return new BlackboxResponse(
                true,
                (int)response.StatusCode,
                NormalizeContentType(response.Content.Headers.ContentType),
                observedBytes,
                body.Text,
                BodyTruncated: body.Truncated,
                ContentDispositionAttachment: response.Content.Headers.ContentDisposition?.DispositionType
                    ?.Equals("attachment", StringComparison.OrdinalIgnoreCase) == true,
                ContentDispositionFileName: NormalizeFileName(
                    response.Content.Headers.ContentDisposition?.FileNameStar ??
                    response.Content.Headers.ContentDisposition?.FileName),
                HasNoSniff: HeaderContains(response, "X-Content-Type-Options", "nosniff"),
                HasNoReferrer: HeaderContains(response, "Referrer-Policy", "no-referrer"),
                HasImmutableCache: HeaderContains(response, "Cache-Control", "immutable"));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return Failure("TARGET_TIMEOUT", "OperationCanceledException");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            return Failure("TARGET_CONNECTION_FAILED", ex.GetType().Name);
        }
        catch (IOException ex)
        {
            return Failure("TARGET_CONNECTION_FAILED", ex.GetType().Name);
        }
        catch (Exception ex)
        {
            return Failure("TRANSPORT_ERROR", ex.GetType().Name);
        }
    }

    private bool TryBuildUri(string path, out Uri uri)
    {
        uri = default!;
        if (string.IsNullOrWhiteSpace(path) ||
            !path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            path.Contains("..", StringComparison.Ordinal) ||
            path.Contains("://", StringComparison.Ordinal))
            return false;
        if (!BlackboxOptions.TryParseApprovedTarget(_options.TargetServiceBaseUrl, out var target))
            return false;
        if (!Uri.TryCreate(target, path.TrimStart('/'), out var candidate) || candidate is null)
            return false;
        uri = candidate;
        return string.Equals(uri.Host, target.Host, StringComparison.OrdinalIgnoreCase) &&
               uri.Port == target.Port &&
               string.Equals(uri.Scheme, target.Scheme, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        };
        return new HttpClient(handler, disposeHandler: true);
    }

    private static string? NormalizeContentType(MediaTypeHeaderValue? header) =>
        header is null ? null : header.MediaType;

    private static string? NormalizeFileName(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Trim('"');

    private static bool HeaderContains(HttpResponseMessage response, string name, string expected)
    {
        var values = response.Headers.TryGetValues(name, out var responseValues)
            ? responseValues
            : response.Content.Headers.TryGetValues(name, out var contentValues)
                ? contentValues
                : [];
        return values.Any(value => value.Contains(expected, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<(long Bytes, string Text, bool Truncated)> ReadBodyWithLimitAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken,
        bool captureBody)
    {
        if (!captureBody && response.Content.Headers.ContentLength is long declaredLength)
            return (declaredLength, string.Empty, false);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var memory = captureBody ? new MemoryStream() : null;
        var buffer = new byte[8192];
        var truncated = false;
        long observedBytes = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            observedBytes += read;
            if (!captureBody)
            {
                if (observedBytes > maxBytes)
                {
                    truncated = true;
                    break;
                }
                continue;
            }

            if (memory!.Length + read > maxBytes)
            {
                var remaining = Math.Max(0, maxBytes - (int)memory.Length);
                if (remaining > 0) await memory.WriteAsync(buffer.AsMemory(0, remaining), cancellationToken).ConfigureAwait(false);
                truncated = true;
                break;
            }
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        if (!captureBody)
        {
            return (response.Content.Headers.ContentLength ?? observedBytes, string.Empty, truncated);
        }

        var bytes = memory!.ToArray();
        return (bytes.LongLength, Encoding.UTF8.GetString(bytes), truncated);
    }

    private static BlackboxResponse Failure(string code, string type) =>
        new(false, null, null, 0, string.Empty, code, type);
}
