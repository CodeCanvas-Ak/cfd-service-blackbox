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
    Func<BlackboxOptions, BlackboxRequest> BuildRequest);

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
        }
    ];
}
