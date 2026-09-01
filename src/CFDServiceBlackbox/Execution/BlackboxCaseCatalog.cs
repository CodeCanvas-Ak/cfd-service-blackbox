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
    public const string CanonicalSetupPath = "/downloads/revit/2.0.6/CopilotForDesign-Setup.exe";
    public const string CompatibleDownloadPagePath = "/downloads/revit/production-next/";
    public const string CompatibleSetupPath = "/downloads/revit/production-next/2.0.6/CopilotForDesign-ProductionNext-Setup.exe";
    public const string CanonicalUpdatePath = "/downloads/revit/updates/production/2.0.6/CopilotForDesign-Update.zip";

    private static BlackboxRequest Get(string path, BlackboxOptions options, BlackboxAuthority authority = BlackboxAuthority.ApprovedFqdn) =>
        new(HttpMethod.Get, path, null, false, options.RequestTimeoutSeconds, Authority: authority);

    public static IReadOnlyList<BlackboxCase> FoundationCases { get; } =
    [
        new("F3-P001-SHORT-ENTRY", HttpMethod.Get, "/", "短主机与 FQDN 指向同一批准入口",
            o => new BlackboxRequest(HttpMethod.Get, "/", null, false, o.RequestTimeoutSeconds,
                Authority: BlackboxAuthority.ApprovedShortHost, ObserveDnsAlias: true)),
        new("F3-P001-LANDING", HttpMethod.Get, "/", "FQDN 落地页可达", o => Get("/", o)),
        new("F3-P001-FLOATING", HttpMethod.Get, "/floating.html", "Floating 页面可达", o => Get("/floating.html", o)),
        new("F3-P002-LIVE", HttpMethod.Get, "/health/live", "目标 liveness", o => Get("/health/live", o)),
        new("F3-P002-READY", HttpMethod.Get, "/health/ready", "目标 readiness", o => Get("/health/ready", o)),
        new("F3-P003-AGENT-STATE", HttpMethod.Post, "/api/agent/state", "Agent Runtime 状态",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/state", "{}", true, o.AgentStateTimeoutSeconds)),
        new("F3-P004-PING", HttpMethod.Post, "/api/agent/action", "system/ping",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"system/ping","params":{}}""", true, o.RequestTimeoutSeconds)),
        new("F3-P004-UNKNOWN-ACTION", HttpMethod.Post, "/api/agent/action", "未知 Agent endpoint 安全失败",
            o => new BlackboxRequest(HttpMethod.Post, "/api/agent/action", """{"endpoint":"unknown/test","params":{}}""", true, o.RequestTimeoutSeconds)),
        new("F3-P005-JSON-404", HttpMethod.Get, "/api/blackbox/unknown", "未知 API 返回 JSON 404", o => Get("/api/blackbox/unknown", o))
    ];

    public static IReadOnlyList<BlackboxCase> ReleaseContractCases { get; } = BuildReleaseCases();

    public static IReadOnlyList<BlackboxCase> ExecutorReadOnlyCases { get; } =
    [
        new("E3-P010-STATUS", HttpMethod.Get, "/api/status/<TEST_DEVICE_ID>", "Executor、Revit 与 Registry 状态",
            o => new BlackboxRequest(HttpMethod.Get, $"/api/status/{Uri.EscapeDataString(o.TestDeviceId ?? string.Empty)}", null, true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。"),
        new("E3-P011-REGISTRY", HttpMethod.Post, "/api/capabilities/list", "当前 Revit Command Registry 在线列表",
            o => new BlackboxRequest(HttpMethod.Post, "/api/capabilities/list", """{"software":"Revit"}""", true,
                o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true),
            o => o.AllowExecutorObservation, "EXECUTOR_OBSERVATION_NOT_ENABLED", "未启用 Executor 只读观察权限。")
    ];

    public static IReadOnlyList<BlackboxCase> CommandReadOnlyCases { get; } =
    [
        .. ExecutorReadOnlyCases,
        new("C3-P012-EXECUTE", HttpMethod.Post, "/api/commands/execute", "执行固定 GetCurrentDocumentInfoCommand",
            o => new BlackboxRequest(HttpMethod.Post, "/api/commands/execute",
                $"{{\"command_id\":\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"args\":{{}}}}", true,
                Math.Max(o.RequestTimeoutSeconds, 90),
                IncludeFloatingClientHeader: true),
            o => o.AllowCommandTests, "COMMAND_TESTS_NOT_ENABLED", "未启用固定只读 Command 测试权限。", true)
    ];

    public static IReadOnlyList<BlackboxCase> SseNegativeCases { get; } =
    [
        new("S2-P014-OPTIONS", HttpMethod.Options, "/api/chat/stream", "SSE OPTIONS 预检",
            o => new BlackboxRequest(HttpMethod.Options, "/api/chat/stream", null, false, o.RequestTimeoutSeconds, CaptureBody: false),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。"),
        new("S2-P015-EMPTY", HttpMethod.Post, "/api/chat/stream", "SSE 空请求安全终止",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{}", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。"),
        new("S2-P015-INVALID-JSON", HttpMethod.Post, "/api/chat/stream", "SSE 非法 JSON 安全终止",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream", "{bad-json", true, o.RequestTimeoutSeconds,
                IncludeFloatingClientHeader: true),
            o => o.AllowSseNegativeTests, "SSE_NEGATIVE_TESTS_NOT_ENABLED", "未启用 SSE 负例测试权限。")
    ];

    public static IReadOnlyList<BlackboxCase> AiCommandOrchestrationCases { get; } =
    [
        .. ExecutorReadOnlyCases,
        new("A1-P016-ORCHESTRATION", HttpMethod.Post, "/api/chat/stream", "AI 对话串行编排两个只读 Command",
            o => new BlackboxRequest(HttpMethod.Post, "/api/chat/stream",
                $"{{\"message\":\"仅按以下顺序执行两个只读 Revit Command：第一步 {BlackboxScenarioIds.ReadOnlyCommandId}，第二步 {o.AiOrchestrationSecondCommandId ?? "__SECOND_COMMAND_ID__"}。两个命令均使用空对象参数。不得调用第三个 Revit Command，不得修改模型。完成后简要总结文档和活动视图信息。\",\"command_ids\":[\"{BlackboxScenarioIds.ReadOnlyCommandId}\",\"{o.AiOrchestrationSecondCommandId ?? "__SECOND_COMMAND_ID__"}\"]}}",
                true, Math.Max(o.RequestTimeoutSeconds, 120), IncludeFloatingClientHeader: true),
            o => o.AllowAiCommandOrchestration,
            "SECOND_READONLY_COMMAND_NOT_APPROVED", "未登记第二个满足条件的只读 Command；本轮未发送 AI 请求。", true)
        ,new("A1-P017-CONVERSATIONS", HttpMethod.Get, "/api/conversations", "AI 编排会话列表持久化",
            o => new BlackboxRequest(HttpMethod.Get, "/api/conversations", null, true, o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true),
            o => o.AllowAiCommandOrchestration,
            "SECOND_READONLY_COMMAND_NOT_APPROVED", "未登记第二个满足条件的只读 Command；未查询会话。", true)
        ,new("A1-P018-MESSAGES", HttpMethod.Get, "/api/conversations/<conversation_id>/messages", "AI 编排消息持久化",
            o => new BlackboxRequest(HttpMethod.Get, "/api/conversations/<conversation_id>/messages", null, true, o.RequestTimeoutSeconds, IncludeFloatingClientHeader: true),
            o => o.AllowAiCommandOrchestration,
            "SECOND_READONLY_COMMAND_NOT_APPROVED", "未登记第二个满足条件的只读 Command；未查询消息。", true)
    ];

    public static IReadOnlyList<BlackboxCase> RevitCommandSkillPackageCases { get; } = BuildSkillPackageCases();

    public static IReadOnlyList<BlackboxCase> AcceptanceSuiteCases { get; } =
        [.. FoundationCases, .. ReleaseContractCases, .. CommandReadOnlyCases];

    public static IReadOnlyList<BlackboxScenarioDefinition> Scenarios { get; } =
    [
        Scenario(BlackboxScenarioIds.AcceptanceSuite, "正式服务器主线验收批次 v2", "Foundation、Release、Executor 与固定只读 Command",
            "固定主线按一个 run_id 严格串行执行；SSE 与外部人工轨道不包含在内。", AcceptanceSuiteCases,
            ["P0-01","P0-02","P0-03","P0-04","P0-05","P0-06","P0-07","P0-08","P0-09","P0-10","P0-11","P0-12"],
            "ACCEPTANCE_SUITE_FIXED_READ_ONLY", true,
            [BlackboxScenarioIds.Foundation, BlackboxScenarioIds.ReleaseContract, BlackboxScenarioIds.ExecutorReadOnly, BlackboxScenarioIds.CommandReadOnly]),
        Scenario(BlackboxScenarioIds.Foundation, "正式服务器 Foundation v3 黑盒基线", "双入口、health 与 Agent HTTP 安全基线",
            "只使用固定 authority、路径、方法和请求体；DNS 证据只保留同源布尔结论。", FoundationCases,
            ["P0-01","P0-02","P0-03","P0-04","P0-05"], "FOUNDATION_V3_READ_ONLY"),
        Scenario(BlackboxScenarioIds.ReleaseContract, "Executor 2.0.6 Release contract v1", "canonical Setup、Update ZIP 与 production 更新通道",
            "制品仅流式验证标记、大小和摘要；正文及完整摘要不进入运行证据。", ReleaseContractCases,
            ["P0-06","P0-07","P0-08","P0-09"], "RELEASE_V1_STREAMING_READ_ONLY"),
        Scenario(BlackboxScenarioIds.ExecutorReadOnly, "Executor/Registry v3 前置验收", "Revit 2019、Executor 2.0.6 与 Registry 9/66",
            "读取状态与 Registry，不执行 Command，不保存完整 descriptor。", ExecutorReadOnlyCases,
            ["P0-10","P0-11"], "EXECUTOR_V3_READ_ONLY"),
        Scenario(BlackboxScenarioIds.CommandReadOnly, "固定只读 Command v3 验收", "Executor/Registry 前置与固定只读执行",
            "只允许登记的 GetCurrentDocumentInfoCommand；业务值由独立 Revit Oracle 判定。", CommandReadOnlyCases,
            ["P0-10","P0-11","P0-12"], "COMMAND_V3_FIXED_READ_ONLY"),
        Scenario(BlackboxScenarioIds.SseNegative, "SSE 安全负例 v2", "OPTIONS、空请求与非法 JSON",
            "不发送真实 Prompt，不创建正常 AI 请求。", SseNegativeCases,
            ["P0-14","P0-15"], "SSE_NEGATIVE_NO_PROMPT"),
        Scenario(BlackboxScenarioIds.AiCommandOrchestration, "AI → Command 编排 v1", "对话中串行调用两个只读 Revit Command",
            "验证固定 AI 对话请求产生两次 tool_call、命令结果、assistant 文本和 terminal 事件；第二个命令未登记时安全阻断。", AiCommandOrchestrationCases,
            ["P0-18"], "AI_COMMAND_ORCHESTRATION_V1"),
        Scenario(BlackboxScenarioIds.RevitCommandSkillPackage, "Revit 命令开发技能包 v1", "固定接口下载非空 ZIP 技能包",
            "只验证已登记 canonical GET 接口的响应头、非空 ZIP 标记、大小和摘要，不执行安装。", RevitCommandSkillPackageCases,
            ["P0-20"], "SKILL_PACKAGE_V1_STREAMING_READ_ONLY")
    ];

    private static IReadOnlyList<BlackboxCase> BuildReleaseCases()
    {
        var cases = new List<BlackboxCase>
        {
            new("R1-P006-COMPAT-PAGE", HttpMethod.Get, CompatibleDownloadPagePath, "隐藏兼容下载页",
                o => Get(CompatibleDownloadPagePath, o)),
            new("R1-P006-SETUP-CANONICAL", HttpMethod.Get, CanonicalSetupPath, "canonical 2.0.6 Setup",
                o => Artifact(CanonicalSetupPath, o, BlackboxArtifactKind.SetupExecutable)),
            new("R1-P006-SETUP-COMPAT", HttpMethod.Get, CompatibleSetupPath, "兼容 2.0.6 Setup 与 canonical 字节一致",
                o => Artifact(CompatibleSetupPath, o, BlackboxArtifactKind.SetupExecutable)),
            new("R1-P007-UPDATE-ZIP", HttpMethod.Get, CanonicalUpdatePath, "canonical 2.0.6 Update ZIP",
                o => Artifact(CanonicalUpdatePath, o, BlackboxArtifactKind.UpdateZip)),
            new("R1-P008-OLD-VERSION-404", HttpMethod.Get, "/downloads/revit/2.0.5/CopilotForDesign-Setup.exe", "旧版本 Setup 固定拒绝",
                o => Get("/downloads/revit/2.0.5/CopilotForDesign-Setup.exe", o)),
            new("R1-P008-OLD-UPDATE-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.5/CopilotForDesign-Update.zip", "旧版本 Update 固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.5/CopilotForDesign-Update.zip", o)),
            new("R1-P008-FUTURE-SETUP-404", HttpMethod.Get, "/downloads/revit/2.0.7/CopilotForDesign-Setup.exe", "未来版本 Setup 固定拒绝",
                o => Get("/downloads/revit/2.0.7/CopilotForDesign-Setup.exe", o)),
            new("R1-P008-FUTURE-VERSION-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.7/CopilotForDesign-Update.zip", "未来版本 Update 固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.7/CopilotForDesign-Update.zip", o)),
            new("R1-P008-STATIC-BYPASS-404", HttpMethod.Get, "/static/updates/revit/production/2.0.6/CopilotForDesign-Update.zip", "静态旁路固定拒绝",
                o => Get("/static/updates/revit/production/2.0.6/CopilotForDesign-Update.zip", o)),
            new("R1-P008-OTHER-FILE-404", HttpMethod.Get, "/downloads/revit/2.0.6/other.exe", "其他文件名固定拒绝",
                o => Get("/downloads/revit/2.0.6/other.exe", o)),
            new("R1-P008-OTHER-UPDATE-FILE-404", HttpMethod.Get, "/downloads/revit/updates/production/2.0.6/other.zip", "其他 Update 文件名固定拒绝",
                o => Get("/downloads/revit/updates/production/2.0.6/other.zip", o)),
            new("R1-P009-UPGRADE", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.5&channel=production", "2.0.5 可升级到 2.0.6",
                o => Get("/api/update/check?software=revit&current_version=2.0.5&channel=production", o)),
            new("R1-P009-CURRENT", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.6&channel=production", "2.0.6 不重复更新",
                o => Get("/api/update/check?software=revit&current_version=2.0.6&channel=production", o)),
            new("R1-P009-NO-DOWNGRADE", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.7&channel=production", "2.0.7 不降级",
                o => Get("/api/update/check?software=revit&current_version=2.0.7&channel=production", o)),
            new("R1-P009-UNKNOWN-CHANNEL", HttpMethod.Get, "/api/update/check?software=revit&current_version=2.0.5&channel=unknown", "未知通道安全失败",
                o => Get("/api/update/check?software=revit&current_version=2.0.5&channel=unknown", o)),
            new("R1-P009-UNSUPPORTED-SOFTWARE", HttpMethod.Get, "/api/update/check?software=autocad&current_version=2.0.5&channel=production", "非 Revit production 查询安全失败",
                o => Get("/api/update/check?software=autocad&current_version=2.0.5&channel=production", o))
        };
        // Both the canonical Setup and the hidden compatibility Setup are
        // download resources.  Keep the same GET-only method matrix on all
        // three fixed artifact URLs so a compatibility alias cannot become a
        // write or metadata side-channel.
        foreach (var endpoint in new[] { CanonicalSetupPath, CompatibleSetupPath, CanonicalUpdatePath })
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            var capturedEndpoint = endpoint;
            var capturedMethod = method;
            var kind = endpoint == CanonicalUpdatePath ? "UPDATE" :
                endpoint == CompatibleSetupPath ? "COMPAT-SETUP" : "SETUP";
            cases.Add(new BlackboxCase($"R1-P008-{kind}-{method.Method}", method, endpoint, $"{kind} 拒绝 {method.Method}",
                o => new BlackboxRequest(capturedMethod, capturedEndpoint, null, false, o.RequestTimeoutSeconds, CaptureBody: false)));
        }
        return cases;
    }

    private static IReadOnlyList<BlackboxCase> BuildSkillPackageCases()
    {
        var cases = new List<BlackboxCase>
        {
            new("R2-P020-SKILL-PACKAGE", HttpMethod.Get, "/<registered-skill-package-path>", "Revit 命令开发技能包下载接口",
                o => new BlackboxRequest(HttpMethod.Get, o.SkillPackagePath ?? "/", null, false,
                    o.RequestTimeoutSeconds, CaptureBody: false, ArtifactKind: BlackboxArtifactKind.SkillPackageZip),
                o => o.HasSkillPackageMetadata, "SKILL_PACKAGE_METADATA_NOT_CONFIGURED", "未登记技能包 canonical 路径、文件名或 Content-Type；本轮未访问目标服务。")
        };
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Options })
        {
            var captured = method;
            cases.Add(new BlackboxCase($"R2-P020-METHOD-{method.Method}", captured, "/<registered-skill-package-path>", $"技能包拒绝 {method.Method}",
                o => new BlackboxRequest(captured, o.SkillPackagePath ?? "/", null, false, o.RequestTimeoutSeconds, CaptureBody: false),
                o => o.HasSkillPackageMetadata, "SKILL_PACKAGE_METADATA_NOT_CONFIGURED", "未登记技能包 metadata；本轮未访问目标服务。"));
        }
        return cases;
    }

    private static BlackboxRequest Artifact(string path, BlackboxOptions options, BlackboxArtifactKind kind) =>
        new(HttpMethod.Get, path, null, false, options.RequestTimeoutSeconds, CaptureBody: false, ArtifactKind: kind);

    private static BlackboxScenarioDefinition Scenario(
        string id, string title, string @short, string detail, IReadOnlyList<BlackboxCase> cases,
        IReadOnlyList<string> requirements, string risk, bool isSuite = false, IReadOnlyList<string>? included = null) => new()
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
            IncludedScenarioIds = included ?? []
        };
}
