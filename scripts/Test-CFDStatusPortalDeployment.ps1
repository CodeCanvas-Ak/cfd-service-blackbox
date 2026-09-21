[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Uri] $PortalBaseUri,
    [switch] $AllowLoopbackHttp,
    [string] $TestMachineHost,
    [switch] $ExpectSourceUnavailable,
    [ValidateRange(1, 30)]
    [int] $SourceUnavailableTimeoutSeconds = 30,
    [ValidateRange(1, 60)]
    [int] $RequestTimeoutSeconds = 10
)

$ErrorActionPreference = 'Stop'
$fixedCheckKeys = @(
    'service-entry',
    'install-update',
    'agent-command',
    'executor',
    'command-isolation',
    'ai-session',
    'ai-service-connectivity',
    'skill-package'
)
$validStates = @('HEALTHY', 'CHECKING', 'ATTENTION', 'UNKNOWN')

Add-Type -AssemblyName System.Net.Http

if (-not $PortalBaseUri.IsAbsoluteUri) {
    throw 'PortalBaseUri must be an absolute URI.'
}
if ($PortalBaseUri.UserInfo -or $PortalBaseUri.Query -or $PortalBaseUri.Fragment -or $PortalBaseUri.AbsolutePath -ne '/') {
    throw 'PortalBaseUri must contain only the portal origin and a trailing slash.'
}
if ($PortalBaseUri.Scheme -ne 'https') {
    if (-not $AllowLoopbackHttp -or $PortalBaseUri.Scheme -ne 'http' -or $PortalBaseUri.Host -ne '127.0.0.1') {
        throw 'PortalBaseUri must use HTTPS. HTTP is allowed only for explicit 127.0.0.1 self-test with -AllowLoopbackHttp.'
    }
}

function Assert-Condition([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw "Status portal deployment validation failed: $Message" }
}

function Assert-ExactProperties($Object, [string[]] $Expected, [string] $Context) {
    Assert-Condition ($null -ne $Object) "$Context is missing"
    $actual = @($Object.PSObject.Properties | ForEach-Object { $_.Name })
    $missing = @($Expected | Where-Object { $actual -notcontains $_ })
    $extra = @($actual | Where-Object { $Expected -notcontains $_ })
    Assert-Condition ($missing.Count -eq 0) "$Context is missing properties: $($missing -join ', ')"
    Assert-Condition ($extra.Count -eq 0) "$Context contains non-public properties: $($extra -join ', ')"
}

function Assert-NoSensitiveContent([string] $Json, [string] $Context) {
    $forbiddenProperty = '(?i)"(?:run_id|scenario_id|batch_id|case_id|monitor_request_id|monitor_profile_id|http_status|observed_code|evidence_url|authorization|fingerprint|prompt|token|hash|path|endpoint|device|credential|cookie)"\s*:'
    $forbiddenValue = '(?i)(?:https?://|/api/|/runtime/|[a-z]:\\|\\\\|bearer\s+|sha256:|xza000766616|[a-f0-9]{64}|\bat\s+[a-z0-9_.]+\([^\r\n]*:\d+\))'
    Assert-Condition ($Json -notmatch $forbiddenProperty) "$Context exposes a forbidden technical property"
    Assert-Condition ($Json -notmatch $forbiddenValue) "$Context appears to expose a URL, path, credential, hash, host, or stack trace"
}

$handler = New-Object System.Net.Http.HttpClientHandler
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$handler.UseProxy = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds($RequestTimeoutSeconds)
$client.DefaultRequestHeaders.UserAgent.ParseAdd('CFDServiceBlackbox-StatusPortal-DeploymentCheck/1.0')

function Send-PortalRequest([string] $Method, [string] $Path) {
    $requestUri = New-Object Uri($PortalBaseUri, $Path.TrimStart('/'))
    $request = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Method)), $requestUri)
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $hasSetCookie = $response.Headers.Contains('Set-Cookie') -or $response.Content.Headers.Contains('Set-Cookie')
            return [pscustomobject]@{
                StatusCode = [int] $response.StatusCode
                Body = $body
                HasSetCookie = $hasSetCookie
                ContentType = if ($response.Content.Headers.ContentType) { $response.Content.Headers.ContentType.MediaType } else { $null }
            }
        }
        finally {
            $response.Dispose()
        }
    }
    finally {
        $request.Dispose()
    }
}

function Read-PublicJson([string] $Path, [string] $Context) {
    $response = Send-PortalRequest 'GET' $Path
    Assert-Condition ($response.StatusCode -eq 200) "$Context returned HTTP $($response.StatusCode), expected 200"
    Assert-Condition (-not $response.HasSetCookie) "$Context returned Set-Cookie"
    Assert-Condition ($response.ContentType -eq 'application/json') "$Context did not return application/json"
    Assert-NoSensitiveContent $response.Body $Context
    try {
        return $response.Body | ConvertFrom-Json
    }
    catch {
        throw "Status portal deployment validation failed: $Context returned invalid JSON."
    }
}

