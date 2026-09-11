[CmdletBinding()]
param(
    [ValidateSet('monitor-suite-v1')]
    [string] $Profile = 'monitor-suite-v1',

    [ValidateSet('Text', 'Json')]
    [string] $OutputFormat = 'Text',

    [Parameter(DontShow)]
    [ValidateSet('', 'Pass', 'Disabled', 'MissingScenario', 'ProfileMismatch', 'RunFailed', 'SecretFailure', 'Timeout', 'WrongRun')]
    [string] $OfflineFixture = ''
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$runnerBaseUri = [Uri] 'http://127.0.0.1:43120'
$terminalStates = @('PASSED', 'FAILED', 'BLOCKED', 'INCONCLUSIVE', 'ERROR', 'CANCELLED', 'INTERRUPTED')
$runTimeout = if ($OfflineFixture) { [TimeSpan]::FromMilliseconds(800) } else { [TimeSpan]::FromMinutes(5) }
$pollDelayMilliseconds = if ($OfflineFixture) { 5 } else { 500 }

$profiles = @{
    'monitor-suite-v1' = [ordered]@{
        Name = '外部核心能力固定监测'
        Scenarios = @(
            [ordered]@{ Id = 'service.blackbox.foundation.v3'; Stage = '入口与 Agent 基线' }
            [ordered]@{ Id = 'service.blackbox.release-contract.v1'; Stage = 'Setup/Update 下载合同' }
            [ordered]@{ Id = 'service.blackbox.agent-command-surface.v1'; Stage = 'Agent/Command 外部接口' }
            [ordered]@{ Id = 'service.blackbox.executor-readonly.v3'; Stage = 'Executor/Registry' }
            [ordered]@{ Id = 'service.blackbox.command-concurrency.v1'; Stage = '同设备 Command 串行与隔离' }
            [ordered]@{ Id = 'service.blackbox.ai-command-orchestration.v2'; Stage = 'AI 编排与会话恢复' }
            [ordered]@{ Id = 'service.blackbox.ai-service-connectivity.v1'; Stage = 'AI 服务连通性' }
            [ordered]@{ Id = 'service.blackbox.revit-command-skill-package.v1'; Stage = '技能包' }
        )
    }
}

if ($OfflineFixture -and $env:CFD_BLACKBOX_MONITOR_OFFLINE_SELF_TEST -cne 'ALLOW_FIXED_FIXTURE') {
    throw '离线 fixture 只能由仓库自测脚本启用。'
}

$selectedProfile = $profiles[$Profile]
$protectedScenarioIds = @(
    'service.blackbox.agent-command-surface.v1',
    'service.blackbox.executor-readonly.v3',
    'service.blackbox.command-concurrency.v1',
    'service.blackbox.ai-command-orchestration.v2'
)
$monitorRequestId = 'mon_' + [Guid]::NewGuid().ToString('N')
$monitorUtc = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
$resultName = 'Fail'
$failureStage = 'Runner 预检'
$redactedSummary = '本机 Runner 监测未完成。'
$completedCount = 0
$httpClient = $null
$fixtureRunScenarios = @{}
$fixtureRunPolls = @{}
$fixtureRunSequence = 0

function ConvertFrom-MonitorJson {
    param([AllowEmptyString()][string] $Content)

    if ([string]::IsNullOrWhiteSpace($Content) -or $Content.Length -gt 2MB) {
        throw '本机 Runner 返回的 JSON 为空或超出固定上限。'
    }
    try {
        return $Content | ConvertFrom-Json
    }
    catch {
        throw '本机 Runner 返回了无效 JSON。'
    }
}

function New-FixtureResponse {
    param([int] $StatusCode, [AllowEmptyString()][string] $Body = '')
    [pscustomobject]@{ StatusCode = $StatusCode; Body = $Body }
}

function Invoke-OfflineFixtureRequest {
    param(
        [string] $Method,
        [string] $Path,
        [AllowNull()][string] $Body,
        [AllowNull()][hashtable] $Headers
    )

    if ($OfflineFixture -eq 'SecretFailure' -and $Path -eq '/api/v1/status') {
        throw ('Bearer ' + ('fixture' + '-secret-token') + ' ' + ('device' + '_id=') + ('fixture' + '-production-device'))
    }

    if ($Method -eq 'GET' -and $Path -eq '/api/v1/status') {
        return New-FixtureResponse 200 '{"service":"online","state":"READY"}'
    }

    if ($Method -eq 'GET' -and $Path -eq '/api/v1/scenarios') {
        $items = foreach ($scenario in $selectedProfile.Scenarios) {
            if ($OfflineFixture -eq 'MissingScenario' -and $scenario.Id -eq 'service.blackbox.agent-command-surface.v1') {
                continue
            }
            [ordered]@{
                id = $scenario.Id
                enabled = -not ($OfflineFixture -eq 'Disabled' -and $scenario.Id -eq 'service.blackbox.executor-readonly.v3')
                blocked_reason = if ($OfflineFixture -eq 'Disabled' -and $scenario.Id -eq 'service.blackbox.executor-readonly.v3') { 'EXECUTOR_OBSERVATION_NOT_ENABLED' } else { $null }
            }
        }
        return New-FixtureResponse 200 ($items | ConvertTo-Json -Depth 4 -Compress)
    }

    if ($Method -eq 'GET' -and $Path -eq '/api/v1/monitor-profiles') {
        $fixtureScenarioIds = @($selectedProfile.Scenarios | ForEach-Object { $_.Id })
        if ($OfflineFixture -eq 'ProfileMismatch') {
            $fixtureScenarioIds[-1] = 'service.blackbox.fixture-profile-drift.v1'
        }
        return New-FixtureResponse 200 ([ordered]@{
            profiles = @([ordered]@{
                profile_id = $Profile
                title = $selectedProfile.Name
                scenario_ids = $fixtureScenarioIds
                failure_stages = @($selectedProfile.Scenarios | ForEach-Object { $_.Stage })
                retry_count = 0
                stop_on_non_passed = $true
                arbitrary_scenarios_allowed = $false
                arbitrary_cron_allowed = $false
                immediate_run_allowed = $false
            })
        } | ConvertTo-Json -Depth 5 -Compress)
    }

    if ($Method -eq 'GET' -and $Path -eq '/api/control-capability') {
        return New-FixtureResponse 204
    }

    if ($Method -eq 'POST' -and $Path -eq '/api/v1/runs') {
        if ($Headers['X-CFD-Monitor-Profile'] -cne $Profile -or
            $Headers['X-CFD-Monitor-Request-Id'] -cne $monitorRequestId) {
            return New-FixtureResponse 400 '{"code":"INVALID_MONITOR_RUN_CONTEXT"}'
        }
        $request = ConvertFrom-MonitorJson $Body
        $script:fixtureRunSequence++
        $runId = 'fixture-run-' + $script:fixtureRunSequence
        $script:fixtureRunScenarios[$runId] = [string] $request.scenario_id
        $script:fixtureRunPolls[$runId] = 0
        return New-FixtureResponse 202 ([ordered]@{
            run_id = $runId
            scenario_id = [string] $request.scenario_id
            state = 'RUNNING'
            provenance = [ordered]@{
                run_origin = 'MONITOR'
                monitor_profile_id = $Profile
                monitor_request_id = $monitorRequestId
            }
        } | ConvertTo-Json -Compress)
    }

    if ($Method -eq 'GET' -and $Path -match '^/api/v1/runs/(?<run>[A-Za-z0-9_-]+)$') {
        $runId = $Matches.run
        if (-not $script:fixtureRunScenarios.ContainsKey($runId)) {
            return New-FixtureResponse 404 '{"code":"RUN_NOT_FOUND"}'
        }
        $script:fixtureRunPolls[$runId] = 1 + [int] $script:fixtureRunPolls[$runId]
        $scenarioId = [string] $script:fixtureRunScenarios[$runId]
        if ($OfflineFixture -eq 'Timeout') {
            return New-FixtureResponse 200 ([ordered]@{ run_id = $runId; scenario_id = $scenarioId; state = 'RUNNING' } | ConvertTo-Json -Compress)
        }
        if ($OfflineFixture -eq 'WrongRun') {
            return New-FixtureResponse 200 ([ordered]@{ run_id = 'another-run'; scenario_id = $scenarioId; state = 'PASSED'; evidence_integrity = 'VERIFIED'; final_commit_id = 'fixture-commit' } | ConvertTo-Json -Compress)
        }
        if ($OfflineFixture -eq 'RunFailed' -and $scenarioId -eq 'service.blackbox.ai-command-orchestration.v2') {
            return New-FixtureResponse 200 ([ordered]@{
                run_id = $runId
                scenario_id = $scenarioId
                state = 'FAILED'
                observed_code = 'CONVERSATION_ID_NOT_OBSERVED'
                steps = @([ordered]@{ case_id = 'A2-P017-CONVERSATIONS-AFTER'; state = 'FAILED' })
                evidence_integrity = 'VERIFIED'
                final_commit_id = 'fixture-commit'
                provenance = [ordered]@{ run_origin = 'MONITOR'; monitor_profile_id = $Profile; monitor_request_id = $monitorRequestId }
            } | ConvertTo-Json -Depth 5 -Compress)
        }
        return New-FixtureResponse 200 ([ordered]@{
            run_id = $runId
            scenario_id = $scenarioId
            state = 'PASSED'
            steps = @()
            evidence_integrity = 'VERIFIED'
            final_commit_id = 'fixture-commit'
            provenance = [ordered]@{ run_origin = 'MONITOR'; monitor_profile_id = $Profile; monitor_request_id = $monitorRequestId }
        } | ConvertTo-Json -Depth 4 -Compress)
    }

    return New-FixtureResponse 404 '{"code":"FIXTURE_PATH_NOT_FOUND"}'
}

function Invoke-LocalRunnerRequest {
    param(
        [ValidateSet('GET', 'POST')][string] $Method,
        [string] $Path,
        [AllowNull()][string] $Body = $null,
        [AllowNull()][hashtable] $Headers = $null
    )

    if ($Path -notmatch '^/api/(?:v1/)?(?:status|scenarios|monitor-profiles|control-capability|runs(?:/[A-Za-z0-9_-]+)?)$') {
        throw '监测脚本拒绝了未登记的本机 API 路径。'
    }
    if ($OfflineFixture) {
        return Invoke-OfflineFixtureRequest -Method $Method -Path $Path -Body $Body -Headers $Headers
    }

    $requestUri = [Uri]::new($runnerBaseUri, $Path)
    if ($requestUri.Scheme -cne 'http' -or $requestUri.Host -cne '127.0.0.1' -or $requestUri.Port -ne 43120) {
        throw '监测脚本拒绝了非本机 Runner 地址。'
    }

    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::$Method, $requestUri)
    try {
        if ($Method -eq 'POST') {
            $request.Content = [Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
        }
        if ($Headers) {
            foreach ($header in @($Headers.GetEnumerator())) {
                if (-not $request.Headers.TryAddWithoutValidation([string] $header.Key, [string] $header.Value)) {
                    throw '无法添加固定监测来源 Header。'
                }
            }
        }
        $response = $httpClient.SendAsync($request).GetAwaiter().GetResult()
        try {
            $content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            return [pscustomobject]@{ StatusCode = [int] $response.StatusCode; Body = $content }
        }
        finally {
            $response.Dispose()
        }
    }
    finally {
        $request.Dispose()
    }
}

function Get-FailureStage {
    param($Run, [string] $DefaultStage)

    $failureCode = if ($Run.error_code) { [string] $Run.error_code } else { [string] $Run.observed_code }
    if ($failureCode -match '(?i)CONVERSATION(?:_ID)?_(?:NOT_|MISSING|UNRESOLVED)|CONVERSATION_RECOVERY') {
        return '会话恢复'
    }
    foreach ($step in @($Run.steps)) {
        if ([string] $step.state -notin @('PASSED', 'PENDING', 'RUNNING')) {
            if ([string] $step.case_id -in @('A1-P017-CONVERSATIONS', 'A1-P018-MESSAGES', 'A2-P017-CONVERSATIONS-AFTER', 'A2-P018-MESSAGES')) {
                return '会话恢复'
            }
            return $DefaultStage
        }
    }
    return $DefaultStage
}

function Test-AuthorizationBlocked {
    param($Value)
    $code = ([string] $Value).ToUpperInvariant()
    return $code -match '(?:NOT_AUTHORIZED|AUTHORIZATION|NOT_ENABLED|ACCESS_DISABLED|NOT_CONFIGURED)'
}

function Write-MonitorResult {
    param(
        [string] $Name,
        [string] $Result,
        [string] $Utc,
        [string] $RequestId,
        [string] $Failure,
        [string] $Summary
    )

    if ($OutputFormat -eq 'Json') {
        [ordered]@{
            monitor_name = $Name
            result = $Result
            utc_time = $Utc
            request_id = $RequestId
            failure_stage = $Failure
            redacted_summary = $Summary
        } | ConvertTo-Json -Compress
        return
    }

    Write-Output "监测名称：$Name"
    Write-Output "结果：$Result"
    Write-Output "UTC 时间：$Utc"
    Write-Output "请求编号：$RequestId"
    Write-Output "失败阶段：$Failure"
    Write-Output "脱敏摘要：$Summary"
}

try {
    if (-not $OfflineFixture) {
        $handler = [Net.Http.HttpClientHandler]::new()
        $handler.UseProxy = $false
        $handler.UseCookies = $true
        $handler.CookieContainer = [Net.CookieContainer]::new()
        $httpClient = [Net.Http.HttpClient]::new($handler, $true)
        $httpClient.Timeout = [TimeSpan]::FromSeconds(20)
    }

    $statusResponse = Invoke-LocalRunnerRequest -Method GET -Path '/api/v1/status'
    if ($statusResponse.StatusCode -ne 200) { throw '本机 Runner 状态端点不可用。' }
    $status = ConvertFrom-MonitorJson $statusResponse.Body
    if ([string] $status.service -cne 'online' -or [string] $status.state -cne 'READY') {
        throw '本机 Runner 未进入 READY。'
    }

    $registryResponse = Invoke-LocalRunnerRequest -Method GET -Path '/api/v1/scenarios'
    if ($registryResponse.StatusCode -ne 200) { throw '无法读取本机场景 Registry。' }
    $registry = ConvertFrom-MonitorJson $registryResponse.Body
    foreach ($scenario in $selectedProfile.Scenarios) {
        $registered = @($registry | Where-Object { [string] $_.id -ceq $scenario.Id })
        if ($registered.Count -ne 1) {
            $failureStage = $scenario.Stage
            $redactedSummary = '固定场景未登记或 Registry 记录不唯一；未创建运行。'
            throw '固定场景 Registry 预检失败。'
        }
        if ($registered[0].enabled -ne $true) {
            $failureStage = $scenario.Stage
            $resultName = if (Test-AuthorizationBlocked $registered[0].blocked_reason) { 'Not authorized' } else { 'Deferred by design' }
            $redactedSummary = '固定场景当前不可执行；未创建运行。'
            throw '固定场景当前未启用。'
        }
    }

    $profileResponse = Invoke-LocalRunnerRequest -Method GET -Path '/api/v1/monitor-profiles'
    if ($profileResponse.StatusCode -ne 200) { throw '无法读取本机固定监测 profile。' }
    $profileDocument = ConvertFrom-MonitorJson $profileResponse.Body
    $publishedProfiles = $profileDocument.profiles
    if ($publishedProfiles.Count -ne 1 -or [string] $publishedProfiles[0].profile_id -cne $Profile) {
        $redactedSummary = '本机固定监测 profile 未登记或记录不唯一；未创建运行。'
        throw '本机固定监测 profile 与脚本 allowlist 不一致。'
    }
    $publishedProfile = $publishedProfiles[0]
    $publishedScenarioIds = $publishedProfile.scenario_ids
    $publishedFailureStages = $publishedProfile.failure_stages
    if ([string] $publishedProfile.title -cne $selectedProfile.Name -or
        [int] $publishedProfile.retry_count -ne 0 -or
        $publishedProfile.stop_on_non_passed -ne $true -or
        $publishedProfile.arbitrary_scenarios_allowed -ne $false -or
        $publishedProfile.arbitrary_cron_allowed -ne $false -or
        $publishedProfile.immediate_run_allowed -ne $false -or
        $publishedScenarioIds.Count -ne $selectedProfile.Scenarios.Count -or
        $publishedFailureStages.Count -ne $selectedProfile.Scenarios.Count) {
        $redactedSummary = '本机固定监测 profile 合同与脚本 allowlist 不一致；未创建运行。'
        throw '本机固定监测 profile 合同与脚本 allowlist 不一致。'
    }
    for ($index = 0; $index -lt $selectedProfile.Scenarios.Count; $index++) {
        if ([string] $publishedScenarioIds[$index] -cne $selectedProfile.Scenarios[$index].Id -or
            [string] $publishedFailureStages[$index] -cne $selectedProfile.Scenarios[$index].Stage) {
            $redactedSummary = '本机固定监测 profile 场景顺序与脚本 allowlist 不一致；未创建运行。'
            throw '本机固定监测 profile 场景顺序与脚本 allowlist 不一致。'
        }
    }

    $capabilityResponse = Invoke-LocalRunnerRequest -Method GET -Path '/api/control-capability'
    if ($capabilityResponse.StatusCode -notin @(204, 404)) {
        throw '无法获取本机写入能力。'
    }

    foreach ($scenario in $selectedProfile.Scenarios) {
        $failureStage = $scenario.Stage
        if (-not $OfflineFixture -and $protectedScenarioIds -contains $scenario.Id) {
            $resultName = 'Not configured'
            $redactedSummary = '该场景需要另行批准的 Playwright persistent browser Session；无状态 Runner 未发送受保护请求。'
            throw '受保护场景必须通过认证浏览器轨道执行。'
        }
        $payload = [ordered]@{ scenario_id = $scenario.Id } | ConvertTo-Json -Compress
        $monitorHeaders = @{
            'X-CFD-Monitor-Profile' = $Profile
            'X-CFD-Monitor-Request-Id' = $monitorRequestId
        }
        $startResponse = Invoke-LocalRunnerRequest -Method POST -Path '/api/v1/runs' -Body $payload -Headers $monitorHeaders
        if ($startResponse.StatusCode -ne 202) {
            $redactedSummary = '本机 Runner 未接受固定场景；未重试。'
            throw '固定场景创建失败。'
        }
        $started = ConvertFrom-MonitorJson $startResponse.Body
        $runId = [string] $started.run_id
        if ($runId -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$' -or [string] $started.scenario_id -cne $scenario.Id) {
            $redactedSummary = '本机 Runner 返回的运行关联无效；已停止。'
            throw '无效的运行关联。'
        }
        if ([string] $started.provenance.run_origin -cne 'MONITOR' -or
            [string] $started.provenance.monitor_profile_id -cne $Profile -or
            [string] $started.provenance.monitor_request_id -cne $monitorRequestId) {
            $redactedSummary = '本机 Runner 未保留固定监测来源关联；已停止。'
            throw '监测来源关联未保留。'
        }

        $deadline = [DateTimeOffset]::UtcNow.Add($runTimeout)
        $terminal = $null
        while ([DateTimeOffset]::UtcNow -lt $deadline) {
            $pollResponse = Invoke-LocalRunnerRequest -Method GET -Path ("/api/v1/runs/{0}" -f $runId)
            if ($pollResponse.StatusCode -ne 200) {
                $redactedSummary = '无法读取已创建的固定运行；未重试提交。'
                throw '运行查询失败。'
            }
            $current = ConvertFrom-MonitorJson $pollResponse.Body
            if ([string] $current.run_id -cne $runId -or [string] $current.scenario_id -cne $scenario.Id) {
                $redactedSummary = '运行查询关联不匹配；已停止。'
                throw '运行查询关联不匹配。'
            }
            if ([string] $current.state -in $terminalStates) {
                $terminal = $current
                break
            }
            Start-Sleep -Milliseconds $pollDelayMilliseconds
        }

        if ($null -eq $terminal) {
            $redactedSummary = '固定运行在时限内未进入终态；未取消、未重试。'
            throw '固定运行超时。'
        }

        if ([string] $terminal.state -cne 'PASSED') {
            $failureStage = Get-FailureStage -Run $terminal -DefaultStage $scenario.Stage
            $terminalCode = if ($terminal.error_code) { $terminal.error_code } else { $terminal.observed_code }
            $resultName = if ([string] $terminal.state -ceq 'BLOCKED' -and (Test-AuthorizationBlocked $terminalCode)) { 'Not authorized' } else { 'Fail' }
            $redactedSummary = '固定场景未通过；已停止后续监测且未重试。'
            throw '固定场景返回非通过终态。'
        }
        if ([string] $terminal.evidence_integrity -cne 'VERIFIED' -or [string]::IsNullOrWhiteSpace([string] $terminal.final_commit_id)) {
            $redactedSummary = '固定场景终态缺少已验证的最终证据；已停止。'
            throw '最终证据未验证。'
        }
        if ([string] $terminal.provenance.run_origin -cne 'MONITOR' -or
            [string] $terminal.provenance.monitor_profile_id -cne $Profile -or
            [string] $terminal.provenance.monitor_request_id -cne $monitorRequestId) {
            $redactedSummary = '固定运行终态的监测来源关联不匹配；已停止。'
            throw '终态监测来源关联不匹配。'
        }
        $completedCount++
    }

    $resultName = 'Pass'
    $failureStage = '无'
    $redactedSummary = "${completedCount}/$($selectedProfile.Scenarios.Count) 个固定场景通过；所有控制请求仅访问本机 Runner。"
}
catch {
    if ($resultName -eq 'Pass') { $resultName = 'Fail' }
}
finally {
    if ($httpClient) { $httpClient.Dispose() }
}

if (-not $OfflineFixture) {
    $summaryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\runtime\monitor-summaries'))
    [IO.Directory]::CreateDirectory($summaryRoot) | Out-Null
    $summaryPath = Join-Path $summaryRoot ($monitorRequestId + '.json')
    $temporaryPath = $summaryPath + '.tmp'
    $summaryDocument = [ordered]@{
        monitor_name = $selectedProfile.Name
        result = $resultName
        utc_time = $monitorUtc
        request_id = $monitorRequestId
        failure_stage = $failureStage
        redacted_summary = $redactedSummary
    } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText($temporaryPath, $summaryDocument, [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temporaryPath, $summaryPath)
}

Write-MonitorResult -Name $selectedProfile.Name -Result $resultName -Utc $monitorUtc -RequestId $monitorRequestId -Failure $failureStage -Summary $redactedSummary
if ($resultName -cne 'Pass') { exit 1 }
exit 0
