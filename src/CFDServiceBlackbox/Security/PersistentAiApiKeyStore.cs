using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace CFDServiceBlackbox.Security;

public sealed class PersistentAiApiKeyStore : IAiApiKeyStore, IDisposable
{
    private readonly string _path;
    private readonly InMemoryAiApiKeyStore _memory = new();
    private readonly object _fileGate = new();
    public PersistentAiApiKeyStore(string runtimeRoot)
    {
        _path = Path.Combine(runtimeRoot, "ai-credentials.dpapi");
        try { if (File.Exists(_path)) _memory.Set(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser))); } catch { }
    }
    public bool HasKey => _memory.HasKey;
    public bool TryGet(out string key) => _memory.TryGet(out key);
    public void Set(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalized = key.Trim();
        var protectedValue = ProtectedData.Protect(Encoding.UTF8.GetBytes(normalized), null, DataProtectionScope.CurrentUser);
        lock (_fileGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            var temporaryPath = _path + ".tmp-" + Guid.NewGuid().ToString("N");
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

                if (File.Exists(_path))
                    File.Replace(temporaryPath, _path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                else
                    File.Move(temporaryPath, _path);

                // Expose the key in memory only after the durable update has
                // succeeded, so callers can safely retry after an I/O error.
                _memory.Set(normalized);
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
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
        }
    }
    public void Dispose() { _memory.Dispose(); }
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
