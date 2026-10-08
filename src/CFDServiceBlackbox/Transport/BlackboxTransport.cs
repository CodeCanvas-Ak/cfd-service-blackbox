using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO.Compression;
using System.Diagnostics;
using System.Collections.Concurrent;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Transport;

public enum BlackboxAuthority
{
    ApprovedFqdn,
    ApprovedShortHost,
    ApprovedAiService
}

public enum BlackboxArtifactKind
{
    None,
    SetupExecutable,
    UpdateZip,
    SkillPackageZip
}

public sealed record BlackboxRequest(
    HttpMethod Method,
    string Path,
    string? JsonBody,
    bool IncludeDeviceIdentity,
    int TimeoutSeconds,
    bool CaptureBody = true,
    bool IncludeFloatingClientHeader = false,
    BlackboxAuthority Authority = BlackboxAuthority.ApprovedFqdn,
    BlackboxArtifactKind ArtifactKind = BlackboxArtifactKind.None,
    bool ObserveDnsAlias = false,
    bool UseAuthenticatedBrowserSession = false,
    AiApiKeyProvider CredentialProvider = AiApiKeyProvider.OpenAi);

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
    bool HasImmutableCache = false,
    bool HasNoIndex = false,
    bool HasNoStore = false,
    bool HasNoCache = false,
    long? DeclaredContentLength = null,
    IReadOnlyList<string>? AllowMethods = null,
    bool? SameApprovedEntry = null,
    bool ArtifactMarkerValid = false,
    bool ZipReadable = false,
    bool ZipEntriesSafe = false,
    bool ZipContainsTemplate = false,
    bool ZipContainsReadme = false,
    [property: JsonIgnore] string? ArtifactSha256 = null,
    bool ApprovedAutocadSetupRedirect = false);

public interface IBlackboxTransport
{
    Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default);
}

