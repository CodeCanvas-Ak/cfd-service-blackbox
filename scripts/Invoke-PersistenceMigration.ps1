[CmdletBinding()]
param(
    [switch] $Apply,
    [switch] $ConfirmRuntimeQuiesced,
    [switch] $ConfirmBackupCreated
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectPath = Join-Path $repoRoot 'src\CFDServiceBlackbox\CFDServiceBlackbox.csproj'
$assemblyPath = Join-Path $repoRoot 'src\CFDServiceBlackbox\bin\Release\net8.0\CFDServiceBlackbox.dll'

if ($Apply -and (-not $ConfirmRuntimeQuiesced -or -not $ConfirmBackupCreated)) {
    throw 'Applied migration requires -ConfirmRuntimeQuiesced and -ConfirmBackupCreated. Run the default dry-run first.'
}

Push-Location $repoRoot
try {
    dotnet build $projectPath -c Release --no-restore --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
        throw 'Offline Release build failed; restore dependencies and build the frontend before migration.'
    }

    $arguments = @($assemblyPath, '--migrate-persistence')
    if ($Apply) {
        $arguments += @('--apply', '--confirm-runtime-quiesced', '--confirm-backup-created')
    }
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Persistence migration command failed.' }
}
finally {
    Pop-Location
}
