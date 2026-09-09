using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.IO.Compression;
using CFDServiceBlackbox.Configuration;

namespace CFDServiceBlackbox.Transport;

public enum BlackboxAuthority
{
    ApprovedFqdn,
    ApprovedShortHost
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
    bool ObserveDnsAlias = false);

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
    [property: JsonIgnore] string? ArtifactSha256 = null)
{
    public bool IsTimeout => string.Equals(FailureCode, "TARGET_TIMEOUT", StringComparison.Ordinal);
    public bool IsConnectionFailure => string.Equals(FailureCode, "TARGET_CONNECTION_FAILED", StringComparison.Ordinal);
}

public interface IBlackboxTransport
{
    Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default);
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

    public HttpBlackboxTransport(
        BlackboxOptions options,
        HttpClient? httpClient = null,
        IBlackboxDnsResolver? dnsResolver = null)
    {
        _options = options;
        _httpClient = httpClient ?? CreateClient();
        _dnsResolver = dnsResolver ?? new SystemBlackboxDnsResolver();
    }

    public async Task<BlackboxResponse> SendAsync(BlackboxRequest request, CancellationToken cancellationToken = default)
    {
        if (!_options.HasFoundationAccess)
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
                ArtifactSha256: body.Sha256);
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
