using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CFDServiceBlackbox.Storage;

namespace CFDServiceBlackbox.Tests;

public sealed class BackendContractV206Tests
{
    [Fact]
    public void Defaults_and_registered_scenarios_use_v206_contract()
    {
        var options = new BlackboxOptions();
        options.Normalize();

        Assert.Equal("http://XZA000766616.lhwork.net", BlackboxOptions.ApprovedTargetUrl);
        Assert.True(BlackboxOptions.TryParseApprovedTarget("http://xza000766616.lhwork.net/", out var target));
        Assert.Equal(80, target.Port);
        Assert.False(BlackboxOptions.TryParseApprovedTarget("http://XZA000766616.lhwork.net:18000", out _));
        Assert.Equal(2, PersistenceSchema.CurrentVersion);

        var ids = BlackboxCaseCatalog.Scenarios.Select(item => item.Id).ToArray();
        Assert.Contains(BlackboxScenarioIds.Foundation, ids);
        Assert.Contains(BlackboxScenarioIds.ReleaseContract, ids);
        Assert.Contains(BlackboxScenarioIds.ExecutorReadOnly, ids);
        Assert.Contains(BlackboxScenarioIds.CommandReadOnly, ids);
        Assert.Contains(BlackboxScenarioIds.SseNegative, ids);
        Assert.Contains(BlackboxScenarioIds.AcceptanceSuite, ids);
        Assert.Contains(BlackboxScenarioIds.FullCheckSuite, ids);
        Assert.DoesNotContain("service.blackbox.foundation.v2", ids);
        Assert.All(BlackboxCaseCatalog.Scenarios, scenario =>
        {
            Assert.Equal(BlackboxScenarioIds.ContractId, scenario.ContractId);
            Assert.NotEmpty(scenario.RequirementIds);
        });
    }

    [Fact]
    public void Release_metadata_is_normalized_and_missing_values_fail_closed()
    {
        var missing = EnabledOptions();
        Assert.False(missing.HasReleaseMetadata);
        Assert.Equal("RELEASE_METADATA_NOT_CONFIGURED", missing.ReleaseBlockedReason);

        var configured = EnabledOptions();
        configured.ExpectedSetupSizeBytes = 10;
        configured.ExpectedSetupSha256 = new string('A', 64);
        configured.ExpectedUpdateSizeBytes = 20;
        configured.ExpectedUpdateSha256 = new string('b', 64);
        configured.Normalize();

        Assert.True(configured.HasReleaseMetadata);
        Assert.Equal(new string('a', 64), configured.ExpectedSetupSha256);
        Assert.Null(configured.ReleaseBlockedReason);
    }