function Assert-PublicCheck($Check, [string] $ExpectedKey, [string] $Context) {
    Assert-ExactProperties $Check @('key', 'name', 'state', 'checked_at_utc', 'duration_ms', 'reason', 'recent_states', 'history_days') $Context
    Assert-Condition ([string]$Check.key -ceq $ExpectedKey) "$Context returned an unexpected check key"
    Assert-Condition ($validStates -ccontains [string]$Check.state) "$Context returned an invalid state"
    foreach ($state in @($Check.recent_states)) {
        Assert-Condition ($validStates -ccontains [string]$state) "$Context returned an invalid recent state"
    }
    Assert-Condition (@($Check.history_days).Count -eq 14) "$Context must contain fourteen history days"
    foreach ($day in @($Check.history_days)) {
        Assert-ExactProperties $day @('date', 'state', 'total_runs', 'healthy_runs', 'attention_runs', 'checking_runs', 'unknown_runs') "$Context history day"
        Assert-Condition ($validStates -ccontains [string]$day.state) "$Context returned an invalid history state"
    }
}

try {
    $overview = Read-PublicJson '/api/v1/status-overview' 'status overview'
    $quickTestStatus = Read-PublicJson '/api/quick-test/status' 'quick test status'
    Assert-ExactProperties $quickTestStatus @('available', 'retry_after_seconds') 'quick test status'
    Assert-Condition ($quickTestStatus.available -is [bool]) 'quick test status available is not boolean'
    Assert-Condition ([int]$quickTestStatus.retry_after_seconds -ge 0) 'quick test status retry_after_seconds is negative'
    Assert-ExactProperties $overview @(
        'state', 'headline', 'summary', 'source_available', 'generated_at_utc', 'source_data_at_utc',
        'valid_until_utc', 'last_complete_check_at_utc', 'covered_checks', 'total_checks',
        'recent_passed_rounds', 'recent_round_count', 'environment_ready', 'evidence_healthy',
        'recent_rounds', 'checks', 'history_days', 'history_runs'
    ) 'status overview'
    Assert-Condition ($validStates -ccontains [string]$overview.state) 'status overview returned an invalid state'
    Assert-Condition ([int]$overview.total_checks -eq 8) 'status overview total_checks is not 8'
    Assert-Condition (@($overview.history_days).Count -eq 14) 'status overview must contain fourteen history days'
    foreach ($day in @($overview.history_days)) {
        Assert-ExactProperties $day @('date', 'state', 'total_runs', 'healthy_runs', 'attention_runs', 'checking_runs', 'unknown_runs') 'status overview history day'
        Assert-Condition ($validStates -ccontains [string]$day.state) 'status overview history day returned an invalid state'
    }
    foreach ($run in @($overview.history_runs)) {
        Assert-ExactProperties $run @('started_at_utc', 'ended_at_utc', 'state', 'checks') 'status overview history run'
        Assert-Condition ($validStates -ccontains [string]$run.state) 'status overview history run returned an invalid state'
        foreach ($check in @($run.checks)) {
            Assert-ExactProperties $check @('key', 'name', 'state') 'status overview history run check'
            Assert-Condition ($fixedCheckKeys -ccontains [string]$check.key) 'status overview history run check returned an unknown key'
            Assert-Condition ($validStates -ccontains [string]$check.state) 'status overview history run check returned an invalid state'
        }
    }
    Assert-Condition (@($overview.checks).Count -eq 8) 'status overview does not contain exactly eight checks'
    $overviewKeys = @($overview.checks | ForEach-Object { [string]$_.key })
    foreach ($key in $fixedCheckKeys) {
        Assert-Condition ($overviewKeys -ccontains $key) "status overview is missing fixed check $key"
    }
    foreach ($check in @($overview.checks)) {
        Assert-PublicCheck $check ([string]$check.key) "status overview check $($check.key)"
    }
    foreach ($round in @($overview.recent_rounds)) {
        Assert-ExactProperties $round @('state', 'checked_at_utc', 'duration_ms', 'covered_checks', 'total_checks') 'recent round'
        Assert-Condition ($validStates -ccontains [string]$round.state) 'recent round returned an invalid state'
    }
    if ([string]$overview.state -ceq 'HEALTHY') {
        Assert-Condition ($overview.source_available -eq $true) 'HEALTHY requires source_available=true'
        Assert-Condition ($overview.environment_ready -eq $true) 'HEALTHY requires environment_ready=true'
        Assert-Condition ($overview.evidence_healthy -eq $true) 'HEALTHY requires evidence_healthy=true'
        Assert-Condition ([int]$overview.covered_checks -eq 8) 'HEALTHY requires eight covered checks'
        Assert-Condition (-not [string]::IsNullOrWhiteSpace([string]$overview.last_complete_check_at_utc)) 'HEALTHY requires a complete check timestamp'
        $generatedAt = [DateTimeOffset]::Parse([string]$overview.generated_at_utc)
        $validUntil = [DateTimeOffset]::Parse([string]$overview.valid_until_utc)
        Assert-Condition ($validUntil -gt $generatedAt) 'HEALTHY data is already expired at generation time'
        Assert-Condition ($validUntil -gt [DateTimeOffset]::UtcNow) 'HEALTHY data is expired at deployment validation time'
        Assert-Condition (@($overview.checks | Where-Object { [string]$_.state -cne 'HEALTHY' }).Count -eq 0) 'HEALTHY requires every check to be HEALTHY'
    }
    elseif ([string]$overview.state -ceq 'CHECKING') {
        Assert-Condition ($overview.source_available -eq $true) 'CHECKING requires source_available=true'
        Assert-Condition ($overview.environment_ready -eq $true) 'CHECKING requires environment_ready=true'
        Assert-Condition ($overview.evidence_healthy -eq $true) 'CHECKING requires evidence_healthy=true'
        Assert-Condition (@($overview.checks | Where-Object { [string]$_.state -ceq 'ATTENTION' }).Count -eq 0) 'CHECKING must not contain a known failed check'
    }

    foreach ($key in $fixedCheckKeys) {
        $detail = Read-PublicJson "/api/v1/checks/$key" "check detail $key"
        Assert-ExactProperties $detail @('key', 'name', 'state', 'checked_at_utc', 'duration_ms', 'reason', 'recent_states', 'steps', 'history_days') "check detail $key"
        Assert-Condition ([string]$detail.key -ceq $key) "check detail $key returned a different key"
        Assert-Condition ($validStates -ccontains [string]$detail.state) "check detail $key returned an invalid state"
        foreach ($state in @($detail.recent_states)) {
            Assert-Condition ($validStates -ccontains [string]$state) "check detail $key returned an invalid recent state"
        }
        foreach ($step in @($detail.steps)) {
            Assert-ExactProperties $step @('name', 'state', 'explanation', 'assertions') "check detail $key step"
            Assert-Condition ($validStates -ccontains [string]$step.state) "check detail $key returned an invalid step state"
            foreach ($assertion in @($step.assertions)) {
                Assert-ExactProperties $assertion @('label', 'state', 'explanation') "check detail $key assertion"
                Assert-Condition ($validStates -ccontains [string]$assertion.state) "check detail $key returned an invalid assertion state"
            }
        }
        Assert-Condition (@($detail.history_days).Count -eq 14) "check detail $key must contain fourteen history days"
    }

    foreach ($path in @(
        '/api/control-capability',
        '/api/runs',
        '/api/schedules',
        '/api/acceptance-batches',
        '/runtime/blackbox-runs/forbidden/result.json'
    )) {
        $response = Send-PortalRequest 'GET' $path
        Assert-Condition ($response.StatusCode -eq 404) "$path returned HTTP $($response.StatusCode), expected 404"
        Assert-Condition (-not $response.HasSetCookie) "$path returned Set-Cookie"
        Assert-NoSensitiveContent $response.Body "$path error response"
    }

    $writePaths = @(
        '/api/v1/status-overview',
        '/api/v1/checks/service-entry',
        '/api/control-capability',
        '/runtime/blackbox-runs/forbidden/result.json'
    )
    foreach ($method in @('POST', 'PUT', 'PATCH', 'DELETE')) {
        foreach ($path in $writePaths) {
            $response = Send-PortalRequest $method $path
            Assert-Condition ($response.StatusCode -eq 405) "$method $path returned HTTP $($response.StatusCode), expected 405"
            Assert-Condition (-not $response.HasSetCookie) "$method $path returned Set-Cookie"
            Assert-NoSensitiveContent $response.Body "$method $path error response"
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($TestMachineHost)) {
        Assert-Condition ($TestMachineHost -match '^[A-Za-z0-9.-]+$') 'TestMachineHost contains unsupported characters'
        foreach ($port in @(43120, 43121)) {
            $tcpClient = New-Object System.Net.Sockets.TcpClient
            try {
                $async = $tcpClient.BeginConnect($TestMachineHost, $port, $null, $null)
                $connected = $async.AsyncWaitHandle.WaitOne(2000, $false)
                if ($connected) {
                    try { $tcpClient.EndConnect($async) } catch { }
                }
                Assert-Condition (-not $tcpClient.Connected) "$TestMachineHost exposes TCP $port directly"
            }
            finally {
                $tcpClient.Close()
            }
        }
    }

    if ($ExpectSourceUnavailable) {
        $deadline = [DateTimeOffset]::UtcNow.AddSeconds($SourceUnavailableTimeoutSeconds)
        $observedUnknown = $false
        do {
            $current = Read-PublicJson '/api/v1/status-overview' 'source-unavailable polling overview'
            if ([string]$current.state -ceq 'UNKNOWN' -and $current.source_available -eq $false) {
                $observedUnknown = $true
                break
            }
            Start-Sleep -Milliseconds 500
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        Assert-Condition $observedUnknown "portal did not report UNKNOWN with source_available=false within $SourceUnavailableTimeoutSeconds seconds"
    }

    Write-Output "Status portal deployment contract passed: origin=$($PortalBaseUri.GetLeftPart([UriPartial]::Authority)); checks=8; field_acceptance=NOT_EXECUTED"
}
finally {
    $client.Dispose()
    $handler.Dispose()
}
