using System.Text.Json;
using System.Text.Json.Serialization;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;
using CFDServiceBlackbox.Security;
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
    public const string CanonicalSetupPath = RevitReleaseContract.CanonicalSetupPath;
    public const string CompatibleDownloadPagePath = "/downloads/revit/production/";
    public const string CompatibleSetupPath = RevitReleaseContract.CompatibleSetupPath;
    public const string CompatibleOtherSetupPath = RevitReleaseContract.CompatibleOtherSetupPath;
    public const string CanonicalUpdatePath = RevitReleaseContract.CanonicalUpdatePath;

    private static BlackboxRequest Get(string path, BlackboxOptions options, BlackboxAuthority authority = BlackboxAuthority.ApprovedFqdn) =>
        new(HttpMethod.Get, path, null, false, options.RequestTimeoutSeconds, Authority: authority);

    // Each registered model has its own terminal result while sharing the same
    // fixed, no-tool probe.
    public static IReadOnlyDictionary<string, (string Model, string? Effort, AiApiKeyProvider CredentialProvider)> AiConnectivityModels { get; } =
        new Dictionary<string, (string, string?, AiApiKeyProvider)>(StringComparer.Ordinal)
        {
            ["AI-P021-GPT-5-6-SOL"] = ("gpt-5.6-sol", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-5-6-TERRA"] = ("gpt-5.6-terra", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-5-6-LUNA"] = ("gpt-5.6-luna", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-6-ASTRA"] = ("gpt-6-astra", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-6-SOL"] = ("gpt-6-sol", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-6-LUNA"] = ("gpt-6-luna", "low", AiApiKeyProvider.OpenAi),
            ["AI-P021-GPT-6-1-SOL"] = ("gpt-6.1-sol", "low", AiApiKeyProvider.OpenAi),
            // Keep the case id stable for historical evidence and use the
            // official V4.1 Flash Responses model id.
            ["AI-P021-DEEPSEEK"] = ("deepseek-flash", "none", AiApiKeyProvider.DeepSeek)
        };

    public static IReadOnlyList<BlackboxCase> AiConnectivityCases { get; } =
        AiConnectivityModels.Select(entry => new BlackboxCase(
            entry.Key, HttpMethod.Post, "/v1/responses", $"AI 服务连通性 · {entry.Value.Model}",
            o => new BlackboxRequest(HttpMethod.Post, "/v1/responses",
                JsonSerializer.Serialize(new
                {
                    model = entry.Value.Model,
                    input = "回复 OK",
                    // DeepSeek enables thinking by default. Explicitly turn
                    // it off for the fixed short probe so the token budget is
                    // reserved for the terminal answer.
                    max_output_tokens = entry.Value.Effort == "none" ? 32 : 64,
                    stream = false,
                    reasoning = entry.Value.Effort is null ? null : new { effort = entry.Value.Effort }
                }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }),
                false, Math.Max(o.RequestTimeoutSeconds, 90),
                CaptureBody: true, Authority: BlackboxAuthority.ApprovedAiService,
                CredentialProvider: entry.Value.CredentialProvider),
            o => o.HasAiConnectivityAccess,
            "AI_CONNECTIVITY_NOT_CONFIGURED", "未登记 Youngala Responses 入口或未启用 AI 连通性测试。"))
        .ToArray();

    public static IReadOnlyList<BlackboxCase> FoundationCases { get; } =
    [
        new("F3-P001-LANDING", HttpMethod.Get, "/", "FQDN 落地页可达", o => Get("/", o)),
        new("F3-P001-FLOATING", HttpMethod.Get, "/floating.html", "Floating 页面可达", o => Get("/floating.html", o)),
        new("F3-P002-LIVE", HttpMethod.Get, "/health/live", "目标 liveness", o => Get("/health/live", o)),
        new("F3-P002-READY", HttpMethod.Get, "/health/ready", "目标 readiness", o => Get("/health/ready", o))
    ];

    private static IReadOnlyList<BlackboxCase> AcceptanceSuiteCompatibilityFoundationCases { get; } =
    [
        new("F3-P001-SHORT-ENTRY", HttpMethod.Get, "/", "历史短主机入口一致性",
            o => new BlackboxRequest(HttpMethod.Get, "/", null, false, o.RequestTimeoutSeconds,
                Authority: BlackboxAuthority.ApprovedShortHost, ObserveDnsAlias: true)),
        new("F3-P003-AGENT-STATE", HttpMethod.Post, "/api/agent/state", "Agent Runtime 状态",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/state", "{}", true, o.AgentStateTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true)),
        new("F3-P004-PING", HttpMethod.Post, "/api/agent/action", "system/ping",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"system/ping","params":{}}""", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true)),
        new("F3-P004-UNKNOWN-ACTION", HttpMethod.Post, "/api/agent/action", "未知 Agent endpoint 安全失败",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"unknown/test","params":{}}""", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true)),
        new("F3-P005-JSON-404", HttpMethod.Get, "/api/blackbox/unknown", "未知 API 返回 JSON 404",
            o => new BlackboxRequest(HttpMethod.Get, "/api/blackbox/unknown", null, true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true))
    ];

    public static IReadOnlyList<BlackboxCase> ReleaseContractCases { get; } = BuildReleaseCases();

    public static IReadOnlyList<BlackboxCase> ExecutorReadOnlyCases { get; } =
    [
        new("E3-P010-STATUS", HttpMethod.Get, "/api/status/<TEST_DEVICE_ID>", "Executor、Revit 与 Registry 状态",
            o => new BlackboxRequest(HttpMethod.Get, $"/api/status/{Uri.EscapeDataString(o.TestDeviceId ?? string.Empty)}", null, true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new("E3-P011-REGISTRY", HttpMethod.Post, "/api/capabilities/list", "当前 Revit Command Registry 在线列表",
            o => new BlackboxRequest(HttpMethod.Post, "/api/capabilities/list", """{"software":"Revit"}""", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。")
    ];

    public static IReadOnlyList<BlackboxCase> CommandReadOnlyCases { get; } =
    [
        .. ExecutorReadOnlyCases,
        new("C3-P012-EXECUTE", HttpMethod.Post, "/api/commands/execute", "执行固定 GetCurrentDocumentInfoCommand",
            o => new BlackboxRequest(HttpMethod.Post, "/api/commands/execute",
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}", true,
                Math.Max(o.RequestTimeoutSeconds, 90),
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用固定只读 Command 测试权限。", true)
    ];

    public static IReadOnlyList<BlackboxCase> CommandConcurrencyCases { get; } =
    [
        new("CC1-PRE-STATUS", HttpMethod.Get, "/api/status/<TEST_DEVICE_ID>", "并发探测前 Executor 状态",
            o => new BlackboxRequest(HttpMethod.Get, $"/api/status/{Uri.EscapeDataString(o.TestDeviceId ?? string.Empty)}", null, true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new("CC1-PRE-REGISTRY", HttpMethod.Post, "/api/capabilities/list", "并发探测前冻结两个只读 Command",
            o => new BlackboxRequest(HttpMethod.Post, "/api/capabilities/list", """{"software":"Revit"}""", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new("CC1-FIRST", HttpMethod.Post, "/api/commands/execute", "并发探测第一个固定只读 Command",
            o => new BlackboxRequest(HttpMethod.Post, "/api/commands/execute",
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}", true,
                Math.Max(o.RequestTimeoutSeconds, 90), IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用固定只读 Command 测试权限。", true),
        new("CC1-SECOND", HttpMethod.Post, "/api/commands/execute", "并发探测第二个已批准只读 Command",
            o => new BlackboxRequest(HttpMethod.Post, "/api/commands/execute",
                $"{{\"command_id\":\"{o.AiOrchestrationSecondCommandId ?? "__SECOND_COMMAND_ID__"}\",\"args\":{{}}}}", true,
                Math.Max(o.RequestTimeoutSeconds, 90), IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowCommandTests, "SECOND_READONLY_COMMAND_NOT_APPROVED", "未登记第二个只读 Command；未发送并发请求。", true)
    ];

    public static IReadOnlyList<BlackboxCase> SseNegativeCases { get; } =
    [
        new("S2-P014-OPTIONS", HttpMethod.Options, "/api/chat/stream", "SSE OPTIONS 预检",
            o => new BlackboxRequest(HttpMethod.Options, "/api/chat/stream", null, false, o.RequestTimeoutSeconds,
                CaptureBody: false, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。"),
        new("S2-P015-EMPTY", HttpMethod.Post, "/api/chat/stream", "SSE 空请求安全终止",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{}", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。"),
        new("S2-P015-INVALID-JSON", HttpMethod.Post, "/api/chat/stream", "SSE 非法 JSON 安全终止",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{bad-json", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。")
    ];

    // The automated AI scenario is limited to the deterministic Command
    // orchestration contract. Conversation persistence remains a separate
    // manual/browser evidence track because the target does not guarantee a
    // newly-created conversation in the list API.
    public static IReadOnlyList<BlackboxCase> AiCommandOrchestrationCases { get; } =
    [
        .. ExecutorReadOnlyCases,
        new("A2-P016-ORCHESTRATION", HttpMethod.Post, "/api/chat/stream", "AI 对话串行编排两个只读 Command",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream",
                $"{{\"message\":\"仅按以下顺序执行两个只读 Revit Command：第一步 {BlackboxScenarioIds.ReadOnlyCommandId}，第二步 {o.AiOrchestrationSecondCommandId ?? "__SECOND_COMMAND_ID__"}。两个命令均使用空对象参数。不得调用第三个 Revit Command，不得修改模型。完成后简要总结文档和活动视图信息。\"}}",
                true, Math.Max(o.RequestTimeoutSeconds, 180), IncludeFloatingClientHeader: true,
                UseAuthenticatedBrowserSession: true),
            o => o.AllowAiCommandOrchestration,
            "SECOND_READONLY_COMMAND_NOT_APPROVED", "未登记第二个满足条件的只读 Command；本轮未发送 AI 请求。", true)
    ];

    public static IReadOnlyList<BlackboxCase> RevitCommandSkillPackageCases { get; } = BuildSkillPackageCases();

    public static IReadOnlyList<BlackboxCase> AgentCommandSurfaceCases { get; } =
    [
        new("ACS1-INVALID-JSON", HttpMethod.Post, "/api/agent/action", "Agent action 非法 JSON 安全失败",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", "{bad-json", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation && o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Executor/Command 只读测试权限；本轮未访问目标服务。"),
        new("ACS1-COMMAND-LIST", HttpMethod.Post, "/api/agent/action", "查询固定 Revit Command 列表",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action",
                """{"endpoint":"command/list","params":{"software":"Revit"}}""", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation && o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Executor/Command 只读测试权限；本轮未访问目标服务。"),
        new("ACS1-COMMAND-SCHEMA", HttpMethod.Post, "/api/agent/action", "查询固定只读 Command schema",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action",
                $"{{\"endpoint\":\"command/schema\",\"params\":{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\"}}}}", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true, UseAuthenticatedBrowserSession: true),
            o => o.AllowExecutorObservation && o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Executor/Command 只读测试权限；本轮未访问目标服务。"),
        new("ACS1-COMPAT-PAGE-POST", HttpMethod.Post, CompatibleDownloadPagePath, "兼容下载页拒绝 POST",
            o => new BlackboxRequest(HttpMethod.Post, CompatibleDownloadPagePath, null, false, o.RequestTimeoutSeconds, CaptureBody: false),
            o => o.AllowExecutorObservation && o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Executor/Command 只读测试权限；本轮未访问目标服务。"),
        new("ACS1-COMPAT-OTHER-FILE-404", HttpMethod.Get, CompatibleOtherSetupPath, "兼容 Setup 路径拒绝未知文件名",
            o => Get(CompatibleOtherSetupPath, o),
            o => o.AllowExecutorObservation && o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用 Executor/Command 只读测试权限；本轮未访问目标服务。")
    ];

    public static IReadOnlyList<BlackboxCase> AcceptanceSuiteCases { get; } =
        [.. FoundationCases, .. AcceptanceSuiteCompatibilityFoundationCases, .. ReleaseContractCases, .. CommandReadOnlyCases];

    public static IReadOnlyList<BlackboxCase> FullCheckSuiteCases { get; } =
        [.. AcceptanceSuiteCases, .. CommandConcurrencyCases, .. AiConnectivityCases, .. RevitCommandSkillPackageCases, AiCommandOrchestrationCases[^1]];

    public static IReadOnlyList<BlackboxScenarioDefinition> Scenarios { get; } =
    [
        Scenario(BlackboxScenarioIds.AcceptanceSuite, "正式服务器主线验收批次 v2", "Foundation、Release、Executor 与固定只读 Command",
            "固定主线按一个 run_id 严格串行执行；SSE 与外部人工轨道不包含在内。", AcceptanceSuiteCases,
            ["P0-01","P0-02","P0-03","P0-04","P0-05","P0-06","P0-07","P0-08","P0-09","P0-10","P0-11","P0-12"],
            "ACCEPTANCE_SUITE_FIXED_READ_ONLY", true,
            [BlackboxScenarioIds.Foundation, BlackboxScenarioIds.ReleaseContract, BlackboxScenarioIds.ExecutorReadOnly, BlackboxScenarioIds.CommandReadOnly], true),
        Scenario(BlackboxScenarioIds.FullCheckSuite, "正式服务器完整检查批次 v1", "Foundation、Release、Executor、Command 隔离、AI 与技能包",
            "八项公开检查由一个 run_id 统一编排并按组件独立执行；某一组件失败不阻断其他组件，组件内部仍遵守固定前置、串行请求、零自动重试和未知即停止。命令隔离阶段按协议并发发出两个请求，SSE 负例和认证浏览器 UI 仍保持独立轨道。", FullCheckSuiteCases,
            ["P0-01","P0-02","P0-03","P0-04","P0-05","P0-06","P0-07","P0-08","P0-09","P0-10","P0-11","P0-12","PLAN2-AI-01","PLAN2-6.4","PLAN2-6.5","P0-20"],
            "FULL_CHECK_SUITE_FIXED_READ_ONLY", true,
            [BlackboxScenarioIds.Foundation, BlackboxScenarioIds.ReleaseContract, BlackboxScenarioIds.ExecutorReadOnly, BlackboxScenarioIds.CommandReadOnly,
                BlackboxScenarioIds.CommandConcurrency, BlackboxScenarioIds.AiCommandOrchestration, BlackboxScenarioIds.AiConnectivity, BlackboxScenarioIds.RevitCommandSkillPackage], true),
        Scenario(BlackboxScenarioIds.Foundation, "正式服务器 Foundation v3 黑盒基线", "双入口、Floating shell、health 与公开 404 基线",
            "只使用 canonical FQDN、固定路径和方法；Floating 同时校验禁止缓存边界。", FoundationCases,
            ["PLAN2-7.1"], "FOUNDATION_V3_PUBLIC_HTTP"),
        Scenario(BlackboxScenarioIds.ReleaseContract, "Revit / AutoCAD Release contract v1", "当前与历史制品、固定重定向及 production 更新通道",
            "制品仅流式验证标记、大小和摘要；正文及完整摘要不进入运行证据。", ReleaseContractCases,
            ["P0-06","P0-07","P0-08","P0-09"], "RELEASE_V1_STREAMING_READ_ONLY"),
        Scenario(BlackboxScenarioIds.ExecutorReadOnly, "Executor/Registry v3 连通性检查", "Revit 2019、Executor 在线与 Registry 9/66",
            "读取在线状态与 Registry，不比较 Executor 具体版本，不执行 Command，不保存完整 descriptor。", ExecutorReadOnlyCases,
            ["PLAN2-6.2", "PLAN2-9.1"], "EXECUTOR_V3_READ_ONLY", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.CommandReadOnly, "固定只读 Command v3 验收", "Executor/Registry 前置与固定只读执行",
            "只允许登记的 GetCurrentDocumentInfoCommand；业务值由独立 Revit Oracle 判定。", CommandReadOnlyCases,
            ["PLAN2-6.2", "PLAN2-6.3", "PLAN2-9.1"], "COMMAND_V3_FIXED_READ_ONLY", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.CommandConcurrency, "同设备只读 Command 串行隔离 v1", "近同时提交两个已批准只读 Command",
            "两个请求并发发出以观察产品侧同设备串行化；分别校验独立 request_id、终态和结果，不属于冻结 46 项兼容 suite。", CommandConcurrencyCases,
            ["PLAN2-6.5", "PLAN2-9.1"], "COMMAND_CONCURRENCY_FIXED_READ_ONLY", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.SseNegative, "SSE 安全负例 v2", "OPTIONS、空请求与非法 JSON",
            "不发送真实 Prompt，不创建正常 AI 请求。", SseNegativeCases,
            ["PLAN2-6.6", "PLAN2-9.1"], "SSE_NEGATIVE_AUTHENTICATED_BROWSER", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.AiCommandOrchestration, "AI → Command 编排", "对话中串行调用两个只读 Revit Command",
            "执行固定两 Command 编排并校验顺序、完成状态、assistant 与 terminal；会话持久化由认证浏览器人工轨道复核。", AiCommandOrchestrationCases,
            ["PLAN2-6.4", "PLAN2-9.1"], "AI_COMMAND_ORCHESTRATION_V1", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.RevitCommandSkillPackage, "Revit 命令开发技能包 v1", "固定接口下载非空 ZIP 技能包",
            "只验证已登记 canonical GET 接口的响应头、非空 ZIP 标记、大小和摘要，不执行安装。", RevitCommandSkillPackageCases,
            ["P0-20"], "SKILL_PACKAGE_V1_STREAMING_READ_ONLY"),
        Scenario(BlackboxScenarioIds.AgentCommandSurface, "Agent/Command 外部接口 v1", "固定 Agent action 与兼容下载拒绝面",
            "验证非法 JSON、Command 列表与 schema，以及兼容下载路径的方法和文件名拒绝；不接受任意 endpoint、Command ID 或请求体。",
            AgentCommandSurfaceCases,
            ["PLAN2-6.3", "PLAN2-9.1"],
            "AGENT_COMMAND_SURFACE_V1_FIXED_READ_ONLY", requiresAuthenticatedBrowserSession: true),
        Scenario(BlackboxScenarioIds.AiConnectivity, "AI 服务连通性", "Youngala Responses API 七个固定模型连通性",
            "仅发送固定短文本，验证 API Key、模型路由与 Responses 请求链路；禁用工具、联网、文件和图像能力。",
            AiConnectivityCases, ["PLAN2-AI-01"], "AI_CONNECTIVITY_RESPONSES_READ_ONLY")
    ];

    private static IReadOnlyList<BlackboxCase> BuildReleaseCases()
    {
        var cases = new List<BlackboxCase>
        {
            new("R1-P006-COMPAT-PAGE", HttpMethod.Get, CompatibleDownloadPagePath, "隐藏兼容下载页",
                o => Get(CompatibleDownloadPagePath, o)),
            new("R1-P006-SETUP-CANONICAL", HttpMethod.Get, CanonicalSetupPath, "canonical 2.0.12 Setup",
                o => Artifact(CanonicalSetupPath, o, BlackboxArtifactKind.SetupExecutable)),
            new("R1-P006-SETUP-COMPAT", HttpMethod.Get, CompatibleSetupPath, "production 2.0.12 Setup 与 canonical 字节一致",
                o => Artifact(CompatibleSetupPath, o, BlackboxArtifactKind.SetupExecutable)),
            new("R1-P007-UPDATE-ZIP", HttpMethod.Get, CanonicalUpdatePath, "canonical 2.0.12 Update ZIP",
                o => Artifact(CanonicalUpdatePath, o, BlackboxArtifactKind.UpdateZip)),
            new("R1-P008-OLD-VERSION-404", HttpMethod.Get, "/downloads/revit/2.0.5/CopilotForDesign-Setup.exe", "旧版本 Setup 固定拒绝",
                o => Get("/downloads/revit/2.0.5/CopilotForDesign-Setup.exe", o)),
            new("R1-P008-OLD-UPDATE-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.5/CopilotForDesign-Update.zip", "旧版本 Update 固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.5/CopilotForDesign-Update.zip", o)),
            new("R1-P008-FUTURE-SETUP-404", HttpMethod.Get, "/downloads/revit/2.0.13/CopilotForDesign-Setup.exe", "未来版本 Setup 固定拒绝",
                o => Get("/downloads/revit/2.0.13/CopilotForDesign-Setup.exe", o)),
            new("R1-P008-FUTURE-VERSION-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.13/CopilotForDesign-Update.zip", "未来版本 Update 固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.13/CopilotForDesign-Update.zip", o)),
            new("R1-P008-STATIC-BYPASS-404", HttpMethod.Get, "/static/updates/revit/production/2.0.12/CopilotForDesign-Update.zip", "静态旁路固定拒绝",
                o => Get("/static/updates/revit/production/2.0.12/CopilotForDesign-Update.zip", o)),
            new("R1-P008-OTHER-FILE-404", HttpMethod.Get, "/downloads/revit/2.0.12/other.exe", "其他文件名固定拒绝",
                o => Get("/downloads/revit/2.0.12/other.exe", o)),
            new("R1-P008-OTHER-UPDATE-FILE-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.12/other.zip", "其他 Update 文件名固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.12/other.zip", o)),
            new("R1-P009-UPGRADE", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.11&channel=production", "2.0.11 可升级到 2.0.12",
                o => Get("/api/update/check?software=revit&current_version=2.0.11&channel=production", o)),
            new("R1-P009-CURRENT", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.12&channel=production", "2.0.12 不重复更新",
                o => Get("/api/update/check?software=revit&current_version=2.0.12&channel=production", o)),
            new("R1-P009-NO-DOWNGRADE", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.13&channel=production", "2.0.13 不降级",
                o => Get("/api/update/check?software=revit&current_version=2.0.13&channel=production", o)),
            new("R1-P009-UNKNOWN-CHANNEL", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.5&channel=unknown", "未知通道安全失败",
                o => Get("/api/update/check?software=revit&current_version=2.0.5&channel=unknown", o)),
            new("R1-P009-UNSUPPORTED-SOFTWARE", HttpMethod.Get, "/api/update/check?software=autocad&current_version=2.0.5&channel=production", "AutoCAD production 更新信息安全隔离",
                o => Get("/api/update/check?software=autocad&current_version=2.0.5&channel=production", o))
        };
        // Probe the registered artifact URLs with non-GET methods as well, so
        // the monitor can verify the route-specific safety boundary without
        // assuming one status code or Allow header for every method.
        foreach (var endpoint in new[] { CanonicalSetupPath, CompatibleSetupPath, CanonicalUpdatePath })
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            var capturedEndpoint = endpoint;
            var capturedMethod = method;
            var kind = endpoint == CanonicalUpdatePath ? "UPDATE" :
                endpoint == CompatibleSetupPath ? "COMPAT-SETUP" : "SETUP";
            var artifactKind = endpoint == CanonicalUpdatePath
                ? BlackboxArtifactKind.UpdateZip
                : BlackboxArtifactKind.SetupExecutable;
            cases.Add(new BlackboxCase($"R1-P008-{kind}-{method.Method}", method, endpoint, $"{kind} 非 GET 安全边界 {method.Method}",
                o => new BlackboxRequest(capturedMethod, capturedEndpoint, null, false, o.RequestTimeoutSeconds,
                    CaptureBody: false, ArtifactKind: artifactKind)));
        }
        foreach (var artifact in ExternalReleaseContract.Artifacts)
        {
            cases.Add(new BlackboxCase(artifact.CaseId, HttpMethod.Get, artifact.Path, "当前或历史发布制品字节不变",
                options => Artifact(artifact.Path, options, artifact.Kind)));
            AddDownloadMethodCases(cases, artifact.Path, artifact.CaseId, artifact.Kind);
        }
        foreach (var version in ExternalReleaseContract.AutocadRedirectVersions)
        {
            var endpoint = $"/downloads/autocad/{version}/CopilotForDesign-AutoCAD-Setup.exe";
            var caseId = $"R1-AUTOCAD-LEGACY-{version.Replace('.', '-')}";
            cases.Add(new BlackboxCase(caseId, HttpMethod.Get, endpoint, "旧 AutoCAD 安装链接仅重定向到当前批准安装器",
                options => new BlackboxRequest(HttpMethod.Get, endpoint, null, false, options.RequestTimeoutSeconds, CaptureBody: false)));
            AddDownloadMethodCases(cases, endpoint, caseId, BlackboxArtifactKind.SetupExecutable);
        }
        foreach (var entry in new[] { ("UPGRADE", ExternalReleaseContract.AutocadPreviousVersion), ("CURRENT", ExternalReleaseContract.AutocadVersion), ("NO-DOWNGRADE", "1.0.10") })
        {
            var endpoint = $"/api/update/check?software=autocad&current_version={entry.Item2}&channel=production";
            cases.Add(new BlackboxCase($"R1-AUTOCAD-CHECK-{entry.Item1}", HttpMethod.Get, endpoint, "AutoCAD 1.0.9 更新信息与产品隔离",
                options => Get(endpoint, options)));
        }
        return cases;
    }

    private static void AddDownloadMethodCases(
        List<BlackboxCase> cases,
        string endpoint,
        string caseId,
        BlackboxArtifactKind artifactKind)
    {
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            cases.Add(new BlackboxCase($"R1-P008-{caseId[3..]}-{method.Method}", method, endpoint, "发布制品非 GET 安全边界",
                options => new BlackboxRequest(method, endpoint, null, false, options.RequestTimeoutSeconds,
                    CaptureBody: false, ArtifactKind: artifactKind)));
        }
    }

    private static IReadOnlyList<BlackboxCase> BuildSkillPackageCases()
    {
        const string legacyPath = "/static/revit-command-template.zip";
        var cases = new List<BlackboxCase>
        {
            new("R2-P020-SKILL-PACKAGE", HttpMethod.Get, BlackboxOptions.CanonicalSkillPackagePath, "Revit 命令开发技能包下载接口",
                o => new BlackboxRequest(HttpMethod.Get, BlackboxOptions.CanonicalSkillPackagePath, null, false,
                    o.RequestTimeoutSeconds, CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SkillPackageZip),
                o => o.HasSkillPackageMetadata, "SKILL_PACKAGE_METADATA_NOT_CONFIGURED", "未登记固定技能包路径、文件名、20160 字节长度、Content-Type 或 SHA-256；本轮未访问目标服务。")
        };
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            var captured = method;
            cases.Add(new BlackboxCase($"R2-P020-METHOD-{method.Method}", captured, BlackboxOptions.CanonicalSkillPackagePath, $"技能包拒绝 {method.Method}",
                o => new BlackboxRequest(captured, BlackboxOptions.CanonicalSkillPackagePath, null, false, o.RequestTimeoutSeconds, CaptureBody: false),
                o => o.HasSkillPackageMetadata, "SKILL_PACKAGE_METADATA_NOT_CONFIGURED", "未登记技能包 metadata；本轮未访问目标服务。"));
        }
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            var captured = method;
            cases.Add(new BlackboxCase($"R2-P020-LEGACY-{method.Method}", captured, legacyPath, $"旧技能包别名拒绝 {method.Method}",
                o => new BlackboxRequest(captured, legacyPath, null, false, o.RequestTimeoutSeconds, CaptureBody: false),
                o => o.HasSkillPackageMetadata, "SKILL_PACKAGE_METADATA_NOT_CONFIGURED", "未登记技能包 metadata；本轮未访问目标服务。"));
        }
        return cases;
    }

    private static BlackboxRequest Artifact(string path, BlackboxOptions options, BlackboxArtifactKind kind) =>
        new(HttpMethod.Get, path, null, false, options.RequestTimeoutSeconds, CaptureBody: false, ArtifactKind: kind);

    private static BlackboxScenarioDefinition Scenario(
        string id, string title, string @short, string detail, IReadOnlyList<BlackboxCase> cases,
        IReadOnlyList<string> requirements, string risk, bool isSuite = false, IReadOnlyList<string>? included = null,
        bool requiresAuthenticatedBrowserSession = false) => new()
        {
            Id = id,
            ContractId = BlackboxScenarioIds.ContractId,
            RequirementIds = requirements,
            Title = title,
            Short = @short,
            Description = detail,
            Detail = "严格固定请求、零自动重试；局部通过不等于完整切流 PASS。",
            CaseIds = cases.Select(item => item.CaseId).ToArray(),
            Risk = risk,
            IsSuite = isSuite,
            IncludedScenarioIds = included ?? [],
            ExecutionSurface = requiresAuthenticatedBrowserSession
                ? BlackboxExecutionSurfaces.AuthenticatedBrowser
                : BlackboxExecutionSurfaces.StatelessHttp,
            RequiresAuthenticatedBrowserSession = requiresAuthenticatedBrowserSession
        };

    public static BlackboxScenarioDefinition? FindScenario(string? scenarioId) =>
        string.IsNullOrWhiteSpace(scenarioId)
            ? null
            : Scenarios.SingleOrDefault(item => string.Equals(item.Id, scenarioId.Trim(), StringComparison.OrdinalIgnoreCase));
}
