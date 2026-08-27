[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$versionPath = Join-Path $repoRoot 'VERSION'

if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
    throw 'VERSION is missing.'
}

$version = (Get-Content -LiteralPath $versionPath -Raw).Trim()
$semVerPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$'
if ($version -notmatch $semVerPattern) {
    throw "VERSION is not valid SemVer 2.0.0: $version"
}

$propsPath = Join-Path $repoRoot 'Directory.Build.props'
$props = Get-Content -LiteralPath $propsPath -Raw
if ($props -notmatch [regex]::Escape("ReadAllText('`$(MSBuildThisFileDirectory)VERSION')")) {
    throw 'Directory.Build.props must derive the .NET version from VERSION.'
}

$package = Get-Content -LiteralPath (Join-Path $repoRoot 'frontend/package.json') -Raw | ConvertFrom-Json
if ($null -ne $package.version) {
    throw 'frontend/package.json must not define an independent product version.'
}

$lockRaw = Get-Content -LiteralPath (Join-Path $repoRoot 'frontend/package-lock.json') -Raw
if ($lockRaw -match '(?s)^\s*\{\s*"name"\s*:\s*"frontend"\s*,\s*"version"\s*:' -or
    $lockRaw -match '(?s)""\s*:\s*\{\s*"name"\s*:\s*"frontend"\s*,\s*"version"\s*:') {
    throw 'frontend/package-lock.json must not define an independent root product version.'
}

Write-Output "Release version contract passed: product=$version; frontend=bound-to-product-package"
