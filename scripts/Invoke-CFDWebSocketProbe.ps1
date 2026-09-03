[CmdletBinding()]
param(
    [ValidateSet('Audit', 'Product')]
    [string]$Authority = 'Audit',

    [Parameter(Mandatory = $true)]
    [ValidateSet('Executor', 'Client')]
    [string]$Endpoint,

    [string]$AuthenticationPayloadPath,

    [ValidateRange(1, 60)]
    [int]$TimeoutSeconds = 10,

    [ValidateSet('Text', 'Json')]
    [string]$OutputFormat = 'Text'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$controlledAuthenticationRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\runtime\websocket-auth'))

function Get-CFDApprovedWebSocketUri {
    param(
        [Parameter(Mandatory = $true)][string]$AuthorityName,
        [Parameter(Mandatory = $true)][string]$EndpointName
    )

    $hosts = @{
        Audit = 'XZA000766616.lhwork.net'
        Product = 'XZA000766616'
    }
    $paths = @{
        Executor = '/ws/executor/'
        Client = '/ws/client/'
    }

    if (-not $hosts.ContainsKey($AuthorityName) -or -not $paths.ContainsKey($EndpointName)) {
        throw 'The WebSocket authority or endpoint is not in the fixed allowlist.'
    }

    return [Uri]("ws://{0}{1}" -f $hosts[$AuthorityName], $paths[$EndpointName])
}

function New-CFDWebSocketProbeResult {
    param(
        [Parameter(Mandatory = $true)][string]$EndpointName,
        [Parameter(Mandatory = $true)][string]$AuthorityName,
        [Parameter(Mandatory = $true)][string]$RequestId,
        [Parameter(Mandatory = $true)][bool]$AuthenticationAttempted
    )

    return [ordered]@{
        monitor_name = "websocket.$($EndpointName.ToLowerInvariant())"
        result = 'Fail'
        utc_time = [DateTimeOffset]::UtcNow.ToString('o')
        request_id = $RequestId
        authority = $AuthorityName.ToLowerInvariant()
        endpoint = $EndpointName.ToLowerInvariant()
        upgrade = 'failed'
        authentication = $(if ($AuthenticationAttempted) { 'inconclusive' } else { 'not_attempted' })
        protocol_version = $null
        close_code = $null
        close_category = 'not_observed'
        error_code = $null
        event_sequence = @()
        duplicate_session_detected = $false
        state_scope_mismatch_detected = $false
        redacted_summary = 'WebSocket probe did not complete.'
    }
}

function Get-CFDJsonPropertyValue {
    param(
        [AllowNull()][object]$InputObject,
        [Parameter(Mandatory = $true)][string[]]$Names
    )

    if ($null -eq $InputObject) {
        return $null
    }

    foreach ($name in $Names) {
        $property = $InputObject.PSObject.Properties[$name]
        if ($null -ne $property -and $null -ne $property.Value) {
            return $property.Value
        }
    }

    return $null
}

function ConvertTo-CFDSafeToken {
    param(
        [AllowNull()][object]$Value,
        [int]$MaximumLength = 64
    )

    if ($null -eq $Value) {
        return $null
    }

    $text = ([string]$Value).Trim()
    if ($text.Length -eq 0 -or $text.Length -gt $MaximumLength -or $text -notmatch '^[A-Za-z0-9][A-Za-z0-9_.-]*$') {
        return $null
    }

    return $text
}

function ConvertTo-CFDProtocolVersion {
    param([AllowNull()][object]$Value)

    if ($null -eq $Value) {
        return $null
    }

    $text = ([string]$Value).Trim()
    if ($text -notmatch '^(?i:v)?[0-9]{1,4}(?:\.[0-9]{1,4}){0,3}$') {
        return $null
    }

    return $text
}

function ConvertTo-CFDSafeServerErrorCode {
    param([AllowNull()][object]$Value)

    $token = ConvertTo-CFDSafeToken -Value $Value
    if ($null -eq $token) {
        return $(if ($null -eq $Value) { $null } else { 'SERVER_ERROR_REDACTED' })
    }

    $normalized = $token.ToUpperInvariant()
    $allowed = @(
        'AUTH_REQUIRED',
        'AUTHENTICATION_REQUIRED',
        'AUTH_FAILED',
        'AUTHENTICATION_FAILED',
        'UNAUTHORIZED',
        'FORBIDDEN',
        'TOKEN_REJECTED',
        'CREDENTIAL_REJECTED',
        'IDENTITY_MISMATCH',
        'UNSUPPORTED_PROTOCOL',
        'PROTOCOL_ERROR',
        'INVALID_MESSAGE',
        'DUPLICATE_SESSION',
        'STATE_SCOPE_MISMATCH',
        'INTERNAL_ERROR',
        'RATE_LIMITED'
    )
    if ($normalized -notin $allowed) {
        return 'SERVER_ERROR_REDACTED'
    }

    return $normalized
}

function ConvertTo-CFDSafeTransportErrorCode {
    param([AllowNull()][object]$Value)

    $normalized = if ($null -eq $Value) { '' } else { ([string]$Value).Trim().ToUpperInvariant() }
    $allowed = @(
        'UPGRADE_TIMEOUT',
        'UPGRADE_FAILED',
        'UPGRADE_NOT_OPEN',
        'SEND_TIMEOUT',
        'SEND_FAILED',
        'RECEIVE_FAILED',
        'MESSAGE_TOO_LARGE'
    )
    if ($normalized -in $allowed) {
        return $normalized
    }

    return 'TRANSPORT_FAILED'
}

function Get-CFDCloseCategory {
    param([AllowNull()][object]$CloseCode)

    if ($null -eq $CloseCode) {
        return 'not_observed'
    }

    switch ([int]$CloseCode) {
        1000 { return 'normal' }
        1001 { return 'endpoint_unavailable' }
        1002 { return 'protocol' }
        1003 { return 'message_type' }
        1007 { return 'invalid_payload' }
        1008 { return 'policy' }
        1009 { return 'message_too_big' }
        1010 { return 'extension_required' }
        1011 { return 'server_error' }
        default { return 'other' }
    }
}

function Read-CFDControlledAuthenticationPayload {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$EndpointName
    )

    $candidatePath = [IO.Path]::GetFullPath($Path)
    $allowedPrefix = $controlledAuthenticationRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $candidatePath.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The authentication payload must be inside the controlled runtime directory.'
    }
    if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) {
        throw 'The controlled authentication payload file was not found.'
    }

    $item = Get-Item -LiteralPath $candidatePath
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The controlled authentication payload must not be a link.'
    }
    if ($item.Length -le 1 -or $item.Length -gt 65536) {
        throw 'The controlled authentication payload size is outside the allowed range.'
    }

    $raw = Get-Content -LiteralPath $item.FullName -Raw
    try {
        $parsed = $raw | ConvertFrom-Json
    }
    catch {
        throw 'The controlled authentication payload is not valid JSON.'
    }

    if ($null -eq $parsed -or $parsed -is [Array] -or $parsed -is [string] -or $parsed -is [ValueType]) {
        throw 'The controlled authentication payload must be one JSON object.'
    }

    $allowedProperties = @(
        'type',
        'event',
        'action',
        'protocol_version',
        'device_id',
        'software',
        'software_version',
        'executor_id',
        'executor_version',
        'client_id',
        'capabilities_digest',
        'capabilities',
        'access_token',
        'token',
        'credential'
    )
    foreach ($property in $parsed.PSObject.Properties) {
        if ($property.Name -notin $allowedProperties) {
            throw 'The controlled authentication payload contains a non-authentication field.'
        }
    }

    $protocolVersion = Get-CFDJsonPropertyValue -InputObject $parsed -Names @('protocol_version')
    if ($null -eq (ConvertTo-CFDProtocolVersion -Value $protocolVersion)) {
        throw 'The controlled authentication payload requires a safe protocol_version.'
    }
    $credentialValue = Get-CFDJsonPropertyValue -InputObject $parsed -Names @('access_token', 'token', 'credential')
    if ([string]::IsNullOrWhiteSpace([string]$credentialValue)) {
        throw 'The controlled authentication payload requires an approved credential value.'
    }

    if ($EndpointName -eq 'Executor') {
        $requiredExecutorProperties = @(
            'protocol_version',
            'device_id',
            'software',
            'software_version',
            'executor_id',
            'executor_version',
            'capabilities_digest',
            'capabilities',
            'access_token'
        )
        foreach ($requiredName in $requiredExecutorProperties) {
            if ($null -eq $parsed.PSObject.Properties[$requiredName]) {
                throw 'The controlled Executor payload is missing a required registration field.'
            }
        }
    }
    elseif ($EndpointName -eq 'Client') {
        $clientIdentity = Get-CFDJsonPropertyValue -InputObject $parsed -Names @('client_id', 'device_id')
        if ([string]::IsNullOrWhiteSpace([string]$clientIdentity)) {
            throw 'The controlled Client payload requires an approved identity.'
        }
    }
    else {
        throw 'The controlled authentication payload endpoint is not allowlisted.'
    }

    return $raw
}

