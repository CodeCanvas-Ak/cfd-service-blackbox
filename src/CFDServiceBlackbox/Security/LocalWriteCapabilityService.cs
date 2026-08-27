using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace CFDServiceBlackbox.Security;

public sealed record LocalWriteCapability(string Value, DateTimeOffset ExpiresAtUtc);

public sealed class LocalWriteCapabilityService
{
    public const string CookieName = "cfd-local-write";
    public const string HeaderName = "X-CFD-Control-Capability";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _capabilities = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    public LocalWriteCapabilityService(TimeProvider clock) => _clock = clock;

    public LocalWriteCapability Issue()
    {
        RemoveExpired();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var expires = _clock.GetUtcNow().Add(Lifetime);
        _capabilities[Fingerprint(token)] = expires;
        return new LocalWriteCapability(token, expires);
    }

    public bool IsValid(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return false;
        var now = _clock.GetUtcNow();
        var fingerprint = Fingerprint(token);
        if (!_capabilities.TryGetValue(fingerprint, out var expires) || expires <= now)
        {
            _capabilities.TryRemove(fingerprint, out _);
            return false;
        }
        return true;
    }

    private void RemoveExpired()
    {
        var now = _clock.GetUtcNow();
        foreach (var pair in _capabilities)
            if (pair.Value <= now)
                _capabilities.TryRemove(pair.Key, out _);
    }

    private static string Fingerprint(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
