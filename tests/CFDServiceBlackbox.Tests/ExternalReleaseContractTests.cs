using System.Text.Json;

namespace CFDServiceBlackbox.Tests;

public sealed class ExternalReleaseContractTests
{
    public static IEnumerable<object[]> ArtifactCases() => ExternalReleaseContract.Artifacts.Select(artifact => new object[] { artifact.CaseId });

    [Theory]
    [MemberData(nameof(ArtifactCases))]
    public void Published_artifacts_require_the_registered_bytes_and_get_only_method_boundary(string caseId)
    {
        Assert.True(ExternalReleaseContract.TryGetArtifact(caseId, out var artifact));
        Assert.True(artifact.Sha256.Length == 64 && artifact.Sha256.All(Uri.IsHexDigit));
        var cases = BlackboxCaseCatalog.ReleaseContractCases.Where(item => item.DisplayPath == artifact.Path).ToArray();
        Assert.Equal(new[] { "DELETE", "GET", "HEAD", "OPTIONS", "PATCH", "POST", "PUT" }, cases.Select(item => item.Method.Method).Order().ToArray());
        var requests = cases.Select(item => item.BuildRequest(new BlackboxOptions())).ToArray();
        Assert.All(requests, request =>
        {
            Assert.False(request.CaptureBody);
            Assert.False(request.IncludeDeviceIdentity);
            Assert.Equal(artifact.Kind, request.ArtifactKind);
        });
        var request = Assert.Single(cases, item => item.CaseId == caseId).BuildRequest(new BlackboxOptions());
        var response = ArtifactResponse(artifact);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(caseId, response).State);
        foreach (var changed in new[]
        {
            response with { ResponseBytes = artifact.SizeBytes + 1 },
            response with { ArtifactSha256 = new string('0', 64) },
            response with { ArtifactMarkerValid = false },
            response with { HasNoSniff = false },
            response with { HasImmutableCache = false },
            response with { ContentDispositionFileName = "unexpected.exe" }
        }) Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId, changed).State);
        var result = BlackboxResponseValidator.Validate(caseId, response);
        Assert.DoesNotContain(artifact.Sha256, JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("R1-AUTOCAD-LEGACY-1-0-3")]
    [InlineData("R1-AUTOCAD-LEGACY-1-0-5")]
    public void Only_declared_legacy_autocad_redirects_are_valid(string caseId)
    {
        var redirect = new BlackboxResponse(true, 302, null, 0, string.Empty, ApprovedAutocadSetupRedirect: true);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(caseId, redirect).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId, redirect with { StatusCode = 200 }).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId, redirect with { ApprovedAutocadSetupRedirect = false }).State);
    }

    [Theory]
    [InlineData("R1-AUTOCAD-CHECK-UPGRADE", true)]
    [InlineData("R1-AUTOCAD-CHECK-CURRENT", false)]
    [InlineData("R1-AUTOCAD-CHECK-NO-DOWNGRADE", false)]
    public void Autocad_updates_use_the_installer_release_not_the_old_frozen_channel_or_revit_package(string caseId, bool updateAvailable)
    {
        var response = AutocadUpdateResponse(updateAvailable);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(caseId, response).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            AutocadUpdateResponse(!updateAvailable)).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            AutocadUpdateResponse(updateAvailable, latestVersion: "1.0.1")).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            AutocadUpdateResponse(updateAvailable, packagePath: RevitReleaseContract.CanonicalUpdatePath)).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            AutocadUpdateResponse(updateAvailable, size: ExternalReleaseContract.AutocadUpdateSizeBytes + 1)).State);
        if (!updateAvailable)
            Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(caseId,
                response with { Body = "{\"software\":\"autocad\",\"channel\":\"production\",\"latest_version\":\"1.0.9\",\"update_available\":false}" }).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(caseId,
            response with { Body = response.Body[..^1] + ",\"access_token\":\"not-allowed\"}" }).State);
    }

    [Fact]
    public void Additional_download_guards_accept_route_specific_safe_non_get_responses()
    {
        var head = BlackboxCaseCatalog.ReleaseContractCases.First(item => item.CaseId.EndsWith("-HEAD", StringComparison.Ordinal));
        var post = BlackboxCaseCatalog.ReleaseContractCases.First(item => item.CaseId.EndsWith("-POST", StringComparison.Ordinal));
        var options = BlackboxCaseCatalog.ReleaseContractCases.First(item => item.CaseId.EndsWith("-OPTIONS", StringComparison.Ordinal));
        var legacyHead = BlackboxCaseCatalog.ReleaseContractCases.First(item =>
            item.CaseId.StartsWith("R1-P008-AUTOCAD-LEGACY-", StringComparison.Ordinal) &&
            item.CaseId.EndsWith("-HEAD", StringComparison.Ordinal));

        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate(head.CaseId,
                new BlackboxResponse(true, 200, "application/zip", 0, string.Empty)).State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate(options.CaseId,
                new BlackboxResponse(true, 200, "application/zip", 768122, string.Empty,
                    ContentDispositionAttachment: true, ArtifactMarkerValid: true)).State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate(post.CaseId,
                new BlackboxResponse(true, 403, "application/json", 24, "{\"error\":\"blocked\"}" )).State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate(legacyHead.CaseId,
                new BlackboxResponse(true, 302, null, 0, string.Empty, ApprovedAutocadSetupRedirect: true)).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate(post.CaseId,
                new BlackboxResponse(true, 200, "application/zip", 12, string.Empty,
                    ArtifactMarkerValid: true)).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate(post.CaseId,
                new BlackboxResponse(true, 302, null, 0, string.Empty)).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate(post.CaseId,
                new BlackboxResponse(true, 302, null, 0, string.Empty, ApprovedAutocadSetupRedirect: true)).State);
        Assert.Equal(BlackboxCaseCatalog.ReleaseContractCases.Count,
            BlackboxCaseCatalog.ReleaseContractCases.Select(item => item.CaseId).Distinct(StringComparer.Ordinal).Count());
    }

    private static BlackboxResponse ArtifactResponse(PublishedArtifactContract artifact) => new(true, 200,
        artifact.Kind == BlackboxArtifactKind.UpdateZip ? "application/zip" : "application/octet-stream", artifact.SizeBytes, string.Empty,
        ContentDispositionAttachment: true, ContentDispositionFileName: artifact.FileName,
        HasNoSniff: true, HasNoReferrer: true, HasNoIndex: true, HasImmutableCache: true,
        ArtifactMarkerValid: true, ArtifactSha256: artifact.Sha256);

    private static BlackboxResponse AutocadUpdateResponse(bool available, string? latestVersion = null, string? packagePath = null, long? size = null) =>
        TestResponses.Json(200, JsonSerializer.Serialize(new
        {
            software = "autocad", channel = "production", latest_version = latestVersion ?? ExternalReleaseContract.AutocadVersion,
            update_available = available, package_url = $"http://XZA000766616.lhwork.net{packagePath ?? ExternalReleaseContract.AutocadUpdatePath}",
            package_size = size ?? ExternalReleaseContract.AutocadUpdateSizeBytes, sha256 = ExternalReleaseContract.AutocadUpdateSha256
        }));
}
