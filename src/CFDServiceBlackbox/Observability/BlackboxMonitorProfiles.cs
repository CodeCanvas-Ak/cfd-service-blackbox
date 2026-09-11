using CFDServiceBlackbox.Models;
using Microsoft.AspNetCore.Http;

namespace CFDServiceBlackbox.Observability;

public sealed record BlackboxMonitorScenario(string ScenarioId, string FailureStage);

public sealed record BlackboxMonitorProfile(
    string ProfileId,
    string Title,
    IReadOnlyList<BlackboxMonitorScenario> Scenarios,
    int RetryCount = 0,
    bool StopOnNonPassed = true);

public static class BlackboxMonitorProfileCatalog
{
    public const string ExternalCoreProfileId = "monitor-suite-v1";
    public const string ProfileHeaderName = "X-CFD-Monitor-Profile";
    public const string RequestIdHeaderName = "X-CFD-Monitor-Request-Id";

    public static BlackboxMonitorProfile ExternalCore { get; } = new(
        ExternalCoreProfileId,
        "外部核心能力固定监测",
        [
            new(BlackboxScenarioIds.Foundation, "入口与 Agent 基线"),
            new(BlackboxScenarioIds.ReleaseContract, "Setup/Update 下载合同"),
            new(BlackboxScenarioIds.AgentCommandSurface, "Agent/Command 外部接口"),
            new(BlackboxScenarioIds.ExecutorReadOnly, "Executor/Registry"),
            new(BlackboxScenarioIds.CommandConcurrency, "同设备 Command 串行与隔离"),
            new(BlackboxScenarioIds.AiCommandOrchestrationManaged, "AI 编排与会话恢复"),
            new(BlackboxScenarioIds.AiConnectivity, "AI 服务连通性"),
            new(BlackboxScenarioIds.RevitCommandSkillPackage, "技能包")
        ]);

    public static IReadOnlyList<BlackboxMonitorProfile> All { get; } = [ExternalCore];

    public static bool TryCreateRunContext(
        string? scenarioId,
        IHeaderDictionary headers,
        out BlackboxRunStartContext context,
        out string? error)
    {
        context = BlackboxRunStartContext.Manual;
        error = null;

        var profileValues = headers[ProfileHeaderName];
        var requestIdValues = headers[RequestIdHeaderName];
        if (profileValues.Count == 0 && requestIdValues.Count == 0)
            return true;

        if (profileValues.Count != 1 || requestIdValues.Count != 1 ||
            !string.Equals(profileValues[0], ExternalCoreProfileId, StringComparison.Ordinal) ||
            !IsMonitorRequestId(requestIdValues[0]) ||
            string.IsNullOrWhiteSpace(scenarioId) ||
            !ExternalCore.Scenarios.Any(item =>
                string.Equals(item.ScenarioId, scenarioId.Trim(), StringComparison.Ordinal)))
        {
            error = "监测来源 Header 缺失、非法，或场景不属于固定监测 profile。";
            return false;
        }

        context = new BlackboxRunStartContext(
            BlackboxRunOrigins.Monitor,
            MonitorProfileId: ExternalCoreProfileId,
            MonitorRequestId: requestIdValues[0]);
        return true;
    }

    private static bool IsMonitorRequestId(string? value) =>
        value is { Length: 36 } &&
        value.StartsWith("mon_", StringComparison.Ordinal) &&
        value.AsSpan(4).ToArray().All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
