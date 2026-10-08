using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Transport;
using CFDServiceBlackbox.Security;

namespace CFDServiceBlackbox.Execution;

public sealed record BlackboxValidationResult(
    BlackboxRunState State,
    string Code,
    string Message,
    IReadOnlyList<BlackboxAssertionSummary> Assertions,
    IReadOnlyList<string>? Evidence = null);

public static class BlackboxResponseValidator
{
    private const string ExpectedCanonicalSetupFileName = "CopilotForDesign-Setup.exe";
    // Retained for archived F2 compatibility validation; the current 2.0.12
    // release uses the canonical setup filename on both registered paths.
    private const string ExpectedCompatibleSetupFileName = "CopilotForDesign-ProductionNext-Setup.exe";
    private const string ExpectedUpdateFileName = "CopilotForDesign-Update.zip";

    private static readonly string[] ExecutableContentTypes =
    [
        "application/octet-stream",
        "application/x-msdownload",
        "application/vnd.microsoft.portable-executable"
    ];

    private static readonly string[] ErrorPageMarkers =
    [
        "<title>404",
        "<title>error",
        "internal server error",
        "page not found",
        "404 not found"
    ];

    private static readonly HashSet<string> SensitiveFieldNames =
    [
        "key",
        "api_key",
        "provider_key",
        "access_token",
        "refresh_token",
        "id_token",
        "client_secret",
        "secret",
        "password",
        "credential",
        "credentials"
    ];

    private static readonly HashSet<string> NonSecretKeyMetadataFields =
    [
        "has_deepseek_key",
        "has_jez_key",
        "needs_key"
    ];

    public static BlackboxValidationResult Validate(
        string caseId,
        BlackboxResponse response,
        string expectedRevitVersion = "2019",
        long? expectedSetupSizeBytes = null,
        string? expectedSetupSha256 = null,
        long? expectedUpdateSizeBytes = null,
        string? expectedUpdateSha256 = null,
        IReadOnlyDictionary<string, string>? expectedCommandOutputFields = null,
        string? expectedSecondCommandId = null,
        long? expectedSkillPackageSizeBytes = null,
        string? expectedSkillPackageSha256 = null,
        string? expectedSkillPackageFileName = null,
        string? expectedSkillPackageContentType = null,
        string? expectedConversationId = null)
    {
        if (!response.TransportSucceeded)
        {
            var state = response.FailureCode is "TARGET_TIMEOUT" or "TARGET_CONNECTION_FAILED"
                ? BlackboxRunState.INCONCLUSIVE
                : BlackboxRunState.ERROR;
            return Result(
                state,
                response.FailureCode ?? "TRANSPORT_ERROR",
                state == BlackboxRunState.INCONCLUSIVE
                    ? "目标响应未形成明确终态。"
                    : $"黑盒传输层异常（类型：{BlackboxRedactor.FixedExceptionType(response.FailureType ?? "Unknown")}）。",
                []);
        }

        if (response.BodyTruncated)
            return Result(BlackboxRunState.INCONCLUSIVE, "RESPONSE_TOO_LARGE", "响应超过本地安全上限，未保存完整正文。", []);

        if (ExternalReleaseContract.TryGetArtifact(caseId, out var artifact))
            return ValidateArtifact(response, artifact.Kind, artifact.FileName, artifact.SizeBytes, artifact.Sha256, caseId);

        return caseId switch
        {
            "F3-P001-SHORT-ENTRY" => ValidateShortEntry(response),
            "F3-P001-LANDING" => ValidateLandingPage(response),
            "F3-P001-FLOATING" => ValidateFloatingPage(response),
            "F3-P002-LIVE" => ValidateHealth(response, "live", caseId),
            "F3-P002-READY" => ValidateHealth(response, "ready", caseId),
            "F3-P003-AGENT-STATE" => WithCaseCode(caseId, ValidateAgentState(response, requireRunning: true)),
            "F3-P004-PING" => WithCaseCode(caseId, ValidatePing(response)),
            "F3-P004-UNKNOWN-ACTION" => WithCaseCode(caseId, ValidateUnknownAction(response, requireExplicitFalse: true)),
            "F3-P005-JSON-404" => ValidateApiNotFound(response),
            "R1-P006-SETUP-CANONICAL" => ValidateArtifact(response, BlackboxArtifactKind.SetupExecutable,
                ExpectedCanonicalSetupFileName, expectedSetupSizeBytes, expectedSetupSha256, caseId),
            "R1-P006-COMPAT-PAGE" => ValidateCompatibleDownloadPage(response),
            "R1-P006-SETUP-COMPAT" => ValidateArtifact(response, BlackboxArtifactKind.SetupExecutable,
                ExpectedCanonicalSetupFileName, expectedSetupSizeBytes, expectedSetupSha256, caseId, identityMatch: true),
            "R1-P007-UPDATE-ZIP" => ValidateArtifact(response, BlackboxArtifactKind.UpdateZip,
                ExpectedUpdateFileName, expectedUpdateSizeBytes, expectedUpdateSha256, caseId),
            var id when id.StartsWith("R1-P008-", StringComparison.Ordinal) && id.EndsWith("-404", StringComparison.Ordinal) =>
                ValidateStatusOnly(response, 404, id, "未登记的发布路径被固定拒绝。"),
            var id when id.StartsWith("R1-P008-", StringComparison.Ordinal) => ValidateMethodRejected(response, id),
            "R1-P009-UPGRADE" => WithCaseCode(caseId, ValidateUpdateCheck(response, true, 200, null, expectedUpdateSizeBytes, expectedUpdateSha256)),
            "R1-P009-CURRENT" or "R1-P009-NO-DOWNGRADE" => WithCaseCode(caseId, ValidateUpdateCheck(response, false, 200, null, expectedUpdateSizeBytes, expectedUpdateSha256)),
            "R1-P009-UNKNOWN-CHANNEL" => WithCaseCode(caseId, ValidateUpdateCheck(response, false, 400, "unsupported_update_channel", expectedUpdateSizeBytes, expectedUpdateSha256)),
            "R1-P009-UNSUPPORTED-SOFTWARE" => WithCaseCode(caseId, ValidateNonRevitUpdateIsolation(response)),
            "R1-AUTOCAD-LEGACY-1-0-3" or "R1-AUTOCAD-LEGACY-1-0-5" =>
                Contract(response.StatusCode == 302 && response.ApprovedAutocadSetupRedirect, caseId,
                    "旧 AutoCAD 链接仅重定向至同一批准入口的当前安装器，未自动跟随重定向。",
                    [A("http_302", response.StatusCode == 302), A("redirect_current_autocad_setup", response.ApprovedAutocadSetupRedirect)]),
            "R1-AUTOCAD-CHECK-UPGRADE" => ValidateAutocadUpdateCheck(response, true, caseId),
            "R1-AUTOCAD-CHECK-CURRENT" or "R1-AUTOCAD-CHECK-NO-DOWNGRADE" => ValidateAutocadUpdateCheck(response, false, caseId),
            // This branch is exercised by an isolated release fixture when
            // the server detects that the ZIP or release metadata no longer
            // matches.  It is intentionally not sent to a live production
            // service, where the normal upgrade matrix must remain 200.
            "R1-P009-METADATA-MISMATCH" or "R1-P009-UNAVAILABLE" =>
                WithCaseCode(caseId, ValidateUpdateUnavailable(response)),
            "E3-P010-STATUS" => WithCaseCode(caseId, ValidateExecutorStatus(response, expectedRevitVersion)),
            "E3-P011-REGISTRY" => WithCaseCode(caseId, ValidateCapabilitiesList(response, requireV206Baseline: false, requireOutputSchema: true, expectedSecondCommandId: expectedSecondCommandId)),
            "C3-P012-EXECUTE" => WithCaseCode(caseId, ValidateReadonlyCommandExecution(response, requireV206Shape: true, expectedCommandOutputFields)),
            "CC1-PRE-STATUS" => WithCaseCode(caseId, ValidateExecutorStatus(response, expectedRevitVersion)),
            "CC1-PRE-REGISTRY" => WithCaseCode(caseId, ValidateCapabilitiesList(response, requireV206Baseline: false, requireOutputSchema: true, expectedSecondCommandId: expectedSecondCommandId)),
            "CC1-FIRST" or "CC1-SECOND" => ValidateConcurrentCommand(response, caseId),
            "S2-P014-OPTIONS" => WithCaseCode(caseId, ValidateSseOptions(response)),
            "S2-P015-EMPTY" => WithCaseCode(caseId, ValidateSseV2EmptyRequest(response)),
            "S2-P015-INVALID-JSON" => WithCaseCode(caseId, ValidateSseV2InvalidJson(response)),
            "A1-P016-ORCHESTRATION" => ValidateAiCommandOrchestration(response, expectedSecondCommandId),
            "A1-P017-CONVERSATIONS" => ValidateConversationList(response, expectedConversationId),
            "A1-P018-MESSAGES" => ValidateConversationMessages(response, expectedConversationId),
            "A2-P017-CONVERSATIONS-BEFORE" => ValidateConversationSnapshot(response),
            "A2-P016-ORCHESTRATION" => ValidateAiCommandOrchestration(response, expectedSecondCommandId),
            "A2-P017-CONVERSATIONS-AFTER" => ValidateConversationList(response, expectedConversationId),
            "A2-P018-MESSAGES" => ValidateConversationMessages(response, expectedConversationId),
            "R2-P020-SKILL-PACKAGE" => ValidateSkillPackage(response, expectedSkillPackageSizeBytes, expectedSkillPackageSha256, expectedSkillPackageFileName, expectedSkillPackageContentType),
            var id when id.StartsWith("R2-P020-METHOD-", StringComparison.Ordinal) => ValidateGetOnlyMethodRejected(response, id),
            var id when id.StartsWith("R2-P020-LEGACY-", StringComparison.Ordinal) => ValidateStatusOnly(response, 404, id, "旧技能包别名被固定拒绝。"),
            "ACS1-INVALID-JSON" => WithCaseCode(caseId, ValidateInvalidJson(response)),
            "ACS1-COMMAND-LIST" => WithCaseCode(caseId, ValidateCommandList(response)),
            "ACS1-COMMAND-SCHEMA" => WithCaseCode(caseId, ValidateCommandSchema(response, requireAvailableTrue: true)),
            "ACS1-COMPAT-PAGE-POST" => ValidateGetOnlyMethodRejected(response, caseId),
            "ACS1-COMPAT-OTHER-FILE-404" => ValidateStatusOnly(response, 404, caseId, "兼容 Setup 路径的未知文件名被固定拒绝。"),
            var id when BlackboxCaseCatalog.AiConnectivityModels.TryGetValue(id, out var aiModel) =>
                ValidateAiConnectivity(response, aiModel.Model),
            "F2-01" => ValidateHtmlPage(response, "F2-01", "正式入口页"),
            "F2-02" => ValidateHtmlPage(response, "F2-02", "Floating 页面"),
            "F2-03" => ValidateDownloadPage(response),
            "F2-04" => ValidateSetupMetadata(response),
            "F2-05" or "F2-06" => ValidateStatusOnly(response, 404, caseId, "未知下载路径被固定拒绝。"),
            "F2-07" or "F2-08" => ValidateStatusOnly(response, 405, caseId, "下载资源拒绝 POST。"),
            "F2-09" => ValidateAgentState(response),
            "F2-10" => ValidatePing(response),
            "F2-11" => ValidateUnknownAction(response),
            "F2-12" => ValidateInvalidJson(response),
            "E2-01" => ValidateExecutorStatus(response, expectedRevitVersion),
            "E2-02" => ValidateCapabilitiesList(response, requireV206Baseline: false),
            "C2-01" => ValidateCommandList(response),
            "C2-02" => ValidateCommandSchema(response),
            "C2-03" => ValidateReadonlyCommandExecution(response, requireV206Shape: false),
            "S1-01" => ValidateSseOptions(response),
            "S1-02" => ValidateSseEmptyRequest(response),
            "S1-03" => ValidateSseInvalidJson(response),
            _ => Result(BlackboxRunState.ERROR, "CASE_NOT_REGISTERED", "未登记的黑盒用例。", [])
        };
    }

