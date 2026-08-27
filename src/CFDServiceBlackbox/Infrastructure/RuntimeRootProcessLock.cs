using System.Security.Cryptography;
using System.Text;

namespace CFDServiceBlackbox.Infrastructure;

public sealed class RuntimeRootProcessLock : IDisposable
{
    private readonly ManualResetEventSlim _release = new(false);
    private readonly Thread _ownerThread;
    private Exception? _acquisitionFailure;
    private int _disposed;

    private RuntimeRootProcessLock(string mutexName, TimeSpan wait)
    {
        using var started = new ManualResetEventSlim(false);
        _ownerThread = new Thread(() => OwnMutex(mutexName, wait, started))
        {
            IsBackground = true,
            Name = "CFD runtime-root mutex owner"
        };
        _ownerThread.Start();
        started.Wait();
        if (_acquisitionFailure is not null)
        {
            _release.Dispose();
            throw new InvalidOperationException("Unable to acquire the runtime-root process mutex.", _acquisitionFailure);
        }
    }

    public bool Acquired { get; private set; }

    public static RuntimeRootProcessLock TryAcquire(string runtimeRoot, TimeSpan? wait = null)
    {
        if (string.IsNullOrWhiteSpace(runtimeRoot))
            throw new ArgumentException("Runtime root is required.", nameof(runtimeRoot));
        return new RuntimeRootProcessLock(BuildMutexName(runtimeRoot), wait ?? TimeSpan.Zero);
    }

    internal static string BuildMutexName(string runtimeRoot)
    {
        var normalized = Path.GetFullPath(runtimeRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows())
            normalized = normalized.ToUpperInvariant();
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        var prefix = OperatingSystem.IsWindows() ? @"Local\CFDServiceBlackbox.Runtime." : "CFDServiceBlackbox.Runtime.";
        return prefix + fingerprint;
    }

    private void OwnMutex(string mutexName, TimeSpan wait, ManualResetEventSlim started)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, mutexName);
            try { Acquired = mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { Acquired = true; }
        }
        catch (Exception ex)
        {
            _acquisitionFailure = ex;
        }
        finally
        {
            started.Set();
        }
        if (!Acquired)
        {
            mutex?.Dispose();
            return;
        }
        _release.Wait();
        mutex!.ReleaseMutex();
        mutex.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _release.Set();
        _ownerThread.Join(TimeSpan.FromSeconds(5));
        _release.Dispose();
    }
}
