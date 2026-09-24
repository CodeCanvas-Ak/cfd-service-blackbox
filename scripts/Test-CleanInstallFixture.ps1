[CmdletBinding()]
param(
    # When supplied, validate an existing offline fixture. Without it the
    # script creates a synthetic fixture under %TEMP%, exercises the happy
    # path and five P0 fail-closed cases, then removes that fixture.
    [string] $FixtureRoot
)

$ErrorActionPreference = 'Stop'

function Assert-Condition([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw $Message }
}

function Write-Utf8NoBom([string] $Path, [string] $Content) {
    [IO.File]::WriteAllText($Path, $Content, [Text.UTF8Encoding]::new($false))
}

function New-PayloadManifest([string] $PayloadRoot) {
    $prefix = [IO.Path]::GetFullPath($PayloadRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    @(
        Get-ChildItem -LiteralPath $PayloadRoot -Recurse -File -Force |
            Sort-Object FullName |
            ForEach-Object {
                [ordered]@{
                    path = $_.FullName.Substring($prefix.Length).Replace('\', '/')
                    length = $_.Length
                    sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                }
            }
    )
}

function Resolve-FixtureFile([string] $FixtureRoot, [string] $RelativePath) {
    Assert-Condition (-not [IO.Path]::IsPathRooted($RelativePath) -and
        $RelativePath -notmatch '(^|[\\/])\.\.([\\/]|$)') "Unsafe fixture payload path: $RelativePath"
    $root = [IO.Path]::GetFullPath($FixtureRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $candidate = [IO.Path]::GetFullPath((Join-Path $FixtureRoot ($RelativePath -replace '/', [IO.Path]::DirectorySeparatorChar)))
    Assert-Condition $candidate.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) "Fixture payload escaped root: $RelativePath"
    return $candidate
}

function Test-CleanInstallFixture([string] $Root) {
    $root = (Resolve-Path -LiteralPath $Root).Path
    $fixturePath = Join-Path $root 'install-fixture.json'
    Assert-Condition (Test-Path -LiteralPath $fixturePath -PathType Leaf) 'install-fixture.json is missing.'
    $fixture = Get-Content -LiteralPath $fixturePath -Raw | ConvertFrom-Json
    Assert-Condition ([int]$fixture.schema_version -eq 1) "Unsupported clean-install fixture schema: $($fixture.schema_version)"

    Assert-Condition ([string]$fixture.package.version -eq '2.0.11') 'Clean install fixture must target Executor 2.0.11.'
    Assert-Condition ([string]$fixture.package.revit_version -eq '2019') 'Clean install fixture must target Revit 2019.'
    Assert-Condition ([bool]$fixture.prerequisites.revit_2019) 'Revit 2019 prerequisite is not satisfied.'
    Assert-Condition ([bool]$fixture.prerequisites.webview2) 'WebView2 prerequisite is not satisfied.'
    Assert-Condition ([int]$fixture.prerequisites.revit_process_count -eq 0) 'Revit must be stopped during installation.'
    Assert-Condition ([bool]$fixture.prerequisites.uac_accepted) 'UAC acceptance is required for installation.'
    Assert-Condition ([bool]$fixture.prerequisites.single_manifest) 'Fixture must prove a single enabled Revit manifest.'
    Assert-Condition (-not [bool]$fixture.prerequisites.machine_wide_stable_manifest) 'Machine-wide Stable manifest must remain absent.'

    $paths = $fixture.paths
    Assert-Condition ([string]$paths.install_root -eq '%LOCALAPPDATA%\CopilotForDesign\Revit') 'Install root is not the approved per-user path.'
    Assert-Condition ([string]$paths.updater_root -eq '%LOCALAPPDATA%\CopilotForDesign\Updater') 'Updater root is not the approved per-user path.'
    Assert-Condition ([string]$paths.manifest -eq '%APPDATA%\Autodesk\Revit\Addins\2019\CopilotForDesign.addin') 'Revit manifest path is not the approved per-user path.'
    Assert-Condition ([string]$paths.installer_logs -eq '%LOCALAPPDATA%\CopilotForDesign\InstallerLogs') 'Installer logs must be under the per-user InstallerLogs path.'

    $config = $fixture.config
    Assert-Condition ([string]$config.target_service_base_url -eq 'http://XZA000766616.lhwork.net') 'config.json target must use the canonical FQDN on HTTP 80.'
    Assert-Condition ([string]$config.version -eq '2.0.11' -and [string]$config.channel -eq 'production') 'config.json version/channel are not the approved values.'
    $executor = [string]$fixture.executor_config.websocket_url
    Assert-Condition ($executor -eq 'ws://XZA000766616.lhwork.net/ws/executor/' -and $executor -notmatch ':18000') 'executor-production.json points to a historical or non-canonical endpoint.'

    $assembly = [string]$fixture.manifest.assembly
    Assert-Condition ($assembly -match '(?i)\\AppData\\Local\\CopilotForDesign\\Revit\\Main\.dll$') 'Manifest must reference the per-user Executor root Main.dll.'
    Assert-Condition ($assembly -notmatch '(?i)Program Files|machine[- ]wide|Stable') 'Manifest references a machine-wide or Stable installation.'
    Assert-Condition (-not [bool]$fixture.package.includes_user_data) 'User data/credentials must not be shipped in the installer package.'
    Assert-Condition ([bool]$fixture.installation.installer_logs_created) 'Installer log location must be recorded for the fixture.'

    $payloadRoot = Join-Path $root 'payload'
    Assert-Condition (Test-Path -LiteralPath $payloadRoot -PathType Container) 'Fixture payload directory is missing.'
    $declared = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in @($fixture.package.payload_files)) {
        $relative = [string]$entry.path
        Assert-Condition $declared.Add($relative) "Duplicate payload manifest path: $relative"
        $filePath = Resolve-FixtureFile $payloadRoot $relative
        Assert-Condition (Test-Path -LiteralPath $filePath -PathType Leaf) "Payload file is missing: $relative"
        $file = Get-Item -LiteralPath $filePath
        Assert-Condition ($file.Length -eq [long]$entry.length) "Payload length mismatch: $relative"
        $sha = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-Condition ($sha -eq ([string]$entry.sha256).ToLowerInvariant()) "Payload SHA-256 mismatch: $relative"
    }
    $actual = @(Get-ChildItem -LiteralPath $payloadRoot -Recurse -File -Force)
    Assert-Condition ($actual.Count -eq $declared.Count) "Payload file count mismatch: manifest=$($declared.Count), actual=$($actual.Count)"

    [pscustomobject]@{
        status = 'VERIFIED'
        product_version = [string]$fixture.package.version
        revit_version = [string]$fixture.package.revit_version
        payload_files = $declared.Count
        user_data_included = [bool]$fixture.package.includes_user_data
        field_acceptance = 'NOT_EXECUTED'
    }
}

$createdRoot = $false
$testRoot = $FixtureRoot
$tempPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ([string]::IsNullOrWhiteSpace($testRoot)) {
    $testRoot = Join-Path ([IO.Path]::GetTempPath()) ('cfd-clean-install-fixture-' + [guid]::NewGuid().ToString('N'))
    $testRoot = [IO.Path]::GetFullPath($testRoot)
    Assert-Condition $testRoot.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) 'Unsafe clean-install fixture root.'
    [IO.Directory]::CreateDirectory((Join-Path $testRoot 'payload')) | Out-Null
    $createdRoot = $true

    $payloadFiles = @{
        'Main.dll' = 'synthetic executor payload'
        'config.json' = '{"target_service_base_url":"http://XZA000766616.lhwork.net","version":"2.0.11","channel":"production"}'
        'executor-production.json' = '{"websocket_url":"ws://XZA000766616.lhwork.net/ws/executor/"}'
        'CopilotForDesign.addin' = '<Assembly>C:\Users\fixture\AppData\Local\CopilotForDesign\Revit\Main.dll</Assembly>'
    }
    foreach ($name in $payloadFiles.Keys) { Write-Utf8NoBom (Join-Path $testRoot "payload/$name") $payloadFiles[$name] }
    $payloadManifest = New-PayloadManifest (Join-Path $testRoot 'payload')
    $fixture = [ordered]@{
        schema_version = 1
        package = [ordered]@{ version = '2.0.11'; revit_version = '2019'; includes_user_data = $false; payload_files = $payloadManifest }
        prerequisites = [ordered]@{ revit_2019 = $true; webview2 = $true; revit_process_count = 0; uac_accepted = $true; single_manifest = $true; machine_wide_stable_manifest = $false }
        paths = [ordered]@{ install_root = '%LOCALAPPDATA%\CopilotForDesign\Revit'; updater_root = '%LOCALAPPDATA%\CopilotForDesign\Updater'; manifest = '%APPDATA%\Autodesk\Revit\Addins\2019\CopilotForDesign.addin'; installer_logs = '%LOCALAPPDATA%\CopilotForDesign\InstallerLogs' }
        config = [ordered]@{ target_service_base_url = 'http://XZA000766616.lhwork.net'; version = '2.0.11'; channel = 'production' }
        executor_config = [ordered]@{ websocket_url = 'ws://XZA000766616.lhwork.net/ws/executor/' }
        manifest = [ordered]@{ assembly = 'C:\Users\fixture\AppData\Local\CopilotForDesign\Revit\Main.dll' }
        installation = [ordered]@{ installer_logs_created = $true }
    }
    Write-Utf8NoBom (Join-Path $testRoot 'install-fixture.json') (($fixture | ConvertTo-Json -Depth 8) + [Environment]::NewLine)
}

