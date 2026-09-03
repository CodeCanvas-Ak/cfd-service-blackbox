[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$monitorScript = Join-Path $PSScriptRoot 'Invoke-CFDBlackboxMonitor.ps1'
$pwsh = (Get-Process -Id $PID).Path

function Assert-True {
    param([bool] $Condition, [string] $Message)
    if (-not $Condition) { throw "Monitor self-test failed: $Message" }
}

function Invoke-Fixture {
    param(
        [ValidateSet('Pass', 'Disabled', 'MissingScenario', 'ProfileMismatch', 'RunFailed', 'SecretFailure', 'Timeout', 'WrongRun')]
        [string] $Fixture,
        [ValidateSet('Text', 'Json')]
        [string] $Format = 'Json'
    )

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $pwsh
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    $startInfo.Environment.Clear()
    $startInfo.Environment['SystemRoot'] = $env:SystemRoot
    $startInfo.Environment['WINDIR'] = $env:WINDIR
    $startInfo.Environment['TEMP'] = $env:TEMP
    $startInfo.Environment['TMP'] = $env:TMP
    $startInfo.Environment['CFD_BLACKBOX_MONITOR_OFFLINE_SELF_TEST'] = 'ALLOW_FIXED_FIXTURE'
    $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $monitorScript, '-OfflineFixture', $Fixture, '-OutputFormat', $Format)
    if ($null -ne $startInfo.ArgumentList) {
        foreach ($argument in $arguments) {
            [void] $startInfo.ArgumentList.Add($argument)
        }
    }
    else {
        $startInfo.Arguments = ($arguments | ForEach-Object { '"' + $_.Replace('"', '\"') + '"' }) -join ' '
    }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        [void] $process.Start()
        $stdout = $process.StandardOutput.ReadToEnd()
        $stderr = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        return [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $stdout.Trim(); Stderr = $stderr.Trim() }
    }
    finally {
        $process.Dispose()
    }
}

$pass = Invoke-Fixture -Fixture Pass
Assert-True ($pass.ExitCode -eq 0) ("passing fixture must exit zero; stdout={0}; stderr={1}" -f $pass.Stdout, $pass.Stderr)
Assert-True ([string]::IsNullOrEmpty($pass.Stderr)) 'passing fixture must not write stderr'
$passJson = $pass.Stdout | ConvertFrom-Json
Assert-True ($passJson.result -ceq 'Pass') 'passing fixture must report Pass'
Assert-True ($passJson.failure_stage -ceq '无') 'passing fixture must not report a failure stage'
Assert-True ($passJson.request_id -match '^mon_[0-9a-f]{32}$') 'request identifier must be a fresh opaque correlation value'
Assert-True ($passJson.PSObject.Properties.Name.Count -eq 6) 'JSON output must contain only the six contracted fields'

$text = Invoke-Fixture -Fixture Pass -Format Text
Assert-True ($text.ExitCode -eq 0) 'text passing fixture must exit zero'
foreach ($label in @('监测名称：', '结果：Pass', 'UTC 时间：', '请求编号：', '失败阶段：无', '脱敏摘要：')) {
    Assert-True ($text.Stdout.Contains($label)) "text output is missing $label"
}

$disabled = Invoke-Fixture -Fixture Disabled
Assert-True ($disabled.ExitCode -ne 0) 'disabled fixture must exit non-zero'
$disabledJson = $disabled.Stdout | ConvertFrom-Json
Assert-True ($disabledJson.result -ceq 'Not authorized') 'disabled fixed scenario must report Not authorized'
Assert-True ($disabledJson.failure_stage -ceq 'Executor/Registry') 'disabled scenario must identify its first stage'

$missing = Invoke-Fixture -Fixture MissingScenario
Assert-True ($missing.ExitCode -ne 0) 'missing registry entry must exit non-zero'
Assert-True (($missing.Stdout | ConvertFrom-Json).result -ceq 'Fail') 'missing registry entry must report Fail'

$profileMismatch = Invoke-Fixture -Fixture ProfileMismatch
Assert-True ($profileMismatch.ExitCode -ne 0) 'profile drift fixture must exit non-zero'
$profileMismatchJson = $profileMismatch.Stdout | ConvertFrom-Json
Assert-True ($profileMismatchJson.redacted_summary -match 'profile.*allowlist') 'profile drift must be rejected before creating runs'

$failed = Invoke-Fixture -Fixture RunFailed
Assert-True ($failed.ExitCode -ne 0) 'failed run must exit non-zero'
$failedJson = $failed.Stdout | ConvertFrom-Json
Assert-True ($failedJson.failure_stage -ceq '会话恢复') 'conversation persistence failure must identify the recovery stage'

$wrongRun = Invoke-Fixture -Fixture WrongRun
Assert-True ($wrongRun.ExitCode -ne 0) 'mismatched run correlation must exit non-zero'
Assert-True (($wrongRun.Stdout | ConvertFrom-Json).redacted_summary -match '关联不匹配') 'mismatched run must be stopped explicitly'

$timeout = Invoke-Fixture -Fixture Timeout
Assert-True ($timeout.ExitCode -ne 0) 'timeout fixture must exit non-zero'
Assert-True (($timeout.Stdout | ConvertFrom-Json).redacted_summary -match '未取消、未重试') 'timeout must preserve zero-retry behavior'

$secret = Invoke-Fixture -Fixture SecretFailure
Assert-True ($secret.ExitCode -ne 0) 'secret failure fixture must exit non-zero'
$allSecretOutput = $secret.Stdout + $secret.Stderr
foreach ($forbidden in @('fixture-secret-token', 'fixture-production-device', 'Bearer', 'device_id')) {
    Assert-True (-not $allSecretOutput.Contains($forbidden)) "secret-like value leaked: $forbidden"
}

$source = Get-Content -LiteralPath $monitorScript -Raw
Assert-True ($source -match "http://127\.0\.0\.1:43120") 'monitor must pin the loopback Runner origin'
Assert-True ($source -match "X-CFD-Monitor-Profile") 'monitor must identify the fixed profile on every run creation'
Assert-True ($source -match "X-CFD-Monitor-Request-Id") 'monitor must correlate every run to the monitor request'
Assert-True ($source -match "/api/v1/monitor-profiles") 'monitor must preflight the server-owned fixed profile'
Assert-True ($source -notmatch 'target_service_base_url|XZA000766616|lhwork\.net|10\.30\.') 'monitor must not contain a target-service address'
Assert-True ($source -notmatch '\[string\]\s*\$BaseUri|\[string\]\s*\$Scenario') 'monitor must not accept arbitrary base URI or scenario parameters'

Write-Output 'CFD blackbox monitor offline self-test passed.'
