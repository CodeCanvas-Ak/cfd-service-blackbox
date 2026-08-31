[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$manualRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'runtime/manual-evidence'))
$testBatchId = 'ab_' + [guid]::NewGuid().ToString('N')
$testBatchRoot = [IO.Path]::GetFullPath((Join-Path $manualRoot $testBatchId))
$manualPrefix = $manualRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $testBatchRoot.StartsWith($manualPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Unsafe manual evidence test directory.'
}

$scriptPath = Join-Path $PSScriptRoot 'New-ManualAcceptanceEvidence.ps1'
$observedAt = [DateTimeOffset]::Parse('2026-08-28T02:03:04Z')
$validChecklist = @{
    missing_command_id_rejected = $true
    non_object_args_rejected = $true
    fixed_unknown_command_rejected = $true
    no_revit_execution_observed = $true
}
$validAiSessionSummary = @{
    http_status = 200
    content_type = 'text/event-stream'
    text_event_count = 9
    first_business_event_ms = 9900
    terminal_event = 'done'
    terminal_event_ms = 18000
    tool_event_count = 0
    retry_event_count = 0
    conversation_persisted = $true
}
$trackCases = [ordered]@{
    release_deployment = [ordered]@{ status = 'PASSED'; checklist = @{
        canonical_entry_verified = $true; release_metadata_verified = $true
        setup_artifact_verified = $true; update_zip_artifact_verified = $true
        installation_result_verified = $true; provider_provenance_labeled_unverified = $true
    } }
    clean_install_enrollment = [ordered]@{ status = 'PASSED'; checklist = @{
        prior_per_user_state_backed_up = $true; clean_install_verified = $true
        new_identity_generated = $true; enrollment_verified = $true; online_verified = $true
    } }
    legacy_bootstrap = [ordered]@{ status = 'NOT_APPLICABLE'; checklist = @{
        applicability_reviewed = $true; affected_legacy_device_present = $false
        canonical_setup_path_confirmed = $true; conclusion_supported = $true
    } }
    proxy_bypass_restore = [ordered]@{ status = 'PASSED'; checklist = @{
        floating_direct_verified = $true; enrollment_direct_verified = $true
        websocket_direct_verified = $true; registry_direct_verified = $true
        update_discovery_direct_verified = $true; command_direct_verified = $true
        shutdown_direct_verified = $true; original_proxy_restored = $true
        product_proxy_settings_unchanged = $true
    } }
    update_e2e = [ordered]@{ status = 'DEFERRED_BY_DESIGN'; checklist = @{
        later_approved_version_available = $false; update_executed_end_to_end = $false
        rollback_verified = $false; deferral_or_risk_decision_retained_externally = $true
    } }
    command_safety_failure = [ordered]@{ status = 'PASSED'; checklist = $validChecklist }
    command_oracle = [ordered]@{ status = 'PASSED'; checklist = @{
        document_matched = $true; active_view_matched = $true
        revit_version_matched = $true; model_unchanged = $true
    } }
    websocket_recovery = [ordered]@{ status = 'PASSED'; checklist = @{
        authority_verified = $true; offline_observed = $true
        reconnect_observed = $true; network_transition_manually_controlled = $true
    } }
    exit_restart = [ordered]@{ status = 'PASSED'; checklist = @{
        graceful_exit_observed = $true; offline_observed = $true
        restart_observed = $true; online_restored = $true
    } }
    ai_session = [ordered]@{ status = 'PASSED'; checklist = @{
        test_key_configured_outside_evidence = $true; fixed_tool_free_prompt_used = $true
        response_lifecycle_verified = $true; secret_and_prompt_content_excluded = $true
    }; ai_session_summary = $validAiSessionSummary }
    p0_p1_closure = [ordered]@{ status = 'PASSED'; checklist = @{
        no_open_sev0 = $true; no_open_sev1 = $true; ai_material_complete = $true
        required_evidence_complete = $true
    } }
}

