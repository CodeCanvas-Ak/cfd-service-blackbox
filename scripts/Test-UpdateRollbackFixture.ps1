[CmdletBinding()]
param(
    # Optional existing fixture root. When omitted a synthetic fixture is
    # created under %TEMP% and all failure injections are exercised.
    [string] $FixtureRoot
)

$ErrorActionPreference = 'Stop'

function Assert-Condition([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw $Message }
}

function Write-Utf8NoBom([string] $Path, [string] $Content) {
    $encoding = [Text.UTF8Encoding]::new($false)
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            [IO.File]::WriteAllText($Path, $Content, $encoding)
            return
        }
        catch [IO.IOException] {
            if ($attempt -eq 5) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

function Resolve-SafeChild([string] $Root, [string] $RelativePath) {
    Assert-Condition (-not [IO.Path]::IsPathRooted($RelativePath) -and
        $RelativePath -notmatch '(^|[\\/])\.\.([\\/]|$)') "Unsafe update payload path: $RelativePath"
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $candidate = [IO.Path]::GetFullPath((Join-Path $Root ($RelativePath -replace '/', [IO.Path]::DirectorySeparatorChar)))
    Assert-Condition $candidate.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase) "Payload escaped staging root: $RelativePath"
    return $candidate
}

function Get-Snapshot([string] $Root) {
    $snapshot = [ordered]@{}
    if (Test-Path -LiteralPath $Root -PathType Container) {
        $prefix = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
        foreach ($file in Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName) {
            $relative = $file.FullName.Substring($prefix.Length).Replace('\', '/')
            $snapshot[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    return ($snapshot | ConvertTo-Json -Compress)
}

function New-Fixture([string] $Root) {
    $revit = Join-Path $Root 'Revit'
    $updater = Join-Path $Root 'Updater'
    [IO.Directory]::CreateDirectory($revit) | Out-Null
    [IO.Directory]::CreateDirectory($updater) | Out-Null
    Write-Utf8NoBom (Join-Path $revit 'Main.dll') 'old-main'
    Write-Utf8NoBom (Join-Path $revit 'config.json') '{"version":"2.0.5"}'
    Write-Utf8NoBom (Join-Path $updater 'Updater.exe') 'old-updater'
    Write-Utf8NoBom (Join-Path $Root 'manifest.json') '{"version":"2.0.5"}'
    Write-Utf8NoBom (Join-Path $Root 'user-data.txt') 'must-survive'
    $payload = Join-Path $Root 'Payload'
    [IO.Directory]::CreateDirectory($payload) | Out-Null
    Write-Utf8NoBom (Join-Path $payload 'Main.dll') 'new-main'
    Write-Utf8NoBom (Join-Path $payload 'config.json') '{"version":"2.0.6"}'
    Write-Utf8NoBom (Join-Path $payload 'Updater.exe') 'new-updater'
    return [pscustomobject]@{ Root = $Root; Revit = $revit; Updater = $updater; Payload = $payload; Manifest = (Join-Path $Root 'manifest.json') }
}

function Invoke-SyntheticUpdate($Fixture, [string] $FailureStage, [hashtable] $Mutation = @{}) {
    $root = $Fixture.Root
    $stage = Join-Path $root 'staged'
    $backup = Join-Path $root 'backup'
    $revitWas = Get-Snapshot $Fixture.Revit
    $updaterWas = Get-Snapshot $Fixture.Updater
    $manifestWas = (Get-Content -LiteralPath $Fixture.Manifest -Raw)
    $userWas = (Get-Content -LiteralPath (Join-Path $root 'user-data.txt') -Raw)
    $revitMoved = $false
    try {
        if ($Mutation.ContainsKey('running_revit') -and $Mutation.running_revit) { throw 'REVIT_RUNNING' }
        [IO.Directory]::CreateDirectory($stage) | Out-Null
        $entries = @(
            @{ path = 'Main.dll'; source = (Join-Path $Fixture.Payload 'Main.dll'); kind = 'file' },
            @{ path = 'config.json'; source = (Join-Path $Fixture.Payload 'config.json'); kind = 'file' },
            @{ path = 'Updater.exe'; source = (Join-Path $Fixture.Payload 'Updater.exe'); kind = 'file' }
        )
        if ($Mutation.ContainsKey('missing')) { $entries = @($entries | Where-Object { $_.path -ne [string]$Mutation.missing }) }
        if ($Mutation.ContainsKey('extra')) { $entries += @{ path = 'Unexpected.txt'; source = (Join-Path $Fixture.Payload 'Main.dll'); kind = 'file' } }
        if ($Mutation.ContainsKey('path')) { $entries += @{ path = $Mutation.path; source = (Join-Path $Fixture.Payload 'Main.dll'); kind = 'file' } }
        if ($Mutation.ContainsKey('duplicate')) { $entries += @{ path = 'Main.dll'; source = (Join-Path $Fixture.Payload 'Main.dll'); kind = 'file' } }
        if ($Mutation.ContainsKey('special_entry')) { $entries[0].kind = [string]$Mutation.special_entry }
        $expectedEntries = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($expected in @('Main.dll', 'config.json', 'Updater.exe')) { [void]$expectedEntries.Add($expected) }
        $declaredEntries = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $entries) { [void]$declaredEntries.Add([string]$entry.path) }
        Assert-Condition ($declaredEntries.SetEquals($expectedEntries)) 'UNEXPECTED_OR_MISSING_ENTRY'
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $entries) {
            Assert-Condition ([string]$entry.kind -eq 'file') "SPECIAL_OR_LINK_ENTRY:$($entry.path)"
            Assert-Condition $seen.Add([string]$entry.path) "DUPLICATE_ENTRY:$($entry.path)"
            $destination = Resolve-SafeChild $stage ([string]$entry.path)
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
            Copy-Item -LiteralPath $entry.source -Destination $destination -Force
        }
        if ($Mutation.ContainsKey('digest')) { Add-Content -LiteralPath (Join-Path $stage 'Main.dll') -Value 'tampered' }
        Assert-Condition ((Get-FileHash -LiteralPath (Join-Path $stage 'Main.dll') -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath (Join-Path $Fixture.Payload 'Main.dll') -Algorithm SHA256).Hash) 'DIGEST_MISMATCH'
        if ($FailureStage -eq 'staged-tree') { throw 'INJECTED_STAGED_TREE_FAILURE' }
        Move-Item -LiteralPath $Fixture.Revit -Destination $backup -Force
        $revitMoved = $true
        if ($FailureStage -eq 'root-commit') { throw 'INJECTED_ROOT_COMMIT_FAILURE' }
        Move-Item -LiteralPath $stage -Destination $Fixture.Revit -Force
        if ($FailureStage -eq 'updater-commit') { throw 'INJECTED_UPDATER_COMMIT_FAILURE' }
        Copy-Item -LiteralPath (Join-Path $Fixture.Revit 'Updater.exe') -Destination (Join-Path $Fixture.Updater 'Updater.exe') -Force
        if ($FailureStage -eq 'manifest-repair') { throw 'INJECTED_MANIFEST_REPAIR_FAILURE' }
        Write-Utf8NoBom $Fixture.Manifest '{"version":"2.0.6"}'
        if ($FailureStage -eq 'post-verify') { throw 'INJECTED_POST_VERIFY_FAILURE' }
        return $true
    }
    catch {
        # Transactional rollback: remove any partial tree, restore backup and
        # restore manifest/Updater. User data is intentionally untouched.
        if ($revitMoved -and (Test-Path -LiteralPath $Fixture.Revit -PathType Container)) { Remove-Item -LiteralPath $Fixture.Revit -Recurse -Force }
        if (Test-Path -LiteralPath $backup -PathType Container) { Move-Item -LiteralPath $backup -Destination $Fixture.Revit -Force }
        if (Test-Path -LiteralPath $stage -PathType Container) { Remove-Item -LiteralPath $stage -Recurse -Force }
        Write-Utf8NoBom $Fixture.Manifest $manifestWas
        Write-Utf8NoBom (Join-Path $Fixture.Updater 'Updater.exe') 'old-updater'
        Assert-Condition ((Get-Snapshot $Fixture.Revit) -eq $revitWas) 'Rollback did not restore Revit tree.'
        Assert-Condition ((Get-Snapshot $Fixture.Updater) -eq $updaterWas) 'Rollback did not restore Updater.'
        Assert-Condition ((Get-Content -LiteralPath $Fixture.Manifest -Raw) -eq $manifestWas) 'Rollback did not restore manifest.'
        Assert-Condition ((Get-Content -LiteralPath (Join-Path $root 'user-data.txt') -Raw) -eq $userWas) 'Rollback modified user data.'
        return $false
    }
}

function Compare-SemVer([string] $Left, [string] $Right) {
    $l = [version]$Left
    $r = [version]$Right
    return $l.CompareTo($r)
}

function Invoke-FutureVersionAutoUpdate($Fixture, [string] $TargetVersion = '2.0.12', [switch] $TamperMetadata) {
    # Offline model of the update gate: a running 2.0.11 client observes a
    # higher semantic production version, persists pending state, verifies an
    # immutable partial package, applies it, then removes transient state.
    $pending = Join-Path $Fixture.Updater 'pending-update.json'
    $partial = Join-Path $Fixture.Updater 'CopilotForDesign-Update.zip.partial'
    $staging = Join-Path $Fixture.Updater 'apply-staging'
    $packageBytes = [Text.Encoding]::UTF8.GetBytes("synthetic-update-$TargetVersion")
    $hasher = [Security.Cryptography.SHA256]::Create()
    try { $packageHash = (-join ($hasher.ComputeHash($packageBytes) | ForEach-Object { $_.ToString('x2') })) } finally { $hasher.Dispose() }
    $metadataHash = if ($TamperMetadata) { '0' * 64 } else { $packageHash }
    $metadata = [ordered]@{ version = $TargetVersion; channel = 'production'; package_sha256 = $metadataHash; package_size = $packageBytes.Length }
    $before = Get-Snapshot $Fixture.Revit
    $userBefore = Get-Content -LiteralPath (Join-Path $Fixture.Root 'user-data.txt') -Raw
    $updated = $false
    try {
        $currentVersion = ((Get-Content -LiteralPath (Join-Path $Fixture.Revit 'config.json') -Raw | ConvertFrom-Json).version)
        if ((Compare-SemVer ([string]$currentVersion) $TargetVersion) -ge 0) { return $false }
        Assert-Condition ($metadata.package_size -eq $packageBytes.Length) 'UPDATE_METADATA_SIZE_MISMATCH'
        [IO.File]::WriteAllBytes($partial, $packageBytes)
        Assert-Condition ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash.Equals($metadata.package_sha256, [StringComparison]::OrdinalIgnoreCase)) 'UPDATE_PACKAGE_DIGEST_MISMATCH'
        Write-Utf8NoBom $pending (($metadata | ConvertTo-Json -Compress) + [Environment]::NewLine)
        [IO.Directory]::CreateDirectory($staging) | Out-Null
        Write-Utf8NoBom (Join-Path $staging 'Main.dll') "new-main-$TargetVersion"
        Write-Utf8NoBom (Join-Path $staging 'config.json') (([ordered]@{ version = $TargetVersion; channel = 'production' } | ConvertTo-Json -Compress))
        Write-Utf8NoBom (Join-Path $staging 'Updater.exe') "new-updater-$TargetVersion"
        Copy-Item -LiteralPath (Join-Path $staging 'Main.dll') -Destination (Join-Path $Fixture.Revit 'Main.dll') -Force
        Copy-Item -LiteralPath (Join-Path $staging 'config.json') -Destination (Join-Path $Fixture.Revit 'config.json') -Force
        Copy-Item -LiteralPath (Join-Path $staging 'Updater.exe') -Destination (Join-Path $Fixture.Updater 'Updater.exe') -Force
        Write-Utf8NoBom $Fixture.Manifest "<RevitAddIns><AddIn Assembly=\"fixture/Revit/Main.dll\" Version=\"$TargetVersion\" /></RevitAddIns>"
        $updated = $true
        return $true
    }
    finally {
        if ($updated) {
            Remove-Item -LiteralPath $pending -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
        }
        else {
            Remove-Item -LiteralPath $pending -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
            Assert-Condition ((Get-Snapshot $Fixture.Revit) -eq $before) 'Rejected future update changed Revit tree.'
        }
        Assert-Condition ((Get-Content -LiteralPath (Join-Path $Fixture.Root 'user-data.txt') -Raw) -eq $userBefore) 'Future update modified user data.'
    }
}

function Test-FutureVersionAutoUpdate($Root) {
    Remove-Item -LiteralPath $Root -Recurse -Force -ErrorAction SilentlyContinue
    [IO.Directory]::CreateDirectory($Root) | Out-Null
    $fixture = New-Fixture $Root
    # Start the lifecycle from a fully installed 2.0.11 client.
    Write-Utf8NoBom (Join-Path $fixture.Revit 'config.json') '{"version":"2.0.11","channel":"production"}'
    Write-Utf8NoBom (Join-Path $fixture.Revit 'Main.dll') 'old-main-2.0.11'
    Write-Utf8NoBom (Join-Path $fixture.Updater 'Updater.exe') 'old-updater-2.0.11'
    Assert-Condition (Invoke-FutureVersionAutoUpdate $fixture) '2.0.11 to 2.0.12 offline update did not apply.'
    $config = Get-Content -LiteralPath (Join-Path $fixture.Revit 'config.json') -Raw | ConvertFrom-Json
    Assert-Condition ($config.version -eq '2.0.12') 'Future update did not commit target version.'
    Assert-Condition (-not (Test-Path -LiteralPath (Join-Path $fixture.Updater 'pending-update.json'))) 'Pending state was not cleaned after success.'
    Assert-Condition (-not (Test-Path -LiteralPath (Join-Path $fixture.Updater 'CopilotForDesign-Update.zip.partial'))) 'Partial package was not cleaned after success.'
    Assert-Condition (-not (Test-Path -LiteralPath (Join-Path $fixture.Updater 'apply-staging'))) 'Apply staging was not cleaned after success.'
    [void](Invoke-FutureVersionAutoUpdate $fixture '2.0.12')
    $repeatConfig = Get-Content -LiteralPath (Join-Path $fixture.Revit 'config.json') -Raw | ConvertFrom-Json
    Assert-Condition ($repeatConfig.version -eq '2.0.12' -and -not (Test-Path -LiteralPath (Join-Path $fixture.Updater 'pending-update.json'))) 'Same-version metadata incorrectly triggered a repeat update.'
    $tamperRejected = $false
    # Rewind only the synthetic client version so the tampered 2.0.12 metadata
    # reaches the digest gate; this does not alter user data or production state.
    Write-Utf8NoBom (Join-Path $fixture.Revit 'config.json') '{"version":"2.0.11","channel":"production"}'
    try { [void](Invoke-FutureVersionAutoUpdate $fixture '2.0.12' -TamperMetadata) } catch { $tamperRejected = $true }
    Assert-Condition $tamperRejected 'Tampered future package metadata was accepted.'
}

$createdRoot = $false
$ownedRunRoot = $false
$testRoot = $FixtureRoot
$tempPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ([string]::IsNullOrWhiteSpace($testRoot)) {
    $testRoot = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ('cfd-update-rollback-fixture-' + [guid]::NewGuid().ToString('N'))))
    Assert-Condition $testRoot.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) 'Unsafe rollback fixture root.'
    [IO.Directory]::CreateDirectory($testRoot) | Out-Null
    $createdRoot = $true
} else {
    # A caller-provided root is only a parent workspace; never delete or
    # overwrite it.  Keep all synthetic state in an owned child directory.
    $parent = [IO.Path]::GetFullPath($testRoot)
    Assert-Condition $parent.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) 'FixtureRoot must be under the temporary directory.'
    $testRoot = Join-Path $parent ('run-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($testRoot) | Out-Null
    $ownedRunRoot = $true
}