function Get-CFDWebSocketMessageClassification {
    param([Parameter(Mandatory = $true)][string]$Message)

    $classification = [ordered]@{
        event = 'message.other'
        authentication = $null
        protocol_version = $null
        error_code = $null
        duplicate_session = $false
        state_scope_mismatch = $false
    }

    try {
        $root = $Message | ConvertFrom-Json
    }
    catch {
        $classification.event = 'message.invalid_json'
        return [pscustomobject]$classification
    }

    $data = Get-CFDJsonPropertyValue -InputObject $root -Names @('data', 'payload')
    $eventValue = Get-CFDJsonPropertyValue -InputObject $root -Names @('type', 'event', 'status')
    if ($null -eq $eventValue -and $null -ne $data) {
        $eventValue = Get-CFDJsonPropertyValue -InputObject $data -Names @('type', 'event', 'status')
    }
    $eventToken = ConvertTo-CFDSafeToken -Value $eventValue
    $normalizedEvent = if ($null -eq $eventToken) { '' } else { $eventToken.ToLowerInvariant().Replace('.', '_').Replace('-', '_') }

    switch -Regex ($normalizedEvent) {
        '^(authority_granted|authenticated|authentication_succeeded|auth_success)$' {
            $classification.event = 'authentication.accepted'
            $classification.authentication = 'accepted'
            break
        }
        '^(authority_denied|authentication_failed|auth_failed|unauthorized|forbidden)$' {
            $classification.event = 'authentication.rejected'
            $classification.authentication = 'rejected'
            break
        }
        '^(online|executor_online|device_online)$' { $classification.event = 'executor.online'; break }
        '^(offline|executor_offline|device_offline)$' { $classification.event = 'executor.offline'; break }
        '^(registry|registry_update|command_registry)$' { $classification.event = 'registry.updated'; break }
        '^(reconnecting|reconnect_started)$' { $classification.event = 'connection.reconnecting'; break }
        '^(reconnected|reconnect_succeeded)$' { $classification.event = 'connection.reconnected'; break }
        '^(connected|ready|session_ready)$' { $classification.event = 'session.ready'; break }
        '^(terminal|complete|completed)$' { $classification.event = 'terminal'; break }
        '^(error|failed|failure)$' { $classification.event = 'error'; break }
        '^(duplicate_session|session_replaced)$' {
            $classification.event = 'session.duplicate'
            $classification.duplicate_session = $true
            break
        }
        '^(state_scope_mismatch|device_scope_mismatch|identity_mismatch)$' {
            $classification.event = 'state.scope_mismatch'
            $classification.state_scope_mismatch = $true
            break
        }
    }

    $protocolValue = Get-CFDJsonPropertyValue -InputObject $root -Names @('protocol_version')
    if ($null -eq $protocolValue -and $null -ne $data) {
        $protocolValue = Get-CFDJsonPropertyValue -InputObject $data -Names @('protocol_version')
    }
    $classification.protocol_version = ConvertTo-CFDProtocolVersion -Value $protocolValue

    $errorValue = Get-CFDJsonPropertyValue -InputObject $root -Names @('error_code')
    $rootError = Get-CFDJsonPropertyValue -InputObject $root -Names @('error')
    if ($null -eq $errorValue -and $null -ne $rootError -and $rootError -isnot [string]) {
        $errorValue = Get-CFDJsonPropertyValue -InputObject $rootError -Names @('code')
    }
    if ($null -eq $errorValue -and $null -ne $data) {
        $errorValue = Get-CFDJsonPropertyValue -InputObject $data -Names @('error_code', 'code')
    }
    $classification.error_code = ConvertTo-CFDSafeServerErrorCode -Value $errorValue
    if ($null -ne $classification.error_code -and $classification.event -eq 'message.other') {
        $classification.event = 'error'
    }

    $duplicateValue = Get-CFDJsonPropertyValue -InputObject $root -Names @('duplicate_session')
    $scopeValue = Get-CFDJsonPropertyValue -InputObject $root -Names @('state_scope_mismatch')
    if ($duplicateValue -eq $true) {
        $classification.duplicate_session = $true
        $classification.event = 'session.duplicate'
    }
    if ($scopeValue -eq $true) {
        $classification.state_scope_mismatch = $true
        $classification.event = 'state.scope_mismatch'
    }

    return [pscustomobject]$classification
}

