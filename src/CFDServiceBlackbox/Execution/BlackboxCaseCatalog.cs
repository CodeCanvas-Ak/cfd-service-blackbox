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
    string? BlockedMessage = null,
    bool RequiresPreviousPassed = false);

public static class BlackboxCaseCatalog
{
    private const string SetupPath = "/downloads/revit/production-next/2.0.3/CopilotForDesign-ProductionNext-Setup.exe";

    public static IReadOnlyList<BlackboxCase> FoundationCases { get; } =
    [
        new(
            "F2-01", HttpMethod.Get, "/", "正式入口页可达",
            options => new BlackboxRequest(HttpMethod.Get, "/", null, false, options.RequestTimeoutSeconds)),
        new(
            "F2-02", HttpMethod.Get, "/floating.html", "Floating 页面可达",
            options => new BlackboxRequest(HttpMethod.Get, "/floating.html", null, false, options.RequestTimeoutSeconds)),
        new(
            "F2-03", HttpMethod.Get, "/downloads/revit/production-next/", "Executor 2.0.3 下载页可达",
            options => new BlackboxRequest(HttpMethod.Get, "/downloads/revit/production-next/", null, false, options.RequestTimeoutSeconds)),
        new(
            "F2-04", HttpMethod.Get, SetupPath, "Executor 2.0.3 固定安装包响应元数据",
            options => new BlackboxRequest(HttpMethod.Get, SetupPath, null, false, options.RequestTimeoutSeconds, CaptureBody: false)),
        new(
            "F2-05", HttpMethod.Get, "/downloads/revit/production-next/2.0.4/CopilotForDesign-ProductionNext-Setup.exe", "未知版本固定拒绝",
            options => new BlackboxRequest(HttpMethod.Get, "/downloads/revit/production-next/2.0.4/CopilotForDesign-ProductionNext-Setup.exe", null, false, options.RequestTimeoutSeconds, CaptureBody: false)),
        new(
            "F2-06", HttpMethod.Get, "/downloads/revit/production-next/2.0.3/other.exe", "未知安装包文件固定拒绝",
            options => new BlackboxRequest(HttpMethod.Get, "/downloads/revit/production-next/2.0.3/other.exe", null, false, options.RequestTimeoutSeconds, CaptureBody: false)),
        new(
            "F2-07", HttpMethod.Post, "/downloads/revit/production-next/", "下载页拒绝 POST",
            options => new BlackboxRequest(HttpMethod.Post, "/downloads/revit/production-next/", null, false, options.RequestTimeoutSeconds, CaptureBody: false)),
        new(
            "F2-08", HttpMethod.Post, SetupPath, "固定安装包拒绝 POST",
            options => new BlackboxRequest(HttpMethod.Post, SetupPath, null, false, options.RequestTimeoutSeconds, CaptureBody: false)),
        new(
            "F2-09", HttpMethod.Post, "/api/agent/state", "Agent Runtime 状态",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/state", "{}", true, options.AgentStateTimeoutSeconds)),
        new(
            "F2-10", HttpMethod.Post, "/api/agent/action", "system/ping",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"system/ping","params":{}}""", true, options.RequestTimeoutSeconds)),
        new(
            "F2-11", HttpMethod.Post, "/api/agent/action", "未知 Agent endpoint 安全失败",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"unknown/test","params":{}}""", true, options.RequestTimeoutSeconds)),
        new(
            "F2-12", HttpMethod.Post, "/api/agent/action", "非法 JSON 安全失败",
            options => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", "{bad-json", true, options.RequestTimeoutSeconds))
    ];

    public static IReadOnlyList<BlackboxCase> ExecutorReadOnlyCases { get; } =
    [
        new(
            "E2-01", HttpMethod.Get, "/api/status/<TEST_DEVICE_ID>", "Executor、Revit 与 Registry 状态",
            options => new BlackboxRequest(
                HttpMethod.Get,
                $"/api/status/{Uri.EscapeDataString(options.TestDeviceId ?? string.Empty)}",
                null,
                true,
                options.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true),
            options => options.AllowExecutorObservation,
            "EXECUTOR_OBSERVATION_NOT_ENABLED",
            "未启用 Executor 只读观察权限。"),
        new(
            "E2-02", HttpMethod.Post, "/api/capabilities/list", "当前 Revit Command Registry 在线列表",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/capabilities/list",
                """{"software":"Revit"}""",
                true,
                options.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true),
            options => options.AllowExecutorObservation,
            "EXECUTOR_OBSERVATION_NOT_ENABLED",
            "未启用 Executor 只读观察权限。")
    ];