try {
    $fixture = New-Fixture $testRoot
    $happy = Invoke-SyntheticUpdate $fixture
    Assert-Condition $happy 'Synthetic update happy path failed.'
    $stages = @('staged-tree','root-commit','updater-commit','manifest-repair','post-verify')
    foreach ($stage in $stages) {
        # Recreate the baseline before each independent failure injection.
        Remove-Item -LiteralPath $testRoot -Recurse -Force
        [IO.Directory]::CreateDirectory($testRoot) | Out-Null
        $fixture = New-Fixture $testRoot
        Assert-Condition (-not (Invoke-SyntheticUpdate $fixture $stage)) "Failure stage '$stage' unexpectedly passed."
    }
    $mutations = @(
        @{ name = 'digest'; digest = $true },
        @{ name = 'missing payload'; missing = 'config.json' },
        @{ name = 'extra payload'; extra = $true },
        @{ name = 'path traversal'; path = '../escape.dll' },
        @{ name = 'absolute path'; path = [IO.Path]::GetFullPath((Join-Path $testRoot 'escape.dll')) },
        @{ name = 'user data path'; path = 'user-data.txt' },
        @{ name = 'duplicate entry'; duplicate = $true },
        @{ name = 'symbolic-link entry'; special_entry = 'symbolic-link' },
        @{ name = 'junction entry'; special_entry = 'junction' },
        @{ name = 'Revit running'; running_revit = $true }
    )
    foreach ($mutation in $mutations) {
        Remove-Item -LiteralPath $testRoot -Recurse -Force
        [IO.Directory]::CreateDirectory($testRoot) | Out-Null
        $fixture = New-Fixture $testRoot
        Assert-Condition (-not (Invoke-SyntheticUpdate $fixture '' $mutation)) "Mutation '$($mutation.name)' unexpectedly passed."
    }
    Test-FutureVersionAutoUpdate $testRoot
    Write-Output "Update rollback fixture tests passed: injected_stages=$($stages.Count); safety_mutations=$($mutations.Count); future_version_gate=2.0.11-to-2.0.12; field_acceptance=NOT_EXECUTED"
}
finally {
    if (($createdRoot -or $ownedRunRoot) -and (Test-Path -LiteralPath $testRoot)) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        if ($resolved.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) -and
            ([IO.Path]::GetFileName($resolved).StartsWith('cfd-update-rollback-fixture-', [StringComparison]::Ordinal) -or
             [IO.Path]::GetFileName($resolved).StartsWith('run-', [StringComparison]::Ordinal))) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