function Invoke-CFDRealWebSocketTransport {
    param(
        [Parameter(Mandatory = $true)][Uri]$Uri,
        [AllowNull()][string]$AuthenticationPayload,
        [Parameter(Mandatory = $true)][int]$TimeoutSeconds
    )

    $observation = [ordered]@{
        upgrade_succeeded = $false
        messages = @()
        close_code = $null
        timed_out = $false
        transport_error_code = $null
    }
    $socket = [System.Net.WebSockets.ClientWebSocket]::new()
    $socket.Options.Proxy = $null
    $connectTimeout = [System.Threading.CancellationTokenSource]::new()
    $sendTimeout = $null
    $receiveTimeout = $null
    $connectTimeout.CancelAfter([TimeSpan]::FromSeconds($TimeoutSeconds))

    try {
        try {
            $socket.ConnectAsync($Uri, $connectTimeout.Token).GetAwaiter().GetResult()
        }
        catch [OperationCanceledException] {
            $observation.timed_out = $true
            $observation.transport_error_code = 'UPGRADE_TIMEOUT'
            return [pscustomobject]$observation
        }
        catch {
            $observation.transport_error_code = 'UPGRADE_FAILED'
            return [pscustomobject]$observation
        }

        if ($socket.State -ne [System.Net.WebSockets.WebSocketState]::Open) {
            $observation.transport_error_code = 'UPGRADE_NOT_OPEN'
            return [pscustomobject]$observation
        }
        $observation.upgrade_succeeded = $true

        if (-not [string]::IsNullOrEmpty($AuthenticationPayload)) {
            $bytes = [Text.Encoding]::UTF8.GetBytes($AuthenticationPayload)
            $segment = [ArraySegment[byte]]::new($bytes)
            $sendTimeout = [System.Threading.CancellationTokenSource]::new()
            $sendTimeout.CancelAfter([TimeSpan]::FromSeconds($TimeoutSeconds))
            try {
                $socket.SendAsync(
                    $segment,
                    [System.Net.WebSockets.WebSocketMessageType]::Text,
                    $true,
                    $sendTimeout.Token).GetAwaiter().GetResult()
            }
            catch [OperationCanceledException] {
                $observation.timed_out = $true
                $observation.transport_error_code = 'SEND_TIMEOUT'
                return [pscustomobject]$observation
            }
            catch {
                $observation.transport_error_code = 'SEND_FAILED'
                return [pscustomobject]$observation
            }
        }

        $receiveTimeout = [System.Threading.CancellationTokenSource]::new()
        $receiveTimeout.CancelAfter([TimeSpan]::FromSeconds($TimeoutSeconds))
        $buffer = New-Object byte[] 4096

        while ($socket.State -eq [System.Net.WebSockets.WebSocketState]::Open -and $observation.messages.Count -lt 32) {
            $memory = [IO.MemoryStream]::new()
            try {
                do {
                    $segment = [ArraySegment[byte]]::new($buffer)
                    try {
                        $received = $socket.ReceiveAsync($segment, $receiveTimeout.Token).GetAwaiter().GetResult()
                    }
                    catch [OperationCanceledException] {
                        $observation.timed_out = $true
                        break
                    }
                    catch {
                        $observation.transport_error_code = 'RECEIVE_FAILED'
                        break
                    }

                    if ($received.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) {
                        if ($null -ne $received.CloseStatus) {
                            $observation.close_code = [int]$received.CloseStatus
                        }
                        break
                    }

                    if ($received.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Text) {
                        if (($memory.Length + $received.Count) -gt 65536) {
                            $observation.transport_error_code = 'MESSAGE_TOO_LARGE'
                            break
                        }
                        $memory.Write($buffer, $received.Offset, $received.Count)
                    }
                } while (-not $received.EndOfMessage)

                if ($memory.Length -gt 0) {
                    $observation.messages += [Text.Encoding]::UTF8.GetString($memory.ToArray())
                }
            }
            finally {
                $memory.Dispose()
            }

            if ($observation.timed_out -or $null -ne $observation.transport_error_code -or $null -ne $observation.close_code) {
                break
            }
        }
    }
    finally {
        $connectTimeout.Dispose()
        if ($null -ne $sendTimeout) {
            $sendTimeout.Dispose()
        }
        if ($null -ne $receiveTimeout) {
            $receiveTimeout.Dispose()
        }
        if ($socket.State -eq [System.Net.WebSockets.WebSocketState]::Open) {
            $socket.Abort()
        }
        $socket.Dispose()
    }

    return [pscustomobject]$observation
}

