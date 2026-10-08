using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace CFDServiceBlackbox.Security;

public sealed class PersistentAiApiKeyStore : IAiApiKeyStore, IDisposable
{
    private readonly string _openAiPath;
    private readonly string _deepSeekPath;
    private readonly InMemoryAiApiKeyStore _memory = new();
    private readonly object _fileGate = new();

    public PersistentAiApiKeyStore(string runtimeRoot)
    {
        _openAiPath = Path.Combine(runtimeRoot, "ai-credentials.dpapi");
        _deepSeekPath = Path.Combine(runtimeRoot, "ai-credentials-deepseek.dpapi");
        Load(AiApiKeyProvider.OpenAi, _openAiPath);
        Load(AiApiKeyProvider.DeepSeek, _deepSeekPath);
    }

    public bool HasKey => _memory.HasKey;
    public bool HasKeyFor(AiApiKeyProvider provider) => _memory.HasKeyFor(provider);
    public bool TryGet(out string key) => _memory.TryGet(out key);
    public bool TryGetFor(AiApiKeyProvider provider, out string key) => _memory.TryGetFor(provider, out key);
    public void Set(string key) => SetFor(AiApiKeyProvider.OpenAi, key);

    public void SetFor(AiApiKeyProvider provider, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalized = key.Trim();
        var protectedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes(normalized), null, DataProtectionScope.CurrentUser);
        var path = PathFor(provider);
        lock (_fileGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    options: FileOptions.WriteThrough))
                {
                    stream.Write(protectedValue, 0, protectedValue.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException("DPAPI API Key persistence requires Windows.");

                if (File.Exists(path))
                    File.Replace(temporaryPath, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                else
                    File.Move(temporaryPath, path);

                // Expose the key in memory only after the durable update has
                // succeeded, so callers can safely retry after an I/O error.
                _memory.SetFor(provider, normalized);
            }
            finally
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            }
        }
    }
    public void Clear()
    {
        lock (_fileGate)
        {
            _memory.Clear();
            Delete(_openAiPath);
            Delete(_deepSeekPath);
        }
    }

    public void ClearFor(AiApiKeyProvider provider)
    {
        lock (_fileGate)
        {
            _memory.ClearFor(provider);
            Delete(PathFor(provider));
        }
    }

    public void Dispose() { _memory.Dispose(); }

    private void Load(AiApiKeyProvider provider, string path)
    {
        try
        {
            if (File.Exists(path))
                _memory.SetFor(provider, Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)));
        }
        catch { }
    }

    private string PathFor(AiApiKeyProvider provider) => provider switch
    {
        AiApiKeyProvider.OpenAi => _openAiPath,
        AiApiKeyProvider.DeepSeek => _deepSeekPath,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "未知 AI Key 提供方。")
    };

    private static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}

internal enum DataProtectionScope { CurrentUser = 0, LocalMachine = 1 }
internal static class ProtectedData
{
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CryptProtectData(ref Blob data, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] private static extern bool CryptUnprotectData(ref Blob data, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [StructLayout(LayoutKind.Sequential)] internal struct Blob { public int cbData; public IntPtr pbData; }
    public static byte[] Protect(byte[] value, byte[]? _, DataProtectionScope __) => Transform(value, true);
    public static byte[] Unprotect(byte[] value, byte[]? _, DataProtectionScope __) => Transform(value, false);
    private static byte[] Transform(byte[] value, bool protect) { var input = new Blob { cbData=value.Length, pbData=Marshal.AllocHGlobal(value.Length) }; Marshal.Copy(value,0,input.pbData,value.Length); try { Blob output; if (!(protect ? CryptProtectData(ref input,null,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,0,out output) : CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,0,out output))) throw new SecurityException("DPAPI failed"); var result=new byte[output.cbData]; Marshal.Copy(output.pbData,result,0,result.Length); Marshal.FreeHGlobal(output.pbData); return result; } finally { Marshal.FreeHGlobal(input.pbData); } }
}
