using System.Text.Json;

namespace CFDServiceBlackbox.Storage;

/// <summary>
/// Shared policy for persisted JSON roots. A missing version is the supported
/// legacy format; explicit versions must match the current reader exactly.
/// </summary>
internal static class PersistenceSchema
{
    public const int CurrentVersion = 2;

    public static bool IsLegacyUnversioned(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Persisted JSON root must be an object.");

        if (!root.TryGetProperty("schema_version", out var version))
            return true;

        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value))
            throw new InvalidDataException("Persisted schema_version must be an integer.");
        // Explicit v1 run/state evidence remains readable but is never rewritten
        // as v2 evidence. Unknown future versions remain fail-closed.
        if (value is < 1 or > CurrentVersion)
            throw new UnsupportedPersistenceSchemaException(value, CurrentVersion);

        return false;
    }
}

internal sealed class UnsupportedPersistenceSchemaException(int actualVersion, int currentVersion)
    : Exception($"Persisted schema_version {actualVersion} is unsupported; current version is {currentVersion}.")
{
    public int ActualVersion { get; } = actualVersion;
    public int CurrentVersion { get; } = currentVersion;
}
