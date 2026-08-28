[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $BatchId,

    [Parameter(Mandatory)]
    [string] $TrackId,

    [Parameter(Mandatory)]
    [string] $Status,

    [Parameter(Mandatory)]
    [string] $ReviewerAlias,

    [Parameter(Mandatory)]
    [hashtable] $Checklist,

    [DateTimeOffset] $ObservedAtUtc = [DateTimeOffset]::UtcNow
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$commonStatuses = @(
    'PASSED',
    'FAILED',
    'BLOCKED',
    'INCONCLUSIVE',
    'NOT_AUTHORIZED',
    'DEFERRED_BY_DESIGN'
)

$trackDefinitions = [ordered]@{
    release_deployment = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'canonical_entry_verified',
            'release_metadata_verified',
            'setup_artifact_verified',
            'update_zip_artifact_verified',
            'installation_result_verified',
            'provider_provenance_labeled_unverified'
        )
    }
    clean_install_enrollment = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'prior_per_user_state_backed_up',
            'clean_install_verified',
            'new_identity_generated',
            'enrollment_verified',
            'online_verified'
        )
    }
    legacy_bootstrap = [ordered]@{
        statuses = @($commonStatuses) + 'NOT_APPLICABLE'
        checks = @(
            'applicability_reviewed',
            'affected_legacy_device_present',
            'canonical_setup_path_confirmed',
            'conclusion_supported'
        )
    }
    proxy_bypass_restore = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'floating_direct_verified',
            'enrollment_direct_verified',
            'websocket_direct_verified',
            'registry_direct_verified',
            'update_discovery_direct_verified',
            'command_direct_verified',
            'shutdown_direct_verified',
            'original_proxy_restored',
            'product_proxy_settings_unchanged'
        )
    }
    update_e2e = [ordered]@{
        statuses = @($commonStatuses) + 'RISK_ACCEPTED'
        checks = @(
            'later_approved_version_available',
            'update_executed_end_to_end',
            'rollback_verified',
            'deferral_or_risk_decision_retained_externally'
        )
    }
    command_safety_failure = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'missing_command_id_rejected',
            'non_object_args_rejected',
            'fixed_unknown_command_rejected',
            'no_revit_execution_observed'
        )
    }
    command_oracle = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'document_matched',
            'active_view_matched',
            'revit_version_matched',
            'model_unchanged'
        )
    }
    websocket_recovery = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'authority_verified',
            'offline_observed',
            'reconnect_observed',
            'network_transition_manually_controlled'
        )
    }
    multi_device = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'separate_device_or_vm_used',
            'separate_identity_generated',
            'user_state_not_copied',
            'session_isolation_verified'
        )
    }
    exit_restart = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'graceful_exit_observed',
            'offline_observed',
            'restart_observed',
            'online_restored'
        )
    }
    ai_session = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'approved_key_configured_outside_evidence',
            'fixed_tool_free_prompt_used',
            'response_lifecycle_verified',
            'secret_and_prompt_content_excluded'
        )
    }
    p0_p1_closure = [ordered]@{
        statuses = $commonStatuses
        checks = @(
            'no_open_sev0',
            'no_open_sev1',
            'ai_material_complete',
            'multi_device_material_complete',
            'required_evidence_complete'
        )
    }
}

function Assert-NoReparsePoint([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'Manual evidence output directories must not be symbolic links or junctions.'
    }
}

if ($BatchId -cnotmatch '^ab_[a-f0-9]{32}$') {
    throw 'BatchId is not a canonical schema v2 acceptance batch id.'
}

if ([string]::IsNullOrWhiteSpace($ReviewerAlias) -or
    $ReviewerAlias -notmatch '^[\p{L}\p{N}][\p{L}\p{N}._-]{0,63}$') {
    throw 'ReviewerAlias is not a safe reviewer alias.'
}

if (@($trackDefinitions.Keys) -cnotcontains $TrackId) {
    throw 'TrackId is not a registered schema v2 manual acceptance track.'
}

$definition = $trackDefinitions[$TrackId]
if (@($definition.statuses) -cnotcontains $Status) {
    throw 'Status is not allowed for the selected manual acceptance track.'
}

