[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

. (Join-Path $PSScriptRoot 'Invoke-CFDWebSocketProbe.ps1') -Endpoint Executor

function Assert-Condition {
    param(
        [Parameter(Mandatory = $true)][bool]$Condition,
        [Parameter(Mandatory = $true)][string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function New-FakeProbeOperation {
    param(
        [Parameter(Mandatory = $true)][bool]$UpgradeSucceeded,
        [string[]]$Messages = @(),
        [AllowNull()][object]$CloseCode = $null,
        [bool]$TimedOut = $false,
        [AllowNull()][string]$TransportErrorCode = $null,
        [AllowNull()][string]$ExpectedAuthenticationPayload = $null
    )

    return {
        param([Uri]$Uri, [string]$AuthenticationPayload, [int]$TimeoutSeconds)

        if ($Uri.Scheme -ne 'ws' -or $Uri.Port -ne 80) {
            throw 'The probe attempted a non-approved scheme or port.'
        }
        if ($Uri.DnsSafeHost -ine 'XZA000766616.lhwork.net') {
            throw 'The probe attempted a non-canonical WebSocket authority.'
        }
        if ($Uri.AbsolutePath -notin @('/ws/executor/', '/ws/client/')) {
            throw 'The probe attempted a non-approved WebSocket path.'
        }
        if ($TimeoutSeconds -lt 1 -or $TimeoutSeconds -gt 60) {
            throw 'The probe used an invalid timeout.'
        }
        if (-not [string]::IsNullOrEmpty($ExpectedAuthenticationPayload) -and $AuthenticationPayload -ne $ExpectedAuthenticationPayload) {
            throw 'The controlled authentication payload was not passed intact to the transport.'
        }

        [pscustomobject]@{
            upgrade_succeeded = $UpgradeSucceeded
            messages = $Messages
            close_code = $CloseCode
            timed_out = $TimedOut
            transport_error_code = $TransportErrorCode
        }
    }.GetNewClosure()
}

$upgradeOnly = New-FakeProbeOperation `
    -UpgradeSucceeded $true `
    -Messages @('{"type":"error","error_code":"AUTH_REQUIRED"}') `
    -CloseCode 1008
$upgradeOnlyResult = Invoke-CFDWebSocketProbeCore `
    -AuthorityName Audit `
    -EndpointName Executor `
    -AuthenticationPath $null `
    -Timeout 3 `
    -ProbeOperation $upgradeOnly
Assert-Condition ($upgradeOnlyResult.result -eq 'Pass') 'An unauthenticated 101 upgrade followed by policy close must pass the entry probe.'
Assert-Condition ($upgradeOnlyResult.upgrade -eq 'succeeded') 'The upgrade observation was not retained.'
Assert-Condition ($upgradeOnlyResult.authentication -eq 'not_attempted') 'The entry probe must not claim authentication.'
Assert-Condition ($upgradeOnlyResult.close_code -eq 1008 -and $upgradeOnlyResult.close_category -eq 'policy') 'The close code/category was not recorded safely.'
Assert-Condition ($upgradeOnlyResult.event_sequence -join ',' -eq 'upgrade.succeeded,error,connection.closed') 'The safe event order is incorrect.'

$controlledRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\runtime\websocket-auth'))
$temporaryRoot = Join-Path $controlledRoot ('fixture-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temporaryRoot) | Out-Null
$payloadPath = Join-Path $temporaryRoot 'controlled-auth.json'
$sensitiveFixtureValue = 'test-only-sensitive-value-never-output'
$payload = [ordered]@{
    type = 'executor_register'
    protocol_version = '1'
    device_id = 'redacted-device'
    software = 'Revit'
    software_version = '2019'
    executor_id = 'fixture-executor'
    executor_version = '2.0.6'
    capabilities_digest = 'fixture-digest'
    capabilities = @()
    access_token = $sensitiveFixtureValue
} | ConvertTo-Json -Compress
[IO.File]::WriteAllText($payloadPath, $payload, [Text.UTF8Encoding]::new($false))

try {
    $accepted = New-FakeProbeOperation `
        -UpgradeSucceeded $true `
        -Messages @(
            '{"type":"authority_granted","protocol_version":"1.0"}',
            '{"event":"online"}',
            '{"event":"registry_update"}',
            '{"event":"offline"}',
            '{"event":"reconnecting"}',
            '{"event":"reconnected"}'
        ) `
        -CloseCode 1000 `
        -ExpectedAuthenticationPayload $payload
    $acceptedResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Client `
        -AuthenticationPath $payloadPath `
        -Timeout 3 `
        -ProbeOperation $accepted
    $acceptedJson = $acceptedResult | ConvertTo-Json -Depth 5 -Compress
    $acceptedText = Format-CFDWebSocketProbeText -Result $acceptedResult

    Assert-Condition ($acceptedResult.result -eq 'Pass' -and $acceptedResult.authentication -eq 'accepted') ("Controlled authentication success was not classified correctly: result={0}; auth={1}; error={2}; events={3}" -f $acceptedResult.result, $acceptedResult.authentication, $acceptedResult.error_code, ($acceptedResult.event_sequence -join ','))
    Assert-Condition ($acceptedResult.protocol_version -eq '1.0') 'The sanitized protocol version was not recorded.'
    Assert-Condition ($acceptedResult.event_sequence -join ',' -eq 'upgrade.succeeded,authentication.accepted,executor.online,registry.updated,executor.offline,connection.reconnecting,connection.reconnected,connection.closed') 'Authenticated event ordering is incorrect.'
    Assert-Condition (-not $acceptedResult.duplicate_session_detected -and -not $acceptedResult.state_scope_mismatch_detected) 'A safe sequence was incorrectly marked as state contamination.'
    Assert-Condition ($acceptedJson -notmatch [regex]::Escape($sensitiveFixtureValue) -and $acceptedText -notmatch [regex]::Escape($sensitiveFixtureValue)) 'A controlled authentication secret leaked into probe output.'
    Assert-Condition ($acceptedJson -notmatch 'redacted-device' -and $acceptedText -notmatch 'redacted-device') 'A device identity leaked into probe output.'
    Assert-Condition ($acceptedJson -notmatch [regex]::Escape($payloadPath) -and $acceptedText -notmatch [regex]::Escape($payloadPath)) 'The controlled payload path leaked into probe output.'

    $rejected = New-FakeProbeOperation `
        -UpgradeSucceeded $true `
        -Messages @('{"type":"authentication_failed","error":{"code":"TOKEN_REJECTED"}}') `
        -CloseCode 1008
    $rejectedResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Executor `
        -AuthenticationPath $payloadPath `
        -Timeout 3 `
        -ProbeOperation $rejected
    Assert-Condition ($rejectedResult.result -eq 'Fail' -and $rejectedResult.authentication -eq 'rejected') ("Authentication rejection must fail an authenticated probe: result={0}; auth={1}; error={2}; events={3}" -f $rejectedResult.result, $rejectedResult.authentication, $rejectedResult.error_code, ($rejectedResult.event_sequence -join ','))
    Assert-Condition ($rejectedResult.error_code -eq 'TOKEN_REJECTED') 'A safe server error code was not retained.'

    $isolationFailure = New-FakeProbeOperation `
        -UpgradeSucceeded $true `
        -Messages @(
            '{"type":"authority_granted","protocol_version":"1"}',
            '{"event":"duplicate_session"}',
            '{"event":"state_scope_mismatch"}'
        )
    $isolationResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Executor `
        -AuthenticationPath $payloadPath `
        -Timeout 3 `
        -ProbeOperation $isolationFailure
    Assert-Condition ($isolationResult.result -eq 'Fail') 'Duplicate session/state scope observations must fail the probe.'
    Assert-Condition ($isolationResult.duplicate_session_detected -and $isolationResult.state_scope_mismatch_detected) 'Isolation failures were not recorded.'

    $missingProtocol = New-FakeProbeOperation `
        -UpgradeSucceeded $true `
        -Messages @('{"type":"authority_granted"}')
    $missingProtocolResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Executor `
        -AuthenticationPath $payloadPath `
        -Timeout 3 `
        -ProbeOperation $missingProtocol
    Assert-Condition ($missingProtocolResult.result -eq 'Fail' -and $missingProtocolResult.error_code -eq 'PROTOCOL_VERSION_NOT_OBSERVED') 'Authenticated probes must observe a safe protocol version.'

    $unsafeServerValues = New-FakeProbeOperation `
        -UpgradeSucceeded $true `
        -Messages @('{"type":"error","error_code":"token=secret value","protocol_version":"../../secret"}') `
        -CloseCode 1008
    $unsafeResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Executor `
        -AuthenticationPath $null `
        -Timeout 3 `
        -ProbeOperation $unsafeServerValues
    $unsafeJson = $unsafeResult | ConvertTo-Json -Depth 5 -Compress
    Assert-Condition ($unsafeJson -notmatch 'token=secret value' -and $unsafeJson -notmatch '\.\./\.\./secret') 'Unsafe server-controlled values leaked into output.'
    Assert-Condition ($unsafeResult.error_code -eq 'SERVER_ERROR_REDACTED' -and $null -eq $unsafeResult.protocol_version) 'Unsafe server values were not replaced by fixed redaction markers.'

    $failedUpgrade = New-FakeProbeOperation -UpgradeSucceeded $false -TimedOut $true -TransportErrorCode 'UPGRADE_TIMEOUT'
    $failedUpgradeResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Client `
        -AuthenticationPath $null `
        -Timeout 3 `
        -ProbeOperation $failedUpgrade
    Assert-Condition ($failedUpgradeResult.result -eq 'Fail' -and $failedUpgradeResult.error_code -eq 'UPGRADE_TIMEOUT') 'Upgrade timeout must fail with a sanitized error code.'
    Assert-Condition ($failedUpgradeResult.close_category -eq 'timeout') 'Upgrade timeout was not classified.'

    $invalidTarget = Invoke-CFDWebSocketProbeCore `
        -AuthorityName 'http://attacker.invalid:18000' `
        -EndpointName Executor `
        -AuthenticationPath $null `
        -Timeout 3 `
        -ProbeOperation $failedUpgrade
    Assert-Condition ($invalidTarget.result -eq 'Fail' -and $invalidTarget.error_code -eq 'TARGET_NOT_ALLOWLISTED') 'An arbitrary authority was not rejected before transport.'

    $shortHostTarget = Invoke-CFDWebSocketProbeCore `
        -AuthorityName 'XZA000766616' `
        -EndpointName Executor `
        -AuthenticationPath $null `
        -Timeout 3 `
        -ProbeOperation { throw 'Transport must not run for the historical short host.' }
    Assert-Condition ($shortHostTarget.result -eq 'Fail' -and $shortHostTarget.error_code -eq 'TARGET_NOT_ALLOWLISTED') 'The historical short host was not rejected before transport.'

    $invalidEndpoint = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName '/ws/other/' `
        -AuthenticationPath $null `
        -Timeout 3 `
        -ProbeOperation $failedUpgrade
    Assert-Condition ($invalidEndpoint.result -eq 'Fail' -and $invalidEndpoint.error_code -eq 'TARGET_NOT_ALLOWLISTED') 'An arbitrary WebSocket endpoint was not rejected before transport.'

    [IO.File]::WriteAllText(
        $payloadPath,
        '{"protocol_version":"1","device_id":"<redacted>","access_token":"<redacted>","command":"delete"}',
        [Text.UTF8Encoding]::new($false))
    $invalidPayloadResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName Audit `
        -EndpointName Client `
        -AuthenticationPath $payloadPath `
        -Timeout 3 `
        -ProbeOperation $accepted
    Assert-Condition ($invalidPayloadResult.result -eq 'Fail' -and $invalidPayloadResult.error_code -eq 'AUTH_PAYLOAD_INVALID') 'A non-authentication payload property was not rejected before transport.'

    $outsideControlledRoot = Join-Path ([IO.Path]::GetTempPath()) ('cfd-ws-auth-' + [Guid]::NewGuid().ToString('N') + '.json')
    [IO.File]::WriteAllText($outsideControlledRoot, $payload, [Text.UTF8Encoding]::new($false))
    try {
        $outsideResult = Invoke-CFDWebSocketProbeCore `
            -AuthorityName Audit `
            -EndpointName Executor `
            -AuthenticationPath $outsideControlledRoot `
            -Timeout 3 `
            -ProbeOperation $accepted
        Assert-Condition ($outsideResult.result -eq 'Fail' -and $outsideResult.error_code -eq 'AUTH_PAYLOAD_INVALID') 'Authentication payloads outside the controlled runtime directory must be rejected.'
    }
    finally {
        Remove-Item -LiteralPath $outsideControlledRoot -Force -ErrorAction SilentlyContinue
    }
}
finally {
    if (Test-Path -LiteralPath $payloadPath) {
        Remove-Item -LiteralPath $payloadPath -Force
    }
    if (Test-Path -LiteralPath $temporaryRoot) {
        Remove-Item -LiteralPath $temporaryRoot -Force
    }
}

Write-Output 'CFD_WEBSOCKET_PROBE_TESTS_PASSED'