git -C $repoRoot check-ignore --quiet -- "runtime/manual-evidence/$testBatchId/probe.json"
if ($LASTEXITCODE -ne 0) {
    throw 'The controlled manual evidence directory is not ignored by Git.'
}

function Assert-Rejected([scriptblock] $Action, [string] $Message) {
    $rejected = $false
    try {
        & $Action
    }
    catch {
        $rejected = $true
    }
    if (-not $rejected) { throw $Message }
}

try {
    $references = @{}
    foreach ($trackCase in $trackCases.GetEnumerator()) {
        $optionalParameters = @{}
        if ($trackCase.Value.Contains('ai_session_summary')) {
            $optionalParameters.AiSessionSummary = $trackCase.Value.ai_session_summary
        }
        $references[$trackCase.Key] = & $scriptPath `
            -BatchId $testBatchId `
            -TrackId $trackCase.Key `
            -Status $trackCase.Value.status `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $trackCase.Value.checklist `
            @optionalParameters
    }

    $reference = [string] $references['command_safety_failure']

    if ($reference -notmatch '^controlled-evidence:([A-Za-z0-9][A-Za-z0-9._-]{0,95})$') {
        throw 'The recorder did not return a controlled evidence reference.'
    }

    $slug = $Matches[1]
    $evidencePath = Join-Path $testBatchRoot "$slug.json"
    if (-not (Test-Path -LiteralPath $evidencePath -PathType Leaf)) {
        throw 'The evidence record was not written beneath the expected batch directory.'
    }

    $record = Get-Content -LiteralPath $evidencePath -Raw | ConvertFrom-Json
    $propertyNames = @($record.PSObject.Properties.Name)
    $expectedProperties = @(
        'record_schema_version',
        'acceptance_schema_version',
        'contract_id',
        'batch_id',
        'track_id',
        'status',
        'observed_at_utc',
        'reviewer_alias',
        'evidence_reference',
        'checklist'
    )
    if ($propertyNames.Count -ne $expectedProperties.Count -or
        @($propertyNames | Where-Object { $_ -notin $expectedProperties }).Count -ne 0) {
        throw 'The evidence record contains an unexpected field.'
    }
    if ($record.record_schema_version -ne 1 -or
        $record.acceptance_schema_version -ne 2 -or
        $record.contract_id -ne 'revit-executor-formal-2.0.6' -or
        $record.batch_id -ne $testBatchId -or
        $record.track_id -ne 'command_safety_failure' -or
        $record.status -ne 'PASSED' -or
        $record.observed_at_utc -ne '2026-08-28T02:03:04.0000000+00:00' -or
        $record.reviewer_alias -ne 'reviewer-01' -or
        $record.evidence_reference -ne $reference) {
        throw 'The evidence record fields did not round-trip exactly.'
    }
    foreach ($property in $record.checklist.PSObject.Properties) {
        if ($property.Value -isnot [bool] -or -not $property.Value) {
            throw 'The fixed checklist did not retain Boolean values.'
        }
    }

    $aiReference = [string] $references['ai_session']
    $aiSlug = $aiReference.Substring('controlled-evidence:'.Length)
    $aiRecord = Get-Content -LiteralPath (Join-Path $testBatchRoot "$aiSlug.json") -Raw | ConvertFrom-Json
    if ($aiRecord.ai_session_summary.http_status -ne 200 -or
        $aiRecord.ai_session_summary.content_type -ne 'text/event-stream' -or
        $aiRecord.ai_session_summary.text_event_count -ne 9 -or
        $aiRecord.ai_session_summary.first_business_event_ms -ne 9900 -or
        $aiRecord.ai_session_summary.terminal_event -ne 'done' -or
        $aiRecord.ai_session_summary.terminal_event_ms -ne 18000 -or
        $aiRecord.ai_session_summary.tool_event_count -ne 0 -or
        $aiRecord.ai_session_summary.retry_event_count -ne 0 -or
        $aiRecord.ai_session_summary.conversation_persisted -ne $true) {
        throw 'The redacted AI session summary did not round-trip exactly.'
    }

    $secretAiSummary = @{} + $validAiSessionSummary
    $secretAiSummary['api_key'] = 'must-not-be-recorded'
    Assert-Rejected {
        & $scriptPath -BatchId $testBatchId -TrackId 'ai_session' -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' -ObservedAtUtc $observedAt `
            -Checklist $trackCases.ai_session.checklist -AiSessionSummary $secretAiSummary
    } 'An AI summary containing a secret field was accepted.'

    Assert-Rejected {
        & $scriptPath -BatchId $testBatchId -TrackId 'ai_session' -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' -ObservedAtUtc $observedAt `
            -Checklist $trackCases.ai_session.checklist
    } 'AI PASSED evidence without a redacted summary was accepted.'

    Assert-Rejected {
        & $scriptPath -BatchId $testBatchId -TrackId 'command_safety_failure' -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' -ObservedAtUtc $observedAt `
            -Checklist $validChecklist -AiSessionSummary $validAiSessionSummary
    } 'An AI summary was accepted for a non-AI track.'

    $bytes = [IO.File]::ReadAllBytes($evidencePath)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        throw 'The evidence JSON must be UTF-8 without a BOM.'
    }

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist @{ missing_command_id_rejected = $true }
    } 'A partial checklist was accepted.'

    $unexpectedChecklist = @{} + $validChecklist
    $unexpectedChecklist['api_key'] = 'not allowed'
    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $unexpectedChecklist
    } 'An arbitrary checklist field was accepted.'

    $nonBooleanChecklist = @{} + $validChecklist
    $nonBooleanChecklist['no_revit_execution_observed'] = 'true'
    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $nonBooleanChecklist
    } 'A non-Boolean checklist value was accepted.'

    $incompletePassedChecklist = @{} + $validChecklist
    $incompletePassedChecklist['no_revit_execution_observed'] = $false
    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $incompletePassedChecklist
    } 'PASSED was accepted with a false checklist item.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'foundation' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'An automated or unknown track was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'multi_device' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'The retired multi_device track was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'COMMAND_SAFETY_FAILURE' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'A non-canonical track id was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'passed' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'A non-canonical status was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'NOT_APPLICABLE' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'A track-specific invalid status was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId 'ab_../../outside' `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc $observedAt `
            -Checklist $validChecklist
    } 'An unsafe batch id was accepted.'

    Assert-Rejected {
        & $scriptPath `
            -BatchId $testBatchId `
            -TrackId 'command_safety_failure' `
            -Status 'PASSED' `
            -ReviewerAlias 'reviewer-01' `
            -ObservedAtUtc ([DateTimeOffset]::Parse('2026-08-28T10:03:04+08:00')) `
            -Checklist $validChecklist
    } 'A non-UTC observation time was accepted.'

    $legacyReference = [string] $references['legacy_bootstrap']
    if ($legacyReference -notmatch '^controlled-evidence:legacy_bootstrap-') {
        throw 'The legacy NOT_APPLICABLE evidence reference was not created.'
    }

    $updateReference = [string] $references['update_e2e']
    if ($updateReference -notmatch '^controlled-evidence:update_e2e-') {
        throw 'The update DEFERRED_BY_DESIGN evidence reference was not created.'
    }

    $jsonFiles = @(Get-ChildItem -LiteralPath $testBatchRoot -File -Filter '*.json')
    $temporaryFiles = @(Get-ChildItem -LiteralPath $testBatchRoot -File -Filter '*.tmp' -Force)
    if ($jsonFiles.Count -ne $trackCases.Count -or $temporaryFiles.Count -ne 0) {
        throw 'Rejected inputs wrote evidence or left a temporary file.'
    }

    Write-Output "Manual acceptance evidence tests passed: tracks=$($trackCases.Count), controlled path, fixed Boolean schema, UTC, and fail-closed inputs."
}
finally {
    if (Test-Path -LiteralPath $testBatchRoot) {
        $resolved = (Resolve-Path -LiteralPath $testBatchRoot).Path
        if ($resolved.StartsWith($manualPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($resolved) -eq $testBatchId) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
