using System.Net.Http;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Transport;

namespace CFDServiceBlackbox.Execution;

public sealed record BlackboxCase(
    string CaseId,
    HttpMethod Method,
    string DisplayPath,
    string Description,
    Func<BlackboxOptions, BlackboxRequest> BuildRequest,
    Func<BlackboxOptions, bool>? IsAllowed = null,
    string? BlockedCode = null,
    string? BlockedMessage = null);

public static class BlackboxCaseCatalog
{
    public static IReadOnlyList<BlackboxCase> FoundationCases { get; } =
    [
        new(
            "P0-01",
            HttpMethod.Get,
            "/",
            "产品页可达",
            options => new BlackboxRequest(
                HttpMethod.Get,
                "/",
                null,
                false,
                options.RequestTimeoutSeconds)),
        new(
            "P0-02",
            HttpMethod.Get,
            "/floating.html?device_id=<TEST_DEVICE_ID>",
            "Floating 页面可达",
            options => new BlackboxRequest(
                HttpMethod.Get,
                $"/floating.html?device_id={Uri.EscapeDataString(options.TestDeviceId ?? string.Empty)}",
                null,
                false,
                options.RequestTimeoutSeconds)),
        new(
            "P0-03",
            HttpMethod.Head,
            "/static/updates/CopilotForDesign-Setup.exe",
            "Executor 安装包 HEAD 检查",
            options => new BlackboxRequest(
                HttpMethod.Head,
                "/static/updates/CopilotForDesign-Setup.exe",
                null,
                false,
                options.RequestTimeoutSeconds)),
        new(
            "P0-04",
            HttpMethod.Get,
            "/api/update/check?software=revit&current_version=1.0.12&channel=stable",
            "Stable 更新元数据",
            options => new BlackboxRequest(
                HttpMethod.Get,
                "/api/update/check?software=revit&current_version=1.0.12&channel=stable",
                null,
                true,
                options.RequestTimeoutSeconds)),
        new(
            "P0-05",
            HttpMethod.Post,
            "/api/agent/state",
            "Agent 状态",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/agent/state",
                "{}",
                true,
                options.AgentStateTimeoutSeconds)),
        new(
            "P0-06",
            HttpMethod.Post,
            "/api/agent/action",
            "system/ping",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/agent/action",
                """{"endpoint":"system/ping","params":{}}""",
                true,
                options.RequestTimeoutSeconds)),
        new(
            "P0-07",
            HttpMethod.Post,
            "/api/agent/action",
            "未知 action 安全失败",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/agent/action",
                """{"endpoint":"blackbox/unknown","params":{}}""",
                true,
                options.RequestTimeoutSeconds)),
        new(
            "P0-08",
            HttpMethod.Get,
            "/api/user/settings",
            "缺失 X-Device-MAC",
            options => new BlackboxRequest(
                HttpMethod.Get,
                "/api/user/settings",
                null,
                false,
                options.RequestTimeoutSeconds))
    ];

    public static IReadOnlyList<BlackboxCase> ReadOnlyCases { get; } =
    [
        new(
            "P1-01", HttpMethod.Post, "/api/agent/action", "system/software",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", "{\"endpoint\":\"system/software\",\"params\":{}}", true, options.RequestTimeoutSeconds),
            options => options.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new(
            "P1-02", HttpMethod.Post, "/api/agent/action", "command/list",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", "{\"endpoint\":\"command/list\",\"params\":{}}", true, options.RequestTimeoutSeconds),
            options => options.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Command 只读检查权限。"),
        new(
            "P1-03", HttpMethod.Post, "/api/agent/action", "command/search（固定 query=context）",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", "{\"endpoint\":\"command/search\",\"params\":{\"query\":\"context\"}}", true, options.RequestTimeoutSeconds),
            options => options.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Command 只读检查权限。"),
        new(
            "P1-04", HttpMethod.Post, "/api/agent/action", "command/schema（固定只读 Command）",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", $"{{\"endpoint\":\"command/schema\",\"params\":{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\"}}}}", true, options.RequestTimeoutSeconds),
            options => options.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Command 只读检查权限。"),
        new(
            "P1-05", HttpMethod.Get, "/revit-command-template.zip", "Revit Command 模板元数据",
            options => new BlackboxRequest(HttpMethod.Get, "/revit-command-template.zip", null, false, options.RequestTimeoutSeconds, CaptureBody: false))
    ];

    public static IReadOnlyList<BlackboxScenarioDefinition> Scenarios { get; } =
    [
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.Foundation,
            Title = "本机服务 Foundation 黑盒基线",
            Short = "Foundation P0-01～P0-08",
            Description = "串行执行页面、更新、Agent 和缺失身份安全失败检查；不执行 Command、AI、安装或配置写入。",
            Detail = "仅使用固定目标 allowlist 和本地脱敏证据；默认关闭目标访问。",
            CaseIds = FoundationCases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.ReadOnly,
            Title = "本机服务 P1 只读验收",
            Short = "P1-01～P1-05 只读接口",
            Description = "串行检查 Executor 软件状态、Command Registry 只读查询和 Revit Command 模板元数据；不执行 Command、不写入配置、不安装扩展。",
            Detail = "P1-03 使用固定 query=context，P1-04 使用登记的只读 Command ID；模板响应只保留大小和类型元数据。",
            CaseIds = ReadOnlyCases.Select(item => item.CaseId).ToArray(),
            Risk = "P1_READ_ONLY"
        }
    ];
}