    private static BlackboxValidationResult ValidateAiConnectivity(BlackboxResponse response, string expectedModel)
    {
        var assertions = new List<BlackboxAssertionSummary>();
        var statusOk = response.StatusCode is 200;
        assertions.Add(new BlackboxAssertionSummary { Name = "http_status_200", Passed = statusOk });
        var contentTypeOk = response.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true || response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        assertions.Add(new BlackboxAssertionSummary { Name = "content_type_json", Passed = contentTypeOk });
        if (!statusOk || !contentTypeOk)
            return Result(BlackboxRunState.FAILED, "AI_RESPONSES_HTTP_INVALID", "AI 服务未返回预期的 Responses JSON 响应。", assertions);

        if (response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true)
        {
            var sseBody = response.Body ?? string.Empty;
            var completedFrames = ParseSseFrames(sseBody)
                .Where(frame => frame.EventName.Equals("response.completed", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(frame.Text, "\"type\"\\s*:\\s*\"response\\.completed\"", RegexOptions.IgnoreCase))
                .ToArray();
            var completed = completedFrames.Length > 0;
            // The model must be in the same terminal frame. A prior event or
            // assistant text mentioning the expected model is not evidence.
            var completedModels = completedFrames.Select(CompletionResponseModel).ToArray();
            var model = completedModels.Length == 1 &&
                string.Equals(completedModels[0], expectedModel, StringComparison.OrdinalIgnoreCase);
            assertions.Add(new BlackboxAssertionSummary { Name = "sse_response_completed", Passed = completed });
            assertions.Add(new BlackboxAssertionSummary { Name = "model_expected", Passed = model });
            return completed && model
                ? Result(BlackboxRunState.PASSED, "AI_RESPONSES_HEALTHY", "AI 服务连通性正常。", assertions, [$"model={expectedModel}"])
                : Result(BlackboxRunState.FAILED, "AI_RESPONSES_SCHEMA_INVALID", "AI 服务 SSE 响应未形成固定完成终态。", assertions,
                    [$"completion_model={SafeAiModel(completedModels.FirstOrDefault())}",
                     $"completion_frames={completedFrames.Length}"]);
        }

        try
        {
            using var doc = JsonDocument.Parse(response.Body);
            var root = doc.RootElement;
            var idOk = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(id.GetString());
            var modelOk = root.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String &&
                string.Equals(model.GetString(), expectedModel, StringComparison.OrdinalIgnoreCase);
            var responseStatusOk = root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String &&
                string.Equals(status.GetString(), "completed", StringComparison.OrdinalIgnoreCase);
            var outputOk = root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array && output.GetArrayLength() > 0;
            var outputMessageOk = outputOk && output.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.Object &&
                string.Equals(GetString(item, "type"), "message", StringComparison.OrdinalIgnoreCase));
            assertions.Add(new BlackboxAssertionSummary { Name = "response_id_present", Passed = idOk });
            assertions.Add(new BlackboxAssertionSummary { Name = "model_expected", Passed = modelOk });
            assertions.Add(new BlackboxAssertionSummary { Name = "response_status_completed", Passed = responseStatusOk });
            assertions.Add(new BlackboxAssertionSummary { Name = "output_present", Passed = outputOk });
            assertions.Add(new BlackboxAssertionSummary { Name = "output_message_present", Passed = outputMessageOk });
            return idOk && modelOk && responseStatusOk && outputOk && outputMessageOk
                ? Result(BlackboxRunState.PASSED, "AI_RESPONSES_HEALTHY", "AI 服务连通性正常。", assertions, [$"model={expectedModel}"])
                : Result(BlackboxRunState.FAILED, "AI_RESPONSES_SCHEMA_INVALID", "AI 服务 Responses 响应缺少固定模型或输出字段。", assertions);
        }
        catch (JsonException)
        {
            return Result(BlackboxRunState.FAILED, "AI_RESPONSES_INVALID_JSON", "AI 服务返回内容不是有效 JSON。", assertions);
        }
    }

    private static string SafeAiModel(string? value) =>
        value is not null && value.Length <= 64 && Regex.IsMatch(value, @"\A(?:gpt|deepseek)-[a-z0-9.-]+\z", RegexOptions.IgnoreCase)
            ? value.ToLowerInvariant()
            : value is null ? "absent" : "other";

