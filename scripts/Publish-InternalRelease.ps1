[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateSet('win-x64')]
    [string] $RuntimeIdentifier = 'win-x64',
    [switch] $AllowUnreleasedCandidate,
    [switch] $Restore,
    [string] $VulnerabilityReportPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot 'artifacts/releases'
}

& (Join-Path $PSScriptRoot 'Test-ReleaseVersion.ps1') | Out-Host
& (Join-Path $PSScriptRoot 'Test-SupplyChainPolicy.ps1') `
    -VulnerabilityReportPath $VulnerabilityReportPath `
    -RequireVulnerabilityReport:(-not $AllowUnreleasedCandidate) | Out-Host
$supplyChainDirectory = Join-Path $repoRoot 'artifacts/supply-chain'
& (Join-Path $PSScriptRoot 'New-SupplyChainInventory.ps1') -OutputDirectory $supplyChainDirectory | Out-Host
$version = (Get-Content -LiteralPath (Join-Path $repoRoot 'VERSION') -Raw).Trim()

$commit = (git -C $repoRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') {
    throw 'Unable to resolve the release Git commit.'
}
$commitShort = $commit.Substring(0, 12)
$status = @(git -C $repoRoot status --porcelain --untracked-files=all)
$workingTreeClean = $status.Count -eq 0
$matchingTag = @(git -C $repoRoot tag --points-at HEAD) -contains "v$version"

if (-not $AllowUnreleasedCandidate) {
    if (-not $workingTreeClean) {
        throw 'A formal release requires a clean working tree. Commit and review all changes first.'
    }
    if (-not $matchingTag) {
        throw "A formal release requires tag v$version to point at HEAD. Tag creation remains an explicit owner action."
    }
}

$releaseStatus = if ($AllowUnreleasedCandidate) { 'candidate' } else { 'formal' }
$informationalVersion = if ($version.Contains('+')) {
    "$version.git.$commitShort"
} else {
    "$version+git.$commitShort"
}
$buildTimeUtc = [DateTimeOffset]::UtcNow.ToString('O')

if (-not $Restore) {
    $assetsPath = Join-Path $repoRoot 'src/CFDServiceBlackbox/obj/project.assets.json'
    $requiredTarget = "net8.0/$RuntimeIdentifier"
    if (-not (Test-Path -LiteralPath $assetsPath -PathType Leaf) -or
        (Get-Content -LiteralPath $assetsPath -Raw) -notmatch ('"' + [regex]::Escape($requiredTarget) + '"')) {
        throw "Offline publish assets are missing target $requiredTarget. Run 'dotnet restore .\src\CFDServiceBlackbox\CFDServiceBlackbox.csproj -r $RuntimeIdentifier' from an approved dependency source, then retry; or explicitly use -Restore when access is authorized."
    }
}

[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)) | Out-Null
$outputRoot = (Resolve-Path -LiteralPath $OutputDirectory).Path
$baseName = "cfd-service-blackbox-$version-$RuntimeIdentifier-$releaseStatus"
$archivePath = Join-Path $outputRoot "$baseName.zip"
$manifestPath = Join-Path $outputRoot "$baseName.release-manifest.json"
$indexPath = Join-Path $outputRoot "$baseName.sha256.json"
foreach ($path in @($archivePath, $manifestPath, $indexPath)) {
    if (Test-Path -LiteralPath $path) {
        throw "Refusing to overwrite an existing release artifact: $path"
    }
}

$stage = Join-Path $outputRoot ('.staging-' + [guid]::NewGuid().ToString('N'))
$stageFull = [IO.Path]::GetFullPath($stage)
$outputPrefix = $outputRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $stageFull.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Release staging path escaped the requested output directory.'
}

function Get-RelativeChildPath([string] $Root, [string] $Path) {
    $rootPrefix = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not $fullPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Artifact path escaped staging root: $fullPath"
    }
    return $fullPath.Substring($rootPrefix.Length).Replace('\', '/')
}

