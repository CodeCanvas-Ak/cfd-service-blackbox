using System.Diagnostics;

namespace CFDServiceBlackbox.Observability;

public interface IAuthenticatedMonitorRunner
{
    Task<bool> TryStartAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Starts the repository-owned authenticated browser monitor with the inherited
/// persistent profile. The monitor remains a separate, fixed SSO track.
/// </summary>
public sealed class AuthenticatedMonitorRunner : IAuthenticatedMonitorRunner
{
    private readonly string _launchDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AuthenticatedMonitorRunner(string launchDirectory)
    {
        _launchDirectory = Path.GetFullPath(launchDirectory);
    }

    public bool IsRunning { get; private set; }

    public async Task<bool> TryStartAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return false;

        Process? process = null;
        try
        {
            if (IsRunning) return false;
            var script = Path.Combine(_launchDirectory, "scripts", "Invoke-CFDAuthenticatedMonitor.mjs");
            if (!File.Exists(script)) return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = "node",
                Arguments = $"\"{script}\"",
                WorkingDirectory = _launchDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };
            startInfo.Environment["CFD_FORMAL_AUTH_MONITOR_ENABLED"] = "1";
            startInfo.Environment["CFD_FORMAL_AUTH_MONITOR_DECISION"] = "AUTHORIZED";
            process = Process.Start(startInfo);
            if (process is null) return false;
            IsRunning = true;
            _ = ObserveAsync(process);
            process = null;
            return true;
        }
        finally
        {
            process?.Dispose();
            if (!IsRunning) _gate.Release();
        }
    }

    private async Task ObserveAsync(Process process)
    {
        try { await process.WaitForExitAsync().ConfigureAwait(false); }
        catch { /* The status file remains fail-closed if the monitor exits unexpectedly. */ }
        finally
        {
            process.Dispose();
            IsRunning = false;
            _gate.Release();
        }
    }
}
