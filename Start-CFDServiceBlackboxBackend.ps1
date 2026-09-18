[CmdletBinding()]
param(
    [int]$StartupTimeoutSeconds = 30,
    [string]$AuthenticatedBrowserProfileDir = $env:CFD_MONITOR_PROFILE_DIR
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $repoRoot 'src\CFDServiceBlackbox\CFDServiceBlackbox.csproj'
$appHostPath = Join-Path $repoRoot 'src\CFDServiceBlackbox\bin\Debug\net8.0\CFDServiceBlackbox.exe'
$baseUrl = 'http://127.0.0.1:43120'

# Keep the backend and the standalone authenticated monitor on the same
# approved local Profile when the launcher is started from a fresh shell. The
# path is not a credential; the Profile remains outside the repository and is
# only adopted when the monitor has already recorded it as configured. An
# explicit parameter or environment variable still takes precedence.
if ([string]::IsNullOrWhiteSpace($AuthenticatedBrowserProfileDir)) {
    $defaultProfile = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'CFDServiceBlackbox\AuthMonitorProfile'
    $authStatusPath = Join-Path $repoRoot 'runtime\auth-monitor\status.json'
    if ((Test-Path -LiteralPath $defaultProfile -PathType Container) -and (Test-Path -LiteralPath $authStatusPath -PathType Leaf)) {
        try {
            $authStatus = Get-Content -LiteralPath $authStatusPath -Raw | ConvertFrom-Json
            if ($authStatus.profile_configured -eq $true) {
                $AuthenticatedBrowserProfileDir = $defaultProfile
            }
        } catch {
            # Fail closed: leave the Profile unset if the redacted monitor
            # summary cannot be read or is malformed.
        }
    }
}

if ($AuthenticatedBrowserProfileDir) {
    $resolvedProfile = [System.IO.Path]::GetFullPath($AuthenticatedBrowserProfileDir)
    $repoFullPath = [System.IO.Path]::GetFullPath($repoRoot)
    $runtimeFullPath = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'runtime'))
    if (-not [System.IO.Path]::IsPathFullyQualified($AuthenticatedBrowserProfileDir) -or
        [string]::Equals($resolvedProfile, [System.IO.Path]::GetPathRoot($resolvedProfile), [System.StringComparison]::OrdinalIgnoreCase) -or
        $resolvedProfile.StartsWith("$repoFullPath\", [System.StringComparison]::OrdinalIgnoreCase) -or
        $resolvedProfile.StartsWith("$runtimeFullPath\", [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'AuthenticatedBrowserProfileDir must be an absolute path outside the repository and runtime directories.'
    }
    $env:CFD_MONITOR_PROFILE_DIR = $resolvedProfile
}

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw 'CFDServiceBlackbox project was not found.'
}

$listeners = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
if ($listeners) {
    $listenerList = @($listeners)
    if ($listenerList.Count -ne 1) {
        throw '127.0.0.1:43120 has multiple listeners. No process was changed.'
    }
    $listenerProcess = Get-CimInstance Win32_Process -Filter "ProcessId = $($listenerList[0].OwningProcess)" -ErrorAction SilentlyContinue
    $expectedExecutable = [System.IO.Path]::GetFullPath($appHostPath)
    $actualExecutable = if ($listenerProcess -and $listenerProcess.ExecutablePath) {
        [System.IO.Path]::GetFullPath($listenerProcess.ExecutablePath)
    } else {
        $null
    }
    if ($actualExecutable -and [string]::Equals($actualExecutable, $expectedExecutable, [System.StringComparison]::OrdinalIgnoreCase)) {
        try {
            $status = Invoke-RestMethod -Uri "$baseUrl/api/status" -Method Get -TimeoutSec 3
            if ($status.state -eq 'READY') {
                if (-not $AuthenticatedBrowserProfileDir) {
                    Write-Output "CFDServiceBlackbox is already READY: $baseUrl"
                    return
                }
                # A process cannot receive a changed environment after it has
                # started.  This listener is confirmed to be our apphost, so
                # restart it once when an explicit authenticated profile was
                # supplied, allowing the transport to inherit the path.
                Stop-Process -Id $listenerList[0].OwningProcess -Force
                for ($attempt = 0; $attempt -lt 40; $attempt++) {
                    if (-not (Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue)) { break }
                    Start-Sleep -Milliseconds 100
                }
            }
            else {
                throw "The existing project backend reported state '$($status.state)' instead of READY. No process was changed."
            }
        } catch {
            throw "The existing 43120 listener belongs to this project but is not ready: $($_.Exception.Message)"
        }
    } else {
        throw '127.0.0.1:43120 is occupied by an unknown process. No process was changed.'
    }
}

& dotnet build $projectPath -c Debug --nologo --verbosity quiet
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $appHostPath -PathType Leaf)) {
    throw 'CFDServiceBlackbox apphost build failed.'
}

$listeners = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43120 -State Listen -ErrorAction SilentlyContinue
if ($listeners) {
    throw '127.0.0.1:43120 became occupied during build. Verify the listener before taking any action.'
}

$process = Start-Process -FilePath $appHostPath -WorkingDirectory $repoRoot -WindowStyle Hidden -PassThru
$deadline = (Get-Date).AddSeconds([Math]::Max(5, $StartupTimeoutSeconds))
try {
    do {
        Start-Sleep -Milliseconds 250
        try {
            $status = Invoke-RestMethod -Uri "$baseUrl/api/status" -Method Get -TimeoutSec 3
            if ($status.state -eq 'READY') {
                Write-Output "CFDServiceBlackbox READY: $baseUrl"
                return
            }
        } catch {
            # The process may still be starting; continue until the bounded
            # deadline without probing the configured target service.
        }
    } while ((Get-Date) -lt $deadline -and -not $process.HasExited)

    if ($process.HasExited) {
        throw "CFDServiceBlackbox exited before readiness (exit code $($process.ExitCode))."
    }
    throw "CFDServiceBlackbox did not become ready within $StartupTimeoutSeconds seconds."
}
catch {
    if (-not $process.HasExited) {
        # This script only stops the process it started and never an unknown
        # listener discovered above.
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    throw
}
