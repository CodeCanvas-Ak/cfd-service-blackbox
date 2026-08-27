[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('cfd-runtime-recovery-tools-tests-' + [guid]::NewGuid().ToString('N'))
$expectedPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$testRoot = [IO.Path]::GetFullPath($testRoot)
if (-not $testRoot.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase) -or
    -not [IO.Path]::GetFileName($testRoot).StartsWith('cfd-runtime-recovery-tools-tests-', [StringComparison]::Ordinal)) {
    throw 'Unsafe test root.'
}

function Write-Utf8NoBom([string] $Path, [string] $Content) {
    [IO.File]::WriteAllText($Path, $Content, [Text.UTF8Encoding]::new($false))
}

try {
    $backup = Join-Path $testRoot 'backup'
    $payload = Join-Path $backup 'payload'
    $run = Join-Path $payload 'runs/synthetic-run'
    [IO.Directory]::CreateDirectory($run) | Out-Null

    $resultPath = Join-Path $run 'result.json'
    $eventsPath = Join-Path $run 'events.jsonl'
    $markerPath = Join-Path $run 'final.commit'
    Write-Utf8NoBom $resultPath '{"schema_version":1,"run_id":"synthetic-run","state":"INTERRUPTED","final_commit_id":"fixture-commit"}'
    Write-Utf8NoBom $eventsPath ('{"schema_version":1,"type":"run.completed","run_id":"synthetic-run","final_commit_id":"fixture-commit"}' + [Environment]::NewLine)
    $resultSha = (Get-FileHash -LiteralPath $resultPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $eventsSha = (Get-FileHash -LiteralPath $eventsPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Utf8NoBom $markerPath (([ordered]@{
        schema_version = 1
        id = 'fixture-commit'
        result_sha256 = $resultSha
        events_sha256 = $eventsSha
    } | ConvertTo-Json -Compress) + [Environment]::NewLine)

    $payloadPrefix = $payload.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $files = @(
        Get-ChildItem -LiteralPath $payload -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
            [ordered]@{
                path = $_.FullName.Substring($payloadPrefix.Length).Replace('\', '/')
                length = $_.Length
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        }
    )
    $manifest = [ordered]@{
        schema_version = 1
        created_at_utc = [DateTimeOffset]::UtcNow.ToString('O')
        file_count = $files.Count
        total_bytes = [long](($files | Measure-Object -Property length -Sum).Sum)
        files = $files
    }
    Write-Utf8NoBom (Join-Path $backup 'manifest.json') (($manifest | ConvertTo-Json -Depth 8) + [Environment]::NewLine)

    $verified = & (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backup
    if ($verified.status -ne 'VERIFIED' -or $verified.verified_final_commits -ne 1) { throw 'Backup verification did not prove the synthetic final.commit.' }

    $restoreParent = Join-Path $testRoot 'restore-parent/runtime'
    [IO.Directory]::CreateDirectory($restoreParent) | Out-Null
    $destination = Join-Path $restoreParent 'blackbox-runs'
    $dryRun = & (Join-Path $PSScriptRoot 'Restore-CFDRuntimeBackup.ps1') -BackupDirectory $backup -DestinationRuntimeRoot $destination
    if ($dryRun.mode -ne 'DRY_RUN' -or (Test-Path -LiteralPath $destination)) { throw 'Restore dry-run wrote to the destination.' }

    & (Join-Path $PSScriptRoot 'Restore-CFDRuntimeBackup.ps1') `
        -BackupDirectory $backup `
        -DestinationRuntimeRoot $destination `
        -Apply `
        -ConfirmDestinationQuiesced `
        -ApprovalReference 'TEST-ONLY' | Out-Null
    $restored = & (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backup -PayloadRootOverride $destination
    if ($restored.status -ne 'VERIFIED') { throw 'Applied restore verification failed.' }

    Write-Utf8NoBom (Join-Path $destination 'runs/synthetic-run/result.json') '{}'
    $tamperRejected = $false
    try {
        & (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backup -PayloadRootOverride $destination | Out-Null
    }
    catch { $tamperRejected = $true }
    if (-not $tamperRejected) { throw 'Tampered restored data was not rejected.' }

    Write-Output 'Runtime recovery tool tests passed: verify, dry-run, apply, and tamper rejection.'
}
finally {
    if (Test-Path -LiteralPath $testRoot) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        if ($resolved.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($resolved).StartsWith('cfd-runtime-recovery-tools-tests-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