public interface IBlackboxConcurrentTransport : IBlackboxTransport
{
    Task<IReadOnlyList<BlackboxResponse>> SendConcurrentAsync(
        IReadOnlyList<BlackboxRequest> requests,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Routes explicitly marked protected requests through a Playwright persistent
/// browser context.  The browser owns the Django session; cookies and
/// storageState never cross the process boundary.  All other requests retain
/// the stateless HTTP transport and its existing no-cookie contract.
/// </summary>
public sealed class AuthenticatedBrowserTransport : IBlackboxConcurrentTransport
{
    private const string ProfileEnvironmentVariable = "CFD_MONITOR_PROFILE_DIR";
    private const string BridgeScriptName = "Invoke-CFDAuthenticatedRequest.mjs";
    private readonly BlackboxOptions _options;
    private readonly IBlackboxTransport _stateless;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProfileGates = new(StringComparer.OrdinalIgnoreCase);

    public AuthenticatedBrowserTransport(BlackboxOptions options, IBlackboxTransport stateless)
    {
        _options = options;
        _stateless = stateless;
    }

    public async Task<BlackboxResponse> SendAsync(
        BlackboxRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.UseAuthenticatedBrowserSession)
            return await _stateless.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var profile = Environment.GetEnvironmentVariable(ProfileEnvironmentVariable);
        if (!IsUsableProfile(profile))
            return Failure("AUTHENTICATED_BROWSER_SESSION_REQUIRED", "ProfileNotConfigured");

        var script = ResolveBridgeScript();
        if (script is null)
            return Failure("AUTHENTICATED_BROWSER_TRANSPORT_NOT_AVAILABLE", "BridgeScriptMissing");

        var payload = JsonSerializer.Serialize(ToBrowserPayload(request));
        var bridge = await InvokeBridgeAsync(script, profile!, payload, request.TimeoutSeconds, cancellationToken)
            .ConfigureAwait(false);
        if (bridge.Failure is not null) return bridge.Failure;
        var response = DeserializeBridgeResponse<BrowserResponsePayload>(bridge.Stdout!);
        return response?.ToBlackboxResponse() ?? Failure("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", "InvalidBridgeResponse");
    }

    public async Task<IReadOnlyList<BlackboxResponse>> SendConcurrentAsync(
        IReadOnlyList<BlackboxRequest> requests,
        CancellationToken cancellationToken = default)
    {
        if (requests.Count != 2 || requests.Any(request => !request.UseAuthenticatedBrowserSession))
            return await Task.WhenAll(requests.Select(request => SendAsync(request, cancellationToken))).ConfigureAwait(false);

        var profile = Environment.GetEnvironmentVariable(ProfileEnvironmentVariable);
        if (!IsUsableProfile(profile))
            return RepeatFailure(requests.Count, "AUTHENTICATED_BROWSER_SESSION_REQUIRED", "ProfileNotConfigured");

        var script = ResolveBridgeScript();
        if (script is null)
            return RepeatFailure(requests.Count, "AUTHENTICATED_BROWSER_TRANSPORT_NOT_AVAILABLE", "BridgeScriptMissing");

        // Chromium permits only one persistent context per profile.  Launch a
        // single context, then let the bridge issue the two frozen requests in
        // one page-side Promise.all so they actually reach the server together.
        var payload = JsonSerializer.Serialize(new BrowserBatchRequestPayload
        {
            Requests = requests.Select(ToBrowserPayload).ToArray()
        });
        var bridge = await InvokeBridgeAsync(script, profile!, payload, requests.Max(request => request.TimeoutSeconds), cancellationToken)
            .ConfigureAwait(false);
        if (bridge.Failure is not null)
            return Enumerable.Repeat(bridge.Failure, requests.Count).ToArray();

        var response = DeserializeBridgeResponse<BrowserBatchResponsePayload>(bridge.Stdout!);
        if (response?.Responses is not { Length: 2 })
            return RepeatFailure(requests.Count, "AUTHENTICATED_BROWSER_TRANSPORT_FAILED", "InvalidBridgeBatchResponse");
        return response.Responses.Select(item => item.ToBlackboxResponse()).ToArray();
    }

    private async Task<BridgeInvocationResult> InvokeBridgeAsync(
        string script,
        string profile,
        string payload,
        int requestTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var profileKey = Path.GetFullPath(profile);
        var profileGate = ProfileGates.GetOrAdd(profileKey, static _ => new SemaphoreSlim(1, 1));
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            WorkingDirectory = Path.GetDirectoryName(script) ?? Directory.GetCurrentDirectory(),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(script);
        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                return new(null, Failure("AUTHENTICATED_BROWSER_TRANSPORT_UNAVAILABLE", "ProcessStartFailed"));

            await process.StandardInput.WriteAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.WriteAsync("\n".AsMemory(), cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Launching a persistent Edge context is part of the authenticated
            // transport and can take several seconds on a cold profile. Keep
            // that startup grace separate from the request timeout enforced by
            // the bridge's page fetch, otherwise a healthy target response is
            // misclassified as TARGET_TIMEOUT before fetch starts.
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(requestTimeoutSeconds + 15, 15, 315)));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false); // Never expose bridge diagnostics.
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
                return new(null, Failure("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", "BridgeProcessFailed"));
            return new(stdout, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            return new(null, Failure("TARGET_TIMEOUT", "AuthenticatedBrowserTimeout"));
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
        catch (JsonException ex)
        {
            TryKill(process);
            return new(null, Failure("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", $"JsonException@{ex.BytePositionInLine}"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            TryKill(process);
            return new(null, Failure("AUTHENTICATED_BROWSER_TRANSPORT_FAILED", ex.GetType().Name));
        }
        finally
        {
            profileGate.Release();
        }
    }

    private static bool IsUsableProfile(string? profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || !Path.IsPathFullyQualified(profile)) return false;
        try
        {
            var resolved = Path.GetFullPath(profile);
            return !string.Equals(resolved, Path.GetPathRoot(resolved), StringComparison.OrdinalIgnoreCase) &&
                !resolved.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static string? ResolveBridgeScript()
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "scripts", BridgeScriptName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }

    private static BlackboxResponse Failure(string code, string type) =>
        new(false, null, null, 0, string.Empty, code, type);

    private static IReadOnlyList<BlackboxResponse> RepeatFailure(int count, string code, string type) =>
        Enumerable.Range(0, count).Select(_ => Failure(code, type)).ToArray();

    private BrowserRequestPayload ToBrowserPayload(BlackboxRequest request) => new()
    {
        Method = request.Method.Method,
        Path = request.Path,
        JsonBody = request.JsonBody,
        IncludeDeviceIdentity = request.IncludeDeviceIdentity,
        DeviceIdentity = request.IncludeDeviceIdentity ? _options.TestDeviceId : null,
        IncludeFloatingClientHeader = request.IncludeFloatingClientHeader,
        CaptureBody = request.CaptureBody,
        MaxResponseBytes = _options.MaxResponseBytes,
        TimeoutSeconds = Math.Clamp(request.TimeoutSeconds, 1, 300)
    };

    private static T? DeserializeBridgeResponse<T>(string stdout)
    {
        // The bridge owns stdout, but Node can append a diagnostic line when
        // the browser runtime reports a warning. Parse the first complete JSON
        // value and ignore only trailing whitespace/diagnostics.
        var bytes = Encoding.UTF8.GetBytes(stdout.TrimStart());
        var reader = new Utf8JsonReader(bytes, isFinalBlock: true, state: default);
        if (!reader.Read()) return default;
        using var document = JsonDocument.ParseValue(ref reader);
        return document.Deserialize<T>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    private sealed record BridgeInvocationResult(string? Stdout, BlackboxResponse? Failure);

    private sealed class BrowserBatchRequestPayload
    {
        [JsonPropertyName("requests")] public BrowserRequestPayload[] Requests { get; init; } = [];
    }

    private sealed class BrowserBatchResponsePayload
    {
        [JsonPropertyName("responses")] public BrowserResponsePayload[] Responses { get; init; } = [];
    }

    private sealed class BrowserRequestPayload
    {
        [JsonPropertyName("method")] public string Method { get; init; } = "GET";
        [JsonPropertyName("path")] public string Path { get; init; } = "/";
        [JsonPropertyName("json_body")] public string? JsonBody { get; init; }
        [JsonPropertyName("include_device_identity")] public bool IncludeDeviceIdentity { get; init; }
        [JsonPropertyName("device_identity")] public string? DeviceIdentity { get; init; }
        [JsonPropertyName("include_floating_client_header")] public bool IncludeFloatingClientHeader { get; init; }
        [JsonPropertyName("capture_body")] public bool CaptureBody { get; init; }
        [JsonPropertyName("max_response_bytes")] public int MaxResponseBytes { get; init; }
        [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; init; }
    }

    private sealed class BrowserResponsePayload
    {
        [JsonPropertyName("transport_succeeded")] public bool TransportSucceeded { get; init; }
        [JsonPropertyName("status_code")] public int? StatusCode { get; init; }
        [JsonPropertyName("content_type")] public string? ContentType { get; init; }
        [JsonPropertyName("response_bytes")] public long ResponseBytes { get; init; }
        [JsonPropertyName("body")] public string Body { get; init; } = string.Empty;
        [JsonPropertyName("body_base64")] public string? BodyBase64 { get; init; }
        [JsonPropertyName("failure_code")] public string? FailureCode { get; init; }
        [JsonPropertyName("failure_type")] public string? FailureType { get; init; }
        [JsonPropertyName("body_truncated")] public bool BodyTruncated { get; init; }
        [JsonPropertyName("declared_content_length")] public long? DeclaredContentLength { get; init; }
        [JsonPropertyName("allow_methods")] public string[]? AllowMethods { get; init; }
        [JsonPropertyName("has_no_sniff")] public bool HasNoSniff { get; init; }
        [JsonPropertyName("has_no_referrer")] public bool HasNoReferrer { get; init; }
        [JsonPropertyName("has_no_store")] public bool HasNoStore { get; init; }
        [JsonPropertyName("has_no_cache")] public bool HasNoCache { get; init; }
        [JsonPropertyName("has_no_index")] public bool HasNoIndex { get; init; }
        [JsonPropertyName("has_immutable_cache")] public bool HasImmutableCache { get; init; }

        public BlackboxResponse ToBlackboxResponse()
        {
            var body = Body;
            if (!string.IsNullOrWhiteSpace(BodyBase64))
            {
                try { body = Encoding.UTF8.GetString(Convert.FromBase64String(BodyBase64)); }
                catch (FormatException) { body = string.Empty; }
            }
            return new(
                TransportSucceeded, StatusCode, ContentType, ResponseBytes, body, FailureCode, FailureType,
                BodyTruncated, HasNoSniff: HasNoSniff, HasNoReferrer: HasNoReferrer,
                HasImmutableCache: HasImmutableCache, HasNoIndex: HasNoIndex, HasNoStore: HasNoStore,
                HasNoCache: HasNoCache, DeclaredContentLength: DeclaredContentLength,
                AllowMethods: AllowMethods);
        }
    }
}

public interface IBlackboxDnsResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

internal sealed class SystemBlackboxDnsResolver : IBlackboxDnsResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Dns.GetHostAddressesAsync(host, cancellationToken);
}

public sealed class HttpBlackboxTransport : IBlackboxTransport
{
    private readonly BlackboxOptions _options;
    private readonly HttpClient _httpClient;
    private readonly IBlackboxDnsResolver _dnsResolver;
    private readonly IAiApiKeyStore? _aiApiKeyStore;

    public HttpBlackboxTransport(
        BlackboxOptions options,
        HttpClient? httpClient = null,
        IBlackboxDnsResolver? dnsResolver = null,
        IAiApiKeyStore? aiApiKeyStore = null)
    {
        _options = options;
        _httpClient = httpClient ?? CreateClient();
        _dnsResolver = dnsResolver ?? new SystemBlackboxDnsResolver();
        _aiApiKeyStore = aiApiKeyStore;
    }

    public async Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Authority == BlackboxAuthority.ApprovedAiService)
        {
            if (!_options.HasAiConnectivityAccess || _aiApiKeyStore is null ||
                !_aiApiKeyStore.TryGetFor(request.CredentialProvider, out _))
                return Failure("AI_CONNECTIVITY_NOT_CONFIGURED", "AiCredentialMissing");
        }
        else if (!_options.HasFoundationAccess)
            return Failure("TARGET_ACCESS_NOT_ENABLED", "ConfigurationBlocked");

        if (!TryBuildUri(request.Path, request.Authority, out var uri))
            return Failure("TARGET_PATH_NOT_ALLOWED", "InvalidPath");

        bool? sameApprovedEntry = null;
        if (request.ObserveDnsAlias)
        {
            try
            {
                var fqdn = await _dnsResolver.ResolveAsync("XZA000766616.lhwork.net", cancellationToken).ConfigureAwait(false);
                var shortHost = await _dnsResolver.ResolveAsync("XZA000766616", cancellationToken).ConfigureAwait(false);
                sameApprovedEntry = fqdn.Length > 0 && shortHost.Length > 0 &&
                    fqdn.Intersect(shortHost).Any();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sameApprovedEntry = false;
            }
        }

        using var message = new HttpRequestMessage(request.Method, uri);
        if (request.IncludeFloatingClientHeader)
            message.Headers.TryAddWithoutValidation("X-CFD-Client", "floating-ui");
        if (request.IncludeDeviceIdentity)
        {
            // This value is used only for the outbound call and is never copied
            // to a result, event, exception, or log message.
            message.Headers.TryAddWithoutValidation("X-Device-MAC", _options.TestDeviceId!);
        }

        if (request.Authority == BlackboxAuthority.ApprovedAiService && _aiApiKeyStore is not null &&
            _aiApiKeyStore.TryGetFor(request.CredentialProvider, out var apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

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
            var contentType = NormalizeContentType(response.Content.Headers.ContentType);
            var declaredContentLength = response.Content.Headers.ContentLength;
            var contentDispositionAttachment = response.Content.Headers.ContentDisposition?.DispositionType
                ?.Equals("attachment", StringComparison.OrdinalIgnoreCase) == true;
            var contentDispositionFileName = NormalizeFileName(
                response.Content.Headers.ContentDisposition?.FileNameStar ??
                response.Content.Headers.ContentDisposition?.FileName);
            var hasNoSniff = HeaderContains(response, "X-Content-Type-Options", "nosniff");
            var hasNoReferrer = HeaderContains(response, "Referrer-Policy", "no-referrer");
            var hasImmutableCache = HeaderContains(response, "Cache-Control", "immutable");
            var hasNoIndex = HeaderContains(response, "X-Robots-Tag", "noindex");
            var hasNoStore = HeaderContains(response, "Cache-Control", "no-store");
            var hasNoCache = HeaderContains(response, "Cache-Control", "no-cache");
            var allowMethods = ReadAllowMethods(response);
            var body = await ReadBodyWithLimitAsync(
                response,
                _options.MaxResponseBytes,
                timeout.Token,
                request.CaptureBody,
                request.ArtifactKind).ConfigureAwait(false);
            var observedBytes = body.Bytes;
            if (observedBytes == 0 &&
                declaredContentLength is long declaredLength &&
                declaredLength > 0)
            {
                observedBytes = declaredLength;
            }
            return new BlackboxResponse(
                true,
                (int)response.StatusCode,
                contentType,
                observedBytes,
                body.Text,
                BodyTruncated: body.Truncated,
                ContentDispositionAttachment: contentDispositionAttachment,
                ContentDispositionFileName: contentDispositionFileName,
                HasNoSniff: hasNoSniff,
                HasNoReferrer: hasNoReferrer,
                HasImmutableCache: hasImmutableCache,
                HasNoIndex: hasNoIndex,
                HasNoStore: hasNoStore,
                HasNoCache: hasNoCache,
                DeclaredContentLength: declaredContentLength,
                AllowMethods: allowMethods,
                SameApprovedEntry: sameApprovedEntry,
                ArtifactMarkerValid: ArtifactMarkerValid(body.Prefix, request.ArtifactKind),
                ZipReadable: body.ZipInspection.Readable,
                ZipEntriesSafe: body.ZipInspection.EntriesSafe,
                ZipContainsTemplate: body.ZipInspection.ContainsTemplate,
                ZipContainsReadme: body.ZipInspection.ContainsReadme,
                ArtifactSha256: body.Sha256,
                ApprovedAutocadSetupRedirect: IsApprovedAutocadSetupRedirect(message.RequestUri!, response.Headers.Location));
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

    private bool TryBuildUri(string path, BlackboxAuthority authority, out Uri uri)
    {
        uri = default!;
        string decodedPath;
        try
        {
            decodedPath = Uri.UnescapeDataString(path ?? string.Empty);
        }
        catch (UriFormatException)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(path) ||
            !path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            path.Contains("..", StringComparison.Ordinal) ||
            path.Contains("://", StringComparison.Ordinal) ||
            decodedPath.Contains('\\') ||
            decodedPath.Contains("..", StringComparison.Ordinal) ||
            decodedPath.Contains("://", StringComparison.Ordinal))
            return false;
        if (authority == BlackboxAuthority.ApprovedAiService)
        {
            if (!BlackboxOptions.TryParseApprovedAiService(_options.AiServiceBaseUrl, out var aiTarget))
                return false;
            if (!Uri.TryCreate(aiTarget, path.TrimStart('/'), out var aiCandidate) || aiCandidate is null)
                return false;
            uri = aiCandidate;
            return uri.Scheme == Uri.UriSchemeHttps &&
                string.Equals(uri.Host, "sub.youngala.com", StringComparison.OrdinalIgnoreCase) &&
                uri.Port == 443;
        }

        if (!BlackboxOptions.TryParseApprovedTarget(_options.TargetServiceBaseUrl, out var target))
            return false;
        var authorityBase = authority switch
        {
            BlackboxAuthority.ApprovedFqdn => target,
            BlackboxAuthority.ApprovedShortHost => new Uri("http://XZA000766616/", UriKind.Absolute),
            _ => null
        };
        if (authorityBase is null ||
            !Uri.TryCreate(authorityBase, path.TrimStart('/'), out var candidate) || candidate is null)
            return false;
        uri = candidate;
        return uri.Port == 80 &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
               (string.Equals(uri.Host, "XZA000766616.lhwork.net", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Host, "XZA000766616", StringComparison.OrdinalIgnoreCase));
    }

    private static HttpClient CreateClient()
        => DirectIntranetHttpClientFactory.CreateClient();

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

    private static IReadOnlyList<string> ReadAllowMethods(HttpResponseMessage response) =>
        response.Content.Headers.Allow
            .Concat(response.Headers.TryGetValues("Allow", out var values) ? values.SelectMany(value => value.Split(',')) : [])
            .Select(value => value.Trim().ToUpperInvariant())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static async Task<(long Bytes, string Text, bool Truncated, byte[] Prefix, string? Sha256, ZipInspection ZipInspection)> ReadBodyWithLimitAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken,
        bool captureBody,
        BlackboxArtifactKind artifactKind)
    {
        const long ArtifactHardLimitBytes = 512L * 1024 * 1024;
        var isArtifact = artifactKind != BlackboxArtifactKind.None;
        if (isArtifact && response.Content.Headers.ContentLength is > ArtifactHardLimitBytes)
            return (response.Content.Headers.ContentLength.Value, string.Empty, true, [], null, default);
        if (!captureBody && !isArtifact && response.Content.Headers.ContentLength is long declaredLength)
            return (declaredLength, string.Empty, false, [], null, default);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var memory = captureBody ? new MemoryStream() : null;
        using var hash = isArtifact ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        const int ArtifactProbeLimitBytes = 1024 * 1024;
        var prefix = new byte[ArtifactProbeLimitBytes];
        var prefixLength = 0;
        using var skillPackageBytes = artifactKind == BlackboxArtifactKind.SkillPackageZip ? new MemoryStream() : null;
        var buffer = new byte[8192];
        var truncated = false;
        long observedBytes = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            observedBytes += read;
            if (isArtifact)
            {
                hash!.AppendData(buffer, 0, read);
                var prefixCopy = Math.Min(read, prefix.Length - prefixLength);
                if (prefixCopy > 0)
                {
                    Array.Copy(buffer, 0, prefix, prefixLength, prefixCopy);
                    prefixLength += prefixCopy;
                }
                if (skillPackageBytes is not null && skillPackageBytes.Length + read <= ArtifactProbeLimitBytes)
                    skillPackageBytes.Write(buffer, 0, read);
                if (observedBytes > ArtifactHardLimitBytes)
                {
                    truncated = true;
                    break;
                }
            }
            if (!captureBody)
            {
                if (!isArtifact && observedBytes > maxBytes)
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
            return (
                observedBytes,
                string.Empty,
                truncated,
                prefix[..prefixLength],
                isArtifact && !truncated ? Convert.ToHexString(hash!.GetHashAndReset()).ToLowerInvariant() : null,
                InspectZip(skillPackageBytes?.ToArray()));
        }

        var bytes = memory!.ToArray();
        return (
            bytes.LongLength,
            Encoding.UTF8.GetString(bytes),
            truncated,
            prefix[..prefixLength],
            isArtifact && !truncated ? Convert.ToHexString(hash!.GetHashAndReset()).ToLowerInvariant() : null,
            InspectZip(skillPackageBytes?.ToArray()));
    }

    private static bool IsApprovedAutocadSetupRedirect(Uri requestUri, Uri? location)
    {
        if (location is null || !Uri.TryCreate(requestUri, location, out var destination)) return false;
        return destination.Scheme == Uri.UriSchemeHttp && destination.Port == 80 &&
            string.Equals(destination.Host, "XZA000766616.lhwork.net", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(destination.UserInfo) && string.IsNullOrEmpty(destination.Query) && string.IsNullOrEmpty(destination.Fragment) &&
            string.Equals(destination.AbsolutePath, CFDServiceBlackbox.Models.ExternalReleaseContract.AutocadSetupPath, StringComparison.Ordinal);
    }

    private static bool ArtifactMarkerValid(byte[] prefix, BlackboxArtifactKind kind) => kind switch
    {
        BlackboxArtifactKind.None => false,
        BlackboxArtifactKind.SetupExecutable => IsPortableExecutable(prefix),
        BlackboxArtifactKind.UpdateZip => prefix.Length >= 4 && prefix[0] == (byte)'P' && prefix[1] == (byte)'K' &&
            prefix[2] is 3 or 5 or 7 && prefix[3] is 4 or 6 or 8,
        BlackboxArtifactKind.SkillPackageZip => prefix.Length >= 4 && prefix[0] == (byte)'P' && prefix[1] == (byte)'K' &&
            prefix[2] is 3 or 5 or 7 && prefix[3] is 4 or 6 or 8,
        _ => false
    };

    private static bool IsPortableExecutable(byte[] prefix)
    {
        if (prefix.Length < 0x40 || prefix[0] != (byte)'M' || prefix[1] != (byte)'Z') return false;
        var peOffset = BitConverter.ToInt32(prefix, 0x3c);
        return peOffset >= 0x40 && peOffset <= prefix.Length - 4 &&
               prefix[peOffset] == (byte)'P' && prefix[peOffset + 1] == (byte)'E' &&
               prefix[peOffset + 2] == 0 && prefix[peOffset + 3] == 0;
    }

    private static ZipInspection InspectZip(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) return default;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            var entries = archive.Entries
                .Select(entry => new { Entry = entry, Name = entry.FullName.Replace('\\', '/') })
                .ToArray();
            var names = entries.Select(item => item.Name).ToArray();
            var entriesSafe = names.Length > 0 && names.All(name =>
                !string.IsNullOrWhiteSpace(name) && !name.StartsWith('/') &&
                !name.Split('/').Any(part => part == ".."));
            var containsReadme = entries.Any(item => item.Entry.Length > 0 &&
                (Path.GetFileName(item.Name).StartsWith("README", StringComparison.OrdinalIgnoreCase) ||
                 item.Name.Contains("使用说明", StringComparison.OrdinalIgnoreCase)));
            var containsTemplate = entries.Any(item => item.Entry.Length > 0 &&
                (item.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                 item.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                 item.Name.Contains("template", StringComparison.OrdinalIgnoreCase)));
            return new ZipInspection(true, entriesSafe, containsTemplate, containsReadme);
        }
        catch (InvalidDataException)
        {
            return default;
        }
    }

    private readonly record struct ZipInspection(bool Readable, bool EntriesSafe, bool ContainsTemplate, bool ContainsReadme);

    private static BlackboxResponse Failure(string code, string type) =>
        new(false, null, null, 0, string.Empty, code, type);
}
