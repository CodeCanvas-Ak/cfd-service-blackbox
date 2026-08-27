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

        return new BlackboxRunProvenance
        {
            RunOrigin = string.Equals(context.RunOrigin, BlackboxRunOrigins.Scheduled, StringComparison.Ordinal)
                ? BlackboxRunOrigins.Scheduled
                : BlackboxRunOrigins.Manual,
            ScenarioContractId = scenarioId,
            ContractId = BlackboxScenarioIds.ContractId,
            RequirementIds = BlackboxCaseCatalog.Scenarios
                .FirstOrDefault(item => string.Equals(item.Id, scenarioId, StringComparison.OrdinalIgnoreCase))?
                .RequirementIds ?? [],
            RunnerVersion = string.IsNullOrWhiteSpace(informationalVersion)
                ? assembly.GetName().Version?.ToString() ?? "unknown"
                : informationalVersion,
            TargetAlias = options.IsApprovedTarget ? "approved-formal-server" : null,
            TargetEndpointFingerprint = options.IsApprovedTarget
                ? Fingerprint(options.TargetServiceBaseUrl)
                : null,
            DeviceFingerprint = Fingerprint(options.TestDeviceId),
            ExpectedRevitVersion = options.ExpectedRevitVersion,
            ExpectedExecutorVersion = options.ExpectedExecutorVersion,
            ScheduleId = context.ScheduleId,
            AuthorizationReferenceFingerprint = Fingerprint(context.AuthorizationReference),
            AuthorizedFromUtc = context.AuthorizedFromUtc,
            AuthorizedUntilUtc = context.AuthorizedUntilUtc
        };
    }

    private static string? Fingerprint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim()));
        return $"sha256:{Convert.ToHexString(bytes).ToLowerInvariant()[..16]}";
    }
}
