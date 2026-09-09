[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$monitor = Join-Path $PSScriptRoot 'Invoke-CFDAuthenticatedMonitor.mjs'
$fixtures = Join-Path $PSScriptRoot 'AuthenticatedMonitorFixtures.test.mjs'
$package = Join-Path $repoRoot 'frontend/package.json'
$statusPath = Join-Path $repoRoot 'runtime/auth-monitor/status.json'
$statusExisted = Test-Path -LiteralPath $statusPath -PathType Leaf
$statusBytes = if ($statusExisted) { [IO.File]::ReadAllBytes($statusPath) } else { $null }

try {
if (-not (Test-Path -LiteralPath $monitor)) { throw 'Authenticated monitor script is missing.' }
if (-not (Test-Path -LiteralPath $fixtures)) { throw 'Authenticated monitor Playwright fixtures are missing.' }
$source = Get-Content -Raw -LiteralPath $monitor
foreach ($forbidden in @('/api/executor/enroll', 'storageState', 'Authorization: Bearer', 'api_key')) {
    if ($source -match [regex]::Escape($forbidden)) { throw "Authenticated monitor contains forbidden credential or enrollment behavior: $forbidden" }
}
if ($source -notmatch 'CFD_MONITOR_PROFILE_DIR' -or $source -notmatch 'launchPersistentContext') {
    throw 'Authenticated monitor must require a persistent browser profile.'
}
if ($source -notmatch '--no-proxy-server') {
    throw 'Authenticated monitor must use the fixed direct-intranet browser path.'
}
if ($source -notmatch 'xza000766616\.lhwork\.net') { throw 'Authenticated monitor must use the fixed formal authority.' }

$packageJson = Get-Content -Raw -LiteralPath $package | ConvertFrom-Json
if ($packageJson.scripts.PSObject.Properties.Name -notcontains 'monitor:auth') { throw 'frontend monitor:auth script is missing.' }

$env:CFD_FORMAL_AUTH_MONITOR_ENABLED = $null
$env:CFD_FORMAL_AUTH_MONITOR_DECISION = $null
$result = & node $monitor | ConvertFrom-Json
if ($result.result -cne 'Not configured' -or [string]::IsNullOrWhiteSpace([string]$result.redacted_summary)) {
    throw 'Authenticated monitor must fail closed when the explicit target gate is absent.'
}
$requiredFields = @(
    'schema_version', 'target_accessed', 'profile_configured', 'session_state', 'authenticated',
    'account_present', 'device_present', 'ai_request_sent', 'sse_started', 'terminal_received',
    'tool_call_detected', 'provider_or_key_input_required', 'conversation_restored'
)
foreach ($field in $requiredFields) {
    if ($result.PSObject.Properties.Name -notcontains $field) {
        throw "Authenticated monitor redacted status field is missing: $field"
    }
}
if ([int]$result.schema_version -ne 1 -or $result.target_accessed -ne $false -or
    $result.profile_configured -ne $false -or [string]$result.session_state -cne 'NOT_CHECKED' -or
    $result.authenticated -ne $false -or $result.ai_request_sent -ne $false -or
    $result.tool_call_detected -ne $false -or $result.provider_or_key_input_required -ne $false) {
    throw 'Disabled authenticated monitor must emit the fixed zero-access schema-v1 projection.'
}
if ($source -notmatch 'terminalEvent === "done"' -or $source -notmatch 'response.status === 401') {
    throw 'Authenticated monitor must reject error terminals and classify protected 401 as re-authentication required.'
}
if ($source -notmatch 'getByRole\("button", \{ name: "使用 SSO 登录", exact: true \}\)' -or
    $source -notmatch 'new URL\((?:page|candidate)\.url\(\)\)\.origin !== BASE_URL') {
    throw 'Headed first-login flow must operate the fixed SSO entry and wait for the fixed callback authority.'
}
$env:CFD_FORMAL_AUTH_MONITOR_ENABLED = '1'
$env:CFD_FORMAL_AUTH_MONITOR_DECISION = 'NOT_AUTHORIZED'
$notAuthorized = & node $monitor | ConvertFrom-Json
if ($notAuthorized.result -cne 'Not authorized' -or $notAuthorized.target_accessed -ne $false -or
    $notAuthorized.session_state -cne 'NOT_AUTHORIZED') {
    throw 'Authenticated monitor must project the explicit not-authorized gate without target access.'
}
$env:CFD_FORMAL_AUTH_MONITOR_DECISION = 'DEFERRED_BY_DESIGN'
$deferred = & node $monitor | ConvertFrom-Json
if ($deferred.result -cne 'Deferred by design' -or $deferred.target_accessed -ne $false -or
    $deferred.session_state -cne 'NOT_CHECKED') {
    throw 'Authenticated monitor must project the explicit deferred-by-design gate without target access.'
}
$env:CFD_FORMAL_AUTH_MONITOR_ENABLED = $null
$env:CFD_FORMAL_AUTH_MONITOR_DECISION = $null
& node --test $fixtures
if ($LASTEXITCODE -ne 0) { throw 'Authenticated monitor Playwright fixtures failed.' }
Write-Output 'Authenticated monitor contract self-test passed.'
}
finally {
    $env:CFD_FORMAL_AUTH_MONITOR_ENABLED = $null
    $env:CFD_FORMAL_AUTH_MONITOR_DECISION = $null
    if ($statusExisted) {
        [IO.Directory]::CreateDirectory((Split-Path -Parent $statusPath)) | Out-Null
        [IO.File]::WriteAllBytes($statusPath, $statusBytes)
    }
    elseif (Test-Path -LiteralPath $statusPath -PathType Leaf) {
        Remove-Item -LiteralPath $statusPath -Force
    }
}