$expectedChecks = @($definition.checks)
$actualKeys = @($Checklist.Keys | ForEach-Object { [string] $_ })
if ($actualKeys.Count -ne $expectedChecks.Count -or
    @($actualKeys | Where-Object { $expectedChecks -cnotcontains $_ }).Count -ne 0 -or
    @($expectedChecks | Where-Object { $actualKeys -cnotcontains $_ }).Count -ne 0) {
    throw ('Checklist must contain exactly these fixed boolean items: ' + ($expectedChecks -join ', '))
}

$normalizedChecklist = [ordered]@{}
foreach ($checkName in $expectedChecks) {
    if ($Checklist[$checkName] -isnot [bool]) {
        throw 'Every checklist value must be a Boolean.'
    }
    $normalizedChecklist[$checkName] = [bool] $Checklist[$checkName]
}

if ($Status -ceq 'PASSED' -and @($normalizedChecklist.Values | Where-Object { -not $_ }).Count -ne 0) {
    throw 'PASSED requires every fixed checklist item to be true.'
}

if ($Status -ceq 'NOT_APPLICABLE' -and
    (-not $normalizedChecklist.applicability_reviewed -or
     $normalizedChecklist.affected_legacy_device_present -or
     -not $normalizedChecklist.conclusion_supported)) {
    throw 'NOT_APPLICABLE requires a reviewed, supported conclusion with no affected legacy device.'
}

if ($Status -ceq 'RISK_ACCEPTED' -and
    -not $normalizedChecklist.deferral_or_risk_decision_retained_externally) {
    throw 'RISK_ACCEPTED requires the external risk decision to be retained.'
}

if ($ObservedAtUtc.Offset -ne [TimeSpan]::Zero) {
    throw 'ObservedAtUtc must use the UTC +00:00 offset.'
}

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtimeRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'runtime'))
$manualRoot = [IO.Path]::GetFullPath((Join-Path $runtimeRoot 'manual-evidence'))
$batchRoot = [IO.Path]::GetFullPath((Join-Path $manualRoot $BatchId))
$manualPrefix = $manualRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $batchRoot.StartsWith($manualPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Manual evidence output escaped the controlled runtime directory.'
}

foreach ($directory in @($runtimeRoot, $manualRoot, $batchRoot)) {
    Assert-NoReparsePoint $directory
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Assert-NoReparsePoint $directory
}

$timestampSlug = $ObservedAtUtc.ToUniversalTime().ToString('yyyyMMddTHHmmssfffZ')
$slug = '{0}-{1}-{2}' -f $TrackId, $timestampSlug, [guid]::NewGuid().ToString('N').Substring(0, 12)
if ($slug.Length -gt 96 -or $slug -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$') {
    throw 'Generated controlled evidence slug is invalid.'
}

$evidenceReference = "controlled-evidence:$slug"
$record = [ordered]@{
    record_schema_version = 1
    acceptance_schema_version = 2
    contract_id = 'revit-executor-formal-2.0.6'
    batch_id = $BatchId
    track_id = $TrackId
    status = $Status
    observed_at_utc = $ObservedAtUtc.ToUniversalTime().ToString('O')
    reviewer_alias = $ReviewerAlias
    evidence_reference = $evidenceReference
    checklist = $normalizedChecklist
}

$finalPath = Join-Path $batchRoot "$slug.json"
$temporaryPath = Join-Path $batchRoot ".$slug.tmp"
$json = ($record | ConvertTo-Json -Depth 6) + [Environment]::NewLine
$utf8NoBom = [Text.UTF8Encoding]::new($false)

try {
    $stream = [IO.FileStream]::new(
        $temporaryPath,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None,
        4096,
        [IO.FileOptions]::WriteThrough)
    try {
        $writer = [IO.StreamWriter]::new($stream, $utf8NoBom)
        try {
            $writer.Write($json)
            $writer.Flush()
            $stream.Flush($true)
        }
        finally {
            $writer.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }

    Move-Item -LiteralPath $temporaryPath -Destination $finalPath
}
catch {
    if (Test-Path -LiteralPath $temporaryPath -PathType Leaf) {
        Remove-Item -LiteralPath $temporaryPath -Force
    }
    throw
}

Write-Output $evidenceReference
