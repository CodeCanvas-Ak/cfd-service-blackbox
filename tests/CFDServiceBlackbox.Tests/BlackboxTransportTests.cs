using System.Net;
using System.IO.Compression;

namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxTransportTests
{
    [Fact]
    public async Task Requests_use_fixed_host_path_and_required_headers_without_retry()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
            };
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/api/status/device-for-test",
            null,
            true,
            3,
            IncludeFloatingClientHeader: true));

        Assert.True(response.TransportSucceeded);
        Assert.Single(handler.Requests);
        var request = handler.Requests[0];
        Assert.Equal("xza000766616.lhwork.net", request.RequestUri!.Host);
        Assert.Equal(80, request.RequestUri.Port);
        Assert.Equal("/api/status/device-for-test", request.RequestUri.AbsolutePath);
        Assert.Equal("floating-ui", request.Headers.GetValues("X-CFD-Client").Single());
        Assert.Equal("device-for-test", request.Headers.GetValues("X-Device-MAC").Single());
    }

    [Fact]
    public async Task Ai_connectivity_uses_registered_youngala_endpoint_and_bearer_key()
    {
        var options = new BlackboxOptions { AiConnectivityEnabled = true };
        options.Normalize();
        var keys = new InMemoryAiApiKeyStore();
        keys.Set("sk-test-secret");
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"id\":\"resp\",\"model\":\"gpt-5.2\",\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"OK\"}]}]}", System.Text.Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client, aiApiKeyStore: keys);
        var response = await transport.SendAsync(new BlackboxRequest(HttpMethod.Post, "/v1/responses", "{}", false, 15,
            Authority: BlackboxAuthority.ApprovedAiService));

        Assert.True(response.TransportSucceeded);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("sub.youngala.com", request.RequestUri!.Host);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("sk-test-secret", request.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task Ai_connectivity_uses_provider_specific_bearer_key()
    {
        var options = new BlackboxOptions { AiConnectivityEnabled = true };
        options.Normalize();
        var keys = new InMemoryAiApiKeyStore();
        keys.Set("openai-test-key");
        keys.SetFor(AiApiKeyProvider.DeepSeek, "deepseek-test-key");
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client, aiApiKeyStore: keys);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Post,
            "/v1/responses",
            "{}",
            false,
            15,
            Authority: BlackboxAuthority.ApprovedAiService,
            CredentialProvider: AiApiKeyProvider.DeepSeek));

        Assert.True(response.TransportSucceeded);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("deepseek-test-key", request.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task Page_request_sends_neither_device_nor_floating_client_header()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"missing X-Device-MAC"}""", System.Text.Encoding.UTF8, "application/json")
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/floating.html",
            null,
            false,
            3));

        Assert.Single(handler.Requests);
        Assert.False(handler.Requests[0].Headers.Contains("X-Device-MAC"));
        Assert.False(handler.Requests[0].Headers.Contains("X-CFD-Client"));
    }

    [Fact]
    public async Task Floating_cache_boundary_headers_are_projected_as_booleans()
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>ok</html>", System.Text.Encoding.UTF8, "text/html")
            };
            response.Headers.TryAddWithoutValidation("Cache-Control", "no-store, no-cache, must-revalidate");
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(HttpMethod.Get, "/floating.html", null, false, 3));

        Assert.True(response.HasNoStore);
        Assert.True(response.HasNoCache);
    }

    [Fact]
    public async Task Disabled_configuration_returns_blocked_without_calling_handler()
    {
        var options = new BlackboxOptions();
        options.Normalize();
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("handler must not be called"));
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(HttpMethod.Get, "/", null, false, 3));

        Assert.False(response.TransportSucceeded);
        Assert.Equal("TARGET_ACCESS_NOT_ENABLED", response.FailureCode);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("/downloads/revit/2.0.11/../release.json")]
    [InlineData("/downloads/revit/2.0.11/%2e%2e/release.json")]
    public async Task Encoded_or_literal_traversal_paths_are_rejected_before_network(string path)
    {
        var options = EnabledOptions();
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("handler must not be called"));
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(HttpMethod.Get, path, null, false, 3));

        Assert.False(response.TransportSucceeded);
        Assert.Equal("TARGET_PATH_NOT_ALLOWED", response.FailureCode);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Metadata_only_get_uses_declared_length_and_sanitized_headers_without_reading_body()
    {
        var options = EnabledOptions();
        options.MaxResponseBytes = 1024;
        var handler = new RecordingHandler(_ =>
        {
            var content = new ByteArrayContent([]);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            content.Headers.ContentLength = 4096;
            content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
            {
                FileName = "CopilotForDesign-ProductionNext-Setup.exe"
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            response.Headers.TryAddWithoutValidation("X-Content-Type-Options", "nosniff");
            response.Headers.TryAddWithoutValidation("Referrer-Policy", "no-referrer");
            response.Headers.TryAddWithoutValidation("Cache-Control", "public, immutable");
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/downloads/revit/production-next/2.0.11/CopilotForDesign-ProductionNext-Setup.exe",
            null,
            false,
            3,
            CaptureBody: false));

        Assert.Equal(4096, response.ResponseBytes);
        Assert.Equal(string.Empty, response.Body);
        Assert.False(response.BodyTruncated);
        Assert.True(response.ContentDispositionAttachment);
        Assert.Equal("CopilotForDesign-ProductionNext-Setup.exe", response.ContentDispositionFileName);
        Assert.True(response.HasNoSniff);
        Assert.True(response.HasNoReferrer);
        Assert.True(response.HasImmutableCache);
    }

    [Fact]
    public async Task Metadata_only_response_without_content_length_stops_at_limit_and_is_inconclusive_input()
    {
        var options = EnabledOptions();
        options.MaxResponseBytes = 1024;
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnknownLengthContent(2048)
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get,
            "/downloads/revit/production-next/2.0.11/CopilotForDesign-ProductionNext-Setup.exe",
            null,
            false,
            3,
            CaptureBody: false));

        Assert.True(response.BodyTruncated, System.Text.Json.JsonSerializer.Serialize(response));
        Assert.True(response.ResponseBytes > options.MaxResponseBytes);
        Assert.Equal(string.Empty, response.Body);
        Assert.Equal(
            BlackboxRunState.INCONCLUSIVE,
            BlackboxResponseValidator.Validate("F2-04", response).State);
    }

    [Fact]
    public async Task Skill_package_is_inspected_in_memory_and_security_headers_are_captured()
    {
        var options = EnabledOptions();
        var zip = CreateSkillPackageZip();
        var handler = new RecordingHandler(_ =>
        {
            var content = new ByteArrayContent(zip);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
            content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
            {
                FileName = "revit-command-template.zip"
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            response.Headers.TryAddWithoutValidation("X-Content-Type-Options", "nosniff");
            response.Headers.TryAddWithoutValidation("Referrer-Policy", "no-referrer");
            response.Headers.TryAddWithoutValidation("X-Robots-Tag", "noindex");
            response.Headers.TryAddWithoutValidation("Cache-Control", "no-store");
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get, BlackboxOptions.CanonicalSkillPackagePath, null, false, 3,
            CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SkillPackageZip));

        Assert.True(response.ArtifactMarkerValid);
        Assert.True(response.ZipReadable);
        Assert.True(response.ZipEntriesSafe);
        Assert.True(response.ZipContainsTemplate);
        Assert.True(response.ZipContainsReadme);
        Assert.True(response.HasNoStore);
        Assert.Equal(zip.Length, response.DeclaredContentLength);
        Assert.Equal(string.Empty, response.Body);
    }

    [Fact]
    public async Task Skill_package_rejects_empty_template_and_readme_entries()
    {
        var options = EnabledOptions();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("README.md");
            archive.CreateEntry("template/Command.cs");
        }
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(stream.ToArray())
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get, BlackboxOptions.CanonicalSkillPackagePath, null, false, 3,
            CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SkillPackageZip));

        Assert.True(response.ZipReadable);
        Assert.True(response.ZipEntriesSafe);
        Assert.False(response.ZipContainsTemplate);
        Assert.False(response.ZipContainsReadme);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Setup_marker_requires_a_real_pe_signature(bool validPe)
    {
        var options = EnabledOptions();
        var bytes = new byte[512];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3c);
        if (validPe)
        {
            bytes[0x80] = (byte)'P';
            bytes[0x81] = (byte)'E';
        }
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes)
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(options, client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get, BlackboxCaseCatalog.CanonicalSetupPath, null, false, 3,
            CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SetupExecutable));

        Assert.Equal(validPe, response.ArtifactMarkerValid);
    }

    [Theory]
    [InlineData("/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe", true)]
    [InlineData("http://XZA000766616.lhwork.net/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe", true)]
    [InlineData("http://other.invalid/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe", false)]
    [InlineData("http://user@XZA000766616.lhwork.net/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe", false)]
    [InlineData("/downloads/autocad/1.0.9/CopilotForDesign-AutoCAD-Setup.exe?key=not-allowed", false)]
    [InlineData("/downloads/revit/2.0.12/CopilotForDesign-Setup.exe", false)]
    public async Task Legacy_autocad_redirect_is_classified_without_following_or_retaining_location(string location, bool approved)
    {
        var handler = new RecordingHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = new ByteArrayContent([]) };
            response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(EnabledOptions(), client);

        var observed = await transport.SendAsync(new BlackboxRequest(HttpMethod.Get,
            "/downloads/autocad/1.0.3/CopilotForDesign-AutoCAD-Setup.exe", null, false, 3, CaptureBody: false));

        Assert.Equal(302, observed.StatusCode);
        Assert.Equal(approved, observed.ApprovedAutocadSetupRedirect);
        Assert.Single(handler.Requests);
        Assert.Empty(observed.Body);
        Assert.DoesNotContain(location, System.Text.Json.JsonSerializer.Serialize(observed));
    }

    private static byte[] CreateSkillPackageZip()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("README.md").Open()))
                writer.Write("usage");
            using (var writer = new StreamWriter(archive.CreateEntry("template/Command.cs").Open()))
                writer.Write("public class Command {}");
        }
        return stream.ToArray();
    }

    private static BlackboxOptions EnabledOptions()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "device-for-test"
        };
        options.Normalize();
        return options;
    }
}
