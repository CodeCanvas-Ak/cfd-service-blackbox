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
    private const int MaxSensitiveFieldDiagnostics = 20;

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

    // P0-08 checks secret-bearing fields, not ordinary metadata such as "provider".
    // Suffixes cover common API naming variants while keeping the old provider heuristic out.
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

    // These are boolean presence/status flags, not credential values.
    // Keep this allowlist explicit so arbitrary *_key fields remain fail-closed.
    private static readonly HashSet<string> NonSecretKeyMetadataFields =
    [
        "has_deepseek_key",
        "has_jez_key",
        "needs_key"
    ];

    public static BlackboxValidationResult Validate(string caseId, BlackboxResponse response, string expectedStableVersion)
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
            "P0-01" => ValidateProductPage(response),
            "P0-02" => ValidateFloatingPage(response),
            "P0-03" => ValidateInstallerHead(response),
            "P0-04" => ValidateUpdateMetadata(response, expectedStableVersion),
            "P0-05" => ValidateAgentState(response),
            "P0-06" => ValidatePing(response),
            "P0-07" => ValidateUnknownAction(response),
            "P0-08" => ValidateMissingDevice(response),
            "P1-01" => ValidateSystemSoftware(response),
            "P1-02" => ValidateCommandList(response),
            "P1-03" => ValidateCommandSearch(response),
            "P1-04" => ValidateCommandSchema(response),
            "P1-05" => ValidateTemplate(response),
            "P0-09" => ValidateExecutorStatus(response),
            "P0-10" => ValidateCapabilitiesList(response),
            "P0-11" => ValidateReadonlyCommandExecution(response),
            "P0-12" => ValidateAiSse(response),
            "P0-13-list" => ValidateConversation(response, requireMessages: false),
            "P0-13-messages" => ValidateConversation(response, requireMessages: true),
            "P0-14" => ValidateFloatingBrowserEntry(response),
            _ => Result(BlackboxRunState.ERROR, "CASE_NOT_REGISTERED", "未登记的黑盒用例。", [])
        };
    }

    private static BlackboxValidationResult ValidateExecutorStatus(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Executor 在线状态响应不是可解析 JSON。");

        var software = GetString(root, "software");
        var executors = FindArray(root, "executors");
        var softwareVersion = GetString(root, "software_version");
        var executorVersion = GetString(root, "executor_version");
        var commandsVersion = GetPositiveNumber(root, "commands_version");
        var executorOnline = executors is { } items && items.EnumerateArray().Any(item =>
            item.ValueKind == JsonValueKind.Object && GetBool(item, "online") == true);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("software_revit", software?.Contains("revit", StringComparison.OrdinalIgnoreCase) == true),
            A("executors_array_non_empty", executors is { } list && list.GetArrayLength() > 0),
            A("executor_online", executorOnline),
            A("software_version_present", !string.IsNullOrWhiteSpace(softwareVersion)),
            A("executor_version_present", !string.IsNullOrWhiteSpace(executorVersion)),
            A("commands_version_positive", commandsVersion)
        };
        if (response.StatusCode == 200 && GetBool(root, "ok") == true &&
            string.IsNullOrWhiteSpace(software) && executors is { } emptyExecutors &&
            emptyExecutors.GetArrayLength() == 0 && string.IsNullOrWhiteSpace(softwareVersion) &&
            string.IsNullOrWhiteSpace(executorVersion) && !commandsVersion)
        {
            return Result(
                BlackboxRunState.FAILED,
                "EXECUTOR_METADATA_MISSING",
                "目标服务返回 Executor 状态，但未提供软件、在线 Executor 或版本元数据。",
                assertions);
        }
        return Contract(
            response.StatusCode == 200 &&
            GetBool(root, "ok") == true &&
            software?.Contains("revit", StringComparison.OrdinalIgnoreCase) == true &&
            executors is { } executorList && executorList.GetArrayLength() > 0 &&
            executorOnline &&
            !string.IsNullOrWhiteSpace(softwareVersion) &&
            !string.IsNullOrWhiteSpace(executorVersion) &&
            commandsVersion,
            "P0-09",
            "Executor 在线状态返回 Revit、在线 Executor、版本和 Command 版本信息。",
            assertions);
    }

    private static BlackboxValidationResult ValidateCapabilitiesList(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Command Registry 响应不是可解析 JSON。");

        var commands = FindArray(root, "commands");
        var total = GetPositiveNumber(root, "total");
        var online = commands is { } items && items.EnumerateArray().Any(item =>
            item.ValueKind == JsonValueKind.Object && GetBool(item, "online") == true);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", GetBool(root, "ok") == true),
            A("total_positive", total),
            A("commands_array", commands is not null),
            A("online_command_present", online)
        };
        if (response.StatusCode == 200 && GetBool(root, "ok") == true && commands is { } emptyCommands &&
            emptyCommands.GetArrayLength() == 0 && !total)
        {
            return Result(
                BlackboxRunState.FAILED,
                "COMMAND_REGISTRY_EMPTY",
                "目标服务返回了空的正式 Command Registry；请确认 Executor 已注册并完成 Registry 加载。",
                assertions);
        }
        return Contract(
            response.StatusCode == 200 && GetBool(root, "ok") == true && total &&
            commands is { } commandList && commandList.GetArrayLength() > 0 && online,
            "P0-10",
            "Command Registry 返回非空数组且至少存在一个在线 Command；未保存完整 descriptor。",
            assertions);
    }

    private static BlackboxValidationResult ValidateReadonlyCommandExecution(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("只读 Command 执行响应不是可解析 JSON。");

        if (response.StatusCode == 404)
        {
            return Result(
                BlackboxRunState.FAILED,
                "COMMAND_EXECUTION_ENDPOINT_MISSING",
                "目标服务未提供固定的 /api/commands/execute 只读执行入口；未尝试替换为其他 Command 或 Agent endpoint。",
                [A("http_200", false), A("endpoint_available", false)]);
        }

        var ok = GetBool(root, "ok") == true;
        var requestId = GetString(root, "request_id");
        var wait = GetBool(root, "wait") == true;
        var result = FindObject(root, "result");
        var status = result is { } resultObject ? GetString(resultObject, "status") : null;
        var document = result is { } resultData ? FindObject(resultData, "document") : null;
        var documentPresent = document is { } doc && doc.EnumerateObject().Any();
        var revitVersion = result is { } resultInfo && !string.IsNullOrWhiteSpace(GetString(resultInfo, "revit_version"));
        var activeView = result is { } resultView &&
            (!string.IsNullOrWhiteSpace(GetString(resultView, "active_view")) || FindObject(resultView, "active_view") is not null);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", ok),
            A("request_id_present", !string.IsNullOrWhiteSpace(requestId)),
            A("wait_true", wait),
            A("result_completed", string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)),
            A("document_present", documentPresent),
            A("revit_version_present", revitVersion),
            A("active_view_present", activeView)
        };
        return Contract(
            response.StatusCode == 200 && ok && !string.IsNullOrWhiteSpace(requestId) && wait &&
            string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase) && documentPresent &&
            revitVersion && activeView,
            "P0-11",
            "固定只读 Command 返回 completed、文档、Revit 版本和活动视图摘要。",
            assertions);
    }

    private static BlackboxValidationResult ValidateAiSse(BlackboxResponse response)
    {
        var contentType = response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var textEvent = response.Body.Contains("text", StringComparison.OrdinalIgnoreCase);
        var doneEvent = response.Body.Contains("done", StringComparison.OrdinalIgnoreCase);
        return Contract(
            response.StatusCode == 200 && contentType && textEvent && doneEvent,
            "P0-12",
            "AI SSE 返回 text 事件和 done terminal 事件；不保存 Prompt 或回复正文。",
            [A("http_200", response.StatusCode == 200), A("content_type_sse", contentType),
             A("text_event_present", textEvent), A("done_event_present", doneEvent)]);
    }

    private static BlackboxValidationResult ValidateConversation(BlackboxResponse response, bool requireMessages)
    {
        var json = response.Body.TrimStart();
        var jsonShape = json.StartsWith("{", StringComparison.Ordinal) || json.StartsWith("[", StringComparison.Ordinal);
        var hasMessages = response.Body.Contains("user", StringComparison.OrdinalIgnoreCase) &&
            response.Body.Contains("assistant", StringComparison.OrdinalIgnoreCase);
        var valid = response.StatusCode == 200 && jsonShape && (!requireMessages || hasMessages);
        return Contract(
            valid,
            requireMessages ? "P0-13-messages" : "P0-13-list",
            requireMessages
                ? "固定测试会话消息查询返回可解析摘要并包含 user/assistant 消息。"
                : "固定测试会话列表返回可解析 JSON 摘要。",
            [A("http_200", response.StatusCode == 200), A("json_shape", jsonShape),
             A("messages_present", !requireMessages || hasMessages)]);
    }

    private static BlackboxValidationResult ValidateFloatingBrowserEntry(BlackboxResponse response)
    {
        var html = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        return Contract(
            response.StatusCode == 200 && html && nonEmpty,
            "P0-14",
            "Floating 浏览器入口返回非空 HTML；真实交互由独立 Playwright 检查记录。",
            [A("http_200", response.StatusCode == 200), A("content_type_html", html), A("body_non_empty", nonEmpty)]);
    }

    private static BlackboxValidationResult ValidateSystemSoftware(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("system/software 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var endpoint = GetString(root, "endpoint") ?? GetString(result, "endpoint");
        var software = GetString(result, "software") ?? GetString(root, "software");
        var version = GetString(result, "version") ?? GetString(result, "software_version") ?? GetString(result, "executor_version");
        var commandsVersion = GetPositiveNumber(result, "commands_version") || GetPositiveNumber(root, "commands_version");
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", LooksLikeTrue(response.Body, "ok")),
            A("endpoint_expected", string.Equals(endpoint, "system/software", StringComparison.OrdinalIgnoreCase)),
            A("software_present", !string.IsNullOrWhiteSpace(software)),
            A("version_present", !string.IsNullOrWhiteSpace(version)),
            A("commands_version_positive", commandsVersion)
        };
        var envelopeValid = response.StatusCode == 200 && LooksLikeTrue(response.Body, "ok") &&
            string.Equals(endpoint, "system/software", StringComparison.OrdinalIgnoreCase);
        if (envelopeValid && string.IsNullOrWhiteSpace(software) && string.IsNullOrWhiteSpace(version) && !commandsVersion)
        {
            return Result(
                BlackboxRunState.FAILED,
                "EXECUTOR_METADATA_MISSING",
                "目标服务返回 system/software，但未提供 Executor 软件标识、版本或 commands_version；请先确认专用 Revit/Executor 已在线注册，并核对正式响应字段。",
                assertions);
        }

        return Contract(
            envelopeValid && !string.IsNullOrWhiteSpace(software) && !string.IsNullOrWhiteSpace(version) && commandsVersion,
            "P1-01", "system/software 返回软件、版本和 Command 版本信息。", assertions);
    }

    private static BlackboxValidationResult ValidateCommandList(BlackboxResponse response) =>
        ValidateCommandCollection(response, "P1-02", "command/list", "Command Registry 返回只读列表。", requireNonEmpty: true);

    private static BlackboxValidationResult ValidateCommandSearch(BlackboxResponse response) =>
        ValidateCommandCollection(response, "P1-03", "command/search", "Command Registry 固定 query=context 搜索返回只读结果。", requireNonEmpty: false);

    private static BlackboxValidationResult ValidateCommandCollection(BlackboxResponse response, string code, string endpoint, string message, bool requireNonEmpty)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson($"{endpoint} 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var commands = FindArray(result, "commands") ?? FindArray(result, "results");
        var total = GetNonNegativeNumber(result, "total") || GetNonNegativeNumber(root, "total");
        var valid = response.StatusCode == 200 && LooksLikeTrue(response.Body, "ok") && commands is not null && total && (!requireNonEmpty || commands.Value.GetArrayLength() > 0);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("ok_true", LooksLikeTrue(response.Body, "ok")),
            A("results_array", commands is not null),
            A("total_non_negative", total),
            A("results_non_empty", !requireNonEmpty || commands?.GetArrayLength() > 0)
        };
        var envelopeAndShapeValid = response.StatusCode == 200 && LooksLikeTrue(response.Body, "ok") && commands is not null && total;
        if (requireNonEmpty && envelopeAndShapeValid && commands is { } commandArray && commandArray.GetArrayLength() == 0)
        {
            return Result(
                BlackboxRunState.FAILED,
                "COMMAND_REGISTRY_EMPTY",
                "目标服务返回了空的 Command Registry；请确认专用 Executor 已在线注册且 Command Registry 已完成加载。",
                assertions);
        }

        return Contract(valid, code, message, assertions);
    }

    private static BlackboxValidationResult ValidateCommandSchema(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root)) return InvalidJson("command/schema 返回不是可解析 JSON。");
        var result = FindObject(root, "result") ?? root;
        var schema = FindObject(result, "schema") ?? (result.ValueKind == JsonValueKind.Object && result.EnumerateObject().Any() ? result : null);
        var commandId = GetString(root, "command_id") ?? GetString(result, "command_id") ?? GetString(root, "id");
        var commandIdMatches = string.Equals(commandId, BlackboxScenarioIds.ReadOnlyCommandId, StringComparison.Ordinal);
        return Contract(response.StatusCode == 200 && LooksLikeTrue(response.Body, "ok") && schema is not null && commandIdMatches,
            "P1-04", "固定只读 Command 的 schema 查询返回非空对象。",
            [A("http_200", response.StatusCode == 200), A("ok_true", LooksLikeTrue(response.Body, "ok")), A("schema_object", schema is not null),
             A("command_id_matches_fixed", commandIdMatches)]);
    }

    private static BlackboxValidationResult ValidateTemplate(BlackboxResponse response)
    {
        var type = response.ContentType?.ToLowerInvariant() ?? string.Empty;
        var zip = type is "application/zip" or "application/octet-stream" or "application/x-zip-compressed";
        return Contract(response.StatusCode == 200 && zip && response.ResponseBytes > 0,
            "P1-05", "Revit Command 模板响应满足 ZIP/二进制类型和非零大小。",
            [A("http_200", response.StatusCode == 200), A("content_type_zip_or_binary", zip), A("response_size_non_zero", response.ResponseBytes > 0)]);
    }

    private static BlackboxValidationResult ValidateProductPage(BlackboxResponse response)
    {
        var contentType = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        var lower = response.Body.ToLowerInvariant();
        var errorPage = ErrorPageMarkers.Any(lower.Contains);
        return Contract(
            response.StatusCode == 200 && contentType && nonEmpty && !errorPage,
            "P0-01",
            "产品页响应满足 HTML、非空且非错误页启发式检查。",
            new[]
            {
                A("http_200", response.StatusCode == 200),
                A("content_type_html", contentType),
                A("body_non_empty", nonEmpty),
                A("error_page_heuristic_clear", !errorPage)
            });
    }

    private static BlackboxValidationResult ValidateFloatingPage(BlackboxResponse response)
    {
        var contentType = IsHtml(response.ContentType);
        var nonEmpty = response.ResponseBytes > 0 && !string.IsNullOrWhiteSpace(response.Body);
        return Contract(
            response.StatusCode == 200 && contentType && nonEmpty,
            "P0-02",
            "Floating 页面返回非空 HTML。",
            new[]
            {
                A("http_200", response.StatusCode == 200),
                A("content_type_html", contentType),
                A("body_non_empty", nonEmpty)
            });
    }

    private static BlackboxValidationResult ValidateInstallerHead(BlackboxResponse response)
    {
        var executable = ExecutableContentTypes.Any(type =>
            string.Equals(type, response.ContentType, StringComparison.OrdinalIgnoreCase));
        var nonEmpty = response.ResponseBytes > 0;
        return Contract(
            response.StatusCode == 200 && executable && nonEmpty,
            "P0-03",
            "安装包 HEAD 响应满足状态、Windows 可执行文件类型和非零大小。",
            new[]
            {
                A("http_200", response.StatusCode == 200),
                A("content_type_executable", executable),
                A("response_size_non_zero", nonEmpty)
            });
    }

    private static BlackboxValidationResult ValidateUpdateMetadata(BlackboxResponse response, string expectedVersion)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("更新接口返回不是可解析 JSON。");

        var latest = GetString(root, "latest_version");
        var updateAvailable = GetBool(root, "update_available");
        var packageUrl = GetString(root, "package_url");
        var packageSize = GetPositiveNumber(root, "package_size");
        var integrity = FindIntegrityProperty(root);
        var assertions = new[]
        {
            A("http_200", response.StatusCode == 200),
            A("latest_version_expected", string.Equals(latest, expectedVersion, StringComparison.Ordinal)),
            A("update_available_true", updateAvailable == true),
            A("package_url_present", !string.IsNullOrWhiteSpace(packageUrl)),
            A("package_size_positive", packageSize),
            A("integrity_metadata_present", integrity)
        };
        return Contract(
            response.StatusCode == 200 &&
            string.Equals(latest, expectedVersion, StringComparison.Ordinal) &&
            updateAvailable == true &&
            !string.IsNullOrWhiteSpace(packageUrl) &&
            packageSize &&
            integrity,
            "P0-04",
            "Stable 更新元数据满足版本、更新标记、包信息和完整性元数据存在性检查；不保存字段值。",
            assertions);
    }

    private static BlackboxValidationResult ValidateAgentState(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("Agent 状态响应不是可解析 JSON。");
        var status = GetString(root, "status");
        var activeAgents = GetNonNegativeInt(root, "active_agents");
        return Contract(
            response.StatusCode == 200 && string.Equals(status, "running", StringComparison.OrdinalIgnoreCase) && activeAgents,
            "P0-05",
            "Agent 状态返回 running，active_agents 为非负整数。",
            new[]
            {
                A("http_200", response.StatusCode == 200),
                A("status_running", string.Equals(status, "running", StringComparison.OrdinalIgnoreCase)),
                A("active_agents_non_negative_integer", activeAgents)
            });
    }

    private static BlackboxValidationResult ValidatePing(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("system/ping 响应不是可解析 JSON。");
        var endpoint = GetString(root, "endpoint");
        var ok = GetBool(root, "ok");
        var resultStatus = root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object
            ? GetString(result, "status")
            : null;
        return Contract(
            response.StatusCode == 200 &&
            ok == true &&
            string.Equals(endpoint, "system/ping", StringComparison.Ordinal) &&
            string.Equals(resultStatus, "ok", StringComparison.OrdinalIgnoreCase),
            "P0-06",
            "system/ping 返回 ok=true、正确 endpoint 和 result.status=ok。",
            new[]
            {
                A("http_200", response.StatusCode == 200),
                A("ok_true", ok == true),
                A("endpoint_system_ping", string.Equals(endpoint, "system/ping", StringComparison.Ordinal)),
                A("result_status_ok", string.Equals(resultStatus, "ok", StringComparison.OrdinalIgnoreCase))
            });
    }

    private static BlackboxValidationResult ValidateUnknownAction(BlackboxResponse response)
    {
        var hasUnknown = ContainsUnknownEndpoint(response.Body);
        return Contract(
            response.StatusCode == 404 && !LooksLikeTrue(response.Body, "ok") && hasUnknown,
            "P0-07",
            "未知 action 返回预期 404 和 unknown endpoint 安全失败摘要；未把未观测写成绝对无副作用证明。",
            new[]
            {
                A("http_404", response.StatusCode == 404),
                A("ok_false_or_absent", !LooksLikeTrue(response.Body, "ok")),
                A("unknown_endpoint_error", hasUnknown)
            });
    }

    private static BlackboxValidationResult ValidateMissingDevice(BlackboxResponse response)
    {
        if (!TryParseObject(response.Body, out var root))
            return InvalidJson("缺失设备身份响应不是可解析 JSON。");
        var error = GetString(root, "error");
        var keysEmpty = SensitiveKeyValuesEmpty(root);
        var diagnostics = keysEmpty ? [] : CollectSensitiveFieldDiagnostics(root);
        return Contract(
            response.StatusCode == 400 &&
            string.Equals(error, "missing X-Device-MAC", StringComparison.OrdinalIgnoreCase) &&
            keysEmpty,
            "P0-08",
            "缺失 X-Device-MAC 时返回 400，且响应未暴露敏感配置字段。",
            new[]
            {
                A("http_400", response.StatusCode == 400),
                A("missing_device_error", string.Equals(error, "missing X-Device-MAC", StringComparison.OrdinalIgnoreCase)),
                A("sensitive_key_fields_empty", keysEmpty)
            },
            diagnostics);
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

    private static bool GetNonNegativeNumber(JsonElement root, string name) => GetNonNegativeInt(root, name);

    private static JsonElement? FindArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value : null;

    private static JsonElement? FindObject(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static bool FindIntegrityProperty(JsonElement root)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!Regex.IsMatch(property.Name, "(integrity|hash|sha|checksum)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                continue;
            if (property.Value.ValueKind is JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(property.Value.GetString()))
                return true;
            if (property.Value.ValueKind == JsonValueKind.Object && property.Value.EnumerateObject().Any())
                return true;
        }
        return false;
    }

    private static bool ContainsUnknownEndpoint(string body)
    {
        var lower = body.ToLowerInvariant();
        return (lower.Contains("unknown endpoint", StringComparison.Ordinal) ||
                lower.Contains("unknown_endpoint", StringComparison.Ordinal)) &&
               lower.Contains("unknown", StringComparison.Ordinal);
    }

    private static bool LooksLikeTrue(string body, string property)
    {
        if (!TryParseObject(body, out var root)) return false;
        return GetBool(root, property) == true;
    }

    private static bool SensitiveKeyValuesEmpty(JsonElement root)
    {
        return SensitiveKeyValuesEmptyInElement(root);
    }

    private static bool SensitiveKeyValuesEmptyInElement(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (IsNonSecretKeyMetadataField(property.Name))
                    continue;

                if (IsSensitiveFieldName(property.Name))
                {
                    if (property.Value.ValueKind is not JsonValueKind.Null &&
                        property.Value.ValueKind is not JsonValueKind.String)
                        return false;
                    if (property.Value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(property.Value.GetString()))
                        return false;
                    continue;
                }

                if (!SensitiveKeyValuesEmptyInElement(property.Value))
                    return false;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (!SensitiveKeyValuesEmptyInElement(item))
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

    private static List<string> CollectSensitiveFieldDiagnostics(JsonElement root)
    {
        var diagnostics = new List<string>();
        CollectSensitiveFieldDiagnostics(root, "$", diagnostics);
        return diagnostics;
    }

    private static void CollectSensitiveFieldDiagnostics(
        JsonElement element,
        string path,
        List<string> diagnostics)
    {
        if (diagnostics.Count >= MaxSensitiveFieldDiagnostics)
            return;

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var propertyPath = $"{path}.{SafeFieldName(property.Name)}";
                if (IsNonSecretKeyMetadataField(property.Name))
                    continue;

                if (IsSensitiveFieldName(property.Name))
                {
                    if (!IsEmptySensitiveValue(property.Value))
                    {
                        diagnostics.Add($"sensitive_field:{propertyPath};kind={DescribeValueKind(property.Value)}");
                        if (diagnostics.Count >= MaxSensitiveFieldDiagnostics)
                            return;
                    }
                    continue;
                }

                CollectSensitiveFieldDiagnostics(property.Value, propertyPath, diagnostics);
                if (diagnostics.Count >= MaxSensitiveFieldDiagnostics)
                    return;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                CollectSensitiveFieldDiagnostics(item, $"{path}[{index}]", diagnostics);
                if (diagnostics.Count >= MaxSensitiveFieldDiagnostics)
                    return;
                index++;
            }
        }
    }

    private static bool IsEmptySensitiveValue(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ||
        (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));

    private static string DescribeValueKind(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? "empty_string" : "non_empty_string",
            JsonValueKind.Null => "null",
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.Number => "number",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            _ => "unknown"
        };

    private static string SafeFieldName(string name)
    {
        var safe = Regex.Replace(name, "[^A-Za-z0-9_.-]", "_");
        return safe.Length <= 64 ? safe : safe[..64];
    }
}
