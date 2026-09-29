[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$deploymentScript = Join-Path $PSScriptRoot 'Test-CFDStatusPortalDeployment.ps1'
$publishScript = Join-Path $PSScriptRoot 'Publish-CFDStatusPortal.ps1'

foreach ($path in @($deploymentScript, $publishScript)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Status portal deployment tool is missing: $path"
    }
}

$publishSource = Get-Content -LiteralPath $publishScript -Raw -Encoding UTF8
foreach ($requiredPattern in @(
    "'publish', `$projectPath",
    "'-c', 'Release'",
    "'--self-contained', 'false'",
    "'-p:IsTransformWebConfigDisabled=true'",
    "field_acceptance = 'NOT_EXECUTED'",
    "-RequireVulnerabilityReport:`$FormalRelease",
    "New-SupplyChainInventory.ps1",
    "third-party-licenses.json",
    "bom.cdx.json",
    "Assert-PackagedMarkdownLinks",
    "../deployment/iis/CFDServiceBlackbox.StatusPortal.web.config.example",
    "docs/BLACKBOX.md",
    "docs/TESTING.md",
    "not bundled",
    'Refusing to overwrite an existing status portal release artifact',
    'npm run build --prefix'
)) {
    if ($publishSource -notmatch [regex]::Escape($requiredPattern)) {
        throw "Status portal publish tool is missing required contract text: $requiredPattern"
    }
}

$supplyChainSource = Get-Content -LiteralPath (Join-Path $repoRoot 'scripts\New-SupplyChainInventory.ps1') -Raw
if ($supplyChainSource -notmatch 'bom\.cdx\.json' -or $supplyChainSource -notmatch 'third-party-licenses\.json') {
    throw 'Supply-chain inventory script does not declare the required SBOM and license outputs.'
}

$httpGuardRejected = $false
try {
    & $deploymentScript -PortalBaseUri 'http://127.0.0.1:9/' -RequestTimeoutSeconds 1 | Out-Null
}
catch {
    $httpGuardRejected = $_.Exception.Message -match 'HTTPS'
}
if (-not $httpGuardRejected) {
    throw 'Deployment tool did not reject loopback HTTP without the explicit self-test switch.'
}

$reservation = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
$reservation.Start()
$port = ([System.Net.IPEndPoint]$reservation.LocalEndpoint).Port
$reservation.Stop()

$serverJob = Start-Job -ArgumentList $port -ScriptBlock {
    param([int] $Port)
    $ErrorActionPreference = 'Stop'
    $keys = @('service-entry', 'install-update', 'agent-command', 'executor', 'command-isolation', 'ai-session', 'ai-service-connectivity', 'skill-package')
    $historyDays = @(0..13 | ForEach-Object {
        [ordered]@{
            date = ([DateTimeOffset]::Parse('2026-09-07T00:00:00Z').Date.AddDays($_ - 13).ToString('yyyy-MM-dd'))
            state = 'UNKNOWN'
            total_runs = 0
            healthy_runs = 0
            attention_runs = 0
            checking_runs = 0
            unknown_runs = 0
        }
    })
    $checks = @($keys | ForEach-Object {
        [ordered]@{
            key = $_
            name = "Business $_"
            state = 'UNKNOWN'
            checked_at_utc = $null
            duration_ms = $null
            reason = 'No current source data.'
            recent_states = @()
            history_days = $historyDays
        }
    })
    $overview = [ordered]@{
        state = 'UNKNOWN'
        headline = 'Status unknown'
        summary = 'No current source data.'
        source_available = $false
        generated_at_utc = '2026-09-07T00:00:00Z'
        source_data_at_utc = $null
        valid_until_utc = $null
        last_complete_check_at_utc = $null
        covered_checks = 0
        total_checks = 8
        recent_passed_rounds = 0
        recent_round_count = 0
        environment_ready = $false
        evidence_healthy = $false
        recent_rounds = @()
        checks = $checks
        history_days = $historyDays
        history_runs = @()
    }
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $Port)
    $listener.Start()
    Write-Output "READY:$Port"
    $shutdown = $false
    try {
        while (-not $shutdown) {
            $connection = $listener.AcceptTcpClient()
            try {
                $stream = $connection.GetStream()
                $reader = New-Object System.IO.StreamReader($stream, [Text.Encoding]::ASCII, $false, 4096, $true)
                $requestLine = $reader.ReadLine()
                if ([string]::IsNullOrWhiteSpace($requestLine)) { continue }
                do { $headerLine = $reader.ReadLine() } while ($null -ne $headerLine -and $headerLine.Length -gt 0)
                $parts = $requestLine.Split(' ')
                $method = $parts[0]
                $path = ([Uri]::new("http://127.0.0.1$($parts[1])")).AbsolutePath
                $statusCode = 404
                $reason = 'Not Found'
                $headers = @{}
                $bodyObject = [ordered]@{ code = 'API_NOT_FOUND'; message = 'Not found.' }

                if ($method -eq 'GET' -and $path -eq '/__shutdown') {
                    $statusCode = 200
                    $reason = 'OK'
                    $shutdown = $true
                    $bodyObject = [ordered]@{ stopped = $true }
                }
                elseif ($method -in @('POST', 'PUT', 'PATCH', 'DELETE')) {
                    $statusCode = 405
                    $reason = 'Method Not Allowed'
                    $headers['Allow'] = 'GET, HEAD, OPTIONS'
                    $bodyObject = [ordered]@{ code = 'METHOD_NOT_ALLOWED'; message = 'Read only.' }
                }
                elseif ($method -eq 'GET' -and $path -eq '/api/v1/status-overview') {
                    $statusCode = 200
                    $reason = 'OK'
                    $bodyObject = $overview
                }
                elseif ($method -eq 'GET' -and $path -eq '/api/quick-test/status') {
                    $statusCode = 200
                    $reason = 'OK'
                    $bodyObject = [ordered]@{ available = $true; retry_after_seconds = 0 }
                }
                elseif ($method -eq 'GET' -and $path -match '^/api/v1/checks/([^/]+)$' -and $keys -ccontains $Matches[1]) {
                    $statusCode = 200
                    $reason = 'OK'
                    $key = $Matches[1]
                    $bodyObject = [ordered]@{
                        key = $key
                        name = "Business $key"
                        state = 'UNKNOWN'
                        checked_at_utc = $null
                        duration_ms = $null
                        reason = 'No current source data.'
                        recent_states = @()
                        steps = @()
                        history_days = $historyDays
                    }
                }

                $body = $bodyObject | ConvertTo-Json -Depth 8 -Compress
                $bytes = [Text.Encoding]::UTF8.GetBytes($body)
                $headerText = "HTTP/1.1 $statusCode $reason`r`nContent-Type: application/json; charset=utf-8`r`nContent-Length: $($bytes.Length)`r`nConnection: close`r`n"
                foreach ($name in $headers.Keys) { $headerText += "$name`: $($headers[$name])`r`n" }
                $headerText += "`r`n"
                $headerBytes = [Text.Encoding]::ASCII.GetBytes($headerText)
                $stream.Write($headerBytes, 0, $headerBytes.Length)
                $stream.Write($bytes, 0, $bytes.Length)
                $stream.Flush()
            }
            finally {
                $connection.Close()
            }
        }
    }
    finally {
        $listener.Stop()
    }
}