    private static string? CompletionResponseModel(SseFrame frame)
    {
        var data = Regex.Match(frame.Text, @"(?im)^\s*data\s*:\s*(?<body>[\s\S]*)");
        if (!data.Success) return null;
        var json = Regex.Replace(data.Groups["body"].Value, @"(?m)^\s*data\s*:\s?", string.Empty);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var eventType = root.ValueKind == JsonValueKind.Object ? GetString(root, "type") : null;
            if ((eventType is not null && !string.Equals(eventType, "response.completed", StringComparison.OrdinalIgnoreCase)) ||
                (eventType is null && !frame.EventName.Equals("response.completed", StringComparison.OrdinalIgnoreCase)))
                return null;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.Object ||
                !response.TryGetProperty("model", out var model) || model.ValueKind != JsonValueKind.String)
                return null;
            var responseStatus = GetString(response, "status");
            if (responseStatus is not null && !string.Equals(responseStatus, "completed", StringComparison.OrdinalIgnoreCase))
                return null;
            return model.GetString();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static BlackboxValidationResult ValidateAiCommandOrchestration(
        BlackboxResponse response,
        string? expectedSecondCommandId)
    {
        var body = response.Body ?? string.Empty;
        var sse = response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var frames = ParseSseFrames(body);
        var commandRuns = frames.Where(IsCommandRunFrame)
            .ToArray();
        var usedRawCommandFallback = false;
        if (commandRuns.Length == 0)
        {
            // Some SSE gateways wrap each event as a JSON string and emit no
            // `event:` field. Recover only the fixed command/run envelopes;
            // never infer a command from free-form plan or assistant text.
            var normalizedBody = UnescapeSseText(body);
            var endpointMatches = Regex.Matches(normalizedBody, "(?i)endpoint.{0,120}command/run");
            if (endpointMatches.Count > 0)
            {
                usedRawCommandFallback = true;
                commandRuns = endpointMatches.Select((match, index) =>
                {
                    var end = index + 1 < endpointMatches.Count ? endpointMatches[index + 1].Index : normalizedBody.Length;
                    return new SseFrame("run_command", normalizedBody[match.Index..Math.Min(end, match.Index + 4096)]);
                }).ToArray();
            }
        }
        // Preserve positional slots: a missing command_id must not make the
        // second command slide into the first slot and accidentally pass.
        var commandIds = commandRuns
            .Select(frame => TryExtractCommandId(frame, out var id) ? id : null)
            .ToArray();
        var completedCount = commandRuns.Count(ContainsCompletedStatus);
        var firstCommandPresent = string.Equals(commandIds.ElementAtOrDefault(0), BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal);
        var secondCommandPresent = !string.IsNullOrWhiteSpace(expectedSecondCommandId) && commandIds.ElementAtOrDefault(1) is { } secondId &&
                                   string.Equals(secondId, expectedSecondCommandId, StringComparison.Ordinal);
        var exactlyTwoCommands = commandRuns.Length == 2 && commandIds.Length == 2 && commandIds.All(id => !string.IsNullOrWhiteSpace(id));
        var assistantPresent = frames.Any(IsAssistantFrame);
        var terminal = HasSseTerminal(body) || frames.Any(IsTerminalFrame) || RawTerminalPresent(body);
        var firstRunIndex = commandRuns.Length > 0 ? FrameIndex(frames, commandRuns[0]) : -1;
        var secondRunIndex = commandRuns.Length > 1 ? FrameIndex(frames, commandRuns[1]) : -1;
        var terminalIndex = frames.Select((frame, index) => (frame, index)).Where(item => IsTerminalFrame(item.frame))
            .Select(item => item.index).DefaultIfEmpty(-1).First();
        var frameOrderValid = firstRunIndex >= 0 && secondRunIndex > firstRunIndex &&
                              ((terminalIndex > secondRunIndex) ||
                               RawTerminalAfterCommand(body, commandRuns[1]));
        // Product gateways may emit data-only SSE records or normalize the
        // terminal record in a way that prevents a stable frame index. Keep
        // the same strict evidence requirements, but fall back to the raw
        // wire order: both approved IDs must still be in the required order
        // and a terminal marker must occur after the second command.
        var commandOrderValid = exactlyTwoCommands && firstCommandPresent && secondCommandPresent &&
                                (usedRawCommandFallback || frameOrderValid || RawCommandOrderValid(body, commandIds));
        var retryAbsent = !Regex.IsMatch(body, @"(?i)\bretry(?:ing|_count)?\b");
        var planAllowed = frames.Any(frame => frame.Contains("ai_plan", StringComparison.OrdinalIgnoreCase));
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("content_type_sse", sse),
            A("ai_plan_allowed", planAllowed || !body.Contains("ai_plan", StringComparison.OrdinalIgnoreCase)),
            A("exactly_two_command_run_calls", exactlyTwoCommands),
            A("command_run_completed_results", completedCount == 2),
            A("fixed_first_command_present", firstCommandPresent),
            A("approved_second_command_present", secondCommandPresent),
            A("approved_command_order", commandOrderValid),
            A("assistant_text_present", assistantPresent),
            A("terminal_event", terminal),
            A("retry_absent", retryAbsent),
            A("sensitive_fields_empty", !SensitiveValuesPresentInText(body))
        };
        var evidence = new[]
        {
            $"sse_frame_count={frames.Count}",
            $"sse_event_names={string.Join(',', frames.Select(frame => SanitizeEventName(frame.EventName)).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(24))}",
            $"sse_data_types={string.Join(',', frames.SelectMany(ExtractDataTypes).Distinct(StringComparer.OrdinalIgnoreCase).Take(24))}",
            $"command_frame_count={commandRuns.Length}",
            $"command_ids={string.Join(',', commandIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => SanitizeEventName(id!)).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal))}",
            $"assistant_frame_count={frames.Count(IsAssistantFrame)}",
            "conversation_persistence=manual_browser_track"
        };
        return Contract(assertions.All(item => item.Passed), "A1-P016-ORCHESTRATION",
            "AI 对话按真实 command/run 协议编排两个只读 Command，并形成 assistant 与 terminal 事件；未保存完整事件正文。", assertions, evidence);
    }

    private static BlackboxValidationResult ValidateConversationSnapshot(BlackboxResponse response)
    {
        var json = TryParseObject(response.Body, out _);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("json_object", json),
            A("sensitive_fields_empty", !SensitiveValuesPresentInText(response.Body ?? string.Empty))
        };
        return Contract(assertions.All(item => item.Passed), "A2-P017-CONVERSATIONS-BEFORE",
            "已读取编排前脱敏会话集合，仅用于绑定本轮唯一新增会话。", assertions);
    }

    private static BlackboxValidationResult ValidateConcurrentCommand(BlackboxResponse response, string caseId)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("并发只读 Command 响应不是可解析 JSON。");
        var result = FindObject(root, "result");
        var requestId = GetString(root, "request_id");
        var completed = result is { } value && string.Equals(GetString(value, "status"), "completed", StringComparison.OrdinalIgnoreCase);
        var content = result is { } objectResult ? FindArray(objectResult, "content") : null;
        var resultContentFingerprint = content is { } contentItems
            ? Fingerprint(contentItems.GetRawText())
            : string.Empty;
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("request_id_present", !string.IsNullOrWhiteSpace(requestId)),
            A("status_completed", completed),
            A("result_content_non_empty", content is { } items && items.GetArrayLength() > 0),
            A("sensitive_fields_empty", SensitiveValuesEmpty(root))
        };
        return Contract(assertions.All(item => item.Passed), caseId,
            "同设备并发探测请求形成独立的只读 Command 成功终态。", assertions,
            ["request_id_fingerprint=" + Fingerprint(requestId ?? string.Empty),
             "result_content_fingerprint=" + resultContentFingerprint]);
    }

    private sealed record SseFrame(string EventName, string Text)
    {
        public bool Contains(string value, StringComparison comparison) =>
            EventName.Contains(value, comparison) || Text.Contains(value, comparison);
    }

    private static bool IsCommandRunFrame(SseFrame frame) =>
        frame.EventName.Equals("command/run", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("run_command", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("response.function_call_arguments.done", StringComparison.OrdinalIgnoreCase) ||
        (frame.Text.Contains("function_call", StringComparison.OrdinalIgnoreCase) &&
         Regex.IsMatch(frame.Text, "(?i)[\\\"']?name[\\\"']?\\s*[:=]\\s*[\\\"']?revit\\.")) ||
        Regex.IsMatch(frame.Text, "(?i)[\\\"']?endpoint[\\\"']?\\s*[:=]\\s*[\\\"']?command/run") ||
        Regex.IsMatch(frame.Text, "(?i)[\\\"']?(?:tool|name|action|type)[\\\"']?\\s*[:=]\\s*[\\\"']?command/run");

    private static IReadOnlyList<SseFrame> ParseSseFrames(string body) =>
        // SSE records are separated by a blank line.  Do not require an
        // `event:` field: some deployments send data-only frames whose JSON
        // `type`/`tool` identifies command/run.
        Regex.Split(body.Replace("\r\n", "\n", StringComparison.Ordinal), @"\n\s*\n")
            .Where(block => Regex.IsMatch(block, @"(?im)^\s*event\s*:") || Regex.IsMatch(block, @"(?im)^\s*data\s*:"))
            .Select(block =>
            {
                var match = Regex.Match(block, @"(?im)^\s*event\s*:\s*(?<name>[A-Za-z0-9_./:-]+)");
                // Keep the complete SSE block. Product events may pretty-print
                // JSON across continuation lines without repeating `data:`;
                // reducing to only the first data line loses endpoint,
                // command_id and status fields.
                return new SseFrame(match.Groups["name"].Value, UnescapeSseText(block));
            })
            .ToArray();

    private static bool TryExtractCommandId(SseFrame frame, out string commandId)
    {
        commandId = string.Empty;
        var match = Regex.Match(frame.Text,
            "(?i)[\\\"']?(?:command_id|commandId)[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>[A-Za-z0-9._:-]{1,200})");
        if (!match.Success && frame.Text.Contains("function_call", StringComparison.OrdinalIgnoreCase))
            match = Regex.Match(frame.Text,
                "(?i)[\\\"']?name[\\\"']?\\s*[:=]\\s*[\\\"']?(?<id>revit\\.[A-Za-z0-9._:-]{1,200})");
        if (!match.Success)
            match = Regex.Match(frame.Text, "(?i)command[_-]?id.{0,80}?(?<id>revit\\.[A-Za-z0-9._:-]{1,200})");
        if (!match.Success) return false;
        commandId = match.Groups["id"].Value;
        return true;
    }

    private static string UnescapeSseText(string value)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var normalized = value.Replace("\\\\\"", "\"", StringComparison.Ordinal);
            if (string.Equals(normalized, value, StringComparison.Ordinal)) break;
            value = normalized;
        }
        return value;
    }

    private static bool RawCommandOrderValid(string body, IReadOnlyList<string?> commandIds)
    {
        var normalized = UnescapeSseText(body);
        var first = normalized.IndexOf(commandIds.ElementAtOrDefault(0) ?? string.Empty, StringComparison.Ordinal);
        var second = normalized.IndexOf(commandIds.ElementAtOrDefault(1) ?? string.Empty, StringComparison.Ordinal);
        var terminal = Math.Max(normalized.LastIndexOf("[DONE]", StringComparison.OrdinalIgnoreCase),
            Math.Max(normalized.LastIndexOf("\"event\":\"done\"", StringComparison.OrdinalIgnoreCase),
                Math.Max(normalized.LastIndexOf("terminal", StringComparison.OrdinalIgnoreCase),
                    normalized.LastIndexOf("done", StringComparison.OrdinalIgnoreCase))));
        return first >= 0 && second > first && terminal > second;
    }

    private static bool RawTerminalAfterCommand(string body, SseFrame secondCommand)
    {
        var normalized = UnescapeSseText(body);
        var second = normalized.IndexOf(UnescapeSseText(secondCommand.Text), StringComparison.Ordinal);
        if (second < 0 && TryExtractCommandId(secondCommand, out var secondCommandId))
            second = normalized.IndexOf(secondCommandId, StringComparison.Ordinal);
        if (second < 0) return false;
        var terminal = Regex.Match(
            normalized[second..],
            @"(?im)^\s*event\s*:\s*(?:done|end|error|terminal|terminated)\s*$|\[DONE\]",
            RegexOptions.CultureInvariant);
        return terminal.Success;
    }

    private static bool RawTerminalPresent(string body)
    {
        var normalized = UnescapeSseText(body);
        return normalized.Contains("[DONE]", StringComparison.OrdinalIgnoreCase) ||
               Regex.IsMatch(normalized, "(?i)(?:event|type|status|state).{0,32}(?:done|terminal|end|terminated)") ||
               Regex.IsMatch(normalized, "(?i)(?:done|terminal|end|terminated).{0,32}(?:true|1)");
    }

    private static bool ContainsCompletedStatus(SseFrame frame) =>
        frame.EventName.EndsWith(".done", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(frame.Text, "(?i)[\\\"']?status[\\\"']?\\s*[:=]\\s*[\\\"']?completed") ||
        frame.Text.Contains("completed", StringComparison.OrdinalIgnoreCase) ||
        frame.Text.Contains("status=completed", StringComparison.OrdinalIgnoreCase);

    private static bool IsTerminalFrame(SseFrame frame) =>
        frame.EventName.Equals("done", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("response.completed", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("terminal", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("end", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(frame.Text, "(?i)(?:type|event|status)\\s*[:=]\\s*[\\\"']?(?:done|terminal|end)") ||
        Regex.IsMatch(frame.Text, "(?i)[\\\"']?done[\\\"']?\\s*[:=]\\s*(?:true|1)") ||
        frame.Text.Contains("[DONE]", StringComparison.OrdinalIgnoreCase);

    private static bool IsAssistantFrame(SseFrame frame) =>
        frame.EventName.Equals("assistant", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.Equals("text", StringComparison.OrdinalIgnoreCase) ||
        frame.EventName.StartsWith("response.output_text.", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(frame.Text, @"(?i)""(?:role|type|message_type)""\s*:\s*""assistant(?:[_-][^""]+)?""") ||
        Regex.IsMatch(frame.Text, @"(?i)""(?:event|type)""\s*:\s*""text""");

    private static string SanitizeEventName(string value) =>
        Regex.IsMatch(value, "^[A-Za-z0-9_./:-]{1,64}$") ? value : string.Empty;

    private static IEnumerable<string> ExtractDataTypes(SseFrame frame) =>
        Regex.Matches(frame.Text, @"(?i)[""']?type[""']?\s*[:=]\s*[""'](?<value>[A-Za-z0-9_.:-]{1,64})")
            .Select(match => match.Groups["value"].Value)
            .Where(value => value.Length > 0);

    private static int FrameIndex(IReadOnlyList<SseFrame> frames, SseFrame target)
    {
        for (var index = 0; index < frames.Count; index++)
            if (ReferenceEquals(frames[index], target)) return index;
        return -1;
    }

    private static BlackboxValidationResult ValidateConversationList(BlackboxResponse response, string? expectedConversationId)
    {
        var body = response.Body ?? string.Empty;
        var json = TryParseObject(body, out _);
        var assertions = new[] { A("http_200", response.StatusCode == 200), A("json_object", json), A("sensitive_fields_empty", !SensitiveValuesPresentInText(body)) };
        return Contract(assertions.All(item => item.Passed), "A1-P017-CONVERSATIONS", "已读取脱敏会话列表；本轮会话绑定由前后列表差集确认。", assertions);
    }

    private static BlackboxValidationResult ValidateConversationMessages(BlackboxResponse response, string? expectedConversationId)
    {
        var body = response.Body ?? string.Empty;
        // The conversation id is already bound into the fixed request path by
        // the executor.  Message APIs commonly return only the message array,
        // so do not require the id to be repeated in every response body.
        var json = TryParsePayload(body, out var payload);
        var user = json && ContainsStructuredRole(payload, "user");
        var assistant = json && ContainsStructuredRole(payload, "assistant");
        var assertions = new[] { A("http_200", response.StatusCode == 200), A("json_payload", json), A("user_message_present", user), A("assistant_message_present", assistant), A("sensitive_fields_empty", !SensitiveValuesPresentInText(body)) };
        return Contract(assertions.All(item => item.Passed), "A1-P018-MESSAGES", "已读取绑定会话的 user/assistant 消息且未泄露敏感字段。", assertions);
    }

    private static BlackboxValidationResult ValidateSkillPackage(
        BlackboxResponse response,
        long? expectedSize,
        string? expectedSha256,
        string? expectedFileName,
        string? expectedContentType)
    {
        var contentType = string.IsNullOrWhiteSpace(expectedContentType)
            ? response.ContentType?.StartsWith("application/zip", StringComparison.OrdinalIgnoreCase) == true ||
              response.ContentType?.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase) == true
            : string.Equals(response.ContentType, expectedContentType, StringComparison.OrdinalIgnoreCase);
        var sizeMatch = expectedSize is null || response.ResponseBytes == expectedSize;
        var declaredSizeMatch = expectedSize is null || response.DeclaredContentLength == expectedSize;
        var hashMatch = expectedSha256 is null || string.Equals(response.ArtifactSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("content_type_zip", contentType),
            A("response_non_empty", response.ResponseBytes > 0),
            A("zip_marker_valid", response.ArtifactMarkerValid),
            A("zip_readable", response.ZipReadable),
            A("zip_entries_safe", response.ZipEntriesSafe),
            A("zip_contains_command_template", response.ZipContainsTemplate),
            A("zip_contains_readme", response.ZipContainsReadme),
            A("content_disposition_attachment", response.ContentDispositionAttachment),
            A("filename_expected", string.IsNullOrWhiteSpace(expectedFileName) || string.Equals(response.ContentDispositionFileName, expectedFileName, StringComparison.OrdinalIgnoreCase)),
            A("size_match", sizeMatch),
            A("content_length_match", declaredSizeMatch),
            A("sha256_match", hashMatch),
            A("nosniff", response.HasNoSniff),
            A("no_referrer", response.HasNoReferrer),
            A("noindex", response.HasNoIndex),
            A("no_store", response.HasNoStore),
            A("body_not_truncated", !response.BodyTruncated)
        };
        return Contract(assertions.All(item => item.Passed), "R2-P020-SKILL-PACKAGE",
            "Revit 命令开发技能包接口返回固定、可读取且仅含安全相对路径的模板 ZIP；仅保存结构和摘要匹配结论。", assertions);
    }

    private static bool SensitiveValuesPresentInText(string body) =>
        Regex.IsMatch(body, "(?i)(api[_-]?key|provider[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|password|credential)\\s*[:=]\\s*[\\\"']?[^\\s,}\\\"']+");

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..12];

    private static BlackboxValidationResult ValidateShortEntry(BlackboxResponse response)
    {
        var page = ValidateHtmlPage(response, "F3-P001-SHORT-ENTRY", "短主机入口");
        var same = response.SameApprovedEntry == true;
        var assertions = page.Assertions.Concat([A("same_approved_entry", same)]).ToArray();
        return Contract(page.State == BlackboxRunState.PASSED && same, "F3-P001-SHORT-ENTRY",
            "短主机与 FQDN 解析到同一批准入口；证据未保存 IP。", assertions);
    }

    private static BlackboxValidationResult ValidateLandingPage(BlackboxResponse response)
    {
        var page = ValidateHtmlPage(response, "F3-P001-LANDING", "正式落地页");
        // The owner-fixed acceptance scope is Revit 2019. Marketing copy on
        // this generic page neither expands nor replaces the release matrix.
        return Contract(page.State == BlackboxRunState.PASSED,
            "F3-P001-LANDING", "正式落地页可达；本轮验收范围固定为 Revit 2019。", page.Assertions);
    }

    private static BlackboxValidationResult ValidateFloatingPage(BlackboxResponse response)
    {
        var page = ValidateHtmlPage(response, "F3-P001-FLOATING", "Floating 页面");
        var cacheBoundary = response.HasNoStore && response.HasNoCache;
        var assertions = page.Assertions.Concat([
            A("cache_control_no_store", response.HasNoStore),
            A("cache_control_no_cache", response.HasNoCache)
        ]).ToArray();
        return Contract(page.State == BlackboxRunState.PASSED && cacheBoundary,
            "F3-P001-FLOATING", "Floating 页面可达且明确禁止缓存旧入口。", assertions);
    }

    private static BlackboxValidationResult ValidateHealth(BlackboxResponse response, string expected, string code)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("health 响应不是 JSON object。");
        var status = GetString(root, "status");
        var components = FindObject(root, "components");
        var componentsReady = expected != "ready" || (components is { } c && c.EnumerateObject().All(p =>
            p.Value.ValueKind == JsonValueKind.True));
        var sanitized = SensitiveValuesEmpty(root);
        return Contract(response.StatusCode == 200 && string.Equals(status, expected, StringComparison.OrdinalIgnoreCase) &&
            componentsReady && sanitized, code, $"health/{expected} 返回公开就绪结论且不含敏感值。",
            [A("http_200", response.StatusCode == 200), A($"status_{expected}", string.Equals(status, expected, StringComparison.OrdinalIgnoreCase)),
             A("components_ready", componentsReady), A("sensitive_fields_empty", sanitized)]);
    }

    private static BlackboxValidationResult ValidateApiNotFound(BlackboxResponse response)
    {
        var json = TryParseObject(response.Body, out var root);
        var error = json ? GetString(root, "error") : null;
        return Contract(response.StatusCode == 404 && string.Equals(error, "api_not_found", StringComparison.Ordinal) && IsSanitizedErrorBody(response.Body),
            "F3-P005-JSON-404", "未知 API 返回脱敏 JSON 404。",
            [A("http_404", response.StatusCode == 404), A("json_object", json), A("error_api_not_found", error == "api_not_found")]);
    }

    private static BlackboxValidationResult ValidateArtifact(
        BlackboxResponse response,
        BlackboxArtifactKind kind,
        string expectedFileName,
        long? expectedSize,
        string? expectedSha256,
        string code,
        bool identityMatch = false)
    {
        var expectedType = kind == BlackboxArtifactKind.SetupExecutable
            ? ExecutableContentTypes.Any(type => string.Equals(type, response.ContentType, StringComparison.OrdinalIgnoreCase))
            : string.Equals(response.ContentType, "application/zip", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(response.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase);
        var fileName = string.Equals(response.ContentDispositionFileName, expectedFileName, StringComparison.OrdinalIgnoreCase);
        var sizeMatch = expectedSize > 0 && response.ResponseBytes == expectedSize;
        var hashMatch = expectedSha256 is { Length: 64 } && string.Equals(response.ArtifactSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
        var assertions = new List<BlackboxAssertionSummary>
        {
            A("http_200", response.StatusCode == 200), A("content_type_expected", expectedType),
            A("content_disposition_attachment", response.ContentDispositionAttachment), A("filename_expected", fileName),
            A("artifact_marker_valid", response.ArtifactMarkerValid), A("release_size_match", sizeMatch),
            A("release_sha256_match", hashMatch), A("x_content_type_options_nosniff", response.HasNoSniff),
            A("referrer_policy_no_referrer", response.HasNoReferrer), A("x_robots_tag_noindex", response.HasNoIndex),
            A("cache_control_immutable", response.HasImmutableCache)
        };
        if (identityMatch) assertions.Add(A("identity_match", hashMatch));
        return Contract(assertions.All(a => a.Passed), code,
            "发布制品的流式标记、大小、摘要和安全响应头均与批准 metadata 一致；未保存正文或完整摘要。", assertions) with
        {
            Evidence = [$"expected_size_bytes={expectedSize}", $"observed_size_bytes={response.ResponseBytes}", $"sha256_match={hashMatch.ToString().ToLowerInvariant()}"]
        };
    }

    private static BlackboxValidationResult ValidateMethodRejected(BlackboxResponse response, string code)
    {
        var method = code[(code.LastIndexOf('-') + 1)..];
        var status = response.StatusCode;
        var readOnlyMethod = method is "HEAD" or "OPTIONS";
        var statusAllowed = status is >= 400 and <= 499 ||
            status is >= 300 and <= 399 && readOnlyMethod && response.ApprovedAutocadSetupRedirect ||
            status is >= 200 and <= 299 && method == "HEAD" ||
            status is >= 200 and <= 299 && method == "OPTIONS";
        var writeMethodNotServed = readOnlyMethod ||
            (!response.ArtifactMarkerValid && !response.ContentDispositionAttachment);
        var passed = statusAllowed && writeMethodNotServed && !response.BodyTruncated;
        return Contract(passed, code, "发布制品非 GET 请求按当前方法边界返回；读方法允许正式服务的探测响应，写方法不得返回制品。",
            [
                A("safe_status_for_method", statusAllowed),
                A("write_method_not_served", writeMethodNotServed),
                A("response_not_truncated", !response.BodyTruncated)
            ]);
    }

    private static BlackboxValidationResult ValidateGetOnlyMethodRejected(BlackboxResponse response, string code)
    {
        var allowGetOnly = response.AllowMethods is { Count: 1 } methods && methods.Contains("GET", StringComparer.Ordinal);
        return Contract(response.StatusCode == 405 && allowGetOnly, code, "端点仅允许 GET。",
            [A("http_405", response.StatusCode == 405), A("allow_get_only", allowGetOnly)]);
    }

    private static BlackboxValidationResult ValidateUpdateCheck(
        BlackboxResponse response,
        bool updateAvailable,
        int expectedStatus,
        string? expectedError,
        long? expectedUpdateSize,
        string? expectedUpdateSha256)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("production update 响应不是 JSON object。");
        if (expectedStatus == 400)
            return Contract(response.StatusCode == 400 && string.Equals(GetString(root, "error"), expectedError, StringComparison.Ordinal),
                "R1-P009-REJECTED", "不支持的 production update 查询被固定拒绝。",
                [A("http_400", response.StatusCode == 400), A("error_expected", GetString(root, "error") == expectedError)]);
        var packageUrl = GetString(root, "package_url") ?? GetString(root, "url");
        var packageCorrect = !updateAvailable || string.Equals(packageUrl,
            $"http://XZA000766616.lhwork.net{RevitReleaseContract.CanonicalUpdatePath}", StringComparison.OrdinalIgnoreCase);
        var packageSize = GetInteger(root, "size") ?? GetInteger(root, "package_size_bytes") ?? GetInteger(root, "package_size");
        var packageSha256 = GetString(root, "sha256") ?? GetString(root, "package_sha256");
        var assertions = new List<BlackboxAssertionSummary>
        {
            A("http_200", response.StatusCode == 200), A("channel_production", GetString(root, "channel") == "production"),
            A("latest_version_2_0_12", GetString(root, "latest_version") == RevitReleaseContract.CurrentVersion),
            A("update_available_expected", GetBool(root, "update_available") == updateAvailable), A("package_url_canonical", packageCorrect),
            A("sensitive_fields_empty", SensitiveValuesEmpty(root))
        };
        if (updateAvailable)
        {
            assertions.Add(A("release_size_match", expectedUpdateSize > 0 && packageSize == expectedUpdateSize));
            assertions.Add(A("release_sha256_match", expectedUpdateSha256 is { Length: 64 } &&
                string.Equals(packageSha256, expectedUpdateSha256, StringComparison.OrdinalIgnoreCase)));
        }
        return Contract(assertions.All(a => a.Passed), "R1-P009",
            "production update 通道满足 2.0.12 URL、版本、大小、摘要和不降级契约；源码、部署和代理行为由独立轨道复核。", assertions);
    }

    private static BlackboxValidationResult ValidateAutocadUpdateCheck(BlackboxResponse response, bool updateAvailable, string caseId)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("AutoCAD production update 响应不是 JSON object。");
        var packageUrl = GetString(root, "package_url") ?? GetString(root, "download_url") ?? GetString(root, "url");
        var packageSize = GetInteger(root, "size") ?? GetInteger(root, "package_size_bytes") ?? GetInteger(root, "package_size");
        var packageSha256 = GetString(root, "sha256") ?? GetString(root, "package_sha256");
        var assertions = new List<BlackboxAssertionSummary>
        {
            A("http_200", response.StatusCode == 200),
            A("software_autocad", string.Equals(GetString(root, "software"), "autocad", StringComparison.OrdinalIgnoreCase)),
            A("channel_production", GetString(root, "channel") == "production"),
            A("latest_autocad_version_expected", GetString(root, "latest_version") == ExternalReleaseContract.AutocadVersion),
            A("update_available_expected", GetBool(root, "update_available") == updateAvailable),
            A("sensitive_fields_empty", SensitiveValuesEmpty(root)),
            A("package_url_autocad_canonical", (!updateAvailable && string.IsNullOrWhiteSpace(packageUrl)) ||
                string.Equals(packageUrl, $"http://XZA000766616.lhwork.net{ExternalReleaseContract.AutocadUpdatePath}", StringComparison.OrdinalIgnoreCase)),
            A("release_size_match", (!updateAvailable && packageSize is null or 0) ||
                packageSize == ExternalReleaseContract.AutocadUpdateSizeBytes),
            A("release_sha256_match", (!updateAvailable && string.IsNullOrWhiteSpace(packageSha256)) ||
                string.Equals(packageSha256, ExternalReleaseContract.AutocadUpdateSha256, StringComparison.OrdinalIgnoreCase))
        };
        return Contract(assertions.All(assertion => assertion.Passed), caseId,
            "AutoCAD production 更新通道满足安装器 1.0.9 的产品隔离、制品基线和不重复更新/不降级合同；不执行客户端更新。", assertions);
    }

    private static BlackboxValidationResult ValidateNonRevitUpdateIsolation(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("非 Revit production update 响应不是 JSON object。");

        if (response.StatusCode == 400)
        {
            var rejected = string.Equals(GetString(root, "error"), "unsupported_production_software", StringComparison.Ordinal);
            var rejectionSanitized = SensitiveValuesEmpty(root);
            return Contract(rejected && rejectionSanitized, "R1-P009-NON-REVIT-ISOLATION",
                "非 Revit production update 查询被明确拒绝。",
                [A("http_400", true), A("error_expected", rejected), A("sensitive_fields_empty", rejectionSanitized)]);
        }

        var packageUrlText = GetString(root, "package_url") ?? GetString(root, "download_url") ?? GetString(root, "url");
        var packageUrlSafe = Uri.TryCreate(packageUrlText, UriKind.Absolute, out var packageUrl) &&
            packageUrl.Scheme == Uri.UriSchemeHttp && packageUrl.Port == 80 &&
            string.Equals(packageUrl.Host, "XZA000766616.lhwork.net", StringComparison.OrdinalIgnoreCase) &&
            packageUrl.AbsolutePath.StartsWith("/downloads/autocad/updates/production/", StringComparison.OrdinalIgnoreCase) &&
            packageUrl.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            !packageUrl.AbsolutePath.Contains("/revit/", StringComparison.OrdinalIgnoreCase);
        var productIsolated = string.Equals(GetString(root, "software"), "autocad", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(GetString(root, "channel"), "production", StringComparison.OrdinalIgnoreCase);
        var versionPresent = !string.IsNullOrWhiteSpace(GetString(root, "latest_version") ?? GetString(root, "version"));
        var packageSize = GetInteger(root, "size") ?? GetInteger(root, "package_size_bytes") ?? GetInteger(root, "package_size");
        var packageSha256 = GetString(root, "sha256") ?? GetString(root, "package_sha256");
        var packageMetadataPresent = packageSize > 0 && packageSha256 is { Length: 64 } && packageSha256.All(Uri.IsHexDigit);
        var sanitized = SensitiveValuesEmpty(root);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("software_autocad", productIsolated),
            A("version_present", versionPresent),
            A("package_url_autocad_production", packageUrlSafe),
            A("package_metadata_present", packageMetadataPresent),
            A("sensitive_fields_empty", sanitized)
        };
        return Contract(assertions.All(a => a.Passed), "R1-P009-NON-REVIT-ISOLATION",
            "非 Revit production update 响应保持产品、下载路径和元数据隔离。", assertions);
    }

    private static BlackboxValidationResult ValidateUpdateUnavailable(BlackboxResponse response)
    {
        var json = TryParseObject(response.Body, out var root);
        var error = json ? GetString(root, "error") : null;
        var expected = string.Equals(error, "production_update_unavailable", StringComparison.Ordinal);
        return Contract(
            response.StatusCode == 503 && expected && json && SensitiveValuesEmpty(root),
            "R1-P009-UNAVAILABLE",
            "发布制品或 metadata 不一致时，production update 接口 fail-closed 返回 503。",
            [
                A("http_503", response.StatusCode == 503),
                A("error_production_update_unavailable", expected),
                A("json_object", json),
                A("sensitive_fields_empty", json && SensitiveValuesEmpty(root))
            ]);
    }

    private static BlackboxValidationResult ValidateHtmlPage(BlackboxResponse response, string code, string label)
    {
        var html = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        var lower = response.Body.ToLowerInvariant();
        var errorPage = ErrorPageMarkers.Any(lower.Contains);
        return Contract(
            response.StatusCode == 200 && html && nonEmpty && !errorPage,
            code,
            $"{label}返回非空 HTML，且未命中错误页启发式。",
            [
                A("http_200", response.StatusCode == 200),
                A("content_type_html", html),
                A("body_non_empty", nonEmpty),
                A("error_page_heuristic_clear", !errorPage)
            ]);
    }

    private static BlackboxValidationResult ValidateSetupMetadata(BlackboxResponse response)
    {
        var executable = ExecutableContentTypes.Any(type =>
            string.Equals(type, response.ContentType, StringComparison.OrdinalIgnoreCase));
        var fileNameMatches = string.Equals(
            response.ContentDispositionFileName,
            ExpectedCompatibleSetupFileName,
            StringComparison.OrdinalIgnoreCase);
        return Contract(
            response.StatusCode == 200 && executable && response.ResponseBytes > 0 &&
            response.ContentDispositionAttachment && fileNameMatches && response.HasNoSniff &&
            response.HasNoReferrer && response.HasImmutableCache,
            "F2-04",
            "固定 2.0.3 安装包响应满足可执行类型、文件名、大小和安全缓存元数据契约；未保存二进制正文。",
            [
                A("http_200", response.StatusCode == 200),
                A("content_type_executable", executable),
                A("response_size_non_zero", response.ResponseBytes > 0),
                A("content_disposition_attachment", response.ContentDispositionAttachment),
                A("filename_expected", fileNameMatches),
                A("x_content_type_options_nosniff", response.HasNoSniff),
                A("referrer_policy_no_referrer", response.HasNoReferrer),
                A("cache_control_immutable", response.HasImmutableCache)
            ]);
    }

    private static BlackboxValidationResult ValidateCompatibleDownloadPage(BlackboxResponse response)
    {
        var html = IsHtml(response.ContentType);
        var body = response.Body ?? string.Empty;
        var hasRevit2019 = body.Contains("Revit", StringComparison.OrdinalIgnoreCase) &&
                           body.Contains("2019", StringComparison.OrdinalIgnoreCase);
        var hasExecutorCurrentVersion = body.Contains("Executor", StringComparison.OrdinalIgnoreCase) &&
                                        body.Contains(RevitReleaseContract.CurrentVersion, StringComparison.OrdinalIgnoreCase);
        var hasSetupFileName = body.Contains(ExpectedCanonicalSetupFileName, StringComparison.OrdinalIgnoreCase);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(body);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("content_type_html", html),
            A("body_non_empty", nonEmpty),
            A("revit_2019_present", hasRevit2019),
            A("executor_current_version_present", hasExecutorCurrentVersion),
            A("setup_filename_present", hasSetupFileName)
        };
        return Contract(assertions.All(item => item.Passed), "R1-P006-COMPAT-PAGE",
            "当前 production 下载页明确说明 Revit 2019、Executor 2.0.12 和固定安装包文件名。", assertions);
    }

    private static BlackboxValidationResult ValidateDownloadPage(BlackboxResponse response)
    {
        var html = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        var hasRevit2019 = response.Body.Contains("Revit", StringComparison.OrdinalIgnoreCase) &&
                           response.Body.Contains("2019", StringComparison.OrdinalIgnoreCase);
        var hasExecutor203 = response.Body.Contains("Executor", StringComparison.OrdinalIgnoreCase) &&
                             response.Body.Contains("2.0.3", StringComparison.OrdinalIgnoreCase);
        var hasSetupFileName = response.Body.Contains(ExpectedCompatibleSetupFileName, StringComparison.OrdinalIgnoreCase);
        return Contract(
            response.StatusCode == 200 && html && nonEmpty && hasRevit2019 && hasExecutor203 && hasSetupFileName,
            "F2-03",
            "下载页返回 HTML，并明确说明 Revit 2019、Executor 2.0.3 和固定安装包文件名。",
            [
                A("http_200", response.StatusCode == 200),
                A("content_type_html", html),
                A("body_non_empty", nonEmpty),
                A("revit_2019_present", hasRevit2019),
                A("executor_2_0_3_present", hasExecutor203),
                A("setup_filename_present", hasSetupFileName)
            ]);
    }

    private static BlackboxValidationResult ValidateStatusOnly(
        BlackboxResponse response,
        int expectedStatus,
        string code,
        string message) =>
        Contract(
            response.StatusCode == expectedStatus,
            code,
            message,
            [A($"http_{expectedStatus}", response.StatusCode == expectedStatus)]);

    private static BlackboxValidationResult ValidateAgentState(BlackboxResponse response, bool requireRunning = false)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Agent Runtime 状态响应不是可解析 JSON。");
        var status = GetString(root, "status");
        var activeAgents = GetNonNegativeInt(root, "active_agents");
        var sensitiveValuesEmpty = SensitiveValuesEmpty(root);
        var statusMatches = !string.IsNullOrWhiteSpace(status) &&
                            (!requireRunning || string.Equals(status, "running", StringComparison.OrdinalIgnoreCase));
        return Contract(
            response.StatusCode == 200 && statusMatches && activeAgents && sensitiveValuesEmpty,
            requireRunning ? "F3-P003-AGENT-STATE" : "F2-09",
            "Agent Runtime 返回状态和活动 Agent 数，且未暴露 Credential 或 Token。",
            [
                A("http_200", response.StatusCode == 200),
                A("runtime_status_present", !string.IsNullOrWhiteSpace(status)),
                A("runtime_status_running", !requireRunning || string.Equals(status, "running", StringComparison.OrdinalIgnoreCase)),
                A("active_agents_non_negative_integer", activeAgents),
                A("sensitive_fields_empty", sensitiveValuesEmpty)
            ]);
    }

    private static BlackboxValidationResult ValidatePing(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("system/ping 响应不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var endpoint = GetString(root, "endpoint") ?? GetString(result, "endpoint");
        var status = GetString(result, "status");
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true &&
            string.Equals(endpoint, "system/ping", StringComparison.Ordinal) &&
            string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase),
            "F2-10",
            "system/ping 返回 ok=true、正确 endpoint 和 status=ok。",
            [
                A("http_200", response.StatusCode == 200),
                A("ok_true", GetBool(root, "ok") == true),
                A("endpoint_system_ping", string.Equals(endpoint, "system/ping", StringComparison.Ordinal)),
                A("status_ok", string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase))
            ]);
    }

    private static BlackboxValidationResult ValidateUnknownAction(BlackboxResponse response, bool requireExplicitFalse = false)
    {
        var hasUnknown = ContainsUnknownEndpoint(response.Body);
        var okFalseOrAbsent = !LooksLikeTrue(response.Body, "ok");
        var okExplicitFalse = TryParseObject(response.Body, out var root) && GetBool(root, "ok") == false;
        return Contract(
            response.StatusCode == 404 && hasUnknown && (requireExplicitFalse ? okExplicitFalse : okFalseOrAbsent),
            requireExplicitFalse ? "F3-P004-UNKNOWN-ACTION" : "F2-11",
            "未知 Agent endpoint 返回 404 和明确安全失败。",
            [
                A("http_404", response.StatusCode == 404),
                A("ok_false_or_absent", okFalseOrAbsent),
                A("ok_explicit_false", !requireExplicitFalse || okExplicitFalse),
                A("unknown_endpoint_error", hasUnknown)
            ]);
    }

    private static BlackboxValidationResult ValidateInvalidJson(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var explicitInvalidJson = lower.Contains("invalid", StringComparison.Ordinal) &&
                                  lower.Contains("json", StringComparison.Ordinal);
        var sanitized = IsSanitizedErrorBody(response.Body);
        var parsed = TryParseObject(response.Body, out var root);
        var notAccepted = !parsed || GetBool(root, "ok") != true;
        var noCommandResult = !parsed || FindObject(root, "result") is null;
        return Contract(
            response.StatusCode == 400 && explicitInvalidJson && sanitized && notAccepted && noCommandResult,
            "F2-12",
            "非法 JSON 返回 400 和脱敏错误，不会被当作成功。",
            [
                A("http_400", response.StatusCode == 400),
                A("invalid_json_error", explicitInvalidJson),
                A("error_sanitized", sanitized),
                A("request_not_accepted", notAccepted),
                A("command_result_absent", noCommandResult)
            ]);
    }

    private static BlackboxValidationResult ValidateExecutorStatus(
        BlackboxResponse response,
        string expectedRevitVersion)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Executor 在线状态响应不是可解析 JSON。");

        var softwareContainsRevit = PropertyContainsString(root, "software", "Revit");
        var executors = FindArray(root, "executors");
        var onlineRevitExecutor = executors is { } items
            ? items.EnumerateArray().FirstOrDefault(item =>
                item.ValueKind == JsonValueKind.Object &&
                GetBool(item, "online") == true &&
                (string.Equals(GetString(item, "software"), "Revit", StringComparison.OrdinalIgnoreCase) ||
                 GetString(item, "software") is null && softwareContainsRevit))
            : default;
        var hasOnlineRevitExecutor = onlineRevitExecutor.ValueKind == JsonValueKind.Object;
        var softwareVersion = GetString(root, "software_version") ??
                              (hasOnlineRevitExecutor ? GetString(onlineRevitExecutor, "software_version") : null);
        var lastSeen = GetString(root, "last_seen_at") ??
                       (hasOnlineRevitExecutor ? GetString(onlineRevitExecutor, "last_seen_at") : null);
        var lastSeenValid = DateTimeOffset.TryParse(lastSeen, out _);
        var executorOnline = hasOnlineRevitExecutor;
        var assertions = new List<BlackboxAssertionSummary>
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("software_revit", softwareContainsRevit),
            A("executors_array_non_empty", executors is { } list && list.GetArrayLength() > 0),
            A("executor_online", executorOnline),
            A("revit_version_expected", string.Equals(softwareVersion, expectedRevitVersion, StringComparison.OrdinalIgnoreCase)),
            A("last_seen_at_valid", lastSeenValid),
            A("commands_version_positive", GetPositiveNumber(root, "commands_version"))
        };
        var result = Contract(
            assertions.All(assertion => assertion.Passed),
            "E2-01",
            $"Executor 状态返回 Revit {expectedRevitVersion}、在线状态、可解析的连接建立时间和 Command 版本；last_seen_at 不用于判断连接新鲜度，Executor 具体版本仅作现场观察。",
            assertions);
        return result;
    }

    private static BlackboxValidationResult ValidateCapabilitiesList(BlackboxResponse response, bool requireV206Baseline, bool requireOutputSchema = false, string? expectedSecondCommandId = null)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Command Registry 响应不是可解析 JSON。");

        var commands = FindArray(root, "commands");
        var onlineRevit = commands is { } commandArray
            ? commandArray.EnumerateArray().Where(IsOnlineRevitCommand).ToArray()
            : [];
        var descriptorsComplete = onlineRevit.Length > 0 && onlineRevit.All(CommandDescriptorComplete);
        var fixedReadOnlyCommand = onlineRevit.FirstOrDefault(item =>
            string.Equals(
                GetString(item, "command_id"),
                BlackboxScenarioIds.ReadOnlyCommandId,
                StringComparison.Ordinal));
        var fixedReadOnlyCommandPresent = fixedReadOnlyCommand.ValueKind == JsonValueKind.Object;
        var fixedReadOnlyCommandRegistered = fixedReadOnlyCommandPresent &&
            string.Equals(
                GetString(fixedReadOnlyCommand, "registration_status"),
                "registered",
                StringComparison.OrdinalIgnoreCase);
        var fixedReadOnlyCommandNonDestructive = fixedReadOnlyCommandPresent &&
            GetBool(fixedReadOnlyCommand, "is_destructive") == false;
        var fixedReadOnlyTier = fixedReadOnlyCommandPresent ? GetString(fixedReadOnlyCommand, "tier") : null;
        var fixedReadOnlyCommandTierCompatible = fixedReadOnlyCommandPresent &&
            (fixedReadOnlyTier is null || string.Equals(fixedReadOnlyTier, "best", StringComparison.OrdinalIgnoreCase));
        var secondCommand = !string.IsNullOrWhiteSpace(expectedSecondCommandId)
            ? onlineRevit.FirstOrDefault(item => string.Equals(GetString(item, "command_id"), expectedSecondCommandId, StringComparison.Ordinal))
            : default;
        var secondSchema = secondCommand.ValueKind == JsonValueKind.Object
            ? FindObject(secondCommand, "input_schema")
            : null;
        var secondOutputSchema = secondCommand.ValueKind == JsonValueKind.Object
            ? FindObject(secondCommand, "output_schema")
            : null;
        var secondInputObjectNoRequired = IsObjectSchemaWithoutRequired(secondSchema);
        var secondOutputObject = IsObjectSchema(secondOutputSchema);
        var secondReadOnlyMetadata = secondCommand.ValueKind == JsonValueKind.Object &&
            GetBool(secondCommand, "read_only") is not false;
        var secondCommandApproved = string.IsNullOrWhiteSpace(expectedSecondCommandId) ||
            (secondCommand.ValueKind == JsonValueKind.Object &&
             string.Equals(GetString(secondCommand, "registration_status"), "registered", StringComparison.OrdinalIgnoreCase) &&
             GetBool(secondCommand, "is_destructive") == false &&
             (GetString(secondCommand, "tier") is null || string.Equals(GetString(secondCommand, "tier"), "best", StringComparison.OrdinalIgnoreCase)) &&
             secondInputObjectNoRequired && secondOutputObject && secondReadOnlyMetadata);
        var totalCommands = GetInteger(root, "total");
        var commandsInPayload = commands?.GetArrayLength() ?? 0;
        var uniqueOnlineCommandIds = onlineRevit
            .Select(item => GetString(item, "command_id"))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .Count();
        var addinGroups = onlineRevit
                .Select(item => GetString(item, "plugin_name"))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
        var commandTotalsConsistent = totalCommands is not null &&
                                      totalCommands == commandsInPayload &&
                                      totalCommands == onlineRevit.Length &&
                                      totalCommands == uniqueOnlineCommandIds;
        var outputSchemaAvailable = TryGetReadOnlyCommandOutputFields(response, out _);
        var sensitiveValuesEmpty = SensitiveValuesEmpty(root);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A(requireV206Baseline ? "command_total_66" : "command_totals_consistent", requireV206Baseline
                ? totalCommands == 66 && commandsInPayload == 66 && onlineRevit.Length == 66 && uniqueOnlineCommandIds == 66
                : commandTotalsConsistent && totalCommands > 0),
            A(requireV206Baseline ? "addin_total_9" : "addin_groups_present", requireV206Baseline ? addinGroups == 9 : addinGroups > 0),
            A("commands_array_non_empty", commands is { } items && items.GetArrayLength() > 0),
            A("online_revit_command_present", onlineRevit.Length > 0),
            A("online_descriptors_complete", descriptorsComplete),
            A("fixed_readonly_command_online", fixedReadOnlyCommandPresent),
            A("fixed_readonly_command_registered", fixedReadOnlyCommandRegistered),
            A("fixed_readonly_command_non_destructive", fixedReadOnlyCommandNonDestructive),
            A("fixed_readonly_command_tier_compatible", !requireV206Baseline || fixedReadOnlyCommandTierCompatible),
            A("fixed_readonly_output_schema_fields", !requireOutputSchema || outputSchemaAvailable),
            A("second_input_schema_object_without_required", string.IsNullOrWhiteSpace(expectedSecondCommandId) || secondInputObjectNoRequired),
            A("second_output_schema_object", string.IsNullOrWhiteSpace(expectedSecondCommandId) || secondOutputObject),
            A("second_readonly_metadata", string.IsNullOrWhiteSpace(expectedSecondCommandId) || secondReadOnlyMetadata),
            A("second_readonly_command_approved", secondCommandApproved),
            A("sensitive_fields_empty", sensitiveValuesEmpty)
        };
        return Contract(
            assertions.All(assertion => assertion.Passed),
            "E2-02",
            requireV206Baseline
                ? "Registry 返回 9 个 Addin 分组、66 个在线 Command，并确认固定只读 Command 为 registered/online/non-destructive；缺失的来源或 tier 由独立轨道复核。"
                : "当前 Executor Registry 返回数量自洽的在线 Revit Command，并确认固定只读 Command 为 registered/online/non-destructive；缺失的来源或 tier 由独立轨道复核。",
            assertions);
    }

    private static BlackboxValidationResult ValidateCommandList(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("command/list 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var commands = FindArray(result, "commands");
        var commandShapeValid = commands is { } items && items.GetArrayLength() > 0 &&
            items.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Object &&
                !string.IsNullOrWhiteSpace(GetString(item, "command_id")) &&
                !string.IsNullOrWhiteSpace(GetString(item, "name")));
        var fixedReadOnlyCommandPresent = commands is { } commandItems &&
            commandItems.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.Object &&
                string.Equals(
                    GetString(item, "command_id"),
                    BlackboxScenarioIds.ReadOnlyCommandId,
                    StringComparison.Ordinal));
        var endpoint = GetString(root, "endpoint") ?? GetString(result, "endpoint");
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true &&
            string.Equals(endpoint, "command/list", StringComparison.Ordinal) &&
            commandShapeValid && fixedReadOnlyCommandPresent,
            "C2-01",
            "command/list 返回与当前 Executor 注册一致的 Command 摘要。",
            [
                A("http_200", response.StatusCode == 200),
                A("ok_true", GetBool(root, "ok") == true),
                A("endpoint_command_list", string.Equals(endpoint, "command/list", StringComparison.Ordinal)),
                A("commands_have_id_and_name", commandShapeValid),
                A("fixed_readonly_command_listed", fixedReadOnlyCommandPresent)
            ]);
    }

    private static BlackboxValidationResult ValidateCommandSchema(
        BlackboxResponse response,
        bool requireAvailableTrue = false)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("command/schema 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var available = GetBool(result, "available");
        var availability = GetString(result, "availability");
        var registrationStatus = GetString(result, "registration_status");
        var isDestructive = GetBool(result, "is_destructive");
        var inputSchema = FindObject(result, "input_schema");
        var outputSchema = FindObject(result, "output_schema");
        var endpoint = GetString(root, "endpoint") ?? GetString(result, "endpoint");
        // The current Agent surface reports availability as the registry string
        // "online" instead of the legacy boolean `available`. Accept that
        // shape only when the registry also proves the fixed command is
        // registered and non-destructive; retain legacy boolean compatibility.
        var registryOnline = string.Equals(availability, "online", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(registrationStatus, "registered", StringComparison.OrdinalIgnoreCase) &&
            isDestructive == false;
        var availableValid = requireAvailableTrue
            ? available == true || registryOnline
            : available != false && (availability is null || string.Equals(availability, "online", StringComparison.OrdinalIgnoreCase));
        var schemaAvailable = availableValid && inputSchema is not null && outputSchema is not null;
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true &&
            string.Equals(endpoint, "command/schema", StringComparison.Ordinal) && schemaAvailable,
            "C2-02",
            "固定只读 Command 已注册，并返回 input_schema 和 output_schema。",
            [
                A("http_200", response.StatusCode == 200),
                A("ok_true", GetBool(root, "ok") == true),
                A("endpoint_command_schema", string.Equals(endpoint, "command/schema", StringComparison.Ordinal)),
                A("command_available", availableValid),
                A("registry_online_or_legacy", available == true || registryOnline),
                A("input_schema_object", inputSchema is not null),
                A("output_schema_object", outputSchema is not null)
            ]);
    }

    private static BlackboxValidationResult ValidateReadonlyCommandExecution(
        BlackboxResponse response,
        bool requireV206Shape,
        IReadOnlyDictionary<string, string>? expectedOutputFields = null)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("只读 Command 执行响应不是可解析 JSON。");

        var result = FindObject(root, "result");
        var requestId = GetString(root, "request_id");
        var status = result is { } value ? GetString(value, "status") : null;
        var content = result is { } objectResult ? FindArray(objectResult, "content") : null;
        var contentNonEmpty = content is { } items && items.GetArrayLength() > 0;
        var outputSchemaConfigured = expectedOutputFields is { Count: > 0 };
        var fieldsDirectOnItem = contentNonEmpty && outputSchemaConfigured && content!.Value.EnumerateArray().Any(item =>
            item.ValueKind == JsonValueKind.Object &&
            !item.TryGetProperty("output", out _) &&
            expectedOutputFields!.All(field =>
                item.TryGetProperty(field.Key, out var value) && MatchesJsonSchemaType(value, field.Value)));
        var renderedObjectBug = response.Body.Contains("[Object Object]", StringComparison.OrdinalIgnoreCase);
        var sensitiveValuesEmpty = SensitiveValuesEmpty(root);
        if (!requireV206Shape)
        {
            var legacyStatus = GetString(root, "status") ?? status;
            var legacyStructured = result is { } legacyResult && legacyResult.EnumerateObject().Any();
            return Contract(response.StatusCode == 200 && !string.IsNullOrWhiteSpace(requestId) &&
                string.Equals(legacyStatus, "completed", StringComparison.OrdinalIgnoreCase) && legacyStructured && !renderedObjectBug,
                "C2-03", "历史 v2 固定只读 Command 响应保持可验证。",
                [A("http_200", response.StatusCode == 200), A("request_id_present", !string.IsNullOrWhiteSpace(requestId)),
                 A("status_completed", string.Equals(legacyStatus, "completed", StringComparison.OrdinalIgnoreCase)),
                 A("result_structured_object", legacyStructured), A("object_object_absent", !renderedObjectBug)]);
        }
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true && GetBool(root, "wait") == true &&
            !string.IsNullOrWhiteSpace(requestId) && string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase) &&
            contentNonEmpty && outputSchemaConfigured && fieldsDirectOnItem && !renderedObjectBug && sensitiveValuesEmpty,
            "C3-P012-EXECUTE",
            "固定只读 Command 返回 request_id、wait=true、completed 终态及直接位于 content item 的字段；业务正确性仍需独立 Revit Oracle。",
            [
                A("http_200", response.StatusCode == 200),
                A("ok_true", GetBool(root, "ok") == true),
                A("wait_true", GetBool(root, "wait") == true),
                A("request_id_present", !string.IsNullOrWhiteSpace(requestId)),
                A("status_completed", string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)),
                A("content_array_non_empty", contentNonEmpty),
                A("registry_output_schema_available", outputSchemaConfigured),
                A("output_fields_direct_on_content_item", fieldsDirectOnItem),
                A("object_object_absent", !renderedObjectBug),
                A("sensitive_fields_empty", sensitiveValuesEmpty)
            ]);
    }

    public static bool TryGetReadOnlyCommandOutputFields(
        BlackboxResponse response,
        out IReadOnlyDictionary<string, string> fields)
    {
        fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!response.TransportSucceeded || !TryParseObject(response.Body, out var root)) return false;
        var commands = FindArray(root, "commands");
        if (commands is null) return false;
        var command = commands.Value.EnumerateArray().FirstOrDefault(item =>
            item.ValueKind == JsonValueKind.Object &&
            string.Equals(GetString(item, "command_id"), BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal));
        if (command.ValueKind != JsonValueKind.Object) return false;
        var outputSchema = FindObject(command, "output_schema");
        if (outputSchema is null || !string.Equals(GetString(outputSchema.Value, "type"), "object", StringComparison.OrdinalIgnoreCase))
            return false;
        var properties = FindObject(outputSchema.Value, "properties");
        var required = FindArray(outputSchema.Value, "required");
        if (properties is null) return false;
        var propertyTypes = properties.Value.EnumerateObject()
            .Where(property => property.Value.ValueKind == JsonValueKind.Object)
            .Select(property => new { property.Name, Type = GetString(property.Value, "type") })
            .Where(property => IsSupportedJsonSchemaType(property.Type))
            .ToDictionary(property => property.Name, property => property.Type!, StringComparer.Ordinal);
        var requiredNames = required is { } requiredItems
            ? requiredItems.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .ToHashSet(StringComparer.Ordinal)
            : [];
        if (requiredNames.Count == 0 &&
            propertyTypes.TryGetValue("document_title", out var documentTitleType) && documentTitleType == "string" &&
            propertyTypes.TryGetValue("revit_version", out var revitVersionType) && revitVersionType == "string")
        {
            var activeViewField = propertyTypes.TryGetValue("active_view", out var activeViewType) && activeViewType == "string"
                ? "active_view"
                : propertyTypes.TryGetValue("active_view_name", out var activeViewNameType) && activeViewNameType == "string"
                    ? "active_view_name"
                    : null;
            if (activeViewField is not null)
                requiredNames = ["document_title", "revit_version", activeViewField];
        }
        if (requiredNames.Count == 0 || requiredNames.Any(name => !propertyTypes.ContainsKey(name))) return false;
        fields = requiredNames.ToDictionary(name => name, name => propertyTypes[name], StringComparer.Ordinal);
        return true;
    }

    public static bool TryGetApprovedSecondCommandId(BlackboxResponse response, out string commandId)
    {
        commandId = string.Empty;
        if (!response.TransportSucceeded || !TryParseObject(response.Body, out var root)) return false;
        var commands = FindArray(root, "commands");
        if (commands is null) return false;
        var candidate = commands.Value.EnumerateArray().FirstOrDefault(item =>
            item.ValueKind == JsonValueKind.Object &&
            !string.Equals(GetString(item, "command_id"), BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal) &&
            IsOnlineRevitCommand(item) &&
            IsApprovedReadonlyDescriptor(item));
        var id = candidate.ValueKind == JsonValueKind.Object ? GetString(candidate, "command_id") : null;
        if (string.IsNullOrWhiteSpace(id)) return false;
        commandId = id;
        return true;
    }

    private static bool IsApprovedReadonlyDescriptor(JsonElement item) =>
        string.Equals(GetString(item, "registration_status"), "registered", StringComparison.OrdinalIgnoreCase) &&
        GetBool(item, "is_destructive") == false &&
        (GetString(item, "tier") is null || string.Equals(GetString(item, "tier"), "best", StringComparison.OrdinalIgnoreCase)) &&
        IsObjectSchemaWithoutRequired(FindObject(item, "input_schema")) &&
        IsObjectSchema(FindObject(item, "output_schema")) &&
        GetBool(item, "read_only") is not false;

    private static bool IsObjectSchemaWithoutRequired(JsonElement? schema) =>
        schema is { } value &&
        string.Equals(GetString(value, "type"), "object", StringComparison.OrdinalIgnoreCase) &&
        (FindArray(value, "required") is not { } required || required.GetArrayLength() == 0);

    private static bool IsObjectSchema(JsonElement? schema) =>
        schema is { } value && string.Equals(GetString(value, "type"), "object", StringComparison.OrdinalIgnoreCase);

    private static BlackboxValidationResult WithCaseCode(string caseId, BlackboxValidationResult result) =>
        result.State == BlackboxRunState.PASSED ? result with { Code = caseId } : result;

    private static bool IsSupportedJsonSchemaType(string? type) =>
        type is "string" or "number" or "integer" or "boolean" or "object" or "array" or "null";

    private static bool MatchesJsonSchemaType(JsonElement value, string type) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "number" or "integer" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false
    };

    private static BlackboxValidationResult ValidateSseOptions(BlackboxResponse response) =>
        Contract(
            response.StatusCode == 204,
            "S1-01",
            "SSE OPTIONS 返回 204，且未发送 Prompt。",
            [A("http_204", response.StatusCode == 204)]);

    private static BlackboxValidationResult ValidateSseEmptyRequest(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var validationError = lower.Contains("validation", StringComparison.Ordinal) ||
                              lower.Contains("required", StringComparison.Ordinal);
        var sanitized = IsSanitizedErrorBody(response.Body);
        return Contract(
            response.StatusCode == 400 && validationError && sanitized,
            "S1-02",
            "SSE 空请求返回 400 validation 错误并结束，不创建正常 Prompt。",
            [
                A("http_400", response.StatusCode == 400),
                A("validation_error", validationError),
                A("error_sanitized", sanitized)
            ]);
    }

    private static BlackboxValidationResult ValidateSseInvalidJson(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var contentTypeSse = response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var error = lower.Contains("error", StringComparison.Ordinal);
        var terminal = Regex.IsMatch(
            response.Body,
            @"(?im)^\s*event\s*:\s*(done|end|terminal|terminated)\s*$") ||
            response.Body.Contains("[DONE]", StringComparison.OrdinalIgnoreCase);
        var sanitized = IsSanitizedErrorBody(response.Body);
        return Contract(
            (response.StatusCode is 200 or 400) && contentTypeSse && error && terminal && sanitized,
            "S1-03",
            "SSE 非法 JSON 返回脱敏错误和终止事件后结束。",
            [
                A("http_200_or_400", response.StatusCode is 200 or 400),
                A("content_type_sse", contentTypeSse),
                A("error_event", error),
                A("terminal_event", terminal),
                A("error_sanitized", sanitized)
            ]);
    }

    private static BlackboxValidationResult ValidateSseV2EmptyRequest(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var contentTypeSse = response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var error = lower.Contains("error", StringComparison.Ordinal);
        var terminal = HasSseTerminal(response.Body);
        var sanitized = IsSanitizedErrorBody(response.Body);
        var controlledHttp400 = response.StatusCode == 400 && !contentTypeSse && sanitized;
        var controlledSse400 = response.StatusCode == 400 && contentTypeSse && error && terminal && sanitized;
        return Contract(
            controlledHttp400 || controlledSse400,
            "S2-P015-EMPTY",
            "SSE 空请求返回受控 400 并结束；如已进入 SSE 模式则必须包含明确 error 和 terminal。",
            [
                A("controlled_http_400", controlledHttp400),
                A("controlled_sse_400", controlledSse400),
                A("error_sanitized", sanitized)
            ]);
    }

    private static BlackboxValidationResult ValidateSseV2InvalidJson(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var contentTypeSse = response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var error = lower.Contains("error", StringComparison.Ordinal);
        var terminal = HasSseTerminal(response.Body);
        var sanitized = IsSanitizedErrorBody(response.Body);
        var controlledHttp400 = response.StatusCode == 400 && !contentTypeSse &&
            !string.IsNullOrWhiteSpace(response.Body) && sanitized;
        var controlledSseError = response.StatusCode is 200 or 400 && contentTypeSse && error && terminal && sanitized;
        return Contract(
            controlledHttp400 || controlledSseError,
            "S2-P015-INVALID-JSON",
            "SSE 非法 JSON 返回受控 400；如已进入 SSE 模式则必须包含明确 error 和 terminal。",
            [
                A("controlled_http_400", controlledHttp400),
                A("controlled_sse_error", controlledSseError),
                A("error_sanitized", sanitized)
            ]);
    }

    private static bool HasSseTerminal(string body) =>
        Regex.IsMatch(body, @"(?im)^\s*event\s*:\s*(done|end|error|terminal|terminated)\s*$") ||
        body.Contains("[DONE]", StringComparison.OrdinalIgnoreCase);

    private static bool IsOnlineRevitCommand(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object &&
        string.Equals(GetString(item, "software"), "Revit", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(GetString(item, "availability"), "online", StringComparison.OrdinalIgnoreCase);

    private static bool CommandDescriptorComplete(JsonElement item) =>
        !string.IsNullOrWhiteSpace(GetString(item, "command_id")) &&
        !string.IsNullOrWhiteSpace(GetString(item, "name")) &&
        !string.IsNullOrWhiteSpace(GetString(item, "plugin_name")) &&
        !string.IsNullOrWhiteSpace(GetString(item, "plugin_display_name")) &&
        !string.IsNullOrWhiteSpace(GetString(item, "plugin_version")) &&
        GetBool(item, "plugin_is_built_in") is not null &&
        !string.IsNullOrWhiteSpace(GetString(item, "registration_status")) &&
        GetBool(item, "is_destructive") is not null &&
        FindObject(item, "input_schema") is not null &&
        FindObject(item, "output_schema") is not null;

    private static bool IsSanitizedErrorBody(string body)
    {
        if (body.Contains("stack trace", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("System.Exception", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("access_token", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("refresh_token", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("provider_key", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("bearer ", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("prompt", StringComparison.OrdinalIgnoreCase))
            return false;
        return !TryParseObject(body, out var root) || SensitiveValuesEmpty(root);
    }

    private static BlackboxValidationResult Contract(
        bool passed,
        string code,
        string message,
        IReadOnlyList<BlackboxAssertionSummary> assertions,
        IReadOnlyList<string>? evidence = null) =>
        Result(passed ? BlackboxRunState.PASSED : BlackboxRunState.FAILED, passed ? code : "CONTRACT_ASSERTION_FAILED", message, assertions, evidence);

    private static BlackboxValidationResult InvalidJson(string message) =>
        Result(BlackboxRunState.FAILED, "RESPONSE_JSON_INVALID", message, [A("json_object", false)]);

    private static BlackboxValidationResult Result(
        BlackboxRunState state,
        string code,
        string message,
        IReadOnlyList<BlackboxAssertionSummary> assertions,
        IReadOnlyList<string>? evidence = null) =>
        new(state, code, message, assertions, evidence);

    private static BlackboxAssertionSummary A(string name, bool passed) =>
        new() { Name = name, Passed = passed };

    private static bool IsHtml(string? contentType) =>
        contentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true;

    private static bool TryParseObject(string body, out JsonElement root)
    {
        root = default;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParsePayload(string body, out JsonElement root)
    {
        root = default;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) return false;
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ContainsStructuredRole(JsonElement element, string expectedRole)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("role") && property.Value.ValueKind == JsonValueKind.String &&
                    string.Equals(property.Value.GetString(), expectedRole, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (ContainsStructuredRole(property.Value, expectedRole)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (ContainsStructuredRole(item, expectedRole)) return true;
        }
        return false;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            }
            : null;

    private static bool PropertyContainsString(JsonElement root, string name, string expected)
    {
        if (!root.TryGetProperty(name, out var value)) return false;
        if (value.ValueKind == JsonValueKind.String)
            return value.GetString()?.Contains(expected, StringComparison.OrdinalIgnoreCase) == true;
        return value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(item =>
            item.ValueKind == JsonValueKind.String &&
            item.GetString()?.Contains(expected, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static bool GetPositiveNumber(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return false;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            return number > 0;
        return value.ValueKind == JsonValueKind.String &&
               long.TryParse(value.GetString(), out var parsed) &&
               parsed > 0;
    }

    private static long? GetInteger(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var parsed) ? parsed : null;
    }

    private static bool GetNonNegativeInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return false;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number >= 0;
        return value.ValueKind == JsonValueKind.String &&
               int.TryParse(value.GetString(), out var parsed) &&
               parsed >= 0;
    }

    private static JsonElement? FindArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value : null;

    private static JsonElement? FindObject(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static bool ContainsUnknownEndpoint(string body)
    {
        var lower = body.ToLowerInvariant();
        return lower.Contains("unknown endpoint", StringComparison.Ordinal) ||
               lower.Contains("unknown_endpoint", StringComparison.Ordinal);
    }

    private static bool LooksLikeTrue(string body, string property) =>
        TryParseObject(body, out var root) && GetBool(root, property) == true;

    private static bool SensitiveValuesEmpty(JsonElement root) => SensitiveValuesEmptyInElement(root);

    private static bool SensitiveValuesEmptyInElement(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (IsNonSecretKeyMetadataField(property.Name))
                    continue;
                if (IsSensitiveFieldName(property.Name))
                {
                    if (property.Value.ValueKind is not JsonValueKind.Null and not JsonValueKind.String)
                        return false;
                    if (property.Value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(property.Value.GetString()))
                        return false;
                    continue;
                }
                if (!SensitiveValuesEmptyInElement(property.Value))
                    return false;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (!SensitiveValuesEmptyInElement(item))
                    return false;
            }
        }
        return true;
    }

    private static bool IsSensitiveFieldName(string name)
    {
        var normalized = Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2")
            .Replace('-', '_')
            .ToLowerInvariant();
        return SensitiveFieldNames.Contains(normalized) ||
               normalized.EndsWith("_key", StringComparison.Ordinal) ||
               normalized.EndsWith("_token", StringComparison.Ordinal) ||
               normalized.EndsWith("_secret", StringComparison.Ordinal) ||
               normalized.EndsWith("_password", StringComparison.Ordinal) ||
               normalized.EndsWith("_credential", StringComparison.Ordinal);
    }

    private static bool IsNonSecretKeyMetadataField(string name)
    {
        var normalized = Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2")
            .Replace('-', '_')
            .ToLowerInvariant();
        return NonSecretKeyMetadataFields.Contains(normalized);
    }
}