try {
    [IO.Directory]::CreateDirectory($stageFull) | Out-Null
    $appDirectory = Join-Path $stageFull 'app'
    $documentationDirectory = Join-Path $stageFull 'documentation'
    $operationsDocumentationDirectory = Join-Path $documentationDirectory 'docs/operations'
    $securityDocumentationDirectory = Join-Path $documentationDirectory 'docs/security'
    $supplyChainDocumentationDirectory = Join-Path $documentationDirectory 'supply-chain'
    $toolsDirectory = Join-Path $stageFull 'tools'
    [IO.Directory]::CreateDirectory($appDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($documentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($operationsDocumentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($securityDocumentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($supplyChainDocumentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($toolsDirectory) | Out-Null

    Push-Location $repoRoot
    try {
        npm run build --prefix .\frontend
        if ($LASTEXITCODE -ne 0) { throw 'Frontend production build failed.' }

        $publishArguments = @(
            'publish', '.\src\CFDServiceBlackbox\CFDServiceBlackbox.csproj',
            '-c', 'Release',
            '-r', $RuntimeIdentifier,
            '--self-contained', 'false',
            '-o', $appDirectory,
            "-p:Version=$version",
            "-p:InformationalVersion=$informationalVersion",
            "-p:SourceRevisionId=$commit",
            '-p:IncludeSourceRevisionInInformationalVersion=false'
        )
        if (-not $Restore) { $publishArguments += '--no-restore' }
        dotnet @publishArguments
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
    }
    finally {
        Pop-Location
    }

    Copy-Item -LiteralPath (Join-Path $repoRoot 'VERSION') -Destination $stageFull
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $stageFull
    Copy-Item -LiteralPath (Join-Path $repoRoot 'VERSION') -Destination $documentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'SECURITY.md') -Destination $documentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/operations/RELEASE.md') -Destination $operationsDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/operations/COMPATIBILITY_MATRIX.md') -Destination $operationsDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/operations/RUNTIME_BACKUP_RESTORE.md') -Destination $operationsDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/operations/INCIDENT_RESPONSE.md') -Destination $operationsDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/security/THREAT_MODEL.md') -Destination $securityDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/security/SUPPLY_CHAIN.md') -Destination $securityDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/security/dependency-exceptions.json') -Destination $securityDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $supplyChainDirectory 'bom.cdx.json') -Destination $supplyChainDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $supplyChainDirectory 'third-party-licenses.json') -Destination $supplyChainDocumentationDirectory
    foreach ($tool in @(
        'New-CFDRuntimeBackup.ps1',
        'Test-CFDRuntimeBackup.ps1',
        'Restore-CFDRuntimeBackup.ps1',
        'Invoke-PackagedPersistenceMigration.ps1'
    )) {
        Copy-Item -LiteralPath (Join-Path $repoRoot "scripts/$tool") -Destination $toolsDirectory
    }

    $payloadFiles = @(
        Get-ChildItem -LiteralPath $stageFull -Recurse -File -Force |
            Where-Object { $_.Name -ne 'release-manifest.json' } |
            Sort-Object FullName |
            ForEach-Object {
                [ordered]@{
                    path = Get-RelativeChildPath $stageFull $_.FullName
                    length = $_.Length
                    sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                }
            }
    )

    $manifest = [ordered]@{
        schema_version = 1
        product = 'cfd-service-blackbox'
        product_version = $version
        backend_version = $version
        frontend_version = $version
        runner_version = $informationalVersion
        git_commit = $commit
        git_tag = if ($matchingTag) { "v$version" } else { $null }
        build_time_utc = $buildTimeUtc
        runtime_identifier = $RuntimeIdentifier
        release_status = $releaseStatus
        working_tree_clean = $workingTreeClean
        field_acceptance = 'NOT_EXECUTED'
        payload_files = $payloadFiles
    }
    $manifestJson = $manifest | ConvertTo-Json -Depth 8
    $utf8NoBom = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText((Join-Path $stageFull 'release-manifest.json'), $manifestJson + [Environment]::NewLine, $utf8NoBom)
    [IO.File]::WriteAllText($manifestPath, $manifestJson + [Environment]::NewLine, $utf8NoBom)

    Compress-Archive -LiteralPath (Get-ChildItem -LiteralPath $stageFull -Force).FullName -DestinationPath $archivePath -CompressionLevel Optimal
    $index = [ordered]@{
        schema_version = 1
        product_version = $version
        runner_version = $informationalVersion
        artifacts = @(
            [ordered]@{
                file = [IO.Path]::GetFileName($archivePath)
                length = (Get-Item -LiteralPath $archivePath).Length
                sha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
            },
            [ordered]@{
                file = [IO.Path]::GetFileName($manifestPath)
                length = (Get-Item -LiteralPath $manifestPath).Length
                sha256 = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        )
    }
    [IO.File]::WriteAllText($indexPath, ($index | ConvertTo-Json -Depth 6) + [Environment]::NewLine, $utf8NoBom)

    Write-Output "Release package created: $archivePath"
    Write-Output "SHA-256 index created: $indexPath"
    Write-Output 'Field acceptance: NOT_EXECUTED'
}
finally {
    if (Test-Path -LiteralPath $stageFull) {
        $resolvedStage = (Resolve-Path -LiteralPath $stageFull).Path
        if ($resolvedStage.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($resolvedStage).StartsWith('.staging-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
