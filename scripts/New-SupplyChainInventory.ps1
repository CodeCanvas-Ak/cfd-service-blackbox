[CmdletBinding()]
param(
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot 'artifacts/supply-chain'
}

$npmLockPaths = @(
    Join-Path $repoRoot 'frontend/package-lock.json'
    Join-Path $repoRoot 'status-portal/package-lock.json'
)
$assetsPaths = @(
    Join-Path $repoRoot 'src/CFDServiceBlackbox/obj/project.assets.json'
    Join-Path $repoRoot 'src/CFDServiceBlackbox.StatusPortal/obj/project.assets.json'
    Join-Path $repoRoot 'tests/CFDServiceBlackbox.Tests/obj/project.assets.json'
    Join-Path $repoRoot 'tests/CFDServiceBlackbox.StatusPortal.Tests/obj/project.assets.json'
)
foreach ($path in $npmLockPaths) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "An npm package-lock.json is required for the offline inventory: $path"
    }
}
foreach ($path in $assetsPaths) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Restored NuGet assets are required for an offline inventory: $path"
    }
}

$components = [System.Collections.Generic.List[object]]::new()
$npmSeen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($npmLockPath in $npmLockPaths) {
    $lock = Get-Content -LiteralPath $npmLockPath -Raw | ConvertFrom-Json -AsHashtable
    foreach ($entry in $lock.packages.GetEnumerator() | Sort-Object Key) {
        if ([string]::IsNullOrWhiteSpace($entry.Key) -or -not $entry.Value.version) { continue }
        $name = if ($entry.Value.name) { [string]$entry.Value.name } else { [IO.Path]::GetFileName($entry.Key) }
        if ($entry.Key -match 'node_modules/(.+)$') { $name = $Matches[1] }
        $version = [string]$entry.Value.version
        if (-not $npmSeen.Add("$name/$version")) { continue }
        $license = if ($entry.Value.license) { [string]$entry.Value.license } else { 'NOASSERTION' }
        $components.Add([ordered]@{
            type = 'library'
            ecosystem = 'npm'
            name = $name
            version = $version
            license = $license
            purl = "pkg:npm/$([Uri]::EscapeDataString($name).Replace('%2F','/'))@$version"
        })
    }
}

$nugetSeen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($assetsPath in $assetsPaths) {
    $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json -AsHashtable
    foreach ($library in $assets.libraries.GetEnumerator() | Sort-Object Key) {
        if ($library.Value.type -ne 'package') { continue }
        $separator = $library.Key.LastIndexOf('/')
        if ($separator -le 0) { continue }
        $name = $library.Key.Substring(0, $separator)
        $version = $library.Key.Substring($separator + 1)
        if (-not $nugetSeen.Add("$name/$version")) { continue }
        $components.Add([ordered]@{
            type = 'library'
            ecosystem = 'nuget'
            name = $name
            version = $version
            license = 'NOASSERTION'
            purl = "pkg:nuget/$([Uri]::EscapeDataString($name))@$version"
        })
    }
}

[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)) | Out-Null
$outputRoot = (Resolve-Path -LiteralPath $OutputDirectory).Path
$generatedAt = [DateTimeOffset]::UtcNow.ToString('O')
$sorted = @($components | Sort-Object ecosystem, name, version)
$licenseInventory = [ordered]@{
    schema_version = 1
    generated_at_utc = $generatedAt
    source = 'locked-and-restored-dependency-metadata'
    notice = 'NOASSERTION entries require owner review before a formal release; no network lookup was performed.'
    components = $sorted
}
$sbom = [ordered]@{
    bomFormat = 'CycloneDX'
    specVersion = '1.5'
    serialNumber = 'urn:uuid:' + [guid]::NewGuid().ToString()
    version = 1
    metadata = [ordered]@{
        timestamp = $generatedAt
        component = [ordered]@{ type = 'application'; name = 'cfd-service-blackbox'; version = (Get-Content (Join-Path $repoRoot 'VERSION') -Raw).Trim() }
    }
    components = @($sorted | ForEach-Object {
        [ordered]@{
            type = $_.type
            name = $_.name
            version = $_.version
            purl = $_.purl
            licenses = @([ordered]@{ license = [ordered]@{ id = $_.license } })
        }
    })
}
$utf8NoBom = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $outputRoot 'third-party-licenses.json'), ($licenseInventory | ConvertTo-Json -Depth 10) + [Environment]::NewLine, $utf8NoBom)
[IO.File]::WriteAllText((Join-Path $outputRoot 'bom.cdx.json'), ($sbom | ConvertTo-Json -Depth 10) + [Environment]::NewLine, $utf8NoBom)
Write-Output "Supply-chain inventory created: components=$($sorted.Count), output=$outputRoot"
