using System.Text.Json;
using System.Text.RegularExpressions;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Transport;

namespace CFDServiceBlackbox.Execution;

public sealed record BlackboxValidationResult(
    BlackboxRunState State,
    string Code,
    string Message,
    IReadOnlyList<BlackboxAssertionSummary> Assertions,
    IReadOnlyList<string>? Evidence = null);

public static class BlackboxResponseValidator
{
    private const string ExpectedSetupFileName = "CopilotForDesign-ProductionNext-Setup.exe";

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
        string expectedExecutorVersion = "2.0.3")
    {
        if (!response.TransportSucceeded)
        {
            var state = response.FailureCode is "TARGET_TIMEOUT" or "TARGET_CONNECTION_FAILED"
                ? BlackboxRunState.INCONCLUSIVE
                : BlackboxRunState.ERROR;
            return Result(
                state,
                response.FailureCode ?? "TRANSPORT_ERROR",
                state == BlackboxRunState.INCONCLUSIVE ? "目标响应未形成明确终态。" : "黑盒传输层异常。",
                []);
        }

        if (response.BodyTruncated)
            return Result(BlackboxRunState.INCONCLUSIVE, "RESPONSE_TOO_LARGE", "响应超过本地安全上限，未保存完整正文。", []);

        return caseId switch
        {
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
            "E2-01" => ValidateExecutorStatus(response, expectedRevitVersion, expectedExecutorVersion),
            "E2-02" => ValidateCapabilitiesList(response),
            "C2-01" => ValidateCommandList(response),
            "C2-02" => ValidateCommandSchema(response),
            "C2-03" => ValidateReadonlyCommandExecution(response),
            "S1-01" => ValidateSseOptions(response),
            "S1-02" => ValidateSseEmptyRequest(response),
            "S1-03" => ValidateSseInvalidJson(response),
            _ => Result(BlackboxRunState.ERROR, "CASE_NOT_REGISTERED", "未登记的黑盒用例。", [])
        };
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
            ExpectedSetupFileName,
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

    private static BlackboxValidationResult ValidateDownloadPage(BlackboxResponse response)
    {
        var html = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        var hasRevit2019 = response.Body.Contains("Revit", StringComparison.OrdinalIgnoreCase) &&
                           response.Body.Contains("2019", StringComparison.OrdinalIgnoreCase);
        var hasExecutor203 = response.Body.Contains("Executor", StringComparison.OrdinalIgnoreCase) &&
                             response.Body.Contains("2.0.3", StringComparison.OrdinalIgnoreCase);
        var hasSetupFileName = response.Body.Contains(ExpectedSetupFileName, StringComparison.OrdinalIgnoreCase);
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

    private static BlackboxValidationResult ValidateAgentState(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Agent Runtime 状态响应不是可解析 JSON。");
        var status = GetString(root, "status");
        var activeAgents = GetNonNegativeInt(root, "active_agents");
        var sensitiveValuesEmpty = SensitiveValuesEmpty(root);
        return Contract(
            response.StatusCode == 200 && !string.IsNullOrWhiteSpace(status) && activeAgents && sensitiveValuesEmpty,
            "F2-09",
            "Agent Runtime 返回状态和活动 Agent 数，且未暴露 Credential 或 Token。",
            [
                A("http_200", response.StatusCode == 200),
                A("runtime_status_present", !string.IsNullOrWhiteSpace(status)),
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

    private static BlackboxValidationResult ValidateUnknownAction(BlackboxResponse response)
    {
        var hasUnknown = ContainsUnknownEndpoint(response.Body);
        return Contract(
            response.StatusCode == 404 && !LooksLikeTrue(response.Body, "ok") && hasUnknown,
            "F2-11",
            "未知 Agent endpoint 返回 404 和明确安全失败。",
            [
                A("http_404", response.StatusCode == 404),
                A("ok_false_or_absent", !LooksLikeTrue(response.Body, "ok")),
                A("unknown_endpoint_error", hasUnknown)
            ]);
    }

    private static BlackboxValidationResult ValidateInvalidJson(BlackboxResponse response)
    {
        var lower = response.Body.ToLowerInvariant();
        var explicitInvalidJson = lower.Contains("invalid", StringComparison.Ordinal) &&
                                  lower.Contains("json", StringComparison.Ordinal);
        var sanitized = IsSanitizedErrorBody(response.Body);
        return Contract(
            response.StatusCode == 400 && explicitInvalidJson && sanitized,
            "F2-12",
            "非法 JSON 返回 400 和脱敏错误，不会被当作成功。",
            [
                A("http_400", response.StatusCode == 400),
                A("invalid_json_error", explicitInvalidJson),
                A("error_sanitized", sanitized)
            ]);
    }

    private static BlackboxValidationResult ValidateExecutorStatus(
        BlackboxResponse response,
        string expectedRevitVersion,
        string expectedExecutorVersion)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Executor 在线状态响应不是可解析 JSON。");

        var softwareContainsRevit = PropertyContainsString(root, "software", "Revit");
        var executors = FindArray(root, "executors");
        var softwareVersion = GetString(root, "software_version");
        var executorVersion = GetString(root, "executor_version");
        var lastSeen = GetString(root, "last_seen_at");
        var lastSeenValid = DateTimeOffset.TryParse(lastSeen, out _);
        var executorOnline = executors is { } items && items.EnumerateArray().Any(item =>
            item.ValueKind == JsonValueKind.Object && GetBool(item, "online") == true);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("software_revit", softwareContainsRevit),
            A("executors_array_non_empty", executors is { } list && list.GetArrayLength() > 0),
            A("executor_online", executorOnline),
            A("revit_version_expected", string.Equals(softwareVersion, expectedRevitVersion, StringComparison.OrdinalIgnoreCase)),
            A("executor_version_expected", string.Equals(executorVersion, expectedExecutorVersion, StringComparison.OrdinalIgnoreCase)),
            A("last_seen_at_valid", lastSeenValid),
            A("commands_version_positive", GetPositiveNumber(root, "commands_version"))
        };
        return Contract(
            assertions.All(assertion => assertion.Passed),
            "E2-01",
            "Executor 状态返回 Revit 2019、Executor 2.0.3、在线状态、最后连接时间和 Command 版本。",
            assertions);
    }

    private static BlackboxValidationResult ValidateCapabilitiesList(BlackboxResponse response)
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
        var sensitiveValuesEmpty = SensitiveValuesEmpty(root);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("total_positive", GetPositiveNumber(root, "total")),
            A("commands_array_non_empty", commands is { } items && items.GetArrayLength() > 0),
            A("online_revit_command_present", onlineRevit.Length > 0),
            A("online_descriptors_complete", descriptorsComplete),
            A("fixed_readonly_command_online", fixedReadOnlyCommandPresent),
            A("fixed_readonly_command_registered", fixedReadOnlyCommandRegistered),
            A("fixed_readonly_command_non_destructive", fixedReadOnlyCommandNonDestructive),
            A("sensitive_fields_empty", sensitiveValuesEmpty)
        };
        return Contract(
            assertions.All(assertion => assertion.Passed),
            "E2-02",
            "Registry 返回当前在线 Revit Command 及完整插件、注册、破坏性和 schema 摘要。",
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

    private static BlackboxValidationResult ValidateCommandSchema(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("command/schema 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var available = GetBool(result, "available");
        var inputSchema = FindObject(result, "input_schema");
        var outputSchema = FindObject(result, "output_schema");
        var endpoint = GetString(root, "endpoint") ?? GetString(result, "endpoint");
        var schemaAvailable = available != false && inputSchema is not null && outputSchema is not null;
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true &&
            string.Equals(endpoint, "command/schema", StringComparison.Ordinal) && schemaAvailable,
            "C2-02",
            "固定只读 Command 已注册，并返回 input_schema 和 output_schema。",
            [
                A("http_200", response.StatusCode == 200),
                A("ok_true", GetBool(root, "ok") == true),
                A("endpoint_command_schema", string.Equals(endpoint, "command/schema", StringComparison.Ordinal)),
                A("command_available", available != false),
                A("input_schema_object", inputSchema is not null),
                A("output_schema_object", outputSchema is not null)
            ]);
    }

    private static BlackboxValidationResult ValidateReadonlyCommandExecution(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("只读 Command 执行响应不是可解析 JSON。");

        var result = FindObject(root, "result");
        var requestId = GetString(root, "request_id");
        var status = GetString(root, "status") ?? (result is { } value ? GetString(value, "status") : null);
        var structuredResult = result is { } objectResult && objectResult.EnumerateObject().Any();
        var renderedObjectBug = response.Body.Contains("[Object Object]", StringComparison.OrdinalIgnoreCase);
        return Contract(
            response.StatusCode == 200 && !string.IsNullOrWhiteSpace(requestId) &&
            string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase) && structuredResult && !renderedObjectBug,
            "C2-03",
            "固定只读 Command 返回 request_id、completed 终态和结构化结果；业务正确性仍需独立 Revit Oracle。",
            [
                A("http_200", response.StatusCode == 200),
                A("request_id_present", !string.IsNullOrWhiteSpace(requestId)),
                A("status_completed", string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)),
                A("result_structured_object", structuredResult),
                A("object_object_absent", !renderedObjectBug)
            ]);
    }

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
        IReadOnlyList<BlackboxAssertionSummary> assertions) =>
        Result(passed ? BlackboxRunState.PASSED : BlackboxRunState.FAILED, passed ? code : "CONTRACT_ASSERTION_FAILED", message, assertions);

    private static BlackboxValidationResult InvalidJson(string message) =>
        Result(BlackboxRunState.FAILED, "RESPONSE_JSON_INVALID", message, [A("json_object", false)]);

    private static BlackboxValidationResult Result(
        BlackboxRunState state,
        string code,
        string message,
        IReadOnlyList<BlackboxAssertionSummary> assertions) =>
        new(state, code, message, assertions);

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
