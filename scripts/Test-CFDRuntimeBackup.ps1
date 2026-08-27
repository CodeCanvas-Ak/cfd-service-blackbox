[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $BackupDirectory,
    [string] $PayloadRootOverride
)

$ErrorActionPreference = 'Stop'
$backupRoot = (Resolve-Path -LiteralPath $BackupDirectory).Path
$manifestPath = Join-Path $backupRoot 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Backup manifest is missing: $manifestPath"
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.schema_version -ne 1) {
    throw "Unsupported backup manifest schema_version: $($manifest.schema_version)"
}

$payloadRoot = if ([string]::IsNullOrWhiteSpace($PayloadRootOverride)) {
    Join-Path $backupRoot 'payload'
} else {
    [IO.Path]::GetFullPath($PayloadRootOverride)
}
if (-not (Test-Path -LiteralPath $payloadRoot -PathType Container)) {
    throw "Backup payload is missing: $payloadRoot"
}
$payloadRoot = (Resolve-Path -LiteralPath $payloadRoot).Path
$payloadPrefix = $payloadRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (@(Get-ChildItem -LiteralPath $payloadRoot -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) {
    throw 'Backup payload contains a symbolic link or junction.'
}

function Resolve-ManifestChild([string] $RelativePath) {
    if ([string]::IsNullOrWhiteSpace($RelativePath) -or
        [IO.Path]::IsPathRooted($RelativePath) -or
        $RelativePath -match '(^|[\\/])\.\.([\\/]|$)') {
        throw "Unsafe manifest path: $RelativePath"
    }
    $candidate = [IO.Path]::GetFullPath((Join-Path $payloadRoot ($RelativePath -replace '/', [IO.Path]::DirectorySeparatorChar)))
    if (-not $candidate.StartsWith($payloadPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Manifest path escaped payload root: $RelativePath"
    }
    return $candidate
}

$declared = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in @($manifest.files)) {
    $relative = [string]$entry.path
    if (-not $declared.Add($relative)) { throw "Duplicate manifest path: $relative" }
    $path = Resolve-ManifestChild $relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Manifest file is missing: $relative" }
    $file = Get-Item -LiteralPath $path
    if ($file.Length -ne [long]$entry.length) { throw "Length mismatch: $relative" }
    $sha = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($sha -ne ([string]$entry.sha256).ToLowerInvariant()) { throw "SHA-256 mismatch: $relative" }
}

$actualFiles = @(Get-ChildItem -LiteralPath $payloadRoot -Recurse -File -Force)
if ($actualFiles.Count -ne $declared.Count) {
    throw "Payload file count mismatch: manifest=$($declared.Count), actual=$($actualFiles.Count)"
}
foreach ($file in $actualFiles) {
    $relative = $file.FullName.Substring($payloadPrefix.Length).Replace('\', '/')
    if (-not $declared.Contains($relative)) { throw "Undeclared payload file: $relative" }
}

$verifiedCommits = 0
$runsRoot = Join-Path $payloadRoot 'runs'
if (Test-Path -LiteralPath $runsRoot -PathType Container) {
    foreach ($markerPath in @(Get-ChildItem -LiteralPath $runsRoot -Recurse -File -Filter 'final.commit')) {
        $runDirectory = $markerPath.Directory.FullName
        $runId = $markerPath.Directory.Name
        $resultPath = Join-Path $runDirectory 'result.json'
        $eventsPath = Join-Path $runDirectory 'events.jsonl'
        if (-not (Test-Path -LiteralPath $resultPath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $eventsPath -PathType Leaf)) {
            throw "Committed run is missing result.json or events.jsonl: $runId"
        }
        $marker = Get-Content -LiteralPath $markerPath.FullName -Raw | ConvertFrom-Json
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
        if ([string]$result.run_id -ne $runId -or [string]$marker.id -ne [string]$result.final_commit_id) {
            throw "final.commit identity mismatch: $runId"
        }
        $resultSha = (Get-FileHash -LiteralPath $resultPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $eventsSha = (Get-FileHash -LiteralPath $eventsPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($resultSha -ne ([string]$marker.result_sha256).ToLowerInvariant() -or
            $eventsSha -ne ([string]$marker.events_sha256).ToLowerInvariant()) {
            throw "final.commit SHA-256 mismatch: $runId"
        }
        $events = Get-Content -LiteralPath $eventsPath -Raw
        if (-not $events.Contains('"type":"run.completed"') -or
            -not $events.Contains(('"final_commit_id":"' + [string]$result.final_commit_id + '"'))) {
            throw "Committed run is missing its terminal event binding: $runId"
        }
        $verifiedCommits++
    }
}

[pscustomobject]@{
    backup_directory = $backupRoot
    payload_root = $payloadRoot
    file_count = $actualFiles.Count
    total_bytes = [long](($actualFiles | Measure-Object -Property Length -Sum).Sum)
    verified_final_commits = $verifiedCommits
    status = 'VERIFIED'
}
