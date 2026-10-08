namespace CFDServiceBlackbox.Security;

public enum AiApiKeyProvider
{
    OpenAi,
    DeepSeek
}

/// <summary>
/// Holds the Youngala API key behind the local control plane. The configured
/// production implementation persists it encrypted with the current Windows
/// user's DPAPI; the key is never logged or included in black-box evidence.
/// </summary>
public interface IAiApiKeyStore
{
    bool HasKey { get; }
    bool HasKeyFor(AiApiKeyProvider provider);
    bool TryGet(out string key);
    bool TryGetFor(AiApiKeyProvider provider, out string key);
    void Set(string key);
    void SetFor(AiApiKeyProvider provider, string key);
    void Clear();
    void ClearFor(AiApiKeyProvider provider);
}

public sealed class InMemoryAiApiKeyStore : IAiApiKeyStore, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<AiApiKeyProvider, char[]> _keys = [];

    public bool HasKey => HasKeyFor(AiApiKeyProvider.OpenAi);

    public bool HasKeyFor(AiApiKeyProvider provider)
    {
        lock (_gate)
            return _keys.TryGetValue(provider, out var key) && key.Length > 0;
    }

    public bool TryGet(out string key) => TryGetFor(AiApiKeyProvider.OpenAi, out key);

    public bool TryGetFor(AiApiKeyProvider provider, out string key)
    {
        lock (_gate)
        {
            if (!_keys.TryGetValue(provider, out var value) || value.Length == 0)
            {
                key = string.Empty;
                return false;
            }

            key = new string(value);
            return true;
        }
    }

    public void Set(string key) => SetFor(AiApiKeyProvider.OpenAi, key);

    public void SetFor(AiApiKeyProvider provider, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var next = key.Trim().ToCharArray();
        lock (_gate)
        {
            if (_keys.Remove(provider, out var previous))
                Array.Clear(previous);
            _keys[provider] = next;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var key in _keys.Values)
                Array.Clear(key);
            _keys.Clear();
        }
    }

    public void ClearFor(AiApiKeyProvider provider)
    {
        lock (_gate)
        {
            if (_keys.Remove(provider, out var key))
                Array.Clear(key);
        }
    }

    public void Dispose() => Clear();
}