function Invoke-CFDWebSocketProbeCore {
    param(
        [Parameter(Mandatory = $true)][string]$AuthorityName,
        [Parameter(Mandatory = $true)][string]$EndpointName,
        [AllowNull()][string]$AuthenticationPath,
        [Parameter(Mandatory = $true)][int]$Timeout,
        [scriptblock]$ProbeOperation = ${function:Invoke-CFDRealWebSocketTransport}
    )

    $requestId = 'ws-' + [Guid]::NewGuid().ToString('N')
    $authenticationAttempted = -not [string]::IsNullOrWhiteSpace($AuthenticationPath)
    $result = New-CFDWebSocketProbeResult -EndpointName $EndpointName -AuthorityName $AuthorityName -RequestId $requestId -AuthenticationAttempted $authenticationAttempted

    try {
        $uri = Get-CFDApprovedWebSocketUri -AuthorityName $AuthorityName -EndpointName $EndpointName
    }
    catch {
        $result.error_code = 'TARGET_NOT_ALLOWLISTED'
        $result.redacted_summary = 'The requested WebSocket target is outside the fixed allowlist.'
        return [pscustomobject]$result
    }

    $authenticationPayload = $null
    if ($authenticationAttempted) {
        try {
            $authenticationPayload = Read-CFDControlledAuthenticationPayload -Path $AuthenticationPath -EndpointName $EndpointName
        }
        catch {
            $result.error_code = 'AUTH_PAYLOAD_INVALID'
            $result.redacted_summary = 'The controlled authentication payload could not be validated.'
            return [pscustomobject]$result
        }
    }

    try {
        $observation = & $ProbeOperation -Uri $uri -AuthenticationPayload $authenticationPayload -TimeoutSeconds $Timeout
    }
    catch {
        $result.error_code = 'PROBE_FAILED'
        $result.redacted_summary = 'The WebSocket probe failed before a safe observation was produced.'
        return [pscustomobject]$result
    }

    if ($null -eq $observation -or $null -eq $observation.PSObject.Properties['upgrade_succeeded']) {
        $result.error_code = 'PROBE_RESULT_INVALID'
        $result.redacted_summary = 'The WebSocket probe returned an invalid observation.'
        return [pscustomobject]$result
    }

    if ($observation.upgrade_succeeded -eq $true) {
        $result.upgrade = 'succeeded'
        $result.event_sequence += 'upgrade.succeeded'
    }
    else {
        $result.upgrade = 'failed'
        $result.event_sequence += 'upgrade.failed'
    }

    foreach ($message in @($observation.messages)) {
        if ($null -eq $message) { continue }
        $classification = Get-CFDWebSocketMessageClassification -Message ([string]$message)
        $result.event_sequence += $classification.event
        if ($null -ne $classification.authentication) {
            $result.authentication = $classification.authentication
        }
        if ($null -ne $classification.protocol_version) {
            $result.protocol_version = $classification.protocol_version
        }
        if ($null -ne $classification.error_code -and $null -eq $result.error_code) {
            $result.error_code = $classification.error_code
        }
        if ($classification.duplicate_session) {
            $result.duplicate_session_detected = $true
        }
        if ($classification.state_scope_mismatch) {
            $result.state_scope_mismatch_detected = $true
        }
    }

    if ($null -ne $observation.close_code) {
        $result.close_code = [int]$observation.close_code
        $result.close_category = Get-CFDCloseCategory -CloseCode $result.close_code
        $result.event_sequence += 'connection.closed'
    }
    elseif ($observation.timed_out -eq $true) {
        $result.close_category = 'timeout'
        $result.event_sequence += 'observation.timeout'
    }

    if ($null -eq $result.error_code -and -not [string]::IsNullOrWhiteSpace([string]$observation.transport_error_code)) {
        $result.error_code = ConvertTo-CFDSafeTransportErrorCode -Value $observation.transport_error_code
    }

    $hasIsolationFailure = $result.duplicate_session_detected -or $result.state_scope_mismatch_detected
    $authenticationPassed = (-not $authenticationAttempted) -or
        ($result.authentication -eq 'accepted' -and $null -ne $result.protocol_version)
    if ($authenticationAttempted -and $result.authentication -eq 'accepted' -and $null -eq $result.protocol_version -and $null -eq $result.error_code) {
        $result.error_code = 'PROTOCOL_VERSION_NOT_OBSERVED'
    }
    if ($result.upgrade -eq 'succeeded' -and $authenticationPassed -and -not $hasIsolationFailure -and $null -eq $result.error_code) {
        $result.result = 'Pass'
        $result.redacted_summary = if ($authenticationAttempted) {
            'The approved endpoint upgraded and the controlled authentication attempt was accepted.'
        }
        else {
            'The approved endpoint upgraded; protocol authentication was not attempted.'
        }
    }
    elseif ($result.upgrade -eq 'succeeded' -and -not $authenticationAttempted -and -not $hasIsolationFailure) {
        # A policy close or other sanitized server error after an unauthenticated 101 does not invalidate the entry probe.
        $result.result = 'Pass'
        $result.redacted_summary = 'The approved endpoint upgraded; the unauthenticated connection then ended according to server policy.'
    }
    else {
        $result.result = 'Fail'
        $result.redacted_summary = if ($hasIsolationFailure) {
            'The probe observed a duplicate session or state-scope mismatch.'
        }
        elseif ($authenticationAttempted -and $result.authentication -ne 'accepted') {
            'The endpoint upgraded, but controlled protocol authentication was not accepted.'
        }
        else {
            'The approved WebSocket endpoint did not produce the required safe observation.'
        }
    }

    return [pscustomobject]$result
}

