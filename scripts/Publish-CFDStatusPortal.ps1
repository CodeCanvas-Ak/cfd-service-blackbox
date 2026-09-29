[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [ValidateSet('win-x64')]
    [string] $RuntimeIdentifier = 'win-x64',
    [switch] $FormalRelease,
    [switch] $Restore,
    [string] $VulnerabilityReportPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectPath = Join-Path $repoRoot 'src\CFDServiceBlackbox.StatusPortal\CFDServiceBlackbox.StatusPortal.csproj'
$frontendRoot = Join-Path $repoRoot 'status-portal'

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot 'artifacts/status-portal-releases'
}

& (Join-Path $PSScriptRoot 'Test-ReleaseVersion.ps1') | Out-Host
& (Join-Path $PSScriptRoot 'Test-SupplyChainPolicy.ps1') `
    -VulnerabilityReportPath $VulnerabilityReportPath `
    -RequireVulnerabilityReport:$FormalRelease | Out-Host
$solutionPath = Join-Path $repoRoot 'CFDServiceBlackbox.sln'
if ($Restore) {
    dotnet restore $solutionPath
    if ($LASTEXITCODE -ne 0) { throw 'Solution restore failed.' }
    dotnet restore $projectPath -r $RuntimeIdentifier
    if ($LASTEXITCODE -ne 0) { throw 'Status portal RID restore failed.' }
}
$supplyChainDirectory = Join-Path $repoRoot 'artifacts\supply-chain'
if (Get-Command pwsh -ErrorAction SilentlyContinue) {
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'New-SupplyChainInventory.ps1') -OutputDirectory $supplyChainDirectory | Out-Host
} else {
    & (Join-Path $PSScriptRoot 'New-SupplyChainInventory.ps1') -OutputDirectory $supplyChainDirectory | Out-Host
}

$version = (Get-Content -LiteralPath (Join-Path $repoRoot 'VERSION') -Raw).Trim()
$commit = (git -C $repoRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') {
    throw 'Unable to resolve the status portal release Git commit.'
}

$commitShort = $commit.Substring(0, 12)
$status = @(git -C $repoRoot status --porcelain --untracked-files=all)
$workingTreeClean = $status.Count -eq 0
$matchingTag = @(git -C $repoRoot tag --points-at HEAD) -contains "v$version"
if ($FormalRelease) {
    if (-not $workingTreeClean) {
        throw 'A formal status portal release requires a clean working tree.'
    }
    if (-not $matchingTag) {
        throw "A formal status portal release requires tag v$version to point at HEAD."
    }
}

$releaseStatus = if ($FormalRelease) { 'formal' } else { 'candidate' }
$informationalVersion = if ($version.Contains('+')) {
    "$version.git.$commitShort"
} else {
    "$version+git.$commitShort"
}
$buildTimeUtc = [DateTimeOffset]::UtcNow.ToString('O')

if (-not $Restore) {
    $assetsPath = Join-Path $repoRoot 'src\CFDServiceBlackbox.StatusPortal\obj\project.assets.json'
    $requiredTarget = "net8.0/$RuntimeIdentifier"
    if (-not (Test-Path -LiteralPath $assetsPath -PathType Leaf) -or
        (Get-Content -LiteralPath $assetsPath -Raw) -notmatch ('"' + [regex]::Escape($requiredTarget) + '"')) {
        throw "Offline status portal publish assets are missing target $requiredTarget. Run 'dotnet restore .\src\CFDServiceBlackbox.StatusPortal\CFDServiceBlackbox.StatusPortal.csproj -r $RuntimeIdentifier' from an approved dependency source, then retry; or explicitly use -Restore when access is authorized."
    }
}

[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)) | Out-Null
$outputRoot = (Resolve-Path -LiteralPath $OutputDirectory).Path
$baseName = "cfd-service-blackbox-status-portal-$version-$RuntimeIdentifier-$releaseStatus"
$archivePath = Join-Path $outputRoot "$baseName.zip"
$manifestPath = Join-Path $outputRoot "$baseName.release-manifest.json"
$indexPath = Join-Path $outputRoot "$baseName.sha256.json"
foreach ($path in @($archivePath, $manifestPath, $indexPath)) {
    if (Test-Path -LiteralPath $path) {
        throw "Refusing to overwrite an existing status portal release artifact: $path"
    }
}