    [Fact]
    public async Task Fixed_authorities_and_dns_observation_do_not_expose_addresses()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>ok</html>", Encoding.UTF8, "text/html")
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(EnabledOptions(), client, new FixedDnsResolver());

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get, "/", null, false, 3,
            Authority: BlackboxAuthority.ApprovedShortHost,
            ObserveDnsAlias: true));

        Assert.Equal("xza000766616", handler.Requests.Single().RequestUri!.Host);
        Assert.Equal(80, handler.Requests.Single().RequestUri!.Port);
        Assert.True(response.SameApprovedEntry);
        Assert.DoesNotContain("10.30.1.1", System.Text.Json.JsonSerializer.Serialize(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Artifact_is_streamed_hashed_and_marker_checked_without_body_capture()
    {
        var bytes = new byte[512];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3c);
        bytes[0x80] = (byte)'P';
        bytes[0x81] = (byte)'E';
        var expectedHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var handler = new RecordingHandler(_ =>
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "CopilotForDesign-Setup.exe" };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            response.Headers.TryAddWithoutValidation("X-Content-Type-Options", "nosniff");
            response.Headers.TryAddWithoutValidation("Referrer-Policy", "no-referrer");
            response.Headers.TryAddWithoutValidation("X-Robots-Tag", "noindex");
            response.Headers.TryAddWithoutValidation("Cache-Control", "public, immutable");
            return response;
        });
        using var client = new HttpClient(handler);
        var transport = new HttpBlackboxTransport(EnabledOptions(), client);

        var response = await transport.SendAsync(new BlackboxRequest(
            HttpMethod.Get, BlackboxCaseCatalog.CanonicalSetupPath, null, false, 3,
            CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SetupExecutable));
        var validation = BlackboxResponseValidator.Validate(
            "R1-P006-SETUP-CANONICAL", response, expectedSetupSizeBytes: bytes.Length, expectedSetupSha256: expectedHash);

        Assert.Equal(string.Empty, response.Body);
        Assert.Equal(expectedHash, response.ArtifactSha256);
        Assert.DoesNotContain(expectedHash, System.Text.Json.JsonSerializer.Serialize(response), StringComparison.OrdinalIgnoreCase);
        Assert.True(response.ArtifactMarkerValid);
        Assert.Equal(BlackboxRunState.PASSED, validation.State);
        Assert.DoesNotContain(expectedHash, validation.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(expectedHash, string.Join('|', validation.Evidence ?? []), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Command_execution_requires_v206_shape_and_direct_content_fields()
    {
        var expectedFields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["document_title"] = "string",
            ["revit_version"] = "string",
            ["active_view"] = "string"
        };
        var accepted = TestResponses.Json(200,
            """{"ok":true,"wait":true,"request_id":"req-1","result":{"status":"completed","content":[{"document_title":"Demo","revit_version":"2019","active_view":"Level 1"}]}}""");
        var wrapped = TestResponses.Json(200,
            """{"ok":true,"wait":true,"request_id":"req-1","result":{"status":"completed","content":[{"output":{"document_title":"Demo"}}]}}""");
        var arbitrary = TestResponses.Json(200,
            """{"ok":true,"wait":true,"request_id":"req-1","result":{"status":"completed","content":[{"foo":"bar"}]}}""");
        var wrongTypes = TestResponses.Json(200,
            """{"ok":true,"wait":true,"request_id":"req-1","result":{"status":"completed","content":[{"document_title":42,"revit_version":true,"active_view":{}}]}}""");
        var secret = TestResponses.Json(200,
            """{"ok":true,"wait":true,"request_id":"req-1","access_token":"redacted","result":{"status":"completed","content":[{"document_title":"Demo","revit_version":"2019","active_view":"Level 1"}]}}""");

        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", accepted, expectedCommandOutputFields: expectedFields).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", wrapped, expectedCommandOutputFields: expectedFields).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", arbitrary, expectedCommandOutputFields: expectedFields).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", wrongTypes, expectedCommandOutputFields: expectedFields).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", secret, expectedCommandOutputFields: expectedFields).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("C3-P012-EXECUTE", accepted).State);
    }

    [Fact]
    public void Registry_v206_requires_the_actual_66_online_commands_and_a_concrete_readonly_output_schema()
    {
        var complete = RegistryResponse(66, declaredTotal: 66, includeSchemaFields: true);
        var lyingTotal = RegistryResponse(9, declaredTotal: 66, includeSchemaFields: true);
        var emptySchema = RegistryResponse(66, declaredTotal: 66, includeSchemaFields: false);
        var duplicateCommands = RegistryResponse(66, declaredTotal: 66, includeSchemaFields: true, duplicateCommandIds: true);
        var currentServerShape = RegistryResponse(66, declaredTotal: 66, includeSchemaFields: true, currentServerShape: true);

        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("E3-P011-REGISTRY", complete).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("E3-P011-REGISTRY", lyingTotal).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("E3-P011-REGISTRY", emptySchema).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("E3-P011-REGISTRY", duplicateCommands).State);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("E3-P011-REGISTRY", currentServerShape).State);
        Assert.True(BlackboxResponseValidator.TryGetReadOnlyCommandOutputFields(complete, out var fields));
        Assert.Equal(["active_view", "document_title", "revit_version"], fields.Keys.Order(StringComparer.Ordinal));
        Assert.All(fields.Values, type => Assert.Equal("string", type));
        Assert.True(BlackboxResponseValidator.TryGetReadOnlyCommandOutputFields(currentServerShape, out var currentFields));
        Assert.Equal(["active_view_name", "document_title", "revit_version"], currentFields.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Production_update_metadata_accepts_current_package_size_and_keeps_source_identity_external()
    {
        var expectedHash = new string('b', 64);
        var valid = UpdateResponse(2345, expectedHash);
        var currentServerShape = TestResponses.Json(200, JsonSerializer.Serialize(new
        {
            channel = "production",
            latest_version = RevitReleaseContract.CurrentVersion,
            update_available = true,
            package_url = $"http://XZA000766616.lhwork.net{BlackboxCaseCatalog.CanonicalUpdatePath}",
            package_size = 2345,
            sha256 = expectedHash,
            release_notes = "Current production release."
        }));
        var wrongSize = UpdateResponse(1, expectedHash);
        var wrongHash = UpdateResponse(2345, new string('c', 64));

        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate(
            "R1-P009-UPGRADE", valid, expectedUpdateSizeBytes: 2345, expectedUpdateSha256: expectedHash).State);
        var currentValidation = BlackboxResponseValidator.Validate(
            "R1-P009-UPGRADE", currentServerShape, expectedUpdateSizeBytes: 2345, expectedUpdateSha256: expectedHash);
        Assert.Equal(BlackboxRunState.PASSED, currentValidation.State);
        Assert.DoesNotContain(currentValidation.Assertions, assertion =>
            assertion.Name is "executor_source_commit_match" or "release_commit_match" or "release_notes_direct_intranet");
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(
            "R1-P009-UPGRADE", wrongSize, expectedUpdateSizeBytes: 2345, expectedUpdateSha256: expectedHash).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate(
            "R1-P009-UPGRADE", wrongHash, expectedUpdateSizeBytes: 2345, expectedUpdateSha256: expectedHash).State);
    }

    [Fact]
    public void Production_update_unavailable_fixture_is_fail_closed_and_sanitized()
    {
        var unavailable = TestResponses.Json(503,
            """{"error":"production_update_unavailable","detail":"release metadata mismatch"}""");
        var leaked = TestResponses.Json(503,
            """{"error":"production_update_unavailable","access_token":"redacted"}""");

        var accepted = BlackboxResponseValidator.Validate("R1-P009-METADATA-MISMATCH", unavailable);
        var rejected = BlackboxResponseValidator.Validate("R1-P009-UNAVAILABLE", leaked);

        Assert.Equal(BlackboxRunState.PASSED, accepted.State);
        Assert.Equal(BlackboxRunState.FAILED, rejected.State);
        Assert.Contains(rejected.Assertions, assertion => assertion.Name == "sensitive_fields_empty" && !assertion.Passed);
    }

    [Fact]
    public void Non_revit_update_is_either_rejected_or_strictly_isolated()
    {
        var rejected = TestResponses.Json(400, """{"error":"unsupported_production_software"}""");
        var isolated = TestResponses.Json(200, """{"software":"autocad","channel":"production","latest_version":"1.0.1","package_url":"http://xza000766616.lhwork.net/downloads/autocad/updates/production/1.0.1/CopilotForDesign.AutoCAD-Update.zip","package_size":748571,"sha256":"4425021f3a7474223f4fa97b57b4be5585fbfa12d15927a56f9c8052f53d0527"}""");
        var crossedProduct = TestResponses.Json(200, $"{{\"software\":\"autocad\",\"channel\":\"production\",\"latest_version\":\"1.0.1\",\"package_url\":\"http://xza000766616.lhwork.net{RevitReleaseContract.CanonicalUpdatePath}\",\"package_size\":748571,\"sha256\":\"4425021f3a7474223f4fa97b57b4be5585fbfa12d15927a56f9c8052f53d0527\"}}");
        var leaked = TestResponses.Json(200, """{"software":"autocad","channel":"production","latest_version":"1.0.1","package_url":"http://xza000766616.lhwork.net/downloads/autocad/updates/production/1.0.1/CopilotForDesign.AutoCAD-Update.zip","package_size":748571,"sha256":"4425021f3a7474223f4fa97b57b4be5585fbfa12d15927a56f9c8052f53d0527","access_token":"redacted"}""");

        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("R1-P009-UNSUPPORTED-SOFTWARE", rejected).State);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("R1-P009-UNSUPPORTED-SOFTWARE", isolated).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("R1-P009-UNSUPPORTED-SOFTWARE", crossedProduct).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("R1-P009-UNSUPPORTED-SOFTWARE", leaked).State);
    }

    [Fact]
    public void Release_method_matrix_covers_hidden_compatibility_setup()
    {
        var compatMethods = BlackboxCaseCatalog.ReleaseContractCases
            .Where(item => item.DisplayPath == BlackboxCaseCatalog.CompatibleSetupPath)
            .Where(item => item.Method != HttpMethod.Get)
            .ToArray();

        Assert.Equal(6, compatMethods.Length);
        Assert.All(compatMethods, item => Assert.StartsWith("R1-P008-COMPAT-SETUP-", item.CaseId, StringComparison.Ordinal));
    }

    [Fact]
    public void Hidden_compatibility_download_page_requires_current_revit_and_executor_copy()
    {
        var valid = TestResponses.Html(200,
            $"<html>Revit 2019 Executor {RevitReleaseContract.CurrentVersion} CopilotForDesign-Setup.exe</html>");
        var stale = TestResponses.Html(200,
            "<html>Revit 2019 Executor 2.0.6 CopilotForDesign-Setup.exe</html>");

        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("R1-P006-COMPAT-PAGE", valid).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("R1-P006-COMPAT-PAGE", stale).State);
    }

    [Fact]
    public void Landing_page_copy_does_not_expand_owner_fixed_revit_2019_scope()
    {
        var broadClaim = TestResponses.Html(200, "<html>支持 Revit 2019-2024</html>");
        var neutral = TestResponses.Html(200, "<html>Copilot for Design</html>");

        var broadValidation = BlackboxResponseValidator.Validate("F3-P001-LANDING", broadClaim);
        Assert.Equal(BlackboxRunState.PASSED, broadValidation.State);
        Assert.Contains("Revit 2019", broadValidation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("2020", broadValidation.Message, StringComparison.Ordinal);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("F3-P001-LANDING", neutral).State);
    }

    [Fact]
    public void Floating_requires_no_store_and_no_cache_boundary()
    {
        var valid = TestResponses.Html(200, "<html>Copilot for Design</html>") with
        {
            HasNoStore = true,
            HasNoCache = true
        };
        var cacheable = valid with { HasNoCache = false };

        var accepted = BlackboxResponseValidator.Validate("F3-P001-FLOATING", valid);
        var rejected = BlackboxResponseValidator.Validate("F3-P001-FLOATING", cacheable);

        Assert.Equal(BlackboxRunState.PASSED, accepted.State);
        Assert.Contains(accepted.Assertions, item => item.Name == "cache_control_no_store" && item.Passed);
        Assert.Contains(accepted.Assertions, item => item.Name == "cache_control_no_cache" && item.Passed);
        Assert.Equal(BlackboxRunState.FAILED, rejected.State);
        Assert.Contains(rejected.Assertions, item => item.Name == "cache_control_no_cache" && !item.Passed);
    }

    [Fact]
    public void Foundation_agent_contracts_require_running_and_explicit_false()
    {
        var running = TestResponses.Json(200, "{\"status\":\"running\",\"active_agents\":0}");
        var stopped = TestResponses.Json(200, "{\"status\":\"stopped\",\"active_agents\":0}");
        var unknownFalse = TestResponses.Json(404, "{\"ok\":false,\"error\":\"unknown endpoint\"}");
        var unknownAbsent = TestResponses.Json(404, "{\"error\":\"unknown endpoint\"}");

        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("F3-P003-AGENT-STATE", running).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("F3-P003-AGENT-STATE", stopped).State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("F3-P004-UNKNOWN-ACTION", unknownFalse).State);
        Assert.Equal(BlackboxRunState.FAILED,
            BlackboxResponseValidator.Validate("F3-P004-UNKNOWN-ACTION", unknownAbsent).State);

        // Legacy F2 validation intentionally retains its permissive historical
        // shape for archived evidence compatibility.
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("F2-09", stopped).State);
        Assert.Equal(BlackboxRunState.PASSED,
            BlackboxResponseValidator.Validate("F2-11", unknownAbsent).State);
    }

    [Fact]
    public void Release_contract_catalog_covers_both_old_and_future_fixed_artifact_paths()
    {
        var paths = BlackboxCaseCatalog.ReleaseContractCases
            .Where(item => item.CaseId.EndsWith("-404", StringComparison.Ordinal))
            .Select(item => item.DisplayPath)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("/downloads/revit/2.0.5/CopilotForDesign-Setup.exe", paths);
        Assert.Contains("/downloads/revit/updates/production/2.0.5/CopilotForDesign-Update.zip", paths);
        Assert.Contains("/downloads/revit/2.0.13/CopilotForDesign-Setup.exe", paths);
        Assert.Contains("/downloads/revit/updates/production/2.0.13/CopilotForDesign-Update.zip", paths);
        Assert.Contains("/downloads/revit/updates/production/2.0.12/other.zip", paths);
    }

    [Fact]
    public void New_contract_results_never_emit_legacy_observed_codes()
    {
        var response = TestResponses.Json(200,
            $"{{\"ok\":true,\"software\":\"Revit\",\"executors\":[{{\"online\":true}}],\"software_version\":\"2019\",\"executor_version\":\"{RevitReleaseContract.CurrentVersion}\",\"last_seen_at\":\"2026-08-27T00:00:00Z\",\"commands_version\":1}}");

        var validation = BlackboxResponseValidator.Validate("E3-P010-STATUS", response);
        var invalid = BlackboxResponseValidator.Validate("E3-P010-STATUS", TestResponses.Json(200, "{}"));

        Assert.Equal(BlackboxRunState.PASSED, validation.State);
        Assert.Equal("E3-P010-STATUS", validation.Code);
        Assert.Contains("仅作现场观察", validation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Executor 2.0.12", validation.Message, StringComparison.Ordinal);
        Assert.Equal(BlackboxRunState.FAILED, invalid.State);
        Assert.Equal("CONTRACT_ASSERTION_FAILED", invalid.Code);
    }

    [Fact]
    public void Executor_status_accepts_versions_nested_in_current_online_revit_executor()
    {
        var response = TestResponses.Json(200,
            $"{{\"ok\":true,\"software\":[\"Revit\"],\"executors\":[{{\"software\":\"Revit\",\"software_version\":\"2019\",\"executor_version\":\"{RevitReleaseContract.CurrentVersion}\",\"online\":true,\"last_seen_at\":\"2026-08-28T07:30:00Z\"}}],\"commands_version\":1787901047}}");

        var validation = BlackboxResponseValidator.Validate("E3-P010-STATUS", response);

        Assert.Equal(BlackboxRunState.PASSED, validation.State);
        Assert.All(validation.Assertions, assertion => Assert.True(assertion.Passed, assertion.Name));
    }

    [Fact]
    public void Sse_v2_accepts_sanitized_plain_400_before_streaming_and_still_requires_stream_terminal()
    {
        var empty = new BlackboxResponse(true, 400, null, 13, "Invalid input");
        var invalidJson = new BlackboxResponse(true, 400, null, 12, "Invalid JSON");
        var streamed = new BlackboxResponse(
            true,
            200,
            "text/event-stream",
            45,
            "event:error\ndata:invalid json\n\nevent:done\n\n");
        var errorTerminalStream = new BlackboxResponse(
            true,
            200,
            "text/event-stream",
            31,
            "event:error\ndata:invalid json\n\n");
        var unterminatedStream = new BlackboxResponse(
            true,
            200,
            "text/event-stream",
            32,
            "event:status\ndata:invalid json\n\n");
        var leaked = new BlackboxResponse(true, 400, null, 25, "Invalid JSON access_token");

        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("S2-P015-EMPTY", empty).State);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("S2-P015-INVALID-JSON", invalidJson).State);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("S2-P015-INVALID-JSON", streamed).State);
        Assert.Equal(BlackboxRunState.PASSED, BlackboxResponseValidator.Validate("S2-P015-INVALID-JSON", errorTerminalStream).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("S2-P015-INVALID-JSON", unterminatedStream).State);
        Assert.Equal(BlackboxRunState.FAILED, BlackboxResponseValidator.Validate("S2-P015-INVALID-JSON", leaked).State);
    }

    private static BlackboxResponse RegistryResponse(
        int commandCount,
        int declaredTotal,
        bool includeSchemaFields,
        bool duplicateCommandIds = false,
        bool currentServerShape = false)
    {
        var commands = Enumerable.Range(0, commandCount).Select(index => new
        {
            command_id = duplicateCommandIds || index == 0 ? BlackboxScenarioIds.ReadOnlyCommandId : $"revit.command.{index}",
            name = $"Command {index}", software = "Revit", availability = "online",
            plugin_name = $"Copilot.Plugin{index % 9}", plugin_display_name = $"Plugin {index % 9}",
            plugin_version = RevitReleaseContract.CurrentVersion, plugin_is_built_in = !currentServerShape, registration_status = "registered",
            tier = currentServerShape ? null : "best", is_destructive = false, input_schema = new { },
            output_schema = includeSchemaFields
                ? new Dictionary<string, object>
                {
                    ["type"] = "object",
                    ["properties"] = new Dictionary<string, object>
                    {
                        ["document_title"] = new { type = "string" },
                        ["revit_version"] = new { type = "string" },
                        [currentServerShape ? "active_view_name" : "active_view"] = new { type = "string" }
                    },
                    ["required"] = currentServerShape
                        ? Array.Empty<string>()
                        : new[] { "document_title", "revit_version", "active_view" }
                }
                : new Dictionary<string, object> { ["type"] = "object" }
        });
        return TestResponses.Json(200, JsonSerializer.Serialize(new { ok = true, total = declaredTotal, commands }));
    }

    private static BlackboxResponse UpdateResponse(
        long size,
        string sha256,
        string sourceCommit = "20b44ad7d7137f224e98cd9cc43728c060208efe",
        string releaseNotes = "Direct intranet traffic does not inherit the Internet proxy.") =>
        TestResponses.Json(200, JsonSerializer.Serialize(new
        {
            channel = "production",
            latest_version = RevitReleaseContract.CurrentVersion,
            update_available = true,
            package_url = $"http://XZA000766616.lhwork.net{BlackboxCaseCatalog.CanonicalUpdatePath}",
            size,
            sha256,
            executor_source_commit = sourceCommit,
            release_commit = "dfa99de9395b866fb80c9384aa7dbde380433830",
            release_notes = releaseNotes
        }));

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

    private sealed class FixedDnsResolver : IBlackboxDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(new[] { IPAddress.Parse("10.30.1.1") });
    }
}
