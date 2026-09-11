using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CFDServiceBlackbox.Configuration;
using CFDServiceBlackbox.Models;

namespace CFDServiceBlackbox.Execution;

internal static class BlackboxRunProvenanceFactory
{
    public static BlackboxRunProvenance Create(
        BlackboxOptions options,
        string scenarioId,
        BlackboxRunStartContext context)
    {
        var assembly = typeof(BlackboxRunProvenanceFactory).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        var runOrigin = NormalizeRunOrigin(context.RunOrigin);

        return new BlackboxRunProvenance
        {
            RunOrigin = runOrigin,
            ScenarioContractId = scenarioId,
            ContractId = BlackboxScenarioIds.ContractId,
            RequirementIds = BlackboxCaseCatalog.Scenarios
                .FirstOrDefault(item => string.Equals(item.Id, scenarioId, StringComparison.OrdinalIgnoreCase))?
                .RequirementIds ?? [],
            RunnerVersion = string.IsNullOrWhiteSpace(informationalVersion)
                ? assembly.GetName().Version?.ToString() ?? "unknown"
                : informationalVersion,
            TargetAlias = string.Equals(scenarioId, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase)
                ? (options.IsApprovedAiService ? "approved-youngala-ai" : null)
                : options.IsApprovedTarget ? "approved-formal-server" : null,
            TargetEndpointFingerprint = string.Equals(scenarioId, BlackboxScenarioIds.AiConnectivity, StringComparison.OrdinalIgnoreCase)
                ? (options.IsApprovedAiService ? Fingerprint(options.AiServiceBaseUrl) : null)
                : options.IsApprovedTarget ? Fingerprint(options.TargetServiceBaseUrl) : null,
            DeviceFingerprint = Fingerprint(options.TestDeviceId),
            ExpectedRevitVersion = options.ExpectedRevitVersion,
            ExpectedExecutorVersion = options.ExpectedExecutorVersion,
            ScheduleId = runOrigin == BlackboxRunOrigins.Scheduled ? context.ScheduleId : null,
            MonitorProfileId = runOrigin == BlackboxRunOrigins.Monitor ? context.MonitorProfileId : null,
            MonitorRequestId = runOrigin == BlackboxRunOrigins.Monitor ? context.MonitorRequestId : null,
            AuthorizationReferenceFingerprint = IsFingerprint(context.AuthorizationReferenceFingerprint)
                ? context.AuthorizationReferenceFingerprint
                : Fingerprint(context.AuthorizationReference),
            AuthorizedFromUtc = context.AuthorizedFromUtc,
            AuthorizedUntilUtc = context.AuthorizedUntilUtc
        };
    }

    private static string NormalizeRunOrigin(string? value) => value switch
    {
        BlackboxRunOrigins.Scheduled => BlackboxRunOrigins.Scheduled,
        BlackboxRunOrigins.Monitor => BlackboxRunOrigins.Monitor,
        _ => BlackboxRunOrigins.Manual
    };

    private static string? Fingerprint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim()));
        return $"sha256:{Convert.ToHexString(bytes).ToLowerInvariant()[..16]}";
    }

    private static bool IsFingerprint(string? value) =>
        value is { Length: 23 } &&
        value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value[7..].All(Uri.IsHexDigit);
}