$stage = Join-Path $outputRoot ('.status-portal-staging-' + [guid]::NewGuid().ToString('N'))
$stageFull = [IO.Path]::GetFullPath($stage)
$outputPrefix = $outputRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $stageFull.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Status portal release staging path escaped the requested output directory.'
}

function Get-RelativeChildPath([string] $Root, [string] $Path) {
    $rootPrefix = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not $fullPath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Artifact path escaped the status portal staging root: $fullPath"
    }
    return $fullPath.Substring($rootPrefix.Length).Replace('\', '/')
}

function Write-Utf8NoBom([string] $Path, [string] $Content) {
    [IO.File]::WriteAllText($Path, $Content, [Text.UTF8Encoding]::new($false))
}

function Assert-PackagedMarkdownLinks([string] $Root) {
    $rootFull = [IO.Path]::GetFullPath($Root)
    $rootPrefix = $rootFull.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    foreach ($file in Get-ChildItem -LiteralPath $rootFull -Recurse -File -Filter '*.md') {
        $content = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
        foreach ($match in [regex]::Matches($content, '\[[^\]]*\]\((?<target>[^)]+)\)')) {
            $target = $match.Groups['target'].Value.Trim().Trim('<', '>')
            if ($target -match '^(?:https?:|mailto:|#)') { continue }
            $relativeTarget = ($target -split '#', 2)[0]
            $relativeTarget = ($relativeTarget -split '\?', 2)[0]
            if ([string]::IsNullOrWhiteSpace($relativeTarget)) { continue }
            $resolved = [IO.Path]::GetFullPath((Join-Path $file.DirectoryName ([Uri]::UnescapeDataString($relativeTarget))))
            if (-not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase) -or
                -not (Test-Path -LiteralPath $resolved)) {
                throw "Packaged Markdown link is missing or escapes the release root: $($file.Name) -> $target"
            }
        }
    }
}

