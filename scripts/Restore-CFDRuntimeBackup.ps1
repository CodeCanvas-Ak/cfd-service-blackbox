[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $BackupDirectory,
    [Parameter(Mandatory)]
    [string] $DestinationRuntimeRoot,
    [switch] $Apply,
    [switch] $ConfirmDestinationQuiesced,
    [switch] $QuarantineExisting,
    [string] $ApprovalReference
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$backupRoot = (Resolve-Path -LiteralPath $BackupDirectory).Path
$payloadRoot = Join-Path $backupRoot 'payload'
$verification = & (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backupRoot

$destinationFull = [IO.Path]::GetFullPath($DestinationRuntimeRoot)
$userProfile = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
$usersRoot = [IO.Path]::GetDirectoryName($userProfile)
foreach ($broadPath in @([IO.Path]::GetPathRoot($destinationFull), $repoRoot, $userProfile, $usersRoot)) {
    if (-not [string]::IsNullOrWhiteSpace($broadPath) -and
        $destinationFull.Equals([IO.Path]::GetFullPath($broadPath), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'DestinationRuntimeRoot is too broad.'
    }
}
$backupPrefix = $backupRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$destinationPrefix = $destinationFull.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ($destinationFull.Equals($backupRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $destinationFull.StartsWith($backupPrefix, [StringComparison]::OrdinalIgnoreCase) -or
    $backupRoot.StartsWith($destinationPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Backup and restore destination must not contain each other.'
}
$parent = [IO.Path]::GetDirectoryName($destinationFull)
if ([string]::IsNullOrWhiteSpace($parent) -or -not (Test-Path -LiteralPath $parent -PathType Container)) {
    throw 'The destination parent directory must already exist.'
}

if (-not $Apply) {
    [pscustomobject]@{
        mode = 'DRY_RUN'
        backup_status = $verification.status
        destination = $destinationFull
        destination_exists = Test-Path -LiteralPath $destinationFull
        file_count = $verification.file_count
        total_bytes = $verification.total_bytes
        verified_final_commits = $verification.verified_final_commits
        next_step = 'Re-run with -Apply, -ConfirmDestinationQuiesced and a non-secret -ApprovalReference. Existing destinations also require -QuarantineExisting.'
    }
    return
}

if (-not $ConfirmDestinationQuiesced) { throw 'Refusing restore: confirm that destination runtime writes are quiesced.' }
if ([string]::IsNullOrWhiteSpace($ApprovalReference)) { throw 'ApprovalReference is required for an applied restore.' }
if ((Test-Path -LiteralPath $destinationFull) -and -not $QuarantineExisting) {
    throw 'Destination already exists. Use dry-run first, then explicitly choose -QuarantineExisting to preserve it before restore.'
}

$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$stage = "$destinationFull.restore-staging-$stamp-" + [guid]::NewGuid().ToString('N')
$quarantine = "$destinationFull.pre-restore-$stamp"
$failedRestore = "$destinationFull.failed-restore-$stamp"
foreach ($path in @($stage, $quarantine, $failedRestore)) {
    if (Test-Path -LiteralPath $path) { throw "Safety path already exists: $path" }
}

[IO.Directory]::CreateDirectory($stage) | Out-Null
foreach ($item in @(Get-ChildItem -LiteralPath $payloadRoot -Force)) {
    Copy-Item -LiteralPath $item.FullName -Destination $stage -Recurse -Force
}
& (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backupRoot -PayloadRootOverride $stage | Out-Host

$existingQuarantined = $false
try {
    if (Test-Path -LiteralPath $destinationFull) {
        Move-Item -LiteralPath $destinationFull -Destination $quarantine
        $existingQuarantined = $true
    }
    Move-Item -LiteralPath $stage -Destination $destinationFull
    & (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $backupRoot -PayloadRootOverride $destinationFull | Out-Host
}
catch {
    if (Test-Path -LiteralPath $destinationFull) {
        Move-Item -LiteralPath $destinationFull -Destination $failedRestore
    }
    if ($existingQuarantined -and (Test-Path -LiteralPath $quarantine)) {
        Move-Item -LiteralPath $quarantine -Destination $destinationFull
    }
    throw
}

Write-Output "Runtime restore applied and verified: $destinationFull"
if ($existingQuarantined) { Write-Output "Previous runtime preserved at: $quarantine" }
Write-Output 'Restart and local health checks remain a separate, explicitly controlled step.'
