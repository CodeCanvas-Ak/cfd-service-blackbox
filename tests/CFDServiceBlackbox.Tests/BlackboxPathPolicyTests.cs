namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxPathPolicyTests
{
    [Theory]
    [InlineData("/runs/abc-123/result.json", true)]
    [InlineData("/runs/abc_123/events.jsonl", true)]
    [InlineData("/runs/abc_123/final.commit", true)]
    [InlineData("/runs/abc_123/", false)]
    [InlineData("/runs/abc_123/other.txt", false)]
    [InlineData("/runs/../secret/result.json", false)]
    [InlineData("/result.json", false)]
    public void Public_evidence_policy_is_an_exact_allowlist(string path, bool expected)
    {
        Assert.Equal(expected, BlackboxPublicEvidencePathPolicy.IsAllowed(path));
    }
}
