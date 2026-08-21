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

    public static IReadOnlyList<BlackboxCase> ExecutorReadOnlyCases { get; } =
    [
        new(
            "P0-09", HttpMethod.Get, "/api/status/<TEST_DEVICE_ID>", "Executor 在线状态",
            options => new BlackboxRequest(
                HttpMethod.Get,
                $"/api/status/{Uri.EscapeDataString(options.TestDeviceId ?? string.Empty)}",
                null,
                false,
                options.RequestTimeoutSeconds),
            options => options.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new(
            "P0-10", HttpMethod.Post, "/api/capabilities/list", "Command Registry 在线列表",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/capabilities/list",
                "{}",
                true,
                options.RequestTimeoutSeconds),
            options => options.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Command 只读检查权限。")
    ];

    public static IReadOnlyList<BlackboxCase> CommandE2ECases { get; } =
    [
        ExecutorReadOnlyCases[0],
        ExecutorReadOnlyCases[1],
        new(
            "P0-11", HttpMethod.Post, "/api/commands/execute", "只读 Command 端到端执行",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/commands/execute",
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}",
                true,
                Math.Max(options.RequestTimeoutSeconds, 90)),
            options => options.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Command 只读检查权限。")
    ];

    public static IReadOnlyList<BlackboxCase> AiCases { get; } =
    [
        new(
            "P0-12", HttpMethod.Post, "/api/chat/stream", "AI SSE 基础链路",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/chat/stream",
                $"{{\"message\":\"请只回复：测试通过\",\"conversation_id\":\"{options.TestConversationId ?? string.Empty}\"}}",
                true,
                120),
            options => options.AllowAiTests && !string.IsNullOrWhiteSpace(options.TestConversationId),
            "AI_TESTS_NOT_ENABLED",
            "未启用 AI 测试或未配置专用测试会话。")
    ];

    public static IReadOnlyList<BlackboxCase> ConversationCases { get; } =
    [
        new(
            "P0-13-list", HttpMethod.Get, "/api/conversations", "测试会话列表",
            options => new BlackboxRequest(HttpMethod.Get, "/api/conversations", null, true, options.RequestTimeoutSeconds),
            options => options.AllowAiTests && !string.IsNullOrWhiteSpace(options.TestConversationId),
            "AI_TESTS_NOT_ENABLED",
            "未启用 AI 测试或未配置专用测试会话。"),
        new(
            "P0-13-messages", HttpMethod.Get, "/api/conversations/<TEST_CONVERSATION_ID>/messages", "测试会话消息",
            options => new BlackboxRequest(
                HttpMethod.Get,
                $"/api/conversations/{Uri.EscapeDataString(options.TestConversationId ?? string.Empty)}/messages",
                null,
                true,
                options.RequestTimeoutSeconds),
            options => options.AllowAiTests && !string.IsNullOrWhiteSpace(options.TestConversationId),
            "AI_TESTS_NOT_ENABLED",
            "未启用 AI 测试或未配置专用测试会话。")
    ];

    public static IReadOnlyList<BlackboxCase> BrowserCases { get; } =
    [
        new(
            "P0-14", HttpMethod.Get, "/floating.html?device_id=<TEST_DEVICE_ID>", "Floating 页面浏览器入口",
            options => new BlackboxRequest(
                HttpMethod.Get,
                $"/floating.html?device_id={Uri.EscapeDataString(options.TestDeviceId ?? string.Empty)}",
                null,
                false,
                options.RequestTimeoutSeconds),
            options => options.AllowBrowserTests,
            "BROWSER_TESTS_NOT_ENABLED",
            "未启用 Floating 浏览器测试。")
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
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.ExecutorReadOnly,
            Title = "本机服务 Executor/Registry 前置验收",
            Short = "P0-09～P0-10 Executor 与 Registry",
            Description = "读取正式 Executor 在线状态和当前设备 Command Registry；不执行 Command、不写入配置。",
            Detail = "P0-09 使用固定设备状态路径，P0-10 只保留列表形状和在线状态摘要。",
            CaseIds = ExecutorReadOnlyCases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.CommandE2E,
            Title = "本机服务只读 Command 端到端验收",
            Short = "P0-09～P0-11 Executor 前置与只读执行",
            Description = "先确认正式 Executor/Registry 前置，再尝试固定的 non-destructive 文档信息 Command；前置失败时不发送执行请求。",
            Detail = "P0-11 固定 command_id，不接受替换 Command；Revit 项目必须由现场负责人确认可安全读取。",
            CaseIds = CommandE2ECases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_READ_ONLY_COMMAND"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.AiReadOnly,
            Title = "本机服务 AI SSE 只读验收",
            Short = "P0-12 AI SSE",
            Description = "固定无工具、无敏感信息 Prompt 的 SSE 链路检查；需要单独 AI 授权和测试会话。",
            Detail = "只记录事件类型和 terminal 结果，不保存 Prompt 或回复正文。",
            CaseIds = AiCases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_AI_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.ConversationReadOnly,
            Title = "本机服务测试会话只读验收",
            Short = "P0-13 会话查询",
            Description = "查询固定测试会话及消息摘要；依赖 AI 测试会话配置，不写入或删除会话。",
            Detail = "只记录 HTTP、数组形状和是否包含消息，不保存 Prompt 或回复正文。",
            CaseIds = ConversationCases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_CONVERSATION_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.BrowserReadOnly,
            Title = "本机服务 Floating 浏览器验收",
            Short = "P0-14 Floating 黑盒入口",
            Description = "读取 Floating 页面入口并为后续 Playwright 检查提供固定场景摘要；需要单独浏览器授权。",
            Detail = "当前场景只记录页面响应摘要；真实交互由 Playwright 使用固定 locator 另行检查。",
            CaseIds = BrowserCases.Select(item => item.CaseId).ToArray(),
            Risk = "P0_BROWSER_READ_ONLY"
        }
    ];
}