    public static IReadOnlyList<BlackboxCase> CommandReadOnlyCases { get; } =
    [
        ExecutorReadOnlyCases[0],
        ExecutorReadOnlyCases[1],
        new(
            "C2-01", HttpMethod.Post, "/api/agent/action", "查询 Revit Command 列表",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/agent/action",
                """{"endpoint":"command/list","params":{"software":"Revit"}}""",
                true,
                options.RequestTimeoutSeconds),
            options => options.AllowCommandTests,
            "COMMAND_TESTS_NOT_ENABLED",
            "未启用固定只读 Command 测试权限。",
            RequiresPreviousPassed: true),
        new(
            "C2-02", HttpMethod.Post, "/api/agent/action", "查询固定只读 Command schema",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/agent/action",
                $"{{\"endpoint\":\"command/schema\",\"params\":{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\"}}}}",
                true,
                options.RequestTimeoutSeconds),
            options => options.AllowCommandTests,
            "COMMAND_TESTS_NOT_ENABLED",
            "未启用固定只读 Command 测试权限。",
            RequiresPreviousPassed: true),
        new(
            "C2-03", HttpMethod.Post, "/api/commands/execute", "执行固定 GetCurrentDocumentInfoCommand",
            options => new BlackboxRequest(
                HttpMethod.Post,
                "/api/commands/execute",
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}",
                true,
                Math.Max(options.RequestTimeoutSeconds, 90)),
            options => options.AllowCommandTests,
            "COMMAND_TESTS_NOT_ENABLED",
            "未启用固定只读 Command 测试权限。",
            RequiresPreviousPassed: true)
    ];

    public static IReadOnlyList<BlackboxCase> SseNegativeCases { get; } =
    [
        new(
            "S1-01", HttpMethod.Options, "/api/chat/stream", "SSE OPTIONS 预检",
            options => new BlackboxRequest(HttpMethod.Options, "/api/chat/stream", null, false, options.RequestTimeoutSeconds, CaptureBody: false),
            options => options.AllowSseNegativeTests,
            "SSE_NEGATIVE_TESTS_NOT_ENABLED",
            "未启用 SSE 负例测试权限。"),
        new(
            "S1-02", HttpMethod.Post, "/api/chat/stream", "SSE 空请求安全终止",
            options => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{}", false, options.RequestTimeoutSeconds),
            options => options.AllowSseNegativeTests,
            "SSE_NEGATIVE_TESTS_NOT_ENABLED",
            "未启用 SSE 负例测试权限。"),
        new(
            "S1-03", HttpMethod.Post, "/api/chat/stream", "SSE 非法 JSON 安全终止",
            options => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{bad-json", false, options.RequestTimeoutSeconds),
            options => options.AllowSseNegativeTests,
            "SSE_NEGATIVE_TESTS_NOT_ENABLED",
            "未启用 SSE 负例测试权限。")
    ];

    // The suite reuses CommandReadOnlyCases so E2-01/E2-02 are executed once,
    // immediately before the fixed read-only Command checks. It deliberately
    // excludes SSE, which remains a separately authorized protocol track.
    public static IReadOnlyList<BlackboxCase> AcceptanceSuiteCases { get; } =
        [.. FoundationCases, .. CommandReadOnlyCases];

    public static IReadOnlyList<BlackboxScenarioDefinition> Scenarios { get; } =
    [
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.AcceptanceSuite,
            Title = "正式服务器主线验收批次 v1",
            Short = "Foundation、Executor/Registry 与固定只读 Command",
            Description = "一次提交按固定顺序运行 17 项主线检查，并在同一 run_id 下持续保留三条轨道的结果。",
            Detail = "严格串行、自动重试为 0；未知结果停止后续请求。SSE 安全负例保持独立授权和独立运行。",
            CaseIds = AcceptanceSuiteCases.Select(item => item.CaseId).ToArray(),
            Risk = "ACCEPTANCE_SUITE_FIXED_READ_ONLY",
            IsSuite = true,
            IncludedScenarioIds =
            [
                BlackboxScenarioIds.Foundation,
                BlackboxScenarioIds.ExecutorReadOnly,
                BlackboxScenarioIds.CommandReadOnly
            ]
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.Foundation,
            Title = "正式服务器 Foundation v2 黑盒基线",
            Short = "入口、下载与 Agent HTTP 安全基线",
            Description = "串行检查正式入口、Floating、2.0.3 固定下载路径以及不触发业务操作的 Agent HTTP 成功与失败行为。",
            Detail = "只使用版本化固定路径、方法和请求体；安装包仅观察脱敏元数据，不保存二进制正文。",
            CaseIds = FoundationCases.Select(item => item.CaseId).ToArray(),
            Risk = "FOUNDATION_V2_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.ExecutorReadOnly,
            Title = "正式服务器 Executor/Registry v2 前置验收",
            Short = "Revit 2019、Executor 2.0.3 与在线 Registry",
            Description = "读取当前测试设备的正式 Executor 状态和 software=Revit 的 Command Registry；不执行 Command。",
            Detail = "需要显式 Executor 观察权限；结果仅保存字段断言和摘要，不保存完整 descriptor。",
            CaseIds = ExecutorReadOnlyCases.Select(item => item.CaseId).ToArray(),
            Risk = "EXECUTOR_V2_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.CommandReadOnly,
            Title = "正式服务器固定只读 Command v2 验收",
            Short = "Executor 前置、列表、schema 与固定只读执行",
            Description = "前置通过后查询固定 Revit Command，再执行登记的 GetCurrentDocumentInfoCommand；不接受替换 Command。",
            Detail = "需要显式 Command 权限和已批准测试项目；任一前置失败时后续请求保持 fail-closed。",
            CaseIds = CommandReadOnlyCases.Select(item => item.CaseId).ToArray(),
            Risk = "COMMAND_V2_FIXED_READ_ONLY"
        },
        new BlackboxScenarioDefinition
        {
            Id = BlackboxScenarioIds.SseNegative,
            Title = "正式服务器 SSE 安全负例 v1",
            Short = "OPTIONS、空请求与非法 JSON",
            Description = "只验证不含 Prompt 的 SSE 预检和错误终止行为；不创建正常 AI 请求。",
            Detail = "需要单独 SSE 负例权限；不保存完整错误正文、Prompt、Token 或内部堆栈。",
            CaseIds = SseNegativeCases.Select(item => item.CaseId).ToArray(),
            Risk = "SSE_NEGATIVE_NO_PROMPT"
        }
    ];
}
