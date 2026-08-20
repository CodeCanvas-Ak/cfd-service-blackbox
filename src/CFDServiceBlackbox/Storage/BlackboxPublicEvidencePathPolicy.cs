using System.Text.RegularExpressions;

namespace CFDServiceBlackbox.Storage;

public static class BlackboxPublicEvidencePathPolicy
{
    private static readonly Regex Allowed = new(
        "^/runs/[A-Za-z0-9_-]{1,100}/(?:result\\.json|events\\.jsonl|final\\.commit)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsAllowed(string? remainingPath) =>
        !string.IsNullOrWhiteSpace(remainingPath) &&
        Allowed.IsMatch(remainingPath.Replace('\\', '/'));
}
