namespace CFDServiceBlackbox.StatusPortal;

public sealed record PublicCheckDefinition(string Key, string BusinessName, string ScenarioId);

public static class PublicCheckCatalog
{
    public static IReadOnlyList<PublicCheckDefinition> All { get; } =
    [
        new("service-entry", "服务入口", "service.blackbox.foundation.v3"),
        new("install-update", "安装与更新", "service.blackbox.release-contract.v1"),
        new("agent-command", "Agent 与命令能力", "service.blackbox.agent-command-surface.v1"),
        new("executor", "Executor 连通性与注册表", "service.blackbox.executor-readonly.v3"),
        new("command-isolation", "命令隔离", "service.blackbox.command-concurrency.v1"),
        new("ai-session", "AI 会话", "service.blackbox.ai-command-orchestration.v1"),
        new("ai-service-connectivity", "AI 服务连通性", "service.blackbox.ai-service-connectivity.v1"),
        new("skill-package", "命令开发技能包", "service.blackbox.revit-command-skill-package.v1")
    ];

    public static bool Contains(string key) => All.Any(item =>
        string.Equals(item.Key, key, StringComparison.Ordinal));
}