try {
    $ready = $false
    # Hosted Windows runners can take several seconds to initialize a
    # background PowerShell job; keep the fixture startup bounded but stable.
    $deadline = (Get-Date).AddSeconds(30)
    do {
        $messages = @(Receive-Job -Job $serverJob)
        if ($messages -match "READY:$port") {
            $ready = $true
            break
        }
        if ($serverJob.State -ne 'Running') { break }
        Start-Sleep -Milliseconds 100
    } while ((Get-Date) -lt $deadline)
    if (-not $ready) {
        $jobOutput = Receive-Job -Job $serverJob -ErrorAction SilentlyContinue | Out-String
        throw "Fake status portal did not start. $jobOutput"
    }

    $baseUri = "http://127.0.0.1:$port/"
    $result = & $deploymentScript `
        -PortalBaseUri $baseUri `
        -AllowLoopbackHttp `
        -ExpectSourceUnavailable `
        -SourceUnavailableTimeoutSeconds 10 `
        -RequestTimeoutSeconds 15
    if ($result -notmatch 'checks=8; field_acceptance=NOT_EXECUTED') {
        throw 'Deployment tool did not return its fixed success marker.'
    }

    Write-Output 'Status portal deployment tools offline tests passed: fake_server=true; field_acceptance=NOT_EXECUTED'
}
finally {
    if ($serverJob) {
        if ($serverJob.State -eq 'Running') {
            $shutdownClient = New-Object System.Net.Sockets.TcpClient
            try {
                $shutdownClient.Connect([System.Net.IPAddress]::Loopback, $port)
                $shutdownStream = $shutdownClient.GetStream()
                $shutdownBytes = [Text.Encoding]::ASCII.GetBytes("GET /__shutdown HTTP/1.1`r`nHost: 127.0.0.1`r`nConnection: close`r`n`r`n")
                $shutdownStream.Write($shutdownBytes, 0, $shutdownBytes.Length)
                $shutdownStream.Flush()
            }
            catch { }
            finally {
                $shutdownClient.Close()
            }
            Wait-Job -Job $serverJob -Timeout 5 -ErrorAction SilentlyContinue | Out-Null
        }
        if ($serverJob.State -eq 'Running') {
            Stop-Job -Job $serverJob -ErrorAction SilentlyContinue
        }
        Remove-Job -Job $serverJob -Force -ErrorAction SilentlyContinue
    }
}
