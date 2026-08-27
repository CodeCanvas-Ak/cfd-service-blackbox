[CmdletBinding()]
param(
    [string] $SourceRuntimeRoot,
    [Parameter(Mandatory)]
    [string] $DestinationRoot,
    [Parameter(Mandatory)]
    [string] $ApprovalReference,
    [switch] $ConfirmSourceQuiesced,
    [switch] $ConfirmEncryptedApprovedDestination
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($SourceRuntimeRoot)) {
    $SourceRuntimeRoot = Join-Path $repoRoot 'runtime/blackbox-runs'
}
if (-not $ConfirmSourceQuiesced) { throw 'Refusing backup: confirm that runtime writes are quiesced.' }
if (-not $ConfirmEncryptedApprovedDestination) { throw 'Refusing backup: confirm an enterprise-approved encrypted internal destination.' }
if ([string]::IsNullOrWhiteSpace($ApprovalReference)) { throw 'ApprovalReference is required and must not contain a secret.' }

$sourceRoot = (Resolve-Path -LiteralPath $SourceRuntimeRoot).Path
$repoPrefix = $repoRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$userProfile = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
$usersRoot = [IO.Path]::GetDirectoryName($userProfile)
foreach ($broadPath in @([IO.Path]::GetPathRoot($sourceRoot), $repoRoot, $userProfile, $usersRoot)) {
    if (-not [string]::IsNullOrWhiteSpace($broadPath) -and
        $sourceRoot.Equals([IO.Path]::GetFullPath($broadPath), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'SourceRuntimeRoot is too broad to back up safely.'
    }
}
$destinationFull = [IO.Path]::GetFullPath($DestinationRoot)
if ($destinationFull.Equals([IO.Path]::GetPathRoot($destinationFull), [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Backup destination root is too broad.'
}
if ($destinationFull.Equals($repoRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $destinationFull.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Backup destination must be outside the Git repository.'
}
$sourcePrefix = $sourceRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$destinationPrefixCandidate = $destinationFull.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ($destinationFull.Equals($sourceRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $destinationFull.StartsWith($sourcePrefix, [StringComparison]::OrdinalIgnoreCase) -or
    $sourceRoot.StartsWith($destinationPrefixCandidate, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Backup source and destination must not contain each other.'
}
if (@(Get-ChildItem -LiteralPath $sourceRoot -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) {
    throw 'Runtime backup refuses symbolic links or junctions.'
}
[IO.Directory]::CreateDirectory($destinationFull) | Out-Null
$destinationRoot = (Resolve-Path -LiteralPath $destinationFull).Path

$timestamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$backupName = "cfd-runtime-$timestamp"
$finalDirectory = Join-Path $destinationRoot $backupName
$stageDirectory = Join-Path $destinationRoot (".$backupName.partial-" + [guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $finalDirectory) { throw "Backup already exists: $finalDirectory" }
[IO.Directory]::CreateDirectory($stageDirectory) | Out-Null
$payloadRoot = Join-Path $stageDirectory 'payload'
[IO.Directory]::CreateDirectory($payloadRoot) | Out-Null

function Get-RelativeChildPath([string] $Root, [string] $Path) {
    $prefix = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Source path escaped runtime root: $full" }
    return $full.Substring($prefix.Length).Replace('\', '/')
}

foreach ($item in @(Get-ChildItem -LiteralPath $sourceRoot -Force)) {
    Copy-Item -LiteralPath $item.FullName -Destination $payloadRoot -Recurse -Force
}

$files = @(
    Get-ChildItem -LiteralPath $payloadRoot -Recurse -File -Force |
        Sort-Object FullName |
        ForEach-Object {
            [ordered]@{
                path = Get-RelativeChildPath $payloadRoot $_.FullName
                length = $_.Length
                last_write_time_utc = $_.LastWriteTimeUtc.ToString('O')
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        }
)
$approvalBytes = [Text.Encoding]::UTF8.GetBytes($ApprovalReference.Trim())
$sha256 = [Security.Cryptography.SHA256]::Create()
try { $approvalHash = $sha256.ComputeHash($approvalBytes) }
finally { $sha256.Dispose() }
$approvalHashHex = -join ($approvalHash | ForEach-Object { $_.ToString('x2') })
$manifest = [ordered]@{
    schema_version = 1
    created_at_utc = [DateTimeOffset]::UtcNow.ToString('O')
    source_name = [IO.Path]::GetFileName($sourceRoot)
    source_quiesced_confirmed = $true
    approved_encrypted_destination_confirmed = $true
    approval_reference_fingerprint = 'sha256:' + $approvalHashHex.Substring(0, 16)
    file_count = $files.Count
    total_bytes = [long](($files | Measure-Object -Property length -Sum).Sum)
    files = $files
}
$manifestJson = $manifest | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText(
    (Join-Path $stageDirectory 'manifest.json'),
    $manifestJson + [Environment]::NewLine,
    [Text.UTF8Encoding]::new($false))

& (Join-Path $PSScriptRoot 'Test-CFDRuntimeBackup.ps1') -BackupDirectory $stageDirectory | Out-Host
Move-Item -LiteralPath $stageDirectory -Destination $finalDirectory
Write-Output "Runtime backup created and verified: $finalDirectory"
Write-Output 'The source runtime was not modified.'