try {
    [IO.Directory]::CreateDirectory($stageFull) | Out-Null
    $appDirectory = Join-Path $stageFull 'app'
    $documentationDirectory = Join-Path $stageFull 'documentation'
    $supplyChainDocumentationDirectory = Join-Path $documentationDirectory 'supply-chain'
    $deploymentDirectory = Join-Path $stageFull 'deployment\iis'
    $toolsDirectory = Join-Path $stageFull 'tools'
    [IO.Directory]::CreateDirectory($appDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($documentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($supplyChainDocumentationDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($deploymentDirectory) | Out-Null
    [IO.Directory]::CreateDirectory($toolsDirectory) | Out-Null

    Push-Location $repoRoot
    try {
        & npm run build --prefix $frontendRoot
        if ($LASTEXITCODE -ne 0) {
            throw 'Status portal frontend production build failed.'
        }

        $frontendIndex = Join-Path $frontendRoot 'dist\index.html'
        if (-not (Test-Path -LiteralPath $frontendIndex -PathType Leaf)) {
            throw 'Status portal frontend production build did not create dist/index.html.'
        }

        $publishArguments = @(
            'publish', $projectPath,
            '-c', 'Release',
            '-r', $RuntimeIdentifier,
            '--self-contained', 'false',
            '-o', $appDirectory,
            "-p:Version=$version",
            "-p:InformationalVersion=$informationalVersion",
            "-p:SourceRevisionId=$commit",
            '-p:IncludeSourceRevisionInInformationalVersion=false',
            '-p:IsTransformWebConfigDisabled=true'
        )
        if (-not $Restore) { $publishArguments += '--no-restore' }
        & dotnet @publishArguments
        if ($LASTEXITCODE -ne 0) {
            throw 'Status portal dotnet publish failed.'
        }
    }
    finally {
        Pop-Location
    }

    $requiredPublishedFiles = @(
        'CFDServiceBlackbox.StatusPortal.exe',
        'CFDServiceBlackbox.StatusPortal.dll',
        'CFDServiceBlackbox.StatusPortal.deps.json',
        'CFDServiceBlackbox.StatusPortal.runtimeconfig.json',
        'wwwroot\index.html'
    )
    foreach ($relativePath in $requiredPublishedFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $appDirectory $relativePath) -PathType Leaf)) {
            throw "Status portal publish output is incomplete: app/$($relativePath.Replace('\', '/'))"
        }
    }
    if (@(Get-ChildItem -LiteralPath (Join-Path $appDirectory 'wwwroot\assets') -File -Filter '*.js' -ErrorAction SilentlyContinue).Count -eq 0) {
        throw 'Status portal publish output does not contain a production JavaScript asset.'
    }
    if (Test-Path -LiteralPath (Join-Path $appDirectory 'CFDServiceBlackbox.exe')) {
        throw 'Status portal package unexpectedly contains the 43120 control-plane apphost.'
    }
    if (Test-Path -LiteralPath (Join-Path $appDirectory 'web.config')) {
        throw 'Status portal package must not contain an IIS in-process hosting configuration.'
    }

    Copy-Item -LiteralPath (Join-Path $repoRoot 'VERSION') -Destination $stageFull
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $stageFull
    $statusPortalDocument = Join-Path $documentationDirectory 'STATUS_PORTAL.md'
    $threatModelDocument = Join-Path $documentationDirectory 'THREAT_MODEL.md'
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs\operations\STATUS_PORTAL.md') -Destination $statusPortalDocument
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs\security\THREAT_MODEL.md') -Destination $threatModelDocument
    Write-Utf8NoBom $statusPortalDocument ((Get-Content -LiteralPath $statusPortalDocument -Raw -Encoding UTF8).Replace(
        '../../deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example',
        '../deployment/iis/CFDServiceBlackbox.StatusPortal.web.config.example'))
    $packagedThreatModel = (Get-Content -LiteralPath $threatModelDocument -Raw -Encoding UTF8).Replace(
        '[`SECURITY.md`](../../SECURITY.md)',
        'repository root `SECURITY.md` (not bundled)').Replace(
        '[`BLACKBOX.md`](../BLACKBOX.md)',
        'repository `docs/BLACKBOX.md` (not bundled)').Replace(
        '[`TESTING.md`](../TESTING.md)',
        'repository `docs/TESTING.md` (not bundled)')
    Write-Utf8NoBom $threatModelDocument $packagedThreatModel
    Copy-Item -LiteralPath (Join-Path $supplyChainDirectory 'bom.cdx.json') -Destination $supplyChainDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $supplyChainDirectory 'third-party-licenses.json') -Destination $supplyChainDocumentationDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'deploy\iis\CFDServiceBlackbox.StatusPortal.web.config.example') -Destination $deploymentDirectory
    Copy-Item -LiteralPath (Join-Path $repoRoot 'scripts\Test-CFDStatusPortalDeployment.ps1') -Destination $toolsDirectory
    Assert-PackagedMarkdownLinks $stageFull

    $payloadFiles = @(
        Get-ChildItem -LiteralPath $stageFull -Recurse -File -Force |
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
        product = 'cfd-service-blackbox-status-portal'
        product_version = $version
        portal_version = $informationalVersion
        git_commit = $commit
        git_tag = if ($matchingTag) { "v$version" } else { $null }
        build_time_utc = $buildTimeUtc
        runtime_identifier = $RuntimeIdentifier
        framework_dependent = $true
        release_status = $releaseStatus
        working_tree_clean = $workingTreeClean
        entrypoint = 'app/CFDServiceBlackbox.StatusPortal.exe'
        listen_uri = 'http://127.0.0.1:43121'
        field_acceptance = 'NOT_EXECUTED'
        payload_files = $payloadFiles
    }
    $manifestJson = $manifest | ConvertTo-Json -Depth 8
    $utf8NoBom = New-Object Text.UTF8Encoding($false)
    [IO.File]::WriteAllText((Join-Path $stageFull 'release-manifest.json'), $manifestJson + [Environment]::NewLine, $utf8NoBom)
    [IO.File]::WriteAllText($manifestPath, $manifestJson + [Environment]::NewLine, $utf8NoBom)

    Compress-Archive -LiteralPath (Get-ChildItem -LiteralPath $stageFull -Force).FullName -DestinationPath $archivePath -CompressionLevel Optimal
    $index = [ordered]@{
        schema_version = 1
        product = 'cfd-service-blackbox-status-portal'
        product_version = $version
        portal_version = $informationalVersion
        field_acceptance = 'NOT_EXECUTED'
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

    Write-Output "Status portal release package created: $archivePath"
    Write-Output "Status portal SHA-256 index created: $indexPath"
    Write-Output 'Field acceptance: NOT_EXECUTED'
}
finally {
    if (Test-Path -LiteralPath $stageFull) {
        $resolvedStage = (Resolve-Path -LiteralPath $stageFull).Path
        if ($resolvedStage.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($resolvedStage).StartsWith('.status-portal-staging-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
