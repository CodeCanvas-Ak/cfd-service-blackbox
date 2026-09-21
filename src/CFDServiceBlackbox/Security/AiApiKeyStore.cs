namespace CFDServiceBlackbox.Security;

/// <summary>
/// Holds the Youngala API key behind the local control plane. The configured
/// production implementation persists it encrypted with the current Windows
/// user's DPAPI; the key is never logged or included in black-box evidence.
/// </summary>
public interface IAiApiKeyStore
{
    bool HasKey { get; }
    bool TryGet(out string key);
    void Set(string key);
    void Clear();
}

public sealed class InMemoryAiApiKeyStore : IAiApiKeyStore, IDisposable
{
    private readonly object _gate = new();
    private char[]? _key;

    public bool HasKey
    {
        get { lock (_gate) return _key is { Length: > 0 }; }
    }

    public bool TryGet(out string key)
    {
        lock (_gate)
        {
            if (_key is not { Length: > 0 })
            {
                key = string.Empty;
                return false;
            }

            key = new string(_key);
            return true;
        }
    }

    public void Set(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var next = key.Trim().ToCharArray();
        lock (_gate)
        {
            if (_key is not null) Array.Clear(_key);
            _key = next;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_key is not null)
            {
                Array.Clear(_key);
                _key = null;
            }
        }
    }

    public void Dispose() => Clear();
}
