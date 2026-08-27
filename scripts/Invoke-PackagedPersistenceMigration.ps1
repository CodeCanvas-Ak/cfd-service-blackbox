[CmdletBinding()]
param(
    [string] $PackageRoot,
    [switch] $Apply,
    [switch] $ConfirmRuntimeQuiesced,
    [switch] $ConfirmBackupCreated
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $PackageRoot = Join-Path $PSScriptRoot '..'
}
$packageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path
$assemblyPath = Join-Path $packageRoot 'app/CFDServiceBlackbox.dll'
if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
    throw "Packaged application assembly is missing: $assemblyPath"
}
if ($Apply -and (-not $ConfirmRuntimeQuiesced -or -not $ConfirmBackupCreated)) {
    throw 'Applied migration requires -ConfirmRuntimeQuiesced and -ConfirmBackupCreated. Run the default dry-run first.'
}

$arguments = @($assemblyPath, '--migrate-persistence')
if ($Apply) {
    $arguments += @('--apply', '--confirm-runtime-quiesced', '--confirm-backup-created')
}
Push-Location $packageRoot
try {
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Packaged persistence migration failed.' }
}
finally {
    Pop-Location
}