function Format-CFDWebSocketProbeText {
    param([Parameter(Mandatory = $true)][object]$Result)

    $lines = @(
        "监测名称：$($Result.monitor_name)",
        "结果：$($Result.result)",
        "UTC 时间：$($Result.utc_time)",
        "请求编号：$($Result.request_id)",
        "升级：$($Result.upgrade)",
        "认证结论：$($Result.authentication)",
        "协议版本：$(if ($null -eq $Result.protocol_version) { '未观测' } else { $Result.protocol_version })",
        "关闭码：$(if ($null -eq $Result.close_code) { '未观测' } else { $Result.close_code })",
        "关闭分类：$($Result.close_category)",
        "错误码：$(if ($null -eq $Result.error_code) { '无' } else { $Result.error_code })",
        "事件顺序：$([string]::Join(' -> ', @($Result.event_sequence)))",
        "重复会话：$($Result.duplicate_session_detected)",
        "状态串用：$($Result.state_scope_mismatch_detected)",
        "脱敏摘要：$($Result.redacted_summary)"
    )
    return [string]::Join([Environment]::NewLine, $lines)
}

if ($MyInvocation.InvocationName -ne '.') {
    $probeResult = Invoke-CFDWebSocketProbeCore `
        -AuthorityName $Authority `
        -EndpointName $Endpoint `
        -AuthenticationPath $AuthenticationPayloadPath `
        -Timeout $TimeoutSeconds

    if ($OutputFormat -eq 'Json') {
        Write-Output ($probeResult | ConvertTo-Json -Depth 5 -Compress)
    }
    else {
        Write-Output (Format-CFDWebSocketProbeText -Result $probeResult)
    }

    if ($probeResult.result -ne 'Pass') {
        exit 1
    }
}