try {
    $verified = Test-CleanInstallFixture $testRoot
    if ($createdRoot) {
        # P0 fail-closed checks: required Revit/WebView2 prerequisites, the
        # canonical endpoint, a stopped Revit process, and a single per-user
        # manifest must all be proven before installation can proceed.
        $fixturePath = Join-Path $testRoot 'install-fixture.json'
        $original = Get-Content -LiteralPath $fixturePath -Raw
        foreach ($mutation in @(
            @{ name = 'missing Revit 2019'; apply = { param($f) $f.prerequisites.revit_2019 = $false } },
            @{ name = 'missing WebView2'; apply = { param($f) $f.prerequisites.webview2 = $false } },
            @{ name = 'short host'; apply = { param($f) $f.config.target_service_base_url = 'http://XZA000766616' } },
            @{ name = 'historical endpoint'; apply = { param($f) $f.config.target_service_base_url = 'http://XZA000766616:18000' } },
            @{ name = 'running Revit'; apply = { param($f) $f.prerequisites.revit_process_count = 1 } },
            @{ name = 'dual manifest'; apply = { param($f) $f.prerequisites.machine_wide_stable_manifest = $true } }
        )) {
            $candidate = $original | ConvertFrom-Json
            & $mutation.apply $candidate
            Write-Utf8NoBom $fixturePath (($candidate | ConvertTo-Json -Depth 8) + [Environment]::NewLine)
            $rejected = $false
            try { Test-CleanInstallFixture $testRoot | Out-Null } catch { $rejected = $true }
            Assert-Condition $rejected "Fixture mutation '$($mutation.name)' was not rejected."
        }
        Write-Utf8NoBom $fixturePath $original
        Write-Output "Clean-install fixture tests passed: payload=$($verified.payload_files); fail-closed mutations=5; field_acceptance=NOT_EXECUTED"
    } else {
        $verified
    }
}
finally {
    if ($createdRoot -and (Test-Path -LiteralPath $testRoot)) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        if ($resolved.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($resolved).StartsWith('cfd-clean-install-fixture-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
