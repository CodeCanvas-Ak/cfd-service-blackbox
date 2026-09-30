[CmdletBinding()]
param(
    [int]$StartupTimeoutSeconds = 30,
    [string]$AuthenticatedBrowserProfileDir = $env:CFD_MONITOR_PROFILE_DIR,
    [switch]$ConfigureAiKey
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$backendStarter = Join-Path $repoRoot 'Start-CFDServiceBlackboxBackend.ps1'
$portalStarter = Join-Path $repoRoot 'Start-CFDStatusPortal.ps1'

foreach ($starter in @($backendStarter, $portalStarter)) {
    if (-not (Test-Path -LiteralPath $starter -PathType Leaf)) {
        throw "Required starter was not found: $starter"
    }
}

# Normal local operation needs both processes. Each child starter validates
# listener ownership and safely reuses an already healthy project process.
& $backendStarter -StartupTimeoutSeconds $StartupTimeoutSeconds -AuthenticatedBrowserProfileDir $AuthenticatedBrowserProfileDir
& $portalStarter -StartupTimeoutSeconds $StartupTimeoutSeconds

$backendStatus = Invoke-RestMethod -Uri 'http://127.0.0.1:43120/api/status' -Method Get -TimeoutSec 3
$portalOverview = Invoke-WebRequest -Uri 'http://127.0.0.1:43121/api/v1/status-overview' -Method Head -TimeoutSec 10 -UseBasicParsing
if ($backendStatus.state -ne 'READY') {
    throw "CFDServiceBlackbox local stack verification failed: backend state is '$($backendStatus.state)'."
}
if ($portalOverview.StatusCode -ne 200) {
    throw "CFDServiceBlackbox local stack verification failed: portal readiness returned HTTP $($portalOverview.StatusCode)."
}

if ($ConfigureAiKey) {
    Start-Process "$($backendStatus.listener)/ai-credentials.html"
}

Write-Output "CFDServiceBlackbox local stack online: backend=http://127.0.0.1:43120; portal=http://127.0.0.1:43121; portal_readiness=HTTP_$($portalOverview.StatusCode)"
