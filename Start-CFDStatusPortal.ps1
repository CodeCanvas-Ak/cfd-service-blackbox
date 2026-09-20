[CmdletBinding()]
param(
    [int]$StartupTimeoutSeconds = 30
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$frontendRoot = Join-Path $repoRoot 'status-portal'
$projectPath = Join-Path $repoRoot 'src\CFDServiceBlackbox.StatusPortal\CFDServiceBlackbox.StatusPortal.csproj'
$appHostPath = Join-Path $repoRoot 'src\CFDServiceBlackbox.StatusPortal\bin\Debug\net8.0\CFDServiceBlackbox.StatusPortal.exe'
$baseUrl = 'http://127.0.0.1:43121'

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw 'CFDServiceBlackbox.StatusPortal project was not found.'
}
if (-not (Test-Path -LiteralPath (Join-Path $frontendRoot 'node_modules') -PathType Container)) {
    throw 'Status portal dependencies are missing. Run npm ci --prefix .\status-portal first.'
}

$listeners = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43121 -State Listen -ErrorAction SilentlyContinue
if ($listeners) {
    $listenerList = @($listeners)
    if ($listenerList.Count -ne 1) {
        throw '127.0.0.1:43121 has multiple listeners. No process was changed.'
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
            # Readiness must stay a cheap liveness probe.  GET builds the full
            # history projection and can take longer than the startup window on
            # a cold cache; the fixed HEAD route deliberately does not do that.
            $response = Invoke-WebRequest -Uri "$baseUrl/api/v1/status-overview" -Method Head -TimeoutSec 3 -UseBasicParsing
            if ($response.StatusCode -eq 200) {
                Write-Output "CFDServiceBlackbox.StatusPortal is already online: $baseUrl"
                return
            }
        } catch {
            throw 'The existing 43121 listener belongs to this project but its public overview is not readable. No process was changed.'
        }
    }
    throw '127.0.0.1:43121 is occupied by an unknown process. No process was changed.'
}

& npm run build --prefix $frontendRoot
if ($LASTEXITCODE -ne 0) {
    throw 'Status portal frontend build failed.'
}
& dotnet build $projectPath -c Debug --nologo --verbosity quiet
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $appHostPath -PathType Leaf)) {
    throw 'CFDServiceBlackbox.StatusPortal apphost build failed.'
}

$listeners = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort 43121 -State Listen -ErrorAction SilentlyContinue
if ($listeners) {
    throw '127.0.0.1:43121 became occupied during build. Verify the listener before taking any action.'
}

$process = Start-Process -FilePath $appHostPath -WorkingDirectory $repoRoot -WindowStyle Hidden -PassThru
$deadline = (Get-Date).AddSeconds([Math]::Max(5, $StartupTimeoutSeconds))
try {
    do {
        Start-Sleep -Milliseconds 250
        try {
            $response = Invoke-WebRequest -Uri "$baseUrl/api/v1/status-overview" -Method Head -TimeoutSec 3 -UseBasicParsing
            if ($response.StatusCode -eq 200) {
                Write-Output "CFDServiceBlackbox.StatusPortal online: $baseUrl"
                return
            }
        } catch {
            # The portal may still be starting. The bounded loop only reads the
            # local public projection and never triggers a blackbox run.
        }
    } while ((Get-Date) -lt $deadline -and -not $process.HasExited)

    if ($process.HasExited) {
        throw "CFDServiceBlackbox.StatusPortal exited before readiness (exit code $($process.ExitCode))."
    }
    throw "CFDServiceBlackbox.StatusPortal did not become ready within $StartupTimeoutSeconds seconds."
}
catch {
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    throw
}
